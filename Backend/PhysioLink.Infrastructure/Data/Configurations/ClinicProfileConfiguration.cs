using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class ClinicProfileConfiguration : IEntityTypeConfiguration<ClinicProfile>
    {
        public void Configure(EntityTypeBuilder<ClinicProfile> builder)
        {
            // A therapist profile always has its therapist; no other role ever has one.
            builder.ToTable("ClinicProfiles", t =>
                t.HasCheckConstraint("CK_ClinicProfiles_Role_TherapistId",
                    $"(\"Role\" = '{ProfileRoles.Therapist}') = (\"TherapistId\" IS NOT NULL)"));

            builder.HasKey(p => p.ClinicProfileId);

            // Set in the constructor.
            builder.Property(p => p.ClinicProfileId).ValueGeneratedNever();

            builder.Property(p => p.DisplayName)
                .HasMaxLength(ClinicProfile.MaxDisplayNameLength)
                .IsRequired();

            builder.Property(p => p.Role)
                .HasMaxLength(ClinicProfile.MaxRoleLength)
                .IsRequired();

            builder.Property(p => p.SecretHash)
                .HasMaxLength(ClinicProfile.MaxSecretHashLength);

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(p => p.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<Therapist>()
                .WithMany()
                .HasForeignKey(p => p.TherapistId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasIndex(p => new { p.ClinicId, p.Role });

            // One profile per therapist, ever: profiles are deactivated, not replaced.
            builder.HasIndex(p => p.TherapistId)
                .IsUnique()
                .HasFilter("\"TherapistId\" IS NOT NULL");
        }
    }
}
