using System.Globalization;
using System.Text;

namespace FoodPOS.Data.Impresion;

public enum Alineacion { Izquierda, Centro, Derecha }

/// <summary>
/// Arma un documento para impresora térmica con comandos ESC/POS (el "idioma" de casi todas:
/// Epson, Star, Bixolon, 3nStar, Ec Line...). Al mismo tiempo arma una vista previa en texto
/// para mostrarla en pantalla, guardarla en archivo o revisarla en las pruebas.
/// </summary>
public class DocumentoTicket
{
    private const byte Esc = 0x1B, Gs = 0x1D;

    private static readonly Encoding Codificacion;

    static DocumentoTicket()
    {
        // Página de códigos 850 (latino): tiene ñ, acentos y ¡¿. Viene en .NET pero hay que activarla.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Codificacion = Encoding.GetEncoding(850);
    }

    private readonly List<byte> _bytes = new();
    private readonly StringBuilder _vista = new();
    private readonly bool _quitarAcentos;
    private Alineacion _alineacion = Alineacion.Izquierda;
    private bool _dobleAncho;

    /// <summary>Caracteres por renglón con letra normal.</summary>
    public int Ancho { get; }

    public DocumentoTicket(int ancho = 48, bool quitarAcentos = false)
    {
        if (ancho is < 24 or > 64) throw new ArgumentOutOfRangeException(nameof(ancho), "El ancho debe estar entre 24 y 64 caracteres.");
        Ancho = ancho;
        _quitarAcentos = quitarAcentos;
        Comando(Esc, (byte)'@');      // reinicia la impresora
        Comando(Esc, (byte)'t', 2);   // tabla de caracteres: página 850
    }

    public byte[] Bytes => _bytes.ToArray();
    public string VistaPrevia => _vista.ToString();

    /// <summary>Renglones que caben con el tamaño de letra actual.</summary>
    private int AnchoActual => _dobleAncho ? Ancho / 2 : Ancho;

    // ===================== Formato =====================

    public DocumentoTicket Alinear(Alineacion alineacion)
    {
        _alineacion = alineacion;
        Comando(Esc, (byte)'a', (byte)alineacion);
        return this;
    }

    public DocumentoTicket Negrita(bool activa)
    {
        Comando(Esc, (byte)'E', (byte)(activa ? 1 : 0));
        return this;
    }

    /// <summary>Letra grande. Doble ancho deja la mitad de caracteres por renglón.</summary>
    public DocumentoTicket Tamano(bool dobleAncho, bool dobleAlto)
    {
        _dobleAncho = dobleAncho;
        Comando(Gs, (byte)'!', (byte)((dobleAncho ? 0x10 : 0) | (dobleAlto ? 0x01 : 0)));
        return this;
    }

    public DocumentoTicket Normal() => Tamano(false, false).Negrita(false).Alinear(Alineacion.Izquierda);

    // ===================== Texto =====================

    /// <summary>Escribe texto; si no cabe, lo corta por palabras en varios renglones.</summary>
    public DocumentoTicket Texto(string texto)
    {
        // La sangría inicial (por ejemplo "   + Extra queso") se respeta en todos los renglones.
        var sangria = texto.Length - texto.TrimStart(' ').Length;
        sangria = Math.Min(sangria, AnchoActual / 2);
        var prefijo = new string(' ', sangria);
        foreach (var renglon in Partir(texto.TrimStart(' '), AnchoActual - sangria)) EscribirRenglon(prefijo + renglon);
        return this;
    }

    /// <summary>Texto a la izquierda y valor pegado a la derecha: "Subtotal ........ $75.00".</summary>
    public DocumentoTicket Columnas(string izquierda, string derecha)
    {
        var ancho = AnchoActual;
        derecha = derecha.Length > ancho ? derecha[..ancho] : derecha;
        var espacioIzquierda = ancho - derecha.Length - 1;
        if (espacioIzquierda < 4)
        {
            Texto(izquierda);
            return Columnas("", derecha);
        }

        var renglones = Partir(izquierda, espacioIzquierda);
        if (renglones.Count == 0) renglones.Add("");
        for (var i = 0; i < renglones.Count - 1; i++) EscribirRenglon(renglones[i]);
        var ultimo = renglones[^1];
        EscribirRenglon(ultimo + new string(' ', ancho - ultimo.Length - derecha.Length) + derecha, sinAlinear: true);
        return this;
    }

