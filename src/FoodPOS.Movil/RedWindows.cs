using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace FoodPOS.Movil;

public record RedConectada(string Nombre, string Perfil);

/// <param name="Capacidad">Lo que dice Windows: "Enabled" = se puede encender; "SinConexion" = no hay red que compartir.</param>
public record EstadoZonaWifi(string Capacidad, bool Encendida, string? Nombre, string? Clave, int Clientes, int Maximo, string? Error)
{
    public bool Disponible => Capacidad == "Enabled";
}

public record DiagnosticoRed(List<RedConectada> Redes, bool FirewallActivo, List<int> PuertosPermitidos, int ReglasQueBloquean, EstadoZonaWifi Zona);

public enum AccionRed { Ninguna, PermitirFirewall, EncenderZona }

public record AvisoRed(string Texto, bool EsProblema, AccionRed Accion = AccionRed.Ninguna);

/// <summary>
/// Revisa lo que Windows hace con la red de los celulares: Firewall y zona Wi-Fi (zona con cobertura inalámbrica móvil).
/// El trabajo con Windows lo hace el script Scripts\RedWindows.ps1, que viene con el programa y se puede leer.
/// </summary>
public static class RedWindows
{
    public const string NombreRegla = "FoodPOS celulares";
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(45);

    private static string RutaPowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    private static string RutaScript => Path.Combine(AppContext.BaseDirectory, "Scripts", "RedWindows.ps1");

    // ===================== Acciones =====================

    public static async Task<DiagnosticoRed> DiagnosticarAsync(string rutaPrograma) =>
        LeerDiagnostico(await EjecutarAsync("diagnostico", rutaPrograma));

    /// <returns>null si quedó como se pidió; si no, el motivo en palabras sencillas.</returns>
    public static async Task<string?> CambiarZonaAsync(bool encender)
    {
        using var respuesta = JsonDocument.Parse(await EjecutarAsync(encender ? "encender" : "apagar", ""));
        var raiz = respuesta.RootElement;
        if (Booleano(raiz, "ok")) return null;
        return MensajeZona(Texto(raiz, "estado") ?? "Error", Texto(raiz, "detalle"));
    }

    /// <summary>
    /// Agrega la regla del Firewall para el puerto (solo equipos de la red local) y quita las que bloquean FoodPOS.
    /// Windows pide permiso de administrador.
    /// </summary>
    /// <returns>false si la persona no dio el permiso.</returns>
    public static async Task<bool> PermitirEnFirewallAsync(int puerto, string rutaPrograma)
    {
        var inicio = new ProcessStartInfo(RutaPowerShell,
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{RutaScript}\" -Accion firewall -Puerto {puerto} -Programa \"{rutaPrograma}\"")
        {
            UseShellExecute = true,
            Verb = "runas", // Windows muestra su ventana de permiso
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No se pudo abrir PowerShell.");
            using var espera = new CancellationTokenSource(Limite);
            await proceso.WaitForExitAsync(espera.Token);
            if (proceso.ExitCode != 0) throw new InvalidOperationException("Windows no dejó agregar la regla del Firewall.");
            return true;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) // la persona pulsó "No"
        {
            return false;
        }
    }

