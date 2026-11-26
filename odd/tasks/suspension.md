# Etapa 4.3 — Suspensión y reactivación
Rama `propuesta`. Entorno de pruebas; sin corte productivo ni escrituras en SAD legado.

## Specs
1. S1 — «continua con 4.3», subetapa 4.3: suspensión y reactivación por ocurrencia, con permiso propio y auditoría.

## Tasks
- [x] T1 · S1 · Cambiar el estado de suspensión de una ocurrencia con permiso según categoría persistida, versión, transacción y auditoría · commit: `6284a1b`.
- [x] T2 · S1 · Ofrecer suspender y reactivar en la pantalla dedicada, con confirmación y refresco de la fecha · commit: pendiente.

## Log
- L1 — Reglas: el cambio afecta **una ocurrencia**, como la edición y el legado (`spMod_ActividadSuspender` cambia estado, actor y fecha, y audita). No hay efecto sobre el resto de la serie.
- L2 — Permiso por categoría persistida, no por ruta declarada: `EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE` o `EDIT_NON_TEACHING_ACTIVITY_SUSPENSION_STATE` según `IsTeaching`; una fila sin clasificar no autoriza.
- L3 — Sin efecto externo en esta subetapa: el legado avisa a las aulas y a reservas externas al suspender; aquí solo se registra el estado y la auditoría. La integración es la subetapa 5.5.
- L4 — Repetir el mismo estado no escribe ni audita: se informa que no hubo cambio, para que un doble clic no ensucie la auditoría.
- L5 — T1 en servidor: comando por acción con categoría persistida, versiones, transacción y una auditoría "suspension"/"reactivacion"; repetir el estado no escribe. RED 19/23 y GREEN 194/194 con LocalDB. Commit `6284a1b`.
- L6 — T2 en pantalla: acción por fila con ícono y tooltip solo en filas clasificadas y con escrituras disponibles, confirmación que nombra actividad y fecha, ruta derivada de la categoría persistida, versiones del detalle, relectura tras el cambio y refresco por fecha; 409 descarta versiones. RED 8/11 y GREEN 133/133 Angular con build correcto. La vista semanal no ofrece la acción, igual que la edición. Pendiente de commit del padre y de verificación en navegador.
