using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class OrdenesApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private readonly HttpClient cliente = fabrica.ClienteAdmin();

    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<int> ProveedorAsync(string nombre = "Textiles Andinos", string nit = "800197268-4")
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", new ProveedorEntrada(nombre, nit, null, null));
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorRespuesta>())!.Id;
    }

    private static LineaEntrada Camisetas(int cantidad = 10, long costo = 25000, int? talla = 2) => new("p010", talla, cantidad, costo);
    private static LineaEntrada Gorras(int cantidad = 12, long costo = 20000) => new("p001", 14, cantidad, costo);
    private static LineaEntrada Medias(int cantidad = 24, long costo = 6000) => new("p050", null, cantidad, costo);

    private async Task<OrdenRespuesta> CrearAsync(int proveedorId, params LineaEntrada[] lineas)
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedorId, null, [.. lineas]));
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
    }

    private Task<HttpResponseMessage> AccionAsync(int id, string accion) => cliente.PostAsync($"/api/ordenes/{id}/{accion}", null);

    private async Task<OrdenRespuesta> EnviadaAsync(params LineaEntrada[] lineas)
    {
        var orden = await CrearAsync(await ProveedorAsync(), lineas);
        Assert.Equal(HttpStatusCode.OK, (await AccionAsync(orden.Id, "enviar")).StatusCode);
        return orden;
    }

    private static async Task<JsonElement> ProblemaAsync(HttpResponseMessage respuesta) =>
        await respuesta.Content.ReadFromJsonAsync<JsonElement>();

    private Task<HttpResponseMessage> RecibirAsync(int id, params (int LineaId, int Cantidad)[] llegaron) =>
        cliente.PostAsJsonAsync($"/api/ordenes/{id}/recibir", new RecepcionEntrada([.. llegaron.Select(l => new LineaRecibida(l.LineaId, l.Cantidad))]));

    private async Task<OrdenRespuesta> OrdenAsync(int id) => (await cliente.GetFromJsonAsync<OrdenRespuesta>($"/api/ordenes/{id}"))!;

    private static int LineaDe(OrdenRespuesta orden, string productoId) => orden.Lineas.Single(l => l.ProductoId == productoId).Id;

    [Fact]
    public async Task Crea_un_borrador_con_el_nombre_del_producto_y_la_talla_y_su_total()
    {
        var proveedor = await ProveedorAsync();

        var respuesta = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, "Pedido de diciembre", [Camisetas(10, 25000), Gorras(12, 20000), Medias(24, 6000)]));

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        var orden = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal("OC-0001", orden.Numero);
        Assert.Equal(EstadoOrden.Borrador, orden.Estado);
        Assert.Equal("Textiles Andinos", orden.ProveedorNombre);
        Assert.Equal(46, orden.Unidades);
        Assert.Equal(634000, orden.Total);
        Assert.Equal($"/api/ordenes/{orden.Id}", respuesta.Headers.Location!.AbsolutePath);
        var camiseta = orden.Lineas[0];
        Assert.Equal(("Camiseta oversize · Blanca", "M", 250000L), (camiseta.ProductoNombre, camiseta.TallaNombre, camiseta.Subtotal));
        Assert.Equal(("Gorra curva · Negra 01", "Ajustable"), (orden.Lineas[1].ProductoNombre, orden.Lineas[1].TallaNombre));
        Assert.Equal(("Medias tobilleras · Pack x3", null, "Única"), (orden.Lineas[2].ProductoNombre, orden.Lineas[2].TallaId, orden.Lineas[2].TallaNombre));
    }

    [Theory]
    [InlineData("p999", null, 5, 1000, "Lineas[0].ProductoId", "No existe en VisagShop un producto con el código p999.")]
    [InlineData("p010", null, 5, 1000, "Lineas[0].TallaId", "Elige una talla de este producto.")]
    [InlineData("p010", 4, 5, 1000, "Lineas[0].TallaId", "Esa talla no pertenece al producto.")]
    [InlineData("p001", 2, 5, 1000, "Lineas[0].TallaId", "Esa talla no pertenece al producto.")]
    [InlineData("p050", 2, 5, 1000, "Lineas[0].TallaId", "Esa talla no pertenece al producto.")]
    [InlineData("p010", 2, 0, 1000, "Lineas[0].Cantidad", "La cantidad debe estar entre 1 y 10.000.")]
    [InlineData("p010", 2, 5, 0, "Lineas[0].CostoUnitario", "El costo unitario debe estar entre 1 y 100.000.000 pesos.")]
    [InlineData("x10", 2, 5, 1000, "Lineas[0].ProductoId", "El código del producto se escribe como p010.")]
    public async Task Valida_cada_linea_contra_el_catalogo_de_visagshop(string producto, int? talla, int cantidad, long costo, string campo, string mensaje)
    {
        var proveedor = await ProveedorAsync();

        var respuesta = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [new LineaEntrada(producto, talla, cantidad, costo)]));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        var errores = (await ProblemaAsync(respuesta)).GetProperty("errors");
        Assert.Equal(mensaje, errores.GetProperty(campo)[0].GetString());
    }

    [Fact]
    public async Task No_deja_repetir_el_mismo_producto_y_talla_en_dos_lineas()
    {
        var proveedor = await ProveedorAsync();

        var respuesta = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [Camisetas(3), Camisetas(4)]));

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.True((await ProblemaAsync(respuesta)).GetProperty("errors").TryGetProperty("Lineas[1]", out _));
    }

    [Fact]
    public async Task No_se_le_hacen_ordenes_a_un_proveedor_que_no_existe_o_esta_desactivado()
    {
        var inexistente = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(99, null, [Gorras()]));
        Assert.Equal(HttpStatusCode.BadRequest, inexistente.StatusCode);
        Assert.True((await ProblemaAsync(inexistente)).GetProperty("errors").TryGetProperty("ProveedorId", out _));

        var proveedor = await ProveedorAsync();
        await cliente.DeleteAsync($"/api/proveedores/{proveedor}");
        var inactivo = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [Gorras()]));
        Assert.Equal(HttpStatusCode.Conflict, inactivo.StatusCode);
        Assert.Equal("Proveedor desactivado", (await ProblemaAsync(inactivo)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Un_borrador_se_edita_pero_una_orden_enviada_no()
    {
        var proveedor = await ProveedorAsync();
        var orden = await CrearAsync(proveedor, Camisetas(10));

        var editada = await cliente.PutAsJsonAsync($"/api/ordenes/{orden.Id}", new OrdenEntrada(proveedor, "Solo talla S", [Camisetas(6, 24000, talla: 1)]));
        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        var cuerpo = (await editada.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal(("S", 144000L, "Solo talla S"), (Assert.Single(cuerpo.Lineas).TallaNombre, cuerpo.Total, cuerpo.Notas));

        await AccionAsync(orden.Id, "enviar");
        var tarde = await cliente.PutAsJsonAsync($"/api/ordenes/{orden.Id}", new OrdenEntrada(proveedor, null, [Camisetas(1)]));
        Assert.Equal(HttpStatusCode.Conflict, tarde.StatusCode);
        Assert.Equal("Solo se puede editar una orden en borrador.", (await ProblemaAsync(tarde)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task No_se_envia_una_orden_vacia()
    {
        var orden = await CrearAsync(await ProveedorAsync());

        var respuesta = await AccionAsync(orden.Id, "enviar");

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("No se puede enviar una orden sin productos.", (await ProblemaAsync(respuesta)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Recibir_suma_al_inventario_de_visagstock_y_deja_el_ingreso_en_el_kardex()
    {
        await fabrica.EjecutarAsync("""
            INSERT INTO inventario.existencias (producto_id, talla_id, cantidad, minimo) VALUES ('p010', 2, 3, 2);
            """);
        var orden = await EnviadaAsync(Camisetas(10), Medias(24));

        var respuesta = await AccionAsync(orden.Id, "recibir");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var recibida = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal(EstadoOrden.Recibida, recibida.Estado);
        Assert.NotNull(recibida.RecibidaEn);
        Assert.Equal(FabricaApi.Admin.Correo, recibida.RecibidaPor);
        Assert.Equal(new StockPrueba(13, 1), await fabrica.StockAsync("p010", 2));
        Assert.Equal(new StockPrueba(24, 1), await fabrica.StockAsync("p050", null));
        Assert.Equal(
            [
                new MovimientoPrueba("p010", 2, "ingreso", 10, 13, "OC-0001 · entrega 1 · Textiles Andinos", FabricaApi.Admin.Correo),
                new MovimientoPrueba("p050", null, "ingreso", 24, 24, "OC-0001 · entrega 1 · Textiles Andinos", FabricaApi.Admin.Correo),
            ],
            await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Solo_se_recibe_una_orden_enviada_y_un_borrador_no_toca_el_inventario()
    {
        var orden = await CrearAsync(await ProveedorAsync(), Gorras());

        var respuesta = await AccionAsync(orden.Id, "recibir");

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal("Solo se puede recibir una orden enviada o recibida en parte.", (await ProblemaAsync(respuesta)).GetProperty("detail").GetString());
        Assert.Empty(await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Si_dos_personas_reciben_la_misma_orden_a_la_vez_el_stock_sube_una_sola_vez()
    {
        var orden = await EnviadaAsync(Gorras(12));

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AccionAsync(orden.Id, "recibir")));

        Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(respuestas.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(new StockPrueba(12, 1), await fabrica.StockAsync("p001", 14));
    }

    [Fact]
    public async Task Si_una_linea_falla_al_recibir_no_cambia_nada()
    {
        var orden = await EnviadaAsync(Gorras(12), Camisetas(10));
        await fabrica.EjecutarAsync("DELETE FROM public.products WHERE id = 'p010'");

        var respuesta = await AccionAsync(orden.Id, "recibir");

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Contains("p010", (await ProblemaAsync(respuesta)).GetProperty("detail").GetString());
        Assert.Empty(await fabrica.MovimientosAsync());
        Assert.Equal(new StockPrueba(0, 0), await fabrica.StockAsync("p001", 14));
        var sigue = (await cliente.GetFromJsonAsync<OrdenRespuesta>($"/api/ordenes/{orden.Id}"))!;
        Assert.Equal(EstadoOrden.Enviada, sigue.Estado);
    }

    [Fact]
    public async Task Una_orden_enviada_se_puede_cancelar_y_despues_no_se_recibe()
    {
        var orden = await EnviadaAsync(Gorras());

        var cancelada = await AccionAsync(orden.Id, "cancelar");
        Assert.Equal(HttpStatusCode.OK, cancelada.StatusCode);
        Assert.Equal(EstadoOrden.Cancelada, (await cancelada.Content.ReadFromJsonAsync<OrdenRespuesta>())!.Estado);

        Assert.Equal(HttpStatusCode.Conflict, (await AccionAsync(orden.Id, "recibir")).StatusCode);
        Assert.Empty(await fabrica.MovimientosAsync());
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "/enviar")]
    [InlineData("POST", "/recibir")]
    [InlineData("POST", "/cancelar")]
    public async Task Una_orden_que_no_existe_da_404(string metodo, string accion)
    {
        var respuesta = await cliente.SendAsync(new HttpRequestMessage(new HttpMethod(metodo), $"/api/ordenes/999{accion}"));

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Equal("Orden no encontrada", (await ProblemaAsync(respuesta)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Lista_las_ordenes_mas_nuevas_primero_y_filtra_por_estado_y_proveedor()
    {
        var andinos = await ProveedorAsync();
        var medellin = await ProveedorAsync("Calzado Medellín", "890903938-8");
        var primera = await CrearAsync(andinos, Gorras());
        var segunda = await CrearAsync(medellin, Camisetas());
        await AccionAsync(segunda.Id, "enviar");

        var todas = (await cliente.GetFromJsonAsync<List<OrdenRespuesta>>("/api/ordenes"))!;
        Assert.Equal([segunda.Id, primera.Id], todas.Select(o => o.Id));
        Assert.Equal(segunda.Id, Assert.Single((await cliente.GetFromJsonAsync<List<OrdenRespuesta>>("/api/ordenes?estado=enviada"))!).Id);
        Assert.Equal(primera.Id, Assert.Single((await cliente.GetFromJsonAsync<List<OrdenRespuesta>>($"/api/ordenes?proveedorId={andinos}"))!).Id);
    }

    [Fact]
    public async Task Un_estado_que_no_existe_en_el_filtro_responde_en_espanol()
    {
        var respuesta = await cliente.GetAsync("/api/ordenes?estado=perdida");

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Equal("El valor 'perdida' no es válido.", (await ProblemaAsync(respuesta)).GetProperty("errors").GetProperty("estado")[0].GetString());
    }

    [Fact]
    public async Task Desactivar_un_proveedor_conserva_sus_ordenes()
    {
        var orden = await EnviadaAsync(Gorras());

        await cliente.DeleteAsync($"/api/proveedores/{orden.ProveedorId}");

        Assert.Equal(HttpStatusCode.OK, (await AccionAsync(orden.Id, "recibir")).StatusCode);
        Assert.Single((await cliente.GetFromJsonAsync<List<OrdenRespuesta>>($"/api/ordenes?proveedorId={orden.ProveedorId}"))!);
    }

    [Fact]
    public async Task El_historial_conserva_el_nombre_aunque_el_producto_cambie_en_visagshop()
    {
        var orden = await CrearAsync(await ProveedorAsync(), Gorras());

        await fabrica.EjecutarAsync("UPDATE public.products SET name = 'Gorra renombrada' WHERE id = 'p001'");

        var guardada = (await cliente.GetFromJsonAsync<OrdenRespuesta>($"/api/ordenes/{orden.Id}"))!;
        Assert.Equal("Gorra curva · Negra 01", Assert.Single(guardada.Lineas).ProductoNombre);
    }

    [Fact]
    public async Task La_documentacion_muestra_las_rutas_en_el_orden_en_que_se_usan()
    {
        var documento = await cliente.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");

        Assert.Equal(
            ["/api/estado", "/api/sesion", "/api/sesion/renovar", "/api/sesion/cerrar", "/api/sesion/yo", "/api/sesion/clave", "/api/proveedores", "/api/proveedores/{id}", "/api/proveedores/{id}/reactivar",
             "/api/ordenes", "/api/ordenes/{id}", "/api/ordenes/{id}/enviar", "/api/ordenes/{id}/recibir", "/api/ordenes/{id}/cancelar",
             "/api/reportes/costos", "/api/usuarios", "/api/usuarios/{id}", "/api/usuarios/{id}/reactivar"],
            documento.GetProperty("paths").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task La_documentacion_trae_un_ejemplo_de_orden_que_si_se_puede_enviar()
    {
        await ProveedorAsync();
        var documento = await cliente.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var esquemas = documento.GetProperty("components").GetProperty("schemas");
        var linea = esquemas.GetProperty("LineaEntrada").GetProperty("properties");
        Assert.Equal(1, linea.GetProperty("cantidad").GetProperty("minimum").GetInt32());
        Assert.Equal(10000, linea.GetProperty("cantidad").GetProperty("maximum").GetInt32());

        var ejemplo = esquemas.GetProperty("OrdenEntrada").GetProperty("example");
        var respuesta = await cliente.PostAsync("/api/ordenes", new StringContent(ejemplo.GetRawText(), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
    }

    [Fact]
    public async Task Recibir_una_parte_deja_la_orden_parcial_y_suma_solo_lo_que_llego()
    {
        await fabrica.EjecutarAsync("""
            INSERT INTO inventario.existencias (producto_id, talla_id, cantidad, minimo) VALUES ('p010', 2, 3, 2);
            """);
        var orden = await EnviadaAsync(Camisetas(10), Medias(24));

        var respuesta = await RecibirAsync(orden.Id, (LineaDe(orden, "p010"), 6));

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var parcial = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal(EstadoOrden.Parcial, parcial.Estado);
        Assert.Null(parcial.RecibidaEn);
        Assert.Equal(6, parcial.UnidadesRecibidas);
        Assert.Equal([(6, 4), (0, 24)], parcial.Lineas.Select(l => (l.Recibidas, l.Pendientes)));
        var entrega = Assert.Single(parcial.Recepciones);
        Assert.Equal((1, FabricaApi.Admin.Correo, 6), (entrega.Numero, entrega.RecibidaPor, entrega.Unidades));
        Assert.Equal(new StockPrueba(9, 1), await fabrica.StockAsync("p010", 2));
        Assert.Equal(
            [new MovimientoPrueba("p010", 2, "ingreso", 6, 9, "OC-0001 · entrega 1 · Textiles Andinos", FabricaApi.Admin.Correo)],
            await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Una_segunda_entrega_sin_cuerpo_recibe_lo_que_faltaba_y_completa_la_orden()
    {
        var orden = await EnviadaAsync(Camisetas(10), Medias(24));
        await RecibirAsync(orden.Id, (LineaDe(orden, "p010"), 6));

        var respuesta = await AccionAsync(orden.Id, "recibir");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var recibida = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal(EstadoOrden.Recibida, recibida.Estado);
        Assert.NotNull(recibida.RecibidaEn);
        Assert.Equal(34, recibida.UnidadesRecibidas);
        Assert.All(recibida.Lineas, l => Assert.Equal(0, l.Pendientes));
        Assert.Equal([6, 28], recibida.Recepciones.Select(r => r.Unidades));
        Assert.Equal([("p010", 4), ("p050", 24)], recibida.Recepciones[1].Lineas.Select(l => (l.ProductoId, l.Cantidad)));
        Assert.Equal(new StockPrueba(10, 2), await fabrica.StockAsync("p010", 2));
        Assert.Equal(new StockPrueba(24, 1), await fabrica.StockAsync("p050", null));
    }

    [Fact]
    public async Task No_se_puede_recibir_mas_de_lo_que_falta_y_no_cambia_nada()
    {
        var orden = await EnviadaAsync(Camisetas(10), Medias(24));
        await RecibirAsync(orden.Id, (LineaDe(orden, "p010"), 6));

        var respuesta = await RecibirAsync(orden.Id, (LineaDe(orden, "p050"), 24), (LineaDe(orden, "p010"), 5));

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal(
            "De Camiseta oversize · Blanca talla M faltan 4 unidades; no se pueden recibir 5.",
            (await ProblemaAsync(respuesta)).GetProperty("detail").GetString());
        var sinCambios = await OrdenAsync(orden.Id);
        Assert.Equal((EstadoOrden.Parcial, 6), (sinCambios.Estado, sinCambios.UnidadesRecibidas));
        Assert.Single(sinCambios.Recepciones);
        Assert.Single(await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Una_linea_de_otra_orden_o_repetida_da_409()
    {
        var orden = await EnviadaAsync(Camisetas(10));
        var otra = await CrearAsync(orden.ProveedorId, Gorras(12));
        await AccionAsync(otra.Id, "enviar");
        var linea = LineaDe(orden, "p010");

        var ajena = await RecibirAsync(orden.Id, (LineaDe(otra, "p001"), 1));
        var repetida = await RecibirAsync(orden.Id, (linea, 2), (linea, 3));

        Assert.Equal(HttpStatusCode.Conflict, ajena.StatusCode);
        Assert.Equal($"La línea {LineaDe(otra, "p001")} no pertenece a la orden OC-0001.", (await ProblemaAsync(ajena)).GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);
        Assert.Equal($"La línea {linea} aparece más de una vez en la entrega.", (await ProblemaAsync(repetida)).GetProperty("detail").GetString());
        Assert.Empty(await fabrica.MovimientosAsync());
    }

    [Fact]
    public async Task Una_entrega_vacia_o_con_cantidad_cero_da_400()
    {
        var orden = await EnviadaAsync(Camisetas(10));

        var vacia = await cliente.PostAsJsonAsync($"/api/ordenes/{orden.Id}/recibir", new RecepcionEntrada([]));
        var cero = await RecibirAsync(orden.Id, (LineaDe(orden, "p010"), 0));

        Assert.Equal(HttpStatusCode.BadRequest, vacia.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, cero.StatusCode);
        Assert.Equal(EstadoOrden.Enviada, (await OrdenAsync(orden.Id)).Estado);
    }

    [Fact]
    public async Task Cancelar_una_orden_parcial_conserva_lo_que_ya_llego()
    {
        var orden = await EnviadaAsync(Camisetas(10));
        await RecibirAsync(orden.Id, (LineaDe(orden, "p010"), 6));

        var cancelada = await AccionAsync(orden.Id, "cancelar");
        var otraEntrega = await AccionAsync(orden.Id, "recibir");

        Assert.Equal(HttpStatusCode.OK, cancelada.StatusCode);
        var final = (await cancelada.Content.ReadFromJsonAsync<OrdenRespuesta>())!;
        Assert.Equal((EstadoOrden.Cancelada, 6), (final.Estado, final.UnidadesRecibidas));
        Assert.Equal(HttpStatusCode.Conflict, otraEntrega.StatusCode);
        Assert.Equal(new StockPrueba(6, 1), await fabrica.StockAsync("p010", 2));
    }

    [Fact]
    public async Task Se_pueden_listar_las_ordenes_parciales()
    {
        var parcial = await EnviadaAsync(Camisetas(10));
        await RecibirAsync(parcial.Id, (LineaDe(parcial, "p010"), 1));
        var enviada = await CrearAsync(parcial.ProveedorId, Gorras(12));
        await AccionAsync(enviada.Id, "enviar");

        var ordenes = (await cliente.GetFromJsonAsync<List<OrdenRespuesta>>("/api/ordenes?estado=parcial"))!;

        Assert.Equal([parcial.Id], ordenes.Select(o => o.Id));
    }
}
