# Design: NPCs don't know the player's name (Conversation Mode)

Status: DESIGN ONLY, not built. Waiting for user approval and answers to the open questions at the end.

## 1. The idea
By default an NPC does not know the player's name. The player can introduce themselves as a step in a sentence path ("My name is..."). If the player's reputation precedes them, the NPC already knows. This mirrors the existing HideNames feature (the player does not know the NPC's name until told) in the other direction.

## 2. What exists today (verified in InWorld/src)
- `ImmersiveNames.cs`: `known` HashSet of NPC names the player has learned, saved in `ImmersiveSaveData.KnownNames` (IHasModSaveData). `ScrubPlayerLine` swaps the NPC's name out of the player's opening line.
- `Social.cs`: `SocialNpcRecord` per NPC (Key, Met, TimesMet, Opinion, Facts, Flags, LastDay, PrevDay...), saved in `SocialNpcs`. Already has permanent `Facts` and `Flags` lists, and Web conditions `Flag:`, `Fact:`, `TimesMet`.
- Web.txt already has: `Rep:<faction>`, `Member:`, `MemberGroup:`, `BestRank`, `Rank`, `LegalRep`, `Level`, `PlayerRead` (incl. Fame and Law readings), `NpcArch`, `NpcGuild`, `NpcSocial`, `Fear`, `Is:<Group>`, `[First:Address]`.
- Vanilla DFU lines use `%pcn` (player name) in some NPC answers and greetings. Those are the leak points to control.

## 3. Core model
Per NPC record add ONE new state, stored as a Flag/Fact (no new save format needed):
- `Flag:KnowsName` = this NPC was told the player's real name.
- `Fact:AliasName=<text>` = the name the player gave this NPC (lie or nickname), if different from the real one.
- `Flag:HeardOf` = the NPC knows of the player by reputation or gossip but may not have the name confirmed.

Two separate questions, both answered by Web.txt tables (no C# formulas):
1. `[Group:KnowsPlayer]`: does this NPC know the player without being told? (reputation precedes)
2. `[Sum:NameSpread]` / `[Sum:NameShareReaction]`: what happens when the name is told or leaks.

State resolution (read order): Flag:KnowsName, then Is:KnowsPlayer, else unknown. Unknown: NPC uses no name, uses the address from `[First:Address]` (sir, my lady, stranger, traveller).

## 4. How reputation is judged (Web.txt rows)
`[Sum:Renown]` = how widely the player is known to THIS NPC, 0..100. Rows by condition (illustrative values, tunable):
- Faction: `NpcFaction/NpcGuild` with `Rep:<NPC's faction> >= 40` +25; `>= 70` +25 (their own people know a respected member). `MemberGroup` matches (player is in the NPC's guild) +20, plus `Rank` scaling (high rank = known to peers; officers and guild members know each other by name; guild rank 5+ +20).
- Nobility/Royal NPCs: they know only those with `BestRank` high in knightly orders / court, or `Rep:` with their house high. A freelancer vs devout throne follower bracket (user's earlier decision) = Rep thresholds differ by `NpcRoyal`.
- Fame: `PlayerRead:Fame` (existing -1..1 reading) scaled: positive fame adds, infamy also adds (known for the wrong reasons).
- Crimes: `LegalRep` in the region low = known to guards and townsfolk (`NpcGuild:` / `NpcType` guards: +40 at LegalRep <= -X). Wanted or recently arrested = guards know the name, others only "heard of a criminal".
- Quest deeds: quests completed for this NPC's faction/region (a quest-done Fact per faction; `Fact:QuestDone:<faction>`) +20 for that faction's NPCs.
- Level: `Level >= 15` a small bonus (adventurer of note); never alone enough.
- Region/locality: small towns know more (everyone hears), cities less. Needs a `Town:Small|Large` condition from the location (check DFU `GameManager.StreamingWorld`/`PlayerGPS` building count; new condition `RegionSize`). Tags exist? not yet: ask the web thread to add.
- Class/Intelligence of the NPC: `NpcArch` Scholar/Sage/Merchant types read people (+ for Intelligence-style archetypes), Hermit/Commoner -. Archetype Notice/Warmth params reused. Gossipy archetypes (Jester, Caregiver, Innocent) spread names more.
- Time: `TimesMet` and `LastDay`: the NPC met you, you said no name, they still do not know it; but long-met companions (TimesMet >= 5 with Opinion >= 20) may ask your name themselves ("we have talked often and I never learned your name").
- Disguise/cloth: `Cloth:`/`Look:` tags (hooded, masked, guild uniform) lower Renown; armor of an order raises it for that order.

Threshold: `Renown >= 60` = Is:KnowsPlayer (name known). `30-59` = Flag:HeardOf: the NPC says "I have heard of someone like you..." and asks to confirm ("are you...?") as a sentence-path step; `< 30` unknown.

## 5. Player telling the name: sentence paths
New branch under the Ask/intro area, root header example "Let me introduce myself..." (header shows the sentence so far, each row continues it, last completes one real sentence):
- Lead: `"Let me introduce myself..."`
  - `"I am <name>."` (true name, always available)
  - `"The name's <name>, if you must know."` (Blunt tone)
  - `"Call me <alias>."` (alias list: a short fixed set built from player class/race/rep tags, e.g. "the Stranger", a nickname from a guild title; never free text, per sentence rule)
  - `"I'd rather not say."` (decline, tone variant)
  - Lie path: `"...my name is <false>"` rows offered only with `Streetwise`/`Illusion/Mercantile` level (Web `[List:AliasKinds]`), success = `[Sum:LieSpotScore]`-style roll vs NPC (reuse existing `LieSpotScore`/`LieDeception` tables).
- Header continues "...and I am here about..." can chain into the existing contextual acts (Apologize/Bribe) so telling the name is a normal step, not a special menu.
- The NPC reply: new line family `NameLines.txt` (writer) with keys `Name:Told`, `Name:Known`, `Name:Heard`, `Name:Lie`, `Name:Refused`, `Name:Gossip`.
- If name is known via reputation, the first-contact greeting uses a Name:Known variant ("You're <name>, aren't you? I know that face") and NPC may use `%pcn`.

## 6. Consequences of sharing a name
All via `[Sum:OpinionChange]` Choice reasons (new reasons: NameTold, NameRefused, NameLie, NameLieCaught) so no C# formulas.
- Told true name: small opinion + for warm/trusting archetypes (Innocent, Caregiver, Everyman); neutral for Ruler/Sage; negative for Outlaw/Rebel NPC when player is a wanted person? (they may hate or hail you).
- Refused (NPC asked): minus for nobles/guards/officials (they demand names); little for commoners.
- Guards: a guard with `Fact/Renown` high AND LegalRep low reacts: "Stop right there, <name>" = arrest/fine/bribe path using the existing Retaliation/Bribe tables. Telling a guard a true name while wanted = bad; lying works with Streetwise (`LieSpotScore`).
- Thieves/Dark Brotherhood: sharing a name with the Underworld is a mark of trust or risk; `Group:ShadowGuild` rows (+ opinion if member, - Fear if unknown). Real name given to a ShadowGuild NPC while having Brotherhood rep high could create Flag:Contact for later quest hooks.
- Lies: false name stored as `Fact:AliasName`. If a later NPC in same town (shared gossip) knows the real name, the lie can be caught (opinion drop, "you told me otherwise").

## 7. Gossip spreading names to other NPCs
Scope-limited so it is cheap and savable:
- Each "told" event writes a town-level fact `TownKnows:<locationId>` plus `Count` (not per NPC), only when the player's act is notable (told to an innkeeper/guard/noble OR high-Renown event: quest finished, crime, fight).
- `[Sum:GossipReach]` decides which NPC types in that location treat the name as known: innkeepers, merchants, guards gain +Renown; commoners need 1 more event. Uses `NpcSocial` groups and archetype gossip weight.
- Gossip decays: `DecaySteps`-style per day, and does not cross towns unless a faction link (same guild or same faction chain) shares it (guild NPCs know a guild member's name region-wide).
- Lie interplay: gossip carries the alias or the real name according to what was told.
- Hard limit: a record cap (reuse the MaxRecords drop of met-only records) so saves stay small.

## 8. Interaction with Immersive HideNames
Symmetric but independent switch: new setting `Immersive > HidePlayerName` (ON by default and in all presets, nested under the Immersive master switch like HideNames). When OFF, every NPC knows the name (vanilla `%pcn` behaviour). Existing `ImmersiveNames.ScrubPlayerLine` is the template: scrub `%pcn` / the player's name from NPC lines when unknown (replace with `[First:Address]` result), restore when known. Quest dialogues and vanilla `%pcn` in quest text need a hook (TalkManager macro expansion path, same place `TalkPatches.Expand` is used) - to verify with Graphify before coding.
Not-yet-known NPCs also can't address the player by name in idle/greeting lines: lines using the name get a `Needs:Name` marker or are gated by `Flag:KnowsName` in the line variant list (`List:LineVariants`).

## 9. Web.txt additions (tags / tables)
Groups: `KnowsPlayer`, `Gossiper`, `OfficialDemandsName` (guards, nobles, officers), `NameSensitive` (Underworld).
Conditions (new in Web.cs, read-only tags): `NameKnown`, `NameHeard`, `AliasGiven`, `Renown` (number), `RegionSize`.
Tables: `[Sum:Renown]`, `[Group:KnowsPlayer]`, `[Sum:NameTrust]` (willingness to take the told name at face value), `[Sum:NameLieCatch]`, `[Sum:GossipReach]`, `[List:AliasKinds]`, `[First:NameAsk]` (does the NPC ask), OpinionChange Choice rows NameTold/NameRefused/NameLie/NameLieCaught, `[First:NameAddress]` (name vs title; Khajiit "this one" and Argonian first-person manners still apply, race changes manner only).
Settings: `Immersive > HidePlayerName` (ON), `GossipNames` (ON).

## 10. Self-test cases (WebSelfTest.cs)
1. Synthetic commoner, Rep 0, LegalRep 0 -> Renown < 30, unknown.
2. Same NPC with `Rep:` 80 in the NPC's faction -> KnowsPlayer.
3. Guard NPC + LegalRep very low -> Renown >= 60 (knows the criminal).
4. Child NPC (`Web.IsChild`) never takes part in name gossip or lie catches; no bribery/threat via name paths.
5. Alias told -> Fact written; true-name gossip in same town makes `NameLieCatch` odds > 0.
6. HidePlayerName OFF -> everyone knows.
7. Khajiit/Argonian address manner variants unchanged.

## 11. Lines the writer must produce (NameLines.txt)
By tone (Polite / Normal / Blunt) and archetype (12 Jung) and social group, each fitting the sentence-path rule:
- Player lead and continuation rows (introductions, alias rows, refusal, lies by skill, nickname by player tags).
- NPC replies: unknown-asks-name, name received (per archetype and faction), name already known by reputation (fame, infamy, guild, quest deed, wanted), heard-of confirm ("are you...?"), lie accepted / caught, refusal reactions, guard demand, gossip reveal ("word travels"), Khajiit and Argonian manners, nobles and royals (titles), children (innocent, safe, no threats).
- Lore-friendly, no Skyrim-era lore. No stage directions or props.

## 12. Order of build (when approved)
1. Web.txt Renown tables + conditions (web thread).
2. Save flags + `HidePlayerName` setting + `%pcn` scrubbing (build thread).
3. Introduction sentence path + NPC reply lines (writer).
4. Opinion reasons, guard reactions, lies (build + web).
5. Gossip.
6. Self-test cases.

## 13. DECISIONS (user, 2026-12-17)
1. Quest text goes through our interface, so our rules apply: if the NPC knows the name, it is used; if not, it is not (scrub to address/title).
2. NPCs you have met many times ask your name themselves. Contextual to all tags (TimesMet, Opinion, archetype, faction, rep, tone, race, gender, class); a Web.txt row set `[First:NameAsk]`, not a fixed count.
3. Lies are allowed. The row is marked "(Lie)" in front of the selection, then the player TYPES the name they want to give (free-text entry; a deliberate, user-approved exception to the fixed-row sentence rule, the typed name is joined into the sentence "My name is <typed>"). Catch odds from existing LieSpotScore/LieDeception tables; the alias is stored as Fact:AliasName.
4. Gossip is local (the town / the NPC's own circle), scaled by the player's character and the severity of the act. It spreads further only for something catastrophic or when an in-universe reason makes a faction pass the word (guild chain, order, temple, Brotherhood...). Severity and faction reach are Web.txt rows.
5. Stay off the game's arrest system for now. A guard who knows a wanted player only talks, demands a name, fines or refuses via existing tables. Custom arrest integration is a later idea.
6. A town-size tag (`RegionSize`) with a small code hook is approved.

## 14. Remaining questions
- The message ended with a stray "5": unclear if that was a typo or a note on question 5.
- Typed alias: any length limit/filter (profanity, a real NPC's name, empty)? Proposal: max 20 characters, letters/spaces/apostrophes, no empty, no match of the NPC's own name.
- Should a typed alias be remembered by the NPC under the name, and reused by other NPCs through local gossip? Proposal: yes, local gossip carries what that NPC was told.

## 15. Owner review (social design thread, 2026-12-17) - changes needed before build
This doc is now owned by the social design thread ("Explore persuasion minigame for conversation mod"). Review against what is built (CM 0.50.4):
1. **Section 5 contradicts decision 13.3.** It says the alias is "never free text, per sentence rule". Decision 3 allows a typed name for lies (and nicknames). Fix: the "(Lie)" row ends in a typed name; the fixed alias list (class/race/rep nicknames) stays for non-lie aliases. The typed name is joined into the sentence "My name is <typed>".
2. **Free-text entry:** the bribe custom amount already uses vanilla DaggerfallInputMessageBox (TextBox with Numeric). The same box with a non-numeric TextBox gives the typed name, so no new UI is needed. Groundwork item, small.
3. **Section 4 needs two inputs that do not exist yet:** `RegionSize` (approved, small hook from PlayerGPS/location) and `Fact:QuestDone:<faction>` (no quest-completion record exists in the mod; needs a hook on quest end or reading the faction rep jump). Quest deeds can be dropped from v1 Renown; keep Rep, Member/Rank, LegalRep, Fame, Level, TimesMet, cloth tags.
4. **Gossip store (section 7):** new town-level save data (TownKnows:<locationId>) is a new structure in ImmersiveSaveData; it needs the same cap/decay discipline as SocialNpcRecords (small, local, decays). Build it as groundwork before the name feature.
5. **Guards (section 6):** decision 5 says no arrest system. A guard who knows a wanted player uses the existing Second Chances paths (demand, fine, refuse, bribe, smooth talk), so reuse Demand (v0.50) rather than new logic.
6. **Remaining questions (section 14), proposals unchanged:** typed alias max 20 chars, letters/spaces/apostrophes, not empty, not equal to the NPC's own name; local gossip carries the alias that NPC was told. The stray "5" was a typo or lost note; ignore unless the user re-raises it.
7. **Scrub hook (section 8):** verify the macro-expansion point (TalkPatches.Expand / %pcn) with Graphify before coding; quest text goes through our interface so our scrub applies.
8. **Build order stays** (1 Web Renown rows, 2 save flags + HidePlayerName + %pcn scrub, 3 intro sentence path + NameLines, 4 opinion reasons + guard + lies, 5 gossip, 6 self-tests), with groundwork first: text entry, town gossip store, RegionSize tag. Disposition cap redesign (-100..100) is a separate item to confirm with the user: the current Opinion offset is clamped at +/-40.
