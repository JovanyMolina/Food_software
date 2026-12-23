using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Cobro;

public record FilaTicket(int PedidoId, int Folio, string Fecha, string Destino, string Mesero, string Estado, string Total, bool Pagado, string Pago);

/// <summary>Buscar tickets ya cerrados y reimprimirlos (queda registrado en la bitácora).</summary>
public partial class VistaTickets : UserControl
{
    private readonly ServicioReportes _reportes = App.Servicios.GetRequiredService<ServicioReportes>();
    private readonly ServicioImpresion _impresion = App.Servicios.GetRequiredService<ServicioImpresion>();

    public VistaTickets()
    {
        InitializeComponent();
        FechaDesde.SelectedDate = DateTime.Today;
        FechaHasta.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await BuscarAsync();
    }

    private async void Buscar_Click(object boton, RoutedEventArgs evento) => await BuscarAsync();

    private async void Folio_Tecla(object campo, KeyEventArgs evento)
    {
        if (evento.Key == Key.Enter) await BuscarAsync();
    }

    private async Task BuscarAsync()
    {
        BtnBuscar.IsEnabled = false;
        try
        {
            Avisos.Limpiar(TxtMensaje);
            // Se vacía primero: los renglones son "record" y uno igual al anterior no volvería a disparar la selección.
            TablaTickets.ItemsSource = null;
            TxtVistaPrevia.Text = "";
            var desde = DateOnly.FromDateTime(FechaDesde.SelectedDate ?? DateTime.Today);
            var hasta = DateOnly.FromDateTime(FechaHasta.SelectedDate ?? DateTime.Today);
            if (hasta < desde) (desde, hasta) = (hasta, desde);
            int? folio = string.IsNullOrWhiteSpace(TxtFolio.Text) ? null : Numeros.LeerEntero(TxtFolio.Text, "Folio");

            decimal? monto = string.IsNullOrWhiteSpace(TxtMonto.Text) ? null : Numeros.LeerDecimal(TxtMonto.Text, "Monto");

            var tickets = await _reportes.BuscarTicketsAsync(desde, hasta, folio, TxtReferencia.Text, monto);
            TablaTickets.ItemsSource = tickets.Select(t => new FilaTicket(
                t.PedidoId, t.Folio, t.Fecha.ToLocalTime().ToString("dd/MM HH:mm"), t.Destino, t.Mesero,
                t.Estado == EstadoPedido.Pagado ? "Cobrado" : "Cancelado", Numeros.Dinero(t.Total),
                t.Estado == EstadoPedido.Pagado, t.FormaPago)).ToList();
            if (tickets.Count == 0) Avisos.Exito(TxtMensaje, "No hay tickets con esos datos en esas fechas.");
            else if (tickets.Count == 1) TablaTickets.SelectedIndex = 0;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnBuscar.IsEnabled = true;
        }
    }

    private async void Tabla_Seleccion(object tabla, SelectionChangedEventArgs evento)
    {
        var fila = TablaTickets.SelectedItem as FilaTicket;
        BtnReimprimir.IsEnabled = fila?.Pagado == true;
        TxtVistaPrevia.Text = "";
        if (fila is null) return;
        if (!fila.Pagado)
        {
            TxtVistaPrevia.Text = "Pedido cancelado: no tiene ticket.";
            return;
        }
        try
        {
            TxtVistaPrevia.Text = (await _impresion.VistaPreviaReimpresionAsync(fila.PedidoId, Sesion.Terminal.Id, Sesion.Usuario!.Nombre)).VistaPrevia;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void Reimprimir_Click(object boton, RoutedEventArgs evento)
    {
        if (TablaTickets.SelectedItem is not FilaTicket fila) return;
        BtnReimprimir.IsEnabled = false;
        try
        {
            var (_, impreso) = await _impresion.ReimprimirTicketAsync(fila.PedidoId, Sesion.Terminal.Id, Sesion.Usuario!.Nombre, Sesion.Usuario.Id);
            if (impreso) Avisos.Exito(TxtMensaje, $"Ticket {fila.Folio} reimpreso.");
            else Avisos.Error(TxtMensaje, "Esta PC no tiene impresora de tickets. Configúrala en Administración → Impresoras y ticket.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnReimprimir.IsEnabled = true;
        }
    }
}
