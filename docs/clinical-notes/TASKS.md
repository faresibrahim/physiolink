# Build Tasks: Clinical Notes (SOAP Notes + Assessment Reports)

Feature: in the web admin panel, therapists can write an **Initial Assessment** report and **daily SOAP notes** for a patient. Drafts save automatically. Signing a note locks it, and any change after that goes in as an addendum. Assessment reports print with the clinic's letterhead.

This is **v1, built to be changed**. The form fields come from template definitions in code, so feedback from pilot therapists ("add a field for X", "this dropdown is missing Y") means editing one definition file, with no migration and no new views.

Date: 2026-12-10
Branch: `feature/clinical-notes`

---

## How to use this file with Claude Code

1. Put this file in the repo at `docs/clinical-notes/TASKS.md` and commit it.
2. Paste the **Project context** block below into your `CLAUDE.md` (done: it is in the repo-root `CLAUDE.md`) (or tell Claude Code to read this file at the start of every session).
3. Work **one task per session**. For each task:
   - Start in **plan mode** (Shift+Tab twice) and paste the task's prompt.
   - Read the plan, correct anything that breaks a convention, then let it implement.
   - Check the "Done when" list yourself, then commit (`git commit -m "clinical-notes: <task name>"`).
   - Tick the box in this file.
4. If Claude Code proposes renaming existing files, classes or routes, say no (see conventions).

---

## Project context (paste into CLAUDE.md)

```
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

Auth model: one ClinicAdmin login per clinic. Therapists are profile records WITHOUT their
own logins. Patients ALSO log in (role "Patient") and their JWT carries a ClinicId claim, so
every clinical-notes endpoint must be [Authorize(Roles = "ClinicAdmin")], never a bare
[Authorize]. The note's author/signer is a therapist chosen from the clinic's therapists.
Signing is an attestation ("I confirm this note is accurate"), not a legal e-signature.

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
  BaseController with SessionExpiredRedirect() for logged-in pages; Task.WhenAll for parallel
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
  DB (TestDb.ConnectionString, TEST_DB_PASSWORD env var) using the seeded clinics
  11111111-1111-1111-1111-111111111111 and 22222222-2222-2222-2222-222222222222, and must
  delete the rows they create.
```

---

## Design summary (read once, before Session 0)

### Data model

**`ClinicalNote : ClinicScopedEntity`**

| Field | Type | Notes |
|---|---|---|
| ClinicalNoteId | Guid, PK | named after the entity, like `PatientId` |
| PatientId | FK, required | |
| TherapistId | FK, required | author |
| AppointmentId | FK, nullable | set when started from an appointment. Filtered unique index: one non-deleted note per appointment |
| NoteType | enum stored as string | `InitialAssessment`, `SoapNote` |
| TemplateKey | string(50) | e.g. `initial_assessment` |
| TemplateVersion | int | e.g. `1` |
| VisitDate | `DateOnly` → `date` | calendar date in clinic local time |
| Status | enum stored as string | `Draft`, `Signed` |
| Content | string → `jsonb` | `{ "fieldKey": value, ... }` |
| PainScore | int?, 0–10 | promoted from content on every save, for lists and a future pain-over-time chart |
| SignedAtUtc | DateTime? | |
| SignedByTherapistId | FK, nullable | |
| Version | `uint` mapped to Postgres `xmin` | optimistic concurrency (autosave from two tabs) |

Indexes: `(ClinicId, PatientId, VisitDate DESC)`, `AppointmentId` (filtered unique, not deleted).

**`ClinicalNoteAddendum : ClinicScopedEntity`**: ClinicalNoteAddendumId (PK), ClinicalNoteId (FK), TherapistId (FK), Text (max 4000). Uses the base `CreatedAt` as its timestamp. Append-only.

### Templates (code-defined, versioned)

Location: `PhysioLink.Application/ClinicalNotes/Templates/`. One static definition per (key, version), registered in an `IClinicalNoteTemplateRegistry`.

```
TemplateDefinition { Key, Version, NoteType, TitleEn, TitleAr, Sections[] }
Section            { Key, TitleEn, TitleAr, Fields[] }            // S / O / A / P, or sub-sections
Field              { Key, Type, LabelEn, LabelAr, HelpEn?, HelpAr?,
                     RequiredToSign, CopyForward, Options[]?, Min?, Max?, Unit?,
                     MaxLength?, Columns[]? (for table), PromoteTo? ("PainScore") }
```

Field types for v1: `text`, `textarea`, `number`, `scale` (0–10 buttons), `select`, `multiselect` (chips), `checklist`, `date`, `table` (repeating rows with typed columns: text / number / select).

