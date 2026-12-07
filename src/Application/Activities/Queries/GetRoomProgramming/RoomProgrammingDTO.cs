using Application.Activities.Queries.GetScheduleOptions;

namespace Application.Activities.Queries.GetRoomProgramming;

public sealed record RoomProgrammingDayDTO(IReadOnlyList<ScheduleModuleOptionDTO> Modules, IReadOnlyList<RoomProgrammingDTO> Rooms);

public sealed record RoomProgrammingDTO(string Code, string Name, string Sector, bool IsHybrid,
    IReadOnlyList<RoomProgrammingBlockDTO> Blocks);

public sealed record RoomProgrammingBlockDTO(string Title, DateTime From, DateTime To, bool Suspended);
