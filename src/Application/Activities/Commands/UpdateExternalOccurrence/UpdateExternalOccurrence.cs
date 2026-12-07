using System.Globalization;
using System.Text.Json;
using Application.Common.Interfaces;
using Application.Common.Models;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.UpdateExternalOccurrence;

public sealed record ExternalOccurrenceData(string Type, string Title, string? Description, bool Published,
    DateTime From, DateTime To, string? Period, string? Course, string? Section, IReadOnlyList<string> Rooms);

public sealed record UpdateExternalOccurrence(string Source, string Key, long Revision, string Actor, ExternalOccurrenceData? Data)
    : IRequest<ApiResponse<ExternalOccurrenceResult>>;

public enum ExternalOccurrenceOutcome { Applied, AlreadyProcessed, UnresolvedReference, RoomConflict }

public sealed record ExternalOccurrenceResult(ExternalOccurrenceOutcome Outcome, string? OccurrenceId);

public sealed class UpdateExternalOccurrenceHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<UpdateExternalOccurrence, ApiResponse<ExternalOccurrenceResult>>
{
    public async Task<ApiResponse<ExternalOccurrenceResult>> Handle(UpdateExternalOccurrence request, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);
        await db.LockRoomScheduleAsync(ct);
        var identity = await db.ExternalActivityOccurrences.FindAsync([request.Source, request.Key], ct);
        if (identity is not null && identity.Revision >= request.Revision)
            return Result(ExternalOccurrenceOutcome.AlreadyProcessed, identity.OccurrenceId);

        if (identity is null)
        {
            identity = new ExternalActivityOccurrence { Source = request.Source, ExternalKey = request.Key };
            db.ExternalActivityOccurrences.Add(identity);
        }

        var occurrence = identity.OccurrenceId is long id ? await db.ActivityOccurrences.FindAsync([id], ct) : null;
        identity.Revision = request.Revision;
        if (request.Data is null)
        {
            if (occurrence is not null && occurrence.DeletedAt is null)
            {
                var teaching = await db.Activities.Where(x => x.Id == occurrence.ActivityId)
                    .Select(x => x.IsTeaching).SingleAsync(ct) == true;
                ActivityDeletion.Record(db, occurrence, teaching, request.Actor, DateTimeOffset.UtcNow);
            }
        }
        else
        {
            var data = request.Data;
            var teaching = request.Source == "courses";
            long? course = null;
            if (teaching)
            {
                course = await db.CourseSections.Where(x => x.Active && x.Period == data.Period
                        && x.CourseCode == data.Course && x.SectionCode == data.Section)
                    .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
                if (course is null) return Result(ExternalOccurrenceOutcome.UnresolvedReference, occurrence?.Id);
            }

            var rooms = await db.Rooms.Where(x => x.Active && data.Rooms.Contains(x.SadCode)).Select(x => x.Id).ToListAsync(ct);
            if (rooms.Count != data.Rooms.Count) return Result(ExternalOccurrenceOutcome.UnresolvedReference, occurrence?.Id);
            if (await RoomSchedule.OccupiedRoomIds(db, data.From, data.To, occurrence?.Id)
                .AnyAsync(room => rooms.Contains(room), ct))
                return Result(ExternalOccurrenceOutcome.RoomConflict, occurrence?.Id);

            var activity = occurrence is null
                ? new Activity { Type = data.Type, Title = data.Title, IsTeaching = teaching }
                : (await db.Activities.FindAsync([occurrence.ActivityId], ct))!;
            if (occurrence is null)
            {
                db.Activities.Add(activity);
                await db.SaveChangesAsync(ct);
                occurrence = new ActivityOccurrence { ActivityId = activity.Id };
                db.ActivityOccurrences.Add(occurrence);
            }
            activity.Type = data.Type;
            activity.CourseSectionId = course;
            activity.NeedsProfessorAssignment = teaching
                && !await db.ActivityProfessors.AnyAsync(x => x.ActivityId == activity.Id, ct);
            occurrence.Title = data.Title;
            occurrence.Description = data.Description;
            occurrence.Published = data.Published;
            occurrence.StartsAt = data.From;
            occurrence.EndsAt = data.To;
            occurrence.DeletedAt = null;
            await db.SaveChangesAsync(ct);

            identity.OccurrenceId = occurrence.Id;
            var current = await db.OccurrenceRooms.Where(x => x.ActivityOccurrenceId == occurrence.Id).ToListAsync(ct);
            var currentIds = current.Select(x => x.RoomId).ToHashSet();
            db.OccurrenceRooms.RemoveRange(current.Where(x => !rooms.Contains(x.RoomId)));
            db.OccurrenceRooms.AddRange(rooms.Where(room => !currentIds.Contains(room))
                .Select(room => new OccurrenceRoom { ActivityOccurrenceId = occurrence.Id, RoomId = room }));
            db.MarkOccurrenceChanged(occurrence);
            db.ActivityAudits.Add(new ActivityAudit
            {
                ActivityId = activity.Id,
                ActivityOccurrenceId = occurrence.Id,
                Actor = request.Actor,
                Action = "integracion_horario",
                RecordedAt = DateTimeOffset.UtcNow,
                Payload = JsonSerializer.Serialize(new { request.Source, request.Key, request.Revision }),
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result(ExternalOccurrenceOutcome.Applied, identity.OccurrenceId);
    }

    private ApiResponse<ExternalOccurrenceResult> Result(ExternalOccurrenceOutcome outcome, long? occurrenceId) =>
        responses.Success(new ExternalOccurrenceResult(outcome, occurrenceId?.ToString(CultureInfo.InvariantCulture)));
}
