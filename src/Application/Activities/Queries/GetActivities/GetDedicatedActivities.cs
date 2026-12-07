using System.Globalization;
using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetActivities;

/// <summary>Consulta el calendario sobre el catálogo dedicado, sin usar el SAD legado.</summary>
public sealed record GetDedicatedActivities(GetActivities Filters)
    : IRequest<ApiResponse<IReadOnlyList<DedicatedActivityRowDTO>>>;

/// <summary>Manejador de la consulta diaria contra el catálogo dedicado.</summary>
public sealed class GetDedicatedActivitiesHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetDedicatedActivities, ApiResponse<IReadOnlyList<DedicatedActivityRowDTO>>>
{
    public async Task<ApiResponse<IReadOnlyList<DedicatedActivityRowDTO>>> Handle(
        GetDedicatedActivities request, CancellationToken cancellationToken)
    {
        var filters = request.Filters;
        var from = filters.Date.ToDateTime(TimeOnly.MinValue);
        var to = filters.Date.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var occurrences = db.ActivityOccurrences.AsNoTracking()
            .Where(x => x.DeletedAt == null && x.StartsAt >= from && x.StartsAt < to);

        // La categoría desconocida nunca se presenta como docente ni como no docente.
        if (filters.Category is 0 or 1)
        {
            var teaching = filters.Category == 1;
            occurrences = occurrences.Where(x => db.Activities.Any(a => a.Id == x.ActivityId && a.IsTeaching == teaching));
        }
        if (filters.Sector != "TODOS" || filters.Location != "TODAS")
        {
            var rooms = from link in db.OccurrenceRooms.AsNoTracking()
                        join room in db.Rooms.AsNoTracking() on link.RoomId equals room.Id
                        where (filters.Sector == "TODOS" || room.Sector == filters.Sector)
                           && (filters.Location == "TODAS" || room.SadCode == filters.Location)
                        select link.ActivityOccurrenceId;
            occurrences = occurrences.Where(x => rooms.Contains(x.Id));
        }

        var data = await DedicatedActivityProjection.LoadAsync(db, occurrences, cancellationToken);
        return responses.Success<IReadOnlyList<DedicatedActivityRowDTO>>(data.Select(Row).ToArray());
    }

    /// <summary>Traduce una fila materializada al DTO público; única definición del formato.</summary>
    internal static DedicatedActivityRowDTO Row(DedicatedActivityProjection.DedicatedRow row) => new(
        row.Occurrence.Id.ToString(CultureInfo.InvariantCulture), row.Folio, row.Occurrence.DisplayTitle(row.Activity), row.Activity.Type,
        Category(row.Activity.IsTeaching), row.Course?.CourseCode, row.Course?.SectionCode,
        row.Occurrence.StartsAt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        row.Occurrence.StartsAt.ToString("HH:mm", CultureInfo.InvariantCulture),
        row.Occurrence.EndsAt.ToString("HH:mm", CultureInfo.InvariantCulture),
        row.Rooms.Length == 0 ? null : string.Join(" · ", row.Rooms),
        row.Occurrence.IsPublished(row.Activity), row.Occurrence.Suspended,
        row.Professors.Length == 0 ? null : string.Join(" · ", row.Professors), row.Occurrence.ModuleCode,
        row.Course?.PostgraduateStudentType, row.Course?.PostgraduateModality, row.Course?.PostgraduateCohort);

    internal static string Category(bool? teaching) =>
        teaching switch { true => "DOCENCIA", false => "OTRO", null => "SIN_CLASIFICAR" };
}
