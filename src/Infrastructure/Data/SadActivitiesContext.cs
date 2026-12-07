using Application.Common.Interfaces;
using Domain.Entities.SADActividades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Infrastructure.Data;

/// <summary>Modelo del catálogo dedicado a Actividades, separado del SAD legado.</summary>
public sealed class SadActivitiesContext(DbContextOptions<SadActivitiesContext> options) : DbContext(options), ISadActivitiesContext
{
// Getters de solo lectura: Application consulta con LINQ sin conocer este contexto.
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<ActivityOccurrence> ActivityOccurrences => Set<ActivityOccurrence>();
    public DbSet<ActivityProfessor> ActivityProfessors => Set<ActivityProfessor>();
    public DbSet<OccurrenceRoom> OccurrenceRooms => Set<OccurrenceRoom>();
    public DbSet<Professor> Professors => Set<Professor>();
    public DbSet<CourseSection> CourseSections => Set<CourseSection>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<ActivityAudit> ActivityAudits => Set<ActivityAudit>();
    public DbSet<LegacyActivityMap> LegacyActivityMaps => Set<LegacyActivityMap>();
    public DbSet<NotificationOutboxEntry> NotificationOutbox => Set<NotificationOutboxEntry>();
    public DbSet<ExternalActivityOccurrence> ExternalActivityOccurrences => Set<ExternalActivityOccurrence>();
    public DbSet<ScheduleModule> ScheduleModules => Set<ScheduleModule>();
    public DbSet<LoanUser> LoanUsers => Set<LoanUser>();

    /// <summary>Abre una transacción sobre la misma conexión del contexto.</summary>
    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        Database.BeginTransactionAsync(cancellationToken);

    public async Task LockRoomScheduleAsync(CancellationToken cancellationToken)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("La ocupación se modifica dentro de una transacción.");

