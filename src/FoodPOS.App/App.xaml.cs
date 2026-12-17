using System.Windows;
using System.Windows.Threading;
using FoodPOS.App.Vistas;
using FoodPOS.Data;
using FoodPOS.Data.Servicios;
using FoodPOS.Movil;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FoodPOS.App;

// "App" y "OnStartup" son nombres fijos de WPF.
public partial class App : Application
{
    /// <summary>Contenedor de servicios: de aquí cada ventana pide lo que necesita.</summary>
    public static IServiceProvider Servicios { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs argumentos)
    {
        base.OnStartup(argumentos);

        var aplicacion = Host.CreateDefaultBuilder()
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureAppConfiguration(configuracion =>
            {
                // appsettings.Local.json (opcional) sobrescribe la conexión en cada PC sin tocar el archivo base.
                configuracion.AddJsonFile("appsettings.Local.json", optional: true);
            })
            .ConfigureServices((contexto, servicios) =>
            {
                var cadenaConexion = contexto.Configuration["BaseDeDatos:Conexion"]
                    ?? throw new InvalidOperationException("Falta BaseDeDatos:Conexion en appsettings.json");
                servicios.AddDbContextFactory<ContextoPos>(opciones => BaseDatosPos.Configurar(opciones, cadenaConexion));
                servicios.AddSingleton<ServicioAutenticacion>();
                servicios.AddSingleton<ServicioTerminales>();
                servicios.AddSingleton<ServicioInventario>();
                servicios.AddSingleton<ServicioUsuarios>();
                servicios.AddSingleton<ServicioCatalogo>();
                servicios.AddSingleton<ServicioMesas>();
                servicios.AddSingleton<ServicioCaja>();
                servicios.AddSingleton<ServicioPedidos>();
                servicios.AddSingleton<ServicioConfiguracion>();
                servicios.AddSingleton<FoodPOS.Data.Impresion.ServicioImpresion>();
                servicios.AddSingleton<ServicioReportes>();
                servicios.AddSingleton<ServicioInsumos>();
                servicios.AddSingleton<ServicioCompras>();
                servicios.AddSingleton<ServicioProveedores>();
                servicios.AddSingleton<ServicioDispositivos>();
                servicios.AddSingleton<SesionesMoviles>();
                servicios.AddSingleton<ServidorMovil>();
                var opcionesRespaldo = contexto.Configuration.GetSection("Respaldos").Get<OpcionesRespaldo>() ?? new OpcionesRespaldo();
                servicios.AddSingleton(proveedor => new ServicioRespaldos(
                    proveedor.GetRequiredService<IDbContextFactory<ContextoPos>>(), cadenaConexion, opcionesRespaldo));
            })
            .Build();

        Servicios = aplicacion.Services;
        var configuracionApp = Servicios.GetRequiredService<IConfiguration>();

        try
        {
            var fabrica = Servicios.GetRequiredService<IDbContextFactory<ContextoPos>>();
            await using (var bd = await fabrica.CreateDbContextAsync())
            {
                if (configuracionApp.GetValue("BaseDeDatos:AplicarMigraciones", false))
                    await bd.Database.MigrateAsync();
                else if (!await bd.Database.CanConnectAsync())
                    throw new InvalidOperationException("No se pudo conectar al servidor de base de datos.");
            }

            var nombreTerminal = configuracionApp["Terminal:Nombre"];
            if (string.IsNullOrWhiteSpace(nombreTerminal)) nombreTerminal = Environment.MachineName;
            Sesion.Terminal = await Servicios.GetRequiredService<ServicioTerminales>().RegistrarAsync(nombreTerminal);
            IniciarRespaldosAutomaticos();
            await IniciarCelularesAsync();
        }
        catch (Exception error)
        {
            MessageBox.Show(
                "No se pudo conectar a la base de datos PostgreSQL.\n\n" +
                "Revisa que el servidor (o Docker) esté encendido y que la conexión en appsettings.Local.json sea correcta " +
                "(IP del servidor, usuario y contraseña).\n\nDetalle: " + error.GetBaseException().Message,
                "FoodPOS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var autenticacion = Servicios.GetRequiredService<ServicioAutenticacion>();
        if (!await autenticacion.HayUsuariosAsync())
        {
            var ventanaCrearAdmin = new VentanaCrearAdmin();
            if (ventanaCrearAdmin.ShowDialog() != true)
            {
                Shutdown(0);
                return;
            }
        }

        MostrarInicioSesion();
    }

    private static DispatcherTimer? _relojRespaldos;
    private static bool _respaldando;

    /// <summary>
    /// En la PC con Respaldos:Automatico = true revisa cada 15 minutos si ya toca respaldar
    /// (la primera revisión, un minuto después de abrir). Corre en segundo plano y nunca detiene la venta.
    /// </summary>
    private static void IniciarRespaldosAutomaticos()
    {
        var respaldos = Servicios.GetRequiredService<ServicioRespaldos>();
        if (!respaldos.Opciones.Automatico) return;

        _relojRespaldos = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _relojRespaldos.Tick += async (_, _) =>
        {
            _relojRespaldos.Interval = TimeSpan.FromMinutes(15);
            if (_respaldando) return;
            _respaldando = true;
            try
            {
                await Task.Run(() => respaldos.RespaldarSiTocaAsync(Sesion.Terminal.Id));
            }
            finally
            {
                _respaldando = false;
            }
        };
        _relojRespaldos.Start();
    }

    private static DispatcherTimer? _relojCelulares;

    /// <summary>Por qué no pudo encender el servicio de celulares (null = sin problema).</summary>
    public static string? ErrorCelulares { get; private set; }

    /// <summary>Cada 30 segundos revisa si esta PC debe atender a los celulares (se elige en Administración).</summary>
    private static async Task IniciarCelularesAsync()
    {
        await SincronizarCelularesAsync();
        _relojCelulares = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _relojCelulares.Tick += async (_, _) => await SincronizarCelularesAsync();
        _relojCelulares.Start();
    }

    /// <summary>Enciende o apaga el servicio según la configuración. Un problema aquí nunca detiene la venta.</summary>
    public static async Task SincronizarCelularesAsync()
    {
        try
        {
            var servidor = Servicios.GetRequiredService<ServidorMovil>();
            var configuracion = await Servicios.GetRequiredService<ServicioConfiguracion>().ObtenerMovilAsync();
            var leToca = configuracion.TerminalId == Sesion.Terminal.Id;
            if (servidor.Encendido && (!leToca || servidor.Puerto != configuracion.Puerto)) await servidor.ApagarAsync();
            if (leToca && !servidor.Encendido)
            {
                var soloEstaPc = Servicios.GetRequiredService<IConfiguration>().GetValue("Movil:SoloEstaPc", false);
                await servidor.EncenderAsync(configuracion.Puerto, Sesion.Terminal.Id, soloEstaPc);
            }
            ErrorCelulares = null;
            if (leToca && configuracion.ZonaWifi) await MantenerZonaWifiAsync();
        }
        catch (Exception error)
        {
            ErrorCelulares = ErroresBaseDatos.MensajeAmigable(error);
        }
    }

    /// <summary>Último problema al mantener la zona Wi-Fi encendida (null = todo bien).</summary>
    public static string? ErrorZonaWifi { get; private set; }
    private static DateTime _ultimaRevisionZona = DateTime.MinValue;

    /// <summary>
    /// Windows apaga la zona Wi-Fi si pasan unos minutos sin equipos conectados; aquí se vuelve a encender.
    /// Se revisa cada minuto como mucho, para no abrir PowerShell a cada rato.
    /// </summary>
    private static async Task MantenerZonaWifiAsync()
    {
        if (DateTime.UtcNow - _ultimaRevisionZona < TimeSpan.FromSeconds(55)) return;
        _ultimaRevisionZona = DateTime.UtcNow;
        try
        {
            ErrorZonaWifi = await RedWindows.CambiarZonaAsync(encender: true);
        }
        catch (Exception error)
        {
            ErrorZonaWifi = error.Message;
        }
    }

    public static void MostrarInicioSesion()
    {
        Sesion.Usuario = null;
        var ventanaInicio = new VentanaInicioSesion();
        if (ventanaInicio.ShowDialog() == true && Sesion.Usuario is not null)
        {
            var ventanaPrincipal = new VentanaPrincipal();
            Current.MainWindow = ventanaPrincipal;
            ventanaPrincipal.Show();
        }
        else
        {
            Current.Shutdown(0);
        }
    }
}
