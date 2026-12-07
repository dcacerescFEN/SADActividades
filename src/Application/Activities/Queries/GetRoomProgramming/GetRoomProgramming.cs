using Application.Common.Interfaces;
using Application.Common.Models;
using Application.Activities.Queries.GetScheduleOptions;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetRoomProgramming;

public sealed record GetRoomProgramming(DateOnly Date, string? Sector) : IRequest<ApiResponse<RoomProgrammingDayDTO>>;

public sealed class GetRoomProgrammingHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetRoomProgramming, ApiResponse<RoomProgrammingDayDTO>>
{
    public async Task<ApiResponse<RoomProgrammingDayDTO>> Handle(GetRoomProgramming request, CancellationToken ct)
    {
        var startOfDay = request.Date.ToDateTime(TimeOnly.MinValue);
        var to = startOfDay.AddDays(1);
        var rooms = await db.Rooms.AsNoTracking()
            .Where(x => x.Active && (request.Sector == null || x.Sector == request.Sector))
            .OrderBy(x => x.Sector).ThenBy(x => x.Name).ToListAsync(ct);
        var roomIds = rooms.Select(x => x.Id).ToArray();
        var rows = await (from assignment in db.OccurrenceRooms.AsNoTracking()
                          join occurrence in db.ActivityOccurrences.AsNoTracking() on assignment.ActivityOccurrenceId equals occurrence.Id
                          join activity in db.Activities.AsNoTracking() on occurrence.ActivityId equals activity.Id
                          where roomIds.Contains(assignment.RoomId) && occurrence.DeletedAt == null
                              && occurrence.StartsAt < to && occurrence.EndsAt > startOfDay
                          orderby occurrence.StartsAt, occurrence.EndsAt, occurrence.Id
                          select new { assignment.RoomId, occurrence, activity }).ToListAsync(ct);
        var byRoom = rows.ToLookup(x => x.RoomId);
        var hours = await db.ScheduleModules.AsNoTracking().Where(x => x.Date == request.Date)
            .OrderBy(x => x.Start).ThenBy(x => x.Code).ToListAsync(ct);
        var modules = hours.Select(x => new ScheduleModuleOptionDTO(x.Code,
            x.Start.ToString("HH:mm", CultureInfo.InvariantCulture), x.End.ToString("HH:mm", CultureInfo.InvariantCulture))).ToArray();
        var programming = rooms.Select(room => new RoomProgrammingDTO(
            room.SadCode, room.Name, room.Sector, room.IsHybrid,
            [.. byRoom[room.Id].Select(row => new RoomProgrammingBlockDTO(row.occurrence.DisplayTitle(row.activity),
                row.occurrence.StartsAt, row.occurrence.EndsAt, row.occurrence.Suspended))])).ToArray();
        return responses.Success(new RoomProgrammingDayDTO(modules, programming));
    }
}
