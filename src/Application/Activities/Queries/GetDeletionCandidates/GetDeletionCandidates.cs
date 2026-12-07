using Application.Activities.Queries.GetActivity;
using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetDeletionCandidates;

public sealed record GetDeletionCandidates(ActivityDeletionFilter Filter)
    : IRequest<ApiResponse<IReadOnlyList<DedicatedActivityDetailDTO>>>;

public sealed class GetDeletionCandidatesHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetDeletionCandidates, ApiResponse<IReadOnlyList<DedicatedActivityDetailDTO>>>
{
    public async Task<ApiResponse<IReadOnlyList<DedicatedActivityDetailDTO>>> Handle(GetDeletionCandidates request,
        CancellationToken ct)
    {
        var occurrences = ActivityDeletion.Filter(db, request.Filter).AsNoTracking()
            .OrderBy(x => x.StartsAt).ThenBy(x => x.Id).Take(100);
        var rows = await DedicatedActivityProjection.LoadAsync(db, occurrences, ct);
        return responses.Success<IReadOnlyList<DedicatedActivityDetailDTO>>([.. rows.Select(DedicatedActivityDetailDTO.From)]);
    }
}
