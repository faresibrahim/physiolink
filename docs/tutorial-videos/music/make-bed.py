"""Writes the SoundCraft script for video 0's music bed.

    python docs/tutorial-videos/music/make-bed.py
    soundcraft-cli script docs/tutorial-videos/out/music/v00-bed.txt
        --save docs/tutorial-videos/out/music/v00-bed.scraft
        --bounce docs/tutorial-videos/out/music/v00-bed-raw.wav --end 62.9

A quiet bed, no drums and no drops (README): a soft pad, a plucked arpeggio and a sub bass in
D major, Dmaj7 - Bm7 - Gmaj7 - A. 94.5 BPM puts the start of bar 24 at 58.4 s, where video 0's
end card comes in, so the end card lands on the last chord.
  bars 1-4    cold open: pad, the pluck in quarter notes
  bars 5-23   from the title: the pluck in eighths, the bass comes in
  bars 24-25  end card: Dmaj9, held, one arpeggio up
"""
import random
from pathlib import Path

BPM = 95.8
TPQ = 960                     # SoundCraft ticks per quarter note
BAR = 4 * TPQ
RATE = 48000
END_BAR = 35                  # the clips run to the end of bar 25 (63.5 s); the bounce stops at 62.9

# (pad voicing, arpeggio tones, bass root)
CHORDS = [
    ([50, 57, 61, 66], [62, 66, 69, 73], 38),   # Dmaj7
    ([50, 54, 57, 62], [59, 62, 66, 69], 35),   # Bm7
    ([50, 54, 59, 62], [62, 66, 67, 71], 31),   # Gmaj7
    ([49, 52, 57, 64], [61, 64, 69, 71], 33),   # A
]
FINAL = ([50, 57, 61, 64, 66], [62, 66, 69, 73, 76], 38)   # Dmaj9
LAST_LOOP_BAR = 33            # bars 0..22 loop the chords; bar 23 is the final chord

PATTERNS = [[0, 1, 2, 3, 2, 1, 2, 3], [0, 2, 1, 3, 2, 3, 1, 2]]

rng = random.Random(4)
pad, pluck, bass = [], [], []

def note(lst, pitch, start, length, vel):
    lst.append((pitch, int(start), int(length), max(1, min(127, int(vel)))))

for bar in range(LAST_LOOP_BAR):
    voicing, arp, root = CHORDS[bar % 4]
    t0 = bar * BAR
    for p in voicing:
        note(pad, p, t0, BAR - 10, 62 + rng.randint(-4, 4))
    if bar < 4:                                   # cold open: sparse
        for i, idx in enumerate([0, 2, 1, 3]):
            note(pluck, arp[idx], t0 + i * TPQ, TPQ, 52 + rng.randint(-5, 5))
    else:
        pattern = PATTERNS[(bar // 2) % 2]
        for i, idx in enumerate(pattern):
            accent = 8 if i % 2 == 0 else 0
            note(pluck, arp[idx], t0 + i * TPQ // 2, TPQ // 2, 58 + accent + rng.randint(-6, 6))
        if bar < LAST_LOOP_BAR - 1:               # the bass steps out for the bar before the end card
            note(bass, root, t0, 2 * TPQ - 20, 84)
            note(bass, root, t0 + 2 * TPQ, 2 * TPQ - 20, 76)

voicing, arp, root = FINAL
t0 = LAST_LOOP_BAR * BAR
for p in voicing:
    note(pad, p, t0, 2 * BAR, 66)
for i, p in enumerate(arp):
    note(pluck, p, t0 + i * TPQ // 2, 3 * TPQ, 64 - i * 3)
note(bass, root, t0, 2 * BAR, 84)

# Synth and effect settings. Values outside a parameter's range are errors in SoundCraft.
TRACKS = [
    ("Pad", pad, -14, {
        "osc1_wave": 0, "osc2_wave": 0, "osc2_detune": 12, "osc_mix": 50,
        "cutoff": 900, "resonance": 5, "filter_env_amount": 10,
        "amp_attack": 900, "amp_decay": 1000, "amp_sustain": 85, "amp_release": 1800,
        "filter_attack": 1200, "filter_decay": 2000, "filter_sustain": 60, "filter_release": 1800,
        "velocity": 40, "level": -10}, [
        ("plate_reverb", {"mix": 35, "decay": 4.0, "pre_delay": 30, "low_cut": 150, "damping": 7000}),
    ]),
    ("Pluck", pluck, -2, {
        "osc1_wave": 3, "osc2_wave": 2, "osc2_semitones": 12, "osc2_detune": 0, "osc_mix": 30,
        "cutoff": 2600, "resonance": 10, "filter_env_amount": 35,
        "amp_attack": 2, "amp_decay": 380, "amp_sustain": 0, "amp_release": 320,
        "filter_attack": 1, "filter_decay": 260, "filter_sustain": 10, "filter_release": 300,
        "velocity": 60, "level": -8}, [
        ("mod_delay", {"time": round(0.75 * 60000 / BPM, 1), "feedback": 28, "mix": 18, "lpf": 4000}),
        ("plate_reverb", {"mix": 25, "decay": 2.6, "low_cut": 250}),
    ]),
    ("Bass", bass, -19, {
        "osc1_wave": 2, "osc2_wave": 3, "osc2_semitones": 0, "osc2_detune": 0, "osc_mix": 20,
        "cutoff": 500, "resonance": 0, "filter_env_amount": 5,
        "amp_attack": 12, "amp_decay": 500, "amp_sustain": 75, "amp_release": 260,
        "velocity": 40, "level": -6}, []),
]

out = Path(__file__).resolve().parent.parent / "out" / "music"
out.mkdir(parents=True, exist_ok=True)
end_samples = round(END_BAR * 4 * 60 / BPM * RATE)
lines = [f'event.tempo {{"bpm":{BPM}}}']
for name, _, _, _, _ in TRACKS:
    lines.append(f'track.new {{"kind":"instrument","name":"{name}","instrument":"subtractive_synth","format":"stereo"}}')
# Ids are handed out in order: tracks 1-3, then the clips 4-6.
for i, (name, notes, vol, synth, inserts) in enumerate(TRACKS):
    clip = len(TRACKS) + 1 + i
    lines.append(f'midi.new_clip {{"track":"{name}","start":0,"end":{end_samples}}}')
    for pitch, start, length, vel in notes:
        lines.append(f'midi.note_add {{"clip":{clip},"pitch":{pitch},"start_ticks":{start},"length_ticks":{length},"velocity":{vel}}}')
import json
for name, notes, vol, synth, inserts in TRACKS:
    lines.append(f'mix.instrument {{"track":"{name}","plugin":"subtractive_synth","params":{json.dumps(synth)}}}')
    for slot, (plugin, params) in enumerate(inserts):
        lines.append(f'mix.insert {{"track":"{name}","slot":{slot},"plugin":"{plugin}","params":{json.dumps(params)}}}')
    lines.append(f'mix.volume {{"tracks":["{name}"],"db":{vol}}}')

(out / "v00-bed.txt").write_text("\n".join(lines) + "\n", encoding="ascii")
# One script per part with the others silent, to measure each part on its own.
for solo, *_ in TRACKS:
    quiet = [f'mix.volume {{"tracks":["{name}"],"db":-144}}' for name, *_ in TRACKS if name != solo]
    (out / f"v00-bed-solo-{solo.lower()}.txt").write_text("\n".join(lines + quiet) + "\n", encoding="ascii")
print(f"{len(pad)} pad, {len(pluck)} pluck, {len(bass)} bass notes -> {out / 'v00-bed.txt'}")