- `RequiredToSign`: checked **only when signing**, never when saving a draft. Drafts can be half-empty.
- `CopyForward`: when a new note starts "from previous note", only these fields are copied.
- Options have a stable `value` plus `labelEn`/`labelAr`. Content stores the value, never the label.

### v1 template content (a starting point; the pilot will change it)

**`initial_assessment` v1**
- **Header:** referral source (select: self / physician / other), referring physician (text), medical diagnosis (text), body region (multiselect: neck, shoulder, elbow, wrist/hand, thoracic, lumbar, hip, knee, ankle/foot, other), side (select: left / right / bilateral / n/a).
- **Subjective:** chief complaint (textarea, *required*), history of present condition (textarea), onset date (date), mechanism of injury (text), current pain NPRS (scale, *promote → PainScore*), worst pain (scale), best pain (scale), pain quality (multiselect: sharp, dull, aching, burning, tingling, numbness, throbbing), aggravating factors (textarea), easing factors (textarea), 24-hour pattern (textarea), past medical history (textarea), medications (textarea), red-flag screen (checklist: none, unexplained weight loss, night pain unrelieved by rest, bowel/bladder changes, saddle anaesthesia, fever/malaise, history of cancer, recent trauma), occupation / activity level (text), patient goals (textarea).
  - _v2 (12/12/2026):_ the three pain scales are replaced by one **current pain (VAS)** field, `pain_vas` (type `vas`: a mark on an unnumbered line, "no pain" to "worst pain imaginable", stored as 0–100 mm, shown as 0.0–10.0, *promote → PainScore* rounded to 0–10). v1 notes keep their three scales.
  - _v3 (12/15/2026), from the physiotherapists' feedback:_ the pain field is labelled **VAS Scale**. Referral source gains more referrers (GP, orthopedic surgeon, neurologist, rheumatologist, sports medicine, rehabilitation physician, hospital / emergency, another physiotherapist, family / friend, insurance / employer). The 24-hour pattern becomes **Behavior of symptoms**, a `textgroup` field with morning / afternoon / evening parts (`symptom_behavior`). Special tests become `joint_tests`, a `region_tests` field: a list of tests for each body region ticked under Referral & diagnosis, each marked positive / negative / equivocal, plus a free-text `special_tests_notes`.
  - _v5 (12/28/2026):_ onset date is typed text instead of a date. The VAS Scale is marked in whole numbers: the field has `Step = 10`, so it is still stored as 0–100 mm but only in tens, and shown as 0–10. Pain quality is labelled **Nature of pain** (`pain_quality` and its choices are unchanged).
- **Objective:** observation/posture (textarea), palpation (textarea), ROM (table: joint, movement, side [L/R], active°, passive°, end-feel/notes), strength MMT (table: muscle/group, side, grade [0–5 select incl. 3+/4-/4+], notes), special tests (table: test, side, result [positive/negative/equivocal], notes), neurological screen (textarea), outcome measures (table: measure name, score, notes; free-text names like ODI/NDI/LEFS/DASH in v1), gait/balance/function (textarea).
- **Assessment:** clinical impression / PT diagnosis (textarea, *required*), problem list (textarea), prognosis (select: good / fair / poor), short-term goals (table: goal, target date), long-term goals (table: goal, target date).
- **Plan:** frequency (number, sessions/week), duration (number, weeks), planned interventions (multiselect: manual therapy, therapeutic exercise, electrotherapy/TENS, ultrasound, heat, cold, dry needling, taping, traction, patient education, home exercise program, other), plan details (textarea, *required*), HEP notes (textarea), next review date (date).
  - _v2 (12/12/2026):_ interventions add shockwave therapy.

**`soap_note` v1**
- **Subjective:** patient report (textarea, *required*), pain NPRS today (scale, *promote → PainScore*), changes since last visit (textarea), HEP adherence (select: full / partial / none / n/a).
  - _v2 (12/12/2026):_ pain today uses the same VAS field as the assessment (`pain_vas`). v1 notes keep the 0–10 scale.
- **Objective:** interventions provided (multiselect, same options as above, *copy forward*), treatment details (textarea, *copy forward*), measurements (table, same columns as ROM), response to treatment (textarea).
  - _v2 (12/12/2026):_ interventions add shockwave therapy.
