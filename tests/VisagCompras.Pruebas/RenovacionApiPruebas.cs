using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class RenovacionApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static int conexiones;

    private async Task<SesionRespuesta> EntrarAsync(string correo, string clave)
    {
        var numero = Interlocked.Increment(ref conexiones);
        var respuesta = await fabrica.ClienteSinSesion($"10.2.{numero / 250}.{numero % 250 + 1}").PostAsJsonAsync("/api/sesion", new InicioSesion(correo, clave));
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
    }

    private Task<HttpResponseMessage> RenovarAsync(string token) =>
        fabrica.ClienteSinSesion().PostAsJsonAsync("/api/sesion/renovar", new RenovacionEntrada(token));

    private static async Task<string> DetalleAsync(HttpResponseMessage respuesta) =>
        (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()!;

    [Fact]
    public async Task Renovar_entrega_un_par_nuevo_que_sirve_y_la_base_solo_guarda_el_hash()
    {
        var sesion = await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);

        var respuesta = await RenovarAsync(sesion.TokenRenovacion);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var nueva = (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
        Assert.NotEqual(sesion.TokenRenovacion, nueva.TokenRenovacion);
        var yo = await fabrica.ClienteConToken(nueva.Token).GetFromJsonAsync<UsuarioRespuesta>("/api/sesion/yo");
        Assert.Equal(FabricaApi.Admin.Correo, yo!.Correo);

        await using var db = fabrica.NuevoContexto();
        var guardadas = await db.Sesiones.OrderBy(s => s.Id).ToListAsync();
        Assert.Equal(2, guardadas.Count);
        Assert.Equal(TokenDeRenovacion.Hash(nueva.TokenRenovacion), guardadas[1].TokenHash);
        Assert.DoesNotContain(guardadas, s => s.TokenHash == nueva.TokenRenovacion || s.TokenHash == sesion.TokenRenovacion);
        Assert.Equal(guardadas[0].Familia, guardadas[1].Familia);
        Assert.NotNull(guardadas[0].UsadaEn);
    }

    [Fact]
    public async Task Un_token_de_renovacion_sirve_una_vez_y_reusarlo_cierra_toda_la_sesion()
    {
        var primera = await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);
        var segunda = (await (await RenovarAsync(primera.TokenRenovacion)).Content.ReadFromJsonAsync<SesionRespuesta>())!;

        var reuso = await RenovarAsync(primera.TokenRenovacion);

        Assert.Equal(HttpStatusCode.Unauthorized, reuso.StatusCode);
        Assert.Contains("ya se había usado", await DetalleAsync(reuso));
        var robada = await RenovarAsync(segunda.TokenRenovacion);
        Assert.Equal(HttpStatusCode.Unauthorized, robada.StatusCode);
        Assert.Contains("ya se cerró", await DetalleAsync(robada));
    }

    [Fact]
    public async Task Dos_renovaciones_al_mismo_tiempo_con_el_mismo_token_solo_una_gana()
    {
        var sesion = await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);

        var respuestas = await Task.WhenAll(RenovarAsync(sesion.TokenRenovacion), RenovarAsync(sesion.TokenRenovacion));

        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task Un_token_de_renovacion_vencido_o_inventado_no_sirve()
    {
        var sesion = await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);
        await fabrica.EjecutarAsync("UPDATE compras.sesiones SET vence_en = NOW() - INTERVAL '1 minute'");

        var vencido = await RenovarAsync(sesion.TokenRenovacion);
        var inventado = await RenovarAsync(TokenDeRenovacion.Nuevo());

        Assert.Equal(HttpStatusCode.Unauthorized, vencido.StatusCode);
        Assert.Contains("venció", await DetalleAsync(vencido));
        Assert.Equal(HttpStatusCode.Unauthorized, inventado.StatusCode);
        var problema = await inventado.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("La sesión ya no es válida.", problema.GetProperty("title").GetString());
        Assert.Contains("no existe", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Renovar_sin_token_responde_400_en_espanol()
    {
        var respuesta = await fabrica.ClienteSinSesion().PostAsJsonAsync("/api/sesion/renovar", new { });

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var errores = (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Equal("Envía el token de renovación.", errores.GetProperty("TokenRenovacion")[0].GetString());
    }

    [Fact]
    public async Task Cerrar_sesion_impide_renovar_y_se_puede_repetir()
    {
        var sesion = await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);
        var cliente = fabrica.ClienteSinSesion();

        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync("/api/sesion/cerrar", new RenovacionEntrada(sesion.TokenRenovacion))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsJsonAsync("/api/sesion/cerrar", new RenovacionEntrada(sesion.TokenRenovacion))).StatusCode);

        var renovar = await RenovarAsync(sesion.TokenRenovacion);
        Assert.Equal(HttpStatusCode.Unauthorized, renovar.StatusCode);
        Assert.Contains("ya se cerró", await DetalleAsync(renovar));
    }

    [Fact]
    public async Task Desactivar_un_usuario_cierra_sus_sesiones_aunque_luego_lo_reactiven()
    {
        var sesion = await EntrarAsync(FabricaApi.Comprador.Correo, FabricaApi.ClaveComprador);
        var admin = fabrica.ClienteAdmin();

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/usuarios/{FabricaApi.Comprador.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RenovarAsync(sesion.TokenRenovacion)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/usuarios/{FabricaApi.Comprador.Id}/reactivar", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RenovarAsync(sesion.TokenRenovacion)).StatusCode);
    }

    [Fact]
    public async Task Iniciar_sesion_borra_las_sesiones_vencidas_de_ese_usuario()
    {
        await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);
        await EntrarAsync(FabricaApi.Comprador.Correo, FabricaApi.ClaveComprador);
        await fabrica.EjecutarAsync("UPDATE compras.sesiones SET vence_en = NOW() - INTERVAL '1 day'");

        await EntrarAsync(FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);

        await using var db = fabrica.NuevoContexto();
        Assert.Equal(1, await db.Sesiones.CountAsync(s => s.UsuarioId == FabricaApi.Admin.Id));
        Assert.Equal(1, await db.Sesiones.CountAsync(s => s.UsuarioId == FabricaApi.Comprador.Id));
    }

    [Fact]
    public async Task Un_token_de_acceso_sin_sello_como_los_de_antes_ya_no_sirve()
    {
        var antiguo = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = OpcionesJwt.Emisor,
            Audience = OpcionesJwt.Audiencia,
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow,
            Expires = DateTime.UtcNow.AddMinutes(10),
            Claims = new Dictionary<string, object> { ["sub"] = "1", ["correo"] = FabricaApi.Admin.Correo, ["rol"] = Roles.Administrador },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(FabricaApi.ClaveJwt)), SecurityAlgorithms.HmacSha256),
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await fabrica.ClienteConToken(antiguo).GetAsync("/api/proveedores")).StatusCode);
    }
}
