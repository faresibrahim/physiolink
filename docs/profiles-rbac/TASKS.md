# Build Tasks: Admin Panel Profiles & Role-Based Access

Feature: after the shared clinic login, staff pick who they are. Therapists unlock their tile with a
6-digit PIN and see only their own patients, appointments, requests and exercises. The owner opens
"Management" with their own password and sees everything. Enforced by the API, not just the UI.

Generated from: `docs/profiles-rbac/DECISIONS.md`
Date: 2026-12-13 (corrected the same day after Session 0)
Branch: `feature/profiles-rbac`

---

## How to use this file with Claude Code

1. This file and `DECISIONS.md` live in `docs/profiles-rbac/`. Commit both.
2. The project context is in `CLAUDE.md`, under "Profiles & role-based access feature".
3. Work **one task per session**. For each task:
   - Start in **plan mode** (Shift+Tab twice) and paste the task's prompt.
   - Read the plan. Correct anything that breaks a convention or contradicts DECISIONS.md, then let it implement.
   - Check the "Done when" list yourself, then commit (`git commit -m "rbac: <task name>"`).
   - Tick the box in this file.
4. If Claude Code proposes renaming existing files, classes or routes, say no.
5. **Two releases.** Merging to `master` deploys and applies migrations, so merge only at these points:
   - Release A: tasks 1-2. Staff see no change. Then create every clinic's Owner profile.
   - Release B: tasks 3-7 together. Stopping at 5 would lock therapists out: the owner sets PINs in task 7.

---

## Project context

The rules for every task are in `CLAUDE.md`, under "Profiles & role-based access feature".
Edit them there, not here.

---

## Session 0: Orient Claude Code (read-only)

- [x] **Map the auth and data-scoping code.** Done 2026-12-13.

**What exists today**
- Login, refresh and logout: `AuthController` + `AuthService`, shared by the panel and the patient app. One 60-minute JWT from
  `TokenService`; only the role differs (`ClinicAdmin` / `Patient`). One 7-day refresh token per user, stored unhashed on `Users`.
- `auth/verify-password` and `auth/change-password` are a bare `[Authorize]`: any signed-in user can call them.
- The 10 controllers in `PhysioLink.API/Controllers/Admin` are `[Authorize(Roles = "ClinicAdmin")]`. `AppointmentController`,
  `ExerciseController`, `PatientBookingController` and `PatientController` are `[Authorize(Roles = "Patient")]`.
- Clinic filter: `PhysioLinkDbContext.BuildClinicScopedFilter`, fed once per request by `ICurrentClinicService` from the `ClinicId` claim.
- Panel: `auth_token` and `refresh_token` cookies, refreshed in `ApiClient.TryRefreshAsync`. A dead session is handled by
  `SessionExpiredExceptionFilter`. Settings has Clinic, Security and Language tabs.
- Refreshing rewrites both cookies with an 8-hour life, which silently cancels "Remember me".
- Therapists: create, edit, Active switch (leave) and Deactivate (soft delete, asks for the clinic password) in the panel's `TherapistsController`.
- Tests: xUnit, hand-written fakes, real dev DB. No `WebApplicationFactory` yet.

**(a) Path to a therapist**

| Entity | Path | Clinic filter today |
|---|---|---|
| `Patient` | `TherapistId` (nullable) | yes |
| `Appointment` | `Patient.TherapistId` (not its own `TherapistId`) | yes |
| `ClinicalNote`, `ClinicalNoteAddendum` | patient, then `TherapistId` | yes |
| `PatientAttachment` | `Patient.TherapistId` | yes |
| `ExerciseAssignment` | `PatientId`, then `Patient.TherapistId` (no navigation) | **no**, only `IsDeleted` |
| `ExerciseCompletion` | `PatientId`, then `Patient.TherapistId` (no navigation) | **none** |
| `AppointmentSlot` | own `TherapistId` | yes |

**(b) Endpoints that serve both patient and clinic tokens:** `auth/login`, `auth/refresh`, `auth/logout`, `auth/verify-password`, `auth/change-password`.

**(c) Conflicts with the first draft:** see "Changes after the code check" in `DECISIONS.md`.

---

## Foundation

- [x] **1. Profile entity, hashing and backfill.** Every clinic has profile records: one per existing therapist (no PIN yet) and room for owner profiles. _New: `ClinicProfile`, `ISecretHasher`. Modifies: DbContext, Therapist creation (later task)._

> **Prompt:**
> Implement task 1 from docs/profiles-rbac/TASKS.md.
> - Domain: `ClinicProfile : ClinicScopedEntity` with Id, DisplayName (max 100), Role (string: "Owner" | "Therapist"; use a static class of constants), TherapistId (nullable FK, required when Role = Therapist, unique when set), SecretHash (nullable — null means "not set yet"), MustChangeSecret (bool), FailedAttempts (int), LockedUntilUtc (nullable; use DateTime.MaxValue to mean "locked until the owner unlocks"), SecretVersion (int, starts at 1, increment on every secret change/reset/deactivation), IsActive (bool, default true), CreatedAtUtc, LastUnlockedAtUtc (nullable).
> - EF config via IEntityTypeConfiguration. Indexes: (ClinicId, Role), unique filtered index on TherapistId where not null.
> - Migration `AddClinicProfiles` that also BACKFILLS one Therapist-role profile per existing therapist that isn't soft-deleted (DisplayName from therapist name, SecretHash null, IsActive = true even when `Therapist.IsActive` is false: that flag means on leave, and they can still unlock). DisplayName max is 100 but first + last name can reach 201: allow 201 or truncate safely in the SQL. Show me the command; don't run it.
> - Application: `ISecretHasher` with Hash/Verify, implemented with ASP.NET Core `PasswordHasher<ClinicProfile>`. Helpers: `IsValidPin(string)` = exactly 6 digits; `IsValidOwnerPassword(string)` = min 8 chars.
> - Tests: hasher round-trip; PIN/password validators; backfill creates exactly one profile per non-deleted therapist, including those on leave.

