using System.Text.Json;
using FoodPOS.Data.Impresion;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Qué PC atiende a los celulares y en qué puerto.</summary>
/// <param name="ZonaWifi">true = la PC servidor mantiene encendida la zona Wi-Fi de Windows mientras FoodPOS está abierto.</param>
public record ConfiguracionMovil(int? TerminalId = null, string? Terminal = null, int Puerto = 8080, bool ZonaWifi = false);

/// <summary>
/// Ajustes guardados en la tabla "configuraciones" (clave → valor en JSON):
/// - "negocio": datos del ticket, iguales para todas las PCs.
/// - "impresion.terminal.{id}": impresoras de cada PC.
/// - "movil.servidor": PC que atiende a los celulares y tabletas.
/// Así se configuran desde la app, sin editar archivos en cada computadora.
/// </summary>
public class ServicioConfiguracion
{
    private const string ClaveNegocio = "negocio";
    private const string ClaveMovil = "movil.servidor";
    private static string ClaveImpresion(int terminalId) => $"impresion.terminal.{terminalId}";

    private static readonly JsonSerializerOptions Opciones = new() { WriteIndented = false };

    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioConfiguracion(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    public Task<DatosNegocio> ObtenerNegocioAsync() => LeerAsync(ClaveNegocio, () => new DatosNegocio());

    public async Task GuardarNegocioAsync(DatosNegocio datos, int? usuarioId)
    {
        var nombre = datos.Nombre?.Trim() ?? "";
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre del negocio es obligatorio (sale en el ticket).");
        if (nombre.Length > 60) throw new InvalidOperationException("El nombre del negocio admite máximo 60 caracteres.");
        var clabe = Limpiar(datos.Clabe)?.Replace(" ", "").Replace("-", "");
        if (clabe is not null && !DatosNegocio.ClabeValida(clabe))
            throw new InvalidOperationException("La CLABE no es correcta: son 18 dígitos. Cópiala de la app de tu banco y revísala.");
        if (clabe is not null && Limpiar(datos.TitularCuenta) is null)
            throw new InvalidOperationException("Escribe el titular de la cuenta para transferencias.");
        datos = datos with
        {
            Banco = Limpiar(datos.Banco),
            TitularCuenta = Limpiar(datos.TitularCuenta),
            Clabe = clabe,
            Nombre = nombre,
            Direccion = Limpiar(datos.Direccion),
            Telefono = Limpiar(datos.Telefono),
            Rfc = Limpiar(datos.Rfc)?.ToUpperInvariant(),
            MensajePie = Limpiar(datos.MensajePie),
        };
        await EscribirAsync(ClaveNegocio, datos, usuarioId, "GuardarDatosNegocio");
    }

    public Task<ConfiguracionImpresion> ObtenerImpresionAsync(int terminalId) =>
        LeerAsync(ClaveImpresion(terminalId), () => new ConfiguracionImpresion());

    public async Task GuardarImpresionAsync(int terminalId, ConfiguracionImpresion configuracion, int? usuarioId)
    {
        if (configuracion.AnchoTicket is < 24 or > 64 || configuracion.AnchoCocina is < 24 or > 64)
            throw new InvalidOperationException("El ancho debe estar entre 24 y 64 caracteres (48 para papel de 80 mm, 32 para 58 mm).");
        configuracion = configuracion with { Ticket = Validar(configuracion.Ticket, "tickets"), Cocina = Validar(configuracion.Cocina, "cocina") };
        await EscribirAsync(ClaveImpresion(terminalId), configuracion, usuarioId, "GuardarImpresoras");
    }

    public Task<ConfiguracionMovil> ObtenerMovilAsync() => LeerAsync(ClaveMovil, () => new ConfiguracionMovil());

    /// <summary>Solo una PC atiende a los celulares. TerminalId null = apagado.</summary>
    public Task GuardarMovilAsync(ConfiguracionMovil configuracion, int? usuarioId)
    {
        if (configuracion.Puerto is < 1024 or > 65535)
            throw new InvalidOperationException("El puerto debe estar entre 1024 y 65535.");
        return EscribirAsync(ClaveMovil, configuracion, usuarioId, "GuardarCelulares");
    }

    /// <summary>Deja constancia de un cambio hecho en Windows desde FoodPOS (Firewall, zona Wi-Fi).</summary>
    public async Task AnotarAsync(int? usuarioId, string accion, string detalle)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = accion, Detalle = detalle });
        await bd.SaveChangesAsync();
    }

    private static DestinoImpresora Validar(DestinoImpresora destino, string nombre)
    {
        var direccion = destino.Direccion?.Trim() ?? "";
        if (destino.Tipo == TipoImpresora.Ninguna) return DestinoImpresora.Ninguno;
        if (direccion.Length == 0)
            throw new InvalidOperationException(destino.Tipo switch
            {
                TipoImpresora.Red => $"Escribe la IP de la impresora de {nombre}.",
                TipoImpresora.Archivo => $"Escribe la carpeta donde se guardarán los tickets de prueba ({nombre}).",
                _ => $"Elige la impresora de {nombre}.",
            });
        if (destino.Tipo == TipoImpresora.Red) EnviadorImpresion.LeerDireccionRed(direccion); // valida el formato
        return destino with { Direccion = direccion };
    }

    // ----- Internos -----

    private async Task<T> LeerAsync<T>(string clave, Func<T> predeterminado)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var registro = await bd.Configuraciones.AsNoTracking().FirstOrDefaultAsync(c => c.Clave == clave);
        if (registro is null) return predeterminado();
        try
        {
            return JsonSerializer.Deserialize<T>(registro.Valor, Opciones) ?? predeterminado();
        }
        catch (JsonException)
        {
            return predeterminado(); // valor dañado: se usan los valores por defecto
        }
    }

    private async Task EscribirAsync<T>(string clave, T valor, int? usuarioId, string accion)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var registro = await bd.Configuraciones.FirstOrDefaultAsync(c => c.Clave == clave);
        if (registro is null)
        {
            registro = new Configuracion { Clave = clave };
            bd.Configuraciones.Add(registro);
        }
        registro.Valor = JsonSerializer.Serialize(valor, Opciones);
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = accion, Detalle = clave });
        await bd.SaveChangesAsync();
    }

    private static string? Limpiar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
}
