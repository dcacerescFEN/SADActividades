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

### Etapa 3 — Primera versión funcional: alta y edición individual

- Implementar un caso de uso por acción en Application, la persistencia en Infrastructure y los formularios en Angular. Conservar reglas de docente/no docente, curso y sección cuando correspondan, fechas, horarios, publicación, permisos por acción y auditoría.
- En pruebas, el calendario semanal, la agenda diaria y el detalle leen de la **misma base nueva** en la que se guarda. Si un flujo requiere reservar una sala y no hay una fuente fiable de ocupación, no se habilita esa escritura.

**Salida:** un operador autorizado puede consultar, crear o editar y volver a ver la actividad. Datos inválidos, falta de permiso y ediciones desactualizadas no dejan cambios parciales.

**Etapa cerrada (entorno de pruebas).** La pantalla de Actividades elige el origen una sola vez, edita desde el detalle con sus dos versiones y refresca la fecha afectada. Servidor: 160 pruebas .NET con LocalDB; cliente: 107 pruebas Angular y build correcto. Pendiente: verificación en navegador contra la API viva y Keycloak real, catálogo de cursos para los selectores, y el `NotificationService` institucional.

### Etapa 4 — Operaciones restantes del legado

- Incorporar búsqueda y ordenamiento, recurrencia, suspensión/reactivación, baja lógica individual y disponibilidad/asignación de salas.
- Confirmar qué operaciones afectan una sola fecha y cuáles afectan una serie.

**Salida:** pruebas de límites de recurrencia, conflictos simultáneos de salas, auditoría y exclusión de bajas en listados y ocupación.

### Etapa 5 — Integraciones y mejoras de la propuesta

- Migrar los efectos aprobados de correo y reservas externas mediante una cola transaccional. Probar fallos y reenvíos sin duplicados y sin efectos externos reales.
- Incorporar la selección de profesores, el indicador de sala híbrida, la ubicación de salas `OTRO` y la baja confirmada por selección filtrada.

**Salida:** cada mejora tiene criterios de aceptación y pruebas; un fallo en una integración no repite el guardado.

### Etapa 6 — Aceptación y corte

- Ejecutar suites .NET y Angular, build, verificación de publicación y una importación de ensayo comparada con SAD legado.
- Antes del corte, verificar las condiciones siguientes y obtener la autorización correspondiente. El corte no forma parte de la primera versión funcional.

**Salida:** decisión de corte respaldada por la comparación de datos, las pruebas de aceptación y un plan de reversión.

## Condiciones antes del corte

- **Base de datos:** la migración de `Sad_Actividades` sigue pendiente de validar los triggers DDL de instancia y coordinar una ventana sin cambios de esquema concurrentes. Esto no impide preparar ni probar el recorrido en una base aislada autorizada.
- **Ocupación:** identificar qué módulos consultan y reservan las mismas salas. No habilitar escrituras compartidas hasta acordar una autoridad de disponibilidad que todos respeten.
- **Datos y reversión:** comparar el resultado de una importación de ensayo, definir fecha inicial de migración y estrategia de reversión, pausar las escrituras legadas al cortar e importar el último delta. No escribir en las dos bases.

**Estado:** etapas 1 y 2 cerradas con la [comparación por folio](linea-base-sad-legado.md) y el [ensayo de importación](importacion-ensayo-sad.md). La siguiente etapa es alta y edición individual. La primera versión funcional se alcanza al cerrar la etapa 3; las etapas 4 a 6 amplían el alcance y preparan el corte.
