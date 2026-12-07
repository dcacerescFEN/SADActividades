using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Activities.Commands.UpdateActivity;
using Application.Common.Interfaces;
using Application.Common.Services;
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

public sealed class UpdateActivityTests
{
    private const string TeachingRoute = "/api/activities/dedicated/teaching/occurrences/1";
    private const string NonTeachingRoute = "/api/activities/dedicated/non-teaching/occurrences/1";
    private static readonly string ValidVersion = Convert.ToBase64String(new byte[8]);

    private static readonly object TeachingBody = new
    {
        title = "Actividad editada", description = (string?)null, published = true,
        date = "2026-11-24", start = "09:00", end = "10:00",
        period = "20262", courseCode = "MAT01", sectionCode = "1",
        activityRowVersion = ValidVersion, occurrenceRowVersion = ValidVersion,
    };

    private static readonly object NonTeachingBody = new
    {
        title = "Actividad editada", description = (string?)null, published = true,
        date = "2026-11-24", start = "09:00", end = "10:00",
        period = (string?)null, courseCode = (string?)null, sectionCode = (string?)null,
        activityRowVersion = ValidVersion, occurrenceRowVersion = ValidVersion,
    };

    [Theory]
    [InlineData("Development", "true", "false")]
    [InlineData("Development", "false", "true")]
    [InlineData("Production", "true", "true")]
    public async Task Edits_are_hidden_without_both_switches_in_development(string environment, string reads, string writes)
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
        client.DefaultRequestHeaders.Add("X-Test-Roles", $"{Permission.ACTIVITY_ACCESS},{Permission.EDIT_TEACHING_ACTIVITY}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(TeachingRoute, TeachingBody)).StatusCode);
    }

