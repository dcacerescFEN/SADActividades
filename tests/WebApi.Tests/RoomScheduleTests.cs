using Application.Activities.Commands.CreateActivity;
using Application.Activities.Commands.UpdateExternalOccurrence;
using Application.Activities.Commands.DeleteActivitySelection;
using Application.Activities.Commands.UpdateRoomAssignment;
using Application.Common.Services;
using Domain.Constants;
using Domain.Entities.SADActividades;
using Infrastructure.Data.Import;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace WebApi.Tests;

public sealed class RoomScheduleTests
{
    private static readonly HashSet<string> Permissions = [Permission.EDIT_ROOM_ASSIGNMENT];
    private static readonly DateOnly Day = new(2026, 12, 10);

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Concurrent_assignments_to_the_same_room_and_interval_have_a_single_winner()
    {
        var (connection, room) = await DatabaseAsync();
        await using var seed = LegacyTrialImporter.Open(connection);
        var first = await CreateAsync(seed, Day);
        var second = await CreateAsync(seed, Day);
        var targets = await seed.ActivityOccurrences.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();

        async Task<UpdateRoomAssignmentOutcome> Assign(ActivityOccurrence target)
        {
            await using var db = LegacyTrialImporter.Open(connection);
            var response = await new UpdateRoomAssignmentHandler(db, new ApiResponseService()).Handle(
                new(target.Id, [room], target.RowVersion, Permissions, "prueba"), default);
            return response.Data!.Outcome;
        }

        Assert.Equal(CreateActivityOutcome.Created, first.Outcome);
        Assert.Equal(CreateActivityOutcome.Created, second.Outcome);
        var outcomes = await Task.WhenAll(targets.Select(Assign));
        Assert.Contains(UpdateRoomAssignmentOutcome.Updated, outcomes);
        Assert.Contains(UpdateRoomAssignmentOutcome.Conflict, outcomes);
        Assert.Equal(1, await seed.OccurrenceRooms.CountAsync());
        Assert.Equal(1, await seed.ActivityAudits.CountAsync(x => x.Action == "asignacion_salas"));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Conflict_on_the_second_week_leaves_no_partial_series()
    {
        var (connection, room) = await DatabaseAsync();
        await using var db = LegacyTrialImporter.Open(connection);
        var selection = new CreateActivityRoomSelection([room], Permissions);
        var reserved = await CreateAsync(db, Day.AddDays(7), selection);
        var series = await CreateAsync(db, Day, selection, Day.AddDays(14));

        Assert.Equal(CreateActivityOutcome.Created, reserved.Outcome);
        Assert.Equal(CreateActivityOutcome.RoomConflict, series.Outcome);
        Assert.Equal(1, await db.ActivityOccurrences.CountAsync());
        Assert.Equal(1, await db.OccurrenceRooms.CountAsync());
        Assert.Equal(1, await db.ActivityAudits.CountAsync());
        Assert.Equal(new[] { "bloomberg", "mail" }, await db.NotificationOutbox.OrderBy(x => x.Kind).Select(x => x.Kind).ToArrayAsync());
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task External_revisions_are_idempotent_and_a_cancellation_releases_the_slot()
    {
        var (connection, _) = await DatabaseAsync();
        var date = Day.ToDateTime(new(9, 0));
        var reservation = new ExternalOccurrenceData("OTRO", "Reserva piloto", null, true,
            date, date.AddHours(1), null, null, null, ["BLOOMBERG"]);
        async Task<ExternalOccurrenceResult> Send(long revision, ExternalOccurrenceData? value)
        {
            await using var db = LegacyTrialImporter.Open(connection);
            return (await new UpdateExternalOccurrenceHandler(db, new ApiResponseService()).Handle(
                new("reservations", "r:1", revision, "cliente-prueba", value), default)).Data!;
        }
        var first = await Send(1, reservation);
        var repeated = await Send(1, reservation);
        var cancelled = await Send(2, null);
        var delayed = await Send(1, reservation);
        Assert.Equal(ExternalOccurrenceOutcome.Applied, first.Outcome);
        Assert.Equal(ExternalOccurrenceOutcome.AlreadyProcessed, repeated.Outcome);
        Assert.Equal(ExternalOccurrenceOutcome.Applied, cancelled.Outcome);
        Assert.Equal(ExternalOccurrenceOutcome.AlreadyProcessed, delayed.Outcome);
        Assert.Equal(first.OccurrenceId, delayed.OccurrenceId);
        await using var verification = LegacyTrialImporter.Open(connection);
        Assert.NotNull((await verification.ActivityOccurrences.SingleAsync()).DeletedAt);
        Assert.Equal(2, await verification.ActivityAudits.CountAsync());
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_stale_bulk_deletion_leaves_every_occurrence_and_does_not_audit_a_partial_batch()
    {
        var (connection, _) = await DatabaseAsync();
        await using var db = LegacyTrialImporter.Open(connection);
        await CreateAsync(db, Day);
        await CreateAsync(db, Day);
        var targets = await (from occurrence in db.ActivityOccurrences.AsNoTracking()
                             join activity in db.Activities.AsNoTracking() on occurrence.ActivityId equals activity.Id
                             orderby occurrence.Id
                             select new DeletionTarget(occurrence.Id, activity.RowVersion, occurrence.RowVersion)).ToArrayAsync();
        var handler = new DeleteActivitySelectionHandler(db, new ApiResponseService());
        var filter = new Application.Activities.ActivityDeletionFilter(Day, null, null, null, false, true);
        var result = await handler.Handle(new(filter, [targets[0], targets[1] with { OccurrenceVersion = new byte[8] }], "prueba"), default);
        Assert.Null(result.Data);
        Assert.Equal(2, await db.ActivityOccurrences.CountAsync(x => x.DeletedAt == null));
        Assert.Equal(0, await db.ActivityAudits.CountAsync(x => x.Action == "baja"));
        var valid = await handler.Handle(new(filter, targets, "prueba"), default);
        Assert.Equal(2, valid.Data);
        Assert.Equal(2, await db.ActivityAudits.CountAsync(x => x.Action == "baja"));
    }

    private static async Task<CreateActivityResult> CreateAsync(Infrastructure.Data.SadActivitiesContext db, DateOnly date,
        CreateActivityRoomSelection? rooms = null, DateOnly? repeatUntil = null) =>
        (await new CreateActivityHandler(db, new ApiResponseService()).Handle(
            new("OTRO", "Prueba de ocupación", null, false, date, new(9, 0), new(10, 0), true,
                null, null, null, "prueba", repeatUntil, rooms), default)).Data!;

    private static async Task<(string Connection, long Room)> DatabaseAsync()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using var db = LegacyTrialImporter.Open(connection);
        await db.Database.MigrateAsync();
        var room = new Room { SadCode = "BLOOMBERG", Name = "Sala de prueba", Sector = "CENTRAL", Active = true };
        db.Rooms.Add(room);
        await db.SaveChangesAsync();
        return (connection, room.Id);
    }
}
