using System.Windows;
using FoodPOS.Domain;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>Datos del cliente para un pedido para llevar o a domicilio.</summary>
public partial class VentanaCliente : Window
{
    private readonly TipoPedido _tipo;

    public string? NombreCliente { get; private set; }
    public string? Telefono { get; private set; }
    public string? Direccion { get; private set; }

    public VentanaCliente(TipoPedido tipo)
    {
        InitializeComponent();
        _tipo = tipo;
        Owner = Application.Current.MainWindow;
        TxtTitulo.Text = tipo == TipoPedido.Domicilio ? "Pedido a domicilio" : "Pedido para llevar";
        if (tipo == TipoPedido.Domicilio)
        {
            PanelDomicilio.Visibility = Visibility.Visible;
            TxtEtiquetaNombre.Text = "Nombre del cliente";
        }
        Loaded += (_, _) => TxtNombre.Focus();
    }

    private void Aceptar_Click(object boton, RoutedEventArgs evento)
    {
        if (_tipo == TipoPedido.Domicilio && string.IsNullOrWhiteSpace(TxtDireccion.Text))
        {
            TxtError.Text = "Escribe la dirección de entrega.";
            TxtDireccion.Focus();
            return;
        }
        NombreCliente = Vacio(TxtNombre.Text);
        Telefono = Vacio(TxtTelefono.Text);
        Direccion = Vacio(TxtDireccion.Text);
        DialogResult = true;
    }

    private static string? Vacio(string texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
}
