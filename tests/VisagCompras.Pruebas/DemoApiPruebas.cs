using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Demostracion;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class DemoApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private static int ultimaIp;
    private readonly List<WebApplicationFactory<Program>> arrancadas = [];

    public Task InitializeAsync() => fabrica.VaciarAsync();

    public async Task DisposeAsync()
    {
        foreach (var demo in arrancadas) await demo.DisposeAsync();
    }

    private WebApplicationFactory<Program> ArrancarDemo()
    {
        var demo = fabrica.WithWebHostBuilder(b => b
            .UseSetting("DEMO_ACTIVO", "true")
            .UseSetting("ADMIN_CORREO", FabricaApi.Admin.Correo));
        _ = demo.Services;
        arrancadas.Add(demo);
        return demo;
    }

    private static async Task<HttpClient> EntrarAsync(WebApplicationFactory<Program> demo, CuentaDemo cuenta)
    {
        var cliente = demo.CreateClient();
        cliente.DefaultRequestHeaders.Add(FabricaApi.CabeceraIp, $"10.77.0.{Interlocked.Increment(ref ultimaIp) % 250 + 1}");
        var respuesta = await cliente.PostAsJsonAsync("/api/sesion", new InicioSesion(cuenta.Correo, ModoDemo.Clave));
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var sesion = (await respuesta.Content.ReadFromJsonAsync<SesionRespuesta>())!;
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
        return cliente;
    }

    private static async Task<List<OrdenRespuesta>> OrdenesAsync(HttpClient cliente) =>
        (await cliente.GetFromJsonAsync<List<OrdenRespuesta>>("/api/ordenes"))!;

    [Fact]
    public async Task Al_arrancar_carga_las_cuentas_de_prueba_y_datos_de_ejemplo_con_el_catalogo_real()
    {
        var demo = ArrancarDemo();
        var admin = await EntrarAsync(demo, ModoDemo.Administrador);
        var comprador = await EntrarAsync(demo, ModoDemo.Comprador);

        var yo = await comprador.GetFromJsonAsync<UsuarioRespuesta>("/api/sesion/yo");
        Assert.Equal((ModoDemo.Comprador.Nombre, Roles.Comprador), (yo!.Nombre, yo.Rol));

        var proveedores = (await admin.GetFromJsonAsync<List<ProveedorRespuesta>>("/api/proveedores"))!;
        Assert.Equal(3, proveedores.Count);
        Assert.All(proveedores, p => Assert.True(Nit.TryNormalizar(p.Nit, out _)));

        var ordenes = await OrdenesAsync(admin);
        Assert.Equal(
            [EstadoOrden.Borrador, EstadoOrden.Enviada, EstadoOrden.Parcial, EstadoOrden.Recibida, EstadoOrden.Cancelada],
            ordenes.Select(o => o.Estado).Order());
        Assert.Equal("OC-0001", ordenes.Single(o => o.Estado == EstadoOrden.Recibida).Numero);
        Assert.All(ordenes, o => Assert.NotEmpty(o.Lineas));
        var productos = new[] { "p001", "p010", "p030", "p050" };
        Assert.All(ordenes.SelectMany(o => o.Lineas), l => Assert.Contains(l.ProductoId, productos));

        var costos = await admin.GetFromJsonAsync<JsonElement>("/api/reportes/costos");
        Assert.True(costos.GetArrayLength() > 0);
        Assert.Empty(await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Al_arrancar_borra_lo_que_dejaron_los_visitantes_y_conserva_al_dueño()
    {
        var primera = ArrancarDemo();
        var admin = await EntrarAsync(primera, ModoDemo.Administrador);
        var nuevo = await admin.PostAsJsonAsync("/api/usuarios", new UsuarioEntrada("Visitante Curioso", "visita@demo.test", Roles.Comprador, "una-clave-larga-123"));
        Assert.Equal(HttpStatusCode.Created, nuevo.StatusCode);
        var proveedor = await admin.PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Proveedor del visitante", "800197268-4", null, null));
        Assert.Equal(HttpStatusCode.Created, proveedor.StatusCode);
        var desactivado = await admin.DeleteAsync($"/api/proveedores/{(await admin.GetFromJsonAsync<List<ProveedorRespuesta>>("/api/proveedores"))![0].Id}");
        Assert.Equal(HttpStatusCode.NoContent, desactivado.StatusCode);

        var segunda = ArrancarDemo();

        await using var db = fabrica.NuevoContexto();
        var correos = await db.Usuarios.OrderBy(u => u.Correo).Select(u => u.Correo).ToListAsync();
        Assert.Equal([ModoDemo.Administrador.Correo, FabricaApi.Admin.Correo, ModoDemo.Comprador.Correo], correos);
        Assert.Equal(3, await db.Proveedores.CountAsync(p => p.Activo));
        Assert.Equal(3, await db.Proveedores.CountAsync());
        var otra = await EntrarAsync(segunda, ModoDemo.Comprador);
        Assert.Equal(5, (await OrdenesAsync(otra)).Count);
    }

    [Fact]
    public async Task Si_la_demo_ya_arranco_sin_dueño_su_cuenta_se_crea_cuando_se_configura()
    {
        var sinDueño = fabrica.WithWebHostBuilder(b => b.UseSetting("DEMO_ACTIVO", "true"));
        _ = sinDueño.Services;
        arrancadas.Add(sinDueño);

        var conDueño = fabrica.WithWebHostBuilder(b => b
            .UseSetting("DEMO_ACTIVO", "true")
            .UseSetting("ADMIN_CORREO", "Dueno@Visag.test")
            .UseSetting("ADMIN_CLAVE", "clave-del-dueno-123"));
        _ = conDueño.Services;
        arrancadas.Add(conDueño);

        await using var db = fabrica.NuevoContexto();
        var usuarios = await db.Usuarios.OrderBy(u => u.Correo).Select(u => new { u.Correo, u.Rol }).ToListAsync();
        Assert.Equal(
            [new { Correo = ModoDemo.Administrador.Correo, Rol = Roles.Administrador }, new { Correo = ModoDemo.Comprador.Correo, Rol = Roles.Comprador }, new { Correo = "dueno@visag.test", Rol = Roles.Administrador }],
            usuarios);
    }

    [Fact]
    public async Task Recibir_en_la_demo_no_toca_el_inventario_real_y_lo_avisa()
    {
        var demo = ArrancarDemo();
        var admin = await EntrarAsync(demo, ModoDemo.Administrador);
        var enviada = (await OrdenesAsync(admin)).Single(o => o.Estado == EstadoOrden.Enviada);

        var respuesta = await admin.PostAsync($"/api/ordenes/{enviada.Id}/recibir", null);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var recibida = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal((EstadoOrden.Recibida, ModoDemo.Administrador.Correo), (recibida.Estado, recibida.RecibidaPor));
        Assert.Equal(ModoDemo.AvisoRecepcion, recibida.Aviso);
        Assert.Empty(await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Fuera_de_la_demo_recibir_suma_al_inventario_y_no_trae_aviso()
    {
        var admin = fabrica.ClienteAdmin();
        var proveedor = await admin.PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Textiles de prueba", "800197268-4", null, null));
        var proveedorId = (await proveedor.Content.ReadFromJsonAsync<ProveedorRespuesta>())!.Id;
        var creada = await admin.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedorId, null, [new LineaEntrada("p050", null, 4, 7000)]));
        var id = (await creada.Content.ReadFromJsonAsync<OrdenRespuesta>())!.Id;
        await admin.PostAsync($"/api/ordenes/{id}/enviar", null);

        var respuesta = await admin.PostAsync($"/api/ordenes/{id}/recibir", null);

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(cuerpo.TryGetProperty("aviso", out _));
        Assert.Equal(new StockPrueba(4, 1), await fabrica.StockAsync("p050", null));
    }

    [Fact]
    public async Task En_la_demo_las_cuentas_de_prueba_y_la_del_dueño_no_se_pueden_desactivar()
    {
        var demo = ArrancarDemo();
        var admin = await EntrarAsync(demo, ModoDemo.Administrador);
        await using var db = fabrica.NuevoContexto();
        var protegidas = await db.Usuarios
            .Where(u => u.Correo == ModoDemo.Comprador.Correo || u.Correo == FabricaApi.Admin.Correo)
            .Select(u => u.Id).ToListAsync();

        foreach (var id in protegidas)
        {
            var respuesta = await admin.DeleteAsync($"/api/usuarios/{id}");
            Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
            var problema = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Cuenta protegida", problema.GetProperty("title").GetString());
        }
        Assert.Equal(3, await db.Usuarios.CountAsync(u => u.Activo));

        var nuevo = await admin.PostAsJsonAsync("/api/usuarios", new UsuarioEntrada("Visitante Curioso", "visita@demo.test", Roles.Comprador, "una-clave-larga-123"));
        var creado = (await nuevo.Content.ReadFromJsonAsync<UsuarioRespuesta>())!;
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/usuarios/{creado.Id}")).StatusCode);
    }

    [Fact]
    public async Task En_la_demo_las_cuentas_de_prueba_no_cambian_su_clave_pero_un_visitante_si()
    {
        var demo = ArrancarDemo();
        var admin = await EntrarAsync(demo, ModoDemo.Administrador);

        var protegida = await admin.PutAsJsonAsync("/api/sesion/clave", new CambioDeClave(ModoDemo.Clave, "otra-clave-para-la-demo"));

        Assert.Equal(HttpStatusCode.Conflict, protegida.StatusCode);
        Assert.Equal("Cuenta protegida", (await protegida.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/sesion/yo")).StatusCode);

        await admin.PostAsJsonAsync("/api/usuarios", new UsuarioEntrada("Visitante Curioso", "visita@demo.test", Roles.Comprador, "una-clave-larga-123"));
        var visitante = demo.CreateClient();
        visitante.DefaultRequestHeaders.Add(FabricaApi.CabeceraIp, $"10.77.1.{Interlocked.Increment(ref ultimaIp) % 250 + 1}");
        var sesion = (await (await visitante.PostAsJsonAsync("/api/sesion", new InicioSesion("visita@demo.test", "una-clave-larga-123"))).Content.ReadFromJsonAsync<SesionRespuesta>())!;
        visitante.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sesion.Token);
        Assert.Equal(HttpStatusCode.OK, (await visitante.PutAsJsonAsync("/api/sesion/clave", new CambioDeClave("una-clave-larga-123", "la-clave-del-visitante"))).StatusCode);
    }

    [Fact]
    public async Task En_la_demo_se_ven_las_diferencias_entre_sin_cuenta_comprador_y_administrador()
    {
        var demo = ArrancarDemo();
        var sinCuenta = demo.CreateClient();
        var comprador = await EntrarAsync(demo, ModoDemo.Comprador);
        var admin = await EntrarAsync(demo, ModoDemo.Administrador);
        var enviada = (await OrdenesAsync(admin)).Single(o => o.Estado == EstadoOrden.Enviada);

        Assert.Equal(HttpStatusCode.OK, (await sinCuenta.GetAsync("/api/estado")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sinCuenta.GetAsync("/api/ordenes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await comprador.GetAsync("/api/ordenes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await comprador.PostAsync($"/api/ordenes/{enviada.Id}/recibir", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await comprador.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/ordenes/{enviada.Id}/recibir", null)).StatusCode);
    }

    [Fact]
    public async Task La_documentacion_de_la_demo_dice_con_que_cuentas_entrar()
    {
        var demo = ArrancarDemo();
        var documento = await demo.CreateClient().GetStringAsync("/swagger/v1/swagger.json");
        Assert.Contains(ModoDemo.Administrador.Correo, documento);
        Assert.Contains(ModoDemo.Comprador.Correo, documento);
        Assert.Contains(ModoDemo.Clave, documento);

        var normal = await fabrica.CreateClient().GetStringAsync("/swagger/v1/swagger.json");
        Assert.DoesNotContain(ModoDemo.Clave, normal);
    }
}
