using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence.Configurations;

// قيود الجدول تدعم قواعد التطبيق حتى عند تنافس أكثر من writer.
internal sealed class ProcessingJobConfiguration : IEntityTypeConfiguration<ProcessingJob>
{
    public void Configure(EntityTypeBuilder<ProcessingJob> entity)
    {
        entity.ToTable("ProcessingJobs", t =>
        {
            t.HasCheckConstraint("CK_Job_Status", "Status IN ('Pending','Running','Succeeded','Failed')");
            t.HasCheckConstraint("CK_Job_Kind", "Kind IN ('Transcode','Cleanup')");
            t.HasCheckConstraint("CK_Job_Attempts", "AttemptCount >= 0 AND MaxAttempts > 0 AND AttemptCount <= MaxAttempts");
            t.HasCheckConstraint("CK_Job_Lease", "Status <> 'Running' OR (LeaseToken IS NOT NULL AND LeaseExpiresAtUnixMs IS NOT NULL)");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Kind).HasConversion<string>();
        entity.Property(x => x.Status).HasConversion<string>();
        entity.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Restrict);
        // Enforce at most one Pending or Running job per video/kind even when requests race.
        entity.HasIndex(x => new { x.VideoId, x.Kind }).IsUnique()
            .HasFilter("Status IN ('Pending','Running')");
        entity.HasIndex(x => new { x.Status, x.AvailableAtUnixMs });

    }
}
