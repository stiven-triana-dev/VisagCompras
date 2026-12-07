using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class SesionApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static int conexiones;

    private static string IpNueva()
    {
        var numero = Interlocked.Increment(ref conexiones);
        return $"10.1.{numero / 250}.{numero % 250 + 1}";
    }

    private static Task<HttpResponseMessage> EntrarAsync(HttpClient cliente, string correo, string clave) =>
        cliente.PostAsJsonAsync("/api/sesion", new InicioSesion(correo, clave));

    private static async Task<JsonElement> ProblemaAsync(HttpResponseMessage respuesta) =>
        await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    private static string TokenFirmado(string clave, DateTime emitido, DateTime vence) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = OpcionesJwt.Emisor,
            Audience = OpcionesJwt.Audiencia,
            IssuedAt = emitido,
            NotBefore = emitido,
            Expires = vence,
            Claims = new Dictionary<string, object> { ["sub"] = "1", ["correo"] = FabricaApi.Admin.Correo, ["rol"] = Roles.Administrador },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(clave)), SecurityAlgorithms.HmacSha256),
        });

    [Fact]
    public async Task Inicia_sesion_y_el_token_sirve_para_ver_quien_soy()
    {
        var respuesta = await EntrarAsync(fabrica.ClienteSinSesion(IpNueva()), "  ADMIN@Visag.test ", FabricaApi.ClaveAdmin);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var sesion = (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
        Assert.InRange(sesion.VenceEn - DateTime.UtcNow, TimeSpan.FromMinutes(14.5), TimeSpan.FromMinutes(15));
        Assert.InRange(sesion.RenovacionVenceEn - DateTime.UtcNow, TimeSpan.FromDays(6.99), TimeSpan.FromDays(7));
        Assert.Equal(43, sesion.TokenRenovacion.Length);
        Assert.Equal((FabricaApi.Admin.Correo, Roles.Administrador), (sesion.Usuario.Correo, sesion.Usuario.Rol));

        var yo = await fabrica.ClienteConToken(sesion.Token).GetFromJsonAsync<UsuarioRespuesta>("/api/sesion/yo");
        Assert.Equal(FabricaApi.Admin.Nombre, yo!.Nombre);
    }

    [Fact]
    public async Task Una_clave_mala_y_un_correo_que_no_existe_responden_igual()
    {
        var cliente = fabrica.ClienteSinSesion(IpNueva());

        var claveMala = await EntrarAsync(cliente, FabricaApi.Admin.Correo, "no-es-la-clave");
        var correoQueNoExiste = await EntrarAsync(cliente, "nadie@visag.test", "no-es-la-clave");

        Assert.Equal(HttpStatusCode.Unauthorized, claveMala.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, correoQueNoExiste.StatusCode);
        var (uno, otro) = (await ProblemaAsync(claveMala), await ProblemaAsync(correoQueNoExiste));
        Assert.Equal("Correo o clave incorrectos.", uno.GetProperty("title").GetString());
        Assert.Equal(uno.GetProperty("title").GetString(), otro.GetProperty("title").GetString());
        Assert.Equal(uno.GetProperty("detail").GetString(), otro.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Los_datos_de_inicio_vacios_responden_400_en_espanol()
    {
        var respuesta = await EntrarAsync(fabrica.ClienteSinSesion(IpNueva()), "", "");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var errores = (await ProblemaAsync(respuesta)).GetProperty("errors");
        Assert.Equal("Escribe tu correo.", errores.GetProperty("Correo")[0].GetString());
        Assert.Equal("Escribe tu clave.", errores.GetProperty("Clave")[0].GetString());
    }

    [Fact]
    public async Task Sin_token_responde_401_en_espanol()
    {
        var respuesta = await fabrica.ClienteSinSesion().GetAsync("/api/proveedores");

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        Assert.Equal("Bearer", respuesta.Headers.WwwAuthenticate.Single().Scheme);
        var problema = await ProblemaAsync(respuesta);
        Assert.Equal("Inicia sesión para continuar.", problema.GetProperty("title").GetString());
        Assert.Contains("Authorization: Bearer", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Un_token_firmado_con_otra_clave_no_sirve()
    {
        var falso = TokenFirmado("una-clave-que-no-es-la-de-la-api-0123456789", DateTime.UtcNow, DateTime.UtcNow.AddHours(1));

        var respuesta = await fabrica.ClienteConToken(falso).GetAsync("/api/proveedores");

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    [Fact]
    public async Task Un_token_vencido_no_sirve_y_lo_explica()
    {
        var vencido = TokenFirmado(FabricaApi.ClaveJwt, DateTime.UtcNow.AddHours(-9), DateTime.UtcNow.AddHours(-1));

        var respuesta = await fabrica.ClienteConToken(vencido).GetAsync("/api/proveedores");

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        Assert.Contains("venció", (await ProblemaAsync(respuesta)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Un_usuario_desactivado_no_entra_y_su_token_deja_de_servir()
    {
        var comprador = fabrica.ClienteComprador();
        Assert.Equal(HttpStatusCode.OK, (await comprador.GetAsync("/api/ordenes")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await fabrica.ClienteAdmin().DeleteAsync($"/api/usuarios/{FabricaApi.Comprador.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await comprador.GetAsync("/api/ordenes")).StatusCode);
        var entrar = await EntrarAsync(fabrica.ClienteSinSesion(IpNueva()), FabricaApi.Comprador.Correo, FabricaApi.ClaveComprador);
        Assert.Equal(HttpStatusCode.Unauthorized, entrar.StatusCode);
    }

    [Fact]
    public async Task Bloquea_el_sexto_intento_en_un_minuto_desde_la_misma_conexion()
    {
        var atacante = fabrica.ClienteSinSesion(IpNueva());
        for (var intento = 1; intento <= SesionController.IntentosPorMinuto; intento++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(atacante, FabricaApi.Admin.Correo, $"clave-{intento}")).StatusCode);

        var sexto = await EntrarAsync(atacante, FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);

        Assert.Equal(HttpStatusCode.TooManyRequests, sexto.StatusCode);
        Assert.True(sexto.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Equal("Demasiados intentos.", (await ProblemaAsync(sexto)).GetProperty("title").GetString());
        var otraConexion = await EntrarAsync(fabrica.ClienteSinSesion(IpNueva()), FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin);
        Assert.Equal(HttpStatusCode.OK, otraConexion.StatusCode);
    }

    [Fact]
    public async Task Detras_de_cloudflare_el_limite_usa_la_ip_real_aunque_cambie_el_proxy_o_falsifiquen_otra()
    {
        await using var render = fabrica.WithWebHostBuilder(b => b
            .UseSetting("DETRAS_DE_PROXY", "true")
            .UseSetting("ENCABEZADO_IP_CLIENTE", "CF-Connecting-IP"));
        HttpClient Peticion(string ipReal)
        {
            var cliente = render.CreateClient();
            cliente.DefaultRequestHeaders.Add(FabricaApi.CabeceraIp, IpNueva());
            cliente.DefaultRequestHeaders.Add("X-Forwarded-For", $"203.0.113.{Random.Shared.Next(1, 250)}");
            cliente.DefaultRequestHeaders.Add("CF-Connecting-IP", ipReal);
            return cliente;
        }

        for (var intento = 1; intento <= SesionController.IntentosPorMinuto; intento++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(Peticion("198.51.100.20"), FabricaApi.Admin.Correo, $"clave-{intento}")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await EntrarAsync(Peticion("198.51.100.20"), FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EntrarAsync(Peticion("198.51.100.21"), FabricaApi.Admin.Correo, FabricaApi.ClaveAdmin)).StatusCode);
    }
}
