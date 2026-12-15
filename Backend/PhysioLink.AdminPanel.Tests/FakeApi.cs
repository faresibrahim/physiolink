using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// Stands in for the API behind the panel. It hands out clinic and profile tokens with
// the same rules (a refresh token works once, a rejected token answers 401 with a
// WWW-Authenticate header, a wrong PIN answers 401 without one) and records every call.
public class FakeApi : HttpMessageHandler
{
    public static readonly Guid OwnerId = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    public static readonly Guid TherapistProfileId = Guid.Parse("a0000000-0000-0000-0000-000000000002");
    public static readonly Guid LockedProfileId = Guid.Parse("a0000000-0000-0000-0000-000000000003");
    public static readonly Guid TherapistId = Guid.Parse("b0000000-0000-0000-0000-000000000002");
    public const string Secret = "246802";

    // Everything else answers with an empty object, which reads as an empty page.
    private static readonly string[] ListPaths =
        ["/api/v1/admin/dashboard/activity", "/api/v1/admin/appointments/requests", "/api/v1/admin/exercises"];

    public record Call(string Method, string Path, string? Token, string Body);

    private readonly object _gate = new();
    private readonly List<Call> _calls = [];
    private readonly HashSet<string> _live = [];
    private int _issued;

    // Profile tokens handed out from now on are for a PIN somebody else chose: they open
    // nothing but replacing it.
    public bool TemporarySecret { get; set; }

    // Why the next new PIN or password is refused ("weak_secret"…); null accepts it.
    public string? ChangeRefusal { get; set; }

    // Tala Therapist has a photo (uploading and removing one change this).
    public bool HasPhoto { get; set; }

    public static readonly byte[] PhotoBytes = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    // Above zero, removing a therapist is refused.
    public int AssignedPatients { get; set; }

    // Answers for single paths ("GET /api/v1/admin/patients/…"), over the defaults.
    public Dictionary<string, HttpStatusCode> Status { get; } = [];

    // Bodies for single paths, same keys as Status.
    public Dictionary<string, object> Bodies { get; } = [];

    // A status with a JSON body for single paths, same keys as Status: an error answer
    // that carries data (a 409 with a count, say).
    public Dictionary<string, (HttpStatusCode Status, object Body)> Replies { get; } = [];

    public List<Call> Calls(string path)
    {
        lock (_gate) return _calls.Where(c => c.Path == "/api/v1/" + path).ToList();
    }

    // Access tokens stop working; their refresh tokens still do.
    public void ExpireAccessTokens() { lock (_gate) _live.RemoveWhere(t => t.StartsWith("access")); }

    public void End(string kind) { lock (_gate) _live.RemoveWhere(t => t.Contains(kind)); }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var token = request.Headers.Authorization?.Parameter;
        var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        // Parallel calls must really overlap, or the refresh lock is never tested.
        await Task.Delay(20, cancellationToken);

