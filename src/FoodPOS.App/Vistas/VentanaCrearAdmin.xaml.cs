using System.Windows;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas;

public partial class VentanaCrearAdmin : Window
{
    private readonly ServicioAutenticacion _autenticacion = App.Servicios.GetRequiredService<ServicioAutenticacion>();
    private readonly ServicioUsuarios _usuarios = App.Servicios.GetRequiredService<ServicioUsuarios>();

    public VentanaCrearAdmin()
    {
        InitializeComponent();
        Loaded += (_, _) => TxtNombre.Focus();
    }

    private async void Crear_Click(object boton, RoutedEventArgs evento)
    {
        TxtError.Text = "";
        if (CajaPin.Password != CajaPinConfirmacion.Password)
        {
            TxtError.Text = "Los PIN no coinciden.";
            return;
        }

        BtnCrear.IsEnabled = false;
        try
        {
            // Otra PC pudo haber creado el administrador mientras esta ventana estaba abierta.
            if (await _autenticacion.HayUsuariosAsync())
            {
                MessageBox.Show("Ya se creó un administrador desde otra PC. Inicia sesión con ese PIN.", "FoodPOS");
                DialogResult = true;
                return;
            }

            await _usuarios.CrearUsuarioAsync(TxtNombre.Text, CajaPin.Password, RolUsuario.Administrador, null, Sesion.Terminal.Id);
            DialogResult = true;
        }
        catch (Exception error)
        {
            TxtError.Text = error.GetBaseException().Message;
        }
        finally
        {
            BtnCrear.IsEnabled = true;
        }
    }
}
