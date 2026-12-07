using System.Globalization;
using System.Security.Claims;
using Application.Activities;
using Application.Activities.Commands.DeleteActivitySelection;
using Application.Activities.Queries.GetDeletionCandidates;
using Application.Common.Interfaces;
using Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

public sealed class DeleteActivitySelectionEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!DedicatedActivityEndpoints.WritesEnabled(app)) return;
        var routes = app.MapGroup("/api/activities/dedicated/bulk-deletion")
            .RequireAuthorization(Permission.ACTIVITY_ACCESS, Permission.VIEW_CALENDAR)
            .WithTags("Baja múltiple de actividades");
        routes.MapGet("", Candidates);
        routes.MapPost("", Remove);
    }

    private static async Task<IResult> Candidates(DateOnly date, TimeOnly? from, TimeOnly? to, string? course,
        ClaimsPrincipal user, IAuthorizationService authorization, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        var filter = await Filter(date, from, to, course, user, authorization);
        if (filter is null) return Invalid();
        if (!filter.AllowTeaching && !filter.AllowNonTeaching) return Results.Forbid();
        return await DedicatedActivityEndpoints.Read(async () =>
            Results.Ok(await dispatcher.Send(new GetDeletionCandidates(filter), ct)), ct);
    }

    private static async Task<IResult> Remove(DeletionPayload? body, ClaimsPrincipal user,
        IAuthorizationService authorization, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (body?.Targets is not { Length: >= 1 and <= 100 } items) return Invalid();
        var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256) return Results.Forbid();
        var filter = await Filter(body.Date, body.From, body.To, body.Course, user, authorization);
        if (filter is null) return Invalid();
        if (!filter.AllowTeaching && !filter.AllowNonTeaching) return Results.Forbid();
        var targets = new Dictionary<long, DeletionTarget>();
        foreach (var item in items)
        {
            if (item is null || !long.TryParse(item.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id <= 0 || !DedicatedActivityWriteEndpoints.RowVersion(item.ActivityRowVersion, out var activity)
                || !DedicatedActivityWriteEndpoints.RowVersion(item.OccurrenceRowVersion, out var occurrence)
                || !targets.TryAdd(id, new(id, activity, occurrence)))
                return Invalid();
        }
        return await DedicatedActivityEndpoints.Read(async () =>
        {
            var result = await dispatcher.Send(new DeleteActivitySelection(filter, [.. targets.Values], actor), ct);
            return result.Data is null
                ? Results.Problem(statusCode: 409, title: "La selección cambió. Vuelva a consultar las actividades.")
                : Results.Ok(result);
        }, ct);
    }

    private static async Task<ActivityDeletionFilter?> Filter(DateOnly date, TimeOnly? from, TimeOnly? to, string? course,
        ClaimsPrincipal user, IAuthorizationService authorization)
    {
        if (date == default || date == DateOnly.MaxValue || (from is not null && to is not null && from >= to)
            || course is { Length: > 30 } || course?.Any(char.IsControl) == true) return null;
        return new(date, from, to, string.IsNullOrWhiteSpace(course) ? null : course.Trim(),
            (await authorization.AuthorizeAsync(user, Permission.DELETE_TEACHING_ACTIVITY)).Succeeded,
            (await authorization.AuthorizeAsync(user, Permission.DELETE_NON_TEACHING_ACTIVITY)).Succeeded);
    }

    private static IResult Invalid() => Results.BadRequest(new { title = "Los filtros o selecciones de la baja no son válidos." });

    internal sealed record DeletionPayload(DateOnly Date, TimeOnly? From, TimeOnly? To, string? Course, TargetPayload?[]? Targets);
    internal sealed record TargetPayload(string? Id, string? ActivityRowVersion, string? OccurrenceRowVersion);
}
