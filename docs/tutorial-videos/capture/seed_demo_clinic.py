"""Create (or reset) the made-up clinic the tutorial videos are recorded against.

Local dev DB only: it reads the connection string from the API's launchSettings.json
and refuses any host but localhost. It never touches the seeded clinics (111..., 222...).

The clinic login, the owner's password and the therapists' PINs are generated once and
kept in demo-credentials.local.json next to this file (gitignored). The capture script
reads them from there, so they never have to be typed or shown anywhere.

Run from the repo root:
    python docs/tutorial-videos/capture/seed_demo_clinic.py

Safe to re-run: it resets the secrets to the ones in the credentials file, puts
Lina's PIN back to temporary (video 1 shows replacing it) and clears lockouts.
"""

import base64
import hashlib
import json
import os
import random
import secrets
import struct
import subprocess
import sys
import tempfile
import uuid
from datetime import date, datetime, time, timedelta, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
CREDENTIALS = HERE / "demo-credentials.local.json"
LAUNCH_SETTINGS = REPO / "Backend" / "PhysioLink.API" / "Properties" / "launchSettings.json"
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"

CLINIC_ID = "d1000000-0000-4000-8000-0000000000c1"
ADMIN_USER_ID = "d1000000-0000-4000-8000-0000000000b0"
OWNER_PROFILE_ID = "d1000000-0000-4000-8000-0000000000f0"

# Made-up people. Names are common in the region so the screens look real, and
# no row here describes anyone.
THERAPISTS = [
    # id suffix, first, last, speciality, PIN is temporary?
    ("a1", "Omar", "Khalil", "Sports physiotherapy", False),
    ("a2", "Lina", "Saleh", "Neurological physiotherapy", True),
    ("a3", "Yousef", "Darwish", "Orthopaedic physiotherapy", False),
]
PATIENTS = [
    # id suffix, first, last, therapist suffix, diagnosis
    ("01", "Sami", "Haddad", "a1", "Right ACL reconstruction, week 6"),
    ("02", "Maya", "Nassar", "a1", "Lateral ankle sprain"),
    ("03", "Karim", "Azar", "a1", "Patellar tendinopathy"),
    ("04", "Dana", "Mansour", "a1", "Rotator cuff strain"),
    ("05", "Huda", "Barakat", "a2", "Post-stroke left hemiparesis"),
    ("06", "Tariq", "Odeh", "a2", "Parkinson's, balance training"),
    ("07", "Rami", "Shahin", "a3", "Total knee replacement, left"),
    ("08", "Nour", "Qassis", "a3", "Lumbar disc herniation L4-L5"),
    ("09", "Faris", "Hanna", "a3", "Frozen shoulder"),
]


# Video 0 follows one patient: Maya Nassar (Omar's, ankle sprain). She signs in to the app,
# has three ankle exercises with three weeks of logged effort, and a draft note to sign.
# The fourth exercise is assigned on camera, so it is not seeded.
MAYA = "02"
MAYA_EXERCISES = [
    # exercise id (local catalogue), assigned sets, reps
    ("1f194c96-62ab-5eae-b9c0-dd83b26d58bf", 3, 10),  # Wall Squat with Single Leg Lift (the opening shot)
    ("775a5f7d-7a1d-5bfc-a902-7a6159aadc0a", 3, 12),  # Supine Ankle Inversion AROM
    ("8967e70e-e5d5-5f0e-b4ee-2357f4175e27", 3, 10),  # Active Dorsiflexion Self Mobilization
]
# Average effort (1-10) by week, oldest first, ending with this week: it gets easier.
EFFORT_BY_WEEK = [8, 8, 7, 5]
CLINIC_UTC_OFFSET = timedelta(hours=2)  # Asia/Hebron in winter; the video is shot in December


def demo_id(kind: str, n: int) -> str:
    """Stable ids for generated rows, so a re-run replaces them."""
    return str(uuid.uuid5(uuid.UUID(CLINIC_ID), f"{kind}-{n}"))


def clinic_today() -> date:
    return (datetime.now(timezone.utc) + CLINIC_UTC_OFFSET).date()


def utc_at(day: date, hour: int, minute: int = 0) -> str:
    local = datetime.combine(day, time(hour, minute))
    return (local - CLINIC_UTC_OFFSET).strftime("%Y-%m-%d %H:%M:%S+00")


