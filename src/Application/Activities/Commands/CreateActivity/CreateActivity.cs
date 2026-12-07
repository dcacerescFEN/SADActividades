using System.Globalization;
using Application.Common.Interfaces;
using Application.Common.Models;
using Application.Activities.Queries.GetActivity;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.CreateActivity;

/// <summary>Alta de una actividad con una ocurrencia o con una serie semanal.</summary>
/// <param name="IsTeaching">Categoría derivada de la ruta autorizada, nunca del cuerpo enviado.</param>
/// <param name="Actor">Identidad del usuario autenticado, derivada por el servidor.</param>
/// <param name="RepeatUntil">Fecha límite inclusiva de la serie; nula mantiene el alta de una sola ocurrencia.</param>
public sealed record CreateActivity(string Type, string Title, string? Description, bool IsTeaching, DateOnly Date,
    TimeOnly Start, TimeOnly End, bool Published, string? Period, string? CourseCode, string? SectionCode, string Actor,
    DateOnly? RepeatUntil = null, CreateActivityRoomSelection? Rooms = null, IReadOnlyList<long>? ProfessorIds = null,
    ActivityScheduleDetails? Schedule = null)
    : IRequest<ApiResponse<CreateActivityResult>>;

public sealed record CreateActivityRoomSelection(IReadOnlyList<long> Ids, IReadOnlySet<string> Permissions);

/// <summary>Resultado del alta: creada, curso no disponible o serie fuera de los límites admitidos.</summary>
public enum CreateActivityOutcome
{
    Created, CourseUnavailable, InvalidSeries, RoomUnavailable, RoomForbidden, RoomConflict, ProfessorUnavailable, ScheduleUnavailable,
}

/// <summary>
/// Resultado del alta con el detalle de la primera ocurrencia y los identificadores de la serie,
/// en orden cronológico y con el mismo formato que el identificador del detalle.
/// </summary>
public sealed record CreateActivityResult(CreateActivityOutcome Outcome, DedicatedActivityDetailDTO? Activity,
    IReadOnlyList<string> OccurrenceIds);

