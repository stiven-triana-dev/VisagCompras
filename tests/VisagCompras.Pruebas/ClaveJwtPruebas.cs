using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

public class ClaveJwtPruebas
{
    private static IConfiguration Con(string? clave) =>
        new ConfigurationBuilder().AddInMemoryCollection([KeyValuePair.Create("JWT_CLAVE", clave)]).Build();

    private static IHostEnvironment Entorno(string nombre) => new HostingEnvironment { EnvironmentName = nombre };

    [Fact]
    public void En_produccion_la_api_no_arranca_sin_JWT_CLAVE()
    {
        var error = Assert.Throws<InvalidOperationException>(() => OpcionesJwt.Desde(Con(null), Entorno(Environments.Production)));
        Assert.StartsWith("Falta la variable JWT_CLAVE.", error.Message);
    }

    [Fact]
    public void Una_JWT_CLAVE_corta_no_se_acepta()
    {
        var error = Assert.Throws<InvalidOperationException>(() => OpcionesJwt.Desde(Con("corta"), Entorno(Environments.Production)));
        Assert.Equal("JWT_CLAVE debe tener al menos 32 caracteres.", error.Message);
    }

    [Fact]
    public void En_desarrollo_sin_JWT_CLAVE_se_inventa_una_distinta_cada_vez()
    {
        var una = OpcionesJwt.Desde(Con(null), Entorno(Environments.Development));
        var otra = OpcionesJwt.Desde(Con(null), Entorno(Environments.Development));

        Assert.Equal(64, una.Llave.Key.Length);
        Assert.NotEqual(una.Llave.Key, otra.Llave.Key);
    }
}
