# Calendario de Actividades (solo lectura)

Este documento describe la primera migración funcional de la pestaña Actividades: consulta del calendario diario heredado de `SAD/Actividades/default.aspx`. Incluye la consulta y, en el modo dedicado de ensayo, el alta con recurrencia, la edición, el cambio de suspensión y la baja lógica por ocurrencia. No incluye la eliminación filtrada de varias actividades, la asignación de salas ni las notificaciones.

## Alcance

- Calendario semanal por defecto y agenda diaria con los mismos filtros del sistema legado. **Consultar** carga la vista seleccionada. Desde el calendario, el encabezado de un día abre su agenda.
- Detalle de una actividad por folio.
- Catálogos necesarios para los filtros: categoría, tipo, sector y ubicación.

La administración de aforos y los reportes Crystal permanecen **fuera de alcance** por decisión del usuario.

## Endpoints

Todos exigen identidad válida y los permisos `PERMISSION_ACTIVITY_ACCESS_MODULE` y `PERMISSION_ACTIVITY_VIEW_CALENDAR`. Los roles `ROLE_ACTIVITY_ADMIN` y `ROLE_ACTIVITY_SUPERADMIN` del cliente configurado conceden acceso completo al módulo.

| Método | Ruta | Descripción |
| --- | --- | --- |
| `GET` | `/api/activities?date=AAAA-MM-DD&category=-100\|0\|1&sector=…&location=…` | Actividades del día. |
| `GET` | `/api/activities/{id}` | Detalle de la actividad; `404` cuando el folio no existe. |
| `GET` | `/api/activities/catalogs?category=DOCENCIA\|OTRO\|TODAS&sector=…` | Tipos, sectores y ubicaciones disponibles. |

Respuestas:

- Entrada inválida: `400` con un mensaje en español y sin leer datos.
- Fallo de datos o configuración: `503` sanitizado, sin detalles SQL.
- Sin identidad: `401`. Sin permiso o cliente equivocado: `403`.

## Semántica de filtros

La consulta diaria conserva la invocación legada de `spRec_Actividades` (`SAD/Actividades/default.aspx.vb:172-182`):

| Parámetro | Valor |
| --- | --- |
| `@Fecha` | `yyyyMMdd` + `" 0:00"` |
| `@Periodo` | `DIA` |
| `@Estado` | `TODOS` |
| `@SoloDocentes` | `-100` todas, `1` docentes, `0` no docentes |
| `@SoloFEN` | `-100` |
| `@SoloPublicas` | `-100` |
| `@Ubicacion` | Ubicación seleccionada |
| `@Sector` | Sector seleccionado; el valor enviado es el nombre del sector, como en el calendario legado |

Consultar días pasados es válido: la restricción de fechas pasadas del sistema legado aplica a la creación de actividades, no a la consulta.

Los filtros conservan la representación legada: el sector viaja como **nombre** del sector (`DataValueField="NombreSector"` en `SAD/Actividades/default.aspx:154`) y la ubicación como código. Cambiar el sector recarga las ubicaciones disponibles para ese sector.

## Calendario semanal y agenda diaria

Las vistas comparten fecha, categoría, sector y ubicación. La semana corre de lunes a domingo y carga siete consultas diarias acotadas al mismo endpoint, con los mismos filtros. Se conserva `DIA` porque `SEMANA` depende de la configuración de inicio de semana de SQL Server y puede omitir actividades que cruzan el límite del domingo. La interfaz no muestra una semana parcial si una consulta falla. Cambiar filtros cancela la consulta anterior y descarta sus resultados; no cambia el contrato de la API.

## API dedicada de ensayo

Solo en `Development` y con `Activities__EnableDedicatedReads=true`, se habilitan `GET /api/activities/dedicated`, `GET /api/activities/dedicated/catalogs` y `GET /api/activities/dedicated/occurrences/{id}`. Las tres rutas exigen acceso al módulo y permiso de consulta. No cambian las rutas legadas ni las usan como alternativa si falla `Sad_Actividades`. Requieren el esquema con `AddActivityClassification` y una conexión autorizada de pruebas.

