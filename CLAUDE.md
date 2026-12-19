# PhysioLink

Project instructions for Claude Code. Private, per-machine notes live in CLAUDE.local.md (not checked in).

## UI: avoid the AI-generated look

The user rejects UI that looks machine-made. Before adding or restyling any screen, look at how
mature products do the same thing (Stripe, Linear, Notion, GitHub settings, Apple Settings) and copy
their restraint. Rules:
- No tinted "info" callout boxes with a bold heading and a paragraph to explain a section. If a card
  needs context, use one plain grey sentence under the card title (see the Working hours card).
  Alerts are for real errors and warnings only.
- Never restate the card title in a heading inside the card. Don't add a heading plus a sentence
  where one sentence will do.
- No decorative blue/purple tints, gradients, glows, emoji, or icon-in-a-colored-square for
  decoration. Neutral surfaces, one accent colour, real hierarchy from size and weight.
- Write copy the way a person on the team would: short, specific, no filler like "Here's how...".
- Reuse existing components in physiolink.css before inventing a new one.

## Clinical notes feature, context and rules

Plan: docs/clinical-notes/TASKS.md. Read it at the start of every clinical-notes session.

Solution: .NET 9 Clean Architecture. The solution root is Backend/.
  PhysioLink.Domain / PhysioLink.Application / PhysioLink.Infrastructure /
  PhysioLink.API / PhysioLink.AdminPanel / PhysioLink.Tests
DB: PostgreSQL via EF Core (Npgsql 9.0.4). Hosting: Railway (API, AdminPanel, Postgres).
Local dev DB: Postgres on port 5433. Starting the API applies pending migrations automatically,
and merging to master deploys to production and applies migrations there.

What we're building: clinical documentation in the AdminPanel. Two note types in v1:
"InitialAssessment" (evaluation report) and "SoapNote" (daily treatment note).
Template-driven: each note type has a code-defined template (sections -> fields). The
AdminPanel renders forms from the template; note content is stored as jsonb keyed by
field key. Notes store TemplateKey + TemplateVersion so old notes always render with the
template version they were written with. Never change or delete a published template
version: add a new version instead.

Lifecycle: Draft -> Signed. Drafts autosave and can be edited or deleted. Signed notes are
immutable (no update, no delete); corrections are append-only addenda.

Auth model: staff sign in with the clinic's shared login, then unlock a profile (Owner or
Therapist; see the profiles section below). Only the unlocked profile's token opens admin
endpoints. Patients ALSO log in (role "Patient") and their JWT carries a ClinicId claim, as does
the shared login's, so every clinical-notes endpoint must be
[Authorize(Policy = AuthPolicies.Profile)]. Writing (create, save, sign, delete draft, addendum) is
Therapist only; the Owner reads. The author/signer is the signed-in therapist, from the token and
never from the request. The patient's current therapist takes over an earlier therapist's draft;
signed notes keep their author. Signing is an attestation ("I confirm this note is accurate"), not
a legal e-signature.

Multi-tenancy is a hard gate: ClinicId always comes from the JWT via ICurrentClinicService,
never from URL or body. ClinicalNote and ClinicalNoteAddendum inherit ClinicScopedEntity
so the global query filter (current clinic + IsDeleted = false) applies. ClinicId is NOT set
automatically on insert: the service sets it from ICurrentClinicService (see
PatientAttachmentService). Any PatientId/TherapistId/AppointmentId/source-note id in a request
must be verified to belong to the current clinic (a filtered lookup returning null -> 404).
Do NOT use IgnoreQueryFilters anywhere in this feature.

Clinical data is sensitive health data:
- Never log note content, addendum text, or field values. Log ids only.
- Never put note content in exception messages or ProblemDetails.
- Not visible in the patient Flutter app in v1.

Where code goes (copy the patient attachments set: AdminPatientsController +
PatientAttachmentService + PatientAttachmentDto):
- Interfaces: PhysioLink.Application/Interfaces. DTOs: PhysioLink.Application/DTOs/ClinicalNotes.
  Request validators: PhysioLink.Application/Validators/ClinicalNotes (auto-registered).
