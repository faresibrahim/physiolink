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
// clinical notes, and the working hours the schedule is built on), Security (therapist PINs, the management password and the clinic's
// shared login) and Language (posts to LanguageController.Set). A therapist's: My PIN and Language.
// Every profile also has My profile (the picture on its tile in the picker) and Appearance
// (light or dark, for this browser).
// Plain form posts, each redirecting back to its tab, except one's own PIN or password,
// which posts to ProfilePickerController.ChangeSecret.
[Authorize]
public class SettingsController : BaseController
{
    // The API caps the logo and profile photos at 2 MB; this leaves room for multipart overhead.
    private const long MaxLogoRequestBytes = 3 * 1024 * 1024;

    // ModelState key of the working-hours card's own error banner (field errors use
    // "Hours.OpenHour" / "Hours.CloseHour").
    public const string HoursSummaryKey = "Hours";

    private readonly ApiClient _apiClient;
    private readonly AssistantSwitch _assistantSwitch;

    public SettingsController(ApiClient apiClient, AssistantSwitch assistantSwitch)
    {
        _apiClient = apiClient;
        _assistantSwitch = assistantSwitch;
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

    // GET /Settings/Profile — the signed-in profile's own picture (owner or therapist).
    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var me = await _apiClient.GetMyProfileAsync();
        if (me == null)
        {
            TempData["ErrorMessage"] = "Could not load your profile. Please try again.";
            return RedirectHome();
        }
        return View(me);
    }

    // POST /Settings/UploadProfilePhoto
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxLogoRequestBytes)]
    public async Task<IActionResult> UploadProfilePhoto(IFormFile? file)
    {
        if (file == null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "Choose an image to upload.";
            return RedirectToAction(nameof(Profile));
        }

        var (success, error) = await _apiClient.UploadMyPhotoAsync(file);
        if (success)
            TempData["SuccessMessage"] = "Photo updated.";
        else
            TempData["ErrorMessage"] = error ?? "Could not upload the photo. Please try again.";

        return RedirectToAction(nameof(Profile));
    }

    // POST /Settings/RemoveProfilePhoto
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveProfilePhoto()
    {
        if (await _apiClient.RemoveMyPhotoAsync())
            TempData["SuccessMessage"] = "Photo removed.";
        else
            TempData["ErrorMessage"] = "Could not remove the photo. Please try again.";

        return RedirectToAction(nameof(Profile));
    }

    // GET /Settings/Pin
    [Authorize(Roles = PanelUser.Therapist)]
    [HttpGet]
    public IActionResult Pin() => View();

    // GET /Settings/Language
    [HttpGet]
    public IActionResult Language() => View(BuildAccount());

    // GET /Settings/Appearance
    [HttpGet]
    public IActionResult Appearance() => View();

    // POST /Settings/SetAppearance — light, dark or the device's own, for this browser.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult SetAppearance(string? theme)
    {
        PanelTheme.Remember(Response, theme, Request.IsHttps);
        return RedirectToAction(nameof(Appearance));
    }

    // A form shown again after a failed post keeps the post's URL, so reloading
    // it sends a GET there: send that to the right tab instead of a 405.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet, ActionName("UpdateClinic")]
    public IActionResult UpdateClinicGet() => RedirectToAction(nameof(Index));

    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet, ActionName("ChangePassword")]
    public IActionResult ChangePasswordGet() => RedirectToAction(nameof(Security));

    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet, ActionName("UpdateHours")]
    public IActionResult UpdateHoursGet() => RedirectToAction(nameof(Index));

    // POST /Settings/UpdateHours — the clinic's working hours. They set the schedule grid's
    // rows and which hours a slot may be opened at, so the API refuses to narrow them
    // while booked or requested slots would fall outside.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateHours([Bind(Prefix = "Hours")] WorkingHoursForm form)
    {
        if (ModelState.IsValid && form.CloseHour <= form.OpenHour)
            ModelState.AddModelError("Hours.CloseHour", L["The clinic must close after it opens."].Value);
        if (!ModelState.IsValid)
            return await RedisplayAsync(hours: form);

        var result = await _apiClient.UpdateWorkingHoursAsync(new UpdateWorkingHoursRequest
        {
            OpenHour = form.OpenHour,
            CloseHour = form.CloseHour
        });
        if (!result.Success)
        {
            ModelState.AddModelError(HoursSummaryKey, result.Slots > 0
                ? L["Booked or requested appointments fall outside these hours ({0}). Move or cancel them first, then try again.", result.Slots].Value
                : result.Error ?? "Could not save the working hours. Please try again.");
            return await RedisplayAsync(hours: form);
        }

        TempData["SuccessMessage"] = result.WithdrawnSlots > 0
            ? L["Working hours saved. Open slots outside the new hours were withdrawn ({0}).", result.WithdrawnSlots].Value
            : "Working hours saved.";
        return RedirectToAction(nameof(Index));
    }

    // POST /Settings/UpdateAssistant — the owner turns the AI assistant on or off for the
    // whole clinic. Off, the API refuses the assistant and the layout hides its button.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateAssistant(bool enabled)
    {
        if (await _apiClient.SetAssistantEnabledAsync(enabled))
        {
            _assistantSwitch.Forget(User);
            TempData["SuccessMessage"] = enabled ? "Sina is on." : "Sina is off.";
        }
        else
        {
            TempData["ErrorMessage"] = "Could not turn Sina on or off. Please try again.";
        }
        return RedirectToAction(nameof(Index));
    }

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

    private async Task<SettingsViewModel?> BuildAsync(ClinicSettingsForm? clinicForm = null, WorkingHoursForm? hoursForm = null)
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
            Hours = hoursForm ?? new WorkingHoursForm
            {
                OpenHour = settings.OpenHour,
                CloseHour = settings.CloseHour
            },
            LoginEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            HasLogo = settings.HasLogo,
            LogoVersion = settings.LogoUpdatedAt?.Ticks ?? 0,
            AssistantEnabled = settings.AssistantEnabled,
            AssistantSpeaks = settings.AssistantSpeaks,
            AssistantVoiceProvider = settings.AssistantVoiceProvider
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
    private async Task<IActionResult> RedisplayAsync(ClinicSettingsForm? clinic = null, WorkingHoursForm? hours = null)
    {
        var model = await BuildAsync(clinic, hours);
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
