namespace VisagCompras.Api.Proveedores;

public class Proveedor
{
    public int Id { get; set; }
    public required string Nombre { get; set; }
    public required string Nit { get; set; }
    public string? Telefono { get; set; }
    public string? Correo { get; set; }
    public bool Activo { get; set; } = true;
    public DateTime CreadoEn { get; set; }
    public DateTime ActualizadoEn { get; set; }
}
