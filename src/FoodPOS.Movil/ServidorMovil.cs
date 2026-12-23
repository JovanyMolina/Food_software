using System.Net;
using System.Reflection;
using System.Text.Json;
using FoodPOS.Data;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FoodPOS.Movil;

/// <summary>
/// Servidor web para los celulares y tabletas del personal. Corre dentro de FoodPOS en la PC servidor
/// y solo atiende a equipos de la red local.
/// </summary>
public partial class ServidorMovil
{
    private const string CookieEquipo = "foodpos_equipo";
    private const string CookieSesion = "foodpos_sesion";

    private readonly ServicioDispositivos _dispositivos;
    private readonly ServicioConfiguracion _configuracion;
    private readonly SesionesMoviles _sesiones;
    private readonly ServicioMesas _mesas;
    private readonly ServicioPedidos _pedidos;
    private readonly ServicioCatalogo _catalogo;
    private readonly ServicioImpresion _impresion;
    private readonly EnviosRecientes _envios = new();
    private readonly SemaphoreSlim _turno = new(1, 1);
    private WebApplication? _web;
    private int? _terminalId;

    public ServidorMovil(ServicioDispositivos dispositivos, ServicioConfiguracion configuracion, SesionesMoviles sesiones,
        ServicioMesas mesas, ServicioPedidos pedidos, ServicioCatalogo catalogo, ServicioImpresion impresion)
    {
        _dispositivos = dispositivos;
        _configuracion = configuracion;
        _sesiones = sesiones;
        _mesas = mesas;
        _pedidos = pedidos;
        _catalogo = catalogo;
        _impresion = impresion;
    }

    public bool Encendido => _web is not null;
    public int Puerto { get; private set; }

    /// <param name="soloEstaPc">true = nadie más de la red puede entrar (para desarrollo y pruebas).</param>
    public async Task EncenderAsync(int puerto, int? terminalId, bool soloEstaPc = false)
    {
        await _turno.WaitAsync();
        try
        {
            if (_web is not null) return;
            _terminalId = terminalId;

            var constructor = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
            constructor.Logging.ClearProviders();
            constructor.WebHost.ConfigureKestrel(opciones =>
            {
                opciones.AddServerHeader = false;
                opciones.Limits.MaxRequestBodySize = 64 * 1024;
                opciones.Listen(soloEstaPc ? IPAddress.Loopback : IPAddress.Any, puerto);
            });

            var web = constructor.Build();
            web.Use(ProtegerAsync);
            RegistrarPaginas(web);
            RegistrarAcciones(web);
            try
            {
                await web.StartAsync();
            }
            catch (IOException)
            {
                await web.DisposeAsync();
                throw new InvalidOperationException($"El puerto {puerto} ya lo usa otro programa. Elige otro, por ejemplo {puerto + 1}.");
            }
            var direccion = web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            Puerto = int.Parse(direccion[(direccion.LastIndexOf(':') + 1)..]);
            _web = web;
        }
        finally
        {
            _turno.Release();
        }
    }

    public async Task ApagarAsync()
    {
        await _turno.WaitAsync();
        try
        {
            if (_web is null) return;
            var web = _web;
            _web = null;
            using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await web.StopAsync(limite.Token);
            await web.DisposeAsync();
        }
        finally
        {
            _turno.Release();
        }
    }

    // ===================== Seguridad de cada petición =====================

