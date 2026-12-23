using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using FoodPOS.App.Utilidades;
using FoodPOS.Data.Impresion;
using FoodPOS.Data.Servicios;
using Microsoft.Extensions.DependencyInjection;

namespace FoodPOS.App.Vistas.Administracion;

public record OpcionTipo(TipoImpresora Tipo, string Nombre);
public record OpcionAncho(int Caracteres, string Nombre);

/// <summary>Datos del negocio (para todas las PCs) e impresoras de ESTA PC.</summary>
public partial class VistaImpresion : UserControl
{
    private readonly ServicioConfiguracion _configuracion = App.Servicios.GetRequiredService<ServicioConfiguracion>();
    private readonly ServicioImpresion _impresion = App.Servicios.GetRequiredService<ServicioImpresion>();
    private List<string> _impresorasWindows = new();

    private static readonly List<OpcionTipo> Tipos = new()
    {
        new(TipoImpresora.Ninguna, "No imprimir"),
        new(TipoImpresora.Windows, "Impresora de Windows"),
        new(TipoImpresora.Red, "Impresora de red (IP)"),
        new(TipoImpresora.Archivo, "Archivo de prueba"),
    };

    private static readonly List<OpcionAncho> Anchos = new()
    {
        new(48, "80 mm (48 letras)"),
        new(42, "80 mm (42 letras)"),
        new(32, "58 mm (32 letras)"),
    };

    public VistaImpresion()
    {
        InitializeComponent();
        foreach (var lista in new[] { TipoTicket, TipoCocina })
        {
            lista.ItemsSource = Tipos;
            lista.DisplayMemberPath = nameof(OpcionTipo.Nombre);
        }
        foreach (var lista in new[] { AnchoTicket, AnchoCocina })
        {
            lista.ItemsSource = Anchos;
            lista.DisplayMemberPath = nameof(OpcionAncho.Nombre);
        }
        TxtTituloImpresoras.Text = $"Impresoras de esta PC ({Sesion.Terminal.Nombre})";
        Loaded += async (_, _) => await CargarAsync();
    }

