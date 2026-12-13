using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Infrastructure.Data
{
    public class DbSeeder
    {
        private static readonly Guid Clinic1Id = new Guid("11111111-1111-1111-1111-111111111111");
        private static readonly Guid Clinic2Id = new Guid("22222222-2222-2222-2222-222222222222");

        private static readonly Guid C1T1Id = new Guid("11111111-1111-1111-1111-100000000001");
        private static readonly Guid C1T2Id = new Guid("11111111-1111-1111-1111-100000000002");
        private static readonly Guid C1T3Id = new Guid("11111111-1111-1111-1111-100000000003");

        private static readonly Guid C2T1Id = new Guid("22222222-2222-2222-2222-200000000001");
        private static readonly Guid C2T2Id = new Guid("22222222-2222-2222-2222-200000000002");
        private static readonly Guid C2T3Id = new Guid("22222222-2222-2222-2222-200000000003");

        public static async Task SeedAsync(IServiceProvider service)
        {
            using var scope = service.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<PhysioLinkDbContext>();
            var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<ApplicationUser>>();

            if (!context.Users.IgnoreQueryFilters().Any())
            {
                var hashedPassword = passwordHasher.HashPassword(null!, "test@123");
                var therapist = new ApplicationUser(
                    firstName: "Fares",
                    lastName: "Ibrahim",
                    email: "fares.a.ibrahim@gmail.com",
                    passwordHash: hashedPassword,
                    role: "ClinicAdmin",
                    clinicId: Clinic1Id
                );
                context.Users.Add(therapist);
                await context.SaveChangesAsync();
            }

            if (!context.Exercises.IgnoreQueryFilters().Any())
            {
                context.Exercises.AddRange(
                    new Exercise(name: "Knee Extension", reps: 15, sets: 3, durationMinutes: 10,
                        description: "Sit on a chair and slowly extend your knee to full straightness, hold for 2 seconds, then lower.",
                        difficulty: DifficultyLevel.Moderate, category: ExerciseCategory.Knee,
                        descriptionAr: "اجلس على كرسي ومد ركبتك ببطء حتى تصبح مستقيمة تماماً، اثبت لمدة ثانيتين، ثم أنزلها."),
                    new Exercise(name: "Hip Abduction", reps: 12, sets: 3, durationMinutes: 15,
                        description: "Lie on your side and raise your top leg to 45 degrees, hold for 3 seconds, then lower slowly.",
                        difficulty: DifficultyLevel.Easy, category: ExerciseCategory.Hip,
                        descriptionAr: "استلقِ على جانبك وارفع الساق العليا إلى زاوية 45 درجة، اثبت لمدة ثلاث ثوانٍ، ثم أنزلها ببطء."),
                    new Exercise(name: "Single Leg Balance", reps: 10, sets: 4, durationMinutes: 20,
                        description: "Stand on one leg with slight knee bend, maintain balance for 30 seconds, switch legs.",
                        difficulty: DifficultyLevel.Hard, category: ExerciseCategory.Ankle,
                        descriptionAr: "قف على ساق واحدة مع ثني الركبة قليلاً، حافظ على توازنك لمدة 30 ثانية، ثم بدّل الساق.")
                    {
                        // Local demo clip served from the admin panel's wwwroot/images.
                        VideoUrl = "/images/DSC_6589.MOV"
                    }
                );
                await context.SaveChangesAsync();
            }

            // Backfill the demo video on the balance exercise so databases seeded
            // before the video was added can still exercise the admin video player.
            var balanceExercise = await context.Exercises.IgnoreQueryFilters()
                .FirstOrDefaultAsync(e => e.Name == "Single Leg Balance");
            if (balanceExercise != null && string.IsNullOrWhiteSpace(balanceExercise.VideoUrl))
            {
                balanceExercise.VideoUrl = "/images/DSC_6589.MOV";
                await context.SaveChangesAsync();
            }

            // Backfill the Arabic steps on the seeded exercises so databases seeded
            // before the translation column existed still show Arabic instructions.
            var arabicDescriptions = new Dictionary<string, string>
            {
                ["Knee Extension"]     = "اجلس على كرسي ومد ركبتك ببطء حتى تصبح مستقيمة تماماً، اثبت لمدة ثانيتين، ثم أنزلها.",
                ["Hip Abduction"]      = "استلقِ على جانبك وارفع الساق العليا إلى زاوية 45 درجة، اثبت لمدة ثلاث ثوانٍ، ثم أنزلها ببطء.",
                ["Single Leg Balance"] = "قف على ساق واحدة مع ثني الركبة قليلاً، حافظ على توازنك لمدة 30 ثانية، ثم بدّل الساق.",
            };

            var untranslated = await context.Exercises.IgnoreQueryFilters()
                .Where(e => e.DescriptionAr == null && arabicDescriptions.Keys.Contains(e.Name))
                .ToListAsync();
            if (untranslated.Count > 0)
            {
                foreach (var exercise in untranslated)
                {
                    exercise.DescriptionAr = arabicDescriptions[exercise.Name];
                }
                await context.SaveChangesAsync();
            }

            if (!context.Patients.IgnoreQueryFilters().Any(p => p.Email == "john.smith@example.com"))
            {
                var hashedPassword = passwordHasher.HashPassword(null!, "patient@123");
                var patientUser = new ApplicationUser(
                    firstName: "John",
                    lastName: "Smith",
                    email: "john.smith@example.com",
                    passwordHash: hashedPassword,
                    role: "Patient",
                    clinicId: Clinic1Id
                )
                { Username = "john.smith" };
                context.Users.Add(patientUser);

                var patient = new Patient(
                    firstName: "John",
                    lastName: "Smith",
                    phoneNumber: "+970599111111",
                    applicationUserId: patientUser.ApplicationUserId,
                    username: "john.smith",
                    email: "john.smith@example.com",
                    diagnosis: "Knee injury"
                );
                patient.ClinicId = Clinic1Id;
                context.Patients.Add(patient);
                await context.SaveChangesAsync();

                var therapist = await context.Users.IgnoreQueryFilters().FirstAsync(u => u.Email == "fares.a.ibrahim@gmail.com");
                var exercises = await context.Exercises.OrderBy(e => e.Name).Take(3).ToListAsync();

                foreach (var exercise in exercises)
                {
                    context.ExerciseAssignments.Add(new ExerciseAssignment(
                        therapistName: therapist.FirstName + " " + therapist.LastName,
                        patientId: patient.PatientId,
                        exerciseId: exercise.ExerciseId,
                        sets: exercise.Sets,
                        reps: exercise.Reps,
                        durationMinutes: exercise.DurationMinutes,
                        frequencyPerWeek: 3,
                        frequencyPerDay: null,
                        assignedAt: DateTime.UtcNow
                    ));
                }
                await context.SaveChangesAsync();
            }
            else
            {
                var johnSmith = await context.Patients.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(p => p.Email == "john.smith@example.com");
                if (johnSmith != null && johnSmith.ClinicId == Guid.Empty)
                {
                    johnSmith.ClinicId = Clinic1Id;
                    await context.SaveChangesAsync();
                }

                
                if (johnSmith != null)
                {
                    var hasAssignments = await context.ExerciseAssignments
                        .IgnoreQueryFilters()
                        .AnyAsync(ea => ea.PatientId == johnSmith.PatientId);

                    if (!hasAssignments)
                    {
                        var therapist = await context.Users.IgnoreQueryFilters().FirstAsync(u => u.Email == "fares.a.ibrahim@gmail.com");
                        var exercises = await context.Exercises.OrderBy(e => e.Name).Take(3).ToListAsync();

                        foreach (var exercise in exercises)
                        {
                            context.ExerciseAssignments.Add(new ExerciseAssignment(
                                therapistName: therapist.FirstName + " " + therapist.LastName,
                                patientId: johnSmith.PatientId,
                                exerciseId: exercise.ExerciseId,
                                sets: exercise.Sets,
                                reps: exercise.Reps,
                                durationMinutes: exercise.DurationMinutes,
                                frequencyPerWeek: 3,
                                frequencyPerDay: null,
                                assignedAt: DateTime.UtcNow
                            ));
                        }
                        await context.SaveChangesAsync();
                    }
                }
            }

            if (!context.Clinics.IgnoreQueryFilters().Any(c => c.ClinicId == Clinic2Id))
            {
                var clinic2 = new Clinic("PhysioPlus Center", "456 Health Ave", "+97000000002", "clinic2@physiolink.com", true);
                clinic2.ClinicId = Clinic2Id;
                context.Clinics.Add(clinic2);
                await context.SaveChangesAsync();
            }

            // Guarantee every clinic has a usable operating-hours window so the slot
            // grid always renders (spec D11 / 1.5). Clinics seeded before these
            // columns existed default to 0/0 — normalize those to 8:00–18:00.
            var clinicsMissingHours = await context.Clinics.IgnoreQueryFilters()
                .Where(c => c.CloseHour <= c.OpenHour)
                .ToListAsync();
            if (clinicsMissingHours.Count > 0)
            {
                foreach (var clinic in clinicsMissingHours)
                {
                    clinic.OpenHour = 8;
                    clinic.CloseHour = 18;
                }
                await context.SaveChangesAsync();
            }

            if (!context.Therapists.IgnoreQueryFilters().Any())
            {
                var t1 = new Therapist(Clinic1Id, "Sarah", "Johnson", "sarah.johnson@clinic1.com", "+970599200001", "Orthopedic Physiotherapy", true);
                t1.TherapistId = C1T1Id;
                var t2 = new Therapist(Clinic1Id, "Michael", "Brown", "michael.brown@clinic1.com", "+970599200002", "Sports Rehabilitation", true);
                t2.TherapistId = C1T2Id;
                var t3 = new Therapist(Clinic1Id, "Emily", "Davis", "emily.davis@clinic1.com", "+970599200003", "Neurological Physiotherapy", true);
                t3.TherapistId = C1T3Id;

                var t4 = new Therapist(Clinic2Id, "James", "Wilson", "james.wilson@clinic2.com", "+970599200004", "Pediatric Physiotherapy", true);
                t4.TherapistId = C2T1Id;
                var t5 = new Therapist(Clinic2Id, "Linda", "Martinez", "linda.martinez@clinic2.com", "+970599200005", "Geriatric Physiotherapy", true);
                t5.TherapistId = C2T2Id;
                var t6 = new Therapist(Clinic2Id, "Robert", "Taylor", "robert.taylor@clinic2.com", "+970599200006", "Post-Surgical Rehabilitation", true);
                t6.TherapistId = C2T3Id;

                var therapists = new[] { t1, t2, t3, t4, t5, t6 };
                context.Therapists.AddRange(therapists);
                // On a fresh database this runs after the migration that gave existing
                // therapists their profiles.
                context.ClinicProfiles.AddRange(therapists.Select(ClinicProfile.ForTherapist));
                await context.SaveChangesAsync();
            }

            if (!context.Patients.IgnoreQueryFilters().Any(p => p.Email == "alice.cooper@example.com"))
            {
                var c1Users = new[]
                {
                    new ApplicationUser("Alice", "Cooper", "alice.cooper@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic1Id) { Username = "alice.cooper" },
                    new ApplicationUser("Bob", "Williams", "bob.williams@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic1Id) { Username = "bob.williams" },
                    new ApplicationUser("Carol", "Jones", "carol.jones@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic1Id) { Username = "carol.jones" },
                    new ApplicationUser("David", "Lee", "david.lee@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic1Id) { Username = "david.lee" },
                };
                context.Users.AddRange(c1Users);
                await context.SaveChangesAsync();

                var c1Patients = new[]
                {
                    new Patient("Alice", "Cooper", "+970599300001", c1Users[0].ApplicationUserId, "alice.cooper", "alice.cooper@example.com", "Shoulder impingement") { ClinicId = Clinic1Id, TherapistId = C1T1Id },
                    new Patient("Bob", "Williams", "+970599300002", c1Users[1].ApplicationUserId, "bob.williams", "bob.williams@example.com", "Lower back pain") { ClinicId = Clinic1Id, TherapistId = C1T2Id },
                    new Patient("Carol", "Jones", "+970599300003", c1Users[2].ApplicationUserId, "carol.jones", "carol.jones@example.com", "ACL recovery") { ClinicId = Clinic1Id, TherapistId = C1T3Id },
                    new Patient("David", "Lee", "+970599300004", c1Users[3].ApplicationUserId, "david.lee", "david.lee@example.com", "Rotator cuff tear") { ClinicId = Clinic1Id, TherapistId = C1T1Id },
                };
                context.Patients.AddRange(c1Patients);
                await context.SaveChangesAsync();
            }

            if (!context.Patients.IgnoreQueryFilters().Any(p => p.Email == "emma.clark@example.com"))
            {
                var c2Users = new[]
                {
                    new ApplicationUser("Emma", "Clark", "emma.clark@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic2Id) { Username = "emma.clark" },
                    new ApplicationUser("Frank", "Lewis", "frank.lewis@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic2Id) { Username = "frank.lewis" },
                    new ApplicationUser("Grace", "Hall", "grace.hall@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic2Id) { Username = "grace.hall" },
                    new ApplicationUser("Henry", "Young", "henry.young@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic2Id) { Username = "henry.young" },
                    new ApplicationUser("Iris", "King", "iris.king@example.com", passwordHasher.HashPassword(null!, "patient@123"), "Patient", Clinic2Id) { Username = "iris.king" },
                };
                context.Users.AddRange(c2Users);
                await context.SaveChangesAsync();

                var c2Patients = new[]
                {
                    new Patient("Emma", "Clark", "+970599400001", c2Users[0].ApplicationUserId, "emma.clark", "emma.clark@example.com", "Hip fracture recovery") { ClinicId = Clinic2Id, TherapistId = C2T1Id },
                    new Patient("Frank", "Lewis", "+970599400002", c2Users[1].ApplicationUserId, "frank.lewis", "frank.lewis@example.com", "Cerebral palsy") { ClinicId = Clinic2Id, TherapistId = C2T1Id },
                    new Patient("Grace", "Hall", "+970599400003", c2Users[2].ApplicationUserId, "grace.hall", "grace.hall@example.com", "Chronic back pain") { ClinicId = Clinic2Id, TherapistId = C2T2Id },
                    new Patient("Henry", "Young", "+970599400004", c2Users[3].ApplicationUserId, "henry.young", "henry.young@example.com", "Post-knee replacement") { ClinicId = Clinic2Id, TherapistId = C2T3Id },
                    new Patient("Iris", "King", "+970599400005", c2Users[4].ApplicationUserId, "iris.king", "iris.king@example.com", "Ankle sprain") { ClinicId = Clinic2Id, TherapistId = C2T2Id },
                };
                context.Patients.AddRange(c2Patients);
                await context.SaveChangesAsync();
            }
        }
    }
}
