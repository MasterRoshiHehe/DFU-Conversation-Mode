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

## 0.53.0 (untested)
- **Fix: rude-tone service refusal.** 0.52.0's `Rude = Rude` row in [First:GrudgeReason] tested a condition that does
  not exist, so the Web always answered "None" and the rude refusal never played. Now `Rude = Sum:ServiceRefuseTone >= 1`.
- **Writer batches 4-5.** ContextPathLines: 1,080 [Demand:<reply>(:Fine):<Mood>:Arch:<A>] sections replaced with
  archetype-voiced versions (Settle / Yield / Deny / Punish groups; ThrowOut lines keep {eject} first; the 24 demand
  opening sections unchanged). ServiceLines: [Service:Refuse:Rude:<Mood>] (8 lines each). ArchContextLines: 648
  [<what>:Tone:<T>:Arch:<A>] sections replaced (archetype remark on the tone + the base reply; %gold kept).
- **Town talk groundwork** (src/TownTalk.cs, setting Immersive > TownGossip, on, in all presets). Nothing visible yet;
  it is the plumbing the planned name/gossip features read (player-name-design.md 4, 7, 13).
  - Town size: [First:TownSize] (None / Hamlet / Small / Medium / Large) from the location's building count and type.
    Web condition `TownSize:<word>`, numbers `TownBuildings`, `TownType`.
  - Notable acts: every opinion-change reason (NpcDisposition.Change), every retaliation outcome (`Retaliation<Outcome>`)
    and being thrown out are offered to the town. [Sum:ActSeverity] (Choice = the act; who it was with; town size)
    decides how loud; 0 = not gossip. Acts with children are never recorded.
  - Store: one record per town in the Immersive save data, weights decay per day ([Sum:GossipDecay] 0.8, forgotten below
    [Sum:GossipForget]), capped ([Sum:GossipMaxActs] 12 per town, [Sum:GossipMaxTowns] 24). Acts at
    [Sum:GossipRegionSeverity] (9) or louder are also kept region wide.
  - Reading: numbers `TownHeat`, `TownHeard` (x [Sum:GossipReach] per NPC: merchants/underworld/Jester/Caregiver hear
    more, nobles/scholars/Sage less, small places more), `TownAct:<Act>`.
  - Tester log (when on) prints "Town talk: <act> +<weight> at <place>".
- **Typed name entry helper** (src/TextEntry.cs, unused): the vanilla input box as a text box for the future
  "(Lie) My name is..." row. Name rules: [Sum:TypedNameMax] (20) characters, letters/spaces/apostrophes/hyphens, not
  empty, not the NPC's own name.
- Self-test: TownSize, GossipReach, TownHeard, ActSeverity for 22 acts, TypedNameMax, a typed-name clean-up call.
- Skipped on purpose: Wealth/Afraid/Bored glance lines (the info panel rule since v0.23.3 is identity only, no
  "Seems"/mood lines; wiring them would break it). Room-rent title card: the nights step is already in the dialogue
  since 0.44; what is left needs an in-game look at which vanilla box still shows.

## 0.53.1 (untested)
- **Slow-frame log without the tester log.** In the 3 seconds after a talk opens or closes, any slow frame (over 70 ms,
  or the mod itself over 15 ms) is written to Player.log with the mod's step times ("Slow frame ..."). Nothing is
  written on smooth frames, so it costs nothing in normal play. Purpose: measure where open/close time goes before
  moving per-NPC work to doors/transitions (user mantra: no save bloat, no lag).

## 0.53.2 (untested)
- **PLAYER-DIALOGUE-RULES.md** (user baseline, 2026-12-18) added to docs/ and as DEV-RULES item 0.
- **Service item pickers follow rule 2.4.** The final row is a written line with the item in it
  ([Service:Pick:Item:<Tone>], writer: "the %item%price, please.") instead of the bare label. Samples:
  "I'd be grateful for the ale for 2 gold, if you please." / "I'll take the room for 1 day for 10 gold, please." /
  "Get me the short blades, now."
- **Rule 2.3 fix (writer):** the 36 old [Row:Apologize|ApologizeAgain|LetGo:...] sections in ContextLines.txt had two
  sentences per row; rewritten (Apologize rows are leads ending ",...", LetGo rows one sentence).

## 0.53.3 (untested)
- **Bark pitch span per clip group** (user 2026-12-18). Web.txt [Sum:BarkPitchSpan], Choice = <Race>_<Gender>_<tag
  without digits>, scales how far a race bark's pitch moves from 1.0 (the NPC's own offset 0.92-1.08 and the question
  melody). Khajiit_Female_Nya = 0.2 (about 0.98-1.02), every other group 1 (unchanged). Self-test case added.
