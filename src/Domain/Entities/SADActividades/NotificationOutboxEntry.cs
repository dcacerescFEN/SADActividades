namespace Domain.Entities.SADActividades;

public sealed class NotificationOutboxEntry
{
    public long Id { get; set; }
    public required string Kind { get; set; }
    public required string DeduplicationKey { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? LastFailureAt { get; set; }
}
