using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.App.Vistas.Ventas;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Cobro;

/// <summary>Una fila de la tabla de movimientos, con los textos listos para mostrar.</summary>
public record FilaMovimientoCaja(string Hora, string Tipo, string Monto, string Motivo, string Usuario);

/// <summary>
/// Pantalla de la caja de ESTA PC. Tiene tres estados:
/// 1) la PC no tiene caja asignada, 2) caja cerrada (inicio de caja), 3) caja abierta (movimientos y cortes).
/// </summary>
public partial class VistaCaja : UserControl
{
    private readonly ServicioCaja _servicioCaja = App.Servicios.GetRequiredService<ServicioCaja>();
    private Caja? _caja;
    private SesionCaja? _sesion;

    public VistaCaja()
    {
        InitializeComponent();
        if (!VeMontos)
        {
            TarjetaVentas.Visibility = TarjetaEsperado.Visibility = Visibility.Collapsed;
            PanelIndicadores.Columns = 3;
        }
        Loaded += async (_, _) => await CargarAsync();
    }

    /// <summary>
    /// Solo el administrador ve cuánto debería haber en la caja. Si el cajero lo supiera,
    /// podría ajustar su conteo del Corte Z para que siempre cuadre.
    /// </summary>
    private static bool VeMontos => Sesion.Usuario!.Rol == RolUsuario.Administrador;

    private async Task CargarAsync()
    {
        try
        {
            Avisos.Limpiar(TxtError);
            _caja = await _servicioCaja.ObtenerCajaDeTerminalAsync(Sesion.Terminal.Id);
            _sesion = _caja is null ? null : await _servicioCaja.ObtenerSesionAbiertaAsync(_caja.Id);

            PanelSinCaja.Visibility = _caja is null ? Visibility.Visible : Visibility.Collapsed;
            PanelAbrir.Visibility = _caja is not null && _sesion is null ? Visibility.Visible : Visibility.Collapsed;
            PanelAbierta.Visibility = _sesion is not null ? Visibility.Visible : Visibility.Collapsed;

            if (_caja is null) MostrarSinCaja();
            else if (_sesion is null) MostrarAbrir();
            else await MostrarAbiertaAsync();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
        }
    }

    // ===================== 1) Sin caja =====================

