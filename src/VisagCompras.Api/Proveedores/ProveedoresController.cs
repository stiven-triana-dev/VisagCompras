using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Demostracion;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Api.Proveedores;

[ApiController]
[Route("api/proveedores")]
[Produces("application/json")]
[Tags("Proveedores")]
public class ProveedoresController(ComprasContexto db, ModoDemo demo, TimeProvider reloj) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Listar y buscar proveedores")]
    [EndpointDescription("Devuelve los proveedores ordenados por nombre. `buscar` filtra por nombre o NIT sin importar mayúsculas; `incluirInactivos=true` muestra también los desactivados.")]
    public async Task<IEnumerable<ProveedorRespuesta>> Listar([FromQuery] string? buscar, [FromQuery] bool incluirInactivos = false)
    {
        var consulta = db.Proveedores.AsNoTracking();
        if (!incluirInactivos) consulta = consulta.Where(p => p.Activo);
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var patron = $"%{buscar.Trim()}%";
            consulta = consulta.Where(p => EF.Functions.ILike(p.Nombre, patron) || EF.Functions.ILike(p.Nit, patron));
        }
        var proveedores = await consulta.OrderBy(p => p.Nombre).ToListAsync();
        return proveedores.Select(ProveedorRespuesta.Desde);
    }

    [HttpGet("{id:int}")]
    [EndpointSummary("Ver un proveedor")]
    [ProducesResponseType<ProveedorRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProveedorRespuesta>> Obtener(int id)
    {
        var proveedor = await db.Proveedores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        return proveedor is null ? NoEncontrado(id) : ProveedorRespuesta.Desde(proveedor);
    }

    [HttpPost]
    [Authorize(Roles = Roles.Administrador)]
    [EndpointSummary("Crear un proveedor")]
    [EndpointDescription("El NIT se acepta con o sin puntos (`800.197.268-4`) y se guarda normalizado. Si el dígito de verificación no coincide responde 400; si el NIT ya existe, 409.")]
    [ProducesResponseType<ProveedorRespuesta>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProveedorRespuesta>> Crear(ProveedorEntrada entrada)
    {
        if (!Nit.TryNormalizar(entrada.Nit, out var nit)) return NitInvalido();
        if (await db.Proveedores.AnyAsync(p => p.Nit == nit)) return NitRepetido(nit);

        if (await demo.RevisarCupoAsync(this, db.Proveedores, ModoDemo.MaximoProveedores) is { } llena) return llena;

        var ahora = reloj.GetUtcNow().UtcDateTime;
        var proveedor = new Proveedor
        {
            Nombre = entrada.Nombre.Trim(),
            Nit = nit,
            Telefono = Limpio(entrada.Telefono),
            Correo = Limpio(entrada.Correo)?.ToLowerInvariant(),
            CreadoEn = ahora,
            ActualizadoEn = ahora,
        };
        db.Proveedores.Add(proveedor);
        if (!await GuardarSinRepetirNit()) return NitRepetido(nit);
        return CreatedAtAction(nameof(Obtener), new { id = proveedor.Id }, ProveedorRespuesta.Desde(proveedor));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Administrador)]
    [EndpointSummary("Editar un proveedor")]
    [EndpointDescription("Reemplaza nombre, NIT, teléfono y correo. No deja tomar el NIT de otro proveedor (409).")]
    [ProducesResponseType<ProveedorRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProveedorRespuesta>> Actualizar(int id, ProveedorEntrada entrada)
    {
        var proveedor = await db.Proveedores.FirstOrDefaultAsync(p => p.Id == id);
        if (proveedor is null) return NoEncontrado(id);
        if (!Nit.TryNormalizar(entrada.Nit, out var nit)) return NitInvalido();
        if (await db.Proveedores.AnyAsync(p => p.Nit == nit && p.Id != id)) return NitRepetido(nit);

        proveedor.Nombre = entrada.Nombre.Trim();
        proveedor.Nit = nit;
        proveedor.Telefono = Limpio(entrada.Telefono);
        proveedor.Correo = Limpio(entrada.Correo)?.ToLowerInvariant();
        proveedor.ActualizadoEn = reloj.GetUtcNow().UtcDateTime;
        if (!await GuardarSinRepetirNit()) return NitRepetido(nit);
        return ProveedorRespuesta.Desde(proveedor);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = Roles.Administrador)]
    [EndpointSummary("Desactivar un proveedor")]
    [EndpointDescription("No lo borra: lo oculta de la lista para no perder sus compras. Se puede reactivar.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Desactivar(int id) => CambiarEstado(id, false);

    [HttpPost("{id:int}/reactivar")]
    [Authorize(Roles = Roles.Administrador)]
    [EndpointSummary("Reactivar un proveedor")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Reactivar(int id) => CambiarEstado(id, true);

    private async Task<IActionResult> CambiarEstado(int id, bool activo)
    {
        var proveedor = await db.Proveedores.FirstOrDefaultAsync(p => p.Id == id);
        if (proveedor is null) return NoEncontrado(id);
        if (proveedor.Activo != activo)
        {
            proveedor.Activo = activo;
            proveedor.ActualizadoEn = reloj.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    private async Task<bool> GuardarSinRepetirNit()
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    private static string? Limpio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    private ActionResult NoEncontrado(int id) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Proveedor no encontrado", detail: $"No existe un proveedor con id {id}.");

    private ActionResult NitInvalido()
    {
        ModelState.AddModelError(nameof(ProveedorEntrada.Nit), "El NIT debe tener el formato 900123456-8 y un dígito de verificación correcto.");
        return ValidationProblem(ModelState);
    }

    private ActionResult NitRepetido(string nit) =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: "NIT repetido", detail: $"Ya existe un proveedor con el NIT {nit}.");
}
