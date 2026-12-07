using System.Collections.Concurrent;
using System.Net;
using Application.Common.Interfaces;
using Domain.Entities.SADActividades;
using Infrastructure.Data.Import;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WebApi.Services;
using Xunit;

namespace WebApi.Tests;

public sealed class ActivityNotificationWorkerTests
{
    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task A_failed_dispatch_retries_with_the_same_idempotency_key_and_marks_the_entry_sent()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using var db = LegacyTrialImporter.Open(connection);
        await db.Database.MigrateAsync();
        db.NotificationOutbox.Add(new NotificationOutboxEntry
        {
            Kind = "mail", DeduplicationKey = "prueba:alta:1", Payload = "{}", AvailableAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Activities:Notifications:mail:Url"] = "https://notifications.example.test/activities",
        }).Build();
        await using var provider = new ServiceCollection()
            .AddScoped<ISadActivitiesContext>(_ => LegacyTrialImporter.Open(connection)).BuildServiceProvider();
        var client = new RetryingClientFactory();
        using var worker = new ActivityNotificationWorker(provider.GetRequiredService<IServiceScopeFactory>(), client,
            config, NullLogger<ActivityNotificationWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await worker.StartAsync(timeout.Token);
        try
        {
            var failed = await Eventually(db, item => item.LastFailureAt is not null, timeout.Token);
            Assert.Equal(1, failed.Attempts);
            Assert.Null(failed.DispatchedAt);
            await db.NotificationOutbox.Where(x => x.Id == failed.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.AvailableAt, DateTimeOffset.UtcNow), timeout.Token);
            var sent = await Eventually(db, item => item.DispatchedAt is not null, timeout.Token);
            Assert.Equal(2, sent.Attempts);
            Assert.Equal(new[] { failed.DeduplicationKey, failed.DeduplicationKey }, client.Keys.ToArray());
        }
        finally { await worker.StopAsync(CancellationToken.None); }
    }

    private static async Task<NotificationOutboxEntry> Eventually(ISadActivitiesContext db,
        Func<NotificationOutboxEntry, bool> predicate, CancellationToken ct)
    {
        while (true)
        {
            var row = await db.NotificationOutbox.AsNoTracking().SingleAsync(ct);
            if (predicate(row)) return row;
            await Task.Delay(40, ct);
        }
    }

    private sealed class RetryingClientFactory : HttpMessageHandler, IHttpClientFactory
    {
        private int attempts;
        public ConcurrentQueue<string> Keys { get; } = new();
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Keys.Enqueue(request.Headers.GetValues("Idempotency-Key").Single());
            var status = Interlocked.Increment(ref attempts) == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
