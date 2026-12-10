using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Alta, edición y baja de usuarios. El inicio de sesión está en ServicioAutenticacion.</summary>
public class ServicioUsuarios
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioUsuarios(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    public static bool EsPinValido(string pin) =>
        pin.Length is >= 4 and <= 6 && pin.All(char.IsDigit);

    public async Task<List<Usuario>> ObtenerUsuariosAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Usuarios.AsNoTracking()
            .OrderByDescending(u => u.Activo).ThenBy(u => u.Nombre)
            .ToListAsync();
    }

    /// <summary>
    /// Crea un usuario. El inicio de sesión es solo con PIN, por eso
    /// dos usuarios activos no pueden compartir el mismo PIN.
    /// </summary>
    public async Task<Usuario> CrearUsuarioAsync(string nombre, string pin, RolUsuario rol, int? creadoPorId, int? terminalId = null)
    {
        nombre = nombre.Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre es obligatorio.");
        if (!EsPinValido(pin)) throw new InvalidOperationException("El PIN debe tener de 4 a 6 dígitos.");

        await using var bd = await _fabrica.CreateDbContextAsync();

        if (await bd.Usuarios.AnyAsync(u => u.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException("Ya existe un usuario con ese nombre.");
        await ValidarPinLibreAsync(bd, pin, idUsuarioExcluido: null);

        var usuario = new Usuario
        {
            Nombre = nombre,
            PinCifrado = BCrypt.Net.BCrypt.HashPassword(pin),
            Rol = rol,
        };
        bd.Usuarios.Add(usuario);
        bd.Bitacoras.Add(new Bitacora { UsuarioId = creadoPorId, TerminalId = terminalId, Accion = "CrearUsuario", Detalle = $"{nombre} ({rol})" });
        await bd.SaveChangesAsync();
        return usuario;
    }

    /// <param name="pinNuevo">Vacío o null = no cambia el PIN.</param>
    public async Task ActualizarUsuarioAsync(int id, string nombre, RolUsuario rol, bool activo, string? pinNuevo, int usuarioActualId)
    {
        nombre = nombre.Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre es obligatorio.");
        var cambiaPin = !string.IsNullOrEmpty(pinNuevo);
        if (cambiaPin && !EsPinValido(pinNuevo!)) throw new InvalidOperationException("El PIN debe tener de 4 a 6 dígitos.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var usuario = await bd.Usuarios.FindAsync(id) ?? throw new InvalidOperationException("El usuario ya no existe.");

        if (await bd.Usuarios.AnyAsync(u => u.Id != id && u.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException("Ya existe un usuario con ese nombre.");

        if (id == usuarioActualId && !activo)
            throw new InvalidOperationException("No puedes desactivar tu propio usuario.");

        // Siempre debe quedar al menos un administrador activo.
        var dejaDeSerAdminActivo = usuario.Rol == RolUsuario.Administrador && usuario.Activo
                                   && (rol != RolUsuario.Administrador || !activo);
        if (dejaDeSerAdminActivo &&
            !await bd.Usuarios.AnyAsync(u => u.Id != id && u.Activo && u.Rol == RolUsuario.Administrador))
            throw new InvalidOperationException("Debe quedar al menos un Administrador activo.");

        // Al reactivar a alguien, su PIN viejo pudo haberse asignado a otra persona: se pide uno nuevo.
        if (!usuario.Activo && activo && !cambiaPin)
            throw new InvalidOperationException("Para reactivar al usuario asígnale un PIN nuevo.");

        if (cambiaPin)
        {
            await ValidarPinLibreAsync(bd, pinNuevo!, idUsuarioExcluido: id);
            usuario.PinCifrado = BCrypt.Net.BCrypt.HashPassword(pinNuevo);
        }

        usuario.Nombre = nombre;
        usuario.Rol = rol;
        usuario.Activo = activo;

        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioActualId,
            Accion = "EditarUsuario",
            Detalle = $"{nombre} ({rol}, {(activo ? "activo" : "inactivo")}{(cambiaPin ? ", PIN cambiado" : "")})",
        });
        await bd.SaveChangesAsync();
    }

    private static async Task ValidarPinLibreAsync(ContextoPos bd, string pin, int? idUsuarioExcluido)
    {
        var pinesCifrados = await bd.Usuarios
            .Where(u => u.Activo && u.Id != idUsuarioExcluido)
            .Select(u => u.PinCifrado)
            .ToListAsync();
        if (pinesCifrados.Any(pinCifrado => BCrypt.Net.BCrypt.Verify(pin, pinCifrado)))
            throw new InvalidOperationException("Ese PIN ya lo usa otro usuario. Elige otro.");
    }
}