- **Assessment:** progress toward goals (select: improving / no change / worse), assessment (textarea, *required*).
- **Plan:** plan for next session (textarea, *required*, *copy forward*), HEP changes (textarea), next visit (date).
  - _v3 (12/15/2026):_ pain today is labelled **VAS Scale**. **Response to treatment** moves from Objective to Assessment (required to sign) and the free-text **Assessment** field is removed. **Home exercise changes** is no longer typed: the Plan shows **Home exercises** (`home_exercises`), which the server fills in from the patient's active assigned exercises on every save and at signing, marking the ones assigned since the last signed note of that type as new. The signed note keeps that snapshot.
  - _v4 (12/28/2026):_ the VAS Scale is marked in whole numbers, as in `initial_assessment` v5.

Arabic labels: Claude Code drafts them. They are **clinical text and must be reviewed by a physiotherapist partner** before the pilot (same rule as the exercise library descriptions). Mark each `LabelAr` draft with a `// TODO(ar-review)` comment.

### API (all `[Authorize(Roles = "ClinicAdmin")]`, clinic-scoped, under `/api/v1/admin/`)

| Method | Route | Result |
|---|---|---|
| GET | `/api/v1/admin/clinical-note-templates` | all current templates (latest version per key) |
| GET | `/api/v1/admin/clinical-note-templates/{key}/versions/{version}` | a specific version (renders old notes) |
| GET | `/api/v1/admin/patients/{patientId}/clinical-notes?type=&status=&page=&pageSize=` | paged summaries: id, type, visitDate, therapist name, status, painScore, signedAt, addendaCount |
| POST | `/api/v1/admin/patients/{patientId}/clinical-notes` | create draft `{ noteType, therapistId, visitDate, appointmentId?, copyFromNoteId? }` → **201** + Location. 409 if the appointment already has a note (return its id in the ProblemDetails `extensions`) |
| GET | `/api/v1/admin/clinical-notes/{id}` | full note + template ref + addenda + `version` |
| PUT | `/api/v1/admin/clinical-notes/{id}` | save draft `{ therapistId, visitDate, content, version }` → 200 with new `version`. **409** if signed or version stale |
| POST | `/api/v1/admin/clinical-notes/{id}/sign` | `{ therapistId, version }` → 200. **400** with the list of missing required fields; **409** if not a draft or version stale |
| POST | `/api/v1/admin/clinical-notes/{id}/addenda` | `{ therapistId, text }` → 201. **409** if the note isn't signed |
| DELETE | `/api/v1/admin/clinical-notes/{id}` | soft delete, **drafts only** → 204; **409** if signed |

Content validation (server-side, against the note's template version): unknown keys rejected; value type must match the field type; select/multiselect values must be in options; numbers/scale within min/max; text ≤ 300, textarea ≤ 4000 (or the field's MaxLength); tables ≤ 50 rows; whole payload ≤ 256 KB. Return field-keyed errors: `{ "errors": { "subjective.chief_complaint": ["..."] } }`.

### Admin panel UX

- **Patient details → "Clinical notes" card** (the page is stacked cards, no tabs): list (visit date, type badge, therapist, Draft/Signed pill, pain score), filters by type, buttons **New assessment** / **New SOAP note**. The "new" modal: therapist (Tom Select), visit date (defaults today, Asia/Hebron), checkbox "Start from previous note" (pre-checked for SOAP notes when a previous note exists).
- **Editor page:** sticky header (patient name, note type, therapist, visit date, autosave status "Saved · 14:02" / "Saving…" / "Not saved, retrying"), sections S/O/A/P as collapsible cards, side panel with the patient's last signed note (read-only, collapsed on small screens) and their currently assigned exercises. Footer: **Save draft**, **Sign & lock**, **Delete draft**.
- **Autosave:** every 15 s when the form has changed, on field blur, and on `visibilitychange`/`beforeunload` (via `navigator.sendBeacon` or keepalive fetch). The editor never wipes or rewrites what the user typed (WebPT's "smart text" erasing input was a top complaint). On a 409 version conflict, show "This note was changed in another tab. Reload to see the latest version." and stop autosaving.
- **Sign modal:** therapist (pre-filled with the note's therapist), checkbox "I confirm this note is accurate and complete", lists missing required fields if the API returns 400, and links each one to its field.
- **Signed view:** read-only render, "Signed by X on dd/MM/yyyy HH:mm", addenda listed chronologically, **Add addendum** modal, **Print**.
- **Print view:** minimal layout (no nav/sidebar), clinic name, address and phone (Clinic has no logo field; use the PhysioLink logo), patient name and phone (Patient has no DOB or file number), note type, visit date, all non-empty fields (empty fields hidden), addenda, a "Therapist: ___ / Signed: ___" footer. Uses `@media print` CSS and the browser's Print → Save as PDF. This handles Arabic/RTL correctly without a PDF library. Draft prints carry a "DRAFT" watermark.

---

## Session 0: Orient Claude Code (read-only)

- [x] **Map the code this feature touches.** Claude Code reports back, no edits.

> **Prompt:**
> Read docs/clinical-notes/TASKS.md. Do not edit anything yet. Find and summarize, with file paths:
> 1) the Patient, Therapist (or whatever the professional/therapist entity is actually named), Appointment and Clinic entities, their EF configurations, and the ClinicScopedEntity base class (which audit/soft-delete fields it has);
> 2) how ICurrentClinicService and the global query filters work;
> 3) whether therapists have their own logins/roles now, or are still profile records under one clinic login;
> 4) an existing API controller + service + validator + DTO set that I should copy the style of (pick the cleanest one);
> 5) whether the Npgsql version in use supports mapping a `uint Version` property to xmin with IsRowVersion(), and whether any entity already uses DateOnly or jsonb;
> 6) the AdminPanel patient details page (controller, views, how tabs are done), the ApiClient, BaseController, the main layout, and an existing modal + script that follows the IIFE pattern;
> 7) the appointment details/list page in the AdminPanel;
> 8) how exercise assignments for a patient are fetched (for the editor's side panel);
> 9) the test project structure and whether integration tests use a real Postgres (Testcontainers) or something else.
> Then list anything in TASKS.md that conflicts with what you found (names, auth model, patterns), so I can correct the plan before Task 1.

