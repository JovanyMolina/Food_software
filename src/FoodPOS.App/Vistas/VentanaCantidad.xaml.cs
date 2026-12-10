using System.Windows;
using FoodPOS.App.Utilidades;

namespace FoodPOS.App.Vistas;

/// <summary>Ventanita reutilizable para pedir una cantidad y una nota (entradas, ajustes, retiros de caja...).</summary>
public partial class VentanaCantidad : Window
{
    public decimal Cantidad { get; private set; }
    public string? Nota { get; private set; }
    private readonly bool _permitirCero;

    public VentanaCantidad(string titulo, string descripcion, string etiquetaCantidad, bool permitirCero = false)
    {
        InitializeComponent();
        Title = titulo;
        TxtTitulo.Text = titulo;
        TxtDescripcion.Text = descripcion;
        TxtEtiquetaCantidad.Text = etiquetaCantidad;
        _permitirCero = permitirCero;
        Owner = Application.Current.MainWindow;
        Loaded += (_, _) => TxtCantidad.Focus();
    }

    private void Aceptar_Click(object boton, RoutedEventArgs evento)
    {
        if (!Numeros.IntentarLeerDecimal(TxtCantidad.Text, out var cantidad) || cantidad < 0 || (cantidad == 0 && !_permitirCero))
        {
            TxtError.Text = _permitirCero ? "Escribe un número igual o mayor a cero." : "Escribe un número mayor a cero.";
            return;
        }
        Cantidad = cantidad;
        Nota = string.IsNullOrWhiteSpace(TxtNota.Text) ? null : TxtNota.Text.Trim();
        DialogResult = true;
    }
}
