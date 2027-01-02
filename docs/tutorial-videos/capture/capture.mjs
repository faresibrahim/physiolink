// Scripted capture of the admin panel for the tutorial videos.
//
//   node capture.mjs <scene>        e.g.  node capture.mjs v01-signin
//
// Drives the local panel in Edge (headless), records every painted frame through the
// DevTools screencast, and writes a log of what it did and where (clicks, cursor moves,
// typing, step labels) in the same 1920x1080 coordinates as the footage. EffectCraft
// reads that log to place the cursor, the click rings and the zooms, so nothing is
// keyframed by hand and a scene can be re-shot when the UI changes.
//
// Output: ../out/<scene>/footage.mp4 (30 fps, constant frame rate) and events.json.
// Sign-in details come from demo-credentials.local.json (seed_demo_clinic.py makes it).

import { chromium } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import { mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const creds = JSON.parse(readFileSync(join(HERE, 'demo-credentials.local.json'), 'utf8'));

// Panel scenes: a 1440x810 laptop screen at 2x, 2880x1620 frames. The 1920x1080 video shows
// them at about 61%, so the page reads as a whole screen (text is still about 17 px on the
// video), and there is room to zoom in 1.5x with no loss. (Video 1 and the first video 0
// were shot at 1280x720, which looked too close.)
// Phone scenes (the patient app): a 390x844 phone at 3x, 1170x2532 frames.
const DEVICES = {
  panel: { view: { width: 1440, height: 810 }, scale: 2, context: {} },
  phone: { view: { width: 390, height: 844 }, scale: 3, context: { isMobile: true, hasTouch: true } },
};
const FPS = 30;

// ---------------------------------------------------------------------------------------
// Scenes. Each gets a `shot` helper (below) and runs between "start" and "stop".
// `setup` runs before recording starts and is not in the footage.

// Setup shared by the scenes: English, past the first-visit language screen.
async function toLogin(page) {
  await page.goto(creds.panelUrl + '/Language?returnUrl=%2F');
  await page.getByRole('button', { name: /Continue in English/ }).click();
  await page.waitForURL(/\/Auth\/Login/);
  await page.waitForLoadState('networkidle');
}

async function toProfiles(page) {
  await toLogin(page);
  await page.fill('#Email', creds.clinicEmail);
  await page.fill('#Password', creds.clinicPassword);
  await Promise.all([page.waitForURL(/ProfilePicker|profiles/i), page.click('.auth-submit')]);
  await page.waitForLoadState('networkidle');
}

// Signed in as Omar (therapist), on `path`. language: 'en' | 'ar'.
function asOmar(path, language = 'en') {
  return async page => {
    await page.goto(creds.panelUrl + '/Language?returnUrl=%2F');
    await page.getByRole('button', { name: language === 'ar' ? /المتابعة باللغة العربية/ : /Continue in English/ }).click();
    await page.waitForURL(/\/Auth\/Login/);
    await page.fill('#Email', creds.clinicEmail);
    await page.fill('#Password', creds.clinicPassword);
    await Promise.all([page.waitForURL(/ProfilePicker|profiles/i), page.click('.auth-submit')]);
    await page.click('.pp-tile[data-name="Omar Khalil"]');
    await page.waitForSelector('#pinModal .pin-key', { state: 'visible' });
    for (const digit of creds.therapists['Omar Khalil'].pin) await page.click(`#pinModal .pin-key[data-pin-key="${digit}"]`);
    await page.waitForURL(url => !/ProfilePicker|profiles/i.test(url.pathname));
    await page.goto(creds.panelUrl + path);
    await page.waitForLoadState('networkidle');
    await page.evaluate(() => document.fonts.ready);
  };
}

const MAYA = 'd1000000-0000-4000-8000-000000000302';
const MAYA_NOTE = '6d855986-c3c6-5b54-a841-5e267e3f2136'; // seed_demo_clinic.py: demo_id("note", 0)

// The patient app (Flutter, drawn on a canvas). Its semantics tree gives the page real roles
// and labels, so elements are found as role=button[name=/.../].
async function flutterReady(page) {
  await page.waitForTimeout(2000);
  await page.evaluate(() => document.querySelector('flt-semantics-placeholder')?.click());
  await page.waitForTimeout(600);
}

// Signed in to the app as Maya, on the home screen.
async function asMaya(page) {
  await page.goto(creds.appUrl);
  await flutterReady(page);
  // Flutter's web text fields drop keys that come too fast, or before they have focus.
  await page.getByRole('textbox').first().click();
  await page.waitForTimeout(500);
  await page.keyboard.type(creds.patientUsername, { delay: 90 });
  await page.getByRole('textbox').nth(1).click();
  await page.waitForTimeout(500);
  await page.keyboard.type(creds.patientPassword, { delay: 90 });
  await page.getByRole('button', { name: /log in/i }).click();
  await page.getByRole('heading', { name: /Maya/ }).waitFor({ timeout: 15000 });
  await page.waitForTimeout(1500); // images and the progress ring settle
}

const btn = name => `role=button[name=/${name}/i]`;

// Tomorrow's weekday as the schedule grid writes it ("Fri"), in the clinic's time (UTC+2 in winter).
function tomorrowShort() {
  const d = new Date(Date.now() + (2 + 24) * 3600 * 1000);
  return ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'][d.getUTCDay()];
}

// Each scene follows docs/tutorial-videos/<video>.md: `say` starts a narration line (from
// narration/<video>.json), and `waitSpeech` holds the picture until it has been said.
// Video 0 has no narration: its pace is set by holds. Its scenes must be shot in this order,
// after a fresh `seed_demo_clinic.py`, because each one changes what the next one shows.
const scenes = {
  // 0:00 Cold open. Maya does an exercise: the video plays, she marks it done and rates it.
  'v00-exercise': {
    device: 'phone',
    setup: asMaya,
    async run(s) {
      await s.hold(4.2); // the opening question is asked over the home screen
      await s.click(btn('Wall Squat with Single Leg Lift'), { travel: 0.6, after: 1.0 });
      await s.clickAt(195, 120, 'Play video', { travel: 0.5, after: 0 }); // the play button, mid-video
      await s.hold(3.2);
      await s.click(btn('Mark complete'), { travel: 0.5, after: 1.0 });
      await s.click(btn('Somewhat Easy 4'), { travel: 0.6, after: 0.6 });
      await s.click(btn('Submit Feedback'), { travel: 0.5, after: 1.6 });
    },
  },

  // 0:06 The therapist sees it: Maya's progress, today's log and the effort trend.
  'v00-progress': {
    device: 'panel',
    setup: asOmar(`/Patients/Progress/${MAYA}`),
    async run(s) {
      await s.zoom('full', {}, 0);
      await s.hold(2.4); // the title sits over this
      await s.zoom(['.pp-hero', '.pp-stats'], { pad: 1.2, max: 1.5 }, 1.0);
      await s.hold(0.6);
      await s.spotlight('.pp-stat:has-text("Average effort")');
      await s.callout('.pp-stat:has-text("Average effort")', 'Feels easier than last week', 'bottom');
      await s.hold(2.6);
      await s.callout(null);
      await s.spotlight(null);
      await s.hold(0.4);
    },
  },

  // 0:12 A new exercise from the library, assigned to Maya.
  'v00-assign': {
    device: 'panel',
    setup: asOmar(`/Patients/Detail/${MAYA}`),
    async run(s) {
      await s.hold(0.6);
      await s.click('button:has-text("Assign Exercise")', { after: 0.9 }); // the dialog animates in
      await s.zoom('#assignModal .modal', { pad: 1.35, max: 1.5 });
      await s.click('#exercisePickerControl', { after: 0.5 });
      await s.typeInto('#exercisePickerSearch', 'stance', { delay: 90 }); // the ankle balance exercises
      await s.hold(0.5);
      await s.click('.picker-option[data-name="Single Leg Stance with Arms Crossed"] .picker-option-select', { after: 0.7 });
      await s.click('#Reps', { after: 0.2 });
      await s.page.keyboard.press('Control+A');
      await s.page.keyboard.type('8', { delay: 120 });
      await s.hold(0.5);
      const row = 'tr:has(.dt-name:text-is("Single Leg Stance with Arms Crossed"))';
      await s.click('#assignModal button[type="submit"]', { after: 0.2 });
      await s.page.waitForSelector(row, { state: 'attached', timeout: 15000 }); // the page reloads with it
      await s.zoom('full');
      await s.settle();
      await s.scrollTo(row);
      await s.spotlight(row);
      await s.hold(1.8);
      await s.spotlight(null);
    },
  },

  // 0:22 On her phone: the new exercise is in today's list.
  'v00-plan': {
    device: 'phone',
    setup: asMaya,
    async run(s) {
      // The Exercises tab lists the whole plan under a fixed title, so the phone looks the same
      // as in the opening shot (no scrolling, nothing cut off at the top).
      await s.hold(0.8);
      await s.click(btn('^Exercises$'), { travel: 0.6, after: 1.4 });
      await s.spotlight(btn('Single Leg Stance'));
      await s.hold(2.2);
      await s.spotlight(null);
      await s.click(btn('Single Leg Stance'), { travel: 0.5, after: 2.4 });
    },
  },

  // Omar sets up his week: he opens tomorrow's 10:00, 11:00 and 15:00. Patients assigned to him
  // see exactly these on their phones (the next scene).
  'v00-schedule': {
    device: 'panel',
    setup: asOmar('/Therapists/Schedule/d1000000-0000-4000-8000-0000000000a1'),
    async run(s) {
      const day = tomorrowShort();
      await s.hold(1.6); // the empty grid
      for (const hour of ['10:00', '11:00', '15:00']) {
        await s.click(`button[aria-label="Open a slot on ${day} ${hour}"]`, { travel: 0.7, after: 0.4, waitFor: () => true });
        await s.settle();
      }
      const mine = `button[aria-label^="Withdraw the open slot on ${day}"]`;
      await s.spotlight(mine);
      await s.hold(2.4);
      await s.spotlight(null);
      await s.hold(0.4);
    },
  },

  // 0:30 She books a visit from Omar's open slots.
  'v00-book': {
    device: 'phone',
    setup: asMaya,
    async run(s) {
      await s.hold(0.8);
      await s.click(btn('^Appointments$'), { travel: 0.6, after: 1.2 });
      await s.click(btn('Book a session'), { travel: 0.5, after: 1.4 });
      await s.click(btn('^10:00 AM$'), { travel: 0.6, after: 1.0 });
      await s.click(btn('Request this slot'), { travel: 0.5, after: 2.0 });
    },
  },

  // 0:40 Omar accepts the request; it is on the week's appointments.
  'v00-accept': {
    device: 'panel',
    setup: asOmar('/Appointments/Requests'),
    async run(s) {
      await s.hold(0.8);
      await s.zoom('table tbody tr:has-text("Maya")', { pad: 1.5 });
      await s.click('tr:has-text("Maya") button:has-text("Accept")', { after: 0.4, waitFor: () => true });
      await s.settle();
      await s.click('a[href="/Appointments"]', { waitFor: /\/Appointments$/ });
      await s.zoom('full');
      await s.settle();
      await s.spotlight('table tbody tr:has-text("Maya")');
      await s.hold(2.0);
      await s.spotlight(null);
    },
  },

  // 0:46 Today's SOAP note for Maya, signed.
  'v00-note': {
    device: 'panel',
    setup: asOmar(`/ClinicalNote/Edit/${MAYA_NOTE}`),
    async run(s) {
      // The note is a blank draft. Omar fills in each tab, which replaces the paper form.
      const type = (selector, text) => s.typeInto(selector, text, { delay: 26 });
      const tab = name => s.click(`.cn-tab[data-cn-tab="${name}"]`, { travel: 0.5, after: 0.6 });
      const choose = async (selector, value) => { // a <select>: its popup is not drawn in the video
        await s.hover(selector, 0.3, 0.5);
        await s.page.selectOption(selector, value);
        await s.hold(0.5);
      };
      await s.hold(1.2);
      // Subjective
      await type('#cnf_patient_report', 'Ankle feels more stable. Managed stairs without the brace this week.');
      const vas = await s.page.locator('#cnf_pain_vas input[type="range"]').boundingBox();
      await s.clickAt(vas.x + vas.width * 0.2, vas.y + vas.height / 2, 'VAS 2', { travel: 0.6, after: 0.5 });
      await choose('#cnf_hep_adherence', 'full');
      // Objective
      await tab('objective');
      await s.click('#cnf_interventions_provided .cn-chip >> nth=0', { after: 0.3 });
      await s.click('#cnf_interventions_provided .cn-chip >> nth=2', { after: 0.3 });
      await type('#cnf_treatment_details', 'Joint mobilisation, balance work on foam, calf raises.');
      // Assessment
      await tab('assessment');
      await choose('#cnf_progress_toward_goals', 'improving');
      await type('#cnf_response_to_treatment', 'Good. Less swelling after exercise, single leg stance 25 s.');
      // Plan: the home exercises fill in by themselves from the patient's plan.
      await tab('plan');
      await type('#cnf_next_session_plan', 'Progress to single leg balance with eyes closed, start hopping drills.');
      await s.hold(1.4);
      await s.click('#cnSignOpen', { after: 0.8 });
      await s.zoom('.modal:has(#cnSignSubmit)', { pad: 1.5, max: 1.6 });
      await s.hold(0.6);
      await s.click('label.cn-check:has(#cnAttest)', { after: 0.5 }); // "I confirm this note is accurate and complete."
      await s.click('#cnSignSubmit', { waitFor: url => !/\/ClinicalNote\/Edit\//.test(url.pathname) });
      await s.zoom('full');
      await s.settle();
      await s.hold(1.8);
    },
  },

  // 0:52 The same two screens in Arabic.
  'v00-arabic-panel': {
    device: 'panel',
    setup: asOmar(`/Patients/Progress/${MAYA}`, 'ar'),
    async run(s) { await s.hold(4.5); },
  },
  'v00-arabic-app': {
    device: 'phone',
    setup: async page => {
      await asMaya(page);
      await page.getByRole('button', { name: /^Profile$/ }).click();
      await page.waitForTimeout(1200);
      await page.getByRole('button', { name: /^Language/ }).click(); // "Language English"
      await page.waitForTimeout(1000);
      await page.getByRole('button', { name: 'العربية', exact: true }).click();
      await page.waitForTimeout(1500);
      // Back to the home screen, now in Arabic: the first tab of the bottom bar.
      await page.getByRole('button', { name: /^(الرئيسية|Home)$/ }).first().click();
      await page.waitForTimeout(1800);
    },
    async run(s) { await s.hold(4.5); },
  },

  // Video 1, 0:00-0:07. Cold open on the profile screen, then the title.
  'v01-open': {
    narration: 'v01-getting-started',
    setup: toProfiles,
    async run(s) {
      await s.zoom('.pp-tile', { pad: 1.9 }, 0); // already framed when the video starts
      await s.say('open');
      await s.hover('.pp-tile[data-name="Lina Saleh"]', 0.3, 1.1);
      await s.hover('.pp-tile[data-name="Omar Khalil"]', 0.3, 0.9);
      await s.title('Getting started', 'PhysioLink tutorial 1', 2.0);
      await s.waitSpeech(0.4);
    },
  },

  // Video 1, 0:07-0:55: clinic sign-in, choose a profile, PIN, land on your patients.
  'v01-signin': {
    narration: 'v01-getting-started',
    setup: toLogin,
    async run(s) {
      await s.hold(0.5);
      await s.step('1', 'Clinic sign-in');
      await s.zoom('.auth-form', { pad: 1.3 });
      await s.say('clinic-login');
      await s.hold(1.0);
      await s.callout('#Email', 'Same login for all staff', 'right');
      await s.typeInto('#Email', creds.clinicEmail);
      await s.typeInto('#Password', creds.clinicPassword, { delay: 45 });
      await s.waitSpeech(0.2);
      await s.callout(null);
      await s.click('.auth-submit', { waitFor: /\/ProfilePicker|\/profiles/i });
      await s.settle();
      await s.zoom('.pp-tile', { pad: 1.7 }); // the title is a full-width block; frame the tiles

      await s.step('2', 'Choose your profile');
      await s.say('profiles');
      await s.hover('.pp-tile[data-name="Lina Saleh"]', 0.5);
      await s.hover('.pp-tile[data-name="Yousef Darwish"]', 0.5);
      await s.spotlight('.pp-tile[data-name="Omar Khalil"]');
      await s.waitSpeech(0.2);
      await s.click('.pp-tile[data-name="Omar Khalil"]');
      await s.spotlight(null);
      await s.page.waitForSelector('#pinModal .pin-key', { state: 'visible' });
      await s.hold(0.3);
      await s.zoom('#pinModal .pin-modal', { pad: 1.25 });

      await s.say('pin');
      await s.hold(1.8); // "Then your six-digit PIN." before the first key
      const pin = creds.therapists['Omar Khalil'].pin;
      for (const [i, digit] of [...pin].entries()) {
        const last = i === pin.length - 1;
        if (last) await s.waitSpeech(0.1);
        await s.click(`#pinModal .pin-key[data-pin-key="${digit}"]`, {
          label: 'PIN key', // the log must not spell out the PIN
          ...(last ? { waitFor: url => !/ProfilePicker|profiles/i.test(url.pathname) } : { travel: 0.32, after: 0.18 }),
        });
      }
      await s.zoom('full'); // as the page changes, not after it has settled
      await s.step(null, null);
      await s.say('in');
      await s.settle();
      await s.waitSpeech(0.3);

      await s.click('a[href="/Patients"]', { waitFor: /\/Patients/ });
      await s.settle();
      await s.zoom(['.dt-table', '.dt-footer'], { pad: 1.6 }); // room around it for the dim to show
      await s.step(null, 'Your patients only');
      await s.say('own-patients');
      await s.hold(0.8);
      await s.spotlight('.dt-table tbody');
      await s.callout('.dt-count', "Omar's 4 of the clinic's 9", 'right');
      await s.waitSpeech(1.4);
      await s.callout(null);
      await s.spotlight(null);
      await s.hold(0.6);
    },
  },
};

// ---------------------------------------------------------------------------------------

const sceneName = process.argv[2];
const scene = scenes[sceneName];
if (!scene) {
  console.error(`Unknown scene "${sceneName}". Scenes: ${Object.keys(scenes).join(', ')}`);
  process.exit(1);
}

const outDir = join(HERE, '..', 'out', sceneName);
const framesDir = join(outDir, 'frames');
// Empty the folder rather than delete it: a shell sitting in it would block that on Windows.
mkdirSync(outDir, { recursive: true });
for (const name of readdirSync(outDir)) rmSync(join(outDir, name), { recursive: true, force: true });
mkdirSync(framesDir, { recursive: true });

// Narration line lengths come from the draft (or final) voice: narration/make-draft-voice.ps1.
const narration = new Map();
if (scene.narration) {
  const linesFile = join(HERE, '..', 'out', 'narration', scene.narration, 'lines.json');
  const parsed = JSON.parse(readFileSync(linesFile, 'utf8').replace(/^﻿/, ''));
  for (const line of parsed.lines) narration.set(line.id, line);
}
let speechEnd = 0;

const device = DEVICES[scene.device ?? 'panel'];
const VIEW = device.view;
const SCALE = device.scale;
const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--autoplay-policy=no-user-gesture-required'] });
const context = await browser.newContext({ viewport: VIEW, deviceScaleFactor: SCALE, locale: 'en-GB', ...device.context });
// Only the local stack: nothing a capture does may reach a hosted PhysioLink.
await context.route(url => /railway\.app|vercel\.app|physiolink/i.test(url.host) && !/^localhost/.test(url.host),
  route => { console.error(`Blocked ${route.request().url()}`); return route.abort(); });
const page = await context.newPage();
await scene.setup(page);

// --- recording -------------------------------------------------------------------------
const cdp = await context.newCDPSession(page);
const frames = []; // { file, t } t = seconds since start
const events = [];
let start = 0;
let cursor = scene.device === 'phone'
  ? { x: VIEW.width * 0.7, y: VIEW.height * 0.92 } // a thumb resting low on the screen
  : { x: VIEW.width / 2, y: VIEW.height * 0.62 }; // CSS px; off to the side of the form
let frameNo = 0;
const pending = [];

cdp.on('Page.screencastFrame', ({ data, metadata, sessionId }) => {
  const file = `f${String(++frameNo).padStart(5, '0')}.png`;
  pending.push(new Promise(resolve => {
    writeFileSync(join(framesDir, file), Buffer.from(data, 'base64'));
    resolve();
  }));
  frames.push({ file, t: metadata.timestamp - start });
  cdp.send('Page.screencastFrameAck', { sessionId }).catch(() => {});
});

const now = () => Date.now() / 1000 - start;
const px = v => Math.round(v * SCALE); // CSS px -> footage px
const sleep = s => new Promise(r => setTimeout(r, s * 1000));

async function boxOf(selector) {
  const el = page.locator(selector).first();
  await el.waitFor({ state: 'visible' });
  await el.scrollIntoViewIfNeeded(); // e.g. an option further down a scrolling list
  await sleep(0.15);
  const b = await el.boundingBox();
  return { el, b, box: [px(b.x), px(b.y), px(b.width), px(b.height)], centre: { x: b.x + b.width / 2, y: b.y + b.height / 2 } };
}

// The box around every visible match of every selector, in footage px.
async function unionBox(target) {
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  for (const selector of [].concat(target)) {
    await page.locator(selector).first().waitFor({ state: 'visible' });
    for (const el of await page.locator(selector).all()) {
      const b = await el.boundingBox();
      if (!b || !(await el.isVisible())) continue;
      x0 = Math.min(x0, b.x); y0 = Math.min(y0, b.y);
      x1 = Math.max(x1, b.x + b.width); y1 = Math.max(y1, b.y + b.height);
    }
  }
  return [px(x0), px(y0), px(x1 - x0), px(y1 - y0)];
}

// Moves the real mouse (so hover styles show) and logs the move for the drawn cursor.
async function moveTo(target, travel = 0.6) {
  const from = { ...cursor };
  const t0 = now();
  const steps = Math.max(2, Math.round(travel * 60));
  for (let i = 1; i <= steps; i++) {
    const k = i / steps;
    const e = k < 0.5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2; // ease in-out
    await page.mouse.move(from.x + (target.x - from.x) * e, from.y + (target.y - from.y) * e);
    await sleep(travel / steps);
  }
  cursor = { ...target };
  events.push({ type: 'move', t0, t1: now(), from: [px(from.x), px(from.y)], to: [px(target.x), px(target.y)] });
}

function urlMatches(waitFor) {
  return typeof waitFor === 'function' ? waitFor : url => waitFor.test(url.pathname);
}

const shot = {
  page,
  hold: sleep,
  // A step label in the corner. number: '1', '2'... or null for a plain note.
  // step(null, null) only ends the label before it.
  async step(number, label) { events.push({ type: 'step', t: now(), number, label }); },
  // Where the video should frame: 'full', or what the selectors match, zoomed to fit with
  // room around it. duration: how long the move takes (0 = a cut).
  async zoom(target, { pad = 1.35, max = 2 } = {}, duration = 0.9) {
    if (target === 'full') { events.push({ type: 'zoom', t: now(), box: null, duration }); return; }
    events.push({ type: 'zoom', t: now(), box: await unionBox(target), pad, max, duration });
  },
  // Starts a narration line; the picture keeps moving while it is spoken. A line never
  // starts before the one before it has finished.
  async say(id) {
    const line = narration.get(id);
    if (!line) throw new Error(`No narration line "${id}"`);
    if (now() < speechEnd) await sleep(speechEnd - now());
    const t = now();
    events.push({ type: 'say', t, id, text: line.text, file: line.file, duration: line.duration });
    speechEnd = t + line.duration + 0.3; // a breath between lines
  },
  // Holds the picture until the current line has been said, plus `extra` seconds.
  async waitSpeech(extra = 0) { const left = speechEnd - now() + extra; if (left > 0) await sleep(left); },
  // A title card over the footage for `duration` seconds.
  async title(text, overline, duration = 1.8) {
    events.push({ type: 'title', t: now(), text, overline, duration });
    await sleep(duration);
  },
  // Dims everything but what the selectors match. spotlight(null) lifts it.
  async spotlight(target) { events.push({ type: 'spotlight', t: now(), box: target ? await unionBox(target) : null }); },
  // A short note pointing at an element, on side 'right' | 'left' | 'top' | 'bottom'. callout(null) removes it.
  async callout(target, text, side = 'right') {
    events.push({ type: 'callout', t: now(), box: target ? await unionBox(target) : null, text, side });
  },
  async hover(selector, pause = 0.4, travel = 0.6) {
    const { centre, box } = await boxOf(selector);
    await moveTo(centre, travel);
    events.push({ type: 'hover', t: now(), box });
    await sleep(pause);
  },
  async click(selector, { travel = 0.6, after = 0.3, waitFor, label } = {}) {
    const { centre, box } = await boxOf(selector);
    await moveTo(centre, travel);
    await sleep(0.12); // a beat before the click, so the eye catches up
    events.push({ type: 'click', t: now(), x: px(centre.x), y: px(centre.y), box, target: label ?? selector });
    if (waitFor) {
      await Promise.all([page.waitForURL(urlMatches(waitFor), { timeout: 15000 }), page.mouse.click(centre.x, centre.y)]);
    } else {
      await page.mouse.click(centre.x, centre.y);
    }
    await sleep(after);
  },
  // Scrolls the page smoothly until the element sits in the middle of the screen.
  // Scrolls by `dy` with the real pointer over (x, y): Flutter scrolls what is under the pointer.
  // The drawn cursor is not moved; the video shows the page moving only.
  async wheelAt(x, y, dy) {
    await page.mouse.move(x, y);
    await page.mouse.wheel(0, dy);
    await sleep(0.6);
  },
  async scrollTo(selector) {
    await page.locator(selector).first().evaluate(e => e.scrollIntoView({ behavior: 'smooth', block: 'center' }));
    await sleep(0.9);
  },
  // A click at a point (CSS px), for targets a selector cannot name well.
  async clickAt(x, y, label, { travel = 0.6, after = 0.3, waitFor } = {}) {
    await moveTo({ x, y }, travel);
    await sleep(0.12);
    events.push({ type: 'click', t: now(), x: px(x), y: px(y), box: null, target: label });
    if (waitFor) await Promise.all([page.waitForURL(urlMatches(waitFor), { timeout: 15000 }), page.mouse.click(x, y)]);
    else await page.mouse.click(x, y);
    await sleep(after);
  },
  async typeInto(selector, text, { delay = 70 } = {}) {
    const { centre, box } = await boxOf(selector);
    await moveTo(centre);
    await sleep(0.1);
    events.push({ type: 'click', t: now(), x: px(centre.x), y: px(centre.y), box, target: selector });
    await page.mouse.click(centre.x, centre.y);
    const t0 = now();
    await page.keyboard.type(text, { delay });
    events.push({ type: 'type', t0, t1: now(), box, target: selector, length: text.length });
    await sleep(0.25);
  },
  // Waits for the page to stop moving (fonts, transitions) after a navigation.
  async settle() {
    await page.waitForLoadState('networkidle').catch(() => {});
    await page.evaluate(() => document.fonts.ready);
    await sleep(0.4);
  },
};

start = Date.now() / 1000;
await cdp.send('Page.startScreencast', { format: 'png', maxWidth: px(VIEW.width), maxHeight: px(VIEW.height), everyNthFrame: 1 });
// Headless only paints on change: nudge one paint so frame 1 is the opening state.
await page.mouse.move(cursor.x, cursor.y);
try {
  await scene.run(shot);
} catch (err) {
  await page.screenshot({ path: join(outDir, 'failed.png') }).catch(() => {});
  console.error(`Failed at ${now().toFixed(1)} s; the screen then is in ${join(outDir, 'failed.png')}`);
  throw err;
} finally {
  var duration = now();
  await cdp.send('Page.stopScreencast').catch(() => {});
  await Promise.all(pending);
  await browser.close();
}

if (frames.length === 0) throw new Error('No frames were captured.');

// --- frames -> constant 30 fps video ---------------------------------------------------
// The screencast sends a frame only when something repaints, so each frame is held until
// the next one arrives (concat demuxer durations), then resampled to 30 fps.
frames.sort((a, b) => a.t - b.t);
frames[0].t = 0;
const lines = ['ffconcat version 1.0'];
frames.forEach((f, i) => {
  const next = i + 1 < frames.length ? frames[i + 1].t : duration;
  lines.push(`file 'frames/${f.file}'`, `duration ${Math.max(next - f.t, 1 / 240).toFixed(4)}`);
});
lines.push(`file 'frames/${frames[frames.length - 1].file}'`);
writeFileSync(join(outDir, 'frames.ffconcat'), lines.join('\n'));

execFileSync('ffmpeg', [
  '-y', '-loglevel', 'error',
  '-f', 'concat', '-safe', '0', '-i', 'frames.ffconcat',
  '-vf', `scale=${px(VIEW.width)}:${px(VIEW.height)}:flags=lanczos,fps=${FPS}`,
  '-c:v', 'libx264', '-preset', 'slow', '-crf', '14', '-pix_fmt', 'yuv420p', '-movflags', '+faststart',
  'footage.mp4',
], { cwd: outDir, stdio: 'inherit' });

writeFileSync(join(outDir, 'events.json'), JSON.stringify({
  scene: sceneName, narration: scene.narration ?? null, device: scene.device ?? 'panel',
  width: px(VIEW.width), height: px(VIEW.height), fps: FPS,
  duration: Number(duration.toFixed(3)), events,
}, null, 2));

rmSync(framesDir, { recursive: true, force: true });
console.log(`${sceneName}: ${frames.length} frames, ${duration.toFixed(1)} s -> ${join(outDir, 'footage.mp4')}`);
