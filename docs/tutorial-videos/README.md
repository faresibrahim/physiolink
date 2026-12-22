# PhysioLink tutorial videos

Plan for the tutorial series. Scripts live next to this file, one per video
(`00-overview.md` is the first). Built so far: the pipeline, tested on the first 0:55 of video 1.

## What the reference video taught us

The reference is WebPT's 5-minute Scheduler demo: a presenter introduces one feature in a sentence,
then the screen takes over and walks through it with captions. Two things worth copying: one video
covers one job, and the viewer knows within ten seconds what they will be able to do afterwards.
One thing not worth copying: it is a sales demo, five minutes long, with a presenter on camera. We
are making tutorials for people who already have PhysioLink, so we go shorter and skip the presenter.

## Who watches and where

- Clinic owners and therapists in Palestine, watching mostly on phones, often forwarded on WhatsApp.
  Patients watch the three app videos, probably from a link the clinic sends with their login.
- **No voice-over and no subtitles for now** (decided 2026-12-16; voice is to be sorted out later).
  Most people watch muted anyway, so the picture has to carry the message on its own: the step
  label, short callouts and the title say what matters, and the narration in each script only sets
  the pace. Keep on-screen words few, so the Arabic version is a matter of swapping a handful of
  labels.
- Each tutorial is also cut into a 20-30 second vertical clip (9:16) for WhatsApp and Instagram.

## Format (every video)

| Part | Length | What it does |
| --- | --- | --- |
| Cold open | 4-6 s | Show the finished result first, say what the viewer will be able to do. No logo sting. |
| Steps | 60-150 s | One screen action per sentence. Zoom to the area, ring the thing being clicked, one short label. Where a sentence points at one thing (a tile, a count), spotlight it or add a short callout. |
| Recap | 6-8 s | Three words per step on screen, nothing new said. |
| Next | 3 s | Name the next video in the playlist. |

