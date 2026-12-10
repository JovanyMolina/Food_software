using System.Diagnostics;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FoodPOS.Data.Servicios;

/// <summary>
/// Sección "Respaldos" de appsettings.json / appsettings.Local.json. Se configura en cada PC;
/// normalmente solo la PC servidor (donde está PostgreSQL) tiene Automatico = true.
/// </summary>
public class OpcionesRespaldo
{
    /// <summary>Carpeta donde se guardan los respaldos. Vacío = Documentos públicos\FoodPOS Respaldos.</summary>
    public string Carpeta { get; set; } = "";
    /// <summary>Segunda carpeta opcional (USB, disco externo, carpeta de OneDrive) donde se copia cada respaldo.</summary>
    public string CarpetaCopia { get; set; } = "";
    /// <summary>Ruta de pg_dump.exe. Vacío = se busca en C:\Program Files\PostgreSQL\*\bin y en el PATH.</summary>
    public string PgDump { get; set; } = "";
    /// <summary>Argumentos que van antes de los de pg_dump (por ejemplo, para usar el pg_dump de Docker).</summary>
    public string PgDumpArgumentos { get; set; } = "";
    /// <summary>Respaldar solo, sin que nadie lo pida.</summary>
    public bool Automatico { get; set; }
    /// <summary>Cada cuántas horas se hace el respaldo automático.</summary>
    public int CadaHoras { get; set; } = 24;
    /// <summary>Cuántos respaldos se conservan; los más viejos se borran.</summary>
    public int Conservar { get; set; } = 30;

    public string CarpetaEfectiva => string.IsNullOrWhiteSpace(Carpeta)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "FoodPOS Respaldos")
        : Carpeta;
}

public record InfoRespaldo(string Ruta, DateTime Fecha, long Bytes)
{
    public string Nombre => Path.GetFileName(Ruta);
}

/// <summary>Copias de seguridad de toda la base con pg_dump (formato comprimido de PostgreSQL).</summary>
public class ServicioRespaldos
{
    public const string Prefijo = "foodpos_";
    public const string Extension = ".backup";

    private readonly IDbContextFactory<ContextoPos> _fabrica;
    private readonly string _cadenaConexion;
    private readonly SemaphoreSlim _uno = new(1, 1);

    public OpcionesRespaldo Opciones { get; }
    /// <summary>Error del último intento automático (para mostrarlo en pantalla); null si salió bien.</summary>
    public string? UltimoError { get; private set; }
    public DateTime? UltimoIntento { get; private set; }

    public ServicioRespaldos(IDbContextFactory<ContextoPos> fabrica, string cadenaConexion, OpcionesRespaldo opciones)
    {
        _fabrica = fabrica;
        _cadenaConexion = cadenaConexion;
        Opciones = opciones;
    }

    /// <summary>pg_dump a usar, o null si no se encontró.</summary>
    public string? UbicarPgDump()
    {
        if (!string.IsNullOrWhiteSpace(Opciones.PgDump))
        {
            // Con argumentos extra (Docker) se confía en el comando tal cual; si es ruta, debe existir.
            if (!string.IsNullOrWhiteSpace(Opciones.PgDumpArgumentos) || File.Exists(Opciones.PgDump)) return Opciones.PgDump;
            return null;
        }

        var instalado = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(c => Path.Combine(Environment.GetFolderPath(c), "PostgreSQL"))
            .Where(Directory.Exists)
            .SelectMany(Directory.GetDirectories)
            .Select(d => Path.Combine(d, "bin", "pg_dump.exe"))
            .Where(File.Exists)
            .OrderByDescending(r => VersionDeCarpeta(r))
            .FirstOrDefault();
        if (instalado is not null) return instalado;

        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(c => Path.Combine(c.Trim(), "pg_dump.exe"))
            .FirstOrDefault(File.Exists);
    }

    private static double VersionDeCarpeta(string rutaPgDump) =>
        double.TryParse(new DirectoryInfo(rutaPgDump).Parent?.Parent?.Name, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var version) ? version : 0;

    public List<InfoRespaldo> ListarRespaldos()
    {
        var carpeta = Opciones.CarpetaEfectiva;
        if (!Directory.Exists(carpeta)) return new();
        return new DirectoryInfo(carpeta).GetFiles($"{Prefijo}*{Extension}")
            .Select(f => new InfoRespaldo(f.FullName, f.LastWriteTimeUtc, f.Length))
            .OrderByDescending(r => r.Fecha).ToList();
    }

    /// <summary>true si el respaldo automático está encendido y el último es más viejo de lo configurado.</summary>
    public bool TocaRespaldoAutomatico()
    {
        if (!Opciones.Automatico) return false;
        var ultimo = ListarRespaldos().FirstOrDefault();
        return ultimo is null || DateTime.UtcNow - ultimo.Fecha >= TimeSpan.FromHours(Math.Max(1, Opciones.CadaHoras));
    }

    /// <summary>Lo llama el reloj de la app: respalda solo si toca. Nunca lanza errores; quedan en UltimoError.</summary>
    public async Task<InfoRespaldo?> RespaldarSiTocaAsync(int? terminalId)
    {
        if (!TocaRespaldoAutomatico()) return null;
        try
        {
            return await RespaldarAsync(null, terminalId, "Automático");
        }
        catch
        {
            return null; // el mensaje ya quedó en UltimoError
        }
    }

