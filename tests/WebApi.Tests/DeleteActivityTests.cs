using System.Net;
using System.Text.Json;
using Application.Common.Interfaces;
using Domain.Constants;
using Domain.Entities.SADActividades;
using Infrastructure.Data;
using Infrastructure.Data.Import;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace WebApi.Tests;

/// <summary>
/// Baja lógica de una ocurrencia del catálogo dedicado: permiso según la categoría persistida,
/// versiones por consulta, transacción con auditoría y exclusión de las lecturas.
/// </summary>
public sealed class DeleteActivityTests
{
    private static readonly string ValidVersion = Convert.ToBase64String(new byte[8]);

    // La baja solo existe en Development y con los dos interruptores del ensayo.
    [Theory]
    [InlineData("Development", "true", "false")]
    [InlineData("Development", "false", "true")]
    [InlineData("Production", "true", "true")]
    public async Task Delete_is_hidden_without_both_switches_in_development(string environment, string reads,
        string writes)
    {
        using var factory = new ActivityTestFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Activities:EnableDedicatedReads", reads);
            builder.UseSetting("Activities:EnableDedicatedWrites", writes);
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles",
            $"{Permission.ACTIVITY_ACCESS},{Permission.DELETE_TEACHING_ACTIVITY}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Route("teaching", 1))).StatusCode);
    }

