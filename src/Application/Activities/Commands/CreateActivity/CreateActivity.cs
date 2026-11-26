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
    DateOnly? RepeatUntil = null) : IRequest<ApiResponse<CreateActivityResult>>;

/// <summary>Resultado del alta: creada, curso no disponible o serie fuera de los límites admitidos.</summary>
public enum CreateActivityOutcome { Created, CourseUnavailable, InvalidSeries }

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

        var occurrences = dates.Select(date => new ActivityOccurrence
        {
            ActivityId = activity.Id,
            StartsAt = date.ToDateTime(request.Start),
            EndsAt = date.ToDateTime(request.End),
            Suspended = false,
        }).ToList();
        db.ActivityOccurrences.AddRange(occurrences);
        await db.SaveChangesAsync(cancellationToken);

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
