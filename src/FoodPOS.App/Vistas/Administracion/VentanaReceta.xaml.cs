using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

/// <summary>Un renglón editable de la receta; avisa cuando cambia para recalcular el costo.</summary>
public class FilaReceta : INotifyPropertyChanged
{
    private int? _insumoId;
    private string _cantidad = "";
    private readonly Func<int?, Insumo?> _buscar;

    public FilaReceta(Func<int?, Insumo?> buscar) => _buscar = buscar;

    public int? InsumoId
    {
        get => _insumoId;
        set { _insumoId = value; Avisar(); Avisar(nameof(Unidad)); Avisar(nameof(Costo)); }
    }

    public string Cantidad
    {
        get => _cantidad;
        set { _cantidad = value; Avisar(); Avisar(nameof(Costo)); }
    }

    public Insumo? Insumo => _buscar(InsumoId);
    public string Unidad => Insumo?.Unidad ?? "";
    public decimal? CantidadLeida => Numeros.IntentarLeerDecimal(Cantidad, out var valor) ? valor : null;
    public decimal CostoValor => (CantidadLeida ?? 0) * (Insumo?.CostoUnitario ?? 0);
    public string Costo => Insumo is null || CantidadLeida is null ? "—" : Numeros.Dinero(CostoValor);

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Avisar([CallerMemberName] string? propiedad = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));
}

public partial class VentanaReceta : Window
{
    private readonly ServicioInsumos _insumos = App.Servicios.GetRequiredService<ServicioInsumos>();
    private readonly Producto _producto;
    private readonly ObservableCollection<FilaReceta> _renglones = new();

    /// <summary>Lista para los ComboBox de cada renglón (se enlaza desde el XAML).</summary>
    public List<Insumo> Insumos { get; private set; } = new();

    public VentanaReceta(Producto producto)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        _producto = producto;
        DataContext = this;
        Title = $"Receta de {producto.Nombre}";
        TxtTitulo.Text = $"Receta de {producto.Nombre}";
        ListaRenglones.ItemsSource = _renglones;
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync()
    {
        try
        {
            Insumos = await _insumos.ObtenerInsumosAsync();
            var receta = await _insumos.ObtenerRecetaAsync(_producto.Id);
            // Un insumo desactivado que sigue en la receta también debe aparecer en la lista.
            foreach (var renglon in receta.Where(r => Insumos.All(i => i.Id != r.InsumoId)))
                Insumos.Add(renglon.Insumo!);
            ListaRenglones.ItemsSource = null;
            ListaRenglones.ItemsSource = _renglones;

            foreach (var renglon in receta)
                AgregarFila(renglon.InsumoId, Numeros.Cantidad(renglon.Cantidad));
            if (_renglones.Count == 0) AgregarFila(null, "");
            if (Insumos.Count == 0)
                TxtError.Text = "Todavía no hay insumos. Créalos primero en Administración → Insumos.";
            ActualizarResumen();
        }
        catch (Exception error)
        {
            TxtError.Text = error.Message;
        }
    }

    private void AgregarFila(int? insumoId, string cantidad)
    {
        var fila = new FilaReceta(id => Insumos.FirstOrDefault(i => i.Id == id)) { InsumoId = insumoId, Cantidad = cantidad };
        fila.PropertyChanged += (_, _) => ActualizarResumen();
        _renglones.Add(fila);
    }

    private void ActualizarResumen()
    {
        var costo = Math.Round(_renglones.Sum(r => r.CostoValor), 2);
        // El precio incluye IVA: el margen se calcula sobre el precio sin impuesto.
        var precioSinIva = _producto.Precio / (1 + _producto.TasaImpuesto);
        var margen = precioSinIva == 0 ? 0 : (precioSinIva - costo) / precioSinIva * 100;
        TxtResumen.Text = $"Costo por unidad: {Numeros.Dinero(costo)}   ·   Precio: {Numeros.Dinero(_producto.Precio)} " +
                          $"({Numeros.Dinero(Math.Round(precioSinIva, 2))} sin IVA)   ·   Margen: {margen:0}%";
    }

    private void Agregar_Click(object boton, RoutedEventArgs evento) => AgregarFila(null, "");

    private void Quitar_Click(object boton, RoutedEventArgs evento)
    {
        if (((FrameworkElement)boton).DataContext is FilaReceta fila) _renglones.Remove(fila);
        ActualizarResumen();
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        TxtError.Text = "";
        try
        {
            // Los renglones vacíos se ignoran; los incompletos se reportan.
            var capturados = _renglones.Where(r => r.InsumoId is not null || !string.IsNullOrWhiteSpace(r.Cantidad)).ToList();
            if (capturados.Any(r => r.InsumoId is null)) throw new InvalidOperationException("Elige el insumo en todos los renglones.");
            if (capturados.Any(r => r.CantidadLeida is null)) throw new InvalidOperationException("Escribe una cantidad válida en todos los renglones.");

            BtnGuardar.IsEnabled = false;
            await _insumos.GuardarRecetaAsync(_producto.Id,
                capturados.Select(r => new IngredienteReceta(r.InsumoId!.Value, r.CantidadLeida!.Value)), Sesion.Usuario!.Id);
            DialogResult = true;
        }
        catch (Exception error)
        {
            TxtError.Text = FoodPOS.Data.ErroresBaseDatos.MensajeAmigable(error);
            BtnGuardar.IsEnabled = true;
        }
    }
}
