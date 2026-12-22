using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VisagCompras.Api.Usuarios;

namespace VisagCompras.Api.Demostracion;

public record CuentaDemo(string Nombre, string Correo, string Rol);

public class ModoDemo
{
    public const string Clave = "Demo-VisagCompras-2026";
    public const string AvisoRecepcion = "Modo demostración: la entrega quedó registrada, pero no se sumó al inventario real de VisagStock.";
    public static readonly CuentaDemo Administrador = new("Administrador de prueba", "admin@demo.test", Roles.Administrador);
    public static readonly CuentaDemo Comprador = new("Comprador de prueba", "comprador@demo.test", Roles.Comprador);
    public static readonly CuentaDemo[] Cuentas = [Administrador, Comprador];

    public const int MaximoOrdenes = 300;
    public const int MaximoProveedores = 100;
    public const int MaximoUsuarios = 50;

    public bool Activo { get; }
    public string[] Protegidas { get; }

    public ModoDemo(bool activo, string? correoDelDueño)
    {
        Activo = activo;
        Protegidas = string.IsNullOrWhiteSpace(correoDelDueño)
            ? [.. Cuentas.Select(c => c.Correo)]
            : [.. Cuentas.Select(c => c.Correo), Usuario.NormalizarCorreo(correoDelDueño)];
    }

    public async Task<ActionResult?> RevisarCupoAsync<T>(ControllerBase controlador, IQueryable<T> filas, int maximo) =>
        Activo && await filas.CountAsync() >= maximo
            ? controlador.Problem(statusCode: StatusCodes.Status409Conflict, title: "La demostración está llena", detail: $"Aquí caben {maximo} registros de este tipo. Los datos vuelven a empezar cada vez que la API arranca.")
            : null;

    public static ModoDemo Desde(IConfiguration configuracion) =>
        new(configuracion.GetValue<bool>("DEMO_ACTIVO"), configuracion["ADMIN_CORREO"]);
}
