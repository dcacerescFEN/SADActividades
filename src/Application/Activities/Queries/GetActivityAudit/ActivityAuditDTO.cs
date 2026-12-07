namespace Application.Activities.Queries.GetActivityAudit;

public sealed record ActivityAuditDTO(string Id, string Action, string Actor, DateTimeOffset RecordedAt, string Payload);
