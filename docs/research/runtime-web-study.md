# Study: a runtime "web" (graph) inside Conversation Mode (2026-12-17)
Read: HANDOFF, research AA/AB/Z, Social.cs, SocialActs.cs, Archetypes.cs, Disposition.cs, FactionFeelings.cs, GuildEnvy.cs, Tastes.cs, Retaliation.cs, and the txt tables. No code changed. Graphify was not run; the source read was enough (17.7k lines in InWorld/src).

## 1. Reading of the question
Graphify itself (indexing code) has no use at runtime. The useful idea is its shape: nodes and weighted edges that you query ("how does X feel about Y, and why"). Your reading is the right one: a data-driven web of player traits, groups, NPC traits, acts and line keys, queried by every feature.

## 2. The web today
Nodes already exist, but each is its own system:
- Player side: stats and skills (PlayerFactors, Skill(), PersuadeChance), Etiquette/Streetwise, legal rep, faction rep, SGroupReputations, guild ranks, known memberships (GuildKnowledge), portrait Cloth/Look tags, level, gold.
- NPC side: 12 archetypes (ArchetypeTable.txt, ~14 parameters each), Unique lore overrides, social group, guild groups, deity, race, gender, faction chain, royal flag, per-NPC SocialNpcRecord (Opinion, Facts, Flags, Busted, Dismissed, daily counters).
- Edges, already data-driven: ArchetypeTable Likes/Dislikes/Values/Persuade, FactionFeelings.txt (group > group), RetaliationTable.txt (layered profiles), Weights per layer, line-key variants (Variants() in Social.cs builds the key chain).
- Edges still in C#: the rest (see 3).

## 3. Where logic is duplicated or hard to extend
1. **"Which group is this NPC in" is re-derived everywhere.** Social.Variants, Awareness, FactionBonus, Retaliation.Resolve/Honest, Courage, Price, Greed, GuildKnowledge, FactionFeelings.Groups, Tastes all ask c.InChain / GuildGroups / Deity / SocialGroup separately. Faction ids (ThievesGuild 42, DarkBrotherhood 108, Prostitutes 512, RedLantern 1300) are declared as consts in Social.cs, Retaliation.cs and GuildKnowledge.cs. "Sly" = Thieves OR Brotherhood OR Underworld is written out three times.
2. **Per-group number tables hard-coded in switches:** Price() base by social group, Awareness() by group, Courage() +0.2/+0.15/-0.1, EtiquetteMods/StreetwiseMods arrays, FactionBonus (RedLantern 40, Dibella 40, Mara -10, royal -30), Tolerance, the Slap x0.5 for Red Lantern. Each is a private edge table; the writing thread and you cannot touch them without a rebuild.
3. **Player-side reads are scattered.** PlayerFactors (9 values), PlayerIn (group membership 0..1), Subtlety, the persuade skill blend, the intimidate power formula and ClassRespect each compute "how the player comes across" with different weights. Contextual acts (AB) need the same reads again (Apologize excuses by race/stats/tags/tiredness/faction).
4. **Every act re-implements the same pipeline** (chance = base + skill + group mod + archetype pref + disposition + glance reads, seeded roll, opinion delta, mood, log). Persuade, Bribe, Intimidate, Retaliation.Assess and the 4 AB row families will be a fifth to ninth copy.
5. **Line selection is already graph-like** (key chain with 70% roll) but the chain is hard-coded in Variants(); adding a new axis (tiredness, tag combination) means editing C#.
6. **Explanations are inconsistent.** Disposition, Retaliation and SocialActs each build their own "why" string for the log; no single "show the path" tool.

Already good: ArchetypeTable, FactionFeelings, RetaliationTable, GuildEnvy lines, Seeded rolls (same inputs same result), Opinion save records. The mod is mostly a web in spirit; the gaps are in 1 to 4.