_Done when:_ migration applies locally; every non-deleted therapist has one profile with no PIN yet; tests pass.

**Done 2026-12-13. Built differently from the prompt:**
- Therapist add, rename and remove already keep the profile in step (`AdminTherapistService`), so nobody added
  between Release A and Release B is left without one. Adding creates it with no PIN; removing deactivates it
  and raises `SecretVersion`.
- Names: the key is `ClinicProfileId`, the created time is the inherited `CreatedAt`. `DisplayName` allows 201.
- Create profiles only with `ClinicProfile.ForTherapist` / `ForOwner`, and set secrets only with `SetSecret`
  (raises `SecretVersion`, clears the lockout).
- `IsValidPin` accepts only 0-9. The PIN pad (task 5) must turn Arabic-Indic digits into 0-9 before sending.
- Counting wrong attempts and locking are left for task 3.

---

- [x] **2. PhysioLink internal support endpoint: create owner / reset owner password.** The PhysioLink team can create a clinic's first Owner profile and reset a forgotten owner password. This bootstraps every existing clinic before the new login goes live. _New: `PhysioLinkSupportController`. Depends on: 1._

> **Prompt:**
> Implement task 2 from docs/profiles-rbac/TASKS.md.
> - API controller `PhysioLinkSupportController` at `api/internal/support`, NOT using clinic/patient JWTs. Protect with a header `X-PhysioLink-Support-Key` compared in constant time (CryptographicOperations.FixedTimeEquals) against env var `PHYSIOLINK_SUPPORT_KEY`. If the env var is unset, the controller returns 404 for everything. Apply a strict rate limit (e.g. 10/min for the whole controller, not per IP: the existing limiter trusts `X-Forwarded-For`, which a caller can fake, and skips requests with the internal API key). Log every call (clinic id, action, profile id) at Information — never the password.
> - Endpoints (all use IgnoreQueryFilters filtered by the explicit clinicId):
>   - GET `clinics` → id + name list (so I can find the clinic).
>   - POST `clinics/{clinicId}/owners` { displayName, temporaryPassword } → creates an Owner profile, MustChangeSecret = true.
>   - POST `owners/{profileId}/reset-password` { temporaryPassword } → sets hash, MustChangeSecret = true, clears lockout, SecretVersion++.
> - Validate the temporary password with IsValidOwnerPassword.
> - Add `PHYSIOLINK_SUPPORT_KEY` to the deploy notes in docs/profiles-rbac/DEPLOY.md (create it).
> - Integration tests: missing/wrong key → 401/404; reset clears lockout and bumps SecretVersion.

_Done when:_ via Swagger/Postman with the key (Swagger is Development only; use a REST client in production), you can create an owner for a local clinic and reset its password; without the key nothing works.

**Done 2026-12-13. Built differently from the prompt:**
- `GET clinics` also lists each clinic's owners, because a reset needs the owner's profile id.
- The 10 calls a minute are counted separately for right and wrong keys, so junk requests can't lock support out.
- A key under 32 characters counts as not set, with a warning in the log. Creating an active owner's name twice in
  one clinic returns 409.
- `Backend/Scripts/support_owner.ps1` calls the endpoints and makes up the temporary password.
- Tests start the real API through `ApiFactory` (`WebApplicationFactory`). Task 3's endpoint test can use it: it runs
  as environment "Testing", with no seeding, Firebase or reminder timer.

---

## Core: API enforcement (riskiest part first)

- [x] **3. Two-token auth: clinic session → unlock → profile token.** The API issues a restricted clinic session token on login and a profile token on unlock, and **every existing endpoint rejects the clinic session token**. _Modifies: clinic login, JWT creation, refresh, authorization setup. New: `ProfilesController` (picker + unlock). Depends on: 1, 2._

