using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence.Configurations;

// قيود الجدول تدعم قواعد التطبيق حتى عند تنافس أكثر من writer.
internal sealed class VideoConfiguration : IEntityTypeConfiguration<Video>
{
    public void Configure(EntityTypeBuilder<Video> entity)
    {
        entity.ToTable("Videos", t =>
        {
            t.HasCheckConstraint("CK_Video_State", "State IN ('Created','Uploading','Queued','Processing','Ready','Failed','Deleting','Deleted')");
            t.HasCheckConstraint("CK_Video_ReadyPointer", "State <> 'Ready' OR PublishedAttemptId IS NOT NULL");
            t.HasCheckConstraint("CK_Video_Bytes", "SourceByteCount IS NULL OR SourceByteCount >= 0");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.CreateIdempotencyKey).HasMaxLength(128);
        entity.HasIndex(x => x.CreateIdempotencyKey).IsUnique();
        entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
        entity.Property(x => x.State).HasConversion<string>();
        entity.Property(x => x.Stage).HasConversion<string>();
        // Revision is application-managed. EF tracked updates use it as a concurrency token, while
        // ExecuteUpdate operations must supply their own state/revision predicates and increments.
        entity.Property(x => x.Revision).IsConcurrencyToken();
        entity.HasIndex(x => new { x.CreatedAtUnixMs, x.Id });
        entity.HasOne<ProcessingAttempt>().WithMany().HasForeignKey(x => x.PublishedAttemptId).OnDelete(DeleteBehavior.Restrict);

    }
}