def build_video0_sql(creds: dict) -> str:
    maya_patient = f"d1000000-0000-4000-8000-0000000003{MAYA}"
    maya_user = f"d1000000-0000-4000-8000-0000000002{MAYA}"
    omar = "d1000000-0000-4000-8000-0000000000a1"
    omar_profile = "d1000000-0000-4000-8000-0000000001a1"
    today = clinic_today()
    monday = today - timedelta(days=today.weekday())
    first_monday = monday - timedelta(weeks=len(EFFORT_BY_WEEK) - 1)
    rng = random.Random(7)  # same history on every run
    sql = [f"""
-- Video 0: reset Maya's plan, history, bookings and notes, and the clinic's slots.
UPDATE "Users" SET "PasswordHash" = {q(identity_v3_hash(creds["patientPassword"]))},
       "MustChangePassword" = false, "RefreshToken" = NULL, "RefreshTokenExpiry" = NULL, "UpdatedAt" = now()
 WHERE "ApplicationUserId" = {q(maya_user)};
DELETE FROM "ExerciseCompletions" WHERE "PatientId" = {q(maya_patient)};
DELETE FROM "ExerciseAssignments" WHERE "PatientId" = {q(maya_patient)};
DELETE FROM "ClinicalNoteAddenda" WHERE "ClinicId" = {q(CLINIC_ID)};
DELETE FROM "ClinicalNotes" WHERE "ClinicId" = {q(CLINIC_ID)};
DELETE FROM "Appointments" WHERE "ClinicId" = {q(CLINIC_ID)};
DELETE FROM "AppointmentSlots" WHERE "ClinicId" = {q(CLINIC_ID)};
"""]
    for n, (exercise_id, sets, reps) in enumerate(MAYA_EXERCISES):
        assignment = demo_id("assignment", n)
        sql.append(f"""
INSERT INTO "ExerciseAssignments" ("ExerciseAssignmentId","PatientId","ExerciseId","Sets","Reps","DurationMinutes",
        "AssignedAt","CreatedAt","UpdatedAt","IsDeleted","FrequencyPerWeek","Status","TherapistName","CreatedByProfileId")
VALUES ({q(assignment)}, {q(maya_patient)}, {q(exercise_id)}, {sets}, {reps}, 10,
        {q(utc_at(first_monday, 10))}, {q(utc_at(first_monday, 10))}, now(), false, 7, 0, 'Omar Khalil', {q(omar_profile)});""")
        day, k = first_monday, 0
        while day < today:  # today is left open: the patient logs it on camera
            week = (day - first_monday).days // 7
            if rng.random() < 0.85:
                rating = max(1, min(10, EFFORT_BY_WEEK[week] + rng.choice([-1, 0, 0, 1])))
                sql.append(f"""
INSERT INTO "ExerciseCompletions" ("ExerciseCompletionId","ExerciseAssignmentId","PatientId","Day","Rating","CompletedAt")
VALUES ({q(demo_id(f"completion-{n}", k))}, {q(assignment)}, {q(maya_patient)}, {q(day.isoformat())}, {rating},
        {q(utc_at(day, 18, rng.randint(0, 50)))});""")
            day += timedelta(days=1)
            k += 1

    # Omar's week: some visits already booked, and open slots for Maya to book on camera.
    booked = [  # day offset from today, hour, patient suffix
        (0, 10, "01"), (0, 12, "03"), (1, 9, "04"), (1, 13, "01"), (2, 11, "03"), (2, 15, "04"),
    ]
    # Tomorrow's 10:00, 11:00 and 15:00 are not seeded: Omar opens them on camera (v00-schedule).
    open_slots = [(2, 9), (2, 10), (2, 16)]
    n = 0
    for offset, hour, patient in booked:
        slot, appointment = demo_id("slot", n), demo_id("appointment", n)
        day = today + timedelta(days=offset)
        sql.append(f"""
INSERT INTO "AppointmentSlots" ("Id","TherapistId","ScheduledAt","Status","CreatedAt","UpdatedAt","IsDeleted","ClinicId")
VALUES ({q(slot)}, {q(omar)}, {q(utc_at(day, hour))}, 2, now(), now(), false, {q(CLINIC_ID)});
INSERT INTO "Appointments" ("AppointmentId","Title","PatientId","AppointmentTime","Status","CreatedAt","UpdatedAt",
        "IsDeleted","ClinicId","TherapistName","AppointmentSlotId","TherapistId","DecidedAtUtc","DecidedByProfileId")
VALUES ({q(appointment)}, 'Appointment Request', 'd1000000-0000-4000-8000-0000000003{patient}', {q(utc_at(day, hour))},
        1, now() - interval '2 days', now(), false, {q(CLINIC_ID)}, 'Omar Khalil', {q(slot)}, {q(omar)},
        now() - interval '1 day', {q(omar_profile)});""")
        n += 1
    for offset, hour in open_slots:
        sql.append(f"""
INSERT INTO "AppointmentSlots" ("Id","TherapistId","ScheduledAt","Status","CreatedAt","UpdatedAt","IsDeleted","ClinicId")
VALUES ({q(demo_id("slot", n))}, {q(omar)}, {q(utc_at(today + timedelta(days=offset), hour))}, 0, now(), now(), false, {q(CLINIC_ID)});""")
        n += 1

    # Today's SOAP note for Maya, a blank draft: the therapist fills in every tab on camera
    # (v00-note) and signs it.
    content = {}
    sql.append(f"""
INSERT INTO "ClinicalNotes" ("ClinicalNoteId","PatientId","TherapistId","AppointmentId","NoteType","TemplateKey",
        "TemplateVersion","VisitDate","Status","Content","PainScore","CreatedAt","UpdatedAt","IsDeleted","ClinicId",
        "TherapistName","CreatedByProfileId","UpdatedByProfileId")
VALUES ({q(demo_id("note", 0))}, {q(maya_patient)}, {q(omar)}, NULL, 'SoapNote', 'soap_note', 3,
        {q(today.isoformat())}, 'Draft', {q(json.dumps(content))}::jsonb, NULL, now(), now(), false, {q(CLINIC_ID)},
        'Omar Khalil', {q(omar_profile)}, {q(omar_profile)});
""")
    return "\n".join(sql)


