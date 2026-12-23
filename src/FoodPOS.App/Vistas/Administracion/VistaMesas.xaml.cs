using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public partial class VistaMesas : UserControl
{
    private readonly ServicioMesas _mesas = App.Servicios.GetRequiredService<ServicioMesas>();
    private int _idEnEdicion; // 0 = nueva
    private bool _activaGuardada = true; // como está guardada la mesa en edición (no la casilla)

    public VistaMesas()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            var mesas = await _mesas.ObtenerMesasAsync(ChkInactivas.IsChecked == true);
            TablaMesas.ItemsSource = mesas;
            if (seleccionarId is not null)
                TablaMesas.SelectedItem = mesas.FirstOrDefault(m => m.Id == seleccionarId);

            var zonas = await _mesas.ObtenerZonasAsync();
            ListaZonas.ItemsSource = zonas;
            ListaZonasLote.ItemsSource = zonas;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void Filtro_Cambio(object casilla, RoutedEventArgs evento) => await CargarAsync();

    private void Tabla_SeleccionCambio(object tabla, SelectionChangedEventArgs evento)
    {
        if (TablaMesas.SelectedItem is not Mesa mesa) return;
        _idEnEdicion = mesa.Id;
        TxtTituloFormulario.Text = "Editar mesa";
        TxtNombre.Text = mesa.Nombre;
        ListaZonas.Text = mesa.Zona ?? "";
        ChkActiva.IsChecked = mesa.Activo;
        MostrarBotonActivar(mesa.Activo);
        Avisos.Limpiar(TxtMensaje);
    }

    private void MostrarBotonActivar(bool activa)
    {
        _activaGuardada = activa;
        BtnActivar.Visibility = Visibility.Visible;
        BtnActivar.Content = activa ? "Desactivar mesa" : "Activar mesa";
        BtnActivar.Foreground = activa ? (System.Windows.Media.Brush)FindResource("Alerta") : (System.Windows.Media.Brush)FindResource("TextoOscuro");
    }

    private void Nueva_Click(object boton, RoutedEventArgs evento)
    {
        _idEnEdicion = 0;
        TablaMesas.SelectedItem = null;
        TxtTituloFormulario.Text = "Nueva mesa";
        TxtNombre.Text = "";
        ListaZonas.Text = "";
        ChkActiva.IsChecked = true;
        BtnActivar.Visibility = Visibility.Collapsed;
        Avisos.Limpiar(TxtMensaje);
        TxtNombre.Focus();
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento) => await GuardarAsync(ChkActiva.IsChecked == true);

    private async void Activar_Click(object boton, RoutedEventArgs evento)
    {
        var activar = !_activaGuardada;
        if (!activar && MessageBox.Show($"¿Desactivar \"{TxtNombre.Text.Trim()}\"? Ya no aparecerá en Ventas ni en los celulares. Puedes activarla otra vez cuando quieras.",
                "Mesas", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await GuardarAsync(activar);
    }

    private async Task GuardarAsync(bool activa)
    {
        BtnGuardar.IsEnabled = BtnActivar.IsEnabled = false;
        try
        {
            var mesa = await _mesas.GuardarMesaAsync(_idEnEdicion, TxtNombre.Text, ListaZonas.Text, activa, Sesion.Usuario!.Id);
            _idEnEdicion = mesa.Id;
            await CargarAsync(seleccionarId: mesa.Id);
            ChkActiva.IsChecked = mesa.Activo;
            MostrarBotonActivar(mesa.Activo);
            TxtTituloFormulario.Text = "Editar mesa";
            if (!mesa.Activo)
                Avisos.Exito(TxtMensaje, ChkInactivas.IsChecked == true
                    ? "Mesa desactivada: ya no aparece en Ventas ni en los celulares."
                    : "Mesa desactivada: ya no aparece en Ventas ni en los celulares. Para verla en esta lista, marca «Mostrar inactivas».");
            else
                Avisos.Exito(TxtMensaje, "Mesa guardada.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnGuardar.IsEnabled = BtnActivar.IsEnabled = true;
        }
    }

    private async void CrearLote_Click(object boton, RoutedEventArgs evento)
    {
        BtnCrearLote.IsEnabled = false;
        try
        {
            var desde = Numeros.LeerEntero(TxtDesde.Text, "Desde");
            var hasta = Numeros.LeerEntero(TxtHasta.Text, "Hasta");
            var creadas = await _mesas.CrearMesasEnLoteAsync(TxtPrefijo.Text, desde, hasta, ListaZonasLote.Text, Sesion.Usuario!.Id);
            await CargarAsync();
            Avisos.Exito(TxtMensajeLote, creadas == 0
                ? "No se creó ninguna: todas ya existían."
                : $"Se crearon {creadas} mesas.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensajeLote, error);
        }
        finally
        {
            BtnCrearLote.IsEnabled = true;
        }
    }
}
