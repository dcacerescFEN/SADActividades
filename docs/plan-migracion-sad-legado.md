# Migración de Actividades de SAD: primera versión funcional

**Primera entrega:** consultar una fecha, abrir el detalle, crear o editar una actividad individual y volver a verla en el calendario. Validar este recorrido con datos representativos en un entorno aislado antes de incorporar operaciones masivas o integraciones. El calendario semanal y la agenda diaria ya implementados se reutilizan; no se usan los prototipos HTML.

## Punto de partida y propuesta preservada

- Rama `propuesta`: `fb7d69e` contiene el calendario y la agenda; `8bb4942`, `d417283` y `b4f3868` contienen el esquema inicial, las entidades en Domain y la configuración del catálogo dedicado. La aplicación todavía lee Actividades del SAD legado. La migración EF a `Sad_Actividades` no se aplicó y no se importaron datos.
- Se conserva como alcance posterior de la propuesta: selección de uno o varios profesores del catálogo general, indicador híbrido según los códigos del reporte de Postgrado, nombre completo como ubicación para salas con `Sector = OTRO`, y baja de una o varias actividades seleccionadas tras filtrar por día, curso y horario. No se descarta nada; se pospone hasta que funcione el recorrido básico.
- Referencias: [contrato de lectura actual](activity-calendar.md), [base dedicada](activities-database.md) y [equivalencias de permisos](permission-equivalences.md). Para contrastar el comportamiento original: `../SAD/Actividades/default.aspx.vb`, `AgregarActividad.aspx.vb`, `RecursosDisponibles.aspx.vb`, los procedimientos en `../BBDD/Sad/Stored Procedures/` y `../MappingDB/Models/`. Aforos y reportes Crystal siguen fuera de alcance.

## Etapas de migración

### Etapa 1 — Línea base de SAD legado

- Seleccionar una muestra autorizada: actividades docentes y no docentes, una suspendida y una con sala asignada.
- Registrar los resultados esperados de lista, filtros de fecha/categoría/sector/ubicación, detalle por folio y estados. Compararlos con las consultas actuales de SADActividades.

**Salida:** muestra y resultados reproducibles; diferencias registradas por folio y regla. El procedimiento y la evidencia inicial están en la [línea base de SAD legado](linea-base-sad-legado.md).

### Etapa 2 — Esquema e importación de ensayo

- Aplicar la migración inicial solo en un entorno de pruebas autorizado. Preparar una importación repetible de catálogos, folios, ocurrencias y salas.
- No deducir profesores a partir de nombres ni agrupar folios en series sin evidencia.

**Salida:** dos ejecuciones de la importación no duplican datos; la muestra importada se puede consultar y comparar con la línea base. **Etapa cerrada.** El [ensayo de importación](importacion-ensayo-sad.md) pasó con datos sintéticos y con cuatro folios reales minimizados en `Sad_Actividades`: 4 inserciones y 0 en la segunda pasada. Auditoría de solo lectura: la base de pruebas tiene 4 actividades, 4 ocurrencias, 4 asignaciones de sala, 4 folios mapeados y 3 cursos; no tiene profesores, auditoría ni notificaciones, y aún no tiene aplicada `AddActivityClassification`. Las categorías se acreditaron desde SAD con auditoría y la muestra se consulta desde `Sad_Actividades` con los manejadores de Application.

### Etapa 3 — Primera versión funcional (cerrada en pruebas)

| Subetapa | Alcance | Estado |
| --- | --- | --- |
| 3.1 | Clasificación docente/no docente persistida y sin inferencias | Cerrada · `cc8bbbf` |
| 3.2 | Lectura dedicada de calendario, agenda, detalle y catálogos, con origen explícito y sin retorno al legado | Cerrada · `2611635` |
| 3.3 | Alta individual con permisos por categoría, curso validado, transacción y auditoría | Cerrada · `681fa8a`, `655f749` |
| 3.4 | Edición individual con categoría persistida, concurrencia por versión y auditoría | Cerrada · `b0f452e` |
| 3.5 | Pantallas Angular de alta y edición, con versiones del detalle y refresco de la fecha | Cerrada · `da91d01`, `0cce30f` |

