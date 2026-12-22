using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// Runs the real AddClinicProfiles migration over existing therapists, in a database
// of its own on the same server as TestDb, dropped afterwards. The dev data isn't
// touched. The login needs the right to create databases.
public class ClinicProfileBackfillTests
{
    [Fact]
    public async Task EveryTherapistWhoHasNotLeft_GetsOneProfile_WithNoPin()
    {
        var connection = new NpgsqlConnectionStringBuilder(TestDb.ConnectionString)
        {
            Database = $"physiolink_backfill_test_{Guid.NewGuid():N}",
            Pooling = false
        }.ConnectionString;

        var clinicId = Guid.NewGuid();
        PhysioLinkDbContext Context() => new(
            new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(connection).EnableServiceProviderCaching(false).Options,
            new FakeClinicService(clinicId));

        Therapist New(string firstName, string lastName, bool isActive, bool isDeleted = false) =>
            new(clinicId, firstName, lastName, $"{Guid.NewGuid():N}@example.test", "+970599400001", "Test", isActive)
            {
                IsDeleted = isDeleted
            };

        var working = New("Dana", "Saleh", isActive: true);
        var onLeave = New("Omar ", " Nasser", isActive: false);
        var longName = New(new string('a', 100), new string('b', 100), isActive: true);
        var left = New("Left", "Already", isActive: true, isDeleted: true);

        try
        {
            await using (var db = Context())
            {
                await db.GetService<IMigrator>().MigrateAsync("AddClinicLogos"); // the version before

                // In SQL: today's Clinic has columns that this older version doesn't.
                var now = DateTime.UtcNow;
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO "Clinics" ("ClinicId", "Name", "Address", "PhoneNumber", "Email", "IsActive",
                                           "OpenHour", "CloseHour", "CreatedAt", "UpdatedAt", "IsDeleted")
                    VALUES ({clinicId}, 'Backfill Test', 'Addr', '+970599400002', 'clinic@example.test', true,
                            8, 20, {now}, {now}, false)
                    """);
                db.Therapists.AddRange(working, onLeave, longName, left);
                await db.SaveChangesAsync();

                await db.Database.MigrateAsync();
            }

            await using var check = Context();
            var profiles = await check.ClinicProfiles.IgnoreQueryFilters()
                .Where(p => p.ClinicId == clinicId)
                .ToListAsync();

            Assert.Equal(
                new[] { working, onLeave, longName }.Select(t => (Guid?)t.TherapistId).Order(),
                profiles.Select(p => p.TherapistId).Order());
            Assert.Equal("Dana Saleh", profiles.Single(p => p.TherapistId == working.TherapistId).DisplayName);
            Assert.Equal("Omar Nasser", profiles.Single(p => p.TherapistId == onLeave.TherapistId).DisplayName);
            Assert.Equal(201, profiles.Single(p => p.TherapistId == longName.TherapistId).DisplayName.Length);
            Assert.All(profiles, p =>
            {
                Assert.Equal(ProfileRoles.Therapist, p.Role);
                Assert.Null(p.SecretHash);
                Assert.False(p.MustChangeSecret);
                Assert.True(p.IsActive);
                Assert.False(p.IsDeleted);
                Assert.Equal(1, p.SecretVersion);
                Assert.Equal(0, p.FailedAttempts);
                Assert.Null(p.LockedUntilUtc);
                Assert.Equal(DateTimeKind.Utc, p.CreatedAt.Kind);
            });
        }
        finally
        {
            await using var db = Context();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
