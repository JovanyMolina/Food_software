using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FoodPOS.App.Utilidades;
using FoodPOS.App.Vistas.Cobro;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaCorte(int Id, string Caja, string Apertura, string Cierre, string Fondo, string Ventas,
    string Esperado, string Contado, string Diferencia, bool TieneFaltante, string DiferenciaTarjeta);

/// <summary>Historial de turnos. Si buscas un solo día, los totales de abajo son el "corte del día".</summary>
public partial class VistaCortes : UserControl
{
    private readonly ServicioCaja _servicioCaja = App.Servicios.GetRequiredService<ServicioCaja>();
    private static readonly Caja TodasLasCajas = new() { Id = 0, Nombre = "Todas las cajas" };

    public VistaCortes()
    {
        InitializeComponent();
        FechaDesde.SelectedDate = DateTime.Today;
        FechaHasta.SelectedDate = DateTime.Today;
        Loaded += async (_, _) =>
        {
            try
            {
                FiltroCajas.ItemsSource = new[] { TodasLasCajas }.Concat(await _servicioCaja.ObtenerCajasAsync(incluirInactivas: true)).ToList();
                FiltroCajas.SelectedIndex = 0;
            }
            catch (Exception error)
            {
                Avisos.Error(TxtMensaje, error);
            }
            await BuscarAsync();
        };
    }

    private async void Buscar_Click(object boton, RoutedEventArgs evento) => await BuscarAsync();

    private async Task BuscarAsync()
    {
        BtnBuscar.IsEnabled = false;
        try
        {
            Avisos.Limpiar(TxtMensaje);
            var desde = FechaDesde.SelectedDate ?? DateTime.Today;
            var hasta = FechaHasta.SelectedDate ?? desde;
            if (hasta < desde) (desde, hasta) = (hasta, desde);
            var caja = FiltroCajas.SelectedItem as Caja;

            var historial = await _servicioCaja.ObtenerHistorialAsync(desde, hasta, caja is null || caja.Id == 0 ? null : caja.Id);

            TablaCortes.ItemsSource = historial.Select(s => new FilaCorte(
                s.SesionId,
                s.Caja,
                $"{s.FechaApertura.ToLocalTime():dd/MM HH:mm} · {s.AbrioUsuario}",
                s.Estado == EstadoSesionCaja.Abierta ? "ABIERTA" : $"{s.FechaCierre?.ToLocalTime():dd/MM HH:mm} · {s.CerroUsuario}",
                Numeros.Dinero(s.FondoInicial),
                Numeros.Dinero(s.TotalVentas),
                s.EfectivoEsperado is null ? "—" : Numeros.Dinero(s.EfectivoEsperado.Value),
                s.EfectivoContado is null ? "—" : Numeros.Dinero(s.EfectivoContado.Value),
                s.Diferencia is null ? "—" : (s.Diferencia > 0 ? "+" : "") + Numeros.Dinero(s.Diferencia.Value),
                s.Diferencia < 0 || s.TarjetaDiferencia < 0,
                s.TarjetaDiferencia is null ? "—" : (s.TarjetaDiferencia > 0 ? "+" : "") + Numeros.Dinero(s.TarjetaDiferencia.Value))).ToList();

            var diferenciaTotal = historial.Sum(s => s.Diferencia ?? 0);
            TxtTotalTurnos.Text = $"Turnos: {historial.Count} ({historial.Count(s => s.Estado == EstadoSesionCaja.Abierta)} abiertos)";
            TxtTotalVentas.Text = $"Ventas: {Numeros.Dinero(historial.Sum(s => s.TotalVentas))}";
            TxtTotalDiferencia.Text = $"Diferencia de efectivo: {(diferenciaTotal > 0 ? "+" : "")}{Numeros.Dinero(diferenciaTotal)}";
            TxtTotalDiferencia.Foreground = (Brush)FindResource(diferenciaTotal < 0 ? "Alerta" : diferenciaTotal > 0 ? "Exito" : "TextoOscuro");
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

    private async void Tabla_DobleClic(object tabla, MouseButtonEventArgs evento)
    {
        if (TablaCortes.SelectedItem is not FilaCorte fila) return;
        try
        {
            var reporte = await _servicioCaja.ObtenerReporteAsync(fila.Id);
            new VentanaReporteCorte(reporte).ShowDialog();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }
}
