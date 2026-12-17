# Conversation Mode todo list

Things the user parked for later. Newest at the bottom.

- Pre-release: public API for other mods to hook into CM (register menus, entries, lines). Must be done before release.
- Talk menu step 5: typed search, Recent, number keys (parked until the user has tested 0.37).
- Services and other mods' NPC menus become steps of the Ask path (AbsorbServices / AbsorbNpcMenus are off for now).
- Pickpocket: stolen items go into the NPC's inventory so they can be stolen back.
- Web follow-up: port ThreatKind, PersuadeChance, Intimidate, the Retaliation.Assess curves, the ApologyChance lie rule and the AboutTalk/GuildKnowledge ids into Web.txt; remove the legacy fallbacks after a clean test round.
- 2026-12-17 (user): the "rent a room" box ("For how many days will you require the room?" + number field) becomes part of our conversation UI.
- 2026-12-17 (user): general rule for NPC speech: every "." starts a new message, so long sentences never fill the screen. Applies to every NPC text (vanilla, AD, quest, our own lines).
- 2026-12-17 (user): Khajiit players speak Khajiit style in their dialogue choices ("this one" third person, like Khajiit NPC lines). Setting under Immersive, toggleable, ON by default (and in presets).
