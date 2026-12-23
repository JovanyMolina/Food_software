using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Impresion;
using Microsoft.Extensions.DependencyInjection;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;

namespace FoodPOS.App.Vistas.Cobro;

/// <summary>Muestra un Corte X o Z con formato de ticket.</summary>
public partial class VentanaReporteCorte : Window
{
    private readonly Brush _textoOscuro, _textoGris, _borde;
    private readonly ReporteCorte _reporte;

    public VentanaReporteCorte(ReporteCorte reporte)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _reporte = reporte;
        _textoOscuro = (Brush)FindResource("TextoOscuro");
        _textoGris = (Brush)FindResource("TextoGris");
        _borde = (Brush)FindResource("Borde");
        Title = reporte.EsParcial ? "Corte X (parcial)" : "Corte Z";
        Construir(reporte);
    }

    private void Construir(ReporteCorte r)
    {
        // ----- Encabezado -----
        Agregar(new TextBlock
        {
            Text = r.EsParcial ? "CORTE X · PARCIAL" : "CORTE Z · CIERRE DE CAJA",
            FontSize = 20, FontWeight = FontWeights.Bold, Foreground = _textoOscuro, HorizontalAlignment = HorizontalAlignment.Center,
        });
        Agregar(new TextBlock
        {
            Text = r.EsParcial ? "La caja sigue abierta" : $"Turno #{r.SesionId}",
            Foreground = _textoGris, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 12),
        });

        Fila("Caja", r.NombreCaja + (r.NombreTerminal is null ? "" : $" ({r.NombreTerminal})"));
        Fila("Abrió", $"{r.UsuarioApertura} · {r.FechaApertura.ToLocalTime():dd/MM/yyyy HH:mm}");
        if (r.FechaCierre is not null) Fila("Cerró", $"{r.UsuarioCierre} · {r.FechaCierre.Value.ToLocalTime():dd/MM/yyyy HH:mm}");
        else Fila("Generado", r.FechaGeneracion.ToLocalTime().ToString("dd/MM/yyyy HH:mm"));

        if (r.SoloConteo)
        {
            Seccion("Efectivo");
            Fila("Fondo inicial", Numeros.Dinero(r.FondoInicial));
            if (r.EfectivoContado is not null) Fila("Efectivo contado", Numeros.Dinero(r.EfectivoContado.Value), negrita: true);
            if (r.TarjetaContado is not null) Fila("Suma de vouchers", Numeros.Dinero(r.TarjetaContado.Value), negrita: true);
            Nota("Corte guardado. El administrador revisa el resultado en Historial de cortes.");
            if (r.Observaciones is not null) Nota("Observaciones: " + r.Observaciones);
            ConstruirArqueoYMovimientos(r);
            return;
        }

        // ----- Ventas -----
        Seccion("Ventas por forma de pago");
        if (r.VentasPorFormaPago.Count == 0) Nota("Sin ventas en este turno.");
        foreach (var venta in r.VentasPorFormaPago)
            Fila($"{NombreFormaPago(venta.FormaPago)} ({venta.Pagos})", Numeros.Dinero(venta.Monto));
        Fila("TOTAL VENTAS", Numeros.Dinero(r.TotalVentas), negrita: true);

        Seccion("Resumen");
        Fila("Tickets", r.NumeroTickets.ToString());
        Fila("Ticket promedio", Numeros.Dinero(r.TicketPromedio));
        Fila("Descuentos", Numeros.Dinero(r.Descuentos));
        Fila("Propinas", Numeros.Dinero(r.Propinas));
        Fila("Cancelaciones", r.Cancelaciones.ToString());

        // ----- Efectivo -----
        Seccion("Efectivo");
        Fila("Fondo inicial", Numeros.Dinero(r.FondoInicial));
        Fila("+ Ventas en efectivo", Numeros.Dinero(r.VentasEfectivo));
        Fila("+ Entradas", Numeros.Dinero(r.Entradas));
        Fila("− Retiros", Numeros.Dinero(r.Salidas));
        Fila("= Efectivo esperado", Numeros.Dinero(r.EfectivoEsperado), negrita: true);

        if (r.EfectivoContado is not null && r.Diferencia is not null)
        {
            Fila("Efectivo contado", Numeros.Dinero(r.EfectivoContado.Value), negrita: true);
            Resultado(r.Diferencia.Value);
            if (r.Observaciones is not null) Nota("Observaciones: " + r.Observaciones);
        }

        // ----- Tarjeta -----
        if (r.VentasPorTipoTarjeta.Count > 0 || r.TarjetaContado > 0)
        {
            Seccion("Tarjeta");
            foreach (var tipo in r.VentasPorTipoTarjeta) Fila($"{tipo.Nombre} ({tipo.Pagos})", Numeros.Dinero(tipo.Monto));
            Fila("= Según el sistema", Numeros.Dinero(r.TarjetaEsperado), negrita: true);
            if (r.TarjetaContado is not null && r.TarjetaDiferencia is not null)
            {
                Fila("Suma de vouchers", Numeros.Dinero(r.TarjetaContado.Value), negrita: true);
                Resultado(r.TarjetaDiferencia.Value);
            }
        }

        ConstruirArqueoYMovimientos(r);

        // ----- Por categoría y producto -----
        if (r.VentasPorCategoria.Count > 0)
        {
            Seccion("Ventas por categoría");
            foreach (var categoria in r.VentasPorCategoria)
                Fila($"{categoria.Nombre} ({Numeros.Cantidad(categoria.Cantidad)})", Numeros.Dinero(categoria.Importe));
        }
        if (r.ProductosMasVendidos.Count > 0)
        {
            Seccion("Productos más vendidos");
            foreach (var producto in r.ProductosMasVendidos)
                Fila($"{Numeros.Cantidad(producto.Cantidad)} × {producto.Nombre}", Numeros.Dinero(producto.Importe));
        }
    }

    /// <summary>Franja de color: CUADRA, SOBRANTE o FALTANTE.</summary>
    private void Resultado(decimal diferencia)
    {
        var (texto, color) = diferencia switch
        {
            0 => ("CUADRA", (Brush)FindResource("Exito")),
            > 0 => ($"SOBRANTE {Numeros.Dinero(diferencia)}", (Brush)FindResource("Exito")),
            _ => ($"FALTANTE {Numeros.Dinero(-diferencia)}", (Brush)FindResource("Alerta")),
        };
        Agregar(new Border
        {
            Background = color, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 8, 0, 0),
            Child = new TextBlock
            {
                Text = texto, Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        });
    }

    private void ConstruirArqueoYMovimientos(ReporteCorte r)
    {
        if (r.Arqueo.Count > 0)
        {
            Seccion("Arqueo");
            foreach (var linea in r.Arqueo)
                Fila($"{linea.Cantidad} × {Numeros.Dinero(linea.Denominacion)}", Numeros.Dinero(linea.Importe));
        }
        if (r.Movimientos.Count > 0)
        {
            Seccion("Entradas y retiros");
            foreach (var m in r.Movimientos)
                Fila($"{m.Fecha.ToLocalTime():HH:mm} {m.Motivo} ({m.Usuario})",
                    (m.Tipo == TipoMovimientoCaja.Entrada ? "+" : "−") + Numeros.Dinero(m.Monto));
        }
    }

    private static string NombreFormaPago(FormaPago forma) => forma switch
    {
        FormaPago.Efectivo => "Efectivo",
        FormaPago.Tarjeta => "Tarjeta",
        FormaPago.Transferencia => "Transferencia",
        _ => forma.ToString(),
    };

    // ----- Ayudantes para armar el ticket -----

    private void Agregar(UIElement elemento) => Contenido.Children.Add(elemento);

    private void Seccion(string titulo)
    {
        Agregar(new Border { BorderBrush = _borde, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 14, 0, 8) });
        Agregar(new TextBlock { Text = titulo.ToUpper(), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = _textoGris, Margin = new Thickness(0, 0, 0, 6) });
    }

    private void Fila(string etiqueta, string valor, bool negrita = false)
    {
        var fila = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var textoValor = new TextBlock
        {
            Text = valor, FontSize = 14, Foreground = _textoOscuro, Margin = new Thickness(12, 0, 0, 0),
            FontWeight = negrita ? FontWeights.Bold : FontWeights.Normal,
        };
        DockPanel.SetDock(textoValor, Dock.Right);
        fila.Children.Add(textoValor);
        fila.Children.Add(new TextBlock
        {
            Text = etiqueta, FontSize = 14, Foreground = _textoOscuro, TextWrapping = TextWrapping.Wrap,
            FontWeight = negrita ? FontWeights.Bold : FontWeights.Normal,
        });
        Agregar(fila);
    }

    private void Nota(string texto) =>
        Agregar(new TextBlock { Text = texto, Foreground = _textoGris, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });

    private async void Imprimir_Click(object boton, RoutedEventArgs evento)
    {
        BtnImprimir.IsEnabled = false;
        try
        {
            var impreso = await App.Servicios.GetRequiredService<ServicioImpresion>().ImprimirCorteAsync(_reporte, Sesion.Terminal.Id);
            if (impreso) Avisos.Exito(TxtMensaje, "Corte impreso.");
            else Avisos.Error(TxtMensaje, "Esta PC no tiene impresora de tickets.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnImprimir.IsEnabled = true;
        }
    }

    private void Cerrar_Click(object boton, RoutedEventArgs evento) => Close();
}
