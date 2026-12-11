using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class ClinicalNoteConfiguration : IEntityTypeConfiguration<ClinicalNote>
    {
        public void Configure(EntityTypeBuilder<ClinicalNote> builder)
        {
            builder.ToTable("ClinicalNotes", t =>
                t.HasCheckConstraint("CK_ClinicalNotes_PainScore", "\"PainScore\" IS NULL OR \"PainScore\" BETWEEN 0 AND 10"));

            builder.HasKey(n => n.ClinicalNoteId);

            // The id is set in the constructor. Never let EF treat a new note (or one
            // reached through a navigation) as an existing row because its key is set.
            builder.Property(n => n.ClinicalNoteId).ValueGeneratedNever();

            // Strings, unlike the older int-backed enums, so a reorder can never change
            // what a stored note is and rows read clearly in pgAdmin.
            builder.Property(n => n.NoteType)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            builder.Property(n => n.Status)
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();

            builder.Property(n => n.TemplateKey)
                .HasMaxLength(50)
                .IsRequired();

            builder.Property(n => n.VisitDate)
                .HasColumnType("date");

            builder.Property(n => n.Content)
                .HasColumnType("jsonb")
                .IsRequired();

            // Npgsql maps a uint row version to the xmin system column: no real column
            // is added, and every UPDATE checks it.
            builder.Property(n => n.Version)
                .IsRowVersion();

            builder.HasOne(n => n.Patient)
                .WithMany()
                .HasForeignKey(n => n.PatientId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Property(n => n.TherapistName)
                .HasMaxLength(ClinicalNote.MaxTherapistNameLength)
                .IsRequired();

            builder.Property(n => n.SignedByTherapistName)
                .HasMaxLength(ClinicalNote.MaxTherapistNameLength);

            builder.HasOne<Therapist>()
                .WithMany()
                .HasForeignKey(n => n.TherapistId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<Therapist>()
                .WithMany()
                .HasForeignKey(n => n.SignedByTherapistId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(n => n.Appointment)
                .WithMany()
                .HasForeignKey(n => n.AppointmentId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(n => n.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasMany(n => n.Addenda)
                .WithOne(a => a.ClinicalNote)
                .HasForeignKey(a => a.ClinicalNoteId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Navigation(n => n.Addenda)
                .HasField("_addenda")
                .UsePropertyAccessMode(PropertyAccessMode.Field);

            // The patient's notes, newest visit first.
            builder.HasIndex(n => new { n.ClinicId, n.PatientId, n.VisitDate })
                .IsDescending(false, false, true)
                .HasDatabaseName("IX_ClinicalNotes_ClinicId_PatientId_VisitDate");

            // One live note per appointment. Filtered so a deleted draft doesn't block
            // writing a new note for the same appointment.
            builder.HasIndex(n => n.AppointmentId)
                .IsUnique()
                .HasFilter("\"AppointmentId\" IS NOT NULL AND \"IsDeleted\" = false");
        }
    }
}
