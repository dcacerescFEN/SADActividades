using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetActivityCatalogs;

/// <summary>Catálogos de filtros leídos del catálogo dedicado.</summary>
public sealed record GetDedicatedActivityCatalogs(GetActivityCatalogs Filters)
    : IRequest<ApiResponse<ActivityCatalogsDTO>>;

/// <summary>Manejador de catálogos del catálogo dedicado.</summary>
public sealed class GetDedicatedActivityCatalogsHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetDedicatedActivityCatalogs, ApiResponse<ActivityCatalogsDTO>>
{
    public async Task<ApiResponse<ActivityCatalogsDTO>> Handle(
        GetDedicatedActivityCatalogs request, CancellationToken cancellationToken)
    {
        var filters = request.Filters;
        var activities = db.Activities.AsNoTracking()
            .Where(activity => db.ActivityOccurrences.Any(x => x.ActivityId == activity.Id && x.DeletedAt == null));
        if (filters.Category != "TODAS")
        {
            var teaching = filters.Category == "DOCENCIA";
            activities = activities.Where(x => x.IsTeaching == teaching);
        }
        var types = await activities.Select(x => x.Type).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);

        var activeRooms = db.Rooms.AsNoTracking().Where(x => x.Active);
        var sectors = await activeRooms.Select(x => x.Sector).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);
        if (filters.Sector != "TODOS") activeRooms = activeRooms.Where(x => x.Sector == filters.Sector);
        var rooms = await activeRooms.OrderBy(x => x.Name).ThenBy(x => x.SadCode)
            .Select(x => new CatalogOptionDTO(x.SadCode, x.Name)).ToListAsync(cancellationToken);

        return responses.Success(new ActivityCatalogsDTO(
            [new("1", "Docentes"), new("0", "No docentes"), new("-100", "Todas")],
            types.Select(x => new CatalogOptionDTO(x, x)).ToArray(),
            [new("TODOS", "Todos"), .. sectors.Select(x => new CatalogOptionDTO(x, x))],
            [new("TODAS", "Todas"), .. rooms]));
    }
}
