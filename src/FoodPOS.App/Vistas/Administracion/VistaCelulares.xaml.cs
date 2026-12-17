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

            PanelDireccion.Visibility = ImagenQr.Visibility = funciona ? Visibility.Visible : Visibility.Collapsed;
            BtnEncender.Visibility = PanelPuerto.Visibility = funciona ? Visibility.Collapsed : Visibility.Visible;
            BtnApagar.Visibility = configuracion.TerminalId is null ? Visibility.Collapsed : Visibility.Visible;
            CampoPuerto.Text = configuracion.Puerto.ToString();

            if (funciona)
            {
                TxtEstado.Text = "Esta PC atiende a los celulares";
                TxtDetalle.Text = "Deja FoodPOS abierto aquí: si se cierra, los celulares se quedan sin servicio. Las demás PCs siguen trabajando igual.";
                MostrarDirecciones();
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
        var opciones = RedLocal.ObtenerDirecciones()
            .Select(d => new OpcionDireccion($"http://{d.Ip}:{_servidor.Puerto}   ({d.Conexion})", $"http://{d.Ip}:{_servidor.Puerto}/")).ToList();
        ListaDirecciones.ItemsSource = opciones;
        ListaDirecciones.SelectedIndex = opciones.Count > 0 ? 0 : -1;
        if (opciones.Count == 0)
        {
            ImagenQr.Source = null;
            Avisos.Error(TxtMensaje, "Esta PC no está conectada a ninguna red. Conéctala al router y vuelve a abrir esta pantalla.");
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
        await GuardarAsync(new ConfiguracionMovil(Sesion.Terminal.Id, Sesion.Terminal.Nombre, puerto));
    }

    private async void Apagar_Click(object boton, RoutedEventArgs evento)
    {
        var respuesta = MessageBox.Show("Los celulares dejarán de funcionar hasta que lo vuelvas a encender. ¿Apagar?",
            "Celulares y tabletas", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) return;
        var actual = await _configuracion.ObtenerMovilAsync();
        await GuardarAsync(new ConfiguracionMovil(null, null, actual.Puerto));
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
