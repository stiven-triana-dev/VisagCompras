using VisagCompras.Api.Proveedores;

namespace VisagCompras.Pruebas;

public class NitPruebas
{
    [Theory]
    [InlineData("800197268", 4)]
    [InlineData("890903938", 8)]
    [InlineData("860002964", 4)]
    [InlineData("900123456", 8)]
    public void Calcula_el_digito_de_verificacion_de_la_DIAN(string numero, int esperado)
    {
        Assert.Equal(esperado, Nit.DigitoDeVerificacion(numero));
    }

    [Theory]
    [InlineData("800197268-4", "800197268-4")]
    [InlineData("800.197.268-4", "800197268-4")]
    [InlineData(" 890903938 - 8 ", "890903938-8")]
    public void Normaliza_puntos_y_espacios(string texto, string esperado)
    {
        Assert.True(Nit.TryNormalizar(texto, out var nit));
        Assert.Equal(esperado, nit);
    }

    [Theory]
    [InlineData("800197268-5")]
    [InlineData("8001972684")]
    [InlineData("800197268")]
    [InlineData("80019-6")]
    [InlineData("ABC123456-1")]
    [InlineData("800.19.268-4")]
    [InlineData("")]
    [InlineData(null)]
    public void Rechaza_nits_mal_escritos_o_con_digito_equivocado(string? texto)
    {
        Assert.False(Nit.TryNormalizar(texto, out _));
    }
}
