# Security hardening — remediation list

Source: authorized adversarial review of the API + admin panel (2026-12-31), plus
focused follow-up reviews of the **patient attachment** flow and the **Sina** assistant
(2027-01-01). No application code was changed during the review or while writing this list.

Overall posture is strong. The dangerous classes of bug (SQL injection, tenant data bleed,
IDOR, token-forgery bypass, CSRF, stored XSS, LLM write-escalation) are **not present**.
Everything below is hardening or operational/compliance follow-up, not an active breach.

Status legend: `[ ]` not started · `[~]` in progress · `[x]` done.
Each item notes **where**, the **issue**, the **fix**, and how to **verify**.

## Progress — 2027-01-01 (code changes applied, uncommitted, not yet deployed)

**Fixed in code** (`physiolink` + `physiolink-app`, verified: backend builds, migration applies, auth/tenancy/attachment/rate-limit tests pass, client analyzes clean):
#3 XFF rate-limit (right-most entry) · #4 patient-login lockout + dummy-hash (new `AddPatientLoginLockout` migration) · #5 patient password min-length (6, matching the app) · #7 attachment magic-byte check · #8 per-patient attachment quota · #14 client bearer scoped to the API origin.

**Partly done:** #1 — the privacy-policy disclosure of Anthropic/Speechify was already present (section 5); only the BAA/DPA agreement is outstanding (your action). #6 — security headers added to the API and admin panel; on the PWA only the non-script headers (frame-ancestors/X-Frame-Options/nosniff/Referrer-Policy) were added, because a full script/style CSP needs a Flutter `--csp` build + testing to avoid white-screening. #11 — the `JwtBearer` version skew was aligned to 9.0.11 (EF Core left at 9.0.4 in lockstep with the Npgsql provider); adding a `dotnet list package --vulnerable` step to CI is still recommended.

**Left for you (not code, or deliberately not auto-changed):** #2 rotate/secure the crown-jewel secrets in Railway · #9 `launchSettings.json` left as-is (scrubbing would break your local run and the value is already in git history — low severity; untrack it going forward if you want) · #10 remove the public-login test clinic from prod · #12 confirm Firebase Security Rules / App Check · #13 `/assistant/speech` left as a cost-capped staff TTS (accepted) · #15 PWA refresh-token cookie (architectural, optional).

---

## P1 — do first

### [~] 1. PHI egress to third parties — contractual + disclosure (Sina)
- **Where:** `AnthropicLlmClient`, `SpeechifySpeechClient`; privacy policy at
  `PhysioLink.API/wwwroot/privacy.html`.
- **Issue:** once the owner enables Sina, patient names, schedules and diagnosis-adjacent
  data — and Sina's answers read aloud — are sent to **Anthropic** (model) and **Speechify**
  (voice). This is inherent to using external AI; it is not a bug. The gap is legal/organisational.
- **Fix:** put a **BAA/DPA** (or the provider's equivalent data-processing terms for health
  data) in place with both Anthropic and Speechify, and **disclose** this processing in the
  privacy policy. Confirm neither provider retains/ trains on the data under the chosen plan.
- **Verify:** signed agreements on file; privacy.html names the sub-processors.

### [ ] 2. Protect and rotate the crown-jewel secrets — operational
- **Where:** Railway env: `JWT_SECRET`, `PHYSIOLINK_SUPPORT_KEY`.
- **Issue:** tokens are symmetric HS256, so anyone who learns `JWT_SECRET` can forge an Owner
  token for **any** clinic (proven in the review with the known dev secret). `PHYSIOLINK_SUPPORT_KEY`
  can create/reset any clinic's owner across tenants. These two values *are* the security of the system.
- **Fix:** keep both in Railway env only (never in code, logs, or a committed file); ensure each
  is long and truly random (≥32 bytes); rotate on any suspicion; consider periodic rotation of
  `JWT_SECRET`. Do not echo either in build output.
- **Verify:** `git log`/grep shows neither value committed; rotation runbook exists.

