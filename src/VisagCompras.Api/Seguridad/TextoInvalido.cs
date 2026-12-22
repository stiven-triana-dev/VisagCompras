using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace VisagCompras.Api.Seguridad;

public class TextoInvalido(IProblemDetailsService problemas) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext contexto, Exception error, CancellationToken cancelacion)
    {
        if ((error as PostgresException ?? error.InnerException as PostgresException)?.SqlState != PostgresErrorCodes.CharacterNotInRepertoire)
            return false;

        contexto.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemas.TryWriteAsync(new()
        {
            HttpContext = contexto,
            ProblemDetails =
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Los datos enviados no son válidos.",
                Detail = "Un texto tiene caracteres que no se pueden guardar.",
            },
        });
    }
}