    /// <summary>Hace un respaldo completo de la base ahora mismo.</summary>
    public async Task<InfoRespaldo> RespaldarAsync(int? usuarioId, int? terminalId, string motivo = "Manual")
    {
        await _uno.WaitAsync();
        UltimoIntento = DateTime.UtcNow;
        try
        {
            var respaldo = await EjecutarPgDumpAsync();
            var avisoCopia = CopiarASegundaCarpeta(respaldo);
            BorrarViejos();
            UltimoError = avisoCopia;

            await using var bd = await _fabrica.CreateDbContextAsync();
            bd.Bitacoras.Add(new Bitacora
            {
                UsuarioId = usuarioId, TerminalId = terminalId, Accion = "Respaldo",
                Detalle = $"{motivo}: {respaldo.Nombre} ({respaldo.Bytes / 1024} KB)" + (avisoCopia is null ? "" : $". {avisoCopia}"),
            });
            await bd.SaveChangesAsync();
            return respaldo;
        }
        catch (Exception error)
        {
            UltimoError = error.Message;
            throw;
        }
        finally
        {
            _uno.Release();
        }
    }

    private async Task<InfoRespaldo> EjecutarPgDumpAsync()
    {
        var pgDump = UbicarPgDump() ?? throw new InvalidOperationException(
            "No encontré pg_dump. En la PC servidor viene con PostgreSQL (C:\\Program Files\\PostgreSQL\\17\\bin). " +
            "Si está en otro lugar, escribe la ruta en appsettings.Local.json → Respaldos → PgDump.");

        var conexion = new NpgsqlConnectionStringBuilder(_cadenaConexion);
        var carpeta = Opciones.CarpetaEfectiva;
        Directory.CreateDirectory(carpeta);
        var nombre = $"{Prefijo}{conexion.Database}_{DateTime.Now:yyyyMMdd_HHmmss}{Extension}";
        var destino = Path.Combine(carpeta, nombre);
        var parcial = destino + ".parcial";

        var inicio = new ProcessStartInfo(pgDump)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var extra in Opciones.PgDumpArgumentos.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            inicio.ArgumentList.Add(extra);
        foreach (var argumento in new[]
                 {
                     "--format=custom", "--no-password",
                     "--host", conexion.Host ?? "localhost", "--port", conexion.Port.ToString(),
                     "--username", conexion.Username ?? "postgres", "--dbname", conexion.Database ?? "",
                 })
            inicio.ArgumentList.Add(argumento);
        // La contraseña va por variable de entorno, nunca en la línea de comandos.
        inicio.Environment["PGPASSWORD"] = conexion.Password ?? "";

        try
        {
            using var proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No se pudo iniciar pg_dump.");
            var errores = proceso.StandardError.ReadToEndAsync();
            await using (var archivo = File.Create(parcial))
                await proceso.StandardOutput.BaseStream.CopyToAsync(archivo);

            using var limite = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            await proceso.WaitForExitAsync(limite.Token);
            if (proceso.ExitCode != 0)
                throw new InvalidOperationException("pg_dump terminó con error: " + (await errores).Trim());

            if (!EsRespaldoValido(parcial))
                throw new InvalidOperationException("El respaldo salió vacío o dañado: " + (await errores).Trim());

            File.Move(parcial, destino);
            var info = new FileInfo(destino);
            return new InfoRespaldo(destino, info.LastWriteTimeUtc, info.Length);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException($"No se pudo ejecutar \"{pgDump}\". Revisa Respaldos → PgDump en appsettings.Local.json.");
        }
        finally
        {
            if (File.Exists(parcial)) File.Delete(parcial);
        }
    }

    /// <summary>Los respaldos de pg_dump en formato custom empiezan con "PGDMP".</summary>
    public static bool EsRespaldoValido(string ruta)
    {
        if (!File.Exists(ruta) || new FileInfo(ruta).Length < 100) return false;
        Span<byte> cabecera = stackalloc byte[5];
        using var archivo = File.OpenRead(ruta);
        return archivo.Read(cabecera) == 5 && cabecera.SequenceEqual("PGDMP"u8);
    }

    /// <summary>Copia el respaldo a la USB / disco externo. Si falla, devuelve el aviso (el respaldo principal sí quedó).</summary>
    private string? CopiarASegundaCarpeta(InfoRespaldo respaldo)
    {
        if (string.IsNullOrWhiteSpace(Opciones.CarpetaCopia)) return null;
        try
        {
            Directory.CreateDirectory(Opciones.CarpetaCopia);
            File.Copy(respaldo.Ruta, Path.Combine(Opciones.CarpetaCopia, respaldo.Nombre), overwrite: true);
            BorrarViejos(Opciones.CarpetaCopia);
            return null;
        }
        catch (Exception error)
        {
            return $"No se pudo copiar a {Opciones.CarpetaCopia} ({error.Message}). ¿Está conectada la USB?";
        }
    }

    private void BorrarViejos(string? carpeta = null)
    {
        carpeta ??= Opciones.CarpetaEfectiva;
        var conservar = Math.Max(1, Opciones.Conservar);
        foreach (var viejo in new DirectoryInfo(carpeta).GetFiles($"{Prefijo}*{Extension}")
                     .OrderByDescending(f => f.LastWriteTimeUtc).Skip(conservar))
        {
            try { viejo.Delete(); } catch { /* si está abierto se borra la próxima vez */ }
        }
    }
}
