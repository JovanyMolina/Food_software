using FoodPOS.Data;
using FoodPOS.Data.Servicios;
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
}
