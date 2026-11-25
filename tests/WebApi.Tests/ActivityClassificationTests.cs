using Domain.Entities.SADActividades;
using Infrastructure.Data.Import;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace WebApi.Tests;

public sealed class ActivityClassificationTests
{
    private const string Actor = "prueba-etapa2";

    [Fact]
    public async Task Classification_requires_the_trial_catalog_before_connecting()
    {
        var cs = new SqlConnectionStringBuilder
        {
            DataSource = "invalid.example.test", InitialCatalog = "Sad", IntegratedSecurity = true,
        }.ConnectionString;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LegacyTrialImporter.ClassifyImportedAsync(cs, "test", new Dictionary<long, bool> { [1] = true }, Actor));
        Assert.Equal("La clasificación requiere el catálogo de pruebas Sad_Actividades ya migrado.", error.Message);
    }

    [Fact]
    public async Task Classification_rejects_invalid_input_before_connecting()
    {
        var cs = new SqlConnectionStringBuilder
        {
            DataSource = "invalid.example.test", InitialCatalog = "Sad_Actividades", IntegratedSecurity = true,
        }.ConnectionString;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LegacyTrialImporter.ClassifyImportedAsync(cs, "test", new Dictionary<long, bool>(), Actor));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            LegacyTrialImporter.ClassifyImportedAsync(cs, "test", new Dictionary<long, bool> { [1] = true }, " "));
    }

    [LegacyTrialImportTests.TrialLocalDbFact]
    public async Task Classification_fills_only_imported_folios_and_records_audit()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\SadActivitiesTrial", IntegratedSecurity = true,
            InitialCatalog = $"Sad_Actividades_Trial_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using (var schema = LegacyTrialImporter.Open(connection)) await schema.Database.MigrateAsync();
        var start = new DateTime(2026, 11, 24, 9, 0, 0);
        LegacyTrialRow Row(long folio, bool teaching) =>
            new(folio, "CLASE", "Ensayo", null, teaching, true, false, start, start.AddHours(1), null, []);
        await LegacyTrialImporter.ImportAsync(connection, new([11, 12], [Row(11, true), Row(12, false)], []));
        await using (var db = LegacyTrialImporter.Open(connection))
            await db.Set<Activity>().ExecuteUpdateAsync(set => set.SetProperty(x => x.IsTeaching, (bool?)null));

        await using (var trial = LegacyTrialImporter.Open(connection))
            Assert.Equal(2, await LegacyTrialImporter.ClassifyCoreAsync(trial,
                new Dictionary<long, bool> { [11] = true, [12] = false }, Actor));

        await using var context = LegacyTrialImporter.Open(connection);
        Assert.Equal(new bool?[] { true, false }, await context.Set<Activity>().OrderBy(x => x.Id).Select(x => x.IsTeaching).ToArrayAsync());
        Assert.Equal(2, await context.Set<ActivityAudit>().CountAsync());
        Assert.All(await context.Set<ActivityAudit>().ToListAsync(), audit =>
        {
            Assert.Equal(Actor, audit.Actor);
            Assert.Equal("clasificacion-verificada", audit.Action);
            Assert.NotNull(audit.ActivityOccurrenceId);
        });
        await using (var trial = LegacyTrialImporter.Open(connection))
            Assert.Equal(0, await LegacyTrialImporter.ClassifyCoreAsync(trial,
                new Dictionary<long, bool> { [11] = true, [12] = false }, Actor));

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await using var trial = LegacyTrialImporter.Open(connection);
            await LegacyTrialImporter.ClassifyCoreAsync(trial, new Dictionary<long, bool> { [11] = true }, Actor);
        });
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await using var trial = LegacyTrialImporter.Open(connection);
            await LegacyTrialImporter.ClassifyCoreAsync(trial, new Dictionary<long, bool> { [11] = false, [12] = false }, Actor);
        });
    }
}
