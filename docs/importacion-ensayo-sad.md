# Ensayo de importación de SAD en LocalDB

Etapa 2 del [plan de migración](plan-migracion-sad-legado.md). El importador no usa la configuración de la API, no se conecta a SAD y no admite servidores remotos, `Sad` ni `Sad_Actividades`. Carga una muestra explícita de hasta 20 folios en la instancia local `SadActivitiesTrial`. Usa un sufijo nuevo para cada catálogo de ensayo; no ejecutes esto contra el catálogo compartido.

## Ejecución

Desde la raíz, con SQL Server LocalDB instalado en Windows:

```sh
sqllocaldb create SadActivitiesTrial -s

dotnet run --project scripts/LegacyTrialImport -- init MiEnsayo
dotnet run --project scripts/LegacyTrialImport -- import MiEnsayo .artifacts/muestra.json
dotnet run --project scripts/LegacyTrialImport -- import MiEnsayo .artifacts/muestra.json
```

`init` aplica la migración EF al catálogo local nuevo. No reutiliza un catálogo existente. La segunda carga de la misma instantánea debe reportar `Insertadas: 0`, con las mismas ocurrencias y vínculos. La herramienta no actualiza ni sobrescribe discrepancias: si encuentra un conflicto, revierte toda esa ejecución. No notifica, reserva ni elimina datos.

## Contrato de la muestra

La entrada es JSON. Usa fechas de hora civil sin `Z` ni desplazamiento. Solo incluye las salas referenciadas por los folios, con sus códigos y nombres canónicos. Un curso se representa con la terna completa; usa `null` solo si la actividad no tiene curso. Ejemplo **sintético**:

```json
{
  "folios": [1],
  "activities": [{
    "folio": 1, "type": "CLASE", "title": "Actividad de ensayo", "description": null,
    "teaching": true, "published": true, "suspended": false,
    "startsAt": "2025-12-24T09:00:00", "endsAt": "2025-12-24T10:00:00",
    "courseSection": { "period": "20252", "code": "MAT01", "section": "1", "name": "Curso de ensayo", "active": true },
    "rooms": ["A1"]
  }],
  "rooms": [{ "code": "A1", "name": "Sala de ensayo", "sector": "OTRO", "active": true, "isHybrid": false }]
}
```

Para un ensayo real, selecciona únicamente los folios autorizados y conserva datos de origen solo en el entorno aprobado. La herramienta mantiene una actividad y una ocurrencia por folio; no reconstruye series ni profesores. Una actividad docente queda marcada como pendiente de profesor. El catálogo general de profesores y aspectos que el esquema aún no proyecta —módulo, categoría persistida o nombre de sector— deben quedar como brechas de comparación, no declararse migrados.

## Resultado en `Sad_Actividades`

El esquema ya estaba aplicado y se verificó sin ejecutar DDL nuevamente. La muestra autorizada se consultó por cuatro folios explícitos, conservando tipo, horarios, publicación, suspensión, tres vínculos de curso y cuatro asignaciones de sala. La carga en el catálogo dedicado usó títulos de ensayo en lugar de los títulos libres y no copió descripciones ni profesores. La primera pasada insertó cuatro actividades y ocurrencias; la segunda insertó cero y verificó las cuatro existentes. No hubo escrituras en SAD legado ni notificaciones.

El CLI anterior permanece limitado a LocalDB. La carga autorizada usó un ejecutor local de esta sesión y `ImportIntoMigratedTrialAsync`, que exige la instancia previamente verificada, el catálogo ya migrado y el estado esperado de cada pasada. El ensayo no cambia la fuente de lectura de la API ni acredita paridad de campos fuera del esquema; esos límites se mantienen para la etapa 3.

## Pruebas

```sh
SAD_TRIAL_LOCALDB_TEST=1 dotnet test tests/WebApi.Tests/WebApi.Tests.csproj -p:SpaBuildOnPublish=false --filter FullyQualifiedName~LegacyTrialImportTests
```

La prueba LocalDB usa datos sintéticos, crea un catálogo único y comprueba la migración, dos pasadas, los vínculos, la ausencia de profesores inferidos y la reversión ante un conflicto. No borra el catálogo creado automáticamente.
