using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using VisagCompras.Api.Ordenes;

namespace VisagCompras.Api.Documentacion;

public class EjemploOrden : ISchemaFilter
{
    public void Apply(IOpenApiSchema esquema, SchemaFilterContext contexto)
    {
        if (esquema is not OpenApiSchema objeto)
            return;
        if (contexto.Type == typeof(OrdenEntrada))
        {
            objeto.Example = new JsonObject
            {
                ["proveedorId"] = 1,
                ["notas"] = "Pedido para diciembre",
                ["lineas"] = new JsonArray(new JsonObject
                {
                    ["productoId"] = "p001",
                    ["tallaId"] = 14,
                    ["cantidad"] = 12,
                    ["costoUnitario"] = 20000,
                }),
            };
        }
        if (contexto.Type == typeof(LineaEntrada))
        {
            objeto.Example = new JsonObject
            {
                ["productoId"] = "p001",
                ["tallaId"] = 14,
                ["cantidad"] = 12,
                ["costoUnitario"] = 20000,
            };
        }
    }
}
