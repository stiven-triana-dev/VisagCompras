using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace VisagCompras.Api.Ordenes;

public record LineaEntrada(
    [Required(ErrorMessage = "El código del producto es obligatorio.")]
    [RegularExpression(@"^p[0-9]{3,}$", ErrorMessage = "El código del producto se escribe como p010.")]
    string ProductoId,
    int? TallaId,
    [Range(1, 10_000, ErrorMessage = "La cantidad debe estar entre 1 y 10.000.")]
    int Cantidad,
    [Range(1L, 100_000_000L, ErrorMessage = "El costo unitario debe estar entre 1 y 100.000.000 pesos.")]
    long CostoUnitario);

public record OrdenEntrada(
    [Range(1, int.MaxValue, ErrorMessage = "Elige un proveedor.")]
    int ProveedorId,
    [StringLength(500, ErrorMessage = "Las notas no pueden pasar de 500 caracteres.")]
    string? Notas,
    [Required(ErrorMessage = "Envía la lista de productos, aunque esté vacía.")]
    [MaxLength(100, ErrorMessage = "Una orden puede tener máximo 100 líneas.")]
    List<LineaEntrada> Lineas) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (Lineas.Any(l => l is null))
            yield return new ValidationResult("Hay una línea vacía.", [nameof(Lineas)]);
    }
}

public record LineaRecibida(
    [Range(1, int.MaxValue, ErrorMessage = "Indica el id de la línea.")]
    int LineaId,
    [Range(1, 10_000, ErrorMessage = "La cantidad recibida debe estar entre 1 y 10.000.")]
    int Cantidad);

public record RecepcionEntrada(
    [Required(ErrorMessage = "Envía las líneas que llegaron.")]
    [MinLength(1, ErrorMessage = "Envía al menos una línea.")]
    [MaxLength(100, ErrorMessage = "Una entrega puede tener máximo 100 líneas.")]
    List<LineaRecibida> Lineas) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (Lineas.Any(l => l is null))
            yield return new ValidationResult("Hay una línea vacía.", [nameof(Lineas)]);
    }
}

public record LineaRespuesta(int Id, string ProductoId, string ProductoNombre, int? TallaId, string TallaNombre, int Cantidad, int Recibidas, int Pendientes, long CostoUnitario, long Subtotal);

public record LineaRecepcionRespuesta(int LineaId, string ProductoId, string ProductoNombre, string TallaNombre, int Cantidad);

public record RecepcionRespuesta(int Numero, DateTime RecibidaEn, string RecibidaPor, int Unidades, List<LineaRecepcionRespuesta> Lineas);

public record OrdenRespuesta(
    int Id,
    string Numero,
    int ProveedorId,
    string ProveedorNombre,
    EstadoOrden Estado,
    string? Notas,
    int Unidades,
    int UnidadesRecibidas,
    long Total,
    List<LineaRespuesta> Lineas,
    List<RecepcionRespuesta> Recepciones,
    DateTime CreadaEn,
    DateTime ActualizadaEn,
    DateTime? EnviadaEn,
    DateTime? RecibidaEn,
    DateTime? CanceladaEn,
    string CreadaPor,
    string? EnviadaPor,
    string? RecibidaPor,
    string? CanceladaPor,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Aviso = null)
{
    public static OrdenRespuesta Desde(Orden o) => new(
        o.Id, o.Numero, o.ProveedorId, o.Proveedor.Nombre, o.Estado, o.Notas, o.Unidades, o.UnidadesRecibidas, o.Total,
        [.. o.Lineas.OrderBy(l => l.Id).Select(l => new LineaRespuesta(l.Id, l.ProductoId, l.ProductoNombre, l.TallaId, l.TallaNombre, l.Cantidad, l.CantidadRecibida, l.Pendiente, l.CostoUnitario, l.Subtotal))],
        [.. o.Recepciones.OrderBy(r => r.Numero).Select(r => new RecepcionRespuesta(r.Numero, r.RecibidaEn, r.RecibidaPor, r.Unidades,
            [.. r.Lineas.OrderBy(l => l.Id).Select(l => new LineaRecepcionRespuesta(l.LineaOrdenId, l.Linea.ProductoId, l.Linea.ProductoNombre, l.Linea.TallaNombre, l.Cantidad))]))],
        o.CreadaEn, o.ActualizadaEn, o.EnviadaEn, o.RecibidaEn, o.CanceladaEn,
        o.CreadaPor, o.EnviadaPor, o.RecibidaPor, o.CanceladaPor);
}
