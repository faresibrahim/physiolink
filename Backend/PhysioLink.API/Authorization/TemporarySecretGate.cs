using PhysioLink.Application.Profiles;

namespace PhysioLink.API.Authorization
{
    // Marks an endpoint that still works while the profile's PIN or password is one
    // somebody else chose. Only for replacing it and for leaving the profile.
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class AllowTemporarySecretAttribute : Attribute { }

    // Until a temporary PIN or password is replaced, its profile can't do anything else:
    // whoever handed it out knows it too.
    //
    // Middleware rather than part of the Profile policy, because an endpoint with only
    // [Authorize(Roles = ...)] never runs that policy. Every endpoint is closed unless
    // marked; an unknown URL still gets its 404.
    public static class TemporarySecretGate
    {
        // The admin panel looks for this.
        public const string Code = "must_change_secret";

        public static IApplicationBuilder UseTemporarySecretGate(this IApplicationBuilder app) =>
            app.Use(async (context, next) =>
            {
                var endpoint = context.GetEndpoint();
                if (endpoint != null
                    && context.User.HasClaim(AuthClaims.MustChangeSecret, "true")
                    && endpoint.Metadata.GetMetadata<AllowTemporarySecretAttribute>() == null)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        message = "Choose your own PIN or password first.",
                        code = Code
                    });
                    return;
                }

                await next(context);
            });
    }
}
