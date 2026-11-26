using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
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
/// Suspensión y reactivación de una ocurrencia del catálogo dedicado: permiso por categoría
/// persistida, versiones de fila, transacción y auditoría.
/// </summary>
public sealed class SuspensionTests
{
    private const string TeachingRoute = "/api/activities/dedicated/teaching/occurrences/1/suspension";
    private const string NonTeachingRoute = "/api/activities/dedicated/non-teaching/occurrences/1/suspension";
    private static readonly string ValidVersion = Convert.ToBase64String(new byte[8]);

    private static object Body() => new
    {
        suspended = true,
        activityRowVersion = ValidVersion,
        occurrenceRowVersion = ValidVersion,
    };

    // La ruta de suspensión solo existe en Development y con los dos interruptores del ensayo.
    [Theory]
    [InlineData("Development", "true", "false")]
    [InlineData("Development", "false", "true")]
    [InlineData("Production", "true", "true")]
    public async Task Suspension_is_hidden_without_both_switches_in_development(string environment, string reads,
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
            $"{Permission.ACTIVITY_ACCESS},{Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(TeachingRoute, Body())).StatusCode);
    }

    // Cada ruta exige su permiso de suspensión; ni la edición ni el alta lo sustituyen.
    [Theory]
    [InlineData(Permission.EDIT_NON_TEACHING_ACTIVITY_SUSPENSION_STATE)]
    [InlineData(Permission.EDIT_TEACHING_ACTIVITY)]
    [InlineData(Permission.CREATE_TEACHING_ACTIVITY)]
    [InlineData(Permission.ACTIVITY_ACCESS)]
    public async Task Suspension_requires_the_exact_category_permission(string role)
    {
        using var factory = new ActivityTestFactory();
        using var client = Client(factory, Permission.ACTIVITY_ACCESS, role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(TeachingRoute, Body())).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Each_route_rejects_the_other_category_permission_module_access_and_anonymous_requests()
    {
        using var factory = new ActivityTestFactory();
        using var teaching = Client(factory, Permission.ACTIVITY_ACCESS,
            Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE);
        using var nonTeaching = Client(factory, Permission.ACTIVITY_ACCESS,
            Permission.EDIT_NON_TEACHING_ACTIVITY_SUSPENSION_STATE);
        using var withoutModule = Client(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE);
        using var anonymous = Development(factory, null, roles: null);

        Assert.Equal(HttpStatusCode.Forbidden, (await nonTeaching.PostAsJsonAsync(TeachingRoute, Body())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teaching.PostAsJsonAsync(NonTeachingRoute, Body())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await withoutModule.PostAsJsonAsync(TeachingRoute, Body())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(TeachingRoute, Body())).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    // Un cuerpo o una versión mal formados se rechazan antes de leer la base.
    [Theory]
    [InlineData("missing-suspended")]
    [InlineData("null-suspended")]
    [InlineData("activity-version")]
    [InlineData("short-version")]
    [InlineData("occurrence-version")]
    [InlineData("missing-version")]
    public async Task Invalid_suspension_input_is_rejected_before_any_read_or_write(string scenario)
    {
        using var factory = new ActivityTestFactory();
        using var client = Client(factory, Permission.ACTIVITY_ACCESS,
            Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE);
        var body = JsonSerializer.SerializeToNode(Body())!.AsObject();
        switch (scenario)
        {
            case "missing-suspended": body.Remove("suspended"); break;
            case "null-suspended": body["suspended"] = null; break;
            case "activity-version": body["activityRowVersion"] = "no-es-base64"; break;
            case "short-version": body["activityRowVersion"] = "AAAA"; break;
            case "occurrence-version": body["occurrenceRowVersion"] = "AAAAAAAAAA=="; break;
            default: body.Remove("occurrenceRowVersion"); break;
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(TeachingRoute, body)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task A_non_positive_occurrence_id_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Client(factory, Permission.ACTIVITY_ACCESS,
            Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE);

        var response = await client.PostAsJsonAsync(
            "/api/activities/dedicated/teaching/occurrences/0/suspension", Body());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Suspending_flips_the_flag_writes_one_audit_row_and_bumps_the_version()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);

        var response = await client.PostAsJsonAsync(Route("teaching", seed.Occurrences[0].Id), new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using (var envelope = JsonDocument.Parse(body))
            Assert.True(envelope.RootElement.GetProperty("success").GetBoolean());
        var (suspended, version) = Detail(body);
        Assert.True(suspended);
        Assert.NotEqual(Convert.ToBase64String(seed.Occurrences[0].Version), version);

        await using var db = LegacyTrialImporter.Open(connection);
        var occurrence = await db.ActivityOccurrences.SingleAsync();
        Assert.True(occurrence.Suspended);
        Assert.NotEqual(seed.Occurrences[0].Version, occurrence.RowVersion);

        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal("suspension", audit.Action);
        Assert.Equal("usuario-prueba", audit.Actor);
        Assert.Equal(seed.Occurrences[0].Id, audit.ActivityOccurrenceId);
        Assert.Equal(TimeSpan.Zero, audit.RecordedAt.Offset);
        Assert.Contains("\"suspended\":true", audit.Payload);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Reactivation_restores_the_occurrence_and_audits_reactivacion()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, false, suspended: true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_NON_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);

        var response = await client.PostAsJsonAsync(Route("non-teaching", seed.Occurrences[0].Id), new
        {
            suspended = false,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (suspended, version) = Detail(await response.Content.ReadAsStringAsync());
        Assert.False(suspended);
        Assert.NotEqual(Convert.ToBase64String(seed.Occurrences[0].Version), version);

        await using var db = LegacyTrialImporter.Open(connection);
        Assert.False((await db.ActivityOccurrences.SingleAsync()).Suspended);
        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal("reactivacion", audit.Action);
        Assert.Equal("usuario-prueba", audit.Actor);
        Assert.Contains("\"suspended\":false", audit.Payload);
    }

    // Repetir el estado vigente no escribe ni audita: se informa que no hubo cambio.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Repeating_the_same_state_writes_nothing_and_audits_nothing()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);
        var route = Route("teaching", seed.Occurrences[0].Id);

        var unchanged = await client.PostAsJsonAsync(route, new
        {
            suspended = false,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });
        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        Assert.Equal(0, await AuditsAsync(connection));
        await using (var before = LegacyTrialImporter.Open(connection))
            Assert.Equal(seed.Occurrences[0].Version, (await before.ActivityOccurrences.SingleAsync()).RowVersion);

        // Tras suspender, repetir el mismo estado con las versiones devueltas tampoco escribe.
        var suspended = await client.PostAsJsonAsync(route, new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        var (_, version) = Detail(await suspended.Content.ReadAsStringAsync());
        Assert.Equal(1, await AuditsAsync(connection));

        var repeated = await client.PostAsJsonAsync(route, new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = version,
        });
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(1, await AuditsAsync(connection));
        await using var db = LegacyTrialImporter.Open(connection);
        var occurrence = await db.ActivityOccurrences.SingleAsync();
        Assert.True(occurrence.Suspended);
        Assert.Equal(Convert.FromBase64String(version), occurrence.RowVersion);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Stale_row_versions_are_rejected_without_writing()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);
        var route = Route("teaching", seed.Occurrences[0].Id);

        var staleActivity = await client.PostAsJsonAsync(route, new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(new byte[8]),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });
        Assert.Equal(HttpStatusCode.Conflict, staleActivity.StatusCode);

        var staleOccurrence = await client.PostAsJsonAsync(route, new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(new byte[8]),
        });
        Assert.Equal(HttpStatusCode.Conflict, staleOccurrence.StatusCode);

        await using var db = LegacyTrialImporter.Open(connection);
        var occurrence = await db.ActivityOccurrences.SingleAsync();
        Assert.False(occurrence.Suspended);
        Assert.Equal(seed.Occurrences[0].Version, occurrence.RowVersion);
        Assert.Equal(0, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_soft_deleted_occurrence_is_not_found()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        await using (var deleted = LegacyTrialImporter.Open(connection))
        {
            var occurrence = await deleted.ActivityOccurrences.SingleAsync();
            occurrence.DeletedAt = DateTimeOffset.UtcNow;
            await deleted.SaveChangesAsync();
        }
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);

        var response = await client.PostAsJsonAsync(Route("teaching", seed.Occurrences[0].Id), new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var db = LegacyTrialImporter.Open(connection);
        Assert.False((await db.ActivityOccurrences.SingleAsync()).Suspended);
        Assert.Equal(0, await AuditsAsync(connection));
    }

    // La categoría persistida manda: una fila no docente o sin clasificar no autoriza la ruta docente.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_persisted_non_teaching_or_unclassified_activity_cannot_be_changed_through_the_teaching_route()
    {
        var connection = await TrialDatabaseAsync();
        var nonTeaching = await SeedAsync(connection, false);
        var unclassified = await SeedAsync(connection, null);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);

        var throughTeaching = await client.PostAsJsonAsync(
            Route("teaching", nonTeaching.Occurrences[0].Id), new
            {
                suspended = true,
                activityRowVersion = Convert.ToBase64String(nonTeaching.ActivityVersion),
                occurrenceRowVersion = Convert.ToBase64String(nonTeaching.Occurrences[0].Version),
            });
        Assert.Equal(HttpStatusCode.Forbidden, throughTeaching.StatusCode);

        var throughUnclassified = await client.PostAsJsonAsync(
            Route("teaching", unclassified.Occurrences[0].Id), new
            {
                suspended = true,
                activityRowVersion = Convert.ToBase64String(unclassified.ActivityVersion),
                occurrenceRowVersion = Convert.ToBase64String(unclassified.Occurrences[0].Version),
            });
        Assert.Equal(HttpStatusCode.Forbidden, throughUnclassified.StatusCode);

        await using var db = LegacyTrialImporter.Open(connection);
        Assert.Equal(0, await db.ActivityOccurrences.CountAsync(x => x.Suspended));
        Assert.Equal(0, await db.ActivityAudits.CountAsync());
    }

    // El cambio alcanza una sola ocurrencia: el resto de la serie conserva su estado y su versión.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Another_occurrence_of_the_same_series_keeps_its_state()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true, occurrences: 2);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);

        var response = await client.PostAsJsonAsync(Route("teaching", seed.Occurrences[1].Id), new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[1].Version),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = LegacyTrialImporter.Open(connection);
        var untouched = await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[0].Id);
        Assert.False(untouched.Suspended);
        Assert.Equal(seed.Occurrences[0].Version, untouched.RowVersion);
        Assert.True((await db.ActivityOccurrences.SingleAsync(x => x.Id == seed.Occurrences[1].Id)).Suspended);
        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal(seed.Occurrences[1].Id, audit.ActivityOccurrenceId);
    }

    // Solo cambia la bandera: la actividad, su horario, las salas y los profesores quedan intactos.
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Activity_fields_rooms_and_professors_remain_unchanged()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, connection);

        var response = await client.PostAsJsonAsync(Route("teaching", seed.Occurrences[0].Id), new
        {
            suspended = true,
            activityRowVersion = Convert.ToBase64String(seed.ActivityVersion),
            occurrenceRowVersion = Convert.ToBase64String(seed.Occurrences[0].Version),
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var db = LegacyTrialImporter.Open(connection);
        var activity = await db.Activities.SingleAsync();
        Assert.Equal("CLASE", activity.Type);
        Assert.Equal("Título original", activity.Title);
        Assert.Equal("Descripción original", activity.Description);
        Assert.True(activity.Published);
        Assert.True(activity.IsTeaching);
        Assert.Equal(seed.CourseSectionId, activity.CourseSectionId);
        Assert.Equal(seed.ActivityVersion, activity.RowVersion);

        var occurrence = await db.ActivityOccurrences.SingleAsync();
        Assert.Equal(new DateTime(2026, 11, 24, 9, 0, 0), occurrence.StartsAt);
        Assert.Equal(new DateTime(2026, 11, 24, 10, 0, 0), occurrence.EndsAt);

        Assert.Equal(1, await db.OccurrenceRooms.CountAsync());
        Assert.Equal(1, await db.ActivityProfessors.CountAsync());
        Assert.Equal(1, await db.Rooms.CountAsync());
        Assert.Equal(1, await db.Professors.CountAsync());
        Assert.Equal(seed.RoomId, (await db.OccurrenceRooms.SingleAsync()).RoomId);
        Assert.Equal(seed.ProfessorId, (await db.ActivityProfessors.SingleAsync()).ProfessorId);
    }

    private static string Route(string segment, long occurrenceId) =>
        $"/api/activities/dedicated/{segment}/occurrences/{occurrenceId}/suspension";

    private static (bool Suspended, string Version) Detail(string json)
    {
        using var document = JsonDocument.Parse(json);
        var detail = document.RootElement.GetProperty("data").GetProperty("activity");
        return (detail.GetProperty("activity").GetProperty("suspended").GetBoolean(),
            detail.GetProperty("occurrenceRowVersion").GetString()!);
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

    private static async Task<Seed> SeedAsync(string connection, bool? isTeaching, bool suspended = false,
        int occurrences = 1)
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

        // Sala y profesor asignados: el cambio de suspensión no puede tocarlos ni desvincularlos.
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
                ActivityId = activity.Id, StartsAt = start, EndsAt = start.AddHours(1), Suspended = suspended,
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

    private static HttpClient Enabled(ActivityTestFactory factory, string role, string connection) =>
        Development(factory, connection, [Permission.ACTIVITY_ACCESS, role]);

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
