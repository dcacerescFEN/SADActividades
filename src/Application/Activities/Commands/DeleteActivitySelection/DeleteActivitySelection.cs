using Application.Common.Interfaces;
using Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.DeleteActivitySelection;

public sealed record DeleteActivitySelection(ActivityDeletionFilter Filter, IReadOnlyList<DeletionTarget> Targets, string Actor)
    : IRequest<ApiResponse<int?>>;

public sealed record DeletionTarget(long Id, byte[] ActivityVersion, byte[] OccurrenceVersion);

public sealed class DeleteActivitySelectionHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<DeleteActivitySelection, ApiResponse<int?>>
{
    public async Task<ApiResponse<int?>> Handle(DeleteActivitySelection request, CancellationToken ct)
    {
        await using var transaction = await db.BeginTransactionAsync(ct);
        await db.LockRoomScheduleAsync(ct);
        var targets = request.Targets.ToDictionary(x => x.Id);
        var ids = targets.Keys.ToArray();
        var rows = await (from occurrence in ActivityDeletion.Filter(db, request.Filter)
                          join activity in db.Activities.AsNoTracking() on occurrence.ActivityId equals activity.Id
                          where ids.Contains(occurrence.Id)
                          select new { Occurrence = occurrence, Activity = activity }).ToListAsync(ct);
        if (rows.Count != targets.Count || rows.Any(row =>
                !row.Occurrence.RowVersion.SequenceEqual(targets[row.Occurrence.Id].OccurrenceVersion)
                || !row.Activity.RowVersion.SequenceEqual(targets[row.Occurrence.Id].ActivityVersion)))
            return responses.Success<int?>(null);

        var now = DateTimeOffset.UtcNow;
        foreach (var row in rows)
        {
            ActivityDeletion.Record(db, row.Occurrence, row.Activity.IsTeaching == true, request.Actor, now);
            ActivityNotifications.Enqueue(db, row.Occurrence, row.Occurrence.DisplayTitle(row.Activity),
                await ActivityNotifications.RoomsAsync(db, row.Occurrence.Id, ct), "baja", cancelBloomberg: false);
        }

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            return responses.Success<int?>(null);
        }
        await transaction.CommitAsync(ct);
        return responses.Success<int?>(rows.Count);
    }
}
