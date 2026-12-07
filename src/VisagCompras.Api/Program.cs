using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using VisagCompras.Api.Datos;
using VisagCompras.Api.Demostracion;
using VisagCompras.Api.Documentacion;
using VisagCompras.Api.Ordenes;
using VisagCompras.Api.Usuarios;

var builder = WebApplication.CreateBuilder(args);

if (builder.Configuration["PORT"] is { Length: > 0 } puerto)
    builder.WebHost.UseUrls($"http://0.0.0.0:{puerto}");

builder.Services.AddControllers(opciones =>
{
    var mensajes = opciones.ModelBindingMessageProvider;
    mensajes.SetAttemptedValueIsInvalidAccessor((valor, _) => $"El valor '{valor}' no es válido.");
    mensajes.SetValueMustNotBeNullAccessor(_ => "Este dato es obligatorio.");
    mensajes.SetMissingBindRequiredValueAccessor(_ => "Este dato es obligatorio.");
    mensajes.SetValueIsInvalidAccessor(valor => $"El valor '{valor}' no es válido.");
    mensajes.SetValueMustBeANumberAccessor(_ => "Debe ser un número.");
    mensajes.SetNonPropertyAttemptedValueIsInvalidAccessor(valor => $"El valor '{valor}' no es válido.");
    mensajes.SetUnknownValueIsInvalidAccessor(_ => "El valor no es válido.");
    mensajes.SetNonPropertyUnknownValueIsInvalidAccessor(() => "El valor no es válido.");
    mensajes.SetNonPropertyValueMustBeANumberAccessor(() => "Debe ser un número.");
    mensajes.SetMissingRequestBodyRequiredValueAccessor(() => "Falta el cuerpo de la petición.");
    mensajes.SetMissingKeyOrValueAccessor(() => "Falta un dato.");
});
builder.Services.AddProblemDetails(opciones =>
    opciones.CustomizeProblemDetails = contexto =>
    {
        if (contexto.ProblemDetails.Status == StatusCodes.Status404NotFound && contexto.ProblemDetails.Title == "Not Found")
            contexto.ProblemDetails.Title = "La ruta no existe.";
        if (contexto.ProblemDetails.Status == StatusCodes.Status405MethodNotAllowed)
            contexto.ProblemDetails.Title = "Esta ruta no acepta ese método.";
        if (contexto.ProblemDetails.Status == StatusCodes.Status401Unauthorized && contexto.ProblemDetails.Title == "Unauthorized")
        {
            contexto.ProblemDetails.Title = "Inicia sesión para continuar.";
            contexto.ProblemDetails.Detail = contexto.HttpContext.Items.ContainsKey(UsuarioActual.SesionVencida)
                ? "Tu sesión venció. Pide un token nuevo en POST /api/sesion/renovar o vuelve a iniciar sesión en POST /api/sesion."
                : "Envía tu token con el encabezado Authorization: Bearer <token>. Lo obtienes en POST /api/sesion.";
        }
        if (contexto.ProblemDetails.Status == StatusCodes.Status403Forbidden && contexto.ProblemDetails.Title == "Forbidden")
        {
            contexto.ProblemDetails.Title = "No tienes permiso para esto.";
            contexto.ProblemDetails.Detail = "Tu rol no puede hacer este cambio. Pídeselo a un administrador.";
        }
        if (contexto.ProblemDetails is not Microsoft.AspNetCore.Mvc.ValidationProblemDetails validacion)
            return;
        validacion.Title = "Los datos enviados no son válidos.";
        if (!validacion.Errors.Keys.Any(campo => campo.StartsWith('$')))
            return;
        validacion.Errors.Clear();
        validacion.Errors["cuerpo"] = ["El cuerpo de la petición no es un JSON válido o tiene un dato con el tipo equivocado."];
    });