> **Prompt:**
> Implement task 3 from docs/profiles-rbac/TASKS.md.
> - Clinic login (`ClinicAdmin` users) now returns a CLINIC SESSION token: claims `sub` (the clinic's user id), `ClinicId` + `token_use = "clinic_session"`, no role claim. 60-minute access token, 7-day sliding refresh, as today.
> - Clinic sessions are PER DEVICE: a new table of hashed refresh tokens, one row per sign-in, so a second device doesn't sign the first one out. Changing the clinic password revokes all the others. Allow a short overlap when a token rotates, so two tabs refreshing together don't sign each other out.
> - Patient login, refresh and logout are unchanged: same token, same `Users.RefreshToken`. The shared `auth/*` endpoints branch on the user's role, and the login response still tells the panel the role is `ClinicAdmin`.
> - `auth/change-password` becomes `Patient` only. `auth/verify-password` is used only by the panel: it now checks the signed-in Owner profile's password.
> - New authorization setup:
>   - Policy `ClinicSession`: requires token_use == clinic_session.
>   - Policy `Profile`: requires a profileId claim (and rejects token_use == clinic_session).
>   - Make every existing AdminPanel-facing endpoint require `Profile` (or Owner/Therapist roles from the profile token). Prefer a single global mechanism (default/fallback policy or a convention) over editing each controller, BUT patient endpoints must keep working with patient tokens — handle that explicitly. The admin controllers are `[Authorize(Roles = "ClinicAdmin")]` today; no token carries that role after this task.
> - `ProfilesController` (`api/v1/profiles`):
>   - GET `` [ClinicSession] → active profiles for the clinic: id, displayName, role, hasSecret, isLocked. Never return hashes.
>   - POST `{id}/unlock` [ClinicSession] { secret, keepSignedIn } → verify against the profile in the token's clinic. Therapist must be 6 digits; Owner password. On failure increment FailedAttempts atomically in the database (parallel guesses must all count); at 5: Therapist LockedUntilUtc = MaxValue, Owner LockedUntilUtc = now + 15 min. Return 423 when locked, 409 when hasSecret is false ("not set"), 401 for wrong secret (same response shape for wrong secret and unknown profile). On success reset FailedAttempts, set LastUnlockedAtUtc, issue PROFILE access token (claims `sub` = the clinic's user id, which the clinic password change needs, `ClinicId` with exactly that casing, profileId, role, therapistId when Therapist, secretVersion; lifetime 15 min) + a profile refresh token (30 days if keepSignedIn, else 12 hours). Include mustChangeSecret in the response.
>   - POST `refresh` for profile tokens: reject if the profile is inactive, locked, or SecretVersion changed.
>   - POST `switch` (sign out of profile) → revoke that profile refresh token.
> - Store profile refresh tokens hashed, linked to ProfileId (there is no refresh token table today: add one with a migration, shared with clinic sessions if that stays simple — show the command). Same short overlap on rotation: a 15-minute token refreshes far more often.
> - Use a constant-time-ish flow: always run the hasher even for unknown profiles.
> - Update the "Auth model" paragraph of the clinical notes section in CLAUDE.md, which still describes `ClinicAdmin`.
> - MOST IMPORTANT TEST: an integration test that enumerates every API endpoint (EndpointDataSource) and calls it with a clinic session token, asserting 401/403 for all except the two picker endpoints (allowlist kept in the test, plus the anonymous login, refresh, logout, health and support routes). This needs `WebApplicationFactory`, which the test project has since task 2 (`ApiFactory`). Also: patient token still works on patient endpoints; lockout after 5; owner auto-unlocks after 15 min; two devices signed in to one clinic both keep refreshing; refresh fails after SecretVersion bump or deactivation.

_Done when:_ the endpoint-enumeration test passes; via Swagger you can log in → list profiles → unlock → call an existing endpoint with the profile token; the clinic token gets 403 everywhere else; the Flutter patient app still logs in and books.

**Done 2026-12-14. Migration: `AddAuthSessions`. Built differently from the prompt, or worth knowing:**
- The panel on this branch was unusable until task 5 (done): it logged in, then got 403 on every page.
- **At Release B every clinic signs in once more.** The migration clears the old clinic refresh tokens. Patients are
  not affected.
- One table, `AuthSessions`, for both kinds of session; `ClinicProfileId` is null for a clinic session. All lifetimes
  slide: each refresh starts the 7 days, 30 days or 12 hours again. `KeepSignedIn` is stored, and `RotatedAtUtc` is
  the last refresh (within a minute), for task 8.
- The overlap is 60 seconds. Tabs refreshing together get the same new token, and a token less than 60 seconds old
  comes back unchanged.
- The admin controllers use `[Authorize(Policy = AuthPolicies.Profile)]`. It is also the default and fallback policy,
  so a new public endpoint needs `[AllowAnonymous]` and an entry in `EndpointAccessTests`.
- The picker returns `profileId`, not `id`. Unlock and refresh return the same body: tokens, `keepSignedIn`,
  `profileId`, `displayName`, `role`, `therapistId`, `mustChangeSecret`.
- The profile token also carries the clinic's `email`: attachments record it as the uploader.
- The attempt is counted before the PIN is checked, so parallel guesses get five tries in total. The fifth wrong one
  already answers 423.
- A PIN that isn't 6 digits 0-9 answers 400 and costs no attempt.
- `auth/verify-password` is Owner only, and wrong answers count towards the owner's lockout.
- A locked profile can't refresh, so locking someone's profile also signs them out of it within 15 minutes.

**For task 5:**
- "Log out" must call `profiles/switch` **and** `auth/logout`: the two sessions are separate.
- `profiles/switch` needs a live profile token, so refresh first if it has expired.
- `admin/settings/password` is called with the profile token but returns **clinic session** tokens.

---

- [x] **4. Therapist data scoping + Owner-only endpoints.** A therapist profile token only ever returns that therapist's patients, appointments, requests and assignments; owner-only actions reject therapists. _Modifies: current-user service, query filters, management controllers. Depends on: 3._

