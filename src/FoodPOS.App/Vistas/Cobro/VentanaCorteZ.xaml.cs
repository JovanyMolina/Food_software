using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Cobro;

/// <summary>
/// Arqueo "a ciegas": el cajero cuenta sin ver cuánto debería haber.
/// Así el conteo es honesto y la diferencia (sobrante o faltante) se calcula al cerrar.
/// </summary>
public partial class VentanaCorteZ : Window
{
    private readonly ServicioCaja _servicioCaja = App.Servicios.GetRequiredService<ServicioCaja>();
    private readonly int _sesionId;
    private readonly List<(decimal denominacion, TextBox piezas, TextBlock importe)> _renglones = new();

    /// <summary>El reporte final, si la caja se cerró.</summary>
    public ReporteCorte? Resultado { get; private set; }

    public VentanaCorteZ(int sesionId, string nombreCaja)
    {
        InitializeComponent();
        _sesionId = sesionId;
        TxtTitulo.Text = $"Corte Z · {nombreCaja}";
        Owner = Application.Current.MainWindow;
        Height = Math.Min(820, SystemParameters.WorkArea.Height); // en pantallas chicas no se sale
        TxtVouchers.TextChanged += (_, _) => TxtError.Text = "";
        CrearRenglones();
        Loaded += (_, _) => _renglones[0].piezas.Focus();
    }

    private void CrearRenglones()
    {
        foreach (var denominacion in ServicioCaja.Denominaciones)
        {
            var fila = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });

            var etiqueta = new TextBlock
            {
                Text = NombreDenominacion(denominacion),
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("TextoOscuro"),
            };
            var piezas = new TextBox { Style = (Style)FindResource("CampoTexto"), Text = "" };
            var importe = new TextBlock
            {
                Text = "$0.00",
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (System.Windows.Media.Brush)FindResource("TextoGris"),
            };
            piezas.TextChanged += (_, _) => Recalcular();
            // Al presionar Enter pasa al siguiente renglón, como en una calculadora.
            piezas.KeyDown += (_, evento) =>
            {
                if (evento.Key == System.Windows.Input.Key.Enter)
                    piezas.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            };

            Grid.SetColumn(piezas, 1);
            Grid.SetColumn(importe, 2);
            fila.Children.Add(etiqueta);
            fila.Children.Add(piezas);
            fila.Children.Add(importe);
            PanelDenominaciones.Children.Add(fila);
            _renglones.Add((denominacion, piezas, importe));
        }
    }

    private static string NombreDenominacion(decimal valor) => valor switch
    {
        >= 50 => $"Billete de ${valor:0}",
        20 => "$20 (billete y moneda)",
        >= 1 => $"Moneda de ${valor:0}",
        _ => "Moneda de 50 centavos",
    };

    /// <summary>Lee las piezas capturadas. Devuelve null si alguna no es un número entero válido.</summary>
    private List<LineaArqueo>? LeerArqueo()
    {
        var lineas = new List<LineaArqueo>();
        foreach (var (denominacion, piezas, _) in _renglones)
        {
            if (string.IsNullOrWhiteSpace(piezas.Text)) continue;
            if (!int.TryParse(piezas.Text.Trim(), out var cantidad) || cantidad < 0) return null;
            lineas.Add(new LineaArqueo(denominacion, cantidad));
        }
        return lineas;
    }

    private void Recalcular()
    {
        decimal total = 0;
        foreach (var (denominacion, piezas, importe) in _renglones)
        {
            var valido = int.TryParse(piezas.Text.Trim(), out var cantidad) && cantidad >= 0;
            var subtotal = valido ? denominacion * cantidad : 0;
            importe.Text = string.IsNullOrWhiteSpace(piezas.Text) ? "$0.00" : valido ? Numeros.Dinero(subtotal) : "¿?";
            total += subtotal;
        }
        TxtTotalContado.Text = Numeros.Dinero(total);
    }

    private async void Cerrar_Click(object boton, RoutedEventArgs evento)
    {
        var arqueo = LeerArqueo();
        if (arqueo is null)
        {
            TxtError.Text = "Las piezas deben ser números enteros (0, 1, 2...).";
            return;
        }

        // Obligatorio aunque sea 0: así no se olvida, y no se le dice al cajero si hubo o no ventas con tarjeta.
        if (!Numeros.IntentarLeerDecimal(TxtVouchers.Text, out var vouchers) || vouchers < 0)
        {
            TxtError.Text = "Escribe la suma de los vouchers de tarjeta (0 si no hubo).";
            TxtVouchers.Focus();
            return;
        }

        var confirmacion = MessageBox.Show(
            $"Efectivo contado: {TxtTotalContado.Text}\nVouchers de tarjeta: {Numeros.Dinero(vouchers)}\n\n¿Cerrar la caja? Después del Corte Z ya no se pueden registrar movimientos en este turno.",
            "Confirmar Corte Z", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirmacion != MessageBoxResult.Yes) return;

        BtnCerrar.IsEnabled = false;
        try
        {
            Resultado = await _servicioCaja.CerrarSesionAsync(_sesionId, arqueo, Sesion.Usuario!.Id, TxtObservaciones.Text, Sesion.Terminal.Id, vouchers);
            DialogResult = true;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
            BtnCerrar.IsEnabled = true;
        }
    }
}
