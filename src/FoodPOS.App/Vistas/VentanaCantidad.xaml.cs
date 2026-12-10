using System.Windows;
using FoodPOS.App.Utilidades;

namespace FoodPOS.App.Vistas;

/// <summary>Ventanita reutilizable para pedir una cantidad y una nota (entradas, ajustes, retiros de caja...).</summary>
public partial class VentanaCantidad : Window
{
    public decimal Cantidad { get; private set; }
    public string? Nota { get; private set; }
    private readonly bool _permitirCero;
    private readonly bool _notaObligatoria;

    public VentanaCantidad(string titulo, string descripcion, string etiquetaCantidad, bool permitirCero = false,
        string? etiquetaNota = null, bool notaObligatoria = false)
    {
        InitializeComponent();
        Title = titulo;
        TxtTitulo.Text = titulo;
        TxtDescripcion.Text = descripcion;
        TxtEtiquetaCantidad.Text = etiquetaCantidad;
        if (etiquetaNota is not null) TxtEtiquetaNota.Text = etiquetaNota;
        _permitirCero = permitirCero;
        _notaObligatoria = notaObligatoria;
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
        if (_notaObligatoria && string.IsNullOrWhiteSpace(TxtNota.Text))
        {
            TxtError.Text = "Escribe el motivo.";
            TxtNota.Focus();
            return;
        }
        Cantidad = cantidad;
        Nota = string.IsNullOrWhiteSpace(TxtNota.Text) ? null : TxtNota.Text.Trim();
        DialogResult = true;
    }
}
