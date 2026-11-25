using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Domain.Entities.SADActividades;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data.Import;

public sealed record LegacyTrialBatch(long[] Folios, LegacyTrialRow[] Activities, LegacyTrialRoom[] Rooms);
public sealed record LegacyTrialRow(long Folio, string Type, string Title, string? Description,
    bool Teaching, bool Published, bool Suspended, DateTime StartsAt, DateTime EndsAt,
    LegacyTrialCourse? CourseSection, string[] Rooms);
public sealed record LegacyTrialCourse(string Period, string Code, string Section, string Name, bool Active);
public sealed record LegacyTrialRoom(string Code, string Name, string Sector, bool Active, bool IsHybrid);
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
    {
        var batch = await JsonSerializer.DeserializeAsync<LegacyTrialBatch>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }, cancellationToken) ?? throw new InvalidDataException("La muestra está vacía.");
        Validate(batch);
        return batch;
    }

    public static void Validate(LegacyTrialBatch batch)
    {
        if (batch.Folios is not { Length: > 0 and <= 20 } || batch.Activities is null || batch.Rooms is null
            || batch.Folios.Any(id => id <= 0) || batch.Folios.Distinct().Count() != batch.Folios.Length
            || batch.Activities.Any(row => row is null)
            || !batch.Folios.Order().SequenceEqual(batch.Activities.Select(x => x.Folio).Order()))
            throw new InvalidDataException("La muestra debe corresponder exactamente a entre 1 y 20 folios únicos explícitos.");

        var rooms = new HashSet<string>(KeyComparer);
        foreach (var room in batch.Rooms)
        {
            if (room is null || !Valid(room.Code, 15, key: true) || !Valid(room.Name, 200)
                || !Valid(room.Sector, 10, key: true) || !rooms.Add(room.Code)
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
            if (row.CourseSection is { } c && (!Valid(c.Period, 20, key: true) || !Valid(c.Code, 30, key: true)
                || !Valid(c.Section, 2, key: true) || !Valid(c.Name, 200)))
                throw new InvalidDataException($"El folio {row.Folio} tiene una sección de curso inválida.");
        }
        if (!rooms.SetEquals(batch.Activities.SelectMany(row => row.Rooms)))
            throw new InvalidDataException("La muestra no debe incluir salas ajenas a los folios seleccionados.");
    }

    /// <summary>Importa la muestra en una transacción o rechaza íntegramente cualquier conflicto.</summary>
    public static async Task<LegacyTrialResult> ImportAsync(string connection, LegacyTrialBatch batch,
        CancellationToken cancellationToken = default)
    {
        await using var context = Open(connection);
        return await ImportCoreAsync(context, batch, expectedExisting: null, cancellationToken);
    }

    /// <summary>Importa solo en el catálogo de pruebas ya migrado; no ejecuta DDL.</summary>
    public static async Task<LegacyTrialResult> ImportIntoMigratedTrialAsync(string connection, string expectedServer,
        LegacyTrialBatch batch, bool verifyOnly, CancellationToken cancellationToken = default)
    {
        var parsed = new SqlConnectionStringBuilder(connection);
        if (!KeyComparer.Equals(parsed.InitialCatalog, "Sad_Actividades")
            || string.IsNullOrWhiteSpace(parsed.DataSource) || parsed.AttachDBFilename.Length != 0
            || parsed.FailoverPartner.Length != 0 || parsed.UserInstance)
            throw new InvalidOperationException("La carga requiere el catálogo de pruebas Sad_Actividades ya migrado.");
        await using var context = new SadActivitiesContext(new DbContextOptionsBuilder<SadActivitiesContext>()
            .UseSqlServer(parsed.ConnectionString, sql => sql.CommandTimeout(20)).Options);
        if (string.IsNullOrWhiteSpace(expectedServer)) throw new InvalidOperationException("Falta verificar la instancia SQL de pruebas.");
        await context.Database.OpenConnectionAsync(cancellationToken);
        var server = await context.Database.SqlQueryRaw<string>("SELECT CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')) AS [Value]")
            .SingleAsync(cancellationToken);
        if (!KeyComparer.Equals(server, expectedServer)) throw new InvalidOperationException("La instancia SQL no coincide con la verificada.");
        return await ImportCoreAsync(context, batch, verifyOnly ? batch.Folios.Length : 0, cancellationToken);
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
        int? expectedExisting, CancellationToken cancellationToken)
    {
        Validate(batch);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        if (expectedExisting is int expected)
        {
            var safe = await context.Database.SqlQueryRaw<int>("""
                SELECT CASE WHEN DB_NAME() = N'Sad_Actividades'
                    AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION') = 1
                    AND NOT EXISTS (SELECT 1 FROM sys.triggers WHERE is_disabled = 0 AND parent_class = 1)
                    AND (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory) = 2
                    AND EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261125145221_InitialActivitiesSchema')
                    AND COL_LENGTH(N'dbo.Activities', N'IsTeaching') IS NOT NULL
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
        foreach (var row in batch.Activities.OrderBy(x => x.Folio))
        {
            var map = await context.Set<LegacyActivityMap>().FindAsync([row.Folio], cancellationToken);
            var occurrence = map is null ? null
                : await context.Set<ActivityOccurrence>().FindAsync([map.ActivityOccurrenceId], cancellationToken);
            long? course = row.CourseSection is null ? null : await Course(context, row.CourseSection, occurrence is null, cancellationToken);
            var roomIds = new List<long>();
            foreach (var code in row.Rooms.Order(KeyComparer))
            {
                var room = batch.Rooms.Single(x => KeyComparer.Equals(x.Code, code));
                roomIds.Add(await RoomId(context, room, occurrence is null, cancellationToken));
            }
            links += roomIds.Count;
            if (occurrence is not null)
            {
                await CheckExisting(context, row, occurrence, course, roomIds, cancellationToken);
                unchanged++;
                continue;
            }
            if (map is not null) throw Conflict(row.Folio);

            var activity = new Activity { Title = row.Title, Type = row.Type, Description = row.Description,
                Published = row.Published, IsTeaching = row.Teaching, NeedsProfessorAssignment = row.Teaching, CourseSectionId = course };
            context.Add(activity);
            await context.SaveChangesAsync(cancellationToken);
            occurrence = new ActivityOccurrence { ActivityId = activity.Id, StartsAt = row.StartsAt,
                EndsAt = row.EndsAt, Suspended = row.Suspended };
            context.Add(occurrence);
            await context.SaveChangesAsync(cancellationToken);
            context.Add(new LegacyActivityMap { SadActivityId = row.Folio, ActivityOccurrenceId = occurrence.Id });
            context.AddRange(roomIds.Select(id => new OccurrenceRoom { ActivityOccurrenceId = occurrence.Id, RoomId = id }));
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
        ActivityOccurrence occurrence, long? course, List<long> roomIds, CancellationToken ct)
    {
        var activity = await context.Set<Activity>().FindAsync([occurrence.ActivityId], ct);
        var actualRooms = await context.Set<OccurrenceRoom>().Where(x => x.ActivityOccurrenceId == occurrence.Id)
            .Select(x => x.RoomId).OrderBy(id => id).ToArrayAsync(ct);
        if (activity is null || activity.CourseSectionId != course || activity.Title != row.Title || activity.Type != row.Type
            || activity.Description != row.Description || activity.Published != row.Published
            || (activity.IsTeaching.HasValue && activity.IsTeaching.Value != row.Teaching)
            || activity.NeedsProfessorAssignment != row.Teaching || occurrence.StartsAt != row.StartsAt
            || occurrence.EndsAt != row.EndsAt || occurrence.Suspended != row.Suspended || occurrence.DeletedAt is not null
            || !actualRooms.SequenceEqual(roomIds.Order())) throw Conflict(row.Folio);
    }

    private static async Task<long> Course(SadActivitiesContext context, LegacyTrialCourse source, bool create,
        CancellationToken ct)
    {
        var row = await context.Set<CourseSection>().SingleOrDefaultAsync(x => x.Period == source.Period
            && x.CourseCode == source.Code && x.SectionCode == source.Section, ct);
        if (row is not null && row.Name == source.Name && row.Active == source.Active) return row.Id;
        if (row is not null || !create) throw new InvalidDataException("La sección de curso no coincide con el catálogo de ensayo.");
        row = new CourseSection { Period = source.Period, CourseCode = source.Code, SectionCode = source.Section,
            Name = source.Name, Active = source.Active };
        context.Add(row);
        await context.SaveChangesAsync(ct);
        return row.Id;
    }

    private static async Task<long> RoomId(SadActivitiesContext context, LegacyTrialRoom source, bool create, CancellationToken ct)
    {
        var row = await context.Set<Room>().SingleOrDefaultAsync(x => x.SadCode == source.Code, ct);
        if (row is not null && row.Name == source.Name && row.Sector == source.Sector
            && row.Active == source.Active && row.IsHybrid == source.IsHybrid) return row.Id;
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
