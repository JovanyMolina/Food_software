using System.ComponentModel;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace FoodPOS.Data.Impresion;

/// <summary>
/// Manda los bytes de un documento a la impresora. Corre fuera de la pantalla (en segundo plano)
/// para que la app no se congele si la impresora está apagada.
/// </summary>
public static class EnviadorImpresion
{
    private static readonly TimeSpan TiempoMaximoRed = TimeSpan.FromSeconds(5);

    public static async Task EnviarAsync(DestinoImpresora destino, DocumentoTicket documento, string nombreDocumento = "FoodPOS")
    {
        if (!destino.Configurado) return;
        try
        {
            switch (destino.Tipo)
            {
                case TipoImpresora.Red:
                    await EnviarPorRedAsync(destino.Direccion, documento.Bytes);
                    break;
                case TipoImpresora.Windows:
                    await Task.Run(() => EnviarAWindows(destino.Direccion, documento.Bytes, nombreDocumento));
                    break;
                case TipoImpresora.Archivo:
                    await GuardarEnArchivoAsync(destino.Direccion, documento.VistaPrevia, nombreDocumento);
                    break;
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception error)
        {
            throw new InvalidOperationException($"No se pudo imprimir en \"{destino.Direccion}\": {error.Message}", error);
        }
    }

    // ===================== Red (IP:9100) =====================

    private static async Task EnviarPorRedAsync(string direccion, byte[] bytes)
    {
        var (host, puerto) = LeerDireccionRed(direccion);
        using var cliente = new TcpClient();
        using var limite = new CancellationTokenSource(TiempoMaximoRed);
        try
        {
            await cliente.ConnectAsync(host, puerto, limite.Token);
            var flujo = cliente.GetStream();
            await flujo.WriteAsync(bytes, limite.Token);
            await flujo.FlushAsync(limite.Token);
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException($"La impresora {host}:{puerto} no respondió. Revisa que esté encendida y conectada a la red.");
        }
        catch (SocketException)
        {
            throw new InvalidOperationException($"No se pudo conectar con la impresora {host}:{puerto}. Revisa que esté encendida y que la IP sea correcta.");
        }
    }

    /// <summary>"192.168.1.50" o "192.168.1.50:9100".</summary>
    public static (string host, int puerto) LeerDireccionRed(string direccion)
    {
        var partes = direccion.Trim().Split(':');
        if (partes.Length == 1 && partes[0].Length > 0) return (partes[0], 9100);
        if (partes.Length == 2 && partes[0].Length > 0 && int.TryParse(partes[1], out var puerto) && puerto is > 0 and < 65536)
            return (partes[0], puerto);
        throw new InvalidOperationException("La dirección de la impresora de red debe ser como 192.168.1.50 o 192.168.1.50:9100.");
    }

    // ===================== Archivo (pruebas) =====================

    private static async Task GuardarEnArchivoAsync(string carpeta, string texto, string nombreDocumento)
    {
        Directory.CreateDirectory(carpeta);
        var nombre = $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{string.Concat(nombreDocumento.Split(Path.GetInvalidFileNameChars()))}.txt";
        await File.WriteAllTextAsync(Path.Combine(carpeta, nombre), texto, new UTF8Encoding(true));
    }

    // ===================== Windows (USB o compartida) =====================

    /// <summary>Manda los bytes "en crudo" (RAW) al administrador de impresión de Windows, sin pasar por el controlador gráfico.</summary>
    private static void EnviarAWindows(string impresora, byte[] bytes, string nombreDocumento)
    {
        if (!OpenPrinter(impresora, out var manejador, IntPtr.Zero))
            throw new InvalidOperationException($"Windows no encuentra la impresora \"{impresora}\". Revisa el nombre en Configuración → Impresoras.");
        try
        {
            var documento = new InfoDocumento { NombreDocumento = nombreDocumento, TipoDatos = "RAW" };
            if (StartDocPrinter(manejador, 1, ref documento) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!StartPagePrinter(manejador)) throw new Win32Exception(Marshal.GetLastWin32Error());
                var memoria = Marshal.AllocHGlobal(bytes.Length);
                try
                {
                    Marshal.Copy(bytes, 0, memoria, bytes.Length);
                    if (!WritePrinter(manejador, memoria, bytes.Length, out var escritos) || escritos != bytes.Length)
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                finally
                {
                    Marshal.FreeHGlobal(memoria);
                }
                EndPagePrinter(manejador);
            }
            finally
            {
                EndDocPrinter(manejador);
            }
        }
        finally
        {
            ClosePrinter(manejador);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InfoDocumento
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string NombreDocumento;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ArchivoSalida;
        [MarshalAs(UnmanagedType.LPWStr)] public string TipoDatos;
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string nombre, out IntPtr manejador, IntPtr predeterminado);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr manejador);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int StartDocPrinter(IntPtr manejador, int nivel, ref InfoDocumento documento);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr manejador);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr manejador);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr manejador);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr manejador, IntPtr bytes, int cantidad, out int escritos);
}
