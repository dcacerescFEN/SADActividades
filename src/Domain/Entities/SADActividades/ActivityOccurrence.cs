namespace Domain.Entities.SADActividades;

public sealed class ActivityOccurrence
{
    public long Id { get; set; }
    public long ActivityId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public bool Suspended { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
