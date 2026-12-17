using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FoodPOS.Data.Migraciones
{
    /// <inheritdoc />
    public partial class DispositivosMoviles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dispositivos_moviles",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    modelo = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    clave_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    codigo = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ultima_ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    fecha_solicitud = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    autorizo_id = table.Column<int>(type: "integer", nullable: true),
                    fecha_autorizacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ultima_conexion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    intentos_fallidos = table.Column<int>(type: "integer", nullable: false),
                    espera_hasta = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dispositivos_moviles", x => x.id);
                    table.ForeignKey(
                        name: "fk_dispositivos_moviles_usuarios_autorizo_id",
                        column: x => x.autorizo_id,
                        principalTable: "usuarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dispositivos_moviles_autorizo_id",
                table: "dispositivos_moviles",
                column: "autorizo_id");

            migrationBuilder.CreateIndex(
                name: "ix_dispositivos_moviles_clave_huella",
                table: "dispositivos_moviles",
                column: "clave_huella",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dispositivos_moviles");
        }
    }
}
