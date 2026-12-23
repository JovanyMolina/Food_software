using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Ventas;

/// <summary>
/// El salón: mesas en mosaico y los pedidos para llevar / domicilio.
/// Se refresca solo cada 10 segundos para ver lo que hacen las otras PCs.
/// </summary>
public partial class VistaVentas : UserControl
{
    private readonly ServicioPedidos _pedidos = App.Servicios.GetRequiredService<ServicioPedidos>();
    private readonly ServicioMesas _mesas = App.Servicios.GetRequiredService<ServicioMesas>();
    private readonly DispatcherTimer _temporizador = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool _abriendo;

    public VistaVentas()
    {
        InitializeComponent();
        _temporizador.Tick += async (_, _) => await CargarAsync(silencioso: true);
        Loaded += async (_, _) =>
        {
            await CargarAsync();
            _temporizador.Start();
        };
        Unloaded += (_, _) => _temporizador.Stop();
    }

    private async Task CargarAsync(bool silencioso = false)
    {
        try
        {
            var mesas = await _mesas.ObtenerMesasAsync();
            var abiertos = await _pedidos.ObtenerPedidosAbiertosAsync();
            var porMesa = abiertos.Where(p => p.MesaId is not null).ToDictionary(p => p.MesaId!.Value);

            PanelMesas.Children.Clear();
            TxtSinMesas.Visibility = mesas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            // Primero las zonas con nombre; las mesas sin zona al final.
            foreach (var zona in mesas.GroupBy(m => m.Zona ?? "").OrderBy(z => z.Key.Length == 0).ThenBy(z => z.Key))
            {
                var titulo = zona.Key.Length == 0 ? (mesas.Any(m => m.Zona is not null) ? "Sin zona" : "Mesas") : zona.Key;
                PanelMesas.Children.Add(new TextBlock { Text = titulo, Style = (Style)FindResource("Subtitulo") });
                var mosaico = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                foreach (var mesa in zona)
                    mosaico.Children.Add(CrearMosaicoMesa(mesa, porMesa.GetValueOrDefault(mesa.Id)));
                PanelMesas.Children.Add(mosaico);
            }

            PanelOtrosPedidos.Children.Clear();
            var otros = abiertos.Where(p => p.MesaId is null).ToList();
            foreach (var pedido in otros) PanelOtrosPedidos.Children.Add(CrearMosaicoPedido(pedido));
            TxtSinOtros.Visibility = otros.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (!silencioso) Avisos.Limpiar(TxtMensaje);
        }
        catch (Exception error)
        {
            if (!silencioso) Avisos.Error(TxtMensaje, error);
        }
    }

    // ----- Mosaicos -----

