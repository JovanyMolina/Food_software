using FoodPOS.Domain;

namespace FoodPOS.Data.Servicios;

/// <summary>
/// Todo lo que lleva un corte de caja. El mismo objeto sirve para el Corte X (parcial, caja abierta),
/// el Corte Z (cierre) y para volver a consultar cortes anteriores. En la fase 5 se imprime tal cual.
/// </summary>
public class ReporteCorte
{
    public int SesionId { get; init; }
    public string NombreCaja { get; init; } = "";
    public string? NombreTerminal { get; init; }
    public EstadoSesionCaja Estado { get; init; }
    /// <summary>true = Corte X (la caja sigue abierta).</summary>
    public bool EsParcial => Estado == EstadoSesionCaja.Abierta;

    public string UsuarioApertura { get; init; } = "";
    public DateTime FechaApertura { get; init; }
    public string? UsuarioCierre { get; init; }
    public DateTime? FechaCierre { get; init; }
    public DateTime FechaGeneracion { get; init; } = DateTime.UtcNow;

    // ----- Efectivo -----
    public decimal FondoInicial { get; init; }
    public decimal VentasEfectivo { get; init; }
    public decimal Entradas { get; init; }
    public decimal Salidas { get; init; }
    /// <summary>Fondo + ventas en efectivo + entradas − salidas.</summary>
    public decimal EfectivoEsperado { get; init; }
    public decimal? EfectivoContado { get; init; }
    /// <summary>Contado − Esperado. Positivo = sobrante, negativo = faltante.</summary>
    public decimal? Diferencia { get; init; }
    public string? Observaciones { get; init; }

    // ----- Ventas -----
    public List<VentaPorFormaPago> VentasPorFormaPago { get; init; } = new();
    public decimal TotalVentas => VentasPorFormaPago.Sum(v => v.Monto);
    public int NumeroTickets { get; init; }
    public decimal TicketPromedio => NumeroTickets == 0 ? 0 : Math.Round(TotalVentas / NumeroTickets, 2);
    public decimal Descuentos { get; init; }
    public decimal Propinas { get; init; }
    public int Cancelaciones { get; init; }
    public List<VentaPorConcepto> VentasPorCategoria { get; init; } = new();
    public List<VentaPorConcepto> ProductosMasVendidos { get; init; } = new();

    public List<LineaMovimiento> Movimientos { get; init; } = new();
    public List<LineaArqueo> Arqueo { get; init; } = new();
}

public record VentaPorFormaPago(FormaPago FormaPago, int Pagos, decimal Monto);
public record VentaPorConcepto(string Nombre, decimal Cantidad, decimal Importe);
public record LineaMovimiento(DateTime Fecha, TipoMovimientoCaja Tipo, decimal Monto, string Motivo, string Usuario);
public record LineaArqueo(decimal Denominacion, int Cantidad)
{
    public decimal Importe => Denominacion * Cantidad;
}

/// <summary>Un renglón del historial de cortes.</summary>
public record ResumenSesion(
    int SesionId, string Caja, string AbrioUsuario, DateTime FechaApertura, string? CerroUsuario, DateTime? FechaCierre,
    EstadoSesionCaja Estado, decimal FondoInicial, decimal TotalVentas, decimal? EfectivoEsperado, decimal? EfectivoContado, decimal? Diferencia);