El listado acepta `date`, `category`, `sector` y `location`. En el catálogo dedicado, sector es el código de la sala. Si se seleccionan sector y ubicación, ambos deben corresponder a la misma sala asignada. Las filas sin clasificación aparecen en **Todas**, pero no se presentan como docentes ni como no docentes. El identificador `id` es una cadena decimal de ocurrencia y `legacyFolio` es solo una referencia al sistema anterior. La pantalla de Actividades elige el origen una sola vez por sesión: si `GET /api/activities/dedicated/catalogs` responde, usa solo las rutas dedicadas —incluidos alta y edición— y un error de esa API se muestra como error. Si esa ruta no existe, la pantalla queda en modo legado de solo lectura. Nunca mezcla orígenes ni cambia de origen tras un fallo.

Solo el detalle por ocurrencia publica `activityRowVersion` y `occurrenceRowVersion`: el base64 de las versiones de fila de ocho bytes de la actividad y de la ocurrencia, que son las que la edición exige devolver. El listado diario no incluye ninguna de las dos claves.

## Alta de ensayo

Solo en `Development` y con `Activities__EnableDedicatedReads=true` y `Activities__EnableDedicatedWrites=true` se habilitan `POST /api/activities/dedicated/teaching` y `POST /api/activities/dedicated/non-teaching`. Cada ruta fija la categoría y exige su permiso (`ACTIVITY_CREATE_TEACHING_ACTIVITY` o `ACTIVITY_CREATE_NON_TEACHING_ACTIVITY`) además del acceso al módulo; el cuerpo no puede declarar la categoría. Las lecturas legadas y sus permisos no cambian.

Reglas del alta: tipo y título obligatorios y acotados; fecha y hora válidas con fin posterior al inicio; una actividad docente exige período, curso y sección existentes y activos, y una no docente los rechaza. La actividad, sus ocurrencias y la auditoría se confirman en una transacción. El actor proviene de la sesión autenticada, nunca del cuerpo. El alta no asigna salas ni profesores: una actividad docente queda pendiente de profesores verificados. Entrada inválida responde `400` sin leer datos; curso inexistente `400`; sin permiso o categoría incorrecta `403`; fallo de almacenamiento `503` sanitizado; éxito `201` con el detalle creado.

Recurrencia semanal: el cuerpo admite el campo opcional `repeatUntil` (`AAAA-MM-DD`, inclusivo) en las dos rutas de alta. Ausente o nulo, el alta crea una sola ocurrencia como antes. Presente, genera una ocurrencia cada siete días desde la fecha enviada hasta el límite inclusive, con las mismas horas de inicio y término, todas de la misma actividad y en un solo alta: la serie no tiene folios ni actividades independientes. La serie se rechaza con `400`, antes de leer datos, cuando el límite es anterior a la fecha inicial, cuando supera las **52 ocurrencias** (el tope propio de la migración) o cuando la fecha u horario no son válidos en alguna ocurrencia. La actividad, todas las ocurrencias de la serie y exactamente una auditoría (`alta`, con `series` y la cantidad de ocurrencias en su payload) se confirman en una transacción: cualquier fallo no escribe nada. La respuesta `201` conserva el detalle creado de la primera ocurrencia y agrega `occurrenceIds`, la lista de identificadores de la serie en orden cronológico y con el mismo formato que el `id` del detalle; en el alta individual esa lista tiene un solo elemento, de modo que la forma existente no cambia.

## Edición de ensayo

Con los mismos dos interruptores se habilitan `PUT /api/activities/dedicated/teaching/occurrences/{id}` y `PUT /api/activities/dedicated/non-teaching/occurrences/{id}`. Cada ruta exige el acceso al módulo y su permiso de edición (`ACTIVITY_EDIT_TEACHING_ACTIVITY` o `ACTIVITY_EDIT_NON_TEACHING_ACTIVITY`); el cuerpo no puede declarar la categoría.