**Salida cumplida:** un operador autorizado consulta, crea, edita y vuelve a ver la actividad. Servidor: 160 pruebas .NET con LocalDB; cliente: 107 pruebas Angular al cerrar la subetapa 3.5. Pendiente fuera de alcance: verificación en navegador contra la API viva y Keycloak real, catálogo de cursos para los selectores y el `NotificationService` institucional.

### Etapa 4 — Operaciones restantes del legado

| Subetapa | Alcance | Estado |
| --- | --- | --- |
| 4.1 | Búsqueda y ordenamiento en pantalla | Cerrada · `997f8ff` |
| 4.2 | Recurrencia semanal con límite, desde el alta y con una sola transacción | Cerrada · `249bf03`, `3c8f90d` |
| 4.3 | Suspensión y reactivación por ocurrencia, con permiso propio y auditoría | Cerrada · `6284a1b` |
| 4.4 | Baja lógica individual, exclusión en listados y auditoría | Cerrada · `33e2afe` |
| 4.5 | Disponibilidad y asignación de salas | Bloqueada hasta definir la autoridad de ocupación |

**Decisión de alcance:** el alta genera la serie; la edición, la suspensión y la baja actúan sobre una sola ocurrencia. Es lo que hace el legado, donde la edición devuelve el folio solicitado sin tocar sus repeticiones, y evita operaciones masivas sin confirmación.

**Salida de 4.2:** una serie semanal con límite inclusivo se crea completa o no se crea; se rechazan límites inválidos y series demasiado largas; la auditoría registra la serie; la pantalla permite elegir el límite y refresca las fechas afectadas.

**Salida de 4.3 a 4.5:** pruebas de auditoría, exclusión de bajas en listados y ocupación, y conflictos simultáneos de sala cuando 4.5 se desbloquee.

### Etapa 5 — Integraciones y mejoras de la propuesta

| Subetapa | Alcance | Estado |
| --- | --- | --- |
| 5.1 | Profesores por actividad: uno o varios del catálogo general | Pendiente · depende del catálogo de personas |
| 5.2 | Indicador de sala híbrida según los códigos del reporte de Postgrado | Pendiente |
| 5.3 | Ubicación con el nombre completo para salas `Sector = OTRO` | Pendiente |
| 5.4 | Baja confirmada de una o varias actividades filtradas por día, curso y horario | Pendiente · depende de 4.4 |
| 5.5 | Correo y reservas externas con cola transaccional e idempotencia | Pendiente |

**Salida:** cada subetapa tiene criterios de aceptación y pruebas; un fallo de integración no repite el guardado.

### Etapa 6 — Aceptación y corte

| Subetapa | Alcance | Estado |
| --- | --- | --- |
| 6.1 | Importación completa de la historia con comparación contra SAD | Pendiente |
| 6.2 | Suites, build y verificación de publicación | Pendiente |
| 6.3 | Decisión y ejecución del corte, con reversión preparada | Pendiente · requiere autorización explícita |

**Salida:** decisión de corte respaldada por la comparación de datos, las pruebas de aceptación y un plan de reversión.

## Condiciones antes del corte

- **Base de datos:** la migración de `Sad_Actividades` sigue pendiente de validar los triggers DDL de instancia y coordinar una ventana sin cambios de esquema concurrentes. Esto no impide preparar ni probar el recorrido en una base aislada autorizada.
- **Ocupación:** identificar qué módulos consultan y reservan las mismas salas. No habilitar escrituras compartidas hasta acordar una autoridad de disponibilidad que todos respeten.
- **Datos y reversión:** comparar el resultado de una importación de ensayo, definir fecha inicial de migración y estrategia de reversión, pausar las escrituras legadas al cortar e importar el último delta. No escribir en las dos bases.

**Estado:** etapas 1, 2 y 3 cerradas; ver [línea base](linea-base-sad-legado.md), [ensayo de importación](importacion-ensayo-sad.md) y [alta y edición](alta-edicion-actividades.md). La etapa 4 avanza por subetapas: 4.1 cerrada y 4.2 en curso. Cada subetapa es una unidad revisable: se puede continuar, cambiar de orden o detenerse sin dejar trabajo a medias.
