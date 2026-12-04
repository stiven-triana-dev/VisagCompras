using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using VisagCompras.Api.Datos;

namespace VisagCompras.Pruebas;

public record StockPrueba(int Cantidad, int Movimientos);
public record MovimientoPrueba(string ProductoId, int? TallaId, string Tipo, int Cantidad, int StockResultante, string Motivo, string Usuario);

public class FabricaApi : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly string CadenaDePrueba =
        Environment.GetEnvironmentVariable("CONEXION_PRUEBAS")
        ?? "Host=localhost;Port=5432;Database=visagcompras_test;Username=visag;Password=visag_local_test";

    private const string Catalogo = """
        INSERT INTO public.sizes (id, name) VALUES (1, 'S'), (2, 'M'), (3, 'L'), (4, '40'), (14, 'Ajustable');
        INSERT INTO public.products (id, name, price) VALUES
          ('p001', 'Gorra curva · Negra 01', 45000),
          ('p010', 'Camiseta oversize · Blanca', 60000),
          ('p030', 'Tenis urbanos · Negros', NULL),
          ('p050', 'Medias tobilleras · Pack x3', 15000);
        INSERT INTO public.product_sizes (product_id, size_id, position) VALUES
          ('p001', 14, 0), ('p010', 1, 0), ('p010', 2, 1), ('p010', 3, 2), ('p030', 4, 0);
        """;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("DATABASE_URL", "");
        builder.UseSetting("ConnectionStrings:Compras", CadenaDePrueba);
        builder.UseSetting("MIGRAR_AL_INICIAR", "false");
    }

    public async Task InitializeAsync()
    {
        using (var alcance = Services.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<ComprasContexto>();
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }
        var carpeta = Path.Combine(AppContext.BaseDirectory, "Esquemas");
        await EjecutarAsync(await File.ReadAllTextAsync(Path.Combine(carpeta, "visagshop_minimo.sql")));
        await EjecutarAsync(await File.ReadAllTextAsync(Path.Combine(carpeta, "visagstock_001_inventario.sql")));
    }

    public Task VaciarAsync() => EjecutarAsync($"""
        TRUNCATE compras.lineas_orden, compras.ordenes, compras.proveedores RESTART IDENTITY CASCADE;
        TRUNCATE inventario.movimientos, inventario.existencias, public.product_sizes, public.products, public.sizes RESTART IDENTITY CASCADE;
        {Catalogo}
        """);

    public async Task EjecutarAsync(string sql)
    {
        await using var conexion = new NpgsqlConnection(CadenaDePrueba);
        await conexion.OpenAsync();
        await using var comando = new NpgsqlCommand(sql, conexion);
        await comando.ExecuteNonQueryAsync();
    }

    public async Task<StockPrueba> StockAsync(string productoId, int? tallaId)
    {
        await using var conexion = new NpgsqlConnection(CadenaDePrueba);
        await conexion.OpenAsync();
        await using var comando = new NpgsqlCommand("""
            SELECT COALESCE(MAX(e.cantidad), 0), COUNT(m.id)::int
              FROM inventario.existencias e
              LEFT JOIN inventario.movimientos m ON m.existencia_id = e.id
             WHERE e.producto_id = $1 AND e.talla_id IS NOT DISTINCT FROM $2
            """, conexion);
        comando.Parameters.Add(new NpgsqlParameter { Value = productoId });
        comando.Parameters.Add(new NpgsqlParameter { Value = (object?)tallaId ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Integer });
        await using var lector = await comando.ExecuteReaderAsync();
        await lector.ReadAsync();
        return new StockPrueba(lector.GetInt32(0), lector.GetInt32(1));
    }

    public async Task<List<MovimientoPrueba>> MovimientosAsync()
    {
        await using var conexion = new NpgsqlConnection(CadenaDePrueba);
        await conexion.OpenAsync();
        await using var comando = new NpgsqlCommand("""
            SELECT e.producto_id, e.talla_id, m.tipo, m.cantidad, m.stock_resultante, m.motivo, m.usuario
              FROM inventario.movimientos m
              JOIN inventario.existencias e ON e.id = m.existencia_id
             ORDER BY m.id
            """, conexion);
        await using var lector = await comando.ExecuteReaderAsync();
        var movimientos = new List<MovimientoPrueba>();
        while (await lector.ReadAsync())
        {
            movimientos.Add(new MovimientoPrueba(
                lector.GetString(0), lector.IsDBNull(1) ? null : lector.GetInt32(1), lector.GetString(2),
                lector.GetInt32(3), lector.GetInt32(4), lector.GetString(5), lector.GetString(6)));
        }
        return movimientos;
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
}

[CollectionDefinition("api")]
public class ColeccionApi : ICollectionFixture<FabricaApi>;
