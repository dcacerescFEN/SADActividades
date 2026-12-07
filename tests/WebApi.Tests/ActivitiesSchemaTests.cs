using Infrastructure;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace WebApi.Tests;

public sealed class ActivitiesSchemaTests
{
    [Fact]
    public void The_migrations_create_the_dedicated_schema_with_integrity_constraints()
    {
        using var provider = BuildProvider("Server=example;Database=Sad_Actividades;Integrated Security=True");
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SadActivitiesContext>();
        Assert.Equal("Sad_Actividades", db.Database.GetDbConnection().Database);
        Assert.Equal(4, db.Database.GetMigrations().Count());
        Assert.Equal(13, db.Model.GetEntityTypes().Count());
        Assert.All(db.Model.GetEntityTypes(), entity =>
        {
            Assert.Equal("Domain.Entities.SADActividades", entity.ClrType.Namespace);
            Assert.Equal("Domain", entity.ClrType.Assembly.GetName().Name);
        });
        Assert.False(db.Database.HasPendingModelChanges());
        var sql = db.GetService<IMigrator>().GenerateScript();
        foreach (var table in new[] { "Activities", "ActivityOccurrences", "ActivityProfessors", "OccurrenceRooms",
                     "Professors", "CourseSections", "Rooms", "ActivityAudit", "LegacyActivityMap", "NotificationOutbox",
                     "ExternalActivityOccurrences", "LoanUsers", "ScheduleModules" })
            Assert.Contains($"CREATE TABLE [{table}]", sql);
        Assert.Contains("CHECK ([EndsAt] > [StartsAt])", sql);
        Assert.Contains("FOREIGN KEY ([ProfessorId]) REFERENCES [Professors]", sql);
        Assert.Contains("FOREIGN KEY ([RoomId]) REFERENCES [Rooms]", sql);
        Assert.Contains("[RowVersion] rowversion NOT NULL", sql);
    }

    [Fact]
    public void Classification_is_nullable_and_is_not_backfilled_from_pending_assignment()
    {
        using var provider = BuildProvider("Server=example;Database=Sad_Actividades;Integrated Security=True");
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SadActivitiesContext>();
        var sql = db.GetService<IMigrator>().GenerateScript("20261125145221_InitialActivitiesSchema");
        Assert.Contains("ALTER TABLE [Activities] ADD [IsTeaching] bit NULL", sql);
        Assert.DoesNotContain("UPDATE [Activities]", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NeedsProfessorAssignment", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_new_context_refuses_the_legacy_catalog()
    {
        using var provider = BuildProvider("Server=example;Database=Sad;Integrated Security=True");
        using var scope = provider.CreateScope();
        var error = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<SadActivitiesContext>());
        Assert.Equal("La conexión 'SadActividades' debe apuntar a la base dedicada 'Sad_Actividades'.", error.Message);
    }

    private static ServiceProvider BuildProvider(string connection)
    {
        var values = new Dictionary<string, string?> { ["ConnectionStrings:SadActividades"] = connection };
        var services = new ServiceCollection();
        services.AddInfrastructureServices(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        return services.BuildServiceProvider();
    }
}
