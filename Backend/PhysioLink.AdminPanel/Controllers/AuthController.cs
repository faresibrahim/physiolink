using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Controllers
{
    // The clinic's shared login. It only leads to the profile picker: every page after
    // that needs an unlocked profile (ProfilePickerController).
    [AllowAnonymous]
    public class AuthController : Controller
    {
        private readonly ApiClient _apiClient;
        private readonly PanelSession _session;
        private readonly IWebHostEnvironment _environment;
        private readonly ILogger<AuthController> _logger;

        public AuthController(ApiClient apiClient, PanelSession session, IWebHostEnvironment environment, ILogger<AuthController> logger)
        {
            _apiClient = apiClient;
            _session = session;
            _environment = environment;
            _logger = logger;
        }

        [HttpGet]
        public IActionResult Login()
        {
            // Only ever set when the last login checked "Remember me" — lets the
            // login page greet a returning admin by name and preselect the checkbox.
            var rememberedEmail = Request.Cookies["remember_email"];
            var model = new LoginViewModel
            {
                Email = rememberedEmail ?? string.Empty,
                Password = string.Empty,
                RememberMe = !string.IsNullOrEmpty(rememberedEmail)
            };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel loginViewModel)
        {
            var loginRequest = new LoginRequest
            {
                Email = loginViewModel.Email,
                Password = loginViewModel.Password,
            };
            var response = await _apiClient.LoginAsync(loginRequest);

            // The admin panel is for clinic staff only. A valid patient (or any other
            // role) authenticates against the shared API but has nothing to do here, so
            // treat it as an invalid login rather than signing them into a dead panel.
            if (response == null || !string.Equals(response.Role, "ClinicAdmin", StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = "Invalid email or password";
                return RedirectToAction("Login");
            }

            await _session.SignInClinicAsync(loginViewModel.Email, response, loginViewModel.RememberMe);

            if (loginViewModel.RememberMe)
            {
                Response.Cookies.Append("remember_email", loginViewModel.Email, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = !_environment.IsDevelopment(),
                    SameSite = SameSiteMode.Strict,
                    Expires = DateTimeOffset.UtcNow.AddDays(30)
                });
            }
            else
            {
                Response.Cookies.Delete("remember_email");
            }

            return RedirectToAction("Index", "ProfilePicker");
        }

        // Signs out of the profile and the clinic. This browser forgets both even when
        // the API can't be reached.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            try
            {
                await _apiClient.LogoutAsync();
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Logout: the API could not be reached");
            }

            await _session.SignOutAsync();
            return RedirectToAction("Login");
        }
    }
}
