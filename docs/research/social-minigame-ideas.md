---
name: Social minigame and social interaction ideas
description: Idea list for Conversation Mode social play; shared per-NPC Social core
---
# Social minigames and interactions (idea list)

Status key: **BUILT** / **IDEA**. Last updated 2026-12-15.
Home thread: "Explore persuasion minigame for conversation mod". Add new ideas here, keep one rule/setting per idea.

## User's favourites (2026-12-16)
Slap/punch/faction/deity retaliation (F, G, H, I, J), plus from K: **gifts**, **area opinion**, **witness penalty**, **flirt/charm with possible spell integration** (e.g. charm/calm-style effect via the engine spell system, success = warmer NPC, fail = slap/refusal), **bribe and intimidate** (extra Persuade options), **time-of-day mood**.

## Design rules for every social feature (user, 2026-12-15)
1. **Complementary, not intrusive.** Never replace vanilla rules: add on top. Vanilla tone rolls, reaction text, prices, quest flow and the talk window stay as they are with every setting off. Prefer postfixes and small additive modifiers over prefixes that skip vanilla code. Every module has its own setting and the master `ImmersiveMode` stays off by default.
2. **Consequences are real but modest.** Outcomes change disposition, rep (-1 style), cooldowns, info or small discounts, never quest-breaking locks, never permanent. A failed persuasion or a busted stare has a price (opinion, patience, rep, day-lock).
3. **Compatible with other social/dialogue mods.** Dialogue overhaul we already patched for: **Advanced Dialogue** (ADTalkWindow, drcarademono). Rules: no own talk-window registration (overlay on the open talk window, as now); use the most-derived fields by reflection; call the window's own handlers (AD's virtuals) instead of copying logic; do not touch AD's topic/answer data except via additive Harmony patches that pass through when not applicable; if a required field is missing, fall back to the vanilla look and disable the feature. Also stay tolerant of other tone/disposition mods (UncannyUI etc.): read disposition from TalkManager, write only our own per-NPC state, set DP mood only via its public API, and fail silently if DP or Harmony is absent.
4. **Persuade specifically** must not replace AD's or vanilla tone: it is a separate action, and its results are small additive modifiers on top of the tone roll result.
5. **Test checklist per feature:** with AD, with vanilla window, with DP absent, with Harmony absent, with setting off (must equal vanilla).

## Shared core: per-NPC "Social" state (IDEA, partly exists)
A small module inside Conversation Mode. Every feature below is a separate rule module with its own setting under `Immersive`, reading one event stream.
- **State per NPC** (key = building key + nameSeed, saved with the game): timesMet, lastDayMet, opinion (local disposition offset), patience, flags (rude, refused, favour, crime-witnessed), knownName (already built for HideNames), eyesUp day-lock (already built).
- **Events**: conversation opened, question asked (+tone), Lower view shown, refusal, quest answer, persuasion result, conversation closed.
- **Outputs**: disposition used by the mod (`ConversationModeMain.Disposition`), DP mood (`DpMood.Mood`/`React`, DP 1.3.0+ API), greeting pool choice, small price/info modifiers.
- Mobile street NPCs have no stable identity: no memory, they only use daily mood and town gossip.
- Rules: each module toggled separately; master `ImmersiveMode` (off by default, off in presets). Log every roll with `[ConversationMode] <Module>` lines.

## A. Persuasion minigame (IDEA)
Setting: `Social > Persuade`.
- Persuade row beside the service rows. 3 floating text options (Admire/Joke/Coerce; Boast optional), 3 rounds, no boxes, no art or sounds.
- Maps onto DFU's existing tone check (TalkManager.GetReactionToPlayer_0_1_2): Polite=Etiquette, Blunt=Streetwise, +5 on pass / -10 on fail, social-group tables etiquette {-10,5,10,15,-15}, streetwise {10,5,-10,-15,15}, base Personality/5. Admire=Etiquette, Coerce=Streetwise, Joke=Personality(+Streetwise), Boast=Personality+combat skill.
- Per-NPC preferred approach seeded from the NPC hash; repeating the same approach gives diminishing returns; seeded rolls stop reload exploits.
- Result moves a local disposition bar (shown as a number in the centre); DP mood/reaction gives feedback; lines from new `[Persuade:<approach>:<result>]` sections in a loose txt.
- Unlocks: refused NPCs open (clear `Refused`), info (flip "doesn't know" for one topic via GetAnswerText/GetNPCKnowledgeAboutItem), later one-time shop discount (needs FormulaHelper price hook, unchecked) and quest tips.
- Failure = cooldown like `alreadyRejectedOnce`, small rep hit. Cap one attempt per NPC per day.
- Effort: small (v1), medium (info + preferences), large (prices/quests). Risks: balance vs tone, AD compat (low if on our layer).
- v1: Persuade row, 3 options, 3 rounds, skill check as above, disposition + DP mood + refused NPCs open. No prices/quests.

## B. NPC memory and livelier generic NPCs (IDEA)
Source: thread "Brainstorm new DFU mod ideas". Builds on Weeberfall's distinct per-NPC sprite/portrait/name/building; no new animation or sound.
1. **Recognition**: stranger greeting first, "you again" lines, then name-using lines. Greeting pools split by familiarity (extends GreetingLines.txt). Setting: `Social > Recognition`.
2. **Opinion-driven portrait mood**: opinion picks DP `_Ang`/`_Hap` instead of faction rep alone (DP 1.3.0 SetMood API exists).
3. **Daily mood**: mood seeded from date + nameSeed (grumpy/cheerful/hurried) picks line pool and nudges portrait; no stored data.
4. **Personality from seed**: trait (friendly, gruff, nervous, greedy) from nameSeed; building type and region flavour lines. Also supplies the "preferred approach" for Persuade (A).
5. **Small mechanical payoff**: good opinion = small shop discount / better info chance, bad = reverse.
6. **Town gossip**: notable deeds (quest, crime, guild rank) go to a per-town rumour list; locals mention them in greetings or a topic.
- Suggested first slice: 1 to 3. Risks: line volume (Claude can write pools), conflict with Advanced Dialogue topics.

## C. Follower / companion (IDEA, only the social side)
- A follower is another per-NPC Social state: opinion rises with shared time, fights, and gifts. Low opinion = leaves, high = new lines and a persuasion bonus ("vouches for you").
- Needs engine-side work (AI following, combat) so it is separate from the Social core; only the opinion/lines part belongs here. Not designed in detail yet.

## D. "Eyes up here" (BUILT, reference implementation)
Conversation Mode 0.16.0 + Dynamic Portraits 1.4.0, built, untested in game. Settings: `Immersive > ImmersiveMode` (master, off by default and in presets), `HideNames` (NPC shown as "Stranger" until an answer contains the name, remembered per NPC), `EyesUpHere` (on by default under the master).
- Lower portrait view (looking down at the body) = passive minigame. DP owns mechanics only through a small public API (SetLower(bool, fadeSeconds), IsLower, optional extra reaction art (none exists, `_Ang` is always used); DP 1.3.0: SetMood/ClearMood/PlayReaction and mood shifting from reaction rolls). Conversation Mode owns rules, per-NPC memory (saved), lines (`EyesUpLines.txt` with Red Lantern, sly and noble variants; loose copy in StreamingAssets/Mods/ConversationMode/ wins) and the camera pan Lower->Upper.
- Maths, per question asked while Lower (and once when it appears): Subtlety S = 0.5 Stealth + 0.3 Agility + 0.2 Luck. Awareness A: base 50, +15 guards/nobles, +20 sly factions (Thieves Guild, Dark Brotherhood), -10 drunks/commoners. Catch chance = clamp(0.05 + (60 - Disposition)/100*0.6 + (A - S)/200, 2%, 90%), near 0 at disposition 70+.
- When caught: tolerance roll = (Disposition + (Personality-50)/2 + faction bonus)/100; sly factions check your rank; Red Lantern and Prostitutes very tolerant. Pass: they let it go, Patience -1. Fail: busted, fade to Upper with a line, disposition -1 to -3, faction rep -1 with the NPC's faction.
- Patience starts at 2 + Disposition/20 + Personality/25; at 0: "Alright, you've been staring enough. Eyes up here." That NPC stays Upper for the rest of the in-game day (per NPC per day). Not getting caught trains Stealth. Log: `[ConversationMode] Eyes up here`.

## E. New cross-ideas (IDEA, from combining)
- **Patience as shared resource**: Persuade attempts and Eyes-up catches both spend the same per-NPC Patience; annoyed NPCs shorten greetings.
- **Opinion memory ties everything**: a pass in Persuade raises opinion (greeting tier up next visit); a catch lowers it.
- **Gossip carries deeds**: being busted in a Red Lantern or refused by a guard is a rumour others can mention.
- **Daily-mood modifies rolls**: grumpy NPC = harder Persuade, cheerful = more tolerant of Eyes-up.
- **Quest tie-in**: quest-giver opinion adds a small reward tip (text only).

