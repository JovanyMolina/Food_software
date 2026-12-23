using System.Net;
using System.Net.Sockets;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;

namespace FoodPOS.Pruebas;

/// <summary>Formato de los documentos (sin base de datos).</summary>
public class DocumentoTicketPruebas
{
    [Fact]
    public void Partir_NoPasaDelAnchoNiCortaPalabras()
    {
        var renglones = DocumentoTicket.Partir("Hamburguesa doble con queso y tocino extra", 16);

        Assert.All(renglones, r => Assert.True(r.Length <= 16, r));
        Assert.Equal("Hamburguesa", renglones[0]);
        Assert.Equal("Hamburguesa doble con queso y tocino extra", string.Join(" ", renglones));
    }

    [Fact]
    public void Columnas_PegaElImporteALaDerecha()
    {
        var doc = new DocumentoTicket(32).Columnas("Subtotal", "$75.00");

        var renglon = doc.VistaPrevia.TrimEnd('\r', '\n');
        Assert.Equal(32, renglon.Length);
        Assert.StartsWith("Subtotal", renglon);
        Assert.EndsWith("$75.00", renglon);
    }

    [Fact]
    public void Columnas_ConNombreLargo_UsaVariosRenglones()
    {
        var doc = new DocumentoTicket(32).Columnas("2 Orden de tacos al pastor con todo y piña", "$120.00");

        var renglones = Renglones(doc);
        Assert.True(renglones.Count >= 2);
        Assert.All(renglones, r => Assert.True(r.Length <= 32, r));
        Assert.EndsWith("$120.00", renglones[^1]);
    }

    [Fact]
    public void Sangria_SeRespetaAunqueElTextoOcupeVariosRenglones()
    {
        var doc = new DocumentoTicket(24).Texto("   + Extra queso gratinado con chile");

        var renglones = Renglones(doc);
        Assert.True(renglones.Count >= 2);
        Assert.All(renglones, r => Assert.StartsWith("   ", r));
        Assert.All(renglones, r => Assert.True(r.Length <= 24, r));
    }

    [Fact]
    public void Acentos_SeMandanEnPagina850_OSeQuitanSiSePide()
    {
        var conAcentos = new DocumentoTicket(32).Texto("Piña").Bytes;
        Assert.Contains((byte)0xA4, conAcentos); // ñ en la página de códigos 850

        var sinAcentos = new DocumentoTicket(32, quitarAcentos: true).Texto("¡Piña acompañada!").VistaPrevia;
        Assert.Contains("!Pina acompanada!", sinAcentos);
    }

    [Fact]
    public void CorteYCajon_MandanSusComandos()
    {
        var bytes = new DocumentoTicket(48).Cortar().AbrirCajon().Bytes;

        Assert.Equal(new byte[] { 0x1B, 0x40 }, bytes[..2]);                      // ESC @ (reiniciar)
        Assert.True(Contiene(bytes, new byte[] { 0x1D, 0x56, 66, 3 }));            // GS V (cortar)
        Assert.True(Contiene(bytes, new byte[] { 0x1B, 0x70, 0, 25, 250 }));       // ESC p (cajón)
    }

    [Fact]
    public void DireccionDeRed_AceptaIpConOSinPuerto()
    {
        Assert.Equal(("192.168.1.50", 9100), EnviadorImpresion.LeerDireccionRed("192.168.1.50"));
        Assert.Equal(("192.168.1.50", 9101), EnviadorImpresion.LeerDireccionRed(" 192.168.1.50:9101 "));
        Assert.Throws<InvalidOperationException>(() => EnviadorImpresion.LeerDireccionRed("192.168.1.50:abc"));
    }

    [Fact]
    public async Task ImpresoraDeRed_RecibeExactamenteLosBytes()
    {
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        var recibido = Task.Run(async () =>
        {
            using var cliente = await escucha.AcceptTcpClientAsync();
            using var memoria = new MemoryStream();
            await cliente.GetStream().CopyToAsync(memoria);
            return memoria.ToArray();
        });

        var documento = new DocumentoTicket(32).Texto("Hola cocina").Cortar();
        await EnviadorImpresion.EnviarAsync(new DestinoImpresora(TipoImpresora.Red, $"127.0.0.1:{puerto}"), documento);

        Assert.Equal(documento.Bytes, await recibido);
        escucha.Stop();
    }

