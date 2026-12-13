using Microsoft.AspNetCore.Identity;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Services
{
    public class SecretHasher : ISecretHasher
    {
        private readonly PasswordHasher<ClinicProfile> _hasher = new();

        public string Hash(ClinicProfile profile, string secret) => _hasher.HashPassword(profile, secret);

        public bool Verify(ClinicProfile profile, string secret) =>
            profile.SecretHash is { } hash
            && !string.IsNullOrEmpty(secret)
            && _hasher.VerifyHashedPassword(profile, hash, secret) != PasswordVerificationResult.Failed;
    }
}