- Templates + content validator: PhysioLink.Application/ClinicalNotes/Templates.
- Services: PhysioLink.Infrastructure/Services, using PhysioLinkDbContext directly; registered
  in PhysioLink.API/Program.cs.
- API controllers: PhysioLink.API/Controllers/Admin, routes under /api/v1/admin/.
- Primary keys are named after the entity: ClinicalNoteId, ClinicalNoteAddendumId.

Conventions that must be preserved:
- Migrations: run from Backend/ with  -p PhysioLink.Infrastructure -s PhysioLink.API
- Env vars set via PowerShell $env: before migrations (CONNECTION_STRING, JWT_SECRET).
- Entity config via IEntityTypeConfiguration<T>. Validation via FluentValidation.
- Soft delete + audit fields come from AuditableEntity (CreatedAt, UpdatedAt, IsDeleted, stamped
  in SaveChangesAsync). There are no CreatedBy fields.
- Filtered indexes use .HasFilter("\"IsDeleted\" = false") style.
- Existing enums are stored as ints; the clinical-notes enums are stored as strings on purpose.
- API routes under /api/v1/admin/. List endpoints paginated (?page=1&pageSize=20) and return
  PagedResult<T>.
- Existing API errors are { message } bodies. Clinical notes use ProblemDetails /
  ValidationProblemDetails (field-keyed "errors").
- AdminPanel: ExecuteWithRefreshAsync for authenticated ApiClient calls (ExecuteRawWithRefreshAsync
  when the caller needs the status code and error body, e.g. clinical-notes 400/409);
  BaseController with RedirectHome() for logged-in pages; Task.WhenAll for parallel
  API calls; plain string (not domain enums) in AdminPanel; stylesheet is physiolink.css;
  Tom Select (CDN, loaded in _Layout) for searchable dropdowns; page/modal scripts are inline
  <script> blocks using IIFE + DOMContentLoaded + window.*.
- Localization: English text is the key (L["English text"]); Arabic goes in the single
  Resources/SharedResource.ar.resx. Keys must not differ only by case.
- AdminPanel JSON POSTs send the anti-forgery token in a RequestVerificationToken header
  (needs AddAntiforgery(o => o.HeaderName = "RequestVerificationToken")).
- The patient details page is stacked cards, not tabs.
- DateTime.SpecifyKind(value, DateTimeKind.Utc) before PostgreSQL writes from MVC forms.
- Keep "speciality" (British spelling). Keep AssignmentController singular.
- Do not rename existing classes, files or routes.
- Clinic local time zone: Asia/Hebron (ClinicTime helpers in Application/Common and
  AdminPanel/Helpers). Store UTC, display local.
- Brand: primary #004AAD, secondary #4CAF82, background #F2F2F7, DM Sans, 16px card radius.
- Arabic UI must render RTL. Free-text inputs use dir="auto" (therapists mix Arabic and English).
- Tests: xUnit with hand-written fakes (no mocking library). DB tests run against the local dev
  DB (TestDb.ConnectionString, TEST_DB_PASSWORD env var). Tests run in parallel, so a test that
  writes creates its own clinics (TestClinic helper) and deletes only those. Never write to the
  seeded clinics (11111111-... and 22222222-...).

## Profiles & role-based access feature, context and rules

Read docs/profiles-rbac/DECISIONS.md before any task in docs/profiles-rbac/TASKS.md. Work one task
per session, on branch feature/profiles-rbac. The solution, conventions and migration rules above
apply here too.

How it is enforced (PhysioLink.API/Authorization/AuthPolicies.cs): the Profile policy is also the
default and the fallback, so an endpoint with no attribute is closed to patients and clinic
sessions. Public endpoints need [AllowAnonymous] and an entry in EndpointAccessTests, which calls
every endpoint with every kind of token. Owner-only and Therapist-only endpoints add
[Authorize(Roles = ...)] and go in that test's lists. Panel refresh tokens are AuthSession rows (hashed, one per
sign-in); patients keep theirs on Users.RefreshToken.

