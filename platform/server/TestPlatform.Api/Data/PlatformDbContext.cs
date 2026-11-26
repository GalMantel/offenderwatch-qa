using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace TestPlatform.Api.Data;

/// <summary>Raised when code tries to rewrite or remove recorded history (TM-05).</summary>
public class AppendOnlyViolationException(string message) : InvalidOperationException(message);

public class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public DbSet<TestEnvironment> Environments => Set<TestEnvironment>();
    public DbSet<Run> Runs => Set<Run>();
    public DbSet<TestCase> TestCases => Set<TestCase>();
    public DbSet<TestResult> TestResults => Set<TestResult>();
    public DbSet<Evidence> EvidenceFiles => Set<Evidence>();
    public DbSet<TestDataRecord> TestData => Set<TestDataRecord>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Enums as readable text instead of numbers.
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
        // SQLite has no timezone; every timestamp is written and read back as UTC.
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<DateTime?>().HaveConversion<NullableUtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<TestEnvironment>(e =>
        {
            e.ToTable("Environments");
            e.Property(x => x.Name).HasMaxLength(100).UseCollation("NOCASE");
            e.Property(x => x.BaseUrl).HasMaxLength(500);
            // Names are unique among active environments (case-insensitive).
            e.HasIndex(x => x.Name).IsUnique().HasFilter("IsArchived = 0");
            // At most one default: enforced by the database, not only by the API.
            e.HasIndex(x => x.IsDefault).IsUnique().HasFilter("IsDefault = 1");
        });

        b.Entity<Run>(e =>
        {
            e.Property(x => x.EnvironmentName).HasMaxLength(100);
            e.Property(x => x.BaseUrl).HasMaxLength(500);
            e.Property(x => x.Runner).HasMaxLength(50);
            e.Property(x => x.StatusReason).HasMaxLength(500);
            e.Property(x => x.CodeVersion).HasMaxLength(100);
            // An environment with runs cannot be deleted, only archived.
            e.HasOne(x => x.Environment).WithMany(x => x.Runs)
                .HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.EnvironmentId, x.CreatedAt });
        });

        b.Entity<TestCase>(e =>
        {
            e.Property(x => x.ExternalId).HasMaxLength(500);
            e.Property(x => x.Name).HasMaxLength(300);
            e.HasIndex(x => x.ExternalId).IsUnique();
        });

        b.Entity<TestResult>(e =>
        {
            e.Property(x => x.BugRef).HasMaxLength(50);
            e.HasOne(x => x.Run).WithMany(x => x.Results)
                .HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.TestCase).WithMany(x => x.Results)
                .HasForeignKey(x => x.TestCaseId).OnDelete(DeleteBehavior.Restrict);
            // A scenario appears once per run; history queries go by test case.
            e.HasIndex(x => new { x.RunId, x.TestCaseId }).IsUnique();
            e.HasIndex(x => x.TestCaseId);
        });

        b.Entity<Evidence>(e =>
        {
            e.ToTable("Evidence");
            e.Property(x => x.RelativePath).HasMaxLength(500);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.HasOne(x => x.TestResult).WithMany(x => x.Evidence)
                .HasForeignKey(x => x.TestResultId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TestDataRecord>(e =>
        {
            e.ToTable("TestData");
            e.Property(x => x.ExternalId).HasMaxLength(100);
            e.Property(x => x.ParentExternalId).HasMaxLength(100);
            e.Property(x => x.CleanupNote).HasMaxLength(500);
            e.HasOne(x => x.Run).WithMany()
                .HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.TestCase).WithMany()
                .HasForeignKey(x => x.TestCaseId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.CleanupStatus);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        EnforceAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    /// <summary>
    /// History is append-only (TM-05): runs, results, evidence and test-data records are never
    /// deleted, evidence is never changed, and a finished result is frozen. A result may still
    /// move Queued → Running → Finished while its run executes.
    /// </summary>
    private void EnforceAppendOnly()
    {
        foreach (EntityEntry entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Deleted &&
                entry.Entity is Run or TestResult or Evidence or TestDataRecord or TestCase)
            {
                throw new AppendOnlyViolationException(
                    $"{entry.Metadata.ClrType.Name} records are part of the history and cannot be deleted.");
            }

            if (entry.State != EntityState.Modified) continue;

            if (entry.Entity is Evidence)
                throw new AppendOnlyViolationException("Evidence is immutable once stored.");

            if (entry.Entity is TestResult &&
                Equals(entry.Property(nameof(TestResult.Status)).OriginalValue, ResultStatus.Finished))
            {
                throw new AppendOnlyViolationException("A finished result cannot be changed.");
            }
        }
    }

    private class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private class NullableUtcConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? v.Value.ToUniversalTime() : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