    private static async Task<string> EjecutarAsync(string accion, string rutaPrograma)
    {
        if (!File.Exists(RutaScript)) throw new InvalidOperationException("Falta el archivo Scripts\\RedWindows.ps1 junto al programa. Reinstala FoodPOS.");
        var inicio = new ProcessStartInfo(RutaPowerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argumento in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", RutaScript, "-Accion", accion, "-Programa", rutaPrograma })
            inicio.ArgumentList.Add(argumento);

        using var proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No se pudo abrir PowerShell.");
        var salida = proceso.StandardOutput.ReadToEndAsync();
        var errores = proceso.StandardError.ReadToEndAsync();
        using var espera = new CancellationTokenSource(Limite);
        try
        {
            await proceso.WaitForExitAsync(espera.Token);
        }
        catch (OperationCanceledException)
        {
            try { proceso.Kill(entireProcessTree: true); } catch { /* ya terminó */ }
            throw new InvalidOperationException("Windows tardó demasiado en responder. Vuelve a intentarlo.");
        }
        var json = (await salida).Trim().Split('\n').LastOrDefault(l => l.TrimStart().StartsWith('{'));
        return json ?? throw new InvalidOperationException("Windows no respondió: " + (await errores).Trim());
    }

    // ===================== Interpretar =====================

    public static DiagnosticoRed LeerDiagnostico(string json)
    {
        using var documento = JsonDocument.Parse(json);
        var raiz = documento.RootElement;

        var redes = Lista(raiz, "redes").Select(r => new RedConectada(Texto(r, "nombre") ?? "", Texto(r, "perfil") ?? "")).ToList();

        var firewall = raiz.TryGetProperty("firewall", out var f) ? f : default;
        var puertos = Lista(firewall, "puertos")
            .SelectMany(p => (p.ValueKind == JsonValueKind.Number ? p.GetRawText() : p.GetString() ?? "").Split(','))
            .Select(p => int.TryParse(p.Trim(), out var n) ? n : 0).Where(n => n > 0).ToList();

        var z = raiz.TryGetProperty("zona", out var zona) ? zona : default;
        var estadoZona = new EstadoZonaWifi(Texto(z, "capacidad") ?? "Error", Booleano(z, "encendida"), Texto(z, "nombre"), Texto(z, "clave"),
            Entero(z, "clientes"), Entero(z, "maximo"), Texto(z, "error"));

        return new DiagnosticoRed(redes, Booleano(firewall, "activo"), puertos, Entero(firewall, "bloqueos"), estadoZona);
    }

    /// <summary>Qué decirle al administrador. Lo que impide que los celulares entren va primero.</summary>
    public static List<AvisoRed> Evaluar(DiagnosticoRed diagnostico, int puerto, int direcciones)
    {
        var avisos = new List<AvisoRed>();
        var zona = diagnostico.Zona;

        if (direcciones == 0)
            avisos.Add(zona.Disponible
                ? new AvisoRed("Esta PC no tiene una red para los celulares. Enciende la zona Wi-Fi de esta PC.", true, AccionRed.EncenderZona)
                : new AvisoRed("Esta PC no está conectada a ninguna red. Conéctala por cable o Wi-Fi a un módem o router (no hace falta internet).", true));

        if (diagnostico.FirewallActivo)
        {
            if (diagnostico.ReglasQueBloquean > 0)
                avisos.Add(new AvisoRed("El Firewall de Windows tiene una regla que bloquea FoodPOS (quizá se pulsó «Cancelar» en un aviso de Windows). Los celulares no podrán entrar.",
                    true, AccionRed.PermitirFirewall));
            else if (!diagnostico.PuertosPermitidos.Contains(puerto))
                avisos.Add(new AvisoRed(diagnostico.PuertosPermitidos.Count > 0
                    ? $"El Firewall de Windows deja entrar a los celulares por otro puerto, no por el {puerto}."
                    : "El Firewall de Windows todavía no deja entrar a los celulares.", true, AccionRed.PermitirFirewall));
        }

        if (!avisos.Any(a => a.EsProblema))
            avisos.Add(new AvisoRed(diagnostico.FirewallActivo
                ? "Windows deja entrar a los celulares de la red local."
                : "El Firewall de Windows está apagado: nada bloquea a los celulares.", false));
        return avisos;
    }

    /// <summary>Texto del QR que conecta el teléfono a un Wi-Fi (lo entienden las cámaras de Android y iPhone).</summary>
    public static string TextoQrWifi(string nombre, string clave)
    {
        static string Escapar(string valor) => string.Concat(valor.Select(c => @"\;,:""".Contains(c) ? "\\" + c : c.ToString()));
        return $"WIFI:T:WPA;S:{Escapar(nombre)};P:{Escapar(clave)};;";
    }

    public static string MensajeZona(string estado, string? detalle = null) => estado switch
    {
        "SinConexion" => "Windows necesita que esta PC esté conectada a algo (cable al módem o un Wi-Fi, aunque no tenga internet) para encender la zona Wi-Fi.",
        "WiFiDeviceOff" => "El Wi-Fi de esta PC está apagado. Enciéndelo y vuelve a intentarlo.",
        "DisabledByGroupPolicy" => "La zona Wi-Fi está desactivada por una política de la empresa en esta PC.",
        "DisabledByHardwareLimitation" or "DisabledBySystemCapability" => "La tarjeta Wi-Fi de esta PC no puede crear una zona Wi-Fi.",
        "DisabledBySku" => "Esta versión de Windows no permite la zona Wi-Fi.",
        "DisabledByOperator" or "EntitlementCheckFailure" or "EntitlementCheckTimeout" => "La compañía de datos móviles no deja compartir esta conexión. Conecta la PC al módem por cable o Wi-Fi.",
        "OperationInProgress" => "Windows ya está cambiando la zona Wi-Fi. Espera unos segundos.",
        "NetworkLimitedConnectivity" => "La conexión de esta PC está limitada; Windows no quiso compartirla.",
        _ => "Windows no pudo cambiar la zona Wi-Fi" + (string.IsNullOrWhiteSpace(detalle) ? "." : $": {detalle}"),
    };

    // ----- JSON tolerante: PowerShell a veces omite campos vacíos -----

    private static IEnumerable<JsonElement> Lista(JsonElement elemento, string nombre)
    {
        if (elemento.ValueKind != JsonValueKind.Object || !elemento.TryGetProperty(nombre, out var valor)) return Array.Empty<JsonElement>();
        return valor.ValueKind switch
        {
            JsonValueKind.Array => valor.EnumerateArray().ToList(),
            JsonValueKind.Null or JsonValueKind.Undefined => Array.Empty<JsonElement>(),
            _ => new[] { valor },
        };
    }

    private static string? Texto(JsonElement elemento, string nombre) =>
        elemento.ValueKind == JsonValueKind.Object && elemento.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;

    private static bool Booleano(JsonElement elemento, string nombre) =>
        elemento.ValueKind == JsonValueKind.Object && elemento.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.True;

    private static int Entero(JsonElement elemento, string nombre) =>
        elemento.ValueKind == JsonValueKind.Object && elemento.TryGetProperty(nombre, out var valor) && valor.ValueKind == JsonValueKind.Number && valor.TryGetInt32(out var n) ? n : 0;
}
