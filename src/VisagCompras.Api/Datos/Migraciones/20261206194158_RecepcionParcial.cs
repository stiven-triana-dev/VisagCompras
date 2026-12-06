using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace VisagCompras.Api.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class RecepcionParcial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_ordenes_estado",
                schema: "compras",
                table: "ordenes");

            migrationBuilder.AddColumn<int>(
                name: "cantidad_recibida",
                schema: "compras",
                table: "lineas_orden",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "recepciones",
                schema: "compras",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    orden_id = table.Column<int>(type: "integer", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false),
                    recibida_en = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    recibida_por = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recepciones", x => x.id);
                    table.ForeignKey(
                        name: "fk_recepciones_ordenes_orden_id",
                        column: x => x.orden_id,
                        principalSchema: "compras",
                        principalTable: "ordenes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "lineas_recepcion",
                schema: "compras",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    recepcion_id = table.Column<int>(type: "integer", nullable: false),
                    linea_orden_id = table.Column<int>(type: "integer", nullable: false),
                    cantidad = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lineas_recepcion", x => x.id);
                    table.CheckConstraint("ck_lineas_recepcion_cantidad", "cantidad > 0");
                    table.ForeignKey(
                        name: "fk_lineas_recepcion_lineas_orden_linea_orden_id",
                        column: x => x.linea_orden_id,
                        principalSchema: "compras",
                        principalTable: "lineas_orden",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lineas_recepcion_recepciones_recepcion_id",
                        column: x => x.recepcion_id,
                        principalSchema: "compras",
                        principalTable: "recepciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_ordenes_estado",
                schema: "compras",
                table: "ordenes",
                sql: "estado IN ('borrador', 'enviada', 'parcial', 'recibida', 'cancelada')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_lineas_orden_recibida",
                schema: "compras",
                table: "lineas_orden",
                sql: "cantidad_recibida BETWEEN 0 AND cantidad");

            migrationBuilder.CreateIndex(
                name: "ix_lineas_recepcion_linea_orden_id",
                schema: "compras",
                table: "lineas_recepcion",
                column: "linea_orden_id");

            migrationBuilder.CreateIndex(
                name: "ix_lineas_recepcion_recepcion_id_linea_orden_id",
                schema: "compras",
                table: "lineas_recepcion",
                columns: new[] { "recepcion_id", "linea_orden_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_recepciones_orden_id_numero",
                schema: "compras",
                table: "recepciones",
                columns: new[] { "orden_id", "numero" },
                unique: true);

            migrationBuilder.Sql("""
                UPDATE compras.lineas_orden l
                   SET cantidad_recibida = l.cantidad
                  FROM compras.ordenes o
                 WHERE o.id = l.orden_id AND o.estado = 'recibida';

                INSERT INTO compras.recepciones (orden_id, numero, recibida_en, recibida_por)
                SELECT id, 1, COALESCE(recibida_en, actualizada_en), COALESCE(recibida_por, 'sin registro')
                  FROM compras.ordenes
                 WHERE estado = 'recibida';

                INSERT INTO compras.lineas_recepcion (recepcion_id, linea_orden_id, cantidad)
                SELECT r.id, l.id, l.cantidad
                  FROM compras.recepciones r
                  JOIN compras.lineas_orden l ON l.orden_id = r.orden_id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lineas_recepcion",
                schema: "compras");

            migrationBuilder.DropTable(
                name: "recepciones",
                schema: "compras");

            migrationBuilder.DropCheckConstraint(
                name: "ck_ordenes_estado",
                schema: "compras",
                table: "ordenes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_lineas_orden_recibida",
                schema: "compras",
                table: "lineas_orden");

            migrationBuilder.DropColumn(
                name: "cantidad_recibida",
                schema: "compras",
                table: "lineas_orden");

            migrationBuilder.AddCheckConstraint(
                name: "ck_ordenes_estado",
                schema: "compras",
                table: "ordenes",
                sql: "estado IN ('borrador', 'enviada', 'recibida', 'cancelada')");
        }
    }
}
