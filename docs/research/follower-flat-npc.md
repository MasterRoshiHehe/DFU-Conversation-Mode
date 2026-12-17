# Follower mod using flat NPCs: exploration (2026-12-15)

Engine facts are from daggerfall-unity master (read-only clone). Nexus mod knowledge is from memory, NOT verified online.

## 1. Flat NPC vs mobile NPC (engine)
- **Static NPC** = `DaggerfallBillboard` + `StaticNPC` (Game/StaticNPC.cs). Single-facing, planted by the layout builder from RMB people/flat records. Animation = coroutine `AnimateBillboard` swapping UVs or imported textures at `FramesPerSecond` (5 default). Update() only does `LookAt` camera (Y-locked unless FaceY). No collider logic, no motor, no entity. Data: `NPCData` (factionID, nameSeed, gender, race, billboardArchiveIndex/RecordIndex, buildingKey). Weeberfall NPCFR swaps the texture archive/record on these.
- **Mobile NPC** = `MobilePersonNPC` + `MobilePersonBillboard` (8 facings from records 0-4 + mirrored, idle record 5) + `MobilePersonMotor` (CityNavigation grid, exteriors only, 1.3 m/s). It has a `DaggerfallEntityBehaviour` but is a "person", not a fighter.
- **Enemy** = `DaggerfallEnemy` + `EnemyEntity` + `EnemyMotor`/`EnemySenses` + `MobileUnit` (8-facing billboard). Only this stack can fight and chase.

## 2. How followers work today
- Vanilla allies are enemies with `MobileTeams.PlayerAlly` (e.g. summon spells, `CreateFoeGameObjects(..., alliedToPlayer:true)`, quest `change foe X team`). `EnemySenses` already picks targets by team (PlayerAlly attacks hostiles, ignores player). `EnemyMotor` is steering + sphere-cast obstacle avoidance + "stuck" detour timers; **no navmesh** anywhere. Allies follow via the same chase code targeting the player.
- Existing follower mods (from memory, unverified): they spawn an enemy-type ally (class NPC / MobileTypes) or reskin one; all use 8-facing MobileUnit sprites. That is what the user wants to avoid.

## 3. Recommended architecture: "hybrid puppet"
Don't make the flat NPC walk itself (no motor on StaticNPC). Instead:
1. On recruit, hide/disable the StaticNPC billboard renderer (same trick Conversation Mode already uses).
2. Spawn an invisible **ally enemy** (e.g. `MobileTypes.Spellsword`/`Knight` etc via `CreateFoeGameObjects(alliedToPlayer:true)`), hide its MobileUnit renderer, so we inherit movement, stuck handling, combat, team targeting, save/load for free.
3. Parent a **flat billboard child** (copy of the NPC's DaggerfallBillboard with the Weeberfall record) to that body; keep `LookAt` camera (Y-locked).
Alternative (cheaper, no combat): own MonoBehaviour with CharacterController, follow with simple steering + raycast, teleport-to-player when > N m or stuck. Fine for non-combatant.

## 4. Believable animation for a single-facing flat
- Flat has no walk cycle. Fake it: vertical bob (sin, ~2 Hz while moving, 2-3 cm), tiny squash/lean, sprite flip left/right based on movement vs camera right vector (mirrors via UV flip, as MobilePersonBillboard does), idle = normal 5 fps frames; moving = same frames but faster (8 fps) if the set has >1 frame. 
- Weeberfall sets are mostly 1-few frames, so bobbing carries it. Optional NPCFR key for a dedicated walk record (see 5).
- Billboard always faces the camera, so "facing" can't be shown; flip is the only directional cue. Acceptable for the Oblivion-style look.

## 5. NPCFR / portraits
Proposed new optional keys on a record (backwards compatible, ignored by NPCFR itself, read by our mod from the JSON or a sidecar file):
`"Companion": true`, `"CompanionClass": "Helper|Tank|Passive"`, `"CompanionWalkRecord": n`, `"CompanionCost": gold/day`, `"CompanionLines"`: {recruit, dismiss, wait}.
Risk: NPCFR may reject unknown keys: check, else use a separate `Companions.json` keyed by TextureArchive_Record (+ optional faction/name). Portrait comes for free: DynamicPortraits already keys off FlatPortrait/faction mood, so the follower keeps its portrait and mood in conversation.

## 6. Recruit / dismiss via Conversation Mode
ConversationServices already adds service/quest buttons to the Oblivion list. Add "Ask to join you" (shown if NPC's record is in the companion list, disposition >= threshold, not refused) and, when following, "Wait here", "Follow me", "Part ways". Price = gold or disposition/Streetwise/Speech roll. Hook = same place as quest offers (ConversationQuests.cs). Effort for this part: small once the follower exists.

## 7. Combat options
- **Passive**: ally body with no attack (pacified/zero damage); runs from enemies? or just stays. Easiest.
- **Helper**: ally enemy with weak class, level scaled to player; heal/death = flee, "downed" instead of dying (Oblivion style) recommended to avoid losing a recruited NPC.
- **Tank**: higher HP, aggro taunt (set enemies' target to it) - extra hassle, later.

## 8. Save/load
`SerializableEnemy` saves ally enemies and restores the entity, but not our flat skin/NPC identity. Persist our own list (mod `ISerializableModData` / `SaveData` through ModManager mod save) of {NPC hash/faction/name seed, archive/record, mode}; on load, re-spawn near the player. The original StaticNPC in its town must stay hidden: key by `StaticNPC.Data.hash` + buildingKey + mapID, re-check on each layout load.

## 9. Risks
- Original StaticNPC reappears when its block reloads (Better Town Performance / block recycling): need re-hide on `StaticNPC` creation. Verify how BTP pools them.
- Interiors/dungeons transitions: followers must be moved with the player (re-spawn on `PlayerEnterExit` events) or they get left behind or dropped by floating origin.
- Other AI mods (Enhanced combat AI, Kab's AI): they patch EnemyMotor/Senses; a PlayerAlly body is the supported path so low risk.
- Quest/guard crimes: ally attacking townspeople may anger guards; make allies hostile only to `Hostile`-team.
- Performance: one extra entity + billboard, negligible. Many followers (>3) not recommended.
- Daggerfall NPCs in shops/with quest resources must be excluded (quest NPC: `QuestResourceBehaviour`).

## 10. Effort
- Passive follower with bob + save/load: **medium**.
- Conversation Mode recruit/dismiss UI: **small**.
- Helper combat + downed state: **medium**.
- Tank/taunt, interior/dungeon edge cases, BTP re-hide: **medium-large**.

## 11. Recommended minimal v0.1
Passive companion, 1 follower max: recruit via Conversation Mode (needs Companion flag in a sidecar JSON, disposition check), invisible ally body + flat billboard child with bob/flip, teleport catch-up when >25 m or stuck 3 s, "Wait/Follow/Part ways", dismiss re-shows the original flat where it stood. Persist via mod save. Add combat helper in v0.2.

## Open questions for the user
1. Combat or purely a visual companion at first?
2. Any NPC, or only specially flagged ones (e.g. named Weeberfall characters)?
3. Should the follower enter dungeons/interiors with you?
