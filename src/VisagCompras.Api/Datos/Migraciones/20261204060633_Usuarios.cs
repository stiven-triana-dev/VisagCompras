using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VisagCompras.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class Usuarios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "cancelada_por",
                schema: "compras",
                table: "ordenes",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "creada_por",
                schema: "compras",
                table: "ordenes",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "visagcompras");

            migrationBuilder.AddColumn<string>(
                name: "enviada_por",
                schema: "compras",
                table: "ordenes",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "recibida_por",
                schema: "compras",
                table: "ordenes",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "usuarios",
                schema: "compras",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    correo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    rol = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: false),
                    clave_hash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    activo = table.Column<bool>(type: "boolean", nullable: false),
                    creado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usuarios", x => x.id);
                    table.CheckConstraint("ck_usuarios_rol", "rol IN ('administrador', 'comprador')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_usuarios_correo",
                schema: "compras",
                table: "usuarios",
                column: "correo",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "usuarios",
                schema: "compras");

            migrationBuilder.DropColumn(
                name: "cancelada_por",
                schema: "compras",
                table: "ordenes");

            migrationBuilder.DropColumn(
                name: "creada_por",
                schema: "compras",
                table: "ordenes");

            migrationBuilder.DropColumn(
                name: "enviada_por",
                schema: "compras",
                table: "ordenes");

            migrationBuilder.DropColumn(
                name: "recibida_por",
                schema: "compras",
                table: "ordenes");
        }
    }
}
