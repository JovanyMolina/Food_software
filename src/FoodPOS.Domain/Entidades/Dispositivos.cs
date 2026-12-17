namespace FoodPOS.Domain.Entidades;

/// <summary>
/// Celular o tableta del personal que entra por el navegador.
/// Primero pide permiso (Pendiente) y solo funciona cuando un administrador lo autoriza.
/// </summary>
public class DispositivoMovil
{
    public int Id { get; set; }
    /// <summary>Nombre para reconocerlo, por ejemplo "Celular de Ana".</summary>
    public string Nombre { get; set; } = "";
    /// <summary>Tipo de equipo según el navegador: "iPhone", "Android"...</summary>
    public string Modelo { get; set; } = "";
    /// <summary>Huella (SHA-256) de la clave secreta que guarda el teléfono. La clave nunca se guarda en texto.</summary>
    public string ClaveHuella { get; set; } = "";
    /// <summary>Número que se ve en el teléfono y en la PC, para autorizar el equipo correcto.</summary>
    public string Codigo { get; set; } = "";
    public EstadoDispositivo Estado { get; set; } = EstadoDispositivo.Pendiente;
    public string? UltimaIp { get; set; }
    public DateTime FechaSolicitud { get; set; } = DateTime.UtcNow;
    public int? AutorizoId { get; set; }
    public Usuario? Autorizo { get; set; }
    public DateTime? FechaAutorizacion { get; set; }
    public DateTime? UltimaConexion { get; set; }

    /// <summary>PIN equivocados seguidos. Al llegar al límite, el equipo espera unos minutos.</summary>
    public int IntentosFallidos { get; set; }
    public DateTime? EsperaHasta { get; set; }
}
