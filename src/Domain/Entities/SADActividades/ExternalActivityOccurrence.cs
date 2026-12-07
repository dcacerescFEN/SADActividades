namespace Domain.Entities.SADActividades;

public sealed class ExternalActivityOccurrence
{
    public required string Source { get; set; }
    public required string ExternalKey { get; set; }
    public long Revision { get; set; }
    public long? OccurrenceId { get; set; }
}
