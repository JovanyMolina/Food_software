using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using FoodPOS.Movil;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Pruebas;

/// <summary>Prueba el servidor de celulares de verdad, por HTTP, solo dentro de esta PC.</summary>
[Collection(ColeccionBaseDatos.Nombre)]
public class PruebasCelulares : IAsyncLifetime
{
    private readonly BaseDatosPruebas _base;
    private readonly ServicioDispositivos _dispositivos;
    private readonly ServidorMovil _servidor;

    public PruebasCelulares(BaseDatosPruebas baseDatos)
    {
        _base = baseDatos;
        _dispositivos = new ServicioDispositivos(_base.Fabrica, _base.Autenticacion);
        _servidor = NuevoServidor();
    }

    private ServidorMovil NuevoServidor() => new(_dispositivos, _base.Configuracion, new SesionesMoviles(_base.Fabrica),
        _base.Mesas, _base.Pedidos, _base.Catalogo, _base.Impresion);

    public Task InitializeAsync() => _servidor.EncenderAsync(0, null, soloEstaPc: true); // 0 = cualquier puerto libre
    public Task DisposeAsync() => _servidor.ApagarAsync();

    /// <summary>Cada cliente es un celular distinto: tiene sus propias cookies.</summary>
    private HttpClient NuevoCelular()
    {
        var cliente = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{_servidor.Puerto}"),
        };
        cliente.DefaultRequestHeaders.Add("X-FoodPOS", "1");
        return cliente;
    }

    private static Task<JsonElement> EstadoAsync(HttpClient celular) => celular.GetFromJsonAsync<JsonElement>("/api/estado");

    private async Task<(HttpClient Celular, DispositivoMovil Equipo)> PedirPermisoAsync()
    {
        var celular = NuevoCelular();
        var nombre = BaseDatosPruebas.Unico("Celular");
        (await celular.PostAsJsonAsync("/api/equipo", new { nombre })).EnsureSuccessStatusCode();
        return (celular, (await _dispositivos.ObtenerTodosAsync()).Single(d => d.Nombre == nombre));
    }

    private async Task<(HttpClient Celular, DispositivoMovil Equipo)> AutorizadoAsync()
    {
        var resultado = await PedirPermisoAsync();
        await _dispositivos.AutorizarAsync(resultado.Equipo.Id, (await _base.ObtenerAdminCompartidoAsync()).Id);
        return resultado;
    }

    private async Task<(Usuario Usuario, string Pin)> CrearMeseroAsync()
    {
        var pin = BaseDatosPruebas.PinUnico();
        return (await _base.Usuarios.CrearUsuarioAsync(BaseDatosPruebas.Unico("Mesero"), pin, RolUsuario.Mesero, null), pin);
    }

    [Fact]
    public async Task Un_equipo_sin_autorizar_no_entra_ni_con_el_pin_correcto()
    {
        var (_, pin) = await CrearMeseroAsync();
        using var desconocido = NuevoCelular();
        Assert.Equal(HttpStatusCode.Unauthorized, (await desconocido.PostAsJsonAsync("/api/entrar", new { pin })).StatusCode);

        var (celular, equipo) = await PedirPermisoAsync();
        using (celular)
        {
            var estado = await EstadoAsync(celular);
            Assert.Equal("Pendiente", estado.GetProperty("equipo").GetProperty("estado").GetString());
            Assert.Equal(equipo.Codigo, estado.GetProperty("equipo").GetProperty("codigo").GetString());
            Assert.Equal(HttpStatusCode.Unauthorized, (await celular.PostAsJsonAsync("/api/entrar", new { pin })).StatusCode);
        }
    }

    [Fact]
    public async Task Autorizado_entra_con_su_pin_y_al_bloquearlo_se_cierra_de_inmediato()
    {
        var (mesero, pin) = await CrearMeseroAsync();
        var (celular, equipo) = await AutorizadoAsync();
        using (celular)
        {
            (await celular.PostAsJsonAsync("/api/entrar", new { pin })).EnsureSuccessStatusCode();
            Assert.Equal(mesero.Nombre, (await EstadoAsync(celular)).GetProperty("usuario").GetProperty("nombre").GetString());

            await _dispositivos.BloquearAsync(equipo.Id, (await _base.ObtenerAdminCompartidoAsync()).Id);
            var estado = await EstadoAsync(celular);
            Assert.Equal("Bloqueado", estado.GetProperty("equipo").GetProperty("estado").GetString());
            Assert.Equal(JsonValueKind.Null, estado.GetProperty("usuario").ValueKind);
        }
    }

    [Fact]
    public async Task Desactivar_al_usuario_o_cerrar_sesion_termina_la_sesion_del_celular()
    {
        var (mesero, pin) = await CrearMeseroAsync();
        var (celular, _) = await AutorizadoAsync();
        using (celular)
        {
            (await celular.PostAsJsonAsync("/api/entrar", new { pin })).EnsureSuccessStatusCode();
            (await celular.PostAsJsonAsync("/api/salir", new { })).EnsureSuccessStatusCode();
            Assert.Equal(JsonValueKind.Null, (await EstadoAsync(celular)).GetProperty("usuario").ValueKind);

            (await celular.PostAsJsonAsync("/api/entrar", new { pin })).EnsureSuccessStatusCode();
            await using (var bd = await _base.Fabrica.CreateDbContextAsync())
                await bd.Usuarios.Where(u => u.Id == mesero.Id).ExecuteUpdateAsync(c => c.SetProperty(u => u.Activo, false));
            Assert.Equal(JsonValueKind.Null, (await EstadoAsync(celular)).GetProperty("usuario").ValueKind);
        }
    }

    [Fact]
    public async Task Cinco_pines_equivocados_a_la_vez_ponen_el_equipo_en_espera()
    {
        var (_, pin) = await CrearMeseroAsync();
        var (celular, equipo) = await AutorizadoAsync();
        using (celular)
        {
            await Task.WhenAll(Enumerable.Range(0, ServicioDispositivos.MaximoIntentos)
                .Select(_ => _dispositivos.EntrarAsync(equipo.Id, "0000", null, null)));

            var respuesta = await celular.PostAsJsonAsync("/api/entrar", new { pin }); // el correcto tampoco pasa
            Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
            Assert.Contains("Espera", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("mensaje").GetString());
        }
    }

    [Fact]
    public async Task La_clave_del_celular_no_se_guarda_en_texto_y_solo_un_administrador_autoriza()
    {
        var (equipo, clave) = await _dispositivos.SolicitarAsync(BaseDatosPruebas.Unico("Celular"), "iPhone", null);
        Assert.NotEqual(clave, equipo.ClaveHuella);
        Assert.Equal(equipo.Id, (await _dispositivos.BuscarAsync(clave))!.Id);
        Assert.Null(await _dispositivos.BuscarAsync(equipo.ClaveHuella)); // la huella robada no sirve para entrar

        var mesero = await _base.ObtenerMeseroCompartidoAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _dispositivos.AutorizarAsync(equipo.Id, mesero.Id));
    }

    [Fact]
    public async Task Las_acciones_solo_se_aceptan_desde_la_pagina_de_FoodPOS()
    {
        using var otroSitio = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_servidor.Puerto}") };
        Assert.Equal(HttpStatusCode.BadRequest, (await otroSitio.PostAsJsonAsync("/api/equipo", new { nombre = "X" })).StatusCode);

        foreach (var ruta in new[] { "/", "/app.css", "/app.js", "/logo.svg", "/icono.svg", "/icono.png", "/app.webmanifest" })
            Assert.Equal(HttpStatusCode.OK, (await otroSitio.GetAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task Avisa_si_el_puerto_ya_esta_ocupado()
    {
        var otro = NuevoServidor();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => otro.EncenderAsync(_servidor.Puerto, null, soloEstaPc: true));
        Assert.Contains("ya lo usa otro programa", error.Message);
        Assert.False(otro.Encendido);
    }

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.4.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    public void Solo_atiende_direcciones_de_la_red_local(string ip, bool esperado) =>
        Assert.Equal(esperado, RedLocal.EsLocal(IPAddress.Parse(ip)));
}