## F. Retaliation ladder for Eyes-up (IDEA, 2026-12-15)
Constraint (user): targets are static NPC flats; they cannot move, chase or turn into enemies. All retaliation is instant effects on the player, or off-screen consequences (guards, rumours).
Escalates with repeat busts (per-NPC strike count, resets daily). Each step is its own setting; all additive and capped, never lethal (damage floor leaves HP >= 1).
1. Strike 1: line + disposition drop (built).
2. Strike 2: **Slap**: small damage (2-6% max HP, scaled by NPC class: guard/warrior hits harder) via PlayerEntity.DecreaseHealth, screen flash/camera shake, portrait `_Ang` reaction. Hit chance can be dodged by Agility (cheap roll).
3. Strike 3: **Walk-out**: conversation closes, NPC refuses to talk for the day (existing Refused state).
4. Strike 4+: **Hostile by type**: guards/nobles call guards (assault-style crime via the legal system, small fine, no jail by default), thieves/Dark Brotherhood pickpocket you or take a small gold sum, mages cast a harmless-ish effect (e.g. short Stun/Slow via the effect system, a few seconds), warriors slap harder and shove you out (no hostile mobiles: these are static flat NPCs and can't move, so the `LethalRetaliation` setting is dropped), Red Lantern workers just charge a "fee" in gold.
5. **Reputation echo**: witnesses (other NPCs on the street) record a rumour; town gossip (B6) can make later greetings cooler.
Notes: all damage goes through the engine's own health/crime APIs so other mods (damage mods, difficulty) still apply. Skip retaliation if the player is in god mode/cheats, when the NPC is a quest-critical NPC, or during quest dialogue. Edge: guards-called needs checking against the legal API before building.
Effort: slap + walk-out small; fee/pickpocket small; guards/effects medium; no combat at all (static NPCs). Balance: scale by player level, cap per day.

## Top 5 combined (suggested order)
1. Social core state + Recognition greetings (B1) - foundation, small.
2. Daily mood + personality from seed (B3, B4) - no stored data, feeds everything.
3. Persuade v1 (A) - uses seeded personality for preferred approach, DP mood feedback.
4. Opinion-driven DP mood + shared Patience (B2, E) - lights up what DP 1.3.0 already exposes.
5. Town gossip and small payoffs (B5, B6) - larger, do last.

## G. The slap, implementation options (IDEA, 2026-12-15)
- Trigger: busted roll fails twice for the same NPC (strike 2), or an instant slap when caught by a strong-tempered NPC.
- Visual, no new art: 0.15 s red screen flash (full-screen tinted UI panel), camera yaw kick (+/-6 deg, ease back), portrait jerks sideways and holds the existing `_Ang` angry portrait (DP API). Optional: reuse the vanilla "player hit" screen flash via the PlayerEntity damage path.
- Sound, no new files: reuse a vanilla DFU sound (DaggerfallAudioSource / SoundClips, e.g. a player-hurt or punch clip).
- Damage: PlayerEntity.DecreaseHealth(n), n = 2-6% max HP x NPC strength (guard/warrior 1.5x, scholar 0.5x), floor at 1 HP, 10 s global cooldown, off when HP < 25%.
- Dodge: Agility roll lets you duck (portrait swings and misses, no damage, still annoyed).
- Optional spice: Strength-based NPCs knock you out of the conversation; Red Lantern workers give a "cheeky slap" with 0 damage and a gold fee.
- Settings: `Social > SlapDamage` (on/off), `SlapPercent` (default 3), `SlapNonLethal` (on). Must be off in presets.
- Compat: damage goes through the engine health call so difficulty/armour mods apply; skip in quest dialogue and for quest-critical NPCs.
- Effort: small.

## H. Faction-flavoured retaliation (IDEA, 2026-12-15)
Same strike ladder as F/G, but the strike-2+ punishment is picked by the NPC's faction/social group and scales with how "outlaw" the faction is (a ruthlessness value 0-3 per faction in a small editable table, e.g. a loose txt/json so the user can retune it). NPCs are static flats: effects are instant, applied to the player.
- Ruthlessness 0 (commoners, merchants, scholars): slap, small gold fee, walk-out.
- 1 (guards, knights, nobles): harder slap, guards called (fine), you're ejected from the building.
- 2 (Mages Guild, temple/priesthoods, witches-style): a random minor spell on you from a short list (shock, burn, slow, silence, stun a few seconds) via the engine effect system; damage-dealing ones tuned to ~5-10% HP.
- 3 (Necromancers/Daedra cults, Dark Brotherhood, Thieves Guild): a pool that can include: stronger spell, poison, drain (Fatigue/Magicka/attribute damage that heals over time), pickpocket, curse-style debuff for a day; and a small **lethal-chance** step.
- **Assassin throat-cut:** only for the Dark Brotherhood (and optionally necromancers), only after several strikes AND low disposition, never at first bust. Make it a telegraphed, avoidable event: a warning line first ("One more glance and ..."), a visible final warning strike, then a dodge/Agility+Luck roll. Fail = massive damage (e.g. 60-90% of current HP) rather than instant death by default; instant-kill is a separate setting (`DeadlyRetaliation`, off by default, and also off in presets). Skip if player is protected (quest, cheat mode, Brotherhood member of high rank).
- Consequence scaling: rank in the NPC's faction lowers ruthlessness (members tolerate more, but betrayal hits harder at high rank).
- Settings: `Social > FactionRetaliation` (master for this), `MaxRuthlessness` (cap, default 2 so lethal-ish is opt-in), `DeadlyRetaliation` (off).
- Compat: apply effects via the engine's own spell/effect manager and damage calls so other magic/difficulty mods still work; keep the table additive and skip unknown modded factions (default ruthlessness 0).
- Effort: spell pool small-medium, faction table small, lethal step small but needs care and playtests.

## I. Hit type: slap vs punch (IDEA, 2026-12-15)
Hit type is picked per NPC (from faction/social group, class, gender-neutral, and personality seed) and is just a profile on top of G/H: **Slap** = 2-6% max HP, short flash, small camera yaw. **Punch** = 5-12% max HP, stronger camera kick plus brief stagger (0.3 s view dip), small chance to also drain a little Fatigue. Warriors, guards, drunks, orc/brawler NPCs, Fighters Guild and underworld lean punch; nobles, scholars, priests, merchants, Red Lantern lean slap (or a dry fee). Mages/necromancers use spells (H). Heavier hits keep the same caps, cooldown, floor at 1 HP and dodge roll. Setting: `HitStyle` (Auto / SlapOnly / PunchOnly).

## J. Temples by deity (IDEA, 2026-12-15)
Temple NPCs use a per-deity retaliation profile (same editable table as H, one row per temple faction; unknown/modded temples default to "throw out"). The temple's faction/deity must be verified in the faction data before building.
- **Akatosh**: stern, orderly. Warning line, then thrown out; never physical.
- **Arkay**: calm, death/life. Thrown out; if you keep it up, a short "weakened" debuff (reduced Fatigue regen for a bit) as a mild curse-like consequence, no damage.
- **Dibella**: the goddess of beauty and love, so very tolerant: laughs it off, tolerates far more strikes, then a dry fee or a polite refusal. Never violent.
- **Julianos**: scholarly scolding; thrown out with a lecture line and a short "dull-witted" Intelligence debuff (minutes) at most.
- **Kynareth**: gentle; thrown out, nature-flavoured line, never harm.
- **Mara**: very peaceful and forgiving; high tolerance, then thrown out. Never harm.
- **Stendarr**: merciful but righteous: thrown out; against repeat offenders he can "smite" in the sense of a guard call (fine), not injury.
- **Zenithar**: trade/work: a fee/fine, then thrown out.
- **Daedric/dark temples** (Molag Bal, Sheogorath, witches, etc. if present) follow H ruthlessness 2-3 with spells; Sheogorath-style may do something silly (random harmless effect).
- Common rule: good-willed deities never do HP damage by default; the default consequence is "thrown out + day-long refusal + small rep loss with the temple". Priests are never lethal. Optional per-deity tolerance (strikes before action) is the main tuning lever.
- Setting: `TempleBehaviour` (Auto per deity / AlwaysThrowOut). Deity table is a loose editable json so the user can rebalance without a rebuild.

## K. More social ideas (IDEA, 2026-12-16)
All use static NPC flats, the Social core, existing portrait moods and text; no new art/sound.
1. **Positive "reward" mirror of Eyes-up**: respectful behaviour (eyes up, polite tone, not lingering) slowly raises opinion; high opinion gives a compliment line, a free tip, a small discount.
2. **Flirt/charm (opt-in, tasteful)**: Personality vs NPC patience, tied to Dibella/Red Lantern/tavern NPCs; success = warmer greetings and a rumour, fail = polite refusal or a slap (I).
3. **Bribe option in Persuade**: pay gold to skip rounds; scales with NPC greed (personality from seed) and faction (guards risky: can backfire as a crime).
4. **Intimidate with consequences**: Coerce works better with high level/armour/Strength, but leaves a "scared" flag: NPC refuses the day, guard call if they're brave.
5. **Gift giving**: hand an NPC a gold amount or an item type they like (seeded preferences, e.g. a potion for scholars) to raise opinion once per week.
6. **Favour economy**: NPCs ask for a tiny errand (deliver note, find item) via dialogue text only; reward is an opinion bonus or an info tip. Uses the existing quest-offer module.
7. **Reputation by area**: town-level "opinion of you" (average of recent NPC opinions) tints greetings and a faint HUD note when entering a shop; stays additive, no price change unless enabled.
8. **Time-of-day mood**: tired late, chatty in the tavern evening, busy mid-day; changes greeting pool and Persuade difficulty.
9. **Overheard gossip**: standing near groups of flats shows a one-line rumour (text only), seeded per town/day; ties to Social core deeds.
10. **Apology / making up**: a "sorry" option after a bust that costs gold or a favour and restores opinion; refused day-lock can be shortened. Gives players a way back from consequences.
11. **Lie/bluff**: claim a guild rank or title to get info; seeded NPC suspicion; failure = rep hit with that faction.
12. **Disguise-aware reactions**: if the player has hat/cloak/helmet (equipment slots), NPCs recognise you less (Recognition B1) and are slower to Eyes-up awareness.
13. **Intoxication & hunger**: drunk player: easier Joke, harder Admire; hungry/bad hygiene (just flavour text) alters greetings. Only where the engine already has that state.
14. **Witness penalty**: a bust in front of other NPCs (same building) raises the consequence; busts in quiet/empty places are cheaper. Counts nearby flats/mobiles.
15. **Dialogue-skill training**: successful social acts tally Etiquette/Streetwise/Stealth (already hinted), plus an optional small "Persuasion skill rank" display via text only.
Best next picks for fit: 10 (apology), 5 (gifts), 7 (area opinion), 14 (witness).

## L. Expanded Talk: ask NPCs about themselves (IDEA, 2026-12-16)
Today Talk only has the vanilla topics and the name is learned from the answer (HideNames). Idea: add personal questions to the Talk list, answered from data the NPC already carries. Additive: vanilla topics, AD topics and quest topics stay; our rows are appended only when `Social > AskAboutThem` is on. Same left-list row style as now, text only, no new art/sound.

**Data we can read (TalkManager.npcData + StaticNPC.Data / MobileNPC, mostly already used by RefusalLines/GreetingLines):** race, gender, socialGroup, guildGroup/faction (name, parent faction, children, type), building type/quality (shop, tavern, temple...), region/town, faction rep toward the player, nameSeed, and anything we add to NPCFR JSON. Not available on flats: birthplace, age, true rank (rank isn't stored on a flat; derive a title from faction type or a seeded rank). Treat "birthplace/age/family" as generated flavour (seeded), and consider extra fields in NPCFR JSON (Bio: homeTown, trade years, hobby, opinion tags) so Weeberfall authors can override the generated answers. NPCFR exposing more stats is only possible if the JSON supports new keys; check before relying on it.

**Questions (each a row, grouped under Talk > "About you"):**
1. "Who are you?" (name; already the HideNames reveal path, kept consistent)
2. "What do you do here?" (role from building type + faction)
3. "Who do you work for / which guild?" (faction name; sly factions may refuse or lie)
4. "Where are you from?" (race + region; generated hometown seeded per NPC unless NPCFR sets it)
5. "Are you [race]?" / race flavour (e.g. Orc, Khajiit lines already exist for greetings)
6. "How long have you lived here?" (seeded years)
7. "What do you think of [faction/temple/guild/ruler/town]?" (opinion tags from personality seed + rep)
8. "Do you have family?" (seeded: spouse/children/none)
9. "What do you do when you're not working?" (hobby from seed + building)
10. "Do you know anyone I should talk to?" (points to a real nearby NPC/building; ties to gossip B6)
11. "What are you afraid of?" / "What's your dream?" (high opinion only; unlocks a personal hook or favour, ties to K6)
12. Faction-specific: guild rank, how to join, creed or deity (temples: the deity; ties to J).

**How answers stay consistent:** every answer is a pure function of (nameSeed, buildingKey, question id), not of rolls at ask time: seeded exactly like TalkManager's knowledge roll (same NPC = same answer, no reload exploits). Anything the player learns is saved in the Social state: `Learned[questionId] = value` per NPC (saved with the game, like KnownNames), so the second ask repeats the same line and the player can review it. If HideNames is on, "Who are you?" reveals the name first, and some questions are locked until the name is known.

**Gating by disposition and skills (additive to vanilla rolls):**
- Disposition < 0: only 1-3 answered, rest refused with a line. Disposition 30+: unlocks personal rows (family, dream).
- Etiquette/Streetwise via the current tone alters the odds as vanilla does; Persuade (A) can unlock a refused row; Bribe (K3) can buy an answer from greedy NPCs.
- Sensitive questions (faction/guild, fears, family) spend Patience and can annoy; asking too many in a row triggers the same strike path as other social acts.
- Sly factions (Thieves Guild, Dark Brotherhood) lie or deflect unless disposition/rank is high: the answer shown is a seeded cover story and the true one needs a rank check.

**Lines:** one new loose txt, e.g. `AboutLines.txt`, sections by `[About:<question>:<mood>:<social group/faction/race>]`, same loader and placeholder pattern as GreetingLines/RefusalLines; a dialogue writer thread can fill the pools in bulk (many variants per question, mood-aware, faction-aware). Generated hometown/hobby tables go in the same file so they can be edited without a rebuild.

**Feasibility (from existing code):** adding rows to the Talk list is the same kind of hook as ConversationQuests (quest offers) and the service rows; reading NPC data is already done in RefusalLines. Main risks: Advanced Dialogue topic list differences (must append, not replace; test with AD), line volume, and keeping answers consistent when NPCFR flats are swapped. Effort: first version small-medium; the writing is the big part.

**Recommended first version:** 5 rows under Talk (Who are you / What do you do here / Which guild do you serve / Where are you from / Do you have family), answers from seeded tables + building/faction/race, per-NPC `Learned` saved, disposition gate (below 0 refuses, 30+ unlocks family), one setting, one loose txt of lines. No lying factions, no NPCFR schema change, no Persuade/Bribe hooks yet.

## M. Expanded Talk, user feedback 2026-12-16 (updates L)
- **Skipped for now:** generated birthplace, age, rank and the NPCFR JSON key idea. First version uses only data that exists (race, gender, faction, building, region, rep, nameSeed). "Where are you from?" and "How long here?" are dropped from v1; "Do you have family" stays only if fully seeded text, otherwise defer.
- **Goal:** the player asks NPCs about visible/real traits through Talk.
- **Race questions** ("What are you?" / "What do you think of ...?"): for visually obvious races (Redguard, Orc, Dark Elf, Khajiit, Argonian, High/Wood Elf, Nord, Breton) the player's line is the pointed one ("You're not from around here, are you?" style) and the NPC may answer with a "you can see for yourself" tone: stating the obvious, mildly amused, proud, wary or tired of the question depending on mood, race, social group and disposition. Not sarcastic by default: a small share of lines are dry/amused, most warm or matter-of-fact. Same race as the player: friendlier kinship lines. Prejudice-flavoured lines are kept mild and mood-gated; low disposition = curt, never abusive.
- **Faction questions ("Which guild do you serve?" and "What is this place?"):** split into answer styles per faction, from a small editable table:
  - **Proud** (temples, guards, knights, Fighters Guild, Mages Guild, nobles): answer openly, often stating the obvious when asked inside their own building ("This is the Mages Guild. We... cast spells."), warm or dry-polite; not sarcastic as a rule.
  - **Neutral** (merchants, commoners, scholars): plain answer.
  - **Secretive** (Thieves Guild, Dark Brotherhood, witches/Daedric cults, smugglers): deflect or deny ("Never heard of it"), cover story from a seeded list (courier, cook, fence); truth only with high disposition AND (player rank/membership or successful Persuade/Intimidate/Bribe). Pushing too hard costs Patience and can start the retaliation ladder (F-J).
  - Asking about a faction the NPC does not belong to gets a rumour-style answer based on rep (ties to town gossip).
- **Building context rule:** if the question is obvious from where you stand (temple NPC in temple, mage in guild hall, guard in barracks), the answer can acknowledge it ("You're standing in it") with a mood/line variant.
- **Player line follows tone:** every question has Polite/Normal/Blunt wordings shown in the left list like current topics ("Pardon me, which order do you serve?" / "Which guild are you with?" / "You with a guild or what?"), and the tone and Streetwise/Etiquette results shift the NPC's mood on top of vanilla rolls. Players with high Etiquette get more open answers from proud factions; Streetwise from secretive ones.
- **Missed / to add:**
  1. Player-side race/class/rank matters: a Nord asking Nords, Fighters Guild member asking guards, Thieves Guild rank unlocking secret answers.
  2. Asking about the NPC's own *race* vs the NPC's *opinion of other races* are different rows; keep both optional.
  3. Add "Never mind" / polite exit lines so refused questions do not feel like dead ends.
  4. Questions should not repeat endlessly: once learned, show a muted "(asked)" or auto-fill the logbook, and let repeat asks give a "As I said..." line.
  5. Record what the player learned in the existing Logbook/Copy to Logbook so it persists and is reviewable (supports secret faction knowledge as a clue).
  6. Hidden-info consequences: learning a secret should be remembered (flag) so the NPC reacts later if the player blabs it; optional.
  7. Mood from DP (angry/happy) should visibly follow the answer.
  8. Compatibility: with AD, append rows only; if the topic list API differs, fall back to vanilla.
  9. Gate sensitive rows in Immersive (HideNames) mode: ask name first.
  10. Writer thread needs a spec: sections [About:Race:<race>:<mood>], [About:Faction:<style>:<faction>:<mood>], [About:Place:<building>], tone variants for the player lines.
- **v1 now:** rows: Who are you / What do you do here / Which guild do you serve / What are you (race, for visually distinct races) / What do you think of [race of NPC or player], with tone-variant player lines, faction style table (proud/neutral/secretive), Learned saved per NPC and pushed to the logbook. Everything else deferred.
- **Line-writing rules apply (from dialogue-lines memory, user 2026-12-16):** no line may assume a setting, prop, posture or activity; NPCs are flats in any place; no stage directions (*winks*), only spoken sounds (Haha, Hmph, Ahem); lore-friendly per faction/race/gender; use the existing loader variant keys. So "stating the obvious" answers must work without naming the place ("Isn't that rather obvious?", "Take a guess.", "You tell me, friend.") and the "You're standing in it" building line above is dropped unless it is keyed to a real building type and worded without props.

## N. Expanded Talk, round 3 (IDEA, 2026-12-16)
- **Missed items from M are all accepted into the list** (player race/class/rank matters, race-vs-opinion rows, polite exits, repeat-ask lines, logbook copy, blab-a-secret flag, DP mood follows answer, HideNames ordering, writer spec). They are part of the v1+ plan, in this order: logbook/Learned + repeat lines first, secret flag and blab consequences later.
- **"Who are you?" is Advanced Dialogue's** (confirmed in HANDOFF: AD custom topics Buy an ale / Any advice / Who are you; vanilla has no name topic, only a greeting name when reaction <= 0). Rule: if AD is present, use AD's "Who are you?" row and answer (the mod already learns the name from any answer containing NameNPC); if AD is absent, the mod adds its own "Who are you?" row with the same effect, so names stay learnable. Detect AD by the window type (ADTalkWindow) or its row text; never show two rows.
- **Known-info panel (right side, under the name):** a short text list below the NPC name of what the player has learned about this NPC, filled as rows are answered (Name is the heading; then e.g. Race, Role, Guild, Opinion of races, Family when learned). Source = the per-NPC `Learned` record in the Social save data. Style = same floating text as the name/disposition (no box), small, right-aligned, left-anchored/right-anchored like the other right-column labels; max ~6 lines, long values trimmed; hidden in History mode like the name. Unknown things show nothing (no "???") or a muted "?" if the user prefers (setting). Interacts with disposition label at y 181/190: needs a layout pass so the panel sits between name (y 4) and disposition.
- **More misses to consider:**
  1. Stranger NPCs: show race/gender only if visually obvious without asking (the sprite shows it), so the panel can pre-fill Race for distinct races only after a question or never (decide).
  2. Secret answers (cover stories) must be marked "told me" vs "true" so the panel can show "Says: courier" until verified.
  3. Learned data for mobile NPCs expires with the NPC; only static flats keep it.
  4. Clearing: new game/save loads via ImmersiveSaveData (already saved).
  5. Panel should be a setting (`Immersive > ShowKnownInfo`, default on under the master).

## O. Handoff decisions 2026-12-16 (sent to build + writing threads)
- Cover story marker: dropped from v1. (Meaning was only: a secretive NPC's invented answer would be shown in the panel as hearsay, but it is not needed yet.)
- Mobile NPCs keep nothing: agreed.
- Visually obvious race is shown in the panel only after the player has asked: agreed for now, may change.
- Hidden info stays hidden: the NPC name should be hidden too, not shown as "Stranger". Bug/fix for the build thread: the right-side name label currently shows "Stranger" while HideNames is on; change to an empty/no label (or muted "?") until the name is learned; behave the same for the known-info panel.
- Sent to: build thread (Build Oblivion-style dialogue mod) = Expanded Talk (L, M, N), AD vs non-AD "Who are you?" rule, known-info panel, name-label fix. Writing thread (Write dialogue for conversation mod) = AboutLines.txt spec.

## P. Showing whether a tone roll worked (IDEA, 2026-12-16)
**What vanilla actually does (TalkManager.cs, checked):** per question, `GetReactionToPlayer_0_1_2` returns 0/1/2 (dislike / neutral / like), used to pick the answer text. Polite = Etiquette roll, Blunt = Streetwise roll (+5 pass / -10 fail, plus social-group modifier, plus Personality/5); Normal has no skill roll. The result is cached per tone for the whole talk session (`toneReactionForTalkSession`, reset when the conversation ends) and is only recomputed when the tone changes. The NPC-specific threshold (rollToBeat 0-20) is seeded per NPC, so it is the same every time. Vanilla keeps NO per-question disposition change; the Disposition number (`reactionToPlayer`) is fixed at conversation start. So any bar or +/- tick is our own value (the Social per-NPC record), not a vanilla one. What we CAN read: the 0/1/2 result and whether a skill roll happened (tone != Normal).

**Options (1-5 each; Fit = Daggerfall feel, NoPortr = works without portraits/DP, Effort 5 = cheapest, Immerse, Clean = low clutter):**
| # | Option | Fit | NoPortr | Effort | Immerse | Clean | Notes |
|---|--------|-----|---------|--------|---------|-------|-------|
| 1 | Plain line "Etiquette: Passed/Failed" | 3 | 5 | 5 | 2 | 4 | Clear but game-y; mirrors Daggerfall's own skill messages |
| 2 | Immersive readout ("Your bluntness lands badly") | 5 | 5 | 4 | 5 | 4 | Best fit; 3 results x 2 tones x variants of text; tint soft green/red |
| 3 | Portrait shake (side shake = bad, small hop = good) | 3 | 1 | 3 | 4 | 4 | Needs DP/portraits; fun for Weeberfall users |
| 4 | Green check / red X | 2 | 5 | 4 | 2 | 3 | Modern UI icon; clashes with DF look; needs glyphs/art |
| 5 | Recolour the NPC's reply text green/red | 3 | 5 | 5 | 3 | 5 | Cheap, but our script already uses white/gold for speakers; can confuse |
| 6 | Custom good/bad portrait art for every NPC | 4 | 1 | 1 | 5 | 5 | 200+ NPCs; not realistic. DP moods (`_Ang`/`_Hap`) already give a free version (#8) |
| 7 | Progress bar / disposition meter | 3 | 5 | 2 | 3 | 2 | Only works with our own per-NPC value (Persuade/Social core); good later, clutter risk |
| 8 | Use existing DP mood/reaction (`SetMood`, `PlayReaction` Win/Los) | 4 | 1 | 5 | 4 | 5 | Already built (DP 1.3.0 + DpMood); only visible with DP and portraits |
| 9 | Let the reply wording carry it (vanilla already has cold/neutral/warm answer records) | 5 | 5 | 5 | 5 | 5 | Free; but subtle; best as the base layer |
| 10 | Tone marker flashes briefly (top-left tone label tints green/red for ~1 s) | 4 | 5 | 5 | 3 | 5 | Minimal, tied to what the player pressed |
| 11 | Small "+1" / "-1" tick next to the Disposition number (fades) | 3 | 5 | 4 | 3 | 4 | Needs our own per-NPC value; do only if disposition really changes |
| 12 | HUD message at the top like DFU's own text ("Your Etiquette improves", "He frowns") | 5 | 5 | 4 | 4 | 3 | Native look; may stack with other HUD text; hidden by some HUD mods |
| 13 | Tiny camera nudge/FOV pulse (bad = recoil, good = lean in) | 3 | 5 | 3 | 3 | 5 | Can feel off with the portrait zoom; motion-sickness risk |
| 14 | Existing vanilla sound clip (soft chime vs dull thud) | 4 | 5 | 4 | 3 | 5 | No new files; optional; audio can annoy, keep off by default or quiet |
| 15 | Body-language narration ("He frowns.") | 3 | 5 | 4 | 4 | 4 | Conflicts with the no-stage-direction rule for NPC lines; only as the readout in #2 phrased from the player's side |

**Recommended default (setting `Social > ToneFeedback`, on by default, off in nothing else):**
- **Base = #9 + #2 + #10:** the NPC's reply already shifts wording; add a one-line floating readout in the existing subtitle/tone area ("Your bluntness lands badly.", "Your courtesy is well received.", "They seem unmoved.") in a muted green/red tint, shown ~3 s, and a brief tint flash on the tone label. No art, no new sounds, works without portraits.
- **Auto extras when available:** #8 DP mood/reaction when DP is installed (already wired).
- **Optional toggles (default off):** #3 portrait shake (DP only), #14 sound, #12 HUD message variant, #11/#7 disposition tick or bar only when the Social core (Persuade etc.) actually changes a per-NPC value.
- **Avoid:** #4 icons and #6 custom portraits.
- Readout wording: separate small loose txt (e.g. `ToneFeedbackLines.txt`) with variants per tone and result, plus faction/race flavour optional; writing thread can fill it. Skill name appears only if the user enables "ShowSkillNames" (so the default stays in-world).
- Notes: Normal tone has no skill roll, so only wording-based feedback shows ("They answer evenly."). Vanilla caches the roll per tone per session; our readout should fire when the result is first shown and when the tone changes, not on every question (otherwise it repeats the same message).

## Q. Glance checks beyond race (IDEA, 2026-12-16)
Context: build thread v0.22.3 has a race glance check (Orc, Redguard, Dark Elf, Wood Elf, High Elf, Khajiit, Argonian known on sight if Intelligence + Streetwise/4 >= 40). Extend the same idea to faction, class, rank, wealth, mood, lies. Nothing here writes to the player's Logbook; results only feed the known-info panel (section N) as "looks like ..." entries, kept per NPC.
**Note on skills:** DFU has NO Judgment skill (that is Morrowind/Oblivion). Usable skills: Etiquette, Streetwise, Mercantile, Medical, Stealth, Pickpocket, Lockpicking, Backstabbing, Critical Strike, the weapon skills, the magic school skills (Destruction, Restoration, Illusion, Alteration, Thaumaturgy, Mysticism), and the languages (Orcish, Harpy, Giantish, Dragonish, Nymph, Daedric, Spriggan, Centaurian, Impish). Stats: Intelligence, Willpower, Agility, Personality, Luck. Also available: faction membership and rank (PlayerEntity guild memberships), faction reputation, level.

**Three tiers (applies to every check):**
- **Guaranteed:** obvious by uniform/symbol/place. No roll; shown at once.
- **Rolled:** needs a skill/stat roll, seeded per NPC (same result every time, no reload exploits), cached per conversation.
- **Never visible:** only learned by asking, a high-rank/high-skill reveal, or Persuade/Bribe/Intimidate.
Hidden facts the player cannot learn by sight must not be leaked by the label colour or portrait.

**Candidates (Fit / Effort / Reward 1-5; Effort 5 = cheapest):**
| # | Check | Tier | Ties to | Fit | Effort | Reward |
|---|-------|------|---------|-----|--------|--------|
| 1 | Temples (robes, holy symbols): temple faction | Guaranteed (deity: rolled for the specific god only if player lacks knowledge; Intelligence + Etiquette/4 >= 25) | Etiquette, Intelligence | 5 | 5 | 4 |
| 2 | Guards, knights, soldiers (uniform, armour) | Guaranteed; knightly *order* rolled (Intelligence + level) | Intelligence, faction membership | 5 | 5 | 4 |
| 3 | Mages Guild members (robes, staff) | Mostly guaranteed in a guild building; away from it rolled (Intelligence + Alteration/Mysticism/4) | magic school skills | 4 | 4 | 4 |
| 4 | Fighters Guild/Mercenaries (weapon, scars) | Rolled (Intelligence + weapon skill/4) | weapon skills | 4 | 4 | 3 |
| 5 | Nobles and rich NPCs (clothing quality) | Rolled (Etiquette + Mercantile/4); flats' appearance is fixed by Weeberfall art | Etiquette, Mercantile | 4 | 4 | 4 |
| 6 | Thieves Guild / Dark Brotherhood (disguised, secretive) | Never visible by default; rolled only for high Streetwise AND Stealth/Pickpocket (Streetwise/2 + Pickpocket/4 + Intelligence/4 >= 70) or if the player is a member (rank bonus) | Streetwise, Pickpocket, Stealth, membership/rank | 5 | 3 | 5 |
| 7 | Witches / Daedra cultists / necromancers | Rolled for dark robes/symbols (Intelligence + Mysticism/Daedric language/4); Daedric language skill lowers the threshold | Mysticism, Daedric, Willpower | 4 | 3 | 4 |
| 8 | Class / occupation (merchant, scholar, farmer, sailor) | Rolled lightly (Intelligence + Streetwise/4) | Streetwise | 3 | 4 | 3 |
| 9 | Guild rank / seniority (insignia) | Rolled; stronger if player is in the same guild (rank difference bonus) | membership rank, Intelligence | 4 | 3 | 3 |
| 10 | Wealth (rich/poor look) | Rolled (Mercantile + Intelligence) | Mercantile | 3 | 4 | 3 |
| 11 | Health/illness/injury | Rolled (Medical + Intelligence/2) | Medical | 3 | 3 | 3 |
| 12 | Mood (angry, afraid, bored) | Rolled (Personality + Etiquette/4), seeded daily mood | Personality, Etiquette | 4 | 3 | 4 |
| 13 | Lying / suspicious answer (cover story detected) | Rolled when a secretive NPC deflects: (Intelligence + Streetwise/4 + Luck/10) vs a seeded Deception value | Intelligence, Streetwise, Luck | 5 | 3 | 5 |
| 14 | Language spoken / accent (race hint) | Rolled; skilled languages (Orcish, etc.) reveal race or origin | language skills | 3 | 3 | 2 |
| 15 | Armed or armoured NPC (threat) | Guaranteed if weapon visible on the sprite; else rolled | Intelligence, Luck | 3 | 3 | 3 |
| 16 | Reputation: "has heard of you" recognition | Rolled by your faction rep/level; NPC reaction line | faction reputation, Personality | 4 | 3 | 4 |

**How it connects to Secretive factions (section M):** secretive NPCs (Thieves Guild, Dark Brotherhood, witches) are "never visible" by default, so they show nothing on the panel; they deflect when asked about their guild. A success on check 6 or 13 does not reveal the NPC outright but upgrades the line to "Something about them seems off." / "They are lying." and allows the player to press (Persuade/Intimidate/Bribe). Members see their own guild automatically (rank decides how deeply: rank 0 = "one of us", higher = who runs what). Failing a Secretive-faction press costs Patience as before and can trigger the retaliation ladder (F-J).

**Surface:** output uses the known-info panel (section N) as "Looks like: temple servant", "Seems: nervous", never as a Logbook entry. Wording from a loose `GlanceLines.txt` (writing thread) with the same variant keys. Setting `Social > GlanceChecks` (on by default under the master); per-check toggles optional.

**Recommended first set (small, mostly guaranteed + a few rolls):**
1. Temples (guaranteed) and Guards/Knights (guaranteed), including deity for temples when Intelligence + Etiquette/4 >= 25.
2. Mages Guild and Fighters Guild (guaranteed inside the guild building, rolled outside).
3. Nobles/wealth (Etiquette + Mercantile) and mood (Personality + Etiquette).
4. Secretive tier: check 6 (hidden Thieves/Brotherhood) and check 13 (lie detection) tied to Streetwise + Pickpocket/Stealth, with membership reveal.
Later: class, rank, health, language, recognition, armed.

## R. Intelligence gates "guaranteed" glance checks (user, 2026-12-16)
Rule: guaranteed (tier 1) checks are only guaranteed for a normal-or-better mind. Uses the live Intelligence stat (so Drain/Fortify Intelligence spells and potions also matter; the engine's `Stats.LiveIntelligence`).
| Intelligence | Label | Guaranteed checks | Rolled checks |
|---|---|---|---|
| 1-9 | vegetable-like | Never succeed. Nothing is recognised; the panel stays empty. | Impossible |
| 10-19 | idiotic | 25% to notice (seeded per NPC per day), only for the loudest cases (armour, guard uniform, temple robes) | Only if the formula still passes |
| 20-29 | half-witted | 50% | Rarely pass (formulas add Intelligence) |
| 30-39 | dim | 75% | Pass less often; race glance threshold 40 already excludes most |
| 40+ | normal and above | 100% (true guaranteed) | Normal formulas |
- The seeded roll means the same NPC gives the same result on the same day (no reload exploits); a new day can re-roll so the dim player sometimes catches it.
- Feedback uses the readout line pattern (section P) in the player's voice, e.g. "You squint, but can't make anything of them." for the failed glance; no insulting wording of the player aimed at the user, keep it flavour only. Loose `GlanceLines.txt` variants per band.
- Normal-intelligence players never see the gate; it only appears for low-Intelligence characters (rare, but also for drained Intelligence), so it costs nothing for most.
- Same thresholds apply to the Secretive-tier checks (they were rolled anyway, so Intelligence is already part of their formulas).
- Setting: `Social > IntelligenceGate` (on by default under GlanceChecks).
- **Correction (user, 2026-12-16): no failed-glance flavour line.** The UI has no place for it (top subtitles = name/question/reply, right column = name + known-info panel, bottom = rows). A failed or gated glance is silent: the panel simply shows nothing for that fact (optionally a muted "?" via the same setting as unknown entries in section N). `GlanceLines.txt` is only needed for successful readings ("Looks like: ..."). Section P's readout stays for tone feedback only.

## S. Built-side social design rules (from the build thread, 2026-12-16)
Agreed with the user and now in HANDOFF.md under "Social design rules". Use them for every future social feature:
- Social reads use 70% Personality + 30% Intelligence (`SocialMind`). Knowledge reads use 70% Intelligence + 30% Personality (`KnowledgeMind`). If either stat is under 10, only the loud cases show.
- `ClassRespect(c)` gives the NPC-class Intelligence bonus; `GlanceChecks` has the helper functions.
- The info panel shows identity only, with no "Seems:" lines (so mood and similar readings from section Q do not go in the panel).

## T. Decisions (user, 2026-12-16)
- **Logbook:** the mod never writes to the player's Logbook on its own. The player's own "copy to logbook" stays their choice. (Build thread: remove the v0.21.0 auto-logbook of first learned facts.)
- Persuade/Bribe as a bar vs 3-round result: undecided.
- Opinion as real disposition vs mod-only: undecided; depends on the per-NPC social framework design.
- **Gifts and bribes use items** (needs an inventory hook). Gold is reserved for bribes if implemented.
- **Area opinion changing prices:** no, for now.
- **Flirt/charm:** if it means casting a spell, yes (a real engine spell). If it means social flirting/charming dialogue, probably not; undecided.

## U. Existing DFU mechanics a disposition system must respect (checked in engine source, 2026-12-16)
Sources: TalkManager.cs, PlayerEntity.cs, PersistentFactionData.cs, FormulaHelper.cs (Interkarma/daggerfall-unity, master).
1. **Disposition number is fixed per conversation.** `reactionToPlayer = GetReactionToPlayer(npcFactionData)` is computed when you start talking: faction.rep + BiographyReactionMod + PlayerEntity.GetReactionMod(socialGroup) + SGroupReputations[socialGroup]. It is not changed by questions. (Mobile NPCs use the "People of <region>" faction; static NPCs walk up to their nearest non-group parent faction.)
2. **Reputation is per FACTION, not per NPC.** Faction rep is clamped -100..100 (`PersistentFactionData`). ChangeReputation(id, amount, propagate) hits allies (+half) and enemies (-half) and the faction hierarchy (children half, root full), knightly orders and temples also propagate to their generic faction. So any per-NPC opinion we add must be a SEPARATE saved value that adds on top, never edits faction rep for small things (use faction rep only for real consequences, like the existing -1 on a bust).
3. **Four existing reputation layers:** faction rep (guilds, temples, orders, people), social-group rep (SGroupReputations, from quests/deeds), biography reaction mod (character creation answers), live reaction mods (spell/effect ChangeReactionMod per social group, not serialized). Plus **legal reputation per region** (-100..100), lowered by crimes (reputationLossPerCrime table), which also lowers the region's "People" faction rep by half the loss.
4. **Normalization:** every 112 game days all faction and legal reps drift 1 point toward 0 (NormalizeReputations). Our per-NPC opinion should decay similarly (e.g. daily or on the same cadence) so it matches the feel.
5. **Thresholds:** reaction < -20 or alreadyRejectedOnce = NPC will not talk (our Refused path); minLikeReaction 10, minVeryLike 30 pick the greeting; the mod's Angry/Neutral/Happy mood uses the same numbers. Thresholds for our own states should line up with these.
6. **Tone roll:** 0/1/2 outcome per tone, cached per conversation; modifiers etiquette {-10,5,10,15,-15} and streetwise {10,5,-10,-15,15} by social group; Personality/5 + question-type bonus; Etiquette/Streetwise skill tally +1 once per tone per conversation. Our rolls should tally these skills the same way, not invent new advancement.
7. **Per-NPC seeded randomness:** vanilla seeds rolls from the NPC's object hash (DFRandom.Seed) so the same NPC gives the same answer; we already do that. Mobile NPCs have no stable identity; static NPCs key = nameSeed + building.
8. **Prices:** `FormulaHelper.CalculateTradePrice` uses merchant level from shop quality, player Mercantile and Personality only; vanilla does NOT use NPC disposition or faction rep for prices. There is an official override hook (`TryGetOverride("CalculateTradePrice")`, via FormulaHelper.RegisterOverride) so a mod discount is possible, but it can only be one override (conflicts with other pricing mods) - another reason to keep prices out of v1.
9. **Guilds:** rank comes from faction rep and skills; guild reps are part of GetReactionToPlayer for guild NPCs; membership changes via Guild services. Don't touch ranks.
10. **Crime and guards:** crimes go through PlayerEntity.CrimeCommitted + LowerRepForCrime; arrest -> court. Our retaliation fines should reuse this path, not invent a parallel one.
11. **Quests:** quest NPCs/offers have their own greeting and rep rules; keep the mod out of quest dialogue (already the rule). Quest completion changes faction rep and SGroup rep; our opinion value should only read those, never write.
12. **Vanilla UI shows disposition? No**, it is only used for greetings/answers; the mod's number is our own display. Other talk mods (Advanced Dialogue) read the same TalkManager values, so do not change `reactionToPlayer` itself unless the user wants cross-mod effects (risk: AD rules would then see changed values).
13. **Save data:** mods store data through IHasModSaveData (already used: KnownNames/SocialNpcs). Per-NPC records are the right place; static NPC identity must survive Weeberfall flat swaps (key by nameSeed+building, not by sprite/flat).

**Design consequences:** (a) keep vanilla disposition as the BASE, our per-NPC opinion as an OFFSET (clamped, say -30..+30), effective = base + offset, shown in the panel; (b) offset decays toward 0 over days; (c) only real consequences touch faction/legal rep, and in small amounts; (d) tone rolls still go through vanilla; our checks only add; (e) an optional bridge that writes the offset into reactionToPlayer for cross-mod effect should be a separate off-by-default setting.

## V. Disposition framework v1 spec (IDEA, 2026-12-16, from user answers to U)
User answers: (1) vanilla disposition fixed per conversation: change that if needed; (2+3) create a new Player-NPC disposition that inherits reputations and can change inherited factions depending on severity; (4) decay: yes; (5) DP mood already follows; (6) tone rolls through vanilla; (7) seeded keys fine; (8) prices not a focus; (9) crime path reuse: yes; (10) compatibility is king.
**Data model (per static NPC, saved with the game; mobile NPC = conversation only):** `Opinion` (int, clamped -40..+40), `LastDay`, `Patience`, `Strikes`, flags (rude, favour, witnessed, gifted, apologised, etc). Existing SocialNpcRecord is the home.
**Effective disposition = vanilla base (faction/sgroup/biography/reaction mods) + Opinion.** Base is never edited.
**Making it changeable mid-conversation (answer to 1):** TalkManager.reactionToPlayer is a private field set at the start of a conversation. Two additive hooks: (a) Harmony postfix on public `TalkManager.GetReactionToPlayer(FactionData)` adds Opinion, so greetings, refusal (< -20), and other mods reading it see the shared value; (b) when Opinion changes mid-conversation, write the new total to the field by reflection (mod already reads it) and clear `lastToneIndex` so the next question rerolls the 0/1/2 tone roll with the new value (cached per tone otherwise). Setting `Social > SharedDisposition` (on by default) toggles (a)+(b); when off, the offset only affects our own features and mood. Compatibility: postfix only, clamped, never runs when the master is off, guarded by try/catch; AD reads the same field, so it just sees a slightly different number.
**Decay:** Opinion moves 1 toward 0 per in-game day (or every 7 days; tune), faster for low-patience NPCs; anything reaching a refusal threshold keeps its day-lock.
**Severity tiers (what an action may change):**
- Tier 0 words/minor (tone success, small talk, repeat ask, small gift): Opinion only (+/-1..3).
- Tier 1 notable (busted stare, persuasion, apology, bribe/intimidate result): Opinion +/-3..10 and faction rep +/-1 at most via `FactionData.ChangeReputation(id, +/-1)` without propagation.
- Tier 2 serious (strike-3 dismissal, assault, big gift/favour, failed bribe of a guard): Opinion +/-10..20, faction rep +/-1..3 WITH engine propagation (allies half, enemies opposite) and, for crimes, the engine crime path (CrimeCommitted + LowerRepForCrime) so fines/guards behave like vanilla.
- Tier 3 never from social acts: arrests/court, rank changes, quest results. Only vanilla/quests do these.
**Inheritance:** a new NPC starts at Opinion 0 so effective = vanilla base. The faction-wide sentiment (area/faction opinion) is an average of recent Opinions that nudges the base only through the sparing tier-1/2 rep calls, never directly.
**Rules:** every change goes through one function `Social.Adjust(npc, delta, tier, reason)` that clamps, logs (`[ConversationMode] Opinion`), tallies Etiquette/Streetwise like vanilla, updates DP mood via the existing API, and refreshes the panel. All features (Eyes up, tone, persuade, gifts, apology) call it; no feature edits faction rep on its own.
**Open decisions for the user:** Opinion range (-40..+40 suggested); decay speed; whether SharedDisposition is on by default (recommended yes, compat-guarded); show Opinion as a separate number or only in the combined disposition (recommended combined).

## W. Memory vs opinion (user, 2026-12-16)
User: NPCs should still remember having met the player even after opinion decays to 0. Correction to V/save-size notes:
- Two layers per static NPC: **Memory** (permanent: met, timesMet, lastDay, knownName/learned facts, notable flags like favour or insult) and **Opinion** (decays to 0).
- A record is deleted only when it has no memory at all. A bare "met" record is tiny (key + timesMet + lastDay, about 30-50 bytes), so even thousands stay small (a few hundred KB at worst). Raise the cap from 5,000 to ~20,000 and drop the oldest bare "met" records only past that; learned facts and flags are never dropped.
- Familiarity grows with timesMet (stranger, familiar, regular) and drives recognition greetings (B1); it does not decay, only "how long since" (lastDay) shapes the line ("it's been a while").
- Mobile NPCs remain conversation-only.

## X. Disposition display, decided (user, 2026-12-16)
- Scale: -100..+100, combined value (vanilla base + Opinion), signed, no decimals.
- Setting `DispositionDisplay`, three text modes: **Number** ("Disposition: +34"), **Word** ("Disposition: Warm"), **Both** ("Disposition: Warm (+34)"). Bar is a later option (thin hairline marker, refusal notch at -20, sliding marker for changes).
- Word bands (placeholder, aligned to vanilla thresholds): -100..-61 Loathing, -60..-21 Hostile (won't talk), -20..-1 Cold, 0..9 Neutral, 10..29 Friendly, 30..59 Warm, 60..100 Devoted.
- Immersive mode: a weak social read (70% Personality + 30% Intelligence) shows only a coarse word or "Hard to tell"; a strong read adds the number.
- Same bottom-right slot as the current disposition label.

## Y. Build-spec decisions (user 2026-12-16) and proposals awaiting OK
**Decided:** (2) SharedDisposition on by default, clamped, switchable. (3) Identity = nameSeed as the base key (+ building key), all reputation/memory built on it; NPCFR-swapped NPCs win (key must not depend on sprite/flat). (5) Migrate the existing SocialNpcRecord into the new record without losing saves. (6) v1 is opinion-only; the existing bust -1 faction rep stays; other rep outcomes are balanced later when more interactions exist. (7) Refusal at -20 uses the combined disposition. (8) Default display = Word (number) e.g. "Warm (+34)". (9) Memory ("met") is in v1. (10) All debug, logging and testing tools go into the Weeberfall Report mod first.
**Proposed (needs OK): decay.** In-game days are unreliable (travel and resting skip weeks). Lazy decay at the next meeting using effective days = min(days since last meeting, 60); opinion moves 1 point toward 0 per 4 effective days (max 15 points lost to absence), memory never decays.
**Proposed (needs OK): starting opinion changes (tiers).** Tone roll pass +2 / fail -2 (once per tone per conversation, matching vanilla's cache); busted eyes-up -3; slap/punch hit -5; dodged -2; strike-3 dismissal -10; sensitive-question flood (existing -1 disposition) becomes -1 opinion; first friendly answer of the day +1. Wired features: tone, busts/retaliation, Expanded Talk gates only.
**Proposed (needs OK): flavour words (default display "Word (number)").** -100..-61 Loathing (despises you); -60..-21 Hostile (won't talk); -20..-1 Cold; 0..9 Neutral; 10..29 Friendly; 30..59 Warm; 60..79 Fond; 80..100 Devoted. Low read: Hostile/Cold/Neutral/Friendly collapse to "Unfriendly" / "Indifferent" / "Friendly-ish" / "Hard to tell" style coarse words.

## Z. Remaining work, difficulty and order (2026-12-17, from build thread handoff social-handoff-2026-12-17.md)
Built so far (CM 0.29.0 / DP 1.6.0, nothing since v0.24 tested in game): Social core, Disposition v1, Eyes up + full retaliation, tone feedback, glance checks, Expanded Talk, immersive names, services in conversation, typed speech.
| Order | Item | Effort | Depends on | Notes |
|---|---|---|---|---|
| 0 | In-game test round of v0.24-0.29, fix findings | M | - | Biggest risk; everything new builds on untested code |
| 1 | Recognition greetings (Met/TimesMet familiarity) | S | Disposition | Data exists, lines exist (Recognize in SocialLines.txt) |
| 2 | Time-of-day / daily mood + Mood remarks | S | Social core | Seeded, no saved data; lines exist |
| 3 | Wealth, Afraid, Bored glance lines | S | GlanceChecks | Lines bundled but unused, just wire them |
| 4 | Apology | S | Opinion + dismissal state | One row, lines exist; gives players a way back |
| 5 | Witness penalty | S-M | Retaliation | Count nearby NPCs when busted; lines exist |
| 6 | Gifts | M | Inventory hook | Item preferences seeded per NPC; lines exist; user wants items |
| 7 | Persuade + Bribe + Intimidate (one engine) | M-L | Opinion, Glance lies, Gifts hook, decision: bar vs 3 rounds | Biggest payoff; unlocks secretive answers and refused NPCs; bribe = gold; intimidate has crime risk |
| 8 | Flirt/charm with a spell | M | Opinion, engine spell cast | Only the spell version approved; lines exist |
| 9 | Area opinion + Gossip | M | Opinion framework, new per-town save data | No price effect (decided); lines exist |
| 10 | Pickpocket | L / blocked | Static NPCs have no inventory | Needs a design with Skulduggery/Kleptomania/Lootable Villagers; park until compat design |
| 11 | Companions | L | Separate mod-scale feature | Own thread |
| 12 | Animalese NPC voices | M | Parked by user | Seed Social.NpcKey |
| - | Debug/test tools in Weeberfall Report | S-M | any | weeb_opinion exists; add per-feature logs and reset |
Open decisions blocking order 7: Persuade as bar vs 3 rounds; items vs gold split for gifts/bribes (decided: items for gifts, gold for bribes).

## AA. Contextual social responses (user direction 2026-12-17; replaces the Persuade minigame)
Principle (user): keep dialogue a game; do not force exterior games into dialogue. No separate persuasion minigame. Bribe, Apologize, Intimidate and Persuade (dormant logic reused) are CONTEXTUAL actions that appear only when something has happened, worded by tone and by what the player has actually done.
**Triggers (proposed, to confirm):** an NPC will not answer a question (deflection/brush-off), a bust (slap/punch/fee/fine/curse), dismissal / silent treatment / grudge, a refused conversation.
**Rows (temporary, only after the trigger):**
- **Apologize** (menu with several ways, appearing dynamically from the player's race, stats, reputation, clothing tags, tiredness, faction ties, e.g. Red Lantern/Dibella rep: "I think I have been working for the Lantern too long"; low stamina: "I must have zoned out for a moment there"; high Personality + clothed tag: "I was simply admiring the pattern on your (garment)"). Accepted or not via the NPC personality system (archetype, opinion, memory) + the player's skills + a seeded roll.
- **Bribe:** "Come on, I'm sure a little gold could change your mind?" > choose the amount. Serves both as a second try at what failed (answer, acceptance) and as a way to buy off their silence after a bust (can sit in the Apologize menu).
- **Intimidate:** "If you don't shut your mouth..." > different threats by player skill (Strength example: "I'll make sure your chosen deity sees you sooner than planned").
- **Persuade/plead (maybe):** a contextual plea using the old Persuade logic/lines, worded by tone, no rounds.
**Wording:** every row is tone-worded and tone-locked like the Ask path; all lines reuse the writer's SocialLines/ArchSocialLines pools where they fit.
**Open questions asked of the user:** see thread (2026-12-17).

### AA answers (user 2026-12-17)
1. Triggers: all contextual situations (deflection/refusal, bust/hit, dismissal/silent treatment). Later possible: intimidate as an opening move; v1 = responsive.
2. Right after the event only. A failed attempt changes what is next: failed intimidate can end in throw-out/hit/spell/conversation closing (no further option); failed apology can be retried but risks more anger ("pathetic").
3. Bribe/amount: presets plus a custom step through a vanilla pop-up input box (check DaggerfallInputMessageBox or similar numeric input before building).
4. Costs of failure are dynamic: player, NPC personality, severity of the original misstep and of the player's reaction.
5. Unavailable rows are hidden; only currently possible options show, plus greyed already-answered ones.
6. Intimidate after a bust is allowed. For a "peeking" bust all three recovery paths (bribe, threaten, smooth-talk/plead) can end with the NPC accepting that the player keeps looking. This needs the build thread to add an Upper-to-Lower portrait change (mirror of Lower-to-Upper).
7+8: explained to the user (apology reasons data file; plead row = old Persuade logic as a single roll as the smooth-talk path).

## AB. Contextual Responses build spec (final, 2026-12-17)
Replaces the Persuade minigame. Build nothing else from the old Social category plan. Read sections AA + answers, plus V/W/X for opinion rules.
1. **Concept:** after a trigger event (question deflected/refused, bust, slap/punch/fee/fine/curse, dismissal, silent treatment, refused talk) temporary response rows appear, only right after the event, once per event. Rows are tone-worded and tone-locked like the Ask path. Rows the player does not qualify for are hidden; only already-answered rows may show greyed. No separate minigame, no rounds.
2. **Row families:** Apologize (sub-menu of excuses), Bribe, Intimidate, and Smooth talk/Plead variants. Smooth talk is not the old Persuade game: it is a set of option rows that appear depending on the player's skills, Personality and affiliations (e.g. high Personality + Red Lantern / Prostitutes / Dibella tie, or same social faction as the NPC: a smooth-talk option to keep peeking in a way the NPC appreciates).
3. **Apology excuses** live in an editable data file (ApologyReasons.txt or similar): each entry = conditions (race, stats, faction rep, clothing tags, tiredness, faction ties) + tone-worded lines; the writing thread can extend it without a rebuild. Examples: Red Lantern/Dibella rep: working there too long; low fatigue: zoned out; high Personality + clothed tag: admiring the pattern on the garment.
4. **Resolution:** acceptance uses the NPC personality system (archetype, opinion, memory, glance reads) + player skills + a seeded roll (same inputs same result per day). Costs of failure are dynamic by severity of the original misstep and of the player's reaction: a failed apology can be retried but risks more anger (pathetic); a failed intimidate can end in throw-out, hit, spell, conversation closing (then no further rows); an insulting bribe costs more.
5. **Bribe amount:** three presets plus a custom step using a vanilla numeric pop-up box (verify which class exists; fall back to +/- keys). Bribe works as a second try at what failed and as buying off silence after a bust (may sit under Apologize).
6. **Peeking bust:** all three recovery paths (bribe, intimidate, smooth talk) can end with the NPC accepting that the player keeps looking. Needs a new Upper-to-Lower portrait change (mirror of Lower-to-Upper).
7. **Reuse:** keep the dormant Persuade maths (chance, archetype preferences, ClassRespect), SocialActs Bribe/Intimidate logic and SocialLines/ArchSocialLines; add new lines via the writing thread. Opinion changes through Social.Adjust only. Everything on by default, in both presets, compat with Advanced Dialogue, nothing written to the logbook, debug in Weeberfall Report.

## AC. Research: random-encounter NPC talk popups in the conversation UI (2026-12-17; research only, nothing built)
**Finding 1, the mugger popup is NOT vanilla DFU.** Searched the engine source (Interkarma/daggerfall-unity, Assets/Scripts + StreamingAssets): no "Mugger", "End of the road" or "Attempt to fool" anywhere. Vanilla wilderness/city random encounters (PlayerEntity.IntermittentEnemySpawn, RandomEncounters tables, GameObjectHelper.CreateFoeSpawner) only spawn hostile enemy mobiles; they never open a talk or Yes/No popup. So the popup comes from a mod in the user's load order (candidates found on Nexus: Basic Wilderness Encounters by Harbinger451 (talking thieves, bandits, beggars, pilgrims, troubadours), Warm Ashes Wilderness Events/Encounters (NPC Road Encounters, no source linked), Advanced Wilderness Encounters (no popups), RedRoryOTheGlen's fast-travel encounters (combat only)). Unconfirmed which one; the user's Player.log or mod list would settle it. Hooking another mod's popup needs its source/types.
**Vanilla "an NPC talks to you" moments** (all pop up non-conversation windows or boxes): quest-offer windows (DaggerfallQuestOfferWindow, already moved into the conversation by ConversationQuests), guard arrest/surrender (PlayerEntity.SurrenderToCityGuards, EnemyAttack), court window, tavern/merchant/guild/witches' coven/temple service popups (already absorbed as services), Daedra summon window, travel popup.
**Finding 2, spawning a temporary NPC for talk is feasible.** TalkManager has two entry points: TalkToMobileNPC(MobilePersonNPC) and TalkToStaticNPC(StaticNPC). Both only need a component carrying identity: MobilePersonNPC (race, gender, name, face record via RandomiseNPC/ApplyCustomPersonSettings; faction = "People of <region>", social group Commoners, portrait from CommonFaces record) or StaticNPC (NPCData: factionID, nameSeed, gender, race, billboard archive/record; filled by SetLayoutData or by reflection on the private npcData field, which NPCFR itself does). No visible flat is required: our InWorld portrait renders the talker, so the NPC can be an invisible stub GameObject (no billboard, no collider, destroyed on talk end). Everything we built keys on TalkManager state, so Social core (nameSeed key), Archetypes, FactionFeelings, glance checks, Eyes up, contextual responses (bribe/intimidate/apology/plead), disposition, DP mood, typed speech and voice would all just work, provided the stub has a stable nameSeed (for per-day memory) and a faction (for archetype/ruthlessness).
**Finding 3, NPCFR: no modification needed, but it does not cover this by itself.** FlatReplacer (numidium/dfu-mods) runs only on PlayerEnterExit.OnTransitionInterior / OnTransitionDungeonInterior, replaces Billboards on static NPCs there, and sets the portrait in OnWindowChange only when TalkManager.StaticNPC has a ReplacementBillboard. Street/wilderness stubs are never touched. Two ways to get an NPCFR identity without touching NPCFR: (A) read the same loose StreamingAssets/FlatReplacements/*.json ourselves (same schema: TextureArchive/Record, Gender, FactionId, Regions, Priority, FlatPortrait, NameBank), apply the same priority/specificity filter and pick by nameSeed like FlatReplacer does, then call TalkWindow.SetNPCPortrait with the FlatPortrait record (DP then picks mood art for that portrait id). Safest, independent of NPCFR internals. (B) reflect into FlatReplacer.Instance's private flatReplacements dictionary (works today, breaks if the field changes). Recommend A. Role mapping: each encounter role (thug/mugger, beggar, pilgrim, bandit, thief...) maps to a vanilla street/guild flat archive+record whose Weeberfall replacements supply the portrait.
**Finding 4, hooks.** Vanilla: TalkManager.TalkToMobileNPC/TalkToStaticNPC (already prefixed by us in TalkToNpc), UIManager OnWindowChange (what NPCFR uses). For the other mod's popup: a Harmony prefix on its popup method or on DaggerfallMessageBox.Show when the text matches, then open our conversation with the stub, and map outcomes back (pay = their "give valuables" branch, refuse = their combat branch, fool = their skill roll). This needs that mod's source/types (reflection/Harmony) or its cooperation; fragile across mod updates, so every hook must fail open (original popup still shows).
**Natural fit with the contextual-responses design:** a mugger demand is itself a trigger: rows Give (hand over), Bribe/plead (pay less), Intimidate, Smooth-talk/Fool (Streetwise + Personality, glance reads), Run. Outcomes become opinion/consequences (fight starts, theft, guard NPC arrives). Sentence-path rule: the encounter's opening line and every reply are tone-worded steps of one sentence.
**Risks:** (1) not knowing which mod owns the popup (or if several); (2) fragile hooks into another mod; (3) stub lifecycle (the conversation must end cleanly, no leaked GameObjects, no quest/guild-service logic expecting a real NPC; TalkManager lists "Where is", services and quest offers must be hidden for stubs); (4) per-NPC memory for one-off encounter NPCs (use encounter-scoped keys, store nothing in saves); (5) hostile aftermath (encounter spawns enemies/combat): hand control back to the other mod; (6) street mobiles already have no stable identity (memory key M|name).
**Staged plan (recommended):** 0) identify the mod(s) that produce these popups (Player.log or load order) and read their source; 1) prototype a stub NPC talk from a debug command (Weeberfall Report): spawn stub with role/archetype/faction, open our conversation, no world flat; 2) NPCFR identity via option A (portrait + name bank) for the stub; 3) add the encounter trigger rows (demand/fool/bribe/intimidate) for the mugger role using contextual responses; 4) hook the real mod's popup with fail-open Harmony prefix; 5) extend to other roles (beggar, pilgrim, troubadour, guard stop) and our own encounters.

## AD. Status snapshot 2026-12-17 evening (CM 0.50.4, social design thread)
**Done (all untested in game):** Eyes up + retaliation ladder, NPC strength, slap/punch by gender+web, scold-and-end dismissals (0.50.2); Disposition v1; Expanded Talk; glance checks; tone feedback; Second Chances family (contextual rows 0.40, sentence paths 0.43, refused-question retry "I hear you, but..." 0.49, demand/pay-up choice 0.50, setting Immersive > SecondChances 0.50.4); services as a sentence path (0.44-0.48); all rules in Web.txt (DEV-RULES.md).
**Open / backlog:** recognition greetings (Met/TimesMet), daily + time-of-day mood, wealth/Afraid/Bored glances, witness penalty, gifts (items hook), flirt/charm with a spell, area opinion + gossip (town store), pickpocket (blocked), companions, NPC voices (parked), temp-NPC encounters (back burner, section AC), player-name design (player-name-design.md, owner review in its section 15).
**Recommended next:** (1) player-name groundwork (free-text name box, town gossip store, RegionSize tag) then the name feature, because recognition greetings, gossip and guard reactions all depend on it; (2) recognition greetings + daily mood (small, lines exist); (3) witness penalty and gifts; (4) flirt/charm with a spell.

## AE. Recognition system, build brief (user go 2026-12-17)
Order agreed: 1 recognition greetings (+ line gating for "name known"), 2 notable-act events, 3 town gossip + town-size tag, 4 free-text name + player identity record, 5 player-name feature, 6 rest of backlog.
**Recognition v1 (build thread + writer):** uses SocialNpcRecord Met/TimesMet/LastDay/Opinion (static NPCs saved; street NPCs conversation-only). Familiarity bands (stranger / seen before / familiar / regular) come from Web.txt rows (Web.cs), not C# formulas: conditions TimesMet, days since LastDay (effective-day rule from section Y), Opinion, NpcArch, NpcGuild/NpcSocial, Rep, race, gender, tone, cloth/Look tags, DisguiseAware (hooded/masked lowers recognition). Greeting variants by band + time since + opinion; reuse the greeting pipeline (EyesUpHere.PickLine / GreetingLines keys, Arch keys). The first greeting of a conversation only; no name use (player name unknown by default per player-name design). A regular who never learned your name may ask it later (belongs to the name feature, not v1). Setting Immersive > Recognition (on, both presets), self-test cases, log lines "[ConversationMode] Recognition", debug in Weeberfall Report.
**Line gating (same version):** lines that would use the player's name carry a "needs name" marker / are skipped when the NPC does not know it; %pcn scrub verified with Graphify.
**Writer:** new RecognitionLines.txt (sections by band: [Recognize:Seen|Familiar|Regular:<Mood>] with Arch/Social/Race/Gender variants, time-away variants "it's been a while" / "back again so soon", plus disguised/unrecognised variants). No names, no props, no stage directions, lore friendly, sentence-path rule for any player lines.
