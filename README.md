# VisagCompras

API en **C# con ASP.NET Core (.NET 10)** para registrar a quién le compra mercancía mi tienda VisagShop y cuánto le cuesta. Completa a [VisagStock](https://github.com/stiven-triana-dev/VisagStock): hoy el inventario sabe cuántas unidades entran, pero no de qué proveedor ni a qué costo.

## Estado

| Etapa | Qué incluye | Estado |
| --- | --- | --- |
| 1 | Proveedores: crear, listar, buscar, editar, desactivar y reactivar | ✅ Hecha |
| 2 | Órdenes de compra (Borrador → Enviada → Recibida) y su ingreso al inventario | Pendiente |
| 3 | Inicio de sesión con JWT, GitHub Actions y Docker | Pendiente |
| 4 | Publicación en Render | Pendiente |

## Reglas de los proveedores

- El **NIT** se escribe como `900123456-8` (con o sin puntos) y se valida el **dígito de verificación de la DIAN**. Se guarda siempre igual, así `800.197.268-4` y `800197268-4` cuentan como el mismo.
- No puede haber **dos proveedores con el mismo NIT**: la API responde `409`. La base de datos también lo impide con un índice único, por si dos personas lo guardan al mismo tiempo.
- Un proveedor **no se borra, se desactiva**, porque más adelante tendrá órdenes de compra que no deben quedar huérfanas. Se puede reactivar.
- Nombre obligatorio (2 a 120 caracteres); teléfono y correo opcionales, pero si vienen deben ser válidos.
- Los errores responden en español con el formato estándar `ProblemDetails`.

## Rutas

| Método | Ruta | Qué hace |
| --- | --- | --- |
| GET | `/api/proveedores?buscar=&incluirInactivos=false` | Lista y busca por nombre o NIT |
| GET | `/api/proveedores/{id}` | Ver un proveedor |
| POST | `/api/proveedores` | Crear |
| PUT | `/api/proveedores/{id}` | Editar |
| DELETE | `/api/proveedores/{id}` | Desactivar |
| POST | `/api/proveedores/{id}/reactivar` | Reactivar |
| GET | `/api/estado` | Saber si la API está en pie |

La documentación interactiva está en `/docs`, con los colores de VisagShop en modo claro y oscuro. Desde ahí se puede probar cada ruta y copiar el ejemplo en C#.

## Tecnologías y por qué

| Tecnología | Para qué | Por qué |
| --- | --- | --- |
| .NET 10 + ASP.NET Core | La API | Es la versión con soporte largo (hasta 2028) y muchas ofertas de backend en Colombia piden .NET. |
| Controladores (`[ApiController]`) | Las rutas | Es la forma más usada en las empresas y valida la entrada sola. |
| Entity Framework Core + Npgsql | Hablar con PostgreSQL | Las tablas salen de las clases y los cambios quedan en migraciones versionadas. |
| PostgreSQL (esquema `compras`) | Los datos | Es la misma base de VisagShop y VisagStock; el esquema propio evita tocar sus tablas. |
| EFCore.NamingConventions | Nombres en `snake_case` | Para que las tablas se lean igual que las de mis otros proyectos (`compras.proveedores`, `creado_en`). |
| Swashbuckle | Generar el documento OpenAPI | Lee los controladores y los `[EndpointSummary]` y arma el contrato de la API. |
| Scalar | La página de documentación | Se ve más clara que la de Swagger, trae ejemplos en C# y se le pueden poner los colores de mi marca con CSS. |
| WSL 2 con Ubuntu | Correr la API y las pruebas en mi equipo | Windows bloqueaba la API con el Control inteligente de aplicaciones (Smart App Control); en Linux corre igual que en el servidor. |
| xUnit + WebApplicationFactory | Pruebas | Levantan la API de verdad en memoria y la prueban contra un PostgreSQL real, no contra uno simulado. |

## Correr en local

Necesitas el SDK de .NET 10 y un PostgreSQL. Yo lo corro en Ubuntu dentro de WSL 2 (`sudo apt install dotnet-sdk-10.0 postgresql`). La cadena de conexión local está en `appsettings.Development.json`; en producción se usa la variable `DATABASE_URL` (formato `postgresql://usuario:clave@host/base`).

```bash
dotnet tool restore
dotnet run --project src/VisagCompras.Api
dotnet test
```

En desarrollo la API aplica las migraciones sola al iniciar (`MIGRAR_AL_INICIAR`). Las pruebas usan otra base, que borran y vuelven a crear; se puede cambiar con la variable `CONEXION_PRUEBAS`.

## Pruebas

38 pruebas con xUnit:

- **Dígito de verificación del NIT** con NIT reales (DIAN, Bancolombia) y NIT mal escritos.
- **Conversión de la URL de Neon** a la cadena de conexión de Npgsql.
- **La API de punta a punta**: crear, NIT repetido, datos inválidos, 404, editar, quitarle el NIT a otro proveedor, desactivar y reactivar, búsqueda y orden.
- **Diez solicitudes a la vez con el mismo NIT**: solo una se guarda y las demás reciben `409`, ninguna `500`.
- **Errores en español** también cuando el JSON llega mal escrito, la ruta no existe o el método no se acepta.
- **La documentación**: marca los campos obligatorios y sus límites, y su ejemplo se puede enviar tal cual y crea el proveedor.

