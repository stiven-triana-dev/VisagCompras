using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Demostracion;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Api.Ordenes;

[ApiController]
[Route("api/ordenes")]
[Produces("application/json")]
[Tags("Órdenes de compra")]
public class OrdenesController(ComprasContexto db, CatalogoVisagShop catalogo, InventarioVisagStock inventario, ModoDemo demo, TimeProvider reloj) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Listar órdenes de compra")]
    [EndpointDescription("Las más nuevas primero. Se puede filtrar por `estado` (borrador, enviada, recibida, cancelada) y por `proveedorId`.")]
    public async Task<IEnumerable<OrdenRespuesta>> Listar([FromQuery] EstadoOrden? estado, [FromQuery] int? proveedorId)
    {
        var consulta = ConLineas().AsNoTracking();
        if (estado is not null) consulta = consulta.Where(o => o.Estado == estado);
        if (proveedorId is not null) consulta = consulta.Where(o => o.ProveedorId == proveedorId);
        var ordenes = await consulta.OrderByDescending(o => o.Id).ToListAsync();
        return ordenes.Select(OrdenRespuesta.Desde);
    }

    [HttpGet("{id:int}")]
    [EndpointSummary("Ver una orden de compra")]
    [ProducesResponseType<OrdenRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrdenRespuesta>> Obtener(int id)
    {
        var orden = await ConLineas().AsNoTracking().FirstOrDefaultAsync(o => o.Id == id);
        return orden is null ? NoEncontrada(id) : OrdenRespuesta.Desde(orden);
    }

    [HttpPost]
    [EndpointSummary("Crear una orden en borrador")]
    [EndpointDescription("Cada línea lleva el código del producto de VisagShop, la talla (vacía si el producto no tiene tallas), la cantidad y el costo unitario en pesos. Se guarda el nombre del producto y de la talla tal como estaban ese día.")]
    [ProducesResponseType<OrdenRespuesta>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrdenRespuesta>> Crear(OrdenEntrada entrada)
    {
        if (await RevisarProveedorAsync(entrada.ProveedorId) is { } problemaProveedor) return problemaProveedor;
        var (lineas, errores) = await catalogo.ArmarLineasAsync(entrada.Lineas);
        if (errores.Count > 0) return LineasInvalidas(errores);

        var orden = Orden.Nueva(entrada.ProveedorId, Limpio(entrada.Notas), lineas, User.CorreoUsuario(), Ahora());
        db.Ordenes.Add(orden);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Obtener), new { id = orden.Id }, await RespuestaAsync(orden.Id));
    }

    [HttpPut("{id:int}")]
    [EndpointSummary("Editar un borrador")]
    [EndpointDescription("Reemplaza el proveedor, las notas y todas las líneas. Solo funciona mientras la orden está en borrador (si no, 409).")]
    [ProducesResponseType<OrdenRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<OrdenRespuesta>> Editar(int id, OrdenEntrada entrada) =>
        CambiarAsync(id, async orden =>
        {
            orden.ExigirQueSeaBorrador();
            if (await RevisarProveedorAsync(entrada.ProveedorId) is { } problemaProveedor) return problemaProveedor;
            var (lineas, errores) = await catalogo.ArmarLineasAsync(entrada.Lineas);
            if (errores.Count > 0) return LineasInvalidas(errores);
            orden.CambiarProveedor(entrada.ProveedorId, Ahora());
            orden.Editar(Limpio(entrada.Notas), lineas, Ahora());
            return null;
        });

    [HttpPost("{id:int}/enviar")]
    [EndpointSummary("Enviar la orden al proveedor")]
    [EndpointDescription("Pasa de borrador a enviada. Una orden sin productos no se puede enviar.")]
    [ProducesResponseType<OrdenRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<OrdenRespuesta>> Enviar(int id) =>
        CambiarAsync(id, orden =>
        {
            orden.Enviar(User.CorreoUsuario(), Ahora());
            return Task.FromResult<ActionResult?>(null);
        });

    [HttpPost("{id:int}/recibir")]
    [Authorize(Roles = Roles.Administrador)]
    [EndpointSummary("Recibir la mercancía")]
    [EndpointDescription("Pasa de enviada a recibida y suma cada línea al inventario de VisagStock como un **ingreso** en el kárdex, con el correo de quien la recibe. Todo ocurre en una sola transacción: si una línea falla, no cambia nada.")]
    [ProducesResponseType<OrdenRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrdenRespuesta>> Recibir(int id)
    {
        var resultado = await CambiarAsync(id, async orden =>
        {
            orden.Recibir(User.CorreoUsuario(), Ahora());
            var motivo = $"{orden.Numero} · {orden.Proveedor.Nombre}";
            foreach (var linea in orden.Lineas.OrderBy(l => l.Id))
            {
                if (!await catalogo.ExisteAsync(linea.ProductoId))
                    throw new ReglaDeNegocioException($"El producto {linea.ProductoId} ({linea.ProductoNombre}) ya no está en VisagShop. Cancela esta orden y crea una nueva sin ese producto.");
                if (!demo.Activo) await inventario.SumarAsync(linea, motivo, User.CorreoUsuario());
            }
            return null;
        });
        return demo.Activo && resultado.Value is { } recibida ? recibida with { Aviso = ModoDemo.AvisoRecepcion } : resultado;
    }

    [HttpPost("{id:int}/cancelar")]
    [Authorize(Roles = Roles.Administrador)]
    [EndpointSummary("Cancelar la orden")]
    [EndpointDescription("Se puede cancelar un borrador o una orden enviada. Una orden recibida ya sumó al inventario y no se cancela.")]
    [ProducesResponseType<OrdenRespuesta>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<OrdenRespuesta>> Cancelar(int id) =>
        CambiarAsync(id, orden =>
        {
            orden.Cancelar(User.CorreoUsuario(), Ahora());
            return Task.FromResult<ActionResult?>(null);
        });

    private async Task<ActionResult<OrdenRespuesta>> CambiarAsync(int id, Func<Orden, Task<ActionResult?>> cambio)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM compras.ordenes WHERE id = {id} FOR UPDATE");
        var orden = await ConLineas().FirstOrDefaultAsync(o => o.Id == id);
        if (orden is null) return NoEncontrada(id);
        try
        {
            if (await cambio(orden) is { } problema) return problema;
            await db.SaveChangesAsync();
            await transaccion.CommitAsync();
        }
        catch (ReglaDeNegocioException e)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "No se puede hacer este cambio", detail: e.Message);
        }
        return await RespuestaAsync(id);
    }

    private IQueryable<Orden> ConLineas() => db.Ordenes.Include(o => o.Lineas).Include(o => o.Proveedor);

    private async Task<OrdenRespuesta> RespuestaAsync(int id)
    {
        db.ChangeTracker.Clear();
        return OrdenRespuesta.Desde(await ConLineas().AsNoTracking().FirstAsync(o => o.Id == id));
    }

    private async Task<ActionResult?> RevisarProveedorAsync(int proveedorId)
    {
        var proveedor = await db.Proveedores.AsNoTracking().FirstOrDefaultAsync(p => p.Id == proveedorId);
        if (proveedor is null)
        {
            ModelState.AddModelError(nameof(OrdenEntrada.ProveedorId), $"No existe un proveedor con id {proveedorId}.");
            return ValidationProblem(ModelState);
        }
        if (!proveedor.Activo)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Proveedor desactivado", detail: $"{proveedor.Nombre} está desactivado. Reactívalo para hacerle una orden.");
        return null;
    }

    private ActionResult LineasInvalidas(Dictionary<string, string> errores)
    {
        foreach (var (campo, mensaje) in errores) ModelState.AddModelError(campo, mensaje);
        return ValidationProblem(ModelState);
    }

    private DateTime Ahora() => reloj.GetUtcNow().UtcDateTime;

    private static string? Limpio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    private ActionResult NoEncontrada(int id) =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: "Orden no encontrada", detail: $"No existe una orden de compra con id {id}.");
}
