using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FoodPOS.Data.Servicios;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas;

public partial class VentanaInicioSesion : Window
{
    private readonly ServicioAutenticacion _autenticacion = App.Servicios.GetRequiredService<ServicioAutenticacion>();

    public VentanaInicioSesion()
    {
        InitializeComponent();
        TxtTerminal.Text = $"Terminal: {Sesion.Terminal.Nombre}";
        Loaded += (_, _) => CajaPin.Focus();
    }

    private void Digito_Click(object boton, RoutedEventArgs evento)
    {
        if (CajaPin.Password.Length < 6)
            CajaPin.Password += ((Button)boton).Content.ToString();
        TxtError.Text = "";
    }

    private void Borrar_Click(object boton, RoutedEventArgs evento)
    {
        if (CajaPin.Password.Length > 0)
            CajaPin.Password = CajaPin.Password[..^1];
    }

    private void Ventana_TeclaPresionada(object ventana, KeyEventArgs evento)
    {
        if (evento.Key == Key.Enter) Entrar_Click(ventana, evento);
        if (evento.Key == Key.Escape) CajaPin.Password = "";
    }

    private async void Entrar_Click(object boton, RoutedEventArgs evento)
    {
        BtnEntrar.IsEnabled = false;
        try
        {
            var usuario = await _autenticacion.IniciarSesionAsync(CajaPin.Password, Sesion.Terminal.Id);
            if (usuario is null)
            {
                TxtError.Text = "PIN incorrecto";
                CajaPin.Password = "";
                return;
            }
            Sesion.Usuario = usuario;
            DialogResult = true;
        }
        catch (Exception error)
        {
            TxtError.Text = "Error de conexión: " + error.GetBaseException().Message;
        }
        finally
        {
            BtnEntrar.IsEnabled = true;
        }
    }
}
