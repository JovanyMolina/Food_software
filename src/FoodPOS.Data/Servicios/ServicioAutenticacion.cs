using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Inicio de sesión con PIN. La creación y edición de usuarios está en ServicioUsuarios.</summary>
public class ServicioAutenticacion
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioAutenticacion(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    public async Task<bool> HayUsuariosAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Usuarios.AnyAsync();
    }

    /// <summary>Devuelve el usuario dueño del PIN, o null si no coincide con ninguno.</summary>
    public async Task<Usuario?> IniciarSesionAsync(string pin, int? terminalId)
    {
        if (!ServicioUsuarios.EsPinValido(pin)) return null;

        await using var bd = await _fabrica.CreateDbContextAsync();
        var usuariosActivos = await bd.Usuarios.Where(u => u.Activo).ToListAsync();
        var usuario = usuariosActivos.FirstOrDefault(u => BCrypt.Net.BCrypt.Verify(pin, u.PinCifrado));

        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuario?.Id,
            TerminalId = terminalId,
            Accion = usuario is null ? "InicioSesionFallido" : "InicioSesion",
        });
        await bd.SaveChangesAsync();
        return usuario;
    }

    /// <summary>
    /// Para acciones delicadas (cancelaciones): devuelve al Administrador dueño del PIN,
    /// o null si el PIN no es de un Administrador activo. Queda registrado en la bitácora.
    /// </summary>
    public async Task<Usuario?> VerificarAutorizacionAsync(string pin, string accion, int? solicitoId, int? terminalId)
    {
        if (!ServicioUsuarios.EsPinValido(pin)) return null;

        await using var bd = await _fabrica.CreateDbContextAsync();
        var administradores = await bd.Usuarios.Where(u => u.Activo && u.Rol == RolUsuario.Administrador).ToListAsync();
        var autorizo = administradores.FirstOrDefault(u => BCrypt.Net.BCrypt.Verify(pin, u.PinCifrado));

        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = solicitoId,
            TerminalId = terminalId,
            Accion = autorizo is null ? "AutorizacionRechazada" : "Autorizacion",
            Detalle = autorizo is null ? accion : $"{accion} - autorizó {autorizo.Nombre}",
        });
        await bd.SaveChangesAsync();
        return autorizo;
    }
}
