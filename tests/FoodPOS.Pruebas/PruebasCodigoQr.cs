using System.Text;
using FoodPOS.Movil;

namespace FoodPOS.Pruebas;

/// <summary>
/// Lee el QR generado siguiendo el estándar, como lo haría una cámara: formato, máscara,
/// recorrido de los datos, corrección de errores y texto.
/// </summary>
public class PruebasCodigoQr
{
    [Theory]
    [InlineData("http://1.2.3/", 21)]
    [InlineData("http://10.0.0.5:8080/", 25)]
    [InlineData("http://192.168.100.200:18080/", 29)]
    [InlineData("http://192.168.1.50:8080/abcdefghijklmnopqrstuvwxyz0123456789A", 33)] // dos bloques entrelazados
    [InlineData("WIFI:T:WPA;S:Restaurante Personal Cocina;P:clave-larga-1234567890-ABCDEF;;", 37)] // versión 5
    [InlineData("WIFI:T:WPA;S:Zona Wi-Fi del personal de cocina;P:una clave bastante larga 0123456789ABCDEFGHIJKL;;", 41)] // versión 6, cuatro bloques
    public void El_codigo_contiene_la_direccion(string texto, int lado)
    {
        var qr = CodigoQr.Generar(texto);
        Assert.Equal(lado, qr.GetLength(0));
        Assert.Equal(texto, Leer(qr));
    }

    [Fact]
    public void Rechaza_un_texto_que_no_cabe() =>
        Assert.Throws<ArgumentException>(() => CodigoQr.Generar(new string('a', 107)));

    private static string Leer(bool[,] qr)
    {
        var n = qr.GetLength(0);
        var version = (n - 17) / 4;

        // Formato junto a la esquina superior izquierda: nivel M, máscara 0.
        var formato = new StringBuilder();
        foreach (var c in new[] { 0, 1, 2, 3, 4, 5, 7, 8 }) formato.Append(qr[8, c] ? '1' : '0');
        foreach (var f in new[] { 7, 5, 4, 3, 2, 1, 0 }) formato.Append(qr[f, 8] ? '1' : '0');
        Assert.Equal("101010000010010", formato.ToString());
        Assert.True(qr[n - 8, 8]);

        bool EsFijo(int f, int c) =>
            (f < 9 && c < 9) || (f < 9 && c >= n - 8) || (f >= n - 8 && c < 9) || f == 6 || c == 6
            || (version > 1 && f >= n - 9 && f <= n - 5 && c >= n - 9 && c <= n - 5);

        var bits = new List<int>();
        var columnas = Enumerable.Range(0, n).Where(c => c != 6).Reverse().Chunk(2).ToArray();
        for (var par = 0; par < columnas.Length; par++)
            for (var paso = 0; paso < n; paso++)
            {
                var f = par % 2 == 0 ? n - 1 - paso : paso; // sube, baja, sube...
                foreach (var c in columnas[par])
                    if (!EsFijo(f, c)) bits.Add((qr[f, c] ? 1 : 0) ^ ((f + c) % 2 == 0 ? 1 : 0));
            }
        var bytes = bits.Chunk(8).Where(b => b.Length == 8).Select(b => b.Aggregate(0, (t, x) => t * 2 + x)).ToArray();

        var (datos, bloques, correccion) = version switch { 1 => (16, 1, 10), 2 => (28, 1, 16), 3 => (44, 1, 26), 4 => (32, 2, 18), 5 => (43, 2, 24), _ => (27, 4, 16) };
        Assert.Equal((datos + correccion) * bloques, bytes.Length);

        var mensaje = new List<int>();
        for (var b = 0; b < bloques; b++)
        {
            var bloque = Enumerable.Range(0, datos + correccion).Select(i => bytes[i * bloques + b]).ToArray();
            // Reed-Solomon: un bloque correcto vale 0 en todas las potencias de 2.
            for (var (i, x) = (0, 1); i < correccion; i++, x = Por(x, 2))
                Assert.Equal(0, bloque.Aggregate(0, (total, valor) => Por(total, x) ^ valor));
            mensaje.AddRange(bloque.Take(datos));
        }

        var plano = string.Concat(mensaje.Select(m => Convert.ToString(m, 2).PadLeft(8, '0')));
        Assert.Equal("0100", plano[..4]);
        var largo = Convert.ToInt32(plano[4..12], 2);
        return Encoding.UTF8.GetString(Enumerable.Range(0, largo).Select(i => Convert.ToByte(plano.Substring(12 + i * 8, 8), 2)).ToArray());
    }

    /// <summary>Multiplicación en GF(256) con el polinomio del estándar QR (0x11D).</summary>
    private static int Por(int a, int b)
    {
        var total = 0;
        for (; b > 0; b >>= 1)
        {
            if ((b & 1) == 1) total ^= a;
            a <<= 1;
            if (a > 255) a ^= 0x11D;
        }
        return total;
    }
}
