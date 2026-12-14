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

        // The ones everybody tries first: one digit repeated, or a run up or down (123456).
        // For a PIN someone chooses for themselves. Expects a valid PIN.
        public static bool IsWeakPin(string pin)
        {
            var step = pin[1] - pin[0];
            return step is >= -1 and <= 1
                && Enumerable.Range(1, pin.Length - 1).All(i => pin[i] - pin[i - 1] == step);
        }

        public static bool IsValidOwnerPassword(string? password) =>
            !string.IsNullOrWhiteSpace(password)
            && password.Length is >= OwnerPasswordMinLength and <= OwnerPasswordMaxLength;
    }
}
