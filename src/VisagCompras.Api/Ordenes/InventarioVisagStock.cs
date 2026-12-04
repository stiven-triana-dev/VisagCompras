using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using VisagCompras.Api.Datos;

namespace VisagCompras.Api.Ordenes;

public class InventarioVisagStock(ComprasContexto db)
{
    public const string Usuario = "visagcompras";
    private const int MinimoInicial = 2;

    public async Task SumarAsync(LineaOrden linea, string motivo)
    {
        await db.Database.OpenConnectionAsync();
        var conexion = (NpgsqlConnection)db.Database.GetDbConnection();

        await using (var crear = new NpgsqlCommand($"""
            INSERT INTO inventario.existencias (producto_id, talla_id, minimo) VALUES ($1, $2, {MinimoInicial})
            ON CONFLICT (producto_id, talla_id) DO NOTHING
            """, conexion))
        {
            AgregarProductoYTalla(crear, linea);
            await crear.ExecuteNonQueryAsync();
        }

        int existenciaId, actual;
        await using (var bloquear = new NpgsqlCommand("""
            SELECT id, cantidad FROM inventario.existencias
             WHERE producto_id = $1 AND talla_id IS NOT DISTINCT FROM $2 FOR UPDATE
            """, conexion))
        {
            AgregarProductoYTalla(bloquear, linea);
            await using var lector = await bloquear.ExecuteReaderAsync();
            await lector.ReadAsync();
            existenciaId = lector.GetInt32(0);
            actual = lector.GetInt32(1);
        }

        var resultante = actual + linea.Cantidad;
        await using var sumar = new NpgsqlCommand("""
            UPDATE inventario.existencias SET cantidad = $2, actualizado = NOW() WHERE id = $1;
            """, conexion);
        sumar.Parameters.Add(new NpgsqlParameter { Value = existenciaId });
        sumar.Parameters.Add(new NpgsqlParameter { Value = resultante });
        await sumar.ExecuteNonQueryAsync();

        await using var registrar = new NpgsqlCommand("""
            INSERT INTO inventario.movimientos (existencia_id, tipo, condicion, unidades, cantidad, stock_resultante, motivo, usuario)
            VALUES ($1, 'ingreso', NULL, $2, $2, $3, $4, $5)
            """, conexion);
        registrar.Parameters.Add(new NpgsqlParameter { Value = existenciaId });
        registrar.Parameters.Add(new NpgsqlParameter { Value = linea.Cantidad });
        registrar.Parameters.Add(new NpgsqlParameter { Value = resultante });
        registrar.Parameters.Add(new NpgsqlParameter { Value = motivo });
        registrar.Parameters.Add(new NpgsqlParameter { Value = Usuario });
        await registrar.ExecuteNonQueryAsync();
    }

    private static void AgregarProductoYTalla(NpgsqlCommand comando, LineaOrden linea)
    {
        comando.Parameters.Add(new NpgsqlParameter { Value = linea.ProductoId, NpgsqlDbType = NpgsqlDbType.Varchar });
        comando.Parameters.Add(new NpgsqlParameter { Value = (object?)linea.TallaId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
    }
}
