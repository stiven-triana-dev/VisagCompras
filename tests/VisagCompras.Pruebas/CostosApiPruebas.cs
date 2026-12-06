using System.Net.Http.Json;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Proveedores;
using VisagCompras.Api.Reportes;

namespace VisagCompras.Pruebas;

[Collection("api")]
public class CostosApiPruebas(FabricaApi fabrica) : IAsyncLifetime
{
    private readonly HttpClient cliente = fabrica.ClienteAdmin();

    public Task InitializeAsync() => fabrica.VaciarAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<int> ProveedorAsync()
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/proveedores", new ProveedorEntrada("Textiles Andinos", "800197268-4", null, null));
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorRespuesta>())!.Id;
    }

    private async Task<int> OrdenAsync(int proveedor, string hasta, params LineaEntrada[] lineas)
    {
        var respuesta = await cliente.PostAsJsonAsync("/api/ordenes", new OrdenEntrada(proveedor, null, [.. lineas]));
        var id = (await respuesta.Content.ReadFromJsonAsync<OrdenRespuesta>())!.Id;
        foreach (var accion in hasta.Split(',', StringSplitOptions.RemoveEmptyEntries))
            await cliente.PostAsync($"/api/ordenes/{id}/{accion}", null);
        return id;
    }

    [Fact]
    public async Task Calcula_ultimo_costo_costo_promedio_y_margen_con_el_precio_de_visagshop()
    {
        var proveedor = await ProveedorAsync();
        await OrdenAsync(proveedor, "enviar,recibir", new LineaEntrada("p010", 1, 10, 24000), new LineaEntrada("p010", 2, 10, 24000));
        await OrdenAsync(proveedor, "enviar,recibir", new LineaEntrada("p010", 2, 20, 30000));

        var costos = (await cliente.GetFromJsonAsync<List<CostoProducto>>("/api/reportes/costos"))!;

        var camiseta = Assert.Single(costos);
        Assert.Equal("p010", camiseta.ProductoId);
        Assert.Equal("Camiseta oversize · Blanca", camiseta.Nombre);
        Assert.Equal(40, camiseta.UnidadesRecibidas);
        Assert.Equal(30000, camiseta.UltimoCosto);
        Assert.Equal(27000, camiseta.CostoPromedio);
        Assert.Equal(60000, camiseta.PrecioVenta);
        Assert.Equal(33000, camiseta.Margen);
        Assert.Equal(55.0m, camiseta.MargenPorcentaje);
    }

    [Fact]
    public async Task Solo_cuenta_lo_recibido_y_no_inventa_margen_sin_precio()
    {
        var proveedor = await ProveedorAsync();
        await OrdenAsync(proveedor, "enviar,recibir", new LineaEntrada("p030", 4, 6, 90000));
        await OrdenAsync(proveedor, "enviar", new LineaEntrada("p001", 14, 12, 20000));
        await OrdenAsync(proveedor, "enviar,cancelar", new LineaEntrada("p001", 14, 12, 20000));

        var costos = (await cliente.GetFromJsonAsync<List<CostoProducto>>("/api/reportes/costos"))!;

        var tenis = Assert.Single(costos);
        Assert.Equal(("p030", 90000L), (tenis.ProductoId, tenis.CostoPromedio));
        Assert.Null(tenis.PrecioVenta);
        Assert.Null(tenis.Margen);
        Assert.Null(tenis.MargenPorcentaje);
    }

    [Fact]
    public async Task Filtra_por_producto()
    {
        var proveedor = await ProveedorAsync();
        await OrdenAsync(proveedor, "enviar,recibir", new LineaEntrada("p010", 2, 5, 25000), new LineaEntrada("p001", 14, 12, 20000));

        var gorras = (await cliente.GetFromJsonAsync<List<CostoProducto>>("/api/reportes/costos?productoId=p001"))!;

        Assert.Equal("p001", Assert.Single(gorras).ProductoId);
        Assert.Equal(55.6m, gorras[0].MargenPorcentaje);
    }

    [Fact]
    public async Task Cuenta_solo_las_unidades_que_llegaron_aunque_la_orden_quede_parcial_o_cancelada()
    {
        var proveedor = await ProveedorAsync();
        var id = await OrdenAsync(proveedor, "enviar", new LineaEntrada("p010", 2, 10, 24000));
        var orden = (await cliente.GetFromJsonAsync<OrdenRespuesta>($"/api/ordenes/{id}"))!;
        await cliente.PostAsJsonAsync($"/api/ordenes/{id}/recibir", new RecepcionEntrada([new LineaRecibida(orden.Lineas[0].Id, 6)]));

        var parcial = Assert.Single((await cliente.GetFromJsonAsync<List<CostoProducto>>("/api/reportes/costos"))!);
        await cliente.PostAsync($"/api/ordenes/{id}/cancelar", null);
        var cancelada = Assert.Single((await cliente.GetFromJsonAsync<List<CostoProducto>>("/api/reportes/costos"))!);

        Assert.Equal((6, 24000L), (parcial.UnidadesRecibidas, parcial.CostoPromedio));
        Assert.Equal(6, cancelada.UnidadesRecibidas);
    }
}
