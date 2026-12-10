using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaCaja(int Id, string Nombre, string Terminal, int? TerminalId, bool Activa);

public partial class VistaCajas : UserControl
{
    private readonly ServicioCaja _servicioCaja = App.Servicios.GetRequiredService<ServicioCaja>();
    private readonly ServicioTerminales _terminales = App.Servicios.GetRequiredService<ServicioTerminales>();
    private static readonly Terminal SinPc = new() { Id = 0, Nombre = "(sin PC asignada)" };
    private List<Terminal> _listaTerminales = new();
    private int _idEnEdicion;

    public VistaCajas()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            _listaTerminales = new[] { SinPc }.Concat(await _terminales.ObtenerTerminalesAsync()).ToList();
            ListaTerminales.ItemsSource = _listaTerminales;
            if (ListaTerminales.SelectedItem is null) ListaTerminales.SelectedIndex = 0;

            var filas = (await _servicioCaja.ObtenerCajasAsync(incluirInactivas: true))
                .Select(c => new FilaCaja(c.Id, c.Nombre, c.Terminal?.Nombre ?? "—", c.TerminalId, c.Activa))
                .ToList();
            TablaCajas.ItemsSource = filas;
            if (seleccionarId is not null) TablaCajas.SelectedItem = filas.FirstOrDefault(f => f.Id == seleccionarId);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void Tabla_SeleccionCambio(object tabla, SelectionChangedEventArgs evento)
    {
        if (TablaCajas.SelectedItem is not FilaCaja fila) return;
        _idEnEdicion = fila.Id;
        TxtTituloFormulario.Text = "Editar caja";
        TxtNombre.Text = fila.Nombre;
        ListaTerminales.SelectedItem = _listaTerminales.FirstOrDefault(t => t.Id == (fila.TerminalId ?? 0)) ?? SinPc;
        ChkActiva.IsChecked = fila.Activa;
        Avisos.Limpiar(TxtMensaje);
    }

    private void Nueva_Click(object boton, RoutedEventArgs evento)
    {
        _idEnEdicion = 0;
        TablaCajas.SelectedItem = null;
        TxtTituloFormulario.Text = "Nueva caja";
        TxtNombre.Text = "";
        ListaTerminales.SelectedItem = SinPc;
        ChkActiva.IsChecked = true;
        Avisos.Limpiar(TxtMensaje);
        TxtNombre.Focus();
    }

    private void UsarEstaPc_Click(object boton, RoutedEventArgs evento) =>
        ListaTerminales.SelectedItem = _listaTerminales.FirstOrDefault(t => t.Id == Sesion.Terminal.Id);

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            var terminal = ListaTerminales.SelectedItem as Terminal;
            int? terminalId = terminal is null || terminal.Id == 0 ? null : terminal.Id;
            var caja = await _servicioCaja.GuardarCajaAsync(_idEnEdicion, TxtNombre.Text, terminalId, ChkActiva.IsChecked == true, Sesion.Usuario!.Id);
            await CargarAsync(seleccionarId: caja.Id);
            Avisos.Exito(TxtMensaje, "Caja guardada.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnGuardar.IsEnabled = true;
        }
    }
}
