using System.Security.Cryptography;
using System.Text;

namespace PhysioLink.Application.Profiles
{
    // Goes into a clinic session token, so the picker stops taking it once the clinic
    // password changes. A hash of the stored password hash, so it says nothing about the
    // password itself.
    public static class ClinicPasswordStamp
    {
        public static string Of(string passwordHash) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)))[..32];
    }
}
