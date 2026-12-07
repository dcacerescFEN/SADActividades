using Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities;

public sealed record ActivityScheduleDetails(string? ModuleCode, string? LoanUsername)
{
    internal static string? Key(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static Task<bool> ModuleMatches(ISadActivitiesContext db, string code, DateOnly date, TimeOnly from, TimeOnly to,
        CancellationToken ct) => db.ScheduleModules.AnyAsync(
            module => module.Date == date && module.Code == code && module.Start == from && module.End == to, ct);

    internal static Task<bool> LoanUserExists(ISadActivitiesContext db, string username, CancellationToken ct) =>
        db.LoanUsers.AnyAsync(user => user.Active && user.Username == username, ct);
}
