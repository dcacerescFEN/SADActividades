using System.Globalization;
using Application.Common.Interfaces;
using Application.Common.Models;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.DeleteActivityOccurrence;

/// <summary>Baja lógica de una ocurrencia del catálogo dedicado.</summary>
/// <param name="IsTeaching">Categoría exigida por la ruta autorizada; debe coincidir con la categoría persistida.</param>
/// <param name="ActivityRowVersion">Versión de la actividad que el cliente leyó, ya decodificada.</param>
/// <param name="OccurrenceRowVersion">Versión de la ocurrencia que el cliente leyó, ya decodificada.</param>
/// <param name="Actor">Identidad del usuario autenticado, derivada por el servidor.</param>
public sealed record DeleteActivityOccurrence(long OccurrenceId, bool IsTeaching,
    byte[] ActivityRowVersion, byte[] OccurrenceRowVersion, string Actor)
    : IRequest<ApiResponse<DeleteActivityOccurrenceResult>>;

/// <summary>Resultado de la baja; solo <c>Deleted</c> marca la ocurrencia y registra la auditoría.</summary>
public enum DeleteActivityOccurrenceOutcome { Deleted, NotFound, CategoryMismatch, StaleVersion }

/// <summary>
/// Resultado con el identificador de la ocurrencia dada de baja, en el mismo formato decimal
/// que publican el calendario y el detalle; los demás estados no devuelven identificador.
/// </summary>
public sealed record DeleteActivityOccurrenceResult(DeleteActivityOccurrenceOutcome Outcome, string? OccurrenceId);

/// <summary>
/// Manejador de la baja individual. Solo se escribe la marca de baja de la ocurrencia y su
/// auditoría, confirmadas en una sola transacción; la actividad, las salas, los profesores y
/// el resto de la serie permanecen intactos.
/// </summary>
public sealed class DeleteActivityOccurrenceHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<DeleteActivityOccurrence, ApiResponse<DeleteActivityOccurrenceResult>>
{
    public async Task<ApiResponse<DeleteActivityOccurrenceResult>> Handle(DeleteActivityOccurrence request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);

        // Solo se dan de baja ocurrencias vigentes; una ocurrencia ya eliminada lógicamente no existe,
        // de modo que repetir la baja nunca escribe una segunda auditoría.
        var occurrence = await db.ActivityOccurrences
            .SingleOrDefaultAsync(x => x.Id == request.OccurrenceId && x.DeletedAt == null, cancellationToken);
        if (occurrence is null) return Outcome(DeleteActivityOccurrenceOutcome.NotFound);

        var activity = await db.Activities
            .SingleOrDefaultAsync(x => x.Id == occurrence.ActivityId, cancellationToken);
        if (activity is null) return Outcome(DeleteActivityOccurrenceOutcome.NotFound);

        // La categoría persistida decide el permiso aplicable: una fila sin clasificar no autoriza la baja.
        if (activity.IsTeaching != request.IsTeaching) return Outcome(DeleteActivityOccurrenceOutcome.CategoryMismatch);

        // Las dos versiones se comparan antes de escribir: una lectura obsoleta nunca borra nada.
        if (!occurrence.RowVersion.SequenceEqual(request.OccurrenceRowVersion)
            || !activity.RowVersion.SequenceEqual(request.ActivityRowVersion))
            return Outcome(DeleteActivityOccurrenceOutcome.StaleVersion);

        // La baja es lógica y alcanza una sola ocurrencia: se conserva todo lo demás para la auditoría.
        var deletedAt = DateTimeOffset.UtcNow;
        occurrence.DeletedAt = deletedAt;

        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = activity.Id,
            ActivityOccurrenceId = occurrence.Id,
            Actor = request.Actor,
            Action = "baja",
            RecordedAt = deletedAt,
            Payload = $"{{\"teaching\":{request.IsTeaching.ToString().ToLowerInvariant()},"
                + $"\"deletedAt\":\"{deletedAt.ToString("O", CultureInfo.InvariantCulture)}\"}}",
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // La fila cambió entre la lectura y la escritura: la transacción se revierte sin confirmar.
            return Outcome(DeleteActivityOccurrenceOutcome.StaleVersion);
        }

        await transaction.CommitAsync(cancellationToken);

        return responses.Success(new DeleteActivityOccurrenceResult(DeleteActivityOccurrenceOutcome.Deleted,
            occurrence.Id.ToString(CultureInfo.InvariantCulture)));
    }

    private ApiResponse<DeleteActivityOccurrenceResult> Outcome(DeleteActivityOccurrenceOutcome outcome) =>
        responses.Success(new DeleteActivityOccurrenceResult(outcome, null));
}
