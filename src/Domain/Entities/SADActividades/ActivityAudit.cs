namespace Domain.Entities.SADActividades;

public sealed class ActivityAudit
{
    public long Id { get; set; }
    public long ActivityId { get; set; }
    public long? ActivityOccurrenceId { get; set; }
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public required string Payload { get; set; }
}
