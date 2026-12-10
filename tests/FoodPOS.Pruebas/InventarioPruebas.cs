using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class InventarioPruebas
{
    private readonly BaseDatosPruebas _bd;

    public InventarioPruebas(BaseDatosPruebas bd) => _bd = bd;

    [Fact]
    public async Task ProductoSinInventario_NoDescuentaNiCreaAlerta()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);

        var resultado = await _bd.Inventario.DescontarPorVentaAsync(producto.Id, 5, null, "venta");

        Assert.Null(resultado);
        Assert.Equal(0, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        Assert.Empty(await _bd.AlertasDeAsync(producto.Id));
    }

    [Fact]
    public async Task ProductoNuevoConInventario_RegistraExistenciaInicialComoEntrada()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 24, stockMinimo: 6);

        Assert.Equal(24, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        var movimientos = await _bd.Inventario.ObtenerMovimientosAsync(producto.Id);
        var entrada = Assert.Single(movimientos);
        Assert.Equal(TipoMovimientoInventario.Entrada, entrada.Tipo);
        Assert.Equal(24, entrada.Cantidad);
        Assert.Empty(await _bd.AlertasDeAsync(producto.Id));
    }

    [Fact]
    public async Task VenderHastaElMinimo_CreaUnaSolaAlertaYLaActualiza()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 10, stockMinimo: 5);

        await _bd.Inventario.DescontarPorVentaAsync(producto.Id, 4, null, "venta 1"); // quedan 6: sin alerta
        Assert.Empty(await _bd.AlertasDeAsync(producto.Id));

        await _bd.Inventario.DescontarPorVentaAsync(producto.Id, 1, null, "venta 2"); // quedan 5: alerta
        await _bd.Inventario.DescontarPorVentaAsync(producto.Id, 2, null, "venta 3"); // quedan 3: misma alerta

        var alerta = Assert.Single(await _bd.AlertasDeAsync(producto.Id));
        Assert.False(alerta.Atendida);
        Assert.Equal(3, alerta.Existencia);
        Assert.StartsWith("Se está acabando", alerta.Mensaje);
        Assert.Contains("quedan 3", alerta.Mensaje);
    }

    [Fact]
    public async Task LlegarACero_ElMensajeDiceAgotado()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 2, stockMinimo: 1);

        var existencia = await _bd.Inventario.DescontarPorVentaAsync(producto.Id, 2, null, "venta");

        Assert.Equal(0, existencia);
        var alerta = Assert.Single(await _bd.AlertasDeAsync(producto.Id));
        Assert.StartsWith("AGOTADO", alerta.Mensaje);
    }

    [Fact]
    public async Task SurtirArribaDelMinimo_CierraLaAlertaSola()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 3, stockMinimo: 5);
        Assert.Single(await _bd.AlertasDeAsync(producto.Id), a => !a.Atendida); // nace ya por debajo del mínimo

        await _bd.Inventario.AgregarEntradaAsync(producto.Id, 12, null, "compra");

        Assert.Equal(15, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        Assert.All(await _bd.AlertasDeAsync(producto.Id), a => Assert.True(a.Atendida));
    }

    [Fact]
    public async Task CancelarVenta_RegresaLaExistencia()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 10);

        await _bd.Inventario.DescontarPorVentaAsync(producto.Id, 3, null, "venta");
        var existencia = await _bd.Inventario.DevolverPorCancelacionAsync(producto.Id, 3, null, "cancelación");

        Assert.Equal(10, existencia);
    }

    [Fact]
    public async Task AjustarConteo_DejaLaExistenciaExacta()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 10);

        var existencia = await _bd.Inventario.AjustarAConteoAsync(producto.Id, 7, null, "conteo");

        Assert.Equal(7, existencia);
        var ajuste = (await _bd.Inventario.ObtenerMovimientosAsync(producto.Id)).First();
        Assert.Equal(TipoMovimientoInventario.Ajuste, ajuste.Tipo);
        Assert.Equal(-3, ajuste.Cantidad);
    }

    [Fact]
    public async Task VentasSimultaneasDesdeVariasPCs_NoPierdenExistencia()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 100, stockMinimo: 0);

        // 40 ventas al mismo tiempo, como si fueran varias cajas cobrando el mismo producto.
        var ventas = Enumerable.Range(1, 40)
            .Select(numero => _bd.Inventario.DescontarPorVentaAsync(producto.Id, 1, null, $"venta {numero}"));
        await Task.WhenAll(ventas);

        Assert.Equal(60, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        Assert.Equal(41, (await _bd.Inventario.ObtenerMovimientosAsync(producto.Id)).Count); // 1 entrada + 40 ventas
    }

    [Fact]
    public async Task VentasSimultaneasCruzandoElMinimo_SoloUnaAlertaPendiente()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 20, stockMinimo: 10);

        await Task.WhenAll(Enumerable.Range(1, 15)
            .Select(_ => _bd.Inventario.DescontarPorVentaAsync(producto.Id, 1, null, "venta")));

        var pendientes = (await _bd.AlertasDeAsync(producto.Id)).Where(a => !a.Atendida).ToList();
        var alerta = Assert.Single(pendientes);
        Assert.Equal(5, alerta.Existencia);
    }

    [Fact]
    public async Task ApagarLaCasilla_CierraLaAlertaPendiente()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 1, stockMinimo: 5);
        Assert.Single(await _bd.AlertasDeAsync(producto.Id), a => !a.Atendida);

        await _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            Id = producto.Id, CategoriaId = producto.CategoriaId, Nombre = producto.Nombre, Precio = producto.Precio,
            ControlarInventario = false,
        }, null);

        Assert.All(await _bd.AlertasDeAsync(producto.Id), a => Assert.True(a.Atendida));
    }

    [Fact]
    public async Task SubirElStockMinimo_CreaLaAlertaSinVender()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 8, stockMinimo: 2);
        Assert.Empty(await _bd.AlertasDeAsync(producto.Id));

        await _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            Id = producto.Id, CategoriaId = producto.CategoriaId, Nombre = producto.Nombre, Precio = producto.Precio,
            ControlarInventario = true, StockMinimo = 10,
        }, null);

        Assert.Single(await _bd.AlertasDeAsync(producto.Id), a => !a.Atendida);
        Assert.Equal(8, (await _bd.LeerProductoAsync(producto.Id)).Existencia); // no se tocó la existencia
    }

    [Fact]
    public async Task ActivarInventarioEnProductoExistente_RegistraLaExistenciaDeEseMomento()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);

        await _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            Id = producto.Id, CategoriaId = producto.CategoriaId, Nombre = producto.Nombre, Precio = producto.Precio,
            ControlarInventario = true, ExistenciaInicial = 30, StockMinimo = 5,
        }, null);

        Assert.Equal(30, (await _bd.LeerProductoAsync(producto.Id)).Existencia);
        var movimiento = Assert.Single(await _bd.Inventario.ObtenerMovimientosAsync(producto.Id));
        Assert.Equal(TipoMovimientoInventario.Ajuste, movimiento.Tipo);
    }

    [Fact]
    public async Task MarcarVista_QuitaLaAlertaDePendientes()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: true, existencia: 1, stockMinimo: 3);
        var usuario = await _bd.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Cajero"), BaseDatosPruebas.PinUnico(), RolUsuario.Cajero, null);
        var alerta = Assert.Single(await _bd.AlertasDeAsync(producto.Id));

        await _bd.Inventario.MarcarAlertaVistaAsync(alerta.Id, usuario.Id);

        Assert.DoesNotContain(await _bd.Inventario.ObtenerAlertasPendientesAsync(), a => a.ProductoId == producto.Id);
    }
}