### Session 0 findings (2026-12-10)

- **Auth:** one `ClinicAdmin` login per clinic; therapists have no logins. Patients also log in (role `Patient`) and their JWT carries `ClinicId`, so endpoints need `[Authorize(Roles = "ClinicAdmin")]`.
- **Routes:** admin endpoints live under `/api/v1/admin/...` (`Controllers/Admin`). The API table above now uses that prefix.
- **Entities:** `Patient`, `Therapist`, `Appointment` inherit `ClinicScopedEntity` → `AuditableEntity` (`ClinicId`, `CreatedAt`, `UpdatedAt`, `IsDeleted`). Keys are named after the entity. `ClinicId` is set by services, not automatically. `Clinic` has no logo; `Patient` has no DOB or file number.
- **Style to copy:** `AdminPatientsController` + `PatientAttachmentService` (Infrastructure/Services) + `PatientAttachmentDto`. Services use the DbContext directly; null → 404.
- **Npgsql 9.0.4:** `uint Version` + `.IsRowVersion()` maps to `xmin`. `DateOnly` is already used; `jsonb` and `xmin` are new.
- **AdminPanel:** the patient details page is stacked cards (no tabs); scripts are inline IIFE blocks; Tom Select comes from a CDN in `_Layout`. `ExecuteWithRefreshAsync` drops the status code and error body, so clinical-notes calls need `ExecuteRawWithRefreshAsync` and a result type. No JSON POST with an anti-forgery header exists yet. One `SharedResource.ar.resx`; English text is the key.
- **Appointments:** weekly grid (`Index`) with modals, `History`, `Requests`. No appointment details page. "Approved" = status `Confirmed`. The list response has `TherapistName` but no `TherapistId`.
- **Exercise assignments:** already returned as `exercises` by the patient-by-id call.
- **Tests:** xUnit with hand-written fakes; DB tests hit the local dev DB (port 5433, `TEST_DB_PASSWORD`) with seeded clinics `1111…` / `2222…`. No Testcontainers or WebApplicationFactory.
- **Migrations:** run from `Backend/`. Starting the API locally applies them; merging to master applies them in production.

The task prompts below and the `CLAUDE.md` context block include these corrections.

---

## Foundation

- [x] **1. Template definitions + validator (no database yet).** The two v1 templates exist in code, are served by the API, and content can be validated against them. _New: template model, `IClinicalNoteTemplateRegistry`, `InitialAssessmentV1`, `SoapNoteV1`, `ClinicalNoteContentValidator`, `ClinicalNoteTemplatesController`._