/// <summary>Manejador del alta; la actividad, todas sus ocurrencias y la auditoría se confirman juntas.</summary>
public sealed class CreateActivityHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<CreateActivity, ApiResponse<CreateActivityResult>>
{
    public async Task<ApiResponse<CreateActivityResult>> Handle(CreateActivity request, CancellationToken cancellationToken)
    {
        // La serie completa se valida antes de abrir la transacción: nada se escribe si no procede.
        if (!WeeklyOccurrences.TryDates(request.Date, request.RepeatUntil, out var dates))
            return responses.Success(new CreateActivityResult(CreateActivityOutcome.InvalidSeries, null, []));

        await using var transaction = await db.BeginTransactionAsync(cancellationToken);

        var moduleCode = ActivityScheduleDetails.Key(request.Schedule?.ModuleCode);
        var loanUsername = ActivityScheduleDetails.Key(request.Schedule?.LoanUsername);
        if (loanUsername is not null && !await ActivityScheduleDetails.LoanUserExists(db, loanUsername, cancellationToken))
            return Rejected(CreateActivityOutcome.ScheduleUnavailable);
        if (moduleCode is not null)
        {
            foreach (var date in dates)
                if (!await ActivityScheduleDetails.ModuleMatches(db, moduleCode, date, request.Start, request.End, cancellationToken))
                    return Rejected(CreateActivityOutcome.ScheduleUnavailable);
        }

        long? courseSectionId = null;
        if (request.IsTeaching)
        {
            var course = await db.CourseSections
                .Where(x => x.Active && x.Period == request.Period && x.CourseCode == request.CourseCode
                    && x.SectionCode == request.SectionCode)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (course is null)
                return responses.Success(new CreateActivityResult(CreateActivityOutcome.CourseUnavailable, null, []));
            courseSectionId = course;
        }

        List<Room> selectedRooms = [];
        if (request.Rooms is { Ids.Count: > 0 } selection)
        {
            await db.LockRoomScheduleAsync(cancellationToken);
            selectedRooms = await db.Rooms.Where(x => x.Active && selection.Ids.Contains(x.Id))
                .ToListAsync(cancellationToken);
            if (selectedRooms.Count != selection.Ids.Count)
                return Rejected(CreateActivityOutcome.RoomUnavailable);
            if (selectedRooms.Any(room => !RoomSchedule.CanAssign(room, selection.Permissions)))
                return Rejected(CreateActivityOutcome.RoomForbidden);
            foreach (var date in dates)
                if (await RoomSchedule.OccupiedRoomIds(db, date.ToDateTime(request.Start), date.ToDateTime(request.End))
                    .AnyAsync(id => selection.Ids.Contains(id), cancellationToken))
                    return Rejected(CreateActivityOutcome.RoomConflict);
        }

        var professors = request.ProfessorIds ?? [];
        if (professors.Count > 0 && (!request.IsTeaching || await db.Professors
            .CountAsync(x => x.Active && professors.Contains(x.Id), cancellationToken) != professors.Count))
            return Rejected(CreateActivityOutcome.ProfessorUnavailable);

        var activity = new Activity
        {
            Type = request.Type,
            Title = request.Title,
            Description = request.Description,
            Published = request.Published,
            IsTeaching = request.IsTeaching,
            NeedsProfessorAssignment = request.IsTeaching && professors.Count == 0,
            CourseSectionId = courseSectionId,
        };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(cancellationToken);

        db.ActivityProfessors.AddRange(professors.Select(id => new ActivityProfessor
        {
            ActivityId = activity.Id, ProfessorId = id,
        }));

        var occurrences = dates.Select(date => new ActivityOccurrence
        {
            ActivityId = activity.Id,
            Title = request.Title,
            Description = request.Description,
            Published = request.Published,
            StartsAt = date.ToDateTime(request.Start),
            EndsAt = date.ToDateTime(request.End),
            Suspended = false,
            ModuleCode = moduleCode,
            LoanUsername = loanUsername,
        }).ToList();
        db.ActivityOccurrences.AddRange(occurrences);
        await db.SaveChangesAsync(cancellationToken);

        if (request.Rooms is { Ids.Count: > 0 } assignments)
        {
            db.OccurrenceRooms.AddRange(from occurrence in occurrences
                                        from roomId in assignments.Ids
                                        select new OccurrenceRoom { ActivityOccurrenceId = occurrence.Id, RoomId = roomId });
            foreach (var occurrence in occurrences)
                ActivityNotifications.Enqueue(db, occurrence, request.Title, selectedRooms.Select(x => x.SadCode),
                    "alta", cancelBloomberg: true);
        }

        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = activity.Id,
            ActivityOccurrenceId = occurrences[0].Id,
            Actor = request.Actor,
            Action = "alta",
            RecordedAt = DateTimeOffset.UtcNow,
            Payload = AuditPayload(request, occurrences.Count),
        });
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        var rows = await Queries.DedicatedActivityProjection.LoadAsync(db,
            db.ActivityOccurrences.AsNoTracking().Where(x => x.Id == occurrences[0].Id), cancellationToken);
        return responses.Success(new CreateActivityResult(CreateActivityOutcome.Created,
            rows.Count == 0 ? null : new(Queries.GetActivities.GetDedicatedActivitiesHandler.Row(rows[0]),
                activity.Description, rows[0].Course?.Period),
            [.. occurrences.Select(x => x.Id.ToString(CultureInfo.InvariantCulture))]));
    }

    private ApiResponse<CreateActivityResult> Rejected(CreateActivityOutcome outcome) =>
        responses.Success(new CreateActivityResult(outcome, null, []));

    /// <summary>
    /// Cuerpo de auditoría del alta: el individual conserva su forma anterior y la serie agrega
    /// su marca y la cantidad de ocurrencias confirmadas.
    /// </summary>
    private static string AuditPayload(CreateActivity request, int count)
    {
        var teaching = request.IsTeaching.ToString().ToLowerInvariant();
        var published = request.Published.ToString().ToLowerInvariant();
        return request.RepeatUntil is null
            ? $"{{\"teaching\":{teaching},\"published\":{published}}}"
            : $"{{\"teaching\":{teaching},\"published\":{published},\"series\":true,\"occurrences\":{count}}}";
    }
}
