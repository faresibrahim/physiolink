namespace PhysioLink.Domain.Entities
{
    // Who is using the admin panel, picked after the shared clinic login and unlocked
    // with a secret: a 6-digit PIN for a therapist, a password for an owner.
    //
    // Never hard-deleted, so records keep pointing at who made them. A therapist who
    // left has an inactive profile. Therapist.IsActive = false only means on leave and
    // doesn't touch the profile.
    public class ClinicProfile : ClinicScopedEntity
    {
        // A therapist's first and last name (100 each) and the space between them.
        public const int MaxDisplayNameLength = 201;
        public const int MaxRoleLength = 20;
        public const int MaxSecretHashLength = 256;

        // Wrong attempts in a row that lock the profile.
        public const int MaxFailedAttempts = 5;

        // How long an owner stays locked. Timed, so a therapist can't lock the owner out
        // on purpose.
        public static readonly TimeSpan OwnerLockout = TimeSpan.FromMinutes(15);

        // LockedUntilUtc for a therapist: locked until the owner unlocks or resets.
        // Postgres stores it as "infinity".
        public static readonly DateTime LockedUntilOwnerUnlocks =
            DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);

        public Guid ClinicProfileId { get; private set; }

        public string DisplayName { get; private set; } = string.Empty;

        // One of ProfileRoles.
        public string Role { get; private set; } = string.Empty;

        // Set for a Therapist profile, null for an Owner.
        public Guid? TherapistId { get; private set; }

        // Null until a secret is set; the profile can't be unlocked before that.
        // Never log it or put it in a response.
        public string? SecretHash { get; private set; }

        // The secret was chosen by someone else, so it must be replaced at the next unlock.
        public bool MustChangeSecret { get; private set; }

        public int FailedAttempts { get; private set; }

        public DateTime? LockedUntilUtc { get; private set; }

        // Carried in the profile's token. Changing it ends the profile's sessions.
        public int SecretVersion { get; private set; } = 1;

        public bool IsActive { get; private set; } = true;

        public DateTime? LastUnlockedAtUtc { get; private set; }

        public bool IsLockedAt(DateTime utcNow) => LockedUntilUtc > utcNow;

        // For EF.
        private ClinicProfile() { }

        private ClinicProfile(Guid clinicId, string displayName, string role, Guid? therapistId)
        {
            ClinicProfileId = Guid.NewGuid();
            ClinicId = clinicId;
            DisplayName = CleanName(displayName);
            Role = role;
            TherapistId = therapistId;
        }

        public static ClinicProfile ForTherapist(Therapist therapist) =>
            new(therapist.ClinicId, NameOf(therapist), ProfileRoles.Therapist, therapist.TherapistId);

        public static ClinicProfile ForOwner(Guid clinicId, string displayName) =>
            new(clinicId, displayName, ProfileRoles.Owner, therapistId: null);

        // Trimmed: some therapists were saved with a space after their first name.
        public static string NameOf(Therapist therapist) =>
            $"{therapist.FirstName.Trim()} {therapist.LastName.Trim()}";

        public void Rename(string displayName) => DisplayName = CleanName(displayName);

        // Sets, changes or resets the secret. Clears a lockout and ends open sessions.
        public void SetSecret(string secretHash, bool mustChange)
        {
            if (string.IsNullOrWhiteSpace(secretHash))
                throw new ArgumentException("Secret hash is required.", nameof(secretHash));

            SecretHash = secretHash;
            MustChangeSecret = mustChange;
            FailedAttempts = 0;
            LockedUntilUtc = null;
            SecretVersion++;
        }

        public void Deactivate()
        {
            if (!IsActive) return;

            IsActive = false;
            SecretVersion++;
        }

        private static string CleanName(string displayName)
        {
            var name = displayName?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Display name is required.", nameof(displayName));
            if (name.Length > MaxDisplayNameLength)
                throw new ArgumentException($"Display name must be at most {MaxDisplayNameLength} characters.", nameof(displayName));
            return name;
        }
    }
}
