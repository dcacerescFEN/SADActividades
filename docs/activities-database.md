# Base dedicada SADActividades

Las entidades viven en `src/Domain/Entities/SADActividades`. El contexto y los mapeos EF viven en Infrastructure; la migración `InitialActivitiesSchema` está en `src/Infrastructure/Data/Migrations`. Crea el esquema de actividades, ocurrencias, profesores por actividad, salas por ocurrencia, catálogos locales, auditoría, mapa de folios y cola de notificaciones. No importa datos, no cambia los procedimientos de SAD y no cambia la fuente del calendario actual.

## Configuración y aplicación

- Usá `ConnectionStrings:SadActividades` para el contexto `SadActivitiesContext`, con catálogo explícito `Sad_Actividades`. No se admite el catálogo `Sad` ni se reutiliza su cadena. Guardá credenciales en secretos de usuario en desarrollo o suministralas por configuración del entorno (`ConnectionStrings__SadActividades`); no las agregues a archivos versionados.
- La API no ejecuta migraciones al iniciar. Antes de actualizar, verificá en SQL Server, con la conexión dedicada, la identidad del servidor, `DB_NAME()`, las tablas existentes y el historial de EF. En la instalación inicial se espera que el catálogo ya exista, esté vacío y no sea compartido con otra aplicación. Si no coincide, detené la aplicación de la migración.
- Previsualizá el SQL con `dotnet ef migrations script` y los mismos selectores `--project`, `--startup-project`, `--context` y `-- --environment Development` del comando de abajo. `dotnet-ef` debe estar alineado con EF Core 10.0.15. No pases credenciales por argumentos ni habilites registro de datos sensibles.

Desde la raíz, con destino ya validado:

```sh
dotnet ef database update InitialActivitiesSchema --project src/Infrastructure --startup-project src/Web/WebApi --context SadActivitiesContext -- --environment Development
```

Después, verificá que el historial registra `InitialActivitiesSchema` y que están las diez tablas esperadas. No uses `database update 0` como rollback operativo: la reversión elimina las tablas y sus datos. Una reversión real requiere autorización y una estrategia de respaldo aparte.

## Clasificación para la etapa 3

La migración `AddActivityClassification` agrega `Activities.IsTeaching`, separado de `NeedsProfessorAssignment`. `NULL` significa que la clasificación no está verificada; no equivale a una actividad no docente. La migración no modifica filas anteriores, y la clasificación de una actividad importada previamente se debe verificar en el catálogo de tipos de SAD antes de habilitar filtros o permisos que dependan de ella. No se usa la presencia de un curso como sustituto de la categoría.

## Invariantes y límites

- Las fechas de ocurrencia conservan el horario civil de operación; la API futura debe definir la zona horaria al traducir filtros y presentar cambios de hora. Auditoría y baja guardan desplazamiento explícito.
- Las relaciones tienen claves foráneas. Los códigos de catálogo, los folios importados y las claves de deduplicación son únicos donde corresponde. `rowversion` permite detectar ediciones obsoletas.
- La migración no valida por sí sola que haya al menos un docente ni arbitra superposiciones de sala. Esas reglas pertenecen a los futuros comandos transaccionales. Tampoco rellena `IsHybrid` ni transforma los nombres de salas `OTRO`.
