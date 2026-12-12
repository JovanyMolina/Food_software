namespace FoodPOS.Domain.Entidades;

/// <summary>
/// Materia prima que no se vende sola (tortilla, carne, queso, aceite...).
/// Se descuenta por medio de las recetas de los productos.
/// </summary>
public class Insumo
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>kg, g, l, ml, pza...</summary>
    public string Unidad { get; set; } = "kg";
    public decimal Existencia { get; set; }
    public decimal StockMinimo { get; set; }
    /// <summary>Costo promedio por unidad; se recalcula con cada compra.</summary>
    public decimal CostoUnitario { get; set; }
    public bool Activo { get; set; } = true;
    public uint VersionFila { get; set; }
}

/// <summary>Cuánto de un insumo lleva UNA unidad del producto (por ejemplo, 1 taco = 0.03 kg de carne).</summary>
public class RecetaRenglon
{
    public int Id { get; set; }
    public int ProductoId { get; set; }
    public Producto? Producto { get; set; }
    public int InsumoId { get; set; }
    public Insumo? Insumo { get; set; }
    public decimal Cantidad { get; set; }
}

/// <summary>Historial de cada cambio de existencia de un insumo.</summary>
public class MovimientoInsumo
{
    public long Id { get; set; }
    public int InsumoId { get; set; }
    public Insumo? Insumo { get; set; }
    public TipoMovimientoInventario Tipo { get; set; }
    /// <summary>Positivo = entra, negativo = sale.</summary>
    public decimal Cantidad { get; set; }
    public decimal ExistenciaResultante { get; set; }
    public string? Referencia { get; set; }
    public int? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}

/// <summary>A quién se le compra: carnicería, tortillería, distribuidora de refrescos...</summary>
public class Proveedor
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    /// <summary>Persona con quien se trata.</summary>
    public string? Contacto { get; set; }
    public string? Telefono { get; set; }
    public string? Correo { get; set; }
    public string? Rfc { get; set; }
    /// <summary>Días de entrega, condiciones de pago, cuenta para transferencia...</summary>
    public string? Notas { get; set; }
    public bool Activo { get; set; } = true;
}

/// <summary>Compra a un proveedor: surte insumos y/o productos con inventario.</summary>
public class Compra
{
    public int Id { get; set; }
    /// <summary>Opcional: una compra en el mercado puede no tener proveedor registrado.</summary>
    public int? ProveedorId { get; set; }
    public Proveedor? ProveedorRegistrado { get; set; }
    /// <summary>Nombre del proveedor al momento de la compra (se conserva aunque después se renombre).</summary>
    public string? Proveedor { get; set; }
    /// <summary>Número de factura o nota del proveedor.</summary>
    public string? Factura { get; set; }
    public string? Notas { get; set; }
    public decimal Total { get; set; }
    public int UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public List<CompraRenglon> Renglones { get; set; } = new();
}

/// <summary>Un renglón de la compra: es de un insumo o de un producto (uno de los dos).</summary>
public class CompraRenglon
{
    public int Id { get; set; }
    public int CompraId { get; set; }
    public Compra? Compra { get; set; }
    public int? InsumoId { get; set; }
    public Insumo? Insumo { get; set; }
    public int? ProductoId { get; set; }
    public Producto? Producto { get; set; }
    /// <summary>Nombre y unidad al momento de la compra (por si después se renombra).</summary>
    public string Descripcion { get; set; } = "";
    public decimal Cantidad { get; set; }
    public decimal CostoUnitario { get; set; }
    public decimal Importe { get; set; }
}

/// <summary>Conteo físico: se compara lo que dice el sistema con lo que hay en el almacén y se ajusta.</summary>
public class ConteoInventario
{
    public int Id { get; set; }
    public string? Notas { get; set; }
    public int UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public List<ConteoRenglon> Renglones { get; set; } = new();
}

public class ConteoRenglon
{
    public int Id { get; set; }
    public int ConteoId { get; set; }
    public ConteoInventario? Conteo { get; set; }
    public int? InsumoId { get; set; }
    public Insumo? Insumo { get; set; }
    public int? ProductoId { get; set; }
    public Producto? Producto { get; set; }
    public string Descripcion { get; set; } = "";
    /// <summary>Lo que decía el sistema al guardar el conteo.</summary>
    public decimal Esperado { get; set; }
    public decimal Contado { get; set; }
    /// <summary>Contado − Esperado. Negativo = faltante.</summary>
    public decimal Diferencia { get; set; }
    /// <summary>Costo por unidad al momento del conteo (para saber cuánto dinero representa la diferencia).</summary>
    public decimal CostoUnitario { get; set; }
}
