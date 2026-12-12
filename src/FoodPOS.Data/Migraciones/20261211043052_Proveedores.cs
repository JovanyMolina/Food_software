using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Proveedores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "proveedor_id",
                table: "compras",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "proveedores",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    contacto = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    telefono = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    correo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    rfc = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: true),
                    notas = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proveedores", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_compras_proveedor_id",
                table: "compras",
                column: "proveedor_id");

            migrationBuilder.CreateIndex(
                name: "ix_proveedores_nombre",
                table: "proveedores",
                column: "nombre",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_compras_proveedores_proveedor_id",
                table: "compras",
                column: "proveedor_id",
                principalTable: "proveedores",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Los proveedores que ya se escribieron en compras anteriores pasan al catálogo.
            migrationBuilder.Sql("""
                INSERT INTO proveedores (nombre, activo)
                SELECT DISTINCT ON (lower(trim(proveedor))) trim(proveedor), true
                FROM compras WHERE trim(coalesce(proveedor, '')) <> ''
                ORDER BY lower(trim(proveedor)), fecha DESC; -- se queda con como se escribió la última vez
                UPDATE compras c SET proveedor_id = p.id
                FROM proveedores p WHERE lower(trim(c.proveedor)) = lower(p.nombre);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_compras_proveedores_proveedor_id",
                table: "compras");

            migrationBuilder.DropTable(
                name: "proveedores");

            migrationBuilder.DropIndex(
                name: "ix_compras_proveedor_id",
                table: "compras");

            migrationBuilder.DropColumn(
                name: "proveedor_id",
                table: "compras");
        }
    }
}
