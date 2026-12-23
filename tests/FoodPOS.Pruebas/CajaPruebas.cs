using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class CajaPruebas
{
    private readonly BaseDatosPruebas _bd;

    public CajaPruebas(BaseDatosPruebas bd) => _bd = bd;

    // ---------- Ayudantes ----------

    private async Task<(Caja caja, Usuario cajero)> PrepararAsync()
    {
        var caja = await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        return (caja, await _bd.ObtenerCajeroCompartidoAsync());
    }

    /// <summary>
    /// Simula un pedido ya cobrado en el turno (la fase 4 hará esto desde la pantalla de ventas).
    /// pagos: forma de pago y monto aplicado (sin el cambio).
    /// </summary>
    private async Task CrearVentaCobradaAsync(int sesionId, int meseroId, Producto producto, decimal cantidad,
        decimal propina, params (FormaPago forma, decimal monto)[] pagos)
    {
        await using var bd = await _bd.Fabrica.CreateDbContextAsync();
        var subtotal = producto.Precio * cantidad;
        var pedido = new Pedido
        {
            SesionCajaId = sesionId, Tipo = TipoPedido.ParaLlevar, MeseroId = meseroId, Estado = EstadoPedido.Pagado,
            Subtotal = subtotal, Propina = propina, Total = subtotal + propina, FechaCierre = DateTime.UtcNow,
            Detalles = { new PedidoDetalle { ProductoId = producto.Id, NombreProducto = producto.Nombre, Cantidad = cantidad, PrecioUnitario = producto.Precio } },
        };
        foreach (var (forma, monto) in pagos)
            pedido.Pagos.Add(new Pago { SesionCajaId = sesionId, FormaPago = forma, Monto = monto });
        bd.Pedidos.Add(pedido);
        await bd.SaveChangesAsync();
    }

    // ---------- Apertura ----------

    [Fact]
    public async Task AbrirCaja_RegistraElFondoYSoloPermiteUnTurno()
    {
        var (caja, cajero) = await PrepararAsync();

        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 1500, cajero.Id);

        Assert.Equal(1500, sesion.FondoInicial);
        var abierta = await _bd.Caja.ObtenerSesionAbiertaAsync(caja.Id);
        Assert.Equal(sesion.Id, abierta?.Id);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id));
        Assert.Contains("ya tiene un turno abierto", error.Message);
    }

    [Fact]
    public async Task DosPCsAbriendoLaMismaCajaAlMismoTiempo_SoloUnaLoLogra()
    {
        var (caja, cajero) = await PrepararAsync();

        var intentos = Enumerable.Range(1, 6).Select(async _ =>
        {
            try { await _bd.Caja.AbrirSesionAsync(caja.Id, 500, cajero.Id); return true; }
            catch (InvalidOperationException) { return false; }
        });
        var resultados = await Task.WhenAll(intentos);

        Assert.Equal(1, resultados.Count(exito => exito));
    }

    [Fact]
    public async Task FondoNegativo_SeRechaza()
    {
        var (caja, cajero) = await PrepararAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Caja.AbrirSesionAsync(caja.Id, -1, cajero.Id));
    }

    // ---------- Movimientos ----------

    [Fact]
    public async Task EfectivoEsperado_EsFondoMasVentasEnEfectivoMasEntradasMenosSalidas()
    {
        var (caja, cajero) = await PrepararAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 1000, cajero.Id);

        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, producto, 4, 0, (FormaPago.Efectivo, 100));       // +100 efectivo
        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, producto, 2, 0, (FormaPago.Tarjeta, 50));         // tarjeta: no cuenta
        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, producto, 2, 0, (FormaPago.Efectivo, 20), (FormaPago.Transferencia, 30)); // +20
        await _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Entrada, 200, "Cambio", cajero.Id);  // +200
        await _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Salida, 300, "Pago a proveedor de hielo", cajero.Id); // −300

        var corteX = await _bd.Caja.GenerarCorteXAsync(sesion.Id);

        Assert.True(corteX.EsParcial);
        Assert.Equal(120, corteX.VentasEfectivo);
        Assert.Equal(1000 + 120 + 200 - 300, corteX.EfectivoEsperado);
        Assert.Equal(200, corteX.TotalVentas);
        Assert.Equal(3, corteX.NumeroTickets);
        Assert.Equal(66.67m, corteX.TicketPromedio);
        Assert.Equal(3, corteX.VentasPorFormaPago.Count);
        Assert.Equal(2, corteX.Movimientos.Count);
    }

    [Fact]
    public async Task RetiroMayorAlEfectivoDisponible_SeRechaza()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 500, cajero.Id);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Salida, 501, "Retiro", cajero.Id));
        Assert.Contains("No hay suficiente efectivo", error.Message);
        Assert.DoesNotContain("$", error.Message); // no le dice al cajero cuánto hay

        await _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Salida, 500, "Retiro total", cajero.Id);
    }

    [Fact]
    public async Task MovimientoSinMotivo_SeRechaza()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 500, cajero.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Entrada, 50, "  ", cajero.Id));
    }

    // ---------- Cortes ----------

    [Fact]
    public async Task CorteX_NoCierraLaCaja()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 500, cajero.Id);

        await _bd.Caja.GenerarCorteXAsync(sesion.Id);

        Assert.NotNull(await _bd.Caja.ObtenerSesionAbiertaAsync(caja.Id));
    }

    [Fact]
    public async Task CorteZ_CalculaFaltanteConElArqueoYCierraElTurno()
    {
        var (caja, cajero) = await PrepararAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 1000, cajero.Id);
        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, producto, 10, 25, (FormaPago.Efectivo, 275)); // esperado: 1275

        // Se cuentan $1,270: 2×500 + 1×200 + 3×20 + 1×10 → faltan $5.
        var arqueo = new[] { new LineaArqueo(500, 2), new LineaArqueo(200, 1), new LineaArqueo(20, 3), new LineaArqueo(10, 1), new LineaArqueo(1, 0) };
        var corteZ = await _bd.Caja.CerrarSesionAsync(sesion.Id, arqueo, cajero.Id, "Faltaron 5 pesos");

        Assert.False(corteZ.EsParcial);
        Assert.Equal(1275, corteZ.EfectivoEsperado);
        Assert.Equal(1270, corteZ.EfectivoContado);
        Assert.Equal(-5, corteZ.Diferencia);
        Assert.Equal(25, corteZ.Propinas);
        Assert.Equal("Faltaron 5 pesos", corteZ.Observaciones);
        Assert.Equal(4, corteZ.Arqueo.Count); // las de cantidad 0 no se guardan
        Assert.Equal(cajero.Nombre, corteZ.UsuarioCierre);
        Assert.Null(await _bd.Caja.ObtenerSesionAbiertaAsync(caja.Id));
    }

    [Fact]
    public async Task CorteZ_ComparaLosVouchersConLoCobradoConTarjeta_YSeEncuentraElTicket()
    {
        var (caja, cajero) = await PrepararAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);
        var ids = new List<int>();
        foreach (var (cantidad, terminacion, tipo) in new[] { (1, "7001", TipoTarjeta.Credito), (3, "7002", TipoTarjeta.Debito) })
        {
            var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
            await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, cantidad);
            await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
                new[] { new PagoCapturado(FormaPago.Tarjeta, 25 * cantidad, terminacion, tipo) }, cajero.Id);
            ids.Add(pedido.Id);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null, vouchers: -1));
        // Se perdió el voucher de $25.
        var corte = await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null, vouchers: 75);
        Assert.Equal(0, corte.Diferencia); // el efectivo sí cuadra
        Assert.Equal(100, corte.TarjetaEsperado);
        Assert.Equal(-25, corte.TarjetaDiferencia);
        Assert.Equal(new[] { ("Crédito", 25m), ("Débito", 75m) }, corte.VentasPorTipoTarjeta.Select(t => (t.Nombre, t.Monto)));
        var resumen = (await _bd.Caja.ObtenerHistorialAsync(DateTime.Today.AddDays(-1), DateTime.Today, caja.Id)).Single();
        Assert.Equal(-25, resumen.TarjetaDiferencia);

        // Aclaración: se busca por terminación o por monto.
        var ayer = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        var hoy = DateOnly.FromDateTime(DateTime.Today.AddDays(1));
        var ticket = Assert.Single(await _bd.Reportes.BuscarTicketsAsync(ayer, hoy, referencia: "7002"));
        Assert.Equal(ids[1], ticket.PedidoId);
        Assert.Equal("Débito 7002", ticket.FormaPago);
        Assert.Contains(await _bd.Reportes.BuscarTicketsAsync(ayer, hoy, monto: 75), t => t.PedidoId == ids[1]);
        Assert.Empty(await _bd.Reportes.BuscarTicketsAsync(ayer, hoy, referencia: "7001", monto: 75));
    }

    [Fact]
    public async Task CorteZ_ConSobrante_DiferenciaPositiva()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);

        var corteZ = await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(50, 2), new LineaArqueo(0.5m, 4) }, cajero.Id, null);

        Assert.Equal(102, corteZ.EfectivoContado);
        Assert.Equal(2, corteZ.Diferencia);
    }

    [Fact]
    public async Task TurnoCerrado_NoAceptaMovimientosNiOtroCorteZ()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);
        await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Entrada, 10, "tarde", cajero.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.CerrarSesionAsync(sesion.Id, Array.Empty<LineaArqueo>(), cajero.Id, null));
    }

    [Fact]
    public async Task DespuesDelCorteZ_SePuedeAbrirUnTurnoNuevo()
    {
        var (caja, cajero) = await PrepararAsync();
        var primero = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);
        await _bd.Caja.CerrarSesionAsync(primero.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null);

        var segundo = await _bd.Caja.AbrirSesionAsync(caja.Id, 300, cajero.Id);

        Assert.NotEqual(primero.Id, segundo.Id);
    }

    [Fact]
    public async Task DenominacionInvalida_SeRechaza()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(300, 1) }, cajero.Id, null));
    }

    [Fact]
    public async Task Reporte_AgrupaPorCategoriaYProducto()
    {
        var (caja, cajero) = await PrepararAsync();
        var refresco = await _bd.CrearProductoAsync(controlarInventario: false);
        var tacos = await _bd.CrearProductoAsync(controlarInventario: false);
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 0, cajero.Id);
        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, refresco, 3, 0, (FormaPago.Efectivo, 75));
        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, tacos, 1, 0, (FormaPago.Tarjeta, 25));
        await CrearVentaCobradaAsync(sesion.Id, cajero.Id, refresco, 1, 0, (FormaPago.Efectivo, 25));

        var reporte = await _bd.Caja.GenerarCorteXAsync(sesion.Id);

        Assert.Equal(refresco.Nombre, reporte.ProductosMasVendidos[0].Nombre);
        Assert.Equal(4, reporte.ProductosMasVendidos[0].Cantidad);
        Assert.Equal(100, reporte.ProductosMasVendidos[0].Importe);
        Assert.Equal(2, reporte.VentasPorCategoria.Count);
    }

    // ---------- Cajas ----------

    [Fact]
    public async Task UnaPC_SoloPuedeTenerUnaCaja()
    {
        var terminal = await new ServicioTerminales(_bd.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("PC"));
        await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja A"), terminal.Id, true, null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja B"), terminal.Id, true, null));
        Assert.Contains("ya tiene asignada", error.Message);
        Assert.NotNull(await _bd.Caja.ObtenerCajaDeTerminalAsync(terminal.Id));
    }

    [Fact]
    public async Task NombreDeCajaMuyLargo_DaUnMensajeClaro()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.GuardarCajaAsync(0, new string('X', 41), null, true, null));
        Assert.Contains("máximo 40", error.Message);
    }

    [Fact]
    public async Task NoSeDesactivaUnaCajaConTurnoAbierto()
    {
        var (caja, cajero) = await PrepararAsync();
        await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Caja.GuardarCajaAsync(caja.Id, caja.Nombre, null, false, null));
    }

    [Fact]
    public async Task Historial_IncluyeLosTurnosDeHoy()
    {
        var (caja, cajero) = await PrepararAsync();
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);
        await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null);

        var historial = await _bd.Caja.ObtenerHistorialAsync(DateTime.Today, DateTime.Today, caja.Id);

        var fila = Assert.Single(historial);
        Assert.Equal(EstadoSesionCaja.Cerrada, fila.Estado);
        Assert.Equal(0, fila.Diferencia);
    }
}