    [Theory]
    [InlineData(Permission.EDIT_NON_TEACHING_ACTIVITY)]
    [InlineData(Permission.CREATE_TEACHING_ACTIVITY)]
    [InlineData(Permission.ACTIVITY_ACCESS)]
    public async Task Update_requires_the_exact_category_permission(string role)
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(TeachingRoute, TeachingBody)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Each_route_rejects_the_other_category_permission_and_anonymous_requests()
    {
        using var factory = new ActivityTestFactory();
        using var teaching = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY);
        using var nonTeaching = Enabled(factory, Permission.EDIT_NON_TEACHING_ACTIVITY);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await nonTeaching.PutAsJsonAsync(TeachingRoute, TeachingBody)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await teaching.PutAsJsonAsync(NonTeachingRoute, TeachingBody)).StatusCode);
        using var anonymous = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        }).CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(TeachingRoute, TeachingBody)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Theory]
    [InlineData("title", " ")]
    [InlineData("date", "2026-02-30")]
    [InlineData("start", "25:00")]
    [InlineData("end", "08:00")]
    [InlineData("period", " ")]
    [InlineData("sectionCode", "123")]
    [InlineData("activityRowVersion", "no-es-base64")]
    [InlineData("occurrenceRowVersion", "AAAAAAAAAA==")]
    public async Task Invalid_update_input_is_rejected_before_any_read_or_write(string field, string value)
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY);
        var body = JsonSerializer.SerializeToNode(TeachingBody)!.AsObject();
        body[field] = value;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(TeachingRoute, body)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task An_over_long_description_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY);
        var body = JsonSerializer.SerializeToNode(TeachingBody)!.AsObject();
        body["description"] = new string('x', 1001);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(TeachingRoute, body)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Non_teaching_route_rejects_a_course_reference()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_NON_TEACHING_ACTIVITY);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(NonTeachingRoute, TeachingBody)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task An_unknown_course_is_rejected_with_400_and_no_partial_write()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection);

        var response = await client.PutAsJsonAsync(
            $"/api/activities/dedicated/teaching/occurrences/{seed.OccurrenceId}", Body(seed, courseCode: "NOEXISTE"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Título original", await TitleAsync(connection));
        Assert.Equal(0, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_successful_edit_changes_occurrence_fields_bumps_its_version_and_writes_one_audit_row()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection);

        // El cuerpo declara otra categoría y otro tipo: ninguno de los dos puede cambiar.
        var body = JsonSerializer.SerializeToNode(Body(seed, courseCode: "MAT01"))!.AsObject();
        body["type"] = "OTRO";
        body["isTeaching"] = false;
        body["category"] = "OTRO";
        var response = await client.PutAsJsonAsync(
            $"/api/activities/dedicated/teaching/occurrences/{seed.OccurrenceId}", body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var envelope = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(envelope.RootElement.GetProperty("success").GetBoolean());

        await using var db = LegacyTrialImporter.Open(connection);
        var activity = await db.Activities.SingleAsync();
        var occurrence = await db.ActivityOccurrences.SingleAsync();
        Assert.Equal("Título original", activity.Title);
        Assert.Equal("Título editado", occurrence.DisplayTitle(activity));
        Assert.Equal("Descripción editada", occurrence.DisplayDescription(activity));
        Assert.True(occurrence.IsPublished(activity));
        Assert.Equal("CLASE", activity.Type);
        Assert.True(activity.IsTeaching);
        Assert.Equal(new DateTime(2026, 11, 25, 14, 0, 0), occurrence.StartsAt);
        Assert.Equal(new DateTime(2026, 11, 25, 15, 30, 0), occurrence.EndsAt);
        Assert.Equal(seed.ActivityVersion, activity.RowVersion);
        Assert.NotEqual(seed.OccurrenceVersion, occurrence.RowVersion);

        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal("edicion", audit.Action);
        Assert.Equal("usuario-prueba", audit.Actor);
        Assert.Equal(seed.OccurrenceId, audit.ActivityOccurrenceId);
        Assert.Equal(TimeSpan.Zero, audit.RecordedAt.Offset);
        Assert.Contains("teaching", audit.Payload);
        Assert.Equal(0, await db.OccurrenceRooms.CountAsync());
        Assert.Equal(0, await db.ActivityProfessors.CountAsync());
        Assert.Equal(0, await db.Professors.CountAsync());
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Stale_row_versions_are_rejected_without_writing()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        await using var db = LegacyTrialImporter.Open(connection);
        var handler = new UpdateActivityHandler(db, new ApiResponseService());

        var staleActivity = await handler.Handle(Edit(seed, activityVersion: new byte[8]), default);
        Assert.Equal(UpdateActivityOutcome.StaleVersion, staleActivity.Data!.Outcome);
        var staleOccurrence = await handler.Handle(Edit(seed, occurrenceVersion: new byte[8]), default);
        Assert.Equal(UpdateActivityOutcome.StaleVersion, staleOccurrence.Data!.Outcome);

        Assert.Equal("Título original", await TitleAsync(connection));
        Assert.Equal(0, await AuditsAsync(connection));

        // Las versiones vigentes sí permiten editar la misma ocurrencia.
        var updated = await handler.Handle(Edit(seed), default);
        Assert.Equal(UpdateActivityOutcome.Updated, updated.Data!.Outcome);
        Assert.Equal("Título editado", updated.Data.Activity!.Activity.Title);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task The_detail_publishes_both_row_versions_and_an_edit_accepts_them()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection, Permission.VIEW_CALENDAR);

        // El detalle es la única lectura que entrega las dos versiones que la edición exige.
        var (activityVersion, occurrenceVersion) = await DetailVersionsAsync(client, seed.OccurrenceId);
        Assert.Equal(8, Convert.FromBase64String(activityVersion).Length);
        Assert.Equal(8, Convert.FromBase64String(occurrenceVersion).Length);
        Assert.Equal(Convert.ToBase64String(seed.ActivityVersion), activityVersion);
        Assert.Equal(Convert.ToBase64String(seed.OccurrenceVersion), occurrenceVersion);

        var response = await client.PutAsJsonAsync(
            $"/api/activities/dedicated/teaching/occurrences/{seed.OccurrenceId}",
            Body(seed, activityVersion: activityVersion, occurrenceVersion: occurrenceVersion));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Título editado", await TitleAsync(connection));
        Assert.Equal(1, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_second_consecutive_edit_succeeds_with_the_versions_the_previous_update_returned()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection);
        var route = $"/api/activities/dedicated/teaching/occurrences/{seed.OccurrenceId}";

        var first = await client.PutAsJsonAsync(route, Body(seed));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var (firstActivityVersion, firstOccurrenceVersion) = Versions(await first.Content.ReadAsStringAsync());
        Assert.Equal(Convert.ToBase64String(seed.ActivityVersion), firstActivityVersion);
        Assert.NotEqual(Convert.ToBase64String(seed.OccurrenceVersion), firstOccurrenceVersion);

        var secondBody = JsonSerializer.SerializeToNode(Body(seed))!.AsObject();
        secondBody["title"] = "Segunda edición";
        secondBody["start"] = "16:00";
        secondBody["end"] = "17:00";
        secondBody["activityRowVersion"] = firstActivityVersion;
        secondBody["occurrenceRowVersion"] = firstOccurrenceVersion;
        var second = await client.PutAsJsonAsync(route, secondBody);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("Segunda edición", await TitleAsync(connection));
        Assert.Equal(2, await AuditsAsync(connection));
        await using (var db = LegacyTrialImporter.Open(connection))
            Assert.Equal(new DateTime(2026, 11, 25, 16, 0, 0), (await db.ActivityOccurrences.SingleAsync()).StartsAt);
        var (secondActivityVersion, secondOccurrenceVersion) = Versions(await second.Content.ReadAsStringAsync());
        Assert.Equal(firstActivityVersion, secondActivityVersion);
        Assert.NotEqual(firstOccurrenceVersion, secondOccurrenceVersion);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_teaching_edit_with_another_active_course_is_rejected_and_keeps_the_persisted_course()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        await using (var other = LegacyTrialImporter.Open(connection))
        {
            other.CourseSections.Add(new CourseSection
            {
                Period = "20262", CourseCode = "FIS02", SectionCode = "1", Name = "Otro curso activo", Active = true,
            });
            await other.SaveChangesAsync();
        }
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection);

        // Las claves enviadas existen y están activas, pero no son las persistidas: no pueden aplicarse.
        var body = JsonSerializer.SerializeToNode(Body(seed))!.AsObject();
        body["courseCode"] = "FIS02";
        var response = await client.PutAsJsonAsync(
            $"/api/activities/dedicated/teaching/occurrences/{seed.OccurrenceId}", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("curso", problem.RootElement.GetProperty("title").GetString()!, StringComparison.OrdinalIgnoreCase);
        await using var db = LegacyTrialImporter.Open(connection);
        var persisted = await db.Activities.SingleAsync();
        Assert.Equal("Título original", persisted.Title);
        Assert.Equal(seed.CourseSectionId, persisted.CourseSectionId);
        var course = await db.CourseSections.SingleAsync(x => x.Id == seed.CourseSectionId!.Value);
        Assert.Equal(("20262", "MAT01", "1"), (course.Period, course.CourseCode, course.SectionCode));
        Assert.Equal(0, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_stale_version_wins_over_an_unknown_course()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection);

        // La versión obsoleta y el curso desconocido viajan juntos: el conflicto de versión manda.
        var response = await client.PutAsJsonAsync(
            $"/api/activities/dedicated/teaching/occurrences/{seed.OccurrenceId}",
            Body(seed, courseCode: "NOEXISTE", activityVersion: Convert.ToBase64String(new byte[8])));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Título original", await TitleAsync(connection));
        Assert.Equal(0, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task The_calendar_list_does_not_publish_row_versions()
    {
        var connection = await TrialDatabaseAsync();
        await SeedAsync(connection, true);
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.EDIT_TEACHING_ACTIVITY, connection, Permission.VIEW_CALENDAR);

        var response = await client.GetAsync("/api/activities/dedicated?date=2026-11-24&category=-100&sector=TODOS&location=TODAS");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("rowVersion", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_concurrent_change_between_read_and_write_returns_a_stale_version()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        // El manejador reutiliza el contexto: las filas ya rastreadas conservan la versión leída.
        await using var db = LegacyTrialImporter.Open(connection);
        await db.ActivityOccurrences.SingleAsync();
        await using (var other = LegacyTrialImporter.Open(connection))
        {
            var activity = await other.Activities.SingleAsync();
            activity.Title = "Cambio ajeno";
            await other.SaveChangesAsync();
        }

        var handler = new UpdateActivityHandler(db, new ApiResponseService());
        var result = await handler.Handle(Edit(seed), default);

        Assert.Equal(UpdateActivityOutcome.StaleVersion, result.Data!.Outcome);
        Assert.Equal("Cambio ajeno", await TitleAsync(connection));
        Assert.Equal(0, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_persisted_non_teaching_or_unclassified_activity_cannot_be_edited_through_the_teaching_route()
    {
        var connection = await TrialDatabaseAsync();
        var nonTeaching = await SeedAsync(connection, false);
        var unclassified = await SeedAsync(connection, null);
        await using var db = LegacyTrialImporter.Open(connection);
        var handler = new UpdateActivityHandler(db, new ApiResponseService());

        var throughTeaching = await handler.Handle(Edit(nonTeaching), default);
        Assert.Equal(UpdateActivityOutcome.CategoryMismatch, throughTeaching.Data!.Outcome);
        var unknown = await handler.Handle(Edit(unclassified), default);
        Assert.Equal(UpdateActivityOutcome.CategoryMismatch, unknown.Data!.Outcome);

        Assert.Equal(2, await db.Activities.CountAsync(x => x.Title == "Título original"));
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

        await using var db = LegacyTrialImporter.Open(connection);
        var result = await new UpdateActivityHandler(db, new ApiResponseService()).Handle(Edit(seed), default);

        Assert.Equal(UpdateActivityOutcome.NotFound, result.Data!.Outcome);
        Assert.Equal("Título original", await TitleAsync(connection));
        Assert.Equal(0, await AuditsAsync(connection));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Editing_one_week_keeps_the_siblings_presentation_and_can_clear_the_description()
    {
        var connection = await TrialDatabaseAsync();
        var seed = await SeedAsync(connection, true);
        await using var db = LegacyTrialImporter.Open(connection);
        var original = await db.ActivityOccurrences.SingleAsync();
        var sibling = new ActivityOccurrence
        {
            ActivityId = original.ActivityId,
            StartsAt = original.StartsAt.AddDays(7),
            EndsAt = original.EndsAt.AddDays(7),
            Title = "Título original",
            Description = "Descripción original",
            Published = false,
        };
        db.ActivityOccurrences.Add(sibling);
        await db.SaveChangesAsync();
        var siblingVersion = sibling.RowVersion.ToArray();

        var handler = new UpdateActivityHandler(db, new ApiResponseService());
        var result = await handler.Handle(Edit(seed) with { Description = null }, default);

        Assert.Equal(UpdateActivityOutcome.Updated, result.Data!.Outcome);
        Assert.Null(result.Data.Activity!.Description);
        Assert.True(result.Data.Activity.Activity.Published);
        await db.Entry(sibling).ReloadAsync();
        var activity = await db.Activities.SingleAsync();
        Assert.Equal("Título original", sibling.DisplayTitle(activity));
        Assert.Equal("Descripción original", sibling.DisplayDescription(activity));
        Assert.False(sibling.IsPublished(activity));
        Assert.Equal(siblingVersion, sibling.RowVersion);
    }

    private static UpdateActivity Edit(Seed seed, bool isTeaching = true, byte[]? activityVersion = null,
        byte[]? occurrenceVersion = null) =>
        new(seed.OccurrenceId, isTeaching, "Título editado", "Descripción editada", true, new DateOnly(2026, 11, 25),
            new TimeOnly(14, 0), new TimeOnly(15, 30), isTeaching ? "20262" : null, isTeaching ? "MAT01" : null,
            isTeaching ? "1" : null, activityVersion ?? seed.ActivityVersion,
            occurrenceVersion ?? seed.OccurrenceVersion, "prueba");

    private static object Body(Seed seed, string courseCode = "MAT01", string? activityVersion = null,
        string? occurrenceVersion = null) => new
    {
        title = "Título editado", description = "Descripción editada", published = true,
        date = "2026-11-25", start = "14:00", end = "15:30",
        period = "20262", courseCode, sectionCode = "1",
        activityRowVersion = activityVersion ?? Convert.ToBase64String(seed.ActivityVersion),
        occurrenceRowVersion = occurrenceVersion ?? Convert.ToBase64String(seed.OccurrenceVersion),
    };

    private static (string Activity, string Occurrence) Versions(string json)
    {
        using var document = JsonDocument.Parse(json);
        var data = document.RootElement.GetProperty("data");
        // El detalle publica las versiones en su raíz; la edición las anida en el detalle del resultado.
        var detail = data.TryGetProperty("activityRowVersion", out _) ? data : data.GetProperty("activity");
        return (detail.GetProperty("activityRowVersion").GetString()!,
            detail.GetProperty("occurrenceRowVersion").GetString()!);
    }

    private static async Task<(string Activity, string Occurrence)> DetailVersionsAsync(HttpClient client, long occurrenceId)
    {
        var response = await client.GetAsync($"/api/activities/dedicated/occurrences/{occurrenceId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Versions(await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> TitleAsync(string connection)
    {
        await using var db = LegacyTrialImporter.Open(connection);
        return await (from occurrence in db.ActivityOccurrences
                      join activity in db.Activities on occurrence.ActivityId equals activity.Id
                      select occurrence.Title ?? activity.Title).SingleAsync();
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

    private static async Task<Seed> SeedAsync(string connection, bool? isTeaching)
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
            Type = "CLASE", Title = "Título original", Description = "Descripción original", Published = false,
            IsTeaching = isTeaching, NeedsProfessorAssignment = isTeaching == true, CourseSectionId = courseSectionId,
        };
        db.Activities.Add(activity);
        await db.SaveChangesAsync();

        var occurrence = new ActivityOccurrence
        {
            ActivityId = activity.Id, StartsAt = new DateTime(2026, 11, 24, 9, 0, 0),
            EndsAt = new DateTime(2026, 11, 24, 10, 0, 0), Suspended = false,
        };
        db.ActivityOccurrences.Add(occurrence);
        await db.SaveChangesAsync();
        return new Seed(occurrence.Id, courseSectionId, activity.RowVersion, occurrence.RowVersion);
    }

    private static HttpClient Enabled(ActivityTestFactory factory, string role, string? connection = null,
        params string[] extraRoles)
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
        client.DefaultRequestHeaders.Add("X-Test-Roles",
            string.Join(',', new[] { Permission.ACTIVITY_ACCESS, role }.Concat(extraRoles)));
        return client;
    }

    private sealed record Seed(long OccurrenceId, long? CourseSectionId, byte[] ActivityVersion, byte[] OccurrenceVersion);
}
