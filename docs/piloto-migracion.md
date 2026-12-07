# Piloto de migración de SADActividades

El piloto usa SQL Server dedicado y la identidad de pruebas. SAD es una referencia de lectura para conciliar los datos. La programación nueva, la disponibilidad y todos los cambios de ocupación del piloto se resuelven sobre `Sad_Actividades`.

## Inventario y aceptación por flujo

| Flujo | Referencia en SAD | Recorrido de aceptación |
|---|---|---|
| Calendario, filtros y detalle | `Actividades/default.aspx`, `spRec_Actividades`, `spRec_Actividad` | Comparar folios, horarios, clasificación, salas y estados para la misma fecha. Incluir Central, Deportivo, Génesis y OTRO. |
| Alta, edición y recurrencia | `AgregarActividad.aspx`, `spCre_Actividad` | Crear una actividad docente y una no docente, seleccionar catálogo y registrar una serie. Cambiar título, descripción, fecha o publicación en una ocurrencia y verificar las demás. |
| Suspensión y baja | `spMod_ActividadSuspender`, `spEli_Actividad` | Suspender y reactivar una ocurrencia, comprobar su ocupación y revisar la auditoría. Dar de baja una selección. Repetir con una versión obsoleta y comprobar que el lote quede intacto. |
| Disponibilidad y asignación | `RecursosDisponibles.aspx`, `spRec_ActividadValidarSalas`, `spMod_ActividadCambiarUbicacion` | Probar los roles General, Postgrado, Génesis y espacios de Pregrado. Enviar dos reservas simultáneas para el mismo intervalo y confirmar una sola. Probar una serie con conflicto en una fecha intermedia. |
| Programación y PDF | `ProgramacionSalas.aspx`, `spRec_ActividadesUsoSalas` | Comparar salas, módulos y actividades para un día normal y uno de verano. Usar **Imprimir o guardar PDF** para verificar la misma tabla impresa. El PDF se guarda mediante el diálogo del navegador. |
| Auditoría | `AuditoriaActividades.aspx`, `spRec_ActividadesAuditoria` | Consultar una actividad editada, una baja y un folio histórico. Confirmar el permiso `PERMISSION_ACTIVITY_VIEW_AUDIT`. |
| Cursos | `cursos/Modificar.aspx.vb`, `spMod_DatosCurso`, `spPro_LlenaActividadesConClases` | Publicar la revisión desde el productor de prueba. Cambiar un horario, repetir la revisión y enviar una anterior. La última revisión aplicada controla el calendario. |
| Reservas | `spPro_LlenaActividadesConSalasReservadas`, API de Reservas | Crear o cancelar una reserva en el productor de prueba. Confirmar disponibilidad desde el mismo catálogo, incluso si la cancelación llega antes del alta. |
| Correo y Bloomberg | `AgregarActividad.aspx.vb`, `default.aspx.vb` | Forzar un fallo en el destino de pruebas. Verificar que el guardado se confirma y el reintento reutiliza la clave de idempotencia de la cola. |

La baja libera ocupación. La suspensión conserva la asignación y muestra el estado. Dos franjas con fin e inicio contiguos pueden usar la misma sala. La programación usa los módulos importados para cada fecha y muestra los horarios libres fuera de módulo.

## Datos y catálogos

