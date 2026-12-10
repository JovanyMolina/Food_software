namespace FoodPOS.Data.Impresion;

public enum TipoImpresora
{
    /// <summary>No imprime.</summary>
    Ninguna,
    /// <summary>Impresora instalada en Windows (USB o compartida, por ejemplo \\SERVIDOR\Cocina).</summary>
    Windows,
    /// <summary>Impresora de red por IP (puerto 9100, el estándar de las térmicas).</summary>
    Red,
    /// <summary>Guarda el ticket como .txt en una carpeta. Sirve para probar sin impresora.</summary>
    Archivo,
}

/// <summary>A dónde se manda un documento. Direccion: nombre en Windows, "IP:puerto" o carpeta.</summary>
public record DestinoImpresora(TipoImpresora Tipo, string Direccion = "")
{
    public static readonly DestinoImpresora Ninguno = new(TipoImpresora.Ninguna);
    public bool Configurado => Tipo != TipoImpresora.Ninguna && !string.IsNullOrWhiteSpace(Direccion);
}

/// <summary>Impresoras de UNA PC. Cada PC tiene la suya, guardada en la base de datos.</summary>
public record ConfiguracionImpresion
{
    public DestinoImpresora Ticket { get; init; } = DestinoImpresora.Ninguno;
    public DestinoImpresora Cocina { get; init; } = DestinoImpresora.Ninguno;
    /// <summary>Caracteres por renglón: 48 para papel de 80 mm, 32 para 58 mm.</summary>
    public int AnchoTicket { get; init; } = 48;
    public int AnchoCocina { get; init; } = 48;
    /// <summary>Imprime el ticket automáticamente al cobrar.</summary>
    public bool ImprimirTicketAlCobrar { get; init; } = true;
    /// <summary>Abre el cajón (conectado a la impresora de tickets) al cobrar con efectivo.</summary>
    public bool AbrirCajonConEfectivo { get; init; } = true;
    /// <summary>Para impresoras que no muestran bien la ñ ni los acentos.</summary>
    public bool QuitarAcentos { get; init; }
}

/// <summary>Datos del encabezado y pie del ticket. Son los mismos para todas las PCs.</summary>
public record DatosNegocio
{
    public string Nombre { get; init; } = "Mi Restaurante";
    public string? Direccion { get; init; }
    public string? Telefono { get; init; }
    public string? Rfc { get; init; }
    public string? MensajePie { get; init; } = "¡Gracias por su visita!";
}
