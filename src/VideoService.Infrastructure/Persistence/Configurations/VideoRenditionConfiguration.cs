using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence.Configurations;

// قيود الجدول تدعم قواعد التطبيق حتى عند تنافس أكثر من writer.
internal sealed class VideoRenditionConfiguration : IEntityTypeConfiguration<VideoRendition>
{
    public void Configure(EntityTypeBuilder<VideoRendition> entity)
    {
        entity.ToTable("VideoRenditions", t => t.HasCheckConstraint("CK_Rendition_Dimensions", "Width > 0 AND Height > 0 AND Width % 2 = 0 AND Height % 2 = 0 AND OutputBytes >= 0 AND VideoBitrateTarget > 0"));
        entity.HasKey(x => x.Id);
        entity.HasOne<ProcessingAttempt>().WithMany().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.AttemptId, x.Width, x.Height }).IsUnique();

    }
}
