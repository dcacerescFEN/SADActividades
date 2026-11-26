# Etapa 4.2 — Recurrencia semanal
Rama `propuesta`. Entorno de pruebas; sin corte productivo ni escrituras en SAD legado.

## Specs
1. S1 — «quiero que las etapas tambien las separes por sub etapas asi es mas facil definir que continuar ahora continua con recurrencia».

## Tasks
- [x] T1 · S1 · Generar la serie semanal con límite inclusivo en una sola transacción, con validación previa, tope de repeticiones y auditoría de la serie · commit: `249bf03`.
- [x] T2 · S1 · Permitir elegir el límite desde la pantalla, refrescar las fechas afectadas y probar el recorrido completo · commit: pendiente.

## Log
- L1 — Límites y reglas acordadas a partir del legado (`../BBDD/Sad/Stored Procedures/dbo.spCre_Actividad.sql`): repetición cada siete días hasta el límite inclusive, alta completa o nula, edición y suspensión sobre una sola ocurrencia. En el modelo dedicado la serie son varias ocurrencias de una misma actividad.
- L2 — Tope propio de la migración: ninguna serie supera 52 repeticiones; un límite anterior a la fecha inicial o una cantidad mayor se rechazan antes de escribir. La zona horaria se mantiene como hora civil, igual que el alta individual.
- L3 — Alcance explícito: no se adopta `LimitePeriodica` del legado ni su cálculo de fechas; se usa una fecha límite inclusiva con paso semanal, que es verificable con pruebas deterministas.
- L4 — T1 implementada: `WeeklyOccurrences` calcula la serie con paso de siete días, límite inclusivo y tope de 52; el endpoint valida formato, límite anterior y exceso antes de leer datos; el comando escribe actividad, todas las ocurrencias y una sola auditoría de serie en una transacción, y devuelve los identificadores en orden cronológico. RED por constructor y miembros ausentes; GREEN 171/171 con LocalDB, incluida la conservación del payload individual cuando no se envía límite. Commit `249bf03`. Falta T2: la pantalla aún no envía `repeatUntil`.
- L5 — T2 implementada: campo opcional «Repetir hasta» solo en el alta, con la regla visible; validación en cliente de límite anterior y de series mayores a 52 sin descartar valores; el cuerpo sin límite conserva exactamente las claves anteriores; el refresco agrupa por fecha distinta y la edición no envía el campo. RED 6/7 sobre la base previa, GREEN 7/7; Angular 121/121 y build correcto. Commit `3c8f90d`. Sin verificación en navegador: el contrato se probó contra mocks.
