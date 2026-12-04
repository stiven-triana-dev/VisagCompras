using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class ProveedoresApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private readonly HttpClient cliente = fabrica.ClienteAdmin();

    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static ProveedorEntrada Entrada(string nombre = "Textiles Andinos", string nit = "800197268-4", string? telefono = "3001234567", string? correo = "Ventas@Andinos.co") =>
        new(nombre, nit, telefono, correo);

    private async Task<ProveedorRespuesta> CrearAsync(ProveedorEntrada entrada)
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", entrada);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorRespuesta>())!;
    }

    private static async Task<JsonElement> ProblemaAsync(HttpResponseMessage respuesta) =>
        await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<List<ProveedorRespuesta>> ListarAsync(string consulta = "") =>
        (await cliente.GetFromJsonAsync<List<ProveedorRespuesta>>($"/api/proveedores{consulta}"))!;

    [Fact]
    public async Task Crea_un_proveedor_normalizando_nit_y_correo()
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", Entrada(nombre: "  Textiles Andinos ", nit: "800.197.268-4"));

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var creado = (await respuesta.Content.ReadFromJsonAsync<ProveedorRespuesta>())!;
        Assert.Equal("Textiles Andinos", creado.Nombre);
        Assert.Equal("800197268-4", creado.Nit);
        Assert.Equal("ventas@andinos.co", creado.Correo);
        Assert.True(creado.Activo);
        Assert.Equal($"/api/proveedores/{creado.Id}", respuesta.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task No_deja_repetir_un_nit_aunque_se_escriba_distinto()
    {
        await CrearAsync(Entrada());

        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", Entrada(nombre: "Otro", nit: "800.197.268-4"));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("NIT repetido", (await ProblemaAsync(respuesta)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Si_muchos_guardan_el_mismo_nit_a_la_vez_solo_uno_queda_y_los_demas_reciben_409()
    {
        var respuestas = await Task.WhenAll(Enumerable.Range(1, 10)
            .Select(i => cliente.PostAsJsonAsync("/api/proveedores", Entrada(nombre: $"Proveedor {i}"))));

        Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(respuestas.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single(await ListarAsync());
    }

    [Fact]
    public async Task Rechaza_un_nit_con_digito_de_verificacion_equivocado()
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", Entrada(nit: "800197268-5"));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await ProblemaAsync(respuesta);
        Assert.Equal("Los datos enviados no son válidos.", problema.GetProperty("title").GetString());
        Assert.True(problema.GetProperty("errors").TryGetProperty("Nit", out _));
    }

    [Theory]
    [InlineData("", "3001234567", "a@b.co", "Nombre")]
    [InlineData("  a  ", "3001234567", "a@b.co", "Nombre")]
    [InlineData("Textiles", "abc", "a@b.co", "Telefono")]
    [InlineData("Textiles", "3001234567", "no-es-correo", "Correo")]
    public async Task Valida_los_datos_de_entrada(string nombre, string telefono, string correo, string campo)
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", Entrada(nombre, telefono: telefono, correo: correo));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.True((await ProblemaAsync(respuesta)).GetProperty("errors").TryGetProperty(campo, out _));
    }

    [Theory]
    [InlineData("{malo")]
    [InlineData("{\"nombre\":5,\"nit\":\"800197268-4\"}")]
    public async Task Un_json_mal_formado_responde_en_espanol_sin_mostrar_el_codigo(string cuerpo)
    {
        var respuesta = await cliente.PostAsync("/api/proveedores", new StringContent(cuerpo, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var problema = await ProblemaAsync(respuesta);
        Assert.Equal("Los datos enviados no son válidos.", problema.GetProperty("title").GetString());
        var errores = problema.GetProperty("errors");
        Assert.Equal("El cuerpo de la petición no es un JSON válido o tiene un dato con el tipo equivocado.", errores.GetProperty("cuerpo")[0].GetString());
        Assert.Single(errores.EnumerateObject());
    }

    [Theory]
    [InlineData("GET", "/api/no-existe", HttpStatusCode.NotFound, "La ruta no existe.")]
    [InlineData("PATCH", "/api/proveedores/1", HttpStatusCode.MethodNotAllowed, "Esta ruta no acepta ese método.")]
    public async Task Las_rutas_y_metodos_que_no_existen_responden_en_espanol(string metodo, string ruta, HttpStatusCode codigo, string titulo)
    {
        var respuesta = await cliente.SendAsync(new HttpRequestMessage(new HttpMethod(metodo), ruta));

        Assert.Equal(codigo, respuesta.StatusCode);
        Assert.Equal(titulo, (await ProblemaAsync(respuesta)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Obtener_un_proveedor_que_no_existe_da_404()
    {
        var respuesta = await cliente.GetAsync("/api/proveedores/999");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Equal("Proveedor no encontrado", (await ProblemaAsync(respuesta)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Actualiza_los_datos_de_un_proveedor()
    {
        var creado = await CrearAsync(Entrada());

        var respuesta = await cliente.PutAsJsonAsync($"/api/proveedores/{creado.Id}", Entrada(nombre: "Textiles Andinos SAS", telefono: null, correo: null));

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var actualizado = (await cliente.GetFromJsonAsync<ProveedorRespuesta>($"/api/proveedores/{creado.Id}"))!;
        Assert.Equal("Textiles Andinos SAS", actualizado.Nombre);
        Assert.Null(actualizado.Telefono);
        Assert.Null(actualizado.Correo);
        Assert.True(actualizado.ActualizadoEn >= creado.ActualizadoEn);
    }

    [Fact]
    public async Task Al_actualizar_no_deja_tomar_el_nit_de_otro_proveedor()
    {
        await CrearAsync(Entrada());
        var otro = await CrearAsync(Entrada(nombre: "Calzado Medellín", nit: "890903938-8"));

        var respuesta = await cliente.PutAsJsonAsync($"/api/proveedores/{otro.Id}", Entrada(nombre: "Calzado Medellín", nit: "800197268-4"));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
    }

    [Fact]
    public async Task Actualizar_un_proveedor_que_no_existe_da_404()
    {
        var respuesta = await cliente.PutAsJsonAsync("/api/proveedores/999", Entrada());

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
    }

    [Fact]
    public async Task Desactivar_lo_oculta_de_la_lista_sin_borrarlo_y_se_puede_reactivar()
    {
        var creado = await CrearAsync(Entrada());

        Assert.Equal(HttpStatusCode.NoContent, (await cliente.DeleteAsync($"/api/proveedores/{creado.Id}")).StatusCode);
        Assert.Empty(await ListarAsync());
        Assert.False(Assert.Single(await ListarAsync("?incluirInactivos=true")).Activo);

        Assert.Equal(HttpStatusCode.NoContent, (await cliente.PostAsync($"/api/proveedores/{creado.Id}/reactivar", null)).StatusCode);
        Assert.True(Assert.Single(await ListarAsync()).Activo);
    }

    [Fact]
    public async Task Desactivar_un_proveedor_que_no_existe_da_404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.DeleteAsync("/api/proveedores/999")).StatusCode);
    }

    [Fact]
    public async Task Busca_por_nombre_o_nit_sin_importar_mayusculas_y_ordena_por_nombre()
    {
        await CrearAsync(Entrada(nombre: "Textiles Andinos", nit: "800197268-4"));
        await CrearAsync(Entrada(nombre: "Calzado Medellín", nit: "890903938-8"));
        await CrearAsync(Entrada(nombre: "Gorras del Sur", nit: "860002964-4"));

        Assert.Equal("Textiles Andinos", Assert.Single(await ListarAsync("?buscar=TEXTIL")).Nombre);
        Assert.Equal("Calzado Medellín", Assert.Single(await ListarAsync("?buscar=890903")).Nombre);
        Assert.Equal(["Calzado Medellín", "Gorras del Sur", "Textiles Andinos"], (await ListarAsync()).Select(p => p.Nombre));
    }

    [Fact]
    public async Task La_api_responde_su_estado_y_publica_swagger()
    {
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/api/estado")).StatusCode);
        var documento = await cliente.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        Assert.True(documento.GetProperty("paths").TryGetProperty("/api/proveedores", out _));
    }

    [Fact]
    public async Task La_documentacion_muestra_las_reglas_y_un_ejemplo_que_si_se_puede_enviar()
    {
        var documento = await cliente.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var esquema = documento.GetProperty("components").GetProperty("schemas").GetProperty("ProveedorEntrada");

        Assert.Equal(["nit", "nombre"], esquema.GetProperty("required").EnumerateArray().Select(c => c.GetString()!).Order().ToArray());
        var nombre = esquema.GetProperty("properties").GetProperty("nombre");
        Assert.Equal(2, nombre.GetProperty("minLength").GetInt32());
        Assert.Equal(120, nombre.GetProperty("maxLength").GetInt32());
        Assert.False(nombre.TryGetProperty("nullable", out _));
        Assert.Equal("email", esquema.GetProperty("properties").GetProperty("correo").GetProperty("format").GetString());
        Assert.True(esquema.GetProperty("properties").GetProperty("telefono").TryGetProperty("pattern", out _));

        var ejemplo = esquema.GetProperty("example");
        var respuesta = await cliente.PostAsync("/api/proveedores", new StringContent(ejemplo.GetRawText(), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
    }
}
