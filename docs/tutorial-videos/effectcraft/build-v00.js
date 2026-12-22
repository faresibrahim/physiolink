// Video 0, "PhysioLink in about 90 seconds" (../00-overview.md). Builds the comp v00-overview-voice
// from the v00-* captures, the narration in ../narration/v00-overview.json and the music bed.
// Copy this and build-scene.js into the project folder (and logo.png, music/, narration/ are
// already there), then in EffectCraft:
//     $.evalFile(app.project.file.parent.fsName + "/build-scene.js");
//     V00_VOICE = true;           // without it: no voice, and the comp is called v00-overview
//     $.evalFile(app.project.file.parent.fsName + "/build-v00.js");
// Times inside a part (labels, headlines, title, from, to) are the capture's own seconds; `speed`
// plays the part faster. `say` places a narration line `at` seconds after the part starts (output time).
var V00_VOICE_ON = (typeof V00_VOICE !== "undefined") && V00_VOICE;

buildVideo(V00_VOICE_ON ? "v00-overview-voice" : "v00-overview", [
    // The hook: three questions over the patient's home screen, then PhysioLink as the answer.
    { scene: "v00-exercise", from: 0.3, to: 18.0, speed: 1,
      say: [{ id: "hook1", at: 0.3 }, { id: "hook2", at: 3.1 }, { id: "hook3", at: 5.9 }, { id: "exercise", at: 11.0 }],
      title: { text: "PhysioLink", overline: "For physiotherapy clinics", t: 10.9, duration: 2.4 },
      headlines: [
          { t: 0.5, text: "Tired of giving\r*exercises on paper?" },
          { t: 3.4, text: "Demonstrating them\r*every visit?" },
          { t: 6.2, text: "Time and effort.\r*Slow progress." },
          { t: 10.8, text: null },
          { t: 13.4, text: "How hard did\r*it feel?" }] },
    { scene: "v00-progress",
      say: [{ id: "progress", at: 0.8 }],
      labels: [{ t: 2.6, text: "You see every exercise they do" }] },
    { scene: "v00-assign", from: 0.4, speed: 1.9,
      say: [{ id: "assign", at: 1.0 }],
      labels: [{ t: 0.6, text: "Send a plan from the video library" }] },
    { scene: "v00-plan", from: 0.3, speed: 1.2,
      say: [{ id: "plan", at: 0.9 }],
      headlines: [{ t: 0.2, text: "The plan lands\r*on their phone" }, { t: 7.5, text: "A video for\r*every exercise" }] },
    // The therapist sets up the schedule once; patients see it on their phones.
    { scene: "v00-schedule", from: 0.3, speed: 1.5,
      say: [{ id: "schedule", at: 0.8 }],
      labels: [{ t: 0.5, text: "Open the times you work" }, { t: 10.4, text: "Patients see these on their phones" }] },
    { scene: "v00-book", from: 0.3, speed: 1.5,
      say: [{ id: "book", at: 3.2 }],
      headlines: [{ t: 0.2, text: "Patients book from\r*your open times" }] },
    { scene: "v00-accept", from: 0.3, speed: 1.15,
      say: [{ id: "accept", at: 1.6 }],
      labels: [{ t: 0.5, text: "Accept, and it's on the schedule" }] },
    // The note: every tab filled in (played fast), then signed (at normal speed).
    { scene: "v00-note", compName: "v00-note-fill", from: 0, to: 34.6, speed: 2.6,
      say: [{ id: "note", at: 0.3 }],
      labels: [{ t: 0.5, text: "Subjective: what the patient reports" },
               { t: 10.4, text: "Objective: what you did and measured" },
               { t: 19.6, text: "Assessment: how they responded" },
               { t: 27.3, text: "Plan: home exercises fill in by themselves" }] },
    { scene: "v00-note", compName: "v00-note-sign", from: 34.6, speed: 1.2,
      say: [{ id: "sign", at: 4.3 }],
      labels: [{ t: 35.0, text: "Sign and lock" }] },
    { scene: "v00-arabic-panel", beside: "v00-arabic-app",
      say: [{ id: "arabic", at: 0.4 }],
      labels: [{ t: 0.3, text: "Arabic and English" }] },
    { end: { line: "Your partner in recovery wherever you are", action: "Ask for a demo", duration: 4.5 },
      say: [{ id: "end", at: 0.6 }] }
], {
    crossfade: 0.7,          // the transition between parts: a dissolve with depth (see transitionIn)
    // The bed is quieter under the voice (music/make-bed.py makes both files).
    music: V00_VOICE_ON ? "music/v00-bed87-under.wav" : "music/v00-bed87.wav",
    voice: V00_VOICE_ON,
    narration: "v00-overview"
});
