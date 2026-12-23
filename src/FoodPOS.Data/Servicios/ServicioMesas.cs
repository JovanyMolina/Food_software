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
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre de la mesa es obligatorio.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        await using var transaccion = await bd.Database.BeginTransactionAsync();
        zona = await LimpiarZonaAsync(bd, zona);
        // La fila se bloquea: así nadie abre un pedido en esta mesa (en otra PC o un celular) mientras se desactiva.
        var mesa = id == 0 ? new Mesa() : await bd.Mesas.FromSql($"SELECT *, xmin FROM mesas WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync()
            ?? throw new InvalidOperationException("La mesa ya no existe.");

        if (await bd.Mesas.AnyAsync(m => m.Id != id && m.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe la mesa \"{nombre}\".");

        if (id != 0 && !activa && mesa.Activo)
        {
            // Se revisa si de verdad hay un pedido abierto, no solo el estado guardado de la mesa.
            var folio = await bd.Pedidos.Where(p => p.MesaId == id && p.Estado == EstadoPedido.Abierto)
                .Select(p => (int?)p.Folio).FirstOrDefaultAsync();
            if (folio is not null)
                throw new InvalidOperationException(
                    $"{Mesa.NombreCompleto(mesa.Nombre)} tiene abierto el pedido #{folio}. Cóbralo o cancélalo en Ventas antes de desactivarla.");
            mesa.Estado = EstadoMesa.Libre; // si se había quedado marcada como ocupada, ya no hay nada abierto
        }

        var accion = id == 0 ? "GuardarMesa" : mesa.Activo && !activa ? "DesactivarMesa" : !mesa.Activo && activa ? "ActivarMesa" : "GuardarMesa";
        mesa.Nombre = nombre;
        mesa.Zona = zona;
        mesa.Activo = activa;
        if (id == 0) bd.Mesas.Add(mesa);

        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = accion, Detalle = nombre });
        await bd.SaveChangesAsync();
        await transaccion.CommitAsync();
        return mesa;
    }

    /// <summary>
    /// Una zona nueva se crea solo con escribirla. Si ya existe escrita de otra forma ("terraza", "TERRAZA ")
    /// se usa la que ya está, para no partir el salón en dos grupos.
    /// </summary>
    private static async Task<string?> LimpiarZonaAsync(ContextoPos bd, string? zona)
    {
        if (string.IsNullOrWhiteSpace(zona)) return null;
        zona = string.Join(' ', zona.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (zona.Length > 40) throw new InvalidOperationException("El nombre de la zona puede tener hasta 40 letras.");
        var existentes = await bd.Mesas.Where(m => m.Zona != null).Select(m => m.Zona!).Distinct().ToListAsync();
        return existentes.FirstOrDefault(z => string.Equals(z.Trim(), zona, StringComparison.CurrentCultureIgnoreCase)) ?? zona;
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
        var zonaLimpia = await LimpiarZonaAsync(bd, zona);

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
