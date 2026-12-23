using FoodPOS.Data;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class CatalogoPruebas
{
    private readonly BaseDatosPruebas _bd;

    public CatalogoPruebas(BaseDatosPruebas bd) => _bd = bd;

    [Fact]
    public async Task CategoriaRepetida_SinImportarMayusculas_SeRechaza()
    {
        var nombre = BaseDatosPruebas.Unico("Bebidas");
        await _bd.Catalogo.GuardarCategoriaAsync(0, nombre, 1, true, null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _bd.Catalogo.GuardarCategoriaAsync(0, nombre.ToUpper(), 2, true, null));
        Assert.Contains("Ya existe", error.Message);
    }

    [Fact]
    public async Task PrecioNegativo_SeRechaza()
    {
        var categoria = await _bd.CrearCategoriaAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            CategoriaId = categoria.Id, Nombre = "Refresco", Precio = -1,
        }, null));
    }

    [Fact]
    public async Task ProductoRepetidoEnLaMismaCategoria_SeRechaza()
    {
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            CategoriaId = producto.CategoriaId, Nombre = producto.Nombre, Precio = 10,
        }, null));
    }

    [Fact]
    public async Task QuitarUnModificador_LoDesactivaPeroNoLoBorra()
    {
        var categoria = await _bd.CrearCategoriaAsync();
        var producto = await _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            CategoriaId = categoria.Id, Nombre = "Hamburguesa", Precio = 120,
            Modificadores = { new(0, "Sin cebolla", 0), new(0, "Extra queso", 15) },
        }, null);

        var conModificadores = await _bd.Catalogo.ObtenerProductoAsync(producto.Id);
        Assert.Equal(2, conModificadores!.Modificadores.Count);
        var extraQueso = conModificadores.Modificadores.Single(m => m.Nombre == "Extra queso");

        // Se guarda solo con "Extra queso" (ahora a $18): "Sin cebolla" se quitó.
        await _bd.Catalogo.GuardarProductoAsync(new DatosProducto
        {
            Id = producto.Id, CategoriaId = categoria.Id, Nombre = "Hamburguesa", Precio = 120,
            Modificadores = { new(extraQueso.Id, "Extra queso", 18) },
        }, null);

        var activos = (await _bd.Catalogo.ObtenerProductoAsync(producto.Id))!.Modificadores;
        var unico = Assert.Single(activos);
        Assert.Equal(18, unico.PrecioExtra);

        await using var contexto = await _bd.Fabrica.CreateDbContextAsync();
        var todos = await contexto.Modificadores.Where(m => m.ProductoId == producto.Id).ToListAsync();
        Assert.Equal(2, todos.Count);
        Assert.False(todos.Single(m => m.Nombre == "Sin cebolla").Activo);
    }

    [Fact]
    public async Task MesasEnLote_NoDuplicaLasQueYaExisten()
    {
        var prefijo = BaseDatosPruebas.Unico("M")[..12];

        var primeraVez = await _bd.Mesas.CrearMesasEnLoteAsync(prefijo, 1, 5, "Salón", null);
        var segundaVez = await _bd.Mesas.CrearMesasEnLoteAsync(prefijo, 1, 8, "Salón", null);

        Assert.Equal(5, primeraVez);
        Assert.Equal(3, segundaVez);
    }

    [Fact]
    public void ErrorDeValidacion_SeMuestraTalCual()
    {
        var mensaje = ErroresBaseDatos.MensajeAmigable(new InvalidOperationException("El precio no puede ser negativo."));
        Assert.Equal("El precio no puede ser negativo.", mensaje);
    }

    [Fact]
    public async Task Una_zona_nueva_se_crea_al_escribirla_y_no_se_duplica_por_mayusculas()
    {
        var zona = BaseDatosPruebas.Unico("Terraza");
        var primera = await _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("T"), $"  {zona}  ", true, null);
        Assert.Equal(zona, primera.Zona);
        Assert.Contains(zona, await _bd.Mesas.ObtenerZonasAsync());

        // Escrita distinto: se usa la que ya existe.
        var segunda = await _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("T"), zona.ToUpper(), true, null);
        Assert.Equal(zona, segunda.Zona);
        var prefijo = BaseDatosPruebas.Unico("Lote");
        await _bd.Mesas.CrearMesasEnLoteAsync(prefijo, 1, 2, zona.ToLower(), null);
        Assert.All((await _bd.Mesas.ObtenerMesasAsync(true)).Where(m => m.Nombre.StartsWith(prefijo)), m => Assert.Equal(zona, m.Zona));
        Assert.Single(await _bd.Mesas.ObtenerZonasAsync(), z => z.Equals(zona, StringComparison.OrdinalIgnoreCase));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("T"), new string('z', 41), true, null));
        Assert.Contains("40", error.Message);
    }

    [Fact]
    public async Task Una_mesa_libre_se_desactiva_y_se_vuelve_a_activar()
    {
        var mesa = await _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("Mesa"), null, true, null);
        // Estado que se quedó marcado sin pedido abierto: no debe impedir desactivarla.
        await using (var bd = await _bd.Fabrica.CreateDbContextAsync())
            await bd.Mesas.Where(m => m.Id == mesa.Id).ExecuteUpdateAsync(c => c.SetProperty(m => m.Estado, EstadoMesa.Ocupada));

        var inactiva = await _bd.Mesas.GuardarMesaAsync(mesa.Id, mesa.Nombre, null, false, null);
        Assert.False(inactiva.Activo);
        Assert.Equal(EstadoMesa.Libre, inactiva.Estado);
        Assert.DoesNotContain(await _bd.Mesas.ObtenerMesasAsync(false), m => m.Id == mesa.Id);
        Assert.Contains(await _bd.Mesas.ObtenerMesasAsync(true), m => m.Id == mesa.Id && !m.Activo);

        Assert.True((await _bd.Mesas.GuardarMesaAsync(mesa.Id, mesa.Nombre, null, true, null)).Activo);
        await using var bd2 = await _bd.Fabrica.CreateDbContextAsync();
        Assert.True(await bd2.Bitacoras.AnyAsync(b => b.Accion == "DesactivarMesa" && b.Detalle == mesa.Nombre));
        Assert.True(await bd2.Bitacoras.AnyAsync(b => b.Accion == "ActivarMesa" && b.Detalle == mesa.Nombre));
    }

    [Fact]
    public async Task Una_mesa_con_pedido_abierto_no_se_desactiva_y_dice_cual()
    {
        var mesa = await _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("Mesa"), null, true, null);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), (await _bd.ObtenerMeseroCompartidoAsync()).Id);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Mesas.GuardarMesaAsync(mesa.Id, mesa.Nombre, null, false, null));
        Assert.Contains($"#{pedido.Folio}", error.Message);
        Assert.Contains(await _bd.Mesas.ObtenerMesasAsync(false), m => m.Id == mesa.Id);
    }
}
