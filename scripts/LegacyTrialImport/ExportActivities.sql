-- Ejecutar contra una copia autorizada de SAD. La salida de JsonBatch se guarda como JSON UTF-8.
-- El lote siguiente usa NextFolio como @AfterFolio. Un resultado de cero filas termina la extracción.
SET NOCOUNT ON;
DECLARE @AfterFolio bigint = 0;
DECLARE @ThroughFolio bigint = 2147483647;
DECLARE @BatchSize int = 100;

IF @BatchSize < 1 OR @BatchSize > 250 OR @AfterFolio < 0 OR @ThroughFolio < @AfterFolio
    THROW 51000, 'El rango de extracción no es válido.', 1;

DECLARE @Folios TABLE (Id int NOT NULL PRIMARY KEY);
INSERT INTO @Folios
SELECT TOP (@BatchSize) Id FROM dbo.Actividades
WHERE Id > @AfterFolio AND Id <= @ThroughFolio
ORDER BY Id;

IF NOT EXISTS (SELECT 1 FROM @Folios) RETURN;

IF EXISTS (
    SELECT 1 FROM dbo.Actividades a JOIN @Folios f ON f.Id = a.Id
    WHERE a.Hasta <= a.Desde OR (ISNULL(a.Eliminada, 0) <> 0 AND a.FechaEliminacion IS NULL)
)
    THROW 51001, 'El lote contiene horarios o fechas de baja que requieren conciliación.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.Actividades a JOIN @Folios f ON f.Id = a.Id
    WHERE NULLIF(a.Periodo, '') IS NOT NULL AND NULLIF(a.Cod_Catedra, '') IS NOT NULL
      AND NULLIF(a.Cod_Seccion, '') IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.Cursos c WHERE c.Periodo = a.Periodo
          AND c.Cod_Catedra = a.Cod_Catedra AND c.Cod_Seccion = a.Cod_Seccion)
)
    THROW 51004, 'El lote contiene una referencia de curso sin catálogo.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.ActividadesRecursosAsignados r JOIN @Folios f ON f.Id = r.Id_Actividad
    WHERE r.Recurso <> 'PENDIENTE' AND NOT EXISTS (SELECT 1 FROM dbo.Salas s WHERE s.Cod_Sala = r.Recurso)
)
    THROW 51002, 'El lote tiene recursos que requieren una equivalencia de sala.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.ActividadesRecursosAsignados r JOIN @Folios f ON f.Id = r.Id_Actividad
    GROUP BY r.Id_Actividad HAVING COUNT(DISTINCT NULLIF(LTRIM(RTRIM(r.UsuarioContable)), '')) > 1
)
    THROW 51003, 'El lote tiene folios con más de un usuario contable. Deben conciliarse antes de importar.', 1;

DECLARE @HybridRooms TABLE (Code varchar(15) NOT NULL PRIMARY KEY);
INSERT INTO @HybridRooms VALUES
    ('H-001'), ('H-003'), ('H-005'), ('H-006'), ('H-101'), ('H-104'), ('H-105'), ('H-106'), ('H-107'),
    ('H-201'), ('H-301'), ('H-302'), ('H-303'), ('H-304'), ('H-305'), ('H-306'), ('H-307'), ('H-308'),
    ('H-309'), ('H-310'), ('P-101'), ('P-201'), ('P-206'), ('P-207'), ('P-208'), ('P-301'), ('P-302'),
    ('P-303'), ('P-304'), ('P-305'), ('P-307'), ('P-308'), ('P-309'), ('P-310'), ('P-311'), ('G-901'),
    ('G-902'), ('G-903'), ('G-904'), ('L-301'), ('L-401'), ('L-501'), ('L-601');

