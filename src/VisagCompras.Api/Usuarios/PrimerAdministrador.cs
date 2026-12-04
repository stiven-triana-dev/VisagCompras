using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Demostracion;

namespace VisagCompras.Api.Usuarios;

public static class PrimerAdministrador
{
    public const int LargoMinimoDeClave = 10;

    public static async Task<bool> CrearSiFaltaAsync(ComprasContexto db, IPasswordHasher<Usuario> claves, IConfiguration configuracion, DateTime ahora)
    {
        var correo = configuracion["ADMIN_CORREO"];
        var clave = configuracion["ADMIN_CLAVE"];
        if (string.IsNullOrWhiteSpace(correo) || string.IsNullOrWhiteSpace(clave))
            return false;
        var cuentasDemo = ModoDemo.Cuentas.Select(c => c.Correo).ToArray();
        if (await db.Usuarios.AnyAsync(u => !cuentasDemo.Contains(u.Correo)))
            return false;
        if (clave.Length < LargoMinimoDeClave)
            throw new InvalidOperationException($"ADMIN_CLAVE debe tener al menos {LargoMinimoDeClave} caracteres.");

        var administrador = new Usuario
        {
            Nombre = string.IsNullOrWhiteSpace(configuracion["ADMIN_NOMBRE"]) ? "Administrador" : configuracion["ADMIN_NOMBRE"]!.Trim(),
            Correo = Usuario.NormalizarCorreo(correo),
            Rol = Roles.Administrador,
            CreadoEn = ahora,
            ActualizadoEn = ahora,
        };
        administrador.ClaveHash = claves.HashPassword(administrador, clave);
        db.Usuarios.Add(administrador);
        await db.SaveChangesAsync();
        return true;
    }
}
