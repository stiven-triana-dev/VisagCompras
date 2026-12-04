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
    [EndpointDescription("Solo cuenta las órdenes **recibidas**. El costo promedio pondera cada compra por sus unidades; el margen compara ese costo con el precio de venta actual en VisagShop. Si el producto no tiene precio, el margen queda vacío.")]
    public async Task<IEnumerable<CostoProducto>> Costos([FromQuery] string? productoId)
    {
        await db.Database.OpenConnectionAsync();
        await using var comando = new NpgsqlCommand("""
            SELECT l.producto_id,
                   COALESCE(p.name, (ARRAY_AGG(l.producto_nombre ORDER BY o.recibida_en DESC, l.id DESC))[1]),
                   SUM(l.cantidad)::int,
                   (ARRAY_AGG(l.costo_unitario ORDER BY o.recibida_en DESC, l.id DESC))[1],
                   ROUND(SUM(l.cantidad * l.costo_unitario)::numeric / SUM(l.cantidad))::bigint,
                   p.price
              FROM compras.lineas_orden l
              JOIN compras.ordenes o ON o.id = l.orden_id
              LEFT JOIN public.products p ON p.id = l.producto_id
             WHERE o.estado = 'recibida' AND ($1::varchar IS NULL OR l.producto_id = $1)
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
