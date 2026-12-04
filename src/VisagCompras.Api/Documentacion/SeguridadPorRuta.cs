using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace VisagCompras.Api.Documentacion;

public class SeguridadPorRuta : IOperationFilter
{
    public const string Esquema = "bearer";

    public void Apply(OpenApiOperation operacion, OperationFilterContext contexto)
    {
        var metadatos = contexto.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (metadatos.OfType<IAllowAnonymous>().Any())
            return;

        operacion.Security ??= [];
        operacion.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Esquema, contexto.Document)] = [] });
        operacion.Responses ??= [];
        operacion.Responses.TryAdd("401", new OpenApiResponse { Description = "Falta iniciar sesión o la sesión venció." });

        var roles = metadatos.OfType<IAuthorizeData>().Select(a => a.Roles).FirstOrDefault(r => !string.IsNullOrEmpty(r));
        if (roles is null)
            return;
        operacion.Description = $"{operacion.Description}\n\n**Solo para el rol {roles}.**".TrimStart();
        operacion.Responses.TryAdd("403", new OpenApiResponse { Description = "Tu rol no tiene permiso para esto." });
    }
}
