using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Profiles;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Services {
    public class TokenService : ITokenService
    {
        private readonly string _jwt;
        public TokenService() {
           _jwt = Environment.GetEnvironmentVariable("JWT_SECRET")!;
        }
        
    public string GenerateAccessToken(ApplicationUser user)
    {
    var claims = new List <Claim>
    {
        new Claim(JwtRegisteredClaimNames.Sub, user.ApplicationUserId.ToString()),
        new Claim(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
        new Claim(JwtRegisteredClaimNames.Name, user.FirstName + " " + user.LastName),
        new Claim(ClaimTypes.Role, user.Role),
        new Claim(AuthClaims.ClinicId, user.ClinicId.ToString()),
    };

    return Sign(claims, TimeSpan.FromMinutes(60));
}

    public string GenerateClinicSessionToken(ApplicationUser clinicUser) =>
        Sign(
        [
            new Claim(JwtRegisteredClaimNames.Sub, clinicUser.ApplicationUserId.ToString()),
            new Claim(AuthClaims.ClinicId, clinicUser.ClinicId.ToString()),
            new Claim(AuthClaims.TokenUse, AuthClaims.ClinicSession),
            new Claim(AuthClaims.PasswordStamp, ClinicPasswordStamp.Of(clinicUser.PasswordHash)),
        ], TimeSpan.FromMinutes(60));

    public string GenerateProfileToken(ClinicProfile profile, ApplicationUser clinicUser)
    {
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, clinicUser.ApplicationUserId.ToString()),
            // Attachments record who uploaded them from this.
            new Claim(JwtRegisteredClaimNames.Email, clinicUser.Email ?? string.Empty),
            new Claim(ClaimTypes.Role, profile.Role),
            new Claim(AuthClaims.ClinicId, profile.ClinicId.ToString()),
            new Claim(AuthClaims.ProfileId, profile.ClinicProfileId.ToString()),
            new Claim(AuthClaims.SecretVersion, profile.SecretVersion.ToString(CultureInfo.InvariantCulture)),
        };
        if (profile.TherapistId is { } therapistId)
            claims.Add(new Claim(AuthClaims.TherapistId, therapistId.ToString()));
        if (profile.MustChangeSecret)
            claims.Add(new Claim(AuthClaims.MustChangeSecret, "true"));

        return Sign(claims, TimeSpan.FromMinutes(15));
    }

private string Sign(IEnumerable<Claim> claims, TimeSpan lifetime)
{
    var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt));
    var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

    var token = new JwtSecurityToken(
        issuer: "physiolink-api",
        audience: "physiolink-flutter",
        claims: claims,
        expires: DateTime.UtcNow.Add(lifetime),
        signingCredentials: creds
    );

    return new JwtSecurityTokenHandler().WriteToken(token);
}

        public string GenerateRefreshToken()
        {
            byte[] bytes= new byte[32];
            RandomNumberGenerator.Fill(bytes);
	        var result = Convert.ToBase64String(bytes);
            return result;
        }

        public string DeriveNextRefreshToken(string refreshToken)
        {
            // Its own key, so these never share one with the JWT signatures.
            var key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_jwt), "refresh-token-rotation"u8);
            return Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(refreshToken)));
        }
    }
}