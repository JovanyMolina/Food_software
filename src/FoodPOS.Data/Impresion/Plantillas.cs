using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;

namespace FoodPOS.Data.Impresion;

/// <summary>Datos del cobro que solo se conocen en ese momento (el cambio no se guarda en la BD).</summary>
public record DatosCobroTicket(string Cajero, decimal Recibido, decimal Cambio, decimal EfectivoRecibido, bool Reimpresion = false);

/// <summary>Arma los documentos que se imprimen. No sabe nada de impresoras: solo del contenido.</summary>
public static class Plantillas
{
    private static string Dinero(decimal valor) => valor.ToString("$#,0.00");
    private static string Cantidad(decimal valor) => valor.ToString("0.###");
    private static string FechaLocal(DateTime fechaUtc) => fechaUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    private static string Destino(Pedido pedido) => pedido.Tipo switch
    {
        TipoPedido.Mesa => Mesa.NombreCompleto(pedido.Mesa?.Nombre),
        TipoPedido.Domicilio => "DOMICILIO",
        _ => "PARA LLEVAR",
    };

    // ===================== Ticket =====================

    public const string CopiaCliente = "CLIENTE", CopiaNegocio = "COPIA DEL NEGOCIO";

    /// <summary>
    /// Ticket del cliente. Sin datos de cobro es la "cuenta" (pre-cuenta) que se lleva a la mesa.
    /// </summary>
    public static DocumentoTicket Ticket(Pedido pedido, DatosNegocio negocio, ConfiguracionImpresion configuracion,
        DatosCobroTicket? cobro = null, bool abrirCajon = false, string? copia = null)
    {
        var doc = new DocumentoTicket(configuracion.AnchoTicket, configuracion.QuitarAcentos);
        Encabezado(doc, negocio);
        if (copia is not null)
            doc.Alinear(Alineacion.Centro).Negrita(true).Texto($"*** {copia} ***").Negrita(false).Alinear(Alineacion.Izquierda).Separador();

        if (cobro is null)
        {
            doc.Alinear(Alineacion.Centro).Negrita(true).Texto("*** CUENTA ***").Negrita(false)
               .Texto("No es comprobante de pago").Alinear(Alineacion.Izquierda);
            doc.Separador();
        }
        else if (cobro.Reimpresion)
        {
            doc.Alinear(Alineacion.Centro).Negrita(true).Texto("*** REIMPRESIÓN ***").Negrita(false)
               .Texto($"Impreso: {FechaLocal(DateTime.UtcNow)}").Alinear(Alineacion.Izquierda);
            doc.Separador();
        }

        doc.Columnas($"Folio: {pedido.Folio}", FechaLocal(cobro is null ? DateTime.UtcNow : pedido.FechaCierre ?? DateTime.UtcNow));
        if (pedido.Mesero is null) doc.Texto(Destino(pedido));
        else doc.Columnas(Destino(pedido), $"Atendió: {pedido.Mesero.Nombre}");
        if (cobro is not null) doc.Texto(cobro.Reimpresion ? $"Reimprimió: {cobro.Cajero}" : $"Cobró: {cobro.Cajero}");
        if (pedido.NombreCliente is not null) doc.Texto($"Cliente: {pedido.NombreCliente}");
        if (pedido.Tipo == TipoPedido.Domicilio)
        {
            if (pedido.Telefono is not null) doc.Texto($"Tel.: {pedido.Telefono}");
            if (pedido.Direccion is not null) doc.Texto($"Entregar en: {pedido.Direccion}");
        }
        doc.Separador();

        foreach (var renglon in pedido.Detalles.Where(d => d.Estado != EstadoDetalle.Cancelado))
        {
            doc.Columnas($"{Cantidad(renglon.Cantidad)} {renglon.NombreProducto}", Dinero(ServicioPedidos.Importe(renglon)));
            foreach (var extra in renglon.Modificadores) doc.Texto($"   + {extra.Nombre}");
        }
        doc.Separador();

        if (pedido.Descuento > 0 || pedido.Propina > 0) doc.Columnas("Subtotal", Dinero(pedido.Subtotal));
        if (pedido.Descuento > 0) doc.Columnas("Descuento", "-" + Dinero(pedido.Descuento));
        if (pedido.Propina > 0) doc.Columnas("Propina", Dinero(pedido.Propina));

        // Sin cobro todavía se calcula el total al momento (la propina se decide al pagar).
        var total = cobro is null ? pedido.Subtotal - pedido.Descuento : pedido.Total;
        doc.Tamano(dobleAncho: true, dobleAlto: true).Negrita(true).Columnas("TOTAL", Dinero(total)).Normal();
        doc.Alinear(Alineacion.Derecha).Texto($"IVA incluido: {Dinero(pedido.Impuestos)}").Alinear(Alineacion.Izquierda);

        if (cobro is not null)
        {
            doc.Separador();
            if (cobro.EfectivoRecibido > 0) doc.Columnas("Efectivo", Dinero(cobro.EfectivoRecibido));
            foreach (var pago in pedido.Pagos.Where(p => p.FormaPago != FormaPago.Efectivo))
            {
                if (pago.FormaPago == FormaPago.Tarjeta)
                {
                    var tipo = pago.TipoTarjeta switch { TipoTarjeta.Credito => " crédito", TipoTarjeta.Debito => " débito", _ => "" };
                    doc.Columnas($"Tarjeta{tipo}{(pago.Referencia is null ? "" : $" **** {pago.Referencia}")}", Dinero(pago.Monto));
                    if (pago.ConCelular) doc.Texto("   Pagó con celular o reloj");
                }
                else doc.Columnas(pago.Referencia is null ? "Transferencia" : $"Transferencia ({pago.Referencia})", Dinero(pago.Monto));
            }
            // En la reimpresión no se conoce el cambio que se dio (solo se guarda lo aplicado al total).
            if (!cobro.Reimpresion && cobro.EfectivoRecibido > 0) doc.Negrita(true).Columnas("Cambio", Dinero(cobro.Cambio)).Negrita(false);
        }
        else
        {
            doc.RenglonVacio().Texto("Propina: ______________");
            if (negocio.ClabeEnCuenta && negocio.Clabe is not null)
            {
                doc.Separador().Negrita(true).Texto("PARA PAGAR CON TRANSFERENCIA").Negrita(false);
                if (negocio.Banco is not null) doc.Texto($"Banco: {negocio.Banco}");
                doc.Texto($"Titular: {negocio.TitularCuenta}").Texto($"CLABE: {negocio.ClabeLegible()}").Texto($"Concepto: Pedido {pedido.Folio}");
            }
        }

        if (copia == CopiaNegocio)
                    {
            doc.RenglonVacio().Alinear(Alineacion.Centro);
            if (pedido.Pagos.Any(p => p.FormaPago == FormaPago.Tarjeta)) doc.Texto("Engrapar al voucher de la terminal").Texto("y guardar para aclaraciones");
            else doc.Texto("Transferencia: guardar para aclaraciones");
            doc.Alinear(Alineacion.Izquierda);
        }
        else if (!string.IsNullOrWhiteSpace(negocio.MensajePie))
            doc.RenglonVacio().Alinear(Alineacion.Centro).Texto(negocio.MensajePie).Alinear(Alineacion.Izquierda);
        doc.RenglonVacio().RenglonVacio().Cortar();
        if (abrirCajon) doc.AbrirCajon();
        return doc;
    }

