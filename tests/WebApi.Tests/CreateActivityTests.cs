using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Activities.Commands.CreateActivity;
using Application.Common.Services;
using Domain.Constants;
using Domain.Entities.SADActividades;
using Infrastructure.Data;
using Infrastructure.Data.Import;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace WebApi.Tests;

public sealed class CreateActivityTests
{
    private const string Route = "/api/activities/dedicated/teaching";
    private static readonly object TeachingBody = new
    {
        type = "CLASE", title = "Actividad nueva", description = (string?)null,
        date = "2026-11-24", start = "09:00", end = "10:00", published = true,
        period = "20262", courseCode = "MAT01", sectionCode = "1",
    };

    [Theory]
    [InlineData("Development", "true", "false")]
    [InlineData("Development", "false", "true")]
    [InlineData("Production", "true", "true")]
    public async Task Writes_are_hidden_without_both_switches_in_development(string environment, string reads, string writes)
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
        client.DefaultRequestHeaders.Add("X-Test-Roles", $"{Permission.ACTIVITY_ACCESS},{Permission.CREATE_TEACHING_ACTIVITY}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(Route, TeachingBody)).StatusCode);
    }

    [Theory]
    [InlineData(Permission.CREATE_NON_TEACHING_ACTIVITY)]
    [InlineData(Permission.ACTIVITY_ACCESS)]
    public async Task Create_requires_the_exact_category_permission(string role)
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Route, TeachingBody)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Theory]
    [InlineData("date", "2026-02-30")]
    [InlineData("start", "25:00")]
    [InlineData("end", "08:00")]
    [InlineData("title", " ")]
    [InlineData("type", " ")]
    [InlineData("sectionCode", "123")]
    public async Task Invalid_create_input_is_rejected_before_any_read_or_write(string field, string value)
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.CREATE_TEACHING_ACTIVITY);
        var body = JsonSerializer.SerializeToNode(TeachingBody)!.AsObject();
        body[field] = value;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Route, body)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Non_teaching_route_rejects_a_course_reference()
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.CREATE_NON_TEACHING_ACTIVITY);
        var body = JsonSerializer.SerializeToNode(TeachingBody)!.AsObject();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/activities/dedicated/non-teaching", body)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Fact]
    public async Task Each_route_rejects_the_other_category_permission_and_anonymous_requests()
    {
        using var factory = new ActivityTestFactory();
        using var teaching = Enabled(factory, Permission.CREATE_TEACHING_ACTIVITY);
        using var nonTeaching = Enabled(factory, Permission.CREATE_NON_TEACHING_ACTIVITY);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await nonTeaching.PostAsJsonAsync(Route, TeachingBody)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await teaching.PostAsJsonAsync("/api/activities/dedicated/non-teaching", TeachingBody)).StatusCode);
        using var anonymous = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        }).CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Route, TeachingBody)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [Theory]
    [InlineData("isTeaching", true)]
    [InlineData("category", "OTRO")]
    public async Task Category_is_never_taken_from_the_body(string field, object value)
    {
        using var factory = new ActivityTestFactory();
        using var client = Enabled(factory, Permission.CREATE_NON_TEACHING_ACTIVITY);
        var body = JsonSerializer.SerializeToNode(TeachingBody)!.AsObject();
        body[field] = JsonSerializer.SerializeToNode(value);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/activities/dedicated/non-teaching", body)).StatusCode);
        Assert.Equal(0, factory.Procedures.Calls);
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Create_persists_activity_occurrence_and_audit_and_appears_in_the_calendar()
    {
        var cs = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using (var schema = LegacyTrialImporter.Open(cs)) await schema.Database.MigrateAsync();
        await using (var seed = LegacyTrialImporter.Open(cs))
        {
            seed.CourseSections.Add(new CourseSection
            {
                Period = "20262", CourseCode = "MAT01", SectionCode = "1", Name = "Curso de prueba", Active = true,
            });
            await seed.SaveChangesAsync();
        }

        await using var db = LegacyTrialImporter.Open(cs);
        var responses = new ApiResponseService();
        var handler = new CreateActivityHandler(db, responses);
        var created = await handler.Handle(new("CLASE", "Actividad nueva", null, true, new DateOnly(2026, 11, 24),
            new TimeOnly(9, 0), new TimeOnly(10, 0), true, "20262", "MAT01", "1", "prueba"), default);

        Assert.Equal(CreateActivityOutcome.Created, created.Data!.Outcome);
        Assert.Equal("DOCENCIA", created.Data.Activity!.Activity.Category);
        Assert.Equal("prueba", await db.ActivityAudits.Select(x => x.Actor).SingleAsync());
        Assert.Equal("alta", await db.ActivityAudits.Select(x => x.Action).SingleAsync());
        Assert.True((await db.Activities.SingleAsync()).Published);

        var missing = await handler.Handle(new("CLASE", "Sin curso", null, true, new DateOnly(2026, 11, 24),
            new TimeOnly(11, 0), new TimeOnly(12, 0), false, "20262", "NOEXISTE", "9", "prueba"), default);
        Assert.Equal(CreateActivityOutcome.CourseUnavailable, missing.Data!.Outcome);
        Assert.Equal(1, await db.Activities.CountAsync());
        Assert.Equal(1, await db.ActivityOccurrences.CountAsync());
        Assert.Equal(1, await db.ActivityAudits.CountAsync());

        var nonTeaching = await handler.Handle(new("CHARLA", "Charla", "Descripción", false, new DateOnly(2026, 11, 25),
            new TimeOnly(8, 0), new TimeOnly(9, 0), false, null, null, null, "prueba"), default);
        Assert.Equal(CreateActivityOutcome.Created, nonTeaching.Data!.Outcome);
        Assert.Equal("OTRO", nonTeaching.Data.Activity!.Activity.Category);
        Assert.Null(nonTeaching.Data.Activity.Activity.Course);
    }

    private static HttpClient Enabled(ActivityTestFactory factory, string role)
    {
        var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Activities:EnableDedicatedReads", "true");
            builder.UseSetting("Activities:EnableDedicatedWrites", "true");
            builder.UseSetting("ConnectionStrings:AppConfig", "");
        });
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Roles", $"{Permission.ACTIVITY_ACCESS},{role}");
        return client;
    }
}
