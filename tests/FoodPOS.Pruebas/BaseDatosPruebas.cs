using System.Text.Json;
using FoodPOS.Data;
using FoodPOS.Data.Servicios;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;

namespace FoodPOS.Pruebas;

/// <summary>
/// Crea una base de datos SOLO para pruebas ("foot_software_pruebas") en el mismo servidor,
/// la borra y la vuelve a crear en cada corrida. Nunca toca la base real.
/// Toma usuario y contraseña de src/FoodPOS.App/appsettings.Local.json
/// (o de la variable de entorno FOODPOS_PRUEBAS_CONEXION).
/// </summary>
public class BaseDatosPruebas : IAsyncLifetime
{
    /// <summary>Con la variable FOODPOS_PRUEBAS_PARTE cada corrida usa su propia base, para correr partes de las pruebas a la vez.</summary>
    public static readonly string NombreBase = Environment.GetEnvironmentVariable("FOODPOS_PRUEBAS_PARTE") is { Length: > 0 } parte
        ? $"foot_software_{parte}_pruebas" : "foot_software_pruebas";

    public IDbContextFactory<ContextoPos> Fabrica { get; }
    public ServicioInventario Inventario { get; }
    public ServicioCatalogo Catalogo { get; }
    public ServicioUsuarios Usuarios { get; }
    public ServicioAutenticacion Autenticacion { get; }
    public ServicioMesas Mesas { get; }
    public ServicioCaja Caja { get; }
    public ServicioPedidos Pedidos { get; }
    public ServicioConfiguracion Configuracion { get; }
    public FoodPOS.Data.Impresion.ServicioImpresion Impresion { get; }
    public ServicioReportes Reportes { get; }
    public ServicioInsumos Insumos { get; }
    public ServicioCompras Compras { get; }
    public ServicioProveedores Proveedores { get; }
    /// <summary>Cadena de conexión a la base de pruebas (para los respaldos con pg_dump).</summary>
    public string CadenaConexion { get; }

    private static int _contador;

    public BaseDatosPruebas()
    {
        var conexion = new NpgsqlConnectionStringBuilder(LeerCadenaConexion()) { Database = NombreBase };

        var opciones = new DbContextOptionsBuilder<ContextoPos>();
        BaseDatosPos.Configurar(opciones, conexion.ConnectionString);
        Fabrica = new PooledDbContextFactory<ContextoPos>(opciones.Options);
        CadenaConexion = conexion.ConnectionString;

        Inventario = new ServicioInventario(Fabrica);
        Catalogo = new ServicioCatalogo(Fabrica, Inventario);
        Usuarios = new ServicioUsuarios(Fabrica);
        Autenticacion = new ServicioAutenticacion(Fabrica);
        Mesas = new ServicioMesas(Fabrica);
        Caja = new ServicioCaja(Fabrica);
        Pedidos = new ServicioPedidos(Fabrica);
        Configuracion = new ServicioConfiguracion(Fabrica);
        Impresion = new FoodPOS.Data.Impresion.ServicioImpresion(Fabrica, Configuracion, Pedidos);
        Reportes = new ServicioReportes(Fabrica);
        Insumos = new ServicioInsumos(Fabrica);
        Compras = new ServicioCompras(Fabrica);
        Proveedores = new ServicioProveedores(Fabrica);
    }