> **Prompt:**
> Implement task 1 from docs/clinical-notes/TASKS.md.
> - Application/ClinicalNotes/Templates: records for TemplateDefinition, Section, Field, FieldOption, TableColumn exactly as in the Design summary. Field types as a string constant set (text, textarea, number, scale, select, multiselect, checklist, date, table).
> - Define `initial_assessment` v1 and `soap_note` v1 with the sections and fields listed in the Design summary. Field keys are snake_case and qualified by section in validation errors (e.g. "subjective.chief_complaint"). Draft the Arabic labels and mark each with `// TODO(ar-review)`.
> - `IClinicalNoteTemplateRegistry` (singleton): GetLatest(key), Get(key, version), GetAllLatest(). On startup, assert that every definition has unique section/field keys, select fields have options, and table fields have columns. Throw on startup if not (fail fast).
> - `ClinicalNoteContentValidator`: `Validate(TemplateDefinition, JsonElement content, bool forSigning)` → field-keyed errors. Rules from the Design summary (unknown keys, types, options, ranges, lengths, table row limit). RequiredToSign is only enforced when forSigning is true. Also expose `ExtractPromoted(template, content)` → PainScore (int?).
> - API: `ClinicalNoteTemplatesController` (in Controllers/Admin, `[Authorize(Roles = "ClinicAdmin")]`) with GET /api/v1/admin/clinical-note-templates and GET /api/v1/admin/clinical-note-templates/{key}/versions/{version} (404 if unknown). Return DTOs, not the internal records (the codebase maps to DTOs).
> - Unit tests: registry self-check passes; validator accepts a valid full note; rejects unknown key, wrong type, out-of-range scale, select value not in options, over-long textarea, 51 table rows; missing required field passes as draft and fails when forSigning; PainScore extracted correctly.

_Done when:_ tests pass; Swagger shows both templates with English and Arabic labels.

---

- [ ] **2. Entities + migration.** ClinicalNote and ClinicalNoteAddendum exist in the database with tenancy, soft delete, concurrency and indexes. _New: two entities, two `IEntityTypeConfiguration`s, migration `AddClinicalNotes`. Depends on: 1._

