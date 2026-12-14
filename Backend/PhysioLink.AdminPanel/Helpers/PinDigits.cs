namespace PhysioLink.AdminPanel.Helpers;

// A temporary PIN the owner types. The API takes 0-9 only, and an Arabic or Persian
// keyboard types other digits (٠-٩, ۰-۹). site.js converts them as they are typed; this
// is for a form that arrives with them anyway.
public static class PinDigits
{
    public const int Length = 6;

    public static string ToAscii(string? typed) =>
        string.Concat((typed ?? string.Empty).Trim().Select(c => c switch
        {
            >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
            >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
            _ => c
        }));

    public static bool IsValid(string pin) => pin.Length == Length && pin.All(char.IsAsciiDigit);
}
