namespace Application.Activities.Queries.GetAcademicOptions;

public sealed record AcademicOptionDTO(string Id, string Name, string? Period = null, string? Course = null, string? Section = null);