def identity_v3_hash(secret: str) -> str:
    # Same format as Backend/Scripts/hash_password.py (ASP.NET Identity v3).
    salt = os.urandom(16)
    subkey = hashlib.pbkdf2_hmac("sha512", secret.encode("utf-8"), salt, 100_000, 32)
    header = b"\x01" + struct.pack(">III", 2, 100_000, 16)
    return base64.b64encode(header + salt + subkey).decode("ascii")


def new_password() -> str:
    letters = "abcdefghjkmnpqrstuvwxyz23456789"
    text = "".join(secrets.choice(letters) for _ in range(14))
    return f"{text[:5]}-{text[5:10]}-{text[10:]}"


def new_pin() -> str:
    return "".join(secrets.choice("0123456789") for _ in range(6))


def load_credentials() -> dict:
    if CREDENTIALS.exists():
        creds = json.loads(CREDENTIALS.read_text(encoding="utf-8"))
        if "patientPassword" not in creds:  # added for video 0
            creds["appUrl"] = "http://localhost:5300"
            creds["patientUsername"] = "demo.maya.nassar"
            creds["patientPassword"] = new_password()
            CREDENTIALS.write_text(json.dumps(creds, indent=2), encoding="utf-8")
        return creds
    creds = {
        "panelUrl": "http://localhost:5001",
        "clinicEmail": "front-desk@demo-clinic.test",
        "clinicPassword": new_password(),
        "ownerName": "Rania Haddad",
        "ownerPassword": new_password(),
        # The owner's own password after replacing a temporary one; unused for now.
        "therapists": {
            f"{first} {last}": {"pin": new_pin(), "newPin": new_pin()}
            for _, first, last, _, _ in THERAPISTS
        },
        "appUrl": "http://localhost:5300",
        "patientUsername": "demo.maya.nassar",
        "patientPassword": new_password(),
    }
    CREDENTIALS.write_text(json.dumps(creds, indent=2), encoding="utf-8")
    return creds


def connection() -> dict:
    settings = json.loads(LAUNCH_SETTINGS.read_text(encoding="utf-8-sig"))
    cs = settings["profiles"]["http"]["environmentVariables"]["CONNECTION_STRING"]
    parts = {}
    for pair in cs.split(";"):
        if "=" in pair:
            key, value = pair.split("=", 1)
            parts[key.strip().lower()] = value
    if parts.get("host") not in ("localhost", "127.0.0.1"):
        sys.exit("Refusing: the connection string is not for localhost.")
    return parts


