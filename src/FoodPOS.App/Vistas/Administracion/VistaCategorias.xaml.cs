using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public partial class VistaCategorias : UserControl
{
    private readonly ServicioCatalogo _catalogo = App.Servicios.GetRequiredService<ServicioCatalogo>();
    private int _idEnEdicion; // 0 = nueva

    public VistaCategorias()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            var categorias = await _catalogo.ObtenerCategoriasAsync(ChkInactivas.IsChecked == true);
            TablaCategorias.ItemsSource = categorias;
            if (seleccionarId is not null)
                TablaCategorias.SelectedItem = categorias.FirstOrDefault(c => c.Id == seleccionarId);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void Filtro_Cambio(object casilla, RoutedEventArgs evento) => await CargarAsync();

    private void Tabla_SeleccionCambio(object tabla, SelectionChangedEventArgs evento)
    {
        if (TablaCategorias.SelectedItem is not Categoria categoria) return;
        _idEnEdicion = categoria.Id;
        TxtTituloFormulario.Text = "Editar categoría";
        TxtNombre.Text = categoria.Nombre;
        TxtOrden.Text = categoria.Orden.ToString();
        ChkActiva.IsChecked = categoria.Activo;
        ChkCocina.IsChecked = categoria.EnviarACocina;
        Avisos.Limpiar(TxtMensaje);
    }

    private void Nueva_Click(object boton, RoutedEventArgs evento)
    {
        _idEnEdicion = 0;
        TablaCategorias.SelectedItem = null;
        TxtTituloFormulario.Text = "Nueva categoría";
        TxtNombre.Text = "";
        TxtOrden.Text = "0";
        ChkActiva.IsChecked = true;
        ChkCocina.IsChecked = true;
        Avisos.Limpiar(TxtMensaje);
        TxtNombre.Focus();
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            var orden = Numeros.LeerEntero(TxtOrden.Text, "Orden", vacioEsCero: true);
            var categoria = await _catalogo.GuardarCategoriaAsync(_idEnEdicion, TxtNombre.Text, orden,
                ChkActiva.IsChecked == true, Sesion.Usuario!.Id, ChkCocina.IsChecked == true);
            await CargarAsync(seleccionarId: categoria.Id);
            Avisos.Exito(TxtMensaje, "Categoría guardada.");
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
}
