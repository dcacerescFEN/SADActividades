using System.Security.Claims;
using Application.Activities.Commands.UpdateExternalOccurrence;
using Application.Common.Interfaces;
using Domain.Constants;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

public sealed class ExternalOccurrenceEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!DedicatedActivityEndpoints.PilotEnabled(app) || !DedicatedActivityEndpoints.WritesEnabled(app)) return;
        app.MapPut("/api/activities/dedicated/integrations/{source}", Update)
            .RequireAuthorization(Permission.ACTIVITY_ACCESS, Permission.EDIT_INTEGRATED_SCHEDULE)
            .WithTags("Integraciones de actividades");
    }

    private static async Task<IResult> Update(string source, ExternalPayload? body, ClaimsPrincipal user,
        IConfiguration configuration, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (source is not ("courses" or "reservations")) return Results.NotFound();
        var client = configuration[$"Activities:IntegrationClients:{source}"];
        if (string.IsNullOrWhiteSpace(client) || client.Length > 245
            || !string.Equals(client, user.FindFirstValue("azp"), StringComparison.Ordinal))
            return Results.Forbid();
        if (body?.Key is not { Length: >= 1 and <= 150 } key || !ValidKey(key) || body.Revision <= 0
            || body.Cancelled == (body.Data is not null) || (body.Data is { } data && !Valid(data, source)))
            return Results.BadRequest(new { title = "La ocupación integrada no es válida." });

        return await DedicatedActivityEndpoints.Read(async () =>
        {
            var result = await dispatcher.Send(new UpdateExternalOccurrence(source, key, body.Revision,
                $"servicio:{client}", body.Data), ct);
            return result.Data!.Outcome switch
            {
                ExternalOccurrenceOutcome.UnresolvedReference =>
                    Results.BadRequest(new { title = "El curso o una sala no se encuentran en el catálogo dedicado." }),
                ExternalOccurrenceOutcome.RoomConflict => Results.Problem(statusCode: 409, title: "La sala está ocupada."),
                _ => Results.Ok(result),
            };
        }, ct);
    }

    private static bool Valid(ExternalOccurrenceData data, string source) =>
        data.Type is { Length: >= 1 and <= 30 } && !string.IsNullOrWhiteSpace(data.Type)
        && data.Title is { Length: >= 1 and <= 200 } && !string.IsNullOrWhiteSpace(data.Title)
        && data.Description is null or { Length: <= 1000 }
        && data.From.Kind == DateTimeKind.Unspecified && data.To.Kind == DateTimeKind.Unspecified
        && data.From != default && data.To > data.From
        && (source == "reservations" || (data.Period is { Length: >= 1 and <= 20 }
            && data.Course is { Length: >= 1 and <= 30 } && data.Section is { Length: >= 1 and <= 2 }))
        && data.Rooms is { Count: <= 50 } && data.Rooms.All(room => room is { Length: >= 1 and <= 15 }
            && !string.IsNullOrWhiteSpace(room) && !room.Any(char.IsControl))
        && data.Rooms.Distinct(StringComparer.OrdinalIgnoreCase).Count() == data.Rooms.Count;

    private static bool ValidKey(string key) => key.All(character => char.IsAsciiLetterOrDigit(character)
        || character is '-' or '_' or ':' or '.');

    internal sealed record ExternalPayload(string? Key, long Revision, bool Cancelled, ExternalOccurrenceData? Data);
}
