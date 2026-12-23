using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Ventas de un rango de días (en hora local), sin importar la caja.</summary>
public class ReporteVentas
{
    public DateOnly Desde { get; init; }
    public DateOnly Hasta { get; init; }
    public decimal TotalVentas { get; init; }
    public int NumeroTickets { get; init; }
    public decimal TicketPromedio => NumeroTickets == 0 ? 0 : Math.Round(TotalVentas / NumeroTickets, 2);
    public decimal Descuentos { get; init; }
    public decimal Propinas { get; init; }
    /// <summary>IVA incluido en las ventas (ya viene dentro del total).</summary>
    public decimal Impuestos { get; init; }
    public int PedidosCancelados { get; init; }
    public int RenglonesCancelados { get; init; }

    public List<VentaPorDia> PorDia { get; init; } = new();
    public List<VentaPorFormaPago> PorFormaPago { get; init; } = new();
    public List<VentaPorConcepto> PorCategoria { get; init; } = new();
    public List<VentaPorConcepto> Productos { get; init; } = new();
    public List<VentaPorHora> PorHora { get; init; } = new();
    public List<VentaPorPersona> PorMesero { get; init; } = new();
    public List<VentaPorPersona> PorTipo { get; init; } = new();
}

public record VentaPorDia(DateOnly Dia, int Tickets, decimal Total);
public record VentaPorHora(int Hora, int Tickets, decimal Total);
public record VentaPorPersona(string Nombre, int Tickets, decimal Total);

/// <summary>Un ticket ya cerrado (pagado o cancelado), para buscarlo y reimprimirlo.</summary>
public record TicketCerrado(int PedidoId, int Folio, DateTime Fecha, string Destino, string Mesero, EstadoPedido Estado, decimal Total, string FormaPago);

