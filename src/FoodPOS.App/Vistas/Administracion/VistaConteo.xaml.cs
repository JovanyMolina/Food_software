using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

/// <summary>Un renglón de la hoja de conteo; recalcula la diferencia al escribir.</summary>
public class FilaConteo : INotifyPropertyChanged
{
    private string _contado = "";

    public FilaConteo(ArticuloInventario articulo) => Articulo = articulo;

    public ArticuloInventario Articulo { get; }
    public string Nombre => Articulo.Nombre;
    public string Tipo => Articulo.Tipo;
    public string NombreAccesible => $"Contado {Articulo.Nombre}";
    public string Esperado => $"{Numeros.Cantidad(Articulo.Existencia)} {Articulo.Unidad}";

    public string Contado
    {
        get => _contado;
        set
        {
            _contado = value;
            foreach (var propiedad in new[] { nameof(Contado), nameof(Diferencia), nameof(Valor), nameof(Faltante) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));
        }
    }

    /// <summary>null = no se contó (vacío) o no es un número.</summary>
    public decimal? ContadoLeido => Numeros.IntentarLeerDecimal(Contado, out var v) ? v : null;
    public bool Capturado => !string.IsNullOrWhiteSpace(Contado);
    public decimal DiferenciaValor => ContadoLeido is null ? 0 : ContadoLeido.Value - Articulo.Existencia;
    public decimal ValorDiferencia => Math.Round(DiferenciaValor * Articulo.CostoUnitario, 2);
    public string Diferencia => ContadoLeido is null ? "" : (DiferenciaValor > 0 ? "+" : "") + Numeros.Cantidad(DiferenciaValor);
    public string Valor => ContadoLeido is null || Articulo.CostoUnitario == 0 ? "" : (ValorDiferencia > 0 ? "+" : "") + Numeros.Dinero(ValorDiferencia);
    public bool Faltante => DiferenciaValor < 0;

    public event PropertyChangedEventHandler? PropertyChanged;
}

public record FilaHistorialConteo(int Id, string Fecha, string Usuario, int Articulos, int ConDiferencia, string Valor, string Notas);

/// <summary>Hoja de conteo físico de insumos y productos con inventario.</summary>
public partial class VistaConteo : UserControl
{
    private readonly ServicioCompras _compras = App.Servicios.GetRequiredService<ServicioCompras>();
    private List<FilaConteo> _filas = new();

    public VistaConteo()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync()
    {
        try
        {
            var articulos = await _compras.ObtenerArticulosAsync();
            _filas = articulos.Select(a => new FilaConteo(a)).ToList();
            foreach (var fila in _filas) fila.PropertyChanged += (_, _) => ActualizarResumen();
            Filtrar();
            ActualizarResumen();
            if (_filas.Count == 0) Avisos.Error(TxtMensaje, "No hay nada que contar: crea insumos o activa Controlar inventario en algún producto.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void Buscar_Cambio(object caja, TextChangedEventArgs evento)
    {
        TxtMarcaBuscar.Visibility = string.IsNullOrEmpty(TxtBuscar.Text) ? Visibility.Visible : Visibility.Collapsed;
        Filtrar();
    }

    /// <summary>El filtro solo oculta renglones: lo ya capturado se conserva.</summary>
    private void Filtrar()
    {
        var texto = TxtBuscar.Text.Trim();
        TablaConteo.ItemsSource = texto.Length == 0 ? _filas
            : _filas.Where(f => f.Nombre.Contains(texto, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void ActualizarResumen()
    {
        var capturados = _filas.Where(f => f.Capturado).ToList();
        var conDiferencia = capturados.Count(f => f.ContadoLeido is not null && f.DiferenciaValor != 0);
        var valor = capturados.Sum(f => f.ValorDiferencia);
        TxtResumen.Text = $"Contados: {capturados.Count} de {_filas.Count}   ·   Con diferencia: {conDiferencia}   ·   " +
                          $"Valor de la diferencia: {(valor > 0 ? "+" : "")}{Numeros.Dinero(valor)}";
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        Avisos.Limpiar(TxtMensaje);
        var capturados = _filas.Where(f => f.Capturado).ToList();
        var invalido = capturados.FirstOrDefault(f => f.ContadoLeido is null || f.ContadoLeido < 0);
        if (invalido is not null)
        {
            Avisos.Error(TxtMensaje, $"Revisa lo contado de \"{invalido.Nombre}\": debe ser un número igual o mayor a cero.");
            return;
        }
        if (capturados.Count == 0)
        {
            Avisos.Error(TxtMensaje, "Escribe al menos una cantidad contada.");
            return;
        }

        var respuesta = MessageBox.Show(
            $"Se ajustará la existencia de {capturados.Count} artículos a lo contado. ¿Guardar el conteo?",
            "Conteo físico", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) return;

        BtnGuardar.IsEnabled = false;
        try
        {
            var conteo = await _compras.RegistrarConteoAsync(TxtNotas.Text,
                capturados.Select(f => new RenglonConteoNuevo(f.Articulo.InsumoId, f.Articulo.ProductoId, f.ContadoLeido!.Value)),
                Sesion.Usuario!.Id);
            var valor = conteo.Renglones.Sum(r => r.Diferencia * r.CostoUnitario);
            TxtNotas.Text = "";
            await CargarAsync();
            Avisos.Exito(TxtMensaje, $"Conteo #{conteo.Id} guardado: {conteo.Renglones.Count(r => r.Diferencia != 0)} artículos ajustados " +
                                     $"(diferencia {(valor > 0 ? "+" : "")}{Numeros.Dinero(Math.Round(valor, 2))}).");
            if (PanelHistorial.IsExpanded) await CargarHistorialAsync();
            await (VentanaPrincipal.Actual?.CargarAlertasAsync() ?? Task.CompletedTask);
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

    private async void Historial_Expandido(object panel, RoutedEventArgs evento) => await CargarHistorialAsync();

    private async Task CargarHistorialAsync()
    {
        try
        {
            var conteos = await _compras.ObtenerConteosAsync();
            TablaHistorial.ItemsSource = conteos.Select(c =>
            {
                var valor = Math.Round(c.Renglones.Sum(r => r.Diferencia * r.CostoUnitario), 2);
                return new FilaHistorialConteo(c.Id, c.Fecha.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), c.Usuario?.Nombre ?? "",
                    c.Renglones.Count, c.Renglones.Count(r => r.Diferencia != 0), (valor > 0 ? "+" : "") + Numeros.Dinero(valor), c.Notas ?? "");
            }).ToList();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }
}
