# PhysioLink — Brochure Design System

> **For the AI designer reading this:** this file is the single source of truth for the PhysioLink brand.
> Use only the colors, fonts, spacing and rules below. If something isn't covered, choose the calmer,
> simpler, more clinical option. Never invent features, statistics, testimonials or certifications. Use
> only the product facts in §11.

---

## 1. Brand at a glance

| | |
|---|---|
| **Product** | PhysioLink: a physiotherapy clinic platform. A patient mobile app plus a web admin panel for clinic staff. |
| **Owner** | MoveLink Ltd. |
| **One-liner** | Your therapist's plan, in your pocket. |
| **Promise** | Patients stay on track between visits. Clinics see who is actually doing their exercises. |
| **Personality** | Calm · clinical · trustworthy · encouraging · modern. Never loud, never "gym bro", never gimmicky. |
| **Visual feel** | Clean iOS-style surfaces, lots of white and soft grey, one confident brand blue, green for progress. Flat, airy, rounded. |
| **Languages** | English and Arabic (full RTL). The brochure may be EN, AR, or bilingual. |

---

## 2. Logo

**The mark:** an abstract human figure in motion. A round head dot sits above two curved, blade-like strokes that form a flowing S-shaped body, with a stethoscope at its base. Single color, brand blue `#004AAD`.

**Wordmark:** "PhysioLink" in **DM Sans Bold**, written as one word in camel case (capital P, capital L). Never "Physio Link", "Physiolink" or "PHYSIOLINK".

**Lockups**
- **Horizontal (default):** the mark on the left, the wordmark on the right, vertically centered. The gap between them is about 0.4× the mark's height. The wordmark cap height is about 45% of the mark's height.
- **Stacked:** the mark centered above the wordmark. Use it on covers and narrow panels.
- **Mark alone:** use it as an app icon, a watermark or a back-panel stamp, only once the full name appears elsewhere on the piece.

**Color versions**
| Version | Use on |
|---|---|
| Blue mark `#004AAD` + near-black wordmark `#323232` | White or light grey backgrounds (default) |
| All-white mark + wordmark | Brand blue, navy or photo backgrounds |

**Rules**
- Clear space on all sides is at least the height of the head dot.
- Minimum size: mark 10 mm tall in print, 32 px on screen.
- Don't recolor it (no green, no gradients), stretch it, rotate it, outline it, add a shadow, or put it on a busy photo without a solid or darkened area behind it.

**Asset files in this repo**
- `Backend/PhysioLink.AdminPanel/wwwroot/images/physiolink_logo.svg`: blue mark
- `Backend/PhysioLink.AdminPanel/wwwroot/images/physiolink_logo_white.svg`: white mark
- `Frontend/assets/icon/icon.png`: 1024 px app icon (blue mark on white)

---

## 3. Color

Brand colors are identity: use them exactly. CMYK values are mathematical conversions, so **confirm them with the printer's ICC profile and a printed proof** before a large run. Pantone matches are approximate.

### 3.1 Core palette

| Token | HEX | RGB | CMYK (approx.) | Role |
|---|---|---|---|---|
| **Brand Blue** | `#004AAD` | 0 74 173 | 100 57 0 32 | Primary. Headlines on light, CTAs, key shapes, logo. Closest Pantone ≈ 293 C / 2935 C. |
| **Bright Blue** | `#0062D9` | 0 98 217 | 100 55 0 15 | Only as the end stop of the hero gradient. |
| **Blue Tint** | `#E8F0FE` | 232 240 254 | 9 6 0 0 | Soft panels, icon circles, highlight boxes. |
| **Progress Green** | `#4CAF82` | 76 175 130 | 57 0 26 31 | Secondary accent: success, progress, "done", streaks. |
| **Green Tint** | `#E8F5EE` | 232 245 238 | 5 0 3 4 | Soft panels behind green content and badges. |
| **Deep Navy** | `#0A1C38` | 10 28 56 | 82 50 0 78 | Dark sections (clinic/B2B pages), back cover. |
| **Navy Lift** | `#10305F` | 16 48 95 | 83 50 0 63 | End stop of the navy gradient. |

