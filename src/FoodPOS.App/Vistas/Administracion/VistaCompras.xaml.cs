using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaCompra(int Id, string Fecha, string Proveedor, string Factura, string Total, Compra Compra);

/// <summary>Un renglón editable de la compra nueva.</summary>
public class FilaCompraNueva : INotifyPropertyChanged
{
    private string? _clave;
    private string _cantidad = "";
    private string _costo = "";

    public string? Clave { get => _clave; set { _clave = value; Avisar(); } }
    public string Cantidad { get => _cantidad; set { _cantidad = value; Avisar(); Avisar(nameof(Importe)); } }
    public string Costo { get => _costo; set { _costo = value; Avisar(); Avisar(nameof(Importe)); } }

    public decimal? CantidadLeida => Numeros.IntentarLeerDecimal(Cantidad, out var v) ? v : null;
    public decimal? CostoLeido => Numeros.IntentarLeerDecimal(Costo, out var v) ? v : null;
    public decimal ImporteValor => Math.Round((CantidadLeida ?? 0) * (CostoLeido ?? 0), 2);
    public string Importe => CantidadLeida is null || CostoLeido is null ? "—" : Numeros.Dinero(ImporteValor);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Avisar([CallerMemberName] string? propiedad = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));
}

/// <summary>Registrar compras a proveedores y consultar las anteriores.</summary>
public partial class VistaCompras : UserControl
{
    public static readonly DependencyProperty ArticulosProperty =
        DependencyProperty.Register(nameof(Articulos), typeof(List<ArticuloInventario>), typeof(VistaCompras));

    /// <summary>Lo que se puede comprar (se enlaza desde cada renglón).</summary>
    public List<ArticuloInventario> Articulos
    {
        get => (List<ArticuloInventario>)GetValue(ArticulosProperty);
        set => SetValue(ArticulosProperty, value);
    }

    private readonly ServicioCompras _compras = App.Servicios.GetRequiredService<ServicioCompras>();
    private readonly ServicioProveedores _proveedores = App.Servicios.GetRequiredService<ServicioProveedores>();
    private readonly ObservableCollection<FilaCompraNueva> _renglones = new();

    public VistaCompras()
    {
        InitializeComponent();
        Articulos = new List<ArticuloInventario>();
        var hoy = DateTime.Today;
        FechaDesde.SelectedDate = new DateTime(hoy.Year, hoy.Month, 1);
        FechaHasta.SelectedDate = hoy;
        ListaRenglones.ItemsSource = _renglones;
        Loaded += async (_, _) =>
        {
            await CargarArticulosAsync();
            LimpiarCompra();
            await BuscarAsync();
        };
    }