Rules that keep it from looking machine-made (same spirit as the panel UI rules in CLAUDE.md):
- One accent colour (brand blue #004AAD), white and near-black text, DM Sans for English and IBM Plex
  Sans Arabic for Arabic, the same faces the panel uses. No gradients, glows, emoji or stock music with drops.
- Step labels are plain small text bottom-left ("Step 2  Choose your profile"). No coloured icon badges.
- Cursor movement is slow and deliberate, with a short pause before each click. No frantic zooming.
- Narration reads like a colleague showing you, in short sentences. No "In this video we will explore".
- Quiet instrumental bed at -26 dB under the voice. Ducks to silence on the cold open.
- Titles name the outcome: "Add a patient and give them app access", not "Patients module".

## The series

Production order is the order of the numbers: **0 comes first** ([script](00-overview.md)). It is
what a stranger sees before anything else, so it sets the look the tutorials follow. Its shots are
captured for it directly rather than reused from the tutorials.

**Playlist A: Start here** (owner)
| # | Video | Target |
| --- | --- | --- |
| 0 | PhysioLink in 60 seconds (overview for the website and store pages) | 1:00 |
| 1 | Getting started: clinic login, profiles, PIN, language | 2:00 |
| 2 | Set up the clinic: details, logo, working hours, management password | 2:00 |
| 3 | Add therapists and open schedule slots | 2:30 |

**Playlist B: Daily work** (staff)
| # | Video | Target |
| --- | --- | --- |
| 4 | Add a patient and give them app access | 1:45 |
| 5 | Pick exercises and assign them | 2:30 |
| 6 | Booking requests and the weekly schedule | 2:30 |
| 7 | Patient progress and effort ratings | 1:45 |
| 8 | Initial assessment, from draft to signed | 3:00 |
| 9 | Daily SOAP notes: addenda, printing, copy forward | 2:30 |
| 10 | Patient files and handing a patient to another therapist | 1:45 |
| 11 | Dashboard tour (owner) | 1:30 |
| 12 | Security: reset a PIN, unlock a therapist (owner) | 1:30 |

**Playlist C: For patients** (Flutter app)
| # | Video | Target |
| --- | --- | --- |
| 13 | First login and choosing your password | 1:00 |
| 14 | Your daily exercises, the video, and rating the effort | 1:30 |
| 15 | Book and track appointments, profile and language | 1:45 |

Changes from the list you pasted: "Switching the panel to Arabic" is folded into video 1 (10 seconds)
and video 15 rather than standing alone, and the management-password change moved from 12 into 2,
where the owner is already in Settings. A short overview (0) was added because the site and store
pages need something a stranger can watch before they have an account.

Skipped on purpose: the daily exercise reminder (the app has no screen for it).

## Pilot

**Video 0 is built** (2026-12-17, third cut: polished after the user's notes): `out/v00-overview-voice.mp4`,
87.2 s, with the Fish voice and music, project `out/v00-polish.ecproj`. What it shows and the words
on screen are in [00-overview.md](00-overview.md) under "As built". Earlier cuts are kept: the first (62.9 s) as `out/v00-overview*.mp4` and `v00-overview-voice-v1.mp4`, and the 90.2 s one
before the polish as `v00-overview-voice-v2.mp4` (project `v00-intro.ecproj`).
Video 1's first 0:55 was built earlier as a pipeline test (title, step label, zoom, click ring,
spotlight, callout, recap, next) and stays as the tutorials' template.

### Making video 0 again

The `v00-*` scenes change the demo data as they go (an exercise done, one assigned, slots opened,
a slot requested and accepted, the note filled in and signed), so shoot them all, in this order,
after a fresh seed:

```powershell
python docs/tutorial-videos/capture/seed_demo_clinic.py
foreach ($s in 'v00-exercise','v00-progress','v00-assign','v00-plan','v00-schedule','v00-book','v00-accept','v00-note','v00-arabic-panel','v00-arabic-app') { node docs/tutorial-videos/capture/capture.mjs $s }
node docs/tutorial-videos/capture/logo-png.mjs
Copy-Item docs/tutorial-videos/effectcraft/build-scene.js, docs/tutorial-videos/effectcraft/build-v00.js docs/tutorial-videos/out/
```

Panel scenes are shot at 1440x810 (a bigger "screen" than video 1's 1280x720), so the page reads
as a whole screen and nothing, such as the Requests table's Reject button, is cut off; the builder
never zooms closer than 1.6x. Phone scenes never scroll the home screen (that cut off "Good evening,
Maya" under the phone frame): the plan and booking shots use the bottom tabs instead.

**Fonts.** Video text is DM Sans, the brand font. It is not on this machine by default: the file is
in `fonts/dm-sans-src/` (DMSans-VF.ttf from Google Fonts, SIL Open Font License, with its licence
text). Copy it to `%LOCALAPPDATA%\Microsoft\Windows\Fonts` and EffectCraft finds it (check with
`list_fonts` and `rescan`); the builder uses `DMSans-SemiBold`, `DMSans-Bold` and `DMSans-Regular`.

The phone scenes need the patient app's web build in `out/app-web` and the `tutorial-app` server
from `.claude/launch.json` (it serves the build and passes `/api` to the local API, which has no
CORS). Build it from the physiolink-app repo, whose web build skips Firebase:
`flutter build web --release --dart-define=BASE_URL= --output <this repo>\docs\tutorial-videos\out\app-web`.

Then make the voice (below) and the music, open a NEW EffectCraft project saved in `out/` (a
project that already holds older footage keeps the old files), and run
`$.evalFile(app.project.file.parent.fsName + "/build-scene.js"); V00_VOICE = true; $.evalFile(app.project.file.parent.fsName + "/build-v00.js");`
then render `v00-overview-voice` (about 6 minutes on the CPU, 2,600 frames), and re-encode it for sharing (`ffmpeg -c:v libx264 -crf 19 -preset slow`: the drifting dot grid makes the raw render 160 MB, the re-encode 20 MB). Shots are trimmed,
sped up, labelled and given their voice lines in `build-v00.js`. A final `ffmpeg -af alimiter=limit=0.84`
pass keeps the audio peaks under -1 dB. Building replaces the scene comps by name, so one project
holds one cut: save a new project for the next.

## Production pipeline

EffectCraft is the compositor, not a screen recorder, so the footage has to come from somewhere else.

1. **Demo clinic.** Record against a dedicated demo clinic, never production and never real patients.
   Local dev DB (port 5433), a new clinic created for this, with a mixed Arabic and English set of
   made-up patients, two therapists and an owner. Clinical-note and attachment data is health data,
   so only invented content goes on screen.
2. **Capture the panel with a script.** Drive the panel with a scripted browser (Playwright) that
   records video and also logs the on-screen position of every click and every element it touches.
   That log is what lets EffectCraft zoom and place click rings without hand-keyframing. A scripted
   take is repeatable: when the UI changes, re-run it instead of re-recording by hand.
3. **Capture the patient app** from the PWA build in a phone-sized browser window, or from an Android
   emulator with `adb shell screenrecord` when we want a real device frame.
4. **Build one master comp in EffectCraft** (1920x1080, 30 fps): footage layer, zoom region driven by
   the click log, click ring, step label, callouts, end card. Each video duplicates the master and
   swaps footage and text.
5. **Voice** (later, if at all). Record narration against the picture; the builder can lay it in.
6. **Export** H.264 1080p, plus the 9:16 clips.

### How to make a video (tested on video 1's first 0:55, 2026-12-16)

Needs the local API and panel running (`.claude/launch.json`), Node, ffmpeg and Edge.

```powershell
python docs/tutorial-videos/capture/seed_demo_clinic.py     # once; re-run to reset PINs
cd docs/tutorial-videos/capture; npm install; cd ../../..   # once
powershell -File docs/tutorial-videos/narration/make-draft-voice.ps1 v01-getting-started
node docs/tutorial-videos/capture/capture.mjs v01-open      # each scene -> out/<scene>/footage.mp4 + events.json
node docs/tutorial-videos/capture/capture.mjs v01-signin
Copy-Item docs/tutorial-videos/effectcraft/build-scene.js docs/tutorial-videos/out/
```

Then in EffectCraft, with a project saved as `docs/tutorial-videos/out/<name>.ecproj`, run
`$.evalFile(app.project.file.parent.fsName + "/build-scene.js"); buildVideo("v01-pilot", ["v01-open", "v01-signin", { recap: ["Clinic login", "Your profile", "Your PIN"] }, { next: "Set up the clinic" }]);`
and render `v01-pilot` to H.264. 57 seconds take about 2.7 minutes on the CPU (motion blur
roughly triples it). Before re-shooting, open a new EffectCraft project, or it keeps the old
footage file open.

The Windows draft voice was rejected, so videos have no voice unless it is asked for. Video 1 has
one made with Fish Audio (below): build it with
`{ voice: true, narration: "v01-getting-started" }`. `captions: true` puts captions back
(off by default; the user chose no subtitles).

**Voice (Fish Audio, from 2026-12-17).** The English voice is "Sarah" and the Arabic one is
"Calm Professional Female", both on model s3-pro, picked by the user from test clips. The scripts
are `narration/<video>.json` (English) and `narration/<video>-ar.json` (Arabic; same line ids,
the panel's own Arabic terms). To make or change a line: speak its text with Fish
(`text_to_speech`, through the `fish-audio` MCP server: `claude mcp add --transport http fish-audio https://api.fish.audio/mcp`,
then sign in with `/mcp`), put the returned link in `narration/fish/<video>.json`, and run
`powershell -File docs/tutorial-videos/narration/fetch-fish-voice.ps1 <video>`. That writes
`out/narration/<video>/<id>.wav` and `lines.json`, which the capture and the builder read, the same
as the draft voice did. After a voice change, re-shoot the scenes so the picture follows the new
line lengths. Limits on the free plan: 500 bytes of text per call (Arabic takes 2 bytes a letter,
so about 240 letters), 12,000 credits (1 per byte). Check Fish's terms before publishing anything
made on the free plan. The Arabic script is a first draft: nobody who reads Arabic has checked it.
The Arabic voice files exist (`out/narration/v01-getting-started-ar`); an Arabic video also needs
the panel captured in Arabic, which is not done yet. Re-running the build replaces the comps `v01-open`, `v01-signin`, `v01-pilot`,
`v01-pilot-recap` and `v01-pilot-next`, so do hand edits in a comp of your own that nests them.

What each piece does:
- `narration/<video>.json` is the narration, one entry per line, the same text as the script.
  `make-draft-voice.ps1` speaks it with a Windows voice into `out/narration/<video>/`, with each
  line's length. This is a timing draft; a person's recording replaces the files later.
- `seed_demo_clinic.py` makes "PhysioLink Demo Clinic" in the local DB only (it refuses other
  hosts): an owner, three therapists, nine made-up patients. Sign-in details are generated into
  `capture/demo-credentials.local.json` (gitignored).
- `capture.mjs` drives the panel headless at 1280x720 CSS pixels and 2x density, so frames are
  2560x1440 and the video can zoom 2x without blur. A scene reads like the script: `say` starts a
  narration line and `waitSpeech` holds the picture until it is said, so the narration sets the
  pace. `click`, `typeInto`, `hover`, `zoom`, `step`, `spotlight`, `callout` and `title` mark the
  rest, each logged with its time and on-screen box in `events.json`.
- `build-scene.js` turns each log into a comp and `buildVideo` plays them in order. From the log:
  eased zooms; at full view the screen sits as a rounded window with a soft shadow on the brand
  background; a drawn cursor (headless browsers draw none) with motion blur, a press and a ring on
  each click; spotlights that dim everything else and draw a blue outline on; callouts with a
  leader line; a title over the blurred screen; and the step label bottom-left. Nothing is
  keyframed by hand. `{ recap: [...] }` and
  `{ next: "..." }` add the recap and next cards from the format table.

Gotchas found in the pilot: EffectCraft scripts may only open files in the project's folder
(hence the copy), and parenting a layer keeps its look on screen by storing a compensating scale,
so the builder resets it (`adopt`). A Gaussian Blur on a shape layer greyed the whole frame, so the
window shadow is stacked faint shapes instead.

Phone captures (390x844 CSS px at 3x, so 1170x2532 frames) are shown in a drawn phone body right
of centre, with a line of large text on the left (`headlines`), and a fingertip dot instead of the
arrow cursor. Flutter draws on a canvas: click `flt-semantics-placeholder` to get buttons with
names, type slowly (it drops fast keys), and scroll with the pointer over the list (`wheelAt`).

Music bed for video 0: `python docs/tutorial-videos/music/make-bed.py` writes a SoundCraft script
(notes, synths, reverb, levels; the tempo is set so the final chord starts at the end card: 95.2 BPM
puts bar 33 at 82.7 s), then
`soundcraft-cli script docs/tutorial-videos/out/music/v00-bed.txt --save docs/tutorial-videos/out/music/v00-bed87.scraft --bounce docs/tutorial-videos/out/music/v00-bed87-raw.wav --end 87.2`
bounces it, and ffmpeg (gain to reach -16 LUFS, a 0.25 s fade in, a 1.5 s fade out) makes
`out/music/v00-bed87.wav`; `v00-bed87-under.wav` is the same 12 dB lower for under the voice
(-28 LUFS). If the video's length or end card moves, change `BPM`, `LAST_LOOP_BAR` and `END_BAR`
in make-bed.py. SoundCraft counts 960 ticks per quarter note, and its clip positions are in samples.

Still to do for video 0: a listen by a person (voice, music and balance are only measured so far),
the Arabic narration (the voice and script exist for video 1; video 0's nine-plus lines are not
translated), and the 30 s vertical cut.

Still to do for the full video 1: the remaining scenes (temporary PIN, owner, keep signed in, idle
lock, switch and language), seeded appointments (the therapist's
Appointments page is empty), a music bed, DM Sans (Segoe UI stands in; it is not installed here),
and the real voice.

## Open items that need a person

- Clinician check of the Arabic script wording for the clinical-notes videos (8 and 9), the same
  check the Arabic form review sheet is still waiting on.
- Someone with a good Arabic voice for the narration. A synthetic voice is fine for drafts but not for release.
- Confirm no screen in any video shows a real clinic name, logo or phone number.
