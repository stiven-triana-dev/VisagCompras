using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Datos;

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
    public Guid Sello { get; set; } = Guid.NewGuid();
    public DateTime CreadoEn { get; set; }
    public DateTime ActualizadoEn { get; set; }

    public static Task BloquearAsync(ComprasContexto db, int id) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM compras.usuarios WHERE id = {id} FOR UPDATE");

    public static string NormalizarCorreo(string correo) => correo.Trim().ToLowerInvariant();
}

public class Sesion
{
    public long Id { get; set; }
    public int UsuarioId { get; set; }
    public Guid Familia { get; set; }
    public required string TokenHash { get; set; }
    public DateTime CreadaEn { get; set; }
    public DateTime VenceEn { get; set; }
    public DateTime? UsadaEn { get; set; }
    public DateTime? CerradaEn { get; set; }
}
