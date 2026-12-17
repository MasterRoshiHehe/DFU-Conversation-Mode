# Conflict bridge mod: feasibility (DFU 1.1.1 engine, commit bdb10f9)

## Verdict
Feasible, medium effort. A minimal version (locations + RMB blocks + buildings) is roughly 300-500 lines of C# plus Harmony. Persistence is easy because the engine already saves a "WorldDataVariants" table in every save. Needs Harmony: yes (static methods, no event hooks exist for this).

## How DFU resolves overrides today
- WorldData replacements are JSON TextAssets looked up BY FILE NAME: `location-<region>-<loc>.json`, `<BLOCKNAME>.json` (RMB/RDB), `<block>-<blockIndex>-building<rec>.json`, plus `locationnew-*-<region>.json` for added locations.
- Code: `Assets/Scripts/Utility/AssetInjection/WorldDataReplacement.cs` (GetDFLocationReplacementData, GetDFBlockReplacementData, GetBuildingReplacementData, GetDFRegionAdditionalLocationData). Callers: MapsFile.cs:999, BlocksFile.cs:385 and 850, RMBLayout.cs:680, travel map window.
- Lookup goes loose files in StreamingAssets/WorldData first, then `ModManager.TryGetAsset(name)` (`Assets/Game/Addons/ModSupport/ModManager.cs:404`), which walks mods in REVERSE load order and returns the first hit. So the last-loaded mod wins whole-file; losers are never read. No merge, no event.
- Results are cached in static dictionaries (`locations`, `blocks`, `buildings`) in non-editor builds, keyed by name+variant. A bridge patch must sit before or replace the cache path.
- Key point: two mods only conflict when they ship the SAME file name. Mods editing different cells do not conflict at all. The bridge only matters for same-key overlaps.

## Engine feature that already does 80% of persistence: Variants
- `WorldDataVariants.cs` stores per-location, per-block, per-building variant strings. File name gets the variant appended (`location-R-L<variant>.json`, `BLOCK<variant>.json`, `...building<rec><variant>.json`).
- Saved in the save game (SaveLoadManager.cs:1125 save, 1465 restore) and cleared on new game (PlayerEntity.cs:818). Quests set them via the WorldUpdate action; any mod can call `WorldDataVariants.SetLocationVariant/SetBlockVariant/SetBuildingVariant`, which also calls `RMBLayout.ClearLocationCache()`.
- Limitation: variant lookup still goes through TryGetAsset by variant-suffixed NAME. Competing mods ship the plain name, so variants can't select between them unless a mod author renames files. So variants give the save-persistence for free but not the "pick mod A vs mod B" part.

## Where the bridge intercepts
Harmony prefixes (returning false with `out` set) on three static methods:
1. `WorldDataReplacement.GetDFLocationReplacementData(region, loc, out DFLocation)`
2. `WorldDataReplacement.GetDFBlockReplacementData(block, name, out DFBlock)`
3. `WorldDataReplacement.GetBuildingReplacementData(blockName, blockIndex, rec, out data)`
Optionally 4: `GetDFRegionAdditionalLocationData` for `locationnew` collisions (two mods adding a location with the same name/index).
In each prefix: build the file name, enumerate ALL enabled mods (`ModManager.Instance.Mods` / `EnumerateModsReverse`, public) and call `mod.HasAsset(name)` / `mod.GetAsset<TextAsset>(name)` (public in Mod.cs). If 2+ mods have it, choose one, deserialize with `SaveLoadManager.Deserialize` exactly as the original does, call the engine's `AssignBlockIndices` / `ReplaceRmbBlockBuildingData` equivalents (private/internal: reflection or copy), keep own cache. Only when there is a real conflict; otherwise return true and let vanilla run (zero behavior change for non-conflicting setups).
Alternative without Harmony: none clean. A loader mod cannot reorder `TryGetAsset`. Loose files in StreamingAssets/WorldData win over mods, so a bridge could copy the chosen file there, but that writes to the user's install and breaks on save switch; rejected.

## Persistence design
- Pick key = (region, location) for locations; (region, location, blockName) for blocks; (blockName, rec) for buildings. Choice = mod GUID/FileName, not index, so reordering or adding mods doesn't reshuffle.
- Seed: hash(save-unique id + key) -> index into the sorted list of conflicting mod GUIDs. Deterministic, needs nothing stored, but changes if the candidate list changes (mod added/removed).
- Better: store the chosen GUID. Use the mod's `IHasModSaveData` (ModTypes.cs:260, `Mod.SaveDataInterface`) to write a dictionary key->GUID into the save; first visit makes the pick (seeded random, so results are the same across reloads even if the dictionary were lost), later visits read it. If the chosen mod is gone, re-pick and update. New game: the engine clears variants; the bridge should clear its table on the same event (SaveLoadManager.OnLoad/StartNewGame).
- Need a stable per-playthrough id: use character name + creation time, or a random int stored in the bridge's own save data at first save/new game. DFU has no built-in save GUID; verify during build.