        await Database.ExecuteSqlRawAsync("""
            DECLARE @status int;
            EXEC @status = sys.sp_getapplock
                @Resource = N'SADActividades:RoomSchedule',
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 5000;
            IF @status < 0 THROW 51000, 'No fue posible bloquear la ocupación de salas.', 1;
            """, cancellationToken);
    }

    public void MarkOccurrenceChanged(ActivityOccurrence occurrence) =>
        Entry(occurrence).Property(x => x.StartsAt).IsModified = true;

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Activity>(entity =>
        {
            entity.ToTable("Activities");
            entity.Property(x => x.Type).HasMaxLength(30);
            entity.Property(x => x.Title).HasMaxLength(200);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.HasOne<CourseSection>().WithMany().HasForeignKey(x => x.CourseSectionId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ActivityOccurrence>(entity =>
        {
            entity.ToTable("ActivityOccurrences", table => table.HasCheckConstraint("CK_ActivityOccurrences_Schedule", "[EndsAt] > [StartsAt]"));
            entity.Property(x => x.Title).HasMaxLength(200);
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.ModuleCode).HasMaxLength(50);
            entity.Property(x => x.LoanUsername).HasMaxLength(30);
            entity.Property(x => x.RowVersion).IsRowVersion();
            entity.HasIndex(x => x.StartsAt).HasFilter("[DeletedAt] IS NULL");
            entity.HasOne<Activity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Professor>(entity =>
        {
            entity.ToTable("Professors");
            entity.Property(x => x.SadCode).HasMaxLength(20).IsUnicode(false);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.HasIndex(x => x.SadCode).IsUnique();
        });
        model.Entity<CourseSection>(entity =>
        {
            entity.ToTable("CourseSections");
            entity.Property(x => x.Period).HasMaxLength(20).IsUnicode(false);
            entity.Property(x => x.CourseCode).HasMaxLength(30).IsUnicode(false);
            entity.Property(x => x.SectionCode).HasMaxLength(2).IsUnicode(false);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.HasIndex(x => new { x.Period, x.CourseCode, x.SectionCode }).IsUnique();
            entity.Property(x => x.PostgraduateStudentType).HasMaxLength(100);
            entity.Property(x => x.PostgraduateModality).HasMaxLength(100);
            entity.Property(x => x.PostgraduateCohort).HasMaxLength(100);
        });
        model.Entity<Room>(entity =>
        {
            entity.ToTable("Rooms");
            entity.Property(x => x.SadCode).HasMaxLength(15).IsUnicode(false);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.Property(x => x.Sector).HasMaxLength(50).IsUnicode(false);
            entity.HasIndex(x => x.SadCode).IsUnique();
        });
        model.Entity<ActivityProfessor>(entity =>
        {
            entity.ToTable("ActivityProfessors");
            entity.HasKey(x => new { x.ActivityId, x.ProfessorId });
            entity.HasOne<Activity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Professor>().WithMany().HasForeignKey(x => x.ProfessorId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<OccurrenceRoom>(entity =>
        {
            entity.ToTable("OccurrenceRooms");
            entity.HasKey(x => new { x.ActivityOccurrenceId, x.RoomId });
            entity.HasOne<ActivityOccurrence>().WithMany().HasForeignKey(x => x.ActivityOccurrenceId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ActivityAudit>(entity =>
        {
            entity.ToTable("ActivityAudit");
            entity.Property(x => x.Action).HasMaxLength(40);
            entity.Property(x => x.Actor).HasMaxLength(256);
            entity.HasIndex(x => new { x.ActivityId, x.RecordedAt });
            entity.HasOne<Activity>().WithMany().HasForeignKey(x => x.ActivityId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ActivityOccurrence>().WithMany().HasForeignKey(x => x.ActivityOccurrenceId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<LegacyActivityMap>(entity =>
        {
            entity.ToTable("LegacyActivityMap");
            entity.HasKey(x => x.SadActivityId);
            entity.Property(x => x.SadActivityId).ValueGeneratedNever();
            entity.HasIndex(x => x.ActivityOccurrenceId).IsUnique();
            entity.HasOne<ActivityOccurrence>().WithMany().HasForeignKey(x => x.ActivityOccurrenceId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<NotificationOutboxEntry>(entity =>
        {
            entity.ToTable("NotificationOutbox");
            entity.Property(x => x.Kind).HasMaxLength(50);
            entity.Property(x => x.DeduplicationKey).HasMaxLength(200);
            entity.HasIndex(x => x.DeduplicationKey).IsUnique();
            entity.HasIndex(x => x.AvailableAt).HasFilter("[DispatchedAt] IS NULL");
        });
        model.Entity<ExternalActivityOccurrence>(entity =>
        {
            entity.ToTable("ExternalActivityOccurrences");
            entity.HasKey(x => new { x.Source, x.ExternalKey });
            entity.Property(x => x.Source).HasMaxLength(30).IsUnicode(false);
            entity.Property(x => x.ExternalKey).HasMaxLength(150).IsUnicode(false)
                .UseCollation("Latin1_General_100_BIN2");
            entity.HasIndex(x => x.OccurrenceId).IsUnique().HasFilter("[OccurrenceId] IS NOT NULL");
            entity.HasOne<ActivityOccurrence>().WithMany().HasForeignKey(x => x.OccurrenceId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ScheduleModule>(entity =>
        {
            entity.ToTable("ScheduleModules", table => table.HasCheckConstraint("CK_ScheduleModules_Hours", "[End] > [Start]"));
            entity.HasKey(x => new { x.Date, x.Code });
            entity.Property(x => x.Code).HasMaxLength(50);
        });
        model.Entity<LoanUser>(entity =>
        {
            entity.ToTable("LoanUsers");
            entity.HasKey(x => x.Username);
            entity.Property(x => x.Username).HasMaxLength(30);
            entity.Property(x => x.Name).HasMaxLength(200);
        });
    }
}