## 4. Benefits and costs
Benefits: one place to add a new edge (e.g. "Dibella devotee + Red Lantern = smooth-talk row opens"); you and the writer can tune by editing text with no rebuild (loose files in StreamingAssets already win over bundled ones); one "why" trace for Weeberfall Report; AB rows become data entries instead of code; extra mods can add edges later.
Costs: 
- Performance: negligible. A conversation evaluates a few dozen edges once per NPC, results cache per talk (Disposition already caches Parts). Use plain Dictionary/array lookups, no per-frame work. Unity 2019.4 / mono is fine; avoid LINQ and allocations in anything that runs per frame (Dodge/Eyes-up ticks keep their current code).
- Debuggability: gets better if every query returns value + path; worse if a generic rule engine hides control flow. Keep rules declarative (conditions, add/mul, clamp) with no scripting.
- Save compatibility: no effect. The graph is static data built at load; saves only hold SocialNpcRecord (Opinion, Facts, Flags). Never serialize graph data. New per-NPC state (e.g. "answered today") stays in the record with defaults, fullSerializer-safe as now.
- Migration risk: re-expressing formulas changes numbers. Mitigate with a parity check (old vs new result logged for the same NPC, tolerance 0) before removing old code.
- Overkill risk: a general graph with arbitrary node types and traversal (the Graphify model) is more engine than 12 archetypes x ~10 group kinds needs.

## 5. Options
**A. Data tables (light, 1-2 builds).** Add one "Tags" resolver: Social.Tags(c) returns the NPC's flat tag set once per talk (Archetype:Ruler, Social:Nobility, Guild:Thieves, Deity:Dibella, Sly, Royal, Race:Khajiit, Faction:1300, Rep:High...). Move consts and the group switches into one text table `Web.txt` keyed by tag: Price, Awareness, Courage, Tolerance, Greed adjustments. Existing formulas stay, they read the table. Also a matching Player tag set (PlayerTags: Skill:Etiquette:High, Cloth:Exposed, Tired, Guild:Known:Fighters, Rep:Legal:Low).
**B. Rule table with one act pipeline (medium, 3-4 builds; recommended).** A + a single `Acts.txt`/`Rules.txt`: each rule = act (Apologize, Bribe, Intimidate, SmoothTalk, Greeting...), conditions on NPC tags and player tags, effect terms (add to chance, add to price, unlock row, pick line key), plus a `why` label. One evaluator: chance = base + sum of matching terms, clamped, seeded roll, result trace logged. Line-key chain also comes from tags (Variants() reads a `LineAxes.txt` ordering). AB's ApologyReasons.txt is then just this table with a condition column.
**C. Full graph (heavy, 6+ builds).** Typed nodes, weighted edges, traversal and inference (e.g. friend-of-friend opinion, gossip, area opinion). Worth it only if gossip, town opinion, companions or faction events become real; most of that is still unbuilt (Z items 9, 11).

## 6. Recommendation and migration
Option B, built in steps that never break the current build:
1. Tags resolver + Player tags (read-only, additive). Log them in Weeberfall Report and TesterLog. No behaviour change.
2. Move consts and group switches into Web.txt behind the same function signatures (Price, Awareness, Courage, FactionBonus). Default file reproduces today's numbers. Parity-log old vs new for one test round.
3. Build the Contextual Responses (AB, v0.40.x) directly on the rule table: new rows are data. This is the first real payoff and needs no old-code rewrite.
4. Optionally port PersuadeChance/Intimidate/Assess onto the same evaluator once parity is proven; leave Eyes-up/Retaliation ticks alone.
5. Revisit C only when gossip or area opinion is scheduled; the tag sets from step 1 become the node list then.
Rules: Everything ON by default (user rule); loose txt override wins; the writing thread edits the same files as the build; every rule shows a why-trace; the standing "whole web" rule becomes practical because a new feature only adds tags and rules, and cannot forget an axis.

## 7. Decision needed
Go with B starting at step 1? (Build nothing until answered.)
