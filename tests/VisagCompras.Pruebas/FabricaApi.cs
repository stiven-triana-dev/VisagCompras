using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VisagCompras.Api.Datos;

namespace VisagCompras.Pruebas;

public class FabricaApi : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly string CadenaDePrueba =
        Environment.GetEnvironmentVariable("CONEXION_PRUEBAS")
        ?? "Host=localhost;Port=5432;Database=visagcompras_test;Username=visag;Password=visag_local_test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("DATABASE_URL", "");
        builder.UseSetting("ConnectionStrings:Compras", CadenaDePrueba);
        builder.UseSetting("MIGRAR_AL_INICIAR", "false");
    }

    public async Task InitializeAsync()
    {
        using var alcance = Services.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<ComprasContexto>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task VaciarAsync()
    {
        using var alcance = Services.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<ComprasContexto>();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE compras.proveedores RESTART IDENTITY CASCADE");
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
}

[CollectionDefinition("api")]
public class ColeccionApi : ICollectionFixture<FabricaApi>;
