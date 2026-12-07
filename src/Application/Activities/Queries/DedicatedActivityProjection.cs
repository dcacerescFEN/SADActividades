using Application.Common.Interfaces;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Queries;

/// <summary>Proyección compartida por las consultas dedicadas; permanece en el módulo propietario.</summary>
internal static class DedicatedActivityProjection
{
    /// <summary>
    /// Materializa las ocurrencias indicadas con su actividad, curso y folio legado.
    /// Los catálogos se resuelven con consultas acotadas para evitar uniones no traducibles.
    /// </summary>
    internal static async Task<List<DedicatedRow>> LoadAsync(ISadActivitiesContext db,
        IQueryable<ActivityOccurrence> occurrences, CancellationToken cancellationToken)
    {
        var pairs = await (from occurrence in occurrences
                           join activity in db.Activities.AsNoTracking() on occurrence.ActivityId equals activity.Id
                           orderby occurrence.StartsAt, occurrence.EndsAt, occurrence.Id
                           select new { occurrence, activity }).ToListAsync(cancellationToken);
        if (pairs.Count == 0) return [];

        var courseIds = pairs.Where(x => x.activity.CourseSectionId != null)
            .Select(x => x.activity.CourseSectionId!.Value).Distinct().ToArray();
        var courses = await db.CourseSections.AsNoTracking().Where(x => courseIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var occurrenceIds = pairs.Select(x => x.occurrence.Id).ToArray();
        var activityIds = pairs.Select(x => x.activity.Id).Distinct().ToArray();
        var professorNames = (await (from link in db.ActivityProfessors.AsNoTracking()
                                    join professor in db.Professors.AsNoTracking() on link.ProfessorId equals professor.Id
                                    where activityIds.Contains(link.ActivityId)
                                    orderby professor.Name, professor.SadCode
                                    select new { link.ActivityId, professor.Name }).ToListAsync(cancellationToken))
            .ToLookup(x => x.ActivityId, x => x.Name);
        var folios = await db.LegacyActivityMaps.AsNoTracking()
            .Where(x => occurrenceIds.Contains(x.ActivityOccurrenceId))
            .ToDictionaryAsync(x => x.ActivityOccurrenceId, x => x.SadActivityId, cancellationToken);
        var roomLabels = await (from link in db.OccurrenceRooms.AsNoTracking()
                                join room in db.Rooms.AsNoTracking() on link.RoomId equals room.Id
                                where occurrenceIds.Contains(link.ActivityOccurrenceId)
                                orderby room.Name, room.SadCode
                                select new { link.ActivityOccurrenceId, room.Name })
            .ToListAsync(cancellationToken);

        return pairs.Select(x => new DedicatedRow(x.occurrence, x.activity,
            x.activity.CourseSectionId is long id && courses.TryGetValue(id, out var course) ? course : null,
            folios.GetValueOrDefault(x.occurrence.Id),
            roomLabels.Where(room => room.ActivityOccurrenceId == x.occurrence.Id)
                .Select(room => room.Name).ToArray(), professorNames[x.activity.Id].ToArray())).ToList();
    }

    internal sealed record DedicatedRow(ActivityOccurrence Occurrence, Activity Activity, CourseSection? Course,
        long? Folio, string[] Rooms, string[] Professors);
}
