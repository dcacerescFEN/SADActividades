using Application.Activities.Queries.GetActivity;
using Application.Common.Interfaces;
using Application.Common.Models;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.UpdateActivity;

/// <summary>Edición de una ocurrencia almacenada en el catálogo dedicado.</summary>
/// <param name="IsTeaching">Categoría exigida por la ruta autorizada; debe coincidir con la categoría persistida.</param>
/// <param name="ActivityRowVersion">Versión de la actividad que el cliente leyó, ya decodificada.</param>
/// <param name="OccurrenceRowVersion">Versión de la ocurrencia que el cliente leyó, ya decodificada.</param>
/// <param name="Actor">Identidad del usuario autenticado, derivada por el servidor.</param>
public sealed record UpdateActivity(long OccurrenceId, bool IsTeaching, string Title, string? Description, bool Published,
    DateOnly Date, TimeOnly Start, TimeOnly End, string? Period, string? CourseCode, string? SectionCode,
    byte[] ActivityRowVersion, byte[] OccurrenceRowVersion, string Actor, ActivityScheduleDetails? Schedule = null)
    : IRequest<ApiResponse<UpdateActivityResult>>;

/// <summary>Resultado de la edición; ningún estado distinto de <c>Updated</c> escribe datos.</summary>
public enum UpdateActivityOutcome { Updated, NotFound, CategoryMismatch, CourseMismatch, CourseUnavailable, StaleVersion, RoomConflict, ScheduleUnavailable }

public sealed record UpdateActivityResult(UpdateActivityOutcome Outcome, DedicatedActivityDetailDTO? Activity);

/// <summary>
/// Manejador de la edición individual. La actividad, la ocurrencia y la auditoría se confirman
/// en una sola transacción; una versión distinta a la leída por el cliente no escribe nada.
/// </summary>
public sealed class UpdateActivityHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<UpdateActivity, ApiResponse<UpdateActivityResult>>
{
    public async Task<ApiResponse<UpdateActivityResult>> Handle(UpdateActivity request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        await db.LockRoomScheduleAsync(cancellationToken);

        // Solo se editan ocurrencias vigentes; una ocurrencia eliminada lógicamente no existe para la edición.
        var occurrence = await db.ActivityOccurrences
            .SingleOrDefaultAsync(x => x.Id == request.OccurrenceId && x.DeletedAt == null, cancellationToken);
        if (occurrence is null) return Outcome(UpdateActivityOutcome.NotFound);

        var activity = await db.Activities
            .SingleOrDefaultAsync(x => x.Id == occurrence.ActivityId, cancellationToken);
        if (activity is null) return Outcome(UpdateActivityOutcome.NotFound);

        // La categoría persistida decide el permiso aplicable: una fila sin clasificar no autoriza la edición.
        if (activity.IsTeaching != request.IsTeaching) return Outcome(UpdateActivityOutcome.CategoryMismatch);

        // La versión se comprueba antes que el curso: una lectura obsoleta siempre es un conflicto,
        // aunque además la referencia de curso enviada sea desconocida o no coincida.
        if (!occurrence.RowVersion.SequenceEqual(request.OccurrenceRowVersion)
            || !activity.RowVersion.SequenceEqual(request.ActivityRowVersion))
            return Outcome(UpdateActivityOutcome.StaleVersion);

        // El curso solo se valida; la referencia persistida no se altera en la edición. Una referencia
        // distinta a la guardada, aunque exista y esté activa, no se aplica en silencio.
        if (request.IsTeaching)
        {
            var course = activity.CourseSectionId is long courseSectionId
                ? await db.CourseSections.SingleOrDefaultAsync(x => x.Id == courseSectionId, cancellationToken)
                : null;
            if (course is null || course.Period != request.Period || course.CourseCode != request.CourseCode
                || course.SectionCode != request.SectionCode)
                return Outcome(UpdateActivityOutcome.CourseMismatch);
            if (!course.Active) return Outcome(UpdateActivityOutcome.CourseUnavailable);
        }

        var start = request.Date.ToDateTime(request.Start);
        var end = request.Date.ToDateTime(request.End);
        var scheduleChanged = start != occurrence.StartsAt || end != occurrence.EndsAt;
        var moduleCode = request.Schedule?.ModuleCode is null ? occurrence.ModuleCode
            : ActivityScheduleDetails.Key(request.Schedule.ModuleCode);
        var loanUsername = request.Schedule?.LoanUsername is null ? occurrence.LoanUsername
            : ActivityScheduleDetails.Key(request.Schedule.LoanUsername);
        if (moduleCode is not null && (scheduleChanged || moduleCode != occurrence.ModuleCode)
            && !await ActivityScheduleDetails.ModuleMatches(db, moduleCode, request.Date, request.Start, request.End, cancellationToken))
            return Outcome(UpdateActivityOutcome.ScheduleUnavailable);
        if (loanUsername is not null && loanUsername != occurrence.LoanUsername
            && !await ActivityScheduleDetails.LoanUserExists(db, loanUsername, cancellationToken))
            return Outcome(UpdateActivityOutcome.ScheduleUnavailable);
        if (scheduleChanged)
        {
            var occupied = RoomSchedule.OccupiedRoomIds(db, start, end, occurrence.Id);
            if (await db.OccurrenceRooms.AnyAsync(link => link.ActivityOccurrenceId == occurrence.Id
                    && occupied.Contains(link.RoomId), cancellationToken))
                return Outcome(UpdateActivityOutcome.RoomConflict);
        }

        occurrence.Title = request.Title;
        occurrence.Description = request.Description;
        occurrence.Published = request.Published;
        occurrence.ModuleCode = moduleCode;
        occurrence.LoanUsername = loanUsername;
        // El tipo, el curso, las salas y los profesores permanecen intactos.
        occurrence.StartsAt = start;
        occurrence.EndsAt = end;
        db.MarkOccurrenceChanged(occurrence);
        ActivityNotifications.Enqueue(db, occurrence, request.Title,
            await ActivityNotifications.RoomsAsync(db, occurrence.Id, cancellationToken), "edicion", scheduleChanged);

        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = activity.Id,
            ActivityOccurrenceId = occurrence.Id,
            Actor = request.Actor,
            Action = "edicion",
            RecordedAt = DateTimeOffset.UtcNow,
            Payload = $"{{\"teaching\":{request.IsTeaching.ToString().ToLowerInvariant()},\"published\":{request.Published.ToString().ToLowerInvariant()}}}",
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // La fila cambió entre la lectura y la escritura: la transacción se revierte sin confirmar.
            return Outcome(UpdateActivityOutcome.StaleVersion);
        }

        await transaction.CommitAsync(cancellationToken);

        // La relectura entrega las versiones nuevas, de modo que la edición siguiente pueda continuar.
        var rows = await Queries.DedicatedActivityProjection.LoadAsync(db,
            db.ActivityOccurrences.AsNoTracking().Where(x => x.Id == occurrence.Id), cancellationToken);
        return responses.Success(new UpdateActivityResult(UpdateActivityOutcome.Updated,
            rows.Count == 0 ? null : DedicatedActivityDetailDTO.From(rows[0])));
    }

    private ApiResponse<UpdateActivityResult> Outcome(UpdateActivityOutcome outcome) =>
        responses.Success(new UpdateActivityResult(outcome, null));
}