    private static void Encabezado(DocumentoTicket doc, DatosNegocio negocio)
    {
        doc.Alinear(Alineacion.Centro).Tamano(dobleAncho: true, dobleAlto: true).Negrita(true)
           .Texto(negocio.Nombre).Normal().Alinear(Alineacion.Centro);
        if (!string.IsNullOrWhiteSpace(negocio.Direccion)) doc.Texto(negocio.Direccion);
        var contacto = string.Join("   ", new[]
        {
            string.IsNullOrWhiteSpace(negocio.Telefono) ? null : $"Tel. {negocio.Telefono}",
            string.IsNullOrWhiteSpace(negocio.Rfc) ? null : $"RFC {negocio.Rfc}",
        }.Where(t => t is not null));
        if (contacto.Length > 0) doc.Texto(contacto);
        doc.Alinear(Alineacion.Izquierda).Separador();
    }

    // ===================== Comanda =====================

    /// <summary>
    /// Lo que se manda a cocina: letra grande, sin precios. Con cancelacion=true avisa que NO se prepare.
    /// </summary>
    public static DocumentoTicket Comanda(Pedido pedido, IEnumerable<PedidoDetalle> renglones, ConfiguracionImpresion configuracion,
        bool cancelacion = false, string? motivo = null, bool reimpresion = false)
    {
        var doc = new DocumentoTicket(configuracion.AnchoCocina, configuracion.QuitarAcentos);
        doc.Alinear(Alineacion.Centro).Tamano(dobleAncho: true, dobleAlto: true).Negrita(true);
        doc.Texto(cancelacion ? "** CANCELAR **" : "COMANDA").Texto(Destino(pedido)).Normal();
        // Para que en cocina no lo preparen dos veces.
        if (reimpresion) doc.Alinear(Alineacion.Centro).Negrita(true).Texto("** REIMPRESIÓN **").Texto("Ya se había enviado").Normal();
        doc.Columnas($"Folio {pedido.Folio}", DateTime.Now.ToString("HH:mm"));
        if (pedido.Mesero is not null) doc.Texto($"Mesero: {pedido.Mesero.Nombre}");
        if (pedido.NombreCliente is not null) doc.Texto($"Cliente: {pedido.NombreCliente}");
        if (cancelacion && motivo is not null) doc.Texto($"Motivo: {motivo}");
        doc.Separador('=');

        foreach (var renglon in renglones)
        {
            doc.Tamano(dobleAncho: false, dobleAlto: true).Negrita(true)
               .Texto($"{Cantidad(renglon.Cantidad)} x {renglon.NombreProducto}").Normal();
            foreach (var extra in renglon.Modificadores) doc.Texto($"    + {extra.Nombre}");
            if (renglon.Notas is not null) doc.Negrita(true).Texto($"    NOTA: {renglon.Notas}").Negrita(false);
        }
        doc.Separador('=').RenglonVacio().RenglonVacio().Cortar();
        return doc;
    }

