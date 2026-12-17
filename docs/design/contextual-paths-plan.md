# Contextual responses as sentence paths: plan (CM v0.43)

Status: APPROVED 2026-12-17, building. Owner: build thread. Lines: writer thread. Odds tables: Web.txt (the web thread is told about every new table).

## 1. What the user asked for
After a misstep (busted staring, slapped/punched, fined, refused, deflected, dismissed, silent treatment), temporary options appear in the menu. Each one is a **sentence path**, like the Ask path: the sentence grows with each click, steps that open more options end in "...", the tone is locked while inside, and "<" goes back one step. What appears, how it is worded and whether it works all come from the whole web: player race/gender/class/stats/skills/rep/guilds/level/gold/fatigue/health, NPC archetype/race/gender/faction/guild/deity/disposition/portrait tags, and how bad the misstep was.

User's own examples, which are the target shape:
- Bribe: "Come on, I'm sure a little gold could change your mind?" > "How does..." > "50 gold" / "a sum of my choosing" (vanilla number box) > spoken as "How does 50 gold sound, my dear?"
- Apologize: "I am so sorry, miss..." > excuses that exist only when they fit: Lantern/Dibella rep ("I've been working for the Red Lantern too long"), tired ("I must have zoned out"), high PER + clothed ("I was just admiring the pattern on your bodice").
- Intimidate: "If you don't shut your mouth..." > one threat per means the player has: Strength ("...I'll make sure your god sees you sooner than planned"), blade, magic, shadow, guild, rank, fame. Refund variant after a fee/fine.
- Smooth talk (Persuade's replacement): shown by PER / Red Lantern / Prostitutes / same social group; on a bust it can get a look the NPC actually enjoys.
- Bribe also lives inside Apologize, as buying their silence.
- After a failure, what is still offered depends on how the NPC reacted. A failed threat can end the talk, bring a hit or a spell. A failed apology can be retried, but a second one is "pathetic" and riskier.
- Unavailable options are hidden. Only already-asked options show grey.

## 2. Shared engine (code, phase 2)
- `ResponsePath`: a tree of steps. Each step has a header fragment (what the player has said so far), rows, and on a final row an action plus the full spoken sentence (all fragments joined).
- The sentence grows in the "< ..." header exactly like the Ask path, and the "..." rule applies automatically.
- The tone is locked from the first click until the path ends or goes back to the main menu. The other tones are greyed.
- Every fragment comes from the line files: per tone, then archetype/race/faction/rep variants (same Find order as now), with a built-in fallback so a missing line never breaks a row.
- Tokens filled by the code: `%address` (miss / sir / my lady / my lord / friend / madam, by NPC gender + social group + player tone), `%gold` (amount), `%deity` (NPC deity, or "the gods"), `%npc`, `%job`.
- Rows that were tried and failed go grey (the user's "already answered" rule). Rows that are no longer possible disappear.
- Each new outcome posts to the meta feed (gold paid, gold back, disposition change shown as "They seem calmer" / "They're angrier", not numbers).
- All odds live in Web.txt tables so they can be tuned without a rebuild. The web thread gets every new table name.

## 3. The four paths

### Apologize
1. Lead (tone): "I am so sorry, %address..." / "Look, I'm sorry..." / "Fine. Sorry..."
2. Excuses: the 32 existing ones plus new ones, filtered by conditions and by event severity (a light bust allows playful excuses, a punch only serious ones). Every excuse completes the sentence.
   - New: per-part garment excuses keyed on the portrait tags: `Cloth:Breasts|Butt|Crotch:<State>`. The writer names a fitting garment per part (bodice/blouse, skirt/breeches, belt/sash...), so "admiring the pattern on your bodice" works without any new editor data.
   - "Let me make it up to you..." opens the bribe sub-path worded as an apology (buying silence).
   - Plain "I'm sorry" stays as the always-available row.
3. Roll: excuse appeal stat + skill (Etiquette/Streetwise by tone), NPC archetype likes/dislikes, disposition, race affinity, lie check (Lie=true excuses vs NPC INT/Streetwise-like awareness), severity, number of tries.
4. Outcomes: accepted (look allowed for Peek events; Upper switches back to Lower), soft fail (retry allowed, the 2nd one is "pathetic" with high escalation risk), hard fail (escalation: hit/spell/fee/throw-out by NPC ruthlessness).

### Bribe
1. Lead by purpose:
   - talk/second try: "Come on, I'm sure a little gold could change your mind?"
   - look: "What would it take for you to look the other way?"
   - apology: "Let me make it up to you..."
2. "How does..." (tone-worded)
3. Amounts as sentence ends: "...50 gold sound, %address?" (3 prices from the NPC's greed, wealth, social group and severity) plus "...a sum of my choosing..." (vanilla number box, then spoken with the typed amount).
4. Roll: greed by archetype/social group, NPC wealth vs amount, player rep with their faction, legality (guards/temples/knights may be offended and fine you), Red Lantern/Prostitutes price rules.
5. Outcomes: Accept, Generous (extra disposition), Refuse (gold kept by the player, retry with more allowed once), Insulted (too little), Offended (bribery is a crime to them: fine or guards). A fee/fine taken earlier makes them greedier.

### Intimidate
1. Lead (tone): "If you don't shut your mouth..." / "Listen carefully..." / "Keep that up and..."
2. One row per credible means (hidden if the player doesn't have it):
   - Strength (STR + level)
   - Blade (best weapon skill)
   - Magic (Destruction/Mysticism)
   - Shadow (Stealth or a Thieves Guild/Dark Brotherhood member)
   - Guild (the NPC fears the player's guild)
   - Rank (high guild rank or a knight)
   - Fame (level 15+)
   - Each completes the sentence, e.g. Strength "...I'll make sure %deity sees you sooner than planned."
   - After a fee/fine, a "...and you'll hand my gold back" variant of each means.
3. Roll per means: that means' power vs the NPC's courage (archetype, ruthlessness, social group, guards nearby, NPC's own guild strength), race affinity, severity.
4. Outcomes:
   - Cowed: the NPC allows the look or answers, and loses disposition.
   - Brave: the NPC stands up; escalation is likely.
   - Fail: anger. A failed threat closes the other options (the user's rule) and may bring a hit, a spell, a throw-out or guards.

### Smooth talk
1. Leads only when earned:
   - Lantern: PER 60+ and Red Lantern/Prostitutes rep, on looks.
   - Kin: same guild or social group.
   - Charm: PER.
   - Courtly: Etiquette.
   - Street: Streetwise.
   - Example: "Surely, among people like us..."
2. 2-3 follow-ups per lead (compliment, shared world, a joke), worded by tone and NPC archetype taste.
3. Roll: the stat/skill behind the lead, NPC archetype (the Lover enjoys it, the Ruler scorns familiarity...), disposition, rep, severity.
4. Win on a look: the NPC welcomes the look (Happy Lower portrait where it exists), with no disposition loss. Win otherwise: forgiven plus a small disposition gain. Fail: grey row, mild loss; a 2nd fail counts as "pathetic".

## 4. Availability after each outcome
| Last result | Apologize | Bribe | Intimidate | Smooth |
|---|---|---|---|---|
| Apology soft fail | retry (pathetic risk) | yes | yes | yes |
| Apology "pathetic" | no | yes | yes | no |
| Bribe refused | yes | once more, higher | yes | yes |
| Bribe insulted/offended | yes | no | yes | no |
| Threat brave/fail | no | no | no | no (talk may end) |
| Smooth fail | yes | yes | yes | other leads only |
| Any win | path closes | | | |

## 5. Writer correspondence (keys go in ContextKeys.md v2)
- `[Path:<Act>:Lead:<Purpose|Ev>:<Tone>]` lead fragments
- `[Path:<Act>:Step:<Name>:<Tone>]` middle fragments ("How does...")
- `[Path:Bribe:Amount:<Tone>]` amount endings with `%gold` and `%address`
- `[Path:Intimidate:<Means>(:Refund):<Tone>]` threat completions
- `[Excuse:<Id>]` blocks gain `Part = Breasts|Butt|Crotch` and per-part garment lines
- `[Path:Smooth:<Lead>:<Follow>:<Tone>]` follow-ups
- NPC replies keep the existing `Apology/Bribe/Intimidate/Smooth` result sections, plus new ones per means and per follow-up where they differ.

All with `:Arch:<A>` (20 per archetype), race/gender/faction variants, and the standing rules: no props, no stage directions, lines match what the code does, Children never get look content, Khajiit "this one", no Skyrim lore.

## 6. Steps
1. **User go** on this plan, plus answers to section 7.
2. **Spec to the writer:** I write ContextKeys.md v2 (every key, token, and what the code does after each line). The writer sends a small sample (one archetype, all steps, 3 tones); I wire it into a test build so we both see that fragments join into clean sentences before mass writing.
3. **Engine + Apologize** (code: path engine, tokens, tone lock, grey rows, garment excuses, bribe-as-apology hook). Writer: full Apology batch in parallel.
4. **Bribe path** (code: purposes, sentence amounts, number box spoken back, outcomes). Writer: Bribe batch.
5. **Intimidate path** (code: per-means rows, per-means odds in Web.txt, refund variants, failure closing options). Writer: Intimidate batch.
6. **Smooth path** (code: leads + follow-ups, welcomed look). Writer: Smooth batch.
7. **Availability matrix + meta feed outcomes** (section 4).
8. **Coverage check** (cloud script, every bundle): every key the code asks for has lines for all 3 tones and 12 archetypes; every key in the files is used by the code; tokens resolve; no "." on opening steps. The report goes to the writer to fill the holes.
9. **Bundle + deploy v0.43.0**, HANDOFF appended, web thread told the new Web.txt tables.
10. **User test round** and tuning through Web.txt (no rebuild).

## 7. Decisions (user 2026-12-17: "everything relative to all the player's info and tone, and the NPC and scenario")
1. %address comes from the NPC (gender, rank, social group) and the player's tone together.
2. A smooth-talk win on a look shows the Happy Lower portrait where it exists.
3. Bribe shows prices worked out from the whole web, plus "a sum of my choosing".
