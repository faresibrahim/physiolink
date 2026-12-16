using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PhysioLink.AdminPanel.Controllers;

// Where Program.cs re-executes an empty browser 404 (UseStatusCodePagesWithReExecute),
// so a mistyped or old address shows a page instead of a blank screen. Open to
// everyone: it shows nothing but a message and a link to "/", which sends each
// visitor wherever they belong.
[AllowAnonymous]
public class ErrorController : Controller
{
    [Route("error/{code:int}")]
    public IActionResult Status(int code)
    {
        // Only 404 has a page. Any other empty response stays as it was.
        if (code != StatusCodes.Status404NotFound)
            return StatusCode(code);

        Response.StatusCode = StatusCodes.Status404NotFound;
        return View("NotFound");
    }
}
