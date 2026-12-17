using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Movil;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaEquipo(int Id, string Codigo, string Nombre, string Modelo, string Estado, string UltimaEntrada, EstadoDispositivo Situacion);

public record OpcionDireccion(string Texto, string Url)
{
    public override string ToString() => Texto;
}

/// <summary>QR para el personal y lista de equipos por autorizar o bloquear.</summary>
public partial class VistaCelulares : UserControl
{
    private readonly ServicioDispositivos _dispositivos = App.Servicios.GetRequiredService<ServicioDispositivos>();
    private readonly ServicioConfiguracion _configuracion = App.Servicios.GetRequiredService<ServicioConfiguracion>();
    private readonly ServidorMovil _servidor = App.Servicios.GetRequiredService<ServidorMovil>();
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<FilaEquipo> _filas = new();
    private DiagnosticoRed? _red;
    private bool _revisandoRed;

    public VistaCelulares()
    {
        InitializeComponent();
        _reloj.Tick += async (_, _) => await CargarEquiposAsync(); // los equipos nuevos aparecen solos
        Loaded += async (_, _) =>
        {
            await CargarEstadoAsync();
            await CargarEquiposAsync();
            _reloj.Start();
        };
        Unloaded += (_, _) => _reloj.Stop();
    }

    // ----- Servidor -----

