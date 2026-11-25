using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Application.Common.Interfaces;

/// <summary>
/// Tablas de solo lectura del catálogo dedicado a Actividades. Application consulta con LINQ
/// y no conoce el contexto concreto ni SQL.
/// </summary>
public interface ISadActivitiesContext
{
    DbSet<Activity> Activities { get; }
    DbSet<ActivityOccurrence> ActivityOccurrences { get; }
    DbSet<ActivityProfessor> ActivityProfessors { get; }
    DbSet<OccurrenceRoom> OccurrenceRooms { get; }
    DbSet<Professor> Professors { get; }
    DbSet<CourseSection> CourseSections { get; }
    DbSet<Room> Rooms { get; }
    DbSet<ActivityAudit> ActivityAudits { get; }
    DbSet<LegacyActivityMap> LegacyActivityMaps { get; }
    DbSet<NotificationOutboxEntry> NotificationOutbox { get; }

    /// <summary>Persiste los cambios pendientes del contexto.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Abre una transacción explícita para una operación de escritura.</summary>
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}
