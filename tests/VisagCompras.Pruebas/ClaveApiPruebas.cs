using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class ClaveApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private const string Correo = "dora@visag.test";
    private const string Clave = "clave-inicial-de-dora";
    private const string ClaveNueva = "clave-nueva-de-dora";

    public async Task InitializeAsync()
    {
        await fabrica.VaciarAsync();
        var creado = await fabrica.ClienteAdmin().PostAsJsonAsync("/api/usuarios", new UsuarioEntrada("Dora Compradora", Correo, Roles.Comprador, Clave));
        Assert.Equal(HttpStatusCode.Created, creado.StatusCode);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static int conexiones;

    private async Task<HttpResponseMessage> EntrarAsync(string clave)
    {
        var numero = Interlocked.Increment(ref conexiones);
        return await fabrica.ClienteSinSesion($"10.3.{numero / 250}.{numero % 250 + 1}").PostAsJsonAsync("/api/sesion", new InicioSesion(Correo, clave));
    }

    private async Task<SesionRespuesta> SesionAsync()
    {
        var respuesta = await EntrarAsync(Clave);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
    }

    private Task<HttpResponseMessage> CambiarAsync(string token, string actual, string nueva) =>
        fabrica.ClienteConToken(token).PutAsJsonAsync("/api/sesion/clave", new CambioDeClave(actual, nueva));

    private static async Task<JsonElement> ErroresAsync(HttpResponseMessage respuesta) =>
        (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");

    [Fact]
    public async Task Cambiar_la_clave_cierra_todas_las_sesiones_y_entrega_una_nueva()
    {
        var celular = await SesionAsync();
        var computador = await SesionAsync();

        var respuesta = await CambiarAsync(celular.Token, Clave, ClaveNueva);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var nueva = (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
        Assert.Equal(HttpStatusCode.OK, (await fabrica.ClienteConToken(nueva.Token).GetAsync("/api/sesion/yo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fabrica.ClienteConToken(celular.Token).GetAsync("/api/sesion/yo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fabrica.ClienteConToken(computador.Token).GetAsync("/api/sesion/yo")).StatusCode);
        var renovarViejo = await fabrica.ClienteSinSesion().PostAsJsonAsync("/api/sesion/renovar", new RenovacionEntrada(computador.TokenRenovacion));
        Assert.Equal(HttpStatusCode.Unauthorized, renovarViejo.StatusCode);
        var renovarNuevo = await fabrica.ClienteSinSesion().PostAsJsonAsync("/api/sesion/renovar", new RenovacionEntrada(nueva.TokenRenovacion));
        Assert.Equal(HttpStatusCode.OK, renovarNuevo.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(Clave)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EntrarAsync(ClaveNueva)).StatusCode);
    }

    [Fact]
    public async Task Con_la_clave_actual_mala_responde_400_y_no_cambia_nada()
    {
        var sesion = await SesionAsync();

        var respuesta = await CambiarAsync(sesion.Token, "no-es-mi-clave", ClaveNueva);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("La clave actual no es correcta.", (await ErroresAsync(respuesta)).GetProperty("ClaveActual")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, (await fabrica.ClienteConToken(sesion.Token).GetAsync("/api/sesion/yo")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EntrarAsync(Clave)).StatusCode);
    }

    [Fact]
    public async Task La_clave_nueva_corta_o_igual_a_la_actual_responde_400_en_espanol()
    {
        var sesion = await SesionAsync();

        var corta = await CambiarAsync(sesion.Token, Clave, "corta");
        var igual = await CambiarAsync(sesion.Token, Clave, Clave);

        Assert.Equal(HttpStatusCode.BadRequest, corta.StatusCode);
        Assert.Equal("La clave nueva debe tener entre 10 y 200 caracteres.", (await ErroresAsync(corta)).GetProperty("ClaveNueva")[0].GetString());
        Assert.Equal(HttpStatusCode.BadRequest, igual.StatusCode);
        Assert.Equal("La clave nueva debe ser distinta de la actual.", (await ErroresAsync(igual)).GetProperty("ClaveNueva")[0].GetString());
    }

    [Fact]
    public async Task Sin_sesion_no_se_puede_cambiar_la_clave()
    {
        var respuesta = await fabrica.ClienteSinSesion().PutAsJsonAsync("/api/sesion/clave", new CambioDeClave(Clave, ClaveNueva));

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    [Fact]
    public async Task Bloquea_el_sexto_intento_de_adivinar_la_clave_actual_en_un_minuto()
    {
        var sesion = await SesionAsync();
        for (var intento = 1; intento <= SesionController.IntentosPorMinuto; intento++)
            Assert.Equal(HttpStatusCode.BadRequest, (await CambiarAsync(sesion.Token, $"adivina-{intento}", ClaveNueva)).StatusCode);

        var sexto = await CambiarAsync(sesion.Token, Clave, ClaveNueva);

        Assert.Equal(HttpStatusCode.TooManyRequests, sexto.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EntrarAsync(Clave)).StatusCode);
    }
}
