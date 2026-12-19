# Video 0: PhysioLink in 60 seconds

**Audience:** a clinic owner or therapist who has never seen PhysioLink: on the website, in a WhatsApp
forward, on social. **Length:** 60 s, about 140 words.
**Viewer comes away knowing:** the patient does their exercises at home on their phone, the therapist
sees it, and the clinic runs its bookings and notes in the same place.

This is the series' only pitch, so it breaks the tutorial format on purpose: no step labels, no
recap, and it ends on what to do next instead of the next video. It still follows the rest of the
README's rules (one accent colour, no voice-over or subtitles, no logo sting, no stock music with
drops). With no words spoken or subtitled, the callouts and the title carry the message, so each
one below is written to stand on its own.

## The idea

Physiotherapy mostly happens between visits, and that is the part a clinic cannot see. The video is
built on that one loop, told twice as fast each time round:

**therapist sends a plan → patient does it on their phone → therapist sees how it went.**

Everything else (bookings, notes, Arabic) is shown as "and the rest of the clinic is here too", in
the last 15 seconds. A stranger remembers one idea, so the first 30 seconds only sell the loop.

## Shots: phone and panel side by side

The patient app and the panel appear together as two windows on the brand background: a phone frame
on the right, the panel window on the left. Moving between them is the story (the plan leaves the
panel and lands on the phone), so the camera pans between the two rather than cutting.

## Script

| Time | On screen | Narration | Added by EffectCraft |
| --- | --- | --- | --- |
| 0:00 | Phone only, full height: an exercise video playing in the app, the patient taps it done and picks how hard it felt. | Your patients' home exercises, on their phone. | Cold open, no title yet. Ring on the tap. Label: "Home exercises, on the patient's phone". |
| 0:04 | Pull back: the phone slides right, the panel window comes in on the left, showing this patient's **Progress** with today's completion appearing. | And you see every one they do. | Title "PhysioLink" with overline "For physiotherapy clinics" rises in, 2 s. |
| 0:09 | Panel: **Exercises** library, scroll the video cards, filter, pick three for the patient, set sets and reps, assign. | Pick exercises from a library of videos and send a plan in a minute. | Zoom to the cards. Callout on the library count: "200+ exercise videos". |
| 0:19 | Phone: the patient's day, the three new exercises listed. Open one: the video plays, tick done, rate the effort. | Your patient gets it on their phone, with a video for every exercise. They tick each one off and say how hard it felt. | Pan from panel to phone as the plan "arrives". Label: "A video for every exercise". Spotlight the effort rating, callout: "How hard did it feel?" |
| 0:31 | Panel: the patient's **Progress**: exercises done this week, average effort out of 10 against last week. | So before the next visit, you already know what they did, and how it felt. | Spotlight the week's numbers. Callout: "Average effort 6/10, down from 8". |
| 0:38 | Phone: book a time from the clinic's open slots. Panel: **Requests**, click **Accept**; the weekly schedule shows the visit. | Patients book from your open slots. You accept, and it is on the schedule. | Pan phone → panel. Ring on **Accept**. Label: "Patients book your open slots". |
| 0:49 | Panel: a daily SOAP note, filled in, **Sign**. | Assessments and daily notes are written here too, and signed. | Zoom to the note. Label: "Assessments and daily notes". |
| 0:54 | Panel and phone both flip to Arabic, right to left. | In Arabic or English. | Hold both windows. Label: "Arabic and English". |
| 0:57 | End card on the brand background. | PhysioLink. Physio that carries on at home. | "PhysioLink", the line "Physio that carries on at home", then "Ask for a demo". Hold 3 s. |

(The narration column is not spoken or subtitled: it sets the pace of each shot, and is there for a
voice-over later if one is added.)

## As built (2026-12-17, third cut: polished)

`out/v00-overview-voice.mp4`: 87.2 s, with the Fish voice (English, "Sarah") and the music bed under
it, project `out/v00-polish.ecproj` (the 90.2 s cut before the polish is `out/v00-overview-voice-v2.mp4`). Built from the `v00-*` captures by `effectcraft/build-v00.js`;
edit the shots there (trim, speed, words, voice lines) and re-run it. The user asked for this cut
after watching the first one (62.9 s): a pain-point hook, a different opening exercise, a more
zoomed-out panel, a real font, no cut-off frames, the full notes flow, the schedule setup and a new
ending line.

