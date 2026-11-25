# Etapa 1 — Línea base de lectura de SAD legado

[Plan de migración](plan-migracion-sad-legado.md). Estado: **etapa 1 cerrada; cobertura 4 de 4 casos y filtro de sector con resultados confirmado**. La comprobación automatizada en `main` (`a5e9195`) pasó 17/17 pruebas de calendario y contratos de procedimientos. Usa resultados simulados o valida contratos; no prueba paridad con SQL Server ni con la pantalla de SAD.

**Fuente elegida:** conexión de desarrollo de SAD en modo de solo lectura. La persona solicitante confirmó el entorno de desarrollo. Se compararon los procedimientos SQL directos con la API de `main` (`a5e9195`) usando el mismo catálogo y autenticación simulada en el host de prueba. No se consultó AppConfig ni se escribió en SAD.

## Muestra mínima

Seleccionar folios representativos de una actividad docente, una no docente, una suspendida y una con sala asignada. Un folio puede cubrir más de una condición. Usar un entorno autorizado y conservar en el repositorio solo identificadores anonimizados, parámetros y resultados de comparación; no incluir nombres de personas, descripciones sensibles ni cadenas de conexión.

| Caso | Comparación | Evidencia requerida |
| --- | --- | --- |
| Consulta diaria | En SAD, abrir la fecha; en SADActividades, consultar `GET /api/activities?date=AAAA-MM-DD&category=-100&sector=TODOS&location=TODAS`. | Comparar conteo, conjunto y orden de folios, horarios, publicación y suspensión. |
| Docente y no docente | Repetir con `category=1` y `category=0`, sin cambiar los demás filtros. | Confirmar qué folios entran y cuáles quedan excluidos en cada consulta. |
| Sector y ubicación | Repetir por sector y por código de sala; comprobar también un filtro que no devuelve filas. | Comparar opciones del catálogo y folios devueltos, conservando el nombre del sector y el código de ubicación. |
| Detalle | Abrir cada folio en SAD y consultar `GET /api/activities/{id}`. | Comparar título y tipo, fecha y horario, curso/sección, módulo, período, salas y publicación cuando estén presentes; registrar valores nulos y campos no expuestos. |

## Primera comparación real — 24 de noviembre de 2026

| Consulta | SAD / API | Resultado |
| --- | --- | --- |
| Todas las categorías | 46 / 46 | Coinciden folios, orden y campos comparados. |
| Docentes | 27 / 27 | Coinciden; `F1` es docente y tiene sala. |
| No docentes | 19 / 19 | Coinciden; `F2` es no docente. |
| Ubicación con resultados | 1 / 1 | Coinciden. |
| Sector elegido | 0 / 0 | Coincide el resultado vacío; no prueba un sector que devuelva filas. |
| Ubicación sin coincidencias | 0 / 0 | Coinciden. |
| Detalle y catálogos | 2 folios; tipos y ubicaciones | Sin diferencias en los campos comparados. |

La búsqueda inicial de 90 días no incluía el folio suspendido de 2025. Los casos faltantes se verificaron con los dos folios de referencia indicados por la persona solicitante, registrados aquí como `F3` y `F4`.

## Verificación de cierre

| Caso | Parámetros | Resultado |
| --- | --- | --- |
| Suspendida `F3` | `2025-12-24`, todas las categorías, todos los sectores y ubicaciones | SAD legado y la API devolvieron el folio una vez, marcado como suspendido. El detalle estuvo accesible en ambos. |
| Sector `OTRO`, folio `F4` | `2026-11-25`, todas las categorías y ubicaciones | Ambos devolvieron exclusivamente el mismo folio. El legado devolvió 50 filas sin el filtro de sector. |

No se observaron diferencias en los dos casos de cierre. El comparador dirigido pasó 1/1 y quedó bajo `.artifacts/legacy-baseline-tools/Stage1TargetedProbe.cs` (local, no versionado). Esta evidencia compara procedimientos con la API, no la presentación del sitio legado ni una sesión real de Keycloak. No hubo escrituras ni migraciones.

Para repetir la muestra del 24 de noviembre, usar las combinaciones de la tabla con los mismos parámetros en SQL y en la API. Seleccionar el primer folio de cada categoría en el orden de SAD para reproducir `F1`/`F2`. El programa temporal empleado quedó fuera del proyecto de tests, en `.artifacts/legacy-baseline-tools/Stage1LocalProbe.cs` (local, no versionado).

## Registro de resultados

Por cada ejecución, registrar: entorno de referencia, fecha consultada, filtros, folio anonimizado, campo o regla, resultado esperado, resultado observado y estado (`coincide`, `diferencia`, `no comprobado`). Ejecutar ambas consultas sobre la misma muestra sin cambios entre lecturas. Una diferencia queda abierta hasta determinar si es una transformación esperada, un defecto o una decisión de alcance.

La etapa cierra cuando otra persona puede repetir las comparaciones y los desvíos están registrados por folio y regla. Esta etapa no aplica migraciones ni modifica datos.
