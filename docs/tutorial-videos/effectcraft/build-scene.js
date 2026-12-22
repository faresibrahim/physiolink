// Builds tutorial scenes in EffectCraft from captures (../capture/capture.mjs):
// <project folder>/<scene>/footage.mp4 + events.json, and the narration audio in
// <project folder>/narration/<video>/ (../narration/make-draft-voice.ps1).
//
// Run inside EffectCraft (scripting), with the project saved in docs/tutorial-videos/out.
// Scripts may only load files from the project's folder, so copy this file there first:
//     Copy-Item docs/tutorial-videos/effectcraft/build-scene.js docs/tutorial-videos/out/
//     (EffectCraft)  $.evalFile(app.project.file.parent.fsName + "/build-scene.js");
//                    buildVideo("v01-pilot", ["v01-open", "v01-signin",
//                        { recap: ["Clinic login", "Your profile", "Your PIN"] }, { next: "Set up the clinic" }]);
//
// Everything in a scene comes from its event log; nothing is keyframed by hand:
//   zoom       eased moves to each mark; at "full" the screen sits as a rounded window
//              with a soft shadow on the brand background
//   move/click a drawn cursor on the real mouse path (motion blurred), a press and a ring per click
//   spotlight  everything else dims, a blue outline draws on around the element
//   callout    a short note with a leader line to the element
//   title      the screen blurs back and the title rises in
//   say        timing only; captions with { captions: true }, the audio with { voice: true }
//   step       the step label bottom-left
// Re-running replaces the comps, so a re-shot capture just needs a re-run.

var EC = {
    W: 1920, H: 1080,
    BLUE: [0, 74 / 255, 173 / 255, 1],       // brand #004AAD
    INK: [0.11, 0.11, 0.12, 1],              // near-black
    WHITE: [1, 1, 1, 1],
    BG: [246 / 255, 248 / 255, 252 / 255],   // #F6F8FC: the brand's #F2F2F7, a step brighter for video
    DOT: [205 / 255, 213 / 255, 228 / 255, 1],   // the faint dot grid behind the shots
    TRACK: [221 / 255, 227 / 255, 238 / 255],    // the progress line's track
    // DM Sans, the brand font (the panel's own). Installed per user from
    // docs/tutorial-videos/fonts/dm-sans-src/DMSans-VF.ttf (see the README, "Fonts").
    FONT: "DMSans-SemiBold",
    FONT_BOLD: "DMSans-Bold",
    FONT_REGULAR: "DMSans-Regular",
    FULL: 0.92,                              // the screen's size at "full", so the window edge shows
    CORNER: 28,                              // window corner radius, in footage px
    GREY: [0.42, 0.42, 0.45, 1],
    // Phone captures (taller than wide) sit in a phone body, right of centre, with their
    // headline on the left.
    PHONE_H: 900,                            // the phone's screen height on the frame, px
    PHONE_X: 1320,
    PHONE_CORNER: 46,                        // screen corner radius on the frame, px
    PHONE_BEZEL: 12,
    HEAD_X: 280
};

// One comp per part, then one comp that plays them in order. A part is:
//   "v01-open"                                a captured scene, as shot
//   { scene, from, to, speed, title, labels, headlines, beside }
//                                             a scene trimmed to [from, to] (its own seconds),
//                                             played `speed` times as fast, with overlays:
//       title: { text, overline, t, duration }    the blurred-screen title
//       labels: [{ t, text }]                     the plain label bottom-left, until the next one
//       headlines: [{ t, text }]                  phone scenes: the line left of the phone ("\r" breaks)
//       beside: "v00-arabic-app"                  a phone scene shown, still, beside this panel scene
//       say: [{ id, at }]                         narration lines (opts.voice + opts.narration): `at` seconds after the part starts
//   { recap: ["Clinic login", ...] }, { next: "Set up the clinic" }, { end: { ... } } (video 0's last card)
// opts.crossfade: seconds each part fades in over the one before (0 = hard cuts).
// opts.music: a music bed under the whole video, a path in the project folder (music/v00-bed.wav).
// The narration only sets the pace. opts.voice: true adds its audio, opts.captions: true its
// captions; both are off (the user chose videos without voice-over or subtitles for now).
function buildVideo(name, parts, opts) {
    opts = opts || {};
    var X = opts.crossfade || 0;
    // With { voice: true, narration: "<narration folder>" } the recap and next cards speak their
    // narration lines ("recap", "next"); scenes get theirs from their own event log.
    function voiceFor(id) { return opts.voice && opts.narration ? { dir: opts.narration, id: id } : null; }
    var clips = [];
    for (var i = 0; i < parts.length; i++) {
        var p = parts[i], c;
        if (typeof p === "string") c = { comp: buildScene(p, opts) };
        else if (p.scene) c = { comp: buildScene(p.scene, merge(opts, p)), from: p.from, to: p.to, speed: p.speed, say: p.say };
        else if (p.recap) c = { comp: buildRecap(name + "-recap", p.recap, p.duration || 7, voiceFor("recap")) };
        else if (p.next) c = { comp: buildNext(name + "-next", p.next, p.duration || 3, voiceFor("next")) };
        else if (p.end) c = { comp: buildEnd(name + "-end", p.end), say: p.say };
        else continue;
        c.device = (typeof p === "string" || p.scene) ? readJson(app.project.file.parent.fsName + "/" + (p.scene || p) + "/events.json").device : "card";
        c.from = c.from || 0;
        c.to = c.to === undefined ? c.comp.duration : Math.min(c.to, c.comp.duration);
        c.speed = c.speed || 1;
        c.length = (c.to - c.from) / c.speed;
        clips.push(c);
    }
    removeComp(name);
    var total = 0;
    for (var j = 0; j < clips.length; j++) total += clips[j].length - (j > 0 ? X : 0);
    var video = app.project.items.addComp(name, EC.W, EC.H, 1, total, 30);
    video.bgColor = EC.BG;
    var t = 0, prevLayer = null;
    for (var k = 0; k < clips.length; k++) {
        var cl = clips[k];
        if (k > 0) t -= X;
        var layer = video.layers.add(cl.comp);          // later parts on top, so they come in over
        if (cl.speed !== 1) layer.stretch = 100 / cl.speed;
        layer.startTime = t - cl.from / cl.speed;
        layer.inPoint = t;
        layer.outPoint = t + cl.length;
        if (k > 0 && X > 0) {
            var d0 = clips[k - 1].device, d1 = cl.device;
            transitionIn(layer, prevLayer, t, X, d0 !== d1 && d0 !== "card" && d1 !== "card");
        }
        prevLayer = layer;
        // Narration for this part: [{ id: "line id", at: seconds after the part starts }].
        if (opts.voice && opts.narration && cl.say) {
            for (var s = 0; s < cl.say.length; s++) narrationLine(video, { dir: opts.narration, id: cl.say[s].id }, t + cl.say[s].at);
        }
        t += cl.length;
    }
    if (opts.polish !== false) addPolish(video, total);
    if (opts.music) {
        // A music bed (a file in the project folder), from the first frame.
        var bed = video.layers.add(findFootage(app.project.file.parent.fsName + "/" + opts.music));
        bed.name = "Music";
        bed.startTime = 0;
        bed.moveToEnd();
    }
    removeUnusedSolids();
    return { video: name, duration: Math.round(total * 10) / 10, parts: clips.length };
}