La categoría persistida decide primero: si no coincide con la ruta, o si la fila todavía no está clasificada, la edición responde `403` y no se escribe nada. Después de la categoría, la versión se comprueba antes que el curso, de modo que una lectura obsoleta responde `409` aunque además se envíe un curso desconocido o distinto. La edición solo modifica título, descripción, publicación, fecha y horas; el tipo, el curso, las salas y los profesores permanecen intactos. Una actividad docente exige que el período, curso y sección enviados coincidan con el `CourseSection` persistido: una referencia distinta, aunque corresponda a un curso existente y activo, responde `400` sin escribir. Si el curso persistido dejó de estar activo, la edición también responde `400`. Una actividad no docente rechaza cualquier referencia de curso antes de leer datos. La actividad, la ocurrencia y una única auditoría (`edicion`) se confirman en una transacción.

Concurrencia: el cliente envía `activityRowVersion` y `occurrenceRowVersion` en base64 de ocho bytes, tomados de la última lectura del detalle. Si alguna de las dos versiones difiere de la almacenada, o si la fila cambia entre la lectura y la escritura, la edición responde `409` sin escribir; el detalle actualizado que devuelve un `200` trae las versiones nuevas para la edición siguiente. Una fecha u hora inválida, una descripción de más de 1000 caracteres o una versión mal formada responden `400` sin leer datos; curso desconocido o distinto `400`; ocurrencia inexistente o eliminada `404`; fallo de almacenamiento `503` sanitizado; éxito `200` con el envelope compartido y el detalle actualizado.

La edición siempre alcanza **una sola ocurrencia**, incluso si fue creada dentro de una serie semanal: la ruta recibe el identificador de la ocurrencia, y el resto de la serie y su actividad permanecen intactos. Para modificar otra ocurrencia se edita su propio identificador, tomado de `occurrenceIds` o del calendario.

## Suspensión de ensayo

Con los mismos dos interruptores se habilitan `POST /api/activities/dedicated/teaching/occurrences/{id}/suspension` y `POST /api/activities/dedicated/non-teaching/occurrences/{id}/suspension`. Cada ruta exige el acceso al módulo y su permiso de suspensión (`ACTIVITY_EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE` o `ACTIVITY_EDIT_NON_TEACHING_ACTIVITY_SUSPENSION_STATE`); el cuerpo no puede declarar la categoría.

El cuerpo lleva solo `suspended` (`true` suspende, `false` reactiva) y las dos versiones de fila en base64 de ocho bytes que exige la edición. La categoría persistida decide primero: si no coincide con la ruta, o si la fila todavía no está clasificada, responde `403` y no se escribe nada. Después de la categoría, una versión distinta de la leída responde `409` sin escribir; un `200` devuelve el detalle actualizado con las versiones nuevas.

El cambio alcanza **una sola ocurrencia**, igual que la edición: la actividad, el curso, las salas, los profesores y el resto de la serie permanecen intactos. Solo se modifican la bandera de suspensión de la ocurrencia y una única auditoría (`suspension` al suspender, `reactivacion` al reactivar), confirmadas en la misma transacción; el actor proviene de la sesión autenticada.

Repetir el estado vigente no escribe ni audita: responde `200` informando que no hubo cambio, para que un doble clic no ensucie la auditoría. Una ocurrencia inexistente o eliminada lógicamente responde `404`. Entrada inválida o versiones mal formadas responden `400` sin leer datos, y un fallo de almacenamiento responde `503` sanitizado.

El aviso a aulas y reservas externas que el sistema legado envía al suspender **no** forma parte de esta subetapa: queda para la integración de notificaciones.

## Baja de ensayo

Con los mismos dos interruptores se habilitan `DELETE /api/activities/dedicated/teaching/occurrences/{id}` y `DELETE /api/activities/dedicated/non-teaching/occurrences/{id}`. Cada ruta exige el acceso al módulo y su permiso de baja (`ACTIVITY_DELETE_TEACHING_ACTIVITY` o `ACTIVITY_DELETE_NON_TEACHING_ACTIVITY`); la ruta fija la categoría.

La baja es **lógica**: solo se escribe `DeletedAt` con un instante UTC en la ocurrencia indicada. La actividad, su curso, las salas, los profesores y el resto de la serie permanecen intactos; los datos se conservan para la auditoría y para el contraste con el sistema legado, que marca `Eliminada` en lugar de borrar.

