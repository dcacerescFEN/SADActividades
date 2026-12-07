using System.Globalization;
using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetScheduleOptions;

public sealed record GetScheduleOptions(DateOnly Date, string Search) : IRequest<ApiResponse<ScheduleOptionsDTO>>;

public sealed class GetScheduleOptionsHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetScheduleOptions, ApiResponse<ScheduleOptionsDTO>>
{
    public async Task<ApiResponse<ScheduleOptionsDTO>> Handle(GetScheduleOptions request, CancellationToken ct)
    {
        var modules = await db.ScheduleModules.AsNoTracking().Where(x => x.Date == request.Date)
            .OrderBy(x => x.Start).ThenBy(x => x.Code).ToListAsync(ct);
        var users = await db.LoanUsers.AsNoTracking().Where(x => x.Active
                && (x.Username.Contains(request.Search) || x.Name.Contains(request.Search)))
            .OrderBy(x => x.Name).ThenBy(x => x.Username).Take(40)
            .Select(x => new LoanUserOptionDTO(x.Username, x.Name)).ToListAsync(ct);
        return responses.Success(new ScheduleOptionsDTO([.. modules.Select(x => new ScheduleModuleOptionDTO(x.Code,
            x.Start.ToString("HH:mm", CultureInfo.InvariantCulture), x.End.ToString("HH:mm", CultureInfo.InvariantCulture)))], users));
    }
}
