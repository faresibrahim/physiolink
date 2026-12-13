namespace PhysioLink.Application.Profiles
{
    // What counts as a valid secret: a PIN for a therapist, a password for an owner.
    public static class ProfileSecretRules
    {
        public const int PinLength = 6;

        // Same limits as the clinic password.
        public const int OwnerPasswordMinLength = 8;
        public const int OwnerPasswordMaxLength = 128;

        // Only 0-9. char.IsDigit also accepts Arabic-Indic digits (٠-٩), which hash
        // differently from the same PIN typed as 0-9.
        public static bool IsValidPin(string? pin) =>
            pin is { Length: PinLength } && pin.All(char.IsAsciiDigit);

        public static bool IsValidOwnerPassword(string? password) =>
            !string.IsNullOrWhiteSpace(password)
            && password.Length is >= OwnerPasswordMinLength and <= OwnerPasswordMaxLength;
    }
}
