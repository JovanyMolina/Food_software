using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace FoodPOS.App.Vistas.Administracion;

/// <summary>Un renglón del desglose. Barra = ancho en pixeles de la barrita (proporcional al mayor).</summary>
public record FilaReporte(string Concepto, string Cantidad, string Importe, string Porcentaje, double Barra, decimal Valor);

/// <summary>Ventas de cualquier rango de días: totales y desgloses, con exportación a Excel (CSV).</summary>
public partial class VistaReportes : UserControl
{
    private readonly ServicioReportes _reportes = App.Servicios.GetRequiredService<ServicioReportes>();
    private ReporteVentas? _reporte;

    public VistaReportes()
    {
        InitializeComponent();
        FechaDesde.SelectedDate = DateTime.Today;
        FechaHasta.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await ConsultarAsync();
    }

    private async void Consultar_Click(object boton, RoutedEventArgs evento) => await ConsultarAsync();

    private async void Rapido_Click(object boton, RoutedEventArgs evento)
    {
        var hoy = DateTime.Today;
        (FechaDesde.SelectedDate, FechaHasta.SelectedDate) = ((Button)boton).Tag switch
        {
            "ayer" => (hoy.AddDays(-1), hoy.AddDays(-1)),
            "semana" => (hoy.AddDays(-6), hoy),
            "mes" => (new DateTime(hoy.Year, hoy.Month, 1), hoy),
            _ => (hoy, hoy),
        };
        await ConsultarAsync();
    }