// Ease in and ease out on every keyframe of a property.
function easeKeys(prop) {
    var dims = prop.value.length || 1, ease = [];
    for (var d = 0; d < dims; d++) ease.push(new KeyframeEase(0, 75));
    for (var k = 1; k <= prop.numKeys; k++) {
        try { prop.setTemporalEaseAtKey(k, ease, ease); }
        catch (err) { prop.setInterpolationTypeAtKey(k, KeyframeInterpolationType.BEZIER); }
    }
}

// A transition with depth, not a plain fade: the shot that leaves eases back and softens, the one
// that arrives settles in from slightly larger and comes into focus. The arriving shot fades in over
// the leaving one (nothing fades out underneath), so there is no dip. Between a phone shot and a
// panel shot the two also drift a little sideways, the way the story moves from one device to the other.
function transitionIn(incoming, outgoing, t, X, sideways) {
    var inT = incoming.property("ADBE Transform Group"), outT = outgoing.property("ADBE Transform Group");
    var op = inT.property("ADBE Opacity");
    op.setValueAtTime(t, 0); op.setValueAtTime(t + X * 0.9, 100); easeKeys(op);
    var si = inT.property("ADBE Scale"), so = outT.property("ADBE Scale");
    si.setValueAtTime(t, [105, 105]); si.setValueAtTime(t + X, [100, 100]); easeKeys(si);
    so.setValueAtTime(t, [100, 100]); so.setValueAtTime(t + X, [95, 95]); easeKeys(so);
    if (sideways) {
        var pi = inT.property("ADBE Position"), po = outT.property("ADBE Position");
        var bi = pi.value, bo = po.value;
        pi.setValueAtTime(t, [bi[0] + 90, bi[1]]); pi.setValueAtTime(t + X, bi); easeKeys(pi);
        po.setValueAtTime(t, bo); po.setValueAtTime(t + X, [bo[0] - 90, bo[1]]); easeKeys(po);
    }
    blurKeys(incoming, t, t + X, 16, 0);
    blurKeys(outgoing, t, t + X, 0, 16);
}

function blurKeys(layer, t0, t1, from, to) {
    var b = layer.Effects.addProperty("ADBE Gaussian Blur 2").property("ADBE Gaussian Blur 2-0001");
    b.setValueAtTime(t0, from); b.setValueAtTime(t1, to); easeKeys(b);
}

// What sits around the shots: a faint dot grid behind them (it drifts very slowly, so the
// background is alive without drawing the eye), and a thin progress line along the bottom edge.
function addPolish(video, total) {
    var grid = video.layers.addShape();
    grid.name = "Dot grid";
    var g = grid.property("ADBE Root Vectors Group").addProperty("ADBE Vector Group").property("ADBE Vectors Group");
    g.addProperty("ADBE Vector Shape - Ellipse").property("ADBE Vector Ellipse Size").setValue([4, 4]);
    g.addProperty("ADBE Vector Graphic - Fill").property("ADBE Vector Fill Color").setValue(EC.DOT);
    var rx = g.addProperty("ADBE Vector Filter - Repeater");
    rx.property("ADBE Vector Repeater Copies").setValue(38);
    rx.property("ADBE Vector Repeater Transform").property("ADBE Vector Position").setValue([56, 0]);
    var ry = g.addProperty("ADBE Vector Filter - Repeater");
    ry.property("ADBE Vector Repeater Copies").setValue(22);
    ry.property("ADBE Vector Repeater Transform").property("ADBE Vector Position").setValue([0, 56]);
    grid.property("ADBE Transform Group").property("ADBE Position").expression = "[-56 + (time * 5) % 56, -56 + (time * 3) % 56]";
    grid.moveToEnd();

    var track = video.layers.addSolid(EC.TRACK, "Progress track", EC.W, 6, 1);
    track.property("ADBE Transform Group").property("ADBE Position").setValue([EC.W / 2, EC.H - 3]);
    var bar = video.layers.addSolid([EC.BLUE[0], EC.BLUE[1], EC.BLUE[2]], "Progress", EC.W, 6, 1);
    var bt = bar.property("ADBE Transform Group");
    bt.property("ADBE Anchor Point").setValue([0, 3]);
    bt.property("ADBE Position").setValue([0, EC.H - 3]);
    bt.property("ADBE Scale").expression = "[100 * Math.min(time / thisComp.duration, 1), 100]";
    track.moveToBeginning();
    bar.moveToBeginning();
}

