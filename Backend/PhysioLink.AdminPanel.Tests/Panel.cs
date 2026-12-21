using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace PhysioLink.AdminPanel.Tests;

// The panel running in memory against its own FakeApi, and one browser (cookies kept,
// redirects not followed).
public sealed class Panel : WebApplicationFactory<Program>
{
    public FakeApi Api { get; } = new();
    public HttpClient Browser { get; }

    private readonly string? _keysPath;

    // keysPath: where the cookie keys are kept, as DATA_PROTECTION_KEYS_PATH in production.
    public Panel(string? keysPath = null)
    {
        _keysPath = keysPath;
        Browser = CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ApiBaseUrl", "http://api.test/");
        if (_keysPath != null)
            builder.UseSetting("DATA_PROTECTION_KEYS_PATH", _keysPath);
        builder.ConfigureTestServices(services =>
            services.AddHttpClient("PhysioLinkApi").ConfigurePrimaryHttpMessageHandler(() => Api));
    }

    public Task<HttpResponseMessage> GetAsync(string url) => Browser.GetAsync(url);

    // As page scripts do it.
    public Task<HttpResponseMessage> FetchAsync(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return Browser.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PostAsync(string pageWithForm, string url, params (string Name, string Value)[] fields)
    {
        var form = fields.ToDictionary(f => f.Name, f => f.Value);
        form["__RequestVerificationToken"] = await AntiForgeryTokenAsync(pageWithForm);
        return await Browser.PostAsync(url, new FormUrlEncodedContent(form));
    }

    // A file posted from a page's form, as Settings does for a profile photo.
    public async Task<HttpResponseMessage> PostFileAsync(string pageWithForm, string url, byte[] bytes, string contentType = "image/jpeg")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent
        {
            { new StringContent(await AntiForgeryTokenAsync(pageWithForm)), "__RequestVerificationToken" },
            { file, "file", "photo.jpg" }
        };
        return await Browser.PostAsync(url, form);
    }

    public Task<HttpResponseMessage> LoginAsync(bool remember = false) =>
        PostAsync("/Auth/Login", "/Auth/Login", ("Email", "clinic@test"), ("Password", "x"), ("RememberMe", remember ? "true" : "false"));

    // afterPicker runs once the picker is open, just before the PIN is sent.
    public async Task<HttpResponseMessage> UnlockAsync(
        Guid profileId, string secret = FakeApi.Secret, bool keep = false, Action? afterPicker = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/profiles/{profileId}/unlock")
        {
            Content = JsonContent.Create(new { secret, keepSignedIn = keep })
        };
        request.Headers.Add("RequestVerificationToken", await AntiForgeryTokenAsync("/profiles"));
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        afterPicker?.Invoke();
        return await Browser.SendAsync(request);
    }

    // As idle.js does it, from a page of the panel.
    public async Task<HttpResponseMessage> KeepAliveAsync(string page = "/Patients", Action? afterPage = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/profiles/keepalive");
        request.Headers.Add("RequestVerificationToken", await AntiForgeryTokenAsync(page));
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        afterPage?.Invoke();
        return await Browser.SendAsync(request);
    }

    // As change-secret.js does it, from the page that shows the pad or the form.
    public async Task<HttpResponseMessage> ChangeSecretAsync(string page, string current = FakeApi.Secret, string next = "135791", Action? afterPage = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/profiles/change-secret")
        {
            Content = JsonContent.Create(new { currentSecret = current, newSecret = next })
        };
        request.Headers.Add("RequestVerificationToken", await AntiForgeryTokenAsync(page));
        request.Headers.Add("Accept", "application/json");
        afterPage?.Invoke();
        return await Browser.SendAsync(request);
    }

    // As assistant.js does it, from a page of the panel.
    public Task<HttpResponseMessage> AskAssistantAsync(string? message, string page = "/Patients", Action? afterPage = null)
        => PostJsonAsync("/Assistant/Send", new { message }, page, afterPage);

    // A script's JSON POST: the anti-forgery token from a page, in the header.
    public async Task<HttpResponseMessage> PostJsonAsync(string path, object body, string page = "/Patients", Action? afterPage = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("RequestVerificationToken", await AntiForgeryTokenAsync(page));
        request.Headers.Add("Accept", "application/json");
        afterPage?.Invoke();
        return await Browser.SendAsync(request);
    }

    // temporary: the PIN or password is one somebody else chose.
    public static async Task<Panel> UnlockedAsync(string role, bool remember = false, bool keep = false, bool temporary = false)
    {
        var panel = new Panel();
        panel.Api.TemporarySecret = temporary;
        await panel.LoginAsync(remember);
        var unlock = await panel.UnlockAsync(role == "Owner" ? FakeApi.OwnerId : FakeApi.TherapistProfileId, keep: keep);
        Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
        return panel;
    }

    private async Task<string> AntiForgeryTokenAsync(string page)
    {
        var html = await Browser.GetStringAsync(page);
        return Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
    }
}

public static class ResponseExtensions
{
    public static string Location(this HttpResponseMessage response) =>
        response.Headers.Location?.OriginalString.Replace("https://localhost", "").Split('?')[0] ?? "";

    // How long the browser keeps a cookie this response sets; zero when it is deleted,
    // null when the response doesn't set it or it ends with the browser.
    public static TimeSpan? CookieLifetime(this HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies)) return null;
        var cookie = cookies.LastOrDefault(c => c.StartsWith(name + "="));
        var expires = cookie == null ? null : Regex.Match(cookie, "expires=([^;]+)").Groups[1].Value;
        if (string.IsNullOrEmpty(expires)) return null;
        var left = DateTimeOffset.Parse(expires) - DateTimeOffset.UtcNow;
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }
}