    // Cada ruta exige su permiso de baja; ni la edición, ni la suspensión, ni el alta lo sustituyen.
    [Theory]
    [InlineData(Permission.DELETE_NON_TEACHING_ACTIVITY)]
    [InlineData(Permission.EDIT_TEACHING_ACTIVITY)]
    [InlineData(Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE)]
    [InlineData(Permission.CREATE_TEACHING_ACTIVITY)]
    [InlineData(Permission.ACTIVITY_ACCESS)]
    public async Task Delete_requires_the_exact_category_permission(string role)
    {
        using var factory = new ActivityTestFactory();
        using var client = Client(factory, Permission.ACTIVITY_ACCESS, role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync(Route("teaching", 1))).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Each_route_rejects_the_other_category_permission_module_access_and_anonymous_requests()
    {
        using var factory = new ActivityTestFactory();
        using var teaching = Client(factory, Permission.ACTIVITY_ACCESS, Permission.DELETE_TEACHING_ACTIVITY);
        using var nonTeaching = Client(factory, Permission.ACTIVITY_ACCESS, Permission.DELETE_NON_TEACHING_ACTIVITY);
        using var withoutModule = Client(factory, Permission.DELETE_TEACHING_ACTIVITY);
        using var anonymous = Development(factory, null, roles: null);

        Assert.Equal(HttpStatusCode.Forbidden, (await nonTeaching.DeleteAsync(Route("teaching", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teaching.DeleteAsync(Route("non-teaching", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await withoutModule.DeleteAsync(Route("teaching", 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync(Route("teaching", 1))).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    // Una versión ausente, mal formada o de otro largo se rechaza antes de leer la base: con una
    // conexión inutilizable la respuesta es 400 y nunca 503.
    [Theory]
    [InlineData("no-es-base64", null)]
    [InlineData("AAAA", null)]
    [InlineData("AAAAAAAAAA==", null)]
    [InlineData(null, "no-es-base64")]
    [InlineData(null, "AAAA")]
    [InlineData(null, "AAAAAAAAAA==")]
    [InlineData("", null)]
    [InlineData(null, "")]
    public async Task Invalid_delete_versions_are_rejected_before_any_read_or_write(string? activity, string? occurrence)
    {
        using var factory = new ActivityTestFactory();
        using var client = Client(factory, Permission.ACTIVITY_ACCESS, Permission.DELETE_TEACHING_ACTIVITY);

        var response = await client.DeleteAsync(Route("teaching", 1, activity, occurrence));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task A_non_positive_occurrence_id_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Client(factory, Permission.ACTIVITY_ACCESS, Permission.DELETE_TEACHING_ACTIVITY);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync(Route("teaching", 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync(Route("teaching", -3))).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    // Un almacenamiento inaccesible responde 503 sanitizado, sin detalles internos.
    [Fact]
    public async Task A_storage_failure_returns_a_sanitized_service_unavailable()
    {
        using var factory = new ActivityTestFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:SadActividades", "");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<SadActivitiesContext>>();
                services.RemoveAll<SadActivitiesContext>();
                services.RemoveAll<ISadActivitiesContext>();
                services.AddScoped<ISadActivitiesContext>(_ => new SadActivitiesContext(
                    new DbContextOptionsBuilder<SadActivitiesContext>()
                        .UseSqlServer("Server=(localdb)\\SadActivitiesTrial;Database=Sad_Actividades_None;" +
                            "Integrated Security=True;Connect Timeout=1").Options));
            });
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles",
            $"{Permission.ACTIVITY_ACCESS},{Permission.DELETE_TEACHING_ACTIVITY}");

        var response = await client.DeleteAsync(Route("teaching", 1));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SqlException", body);
        Assert.DoesNotContain("SELECT", body);
    }

    // La baja solo marca una ocurrencia y registra una auditoría de baja.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Deleting_soft_deletes_only_the_occurrence_and_writes_one_baja_audit()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_TEACHING_ACTIVITY, connection);

        var response = await client.DeleteAsync(Route("teaching", seed.Occurrences[0].Id,
            Convert.ToBase64String(seed.ActivityVersion), Convert.ToBase64String(seed.Occurrences[0].Version)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var envelope = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            var root = envelope.RootElement;
            Assert.True(root.GetProperty("success").GetBoolean());
            Assert.Equal(seed.Occurrences[0].Id.ToString(), root.GetProperty("data").GetProperty("occurrenceId").GetString());
        }

        await using var db = LegacyTrialImporter.Open(connection);
        var deleted = await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[0].Id);
        Assert.NotNull(deleted.DeletedAt);
        Assert.Equal(TimeSpan.Zero, deleted.DeletedAt!.Value.Offset);
        // El resto de la serie conserva su estado y su versión.
        var untouched = await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[1].Id);
        Assert.Null(untouched.DeletedAt);
        Assert.Equal(seed.Occurrences[1].Version, untouched.RowVersion);

        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal("baja", audit.Action);
        Assert.Equal("usuario-prueba", audit.Actor);
        Assert.Equal(seed.Occurrences[0].Id, audit.ActivityOccurrenceId);
        Assert.Equal(TimeSpan.Zero, audit.RecordedAt.Offset);
        Assert.Contains("\"teaching\":true", audit.Payload);
        Assert.Contains("\"deletedAt\"", audit.Payload);
    }

    // La ocurrencia dada de baja desaparece de la agenda diaria, de los siete días de la semana y
    // del detalle; la otra ocurrencia de la serie sigue visible.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_deleted_occurrence_disappears_from_the_day_list_the_week_and_the_detail()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_TEACHING_ACTIVITY, connection);
        var target = seed.Occurrences[0].Id;
        var sibling = seed.Occurrences[1].Id;
        Assert.Contains(target.ToString(), await DayIdsAsync(client, "2026-11-24"));

        var response = await client.DeleteAsync(Route("teaching", target,
            Convert.ToBase64String(seed.ActivityVersion), Convert.ToBase64String(seed.Occurrences[0].Version)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.DoesNotContain(target.ToString(), await DayIdsAsync(client, "2026-11-24"));
        // El calendario semanal no es otra consulta: son las siete agendas diarias de la misma semana.
        foreach (var day in new[] { "2026-11-23", "2026-11-24", "2026-11-25", "2026-11-26", "2026-11-27",
                     "2026-11-28", "2026-11-29" })
            Assert.DoesNotContain(target.ToString(), await DayIdsAsync(client, day));
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/activities/dedicated/occurrences/{target}")).StatusCode);

        // El resto de la serie permanece: su día y su detalle siguen respondiendo.
        Assert.Contains(sibling.ToString(), await DayIdsAsync(client, "2026-12-01"));
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/activities/dedicated/occurrences/{sibling}")).StatusCode);
    }

    // Repetir la baja no duplica la auditoría: la ocurrencia ya no se lee y se informa que no existe.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Repeating_the_delete_returns_not_found_and_writes_no_second_audit()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_TEACHING_ACTIVITY, connection);
        var route = Route("teaching", seed.Occurrences[0].Id,
            Convert.ToBase64String(seed.ActivityVersion), Convert.ToBase64String(seed.Occurrences[0].Version));

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(route)).StatusCode);
        Assert.Equal(1, await AuditsAsync(connection));
        DateTimeOffset? firstDeletedAt;
        await using (var after = LegacyTrialImporter.Open(connection))
            firstDeletedAt = (await after.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[0].Id)).DeletedAt;

        var repeated = await client.DeleteAsync(route);
        Assert.Equal(HttpStatusCode.NotFound, repeated.StatusCode);
        Assert.Equal(1, await AuditsAsync(connection));
        await using var db = LegacyTrialImporter.Open(connection);
        Assert.Equal(firstDeletedAt,
            (await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[0].Id)).DeletedAt);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Stale_row_versions_are_rejected_without_writing()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_TEACHING_ACTIVITY, connection);

        var staleActivity = await client.DeleteAsync(Route("teaching", seed.Occurrences[0].Id,
            Convert.ToBase64String(new byte[8]), Convert.ToBase64String(seed.Occurrences[0].Version)));
        Assert.Equal(HttpStatusCode.Conflict, staleActivity.StatusCode);

        var staleOccurrence = await client.DeleteAsync(Route("teaching", seed.Occurrences[0].Id,
            Convert.ToBase64String(seed.ActivityVersion), Convert.ToBase64String(new byte[8])));
        Assert.Equal(HttpStatusCode.Conflict, staleOccurrence.StatusCode);

        await using var db = LegacyTrialImporter.Open(connection);
        Assert.Null((await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[0].Id)).DeletedAt);
        Assert.Equal(0, await AuditsAsync(connection));
    }