    private async Task ConsultarAsync()
    {
        BtnConsultar.IsEnabled = false;
        try
        {
            Avisos.Limpiar(TxtMensaje);
            var desde = DateOnly.FromDateTime(FechaDesde.SelectedDate ?? DateTime.Today);
            var hasta = DateOnly.FromDateTime(FechaHasta.SelectedDate ?? DateTime.Today);
            if (hasta < desde) (desde, hasta) = (hasta, desde);

            _reporte = await _reportes.ObtenerVentasAsync(desde, hasta);
            TxtVentas.Text = Numeros.Dinero(_reporte.TotalVentas);
            TxtTickets.Text = _reporte.NumeroTickets.ToString();
            TxtPromedio.Text = Numeros.Dinero(_reporte.TicketPromedio);
            TxtPropinas.Text = Numeros.Dinero(_reporte.Propinas);
            TxtDescuentos.Text = Numeros.Dinero(_reporte.Descuentos);
            TxtCancelaciones.Text = $"{_reporte.PedidosCancelados} + {_reporte.RenglonesCancelados}";
            TxtCancelaciones.ToolTip = $"{_reporte.PedidosCancelados} pedidos completos y {_reporte.RenglonesCancelados} productos cancelados";
            MostrarDetalle();
            if (_reporte.NumeroTickets == 0) Avisos.Exito(TxtMensaje, "No hay ventas cobradas en esas fechas.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnConsultar.IsEnabled = true;
        }
    }

    private void Detalle_Cambio(object opcion, RoutedEventArgs evento)
    {
        if (IsLoaded) MostrarDetalle();
    }

    private void MostrarDetalle()
    {
        if (_reporte is null) return;
        var (encabezado, filas) = Desglose(_reporte, SeccionElegida());
        ColumnaCantidad.Header = encabezado;
        TablaDetalle.ItemsSource = filas;
    }

    private string SeccionElegida() =>
        SelectorDetalle.Children.OfType<RadioButton>().First(r => r.IsChecked == true).Name;

    /// <summary>Convierte una sección del reporte en renglones para la tabla (y para el CSV).</summary>
    private static (string Encabezado, List<FilaReporte> Filas) Desglose(ReporteVentas r, string seccion)
    {
        var datos = seccion switch
        {
            nameof(VerCategorias) => r.PorCategoria.Select(v => (v.Nombre, Numeros.Cantidad(v.Cantidad), v.Importe)),
            nameof(VerDias) => r.PorDia.Select(v => (v.Dia.ToString("ddd dd/MM/yyyy"), v.Tickets.ToString(), v.Total)),
            nameof(VerHoras) => r.PorHora.Select(v => ($"{v.Hora:00}:00 – {v.Hora:00}:59", v.Tickets.ToString(), v.Total)),
            nameof(VerPagos) => r.PorFormaPago.Select(v => (NombrePago(v.FormaPago), v.Pagos.ToString(), v.Monto)),
            nameof(VerMeseros) => r.PorMesero.Select(v => (v.Nombre, v.Tickets.ToString(), v.Total)),
            nameof(VerTipos) => r.PorTipo.Select(v => (v.Nombre, v.Tickets.ToString(), v.Total)),
            _ => r.Productos.Select(v => (v.Nombre, Numeros.Cantidad(v.Cantidad), v.Importe)),
        };
        var encabezado = seccion is nameof(VerProductos) or nameof(VerCategorias) ? "Cantidad"
            : seccion == nameof(VerPagos) ? "Pagos" : "Tickets";

        var lista = datos.ToList();
        var total = lista.Sum(d => d.Item3);
        var mayor = lista.Count == 0 ? 0 : lista.Max(d => d.Item3);
        var filas = lista.Select(d => new FilaReporte(
            d.Item1, d.Item2, Numeros.Dinero(d.Item3),
            total == 0 ? "–" : $"{d.Item3 / total * 100:0.0}%",
            mayor == 0 ? 0 : (double)(d.Item3 / mayor) * 220,
            d.Item3)).ToList();
        return (encabezado, filas);
    }

    private static string NombrePago(FormaPago forma) => forma switch
    {
        FormaPago.Efectivo => "Efectivo",
        FormaPago.Tarjeta => "Tarjeta",
        _ => "Transferencia",
    };

    // ----- Exportar -----

    private void Exportar_Click(object boton, RoutedEventArgs evento)
    {
        if (_reporte is null) return;
        var dialogo = new SaveFileDialog
        {
            Title = "Guardar reporte",
            Filter = "Archivo para Excel (*.csv)|*.csv",
            FileName = $"Ventas {_reporte.Desde:yyyy-MM-dd} a {_reporte.Hasta:yyyy-MM-dd}.csv",
        };
        if (dialogo.ShowDialog() != true) return;

        try
        {
            File.WriteAllText(dialogo.FileName, ArmarCsv(_reporte), new UTF8Encoding(true)); // con BOM para que Excel lea los acentos
            Avisos.Exito(TxtMensaje, $"Reporte guardado en {dialogo.FileName}.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    /// <summary>Todas las secciones en un solo archivo CSV, una debajo de otra.</summary>
    public static string ArmarCsv(ReporteVentas r)
    {
        var csv = new StringBuilder();
        void Renglon(params string[] celdas) =>
            csv.AppendLine(string.Join(",", celdas.Select(c => c.Contains(',') || c.Contains('"') ? $"\"{c.Replace("\"", "\"\"")}\"" : c)));
        static string Num(decimal valor) => valor.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        Renglon("Reporte de ventas", $"{r.Desde:dd/MM/yyyy}", $"{r.Hasta:dd/MM/yyyy}");
        Renglon("Ventas", Num(r.TotalVentas));
        Renglon("Tickets", r.NumeroTickets.ToString());
        Renglon("Ticket promedio", Num(r.TicketPromedio));
        Renglon("IVA incluido", Num(r.Impuestos));
        Renglon("Propinas", Num(r.Propinas));
        Renglon("Descuentos", Num(r.Descuentos));
        Renglon("Pedidos cancelados", r.PedidosCancelados.ToString());
        Renglon("Productos cancelados", r.RenglonesCancelados.ToString());

        foreach (var (seccion, titulo) in new[]
                 {
                     (nameof(VerProductos), "Productos"), (nameof(VerCategorias), "Categorías"), (nameof(VerDias), "Por día"),
                     (nameof(VerHoras), "Por hora"), (nameof(VerPagos), "Formas de pago"), (nameof(VerMeseros), "Meseros"),
                     (nameof(VerTipos), "Tipo de pedido"),
                 })
        {
            var (encabezado, filas) = Desglose(r, seccion);
            csv.AppendLine();
            Renglon(titulo, encabezado, "Importe");
            foreach (var fila in filas) Renglon(fila.Concepto, fila.Cantidad, Num(fila.Valor));
        }
        return csv.ToString();
    }
}
