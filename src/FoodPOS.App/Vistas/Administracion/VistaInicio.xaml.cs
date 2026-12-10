using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public partial class VistaInicio : UserControl
{
    private readonly ServicioCatalogo _catalogo = App.Servicios.GetRequiredService<ServicioCatalogo>();
    private readonly ServicioMesas _mesas = App.Servicios.GetRequiredService<ServicioMesas>();

    public VistaInicio()
    {
        InitializeComponent();
        var hora = DateTime.Now.Hour;
        var saludo = hora < 12 ? "Buenos días" : hora < 19 ? "Buenas tardes" : "Buenas noches";
        TxtSaludo.Text = $"{saludo}, {Sesion.Usuario!.Nombre}";
        Loaded += async (_, _) => await CargarResumenAsync();
    }

    private async Task CargarResumenAsync()
    {
        try
        {
            var productos = await _catalogo.ObtenerProductosAsync();
            TxtProductos.Text = productos.Count.ToString();
            TxtConInventario.Text = productos.Count(p => p.ControlarInventario).ToString();
            TxtCategorias.Text = (await _catalogo.ObtenerCategoriasAsync()).Count.ToString();
            TxtMesas.Text = (await _mesas.ObtenerMesasAsync()).Count.ToString();
        }
        catch (Exception error)
        {
            Avisos.Error(TxtError, error);
        }
    }
}