> **Prompt:**
> Implement task 4 from docs/profiles-rbac/TASKS.md.
> - Extend `ICurrentClinicService` (or add a sibling service) with ProfileId, Role, TherapistId (nullable), IsOwner. It has fakes in the tests and in `PhysioLinkDbContextFactory`. Filter values must be fields on the DbContext, like `_currentClinicId`, never constants: the model is cached (see docs/tenancy-leak-query-filter.md).
> - Scoping: for the Therapist role, restrict (using the list from Session 0):
>   - Patient: `TherapistId` == current TherapistId.
>   - Slots: `TherapistId` == current TherapistId.
>   - Everything that belongs to a patient (appointments and requests, clinical notes and addenda, attachments, exercise assignments, completions, progress): via `Patient.TherapistId`, NOT the therapist stored on the record, so history follows the patient on reassignment.
>   - `ExerciseAssignment` and `ExerciseCompletion` have no clinic filter today. Check the patient on every read and write, including create.
>   - Therapists: don't filter the entity (note authors are looked up there). `AdminTherapistService` returns a therapist only their own row, which is also all the dropdowns need.
>   - Booking: a therapist can only book their own patient into their own slot. The slot's status update must still work when the appointment belongs to another therapist's slot (after a reassignment).
>   - Dashboard endpoints are Owner-only. Add the profile id to the `AdminDashboardService` cache keys anyway: they're per clinic today.
>   - Exercise LIBRARY stays visible to everyone in the clinic.
>   Prefer adding these conditions to the existing global query filters (the filter must be a no-op for Owner, patient tokens, and background code). If a navigation-based filter is impractical for an entity, explain why in the plan and use explicit service-layer filtering instead.
> - Owner-only ([Authorize(Roles = "Owner")]): therapist create/edit/leave/remove, changing a patient's therapist, deleting a patient, clinic settings and logo changes, clinic password, dashboard, profile management, adding exercises (the catalogue is shared by ALL clinics).
> - Therapists can create patients: the API sets `TherapistId` to their own and ignores the one sent. On edit they can't change it. They can open and close their own slots.
> - Clinical notes: create, save, sign, addendum and delete draft are Therapist-only, and the note's therapist comes from the token, not the request. The Owner reads. Change `FindActingTherapistAsync`: the patient's current therapist writes, even while the old author is still active, and takes over drafts. Signed notes keep their author.
> - Patient (Flutter) endpoints must be unaffected.
> - Integration tests with two therapists + one owner in one clinic and a second clinic: therapist A can't read/update/delete therapist B's patient, appointment, request, assignment (404, not 403, to avoid leaking existence); after reassignment B→A, A sees the full history (B's past and upcoming appointments included), can finish B's draft note, and B sees nothing; owner sees all; therapist gets 403 on owner-only endpoints; no cross-clinic leakage.

_Done when:_ all scoping tests pass, and in Swagger a therapist token's patient list matches only that therapist's assigned patients.

**Done 2026-12-14. No migration. Choices made, or worth knowing:**
- The scoping is in the query filters (`BuildTherapistFilters` in `PhysioLinkDbContext`). A new entity with a
  `PatientId` must be added there; `TherapistScopingTests` fails until it is.
- A role nobody has decided on yet ("Staff", say) sees no patients at all until `GetTherapistScope()` says otherwise.
- The slot filter also shows a therapist the slot under a live booking of their patient, so a moved patient's booking
  can still be accepted or cancelled. Such a slot isn't theirs: booking and the schedule check the owner separately.
- Another therapist's slot answers a booking with the same 409 as a slot that doesn't exist.
- After a patient moves, the old therapist's schedule still shows the hour as booked, without saying who it is.
- A therapist on leave can still write and sign notes (refused before). One who was removed gets 404 as soon as they
  try to write, even if their token still runs.
- Therapists may switch their own patient active or inactive.
- Expired requests are tidied up when a list is opened. A therapist's visit now tidies only their own patients'.
- The therapist *names* typed on an exercise assignment or an appointment edit are stored as sent. Task 9 records who
  really did it.
- `EndpointAccessTests` holds the exact Owner-only and Therapist-only endpoint lists.

**For task 5:**
- The note requests no longer need `therapistId`. The panel still sends it and the API ignores it: remove it.
- `actingTherapistId/Name` is now simply the patient's current therapist (null when there is none). The panel's
  "{0} is no longer active..." texts (note `Edit` and `Details`) are wrong when the author still works here, and the
  new-note dialog still blocks a therapist on leave. Change both, with their Arabic texts.
- A therapist gets 403 on the dashboard, and only their own row from `admin/therapists`.

---

## Core UI: Admin panel

- [x] **5. Profile picker, Management screen, unlock and switch.** After clinic login the panel shows the picker; therapists unlock with a PIN pad, the owner via Management + password; navigation reflects the role. _New: `ProfilePickerController` + views, PIN pad UI. Modifies: login flow, ApiClient token handling, BaseController, main layout nav. Depends on: 3, 4._

> **Prompt:**
> Implement task 5 from docs/profiles-rbac/TASKS.md.
> - After clinic login, store the clinic session token and redirect to `/profiles` (picker). There's no session check in BaseController today (expiry is handled by `SessionExpiredExceptionFilter`), so add it in one place. If there's no profile token, redirect to the picker (not the login page); if no clinic session, redirect to login. Keep SessionExpiredRedirect semantics, and the 401 for fetch calls (note autosave, dashboard feed).
> - ApiClient/ExecuteWithRefreshAsync: use the PROFILE token for all normal calls and refresh via the profile refresh endpoint; if profile refresh fails, return to the picker (the clinic session may still be valid). Picker calls use the clinic session token. The `ApiClient` overloads whose lambda returns null/false refresh on ANY failure; make them refresh on 401 only, so a 403 or 404 doesn't end the session. Keep each cookie's original lifetime when refreshing: today a refresh cuts it to 8 hours.
> - Picker page (`/profiles`): large rounded tiles (16px radius) for active Therapist profiles only — initials avatar, name, a lock badge if locked, "PIN not set — ask your manager" if hasSecret is false (tile disabled). A discreet "Management →" link at the bottom right.
> - Therapist unlock: modal with a 6-digit PIN pad (big tap targets, min 48px, works with touch on iPad and keyboard on PC; masked dots; auto-submit on the 6th digit; clear/backspace). Errors: wrong PIN (shake + message), locked ("Locked — ask your manager"), not set.
> - Management page (`/profiles/management`): Owner tiles; selecting one shows a password field (`autocomplete="off"`, non-standard field name/id so browsers don't offer to save it) and a "Keep me signed in — personal device only" checkbox. Wrong password / locked (show "try again in 15 minutes") states.
> - Therapist unlock also has the "Keep me signed in — personal device only" checkbox, unchecked by default.
> - Header: show current profile name + role and a "Switch profile" button (calls switch, clears profile token, back to picker). Clinic "Log out" fully signs out.
> - Navigation: Therapist sees Patients, Appointments, Appointment requests, My schedule, Exercises, Settings (own). Owner sees everything. Therapists land on Appointments; the logo link and the "could not load" redirects that go to the Dashboard must go there too.
> - Hide what a therapist can't do: therapist filters and pickers, the patient form's therapist field, deleting a patient. Hiding is only UX: the API already enforces it. For the Owner, hide note writing and signing.
> - Deleting a patient and removing a therapist ask for the management password (update the dialog text).
> - When the Owner changes a patient's therapist and the patient has upcoming appointments, show a warning listing them.
> - All strings in both .resx (ar + en), RTL correct. physiolink.css + brand tokens; iOS-style, calm, uncluttered.
> - If mustChangeSecret is true after unlock, redirect to a placeholder route `/profiles/change-secret` (built in task 6).

_Done when:_ on PC and on an iPad-sized viewport you can: log in → see only therapist tiles → unlock with PIN → see only own data → Switch profile → Management → owner password → see everything; locked and not-set states render in both languages.

**Done 2026-12-14. Panel only: no API change, no migration. Choices made, or worth knowing:**
- The check is the authorization setup in the panel's `Program.cs`, not `BaseController`. The default and fallback
  policies need an unlocked profile, so a forgotten controller is closed. Owner pages add
  `[Authorize(Roles = PanelUser.Owner)]`, note writing `PanelUser.Therapist`. No profile → `/profiles`; a therapist on an
  owner page → Appointments; fetch calls get 401 or 403 instead.
- Cookies: `auth_token`/`refresh_token` are the clinic session, `profile_token`/`profile_refresh_token` the profile. Who
  is unlocked is in the encrypted sign-in cookie as claims, read through `Helpers/PanelUser.cs`. `Services/PanelSession.cs`
  is the only code that writes them.
- `BaseController.SessionExpiredRedirect()` is now `RedirectHome()` (the role's first page). A dead session is only ever
  handled by `SessionExpiredExceptionFilter`.
- The bar that small screens had is now at every width: who is unlocked, and "Switch profile". The owner's role reads
  "Manager" in the panel.
- A locked tile still opens the PIN pad, because the owner may have unlocked the profile since the page loaded.
- The owner opens a draft read-only. A therapist opening another's draft is told who started it.
- When another profile is unlocked in a second tab, an open note stops autosaving and says which profile to go back to.
  Nothing typed is lost, and it can't be saved under the wrong name.
- The therapist-change warning is in both edit dialogs and the edit page, before saving. It never blocks.
- Panel tests are in a new project, `PhysioLink.AdminPanel.Tests`, against a fake API (`FakeApi`).

**For task 6:** `/profiles/change-secret` (`ProfilePickerController.ChangeSecret`) is a page with a Continue button, and
an unlock with `mustChangeSecret` lands on it. Nothing stops a therapist from leaving it yet. Therapists have only the
Language tab in Settings (`_SettingsTabs`).

**For task 7:** check before the release: the panel doesn't store its cookie encryption keys anywhere, so a redeploy
probably signs everyone out, even with "Keep me signed in". The keys need a place that survives a deploy.

**For task 8:** `session.KeepSignedIn` is in the sign-in cookie as `PanelUser.KeepSignedInClaim`. Switching goes through
`POST /profiles/switch`, which needs an anti-forgery token.

---

## Interactions & States

- [x] **6. Forced and voluntary secret change.** First unlock (and after any reset) forces a new PIN/password; therapists can change their PIN anytime in Settings; the owner can change their password. _New: change-secret endpoint + page. Modifies: Settings page. Depends on: 5._

> **Prompt:**
> Implement task 6 from docs/profiles-rbac/TASKS.md.
> - API: POST `api/v1/profiles/me/secret` [Profile] { currentSecret, newSecret } → verify current, validate new (PIN: 6 digits, reject 000000/123456/same digit repeated; password: min 8), hash, MustChangeSecret = false, SecretVersion++ (revokes other sessions of this profile), return a fresh token pair for this device. Therapist PINs and owner passwords use the same endpoint.
> - While MustChangeSecret is true, the API rejects every Profile endpoint except `me/secret` and `switch` with 403 + a machine-readable code; the AdminPanel catches it and shows `/profiles/change-secret`.
> - AdminPanel `/profiles/change-secret`: PIN pad flow for therapists (enter new, confirm), password form for owner. Explain briefly why ("Choose your own PIN so only you can open your profile").
> - Settings: Therapist sees a "Change my PIN" section (no Security tab). Owner's Security tab gets "Change my management password".
> - ar + en strings. Tests: forced-change gate; SecretVersion bump invalidates the other device's refresh.

_Done when:_ a therapist with a temporary PIN is forced to set a new one before seeing any data; changing PIN on one device signs that profile out on others.

**Done 2026-12-14. API and panel, no migration. Built differently from the prompt, or worth knowing:**
- `me/secret` also takes the device's `refreshToken`. It carries "Keep me signed in" over to the new session, and a
  device that was already signed out can't use a leftover token to make a new one.
- Its refusals are `{ message, code }`: `wrong_secret`, `invalid_secret`, `weak_secret`, `same_secret` (400) and `locked`
  (423). Only a wrong current secret costs an attempt, towards the same five as unlocking.
- Refused as too easy: one digit repeated, and runs up or down (123456, 654321). `ProfileSecretRules.IsWeakPin` is only for
  PINs people choose themselves.
- The gate is middleware in the API and in the panel (`TemporarySecretGate` in both), not part of a policy: an endpoint with
  only `[Authorize(Roles = ...)]` never runs the Profile policy. `[AllowTemporarySecret]` opens an endpoint to it.
- The forced page asks for the temporary PIN once more. The API needs it, and the browser must not keep a PIN between
  pages. A wrong one is only noticed after the third step.
- **Other devices are signed out at their next refresh, so within 20 minutes**, like every other way a session ends: the
  token lasts 15, and the API accepts it 5 minutes longer because `ClockSkew` isn't set (`Program.cs`). Setting it to
  zero makes it 15, but also shortens the patient app's tokens, so it was left alone.
- `POST /profiles/change-secret` in the panel serves the forced page and Settings, for both roles. The pad is
  `pin-pad.js` with the `_PinKeys` partial, shared by the picker, the forced page and Settings → My PIN.

**For task 7:**
- A temporary PIN is `SetSecret(..., mustChange: true)`, checked with `IsValidPin` only. A therapist who is unlocked
  when it is reset goes back to the picker within 20 minutes, then to the forced page.
- The Security tab already has "Change my management password" and "Change the clinic login password". Add the therapists
  table there. `_PinKeys` and `pin-pad.js` can't show what is typed; the temporary PIN field should.

**For task 8:** the forced page is in the picker's layout, so it needs the idle timer too.

---

- [x] **7. Security tab & therapist lifecycle (Owner).** The owner manages therapist PINs, lockouts, the clinic password and therapist deactivation from Settings → Security. _Modifies: Settings/Security tab, therapist create/edit/remove flow. Depends on: 5, 6._

> **Prompt:**
> Implement task 7 from docs/profiles-rbac/TASKS.md.
> - API [Owner]:
>   - Creating a therapist already creates their Therapist profile (task 1). It now also requires an initial temporary PIN (MustChangeSecret = true).
>   - POST `api/v1/profiles/{id}/reset-pin` { temporaryPin } (Therapist profiles only) → hash, MustChangeSecret = true, clear lockout, SecretVersion++.
>   - POST `api/v1/profiles/{id}/unlock-account` → clear lockout.
>   - Removing a therapist who left (the existing DELETE `admin/therapists/{id}`, a soft delete): blocked with a clear message while they still have assigned patients (owner must reassign first), then the profile is deactivated (task 1 already does this part: IsActive = false + SecretVersion++, which kills sessions). Never hard delete. The assigned-patients check is what is missing today.
>   - The Active switch (`Therapist.IsActive`) stays what it is: on leave, no new bookings. It doesn't touch the profile or need patients reassigned.
>   - Guard: an Owner profile can never deactivate itself or the last active Owner in the clinic.
> - AdminPanel Security tab (Owner only; returns 403 page for therapists even via direct URL):
>   - Existing clinic login password change stays.
>   - "Management password" change (from task 6).
>   - Therapists table: name, PIN status (set / temporary / not set), locked badge, actions Reset PIN (modal with temporary PIN input) and Unlock.
>   - After removing a therapist, show a prompt: "Change the clinic login password? The removed therapist knows the current one." with a button to the clinic password form.
> - Therapist create form: add "Initial PIN" field. Keep existing form conventions.
> - ar + en strings. Tests: therapist can't call any of these (403); reset kills existing sessions; can't remove a therapist with patients; a therapist on leave can still unlock; can't remove the last owner.

_Done when:_ as owner you can create a therapist with a temp PIN, reset and unlock PINs, and remove a therapist (after reassigning their patients); the removed therapist's open session dies on next refresh and their tile disappears.

**Done 2026-12-14. API and panel, no migration. Choices made, or worth knowing:**
- New owner endpoints in `ProfilesController`: `GET profiles/therapists`, `POST {id}/reset-pin`,
  `POST {id}/unlock-account` and `DELETE {id}`. Reset and unlock work on therapist profiles only, so
  nobody can clear the owner's 15-minute lockout from inside.
- Nothing could deactivate an owner, so the last-owner rule needed something to guard: `DELETE
  profiles/{id}` removes an **owner** profile, never your own and never the last one (a lock on the
  clinic row stops two owners removing each other). **No panel page calls it.**
- A therapist can't be removed while a patient is assigned, inactive ones included. 409
  `{ code: "has_patients", patients }`. Appointments already booked with them stay, with their name.
- Creating a therapist needs `temporaryPin`. Therapists from before show "Not set" and a "Set PIN" button.
- A temporary PIN only has to be 6 digits. The panel turns Arabic and Persian digits into 0-9.
- **Profile tokens now end at 15 minutes** (`OnTokenValidated` in the API's `Program.cs`), so a reset
  or a removal signs the profile out within 15, not 20. Patient tokens keep .NET's 5 minutes of grace.
- The panel's cookie keys go in `DATA_PROTECTION_KEYS_PATH`, a Railway volume: see `DEPLOY.md`.
- A therapist who opens `/Settings/Security` is sent to Appointments, as from every owner page. The
  API answers 403.

**For task 10:** `EndpointAccessTests` has the four new endpoints in its owner-only list.

---

- [x] **8. Auto-lock on shared devices.** Sessions without "keep me signed in" return to the picker after 10 minutes of inactivity. _Modifies: layout JS, profile token handling. Depends on: 5._

> **Prompt:**
> Implement task 8 from docs/profiles-rbac/TASKS.md.
> - Store keepSignedIn with the profile session. If false: a small idle timer script (IIFE + DOMContentLoaded + window.* pattern) on all profile pages tracks mouse/keyboard/touch; after 10 minutes idle (make it a config value), call the switch endpoint and go to the picker. Show a 30-second "Still there?" warning first. Sync across tabs of the same browser via localStorage events (wrap storage access in try/catch).
> - Server-side backstop: a non-keepSignedIn profile refresh token is rejected if unused for >10 minutes (sliding), so the lock holds even if JS is blocked.
> - If keepSignedIn is true: no idle lock; profile refresh token lasts 30 days.
> - Unsaved-work safety: the note editor already autosaves drafts every 15 seconds, so save before locking. Anything kept in the browser is patient data on a shared device: key it by profile and clear it on restore and on log out. If a form has unsaved changes, the warning says so; don't silently discard — keep the draft in sessionStorage (try/catch) and restore it after the same profile unlocks again.

_Done when:_ on a shared device a therapist is returned to the picker after ~10 idle minutes (with the warning); on a "keep me signed in" device they stay in for days.

---

- [x] **9. Audit attribution.** Clinical actions record which profile did them. _Modifies: SOAP notes (if present), exercise assignments, appointment approve/decline, patient reassignment. Depends on: 4._

> **Prompt:**
> Implement task 9 from docs/profiles-rbac/TASKS.md.
> - Add nullable `CreatedByProfileId` (and `UpdatedByProfileId` where records are editable) to: clinical/SOAP notes (if the entity exists), exercise assignments, and the appointment approval/decline record (e.g. `DecidedByProfileId` + `DecidedAtUtc`). Add a small `PatientAssignmentHistory` table (patient, old and new therapist, `ReassignedByProfileId`, timestamp): reassignment is only a field on the patient edit form today, with no record kept.
> - Fill them from the profile token automatically (SaveChanges interceptor or explicit in services — choose one and apply consistently).
> - Migration `AddProfileAttribution` (show the command; don't run it). Existing rows stay null.
> - AdminPanel: show "by <name>" on notes, assignments and appointment decisions in patient history (ar + en).

_Done when:_ creating a note/assignment and approving an appointment as therapist A shows "by A" in the patient history; after reassignment, therapist B sees A's entries labelled correctly. Notes keep showing their therapist's name as today.

---

## Review

- [x] **10. Hardening pass.** Review the whole feature for authorization holes and leaks.

> **Prompt:**
> Review all changes on branch feature/profiles-rbac against docs/profiles-rbac/DECISIONS.md and TASKS.md. Check specifically:
> 1) the endpoint-enumeration test covers every endpoint and the allowlist is exactly the two picker endpoints (plus anonymous/public and patient endpoints, justified);
> 2) no Therapist-role query can return another therapist's patient-related data (look for IgnoreQueryFilters, raw SQL, Include chains, aggregate/count endpoints, dashboard stats, search/autocomplete endpoints, file/media URLs, exports);
> 3) Owner-only endpoints all have role checks on the API, not just hidden UI;
> 4) PINs, passwords, hashes and tokens never appear in logs, responses, exceptions or ViewData;
> 5) lockout counts can't be bypassed (e.g. by switching profiles or parallel requests);
> 6) SecretVersion/deactivation really revokes refresh tokens;
> 7) the Management password field isn't saved by browsers and nothing pre-fills it;
> 8) patient (Flutter) endpoints still work, and patients stay signed in across the release;
> 9) the support endpoint is unreachable without PHYSIOLINK_SUPPORT_KEY.
> List findings ranked by severity, then fix the ones I approve.

