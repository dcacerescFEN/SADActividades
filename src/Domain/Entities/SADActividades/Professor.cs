namespace Domain.Entities.SADActividades;

public sealed class Professor
{
    public long Id { get; set; }
    public required string SadCode { get; set; }
    public required string Name { get; set; }
    public bool Active { get; set; }
}