public class ServicioReportes
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioReportes(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    /// <summary>Convierte un rango de días locales a instantes UTC [inicio, fin).</summary>
    public static (DateTime Inicio, DateTime Fin) RangoUtc(DateOnly desde, DateOnly hasta)
    {
        if (hasta < desde) throw new InvalidOperationException("La fecha final es anterior a la inicial.");
        if (hasta.DayNumber - desde.DayNumber > 366) throw new InvalidOperationException("El rango máximo es de un año.");
        var inicio = DateTime.SpecifyKind(desde.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local).ToUniversalTime();
        var fin = DateTime.SpecifyKind(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Local).ToUniversalTime();
        return (inicio, fin);
    }

    public async Task<ReporteVentas> ObtenerVentasAsync(DateOnly desde, DateOnly hasta)
    {
        var (inicio, fin) = RangoUtc(desde, hasta);
        await using var bd = await _fabrica.CreateDbContextAsync();

        var pedidos = await bd.Pedidos.AsNoTracking()
            .Include(p => p.Mesero)
            .Include(p => p.Detalles).ThenInclude(d => d.Modificadores)
            .Include(p => p.Detalles).ThenInclude(d => d.Producto).ThenInclude(pr => pr!.Categoria)
            .Where(p => p.Estado == EstadoPedido.Pagado && p.FechaCierre >= inicio && p.FechaCierre < fin)
            .AsSplitQuery()
            .ToListAsync();
        var pagos = await bd.Pagos.AsNoTracking()
            .Where(p => p.Pedido!.Estado == EstadoPedido.Pagado && p.Pedido.FechaCierre >= inicio && p.Pedido.FechaCierre < fin)
            .ToListAsync();
        var pedidosCancelados = await bd.Pedidos.CountAsync(p =>
            p.Estado == EstadoPedido.Cancelado && p.FechaCierre >= inicio && p.FechaCierre < fin);
        var renglonesCancelados = await bd.Cancelaciones.CountAsync(c =>
            c.PedidoDetalleId != null && c.Fecha >= inicio && c.Fecha < fin);

        var renglones = pedidos.SelectMany(p => p.Detalles).Where(d => d.Estado != EstadoDetalle.Cancelado)
            .Select(d => new
            {
                d.NombreProducto,
                Categoria = d.Producto?.Categoria?.Nombre ?? "Sin categoría",
                d.Cantidad,
                Importe = ServicioPedidos.Importe(d),
            })
            .ToList();

        static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

        return new ReporteVentas
        {
            Desde = desde,
            Hasta = hasta,
            TotalVentas = pedidos.Sum(p => p.Total),
            NumeroTickets = pedidos.Count,
            Descuentos = pedidos.Sum(p => p.Descuento),
            Propinas = pedidos.Sum(p => p.Propina),
            Impuestos = pedidos.Sum(p => p.Impuestos),
            PedidosCancelados = pedidosCancelados,
            RenglonesCancelados = renglonesCancelados,
            PorDia = pedidos.GroupBy(p => DateOnly.FromDateTime(Local(p.FechaCierre!.Value)))
                .Select(g => new VentaPorDia(g.Key, g.Count(), g.Sum(p => p.Total)))
                .OrderBy(v => v.Dia).ToList(),
            PorFormaPago = pagos.GroupBy(p => p.FormaPago)
                .Select(g => new VentaPorFormaPago(g.Key, g.Count(), g.Sum(p => p.Monto)))
                .OrderBy(v => v.FormaPago).ToList(),
            PorCategoria = renglones.GroupBy(r => r.Categoria)
                .Select(g => new VentaPorConcepto(g.Key, g.Sum(r => r.Cantidad), g.Sum(r => r.Importe)))
                .OrderByDescending(v => v.Importe).ToList(),
            Productos = renglones.GroupBy(r => r.NombreProducto)
                .Select(g => new VentaPorConcepto(g.Key, g.Sum(r => r.Cantidad), g.Sum(r => r.Importe)))
                .OrderByDescending(v => v.Cantidad).ThenByDescending(v => v.Importe).ToList(),
            PorHora = pedidos.GroupBy(p => Local(p.FechaCierre!.Value).Hour)
                .Select(g => new VentaPorHora(g.Key, g.Count(), g.Sum(p => p.Total)))
                .OrderBy(v => v.Hora).ToList(),
            PorMesero = pedidos.GroupBy(p => p.Mesero?.Nombre ?? "—")
                .Select(g => new VentaPorPersona(g.Key, g.Count(), g.Sum(p => p.Total)))
                .OrderByDescending(v => v.Total).ToList(),
            PorTipo = pedidos.GroupBy(p => NombreTipo(p.Tipo))
                .Select(g => new VentaPorPersona(g.Key, g.Count(), g.Sum(p => p.Total)))
                .OrderByDescending(v => v.Total).ToList(),
        };
    }

    /// <summary>
    /// Tickets cerrados del rango. Se pueden filtrar por folio, por referencia (los 3 o 4 dígitos de la tarjeta,
    /// o parte del nombre o folio de una transferencia) o por monto (el total, o lo pagado con tarjeta o transferencia).
    /// </summary>
    public async Task<List<TicketCerrado>> BuscarTicketsAsync(DateOnly desde, DateOnly hasta, int? folio = null,
        string? referencia = null, decimal? monto = null)
    {
        var (inicio, fin) = RangoUtc(desde, hasta);
        await using var bd = await _fabrica.CreateDbContextAsync();
        var consulta = bd.Pedidos.AsNoTracking().Include(p => p.Mesa).Include(p => p.Mesero).Include(p => p.Pagos)
            .Where(p => p.Estado != EstadoPedido.Abierto && p.FechaCierre >= inicio && p.FechaCierre < fin);
        if (folio is not null) consulta = consulta.Where(p => p.Folio == folio);
        if (!string.IsNullOrWhiteSpace(referencia))
        {
            referencia = referencia.Trim();
            var minusculas = referencia.ToLower();
            // Con 3 dígitos también se encuentra la tarjeta guardada con 4, y al revés.
            var esTerminacion = referencia.Length is 3 or 4 && referencia.All(char.IsAsciiDigit);
            var ultimos3 = esTerminacion ? referencia[^3..] : "";
            consulta = consulta.Where(p => p.Pagos.Any(x => x.FormaPago == FormaPago.Tarjeta
                ? esTerminacion && (x.Referencia == referencia || x.Referencia == ultimos3 || (referencia.Length == 3 && x.Referencia!.EndsWith(referencia)))
                : x.FormaPago == FormaPago.Transferencia && x.Referencia!.ToLower().Contains(minusculas)));
        }
        if (monto is not null)
            consulta = consulta.Where(p => p.Total == monto || p.Pagos.Any(x => x.FormaPago != FormaPago.Efectivo && x.Monto == monto));

        var pedidos = await consulta.OrderByDescending(p => p.FechaCierre).Take(500).ToListAsync();
        return pedidos.Select(p => new TicketCerrado(
            p.Id, p.Folio, p.FechaCierre!.Value,
            p.Mesa is not null ? Mesa.NombreCompleto(p.Mesa.Nombre) : NombreTipo(p.Tipo) + (p.NombreCliente is null ? "" : $" · {p.NombreCliente}"),
            p.Mesero?.Nombre ?? "—", p.Estado, p.Total, DescribirPagos(p.Pagos))).ToList();
    }

    /// <summary>"Efectivo", "Débito 1234", "Transferencia Ana López" o "Crédito 1234 + Efectivo".</summary>
    private static string DescribirPagos(IEnumerable<Pago> pagos) => string.Join(" + ", pagos.OrderBy(p => p.FormaPago == FormaPago.Efectivo)
        .Select(p => p.FormaPago == FormaPago.Tarjeta ? $"{NombreTarjeta(p.TipoTarjeta)} {p.Referencia}".Trim() + (p.ConCelular ? " (celular)" : "")
            : $"{p.FormaPago} {p.Referencia}".Trim())
        .Distinct());

    public static string NombreTarjeta(TipoTarjeta? tipo) => tipo switch
    {
        TipoTarjeta.Credito => "Crédito",
        TipoTarjeta.Debito => "Débito",
        _ => "Tarjeta",
    };

    public static string NombreTipo(TipoPedido tipo) => tipo switch
    {
        TipoPedido.Mesa => "Mesa",
        TipoPedido.ParaLlevar => "Para llevar",
        _ => "Domicilio",
    };
}
