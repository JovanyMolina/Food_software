using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class InsumosPruebas
{
    private readonly BaseDatosPruebas _bd;

    public InsumosPruebas(BaseDatosPruebas bd) => _bd = bd;

    /// <summary>Un "taco" (sin inventario propio) que lleva 0.1 kg de carne y 2 tortillas.</summary>
    private async Task<(Producto Taco, Insumo Carne, Insumo Tortilla)> TacoConRecetaAsync(decimal carne = 10, decimal tortillas = 100)
    {
        var taco = await _bd.CrearProductoAsync(controlarInventario: false);
        var insumoCarne = await _bd.CrearInsumoAsync(existencia: carne, costo: 150);
        var insumoTortilla = await _bd.CrearInsumoAsync(existencia: tortillas, costo: 0.5m, unidad: "pza");
        await _bd.Insumos.GuardarRecetaAsync(taco.Id, new[]
        {
            new IngredienteReceta(insumoCarne.Id, 0.1m),
            new IngredienteReceta(insumoTortilla.Id, 2),
        }, null);
        return (taco, insumoCarne, insumoTortilla);
    }

    // ---------- Recetas y ventas ----------

    [Fact]
    public async Task EnviarACocina_DescuentaInsumosDeLaReceta_YCancelarLosRegresa()
    {
        var (taco, carne, tortilla) = await TacoConRecetaAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();

        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Ana"), cajero.Id);
        var renglon = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, taco.Id, 3);
        await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, cajero.Id);

        Assert.Equal(9.7m, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);
        Assert.Equal(94, (await _bd.LeerInsumoAsync(tortilla.Id)).Existencia);
        var movimiento = Assert.Single(await _bd.Insumos.ObtenerMovimientosAsync(carne.Id), m => m.Tipo == TipoMovimientoInventario.Venta);
        Assert.Equal(-0.3m, movimiento.Cantidad);
        Assert.Contains($"Pedido {pedido.Folio}", movimiento.Referencia);

        await _bd.Pedidos.CancelarRenglonAsync(renglon.Id, "Se quemó", cajero.Id, admin.Id);

        Assert.Equal(10, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);
        Assert.Equal(100, (await _bd.LeerInsumoAsync(tortilla.Id)).Existencia);
    }

    [Fact]
    public async Task CobrarSinEnviar_TambienDescuentaInsumos_YCancelarElPedidoLosRegresa()
    {
        var (taco, carne, _) = await TacoConRecetaAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var caja = await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 100, cajero.Id);

        var cobrado = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Beto"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(cobrado.Id, taco.Id, 2);
        await _bd.Pedidos.CobrarAsync(cobrado.Id, sesion.Id, 0, 0, new[] { new PagoCapturado(FormaPago.Efectivo, 50) }, cajero.Id);
        Assert.Equal(9.8m, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);

        var cancelado = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Caro"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(cancelado.Id, taco.Id, 5);
        await _bd.Pedidos.EnviarACocinaAsync(cancelado.Id, cajero.Id);
        Assert.Equal(9.3m, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);
        await _bd.Pedidos.CancelarPedidoAsync(cancelado.Id, "Se fue el cliente", cajero.Id, admin.Id);
        Assert.Equal(9.8m, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);
    }

    [Fact]
    public async Task VentasSimultaneasConInsumoCompartido_NoPierdenNingunMovimiento()
    {
        // Dos productos distintos que usan la misma carne, vendidos desde muchas "PCs" a la vez.
        var (taco, carne, _) = await TacoConRecetaAsync(carne: 50, tortillas: 1000);
        var gringa = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 100);
        await _bd.Insumos.GuardarRecetaAsync(gringa.Id, new[] { new IngredienteReceta(carne.Id, 0.2m) }, null);
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();

        var pedidos = new List<int>();
        for (var i = 0; i < 12; i++)
        {
            var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, $"Cliente {i}"), cajero.Id);
            await _bd.Pedidos.AgregarProductoAsync(pedido.Id, taco.Id, 1);
            await _bd.Pedidos.AgregarProductoAsync(pedido.Id, gringa.Id, 1);
            pedidos.Add(pedido.Id);
        }
        await Task.WhenAll(pedidos.Select(id => _bd.Pedidos.EnviarACocinaAsync(id, cajero.Id)));

        // 12 × (0.1 + 0.2) = 3.6 kg
        Assert.Equal(46.4m, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);
        Assert.Equal(88, (await _bd.LeerProductoAsync(gringa.Id)).Existencia);
        Assert.Equal(13, (await _bd.Insumos.ObtenerMovimientosAsync(carne.Id)).Count); // inicial + 12 ventas
    }

    [Fact]
    public async Task Receta_ValidaCantidades_YCalculaElCosto()
    {
        var (taco, carne, tortilla) = await TacoConRecetaAsync();

        var receta = await _bd.Insumos.ObtenerRecetaAsync(taco.Id);
        Assert.Equal(2, receta.Count);
        Assert.Equal(16, ServicioInsumos.CostoReceta(receta)); // 0.1 × 150 + 2 × 0.5
        Assert.Equal(16, (await _bd.Insumos.ObtenerCostosDeRecetasAsync())[taco.Id]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Insumos.GuardarRecetaAsync(taco.Id, new[] { new IngredienteReceta(carne.Id, 0) }, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Insumos.GuardarRecetaAsync(taco.Id, new[] { new IngredienteReceta(carne.Id, 1), new IngredienteReceta(carne.Id, 2) }, null));

        await _bd.Insumos.GuardarRecetaAsync(taco.Id, Array.Empty<IngredienteReceta>(), null);
        Assert.Empty(await _bd.Insumos.ObtenerRecetaAsync(taco.Id));
    }

    [Fact]
    public async Task Insumo_NombreRepetido_SeRechaza()
    {
        var insumo = await _bd.CrearInsumoAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Insumos.GuardarInsumoAsync(new DatosInsumo(0, insumo.Nombre.ToUpper(), "kg", 0, true), null));
    }

    // ---------- Alertas y merma ----------

    [Fact]
    public async Task Merma_DescuentaYAlLlegarAlMinimoAvisa_UnaCompraCierraLaAlerta()
    {
        var aceite = await _bd.CrearInsumoAsync(existencia: 10, minimo: 3, costo: 40, unidad: "l");
        var admin = await _bd.ObtenerAdminCompartidoAsync();

        Assert.Equal(2, await _bd.Insumos.RegistrarMermaAsync(aceite.Id, 8, "Se derramó", admin.Id));
        var alerta = Assert.Single(await _bd.AlertasDeInsumoAsync(aceite.Id), a => !a.Atendida);
        Assert.Contains(aceite.Nombre, alerta.Mensaje);
        Assert.Contains((await _bd.Insumos.ObtenerMovimientosAsync(aceite.Id)), m => m.Tipo == TipoMovimientoInventario.Merma && m.Cantidad == -8);

        await _bd.Compras.RegistrarCompraAsync(new DatosCompra(null, null, null,
            new[] { new RenglonCompraNuevo(aceite.Id, null, 5, 40) }), admin.Id);
        Assert.DoesNotContain(await _bd.AlertasDeInsumoAsync(aceite.Id), a => !a.Atendida);
    }

    // ---------- Compras ----------

    [Fact]
    public async Task Compra_SumaExistencias_YPromediaElCostoDelInsumo()
    {
        var carne = await _bd.CrearInsumoAsync(existencia: 10, costo: 20);
        var refresco = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 4);
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var don = await _bd.Proveedores.GuardarAsync(new DatosProveedor(0, BaseDatosPruebas.Unico("Carnicería"), null, null, null, null, null), admin.Id);

        var compra = await _bd.Compras.RegistrarCompraAsync(new DatosCompra(don.Id, "F-123", null, new[]
        {
            new RenglonCompraNuevo(carne.Id, null, 10, 30),
            new RenglonCompraNuevo(null, refresco.Id, 24, 12.5m),
        }), admin.Id);

        Assert.Equal(300 + 300, compra.Total);
        Assert.Equal(don.Nombre, compra.Proveedor);
        Assert.Equal(don.Id, compra.ProveedorId);
        var carneDespues = await _bd.LeerInsumoAsync(carne.Id);
        Assert.Equal(20, carneDespues.Existencia);
        Assert.Equal(25, carneDespues.CostoUnitario); // (10 × 20 + 10 × 30) / 20
        Assert.Equal(28, (await _bd.LeerProductoAsync(refresco.Id)).Existencia);

        var articulo = Assert.Single(await _bd.Compras.ObtenerArticulosAsync(), a => a.ProductoId == refresco.Id);
        Assert.Equal(12.5m, articulo.CostoUnitario); // el producto toma el costo de su última compra
        var resumen = Assert.Single(await _bd.Proveedores.ObtenerResumenAsync(), r => r.Proveedor.Id == don.Id);
        Assert.Equal((1, 600m), (resumen.Compras, resumen.TotalComprado));
        var hoy = DateOnly.FromDateTime(DateTime.Now);
        Assert.Contains(await _bd.Compras.ObtenerComprasAsync(hoy, hoy), c => c.Id == compra.Id && c.Renglones.Count == 2);
    }

    [Fact]
    public async Task Compra_ConProductoSinInventario_NoGuardaNada()
    {
        var carne = await _bd.CrearInsumoAsync(existencia: 1, costo: 100);
        var platillo = await _bd.CrearProductoAsync(controlarInventario: false);
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var proveedor = await _bd.Proveedores.GuardarAsync(new DatosProveedor(0, BaseDatosPruebas.Unico("Prov"), null, null, null, null, null), admin.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Compras.RegistrarCompraAsync(new DatosCompra(proveedor.Id, null, null, new[]
        {
            new RenglonCompraNuevo(carne.Id, null, 5, 100),
            new RenglonCompraNuevo(null, platillo.Id, 1, 10),
        }), admin.Id));

        Assert.Equal(1, (await _bd.LeerInsumoAsync(carne.Id)).Existencia);
        Assert.Equal(0, Assert.Single(await _bd.Proveedores.ObtenerResumenAsync(), r => r.Proveedor.Id == proveedor.Id).Compras);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Compras.RegistrarCompraAsync(
            new DatosCompra(null, null, null, Array.Empty<RenglonCompraNuevo>()), admin.Id));
    }

    // ---------- Proveedores ----------

    [Fact]
    public async Task Proveedor_ValidaDatos_NoRepiteNombre_YDesactivadoNoSePuedeUsar()
    {
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var nombre = BaseDatosPruebas.Unico("Tortillería");
        var prov = await _bd.Proveedores.GuardarAsync(new DatosProveedor(0, $"  {nombre} ", "Doña Mary", "555 123 4567", null, "abcd800101xy1", "Entrega lunes"), admin.Id);
        Assert.Equal(nombre, prov.Nombre);
        Assert.Equal("ABCD800101XY1", prov.Rfc);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Proveedores.GuardarAsync(new DatosProveedor(0, nombre.ToUpper(), null, null, null, null, null), admin.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Proveedores.GuardarAsync(new DatosProveedor(0, BaseDatosPruebas.Unico("X"), null, null, "sin-arroba", null, null), admin.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Proveedores.GuardarAsync(new DatosProveedor(0, BaseDatosPruebas.Unico("X"), null, null, null, "ABC", null), admin.Id));

        await _bd.Proveedores.GuardarAsync(
            new DatosProveedor(prov.Id, nombre, "Doña Mary", null, null, null, null, Activo: false), admin.Id);
        Assert.DoesNotContain(await _bd.Proveedores.ObtenerActivosAsync(), p => p.Id == prov.Id);
        var harina = await _bd.CrearInsumoAsync(existencia: 0, costo: 10);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Compras.RegistrarCompraAsync(
            new DatosCompra(prov.Id, null, null, new[] { new RenglonCompraNuevo(harina.Id, null, 1, 10) }), admin.Id));
        Assert.Equal(0, (await _bd.LeerInsumoAsync(harina.Id)).Existencia);
    }

    // ---------- Conteo físico ----------

    [Fact]
    public async Task Conteo_AjustaAloContado_YGuardaLaDiferencia()
    {
        var queso = await _bd.CrearInsumoAsync(existencia: 5, costo: 100);
        var cebolla = await _bd.CrearInsumoAsync(existencia: 3, costo: 20);
        var refresco = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 24);
        var admin = await _bd.ObtenerAdminCompartidoAsync();

        var conteo = await _bd.Compras.RegistrarConteoAsync("Cierre de semana", new[]
        {
            new RenglonConteoNuevo(queso.Id, null, 4.5m),
            new RenglonConteoNuevo(null, refresco.Id, 24),
        }, admin.Id);

        Assert.Equal(4.5m, (await _bd.LeerInsumoAsync(queso.Id)).Existencia);
        Assert.Equal(3, (await _bd.LeerInsumoAsync(cebolla.Id)).Existencia); // no se contó: no cambia
        var renglonQueso = Assert.Single(conteo.Renglones, r => r.InsumoId == queso.Id);
        Assert.Equal(5, renglonQueso.Esperado);
        Assert.Equal(-0.5m, renglonQueso.Diferencia);
        Assert.Equal(-50, renglonQueso.Diferencia * renglonQueso.CostoUnitario);
        Assert.Equal(0, Assert.Single(conteo.Renglones, r => r.ProductoId == refresco.Id).Diferencia);
        Assert.Contains(await _bd.Insumos.ObtenerMovimientosAsync(queso.Id),
            m => m.Tipo == TipoMovimientoInventario.Ajuste && m.Referencia == $"Conteo #{conteo.Id}");
        Assert.Contains(await _bd.Compras.ObtenerConteosAsync(), c => c.Id == conteo.Id && c.Notas == "Cierre de semana");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Compras.RegistrarConteoAsync(null, new[] { new RenglonConteoNuevo(queso.Id, null, -1) }, admin.Id));
    }
}
