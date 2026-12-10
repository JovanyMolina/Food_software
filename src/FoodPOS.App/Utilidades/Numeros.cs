using System.Globalization;

namespace FoodPOS.App.Utilidades;

public static class Numeros
{
    /// <summary>
    /// Lee un número escrito por el usuario. Acepta punto o coma como decimal
    /// y el signo $ (por ejemplo "$1,250.50", "35", "2,5").
    /// </summary>
    public static bool IntentarLeerDecimal(string? texto, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;

        var limpio = texto.Trim().Replace("$", "").Replace(" ", "");
        // "1,250.50" → quitar separador de miles. "2,5" → coma decimal.
        if (limpio.Contains(',') && limpio.Contains('.')) limpio = limpio.Replace(",", "");
        else limpio = limpio.Replace(',', '.');

        return decimal.TryParse(limpio, NumberStyles.Number, CultureInfo.InvariantCulture, out valor);
    }

    /// <summary>Igual que IntentarLeerDecimal, pero lanza un error con el nombre del campo.</summary>
    public static decimal LeerDecimal(string? texto, string nombreCampo, bool vacioEsCero = false)
    {
        if (vacioEsCero && string.IsNullOrWhiteSpace(texto)) return 0;
        if (!IntentarLeerDecimal(texto, out var valor))
            throw new InvalidOperationException($"\"{nombreCampo}\" debe ser un número.");
        return valor;
    }

    public static int LeerEntero(string? texto, string nombreCampo, bool vacioEsCero = false)
    {
        if (vacioEsCero && string.IsNullOrWhiteSpace(texto)) return 0;
        if (!int.TryParse(texto?.Trim(), out var valor))
            throw new InvalidOperationException($"\"{nombreCampo}\" debe ser un número entero.");
        return valor;
    }

    /// <summary>Muestra cantidades sin ceros de más: 12.000 → "12", 1.500 → "1.5".</summary>
    public static string Cantidad(decimal valor) => valor.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Dinero(decimal valor) => valor.ToString("$#,0.00", CultureInfo.InvariantCulture);
}
