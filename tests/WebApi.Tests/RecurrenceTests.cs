using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Application.Activities.Commands.CreateActivity;
using Application.Common.Interfaces;
using Application.Common.Services;
using Domain.Constants;
using Domain.Entities.SADActividades;
using Infrastructure.Data.Import;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace WebApi.Tests;

/// <summary>
/// Recurrencia semanal del alta dedicada: serie con límite inclusivo, tope de 52 ocurrencias,
/// una sola transacción y una única auditoría.
/// </summary>
public sealed class RecurrenceTests
{
    private const string Route = "/api/activities/dedicated/teaching";
    private static readonly DateOnly Start = new(2026, 11, 24);

    private static object Body(DateOnly date, string? repeatUntil, string start = "09:00", string end = "10:00") => new
    {
        type = "CLASE", title = "Actividad nueva", description = (string?)null,
        date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), start, end, published = true,
        period = "20262", courseCode = "MAT01", sectionCode = "1", repeatUntil,
    };

    private static string Limit(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Crea un catálogo de ensayo aislado con migraciones aplicadas y un curso activo.</summary>
    private static async Task<string> TrialAsync()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using (var schema = LegacyTrialImporter.Open(connection)) await schema.Database.MigrateAsync();
        await using (var seed = LegacyTrialImporter.Open(connection))
        {
            seed.CourseSections.Add(new CourseSection
            {
                Period = "20262", CourseCode = "MAT01", SectionCode = "1", Name = "Curso de prueba", Active = true,
            });
            await seed.SaveChangesAsync();
        }
        return connection;
    }

    private static async Task<CreateActivityResult> CreateAsync(ISadActivitiesContext db, DateOnly date, DateOnly? repeatUntil)
    {
        var response = await new CreateActivityHandler(db, new ApiResponseService()).Handle(
            new("CLASE", "Actividad nueva", null, true, date, new TimeOnly(9, 0), new TimeOnly(10, 0), true,
                "20262", "MAT01", "1", "prueba", repeatUntil), default);
        return response.Data!;
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Without_limit_the_create_keeps_one_occurrence_and_the_single_response()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        var created = await CreateAsync(db, Start, null);

        Assert.Equal(CreateActivityOutcome.Created, created.Outcome);
        Assert.Equal("24/11/2026", created.Activity!.Activity.Date);
        Assert.Equal("09:00", created.Activity.Activity.Start);
        Assert.Equal("10:00", created.Activity.Activity.End);
        var occurrence = await db.ActivityOccurrences.SingleAsync();
        Assert.Equal(new[] { occurrence.Id.ToString(CultureInfo.InvariantCulture) }, created.OccurrenceIds);
        // El alta individual conserva el payload de auditoría anterior, sin marcas de serie.
        Assert.Equal("{\"teaching\":true,\"published\":true}",
            await db.ActivityAudits.Select(x => x.Payload).SingleAsync());
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Series_with_a_limit_persists_every_seventh_day_up_to_the_inclusive_limit()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        var created = await CreateAsync(db, Start, new DateOnly(2026, 12, 15));

        Assert.Equal(CreateActivityOutcome.Created, created.Outcome);
        Assert.Equal(
            new[] { new DateTime(2026, 11, 24, 9, 0, 0), new DateTime(2026, 12, 1, 9, 0, 0),
                    new DateTime(2026, 12, 8, 9, 0, 0), new DateTime(2026, 12, 15, 9, 0, 0) },
            await db.ActivityOccurrences.OrderBy(x => x.StartsAt).Select(x => x.StartsAt).ToListAsync());
        Assert.Equal(
            new[] { new DateTime(2026, 11, 24, 10, 0, 0), new DateTime(2026, 12, 1, 10, 0, 0),
                    new DateTime(2026, 12, 8, 10, 0, 0), new DateTime(2026, 12, 15, 10, 0, 0) },
            await db.ActivityOccurrences.OrderBy(x => x.StartsAt).Select(x => x.EndsAt).ToListAsync());
        var activityId = await db.Activities.Select(x => x.Id).SingleAsync();
        Assert.All(await db.ActivityOccurrences.ToListAsync(), x => Assert.Equal(activityId, x.ActivityId));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Occurrence_list_matches_the_persisted_rows_in_chronological_order()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        var created = await CreateAsync(db, Start, new DateOnly(2027, 1, 5));

        var persisted = await db.ActivityOccurrences.OrderBy(x => x.StartsAt).Select(x => x.Id).ToListAsync();
        Assert.Equal(7, persisted.Count);
        Assert.Equal(persisted.Select(x => x.ToString(CultureInfo.InvariantCulture)), created.OccurrenceIds);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Limit_equal_to_the_start_date_creates_one_occurrence()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        var created = await CreateAsync(db, Start, Start);

        Assert.Equal(CreateActivityOutcome.Created, created.Outcome);
        Assert.Single(created.OccurrenceIds);
        Assert.Equal(new[] { new DateTime(2026, 11, 24, 9, 0, 0) },
            await db.ActivityOccurrences.Select(x => x.StartsAt).ToListAsync());
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Series_records_one_audit_row_with_the_occurrence_count()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        await CreateAsync(db, Start, new DateOnly(2026, 12, 15));

        var audit = await db.ActivityAudits.SingleAsync();
        Assert.Equal("alta", audit.Action);
        Assert.Equal("prueba", audit.Actor);
        Assert.Equal("{\"teaching\":true,\"published\":true,\"series\":true,\"occurrences\":4}", audit.Payload);
        var first = await db.ActivityOccurrences.OrderBy(x => x.StartsAt).Select(x => x.Id).FirstAsync();
        Assert.Equal(first, audit.ActivityOccurrenceId);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Series_longer_than_the_cap_writes_nothing()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        var created = await CreateAsync(db, Start, Start.AddDays(52 * 7));

        Assert.Equal(CreateActivityOutcome.InvalidSeries, created.Outcome);
        Assert.Null(created.Activity);
        Assert.Empty(created.OccurrenceIds);
        Assert.Equal(0, await db.Activities.CountAsync());
        Assert.Equal(0, await db.ActivityOccurrences.CountAsync());
        Assert.Equal(0, await db.ActivityAudits.CountAsync());
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Boundary_of_52_occurrences_is_accepted()
    {
        var connection = await TrialAsync();
        await using var db = LegacyTrialImporter.Open(connection);

        var created = await CreateAsync(db, Start, Start.AddDays(51 * 7));

        Assert.Equal(CreateActivityOutcome.Created, created.Outcome);
        Assert.Equal(52, await db.ActivityOccurrences.CountAsync());
        Assert.Equal(Start.AddDays(51 * 7).ToDateTime(new TimeOnly(9, 0)),
            await db.ActivityOccurrences.MaxAsync(x => x.StartsAt));
        Assert.Single(await db.ActivityAudits.ToListAsync());
    }

    [Fact]
    public async Task Limit_before_the_start_date_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory);
        var response = await client.PostAsJsonAsync(Route, Body(Start, Limit(Start.AddDays(-1))));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Malformed_limit_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Route, Body(Start, "2026-02-30"))).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Series_of_53_occurrences_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(Route, Body(Start, Limit(Start.AddDays(52 * 7))))).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Invalid_time_with_a_limit_is_rejected_before_any_read_or_write()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(Route, Body(Start, Limit(Start.AddDays(27)), "10:00", "09:00"))).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    private static HttpClient Enabled(ActivityTestFactory factory)
    {
        var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", $"{Permission.ACTIVITY_ACCESS},{Permission.CREATE_TEACHING_ACTIVITY}");
        return client;
    }
}
