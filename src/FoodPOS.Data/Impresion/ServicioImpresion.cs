using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Impresion;

/// <summary>
/// Imprime tickets, comandas y cortes con las impresoras de la PC que lo pide.
/// Si no hay impresora configurada, simplemente no imprime (la venta nunca depende de la impresora).
/// </summary>
public class ServicioImpresion
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;
    private readonly ServicioConfiguracion _configuracion;
    private readonly ServicioPedidos _pedidos;

    public ServicioImpresion(IDbContextFactory<ContextoPos> fabrica, ServicioConfiguracion configuracion, ServicioPedidos pedidos)
    {
        _fabrica = fabrica;
        _configuracion = configuracion;
        _pedidos = pedidos;
    }

    /// <summary>Ticket del cliente después de cobrar. Si pagó con tarjeta o transferencia sale también la copia del negocio
    /// (para aclaraciones), así nadie tiene que reimprimir. Abre el cajón si se pagó con efectivo y así está configurado.</summary>
    /// <returns>false si esta PC no tiene impresora de tickets o no está activada la impresión al cobrar.</returns>
    public async Task<bool> ImprimirTicketCobroAsync(int pedidoId, int terminalId, DatosCobroTicket cobro, bool forzar = false)
    {
        var configuracion = await _configuracion.ObtenerImpresionAsync(terminalId);
        if (!configuracion.Ticket.Configurado) return false;

        var abrirCajon = configuracion.AbrirCajonConEfectivo && cobro.EfectivoRecibido > 0;
        if (!configuracion.ImprimirTicketAlCobrar && !forzar)
        {
            // Aunque no se imprima el ticket, el cajón sí se abre para dar el cambio.
            if (abrirCajon) await EnviadorImpresion.EnviarAsync(configuracion.Ticket, SoloCajon(configuracion), "Cajón");
            return false;
        }

        var pedido = await ObtenerAsync(pedidoId);
        var negocio = await _configuracion.ObtenerNegocioAsync();
        var conCopia = pedido.Pagos.Any(p => p.FormaPago != FormaPago.Efectivo);
        var documento = Plantillas.Ticket(pedido, negocio, configuracion, cobro, abrirCajon, conCopia ? Plantillas.CopiaCliente : null);
        await EnviadorImpresion.EnviarAsync(configuracion.Ticket, documento, $"Ticket {pedido.Folio}");
        if (conCopia)
        {
            var copia = Plantillas.Ticket(pedido, negocio, configuracion, cobro, copia: Plantillas.CopiaNegocio);
            await EnviadorImpresion.EnviarAsync(configuracion.Ticket, copia, $"Ticket {pedido.Folio} negocio");
        }
        return true;
    }

    /// <summary>Copia de un ticket ya cobrado, marcada como REIMPRESIÓN. No abre el cajón.</summary>
    public async Task<(DocumentoTicket Documento, bool Impreso)> ReimprimirTicketAsync(int pedidoId, int terminalId, string usuario, int usuarioId)
    {
        var (documento, pedido, configuracion) = await ArmarReimpresionAsync(pedidoId, terminalId, usuario);
        if (!configuracion.Ticket.Configurado) return (documento, false);

        await EnviadorImpresion.EnviarAsync(configuracion.Ticket, documento, $"Reimpresion {pedido.Folio}");
        await using var bd = await _fabrica.CreateDbContextAsync();
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, TerminalId = terminalId, Accion = "ReimprimirTicket", Detalle = $"Folio {pedido.Folio}" });
        await bd.SaveChangesAsync();
        return (documento, true);
    }

    /// <summary>Cómo saldría la reimpresión, sin mandarla a la impresora (para verla en pantalla).</summary>
    public async Task<DocumentoTicket> VistaPreviaReimpresionAsync(int pedidoId, int terminalId, string usuario) =>
        (await ArmarReimpresionAsync(pedidoId, terminalId, usuario)).Documento;

    private async Task<(DocumentoTicket Documento, Pedido Pedido, ConfiguracionImpresion Configuracion)> ArmarReimpresionAsync(
        int pedidoId, int terminalId, string usuario)
    {
        var configuracion = await _configuracion.ObtenerImpresionAsync(terminalId);
        var pedido = await ObtenerAsync(pedidoId);
        if (pedido.Estado != EstadoPedido.Pagado) throw new InvalidOperationException("Solo se reimprimen tickets cobrados.");

        var efectivo = pedido.Pagos.Where(p => p.FormaPago == FormaPago.Efectivo).Sum(p => p.Monto);
        var cobro = new DatosCobroTicket(usuario, pedido.Pagos.Sum(p => p.Monto), 0, efectivo, Reimpresion: true);
        return (Plantillas.Ticket(pedido, await _configuracion.ObtenerNegocioAsync(), configuracion, cobro), pedido, configuracion);
    }

    /// <summary>La "cuenta" para llevar a la mesa antes de cobrar.</summary>
    public async Task<bool> ImprimirCuentaAsync(int pedidoId, int terminalId)
    {
        var configuracion = await _configuracion.ObtenerImpresionAsync(terminalId);
        if (!configuracion.Ticket.Configurado) return false;
        var pedido = await ObtenerAsync(pedidoId);
        var documento = Plantillas.Ticket(pedido, await _configuracion.ObtenerNegocioAsync(), configuracion);
        await EnviadorImpresion.EnviarAsync(configuracion.Ticket, documento, $"Cuenta {pedido.Folio}");
        return true;
    }

    /// <summary>
    /// Vuelve a imprimir todo lo que ya está en cocina (por ejemplo, se perdió el papel o se atoró la impresora).
    /// Sale marcada como reimpresión y queda en la bitácora.
    /// </summary>
    /// <returns>Cuántos renglones se imprimieron (0 si esta PC no tiene impresora de cocina).</returns>
    public async Task<int> ReimprimirComandaAsync(int pedidoId, int terminalId, int usuarioId)
    {
        var pedido = await ObtenerAsync(pedidoId);
        var enCocina = pedido.Detalles.Where(d => d.Estado == EstadoDetalle.Enviado).Select(d => d.Id).ToList();
        if (enCocina.Count == 0) throw new InvalidOperationException("Todavía no se ha enviado nada a cocina.");

        var impresos = await ImprimirComandaAsync(pedidoId, enCocina, terminalId, reimpresion: true);
        if (impresos > 0)
        {
            await using var bd = await _fabrica.CreateDbContextAsync();
            bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, TerminalId = terminalId, Accion = "ReimprimirComanda", Detalle = $"Pedido {pedido.Folio}" });
            await bd.SaveChangesAsync();
        }
        return impresos;
    }

    /// <summary>
    /// Comanda de cocina con los renglones indicados. Omite los de categorías marcadas "no va a cocina".
    /// Con cancelacion=true imprime el aviso de que no se preparen.
    /// </summary>
    /// <returns>Cuántos renglones se imprimieron (0 si no hay impresora de cocina o nada va a cocina).</returns>
    public async Task<int> ImprimirComandaAsync(int pedidoId, IReadOnlyCollection<int> detalleIds, int terminalId,
        bool cancelacion = false, string? motivo = null, bool reimpresion = false)
    {
        if (detalleIds.Count == 0) return 0;
        var configuracion = await _configuracion.ObtenerImpresionAsync(terminalId);
        if (!configuracion.Cocina.Configurado) return 0;

        var pedido = await ObtenerAsync(pedidoId);
        var renglones = pedido.Detalles.Where(d => detalleIds.Contains(d.Id)).ToList();

        await using (var bd = await _fabrica.CreateDbContextAsync())
        {
            var productos = renglones.Select(d => d.ProductoId).Distinct().ToList();
            var noVanACocina = await bd.Productos.AsNoTracking()
                .Where(p => productos.Contains(p.Id) && !p.Categoria!.EnviarACocina)
                .Select(p => p.Id).ToListAsync();
            renglones = renglones.Where(d => !noVanACocina.Contains(d.ProductoId)).ToList();
        }
        if (renglones.Count == 0) return 0;

        var documento = Plantillas.Comanda(pedido, renglones, configuracion, cancelacion, motivo, reimpresion);
        await EnviadorImpresion.EnviarAsync(configuracion.Cocina, documento, $"{(cancelacion ? "Cancelación" : "Comanda")} {pedido.Folio}");
        return renglones.Count;
    }

    public async Task<bool> ImprimirCorteAsync(ReporteCorte reporte, int terminalId)
    {
        var configuracion = await _configuracion.ObtenerImpresionAsync(terminalId);
        if (!configuracion.Ticket.Configurado) return false;
        var documento = Plantillas.Corte(reporte, await _configuracion.ObtenerNegocioAsync(), configuracion);
        await EnviadorImpresion.EnviarAsync(configuracion.Ticket, documento, reporte.EsParcial ? "Corte X" : $"Corte Z {reporte.SesionId}");
        return true;
    }

    /// <summary>Abre el cajón sin venta (por ejemplo, para dar cambio). Queda en la bitácora.</summary>
    public async Task AbrirCajonAsync(int terminalId, int usuarioId, string motivo)
    {
        var configuracion = await _configuracion.ObtenerImpresionAsync(terminalId);
        if (!configuracion.Ticket.Configurado)
            throw new InvalidOperationException("Esta PC no tiene impresora de tickets; el cajón se conecta a ella.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, TerminalId = terminalId, Accion = "AbrirCajon", Detalle = motivo });
        await bd.SaveChangesAsync();
        await EnviadorImpresion.EnviarAsync(configuracion.Ticket, SoloCajon(configuracion), "Cajón");
    }

    /// <summary>
    /// Prueba de una impresora con lo que está capturado en pantalla (aunque todavía no se guarde).
    /// Sin impresora elegida solo arma la vista previa.
    /// </summary>
    public async Task<DocumentoTicket> ImprimirPruebaAsync(DestinoImpresora destino, int ancho, bool quitarAcentos, string terminal)
    {
        var nombre = destino.Configurado ? destino.Direccion : "(solo vista previa)";
        var documento = Plantillas.Prueba(nombre, terminal, ancho, quitarAcentos, await _configuracion.ObtenerNegocioAsync());
        if (destino.Configurado) await EnviadorImpresion.EnviarAsync(destino, documento, "Prueba FoodPOS");
        return documento;
    }

    private static DocumentoTicket SoloCajon(ConfiguracionImpresion configuracion) =>
        new DocumentoTicket(configuracion.AnchoTicket).AbrirCajon();

    private async Task<Pedido> ObtenerAsync(int pedidoId) =>
        await _pedidos.ObtenerPedidoAsync(pedidoId) ?? throw new InvalidOperationException("El pedido no existe.");
}
