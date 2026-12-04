using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Datos;

namespace VisagCompras.Api.Usuarios;

[ApiController]
[Route("api/sesion")]
[Produces("application/json")]
[Tags("Sesión")]
public class SesionController(ComprasContexto db, EmisorDeTokens emisor, IPasswordHasher<Usuario> claves) : ControllerBase
{
    public const string LimiteDeIntentos = "inicio-sesion";
    public const int IntentosPorMinuto = 5;

    private static readonly string HashDeRelleno = new PasswordHasher<Usuario>().HashPassword(null!, Guid.NewGuid().ToString());

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(LimiteDeIntentos)]
    [EndpointSummary("Iniciar sesión")]
    [EndpointDescription("Devuelve un token que dura 8 horas. Envíalo en cada petición con el encabezado `Authorization: Bearer <token>`. Se permiten 5 intentos por minuto desde la misma conexión.")]
    [ProducesResponseType<SesionRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<SesionRespuesta>> Iniciar(InicioSesion entrada)
    {
        var correo = Usuario.NormalizarCorreo(entrada.Correo);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Correo == correo);
        var resultado = claves.VerifyHashedPassword(usuario!, usuario?.ClaveHash ?? HashDeRelleno, entrada.Clave);
        if (usuario is null || !usuario.Activo || resultado == PasswordVerificationResult.Failed)
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Correo o clave incorrectos.", detail: "Revisa los datos e intenta de nuevo.");

        if (resultado == PasswordVerificationResult.SuccessRehashNeeded)
        {
            usuario.ClaveHash = claves.HashPassword(usuario, entrada.Clave);
            await db.SaveChangesAsync();
        }
        var (token, venceEn) = emisor.Emitir(usuario);
        return new SesionRespuesta(token, venceEn, UsuarioRespuesta.Desde(usuario));
    }

    [HttpGet("yo")]
    [EndpointSummary("Ver quién inició sesión")]
    [ProducesResponseType<UsuarioRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UsuarioRespuesta>> Yo()
    {
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == User.IdUsuario());
        return UsuarioRespuesta.Desde(usuario);
    }
}
