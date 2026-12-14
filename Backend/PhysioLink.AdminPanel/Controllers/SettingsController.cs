using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Controllers;

// Settings. The owner's tabs: Clinic (details and letterhead logo, both printed on
// clinical notes), Security (therapist PINs, the management password and the clinic's
// shared login) and Language (posts to LanguageController.Set). A therapist's: My PIN and Language.
// Plain form posts, each redirecting back to its tab, except one's own PIN or password,
// which posts to ProfilePickerController.ChangeSecret.
[Authorize]
public class SettingsController : BaseController
{
    // The API caps the logo at 2 MB; this leaves room for multipart overhead.
    private const long MaxLogoRequestBytes = 3 * 1024 * 1024;

    private readonly ApiClient _apiClient;

    public SettingsController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    // GET /Settings
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var model = await BuildAsync();
        if (model == null)
        {
            TempData["ErrorMessage"] = "Could not load the clinic settings. Please try again.";
            return RedirectHome();
        }
        return View(model);
    }

    // GET /Settings/Security
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet]
    public async Task<IActionResult> Security() => View(await BuildSecurityAsync());

    // POST /Settings/ResetPin — a temporary PIN, for a therapist who forgot theirs or has
    // none yet. It is never put in TempData, a URL or a log.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPin(Guid profileId, string? temporaryPin)
    {
        var pin = PinDigits.ToAscii(temporaryPin);
        if (!PinDigits.IsValid(pin))
        {
            TempData["ErrorMessage"] = "The PIN must be 6 digits.";
            return RedirectToAction(nameof(Security));
        }

        if (await _apiClient.ResetPinAsync(profileId, pin) is { } therapist)
            TempData["SuccessMessage"] = L["Temporary PIN saved for {0}. They choose their own when they next unlock.", therapist.DisplayName].Value;
        else
            TempData["ErrorMessage"] = "Could not save the PIN. Please try again.";

        return RedirectToAction(nameof(Security));
    }

    // POST /Settings/UnlockTherapist — lets a locked therapist try their PIN again.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnlockTherapist(Guid profileId)
    {
        if (await _apiClient.UnlockTherapistAsync(profileId) is { } therapist)
            TempData["SuccessMessage"] = L["{0} can try their PIN again.", therapist.DisplayName].Value;
        else
            TempData["ErrorMessage"] = "Could not unlock the profile. Please try again.";

        return RedirectToAction(nameof(Security));
    }

    // GET /Settings/Pin
    [Authorize(Roles = PanelUser.Therapist)]
    [HttpGet]
    public IActionResult Pin() => View();

    // GET /Settings/Language
    [HttpGet]
    public IActionResult Language() => View(BuildAccount());

    // A form shown again after a failed post keeps the post's URL, so reloading
    // it sends a GET there: send that to the right tab instead of a 405.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet, ActionName("UpdateClinic")]
    public IActionResult UpdateClinicGet() => RedirectToAction(nameof(Index));

    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet, ActionName("ChangePassword")]
    public IActionResult ChangePasswordGet() => RedirectToAction(nameof(Security));

    // POST /Settings/UpdateClinic
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateClinic([Bind(Prefix = "Clinic")] ClinicSettingsForm form)
    {
        if (!ModelState.IsValid)
            return await RedisplayAsync(clinic: form);

        var (success, error) = await _apiClient.UpdateClinicSettingsAsync(new UpdateClinicSettingsRequest
        {
            Name = form.Name.Trim(),
            Address = form.Address.Trim(),
            PhoneNumber = form.PhoneNumber.Trim(),
            Email = form.Email.Trim()
        });
        if (!success)
        {
            ModelState.AddModelError(string.Empty, error ?? "Could not save the clinic details. Please try again.");
            return await RedisplayAsync(clinic: form);
        }

        // The sidebar shows the clinic name from the sign-in cookie: refresh it.
        await UpdateClinicNameClaimAsync(form.Name.Trim());

        TempData["SuccessMessage"] = "Clinic details saved.";
        return RedirectToAction(nameof(Index));
    }

    // POST /Settings/UploadLogo
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxLogoRequestBytes)]
    public async Task<IActionResult> UploadLogo(IFormFile? file)
    {
        if (file == null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "Choose an image to upload.";
            return RedirectToAction(nameof(Index));
        }

        var (success, error) = await _apiClient.UploadClinicLogoAsync(file);
        if (success)
            TempData["SuccessMessage"] = "Logo updated.";
        else
            TempData["ErrorMessage"] = error ?? "Could not upload the logo. Please try again.";

        return RedirectToAction(nameof(Index));
    }

    // POST /Settings/RemoveLogo
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveLogo()
    {
        if (await _apiClient.RemoveClinicLogoAsync())
            TempData["SuccessMessage"] = "Logo removed.";
        else
            TempData["ErrorMessage"] = "Could not remove the logo. Please try again.";

        return RedirectToAction(nameof(Index));
    }

    // GET /Settings/Logo?v= — the logo for this page's preview. The version in the
    // URL changes with the logo, so the browser may cache each one.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet]
    public async Task<IActionResult> Logo()
    {
        var logo = await _apiClient.GetClinicLogoAsync();
        if (logo == null) return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        return File(logo.Value.Bytes, logo.Value.ContentType);
    }

    // POST /Settings/ChangePassword
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword([Bind(Prefix = "Password")] ChangePasswordForm form)
    {
        if (ModelState.IsValid && form.NewPassword == form.CurrentPassword)
            ModelState.AddModelError("Password.NewPassword", L["The new password must be different from the current one."].Value);

        if (!ModelState.IsValid)
            return View(nameof(Security), await BuildSecurityAsync());

        var (success, error) = await _apiClient.ChangeAdminPasswordAsync(new ChangeAdminPasswordRequest
        {
            CurrentPassword = form.CurrentPassword,
            NewPassword = form.NewPassword
        });
        if (!success)
        {
            // The API's only 400 with a message here is a wrong current password.
            if (error != null)
                ModelState.AddModelError("Password.CurrentPassword", L["The current password is incorrect."].Value);
            else
                ModelState.AddModelError(string.Empty, L["Could not change the password. Please try again."].Value);
            return View(nameof(Security), await BuildSecurityAsync());
        }

        TempData["SuccessMessage"] = "Password changed. Other devices are signed out within 15 minutes.";
        return RedirectToAction(nameof(Security));
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private async Task<SettingsViewModel?> BuildAsync(ClinicSettingsForm? clinicForm = null)
    {
        var settings = await _apiClient.GetClinicSettingsAsync();
        if (settings == null) return null;

        return new SettingsViewModel
        {
            Clinic = clinicForm ?? new ClinicSettingsForm
            {
                Name = settings.Name,
                Address = settings.Address,
                PhoneNumber = settings.PhoneNumber,
                Email = settings.Email
            },
            LoginEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            HasLogo = settings.HasLogo,
            LogoVersion = settings.LogoUpdatedAt?.Ticks ?? 0
        };
    }

    private async Task<SettingsViewModel> BuildSecurityAsync()
    {
        var model = BuildAccount();
        model.TherapistPins = await _apiClient.GetTherapistPinsAsync();
        return model;
    }

    // The Language tab needs no API call.
    private SettingsViewModel BuildAccount() => new()
    {
        LoginEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty
    };

    // Shows the Clinic tab again with the posted values and their errors.
    private async Task<IActionResult> RedisplayAsync(ClinicSettingsForm? clinic = null)
    {
        var model = await BuildAsync(clinic);
        if (model == null)
        {
            TempData["ErrorMessage"] = "Could not load the clinic settings. Please try again.";
            return RedirectHome();
        }
        return View(nameof(Index), model);
    }

    private async Task UpdateClinicNameClaimAsync(string clinicName)
    {
        var auth = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (!auth.Succeeded || auth.Principal?.Identity is not ClaimsIdentity identity) return;

        var updated = new ClaimsIdentity(
            identity.Claims.Where(c => c.Type != PanelUser.ClinicNameClaim),
            CookieAuthenticationDefaults.AuthenticationScheme);
        updated.AddClaim(new Claim(PanelUser.ClinicNameClaim, clinicName));

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(updated),
            auth.Properties);
    }
}
