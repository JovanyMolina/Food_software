using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>
/// Cobro con una forma de pago o combinado. Con tarjeta se pide crédito o débito y la terminación
/// (nunca el número completo). Solo el efectivo puede pasarse del total (se da cambio);
/// la tarjeta y la transferencia se cobran exactas.
/// </summary>
public partial class VentanaCobro : Window
{
    private sealed class RenglonPago(FormaPago forma, TextBox monto)
    {
        public FormaPago Forma { get; } = forma;
        public TextBox Monto { get; } = monto;
        /// <summary>true = su monto es "lo que falta" y se recalcula solo, hasta que el cajero lo escriba.</summary>
        public bool Automatico { get; set; }
        public TextBox? Referencia { get; set; }
        public TipoTarjeta? Tipo { get; set; }
        public TextBlock? Indicacion { get; set; }
        /// <summary>Tarjeta en el celular o reloj (Apple Pay, Google Pay).</summary>
        public CheckBox? ConCelular { get; set; }
        /// <summary>Transferencia: "ya vi el dinero en la cuenta".</summary>
        public CheckBox? Confirmado { get; set; }
        public TextBlock? DatosCuenta { get; set; }
    }

    private readonly ServicioPedidos _pedidos = App.Servicios.GetRequiredService<ServicioPedidos>();
    private readonly Pedido _pedido;
    private readonly int _sesionCajaId;
    private readonly decimal _subtotal;
    private readonly List<RenglonPago> _pagos = new();
    private bool _ajustando;
    private DatosNegocio? _negocio; // cuenta bancaria para transferencias

    public ResultadoCobro? Resultado { get; private set; }
    public bool PagoConTarjeta { get; private set; }
    public bool PagoConTransferencia { get; private set; }

