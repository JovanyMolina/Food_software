using System.Collections.Concurrent;
using System.Security.Cryptography;
using FoodPOS.Data;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Movil;

/// <summary>
/// Quién está usando cada celular. Vive en memoria: si se reinicia el servidor, solo hay que volver a poner el PIN.
/// </summary>
public class SesionesMoviles
{
    private sealed record Datos(int DispositivoId, int UsuarioId, string PinCifrado, DateTime Inicio)
    {
        public DateTime UltimoUso { get; set; } = DateTime.UtcNow;
    }

    private static readonly TimeSpan Maximo = TimeSpan.FromHours(14);
    private static readonly TimeSpan SinUso = TimeSpan.FromHours(2);

    private readonly ConcurrentDictionary<string, Datos> _sesiones = new();
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public SesionesMoviles(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    /// <summary>Abre la sesión y cierra la que hubiera en ese equipo.</summary>
    public string Abrir(int dispositivoId, Usuario usuario)
    {
        foreach (var (clave, datos) in _sesiones)
            if (datos.DispositivoId == dispositivoId || Vencida(datos)) _sesiones.TryRemove(clave, out _);
        var nueva = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _sesiones[nueva] = new Datos(dispositivoId, usuario.Id, usuario.PinCifrado, DateTime.UtcNow);
        return nueva;
    }

    public void Cerrar(string? clave)
    {
        if (clave is not null) _sesiones.TryRemove(clave, out _);
    }

    /// <summary>Cierra cualquier sesión de ese equipo, aunque el navegador no haya mandado su cookie.</summary>
    public void CerrarDelEquipo(int dispositivoId)
    {
        foreach (var (clave, datos) in _sesiones)
            if (datos.DispositivoId == dispositivoId) _sesiones.TryRemove(clave, out _);
    }

    /// <summary>
    /// El usuario de la sesión, o null si ya no vale: venció, es de otro equipo,
    /// o al usuario lo desactivaron o le cambiaron el PIN.
    /// </summary>
    public async Task<Usuario?> ObtenerUsuarioAsync(string? clave, int dispositivoId)
    {
        if (clave is null || !_sesiones.TryGetValue(clave, out var datos) || datos.DispositivoId != dispositivoId) return null;
        if (!Vencida(datos))
        {
            await using var bd = await _fabrica.CreateDbContextAsync();
            var usuario = await bd.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == datos.UsuarioId);
            if (usuario is { Activo: true } && usuario.PinCifrado == datos.PinCifrado)
            {
                datos.UltimoUso = DateTime.UtcNow;
                return usuario;
            }
        }
        Cerrar(clave);
        return null;
    }

    private static bool Vencida(Datos datos) =>
        DateTime.UtcNow - datos.UltimoUso > SinUso || DateTime.UtcNow - datos.Inicio > Maximo;
}
