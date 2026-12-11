using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Fase7Insumos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "producto_id",
                table: "alertas_inventario",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "insumo_id",
                table: "alertas_inventario",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "compras",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    proveedor = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    factura = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    notas = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    usuario_id = table.Column<int>(type: "integer", nullable: false),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_compras", x => x.id);
                    table.ForeignKey(
                        name: "fk_compras_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "conteos_inventario",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    notas = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    usuario_id = table.Column<int>(type: "integer", nullable: false),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conteos_inventario", x => x.id);
                    table.ForeignKey(
                        name: "fk_conteos_inventario_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "insumos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    unidad = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    existencia = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    stock_minimo = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    costo_unitario = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_insumos", x => x.id);
                    table.CheckConstraint("ck_insumos_costo", "costo_unitario >= 0");
                });

            migrationBuilder.CreateTable(
                name: "compra_renglones",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    compra_id = table.Column<int>(type: "integer", nullable: false),
                    insumo_id = table.Column<int>(type: "integer", nullable: true),
                    producto_id = table.Column<int>(type: "integer", nullable: true),
                    descripcion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    cantidad = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    costo_unitario = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false),
                    importe = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_compra_renglones", x => x.id);
                    table.CheckConstraint("ck_compra_renglones_cantidad", "cantidad > 0 AND costo_unitario >= 0");
                    table.CheckConstraint("ck_compra_renglones_origen", "(producto_id IS NULL) <> (insumo_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_compra_renglones_compras_compra_id",
                        column: x => x.compra_id,
                        principalTable: "compras",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_compra_renglones_insumos_insumo_id",
                        column: x => x.insumo_id,
                        principalTable: "insumos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_compra_renglones_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "conteo_renglones",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conteo_id = table.Column<int>(type: "integer", nullable: false),
                    insumo_id = table.Column<int>(type: "integer", nullable: true),
                    producto_id = table.Column<int>(type: "integer", nullable: true),
                    descripcion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    esperado = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    contado = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    diferencia = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    costo_unitario = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conteo_renglones", x => x.id);
                    table.CheckConstraint("ck_conteo_renglones_origen", "(producto_id IS NULL) <> (insumo_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_conteo_renglones_conteos_inventario_conteo_id",
                        column: x => x.conteo_id,
                        principalTable: "conteos_inventario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_conteo_renglones_insumos_insumo_id",
                        column: x => x.insumo_id,
                        principalTable: "insumos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_conteo_renglones_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "movimientos_insumo",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    insumo_id = table.Column<int>(type: "integer", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cantidad = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    existencia_resultante = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    referencia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    usuario_id = table.Column<int>(type: "integer", nullable: true),
                    fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_movimientos_insumo", x => x.id);
                    table.ForeignKey(
                        name: "fk_movimientos_insumo_insumos_insumo_id",
                        column: x => x.insumo_id,
                        principalTable: "insumos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_movimientos_insumo_usuarios_usuario_id",
                        column: x => x.usuario_id,
                        principalTable: "usuarios",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "receta_renglones",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    producto_id = table.Column<int>(type: "integer", nullable: false),
                    insumo_id = table.Column<int>(type: "integer", nullable: false),
                    cantidad = table.Column<decimal>(type: "numeric(12,4)", precision: 12, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receta_renglones", x => x.id);
                    table.CheckConstraint("ck_receta_renglones_cantidad", "cantidad > 0");
                    table.ForeignKey(
                        name: "fk_receta_renglones_insumos_insumo_id",
                        column: x => x.insumo_id,
                        principalTable: "insumos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_receta_renglones_productos_producto_id",
                        column: x => x.producto_id,
                        principalTable: "productos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_alertas_inventario_insumo_pendiente",
                table: "alertas_inventario",
                column: "insumo_id",
                unique: true,
                filter: "atendida = false AND insumo_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_alertas_inventario_origen",
                table: "alertas_inventario",
                sql: "(producto_id IS NULL) <> (insumo_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_compra_renglones_compra_id",
                table: "compra_renglones",
                column: "compra_id");

            migrationBuilder.CreateIndex(
                name: "ix_compra_renglones_insumo_id",
                table: "compra_renglones",
                column: "insumo_id");

            migrationBuilder.CreateIndex(
                name: "ix_compra_renglones_producto_id",
                table: "compra_renglones",
                column: "producto_id");

            migrationBuilder.CreateIndex(
                name: "ix_compras_fecha",
                table: "compras",
                column: "fecha");

            migrationBuilder.CreateIndex(
                name: "ix_compras_usuario_id",
                table: "compras",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ix_conteo_renglones_conteo_id",
                table: "conteo_renglones",
                column: "conteo_id");

            migrationBuilder.CreateIndex(
                name: "ix_conteo_renglones_insumo_id",
                table: "conteo_renglones",
                column: "insumo_id");

            migrationBuilder.CreateIndex(
                name: "ix_conteo_renglones_producto_id",
                table: "conteo_renglones",
                column: "producto_id");

            migrationBuilder.CreateIndex(
                name: "ix_conteos_inventario_usuario_id",
                table: "conteos_inventario",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ix_insumos_nombre",
                table: "insumos",
                column: "nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_insumo_insumo_id_fecha",
                table: "movimientos_insumo",
                columns: new[] { "insumo_id", "fecha" });

            migrationBuilder.CreateIndex(
                name: "ix_movimientos_insumo_usuario_id",
                table: "movimientos_insumo",
                column: "usuario_id");

            migrationBuilder.CreateIndex(
                name: "ix_receta_renglones_insumo_id",
                table: "receta_renglones",
                column: "insumo_id");

            migrationBuilder.CreateIndex(
                name: "ix_receta_renglones_producto_id_insumo_id",
                table: "receta_renglones",
                columns: new[] { "producto_id", "insumo_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_alertas_inventario_insumos_insumo_id",
                table: "alertas_inventario",
                column: "insumo_id",
                principalTable: "insumos",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_alertas_inventario_insumos_insumo_id",
                table: "alertas_inventario");

            migrationBuilder.DropTable(
                name: "compra_renglones");

            migrationBuilder.DropTable(
                name: "conteo_renglones");

            migrationBuilder.DropTable(
                name: "movimientos_insumo");

            migrationBuilder.DropTable(
                name: "receta_renglones");

            migrationBuilder.DropTable(
                name: "compras");

            migrationBuilder.DropTable(
                name: "conteos_inventario");

            migrationBuilder.DropTable(
                name: "insumos");

            migrationBuilder.DropIndex(
                name: "ux_alertas_inventario_insumo_pendiente",
                table: "alertas_inventario");

            migrationBuilder.DropCheckConstraint(
                name: "ck_alertas_inventario_origen",
                table: "alertas_inventario");

            migrationBuilder.DropColumn(
                name: "insumo_id",
                table: "alertas_inventario");

            migrationBuilder.AlterColumn<int>(
                name: "producto_id",
                table: "alertas_inventario",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
