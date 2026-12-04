using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using VisagCompras.Api.Datos;

namespace VisagCompras.Api.Ordenes;

public record ProductoCatalogo(string Id, string Nombre, IReadOnlyDictionary<int, string> Tallas);

public class CatalogoVisagShop(ComprasContexto db)
{
    public const string TallaUnica = "Única";

    public async Task<Dictionary<string, ProductoCatalogo>> BuscarAsync(IEnumerable<string> ids)
    {
        await using var comando = await ComandoAsync("""
            SELECT p.id, p.name, s.id, s.name
              FROM public.products p
              LEFT JOIN public.product_sizes ps ON ps.product_id = p.id
              LEFT JOIN public.sizes s ON s.id = ps.size_id
             WHERE p.id = ANY($1)
             ORDER BY p.id, ps.position
            """);
        comando.Parameters.Add(new NpgsqlParameter { Value = ids.Distinct().ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Varchar });
        var filas = new List<(string Id, string Nombre, int? TallaId, string? Talla)>();
        await using (var lector = await comando.ExecuteReaderAsync())
        {
            while (await lector.ReadAsync())
                filas.Add((lector.GetString(0), lector.GetString(1), lector.IsDBNull(2) ? null : lector.GetInt32(2), lector.IsDBNull(3) ? null : lector.GetString(3)));
        }
        return filas
            .GroupBy(f => (f.Id, f.Nombre))
            .ToDictionary(
                g => g.Key.Id,
                g => new ProductoCatalogo(g.Key.Id, g.Key.Nombre, g.Where(f => f.TallaId is not null).ToDictionary(f => f.TallaId!.Value, f => f.Talla!)));
    }

    public async Task<(List<LineaOrden> Lineas, Dictionary<string, string> Errores)> ArmarLineasAsync(IReadOnlyList<LineaEntrada> entradas)
    {
        var productos = await BuscarAsync(entradas.Select(e => e.ProductoId));
        var lineas = new List<LineaOrden>();
        var errores = new Dictionary<string, string>();
        var vistas = new HashSet<(string, int?)>();
        for (var i = 0; i < entradas.Count; i++)
        {
            var entrada = entradas[i];
            if (!productos.TryGetValue(entrada.ProductoId, out var producto))
            {
                errores[$"Lineas[{i}].ProductoId"] = $"No existe en VisagShop un producto con el código {entrada.ProductoId}.";
                continue;
            }
            if (entrada.TallaId is null && producto.Tallas.Count > 0)
            {
                errores[$"Lineas[{i}].TallaId"] = "Elige una talla de este producto.";
                continue;
            }
            string talla = TallaUnica;
            if (entrada.TallaId is { } tallaId && !producto.Tallas.TryGetValue(tallaId, out talla!))
            {
                errores[$"Lineas[{i}].TallaId"] = "Esa talla no pertenece al producto.";
                continue;
            }
            if (!vistas.Add((entrada.ProductoId, entrada.TallaId)))
            {
                errores[$"Lineas[{i}]"] = $"El producto {entrada.ProductoId} en talla {talla} ya está en otra línea; súmalo en una sola.";
                continue;
            }
            lineas.Add(new LineaOrden(producto.Id, producto.Nombre, entrada.TallaId, talla, entrada.Cantidad, entrada.CostoUnitario));
        }
        return (lineas, errores);
    }

    public async Task<List<(LineaEntrada Base, long? Precio)>> MuestraAsync(int cantidad)
    {
        await using var comando = await ComandoAsync("""
            SELECT p.id, t.id, p.price
              FROM public.products p
              LEFT JOIN LATERAL (
                SELECT ps.size_id AS id FROM public.product_sizes ps
                 WHERE ps.product_id = p.id ORDER BY ps.position LIMIT 1
              ) t ON TRUE
             ORDER BY md5(p.id)
             LIMIT $1
            """);
        comando.Parameters.Add(new NpgsqlParameter { Value = cantidad });
        var muestra = new List<(LineaEntrada, long?)>();
        await using var lector = await comando.ExecuteReaderAsync();
        while (await lector.ReadAsync())
        {
            var linea = new LineaEntrada(lector.GetString(0), lector.IsDBNull(1) ? null : lector.GetInt32(1), 1, 1);
            muestra.Add((linea, lector.IsDBNull(2) ? null : lector.GetInt32(2)));
        }
        return muestra;
    }

    public async Task<bool> ExisteAsync(string productoId)
    {
        await using var comando = await ComandoAsync("SELECT 1 FROM public.products WHERE id = $1");
        comando.Parameters.Add(new NpgsqlParameter { Value = productoId });
        return await comando.ExecuteScalarAsync() is not null;
    }

    private async Task<NpgsqlCommand> ComandoAsync(string sql)
    {
        await db.Database.OpenConnectionAsync();
        return new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection());
    }
}
