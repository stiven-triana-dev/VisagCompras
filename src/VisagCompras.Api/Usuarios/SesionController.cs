using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Demostracion;

namespace VisagCompras.Api.Usuarios;

[ApiController]
[Route("api/sesion")]
[Produces("application/json")]
[Tags("Sesión")]
public class SesionController(ComprasContexto db, EmisorDeTokens emisor, IPasswordHasher<Usuario> claves, ModoDemo demo, TimeProvider reloj) : ControllerBase
{
    public const string LimiteDeIntentos = "inicio-sesion";
    public const string LimiteDeCambioDeClave = "cambio-clave";
    public const int IntentosPorMinuto = 5;

    private static readonly string HashDeRelleno = new PasswordHasher<Usuario>().HashPassword(null!, Guid.NewGuid().ToString());

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting(LimiteDeIntentos)]
    [EndpointSummary("Iniciar sesión")]
    [EndpointDescription("Devuelve un **token de acceso** que dura 15 minutos y un **token de renovación** que dura 7 días. Envía el de acceso en cada petición con el encabezado `Authorization: Bearer <token>`; cuando venza, pide otro en `POST /api/sesion/renovar` sin volver a escribir la clave. Se permiten 5 intentos por minuto desde la misma conexión.")]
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
            usuario.ClaveHash = claves.HashPassword(usuario, entrada.Clave);
        var ahora = reloj.GetUtcNow().UtcDateTime;
        await db.Sesiones.Where(s => s.UsuarioId == usuario.Id && s.VenceEn < ahora).ExecuteDeleteAsync();
        var sesion = Abrir(usuario, Guid.NewGuid(), ahora);
        await db.SaveChangesAsync();
        return sesion;
    }

    [HttpPost("renovar")]
    [AllowAnonymous]
    [EndpointSummary("Renovar la sesión")]
    [EndpointDescription("Cambia el token de renovación por un par nuevo: otro token de acceso de 15 minutos y otro de renovación de 7 días. Cada token de renovación sirve **una sola vez**. Si alguien usa uno que ya se usó, se cierra toda esa sesión, porque significa que el token se copió.")]
    [ProducesResponseType<SesionRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SesionRespuesta>> Renovar(RenovacionEntrada entrada)
    {
        var hash = TokenDeRenovacion.Hash(entrada.TokenRenovacion);
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var anterior = await db.Sesiones.AsNoTracking().FirstOrDefaultAsync(s => s.TokenHash == hash);
        if (anterior is null)
            return SesionInvalida("El token de renovación no existe.");
        if (anterior.UsadaEn is not null)
        {
            await CerrarFamiliaAsync(anterior.Familia, ahora);
            return SesionInvalida("Ese token de renovación ya se había usado. Por seguridad se cerró la sesión.");
        }
        if (anterior.CerradaEn is not null)
            return SesionInvalida("La sesión ya se cerró.");
        if (anterior.VenceEn <= ahora)
            return SesionInvalida("El token de renovación venció.");
        await using var transaccion = await db.Database.BeginTransactionAsync();
        await Usuario.BloquearAsync(db, anterior.UsuarioId);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == anterior.UsuarioId && u.Activo);
        if (usuario is null)
            return SesionInvalida("El usuario ya no está activo.");

        var marcadas = await db.Sesiones
            .Where(s => s.Id == anterior.Id && s.UsadaEn == null && s.CerradaEn == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UsadaEn, ahora));
        if (marcadas == 0)
            return SesionInvalida("Ese token de renovación ya se había usado.");
        var sesion = Abrir(usuario, anterior.Familia, ahora);
        await db.SaveChangesAsync();
        await transaccion.CommitAsync();
        return sesion;
    }

    [HttpPost("cerrar")]
    [AllowAnonymous]
    [EndpointSummary("Cerrar sesión")]
    [EndpointDescription("Cierra la sesión de ese token de renovación: ya no se puede renovar. El token de acceso que tengas sigue sirviendo hasta que venza, como máximo 15 minutos.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Cerrar(RenovacionEntrada entrada)
    {
        var hash = TokenDeRenovacion.Hash(entrada.TokenRenovacion);
        var familia = await db.Sesiones.Where(s => s.TokenHash == hash).Select(s => (Guid?)s.Familia).FirstOrDefaultAsync();
        if (familia is { } valor)
            await CerrarFamiliaAsync(valor, reloj.GetUtcNow().UtcDateTime);
        return NoContent();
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

    [HttpPut("clave")]
    [EnableRateLimiting(LimiteDeCambioDeClave)]
    [EndpointSummary("Cambiar mi clave")]
    [EndpointDescription("Pide la clave actual y la nueva (al menos 10 caracteres y distinta de la actual). Al cambiarla se cierran **todas** tus sesiones, también los tokens de acceso que ya habías recibido, y se devuelve una sesión nueva para seguir trabajando. Se permiten 5 intentos por minuto.")]
    [ProducesResponseType<SesionRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<SesionRespuesta>> CambiarClave(CambioDeClave entrada)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync();
        await Usuario.BloquearAsync(db, User.IdUsuario());
        var usuario = await db.Usuarios.FirstAsync(u => u.Id == User.IdUsuario());
        if (demo.Activo && demo.Protegidas.Contains(usuario.Correo))
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Cuenta protegida", detail: "En la demostración no se puede cambiar la clave de las cuentas de prueba ni la del dueño.");
        if (claves.VerifyHashedPassword(usuario, usuario.ClaveHash, entrada.ClaveActual) == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError(nameof(CambioDeClave.ClaveActual), "La clave actual no es correcta.");
            return ValidationProblem(ModelState);
        }

        var ahora = reloj.GetUtcNow().UtcDateTime;
        usuario.ClaveHash = claves.HashPassword(usuario, entrada.ClaveNueva);
        usuario.Sello = Guid.NewGuid();
        usuario.ActualizadoEn = ahora;
        await db.Sesiones
            .Where(s => s.UsuarioId == usuario.Id && s.CerradaEn == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CerradaEn, ahora));
        var sesion = Abrir(usuario, Guid.NewGuid(), ahora);
        await db.SaveChangesAsync();
        await transaccion.CommitAsync();
        return sesion;
    }

    private SesionRespuesta Abrir(Usuario usuario, Guid familia, DateTime ahora)
    {
        var renovacion = TokenDeRenovacion.Nuevo();
        var nueva = new Sesion
        {
            UsuarioId = usuario.Id,
            Familia = familia,
            TokenHash = TokenDeRenovacion.Hash(renovacion),
            CreadaEn = ahora,
            VenceEn = ahora + OpcionesJwt.DuracionRenovacion,
        };
        db.Sesiones.Add(nueva);
        var (token, venceEn) = emisor.Emitir(usuario);
        return new SesionRespuesta(token, venceEn, renovacion, nueva.VenceEn, UsuarioRespuesta.Desde(usuario));
    }

    private Task<int> CerrarFamiliaAsync(Guid familia, DateTime ahora) =>
        db.Sesiones
            .Where(s => s.Familia == familia && s.CerradaEn == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CerradaEn, ahora));

    private ActionResult SesionInvalida(string detalle) =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "La sesión ya no es válida.", detail: $"{detalle} Vuelve a iniciar sesión en POST /api/sesion.");
}
