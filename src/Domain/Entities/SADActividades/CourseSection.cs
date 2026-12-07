namespace Domain.Entities.SADActividades;

public sealed class CourseSection
{
    public long Id { get; set; }
    public required string Period { get; set; }
    public required string CourseCode { get; set; }
    public required string SectionCode { get; set; }
    public required string Name { get; set; }
    public bool Active { get; set; }
    public string? PostgraduateStudentType { get; set; }
    public string? PostgraduateModality { get; set; }
    public string? PostgraduateCohort { get; set; }
}
