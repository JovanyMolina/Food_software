using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaProveedor(string Nombre, string Contacto, string Telefono, int Compras, string Total, string Ultima, bool Activo, Proveedor Proveedor);

/// <summary>Catálogo de proveedores.</summary>
public partial class VistaProveedores : UserControl
{
    private readonly ServicioProveedores _proveedores = App.Servicios.GetRequiredService<ServicioProveedores>();
    private Proveedor? _enEdicion; // null = nuevo

    public VistaProveedores()
    {
        InitializeComponent();
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync(int? seleccionarId = null)
    {
        try
        {
            var lista = await _proveedores.ObtenerResumenAsync(ChkInactivos.IsChecked == true);
            var filas = lista.Select(r => new FilaProveedor(
                r.Proveedor.Nombre, r.Proveedor.Contacto ?? "", r.Proveedor.Telefono ?? "", r.Compras,
                r.Compras == 0 ? "" : Numeros.Dinero(r.TotalComprado),
                r.UltimaCompra?.ToLocalTime().ToString("dd/MM/yyyy") ?? "", r.Proveedor.Activo, r.Proveedor)).ToList();
            TablaProveedores.ItemsSource = null;
            TablaProveedores.ItemsSource = filas;
            if (seleccionarId is not null)
                TablaProveedores.SelectedItem = filas.FirstOrDefault(f => f.Proveedor.Id == seleccionarId);
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    private async void Inactivos_Click(object casilla, RoutedEventArgs evento) => await CargarAsync();

    private void Tabla_Seleccion(object tabla, SelectionChangedEventArgs evento)
    {
        if (TablaProveedores.SelectedItem is not FilaProveedor fila) return;
        var p = fila.Proveedor;
        _enEdicion = p;
        TxtTituloFormulario.Text = "Editar proveedor";
        TxtNombre.Text = p.Nombre;
        TxtContacto.Text = p.Contacto ?? "";
        TxtTelefono.Text = p.Telefono ?? "";
        TxtCorreo.Text = p.Correo ?? "";
        TxtRfc.Text = p.Rfc ?? "";
        TxtNotas.Text = p.Notas ?? "";
        ChkActivo.IsChecked = p.Activo;
        Avisos.Limpiar(TxtMensaje);
    }

    private void Nuevo_Click(object boton, RoutedEventArgs evento)
    {
        _enEdicion = null;
        TablaProveedores.SelectedItem = null;
        TxtTituloFormulario.Text = "Nuevo proveedor";
        foreach (var caja in new[] { TxtNombre, TxtContacto, TxtTelefono, TxtCorreo, TxtRfc, TxtNotas }) caja.Text = "";
        ChkActivo.IsChecked = true;
        Avisos.Limpiar(TxtMensaje);
        TxtNombre.Focus();
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            var guardado = await _proveedores.GuardarAsync(new DatosProveedor(_enEdicion?.Id ?? 0, TxtNombre.Text, TxtContacto.Text,
                TxtTelefono.Text, TxtCorreo.Text, TxtRfc.Text, TxtNotas.Text, ChkActivo.IsChecked == true), Sesion.Usuario!.Id);
            await CargarAsync(guardado.Id);
            Avisos.Exito(TxtMensaje, "Proveedor guardado.");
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
