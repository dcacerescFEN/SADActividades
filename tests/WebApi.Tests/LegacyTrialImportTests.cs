using Domain.Entities.SADActividades;
using Infrastructure.Data.Import;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace WebApi.Tests;

public sealed class LegacyTrialImportTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("schedule")]
    [InlineData("room")]
    public void Rejects_invalid_samples_before_connecting(string scenario)
    {
        var start = new DateTime(2025, 12, 24, 9, 0, 0);
        var row = new LegacyTrialRow(1, "CLASE", "Actividad", null, true, false, true,
            start, start.AddHours(1), null, []);
        var batch = scenario switch
        {
            "missing" => new LegacyTrialBatch([1L, 2L], [row], []),
            "duplicate" => new LegacyTrialBatch([1L], [row, row], []),
            "schedule" => new LegacyTrialBatch([1L], [row with { EndsAt = start }], []),
            _ => new LegacyTrialBatch([1L], [row with { Rooms = ["A"] }], []),
        };
        Assert.Throws<InvalidDataException>(() => LegacyTrialImporter.Validate(batch));
    }

    [Theory]
    [InlineData("activities", "published")]
    [InlineData("activities", "teaching")]
    [InlineData("activities", "suspended")]
    [InlineData("activities", "courseSection")]
    [InlineData("rooms", "active")]
    [InlineData("rooms", "isHybrid")]
    public async Task Rejects_omitted_snapshot_members(string collection, string member)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse("""
            {"folios":[1],"activities":[{"folio":1,"type":"CLASE","title":"Ensayo","description":null,
              "teaching":true,"published":true,"suspended":true,"startsAt":"2025-12-24T09:00:00",
              "endsAt":"2025-12-24T10:00:00","courseSection":null,"rooms":["A"]}],
              "rooms":[{"code":"A","name":"Ensayo","sector":"OTRO","active":true,"isHybrid":true}]}
            """)!;
        Assert.True(node[collection]![0]!.AsObject().Remove(member));
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(node.ToJsonString()));
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => LegacyTrialImporter.ParseSnapshotAsync(stream));
    }

    [Theory]
    [InlineData("Sad")]
    [InlineData("master")]
    [InlineData("Sad_Actividades_Trial_Test")]
    public async Task Migrated_trial_load_refuses_other_catalogs_before_connecting(string catalog)
    {
        var cs = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = "invalid.example.test", InitialCatalog = catalog, IntegratedSecurity = true,
        }.ConnectionString;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LegacyTrialImporter.ImportIntoMigratedTrialAsync(cs, "test", new([1], [], []), verifyOnly: false));
        Assert.Equal("La carga requiere el catálogo de pruebas Sad_Actividades ya migrado.", error.Message);
    }

    [TrialLocalDbFact]
    public async Task A_second_pass_is_unchanged_and_conflicts_rollback_the_batch()
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial",
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
            IntegratedSecurity = true,
        }.ConnectionString;
        await using (var schema = LegacyTrialImporter.Open(connection))
            await schema.Database.MigrateAsync();

        var start = new DateTime(2025, 12, 24, 9, 0, 0);
        var row = new LegacyTrialRow(2, "CLASE", "Actividad", null, true, true, true,
            start, start.AddHours(1), new("20252", "MAT01", "1", "Curso", true), ["A"]);
        var batch = new LegacyTrialBatch([2L], [row], [new("A", "Sala de ensayo", "OTRO", true, false)]);
        Assert.Equal(new(1, 0, 1, 1), await LegacyTrialImporter.ImportAsync(connection, batch));
        var first = await Read(connection);
        Assert.Equal(new(0, 1, 1, 1), await LegacyTrialImporter.ImportAsync(connection, batch));
        Assert.Equal(first, await Read(connection));

        var conflict = batch with { Folios = [1L, 2L], Activities = [row with { Folio = 1 }, row with { Title = "Otro" }] };
        await Assert.ThrowsAsync<InvalidDataException>(() => LegacyTrialImporter.ImportAsync(connection, conflict));
        Assert.Equal(first, await Read(connection));
        Console.WriteLine("Ensayo aislado: primera pasada 1 inserción, segunda 0, conflicto revertido.");
    }

    [TrialLocalDbFact]
    public async Task History_dry_run_writes_nothing_and_replay_preserves_audit_and_external_identity()
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial",
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
            IntegratedSecurity = true,
        }.ConnectionString;
        await using var db = LegacyTrialImporter.Open(connection);
        await db.Database.MigrateAsync();
        using var audit = System.Text.Json.JsonDocument.Parse("{\"published\":true}");
        var start = new DateTime(2026, 12, 3, 9, 0, 0);
        var deleted = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        var row = new LegacyTrialRow(28, "OTRO", "Importada", null, null, true, false,
            start, start.AddHours(1), null, ["A"], deleted, "M1", "coordinacion", ["P1"],
            [new(41, "operador", deleted, audit.RootElement)], new("reservations", "res:28", 1));
        var batch = new LegacyTrialBatch([row.Folio], [row], [new("A", "Sala de ensayo", "OTRO", true, false)],
            new([], [new("P1", "Profesora Prueba", true)], [new(DateOnly.FromDateTime(start), "M1", new(9, 0), new(10, 0))],
                [new("coordinacion", "Coordinación Prueba", true)]));

        Assert.Equal(new(1, 0, 1, 1), await LegacyTrialImporter.ImportHistoryInLocalTrialAsync(connection, batch, true));
        Assert.Empty(await db.Rooms.ToListAsync());
        Assert.Empty(await db.ActivityOccurrences.ToListAsync());
        Assert.Equal(new(1, 0, 1, 1), await LegacyTrialImporter.ImportHistoryInLocalTrialAsync(connection, batch, false));
        Assert.Equal(new(0, 1, 1, 1), await LegacyTrialImporter.ImportHistoryInLocalTrialAsync(connection, batch, false));
        Assert.Null((await db.Activities.SingleAsync()).IsTeaching);
        Assert.Equal(deleted, (await db.ActivityOccurrences.SingleAsync()).DeletedAt);
        Assert.Equal("legado", (await db.ActivityAudits.SingleAsync()).Action);
        Assert.Equal("res:28", (await db.ExternalActivityOccurrences.SingleAsync()).ExternalKey);
        Assert.Single(await db.ActivityProfessors.ToListAsync());
        Assert.Empty(await db.NotificationOutbox.ToListAsync());
    }

    [TrialLocalDbFact]
    public async Task A_stage_two_sample_replays_without_inferring_classification()
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial",
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
            IntegratedSecurity = true,
        }.ConnectionString;
        await using (var schema = LegacyTrialImporter.Open(connection))
        {
            var migrator = schema.GetService<IMigrator>();
            await migrator.MigrateAsync("20261125145221_InitialActivitiesSchema");
            await schema.Database.ExecuteSqlRawAsync("""
                INSERT INTO dbo.Activities ([Type], Title, Published, NeedsProfessorAssignment)
                VALUES (N'CLASE', N'Ensayo', 1, 1);
                INSERT INTO dbo.ActivityOccurrences (ActivityId, StartsAt, EndsAt, Suspended)
                VALUES (SCOPE_IDENTITY(), '2025-12-24T09:00:00', '2025-12-24T10:00:00', 0);
                INSERT INTO dbo.LegacyActivityMap (SadActivityId, ActivityOccurrenceId)
                VALUES (1, SCOPE_IDENTITY());
                """);
            await migrator.MigrateAsync();
        }

        var start = new DateTime(2025, 12, 24, 9, 0, 0);
        var row = new LegacyTrialRow(1, "CLASE", "Ensayo", null, true, true, false,
            start, start.AddHours(1), null, []);
        Assert.Equal(new LegacyTrialResult(0, 1, 1, 0),
            await LegacyTrialImporter.ImportAsync(connection, new([1L], [row], [])));
        await using var context = LegacyTrialImporter.Open(connection);
        var activity = await context.Set<Activity>().SingleAsync();
        Assert.Null(activity.IsTeaching);
        Assert.True(activity.NeedsProfessorAssignment);
    }

    private static async Task<(long Id, long Folio, DateTime Start, int Rooms, bool Suspended, bool NeedsProfessor)> Read(string connection)
    {
        await using var context = LegacyTrialImporter.Open(connection);
        var map = await context.Set<LegacyActivityMap>().SingleAsync();
        var occurrence = await context.Set<ActivityOccurrence>().SingleAsync();
        var activity = await context.Set<Activity>().SingleAsync();
        var room = await context.Set<Room>().SingleAsync();
        var link = await context.Set<OccurrenceRoom>().SingleAsync();
        Assert.Equal(occurrence.Id, map.ActivityOccurrenceId);
        Assert.Equal(activity.Id, occurrence.ActivityId);
        Assert.Equal(room.Id, link.RoomId);
        Assert.Equal(occurrence.Id, link.ActivityOccurrenceId);
        Assert.Equal(await context.Set<CourseSection>().Select(x => x.Id).SingleAsync(), activity.CourseSectionId);
        Assert.Empty(await context.Set<ActivityProfessor>().ToListAsync());
        Assert.Empty(await context.Set<NotificationOutboxEntry>().ToListAsync());
        Assert.True(activity.IsTeaching);
        Assert.True(activity.NeedsProfessorAssignment);
        Assert.True(occurrence.Suspended);
        return (occurrence.Id, map.SadActivityId, occurrence.StartsAt, await context.Set<Room>().CountAsync(),
            occurrence.Suspended, activity.NeedsProfessorAssignment);
    }

    public sealed class TrialLocalDbFactAttribute : FactAttribute
    {
        public TrialLocalDbFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("SAD_TRIAL_LOCALDB_TEST") != "1")
                Skip = "Requiere ejecución explícita sobre la instancia LocalDB aislada de ensayo.";
        }
    }

    [Theory]
    [InlineData("(localdb)\\MSSQLLocalDB", "Sad", false)]
    [InlineData("(localdb)\\MSSQLLocalDB", "Sad_Actividades", false)]
    [InlineData("not-local", "Sad_Actividades_Trial_test", false)]
    [InlineData("(localdb)\\MSSQLLocalDB", "Sad_Actividades_Trial_test", false)]
    [InlineData("(localdb)\\SadActivitiesTrial", "Sad_Actividades_Trial_test", true)]
    public void Rejects_nonisolated_destinations(string server, string database, bool allowed)
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = true,
        };
        if (allowed) LegacyTrialImporter.ValidateDestination(connection.ConnectionString);
        else Assert.Throws<InvalidOperationException>(() => LegacyTrialImporter.ValidateDestination(connection.ConnectionString));
    }
}
