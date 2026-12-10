using System.Windows.Controls;
using System.Windows.Media;
using FoodPOS.Data;

namespace FoodPOS.App.Utilidades;

/// <summary>Muestra mensajes de éxito o error en un TextBlock del formulario.</summary>
public static class Avisos
{
    private static readonly Brush ColorExito = new SolidColorBrush(Color.FromRgb(0x1F, 0x8A, 0x4C));
    private static readonly Brush ColorError = new SolidColorBrush(Color.FromRgb(0xC8, 0x2B, 0x30));

    public static void Exito(TextBlock destino, string mensaje)
    {
        destino.Foreground = ColorExito;
        destino.Text = "✓ " + mensaje;
    }

    public static void Error(TextBlock destino, string mensaje)
    {
        destino.Foreground = ColorError;
        destino.Text = mensaje;
    }

    /// <summary>Traduce cualquier error (validación, BD, red) a un mensaje claro.</summary>
    public static void Error(TextBlock destino, Exception error) =>
        Error(destino, ErroresBaseDatos.MensajeAmigable(error));

    public static void Limpiar(TextBlock destino) => destino.Text = "";
}