    private async Task CargarEstadoAsync()
    {
        try
        {
            var configuracion = await _configuracion.ObtenerMovilAsync();
            var esEstaPc = configuracion.TerminalId == Sesion.Terminal.Id;
            var funciona = esEstaPc && _servidor.Encendido;

            PanelDireccion.Visibility = ImagenQr.Visibility = TarjetaRed.Visibility = funciona ? Visibility.Visible : Visibility.Collapsed;
            BtnEncender.Visibility = PanelPuerto.Visibility = funciona ? Visibility.Collapsed : Visibility.Visible;
            BtnApagar.Visibility = configuracion.TerminalId is null ? Visibility.Collapsed : Visibility.Visible;
            CampoPuerto.Text = configuracion.Puerto.ToString();

            if (funciona)
            {
                TxtEstado.Text = "Esta PC atiende a los celulares";
                TxtDetalle.Text = "Deja FoodPOS abierto aquí: si se cierra, los celulares se quedan sin servicio. Las demás PCs siguen trabajando igual.";
                MostrarDirecciones();
                _ = RevisarRedAsync();
            }
            else if (esEstaPc)
            {
                TxtEstado.Text = "El servicio de celulares no pudo encender";
                TxtDetalle.Text = App.ErrorCelulares ?? "Vuelve a intentarlo.";
            }
            else if (configuracion.TerminalId is not null)
            {
                TxtEstado.Text = $"Los celulares los atiende la PC \"{configuracion.Terminal}\"";
                TxtDetalle.Text = "Abre esta pantalla en esa PC para ver el código QR. Desde aquí también puedes autorizar o bloquear equipos.";
            }
            else
            {
                TxtEstado.Text = "Los celulares están apagados";
                TxtDetalle.Text = "Enciéndelo en la PC servidor, que es la que tiene conectada la impresora de cocina y se queda abierta todo el día. Todo funciona dentro del Wi-Fi del negocio, sin internet.";
            }
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void MostrarDirecciones()
    {
        var direcciones = RedLocal.ObtenerDirecciones();
        var opciones = direcciones
            .Select(d => new OpcionDireccion($"http://{d.Ip}:{_servidor.Puerto}   ({(d.EsZonaWifi ? "zona Wi-Fi de esta PC" : d.Conexion)})",
                $"http://{d.Ip}:{_servidor.Puerto}/")).ToList();
        ListaDirecciones.ItemsSource = opciones;
        // Con la zona Wi-Fi encendida, los celulares entran por ella.
        var zona = _red?.Zona.Encendida == true ? direcciones.FindIndex(d => d.EsZonaWifi) : -1;
        ListaDirecciones.SelectedIndex = opciones.Count == 0 ? -1 : Math.Max(zona, 0);
        if (opciones.Count == 0)
        {
            ImagenQr.Source = null;
            Avisos.Error(TxtMensaje, "Esta PC no tiene red para los celulares. Revisa «Red de esta PC», abajo.");
        }
        else if (TxtMensaje.Text.StartsWith("Esta PC no tiene red"))
        {
            Avisos.Limpiar(TxtMensaje);
        }
    }

    private void Direccion_Cambio(object lista, SelectionChangedEventArgs evento)
    {
        if (ListaDirecciones.SelectedItem is OpcionDireccion opcion) ImagenQr.Source = DibujarQr(opcion.Url);
    }

    /// <summary>Un punto por cuadro, con el margen blanco de 4 cuadros que piden las cámaras.</summary>
    private static BitmapSource DibujarQr(string texto)
    {
        const int margen = 4;
        var cuadros = CodigoQr.Generar(texto);
        var n = cuadros.GetLength(0);
        var lado = n + margen * 2;
        var puntos = Enumerable.Repeat((byte)255, lado * lado).ToArray();
        for (var fila = 0; fila < n; fila++)
            for (var columna = 0; columna < n; columna++)
                if (cuadros[fila, columna]) puntos[(fila + margen) * lado + columna + margen] = 0;
        var imagen = BitmapSource.Create(lado, lado, 96, 96, PixelFormats.Gray8, null, puntos, lado);
        imagen.Freeze();
        return imagen;
    }

    private async void Encender_Click(object boton, RoutedEventArgs evento)
    {
        if (!int.TryParse(CampoPuerto.Text.Trim(), out var puerto))
        {
            Avisos.Error(TxtMensaje, "El puerto debe ser un número, por ejemplo 8080.");
            return;
        }
        var actual = await _configuracion.ObtenerMovilAsync();
        await GuardarAsync(actual with { TerminalId = Sesion.Terminal.Id, Terminal = Sesion.Terminal.Nombre, Puerto = puerto });
    }

    private async void Apagar_Click(object boton, RoutedEventArgs evento)
    {
        var respuesta = MessageBox.Show("Los celulares dejarán de funcionar hasta que lo vuelvas a encender. ¿Apagar?",
            "Celulares y tabletas", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) return;
        var actual = await _configuracion.ObtenerMovilAsync();
        if (actual.ZonaWifi && actual.TerminalId == Sesion.Terminal.Id)
        {
            // La zona la encendió FoodPOS para los celulares: se apaga con ellos.
            try { await RedWindows.CambiarZonaAsync(encender: false); } catch { /* si falla, Windows la apaga solo al no haber equipos */ }
        }
        await GuardarAsync(actual with { TerminalId = null, Terminal = null, ZonaWifi = false });
    }

    private async Task GuardarAsync(ConfiguracionMovil configuracion)
    {
        BtnEncender.IsEnabled = BtnApagar.IsEnabled = false;
        try
        {
            Avisos.Limpiar(TxtMensaje);
            await _configuracion.GuardarMovilAsync(configuracion, Sesion.Usuario!.Id);
            await App.SincronizarCelularesAsync();
            await CargarEstadoAsync();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnEncender.IsEnabled = BtnApagar.IsEnabled = true;
        }
    }

    // ----- Red de esta PC: Firewall y zona Wi-Fi -----

    private async Task RevisarRedAsync()
    {
        if (_revisandoRed) return;
        _revisandoRed = true;
        BtnRevisarRed.IsEnabled = false;
        PanelAvisosRed.Children.Clear();
        PanelAvisosRed.Children.Add(Linea("Revisando la red de esta PC…", (Brush)FindResource("TextoGris")));
        try
        {
            _red = await RedWindows.DiagnosticarAsync(Environment.ProcessPath ?? "");
            MostrarRed(_red);
        }
        catch (Exception error)
        {
            PanelAvisosRed.Children.Clear();
            PanelAvisosRed.Children.Add(Linea("No se pudo revisar la red: " + error.Message, (Brush)FindResource("Alerta")));
            BtnFirewall.Visibility = BtnZona.Visibility = BtnAjustesZona.Visibility = PanelQrWifi.Visibility = Visibility.Collapsed;
            TxtZona.Text = "";
        }
        finally
        {
            _revisandoRed = false;
            BtnRevisarRed.IsEnabled = true;
        }
    }

    private void MostrarRed(DiagnosticoRed red)
    {
        var avisos = RedWindows.Evaluar(red, _servidor.Puerto, ListaDirecciones.Items.Count);
        PanelAvisosRed.Children.Clear();
        foreach (var aviso in avisos)
            PanelAvisosRed.Children.Add(Linea((aviso.EsProblema ? "⚠ " : "✓ ") + aviso.Texto, (Brush)FindResource(aviso.EsProblema ? "Alerta" : "Exito")));
        BtnFirewall.Visibility = avisos.Any(a => a.Accion == AccionRed.PermitirFirewall) ? Visibility.Visible : Visibility.Collapsed;

        var zona = red.Zona;
        BtnZona.Visibility = BtnAjustesZona.Visibility = zona.Disponible ? Visibility.Visible : Visibility.Collapsed;
        PanelQrWifi.Visibility = Visibility.Collapsed;
        if (!zona.Disponible)
        {
            TxtZona.Text = zona.Capacidad == "Error" ? $"No se pudo consultar: {zona.Error}" : RedWindows.MensajeZona(zona.Capacidad);
            return;
        }
        if (zona.Encendida)
        {
            BtnZona.Content = "Apagar zona Wi-Fi";
            TxtZona.Text = $"Encendida · {zona.Clientes} de {zona.Maximo} equipos conectados.\nRed: {zona.Nombre}\nClave: {zona.Clave}\n\n" +
                           "Primero conecta el celular a esta red (código de la derecha) y luego escanea el código de arriba.";
            if (App.ErrorZonaWifi is not null) TxtZona.Text += $"\n\nÚltimo problema al mantenerla encendida: {App.ErrorZonaWifi}";
            var texto = RedWindows.TextoQrWifi(zona.Nombre ?? "", zona.Clave ?? "");
            try
            {
                ImagenQrWifi.Source = DibujarQr(texto);
                PanelQrWifi.Visibility = Visibility.Visible;
            }
            catch (ArgumentException)
            {
                // Nombre y clave muy largos para el código: se escriben a mano.
            }
        }
        else
        {
            BtnZona.Content = "Encender zona Wi-Fi";
            TxtZona.Text = $"Apagada. Úsala si no hay router, o para tener un Wi-Fi solo del personal, separado del de los clientes (hasta {zona.Maximo} equipos). " +
                           "Esta PC debe seguir conectada al módem por cable o Wi-Fi, aunque no haya internet.";
        }
    }

    private static TextBlock Linea(string texto, Brush color) =>
        new() { Text = texto, Foreground = color, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

    private async void RevisarRed_Click(object boton, RoutedEventArgs evento)
    {
        Avisos.Limpiar(TxtMensajeRed);
        MostrarDirecciones();
        await RevisarRedAsync();
    }

    private async void Firewall_Click(object boton, RoutedEventArgs evento)
    {
        var puerto = _servidor.Puerto;
        var respuesta = MessageBox.Show(
            "Windows te pedirá permiso de administrador.\n\n" +
            $"FoodPOS agregará al Firewall la regla «{RedWindows.NombreRegla}»: deja entrar por el puerto {puerto} solo a equipos de esta misma red, nunca de internet. " +
            "También quitará las reglas que bloquean FoodPOS.\n\n¿Continuar?",
            "Firewall de Windows", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) return;

        BtnFirewall.IsEnabled = false;
        try
        {
            if (await RedWindows.PermitirEnFirewallAsync(puerto, Environment.ProcessPath ?? ""))
            {
                await _configuracion.AnotarAsync(Sesion.Usuario!.Id, "PermitirCelularesFirewall", $"Puerto {puerto}");
                Avisos.Exito(TxtMensajeRed, "Listo: el Firewall ya deja entrar a los celulares.");
            }
            else
            {
                Avisos.Error(TxtMensajeRed, "No se cambió nada: no se dio el permiso de Windows.");
            }
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensajeRed, error.Message);
        }
        finally
        {
            BtnFirewall.IsEnabled = true;
        }
        await RevisarRedAsync();
    }

    private async void Zona_Click(object boton, RoutedEventArgs evento)
    {
        var encender = _red?.Zona.Encendida != true;
        if (!encender && MessageBox.Show("Los celulares conectados a la zona Wi-Fi se desconectarán. ¿Apagarla?", "Zona Wi-Fi",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        BtnZona.IsEnabled = false;
        TxtMensajeRed.Foreground = (Brush)FindResource("TextoGris");
        TxtMensajeRed.Text = encender ? "Encendiendo la zona Wi-Fi…" : "Apagando la zona Wi-Fi…";
        try
        {
            var problema = await RedWindows.CambiarZonaAsync(encender);
            if (problema is null)
            {
                // Se recuerda para volver a encenderla si Windows la apaga o se reinicia FoodPOS.
                var actual = await _configuracion.ObtenerMovilAsync();
                await _configuracion.GuardarMovilAsync(actual with { ZonaWifi = encender }, Sesion.Usuario!.Id);
                Avisos.Exito(TxtMensajeRed, encender
                    ? "Zona Wi-Fi encendida. FoodPOS la mantiene encendida mientras esté abierto en esta PC."
                    : "Zona Wi-Fi apagada.");
                if (encender) await Task.Delay(TimeSpan.FromSeconds(3)); // Windows tarda un poco en darle su dirección
            }
            else
            {
                Avisos.Error(TxtMensajeRed, problema);
            }
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensajeRed, error.Message);
        }
        finally
        {
            BtnZona.IsEnabled = true;
        }
        await RevisarRedAsync();
        MostrarDirecciones();
    }

    private void AjustesZona_Click(object boton, RoutedEventArgs evento)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:network-mobilehotspot") { UseShellExecute = true });
            Avisos.Exito(TxtMensajeRed, "Se abrió la configuración de Windows. Al terminar, pulsa «Revisar de nuevo».");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensajeRed, error.Message);
        }
    }

