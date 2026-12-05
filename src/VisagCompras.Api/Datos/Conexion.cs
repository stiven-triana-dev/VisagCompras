using Npgsql;

namespace VisagCompras.Api.Datos;

public static class Conexion
{
    public static string Resolver(IConfiguration configuracion)
    {
        var url = configuracion["DATABASE_URL"];
        if (!string.IsNullOrWhiteSpace(url)) return DesdeUrl(url);
        return configuracion.GetConnectionString("Compras")
            ?? throw new InvalidOperationException("Falta DATABASE_URL o ConnectionStrings:Compras.");
    }

    public static string DesdeUrl(string url)
    {
        var uri = new Uri(url);
        if (uri.Scheme is not ("postgres" or "postgresql"))
            throw new ArgumentException("La URL debe empezar por postgres:// o postgresql://.", nameof(url));
        var usuario = uri.UserInfo.Split(':', 2);
        var constructor = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port < 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(usuario[0]),
            Password = usuario.Length > 1 ? Uri.UnescapeDataString(usuario[1]) : null,
            GssEncryptionMode = GssEncryptionMode.Disable,
        };
        var parametros = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (parametros["sslmode"] is { } ssl && Enum.TryParse<SslMode>(ssl, true, out var modo))
            constructor.SslMode = modo;
        return constructor.ConnectionString;
    }
}
