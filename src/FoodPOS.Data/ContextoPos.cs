using FoodPOS.Domain;
using FoodPOS.Domain.Entidades;
using Microsoft.EntityFrameworkCore;

namespace FoodPOS.Data;

/// <summary>
/// Puente entre las clases de C# y las tablas de PostgreSQL.
/// Los nombres de tablas y columnas se generan en minúsculas con guion bajo
/// (por ejemplo, SesionCaja.FondoInicial → sesiones_caja.fondo_inicial).
/// </summary>
public class ContextoPos : DbContext
{
    public ContextoPos(DbContextOptions<ContextoPos> opciones) : base(opciones) { }

    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Terminal> Terminales => Set<Terminal>();
    public DbSet<Configuracion> Configuraciones => Set<Configuracion>();
    public DbSet<Bitacora> Bitacoras => Set<Bitacora>();

    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<Modificador> Modificadores => Set<Modificador>();
    public DbSet<Mesa> Mesas => Set<Mesa>();

    public DbSet<Caja> Cajas => Set<Caja>();
    public DbSet<SesionCaja> SesionesCaja => Set<SesionCaja>();
    public DbSet<MovimientoCaja> MovimientosCaja => Set<MovimientoCaja>();
    public DbSet<Arqueo> Arqueos => Set<Arqueo>();

    public DbSet<Pedido> Pedidos => Set<Pedido>();
    public DbSet<PedidoDetalle> PedidoDetalles => Set<PedidoDetalle>();
    public DbSet<PedidoDetalleModificador> PedidoDetalleModificadores => Set<PedidoDetalleModificador>();
    public DbSet<Pago> Pagos => Set<Pago>();
    public DbSet<Cancelacion> Cancelaciones => Set<Cancelacion>();

    public DbSet<MovimientoInventario> MovimientosInventario => Set<MovimientoInventario>();
    public DbSet<AlertaInventario> AlertasInventario => Set<AlertaInventario>();

    // ConfigureConventions y OnModelCreating son nombres fijos de Entity Framework (no se pueden traducir).
    protected override void ConfigureConventions(ModelConfigurationBuilder convenciones)
    {
        // Dinero: numeric(12,2). Nunca float, para que no se pierdan centavos.
        convenciones.Properties<decimal>().HavePrecision(12, 2);

        // Las enumeraciones se guardan como texto legible ("Abierta", "Efectivo", ...).
        convenciones.Properties<RolUsuario>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<EstadoMesa>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<TipoPedido>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<EstadoPedido>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<EstadoDetalle>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<EstadoSesionCaja>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<TipoMovimientoCaja>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<FormaPago>().HaveConversion<string>().HaveMaxLength(20);
        convenciones.Properties<TipoMovimientoInventario>().HaveConversion<string>().HaveMaxLength(20);

        // Todas las fechas se guardan en UTC.
        convenciones.Properties<DateTime>().HaveColumnType("timestamp with time zone");
    }