    public VentanaCobro(Pedido pedido, int sesionCajaId)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        Height = Math.Min(860, SystemParameters.WorkArea.Height); // en pantallas chicas no se sale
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
        Loaded += async (_, _) =>
        {
            _pagos[0].Monto.Focus();
            try
            {
                _negocio = await App.Servicios.GetRequiredService<ServicioConfiguracion>().ObtenerNegocioAsync();
                Recalcular();
            }
            catch (Exception error)
            {
                Avisos.Error(TxtError, error); // se puede cobrar aunque no se vean los datos del banco
            }
        };
    }

    // ----- Cálculos -----

    private decimal Leer(TextBox caja) => Numeros.IntentarLeerDecimal(caja.Text, out var valor) && valor > 0 ? valor : 0;

    private decimal Total => _subtotal - Math.Min(Leer(TxtDescuento), _subtotal) + Leer(TxtPropina);

    private void Recalcular()
    {
        if (TxtTotal is null || CajaResultado is null) return; // todavía cargando la ventana
        var total = Total;
        var automatico = _pagos.LastOrDefault(p => p.Automatico);
        if (automatico is not null)
        {
            var falta = total - _pagos.Where(p => p != automatico).Sum(p => Leer(p.Monto));
            _ajustando = true;
            automatico.Monto.Text = Math.Max(0, falta).ToString("0.##");
            _ajustando = false;
        }
        foreach (var pago in _pagos.Where(p => p.Forma == FormaPago.Transferencia)) MostrarTransferencia(pago);
        foreach (var pago in _pagos.Where(p => p.Indicacion is not null))
            pago.Indicacion!.Text = $"Cobra {Numeros.Dinero(Leer(pago.Monto))} en la terminal y espera a que diga APROBADA." +
                (pago.ConCelular?.IsChecked == true ? " Copia los dígitos del voucher: con celular o reloj no son los de la tarjeta física." : "");
        // En combinado se escribe cuánto da en efectivo; sin estos botones caben los renglones de pago.
        PanelEfectivoRapido.Visibility = !Combinado && _pagos.Any(p => p.Forma == FormaPago.Efectivo) ? Visibility.Visible : Visibility.Collapsed;

        var recibido = _pagos.Sum(p => Leer(p.Monto));
        TxtTotal.Text = Numeros.Dinero(total);
        TxtRecibido.Text = Numeros.Dinero(recibido);

        var sinEfectivo = _pagos.Where(p => p.Forma != FormaPago.Efectivo).Sum(p => Leer(p.Monto));
        if (sinEfectivo > total)
        {
            // Con tarjeta o transferencia no se da cambio.
            TxtEtiquetaResultado.Text = "SE PASA";
            TxtResultado.Text = Numeros.Dinero(sinEfectivo - total);
            CajaResultado.Background = (Brush)FindResource("Alerta");
        }
        else if (recibido == total && sinEfectivo == total)
        {
            TxtEtiquetaResultado.Text = "COMPLETO";
            TxtResultado.Text = Numeros.Dinero(total);
            CajaResultado.Background = (Brush)FindResource("Exito");
        }
        else if (recibido < total)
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

    private bool Combinado => OpcionCombinado.IsChecked == true;

    /// <summary>Al elegir cómo paga se dejan solo los campos de esa forma, con el total ya puesto.</summary>
    private void ComoPaga_Cambio(object opcion, RoutedEventArgs evento)
    {
        if (PanelPagos is null) return; // todavía cargando la ventana
        TxtError.Text = "";
        _pagos.Clear();
        PanelPagos.Children.Clear();
        PanelAgregar.Visibility = Combinado ? Visibility.Visible : Visibility.Collapsed;

        if (OpcionTarjeta.IsChecked == true) AgregarPago(FormaPago.Tarjeta);
        else if (OpcionTransferencia.IsChecked == true) AgregarPago(FormaPago.Transferencia);
        else
        {
            var efectivo = AgregarPago(FormaPago.Efectivo);
            if (Combinado) AgregarPago(FormaPago.Tarjeta);
            Dispatcher.BeginInvoke(() => efectivo.Focus());
        }
        Recalcular();
    }

    private void AgregarEfectivo_Click(object boton, RoutedEventArgs evento) => AgregarPago(FormaPago.Efectivo).Focus();
    private void AgregarTarjeta_Click(object boton, RoutedEventArgs evento) => AgregarOtroPago(FormaPago.Tarjeta);
    private void AgregarTransferencia_Click(object boton, RoutedEventArgs evento) => AgregarOtroPago(FormaPago.Transferencia);

    /// <summary>El renglón nuevo toma lo que falta; los demás se quedan con el monto que ya tenían.</summary>
    private void AgregarOtroPago(FormaPago forma)
    {
        foreach (var pago in _pagos) pago.Automatico = false;
        var monto = AgregarPago(forma);
        Recalcular();
        monto.Focus();
        monto.SelectAll();
    }

    private TextBox AgregarPago(FormaPago forma)
    {
        var nombre = forma switch { FormaPago.Tarjeta => "Tarjeta", FormaPago.Transferencia => "Transferencia", _ => "Efectivo" };
        var contenido = new StackPanel();
        var fila = new Border
        {
            BorderBrush = (Brush)FindResource("Borde"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8, 14, 12), Margin = new Thickness(0, 0, 0, 10), Child = contenido,
        };
        var renglon = new RenglonPago(forma, Campo("Monto " + nombre, 18)) { Automatico = forma != FormaPago.Efectivo };

        // Primer renglón: nombre, monto y quitar.
        var cabeza = new DockPanel();
        if (Combinado)
        {
            var quitar = new Button { Content = "✕", Style = (Style)FindResource("BotonClaro"), Margin = new Thickness(8, 0, 0, 0), MinWidth = 36 };
            System.Windows.Automation.AutomationProperties.SetName(quitar, "Quitar " + nombre);
            quitar.Click += (_, _) =>
            {
                _pagos.Remove(renglon);
                PanelPagos.Children.Remove(fila);
                Recalcular();
            };
            DockPanel.SetDock(quitar, Dock.Right);
            cabeza.Children.Add(quitar);
        }
        renglon.Monto.Width = 150;
        // Con una sola forma de pago el monto siempre es el total: no hay nada que escribir.
        renglon.Monto.IsReadOnly = forma != FormaPago.Efectivo && !Combinado;
        renglon.Monto.TextChanged += (_, _) =>
        {
            if (_ajustando) return;
            TxtError.Text = "";
            renglon.Automatico = false; // lo escribió el cajero: ya no se cambia solo
            Recalcular();
        };
        DockPanel.SetDock(renglon.Monto, Dock.Right);
        cabeza.Children.Add(renglon.Monto);
        cabeza.Children.Add(new TextBlock
        {
            Text = nombre, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("TextoOscuro"),
        });
        contenido.Children.Add(cabeza);

        if (forma == FormaPago.Tarjeta) AgregarCamposTarjeta(renglon, contenido);
        else if (forma == FormaPago.Transferencia) AgregarCamposTransferencia(renglon, contenido);

        _pagos.Add(renglon);
        PanelPagos.Children.Add(fila);
        return renglon.Monto;
    }

    private void AgregarCamposTarjeta(RenglonPago renglon, StackPanel contenido)
    {
        contenido.Children.Add(renglon.Indicacion = Ayuda(""));

        var campos = new Grid();
        campos.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        campos.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });

        var tipos = new StackPanel();
        tipos.Children.Add(Etiqueta("Tipo de tarjeta"));
        var botones = new StackPanel { Orientation = Orientation.Horizontal };
        var grupo = Guid.NewGuid().ToString(); // cada tarjeta elige su tipo por separado
        foreach (var (tipo, texto) in new[] { (TipoTarjeta.Credito, "Crédito"), (TipoTarjeta.Debito, "Débito") })
        {
            var boton = new RadioButton { Content = texto, GroupName = grupo, Style = (Style)FindResource("Pestana") };
            boton.Checked += (_, _) =>
            {
                renglon.Tipo = tipo;
                TxtError.Text = "";
                renglon.Referencia!.Focus();
            };
            botones.Children.Add(boton);
        }
        tipos.Children.Add(botones);
        campos.Children.Add(tipos);

        var terminacion = new StackPanel();
        renglon.Referencia = Campo("Terminación de la tarjeta", 18);
        renglon.Referencia.MaxLength = 4;
        renglon.Referencia.TextChanged += (_, _) => TxtError.Text = "";
        renglon.Referencia.PreviewTextInput += (_, evento) => evento.Handled = !evento.Text.All(char.IsAsciiDigit);
        terminacion.Children.Add(Etiqueta("3 o 4 dígitos (voucher)"));
        terminacion.Children.Add(renglon.Referencia);
        Grid.SetColumn(terminacion, 1);
        campos.Children.Add(terminacion);
        contenido.Children.Add(campos);

        renglon.ConCelular = new CheckBox { Content = "Pagó con celular o reloj", Style = (Style)FindResource("Casilla") };
        renglon.ConCelular.Checked += (_, _) => Recalcular(); // cambia la indicación
        renglon.ConCelular.Unchecked += (_, _) => Recalcular();
        contenido.Children.Add(renglon.ConCelular);
    }

    private void AgregarCamposTransferencia(RenglonPago renglon, StackPanel contenido)
    {
        renglon.DatosCuenta = new TextBlock { FontSize = 15, Foreground = (Brush)FindResource("TextoOscuro"), TextWrapping = TextWrapping.Wrap };
        contenido.Children.Add(new Border
        {
            Background = (Brush)FindResource("FondoClaro"), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 8, 0, 0), Child = renglon.DatosCuenta,
        });
        renglon.Referencia = Campo("Referencia Transferencia", 15);
        renglon.Referencia.MaxLength = 60;
        renglon.Referencia.TextChanged += (_, _) => TxtError.Text = "";
        contenido.Children.Add(Etiqueta("Quién transfiere o folio del comprobante"));
        contenido.Children.Add(renglon.Referencia);
        renglon.Confirmado = new CheckBox { Style = (Style)FindResource("Casilla"), FontWeight = FontWeights.SemiBold };
        System.Windows.Automation.AutomationProperties.SetName(renglon.Confirmado, "Dinero visto en la cuenta");
        renglon.Confirmado.Checked += (_, _) => TxtError.Text = "";
        contenido.Children.Add(renglon.Confirmado);
        contenido.Children.Add(Ayuda("Revísalo en el banco. No basta la captura de pantalla del cliente."));
    }

    private void MostrarTransferencia(RenglonPago pago)
    {
        var monto = Numeros.Dinero(Leer(pago.Monto));
        var texto = $"Ya vi {monto} en la cuenta del negocio";
        if (!Equals(pago.Confirmado!.Content, texto))
        {
            // Cambió el monto (por ejemplo, agregaron propina): hay que volver a confirmarlo.
            pago.Confirmado.Content = texto;
            pago.Confirmado.IsChecked = false;
        }
        pago.DatosCuenta!.Text = _negocio is null ? "" : _negocio.Clabe is null
            ? "Falta registrar la cuenta del negocio. Un administrador la captura en Administración → Impresoras y ticket."
            : $"{(_negocio.Banco is null ? "" : _negocio.Banco + " · ")}{_negocio.TitularCuenta}\nCLABE {_negocio.ClabeLegible()}\nConcepto: Pedido {_pedido.Folio}";
    }

    private TextBox Campo(string nombre, double tamano)
    {
        var campo = new TextBox { Style = (Style)FindResource("CampoTexto"), FontSize = tamano };
        System.Windows.Automation.AutomationProperties.SetName(campo, nombre);
        return campo;
    }

    private TextBlock Etiqueta(string texto) => new() { Text = texto, Style = (Style)FindResource("Etiqueta") };

    private TextBlock Ayuda(string texto) => new()
    {
        Text = texto, FontSize = 13, Foreground = (Brush)FindResource("TextoGris"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
    };

    private Button BotonRapido(string texto, decimal? billete)
    {
        var boton = new Button { Content = texto, Style = (Style)FindResource("BotonClaro"), Margin = new Thickness(0, 0, 8, 8) };
        boton.Click += (_, _) =>
        {
            // Pone el monto en el renglón de efectivo (lo crea si no hay).
            var efectivo = _pagos.FirstOrDefault(p => p.Forma == FormaPago.Efectivo)?.Monto ?? AgregarPago(FormaPago.Efectivo);
            var otros = _pagos.Where(p => p.Forma != FormaPago.Efectivo && !p.Automatico).Sum(p => Leer(p.Monto));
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
            if (monto == 0) continue;
            if (pago.Forma == FormaPago.Tarjeta && pago.Tipo is null)
            {
                TxtError.Text = "Elige si la tarjeta es de crédito o débito.";
                return;
            }
            if (pago.Forma == FormaPago.Tarjeta && pago.Referencia!.Text.Trim().Length is not (3 or 4))
            {
                TxtError.Text = "Escribe los últimos 3 o 4 dígitos que vienen en el voucher.";
                pago.Referencia.Focus();
                return;
            }
            if (pago.Forma == FormaPago.Transferencia && string.IsNullOrWhiteSpace(pago.Referencia!.Text))
            {
                TxtError.Text = "Escribe quién transfiere o el folio del comprobante.";
                pago.Referencia.Focus();
                return;
            }
            if (pago.Forma == FormaPago.Transferencia && pago.Confirmado!.IsChecked != true)
            {
                TxtError.Text = "Revisa en el banco que llegó el dinero y marca la casilla.";
                return;
            }
            pagos.Add(new PagoCapturado(pago.Forma, monto, pago.Referencia?.Text, pago.Tipo, pago.Confirmado?.IsChecked == true,
                pago.ConCelular?.IsChecked == true));
        }

        BtnCobrar.IsEnabled = false;
        try
        {
            PagoConTarjeta = pagos.Any(p => p.FormaPago == FormaPago.Tarjeta);
            PagoConTransferencia = pagos.Any(p => p.FormaPago == FormaPago.Transferencia);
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