### 3.2 Neutrals

| Token | HEX | CMYK (approx.) | Role |
|---|---|---|---|
| **Ink** | `#323232` | 0 0 0 80 | All body text and headings on light. **Never use pure black `#000`.** |
| **Muted** | `#636A74` | 15 9 0 55 | Captions, secondary text, footnotes. |
| **Canvas** | `#F2F2F7` | 2 2 0 3 | Page background tint, alternating sections. |
| **Surface** | `#FFFFFF` | 0 0 0 0 | Cards and main paper color. |
| **Hairline** | `#E5E5EA` | 3 2 0 8 | Dividers, card outlines (0.5–0.75 pt). |

### 3.3 Supporting colors (use sparingly, for meaning only)

| Token | HEX | Meaning |
|---|---|---|
| Amber `#F59E0B` (tint `#FFF8E6`) | Warning / "requested" / streak flame icon |
| Red `#FF3B30` (tint `#FFEEED`) | Only for errors or cancellations in UI mockups. Avoid in marketing copy. |

### 3.4 Gradients (the only two allowed)
- **Hero Blue:** `#004AAD` → `#0062D9`, 135° (top-left to bottom-right). Patient-facing hero bands and the cover.
- **Clinic Navy:** `#0A1C38` → `#10305F`, 135°. Clinic and B2B sections.

No rainbow, purple, teal or neon gradients. No gradient on text.

### 3.5 Proportion

Aim for about **60% white/Canvas · 25% Brand Blue (or Navy on the clinic side) · 10% Ink text · 5% Green accents.**
Use green as a highlight, never as a main background.

### 3.6 Contrast
- Body text is Ink on white/Canvas, or white on Brand Blue/Navy.
- **Don't put white text on Progress Green** (it fails contrast). On green, use Ink or dark green `#2C7A4F`.
- Muted text only on white or Canvas, never on Blue Tint.

---

## 4. Typography

### 4.1 Typefaces (both free, on Google Fonts)

| Script | Font | Weights |
|---|---|---|
| Latin | **DM Sans** | 400 Regular · 500 Medium · 600 SemiBold · 700 Bold |
| Arabic | **IBM Plex Sans Arabic** | 400 · 500 · 600 · 700 |

Don't substitute other fonts. Don't use a serif, script or condensed font. Never go above weight 700 (no Black or Extra Bold).

### 4.2 Print type scale (all sizes are multiples of 2)

| Style | Size / leading | Weight | Color | Use |
|---|---|---|---|---|
| Display | 56 / 60 pt | Bold 700, tracking −1% | Brand Blue or White | Cover headline only |
| H1 | 40 / 44 pt | Bold 700, tracking −1% | Ink, Brand Blue or White | Panel or page headline |
| H2 | 28 / 34 pt | Bold 700 | Ink or White | Section titles |
| H3 | 20 / 26 pt | SemiBold 600 | Ink | Feature titles, card titles |
| Lead | 14 / 20 pt | Regular 400 | Ink | Intro paragraph under a headline |
| Body | 10 / 15 pt | Regular 400 | Ink | Running text |
| Label | 10 / 14 pt | SemiBold 600 | Brand Blue | Small eyebrow above headlines (sentence case) |
| Caption | 8 / 12 pt | Regular 400 | Muted | Footnotes, legal, URLs |
| Stat number | 40 pt | Bold 700 | Brand Blue | Big numbers in stat cards |

Body text never goes below 8 pt. For Arabic, add about +2 pt to body and caption sizes and about +10% leading.

### 4.3 Rules
- **Sentence case everywhere**: headlines, labels, buttons. No ALL CAPS and no letter-spaced caps.
- Left-align text (right-align for Arabic). Don't justify text. Center only short cover lines.
- One headline per panel. Keep headlines to 8 words or fewer.
- Keep line length to 45–70 characters.

---

## 5. Layout & spacing

