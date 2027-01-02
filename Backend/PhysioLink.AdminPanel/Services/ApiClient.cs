
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Services;

public class ApiClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly PanelSession _session;

    // The panel signs in twice: the clinic's shared login, whose token can only list and
    // unlock profiles, and then a profile, whose token every other call uses.
    private readonly TokenPair _clinic;
    private readonly TokenPair _profile;

    public ApiClient(IHttpClientFactory httpClientFactory, PanelSession session)
    {
        _httpClientFactory = httpClientFactory;
        _session = session;
        _clinic  = new TokenPair(SessionKind.Clinic, session, PanelSession.ClinicTokenCookie, PanelSession.ClinicRefreshCookie);
        _profile = new TokenPair(SessionKind.Profile, session, PanelSession.ProfileTokenCookie, PanelSession.ProfileRefreshCookie);
    }

    // -------------------------------------------------------------------------
    // Infrastructure
    // -------------------------------------------------------------------------

    // One sign-in's tokens during THIS request. ApiClient is registered scoped, so these
    // live for exactly one HTTP request. The refresh token rotates on every use, and
    // Response.Cookies written mid-request are NOT reflected back into Request.Cookies —
    // so without this, a page that makes several API calls would re-read the same expired
    // access token and re-send the already-rotated (now dead) refresh token on every call
    // after the first, failing them all. Once one call refreshes, the rest reuse these.
    private sealed class TokenPair(SessionKind kind, PanelSession session, string accessCookie, string refreshCookie)
    {
        private string? _access;
        private string? _refresh;

        public SessionKind Kind { get; } = kind;
        public SemaphoreSlim RefreshLock { get; } = new(1, 1);

        // Prefer the token refreshed earlier in this request over the (stale) cookie.
        public string? Access => _access ?? session.Read(accessCookie);
        public string? Refresh => _refresh ?? session.Read(refreshCookie);

        // Another call already refreshed past the token this one was rejected with.
        public bool IsNewerThan(string? rejectedToken) => _access is not null && _access != rejectedToken;

        public void Set(string access, string refresh)
        {
            _access = access;
            _refresh = refresh;
        }
    }

    private HttpClient CreateClient(string? accessToken = null)
    {
        var client = _httpClientFactory.CreateClient("PhysioLinkApi");
        if (!string.IsNullOrEmpty(accessToken))
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    // -------------------------------------------------------------------------
    // Token refresh core
    // -------------------------------------------------------------------------

    // Refreshes one sign-in at most once per request. `rejectedToken` is the token the
    // caller was holding when it got a 401; if another call already rotated past it
    // while we waited on the lock, we skip a second (double-rotating) refresh.
    // Returns true if we now hold a usable access token; false if the session is dead.
    private async Task<bool> TryRefreshAsync(TokenPair tokens, string? rejectedToken)
    {
        await tokens.RefreshLock.WaitAsync();
        try
        {
            if (tokens.IsNewerThan(rejectedToken)) return true;
            if (string.IsNullOrEmpty(tokens.Refresh)) return false;

            return tokens.Kind == SessionKind.Profile
                ? await RefreshProfileAsync(tokens.Refresh)
                : await RefreshClinicAsync(tokens.Refresh);
        }
        finally
        {
            tokens.RefreshLock.Release();
        }
    }

    private async Task<bool> RefreshProfileAsync(string refreshToken)
    {
        using var response = await CreateClient().PostAsJsonAsync("api/v1/profiles/refresh", new { RefreshToken = refreshToken });
        if (!response.IsSuccessStatusCode) return false;

        var session = await response.Content.ReadFromJsonAsync<ProfileSessionResponse>();
        if (string.IsNullOrEmpty(session?.AccessToken) || string.IsNullOrEmpty(session.RefreshToken)) return false;

        _profile.Set(session.AccessToken, session.RefreshToken);
        _session.StoreProfileTokens(session);   // for the NEXT request too
        return true;
    }

    private async Task<bool> RefreshClinicAsync(string refreshToken)
    {
        using var response = await CreateClient().PostAsJsonAsync("api/v1/auth/refresh", new { RefreshToken = refreshToken });
        if (!response.IsSuccessStatusCode) return false;

        return StoreClinicTokens(await response.Content.ReadFromJsonAsync<LoginResponse>());
    }

    private bool StoreClinicTokens(LoginResponse? tokens)
    {
        if (string.IsNullOrEmpty(tokens?.AccessToken) || string.IsNullOrEmpty(tokens.RefreshToken)) return false;

        _clinic.Set(tokens.AccessToken, tokens.RefreshToken);
        _session.StoreClinicTokens(tokens.AccessToken, tokens.RefreshToken);
        return true;
    }

    // Runs a call, refreshing once when the token is rejected. Throws
    // SessionExpiredException when that session can no longer be refreshed. Returns the
    // (possibly retried) response: only a 401 ever refreshes, so a 403, a 404 or a
    // server error never ends anyone's session.
    private async Task<HttpResponseMessage> SendAsync(
        TokenPair tokens, Func<HttpClient, Task<HttpResponseMessage>> call, Func<HttpResponseMessage, bool> tokenRejected)
    {
        var usedToken = tokens.Access;
        var response  = await call(CreateClient(usedToken));
        if (!tokenRejected(response)) return response;

        response.Dispose();
        if (!await TryRefreshAsync(tokens, usedToken))
            throw new SessionExpiredException(tokens.Kind);

        var retry = await call(CreateClient(tokens.Access));
        if (!tokenRejected(retry)) return retry;

        retry.Dispose();
        throw new SessionExpiredException(tokens.Kind);
    }

    private static bool IsUnauthorized(HttpResponseMessage response) =>
        response.StatusCode == System.Net.HttpStatusCode.Unauthorized;

    // Every normal call: the unlocked profile's token.
    private async Task<HttpResponseMessage> ExecuteRawWithRefreshAsync(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        var response = await SendAsync(_profile, call, IsUnauthorized);

        // The PIN or password became a temporary one without this browser knowing.
        // Unlocking again leads to the page that replaces it.
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden
            && await ReadErrorCodeAsync(response) == "must_change_secret")
        {
            response.Dispose();
            throw new SessionExpiredException(SessionKind.Profile);
        }
        return response;
    }

    // The API's { code }, or null when the body has none. Can be called again on the same
    // response (ExecuteRawWithRefreshAsync reads a 403's code first): the body is buffered
    // and read as a string, not as a stream that a first read leaves at its end.
    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync();
            var body = await response.Content.ReadAsStringAsync();
            return System.Text.Json.JsonSerializer.Deserialize<ErrorMessageResponse>(body, ErrorJson)?.Code;
        }
        catch { return null; /* empty or non-JSON body */ }
    }

    private static readonly System.Text.Json.JsonSerializerOptions ErrorJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    // Returns a deserialized T, or null on a non-auth failure. Throws on expired session.
    private async Task<T?> ExecuteWithRefreshAsync<T>(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        using var response = await ExecuteRawWithRefreshAsync(call);
        if (!response.IsSuccessStatusCode) return default;
        return await response.Content.ReadFromJsonAsync<T>();
    }

    // Returns true on success, false on a non-auth failure. Throws on expired session.
    private async Task<bool> ExecuteWithRefreshAsync(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        using var response = await ExecuteRawWithRefreshAsync(call);
        return response.IsSuccessStatusCode;
    }

    // -------------------------------------------------------------------------
    // Auth: the clinic login
    // -------------------------------------------------------------------------

    public async Task<LoginResponse?> LoginAsync(LoginRequest loginRequest)
    {
        using var response = await CreateClient().PostAsJsonAsync("api/v1/auth/login", loginRequest);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<LoginResponse>();
    }

    // Asks for the owner's own (management) password again before a destructive action.
    // The API resolves the profile from the bearer token, so only the password travels.
    // Returns false for a wrong password (API answers 400, which keeps 401 meaning
    // "token expired").
    public Task<bool> VerifyPasswordAsync(string password)
        => ExecuteWithRefreshAsync(
               c => c.PostAsJsonAsync("api/v1/auth/verify-password", new { Password = password }));

    // Ends both sign-ins on the API. The profile's and the clinic's are separate there.
    public async Task LogoutAsync()
    {
        await SwitchProfileAsync();

        if (_clinic.Refresh is { Length: > 0 } refreshToken)
            (await CreateClient().PostAsJsonAsync("api/v1/auth/logout", new { RefreshToken = refreshToken })).Dispose();
    }

    // -------------------------------------------------------------------------
    // Profiles: the picker. Listing and unlocking use the clinic's token.
    // -------------------------------------------------------------------------

    // Null when the API couldn't answer.
    public async Task<List<ProfileSummaryResponse>?> GetProfilesAsync()
    {
        using var response = await SendAsync(_clinic, c => c.GetAsync("api/v1/profiles"), IsUnauthorized);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<List<ProfileSummaryResponse>>();
    }

    // A profile's picture for the picker's tiles, with the clinic login like the list.
    // Null when it has none.
    public async Task<(byte[] Bytes, string ContentType)?> GetProfilePhotoAsync(Guid profileId)
    {
        using var response = await SendAsync(_clinic, c => c.GetAsync($"api/v1/profiles/{profileId}/photo"), IsUnauthorized);
        if (!response.IsSuccessStatusCode) return null;

        var bytes = await response.Content.ReadAsByteArrayAsync();
        return (bytes, response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream");
    }

    // The unlocked profile as the picker lists it. Null when the API couldn't answer.
    public Task<ProfileSummaryResponse?> GetMyProfileAsync()
        => ExecuteWithRefreshAsync<ProfileSummaryResponse>(c => c.GetAsync("api/v1/profiles/me"));

    // The unlocked profile's own photo. Buffered once so a 401-then-refresh retry can build
    // fresh content (HttpContent can't be replayed).
    public async Task<(bool Success, string? Error)> UploadMyPhotoAsync(IFormFile file)
    {
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms);
            bytes = ms.ToArray();
        }
        var fileName = file.FileName;
        var contentType = file.ContentType;

        using var response = await ExecuteRawWithRefreshAsync(c =>
        {
            var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(bytes);
            if (!string.IsNullOrEmpty(contentType))
                fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(fileContent, "file", fileName);
            return c.PutAsync("api/v1/profiles/me/photo", form);
        });

        return response.IsSuccessStatusCode ? (true, null) : (false, await ReadMessageAsync(response));
    }

    public Task<bool> RemoveMyPhotoAsync()
        => ExecuteWithRefreshAsync(c => c.DeleteAsync("api/v1/profiles/me/photo"));

    public async Task<UnlockResponse> UnlockProfileAsync(Guid profileId, string secret, bool keepSignedIn)
    {
        // A wrong PIN and an expired clinic token are both a 401. Only a rejected token
        // carries this header, and it never reached the PIN check, so the retry after a
        // refresh can't cost someone a second attempt.
        static bool ClinicTokenRejected(HttpResponseMessage r) => IsUnauthorized(r) && r.Headers.WwwAuthenticate.Count > 0;

        using var response = await SendAsync(_clinic,
            c => c.PostAsJsonAsync($"api/v1/profiles/{profileId}/unlock", new { Secret = secret, KeepSignedIn = keepSignedIn }),
            ClinicTokenRejected);

        if (response.IsSuccessStatusCode)
        {
            var session = await response.Content.ReadFromJsonAsync<ProfileSessionResponse>();
            return string.IsNullOrEmpty(session?.AccessToken)
                ? new UnlockResponse(UnlockStatus.Failed)
                : new UnlockResponse(UnlockStatus.Unlocked, session);
        }

        return new UnlockResponse(response.StatusCode switch
        {
            System.Net.HttpStatusCode.Unauthorized => UnlockStatus.WrongSecret,
            System.Net.HttpStatusCode.Locked       => UnlockStatus.Locked,
            System.Net.HttpStatusCode.Conflict     => UnlockStatus.NotSet,
            System.Net.HttpStatusCode.BadRequest   => UnlockStatus.Malformed,
            _                                      => UnlockStatus.Failed
        });
    }

    // Replaces the unlocked profile's own PIN or password. Returns its new session, or
    // the API's code for why not: wrong_secret, locked, invalid_secret, weak_secret or
    // same_secret (null for anything else).
    public async Task<(ProfileSessionResponse? Session, string? Code)> ChangeSecretAsync(string currentSecret, string newSecret)
    {
        // The refresh token is read inside the call: a refresh on the way replaces it.
        using var response = await ExecuteRawWithRefreshAsync(c => c.PostAsJsonAsync("api/v1/profiles/me/secret",
            new { CurrentSecret = currentSecret, NewSecret = newSecret, RefreshToken = _profile.Refresh }));
        if (!response.IsSuccessStatusCode)
            return (null, await ReadErrorCodeAsync(response));

        var session = await response.Content.ReadFromJsonAsync<ProfileSessionResponse>();
        if (string.IsNullOrEmpty(session?.AccessToken)) return (null, null);

        _profile.Set(session.AccessToken, session.RefreshToken);
        return (session, null);
    }

    // Ends the profile's session on the API, refreshing first if its token has run out.
    // One that can't be refreshed any more is over already.
    // Counts as use: the API ends a shared device's profile after 12 minutes without a
    // refresh, and the panel's idle timer calls this while somebody is working. False
    // when the profile's session is already gone.
    public async Task<bool> KeepProfileAliveAsync()
    {
        await _profile.RefreshLock.WaitAsync();
        try
        {
            return !string.IsNullOrEmpty(_profile.Refresh) && await RefreshProfileAsync(_profile.Refresh);
        }
        finally
        {
            _profile.RefreshLock.Release();
        }
    }

    public async Task SwitchProfileAsync()
    {
        if (string.IsNullOrEmpty(_profile.Refresh)) return;
        try
        {
            // Read inside the call: a refresh on the way replaces the token.
            (await ExecuteRawWithRefreshAsync(
                c => c.PostAsJsonAsync("api/v1/profiles/switch", new { RefreshToken = _profile.Refresh }))).Dispose();
        }
        catch (SessionExpiredException) { }
    }

    // -------------------------------------------------------------------------
    // Dashboard
    // -------------------------------------------------------------------------

    public Task<DashboardStatsResponse?> GetDashboardStatsAsync()
        => ExecuteWithRefreshAsync<DashboardStatsResponse>(
               c => c.GetAsync("api/v1/admin/dashboard"));

    public Task<DashboardInsightsResponse?> GetDashboardInsightsAsync()
        => ExecuteWithRefreshAsync<DashboardInsightsResponse>(
               c => c.GetAsync("api/v1/admin/dashboard/insights"));

    // Polled in the background, so it deliberately never refreshes the session: a
    // refresh racing one from a page the user just opened would spend the same
    // refresh token twice and sign them out. The caller handles the 401 instead.
    public async Task<(System.Net.HttpStatusCode Status, List<DashboardActivityItem> Items)> GetDashboardActivityAsync()
    {
        using var response = await CreateClient(_profile.Access).GetAsync("api/v1/admin/dashboard/activity");
        var items = response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<List<DashboardActivityItem>>()
            : null;
        return (response.StatusCode, items ?? []);
    }

    // -------------------------------------------------------------------------
    // Therapists
    // -------------------------------------------------------------------------

    public Task<PagedResult<TherapistResponse>?> GetTherapistsAsync(int page, int pageSize)
        => ExecuteWithRefreshAsync<PagedResult<TherapistResponse>>(
               c => c.GetAsync($"api/v1/admin/therapists?page={page}&pageSize={pageSize}"));

    public Task<TherapistResponse?> GetTherapistByIdAsync(Guid id)
        => ExecuteWithRefreshAsync<TherapistResponse>(
               c => c.GetAsync($"api/v1/admin/therapists/{id}"));

    public Task<bool> CreateTherapistAsync(CreateTherapistRequest request)
        => ExecuteWithRefreshAsync(
               c => c.PostAsJsonAsync("api/v1/admin/therapists", request));

    public Task<bool> UpdateTherapistAsync(Guid id, UpdateTherapistRequest request)
        => ExecuteWithRefreshAsync(
               c => c.PutAsJsonAsync($"api/v1/admin/therapists/{id}", request));

    // Their patients move to moveToTherapistId, or become unassigned when it is null.
    public async Task<bool> DeactivateTherapistAsync(Guid id, Guid? moveToTherapistId = null)
    {
        var url = moveToTherapistId is { } target
            ? $"api/v1/admin/therapists/{id}?moveTo={target}"
            : $"api/v1/admin/therapists/{id}";
        using var response = await ExecuteRawWithRefreshAsync(c => c.DeleteAsync(url));
        return response.IsSuccessStatusCode;
    }

    // -------------------------------------------------------------------------
    // Therapist PINs (the owner's)
    // -------------------------------------------------------------------------

    // Null when the API couldn't answer.
    public Task<List<TherapistPinResponse>?> GetTherapistPinsAsync()
        => ExecuteWithRefreshAsync<List<TherapistPinResponse>>(
               c => c.GetAsync("api/v1/profiles/therapists"));

    public Task<TherapistPinResponse?> ResetPinAsync(Guid profileId, string temporaryPin)
        => ExecuteWithRefreshAsync<TherapistPinResponse>(
               c => c.PostAsJsonAsync($"api/v1/profiles/{profileId}/reset-pin", new { TemporaryPin = temporaryPin }));

    public Task<TherapistPinResponse?> UnlockTherapistAsync(Guid profileId)
        => ExecuteWithRefreshAsync<TherapistPinResponse>(
               c => c.PostAsync($"api/v1/profiles/{profileId}/unlock-account", null));

    // -------------------------------------------------------------------------
    // Patients
    // -------------------------------------------------------------------------

    public Task<PagedResult<PatientResponse>?> GetPatientsAsync(int page, int pageSize, Guid? therapistId, string? search = null)
    {
        var url = $"api/v1/admin/patients?page={page}&pageSize={pageSize}";
        if (therapistId.HasValue)             url += $"&therapistId={therapistId.Value}";
        if (!string.IsNullOrEmpty(search))    url += $"&search={Uri.EscapeDataString(search)}";
        return ExecuteWithRefreshAsync<PagedResult<PatientResponse>>(c => c.GetAsync(url));
    }

    public Task<PatientDetailResponse?> GetPatientByIdAsync(Guid id)
        => ExecuteWithRefreshAsync<PatientDetailResponse>(
               c => c.GetAsync($"api/v1/admin/patients/{id}"));

    // Both return the API's message on failure (e.g. "An active account already exists
    // for 'sara'.") so the panel can say why, instead of a generic error.
    public async Task<(PatientResponse? Patient, string? Error)> CreatePatientAsync(CreatePatientRequest request)
    {
        var response = await ExecuteRawWithRefreshAsync(
            c => c.PostAsJsonAsync("api/v1/admin/patients", request));
        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<PatientResponse>(), null);

        return (null, await ReadErrorMessageAsync(response));
    }

    public async Task<(bool Success, string? Error)> UpdatePatientAsync(Guid id, UpdatePatientRequest request)
    {
        var response = await ExecuteRawWithRefreshAsync(
            c => c.PutAsJsonAsync($"api/v1/admin/patients/{id}", request));
        if (response.IsSuccessStatusCode) return (true, null);

        return (false, await ReadErrorMessageAsync(response));
    }

    // Only 4xx bodies carry a message meant for the user; a 5xx body is a stack trace.
    private static async Task<string?> ReadErrorMessageAsync(HttpResponseMessage response)
    {
        if ((int)response.StatusCode >= 500) return null;
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ErrorMessageResponse>();
            return problem?.Message;
        }
        catch { return null; /* non-JSON body */ }
    }

    public Task<bool> SetPatientActiveAsync(Guid id, bool isActive)
        => ExecuteWithRefreshAsync(
               c => c.PutAsJsonAsync($"api/v1/admin/patients/{id}/active", new { isActive }));

    public async Task<(bool Success, string? Error)> SendExerciseReminderAsync(Guid patientId)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PostAsync($"api/v1/admin/patients/{patientId}/exercise-reminder", null));
        if (response.IsSuccessStatusCode) return (true, null);

        return (false, await ReadErrorMessageAsync(response));
    }

    public Task<bool> DeactivatePatientAsync(Guid id)
        => ExecuteWithRefreshAsync(
               c => c.DeleteAsync($"api/v1/admin/patients/{id}"));

    public Task<PatientProgressResponse?> GetPatientProgressAsync(Guid patientId, int weekOffset)
        => ExecuteWithRefreshAsync<PatientProgressResponse>(
               c => c.GetAsync($"api/v1/admin/patients/{patientId}/progress?weekOffset={weekOffset}"));

    // -------------------------------------------------------------------------
    // Patient attachments
    // -------------------------------------------------------------------------

    public Task<List<PatientAttachmentResponse>?> GetPatientAttachmentsAsync(Guid patientId)
        => ExecuteWithRefreshAsync<List<PatientAttachmentResponse>>(
               c => c.GetAsync($"api/v1/admin/patients/{patientId}/attachments"));

    // Forwards the uploaded file to the API as multipart/form-data. Returns the API's
    // error message (e.g. "That file type isn't allowed.") on a 400 so the panel can show it.
    public async Task<(bool Success, string? Error)> UploadPatientAttachmentAsync(Guid patientId, IFormFile file)
    {
        // Buffer the upload once. HttpContent can't be replayed, so a 401-then-refresh
        // retry needs a fresh content instance each attempt — hence the factory below.
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms);
            bytes = ms.ToArray();
        }
        var fileName = file.FileName;
        var contentType = file.ContentType;

        var response = await ExecuteRawWithRefreshAsync(c =>
        {
            var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(bytes);
            if (!string.IsNullOrEmpty(contentType))
                fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(fileContent, "file", fileName);
            return c.PostAsync($"api/v1/admin/patients/{patientId}/attachments", form);
        });

        if (response.IsSuccessStatusCode) return (true, null);

        string? error = null;
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ErrorMessageResponse>();
            error = problem?.Message;
        }
        catch { /* non-JSON body; fall through to generic message */ }

        return (false, error ?? "Upload failed. Please try again.");
    }

    // Returns the raw file so the panel controller can stream it to the browser.
    public async Task<(byte[] Bytes, string ContentType, string FileName)?> DownloadPatientAttachmentAsync(Guid patientId, Guid attachmentId)
    {
        var response = await ExecuteRawWithRefreshAsync(
            c => c.GetAsync($"api/v1/admin/patients/{patientId}/attachments/{attachmentId}/download"));
        if (!response.IsSuccessStatusCode) return null;

        var bytes = await response.Content.ReadAsByteArrayAsync();
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? "attachment";
        return (bytes, contentType, fileName);
    }

    public Task<bool> DeletePatientAttachmentAsync(Guid patientId, Guid attachmentId)
        => ExecuteWithRefreshAsync(
               c => c.DeleteAsync($"api/v1/admin/patients/{patientId}/attachments/{attachmentId}"));

    // -------------------------------------------------------------------------
    // Settings: the clinic's details and logo, and the admin's own password
    // -------------------------------------------------------------------------

    public Task<ClinicSettingsResponse?> GetClinicSettingsAsync()
        => ExecuteWithRefreshAsync<ClinicSettingsResponse>(
               c => c.GetAsync("api/v1/admin/settings/clinic"));

    // The owner's switch for the AI assistant.
    public Task<bool> SetAssistantEnabledAsync(bool enabled)
        => ExecuteWithRefreshAsync(
               c => c.PutAsJsonAsync("api/v1/admin/settings/clinic/assistant", new { Enabled = enabled }));

    public async Task<(bool Success, string? Error)> UpdateClinicSettingsAsync(UpdateClinicSettingsRequest request)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PutAsJsonAsync("api/v1/admin/settings/clinic", request));
        return response.IsSuccessStatusCode ? (true, null) : (false, await ReadMessageAsync(response));
    }

    public async Task<WorkingHoursResult> UpdateWorkingHoursAsync(UpdateWorkingHoursRequest request)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PutAsJsonAsync("api/v1/admin/settings/clinic/hours", request));

        if (response.IsSuccessStatusCode)
        {
            var saved = await response.Content.ReadFromJsonAsync<WorkingHoursSavedResponse>();
            return new WorkingHoursResult(true, WithdrawnSlots: saved?.WithdrawnSlots ?? 0);
        }

        // The only 409 here: booked or requested slots fall outside the new hours.
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            try
            {
                var refused = await response.Content.ReadFromJsonAsync<WorkingHoursSavedResponse>();
                return new WorkingHoursResult(false, Slots: refused?.Slots ?? 0);
            }
            catch
            {
                return new WorkingHoursResult(false);
            }
        }

        return new WorkingHoursResult(false, Error: await ReadMessageAsync(response));
    }

    // Forwards the image to the API. Buffered once so a 401-then-refresh retry can
    // build fresh content (HttpContent can't be replayed).
    public async Task<(bool Success, string? Error)> UploadClinicLogoAsync(IFormFile file)
    {
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms);
            bytes = ms.ToArray();
        }
        var fileName = file.FileName;
        var contentType = file.ContentType;

        using var response = await ExecuteRawWithRefreshAsync(c =>
        {
            var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(bytes);
            if (!string.IsNullOrEmpty(contentType))
                fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(fileContent, "file", fileName);
            return c.PutAsync("api/v1/admin/settings/clinic/logo", form);
        });

        return response.IsSuccessStatusCode ? (true, null) : (false, await ReadMessageAsync(response));
    }

    // The logo's bytes, or null when the clinic has none.
    public async Task<(byte[] Bytes, string ContentType)?> GetClinicLogoAsync()
    {
        using var response = await ExecuteRawWithRefreshAsync(c => c.GetAsync("api/v1/admin/settings/clinic/logo"));
        if (!response.IsSuccessStatusCode) return null;

        var bytes = await response.Content.ReadAsByteArrayAsync();
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        return (bytes, contentType);
    }

    public Task<bool> RemoveClinicLogoAsync()
        => ExecuteWithRefreshAsync(c => c.DeleteAsync("api/v1/admin/settings/clinic/logo"));

    // The clinic's shared login password. The API signs every other device out, open
    // profiles included, and hands back a new clinic session for this one.
    public async Task<(bool Success, string? Error)> ChangeAdminPasswordAsync(ChangeAdminPasswordRequest request)
    {
        using var response = await ExecuteRawWithRefreshAsync(c =>
        {
            // Read inside the call: a refresh on the way replaces the token.
            request.RefreshToken = _profile.Refresh;
            return c.PostAsJsonAsync("api/v1/admin/settings/password", request);
        });
        if (!response.IsSuccessStatusCode)
            return (false, await ReadMessageAsync(response));

        StoreClinicTokens(await response.Content.ReadFromJsonAsync<LoginResponse>());
        return (true, null);
    }

    // The API's { message } body, or null (non-JSON bodies, validation problems, 5xx).
    private static async Task<string?> ReadMessageAsync(HttpResponseMessage response)
    {
        if ((int)response.StatusCode >= 500) return null;
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorMessageResponse>();
            return body?.Message;
        }
        catch
        {
            return null;
        }
    }

    // -------------------------------------------------------------------------
    // Appointments / Recent
    // -------------------------------------------------------------------------

    public Task<PagedResult<AppointmentSummaryResponse>?> GetUpcomingAppointmentsAsync(int count)
    {
        // Cutoff is "now", not start-of-today — a past-today appointment (its time
        // already gone by) must not show up here, even though it still counts toward
        // the separate "Today's Appointments" stat, which totals the whole day.
        // Bare UTC wall clock (no "Z"): the API model binder would otherwise convert an
        // offset-bearing value into the API server's local zone.
        var from = Uri.EscapeDataString(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss"));
        // Dashboard "Upcoming Appointments" — confirmed only, so a pending request
        // or a rejected/cancelled/expired one doesn't show as if it were happening.
        return ExecuteWithRefreshAsync<PagedResult<AppointmentSummaryResponse>>(
                   c => c.GetAsync($"api/v1/admin/appointments?page=1&pageSize={count}&from={from}&status=Confirmed"));
    }

    // The dashboard's schedule: confirmed appointments from the start of the clinic's day,
    // soonest first. One page is more than a clinic books in a day.
    public Task<PagedResult<AppointmentSummaryResponse>?> GetConfirmedAppointmentsFromTodayAsync()
    {
        var from = Uri.EscapeDataString(ClinicTime.ToUtc(ClinicTime.Today).ToString("yyyy-MM-ddTHH:mm:ss"));
        return ExecuteWithRefreshAsync<PagedResult<AppointmentSummaryResponse>>(
                   c => c.GetAsync($"api/v1/admin/appointments?page=1&pageSize=100&from={from}&status=Confirmed"));
    }

    public Task<PagedResult<PatientResponse>?> GetRecentPatientsAsync(int count)
        => ExecuteWithRefreshAsync<PagedResult<PatientResponse>>(
               c => c.GetAsync($"api/v1/admin/patients?page=1&pageSize={count}"));

    // -------------------------------------------------------------------------
    // Exercises
    // Backend returns List<AdminExerciseDto> — no pagination wrapper.
    // search/difficulty are forwarded for future backend support; currently ignored by the API.
    // -------------------------------------------------------------------------

    public async Task<List<ExerciseResponse>?> GetExercisesAsync(string? search = null, string? difficulty = null, string? category = null)
    {
        var url = "api/v1/admin/exercises";
        var qs  = new List<string>();
        if (!string.IsNullOrEmpty(search))     qs.Add($"search={Uri.EscapeDataString(search)}");
        if (!string.IsNullOrEmpty(difficulty)) qs.Add($"difficulty={Uri.EscapeDataString(difficulty)}");
        if (!string.IsNullOrEmpty(category))   qs.Add($"category={Uri.EscapeDataString(category)}");
        if (qs.Count > 0) url += "?" + string.Join("&", qs);

        try
        {
            return await ExecuteWithRefreshAsync<List<ExerciseResponse>>(c => c.GetAsync(url));
        }
        catch (System.Text.Json.JsonException)
        {
            // Deserialization failed (e.g. unexpected enum format from API).
            // Return null so the caller can handle gracefully.
            return null;
        }
    }

    public Task<ExerciseResponse?> GetExerciseByIdAsync(Guid id)
        => ExecuteWithRefreshAsync<ExerciseResponse>(
               c => c.GetAsync($"api/v1/admin/exercises/{id}"));

    public Task<bool> CreateExerciseAsync(CreateExerciseRequest request)
        => ExecuteWithRefreshAsync(c => c.PostAsJsonAsync("api/v1/admin/exercises", request));

    // -------------------------------------------------------------------------
    // Assignments
    // -------------------------------------------------------------------------

    public Task<AssignmentResponse?> GetAssignmentByIdAsync(Guid assignmentId)
        => ExecuteWithRefreshAsync<AssignmentResponse>(
               c => c.GetAsync($"api/v1/admin/assignments/{assignmentId}"));

    public Task<bool> AssignExerciseAsync(Guid patientId, AssignExerciseRequest request)
        => ExecuteWithRefreshAsync(c => c.PostAsJsonAsync($"api/v1/admin/patients/{patientId}/assignments", request));

    public Task<bool> UpdateAssignmentAsync(Guid assignmentId, UpdateAssignmentRequest request)
        => ExecuteWithRefreshAsync(c => c.PutAsJsonAsync($"api/v1/admin/assignments/{assignmentId}", request));

    public Task<bool> DeleteAssignmentAsync(Guid assignmentId)
        => ExecuteWithRefreshAsync(c => c.DeleteAsync($"api/v1/admin/assignments/{assignmentId}"));

    // -------------------------------------------------------------------------
    // Appointments
    // -------------------------------------------------------------------------

    public Task<PagedResult<AppointmentSummaryResponse>?> GetAppointmentsAsync(
        int page, int pageSize, Guid? patientId = null, string? status = null,
        DateTime? from = null, DateTime? to = null, string? therapistName = null)
    {
        var qs = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };
        if (patientId.HasValue)          qs.Add($"patientId={patientId.Value}");
        if (!string.IsNullOrEmpty(status)) qs.Add($"status={Uri.EscapeDataString(status)}");
        if (from.HasValue)               qs.Add($"from={Uri.EscapeDataString(from.Value.ToString("yyyy-MM-ddTHH:mm:ss"))}");
        if (to.HasValue)                 qs.Add($"to={Uri.EscapeDataString(to.Value.ToString("yyyy-MM-ddTHH:mm:ss"))}");
        if (!string.IsNullOrEmpty(therapistName)) qs.Add($"therapistName={Uri.EscapeDataString(therapistName)}");

        return ExecuteWithRefreshAsync<PagedResult<AppointmentSummaryResponse>>(
            c => c.GetAsync($"api/v1/admin/appointments?{string.Join("&", qs)}"));
    }

    // Archive of past-due appointments (Completed / Rejected / Expired / Cancelled).
    public Task<PagedResult<AppointmentSummaryResponse>?> GetAppointmentHistoryAsync(
        int page, int pageSize, string? status = null, string? therapistName = null)
    {
        var qs = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };
        if (!string.IsNullOrEmpty(status))        qs.Add($"status={Uri.EscapeDataString(status)}");
        if (!string.IsNullOrEmpty(therapistName)) qs.Add($"therapistName={Uri.EscapeDataString(therapistName)}");

        return ExecuteWithRefreshAsync<PagedResult<AppointmentSummaryResponse>>(
            c => c.GetAsync($"api/v1/admin/appointments/history?{string.Join("&", qs)}"));
    }

    public Task<AppointmentSummaryResponse?> GetAppointmentByIdAsync(Guid id)
        => ExecuteWithRefreshAsync<AppointmentSummaryResponse>(c => c.GetAsync($"api/v1/admin/appointments/{id}"));

    public async Task<(bool Success, string? Error)> CreateAppointmentAsync(CreateAppointmentRequest request)
    {
        var response = await ExecuteRawWithRefreshAsync(
            c => c.PostAsJsonAsync("api/v1/admin/appointments", request));
        if (response.IsSuccessStatusCode) return (true, null);
        var body = await response.Content.ReadAsStringAsync();
        return (false, $"{(int)response.StatusCode} {response.ReasonPhrase}: {body}");
    }

    public async Task<(bool Success, string? Error)> UpdateAppointmentAsync(Guid id, UpdateAppointmentRequest request)
    {
        var response = await ExecuteRawWithRefreshAsync(
            c => c.PutAsJsonAsync($"api/v1/admin/appointments/{id}", request));
        if (response.IsSuccessStatusCode) return (true, null);
        var body = await response.Content.ReadAsStringAsync();
        return (false, $"{(int)response.StatusCode} {response.ReasonPhrase}: {body}");
    }

    public Task<bool> CancelAppointmentAsync(Guid id)
        => ExecuteWithRefreshAsync(c => c.DeleteAsync($"api/v1/admin/appointments/{id}"));

    // -------------------------------------------------------------------------
    // Slot scheduling (spec Phase 2 / 6)
    // -------------------------------------------------------------------------

    public Task<SlotGridResponse?> GetTherapistScheduleAsync(Guid therapistId, DateTime weekStart)
        => ExecuteWithRefreshAsync<SlotGridResponse>(
               c => c.GetAsync($"api/v1/admin/therapists/{therapistId}/slots?weekStart={weekStart:yyyy-MM-dd}"));

    // scheduledAt is sent as a bare wall-clock string (no offset) so it is never
    // shifted by a server timezone; the API interprets it as UTC.
    public Task<bool> CreateSlotAsync(Guid therapistId, DateTime scheduledAtUtc)
        => ExecuteWithRefreshAsync(
               c => c.PostAsJsonAsync($"api/v1/admin/therapists/{therapistId}/slots",
                   new { scheduledAt = scheduledAtUtc.ToString("yyyy-MM-ddTHH:mm:ss") }));

    public Task<bool> DeleteSlotAsync(Guid therapistId, DateTime scheduledAtUtc)
        => ExecuteWithRefreshAsync(
               c => c.DeleteAsync($"api/v1/admin/therapists/{therapistId}/slots?scheduledAt={Uri.EscapeDataString(scheduledAtUtc.ToString("yyyy-MM-ddTHH:mm:ss"))}"));

    // Available slots for one therapist — the options in the "New Appointment" modal.
    public Task<List<TherapistSlotResponse>?> GetTherapistAvailableSlotsAsync(Guid therapistId)
        => ExecuteWithRefreshAsync<List<TherapistSlotResponse>>(
               c => c.GetAsync($"api/v1/admin/therapists/{therapistId}/slots/available"));

    // -------------------------------------------------------------------------
    // Appointment requests queue + decisions (spec Phase 4 / 6)
    // -------------------------------------------------------------------------

    public Task<List<AppointmentRequestResponse>?> GetAppointmentRequestsAsync(Guid? therapistId)
    {
        var url = "api/v1/admin/appointments/requests";
        if (therapistId.HasValue) url += $"?therapistId={therapistId.Value}";
        return ExecuteWithRefreshAsync<List<AppointmentRequestResponse>>(c => c.GetAsync(url));
    }

    public Task<bool> AcceptAppointmentRequestAsync(Guid id)
        => ExecuteWithRefreshAsync(c => c.PutAsync($"api/v1/admin/appointments/{id}/accept", null));

    public Task<bool> RejectAppointmentRequestAsync(Guid id)
        => ExecuteWithRefreshAsync(c => c.PutAsync($"api/v1/admin/appointments/{id}/reject", null));

    // The assistant's request cards: like the two calls above, but a request someone else
    // already decided (or that expired) is told apart from a failure, so the card can say so.
    // A Sina booking card's Confirm: the New Appointment modal's call, with the slot the card
    // shows. The API claims the slot only while it is still open, so this can't double-book.
    public async Task<BookingResult> BookAppointmentAsync(Guid patientId, Guid slotId, DateTime scheduledAtUtc, string title)
    {
        var request = new CreateAppointmentRequest
        {
            PatientId = patientId,
            SlotId = slotId,
            AppointmentTime = scheduledAtUtc,
            Title = title
        };
        using var response = await ExecuteRawWithRefreshAsync(c => c.PostAsJsonAsync("api/v1/admin/appointments", request));
        if (response.IsSuccessStatusCode) return BookingResult.Done;
        return response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Conflict
            ? BookingResult.Unavailable
            : BookingResult.Failed;
    }

    public async Task<RequestDecisionResult> DecideAppointmentRequestAsync(Guid id, bool accept)
    {
        var url = $"api/v1/admin/appointments/{id}/{(accept ? "accept" : "reject")}";
        using var response = await ExecuteRawWithRefreshAsync(c => c.PutAsync(url, null));
        if (response.IsSuccessStatusCode) return RequestDecisionResult.Done;
        return response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Conflict
            ? RequestDecisionResult.NotPending
            : RequestDecisionResult.Failed;
    }

    // Cancels a previously-confirmed appointment (-> CancelledByClinic, slot freed).
    // Distinct from CancelAppointmentAsync which soft-deletes via the legacy endpoint.
    public Task<bool> CancelConfirmedAppointmentAsync(Guid id)
        => ExecuteWithRefreshAsync(c => c.PutAsync($"api/v1/admin/appointments/{id}/cancel", null));

    // -------------------------------------------------------------------------
    // Assistant
    // The API runs the agent as the unlocked profile. Messages can name patients:
    // never log them.
    // -------------------------------------------------------------------------

    // history: the chat so far, whole exchanges, oldest first; the API checks it.
    // The reply, or why there is none: the refusals the user can do something about get
    // their own message in the panel.
    public async Task<AssistantAskResult> AskAssistantAsync(string message, IReadOnlyList<AssistantHistoryItem>? history = null)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PostAsJsonAsync("api/v1/admin/assistant/messages", new { Message = message, History = history ?? [] }));

        if (response.IsSuccessStatusCode)
        {
            var reply = await response.Content.ReadFromJsonAsync<AssistantReplyResponse>();
            return new AssistantAskResult(reply, reply is null ? AssistantRefusal.Failed : AssistantRefusal.None);
        }

        var code = await ReadErrorCodeAsync(response);
        var refusal = (response.StatusCode, code) switch
        {
            // The clinic's cap for today (the API's AssistantController).
            (System.Net.HttpStatusCode.TooManyRequests, "assistant_daily_limit") => AssistantRefusal.DailyLimit,
            // The per-profile limit: the rate limiter answers with no body.
            (System.Net.HttpStatusCode.TooManyRequests, _) => AssistantRefusal.TooFast,
            (System.Net.HttpStatusCode.Forbidden, "assistant_disabled") => AssistantRefusal.TurnedOff,
            _ => AssistantRefusal.Failed
        };
        return new AssistantAskResult(null, refusal);
    }

    // One of Sina's answers read aloud, as MP3; null when there is no voice right now.
    public async Task<byte[]?> SpeakAssistantAsync(string text)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PostAsJsonAsync("api/v1/admin/assistant/speech", new { Text = text }));
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync() : null;
    }

    // -------------------------------------------------------------------------
    // Clinical notes
    // Every call keeps the status code and ProblemDetails body (ClinicalNoteApiResult),
    // because 400 field errors and the 409 codes each need their own answer.
    // Note content is clinical data: never log it.
    // -------------------------------------------------------------------------

    public Task<ClinicalNoteApiResult<List<ClinicalNoteTemplateResponse>>> GetClinicalNoteTemplatesAsync()
        => SendClinicalNoteAsync<List<ClinicalNoteTemplateResponse>>(
               c => c.GetAsync("api/v1/admin/clinical-note-templates"));

    public Task<ClinicalNoteApiResult<ClinicalNoteTemplateResponse>> GetClinicalNoteTemplateAsync(string key, int version)
        => SendClinicalNoteAsync<ClinicalNoteTemplateResponse>(
               c => c.GetAsync($"api/v1/admin/clinical-note-templates/{Uri.EscapeDataString(key)}/versions/{version}"));

    public Task<ClinicalNoteApiResult<PagedResult<ClinicalNoteSummaryResponse>>> GetClinicalNotesAsync(
        Guid patientId, string? noteType, string? status, int page, int pageSize)
    {
        var url = $"api/v1/admin/patients/{patientId}/clinical-notes?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrEmpty(noteType)) url += $"&type={Uri.EscapeDataString(noteType)}";
        if (!string.IsNullOrEmpty(status))   url += $"&status={Uri.EscapeDataString(status)}";
        return SendClinicalNoteAsync<PagedResult<ClinicalNoteSummaryResponse>>(c => c.GetAsync(url));
    }

    // Succeeds with a null Value (204) when the patient has no signed note of that type.
    public Task<ClinicalNoteApiResult<ClinicalNoteSummaryResponse>> GetLatestSignedClinicalNoteAsync(Guid patientId, string? noteType)
    {
        var url = $"api/v1/admin/patients/{patientId}/clinical-notes/latest-signed";
        if (!string.IsNullOrEmpty(noteType)) url += $"?type={Uri.EscapeDataString(noteType)}";
        return SendClinicalNoteAsync<ClinicalNoteSummaryResponse>(c => c.GetAsync(url));
    }

    public Task<ClinicalNoteApiResult<ClinicalNoteResponse>> CreateClinicalNoteAsync(Guid patientId, CreateClinicalNoteRequest request)
        => SendClinicalNoteAsync<ClinicalNoteResponse>(
               c => c.PostAsJsonAsync($"api/v1/admin/patients/{patientId}/clinical-notes", request));

    public Task<ClinicalNoteApiResult<ClinicalNoteResponse>> GetClinicalNoteAsync(Guid id)
        => SendClinicalNoteAsync<ClinicalNoteResponse>(
               c => c.GetAsync($"api/v1/admin/clinical-notes/{id}"));

    public Task<ClinicalNoteApiResult<SaveClinicalNoteDraftResponse>> SaveClinicalNoteDraftAsync(Guid id, SaveClinicalNoteDraftRequest request)
        => SendClinicalNoteAsync<SaveClinicalNoteDraftResponse>(
               c => c.PutAsJsonAsync($"api/v1/admin/clinical-notes/{id}", request));

    public Task<ClinicalNoteApiResult<object>> DeleteClinicalNoteDraftAsync(Guid id, uint version)
        => SendClinicalNoteAsync<object>(
               c => c.DeleteAsync($"api/v1/admin/clinical-notes/{id}?version={version}"));

    public Task<ClinicalNoteApiResult<ClinicalNoteResponse>> SignClinicalNoteAsync(Guid id, SignClinicalNoteRequest request)
        => SendClinicalNoteAsync<ClinicalNoteResponse>(
               c => c.PostAsJsonAsync($"api/v1/admin/clinical-notes/{id}/sign", request));

    public Task<ClinicalNoteApiResult<ClinicalNoteAddendumResponse>> AddClinicalNoteAddendumAsync(Guid id, AddClinicalNoteAddendumRequest request)
        => SendClinicalNoteAsync<ClinicalNoteAddendumResponse>(
               c => c.PostAsJsonAsync($"api/v1/admin/clinical-notes/{id}/addenda", request));

    // Pilot feedback on a form (or one of its sections) from the note editor.
    public Task<ClinicalNoteApiResult<TemplateFeedbackResponse>> SubmitTemplateFeedbackAsync(TemplateFeedbackRequest request)
        => SendClinicalNoteAsync<TemplateFeedbackResponse>(
               c => c.PostAsJsonAsync("api/v1/admin/clinical-note-templates/feedback", request));

    public Task<ClinicalNoteApiResult<ClinicLetterheadResponse>> GetClinicLetterheadAsync()
        => SendClinicalNoteAsync<ClinicLetterheadResponse>(
               c => c.GetAsync("api/v1/admin/clinical-notes/letterhead"));

    private async Task<ClinicalNoteApiResult<T>> SendClinicalNoteAsync<T>(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        using var response = await ExecuteRawWithRefreshAsync(call);
        var status = (int)response.StatusCode;

        if (response.IsSuccessStatusCode)
        {
            var hasBody = status != 204 && response.Content.Headers.ContentLength != 0;
            var value = hasBody && typeof(T) != typeof(object)
                ? await response.Content.ReadFromJsonAsync<T>()
                : default;
            return new ClinicalNoteApiResult<T> { StatusCode = status, Value = value };
        }

        return new ClinicalNoteApiResult<T> { StatusCode = status, Problem = await ReadClinicalNoteProblemAsync(response) };
    }

    // Reads a ProblemDetails / ValidationProblemDetails body. A 5xx body is never
    // shown to the user, and a body that isn't JSON yields an empty problem.
    private static async Task<ClinicalNoteProblem?> ReadClinicalNoteProblemAsync(HttpResponseMessage response)
    {
        if ((int)response.StatusCode >= 500) return null;
        try
        {
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;

            string? Str(string name) =>
                root.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;

            var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("errors", out var errs) && errs.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var field in errs.EnumerateObject())
                {
                    if (field.Value.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                    errors[field.Name] = field.Value.EnumerateArray()
                        .Where(m => m.ValueKind == System.Text.Json.JsonValueKind.String)
                        .Select(m => m.GetString()!)
                        .ToArray();
                }
            }

            return new ClinicalNoteProblem
            {
                Title = Str("title"),
                Code = Str("code"),
                NoteId = Guid.TryParse(Str("noteId"), out var noteId) ? noteId : null,
                Errors = errors
            };
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