### [x] 3. X-Forwarded-For rate-limit bypass — CONFIRMED live
- **Where:** `PhysioLink.API/RateLimiting/RateLimitingExtensions.cs` → `GetClientIp`.
- **Issue:** the limiter partitions on the **left-most, client-supplied** `X-Forwarded-For`
  entry. Rotating the header defeats every per-IP limit (measured: rotating XFF → 0/16 throttled;
  same IP without the header → throttled after 10). This undermines login throttling (see #4) and
  the global limit, and weakens DoS protection.
- **Fix:** derive the client IP from the **trusted** proxy position — configure
  `ForwardedHeaders` with `KnownProxies`/`KnownNetworks` (Railway's edge), or take the right-most
  entry, rather than trusting the attacker-controlled left-most value.
- **Verify:** a test that rotates XFF from one socket still gets 429 after the limit.

---

## P2 — real hardening

### [x] 4. No lockout on patient login (+ user-enumeration timing)
- **Where:** `PhysioLink.Application/Services/AuthService.cs` → `LoginAsync`.
- **Issue:** no failed-attempt lockout (unlike the excellent per-profile PIN/password lockout),
  and the user-not-found path skips the hash computation, so response timing distinguishes real
  vs fake accounts. With the rate limiter bypassable (#3), patient accounts guarding PHI are
  brute-forceable. The shared clinic login is intentionally *not* a boundary — leave it.
- **Fix:** add per-account lockout on patient login (mirror the profile `CountAttempt` approach),
  and compute a dummy hash on the not-found path ("verify against nobody", as the profile path
  already does).
- **Verify:** N wrong patient logins lock the account; not-found vs wrong-password timings match.

### [x] 5. No password complexity on patient password change
- **Where:** `AuthService.cs` → `ChangePasswordAsync` (only checks non-empty).
- **Fix:** enforce a minimum policy (length, and basic complexity) on patient password changes,
  matching the owner-password minimum.
- **Verify:** a too-weak new password is rejected with a field error.

### [~] 6. Missing security headers (API + admin panel)
- **Where:** `PhysioLink.API/Program.cs`, `PhysioLink.AdminPanel/Program.cs`.
- **Issue:** responses carry no `Content-Security-Policy`, `X-Frame-Options`/`frame-ancestors`,
  `Referrer-Policy`, or a global `X-Content-Type-Options` (it's set per attachment download only),
  and HSTS reach is unconfirmed. The panel can be clickjacked; no CSP defence-in-depth behind the
  (good) Razor output encoding.
- **Fix:** add a small response-header middleware to the admin panel: `X-Frame-Options: DENY`
  (or `frame-ancestors 'self'` via CSP), a CSP tuned to the panel's assets (Tom Select CDN, etc.),
  `Referrer-Policy: no-referrer`, global `X-Content-Type-Options: nosniff`; confirm HSTS reaches
  the browser. Add minimal headers to API responses too. **Also the PWA:** the patient web app's
  `vercel.json` sets only `Cache-Control` — add CSP + `X-Frame-Options`/`frame-ancestors` and
  `Referrer-Policy` at the Vercel edge there too.
- **Verify:** response headers present on a panel page, an API response, and a PWA page.

### [x] 7. Attachment Content-Type is an unverified client claim
- **Where:** `PhysioLink.Infrastructure/Services/PatientAttachmentService.cs` → `UploadAsync`.
- **Issue:** the whitelist validates `file.ContentType` (from the client's multipart header), never
  the actual bytes. The nosniff + html/svg-excluded design stops stored XSS, but an authenticated
  therapist can still store content that doesn't match its label (e.g. an executable labelled
  `application/pdf`, or a macro-laden `.docx`) — turning the trusted clinic UI into a malware/phishing
  delivery channel for colleagues. Staff-only, so insider/compromised-profile scope.
- **Fix:** validate the file's **magic bytes** match the declared (whitelisted) type on upload;
  reject on mismatch.
- **Verify:** a file whose bytes don't match its declared type is refused.

### [x] 8. No attachment count/size quota per patient or clinic
- **Where:** `PatientAttachmentService.cs` (10 MB per-file cap exists; no aggregate cap).
- **Issue:** only the per-file cap and the (bypassable, #3) rate limiter stand between a compromised
  profile token and filling Postgres with 10 MB `bytea` rows — storage-exhaustion DoS.
- **Fix:** add a per-patient (and/or per-clinic) cap on attachment count and total bytes; reject
  over-quota uploads with a clear message.
- **Verify:** uploading past the cap is refused.

---

## P3 — hygiene / lower severity

### [ ] 9. Scrub `launchSettings.json`
- **Where:** `PhysioLink.API/Properties/launchSettings.json`.
- **Issue:** commits the local dev DB password and a placeholder JWT secret. Dev-only file (prod uses
  Railway env), so low impact — but committed DB passwords tend to become prod passwords.
- **Fix:** move dev values to **User Secrets**; keep placeholders out of source.

### [ ] 10. Remove/disable the public-login test clinic in prod
- **Where:** prod DB, clinic `1111...` (see memory `prod-clinics`).
- **Issue:** a known/public login living in production is a standing liability.
- **Fix:** remove or disable it; keep the real `Bethlehem University Clinic` (8f083499).

### [~] 11. Align package versions + vulnerability scan in CI
- **Where:** solution `.csproj` files.
- **Issue:** `Microsoft.AspNetCore.*` pinned at 9.0.4 while others are 9.0.11. No known-vulnerable
  packages today.
- **Fix:** align to one patch level; add `dotnet list package --vulnerable` (and/or Dependabot) to CI.

### [ ] 12. Confirm Firebase Security Rules / App Check are enforced
- **Where:** Flutter client Firebase config (public by design) + Firebase console.
- **Issue:** the API keys shipped in the app are public; the only real control is server-side rules.
- **Fix:** verify Firestore/Storage Security Rules and App Check actually gate access; the client keys
  are not a secret and don't need rotating.

### [ ] 13. (Minor) Tie `/assistant/speech` to Sina's own replies
- **Where:** `PhysioLink.API/Controllers/AssistantController.cs` → `Speak`.
- **Issue:** the endpoint reads arbitrary staff-supplied text (≤8000 chars), not only Sina's output,
  so it's usable as a free Speechify proxy. Bounded by the per-clinic daily char cap + rate limit, so
  cost-abuse only.
- **Fix (optional):** tie the text to a recent Sina reply, or accept it as a cost-capped TTS and
  leave as-is. Low priority.

### [x] 14. (Minor) Scope the mobile app's bearer token to the API origin
- **Where:** `physiolink-app` repo → `lib/core/network/dio_client.dart` → `_AuthInterceptor.onRequest`.
- **Issue:** the interceptor attaches `Authorization: Bearer <token>` whenever a token exists,
  regardless of the request host. Today every request uses `baseUrl = API`, so it's fine — but if any
  future code fetches an absolute off-API URL through this client, the token would ride along.
- **Fix:** only add the header when the request targets the API origin. Defensive; no current leak path.

### [ ] 15. (Minor/note) Refresh-token storage on PWA web
- **Where:** `physiolink-app` → `flutter_secure_storage` on web.
- **Issue:** on web, `flutter_secure_storage` can only wrap `localStorage` (Web Crypto), which is
  JS-accessible — inherently weaker than the native Keychain/Keystore used on device. Mitigated by the
  short access-token TTL + rotating refresh tokens. Library limitation, not a code flaw.
- **Fix (optional, architectural):** on web, hold the refresh token in an `httpOnly` cookie via the
  `/api` rewrite origin instead of JS storage. Low priority.

---

## Explicitly verified safe (no action needed)
Recorded so they aren't re-investigated: SQL injection (no raw SQL anywhere); multi-tenancy
(context-rooted query filters; identity only from the JWT); IDOR on patient/attachment routes;
JWT forgery with wrong secret / `alg:none` / tampered sig / clinic-session-on-data-endpoint;
anti-forgery on every panel POST; attachment path traversal (bytea, not disk; `Path.GetFileName`);
attachment stored XSS (nosniff + html/svg excluded + Razor-encoded filenames); Sina write-escalation
(proposals only; human Confirm re-runs the validated endpoint; scope ambient from the JWT; owner
opt-in; race-safe daily caps; PHI kept out of logs).

**Client (Flutter/PWA, `physiolink-app` repo), reviewed 2027-01-01 — clean.** No secrets in the
bundle (only public Firebase client config — no FCM server key, JWT secret, support key, or
hardcoded credentials anywhere in `lib`); tokens in `flutter_secure_storage`, cleared on
logout/expiry; https-only in release with a guard that refuses a non-https release base URL; no
cert-validation bypass (`badCertificateCallback`/`HttpOverrides`); cleartext blocked by platform
default (modern targetSdk, no `usesCleartextTraffic`); careful queued token-refresh with rotation
and a no-refresh list; no token/PHI logging (only FCM debug lines, stripped in release); Android
manifest minimal (INTERNET + POST_NOTIFICATIONS), no deep-link intent-filters, `taskAffinity=""`;
no third-party JS/analytics/trackers in the web build; service worker caches the app shell only,
not API responses; Vercel proxy is a clean https `/api` + `/videos` rewrite. Residual items: #6
(PWA security headers), #14, #15 above — all minor.