    private async Task CargarAsync()
    {
        try
        {
            _impresorasWindows = LeerImpresorasDeWindows();

            var negocio = await _configuracion.ObtenerNegocioAsync();
            TxtNegocioNombre.Text = negocio.Nombre;
            TxtNegocioDireccion.Text = negocio.Direccion ?? "";
            TxtNegocioTelefono.Text = negocio.Telefono ?? "";
            TxtNegocioRfc.Text = negocio.Rfc ?? "";
            TxtNegocioPie.Text = negocio.MensajePie ?? "";
            TxtBanco.Text = negocio.Banco ?? "";
            TxtTitular.Text = negocio.TitularCuenta ?? "";
            TxtClabe.Text = negocio.ClabeLegible();
            ChkClabeEnCuenta.IsChecked = negocio.ClabeEnCuenta;

            var configuracion = await _configuracion.ObtenerImpresionAsync(Sesion.Terminal.Id);
            MostrarDestino(configuracion.Ticket, TipoTicket, DireccionTicket);
            MostrarDestino(configuracion.Cocina, TipoCocina, DireccionCocina);
            AnchoTicket.SelectedItem = Anchos.FirstOrDefault(a => a.Caracteres == configuracion.AnchoTicket) ?? Anchos[0];
            AnchoCocina.SelectedItem = Anchos.FirstOrDefault(a => a.Caracteres == configuracion.AnchoCocina) ?? Anchos[0];
            ChkImprimirAlCobrar.IsChecked = configuracion.ImprimirTicketAlCobrar;
            ChkAbrirCajon.IsChecked = configuracion.AbrirCajonConEfectivo;
            ChkQuitarAcentos.IsChecked = configuracion.QuitarAcentos;
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
    }

    /// <summary>Impresoras instaladas en Windows, incluidas las compartidas desde otra PC (\\SERVIDOR\Impresora).</summary>
    private static List<string> LeerImpresorasDeWindows()
    {
        try
        {
            using var servidor = new LocalPrintServer();
            return servidor.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                .Select(cola => cola.FullName).OrderBy(n => n).ToList();
        }
        catch
        {
            return new List<string>(); // sin servicio de impresión: se puede escribir el nombre a mano
        }
    }

    private void MostrarDestino(DestinoImpresora destino, ComboBox tipo, ComboBox direccion)
    {
        tipo.SelectedItem = Tipos.First(t => t.Tipo == destino.Tipo);
        AjustarDireccion(tipo, direccion);
        direccion.Text = destino.Direccion;
    }

    private void Tipo_Cambio(object lista, SelectionChangedEventArgs evento)
    {
        if (ReferenceEquals(lista, TipoTicket)) AjustarDireccion(TipoTicket, DireccionTicket);
        else AjustarDireccion(TipoCocina, DireccionCocina);
    }

    /// <summary>Cambia la lista y la ayuda según el tipo: nombres de Windows, IP o carpeta.</summary>
    private void AjustarDireccion(ComboBox tipo, ComboBox direccion)
    {
        if (direccion is null) return; // todavía cargando la pantalla
        var ayuda = ReferenceEquals(tipo, TipoTicket) ? TxtAyudaTicket : TxtAyudaCocina;
        var elegido = (tipo.SelectedItem as OpcionTipo)?.Tipo ?? TipoImpresora.Ninguna;
        var textoAnterior = direccion.Text;

        direccion.IsEnabled = elegido != TipoImpresora.Ninguna;
        direccion.ItemsSource = elegido == TipoImpresora.Windows ? _impresorasWindows : null;
        ayuda.Text = elegido switch
        {
            TipoImpresora.Windows => _impresorasWindows.Count == 0
                ? "No encontré impresoras instaladas. Instala la impresora en Windows (o escribe su nombre, por ejemplo \\\\SERVIDOR\\Cocina)."
                : "Elige la impresora instalada en Windows (USB o compartida desde otra PC).",
            TipoImpresora.Red => "Escribe la IP de la impresora, por ejemplo 192.168.1.80 (se usa el puerto 9100). Viene en la hoja de prueba de la impresora.",
            TipoImpresora.Archivo => "Los tickets se guardan como .txt en esta carpeta. Útil para probar sin impresora.",
            _ => "",
        };

        if (elegido == TipoImpresora.Archivo && string.IsNullOrWhiteSpace(textoAnterior))
            direccion.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FoodPOS tickets");
        else if (elegido == TipoImpresora.Ninguna)
            direccion.Text = "";
        else
            direccion.Text = textoAnterior;
    }

    // ----- Leer lo capturado -----

    private static DestinoImpresora LeerDestino(ComboBox tipo, ComboBox direccion) =>
        new((tipo.SelectedItem as OpcionTipo)?.Tipo ?? TipoImpresora.Ninguna, direccion.Text?.Trim() ?? "");

    private static int LeerAncho(ComboBox ancho) => (ancho.SelectedItem as OpcionAncho)?.Caracteres ?? 48;

    private ConfiguracionImpresion LeerConfiguracion() => new()
    {
        Ticket = LeerDestino(TipoTicket, DireccionTicket),
        Cocina = LeerDestino(TipoCocina, DireccionCocina),
        AnchoTicket = LeerAncho(AnchoTicket),
        AnchoCocina = LeerAncho(AnchoCocina),
        ImprimirTicketAlCobrar = ChkImprimirAlCobrar.IsChecked == true,
        AbrirCajonConEfectivo = ChkAbrirCajon.IsChecked == true,
        QuitarAcentos = ChkQuitarAcentos.IsChecked == true,
    };

    // ----- Botones -----

    private async void Guardar_Click(object boton, RoutedEventArgs evento)
    {
        BtnGuardar.IsEnabled = false;
        try
        {
            await _configuracion.GuardarNegocioAsync(new DatosNegocio
            {
                Nombre = TxtNegocioNombre.Text,
                Direccion = TxtNegocioDireccion.Text,
                Telefono = TxtNegocioTelefono.Text,
                Rfc = TxtNegocioRfc.Text,
                MensajePie = TxtNegocioPie.Text,
                Banco = TxtBanco.Text,
                TitularCuenta = TxtTitular.Text,
                Clabe = TxtClabe.Text,
                ClabeEnCuenta = ChkClabeEnCuenta.IsChecked == true,
            }, Sesion.Usuario!.Id);
            await _configuracion.GuardarImpresionAsync(Sesion.Terminal.Id, LeerConfiguracion(), Sesion.Usuario.Id);
            Avisos.Exito(TxtMensaje, "Configuración guardada.");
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

    private async void ProbarTicket_Click(object boton, RoutedEventArgs evento) =>
        await ProbarAsync(BtnProbarTicket, LeerDestino(TipoTicket, DireccionTicket), LeerAncho(AnchoTicket));

    private async void ProbarCocina_Click(object boton, RoutedEventArgs evento) =>
        await ProbarAsync(BtnProbarCocina, LeerDestino(TipoCocina, DireccionCocina), LeerAncho(AnchoCocina));

    private async Task ProbarAsync(Button boton, DestinoImpresora destino, int ancho)
    {
        boton.IsEnabled = false;
        try
        {
            var documento = await _impresion.ImprimirPruebaAsync(destino, ancho, ChkQuitarAcentos.IsChecked == true, Sesion.Terminal.Nombre);
            TxtVistaPrevia.Text = documento.VistaPrevia;
            Avisos.Exito(TxtMensaje, !destino.Configurado
                ? "No hay impresora elegida: solo se muestra la vista previa."
                : destino.Tipo == TipoImpresora.Archivo
                    ? $"Prueba guardada en {destino.Direccion}."
                    : "Prueba enviada. Revisa que la línea de números ocupe un solo renglón y que los acentos se vean bien.");
        }
        catch (Exception error)
        {
            Avisos.Error(TxtMensaje, error);
        }
        finally
        {
            boton.IsEnabled = true;
        }
    }
}
