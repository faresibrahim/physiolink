
using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Interfaces
{
    //We've created 2 properties inside AuthResponseDto.cs, Refresh and Access tokens.
    //Inside this interface we need to generate those tokens.
    //No async calls because these are only calculations 
    public interface ITokenService
    {
        //The patient app's token.
        public string GenerateAccessToken(ApplicationUser user);

        //What the shared clinic login gets. No role: it can only list profiles and unlock one.
        public string GenerateClinicSessionToken(ApplicationUser clinicUser);

        //What an unlocked profile gets.
        public string GenerateProfileToken(ClinicProfile profile, ApplicationUser clinicUser);

        public string GenerateRefreshToken();

        //The token that follows this one when a session rotates. Always the same answer for
        //the same token, and impossible to work out without the server's key.
        public string DeriveNextRefreshToken(string refreshToken);
    }
}