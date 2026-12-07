using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class PermisosApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private readonly HttpClient admin = fabrica.ClienteAdmin();
    private readonly HttpClient comprador = fabrica.ClienteComprador();

    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<int> ProveedorAsync()
    {
        var respuesta = await admin.PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Textiles Andinos", "800197268-4", null, null));
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorRespuesta>())!.Id;
    }

    [Fact]
    public async Task El_comprador_crea_y_envia_ordenes_y_el_administrador_las_recibe_con_su_nombre()
    {
        var proveedor = await ProveedorAsync();

        var creada = await comprador.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [new LineaEntrada("p001", 14, 12, 20000)]));
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var orden = (await creada.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal(HttpStatusCode.OK, (await comprador.PostAsync($"/api/ordenes/{orden.Id}/enviar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await comprador.GetAsync("/api/reportes/costos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await comprador.GetAsync("/api/proveedores")).StatusCode);

        var recibida = await admin.PostAsync($"/api/ordenes/{orden.Id}/recibir", null);

        var final = (await recibida.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal(
            (FabricaApi.Comprador.Correo, FabricaApi.Comprador.Correo, FabricaApi.Admin.Correo),
            (final.CreadaPor, final.EnviadaPor, final.RecibidaPor));
        Assert.Equal(FabricaApi.Admin.Correo, Assert.Single(await fabrica.MovimientosAsync()).Usuario);
    }

    [Theory]
    [InlineData("POST", "/api/proveedores")]
    [InlineData("PUT", "/api/proveedores/1")]
    [InlineData("DELETE", "/api/proveedores/1")]
    [InlineData("POST", "/api/proveedores/1/reactivar")]
    [InlineData("POST", "/api/ordenes/1/recibir")]
    [InlineData("POST", "/api/ordenes/1/cancelar")]
    [InlineData("GET", "/api/usuarios")]
    [InlineData("POST", "/api/usuarios")]
    [InlineData("DELETE", "/api/usuarios/1")]
    public async Task El_comprador_no_puede_hacer_lo_que_es_del_administrador(string metodo, string ruta)
    {
        var proveedor = await ProveedorAsync();
        await admin.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [new LineaEntrada("p001", 14, 12, 20000)]));
        await admin.PostAsync("/api/ordenes/1/enviar", null);

        var respuesta = await comprador.SendAsync(new HttpRequestMessage(new HttpMethod(metodo), ruta) { Content = JsonContent.Create(new { }) });

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.Equal("No tienes permiso para esto.", (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Empty(await fabrica.MovimientosAsync());
        Assert.Equal(EstadoOrden.Enviada, (await admin.GetFromJsonAsync<OrdenRespuesta>("/api/ordenes/1"))!.Estado);
    }

    [Fact]
    public async Task Todas_las_rutas_piden_sesion_menos_el_estado_y_las_de_entrar_renovar_y_cerrar()
    {
        var documento = await admin.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var anonimo = fabrica.ClienteSinSesion();
        var publicas = new List<string>();

        foreach (var ruta in documento.GetProperty("paths").EnumerateObject())
        {
            foreach (var operacion in ruta.Value.EnumerateObject())
            {
                var nombre = $"{operacion.Name.ToUpperInvariant()} {ruta.Name}";
                if (!operacion.Value.TryGetProperty("security", out _))
                {
                    publicas.Add(nombre);
                    continue;
                }
                Assert.True(operacion.Value.GetProperty("responses").TryGetProperty("401", out _), $"{nombre} no documenta el 401");
                var peticion = new HttpRequestMessage(new HttpMethod(operacion.Name.ToUpperInvariant()), ruta.Name.Replace("{id}", "1"));
                Assert.True(HttpStatusCode.Unauthorized == (await anonimo.SendAsync(peticion)).StatusCode, $"{nombre} respondió sin sesión");
            }
        }

        Assert.Equal(["GET /api/estado", "POST /api/sesion", "POST /api/sesion/renovar", "POST /api/sesion/cerrar"], publicas);
        var recibir = documento.GetProperty("paths").GetProperty("/api/ordenes/{id}/recibir").GetProperty("post");
        Assert.True(recibir.GetProperty("responses").TryGetProperty("403", out _));
        Assert.EndsWith("**Solo para el rol administrador.**", recibir.GetProperty("description").GetString());
    }
}
