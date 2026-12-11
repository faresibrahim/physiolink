using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class ClinicLogoConfiguration : IEntityTypeConfiguration<ClinicLogo>
    {
        public void Configure(EntityTypeBuilder<ClinicLogo> builder)
        {
            builder.ToTable("ClinicLogos");
            builder.HasKey(l => l.ClinicLogoId);

            builder.Property(l => l.ContentType)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(l => l.Content)
                .IsRequired();

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(l => l.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            // One live logo per clinic. A removed logo stays as a soft-deleted row.
            builder.HasIndex(l => l.ClinicId)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = false");
        }
    }
}
