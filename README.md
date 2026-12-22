# VisagCompras

[![Pruebas](https://github.com/stiven-triana-dev/VisagCompras/actions/workflows/pruebas.yml/badge.svg)](https://github.com/stiven-triana-dev/VisagCompras/actions/workflows/pruebas.yml)
![Cobertura 99 %](https://img.shields.io/badge/cobertura-99%25-brightgreen)

Mi tienda VisagShop le compra mercancía a varios proveedores. En [VisagStock](https://github.com/stiven-triana-dev/VisagStock) ya llevaba el inventario, pero solo sabía cuántas unidades entraban, no a quién se las compré ni cuánto me costaron. VisagCompras es la API que llena ese hueco: guarda los proveedores, las órdenes de compra y el costo de cada producto. La hice en **C# con ASP.NET Core (.NET 10)**.

**Está en línea:** [visagcompras.onrender.com](https://visagcompras.onrender.com). Puedes probarla con las cuentas de [la demostración](#la-demostración). Como usa el plan gratis de Render, la primera visita puede tardar un rato mientras la API despierta.

## Cómo funciona

### Quién puede hacer qué

Para usar la API hay que iniciar sesión en `POST /api/sesion` con correo y clave. La respuesta trae dos tokens: un **token de acceso** (JWT) que dura 15 minutos y se manda en cada petición con el encabezado `Authorization: Bearer <token>`, y un **token de renovación** que dura 7 días y sirve para pedir otro token de acceso en `POST /api/sesion/renovar` sin volver a escribir la clave. Las únicas rutas que no piden token son `GET /api/estado` y las de entrar, renovar y cerrar sesión. Preferí cerrar todo por defecto y abrir solo lo público, así una ruta nueva nunca queda abierta por olvido.

Hay dos roles. El comprador se encarga de las órdenes del día a día; lo que toca el inventario, los proveedores o los usuarios queda para el administrador:

| Puede… | Administrador | Comprador |
| --- | --- | --- |
| Ver proveedores, órdenes y el reporte de costos | ✓ | ✓ |
| Crear, editar y enviar órdenes | ✓ | ✓ |
| Recibir y cancelar órdenes (tocan el inventario) | ✓ | |
| Crear, editar, desactivar y reactivar proveedores | ✓ | |
| Crear, desactivar y reactivar usuarios | ✓ | |
| Cambiar su propia clave | ✓ | ✓ |

En el inicio de sesión cuidé varias cosas:

- Las claves se guardan cifradas, nunca en texto plano.
- Si el correo no existe o la clave está mal, la respuesta es la misma, para no revelar qué correos están registrados.
- Desde una misma conexión se permiten **5 intentos por minuto** (cuentan los buenos y los malos) y **30 por hora**. El siguiente recibe `429` con `Retry-After`. En IPv6 cuenta toda la red de la persona, no cada dirección.
- Crear, cambiar y borrar tiene un tope de **60 peticiones por minuto** desde una misma conexión. Consultar no tiene tope.
- Si desactivo a un usuario, ya no puede entrar, su token deja de servir en ese momento aunque no haya vencido y sus sesiones se cierran.
- Cada token de renovación sirve **una sola vez**: al usarlo llega un par nuevo. Si alguien presenta uno que ya se usó, se cierra toda esa sesión, porque significa que alguien lo copió. En la base solo guardo su huella SHA-256, nunca el token.
- Cada quien puede **cambiar su clave** en `PUT /api/sesion/clave`, escribiendo antes la actual (5 intentos por minuto). Al cambiarla se cierran todas sus sesiones, también los tokens de acceso que ya tenía, y la respuesta trae una sesión nueva para seguir trabajando.
- Sin token la API responde `401`, y si el rol no alcanza, `403`. Los dos mensajes están en español, y si el token venció, lo dice.

Cada orden guarda **quién la creó, la envió, la recibió o la canceló**, y en el kárdex de VisagStock queda el correo de quien recibió la mercancía. El primer administrador se crea solo al arrancar, con las variables `ADMIN_CORREO` y `ADMIN_CLAVE`, si todavía no hay usuarios; a los demás los crea un administrador desde la API.

### Proveedores

El NIT se puede escribir con o sin puntos (`800.197.268-4` o `800197268-4`) y la API revisa el **dígito de verificación de la DIAN**. Siempre lo guardo igual, así esas dos formas cuentan como el mismo NIT. No puede haber dos proveedores con el mismo NIT: la API responde `409`, y por si dos personas lo guardan al mismo tiempo, la base también lo impide con un índice único.

Un proveedor **no se borra, se desactiva**, porque tiene órdenes de compra que no deben quedar huérfanas; después se puede reactivar. El nombre es obligatorio (de 2 a 120 caracteres) y el teléfono y el correo son opcionales, pero si vienen tienen que ser válidos.

### Órdenes de compra

Una orden empieza en **borrador**, se **envía** al proveedor y se **recibe** cuando llega la mercancía; también se puede **cancelar** antes de recibirla completa. Solo un borrador se puede editar, solo una orden enviada (o recibida en parte) se puede recibir, y una orden recibida completa ya no se cancela, porque ya sumó al inventario. Estas reglas viven en la clase `Orden` y no en el controlador, así las pruebo sin base de datos.

Cada línea lleva producto, talla, cantidad (de 1 a 10.000) y costo unitario. El producto y la talla los busco en el catálogo real de VisagShop; si no existen o la talla no es de ese producto, la API responde `400` y dice en qué línea está el error. Los productos sin tallas quedan con la talla «Única».

La orden guarda una **copia del nombre** del producto y de la talla: si mañana cambian el nombre en la tienda, la orden sigue mostrando lo que se compró. Tampoco se puede crear ni mover una orden a un proveedor desactivado (`409`), aunque ese proveedor conserva las órdenes que ya tenía.

El proveedor no siempre manda todo junto, así que una orden se puede **recibir en partes**. Si llegaron 8 de 12 pares, envío `{ "lineas": [{ "lineaId": 1, "cantidad": 8 }] }` y la orden queda **parcial**, con lo recibido y lo pendiente de cada línea y el historial de cada entrega (cuándo, quién y cuánto). Cuando llega lo último pasa a **recibida**. Si `recibir` va sin cuerpo, recibe todo lo que falta, como antes. No se puede recibir más de lo que falta, ni una línea de otra orden, ni la misma línea dos veces en una entrega (`409`). Si cancelo una orden parcial es porque el resto no va a llegar: lo que ya entró se queda en el inventario y en el reporte de costos.

Al **recibir**, cada línea que llegó entra al inventario de VisagStock como un ingreso por la cantidad de esa entrega, con el motivo `OC-0001 · entrega 1 · Nombre del proveedor`. Todo pasa en **una sola transacción**: si una línea falla, no entra ninguna. Mientras la orden cambia de estado la bloqueo (`SELECT ... FOR UPDATE`), así que si llegan dos «recibir» al mismo tiempo, solo uno suma al inventario y el otro recibe `409`.

### Reporte de costos

`GET /api/reportes/costos` me dice, por producto, cuántas unidades he recibido, el **último costo**, el **costo promedio** (ponderado por unidades), el precio de venta en VisagShop y el **margen** en pesos y en porcentaje. Solo cuenta las unidades que de verdad llegaron, también en entregas parciales, y si el producto no tiene precio en la tienda, no invento un margen: lo dejo vacío.

Todos los errores llegan en español con el formato estándar `ProblemDetails`.

### La demostración

Quería que cualquiera pudiera probar la API y ver la diferencia entre los roles, así que con `DEMO_ACTIVO=true` la API se vuelve una demostración con tres niveles:

| Puede… | Sin cuenta | Comprador de prueba | Administrador de prueba |
| --- | --- | --- | --- |
| Ver la documentación y el estado | ✓ | ✓ | ✓ |
| Ver proveedores, órdenes y el reporte de costos | `401` | ✓ | ✓ |
| Crear, editar y enviar órdenes | `401` | ✓ | ✓ |
| Recibir y cancelar órdenes | `401` | `403` | ✓ |
| Manejar proveedores y usuarios | `401` | `403` | ✓ |

Las cuentas son `admin@demo.test` y `comprador@demo.test`, las dos con la clave `Demo-VisagCompras-2026`. Como una cuenta de administrador pública puede hacer de todo, le puse tres cuidados:

- **El inventario real no se toca.** Al recibir una orden (completa o en partes), la entrega queda registrada y cuenta en el reporte de costos, pero no suma al inventario de VisagStock, y la respuesta lo avisa. El catálogo y los precios sí se leen de VisagShop de verdad.
- **Las cuentas importantes están protegidas.** Nadie puede desactivar las cuentas de prueba ni la mía.
- **Los datos vuelven a empezar.** Cada vez que la API arranca, borra lo que dejaron los visitantes y carga tres proveedores y cinco órdenes de ejemplo (una en cada estado, incluida una recibida en parte) con productos reales del catálogo.

## Rutas

| Método | Ruta | Qué hace |
| --- | --- | --- |
| POST | `/api/sesion` | Iniciar sesión y recibir los tokens |
| POST | `/api/sesion/renovar` | Cambiar el token de renovación por un par nuevo |
| POST | `/api/sesion/cerrar` | Cerrar la sesión |
| GET | `/api/sesion/yo` | Ver quién inició sesión |
| PUT | `/api/sesion/clave` | Cambiar mi clave |
| GET | `/api/proveedores?buscar=&incluirInactivos=false` | Listar y buscar por nombre o NIT |
| GET | `/api/proveedores/{id}` | Ver un proveedor |
| POST | `/api/proveedores` | Crear un proveedor |
| PUT | `/api/proveedores/{id}` | Editarlo |
| DELETE | `/api/proveedores/{id}` | Desactivarlo |
| POST | `/api/proveedores/{id}/reactivar` | Reactivarlo |
| GET | `/api/ordenes?estado=&proveedorId=` | Listar las órdenes, la más nueva primero |
| GET | `/api/ordenes/{id}` | Ver una orden con sus líneas, lo recibido, lo pendiente y sus entregas |
| POST | `/api/ordenes` | Crear una orden en borrador |
| PUT | `/api/ordenes/{id}` | Editar un borrador |
| POST | `/api/ordenes/{id}/enviar` | Enviarla al proveedor |
| POST | `/api/ordenes/{id}/recibir` | Recibir todo o una parte y sumarlo al inventario |
| POST | `/api/ordenes/{id}/cancelar` | Cancelarla |
| GET | `/api/reportes/costos?productoId=` | Costo y margen por producto |
| GET | `/api/usuarios` | Listar usuarios (administrador) |
| GET | `/api/usuarios/{id}` | Ver un usuario (administrador) |
| POST | `/api/usuarios` | Crear un usuario (administrador) |
| DELETE | `/api/usuarios/{id}` | Desactivar un usuario (administrador) |
| POST | `/api/usuarios/{id}/reactivar` | Reactivar un usuario (administrador) |
| GET | `/api/estado` | Saber si la API está en pie |

La documentación interactiva está en `/docs`, con los colores de VisagShop en modo claro y oscuro. Ordené las rutas en el orden en que se usan: primero el proveedor, luego la orden de principio a fin y después el reporte. Desde ahí se puede probar cada ruta y copiar el ejemplo en C#. Para las rutas protegidas, primero inicias sesión y pegas el token en el recuadro de autenticación; cada ruta avisa si es solo para el administrador.

## Arquitectura

```mermaid
flowchart LR
    C["Cliente de la API<br/>Scalar en /docs, Postman"] -->|JWT en el encabezado| A["ASP.NET Core .NET 10<br/>controladores, roles, límite de intentos"]
    A -->|Entity Framework Core| CO[("esquema compras<br/>proveedores, órdenes, usuarios")]
    A -->|Npgsql directo, misma transacción| VS[("esquema inventario<br/>tablas de VisagStock")]
    subgraph Neon["PostgreSQL en Neon"]
        CO
        VS
    end
    GH["GitHub Actions<br/>183 pruebas, cobertura y Docker"] -.-> R["Render<br/>contenedor Docker"]
    R -.-> A
```

## Tecnologías y por qué las elegí

**La API.** La hice en **.NET 10 con ASP.NET Core** porque es la versión con soporte largo (hasta 2028) y porque muchas ofertas de backend en Colombia piden .NET. Las rutas están en **controladores** (`[ApiController]`), que es la forma más usada en las empresas y además validan la entrada solos.

**La base de datos.** Uso **PostgreSQL**, la misma base de VisagShop y VisagStock, pero con un esquema propio (`compras`) para no tocar sus tablas. Le hablo con **Entity Framework Core y Npgsql**: las tablas salen de mis clases y cada cambio queda guardado en una migración. Con **EFCore.NamingConventions** los nombres quedan en `snake_case` (`compras.proveedores`, `creado_en`), igual que en mis otros proyectos.

Para sumar al inventario de VisagStock no uso Entity Framework sino **Npgsql directo**. Esas tablas son de otro proyecto y no quiero que mis migraciones las manejen, pero uso la misma conexión, así que todo queda dentro de la misma transacción.

**La seguridad.** La sesión es un **token JWT** que viaja en el encabezado de cada petición. Es lo normal en una API que no tiene página propia, y así la API no tiene que guardar sesiones. En VisagStock usé una cookie porque ese proyecto sí tiene su página web.

Las claves las cifro con el **`PasswordHasher`** que ya trae ASP.NET Core. Usa PBKDF2 con sal y miles de vueltas, y me avisa cuando una clave guardada con un método viejo se debe volver a cifrar. No tuve que instalar nada ni usar el resto de Identity. Para frenar a quien intenta adivinar claves uso el **limitador de peticiones** que viene en .NET, puesto solo en la ruta de inicio de sesión.

**La documentación.** **Swashbuckle** lee los controladores y arma el documento OpenAPI, y **Scalar** lo muestra en `/docs`. Elegí Scalar porque se ve más claro que Swagger, trae ejemplos en C# y le pude poner los colores de VisagShop con CSS.

**Las pruebas.** Las escribí con **xUnit y WebApplicationFactory**, que levantan la API de verdad en memoria y la prueban contra un PostgreSQL real, no contra uno simulado. **GitHub Actions**, que es gratis en repositorios públicos, las corre en cada push. La cobertura la mide **coverlet**, que ya viene con la plantilla de pruebas de .NET.

**El despliegue.** Empaqueté la API con **Docker** para que Render la pueda correr tal cual. La imagen se arma en dos pasos: primero se compila con el SDK y después se copia a la imagen liviana de ASP.NET, donde la API corre con un usuario sin privilegios, no como `root`. GitHub Actions construye esa imagen en cada push y revisa que el contenedor arranque, cree el primer administrador y pida sesión.

**Mi equipo.** Trabajo en **WSL 2 con Ubuntu** porque Windows bloqueaba la API con el Control inteligente de aplicaciones (Smart App Control). Además, en Linux corre igual que en el servidor.

## Cómo correrla

Necesitas el SDK de .NET 10 y PostgreSQL. Yo los tengo en Ubuntu dentro de WSL 2 (`sudo apt install dotnet-sdk-10.0 postgresql`). La conexión local está en `appsettings.Development.json`.

```bash
dotnet tool restore
dotnet run --project src/VisagCompras.Api
dotnet test
```

En desarrollo la API aplica las migraciones sola al arrancar (`MIGRAR_AL_INICIAR`). Las pruebas usan otra base, que borran y vuelven a crear; se puede cambiar con la variable `CONEXION_PRUEBAS`.

Como las órdenes leen el catálogo de VisagShop (`public.products`, `sizes`, `product_sizes`) y escriben en el inventario de VisagStock (`inventario.existencias`, `inventario.movimientos`), las tablas de los dos proyectos tienen que estar en la misma base. Para probar con datos reales cargo la estructura y los datos de VisagShop y la migración `001_inventario.sql` de VisagStock.

Ninguna clave está escrita en el código; todo se configura con variables de entorno:

- `DATABASE_URL`: la base en producción, con el formato `postgresql://usuario:clave@host/base`.
- `JWT_CLAVE`: la clave con la que se firman los tokens, de al menos 32 caracteres. En producción la API no arranca sin ella; en desarrollo, si falta, inventa una cada vez que arranca.
- `ADMIN_CORREO`, `ADMIN_CLAVE` y `ADMIN_NOMBRE`: el primer administrador. Solo se usan si no hay usuarios, y la clave debe tener al menos 10 caracteres.
- `MIGRAR_AL_INICIAR`: aplicar las migraciones al arrancar.
- `PORT`: el puerto en el que escucha; Render lo pone solo.
- `DEMO_ACTIVO`: convertir la API en la demostración de arriba. Ojo: al arrancar borra los proveedores y las órdenes.
- `DETRAS_DE_PROXY`: ponerla en `true` cuando la API está detrás del proxy de Render, para que el límite de intentos use la IP real de cada persona y no la del proxy.
- `ENCABEZADO_IP_CLIENTE`: de qué cabecera sale esa IP real. En Render es `CF-Connecting-IP`, porque delante está Cloudflare; si no se pone, se usa `X-Forwarded-For`.
- `INTENTOS_POR_HORA` y `ESCRITURAS_POR_MINUTO`: opcionales, para cambiar los topes de 30 y 60.

### Con Docker

```bash
docker build -t visagcompras .
docker run -p 8080:8080 -e DATABASE_URL=... -e JWT_CLAVE=... -e ADMIN_CORREO=... -e ADMIN_CLAVE=... -e MIGRAR_AL_INICIAR=true visagcompras
```

No tengo Docker en mi equipo, así que la imagen la construye y la prueba GitHub Actions en cada push.

### En Render

`render.yaml` le dice a Render cómo armar el servicio: con Docker, en el plan gratis y revisando `/api/estado`. Render inventa la `JWT_CLAVE` por su cuenta, y la dirección de la base y la cuenta del administrador las escribo yo en Render, nunca en el repositorio.

### Un usuario de base de datos con lo justo

`scripts/permisos.sql` crea el usuario `visagcompras_app`, dueño solo del esquema `compras`. En el resto de la base solo puede leer el catálogo, sumar existencias y agregar movimientos: no puede cambiar precios, borrar movimientos ni leer los usuarios de la tienda. Lo puede correr el dueño de la base aunque no sea superusuario, como pasa en Neon. La clave no está en el archivo; se pasa al correrlo:

```bash
psql -d mi_base -v clave='...' -v base=mi_base -f scripts/permisos.sql
```

## Pruebas

Tiene **183 pruebas** con xUnit, y GitHub Actions las corre en cada push. Esto es lo que revisan:

- El dígito de verificación del NIT, con NIT reales (DIAN, Bancolombia) y con NIT mal escritos.
- Que la URL de Neon se convierta bien en la cadena de conexión de Npgsql.
- Los proveedores de punta a punta: crear, NIT repetido, datos inválidos, 404, editar, quitarle el NIT a otro proveedor, desactivar y reactivar, buscar y ordenar.
- Diez solicitudes a la vez con el mismo NIT: solo una se guarda y las demás reciben `409`, ninguna `500`.
- Que los errores salgan en español también cuando el JSON llega mal escrito, la ruta no existe o el método no se acepta.
- La clase `Orden`: qué cambios de estado se permiten y cuáles no, sin base de datos.
- Las órdenes de punta a punta: totales, copia del nombre, validación de cada línea, líneas repetidas, proveedor desactivado, editar, enviar, recibir, cancelar y filtros.
- Que al recibir, las existencias y el kárdex de VisagStock queden con el motivo y el stock resultante correctos.
- Cinco «recibir» a la vez sobre la misma orden: solo uno suma al inventario. Quité el bloqueo a propósito para ver fallar la prueba y lo volví a poner.
- Todo o nada: si un producto ya no existe en la tienda, la orden no se recibe y no entra ninguna línea.
- Recibir en partes: la orden queda parcial y suma solo lo que llegó, una segunda entrega sin cuerpo la completa, recibir de más o una línea ajena o repetida da `409` sin cambiar nada, una entrega vacía da `400`, cancelar una parcial conserva lo recibido y se pueden listar las parciales.
- El reporte de costos: costo promedio, último costo, margen, que solo cuente lo que llegó (aunque la orden quede parcial o cancelada) y que no invente un margen sin precio.
- La sesión: entrar, ver quién soy, clave mala y correo inexistente con la misma respuesta, token falso, token vencido, usuario desactivado y el `429` al sexto intento, mientras otra conexión sí puede entrar. También que, detrás de Cloudflare, el límite siga a la persona aunque cambie el proxy o alguien falsifique `X-Forwarded-For`.
- Los roles: el comprador crea y envía, pero recibe `403` en las nueve rutas del administrador sin que cambie nada, y quién hizo cada paso queda en la orden y en el kárdex.
- Que ninguna ruta quede abierta: una prueba lee el documento OpenAPI y llama cada ruta sin token. Todas deben responder `401`, menos el estado y las de entrar, renovar y cerrar sesión.
- Los usuarios: crear, correo repetido aunque cambien las mayúsculas, validaciones, la clave guardada cifrada, no poder desactivarse a sí mismo, reactivar y el primer administrador.
- La renovación: el par nuevo sirve y en la base solo queda la huella, reusar un token cierra toda la sesión, dos renovaciones a la vez con el mismo token dejan pasar solo una, un token vencido o inventado no sirve, cerrar sesión impide renovar, desactivar a alguien cierra sus sesiones aunque luego lo reactiven, al entrar se borran las sesiones vencidas y un token de acceso de los de antes, sin sello, ya no sirve.
- El cambio de clave: cierra todas las sesiones (las de otro dispositivo también) y entrega una nueva, la clave vieja ya no entra, la clave actual mala da `400` sin cambiar nada, la nueva corta o igual a la actual da `400`, sin sesión da `401` y el sexto intento en un minuto da `429`. En la demostración, las cuentas de prueba no pueden cambiar su clave y un visitante sí.
- Que en producción la API no arranque sin clave para los tokens ni con una corta.
- La demostración: las cuentas de prueba y los datos de ejemplo con el catálogo, que al arrancar se borre lo de los visitantes y quede mi cuenta (y que se cree aunque la configure después), que recibir no toque el inventario y lo avise (y que fuera de la demostración sí lo toque), las cuentas protegidas, los tres niveles de acceso y que la documentación diga con qué cuentas entrar.
- Los ataques (`SeguridadApiPruebas`): tokens sin firma, con el rol cambiado o de otra API, saltarse los límites, tokens de antes de desactivar una cuenta, renovar justo cuando se cierran las sesiones, textos y órdenes mal escritos, datos de más y llenar la base de la demostración.
- La documentación: marca los campos obligatorios y sus límites, las rutas salen en orden, los ejemplos de proveedor y de orden se pueden enviar tal cual, y cada ruta protegida documenta el `401` (y el `403` si es solo del administrador).

Para saber si las pruebas de seguridad de verdad sirven, quité a propósito la regla que exige sesión y el permiso de «recibir»: fallaron justo las tres pruebas que tenían que fallar. Con las entregas parciales hice lo mismo: quité la regla que impide recibir más de lo que falta y fallaron las dos pruebas que la cuidan. Y con las sesiones: quité la comparación del sello y el cierre de la sesión al reusar un token, y fallaron justo las dos pruebas que cuidan esas reglas.

**Cobertura (medida con coverlet el 21 de diciembre de 2026): 99,5 % de las líneas y 93,4 % de las ramas** de la API, sin contar las migraciones que genera Entity Framework. Es alta porque casi todas las pruebas llaman la API de verdad por HTTP. Si baja de 98 % en líneas o de 90 % en ramas, el CI falla.

Las tablas de VisagStock las creo en las pruebas con **una copia exacta de su migración real** (`Esquemas/visagstock_001_inventario.sql`), no con tablas inventadas, para que si allá cambia una columna, se note acá.

## Lo que aprendí

**Validar en dos lugares a propósito.** La API revisa si el NIT ya existe para dar un error claro, pero la regla de verdad es el índice único de la base: si dos solicitudes llegan a la vez, la base no deja pasar la segunda y la API la convierte en `409`.

**Probar las reglas del negocio antes de confiar en ellas.** El dígito de verificación de la DIAN es un cálculo con pesos (3, 7, 13, 17…) y módulo 11; lo comprobé con NIT reales.

**Desactivar en vez de borrar** cuando un dato tiene historia, como los proveedores con compras.

**Probar contra la base real.** Una base simulada en memoria no habría detectado el `ILIKE` de PostgreSQL ni el índice único. Por lo mismo, al correr la API contra el catálogo real de 108 productos encontré que mi ejemplo de orden estaba mal.

**Separar el contrato de la página que lo muestra.** Swashbuckle arma el documento OpenAPI y Scalar solo lo dibuja, así que pude cambiar la página sin tocar ni una ruta.

**Trabajar en Linux desde Windows.** Con WSL 2 corro la API y PostgreSQL en Ubuntu, que es donde corren los servidores de verdad.

**Una transacción y un bloqueo para lo que no se puede repetir.** Recibir una orden toca varias tablas; si se hace a medias o dos veces, el inventario queda mal. Con la transacción y el `FOR UPDATE` sobre la orden, lo comprobé con cinco peticiones a la vez.

**Guardar una copia de lo que puede cambiar.** El nombre del producto se copia en la línea, porque una orden es un documento del pasado.

**Poner las reglas en el dominio.** La clase `Orden` decide qué cambios se permiten; el controlador solo carga, llama y guarda.

**Dar solo los permisos necesarios.** El usuario de la base no puede tocar lo que no le corresponde, y lo comprobé intentándolo.

**Cerrar todo y abrir solo lo público.** Con la política por defecto de ASP.NET Core, una ruta nueva nace protegida, y una prueba recorre el documento OpenAPI para que eso no dependa de mi memoria.

**Atacar mi propia API antes de que lo haga otra persona.** Escribí 30 pruebas pensando como atacante y las corrí antes de corregir nada: 13 encontraron algo. Las otras 17 se quedaron para avisar si una protección se daña.

**No darle pistas a quien prueba claves.** El mismo mensaje para correo inexistente y clave mala, el mismo trabajo de cifrado en los dos casos y un límite de intentos por conexión.

**Que una prueba pase no basta.** Rompí a propósito las reglas de seguridad para ver fallar las pruebas. Y la prueba manual me enseñó que, después de hacer eso, hay que compilar desde cero.

**Cambiar la base sin perder lo que ya estaba.** Al agregar las entregas, las órdenes ya recibidas también necesitaban su historial. La migración las pasa a una primera entrega con todo lo que se pidió, y lo comprobé en una base aparte: creé las tablas como estaban antes, puse una orden recibida y otra enviada, apliqué la migración y revisé que solo la recibida quedara con su entrega.

**Tokens cortos y uno largo que se gasta.** Un token de acceso de 8 horas, si se lo roban, sirve 8 horas. Ahora dura 15 minutos y el de renovación se cambia cada vez que se usa, así que una copia robada se descubre en cuanto la usan dos personas. Guardo solo la huella SHA-256 del token: si alguien lee la base, no puede usar lo que encuentra.

**Cerrar sesiones sin guardar cada token.** Los JWT no se pueden «borrar», pero la API ya consultaba al usuario en cada petición para ver si seguía activo. Le agregué un **sello** que cambia con la clave y va dentro del token: si no coincide, el token deja de servir. Con eso cerré todas las sesiones de una persona sin una consulta más.

**Empaquetar para el servidor desde el principio.** Con Docker y GitHub Actions, lo que corre en las pruebas es lo mismo que va a correr en Render.

## Problemas que tuve y cómo los resolví

**Al instalar los paquetes salía «no es compatible con net10.0».** La última versión de EF Core, Npgsql y otros ya es para .NET 11, así que fijé las versiones 10.x.

**Swashbuckle chocaba con `Microsoft.AspNetCore.OpenApi`.** Cada uno pedía una versión distinta de `Microsoft.OpenApi`. Dejé solo Swashbuckle 10 para generar el documento.

**Toda petición con datos respondía `500`.** Había puesto las validaciones en las propiedades del `record` (`[property: Required]`) y ASP.NET Core no lo permite en records. Las pasé a los parámetros del `record`.

**Los errores de validación salían en inglés.** Ese título viene así por defecto. Lo cambié en `CustomizeProblemDetails` y una prueba lo comprueba.

**`dotnet test` no compilaba.** La API seguía corriendo y Windows bloqueaba su `.exe`. Ahora detengo la API antes de correr las pruebas.

**Después de cambiar la documentación, ni la API ni las pruebas arrancaban (`FileLoadException 0x800711C7`).** El Control inteligente de aplicaciones (Smart App Control) de Windows bloquea los `.dll` nuevos que no están firmados. En vez de apagar esa protección, instalé WSL 2 con Ubuntu y corro ahí .NET y PostgreSQL.

**Al compilar en Ubuntu salieron dos avisos de métodos obsoletos de Scalar.** `WithDefaultFonts` ya no hace nada y `WithDefaultOpenAllTags` cambió de nombre. Quité el primero y usé `ExpandAllTags()`.

**Al revisar la API a mano, un JSON mal escrito respondía en inglés y mostraba el nombre interno de una clase (`VisagCompras.Api.Proveedores.ProveedorEntrada`), y las rutas que no existen decían «Not Found».** ASP.NET Core arma esos mensajes por defecto y mis pruebas solo enviaban JSON bien formado. Primero escribí las pruebas que fallaban y luego, en `CustomizeProblemDetails`, cambié esos errores por un mensaje en español sin detalles del código.

**En la documentación todos los campos salían opcionales y el ejemplo venía con `null`, así que «Test Request» siempre respondía `400`.** Swashbuckle no lee las validaciones puestas en los parámetros de un `record`. Hice un filtro (`ReglasDeRecords`) que copia esas reglas al documento y otro (`EjemploProveedor`) con un ejemplo válido; una prueba envía ese ejemplo y espera `201`.

**La X para cerrar la ventana de pruebas de Scalar quedaba encima de la etiqueta «API · .NET 10».** Scalar pone esa X en la esquina, justo donde estaba mi barra. Dejé espacio a la derecha de la barra en `tema.css`.

**En modo oscuro desaparecía el título «Proveedores» del menú y la etiqueta POST del elemento activo casi no se veía.** Scalar usa el mismo color para el grupo abierto y para el elemento activo, y yo lo había puesto oscuro para que se leyera sobre el verde lima. En `tema.css` le di un color claro al grupo abierto en modo oscuro y uno oscuro a la etiqueta del elemento activo, y lo revisé en los dos modos.

**Al arrancar con una base vacía, el registro mostraba `fail: Failed executing DbCommand` sobre `__historial_migraciones`.** Entity Framework busca primero esa tabla para saber qué migraciones faltan, y en una base nueva todavía no existe. No es un error: justo después crea la tabla y aplica la migración. Lo comprobé borrando la base y revisando que quedaran las tablas y el índice único del NIT.

**El ejemplo de la documentación pedía la gorra `p001` sin talla, y con la base real respondía `400`.** En el catálogo real esa gorra tiene la talla «Ajustable», pero en mis datos de prueba no tenía talla. Corregí el ejemplo y los datos de prueba con la talla real, y agregué un producto sin tallas para probar la talla «Única».

**En la documentación las rutas salían por método (todos los GET, luego los POST) y no en el orden en que se usan.** Scalar y Swashbuckle las ordenan por su cuenta. Puse una lista con el orden del flujo en `OrderActionsBy`, quité el orden por método de Scalar y agregué una prueba que revisa ese orden.

**En la prueba manual, sin token la API respondía `200` y el comprador pudo recibir una orden, aunque todas las pruebas pasaban.** Para comprobar las pruebas había quitado la seguridad en la copia de Ubuntu y compilado. Al devolver los archivos buenos, quedaron con una fecha más vieja que esa compilación, y `dotnet run` creyó que no había nada que recompilar. Ahora borro la copia de Ubuntu y compilo desde cero en cada corrida; rehíce la base de prueba, repetí todo y ya respondía `401` y `403`.

**La documentación no mostraba que una ruta podía responder `401` o `403`.** Esas respuestas las da ASP.NET Core antes de llegar al controlador, así que no salen de los `[ProducesResponseType]`. El filtro `SeguridadPorRuta` las agrega a cada ruta protegida, junto con el aviso «Solo para el rol administrador», y una prueba lo revisa.

**Un nombre como `"  a  "` pasaba la regla de 2 caracteres y se guardaba como `"a"`.** Lo encontré revisando todo el proyecto; venía desde el principio. La regla medía el texto antes de quitarle los espacios, y los espacios se quitaban después, al guardar. Agregué una validación en `ProveedorEntrada` y `UsuarioEntrada` que mide el nombre ya sin espacios, con una prueba para cada uno.

**Al compilar en modo Release salía el aviso `NU1510` sobre `Microsoft.Extensions.Identity.Core`.** En .NET 10 ese paquete ya viene dentro de ASP.NET Core, así que instalarlo aparte sobraba. Lo quité: la compilación quedó sin avisos y las pruebas siguen pasando.

**Al probar `permisos.sql` con un dueño de la base que no es superusuario, como el de Neon, fallaba con `must be able to SET ROLE`.** En mi equipo lo corría como superusuario y nunca lo vi. Desde PostgreSQL 16, para pasarle un esquema o una tabla a otro usuario hay que poder actuar como él. Agregué `GRANT visagcompras_app TO CURRENT_USER;` justo después de crearlo y lo comprobé con y sin esa línea.

**Si la demostración arrancaba una vez sin `ADMIN_CORREO`, mi cuenta ya no se creaba nunca.** El primer administrador solo se creaba si no había ningún usuario, y las cuentas de prueba ya contaban. Lo encontré al revisar todo antes de publicar. Ahora no cuentan, y la limpieza de la demostración corre antes de crear mi cuenta. Escribí primero la prueba que lo mostraba.

**Ya en Render, el límite de 5 intentos por minuto no frenaba a nadie.** En las pruebas pasaba, pero al probarlo en línea mandé 7 claves malas seguidas y ninguna recibió `429`; con una IP inventada, a veces el bloqueo llegaba antes de tiempo. Delante de Render está Cloudflare, y la API tomaba como mía la IP de sus servidores, que cambia en cada petición y se comparte entre muchas personas. La documentación de Render no dice qué cabecera trae la IP real, así que no la adiviné: escribí una prueba que reproducía el fallo y ahora la IP sale de `CF-Connecting-IP`, que Cloudflare llena con la IP de quien hace la petición. El nombre de la cabecera se configura con `ENCABEZADO_IP_CLIENTE`.

**El registro de Render decía `Cannot load library libgssapi_krb5.so.2`.** Npgsql intentaba cifrar la conexión con Kerberos y la imagen de ASP.NET no trae esa librería. No hacía daño, porque la conexión seguía por SSL, pero ensuciaba el registro. Lo apagué con `GssEncryptionMode.Disable` en la conexión que sale de `DATABASE_URL`.

**Mis pruebas nuevas de recibir en partes fallaron con `400` donde esperaba `201`.** Cada orden de la prueba creaba su propio proveedor con el mismo NIT, y el segundo no se guardaba por estar repetido. El código estaba bien; la prueba no. La segunda orden ahora usa el proveedor de la primera.

**Al releer mi código antes de correr las pruebas, vi que la revisión de líneas repetidas iba a fallar con las pruebas sin base.** Ahí todas las líneas tienen id 0, y yo buscaba repetidas también cuando la entrega iba sin cuerpo, así que una orden de dos líneas habría parecido repetida. Ahora solo las busco en lo que envía la persona, que es donde de verdad puede pasar.

**Al conectar el sello, las pruebas que ya existían iban a dejar de entrar.** Esas pruebas firman su token con un usuario fijo escrito en el código, sin pasar por la base, y ahora el token debe llevar el mismo sello que el usuario tiene guardado. Les puse un sello fijo a los dos usuarios de prueba y lo guardo igual en la base al prepararla.

**Si el límite de cambio de clave contaba por conexión, las pruebas se iban a bloquear entre ellas.** Las pruebas que usan un token no mandan IP, así que todas habrían caído en la misma conexión «desconocida» y el sexto intento de cualquiera habría dado `429`. Además, quien adivina una clave con un token robado ataca una cuenta, no una conexión. Por eso ese límite cuenta por cuenta (su id y su sello), y cada prueba usa un usuario recién creado.

**Dos pruebas viejas fallaron al agregar las rutas nuevas.** Una revisa que solo el estado y el inicio de sesión estén abiertos, y la otra el orden de las rutas en `/docs`. No era un error: renovar y cerrar sesión son públicas a propósito, porque se usan justo cuando el token de acceso ya venció. Actualicé las dos listas.

**Con IPv6, el límite de intentos se podía saltar.** Un proveedor de internet le da a cada casa miles de millones de direcciones IPv6, y yo contaba cada una por separado: bastaba cambiar de dirección para tener 5 intentos nuevos. Ahora cuento la red (los primeros 64 bits). También agregué el tope por hora, porque 5 por minuto suman unos 7.200 intentos al día.

**Al reactivar una cuenta volvían a servir sus tokens viejos.** Desactivarla cerraba las sesiones, pero no cambiaba el sello, así que un token de acceso de antes revivía hasta vencer. Ahora desactivar también cambia el sello. Una de mis pruebas daba por bueno el error: usaba el token viejo para comprobar que la persona «volvía a entrar».

**Una renovación en el momento justo sobrevivía al cambio de clave.** Si alguien renovaba su sesión en el mismo instante en que se cerraban todas, la sesión nueva se guardaba después del cierre y quedaba viva 7 días. Renovar, cambiar la clave y desactivar ahora bloquean la fila del usuario (`FOR UPDATE`) y pasan de una en una.

**Un NIT se podía repetir escrito con números árabes.** En .NET, `\d` acepta los dígitos de todos los alfabetos, no solo del 0 al 9. Lo cambié por `[0-9]` en el NIT y en el código del producto.

**Un carácter nulo o una línea vacía daban error 500.** PostgreSQL no guarda el carácter nulo, y yo no esperaba un `null` dentro de la lista de productos. Las dos cosas responden `400` con una explicación.

**Cualquiera podía llenar la base desde la demostración.** Comparte base de datos con la tienda, que está en un plan gratis con espacio limitado. Ahora caben 300 órdenes, 100 proveedores y 50 usuarios hasta que la demostración se reinicia, además del tope por minuto.
