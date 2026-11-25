using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data;

/// <summary>Modelo del catálogo dedicado a Actividades, separado del SAD legado.</summary>
public sealed class SadActivitiesContext(DbContextOptions<SadActivitiesContext> options) : DbContext(options)
{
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
        });
        model.Entity<Room>(entity =>
        {
            entity.ToTable("Rooms");
            entity.Property(x => x.SadCode).HasMaxLength(15).IsUnicode(false);
            entity.Property(x => x.Name).HasMaxLength(200);
            entity.Property(x => x.Sector).HasMaxLength(10).IsUnicode(false);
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
    }
}

internal sealed class Activity
{
    public long Id { get; set; }
    public long? CourseSectionId { get; set; }
    public required string Type { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public bool Published { get; set; }
    public bool NeedsProfessorAssignment { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

internal sealed class ActivityOccurrence
{
    public long Id { get; set; }
    public long ActivityId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public bool Suspended { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

internal sealed class Professor
{
    public long Id { get; set; }
    public required string SadCode { get; set; }
    public required string Name { get; set; }
    public bool Active { get; set; }
}

internal sealed class CourseSection
{
    public long Id { get; set; }
    public required string Period { get; set; }
    public required string CourseCode { get; set; }
    public required string SectionCode { get; set; }
    public required string Name { get; set; }
    public bool Active { get; set; }
}

internal sealed class Room
{
    public long Id { get; set; }
    public required string SadCode { get; set; }
    public required string Name { get; set; }
    public required string Sector { get; set; }
    public bool IsHybrid { get; set; }
    public bool Active { get; set; }
}

internal sealed class ActivityProfessor
{
    public long ActivityId { get; set; }
    public long ProfessorId { get; set; }
}

internal sealed class OccurrenceRoom
{
    public long ActivityOccurrenceId { get; set; }
    public long RoomId { get; set; }
}

internal sealed class ActivityAudit
{
    public long Id { get; set; }
    public long ActivityId { get; set; }
    public long? ActivityOccurrenceId { get; set; }
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public required string Payload { get; set; }
}

internal sealed class LegacyActivityMap
{
    public long SadActivityId { get; set; }
    public long ActivityOccurrenceId { get; set; }
}

internal sealed class NotificationOutboxEntry
{
    public long Id { get; set; }
    public required string Kind { get; set; }
    public required string DeduplicationKey { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
}
