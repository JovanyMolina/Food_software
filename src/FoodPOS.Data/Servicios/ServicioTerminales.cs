using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data.Servicios;

/// <summary>Registra cada PC que se conecta al servidor de base de datos.</summary>
public class ServicioTerminales
{
    private readonly IDbContextFactory<ContextoPos> _fabrica;

    public ServicioTerminales(IDbContextFactory<ContextoPos> fabrica) => _fabrica = fabrica;

    public async Task<List<Terminal>> ObtenerTerminalesAsync()
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        return await bd.Terminales.AsNoTracking().Where(t => t.Activa).OrderBy(t => t.Nombre).ToListAsync();
    }

    public async Task<Terminal> RegistrarAsync(string nombre)
    {
        await using var bd = await _fabrica.CreateDbContextAsync();
        var terminal = await bd.Terminales.FirstOrDefaultAsync(t => t.Nombre == nombre);
        if (terminal is null)
        {
            terminal = new Terminal { Nombre = nombre };
            bd.Terminales.Add(terminal);
        }
        else
        {
            if (!terminal.Activa)
                throw new InvalidOperationException($"La terminal '{nombre}' está desactivada por el administrador.");
            terminal.UltimaConexion = DateTime.UtcNow;
        }
        await bd.SaveChangesAsync();
        return terminal;
    }
}
