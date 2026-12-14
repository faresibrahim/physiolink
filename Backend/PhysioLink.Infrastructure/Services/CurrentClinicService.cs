using System.Security.Claims;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Profiles;
using Microsoft.AspNetCore.Http;

namespace PhysioLink.Infrastructure.Services
{
    public class CurrentClinicService : ICurrentClinicService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public CurrentClinicService(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        public Guid? GetCurrentClinicId() => GetGuid(AuthClaims.ClinicId);

        public Guid? GetCurrentProfileId() => GetGuid(AuthClaims.ProfileId);

        public string? GetCurrentRole() => GetValue(ClaimTypes.Role);

        public Guid? GetCurrentTherapistId() => GetGuid(AuthClaims.TherapistId);

        private Guid? GetGuid(string claimType) =>
            Guid.TryParse(GetValue(claimType), out var id) ? id : null;

        // Case-sensitive on purpose: FindFirst(string) is not.
        private string? GetValue(string claimType) =>
            _httpContextAccessor.HttpContext?.User.FindFirst(c => c.Type == claimType)?.Value;
    }
}
