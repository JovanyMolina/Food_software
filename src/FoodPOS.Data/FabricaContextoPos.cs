using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FoodPOS.Data;

public static class BaseDatosPos
{
    /// <summary>Configuración común: PostgreSQL, nombres en minúsculas_con_guion y tabla de historial en español.</summary>
    public static void Configurar(DbContextOptionsBuilder opciones, string cadenaConexion) =>
        opciones
            .UseNpgsql(cadenaConexion, npgsql => npgsql.MigrationsHistoryTable("historial_migraciones"))
            .UseSnakeCaseNamingConvention();
}

/// <summary>
/// Solo la usa "dotnet ef" para generar migraciones; no se conecta a la BD para eso.
/// (IDesignTimeDbContextFactory es un nombre fijo de Entity Framework).
/// </summary>
public class FabricaContextoPos : IDesignTimeDbContextFactory<ContextoPos>
{
    public ContextoPos CreateDbContext(string[] argumentos)
    {
        var cadenaConexion = Environment.GetEnvironmentVariable("FOODPOS_CONEXION")
            ?? "Host=localhost;Port=5432;Database=foot_software;Username=admin;Password=solo_para_migraciones";
        var opciones = new DbContextOptionsBuilder<ContextoPos>();
        BaseDatosPos.Configurar(opciones, cadenaConexion);
        return new ContextoPos(opciones.Options);
    }
}
