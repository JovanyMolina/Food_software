using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Datos que captura la pantalla de productos.</summary>
public class DatosProducto
{
    public int Id { get; set; }                 // 0 = producto nuevo
    public int CategoriaId { get; set; }
    public string Nombre { get; set; } = "";
    public decimal Precio { get; set; }
    public decimal TasaImpuesto { get; set; } = 0.16m;
    public bool Activo { get; set; } = true;

    public bool ControlarInventario { get; set; }
    /// <summary>
    /// Solo se usa cuando se ACTIVA la casilla (al crear el producto o al activarla después).
    /// Luego la existencia cambia únicamente con ventas, entradas y ajustes.
    /// </summary>
    public decimal ExistenciaInicial { get; set; }
    public decimal StockMinimo { get; set; }
    public string UnidadMedida { get; set; } = "pza";

    public List<DatosModificador> Modificadores { get; set; } = new();
}

public record DatosModificador(int Id, string Nombre, decimal PrecioExtra);

public class ServicioCatalogo
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;
    private readonly ServicioInventario _inventario;

    public ServicioCatalogo(IDbContextFactory<ContextoPos> fabrica, ServicioInventario inventario)
    {
        _fabrica = fabrica;
        _inventario = inventario;
    }

    // ===================== Categorías =====================

    public async Task<List<Categoria>> ObtenerCategoriasAsync(bool incluirInactivas = false)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Categorias.AsNoTracking()
            .Where(c => incluirInactivas || c.Activo)
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .ToListAsync();
    }

    public async Task<Categoria> GuardarCategoriaAsync(int id, string nombre, int orden, bool activo, int? usuarioId, bool enviarACocina = true)
    {
        nombre = nombre.Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre de la categoría es obligatorio.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var categoria = id == 0 ? new Categoria() : await bd.Categorias.FindAsync(id)
            ?? throw new InvalidOperationException("La categoría ya no existe.");

        if (await bd.Categorias.AnyAsync(c => c.Id != id && c.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe la categoría \"{nombre}\".");

        categoria.Nombre = nombre;
        categoria.Orden = orden;
        categoria.Activo = activo;
        categoria.EnviarACocina = enviarACocina;
        if (id == 0) bd.Categorias.Add(categoria);

        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = "GuardarCategoria", Detalle = nombre });
        await bd.SaveChangesAsync();
        return categoria;
    }

    // ===================== Productos =====================

    public async Task<List<Producto>> ObtenerProductosAsync(int? categoriaId = null, string? busqueda = null, bool incluirInactivos = false)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var consulta = bd.Productos.AsNoTracking().Include(p => p.Categoria).AsQueryable();

        if (!incluirInactivos) consulta = consulta.Where(p => p.Activo);
        if (categoriaId is not null) consulta = consulta.Where(p => p.CategoriaId == categoriaId);
        if (!string.IsNullOrWhiteSpace(busqueda))
            consulta = consulta.Where(p => EF.Functions.ILike(p.Nombre, $"%{busqueda.Trim()}%"));

        return await consulta
            .OrderBy(p => p.Categoria!.Orden).ThenBy(p => p.Nombre)
            .ToListAsync();
    }

    /// <summary>El menú para la pantalla de ventas: productos activos de categorías activas, con sus extras activos.</summary>
    public async Task<List<Producto>> ObtenerMenuAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Productos.AsNoTracking()
            .Include(p => p.Categoria)
            .Include(p => p.Modificadores.Where(m => m.Activo).OrderBy(m => m.Nombre))
            .Where(p => p.Activo && p.Categoria!.Activo)
            .OrderBy(p => p.Categoria!.Orden).ThenBy(p => p.Categoria!.Nombre).ThenBy(p => p.Nombre)
            .ToListAsync();
    }

    /// <summary>Producto con sus modificadores activos.</summary>
    public async Task<Producto?> ObtenerProductoAsync(int id)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var producto = await bd.Productos.AsNoTracking()
            .Include(p => p.Categoria)
            .Include(p => p.Modificadores.Where(m => m.Activo).OrderBy(m => m.Nombre))
            .FirstOrDefaultAsync(p => p.Id == id);
        return producto;
    }

    public async Task<Producto> GuardarProductoAsync(DatosProducto datos, int? usuarioId)
    {
        Validar(datos);
        var esNuevo = datos.Id == 0;

        // Si una venta cambia la existencia justo mientras guardamos, PostgreSQL detecta el cambio (xmin)
        // y reintentamos una vez con los datos frescos. Los campos que edita esta pantalla no tocan la existencia.
        for (var intento = 1; ; intento++)
        {
            try
            {
                var (producto, controlabaAntes) = await GuardarProductoUnaVezAsync(datos, usuarioId);

                // Se acaba de activar la casilla: se registra la existencia con la que arranca.
                if (datos.ControlarInventario && !controlabaAntes)
                {
                    if (esNuevo && datos.ExistenciaInicial > 0)
                        await _inventario.AgregarEntradaAsync(producto.Id, datos.ExistenciaInicial, usuarioId, "Existencia inicial");
                    else if (!esNuevo)
                        await _inventario.AjustarAConteoAsync(producto.Id, datos.ExistenciaInicial, usuarioId, "Inicio de control de inventario");
                }

                // Cambió el stock mínimo o la casilla: la alerta se ajusta sola.
                await _inventario.RevisarAlertaAsync(producto.Id, usuarioId);
                return producto;
            }
            catch (DbUpdateConcurrencyException) when (intento < 2 && !esNuevo)
            {
                // Se reintenta en la siguiente vuelta.
            }
        }
    }

    /// <returns>El producto guardado y si ya controlaba inventario antes de este cambio.</returns>
    private async Task<(Producto producto, bool controlabaAntes)> GuardarProductoUnaVezAsync(DatosProducto datos, int? usuarioId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var nombre = datos.Nombre.Trim();

        if (!await bd.Categorias.AnyAsync(c => c.Id == datos.CategoriaId))
            throw new InvalidOperationException("Selecciona una categoría válida.");

        if (await bd.Productos.AnyAsync(p => p.Id != datos.Id && p.CategoriaId == datos.CategoriaId && p.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe \"{nombre}\" en esa categoría.");

        Producto producto;
        if (datos.Id == 0)
        {
            producto = new Producto { Existencia = 0 };
            bd.Productos.Add(producto);
        }
        else
        {
            producto = await bd.Productos.Include(p => p.Modificadores).FirstOrDefaultAsync(p => p.Id == datos.Id)
                ?? throw new InvalidOperationException("El producto ya no existe.");
        }

        var controlabaAntes = producto.ControlarInventario;
        producto.CategoriaId = datos.CategoriaId;
        producto.Nombre = nombre;
        producto.Precio = datos.Precio;
        producto.TasaImpuesto = datos.TasaImpuesto;
        producto.Activo = datos.Activo;
        producto.ControlarInventario = datos.ControlarInventario;
        producto.StockMinimo = datos.ControlarInventario ? datos.StockMinimo : 0;
        producto.UnidadMedida = string.IsNullOrWhiteSpace(datos.UnidadMedida) ? "pza" : datos.UnidadMedida.Trim();

        SincronizarModificadores(producto, datos.Modificadores);

        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = usuarioId,
            Accion = datos.Id == 0 ? "CrearProducto" : "EditarProducto",
            Detalle = $"{nombre} ${datos.Precio:0.00}",
        });
        await bd.SaveChangesAsync();
        return (producto, controlabaAntes);
    }

    /// <summary>
    /// Los modificadores que se quitan se DESACTIVAN (no se borran), porque pedidos
    /// anteriores pueden hacer referencia a ellos.
    /// </summary>
    private static void SincronizarModificadores(Producto producto, List<DatosModificador> capturados)
    {
        var idsCapturados = capturados.Where(m => m.Id != 0).Select(m => m.Id).ToHashSet();

        foreach (var existente in producto.Modificadores.Where(m => m.Activo && !idsCapturados.Contains(m.Id)))
            existente.Activo = false;

        foreach (var capturado in capturados)
        {
            if (capturado.Id == 0)
            {
                producto.Modificadores.Add(new Modificador { Nombre = capturado.Nombre.Trim(), PrecioExtra = capturado.PrecioExtra });
                continue;
            }
            var existente = producto.Modificadores.FirstOrDefault(m => m.Id == capturado.Id);
            if (existente is null) continue;
            existente.Nombre = capturado.Nombre.Trim();
            existente.PrecioExtra = capturado.PrecioExtra;
            existente.Activo = true;
        }
    }

    private static void Validar(DatosProducto datos)
    {
        if (string.IsNullOrWhiteSpace(datos.Nombre)) throw new InvalidOperationException("El nombre del producto es obligatorio.");
        if (datos.CategoriaId == 0) throw new InvalidOperationException("Selecciona una categoría.");
        if (datos.Precio < 0) throw new InvalidOperationException("El precio no puede ser negativo.");
        if (datos.TasaImpuesto is < 0 or > 1) throw new InvalidOperationException("La tasa de impuesto no es válida.");
        if (datos.ControlarInventario)
        {
            if (datos.StockMinimo < 0) throw new InvalidOperationException("El stock mínimo no puede ser negativo.");
            if (datos.ExistenciaInicial < 0) throw new InvalidOperationException("La existencia inicial no puede ser negativa.");
        }
        foreach (var modificador in datos.Modificadores)
        {
            if (string.IsNullOrWhiteSpace(modificador.Nombre)) throw new InvalidOperationException("Hay un modificador sin nombre.");
            if (modificador.PrecioExtra < 0) throw new InvalidOperationException($"El precio extra de \"{modificador.Nombre}\" no puede ser negativo.");
        }
        var repetido = datos.Modificadores.GroupBy(m => m.Nombre.Trim().ToLower()).FirstOrDefault(g => g.Count() > 1);
        if (repetido is not null) throw new InvalidOperationException($"El modificador \"{repetido.First().Nombre}\" está repetido.");
    }
}
