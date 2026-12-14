namespace PhysioLink.Application.Profiles
{
    // Claims in the admin panel's tokens, beyond the standard sub and role.
    public static class AuthClaims
    {
        // Read case-sensitively by CurrentClinicService.
        public const string ClinicId = "ClinicId";

        // Only in a clinic session token, as ClinicSession.
        public const string TokenUse = "token_use";
        public const string ClinicSession = "clinic_session";
        // ClinicPasswordStamp of the password that was used to sign in.
        public const string PasswordStamp = "passwordStamp";

        // Only in a profile token.
        public const string ProfileId = "profileId";
        public const string TherapistId = "therapistId";
        public const string SecretVersion = "secretVersion";

        // Present ("true") while the PIN or password is one somebody else chose. Such a
        // token can only replace it or leave the profile (TemporarySecretGate).
        public const string MustChangeSecret = "mustChangeSecret";
    }
}