builder.Services.AddSingleton(TimeProvider.System);
var jwt = OpcionesJwt.Desde(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<EmisorDeTokens>();
builder.Services.AddScoped<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(opciones =>
{
    opciones.MapInboundClaims = false;
    opciones.TokenValidationParameters = jwt.Validacion();
    opciones.Events = UsuarioActual.Eventos();
});
builder.Services.AddAuthorization(opciones =>
    opciones.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddRateLimiter(opciones =>
{
    opciones.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    opciones.AddPolicy(SesionController.LimiteDeIntentos, contexto => RateLimitPartition.GetFixedWindowLimiter(
        contexto.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = SesionController.IntentosPorMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    opciones.AddPolicy(SesionController.LimiteDeCambioDeClave, contexto => RateLimitPartition.GetFixedWindowLimiter(
        $"{contexto.User.IdUsuario()}:{contexto.User.FindFirst(UsuarioActual.SelloClaim)?.Value}",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = SesionController.IntentosPorMinuto, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    opciones.OnRejected = async (rechazo, _) =>
    {
        var espera = rechazo.Lease.TryGetMetadata(MetadataName.RetryAfter, out var tiempo) ? tiempo : TimeSpan.FromMinutes(1);
        rechazo.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(espera.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        await rechazo.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new()
        {
            HttpContext = rechazo.HttpContext,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Demasiados intentos.",
                Detail = "Espera un minuto antes de volver a intentar.",
            },
        });
    };
});
builder.Services.Configure<ForwardedHeadersOptions>(opciones =>
{
    opciones.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    if (builder.Configuration["ENCABEZADO_IP_CLIENTE"] is { Length: > 0 } encabezado)
        opciones.ForwardedForHeaderName = encabezado;
    opciones.ForwardLimit = 1;
    opciones.KnownIPNetworks.Clear();
    opciones.KnownProxies.Clear();
});
var demo = ModoDemo.Desde(builder.Configuration);
builder.Services.AddSingleton(demo);
builder.Services.AddScoped<CatalogoVisagShop>();
builder.Services.AddScoped<InventarioVisagStock>();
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
    opciones.SchemaFilter<EjemploOrden>();
    opciones.OperationFilter<SeguridadPorRuta>();
    opciones.AddSecurityDefinition(SeguridadPorRuta.Esquema, new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Pega aquí el token que devuelve POST /api/sesion.",
    });
    string[] flujo =
    [
        "GET api/estado", "POST api/sesion", "POST api/sesion/renovar", "POST api/sesion/cerrar", "GET api/sesion/yo", "PUT api/sesion/clave",
        "GET api/proveedores", "GET api/proveedores/{id}", "POST api/proveedores", "PUT api/proveedores/{id}",
        "DELETE api/proveedores/{id}", "POST api/proveedores/{id}/reactivar",
        "GET api/ordenes", "GET api/ordenes/{id}", "POST api/ordenes", "PUT api/ordenes/{id}",
        "POST api/ordenes/{id}/enviar", "POST api/ordenes/{id}/recibir", "POST api/ordenes/{id}/cancelar",
        "GET api/reportes/costos",
        "GET api/usuarios", "GET api/usuarios/{id}", "POST api/usuarios", "DELETE api/usuarios/{id}", "POST api/usuarios/{id}/reactivar",
    ];
    opciones.OrderActionsBy(ruta => $"{Array.IndexOf(flujo, $"{ruta.HttpMethod} {ruta.RelativePath}"):D2}");
    opciones.SwaggerDoc("v1", new()
    {
        Title = "VisagCompras API",
        Version = "v1",
        Description = (demo.Activo
            ? $"""
                > **Demostración.** Entra en `POST /api/sesion` como **administrador** (`{ModoDemo.Administrador.Correo}`) o como **comprador** (`{ModoDemo.Comprador.Correo}`), las dos con la clave `{ModoDemo.Clave}`, y compara lo que puede hacer cada una. Recibir una orden no suma al inventario real de VisagStock y los datos vuelven a empezar cada vez que la API arranca.


                """
            : "") + """
            Registra **a quién le compra mercancía VisagShop** y cuánto cuesta, para completar el inventario de [VisagStock](https://visagstock.onrender.com).

            - Para usar la API, **inicia sesión** en `POST /api/sesion` y pega el token en el botón de autenticación. El token dura 15 minutos; con el **token de renovación** pides otro en `POST /api/sesion/renovar` sin volver a escribir la clave. Cada quien puede **cambiar su clave** en `PUT /api/sesion/clave`, y eso cierra todas sus sesiones. El **administrador** puede todo; el **comprador** crea, edita y envía órdenes, pero no recibe mercancía, no cancela ni cambia proveedores.
            - El **NIT** se valida con el dígito de verificación de la DIAN (`800197268-4`).
            - Los proveedores **no se borran, se desactivan**, para no perder el historial de compras.
            - Una **orden de compra** pasa por borrador → enviada → recibida (o cancelada). Al recibirla, cada línea entra al inventario de VisagStock como un ingreso, todo en una sola transacción.
            - El **reporte de costos** compara lo que pagas con el precio de venta en VisagShop y calcula el margen.
            - Los errores llegan en español con el formato estándar `ProblemDetails`.

            Hecho por Stiven Triana · [Código en GitHub](https://github.com/stiven-triana-dev/VisagCompras)
            """,
    });
});

var app = builder.Build();

using (var alcance = app.Services.CreateScope())
{
    var db = alcance.ServiceProvider.GetRequiredService<ComprasContexto>();
    if (app.Configuration.GetValue<bool>("MIGRAR_AL_INICIAR"))
        await db.Database.MigrateAsync();
    var claves = alcance.ServiceProvider.GetRequiredService<IPasswordHasher<Usuario>>();
    var ahora = TimeProvider.System.GetUtcNow().UtcDateTime;
    if (demo.Activo)
        await DatosDeEjemplo.RestablecerAsync(db, alcance.ServiceProvider.GetRequiredService<CatalogoVisagShop>(), claves, demo, ahora);
    await PrimerAdministrador.CrearSiFaltaAsync(db, claves, app.Configuration, ahora);
}

if (app.Configuration.GetValue<bool>("DETRAS_DE_PROXY"))
    app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseStaticFiles();
app.UseSwagger();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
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
          <span class="visag-etiqueta">API <b>.NET 10</b></span>
        </header>
        """)
    .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient)
    .HideDeveloperTools()
    .AddPreferredSecuritySchemes(SeguridadPorRuta.Esquema)
    .ExpandAllTags())
    .AllowAnonymous();

app.MapGet("/", () => Results.Redirect("/docs")).ExcludeFromDescription().AllowAnonymous();
app.MapGet("/swagger", () => Results.Redirect("/docs")).ExcludeFromDescription().AllowAnonymous();
app.MapGet("/api/estado", () => Results.Ok(new { estado = "ok" }))
    .AllowAnonymous()
    .WithTags("Estado")
    .WithSummary("Ver si la API está en pie")
    .WithDescription("Responde `ok` cuando la API está corriendo. Sirve para que Render sepa que el servicio está vivo.");
app.MapControllers();

await app.RunAsync();

public partial class Program;
