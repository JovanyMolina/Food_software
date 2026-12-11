namespace FoodPOS.Domain.Entidades;

/// <summary>Historial de cada cambio de existencia (solo productos con ControlarInventario).</summary>
public class MovimientoInventario
{
    public long Id { get; set; }
    public int ProductoId { get; set; }
    public Producto? Producto { get; set; }
    public TipoMovimientoInventario Tipo { get; set; }
    /// <summary>Positivo = entra, negativo = sale.</summary>
    public decimal Cantidad { get; set; }
    public decimal ExistenciaResultante { get; set; }
    public string? Referencia { get; set; }
    public int? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Mensaje al sistema cuando un producto con inventario llega a su stock mínimo.
/// Todas las PCs lo ven. Solo existe una alerta pendiente por producto (índice único parcial),
/// así dos PCs vendiendo a la vez no duplican el aviso.
/// </summary>
public class AlertaInventario
{
    public int Id { get; set; }
    /// <summary>La alerta es de un producto o de un insumo (uno de los dos).</summary>
    public int? ProductoId { get; set; }
    public Producto? Producto { get; set; }
    public int? InsumoId { get; set; }
    public Insumo? Insumo { get; set; }
    public string Mensaje { get; set; } = "";
    public decimal Existencia { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public bool Atendida { get; set; }
    public int? AtendidaPorId { get; set; }
    public Usuario? AtendidaPor { get; set; }
    public DateTime? FechaAtendida { get; set; }
}