_Done when:_ findings fixed or consciously accepted; all tests pass.

**Tasks 3-7 reviewed 2026-12-14. Tasks 8-9 reviewed 2026-12-15** (see "Tasks 8-10 notes" below).
Fixed:
- Changing the clinic password now ends every other session, open profiles included. The panel names
  its own profile session (`refreshToken` on `admin/settings/password`), which stays. The picker also
  refuses a clinic token issued before the change (`ClinicPasswordStamp`).
- The management password box in the two confirm dialogs has no name; `site.js` moves its value to a
  hidden field (`data-moves-to`) so the browser doesn't offer to save it. Not tried against a real
  browser's password manager.

Left open, both low:
- A temporary PIN may be an easy one (123456): a colleague could use it before the therapist does.
- Five wrong management passwords lock the owner for 15 minutes and stop their open session refreshing.

---

## Tasks 8-10 notes (2026-12-15)

**Task 8, idle lock.** `Views/Shared/_IdleLock.cshtml` + `wwwroot/js/idle.js`, rendered by both layouts for an unlocked
profile without "keep me signed in". Idle time is `Session:IdleLockMinutes` in the panel's appsettings (default 10,
clamped 1-11), with a 30-second "Still there?" prompt. The timer pings `POST /profiles/keepalive` (at most every 90
seconds while somebody works), which refreshes the profile session; any other tab of the browser counts through
localStorage. Server backstop: `AuthSession.IdleLimit` = 12 minutes without a refresh ends a non-keep profile session
(keep-signed-in stays 30 days). The 2 extra minutes cover someone answering the prompt late. The 15-minute access token
can still work for a few minutes after the session ends in a browser that blocks the script; accepted.
Unsaved work: the note editor saves itself first (`window.plIdleHook`); other forms with typed changes are kept in
`sessionStorage` (`pl-draft:<profileId>`, no passwords or tokens, dropped after 8 hours), put back when the same profile
opens that page again, offered as a link from any other page, and removed on restore and on log out (`site.js`).
Restoring into the note editor's dynamic tables is not attempted: its own autosave covers it. The script was checked
in a browser with a stand-in page, not against a real clinic session.

