using Microsoft.AspNetCore.Authorization;
using PhysioLink.Application.Profiles;

namespace PhysioLink.API.Authorization
{
    // Who may call what:
    // - Profile: an unlocked profile. Every admin panel endpoint.
    // - ClinicSession: the shared clinic login. Only listing and unlocking profiles.
    // - Patients keep [Authorize(Roles = "Patient")].
    //
    // Profile is also what applies to an endpoint with a bare [Authorize] or nothing at
    // all. Public endpoints must say [AllowAnonymous].
    public static class AuthPolicies
    {
        public const string Profile = "Profile";
        public const string ClinicSession = "ClinicSession";

        public static IServiceCollection AddApiAuthorization(this IServiceCollection services) =>
            services.AddAuthorization(options =>
            {
                var profile = new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => IsProfile(context))
                    .Build();

                options.AddPolicy(Profile, profile);
                options.AddPolicy(ClinicSession, policy => policy
                    .RequireAuthenticatedUser()
                    .RequireClaim(AuthClaims.TokenUse, AuthClaims.ClinicSession));

                options.DefaultPolicy = profile;
                // The fallback also runs for URLs that match no endpoint: let those
                // through to their 404.
                options.FallbackPolicy = new AuthorizationPolicyBuilder()
                    .RequireAssertion(context => IsProfile(context)
                        || (context.Resource is HttpContext http && http.GetEndpoint() == null))
                    .Build();
            });

        private static bool IsProfile(AuthorizationHandlerContext context) =>
            context.User.HasClaim(c => c.Type == AuthClaims.ProfileId)
            && !context.User.HasClaim(AuthClaims.TokenUse, AuthClaims.ClinicSession);
    }
}
