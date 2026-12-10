using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Fase4Ventas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pedidos_mesa_id",
                table: "pedidos");

            migrationBuilder.AddColumn<string>(
                name: "direccion",
                table: "pedidos",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "telefono",
                table: "pedidos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_pedidos_mesa_abierta",
                table: "pedidos",
                column: "mesa_id",
                unique: true,
                filter: "estado = 'Abierto' AND mesa_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_pedidos_mesa_abierta",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "direccion",
                table: "pedidos");

            migrationBuilder.DropColumn(
                name: "telefono",
                table: "pedidos");

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_mesa_id",
                table: "pedidos",
                column: "mesa_id");
        }
    }
}
