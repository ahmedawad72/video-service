using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VideoService.Core;

namespace VideoService.Infrastructure.Persistence.Configurations;

// قيود الجدول تدعم قواعد التطبيق حتى عند تنافس أكثر من writer.
internal sealed class ProcessingAttemptConfiguration : IEntityTypeConfiguration<ProcessingAttempt>
{
    public void Configure(EntityTypeBuilder<ProcessingAttempt> entity)
    {
        entity.ToTable("ProcessingAttempts", t => t.HasCheckConstraint("CK_Attempt_Number", "AttemptNumber > 0"));
        entity.HasKey(x => x.Id);
        entity.HasOne<ProcessingJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        // Preserve distinct attempt history and prevent two attempts from sharing one final prefix.
        entity.HasIndex(x => new { x.JobId, x.AttemptNumber }).IsUnique();
        entity.HasIndex(x => x.OutputPrefix).IsUnique();

    }
}