El método `DELETE` no lleva cuerpo, de modo que las dos versiones de fila que exige la concurrencia viajan como parámetros de consulta **obligatorios**: `activityRowVersion` y `occurrenceRowVersion`, el base64 escapado de las versiones de ocho bytes tomadas de la última lectura del detalle. Una versión ausente, mal formada o de otro largo, o un identificador no positivo, responden `400` sin leer datos.

La categoría persistida decide primero: si no coincide con la ruta, o si la fila todavía no está clasificada, responde `403` y no se escribe nada. Después de la categoría, una versión distinta de la leída responde `409` sin escribir, y la baja también responde `409` si la fila cambia entre la lectura y la escritura. La marca de baja y una única auditoría (`baja`, con la categoría y el instante en su payload) se confirman en una misma transacción; el actor proviene de la sesión autenticada.

Una ocurrencia ya dada de baja no se lee: repetir la baja responde `404` en lugar de duplicar la auditoría. Lo mismo ocurre con un identificador inexistente. Éxito responde `200` con el envelope compartido y el identificador de la ocurrencia dada de baja; un fallo de almacenamiento responde `503` sanitizado.

Las lecturas ya excluyen las bajas: la ocurrencia desaparece de la agenda diaria, de los siete días del calendario semanal y del detalle, mientras el resto de su serie sigue visible. La baja filtrada de **varias** actividades en una sola operación pertenece a la subetapa 5.4 y no forma parte de esta ruta: aquí se da de baja una ocurrencia por operación.

## Adaptadores de datos

- Los procedimientos se invocan mediante wrappers tipados sobre `ISadContextProcedures`; cada llamada usa parámetros, no SQL concatenado.
- El catálogo de sectores usa LINQ sobre `ISadContext` con la tabla `Sector` y solo registros activos.
- El tiempo máximo de comando es de 15 segundos.

## Configuración

La conexión de lectura se toma de `ConnectionStrings:Sad` y apunta a la misma base `Sad` que usa SADInformes.

El valor real no se versiona. En desarrollo local se guarda con secretos de usuario, fuera del repositorio:

```sh
cd src/Web/WebApi
dotnet user-secrets set "ConnectionStrings:Sad" "<cadena de conexión>"
```

En despliegues se entrega por configuración del entorno, por ejemplo `ConnectionStrings__Sad`. Nunca se escribe en `appsettings.json`.

Sin una conexión utilizable la aplicación inicia igualmente, pero las consultas fallan cerradas con `503` sanitizado.

## Permisos

Las equivalencias con el sistema legado están en `docs/permission-equivalences.md` y en el catálogo central `Permisos/Equivalencias-Permisos.md`.

- El acceso al módulo proviene de la viñeta legada `Viñeta Actividades`.
- `PERMISSION_ACTIVITY_VIEW_CALENDAR` es una definición nueva de la migración: el sistema legado no tenía un permiso separado de consulta. No se concede por tener `ACCESS` ni por permisos de creación, edición o salas.
- El catálogo no crea ni asigna roles o permisos en Keycloak.

## Verificación

```sh
dotnet test SADActividades.slnx
cd src/Web/WebUI && pnpm test && pnpm build
cd ../../..
dotnet build SADActividades.slnx
node scripts/stage-spa.mjs
SMOKE_SPA=1 node --test tests/*.test.mjs
dotnet publish src/Web/WebApi -c Release -o .artifacts/publish
SMOKE_PUBLISHED=1 SMOKE_SPA=1 node ./tests/smoke.test.mjs
```

Las pruebas automatizadas usan un adaptador simulado y un servidor de identidad local; **no** acreditan paridad contra la base SAD real. Esa comparación requiere una conexión autorizada y una muestra acordada, y permanece pendiente.

## Pendiente

- Contraste con datos reales de SAD en una muestra aprobada.
- Búsqueda en pantalla y ordenamiento por columna: migrados en el modo dedicado de la pantalla, resueltos en el cliente sobre las filas ya cargadas, sin nuevas peticiones ni permisos. El modo legado conserva su comportamiento anterior.
- Asignación de salas.
- Baja filtrada de varias actividades en una sola operación (subetapa 5.4).
- Auditoría e integraciones de correo y reservas.
