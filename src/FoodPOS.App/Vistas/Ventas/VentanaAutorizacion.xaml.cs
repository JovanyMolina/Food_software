using System.Windows;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>
/// Pide motivo y el PIN de un administrador para acciones delicadas (cancelar lo que ya está en cocina).
/// Si quien está usando la PC ya es administrador, solo pide el motivo.
/// </summary>
public partial class VentanaAutorizacion : Window
{
    private readonly ServicioAutenticacion _autenticacion = App.Servicios.GetRequiredService<ServicioAutenticacion>();
    private readonly string _accion;
    private readonly bool _pedirPin, _pedirMotivo;

    public int AutorizoId { get; private set; }
    public string Motivo { get; private set; } = "";

    public VentanaAutorizacion(string accion, string explicacion, bool pedirMotivo = true)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _accion = accion;
        TxtAccion.Text = accion;
        _pedirPin = Sesion.Usuario!.Rol != RolUsuario.Administrador;
        TxtExplicacion.Text = explicacion + (_pedirPin ? " Necesita la autorización de un administrador." : "");
        PanelPin.Visibility = _pedirPin ? Visibility.Visible : Visibility.Collapsed;
        _pedirMotivo = pedirMotivo;
        PanelMotivo.Visibility = pedirMotivo ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => (pedirMotivo ? (UIElement)TxtMotivo : CajaPin).Focus();
    }

    private async void Autorizar_Click(object boton, RoutedEventArgs evento)
    {
        TxtError.Text = "";
        if (_pedirMotivo && string.IsNullOrWhiteSpace(TxtMotivo.Text))
        {
            TxtError.Text = "Escribe el motivo.";
            TxtMotivo.Focus();
            return;
        }
        Motivo = TxtMotivo.Text.Trim();

        if (!_pedirPin)
        {
            AutorizoId = Sesion.Usuario!.Id;
            DialogResult = true;
            return;
        }

        BtnAutorizar.IsEnabled = false;
        try
        {
            var administrador = await _autenticacion.VerificarAutorizacionAsync(CajaPin.Password, _accion, Sesion.Usuario!.Id, Sesion.Terminal.Id);
            if (administrador is null)
            {
                TxtError.Text = "Ese PIN no es de un administrador.";
                CajaPin.Clear();
                CajaPin.Focus();
                return;
            }
            AutorizoId = administrador.Id;
            DialogResult = true;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
        }
        finally
        {
            BtnAutorizar.IsEnabled = true;
        }
    }
}
