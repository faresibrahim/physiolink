using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Filters;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Controllers;

// "Who's using PhysioLink?": the page between the clinic's shared login and the panel.
// Therapists unlock their profile here with a PIN; the owner unlocks theirs on the
// management page with a password. Never log what was typed.
[Route("profiles")]
[Authorize(Policy = PanelPolicies.ClinicSignedIn)]
public class ProfilePickerController : BaseController
{
    private readonly ApiClient _apiClient;
    private readonly PanelSession _session;
    private readonly ILogger<ProfilePickerController> _logger;

    public ProfilePickerController(ApiClient apiClient, PanelSession session, ILogger<ProfilePickerController> logger)
    {
        _apiClient = apiClient;
        _session = session;
        _logger = logger;
    }

    // GET /profiles — the therapists.
    [HttpGet("")]
    public Task<IActionResult> Index() => PickerAsync(PanelUser.Therapist);

    // GET /profiles/management — the owners.
    [HttpGet("management")]
    public Task<IActionResult> Management() => PickerAsync(PanelUser.Owner);

    // GET /profiles/{id}/photo?v= — a profile's picture for the tiles, shown to the clinic
    // login like the names are. The version in the URL changes with the photo, so the
    // browser may keep each one.
    [HttpGet("{id:guid}/photo")]
    public async Task<IActionResult> Photo(Guid id)
    {
        var photo = await _apiClient.GetProfilePhotoAsync(id);
        if (photo == null) return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(photo.Value.Bytes, photo.Value.ContentType);
    }

    // POST /profiles/{id}/unlock — JSON. Answers { redirectUrl }, or { code } with
    // code = wrong | locked | not_set | malformed | failed. A 401 means the clinic login
    // itself has run out.
    [HttpPost("{id:guid}/unlock")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(Guid id, [FromBody] UnlockProfileForm form)
    {
        if (string.IsNullOrEmpty(form.Secret))
            return BadRequest(new { code = "malformed" });

        var result = await _apiClient.UnlockProfileAsync(id, form.Secret, form.KeepSignedIn);
        switch (result.Status)
        {
            case UnlockStatus.Unlocked when result.Session is { } session:
                await _session.OpenProfileAsync(session);
                return Json(new
                {
                    redirectUrl = session.MustChangeSecret
                        ? Url.Action(nameof(ChangeSecret))
                        // User still holds the claims from before the unlock.
                        : Url.Action("Index", PanelUser.HomeController(session.Role))
                });
            case UnlockStatus.WrongSecret: return BadRequest(new { code = "wrong" });
            case UnlockStatus.Locked:      return BadRequest(new { code = "locked" });
            case UnlockStatus.NotSet:      return BadRequest(new { code = "not_set" });
            case UnlockStatus.Malformed:   return BadRequest(new { code = "malformed" });
            default:                       return StatusCode(StatusCodes.Status502BadGateway, new { code = "failed" });
        }
    }

    // POST /profiles/switch — leaves the profile and goes back to the picker. The
    // clinic stays signed in, and so do the profile's other devices.
    [HttpPost("switch")]
    [AllowTemporarySecret]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Switch()
    {
        try
        {
            await _apiClient.SwitchProfileAsync();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Switch profile: the API could not be reached");
        }

        await _session.CloseProfileAsync();
        return RedirectToAction(nameof(Index));
    }

    // POST /profiles/keepalive — the idle timer's ping while somebody is working on a
    // shared device. 204, or 401 when the profile's session has already ended.
    [HttpPost("keepalive")]
    [AllowTemporarySecret]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> KeepAlive()
    {
        if (!User.HasProfile()) return Unauthorized();

        try
        {
            return await _apiClient.KeepProfileAliveAsync() ? NoContent() : Unauthorized();
        }
        catch (HttpRequestException ex)
        {
            // Not the profile's fault: let the next ping try again.
            _logger.LogWarning(ex, "Keep alive: the API could not be reached");
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    // GET /profiles/change-secret — the only page that opens while the PIN or password is
    // still one that somebody else chose. After that, changing it is in Settings.
    [HttpGet("change-secret")]
    [Authorize]
    [AllowTemporarySecret]
    public IActionResult ChangeSecret() => User.MustChangeSecret() ? View() : RedirectHome();

    // POST /profiles/change-secret — JSON, from that page and from Settings. Answers
    // { redirectUrl }, or { code }: the API's, or "failed".
    [HttpPost("change-secret")]
    [Authorize]
    [AllowTemporarySecret]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeSecret([FromBody] ChangeSecretForm form)
    {
        if (string.IsNullOrEmpty(form.CurrentSecret) || string.IsNullOrEmpty(form.NewSecret))
            return BadRequest(new { code = "invalid_secret" });

        var (session, code) = await _apiClient.ChangeSecretAsync(form.CurrentSecret, form.NewSecret);
        if (session == null)
            return BadRequest(new { code = code ?? "failed" });

        await _session.OpenProfileAsync(session);
        TempData["SuccessMessage"] = User.IsOwner()
            ? "Management password changed. Your other devices will ask for the new one."
            : "PIN changed. Your other devices will ask for the new one.";
        return Json(new
        {
            // User still holds the claims from before the change.
            redirectUrl = User.MustChangeSecret() ? Url.Action("Index", User.HomeController())
                : User.IsOwner() ? Url.Action("Security", "Settings")
                : Url.Action("Pin", "Settings")
        });
    }

    private async Task<IActionResult> PickerAsync(string role)
    {
        // Already unlocked (the Back button, an old bookmark): nothing to pick.
        if (User.HasProfile()) return RedirectHome();

        var profiles = await _apiClient.GetProfilesAsync();
        return View(new ProfilePickerViewModel
        {
            LoadFailed = profiles == null,
            Profiles = (profiles ?? []).Where(p => p.Role == role).OrderBy(p => p.DisplayName).ToList()
        });
    }
}
