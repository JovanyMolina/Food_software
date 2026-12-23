namespace FoodPOS.Domain.Entidades;

public class Categoria
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Si se imprime en la comanda de cocina. Por ejemplo, las bebidas que sirve la caja pueden no ir.</summary>
    public bool EnviarACocina { get; set; } = true;
    public List<Producto> Productos { get; set; } = new();
}

public class Producto
{
    public int Id { get; set; }
    public int CategoriaId { get; set; }
    public Categoria? Categoria { get; set; }
    public string Nombre { get; set; } = "";
    public decimal Precio { get; set; }
    /// <summary>Tasa de impuesto, por ejemplo 0.16 para IVA 16%.</summary>
    public decimal TasaImpuesto { get; set; } = 0.16m;
    public bool Activo { get; set; } = true;
    public string? ImagenRuta { get; set; }

    // ---- Inventario opcional ----
    /// <summary>
    /// Casilla "Controlar inventario". Si está desactivada, el producto se vende
    /// sin descontar existencias ni generar alertas (ej. platillos preparados).
    /// </summary>
    public bool ControlarInventario { get; set; }
    public decimal Existencia { get; set; }
    /// <summary>Cuando la existencia llega a este número o menos, se genera una alerta.</summary>
    public decimal StockMinimo { get; set; }
    public string UnidadMedida { get; set; } = "pza";

    public List<Modificador> Modificadores { get; set; } = new();

    /// <summary>Control de concurrencia (columna xmin de PostgreSQL) para varias PCs.</summary>
    public uint VersionFila { get; set; }
}

public class Modificador
{
    public int Id { get; set; }
    public int ProductoId { get; set; }
    public Producto? Producto { get; set; }
    public string Nombre { get; set; } = "";
    public decimal PrecioExtra { get; set; }
    public bool Activo { get; set; } = true;
}

public class Mesa
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public string? Zona { get; set; }
    public EstadoMesa Estado { get; set; } = EstadoMesa.Libre;
    public bool Activo { get; set; } = true;
    public uint VersionFila { get; set; }

    /// <summary>"M1" → "Mesa M1"; "Mesa 10" se queda igual (no "Mesa Mesa 10").</summary>
    public static string NombreCompleto(string? nombre)
    {
        nombre = (nombre ?? "").Trim();
        return nombre.StartsWith("mesa", StringComparison.OrdinalIgnoreCase) ? nombre : $"Mesa {nombre}";
    }
}
