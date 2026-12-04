namespace VisagCompras.Api.Usuarios;

public static class Roles
{
    public const string Administrador = "administrador";
    public const string Comprador = "comprador";
}

public class Usuario
{
    public int Id { get; set; }
    public required string Nombre { get; set; }
    public required string Correo { get; set; }
    public required string Rol { get; set; }
    public string ClaveHash { get; set; } = "";
    public bool Activo { get; set; } = true;
    public DateTime CreadoEn { get; set; }
    public DateTime ActualizadoEn { get; set; }

    public static string NormalizarCorreo(string correo) => correo.Trim().ToLowerInvariant();
}