    // ===================== Corte =====================

    public static DocumentoTicket Corte(ReporteCorte r, DatosNegocio negocio, ConfiguracionImpresion configuracion)
    {
        var doc = new DocumentoTicket(configuracion.AnchoTicket, configuracion.QuitarAcentos);
        Encabezado(doc, negocio);
        doc.Alinear(Alineacion.Centro).Tamano(dobleAncho: false, dobleAlto: true).Negrita(true)
           .Texto(r.EsParcial ? "CORTE X (PARCIAL)" : $"CORTE Z  -  TURNO #{r.SesionId}").Normal();
        doc.Texto($"Caja: {r.NombreCaja}");
        doc.Texto($"Abrió: {r.UsuarioApertura} {FechaLocal(r.FechaApertura)}");
        if (r.FechaCierre is not null) doc.Texto($"Cerró: {r.UsuarioCierre} {FechaLocal(r.FechaCierre.Value)}");
        else doc.Texto($"Impreso: {FechaLocal(DateTime.UtcNow)}");

        if (r.SoloConteo)
        {
            CorteSoloConteo(doc, r);
            return doc;
        }

        doc.Separador().Negrita(true).Texto("VENTAS").Negrita(false);
        foreach (var venta in r.VentasPorFormaPago)
            doc.Columnas($"{venta.FormaPago} ({venta.Pagos})", Dinero(venta.Monto));
        doc.Negrita(true).Columnas("TOTAL VENTAS", Dinero(r.TotalVentas)).Negrita(false);
        doc.Columnas("Tickets", r.NumeroTickets.ToString());
        doc.Columnas("Ticket promedio", Dinero(r.TicketPromedio));
        doc.Columnas("Descuentos", Dinero(r.Descuentos));
        doc.Columnas("Propinas", Dinero(r.Propinas));
        doc.Columnas("Cancelaciones", r.Cancelaciones.ToString());

        doc.Separador().Negrita(true).Texto("EFECTIVO").Negrita(false);
        doc.Columnas("Fondo inicial", Dinero(r.FondoInicial));
        doc.Columnas("+ Ventas en efectivo", Dinero(r.VentasEfectivo));
        doc.Columnas("+ Entradas", Dinero(r.Entradas));
        doc.Columnas("- Retiros", Dinero(r.Salidas));
        doc.Negrita(true).Columnas("= Esperado", Dinero(r.EfectivoEsperado)).Negrita(false);
        if (r.EfectivoContado is not null && r.Diferencia is not null)
        {
            doc.Columnas("Contado", Dinero(r.EfectivoContado.Value));
            var diferencia = r.Diferencia.Value;
            doc.Negrita(true).Columnas(diferencia == 0 ? "CUADRA" : diferencia > 0 ? "SOBRANTE" : "FALTANTE",
                Dinero(Math.Abs(diferencia))).Negrita(false);
            if (r.Observaciones is not null) doc.Texto($"Obs.: {r.Observaciones}");
        }

        if (r.VentasPorTipoTarjeta.Count > 0 || r.TarjetaContado > 0)
        {
            doc.Separador().Negrita(true).Texto("TARJETA").Negrita(false);
            foreach (var t in r.VentasPorTipoTarjeta) doc.Columnas($"{t.Nombre} ({t.Pagos})", Dinero(t.Monto));
            doc.Negrita(true).Columnas("= Según sistema", Dinero(r.TarjetaEsperado)).Negrita(false);
            if (r.TarjetaContado is not null && r.TarjetaDiferencia is not null)
            {
                doc.Columnas("Vouchers", Dinero(r.TarjetaContado.Value));
                var dif = r.TarjetaDiferencia.Value;
                doc.Negrita(true).Columnas(dif == 0 ? "CUADRA" : dif > 0 ? "SOBRANTE" : "FALTANTE", Dinero(Math.Abs(dif))).Negrita(false);
            }
        }

        ArqueoYMovimientos(doc, r);
        if (r.VentasPorCategoria.Count > 0)
        {
            doc.Separador().Negrita(true).Texto("POR CATEGORÍA").Negrita(false);
            foreach (var c in r.VentasPorCategoria) doc.Columnas($"{c.Nombre} ({Cantidad(c.Cantidad)})", Dinero(c.Importe));
        }
        if (r.ProductosMasVendidos.Count > 0)
        {
            doc.Separador().Negrita(true).Texto("MÁS VENDIDOS").Negrita(false);
            foreach (var p in r.ProductosMasVendidos) doc.Columnas($"{Cantidad(p.Cantidad)} {p.Nombre}", Dinero(p.Importe));
        }

        FirmasYCortar(doc, r);
        return doc;
    }