    protected override void OnModelCreating(ModelBuilder modelo)
    {
        // ---------- Usuarios y terminales ----------
        modelo.Entity<Usuario>(tabla =>
        {
            tabla.Property(u => u.Nombre).HasMaxLength(80).IsRequired();
            tabla.Property(u => u.PinCifrado).HasMaxLength(100).IsRequired();
            tabla.HasIndex(u => u.Nombre).IsUnique();
        });

        modelo.Entity<Terminal>(tabla =>
        {
            tabla.Property(t => t.Nombre).HasMaxLength(60).IsRequired();
            tabla.HasIndex(t => t.Nombre).IsUnique();
        });

        modelo.Entity<Configuracion>(tabla =>
        {
            tabla.HasKey(c => c.Clave);
            tabla.Property(c => c.Clave).HasMaxLength(60);
        });

        modelo.Entity<Bitacora>(tabla =>
        {
            tabla.Property(b => b.Accion).HasMaxLength(60).IsRequired();
            tabla.HasIndex(b => b.Fecha);
        });

        // ---------- Catálogo ----------
        modelo.Entity<Categoria>(tabla =>
        {
            tabla.Property(c => c.Nombre).HasMaxLength(60).IsRequired();
            tabla.HasIndex(c => c.Nombre).IsUnique();
        });

        modelo.Entity<Producto>(tabla =>
        {
            tabla.Property(p => p.Nombre).HasMaxLength(100).IsRequired();
            tabla.Property(p => p.TasaImpuesto).HasPrecision(5, 4);
            tabla.Property(p => p.Existencia).HasPrecision(12, 3);
            tabla.Property(p => p.StockMinimo).HasPrecision(12, 3);
            tabla.Property(p => p.UnidadMedida).HasMaxLength(10);
            tabla.Property(p => p.VersionFila).IsRowVersion(); // usa la columna oculta xmin
            tabla.HasOne(p => p.Categoria).WithMany(c => c.Productos)
                .HasForeignKey(p => p.CategoriaId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasIndex(p => new { p.CategoriaId, p.Nombre }).IsUnique();
            tabla.ToTable(t =>
            {
                t.HasCheckConstraint("ck_productos_precio", "precio >= 0");
                t.HasCheckConstraint("ck_productos_stock_minimo", "stock_minimo >= 0");
            });
        });

        modelo.Entity<Modificador>(tabla =>
        {
            tabla.Property(m => m.Nombre).HasMaxLength(80).IsRequired();
            tabla.HasOne(m => m.Producto).WithMany(p => p.Modificadores)
                .HasForeignKey(m => m.ProductoId).OnDelete(DeleteBehavior.Cascade);
        });

        modelo.Entity<Mesa>(tabla =>
        {
            tabla.Property(m => m.Nombre).HasMaxLength(30).IsRequired();
            tabla.Property(m => m.Zona).HasMaxLength(40);
            tabla.Property(m => m.VersionFila).IsRowVersion();
            tabla.HasIndex(m => m.Nombre).IsUnique();
        });

        // ---------- Caja ----------
        modelo.Entity<Caja>(tabla =>
        {
            tabla.Property(c => c.Nombre).HasMaxLength(40).IsRequired();
            tabla.HasIndex(c => c.Nombre).IsUnique();
            // Cada PC (terminal) puede tener como máximo una caja asignada.
            tabla.HasIndex(c => c.TerminalId).IsUnique().HasDatabaseName("ux_cajas_una_por_terminal");
            tabla.HasOne(c => c.Terminal).WithMany().HasForeignKey(c => c.TerminalId).OnDelete(DeleteBehavior.SetNull);
        });

        modelo.Entity<SesionCaja>(tabla =>
        {
            tabla.Property(s => s.VersionFila).IsRowVersion();
            tabla.Property(s => s.Observaciones).HasMaxLength(300);
            tabla.HasIndex(s => s.FechaApertura);
            tabla.HasOne(s => s.UsuarioApertura).WithMany().HasForeignKey(s => s.UsuarioAperturaId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(s => s.UsuarioCierre).WithMany().HasForeignKey(s => s.UsuarioCierreId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(s => s.Caja).WithMany().HasForeignKey(s => s.CajaId).OnDelete(DeleteBehavior.Restrict);
            // Regla en la BD: una sola sesión abierta por caja, aunque dos PCs lo intenten a la vez.
            tabla.HasIndex(s => s.CajaId).IsUnique().HasFilter("estado = 'Abierta'")
                .HasDatabaseName("ux_sesiones_caja_una_abierta");
            tabla.ToTable(t => t.HasCheckConstraint("ck_sesiones_caja_fondo", "fondo_inicial >= 0"));
        });

        modelo.Entity<MovimientoCaja>(tabla =>
        {
            tabla.Property(m => m.Motivo).HasMaxLength(200).IsRequired();
            tabla.HasOne(m => m.SesionCaja).WithMany(s => s.Movimientos).HasForeignKey(m => m.SesionCajaId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(m => m.Usuario).WithMany().HasForeignKey(m => m.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            tabla.ToTable(t => t.HasCheckConstraint("ck_movimientos_caja_monto", "monto > 0"));
        });

        modelo.Entity<Arqueo>(tabla =>
        {
            tabla.HasOne(a => a.SesionCaja).WithMany(s => s.Arqueos).HasForeignKey(a => a.SesionCajaId).OnDelete(DeleteBehavior.Cascade);
            tabla.HasIndex(a => new { a.SesionCajaId, a.Denominacion }).IsUnique();
        });

        // ---------- Pedidos ----------
        modelo.HasSequence<int>("folio_pedido").StartsAt(1);

        modelo.Entity<Pedido>(tabla =>
        {
            tabla.Property(p => p.Folio).HasDefaultValueSql("nextval('folio_pedido')");
            tabla.HasIndex(p => p.Folio).IsUnique();
            tabla.Property(p => p.NombreCliente).HasMaxLength(100);
            tabla.Property(p => p.Telefono).HasMaxLength(20);
            tabla.Property(p => p.Direccion).HasMaxLength(200);
            // Una mesa solo puede tener un pedido abierto, aunque dos PCs lo intenten al mismo tiempo.
            tabla.HasIndex(p => p.MesaId).IsUnique()
                .HasFilter("estado = 'Abierto' AND mesa_id IS NOT NULL")
                .HasDatabaseName("ux_pedidos_mesa_abierta");
            tabla.Property(p => p.VersionFila).IsRowVersion();
            tabla.HasOne(p => p.Mesero).WithMany().HasForeignKey(p => p.MeseroId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(p => p.SesionCaja).WithMany().HasForeignKey(p => p.SesionCajaId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(p => p.Mesa).WithMany().HasForeignKey(p => p.MesaId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasIndex(p => p.FechaApertura);
            tabla.HasIndex(p => p.Estado);
        });

        modelo.Entity<PedidoDetalle>(tabla =>
        {
            tabla.Property(d => d.Cantidad).HasPrecision(12, 3);
            tabla.Property(d => d.NombreProducto).HasMaxLength(100).IsRequired();
            tabla.Property(d => d.Notas).HasMaxLength(200);
            tabla.HasOne(d => d.Pedido).WithMany(p => p.Detalles).HasForeignKey(d => d.PedidoId).OnDelete(DeleteBehavior.Cascade);
            tabla.HasOne(d => d.Producto).WithMany().HasForeignKey(d => d.ProductoId).OnDelete(DeleteBehavior.Restrict);
            tabla.ToTable(t => t.HasCheckConstraint("ck_pedido_detalles_cantidad", "cantidad > 0"));
        });

        modelo.Entity<PedidoDetalleModificador>(tabla =>
        {
            tabla.Property(m => m.Nombre).HasMaxLength(80).IsRequired();
            tabla.HasOne(m => m.PedidoDetalle).WithMany(d => d.Modificadores).HasForeignKey(m => m.PedidoDetalleId).OnDelete(DeleteBehavior.Cascade);
            tabla.HasOne(m => m.Modificador).WithMany().HasForeignKey(m => m.ModificadorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelo.Entity<Pago>(tabla =>
        {
            tabla.Property(p => p.Referencia).HasMaxLength(60);
            tabla.HasOne(p => p.Pedido).WithMany(p => p.Pagos).HasForeignKey(p => p.PedidoId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(p => p.SesionCaja).WithMany().HasForeignKey(p => p.SesionCajaId).OnDelete(DeleteBehavior.Restrict);
            tabla.ToTable(t => t.HasCheckConstraint("ck_pagos_monto", "monto > 0"));
        });

        modelo.Entity<Cancelacion>(tabla =>
        {
            tabla.Property(c => c.Motivo).HasMaxLength(200).IsRequired();
            tabla.HasOne(c => c.Solicito).WithMany().HasForeignKey(c => c.SolicitoId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(c => c.Autorizo).WithMany().HasForeignKey(c => c.AutorizoId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(c => c.Pedido).WithMany().HasForeignKey(c => c.PedidoId).OnDelete(DeleteBehavior.Restrict);
            tabla.HasOne(c => c.PedidoDetalle).WithMany().HasForeignKey(c => c.PedidoDetalleId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---------- Inventario ----------
        modelo.Entity<MovimientoInventario>(tabla =>
        {
            tabla.Property(m => m.Cantidad).HasPrecision(12, 3);
            tabla.Property(m => m.ExistenciaResultante).HasPrecision(12, 3);
            tabla.Property(m => m.Referencia).HasMaxLength(100);
            tabla.HasIndex(m => new { m.ProductoId, m.Fecha });
        });

        modelo.Entity<AlertaInventario>(tabla =>
        {
            tabla.Property(a => a.Mensaje).HasMaxLength(200).IsRequired();
            tabla.Property(a => a.Existencia).HasPrecision(12, 3);
            tabla.HasOne(a => a.AtendidaPor).WithMany().HasForeignKey(a => a.AtendidaPorId).OnDelete(DeleteBehavior.Restrict);
            // Una sola alerta pendiente por producto.
            tabla.HasIndex(a => a.ProductoId).IsUnique().HasFilter("atendida = false")
                .HasDatabaseName("ux_alertas_inventario_pendiente");
        });
    }
}
