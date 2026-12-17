# Second chances (formerly Contextual Responses, CM 0.40.x+): keys for the writer

Files (put them in ConversationMode-InWorld\ on the PC, same as the other line files):
- **ApologyReasons.txt**: the excuses. Each excuse has its conditions and its player lines in one block (format below).
- **ContextLines.txt**: player row wording and the NPC's base replies.
- **ArchContextLines.txt**: archetype voices for the NPC replies.

## Events (`<Ev>`)
The code raises one event at a time. Lookups try the most specific key first, then fall back:

| Event | When it happens | Fallback chain |
|---|---|---|
| Deflect | A question was brushed off | Deflect |
| Refused | The NPC refuses to talk | Refused |
| Bust | Caught staring, words only | Bust > Peek |
| Hit | Caught staring and slapped or punched | Hit > Peek |
| Penalty | Caught staring and fined, cursed or spelled | Penalty > Peek |
| Silent | Silent treatment | Silent > Dismiss |
| Dismiss | The NPC ends the conversation (also after staring) | Dismiss only, never Peek |

- So you can write only **Peek / Deflect / Refused / Dismiss**. Add Bust/Hit/Penalty/Silent sections only where a line should differ.
- Every key also takes the usual variants as a suffix, with no other changes: `:Arch:<A>`, `:Arch:<A>:Race:<R>`, deity, Temple, guild group, RedLantern/Sly/Noble, Social:, Race:, Gender:, Rep:. Example: `[Apology:Accept:Deflect:Arch:Hero]`.

## Player lines (ContextLines.txt). `<Tone>` = Polite | Normal | Blunt
The player line shown on the row is also what the player says. Pick one line per row and keep it, so the row text does not change.

**Response rows**

| Section | What it is | Who sees it |
|---|---|---|
| `[Row:Apologize:<Ev>:<Tone>]` | The row that opens the excuse list ("Please, allow me to apologise...") | Everyone |
| `[Row:ApologizeAgain:<Ev>:<Tone>]` | The same row after a failed apology | Everyone |
| `[Row:LetGo:<Ev>:<Tone>]` | Drop it and go back to the menu | Everyone |
| `[Apology:Plain:<Ev>:<Tone>]` | The plain "I'm sorry" at the end of the excuse list | Everyone |
| `[Bribe:Offer:<Ev>:<Tone>]` | Offering gold. Under Peek, the player pays to keep looking. Under Deflect/Refused, the player pays for an answer or to be heard. | Not with children, not in Silent |

**Threats**

`[Intimidate:Threat:<Kind>:<Ev>:<Tone>]`. The code shows one threat, the player's strongest:

| Kind | Who gets it |
|---|---|
| Strength | Strength + level |
| Blade | Best weapon skill 60+ |
| Magic | Destruction or Mysticism 50+ |
| Shadow | Stealth 50+, or member of the Thieves Guild or Dark Brotherhood |
| Guild | The NPC fears a guild the player belongs to |
| Rank | Guild rank 7+, or a knightly order |
| Fame | Level 15+ |

Under Peek, the threat means "I'll look where I like".

**Smooth talk**

`[Smooth:<Kind>:<Ev>:<Tone>]`. Several Smooth rows can show at once:

| Kind | Who gets it | What it does |
|---|---|---|
| Lantern | Peek only: Personality 60+ and a Red Lantern, Prostitutes or Dibella tie, where the NPC is one of them or the player has both ties | Asks to keep looking in a way the NPC appreciates |
| Kin | Player shares the NPC's guild or temple | "We're the same kind." Under Peek, also asks to keep looking. |
| Charm | Personality 55+ | |
| Courtly | Etiquette 50+ | |
| Street | Streetwise 45+ | |

No Plead rows: Smooth covers that.

## NPC replies (ContextLines.txt base, ArchContextLines.txt with :Arch:)

**Apology**
- `[Apology:Accept:<Ev>]`, `[Apology:Refuse:<Ev>]`.
- `[Apology:Pathetic:<Ev>]` is the second and third failed apology. The NPC may hit or cast after it, or end the conversation. The line must not say which.
- `[Apology:Accept:<ReasonId>]` and `[Apology:Refuse:<ReasonId>]` are optional replies to one excuse. They are tried before the event keys.

**Bribe**

