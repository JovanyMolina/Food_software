using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

/// <summary>Una fila de la tabla de productos, ya con los textos listos para mostrar.</summary>
public record FilaProducto(int Id, string Nombre, string Categoria, string Precio, string Costo, string Existencia, string Minimo, bool Activo, bool StockBajo);

/// <summary>Un renglón editable de modificador. Se usa texto en el precio para validar al guardar.</summary>
public class FilaModificador
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public string PrecioExtra { get; set; } = "0";
}

public partial class VistaProductos : UserControl
{
    private readonly ServicioCatalogo _catalogo = App.Servicios.GetRequiredService<ServicioCatalogo>();
    private readonly ServicioInventario _inventario = App.Servicios.GetRequiredService<ServicioInventario>();
    private readonly ServicioInsumos _insumos = App.Servicios.GetRequiredService<ServicioInsumos>();

    private static readonly Categoria TodasLasCategorias = new() { Id = 0, Nombre = "Todas las categorías" };
    private static readonly string[] Unidades = { "pza", "botella", "lata", "kg", "g", "lt", "ml", "caja", "paquete" };

    private Producto? _productoEnEdicion; // null = nuevo
    private bool _seleccionDesdeCodigo;
    private readonly ObservableCollection<FilaModificador> _modificadores = new();
    private readonly DispatcherTimer _esperaBusqueda = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public VistaProductos()
    {
        InitializeComponent();
        ListaModificadores.ItemsSource = _modificadores;
        ListaUnidades.ItemsSource = Unidades;
        // La búsqueda espera a que dejes de teclear para no consultar la BD en cada letra.
        _esperaBusqueda.Tick += async (_, _) => { _esperaBusqueda.Stop(); await CargarProductosAsync(); };
        Loaded += async (_, _) =>
        {
            await CargarCategoriasAsync();
            await CargarProductosAsync();
            LimpiarFormulario();
        };
    }

    // ===================== Lista =====================