> **Prompt:**
> Implement task 2 from docs/clinical-notes/TASKS.md.
> - Domain: `ClinicalNote` and `ClinicalNoteAddendum`, both inheriting ClinicScopedEntity, with the fields in the Design summary. Enums `ClinicalNoteType` (InitialAssessment, SoapNote) and `ClinicalNoteStatus` (Draft, Signed), stored as strings via HasConversion<string>().
> - Put the state rules on the entity, not only in the service: methods like `UpdateDraft(...)`, `Sign(therapistId, utcNow)`, `AddAddendum(...)` that throw a domain exception if the note isn't in the right status. Content is set as a raw JSON string; validation happens in the application layer.
> - EF config: Content as `jsonb`; VisitDate as `date`; Version as `uint` with `.IsRowVersion()` (Npgsql 9 maps it to xmin; no column is added); FKs to Patient, Therapist (author and SignedBy), Appointment with Restrict delete; indexes `(ClinicId, PatientId, VisitDate DESC)` and a filtered unique index on AppointmentId where it's not null and the row isn't soft-deleted. Max lengths: TemplateKey 50, addendum Text 4000.
> - Register DbSets; make sure the global query filters apply to both entities exactly as for other ClinicScopedEntity types.
> - Migration `AddClinicalNotes`: show me the command (from Backend/, with -p PhysioLink.Infrastructure -s PhysioLink.API); don't run it, and don't start the API before I've reviewed it (startup applies migrations).
> - Unit tests for the entity state rules (can't update a signed note, can't sign twice, can't add an addendum to a draft).

_Done when:_ the migration applies cleanly to your local database and pgAdmin shows both tables with the jsonb column and indexes.

---

## Core API

- [ ] **3. Draft CRUD API.** A clinic can create, read, list, autosave and delete draft notes, with tenancy and concurrency enforced. _New: `IClinicalNoteService`, `ClinicalNoteService`, DTOs, validators, `ClinicalNotesController`. Depends on: 2._

> **Prompt:**
> Implement task 3 from docs/clinical-notes/TASKS.md, following the patient attachments style (AdminPatientsController + PatientAttachmentService + DTOs), with the service in Infrastructure/Services and the controller in Controllers/Admin.
> - Endpoints: list, create, get, PUT (save draft), DELETE (drafts only), as in the API table. Not sign or addenda yet (task 4).
> - Create: verify the patient, therapist and (if given) appointment belong to the current clinic via normal filtered queries (null → 404). Check the appointment belongs to the same patient (400 otherwise). Pick the latest template version for the note type. Content starts as `{}`. Set ClinicId from ICurrentClinicService. If the appointment already has a non-deleted note → 409 with `noteId` in ProblemDetails extensions. Return 201 + Location.
> - PUT: validate content with ClinicalNoteContentValidator (forSigning: false), set PainScore from ExtractPromoted, set the original Version as the concurrency token, and catch DbUpdateConcurrencyException → 409. Return the new version. Signed note → 409.
> - Get: return the note, its TemplateKey/TemplateVersion, therapist names, addenda (empty for now), and version. List: paged, newest VisitDate first, AsNoTracking projections, no Content in list items.
> - FluentValidation on request DTOs (visitDate not in the future by more than 1 day, therapistId required, etc.).
> - Never log content. Log note id + clinic id only.
> - DB tests (service-level, against the local dev DB via TestDb, using the seeded clinics, deleting what they create): clinic B gets 404 for clinic A's note (get, put, delete) and can't create a note for clinic A's patient; stale version → 409; PUT on a signed note → 409 (sign it directly via the entity in the test arrange); duplicate note for one appointment → 409; delete draft → 204 and it disappears from the list.

_Done when:_ all tests pass; in Swagger you can create a draft, save content twice (second save with the old version → 409), and list it.

---

- [ ] **4. Sign, addenda, copy forward.** Notes can be signed and locked, corrected with addenda, and new notes can start from the previous one. _Modifies: service + controller from task 3. Depends on: 3._

> **Prompt:**
> Implement task 4 from docs/clinical-notes/TASKS.md.
> - POST /clinical-notes/{id}/sign `{ therapistId, version }`: verify the therapist belongs to the clinic; validate the stored content with forSigning: true → 400 with field-keyed missing/invalid fields; call entity.Sign(); concurrency via version → 409. Not a draft → 409.
> - POST /clinical-notes/{id}/addenda `{ therapistId, text }`: text required, max 4000; note must be signed (409 otherwise); 201.
> - Copy forward on create (`copyFromNoteId`): the source note must belong to the same clinic AND the same patient (404/400 otherwise). Copy only the fields marked CopyForward in the NEW note's template, and only where the source note's template has a field with the same key and type. Everything else starts empty. Add a helper endpoint GET /api/v1/admin/patients/{patientId}/clinical-notes/latest-signed?type= (204 if none) so the AdminPanel can decide whether to offer "Start from previous note".
> - DB tests (same setup as task 3): sign with a missing required field → 400 listing it; sign valid → 200, then PUT → 409, DELETE → 409; addendum on draft → 409, on signed → 201 and appears in GET; copy forward copies only CopyForward fields; copy from another patient's note → 400/404.

_Done when:_ tests pass; in Swagger a full note can go draft → signed → addendum, and a new SOAP note created with copyFromNoteId arrives with treatment details and plan pre-filled.

---

## Admin panel

- [ ] **5. Clinical notes card + create modal.** From a patient's page, the clinic sees all notes and can start a new assessment or SOAP note. _New: AdminPanel `ClinicalNoteController` (list/create actions), card partial, create modal + script, ApiClient methods. Depends on: 4._

> **Prompt:**
> Implement task 5 from docs/clinical-notes/TASKS.md.
> - ApiClient: methods for every clinical-notes and templates endpoint, through ExecuteRawWithRefreshAsync / ExecuteWithRefreshAsync, returning a small result type that keeps the status code and ProblemDetails body (needed for 400/409), using string types (no domain enums) in AdminPanel models.
> - Patient details page: add a "Clinical notes" card in the same style as the Assigned Exercises and Attachments cards (the page has no tabs). List columns: visit date (dd/MM/yyyy), type badge (assessment = primary #004AAD, SOAP = secondary #4CAF82), therapist, status pill (Draft/Signed), pain score, and an addenda count icon. Filter by type. Paged. Empty state with a short explanation and the two create buttons.
> - "New assessment" / "New SOAP note" buttons open a modal (IIFE + DOMContentLoaded + window.* pattern): therapist (Tom Select over the clinic's therapists), visit date (default today in Asia/Hebron), and a "Start from previous note" checkbox shown only if latest-signed returns a note (pre-checked for SOAP). On submit, call create and redirect to the editor (task 6; a placeholder page is fine for now). On a 409 duplicate, offer a link to the existing note.
> - Fetch the patient, therapists and latest-signed with Task.WhenAll.
> - New controller inherits BaseController. Arabic translations go in Resources/SharedResource.ar.resx (English text is the key); check the card and modal in Arabic (RTL).

_Done when:_ you can open a patient, see the card in both languages, create a draft from the modal, and see it in the list.

---

- [ ] **6. Template-driven editor + autosave.** Therapists fill notes in a form generated from the template, and nothing they type is ever lost. _New: editor view, one Razor partial per field type, `clinical-note-editor.js`, AJAX save/sign/delete actions in the AdminPanel controller. Depends on: 5._

> **Prompt:**
> Implement task 6 from docs/clinical-notes/TASKS.md.
> - Editor page GET /clinical-notes/{id}/edit (AdminPanel route; redirect to the read-only view from task 7 if the note is signed). Load the note and its exact template version (Task.WhenAll with the patient's latest signed note and assigned exercises for the side panel; the assignments come from the existing patient-by-id call's `exercises`).
> - Render sections as collapsible cards (S/O/A/P) and fields via one partial per type: _Field_text, _Field_textarea (auto-grow), _Field_number (with unit), _Field_scale (0–10 tap targets, min 40px, tappable again to clear), _Field_select, _Field_multiselect (chips), _Field_checklist, _Field_date, _Field_table (add/remove rows; columns rendered by type). Labels in the current UI culture (LabelEn/LabelAr). Free-text inputs use dir="auto". Required-to-sign fields show a subtle marker, not an error, while drafting.
> - clinical-note-editor.js (IIFE pattern): serialize the form to `{ fieldKey: value }` JSON (omit empty values; tables → arrays of row objects); track a dirty flag; autosave every 15 s when dirty, on field blur, and on visibilitychange/beforeunload (keepalive fetch). Send the current version; update it from each response. Status text in the header: "Saving…", "Saved · HH:mm", "Not saved, retrying" (retry with backoff on network errors, keep the dirty flag). On 409 conflict: show a banner, stop autosave, offer Reload. On 400: show the field-keyed errors next to the fields. Never overwrite or reformat what's in an input after a save.
> - AdminPanel AJAX actions (anti-forgery protected via a RequestVerificationToken header: add AddAntiforgery(o => o.HeaderName = "RequestVerificationToken"); JSON in/out) that proxy save / sign / delete to the API via ApiClient. Convert dates with DateTime.SpecifyKind(..., Utc) where needed per convention.
> - Header: patient name, note type, therapist (Tom Select, changes save with the draft), visit date. Footer: Save draft, Sign & lock (modal: therapist, attestation checkbox, shows missing required fields from a 400 and scrolls to them on click), Delete draft (confirm modal).
> - Side panel: last signed note summary (read-only, collapsible) and assigned exercises (names only). Collapses below the form on narrow screens.
> - Use physiolink.css and the brand tokens; keep it usable on a tablet (therapists may write at the treatment bed).

_Done when:_ you can fill a full assessment in Arabic and English, close the tab mid-typing and find everything saved on reopen, open the note in two tabs and get the conflict banner in the stale one, and sign a note (missing required fields are listed and clickable).

---

- [ ] **7. Signed view, addenda, print.** Signed notes are read-only, can receive addenda, and print as a clean report. _New: read-only view, addendum modal, print view + print CSS. Depends on: 6._

> **Prompt:**
> Implement task 7 from docs/clinical-notes/TASKS.md.
> - GET /clinical-notes/{id}: read-only render using the note's own template version (reuse the field partials in a display mode, or separate display partials). Hide empty fields. Show "Signed by {therapist} on dd/MM/yyyy HH:mm" (Asia/Hebron). Addenda listed in time order with author and timestamp. "Add addendum" modal (therapist + text, IIFE pattern). Draft notes link to the editor instead.
> - GET /clinical-notes/{id}/print: a separate minimal layout (no navbar/sidebar) with clinic name, address and phone (Clinic has no logo field; use the PhysioLink logo), patient details that exist on the Patient entity (name and phone; there is no DOB or file number), note type title, visit date, all non-empty fields grouped by section, addenda, and a footer "Therapist: ___   Signed: ___". Drafts get a diagonal "DRAFT" watermark. Print CSS: A4, sensible margins, avoid breaking a table row or field across pages, DM Sans, RTL when the UI culture is Arabic. A "Print" button calls window.print().
> - Add <meta name="robots" content="noindex"> to the print and view pages.
> - Arabic translations in Resources/SharedResource.ar.resx.

_Done when:_ printing an Arabic assessment to PDF from Chrome gives a clean RTL report with letterhead; an addendum appears on screen and in print; there is no way in the UI to edit a signed note.

---

## Optional, but useful for the pilot

- [ ] **8. Link notes to appointments.** Write a note straight from an appointment, and see which past appointments have no note. _Modifies: AdminPanel appointment pages, appointments list DTO (add `clinicalNoteId`, nullable). Depends on: 5._

> **Prompt:**
> Implement task 8 from docs/clinical-notes/TASKS.md.
> - API: add nullable `ClinicalNoteId` (and its status) and `TherapistId` (the list response only has TherapistName) to the appointment list/detail DTOs via a left join/projection. No N+1.
> - AdminPanel (there is no appointment details page: use the Index grid's appointment modal and the History list): on Confirmed or Completed appointments, show "Write note" (opens the create modal pre-filled with patient, therapist, visit date = appointment local date, appointmentId; note type defaults to InitialAssessment if the patient has no signed assessment, else SoapNote) or "View note" if one exists. Past Confirmed/Completed appointments without a note show a small "No note" badge.

_Done when:_ from an appointment you can create its note in two clicks, and the badge disappears once the note exists.

---

- [ ] **9. Pilot feedback button.** Therapists can tell you what to change in a form, right from the editor. _New: `TemplateFeedback` entity (ClinicScoped: TemplateKey, TemplateVersion, SectionKey?, Message, CreatedAtUtc), POST endpoint, small modal. Depends on: 6._

> **Prompt:**
> Implement task 9 from docs/clinical-notes/TASKS.md.
> - Domain/EF: TemplateFeedback as above, migration `AddTemplateFeedback` (show the command; don't run it). POST /api/v1/admin/clinical-note-templates/feedback, message required, max 2000.
> - AdminPanel: a "Suggest a change to this form" link at the bottom of each section card in the editor, opening a modal pre-filled with the template and section. Thank-you toast on submit.
> - A simple superadmin/dev-only list is NOT needed; I'll read the table in pgAdmin.

_Done when:_ feedback submitted from the editor appears as a row with the right template, version and section.

---

## Hardening

- [ ] **10. Review pass.** Check the whole feature for tenancy, data safety and lifecycle bugs.

> **Prompt:**
> Review all changes on branch feature/clinical-notes against docs/clinical-notes/TASKS.md. Check specifically:
> 1) every endpoint is [Authorize(Roles = "ClinicAdmin")]; no IgnoreQueryFilters anywhere in this feature, and every Patient/Therapist/Appointment/source-note id from a request is resolved through clinic-filtered queries;
> 2) note content, addendum text and field values never reach logs, exception messages or ProblemDetails;
> 3) no code path can modify or delete a signed note (API, service, entity, AdminPanel);
> 4) RequiredToSign is enforced only on sign, and content validation runs against the note's stored template version, not the latest;
> 5) concurrency: every draft save and sign uses the version token; DbUpdateConcurrencyException → 409;
> 6) every AdminPanel AJAX action has anti-forgery validation and goes through ExecuteWithRefreshAsync;
> 7) list endpoints are paginated and don't return Content;
> 8) no template version that has notes stored against it was edited in place (compare against the first commit of each template file);
> 9) Arabic labels still marked TODO(ar-review), listed for my physiotherapist partner.
> List findings ranked by severity, then fix the ones I approve.

