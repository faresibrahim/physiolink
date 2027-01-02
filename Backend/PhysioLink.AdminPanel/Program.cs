using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using PhysioLink.AdminPanel;
using PhysioLink.AdminPanel.Filters;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Localization;
using PhysioLink.AdminPanel.Services;

var builder = WebApplication.CreateBuilder(args);

// English / Arabic. Strings use their English text as the key; Arabic comes from
// Resources/SharedResource.ar.resx. Validation messages use the same table.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
{
    // Turns a dead session (ApiClient throws SessionExpiredException) into a clean
    // redirect to the picker or login page instead of a silently-empty view full of zeros.
    options.Filters.Add<SessionExpiredExceptionFilter>();
    options.Filters.Add<LayoutDataFilter>();
})
.AddDataAnnotationsLocalization(options =>
{
    options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource));
})
.AddRazorRuntimeCompilation();

// The keys that encrypt the sign-in and anti-forgery cookies. Left alone they live inside
// the container, so every redeploy signs everyone out, "Keep me signed in" included. In
// production this is a folder on a Railway volume (docs/profiles-rbac/DEPLOY.md).
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("PhysioLink.AdminPanel");
var keysPath = builder.Configuration["DATA_PROTECTION_KEYS_PATH"];
if (!string.IsNullOrWhiteSpace(keysPath))
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

// Cookie authentication
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Auth/Login";
        options.LogoutPath = "/Auth/Logout";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.Cookie.HttpOnly = true;
        // Force Secure outside Development so the session cookie is never sent over
        // plain HTTP — matching the auth_token/refresh_token cookies. Users reach
        // Railway over HTTPS at the edge, so the browser always has a secure channel.
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;

        // Not signed in to the clinic: the login page, or a 401 for page scripts.
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.WantsStatusCode())
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else
                context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };

        // Signed in, but this page isn't for them. Without a profile that means the
        // picker; a therapist opening a management page (or "/", the dashboard) goes to
        // their own first page.
        options.Events.OnRedirectToAccessDenied = context =>
        {
            var hasProfile = context.HttpContext.User.HasProfile();
            if (context.Request.WantsStatusCode())
                context.Response.StatusCode = hasProfile ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized;
            else
                context.Response.Redirect(hasProfile ? $"/{context.HttpContext.User.HomeController()}" : "/profiles");
            return Task.CompletedTask;
        };
    });

// Every page needs an unlocked profile unless it says otherwise: [AllowAnonymous] for
// the login and language pages, [Authorize(Policy = PanelPolicies.ClinicSignedIn)] for
// the picker. [Authorize(Roles = PanelUser.Owner)] marks the management pages. The API
// enforces the same rules; this sends people to the right page.
builder.Services.AddAuthorization(options =>
{
    var profile = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireClaim(PanelUser.ProfileIdClaim)
        .Build();
    options.DefaultPolicy = profile;
    options.FallbackPolicy = profile;
    options.AddPolicy(PanelPolicies.ClinicSignedIn, policy => policy.RequireAuthenticatedUser());
});

builder.Services.AddHttpClient("PhysioLinkApi", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ApiBaseUrl"]!);

    // Identify this trusted first-party server to the API so its requests bypass the
    // API's per-IP rate limiting. Without this, every admin's login/traffic shares
    // this one server's IP and gets throttled collectively. Must match the API's
    // INTERNAL_API_KEY; dev falls back to the same well-known value on both sides.
    var internalApiKey = Environment.GetEnvironmentVariable("INTERNAL_API_KEY")
        ?? (builder.Environment.IsDevelopment() ? "dev-internal-key" : null);
    if (!string.IsNullOrEmpty(internalApiKey))
    {
        client.DefaultRequestHeaders.Add("X-Internal-Api-Key", internalApiKey);
    }
});

builder.Services.AddHttpContextAccessor();

// JSON POSTs from page scripts (clinical notes) send the anti-forgery token in this
// header; regular forms keep using the hidden field.
builder.Services.AddAntiforgery(options => options.HeaderName = "RequestVerificationToken");
builder.Services.AddScoped<PanelSession>();
builder.Services.AddScoped<ApiClient>();
builder.Services.AddScoped<PendingRequests>();
// The assistant button's switch, kept a minute per profile (AssistantSwitch).
builder.Services.AddMemoryCache();
builder.Services.AddScoped<AssistantSwitch>();

var app = builder.Build();

if (app.Environment.IsProduction() && string.IsNullOrWhiteSpace(keysPath))
    app.Logger.LogWarning("DATA_PROTECTION_KEYS_PATH is not set: the next redeploy signs everyone out.");

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Railway terminates TLS at its edge; the container only ever sees plain HTTP on
// :8080. Redirecting to HTTPS in-container does nothing useful in production and can
// turn Railway's HTTP healthcheck into a 307. Guard to Development, matching the API.
if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// Security response headers on every panel response. frame-ancestors/DENY stop the panel
// being framed (clickjacking); nosniff pins content types; the CSP allows the panel's own
// inline scripts/styles and its known CDNs (Google Fonts, jsDelivr for Tom Select) but
// keeps everything else same-origin.
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://cdn.jsdelivr.net; " +
        "font-src 'self' https://fonts.gstatic.com data:; " +
        "img-src 'self' data: https:; " +
        "media-src 'self' https:; " +
        "connect-src 'self' https:; " +
        "frame-src 'self' https:; " +
        "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseStaticFiles();

// A browser's first page view goes to the language screen; the choice is kept in
// the culture cookie, which is also the only source of the request language
// (no Accept-Language guessing — the user picks explicitly).
app.UseMiddleware<FirstVisitLanguageMiddleware>();
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(PanelLanguages.English),
    SupportedCultures = PanelLanguages.Supported,
    SupportedUICultures = PanelLanguages.Supported,
    RequestCultureProviders = new List<IRequestCultureProvider> { new CookieRequestCultureProvider() }
});

// A browser that opens an address with no page gets a "page not found" screen instead
// of an empty body. Page scripts (fetch / XHR) keep the bare status code.
app.UseWhen(
    context => !context.Request.WantsStatusCode(),
    branch => branch.UseStatusCodePagesWithReExecute("/error/{0}"));

app.UseRouting();
app.UseAuthentication();
// Before the role check, which would send a therapist home from an owner page first.
app.UseTemporarySecretGate();
app.UseAuthorization();


// Liveness probe for Railway's healthcheck. Public + no I/O: it must return 200
// instantly even if the API is unreachable, so it reflects "is this process alive",
// not "is the backend API reachable". Kept off the default route (which is the
// dashboard and 302-redirects to /Auth/Login when unauthenticated).
app.MapGet("/health", () => Results.Ok("healthy")).AllowAnonymous();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}");


app.Run();

// For the tests (WebApplicationFactory).
public partial class Program { }
