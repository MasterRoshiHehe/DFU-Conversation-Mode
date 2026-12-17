# Archetype voice guide (Conversation Mode)

This guide is shared by the writer thread and the build thread.

## Keys and lookup
- Keys: `Arch:<Archetype>` and `Arch:<Archetype>:Race:<Race>`, usable on every line kind, for example `[Idle:Neutral:1:Arch:Jester:Race:Orc]`.
- Race names: Breton, Redguard, Nord, DarkElf, HighElf, WoodElf, Khajiit, Argonian, Orc.
- Lookup order: set by Web.txt [List:LineVariants] (see Writer rules below).
- A Gender variant goes only in the existing Gender: sections, never inside Arch.

## Rules for every line
- A line must not depend on its key. Arch lines must fit the NPC's mood (Angry/Neutral/Happy) and any faction.
- No props, settings, postures or activities. No stage directions.
- Lines must match what the code does.
- Lore: Daggerfall era (3E 417, Iliac Bay, the Warp in the West is near). No Skyrim-only words (Dovahkiin, Thu'um, Stormcloaks).

## The 12 archetypes
**Innocent.** Hopeful, trusting, polite to a fault. Simple words, sincere thanks, assumes the best of the player. Angry, they are hurt or disappointed rather than vicious ("That was unkind."). Staring makes them confused or shy, never knowing.

**Everyman.** Plain, friendly, "one of us". Talks about the weather, prices, the tax collector, the neighbours. Short sentences and common sayings. Angry, they are grumbling and fed up. Happy, they treat the player like a mate.

**Hero.** Brave, driven, a little self-important. Talks of duty, challenge, proving oneself, and protecting the weak. Angry: contempt for cowards and time-wasters. Respects strong player classes (Knight, Warrior, Spellsword).

**Outlaw.** Defiant, scornful of rules, the Crown and the guard. Sharp tongue and slang. Hints at things they shouldn't know. Angry, they threaten. Happy, they grin like a conspirator. Never names a crime they are committing right now.

**Explorer.** Restless and curious. Asks the player where they come from, and talks of roads, ruins, other provinces and the open sky. Bored easily, so their idle lines are the most impatient. Angry: "You're wasting daylight."

**Creator.** A maker and an artist with ideas. Talks of making things well and leaving something behind, with an eye for craft, colour and form. It speaks of a craft in general, never of a tool or workbench in front of them. Angry, they are a fussy perfectionist.

**Ruler.** Commanding, formal, used to obedience. Speaks in orders and judgements, and cares about rank, order, law and reputation. Angry, they are cold and threaten consequences. Happy, they are gracious and condescending.

**Magician.** Visionary and a little uncanny. Talks of change, fate, hidden patterns, the Aedra and Daedra, and dreams. Speaks in images and hints. Not necessarily a mage. Angry, they make an ominous prediction. Happy, they are delighted and mysterious.

**Lover.** Warm, sensual, charming, and an aesthete. Compliments, notices looks and voices, talks of passion and beauty. Flirty in the Lower lines. Angry, they are jealous, wounded and theatrical. This is the most natural archetype for the Lewd and Notice kinds.

**Caregiver.** Kind, protective, practical. Asks whether the player has eaten or is hurt, and fusses. Angry, they scold like a parent. Staring makes them motherly or fatherly, never flattered.

**Jester.** Witty, irreverent, teasing. Puns, mock-formal speech, cheek. Angry, they turn to sarcasm instead of shouting. They mock the player's staring and slowness. The race lens matters most here.

**Sage.** Thoughtful, precise, dry. Questions, facts, quotes from books and scholars. Patient at first, then pointed ("Silence is not an argument."). Angry, they are cutting and pedantic.

## Race lens
The race lens is applied on top of the archetype. When race and archetype clash, keep the archetype's motive and change its manner.

**Orc (Orsimer).** Blunt, few words, strength, honour, clan and Malacath. Outsiders' contempt is a sore point. Effect on archetypes:
- Jester: dry, grim, mocking, insults as a joke.
- Innocent: earnest and plain, not dainty.
- Lover: direct and possessive.
- Sage: proverbs and blunt truths.
- Caregiver: gruff ("Eat. You look weak.").

**Nord.** Loud and proud, honour, glory, cold, mead and Shor talk. Effect on archetypes:
- Jester: boisterous laughter.
- Sage: a skald who tells old tales.
- Lover: hearty.
- Ruler: a jarl's bluntness.

**Dark Elf (Dunmer).** Sardonic, proud, wary of outlanders ("n'wah", "s'wit"), with Tribunal and house pride. Effect on archetypes:
- Jester: acid.
- Caregiver: grudging.
- Innocent: rare and sheltered, with a sad edge.
- Outlaw: a natural fit.

**High Elf (Altmer).** Superior, formal, lineage, and long memory. Effect on archetypes:
- Jester: condescending wit.
- Everyman: still faintly above you.
- Lover: refined and aloof.
- Hero: noble obligation.

**Wood Elf (Bosmer).** Quick, restless, light-hearted, Green Pact (meat, no felled wood), and Y'ffre. Effect on archetypes:
- Explorer and Jester: come naturally and are lively.
- Ruler: a clan elder's authority.
- Sage: the Spinner's stories.

**Khajiit.** Speaks in the third person ("this one", "Khajiit"), sly, moon-sugar and Riddle'Thar, haggling. Every archetype keeps the speech pattern. Effect on archetypes:
- Lover: purring.
- Ruler: dignified.
- Outlaw: a smiling thief.

**Argonian.** Calm, odd marsh metaphors, the Hist, and a hard past. Effect on archetypes:
- Sage: cryptic.
- Jester: deadpan.
- Caregiver: quietly protective.

**Redguard.** Proud warriors, the sword, honour, the Crown/Forebear split, Hammerfell's desert. Effect on archetypes:
- Hero: a natural fit and fierce.
- Jester: lively and boastful.
- Ruler: proud lineage.

**Breton.** Courtly, magic-minded, fond of intrigue and manners, from High Rock. Effect on archetypes:
- Magician and Ruler: very natural.
- Lover: courtly romance.
- Outlaw: a smooth schemer.

## Faction and rank
These sit on top of the archetype.
- Faction sections stay above Arch. Arch lines should therefore carry the voice, and faction lines the topic.
- Noble and Royal NPCs keep Ruler airs even when they have another archetype.

## Writer rules (v0.48 Web rules, user 2026-12-17; these override older notes in this file)
- **Web.txt decides everything.** Which variant is used, in what order and how often is set by Web.txt
  (`[List:LineVariants]`, `VariantChance`, `LineFlavour`, `LewdFlavour`, `Address`). Who can be offered an act or
  a line comes from Web.txt groups (`Group:Children`, `Lewd`, `LooksWelcome`, `Sly`, `Honest`, `Tough`, `Royal`,
  `LanternTie`, `DibellaTie`, `CanApologize/CanBribe/CanIntimidate/CanSmooth`...). Map: research/web-rule-map.md.
- Write keys only with the tags Web.txt defines: the variant steps (Unique, Royal, Deity, Temple, GuildGroup,
  Children, ArchLewd, Arch:<A>:Race:<R>, Race, Arch:<A>, TagsLewd, Tags, Flavour, Social, Race, Gender,
  Rep:Low|Neutral|High, Night, Tired, PlayerRace, Player, PlayerClass) and the lists (SmoothKinds, SmoothWays,
  ThreatMeans). If a line needs a new condition, ask for a new Web.txt step or group; never invent a key or
  assume a hard-coded rule (odds, prices, who is lewd, who is a child).
- Lines never state numbers or outcomes the Web decides (odds, prices except %gold, hits, endings).
- Children (514) never get look, lewd, bribe or threat content, whatever Web.txt says.
- Kept rules: SENTENCE RULE for every player path (ContextKeys.md, check.py must report 0); no props, no stage
  directions, no hit sound-words; lines match what the code does; whole web (skills, factions, archetypes, rep,
  tags, race, gender, class); 20 per archetype per key; lore (Khajiit "this one", Argonian first person, no Skyrim-era).