// The last card: the logo, the name, one line, and what to do next.
function buildEnd(name, e) {
    removeComp(name);
    var duration = e.duration || 4.5;
    var comp = app.project.items.addComp(name, EC.W, EC.H, 1, duration, 30);
    comp.bgColor = EC.BG;
    var root = app.project.file.parent.fsName;
    var logo = comp.layers.add(findFootage(root + "/logo.png"));
    var lt = logo.property("ADBE Transform Group");
    lt.property("ADBE Scale").setValue([30, 30]);          // 600 px -> 180 px
    lt.property("ADBE Position").setValue([EC.W / 2, 330]);
    lt.property("ADBE Opacity").expression = "100 * Math.min(time / 0.4, 1)";
    lt.property("ADBE Position").expression = "var a = Math.min(time / 0.5, 1); value + [0, 18 * Math.pow(1 - a, 3)]";
    // The logo settles with a small overshoot (ease-out-back), 70% to 100% of its size.
    lt.property("ADBE Scale").expression =
        "var a = Math.min(time / 0.8, 1); var e = 1 + 2.70158 * Math.pow(a - 1, 3) + 1.70158 * Math.pow(a - 1, 2); var s = 30 * (0.7 + 0.3 * e); [s, s]";
    cardText(comp, e.name || "PhysioLink", 120, EC.INK, [EC.W / 2, 540], 0.15, "center", true, EC.FONT_BOLD);
    cardText(comp, e.line, 44, EC.GREY, [EC.W / 2, 620], 0.35, "center", true);
    if (e.action) {
        var label = cardText(comp, e.action, 34, EC.WHITE, [EC.W / 2, 0], 0.7, "center", true);
        var r = label.sourceRectAtTime(1, false), CY = 742, PH = 76;
        label.property("ADBE Transform Group").property("ADBE Position").setValue([EC.W / 2, CY - r.top - r.height / 2]);
        var pill = rrect(comp, "Action", r.width + 72, PH, PH / 2, EC.BLUE);
        pill.property("ADBE Transform Group").property("ADBE Position").setValue([EC.W / 2, CY]);
        pill.moveAfter(label);
        pill.property("ADBE Transform Group").property("ADBE Opacity").expression = "100 * Math.min(Math.max(time - 0.7, 0) / 0.4, 1)";
        pill.property("ADBE Transform Group").property("ADBE Position").expression =
            "var a = Math.min(Math.max(time - 0.7, 0) / 0.5, 1); value + [0, 18 * Math.pow(1 - a, 3)]";
        // One soft ring grows out of the button and fades, once, after it has arrived.
        var ring = comp.layers.addShape();
        ring.name = "Action ring";
        var rg = ring.property("ADBE Root Vectors Group").addProperty("ADBE Vector Group").property("ADBE Vectors Group");
        var rr = rg.addProperty("ADBE Vector Shape - Rect");
        rr.property("ADBE Vector Rect Size").setValue([r.width + 72, PH]);
        rr.property("ADBE Vector Rect Roundness").setValue(PH / 2);
        var rs = rg.addProperty("ADBE Vector Graphic - Stroke");
        rs.property("ADBE Vector Stroke Color").setValue(EC.BLUE);
        rs.property("ADBE Vector Stroke Width").setValue(3);
        var rt = ring.property("ADBE Transform Group");
        rt.property("ADBE Position").setValue([EC.W / 2, CY]);
        rt.property("ADBE Scale").expression = "var a = Math.min(Math.max(time - 1.6, 0) / 1.1, 1); var s = 100 + 20 * (1 - Math.pow(1 - a, 3)); [s, s]";
        rt.property("ADBE Opacity").expression = "var a = Math.min(Math.max(time - 1.6, 0) / 1.1, 1); time < 1.6 ? 0 : 60 * (1 - a)";
    }
    return comp;
}

function merge(a, b) {
    var out = {}, k;
    for (k in a) if (a.hasOwnProperty(k)) out[k] = a[k];
    for (k in b) if (b.hasOwnProperty(k)) out[k] = b[k];
    return out;
}

function rrect(c, name, w, h, radius, color) {
    var l = c.layers.addShape();
    l.name = name;
    var g = l.property("ADBE Root Vectors Group").addProperty("ADBE Vector Group").property("ADBE Vectors Group");
    var r = g.addProperty("ADBE Vector Shape - Rect");
    r.property("ADBE Vector Rect Size").setValue([w, h]);
    r.property("ADBE Vector Rect Roundness").setValue(radius);
    g.addProperty("ADBE Vector Graphic - Fill").property("ADBE Vector Fill Color").setValue(color);
    return l;
}

// Rebuilding deletes the old comps but not the solids they used; drop those.
function removeUnusedSolids() {
    for (var i = app.project.numItems; i >= 1; i--) {
        var it = app.project.item(i);
        if (it instanceof FootageItem && !it.file && it.usedIn && it.usedIn.length === 0) it.remove();
    }
}

// Recap: one short line per step, rising in one after another. Nothing new is said.
function buildRecap(name, items, duration, voice) {
    removeComp(name);
    var comp = app.project.items.addComp(name, EC.W, EC.H, 1, duration, 30);
    comp.bgColor = EC.BG;
    var ROW = 104, top = EC.H / 2 - (items.length - 1) * ROW / 2;
    cardText(comp, "Recap", 28, EC.BLUE, [EC.W / 2, top - 120], 0);
    for (var i = 0; i < items.length; i++) {
        var y = top + i * ROW;
        var n = cardText(comp, String(i + 1), 40, EC.BLUE, [EC.W / 2 - 300, y + 16], 0.25 + i * 0.35, "left");
        var t = cardText(comp, items[i], 64, EC.INK, [EC.W / 2 - 240, y + 22], 0.25 + i * 0.35, "left");
    }
    if (voice) narrationLine(comp, voice, 0.3);
    return comp;
}

// The next video in the playlist.
function buildNext(name, title, duration, voice) {
    removeComp(name);
    var comp = app.project.items.addComp(name, EC.W, EC.H, 1, duration, 30);
    comp.bgColor = EC.BG;
    cardText(comp, "Next", 28, EC.BLUE, [EC.W / 2, EC.H / 2 - 64], 0.1);
    cardText(comp, title, 76, EC.INK, [EC.W / 2, EC.H / 2 + 26], 0.2);
    if (voice) narrationLine(comp, voice, 0.2);
    return comp;
}

// Lays one narration line (out/narration/<dir>/lines.json) into a comp at `at` seconds.
function narrationLine(comp, voice, at) {
    var root = app.project.file.parent.fsName + "/narration/" + voice.dir;
    var lines = readJson(root + "/lines.json").lines;
    for (var i = 0; i < lines.length; i++) {
        if (lines[i].id !== voice.id) continue;
        var audio = comp.layers.add(findFootage(root + "/" + lines[i].file));
        audio.name = "Voice: " + voice.id;
        audio.startTime = at;
        audio.moveToEnd();
        return audio;
    }
}

