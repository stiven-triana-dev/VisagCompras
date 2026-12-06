using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using VisagCompras.Api.Datos;

namespace VisagCompras.Api.Reportes;

public record CostoProducto(
    string ProductoId,
    string Nombre,
    int UnidadesRecibidas,
    long UltimoCosto,
    long CostoPromedio,
    long? PrecioVenta,
    long? Margen,
    decimal? MargenPorcentaje);

[ApiController]
[Route("api/reportes")]
[Produces("application/json")]
[Tags("Reportes")]
public class CostosController(ComprasContexto db) : ControllerBase
{
    [HttpGet("costos")]
    [EndpointSummary("Costo y margen por producto")]
    [EndpointDescription("Solo cuenta las unidades que **de verdad llegaron** (también las entregas parciales y lo recibido de una orden que luego se canceló). El costo promedio pondera cada compra por sus unidades; el margen compara ese costo con el precio de venta actual en VisagShop. Si el producto no tiene precio, el margen queda vacío.")]
    public async Task<IEnumerable<CostoProducto>> Costos([FromQuery] string? productoId)
    {
        await db.Database.OpenConnectionAsync();
        await using var comando = new NpgsqlCommand("""
            WITH ultima AS (
                SELECT lr.linea_orden_id, MAX(r.recibida_en) AS fecha
                  FROM compras.lineas_recepcion lr
                  JOIN compras.recepciones r ON r.id = lr.recepcion_id
                 GROUP BY lr.linea_orden_id
            )
            SELECT l.producto_id,
                   COALESCE(p.name, (ARRAY_AGG(l.producto_nombre ORDER BY u.fecha DESC, l.id DESC))[1]),
                   SUM(l.cantidad_recibida)::int,
                   (ARRAY_AGG(l.costo_unitario ORDER BY u.fecha DESC, l.id DESC))[1],
                   ROUND(SUM(l.cantidad_recibida * l.costo_unitario)::numeric / SUM(l.cantidad_recibida))::bigint,
                   p.price
              FROM compras.lineas_orden l
              JOIN ultima u ON u.linea_orden_id = l.id
              LEFT JOIN public.products p ON p.id = l.producto_id
             WHERE l.cantidad_recibida > 0 AND ($1::varchar IS NULL OR l.producto_id = $1)
             GROUP BY l.producto_id, p.name, p.price
             ORDER BY 2
            """, (NpgsqlConnection)db.Database.GetDbConnection());
        comando.Parameters.Add(new NpgsqlParameter { Value = (object?)productoId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Varchar });

        var costos = new List<CostoProducto>();
        await using var lector = await comando.ExecuteReaderAsync();
        while (await lector.ReadAsync())
        {
            var promedio = lector.GetInt64(4);
            long? precio = lector.IsDBNull(5) ? null : lector.GetInt32(5);
            long? margen = precio - promedio;
            decimal? porcentaje = precio > 0 ? Math.Round(margen!.Value * 100m / precio.Value, 1, MidpointRounding.AwayFromZero) : null;
            costos.Add(new CostoProducto(lector.GetString(0), lector.GetString(1), lector.GetInt32(2), lector.GetInt64(3), promedio, precio, margen, porcentaje));
        }
        return costos;
    }
}
