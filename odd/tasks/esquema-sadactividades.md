# Esquema inicial de SADActividades
Rama `propuesta`. Introducir persistencia independiente sin cambiar las lecturas existentes del SAD legado.

## Specs
1. S1 — «agregue la cadena de conexion de sadactividades quiero que hagas las tablas y despues apliques la migracion».
2. S2 — «las migraciones queda en infraestruccutra /Data/Migrations».

3. S3 — «ya lo guarde la clave, pero la migracion esta mal se deben crear las entiendades en Domain/Entities/SADActividades».

## Tasks
- [x] T1 · S1–S2 · Implementar y verificar el modelo y la migración inicial EF Core en Infrastructure, con documentación operativa · commit: `8bb4942`.
- [x] T3 · S2–S3 · Mover las entidades a Domain/Entities/SADActividades y verificar que la migración inicial conserva su SQL · commit: `d417283`.
- [ ] T2 · S1 · Validar el destino configurado y el estado previo, aplicar solo la migración inicial al catálogo dedicado y verificar esquema e historial · commit: —.

## Log
- L1 — «agregue la cadena de conexion de sadactividades quiero que hagas las tablas y despues apliques la migracion, las migraciones queda en infraestruccutra /Data/Migrations».
- L2 — Alcance: esquema de la propuesta para actividades, ocurrencias, profesores, salas, catálogos locales, auditoría, folios legados y entregas pendientes. No carga de datos, no corte, no escrituras en SAD legado. `dotnet ef` no está instalado; preparar herramienta aislada y alineada a EF Core 10.0.15.
- L3 — «la cadena esta en el appsetings.Development.json». Se verificó solo la presencia de la clave, sin imprimir valores: `src/Web/WebApi/appsettings.Development.json` no contiene `ConnectionStrings:SadActividades`, y la variable de entorno correspondiente tampoco estaba presente. No se intentó `database update` ni se usó `Sad`.
- L4 — `dotnet-ef` 10.0.15 aislado; RED 0/2. Primer GREEN falló por referencia de reflexión a la clase `ConfigureServices` de WebApi; se reemplazó por resolución tipada. Corrida final 87/87; EF confirmó que modelo y snapshot coinciden. Verificación independiente estática: estructura y separación conformes, runner aislado no disponible para prueba funcional. ASSESS alto por DDL no disponible (`package-local-binary-missing`).
- L5 — Corte `fb7d69e..8bb4942`: 275 líneas de contexto, pruebas y documentación más 1174 de migración/snapshot generados por EF. T2 bloqueada hasta que exista la configuración dedicada; no se consultó ni modificó ninguna base.
- L6 — «ya lo guarde la clave, pero la migracion esta mal se deben crear las entiendades en Domain/Entities/SADActividades». Presencia de la clave confirmada sin imprimir la cadena. T3 precede a T2.
- L7 — RED 1/2 por namespace incorrecto; se movieron diez clases a Domain. Pasaron 87/87 pruebas, incluida la comparación EF de modelo y snapshot; `Up` y `Down` no cambiaron, confirmado por revisión independiente. La comprobación CLI adicional no se ejecutó porque desapareció la instalación temporal, pero la misma comprobación de EF corre en la suite.
- L8 — Se reparó la sintaxis de la clave local sin modificar ni registrar las credenciales. Su catálogo es `Sad_Actividades`; guardia de configuración alineada en `b4f3868`. Preflight básico confirmado (catálogo dedicado, existente, escribible, con permisos DDL), pero preflight ampliado de seguridad falló; no se aplicó la migración. El diagnóstico de solo lectura confirmó cero objetos de usuario, cero triggers DDL habilitados del catálogo y falta de visibilidad de las definiciones de instancia; cero triggers visibles a ese nivel no prueba su ausencia. T2 espera comprobación del DBA de triggers DDL de instancia aplicables y una ventana sin DDL concurrente. La evaluación nativa no está disponible (`package-local-binary-missing`).
