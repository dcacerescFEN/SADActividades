using System.Text.Json;
using Application.Common.Interfaces;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;

namespace Application.Activities;

internal static class ActivityNotifications
{
    private static readonly HashSet<string> NotifiedRooms = new(StringComparer.OrdinalIgnoreCase)
    {
        "BLOOMBERG", "Lab biblioteca", "A.Magna", "Lounge Postgrad", "Lounge Antiguo",
        "Aud.Price", "SalaEstudios", "TECNOAULAS",
    };

    public static Task<string[]> RoomsAsync(ISadActivitiesContext db, long occurrenceId, CancellationToken ct) =>
        (from assignment in db.OccurrenceRooms.AsNoTracking()
         join room in db.Rooms.AsNoTracking() on assignment.RoomId equals room.Id
         where assignment.ActivityOccurrenceId == occurrenceId
         select room.SadCode).ToArrayAsync(ct);

    public static void Enqueue(ISadActivitiesContext db, ActivityOccurrence occurrence, string title,
        IEnumerable<string> rooms, string operation, bool cancelBloomberg)
    {
        var recipients = rooms.Where(NotifiedRooms.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (recipients.Length == 0) return;
        var now = DateTimeOffset.UtcNow;
        var payload = JsonSerializer.Serialize(new
        {
            operation, occurrenceId = occurrence.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            title, from = occurrence.StartsAt, to = occurrence.EndsAt, rooms = recipients,
        }, JsonSerializerOptions.Web);
        var mutation = Convert.ToHexString(occurrence.RowVersion);
        Add("mail");
        if (cancelBloomberg && recipients.Contains("BLOOMBERG", StringComparer.OrdinalIgnoreCase))
            Add("bloomberg");

        void Add(string kind) => db.NotificationOutbox.Add(new NotificationOutboxEntry
        {
            Kind = kind, DeduplicationKey = $"{occurrence.Id}:{operation}:{mutation}:{kind}",
            Payload = payload, AvailableAt = now,
        });
    }
}