// Text on a card: fades and rises in after `delay`, fades out over the last 0.3 s unless `hold`.
function cardText(comp, str, size, color, at, delay, align, hold, font) {
    var t = comp.layers.addText(str);
    var prop = t.property("ADBE Text Properties").property("ADBE Text Document");
    var doc = prop.value;
    doc.font = font || EC.FONT; doc.fontSize = size; doc.fillColor = [color[0], color[1], color[2]];
    doc.applyFill = true; doc.applyStroke = false;
    try { doc.justification = align === "left" ? ParagraphJustification.LEFT_JUSTIFY : ParagraphJustification.CENTER_JUSTIFY; } catch (err) {}
    prop.setValue(doc);
    var tr = t.property("ADBE Transform Group");
    tr.property("ADBE Position").setValue(at);
    tr.property("ADBE Opacity").expression =
        "var a = Math.min(Math.max(time - " + delay + ", 0) / 0.4, 1), b = " + (hold ? "1" : "Math.min((thisComp.duration - time) / 0.3, 1)") +
        "; 100 * Math.max(0, Math.min(a, b))";
    tr.property("ADBE Position").expression =
        "var a = Math.min(Math.max(time - " + delay + ", 0) / 0.5, 1); value + [0, 18 * Math.pow(1 - a, 3)]";
    return t;
}

