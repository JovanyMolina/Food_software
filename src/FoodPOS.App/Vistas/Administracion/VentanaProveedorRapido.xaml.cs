using System.Windows;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

/// <summary>Alta rápida de un proveedor desde la pantalla de Compras.</summary>
public partial class VentanaProveedorRapido : Window
{
    private readonly ServicioProveedores _proveedores = App.Servicios.GetRequiredService<ServicioProveedores>();

    /// <summary>El proveedor creado (si se guardó).</summary>
    public Proveedor? Creado { get; private set; }

    public VentanaProveedorRapido(string nombreSugerido = "")
    {
        InitializeComponent();
        TxtNombre.Text = nombreSugerido;
        Loaded += (_, _) => { TxtNombre.Focus(); TxtNombre.SelectAll(); };
    }

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            Creado = await _proveedores.GuardarAsync(
                new DatosProveedor(0, TxtNombre.Text, null, TxtTelefono.Text, null, null, null), Sesion.Usuario!.Id);
            DialogResult = true;
        }
        catch (Exception error)
        {
            TxtError.Text = error is InvalidOperationException ? error.Message : "No se pudo guardar: " + error.Message;
            BtnGuardar.IsEnabled = true;
        }
    }
}
