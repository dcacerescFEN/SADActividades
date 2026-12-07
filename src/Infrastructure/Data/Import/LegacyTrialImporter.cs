using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Domain.Entities.SADActividades;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data.Import;

public sealed record LegacyTrialBatch(long[] Folios, LegacyTrialRow[] Activities, LegacyTrialRoom[] Rooms,
    LegacyPilotCatalogs? Catalogs = null);
public sealed record LegacyTrialRow(long Folio, string Type, string Title, string? Description,
    bool? Teaching, bool Published, bool Suspended, DateTime StartsAt, DateTime EndsAt,
    LegacyTrialCourse? CourseSection, string[] Rooms, DateTimeOffset? DeletedAt = null,
    string? ModuleCode = null, string? LoanUsername = null, string[]? ProfessorCodes = null, LegacyPilotAudit[]? Audit = null,
    LegacyPilotOrigin? Origin = null);
public sealed record LegacyTrialCourse(string Period, string Code, string Section, string Name, bool Active,
    string? PostgraduateStudentType = null, string? PostgraduateModality = null, string? PostgraduateCohort = null);
public sealed record LegacyTrialRoom(string Code, string Name, string Sector, bool Active, bool IsHybrid);
public sealed record LegacyPilotProfessor(string Code, string Name, bool Active);
public sealed record LegacyPilotModule(DateOnly Date, string Code, TimeOnly Start, TimeOnly End);
public sealed record LegacyPilotLoanUser(string Username, string Name, bool Active);
public sealed record LegacyPilotAudit(long Id, string? Actor, DateTimeOffset RecordedAt, JsonElement Snapshot);
public sealed record LegacyPilotOrigin(string Source, string Key, long Revision);
public sealed record LegacyPilotCatalogs(LegacyTrialCourse[] Courses, LegacyPilotProfessor[] Professors,
    LegacyPilotModule[] Modules, LegacyPilotLoanUser[] LoanUsers);
public sealed record LegacyTrialResult(int Inserted, int Unchanged, int Occurrences, int RoomLinks);

/// <summary>Carga explícita de una muestra en una base SQL LocalDB de ensayo.</summary>
public static class LegacyTrialImporter
{
    private const string Instance = @"(localdb)\SadActivitiesTrial";
    private static readonly StringComparer KeyComparer = StringComparer.OrdinalIgnoreCase;

    public static void ValidateDestination(string connection)
    {
        SqlConnectionStringBuilder builder;
        try { builder = new SqlConnectionStringBuilder(connection); }
        catch (ArgumentException) { throw new InvalidOperationException("La conexión de ensayo no es válida."); }
        if (!KeyComparer.Equals(Instance, builder.DataSource) || !builder.IntegratedSecurity
            || !Regex.IsMatch(builder.InitialCatalog, @"\ASad_Actividades_Trial_[a-zA-Z0-9_]{1,40}\z")
            || builder.AttachDBFilename.Length != 0 || builder.FailoverPartner.Length != 0 || builder.UserInstance)
            throw new InvalidOperationException("El ensayo solo admite un catálogo Sad_Actividades_Trial_* en LocalDB SadActivitiesTrial.");
    }

    /// <summary>Lee una instantánea que declara explícitamente todos sus campos, incluso los anulables.</summary>
    public static async Task<LegacyTrialBatch> ParseSnapshotAsync(Stream stream, CancellationToken cancellationToken = default)
        => await ReadBatchAsync(stream, 20, cancellationToken);

    public static async Task<LegacyTrialBatch> ParseHistoryBatchAsync(Stream stream, CancellationToken cancellationToken = default)
        => await ReadBatchAsync(stream, 250, cancellationToken);