function buildScene(sceneName, opts) {
    opts = opts || {};
    var W = EC.W, H = EC.H;
    var root = app.project.file.parent.fsName;
    var dir = root + "/" + sceneName;
    var data = readJson(dir + "/events.json");
    var FW = data.width, FH = data.height;
    var PHONE = FH > FW;
    // The footage scale at which the screen is "home", in %: a panel exactly fills the frame
    // (then sits at FULL of it), a phone is PHONE_H tall.
    var BASE = PHONE ? EC.PHONE_H / FH * 100 : W / FW * 100;
    var UI = 75;                             // cursor, rings and callouts are drawn for a 75% screen
    var HOME = PHONE ? [opts.phoneX || EC.PHONE_X, H / 2] : [W / 2, H / 2];
    var BESIDE = !PHONE && opts.beside;      // a still phone scene beside this panel scene
    var events = data.events;

    app.beginUndoGroup("Build " + sceneName);
    // opts.compName lets one capture be built as two comps (a part played fast, a part slow).
    var compName = opts.compName || sceneName;
    removeComp(compName);
    var comp = app.project.items.addComp(compName, W, H, 1, data.duration, data.fps);
    comp.bgColor = EC.BG;
    comp.motionBlur = true;
    try { comp.shutterAngle = 120; } catch (err) {}

    // --- the screen: footage, rounded window matte, shadow, zoom ----------------------------
    var footage = comp.layers.add(findFootage(dir + "/footage.mp4"));
    footage.name = "Screen";
    footage.motionBlur = true;
    var tr = footage.property("ADBE Transform Group");
    var scale = tr.property("ADBE Scale"), pos = tr.property("ADBE Position");

    var current = BESIDE ? { s: BASE * 0.64, p: [740, H / 2] } : framing(null);
    scale.setValue([current.s, current.s]);
    pos.setValue(current.p);
    each(events, function (e) {
        if (e.type !== "zoom") return;
        var next = framing(e);
        var dur = e.duration === undefined ? 0.9 : e.duration;
        if (dur <= 0) {
            // A cut: hold the old framing up to here, the new one from here.
            if (e.t > 0.05) { scale.setValueAtTime(e.t - 0.001, [current.s, current.s]); pos.setValueAtTime(e.t - 0.001, current.p); }
            scale.setValueAtTime(Math.max(e.t, 0), [next.s, next.s]); pos.setValueAtTime(Math.max(e.t, 0), next.p);
        } else {
            scale.setValueAtTime(e.t, [current.s, current.s]); pos.setValueAtTime(e.t, current.p);
            scale.setValueAtTime(e.t + dur, [next.s, next.s]); pos.setValueAtTime(e.t + dur, next.p);
        }
        current = next;
    });
    easeAll(scale); easeAll(pos);
    // Never quite still: a phone floats a few pixels up and down, a panel pushes in very slowly
    // (about 0.3% a second). The drawn cursor, rings and callouts are parented to the screen, so
    // they move with it and stay on their targets.
    if (PHONE) pos.expression = "value + [0, 7 * Math.sin(time * 0.9)]";
    else scale.expression = "var d = 1 + 0.003 * time; [value[0] * d, value[1] * d]";
    frameScreen(footage, FW, FH, PHONE, BASE);

    if (BESIDE) {
        // The phone, still, to the right of the panel. Apart, not overlapping: in Arabic the
        // panel's sidebar (and its name) is on the right.
        var other = readJson(root + "/" + opts.beside + "/events.json");
        var ph = comp.layers.add(findFootage(root + "/" + opts.beside + "/footage.mp4"));
        ph.name = "Phone beside";
        var pbase = 860 / other.height * 100;
        ph.property("ADBE Transform Group").property("ADBE Scale").setValue([pbase, pbase]);
        ph.property("ADBE Transform Group").property("ADBE Position").setValue([1600, H / 2]);
        ph.property("ADBE Transform Group").property("ADBE Position").expression = "value + [0, 7 * Math.sin(time * 0.9 + 1.3)]";
        frameScreen(ph, other.width, other.height, true, pbase);
    }

    // Expression text that keeps a child of the screen the same size on screen at any zoom.
    // KEEP: drawn in footage px, shown as on a 75% screen. SCREEN: drawn in screen px.
    var KEEP = "var k = " + (UI * 100) + " / parent.transform.scale[0];";
    var SCREEN = "var k = 10000 / parent.transform.scale[0];";

    // --- spotlights (under the cursor) ---------------------------------------------------------
    each(pairs("spotlight"), function (s, i) { spotlight(s.box, s.t, s.until, i + 1); });

    // --- click rings ------------------------------------------------------------------------------
    var clicks = filter("click");
    each(clicks, function (e, i) {
        var ring = comp.layers.addShape();
        ring.name = "Click " + (i + 1);
        var g = group(ring);
        g.addProperty("ADBE Vector Shape - Ellipse").property("ADBE Vector Ellipse Size").setValue([56, 56]);
        stroke(g, EC.BLUE, 3);
        adopt(ring, footage);
        setPos(ring, [e.x, e.y]);
        ring.inPoint = e.t;
        ring.outPoint = Math.min(e.t + 0.5, data.duration);
        var rt = ring.property("ADBE Transform Group");
        rt.property("ADBE Scale").expression = KEEP +
            "var d = Math.min((time - inPoint) / 0.45, 1); var g = 0.4 + 0.9 * (1 - Math.pow(1 - d, 3)); [k * g, k * g]";
        rt.property("ADBE Opacity").expression = "70 * (1 - Math.min((time - inPoint) / 0.45, 1))";
    });

    // --- cursor -------------------------------------------------------------------------------------
    var moves = filter("move");
    if (moves.length && PHONE) {
        // A fingertip: a soft grey dot that comes down just before each tap and lifts after it.
        var touch = comp.layers.addShape();
        touch.name = "Touch";
        var tg = group(touch);
        tg.addProperty("ADBE Vector Shape - Ellipse").property("ADBE Vector Ellipse Size").setValue([60, 60]);
        stroke(tg, EC.WHITE, 3);
        var tf = tg.addProperty("ADBE Vector Graphic - Fill");
        tf.property("ADBE Vector Fill Color").setValue(EC.INK);
        tf.property("ADBE Vector Fill Opacity").setValue(30);
        adopt(touch, footage);
        var tpos = touch.property("ADBE Transform Group").property("ADBE Position");
        tpos.setValueAtTime(0, moves[0].from);
        each(moves, function (m) { tpos.setValueAtTime(m.t0, m.from); tpos.setValueAtTime(m.t1, m.to); });
        easeAll(tpos);
        var taps = [];
        each(clicks, function (e) { taps.push(Math.round(e.t * 1000) / 1000); });
        var TAPS = "var c = [" + taps.join(",") + "];";
        touch.property("ADBE Transform Group").property("ADBE Opacity").expression = TAPS +
            "var o = 0; for (var i = 0; i < c.length; i++) { var d = time - c[i];" +
            " if (d > -0.4 && d < 0.45) o = Math.max(o, d < 0 ? Math.min(1, (d + 0.4) / 0.2) : 1 - Math.max(0, (d - 0.2) / 0.25)); }" +
            "90 * o";
        touch.property("ADBE Transform Group").property("ADBE Scale").expression = KEEP + TAPS +
            "var f = 1; for (var i = 0; i < c.length; i++) { var d = time - c[i]; if (d >= 0 && d < 0.25) f = 1 - 0.18 * Math.sin(Math.PI * d / 0.25); }" +
            "[k * f, k * f]";
    } else if (moves.length) {
        var cursor = comp.layers.addShape();
        cursor.name = "Cursor";
        var cg = group(cursor);
        var sh = new Shape();
        sh.vertices = [[0, 0], [0, 34], [8.5, 26.5], [14.5, 40], [20, 37.5], [14, 24.5], [25, 24.5]];
        sh.closed = true;
        cg.addProperty("ADBE Vector Shape - Group").property("ADBE Vector Shape").setValue(sh);
        stroke(cg, EC.WHITE, 2.5);
        fill(cg, EC.INK);
        adopt(cursor, footage);
        cursor.motionBlur = true;
        var cpos = cursor.property("ADBE Transform Group").property("ADBE Position");
        cpos.setValueAtTime(0, moves[0].from);
        each(moves, function (m) { cpos.setValueAtTime(m.t0, m.from); cpos.setValueAtTime(m.t1, m.to); });
        easeAll(cpos);
        var times = [];
        each(clicks, function (e) { times.push(Math.round(e.t * 1000) / 1000); });
        cursor.property("ADBE Transform Group").property("ADBE Scale").expression = KEEP +
            "var c = [" + times.join(",") + "]; var f = 1;" +
            "for (var i = 0; i < c.length; i++) { var d = time - c[i]; if (d >= 0 && d < 0.22) f = 1 - 0.14 * Math.sin(Math.PI * d / 0.22); }" +
            "[k * f, k * f]";
    }

    // --- callouts -----------------------------------------------------------------------------------
    each(pairs("callout"), function (c) { callout(c.box, c.text, c.side, c.t, c.until); });

    // --- title ---------------------------------------------------------------------------------------
    each(filter("title"), function (e) { title(e.text, e.overline, e.t, Math.min(e.t + e.duration, data.duration)); });
    if (opts.title) {
        var ot = opts.title;
        title(ot.text, ot.overline, ot.t || 0, Math.min((ot.t || 0) + ot.duration, data.duration));
    }

    // --- labels (bottom-left) and headlines (beside the phone), from the video's part list ----
    each(opts.labels || [], function (l, i, list) {
        var next = (opts.labels[i + 1] || {}).t;
        stepChip(null, l.text, l.t, next === undefined ? data.duration : next);
    });
    each(opts.headlines || [], function (l, i) {
        if (!l.text) return;             // { t, text: null } just ends the headline before it
        var next = (opts.headlines[i + 1] || {}).t;
        headline(l.text, l.t, next === undefined ? data.duration : next);
    });

    // --- step chip --------------------------------------------------------------------------------
    var steps = filter("step");
    each(steps, function (s, i) {
        if (!s.label) return;
        var tOut = i + 1 < steps.length ? steps[i + 1].t : data.duration;
        stepChip(s.number, s.label, s.t, tOut);
    });

    // --- narration: only sets the timing, unless asked for ----------------------------------
    each(filter("say"), function (e) {
        if (opts.voice) {
            var audio = comp.layers.add(findFootage(root + "/narration/" + data.narration + "/" + e.file));
            audio.name = "Voice: " + e.id;
            audio.startTime = e.t;
            audio.moveToEnd();
        }
        if (opts.captions) captions(e.text, e.t, Math.min(e.t + e.duration + 0.25, data.duration));
    });

    app.endUndoGroup();
    return comp;

    // =====================================================================================
    // The screen's frame: a rounded window with a soft shadow (panel), or a phone body (phone).
    // A soft shadow is stacked faint rounded rects: a Gaussian Blur on a shape layer here spread
    // over the whole frame and greyed the background.
    function frameScreen(layer, fw, fh, phone, base) {
        var k = UI / base;                   // footage px that show as one px of a 75% screen
        var corner = phone ? EC.PHONE_CORNER * 100 / base : EC.CORNER;
        var cx = fw / 2, cy = fh / 2;
        var matte = roundRect(comp, phone ? "Phone screen shape" : "Window shape", fw, fh, corner, EC.WHITE);
        adopt(matte, layer); setPos(matte, [cx, cy]);
        matte.moveBefore(layer);
        layer.setTrackMatte(matte, TrackMatteType.ALPHA);
        var under = layer, ow = fw, oh = fh, oc = corner;
        if (phone) {
            var b = EC.PHONE_BEZEL * 100 / base;
            ow += 2 * b; oh += 2 * b; oc += b;
            var body = roundRect(comp, "Phone body", ow, oh, oc, EC.INK);
            adopt(body, layer); setPos(body, [cx, cy]);
            body.moveAfter(layer);
            under = body;
        }
        var shadow = comp.layers.addShape();
        shadow.name = phone ? "Phone shadow" : "Window shadow";
        for (var ring = 0; ring < 7; ring++) {
            var sg = group(shadow), grow = ring * 10 * k;
            var sr = sg.addProperty("ADBE Vector Shape - Rect");
            sr.property("ADBE Vector Rect Size").setValue([ow + grow * 2, oh + grow * 2]);
            sr.property("ADBE Vector Rect Roundness").setValue(oc + grow);
            var sf = sg.addProperty("ADBE Vector Graphic - Fill");
            sf.property("ADBE Vector Fill Color").setValue([0, 0, 0, 1]);
            sf.property("ADBE Vector Fill Opacity").setValue(phone ? 3 : 2.2);
        }
        adopt(shadow, layer);
        setPos(shadow, [cx, cy + 18 * k]);
        shadow.moveAfter(under);
    }

    function framing(e) {
        if (PHONE) return { s: BASE, p: HOME };   // a phone stays put: no zooms on it
        if (!e || !e.box) {
            return { s: BASE * EC.FULL, p: [W / 2, H / 2] };
        }
        var b = e.box, pad = e.pad || 1.35, max = e.max || 1.6;   // never closer than 1.6x: the viewer sees the whole screen
        var rel = Math.min(FW / (b[2] * pad), FH / (b[3] * pad));
        rel = Math.max(1, Math.min(max, rel));
        var k = BASE / 100 * rel;
        var cx = b[0] + b[2] / 2, cy = b[1] + b[3] / 2;
        var px = W / 2 - (cx - FW / 2) * k, py = H / 2 - (cy - FH / 2) * k;
        var hx = FW / 2 * k, hy = FH / 2 * k;         // keep the screen covering the frame
        px = Math.max(W - hx, Math.min(hx, px));
        py = Math.max(H - hy, Math.min(hy, py));
        return { s: BASE * rel, p: [px, py] };
    }

    // Dim everything but `box`, and draw a blue outline on around it.
    function spotlight(box, tIn, tOut, n) {
        var PAD = 15 * 100 / BASE, RADIUS = 15 * 100 / BASE;   // 15 px on screen
        var w = box[2] + PAD * 2, h = box[3] + PAD * 2, c = [box[0] + box[2] / 2, box[1] + box[3] / 2];

        var dim = comp.layers.addSolid([EC.INK[0], EC.INK[1], EC.INK[2]], "Spotlight dim " + n, W, H, 1);
        var hole = roundRect(comp, "Spotlight hole " + n, w, h, RADIUS, EC.WHITE);
        adopt(hole, footage); setPos(hole, c);
        hole.moveBefore(dim);
        dim.setTrackMatte(hole, TrackMatteType.ALPHA_INVERTED);
        span([dim, hole], tIn, tOut);
        dim.property("ADBE Transform Group").property("ADBE Opacity").expression = fadeExpr(42, 0.35, 0.3);

        var outline = comp.layers.addShape();
        outline.name = "Spotlight outline " + n;
        var g = group(outline);
        var r = g.addProperty("ADBE Vector Shape - Rect");
        r.property("ADBE Vector Rect Size").setValue([w, h]);
        r.property("ADBE Vector Rect Roundness").setValue(RADIUS);
        var st = g.addProperty("ADBE Vector Graphic - Stroke");
        st.property("ADBE Vector Stroke Color").setValue(EC.BLUE);
        st.property("ADBE Vector Stroke Width").expression = "300 / thisLayer.parent.transform.scale[0]"; // 3 px on screen
        var trim = g.addProperty("ADBE Vector Filter - Trim");
        trim.property("ADBE Vector Trim End").expression =
            "var d = Math.min((time - inPoint) / 0.6, 1); 100 * (1 - Math.pow(1 - d, 3))";
        trim.property("ADBE Vector Trim Offset").setValue(-90);
        adopt(outline, footage); setPos(outline, c);
        span([outline], tIn, tOut);
        outline.property("ADBE Transform Group").property("ADBE Opacity").expression = fadeExpr(100, 0.01, 0.3);
    }

    // A dark note beside `box` with a leader line and a dot on the element's edge.
    function callout(box, text, side, tIn, tOut) {
        var anchor = side === "left" ? [box[0], box[1] + box[3] / 2]
                   : side === "top" ? [box[0] + box[2] / 2, box[1]]
                   : side === "bottom" ? [box[0] + box[2] / 2, box[1] + box[3]]
                   : [box[0] + box[2], box[1] + box[3] / 2];
        var dir = side === "left" ? [-1, 0] : side === "top" ? [0, -1] : side === "bottom" ? [0, 1] : [1, 0];
        var LEAD = 56, SIZE = 26, PADX = 20, HEIGHT = 52;

        var pin = comp.layers.addNull();
        pin.name = "Callout: " + text;
        adopt(pin, footage);
        pin.property("ADBE Transform Group").property("ADBE Anchor Point").setValue([0, 0]);
        setPos(pin, anchor);
        // Its children are laid out in screen px at any zoom; pops in from 92%.
        pin.property("ADBE Transform Group").property("ADBE Scale").expression = SCREEN +
            "var d = Math.min((time - inPoint) / 0.25, 1); var g = 0.92 + 0.08 * (1 - Math.pow(1 - d, 3)); [k * g, k * g]";

        var label = textLayer(text, SIZE, EC.WHITE, EC.FONT, "left");
        var r = label.sourceRectAtTime(0, false);
        var tw = r.width, pillW = tw + PADX * 2;
        // Pill centre, in screen px from the anchor.
        var pc = side === "left" ? [-(LEAD + pillW / 2), 0]
               : side === "top" ? [0, -(LEAD + HEIGHT / 2)]
               : side === "bottom" ? [0, LEAD + HEIGHT / 2]
               : [LEAD + pillW / 2, 0];

        var pill = roundRect(comp, "Callout pill", pillW, HEIGHT, HEIGHT / 2, EC.INK);
        var line = comp.layers.addShape();
        line.name = "Callout line";
        var lg = group(line);
        var ls = new Shape();
        ls.vertices = [[dir[0] * 8, dir[1] * 8], [dir[0] * LEAD, dir[1] * LEAD]];
        ls.closed = false;
        lg.addProperty("ADBE Vector Shape - Group").property("ADBE Vector Shape").setValue(ls);
        stroke(lg, EC.INK, 2);
        var dot = comp.layers.addShape();
        dot.name = "Callout dot";
        var dg = group(dot);
        dg.addProperty("ADBE Vector Shape - Ellipse").property("ADBE Vector Ellipse Size").setValue([12, 12]);
        fill(dg, EC.INK);
        stroke(dg, EC.WHITE, 2);

        var parts = [label, pill, line, dot];
        each(parts, function (l) { adopt(l, pin); });
        setPos(pill, pc);
        setPos(line, [0, 0]);
        setPos(dot, [0, 0]);
        setPos(label, [pc[0] - tw / 2 - r.left, pc[1] - r.top - r.height / 2]);
        pill.moveAfter(label);
        span(parts.concat([pin]), tIn, tOut);
        each(parts, function (l) { l.property("ADBE Transform Group").property("ADBE Opacity").expression = fadeExpr(l === pill ? 94 : 100, 0.2, 0.2); });
    }

    // The screen blurs and lightens behind a title that rises in.
    function title(text, overline, tIn, tOut) {
        var frost = comp.layers.addSolid(EC.BG, "Title frost", W, H, 1);
        try { frost.adjustmentLayer = true; } catch (err) {}
        var blur = frost.Effects.addProperty("ADBE Gaussian Blur 2");
        blur.property("ADBE Gaussian Blur 2-0001").expression =
            "var a = Math.min((time - inPoint) / 0.4, 1), b = Math.min((outPoint - time) / 0.35, 1); 24 * Math.max(0, Math.min(a, b))";
        var veil = comp.layers.addSolid(EC.BG, "Title veil", W, H, 1);
        veil.property("ADBE Transform Group").property("ADBE Opacity").expression = fadeExpr(72, 0.4, 0.35);

        var big = textLayer(text, 96, EC.INK, EC.FONT_BOLD, "center");
        setPos(big, [W / 2, H / 2 + 44]);
        var small = textLayer(overline, 30, EC.BLUE, EC.FONT, "center");
        setPos(small, [W / 2, H / 2 - 84]);
        span([frost, veil, big, small], tIn, tOut);
        each([[small, 0.05], [big, 0.15]], function (pair) {
            var t = pair[0].property("ADBE Transform Group"), delay = pair[1];
            t.property("ADBE Opacity").expression =
                "var a = Math.min(Math.max(time - inPoint - " + delay + ", 0) / 0.4, 1), b = Math.min((outPoint - time) / 0.3, 1); 100 * Math.max(0, Math.min(a, b))";
            t.property("ADBE Position").expression =
                "var a = Math.min(Math.max(time - inPoint - " + delay + ", 0) / 0.5, 1); value + [0, 18 * Math.pow(1 - a, 3)]";
        });
    }

    // "Step 2  Choose your profile", small, bottom-left (README: plain text, no coloured badge).
    // A white plate keeps it readable over the screen.
    function stepChip(number, label, tIn, tOut) {
        // A white plate with a thin brand-blue bar on its left edge; the text slides in beside the bar.
        var LEFT = 56, BOTTOM = H - 68, HEIGHT = 56, PADX = 24, GAP = 12, SIZE = 26, BAR = 5;
        var midY = BOTTOM - HEIGHT / 2, parts = [], x = LEFT + PADX + BAR + 6;
        if (number) {
            var n = textLayer("Step " + number, SIZE, EC.BLUE, EC.FONT, "left");
            n.opacityBase = 100;
            parts.push(n);
            var nr = n.sourceRectAtTime(0, false);
            setPos(n, [x - nr.left, midY - nr.top - nr.height / 2]);
            x += nr.width + GAP;
        }
        var l = textLayer(label, SIZE, EC.INK, EC.FONT, "left");
        l.opacityBase = 100;
        var lr = l.sourceRectAtTime(0, false);
        setPos(l, [x - lr.left, midY - lr.top - lr.height / 2]);
        parts.push(l);
        var right = x + lr.width + PADX;
        var pill = roundRect(comp, "Step plate: " + label, right - LEFT, HEIGHT, 14, EC.WHITE);
        setPos(pill, [(LEFT + right) / 2, midY]);
        pill.opacityBase = 97;
        var bar = roundRect(comp, "Step accent", BAR, HEIGHT - 24, BAR / 2, EC.BLUE);
        setPos(bar, [LEFT + PADX / 2 + BAR / 2 + 3, midY]);
        bar.opacityBase = 100;
        bar.moveAfter(parts[0]);
        pill.moveAfter(bar);
        parts.push(bar);
        parts.push(pill);
        span(parts, tIn, tOut);
        each(parts, function (layer) {
            var t = layer.property("ADBE Transform Group");
            t.property("ADBE Opacity").expression = fadeExpr(layer.opacityBase, 0.35, 0.25);
            t.property("ADBE Position").expression = "var a = Math.min((time - inPoint) / 0.5, 1); value + [-28 * Math.pow(1 - a, 3), 0]";
        });
    }

    // A line of large text left of the phone, vertically centred on it; rises in, fades out.
    // Each line is its own layer and rises in a beat after the one above. A line that starts with
    // "*" is set in the brand blue: that is where the headline lands.
    function headline(text, tIn, tOut) {
        var lines = text.split("\r"), LH = 88, top = H / 2 - lines.length * LH / 2;
        for (var i = 0; i < lines.length; i++) {
            var accent = lines[i].charAt(0) === "*";
            var l = textLayer(accent ? lines[i].substring(1) : lines[i], 72, accent ? EC.BLUE : EC.INK, EC.FONT_BOLD, "left");
            var r = l.sourceRectAtTime(0, false);
            setPos(l, [EC.HEAD_X - r.left, top + i * LH + LH / 2 - r.top - r.height / 2]);
            span([l], tIn, tOut);
            var D = 0.08 + i * 0.16, t = l.property("ADBE Transform Group");
            t.property("ADBE Opacity").expression =
                "var a = Math.min(Math.max(time - inPoint - " + D + ", 0) / 0.45, 1), b = Math.min((outPoint - time) / 0.3, 1); 100 * Math.max(0, Math.min(a, b))";
            t.property("ADBE Position").expression =
                "var a = Math.min(Math.max(time - inPoint - " + D + ", 0) / 0.7, 1); value + [0, 34 * Math.pow(1 - a, 3)]";
        }
    }

    // One sentence at a time, bottom centre, each on screen for its share of the line.
    function captions(text, tIn, tOut) {
        var sentences = text.match(/[^.!?]+[.!?]*/g) || [text];
        var chars = 0;
        each(sentences, function (s) { chars += s.length; });
        var t = tIn, span_ = tOut - tIn;
        each(sentences, function (s, i) {
            s = s.replace(/^\s+|\s+$/g, "");
            var d = span_ * (s.length + 1) / (chars + sentences.length);
            caption(s, t, i === sentences.length - 1 ? tOut : t + d);
            t += d;
        });
    }

    function caption(s, tIn, tOut) {
        // Narrower than the frame so it clears the step label bottom-left.
        var SIZE = 34, MAXW = 960, PADX = 24, PADY = 12, BOTTOM = H - 56;
        var tl = textLayer(s, SIZE, EC.WHITE, EC.FONT, "center");
        var r = tl.sourceRectAtTime(0, false);
        if (r.width > MAXW) {
            // Break at the space nearest the middle.
            var mid = Math.floor(s.length / 2), a = s.lastIndexOf(" ", mid), b = s.indexOf(" ", mid);
            var at = a < 0 ? b : b < 0 ? a : (mid - a <= b - mid ? a : b);
            setText(tl, s.substring(0, at) + "\r" + s.substring(at + 1));
            r = tl.sourceRectAtTime(0, false);
        }
        var cw = r.width + PADX * 2, ch = r.height + PADY * 2;
        var cy = BOTTOM - ch / 2;
        setPos(tl, [W / 2 - r.left - r.width / 2, cy - r.top - r.height / 2]);
        var pill = roundRect(comp, "Caption box", cw, ch, 14, EC.INK);
        setPos(pill, [W / 2, cy]);
        pill.moveAfter(tl);
        span([tl, pill], tIn, tOut);
        tl.property("ADBE Transform Group").property("ADBE Opacity").expression = fadeExpr(100, 0.12, 0.12);
        pill.property("ADBE Transform Group").property("ADBE Opacity").expression = fadeExpr(80, 0.12, 0.12);
    }

    // --- small helpers ---------------------------------------------------------------------------
    function textLayer(str, size, color, font, align) {
        var t = comp.layers.addText(str);
        var prop = t.property("ADBE Text Properties").property("ADBE Text Document");
        var doc = prop.value;
        doc.font = font; doc.fontSize = size; doc.fillColor = [color[0], color[1], color[2]];
        doc.applyFill = true; doc.applyStroke = false;
        try {
            doc.justification = align === "center" ? ParagraphJustification.CENTER_JUSTIFY : ParagraphJustification.LEFT_JUSTIFY;
        } catch (err) {}
        prop.setValue(doc);
        return t;
    }
    function setText(t, str) {
        var prop = t.property("ADBE Text Properties").property("ADBE Text Document");
        var doc = prop.value; doc.text = str; prop.setValue(doc);
    }
    function roundRect(c, name, w, h, radius, color) {
        var l = c.layers.addShape();
        l.name = name;
        var g = group(l);
        var r = g.addProperty("ADBE Vector Shape - Rect");
        r.property("ADBE Vector Rect Size").setValue([w, h]);
        r.property("ADBE Vector Rect Roundness").setValue(radius);
        fill(g, color);
        return l;
    }
    function fadeExpr(full, fadeIn, fadeOut) {
        return "var a = Math.min((time - inPoint) / " + fadeIn + ", 1), b = Math.min((outPoint - time) / " + fadeOut + ", 1);" +
            full + " * Math.max(0, Math.min(a, b))";
    }
    function span(layers, tIn, tOut) { each(layers, function (l) { l.inPoint = tIn; l.outPoint = tOut; }); }
    function setPos(l, p) { l.property("ADBE Transform Group").property("ADBE Position").setValue(p); }
    function group(layer) { return layer.property("ADBE Root Vectors Group").addProperty("ADBE Vector Group").property("ADBE Vectors Group"); }
    function stroke(g, c, w) { var s = g.addProperty("ADBE Vector Graphic - Stroke"); s.property("ADBE Vector Stroke Color").setValue(c); s.property("ADBE Vector Stroke Width").setValue(w); }
    function fill(g, c) { g.addProperty("ADBE Vector Graphic - Fill").property("ADBE Vector Fill Color").setValue(c); }
    function filter(type) { var out = []; each(events, function (e) { if (e.type === type) out.push(e); }); return out; }
    // "on" events of a type, each with `until` = the next event of that type (or the end).
    function pairs(type) {
        var list = filter(type), out = [];
        each(list, function (e, i) {
            if (!e.box) return;
            out.push({ box: e.box, text: e.text, side: e.side, t: e.t, until: i + 1 < list.length ? list[i + 1].t : data.duration });
        });
        return out;
    }
    function easeAll(prop) {
        var dims = prop.value.length || 1, ease = [];
        for (var d = 0; d < dims; d++) ease.push(new KeyframeEase(0, 75));
        for (var k = 1; k <= prop.numKeys; k++) {
            try { prop.setTemporalEaseAtKey(k, ease, ease); }
            catch (err) { prop.setInterpolationTypeAtKey(k, KeyframeInterpolationType.BEZIER); }
        }
    }
}