| Time | Shot | Voice | Words on screen |
| --- | --- | --- | --- |
| 0:00 | Phone, patient's home screen; Maya opens Wall Squat with Single Leg Lift, plays it, marks it done, rates it. | "Tired of giving exercises on paper? Demonstrating them again at every visit? It costs you time and effort, and patients still progress slowly. With PhysioLink, they do it on their phone, tick it off, and rate how it felt." | "Tired of giving exercises on paper?", "Demonstrating them every visit?", "Time and effort. Slow progress.", then the title "PhysioLink / For physiotherapy clinics" and "How hard did it feel?" |
| 0:17 | Panel, Maya's Progress: the week's numbers, Average effort spotlit. | "You see every exercise they do, and how it felt." | Label "You see every exercise they do", callout "Feels easier than last week" |
| 0:22 | Panel: Assign Exercise, search, reps, assign; the new row spotlit. | "Pick from a library of exercise videos, and send a plan in a minute." | "Send a plan from the video library" |
| 0:31 | Phone, Exercises tab: the new exercise in the plan, opened. | "It lands on their phone, with a video for every exercise." | "The plan lands on their phone", "A video for every exercise" |
| 0:38 | Panel, My schedule: Omar opens tomorrow's 10:00, 11:00 and 15:00. | "Set up your schedule once, and your patients see your open times on their phones." | "Open the times you work", "Patients see these on their phones" |
| 0:46 | Phone: Appointments, Book a session, the opened times, request 10:00. | "They request a time that suits them." | "Patients book from your open times" |
| 0:53 | Panel, Requests: Accept; Appointments with the visit. | "You accept, and it is on your schedule." | "Accept, and it's on the schedule" |
| 0:59 | Panel, SOAP note: Subjective, Objective, Assessment and Plan tabs filled in (played at 2.6x). | "Write assessments and daily notes right here: subjective, objective, assessment, plan." | One label per tab; on Plan, "home exercises fill in by themselves" |
| 1:12 | Panel: Sign and lock, tick the confirmation, signed. | "Then sign. No more paperwork." | "Sign and lock" |
| 1:19 | Panel and phone side by side, both in Arabic. | "In Arabic or English." | "Arabic and English" |
| 1:23 | End card: logo, "PhysioLink", grey "Your partner in recovery wherever you are", "Ask for a demo". | "PhysioLink. Your partner in recovery, wherever you are." | |

Voice lines are in `narration/v00-overview.json` (fourteen lines; made by `narration/fetch-fish-voice.ps1`
from the Fish links in `narration/fish/v00-overview.json`). Levels: voice -13 to -17 LUFS, music
-28 LUFS under it, whole video -16.7 LUFS, peaks -1.3 dB. Text is DM Sans.

Music: a soft pad, a plucked arpeggio and a sub bass in D major at 95.8 BPM, no drums. Sparse under
the hook; the arpeggio picks up and the bass comes in with the title (0:10); the bass drops out for the
bar before the end card, which lands on the last chord (1:23), at 95.8 BPM. Made by `music/make-bed.py`.

Polish (the user asked for smoother transitions and clean, bright, modern additions): every cut is a
0.7 s dissolve with depth (the leaving shot eases back 5% and softens, the arriving one settles in from
105% and comes into focus; between a phone shot and a panel shot they also drift sideways); a faint dot
grid drifts behind the shots; a thin progress line runs along the bottom; labels have a blue accent bar
and slide in; each headline line rises in a beat after the one above, the second line in brand blue;
phones float a few pixels and panels push in 0.3% a second; the end card's logo settles with a small
overshoot and one ring pulses out of "Ask for a demo". The background is #F6F8FC, a step brighter than
the brand's #F2F2F7. No gradients, glows, tinted boxes or icons were added.
Changed from the script above: no "200+ exercise videos" callout (the local catalogue has 135); the plan
is one exercise rather than three; the narration is the 14 lines above, not the full text below.
## Full narration, read straight through

Your patients' home exercises, on their phone. And you see every one they do.

Pick exercises from a library of videos and send a plan in a minute. Your patient gets it on their
phone, with a video for every exercise. They tick each one off and say how hard it felt. So before
the next visit, you already know what they did, and how it felt.

Patients book from your open slots. You accept, and it is on the schedule. Assessments and daily
notes are written here too, and signed. In Arabic or English.

PhysioLink. Physio that carries on at home.

## Cuts from the same footage

- **30 s vertical (9:16)** for WhatsApp status and Instagram: 0:00–0:40 only (the loop), phone full
  height, panel shown as a card above it, then the end card.
- **Store listing preview** (patient-facing, so a different message): the phone shots from 0:00 and
  0:19 plus booking from 0:40. "Your exercises, your videos, your appointments." Decide this when the
  store listings are next updated.

## Before recording

The demo clinic needs more than video 1 did:
- One patient of Omar's (Maya Nassar) with app access, a plan of about five exercises, and two to
  three weeks of completions with effort ratings, so **Progress** has a real week-on-week change.
- Clinic slots open this week and one pending booking request from that patient.
- One SOAP note in draft for that patient, ready to sign on camera.
- The patient app built for the web and pointed at the local API, captured at phone size
  (390x844, 3x density) next to the panel capture.
- Only made-up names. Check the exercise videos used show no real patient.

## Facts this script relies on (from the code, not yet seen running)

- Panel pages: Exercises (library), Patients > Progress (`Average effort` out of 10 against the
  previous week), Appointments > Requests (**Accept** / **Reject**), the weekly schedule, clinical
  notes with Sign, Settings > Language.
- Patient app: exercises list and detail page with the video player, marking done, rating effort,
  slot booking page, Arabic.
- "200+ exercise videos" assumes the new catalogue is loaded (the replacement of the old 179 was
  still pending). Use the real count on the day, or drop the number.

## End card

"Ask for a demo" (decided 2026-12-16). Where it is posted (website, WhatsApp, social), the post
carries the link or number; the video itself uses the PhysioLink name only.
