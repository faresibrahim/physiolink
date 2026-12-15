using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class PatientAssignmentHistoryConfiguration : IEntityTypeConfiguration<PatientAssignmentHistory>
    {
        public void Configure(EntityTypeBuilder<PatientAssignmentHistory> builder)
        {
            builder.ToTable("PatientAssignmentHistory");
            builder.HasKey(h => h.PatientAssignmentHistoryId);

            builder.Property(h => h.FromTherapistName).HasMaxLength(201);
            builder.Property(h => h.ToTherapistName).HasMaxLength(201);

            // Hard-deleting a patient takes the history with it. The therapists and the
            // profile are not foreign keys on purpose: the names are snapshots and the
            // history must outlive them.
            builder.HasOne<Patient>()
                .WithMany()
                .HasForeignKey(h => h.PatientId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(h => h.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(h => new { h.PatientId, h.ReassignedAtUtc });
        }
    }
}
