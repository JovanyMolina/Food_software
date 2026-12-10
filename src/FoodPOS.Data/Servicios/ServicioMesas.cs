using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

public class ServicioMesas
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioMesas(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    public async Task<List<Mesa>> ObtenerMesasAsync(bool incluirInactivas = false)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var mesas = await bd.Mesas.AsNoTracking()
            .Where(m => incluirInactivas || m.Activo)
            .ToListAsync();

        // Orden "natural": Mesa 2 antes que Mesa 10.
        return mesas
            .OrderBy(m => m.Zona ?? "")
            .ThenBy(m => new string(m.Nombre.Where(char.IsLetter).ToArray()))
            .ThenBy(m => int.TryParse(new string(m.Nombre.Where(char.IsDigit).ToArray()), out var numero) ? numero : 0)
            .ThenBy(m => m.Nombre)
            .ToList();
    }

    public async Task<List<string>> ObtenerZonasAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Mesas.Where(m => m.Zona != null && m.Zona != "")
            .Select(m => m.Zona!).Distinct().OrderBy(z => z).ToListAsync();
    }

    public async Task<Mesa> GuardarMesaAsync(int id, string nombre, string? zona, bool activa, int? usuarioId)
    {
        nombre = nombre.Trim();
        zona = string.IsNullOrWhiteSpace(zona) ? null : zona.Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre de la mesa es obligatorio.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var mesa = id == 0 ? new Mesa() : await bd.Mesas.FindAsync(id)
            ?? throw new InvalidOperationException("La mesa ya no existe.");

        if (await bd.Mesas.AnyAsync(m => m.Id != id && m.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe la mesa \"{nombre}\".");

        if (!activa && mesa.Estado != EstadoMesa.Libre)
            throw new InvalidOperationException("No se puede desactivar una mesa que tiene una cuenta abierta.");

        mesa.Nombre = nombre;
        mesa.Zona = zona;
        mesa.Activo = activa;
        if (id == 0) bd.Mesas.Add(mesa);

        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = "GuardarMesa", Detalle = nombre });
        await bd.SaveChangesAsync();
        return mesa;
    }

    /// <summary>Crea de golpe, por ejemplo, "Mesa 1" a "Mesa 10" en la zona "Terraza". Omite las que ya existen.</summary>
    public async Task<int> CrearMesasEnLoteAsync(string prefijo, int desde, int hasta, string? zona, int? usuarioId)
    {
        prefijo = prefijo.Trim();
        if (prefijo.Length == 0) throw new InvalidOperationException("Escribe el prefijo, por ejemplo \"Mesa\".");
        if (desde < 1 || hasta < desde) throw new InvalidOperationException("El rango de números no es válido.");
        if (hasta - desde >= 200) throw new InvalidOperationException("Máximo 200 mesas a la vez.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        var existentes = (await bd.Mesas.Select(m => m.Nombre.ToLower()).ToListAsync()).ToHashSet();
        var zonaLimpia = string.IsNullOrWhiteSpace(zona) ? null : zona.Trim();

        var creadas = 0;
        for (var numero = desde; numero <= hasta; numero++)
        {
            var nombre = $"{prefijo} {numero}";
            if (existentes.Contains(nombre.ToLower())) continue;
            bd.Mesas.Add(new Mesa { Nombre = nombre, Zona = zonaLimpia });
            creadas++;
        }

        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = "CrearMesasEnLote", Detalle = $"{prefijo} {desde}-{hasta}: {creadas} nuevas" });
        await bd.SaveChangesAsync();
        return creadas;
    }
}