// Parents `child` to `parent` and puts it in the parent's own space. EffectCraft, like
// After Effects' "parent with jump", keeps a layer looking the same when it is parented, so it
// stores a compensating scale (145% under the 69% screen): reset it, as everything here is
// placed in the parent's coordinates.
function adopt(child, parent) {
    child.parent = parent;
    var t = child.property("ADBE Transform Group");
    t.property("ADBE Scale").setValue([100, 100]);
    t.property("ADBE Rotate Z").setValue(0);
}

function findFootage(path) {
    var want = new File(path).fsName.toLowerCase();
    for (var i = 1; i <= app.project.numItems; i++) {
        var it = app.project.item(i);
        if (it.file && it.file.fsName.toLowerCase() === want) return it;
    }
    return app.project.importFile(new ImportOptions(new File(path)));
}

function removeComp(name) {
    for (var i = app.project.numItems; i >= 1; i--) {
        var it = app.project.item(i);
        if (it instanceof CompItem && it.name === name) it.remove();
    }
}

function readJson(path) {
    var f = new File(path);
    if (!f.open("r")) throw new Error("Cannot read " + path);
    var txt = f.read(); f.close();
    return JSON.parse(txt.replace(/^﻿/, ""));
}

function each(list, fn) { for (var i = 0; i < list.length; i++) fn(list[i], i); }
