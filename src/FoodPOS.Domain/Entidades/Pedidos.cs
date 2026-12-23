namespace FoodPOS.Domain.Entidades;

public class Pedido
{
    public int Id { get; set; }
    /// <summary>Folio consecutivo visible en el ticket.</summary>
    public int Folio { get; set; }
    public int? SesionCajaId { get; set; }
    public SesionCaja? SesionCaja { get; set; }
    public int? MesaId { get; set; }
    public Mesa? Mesa { get; set; }
    public TipoPedido Tipo { get; set; }
    public int MeseroId { get; set; }
    public Usuario? Mesero { get; set; }
    public int? TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public EstadoPedido Estado { get; set; } = EstadoPedido.Abierto;
    public string? NombreCliente { get; set; }
    /// <summary>Solo para pedidos a domicilio.</summary>
    public string? Telefono { get; set; }
    /// <summary>Solo para pedidos a domicilio.</summary>
    public string? Direccion { get; set; }

    public decimal Subtotal { get; set; }
    public decimal Descuento { get; set; }
    public decimal Impuestos { get; set; }
    public decimal Propina { get; set; }
    public decimal Total { get; set; }

    public DateTime FechaApertura { get; set; } = DateTime.UtcNow;
    public DateTime? FechaCierre { get; set; }

    public List<PedidoDetalle> Detalles { get; set; } = new();
    public List<Pago> Pagos { get; set; } = new();
    public uint VersionFila { get; set; }
}

public class PedidoDetalle
{
    public int Id { get; set; }
    public int PedidoId { get; set; }
    public Pedido? Pedido { get; set; }
    public int ProductoId { get; set; }
    public Producto? Producto { get; set; }
    public decimal Cantidad { get; set; } = 1;
    /// <summary>Precio copiado al momento de la venta: si el producto cambia de precio, los reportes viejos no cambian.</summary>
    public decimal PrecioUnitario { get; set; }
    public string NombreProducto { get; set; } = "";
    public string? Notas { get; set; }
    public EstadoDetalle Estado { get; set; } = EstadoDetalle.Pendiente;
    public List<PedidoDetalleModificador> Modificadores { get; set; } = new();
}

public class PedidoDetalleModificador
{
    public int Id { get; set; }
    public int PedidoDetalleId { get; set; }
    public PedidoDetalle? PedidoDetalle { get; set; }
    public int ModificadorId { get; set; }
    public Modificador? Modificador { get; set; }
    public string Nombre { get; set; } = "";
    public decimal Precio { get; set; }
}

public class Pago
{
    public int Id { get; set; }
    public int PedidoId { get; set; }
    public Pedido? Pedido { get; set; }
    public int SesionCajaId { get; set; }
    public SesionCaja? SesionCaja { get; set; }
    public FormaPago FormaPago { get; set; }
    public decimal Monto { get; set; }
    /// <summary>Crédito o débito. Solo en pagos con tarjeta (los anteriores a este dato quedan en null).</summary>
    public TipoTarjeta? TipoTarjeta { get; set; }
    /// <summary>Tarjeta en el celular o reloj: los dígitos del voucher no son los de la tarjeta física.</summary>
    public bool ConCelular { get; set; }
    /// <summary>Tarjeta: solo la terminación (3 o 4 dígitos), nunca el número completo. Transferencia: quién paga o folio.</summary>
    public string? Referencia { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}

public class Cancelacion
{
    public int Id { get; set; }
    public int PedidoId { get; set; }
    public Pedido? Pedido { get; set; }
    public int? PedidoDetalleId { get; set; }
    public PedidoDetalle? PedidoDetalle { get; set; }
    public string Motivo { get; set; } = "";
    public int SolicitoId { get; set; }
    public Usuario? Solicito { get; set; }
    public int AutorizoId { get; set; }
    public Usuario? Autorizo { get; set; }
    public DateTime Fecha { get; set; } = DateTime.UtcNow;
}