    public DocumentoTicket Separador(char caracter = '-')
    {
        EscribirRenglon(new string(caracter, AnchoActual), sinAlinear: true);
        return this;
    }

    public DocumentoTicket RenglonVacio()
    {
        EscribirRenglon("");
        return this;
    }

    // ===================== Papel y cajón =====================

    /// <summary>Avanza el papel y lo corta (corte parcial: el ticket queda colgando de una pestaña).</summary>
    public DocumentoTicket Cortar()
    {
        Comando(Gs, (byte)'V', 66, 3);
        _vista.AppendLine(new string('✂', 1) + new string('·', Ancho - 1));
        return this;
    }

    /// <summary>Pulso al cajón de dinero conectado a la impresora (conector RJ11, pin 2).</summary>
    public DocumentoTicket AbrirCajon()
    {
        Comando(Esc, (byte)'p', 0, 25, 250);
        _vista.AppendLine("[se abre el cajón]");
        return this;
    }

    // ===================== Internos =====================

    private void EscribirRenglon(string renglon, bool sinAlinear = false)
    {
        if (_quitarAcentos) renglon = QuitarAcentos(renglon);
        _bytes.AddRange(Codificacion.GetBytes(renglon));
        _bytes.Add((byte)'\n');

        // En la vista previa, el texto se alinea con espacios y la letra doble se marca con espacios entre letras.
        var visible = _dobleAncho ? string.Join(" ", renglon.ToCharArray()) : renglon;
        if (!sinAlinear || _dobleAncho)
        {
            var sobra = Math.Max(0, Ancho - visible.Length);
            visible = _alineacion switch
            {
                Alineacion.Centro => new string(' ', sobra / 2) + visible,
                Alineacion.Derecha => new string(' ', sobra) + visible,
                _ => visible,
            };
        }
        _vista.AppendLine(visible.TrimEnd());
    }

    private void Comando(params byte[] bytes) => _bytes.AddRange(bytes);

    /// <summary>Corta un texto en renglones de cierto ancho sin partir palabras (salvo las más largas que el renglón).</summary>
    public static List<string> Partir(string texto, int ancho)
    {
        var renglones = new List<string>();
        foreach (var parrafo in texto.Replace("\r", "").Split('\n'))
        {
            var actual = new StringBuilder();
            foreach (var palabraOriginal in parrafo.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var palabra = palabraOriginal;
                while (palabra.Length > ancho)
                {
                    if (actual.Length > 0) { renglones.Add(actual.ToString()); actual.Clear(); }
                    renglones.Add(palabra[..ancho]);
                    palabra = palabra[ancho..];
                }
                if (actual.Length > 0 && actual.Length + 1 + palabra.Length > ancho)
                {
                    renglones.Add(actual.ToString());
                    actual.Clear();
                }
                if (actual.Length > 0) actual.Append(' ');
                actual.Append(palabra);
            }
            renglones.Add(actual.ToString());
        }
        // Quita el renglón vacío final que deja un texto vacío, pero conserva los intermedios.
        if (renglones.Count > 1 && renglones[^1].Length == 0 && texto.Length > 0 && !texto.EndsWith('\n')) renglones.RemoveAt(renglones.Count - 1);
        return renglones;
    }

    public static string QuitarAcentos(string texto)
    {
        var descompuesto = texto.Normalize(NormalizationForm.FormD);
        var resultado = new StringBuilder(descompuesto.Length);
        foreach (var caracter in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(caracter) == UnicodeCategory.NonSpacingMark) continue;
            resultado.Append(caracter switch { '¡' => '!', '¿' => '?', _ => caracter });
        }
        return resultado.ToString().Normalize(NormalizationForm.FormC);
    }
}
