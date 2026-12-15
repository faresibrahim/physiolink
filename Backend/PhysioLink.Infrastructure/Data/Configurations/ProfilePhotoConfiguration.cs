using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class ProfilePhotoConfiguration : IEntityTypeConfiguration<ProfilePhoto>
    {
        public void Configure(EntityTypeBuilder<ProfilePhoto> builder)
        {
            builder.ToTable("ProfilePhotos");
            builder.HasKey(p => p.ProfilePhotoId);

            builder.Property(p => p.ProfilePhotoId).ValueGeneratedNever();

            builder.Property(p => p.ContentType)
                .IsRequired()
                .HasMaxLength(50);

            builder.Property(p => p.Content)
                .IsRequired();

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(p => p.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<ClinicProfile>()
                .WithMany()
                .HasForeignKey(p => p.ClinicProfileId)
                .OnDelete(DeleteBehavior.Restrict);

            // One live photo per profile. A removed photo stays as a soft-deleted row.
            builder.HasIndex(p => p.ClinicProfileId)
                .IsUnique()
                .HasFilter("\"IsDeleted\" = false");
        }
    }
}
