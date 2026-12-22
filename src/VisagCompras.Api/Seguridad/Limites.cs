using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Api.Seguridad;

public static class Limites
{
    public const string PorHora = "INTENTOS_POR_HORA";
    public const string EscriturasPorMinuto = "ESCRITURAS_POR_MINUTO";

    public static void Configurar(RateLimiterOptions opciones)
    {
        opciones.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        opciones.AddPolicy(SesionController.LimiteDeIntentos, contexto => Ventana(Red(contexto), SesionController.IntentosPorMinuto, TimeSpan.FromMinutes(1)));
        opciones.AddPolicy(SesionController.LimiteDeCambioDeClave, contexto => Ventana(Cuenta(contexto), SesionController.IntentosPorMinuto, TimeSpan.FromMinutes(1)));
        opciones.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(IntentosDeClave),
            PartitionedRateLimiter.Create<HttpContext, string>(Escrituras));
        opciones.OnRejected = async (rechazo, _) => await ResponderAsync(rechazo);
    }

    public static string Red(IPAddress? ip)
    {
        if (ip is null) return "desconocida";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"{Convert.ToHexStringLower(ip.GetAddressBytes(), 0, 8)}::/64" : ip.ToString();
    }

    private static string Red(HttpContext contexto) => Red(contexto.Connection.RemoteIpAddress);

    private static string Cuenta(HttpContext contexto) =>
        $"{contexto.User.IdUsuario()}:{contexto.User.FindFirst(UsuarioActual.SelloClaim)?.Value}";

    private static RateLimitPartition<string> IntentosDeClave(HttpContext contexto)
    {
        var maximo = Ajuste(contexto, PorHora, 30);
        return contexto.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName switch
        {
            SesionController.LimiteDeIntentos => Ventana($"entrar:{Red(contexto)}", maximo, TimeSpan.FromHours(1)),
            SesionController.LimiteDeCambioDeClave => Ventana($"clave:{Cuenta(contexto)}", maximo, TimeSpan.FromHours(1)),
            _ => RateLimitPartition.GetNoLimiter("libre"),
        };
    }

    private static RateLimitPartition<string> Escrituras(HttpContext contexto) =>
        HttpMethods.IsGet(contexto.Request.Method) || HttpMethods.IsHead(contexto.Request.Method) || HttpMethods.IsOptions(contexto.Request.Method)
            ? RateLimitPartition.GetNoLimiter("lectura")
            : Ventana(Red(contexto), Ajuste(contexto, EscriturasPorMinuto, 60), TimeSpan.FromMinutes(1));

    private static int Ajuste(HttpContext contexto, string nombre, int porDefecto) =>
        contexto.RequestServices.GetRequiredService<IConfiguration>().GetValue(nombre, porDefecto);

    private static RateLimitPartition<string> Ventana(string clave, int maximo, TimeSpan duracion) =>
        RateLimitPartition.GetFixedWindowLimiter(clave, _ => new FixedWindowRateLimiterOptions { PermitLimit = maximo, Window = duracion, QueueLimit = 0 });

    private static async Task ResponderAsync(OnRejectedContext rechazo)
    {
        var espera = rechazo.Lease.TryGetMetadata(MetadataName.RetryAfter, out var tiempo) ? tiempo : TimeSpan.FromMinutes(1);
        var minutos = Math.Max(1, (int)Math.Ceiling(espera.TotalMinutes));
        rechazo.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        await rechazo.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new()
        {
            HttpContext = rechazo.HttpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Demasiados intentos.",
                Detail = minutos == 1 ? "Espera un minuto antes de volver a intentar." : $"Espera {minutos} minutos antes de volver a intentar.",
            },
        });
    }
}
