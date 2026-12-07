using Application.Activities.Queries.GetActivity;
using Application.Common.Interfaces;
using Application.Common.Models;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities.Commands.ChangeActivitySuspension;

/// <summary>Cambio de suspensión o reactivación de una ocurrencia del catálogo dedicado.</summary>
/// <param name="IsTeaching">Categoría exigida por la ruta autorizada; debe coincidir con la categoría persistida.</param>
/// <param name="Suspended">Estado solicitado: <c>true</c> suspende y <c>false</c> reactiva.</param>
/// <param name="ActivityRowVersion">Versión de la actividad que el cliente leyó, ya decodificada.</param>
/// <param name="OccurrenceRowVersion">Versión de la ocurrencia que el cliente leyó, ya decodificada.</param>
/// <param name="Actor">Identidad del usuario autenticado, derivada por el servidor.</param>
public sealed record ChangeActivitySuspension(long OccurrenceId, bool IsTeaching, bool Suspended,
    byte[] ActivityRowVersion, byte[] OccurrenceRowVersion, string Actor)
    : IRequest<ApiResponse<ChangeActivitySuspensionResult>>;

/// <summary>Resultado del cambio; solo <c>Updated</c> modifica el estado y registra la auditoría.</summary>
public enum ChangeActivitySuspensionOutcome { Updated, Unchanged, NotFound, CategoryMismatch, StaleVersion }

/// <summary>Resultado del cambio con el detalle actualizado de la ocurrencia afectada.</summary>
public sealed record ChangeActivitySuspensionResult(ChangeActivitySuspensionOutcome Outcome,
    DedicatedActivityDetailDTO? Activity);

/// <summary>
/// Manejador del cambio de suspensión individual. La ocurrencia y su auditoría se confirman en
/// una sola transacción; el resto de la serie, la actividad, las salas y los profesores no se tocan.
/// </summary>
public sealed class ChangeActivitySuspensionHandler(ISadActivitiesContext db, IApiResponseService responses)
    : IRequestHandler<ChangeActivitySuspension, ApiResponse<ChangeActivitySuspensionResult>>
{
    public async Task<ApiResponse<ChangeActivitySuspensionResult>> Handle(ChangeActivitySuspension request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);

        // Solo se cambia el estado de ocurrencias vigentes; una ocurrencia eliminada lógicamente no existe.
        var occurrence = await db.ActivityOccurrences
            .SingleOrDefaultAsync(x => x.Id == request.OccurrenceId && x.DeletedAt == null, cancellationToken);
        if (occurrence is null) return Outcome(ChangeActivitySuspensionOutcome.NotFound);

        var activity = await db.Activities
            .SingleOrDefaultAsync(x => x.Id == occurrence.ActivityId, cancellationToken);
        if (activity is null) return Outcome(ChangeActivitySuspensionOutcome.NotFound);

        // La categoría persistida decide el permiso aplicable: una fila sin clasificar no autoriza el cambio.
        if (activity.IsTeaching != request.IsTeaching) return Outcome(ChangeActivitySuspensionOutcome.CategoryMismatch);

        // La versión se comprueba antes de comparar el estado: una lectura obsoleta siempre es un conflicto.
        if (!occurrence.RowVersion.SequenceEqual(request.OccurrenceRowVersion)
            || !activity.RowVersion.SequenceEqual(request.ActivityRowVersion))
            return Outcome(ChangeActivitySuspensionOutcome.StaleVersion);

        // Repetir el estado vigente no escribe ni audita: un doble clic no ensucia la auditoría.
        if (occurrence.Suspended == request.Suspended) return Outcome(ChangeActivitySuspensionOutcome.Unchanged);

        // Solo cambia la bandera de la ocurrencia; la actividad, el curso, las salas, los profesores
        // y las demás ocurrencias de la serie permanecen intactos.
        occurrence.Suspended = request.Suspended;
        ActivityNotifications.Enqueue(db, occurrence, occurrence.DisplayTitle(activity),
            await ActivityNotifications.RoomsAsync(db, occurrence.Id, cancellationToken),
            request.Suspended ? "suspension" : "reactivacion", cancelBloomberg: false);

        db.ActivityAudits.Add(new ActivityAudit
        {
            ActivityId = activity.Id,
            ActivityOccurrenceId = occurrence.Id,
            Actor = request.Actor,
            Action = request.Suspended ? "suspension" : "reactivacion",
            RecordedAt = DateTimeOffset.UtcNow,
            Payload = $"{{\"suspended\":{request.Suspended.ToString().ToLowerInvariant()}}}",
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // La fila cambió entre la lectura y la escritura: la transacción se revierte sin confirmar.
            return Outcome(ChangeActivitySuspensionOutcome.StaleVersion);
        }

        await transaction.CommitAsync(cancellationToken);

        // La relectura entrega las versiones nuevas, de modo que el cambio siguiente pueda continuar.
        var rows = await Queries.DedicatedActivityProjection.LoadAsync(db,
            db.ActivityOccurrences.AsNoTracking().Where(x => x.Id == occurrence.Id), cancellationToken);
        return responses.Success(new ChangeActivitySuspensionResult(ChangeActivitySuspensionOutcome.Updated,
            rows.Count == 0 ? null : DedicatedActivityDetailDTO.From(rows[0])));
    }

    private ApiResponse<ChangeActivitySuspensionResult> Outcome(ChangeActivitySuspensionOutcome outcome) =>
        responses.Success(new ChangeActivitySuspensionResult(outcome, null));
}