    private async Task CargarCategoriasAsync()
    {
        try
        {
            var categorias = await _catalogo.ObtenerCategoriasAsync(incluirInactivas: true);
            ListaCategorias.ItemsSource = categorias;
            FiltroCategorias.ItemsSource = new[] { TodasLasCategorias }.Concat(categorias).ToList();
            FiltroCategorias.SelectedIndex = 0;
            if (categorias.Count == 0)
                Avisos.Error(TxtMensaje, "Primero crea al menos una categoría (menú Categorías).");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async Task CargarProductosAsync(int? seleccionarId = null)
    {
        try
        {
            var categoria = FiltroCategorias.SelectedItem as Categoria;
            var productos = await _catalogo.ObtenerProductosAsync(
                categoria is null || categoria.Id == 0 ? null : categoria.Id,
                TxtBuscar.Text,
                ChkInactivos.IsChecked == true);
            var costos = await _insumos.ObtenerCostosDeRecetasAsync();

            var filas = productos.Select(p => new FilaProducto(
                p.Id,
                p.Nombre,
                p.Categoria?.Nombre ?? "",
                Numeros.Dinero(p.Precio),
                costos.TryGetValue(p.Id, out var costo) ? Numeros.Dinero(costo) : "—",
                p.ControlarInventario ? $"{Numeros.Cantidad(p.Existencia)} {p.UnidadMedida}" : "—",
                p.ControlarInventario ? Numeros.Cantidad(p.StockMinimo) : "",
                p.Activo,
                p.ControlarInventario && p.Existencia <= p.StockMinimo)).ToList();

            // Seleccionar la fila desde el código no debe volver a cargar el formulario.
            _seleccionDesdeCodigo = true;
            TablaProductos.ItemsSource = filas;
            if (seleccionarId is not null)
                TablaProductos.SelectedItem = filas.FirstOrDefault(f => f.Id == seleccionarId);
            _seleccionDesdeCodigo = false;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private void Buscar_Cambio(object caja, TextChangedEventArgs evento)
    {
        TxtMarcaBuscar.Visibility = TxtBuscar.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _esperaBusqueda.Stop();
        _esperaBusqueda.Start();
    }

    private async void Filtro_Cambio(object control, RoutedEventArgs evento)
    {
        if (IsLoaded) await CargarProductosAsync();
    }

    private async void Tabla_SeleccionCambio(object tabla, SelectionChangedEventArgs evento)
    {
        if (_seleccionDesdeCodigo || TablaProductos.SelectedItem is not FilaProducto fila) return;
        try
        {
            var producto = await _catalogo.ObtenerProductoAsync(fila.Id);
            if (producto is null) { Avisos.Error(TxtMensaje, "El producto ya no existe."); return; }
            LlenarFormulario(producto);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    // ===================== Formulario =====================

    private void LlenarFormulario(Producto producto)
    {
        _productoEnEdicion = producto;
        TxtTituloFormulario.Text = "Editar producto";
        TxtNombre.Text = producto.Nombre;
        ListaCategorias.SelectedValue = producto.CategoriaId;
        TxtPrecio.Text = producto.Precio.ToString("0.00", CultureInfo.InvariantCulture);
        ListaIva.SelectedItem = ListaIva.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(opcion => decimal.Parse((string)opcion.Tag, CultureInfo.InvariantCulture) == producto.TasaImpuesto)
            ?? ListaIva.Items[0];
        ChkActivo.IsChecked = producto.Activo;

        ChkControlarInventario.IsChecked = producto.ControlarInventario;
        TxtExistenciaInicial.Text = "0";
        TxtExistenciaActual.Text = $"{Numeros.Cantidad(producto.Existencia)} {producto.UnidadMedida}";
        TxtStockMinimo.Text = Numeros.Cantidad(producto.StockMinimo);
        ListaUnidades.Text = producto.UnidadMedida;
        ActualizarPanelInventario();
        BtnReceta.IsEnabled = true;
        _ = MostrarResumenRecetaAsync(producto);

        _modificadores.Clear();
        foreach (var modificador in producto.Modificadores)
            _modificadores.Add(new FilaModificador
            {
                Id = modificador.Id,
                Nombre = modificador.Nombre,
                PrecioExtra = modificador.PrecioExtra.ToString("0.00", CultureInfo.InvariantCulture),
            });

        Avisos.Limpiar(TxtMensaje);
    }

    private void LimpiarFormulario()
    {
        _productoEnEdicion = null;
        TablaProductos.SelectedItem = null;
        TxtTituloFormulario.Text = "Nuevo producto";
        TxtNombre.Text = "";
        // Si hay un filtro de categoría, el producto nuevo se propone en esa categoría.
        ListaCategorias.SelectedValue = FiltroCategorias.SelectedItem is Categoria { Id: > 0 } filtro ? filtro.Id : null;
        TxtPrecio.Text = "";
        ListaIva.SelectedIndex = 0;
        ChkActivo.IsChecked = true;
        ChkControlarInventario.IsChecked = false;
        TxtExistenciaInicial.Text = "0";
        TxtStockMinimo.Text = "0";
        ListaUnidades.Text = "pza";
        ActualizarPanelInventario();
        BtnReceta.IsEnabled = false;
        TxtResumenReceta.Text = "Guarda el producto para poder agregarle su receta.";
        _modificadores.Clear();
        Avisos.Limpiar(TxtMensaje);
    }

    // ===================== Receta =====================

    private async Task MostrarResumenRecetaAsync(Producto producto)
    {
        try
        {
            var receta = await _insumos.ObtenerRecetaAsync(producto.Id);
            if (_productoEnEdicion?.Id != producto.Id) return; // ya se eligió otro
            TxtResumenReceta.Text = receta.Count == 0
                ? "Sin receta: al venderlo no se descuenta ningún insumo."
                : string.Join(", ", receta.Select(r => $"{Numeros.Cantidad(r.Cantidad)} {r.Insumo!.Unidad} {r.Insumo.Nombre}")) +
                  $". Costo: {Numeros.Dinero(ServicioInsumos.CostoReceta(receta))}";
        }
        catch (Exception error)
        {
            TxtResumenReceta.Text = error.Message;
        }
    }

    private async void Receta_Click(object boton, RoutedEventArgs evento)
    {
        if (_productoEnEdicion is null) return;
        var idProducto = _productoEnEdicion.Id;
        if (new VentanaReceta(_productoEnEdicion).ShowDialog() != true) return;
        await CargarProductosAsync(seleccionarId: idProducto);
        await RecargarProductoEnEdicionAsync(idProducto);
        Avisos.Exito(TxtMensaje, "Receta guardada.");
    }

    private void Nuevo_Click(object boton, RoutedEventArgs evento)
    {
        LimpiarFormulario();
        TxtNombre.Focus();
    }

    private void ControlarInventario_Cambio(object casilla, RoutedEventArgs evento) => ActualizarPanelInventario();

    /// <summary>
    /// - Casilla apagada: no se muestra nada de inventario.
    /// - Producto que YA controlaba inventario: se ve la existencia y los botones de entrada/ajuste.
    /// - Producto nuevo, o que apenas se va a activar: se pide la existencia con la que arranca.
    /// </summary>
    private void ActualizarPanelInventario()
    {
        var activada = ChkControlarInventario.IsChecked == true;
        var yaControlaba = _productoEnEdicion?.ControlarInventario == true;

        PanelInventario.Visibility = activada ? Visibility.Visible : Visibility.Collapsed;
        PanelExistenciaActual.Visibility = activada && yaControlaba ? Visibility.Visible : Visibility.Collapsed;
        PanelExistenciaInicial.Visibility = activada && !yaControlaba ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AgregarModificador_Click(object boton, RoutedEventArgs evento) =>
        _modificadores.Add(new FilaModificador());

    private void QuitarModificador_Click(object boton, RoutedEventArgs evento)
    {
        if (((Button)boton).DataContext is FilaModificador fila) _modificadores.Remove(fila);
    }

    private DatosProducto LeerFormulario()
    {
        var controlar = ChkControlarInventario.IsChecked == true;
        return new DatosProducto
        {
            Id = _productoEnEdicion?.Id ?? 0,
            CategoriaId = ListaCategorias.SelectedValue as int? ?? 0,
            Nombre = TxtNombre.Text,
            Precio = Numeros.LeerDecimal(TxtPrecio.Text, "Precio"),
            TasaImpuesto = decimal.Parse((string)((ComboBoxItem)ListaIva.SelectedItem).Tag, CultureInfo.InvariantCulture),
            Activo = ChkActivo.IsChecked == true,
            ControlarInventario = controlar,
            ExistenciaInicial = controlar ? Numeros.LeerDecimal(TxtExistenciaInicial.Text, "Existencia actual", vacioEsCero: true) : 0,
            StockMinimo = controlar ? Numeros.LeerDecimal(TxtStockMinimo.Text, "Avisar cuando queden", vacioEsCero: true) : 0,
            UnidadMedida = ListaUnidades.Text,
            Modificadores = _modificadores
                .Where(m => !string.IsNullOrWhiteSpace(m.Nombre) || m.Id != 0)
                .Select(m => new DatosModificador(m.Id, m.Nombre, Numeros.LeerDecimal(m.PrecioExtra, $"Precio de {m.Nombre}", vacioEsCero: true)))
                .ToList(),
        };
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            var datos = LeerFormulario();
            var producto = await _catalogo.GuardarProductoAsync(datos, Sesion.Usuario!.Id);
            await CargarProductosAsync(seleccionarId: producto.Id);
            await RecargarProductoEnEdicionAsync(producto.Id);
            Avisos.Exito(TxtMensaje, "Producto guardado.");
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

    // ===================== Movimientos de inventario =====================

    private async void Entrada_Click(object boton, RoutedEventArgs evento)
    {
        if (_productoEnEdicion is null) return;
        var ventana = new VentanaCantidad(
            $"Entrada de {_productoEnEdicion.Nombre}",
            "Registra lo que compraste o surtiste. Se SUMA a la existencia.",
            $"Cantidad que entra ({_productoEnEdicion.UnidadMedida})");
        if (ventana.ShowDialog() != true) return;

        await EjecutarMovimientoAsync(() =>
            _inventario.AgregarEntradaAsync(_productoEnEdicion.Id, ventana.Cantidad, Sesion.Usuario!.Id, ventana.Nota ?? "Entrada"),
            "Entrada registrada.");
    }

    private async void Ajuste_Click(object boton, RoutedEventArgs evento)
    {
        if (_productoEnEdicion is null) return;
        var ventana = new VentanaCantidad(
            $"Ajustar conteo de {_productoEnEdicion.Nombre}",
            "Escribe cuántos hay REALMENTE después de contarlos. La existencia quedará exactamente en ese número.",
            $"Existencia contada ({_productoEnEdicion.UnidadMedida})",
            permitirCero: true);
        if (ventana.ShowDialog() != true) return;

        await EjecutarMovimientoAsync(() =>
            _inventario.AjustarAConteoAsync(_productoEnEdicion.Id, ventana.Cantidad, Sesion.Usuario!.Id, ventana.Nota ?? "Conteo físico"),
            "Existencia ajustada.");
    }

    private async Task EjecutarMovimientoAsync(Func<Task<decimal?>> movimiento, string mensajeExito)
    {
        try
        {
            var idProducto = _productoEnEdicion!.Id;
            var resultado = await movimiento();
            if (resultado is null)
            {
                Avisos.Error(TxtMensaje, "Este producto ya no controla inventario. Recárgalo.");
                return;
            }
            await CargarProductosAsync(seleccionarId: idProducto);
            await RecargarProductoEnEdicionAsync(idProducto);
            Avisos.Exito(TxtMensaje, $"{mensajeExito} Existencia: {Numeros.Cantidad(resultado.Value)}");
            await RefrescarAlertasAsync();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async Task RecargarProductoEnEdicionAsync(int idProducto)
    {
        var producto = await _catalogo.ObtenerProductoAsync(idProducto);
        if (producto is not null) LlenarFormulario(producto);
    }

    private static Task RefrescarAlertasAsync() =>
        VentanaPrincipal.Actual?.CargarAlertasAsync() ?? Task.CompletedTask;
}
