namespace FoodPOS.Domain.Entidades;

/// <summary>Caja física (cajón de dinero). Normalmente una por PC de cobro.</summary>
public class Caja
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public int? TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public bool Activa { get; set; } = true;
}

/// <summary>
/// Turno de caja: desde la apertura (fondo inicial) hasta el corte Z.
/// Solo puede haber una sesión abierta por caja (índice único en la BD).
/// </summary>
public class SesionCaja
{
    public int Id { get; set; }
    public int CajaId { get; set; }
    public Caja? Caja { get; set; }

    public int UsuarioAperturaId { get; set; }
    public Usuario? UsuarioApertura { get; set; }
    public DateTime FechaApertura { get; set; } = DateTime.UtcNow;
    public decimal FondoInicial { get; set; }

    public int? UsuarioCierreId { get; set; }
    public Usuario? UsuarioCierre { get; set; }
    public DateTime? FechaCierre { get; set; }
    public decimal? EfectivoEsperado { get; set; }
    public decimal? EfectivoContado { get; set; }
    /// <summary>Contado − Esperado. Positivo = sobrante, negativo = faltante.</summary>
    public decimal? Diferencia { get; set; }
    /// <summary>Lo cobrado con tarjeta según el sistema, al cerrar.</summary>
    public decimal? TarjetaEsperado { get; set; }
    /// <summary>Suma de los vouchers de la terminal que escribió el cajero al cerrar.</summary>
    public decimal? TarjetaContado { get; set; }
    /// <summary>Comentarios del cajero al cerrar (por ejemplo, por qué hubo faltante).</summary>
    public string? Observaciones { get; set; }

    public EstadoSesionCaja Estado { get; set; } = EstadoSesionCaja.Abierta;

    public List<MovimientoCaja> Movimientos { get; set; } = new();
    public List<Arqueo> Arqueos { get; set; } = new();
    public uint VersionFila { get; set; }
}

/// <summary>Entradas o retiros de efectivo durante el turno.</summary>
public class MovimientoCaja
{
    public int Id { get; set; }
    public int SesionCajaId { get; set; }
    public SesionCaja? SesionCaja { get; set; }
    public TipoMovimientoCaja Tipo { get; set; }
    public decimal Monto { get; set; }
    public string Motivo { get; set; } = "";
    public int UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}

/// <summary>Conteo físico por denominación al hacer el corte (ej. 5 billetes de $200).</summary>
public class Arqueo
{
    public int Id { get; set; }
    public int SesionCajaId { get; set; }
    public SesionCaja? SesionCaja { get; set; }
    public decimal Denominacion { get; set; }
    public int Cantidad { get; set; }
}
