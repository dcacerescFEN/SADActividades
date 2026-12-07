using System.Text.Json;
using Application.Common.Interfaces;
using Application.Common.Models;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.UpdateRoomAssignment;

public sealed record UpdateRoomAssignment(long OccurrenceId, IReadOnlyList<long> RoomIds, byte[] OccurrenceRowVersion,
    IReadOnlySet<string> Permissions, string Actor) : IRequest<ApiResponse<UpdateRoomAssignmentResult>>;

public enum UpdateRoomAssignmentOutcome { Updated, NotFound, RoomUnavailable, Forbidden, Conflict }

public sealed record UpdateRoomAssignmentResult(UpdateRoomAssignmentOutcome Outcome, string? OccurrenceRowVersion = null);

public sealed class UpdateRoomAssignmentHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<UpdateRoomAssignment, ApiResponse<UpdateRoomAssignmentResult>>
{
    public async Task<ApiResponse<UpdateRoomAssignmentResult>> Handle(UpdateRoomAssignment request, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);
        await db.LockRoomScheduleAsync(ct);
        var occurrence = await db.ActivityOccurrences.SingleOrDefaultAsync(
            x => x.Id == request.OccurrenceId && x.DeletedAt == null, ct);
        if (occurrence is null) return Result(UpdateRoomAssignmentOutcome.NotFound);
        if (!occurrence.RowVersion.SequenceEqual(request.OccurrenceRowVersion))
            return Result(UpdateRoomAssignmentOutcome.Conflict);

        var requested = request.RoomIds.ToHashSet();
        var current = await db.OccurrenceRooms.Where(x => x.ActivityOccurrenceId == occurrence.Id).ToListAsync(ct);
        var existing = current.Select(x => x.RoomId).ToHashSet();
        var added = requested.Except(existing).ToArray();
        var removed = existing.Except(requested).ToArray();
        var touched = added.Concat(removed).ToArray();
        var rooms = await db.Rooms.Where(x => touched.Contains(x.Id)).ToListAsync(ct);
        if (rooms.Count != touched.Length || rooms.Any(x => !x.Active && added.Contains(x.Id)))
            return Result(UpdateRoomAssignmentOutcome.RoomUnavailable);
        if (rooms.Any(x => !RoomSchedule.CanAssign(x, request.Permissions)))
            return Result(UpdateRoomAssignmentOutcome.Forbidden);
        if (touched.Length == 0) return Result(UpdateRoomAssignmentOutcome.Updated, occurrence);

        if (await RoomSchedule.OccupiedRoomIds(db, occurrence.StartsAt, occurrence.EndsAt, occurrence.Id)
            .AnyAsync(id => added.Contains(id), ct))
            return Result(UpdateRoomAssignmentOutcome.Conflict);

        db.OccurrenceRooms.RemoveRange(current.Where(x => removed.Contains(x.RoomId)));
        db.OccurrenceRooms.AddRange(added.Select(id => new OccurrenceRoom
        {
            ActivityOccurrenceId = occurrence.Id, RoomId = id,
        }));
        db.MarkOccurrenceChanged(occurrence);
        var title = occurrence.Title ?? await db.Activities.Where(x => x.Id == occurrence.ActivityId)
            .Select(x => x.Title).SingleAsync(ct);
        ActivityNotifications.Enqueue(db, occurrence, title, rooms.Select(x => x.SadCode), "asignacion_salas",
            cancelBloomberg: rooms.Any(x => added.Contains(x.Id) && x.SadCode.Equals("BLOOMBERG", StringComparison.OrdinalIgnoreCase)));
        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = occurrence.ActivityId,
            ActivityOccurrenceId = occurrence.Id,
            RecordedAt = DateTimeOffset.UtcNow,
            Actor = request.Actor,
            Action = "asignacion_salas",
            Payload = JsonSerializer.Serialize(new { added, removed }),
        });

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Result(UpdateRoomAssignmentOutcome.Conflict); }
        await transaction.CommitAsync(ct);
        return Result(UpdateRoomAssignmentOutcome.Updated, occurrence);
    }

    private ApiResponse<UpdateRoomAssignmentResult> Result(UpdateRoomAssignmentOutcome outcome, ActivityOccurrence? occurrence = null) =>
        responses.Success(new UpdateRoomAssignmentResult(outcome,
            occurrence is null ? null : Convert.ToBase64String(occurrence.RowVersion)));
}
