namespace Application.Activities.Queries.GetScheduleOptions;

public sealed record ScheduleOptionsDTO(IReadOnlyList<ScheduleModuleOptionDTO> Modules, IReadOnlyList<LoanUserOptionDTO> LoanUsers);

public sealed record ScheduleModuleOptionDTO(string Code, string Start, string End);

public sealed record LoanUserOptionDTO(string Username, string Name);
