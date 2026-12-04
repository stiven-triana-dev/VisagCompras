using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace VisagCompras.Api.Documentacion;

public class ReglasDeRecords : ISchemaFilter
{
    public void Apply(IOpenApiSchema esquema, SchemaFilterContext contexto)
    {
        if (esquema is not OpenApiSchema objeto || objeto.Properties is null)
            return;
        var constructor = contexto.Type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
        if (constructor is null)
            return;
        foreach (var parametro in constructor.GetParameters())
        {
            var nombre = JsonNamingPolicy.CamelCase.ConvertName(parametro.Name!);
            if (!objeto.Properties.TryGetValue(nombre, out var propiedad) || propiedad is not OpenApiSchema campo)
                continue;
            foreach (var regla in parametro.GetCustomAttributes(true))
            {
                switch (regla)
                {
                    case RequiredAttribute:
                        objeto.Required ??= new HashSet<string>();
                        objeto.Required.Add(nombre);
                        campo.Type &= ~JsonSchemaType.Null;
                        break;
                    case StringLengthAttribute largo:
                        campo.MaxLength = largo.MaximumLength;
                        if (largo.MinimumLength > 0)
                            campo.MinLength = largo.MinimumLength;
                        break;
                    case RegularExpressionAttribute patron:
                        campo.Pattern = patron.Pattern;
                        break;
                    case EmailAddressAttribute:
                        campo.Format = "email";
                        break;
                    case RangeAttribute rango:
                        campo.Minimum = Convert.ToString(rango.Minimum, System.Globalization.CultureInfo.InvariantCulture);
                        campo.Maximum = Convert.ToString(rango.Maximum, System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    case MaxLengthAttribute maximo:
                        campo.MaxItems = maximo.Length;
                        break;
                }
            }
        }
    }
}
