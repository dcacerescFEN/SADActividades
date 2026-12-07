using Application.Activities.Queries.GetAcademicOptions;
using Application.Activities.Queries.GetScheduleOptions;
using Application.Common.Interfaces;
using Domain.Constants;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

public sealed class AcademicOptionsEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!DedicatedActivityEndpoints.ReadsEnabled(app)) return;
        var group = app.MapGroup("/api/activities/dedicated/academic-options")
            .RequireAuthorization(Permission.ACTIVITY_ACCESS, Permission.VIEW_CALENDAR)
            .WithTags("Catálogos de actividades");
        group.MapGet("/courses", (string? search, IRequestDispatcher dispatcher, CancellationToken ct) =>
            Get(false, search, dispatcher, ct));
        group.MapGet("/professors", (string? search, IRequestDispatcher dispatcher, CancellationToken ct) =>
            Get(true, search, dispatcher, ct));
        group.MapGet("/schedule", Schedule);
    }

    private static async Task<IResult> Get(bool professors, string? search, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (search is { Length: > 100 } || search?.Any(char.IsControl) == true)
            return Results.BadRequest(new { title = "El texto de búsqueda del catálogo no es válido." });
        return await DedicatedActivityEndpoints.Read(async () =>
            Results.Ok(await dispatcher.Send(new GetAcademicOptions(professors, search?.Trim() ?? ""), ct)), ct);
    }

    private static async Task<IResult> Schedule(DateOnly date, string? search, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (date == default || search is { Length: > 100 } || search?.Any(char.IsControl) == true)
            return Results.BadRequest(new { title = "La fecha o el texto de búsqueda no son válidos." });
        return await DedicatedActivityEndpoints.Read(async () =>
            Results.Ok(await dispatcher.Send(new GetScheduleOptions(date, search?.Trim() ?? ""), ct)), ct);
    }
}
