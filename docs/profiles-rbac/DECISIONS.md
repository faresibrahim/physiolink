# Admin Panel Role-Based Access — Decisions (Dec 2026)

Outcome of a design grilling session. Goal: therapists see only their own data; the owner/manager sees everything.
Build tasks: `docs/profiles-rbac/TASKS.md`.
Checked against the code on 2026-12-13; what changed is listed under "Changes after the code check".

Naming: everything in this feature (code, routes, headers, env vars, UI text) uses the PhysioLink name only.
Exception: the public privacy and support pages (`PhysioLink.API/wwwroot`) name the legal owner. Leave them as they are.

## Access model
- **Shared clinic login stays** (clinic email + password). All staff know it. It is NOT a security boundary.
- **Clinic sessions are per device.** Signing in on a second device must not sign the first one out (today it does: the account holds a single refresh token).
- After clinic login → **profile picker** (Netflix/Square-POS style).
  - **Therapist tiles** on the main picker → unlocked with a **6-digit PIN**.
  - **"Management" button** → owner/manager profile(s) → unlocked with **their own password** (min 8 chars, not a PIN). Therapists never see or type near it.
- Pattern precedent: Square POS (business credentials on shared device + personal passcode per team member with role permissions).

## Roles
- `Owner` and `Therapist` only, for now. Stored as enum/string (not a bool) so `Staff` / `Accountant` can be added later.
- **When the finance module ships, add a `Staff` role** — otherwise secretaries will be given Owner profiles and see finances.
- An owner who also treats patients gets two profiles: Owner (Management) + Therapist (tile).
- **Clinical notes: the Owner profile reads, it never writes or signs.** Notes are written by the patient's assigned therapist.
- **Therapists can create patients**, who are assigned to them automatically. They can edit their patients' details but not change the assigned therapist or delete a patient.
- **Therapists manage their own schedule** (open and close slots) from a "My schedule" link.
- The dashboard is for the Owner. Therapists land on Appointments.

## Enforcement — API, not MVC
- `POST /auth/login` (clinic creds) → **clinic session token**: can only list profiles and unlock one.
- `unlock` verifies PIN/password hash server-side → **profile access JWT** with claims `ClinicId` (exact name: the clinic filter reads it case-sensitively), `profileId`, `role`, `therapistId` (therapists), `secretVersion`.
- Every existing endpoint requires the profile JWT. An integration test enumerates all endpoints and asserts the clinic session token is rejected everywhere except the picker endpoints.
- Patient tokens and the patient app's login/refresh stay exactly as they are.
- EF Core global query filters add therapist scoping for the Therapist role, on top of the existing clinic filter.
- Owner-only endpoints use `[Authorize(Roles = "Owner")]` — hiding UI is not enough.
- "Switch profile" discards the profile token and returns to the picker; clinic token remains.
- Access JWT 15 min; refresh checks the profile is active, not locked, and `SecretVersion` unchanged. Resetting/changing a secret or deactivating a profile bumps `SecretVersion`, revoking sessions.

## Patient ownership (already implemented)
- The assigned therapist is `Patient.TherapistId`. It is nullable: a patient with no therapist is visible to the Owner only.
- Strict ownership: a therapist sees only assigned patients.
- Manager sees all; manager reassigns (e.g. vacation cover) through the patient edit form. There is no separate endpoint or history yet.
- Patients can only request appointments with their assigned therapist (mobile app).
- **Records follow the patient**: on reassignment, the new therapist sees full history (appointments, exercises, SOAP notes, each showing its author); the old therapist loses access. So patient data, appointments included, is scoped by the **patient's** assigned therapist, not by the therapist stored on the record. Only slots are scoped by slot owner.
- **Booked appointments stay as booked on reassignment** (same therapist's slot). The new therapist sees them; the Owner gets a warning listing the upcoming ones so they can be rebooked.
- **Draft notes move with the patient**: the new therapist takes over the old therapist's drafts and adds addenda to signed notes. Signed notes keep their original author.
- Exercise library stays visible to all profiles.

## Security & lifecycle
- **Lockout** after 5 wrong attempts. Therapist: locked until the owner unlocks/resets. Owner: locked 15 minutes (time-based, so a therapist can't deliberately lock the owner out).
- **Settings → Security tab (Owner only)**: change clinic login password; change own management password; per-therapist Reset PIN + Unlock.
- **Therapist Settings**: change own PIN (requires current PIN).
- Initial therapist PIN set by the clinic; **forced change on first unlock and after every reset**, so the manager doesn't know therapists' PINs. (Applied as default — can be relaxed.)
- **Owner forgot management password** → contacts PhysioLink support; identity verified by phone; reset via a PhysioLink internal support endpoint (`PhysioLinkSupportController`, protected by `PHYSIOLINK_SUPPORT_KEY`). Recovery email later.
- **On leave is not the same as left.** The existing Active switch (`Therapist.IsActive`) means vacation or leave: no new bookings, but the profile still works and patients stay assigned. Removing a therapist who left is the existing Deactivate action (a soft delete).
- Removing a therapist also deactivates their profile. Profiles are **never hard-deleted** (keeps authorship on notes). A therapist can't be removed while they still have assigned patients.
- Deleting a patient or removing a therapist asks for the **management password**, not the clinic password that all staff know.
- Never allow deactivating the last Owner profile in a clinic.
- After removing a therapist, prompt the owner to change the clinic login password.

## Sessions & devices
- Optional **"Keep me signed in (personal device only)"** for both roles → 30-day refresh token on that browser.
- Without it: **auto-lock after ~10 min inactivity** → back to picker, with a warning and draft preservation; server-side sliding expiry as backstop.
- Browser password saving disabled on the Management password field.

## Rollout
- **Two releases.** First tasks 1-2 (profiles and the support endpoint; nothing changes for staff) and create the Owner profiles. Then tasks 3-7 together: therapists can't unlock until the owner can set PINs, which is task 7.
- Merging to `master` deploys to production and applies migrations.
- Existing clinics: the PhysioLink team creates each clinic's Owner profile via the support endpoint with a temporary password (given by phone). The owner then sets therapist PINs in Security. Existing therapists show "PIN not set — ask your manager" until then.

## Audit
- `CreatedByProfileId` / `UpdatedByProfileId` on SOAP notes and exercise assignments; `DecidedByProfileId` on appointment approve/decline; a small history table records each reassignment and who made it.

## Unchanged
- Patient (Flutter) app auth unchanged.

## Changes after the code check (2026-12-13)
Corrected because the code differs from what the first draft assumed:
- WhatsApp `/r/{token}` approval page: removed. It doesn't exist in the code. If it is built later, it stays anonymous and token-based.
- Clinic sessions are per device (was: keep the current refresh behaviour).
- Release plan: 1-2, then 3-7 (was: deployable after task 5).
- Leave and removal are separate (was: one "deactivate").
- Appointments are scoped through the patient (was: the appointment's therapist).
- Draft notes move with the patient (today they stay locked to the old author while that therapist is active).

Defaults chosen from how the panel works today; change them here if they're wrong:
- Therapists create patients and manage their own schedule.
- Therapists land on Appointments, with no dashboard.
- The Owner only reads clinical notes.
- Booked appointments stay put on reassignment, with a warning.
