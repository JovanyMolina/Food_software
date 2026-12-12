using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Algo que tiene existencia: un insumo o un producto con "Controlar inventario".</summary>
public record ArticuloInventario(int? InsumoId, int? ProductoId, string Nombre, string Unidad, decimal Existencia, decimal CostoUnitario)
{
    public string Tipo => InsumoId is not null ? "Insumo" : "Producto";
    public string Clave => InsumoId is not null ? $"I{InsumoId}" : $"P{ProductoId}";
    /// <summary>Texto para las listas, por ejemplo "Carne de res (kg) · Insumo".</summary>
    public string Etiqueta => $"{Nombre} ({Unidad}) · {Tipo}";
}

public record RenglonCompraNuevo(int? InsumoId, int? ProductoId, decimal Cantidad, decimal CostoUnitario);
/// <summary>ProveedorId es opcional (por ejemplo, una compra en el mercado).</summary>
public record DatosCompra(int? ProveedorId, string? Factura, string? Notas, IReadOnlyList<RenglonCompraNuevo> Renglones);

public record RenglonConteoNuevo(int? InsumoId, int? ProductoId, decimal Contado);

/// <summary>Compras a proveedores y conteos físicos: los dos cambian existencias de insumos y productos.</summary>
public class ServicioCompras
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioCompras(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    /// <summary>Todo lo que se puede comprar o contar: insumos activos y productos activos con inventario.</summary>
    public async Task<List<ArticuloInventario>> ObtenerArticulosAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var insumos = await bd.Insumos.AsNoTracking().Where(i => i.Activo).OrderBy(i => i.Nombre).ToListAsync();
        var productos = await bd.Productos.AsNoTracking().Where(p => p.Activo && p.ControlarInventario).OrderBy(p => p.Nombre).ToListAsync();

        // Los productos no tienen costo propio: se usa el de su última compra.
        var ids = productos.Select(p => p.Id).ToList();
        var ultimosCostos = (await bd.CompraRenglones.AsNoTracking()
                .Where(r => r.ProductoId != null && ids.Contains(r.ProductoId.Value))
                .Select(r => new { r.ProductoId, r.CostoUnitario, r.Id })
                .ToListAsync())
            .GroupBy(r => r.ProductoId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.Id).First().CostoUnitario);

        return insumos.Select(i => new ArticuloInventario(i.Id, null, i.Nombre, i.Unidad, i.Existencia, i.CostoUnitario))
            .Concat(productos.Select(p => new ArticuloInventario(null, p.Id, p.Nombre, p.UnidadMedida, p.Existencia,
                ultimosCostos.GetValueOrDefault(p.Id))))
            .ToList();
    }

    // ===================== Compras =====================

    /// <summary>
    /// Registra la compra y suma las existencias. El costo de cada insumo se vuelve el promedio ponderado:
    /// (existencia × costo anterior + cantidad comprada × costo nuevo) ÷ existencia total.
    /// </summary>
    public async Task<Compra> RegistrarCompraAsync(DatosCompra datos, int usuarioId)
    {
        var renglones = datos.Renglones?.ToList() ?? new();
        if (renglones.Count == 0) throw new InvalidOperationException("Agrega al menos un artículo a la compra.");
        foreach (var r in renglones)
        {
            if ((r.InsumoId is null) == (r.ProductoId is null)) throw new InvalidOperationException("Cada renglón debe ser de un insumo o de un producto.");
            if (r.Cantidad <= 0) throw new InvalidOperationException("Las cantidades deben ser mayores a cero.");
            if (r.CostoUnitario < 0) throw new InvalidOperationException("Los costos no pueden ser negativos.");
        }
        if (renglones.GroupBy(r => (r.InsumoId, r.ProductoId)).Any(g => g.Count() > 1))
            throw new InvalidOperationException("Hay un artículo repetido en la compra; junta las cantidades en un solo renglón.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        Proveedor? proveedor = null;
        if (datos.ProveedorId is not null)
        {
            proveedor = await bd.Proveedores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == datos.ProveedorId)
                ?? throw new InvalidOperationException("El proveedor ya no existe. Actualiza la pantalla.");
            if (!proveedor.Activo) throw new InvalidOperationException($"El proveedor \"{proveedor.Nombre}\" está desactivado.");
        }

        await using var transaccion = await bd.Database.BeginTransactionAsync();

        var compra = new Compra
        {
            ProveedorId = proveedor?.Id,
            Proveedor = proveedor?.Nombre,
            Factura = Limpiar(datos.Factura, 40),
            Notas = Limpiar(datos.Notas, 200),
            UsuarioId = usuarioId,
        };
        bd.Compras.Add(compra);
        await bd.SaveChangesAsync(); // para tener el número de compra en la referencia
        var referencia = $"Compra #{compra.Id}" + (compra.Proveedor is null ? "" : $" {compra.Proveedor}");
        if (referencia.Length > 100) referencia = referencia[..100];

        // Mismo orden que las ventas: primero productos (por id), luego insumos (por id).
        foreach (var r in renglones.Where(r => r.ProductoId is not null).OrderBy(r => r.ProductoId))
        {
            var producto = await ServicioInventario.BloquearProductoAsync(bd, r.ProductoId!.Value);
            if (!producto.ControlarInventario)
                throw new InvalidOperationException($"\"{producto.Nombre}\" no tiene activada la casilla Controlar inventario.");
            await ServicioInventario.RegistrarMovimientoAsync(bd, producto, r.Cantidad, TipoMovimientoInventario.Entrada, usuarioId, referencia);
            compra.Renglones.Add(NuevoRenglon(r, $"{producto.Nombre} ({producto.UnidadMedida})"));
        }
        foreach (var r in renglones.Where(r => r.InsumoId is not null).OrderBy(r => r.InsumoId))
        {
            var insumo = await ServicioInventario.BloquearInsumoAsync(bd, r.InsumoId!.Value);
            var existenciaPrevia = Math.Max(0, insumo.Existencia); // lo negativo no tiene costo
            insumo.CostoUnitario = existenciaPrevia + r.Cantidad == 0 ? r.CostoUnitario
                : Math.Round((existenciaPrevia * insumo.CostoUnitario + r.Cantidad * r.CostoUnitario) / (existenciaPrevia + r.Cantidad), 4);
            await ServicioInventario.RegistrarMovimientoInsumoAsync(bd, insumo, r.Cantidad, TipoMovimientoInventario.Entrada, usuarioId, referencia);
            compra.Renglones.Add(NuevoRenglon(r, $"{insumo.Nombre} ({insumo.Unidad})"));
        }

        compra.Total = compra.Renglones.Sum(r => r.Importe);
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = "Compra", Detalle = $"{referencia}: {compra.Total:0.00}" });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return compra;
    }

    private static CompraRenglon NuevoRenglon(RenglonCompraNuevo r, string descripcion) => new()
    {
        InsumoId = r.InsumoId,
        ProductoId = r.ProductoId,
        Descripcion = descripcion.Length > 100 ? descripcion[..100] : descripcion,
        Cantidad = r.Cantidad,
        CostoUnitario = Math.Round(r.CostoUnitario, 4),
        Importe = Math.Round(r.Cantidad * r.CostoUnitario, 2),
    };

    public async Task<List<Compra>> ObtenerComprasAsync(DateOnly desde, DateOnly hasta)
    {
        var (inicio, fin) = ServicioReportes.RangoUtc(desde, hasta);
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Compras.AsNoTracking().Include(c => c.Usuario).Include(c => c.Renglones)
            .Where(c => c.Fecha >= inicio && c.Fecha < fin)
            .OrderByDescending(c => c.Fecha).ToListAsync();
    }

    // ===================== Conteo físico =====================

    /// <summary>
    /// Guarda el conteo y deja cada existencia en lo contado. Lo que no se capturó no se toca.
    /// Lo "esperado" se toma con la fila bloqueada, así una venta que entra al mismo tiempo no se pierde.
    /// </summary>
    public async Task<ConteoInventario> RegistrarConteoAsync(string? notas, IEnumerable<RenglonConteoNuevo> renglones, int usuarioId)
    {
        var lista = renglones.ToList();
        if (lista.Count == 0) throw new InvalidOperationException("Captura al menos una cantidad contada.");
        if (lista.Any(r => (r.InsumoId is null) == (r.ProductoId is null))) throw new InvalidOperationException("Renglón de conteo inválido.");
        if (lista.Any(r => r.Contado < 0)) throw new InvalidOperationException("Las cantidades contadas no pueden ser negativas.");
        if (lista.GroupBy(r => (r.InsumoId, r.ProductoId)).Any(g => g.Count() > 1)) throw new InvalidOperationException("Hay un artículo repetido en el conteo.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var costosProductos = (await ObtenerArticulosAsync()).Where(a => a.ProductoId is not null)
            .ToDictionary(a => a.ProductoId!.Value, a => a.CostoUnitario);

        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var conteo = new ConteoInventario { Notas = Limpiar(notas, 200), UsuarioId = usuarioId };
        bd.ConteosInventario.Add(conteo);
        await bd.SaveChangesAsync();
        var referencia = $"Conteo #{conteo.Id}";

        foreach (var r in lista.Where(r => r.ProductoId is not null).OrderBy(r => r.ProductoId))
        {
            var producto = await ServicioInventario.BloquearProductoAsync(bd, r.ProductoId!.Value);
            if (!producto.ControlarInventario)
                throw new InvalidOperationException($"\"{producto.Nombre}\" no tiene activada la casilla Controlar inventario.");
            var esperado = producto.Existencia;
            if (r.Contado != esperado)
                await ServicioInventario.RegistrarMovimientoAsync(bd, producto, r.Contado - esperado, TipoMovimientoInventario.Ajuste, usuarioId, referencia);
            conteo.Renglones.Add(new ConteoRenglon
            {
                ProductoId = producto.Id, Descripcion = $"{producto.Nombre} ({producto.UnidadMedida})",
                Esperado = esperado, Contado = r.Contado, Diferencia = r.Contado - esperado,
                CostoUnitario = costosProductos.GetValueOrDefault(producto.Id),
            });
        }
        foreach (var r in lista.Where(r => r.InsumoId is not null).OrderBy(r => r.InsumoId))
        {
            var insumo = await ServicioInventario.BloquearInsumoAsync(bd, r.InsumoId!.Value);
            var esperado = insumo.Existencia;
            if (r.Contado != esperado)
                await ServicioInventario.RegistrarMovimientoInsumoAsync(bd, insumo, r.Contado - esperado, TipoMovimientoInventario.Ajuste, usuarioId, referencia);
            conteo.Renglones.Add(new ConteoRenglon
            {
                InsumoId = insumo.Id, Descripcion = $"{insumo.Nombre} ({insumo.Unidad})",
                Esperado = esperado, Contado = r.Contado, Diferencia = r.Contado - esperado, CostoUnitario = insumo.CostoUnitario,
            });
        }

        var valor = conteo.Renglones.Sum(r => r.Diferencia * r.CostoUnitario);
        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioId, Accion = "ConteoInventario",
            Detalle = $"{referencia}: {conteo.Renglones.Count} artículos, {conteo.Renglones.Count(r => r.Diferencia != 0)} con diferencia ({valor:0.00})",
        });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return conteo;
    }

    public async Task<List<ConteoInventario>> ObtenerConteosAsync(int maximo = 50)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.ConteosInventario.AsNoTracking().Include(c => c.Usuario).Include(c => c.Renglones)
            .OrderByDescending(c => c.Fecha).Take(maximo).ToListAsync();
    }

    private static string? Limpiar(string? texto, int maximo)
    {
        texto = texto?.Trim();
        if (string.IsNullOrEmpty(texto)) return null;
        return texto.Length > maximo ? texto[..maximo] : texto;
    }
}