    // ----- Equipos -----

    private async Task CargarEquiposAsync()
    {
        try
        {
            var filas = (await _dispositivos.ObtenerTodosAsync()).Select(d => new FilaEquipo(d.Id, d.Codigo, d.Nombre, d.Modelo,
                d.Estado == EstadoDispositivo.Pendiente ? "Falta autorizar" : d.Estado.ToString(),
                d.UltimaConexion?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "Nunca", d.Estado)).ToList();
            if (!filas.SequenceEqual(_filas))
            {
                var elegido = (TablaEquipos.SelectedItem as FilaEquipo)?.Id;
                _filas = filas;
                TablaEquipos.ItemsSource = filas;
                TablaEquipos.SelectedItem = filas.FirstOrDefault(f => f.Id == elegido);
            }
            ActualizarBotones();
        }
        catch
        {
            // Si se cae la red un momento, se reintenta en el siguiente ciclo.
        }
    }

    private void Equipo_Seleccionado(object tabla, SelectionChangedEventArgs evento) => ActualizarBotones();

    private void ActualizarBotones()
    {
        var situacion = (TablaEquipos.SelectedItem as FilaEquipo)?.Situacion;
        BtnAutorizar.IsEnabled = situacion is EstadoDispositivo.Pendiente or EstadoDispositivo.Bloqueado;
        BtnBloquear.IsEnabled = situacion is EstadoDispositivo.Pendiente or EstadoDispositivo.Autorizado;
        BtnEliminar.IsEnabled = situacion is not null;
    }

