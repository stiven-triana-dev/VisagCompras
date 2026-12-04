using System.ComponentModel.DataAnnotations;

namespace VisagCompras.Api.Proveedores;

public record ProveedorEntrada(
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "El nombre debe tener entre 2 y 120 caracteres.")]
    string Nombre,
    [Required(ErrorMessage = "El NIT es obligatorio.")]
    string Nit,
    [RegularExpression(@"^\+?[0-9 ]{7,20}$", ErrorMessage = "El teléfono solo puede tener números y espacios (7 a 20).")]
    string? Telefono,
    [EmailAddress(ErrorMessage = "El correo no es válido.")]
    [StringLength(120, ErrorMessage = "El correo no puede pasar de 120 caracteres.")]
    string? Correo) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (Nombre.Trim().Length < 2)
            yield return new ValidationResult("El nombre debe tener entre 2 y 120 caracteres.", [nameof(Nombre)]);
    }
}

public record ProveedorRespuesta(int Id, string Nombre, string Nit, string? Telefono, string? Correo, bool Activo, DateTime CreadoEn, DateTime ActualizadoEn)
{
    public static ProveedorRespuesta Desde(Proveedor p) => new(p.Id, p.Nombre, p.Nit, p.Telefono, p.Correo, p.Activo, p.CreadoEn, p.ActualizadoEn);
}
