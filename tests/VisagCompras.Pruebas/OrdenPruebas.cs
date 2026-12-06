using VisagCompras.Api.Ordenes;

namespace VisagCompras.Pruebas;

public class OrdenPruebas
{
    private const string Quien = "compras@visag.test";
    private static readonly DateTime Lunes = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private static LineaOrden Camiseta(int cantidad = 10, long costo = 25000) =>
        new("p010", "Camiseta oversize · Blanca", 2, "M", cantidad, costo);

    private static Orden Borrador(params LineaOrden[] lineas) => Orden.Nueva(1, null, lineas, Quien, Lunes);

    [Fact]
    public void Una_orden_nueva_empieza_en_borrador_y_suma_sus_lineas()
    {
        var orden = Borrador(Camiseta(10, 25000), new LineaOrden("p001", "Gorra curva · Negra 01", null, "Única", 5, 20000));

        Assert.Equal(EstadoOrden.Borrador, orden.Estado);
        Assert.Equal(15, orden.Unidades);
        Assert.Equal(350000, orden.Total);
        Assert.Equal(Lunes, orden.CreadaEn);
        Assert.Equal(Quien, orden.CreadaPor);
    }

    [Fact]
    public void No_se_puede_enviar_una_orden_sin_productos()
    {
        var error = Assert.Throws<ReglaDeNegocioException>(() => Borrador().Enviar(Quien, Lunes));
        Assert.Equal("No se puede enviar una orden sin productos.", error.Message);
    }

    [Fact]
    public void Enviar_guarda_la_fecha_y_ya_no_deja_editar()
    {
        var orden = Borrador(Camiseta());
        orden.Enviar(Quien, Lunes.AddHours(1));

        Assert.Equal(EstadoOrden.Enviada, orden.Estado);
        Assert.Equal(Lunes.AddHours(1), orden.EnviadaEn);
        Assert.Equal(Quien, orden.EnviadaPor);
        var error = Assert.Throws<ReglaDeNegocioException>(() => orden.Editar(null, [Camiseta(3)], Lunes));
        Assert.Equal("Solo se puede editar una orden en borrador.", error.Message);
    }

    [Fact]
    public void Solo_se_recibe_una_orden_enviada()
    {
        var orden = Borrador(Camiseta());
        Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir(null, Quien, Lunes));

        orden.Enviar(Quien, Lunes);
        orden.Recibir(null, Quien, Lunes.AddDays(3));

        Assert.Equal(EstadoOrden.Recibida, orden.Estado);
        Assert.Equal(Lunes.AddDays(3), orden.RecibidaEn);
        Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir(null, Quien, Lunes.AddDays(4)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Se_puede_cancelar_un_borrador_o_una_orden_enviada(bool enviarAntes)
    {
        var orden = Borrador(Camiseta());
        if (enviarAntes) orden.Enviar(Quien, Lunes);

        orden.Cancelar(Quien, Lunes.AddDays(1));

        Assert.Equal(EstadoOrden.Cancelada, orden.Estado);
        Assert.Equal(Lunes.AddDays(1), orden.CanceladaEn);
    }

    [Fact]
    public void Una_orden_recibida_no_se_puede_cancelar()
    {
        var orden = Borrador(Camiseta());
        orden.Enviar(Quien, Lunes);
        orden.Recibir(null, Quien, Lunes);

        var error = Assert.Throws<ReglaDeNegocioException>(() => orden.Cancelar(Quien, Lunes));
        Assert.Equal("Una orden recibida ya sumó al inventario y no se puede cancelar.", error.Message);
    }

    [Fact]
    public void Una_orden_cancelada_no_se_envia_ni_se_cancela_otra_vez()
    {
        var orden = Borrador(Camiseta());
        orden.Cancelar(Quien, Lunes);

        Assert.Throws<ReglaDeNegocioException>(() => orden.Enviar(Quien, Lunes));
        Assert.Equal("La orden ya está cancelada.", Assert.Throws<ReglaDeNegocioException>(() => orden.Cancelar(Quien, Lunes)).Message);
    }

    [Fact]
    public void Editar_un_borrador_reemplaza_sus_lineas()
    {
        var orden = Borrador(Camiseta(10));

        orden.Editar("Llega el viernes", [Camiseta(4, 26000)], Lunes.AddHours(2));

        var linea = Assert.Single(orden.Lineas);
        Assert.Equal(4, linea.Cantidad);
        Assert.Equal(104000, orden.Total);
        Assert.Equal("Llega el viernes", orden.Notas);
        Assert.Equal(Lunes.AddHours(2), orden.ActualizadaEn);
    }

    private static LineaOrden ConId(LineaOrden linea, int id)
    {
        typeof(LineaOrden).GetProperty(nameof(LineaOrden.Id))!.SetValue(linea, id);
        return linea;
    }

    private static Orden EnviadaConDosLineas()
    {
        var orden = Borrador(ConId(Camiseta(10), 1), ConId(new LineaOrden("p050", "Medias tobilleras · Pack x3", null, "Única", 24, 6000), 2));
        orden.Enviar(Quien, Lunes);
        return orden;
    }

    [Fact]
    public void Recibir_una_parte_deja_la_orden_parcial_y_la_siguiente_entrega_la_completa()
    {
        var orden = EnviadaConDosLineas();

        var primera = orden.Recibir([(1, 6)], Quien, Lunes.AddDays(1));

        Assert.Equal(EstadoOrden.Parcial, orden.Estado);
        Assert.Null(orden.RecibidaEn);
        Assert.Equal((1, 6), (primera.Numero, primera.Unidades));
        Assert.Equal([4, 24], orden.Lineas.Select(l => l.Pendiente));

        var segunda = orden.Recibir(null, Quien, Lunes.AddDays(2));

        Assert.Equal(EstadoOrden.Recibida, orden.Estado);
        Assert.Equal(Lunes.AddDays(2), orden.RecibidaEn);
        Assert.Equal((2, 28), (segunda.Numero, segunda.Unidades));
        Assert.Equal(34, orden.UnidadesRecibidas);
    }

    [Fact]
    public void No_se_recibe_mas_de_lo_que_falta_ni_una_linea_ajena()
    {
        var orden = EnviadaConDosLineas();
        orden.Recibir([(1, 10)], Quien, Lunes);

        Assert.Equal("Camiseta oversize · Blanca talla M ya llegó completo.",
            Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir([(1, 1)], Quien, Lunes)).Message);
        Assert.Equal("De Medias tobilleras · Pack x3 faltan 24 unidades; no se pueden recibir 25.",
            Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir([(2, 25)], Quien, Lunes)).Message);
        Assert.Equal("La línea 9 no pertenece a la orden OC-0000.",
            Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir([(9, 1)], Quien, Lunes)).Message);
        Assert.Single(orden.Recepciones);
    }

    [Fact]
    public void Una_orden_parcial_se_puede_cancelar_y_conserva_lo_recibido()
    {
        var orden = EnviadaConDosLineas();
        orden.Recibir([(2, 24)], Quien, Lunes);

        orden.Cancelar(Quien, Lunes.AddDays(1));

        Assert.Equal((EstadoOrden.Cancelada, 24), (orden.Estado, orden.UnidadesRecibidas));
        Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir(null, Quien, Lunes.AddDays(2)));
    }
}
