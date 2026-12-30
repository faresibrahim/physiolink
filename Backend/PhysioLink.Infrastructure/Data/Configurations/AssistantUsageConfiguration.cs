using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class AssistantUsageConfiguration : IEntityTypeConfiguration<AssistantUsage>
    {
        // AssistantUsageService writes this table with SQL: keep the names in step.
        public const string Table = "AssistantUsage";

        public void Configure(EntityTypeBuilder<AssistantUsage> builder)
        {
            builder.ToTable(Table);

            builder.HasKey(u => u.AssistantUsageId);
            builder.Property(u => u.AssistantUsageId).ValueGeneratedNever();

            // A default, because the other upserts don't name this column.
            builder.Property(u => u.SpeechCharacters).HasDefaultValue(0L);

            // The upserts' ON CONFLICT target. Not filtered: rows are never deleted.
            builder.HasIndex(u => new { u.ClinicId, u.Day }).IsUnique();

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(u => u.ClinicId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
