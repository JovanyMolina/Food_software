using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Servicios;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record FilaRespaldo(string Fecha, string Nombre, string Tamano);

/// <summary>
/// Estado de los respaldos de ESTA PC. La configuración (carpeta, automático, cada cuántas horas)
/// está en appsettings.Local.json → "Respaldos", porque normalmente solo la PC servidor respalda.
/// </summary>
public partial class VistaRespaldos : UserControl
{
    private readonly ServicioRespaldos _respaldos = App.Servicios.GetRequiredService<ServicioRespaldos>();

    public VistaRespaldos()
    {
        InitializeComponent();
        TxtTituloEstado.Text = $"Respaldos de esta PC ({Sesion.Terminal.Nombre})";
        Loaded += (_, _) => Cargar();
    }

    private void Cargar()
    {
        var opciones = _respaldos.Opciones;
        TxtAutomatico.Text = opciones.Automatico
            ? $"Encendido: cada {opciones.CadaHoras} horas mientras FoodPOS esté abierto en esta PC. Se guardan los últimos {opciones.Conservar}."
            : "Apagado en esta PC. Se enciende en appsettings.Local.json → Respaldos → Automatico (normalmente solo en la PC servidor).";
        TxtCarpeta.Text = opciones.CarpetaEfectiva;
        TxtCopia.Text = string.IsNullOrWhiteSpace(opciones.CarpetaCopia) ? "No configurada" : opciones.CarpetaCopia;

        var pgDump = _respaldos.UbicarPgDump();
        TxtPgDump.Text = pgDump is null
            ? "No encontrado. Instala PostgreSQL en esta PC o configura la ruta en appsettings.Local.json → Respaldos → PgDump."
            : (pgDump + " " + opciones.PgDumpArgumentos).Trim();
        TxtPgDump.Foreground = (Brush)FindResource(pgDump is null ? "Alerta" : "TextoOscuro");
        BtnRespaldar.IsEnabled = pgDump is not null;

        var lista = _respaldos.ListarRespaldos();
        var ultimo = lista.FirstOrDefault();
        if (ultimo is null)
        {
            TxtUltimo.Text = "Nunca";
            TxtUltimo.Foreground = (Brush)FindResource("Alerta");
        }
        else
        {
            var horas = (DateTime.UtcNow - ultimo.Fecha).TotalHours;
            TxtUltimo.Text = $"{ultimo.Fecha.ToLocalTime():dddd dd/MM/yyyy HH:mm} ({Hace(horas)})";
            // Más de 2 días sin respaldo se marca en rojo.
            TxtUltimo.Foreground = (Brush)FindResource(horas > 48 ? "Alerta" : "Exito");
        }

        TxtUltimoError.Text = _respaldos.UltimoError is null ? "" : $"Último intento con problema: {_respaldos.UltimoError}";
        TablaRespaldos.ItemsSource = lista.Select(r => new FilaRespaldo(
            r.Fecha.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), r.Nombre, Tamano(r.Bytes))).ToList();
    }

    private static string Hace(double horas) => horas switch
    {
        < 1 => "hace menos de una hora",
        < 24 => $"hace {(int)horas} h",
        _ => $"hace {(int)(horas / 24)} días",
    };

    private static string Tamano(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes / 1024.0 / 1024.0:0.0} MB",
    };

    private async void Respaldar_Click(object boton, RoutedEventArgs evento)
    {
        BtnRespaldar.IsEnabled = false;
        Avisos.Exito(TxtMensaje, "Respaldando… puede tardar unos segundos.");
        try
        {
            var respaldo = await Task.Run(() => _respaldos.RespaldarAsync(Sesion.Usuario!.Id, Sesion.Terminal.Id));
            Avisos.Exito(TxtMensaje, $"Respaldo listo: {respaldo.Nombre} ({Tamano(respaldo.Bytes)}).");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            Cargar();
        }
    }

    private void AbrirCarpeta_Click(object boton, RoutedEventArgs evento)
    {
        try
        {
            var carpeta = _respaldos.Opciones.CarpetaEfectiva;
            Directory.CreateDirectory(carpeta);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{carpeta}\"") { UseShellExecute = true });
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }
}