### 5.1 Grid
- Use an **8-point spacing system**. Every gap, margin and padding is one of: **4 · 8 · 16 · 24 · 32 · 48 · 64 pt** (4 is a sparing half-step).
- **A4 single page:** 12 columns, 6 mm gutters, 15 mm outer margins.
- **A4 tri-fold (3 × 99 mm panels):** each panel has 10 mm inner margins and its own 4-column grid.
- **A5 bi-fold:** 6 columns, 5 mm gutters, 12 mm margins.
- Bleed is 3 mm. Keep text and logos at least 5 mm inside the trim.

### 5.2 Rhythm
- Use generous white space; it signals "clinical" and "trustworthy". When in doubt, add space instead of content.
- Gaps between sections are 48–64 pt. Gaps between elements inside a card are 8–16 pt.
- Have one clear focal point per panel.

---

## 6. Shapes, surfaces & elevation

| Element | Spec |
|---|---|
| Corner radius | Chips/badges **8** · buttons **12** · cards **16** · hero bands **20** · pills **fully rounded**. Scale proportionally in print (16 px ≈ 4 mm on A4). |
| Cards | White on a Canvas background, a 0.75 pt Hairline outline **or** a very soft shadow. Never both, and never a heavy drop shadow. |
| Hero band | A rounded rectangle with the Hero Blue gradient and a soft blue glow below it (`#004AAD` at 28%, blur 24, y-offset 8). |
| Flat by default | No bevels, glossy effects, 3D, glassmorphism or skeuomorphism. |
| Decorative motifs (optional, subtle) | (a) a soft dot grid in Brand Blue at about 16% opacity, fading out at the edges; (b) a large soft radial glow, blue or green, at 30–50% opacity behind a device mockup; (c) a thin ECG/heartbeat line in Brand Blue as a divider. Use at most one motif per spread. |

---

## 7. Signature components (reuse these; they come from the real app)

