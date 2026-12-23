using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodPOS.Data.Servicios;

/// <summary>
/// Cajas, turnos (sesiones), entradas/retiros de efectivo y cortes.
///
/// Reglas:
/// - Una caja solo puede tener UN turno abierto (lo garantiza la BD, aunque dos PCs lo intenten a la vez).
/// - Cada movimiento y el cierre bloquean la fila del turno (FOR UPDATE): si una PC está cerrando la caja,
///   otra no puede meter un retiro a la mitad del cálculo.
/// - Un turno cerrado ya no se puede modificar.
/// </summary>
public class ServicioCaja
{
    /// <summary>Billetes y monedas mexicanos para el arqueo ($20 cuenta billete y moneda juntos).</summary>
    public static readonly decimal[] Denominaciones = { 1000, 500, 200, 100, 50, 20, 10, 5, 2, 1, 0.5m };

    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioCaja(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    // ===================== Cajas =====================

    public async Task<List<Caja>> ObtenerCajasAsync(bool incluirInactivas = false)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Cajas.AsNoTracking().Include(c => c.Terminal)
            .Where(c => incluirInactivas || c.Activa)
            .OrderBy(c => c.Nombre)
            .ToListAsync();
    }

    public async Task<Caja?> ObtenerCajaDeTerminalAsync(int terminalId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Cajas.AsNoTracking().FirstOrDefaultAsync(c => c.TerminalId == terminalId && c.Activa);
    }

    public async Task<Caja> GuardarCajaAsync(int id, string nombre, int? terminalId, bool activa, int? usuarioId)
    {
        nombre = nombre.Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre de la caja es obligatorio.");
        if (nombre.Length > 40) throw new InvalidOperationException("El nombre de la caja admite máximo 40 caracteres.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var caja = id == 0 ? new Caja() : await bd.Cajas.FindAsync(id)
            ?? throw new InvalidOperationException("La caja ya no existe.");

        if (await bd.Cajas.AnyAsync(c => c.Id != id && c.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe la caja \"{nombre}\".");

        if (terminalId is not null)
        {
            var otra = await bd.Cajas.FirstOrDefaultAsync(c => c.Id != id && c.TerminalId == terminalId);
            if (otra is not null)
                throw new InvalidOperationException($"Esa PC ya tiene asignada la caja \"{otra.Nombre}\".");
        }

        if (!activa && id != 0 && await bd.SesionesCaja.AnyAsync(s => s.CajaId == id && s.Estado == EstadoSesionCaja.Abierta))
            throw new InvalidOperationException("No se puede desactivar una caja con el turno abierto. Haz primero el Corte Z.");

        caja.Nombre = nombre;
        caja.TerminalId = terminalId;
        caja.Activa = activa;
        if (id == 0) bd.Cajas.Add(caja);

        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = "GuardarCaja", Detalle = nombre });
        await bd.SaveChangesAsync();
        return caja;
    }

    // ===================== Turnos =====================

    public async Task<SesionCaja?> ObtenerSesionAbiertaAsync(int cajaId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.SesionesCaja.AsNoTracking()
            .Include(s => s.Caja)
            .Include(s => s.UsuarioApertura)
            .FirstOrDefaultAsync(s => s.CajaId == cajaId && s.Estado == EstadoSesionCaja.Abierta);
    }

    /// <summary>Inicio de caja: registra el fondo con el que arranca el turno.</summary>
    public async Task<SesionCaja> AbrirSesionAsync(int cajaId, decimal fondoInicial, int usuarioId, int? terminalId = null)
    {
        if (fondoInicial < 0) throw new InvalidOperationException("El fondo inicial no puede ser negativo.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var caja = await bd.Cajas.FindAsync(cajaId) ?? throw new InvalidOperationException("La caja no existe.");
        if (!caja.Activa) throw new InvalidOperationException("La caja está desactivada.");

        if (await bd.SesionesCaja.AnyAsync(s => s.CajaId == cajaId && s.Estado == EstadoSesionCaja.Abierta))
            throw new InvalidOperationException($"La caja \"{caja.Nombre}\" ya tiene un turno abierto.");

        var sesion = new SesionCaja
        {
            CajaId = cajaId,
            UsuarioAperturaId = usuarioId,
            FondoInicial = fondoInicial,
        };
        bd.SesionesCaja.Add(sesion);
        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioId, TerminalId = terminalId, Accion = "AbrirCaja", Detalle = $"{caja.Nombre}, fondo ${fondoInicial:0.00}",
        });

