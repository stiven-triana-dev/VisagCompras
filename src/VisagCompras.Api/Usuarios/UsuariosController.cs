using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Demostracion;

namespace VisagCompras.Api.Usuarios;

[ApiController]
[Route("api/usuarios")]
[Produces("application/json")]
[Tags("Usuarios")]
[Authorize(Roles = Roles.Administrador)]
public class UsuariosController(ComprasContexto db, IPasswordHasher<Usuario> claves, ModoDemo demo, TimeProvider reloj) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Listar usuarios")]
    [EndpointDescription("Todos los usuarios, activos y desactivados, ordenados por nombre. La clave nunca se devuelve.")]
    public async Task<IEnumerable<UsuarioRespuesta>> Listar()
    {
        var usuarios = await db.Usuarios.AsNoTracking().OrderBy(u => u.Nombre).ToListAsync();
        return usuarios.Select(UsuarioRespuesta.Desde);
    }

    [HttpGet("{id:int}")]
    [EndpointSummary("Ver un usuario")]
    [ProducesResponseType<UsuarioRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UsuarioRespuesta>> Obtener(int id)
    {
        var usuario = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        return usuario is null ? NoEncontrado(id) : UsuarioRespuesta.Desde(usuario);
    }

    [HttpPost]
    [EndpointSummary("Crear un usuario")]
    [EndpointDescription("El rol es `administrador` o `comprador`. La clave debe tener al menos 10 caracteres y se guarda cifrada con PBKDF2.")]
    [ProducesResponseType<UsuarioRespuesta>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UsuarioRespuesta>> Crear(UsuarioEntrada entrada)
    {
        var correo = Usuario.NormalizarCorreo(entrada.Correo);
        if (await db.Usuarios.AnyAsync(u => u.Correo == correo))
            return CorreoRepetido(correo);

        if (await demo.RevisarCupoAsync(this, db.Usuarios, ModoDemo.MaximoUsuarios) is { } llena) return llena;

        var ahora = reloj.GetUtcNow().UtcDateTime;
        var usuario = new Usuario
        {
            Nombre = entrada.Nombre.Trim(),
            Correo = correo,
            Rol = entrada.Rol,
            CreadoEn = ahora,
            ActualizadoEn = ahora,
        };
        usuario.ClaveHash = claves.HashPassword(usuario, entrada.Clave);
        db.Usuarios.Add(usuario);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return CorreoRepetido(correo);
        }
        return CreatedAtAction(nameof(Obtener), new { id = usuario.Id }, UsuarioRespuesta.Desde(usuario));
    }

    [HttpDelete("{id:int}")]
    [EndpointSummary("Desactivar un usuario")]
    [EndpointDescription("El usuario no se borra, porque su correo queda en las órdenes y en el kárdex. Desde ese momento no puede entrar, su token deja de servir y sus sesiones se cierran. No puedes desactivar tu propia cuenta.")]
    [ProducesResponseType<UsuarioRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UsuarioRespuesta>> Desactivar(int id)
    {
        if (id == User.IdUsuario())
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "No puedes desactivar tu propia cuenta", detail: "Pídele a otro administrador que lo haga.");
        if (demo.Activo && await db.Usuarios.AnyAsync(u => u.Id == id && demo.Protegidas.Contains(u.Correo)))
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Cuenta protegida", detail: "En la demostración no se pueden desactivar las cuentas de prueba ni la del dueño.");
        return await CambiarActivoAsync(id, false);
    }

    [HttpPost("{id:int}/reactivar")]
    [EndpointSummary("Reactivar un usuario")]
    [ProducesResponseType<UsuarioRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<UsuarioRespuesta>> Reactivar(int id) => CambiarActivoAsync(id, true);

    private async Task<ActionResult<UsuarioRespuesta>> CambiarActivoAsync(int id, bool activo)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync();
        await Usuario.BloquearAsync(db, id);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id);
        if (usuario is null) return NoEncontrado(id);
        var ahora = reloj.GetUtcNow().UtcDateTime;
        usuario.Activo = activo;
        if (!activo) usuario.Sello = Guid.NewGuid();
        usuario.ActualizadoEn = ahora;
        await db.SaveChangesAsync();
        if (!activo)
            await db.Sesiones
                .Where(s => s.UsuarioId == id && s.CerradaEn == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CerradaEn, ahora));
        await transaccion.CommitAsync();
        return UsuarioRespuesta.Desde(usuario);
    }

    private ActionResult CorreoRepetido(string correo) =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: "Correo repetido", detail: $"Ya existe un usuario con el correo {correo}.");

    private ActionResult NoEncontrado(int id) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Usuario no encontrado", detail: $"No existe un usuario con id {id}.");
}
