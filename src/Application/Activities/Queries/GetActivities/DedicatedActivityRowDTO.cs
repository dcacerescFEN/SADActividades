namespace Application.Activities.Queries.GetActivities;

/// <summary>Fila del calendario dedicado con la identidad de ocurrencia y el folio de origen separados.</summary>
public sealed record DedicatedActivityRowDTO(string Id, long? LegacyFolio, string Title, string Type,
    string Category, string? Course, string? Section, string Date, string Start, string End, string? Rooms,
    bool Published, bool Suspended, string? Professor = null, string? Module = null, string? PostgraduateStudentType = null,
    string? PostgraduateModality = null, string? PostgraduateCohort = null);
