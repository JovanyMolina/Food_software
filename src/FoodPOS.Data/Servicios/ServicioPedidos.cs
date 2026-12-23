using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodPOS.Data.Servicios;

public record DatosPedidoNuevo(TipoPedido Tipo, int? MesaId, string? NombreCliente = null, string? Telefono = null, string? Direccion = null);

/// <summary>Lo que el cajero captura en la ventana de cobro. En efectivo, Recibido puede ser mayor (se da cambio).</summary>
/// <summary>Un producto que el mesero capturó en el celular.</summary>
public record RenglonNuevo(int ProductoId, decimal Cantidad, IReadOnlyCollection<int>? ModificadorIds = null, string? Notas = null);

/// <summary>Resultado de mandar a cocina desde el celular.</summary>
public record ResultadoEnvio(int PedidoId, int Folio, List<int> DetallesEnviados);

public record PagoCapturado(FormaPago FormaPago, decimal Recibido, string? Referencia = null, TipoTarjeta? TipoTarjeta = null,
    bool Confirmado = false, bool ConCelular = false);

/// <param name="EfectivoRecibido">Efectivo que entregó el cliente (antes de dar cambio), para el ticket.</param>
/// <param name="DetallesEnviados">Renglones que se mandaron a cocina al cobrar (para imprimir su comanda).</param>
public record ResultadoCobro(int PedidoId, int Folio, decimal Total, decimal Recibido, decimal Cambio,
    decimal EfectivoRecibido, IReadOnlyList<int> DetallesEnviados);

/// <summary>Una fila de la lista de pedidos abiertos (salón, para llevar, domicilio).</summary>
public record ResumenPedido(int Id, int Folio, TipoPedido Tipo, int? MesaId, string? Mesa, string? Cliente,
    string Mesero, DateTime FechaApertura, int Renglones, int PorEnviar, decimal Total);

