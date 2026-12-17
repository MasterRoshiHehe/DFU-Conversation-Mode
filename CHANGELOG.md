# Changelog

Condensed from [docs/development-log.md](docs/development-log.md), which has the per-version detail.

## 0.51.3 (2026-12-17)
- Tone-aware replies: the writer's `[<what>:Tone:<T>]` reply lines (ContextLines, ArchContextLines) are bundled; tone always plays a part in replies.

## 0.51.2 (2026-12-17)
- Tone rule: the chosen tone affects reactions everywhere.

## 0.51.1 (2026-12-17)
- Fix: Upper portraits looked warped.

## 0.51.0 (2026-12-17)
- Recognition greetings for NPCs met before; lines mentioning the player's name are dropped until the "name known" step.

## 0.48 - 0.50 (2026-12-17)
- All gameplay rules moved into `Web.txt` (167 tables); old built-in duplicates removed; one act pipeline.
- "Second chances": contextual apologise, bribe, intimidate, smooth talk, retry a refused question, demand a choice.
- Race voice barks (one clip per NPC), Nya option for Khajiit.

## 0.41 - 0.47 (2026-12-17)
- Web rule system (`Web.cs`, `WebSelfTest.cs`), the sentence-path rule, one menu list, global services follow-up.

## 0.30 - 0.40 (2026-12-16/17)
- Lip sync, idle comments, archetypes (12 Jungian types), disposition (-100..100), tastes, guild envy and knowledge, voice clicks, Harmony loading via Daggerfall.Harmony.

## 0.17 - 0.29 (2026-12-16)
- Consequences system (dismiss, slap/punch, throw-out), "eyes up here", service icon buttons, pop-ups inside the conversation, race relations.

## 0.10 - 0.16 (2026-12-15)
- In-world lit portraits, portrait spots, fades, dialogue mood (Dynamic Portraits 1.3.0), fonts, retro mode.

## 0.5 - 0.9 (2026-12-14/15)
- Oblivion layout, quest offers in the conversation, NPC menus absorbed, solid-edge portraits.

## 0.1 (2026-12-12/14)
- Prototype: camera zoom, hidden sprite, see-through talk window, compatible with Advanced Dialogue.
