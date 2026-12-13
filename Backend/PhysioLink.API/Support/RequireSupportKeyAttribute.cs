using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PhysioLink.API.Support
{
    // Lets a request through only with the support key. An authorization filter, so a
    // rejected request's body is never read. Never log the key that was sent.
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class RequireSupportKeyAttribute : Attribute, IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            var services = context.HttpContext.RequestServices;
            var key = services.GetRequiredService<SupportKey>();

            if (!key.IsConfigured)
            {
                context.Result = new NotFoundResult();
                return;
            }

            if (!key.Matches(context.HttpContext.Request))
            {
                services.GetRequiredService<ILogger<RequireSupportKeyAttribute>>()
                    .LogWarning("Support call rejected: missing or wrong key");
                context.Result = new UnauthorizedResult();
            }
        }
    }
}