**Task 9, attribution.** `IProfileAttributed` (`CreatedByProfileId`, `UpdatedByProfileId`) on `ClinicalNote` and
`ExerciseAssignment`, stamped by `PhysioLinkDbContext.SaveChangesAsync` from the token; patients and background code
leave them alone. `Appointment.DecidedByProfileId` + `DecidedAtUtc` are set explicitly where the clinic accepts,
declines, cancels or books. `PatientAssignmentHistory` records each therapist change (names are snapshots) and is
filtered through the patient's therapist like the rest. Migration `AddProfileAttribution` (additive, nullable; existing
rows stay null). The panel shows "by <name>" under assigned exercises, in the appointment history outcome, and a
"Therapist history" card on the patient page. Notes keep their therapist's name as before; their profile id is stored
but not shown separately.

**Task 10, review.** Ran the checklist again after tasks 8-9 and the demographics work. No `IgnoreQueryFilters` was
added to admin paths (remaining uses: seeder, patient-app repositories, background code, the support endpoint, the
profile refresh, and explicitly clinic- and id-filtered lookups). The new history table is in the therapist filters. No
new API endpoint was added, so `EndpointAccessTests` is unchanged and passes; the one new panel endpoint
(`/profiles/keepalive`) needs an unlocked profile and an anti-forgery token. Nothing new is logged: ids only.
Still accepted from before: an easy temporary PIN, and the owner's 15-minute lockout also stopping their open session.

