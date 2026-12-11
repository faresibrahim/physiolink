
namespace PhysioLink.AdminPanel.Services;

public class ApiClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IWebHostEnvironment _environment;

    // Tokens refreshed during THIS request. ApiClient is registered scoped, so these
    // live for exactly one HTTP request. The refresh token rotates on every use, and
    // Response.Cookies written mid-request are NOT reflected back into Request.Cookies —
    // so without this, a page that makes several API calls would re-read the same expired
    // access token and re-send the already-rotated (now dead) refresh token on every call
    // after the first, failing them all. Once one call refreshes, the rest reuse these.
    private string? _refreshedAccessToken;
    private string? _refreshedRefreshToken;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public ApiClient(IHttpClientFactory httpClientFactory, IHttpContextAccessor httpContextAccessor, IWebHostEnvironment environment)
    {
        _httpClientFactory = httpClientFactory;
        _httpContextAccessor = httpContextAccessor;
        _environment = environment;
    }

    // -------------------------------------------------------------------------
    // Infrastructure
    // -------------------------------------------------------------------------

    // Prefer the token refreshed earlier in this request over the (stale) cookie.
    private string? CurrentAccessToken =>
        _refreshedAccessToken ?? _httpContextAccessor.HttpContext?.Request.Cookies["auth_token"];

    private string? CurrentRefreshToken =>
        _refreshedRefreshToken ?? _httpContextAccessor.HttpContext?.Request.Cookies["refresh_token"];

    private HttpClient CreateAuthenticatedClient()
    {
        var client = _httpClientFactory.CreateClient("PhysioLinkApi");
        var token  = CurrentAccessToken;
        if (!string.IsNullOrEmpty(token))
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private CookieOptions TokenCookieOptions() => new CookieOptions
    {
        HttpOnly = true,
        Secure   = !_environment.IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        Expires  = DateTimeOffset.UtcNow.AddHours(8)
    };

    // -------------------------------------------------------------------------
    // Token refresh core
    // -------------------------------------------------------------------------

    // Public entry kept for the login flow / callers that just want fresh tokens.
    public async Task<LoginResponse?> RefreshAsync()
    {
        var refreshToken = CurrentRefreshToken;
        if (string.IsNullOrEmpty(refreshToken)) return null;

        var client   = _httpClientFactory.CreateClient("PhysioLinkApi");   // unauthenticated
        var response = await client.PostAsJsonAsync("api/v1/auth/refresh", new { RefreshToken = refreshToken });
        if (!response.IsSuccessStatusCode) return null;

        return await response.Content.ReadFromJsonAsync<LoginResponse>();
    }

    // Refreshes the session at most once per request. `expiredAccessToken` is the token
    // the caller was holding when it got a 401; if another call already rotated past it
    // while we waited on the lock, we skip a second (double-rotating) refresh.
    // Returns true if we now hold a usable access token; false if the session is dead.
    private async Task<bool> TryRefreshAsync(string? expiredAccessToken)
    {
        await _refreshLock.WaitAsync();
        try
        {
            if (_refreshedAccessToken is not null && _refreshedAccessToken != expiredAccessToken)
                return true;

            var refreshed = await RefreshAsync();
            if (refreshed?.AccessToken is null || refreshed.RefreshToken is null)
                return false;

            _refreshedAccessToken  = refreshed.AccessToken;
            _refreshedRefreshToken = refreshed.RefreshToken;

            // Persist for the NEXT request too.
            var opts = TokenCookieOptions();
            var http = _httpContextAccessor.HttpContext!;
            http.Response.Cookies.Append("auth_token",    refreshed.AccessToken,  opts);
            http.Response.Cookies.Append("refresh_token", refreshed.RefreshToken, opts);
            return true;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    // Runs a call, refreshing once on 401. Throws SessionExpiredException when the
    // session can no longer be refreshed. Returns the (possibly retried) response.
    private async Task<HttpResponseMessage> ExecuteRawWithRefreshAsync(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        var usedToken = CurrentAccessToken;
        var response  = await call(CreateAuthenticatedClient());

        if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
            return response;

        if (!await TryRefreshAsync(usedToken))
            throw new SessionExpiredException();

        var retry = await call(CreateAuthenticatedClient());
        if (retry.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            throw new SessionExpiredException();

        return retry;
    }

    // Returns a deserialized T, or null on a non-auth failure. Throws on expired session.
    private async Task<T?> ExecuteWithRefreshAsync<T>(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        var response = await ExecuteRawWithRefreshAsync(call);
        if (!response.IsSuccessStatusCode) return default;
        return await response.Content.ReadFromJsonAsync<T>();
    }

    // Returns true on success, false on a non-auth failure. Throws on expired session.
    private async Task<bool> ExecuteWithRefreshAsync(Func<HttpClient, Task<HttpResponseMessage>> call)
    {
        var response = await ExecuteRawWithRefreshAsync(call);
        return response.IsSuccessStatusCode;
    }

    // -------------------------------------------------------------------------
    // New-pattern overloads — lambda handles response checking + deserialization.
    // These can't see the 401 themselves, so a null/false result triggers one refresh
    // attempt: if the session is still alive the retry runs; if the refresh fails the
    // session is genuinely gone and we throw. Disambiguated from the HttpResponseMessage
    // overloads by lambda return type.
    // -------------------------------------------------------------------------

    // lambda returns T? (null = failure)
    private async Task<T?> ExecuteWithRefreshAsync<T>(Func<HttpClient, Task<T?>> call) where T : class
    {
        var usedToken = CurrentAccessToken;
        var result    = await call(CreateAuthenticatedClient());
        if (result is not null) return result;

        if (!await TryRefreshAsync(usedToken))
            throw new SessionExpiredException();

        return await call(CreateAuthenticatedClient());
    }

    // lambda returns bool (false = failure)
    private async Task<bool> ExecuteWithRefreshAsync(Func<HttpClient, Task<bool>> call)
    {
        var usedToken = CurrentAccessToken;
        if (await call(CreateAuthenticatedClient())) return true;

        if (!await TryRefreshAsync(usedToken))
            throw new SessionExpiredException();

        return await call(CreateAuthenticatedClient());
    }

    // -------------------------------------------------------------------------
    // Auth
    // -------------------------------------------------------------------------

    public async Task<LoginResponse?> LoginAsync(LoginRequest loginRequest)
    {
        var client   = _httpClientFactory.CreateClient("PhysioLinkApi");
        var response = await client.PostAsJsonAsync("api/v1/auth/login", loginRequest);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<LoginResponse>();
    }

    // Re-authenticates the signed-in user before a destructive action. The API resolves
    // the account from the bearer token, so only the password travels. Returns false for
    // a wrong password (API answers 400, which keeps 401 meaning "token expired").
    public Task<bool> VerifyPasswordAsync(string password)
        => ExecuteWithRefreshAsync(
               c => c.PostAsJsonAsync("api/v1/auth/verify-password", new { Password = password }));

    public async Task<bool> LogoutAsync(string refreshToken)
    {
        var client   = CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("api/v1/auth/logout", new { RefreshToken = refreshToken });
        return response.IsSuccessStatusCode;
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
        using var response = await CreateAuthenticatedClient().GetAsync("api/v1/admin/dashboard/activity");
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

    public Task<bool> DeactivateTherapistAsync(Guid id)
        => ExecuteWithRefreshAsync(
               c => c.DeleteAsync($"api/v1/admin/therapists/{id}"));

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

    public async Task<(bool Success, string? Error)> UpdateClinicSettingsAsync(UpdateClinicSettingsRequest request)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PutAsJsonAsync("api/v1/admin/settings/clinic", request));
        return response.IsSuccessStatusCode ? (true, null) : (false, await ReadMessageAsync(response));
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

    // On success the API rotates the session; the new tokens are stored here (for the
    // rest of this request and as cookies for the next), so the admin stays signed in.
    public async Task<(bool Success, string? Error)> ChangeAdminPasswordAsync(ChangeAdminPasswordRequest request)
    {
        using var response = await ExecuteRawWithRefreshAsync(
            c => c.PostAsJsonAsync("api/v1/admin/settings/password", request));
        if (!response.IsSuccessStatusCode)
            return (false, await ReadMessageAsync(response));

        var tokens = await response.Content.ReadFromJsonAsync<LoginResponse>();
        if (tokens?.AccessToken is { } access && tokens.RefreshToken is { } refresh)
        {
            _refreshedAccessToken = access;
            _refreshedRefreshToken = refresh;
            var opts = TokenCookieOptions();
            var http = _httpContextAccessor.HttpContext!;
            http.Response.Cookies.Append("auth_token", access, opts);
            http.Response.Cookies.Append("refresh_token", refresh, opts);
        }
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
        return await ExecuteWithRefreshAsync(async client =>
        {
            var url = "api/v1/admin/exercises";
            var qs  = new List<string>();
            if (!string.IsNullOrEmpty(search))     qs.Add($"search={Uri.EscapeDataString(search)}");
            if (!string.IsNullOrEmpty(difficulty)) qs.Add($"difficulty={Uri.EscapeDataString(difficulty)}");
            if (!string.IsNullOrEmpty(category))   qs.Add($"category={Uri.EscapeDataString(category)}");
            if (qs.Count > 0) url += "?" + string.Join("&", qs);

            var response = await client.GetAsync(url);
            if (!response.IsSuccessStatusCode) return null;

            try
            {
                return await response.Content.ReadFromJsonAsync<List<ExerciseResponse>>();
            }
            catch (System.Text.Json.JsonException)
            {
                // Deserialization failed (e.g. unexpected enum format from API).
                // Return null so the caller can handle gracefully.
                return null;
            }
        });
    }

    public Task<ExerciseResponse?> GetExerciseByIdAsync(Guid id)
        => ExecuteWithRefreshAsync<ExerciseResponse>(
               c => c.GetAsync($"api/v1/admin/exercises/{id}"));

    public async Task<bool> CreateExerciseAsync(CreateExerciseRequest request)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var response = await client.PostAsJsonAsync("api/v1/admin/exercises", request);
            return response.IsSuccessStatusCode;
        });
    }

    // -------------------------------------------------------------------------
    // Assignments
    // -------------------------------------------------------------------------

    public Task<AssignmentResponse?> GetAssignmentByIdAsync(Guid assignmentId)
        => ExecuteWithRefreshAsync<AssignmentResponse>(
               c => c.GetAsync($"api/v1/admin/assignments/{assignmentId}"));

    public async Task<bool> AssignExerciseAsync(Guid patientId, AssignExerciseRequest request)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var response = await client.PostAsJsonAsync($"api/v1/admin/patients/{patientId}/assignments", request);
            return response.IsSuccessStatusCode;
        });
    }

    public async Task<bool> UpdateAssignmentAsync(Guid assignmentId, UpdateAssignmentRequest request)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var response = await client.PutAsJsonAsync($"api/v1/admin/assignments/{assignmentId}", request);
            return response.IsSuccessStatusCode;
        });
    }

    public async Task<bool> DeleteAssignmentAsync(Guid assignmentId)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var response = await client.DeleteAsync($"api/v1/admin/assignments/{assignmentId}");
            return response.IsSuccessStatusCode;
        });
    }

    // -------------------------------------------------------------------------
    // Appointments
    // -------------------------------------------------------------------------

    public async Task<PagedResult<AppointmentSummaryResponse>?> GetAppointmentsAsync(
        int page, int pageSize, Guid? patientId = null, string? status = null,
        DateTime? from = null, DateTime? to = null, string? therapistName = null)
    {
        return await ExecuteWithRefreshAsync(async client =>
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

            var response = await client.GetAsync($"api/v1/admin/appointments?{string.Join("&", qs)}");
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadFromJsonAsync<PagedResult<AppointmentSummaryResponse>>();
        });
    }

    // Archive of past-due appointments (Completed / Rejected / Expired / Cancelled).
    public async Task<PagedResult<AppointmentSummaryResponse>?> GetAppointmentHistoryAsync(
        int page, int pageSize, string? status = null, string? therapistName = null)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var qs = new List<string>
            {
                $"page={page}",
                $"pageSize={pageSize}"
            };
            if (!string.IsNullOrEmpty(status))        qs.Add($"status={Uri.EscapeDataString(status)}");
            if (!string.IsNullOrEmpty(therapistName)) qs.Add($"therapistName={Uri.EscapeDataString(therapistName)}");

            var response = await client.GetAsync($"api/v1/admin/appointments/history?{string.Join("&", qs)}");
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadFromJsonAsync<PagedResult<AppointmentSummaryResponse>>();
        });
    }

    public async Task<AppointmentSummaryResponse?> GetAppointmentByIdAsync(Guid id)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var response = await client.GetAsync($"api/v1/admin/appointments/{id}");
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadFromJsonAsync<AppointmentSummaryResponse>();
        });
    }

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

    public async Task<bool> CancelAppointmentAsync(Guid id)
    {
        return await ExecuteWithRefreshAsync(async client =>
        {
            var response = await client.DeleteAsync($"api/v1/admin/appointments/{id}");
            return response.IsSuccessStatusCode;
        });
    }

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

    // Cancels a previously-confirmed appointment (-> CancelledByClinic, slot freed).
    // Distinct from CancelAppointmentAsync which soft-deletes via the legacy endpoint.
    public Task<bool> CancelConfirmedAppointmentAsync(Guid id)
        => ExecuteWithRefreshAsync(c => c.PutAsync($"api/v1/admin/appointments/{id}/cancel", null));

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