    // La baja no toca la actividad, las salas, los profesores ni las versiones de la actividad.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Activity_fields_rooms_and_professors_remain_unchanged()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_TEACHING_ACTIVITY, connection);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync(Route("teaching", seed.Occurrences[0].Id,
            Convert.ToBase64String(seed.ActivityVersion), Convert.ToBase64String(seed.Occurrences[0].Version))))
            .StatusCode);

        await using var db = LegacyTrialImporter.Open(connection);
        var activity = await db.Activities.SingleAsync();
        Assert.Equal("CLASE", activity.Type);
        Assert.Equal("Título original", activity.Title);
        Assert.Equal("Descripción original", activity.Description);
        Assert.True(activity.Published);
        Assert.True(activity.IsTeaching);
        Assert.Equal(seed.CourseSectionId, activity.CourseSectionId);
        Assert.Equal(seed.ActivityVersion, activity.RowVersion);

        Assert.Equal(1, await db.ActivityOccurrences.CountAsync(occurrence => occurrence.DeletedAt == null));
        Assert.Equal(1, await db.OccurrenceRooms.CountAsync());
        Assert.Equal(1, await db.ActivityProfessors.CountAsync());
        Assert.Equal(1, await db.Rooms.CountAsync());
        Assert.Equal(1, await db.Professors.CountAsync());
        Assert.Equal(seed.RoomId, (await db.OccurrenceRooms.SingleAsync()).RoomId);
        Assert.Equal(seed.ProfessorId, (await db.ActivityProfessors.SingleAsync()).ProfessorId);
    }

    // La categoría persistida manda: una fila no docente o sin clasificar no autoriza la ruta docente.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_non_teaching_occurrence_cannot_be_deleted_through_the_teaching_route()
    {
        var connection = await TrialDatabaseAsync();
        var nonTeaching = await SeedAsync(connection, false);
        var unclassified = await SeedAsync(connection, null);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_TEACHING_ACTIVITY, connection);

        var throughTeaching = await client.DeleteAsync(Route("teaching", nonTeaching.Occurrences[0].Id,
            Convert.ToBase64String(nonTeaching.ActivityVersion),
            Convert.ToBase64String(nonTeaching.Occurrences[0].Version)));
        Assert.Equal(HttpStatusCode.Forbidden, throughTeaching.StatusCode);

        var throughUnclassified = await client.DeleteAsync(Route("teaching", unclassified.Occurrences[0].Id,
            Convert.ToBase64String(unclassified.ActivityVersion),
            Convert.ToBase64String(unclassified.Occurrences[0].Version)));
        Assert.Equal(HttpStatusCode.Forbidden, throughUnclassified.StatusCode);

        await using var db = LegacyTrialImporter.Open(connection);
        Assert.Equal(0, await db.ActivityOccurrences.CountAsync(occurrence => occurrence.DeletedAt != null));
        Assert.Equal(0, await db.ActivityAudits.CountAsync());
    }

    // Una ocurrencia no docente se da de baja por su propia ruta y con su propio permiso.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_non_teaching_occurrence_is_deleted_through_its_route()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, false);
        using var factory = new ActivityTestFactory();
        using var client = TrialClient(factory, Permission.DELETE_NON_TEACHING_ACTIVITY, connection);

        var response = await client.DeleteAsync(Route("non-teaching", seed.Occurrences[0].Id,
            Convert.ToBase64String(seed.ActivityVersion), Convert.ToBase64String(seed.Occurrences[0].Version)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = LegacyTrialImporter.Open(connection);
        Assert.NotNull((await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[0].Id)).DeletedAt);
        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal("baja", audit.Action);
        Assert.Contains("\"teaching\":false", audit.Payload);
    }

    /// <summary>Construye la ruta de baja con las dos versiones como parámetros de consulta.</summary>
    private static string Route(string segment, long occurrenceId, string? activityVersion = null,
        string? occurrenceVersion = null)
    {
        activityVersion ??= ValidVersion;
        occurrenceVersion ??= ValidVersion;
        var query = new List<string>();
        // Las versiones viajan en base64 y deben escaparse en la consulta.
        if (activityVersion.Length != 0) query.Add("activityRowVersion=" + Uri.EscapeDataString(activityVersion));
        if (occurrenceVersion.Length != 0) query.Add("occurrenceRowVersion=" + Uri.EscapeDataString(occurrenceVersion));
        var suffix = query.Count == 0 ? string.Empty : "?" + string.Join("&", query);
        return $"/api/activities/dedicated/{segment}/occurrences/{occurrenceId}{suffix}";
    }

    /// <summary>Identificadores visibles en la agenda diaria del catálogo dedicado.</summary>
    private static async Task<List<string>> DayIdsAsync(HttpClient client, string date)
    {
        var response = await client.GetAsync(
            $"/api/activities/dedicated?date={date}&category=-100&sector=TODOS&location=TODAS");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("data").EnumerateArray()
            .Select(row => row.GetProperty("id").GetString()!).ToList();
    }

    private static async Task<int> AuditsAsync(string connection)
    {
        await using var db = LegacyTrialImporter.Open(connection);
        return await db.ActivityAudits.CountAsync();
    }

    private static async Task<string> TrialDatabaseAsync()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using (var schema = LegacyTrialImporter.Open(connection)) await schema.Database.MigrateAsync();
        return connection;
    }

    private static async Task<Seed> SeedAsync(string connection, bool? isTeaching, int occurrences = 2)
    {
        await using var db = LegacyTrialImporter.Open(connection);
        long? courseSectionId = null;
        if (isTeaching == true)
        {
            var course = new CourseSection
            {
                Period = "20262", CourseCode = "MAT01", SectionCode = "1", Name = "Curso de prueba", Active = true,
            };
            db.CourseSections.Add(course);
            await db.SaveChangesAsync();
            courseSectionId = course.Id;
        }

        var activity = new Activity
        {
            Type = "CLASE", Title = "Título original", Description = "Descripción original", Published = true,
            IsTeaching = isTeaching, NeedsProfessorAssignment = isTeaching == true, CourseSectionId = courseSectionId,
        };
        db.Activities.Add(activity);

        // Sala y profesor asignados: la baja no puede tocarlos ni desvincularlos.
        var room = new Room
        {
            SadCode = $"R{Guid.NewGuid():N}"[..15], Name = "Sala de prueba", Sector = "OTRO", Active = true,
        };
        var professor = new Professor
        {
            SadCode = $"P{Guid.NewGuid():N}"[..20], Name = "Profesor de prueba", Active = true,
        };
        db.Rooms.Add(room);
        db.Professors.Add(professor);
        await db.SaveChangesAsync();

        var schedule = new List<ActivityOccurrence>();
        for (var index = 0; index < occurrences; index++)
        {
            var start = new DateTime(2026, 11, 24, 9, 0, 0).AddDays(index * 7);
            schedule.Add(new ActivityOccurrence
            {
                ActivityId = activity.Id, StartsAt = start, EndsAt = start.AddHours(1),
            });
        }

        db.ActivityOccurrences.AddRange(schedule);
        await db.SaveChangesAsync();

        db.OccurrenceRooms.Add(new OccurrenceRoom { ActivityOccurrenceId = schedule[0].Id, RoomId = room.Id });
        db.ActivityProfessors.Add(new ActivityProfessor { ActivityId = activity.Id, ProfessorId = professor.Id });
        await db.SaveChangesAsync();

        return new Seed(courseSectionId, room.Id, professor.Id, activity.RowVersion,
            [.. schedule.Select(item => (item.Id, item.RowVersion))]);
    }

    /// <summary>Cliente habilitado en Development que solo presenta los roles indicados.</summary>
    private static HttpClient Client(ActivityTestFactory factory, params string[] roles) =>
        Development(factory, null, roles);

    private static HttpClient TrialClient(ActivityTestFactory factory, string role, string connection) =>
        Development(factory, connection, [Permission.ACTIVITY_ACCESS, Permission.VIEW_CALENDAR, role]);

    private static HttpClient Development(ActivityTestFactory factory, string? connection, string[]? roles)
    {
        var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
            if (connection is null) return;
            // El ensayo aísla la base dedicada en LocalDB sin tocar la configuración de la aplicación.
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<SadActivitiesContext>>();
                services.RemoveAll<SadActivitiesContext>();
                services.RemoveAll<ISadActivitiesContext>();
                services.AddScoped<ISadActivitiesContext>(_ => new SadActivitiesContext(
                    new DbContextOptionsBuilder<SadActivitiesContext>().UseSqlServer(connection).Options));
            });
        });
        var client = host.CreateClient();
        if (roles is not null) client.DefaultRequestHeaders.Add("X-Test-Roles", string.Join(',', roles));
        return client;
    }

    private sealed record Seed(long? CourseSectionId, long RoomId, long ProfessorId, byte[] ActivityVersion,
        IReadOnlyList<(long Id, byte[] Version)> Occurrences);
}
