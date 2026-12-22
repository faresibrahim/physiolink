using Microsoft.EntityFrameworkCore;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// Throwaway clinics for the DB tests. xUnit runs test classes in parallel, and two
// checkouts can run the suite against the same dev database at once. So a test that
// writes brings its own clinics and deletes only those: it never adds to, borrows
// from or cleans up in the seeded clinics or another test's clinic.
internal static class TestClinic
{
    public static Clinic New(Guid clinicId, string name) =>
        new(name, "Addr", "+970599300001", $"{clinicId:N}@example.test", isActive: true) { ClinicId = clinicId };

    // Removes the clinics and every row a booking, patient or exercise test can have
    // put in them. Raw SQL so soft-deleted rows (hidden by the query filter) go too.
    public static async Task RemoveAsync(PhysioLinkDbContext db, params Guid[] clinicIds)
    {
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "ClinicalNoteAddenda" WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "ClinicalNotes" WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "PatientAttachments" WHERE "ClinicId" = ANY({clinicIds})""");
        // Break the self-reference first so the order appointments go in doesn't matter.
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "Appointments" SET "RescheduleOfAppointmentId" = NULL WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "Appointments" WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "AppointmentSlots" WHERE "ClinicId" = ANY({clinicIds})""");
        // Takes the exercise completions with it (cascade).
        await db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "ExerciseAssignments" WHERE "PatientId" IN (SELECT "PatientId" FROM "Patients" WHERE "ClinicId" = ANY({clinicIds}))""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "Patients" WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "ProfilePhotos" WHERE "ClinicId" = ANY({clinicIds})""");
        // Takes the sign-in sessions with it (cascade), as do the users.
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "ClinicProfiles" WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "Users" WHERE "ClinicId" = ANY({clinicIds})""");
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "Therapists" WHERE "ClinicId" = ANY({clinicIds})""");
        // Takes the assistant usage rows with it (cascade). Not deleted by name: tests that
        // don't start the API can run before the migration that adds that table.
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "Clinics" WHERE "ClinicId" = ANY({clinicIds})""");
    }
}
