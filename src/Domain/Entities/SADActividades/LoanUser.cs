namespace Domain.Entities.SADActividades;

public sealed class LoanUser
{
    public required string Username { get; set; }
    public required string Name { get; set; }
    public bool Active { get; set; }
}