    /// <summary>Corte para el cajero: lo que contó, sin ventas, esperado ni diferencia.</summary>
    private static void CorteSoloConteo(DocumentoTicket doc, ReporteCorte r)
    {
        doc.Separador().Columnas("Fondo inicial", Dinero(r.FondoInicial));
        if (r.EfectivoContado is not null)
            doc.Negrita(true).Columnas("Efectivo contado", Dinero(r.EfectivoContado.Value)).Negrita(false);
        if (r.TarjetaContado is not null) doc.Columnas("Suma de vouchers", Dinero(r.TarjetaContado.Value));
        if (r.Observaciones is not null) doc.Texto($"Obs.: {r.Observaciones}");
        ArqueoYMovimientos(doc, r);
        FirmasYCortar(doc, r);
    }

    private static void ArqueoYMovimientos(DocumentoTicket doc, ReporteCorte r)
    {
        if (r.Arqueo.Count > 0)
        {
            doc.Separador().Negrita(true).Texto("ARQUEO").Negrita(false);
            foreach (var linea in r.Arqueo) doc.Columnas($"{linea.Cantidad} x {Dinero(linea.Denominacion)}", Dinero(linea.Importe));
        }
        if (r.Movimientos.Count > 0)
        {
            doc.Separador().Negrita(true).Texto("ENTRADAS Y RETIROS").Negrita(false);
            foreach (var m in r.Movimientos)
                doc.Columnas($"{m.Fecha.ToLocalTime():HH:mm} {m.Motivo}", (m.Tipo == TipoMovimientoCaja.Entrada ? "+" : "-") + Dinero(m.Monto));
        }
    }

    private static void FirmasYCortar(DocumentoTicket doc, ReporteCorte r)
    {
        if (!r.EsParcial)
            doc.RenglonVacio().RenglonVacio().Texto("Firma cajero: ____________________").RenglonVacio().Texto("Firma gerente: ___________________");
        doc.RenglonVacio().RenglonVacio().Cortar();
    }

    // ===================== Prueba =====================

    public static DocumentoTicket Prueba(string nombreImpresora, string terminal, int ancho, bool quitarAcentos, DatosNegocio negocio)
    {
        var doc = new DocumentoTicket(ancho, quitarAcentos);
        Encabezado(doc, negocio);
        doc.Alinear(Alineacion.Centro).Negrita(true).Texto("IMPRESIÓN DE PRUEBA").Negrita(false).Alinear(Alineacion.Izquierda);
        doc.Texto($"Impresora: {nombreImpresora}");
        doc.Texto($"PC: {terminal}");
        doc.Texto($"Fecha: {DateTime.Now:dd/MM/yyyy HH:mm}");
        doc.Separador();
        doc.Texto("Acentos: á é í ó ú ü ñ Ñ ¡ ¿");
        doc.Texto(new string('1', ancho / 2) + new string('2', ancho - ancho / 2));
        doc.Texto("La línea de arriba debe ocupar exactamente un renglón.");
        doc.Columnas("Izquierda", "Derecha");
        doc.Tamano(dobleAncho: true, dobleAlto: true).Texto("Letra grande").Normal();
        doc.RenglonVacio().RenglonVacio().Cortar();
        return doc;
    }
}
