using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>
/// Inventario opcional por producto.
/// - Si el producto NO tiene marcada la casilla ControlarInventario, todo se ignora.
/// - Si la tiene, cada movimiento cambia la existencia y, al llegar al stock mínimo,
///   se crea una alerta que ven todas las PCs.
/// Cada movimiento bloquea la fila del producto (SELECT ... FOR UPDATE), así dos PCs
/// vendiendo el mismo producto al mismo tiempo no se pisan.
/// </summary>
public class ServicioInventario
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioInventario(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    /// <summary>Venta: descuenta existencia.</summary>
    public Task<decimal?> DescontarPorVentaAsync(int productoId, decimal cantidad, int? usuarioId, string? referencia) =>
        AplicarMovimientoAsync(productoId, -Math.Abs(cantidad), TipoMovimientoInventario.Venta, usuarioId, referencia);

    /// <summary>Cancelación de venta: regresa existencia.</summary>
    public Task<decimal?> DevolverPorCancelacionAsync(int productoId, decimal cantidad, int? usuarioId, string? referencia) =>
        AplicarMovimientoAsync(productoId, Math.Abs(cantidad), TipoMovimientoInventario.Cancelacion, usuarioId, referencia);

    /// <summary>Compra o surtido: agrega existencia.</summary>
    public Task<decimal?> AgregarEntradaAsync(int productoId, decimal cantidad, int? usuarioId, string? referencia)
    {
        if (cantidad <= 0) throw new InvalidOperationException("La cantidad de la entrada debe ser mayor a cero.");
        return AplicarMovimientoAsync(productoId, cantidad, TipoMovimientoInventario.Entrada, usuarioId, referencia);
    }

    /// <summary>Conteo físico: deja la existencia exactamente en el valor contado.</summary>
    public async Task<decimal?> AjustarAConteoAsync(int productoId, decimal existenciaContada, int? usuarioId, string? referencia)
    {
        if (existenciaContada < 0) throw new InvalidOperationException("La existencia contada no puede ser negativa.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var producto = await BloquearProductoAsync(bd, productoId);
        if (!producto.ControlarInventario) return null;

        var diferencia = existenciaContada - producto.Existencia;
        await RegistrarMovimientoAsync(bd, producto, diferencia, TipoMovimientoInventario.Ajuste, usuarioId, referencia);
        await transaccion.CommitAsync();
        return producto.Existencia;
    }

    /// <summary>
    /// Vuelve a evaluar la alerta de un producto sin mover existencias.
    /// Se usa después de editar el producto (cambió el stock mínimo o se apagó la casilla).
    /// </summary>
    public async Task RevisarAlertaAsync(int productoId, int? usuarioId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var producto = await BloquearProductoAsync(bd, productoId);
        await EvaluarAlertaAsync(bd, producto, usuarioId);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }

    /// <returns>La nueva existencia, o null si el producto no controla inventario.</returns>
    private async Task<decimal?> AplicarMovimientoAsync(int productoId, decimal cantidad, TipoMovimientoInventario tipo, int? usuarioId, string? referencia)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var existencia = await MoverDentroDeTransaccionAsync(bd, productoId, cantidad, tipo, usuarioId, referencia);
        await transaccion.CommitAsync();
        return existencia;
    }

    /// <summary>
    /// Igual que los métodos públicos, pero usa la transacción que ya abrió otro servicio
    /// (por ejemplo, ServicioPedidos al enviar a cocina). Si esa transacción falla, el inventario tampoco cambia.
    /// </summary>
    internal static async Task<decimal?> MoverDentroDeTransaccionAsync(ContextoPos bd, int productoId, decimal cantidad,
        TipoMovimientoInventario tipo, int? usuarioId, string? referencia)
    {
        var producto = await BloquearProductoAsync(bd, productoId);
        if (!producto.ControlarInventario) return null;

        await RegistrarMovimientoAsync(bd, producto, cantidad, tipo, usuarioId, referencia);
        return producto.Existencia;
    }

    /// <summary>Lee el producto y bloquea su fila hasta que termine la transacción.</summary>
    private static async Task<Producto> BloquearProductoAsync(ContextoPos bd, int productoId)
    {
        // "SELECT *" no incluye la columna oculta xmin (VersionFila); hay que pedirla explícitamente.
        var producto = await bd.Productos
            .FromSql($"SELECT *, xmin FROM productos WHERE id = {productoId} FOR UPDATE")
            .SingleOrDefaultAsync();

        return producto ?? throw new InvalidOperationException($"No existe el producto {productoId}.");
    }

    private static async Task RegistrarMovimientoAsync(ContextoPos bd, Producto producto, decimal cantidad,
        TipoMovimientoInventario tipo, int? usuarioId, string? referencia)
    {
        producto.Existencia += cantidad;

        bd.MovimientosInventario.Add(new MovimientoInventario
        {
            ProductoId = producto.Id,
            Tipo = tipo,
            Cantidad = cantidad,
            ExistenciaResultante = producto.Existencia,
            UsuarioId = usuarioId,
            Referencia = referencia,
        });

        await EvaluarAlertaAsync(bd, producto, usuarioId);
        await bd.SaveChangesAsync();
    }

    /// <summary>Crea, actualiza o cierra la alerta del producto según su existencia actual.</summary>
    private static async Task EvaluarAlertaAsync(ContextoPos bd, Producto producto, int? usuarioId)
    {
        var alertaPendiente = await bd.AlertasInventario
            .FirstOrDefaultAsync(a => a.ProductoId == producto.Id && !a.Atendida);

        var hayQueAvisar = producto.ControlarInventario && producto.Existencia <= producto.StockMinimo;

        if (hayQueAvisar)
        {
            var mensaje = producto.Existencia <= 0
                ? $"AGOTADO: {producto.Nombre} (existencia {producto.Existencia:0.###} {producto.UnidadMedida})"
                : $"Se está acabando {producto.Nombre}: quedan {producto.Existencia:0.###} {producto.UnidadMedida} (mínimo {producto.StockMinimo:0.###})";

            if (alertaPendiente is null)
            {
                bd.AlertasInventario.Add(new AlertaInventario
                {
                    ProductoId = producto.Id,
                    Mensaje = mensaje,
                    Existencia = producto.Existencia,
                });
            }
            else
            {
                // Se actualiza la alerta existente con la cantidad más reciente.
                alertaPendiente.Mensaje = mensaje;
                alertaPendiente.Existencia = producto.Existencia;
                alertaPendiente.Fecha = DateTime.UtcNow;
            }
        }
        else if (alertaPendiente is not null)
        {
            // Se surtió por encima del mínimo o ya no se controla: la alerta se cierra sola.
            alertaPendiente.Atendida = true;
            alertaPendiente.AtendidaPorId = usuarioId;
            alertaPendiente.FechaAtendida = DateTime.UtcNow;
        }
    }

    /// <summary>Alertas que todas las PCs deben mostrar.</summary>
    public async Task<List<AlertaInventario>> ObtenerAlertasPendientesAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.AlertasInventario.AsNoTracking()
            .Where(a => !a.Atendida)
            .OrderBy(a => a.Existencia)
            .ToListAsync();
    }

    public async Task MarcarAlertaVistaAsync(int alertaId, int usuarioId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var alerta = await bd.AlertasInventario.FindAsync(alertaId);
        if (alerta is null || alerta.Atendida) return;
        alerta.Atendida = true;
        alerta.AtendidaPorId = usuarioId;
        alerta.FechaAtendida = DateTime.UtcNow;
        await bd.SaveChangesAsync();
    }

    /// <summary>Historial de movimientos de un producto, del más reciente al más antiguo.</summary>
    public async Task<List<MovimientoInventario>> ObtenerMovimientosAsync(int productoId, int maximo = 100)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.MovimientosInventario.AsNoTracking()
            .Include(m => m.Usuario)
            .Where(m => m.ProductoId == productoId)
            .OrderByDescending(m => m.Fecha)
            .Take(maximo)
            .ToListAsync();
    }
}
