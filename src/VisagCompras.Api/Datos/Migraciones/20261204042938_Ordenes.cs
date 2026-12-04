using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VisagCompras.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class Ordenes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ordenes",
                schema: "compras",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    proveedor_id = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    notas = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    creada_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    actualizada_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    enviada_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    recibida_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelada_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ordenes", x => x.id);
                    table.CheckConstraint("ck_ordenes_estado", "estado IN ('borrador', 'enviada', 'recibida', 'cancelada')");
                    table.ForeignKey(
                        name: "fk_ordenes_proveedores_proveedor_id",
                        column: x => x.proveedor_id,
                        principalSchema: "compras",
                        principalTable: "proveedores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lineas_orden",
                schema: "compras",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    orden_id = table.Column<int>(type: "integer", nullable: false),
                    producto_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    producto_nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    talla_id = table.Column<int>(type: "integer", nullable: true),
                    talla_nombre = table.Column<string>(type: "character varying(25)", maxLength: 25, nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false),
                    costo_unitario = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lineas_orden", x => x.id);
                    table.CheckConstraint("ck_lineas_orden_cantidad", "cantidad BETWEEN 1 AND 10000");
                    table.CheckConstraint("ck_lineas_orden_costo", "costo_unitario > 0");
                    table.ForeignKey(
                        name: "fk_lineas_orden_ordenes_orden_id",
                        column: x => x.orden_id,
                        principalSchema: "compras",
                        principalTable: "ordenes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_lineas_orden_orden_id_producto_id_talla_id",
                schema: "compras",
                table: "lineas_orden",
                columns: new[] { "orden_id", "producto_id", "talla_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_lineas_orden_producto_id",
                schema: "compras",
                table: "lineas_orden",
                column: "producto_id");

            migrationBuilder.CreateIndex(
                name: "ix_ordenes_estado",
                schema: "compras",
                table: "ordenes",
                column: "estado");

            migrationBuilder.CreateIndex(
                name: "ix_ordenes_proveedor_id",
                schema: "compras",
                table: "ordenes",
                column: "proveedor_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lineas_orden",
                schema: "compras");

            migrationBuilder.DropTable(
                name: "ordenes",
                schema: "compras");
        }
    }
}