    [Fact]
    public async Task ImpresoraDeRedApagada_DaUnMensajeClaro()
    {
        var escucha = new TcpListener(IPAddress.Loopback, 0);
        escucha.Start();
        var puerto = ((IPEndPoint)escucha.LocalEndpoint).Port;
        escucha.Stop(); // nadie escucha en ese puerto: como una impresora apagada

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            EnviadorImpresion.EnviarAsync(new DestinoImpresora(TipoImpresora.Red, $"127.0.0.1:{puerto}"), new DocumentoTicket(32).Texto("x")));
        Assert.Contains("impresora", error.Message);
    }

    internal static List<string> Renglones(DocumentoTicket doc) =>
        doc.VistaPrevia.Split('\n').Select(r => r.TrimEnd('\r')).Where(r => r.Length > 0).ToList();

    private static bool Contiene(byte[] datos, byte[] buscado) =>
        Enumerable.Range(0, datos.Length - buscado.Length + 1).Any(i => datos.AsSpan(i, buscado.Length).SequenceEqual(buscado));
}

/// <summary>Plantillas e impresión con datos reales de la base de pruebas (impresora "archivo").</summary>
[Collection(ColeccionBaseDatos.Nombre)]
public class ImpresionPruebas : IDisposable
{
    private readonly BaseDatosPruebas _bd;
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "foodpos_pruebas_impresion", Guid.NewGuid().ToString("N"));

    public ImpresionPruebas(BaseDatosPruebas bd) => _bd = bd;

    public void Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
    }

    private async Task<Terminal> TerminalConImpresorasDeArchivoAsync(bool imprimirAlCobrar = true)
    {
        var terminal = await new ServicioTerminales(_bd.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("PC"));
        await _bd.Configuracion.GuardarImpresionAsync(terminal.Id, new ConfiguracionImpresion
        {
            Ticket = new DestinoImpresora(TipoImpresora.Archivo, Path.Combine(_carpeta, "ticket")),
            Cocina = new DestinoImpresora(TipoImpresora.Archivo, Path.Combine(_carpeta, "cocina")),
            AnchoTicket = 42,
            AnchoCocina = 32,
            ImprimirTicketAlCobrar = imprimirAlCobrar,
        }, null);
        return terminal;
    }

    private string LeerUnico(string subcarpeta) => File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(_carpeta, subcarpeta))));

    private async Task<SesionCaja> AbrirCajaAsync()
    {
        var caja = await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        return await _bd.Caja.AbrirSesionAsync(caja.Id, 100, (await _bd.ObtenerCajeroCompartidoAsync()).Id);
    }

    [Fact]
    public async Task Configuracion_SeGuardaPorPC_YValidaLaIp()
    {
        var terminal = await new ServicioTerminales(_bd.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("PC"));
        var otra = await new ServicioTerminales(_bd.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("PC"));

        await _bd.Configuracion.GuardarImpresionAsync(terminal.Id, new ConfiguracionImpresion
        {
            Cocina = new DestinoImpresora(TipoImpresora.Red, " 192.168.1.80 "), AnchoTicket = 32,
        }, null);

        var leida = await _bd.Configuracion.ObtenerImpresionAsync(terminal.Id);
        Assert.Equal("192.168.1.80", leida.Cocina.Direccion);
        Assert.Equal(32, leida.AnchoTicket);
        Assert.False((await _bd.Configuracion.ObtenerImpresionAsync(otra.Id)).Cocina.Configurado);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Configuracion.GuardarImpresionAsync(terminal.Id,
            new ConfiguracionImpresion { Ticket = new DestinoImpresora(TipoImpresora.Red, "192.168.1.80:xyz") }, null));
    }

    [Fact]
    public async Task DatosDelNegocio_SeGuardanYSalenEnElTicket()
    {
        await _bd.Configuracion.GuardarNegocioAsync(new DatosNegocio { Nombre = "  Tacos Don Pepe ", Rfc = "xaxx010101000" }, null);

        var negocio = await _bd.Configuracion.ObtenerNegocioAsync();
        Assert.Equal("Tacos Don Pepe", negocio.Nombre);
        Assert.Equal("XAXX010101000", negocio.Rfc);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Configuracion.GuardarNegocioAsync(new DatosNegocio { Nombre = " " }, null));
    }

    [Fact]
    public async Task CobroCompleto_ImprimeComandaYTicket_SinLoCancelado()
    {
        var terminal = await TerminalConImpresorasDeArchivoAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var tacos = await _bd.CrearProductoAsync(controlarInventario: false); // $25
        var bebidas = await _bd.Catalogo.GuardarCategoriaAsync(0, BaseDatosPruebas.Unico("Bebidas"), 0, true, null, enviarACocina: false);
        var refresco = await _bd.Catalogo.GuardarProductoAsync(new DatosProducto { CategoriaId = bebidas.Id, Nombre = BaseDatosPruebas.Unico("Refresco"), Precio = 20 }, null);

        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Rosa"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, tacos.Id, 3, notas: "sin cebolla");
        var refrescoRenglon = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, refresco.Id, 1);
        var quemado = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, tacos.Id, 1, notas: "bien dorado");
        await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, cajero.Id);
        await _bd.Pedidos.CancelarRenglonAsync(quemado.Id, "Se quemó", cajero.Id, admin.Id);

        var resultado = await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, new[] { new PagoCapturado(FormaPago.Efectivo, 100) }, cajero.Id);
        Assert.Equal(95, resultado.Total);
        Assert.Empty(resultado.DetallesEnviados); // ya se había enviado todo

        // Comanda: solo los tacos (las bebidas no van a cocina) y sin precios.
        var impresos = await _bd.Impresion.ImprimirComandaAsync(pedido.Id, new[] { refrescoRenglon.Id, (await _bd.Pedidos.ObtenerPedidoAsync(pedido.Id))!.Detalles[0].Id }, terminal.Id);
        Assert.Equal(1, impresos);
        var comanda = LeerUnico("cocina");
        Assert.Contains("NOTA: sin cebolla", comanda);
        Assert.DoesNotContain("Refresco", comanda);
        Assert.DoesNotContain("$", comanda);

        // Ticket: sin lo cancelado, con el total, el cambio y el cajón.
        Assert.True(await _bd.Impresion.ImprimirTicketCobroAsync(pedido.Id, terminal.Id, new DatosCobroTicket(cajero.Nombre, 100, 5, 100)));
        var ticket = LeerUnico("ticket");
        Assert.Contains($"Folio: {pedido.Folio}", ticket);
        Assert.Contains("$ 9 5 . 0 0", ticket); // el total va en letra doble (en la vista previa, con espacios)
        Assert.Contains("Cambio", ticket);
        Assert.Contains("$5.00", ticket);
        Assert.Contains("[se abre el cajón]", ticket);
        Assert.DoesNotContain("bien dorado", ticket);
        Assert.Equal(2, ticket.Split('\n').Count(r => r.Contains("$") && (r.Contains(tacos.Nombre[..10]) || r.Contains(refresco.Nombre[..10]))));
        Assert.All(ticket.Split('\n').Select(r => r.TrimEnd('\r')), r => Assert.True(r.Length <= 42, $"Renglón muy largo: \"{r}\""));
    }

    [Fact]
    public async Task CancelacionDeLoQueYaEstaEnCocina_ImprimeAvisoDeCancelar()
    {
        var terminal = await TerminalConImpresorasDeArchivoAsync();
        var mesero = await _bd.ObtenerMeseroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var mesa = await _bd.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("M"), null, true, null);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), mesero.Id);
        var renglon = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);
        await _bd.Pedidos.EnviarACocinaAsync(pedido.Id, mesero.Id);
        await _bd.Pedidos.CancelarRenglonAsync(renglon.Id, "Cliente se fue", mesero.Id, admin.Id);

        await _bd.Impresion.ImprimirComandaAsync(pedido.Id, new[] { renglon.Id }, terminal.Id, cancelacion: true, motivo: "Cliente se fue");

        var aviso = LeerUnico("cocina");
        Assert.Contains("C A N C E L A R", aviso); // letra doble en la vista previa
        Assert.Contains($"M e s a   {mesa.Nombre[0]}", aviso);
        Assert.Contains("Motivo: Cliente se fue", aviso);
    }

    [Fact]
    public async Task CobroQueEnviaPendientes_LosDevuelveParaLaComanda()
    {
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
        var renglon = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);

        var resultado = await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, new[] { new PagoCapturado(FormaPago.Tarjeta, 25, "4321", TipoTarjeta.Debito) }, cajero.Id);

        Assert.Equal(new[] { renglon.Id }, resultado.DetallesEnviados);
        Assert.Equal(0, resultado.EfectivoRecibido);
    }

    [Fact]
    public async Task CobroConTarjeta_ImprimeCopiaDelClienteYDelNegocio()
    {
        var terminal = await TerminalConImpresorasDeArchivoAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);
        await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
            new[] { new PagoCapturado(FormaPago.Tarjeta, 30, "4321", TipoTarjeta.Credito, ConCelular: true), new PagoCapturado(FormaPago.Efectivo, 50) }, cajero.Id);

        Assert.True(await _bd.Impresion.ImprimirTicketCobroAsync(pedido.Id, terminal.Id, new DatosCobroTicket(cajero.Nombre, 80, 30, 50)));

        var tickets = Directory.GetFiles(Path.Combine(_carpeta, "ticket"), "*.txt").Select(File.ReadAllText).ToList();
        Assert.Equal(2, tickets.Count);
        var cliente = Assert.Single(tickets, t => t.Contains("*** CLIENTE ***"));
        var negocio = Assert.Single(tickets, t => t.Contains("*** COPIA DEL NEGOCIO ***"));
        Assert.All(tickets, t => Assert.Contains("**** 4321", t));
        Assert.All(tickets, t => Assert.Contains("Pagó con celular o reloj", t));
        Assert.Contains("Engrapar al voucher", negocio);
        Assert.DoesNotContain("Engrapar", cliente);
        // El cajón se abre una sola vez.
        Assert.Contains("[se abre el cajón]", cliente);
        Assert.DoesNotContain("[se abre el cajón]", negocio);
    }

    [Theory]
    [InlineData("032180000118359719", true)]
    [InlineData("032180000118359718", false)] // dígito de control
    [InlineData("03218000011835971", false)]  // faltan dígitos
    [InlineData("03218000011835971x", false)]
    public void Clabe_SeRevisaConSuDigitoDeControl(string clabe, bool valida) => Assert.Equal(valida, DatosNegocio.ClabeValida(clabe));

    [Fact]
    public async Task Transferencia_SeConfirma_ImprimeDosTicketsYSeEncuentra()
    {
        var anterior = await _bd.Configuracion.ObtenerNegocioAsync();
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _bd.Configuracion.GuardarNegocioAsync(anterior with { TitularCuenta = "Ana", Clabe = "123" }, null));
            Assert.Contains("CLABE", error.Message);
            await _bd.Configuracion.GuardarNegocioAsync(anterior with
            {
                Banco = "Banco Prueba", TitularCuenta = "Tacos SA", Clabe = "032 180 000 118 359 719", ClabeEnCuenta = true,
            }, null);

            var terminal = await TerminalConImpresorasDeArchivoAsync();
            var cajero = await _bd.ObtenerCajeroCompartidoAsync();
            var sesion = await AbrirCajaAsync();
            var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25
            var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
            await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);

            await _bd.Impresion.ImprimirCuentaAsync(pedido.Id, terminal.Id);
            var cuenta = LeerUnico("ticket");
            Assert.Contains("CLABE: 032 180 000 118 359 719", cuenta);
            Assert.Contains($"Concepto: Pedido {pedido.Folio}", cuenta);
            foreach (var archivo in Directory.GetFiles(Path.Combine(_carpeta, "ticket"))) File.Delete(archivo);

            Task Cobrar(string? quien, bool confirmado) => _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
                new[] { new PagoCapturado(FormaPago.Transferencia, 50, quien, Confirmado: confirmado) }, cajero.Id);
            Assert.Contains("quién transfirió", (await Assert.ThrowsAsync<InvalidOperationException>(() => Cobrar(" ", true))).Message);
            Assert.Contains("ya viste el dinero", (await Assert.ThrowsAsync<InvalidOperationException>(() => Cobrar("Rosa Díaz", false))).Message);
            await Cobrar("Rosa Díaz", true);

            await _bd.Impresion.ImprimirTicketCobroAsync(pedido.Id, terminal.Id, new DatosCobroTicket(cajero.Nombre, 50, 0, 0));
            var tickets = Directory.GetFiles(Path.Combine(_carpeta, "ticket"), "*.txt").Select(File.ReadAllText).ToList();
            Assert.Equal(2, tickets.Count);
            var copia = Assert.Single(tickets, t => t.Contains("COPIA DEL NEGOCIO"));
            Assert.Contains("Transferencia (Rosa Díaz)", copia);
            Assert.DoesNotContain("voucher", copia);
            Assert.All(tickets, t => Assert.DoesNotContain("CLABE", t)); // ya está pagado

            var ayer = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
            var manana = DateOnly.FromDateTime(DateTime.Today.AddDays(1));
            var encontrado = Assert.Single(await _bd.Reportes.BuscarTicketsAsync(ayer, manana, referencia: "rosa d"));
            Assert.Equal((pedido.Id, "Transferencia Rosa Díaz"), (encontrado.PedidoId, encontrado.FormaPago));
        }
        finally
        {
            await _bd.Configuracion.GuardarNegocioAsync(anterior, null);
        }
    }

    [Fact]
    public async Task SinImpresoras_NoImprimeNiFalla()
    {
        var terminal = await new ServicioTerminales(_bd.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("PC"));
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), (await _bd.ObtenerMeseroCompartidoAsync()).Id);
        var renglon = await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);

        Assert.Equal(0, await _bd.Impresion.ImprimirComandaAsync(pedido.Id, new[] { renglon.Id }, terminal.Id));
        Assert.False(await _bd.Impresion.ImprimirCuentaAsync(pedido.Id, terminal.Id));
    }

    [Fact]
    public async Task CuentaYCorte_SeImprimen()
    {
        var terminal = await TerminalConImpresorasDeArchivoAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);

        Assert.True(await _bd.Impresion.ImprimirCuentaAsync(pedido.Id, terminal.Id));
        var cuenta = LeerUnico("ticket");
        Assert.Contains("CUENTA", cuenta);
        Assert.Contains("No es comprobante de pago", cuenta);
        Assert.Contains("$50.00", cuenta);

        File.Delete(Directory.GetFiles(Path.Combine(_carpeta, "ticket"))[0]);
        var corte = await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null);
        Assert.True(await _bd.Impresion.ImprimirCorteAsync(corte, terminal.Id));
        var textoCorte = LeerUnico("ticket");
        Assert.Contains($"TURNO #{sesion.Id}", textoCorte);
        Assert.Contains("CUADRA", textoCorte);
        Assert.Contains("Firma cajero", textoCorte);
    }

    [Fact]
    public async Task CorteDelCajero_NoLlevaVentasNiEsperadoNiDiferencia()
    {
        var terminal = await TerminalConImpresorasDeArchivoAsync();
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);
        await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, new[] { new PagoCapturado(FormaPago.Tarjeta, 25, "1111", TipoTarjeta.Debito) }, cajero.Id);
        // Una entrada de $37: esperado $137, contado $100, faltante $37.
        await _bd.Caja.RegistrarMovimientoAsync(sesion.Id, TipoMovimientoCaja.Entrada, 37, "Cambio", cajero.Id);
        var completo = await _bd.Caja.CerrarSesionAsync(sesion.Id, new[] { new LineaArqueo(100, 1) }, cajero.Id, null, vouchers: 20);
        Assert.Equal(-37, completo.Diferencia);
        Assert.Equal(-5, completo.TarjetaDiferencia);

        var corte = completo.ParaCajero();
        Assert.Equal(0, corte.EfectivoEsperado);
        Assert.Null(corte.Diferencia);
        Assert.Equal(0, corte.TarjetaEsperado);
        Assert.Null(corte.TarjetaDiferencia);
        Assert.Empty(corte.VentasPorTipoTarjeta);
        Assert.Empty(corte.VentasPorFormaPago);
        Assert.Empty(corte.VentasPorCategoria);

        Assert.True(await _bd.Impresion.ImprimirCorteAsync(corte, terminal.Id));
        var texto = LeerUnico("ticket");
        Assert.Contains("Efectivo contado", texto);
        Assert.Contains("Suma de vouchers", texto);
        Assert.Contains("ARQUEO", texto);
        Assert.Contains("Firma cajero", texto);
        foreach (var oculto in new[] { "Esperado", "FALTANTE", "SOBRANTE", "CUADRA", "VENTAS", "137.00", "$25.00", "Débito" })
            Assert.DoesNotContain(oculto, texto, StringComparison.OrdinalIgnoreCase);

        // El administrador lo sigue viendo completo en el historial.
        Assert.Equal(-37, (await _bd.Caja.ObtenerReporteAsync(sesion.Id)).Diferencia);
    }
}
