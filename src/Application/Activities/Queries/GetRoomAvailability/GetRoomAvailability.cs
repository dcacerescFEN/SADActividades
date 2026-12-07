using System.Globalization;
using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries.GetRoomAvailability;

public sealed record GetRoomAvailability(DateTime From, DateTime To, string? Sector, long? OccurrenceId,
    IReadOnlySet<string> Permissions) : IRequest<ApiResponse<IReadOnlyList<RoomAvailabilityDTO>>>;

public sealed class GetRoomAvailabilityHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<GetRoomAvailability, ApiResponse<IReadOnlyList<RoomAvailabilityDTO>>>
{
    public async Task<ApiResponse<IReadOnlyList<RoomAvailabilityDTO>>> Handle(GetRoomAvailability request, CancellationToken ct)
    {
        var occupied = await RoomSchedule.OccupiedRoomIds(db, request.From, request.To, request.OccurrenceId)
            .Distinct().ToListAsync(ct);
        var assigned = await db.OccurrenceRooms.AsNoTracking().Where(x => x.ActivityOccurrenceId == request.OccurrenceId)
            .Select(x => x.RoomId).ToListAsync(ct);
        var rooms = await db.Rooms.AsNoTracking().Where(x => (x.Active || assigned.Contains(x.Id))
                && (request.Sector == null || x.Sector == request.Sector || assigned.Contains(x.Id)))
            .OrderBy(x => x.Sector).ThenBy(x => x.Name).ThenBy(x => x.SadCode).ToListAsync(ct);

        return responses.Success<IReadOnlyList<RoomAvailabilityDTO>>([.. rooms.Select(room => new RoomAvailabilityDTO(
            room.Id.ToString(CultureInfo.InvariantCulture), room.SadCode, room.Name, room.Sector, room.IsHybrid,
            room.Active, !occupied.Contains(room.Id), assigned.Contains(room.Id), RoomSchedule.CanAssign(room, request.Permissions)))]);
    }
}
