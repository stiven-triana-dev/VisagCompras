using VisagCompras.Api.Ordenes;

namespace VisagCompras.Pruebas;

public class OrdenPruebas
{
    private static readonly DateTime Lunes = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    private static LineaOrden Camiseta(int cantidad = 10, long costo = 25000) =>
        new("p010", "Camiseta oversize · Blanca", 2, "M", cantidad, costo);

    private static Orden Borrador(params LineaOrden[] lineas) => Orden.Nueva(1, null, lineas, Lunes);

    [Fact]
    public void Una_orden_nueva_empieza_en_borrador_y_suma_sus_lineas()
    {
        var orden = Borrador(Camiseta(10, 25000), new LineaOrden("p001", "Gorra curva · Negra 01", null, "Única", 5, 20000));

        Assert.Equal(EstadoOrden.Borrador, orden.Estado);
        Assert.Equal(15, orden.Unidades);
        Assert.Equal(350000, orden.Total);
        Assert.Equal(Lunes, orden.CreadaEn);
    }

    [Fact]
    public void No_se_puede_enviar_una_orden_sin_productos()
    {
        var error = Assert.Throws<ReglaDeNegocioException>(() => Borrador().Enviar(Lunes));
        Assert.Equal("No se puede enviar una orden sin productos.", error.Message);
    }

    [Fact]
    public void Enviar_guarda_la_fecha_y_ya_no_deja_editar()
    {
        var orden = Borrador(Camiseta());
        orden.Enviar(Lunes.AddHours(1));

        Assert.Equal(EstadoOrden.Enviada, orden.Estado);
        Assert.Equal(Lunes.AddHours(1), orden.EnviadaEn);
        var error = Assert.Throws<ReglaDeNegocioException>(() => orden.Editar(null, [Camiseta(3)], Lunes));
        Assert.Equal("Solo se puede editar una orden en borrador.", error.Message);
    }

    [Fact]
    public void Solo_se_recibe_una_orden_enviada()
    {
        var orden = Borrador(Camiseta());
        Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir(Lunes));

        orden.Enviar(Lunes);
        orden.Recibir(Lunes.AddDays(3));

        Assert.Equal(EstadoOrden.Recibida, orden.Estado);
        Assert.Equal(Lunes.AddDays(3), orden.RecibidaEn);
        Assert.Throws<ReglaDeNegocioException>(() => orden.Recibir(Lunes.AddDays(4)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Se_puede_cancelar_un_borrador_o_una_orden_enviada(bool enviarAntes)
    {
        var orden = Borrador(Camiseta());
        if (enviarAntes) orden.Enviar(Lunes);

        orden.Cancelar(Lunes.AddDays(1));

        Assert.Equal(EstadoOrden.Cancelada, orden.Estado);
        Assert.Equal(Lunes.AddDays(1), orden.CanceladaEn);
    }

    [Fact]
    public void Una_orden_recibida_no_se_puede_cancelar()
    {
        var orden = Borrador(Camiseta());
        orden.Enviar(Lunes);
        orden.Recibir(Lunes);

        var error = Assert.Throws<ReglaDeNegocioException>(() => orden.Cancelar(Lunes));
        Assert.Equal("Una orden recibida ya sumó al inventario y no se puede cancelar.", error.Message);
    }

    [Fact]
    public void Una_orden_cancelada_no_se_envia_ni_se_cancela_otra_vez()
    {
        var orden = Borrador(Camiseta());
        orden.Cancelar(Lunes);

        Assert.Throws<ReglaDeNegocioException>(() => orden.Enviar(Lunes));
        Assert.Equal("La orden ya está cancelada.", Assert.Throws<ReglaDeNegocioException>(() => orden.Cancelar(Lunes)).Message);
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
}
