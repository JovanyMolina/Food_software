using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using FoodPOS.Movil;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Pruebas;

/// <summary>El mesero toma el pedido en el celular y se manda a cocina con su comanda impresa.</summary>
[Collection(ColeccionBaseDatos.Nombre)]
public class PruebasPedidosCelular : IAsyncLifetime
{
    private readonly BaseDatosPruebas _base;
    private readonly ServicioDispositivos _dispositivos;
    private readonly string _carpetaCocina = Path.Combine(Path.GetTempPath(), "foodpos_cocina_" + Guid.NewGuid().ToString("N")[..8]);
    private ServidorMovil _servidor = null!;
    private HttpClient _celular = null!;

    public PruebasPedidosCelular(BaseDatosPruebas baseDatos)
    {
        _base = baseDatos;
        _dispositivos = new ServicioDispositivos(_base.Fabrica, _base.Autenticacion);
    }

    /// <summary>Servidor con impresora de cocina "de archivo" y un celular ya autorizado y con sesión.</summary>
    public async Task InitializeAsync()
    {
        var terminal = await new ServicioTerminales(_base.Fabrica).RegistrarAsync(BaseDatosPruebas.Unico("Servidor"));
        await _base.Configuracion.GuardarImpresionAsync(terminal.Id,
            new ConfiguracionImpresion
            {
                Cocina = new DestinoImpresora(TipoImpresora.Archivo, _carpetaCocina),
                Ticket = new DestinoImpresora(TipoImpresora.Archivo, Path.Combine(_carpetaCocina, "tickets")),
            }, null);
        _servidor = await EncenderAsync(terminal.Id);
        _celular = await CelularConSesionAsync(_servidor);
    }

    public async Task DisposeAsync()
    {
        _celular.Dispose();
        await _servidor.ApagarAsync();
        if (Directory.Exists(_carpetaCocina)) Directory.Delete(_carpetaCocina, true);
    }

    private async Task<ServidorMovil> EncenderAsync(int? terminalId)
    {
        var servidor = new ServidorMovil(_dispositivos, _base.Configuracion, new SesionesMoviles(_base.Fabrica),
            _base.Mesas, _base.Pedidos, _base.Catalogo, _base.Impresion);
        await servidor.EncenderAsync(0, terminalId, soloEstaPc: true);
        return servidor;
    }

