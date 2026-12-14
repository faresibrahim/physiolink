using Microsoft.AspNetCore.Authorization;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Filters;

// Marks an action that still works while the profile's PIN or password is one somebody
// else chose: replacing it, and leaving the profile.
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowTemporarySecretAttribute : Attribute { }

// Sends a profile with a temporary PIN or password to the page that replaces it, from
// every other page. The API refuses those profiles too; this shows them why. Public
// pages (login, log out, language) stay open. Middleware and not a policy, because a page
// with only [Authorize(Roles = ...)] never runs the default one.
public static class TemporarySecretGate
{
    public const string ChangePage = "/profiles/change-secret";

    public static IApplicationBuilder UseTemporarySecretGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var endpoint = context.GetEndpoint();
            if (endpoint == null
                || !context.User.MustChangeSecret()
                || endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null
                || endpoint.Metadata.GetMetadata<AllowTemporarySecretAttribute>() != null)
            {
                await next(context);
                return;
            }

            // Page scripts treat a 401 as "sign in again", which leads here as well.
            if (context.Request.WantsStatusCode())
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else
                context.Response.Redirect(ChangePage);
        });
}
