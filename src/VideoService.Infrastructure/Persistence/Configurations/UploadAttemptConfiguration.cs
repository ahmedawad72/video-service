using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence.Configurations;

// قيود الجدول تدعم قواعد التطبيق حتى عند تنافس أكثر من writer.
internal sealed class UploadAttemptConfiguration : IEntityTypeConfiguration<UploadAttempt>
{
    public void Configure(EntityTypeBuilder<UploadAttempt> entity)
    {
        entity.ToTable("UploadAttempts", t =>
        {
            t.HasCheckConstraint("CK_Upload_State", "State IN ('Receiving','Finalized','Abandoned')");
            t.HasCheckConstraint("CK_Upload_Bytes", "BytesReceived >= 0");
        });
        entity.HasKey(x => x.Id);
        entity.Property(x => x.State).HasConversion<string>();
        entity.HasOne<Video>().WithMany().HasForeignKey(x => x.VideoId).OnDelete(DeleteBehavior.Restrict);
        // Only one Receiving upload reservation may exist for a video at a time.
        entity.HasIndex(x => x.VideoId).IsUnique().HasFilter("State = 'Receiving'");
    }
}