| Reply | Meaning |
|---|---|
| Accept | Takes it. Under Peek: "fine, look, you paid". |
| Generous | Takes a sum twice the NPC's price or more. Same effect as Accept. |
| Refuse | Turns it down. |
| Insulted | The sum is far too low. |
| Offended | Honest NPCs, temples and knights. May escalate under Peek. |

The key is `[Bribe:<Reply>:<Ev>]`.

**Intimidate**
- `[Intimidate:Success:<Ev>]`: frightened. Under Peek: "fine, look".
- `[Intimidate:Fail:<Ev>]` and `[Intimidate:Brave:<Ev>]`: always the end of the exchange. The NPC may hit, cast, or end the conversation after the line, so the line must not promise or deny any of that.

**Smooth talk**
- `[Smooth:Success:<Ev>]`: under Peek, "look, then". Elsewhere, forgiven, or for Deflect "ask me again".
- `[Smooth:Fail:<Ev>]`
- Optional per-kind keys `[Smooth:Success:<Kind>:<Ev>]` and `[Smooth:Fail:<Kind>:<Ev>]`, for example a Lantern answer. They are tried first.

**Matching the code (rules for Success/Accept lines)**
- Deflect: the NPC will answer if asked again. It does not answer in the same line.
- Refused: it talks now.
- Dismiss: the player may stay, and the conversation goes on.
- Silent: it speaks again.

## ApologyReasons.txt block format
```
[Excuse:ZonedOut]
On = Any              # Any | Peek | Talk (= not staring) | Deflect | Refused | Bust | Hit | Penalty | Silent | Dismiss, "|" = or
When = Fatigue < 35   # all must hold, comma separated
WhenAny = ...         # at least one must hold (optional)
Fit = 1               # -2..+2 how convincing (adds about 7% each)
Appeal = PER          # optional: INT STR PER Wealth Law Guild Fame Piety Race; the NPC archetype's taste for it weighs in
Lie = false           # true when it is a fib; NPCs who fear Lies take it worse
Polite = I beg your pardon. I am so weary my thoughts drifted.
Normal = Sorry. Long road, my mind wandered.
Blunt = I'm dead on my feet. Sorry.
```
- You can repeat Polite=/Normal=/Blunt= lines for more variety (one is picked per NPC per day).

**Conditions** (a leading `!` negates; `op` is >= <= > < == !=):

| Kind | Conditions |
|---|---|
| Player stats and state | `STR` `INT` `WIL` `AGI` `END` `PER` `SPD` `LUC` `Level` `Gold` `Fatigue` (%) `Health` (%) `Disposition` `Opinion` with an `op` and a number. `<Skill name> op n`, e.g. `Etiquette >= 50`. |
| Player identity and ties | `Race:<R>` `Gender:Male|Female` `Member:<faction id or name>` `Rep:<faction id or name> op n` (e.g. `Rep:1300 >= 20`, `Rep:Dibella >= 20`) `SameGuild` |
| The NPC | `NpcArch:<A>` `NpcSocial:<Commoners|Merchants|Scholars|Nobility|Underworld>` `NpcGuild:<group or Temple>` `NpcFaction:<id>` `NpcDeity:<god>` `NpcRace:<R>` `NpcGender:<G>` `Children` |
| The NPC's look | `Cloth:<part or state>` and `Look:<tag>` (the NPC's Lower portrait tags, e.g. `Cloth:Clothed`, `Cloth:Exposed`) |
| World | `Night` |

At most four excuses show at once, chosen per NPC per day.

## Usual rules
- No props or settings, no stage directions.
- Lore-friendly. Khajiit say "this one". Argonians speak in the first person.
- Never lewd for Children (514). Faction 512 and 1300 share lines.
- 20+ per archetype where a key has :Arch: variants.

## v0.42.1 additions: threaten to get a fee/fine back
After a Penalty event where the NPC took gold today, the Intimidate row asks for the gold back.
- [Intimidate:Threat:Refund:<Kind>:<Tone>] and [Intimidate:Threat:Refund:<Tone>]: the player's row (Kind = Strength/Blade/Magic/Shadow/Guild/Rank/Fame). Demands the gold back.
- [Intimidate:Success:Refund]: NPC hands the gold back. Must not imply the conversation ends or the player leaves.
- [Intimidate:Fail:Refund] / [Intimidate:Brave:Refund]: NPC keeps the gold. Never promise or deny a hit/spell/ending.
- A legal fine (guards/officials) is harder to win back unless the threat is Rank or Guild.
Arch variants (:Arch:<A>) as usual, 20 per archetype.
Note: Apologize/Bribe lead rows that end in "." are shown with "..." automatically (they open a step).

