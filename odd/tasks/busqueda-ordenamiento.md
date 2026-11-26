# Etapa 4 — Operaciones restantes del legado
Rama `propuesta`. Trabajo sobre el entorno de pruebas; sin corte productivo ni escrituras en SAD legado.

## Specs
1. S1 — «comienz con T4»; alcance elegido: «Búsqueda y ordenamiento».

## Tasks
- [x] T1 · S1 · Buscar y ordenar en el modo dedicado de la pantalla, sin nuevas peticiones ni cambios de contrato · commit: pendiente.

## Log
- L1 — «que queda?» y elección de «Búsqueda y ordenamiento» entre las cinco operaciones de la etapa 4.
- L2 — Referencias: `docs/plan-migracion-sad-legado.md`, etapa 4; `docs/activity-calendar.md`, API dedicada y alta/edición. El legado ordena en memoria y busca por día, código o sección, título o profesor (`spRec_ActividadesXTexto`); no se adopta ese procedimiento. La búsqueda y el ordenamiento se resuelven en el cliente sobre las filas ya cargadas del modo dedicado: no agregan endpoints, permisos ni consultas, y no cambian la semántica de filtros del servidor. El modo legado conserva su comportamiento actual salvo que la mejora sea neutra para él.
- L3 — Implementado en el modo dedicado: búsqueda con debounce sobre título, tipo, curso, sección, categoría y ubicación, insensible a acentos y mayúsculas; orden estable por inicio, actividad, tipo, categoría, curso o fin, ascendente y descendente; contadores de cargadas frente a coincidentes; mensajes distintos para día vacío y búsqueda sin coincidencias. Sin peticiones nuevas ni cambios de C#. RED por superficie inexistente; Angular 114/114 y build correcto. Commit `997f8ff`.
- L4 — Límites: la hora de fin no tiene columna propia, así que se ordena desde el selector; las horas nulas ordenan como cadena vacía. Las tarjetas de la semana conservan "Sin actividades" por día mientras hay búsqueda activa; la distinción está en el mensaje global. Queda sin verificar en navegador.
