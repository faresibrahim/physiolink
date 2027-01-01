using Microsoft.AspNetCore.Mvc.Filters;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Filters;

// The layout is drawn after the page, so what it needs itself (the sidebar's count of
// requests, whether the assistant is on) used to add a second round trip to every page.
// This asks for both while the page fetches its own data.
public class LayoutDataFilter : IAsyncActionFilter
{
    private readonly PendingRequests _requests;
    private readonly AssistantSwitch _assistant;

    public LayoutDataFilter(PendingRequests requests, AssistantSwitch assistant)
    {
        _requests = requests;
        _assistant = assistant;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!OpensPage(context.HttpContext))
        {
            await next();
            return;
        }

        var layoutData = Task.WhenAll(_requests.GetAsync(), _assistant.IsOnAsync(context.HttpContext.User));
        await next();

        // Never left running: it may be the call that refreshes the session, and the new
        // cookies have to go out with this response. A failure is the layout's to handle.
        try { await layoutData; }
        catch { /* the layout asks again, and gets the same answer */ }
    }

    // Somebody opening a page, as opposed to a photo, a page script or a form post. A browser
    // that doesn't say gets both fetched with the layout.
    private static bool OpensPage(HttpContext http) =>
        HttpMethods.IsGet(http.Request.Method)
        && http.Request.Headers["Sec-Fetch-Dest"] == "document"
        && http.User.HasProfile()
        && !http.User.MustChangeSecret();
}