    private Button CrearMosaicoMesa(Mesa mesa, ResumenPedido? pedido)
    {
        var contenido = new StackPanel();
        contenido.Children.Add(new TextBlock { Text = mesa.Nombre, FontSize = 18, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (pedido is null)
        {
            contenido.Children.Add(new TextBlock { Text = "Libre", FontSize = 13, Opacity = 0.7 });
        }
        else
        {
            contenido.Children.Add(new TextBlock { Text = Numeros.Dinero(pedido.Total), FontSize = 16, FontWeight = FontWeights.SemiBold });
            contenido.Children.Add(new TextBlock { Text = $"{pedido.Mesero} · {Tiempo(pedido.FechaApertura)}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            if (pedido.PorEnviar > 0)
                contenido.Children.Add(new TextBlock { Text = $"● {pedido.PorEnviar} sin enviar", FontSize = 12, FontWeight = FontWeights.SemiBold });
            if (mesa.Estado == EstadoMesa.PorCobrar)
                contenido.Children.Add(new TextBlock { Text = "● Pide la cuenta", FontSize = 12, FontWeight = FontWeights.SemiBold });
        }

        var boton = Mosaico(contenido, ocupado: pedido is not null);
        if (pedido is not null && mesa.Estado == EstadoMesa.PorCobrar)
        {
            boton.Background = (Brush)FindResource("Exito");
            boton.BorderBrush = (Brush)FindResource("Exito");
        }
        boton.Name = "Mesa_" + mesa.Id;
        AutomatizacionNombre(boton, Mesa.NombreCompleto(mesa.Nombre));
        boton.Click += async (_, _) =>
        {
            if (pedido is not null) AbrirPedido(pedido.Id);
            else await AbrirMesaLibreAsync(mesa);
        };
        return boton;
    }

    private Button CrearMosaicoPedido(ResumenPedido pedido)
    {
        var contenido = new StackPanel();
        var tipo = pedido.Tipo == TipoPedido.Domicilio ? "Domicilio" : "Para llevar";
        contenido.Children.Add(new TextBlock { Text = $"{tipo} #{pedido.Folio}", FontSize = 15, FontWeight = FontWeights.Bold });
        contenido.Children.Add(new TextBlock { Text = pedido.Cliente ?? "(sin nombre)", FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        contenido.Children.Add(new TextBlock { Text = Numeros.Dinero(pedido.Total), FontSize = 16, FontWeight = FontWeights.SemiBold });
        contenido.Children.Add(new TextBlock { Text = Tiempo(pedido.FechaApertura), FontSize = 12 });

        var boton = Mosaico(contenido, ocupado: true);
        AutomatizacionNombre(boton, $"Pedido {pedido.Folio}");
        boton.Click += (_, _) => AbrirPedido(pedido.Id);
        return boton;
    }

    private Button Mosaico(StackPanel contenido, bool ocupado)
    {
        contenido.HorizontalAlignment = HorizontalAlignment.Left;
        contenido.Width = 128;
        var boton = new Button
        {
            Style = (Style)FindResource("BotonClaro"),
            Content = contenido,
            Width = 156,
            Height = 108,
            Margin = new Thickness(0, 0, 10, 10),
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        if (ocupado)
        {
            boton.Background = (Brush)FindResource("Acento");
            boton.BorderBrush = (Brush)FindResource("Acento");
            boton.Foreground = Brushes.White;
        }
        return boton;
    }

    private static void AutomatizacionNombre(Button boton, string nombre) =>
        System.Windows.Automation.AutomationProperties.SetName(boton, nombre);

    private static string Tiempo(DateTime fechaUtc)
    {
        var minutos = (int)(DateTime.UtcNow - fechaUtc).TotalMinutes;
        return minutos < 1 ? "recién abierto" : minutos < 60 ? $"{minutos} min" : $"{minutos / 60} h {minutos % 60} min";
    }

    // ----- Acciones -----

    private static void AbrirPedido(int pedidoId) => VentanaPrincipal.Actual?.MostrarContenido(new VistaPedido(pedidoId));

    private async Task AbrirMesaLibreAsync(Mesa mesa)
    {
        if (_abriendo) return;
        _abriendo = true;
        try
        {
            var pedido = await _pedidos.AbrirPedidoAsync(new DatosPedidoNuevo(TipoPedido.Mesa, mesa.Id), Sesion.Usuario!.Id, Sesion.Terminal.Id);
            AbrirPedido(pedido.Id);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
            await CargarAsync(silencioso: true);
        }
        finally
        {
            _abriendo = false;
        }
    }

    private async void ParaLlevar_Click(object boton, RoutedEventArgs evento) => await NuevoPedidoSinMesaAsync(TipoPedido.ParaLlevar);

    private async void Domicilio_Click(object boton, RoutedEventArgs evento) => await NuevoPedidoSinMesaAsync(TipoPedido.Domicilio);

    private async Task NuevoPedidoSinMesaAsync(TipoPedido tipo)
    {
        var ventana = new VentanaCliente(tipo);
        if (ventana.ShowDialog() != true) return;
        try
        {
            var pedido = await _pedidos.AbrirPedidoAsync(
                new DatosPedidoNuevo(tipo, null, ventana.NombreCliente, ventana.Telefono, ventana.Direccion),
                Sesion.Usuario!.Id, Sesion.Terminal.Id);
            AbrirPedido(pedido.Id);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void Actualizar_Click(object boton, RoutedEventArgs evento) => await CargarAsync();
}
