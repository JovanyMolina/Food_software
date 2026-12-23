namespace FoodPOS.Domain;

// Todos los enums se guardan como texto en PostgreSQL (ver PosDbContext),
// así la base de datos se puede leer sin conocer el código.

public enum RolUsuario { Administrador, Cajero, Mesero }

public enum EstadoMesa { Libre, Ocupada, PorCobrar }

public enum TipoPedido { Mesa, ParaLlevar, Domicilio }

public enum EstadoPedido { Abierto, Pagado, Cancelado }

public enum EstadoDetalle { Pendiente, Enviado, Cancelado }

public enum EstadoSesionCaja { Abierta, Cerrada }

public enum TipoMovimientoCaja { Entrada, Salida }

public enum FormaPago { Efectivo, Tarjeta, Transferencia }

public enum TipoTarjeta { Credito, Debito }

public enum TipoMovimientoInventario { Entrada, Venta, Ajuste, Cancelacion, Merma }

public enum EstadoDispositivo { Pendiente, Autorizado, Bloqueado }
