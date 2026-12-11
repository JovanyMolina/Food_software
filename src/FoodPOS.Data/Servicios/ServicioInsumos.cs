using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

public record DatosInsumo(int Id, string Nombre, string Unidad, decimal StockMinimo, bool Activo,
    decimal ExistenciaInicial = 0, decimal CostoUnitario = 0);

/// <summary>Un renglón de receta capturado en pantalla.</summary>
public record IngredienteReceta(int InsumoId, decimal Cantidad);

/// <summary>Insumos (materia prima), sus mermas y las recetas de los productos.</summary>
public class ServicioInsumos
{
    public static readonly string[] Unidades = { "kg", "g", "l", "ml", "pza", "paquete", "caja" };

    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioInsumos(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    public async Task<List<Insumo>> ObtenerInsumosAsync(bool incluirInactivos = false)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Insumos.AsNoTracking()
            .Where(i => incluirInactivos || i.Activo)
            .OrderBy(i => i.Nombre).ToListAsync();
    }

    public async Task<Insumo> GuardarInsumoAsync(DatosInsumo datos, int? usuarioId)
    {
        var nombre = (datos.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("Escribe el nombre del insumo.");
        if (nombre.Length > 80) throw new InvalidOperationException("El nombre es muy largo (máximo 80 letras).");
        var unidad = (datos.Unidad ?? "").Trim().ToLowerInvariant();
        if (unidad.Length is 0 or > 10) throw new InvalidOperationException("Elige la unidad (kg, g, l, pza...).");
        if (datos.StockMinimo < 0) throw new InvalidOperationException("El mínimo no puede ser negativo.");
        if (datos.CostoUnitario < 0) throw new InvalidOperationException("El costo no puede ser negativo.");
        if (datos.ExistenciaInicial < 0) throw new InvalidOperationException("La existencia inicial no puede ser negativa.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        if (await bd.Insumos.AnyAsync(i => i.Id != datos.Id && i.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe un insumo llamado \"{nombre}\".");

        await using var transaccion = await bd.Database.BeginTransactionAsync();
        Insumo insumo;
        if (datos.Id == 0)
        {
            insumo = new Insumo { Nombre = nombre };
            bd.Insumos.Add(insumo);
        }
        else
        {
            insumo = await ServicioInventario.BloquearInsumoAsync(bd, datos.Id);
        }

        insumo.Nombre = nombre;
        insumo.Unidad = unidad;
        insumo.StockMinimo = datos.StockMinimo;
        insumo.Activo = datos.Activo;
        insumo.CostoUnitario = Math.Round(datos.CostoUnitario, 4);
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = datos.Id == 0 ? "CrearInsumo" : "EditarInsumo", Detalle = nombre });
        await bd.SaveChangesAsync();

        if (datos.Id == 0 && datos.ExistenciaInicial > 0)
            await ServicioInventario.RegistrarMovimientoInsumoAsync(bd, insumo, datos.ExistenciaInicial,
                TipoMovimientoInventario.Entrada, usuarioId, "Existencia inicial");
        else
        {
            // Cambió el mínimo o se desactivó: se vuelve a revisar la alerta.
            await ServicioInventario.EvaluarAlertaInsumoAsync(bd, insumo, usuarioId);
            await bd.SaveChangesAsync();
        }

        await transaccion.CommitAsync();
        return insumo;
    }

    /// <summary>Desperdicio, caducidad, se cayó... Sale del inventario con su motivo.</summary>
    public async Task<decimal> RegistrarMermaAsync(int insumoId, decimal cantidad, string motivo, int usuarioId)
    {
        if (cantidad <= 0) throw new InvalidOperationException("La cantidad de la merma debe ser mayor a cero.");
        motivo = (motivo ?? "").Trim();
        if (motivo.Length == 0) throw new InvalidOperationException("Escribe el motivo de la merma.");
        if (motivo.Length > 80) motivo = motivo[..80];

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var insumo = await ServicioInventario.BloquearInsumoAsync(bd, insumoId);
        await ServicioInventario.RegistrarMovimientoInsumoAsync(bd, insumo, -cantidad, TipoMovimientoInventario.Merma, usuarioId, $"Merma: {motivo}");
        await transaccion.CommitAsync();
        return insumo.Existencia;
    }

    public async Task<List<MovimientoInsumo>> ObtenerMovimientosAsync(int insumoId, int maximo = 200)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.MovimientosInsumo.AsNoTracking().Include(m => m.Usuario)
            .Where(m => m.InsumoId == insumoId)
            .OrderByDescending(m => m.Fecha).ThenByDescending(m => m.Id)
            .Take(maximo).ToListAsync();
    }

    // ===================== Recetas =====================

    public async Task<List<RecetaRenglon>> ObtenerRecetaAsync(int productoId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.RecetaRenglones.AsNoTracking().Include(r => r.Insumo)
            .Where(r => r.ProductoId == productoId)
            .OrderBy(r => r.Insumo!.Nombre).ToListAsync();
    }

    /// <summary>Costo de preparar UNA unidad del producto con el costo promedio actual de sus insumos.</summary>
    public static decimal CostoReceta(IEnumerable<RecetaRenglon> receta) =>
        Math.Round(receta.Sum(r => r.Cantidad * (r.Insumo?.CostoUnitario ?? 0)), 2);

    /// <summary>Costo de receta de todos los productos que tienen una (para la lista de productos).</summary>
    public async Task<Dictionary<int, decimal>> ObtenerCostosDeRecetasAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var renglones = await bd.RecetaRenglones.AsNoTracking().Include(r => r.Insumo).ToListAsync();
        return renglones.GroupBy(r => r.ProductoId).ToDictionary(g => g.Key, g => CostoReceta(g));
    }

    /// <summary>Reemplaza la receta completa del producto. Una lista vacía quita la receta.</summary>
    public async Task GuardarRecetaAsync(int productoId, IEnumerable<IngredienteReceta> ingredientes, int? usuarioId)
    {
        var lista = ingredientes.ToList();
        if (lista.Any(i => i.Cantidad <= 0)) throw new InvalidOperationException("Cada insumo de la receta necesita una cantidad mayor a cero.");
        if (lista.GroupBy(i => i.InsumoId).Any(g => g.Count() > 1)) throw new InvalidOperationException("Hay un insumo repetido en la receta.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var producto = await bd.Productos.FindAsync(productoId) ?? throw new InvalidOperationException("El producto no existe.");
        var ids = lista.Select(i => i.InsumoId).ToList();
        if (await bd.Insumos.CountAsync(i => ids.Contains(i.Id)) != ids.Count)
            throw new InvalidOperationException("Uno de los insumos ya no existe. Actualiza la pantalla.");

        await using var transaccion = await bd.Database.BeginTransactionAsync();
        bd.RecetaRenglones.RemoveRange(await bd.RecetaRenglones.Where(r => r.ProductoId == productoId).ToListAsync());
        foreach (var ingrediente in lista)
            bd.RecetaRenglones.Add(new RecetaRenglon { ProductoId = productoId, InsumoId = ingrediente.InsumoId, Cantidad = Math.Round(ingrediente.Cantidad, 4) });
        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioId, Accion = "EditarReceta",
            Detalle = lista.Count == 0 ? $"{producto.Nombre}: sin receta" : $"{producto.Nombre}: {lista.Count} insumos",
        });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }
}
