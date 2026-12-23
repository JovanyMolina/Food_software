using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FoodPOS.App.Vistas.Administracion;
using FoodPOS.App.Vistas.Cobro;
using FoodPOS.App.Vistas.Ventas;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas;

public partial class VentanaPrincipal : Window
{
    private readonly ServicioInventario _inventario = App.Servicios.GetRequiredService<ServicioInventario>();
    private readonly ServicioPedidos _pedidos = App.Servicios.GetRequiredService<ServicioPedidos>();
    private readonly DispatcherTimer _temporizadorAlertas = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool _cerrandoSesion;

    /// <summary>Otras pantallas (por ejemplo, Productos) la llaman para refrescar las alertas al momento.</summary>
    public static VentanaPrincipal? Actual { get; private set; }

    public VentanaPrincipal()
    {
        InitializeComponent();
        Actual = this;
        var usuario = Sesion.Usuario!;
        TxtUsuario.Text = $"{usuario.Nombre} · {usuario.Rol}";
        TxtTerminal.Text = $"Terminal: {Sesion.Terminal.Nombre}";

        // Solo el Administrador ve el menú de administración.
        SeccionAdministracion.Visibility = usuario.Rol == RolUsuario.Administrador ? Visibility.Visible : Visibility.Collapsed;
        // La caja la manejan el Administrador y el Cajero; el Mesero no cobra.
        MenuCaja.Visibility = usuario.Rol == RolUsuario.Mesero ? Visibility.Collapsed : Visibility.Visible;
        MenuTickets.Visibility = MenuCaja.Visibility;

        // Cada PC revisa periódicamente las alertas que generan las ventas de todas las PCs.
        _temporizadorAlertas.Tick += async (_, _) => await CargarAlertasAsync();
        Loaded += async (_, _) =>
        {
            MostrarPantalla(MenuInicio);
            await CargarAlertasAsync();
            _temporizadorAlertas.Start();
        };
        Closed += (_, _) =>
        {
            _temporizadorAlertas.Stop();
            Actual = null;
            if (!_cerrandoSesion) Application.Current.Shutdown(0);
        };
    }

    private void Menu_Seleccionado(object opcion, RoutedEventArgs evento)
    {
        if (IsLoaded) MostrarPantalla((RadioButton)opcion);
    }

    private void MostrarPantalla(RadioButton opcion)
    {
        // Se crea una pantalla nueva cada vez, así siempre muestra datos frescos de la BD.
        ContenidoPrincipal.Content = opcion.Name switch
        {
            nameof(MenuVentas) => new VistaVentas(),
            nameof(MenuCaja) => new VistaCaja(),
            nameof(MenuCajas) => new VistaCajas(),
            nameof(MenuCortes) => new VistaCortes(),
            nameof(MenuTickets) => new VistaTickets(),
            nameof(MenuReportes) => new VistaReportes(),
            nameof(MenuCelulares) => new VistaCelulares(),
            nameof(MenuRespaldos) => new VistaRespaldos(),
            nameof(MenuImpresion) => new VistaImpresion(),
            nameof(MenuProductos) => new VistaProductos(),
            nameof(MenuCategorias) => new VistaCategorias(),
            nameof(MenuInsumos) => new VistaInsumos(),
            nameof(MenuCompras) => new VistaCompras(),
            nameof(MenuProveedores) => new VistaProveedores(),
            nameof(MenuConteo) => new VistaConteo(),
            nameof(MenuMesas) => new VistaMesas(),
            nameof(MenuUsuarios) => new VistaUsuarios(),
            _ => new VistaInicio(),
        };
    }

    /// <summary>Cambia la pantalla central sin tocar el menú (por ejemplo, del salón al pedido de una mesa).</summary>
    public void MostrarContenido(UserControl pantalla) => ContenidoPrincipal.Content = pantalla;

    public async Task CargarAlertasAsync()
    {
        try
        {
            var alertas = await _inventario.ObtenerAlertasPendientesAsync();
            ListaAlertas.ItemsSource = alertas;
            TxtSinAlertas.Visibility = alertas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            InsigniaAlertas.Visibility = alertas.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            TxtContadorAlertas.Text = alertas.Count == 1 ? "1 alerta" : $"{alertas.Count} alertas";
        }
        catch
        {
            // Si se cae la red un momento, se reintenta en el siguiente ciclo.
        }
        await CargarCuentasAsync();
    }

    /// <summary>Aviso para quien cobra: mesas que pidieron la cuenta (desde un celular o desde otra PC).</summary>
    private async Task CargarCuentasAsync()
    {
        if (Sesion.Usuario?.Rol == RolUsuario.Mesero) return;
        try
        {
            var mesas = await _pedidos.ObtenerMesasPorCobrarAsync();
            InsigniaCuentas.Visibility = mesas.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            InsigniaCuentas.Content = mesas.Count switch
            {
                1 => $"{Mesa.NombreCompleto(mesas[0])} pide la cuenta",
                <= 3 => $"Piden la cuenta: {string.Join(", ", mesas)}",
                _ => $"{mesas.Count} mesas piden la cuenta",
            };
        }
        catch
        {
            // Igual que las alertas: se reintenta en el siguiente ciclo.
        }
    }

    private void Cuentas_Click(object boton, RoutedEventArgs evento)
    {
        if (MenuVentas.IsChecked == true) MostrarPantalla(MenuVentas);
        else MenuVentas.IsChecked = true;
    }

    private async void AlertaVista_Click(object boton, RoutedEventArgs evento)
    {
        var alertaId = (int)((Button)boton).Tag;
        await _inventario.MarcarAlertaVistaAsync(alertaId, Sesion.Usuario!.Id);
        await CargarAlertasAsync();
    }

    private void CerrarSesion_Click(object boton, RoutedEventArgs evento)
    {
        _cerrandoSesion = true;
        Close();
        App.MostrarInicioSesion();
    }
}
