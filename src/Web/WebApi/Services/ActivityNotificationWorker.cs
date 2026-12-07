using System.Net.Http.Headers;
using System.Text;
using Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Services;

public sealed class ActivityNotificationWorker(IServiceScopeFactory scopes, IHttpClientFactory clients,
    IConfiguration config, ILogger<ActivityNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ISadActivitiesContext>();
                if (await Dispatch(db, stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                logger.LogWarning("No se pudo procesar la cola de Actividades ({ErrorType}).", error.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task<bool> Dispatch(ISadActivitiesContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var pending = db.NotificationOutbox.Where(x => x.DispatchedAt == null && x.AvailableAt <= now);
        var item = await pending.AsNoTracking().OrderBy(x => x.AvailableAt).ThenBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (item is null) return false;
        var leasedUntil = now.AddMinutes(2);
        if (await pending.Where(x => x.Id == item.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.AvailableAt, leasedUntil).SetProperty(x => x.Attempts, x => x.Attempts + 1), ct) != 1)
            return true;

        var lease = db.NotificationOutbox.Where(x => x.Id == item.Id && x.AvailableAt == leasedUntil && x.DispatchedAt == null);
        try
        {
            var url = config[$"Activities:Notifications:{item.Kind}:Url"];
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidOperationException("Falta la URL HTTPS del destino de pruebas.");
            using var client = clients.CreateClient(nameof(ActivityNotificationWorker));
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            request.Headers.Add("Idempotency-Key", item.DeduplicationKey);
            var token = config[$"Activities:Notifications:{item.Kind}:Token"];
            if (!string.IsNullOrWhiteSpace(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = new StringContent(item.Payload, Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var sent = DateTimeOffset.UtcNow;
            await lease.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.DispatchedAt, sent), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            var failed = DateTimeOffset.UtcNow;
            var nextAttempt = failed.AddSeconds(10 * Math.Pow(2, Math.Min(item.Attempts, 8)));
            await lease.ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.AvailableAt, nextAttempt).SetProperty(x => x.LastFailureAt, failed), ct);
            logger.LogWarning("La notificación {NotificationId} de Actividades se reintentará ({ErrorType}).",
                item.Id, error.GetType().Name);
        }
        return true;
    }
}