    public async Task InitializeAsync()
    {
        await using var bd = await Fabrica.CreateDbContextAsync();
        // Candado de seguridad: solo se borra una base cuyo nombre termine en "_pruebas".
        var nombre = bd.Database.GetDbConnection().Database;
        if (!nombre.EndsWith("_pruebas"))
            throw new InvalidOperationException($"Por seguridad las pruebas no borran la base \"{nombre}\".");

        await bd.Database.EnsureDeletedAsync();
        await bd.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Texto único para que cada prueba use nombres que no choquen con otras.</summary>
    public static string Unico(string prefijo)
    {
        // Corto (cabe en campos de 40 caracteres) pero sin repetirse.
        return $"{prefijo} {Interlocked.Increment(ref _contador)}-{Guid.NewGuid().ToString("N")[..8]}";
    }

    /// <summary>PIN de 6 dígitos que no se repite durante la corrida.</summary>
    public static string PinUnico() => (100000 + Interlocked.Increment(ref _contador) * 7 % 899999).ToString();

    private Usuario? _cajeroCompartido;

    /// <summary>
    /// Un solo cajero para las pruebas de caja. Crear muchos usuarios hace lento el inicio de sesión
    /// porque cada PIN se compara (con BCrypt) contra todos los usuarios activos.
    /// </summary>
    public async Task<Usuario> ObtenerCajeroCompartidoAsync() =>
        _cajeroCompartido ??= await Usuarios.CrearUsuarioAsync(Unico("Cajero"), PinUnico(), FoodPOS.Domain.RolUsuario.Cajero, null);

    private Usuario? _adminCompartido, _meseroCompartido;

    public async Task<Usuario> ObtenerAdminCompartidoAsync() =>
        _adminCompartido ??= await Usuarios.CrearUsuarioAsync(Unico("Admin"), PinUnico(), FoodPOS.Domain.RolUsuario.Administrador, null);

    public async Task<Usuario> ObtenerMeseroCompartidoAsync() =>
        _meseroCompartido ??= await Usuarios.CrearUsuarioAsync(Unico("Mesero"), PinUnico(), FoodPOS.Domain.RolUsuario.Mesero, null);

    public async Task<Categoria> CrearCategoriaAsync() =>
        await Catalogo.GuardarCategoriaAsync(0, Unico("Categoría"), 0, true, null);

    public async Task<Producto> CrearProductoAsync(bool controlarInventario, decimal existencia = 0, decimal stockMinimo = 0)
    {
        var categoria = await CrearCategoriaAsync();
        return await Catalogo.GuardarProductoAsync(new DatosProducto
        {
            CategoriaId = categoria.Id,
            Nombre = Unico("Producto"),
            Precio = 25,
            ControlarInventario = controlarInventario,
            ExistenciaInicial = existencia,
            StockMinimo = stockMinimo,
        }, null);
    }

    public async Task<Producto> LeerProductoAsync(int id)
    {
        await using var bd = await Fabrica.CreateDbContextAsync();
        return await bd.Productos.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    public async Task<Insumo> CrearInsumoAsync(decimal existencia = 0, decimal minimo = 0, decimal costo = 0, string unidad = "kg") =>
        await Insumos.GuardarInsumoAsync(new DatosInsumo(0, Unico("Insumo"), unidad, minimo, true, existencia, costo), null);

    public async Task<Insumo> LeerInsumoAsync(int id)
    {
        await using var bd = await Fabrica.CreateDbContextAsync();
        return await bd.Insumos.AsNoTracking().SingleAsync(i => i.Id == id);
    }

    public async Task<List<AlertaInventario>> AlertasDeInsumoAsync(int insumoId)
    {
        await using var bd = await Fabrica.CreateDbContextAsync();
        return await bd.AlertasInventario.AsNoTracking().Where(a => a.InsumoId == insumoId).ToListAsync();
    }

    public async Task<List<AlertaInventario>> AlertasDeAsync(int productoId)
    {
        await using var bd = await Fabrica.CreateDbContextAsync();
        return await bd.AlertasInventario.AsNoTracking().Where(a => a.ProductoId == productoId).ToListAsync();
    }

    private static string LeerCadenaConexion()
    {
        var desdeVariable = Environment.GetEnvironmentVariable("FOODPOS_PRUEBAS_CONEXION");
        if (!string.IsNullOrWhiteSpace(desdeVariable)) return desdeVariable;

        // Sube carpetas desde bin/Debug/... hasta encontrar FoodPOS.sln.
        var carpeta = new DirectoryInfo(AppContext.BaseDirectory);
        while (carpeta is not null && !File.Exists(Path.Combine(carpeta.FullName, "FoodPOS.sln")))
            carpeta = carpeta.Parent;
        if (carpeta is null) throw new InvalidOperationException("No encontré FoodPOS.sln.");

        var archivo = Path.Combine(carpeta.FullName, "src", "FoodPOS.App", "appsettings.Local.json");
        if (!File.Exists(archivo))
            throw new InvalidOperationException("Crea src/FoodPOS.App/appsettings.Local.json o define FOODPOS_PRUEBAS_CONEXION.");

        using var json = JsonDocument.Parse(File.ReadAllText(archivo));
        return json.RootElement.GetProperty("BaseDeDatos").GetProperty("Conexion").GetString()!;
    }
}

/// <summary>Todas las clases de prueba comparten la misma base y se ejecutan una tras otra.</summary>
[CollectionDefinition(Nombre)]
public class ColeccionBaseDatos : ICollectionFixture<BaseDatosPruebas>
{
    public const string Nombre = "Base de datos";
}
