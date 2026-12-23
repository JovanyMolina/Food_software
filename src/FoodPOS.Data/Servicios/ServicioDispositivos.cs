using System.Security.Cryptography;
using System.Text;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Resultado de escribir el PIN en un celular. Si Usuario es null, Mensaje dice por qué.</summary>
public record ResultadoPin(Usuario? Usuario, string? Mensaje = null);

/// <summary>
/// Celulares y tabletas del personal: solicitud, autorización, bloqueo y entrada con PIN.
/// </summary>
public class ServicioDispositivos
{
    public const int MaximoIntentos = 5;
    public static readonly TimeSpan Espera = TimeSpan.FromMinutes(5);
    private const int MaximoPendientes = 20;

    private readonly IDbContextFactory<ContextoPos> _fabrica;
    private readonly ServicioAutenticacion _autenticacion;

    public ServicioDispositivos(IDbContextFactory<ContextoPos> fabrica, ServicioAutenticacion autenticacion)
    {
        _fabrica = fabrica;
        _autenticacion = autenticacion;
    }

    public static string Huella(string clave) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clave)));

    /// <summary>El teléfono pide permiso. Devuelve la clave secreta que debe guardar (solo se conoce aquí).</summary>
    public async Task<(DispositivoMovil Dispositivo, string Clave)> SolicitarAsync(string? nombre, string modelo, string? ip)
    {
        nombre = nombre?.Trim() ?? "";
        if (nombre.Length == 0) throw new InvalidOperationException("Escribe un nombre para este equipo.");
        if (nombre.Length > 60) throw new InvalidOperationException("El nombre admite máximo 60 caracteres.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        // Las solicitudes que nadie atendió en un día se descartan solas.
        var limite = DateTime.UtcNow.AddDays(-1);
        await bd.DispositivosMoviles
            .Where(d => d.Estado == EstadoDispositivo.Pendiente && d.FechaSolicitud < limite).ExecuteDeleteAsync();
        if (await bd.DispositivosMoviles.CountAsync(d => d.Estado == EstadoDispositivo.Pendiente) >= MaximoPendientes)
            throw new InvalidOperationException("Hay demasiadas solicitudes sin atender. Avisa al administrador.");

        var clave = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var dispositivo = new DispositivoMovil
        {
            Nombre = nombre,
            Modelo = modelo.Length > 40 ? modelo[..40] : modelo,
            ClaveHuella = Huella(clave),
            Codigo = RandomNumberGenerator.GetInt32(1000, 10000).ToString(),
            UltimaIp = ip,
        };
        bd.DispositivosMoviles.Add(dispositivo);
        await bd.SaveChangesAsync();
        return (dispositivo, clave);
    }

    /// <summary>El equipo dueño de la clave, o null si no existe (nunca pidió permiso o lo eliminaron).</summary>
    public async Task<DispositivoMovil?> BuscarAsync(string? clave)
    {
        if (string.IsNullOrEmpty(clave)) return null;
        var huella = Huella(clave);
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.DispositivosMoviles.AsNoTracking().FirstOrDefaultAsync(d => d.ClaveHuella == huella);
    }

    public async Task<List<DispositivoMovil>> ObtenerTodosAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var lista = await bd.DispositivosMoviles.AsNoTracking().OrderBy(d => d.Nombre).ThenBy(d => d.Id).ToListAsync();
        return lista.OrderBy(d => d.Estado).ToList(); // primero los pendientes
    }

    public async Task AutorizarAsync(int id, int administradorId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await ExigirAdministradorAsync(bd, administradorId);
        var dispositivo = await ObtenerAsync(bd, id);
        dispositivo.Estado = EstadoDispositivo.Autorizado;
        dispositivo.AutorizoId = administradorId;
        dispositivo.FechaAutorizacion = DateTime.UtcNow;
        dispositivo.IntentosFallidos = 0;
        dispositivo.EsperaHasta = null;
        Anotar(bd, administradorId, "AutorizarCelular", dispositivo);
        await bd.SaveChangesAsync();
    }

    /// <summary>Deja de funcionar de inmediato, aunque alguien tenga la sesión abierta en ese equipo.</summary>
    public async Task BloquearAsync(int id, int administradorId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await ExigirAdministradorAsync(bd, administradorId);
        var dispositivo = await ObtenerAsync(bd, id);
        dispositivo.Estado = EstadoDispositivo.Bloqueado;
        Anotar(bd, administradorId, "BloquearCelular", dispositivo);
        await bd.SaveChangesAsync();
    }

    /// <summary>Lo quita de la lista. Si quiere volver a entrar, tiene que pedir permiso otra vez.</summary>
    public async Task EliminarAsync(int id, int administradorId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await ExigirAdministradorAsync(bd, administradorId);
        var dispositivo = await ObtenerAsync(bd, id);
        bd.DispositivosMoviles.Remove(dispositivo);
        Anotar(bd, administradorId, "EliminarCelular", dispositivo);
        await bd.SaveChangesAsync();
    }

    /// <summary>Lo pide el propio teléfono («Desconectar este equipo»). Queda en la bitácora.</summary>
    public async Task DesconectarAsync(int id, string? ip)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var dispositivo = await bd.DispositivosMoviles.FirstOrDefaultAsync(d => d.Id == id);
        if (dispositivo is null) return;
        bd.DispositivosMoviles.Remove(dispositivo);
        bd.Bitacoras.Add(new Bitacora { Accion = "CelularDesconectado", Detalle = $"{dispositivo.Nombre} ({dispositivo.Modelo}, código {dispositivo.Codigo}) desde {ip}" });
        await bd.SaveChangesAsync();
    }

    /// <summary>
    /// Entrada con PIN. La fila del equipo se bloquea durante la revisión para que
    /// varios intentos a la vez no se salten el límite.
    /// </summary>
    public async Task<ResultadoPin> EntrarAsync(int dispositivoId, string? pin, string? ip, int? terminalId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var dispositivo = await bd.DispositivosMoviles
            .FromSql($"SELECT * FROM dispositivos_moviles WHERE id = {dispositivoId} FOR UPDATE").SingleOrDefaultAsync();
        if (dispositivo is null || dispositivo.Estado != EstadoDispositivo.Autorizado)
            return new ResultadoPin(null, "Este equipo no está autorizado.");

        if (dispositivo.EsperaHasta > DateTime.UtcNow)
            return new ResultadoPin(null, MensajeEspera(dispositivo.EsperaHasta.Value));

        var usuario = await _autenticacion.IniciarSesionAsync(pin ?? "", terminalId);
        string? mensaje = null;
        if (usuario is null)
        {
            dispositivo.IntentosFallidos++;
            mensaje = "PIN incorrecto.";
            if (dispositivo.IntentosFallidos >= MaximoIntentos)
            {
                dispositivo.IntentosFallidos = 0;
                dispositivo.EsperaHasta = DateTime.UtcNow + Espera;
                mensaje = MensajeEspera(dispositivo.EsperaHasta.Value);
                Anotar(bd, null, "CelularEnEspera", dispositivo);
            }
        }
        else
        {
            dispositivo.IntentosFallidos = 0;
            dispositivo.EsperaHasta = null;
            dispositivo.UltimaConexion = DateTime.UtcNow;
            dispositivo.UltimaIp = ip;
            bd.Bitacoras.Add(new Bitacora
            {
                UsuarioId = usuario.Id, TerminalId = terminalId, Accion = "InicioSesionCelular", Detalle = dispositivo.Nombre,
            });
        }
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return new ResultadoPin(usuario, mensaje);
    }

    private static string MensajeEspera(DateTime hasta) =>
        $"Demasiados intentos. Espera {Math.Max(1, (int)Math.Ceiling((hasta - DateTime.UtcNow).TotalMinutes))} min.";

    private static async Task<DispositivoMovil> ObtenerAsync(ContextoPos bd, int id) =>
        await bd.DispositivosMoviles.FindAsync(id) ?? throw new InvalidOperationException("Ese equipo ya no está en la lista.");

    private static async Task ExigirAdministradorAsync(ContextoPos bd, int usuarioId)
    {
        if (!await bd.Usuarios.AnyAsync(u => u.Id == usuarioId && u.Activo && u.Rol == RolUsuario.Administrador))
            throw new InvalidOperationException("Solo un administrador puede hacer esto.");
    }

    private static void Anotar(ContextoPos bd, int? usuarioId, string accion, DispositivoMovil dispositivo) =>
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = accion, Detalle = $"{dispositivo.Nombre} ({dispositivo.Modelo}, código {dispositivo.Codigo})" });
}
