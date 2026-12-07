using System.Globalization;
using Application.Common.Interfaces;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities;

public sealed record ActivityDeletionFilter(DateOnly Date, TimeOnly? From, TimeOnly? To, string? CourseCode,
    bool AllowTeaching, bool AllowNonTeaching);

internal static class ActivityDeletion
{
    public static IQueryable<ActivityOccurrence> Filter(ISadActivitiesContext db, ActivityDeletionFilter filter)
    {
        var day = filter.Date.ToDateTime(TimeOnly.MinValue);
        var start = filter.Date.ToDateTime(filter.From ?? TimeOnly.MinValue);
        var end = filter.To is TimeOnly to ? filter.Date.ToDateTime(to) : day.AddDays(1);
        return from occurrence in db.ActivityOccurrences
               join activity in db.Activities.AsNoTracking() on occurrence.ActivityId equals activity.Id
               where occurrence.DeletedAt == null && occurrence.StartsAt >= day
                   && occurrence.StartsAt < end && occurrence.EndsAt > start
                   && ((filter.AllowTeaching && activity.IsTeaching == true)
                       || (filter.AllowNonTeaching && activity.IsTeaching == false))
                   && (filter.CourseCode == null || db.CourseSections.Any(course =>
                       course.Id == activity.CourseSectionId && course.CourseCode == filter.CourseCode))
               select occurrence;
    }

    public static void Record(ISadActivitiesContext db, ActivityOccurrence occurrence, bool isTeaching,
        string actor, DateTimeOffset deletedAt)
    {
        occurrence.DeletedAt = deletedAt;
        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = occurrence.ActivityId,
            ActivityOccurrenceId = occurrence.Id,
            Actor = actor,
            Action = "baja",
            RecordedAt = deletedAt,
            Payload = $"{{\"teaching\":{isTeaching.ToString().ToLowerInvariant()},"
                + $"\"deletedAt\":\"{deletedAt.ToString("O", CultureInfo.InvariantCulture)}\"}}",
        });
    }
}
