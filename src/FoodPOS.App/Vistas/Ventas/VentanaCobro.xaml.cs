using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>
/// Cobro con pagos mixtos. Solo el efectivo puede pasarse del total (se da cambio);
/// la tarjeta y la transferencia se cobran exactas.
/// </summary>
public partial class VentanaCobro : Window
{
    private sealed record RenglonPago(FormaPago Forma, TextBox Monto, TextBox? Referencia, UIElement Fila);

    private readonly ServicioPedidos _pedidos = App.Servicios.GetRequiredService<ServicioPedidos>();
    private readonly Pedido _pedido;
    private readonly int _sesionCajaId;
    private readonly decimal _subtotal;
    private readonly List<RenglonPago> _pagos = new();

    public ResultadoCobro? Resultado { get; private set; }

    public VentanaCobro(Pedido pedido, int sesionCajaId)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _pedido = pedido;
        _sesionCajaId = sesionCajaId;
        _subtotal = pedido.Detalles.Where(d => d.Estado != EstadoDetalle.Cancelado).Sum(ServicioPedidos.Importe);

        TxtTitulo.Text = $"Cobrar pedido #{pedido.Folio}";
        TxtSubtotal.Text = Numeros.Dinero(_subtotal);

        PanelRapidos.Children.Add(BotonRapido("Exacto", null));
        foreach (var billete in new decimal[] { 50, 100, 200, 500, 1000 })
            PanelRapidos.Children.Add(BotonRapido(Numeros.Dinero(billete), billete));

