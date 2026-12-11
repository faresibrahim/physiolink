using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class TemplateFeedbackConfiguration : IEntityTypeConfiguration<TemplateFeedback>
    {
        public void Configure(EntityTypeBuilder<TemplateFeedback> builder)
        {
            builder.ToTable("TemplateFeedback");
            builder.HasKey(f => f.TemplateFeedbackId);

            // Set in the constructor.
            builder.Property(f => f.TemplateFeedbackId).ValueGeneratedNever();

            builder.Property(f => f.TemplateKey)
                .HasMaxLength(TemplateFeedback.MaxKeyLength)
                .IsRequired();

            builder.Property(f => f.SectionKey)
                .HasMaxLength(TemplateFeedback.MaxKeyLength);

            builder.Property(f => f.Message)
                .HasMaxLength(TemplateFeedback.MaxMessageLength)
                .IsRequired();

            builder.HasOne<Clinic>()
                .WithMany()
                .HasForeignKey(f => f.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            // Read per form in pgAdmin: "what did therapists say about soap_note v1?"
            builder.HasIndex(f => new { f.TemplateKey, f.TemplateVersion });
        }
    }
}
