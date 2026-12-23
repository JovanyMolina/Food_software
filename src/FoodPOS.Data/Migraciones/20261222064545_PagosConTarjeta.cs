using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class PagosConTarjeta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "tarjeta_contado",
                table: "sesiones_caja",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tarjeta_esperado",
                table: "sesiones_caja",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tipo_tarjeta",
                table: "pagos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pagos_referencia",
                table: "pagos",
                column: "referencia");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pagos_referencia",
                table: "pagos");

            migrationBuilder.DropColumn(
                name: "tarjeta_contado",
                table: "sesiones_caja");

            migrationBuilder.DropColumn(
                name: "tarjeta_esperado",
                table: "sesiones_caja");

            migrationBuilder.DropColumn(
                name: "tipo_tarjeta",
                table: "pagos");
        }
    }
}