DECLARE @Activities nvarchar(max) = (
    SELECT a.Id AS folio, a.Tipo AS [type], a.Titulo AS title, a.Descripcion AS description,
           CASE t.Categoria WHEN 'DOCENCIA' THEN CAST(1 AS bit) WHEN 'OTRO' THEN CAST(0 AS bit) END AS teaching,
           CAST(a.Publicar AS bit) AS published, CAST(a.Suspendida AS bit) AS suspended,
           CONVERT(varchar(23), a.Desde, 126) AS startsAt, CONVERT(varchar(23), a.Hasta, 126) AS endsAt,
           CASE WHEN ISNULL(a.Eliminada, 0) <> 0 THEN a.FechaEliminacion AT TIME ZONE 'Pacific SA Standard Time' END AS deletedAt,
           NULLIF(LTRIM(RTRIM(a.Cod_Modulo)), '') AS moduleCode,
           COALESCE(NULLIF(LTRIM(RTRIM(loan.UsuarioContable)), ''), NULLIF(LTRIM(RTRIM(a.UsuarioIngreso)), '')) AS loanUsername,
           JSON_QUERY((
               SELECT c.Periodo AS period, c.Cod_Catedra AS code, c.Cod_Seccion AS section,
                      COALESCE(NULLIF(ca.Nom_Catedra, ''), c.Cod_Catedra) AS [name],
                      CAST(CASE WHEN ISNULL(c.Eliminado, 0) = 0 THEN 1 ELSE 0 END AS bit) AS active,
                      NULLIF(c.Tipo_AlumnoPostgrado, '') AS postgraduateStudentType,
                      NULLIF(c.ModalidadPostgrado, '') AS postgraduateModality,
                      NULLIF(NDB_Postgrado.dbo.PromocionPostgrado(c.Periodo, c.Cod_Catedra, c.Cod_Seccion), '') AS postgraduateCohort
               FROM dbo.Cursos c LEFT JOIN dbo.Catedras ca ON ca.Cod_Catedra = c.Cod_Catedra
               WHERE c.Periodo = a.Periodo AND c.Cod_Catedra = a.Cod_Catedra AND c.Cod_Seccion = a.Cod_Seccion
               FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER
           )) AS courseSection,
           JSON_QUERY(COALESCE(rooms.JsonArray, N'[]')) AS rooms,
           JSON_QUERY(COALESCE(professors.JsonArray, N'[]')) AS professorCodes,
           JSON_QUERY((
               SELECT h.Id AS id, h.Usuario AS actor, h.Fecha AT TIME ZONE 'Pacific SA Standard Time' AS recordedAt,
                      JSON_QUERY((
                          SELECT h.Tipo AS [type], h.Titulo AS title, h.Descripcion AS description,
                                 h.Desde AS startsAt, h.Hasta AS endsAt, h.Publicar AS published, h.Suspendida AS suspended,
                                 h.Eliminada AS deleted, h.Periodo AS period, h.Cod_Catedra AS course,
                                 h.Cod_Seccion AS section, h.Cod_Modulo AS module, h.Creacion AS created, h.Recursos AS rooms
                          FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER
                      )) AS snapshot
               FROM dbo.Audi_Actividades h WHERE h.Id_Actividad = a.Id
               ORDER BY h.Id
               FOR JSON PATH, INCLUDE_NULL_VALUES
           )) AS audit
    FROM dbo.Actividades a
    JOIN @Folios f ON f.Id = a.Id
    LEFT JOIN dbo.ActividadesTipos t ON t.Tipo = a.Tipo
    OUTER APPLY (
        SELECT MAX(NULLIF(LTRIM(RTRIM(r.UsuarioContable)), '')) UsuarioContable
        FROM dbo.ActividadesRecursosAsignados r WHERE r.Id_Actividad = a.Id
    ) loan
    OUTER APPLY (
        SELECT N'[' + STRING_AGG(N'"' + STRING_ESCAPE(CONVERT(nvarchar(max), r.Recurso), 'json') + N'"', N',')
            WITHIN GROUP (ORDER BY r.Recurso) + N']' AS JsonArray
        FROM (SELECT DISTINCT link.Recurso FROM dbo.ActividadesRecursosAsignados link
              WHERE link.Id_Actividad = a.Id AND link.Recurso <> 'PENDIENTE') r
    ) rooms
    OUTER APPLY (
        SELECT N'[' + STRING_AGG(N'"' + STRING_ESCAPE(CONVERT(nvarchar(max), cp.Cod_Profesor), 'json') + N'"', N',')
            WITHIN GROUP (ORDER BY cp.Cod_Profesor) + N']' AS JsonArray
        FROM (SELECT DISTINCT r.Cod_Profesor FROM dbo.Cursos_Profesores r
              WHERE r.Periodo = a.Periodo AND r.Cod_Catedra = a.Cod_Catedra AND r.Cod_Seccion = a.Cod_Seccion
                  AND r.Tipo = 'CATEDRA') cp
    ) professors
    ORDER BY a.Id
    FOR JSON PATH, INCLUDE_NULL_VALUES
);

DECLARE @Rooms nvarchar(max) = (
    SELECT s.Cod_Sala AS code, COALESCE(NULLIF(LTRIM(RTRIM(s.Sala)), ''), s.Cod_Sala) AS [name],
           s.Sector AS sector, CAST(ISNULL(s.Vigente, 0) AS bit) AS active,
           CAST(CASE WHEN EXISTS (SELECT 1 FROM @HybridRooms h WHERE h.Code COLLATE DATABASE_DEFAULT = s.Cod_Sala)
                THEN 1 ELSE 0 END AS bit) AS isHybrid
    FROM dbo.Salas s
    WHERE s.Cod_Sala <> 'PENDIENTE'
      AND EXISTS (SELECT 1 FROM dbo.ActividadesRecursosAsignados r JOIN @Folios f ON f.Id = r.Id_Actividad
                  WHERE r.Recurso = s.Cod_Sala)
    ORDER BY s.Cod_Sala
    FOR JSON PATH
);

DECLARE @Professors nvarchar(max) = (
    SELECT p.Cod_Persona AS code, CONCAT_WS(' ', p.Nombre1, NULLIF(p.Nombre2, ''), p.Apellido1, NULLIF(p.Apellido2, '')) AS [name],
           CAST(1 AS bit) AS active
    FROM dbo.Personas p
    WHERE EXISTS (
        SELECT 1 FROM dbo.Cursos_Profesores cp
        JOIN dbo.Actividades a ON a.Periodo = cp.Periodo AND a.Cod_Catedra = cp.Cod_Catedra AND a.Cod_Seccion = cp.Cod_Seccion
        JOIN @Folios f ON f.Id = a.Id
        WHERE cp.Cod_Profesor = p.Cod_Persona AND cp.Tipo = 'CATEDRA'
    )
    ORDER BY p.Cod_Persona
    FOR JSON PATH
);

SELECT (SELECT MAX(Id) FROM @Folios) AS NextFolio,
       (SELECT JSON_QUERY(N'[' + STRING_AGG(CONVERT(nvarchar(max), Id), N',') WITHIN GROUP (ORDER BY Id) + N']') AS folios,
               JSON_QUERY(@Activities) AS activities, JSON_QUERY(COALESCE(@Rooms, N'[]')) AS rooms,
               JSON_QUERY((SELECT JSON_QUERY(N'[]') AS courses, JSON_QUERY(COALESCE(@Professors, N'[]')) AS professors,
                                  JSON_QUERY(N'[]') AS modules, JSON_QUERY(N'[]') AS loanUsers
                           FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)) AS catalogs
        FROM @Folios FOR JSON PATH, WITHOUT_ARRAY_WRAPPER) AS JsonBatch;
