using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Filters;

// Turns a SessionExpiredException (raised deep inside ApiClient when a refresh
// finally fails) into a clean sign-out + redirect: to the profile picker when only
// the profile ran out, to the login page when the clinic's login did. Without this
// the panel would swallow the null result and render a dead page full of zeros.
public class SessionExpiredExceptionFilter : IAsyncExceptionFilter
{
    private readonly PanelSession _session;

    public SessionExpiredExceptionFilter(PanelSession session)
    {
        _session = session;
    }

    public async Task OnExceptionAsync(ExceptionContext context)
    {
        if (context.Exception is not SessionExpiredException expired) return;

        // Drop every trace of the dead session so the next request starts clean.
        if (expired.Kind == SessionKind.Profile)
            await _session.CloseProfileAsync();
        else
            await _session.SignOutAsync();

        context.ExceptionHandled = true;

        // AJAX/fetch callers can't follow a 302 into an HTML login page — answer
        // with 401 so their JS can redirect the top-level window itself.
        var http = context.HttpContext;
        if (http.Request.WantsStatusCode())
        {
            context.Result = new StatusCodeResult(StatusCodes.Status401Unauthorized);
            return;
        }

        var tempFactory = http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>();
        var tempData = tempFactory.GetTempData(http);
        tempData["ErrorMessage"] = Message(expired.Kind);

        context.Result = Destination(expired.Kind);
    }

    public static string Message(SessionKind kind) => kind == SessionKind.Profile
        ? "Your session has expired. Choose your profile to continue."
        : "Your session has expired. Please log in again.";

    public static RedirectToActionResult Destination(SessionKind kind) => kind == SessionKind.Profile
        ? new RedirectToActionResult("Index", "ProfilePicker", null)
        : new RedirectToActionResult("Login", "Auth", null);
}

public static class RequestExtensions
{
    // Page scripts need a status code they can act on, not a redirect to a page.
    public static bool WantsStatusCode(this HttpRequest request) =>
        request.Headers["X-Requested-With"] == "XMLHttpRequest"
        || request.Headers.Accept.ToString().Contains("application/json", StringComparison.OrdinalIgnoreCase);
}
