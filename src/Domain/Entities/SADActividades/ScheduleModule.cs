namespace Domain.Entities.SADActividades;

public sealed class ScheduleModule
{
    public DateOnly Date { get; set; }
    public required string Code { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}
