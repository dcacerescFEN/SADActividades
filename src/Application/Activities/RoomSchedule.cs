using Application.Common.Interfaces;
using Domain.Constants;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities;

internal static class RoomSchedule
{
    public static bool CanAssign(Room room, IReadOnlySet<string> permissions) =>
        permissions.Contains(Permission.EDIT_ROOM_ASSIGNMENT)
        || (permissions.Contains(Permission.EDIT_GENESIS_ROOM_ASSIGNMENT)
            && room.Sector.Equals("GENESIS", StringComparison.OrdinalIgnoreCase))
        || (permissions.Contains(Permission.EDIT_POSTGRADUATE_ROOM_ASSIGNMENT)
            && (SameCode(room, "Lounge Antiguo") || SameCode(room, "Lounge Postgrad")))
        || (permissions.Contains(Permission.EDIT_UNDERGRADUATE_SPACE_ROOM_ASSIGNMENT)
            && (SameCode(room, "Lounge Antiguo") || SameCode(room, "SalaEstudios")));

    public static IQueryable<long> OccupiedRoomIds(ISadActivitiesContext db, DateTime start, DateTime end,
        long? exceptOccurrence = null) =>
        from link in db.OccurrenceRooms.AsNoTracking()
        join occurrence in db.ActivityOccurrences.AsNoTracking() on link.ActivityOccurrenceId equals occurrence.Id
        where occurrence.Id != exceptOccurrence && occurrence.DeletedAt == null
            && occurrence.StartsAt < end && occurrence.EndsAt > start
        select link.RoomId;

    private static bool SameCode(Room room, string code) =>
        room.SadCode.Equals(code, StringComparison.OrdinalIgnoreCase);
}
