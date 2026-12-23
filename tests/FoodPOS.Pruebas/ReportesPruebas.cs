using System.Diagnostics;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;

namespace FoodPOS.Pruebas;

[Collection(ColeccionBaseDatos.Nombre)]
public class ReportesPruebas
{
    private readonly BaseDatosPruebas _bd;
    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.Now);

    public ReportesPruebas(BaseDatosPruebas bd) => _bd = bd;

    private async Task<SesionCaja> AbrirCajaAsync()
    {
        var caja = await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        return await _bd.Caja.AbrirSesionAsync(caja.Id, 100, (await _bd.ObtenerCajeroCompartidoAsync()).Id);
    }

    [Fact]
    public async Task Tarjeta_SeGuardaCon3o4Digitos_YSeEncuentraDeLasDosFormas()
    {
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var caja = await _bd.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        var sesion = await _bd.Caja.AbrirSesionAsync(caja.Id, 0, cajero.Id);
        var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25
        async Task<int> CobrarAsync(string digitos, bool celular)
        {
            var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null), cajero.Id);
            await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);
            await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0,
                new[] { new PagoCapturado(FormaPago.Tarjeta, 25, digitos, TipoTarjeta.Credito, ConCelular: celular) }, cajero.Id);
            return pedido.Id;
        }
        var tres = await CobrarAsync("864", celular: false);
        var cuatro = await CobrarAsync("5864", celular: true);
        var otra = await CobrarAsync("9864", celular: false);

        async Task<List<int>> BuscarAsync(string texto) =>
            (await _bd.Reportes.BuscarTicketsAsync(Hoy, Hoy, referencia: texto)).Select(t => t.PedidoId).Order().ToList();
        Assert.Equal(new[] { tres, cuatro, otra }, await BuscarAsync("864"));
        Assert.Equal(new[] { tres, cuatro }, await BuscarAsync("5864")); // la de 3 podría ser esa; la 9864 no
        Assert.Empty(await BuscarAsync("64"));
        Assert.Contains(await _bd.Reportes.BuscarTicketsAsync(Hoy, Hoy, referencia: "5864"), t => t.FormaPago == "Crédito 5864 (celular)");
    }

    [Fact]
    public async Task Ventas_SumanLoCobradoDeHoy_PorFormaDePagoCategoriaYProducto()
    {
        var antes = await _bd.Reportes.ObtenerVentasAsync(Hoy, Hoy);
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var admin = await _bd.ObtenerAdminCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false); // $25

        // Pedido 1: 2 × $25 con $10 de descuento, en efectivo.
        var uno = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Ana"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(uno.Id, producto.Id, 2);
        await _bd.Pedidos.CobrarAsync(uno.Id, sesion.Id, 10, 0, new[] { new PagoCapturado(FormaPago.Efectivo, 100) }, cajero.Id);

        // Pedido 2: 1 × $25 + $5 de propina, con tarjeta.
        var dos = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Domicilio, null, "Beto", "3312345678", "Calle 5 #10"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(dos.Id, producto.Id, 1);
        await _bd.Pedidos.CobrarAsync(dos.Id, sesion.Id, 0, 5, new[] { new PagoCapturado(FormaPago.Tarjeta, 30, "1234", TipoTarjeta.Debito) }, cajero.Id);

        // Pedido 3: cancelado (no suma).
        var tres = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Caro"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(tres.Id, producto.Id, 4);
        await _bd.Pedidos.CancelarPedidoAsync(tres.Id, null, cajero.Id, null);

        var despues = await _bd.Reportes.ObtenerVentasAsync(Hoy, Hoy);

        Assert.Equal(40 + 30, despues.TotalVentas - antes.TotalVentas);
        Assert.Equal(2, despues.NumeroTickets - antes.NumeroTickets);
        Assert.Equal(10, despues.Descuentos - antes.Descuentos);
        Assert.Equal(5, despues.Propinas - antes.Propinas);
        Assert.Equal(1, despues.PedidosCancelados - antes.PedidosCancelados);

        decimal Pago(ReporteVentas r, FormaPago forma) => r.PorFormaPago.FirstOrDefault(v => v.FormaPago == forma)?.Monto ?? 0;
        Assert.Equal(40, Pago(despues, FormaPago.Efectivo) - Pago(antes, FormaPago.Efectivo));
        Assert.Equal(30, Pago(despues, FormaPago.Tarjeta) - Pago(antes, FormaPago.Tarjeta));

        // El producto es nuevo: aparece solo con lo de esta prueba (a precio de lista, antes de descuento).
        var vendido = Assert.Single(despues.Productos, p => p.Nombre == producto.Nombre);
        Assert.Equal(3, vendido.Cantidad);
        Assert.Equal(75, vendido.Importe);

        var dia = Assert.Single(despues.PorDia);
        Assert.Equal(Hoy, dia.Dia);
        Assert.Equal(despues.TotalVentas, dia.Total);
        Assert.Equal(despues.TotalVentas, despues.PorHora.Sum(h => h.Total));
        Assert.Equal(despues.TotalVentas, despues.PorTipo.Sum(t => t.Total));
    }

    [Fact]
    public async Task Ventas_DeOtrosDias_NoAparecen()
    {
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var sesion = await AbrirCajaAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Dani"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);
        await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, new[] { new PagoCapturado(FormaPago.Efectivo, 25) }, cajero.Id);

        var ayer = await _bd.Reportes.ObtenerVentasAsync(Hoy.AddDays(-3), Hoy.AddDays(-1));
        Assert.DoesNotContain(ayer.Productos, p => p.Nombre == producto.Nombre);
        Assert.Contains((await _bd.Reportes.ObtenerVentasAsync(Hoy, Hoy)).Productos, p => p.Nombre == producto.Nombre);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Reportes.ObtenerVentasAsync(Hoy, Hoy.AddDays(-1)));
    }

    [Fact]
    public async Task Ticket_SeBuscaPorFolio_YSeReimprimeMarcado()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "foodpos_pruebas_reimpresion", Guid.NewGuid().ToString("N"));
        try
        {
            var terminal = await new ServicioTerminales(_bd.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("PC"));
            await _bd.Configuracion.GuardarImpresionAsync(terminal.Id,
                new ConfiguracionImpresion { Ticket = new DestinoImpresora(TipoImpresora.Archivo, carpeta) }, null);
            var cajero = await _bd.ObtenerCajeroCompartidoAsync();
            var sesion = await AbrirCajaAsync();
            var producto = await _bd.CrearProductoAsync(controlarInventario: false);
            var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Eva"), cajero.Id);
            await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 2);
            await _bd.Pedidos.CobrarAsync(pedido.Id, sesion.Id, 0, 0, new[] { new PagoCapturado(FormaPago.Efectivo, 100) }, cajero.Id);

            var encontrado = Assert.Single(await _bd.Reportes.BuscarTicketsAsync(Hoy, Hoy, pedido.Folio), t => t.PedidoId == pedido.Id);
            Assert.Equal(50, encontrado.Total);
            Assert.Equal(EstadoPedido.Pagado, encontrado.Estado);

            var (documento, impreso) = await _bd.Impresion.ReimprimirTicketAsync(pedido.Id, terminal.Id, cajero.Nombre, cajero.Id);
            Assert.True(impreso);
            var texto = File.ReadAllText(Assert.Single(Directory.GetFiles(carpeta)));
            Assert.Contains("REIMPRESIÓN", texto);
            Assert.Contains("$50.00", texto); // efectivo aplicado al total
            Assert.DoesNotContain("Cambio", texto); // el cambio que se dio no se guarda
            Assert.DoesNotContain("[se abre el cajón]", documento.VistaPrevia);
        }
        finally
        {
            if (Directory.Exists(carpeta)) Directory.Delete(carpeta, recursive: true);
        }
    }

    [Fact]
    public async Task Reimprimir_UnPedidoAbierto_NoSePermite()
    {
        var cajero = await _bd.ObtenerCajeroCompartidoAsync();
        var producto = await _bd.CrearProductoAsync(controlarInventario: false);
        var pedido = await _bd.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.ParaLlevar, null, "Fer"), cajero.Id);
        await _bd.Pedidos.AgregarProductoAsync(pedido.Id, producto.Id, 1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _bd.Impresion.ReimprimirTicketAsync(pedido.Id, 1, "x", cajero.Id));
    }
}