    private async Task CargarArticulosAsync()
    {
        try
        {
            Articulos = await _compras.ObtenerArticulosAsync();
            await CargarProveedoresAsync(null);
            if (Articulos.Count == 0)
                Avisos.Error(TxtMensaje, "No hay nada que comprar todavía: crea insumos o activa Controlar inventario en algún producto.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    /// <summary>Primera opción "(Sin proveedor)" para compras sueltas, como en el mercado.</summary>
    private static readonly Proveedor SinProveedor = new() { Id = 0, Nombre = "(Sin proveedor)" };

    private async Task CargarProveedoresAsync(int? seleccionarId)
    {
        var anterior = seleccionarId ?? (ListaProveedores.SelectedItem as Proveedor)?.Id ?? 0;
        var lista = new List<Proveedor> { SinProveedor };
        lista.AddRange(await _proveedores.ObtenerActivosAsync());
        ListaProveedores.ItemsSource = lista;
        ListaProveedores.SelectedItem = lista.FirstOrDefault(p => p.Id == anterior) ?? SinProveedor;
    }

    private async void NuevoProveedor_Click(object boton, RoutedEventArgs evento)
    {
        var ventana = new VentanaProveedorRapido { Owner = Window.GetWindow(this) };
        if (ventana.ShowDialog() != true || ventana.Creado is null) return;
        try
        {
            await CargarProveedoresAsync(ventana.Creado.Id);
            Avisos.Exito(TxtMensaje, $"Proveedor \"{ventana.Creado.Nombre}\" agregado.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    // ----- Historial -----

    private async void Buscar_Click(object boton, RoutedEventArgs evento) => await BuscarAsync();

    private async Task BuscarAsync()
    {
        try
        {
            var desde = DateOnly.FromDateTime(FechaDesde.SelectedDate ?? DateTime.Today);
            var hasta = DateOnly.FromDateTime(FechaHasta.SelectedDate ?? DateTime.Today);
            if (hasta < desde) (desde, hasta) = (hasta, desde);
            var compras = await _compras.ObtenerComprasAsync(desde, hasta);
            TablaCompras.ItemsSource = compras.Select(c => new FilaCompra(
                c.Id, c.Fecha.ToLocalTime().ToString("dd/MM HH:mm"), c.Proveedor ?? "—", c.Factura ?? "", Numeros.Dinero(c.Total), c)).ToList();
            TxtTotalPeriodo.Text = $"{compras.Count} compras · Total: {Numeros.Dinero(compras.Sum(c => c.Total))}";
            TxtDetalle.Text = "Elige una compra para ver lo que se compró.";
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void Tabla_Seleccion(object tabla, SelectionChangedEventArgs evento)
    {
        if (TablaCompras.SelectedItem is not FilaCompra fila) return;
        var c = fila.Compra;
        TxtDetalle.Text = $"Compra #{c.Id} · registró {c.Usuario?.Nombre}" + (c.Notas is null ? "" : $" · {c.Notas}") + "\n" +
                          string.Join("\n", c.Renglones.Select(r =>
                              $"  {Numeros.Cantidad(r.Cantidad)} × {r.Descripcion} a {Numeros.Dinero(r.CostoUnitario)} = {Numeros.Dinero(r.Importe)}"));
    }

    // ----- Compra nueva -----

    private void AgregarRenglon()
    {
        var fila = new FilaCompraNueva();
        fila.PropertyChanged += (_, argumentos) =>
        {
            // Al elegir el artículo se propone su último costo.
            if (argumentos.PropertyName == nameof(FilaCompraNueva.Clave) && string.IsNullOrWhiteSpace(fila.Costo))
            {
                var articulo = Articulos.FirstOrDefault(a => a.Clave == fila.Clave);
                if (articulo is { CostoUnitario: > 0 })
                    fila.Costo = articulo.CostoUnitario.ToString("0.##", CultureInfo.InvariantCulture);
            }
            ActualizarTotal();
        };
        _renglones.Add(fila);
    }

    private void ActualizarTotal() => TxtTotal.Text = $"Total: {Numeros.Dinero(_renglones.Sum(r => r.ImporteValor))}";

    private void Agregar_Click(object boton, RoutedEventArgs evento) => AgregarRenglon();

    private void Quitar_Click(object boton, RoutedEventArgs evento)
    {
        if (((FrameworkElement)boton).DataContext is FilaCompraNueva fila) _renglones.Remove(fila);
        ActualizarTotal();
    }

    private void Limpiar_Click(object boton, RoutedEventArgs evento) => LimpiarCompra();

    private void LimpiarCompra()
    {
        _renglones.Clear();
        AgregarRenglon();
        AgregarRenglon();
        ListaProveedores.SelectedItem = SinProveedor;
        TxtFactura.Text = "";
        TxtNotas.Text = "";
        ActualizarTotal();
    }

    private async void Registrar_Click(object boton, RoutedEventArgs evento)
    {
        BtnRegistrar.IsEnabled = false;
        try
        {
            var capturados = _renglones.Where(r => r.Clave is not null || !string.IsNullOrWhiteSpace(r.Cantidad)).ToList();
            if (capturados.Any(r => r.Clave is null)) throw new InvalidOperationException("Elige el artículo en todos los renglones.");
            if (capturados.Any(r => r.CantidadLeida is null)) throw new InvalidOperationException("Escribe la cantidad en todos los renglones.");
            if (capturados.Any(r => r.CostoLeido is null)) throw new InvalidOperationException("Escribe el costo por unidad en todos los renglones.");

            var renglones = capturados.Select(r =>
            {
                var articulo = Articulos.First(a => a.Clave == r.Clave);
                return new RenglonCompraNuevo(articulo.InsumoId, articulo.ProductoId, r.CantidadLeida!.Value, r.CostoLeido!.Value);
            }).ToList();

            var compra = await _compras.RegistrarCompraAsync(
                new DatosCompra(ListaProveedores.SelectedItem is Proveedor { Id: > 0 } elegido ? elegido.Id : null, TxtFactura.Text, TxtNotas.Text, renglones), Sesion.Usuario!.Id);
            Avisos.Exito(TxtMensaje, $"Compra #{compra.Id} registrada por {Numeros.Dinero(compra.Total)}. Ya se sumó al inventario.");
            await CargarArticulosAsync();
            LimpiarCompra();
            await BuscarAsync();
            await (VentanaPrincipal.Actual?.CargarAlertasAsync() ?? Task.CompletedTask);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            BtnRegistrar.IsEnabled = true;
        }
    }
}
