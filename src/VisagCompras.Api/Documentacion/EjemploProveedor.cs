using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using VisagCompras.Api.Proveedores;

namespace VisagCompras.Api.Documentacion;

public class EjemploProveedor : ISchemaFilter
{
    public void Apply(IOpenApiSchema esquema, SchemaFilterContext contexto)
    {
        if (esquema is not OpenApiSchema objeto)
            return;
        var ejemplo = new JsonObject
        {
            ["nombre"] = "Textiles Andinos",
            ["nit"] = "800197268-4",
            ["telefono"] = "3001234567",
            ["correo"] = "ventas@andinos.co",
        };
        if (contexto.Type == typeof(ProveedorEntrada))
            objeto.Example = ejemplo;
        if (contexto.Type != typeof(ProveedorRespuesta))
            return;
        ejemplo.Insert(0, "id", 1);
        ejemplo["activo"] = true;
        ejemplo["creadoEn"] = "2026-12-01T15:30:00Z";
        ejemplo["actualizadoEn"] = "2026-12-01T15:30:00Z";
        objeto.Example = ejemplo;
    }
}