    private void MostrarSinCaja()
    {
        var esAdmin = Sesion.Usuario!.Rol == RolUsuario.Administrador;
        TxtSinCajaDetalle.Text = esAdmin
            ? $"Crea una caja para la PC \"{Sesion.Terminal.Nombre}\" o asígnale una existente en Administración → Cajas."
            : $"Pide al administrador que asigne una caja a la PC \"{Sesion.Terminal.Nombre}\".";
        PanelCrearCaja.Visibility = esAdmin ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CrearCaja_Click(object boton, RoutedEventArgs evento)
    {
        BtnCrearCaja.IsEnabled = false;
        try
        {
            await _servicioCaja.GuardarCajaAsync(0, TxtNombreNuevaCaja.Text, Sesion.Terminal.Id, true, Sesion.Usuario!.Id);
            await CargarAsync();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
        }
        finally
        {
            BtnCrearCaja.IsEnabled = true;
        }
    }

    // ===================== 2) Inicio de caja =====================

    private void MostrarAbrir()
    {
        TxtTituloAbrir.Text = $"Inicio de caja · {_caja!.Nombre}";
        TxtFondoInicial.Text = "0";
        TxtFondoInicial.Focus();
        TxtFondoInicial.SelectAll();
    }

    private async void AbrirCaja_Click(object boton, RoutedEventArgs evento)
    {
        BtnAbrir.IsEnabled = false;
        try
        {
            var fondo = Numeros.LeerDecimal(TxtFondoInicial.Text, "Fondo inicial");
            await _servicioCaja.AbrirSesionAsync(_caja!.Id, fondo, Sesion.Usuario!.Id, Sesion.Terminal.Id);
            await CargarAsync();
            Avisos.Exito(TxtMensaje, $"Caja abierta con {Numeros.Dinero(fondo)}.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
        }
        finally
        {
            BtnAbrir.IsEnabled = true;
        }
    }

    // ===================== 3) Caja abierta =====================

    private async Task MostrarAbiertaAsync()
    {
        var corte = await _servicioCaja.GenerarCorteXAsync(_sesion!.Id);

        TxtTituloAbierta.Text = $"{corte.NombreCaja} · turno abierto";
        TxtDetalleAbierta.Text = $"Abrió {corte.UsuarioApertura} el {corte.FechaApertura.ToLocalTime():dd/MM/yyyy} a las {corte.FechaApertura.ToLocalTime():HH:mm}";
        TxtFondo.Text = Numeros.Dinero(corte.FondoInicial);
        TxtEntradas.Text = Numeros.Dinero(corte.Entradas);
        TxtSalidas.Text = Numeros.Dinero(corte.Salidas);
        if (VeMontos)
        {
            TxtVentas.Text = Numeros.Dinero(corte.TotalVentas);
            TxtEsperado.Text = Numeros.Dinero(corte.EfectivoEsperado);
        }

        TablaMovimientos.ItemsSource = corte.Movimientos
            .OrderByDescending(m => m.Fecha)
            .Select(m => new FilaMovimientoCaja(
                m.Fecha.ToLocalTime().ToString("HH:mm"),
                m.Tipo == TipoMovimientoCaja.Entrada ? "Entrada" : "Retiro",
                (m.Tipo == TipoMovimientoCaja.Entrada ? "+" : "−") + Numeros.Dinero(m.Monto),
                m.Motivo,
                m.Usuario))
            .ToList();
    }

    private async void Actualizar_Click(object boton, RoutedEventArgs evento) => await CargarAsync();

    private async void Entrada_Click(object boton, RoutedEventArgs evento) =>
        await RegistrarMovimientoAsync(TipoMovimientoCaja.Entrada,
            "Entrada de efectivo", "Dinero que se AGREGA al cajón, por ejemplo, más cambio.", "Ej. Cambio en monedas");

    private async void Retiro_Click(object boton, RoutedEventArgs evento) =>
        await RegistrarMovimientoAsync(TipoMovimientoCaja.Salida,
            "Retiro de efectivo", "Dinero que se SACA del cajón: retiro por seguridad, pago a un proveedor, etc.", "Ej. Pago de hielo / retiro parcial");

    private async Task RegistrarMovimientoAsync(TipoMovimientoCaja tipo, string titulo, string descripcion, string ejemploMotivo)
    {
        if (_sesion is null) return;
        var ventana = new VentanaCantidad(titulo, descripcion, "Monto ($)",
            etiquetaNota: $"Motivo (obligatorio). {ejemploMotivo}", notaObligatoria: true);
        if (ventana.ShowDialog() != true) return;

        try
        {
            await _servicioCaja.RegistrarMovimientoAsync(_sesion.Id, tipo, ventana.Cantidad, ventana.Nota!, Sesion.Usuario!.Id, Sesion.Terminal.Id);
            await CargarAsync();
            Avisos.Exito(TxtMensaje, $"{(tipo == TipoMovimientoCaja.Entrada ? "Entrada" : "Retiro")} de {Numeros.Dinero(ventana.Cantidad)} registrado.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void AbrirCajon_Click(object boton, RoutedEventArgs evento)
    {
        // Abrir el cajón sin venta queda registrado en la bitácora (quién, cuándo y en qué PC).
        var respuesta = MessageBox.Show("¿Abrir el cajón sin venta? Quedará registrado a tu nombre.", "Abrir cajón",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) return;
        try
        {
            await App.Servicios.GetRequiredService<ServicioImpresion>().AbrirCajonAsync(Sesion.Terminal.Id, Sesion.Usuario!.Id, "Apertura sin venta");
            Avisos.Exito(TxtMensaje, "Cajón abierto.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void CorteX_Click(object boton, RoutedEventArgs evento)
    {
        if (_sesion is null) return;
        // El Corte X dice cuánto debería haber: el cajero necesita el PIN de un administrador.
        if (!VeMontos && new VentanaAutorizacion("Ver el Corte X", "Muestra las ventas y el efectivo que debe haber en la caja.",
                pedirMotivo: false).ShowDialog() != true) return;
        try
        {
            var corte = await _servicioCaja.GenerarCorteXAsync(_sesion.Id);
            new VentanaReporteCorte(corte).ShowDialog();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void CorteZ_Click(object boton, RoutedEventArgs evento)
    {
        if (_sesion is null) return;
        var ventanaCorte = new VentanaCorteZ(_sesion.Id, _caja!.Nombre);
        if (ventanaCorte.ShowDialog() == true && ventanaCorte.Resultado is not null)
        {
            new VentanaReporteCorte(VeMontos ? ventanaCorte.Resultado : ventanaCorte.Resultado.ParaCajero()).ShowDialog();
        }
        await CargarAsync();
    }
}
