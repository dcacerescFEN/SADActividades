-- Catálogos de una fecha y período en una copia de SAD. Guardar JsonBatch como JSON UTF-8.
DECLARE @Day date = NULL;              -- Fecha que se habilitará en el piloto.
DECLARE @Period varchar(20) = NULL;     -- Período utilizado por los selectores.
DECLARE @CourseOffset int = 0;         -- Usar 250, 500, etc. para períodos con más secciones.

SET NOCOUNT ON;
SET DATEFIRST 1;

IF @Day IS NULL OR NULLIF(@Period, '') IS NULL OR @CourseOffset < 0
    THROW 51000, 'Indique la fecha, el período y un desplazamiento válido.', 1;

DECLARE @TermType varchar(10);
SELECT @TermType = CASE WHEN p.PeriodoExtraordinario <> 0 THEN 'VERANO' ELSE 'NORMAL' END
FROM dbo.Periodos_Academicos p
WHERE p.Tipo = 'SEMESTRAL' AND p.Periodo = @Period AND @Day BETWEEN p.InicioPeriodo AND p.FinPeriodo;

IF @TermType IS NULL
    THROW 51001, 'No se encontró un período semestral para la fecha declarada.', 1;

DECLARE @Modules TABLE (Code varchar(50) NOT NULL, [Start] time NOT NULL, [End] time NOT NULL);
INSERT INTO @Modules
SELECT DISTINCT m.Cod_Modulo, CAST(m.Desde AS time), CAST(m.Hasta AS time)
FROM dbo.ModulosHorario m
WHERE m.Vigente = 1 AND m.Tipo = @TermType
    AND (@TermType = 'NORMAL'
         OR (@Period BETWEEN m.PeriodoVigenciaDesde AND m.PeriodoVigenciaHasta AND m.Escuela = 'PREGRADO'
             AND m.Modulo LIKE CASE DATEPART(weekday, @Day) WHEN 5 THEN 'VI%' WHEN 6 THEN N'SÁ%' ELSE m.Modulo END
             AND ISNUMERIC(m.Cod_Modulo) = CASE WHEN DATEPART(weekday, @Day) >= 5 THEN 0 ELSE 1 END));

IF EXISTS (SELECT 1 FROM @Modules GROUP BY Code HAVING COUNT(*) > 1)
    THROW 51002, 'Un código de módulo tiene más de un horario. Conciliar el catálogo antes de importarlo.', 1;

DECLARE @Courses nvarchar(max) = (
    SELECT c.Periodo AS period, c.Cod_Catedra AS code, c.Cod_Seccion AS section,
           COALESCE(NULLIF(ca.Nom_Catedra, ''), c.Cod_Catedra) AS [name],
           CAST(CASE WHEN ISNULL(c.Eliminado, 0) = 0 THEN 1 ELSE 0 END AS bit) AS active,
           NULLIF(c.Tipo_AlumnoPostgrado, '') AS postgraduateStudentType,
           NULLIF(c.ModalidadPostgrado, '') AS postgraduateModality,
           NULLIF(NDB_Postgrado.dbo.PromocionPostgrado(c.Periodo, c.Cod_Catedra, c.Cod_Seccion), '') AS postgraduateCohort
    FROM dbo.Cursos c LEFT JOIN dbo.Catedras ca ON ca.Cod_Catedra = c.Cod_Catedra
    WHERE c.Periodo = @Period
    ORDER BY c.Cod_Catedra, c.Cod_Seccion OFFSET @CourseOffset ROWS FETCH NEXT 250 ROWS ONLY
    FOR JSON PATH, INCLUDE_NULL_VALUES
);

DECLARE @LoanUsers nvarchar(max) = (
    SELECT u.Usuario AS username, COALESCE(NULLIF(TRIM(CONCAT_WS(' ', u.Nombres, u.Apellidos)), ''), u.Usuario) AS [name],
           CAST(ISNULL(u.Activo, 0) AS bit) AS active
    FROM dbo.Usuarios u
    WHERE EXISTS (
        SELECT 1 FROM dbo.Permisos p WHERE p.Usuario = u.Usuario
          AND p.Servicio IN ('agregar actividades no docentes', 'agregar actividades docentes', '*')
    ) AND ISNULL(u.Observaciones, '') <> N'Infotecnología'
    ORDER BY u.Usuario
    FOR JSON PATH
);

SELECT (
    SELECT JSON_QUERY(N'[]') AS folios, JSON_QUERY(N'[]') AS activities, JSON_QUERY(N'[]') AS rooms,
           JSON_QUERY((
               SELECT JSON_QUERY(COALESCE(@Courses, N'[]')) AS courses, JSON_QUERY(N'[]') AS professors,
                      JSON_QUERY(COALESCE(@LoanUsers, N'[]')) AS loanUsers,
                      JSON_QUERY((SELECT @Day AS [date], Code AS code, [Start] AS [start], [End] AS [end]
                                  FROM @Modules ORDER BY [Start], Code FOR JSON PATH)) AS modules
               FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
           )) AS catalogs
    FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
) AS JsonBatch;
