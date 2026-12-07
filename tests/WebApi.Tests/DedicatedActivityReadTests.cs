using System.Net;
using System.Text.Json;
using Application.Activities.Queries;
using Application.Activities.Queries.GetActivities;
using Application.Activities.Queries.GetActivity;
using Application.Activities.Queries.GetActivityCatalogs;
using Domain.Entities.SADActividades;
using Infrastructure.Data;
using Infrastructure.Data.Import;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Data.SqlClient;
using Domain.Constants;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace WebApi.Tests;

public sealed class DedicatedActivityReadTests
{
    [Fact]
    public async Task Staging_pilot_publishes_its_mode_and_keeps_legacy_reads_disabled()
    {
        using var factory = new ActivityTestFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Staging");
            builder.UseSetting("Activities:DedicatedPilot", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        using var client = host.CreateClient();
        using var response = await client.GetAsync("/api/config/keycloak");
        using var config = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(config.RootElement.GetProperty("activitiesPilot").GetProperty("writes").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/activities/catalogs?category=TODAS&sector=TODOS")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/activities/dedicated/catalogs?category=TODAS&sector=TODOS")).StatusCode);
    }

    private const string Day = "/api/activities/dedicated?date=2026-11-24&category=-100&sector=TODOS&location=TODAS";

    [Fact]
    public async Task Explicit_test_source_never_falls_back_to_legacy()
    {
        using var factory = new ActivityTestFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("ConnectionStrings:SadActividades", "");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", $"{Permission.ACTIVITY_ACCESS},{Permission.VIEW_CALENDAR}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(Day)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Theory]
    [InlineData("Development", "false")]
    [InlineData("Production", "true")]
    public async Task Dedicated_route_is_hidden_without_development_and_opt_in(string environment, string optIn)
    {
        using var factory = new ActivityTestFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Activities:EnableDedicatedReads", optIn);
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", $"{Permission.ACTIVITY_ACCESS},{Permission.VIEW_CALENDAR}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Day)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Day.Replace("/dedicated", ""))).StatusCode);
        Assert.Equal(1, factory.Procedures.Calls);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Dedicated_queries_read_only_the_trial_rows_they_should()
    {
        var cs = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        var start = new DateTime(2026, 11, 24, 9, 0, 0);
        await using (var schema = LegacyTrialImporter.Open(cs)) await schema.Database.MigrateAsync();
        LegacyTrialRow Row(long folio, bool teaching, string room) =>
            new(folio, "CLASE", "Ensayo", null, teaching, true, true, start, start.AddHours(1), null, [room]);
        await LegacyTrialImporter.ImportAsync(cs, new([91, 92, 93], [Row(91, true, "A"), Row(92, false, "B"), Row(93, false, "B")],
            [new("A", "Sala A", "OTRO", true, false), new("B", "Sala B", "CENTRAL", true, false)]));

        await using var db = LegacyTrialImporter.Open(cs);
        var deleted = await db.LegacyActivityMaps.Where(x => x.SadActivityId == 93).Select(x => x.ActivityOccurrenceId).SingleAsync();
        await db.ActivityOccurrences.Where(x => x.Id == deleted)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.DeletedAt, DateTimeOffset.UtcNow));
        var responses = new Application.Common.Services.ApiResponseService();

        var list = (await new GetDedicatedActivitiesHandler(db, responses)
            .Handle(new(new(new DateOnly(2026, 11, 24), -100, "TODOS", "TODAS")), default)).Data!;
        Assert.Equal(new long?[] { 91, 92 }, list.Select(row => row.LegacyFolio));
        Assert.Equal("DOCENCIA", list[0].Category);
        Assert.Equal("OTRO", list[1].Category);
        Assert.Equal("09:00", list[0].Start);
        Assert.Equal("24/11/2026", list[0].Date);
        Assert.Equal("Sala A", list[0].Rooms);
        Assert.True(list[0].Suspended);

        IReadOnlyList<DedicatedActivityRowDTO> Rows(int category) =>
            new GetDedicatedActivitiesHandler(db, responses)
                .Handle(new(new(new DateOnly(2026, 11, 24), category, "TODOS", "TODAS")), default).Result.Data!;
        Assert.Single(Rows(1));
        Assert.Single(Rows(0));
        Assert.Empty(new GetDedicatedActivitiesHandler(db, responses)
            .Handle(new(new(new DateOnly(2026, 11, 25), -100, "TODOS", "TODAS")), default).Result.Data!);
        Assert.Single(new GetDedicatedActivitiesHandler(db, responses)
            .Handle(new(new(new DateOnly(2026, 11, 24), -100, "OTRO", "A")), default).Result.Data!);
        Assert.Empty(new GetDedicatedActivitiesHandler(db, responses)
            .Handle(new(new(new DateOnly(2026, 11, 24), -100, "OTRO", "B")), default).Result.Data!);

        var id = long.Parse(list[0].Id, System.Globalization.CultureInfo.InvariantCulture);
        var detail = (await new GetDedicatedActivityHandler(db, responses).Handle(new(id), default)).Data;
        Assert.Equal(91, detail!.Activity.LegacyFolio);
        Assert.Null((await new GetDedicatedActivityHandler(db, responses).Handle(new(id + 1000), default)).Data);

        var catalogs = (await new GetDedicatedActivityCatalogsHandler(db, responses)
            .Handle(new(new("DOCENCIA", "OTRO")), default)).Data!;
        Assert.Equal(new[] { "TODAS", "A" }, catalogs.Locations.Select(x => x.Value));
        Assert.Equal(new[] { "CENTRAL", "OTRO", "TODOS" }, catalogs.Sectors.Select(x => x.Value).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(new[] { "CLASE" }, catalogs.Types.Select(x => x.Value));
    }

    [Fact]
    public async Task Dedicated_route_requires_both_permissions()
    {
        using var factory = new ActivityTestFactory();
        using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", Permission.ACTIVITY_ACCESS);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Day)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }
}
