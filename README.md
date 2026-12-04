# VisagCompras

[![Pruebas](https://github.com/stiven-triana-dev/VisagCompras/actions/workflows/pruebas.yml/badge.svg)](https://github.com/stiven-triana-dev/VisagCompras/actions/workflows/pruebas.yml)

API en **C# con ASP.NET Core (.NET 10)** para registrar a quién le compra mercancía mi tienda VisagShop y cuánto le cuesta. Completa a [VisagStock](https://github.com/stiven-triana-dev/VisagStock): hoy el inventario sabe cuántas unidades entran, pero no de qué proveedor ni a qué costo.

## Estado

| Etapa | Qué incluye | Estado |
| --- | --- | --- |
| 1 | Proveedores: crear, listar, buscar, editar, desactivar y reactivar | ✅ Hecha |
| 2 | Órdenes de compra (Borrador → Enviada → Recibida o Cancelada), ingreso al inventario de VisagStock y reporte de costos | ✅ Hecha |
| 3 | Inicio de sesión con JWT y roles, registro de quién hizo cada cambio, GitHub Actions y Docker | ✅ Hecha |
| 4 | Publicación en Render | Pendiente |

## Sesión y roles

- Todas las rutas piden sesión, menos `GET /api/estado` y `POST /api/sesion`. Todo queda cerrado por defecto y solo se abre lo público, así una ruta nueva nunca queda abierta por olvido.
- `POST /api/sesion` recibe correo y clave y devuelve un **token JWT** que dura 8 horas. Se envía en cada petición con el encabezado `Authorization: Bearer <token>`.
- Hay dos roles:

| Puede… | Administrador | Comprador |
| --- | --- | --- |
| Ver proveedores, órdenes y el reporte de costos | ✓ | ✓ |
| Crear, editar y enviar órdenes | ✓ | ✓ |
| Recibir y cancelar órdenes (tocan el inventario) | ✓ | |
| Crear, editar, desactivar y reactivar proveedores | ✓ | |
| Crear, desactivar y reactivar usuarios | ✓ | |

- Las claves se guardan cifradas con el `PasswordHasher` de ASP.NET Core (PBKDF2); nunca en texto plano.
- Si el correo no existe o la clave está mal, la respuesta es la misma, para no revelar qué correos están registrados.
- Máximo **5 intentos de inicio de sesión por minuto** desde la misma conexión (cuentan los buenos y los malos); el sexto recibe `429` con `Retry-After`.
- Un usuario desactivado no puede entrar, y su token deja de servir en ese momento, aunque no haya vencido.
- Sin token la API responde `401`; si el rol no alcanza, `403`. Los dos en español, y si el token venció lo dice.
- Cada orden guarda **quién la creó, la envió, la recibió o la canceló**, y el kárdex de VisagStock registra el correo de quien recibió la mercancía.
- El **primer administrador** se crea al arrancar con las variables `ADMIN_CORREO` y `ADMIN_CLAVE`, solo si todavía no hay usuarios. Los demás los crea un administrador desde la API.

## Reglas de los proveedores

- El **NIT** se escribe como `900123456-8` (con o sin puntos) y se valida el **dígito de verificación de la DIAN**. Se guarda siempre igual, así `800.197.268-4` y `800197268-4` cuentan como el mismo.
- No puede haber **dos proveedores con el mismo NIT**: la API responde `409`. La base de datos también lo impide con un índice único, por si dos personas lo guardan al mismo tiempo.
- Un proveedor **no se borra, se desactiva**, porque tiene órdenes de compra que no deben quedar huérfanas. Se puede reactivar.
- Nombre obligatorio (2 a 120 caracteres); teléfono y correo opcionales, pero si vienen deben ser válidos.
- Los errores responden en español con el formato estándar `ProblemDetails`.

## Reglas de las órdenes de compra

- Una orden pasa por **borrador → enviada → recibida**, o se **cancela** antes de recibirla. Solo un borrador se puede editar y solo una orden enviada se puede recibir.
- Cada línea lleva producto, talla, cantidad (1 a 10.000) y costo unitario. El producto y la talla se buscan en el catálogo real de VisagShop: si no existen o la talla no es de ese producto, la API responde `400` diciendo en qué línea está el error. Los productos sin tallas quedan con la talla «Única».
- La orden guarda una **copia del nombre** del producto y de la talla. Si mañana cambian el nombre en la tienda, la orden sigue mostrando lo que se compró.
- No se puede crear ni mover una orden a un proveedor desactivado (`409`), pero un proveedor desactivado conserva sus órdenes.
- **Al recibirla**, cada línea entra al inventario de VisagStock como un ingreso (`existencias` y `movimientos`), con el motivo `OC-0001 · Nombre del proveedor`. Todo pasa en **una sola transacción**: si una línea falla, no entra ninguna.
- La orden se **bloquea** (`SELECT ... FOR UPDATE`) mientras cambia de estado. Si llegan dos «recibir» a la vez, solo uno suma al inventario y el otro recibe `409`.
- Una orden recibida no se puede cancelar, porque ya sumó al inventario.
- Las reglas de los estados viven en la clase `Orden` y no en el controlador, así se prueban sin base de datos.

## Reporte de costos

`GET /api/reportes/costos` muestra, por producto, las unidades recibidas, el **último costo**, el **costo promedio ponderado** (por unidades), el precio de venta en VisagShop y el **margen** en pesos y en porcentaje. Solo cuenta órdenes recibidas, y si el producto no tiene precio en la tienda no inventa un margen: lo deja vacío.

## Rutas

| Método | Ruta | Qué hace |
| --- | --- | --- |
| POST | `/api/sesion` | Iniciar sesión y recibir el token |
| GET | `/api/sesion/yo` | Ver quién inició sesión |
| GET | `/api/proveedores?buscar=&incluirInactivos=false` | Lista y busca por nombre o NIT |
| GET | `/api/proveedores/{id}` | Ver un proveedor |
| POST | `/api/proveedores` | Crear |
| PUT | `/api/proveedores/{id}` | Editar |
| DELETE | `/api/proveedores/{id}` | Desactivar |
| POST | `/api/proveedores/{id}/reactivar` | Reactivar |
| GET | `/api/ordenes?estado=&proveedorId=` | Lista las órdenes, la más nueva primero |
| GET | `/api/ordenes/{id}` | Ver una orden con sus líneas y totales |
| POST | `/api/ordenes` | Crear una orden en borrador |
| PUT | `/api/ordenes/{id}` | Editar un borrador |
| POST | `/api/ordenes/{id}/enviar` | Enviarla al proveedor |
| POST | `/api/ordenes/{id}/recibir` | Recibir la mercancía y sumarla al inventario |
| POST | `/api/ordenes/{id}/cancelar` | Cancelarla |
| GET | `/api/reportes/costos?productoId=` | Costo y margen por producto |
| GET | `/api/usuarios` | Listar usuarios (administrador) |
| GET | `/api/usuarios/{id}` | Ver un usuario (administrador) |
| POST | `/api/usuarios` | Crear un usuario (administrador) |
| DELETE | `/api/usuarios/{id}` | Desactivar un usuario (administrador) |
| POST | `/api/usuarios/{id}/reactivar` | Reactivar un usuario (administrador) |
| GET | `/api/estado` | Saber si la API está en pie |

La documentación interactiva está en `/docs`, con los colores de VisagShop en modo claro y oscuro. Las rutas salen en el orden en que se usan (primero el proveedor, luego la orden de principio a fin y al final el reporte). Desde ahí se puede probar cada ruta y copiar el ejemplo en C#. Para las rutas protegidas, primero se inicia sesión y se pega el token en el recuadro de autenticación; cada ruta dice si es solo para el administrador.

## Tecnologías y por qué

| Tecnología | Para qué | Por qué |
| --- | --- | --- |
| .NET 10 + ASP.NET Core | La API | Es la versión con soporte largo (hasta 2028) y muchas ofertas de backend en Colombia piden .NET. |
| Controladores (`[ApiController]`) | Las rutas | Es la forma más usada en las empresas y valida la entrada sola. |
| Entity Framework Core + Npgsql | Hablar con PostgreSQL | Las tablas salen de las clases y los cambios quedan en migraciones versionadas. |
| PostgreSQL (esquema `compras`) | Los datos | Es la misma base de VisagShop y VisagStock; el esquema propio evita tocar sus tablas. |
| Npgsql directo (sin EF) | Sumar al inventario de VisagStock | Esas tablas son de otro proyecto; no quiero que mis migraciones las manejen. Uso la misma conexión de EF, así queda dentro de la misma transacción. |
| EFCore.NamingConventions | Nombres en `snake_case` | Para que las tablas se lean igual que las de mis otros proyectos (`compras.proveedores`, `creado_en`). |
| Swashbuckle | Generar el documento OpenAPI | Lee los controladores y los `[EndpointSummary]` y arma el contrato de la API. |
| Scalar | La página de documentación | Se ve más clara que la de Swagger, trae ejemplos en C# y se le pueden poner los colores de mi marca con CSS. |
| WSL 2 con Ubuntu | Correr la API y las pruebas en mi equipo | Windows bloqueaba la API con el Control inteligente de aplicaciones (Smart App Control); en Linux corre igual que en el servidor. |
| JWT Bearer (`Microsoft.AspNetCore.Authentication.JwtBearer`) | La sesión | Es lo normal para una API sin página propia: el token viaja en el encabezado y la API no guarda sesiones. VisagStock usa una cookie porque tiene su propia página web. |
| `PasswordHasher` de ASP.NET Core Identity | Cifrar las claves | Usa PBKDF2 con sal y miles de vueltas, y avisa cuando una clave guardada con un método viejo se debe volver a cifrar. Ya viene dentro de ASP.NET Core, así que no instalé nada ni usé el resto de Identity. |
| Limitador de peticiones de ASP.NET Core | Frenar a quien prueba claves | Viene incluido en .NET y deja limitar solo la ruta de inicio de sesión. |
| Docker | Empaquetar la API | Render la puede correr tal cual. La imagen se arma en dos pasos (compilar con el SDK y correr con la imagen liviana de ASP.NET) y la API corre con un usuario sin privilegios, no como `root`. |
| GitHub Actions | Pruebas automáticas | Es gratis para repositorios públicos. En cada push levanta PostgreSQL, corre todas las pruebas, construye la imagen de Docker y comprueba que el contenedor arranca, crea el primer administrador y exige sesión. |
| xUnit + WebApplicationFactory | Pruebas | Levantan la API de verdad en memoria y la prueban contra un PostgreSQL real, no contra uno simulado. |

## Correr en local

Necesitas el SDK de .NET 10 y un PostgreSQL. Yo lo corro en Ubuntu dentro de WSL 2 (`sudo apt install dotnet-sdk-10.0 postgresql`). La cadena de conexión local está en `appsettings.Development.json`; en producción se usa la variable `DATABASE_URL` (formato `postgresql://usuario:clave@host/base`).

```bash
dotnet tool restore
dotnet run --project src/VisagCompras.Api
dotnet test
```

En desarrollo la API aplica las migraciones sola al iniciar (`MIGRAR_AL_INICIAR`). Las pruebas usan otra base, que borran y vuelven a crear; se puede cambiar con la variable `CONEXION_PRUEBAS`.

Las órdenes leen el catálogo de VisagShop (`public.products`, `sizes`, `product_sizes`) y escriben en el inventario de VisagStock (`inventario.existencias`, `inventario.movimientos`), así que en la misma base tienen que estar las tablas de los dos proyectos. Para probar con datos reales cargo la estructura y los datos de VisagShop y la migración `001_inventario.sql` de VisagStock.

Variables de entorno (ninguna clave está escrita en el código):

| Variable | Para qué |
| --- | --- |
| `DATABASE_URL` | La base en producción (`postgresql://usuario:clave@host/base`). |
| `JWT_CLAVE` | La clave con la que se firman los tokens, de al menos 32 caracteres. En producción la API no arranca sin ella; en desarrollo, si falta, inventa una cada vez que arranca. |
| `ADMIN_CORREO`, `ADMIN_CLAVE`, `ADMIN_NOMBRE` | El primer administrador. Solo se usan si no hay usuarios. La clave debe tener al menos 10 caracteres. |
| `MIGRAR_AL_INICIAR` | Aplicar las migraciones al arrancar. |
| `PORT` | El puerto en el que escucha (Render lo pone solo). |
| `DETRAS_DE_PROXY` | Ponerla en `true` cuando la API está detrás del proxy de Render, para que el límite de intentos use la IP real de cada persona y no la del proxy. |

### Con Docker

```bash
docker build -t visagcompras .
docker run -p 8080:8080 -e DATABASE_URL=... -e JWT_CLAVE=... -e ADMIN_CORREO=... -e ADMIN_CLAVE=... -e MIGRAR_AL_INICIAR=true visagcompras
```

No tengo Docker en mi equipo, así que la imagen la construye y la prueba GitHub Actions en cada push.

### Usuario con permisos mínimos

`scripts/permisos.sql` crea el usuario `visagcompras_app`, dueño solo del esquema `compras`. En el resto de la base solo puede leer el catálogo, sumar existencias y agregar movimientos; no puede cambiar precios, borrar movimientos ni leer los usuarios de la tienda. La clave se pasa al correrlo, no está en el archivo:

```bash
psql -d mi_base -v clave='...' -v base=mi_base -f scripts/permisos.sql
```

## Pruebas

111 pruebas con xUnit, que también corren en GitHub Actions en cada push:

- **Dígito de verificación del NIT** con NIT reales (DIAN, Bancolombia) y NIT mal escritos.
- **Conversión de la URL de Neon** a la cadena de conexión de Npgsql.
- **La API de punta a punta**: crear, NIT repetido, datos inválidos, 404, editar, quitarle el NIT a otro proveedor, desactivar y reactivar, búsqueda y orden.
- **Diez solicitudes a la vez con el mismo NIT**: solo una se guarda y las demás reciben `409`, ninguna `500`.
- **Errores en español** también cuando el JSON llega mal escrito, la ruta no existe o el método no se acepta.
- **La clase `Orden`**: qué cambios de estado se permiten y cuáles no, sin base de datos.
- **Las órdenes de punta a punta**: totales, copia del nombre, validación de cada línea, líneas repetidas, proveedor desactivado, editar, enviar, recibir, cancelar y filtros.
- **El ingreso al inventario**: al recibir, las existencias y el kárdex de VisagStock quedan con el motivo y el stock resultante correctos.
- **Cinco «recibir» a la vez sobre la misma orden**: solo uno suma al inventario. Quité el bloqueo a propósito para ver la prueba fallar y la volví a poner.
- **Todo o nada**: si un producto ya no existe en la tienda, la orden no se recibe y no entra ninguna línea.
- **El reporte de costos**: costo promedio, último costo, margen, que solo cuente lo recibido y que no invente margen sin precio.
- **La sesión**: entrar, ver quién soy, clave mala y correo inexistente con la misma respuesta, token falso, token vencido, usuario desactivado y el `429` al sexto intento (y que otra conexión sí puede entrar).
- **Los roles**: el comprador crea y envía, pero recibe `403` en las nueve rutas del administrador sin que cambie nada; quién hizo cada paso queda en la orden y en el kárdex.
- **Ninguna ruta queda abierta**: una prueba lee el documento OpenAPI y llama cada ruta sin token; todas deben responder `401`, menos el estado y el inicio de sesión.
- **Los usuarios**: crear, correo repetido aunque cambien las mayúsculas, validaciones, la clave guardada cifrada, no desactivarse a sí mismo, reactivar y el primer administrador.
- **La clave de los tokens**: en producción no arranca sin ella ni con una corta.
- **La documentación**: marca los campos obligatorios y sus límites, las rutas salen en orden, los ejemplos de proveedor y de orden se pueden enviar tal cual, y cada ruta protegida documenta el `401` (y el `403` si es solo del administrador).

Para comprobar que las pruebas de seguridad sirven, quité a propósito la regla que exige sesión y el permiso de «recibir», y fallaron justo las tres pruebas que debían fallar.

Las pruebas crean las tablas de VisagStock con **una copia exacta de su migración real** (`Esquemas/visagstock_001_inventario.sql`), no con tablas inventadas, para que un cambio de columnas allá se note acá.

## Lo que aprendí

1. **Validar en dos lugares a propósito.** La API revisa si el NIT ya existe para responder un error claro, pero la regla de verdad es el índice único de la base: si dos solicitudes llegan a la vez, la base es la que no deja pasar la segunda, y la API la convierte en `409`.
2. **Las reglas del dominio también se prueban.** El dígito de verificación de la DIAN es un cálculo con pesos (3, 7, 13, 17…) y módulo 11; lo comprobé con NIT reales antes de confiar en él.
3. **Desactivar en vez de borrar** cuando un dato va a tener historia (las compras).
4. **Probar contra la base real.** Una base simulada en memoria no habría detectado el `ILIKE` de PostgreSQL ni el índice único.
5. **Separar el contrato de la página que lo muestra.** Swashbuckle arma el documento OpenAPI y Scalar solo lo dibuja; por eso pude cambiar la página sin tocar ni una ruta.
6. **Trabajar en Linux desde Windows.** Con WSL 2 corro la API y PostgreSQL en Ubuntu, que es donde corren los servidores de verdad.
7. **Una transacción y un bloqueo para lo que no se puede repetir.** Recibir una orden toca varias tablas; si se hace a medias o dos veces, el inventario queda mal. Con la transacción y el `FOR UPDATE` sobre la orden, lo comprobé con cinco peticiones a la vez.
8. **Guardar una copia de lo que puede cambiar.** El nombre del producto se copia en la línea porque una orden es un documento del pasado.
9. **Poner las reglas en el dominio.** La clase `Orden` decide qué cambios se permiten; el controlador solo carga, llama y guarda.
10. **Probar con los datos reales, no solo con los de prueba.** Al correr la API contra el catálogo real de 108 productos encontré que mi ejemplo estaba mal (ver problemas).
11. **Dar solo los permisos necesarios.** El usuario de la API no puede tocar lo que no le corresponde, y lo comprobé intentándolo.
12. **Cerrar todo y abrir solo lo público.** Con la política por defecto de ASP.NET Core, una ruta nueva nace protegida. Una prueba recorre el documento OpenAPI para que eso no dependa de mi memoria.
13. **No darle pistas a quien prueba claves.** El mismo mensaje para correo inexistente y clave mala, el mismo trabajo de cifrado en los dos casos, y un límite de intentos por conexión.
14. **Que una prueba pase no basta.** Rompí a propósito las reglas de seguridad para ver fallar las pruebas. Y la prueba manual me enseñó que, después de hacer eso, hay que compilar desde cero (ver problemas).
15. **Empaquetar para el servidor desde el principio.** Con Docker y GitHub Actions, lo que corre en las pruebas es lo mismo que va a correr en Render.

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
| El ejemplo de la documentación pedía la gorra `p001` sin talla, y en la base real respondía `400`. | En el catálogo real esa gorra tiene la talla «Ajustable»; mis datos de prueba la tenían sin talla. | Corregir el ejemplo y los datos de prueba con la talla real, y agregar un producto sin tallas para probar la talla «Única». |
| En la documentación las rutas salían por método (todos los GET, luego los POST) y no en el orden en que se usan. | Scalar y Swashbuckle ordenan por su cuenta. | Una lista con el orden del flujo en `OrderActionsBy`, quitar el orden por método de Scalar y una prueba que revisa ese orden. |
| En la prueba manual, sin token la API respondía `200` y el comprador pudo recibir una orden, aunque todas las pruebas pasaban. | Para comprobar las pruebas había quitado la seguridad en la copia de Ubuntu y compilado. Al devolver los archivos buenos, quedaron con una fecha más vieja que esa compilación, y `dotnet run` creyó que no había nada que recompilar. | Borrar la copia de Ubuntu y compilar desde cero en cada corrida. Rehíce la base de prueba, repetí todo y ya respondía `401` y `403`. |
| La documentación no mostraba que una ruta podía responder `401` o `403`. | Esas respuestas las da ASP.NET Core antes de llegar al controlador, así que no salen de los `[ProducesResponseType]`. | El filtro `SeguridadPorRuta` las agrega a cada ruta protegida, junto con «Solo para el rol administrador», y una prueba lo revisa. |
| Al revisar todo antes de subir la etapa 3, vi que un nombre como `"  a  "` pasaba la regla de 2 caracteres y se guardaba como `"a"`. Venía desde la etapa 1. | La regla mide el texto antes de quitarle los espacios, y los espacios se quitan después, al guardar. | Una validación en `ProveedorEntrada` y `UsuarioEntrada` que mide el nombre ya sin espacios, con una prueba para cada uno. |
| Al compilar en modo Release salía el aviso `NU1510` sobre `Microsoft.Extensions.Identity.Core`. | En .NET 10 ese paquete ya viene dentro de ASP.NET Core, así que instalarlo aparte sobraba. | Quitarlo del proyecto. La compilación quedó sin avisos y las pruebas siguen pasando. |

## Lo que falta

- Etapa 4: publicarla en Render con la base en Neon y el usuario de `permisos.sql`.
- Cambiar la propia clave y recuperarla por correo.
- Tokens de renovación, para no tener que volver a entrar cada 8 horas.
- Recibir una orden en partes.
