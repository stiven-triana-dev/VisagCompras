using Npgsql;
using VisagCompras.Api.Datos;

namespace VisagCompras.Pruebas;

public class ConexionPruebas
{
    [Fact]
    public void Convierte_la_url_de_neon_en_cadena_de_npgsql()
    {
        var cadena = Conexion.DesdeUrl("postgresql://usuario:cl%40ve@ep-algo.neon.tech/tienda?sslmode=require");
        var partes = new NpgsqlConnectionStringBuilder(cadena);

        Assert.Equal("ep-algo.neon.tech", partes.Host);
        Assert.Equal(5432, partes.Port);
        Assert.Equal("tienda", partes.Database);
        Assert.Equal("usuario", partes.Username);
        Assert.Equal("cl@ve", partes.Password);
        Assert.Equal(SslMode.Require, partes.SslMode);
        Assert.Equal(GssEncryptionMode.Disable, partes.GssEncryptionMode);
    }

    [Fact]
    public void Respeta_el_puerto_de_la_url()
    {
        var partes = new NpgsqlConnectionStringBuilder(Conexion.DesdeUrl("postgres://a:b@localhost:54330/base"));
        Assert.Equal(54330, partes.Port);
    }

    [Fact]
    public void Rechaza_urls_que_no_son_de_postgres()
    {
        Assert.Throws<ArgumentException>(() => Conexion.DesdeUrl("mysql://a:b@localhost/base"));
    }
}
