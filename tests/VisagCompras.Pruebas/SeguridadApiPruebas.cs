using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using VisagCompras.Api.Demostracion;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;
using VisagCompras.Api.Seguridad;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class SeguridadApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private static int redes;

    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static string RedNueva() => $"2001:db8:77:{Interlocked.Increment(ref redes):x}";

    private static Task<HttpResponseMessage> EntrarAsync(HttpClient cliente, string clave, string? correo = null) =>
        cliente.PostAsJsonAsync("/api/sesion", new InicioSesion(correo ?? FabricaApi.Comprador.Correo, clave));

    private async Task<SesionRespuesta> SesionAsync()
    {
        var respuesta = await EntrarAsync(fabrica.ClienteSinSesion($"{RedNueva()}::1"), FabricaApi.ClaveComprador);
        return (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
    }

    private static HttpClient ClienteDe(WebApplicationFactory<Program> api, string? token, string ip)
    {
        var cliente = api.CreateClient();
        cliente.DefaultRequestHeaders.Add(FabricaApi.CabeceraIp, ip);
        if (token is not null) cliente.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return cliente;
    }

    private static string Base64(string texto) => Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(texto));

    private static StringContent Json(string cuerpo) => new(cuerpo, Encoding.UTF8, "application/json");

    private async Task<int> ProveedorAsync()
    {
        var respuesta = await fabrica.ClienteAdmin().PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Textiles Andinos", "800197268-4", null, null));
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorRespuesta>())!.Id;
    }

    [Fact]
    public async Task Cambiar_de_direccion_dentro_de_la_misma_red_ipv6_no_evita_el_limite()
    {
        var red = RedNueva();
        for (var intento = 1; intento <= SesionController.IntentosPorMinuto; intento++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(fabrica.ClienteSinSesion($"{red}::{intento}"), $"falsa-{intento}")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await EntrarAsync(fabrica.ClienteSinSesion($"{red}:a:b:c:d"), FabricaApi.ClaveComprador)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EntrarAsync(fabrica.ClienteSinSesion($"{RedNueva()}::1"), FabricaApi.ClaveComprador)).StatusCode);
    }

    [Fact]
    public async Task Con_paciencia_tampoco_se_adivina_la_clave_porque_hay_un_tope_por_hora()
    {
        await using var api = fabrica.WithWebHostBuilder(b => b.UseSetting(Limites.PorHora, "3"));
        var cliente = ClienteDe(api, null, $"{RedNueva()}::1");
        for (var intento = 1; intento <= 3; intento++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(cliente, $"falsa-{intento}")).StatusCode);

        var bloqueado = await EntrarAsync(cliente, FabricaApi.ClaveComprador);

        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.StatusCode);
        Assert.True(bloqueado.Headers.RetryAfter?.Delta > TimeSpan.FromMinutes(50));
        Assert.Matches("Espera [0-9]+ minutos", (await bloqueado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/api/estado")).StatusCode);
    }

    [Fact]
    public async Task Los_cambios_seguidos_tienen_un_tope_por_minuto_pero_las_consultas_no()
    {
        await using var api = fabrica.WithWebHostBuilder(b => b.UseSetting(Limites.EscriturasPorMinuto, "2"));
        var cliente = ClienteDe(api, null, $"{RedNueva()}::1");
        var entrada = new RenovacionEntrada("no-existe");
        for (var vez = 1; vez <= 2; vez++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.PostAsJsonAsync("/api/sesion/renovar", entrada)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await cliente.PostAsJsonAsync("/api/sesion/renovar", entrada)).StatusCode);
        for (var vez = 1; vez <= 4; vez++)
            Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/api/estado")).StatusCode);
    }

    [Theory]
    [InlineData("2001:db8:1:2::1", "20010db800010002::/64")]
    [InlineData("2001:db8:1:2:ffff::9", "20010db800010002::/64")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData(null, "desconocida")]
    public void La_red_agrupa_las_direcciones_ipv6(string? ip, string red) =>
        Assert.Equal(red, Limites.Red(ip is null ? null : IPAddress.Parse(ip)));

    [Theory]
    [InlineData("none", "")]
    [InlineData("None", "")]
    [InlineData("HS256", "firma-inventada")]
    public async Task Un_token_sin_firma_o_con_firma_inventada_no_sirve(string algoritmo, string firma)
    {
        var encabezado = Base64($$"""{"alg":"{{algoritmo}}","typ":"JWT"}""");
        var datos = Base64($$"""{"iss":"visagcompras","aud":"visagcompras","exp":4102444800,"sub":"1","correo":"{{FabricaApi.Admin.Correo}}","rol":"administrador","sello":"{{FabricaApi.Admin.Sello}}"}""");

        var respuesta = await fabrica.ClienteConToken($"{encabezado}.{datos}.{Base64(firma)}").GetAsync("/api/usuarios");

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    [Fact]
    public async Task Cambiar_el_rol_dentro_del_token_lo_invalida()
    {
        var partes = (await SesionAsync()).Token.Split('.');
        var datos = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(partes[1]));
        Assert.Contains("\"rol\":\"comprador\"", datos);
        var alterado = $"{partes[0]}.{Base64(datos.Replace("\"rol\":\"comprador\"", "\"rol\":\"administrador\""))}.{partes[2]}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await fabrica.ClienteConToken(alterado).GetAsync("/api/usuarios")).StatusCode);
    }

    [Theory]
    [InlineData("otro-emisor", OpcionesJwt.Audiencia)]
    [InlineData(OpcionesJwt.Emisor, "otra-api")]
    public async Task Un_token_de_otra_api_no_sirve(string emisor, string audiencia)
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = emisor,
            Audience = audiencia,
            Expires = DateTime.UtcNow.AddHours(1),
            Claims = new Dictionary<string, object> { ["sub"] = "1", ["rol"] = Roles.Administrador, ["sello"] = FabricaApi.Admin.Sello.ToString() },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(FabricaApi.ClaveJwt)), SecurityAlgorithms.HmacSha256),
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await fabrica.ClienteConToken(token).GetAsync("/api/proveedores")).StatusCode);
    }

    [Fact]
    public async Task Reactivar_una_cuenta_no_revive_los_tokens_de_antes()
    {
        var admin = fabrica.ClienteAdmin();
        var viejo = fabrica.ClienteConToken((await SesionAsync()).Token);
        await admin.DeleteAsync($"/api/usuarios/{FabricaApi.Comprador.Id}");
        await admin.PostAsync($"/api/usuarios/{FabricaApi.Comprador.Id}/reactivar", null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await viejo.GetAsync("/api/ordenes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fabrica.ClienteConToken((await SesionAsync()).Token).GetAsync("/api/ordenes")).StatusCode);
    }

    [Theory]
    [InlineData("clave")]
    [InlineData("desactivar")]
    public async Task Una_renovacion_a_medias_no_sobrevive_al_cierre_de_las_sesiones(string cierre)
    {
        var sesion = await SesionAsync();
        var robado = TokenDeRenovacion.Nuevo();
        await using var db = fabrica.NuevoContexto();
        await using var renovacion = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM compras.usuarios WHERE id = {FabricaApi.Comprador.Id} FOR UPDATE");
        db.Sesiones.Add(new Sesion
        {
            UsuarioId = FabricaApi.Comprador.Id,
            Familia = Guid.NewGuid(),
            TokenHash = TokenDeRenovacion.Hash(robado),
            CreadaEn = DateTime.UtcNow,
            VenceEn = DateTime.UtcNow.AddDays(7),
        });
        await db.SaveChangesAsync();

        var cerrando = cierre == "clave"
            ? fabrica.ClienteConToken(sesion.Token).PutAsJsonAsync("/api/sesion/clave", new CambioDeClave(FabricaApi.ClaveComprador, "otra-clave-de-prueba"))
            : fabrica.ClienteAdmin().DeleteAsync($"/api/usuarios/{FabricaApi.Comprador.Id}");
        await Task.Delay(700);
        await renovacion.CommitAsync();
        Assert.Equal(HttpStatusCode.OK, (await cerrando).StatusCode);

        if (cierre == "desactivar") await fabrica.ClienteAdmin().PostAsync($"/api/usuarios/{FabricaApi.Comprador.Id}/reactivar", null);
        var respuesta = await fabrica.ClienteSinSesion().PostAsJsonAsync("/api/sesion/renovar", new RenovacionEntrada(robado));
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
    }

    [Fact]
    public async Task Renovar_espera_a_que_termine_un_cambio_de_la_cuenta()
    {
        var sesion = await SesionAsync();
        await using var db = fabrica.NuevoContexto();
        await using var cambio = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"UPDATE compras.usuarios SET activo = FALSE WHERE id = {FabricaApi.Comprador.Id}");

        var renovando = fabrica.ClienteSinSesion().PostAsJsonAsync("/api/sesion/renovar", new RenovacionEntrada(sesion.TokenRenovacion));
        await Task.Delay(700);
        await cambio.CommitAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await renovando).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/proveedores?buscar=a%00b", null)]
    [InlineData("GET", "/api/reportes/costos?productoId=p%00", null)]
    [InlineData("POST", "/api/proveedores", """{"nombre":"Tex\u0000tiles","nit":"800197268-4"}""")]
    [InlineData("POST", "/api/ordenes", """{"proveedorId":1,"notas":"a\u0000b","lineas":[]}""")]
    [InlineData("POST", "/api/usuarios", """{"nombre":"An\u0000a","correo":"ana@visag.test","rol":"comprador","clave":"clave-larga-1"}""")]
    [InlineData("POST", "/api/sesion", """{"correo":"a\u0000@visag.test","clave":"x"}""")]
    public async Task Un_caracter_nulo_se_rechaza_sin_tumbar_la_api(string metodo, string ruta, string? cuerpo)
    {
        if (ruta == "/api/ordenes") await ProveedorAsync();
        var admin = fabrica.ClienteAdmin();
        admin.DefaultRequestHeaders.Add(FabricaApi.CabeceraIp, $"{RedNueva()}::1");

        var respuesta = await admin.SendAsync(new HttpRequestMessage(new HttpMethod(metodo), ruta) { Content = cuerpo is null ? null : Json(cuerpo) });

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
    }

    [Theory]
    [InlineData("""{"proveedorId":1,"lineas":[{"productoId":"p001","tallaId":14,"cantidad":-5,"costoUnitario":100}]}""")]
    [InlineData("""{"proveedorId":1,"lineas":[{"productoId":"p001","tallaId":14,"cantidad":99999999999,"costoUnitario":100}]}""")]
    [InlineData("""{"proveedorId":1,"lineas":[{"productoId":"p001","tallaId":14,"cantidad":1.5,"costoUnitario":100}]}""")]
    [InlineData("""{"proveedorId":1,"lineas":[{"productoId":"p001","tallaId":14,"cantidad":1,"costoUnitario":100000001}]}""")]
    [InlineData("""{"proveedorId":1,"lineas":[{"productoId":"p001' OR '1'='1","tallaId":14,"cantidad":1,"costoUnitario":100}]}""")]
    [InlineData("""{"proveedorId":1,"lineas":[null]}""")]
    [InlineData("""{"proveedorId":1,"lineas":"todas"}""")]
    [InlineData("[]")]
    [InlineData("no es json")]
    public async Task Las_ordenes_mal_escritas_responden_400(string cuerpo)
    {
        await ProveedorAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await fabrica.ClienteAdmin().PostAsync("/api/ordenes", Json(cuerpo))).StatusCode);
    }

    [Fact]
    public async Task Los_datos_de_mas_no_cambian_el_estado_ni_el_autor_de_una_orden()
    {
        await ProveedorAsync();
        var respuesta = await fabrica.ClienteComprador().PostAsync("/api/ordenes", Json("""
            {"id":99,"proveedorId":1,"estado":"recibida","creadaPor":"otra@visag.test","total":1,
             "lineas":[{"productoId":"p001","tallaId":14,"cantidad":3,"cantidadRecibida":3,"costoUnitario":1000}]}
            """));

        var orden = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal((1, EstadoOrden.Borrador, FabricaApi.Comprador.Correo, 3000L, 0), (orden.Id, orden.Estado, orden.CreadaPor, orden.Total, orden.UnidadesRecibidas));
    }

    [Fact]
    public async Task Un_nit_con_digitos_de_otro_alfabeto_no_repite_un_proveedor()
    {
        await ProveedorAsync();
        var disfrazado = string.Concat("800197268".Select(d => (char)(d - '0' + '٠')));
        var aceptados = 0;
        for (var digito = 0; digito <= 9; digito++)
        {
            var respuesta = await fabrica.ClienteAdmin().PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Copia", $"{disfrazado}-{digito}", null, null));
            if (respuesta.StatusCode != HttpStatusCode.BadRequest) aceptados++;
        }

        Assert.Equal(0, aceptados);
    }

    [Fact]
    public async Task Las_respuestas_no_entregan_claves_ni_sellos()
    {
        var sesion = await EntrarAsync(fabrica.ClienteSinSesion($"{RedNueva()}::1"), FabricaApi.ClaveAdmin, FabricaApi.Admin.Correo);
        var usuarios = await fabrica.ClienteAdmin().GetStringAsync("/api/usuarios");

        foreach (var texto in new[] { await sesion.Content.ReadAsStringAsync(), usuarios })
        {
            Assert.DoesNotContain("hash", texto, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sello", texto, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task En_la_demo_no_se_puede_llenar_la_base_sin_limite()
    {
        await using var demo = fabrica.WithWebHostBuilder(b => b.UseSetting("DEMO_ACTIVO", "true"));
        var ip = $"{RedNueva()}::1";
        var entrada = await EntrarAsync(ClienteDe(demo, null, ip), ModoDemo.Clave, ModoDemo.Administrador.Correo);
        var admin = ClienteDe(demo, (await entrada.Content.ReadFromJsonAsync<SesionRespuesta>())!.Token, ip);
        await fabrica.EjecutarAsync("""
            INSERT INTO compras.proveedores (nombre, nit, activo, creado_en, actualizado_en)
            SELECT 'Relleno', 'R' || n, TRUE, NOW(), NOW() FROM generate_series(1, 100) n;
            INSERT INTO compras.usuarios (nombre, correo, rol, clave_hash, activo, creado_en, actualizado_en)
            SELECT 'Relleno', 'r' || n || '@visag.test', 'comprador', 'x', TRUE, NOW(), NOW() FROM generate_series(1, 50) n;
            INSERT INTO compras.ordenes (proveedor_id, estado, creada_por, creada_en, actualizada_en)
            SELECT (SELECT MIN(id) FROM compras.proveedores), 'borrador', 'r', NOW(), NOW() FROM generate_series(1, 300) n;
            """);
        var proveedor = (await admin.GetFromJsonAsync<JsonElement>("/api/proveedores"))[0].GetProperty("id").GetInt32();

        var respuestas = new[]
        {
            await admin.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [])),
            await admin.PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Uno más", "800197268-4", null, null)),
            await admin.PostAsJsonAsync("/api/usuarios", new UsuarioEntrada("Uno más", "uno-mas@visag.test", Roles.Comprador, "clave-larga-1")),
        };

        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal("La demostración está llena", (await respuestas[0].Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }
}
