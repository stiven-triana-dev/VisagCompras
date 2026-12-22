using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class UsuariosApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private readonly HttpClient admin = fabrica.ClienteAdmin();

    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static UsuarioEntrada Nueva(string correo = "Bodega@Visag.test", string rol = Roles.Comprador, string clave = "una-clave-larga-123", string nombre = "Beatriz Bodega") =>
        new(nombre, correo, rol, clave);

    private static async Task<JsonElement> ProblemaAsync(HttpResponseMessage respuesta) =>
        await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    private static IConfiguration Configuracion(params (string Clave, string Valor)[] valores) =>
        new ConfigurationBuilder().AddInMemoryCollection(valores.Select(v => KeyValuePair.Create(v.Clave, (string?)v.Valor))).Build();

    [Fact]
    public async Task El_administrador_crea_un_usuario_que_puede_iniciar_sesion_y_la_clave_queda_cifrada()
    {
        var respuesta = await admin.PostAsJsonAsync("/api/usuarios", Nueva());

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadAsStringAsync();
        Assert.DoesNotContain("clave", cuerpo, StringComparison.OrdinalIgnoreCase);
        var creado = JsonSerializer.Deserialize<UsuarioRespuesta>(cuerpo, JsonSerializerOptions.Web)!;
        Assert.Equal(("bodega@visag.test", Roles.Comprador, true), (creado.Correo, creado.Rol, creado.Activo));

        await using var db = fabrica.NuevoContexto();
        var guardado = await db.Usuarios.SingleAsync(u => u.Id == creado.Id);
        Assert.DoesNotContain("una-clave-larga-123", guardado.ClaveHash);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<Usuario>().VerifyHashedPassword(guardado, guardado.ClaveHash, "una-clave-larga-123"));

        var entrar = await fabrica.ClienteSinSesion("10.2.0.1").PostAsJsonAsync("/api/sesion", new InicioSesion("bodega@visag.test", "una-clave-larga-123"));
        Assert.Equal(HttpStatusCode.OK, entrar.StatusCode);
    }

    [Fact]
    public async Task No_deja_repetir_un_correo_aunque_cambien_las_mayusculas()
    {
        var respuesta = await admin.PostAsJsonAsync("/api/usuarios", Nueva(correo: "COMPRAS@visag.test"));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("Ya existe un usuario con el correo compras@visag.test.", (await ProblemaAsync(respuesta)).GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("Rol", "jefe", "El rol debe ser administrador o comprador.")]
    [InlineData("Clave", "corta", "La clave debe tener entre 10 y 200 caracteres.")]
    [InlineData("Correo", "no-es-correo", "El correo no es válido.")]
    [InlineData("Nombre", "  b  ", "El nombre debe tener entre 2 y 80 caracteres.")]
    public async Task Valida_los_datos_del_usuario(string campo, string valor, string mensaje)
    {
        var entrada = campo switch
        {
            "Rol" => Nueva(rol: valor),
            "Clave" => Nueva(clave: valor),
            "Nombre" => Nueva(nombre: valor),
            _ => Nueva(correo: valor),
        };

        var respuesta = await admin.PostAsJsonAsync("/api/usuarios", entrada);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal(mensaje, (await ProblemaAsync(respuesta)).GetProperty("errors").GetProperty(campo)[0].GetString());
    }

    [Fact]
    public async Task El_administrador_no_puede_desactivarse_a_si_mismo()
    {
        var respuesta = await admin.DeleteAsync($"/api/usuarios/{FabricaApi.Admin.Id}");

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("No puedes desactivar tu propia cuenta", (await ProblemaAsync(respuesta)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Un_usuario_reactivado_vuelve_a_entrar()
    {
        await admin.DeleteAsync($"/api/usuarios/{FabricaApi.Comprador.Id}");

        var reactivado = await admin.PostAsync($"/api/usuarios/{FabricaApi.Comprador.Id}/reactivar", null);

        Assert.True((await reactivado.Content.ReadFromJsonAsync<UsuarioRespuesta>())!.Activo);
        var entrada = await fabrica.ClienteSinSesion("10.3.0.1").PostAsJsonAsync("/api/sesion", new InicioSesion(FabricaApi.Comprador.Correo, FabricaApi.ClaveComprador));
        var sesion = (await entrada.Content.ReadFromJsonAsync<SesionRespuesta>())!;
        Assert.Equal(HttpStatusCode.OK, (await fabrica.ClienteConToken(sesion.Token).GetAsync("/api/ordenes")).StatusCode);
    }

    [Fact]
    public async Task El_primer_administrador_se_crea_solo_si_no_hay_usuarios()
    {
        await fabrica.EjecutarAsync("TRUNCATE compras.usuarios RESTART IDENTITY CASCADE");
        await using var db = fabrica.NuevoContexto();
        var claves = new PasswordHasher<Usuario>();
        var configuracion = Configuracion(("ADMIN_CORREO", " Jefe@Visag.test "), ("ADMIN_CLAVE", "clave-del-primer-admin"));

        Assert.False(await PrimerAdministrador.CrearSiFaltaAsync(db, claves, Configuracion(), DateTime.UtcNow));
        Assert.True(await PrimerAdministrador.CrearSiFaltaAsync(db, claves, configuracion, DateTime.UtcNow));
        Assert.False(await PrimerAdministrador.CrearSiFaltaAsync(db, claves, configuracion, DateTime.UtcNow));

        var jefe = await db.Usuarios.SingleAsync();
        Assert.Equal(("jefe@visag.test", Roles.Administrador, "Administrador"), (jefe.Correo, jefe.Rol, jefe.Nombre));
        Assert.Equal(PasswordVerificationResult.Success, claves.VerifyHashedPassword(jefe, jefe.ClaveHash, "clave-del-primer-admin"));
    }

    [Fact]
    public async Task El_primer_administrador_exige_una_clave_de_al_menos_10_caracteres()
    {
        await fabrica.EjecutarAsync("TRUNCATE compras.usuarios RESTART IDENTITY CASCADE");
        await using var db = fabrica.NuevoContexto();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PrimerAdministrador.CrearSiFaltaAsync(
            db, new PasswordHasher<Usuario>(), Configuracion(("ADMIN_CORREO", "jefe@visag.test"), ("ADMIN_CLAVE", "corta")), DateTime.UtcNow));

        Assert.Equal("ADMIN_CLAVE debe tener al menos 10 caracteres.", error.Message);
        Assert.False(await db.Usuarios.AnyAsync());
    }
}
