using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class Fase3Caja : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cajas_terminales_terminal_id",
                table: "cajas");

            migrationBuilder.DropIndex(
                name: "ix_cajas_terminal_id",
                table: "cajas");

            migrationBuilder.AddColumn<string>(
                name: "observaciones",
                table: "sesiones_caja",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sesiones_caja_fecha_apertura",
                table: "sesiones_caja",
                column: "fecha_apertura");

            migrationBuilder.CreateIndex(
                name: "ux_cajas_una_por_terminal",
                table: "cajas",
                column: "terminal_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_cajas_terminales_terminal_id",
                table: "cajas",
                column: "terminal_id",
                principalTable: "terminales",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cajas_terminales_terminal_id",
                table: "cajas");

            migrationBuilder.DropIndex(
                name: "ix_sesiones_caja_fecha_apertura",
                table: "sesiones_caja");

            migrationBuilder.DropIndex(
                name: "ux_cajas_una_por_terminal",
                table: "cajas");

            migrationBuilder.DropColumn(
                name: "observaciones",
                table: "sesiones_caja");

            migrationBuilder.CreateIndex(
                name: "ix_cajas_terminal_id",
                table: "cajas",
                column: "terminal_id");

            migrationBuilder.AddForeignKey(
                name: "fk_cajas_terminales_terminal_id",
                table: "cajas",
                column: "terminal_id",
                principalTable: "terminales",
                principalColumn: "id");
        }
    }
}
