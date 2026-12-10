using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Domain.Entidades;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>Cantidad, extras y nota de un producto antes de agregarlo al pedido.</summary>
public partial class VentanaProducto : Window
{
    private readonly List<(CheckBox casilla, Modificador extra)> _extras = new();

    public decimal Cantidad { get; private set; }
    public List<int> ModificadoresElegidos { get; } = new();
    public string? Notas { get; private set; }

    public VentanaProducto(Producto producto)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        TxtNombre.Text = producto.Nombre;
        TxtPrecio.Text = Numeros.Dinero(producto.Precio);

        foreach (var extra in producto.Modificadores)
        {
            var casilla = new CheckBox
            {
                Content = extra.PrecioExtra > 0 ? $"{extra.Nombre}  (+{Numeros.Dinero(extra.PrecioExtra)})" : extra.Nombre,
                Style = (Style)FindResource("Casilla"),
                Margin = new Thickness(0, 6, 0, 0),
                FontSize = 15,
            };
            _extras.Add((casilla, extra));
            PanelExtras.Children.Add(casilla);
        }
        if (_extras.Count == 0) TxtEtiquetaExtras.Visibility = Visibility.Collapsed;

        Loaded += (_, _) => { TxtCantidad.Focus(); TxtCantidad.SelectAll(); };
    }

    private void Menos_Click(object boton, RoutedEventArgs evento) => Sumar(-1);
    private void Mas_Click(object boton, RoutedEventArgs evento) => Sumar(1);

    private void Sumar(decimal cuanto)
    {
        Numeros.IntentarLeerDecimal(TxtCantidad.Text, out var actual);
        TxtCantidad.Text = Numeros.Cantidad(Math.Max(1, actual + cuanto));
    }

    private void Aceptar_Click(object boton, RoutedEventArgs evento)
    {
        if (!Numeros.IntentarLeerDecimal(TxtCantidad.Text, out var cantidad) || cantidad <= 0)
        {
            TxtError.Text = "La cantidad debe ser mayor a cero.";
            return;
        }
        Cantidad = cantidad;
        ModificadoresElegidos.AddRange(_extras.Where(e => e.casilla.IsChecked == true).Select(e => e.extra.Id));
        Notas = string.IsNullOrWhiteSpace(TxtNotas.Text) ? null : TxtNotas.Text.Trim();
        DialogResult = true;
    }
}
