using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using VisagCompras.Api.Datos;

namespace VisagCompras.Api.Usuarios;

public class OpcionesJwt
{
    public const string Emisor = "visagcompras";
    public const string Audiencia = "visagcompras";
    public const int LargoMinimo = 32;
    public static readonly TimeSpan Duracion = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DuracionRenovacion = TimeSpan.FromDays(7);

    public required SymmetricSecurityKey Llave { get; init; }

    public static OpcionesJwt Desde(IConfiguration configuracion, IHostEnvironment entorno)
    {
        var clave = configuracion["JWT_CLAVE"];
        if (string.IsNullOrWhiteSpace(clave))
        {
            if (entorno.IsProduction())
                throw new InvalidOperationException("Falta la variable JWT_CLAVE. Sin ella la API no puede firmar las sesiones.");
            return new() { Llave = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64)) };
        }
        var bytes = Encoding.UTF8.GetBytes(clave);
        if (bytes.Length < LargoMinimo)
            throw new InvalidOperationException($"JWT_CLAVE debe tener al menos {LargoMinimo} caracteres.");
        return new() { Llave = new SymmetricSecurityKey(bytes) };
    }

    public TokenValidationParameters Validacion() => new()
    {
        ValidIssuer = Emisor,
        ValidAudience = Audiencia,
        IssuerSigningKey = Llave,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        NameClaimType = UsuarioActual.CorreoClaim,
        RoleClaimType = UsuarioActual.RolClaim,
        ClockSkew = TimeSpan.FromSeconds(30),
    };
}

public class EmisorDeTokens(OpcionesJwt opciones, TimeProvider reloj)
{
    public (string Token, DateTime VenceEn) Emitir(Usuario usuario)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var vence = ahora + OpcionesJwt.Duracion;
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = OpcionesJwt.Emisor,
            Audience = OpcionesJwt.Audiencia,
            IssuedAt = ahora,
            NotBefore = ahora,
            Expires = vence,
            Claims = new Dictionary<string, object>
            {
                [UsuarioActual.IdClaim] = usuario.Id.ToString(),
                [UsuarioActual.CorreoClaim] = usuario.Correo,
                [UsuarioActual.NombreClaim] = usuario.Nombre,
                [UsuarioActual.RolClaim] = usuario.Rol,
                [UsuarioActual.SelloClaim] = usuario.Sello.ToString(),
            },
            SigningCredentials = new SigningCredentials(opciones.Llave, SecurityAlgorithms.HmacSha256),
        });
        return (token, vence);
    }
}

public static class UsuarioActual
{
    public const string IdClaim = "sub";
    public const string CorreoClaim = "correo";
    public const string NombreClaim = "nombre";
    public const string RolClaim = "rol";
    public const string SelloClaim = "sello";
    public const string SesionVencida = "sesion-vencida";

    public static int IdUsuario(this ClaimsPrincipal usuario) =>
        int.TryParse(usuario.FindFirstValue(IdClaim), out var id) ? id : 0;

    public static string CorreoUsuario(this ClaimsPrincipal usuario) => usuario.FindFirstValue(CorreoClaim) ?? "";

    public static JwtBearerEvents Eventos() => new()
    {
        OnTokenValidated = async contexto =>
        {
            var db = contexto.HttpContext.RequestServices.GetRequiredService<ComprasContexto>();
            var id = contexto.Principal?.IdUsuario() ?? 0;
            if (!Guid.TryParse(contexto.Principal?.FindFirstValue(SelloClaim), out var sello)
                || !await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == id && u.Activo && u.Sello == sello))
                contexto.Fail("La sesión ya no es válida.");
        },
        OnChallenge = contexto =>
        {
            if (contexto.AuthenticateFailure is SecurityTokenExpiredException)
                contexto.HttpContext.Items[SesionVencida] = true;
            return Task.CompletedTask;
        },
    };
}

public static class TokenDeRenovacion
{
    public static string Nuevo() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
