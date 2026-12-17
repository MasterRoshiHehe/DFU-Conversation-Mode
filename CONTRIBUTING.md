# Contributing

Read [docs/DEV-RULES.md](docs/DEV-RULES.md) first. In short:

1. **Rules live in the Web.** Gameplay rules (odds, prices, thresholds, gating) are rows in `data/Web.txt`, read via `src/Web.cs`. Do not add hard-coded formulas; add a Web row and a case in `src/WebSelfTest.cs`.
2. **Sentence-path rule.** Player dialogue is one sentence built from branches. Run `tools/check_sentences.py` after changing line files.
3. **Whole-web rule.** A new feature must consider skills, factions, archetypes, reputation, tags, race, gender and class.
4. **On by default.** New settings default to on, and are on in all presets.
5. **Child safety checks stay in code** (`Web.IsChild`, `Retaliation.CanHit`).
6. No stage directions in NPC lines, nothing written to the logbook, diagnostic logging off by default.
7. Do not commit game assets, other people's mods, or audio without a recorded licence.

## Releases (standing rule)

Every new version tag has a GitHub release with the built `conversation mode.dfmod` attached; never ship a version without one. Compile `mod/prebuilt/ConversationMode.dll.bytes` first (see docs/BUILDING.md), bump `ModVersion`, commit, then `git tag vX.Y.Z; git push origin main vX.Y.Z`. The `Release` workflow checks the tag against `ModVersion`, packs and attaches the .dfmod.

Open an issue before large changes. Commits go to `main`; releases are tags `vX.Y.Z`.