        AgregarPago(FormaPago.Efectivo);
        Recalcular();
        Loaded += (_, _) => _pagos[0].Monto.Focus();
    }

    // ----- Cálculos -----

    private decimal Leer(TextBox caja) => Numeros.IntentarLeerDecimal(caja.Text, out var valor) && valor > 0 ? valor : 0;

    private decimal Total => _subtotal - Math.Min(Leer(TxtDescuento), _subtotal) + Leer(TxtPropina);

    private void Recalcular()
    {
        if (TxtTotal is null || CajaResultado is null) return; // todavía cargando la ventana
        var total = Total;
        var recibido = _pagos.Sum(p => Leer(p.Monto));
        TxtTotal.Text = Numeros.Dinero(total);
        TxtRecibido.Text = Numeros.Dinero(recibido);

        if (recibido < total)
        {
            TxtEtiquetaResultado.Text = "FALTA";
            TxtResultado.Text = Numeros.Dinero(total - recibido);
            CajaResultado.Background = (Brush)FindResource("Alerta");
        }
        else
        {
            TxtEtiquetaResultado.Text = "CAMBIO";
            TxtResultado.Text = Numeros.Dinero(recibido - total);
            CajaResultado.Background = (Brush)FindResource("Exito");
        }
    }

    private void Monto_Cambio(object caja, TextChangedEventArgs evento) => Recalcular();

    // ----- Formas de pago -----

    private void AgregarEfectivo_Click(object boton, RoutedEventArgs evento) => AgregarPago(FormaPago.Efectivo).Focus();
    private void AgregarTarjeta_Click(object boton, RoutedEventArgs evento) => AgregarPagoConResto(FormaPago.Tarjeta);
    private void AgregarTransferencia_Click(object boton, RoutedEventArgs evento) => AgregarPagoConResto(FormaPago.Transferencia);

    /// <summary>Tarjeta o transferencia: se propone lo que falta por pagar.</summary>
    private void AgregarPagoConResto(FormaPago forma)
    {
        var falta = Total - _pagos.Sum(p => Leer(p.Monto));
        var monto = AgregarPago(forma);
        if (falta > 0) monto.Text = falta.ToString("0.##");
        monto.Focus();
        monto.SelectAll();
    }

    private TextBox AgregarPago(FormaPago forma)
    {
        var fila = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fila.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var nombre = forma switch { FormaPago.Tarjeta => "Tarjeta", FormaPago.Transferencia => "Transferencia", _ => "Efectivo" };
        fila.Children.Add(new TextBlock
        {
            Text = nombre, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("TextoOscuro"),
        });

        var monto = new TextBox { Style = (Style)FindResource("CampoTexto"), FontSize = 18, Margin = new Thickness(0, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(monto, "Monto " + nombre);
        monto.TextChanged += (_, _) => Recalcular();
        Grid.SetColumn(monto, 1);
        fila.Children.Add(monto);

        TextBox? referencia = null;
        if (forma != FormaPago.Efectivo)
        {
            referencia = new TextBox { Style = (Style)FindResource("CampoTexto"), MaxLength = 60, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Referencia o últimos 4 dígitos (opcional)" };
            System.Windows.Automation.AutomationProperties.SetName(referencia, "Referencia " + nombre);
            Grid.SetColumn(referencia, 2);
            fila.Children.Add(referencia);
        }

        var quitar = new Button { Content = "✕", Style = (Style)FindResource("BotonClaro"), Margin = new Thickness(0), MinWidth = 36 };
        Grid.SetColumn(quitar, 3);
        fila.Children.Add(quitar);

        var renglon = new RenglonPago(forma, monto, referencia, fila);
        quitar.Click += (_, _) =>
        {
            _pagos.Remove(renglon);
            PanelPagos.Children.Remove(fila);
            Recalcular();
        };
        _pagos.Add(renglon);
        PanelPagos.Children.Add(fila);
        return monto;
    }

    private Button BotonRapido(string texto, decimal? billete)
    {
        var boton = new Button { Content = texto, Style = (Style)FindResource("BotonClaro"), Margin = new Thickness(0, 0, 8, 8) };
        boton.Click += (_, _) =>
        {
            // Pone el monto en el renglón de efectivo (lo crea si no hay).
            var efectivo = _pagos.FirstOrDefault(p => p.Forma == FormaPago.Efectivo)?.Monto ?? AgregarPago(FormaPago.Efectivo);
            var otros = _pagos.Where(p => p.Forma != FormaPago.Efectivo).Sum(p => Leer(p.Monto));
            var monto = billete ?? Math.Max(0, Total - otros);
            efectivo.Text = monto.ToString("0.##");
        };
        return boton;
    }

    // ----- Cobrar -----

    private async void Cobrar_Click(object boton, RoutedEventArgs evento)
    {
        TxtError.Text = "";
        if (!Numeros.IntentarLeerDecimal(string.IsNullOrWhiteSpace(TxtDescuento.Text) ? "0" : TxtDescuento.Text, out var descuento) || descuento < 0 ||
            !Numeros.IntentarLeerDecimal(string.IsNullOrWhiteSpace(TxtPropina.Text) ? "0" : TxtPropina.Text, out var propina) || propina < 0)
        {
            TxtError.Text = "Revisa el descuento y la propina: deben ser números iguales o mayores a cero.";
            return;
        }

        var pagos = new List<PagoCapturado>();
        foreach (var pago in _pagos)
        {
            if (string.IsNullOrWhiteSpace(pago.Monto.Text)) continue;
            if (!Numeros.IntentarLeerDecimal(pago.Monto.Text, out var monto) || monto < 0)
            {
                TxtError.Text = "Hay un monto de pago que no es un número válido.";
                pago.Monto.Focus();
                return;
            }
            if (monto > 0) pagos.Add(new PagoCapturado(pago.Forma, monto, pago.Referencia?.Text));
        }

        BtnCobrar.IsEnabled = false;
        try
        {
            Resultado = await _pedidos.CobrarAsync(_pedido.Id, _sesionCajaId, descuento, propina, pagos, Sesion.Usuario!.Id, Sesion.Terminal.Id);
            DialogResult = true;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
            BtnCobrar.IsEnabled = true;
        }
    }
}
