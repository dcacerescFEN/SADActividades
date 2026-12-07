using System.Globalization;
using Application.Activities.Queries.GetActivities;
using Application.Activities.Queries.GetActivity;
using Application.Activities.Queries.GetActivityCatalogs;
using Application.Common.Interfaces;
using Domain.Constants;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

/// <summary>Lecturas de ensayo sin fallback al SAD legado.</summary>
public sealed class DedicatedActivityEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!ReadsEnabled(app)) return;

        var routes = app.MapGroup("/api/activities/dedicated")
            .RequireAuthorization(Permission.ACTIVITY_ACCESS, Permission.VIEW_CALENDAR)
            .WithTags("Actividades (ensayo)");
        routes.MapGet("", List);
        routes.MapGet("/occurrences/{id:long}", Detail);
        routes.MapGet("/catalogs", Catalogs);
    }

    internal static bool ReadsEnabled(IEndpointRouteBuilder app)
    {
        var environment = app.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        var config = app.ServiceProvider.GetRequiredService<IConfiguration>();
        return PilotEnabled(app) || (environment.IsDevelopment() && config.GetValue<bool>("Activities:EnableDedicatedReads"));
    }

    internal static bool WritesEnabled(IEndpointRouteBuilder app) =>
        ReadsEnabled(app) && app.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>("Activities:EnableDedicatedWrites");

    internal static bool PilotEnabled(IEndpointRouteBuilder app) =>
        app.ServiceProvider.GetRequiredService<IWebHostEnvironment>().IsStaging()
        && app.ServiceProvider.GetRequiredService<IConfiguration>().GetValue<bool>("Activities:DedicatedPilot");

    private static async Task<IResult> List(string? date, int category, string? sector, string? location,
        IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            || day == DateOnly.MaxValue || category is not (-100 or 0 or 1) || !Filter(sector, 50) || !Filter(location))
            return Results.BadRequest(new { title = "Los filtros de actividades no son válidos." });
        return await Read(async () => Results.Ok(await dispatcher.Send(new GetDedicatedActivities(new(day, category, sector!, location!)), ct)), ct);
    }

    private static async Task<IResult> Detail(long id, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (id <= 0) return Results.BadRequest(new { title = "La ocurrencia de actividad no es válida." });
        return await Read(async () =>
        {
            var result = await dispatcher.Send(new GetDedicatedActivity(id), ct);
            return result.Data is null ? Results.NotFound() : Results.Ok(result);
        }, ct);
    }

    private static async Task<IResult> Catalogs(string? category, string? sector, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (category is not ("DOCENCIA" or "OTRO" or "TODAS") || !Filter(sector, 50))
            return Results.BadRequest(new { title = "Los filtros de catálogo no son válidos." });
        return await Read(async () => Results.Ok(await dispatcher.Send(new GetDedicatedActivityCatalogs(new(category, sector!)), ct)), ct);
    }

    private static bool Filter(string? input, int max = 20) => !string.IsNullOrWhiteSpace(input) && input.Length <= max
        && !input.Any(char.IsControl);

    internal static async Task<IResult> Read(Func<Task<IResult>> query, CancellationToken ct)
    {
        try { return await query(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return Results.Problem(statusCode: 503, title: "La consulta del catálogo de pruebas no está disponible."); }
    }
}
