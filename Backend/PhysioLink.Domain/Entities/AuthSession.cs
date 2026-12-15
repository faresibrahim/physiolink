namespace PhysioLink.Domain.Entities
{
    // One admin panel sign-in on one device: either a clinic session (the shared login)
    // or an unlocked profile. Patients don't have these: theirs is on ApplicationUser.
    //
    // Not clinic-scoped, because a refresh comes with no signed-in user. Rows are only
    // ever looked up by token hash. Signing out deletes the row.
    public class AuthSession
    {
        // A SHA-256 as hex.
        public const int TokenHashLength = 64;

        public Guid AuthSessionId { get; private set; }

        // The clinic's login, for both kinds.
        public Guid ApplicationUserId { get; private set; }

        // Null for a clinic session.
        public Guid? ClinicProfileId { get; private set; }

        // The profile's SecretVersion when it was unlocked. Once the profile's differs,
        // the session is over. Null for a clinic session.
        public int? SecretVersion { get; private set; }

        public bool KeepSignedIn { get; private set; }

        public string TokenHash { get; private set; } = string.Empty;

        // The token before this one, still accepted for a moment after RotatedAtUtc.
        public string? PreviousTokenHash { get; private set; }

        public DateTime CreatedAtUtc { get; private set; }

        // When TokenHash was issued.
        public DateTime RotatedAtUtc { get; private set; }

        public DateTime ExpiresAtUtc { get; private set; }

        // For EF.
        private AuthSession() { }

        private AuthSession(Guid userId, string tokenHash, DateTime now, TimeSpan lifetime)
        {
            AuthSessionId = Guid.NewGuid();
            ApplicationUserId = userId;
            TokenHash = tokenHash;
            CreatedAtUtc = now;
            RotatedAtUtc = now;
            ExpiresAtUtc = now + lifetime;
        }

        public static AuthSession ForClinic(Guid userId, string tokenHash, DateTime now) =>
            new(userId, tokenHash, now, LifetimeOf(isProfile: false, keepSignedIn: false));

        public static AuthSession ForProfile(Guid userId, ClinicProfile profile, bool keepSignedIn, string tokenHash, DateTime now) =>
            new(userId, tokenHash, now, LifetimeOf(isProfile: true, keepSignedIn))
            {
                ClinicProfileId = profile.ClinicProfileId,
                SecretVersion = profile.SecretVersion,
                KeepSignedIn = keepSignedIn
            };

        // How long a profile opened without "keep me signed in" lasts without being
        // refreshed. The panel locks itself after 10 idle minutes (Session:IdleLockMinutes)
        // and pings every minute or two while somebody is working; the two extra minutes
        // keep a person who answers the "still there?" prompt late from being refused.
        // This is the backstop for a browser that blocks the panel's script.
        public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(12);

        // How long the session lasts without being refreshed.
        public TimeSpan Lifetime => LifetimeOf(ClinicProfileId != null, KeepSignedIn);

        private static TimeSpan LifetimeOf(bool isProfile, bool keepSignedIn) =>
            !isProfile ? TimeSpan.FromDays(7)
            : keepSignedIn ? TimeSpan.FromDays(30)
            : IdleLimit;
    }
}