1. **Greeting hero band:** a Hero Blue gradient rounded rectangle. A small date line in white at 70% opacity sits above a large white headline. In the app it reads "Good evening, Ziad"; in the brochure use a headline such as "Your recovery, one day at a time."
2. **Stat strip:** one white card split into 3 cells by thin vertical hairlines. Each cell has a small colored icon and a big number on top, with a muted label below (e.g. *0/2 Exercises · today*, *🔥 5 Streak · days*, *📅 Thu Next appointment*). Icon colors: blue for exercises, amber for streak, green for appointments.
3. **Exercise card:** a white card. On the left is a Blue Tint circle with a blue ▶ play icon. In the middle is the exercise name (H3), with *3 sets · 10 reps · 10 min* below it in Muted with small line icons. On the right is a green-tint pill reading "Easy", then a chevron ›.
4. **Weekly progress row:** 7 circles labeled M T W T F S S. Completed or current days are solid Brand Blue with a white letter; the others are light grey outlined circles.
5. **Effort rating scale:** a 1–10 row of pill chips. Use it to illustrate the "rate how hard it felt" feature.
6. **Status badge:** a small pill with a tinted background and darker text, e.g. a green "● Active" or an amber "Requested".
7. **CTA button:** solid Brand Blue, 12 radius, white SemiBold label, sentence case. **Use only one solid-blue CTA per panel.** Secondary actions are a Blue Tint fill with blue text.
8. **Clinic dashboard header** (B2B side): the Clinic Navy gradient band with the white headline "Here's what's happening at your clinic today." and a row of four white stat cards below it (*Total patients · Active assignments · Today's appointments · Therapists*).

---

## 8. Iconography
- Use **outline (line) icons**: 1.5–2 px stroke, rounded caps and joins, on a 24 px base grid (Lucide / Feather / SF Symbols style).
- Color icons in Brand Blue, Muted or the semantic color. When an icon needs emphasis, place it in a Blue Tint (or Green Tint) circle.
- Useful icons: dumbbell, play, calendar, clock, bell (reminders), chart/progress, check-circle, user, stethoscope, message/WhatsApp, globe (language).
- No filled clip-art, emoji-style illustrations or mixed icon styles.

---

## 9. Imagery

**Device mockups (preferred hero visual).** Use real app screens in a clean, modern phone frame, slightly angled or straight on, over a soft radial glow. For clinics, pair it with a laptop showing the admin dashboard. Screenshots are available in the repo:
- Patient app: `docs/screenshots/` (`homepage.png`, `exercise-page.png`, `exercise-detail-page.png`, `book-appointment-page.png`, `feedback-dialog.png`, `profile-page.png`, `login-page.png`)
- Admin panel: `docs/admin-panel-screenshots/current/` (`02-dashboard.png`, `03-patients.png`, `05-exercises.png`, `06-appointments.png`, `07-appointment-requests.png`, `09-patient-detail.png`, `13-dashboard-arabic.png`, …)

**Photography (if used)**
- Real, warm, natural light. A physiotherapist guiding a patient, or a person doing a simple home exercise (stretch, band, mat) while checking their phone.
- Diverse, everyday people of varied ages, including Middle Eastern and Arab representation. Modest, comfortable clothing.
- Bright, airy, uncluttered rooms with neutral tones that let the blue lead.
- **Avoid:** bodybuilders and gym intensity, pain or injury close-ups, X-ray or skeleton imagery, clinical gore, cheesy staged thumbs-up stock, heavy filters.
- Treatment: photos may sit in rounded (16 radius) frames, or full-bleed with a Navy overlay at 60–70% for text.

**Illustration:** avoid it unless needed. If used, keep it flat, two-tone (Brand Blue + Blue Tint, with a green accent), with simple geometric figures and no faces.

---

## 10. Voice & copy

**Tone:** warm, clear, reassuring and confident. Write like a good physiotherapist talks: simple words, no jargon, no hype.

| Do | Don't |
|---|---|
| "Your exercises, with video, every day." | "Revolutionary AI-powered rehab ecosystem!" |
| "Tell your therapist how hard it felt." | "Leverage RPE telemetry." |
| "Book a session in a few taps." | "Seamless frictionless scheduling experience." |
| Short sentences. "You" and "your clinic". | Exclamation marks, ALL CAPS, emojis in headlines. |

**Headline ideas**
- Patients: *Your recovery, one day at a time.* · *Your therapist's plan, in your pocket.* · *Never forget an exercise again.*
- Clinics: *See who's really doing their exercises.* · *Your whole clinic, one calm dashboard.* · *Less chasing. Better outcomes.*

**Arabic copy:** use natural Modern Standard Arabic with a warm tone, not a literal translation. The product name stays "PhysioLink" in Latin letters (it may be followed by فيزيولينك on first use).

---

## 11. Product facts (the only claims you may make)

### For patients: the mobile app (iPhone & Android)
- **Your exercise plan from your therapist**, each exercise with a video demo, sets, reps and duration.
- **Rate how hard each exercise felt** on a 1–10 effort scale, so your therapist can adjust your plan.
- **Daily exercise reminders** by push notification.
- **Weekly progress and streaks** show you how consistent you've been.
- **Book appointments** from your clinic's open time slots, or request a session. You get notified when it's confirmed, changed or cancelled.
- **See upcoming and past appointments** with clear status.
- **English and Arabic.**
- **Secure sign-in.** Your clinic creates your account; no sign-up forms.

### For clinics: the web admin panel
- **Dashboard:** today's appointments, active patients and recent activity at a glance.
- **Patients:** profiles, diagnosis, assigned exercises and each patient's effort ratings.
- **Exercise library** with videos; assign a program to a patient in a few clicks.
- **Scheduling:** publish open slots, manage appointments, approve or decline requests, see history.
- **Therapists:** manage your team.
- **Automatic notifications** to patients when appointments or exercises change.
- **Bilingual panel** (English / Arabic, full right-to-left).
- **Each clinic's data is kept separate and private.**

### Don't claim
Medical outcomes or cure rates, "AI", insurance/HIPAA/ISO/CE certifications, user counts, ratings, awards, pricing, or testimonials, unless the client supplies them. Use clearly marked placeholders like `[testimonial]` if the layout needs them.

### Contact block (back panel)
- **Email:** physiolinkco@gmail.com
- **WhatsApp:** +972 59 233 3972
- "PhysioLink is owned and operated by MoveLink Ltd."
- App Store / Google Play badges: use the official badges only, unmodified. Add placeholders for QR codes if no links are supplied.

---

## 12. Bilingual & RTL rules
- In Arabic layouts, mirror the whole layout: logo position, text alignment, icon-plus-label order, chevrons and progress direction.
- **Don't mirror** the logo mark, numerals, phone numbers, emails, video play icons or device screenshots.
- For a bilingual piece, either use separate EN and AR sides (front/back, or left/right panels) or stack EN above AR with equal visual weight. Don't interleave line by line.
- Use IBM Plex Sans Arabic for Arabic and DM Sans for Latin, at matched visual sizes (Arabic about +2 pt).

---

## 13. Suggested brochure structures

**A. Patient tri-fold (A4 → DL)**
1. *Cover:* Hero Blue background, white stacked logo, display headline, phone mockup of the home screen.
2. *Inside left:* "How it works" in 3 numbered steps (Your therapist sets your plan → Follow along with videos → Rate how it felt).
3. *Inside middle:* the exercise card and effort scale components, with feature bullets.
4. *Inside right:* appointments and reminders, with a mockup of the booking screen.
5. *Back:* "Ask your clinic for your login", store badges/QR, contact block.
6. *Flap:* weekly progress row, plus "Never forget an exercise again."

**B. Clinic A4 sheet or bi-fold (sales)**
- Clinic Navy header band with the headline, plus a laptop and phone mockup.
- A "The problem / How PhysioLink helps" two-column block.
- A 2×3 feature grid of white cards, each with an icon in a tint circle, an H3 and one line of body text.
- A strip of three benefits with icons (Adherence you can see · Fewer no-shows · Less admin).
- CTA: "Book a demo" button plus the contact block.

---

## 14. Quick do / don't checklist

✅ Lots of white space · one blue CTA per panel · rounded cards · real app screenshots · sentence case · near-black text · 8-pt spacing · DM Sans only (Plex Arabic for Arabic)

❌ Pure black · more than 2 gradients · neon/purple/teal · heavy shadows · ALL CAPS · stock "gym" photos · invented stats or testimonials · stretched or recolored logo · white text on green · body text under 8 pt

---

## 15. Machine-readable tokens

```json
{
  "brand": "PhysioLink",
  "color": {
    "brandBlue": "#004AAD", "brightBlue": "#0062D9", "blueTint": "#E8F0FE",
    "progressGreen": "#4CAF82", "greenTint": "#E8F5EE", "greenText": "#2C7A4F",
    "deepNavy": "#0A1C38", "navyLift": "#10305F",
    "ink": "#323232", "muted": "#636A74", "canvas": "#F2F2F7",
    "surface": "#FFFFFF", "hairline": "#E5E5EA",
    "amber": "#F59E0B", "amberTint": "#FFF8E6", "red": "#FF3B30", "redTint": "#FFEEED"
  },
  "gradient": {
    "heroBlue": "linear-gradient(135deg, #004AAD 0%, #0062D9 100%)",
    "clinicNavy": "linear-gradient(135deg, #0A1C38 0%, #10305F 100%)"
  },
  "font": {
    "latin": "DM Sans (400, 500, 600, 700)",
    "arabic": "IBM Plex Sans Arabic (400, 500, 600, 700)"
  },
  "typePrintPt": { "display": 56, "h1": 40, "h2": 28, "h3": 20, "lead": 14, "body": 10, "caption": 8 },
  "spacingPt": [4, 8, 16, 24, 32, 48, 64],
  "radius": { "chip": 8, "button": 12, "card": 16, "hero": 20, "pill": 999 },
  "shadow": { "hero": "0 8 24 rgba(0,74,173,0.28)", "soft": "0 8 24 rgba(15,23,42,0.08)" }
}
```
