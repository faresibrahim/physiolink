using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class ClinicalNoteAddendumConfiguration : IEntityTypeConfiguration<ClinicalNoteAddendum>
    {
        public void Configure(EntityTypeBuilder<ClinicalNoteAddendum> builder)
        {
            builder.ToTable("ClinicalNoteAddenda");
            builder.HasKey(a => a.ClinicalNoteAddendumId);

            // Set in the constructor; a new addendum found through ClinicalNote.Addenda
            // must be inserted, not treated as an existing row.
            builder.Property(a => a.ClinicalNoteAddendumId).ValueGeneratedNever();

            builder.Property(a => a.Text)
                .HasMaxLength(ClinicalNoteAddendum.MaxTextLength)
                .IsRequired();

            builder.Property(a => a.TherapistName)
                .HasMaxLength(ClinicalNote.MaxTherapistNameLength)
                .IsRequired();

            builder.HasOne<Therapist>()
                .WithMany()
                .HasForeignKey(a => a.TherapistId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(a => a.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            // The ClinicalNote relationship and its ClinicalNoteId index are configured
            // in ClinicalNoteConfiguration.
        }
    }
}