    private async void Autorizar_Click(object boton, RoutedEventArgs evento) =>
        await CambiarAsync(f => _dispositivos.AutorizarAsync(f.Id, Sesion.Usuario!.Id), "autorizado. Ya puede entrar con su PIN");

    private async void Bloquear_Click(object boton, RoutedEventArgs evento) =>
        await CambiarAsync(f => _dispositivos.BloquearAsync(f.Id, Sesion.Usuario!.Id), "bloqueado");

    private async void Eliminar_Click(object boton, RoutedEventArgs evento)
    {
        if (TablaEquipos.SelectedItem is not FilaEquipo fila) return;
        var respuesta = MessageBox.Show($"¿Quitar \"{fila.Nombre}\"? Para volver a usarlo tendrá que pedir permiso otra vez.",
            "Celulares y tabletas", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta == MessageBoxResult.Yes)
            await CambiarAsync(f => _dispositivos.EliminarAsync(f.Id, Sesion.Usuario!.Id), "quitado de la lista");
    }

    private async Task CambiarAsync(Func<FilaEquipo, Task> accion, string resultado)
    {
        if (TablaEquipos.SelectedItem is not FilaEquipo fila) return;
        try
        {
            await accion(fila);
            Avisos.Exito(TxtMensaje, $"{fila.Nombre}: {resultado}.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        await CargarEquiposAsync();
    }
}
