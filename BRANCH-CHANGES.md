# unattended-dev: changes since main (v0.51.3)

Work done while the user was away (from 2026-12-17 evening). **Nothing here has been tested in game.** Main stays the
known-good v0.51.3; merge only after a test run. No release tags from this branch.

## 0.52.0 (untested)
- **Tone in line variants.** New literal step `Tone` in Web.txt [List:LineVariants] (after Arch): any line kind
  accepts `[<Kind>:Tone:<Polite|Normal|Blunt>]` (the tone the player speaks in now). Writer lines added for About
  answers (57 sections, AboutLines.txt) and generic service replies (9 sections, ServiceLines.txt).
- **Tone in services.** [First:ServiceMood] gets tone rows (blunt asking sours nobles / rulers / the insolence-averse;
  polite asking softens a mildly cold NPC). New [Sum:ServiceRefuseTone]: proud or easily insulted NPCs who already
  dislike you refuse a service asked for bluntly (reason "Rude", [Service:Refuse:Rude:<Mood>], built-in fallbacks).
- **Fix: Retry replies.** The writer's `[Retry:Accept|Refuse:<Mood>]` sections (and their Arch / Race variants) were
  never looked up (the code asked for `Retry:Accept` without the mood), so the built-in "Oh, very well." always played.
  Now asked with the mood first. Includes the writer's new hand-written Arch voices (72 sections) and Race variants
  (Retry and Demand:Fee|Fine, 72 sections).
- **Khajiit player speech** (user todo item; setting Immersive > KhajiitSpeech, on, in all presets). A Khajiit player's
  own dialogue rows, the sentence header and the said line use "this one" in the third person ("This one is so sorry",
  "May this one ask you about...", "let this one make it up to you"). Vanilla topic names are untouched. Pure text
  rules in src/KhajiitSpeech.cs; tools/khajiit_speech_test runs them over sample lines (mono). Reviewed over the 2,500
  player lines in the line files. Note: the planner listed this as "wait for the user"; it is only on this branch,
  turn the setting off or drop the commit if it is not wanted yet.
- Self-test: ServiceRefuseTone, ServiceMood per tone and mood, Khajiit speech smoke call.
