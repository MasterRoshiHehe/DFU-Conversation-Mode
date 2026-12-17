# Conversation Mode development rules (from v0.48.0, user 2026-12-17)

1. **Rules live in the Web.** Every gameplay rule (odds, prices, groups, thresholds, opinion changes, response gating, line variant order) is a row in `Web.txt`, read through `Web.cs` (`Web.Sum/First/Best/List/Is`, `Web.FirstNumberOnly`, `Web.ListOnly`). Never add a new hard-coded C# formula or threshold. A loose `StreamingAssets/Mods/.../Web.txt` overrides the bundled one.
2. **New features add Web rows.** A new feature adds its tags/groups and its `Web.txt` rows, plus a case in `WebSelfTest.cs` where a parity value exists. New rules go straight into Web.txt with the helpers above (no built-in copy).
3. **Stays in code:** child-safety checks (`Web.IsChild` = faction chain 514 OR [Group:Children], Web.txt can only widen it; `Retaliation.CanHit` keeps its own check), mod settings, and engine mechanics (windows, camera, portraits, audio).
4. **Always:** the sentence-path rule (player dialogue = one sentence built from branches), the one-list rule, the whole-web rule (skills, factions, archetypes, rep, tags, race, gender, class...), new features ON by default and in all presets, no stage directions or props in lines, nothing written to the logbook.
5. **Map:** `/mnt/project-files/research/web-rule-map.md` ("v0.48.0 status") lists every rule and where it lives. Read it before touching a rule.
6. **Deploy protocol:** the build thread and the web thread each post "deploying vX now", re-sync the other's files from the PC first, and wait for "done". HANDOFF.md is append-only.
