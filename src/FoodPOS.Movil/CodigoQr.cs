using System.Text;

namespace FoodPOS.Movil;

/// <summary>
/// Genera el código QR de la dirección, sin librerías externas.
/// Alcanza para textos de hasta 106 bytes (versiones 1 a 6, corrección de errores nivel M):
/// la dirección para los celulares y los datos del Wi-Fi.
/// </summary>
public static class CodigoQr
{
    // Por versión: bytes de datos por bloque, bloques, bytes de corrección por bloque.
    private static readonly (int Datos, int Bloques, int Correccion)[] Versiones = { (16, 1, 10), (28, 1, 16), (44, 1, 26), (32, 2, 18), (43, 2, 24), (27, 4, 16) };

    /// <summary>Cuadrícula [fila, columna]; true = cuadro negro. No incluye el margen blanco.</summary>
    public static bool[,] Generar(string texto)
    {
        var bytes = Encoding.UTF8.GetBytes(texto);
        var indice = Array.FindIndex(Versiones, v => bytes.Length + 2 <= v.Datos * v.Bloques);
        if (indice < 0) throw new ArgumentException("El texto es demasiado largo para el código QR.");
        return Dibujar(indice + 1, Codificar(bytes, Versiones[indice]));
    }

    // ----- Datos y corrección de errores -----

    private static byte[] Codificar(byte[] texto, (int Datos, int Bloques, int Correccion) version)
    {
        var bits = new List<bool>();
        void Agregar(int valor, int cantidad)
        {
            for (var i = cantidad - 1; i >= 0; i--) bits.Add(((valor >> i) & 1) == 1);
        }

        var capacidad = version.Datos * version.Bloques;
        Agregar(0b0100, 4); // modo "bytes"
        Agregar(texto.Length, 8);
        foreach (var b in texto) Agregar(b, 8);
        Agregar(0, Math.Min(4, capacidad * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (var relleno = 0xEC; bits.Count < capacidad * 8; relleno ^= 0xEC ^ 0x11) Agregar(relleno, 8);

        var datos = bits.Chunk(8).Select(o => (byte)o.Aggregate(0, (total, bit) => (total << 1) | (bit ? 1 : 0))).ToArray();
        var bloques = datos.Chunk(version.Datos).ToArray();
        var correccion = bloques.Select(b => ReedSolomon(b, version.Correccion)).ToArray();

        // Los bloques se entrelazan byte por byte.
        var resultado = new List<byte>();
        for (var i = 0; i < version.Datos; i++) resultado.AddRange(bloques.Select(b => b[i]));
        for (var i = 0; i < version.Correccion; i++) resultado.AddRange(correccion.Select(c => c[i]));
        return resultado.ToArray();
    }

    private static byte Multiplicar(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private static byte[] ReedSolomon(byte[] datos, int grado)
    {
        var divisor = new byte[grado];
        divisor[^1] = 1;
        var raiz = 1;
        for (var i = 0; i < grado; i++)
        {
            for (var j = 0; j < grado; j++)
            {
                divisor[j] = Multiplicar(divisor[j], raiz);
                if (j + 1 < grado) divisor[j] ^= divisor[j + 1];
            }
            raiz = Multiplicar(raiz, 2);
        }

        var residuo = new byte[grado];
        foreach (var b in datos)
        {
            var factor = b ^ residuo[0];
            Array.Copy(residuo, 1, residuo, 0, grado - 1);
            residuo[^1] = 0;
            for (var i = 0; i < grado; i++) residuo[i] ^= Multiplicar(divisor[i], factor);
        }
        return residuo;
    }

    // ----- Dibujo -----

    private static bool[,] Dibujar(int version, byte[] codigo)
    {
        var n = 17 + 4 * version;
        var cuadros = new bool[n, n];
        var fijos = new bool[n, n]; // zonas que no llevan datos
        void Poner(int fila, int columna, bool negro)
        {
            if (fila < 0 || columna < 0 || fila >= n || columna >= n) return;
            cuadros[fila, columna] = negro;
            fijos[fila, columna] = true;
        }

        for (var i = 0; i < n; i++)
        {
            Poner(6, i, i % 2 == 0);
            Poner(i, 6, i % 2 == 0);
        }
        foreach (var (f, c) in new[] { (3, 3), (3, n - 4), (n - 4, 3) }) // las tres esquinas
            for (var y = -4; y <= 4; y++)
                for (var x = -4; x <= 4; x++)
                {
                    var distancia = Math.Max(Math.Abs(x), Math.Abs(y));
                    Poner(f + y, c + x, distancia != 2 && distancia != 4);
                }
        if (version > 1)
            for (var y = -2; y <= 2; y++)
                for (var x = -2; x <= 2; x++)
                    Poner(n - 7 + y, n - 7 + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);

        // Formato: nivel M con la máscara 0.
        const int formato = 0b101010000010010;
        static bool Bit(int i) => ((formato >> i) & 1) == 1;
        for (var i = 0; i <= 5; i++) Poner(i, 8, Bit(i));
        Poner(7, 8, Bit(6));
        Poner(8, 8, Bit(7));
        Poner(8, 7, Bit(8));
        for (var i = 9; i < 15; i++) Poner(8, 14 - i, Bit(i));
        for (var i = 0; i < 8; i++) Poner(8, n - 1 - i, Bit(i));
        for (var i = 8; i < 15; i++) Poner(n - 15 + i, 8, Bit(i));
        Poner(n - 8, 8, true);

        // Los datos suben y bajan en columnas dobles, de derecha a izquierda.
        var posicion = 0;
        for (var derecha = n - 1; derecha >= 1; derecha -= 2)
        {
            if (derecha == 6) derecha = 5;
            for (var v = 0; v < n; v++)
                for (var j = 0; j < 2; j++)
                {
                    var columna = derecha - j;
                    var fila = ((derecha + 1) & 2) == 0 ? n - 1 - v : v;
                    if (fijos[fila, columna]) continue;
                    var negro = posicion < codigo.Length * 8 && ((codigo[posicion >> 3] >> (7 - (posicion & 7))) & 1) == 1;
                    posicion++;
                    cuadros[fila, columna] = negro ^ ((fila + columna) % 2 == 0);
                }
        }
        return cuadros;
    }
}