_Done when:_ findings are fixed or consciously accepted; all tests pass; the ar-review list is sent to a physiotherapist partner.

---

## Questions to bring to pilot therapists (after task 7)

Use these when you sit with real therapists. Each answer usually becomes a template change (new version) rather than code.

1. Walk me through your last initial assessment. Which fields did you skip, and what did you write that had no place in the form?
2. Do you write notes during the session, right after, or at the end of the day? On a laptop, tablet or phone?
3. Which outcome measures do you actually use (ODI, NDI, LEFS, DASH, KOOS, others)? Would automatic scoring help?
4. Do you need a body chart (marking pain areas on a diagram)?
5. Do you write in Arabic, English, or a mix? Should printed reports be in one language?
6. Who reads these reports: the patient, a referring doctor, insurance? What does each of them need to see?
7. How often do you need a re-assessment or discharge summary, and how different is it from the initial assessment?
8. Is "Start from previous note" saving time, or does it make you copy things that weren't true today?
9. Is "sign & lock + addendum" acceptable, or do you need a short window to edit after signing?
10. Should patients see any of this in the app (e.g. their goals or a plain-language summary)?

---

## Later (not in this build)

- Re-assessment (progress report) and discharge summary templates.
- Goals as their own entity with status tracking across notes (met / partially met / not met).
- Outcome measure library with automatic scoring (ODI, NDI, LEFS, DASH) and score-over-time charts.
- Pain-over-time chart on the patient page (PainScore is already stored for this).
- Structured outcomes/events log for cross-clinic benchmarks. Field keys are stable so v1 data can be backfilled from the jsonb content.
- Body chart field type.
- Server-side PDF export (e.g. QuestPDF) and emailing reports to referring doctors.
- Per-therapist logins, roles, and a proper e-signature.
- Clinic-customisable templates (a template builder) once the v1 forms have settled.
- Voice dictation / AI-drafted SOAP notes from the therapist's spoken summary.
- A patient-facing summary in the Flutter app.
- An access log (who viewed which note) if clinics or regulations ask for it.
