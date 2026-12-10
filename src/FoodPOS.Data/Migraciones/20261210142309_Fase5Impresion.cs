using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Fase5Impresion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "enviar_a_cocina",
                table: "categorias",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "enviar_a_cocina",
                table: "categorias");
        }
    }
}
