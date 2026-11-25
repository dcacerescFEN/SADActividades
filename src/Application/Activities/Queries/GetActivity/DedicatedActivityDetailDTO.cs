using Application.Activities.Queries.GetActivities;

namespace Application.Activities.Queries.GetActivity;

/// <summary>Detalle de una ocurrencia almacenada en el catálogo dedicado.</summary>
public sealed record DedicatedActivityDetailDTO(DedicatedActivityRowDTO Activity, string? Description, string? Period);
