using Application.Common.Interfaces;
using Application.Common.Models;
using Application.Activities.Queries.GetActivity;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.CreateActivity;

/// <summary>Alta de una actividad con una única ocurrencia.</summary>
/// <param name="IsTeaching">Categoría derivada de la ruta autorizada, nunca del cuerpo enviado.</param>
/// <param name="Actor">Identidad del usuario autenticado, derivada por el servidor.</param>
public sealed record CreateActivity(string Type, string Title, string? Description, bool IsTeaching, DateOnly Date,
    TimeOnly Start, TimeOnly End, bool Published, string? Period, string? CourseCode, string? SectionCode, string Actor)
    : IRequest<ApiResponse<CreateActivityResult>>;

/// <summary>Resultado del alta: creada, o curso no disponible para una actividad docente.</summary>
public enum CreateActivityOutcome { Created, CourseUnavailable }

public sealed record CreateActivityResult(CreateActivityOutcome Outcome, DedicatedActivityDetailDTO? Activity);

/// <summary>Manejador del alta individual; la actividad, la ocurrencia y la auditoría se confirman juntas.</summary>
public sealed class CreateActivityHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<CreateActivity, ApiResponse<CreateActivityResult>>
{
    public async Task<ApiResponse<CreateActivityResult>> Handle(CreateActivity request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);

        long? courseSectionId = null;
        if (request.IsTeaching)
        {
            var course = await db.CourseSections
                .Where(x => x.Active && x.Period == request.Period && x.CourseCode == request.CourseCode
                    && x.SectionCode == request.SectionCode)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (course is null)
                return responses.Success(new CreateActivityResult(CreateActivityOutcome.CourseUnavailable, null));
            courseSectionId = course;
        }

        var activity = new Activity
        {
            Type = request.Type,
            Title = request.Title,
            Description = request.Description,
            Published = request.Published,
            IsTeaching = request.IsTeaching,
            // Una actividad docente queda pendiente de profesores verificados hasta la etapa 5.
            NeedsProfessorAssignment = request.IsTeaching,
            CourseSectionId = courseSectionId,
        };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(cancellationToken);

        var occurrence = new ActivityOccurrence
        {
            ActivityId = activity.Id,
            StartsAt = request.Date.ToDateTime(request.Start),
            EndsAt = request.Date.ToDateTime(request.End),
            Suspended = false,
        };
        db.ActivityOccurrences.Add(occurrence);
        await db.SaveChangesAsync(cancellationToken);

        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = activity.Id,
            ActivityOccurrenceId = occurrence.Id,
            Actor = request.Actor,
            Action = "alta",
            RecordedAt = DateTimeOffset.UtcNow,
            Payload = $"{{\"teaching\":{request.IsTeaching.ToString().ToLowerInvariant()},\"published\":{request.Published.ToString().ToLowerInvariant()}}}",
        });
        await db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        var rows = await Queries.DedicatedActivityProjection.LoadAsync(db,
            db.ActivityOccurrences.AsNoTracking().Where(x => x.Id == occurrence.Id), cancellationToken);
        return responses.Success(new CreateActivityResult(CreateActivityOutcome.Created,
            rows.Count == 0 ? null : new(Queries.GetActivities.GetDedicatedActivitiesHandler.Row(rows[0]),
                activity.Description, rows[0].Course?.Period)));
    }
}
