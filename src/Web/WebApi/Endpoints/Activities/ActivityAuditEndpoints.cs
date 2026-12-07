using Application.Activities.Queries.GetActivityAudit;
using Application.Common.Interfaces;
using Domain.Constants;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

public sealed class ActivityAuditEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!DedicatedActivityEndpoints.ReadsEnabled(app)) return;
        var audit = app.MapGroup("/api/activities/dedicated")
            .RequireAuthorization(Permission.ACTIVITY_ACCESS, Permission.VIEW_AUDIT)
            .WithTags("Auditoría de actividades");
        audit.MapGet("/occurrences/{id:long}/audit",
            (long id, long? beforeId, IRequestDispatcher dispatcher, CancellationToken ct) =>
                Read(new GetActivityAudit(id, null, beforeId), dispatcher, ct));
        audit.MapGet("/legacy-folios/{folio:long}/audit",
            (long folio, long? beforeId, IRequestDispatcher dispatcher, CancellationToken ct) =>
                Read(new GetActivityAudit(null, folio, beforeId), dispatcher, ct));
    }

    private static async Task<IResult> Read(GetActivityAudit query, IRequestDispatcher dispatcher, CancellationToken ct)
    {
        if (query.OccurrenceId is <= 0 || query.LegacyFolio is <= 0 || query.BeforeId is <= 0)
            return Results.BadRequest(new { title = "El folio o el identificador de auditoría no es válido." });
        return await DedicatedActivityEndpoints.Read(async () =>
        {
            var result = await dispatcher.Send(query, ct);
            return result.Data is null ? Results.NotFound() : Results.Ok(result);
        }, ct);
    }
}
