using System.ComponentModel.DataAnnotations;

namespace VisagCompras.Api.Usuarios;

public record InicioSesion(
    [Required(ErrorMessage = "Escribe tu correo.")]
    [EmailAddress(ErrorMessage = "El correo no es válido.")]
    [StringLength(60, ErrorMessage = "El correo no puede pasar de 60 caracteres.")]
    string Correo,
    [Required(ErrorMessage = "Escribe tu clave.")]
    [StringLength(200, ErrorMessage = "La clave no puede pasar de 200 caracteres.")]
    string Clave);

public record UsuarioEntrada(
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(80, MinimumLength = 2, ErrorMessage = "El nombre debe tener entre 2 y 80 caracteres.")]
    string Nombre,
    [Required(ErrorMessage = "El correo es obligatorio.")]
    [EmailAddress(ErrorMessage = "El correo no es válido.")]
    [StringLength(60, ErrorMessage = "El correo no puede pasar de 60 caracteres.")]
    string Correo,
    [Required(ErrorMessage = "El rol es obligatorio.")]
    [RegularExpression("^(administrador|comprador)$", ErrorMessage = "El rol debe ser administrador o comprador.")]
    string Rol,
    [Required(ErrorMessage = "La clave es obligatoria.")]
    [StringLength(200, MinimumLength = 10, ErrorMessage = "La clave debe tener entre 10 y 200 caracteres.")]
    string Clave) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (Nombre.Trim().Length < 2)
            yield return new ValidationResult("El nombre debe tener entre 2 y 80 caracteres.", [nameof(Nombre)]);
    }
}

public record UsuarioRespuesta(int Id, string Nombre, string Correo, string Rol, bool Activo, DateTime CreadoEn)
{
    public static UsuarioRespuesta Desde(Usuario u) => new(u.Id, u.Nombre, u.Correo, u.Rol, u.Activo, u.CreadoEn);
}

public record SesionRespuesta(string Token, DateTime VenceEn, string TokenRenovacion, DateTime RenovacionVenceEn, UsuarioRespuesta Usuario);

public record RenovacionEntrada(
    [Required(ErrorMessage = "Envía el token de renovación.")]
    [StringLength(100, ErrorMessage = "El token de renovación no es válido.")]
    string TokenRenovacion);

public record CambioDeClave(
    [Required(ErrorMessage = "Escribe tu clave actual.")]
    [StringLength(200, ErrorMessage = "La clave no puede pasar de 200 caracteres.")]
    string ClaveActual,
    [Required(ErrorMessage = "Escribe la clave nueva.")]
    [StringLength(200, MinimumLength = 10, ErrorMessage = "La clave nueva debe tener entre 10 y 200 caracteres.")]
    string ClaveNueva) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (ClaveNueva == ClaveActual)
            yield return new ValidationResult("La clave nueva debe ser distinta de la actual.", [nameof(ClaveNueva)]);
    }
}
