using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "folio_pedido");

            migrationBuilder.CreateTable(
                name: "categorias",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    orden = table.Column<int>(type: "integer", nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categorias", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "configuraciones",
                columns: table => new
                {
                    clave = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    valor = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_configuraciones", x => x.clave);
                });

            migrationBuilder.CreateTable(
                name: "mesas",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    zona = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mesas", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "terminales",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    activa = table.Column<bool>(type: "boolean", nullable: false),
                    ultima_conexion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_terminales", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "usuarios",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    pin_cifrado = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rol = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    fecha_creacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usuarios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "productos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    categoria_id = table.Column<int>(type: "integer", nullable: false),
                    nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    precio = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    tasa_impuesto = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    imagen_ruta = table.Column<string>(type: "text", nullable: true),
                    controlar_inventario = table.Column<bool>(type: "boolean", nullable: false),
                    existencia = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    stock_minimo = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    unidad_medida = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_productos", x => x.id);
                    table.CheckConstraint("ck_productos_precio", "precio >= 0");
                    table.CheckConstraint("ck_productos_stock_minimo", "stock_minimo >= 0");
                    table.ForeignKey(
                        name: "fk_productos_categorias_categoria_id",
                        column: x => x.categoria_id,
                        principalTable: "categorias",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cajas",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    terminal_id = table.Column<int>(type: "integer", nullable: true),
                    activa = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cajas", x => x.id);
                    table.ForeignKey(
                        name: "fk_cajas_terminales_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminales",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "bitacoras",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    usuario_id = table.Column<int>(type: "integer", nullable: true),
                    terminal_id = table.Column<int>(type: "integer", nullable: true),
                    accion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    detalle = table.Column<string>(type: "text", nullable: true),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bitacoras", x => x.id);
                    table.ForeignKey(
                        name: "fk_bitacoras_terminales_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminales",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_bitacoras_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "alertas_inventario",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    producto_id = table.Column<int>(type: "integer", nullable: false),
                    mensaje = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    existencia = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    atendida = table.Column<bool>(type: "boolean", nullable: false),
                    atendida_por_id = table.Column<int>(type: "integer", nullable: true),
                    fecha_atendida = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alertas_inventario", x => x.id);
                    table.ForeignKey(
                        name: "fk_alertas_inventario_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_alertas_inventario_usuarios_atendida_por_id",
                        column: x => x.atendida_por_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "modificadores",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    producto_id = table.Column<int>(type: "integer", nullable: false),
                    nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    precio_extra = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modificadores", x => x.id);
                    table.ForeignKey(
                        name: "fk_modificadores_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "movimientos_inventario",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    producto_id = table.Column<int>(type: "integer", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cantidad = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    existencia_resultante = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    usuario_id = table.Column<int>(type: "integer", nullable: true),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_movimientos_inventario", x => x.id);
                    table.ForeignKey(
                        name: "fk_movimientos_inventario_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_movimientos_inventario_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "sesiones_caja",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    caja_id = table.Column<int>(type: "integer", nullable: false),
                    usuario_apertura_id = table.Column<int>(type: "integer", nullable: false),
                    fecha_apertura = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fondo_inicial = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    usuario_cierre_id = table.Column<int>(type: "integer", nullable: true),
                    fecha_cierre = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    efectivo_esperado = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    efectivo_contado = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    diferencia = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sesiones_caja", x => x.id);
                    table.CheckConstraint("ck_sesiones_caja_fondo", "fondo_inicial >= 0");
                    table.ForeignKey(
                        name: "fk_sesiones_caja_cajas_caja_id",
                        column: x => x.caja_id,
                        principalTable: "cajas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sesiones_caja_usuarios_usuario_apertura_id",
                        column: x => x.usuario_apertura_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sesiones_caja_usuarios_usuario_cierre_id",
                        column: x => x.usuario_cierre_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "arqueos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sesion_caja_id = table.Column<int>(type: "integer", nullable: false),
                    denominacion = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_arqueos", x => x.id);
                    table.ForeignKey(
                        name: "fk_arqueos_sesiones_caja_sesion_caja_id",
                        column: x => x.sesion_caja_id,
                        principalTable: "sesiones_caja",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "movimientos_caja",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sesion_caja_id = table.Column<int>(type: "integer", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    usuario_id = table.Column<int>(type: "integer", nullable: false),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_movimientos_caja", x => x.id);
                    table.CheckConstraint("ck_movimientos_caja_monto", "monto > 0");
                    table.ForeignKey(
                        name: "fk_movimientos_caja_sesiones_caja_sesion_caja_id",
                        column: x => x.sesion_caja_id,
                        principalTable: "sesiones_caja",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_movimientos_caja_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pedidos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    folio = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('folio_pedido')"),
                    sesion_caja_id = table.Column<int>(type: "integer", nullable: true),
                    mesa_id = table.Column<int>(type: "integer", nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    mesero_id = table.Column<int>(type: "integer", nullable: false),
                    terminal_id = table.Column<int>(type: "integer", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nombre_cliente = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    subtotal = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    descuento = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    impuestos = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    propina = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    fecha_apertura = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fecha_cierre = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pedidos", x => x.id);
                    table.ForeignKey(
                        name: "fk_pedidos_mesas_mesa_id",
                        column: x => x.mesa_id,
                        principalTable: "mesas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedidos_sesiones_caja_sesion_caja_id",
                        column: x => x.sesion_caja_id,
                        principalTable: "sesiones_caja",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedidos_terminales_terminal_id",
                        column: x => x.terminal_id,
                        principalTable: "terminales",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_pedidos_usuarios_mesero_id",
                        column: x => x.mesero_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pagos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    pedido_id = table.Column<int>(type: "integer", nullable: false),
                    sesion_caja_id = table.Column<int>(type: "integer", nullable: false),
                    forma_pago = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    monto = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    referencia = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pagos", x => x.id);
                    table.CheckConstraint("ck_pagos_monto", "monto > 0");
                    table.ForeignKey(
                        name: "fk_pagos_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pagos_sesiones_caja_sesion_caja_id",
                        column: x => x.sesion_caja_id,
                        principalTable: "sesiones_caja",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pedido_detalles",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    pedido_id = table.Column<int>(type: "integer", nullable: false),
                    producto_id = table.Column<int>(type: "integer", nullable: false),
                    cantidad = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    precio_unitario = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    nombre_producto = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    notas = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pedido_detalles", x => x.id);
                    table.CheckConstraint("ck_pedido_detalles_cantidad", "cantidad > 0");
                    table.ForeignKey(
                        name: "fk_pedido_detalles_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pedido_detalles_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cancelaciones",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    pedido_id = table.Column<int>(type: "integer", nullable: false),
                    pedido_detalle_id = table.Column<int>(type: "integer", nullable: true),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    solicito_id = table.Column<int>(type: "integer", nullable: false),
                    autorizo_id = table.Column<int>(type: "integer", nullable: false),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cancelaciones", x => x.id);
                    table.ForeignKey(
                        name: "fk_cancelaciones_pedido_detalles_pedido_detalle_id",
                        column: x => x.pedido_detalle_id,
                        principalTable: "pedido_detalles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cancelaciones_pedidos_pedido_id",
                        column: x => x.pedido_id,
                        principalTable: "pedidos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cancelaciones_usuarios_autorizo_id",
                        column: x => x.autorizo_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cancelaciones_usuarios_solicito_id",
                        column: x => x.solicito_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pedido_detalle_modificadores",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    pedido_detalle_id = table.Column<int>(type: "integer", nullable: false),
                    modificador_id = table.Column<int>(type: "integer", nullable: false),
                    nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    precio = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pedido_detalle_modificadores", x => x.id);
                    table.ForeignKey(
                        name: "fk_pedido_detalle_modificadores_modificadores_modificador_id",
                        column: x => x.modificador_id,
                        principalTable: "modificadores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedido_detalle_modificadores_pedido_detalles_pedido_detalle",
                        column: x => x.pedido_detalle_id,
                        principalTable: "pedido_detalles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_alertas_inventario_atendida_por_id",
                table: "alertas_inventario",
                column: "atendida_por_id");

            migrationBuilder.CreateIndex(
                name: "ux_alertas_inventario_pendiente",
                table: "alertas_inventario",
                column: "producto_id",
                unique: true,
                filter: "atendida = false");

            migrationBuilder.CreateIndex(
                name: "ix_arqueos_sesion_caja_id_denominacion",
                table: "arqueos",
                columns: new[] { "sesion_caja_id", "denominacion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bitacoras_fecha",
                table: "bitacoras",
                column: "fecha");

            migrationBuilder.CreateIndex(
                name: "ix_bitacoras_terminal_id",
                table: "bitacoras",
                column: "terminal_id");

            migrationBuilder.CreateIndex(
                name: "ix_bitacoras_usuario_id",
                table: "bitacoras",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ix_cajas_nombre",
                table: "cajas",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cajas_terminal_id",
                table: "cajas",
                column: "terminal_id");

            migrationBuilder.CreateIndex(
                name: "ix_cancelaciones_autorizo_id",
                table: "cancelaciones",
                column: "autorizo_id");

            migrationBuilder.CreateIndex(
                name: "ix_cancelaciones_pedido_detalle_id",
                table: "cancelaciones",
                column: "pedido_detalle_id");

            migrationBuilder.CreateIndex(
                name: "ix_cancelaciones_pedido_id",
                table: "cancelaciones",
                column: "pedido_id");

            migrationBuilder.CreateIndex(
                name: "ix_cancelaciones_solicito_id",
                table: "cancelaciones",
                column: "solicito_id");

            migrationBuilder.CreateIndex(
                name: "ix_categorias_nombre",
                table: "categorias",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mesas_nombre",
                table: "mesas",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_modificadores_producto_id",
                table: "modificadores",
                column: "producto_id");

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_caja_sesion_caja_id",
                table: "movimientos_caja",
                column: "sesion_caja_id");

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_caja_usuario_id",
                table: "movimientos_caja",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_inventario_producto_id_fecha",
                table: "movimientos_inventario",
                columns: new[] { "producto_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_inventario_usuario_id",
                table: "movimientos_inventario",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ix_pagos_pedido_id",
                table: "pagos",
                column: "pedido_id");

            migrationBuilder.CreateIndex(
                name: "ix_pagos_sesion_caja_id",
                table: "pagos",
                column: "sesion_caja_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalle_modificadores_modificador_id",
                table: "pedido_detalle_modificadores",
                column: "modificador_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalle_modificadores_pedido_detalle_id",
                table: "pedido_detalle_modificadores",
                column: "pedido_detalle_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalles_pedido_id",
                table: "pedido_detalles",
                column: "pedido_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedido_detalles_producto_id",
                table: "pedido_detalles",
                column: "producto_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_estado",
                table: "pedidos",
                column: "estado");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_fecha_apertura",
                table: "pedidos",
                column: "fecha_apertura");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_folio",
                table: "pedidos",
                column: "folio",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_mesa_id",
                table: "pedidos",
                column: "mesa_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_mesero_id",
                table: "pedidos",
                column: "mesero_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_sesion_caja_id",
                table: "pedidos",
                column: "sesion_caja_id");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_terminal_id",
                table: "pedidos",
                column: "terminal_id");

            migrationBuilder.CreateIndex(
                name: "ix_productos_categoria_id_nombre",
                table: "productos",
                columns: new[] { "categoria_id", "nombre" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sesiones_caja_usuario_apertura_id",
                table: "sesiones_caja",
                column: "usuario_apertura_id");

            migrationBuilder.CreateIndex(
                name: "ix_sesiones_caja_usuario_cierre_id",
                table: "sesiones_caja",
                column: "usuario_cierre_id");

            migrationBuilder.CreateIndex(
                name: "ux_sesiones_caja_una_abierta",
                table: "sesiones_caja",
                column: "caja_id",
                unique: true,
                filter: "estado = 'Abierta'");

            migrationBuilder.CreateIndex(
                name: "ix_terminales_nombre",
                table: "terminales",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_usuarios_nombre",
                table: "usuarios",
                column: "nombre",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alertas_inventario");

            migrationBuilder.DropTable(
                name: "arqueos");

            migrationBuilder.DropTable(
                name: "bitacoras");

            migrationBuilder.DropTable(
                name: "cancelaciones");

            migrationBuilder.DropTable(
                name: "configuraciones");

            migrationBuilder.DropTable(
                name: "movimientos_caja");

            migrationBuilder.DropTable(
                name: "movimientos_inventario");

            migrationBuilder.DropTable(
                name: "pagos");

            migrationBuilder.DropTable(
                name: "pedido_detalle_modificadores");

            migrationBuilder.DropTable(
                name: "modificadores");

            migrationBuilder.DropTable(
                name: "pedido_detalles");

            migrationBuilder.DropTable(
                name: "pedidos");

            migrationBuilder.DropTable(
                name: "productos");

            migrationBuilder.DropTable(
                name: "mesas");

            migrationBuilder.DropTable(
                name: "sesiones_caja");

            migrationBuilder.DropTable(
                name: "categorias");

            migrationBuilder.DropTable(
                name: "cajas");

            migrationBuilder.DropTable(
                name: "usuarios");

            migrationBuilder.DropTable(
                name: "terminales");

            migrationBuilder.DropSequence(
                name: "folio_pedido");
        }
    }
}