# v0.43 SENTENCE PATHS (replaces the one-line rows; plan: mods/ConversationMode/contextual-paths-plan.md)
The user's shape: every response is a sentence the player builds click by click, like the Ask path. The header grows
("< I am so sorry, miss..."), the tone is locked inside, and the last click speaks the whole sentence. The old keys stay
as fallbacks; new lines go under the keys below. All the usual variants apply to every key (:Arch:<A>, :Arch:<A>:Race:<R>,
Race/Gender/Faction/Rep/Player... in the existing Find order). 20 per archetype per key, as always.

## How fragments join (the code does this; write for it)
- A step that opens more choices ends in "..." (or "?" when it is a question, e.g. the bribe lead).
- A next fragment that starts in LOWER CASE continues the sentence: "How does..." + "50 gold sound, %address?" is spoken
  as "How does 50 gold sound, my lady?".
- A next fragment that starts in UPPER CASE is a new sentence: "I am so sorry, %address..." + "I must have zoned out." is
  spoken as "I am so sorry, my lady. I must have zoned out."
- So: completions that continue the lead's sentence start lower case; standalone sentences start upper case. Both are fine.

## Tokens (filled by the code)
- %address: how the player addresses the NPC (miss/madam/my lady/sir/my lord/friend/... from NPC gender, rank, social
  group and the player's tone). Use it instead of writing "miss" or "sir".
- %gold: "50 gold" (amount + the word gold). %deity: the NPC's god, or "the gods". %npc, %job, %race, %class as before.

## Player keys (<Tone> = Polite|Normal|Blunt; (:<Ev>) optional, Ev = Deflect|Refused|Bust|Hit|Penalty|Silent|Dismiss|Peek)
Apologize
- [Path:Apology:Lead(:<Ev>):<Tone>]     first click. "I am so sorry, %address..."
- [Path:Apology:Again(:<Ev>):<Tone>]    lead after a failed apology. "Please, let me try that again..."
- Excuses stay in ApologyReasons.txt; each line is the completion (lower or upper case start). New excuse blocks wanted:
  garment excuses per part with  When = PER >= 60, Cloth:Breasts:Clothed  (also Butt, Crotch, and Exposed/Covering states).
  Name a garment that fits the part ("the embroidery on your bodice", "the cut of those breeches"), no props, nothing a
  flat might not wear. Conditions may use SEVERITY <= 2 (light) / SEVERITY >= 3 (after a hit, fine, dismissal).
- [Path:Apology:Silence:<Tone>]          row inside Apologize that opens the bribe as an apology. "Let me make it up to you..."
Bribe (<Purpose> = Talk after Deflect/Refused, Look after a stare, Fix after a hit/fine/dismissal/silence, Silence from Apologize)
- [Path:Bribe:Lead:<Purpose>(:<Ev>):<Tone>]  "Come on, I'm sure a little gold could change your mind?"
- [Path:Bribe:Ask:<Purpose>:<Tone>]          "How does..."
- [Path:Bribe:Amount:<Purpose>:<Tone>]       the price rows, must contain %gold: "%gold sound, %address?"
- [Path:Bribe:Own:<Tone>]                    the row that opens the number box: "a sum of my choosing..." (after the box the
                                              Amount line is spoken with the typed sum)
Intimidate (<Means> = Strength|Blade|Magic|Shadow|Guild|Rank|Fame; only the means the player really has are shown)
- [Path:Intimidate:Lead(:<Ev>):<Tone>]          "If you don't shut your mouth..."
- [Path:Intimidate:Refund:Lead:<Tone>]          after a fee/fine: "You'll hand my gold back, or..."
- [Path:Intimidate:Means:<Means>(:<Ev>):<Tone>] the threat itself: "I'll make sure %deity sees you sooner than planned."
- [Path:Intimidate:Means:<Means>:Refund:<Tone>] the refund version.
Smooth talk (<Kind> = Lantern|Kin|Charm|Courtly|Street; <Way> = Compliment|Common|Jest)
- [Path:Smooth:Lead:<Kind>(:<Ev>):<Tone>]       "Surely, among people like us..."
- [Path:Smooth:Way:<Kind>:<Way>(:<Ev>):<Tone>]  the follow-ups: Compliment (praise them), Common (what you share: work,
  guild, kin, street), Jest (a joke that defuses it). 2-3 rows show per lead.

## NPC reply keys (new, on top of the existing result sections, which stay)
- [Intimidate:Success:<Means>] [Intimidate:Fail:<Means>] [Intimidate:Brave:<Means>]  reply to that specific threat.
- [Smooth:Success:<Kind>:<Way>] [Smooth:Fail:<Kind>:<Way>]; [Smooth:Success:Look:Welcome] = a look win where the NPC
  enjoys being looked at (Happy portrait): warm, flattered, never "you may stare all day" if it is a Lover-type NPC only.
- [Bribe:Accept:Silence] [Bribe:Refuse:Silence]  bribe as an apology.
- [Apology:Accept:<ExcuseId>] / [Apology:Refuse:<ExcuseId>] for the new garment excuses.
Same rules as before: replies must match the code (Success on a look = look allowed and the view goes back down; Fail/Brave
never promise or deny a hit, spell or ending), no props, no stage directions, Children never get look content, Khajiit
"this one", Argonians first person, no Skyrim-era lore.

## v0.43.0 additions after the sample (code is live)
Join rules as built: a fragment continues the sentence when it starts with "...", lower case, or a digit (%gold is filled
first, so "%gold sound..." continues "How does..."). Intimidate is CLAUSE mode: after a lead ending in "..." the threat
always continues; its first letter is lower-cased unless it is I / I'll / I'm or a %token. Elsewhere a lead ending on a
joining word (or, and, but, then, so, because, else, if, unless) + "..." also continues. Tokens are filled after joining.
New player keys (missing in the sample):
- [Path:Bribe:Haggle:<Purpose>:<Tone>]  a row next to "How does...": the player asks the NPC to name its price
  ("Name your price.", "What would you call fair?"). A complete sentence.
- [Path:Bribe:Pay:<Tone>]  pays the named price (may contain %gold). [Path:Bribe:Decline:<Tone>]  turns it down.
New NPC keys: [Bribe:Name(:<Purpose>)] names the price, MUST contain %gold ("%gold. Not a coin less."); honest NPCs
(temple, knights) never name one, they use [Bribe:Offended:<Purpose>]. [Bribe:Declined] after the player declines.
[Bribe:Accept|Generous|Refuse|Insulted|Offended:<Purpose>] per purpose (Talk/Look/Fix/Silence).
Fixes from the sample check:
- Ask "Tell me how..." reads "Tell me how 50 gold sound" (needs "sounds"): keep every Ask in the question frame
  ("How does...", "How would...", "So how does...").
- Blunt Kin lead "Same order. So..." makes "So you're worth the trouble." Leads that end on so/and/or are read as
  continuing, so either end them on a full stop + "..." ("Same order...") or write the ways to continue them.

# THE SENTENCE RULE (user, 2026-12-17, repeated twice; overrides anything above)
"The entire idea is that the categories are branches that when completed form a sentence, and all player dialogue should be
built from this rule." Every player path (Apologize, Bribe, Intimidate, Smooth talk, Ask, and every future one) reads as ONE
sentence: the header is the sentence so far, each row is ONLY the next words of that sentence, the last row completes it.
Format (v0.43.3, agreed with the writer):
- A lead or middle step ends in "..." and carries any comma the sentence needs BEFORE the dots: "I'm so sorry, %address,...",
  "If you don't shut your mouth,...", "Keep that up and...". The header shows ",..." as "...".
- The next part is written in its correct case and continues the sentence: "I must have zoned out.", "it's hard not to
  notice.", "%gold sound, %address?". The code joins by dropping the dots + one space and NEVER changes case.
- A row never repeats or restarts the lead (no "Sorry.", "Forgive me.", "Look,", "Fine." openers), never holds two
  sentences (no ". " inside), and an apology row never apologises again (the lead did).
- Only exception: a bribe lead may be a complete question ("...change your mind?"); the next step then starts its own
  question with a capital ("How does..."). Prefer the ",..." form anyway.
- A continuation may start with a capital only for I / I'll / I'm, a %token or a proper name (Dibella, Valenwood...).
The code hides any line that breaks the rule and uses its built-in one instead.
CHECK: python3 tools/cm-sentence-check/check.py <InWorld src> mods/ConversationMode/dialogue/sentence-check.md
lists every break per section plus sample sentences. Lines are bundled only when it reports 0 breaks.
