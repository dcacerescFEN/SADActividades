using System.Globalization;
using System.Security.Claims;
using Application.Activities.Commands.UpdateRoomAssignment;
using Application.Activities.Queries.GetRoomAvailability;
using Application.Activities.Queries.GetRoomProgramming;
using Application.Common.Interfaces;
using Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

public sealed class RoomEndpoints : IEndpoint
{
    private static readonly string[] Policies =
    [
        Permission.EDIT_ROOM_ASSIGNMENT, Permission.EDIT_POSTGRADUATE_ROOM_ASSIGNMENT,
        Permission.EDIT_GENESIS_ROOM_ASSIGNMENT, Permission.EDIT_UNDERGRADUATE_SPACE_ROOM_ASSIGNMENT,
    ];

    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!DedicatedActivityEndpoints.ReadsEnabled(app)) return;
        var routes = app.MapGroup("/api/activities/dedicated")
            .RequireAuthorization(Permission.ACTIVITY_ACCESS, Permission.VIEW_CALENDAR)
            .WithTags("Salas de actividades");
        routes.MapGet("/rooms/availability", Availability);
        routes.MapGet("/rooms/programming", Programming);
        if (DedicatedActivityEndpoints.WritesEnabled(app))
            routes.MapPut("/occurrences/{id:long}/rooms", Assign);
    }

    private static async Task<IResult> Programming(DateOnly date, string? sector,
        IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (date == default || date == DateOnly.MaxValue || sector is { Length: > 50 } || sector?.Any(char.IsControl) == true)
            return Results.BadRequest(new { title = "La fecha o el sector no son válidos." });
        return await DedicatedActivityEndpoints.Read(async () => Results.Ok(await dispatcher.Send(
            new GetRoomProgramming(date, string.IsNullOrWhiteSpace(sector) || sector == "TODOS" ? null : sector), ct)), ct);
    }

    private static async Task<IResult> Availability(string? from, string? to, string? sector, long? occurrenceId,
        ClaimsPrincipal user, IAuthorizationService authorization, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (!TryCivilTime(from, out var start) || !TryCivilTime(to, out var end) || end <= start
            || end - start > TimeSpan.FromDays(1) || occurrenceId is <= 0
            || sector is { Length: > 50 } || sector?.Any(char.IsControl) == true)
            return Results.BadRequest(new { title = "El intervalo o los filtros de disponibilidad no son válidos." });
        var permissions = await RoomPermissions(user, authorization);
        return await DedicatedActivityEndpoints.Read(async () => Results.Ok(await dispatcher.Send(
            new GetRoomAvailability(start, end, sector, occurrenceId, permissions), ct)), ct);
    }

    private static async Task<IResult> Assign(long id, AssignRoomsPayload? payload, ClaimsPrincipal user,
        IAuthorizationService authorization, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256) return Results.Forbid();
        if (id <= 0 || payload?.RoomIds is not { Length: <= 50 } roomIds
            || !TrySelectionIds(roomIds, out var ids)
            || !DedicatedActivityWriteEndpoints.RowVersion(payload.OccurrenceRowVersion, out var version))
            return Results.BadRequest(new { title = "La selección o versión de la ocurrencia no es válida." });
        var permissions = await RoomPermissions(user, authorization);
        if (permissions.Count == 0) return Results.Forbid();

        return await DedicatedActivityEndpoints.Read(async () =>
        {
            var result = await dispatcher.Send(new UpdateRoomAssignment(id, ids, version, permissions, actor), ct);
            return result.Data!.Outcome switch
            {
                UpdateRoomAssignmentOutcome.Updated => Results.Ok(result),
                UpdateRoomAssignmentOutcome.NotFound => Results.NotFound(),
                UpdateRoomAssignmentOutcome.Forbidden => Results.Forbid(),
                UpdateRoomAssignmentOutcome.RoomUnavailable =>
                    Results.BadRequest(new { title = "La selección contiene una sala inexistente o inactiva." }),
                _ => Results.Problem(statusCode: 409,
                    title: "La disponibilidad o la ocurrencia cambió. Vuelva a cargar la selección de salas."),
            };
        }, ct);
    }

    internal static async Task<HashSet<string>> RoomPermissions(ClaimsPrincipal user, IAuthorizationService authorization)
    {
        var permissions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var policy in Policies)
            if ((await authorization.AuthorizeAsync(user, policy)).Succeeded)
                permissions.Add(policy);
        return permissions;
    }

    internal static bool TrySelectionIds(string[] values, out long[] ids)
    {
        ids = new long[values.Length];
        for (var index = 0; index < values.Length; index++)
            if (!long.TryParse(values[index], NumberStyles.None, CultureInfo.InvariantCulture, out ids[index])
                || ids[index] <= 0) return false;
        return ids.Distinct().Count() == ids.Length;
    }

    private static bool TryCivilTime(string? value, out DateTime time) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    internal sealed record AssignRoomsPayload(string[]? RoomIds, string? OccurrenceRowVersion);
}
