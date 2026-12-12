using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

public record DatosProveedor(int Id, string Nombre, string? Contacto, string? Telefono, string? Correo, string? Rfc, string? Notas, bool Activo = true);

/// <summary>Un proveedor con lo que se le ha comprado (para la lista).</summary>
public record ResumenProveedor(Proveedor Proveedor, int Compras, decimal TotalComprado, DateTime? UltimaCompra);

/// <summary>Catálogo de proveedores.</summary>
public class ServicioProveedores
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioProveedores(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    /// <summary>Proveedores para elegir en una compra (solo activos), ordenados por nombre.</summary>
    public async Task<List<Proveedor>> ObtenerActivosAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Proveedores.AsNoTracking().Where(p => p.Activo).OrderBy(p => p.Nombre).ToListAsync();
    }

    /// <summary>Todos los proveedores con cuántas compras y cuánto dinero se les ha comprado.</summary>
    public async Task<List<ResumenProveedor>> ObtenerResumenAsync(bool incluirInactivos = false)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var proveedores = await bd.Proveedores.AsNoTracking()
            .Where(p => incluirInactivos || p.Activo).OrderBy(p => p.Nombre).ToListAsync();
        var totales = await bd.Compras.AsNoTracking().Where(c => c.ProveedorId != null)
            .GroupBy(c => c.ProveedorId!.Value)
            .Select(g => new { Id = g.Key, Compras = g.Count(), Total = g.Sum(c => c.Total), Ultima = g.Max(c => c.Fecha) })
            .ToDictionaryAsync(t => t.Id);

        return proveedores.Select(p => totales.TryGetValue(p.Id, out var t)
            ? new ResumenProveedor(p, t.Compras, t.Total, t.Ultima)
            : new ResumenProveedor(p, 0, 0, null)).ToList();
    }

    public async Task<Proveedor> GuardarAsync(DatosProveedor datos, int? usuarioId)
    {
        var nombre = Limpiar(datos.Nombre, 100) ?? throw new InvalidOperationException("Escribe el nombre del proveedor.");
        var rfc = Limpiar(datos.Rfc, 13)?.ToUpperInvariant();
        if (rfc is not null && rfc.Length < 12) throw new InvalidOperationException("El RFC debe tener 12 o 13 caracteres.");
        var correo = Limpiar(datos.Correo, 100);
        if (correo is not null && !correo.Contains('@')) throw new InvalidOperationException("El correo no parece válido.");

        await using var bd = await _fabrica.CreateDbContextAsync();
        if (await bd.Proveedores.AnyAsync(p => p.Id != datos.Id && p.Nombre.ToLower() == nombre.ToLower()))
            throw new InvalidOperationException($"Ya existe un proveedor llamado \"{nombre}\".");

        Proveedor proveedor;
        if (datos.Id == 0)
        {
            proveedor = new Proveedor();
            bd.Proveedores.Add(proveedor);
        }
        else
        {
            proveedor = await bd.Proveedores.FindAsync(datos.Id) ?? throw new InvalidOperationException("El proveedor ya no existe.");
        }

        proveedor.Nombre = nombre;
        proveedor.Contacto = Limpiar(datos.Contacto, 80);
        proveedor.Telefono = Limpiar(datos.Telefono, 30);
        proveedor.Correo = correo;
        proveedor.Rfc = rfc;
        proveedor.Notas = Limpiar(datos.Notas, 300);
        proveedor.Activo = datos.Activo;
        bd.Bitacoras.Add(new Bitacora { UsuarioId = usuarioId, Accion = datos.Id == 0 ? "CrearProveedor" : "EditarProveedor", Detalle = nombre });
        await bd.SaveChangesAsync();
        return proveedor;
    }

    private static string? Limpiar(string? texto, int maximo)
    {
        texto = texto?.Trim();
        if (string.IsNullOrEmpty(texto)) return null;
        return texto.Length > maximo ? texto[..maximo] : texto;
    }
}
