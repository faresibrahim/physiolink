using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Controllers;

public abstract class BaseController : Controller
{
    // For messages that carry a value (a file name, an API error). Fixed messages
    // stay as English keys and are translated where the layout shows them.
    protected IStringLocalizer L =>
        HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();

    // The role's first page: where the "could not load" messages go. (An expired
    // session needs nothing here: SessionExpiredExceptionFilter handles it.)
    protected IActionResult RedirectHome() => RedirectToAction("Index", User.HomeController());
}