1. Usar una copia de SAD de lectura compatible con la referencia de Postgrado. Ejecutar `scripts/LegacyTrialImport/ExportActivities.sql` con un folio máximo fijo y conservar cada resultado como JSON UTF-8. Los errores de extracción requieren cotejar los folios antes de reintentar.
2. Ejecutar `scripts/LegacyTrialImport/ExportAcademicCatalogs.sql` para las fechas y períodos habilitados. Adjuntar también las salas libres y profesores del catálogo institucional que deban ofrecerse en el piloto. Los lotes de catálogos usan `folios: []`, `activities: []`, `rooms` y un objeto `catalogs` con `courses`, `professors`, `modules` y `loanUsers`. Cada lote con referencias nuevas de profesores debe incluir su catálogo para que la simulación pueda comprobarlo.
3. Para una ocupación histórica gestionada por un productor, acordar la clave estable e incluir `origin` con `source`, `key` y `revision`. La misma clave debe salir del productor en eventos posteriores. Conciliar las ocupaciones generadas vigentes por clave antes de habilitar el envío.
4. Configurar por entorno `SAD_ACTIVITIES_PILOT_CONNECTION` y `SAD_ACTIVITIES_PILOT_SQL_SERVER`. Ejecutar la simulación y revisar los totales por período y categoría. Ejecutar la carga sobre el esquema ya migrado, repetirla y exigir cero inserciones en el segundo recorrido. Confirmar que los folios no clasificados se conservan.

```powershell
dotnet run --project scripts/LegacyTrialImport -- history <directorio>
dotnet run --project scripts/LegacyTrialImport -- history <directorio> --apply
```

Cada lote se confirma en una transacción. Si se interrumpe el recorrido, repetir sobre la misma copia y los mismos lotes. Guardar los JSON de datos autorizados fuera del repositorio.

## Configuración de preproducción

- Publicar API y SPA con `ASPNETCORE_ENVIRONMENT=Staging` y configurar `ConnectionStrings__SadActividades`, AppConfig y el cliente público de Keycloak de pruebas. Preparar los roles de la [matriz de permisos](permission-equivalences.md).
- Aplicar el script EF revisado al catálogo `Sad_Actividades`. Verificar la instancia, los triggers DDL y el historial de migraciones con el operador de base de datos.
- Habilitar `Activities__DedicatedPilot=true` y `Activities__EnableDedicatedWrites=true` después de la carga. El piloto usa las rutas dedicadas y los permisos individuales del usuario.
- Configurar `Activities__IntegrationClients__courses` y `Activities__IntegrationClients__reservations` con los clientes de servicio de Keycloak. Cada token debe tener el permiso `PERMISSION_ACTIVITY_EDIT_INTEGRATED_SCHEDULE`, acceso al módulo y el `azp` del origen correspondiente. Conectar los productores identificados en la matriz.
- Configurar `Activities__Notifications__mail__Url` y `Activities__Notifications__bloomberg__Url` con los receptores HTTPS de prueba e inyectar sus credenciales mediante configuración protegida. Cada receptor debe procesar el encabezado `Idempotency-Key`. Habilitar el despacho con `Activities__Notifications__Enabled=true`. Consultar intentos y último fallo en `NotificationOutbox` durante la aceptación.

### Contrato de cursos y reservas

Cada productor envía un `PUT /api/activities/dedicated/integrations/{source}` con una clave estable de ocurrencia y una revisión entera creciente por clave. Un alta o cambio lleva `cancelled: false` y `data` con tipo, título, intervalo civil, publicación, códigos de sala y referencia académica cuando el origen es `courses`. Una cancelación lleva `cancelled: true` y no incluye `data`. Un 409 indica un conflicto de ocupación para resolver en el productor. La revisión queda disponible para reintento porque la transacción se revierte.

Para comprobar un lote de integración, usar un JSONL que incluya `source` en cada evento y ejecutar `node scripts/apply-pilot-occurrences.mjs <archivo>`. La opción `--apply` requiere `SAD_ACTIVITIES_PILOT_URL` y un token de prueba por origen en `SAD_ACTIVITIES_COURSES_PILOT_TOKEN` o `SAD_ACTIVITIES_RESERVATIONS_PILOT_TOKEN`. El envío verifica primero la configuración pública del piloto.

## Recuperación del entorno de pruebas

Antes de abrir el acceso de usuarios, guardar una copia de la base conciliada, la versión del paquete y la configuración de pruebas. Para reiniciar el piloto, pausar escritores y despacho, conservar los resultados de prueba, restaurar esa copia en un catálogo de pruebas y repetir la validación de arranque, permisos y ocupación antes de reabrirlo.