def q(text: str) -> str:
    return "'" + text.replace("'", "''") + "'"


def build_sql(creds: dict) -> str:
    sql = ["BEGIN;"]
    sql.append(f"""
INSERT INTO "Clinics" ("ClinicId","Name","Address","Email","PhoneNumber","OpenHour","CloseHour",
                       "IsActive","IsDeleted","CreatedAt","UpdatedAt")
VALUES ({q(CLINIC_ID)}, 'PhysioLink Demo Clinic', 'Demo address, not a real clinic',
        'hello@demo-clinic.test', '+970 2 000 0000', 8, 18, true, false, now(), now())
ON CONFLICT ("ClinicId") DO UPDATE SET "Name" = EXCLUDED."Name", "IsActive" = true,
        "IsDeleted" = false, "OpenHour" = 8, "CloseHour" = 18, "UpdatedAt" = now();

INSERT INTO "Users" ("ApplicationUserId","ClinicId","FirstName","LastName","Email","Username",
                     "PasswordHash","Role","MustChangePassword","IsDeleted","CreatedAt","UpdatedAt")
VALUES ({q(ADMIN_USER_ID)}, {q(CLINIC_ID)}, 'Front', 'Desk', {q(creds["clinicEmail"])}, NULL,
        {q(identity_v3_hash(creds["clinicPassword"]))}, 'ClinicAdmin', false, false, now(), now())
ON CONFLICT ("ApplicationUserId") DO UPDATE SET "PasswordHash" = EXCLUDED."PasswordHash",
        "Email" = EXCLUDED."Email", "IsDeleted" = false, "RefreshToken" = NULL,
        "RefreshTokenExpiry" = NULL, "UpdatedAt" = now();

INSERT INTO "ClinicProfiles" ("ClinicProfileId","ClinicId","DisplayName","Role","TherapistId","SecretHash",
        "MustChangeSecret","FailedAttempts","LockedUntilUtc","SecretVersion","IsActive","IsDeleted",
        "CreatedAt","UpdatedAt")
VALUES ({q(OWNER_PROFILE_ID)}, {q(CLINIC_ID)}, {q(creds["ownerName"])}, 'Owner', NULL,
        {q(identity_v3_hash(creds["ownerPassword"]))}, false, 0, NULL, 1, true, false, now(), now())
ON CONFLICT ("ClinicProfileId") DO UPDATE SET "SecretHash" = EXCLUDED."SecretHash",
        "MustChangeSecret" = false, "FailedAttempts" = 0, "LockedUntilUtc" = NULL,
        "SecretVersion" = "ClinicProfiles"."SecretVersion" + 1, "IsActive" = true, "UpdatedAt" = now();
""")
    for suffix, first, last, speciality, temporary in THERAPISTS:
        therapist_id = f"d1000000-0000-4000-8000-0000000000{suffix}"
        profile_id = f"d1000000-0000-4000-8000-0000000001{suffix}"
        name = f"{first} {last}"
        pin = creds["therapists"][name]["pin"]
        email = f"{first.lower()}.{last.lower()}@demo-clinic.test"
        sql.append(f"""
INSERT INTO "Therapists" ("TherapistId","ClinicId","FirstName","LastName","Email","PhoneNumber","Speciality",
                          "IsActive","IsDeleted","CreatedAt","UpdatedAt")
VALUES ({q(therapist_id)}, {q(CLINIC_ID)}, {q(first)}, {q(last)}, {q(email)}, '+970 59 000 00{suffix[-1]}0',
        {q(speciality)}, true, false, now(), now())
ON CONFLICT ("TherapistId") DO UPDATE SET "IsActive" = true, "IsDeleted" = false, "UpdatedAt" = now();

INSERT INTO "ClinicProfiles" ("ClinicProfileId","ClinicId","DisplayName","Role","TherapistId","SecretHash",
        "MustChangeSecret","FailedAttempts","LockedUntilUtc","SecretVersion","IsActive","IsDeleted",
        "CreatedAt","UpdatedAt")
VALUES ({q(profile_id)}, {q(CLINIC_ID)}, {q(name)}, 'Therapist', {q(therapist_id)},
        {q(identity_v3_hash(pin))}, {str(temporary).lower()}, 0, NULL, 1, true, false, now(), now())
ON CONFLICT ("ClinicProfileId") DO UPDATE SET "SecretHash" = EXCLUDED."SecretHash",
        "MustChangeSecret" = EXCLUDED."MustChangeSecret", "FailedAttempts" = 0, "LockedUntilUtc" = NULL,
        "SecretVersion" = "ClinicProfiles"."SecretVersion" + 1, "IsActive" = true, "UpdatedAt" = now();
""")
    for suffix, first, last, therapist_suffix, diagnosis in PATIENTS:
        user_id = f"d1000000-0000-4000-8000-0000000002{suffix}"
        patient_id = f"d1000000-0000-4000-8000-0000000003{suffix}"
        therapist_id = f"d1000000-0000-4000-8000-0000000000{therapist_suffix}"
        username = f"demo.{first.lower()}.{last.lower()}"
        # Only Maya signs in (video 0 sets her password below); an unguessable password keeps
        # the other rows inert.
        unusable = identity_v3_hash(secrets.token_urlsafe(24))
        sql.append(f"""
INSERT INTO "Users" ("ApplicationUserId","ClinicId","FirstName","LastName","Email","Username",
                     "PasswordHash","Role","MustChangePassword","IsDeleted","CreatedAt","UpdatedAt")
VALUES ({q(user_id)}, {q(CLINIC_ID)}, {q(first)}, {q(last)}, NULL, {q(username)},
        {q(unusable)}, 'Patient', true, false, now(), now())
ON CONFLICT ("ApplicationUserId") DO UPDATE SET "IsDeleted" = false, "UpdatedAt" = now();

INSERT INTO "Patients" ("PatientId","ApplicationUserId","ClinicId","TherapistId","FirstName","LastName",
        "Username","Email","PhoneNumber","Diagnosis","IsActive","IsDeleted","ReminderEnabled","ReminderTime",
        "CreatedAt","UpdatedAt")
VALUES ({q(patient_id)}, {q(user_id)}, {q(CLINIC_ID)}, {q(therapist_id)}, {q(first)}, {q(last)},
        {q(username)}, NULL, '+970 59 100 00{suffix}', {q(diagnosis)}, true, false, false, '18:00', now(), now())
ON CONFLICT ("PatientId") DO UPDATE SET "TherapistId" = EXCLUDED."TherapistId", "IsActive" = true,
        "IsDeleted" = false, "UpdatedAt" = now();
""")
    sql.append(build_video0_sql(creds))
    sql.append("COMMIT;")
    sql.append(f"""
SELECT (SELECT count(*) FROM "ClinicProfiles" WHERE "ClinicId" = {q(CLINIC_ID)}) AS profiles,
       (SELECT count(*) FROM "Therapists" WHERE "ClinicId" = {q(CLINIC_ID)} AND NOT "IsDeleted") AS therapists,
       (SELECT count(*) FROM "Patients" WHERE "ClinicId" = {q(CLINIC_ID)} AND NOT "IsDeleted") AS patients,
       (SELECT count(*) FROM "ExerciseCompletions" WHERE "PatientId" = 'd1000000-0000-4000-8000-0000000003{MAYA}') AS maya_logs,
       (SELECT count(*) FROM "AppointmentSlots" WHERE "ClinicId" = {q(CLINIC_ID)} AND "Status" = 0) AS open_slots,
       (SELECT count(*) FROM "ClinicalNotes" WHERE "ClinicId" = {q(CLINIC_ID)}) AS notes;
""")
    return "\n".join(sql)


def main() -> None:
    creds = load_credentials()
    conn = connection()
    with tempfile.NamedTemporaryFile("w", suffix=".sql", delete=False, encoding="utf-8") as f:
        f.write(build_sql(creds))
        path = f.name
    try:
        env = dict(os.environ, PGPASSWORD=conn["password"], PGCLIENTENCODING="UTF8")
        result = subprocess.run(
            [PSQL, "-h", conn["host"], "-p", conn.get("port", "5432"), "-U", conn["username"],
             "-d", conn["database"], "-v", "ON_ERROR_STOP=1", "-q", "-f", path],
            env=env,
        )
    finally:
        os.remove(path)
    if result.returncode != 0:
        sys.exit(result.returncode)
    print(f"Demo clinic ready. Sign-in details are in {CREDENTIALS.name}.")


if __name__ == "__main__":
    main()
