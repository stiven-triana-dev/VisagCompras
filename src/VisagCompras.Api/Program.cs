using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Documentacion;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails(opciones =>
    opciones.CustomizeProblemDetails = contexto =>
    {
        if (contexto.ProblemDetails.Status == StatusCodes.Status404NotFound && contexto.ProblemDetails.Title == "Not Found")
            contexto.ProblemDetails.Title = "La ruta no existe.";
        if (contexto.ProblemDetails.Status == StatusCodes.Status405MethodNotAllowed)
            contexto.ProblemDetails.Title = "Esta ruta no acepta ese método.";
        if (contexto.ProblemDetails is not Microsoft.AspNetCore.Mvc.ValidationProblemDetails validacion)
            return;
        validacion.Title = "Los datos enviados no son válidos.";
        if (!validacion.Errors.Keys.Any(campo => campo.StartsWith('$')))
            return;
        validacion.Errors.Clear();
        validacion.Errors["cuerpo"] = ["El cuerpo de la petición no es un JSON válido o tiene un dato con el tipo equivocado."];
    });
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<ComprasContexto>(opciones =>
    opciones
        .UseNpgsql(Conexion.Resolver(builder.Configuration), npgsql => npgsql.MigrationsHistoryTable("__historial_migraciones", ComprasContexto.Esquema))
        .UseSnakeCaseNamingConvention());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(opciones =>
{
    opciones.SupportNonNullableReferenceTypes();
    opciones.SchemaFilter<ReglasDeRecords>();
    opciones.SchemaFilter<EjemploProveedor>();
    opciones.SwaggerDoc("v1", new()
    {
        Title = "VisagCompras API",
        Version = "v1",
        Description = """
            Registra **a quién le compra mercancía VisagShop** y cuánto cuesta, para completar el inventario de [VisagStock](https://visagstock.onrender.com).

            - El **NIT** se valida con el dígito de verificación de la DIAN (`800197268-4`).
            - Los proveedores **no se borran, se desactivan**, para no perder el historial de compras.
            - Los errores llegan en español con el formato estándar `ProblemDetails`.

            Hecho por Stiven Triana · [Código en GitHub](https://github.com/stiven-triana-dev/VisagCompras)
            """,
    });
});

var app = builder.Build();

if (app.Configuration.GetValue<bool>("MIGRAR_AL_INICIAR"))
{
    using var alcance = app.Services.CreateScope();
    await alcance.ServiceProvider.GetRequiredService<ComprasContexto>().Database.MigrateAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseStaticFiles();
app.UseSwagger();
app.MapScalarApiReference("/docs", opciones => opciones
    .WithTitle("VisagCompras · API")
    .WithOpenApiRoutePattern("/swagger/{documentName}/swagger.json")
    .WithTheme(ScalarTheme.None)
    .WithFavicon("/docs-visag/logo.png")
    .AddHeadContent("""
        <link rel="preconnect" href="https://fonts.googleapis.com">
        <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
        <link href="https://fonts.googleapis.com/css2?family=DM+Sans:wght@400;500;600;700&family=Space+Grotesk:wght@500;600;700&family=Instrument+Serif:ital@1&display=swap" rel="stylesheet">
        <link rel="stylesheet" href="/docs-visag/tema.css">
        """)
    .AddHeaderContent("""
        <header class="visag-barra">
          <a class="visag-marca" href="/docs"><img src="/docs-visag/logo.png" alt="" width="34" height="34"><span>VISAG<b>COMPRAS</b></span></a>
          <span class="visag-etiqueta">API · .NET 10</span>
        </header>
        """)
    .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient)
    .SortOperationsByMethod()
    .HideDeveloperTools()
    .ExpandAllTags());

app.MapGet("/", () => Results.Redirect("/docs")).ExcludeFromDescription();
app.MapGet("/swagger", () => Results.Redirect("/docs")).ExcludeFromDescription();
app.MapGet("/api/estado", () => Results.Ok(new { estado = "ok" }))
    .WithTags("Estado")
    .WithSummary("Ver si la API está en pie")
    .WithDescription("Responde `ok` cuando la API está corriendo. Sirve para que Render sepa que el servicio está vivo.");
app.MapControllers();

await app.RunAsync();

public partial class Program;