        try
        {
            await bd.SaveChangesAsync();
        }
        catch (DbUpdateException error) when (error.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Otra PC abrió esta misma caja en el mismo instante.
            throw new InvalidOperationException($"La caja \"{caja.Nombre}\" ya tiene un turno abierto.");
        }
        return sesion;
    }

    /// <summary>Entrada (agregar cambio) o salida (retiro, pago a proveedor) de efectivo.</summary>
    public async Task<MovimientoCaja> RegistrarMovimientoAsync(int sesionId, TipoMovimientoCaja tipo, decimal monto, string motivo,
        int usuarioId, int? terminalId = null)
    {
        motivo = motivo.Trim();
        if (monto <= 0) throw new InvalidOperationException("El monto debe ser mayor a cero.");
        if (motivo.Length == 0) throw new InvalidOperationException("Escribe el motivo del movimiento.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var sesion = await BloquearSesionAbiertaAsync(bd, sesionId);

        if (tipo == TipoMovimientoCaja.Salida)
        {
            var disponible = await CalcularEfectivoEsperadoAsync(bd, sesion);
            if (monto > disponible)
                // Sin decir cuánto hay: el cajero no debe saberlo antes de contar.
                throw new InvalidOperationException("No hay suficiente efectivo en caja para ese retiro.");
        }

        var movimiento = new MovimientoCaja
        {
            SesionCajaId = sesionId, Tipo = tipo, Monto = monto, Motivo = motivo, UsuarioId = usuarioId,
        };
        bd.MovimientosCaja.Add(movimiento);
        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioId, TerminalId = terminalId,
            Accion = tipo == TipoMovimientoCaja.Entrada ? "EntradaEfectivo" : "RetiroEfectivo",
            Detalle = $"${monto:0.00} - {motivo}",
        });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return movimiento;
    }

    /// <summary>Corte X: reporte del turno abierto. No cambia nada.</summary>
    public async Task<ReporteCorte> GenerarCorteXAsync(int sesionId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var sesion = await bd.SesionesCaja.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sesionId)
            ?? throw new InvalidOperationException("El turno no existe.");
        return await ConstruirReporteAsync(bd, sesion.Id);
    }

    /// <summary>
    /// Corte Z: se captura el arqueo (conteo físico), se calcula la diferencia y el turno queda cerrado.
    /// </summary>
    /// <param name="arqueo">Cantidad de piezas por denominación (las que vengan en 0 se pueden omitir).</param>
    /// <param name="vouchers">Suma de los vouchers de la terminal; null si no se capturó.</param>
    public async Task<ReporteCorte> CerrarSesionAsync(int sesionId, IEnumerable<LineaArqueo> arqueo, int usuarioId,
        string? observaciones, int? terminalId = null, decimal? vouchers = null)
    {
        if (vouchers < 0) throw new InvalidOperationException("El total de los vouchers no puede ser negativo.");
        var lineas = arqueo.Where(a => a.Cantidad != 0).ToList();
        if (lineas.Any(a => a.Cantidad < 0)) throw new InvalidOperationException("Las cantidades del arqueo no pueden ser negativas.");
        if (lineas.Any(a => !Denominaciones.Contains(a.Denominacion))) throw new InvalidOperationException("Hay una denominación no válida.");
        if (lineas.GroupBy(a => a.Denominacion).Any(g => g.Count() > 1)) throw new InvalidOperationException("Hay denominaciones repetidas.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var sesion = await BloquearSesionAbiertaAsync(bd, sesionId);

        var esperado = await CalcularEfectivoEsperadoAsync(bd, sesion);
        var contado = lineas.Sum(a => a.Importe);

        sesion.EfectivoEsperado = esperado;
        sesion.EfectivoContado = contado;
        sesion.Diferencia = contado - esperado;
        var tarjeta = await bd.Pagos.Where(p => p.SesionCajaId == sesion.Id && p.FormaPago == FormaPago.Tarjeta)
            .SumAsync(p => (decimal?)p.Monto) ?? 0;
        sesion.TarjetaEsperado = tarjeta;
        sesion.TarjetaContado = vouchers;
        sesion.Observaciones = string.IsNullOrWhiteSpace(observaciones) ? null : observaciones.Trim();
        sesion.UsuarioCierreId = usuarioId;
        sesion.FechaCierre = DateTime.UtcNow;
        sesion.Estado = EstadoSesionCaja.Cerrada;
        foreach (var linea in lineas)
            bd.Arqueos.Add(new Arqueo { SesionCajaId = sesion.Id, Denominacion = linea.Denominacion, Cantidad = linea.Cantidad });

        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioId, TerminalId = terminalId, Accion = "CorteZ",
            Detalle = $"Turno {sesion.Id}: esperado ${esperado:0.00}, contado ${contado:0.00}, diferencia ${contado - esperado:0.00}" +
                      (vouchers is null ? "" : $". Tarjeta: sistema ${tarjeta:0.00}, vouchers ${vouchers:0.00}"),
        });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();

        return await ConstruirReporteAsync(bd, sesion.Id);
    }

    // ===================== Consultas =====================

    public async Task<ReporteCorte> ObtenerReporteAsync(int sesionId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await ConstruirReporteAsync(bd, sesionId);
    }

    public async Task<List<LineaMovimiento>> ObtenerMovimientosAsync(int sesionId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.MovimientosCaja.AsNoTracking()
            .Where(m => m.SesionCajaId == sesionId)
            .OrderBy(m => m.Fecha)
            .Select(m => new LineaMovimiento(m.Fecha, m.Tipo, m.Monto, m.Motivo, m.Usuario!.Nombre))
            .ToListAsync();
    }

    /// <summary>Historial de turnos que se abrieron entre dos fechas locales (incluye ambos días).</summary>
    public async Task<List<ResumenSesion>> ObtenerHistorialAsync(DateTime desdeLocal, DateTime hastaLocal, int? cajaId = null)
    {
        var desde = desdeLocal.Date.ToUniversalTime();
        var hasta = hastaLocal.Date.AddDays(1).ToUniversalTime();

        await using var bd = await _fabrica.CreateDbContextAsync();
        var consulta = bd.SesionesCaja.AsNoTracking().Where(s => s.FechaApertura >= desde && s.FechaApertura < hasta);
        if (cajaId is not null) consulta = consulta.Where(s => s.CajaId == cajaId);

        return await consulta
            .OrderByDescending(s => s.FechaApertura)
            .Select(s => new ResumenSesion(
                s.Id, s.Caja!.Nombre, s.UsuarioApertura!.Nombre, s.FechaApertura,
                s.UsuarioCierre != null ? s.UsuarioCierre.Nombre : null, s.FechaCierre, s.Estado, s.FondoInicial,
                bd.Pagos.Where(p => p.SesionCajaId == s.Id).Sum(p => (decimal?)p.Monto) ?? 0,
                s.EfectivoEsperado, s.EfectivoContado, s.Diferencia, s.TarjetaContado - s.TarjetaEsperado))
            .ToListAsync();
    }

    // ===================== Cálculos internos =====================

    internal static async Task<SesionCaja> BloquearSesionAbiertaAsync(ContextoPos bd, int sesionId)
    {
        // "SELECT *" no trae la columna oculta xmin (VersionFila); se pide explícitamente.
        var sesion = await bd.SesionesCaja
            .FromSql($"SELECT *, xmin FROM sesiones_caja WHERE id = {sesionId} FOR UPDATE")
            .SingleOrDefaultAsync()
            ?? throw new InvalidOperationException("El turno de caja no existe.");

        if (sesion.Estado != EstadoSesionCaja.Abierta)
            throw new InvalidOperationException("Este turno ya está cerrado (ya se hizo el Corte Z).");
        return sesion;
    }

    /// <summary>Fondo + ventas en efectivo + entradas − salidas.</summary>
    private static async Task<decimal> CalcularEfectivoEsperadoAsync(ContextoPos bd, SesionCaja sesion)
    {
        var ventasEfectivo = await bd.Pagos
            .Where(p => p.SesionCajaId == sesion.Id && p.FormaPago == FormaPago.Efectivo)
            .SumAsync(p => (decimal?)p.Monto) ?? 0;
        var entradas = await bd.MovimientosCaja
            .Where(m => m.SesionCajaId == sesion.Id && m.Tipo == TipoMovimientoCaja.Entrada)
            .SumAsync(m => (decimal?)m.Monto) ?? 0;
        var salidas = await bd.MovimientosCaja
            .Where(m => m.SesionCajaId == sesion.Id && m.Tipo == TipoMovimientoCaja.Salida)
            .SumAsync(m => (decimal?)m.Monto) ?? 0;

        return sesion.FondoInicial + ventasEfectivo + entradas - salidas;
    }

    private static async Task<ReporteCorte> ConstruirReporteAsync(ContextoPos bd, int sesionId)
    {
        var sesion = await bd.SesionesCaja.AsNoTracking()
            .Include(s => s.Caja).ThenInclude(c => c!.Terminal)
            .Include(s => s.UsuarioApertura)
            .Include(s => s.UsuarioCierre)
            .Include(s => s.Arqueos)
            .FirstOrDefaultAsync(s => s.Id == sesionId)
            ?? throw new InvalidOperationException("El turno no existe.");

        var pagos = await bd.Pagos.AsNoTracking().Where(p => p.SesionCajaId == sesionId).ToListAsync();
        var movimientos = await bd.MovimientosCaja.AsNoTracking().Include(m => m.Usuario)
            .Where(m => m.SesionCajaId == sesionId).OrderBy(m => m.Fecha).ToListAsync();

        // Pedidos cobrados en este turno, con sus renglones y modificadores.
        var pedidos = await bd.Pedidos.AsNoTracking()
            .Include(p => p.Detalles).ThenInclude(d => d.Modificadores)
            .Include(p => p.Detalles).ThenInclude(d => d.Producto).ThenInclude(pr => pr!.Categoria)
            .Where(p => p.SesionCajaId == sesionId && p.Estado == EstadoPedido.Pagado)
            .ToListAsync();
        var cancelaciones = await bd.Cancelaciones.CountAsync(c => c.Pedido!.SesionCajaId == sesionId);

        var renglones = pedidos.SelectMany(p => p.Detalles).Where(d => d.Estado != EstadoDetalle.Cancelado)
            .Select(d => new
            {
                d.NombreProducto,
                Categoria = d.Producto?.Categoria?.Nombre ?? "Sin categoría",
                d.Cantidad,
                Importe = d.Cantidad * (d.PrecioUnitario + d.Modificadores.Sum(m => m.Precio)),
            })
            .ToList();

        var ventasEfectivo = pagos.Where(p => p.FormaPago == FormaPago.Efectivo).Sum(p => p.Monto);
        var entradas = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Entrada).Sum(m => m.Monto);
        var salidas = movimientos.Where(m => m.Tipo == TipoMovimientoCaja.Salida).Sum(m => m.Monto);

        return new ReporteCorte
        {
            SesionId = sesion.Id,
            NombreCaja = sesion.Caja!.Nombre,
            NombreTerminal = sesion.Caja.Terminal?.Nombre,
            Estado = sesion.Estado,
            UsuarioApertura = sesion.UsuarioApertura!.Nombre,
            FechaApertura = sesion.FechaApertura,
            UsuarioCierre = sesion.UsuarioCierre?.Nombre,
            FechaCierre = sesion.FechaCierre,

            FondoInicial = sesion.FondoInicial,
            VentasEfectivo = ventasEfectivo,
            Entradas = entradas,
            Salidas = salidas,
            // Cerrado: se usa lo que quedó guardado en el Corte Z. Abierto: se calcula al momento.
            EfectivoEsperado = sesion.EfectivoEsperado ?? sesion.FondoInicial + ventasEfectivo + entradas - salidas,
            EfectivoContado = sesion.EfectivoContado,
            Diferencia = sesion.Diferencia,
            Observaciones = sesion.Observaciones,

            TarjetaEsperado = sesion.TarjetaEsperado ?? pagos.Where(p => p.FormaPago == FormaPago.Tarjeta).Sum(p => p.Monto),
            TarjetaContado = sesion.TarjetaContado,
            VentasPorTipoTarjeta = pagos.Where(p => p.FormaPago == FormaPago.Tarjeta).GroupBy(p => p.TipoTarjeta)
                .Select(g => new VentaPorTipoTarjeta(g.Key, g.Count(), g.Sum(p => p.Monto)))
                .OrderBy(v => v.Tipo is null).ThenBy(v => v.Tipo).ToList(),

            VentasPorFormaPago = pagos.GroupBy(p => p.FormaPago)
                .Select(g => new VentaPorFormaPago(g.Key, g.Count(), g.Sum(p => p.Monto)))
                .OrderBy(v => v.FormaPago).ToList(),
            NumeroTickets = pedidos.Count,
            Descuentos = pedidos.Sum(p => p.Descuento),
            Propinas = pedidos.Sum(p => p.Propina),
            Cancelaciones = cancelaciones,
            VentasPorCategoria = renglones.GroupBy(r => r.Categoria)
                .Select(g => new VentaPorConcepto(g.Key, g.Sum(r => r.Cantidad), g.Sum(r => r.Importe)))
                .OrderByDescending(v => v.Importe).ToList(),
            ProductosMasVendidos = renglones.GroupBy(r => r.NombreProducto)
                .Select(g => new VentaPorConcepto(g.Key, g.Sum(r => r.Cantidad), g.Sum(r => r.Importe)))
                .OrderByDescending(v => v.Cantidad).ThenByDescending(v => v.Importe).Take(10).ToList(),

            Movimientos = movimientos
                .Select(m => new LineaMovimiento(m.Fecha, m.Tipo, m.Monto, m.Motivo, m.Usuario!.Nombre)).ToList(),
            Arqueo = sesion.Arqueos.OrderByDescending(a => a.Denominacion)
                .Select(a => new LineaArqueo(a.Denominacion, a.Cantidad)).ToList(),
        };
    }
}
