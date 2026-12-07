using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetActivityAudit;

public sealed record GetActivityAudit(long? OccurrenceId, long? LegacyFolio, long? BeforeId)
    : IRequest<ApiResponse<IReadOnlyList<ActivityAuditDTO>?>>;

public sealed class GetActivityAuditHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetActivityAudit, ApiResponse<IReadOnlyList<ActivityAuditDTO>?>>
{
    public async Task<ApiResponse<IReadOnlyList<ActivityAuditDTO>?>> Handle(GetActivityAudit request, CancellationToken ct)
    {
        var id = request.OccurrenceId ?? await db.LegacyActivityMaps.AsNoTracking()
            .Where(x => x.SadActivityId == request.LegacyFolio)
            .Select(x => (long?)x.ActivityOccurrenceId).SingleOrDefaultAsync(ct);
        var activityId = id is null ? null : await db.ActivityOccurrences.Where(x => x.Id == id)
            .Select(x => (long?)x.ActivityId).SingleOrDefaultAsync(ct);
        if (activityId is null)
            return responses.Success<IReadOnlyList<ActivityAuditDTO>?>(null);

        var audit = await db.ActivityAudits.AsNoTracking()
            .Where(x => (x.ActivityOccurrenceId == id || (x.ActivityId == activityId && x.Action == "alta"))
                && (request.BeforeId == null || x.Id < request.BeforeId))
            .OrderByDescending(x => x.Id).Take(50)
            .Select(x => new ActivityAuditDTO(x.Id.ToString(), x.Action, x.Actor, x.RecordedAt, x.Payload))
            .ToListAsync(ct);
        return responses.Success<IReadOnlyList<ActivityAuditDTO>?>(audit);
    }
}