## Risks / hard parts
- Exteriors vs interiors: location JSON contains the block list (layout); block JSON is the RMB/RDB data; building records point to interiors. Picking per level independently can yield a franken-town (mod A layout, mod B buildings, mismatched building indices, wrong doors/quest buildings). Safest unit: pick ONE mod per location and force blocks and buildings of that location to the same mod. Block-level picking should be opt-in.
- Blocks are shared across locations (e.g. generic MAPS blocks reused by many towns). A block pick must be keyed per location, using `WorldDataVariants`'s `lastLocationKey` trick (set in GetDFLocationReplacementData), or picks will leak between towns.
- Quest-linked locations/buildings (quest-given dungeons, Main Quest places, guild halls, houses): never randomize these, or make a safelist. A mod that changes a quest dungeon's block list can break a quest that is mid-run. Also: swapping a location after the player has visited changes saved state (loot, dead NPCs, discovered building lists). Picks must be fixed BEFORE first visit; never re-roll on load.
- Already-generated state: cached locations in RMBLayout (`ClearLocationCache`), PlayerGPS discovery, SaveLoad of building data. Pick must be made before first use that session; clear the caches after changing.
- Partial overlaps: mod A edits blocks X,Y; mod B edits Y,Z; both lack a whole-location file. Per-block randomization is fine for Y, but A's Y may expect A's X neighbors. Need a "conflict group" rule (treat all blocks of a location as one unit when any mod replaces the location file).
- Non-WorldData conflicts are NOT covered: textures, meshes, flats, quests, name banks, DB tables, scripts have their own lookups (TextureReplacement, MeshReplacement, TextAssetReader...). A texture pack doesn't conflict-randomize sensibly (it would flicker). Scope should stay WorldData only.
- Mods that bypass these methods (e.g. Harmony-patching MapsFile, runtime-created locations, "Unity worldmap" mods, Interesting Eden/Horizon/Iliac Bay style mods) won't be seen by the bridge, and a mod that also patches the same methods creates Harmony order issues (use Harmony priority and `HarmonyAfter`/`Before`).
- Multiplayer-like desync: DFU is single player; the only "desync" is between a save and a changed mod list. Handled by storing GUIDs and falling back to re-pick with a log line.
- Each override only gets Debug.Log "Found DFLocation override" and nothing else, so conflict detection must be implemented by the bridge itself (enumerating mods).
- Editor builds skip the caches (`#if !UNITY_EDITOR`); behaviors differ slightly there. Test in a built player.

## Recommendation / minimal first version (v0.1)
1. Harmony prefix on `GetDFLocationReplacementData` only. Conflict = 2+ enabled mods contain `location-R-L.json`.
2. Pick per location, deterministically seeded by (per-save random id + region + location), choice stored in `IHasModSaveData` as GUID.
3. When a location is picked, also route that location's `GetDFBlockReplacementData` and `GetBuildingReplacementData` calls to the same mod (reuse the lastLocationKey trick), falling back to vanilla if that mod lacks the file.
4. Safelist of quest/main-story locations excluded by default; setting to turn the bridge off, weighting per mod, and a log/overview of detected conflicts (a "conflict report" screen is cheap and useful by itself).
5. Phase 2: block-level and building-level independent picks, `locationnew` collisions, user-defined groups.
Effort estimate: v0.1 about 1-2 days including a test rig (three dummy mods overriding the same town). Reading all candidate files requires no unpacking: assets are in the mod bundles via `Mod.GetAsset`.

## Open questions for you
- Which real mods collide today (names and which cells)? That decides whether location-level is enough or block-level is needed. A conflict-report-only first build would answer this on your actual load order.
- Is the goal variety per playthrough (random once, then fixed) or per-location "mix and match" so every mod gets visible? (Same design, only the weights differ.)
- Should it also work on interiors that mods override through building JSON (`...-building<rec>.json`) independently of the town layout?
- Per-save id source: OK to store a random id in the bridge's own save data, accepting that old saves get a fresh pick on first load of the bridge?
