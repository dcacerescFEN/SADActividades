# Etapa 4.4 — Baja lógica individual
Rama `propuesta`. Entorno de pruebas; sin corte productivo ni escrituras en SAD legado.

## Specs
1. S1 — «continua con 4.4», subetapa 4.4: baja lógica individual, exclusión en listados y auditoría.

## Tasks
- [x] T1 · S1 · Dar de baja una ocurrencia con permiso según categoría persistida, versión, transacción y auditoría, y excluirla de lecturas · commit: pendiente.
- [x] T2 · S1 · Ofrecer la baja en la pantalla dedicada, con confirmación explícita y refresco de la fecha · commit: pendiente.

## Log
- L1 — Reglas: la baja es **lógica** (`DeletedAt`) y afecta **una ocurrencia**; el legado marca `Eliminada` y audita, y su calendario excluye las bajas. No se borra la actividad, ni sus salas, ni sus profesores: solo deja de leerse y de contar.
- L2 — Permiso por categoría persistida: `DELETE_TEACHING_ACTIVITY` o `DELETE_NON_TEACHING_ACTIVITY`. Una fila sin clasificar no autoriza.
- L3 — Idempotencia hacia el operador: una ocurrencia ya dada de baja no se lee, así que repetir la baja responde «no existe» en lugar de duplicar la auditoría.
- L4 — Concurrencia igual que edición y suspensión: dos versiones leídas; si la actividad cambió, no se escribe.
- L5 — La baja filtrada de varias actividades es la subetapa 5.4; aquí es una ocurrencia por operación.
- L6 — T1 en servidor: DELETE por categoría con versiones en parámetros de consulta, baja lógica de una ocurrencia, una auditoría "baja", exclusión en agenda, semana y detalle, y 404 al repetir. RED 23/26 y GREEN 220/220 con LocalDB. Commit `33e2afe`.
- L7 — T2 en pantalla: acción «Eliminar» solo en filas clasificadas y con escrituras disponibles, confirmación destructiva que nombra actividad, fecha y horario y aclara el alcance; versiones capturadas al abrir el diálogo, consulta escapada con encodeURIComponent por el base64, refresco de una sola fecha y 409 sin reintento. Angular 146/146 y build correcto. Pendiente de commit del padre y de verificación en navegador.
