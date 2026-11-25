namespace Domain.Entities.SADActividades;

public sealed class Room
{
    public long Id { get; set; }
    public required string SadCode { get; set; }
    public required string Name { get; set; }
    public required string Sector { get; set; }
    public bool IsHybrid { get; set; }
    public bool Active { get; set; }
}
