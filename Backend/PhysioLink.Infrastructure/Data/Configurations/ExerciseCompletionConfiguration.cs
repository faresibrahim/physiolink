using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class ExerciseCompletionConfiguration : IEntityTypeConfiguration<ExerciseCompletion>
    {
        public void Configure(EntityTypeBuilder<ExerciseCompletion> builder)
        {
            builder.ToTable("ExerciseCompletions");
            builder.HasKey(c => c.ExerciseCompletionId);

            builder.Property(c => c.PatientId).IsRequired();
            builder.Property(c => c.Day).IsRequired();
            builder.Property(c => c.Rating).IsRequired();
            builder.Property(c => c.CompletedAt).IsRequired();

            // Assignments are soft-deleted, so this cascade only fires on a real
            // hard delete. The filtered required navigation is fine: completions
            // are always queried by PatientId, never through the assignment.
            builder.HasOne(c => c.ExerciseAssignment)
                .WithMany()
                .HasForeignKey(c => c.ExerciseAssignmentId)
                .OnDelete(DeleteBehavior.Cascade);

            // At most one log per assignment per clinic day.
            builder.HasIndex(c => new { c.ExerciseAssignmentId, c.Day }).IsUnique();

            // The app reads a patient's recent history by day range.
            builder.HasIndex(c => new { c.PatientId, c.Day });
        }
    }
}