    private static async Task<LegacyTrialBatch> ReadBatchAsync(Stream stream, int maxFolios, CancellationToken cancellationToken)
    {
        var batch = await JsonSerializer.DeserializeAsync<LegacyTrialBatch>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }, cancellationToken) ?? throw new InvalidDataException("La muestra está vacía.");
        Validate(batch, maxFolios);
        return batch;
    }

    public static void Validate(LegacyTrialBatch batch) => Validate(batch, 20);

    private static void Validate(LegacyTrialBatch batch, int maxFolios)
    {
        var historical = maxFolios > 20;
        if (batch.Folios is null || (!historical && batch.Folios.Length == 0)
            || batch.Folios.Length > maxFolios || batch.Activities is null || batch.Rooms is null
            || batch.Folios.Any(id => id <= 0) || batch.Folios.Distinct().Count() != batch.Folios.Length
            || batch.Activities.Any(row => row is null)
            || !batch.Folios.Order().SequenceEqual(batch.Activities.Select(x => x.Folio).Order()))
            throw new InvalidDataException($"El lote debe corresponder exactamente a entre 1 y {maxFolios} folios únicos explícitos.");

        var rooms = new HashSet<string>(KeyComparer);
        foreach (var room in batch.Rooms)
        {
            if (room is null || !Valid(room.Code, 15, key: true) || !Valid(room.Name, 200)
                || !Valid(room.Sector, 50, key: true) || !rooms.Add(room.Code)
                || KeyComparer.Equals(room.Code, "PENDIENTE"))
                throw new InvalidDataException("El catálogo contiene una sala inválida o repetida.");
        }
        foreach (var row in batch.Activities)
        {
            if (!Valid(row.Type, 30) || !Valid(row.Title, 200) || row.Description?.Length > 1000
                || row.StartsAt == default || row.EndsAt <= row.StartsAt
                || row.StartsAt.Kind != DateTimeKind.Unspecified || row.EndsAt.Kind != DateTimeKind.Unspecified
                || row.Rooms is null || row.Rooms.Any(code => !Valid(code, 15, key: true) || !rooms.Contains(code))
                || row.Rooms.Distinct(KeyComparer).Count() != row.Rooms.Length)
                throw new InvalidDataException($"El folio {row.Folio} tiene campos, salas u horario inválidos.");
            if (row.CourseSection is { } c && !ValidCourse(c))
                throw new InvalidDataException($"El folio {row.Folio} tiene una sección de curso inválida.");
            if (row.ModuleCode is { } module && !Valid(module, 50, key: true)
                || row.LoanUsername is { } loan && !Valid(loan, 30, key: true)
                || row.ProfessorCodes is { } professors && (professors.Any(code => !Valid(code, 20, key: true))
                    || professors.Distinct(KeyComparer).Count() != professors.Length)
                || row.Audit is { } audit && (audit.Any(item => item is null || item.Id <= 0 || item.RecordedAt == default
                    || item.Actor?.Length > 256 || item.Snapshot.ValueKind != JsonValueKind.Object)
                    || audit.Select(item => item.Id).Distinct().Count() != audit.Length)
                || row.Origin is { } origin && (origin.Source is not ("courses" or "reservations") || origin.Revision <= 0
                    || origin.Key is not { Length: >= 1 and <= 150 } || !origin.Key.All(c => char.IsAsciiLetterOrDigit(c)
                        || c is '-' or '_' or ':' or '.')))
                throw new InvalidDataException($"El folio {row.Folio} tiene referencias o auditoría inválidas.");
        }
        if (!historical && (batch.Catalogs is not null || !rooms.SetEquals(batch.Activities.SelectMany(row => row.Rooms))))
            throw new InvalidDataException("La muestra no debe incluir salas ajenas a los folios seleccionados.");
        if (batch.Catalogs is { } catalogs
            && (catalogs.Courses is null || catalogs.Courses.Any(x => x is null || !ValidCourse(x))
                || catalogs.Professors is null || catalogs.Professors.Any(x => x is null
                    || !Valid(x.Code, 20, key: true) || !Valid(x.Name, 200))
                || catalogs.Modules is null || catalogs.Modules.Any(x => x is null || x.Date == default
                    || !Valid(x.Code, 50, key: true) || x.End <= x.Start)
                || catalogs.LoanUsers is null || catalogs.LoanUsers.Any(x => x is null
                    || !Valid(x.Username, 30, key: true) || !Valid(x.Name, 200))))
            throw new InvalidDataException("El lote contiene una referencia de catálogo inválida.");
    }

    private static bool ValidCourse(LegacyTrialCourse course) =>
        Valid(course.Period, 20, key: true) && Valid(course.Code, 30, key: true) && Valid(course.Section, 2, key: true)
        && Valid(course.Name, 200) && course.PostgraduateStudentType is null or { Length: <= 100 }
        && course.PostgraduateModality is null or { Length: <= 100 } && course.PostgraduateCohort is null or { Length: <= 100 };

    /// <summary>Importa la muestra en una transacción o rechaza íntegramente cualquier conflicto.</summary>
    public static async Task<LegacyTrialResult> ImportAsync(string connection, LegacyTrialBatch batch,
        CancellationToken cancellationToken = default)
    {
        await using var context = Open(connection);
        return await ImportCoreAsync(context, batch, expectedExisting: null, cancellationToken);
    }

    /// <summary>Procesa un lote repetible del historial sobre un destino de piloto comprobado.</summary>
    public static async Task<LegacyTrialResult> ImportHistoryBatchAsync(string connection, string expectedServer,
        LegacyTrialBatch batch, bool validateOnly, CancellationToken ct = default)
    {
        await using var context = await OpenPilotAsync(connection, expectedServer, ct);
        return await ImportCoreAsync(context, batch, expectedExisting: null, ct, maxFolios: 250, validateOnly);
    }

    /// <summary>Ejecuta el flujo de historial con el mismo aislamiento que el ensayo LocalDB.</summary>
    public static async Task<LegacyTrialResult> ImportHistoryInLocalTrialAsync(string connection,
        LegacyTrialBatch batch, bool validateOnly, CancellationToken ct = default)
    {
        await using var context = Open(connection);
        return await ImportCoreAsync(context, batch, expectedExisting: null, ct, maxFolios: 250, validateOnly);
    }

    /// <summary>Importa solo en el catálogo de pruebas ya migrado; no ejecuta DDL.</summary>
    public static async Task<LegacyTrialResult> ImportIntoMigratedTrialAsync(string connection, string expectedServer,
        LegacyTrialBatch batch, bool verifyOnly, CancellationToken cancellationToken = default)
    {
        await using var context = await OpenPilotAsync(connection, expectedServer, cancellationToken);
        return await ImportCoreAsync(context, batch, verifyOnly ? batch.Folios.Length : 0, cancellationToken);
    }

    private static async Task<SadActivitiesContext> OpenPilotAsync(string connection, string expectedServer, CancellationToken ct)
    {
        var parsed = new SqlConnectionStringBuilder(connection);
        if (!KeyComparer.Equals(parsed.InitialCatalog, "Sad_Actividades")
            || string.IsNullOrWhiteSpace(parsed.DataSource) || parsed.AttachDBFilename.Length != 0
            || parsed.FailoverPartner.Length != 0 || parsed.UserInstance)
            throw new InvalidOperationException("La carga requiere el catálogo de pruebas Sad_Actividades ya migrado.");
        if (string.IsNullOrWhiteSpace(expectedServer)) throw new InvalidOperationException("Falta verificar la instancia SQL de pruebas.");
        var context = new SadActivitiesContext(new DbContextOptionsBuilder<SadActivitiesContext>()
            .UseSqlServer(parsed.ConnectionString, sql => sql.CommandTimeout(30)).Options);
        try
        {
            await context.Database.OpenConnectionAsync(ct);
            var server = await context.Database.SqlQueryRaw<string>("SELECT CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')) AS [Value]")
                .SingleAsync(ct);
            if (!KeyComparer.Equals(server, expectedServer))
                throw new InvalidOperationException("La instancia SQL no coincide con la verificada.");
            if ((await context.Database.GetPendingMigrationsAsync(ct)).Any())
                throw new InvalidOperationException("El destino de pruebas debe tener aplicado el esquema vigente.");
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Completa la clasificación de los folios ya importados usando una correspondencia verificada
    /// en el origen. No infiere categorías y no sobrescribe una clasificación contradictoria.
    /// </summary>
    public static async Task<int> ClassifyImportedAsync(string connection, string expectedServer,
        IReadOnlyDictionary<long, bool> verified, string actor, CancellationToken cancellationToken = default)
    {
        if (verified.Count is 0 or > 20 || verified.Keys.Any(x => x <= 0) || string.IsNullOrWhiteSpace(actor)
            || actor.Length > 256 || actor.Any(char.IsControl) || string.IsNullOrWhiteSpace(expectedServer))
            throw new InvalidDataException("La clasificación verificada o el actor no son válidos.");
        var parsed = new SqlConnectionStringBuilder(connection);
        if (!KeyComparer.Equals(parsed.InitialCatalog, "Sad_Actividades") || string.IsNullOrWhiteSpace(parsed.DataSource)
            || parsed.AttachDBFilename.Length != 0 || parsed.FailoverPartner.Length != 0 || parsed.UserInstance)
            throw new InvalidOperationException("La clasificación requiere el catálogo de pruebas Sad_Actividades ya migrado.");
        await using var context = new SadActivitiesContext(new DbContextOptionsBuilder<SadActivitiesContext>()
            .UseSqlServer(parsed.ConnectionString, sql => sql.CommandTimeout(20)).Options);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var server = await context.Database.SqlQueryRaw<string>("SELECT CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')) AS [Value]")
            .SingleAsync(cancellationToken);
        if (!KeyComparer.Equals(server, expectedServer)) throw new InvalidOperationException("La instancia SQL no coincide con la verificada.");

        var schema = await context.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN DB_NAME() = N'Sad_Actividades' AND COL_LENGTH(N'dbo.Activities', N'IsTeaching') IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM sys.triggers WHERE is_disabled = 0 AND parent_class = 1)
                THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync(cancellationToken);
        if (schema != 1) throw new InvalidOperationException("El esquema de pruebas no admite la clasificación todavía.");

        return await ClassifyCoreAsync(context, verified, actor, cancellationToken);
    }

    /// <summary>Aplica la clasificación sobre un contexto de ensayo explícito; administra su propia transacción.</summary>
    public static async Task<int> ClassifyCoreAsync(SadActivitiesContext context, IReadOnlyDictionary<long, bool> verified,
        string actor, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var maps = await context.Set<LegacyActivityMap>().ToDictionaryAsync(x => x.SadActivityId, x => x.ActivityOccurrenceId, cancellationToken);
        if (!maps.Keys.Order().SequenceEqual(verified.Keys.Order()))
            throw new InvalidDataException("La clasificación verificada no corresponde exactamente a los folios importados.");

        var updated = 0;
        foreach (var (folio, teaching) in verified.OrderBy(x => x.Key))
        {
            var occurrence = await context.Set<ActivityOccurrence>().FindAsync([maps[folio]], cancellationToken)
                ?? throw new InvalidDataException($"El folio {folio} no tiene ocurrencia asociada.");
            var activity = await context.Set<Activity>().FindAsync([occurrence.ActivityId], cancellationToken)
                ?? throw new InvalidDataException($"El folio {folio} no tiene actividad asociada.");
            if (activity.IsTeaching == teaching) continue;
            if (activity.IsTeaching is not null) throw new InvalidDataException($"El folio {folio} ya tiene otra clasificación.");
            activity.IsTeaching = teaching;
            context.Add(new ActivityAudit
            {
                ActivityId = activity.Id,
                ActivityOccurrenceId = occurrence.Id,
                Actor = actor,
                Action = "clasificacion-verificada",
                RecordedAt = DateTimeOffset.UtcNow,
                Payload = $"{{\"folio\":{folio},\"isTeaching\":{teaching.ToString().ToLowerInvariant()}}}",
            });
            updated++;
        }
        await context.SaveChangesAsync(cancellationToken);
        var classified = await (from map in context.Set<LegacyActivityMap>()
                                join occurrence in context.Set<ActivityOccurrence>() on map.ActivityOccurrenceId equals occurrence.Id
                                join activity in context.Set<Activity>() on occurrence.ActivityId equals activity.Id
                                where activity.IsTeaching == null
                                select map.SadActivityId).AnyAsync(cancellationToken);
        if (classified) throw new InvalidDataException("Quedaron folios importados sin clasificar.");
        await transaction.CommitAsync(cancellationToken);
        return updated;
    }

    private static async Task<LegacyTrialResult> ImportCoreAsync(SadActivitiesContext context, LegacyTrialBatch batch,
        int? expectedExisting, CancellationToken cancellationToken, int maxFolios = 20, bool validateOnly = false)
    {
        Validate(batch, maxFolios);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        if (maxFolios > 20) await context.LockRoomScheduleAsync(cancellationToken);
        if (expectedExisting is int expected)
        {
            var safe = await context.Database.SqlQueryRaw<int>("""
                SELECT CASE WHEN DB_NAME() = N'Sad_Actividades'
                    AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION') = 1
                    AND NOT EXISTS (SELECT 1 FROM sys.triggers WHERE is_disabled = 0 AND parent_class = 1)
                    AND COL_LENGTH(N'dbo.ActivityOccurrences', N'Title') IS NOT NULL
                    THEN 1 ELSE 0 END AS [Value]
                """).SingleAsync(cancellationToken);
            if (safe != 1) throw new InvalidOperationException("No se pudo verificar el esquema de pruebas o sus triggers de escritura.");

            var requested = batch.Folios;
            if (await context.Set<LegacyActivityMap>().CountAsync(cancellationToken) != expected
                || await context.Set<LegacyActivityMap>().AnyAsync(x => !requested.Contains(x.SadActivityId), cancellationToken)
                || await context.Set<Activity>().CountAsync(cancellationToken) != expected
                || await context.Set<ActivityOccurrence>().CountAsync(cancellationToken) != expected
                || (expected == 0 && (await context.Set<Room>().AnyAsync(cancellationToken)
                    || await context.Set<CourseSection>().AnyAsync(cancellationToken)
                    || await context.Set<OccurrenceRoom>().AnyAsync(cancellationToken))))
                throw new InvalidOperationException("El estado inicial del destino no coincide con la pasada solicitada.");
        }
        var inserted = 0;
        var unchanged = 0;
        var links = 0;
        if (batch.Catalogs is { } catalogs)
            await ImportCatalogsAsync(context, catalogs, validateOnly, cancellationToken);
        if (maxFolios > 20)
        {
            foreach (var room in batch.Rooms)
                await RoomId(context, room, create: true, cancellationToken, validateOnly);
        }
        foreach (var row in batch.Activities.OrderBy(x => x.Folio))
        {
            var map = await context.Set<LegacyActivityMap>().FindAsync([row.Folio], cancellationToken);
            var occurrence = map is null ? null
                : await context.Set<ActivityOccurrence>().FindAsync([map.ActivityOccurrenceId], cancellationToken);
            if (row.Origin is { } origin)
            {
                var external = await context.ExternalActivityOccurrences.FindAsync([origin.Source, origin.Key], cancellationToken);
                if (external is not null && (external.OccurrenceId is null || external.OccurrenceId != occurrence?.Id
                    || external.Revision != origin.Revision))
                    throw Conflict(row.Folio);
                if (external is null && occurrence is not null) throw Conflict(row.Folio);
            }
            long? course = row.CourseSection is null ? null
                : await Course(context, row.CourseSection, occurrence is null, cancellationToken, validateOnly);
            var roomIds = new List<long>();
            foreach (var code in row.Rooms.Order(KeyComparer))
            {
                var room = batch.Rooms.Single(x => KeyComparer.Equals(x.Code, code));
                roomIds.Add(await RoomId(context, room, occurrence is null, cancellationToken, validateOnly));
            }
            var professorIds = new List<long>();
            foreach (var code in (row.ProfessorCodes ?? []).Order(KeyComparer))
            {
                var professor = await context.Professors.SingleOrDefaultAsync(x => x.SadCode == code, cancellationToken);
                if (professor is not null) professorIds.Add(professor.Id);
                else if (!validateOnly || occurrence is not null
                    || batch.Catalogs?.Professors.Any(x => KeyComparer.Equals(x.Code, code)) != true)
                    throw Conflict(row.Folio);
            }
            links += roomIds.Count;
            if (occurrence is not null)
            {
                await CheckExisting(context, row, occurrence, course, roomIds, professorIds, maxFolios > 20, cancellationToken);
                unchanged++;
                continue;
            }
            if (map is not null) throw Conflict(row.Folio);
            if (validateOnly) { inserted++; continue; }

            var activity = new Activity { Title = row.Title, Type = row.Type, Description = row.Description,
                Published = row.Published, IsTeaching = row.Teaching,
                NeedsProfessorAssignment = row.Teaching == true && professorIds.Count == 0, CourseSectionId = course };
            context.Add(activity);
            await context.SaveChangesAsync(cancellationToken);
            occurrence = new ActivityOccurrence { ActivityId = activity.Id, StartsAt = row.StartsAt,
                EndsAt = row.EndsAt, Suspended = row.Suspended, DeletedAt = row.DeletedAt,
                Title = row.Title, Description = row.Description, Published = row.Published,
                ModuleCode = row.ModuleCode, LoanUsername = row.LoanUsername };
            context.Add(occurrence);
            await context.SaveChangesAsync(cancellationToken);
            context.Add(new LegacyActivityMap { SadActivityId = row.Folio, ActivityOccurrenceId = occurrence.Id });
            if (row.Origin is { } importedOrigin)
                context.ExternalActivityOccurrences.Add(new ExternalActivityOccurrence
                {
                    Source = importedOrigin.Source, ExternalKey = importedOrigin.Key,
                    Revision = importedOrigin.Revision, OccurrenceId = occurrence.Id,
                });
            context.AddRange(roomIds.Select(id => new OccurrenceRoom { ActivityOccurrenceId = occurrence.Id, RoomId = id }));
            context.ActivityProfessors.AddRange(professorIds.Select(id => new ActivityProfessor
            {
                ActivityId = activity.Id, ProfessorId = id,
            }));
            context.ActivityAudits.AddRange((row.Audit ?? []).OrderBy(x => x.Id).Select(audit => new ActivityAudit
            {
                ActivityId = activity.Id, ActivityOccurrenceId = occurrence.Id, Action = "legado",
                Actor = audit.Actor ?? "SAD legado", RecordedAt = audit.RecordedAt, Payload = AuditPayload(audit),
            }));
            await context.SaveChangesAsync(cancellationToken);
            inserted++;
        }
        if (expectedExisting is int required && (unchanged != required || inserted != batch.Folios.Length - required
            || await context.Set<LegacyActivityMap>().CountAsync(cancellationToken) != batch.Folios.Length
            || await context.Set<Activity>().CountAsync(cancellationToken) != batch.Folios.Length
            || await context.Set<ActivityOccurrence>().CountAsync(cancellationToken) != batch.Folios.Length
            || await context.Set<OccurrenceRoom>().CountAsync(cancellationToken) != links))
            throw new InvalidOperationException("La carga no produjo el resultado esperado.");
        await transaction.CommitAsync(cancellationToken);
        return new LegacyTrialResult(inserted, unchanged, batch.Activities.Length, links);
    }

    /// <summary>Abre el contexto de ensayo sin acceder a conexiones configuradas por la aplicación.</summary>
    public static SadActivitiesContext Open(string connection)
    {
        ValidateDestination(connection);
        return new SadActivitiesContext(new DbContextOptionsBuilder<SadActivitiesContext>()
            .UseSqlServer(connection, sql => sql.CommandTimeout(20)).Options);
    }

    private static async Task CheckExisting(SadActivitiesContext context, LegacyTrialRow row,
        ActivityOccurrence occurrence, long? course, List<long> roomIds, List<long> professorIds,
        bool strictClassification, CancellationToken ct)
    {
        var activity = await context.Set<Activity>().FindAsync([occurrence.ActivityId], ct);
        var actualRooms = await context.Set<OccurrenceRoom>().Where(x => x.ActivityOccurrenceId == occurrence.Id)
            .Select(x => x.RoomId).OrderBy(id => id).ToArrayAsync(ct);
        if (activity is null || activity.CourseSectionId != course || occurrence.DisplayTitle(activity) != row.Title || activity.Type != row.Type
            || occurrence.DisplayDescription(activity) != row.Description || occurrence.IsPublished(activity) != row.Published
            || ((strictClassification || activity.IsTeaching.HasValue) && activity.IsTeaching != row.Teaching)
            || activity.NeedsProfessorAssignment != (row.Teaching == true && professorIds.Count == 0) || occurrence.StartsAt != row.StartsAt
            || occurrence.EndsAt != row.EndsAt || occurrence.Suspended != row.Suspended || occurrence.DeletedAt != row.DeletedAt
            || occurrence.ModuleCode != row.ModuleCode || occurrence.LoanUsername != row.LoanUsername
            || !actualRooms.SequenceEqual(roomIds.Order())) throw Conflict(row.Folio);
        if (row.ProfessorCodes is not null)
        {
            var actual = await context.ActivityProfessors.Where(x => x.ActivityId == occurrence.ActivityId)
                .Select(x => x.ProfessorId).Order().ToArrayAsync(ct);
            if (!actual.SequenceEqual(professorIds.Order())) throw Conflict(row.Folio);
        }
        if (row.Audit is not null)
        {
            var actual = await context.ActivityAudits.Where(x => x.ActivityOccurrenceId == occurrence.Id && x.Action == "legado")
                .OrderBy(x => x.Id).Select(x => new { x.Actor, x.RecordedAt, x.Payload }).ToListAsync(ct);
            if (!actual.SequenceEqual(row.Audit.OrderBy(x => x.Id).Select(x =>
                    new { Actor = x.Actor ?? "SAD legado", x.RecordedAt, Payload = AuditPayload(x) })))
                throw Conflict(row.Folio);
        }
    }

    private static string AuditPayload(LegacyPilotAudit audit) =>
        JsonSerializer.Serialize(new { legacyAuditId = audit.Id, snapshot = audit.Snapshot });

    private static async Task ImportCatalogsAsync(SadActivitiesContext context, LegacyPilotCatalogs catalogs,
        bool validateOnly, CancellationToken ct)
    {
        foreach (var course in catalogs.Courses)
            await Course(context, course, create: true, ct, validateOnly);
        foreach (var item in catalogs.Professors)
        {
            var current = await context.Professors.SingleOrDefaultAsync(x => x.SadCode == item.Code, ct);
            if (current is not null && (current.Name != item.Name || current.Active != item.Active))
                throw new InvalidDataException("El catálogo de profesores difiere del destino.");
            if (current is null && !validateOnly)
                context.Professors.Add(new Professor { SadCode = item.Code, Name = item.Name, Active = item.Active });
        }
        foreach (var item in catalogs.Modules)
        {
            var current = await context.ScheduleModules.FindAsync([item.Date, item.Code], ct);
            if (current is not null && (current.Start != item.Start || current.End != item.End))
                throw new InvalidDataException("El catálogo de módulos difiere del destino.");
            if (current is null && !validateOnly)
                context.ScheduleModules.Add(new ScheduleModule { Date = item.Date, Code = item.Code, Start = item.Start, End = item.End });
        }
        foreach (var item in catalogs.LoanUsers)
        {
            var current = await context.LoanUsers.FindAsync([item.Username], ct);
            if (current is not null && (current.Name != item.Name || current.Active != item.Active))
                throw new InvalidDataException("El catálogo de usuarios de préstamo difiere del destino.");
            if (current is null && !validateOnly)
                context.LoanUsers.Add(new LoanUser { Username = item.Username, Name = item.Name, Active = item.Active });
        }
        if (!validateOnly) await context.SaveChangesAsync(ct);
    }

    private static async Task<long> Course(SadActivitiesContext context, LegacyTrialCourse source, bool create,
        CancellationToken ct, bool validateOnly = false)
    {
        var row = await context.Set<CourseSection>().SingleOrDefaultAsync(x => x.Period == source.Period
            && x.CourseCode == source.Code && x.SectionCode == source.Section, ct);
        if (row is not null && row.Name == source.Name && row.Active == source.Active
            && row.PostgraduateStudentType == source.PostgraduateStudentType
            && row.PostgraduateModality == source.PostgraduateModality
            && row.PostgraduateCohort == source.PostgraduateCohort) return row.Id;
        if (row is null && create && validateOnly) return 0;
        if (row is not null || !create) throw new InvalidDataException("La sección de curso no coincide con el catálogo de ensayo.");
        row = new CourseSection { Period = source.Period, CourseCode = source.Code, SectionCode = source.Section,
            Name = source.Name, Active = source.Active, PostgraduateStudentType = source.PostgraduateStudentType,
            PostgraduateModality = source.PostgraduateModality, PostgraduateCohort = source.PostgraduateCohort };
        context.Add(row);
        await context.SaveChangesAsync(ct);
        return row.Id;
    }

    private static async Task<long> RoomId(SadActivitiesContext context, LegacyTrialRoom source, bool create, CancellationToken ct,
        bool validateOnly = false)
    {
        var row = await context.Set<Room>().SingleOrDefaultAsync(x => x.SadCode == source.Code, ct);
        if (row is not null && row.Name == source.Name && row.Sector == source.Sector
            && row.Active == source.Active && row.IsHybrid == source.IsHybrid) return row.Id;
        if (row is null && create && validateOnly) return 0;
        if (row is not null || !create) throw new InvalidDataException("La sala no coincide con el catálogo de ensayo.");
        row = new Room { SadCode = source.Code, Name = source.Name, Sector = source.Sector,
            Active = source.Active, IsHybrid = source.IsHybrid };
        context.Add(row);
        await context.SaveChangesAsync(ct);
        return row.Id;
    }

    private static bool Valid(string? value, int max, bool key = false) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= max && (!key || (value == value.Trim() && value.All(c => c is >= ' ' and <= '~')));

    private static InvalidDataException Conflict(long folio) =>
        new($"El folio {folio} ya existe y difiere de la muestra; no se sobrescribió.");
}
