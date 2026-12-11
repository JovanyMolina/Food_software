using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaInsumo(int Id, string Nombre, string Existencia, string Minimo, string Costo, string Valor, bool Activo, bool StockBajo);
public record FilaMovimiento(string Fecha, string Concepto, string Cantidad);

/// <summary>Alta y edición de insumos, merma y sus últimos movimientos.</summary>
public partial class VistaInsumos : UserControl
{
    private readonly ServicioInsumos _insumos = App.Servicios.GetRequiredService<ServicioInsumos>();
    private List<Insumo> _lista = new();
    private Insumo? _enEdicion; // null = nuevo
    private bool _seleccionDesdeCodigo;

    public VistaInsumos()
    {
        InitializeComponent();
        ListaUnidades.ItemsSource = ServicioInsumos.Unidades;
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            _lista = await _insumos.ObtenerInsumosAsync(ChkInactivos.IsChecked == true);
            var filas = _lista.Select(i => new FilaInsumo(
                i.Id, i.Nombre,
                $"{Numeros.Cantidad(i.Existencia)} {i.Unidad}",
                Numeros.Cantidad(i.StockMinimo),
                Numeros.Dinero(i.CostoUnitario) + $" / {i.Unidad}",
                Numeros.Dinero(Math.Round(Math.Max(0, i.Existencia) * i.CostoUnitario, 2)),
                i.Activo,
                i.Activo && i.Existencia <= i.StockMinimo)).ToList();

            _seleccionDesdeCodigo = true;
            TablaInsumos.ItemsSource = filas;
            if (seleccionarId is not null) TablaInsumos.SelectedItem = filas.FirstOrDefault(f => f.Id == seleccionarId);
            _seleccionDesdeCodigo = false;

            var activos = _lista.Where(i => i.Activo).ToList();
            TxtValorInventario.Text = $"Valor del inventario de insumos: {Numeros.Dinero(Math.Round(activos.Sum(i => Math.Max(0, i.Existencia) * i.CostoUnitario), 2))}";
            var bajos = activos.Count(i => i.Existencia <= i.StockMinimo);
            TxtBajos.Text = bajos == 0 ? "" : $"{bajos} en o por debajo del mínimo";
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void Inactivos_Click(object casilla, RoutedEventArgs evento) => await CargarAsync();

    private async void Tabla_Seleccion(object tabla, SelectionChangedEventArgs evento)
    {
        if (_seleccionDesdeCodigo || TablaInsumos.SelectedItem is not FilaInsumo fila) return;
        var insumo = _lista.FirstOrDefault(i => i.Id == fila.Id);
        if (insumo is not null) await LlenarFormularioAsync(insumo);
    }

    private async Task LlenarFormularioAsync(Insumo insumo)
    {
        _enEdicion = insumo;
        TxtTituloFormulario.Text = "Editar insumo";
        TxtNombre.Text = insumo.Nombre;
        ListaUnidades.Text = insumo.Unidad;
        TxtMinimo.Text = Numeros.Cantidad(insumo.StockMinimo);
        TxtCosto.Text = insumo.CostoUnitario.ToString("0.####", CultureInfo.InvariantCulture);
        ChkActivo.IsChecked = insumo.Activo;
        PanelExistenciaInicial.Visibility = Visibility.Collapsed;
        PanelExistencia.Visibility = Visibility.Visible;
        TxtExistenciaActual.Text = $"{Numeros.Cantidad(insumo.Existencia)} {insumo.Unidad}";
        Avisos.Limpiar(TxtMensaje);

        try
        {
            var movimientos = await _insumos.ObtenerMovimientosAsync(insumo.Id, 15);
            ListaMovimientos.ItemsSource = movimientos.Select(m => new FilaMovimiento(
                m.Fecha.ToLocalTime().ToString("dd/MM HH:mm"),
                NombreTipo(m.Tipo) + (m.Referencia is null ? "" : $" · {m.Referencia}"),
                (m.Cantidad > 0 ? "+" : "") + Numeros.Cantidad(m.Cantidad))).ToList();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private static string NombreTipo(TipoMovimientoInventario tipo) => tipo switch
    {
        TipoMovimientoInventario.Entrada => "Entrada",
        TipoMovimientoInventario.Venta => "Venta",
        TipoMovimientoInventario.Ajuste => "Ajuste",
        TipoMovimientoInventario.Cancelacion => "Cancelación",
        _ => "Merma",
    };

    private void LimpiarFormulario()
    {
        _enEdicion = null;
        TablaInsumos.SelectedItem = null;
        TxtTituloFormulario.Text = "Nuevo insumo";
        TxtNombre.Text = "";
        ListaUnidades.Text = "kg";
        TxtMinimo.Text = "0";
        TxtCosto.Text = "0";
        TxtExistenciaInicial.Text = "0";
        ChkActivo.IsChecked = true;
        PanelExistenciaInicial.Visibility = Visibility.Visible;
        PanelExistencia.Visibility = Visibility.Collapsed;
        ListaMovimientos.ItemsSource = null;
        Avisos.Limpiar(TxtMensaje);
    }

    private void Nuevo_Click(object boton, RoutedEventArgs evento)
    {
        LimpiarFormulario();
        TxtNombre.Focus();
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            var datos = new DatosInsumo(
                _enEdicion?.Id ?? 0,
                TxtNombre.Text,
                ListaUnidades.Text,
                Numeros.LeerDecimal(TxtMinimo.Text, "Avisar cuando queden", vacioEsCero: true),
                ChkActivo.IsChecked == true,
                _enEdicion is null ? Numeros.LeerDecimal(TxtExistenciaInicial.Text, "Existencia actual", vacioEsCero: true) : 0,
                Numeros.LeerDecimal(TxtCosto.Text, "Costo por unidad", vacioEsCero: true));
            var guardado = await _insumos.GuardarInsumoAsync(datos, Sesion.Usuario!.Id);
            await CargarAsync(seleccionarId: guardado.Id);
            var recargado = _lista.FirstOrDefault(i => i.Id == guardado.Id);
            if (recargado is not null) await LlenarFormularioAsync(recargado);
            Avisos.Exito(TxtMensaje, "Insumo guardado.");
            await RefrescarAlertasAsync();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnGuardar.IsEnabled = true;
        }
    }

    private async void Merma_Click(object boton, RoutedEventArgs evento)
    {
        if (_enEdicion is null) return;
        var ventana = new VentanaCantidad(
            $"Merma de {_enEdicion.Nombre}",
            "Lo que se desperdició, caducó o se cayó. Se RESTA de la existencia.",
            $"Cantidad perdida ({_enEdicion.Unidad})",
            etiquetaNota: "Motivo (obligatorio)", notaObligatoria: true);
        if (ventana.ShowDialog() != true) return;

        try
        {
            var id = _enEdicion.Id;
            var existencia = await _insumos.RegistrarMermaAsync(id, ventana.Cantidad, ventana.Nota!, Sesion.Usuario!.Id);
            await CargarAsync(seleccionarId: id);
            var recargado = _lista.FirstOrDefault(i => i.Id == id);
            if (recargado is not null) await LlenarFormularioAsync(recargado);
            Avisos.Exito(TxtMensaje, $"Merma registrada. Existencia: {Numeros.Cantidad(existencia)}");
            await RefrescarAlertasAsync();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private static Task RefrescarAlertasAsync() =>
        VentanaPrincipal.Actual?.CargarAlertasAsync() ?? Task.CompletedTask;
}