While a PIN or password is one somebody else chose (MustChangeSecret), the profile opens nothing but replacing it:
TemporarySecretGate, in the API and in the AdminPanel, refuses every endpoint without [AllowTemporarySecret]. Add that only to
what replaces the secret or leaves the profile.

In the AdminPanel the same rules are in Program.cs: every page needs an unlocked profile unless it says otherwise, and
owner pages add [Authorize(Roles = PanelUser.Owner)]. Read who is unlocked through Helpers/PanelUser.cs
(User.IsOwner(), User.TherapistId()...), never from a token. PanelSession is the only code that writes the sign-in
cookies. A dead session is handled by SessionExpiredExceptionFilter (profile -> /profiles, clinic -> login). Panel tests
are in PhysioLink.AdminPanel.Tests, against a fake API.

The Flutter patient app calls the same API with PATIENT tokens, and shares auth/login, auth/refresh
and auth/logout with the panel. Never break patient endpoints or sign patients out.

Naming: code, routes, headers, env vars, docs and UI text use the PhysioLink name only, never the
parent company's. Exception: the public privacy and support pages, which name the legal owner.

Access model (decided, do not redesign):
- The shared clinic login stays. It is NOT a security boundary: all staff know it.
- Clinic login returns a CLINIC SESSION token (no role). It may ONLY list profiles and unlock one.
  It carries a clinic id, so the clinic query filter would happily return clinic-wide data if it
  reached a normal endpoint: reject it at the authorization layer.
- Clinic sessions are per device: signing in on one device must not sign another out.
- Unlock returns a PROFILE token with claims sub (the clinic's user id), ClinicId (exact casing,
  CurrentClinicService matches it case-sensitively), profileId, role ("Owner" | "Therapist"),
  therapistId (Therapist only), secretVersion.
- Roles are strings/enum, never a bool, so "Staff"/"Accountant" can be added later.
- Owner sees everything in the clinic, but only reads clinical notes.
- Therapist sees only patients where Patient.TherapistId == therapistId. Anything that belongs to a
  patient (appointments, notes, attachments, assignments, completions) is scoped through the
  PATIENT's therapist, not the therapist on the record, so history follows the patient. Only
  AppointmentSlot is scoped by its own TherapistId. Patient.TherapistId is nullable: unassigned
  patients are Owner only.
- The query filters in PhysioLinkDbContext do this (BuildTherapistFilters, scope from
  ICurrentClinicService.GetTherapistScope()). They are off for the Owner, patients and background
  code. A new entity with a PatientId must join that list (TherapistScopingTests checks).
- Not covered by a filter, so the service must check: Therapists (names are looked up there) and
  whose slot it is. A therapist can also see the slot under a moved patient's live booking, so use
  CanAccessTherapist before changing a schedule.
- ExerciseAssignment and ExerciseCompletion are not ClinicScopedEntity, so no clinic filter protects
  them: check the patient on every read and write.
- Out-of-scope records return 404, not 403. Owner-only endpoints return 403 to therapists.
- Any cache key for scoped data includes the profile, not just the clinic.
- Therapist.IsActive = false means on leave (no new bookings, profile still works). A therapist who
  left is soft-deleted, which also deactivates the profile. Profiles are never hard-deleted.
- Secrets: therapist = 6-digit PIN, owner = password (min 8 chars), hashed with PasswordHasher<T>.
  Never log PINs, passwords or tokens.
- Lockout after 5 wrong attempts. Therapist: until the owner unlocks or resets. Owner: 15 minutes
  (time-based, so a therapist can't lock the owner out on purpose).

Code with no HTTP user gets NO clinic id. In those places only (background jobs, the support
endpoint), use .IgnoreQueryFilters() and ALWAYS filter by a specific id.

Releases: merge to master after task 2, then not again until task 7.

<!-- MOMENTIC SKILLS START (mo) -->
## Momentic agent skills (`qa skills`)

This project has Momentic agent skills installed in `.claude\skills/`. Before you run Mo sessions with the `qa` CLI, load the most relevant skill: `mo-qa`.
<!-- MOMENTIC SKILLS END (mo) -->
