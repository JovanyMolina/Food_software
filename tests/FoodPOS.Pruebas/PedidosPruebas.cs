using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class PedidosPruebas
{
    private readonly BaseDatosPruebas _bd;

    public PedidosPruebas(BaseDatosPruebas bd) => _bd = bd;

    // ---------- Ayudantes ----------

    private Task<Mesa> CrearMesaAsync() => _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("M"), null, true, null);

    private async Task<Pedido> AbrirParaLlevarAsync() =>
        await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Cliente"), (await _bd.ObtenerMeseroCompartidoAsync()).Id);

    private async Task<SesionCaja> AbrirCajaAsync(decimal fondo = 500)
    {
        var caja = await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        return await _bd.Caja.AbrirSesionAsync(caja.Id, fondo, (await _bd.ObtenerCajeroCompartidoAsync()).Id);
    }

    private async Task<Pedido> LeerPedidoAsync(int id) => (await _bd.Pedidos.ObtenerPedidoAsync(id))!;

    private async Task<Mesa> LeerMesaAsync(int id)
    {
        await using var bd = await _bd.Fabrica.CreateDbContextAsync();
        return await bd.Mesas.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    // ---------- Abrir ----------

    [Fact]
    public async Task AbrirPedidoEnMesa_LaOcupa_YNoPermiteUnSegundoPedido()
    {
        var mesa = await CrearMesaAsync();
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();

        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), mesero.Id);

        Assert.True(pedido.Folio > 0);
        Assert.Equal(EstadoMesa.Ocupada, (await LeerMesaAsync(mesa.Id)).Estado);
        Assert.Equal(pedido.Id, await _bd.Pedidos.ObtenerPedidoAbiertoDeMesaAsync(mesa.Id));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), mesero.Id));
        Assert.Contains("ya tiene un pedido abierto", error.Message);
    }

    [Fact]
    public async Task VariasPCsAbriendoLaMismaMesa_SoloUnaLoLogra()
    {
        var mesa = await CrearMesaAsync();
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();

        var intentos = Enumerable.Range(1, 6).Select(async _ =>
        {
            try { await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), mesero.Id); return true; }
            catch (InvalidOperationException) { return false; }
        });

        Assert.Equal(1, (await Task.WhenAll(intentos)).Count(exito => exito));
    }

    [Fact]
    public async Task Domicilio_PideDireccion()
    {
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Domicilio, null, "Ana"), mesero.Id));

        var pedido = await _bd.Pedidos.AbrirPedidoAsync(
            new DatosPedidoNuevo(TipoPedido.Domicilio, null, "Ana", "5512345678", "Calle 1 #23"), mesero.Id);
        Assert.Equal("Calle 1 #23", (await LeerPedidoAsync(pedido.Id)).Direccion);
    }

    // ---------- Renglones y totales ----------

    [Fact]
    public async Task ProductoIgual_SeAcumula_YConExtrasDistintos_VaEnOtroRenglon()
    {
        var categoria = await _bd.CrearCategoriaAsync();
        var hamburguesa = await _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            CategoriaId = categoria.Id, Nombre = BaseDatosPruebas.Unico("Hamburguesa"), Precio = 100,
            Modificadores = { new DatosModificador(0, "Extra queso", 15) },
        }, null);
        var queso = (await _bd.Catalogo.ObtenerProductoAsync(hamburguesa.Id))!.Modificadores.Single();
        var pedido = await AbrirParaLlevarAsync();

        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, hamburguesa.Id, 1);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, hamburguesa.Id, 2);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, hamburguesa.Id, 1, new[] { queso.Id });
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, hamburguesa.Id, 1, notas: "sin cebolla");

        var leido = await LeerPedidoAsync(pedido.Id);
        Assert.Equal(3, leido.Detalles.Count);
        Assert.Equal(3, leido.Detalles[0].Cantidad);
        Assert.Equal(115, ServicioPedidos.Importe(leido.Detalles[1]));
        Assert.Equal(515, leido.Subtotal);       // 300 + 115 + 100
        Assert.Equal(515, leido.Total);
        Assert.Equal(71.03m, leido.Impuestos);   // IVA incluido: 515 × 0.16 / 1.16
    }

    [Fact]
    public async Task DosPCsAgregandoAlMismoPedido_NoSePierdeNinguno()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25
        var pedido = await AbrirParaLlevarAsync();

        await Task.WhenAll(Enumerable.Range(1, 10).Select(_ => _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1)));

        var leido = await LeerPedidoAsync(pedido.Id);
        Assert.Equal(10, Assert.Single(leido.Detalles).Cantidad);
        Assert.Equal(250, leido.Total);
    }

    [Fact]
    public async Task RenglonPendiente_SeCambiaYSeQuita_PeroEnviado_No()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await AbrirParaLlevarAsync();
        var detalle = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);

        await _bd.Pedidos.CambiarCantidadAsync(detalle.Id, 4);
        Assert.Equal(100, (await LeerPedidoAsync(pedido.Id)).Total);

        await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, (await _bd.ObtenerMeseroCompartidoAsync()).Id);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.QuitarRenglonAsync(detalle.Id));
        Assert.Contains("ya se envió a cocina", error.Message);

        var otro = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);
        await _bd.Pedidos.QuitarRenglonAsync(otro.Id);
        Assert.Single((await LeerPedidoAsync(pedido.Id)).Detalles);
    }

    // ---------- Cocina e inventario ----------

    [Fact]
    public async Task EnviarACocina_DescuentaInventario_YCancelarConAutorizacion_LoRegresa()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 10, stockMinimo: 2);
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var pedido = await AbrirParaLlevarAsync();
        var detalle = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 3);

        Assert.Equal(10, (await _bd.LeerProductoAsync(producto.Id)).Existencia); // aún no va a cocina
        var enviados = await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, mesero.Id);
        Assert.Single(enviados);
        Assert.Equal(7, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        Assert.Empty(await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, mesero.Id)); // no se manda dos veces

        // Un cajero no puede autorizar.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Pedidos.CancelarRenglonAsync(detalle.Id, "Se quemó", mesero.Id, cajero.Id));
        Assert.Contains("administrador", error.Message);

        await _bd.Pedidos.CancelarRenglonAsync(detalle.Id, "Se quemó", mesero.Id, admin.Id);

        Assert.Equal(10, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        var leido = await LeerPedidoAsync(pedido.Id);
        Assert.Equal(EstadoDetalle.Cancelado, leido.Detalles.Single().Estado);
        Assert.Equal(0, leido.Total);
        await using var bd = await _bd.Fabrica.CreateDbContextAsync();
        var cancelacion = await bd.Cancelaciones.SingleAsync(c => c.PedidoDetalleId == detalle.Id);
        Assert.Equal(admin.Id, cancelacion.AutorizoId);
    }

    [Fact]
    public async Task VentaQueLlegaAlMinimo_GeneraAlerta()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 5, stockMinimo: 2);
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 3);

        await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, (await _bd.ObtenerMeseroCompartidoAsync()).Id);

        Assert.Contains("quedan 2", Assert.Single(await _bd.AlertasDeAsync(producto.Id)).Mensaje);
    }

    [Fact]
    public async Task CancelarPedidoConProductosEnCocina_PideAutorizacion_YLiberaLaMesa()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 10);
        var mesa = await CrearMesaAsync();
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), mesero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);
        await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, mesero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1); // pendiente

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CancelarPedidoAsync(pedido.Id, "Se fueron", mesero.Id, null));
        await _bd.Pedidos.CancelarPedidoAsync(pedido.Id, "Se fueron", mesero.Id, admin.Id);

        var leido = await LeerPedidoAsync(pedido.Id);
        Assert.Equal(EstadoPedido.Cancelado, leido.Estado);
        Assert.All(leido.Detalles, d => Assert.Equal(EstadoDetalle.Cancelado, d.Estado));
        Assert.Equal(10, (await _bd.LeerProductoAsync(producto.Id)).Existencia); // solo regresó lo enviado
        Assert.Equal(EstadoMesa.Libre, (await LeerMesaAsync(mesa.Id)).Estado);
        Assert.Null(await _bd.Pedidos.ObtenerPedidoAbiertoDeMesaAsync(mesa.Id));
    }

    [Fact]
    public async Task CancelarPedidoSinNadaEnCocina_NoPideAutorizacion()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);

        await _bd.Pedidos.CancelarPedidoAsync(pedido.Id, null, (await _bd.ObtenerMeseroCompartidoAsync()).Id, null);

        Assert.Equal(EstadoPedido.Cancelado, (await LeerPedidoAsync(pedido.Id)).Estado);
    }

    [Fact]
    public async Task CambiarDeMesa_LiberaLaAnteriorYOcupaLaNueva()
    {
        var mesa1 = await CrearMesaAsync();
        var mesa2 = await CrearMesaAsync();
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa1.Id), mesero.Id);

        await _bd.Pedidos.CambiarMesaAsync(pedido.Id, mesa2.Id);

        Assert.Equal(EstadoMesa.Libre, (await LeerMesaAsync(mesa1.Id)).Estado);
        Assert.Equal(EstadoMesa.Ocupada, (await LeerMesaAsync(mesa2.Id)).Estado);
        Assert.Equal(pedido.Id, await _bd.Pedidos.ObtenerPedidoAbiertoDeMesaAsync(mesa2.Id));

        var otro = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa1.Id), mesero.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CambiarMesaAsync(otro.Id, mesa2.Id));
    }

    // ---------- Cobro ----------

    [Fact]
    public async Task CobroMixto_GuardaSoloLoAplicado_YDaCambio()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 20); // $25
        var mesa = await CrearMesaAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync(500);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 4); // $100, sin enviar a cocina

        // Paga $40 con tarjeta y entrega un billete de $100: cambio $40.
        var resultado = await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
            new[] { new PagoCapturado(FormaPago.Tarjeta, 40, "1234", TipoTarjeta.Credito), new PagoCapturado(FormaPago.Efectivo, 100) }, cajero.Id);

        Assert.Equal(100, resultado.Total);
        Assert.Equal(40, resultado.Cambio);
        var leido = await LeerPedidoAsync(pedido.Id);
        Assert.Equal(EstadoPedido.Pagado, leido.Estado);
        Assert.Equal(60, leido.Pagos.Single(p => p.FormaPago == FormaPago.Efectivo).Monto);
        Assert.Equal(40, leido.Pagos.Single(p => p.FormaPago == FormaPago.Tarjeta).Monto);
        Assert.Equal(EstadoMesa.Libre, (await LeerMesaAsync(mesa.Id)).Estado);
        Assert.Equal(16, (await _bd.LeerProductoAsync(producto.Id)).Existencia); // se descontó al cobrar

        var corte = await _bd.Caja.GenerarCorteXAsync(sesion.Id);
        Assert.Equal(560, corte.EfectivoEsperado);
        Assert.Equal(100, corte.TotalVentas);
        Assert.Equal(1, corte.NumeroTickets);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1));
    }

    [Fact]
    public async Task Cobro_ConDescuentoYPropina()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 4); // $100

        var resultado = await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 10, 15,
            new[] { new PagoCapturado(FormaPago.Efectivo, 105) }, cajero.Id);

        Assert.Equal(105, resultado.Total);
        Assert.Equal(0, resultado.Cambio);
        var leido = await LeerPedidoAsync(pedido.Id);
        Assert.Equal(100, leido.Subtotal);
        Assert.Equal(10, leido.Descuento);
        Assert.Equal(15, leido.Propina);
        Assert.Equal(12.41m, leido.Impuestos); // IVA de lo cobrado (90): 90 × 0.16 / 1.16
    }

    [Theory]
    [InlineData(null, "1234", "crédito o débito")]
    [InlineData(TipoTarjeta.Debito, null, "3 o 4 dígitos")]
    [InlineData(TipoTarjeta.Debito, "12", "3 o 4 dígitos")]
    [InlineData(TipoTarjeta.Debito, "12a4", "3 o 4 dígitos")]
    [InlineData(TipoTarjeta.Debito, "4111111111111111", "3 o 4 dígitos")] // nunca el número completo
    public async Task Cobro_ConTarjeta_PideTipoYTerminacion(TipoTarjeta? tipo, string? terminacion, string mensaje)
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
            new[] { new PagoCapturado(FormaPago.Tarjeta, 25, terminacion, tipo) }, cajero.Id));
        Assert.Contains(mensaje, error.Message);
        Assert.Equal(EstadoPedido.Abierto, (await LeerPedidoAsync(pedido.Id)).Estado);
    }

    [Fact]
    public async Task Cobro_RechazaPagosIncompletosOTarjetaDeMas()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 4); // $100

        var falta = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
            new[] { new PagoCapturado(FormaPago.Efectivo, 90) }, cajero.Id));
        Assert.Contains("Faltan $10.00", falta.Message);

        var tarjeta = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
            new[] { new PagoCapturado(FormaPago.Tarjeta, 120, "1234", TipoTarjeta.Credito) }, cajero.Id));
        Assert.Contains("no se da cambio", tarjeta.Message);

        Assert.Equal(EstadoPedido.Abierto, (await LeerPedidoAsync(pedido.Id)).Estado);
    }

    [Fact]
    public async Task MeseroNoCobra_YConCajaCerradaTampocoSePuede()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();
        var sesion = await AbrirCajaAsync(100);
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);
        var pago = new[] { new PagoCapturado(FormaPago.Efectivo, 25) };

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, pago, mesero.Id));

        await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, pago, cajero.Id));
        Assert.Contains("Corte Z", error.Message);
    }

    [Fact]
    public async Task PedidosAbiertos_SeListanConSusTotales()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await AbrirParaLlevarAsync();
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);

        var fila = Assert.Single(await _bd.Pedidos.ObtenerPedidosAbiertosAsync(), p => p.Id == pedido.Id);
        Assert.Equal(50, fila.Total);
        Assert.Equal(1, fila.PorEnviar);
    }
}
