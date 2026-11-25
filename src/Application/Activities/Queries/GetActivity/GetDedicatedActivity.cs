using Application.Activities.Queries.GetActivities;
using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetActivity;

/// <summary>Detalle de una ocurrencia del catálogo dedicado.</summary>
public sealed record GetDedicatedActivity(long OccurrenceId) : IRequest<ApiResponse<DedicatedActivityDetailDTO?>>;

/// <summary>Manejador del detalle dedicado por identidad de ocurrencia.</summary>
public sealed class GetDedicatedActivityHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetDedicatedActivity, ApiResponse<DedicatedActivityDetailDTO?>>
{
    public async Task<ApiResponse<DedicatedActivityDetailDTO?>> Handle(
        GetDedicatedActivity request, CancellationToken cancellationToken)
    {
        var occurrences = db.ActivityOccurrences.AsNoTracking()
            .Where(x => x.Id == request.OccurrenceId && x.DeletedAt == null);
        var row = (await DedicatedActivityProjection.LoadAsync(db, occurrences, cancellationToken)).SingleOrDefault();
        return responses.Success<DedicatedActivityDetailDTO?>(row is null
            ? null
            : new(GetDedicatedActivitiesHandler.Row(row), row.Activity.Description, row.Course?.Period));
    }
}
