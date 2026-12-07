namespace Domain.Entities.SADActividades;

public sealed class ActivityOccurrence
{
    public long Id { get; set; }
    public long ActivityId { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public bool? Published { get; set; }
    public string? ModuleCode { get; set; }
    public string? LoanUsername { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public bool Suspended { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public string DisplayTitle(Activity activity) => Title ?? activity.Title;

    public string? DisplayDescription(Activity activity) => Title is null ? activity.Description : Description;

    public bool IsPublished(Activity activity) => Published ?? activity.Published;
}