[Collection(ColeccionBaseDatos.Nombre)]
public class RespaldosPruebas : IDisposable
{
    private readonly BaseDatosPruebas _bd;
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "foodpos_pruebas_respaldos", Guid.NewGuid().ToString("N"));

    public RespaldosPruebas(BaseDatosPruebas bd) => _bd = bd;

    public void Dispose()
    {
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, recursive: true);
    }

    /// <summary>
    /// Usa el pg_dump instalado; si no hay (como en la laptop de desarrollo), el del contenedor de Docker.
    /// </summary>
    private ServicioRespaldos Crear(int conservar = 30, string carpetaCopia = "")
    {
        var opciones = new OpcionesRespaldo { Carpeta = _carpeta, CarpetaCopia = carpetaCopia, Conservar = conservar, Automatico = true };
        if (new ServicioRespaldos(_bd.Fabrica, _bd.CadenaConexion, opciones).UbicarPgDump() is null)
        {
            opciones.PgDump = "docker";
            opciones.PgDumpArgumentos = "exec -i -e PGPASSWORD postgres-db pg_dump";
        }
        return new ServicioRespaldos(_bd.Fabrica, _bd.CadenaConexion, opciones);
    }

    [Fact]
    public async Task Respaldo_CreaArchivoValido_YSeQuedaSoloConLosUltimos()
    {
        var copia = Path.Combine(_carpeta, "usb");
        var respaldos = Crear(conservar: 2, carpetaCopia: copia);
        Assert.True(respaldos.TocaRespaldoAutomatico()); // todavía no hay ninguno

        var primero = await respaldos.RespaldarAsync(null, null);
        Assert.True(ServicioRespaldos.EsRespaldoValido(primero.Ruta));
        Assert.True(primero.Bytes > 1000);
        Assert.True(File.Exists(Path.Combine(copia, primero.Nombre)));
        Assert.False(respaldos.TocaRespaldoAutomatico()); // recién hecho
        Assert.Null(respaldos.UltimoError);

        // Dos más (el nombre lleva segundos): solo se conservan los 2 más nuevos.
        await Task.Delay(1100);
        await respaldos.RespaldarAsync(null, null);
        await Task.Delay(1100);
        var tercero = await respaldos.RespaldarAsync(null, null);

        var lista = respaldos.ListarRespaldos();
        Assert.Equal(2, lista.Count);
        Assert.Equal(tercero.Nombre, lista[0].Nombre);
        Assert.DoesNotContain(lista, r => r.Nombre == primero.Nombre);
        Assert.Equal(2, Directory.GetFiles(copia).Length);
        Assert.Empty(Directory.GetFiles(_carpeta, "*.parcial"));
    }

    [Fact]
    public async Task Respaldo_SinPgDump_DaUnMensajeClaro()
    {
        var respaldos = new ServicioRespaldos(_bd.Fabrica, _bd.CadenaConexion,
            new OpcionesRespaldo { Carpeta = _carpeta, PgDump = @"C:\no\existe\pg_dump.exe" });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => respaldos.RespaldarAsync(null, null));
        Assert.Contains("pg_dump", error.Message);
        Assert.Equal(error.Message, respaldos.UltimoError);
        Assert.Empty(respaldos.ListarRespaldos());
    }

    [Fact]
    public void ArchivoQueNoEsRespaldo_NoSeAceptaComoValido()
    {
        Directory.CreateDirectory(_carpeta);
        var falso = Path.Combine(_carpeta, "falso.backup");
        File.WriteAllText(falso, new string('x', 500));
        Assert.False(ServicioRespaldos.EsRespaldoValido(falso));
    }
}
