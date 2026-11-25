namespace Domain.Entities.SADActividades;

public sealed class Activity
{
    public long Id { get; set; }
    public long? CourseSectionId { get; set; }
    public required string Type { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public bool Published { get; set; }
    /// <summary>Categoría docente; nulo cuando el origen todavía no la acredita.</summary>
    public bool? IsTeaching { get; set; }
    public bool NeedsProfessorAssignment { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