        lock (_gate)
        {
            _calls.Add(new Call(request.Method.Method, path, token, body));

            switch (path)
            {
                case "/api/v1/auth/login":
                    return Ok(ClinicTokens());
                case "/api/v1/auth/refresh":
                    return _live.Remove(Field(body, "refreshToken")) ? Ok(ClinicTokens()) : Unauthorized(rejectedToken: false);
                case "/api/v1/auth/logout":
                    _live.Remove(Field(body, "refreshToken"));
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/v1/profiles/refresh":
                    var used = Field(body, "refreshToken");
                    return _live.Remove(used) ? Ok(ProfileTokens(used.Split('|')[1], used.EndsWith("keep"))) : Unauthorized(rejectedToken: false);
            }

            var needsClinic = path == "/api/v1/profiles" || path.EndsWith("/unlock") || IsPhotoOfSomeone(path);
            if (token == null || !_live.Contains(token) || token.Contains("clinic") != needsClinic)
                return Unauthorized(rejectedToken: true);

            if (path == "/api/v1/profiles/me/secret")
            {
                if (ChangeRefusal != null)
                    return Json(ChangeRefusal == "locked" ? HttpStatusCode.Locked : HttpStatusCode.BadRequest, new { message = "", code = ChangeRefusal });
                var old = Field(body, "refreshToken");
                if (!_live.Remove(old)) return Unauthorized(rejectedToken: false);
                TemporarySecret = false;
                return Ok(ProfileTokens(old.Split('|')[1], old.EndsWith("keep")));
            }

            if (token.Contains("|temp") && path != "/api/v1/profiles/switch")
                return Json(HttpStatusCode.Forbidden, new { message = "", code = "must_change_secret" });

            if (Replies.TryGetValue($"{request.Method} {path}", out var reply))
                return Json(reply.Status, reply.Body);
            if (Status.TryGetValue($"{request.Method} {path}", out var status))
                return new HttpResponseMessage(status);
            if (Bodies.TryGetValue($"{request.Method} {path}", out var canned))
                return Ok(canned);

            if (IsPhotoOfSomeone(path))
                return HasPhoto && path.Contains(TherapistProfileId.ToString())
                    ? new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(PhotoBytes) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } }
                    }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);

            if (path == "/api/v1/profiles/me")
            {
                var owner = token.Contains("|Owner");
                return Ok(new
                {
                    profileId = owner ? OwnerId : TherapistProfileId,
                    displayName = owner ? "Olfat Owner" : "Tala Therapist",
                    role = owner ? "Owner" : "Therapist",
                    hasSecret = true,
                    isLocked = false,
                    speciality = (string?)null,
                    photoUpdatedAt = owner ? null : PhotoStamp()
                });
            }

            if (path == "/api/v1/profiles/me/photo")
            {
                HasPhoto = request.Method == HttpMethod.Put;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path == "/api/v1/profiles")
                return Ok(new[]
                {
                    new { profileId = OwnerId, displayName = "Olfat Owner", role = "Owner", hasSecret = true, isLocked = false, speciality = (string?)null, photoUpdatedAt = (DateTime?)null },
                    new { profileId = TherapistProfileId, displayName = "Tala Therapist", role = "Therapist", hasSecret = true, isLocked = false, speciality = (string?)"Sports rehab", photoUpdatedAt = PhotoStamp() },
                    new { profileId = LockedProfileId, displayName = "Lina Locked", role = "Therapist", hasSecret = true, isLocked = true, speciality = (string?)null, photoUpdatedAt = (DateTime?)null }
                });

            if (path.EndsWith("/unlock"))
            {
                var id = Guid.Parse(path.Split('/')[^2]);
                if (id == LockedProfileId) return new HttpResponseMessage(HttpStatusCode.Locked);
                if (Field(body, "secret") != Secret) return Unauthorized(rejectedToken: false);
                return Ok(ProfileTokens(id == OwnerId ? "Owner" : "Therapist", body.Contains("\"keepSignedIn\":true")));
            }

            if (path == "/api/v1/profiles/switch")
            {
                _live.Remove(Field(body, "refreshToken"));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path == "/api/v1/profiles/therapists")
                return Ok(new[]
                {
                    new { profileId = TherapistProfileId, displayName = "Tala Therapist", hasSecret = true, mustChangeSecret = false, isLocked = false },
                    new { profileId = LockedProfileId, displayName = "Lina Locked", hasSecret = true, mustChangeSecret = true, isLocked = true },
                    new { profileId = Guid.Empty, displayName = "Nour New", hasSecret = false, mustChangeSecret = false, isLocked = false }
                });

            if (path.EndsWith("/reset-pin") || path.EndsWith("/unlock-account"))
                return Ok(new { displayName = "Tala Therapist" });

            if (request.Method == HttpMethod.Delete && path.StartsWith("/api/v1/admin/therapists/"))
                return AssignedPatients > 0
                    ? Json(HttpStatusCode.Conflict, new { message = "", code = "has_patients", patients = AssignedPatients })
                    : new HttpResponseMessage(HttpStatusCode.NoContent);

            if (path == "/api/v1/admin/settings/password") return Ok(ClinicTokens());
            return ListPaths.Contains(path) ? Ok(Array.Empty<object>()) : Ok(new { });
        }
    }

    private DateTime? PhotoStamp() => HasPhoto ? new DateTime(2026, 12, 15, 9, 30, 0, DateTimeKind.Utc) : null;

    // GET /api/v1/profiles/{id}/photo: the picker's, which only the clinic login may call.
    private static bool IsPhotoOfSomeone(string path) =>
        path.StartsWith("/api/v1/profiles/") && path.EndsWith("/photo") && !path.Contains("/me/");

    private object ClinicTokens()
    {
        var (access, refresh) = Issue("clinic", "");
        return new { accessToken = access, refreshToken = refresh, role = "ClinicAdmin", clinicName = "Test Clinic" };
    }

    private object ProfileTokens(string role, bool keep)
    {
        var (access, refresh) = Issue("profile|" + role + (TemporarySecret ? "|temp" : ""), keep ? "|keep" : "");
        return new
        {
            accessToken = access,
            refreshToken = refresh,
            keepSignedIn = keep,
            profileId = role == "Owner" ? OwnerId : TherapistProfileId,
            displayName = role == "Owner" ? "Olfat Owner" : "Tala Therapist",
            role,
            therapistId = role == "Owner" ? (Guid?)null : TherapistId,
            mustChangeSecret = TemporarySecret
        };
    }

    private (string Access, string Refresh) Issue(string kind, string suffix)
    {
        var n = ++_issued;
        var pair = ($"access-{kind}|{n}", $"refresh-{kind}|{n}{suffix}");
        _live.Add(pair.Item1);
        _live.Add(pair.Item2);
        return pair;
    }

    private static string Field(string body, string name)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
    }

    private static HttpResponseMessage Ok(object body) => Json(HttpStatusCode.OK, body);

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = JsonContent.Create(body) };

    private static HttpResponseMessage Unauthorized(bool rejectedToken)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        if (rejectedToken) response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer"));
        return response;
    }
}