    private static async Task ProtegerAsync(HttpContext contexto, RequestDelegate siguiente)
    {
        var respuesta = contexto.Response;
        if (!RedLocal.EsLocal(contexto.Connection.RemoteIpAddress))
        {
            respuesta.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        // Las acciones solo se aceptan desde nuestra propia página: otro sitio no puede mandar este encabezado.
        if (HttpMethods.IsPost(contexto.Request.Method) && contexto.Request.Headers["X-FoodPOS"] != "1")
        {
            respuesta.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        respuesta.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        respuesta.Headers["X-Content-Type-Options"] = "nosniff";
        respuesta.Headers["Referrer-Policy"] = "no-referrer";
        respuesta.Headers["Cache-Control"] = "no-store";
        try
        {
            await siguiente(contexto);
        }
        catch (Exception error) when (!respuesta.HasStarted && error is not BadHttpRequestException)
        {
            var esValidacion = error is InvalidOperationException && error.InnerException is null;
            respuesta.StatusCode = esValidacion ? StatusCodes.Status400BadRequest : StatusCodes.Status503ServiceUnavailable;
            await respuesta.WriteAsJsonAsync(new { mensaje = ErroresBaseDatos.MensajeAmigable(error) });
        }
    }

    // ===================== Páginas =====================

    private static void RegistrarPaginas(IEndpointRouteBuilder web)
    {
        foreach (var (ruta, archivo, tipo) in new[]
                 {
                     ("/", "index.html", "text/html; charset=utf-8"),
                     ("/app.css", "app.css", "text/css; charset=utf-8"),
                     ("/app.js", "app.js", "text/javascript; charset=utf-8"),
                     ("/logo.svg", "logo.svg", "image/svg+xml"),
                     ("/icono.svg", "icono.svg", "image/svg+xml"),
                     ("/icono.png", "icono.png", "image/png"),
                     ("/app.webmanifest", "app.webmanifest", "application/manifest+json"),
                 })
        {
            using var origen = Assembly.GetExecutingAssembly().GetManifestResourceStream("Web/" + archivo)
                ?? throw new FileNotFoundException("Falta la página " + archivo);
            using var memoria = new MemoryStream();
            origen.CopyTo(memoria);
            var contenido = memoria.ToArray();
            web.MapGet(ruta, () => Results.Bytes(contenido, tipo));
        }
    }

    // ===================== Acciones =====================

    private record DatosEquipo(string? Nombre);
    private record DatosPin(string? Pin);

    // El tipo explícito importa: con una lambda suelta, ASP.NET puede tomarla como RequestDelegate y tirar la respuesta.
    private static void Accion(IEndpointRouteBuilder web, string metodo, string ruta, Func<HttpContext, Task<IResult>> accion) =>
        web.MapMethods(ruta, new[] { metodo }, (Delegate)accion);

    private void RegistrarAcciones(IEndpointRouteBuilder web)
    {
        // La página pregunta aquí qué debe mostrar: pedir permiso, esperar, poner el PIN o trabajar.
        Accion(web, "GET", "/api/estado", async contexto => Results.Json(await ArmarEstadoAsync(contexto)));

        Accion(web, "POST", "/api/equipo", async contexto =>
        {
            if (await BuscarEquipoAsync(contexto) is null)
            {
                var datos = await LeerAsync<DatosEquipo>(contexto);
                var (_, clave) = await _dispositivos.SolicitarAsync(datos?.Nombre,
                    ReconocerEquipo(contexto.Request.Headers.UserAgent.ToString()), Ip(contexto));
                contexto.Response.Cookies.Append(CookieEquipo, clave, OpcionesCookie(TimeSpan.FromDays(365)));
            }
            return Results.Json(new { listo = true });
        });

        Accion(web, "POST", "/api/entrar", async contexto =>
        {
            var equipo = await BuscarEquipoAsync(contexto);
            if (equipo is null) return Rechazar("Este equipo no está autorizado.");
            var datos = await LeerAsync<DatosPin>(contexto);
            var resultado = await _dispositivos.EntrarAsync(equipo.Id, datos?.Pin, Ip(contexto), _terminalId);
            if (resultado.Usuario is null) return Rechazar(resultado.Mensaje!);
            contexto.Response.Cookies.Append(CookieSesion, _sesiones.Abrir(equipo.Id, resultado.Usuario), OpcionesCookie(null));
            return Results.Json(new { listo = true });
        });

        Accion(web, "POST", "/api/salir", async contexto =>
        {
            _sesiones.Cerrar(contexto.Request.Cookies[CookieSesion]);
            if (await BuscarEquipoAsync(contexto) is { } equipo) _sesiones.CerrarDelEquipo(equipo.Id);
            contexto.Response.Cookies.Delete(CookieSesion, OpcionesCookie(null));
            return Results.Json(new { listo = true });
        });

        // El equipo deja de estar autorizado: para volver a usarlo, un administrador tiene que autorizarlo otra vez.
        Accion(web, "POST", "/api/desconectar", async contexto =>
        {
            _sesiones.Cerrar(contexto.Request.Cookies[CookieSesion]);
            if (await BuscarEquipoAsync(contexto) is { } equipo)
            {
                _sesiones.CerrarDelEquipo(equipo.Id);
                await _dispositivos.DesconectarAsync(equipo.Id, Ip(contexto));
            }
            contexto.Response.Cookies.Delete(CookieSesion, OpcionesCookie(null));
            contexto.Response.Cookies.Delete(CookieEquipo, OpcionesCookie(null));
            return Results.Json(new { listo = true });
        });

        RegistrarPedidos(web);
    }

    private async Task<object> ArmarEstadoAsync(HttpContext contexto)
    {
        var negocio = (await _configuracion.ObtenerNegocioAsync()).Nombre;
        var equipo = await BuscarEquipoAsync(contexto);
        Usuario? usuario = null;
        if (equipo?.Estado == EstadoDispositivo.Autorizado)
            usuario = await _sesiones.ObtenerUsuarioAsync(contexto.Request.Cookies[CookieSesion], equipo.Id);
        return new
        {
            negocio,
            equipo = equipo is null ? null : new { equipo.Nombre, equipo.Codigo, estado = equipo.Estado.ToString() },
            usuario = usuario is null ? null : new { usuario.Nombre, rol = usuario.Rol.ToString() },
        };
    }

    private Task<DispositivoMovil?> BuscarEquipoAsync(HttpContext contexto) =>
        _dispositivos.BuscarAsync(contexto.Request.Cookies[CookieEquipo]);

    private static async Task<T?> LeerAsync<T>(HttpContext contexto) where T : class
    {
        try
        {
            return await contexto.Request.ReadFromJsonAsync<T>();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("La página mandó datos que no se entienden. Vuelve a cargarla.");
        }
    }

    private static IResult Rechazar(string mensaje) => Results.Json(new { mensaje }, statusCode: StatusCodes.Status401Unauthorized);

    // HttpOnly: el código de la página no puede leerlas. Strict: otros sitios no pueden usarlas.
    private static CookieOptions OpcionesCookie(TimeSpan? duracion) =>
        new() { HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = duracion, Path = "/", IsEssential = true };

    private static string? Ip(HttpContext contexto) => contexto.Connection.RemoteIpAddress?.MapToIPv4().ToString();

    private static string ReconocerEquipo(string navegador)
    {
        if (navegador.Contains("iPhone")) return "iPhone";
        if (navegador.Contains("iPad")) return "iPad";
        if (navegador.Contains("Android")) return navegador.Contains("Mobile") ? "Celular Android" : "Tableta Android";
        if (navegador.Contains("Windows")) return "PC con Windows";
        return navegador.Contains("Macintosh") ? "iPad o Mac" : "Otro equipo";
    }
}
