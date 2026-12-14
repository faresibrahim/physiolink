using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Data.Configurations
{
    public class AuthSessionConfiguration : IEntityTypeConfiguration<AuthSession>
    {
        public void Configure(EntityTypeBuilder<AuthSession> builder)
        {
            builder.ToTable("AuthSessions");

            builder.HasKey(s => s.AuthSessionId);

            // Set in the constructor.
            builder.Property(s => s.AuthSessionId).ValueGeneratedNever();

            builder.Property(s => s.TokenHash)
                .HasMaxLength(AuthSession.TokenHashLength)
                .IsRequired();

            builder.Property(s => s.PreviousTokenHash)
                .HasMaxLength(AuthSession.TokenHashLength);

            builder.HasIndex(s => s.TokenHash).IsUnique();
            builder.HasIndex(s => s.PreviousTokenHash);

            // A session means nothing without its login or profile.
            builder.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(s => s.ApplicationUserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne<ClinicProfile>()
                .WithMany()
                .HasForeignKey(s => s.ClinicProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