/// <summary>
/// Pedidos, cocina, cancelaciones y cobro.
///
/// Reglas:
/// - Toda operación sobre un pedido bloquea su fila (FOR UPDATE): si dos PCs agregan productos
///   a la misma mesa al mismo tiempo, una espera a la otra y los totales siempre cuadran.
/// - Un renglón "Pendiente" (aún no va a cocina) se puede cambiar o quitar libremente.
///   Ya "Enviado", solo se cancela con autorización de un Administrador y queda registrado.
/// - El inventario se descuenta al enviar a cocina (o al cobrar lo que no se envió) y se regresa al cancelar,
///   dentro de la misma transacción: o se guarda todo, o nada.
/// - Una mesa solo puede tener un pedido abierto (lo garantiza también la BD).
/// </summary>
public class ServicioPedidos
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioPedidos(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    /// <summary>Importe de un renglón: cantidad × (precio + extras de modificadores).</summary>
    public static decimal Importe(PedidoDetalle detalle) =>
        Math.Round(detalle.Cantidad * (detalle.PrecioUnitario + detalle.Modificadores.Sum(m => m.Precio)), 2);

    // ===================== Consultas =====================

    public async Task<List<ResumenPedido>> ObtenerPedidosAbiertosAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Pedidos.AsNoTracking()
            .Where(p => p.Estado == EstadoPedido.Abierto)
            .OrderBy(p => p.FechaApertura)
            .Select(p => new ResumenPedido(
                p.Id, p.Folio, p.Tipo, p.MesaId,
                p.Mesa != null ? p.Mesa.Nombre : null,
                p.NombreCliente,
                p.Mesero!.Nombre,
                p.FechaApertura,
                p.Detalles.Count(d => d.Estado != EstadoDetalle.Cancelado),
                p.Detalles.Count(d => d.Estado == EstadoDetalle.Pendiente),
                p.Total))
            .ToListAsync();
    }

    /// <summary>El pedido completo, con renglones (en orden de captura), modificadores y pagos.</summary>
    public async Task<Pedido?> ObtenerPedidoAsync(int pedidoId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var pedido = await bd.Pedidos.AsNoTracking()
            .Include(p => p.Mesa)
            .Include(p => p.Mesero)
            .Include(p => p.Detalles).ThenInclude(d => d.Modificadores)
            .Include(p => p.Pagos)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == pedidoId);
        pedido?.Detalles.Sort((a, b) => a.Id.CompareTo(b.Id));
        return pedido;
    }

    public async Task<int?> ObtenerPedidoAbiertoDeMesaAsync(int mesaId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Pedidos.Where(p => p.MesaId == mesaId && p.Estado == EstadoPedido.Abierto)
            .Select(p => (int?)p.Id).FirstOrDefaultAsync();
    }

    // ===================== Abrir =====================

    public async Task<Pedido> AbrirPedidoAsync(DatosPedidoNuevo datos, int usuarioId, int? terminalId = null)
    {
        var nombre = Limpiar(datos.NombreCliente, 100, "nombre del cliente");
        var telefono = Limpiar(datos.Telefono, 20, "teléfono");
        var direccion = Limpiar(datos.Direccion, 200, "dirección");

        if (datos.Tipo == TipoPedido.Mesa && datos.MesaId is null)
            throw new InvalidOperationException("Elige la mesa del pedido.");
        if (datos.Tipo != TipoPedido.Mesa && datos.MesaId is not null)
            throw new InvalidOperationException("Solo los pedidos en mesa llevan mesa.");
        if (datos.Tipo == TipoPedido.Domicilio && direccion is null)
            throw new InvalidOperationException("Escribe la dirección de entrega.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();

        if (datos.MesaId is int mesaId)
        {
            var mesa = await BloquearMesaAsync(bd, mesaId);
            if (!mesa.Activo) throw new InvalidOperationException($"La mesa {mesa.Nombre} está desactivada.");
            if (await bd.Pedidos.AnyAsync(p => p.MesaId == mesaId && p.Estado == EstadoPedido.Abierto))
                throw new InvalidOperationException($"La mesa {mesa.Nombre} ya tiene un pedido abierto (quizá lo abrió otra PC). Actualiza la pantalla.");
            mesa.Estado = EstadoMesa.Ocupada;
        }

        var pedido = new Pedido
        {
            Tipo = datos.Tipo,
            MesaId = datos.MesaId,
            MeseroId = usuarioId,
            TerminalId = terminalId,
            NombreCliente = nombre,
            Telefono = telefono,
            Direccion = direccion,
        };
        bd.Pedidos.Add(pedido);

        try
        {
            await bd.SaveChangesAsync();
        }
        catch (DbUpdateException error) when (error.GetBaseException() is PostgresException { ConstraintName: "ux_pedidos_mesa_abierta" })
        {
            throw new InvalidOperationException("Esa mesa ya tiene un pedido abierto (lo abrió otra PC). Actualiza la pantalla.");
        }
        await transaccion.CommitAsync();
        return pedido;
    }

    // ===================== Renglones =====================

    /// <summary>
    /// Agrega un producto. Si ya hay un renglón pendiente igual (mismo producto, extras y notas),
    /// solo aumenta la cantidad.
    /// </summary>
    public async Task<PedidoDetalle> AgregarProductoAsync(int pedidoId, int productoId, decimal cantidad,
        IReadOnlyCollection<int>? modificadorIds = null, string? notas = null)
    {
        if (cantidad <= 0) throw new InvalidOperationException("La cantidad debe ser mayor a cero.");
        if (cantidad > 999) throw new InvalidOperationException("La cantidad es demasiado grande.");
        notas = Limpiar(notas, 200, "nota");
        var idsModificadores = (modificadorIds ?? Array.Empty<int>()).Distinct().OrderBy(id => id).ToList();

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, pedidoId);
        var detalle = await AgregarDentroAsync(bd, pedido, productoId, cantidad, idsModificadores, notas);
        await ReabrirMesaSiPidioCuentaAsync(bd, pedido);

        await RecalcularTotalesAsync(bd, pedido);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return detalle;
    }

    /// <summary>
    /// Lo que hace el botón "Enviar a cocina" del celular, en una sola transacción:
    /// abre el pedido de la mesa si no tiene, agrega los productos y envía todo lo pendiente.
    /// Si algo falla, no se guarda nada (ni mesa ocupada ni productos sueltos).
    /// </summary>
    public async Task<ResultadoEnvio> TomarPedidoDeMesaAsync(int mesaId, IReadOnlyList<RenglonNuevo> renglones, int usuarioId, int? terminalId)
    {
        if (renglones.Count == 0) throw new InvalidOperationException("Agrega al menos un producto.");
        if (renglones.Count > 100) throw new InvalidOperationException("Son demasiados productos en un solo envío.");
        var limpios = renglones.Select(r =>
        {
            if (r.Cantidad <= 0) throw new InvalidOperationException("La cantidad debe ser mayor a cero.");
            if (r.Cantidad > 999) throw new InvalidOperationException("La cantidad es demasiado grande.");
            return r with
            {
                Notas = Limpiar(r.Notas, 200, "nota"),
                ModificadorIds = (r.ModificadorIds ?? Array.Empty<int>()).Distinct().OrderBy(id => id).ToList(),
            };
        }).ToList();

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedidoId = await bd.Pedidos.Where(p => p.MesaId == mesaId && p.Estado == EstadoPedido.Abierto)
            .Select(p => (int?)p.Id).FirstOrDefaultAsync();

        // Mismo orden de bloqueo que el cobro (pedido y luego mesa): así nunca se traban entre sí.
        Pedido pedido;
        if (pedidoId is int existente)
        {
            pedido = await BloquearPedidoAbiertoAsync(bd, existente);
            if (pedido.MesaId != mesaId)
                throw new InvalidOperationException("Cambiaron este pedido de mesa en otra PC. Vuelve a abrir las mesas.");
            await ReabrirMesaSiPidioCuentaAsync(bd, pedido);
        }
        else
        {
            var mesa = await BloquearMesaAsync(bd, mesaId);
            if (!mesa.Activo) throw new InvalidOperationException($"La mesa {mesa.Nombre} está desactivada.");
            if (await bd.Pedidos.AnyAsync(p => p.MesaId == mesaId && p.Estado == EstadoPedido.Abierto))
                throw new InvalidOperationException($"Acaban de abrir la mesa {mesa.Nombre} en otra PC. Vuelve a pulsar Enviar.");
            mesa.Estado = EstadoMesa.Ocupada;
            pedido = new Pedido { Tipo = TipoPedido.Mesa, MesaId = mesaId, MeseroId = usuarioId, TerminalId = terminalId };
            bd.Pedidos.Add(pedido);
            await bd.SaveChangesAsync(); // para tener el folio antes de mover inventario
        }

        foreach (var renglon in limpios)
            await AgregarDentroAsync(bd, pedido, renglon.ProductoId, renglon.Cantidad, renglon.ModificadorIds!, renglon.Notas);
        await RecalcularTotalesAsync(bd, pedido);
        await bd.SaveChangesAsync(); // los renglones nuevos necesitan su id
        var enviados = await EnviarPendientesAsync(bd, pedido, usuarioId);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return new ResultadoEnvio(pedido.Id, pedido.Folio, enviados.Select(d => d.Id).ToList());
    }

    private static async Task<PedidoDetalle> AgregarDentroAsync(ContextoPos bd, Pedido pedido, int productoId, decimal cantidad,
        IReadOnlyCollection<int> idsModificadores, string? notas)
    {
        var producto = await bd.Productos.AsNoTracking().Include(p => p.Modificadores)
            .FirstOrDefaultAsync(p => p.Id == productoId)
            ?? throw new InvalidOperationException("El producto no existe.");
        if (!producto.Activo) throw new InvalidOperationException($"{producto.Nombre} ya no está a la venta.");

        var modificadores = producto.Modificadores.Where(m => idsModificadores.Contains(m.Id)).ToList();
        if (modificadores.Count != idsModificadores.Count || modificadores.Any(m => !m.Activo))
            throw new InvalidOperationException("Uno de los extras elegidos ya no existe. Vuelve a abrir el producto.");

        var igual = pedido.Detalles.FirstOrDefault(d =>
            d.Estado == EstadoDetalle.Pendiente &&
            d.ProductoId == productoId &&
            d.Notas == notas &&
            d.Modificadores.Select(m => m.ModificadorId).OrderBy(id => id).SequenceEqual(idsModificadores));

        PedidoDetalle detalle;
        if (igual is not null)
        {
            if (igual.Cantidad + cantidad > 999) throw new InvalidOperationException("La cantidad es demasiado grande.");
            igual.Cantidad += cantidad;
            detalle = igual;
        }
        else
        {
            detalle = new PedidoDetalle
            {
                ProductoId = producto.Id,
                NombreProducto = producto.Nombre,
                PrecioUnitario = producto.Precio,
                Cantidad = cantidad,
                Notas = notas,
                Modificadores = modificadores.Select(m => new PedidoDetalleModificador
                {
                    ModificadorId = m.Id, Nombre = m.Nombre, Precio = m.PrecioExtra,
                }).ToList(),
            };
            pedido.Detalles.Add(detalle);
        }
        return detalle;
    }

    /// <summary>Cambia la cantidad de un renglón que aún no va a cocina. Con 0 lo quita.</summary>
    public async Task CambiarCantidadAsync(int detalleId, decimal cantidad)
    {
        if (cantidad < 0) throw new InvalidOperationException("La cantidad no puede ser negativa.");
        if (cantidad > 999) throw new InvalidOperationException("La cantidad es demasiado grande.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, await PedidoDelRenglonAsync(bd, detalleId));
        var detalle = pedido.Detalles.First(d => d.Id == detalleId);

        if (detalle.Estado != EstadoDetalle.Pendiente)
            throw new InvalidOperationException("Este producto ya se envió a cocina. Para quitarlo usa \"Cancelar\" (pide autorización).");

        if (cantidad == 0)
        {
            pedido.Detalles.Remove(detalle);
            bd.PedidoDetalles.Remove(detalle);
        }
        else
        {
            detalle.Cantidad = cantidad;
        }

        await RecalcularTotalesAsync(bd, pedido);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }

    public Task QuitarRenglonAsync(int detalleId) => CambiarCantidadAsync(detalleId, 0);

    /// <summary>
    /// Marca los renglones pendientes como enviados y descuenta inventario.
    /// Devuelve lo que se envió (en la fase 5 se imprimirá como comanda).
    /// </summary>
    public async Task<List<PedidoDetalle>> EnviarACocinaAsync(int pedidoId, int usuarioId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, pedidoId);

        var enviados = await EnviarPendientesAsync(bd, pedido, usuarioId);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return enviados;
    }

    // ===================== Cancelaciones =====================

    /// <summary>
    /// Cancela un renglón ya enviado a cocina: necesita un Administrador que autorice y un motivo.
    /// Regresa el inventario. (Un renglón pendiente simplemente se quita, sin autorización.)
    /// </summary>
    public async Task CancelarRenglonAsync(int detalleId, string motivo, int solicitoId, int autorizoId)
    {
        motivo = Limpiar(motivo, 200, "motivo") ?? throw new InvalidOperationException("Escribe el motivo de la cancelación.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, await PedidoDelRenglonAsync(bd, detalleId));
        var detalle = pedido.Detalles.First(d => d.Id == detalleId);

        if (detalle.Estado == EstadoDetalle.Cancelado) throw new InvalidOperationException("Ese producto ya estaba cancelado.");
        if (detalle.Estado == EstadoDetalle.Pendiente)
        {
            // Aún no va a cocina: no hay nada que autorizar.
            pedido.Detalles.Remove(detalle);
            bd.PedidoDetalles.Remove(detalle);
        }
        else
        {
            await ValidarAutorizadorAsync(bd, autorizoId);
            detalle.Estado = EstadoDetalle.Cancelado;
            await InventarioDentroDeTransaccionAsync(bd, detalle, TipoMovimientoInventario.Cancelacion, solicitoId, $"Cancelación pedido {pedido.Folio}");
            await InsumosDentroDeTransaccionAsync(bd, new[] { detalle }, TipoMovimientoInventario.Cancelacion, solicitoId, $"Cancelación pedido {pedido.Folio}");
            bd.Cancelaciones.Add(new Cancelacion
            {
                PedidoId = pedido.Id, PedidoDetalleId = detalle.Id, Motivo = motivo, SolicitoId = solicitoId, AutorizoId = autorizoId,
            });
        }

        await RecalcularTotalesAsync(bd, pedido);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }

    /// <summary>
    /// Cancela el pedido completo y libera la mesa.
    /// Si algo ya se envió a cocina, necesita autorización de un Administrador (autorizoId) y motivo.
    /// </summary>
    public async Task CancelarPedidoAsync(int pedidoId, string? motivo, int solicitoId, int? autorizoId)
    {
        motivo = Limpiar(motivo, 200, "motivo");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, pedidoId);

        var enviados = pedido.Detalles.Where(d => d.Estado == EstadoDetalle.Enviado).OrderBy(d => d.ProductoId).ToList();
        if (enviados.Count > 0)
        {
            if (autorizoId is null)
                throw new InvalidOperationException("Este pedido ya tiene productos en cocina: se necesita autorización de un administrador.");
            if (motivo is null) throw new InvalidOperationException("Escribe el motivo de la cancelación.");
            await ValidarAutorizadorAsync(bd, autorizoId.Value);
        }

        foreach (var detalle in enviados)
            await InventarioDentroDeTransaccionAsync(bd, detalle, TipoMovimientoInventario.Cancelacion, solicitoId, $"Cancelación pedido {pedido.Folio}");
        await InsumosDentroDeTransaccionAsync(bd, enviados, TipoMovimientoInventario.Cancelacion, solicitoId, $"Cancelación pedido {pedido.Folio}");
        foreach (var detalle in pedido.Detalles)
            detalle.Estado = EstadoDetalle.Cancelado;

        bd.Cancelaciones.Add(new Cancelacion
        {
            PedidoId = pedido.Id,
            Motivo = motivo ?? "Pedido sin consumo",
            SolicitoId = solicitoId,
            AutorizoId = autorizoId ?? solicitoId,
        });

        pedido.Estado = EstadoPedido.Cancelado;
        pedido.FechaCierre = DateTime.UtcNow;
        await RecalcularTotalesAsync(bd, pedido);
        await LiberarMesaAsync(bd, pedido);
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }

    // ===================== Mesas =====================

    /// <summary>
    /// La mesa pidió la cuenta: queda "por cobrar" y las PCs de caja reciben el aviso.
    /// Si después piden algo más, vuelve a "ocupada".
    /// </summary>
    public async Task PedirCuentaAsync(int pedidoId, int usuarioId, int? terminalId = null)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, pedidoId);
        if (!pedido.Detalles.Any(d => d.Estado != EstadoDetalle.Cancelado))
            throw new InvalidOperationException("El pedido no tiene productos.");
        if (pedido.MesaId is not int mesaId) return; // para llevar y domicilio no tienen mesa que marcar

        var mesa = await BloquearMesaAsync(bd, mesaId);
        if (mesa.Estado == EstadoMesa.PorCobrar) return;
        mesa.Estado = EstadoMesa.PorCobrar;
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, TerminalId = terminalId, Accion = "PedirCuenta", Detalle = $"{Mesa.NombreCompleto(mesa.Nombre)}, pedido {pedido.Folio}" });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }

    /// <summary>Mesas que pidieron la cuenta, de la más antigua a la más reciente.</summary>
    public async Task<List<string>> ObtenerMesasPorCobrarAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Mesas.AsNoTracking().Where(m => m.Estado == EstadoMesa.PorCobrar && m.Activo)
            .OrderBy(m => m.Nombre).Select(m => m.Nombre).ToListAsync();
    }

    /// <summary>Pasa el pedido a otra mesa libre (los clientes se cambiaron de lugar).</summary>
    public async Task CambiarMesaAsync(int pedidoId, int nuevaMesaId)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        var pedido = await BloquearPedidoAbiertoAsync(bd, pedidoId);
        if (pedido.Tipo != TipoPedido.Mesa || pedido.MesaId is null)
            throw new InvalidOperationException("Solo los pedidos en mesa se pueden cambiar de mesa.");
        if (pedido.MesaId == nuevaMesaId) return;

        // Se bloquean las dos mesas siempre en el mismo orden, así dos PCs no se traban entre sí.
        var ids = new[] { pedido.MesaId.Value, nuevaMesaId }.OrderBy(id => id).ToList();
        var mesas = new Dictionary<int, Mesa>();
        foreach (var id in ids) mesas[id] = await BloquearMesaAsync(bd, id);

        var nueva = mesas[nuevaMesaId];
        if (!nueva.Activo) throw new InvalidOperationException($"La mesa {nueva.Nombre} está desactivada.");
        if (await bd.Pedidos.AnyAsync(p => p.MesaId == nuevaMesaId && p.Estado == EstadoPedido.Abierto))
            throw new InvalidOperationException($"La mesa {nueva.Nombre} ya está ocupada.");

        nueva.Estado = mesas[pedido.MesaId.Value].Estado; // si ya pidieron la cuenta, se conserva
        mesas[pedido.MesaId.Value].Estado = EstadoMesa.Libre;
        pedido.MesaId = nuevaMesaId;
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
    }

    // ===================== Cobro =====================

    /// <summary>
    /// Cobra el pedido en el turno de caja indicado. Acepta pagos mixtos (efectivo + tarjeta + transferencia).
    /// Solo el efectivo puede exceder el total; la diferencia es el cambio y no se guarda como venta.
    /// </summary>
    public async Task<ResultadoCobro> CobrarAsync(int pedidoId, int sesionCajaId, decimal descuento, decimal propina,
        IReadOnlyList<PagoCapturado> pagos, int cajeroId, int? terminalId = null)
    {
        if (descuento < 0) throw new InvalidOperationException("El descuento no puede ser negativo.");
        if (propina < 0) throw new InvalidOperationException("La propina no puede ser negativa.");
        if (pagos.Any(p => p.Recibido <= 0)) throw new InvalidOperationException("Cada pago debe ser mayor a cero.");
        foreach (var tarjeta in pagos.Where(p => p.FormaPago == FormaPago.Tarjeta))
        {
            if (tarjeta.TipoTarjeta is null) throw new InvalidOperationException("Elige si la tarjeta es de crédito o débito.");
            // 3 o 4, según la terminal: así tampoco se guarda por error el número completo de la tarjeta.
            var terminacion = tarjeta.Referencia?.Trim() ?? "";
            if (terminacion.Length is not (3 or 4) || !terminacion.All(char.IsAsciiDigit))
                throw new InvalidOperationException("Escribe los últimos 3 o 4 dígitos que vienen en el voucher.");
        }

        foreach (var transferencia in pagos.Where(p => p.FormaPago == FormaPago.Transferencia))
        {
            if (string.IsNullOrWhiteSpace(transferencia.Referencia))
                throw new InvalidOperationException("Escribe quién transfirió o el folio del comprobante.");
            // La captura de pantalla del cliente no basta: se puede falsificar.
            if (!transferencia.Confirmado)
                throw new InvalidOperationException("Confirma que ya viste el dinero de la transferencia en la cuenta del negocio.");
        }

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();

        var cajero = await bd.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == cajeroId && u.Activo)
            ?? throw new InvalidOperationException("El usuario no existe o está desactivado.");
        if (cajero.Rol == RolUsuario.Mesero) throw new InvalidOperationException("Los meseros no pueden cobrar.");

        var pedido = await BloquearPedidoAbiertoAsync(bd, pedidoId);
        if (!pedido.Detalles.Any(d => d.Estado != EstadoDetalle.Cancelado))
            throw new InvalidOperationException("El pedido no tiene productos.");

        // Lo que no se mandó a cocina (por ejemplo, un refresco para llevar) se descuenta del inventario ahora.
        var enviados = await EnviarPendientesAsync(bd, pedido, cajeroId);

        // El turno se bloquea: si en otra PC están haciendo el Corte Z, este cobro espera o se rechaza.
        await ServicioCaja.BloquearSesionAbiertaAsync(bd, sesionCajaId);

        var subtotal = pedido.Detalles.Where(d => d.Estado != EstadoDetalle.Cancelado).Sum(Importe);
        if (descuento > subtotal) throw new InvalidOperationException("El descuento no puede ser mayor al subtotal.");
        pedido.Descuento = Math.Round(descuento, 2);
        pedido.Propina = Math.Round(propina, 2);
        await RecalcularTotalesAsync(bd, pedido);

        var recibido = pagos.Sum(p => p.Recibido);
        var noEfectivo = pagos.Where(p => p.FormaPago != FormaPago.Efectivo).Sum(p => p.Recibido);
        if (noEfectivo > pedido.Total)
            throw new InvalidOperationException("Tarjeta y transferencia no pueden pasar del total: con ellas no se da cambio.");
        if (recibido < pedido.Total)
            throw new InvalidOperationException($"Faltan ${pedido.Total - recibido:#,0.00} por pagar.");

        var cambio = recibido - pedido.Total;
        var efectivoRecibido = pagos.Where(p => p.FormaPago == FormaPago.Efectivo).Sum(p => p.Recibido);
        var efectivoAplicado = efectivoRecibido - cambio;
        if (efectivoAplicado > 0)
            pedido.Pagos.Add(new Pago { SesionCajaId = sesionCajaId, FormaPago = FormaPago.Efectivo, Monto = efectivoAplicado });
        foreach (var pago in pagos.Where(p => p.FormaPago != FormaPago.Efectivo))
        {
            pedido.Pagos.Add(new Pago
            {
                SesionCajaId = sesionCajaId, FormaPago = pago.FormaPago, Monto = pago.Recibido,
                Referencia = Limpiar(pago.Referencia, 60, "referencia"),
                TipoTarjeta = pago.FormaPago == FormaPago.Tarjeta ? pago.TipoTarjeta : null,
                ConCelular = pago.FormaPago == FormaPago.Tarjeta && pago.ConCelular,
            });
        }

        pedido.Estado = EstadoPedido.Pagado;
        pedido.SesionCajaId = sesionCajaId;
        pedido.FechaCierre = DateTime.UtcNow;
        await LiberarMesaAsync(bd, pedido);
        bd.Bitacoras.Add(new Bitacora
        {
            UsuarioId = cajeroId, TerminalId = terminalId, Accion = "Cobro",
            Detalle = $"Pedido {pedido.Folio}: total ${pedido.Total:0.00}, recibido ${recibido:0.00}, cambio ${cambio:0.00}" +
                      string.Concat(pagos.Where(p => p.FormaPago == FormaPago.Transferencia)
                          .Select(p => $". Confirmó en el banco la transferencia de ${p.Recibido:0.00} ({p.Referencia!.Trim()})")),
        });

        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return new ResultadoCobro(pedido.Id, pedido.Folio, pedido.Total, recibido, cambio, efectivoRecibido,
            enviados.Select(d => d.Id).ToList());
    }

    // ===================== Internos =====================

    /// <summary>Bloquea el pedido y carga sus renglones con modificadores. Falla si ya no está abierto.</summary>
    private static async Task<Pedido> BloquearPedidoAbiertoAsync(ContextoPos bd, int pedidoId)
    {
        // "SELECT *" no trae la columna oculta xmin (VersionFila); se pide explícitamente.
        var pedido = await bd.Pedidos
            .FromSql($"SELECT *, xmin FROM pedidos WHERE id = {pedidoId} FOR UPDATE")
            .SingleOrDefaultAsync()
            ?? throw new InvalidOperationException("El pedido no existe.");

        if (pedido.Estado == EstadoPedido.Pagado) throw new InvalidOperationException($"El pedido {pedido.Folio} ya se cobró.");
        if (pedido.Estado == EstadoPedido.Cancelado) throw new InvalidOperationException($"El pedido {pedido.Folio} está cancelado.");

        await bd.Entry(pedido).Collection(p => p.Detalles).Query().Include(d => d.Modificadores).LoadAsync();
        return pedido;
    }

    private static async Task<Mesa> BloquearMesaAsync(ContextoPos bd, int mesaId) =>
        await bd.Mesas.FromSql($"SELECT *, xmin FROM mesas WHERE id = {mesaId} FOR UPDATE").SingleOrDefaultAsync()
        ?? throw new InvalidOperationException("La mesa no existe.");

    private static async Task<int> PedidoDelRenglonAsync(ContextoPos bd, int detalleId) =>
        await bd.PedidoDetalles.Where(d => d.Id == detalleId).Select(d => (int?)d.PedidoId).FirstOrDefaultAsync()
        ?? throw new InvalidOperationException("Ese producto ya no está en el pedido. Actualiza la pantalla.");

    private static async Task<List<PedidoDetalle>> EnviarPendientesAsync(ContextoPos bd, Pedido pedido, int usuarioId)
    {
        // Ordenados por producto: así dos PCs bloquean los productos en el mismo orden y no se traban.
        var pendientes = pedido.Detalles.Where(d => d.Estado == EstadoDetalle.Pendiente).OrderBy(d => d.ProductoId).ToList();
        foreach (var detalle in pendientes)
        {
            detalle.Estado = EstadoDetalle.Enviado;
            await InventarioDentroDeTransaccionAsync(bd, detalle, TipoMovimientoInventario.Venta, usuarioId, $"Pedido {pedido.Folio}");
        }
        // Los insumos de las recetas se bloquean después de todos los productos.
        await InsumosDentroDeTransaccionAsync(bd, pendientes, TipoMovimientoInventario.Venta, usuarioId, $"Pedido {pedido.Folio}");
        return pendientes;
    }

    private static Task<decimal?> InventarioDentroDeTransaccionAsync(ContextoPos bd, PedidoDetalle detalle,
        TipoMovimientoInventario tipo, int usuarioId, string referencia)
    {
        var cantidad = tipo == TipoMovimientoInventario.Venta ? -detalle.Cantidad : detalle.Cantidad;
        return ServicioInventario.MoverDentroDeTransaccionAsync(bd, detalle.ProductoId, cantidad, tipo, usuarioId, referencia);
    }

    /// <summary>Descuenta (venta) o regresa (cancelación) los insumos de las recetas de estos renglones.</summary>
    private static async Task InsumosDentroDeTransaccionAsync(ContextoPos bd, IEnumerable<PedidoDetalle> detalles,
        TipoMovimientoInventario tipo, int usuarioId, string referencia)
    {
        var signo = tipo == TipoMovimientoInventario.Venta ? -1 : 1;
        var consumo = await ServicioInventario.ConsumoPorRecetaAsync(bd, detalles.Select(d => (d.ProductoId, d.Cantidad)));
        await ServicioInventario.MoverInsumosDentroDeTransaccionAsync(bd,
            consumo.ToDictionary(c => c.Key, c => c.Value * signo), tipo, usuarioId, referencia);
    }

    private static async Task ValidarAutorizadorAsync(ContextoPos bd, int autorizoId)
    {
        var esAdministrador = await bd.Usuarios.AnyAsync(u => u.Id == autorizoId && u.Activo && u.Rol == RolUsuario.Administrador);
        if (!esAdministrador) throw new InvalidOperationException("Solo un administrador puede autorizar la cancelación.");
    }

    private static async Task ReabrirMesaSiPidioCuentaAsync(ContextoPos bd, Pedido pedido)
    {
        if (pedido.MesaId is not int mesaId) return;
        var mesa = await BloquearMesaAsync(bd, mesaId);
        if (mesa.Estado == EstadoMesa.PorCobrar) mesa.Estado = EstadoMesa.Ocupada;
    }

    private static async Task LiberarMesaAsync(ContextoPos bd, Pedido pedido)
    {
        if (pedido.MesaId is not int mesaId) return;
        var mesa = await BloquearMesaAsync(bd, mesaId);
        mesa.Estado = EstadoMesa.Libre;
    }

    /// <summary>
    /// Subtotal, IVA y total. Los precios ya incluyen IVA (como se acostumbra en México):
    /// el impuesto se "desglosa" del precio, no se suma.
    /// </summary>
    private static async Task RecalcularTotalesAsync(ContextoPos bd, Pedido pedido)
    {
        var activos = pedido.Detalles.Where(d => d.Estado != EstadoDetalle.Cancelado).ToList();
        var idsProductos = activos.Select(d => d.ProductoId).Distinct().ToList();
        var tasas = await bd.Productos.AsNoTracking().Where(p => idsProductos.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.TasaImpuesto);

        pedido.Subtotal = activos.Sum(Importe);
        if (pedido.Descuento > pedido.Subtotal) pedido.Descuento = pedido.Subtotal;
        var proporcionCobrada = pedido.Subtotal == 0 ? 0 : (pedido.Subtotal - pedido.Descuento) / pedido.Subtotal;
        var ivaIncluido = activos.Sum(d =>
        {
            var tasa = tasas.GetValueOrDefault(d.ProductoId);
            return Importe(d) * tasa / (1 + tasa);
        });
        pedido.Impuestos = Math.Round(ivaIncluido * proporcionCobrada, 2);
        pedido.Total = pedido.Subtotal - pedido.Descuento + pedido.Propina;
    }

    private static string? Limpiar(string? texto, int maximo, string campo)
    {
        texto = texto?.Trim();
        if (string.IsNullOrEmpty(texto)) return null;
        if (texto.Length > maximo) throw new InvalidOperationException($"El campo {campo} admite máximo {maximo} caracteres.");
        return texto;
    }
}