---

## Rollout checklist (manual, Fares)

- [ ] Set `PHYSIOLINK_SUPPORT_KEY` on Railway (API) — long random value, stored in your password manager.
- [ ] Release A: merge tasks 1-2.
- [ ] For each existing clinic: call the support endpoint to create the Owner profile with a temporary password; give it to the owner **by phone**, not WhatsApp text.
- [ ] Add a volume to the admin panel on Railway and set `DATA_PROTECTION_KEYS_PATH` (DEPLOY.md, Release B).
- [ ] Release B: merge tasks 3-7, outside clinic hours. Therapists can't work until the next two steps are done.
- [ ] Owner logs in → Management → sets own password → Security tab → sets a temporary PIN for each therapist.
- [ ] Each therapist unlocks once and chooses their own PIN.
- [ ] Explain to the owner: change the clinic login password whenever a therapist leaves.
- [ ] Owners who also treat patients: create a Therapist profile for them too (they'll have both a tile and Management access).

## Later (not in this build)

- `Staff` role (secretary: clinical + scheduling, no finance) — **required when the finance module ships**.
- `Accountant` role with the finance module.
- Owner recovery email + self-service reset link.
- Fuller PhysioLink superadmin tool (impersonation, audit view) on top of the support endpoint.
- Per-device trust ("this is a shared device" flag set by the owner) if the checkbox proves unreliable.
