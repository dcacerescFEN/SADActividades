namespace Application.Activities.Queries.GetRoomAvailability;

public sealed record RoomAvailabilityDTO(string Id, string Code, string Name, string Sector, bool IsHybrid,
    bool Active, bool Available, bool Assigned, bool CanAssign);
