using System.Collections.Concurrent;

namespace FoodPOS.Movil;

/// <summary>
/// Evita comandas repetidas. Cada envío del celular trae una clave; si llega dos veces
/// (doble toque, o el Wi-Fi cortó la respuesta y el mesero lo reintenta) se devuelve
/// el resultado del primero en lugar de mandar otra vez a cocina.
/// </summary>
public class EnviosRecientes
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromHours(2);
    private readonly ConcurrentDictionary<string, (DateTime Fecha, Lazy<Task<object>> Envio)> _envios = new();

    public Task<object> EjecutarUnaVezAsync(string clave, Func<Task<object>> enviar)
    {
        if (_envios.Count > 500)
            foreach (var (vieja, datos) in _envios)
                if (DateTime.UtcNow - datos.Fecha > Vigencia) _envios.TryRemove(vieja, out _);

        var entrada = _envios.GetOrAdd(clave, _ => (DateTime.UtcNow, new Lazy<Task<object>>(enviar)));
        var tarea = entrada.Envio.Value;
        // Si falló, se olvida la clave: el mesero puede volver a intentarlo.
        _ = tarea.ContinueWith(t => { if (!t.IsCompletedSuccessfully) _envios.TryRemove(clave, out _); }, TaskScheduler.Default);
        return tarea;
    }
}
