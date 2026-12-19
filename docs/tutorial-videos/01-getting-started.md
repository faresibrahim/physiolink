# Video 1: Getting started

**Audience:** everyone on staff, the owner included. **Length:** about 2:00 (roughly 250 words at a calm pace).
**Viewer can afterwards:** sign in, open their own profile, and lock or switch it on a shared computer.

Screen text and button names below are copied from the panel's views (`Auth/Login`, `ProfilePicker`,
`Shared/_IdleLock`, `Settings`). **Check each one against the running panel before recording.**

## Before recording

- Demo clinic with one owner and two therapists. Therapist A has a handful of patients, Therapist B
  has others, so the "only your own patients" point is visible.
- Therapist B's PIN is a temporary one (so the forced "Choose a new PIN" screen appears). The other
  therapist has a PIN they already chose.
- Set `Session:IdleLockMinutes` to 1 for the recording, so the "Still there?" box appears without a ten-minute wait.
- Browser at 1920x1080, page zoom 125%, no bookmarks bar, no extensions showing.
- Use only the demo clinic's email, password and PINs, so nothing real appears on screen.

## Script

| Time | On screen | Narration | Added by EffectCraft |
| --- | --- | --- | --- |
| 0:00 | Cut straight to the profile screen "Who's using PhysioLink?" with the tiles, cursor already moving to one. | One login for the whole clinic. One PIN for you. Here is how signing in works. | Screen blurs back, title "Getting started" (overline "PhysioLink tutorial 1") rises in on the last sentence, 2 s. No logo animation. |
| 0:08 | Login page. Email typed, password typed (dots), click **Sign in**. | First, the clinic login. It is the same for everyone, so on its own it opens nothing. | Step chip "1  Clinic sign-in". Zoom to the form. Callout on the email field: "Same login for all staff". Click ring on **Sign in**. |
| 0:19 | The **Who's using PhysioLink?** screen. Cursor hovers across the tiles. | Next you see who works here. Pick your own tile. | Step chip "2  Choose your profile". Zoom to the tiles, then spotlight Therapist A's tile before the click. |
| 0:26 | Click Therapist A's tile. PIN pad opens, "Enter your 6-digit PIN". Six digits tapped on the pad. | Then your six-digit PIN. You type it on the pad, so your browser never offers to save it. | Zoom to the pad. The last digit waits for the line to finish. |
| 0:36 | Land on **Appointments** (a therapist's first page), then open **Patients**. List shows only Therapist A's patients. | And that is you in. A therapist sees only their own patients. | Zoom back out to the window. Chip "Your patients only". Spotlight on the patient rows, callout on the count: "Omar's 4 of the clinic's 9". |
| 0:55 | Switch profile, pick Therapist B (temporary PIN). The page says **Choose a new PIN**. Pick a new one, confirm. | If the owner gave you a temporary PIN, you replace it first. Nothing else opens until you do. | Step label: "3  First time? Replace your PIN". |
| 1:12 | Back to the profile screen. Click **Management** at the bottom. Password box, sign in as owner. Owner dashboard. | The owner opens Management instead, with a password. The owner sees every patient in the clinic. | Step label: "The owner uses a password". |
| 1:28 | On the profile screen, tick **Keep me signed in on this device** once, then untick it. Show the checkbox only. | On your own computer you can keep the profile open. On a shared one, leave this unticked. | Zoom to the checkbox. Label: "Shared computer: leave unticked". |
| 1:38 | Wait idle. The **Still there?** box appears with the 30 second countdown. Let it run to the profile screen. | Leave a shared computer for a few minutes and it asks if you are still there. If you are not, it locks. | Speed the idle wait up, keep the countdown at real speed. |
| 1:50 | Open the menu, click **Switch profile**. Then **Settings > Language**, choose Arabic. The layout flips right to left. | To hand the computer over, choose Switch profile. The panel also works in Arabic, from Settings. | Step label: "Switch profile" then "Settings > Language". |
| 2:02 | Recap on a plain background: three lines. | Clinic login. Your profile. Your PIN. | Recap: "Clinic login  /  Your profile  /  Your PIN". |
| 2:08 | End card. | Next: setting up your clinic. | "Next: Set up the clinic". |

(Times are a target. The finished cut will land between 2:00 and 2:15; trim the idle wait first.)

## Full narration, read straight through

One login for the whole clinic. One PIN for you. Here is how signing in works.

First, the clinic login. It is the same for everyone, so on its own it opens nothing.

Next you see who works here. Pick your own tile. Then your six-digit PIN. You type it on the pad, so your browser never offers to save it.

And that is you in. A therapist sees only their own patients.

If the owner gave you a temporary PIN, you replace it first. Nothing else opens until you do.

The owner opens Management instead, with a password. The owner sees every patient in the clinic.

On your own computer you can keep the profile open. On a shared one, leave this unticked. Leave a shared computer for a few minutes and it asks if you are still there. If you are not, it locks.

To hand the computer over, choose Switch profile. The panel also works in Arabic, from Settings.

Clinic login. Your profile. Your PIN. Next: setting up your clinic.

## Facts this script relies on

Seen running in the pilot capture (2026-12-16): the sign-in page wording, the profile tiles,
the PIN pad unlocking on the sixth digit, a therapist landing on Appointments, and a therapist's
patient list showing only their own patients. Still from the code only: the rest below.
- Clinic sign-in is email and password; it opens only the profile screen.
- Therapists use a 6-digit PIN pad (no input field); the owner uses a password through **Management**.
- A temporary PIN or password must be replaced before anything else opens (`ChangeSecret`).
- A therapist sees only patients assigned to them; the owner sees all.
- **Keep me signed in on this device** exists on the PIN pad; without it, the idle box ("Still there?",
  30 s countdown) shows after `Session:IdleLockMinutes` (default 10) and then returns to the profile screen.
- **Switch profile** is in the layout menu. Language is under Settings; the owner's tabs are
  Clinic, My profile, Security, Language, and a therapist's are My profile, My PIN, Language.

Open question for the first recording pass: the idle box only shows when "Keep me signed in" is
unticked, so the PIN-pad step at 0:30 must leave it unticked.
