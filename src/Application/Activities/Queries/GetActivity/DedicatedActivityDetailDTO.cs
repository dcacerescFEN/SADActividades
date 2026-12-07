using Application.Activities.Queries.GetActivities;

namespace Application.Activities.Queries.GetActivity;

/// <summary>Detalle de una ocurrencia almacenada en el catálogo dedicado.</summary>
/// <param name="Activity">Fila del calendario con los datos visibles de la ocurrencia.</param>
/// <param name="Description">Descripción persistida, que el listado diario no publica.</param>
/// <param name="Period">Período del curso asociado, si la actividad tiene uno.</param>
/// <param name="ActivityRowVersion">Versión de la actividad en base64, la que la edición exige recibir.</param>
/// <param name="OccurrenceRowVersion">Versión de la ocurrencia en base64, la que la edición exige recibir.</param>
public sealed record DedicatedActivityDetailDTO(DedicatedActivityRowDTO Activity, string? Description, string? Period,
    string? ActivityRowVersion = null, string? OccurrenceRowVersion = null, string? LoanUsername = null)
{
    /// <summary>
    /// Construye el detalle publicando las dos versiones leídas de la base. El alta las omite y
    /// basta leer el detalle para obtenerlas; el listado del calendario nunca las publica.
    /// </summary>
    internal static DedicatedActivityDetailDTO From(DedicatedActivityProjection.DedicatedRow row) => new(
        GetDedicatedActivitiesHandler.Row(row), row.Occurrence.DisplayDescription(row.Activity), row.Course?.Period,
        Convert.ToBase64String(row.Activity.RowVersion), Convert.ToBase64String(row.Occurrence.RowVersion), row.Occurrence.LoanUsername);
}
