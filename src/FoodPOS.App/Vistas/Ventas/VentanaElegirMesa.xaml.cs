using System.Windows;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Ventas;

public partial class VentanaElegirMesa : Window
{
    public Mesa? MesaElegida { get; private set; }

    public VentanaElegirMesa(int? mesaActualId)
    {
        InitializeComponent();
        Owner = Application.Current.MainWindow;
        Loaded += async (_, _) =>
        {
            try
            {
                var mesas = await App.Servicios.GetRequiredService<ServicioMesas>().ObtenerMesasAsync();
                var ocupadas = (await App.Servicios.GetRequiredService<ServicioPedidos>().ObtenerPedidosAbiertosAsync())
                    .Where(p => p.MesaId is not null).Select(p => p.MesaId!.Value).ToHashSet();
                var libres = mesas.Where(m => m.Id != mesaActualId && !ocupadas.Contains(m.Id)).ToList();
                ListaMesas.ItemsSource = libres;
                if (libres.Count == 0) TxtError.Text = "No hay mesas libres.";
                else ListaMesas.SelectedIndex = 0;
            }
            catch (Exception error)
            {
                Avisos.Error(TxtError, error);
            }
        };
    }

    private void Aceptar_Click(object boton, RoutedEventArgs evento)
    {
        if (ListaMesas.SelectedItem is not Mesa mesa)
        {
            TxtError.Text = "Elige una mesa.";
            return;
        }
        MesaElegida = mesa;
        DialogResult = true;
    }
}
