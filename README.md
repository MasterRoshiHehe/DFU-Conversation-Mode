# Conversation Mode for Daggerfall Unity

An Oblivion-style conversation system for [Daggerfall Unity](https://github.com/Interkarma/daggerfall-unity) 1.1.1. When you talk to an NPC the camera moves in, the NPC's portrait is lit and shown in the 3D world, and the talk window is replaced by floating text, with a people-aware social layer behind it: NPCs have personalities, remember you, react to how you look and act, and answer according to their faction, race, gender, class and your own skills and reputation.

It does not register its own Talk window. It restyles whichever `DaggerfallTalkWindow` is open (vanilla, Advanced Dialogue, other subclasses), so it works alongside them.

Status: in active development (current manifest version 0.99.33). Most recent builds are untested in game; see [docs/development-log.md](docs/development-log.md).

## Features

- **Cinematic talk**: camera zoom, hidden world sprite with cross-fade, HUD hidden, see-through window, portrait lit like the NPC's spot (per-NPC portrait spots read from Weeberfall/NPCFR data).
- **One sentence per path**: everything the player says is built from branches that join into one grammatical sentence.
- **Services in the conversation**: shops, banks, guilds, rooms, quests and other NPC menus are offered inside the talk, with icon buttons.
- **Typed speech and race voice barks**, optional lip sync from mouth overlays (needs Dynamic Portraits data).
- **Social web**: 12 Jungian archetypes, disposition and opinion (-100..100), faction feelings and guild envy, tastes, recognition greetings, "eyes up here" reactions, consequences (dismissal, slap/punch, throw-out), and "Second chances" (apologise, bribe, intimidate, smooth talk).
- **Rules as data**: every gameplay rule (odds, prices, thresholds, gating) lives in `data/Web.txt`, read through `src/Web.cs`. A loose `Web.txt` in the mod's StreamingAssets folder overrides the bundled one, so rules can be tuned without rebuilding.
- Settings with three presets, all new features on by default.

## Requirements

- Daggerfall Unity 1.1.1.
- Optional: [Dynamic Portraits](https://github.com/MasterRoshiHehe/DynamicPortraits) (animated portraits, moods, lip sync), and Daggerfall.Harmony (`daggerfall.harmony`; Conversation Mode waits for its Harmony library and never loads a loose `0Harmony.dll`).
- Optional: Advanced Dialogue, [Sprite Sound Framework](https://github.com/MasterRoshiHehe/SpriteSoundFramework), Weeberfall NPC data for per-NPC portrait spots.

## Install

1. Download `conversation mode.dfmod` from the [latest release](../../releases/latest).
2. Copy it into `DaggerfallUnity_Data/StreamingAssets/Mods` and enable it in the mod list.
3. Adjust settings in the in-game Mod Settings.

Optional: `cm auto test (optional).dfmod` from the same release is a developer test that runs Conversation Mode's systems by itself and writes a report; see [autotest/README.md](autotest/README.md).

The sounds (slap, voice click and race voice barks) come from The Elder Scrolls III: Morrowind. They are Bethesda's, not covered by the MIT licence, and are shipped only inside the `.dfmod` release files, not in this source repository. See [assets/audio/README.md](assets/audio/README.md).

## Layout

| Folder | Contents |
|---|---|
| `src/` | C# source (compiled into `mod/prebuilt/ConversationMode.dll.bytes`) |
| `data/` | `Web.txt` rule tables, archetype table, and all dialogue line files |
| `assets/` | Service icons, lip-sync mouth shapes, audio notes |
| `mod/` | Manifest, settings, presets, prebuilt DLL |
| `docs/` | Rules, design notes, research, development log |
| `autotest/` | Optional CM Auto Test companion mod (source, manifest, prebuilt DLL) |
| `tools/` | `build_dfmod.py`, `sync_voices.py`, `check_sentences.py` |

## Building

See [docs/BUILDING.md](docs/BUILDING.md). Short version: compile `src/*.cs` and `src/NVorbis/**/*.cs` (see BUILDING.md) with `mcs` against DFU's `Managed` DLLs into `ConversationMode.dll.bytes`, then pack with `tools/build_dfmod.py`. Pushing a tag `vX.Y.Z` makes GitHub Actions pack the committed DLL and publish a release.

## Credits

- Author: MasterRoshiHehe. Dialogue lines written with Claude.
- Daggerfall Unity by Interkarma and contributors (MIT).
- Minigame music "Cocktails and Lobsters" by Alexander Nakarada (serpentsoundstudios.com), used with credit.
- NVorbis 0.10.5 by Andrew Ward (MIT), bundled in `src/NVorbis/` for OGG playback.
- Slap, voice click and voice bark sounds: from The Elder Scrolls III: Morrowind, (c) Bethesda Softworks, used in the release `.dfmod` only.
- Mouth shapes follow [Rhubarb Lip Sync](https://github.com/DanielSWolf/rhubarb-lip-sync)'s shape set (drawn by the author).
- Compatible with Advanced Dialogue by carademono, Dynamic Portraits and Sprite Sound Framework; none of their code is included here.

## Licence

[MIT](LICENSE). The MIT licence covers this repository's source and data only, not the Bethesda sounds above. Daggerfall is a trademark of Bethesda Softworks; this project is unofficial fan work.
