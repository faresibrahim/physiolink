using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Interfaces
{
    // Hashes a profile's PIN or password. Never log the secret or its hash.
    public interface ISecretHasher
    {
        string Hash(ClinicProfile profile, string secret);

        // False when the secret is wrong, or the profile has none set yet.
        bool Verify(ClinicProfile profile, string secret);
    }
}
