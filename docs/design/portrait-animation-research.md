# In-engine portrait animation: research (breathing + blinking)

Status: research only, nothing built. Read against CM source on the PC (`F:\Moddings\DFU\OblivionConversation\ConversationMode-InWorld\`, synced 2026-12-17 07:12) and DP `F:\Moddings\DFU\DynamicPortraits\DynamicPortraitsMain.cs`.

## 1. Short answer

- **Breathing:** warp the *composite* quad, not the portrait quads. Today the lit portrait is rendered by the private camera into a screen-size RT and shown by one 4-vertex screen quad (`SetComposite`, UI/Default). Turn that quad into a small grid (e.g. 12 x 16 cells) and move its **UVs** every frame with a breathing displacement field defined in portrait space. No shader, no extra render, the v0.23.5 render cache keeps working, and everything in the RT (base portrait, DP `_Ovl` overlays, lip-sync mouth, future eyelids) moves together for free.
- **Blinking (APF method, user's Stardew mods):** a thin box over the **upper eyelid + lashes**, drawn as a layer copy of those same portrait pixels and **stretched downward (anchor Top) up to 100%** so the lid covers the eye. No extra art, no generated texture, nothing ghosts because a stretch only grows. In DFU this is one more slot in the in-world RT (like the lip-sync mouth) that shows a sub-rectangle of the portrait texture.
- **Areas, not just "breathing" and "blink":** both are instances of one generic APF-style *area* (box in portrait fractions + motion Swell/Stretch/Move + timing Period/Phase/Pause/PauseRandom + draw style Layer/Warp). Breathing = body Stretch/Shift + optional chest Swell area; blink = Stretch area with long random rests. Same data shape for hair sway etc. later. See section 4b.
- **Timing:** APF's `MotionWave(t, period, phase, pause, pauseRandom)`, a pure function of time where each cycle's start offset comes from a hash of the cycle index (deterministic, never clockwork). Per-NPC variety by adding a `Social.NpcKey` seed to that hash and jittering period/amount (like TypedSpeech's rhythm and the voice pitch). Mood scales them.
- **Scope:** ways of animating only. Authoring stays in the existing Weeberfall Editor (outside the game); no in-game animation tool.
- Cost: well under 0.1 ms/frame CPU, zero extra GPU renders. The only real risk is visual (pixel crawl on low-res portraits), handled by tuning.

## 2. What the pipeline looks like today (relevant parts)

| Piece | File | Fact that matters |
|---|---|---|
| Portrait quads | `InWorldPortrait.cs` `Slot`, `Apply`, `PlaceOnScreenRect` | One 4-vertex mesh per layer (base, DP overlays, mouth), placed so it covers the screen rect LitPanel computed. Material = clone of the NPC sprite's `Daggerfall/Billboard` material (Lambert + alpha test). |
| Two-pass render | `RenderNow` | Pass 1 Sprites/Default black mask (alpha), pass 2 lit billboard material. Rendered by hand at end of LateUpdate. |
| Render cache | `RenderDue` (v0.23.5) | Re-renders only when the signature (matrices, textures, bounds, alpha, colour) changes or every 0.25 s. Cut ~20 ms frames to a few per second. **Any animation done on the portrait quads breaks this** (re-render every frame). |
| Composite | `SetComposite` | Full-view quad at 2x near plane, UI/Default, queue 4000, samples the RT. A second "depth" quad shares the **same mesh** (`screenMesh`) with the billboard material at queue 2450 to write the silhouette into depth. |
| Mouth overlay | `MouthOverlay.cs` | Reads NPCFR `MouthOverlay` (Upper/Lower > Neutral/Happy/Angry > X, Y, Size, Rotation, Frames). Draw computes a rect inside the portrait rect and submits a slot with rotation. Direct precedent for blink. |
| Shake / pins | `ShakeOffset`, `PinLive`, `FreezeWorld` | Other things that already move the picture; animation must pause or blend with them. |
| DP | `DynamicPortraitsMain.cs` | Frame animation at fixed 0.2 s (`FrameTime`), loop configs, `_Ovl` overlay panel, reactions. Textures via `LoadImage` are Point-filtered and readable. |

Weeberfall portraits are 256-1024 px square (checked WeeberfallSFW `FACES.CIF_6902410-0.png` 256x256, `FACES.CIF_69110-0.png` 1024x1024), so a full-screen Fill portrait shows 1-4 screen pixels per texel.

## 3. Constraints

1. **No custom shaders.** The standalone packer can't put shaders/materials in a `.dfmod` (needs Unity; user rule: threads never ask the user to open Unity). Anything must use shaders the game already has: `Daggerfall/Billboard`, `Sprites/Default`, `UI/Default`.
2. **Lighting must stay the sprite's.** The lit pass uses the sprite material, so the portrait matches the NPC's light. Don't swap that shader.
3. **Render cache must survive.** Perf was the user's #1 complaint in v0.23.x.
4. **Must work with DP animated portraits** and degrade when DP is missing.
5. **Settings on by default**, in Weeberfall + Immersive presets (not Interface only: it is not pure interface).

## 4. Options compared

### A. Vertex warp of the portrait quads (subdivided mesh per slot)
Subdivide each slot mesh, move vertices per frame.
- + Lighting follows the moved geometry exactly.
- - Every slot must be warped identically (base, every overlay, mouth), and the mouth rect must be offset by the field at its centre.
- - **Kills the render cache**: bounds/vertices change every frame, so the full two-pass lit render (with shadow maps) runs every frame again: back to the ~17-22 ms frames seen in v0.23.x logs.
- Verdict: works, but costs exactly what v0.23.5 removed.

### B. Warp the composite quad's UVs (recommended)
Replace the 4-vertex `screenMesh` with a grid. Vertices stay where they are (full view at 2x near), UVs get `uv - d(uv)` where `d` is the breathing displacement mapped from portrait space to screen space through the base slot's rect.
- + Zero extra renders. The cached RT is just sampled a little differently each frame.
- + Everything in the RT moves together: DP overlays, mouth, eyelids, pinned copies.
- + The depth quad already shares `screenMesh`, so the depth silhouette follows automatically.
- + Built-in UI/Default shader, no new assets.
- - Lighting/shadows on the portrait are "painted on" and move with the warp. At breathing amplitudes (about 0.5-1.5% of portrait height) this is invisible.
- - Field is defined against the base slot's screen rect. Fine for the current Upright/Level framing; the dormant Skew path would need the four projected corners (bilinear map) instead of a rect.
- - Two portraits in the RT at once (eyes-up pan: pinned Lower + live Upper) can't both be warped correctly: fade the amplitude to 0 while `HasPinned`/`FreezeWorld`/`SuppressLive`/shake/dodge pulse are active (they are short).
- Cost: a 13x17 grid = 221 vertices, one `mesh.uv` upload per frame. Microseconds.

### C. Shader-based UV distortion
A custom shader that offsets UVs by a mask texture and a time uniform. The cleanest GPU approach in a normal Unity project, but it needs a shader asset in the bundle (Unity build), and it would replace either the lit shader (breaks constraint 2) or the composite (B does the same thing on the CPU for free). **Rejected** for now. Revisit only if we ever need per-pixel effects (hair sway with noise, cloth ripple).

### D. Pre-baked frames (CPU warp into N textures)
Generate e.g. 12 breathing frames per portrait at load (CPU warp of the Texture2D), play them like DP frames.
- + Works anywhere a texture can be shown (vanilla/AD talk window via DP, no in-world needed).
- + Integer-pixel steps look "pixel-art correct".
- - Memory: 12 x 4 MB per 1024 portrait (x moods x Upper/Lower). CPU spike when generating (or use a coroutine). Multiplies with DP's own animated frames (12 breath frames x N DP frames).
- - Changes the texture every frame, so the in-world render cache re-renders at the baked rate.
- Verdict: only as the **DP-standalone** fallback (see section 8), never for CM in-world.

### E. Strip drawing in OnGUI (for non-in-world drawing)
Draw the portrait as ~16 horizontal strips with `GUI.DrawTextureWithTexCoords`, each strip with its own source/target rows. Gives vertical breathing (rows spread/compress) plus small sideways sway; no 2D warp. Cheap (16 draw calls). Useful for CM's screen fallback (PortraitInWorld off) and for DP in the vanilla/AD talk window (a `Panel` subclass overriding `Draw`).

### Why not Unity 2D Animation / Live2D
Unity's 2D Animation package (bones, sprite skin) can't be added to the shipped DFU runtime by a mod. Live2D Cubism needs layered, rigged art per character. Both are out of reach for hundreds of single-image portraits. What we take from Live2D is its idle *recipe*: several slow sine waves with incommensurate periods (their sample "Breath" component drives breath ~3.2 s, head angles ~3.5/5.5/6.5 s, body ~15.5 s), so the idle never visibly loops.

## 4b. APF methods (user's Stardew system) mapped onto DFU

The user built this for Stardew Valley (APF runtime + SIMS editor; handoff pasted in thread 2026-12-17). Only the animation methods are taken; no in-game editor.

| APF concept | DFU equivalent | Notes |
|---|---|---|
| Body `Stretch` (whole frame scaled in Y by 1+a, bottom anchored) | Composite UV warp with a field that is 0 at the bottom edge and grows upward; top edge pinned (section 5) | Pure Stretch would lift the top edge of solid-background portraits off the screen top; the top pin replaces it. |
| Body `Shift` (rows above `Line` raised) | Same field with `carry` term (head rides up above the neck line) | The default field = Shift + chest swell blended. |
| `Body: Auto` (no areas = body stretch; areas present = body still) | Same rule: no `PortraitAnim` data = default body breathing; data with areas = only those areas unless `Body` is set | Lets every portrait breathe with zero data. |
| Area `Style: Warp` (CPU inverse-map per pixel, chamfer + smoothstep falloff) | **Free on the GPU**: each warp area adds a term to the composite grid's UV displacement, weight 1 inside the box, smoothstep to 0 over the feather band | No per-pixel CPU work, no warped-frame caches or pixel budgets. Box masks only at first (lasso polygons can come later as a weight texture). Grid resolution limits detail: 12x16 cells is enough for chest/body, an eye-sized warp needs a finer grid or Layer style. |
| APF fold rule `reach >= 1.5 x max displacement + 2 px` | Same rule for the feather band, in screen px | Prevents the old spot showing through. |
| Area `Style: Layer` (cut-out drawn on top, scaled around `Grow` anchor) | A new slot in the in-world RT showing a **sub-rectangle** of the portrait texture (needs a UV rect on `Slot`; today slots always use the full texture), rect scaled around the anchor | Used for blinks and swells. Mapped through the body warp automatically, since slots live in the RT that the composite warps (APF pitfall 3 solved by construction). |
| Motions `Swell` / `Stretch` / `Move` | Same three, same anchors `Top` / `Middle` / `Bottom` | Move only in Warp style (Layer + Move ghosts, APF pitfall 1). |
| `MotionWave` with hashed rests | Same function, plus NPC seed in the hash | Deterministic: the Weeberfall Editor preview can call a Python port and show the same blink timing. |
| `PauseWhileTalking` | Speech-linked behaviour (section 5): slow/hold breath while typing, inhale per paced line | Richer than a freeze; freeze is the fallback. |
| Override cascade (face-in-outfit > outfit > face > character > global) | Part (Upper/Lower) > Mood (Neutral/Happy/Angry) > DP frame (`Frames`), whole `Areas` list taken from the most specific level, scalars field by field | Same rule as APF: never merge area lists. Mood-level default keeps blink boxes per expression (closed-eye moods just have no blink area). |
| Cut-out cache + 2-per-tick + pixel budget | Not needed for Layer slots: a slot is a quad with UVs into the existing texture, no new textures | One of the biggest wins over the SDV version. |
| Smooth vs whole-pixel | RT filter Point (whole screen pixels) vs Bilinear (smooth) | Decide after a test. |

## 5. Breathing design (option B)

### Displacement field (portrait space, u right, v down, both 0..1)
For portrait point (u, v), vertical displacement `dy` (upward, in portrait heights) and horizontal `dx`:

```
b       = breath(t)                      // 0..1, see timing
chest   = smoothstep(Y1, Ychest, v) * (1 - smoothstep(Ychest, Ybottom, v))   // 0 at bottom edge, peak at chest
carry   = smoothstep(Y1, Y0, v)          // 1 above the neck: head rides up with the chest
pinTop  = smoothstep(0, 0.12, v)         // keeps the top edge still (no gap at screen top)
dy      = A * b * (0.6 * chest + 0.4 * carry) * pinTop
dx      = A * b * 0.25 * (u - 0.5) * chest * sideFree  // chest widens slightly; sideFree = 0 for solid-sided portraits
```

- Bottom edge always fixed (Fill portraits sit on the screen bottom), top edge fixed (solid backgrounds would otherwise show a gap). Solid-sided portraits (`Anchor` Left/Right, PortraitCheck's solid-edge test) get `dx = 0` near their sides.
- Defaults when a portrait has no data: Upper `Y0 = 0.45` (neck), `Ychest = 0.75`, `Y1 = 1.0`; Lower (body shot) `Y0 = 0.15`, `Ychest = 0.40`, `Y1 = 0.85` with half amplitude. Good for most head-and-shoulders portraits; the editor fixes the rest.
- Optional extra: a tiny head sway (`dx` above the neck, period ~6.5 s, amplitude 0.2%) for life. Off by default until the user sees breathing alone.

### Timing
- Resting adults breathe ~12-20 times a minute: period 3-5 s. Inhale shorter than exhale (roughly 40/60), with a short pause at the bottom. Curve: `b = inhale ? easeInOut(p/0.4) : 1 - easeInOut((p-0.4)/0.5)`, rest 0.1.
- Amplitude `A` default 0.8% of portrait height (about 8 px on a 1024 portrait at full screen). Setting scales it.
- **Per NPC** (seed from `Social.NpcKey`, same as TypedSpeech/voice pitch): period 3.2-4.8 s, amplitude x0.7-1.3, phase random so two visits don't start identically. Store nothing; the seed reproduces it.
- **Mood:** Angry = period x0.75, amplitude x1.2 (heavier, faster). Happy = period x0.9. Neutral = base. Change targets smoothly (lerp over ~1 s) so DP mood swaps don't jump.
- **Speech:** while TypedSpeech is typing, slow the cycle and hold near exhale; at the start of each paced line (SayLines) play a quick inhale. Reads as the NPC breathing to speak.
- **Pause** (amplitude eases to 0 over 0.2 s, back over 0.5 s): slide-in/out, eyes-up pan (`HasPinned`, `FreezeWorld`, `SuppressLive`), dodge pulse, opinion shake, reactions if they look wrong.

### Implementation sketch (CM)
- `PortraitAnim.cs` (new): clock, per-NPC params, `Displace(u, v) -> Vector2`, blink state. Uses `Time.unscaledDeltaTime` (game is paused while talking).
- `InWorldPortrait.SetComposite`: build `screenMesh` as a grid once; each frame, for each grid vertex convert its screen UV to portrait (u, v) through the base slot rect, get the displacement, convert back, write `uv`. Vertices and triangles stay constant. Skip the UV write when amplitude is 0 (keeps today's exact behaviour).
- Base slot = the lowest-order non-mouth, non-pinned live slot (already tracked via `order`).
- RT filter: try Point first (motion steps whole screen pixels, matches the pixel look), Bilinear as the alternative (smoother, 1 px softness while moving). Setting not needed; pick one after a test.

## 6. Blinking design

### Lid stretch (APF method, default)
- Author places a thin box over the **upper eyelid and lashes** of each eye (or one box over both when the head is level).
- At runtime that box is drawn as a Layer slot: same portrait texture, UV rect = the box, quad rect = the box stretched downward around its top edge by `1 + a * 100%` (`a` from `MotionWave`). At full motion the lid/lash pixels cover the eye; then it shrinks back. A stretch only grows, so the open eye underneath is hidden, never revealed.
- Uses existing pixels only: no skin sampling, no generated textures, no extra art. Works on anime-style eyes because the lash line slides down over the iris.
- Lives in the RT like the mouth, so breathing moves it with the face.
- Needs one engine change: `Slot` gets a UV rect (today every slot shows the whole texture). Mesh UVs then come from that rect instead of the fixed `uvs` array.

### Alternatives kept on file
- **Procedural lid:** fill the eye with skin colour sampled above it (GetPixel on readable textures, never ReadPixels) plus a lash curve. Only if lid-stretch looks wrong on some art.
- **Hand-drawn closed-eye patch:** DP-style `{cif}_{id}{_Low}{_Ang|_Hap}_Blk-0.png`, swapped in on the same timing curve. For portraits where the artist wants a real closed eye.

### Timing (APF values, tuned for conversation)
- Blink area: Stretch, anchor Top, Amount up to 100, Period 120-180 ms, Pause 2500-3500 ms, PauseRandom 1500-2500 ms (APF measured 12 blinks a minute with gaps of 3.4-7 s at 150/3000/2000). People blink more while speaking and at sentence/turn ends, so add an extra blink at the end of each paced line (50%).
- Per NPC: seed in the cycle hash so two NPCs never blink together; Pause/PauseRandom jittered +-20% from the seed.
- Double blinks: a second area with the same box, Phase offset and long PauseRandom gives occasional doubles without new code.
- Mood: Angry = Pause x1.4 (stare), Happy = x0.85. No blink while a DP reaction (`_Win/_Los/_Grt`) plays.

### Animated DP portraits
Areas accept `Frames` overrides by file frame number (MouthOverlay precedent), so a moving head keeps the lid box on the eyes. A frame with eyes closed or turned away gets an empty `Areas` list.

## 7. JSON (written by the Weeberfall Editor)

One NPCFR record key, `PortraitAnim`, in the APF shape but with DFU's levels (Part > Mood > Frame). Fractions of the portrait image, 0 = top/left, like MouthOverlay:

```json
"PortraitAnim": {
    "Upper": {
        "Body": "Auto", "Amount": 0.8, "Period": 3600, "Neck": 0.45, "Chest": 0.75,
        "Neutral": {
            "Areas": [
                { "X": 0.36, "Y": 0.62, "Width": 0.28, "Height": 0.14, "Motion": "Swell", "Amount": 2.5,
                  "Grow": "Bottom", "Period": 3600, "Phase": 0.15, "Style": "Warp", "Feather": 3 },
                { "X": 0.38, "Y": 0.36, "Width": 0.10, "Height": 0.025, "Motion": "Stretch", "Amount": 100,
                  "Grow": "Top", "Period": 150, "Pause": 3000, "PauseRandom": 2000 },
                { "X": 0.53, "Y": 0.36, "Width": 0.10, "Height": 0.025, "Motion": "Stretch", "Amount": 100,
                  "Grow": "Top", "Period": 150, "Pause": 3000, "PauseRandom": 2000 }
            ],
            "Frames": { "4": { "Areas": [] } }
        },
        "Angry": { "Period": 2800, "Areas": [ ] }
    },
    "Lower": { "Amount": 0.4, "Neck": 0.15, "Chest": 0.40 }
}
```

- Part level holds the body (`Body` Auto/Stretch/Shift/None, `Amount` % of height, `Period` ms, `Neck`/`Chest` lines). Mood and frame levels may override any scalar; `Areas` comes whole from the most specific level that has it (APF rule, never merged).
- Blink areas use the same left/right box for both eye areas with the same timing, so both eyes close together (same Phase, same hash). Different Phase = wink, so don't.
- `Amount: 0` at part level = no breathing for this portrait (DP animations that already breathe).
- Missing key = default breathing (section 5) everywhere, no blinks.
- **Editor work** (Weeberfall Editor, dev-tool repo; not in game): an "Animate" tick next to "Mouth": box tool for areas, motion/anchor/timing fields, live preview using a Python port of `MotionWave` and the same field maths, per-mood and per-frame levels, copy to every record with the same portrait. Spec into `portrait-focus.md` when built.

## 8. Ownership: CM vs DP

- Project rule: DP = portrait mechanics/APIs, CM = rules, camera, lines. Portrait animation is a portrait mechanic, but the in-world renderer (the only place B works) is CM's, and the MouthOverlay precedent (data parsed and drawn by CM) is the same shape.
- **Recommendation:** phase 1 in CM (`PortraitAnim.cs` + `PortraitAnim` JSON parser next to `MouthOverlay.cs`). CM works without DP: vanilla portraits get default breathing; blinking needs JSON so it only appears where placed.
- Phase 3 (optional): DP gets breathing/blinking in the vanilla and Advanced Dialogue talk window via strip drawing (option E) in its portrait panel, reading the same JSON. CM then asks DP for the clock by reflection (like `ClickU`/`SetMood`) so both show the same phase. Only worth it if the user plays without CM's in-world mode or ships DP alone.

## 9. Interactions checklist

| Case | Handling |
|---|---|
| Upper vs Lower | Separate JSON per part; Lower gets half default amplitude (body shots move less visibly). Switch blends amplitude through 0. |
| Moods | Timing multipliers per mood (section 5/6); blink placement per mood (portraits differ per mood). |
| DP frame animation | Warp is independent of texture swaps; render cache still re-renders only on DP's 5 fps frame changes. `PortraitAnim` part `Amount: 0` for portraits that already animate breathing. |
| DP reactions / `_Ovl` | Overlays are in the RT, warped with the base. Blink suppressed during reactions. |
| Lip sync | Mouth slot is in the RT, moves with the warp. Breath slows while speaking. |
| Eyes-up pan, pinned Lower | Amplitude to 0 while pinned/frozen. |
| Slide in/out | Field follows the base rect; fine to keep running. |
| Opinion shake, dodge pulse | Pause (they already move the picture). |
| Skew (dormant) | Needs corner-based mapping; leave breathing off for skewed spots until Skew is revived. |
| PortraitInWorld off (screen draw) | Option E strips later, or no animation (log once). |
| Retro mode / Visual Overhaul | Composite is drawn before image effects as today; nothing changes. |

## 10. Performance

- Breathing (B): one 221-vertex UV upload per frame + a few hundred float ops. No extra camera renders; the cache signature doesn't change (the warp is after it).
- Blinking: two Layer slots (one per eye). **This does trigger re-renders** while a lid moves (the slot's rect changes): ~200 ms every 2-6 s, about 12 renders per blink at 60 fps. Acceptable, or throttle the lid to 30 fps steps (6 renders per blink). Alternative with zero renders: draw the lid as a second small composite quad sampling the lid texture, warped with the same field (more code; only if logs show blink renders as hitches).
- Lid stretch creates no textures (UV rect into the portrait). Warp areas are pure UV maths on the composite grid. Unlike APF, no cut-out or warped-frame caches and no pixel budgets are needed.

## 11. Rough step plan

1. **Breathing core** (CM): `PortraitAnim.cs`, grid composite with UV warp, default field, per-NPC seed, mood timing, pauses. Setting `Window > PortraitBreathing` (on) + `BreathingStrength` (1.0). Presets updated. Log `[Test] breathing ...` once per talk with the chosen params. Tester checks: no gap at screen edges, no crawl on 256 px portraits.
2. **Body data** (`PortraitAnim` part level: Body, Amount, Period, Neck, Chest) read by CM, so the editor can tune breathing per portrait.
3. **Areas + blink core** (CM): `PortraitAnim` parser with the Part > Mood > Frame cascade, `MotionWave` with seeded hashed rests, UV rect on `Slot`, Layer areas (lid stretch), Warp areas added to the composite field. Setting `Window > PortraitBlinking` (on).
4. **Editor Animate mode** (Editor thread): box areas, timing fields, live preview, per-mood/per-frame, copy to same-portrait records.
5. **Fallbacks** (optional): procedural lid or `_Blk` patches if lid-stretch looks off on some art.
6. **Polish**: speech inhale, head sway (setting, off until approved), blink throttling if logs show hitches.
7. **DP standalone** (optional, strips in DP's panel) only if wanted.

Steps 1 and 3 can ship before the editor work: 1 needs no data, 3 only needs a few hand-written JSON entries to test.

## 12. Open questions for the user

1. Start with breathing only (step 1), or breathing + blinking together?
2. Default strength: subtle (0.5-0.8% of portrait height) or clearly visible (1.5%)?
3. Should animated DP portraits breathe by default, or default to off unless the editor says so?
4. Is DP-standalone animation (vanilla/AD talk window without CM in-world) wanted at all?

## Sources

- Live2D Cubism SDK, Breath component (sine-wave idle parameters): https://docs.live2d.com/en/cubism-sdk-manual/breath
- User's APF/SIMS Portrait-Animation-HANDOFF (Stardew Valley breathing/blinking system), pasted in thread 2026-12-17
- Hömke, Holler, Levinson 2018, eye blinks in conversation: https://pure.mpg.de/pubman/item/item_3008949_7/component/file_3014649/Hoemke_Holler_Levinson_2018_Eye%20blinks.pdf
- How the motor aspect of speaking influences the blink rate (PLoS ONE 2021): https://pmc.ncbi.nlm.nih.gov/articles/PMC8500445/
- Blink rate patterns in normal subjects: https://pubmed.ncbi.nlm.nih.gov/9399231/
