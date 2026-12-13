using System.Security.Cryptography;
using System.Text;

namespace PhysioLink.API.Support
{
    // The secret that opens the PhysioLink support endpoints (PHYSIOLINK_SUPPORT_KEY).
    // Without one the endpoints are switched off.
    public sealed class SupportKey
    {
        public const string HeaderName = "X-PhysioLink-Support-Key";
        public const string EnvironmentVariable = "PHYSIOLINK_SUPPORT_KEY";
        public const int MinLength = 32;

        // Hashed so the comparison takes the same time whatever the length sent.
        private readonly byte[]? _hash;

        // A key that is too short is treated as not set, so a mistake here can't stop
        // the API that patients use.
        public SupportKey(string? value)
        {
            value = value?.Trim();
            IsTooShort = !string.IsNullOrEmpty(value) && value.Length < MinLength;
            if (value?.Length >= MinLength)
                _hash = HashOf(value);
        }

        public bool IsConfigured => _hash != null;

        public bool IsTooShort { get; }

        public bool Matches(HttpRequest request) =>
            _hash != null
            && request.Headers.TryGetValue(HeaderName, out var provided)
            && CryptographicOperations.FixedTimeEquals(_hash, HashOf(provided.ToString()));

        private static byte[] HashOf(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
    }
}