## Lo que aprendí

1. **Validar en dos lugares a propósito.** La API revisa si el NIT ya existe para responder un error claro, pero la regla de verdad es el índice único de la base: si dos solicitudes llegan a la vez, la base es la que no deja pasar la segunda, y la API la convierte en `409`.
2. **Las reglas del dominio también se prueban.** El dígito de verificación de la DIAN es un cálculo con pesos (3, 7, 13, 17…) y módulo 11; lo comprobé con NIT reales antes de confiar en él.
3. **Desactivar en vez de borrar** cuando un dato va a tener historia (las compras).
4. **Probar contra la base real.** Una base simulada en memoria no habría detectado el `ILIKE` de PostgreSQL ni el índice único.
5. **Separar el contrato de la página que lo muestra.** Swashbuckle arma el documento OpenAPI y Scalar solo lo dibuja; por eso pude cambiar la página sin tocar ni una ruta.
6. **Trabajar en Linux desde Windows.** Con WSL 2 corro la API y PostgreSQL en Ubuntu, que es donde corren los servidores de verdad.

## Problemas que tuve y cómo los resolví

| Problema | Por qué pasaba | Cómo lo resolví |
| --- | --- | --- |
| Al instalar los paquetes salía «no es compatible con net10.0». | La última versión de EF Core, Npgsql y otros ya es para .NET 11. | Fijar las versiones 10.x, que son las de .NET 10. |
| Swashbuckle chocaba con `Microsoft.AspNetCore.OpenApi`. | Cada uno pedía una versión distinta de `Microsoft.OpenApi`. | Dejar solo Swashbuckle 10 para generar el documento. |
| Toda petición con datos respondía `500`. | Puse las validaciones en las propiedades del `record` (`[property: Required]`) y ASP.NET Core no lo permite en records. | Ponerlas en los parámetros del `record`. |
| Los errores de validación salían en inglés. | El título viene así por defecto. | Cambiarlo en `CustomizeProblemDetails`; una prueba lo comprueba. |
| `dotnet test` no compilaba. | La API seguía corriendo y Windows bloqueaba su `.exe`. | Detener la API antes de correr las pruebas. |
| Después de cambiar la documentación, ni la API ni las pruebas arrancaban: `FileLoadException 0x800711C7`. | El Control inteligente de aplicaciones (Smart App Control) de Windows bloquea los `.dll` nuevos que no están firmados. | Instalar WSL 2 con Ubuntu y correr ahí .NET y PostgreSQL, sin apagar esa protección de Windows. |
| Al compilar en Ubuntu salieron dos avisos de métodos obsoletos de Scalar. | `WithDefaultFonts` ya no hace nada y `WithDefaultOpenAllTags` cambió de nombre. | Quitar el primero y usar `ExpandAllTags()`. |
| Al revisar la API a mano, un JSON mal escrito respondía en inglés y mostraba el nombre interno de una clase (`VisagCompras.Api.Proveedores.ProveedorEntrada`); las rutas que no existen decían «Not Found». | ASP.NET Core arma esos mensajes por defecto y mis pruebas solo enviaban JSON bien formado. | Escribir primero las pruebas que fallaban y luego, en `CustomizeProblemDetails`, cambiar esos errores por un mensaje en español sin detalles del código. |
| En la documentación todos los campos salían opcionales y el ejemplo venía con `null`, así que «Test Request» siempre respondía `400`. | Swashbuckle no lee las validaciones puestas en los parámetros de un `record`. | Un filtro (`ReglasDeRecords`) que copia esas reglas al documento y otro (`EjemploProveedor`) con un ejemplo válido; una prueba envía ese ejemplo y espera `201`. |
| La X para cerrar la ventana de pruebas de Scalar quedaba encima de la etiqueta «API · .NET 10». | Scalar pone esa X en la esquina, justo donde estaba mi barra. | Dejar espacio a la derecha de la barra en `tema.css`. |
| En modo oscuro desaparecía el título «Proveedores» del menú y la etiqueta POST del elemento activo casi no se veía. | Scalar usa el mismo color para el grupo abierto y para el elemento activo; yo lo había puesto oscuro para que se leyera sobre el verde lima. | Darle en `tema.css` un color claro al grupo abierto en modo oscuro y uno oscuro a la etiqueta del elemento activo. Lo revisé en los dos modos. |
| Al arrancar con una base vacía, el registro mostraba `fail: Failed executing DbCommand` sobre `__historial_migraciones`. | Entity Framework busca primero esa tabla para saber qué migraciones faltan, y en una base nueva todavía no existe. | No es un error: justo después crea la tabla y aplica la migración. Lo comprobé borrando la base y revisando que quedaran las tablas y el índice único del NIT. |