    private static HttpClient NuevoCelular(ServidorMovil servidor)
    {
        var cliente = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{servidor.Puerto}"),
        };
        cliente.DefaultRequestHeaders.Add("X-FoodPOS", "1");
        return cliente;
    }

    private async Task<HttpClient> CelularConSesionAsync(ServidorMovil servidor)
    {
        var celular = NuevoCelular(servidor);
        var nombre = BaseDatosPruebas.Unico("Celular");
        (await celular.PostAsJsonAsync("/api/equipo", new { nombre })).EnsureSuccessStatusCode();
        var equipo = (await _dispositivos.ObtenerTodosAsync()).Single(d => d.Nombre == nombre);
        await _dispositivos.AutorizarAsync(equipo.Id, (await _base.ObtenerAdminCompartidoAsync()).Id);
        var mesero = await _base.ObtenerMeseroCompartidoAsync();
        (await celular.PostAsJsonAsync("/api/entrar", new { pin = await PinDeAsync(mesero) })).EnsureSuccessStatusCode();
        return celular;
    }

    // El mesero compartido se crea con un PIN que no se guarda en texto: se le asigna uno conocido para la prueba.
    private string? _pinMesero;
    private async Task<string> PinDeAsync(Usuario mesero)
    {
        if (_pinMesero is not null) return _pinMesero;
        _pinMesero = BaseDatosPruebas.PinUnico();
        await using var bd = await _base.Fabrica.CreateDbContextAsync();
        await bd.Usuarios.Where(u => u.Id == mesero.Id)
            .ExecuteUpdateAsync(c => c.SetProperty(u => u.PinCifrado, BCrypt.Net.BCrypt.HashPassword(_pinMesero)));
        return _pinMesero;
    }

    private async Task<Mesa> CrearMesaAsync() => await _base.Mesas.GuardarMesaAsync(0, BaseDatosPruebas.Unico("M"), null, true, null);

    private static string Clave() => Guid.NewGuid().ToString("N");

    private static Task<HttpResponseMessage> EnviarAsync(HttpClient celular, int mesaId, string clave, params object[] renglones) =>
        celular.PostAsJsonAsync($"/api/mesas/{mesaId}/enviar", new { clave, renglones });

    private async Task<Pedido?> PedidoDeMesaAsync(int mesaId)
    {
        var id = await _base.Pedidos.ObtenerPedidoAbiertoDeMesaAsync(mesaId);
        return id is null ? null : await _base.Pedidos.ObtenerPedidoAsync(id.Value);
    }

    [Fact]
    public async Task Enviar_abre_la_mesa_guarda_todo_como_enviado_e_imprime_la_comanda()
    {
        var mesa = await CrearMesaAsync();
        var taco = await _base.CrearProductoAsync(false);
        var refresco = await _base.CrearProductoAsync(true, existencia: 10);

        var respuesta = await EnviarAsync(_celular, mesa.Id, Clave(),
            new { productoId = taco.Id, cantidad = 3, notas = "sin cebolla" },
            new { productoId = refresco.Id, cantidad = 2 });
        respuesta.EnsureSuccessStatusCode();
        var resultado = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, resultado.GetProperty("enviados").GetInt32());
        Assert.Equal(JsonValueKind.Null, resultado.GetProperty("aviso").ValueKind);

        var pedido = (await PedidoDeMesaAsync(mesa.Id))!;
        Assert.Equal(resultado.GetProperty("folio").GetInt32(), pedido.Folio);
        Assert.All(pedido.Detalles, d => Assert.Equal(EstadoDetalle.Enviado, d.Estado));
        Assert.Equal("sin cebolla", pedido.Detalles.Single(d => d.ProductoId == taco.Id).Notas);
        Assert.Equal(EstadoMesa.Ocupada, (await _base.Mesas.ObtenerMesasAsync()).Single(m => m.Id == mesa.Id).Estado);
        Assert.Equal(8, (await _base.LeerProductoAsync(refresco.Id)).Existencia); // se descontó al mandar a cocina

        var comanda = Assert.Single(Directory.GetFiles(_carpetaCocina, $"*Comanda {pedido.Folio}*"));
        Assert.Contains("sin cebolla", await File.ReadAllTextAsync(comanda));

        // El celular ve lo que ya está en cocina.
        var visto = await _celular.GetFromJsonAsync<JsonElement>($"/api/mesas/{mesa.Id}/pedido");
        Assert.Equal(2, visto.GetProperty("pedido").GetProperty("renglones").GetArrayLength());
    }

    [Fact]
    public async Task El_mismo_envio_repetido_no_duplica_la_comanda_ni_los_productos()
    {
        var mesa = await CrearMesaAsync();
        var taco = await _base.CrearProductoAsync(false);
        var clave = Clave();

        // Doble toque (a la vez) y luego un reintento porque "no llegó" la respuesta.
        var respuestas = await Task.WhenAll(
            EnviarAsync(_celular, mesa.Id, clave, new { productoId = taco.Id, cantidad = 1 }),
            EnviarAsync(_celular, mesa.Id, clave, new { productoId = taco.Id, cantidad = 1 }));
        var reintento = await EnviarAsync(_celular, mesa.Id, clave, new { productoId = taco.Id, cantidad = 1 });
        Assert.All(respuestas.Append(reintento), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        var pedido = (await PedidoDeMesaAsync(mesa.Id))!;
        Assert.Equal(1, Assert.Single(pedido.Detalles).Cantidad);
        Assert.Contains(Directory.GetFiles(_carpetaCocina), f => f.Contains($"Comanda {pedido.Folio}"));
        Assert.Single(Directory.GetFiles(_carpetaCocina), f => f.Contains($"Comanda {pedido.Folio}"));
    }

    [Fact]
    public async Task Un_segundo_envio_se_suma_al_pedido_abierto_de_la_mesa()
    {
        var mesa = await CrearMesaAsync();
        var taco = await _base.CrearProductoAsync(false);
        (await EnviarAsync(_celular, mesa.Id, Clave(), new { productoId = taco.Id, cantidad = 1 })).EnsureSuccessStatusCode();
        (await EnviarAsync(_celular, mesa.Id, Clave(), new { productoId = taco.Id, cantidad = 2 })).EnsureSuccessStatusCode();

        var pedido = (await PedidoDeMesaAsync(mesa.Id))!;
        Assert.Equal(new[] { 1m, 2m }, pedido.Detalles.Select(d => d.Cantidad).ToArray());
        await using var bd = await _base.Fabrica.CreateDbContextAsync();
        Assert.Equal(1, await bd.Pedidos.CountAsync(p => p.MesaId == mesa.Id));
    }

    [Fact]
    public async Task Si_un_producto_ya_no_se_vende_no_se_guarda_nada_y_la_mesa_sigue_libre()
    {
        var mesa = await CrearMesaAsync();
        var taco = await _base.CrearProductoAsync(false);
        var retirado = await _base.CrearProductoAsync(false);
        await using (var bd = await _base.Fabrica.CreateDbContextAsync())
            await bd.Productos.Where(p => p.Id == retirado.Id).ExecuteUpdateAsync(c => c.SetProperty(p => p.Activo, false));

        var respuesta = await EnviarAsync(_celular, mesa.Id, Clave(),
            new { productoId = taco.Id, cantidad = 1 }, new { productoId = retirado.Id, cantidad = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Contains("ya no está a la venta", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mensaje").GetString());

        Assert.Null(await PedidoDeMesaAsync(mesa.Id));
        Assert.Equal(EstadoMesa.Libre, (await _base.Mesas.ObtenerMesasAsync()).Single(m => m.Id == mesa.Id).Estado);
    }

    [Fact]
    public async Task Sin_impresora_de_cocina_se_guarda_y_avisa_al_mesero()
    {
        var sinImpresora = await EncenderAsync(terminalId: null);
        using var celular = await CelularConSesionAsync(sinImpresora);
        try
        {
            var mesa = await CrearMesaAsync();
            var taco = await _base.CrearProductoAsync(false);
            var respuesta = await EnviarAsync(celular, mesa.Id, Clave(), new { productoId = taco.Id, cantidad = 1 });
            respuesta.EnsureSuccessStatusCode();
            Assert.Contains("avisa a cocina", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("aviso").GetString());
            Assert.NotNull(await PedidoDeMesaAsync(mesa.Id));
        }
        finally
        {
            await sinImpresora.ApagarAsync();
        }
    }

    [Fact]
    public async Task Sin_sesion_no_se_ven_mesas_ni_se_puede_enviar()
    {
        using var desconocido = NuevoCelular(_servidor);
        var mesa = await CrearMesaAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await desconocido.GetAsync("/api/mesas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await desconocido.GetAsync("/api/menu")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await EnviarAsync(desconocido, mesa.Id, Clave(), new { productoId = 1, cantidad = 1 })).StatusCode);
        Assert.Null(await PedidoDeMesaAsync(mesa.Id));
    }

    [Fact]
    public async Task Las_mesas_y_el_menu_llegan_al_celular()
    {
        var mesa = await CrearMesaAsync();
        var producto = await _base.CrearProductoAsync(false);
        var mesas = await _celular.GetFromJsonAsync<JsonElement>("/api/mesas");
        Assert.Contains(mesas.EnumerateArray(), m => m.GetProperty("id").GetInt32() == mesa.Id && m.GetProperty("estado").GetString() == "Libre");
        var menu = await _celular.GetFromJsonAsync<JsonElement>("/api/menu");
        Assert.Contains(menu.EnumerateArray().SelectMany(c => c.GetProperty("productos").EnumerateArray()),
            p => p.GetProperty("id").GetInt32() == producto.Id && p.GetProperty("precio").GetDecimal() == 25);
    }

    // ===================== Etapa 3: cuenta y reimpresión =====================

    private async Task<Mesa> MesaConPedidoAsync()
    {
        var mesa = await CrearMesaAsync();
        var taco = await _base.CrearProductoAsync(false);
        (await EnviarAsync(_celular, mesa.Id, Clave(), new { productoId = taco.Id, cantidad = 2, notas = "bien dorado" })).EnsureSuccessStatusCode();
        return mesa;
    }

    private async Task<EstadoMesa> EstadoDeAsync(int mesaId) =>
        (await _base.Mesas.ObtenerMesasAsync()).Single(m => m.Id == mesaId).Estado;

    [Fact]
    public async Task Pedir_la_cuenta_imprime_la_cuenta_y_avisa_a_la_caja()
    {
        var mesa = await MesaConPedidoAsync();
        var respuesta = await _celular.PostAsJsonAsync($"/api/mesas/{mesa.Id}/cuenta", new { });
        respuesta.EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("aviso").ValueKind);

        Assert.Equal(EstadoMesa.PorCobrar, await EstadoDeAsync(mesa.Id));
        Assert.Contains(mesa.Nombre, await _base.Pedidos.ObtenerMesasPorCobrarAsync());
        var folio = (await PedidoDeMesaAsync(mesa.Id))!.Folio;
        Assert.Single(Directory.GetFiles(Path.Combine(_carpetaCocina, "tickets"), $"*Cuenta {folio}*"));
        var visto = await _celular.GetFromJsonAsync<JsonElement>($"/api/mesas/{mesa.Id}/pedido");
        Assert.True(visto.GetProperty("pedido").GetProperty("cuentaPedida").GetBoolean());
    }

    [Fact]
    public async Task Si_piden_algo_mas_despues_de_la_cuenta_la_mesa_vuelve_a_ocupada()
    {
        var mesa = await MesaConPedidoAsync();
        (await _celular.PostAsJsonAsync($"/api/mesas/{mesa.Id}/cuenta", new { })).EnsureSuccessStatusCode();
        var postre = await _base.CrearProductoAsync(false);
        (await EnviarAsync(_celular, mesa.Id, Clave(), new { productoId = postre.Id, cantidad = 1 })).EnsureSuccessStatusCode();
        Assert.Equal(EstadoMesa.Ocupada, await EstadoDeAsync(mesa.Id));

        // Igual desde la PC.
        var pedidoId = (await PedidoDeMesaAsync(mesa.Id))!.Id;
        var mesero = await _base.ObtenerMeseroCompartidoAsync();
        await _base.Pedidos.PedirCuentaAsync(pedidoId, mesero.Id);
        await _base.Pedidos.AgregarProductoAsync(pedidoId, postre.Id, 1);
        Assert.Equal(EstadoMesa.Ocupada, await EstadoDeAsync(mesa.Id));
    }

    [Fact]
    public async Task Al_cambiar_de_mesa_se_conserva_que_pidieron_la_cuenta()
    {
        var mesa = await MesaConPedidoAsync();
        var otra = await CrearMesaAsync();
        var pedidoId = (await PedidoDeMesaAsync(mesa.Id))!.Id;
        await _base.Pedidos.PedirCuentaAsync(pedidoId, (await _base.ObtenerMeseroCompartidoAsync()).Id);
        await _base.Pedidos.CambiarMesaAsync(pedidoId, otra.Id);
        Assert.Equal(EstadoMesa.Libre, await EstadoDeAsync(mesa.Id));
        Assert.Equal(EstadoMesa.PorCobrar, await EstadoDeAsync(otra.Id));
    }

    [Fact]
    public async Task Reimprimir_la_comanda_sale_marcada_y_queda_en_la_bitacora()
    {
        var mesa = await MesaConPedidoAsync();
        var folio = (await PedidoDeMesaAsync(mesa.Id))!.Folio;
        var respuesta = await _celular.PostAsJsonAsync($"/api/mesas/{mesa.Id}/reimprimir", new { });
        respuesta.EnsureSuccessStatusCode();

        var comandas = Directory.GetFiles(_carpetaCocina, $"*Comanda {folio}*");
        Assert.Equal(2, comandas.Length);
        var textos = await Task.WhenAll(comandas.Select(c => File.ReadAllTextAsync(c)));
        var reimpresa = Assert.Single(textos, x => x.Contains("REIMPRESIÓN"));
        Assert.Contains("bien dorado", reimpresa);

        await using var bd = await _base.Fabrica.CreateDbContextAsync();
        Assert.True(await bd.Bitacoras.AnyAsync(b => b.Accion == "ReimprimirComanda" && b.Detalle == $"Pedido {folio}"));
    }

    [Fact]
    public async Task No_se_reimprime_ni_se_pide_cuenta_de_una_mesa_sin_pedido()
    {
        var mesa = await CrearMesaAsync();
        foreach (var accion in new[] { "cuenta", "reimprimir" })
        {
            var respuesta = await _celular.PostAsJsonAsync($"/api/mesas/{mesa.Id}/{accion}", new { });
            Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
            Assert.Contains("no tiene pedido abierto", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mensaje").GetString());
        }
        Assert.Equal(EstadoMesa.Libre, await EstadoDeAsync(mesa.Id));
    }

    [Fact]
    public async Task No_hay_comanda_que_reimprimir_si_nada_se_ha_enviado()
    {
        var mesa = await CrearMesaAsync();
        var mesero = await _base.ObtenerMeseroCompartidoAsync();
        var pedido = await _base.Pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), mesero.Id);
        await _base.Pedidos.AgregarProductoAsync(pedido.Id, (await _base.CrearProductoAsync(false)).Id, 1);
        var respuesta = await _celular.PostAsJsonAsync($"/api/mesas/{mesa.Id}/reimprimir", new { });
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Fact]
    public async Task Enviar_desde_el_celular_y_cobrar_en_la_PC_a_la_vez_no_se_traban()
    {
        var cajero = await _base.ObtenerCajeroCompartidoAsync();
        var cajaNueva = await _base.Caja.GuardarCajaAsync(0, BaseDatosPruebas.Unico("Caja"), null, true, null);
        var caja = (await _base.Caja.AbrirSesionAsync(cajaNueva.Id, 0, cajero.Id)).Id;
        var taco = await _base.CrearProductoAsync(false);

        for (var i = 0; i < 5; i++)
        {
            // Cada vuelta: una mesa con pedido, y a la vez el cobro en la PC y otro envío del celular.
            var otraMesa = await MesaConPedidoAsync();
            var otro = (await PedidoDeMesaAsync(otraMesa.Id))!;
            var cobro = _base.Pedidos.CobrarAsync(otro.Id, caja, 0, 0, new[] { new PagoCapturado(FormaPago.Efectivo, 1000) }, cajero.Id);
            var envio = EnviarAsync(_celular, otraMesa.Id, Clave(), new { productoId = taco.Id, cantidad = 1 });
            var resultados = await Task.WhenAll(Capturar(cobro), Capturar(envio));
            Assert.DoesNotContain(resultados, r => r is not null && r.Contains("deadlock", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static async Task<string?> Capturar(Task tarea)
    {
        try
        {
            await tarea;
            return tarea is Task<HttpResponseMessage> http ? await (await http).Content.ReadAsStringAsync() : null;
        }
        catch (Exception error)
        {
            return error.GetBaseException().Message;
        }
    }
}
