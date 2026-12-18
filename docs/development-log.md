# Hand-off: Oblivion-style conversation mode for Daggerfall Unity

Read this first, then `feasibility.md` (same folder: full study, risk table, addenda). Nothing has been built or run in game yet. User: Glarthon. Target: DFU 1.1.1, Unity 2019.4.40f1. User's workspace: `F:\Moddings\DFU\OblivionConversation\` (reference mods in `src\`). User preference: short answers, no filler.

## Goal
When the player talks to an NPC: camera zooms toward them, the NPC's world sprite is hidden, the dialogue UI becomes a slimmed-down semi-transparent overlay (not the vanilla full-screen 320x200 window), and the NPC portrait is shown (with DynamicPortraits animation support) so it feels like looking closer. A compact (non-fullscreen) view is the fallback/mode setting. Must be compatible with Advanced Dialogue (AD) - user's explicit requirement.

## Decision (agreed with user)
Overlay controller, NOT our own registered Talk window.
- A mod MonoBehaviour watches `DaggerfallUI.UIManager.TopWindow`. When it is a `DaggerfallTalkWindow` (vanilla or AD's subclass), run conversation mode: FOV zoom, hide sprite, restyle the open window's widgets (via reflection on the base-class protected fields), restore everything on close.
- Why: AD registers `ADTalkWindow` as the Talk window unconditionally (`UIWindowFactory.RegisterCustomUIWindow(UIWindowType.Talk, typeof(ADTalkWindow))`); Modern Dialogue does the same. Only one registration wins (last loaded), so a second registered window loses AD's logic. A controller that never registers anything coexists with both.
- Cost accepted by user: reflection on protected members is more fragile (renames break at runtime; AD may reset layout after our changes; button art is baked into the background). Mitigation: validate every field/method at startup, log clearly, fall back to zoom + sprite hide + see-through backdrop only. Optional later: own window class only when AD is not installed.

## Engine facts (repo: https://github.com/Interkarma/daggerfall-unity, public; paths under `Assets/Scripts/`)
- Talk start: `Game/PlayerActivate.cs` ActivateStaticNPC / ActivateMobileNPC -> `Game/TalkManager.cs` `TalkToStaticNPC` / `TalkToMobileNPC` -> private `TalkToNpc()` -> `DaggerfallUI.UIManager.PushWindow(DaggerfallUI.Instance.TalkWindow)`. `SetTargetNPC(...)` calls `TalkWindow.SetNPCPortrait` and `UpdateNameNPC` BEFORE the push.
- `TalkManager.Instance.StaticNPC` / `.MobileNPC` (properties around lines 414/424) give the current partner for sprite hiding.
- `Game/UserInterfaceWindows/DaggerfallTalkWindow.cs` (1617 lines): `: DaggerfallPopupWindow`. Protected fields: `mainPanel` (320x200, TALK01I0.IMG bg, centered), `panelPortrait` (added to `NativePanel` at (119,65) size 64x64), `panelNameNPC`/`labelNameNPC`, `listboxTopic`, `listboxConversation`, `textlabelPlayerSays`, buttons (`buttonTellMeAbout`, `buttonWhereIs`, `buttonCategory*`, `buttonOkay`, `buttonGoodbye`, `buttonLogbook`), tone checkboxes, scrollbars/arrows, `textureBackground`, `texturePortrait`. Protected virtual: `Setup`, `SetupButtons`, `SetupCheckboxes`, `UpdateCheckboxes`, `SetupScrollBars`, `SetupScrollButtons`. Public virtual: `SetNPCPortrait`, `UpdateNameNPC`, `UpdateListboxTopic`. Handlers like `ButtonTellMeAbout_OnMouseClick`, `ButtonGoodbye_OnMouseClick` exist in both vanilla and AD. `Setup()` is lazy (first show). Tone/category highlight and grayed-out states are rebuilt from pixel arrays sampled from `textureBackground` (the button captions are part of the baked background art), so removing the background leaves invisible buttons: a full redesign needs our own labelled buttons that call the existing handlers and mirror the state.
- `DaggerfallPopupWindow.Draw()` draws the previous window (HUD) first; world stays visible behind. `ScreenDimColor` is forced clear. Vanilla only blocks the world with the opaque mainPanel background.
- Pause: `UserInterfaceManager.AddWindow` -> `GameManager.PauseGame(true)` (`Time.timeScale = 0`, `InputManager.IsPaused = true`). Use `Time.unscaledDeltaTime` for all tweens. `PauseGame(true, hideHUD: true)` can hide the HUD.
- Camera: `StartGameBehaviour.cs:207` sets `camera.fieldOfView = DaggerfallUnity.Settings.FieldOfView` once at start; nothing re-sets it per frame, so a FOV tween on `GameManager.Instance.MainCamera` is safe. Store the original and restore.
- Sprite: static NPC = GameObject with `StaticNPC` + `DaggerfallBillboard` (`Internal/DaggerfallBillboard.cs`) + `MeshRenderer`; mobile NPC = `MobilePersonNPC` with `MobilePersonBillboard` child. Disable only `MeshRenderer`s (include children, shadows); never the GameObject or colliders. The billboard already skips rotation when the renderer is disabled.
- Window swap API (we are NOT using it): `UIWindowFactory.RegisterCustomUIWindow` in `Game/UserInterfaceWindows/UIWindowFactory.cs:120`.
- Quest-offer talk is a separate `UIWindowType.QuestOffer` window; leave vanilla for now.

## Advanced Dialogue (https://github.com/drcarademono/advanced-dialogue, v0.3.3, source read)
- Files: `ADDialogue.cs`, `ADTalkWindow.cs` (2872 lines), `ADSaveDataHandler.cs`. No Harmony. Registers the Talk window in `Init`, no off switch. Detects Climates & Calories mod.
- `ADTalkWindow : DaggerfallTalkWindow` overrides ~40 members; its `Setup` is a copy of vanilla's (same mainPanel, panelPortrait added to NativePanel at (119,65) 64x64, same fields, same background image and pixel-sampled highlights). Optional dependencies listed: "hidden map locations", "uncannyui" (uncannyui not inspected; likely a texture/style mod).
- Local copy of the compiled mod: `F:\Moddings\DFU\OblivionConversation\src\advanced dialogue.dfmod`.

## Modern Dialogue (reference only; compiled mod, no source, by John Doom, v0.2, built for DFU 0.13.4)
- `F:\Moddings\DFU\OblivionConversation\src\modern dialogue.dfmod`; DLL 17 KB. `ModernDialogueTalk : DaggerfallTalkWindow`, registered via `RegisterCustomUIWindow(Talk)`. Overrides Setup, SetupItems, AddPrevious, SetStartConversation, SetupButtons, SetupCheckboxes, SetupScrollBars, SetupScrollButtons, scroll helpers, SetTalkModeIndex, SetTalkCategory(Index), OnPush. Uses TALK01I0.IMG + INVE06/07I0.IMG pieces plus plain labels ("Tell me about...", "Where is...", "Locations", "People", "Things", button_goodbye); transparent layout over the world (user screenshot: tone checkboxes top-left, name plate top-right, topic list left, reply box bottom-left, Goodbye bottom-right). No portrait override, no zoom, conflicts with AD. Shows a full see-through redesign is small code.
- Tip: `pip install UnityPy dnfile`; UnityPy extracts the `.dll` TextAsset from a `.dfmod`, dnfile lists types/methods; no decompiler was available (no dotnet).

## DynamicPortraits (DP) integration (repo MasterRoshiHehe/DynamicPortraits, `DynamicPortraitsMain.cs`)
- Harmony (loaded by reflection in `HarmonyLoader`) postfixes `DaggerfallTalkWindow.SetNPCPortrait` (and `ADTalkWindow.SetNPCPortrait` if present) and `TalkManager.GetReactionToPlayer_0_1_2`. Works with our controller unchanged since we don't replace the window.
- Gotchas: (1) DP finds the portrait panel by heuristic (`FindPortraitPanel`: size 40-120 x 60-140, aspect 0.6-1.6, position score relative to root); a moved/resized portrait panel may fail it. Planned fix in DP: prefer a panel with a known Tag (e.g. `"DynamicPortraitTarget"`), fall back to the heuristic. (2) DP requires `UIManager.TopWindow == currentTalkWindow` and tears down otherwise. (3) `_Low` variants are chosen from camera pitch/NPC distance in `OnPortraitSet` (before the push), so start zoom/aim only after the push. (4) DP loops at 5 fps (FrameTime 0.2), reaction overlays `_Win`/`_Los` are child panels stretched to fill the portrait panel, so a bigger portrait panel just scales; DP uses unscaled time.
- File format notes in project memory `weeberfall-editor.md` (naming `{cif}_{id}{_Low}{_Ang|_Hap}{_Ovl}{_Win|_Los|_Grt}-{frame}.png`).

## Risks and fallbacks
1. Other talk-window replacers (Modern Dialogue-style): last loaded wins. Detect `DaggerfallUI.Instance.TalkWindow.GetType()`, log it, work with any `DaggerfallTalkWindow` subclass.
2. Reflection fragility / AD re-layout: startup validation; per-frame fix-up if positions get reset; fallback = zoom + hide + alpha-baked background only.
3. Sprite stuck hidden / FOV stuck zoomed after abnormal close (death, load, exception, quest popup): restore in OnPop equivalent, plus a watchdog in `Update` whenever `TopWindow` is no longer the talk window; null-check destroyed NPCs.
4. Input/pause: keep pause behaviour untouched; check mouse/keyboard/controller navigation of lists.
5. Layout at odd resolutions and UI scales; text fit.
6. Camera aim at NPC head via `PlayerMouseLook` while paused: unverified, skip in v1 (FOV only). Never move the player transform.
7. Unity 2019.4 / C# 7.3 limits; no new language features. Mod code compiles at load from `.cs` in the `.dfmod` (see `dfmod-build-tooling.md` in project memory and `tools/dfmod-pack/` for packing; user builds with Unity Mod Builder).

## Phased task list
1. Skeleton: `ConversationMode.dfmod.json`, `[Invoke(StateManager.StateTypes.Start, 0)] Init`, controller GameObject, settings (mode Cinematic/Compact/Vanilla, FOV factor, opacity), log of active Talk window type.
2. Controller: detect talk window becoming top / leaving; state machine with watchdog.
3. FOV tween on unscaled time (+ restore); test while paused.
4. Hide/restore NPC renderers (static + mobile + children) via `TalkManager.Instance.StaticNPC/MobileNPC`.
5. Cheap skin: after Setup, alpha-bake a copy of `textureBackground` into `mainPanel.BackgroundTexture`; verify with vanilla and AD. Ship this as the first playable.
6. Portrait: enlarge/reposition `panelPortrait`; add Tag to it; DP edit to prefer Tag.
7. Full redesign phase: hide baked chrome, own labelled buttons calling existing handlers (reflection with validation), mirror selected/grayed states, restyle lists and name plate, fades. Compact layout variant.
8. Compat testing: vanilla, AD, AD+DP, DP alone, controller, resolutions, death/load mid-talk, quest offers.
9. Package `.dfmod`; README.

## Open questions to settle in the prototype
- Does scaling/moving `mainPanel` also move its children in DFU's panel system?
- Does AD (or vanilla) reset widget positions after Setup (per-frame fix-up needed)?
- Can the camera be aimed at the NPC head cleanly while paused?
- What does `uncannyui` change? (not yet seen)
- Can a DFU mod compile-reference another mod's assembly (needed only for the optional own-window-on-top-of-AD route)?
- Is the FOV tween visible while `timeScale == 0`? (Expected yes.)

## Environment notes
- Cloud threads cannot run Unity; testing is by the user in game. The user's PC folders are reachable via device tools (F:\Moddings\DFU approved; request OblivionConversation read/write if needed). Engine clone: `add_repo` Interkarma/daggerfall-unity access read, then shallow clone.
- Code should live in a new repo or folder agreed with the user (not decided; ask). Branch rules per session instructions.

## Build log
### v0.1.0 prototype (2026-12-12), code in `Assets/Game/Mods/ConversationMode/` beside this file
- Done: controller (LateUpdate, enters when `TopWindow is DaggerfallTalkWindow`, stays while `UIManager.ContainsWindow(window)`, ends on any close), FOV tween (smoothstep, unscaled time, original FOV kept across quick re-talks), renderer hide via `TalkManager.CurrentNPCType` + `StaticNPC` / `MobileNPC.Asset` (re-asserted each frame, distance cap), HUD hide, see-through skin (alpha copy of mainPanel background + in-place alpha on the 12 per-window button textures, restorable), portrait panel tagged `DynamicPortraitTarget`, modsettings.json, README with test list.
- Finding: **Advanced Dialogue redeclares every protected field and its Setup calls `base.Setup()`**; its SetupButtons etc. are `new virtual`, not overrides. So an AD window holds TWO full UI layers: the vanilla one (base fields, drawn first) and AD's (derived fields, on top). Reflection must read the most-derived field (`TopField` helper), and the skin disables the base layer's top-level NativePanel widgets that no derived field references (setting HideShadowedLayer), or the vanilla layer shows through.
- DP's `FindPortraitPanel` picks AD's portrait in that case because the vanilla `panelPortrait` never gets a texture (AD overrides `SetNPCPortrait`).
- `PopulationManager` re-enables mobile renderers using `Time.deltaTime` ticks, so it is idle while paused; the per-frame re-hide covers the rest.
- Not compiled here (no .NET in the cloud container); first in-game build may need small fixes.
- 2026-12-14 in-game test by user (AD + a UI reskin mod): zoom works, NPC sprite hidden, window half see-through, no vanilla layer showing through, buttons/tones/scrolling work as usual. Phase 1 done. A minimap-like HUD square from another mod still shows bottom-right (not DFU's HUD).
### v0.2.0 (2026-12-14): Oblivion-style redesign (Window > Layout = Redesign, default)
- `ConversationLayout.cs`: reuses the window's own widgets (moved/resized, so all handlers/hotkeys stay vanilla or AD), mainPanel background = generated backdrop texture with 7 translucent boxes (4x res), 12 button textures alpha 0, TextLabels added as children of the original buttons, colours mirror `selectedTalkOption/Category/Tone` (read by reflection, most-derived field), tone marker = `panelTone` moved each frame. Portrait 88x88 at (116,14) (inside DP's heuristic range, tagged). Falls back to the classic skin if any of 29 fields is missing. Fully restorable.
- Mockup: `mockup-v0.2.png` (approximate font).
### v0.3.0 (2026-12-14): layout per user's own mockup
- User rejected the v0.2 boxed layout. Wanted: big portrait centred over the world, dialogue choices floating as text on both sides, no boxes. Now: topics list left (4,12,84x112), menu right (228,12, 9px rows), portrait 120x120 at (100,10) (max size DP's heuristic accepts; bigger needs DP to look up the `DynamicPortraitTarget` tag), question + replies as full-width subtitles at the bottom (y 137 / 148). Backdrop = soft black fades at the sides and bottom only (alpha = Opacity setting). Mockup: mockup-v0.3.png.
### v0.4.0 (2026-12-14): user feedback on v0.3 in game: "still a large black semi-transparent interface", portrait must be anchored to the bottom of the screen
- No backdrop/shading at all now (mainPanel background null + clear). DFU's "modern conversation style" olive bar behind replies is cleared each frame.
- Portrait: 156x156 standing on the bottom edge (82,44). The window's own portrait panel stays vanilla-sized and hidden (so DP's size heuristic still finds and animates it); a mirror Panel (first child of mainPanel, so text draws on top) copies its texture + DP overlay children every frame. No DP change needed.
- Name / question / reply as subtitles across the top (y 2 / 12 / 22-56); topics left (4,62), menu right (240,62). Reply scrollbar disabled (arrows + wheel).
- In-game screenshot also showed a compass bar (bottom centre) and minimap (bottom right) from other mods; DFU's own HUD is hidden.
### v0.4.1: the remaining dark filter was the "UI Backdrop" mod (themrleon/DFU-Mod-UIBackdrop): on every window change it inserts a full-screen Panel named "UIBackdropMod.BackdropPanel" into the top window's ParentPanel. Conversation Mode now disables it while talking and re-enables on close. User doesn't want mockup PNGs (wastes tokens); test in game instead.

## Agreed direction for v0.5+ (user, 2026-12-14)
- Oblivion layout: single topic list bottom-left (gold rail, parchment strip on hover), single click asks, newest answer as subtitle bottom-centre, name bottom-right, icon row under the list (Talk/Places/People/Things/Work + services), portrait big/bottom-anchored.
- Tone as an Oblivion-style persuasion wheel top-left (3 segments Polite/Normal/Blunt; centre number = NPC disposition, TalkManager private `reactionToPlayer`).
- Service icons shown dynamically: absorb the service popups (DaggerfallTavernWindow Room/Talk/Food; DaggerfallGuildServicePopupWindow Talk/Service/Quest; DaggerfallMerchantServicePopupWindow Talk/Sell/Repair/Banking; opened from PlayerActivate ~line 1568). Idea: when a popup becomes top, press its Talk button at once and show its other buttons as icons that run the popup's own handlers (close talk first, reopen after).
- Refused talk: TalkManager.TalkToNpc (private) shows MessageBox 7205 "no response" when reactionToPlayer < -20 or alreadyRejectedOnce, and never pushes the window. Plan: Harmony prefix to push the window anyway in a "refused" state: services still usable, any question answered with the refusal line in the subtitles.

## v0.5.0 (2026-12-14): Oblivion layout, step 1 of 4
- ConversationLayout.cs rewritten. The window's own buttons are parked at (-1000,-1000), still enabled so hotkeys work; our own text buttons call TriggerMouseClick on them (Talk = TellMeAbout; Places/People/Things = WhereIs + category; Work = WhereIs + Work + Okay).
- Topic list on the left (12,58,78,96) with a gold rail and up/down arrows on the rail. One-click ask: OnMouseClick sets pendingAsk, and the next Refresh calls UseSelectedItem. A double click runs SelectNone so the native double-click ask does nothing. Hovered rows get a parchment background via the reflected ListBox.highlightedIndex. Setting Window/OneClickAsk turns this off.
- The newest reply is shown as a centred subtitle above the bottom edge. The full reply list only shows in History mode (toggle top right). Copy to Logbook selects the last reply; right click copies everything (Reflect.Invoke ButtonLogbook_OnRightMouseClick).
- Tone: placeholder text buttons in the top left. Name: bottom right. Portrait mirror at (75,30,170,170).
- Next steps: 2 tone wheel + disposition, 3 service icons absorbing the tavern/guild/merchant popups, 4 Harmony prefix on TalkManager.TalkToNpc for refused NPCs.

## v0.6.0 (2026-12-14): service rows + refused NPCs (steps 3 and 4; step 2 tone wheel postponed by user)
- New ConversationServices.cs (ConversationModeMain is now partial).
- Services: when a tavern/guild/merchant/repair/coven popup is top and IsSetup, the controller reads its NPC field (merchantNPC/serviceNPC/witchNPC) and its buttons (roomButton, foodButton, joinButton, serviceButton + serviceLabel text, repairButton, sellButton, summonButton, questButton; only those with a Parent), then calls TalkManager.TalkToStaticNPC(npc). The popup stays under the talk window with NativePanel disabled.
- The layout shows the services as gold text rows at the bottom left (y 189), rebuilt whenever ServicesVersion changes. A click calls UseService, which shows the popup again, closes the talk window and runs TriggerMouseClick on the popup's own button. Goodbye/Esc closes the popup too. If a service leaves the popup on top (cancelled room, closed training), the conversation opens again.
- Refused NPCs: Harmony (StreamingAssets/Mods/0Harmony.dll, same loader as OrcNameBank) prefixes TalkManager.TalkToNpc with a copy that never shows the 7205 / rejection message box. The refusal record is the greeting rejection record, or 7206 for hard refusals (reaction < -20 or rejected before). GetAnswerText prefix: while Refused, every answer is that record again. Refused is reset in EndConversation.
- Settings: General/AbsorbServices, General/AlwaysTalk (restart needed; patches are applied in Init).

## v0.6.1 (2026-12-14): topic rows show the spoken line
- User request: the left list shows what the player will actually say, in the chosen tone, instead of "Any news?" plus a question line at the top.
- The window's listboxTopic is hidden and used only as the data source (SelectIndex + UseSelectedItem). Our own rows are wrapped Buttons in topicArea (12,46,96,134). Row text = TalkManager.GetQuestionText(listCurrentTopics[i], selectedTalkTone) for Item rows, and the list caption for groups and "previous list". Rows are rebuilt when the list reference, count or tone changes. Scrolling uses the mouse wheel and our own arrows on the rail.
- On ask, GetQuestionText is called again for the clicked item (restores TalkManager's subject state), then the window's currentQuestion is overwritten with the row's text, so the asked line matches the row (GetQuestionText picks a random variant). textlabelPlayerSays is hidden.
- DFU 1.1.1 has no GrammarManager (it's newer source), so no ProcessGrammar call.

## v0.6.2 (2026-12-14): edge anchoring + HUD mods hidden
- User: text sat inside the centred 320x200 area, leaving gaps on widescreen. Left items (tone, rail, arrows, topic rows, service rows) and right items (history/logbook/goodbye, tabs, name) are now registered with AnchorLeft/AnchorRight. Every Refresh they are pushed out by the letterbox width, (mainPanel.Rectangle.xMin or Screen.width - xMax) / mainPanel.LocalScale.x. Right-column labels and the name are right-aligned.
- User: minimap and compass HUD mods stayed visible. While talking (HideHUD on) every enabled root Canvas (UnityEngine.UIModule, found through reflection because the DLL isn't in the build refs) and every non-main camera with a partial viewport rect and no targetTexture is disabled. Rescanned every 0.25 s, restored in EndConversation. Mods that draw in OnGUI can't be hidden this way. Check the Player.log lines "Hid HUD canvas" / "Hid overlay camera".

## v0.6.3 (2026-12-14)
- History / Copy to Logbook / Goodbye moved (user request) to a row at the bottom left under the topic rows (y 182, left-anchored). The topic area and rail are shortened to a height of 120. Service rows are now at y 191. The right column keeps only the category tabs.

## v0.6.4 (2026-12-14)
- Portrait mirror now runs from the real top of the screen to the real bottom (vertical letterbox included), stays square and is centred: ApplyAnchors sets size = 200 + top + bottom margin.
- History / Copy to Logbook / Goodbye are a vertical column in the bottom-left corner (Goodbye at y 191) at x 8, left-anchored. Service rows stack upward above History, and the topic area, rail and down arrow shrink to fit (SetTopicBottom).
- HUD mods were still visible in v0.6.2. The user's Player.log had no "Hid ..." lines (their saved DebugLog is probably false, so Log() printed nothing). Mods in the load order: Simple Minimap, Dynamic HUD, WandererHud, HUD Text Wrap, Hotkey Bar, Shield Widget. Now, besides canvases and partial cameras, every enabled MonoBehaviour from a mod assembly that has an OnGUI method is disabled during talk, unless its name contains portrait/dialog/harmony/conversation/talk. Each hidden item is logged with Debug.Log unconditionally.

## v0.6.5 (2026-12-14): NPC "talking" hides the UI
- Whenever the subtitle text changes (greeting included), every mainPanel child except the portrait mirror, subtitle and panelNameNPC is disabled. Their enabled states are snapshotted and restored afterwards.
- The UI comes back after TalkingSeconds (setting, default 5) AND once DynamicPortraits is idle, i.e. DynamicPortraitsMain private overrideTimer <= 0 and audioSource not playing (found by type name, reflection). A mouse click or any key brings it back early; input in the first 2 frames is ignored because the click that asked the question is still "down" in that frame. History mode also cancels it.
- Settings: Window/TalkingHidesUI, Window/TalkingSeconds.

## v0.6.6 (2026-12-14)
- Bug: AD custom topics (Buy an ale, Any advice, Who are you) showed vanilla wording ("You must know something about Buy an ale"). AD words them in its own UpdateQuestion override (LocalizationKeys variants), not in TalkManager.GetQuestionText. Row text now comes from the window's own UpdateQuestion(i) (Reflect.Invoke, most-derived override) and then currentQuestion is read. TalkManager.GetQuestionText is only the fallback. The same call runs before an ask to restore TalkManager state.

## v0.6.7 (2026-12-14): Advanced Dialogue review (user request)
Checked against ADTalkWindow.cs (drcarademono/advanced-dialogue, main):
- OK: every field in our Required list exists in AD under the same name. Our tabs and tone/okay/logbook/goodbye presses go to AD's virtual handlers. AD's greeting comes from TalkManager.NPCGreetingText, which our TalkToNpc patch sets. AD's panelPortrait sits in NativePanel (not mainPanel); the mirror only reads its texture, so that's fine. AD's Update closes the window when talk is suppressed by a racial override; our patch passes those cases through to vanilla.
- Fixed: AD answers its own topics (Buy an ale, Any advice, Who are you, CSV dialogue items, News via GetNewsOrRumors) without TalkManager.GetAnswerText. Refused NPCs therefore still answered them, and Buy an ale could still take gold. RowClicked now writes the brush-off itself through SetQuestionAnswerPairInConversationListbox when Refused, and never calls UseSelectedItem.
- Fixed: after each ask the rows are rebuilt (AD flips isFirst*Request after the first answer and can add newly learned captions to the list). Scroll position is kept when the list object didn't change.

## v0.6.8 (2026-12-14)
- User: the subtitle shows only while the NPC is "talking" (the UI is hidden). When the UI comes back, the subtitle is hidden; History shows past lines. Only applies when TalkingHidesUI is on.

## v0.6.9 (2026-12-14): History view redesign
- User: the old History (the window's conversation listbox floating over the portrait) looked bad.
- listboxConversation is now always hidden; it stays the data source, so the logbook (copyIndexes, OnPop) and AD are unchanged. Our own historyArea (14,6,176,158, left-anchored) shows a script: "<NPC first name>: line" in white and "You: line" in gold (question = item.textColor == DaggerfallQuestionTextColor). Lines wrap, the view opens scrolled to the end, and the wheel or the rail arrows scroll it.
- Click a line to select it (parchment highlight); Copy to Logbook then copies that line, otherwise the newest. Lines already copied get a blue shadow (vanilla marks them with shadowColor blue).
- While History is open, the topics, tone and tabs hide, and the portrait slides 70 units right (MoveTowards, 400 units/s).

## v0.7.0 (2026-12-14): look aside with History
- User: when the portrait slides right for History, the view must turn too, so it reads as the player looking aside. The layout publishes LookShiftPixels = portraitShift * mainPanel.LocalScale.x. Every frame the controller runs ResetProjectionMatrix() (which picks up the zoomed FOV), then sets projectionMatrix.m02 -= 2*px/Screen.width. That pans the world exactly as far as the portrait moves. It is a lens shift, not a yaw, so PlayerMouseLook is never fought. It resets when the shift reaches 0, the conversation ends, or OnDestroy runs.
- OnConversationStart() resets History and the shift, because the talk window object is reused between conversations.

## v0.7.1 (2026-12-14): portrait lit like the NPC's spot
- New PortraitLighting.cs. The portrait mirror and its DP overlay layers are now LitPanel (a Panel subclass that draws Tex through DaggerfallUI.DrawTexture(rect, tex, StretchToFill, true, Tint)). Nothing else is tinted. The compile was checked against the 1.1.1 DLLs.
- Light estimate at the NPC sprite's bounds centre (taken in BeginConversation, before the renderers are hidden): RenderSettings.ambientLight * ambientIntensity + directional lights * 0.6 + point/spot lights with Unity legacy falloff 1/(1+25t^2) * (1-t^2)^2 (spot cone checked). Each channel is clamped to 0.12..1, then lerped from white by LightingStrength (default 0.85). Smoothed every frame (snap on the first frame), so torch flicker carries through. The light list is rescanned every second.
- Settings: Window/PortraitLighting, Window/LightingStrength. Untested in game; the brightness/falloff constants may need tuning.
- Build now compiles 4 files: ConversationMode.cs ConversationLayout.cs ConversationServices.cs PortraitLighting.cs.

## v0.7.2 (2026-12-14)
- User: hide the sprite only after the zoom-in finishes, then show the portrait. BeginConversation sets npcSwapPending. Tick calls HideNpc once fovT >= 1 (or immediately when zoom is off or the camera is missing). LitPanel.Alpha goes 0 -> 1 over 0.15 s after the swap, so the portrait fades in as the sprite disappears.

## v0.7.3 (2026-12-14)
- User: cross-fade the sprite and the portrait during the zoom. Daggerfall/Billboard is alpha-tested (alphatest:_Cutoff), so it cannot fade. For the fade (duration = ZoomTime, or 0.3 s without zoom) the NPC renderers get transparent copies of their materials: Shader.Find of Legacy Shaders/Transparent/Diffuse, then Transparent/Diffuse, then Sprites/Default (unlit fallback), with mainTexture, offset, scale and colour copied. Their colour alpha follows 1 - smoothstep and the portrait LitPanel.Alpha follows smoothstep. At the end the originals go back and HideNpc disables the renderers. The shader picked is logged with Debug.Log. If none is found, it falls back to a hard switch.

## v0.8.0 (2026-12-14) quest offers in the conversation
- New ConversationQuests.cs. Setting General > QuestsInConversation.
- A DaggerfallQuestOfferWindow pushed by a click on an NPC (no talk open) is intercepted: popped, `menu`=false, the conversation opens with LastNPCClicked, then the offer is re-pushed on top of the talk window.
- Any plain DaggerfallMessageBox on top of the conversation is absorbed (works for custom quests, it only reads the box): no buttons -> NPC line in subtitle/history; Yes/No -> popped, speech to subtitle (stays visible), paragraphs matching MetaPattern go to the right side, left rows become Accept / Decline. AnswerOffer re-pushes the box and TriggerMouseClick on Yes/No so the quest's own handler runs; the follow-up reply box is absorbed as an NPC line.
- Leaving mid-offer = Decline. Guild "get quest" via service rows not covered yet.

## v0.8.1 (2026-12-14) zoom to the editor's portrait spot
- New PortraitFocus.cs, setting Camera > PortraitFocus. Spec: portrait-focus.md (DFU-Weeberfall-Dev-Tool docs/portrait-focus.md).
- Records with a PortraitFocus key are read lazily on the first talk from StreamingAssets/FlatReplacements/*.json and from every enabled mod's */FlatReplacements/*.json (FullSerializer fsData, no NPCFR API). Log line "PortraitFocus: N NPC record(s)".
- Match for a StaticNPC: TextureArchive/Record (or Replace*) == Data.billboardArchive/RecordIndex and FlatPortrait == DynamicPortraits' private currentRecordId; either alone as fallback. Lower spot when DP isLowerMode.
- Framing: billboard bounds (w = sqrt(x²+z²), h = y), centre per spec, FOV = 2*atan(side/2/depth) (clamped 3..original), off-axis shift m02 += m00*tx, m12 += m11*ty blended with the zoom smoothstep (merged into UpdateLookShift). Mobile NPCs / no data -> old zoom.

## v0.8.2 (2026-12-14) quest offer intercept fix
- v0.8.0 never caught the offer: DaggerfallUI updates (and Setups) the pushed DaggerfallQuestOfferWindow before our Update, so the vanilla Yes/No box was already up. Now the offer is caught in IUserInterfaceManager.OnWindowChange (raised synchronously by PushWindow): pop it, menu=false, open the conversation on the next tick (TalkToStaticNPC outside the callback). Castle questors (never removed from the pool) re-offer -> the repeat runs vanilla.
- PortraitFocus confirmed loading in the user's log (2 records, 69 files).

## v0.8.3 (2026-12-14) stay in the conversation; clicked NPCs only
- Offer intercept requires the offer window's questorNPC.nameSeed == QuestMachine.LastNPCClicked nameSeed.
- Message boxes are only absorbed during an "offer flow" (the clicked NPC's offer window we re-pushed): Yes/No only if its OnButtonClick handler target is that offer window; plain boxes (fail/accept/refuse replies) only during the flow, which ends 30 frames after the last read box. All other quest popups stay vanilla.
- Staying in the dialog: offer window menu=false (no CloseWindow on reply close); and if IsLastNPCClickedAnActiveQuestor the offer is not re-pushed (its GetQuest would CloseWindow() the conversation).

## v0.8.4 (2026-12-14) offer flicker + late fade
- Flicker cause: DaggerfallUI only draws TopWindow; the re-pushed offer window and its Yes/No / reply boxes had no PreviousWindow, so for a frame the conversation vanished and the parchment box showed before our tick popped it. Now the offer window gets PreviousWindow = talk window, and during the offer flow every pushed plain DaggerfallMessageBox gets PreviousWindow = talk window and ParentPanel.Enabled = false (still read next tick, so NPCVO narration still sees it as top).
- User's offer window is QuestOfferLocationWindow (Quest Offer Locations mod, subclass of DaggerfallQuestOfferWindow); works.
- Sprite/portrait cross-fade now only in the last 20% of the zoom (min ~0.12 s), const SwapStart.

## v0.8.5 (2026-12-14) portrait light read from the rendered sprite (Visual Overhaul)
- Visual Overhaul (src/visualoverhaul.dfmod, VisualOverhaul.cs v0.7.1 inside) boosts point/fire light intensity x1.18-1.56 and range x1.22-1.46, darkens interior/dungeon ambient x0.72/0.55, gives point lights shadows (fullforwardshadows billboard shader variants) and adds HDR, Neutral tonemapping, colour grading, AO, bloom, vignette. Our light-sum estimate knew none of that (no occlusion, saturates at 1).
- Now: when the zoom reaches the cross-fade point, a coroutine waits for end of frame and reads the screen under the sprite quad (mesh verts -> screen, bilinear grid 32x64) and the sprite texture at the same UVs (Blit to RT, works for unreadable textures). Light = sum(screen)/sum(texture) per channel over opaque, non-black texels, clamp 0.05..1. PortraitLighting uses it (x clamp(estimate/estimateAtMeasure, 0.8..1.2) so torches still flicker); estimate stays as fallback. Log: "Portrait light read from the sprite".
- Transparent fade material is now applied only after the reading (it does not receive shadows, which made the sprite jump in brightness under VO). swapStage 0/1/2.

## v0.8.6 (2026-12-15) solid-edge portraits
- Settings Window > PortraitEdgeScan (toggle, on) and SolidEdgeFit (Keep square / Stretch to screen / Fill screen, default Fill).
- ConversationLayout.HasSolidEdges: Blit portrait texture to 64x64 RT, 2 outer columns per side, solid if >half opaque; cached per Texture; sticky per conversation (solidEdges, reset in OnConversationStart). Log "Portrait edge scan".
- Stretch: mirror = full screen width x height. Fill: square of screen width, overflow 1/4 top, 3/4 bottom. DP overlay layers follow mirror.Size.

## v0.8.7 (2026-12-15) portrait slides in/out
- Setting Window > SlidePortrait (on). ConversationLayout.SlideFraction (1 = just below screen) eased with the zoom progress (swapT); portrait opaque while sliding. Light is read on the first frame (portrait still off screen) instead of before the fade; swapStage 0 wait, 1 measuring, 2 read, 3 cross-fade (sprite fade still in the last 20%).
- Slide-out: EndConversation captures the mirror's screen Rect + textures (CapturePortrait) and ConversationModeMain.OnGUI draws them sliding down over the zoom-out time (GUI.depth 1, tinted).
- PortraitFocus keys unchanged; the app thread may extend where spots can be placed.

## v0.8.9 (2026-12-15) zoom matches Fill portraits; PortraitFocus SlideIn
- Fill screen portraits are a square of screen width: SetupFocus divides tan(fov/2) by the aspect and adds focusExtraM12 = (aspect-1)/2 (square centre sits below screen centre by (W-H)/4 px). Decided from the talk window's texturePortrait via ConversationLayout.HasSolidEdges. Stretch keeps height framing (spot matches vertically, is wider).
- Spec update: X/Y -2..3, Size up to 3 (no clamping in our parser; shift clamp ±2 tan). Missing Lower -> Upper. New PortraitFocus "SlideIn" bool parsed per record (records with only SlideIn are kept).
- Window > SlidePortrait is now Per NPC (editor) / Always / Never, default Per NPC.

## v0.9.0 (2026-12-15) per-portrait Angle: Skew / Level
- PortraitFocus part key "Angle": "None"|"Skew"|"Level" (editor omits None). FocusSpot.Angle 0/1/2.
- Skew: LitPanel.SkewMap (u,v -> GUI point) projects the world spot square (upright, camera-right like the billboard) with the live camera (incl. our projection shifts); LitPanel draws 48 horizontal strips with GUI.DrawTextureWithTexCoords, tinted. Fit modes are ignored for skewed portraits; slide offset applied; slide-out uses the plain rect.
- Level: camera posed only for rendering (Camera.onPreCull push / onPostRender pop): moves to the spot height and looks horizontally at it, blended by focusBlend. FOV from horizontal distance, no projection aim. MeasureLight pushes the same pose while reading.
- Parked (user): portrait as a lit quad in the 3D world (see memory conversation-mode.md).

## v0.9.1 (2026-12-15) in-game settings
- Settings already used LoadSettingsCallback (launcher + pause-menu Mod Settings both work, applied live; skins rebuilt next talk). Only AlwaysTalk needed a restart when switched on: Harmony patches now applied lazily from LoadSettings (guarded, once).

## v0.9.2 (2026-12-15) ShowPortrait setting
- Window > ShowPortrait (on). Off = LitPanel.ShowPortraits false: no portrait drawn (mirror + layers), no sprite fade/hide, no slide-out. For vanilla portraits; the mod is made for Weeberfall portraits.

## v0.9.3 (2026-12-15) portrait fade timing
- Portrait fades in over the whole zoom again (as v0.7.3); sliding portraits stay opaque; the sprite still fades only in the last 20%. Light reading moved to the first zoom frame for all modes (portrait alpha 0 then).

## v0.9.4 (2026-12-15) edge scan fix
- Failing case TFAC00I0.RCI_6916932_Low (no background, body cropped by the frame on both sides: 29/64 + 25/64, under the old >half rule). Now: Blit to 256x128, outermost column only, solid if one side > 1/5 of the height or both > 1/8. On the Weeberfall DE set: 203 of 899 portrait frames solid (was ~190 with a looser 2-column test).

## v0.9.5 (2026-12-15) per-part SlideIn + SlideDelay
- Spec (editor commit eaf9b65): SlideIn per part (Upper/Lower), top-level SlideIn = fallback; per-part SlideDelay seconds (0..60). The chosen part decides npcSlideIn/npcSlideDelay (read even when Camera>PortraitFocus zoom is off).
- Delay holds swapT (slide + the sprite fade at its end) until talkOpenedAt + delay; the camera zoom runs as normal.

## v0.9.6 (2026-12-15) Skew fills the screen height
- Skew from above/below left a gap under the portrait (projected square shorter than screen). SetupFocus now frames the projected top/bottom edge tangents of the spot square: FOV = 2 atan(extent/2), focusTy = midpoint. Options offered to user: this (chosen), partial skew, or stretching only vertically.

## v0.9.7 (2026-12-15) Anchor for solid-edge portraits; no History slide for them
- Reads part key "Anchor": "Left"|"Right" (proposed to the editor thread; adjust if their spec differs). Only for solid-edge portraits (and not Skew): screen-height square flush to that side, replaces Fill/Stretch/Keep. Zoom aims the spot at that square centre: focusExtraM02 = +/-(1 - 1/aspect) (left +, since ndc = m00*tx - m02).
- Solid-edge portraits no longer slide aside (and the view no longer pans) when History opens.

## v0.9.8 (2026-12-15) explicit Anchor always honoured
- Editor offers Anchor when an edge has >=2% opaque; the mod now pins any portrait with an explicit Anchor (layout + zoom) and keeps it still for History, regardless of its own edge scan (Skew still excluded).

## v0.9.9 (2026-12-15) tester fixes: row overlap, portrait centring
- Tester (friend, probably an SDF/replacement font) saw topic rows overlap: rendered text taller than TextHeight (rows*GlyphHeight). Rows now capped at 2 lines (cut at a word + "...", LimitLines), height = max(TextHeight, lines*glyph)*1.25+2, gap 4.
- Portrait centre now uses the real screen centre ((320+right-left)/2 panel units) instead of panel centre 160; the UI panel is not always centred on the screen.

## v0.10.0 (2026-12-15) retro mode + any font
- Tester setup: Retro Mode 640x400, aspect correction 4:3, Wilhelm Retro-Frame (Large HUD reformatted into the pillar bars), Font Collection Alagard (FONT0003-SDF.ttf, SDF rendering).
- Fonts: TextLabel re-wraps when its LocalScale/SDF state changes (after our rows were sized). LayoutRows now re-limits (2 lines) and re-measures whenever NumTextLines changes; history uses the same RowHeightFor (x1.25 for SDF glyphs drawn taller than GlyphHeight).
- Retro: camera renders to a 640x400 RT (cam.aspect 1.6) shown in DaggerfallUI.CustomScreenRect (pillarboxed, stretched to 4:3). New ConversationModeMain.ViewRect()/CameraAspect(). Portrait laid out in the view rect, world-square shape = view height * (viewAspect/camAspect); text anchors to view edges; look shift uses view width; Fill/Anchor maths use cam.aspect; Skew maps via WorldToViewportPoint into the view rect; light reading reads cam.targetTexture when set.

## v0.10.1 (2026-12-15) NoStreetPortraits
- Window > NoStreetPortraits (on): for TalkManager.NPCType.Mobile talks LitPanel.HideForThisTalk = true (LitPanel.Visible false): no portrait, sprite not faded/hidden, no slide-out.

## v0.10.2 (2026-12-15) light reading without UI, median
- Log showed wild readings (0.05 grey, bluish 0.21/0.34/0.40): since v0.9.3 the reading happens on the first talk frame, when the back buffer still holds the unskinned talk window/UI over the sprite. Now MeasureSprite renders the main camera once into a temporary RT (or reads the retro RT) so no UI is in it, and uses the per-channel MEDIAN of texel ratios instead of sum ratio.
- User: if lighting still does not match after this build, start a new branch for the in-world portrait (parked idea).

## v0.10.4 (2026-12-15)
- Fix: black screen behind the portrait in retro mode with aspect correction. HideHud disabled every enabled screen camera with a partial rect (meant for minimap overlays), which included DFU's RetroPresentation camera (pillarboxed rect) -> world not presented. Now skips cameras with RetroPresentation / ViewportChanger / under RetroRenderer or GameManager.

## In-world branch v0.11.0 (2026-12-15)
- Separate branch (PC: F:\Moddings\DFU\OblivionConversation\ConversationMode-InWorld\, build in Build\InWorld\). Stable line stays v0.10.4 in ConversationMode\ + Build\.
- New InWorldPortrait.cs: each LitPanel (base + DP overlays) submits its screen rect + texture on Repaint instead of drawing; in Camera.onPreCull (main camera, after the Level pose) a quad per layer is placed by casting the rect corners onto a plane facing -cam.forward (flattened, like DFU billboards) through the NPC, pulled in front of the nearest Physics.Raycast hit (16 probes) so floor/counters don't cut it. Material = clone of the NPC sprite's sharedMaterial (normal maps stripped), mesh normal = normalize(up + facing) exactly as DFU billboards, so Lambert lighting matches the sprite. Skew uses the spot square in world directly. Slide-out also goes through the quads. Alpha is a cutoff (>=0.5), so PortraitFade only toggles at half way.
- Setting Window > PortraitInWorld (default on; off = old IMGUI overlay + tint).

## In-world v0.11.1 (2026-12-15)
- User: lighting "way better", but one NPC had horizontal line artifacts and one portrait looked unlit. Cause (inferred): v0.11.0 pulled the plane toward the camera in front of raycast hits (floor near the player in a Level/Lower view -> quad lit by the player's light) and sat 0.01 from walls/sprites (z-fighting lines).
- Now: quad material = Legacy Shaders/Transparent/Diffuse (Lambert like Daggerfall/Billboard, real alpha), sprite's _Color copied, renderQueue 3100+layer; a CommandBuffer clears depth at CameraEvent.BeforeForwardAlpha on the main camera while a portrait is live, so nothing cuts or z-fights with it. No raycasts. Side effects: quad receives no shadows (transparent queue); other transparents drawn that frame ignore opaque depth.
- Fades back on by default; new sliders Window > SpriteFadeStart (0.8) and PortraitFadeStart (0.0), fraction of the zoom. Portrait fade now real alpha in world.

## In-world v0.11.2 (2026-12-15)
- Fix: SlideDelay looked ignored for Skew portraits in the in-world build: the skewed quad only dropped 1.2x spot size, so it sat visibly low during the delay and the rise looked early. Now it drops until its top is below the view's bottom edge (ray through the bottom centre onto the portrait plane). Delay timing itself was correct.

## v0.10.5 / in-world v0.11.3 (2026-12-15)
- Fix: Skew gave extreme results close up / looking far down or up. The square's up axis (focusUp, used by SkewPoint, SkewWorldPoint and the top/bottom framing) is now tilted toward the camera about the square's horizontal axis whenever the view meets the upright square more than 30 deg obliquely (MaxSkewDegrees). Logged as "skew view X deg, square tilted Y deg".

## In-world v0.11.4 (2026-12-15)
- User: light sources visible through walls during conversation (caused by v0.11.1's depth clear before the transparent pass).
- Now: quads on an unused, unnamed layer (highest free >= 8), removed from the main camera's cullingMask. A private "ConversationMode Portrait Camera" (depth main-1, Forward, clear to transparent, own RT sized like main's target, HDR if main) copies the main camera's transform + worldToCamera + projection (Level pose pushed on main during its pre-cull) and renders only that layer. CommandBuffer on main at AfterForwardAlpha blits the RT into CameraTarget with UI/Default (fade = material alpha), so it is before image effects / retro postprocess. No depth tricks; no shadows on the portrait. One frame of start-up delay. Lights with a cullingMask that excludes the layer would not light it (unverified whether any mod does that).

## v0.10.6 / in-world v0.11.5 (2026-12-15)
- In-world v0.11.4 showed no portraits at all (no errors in log). Suspected: CommandBuffer.Blit with UI/Default (vertex colour / blit setup). Composite is now a mesh quad at 2x near plane covering the view (corners from the posed main camera's inverse VP), UI/Default, queue 4000, white vertex colours with alpha = fade, layer = first layer the main camera renders.
- Step back (both builds): if the horizontal distance to the PortraitFocus spot is below max(0.9, side/2 / tan(0.8*originalFov/2)), the camera is moved back render-only (focusBack, blended by focusBlend, raycast-limited 0.3 before walls); the framing is computed from the stepped-back position; Level pose includes it; SkewPoint pushes the pose too.
- Exit hitch: HideOnGuiMods disables whole mod components (PhysicalItems, Worldwalking, Handheld Torches, Tome of Battle, minimap, ...); re-enabling all at once on exit hitched. Now restored 2 per frame (pendingHudRestore); OnDestroy restores all.

## In-world v0.11.6 (2026-12-15)
- Portraits still invisible in v0.11.5. Diagnostic build: logs 'InWorld diag:' lines (submit, main precull when live, portrait cam placement, RT readback of visible pixel count).

## In-world v0.11.7 (2026-12-15)
- Diag result: quads placed and portrait camera rendering every frame, but RT readback had 0 pixels with alpha > 0.1. Cause: alpha-blended surface shader (Legacy Transparent/Diffuse) doesn't write alpha into the RT, so the UI/Default composite was fully transparent. Portrait material is now a copy of the sprite's own material (Daggerfall/Billboard, alpha test -> alpha 1), normal/emission maps stripped. Fade stays on the composite alpha. Diag logs kept.

## In-world v0.11.8 (2026-12-15)
- v0.11.7 still empty RT (0 opaque px) with the Billboard material. Now the portrait camera is disabled and rendered by hand (Camera.Render) at the end of LateUpdate after UpdateLookShift; quads placed right before. Extra diag: coloured pixel count, quad isVisible/bounds/layer, cam mask/pos/clip, texture, cutoff.

## In-world v0.11.9 (2026-12-15)
- v0.11.8 diag: manual Render works, quad isVisible, RT has ~700k coloured px but 0 with alpha: Daggerfall/Billboard doesn't write alpha. Now two renders per frame: mask pass (Sprites/Default, colour black a=1: rgb 0, alpha = tex alpha, SolidColor clear) then lit pass (clearFlags Depth) that fills rgb. Quad mesh gets white vertex colours. Diag readback after both passes (4 reads).

## v0.10.7 / in-world v0.11.10 (2026-12-15)
- Refusing NPCs (AlwaysTalk brush-off) use DynamicPortraits' angry variant: Harmony postfix on DynamicPortraits.DynamicPortraitsMain.GetReputationMoodTag returns "_Ang" while ConversationModeMain.Refused (DP falls back to neutral if no _Ang files). Patched lazily from the TalkToNpc prefix (retries every 10 s until DP's type is found). Needs the AlwaysTalk Harmony patch active.

## In-world v0.11.11 (2026-12-15)
- User: portraits show (v0.11.9 two-pass works). Tiny stutter while zooming: diag RT readbacks (4x full 2560x1440 ReadPixels) disabled (DiagEnabled const false), and the sprite light reading (offscreen main-camera render + readback) is skipped when in-world portraits are active.

## v0.10.8 / in-world v0.11.12 (2026-12-15)
- User: skew close-up fix not good enough. Now Skew becomes Level when the horizontal distance from the camera to the spot centre is < 0.5 (SkewToLevelDistance), logged. Step-back and 30 deg tilt kept.

## v0.10.9 / in-world v0.11.13 (2026-12-15)
- Sliding (SlideIn) portraits: NPC sprite hidden in BeginConversation right after the light position is read (spriteHiddenEarly); no sprite fade and no sprite light reading for them (normal build keeps the estimate tint).

## In-world v0.11.14 (2026-12-15) -- in-world is now THE mod (user: stop building the old line; last old build v0.10.9)
- Skew -> Level when < 0.5 m OR the spot is > 30 deg above/below the eye (from the stepped-back position). Square tilt disabled (it stretched). Step-back is no longer limited by walls behind the player, so Level always gets the full distance (max(0.9, side/2/tan(0.8*fov/2))).

## In-world v0.11.15 (2026-12-15)
- Disposition under the NPC name (bottom right): 'Angry/Neutral/Happy (value)', coloured; value = DP's GetReputationMoodTag logic (TalkManager.reactionToPlayer, overridden by first faction in the chain with rep <= -10 or >= 40; Refused forces Angry). Name moved up to y 181 permanently; label at y 190, right-aligned via anchoredRight. Setting Window > ShowDisposition (default on).

## In-world v0.11.16 (2026-12-15)
- Refusal flavour lines: RefusalLines.txt (bundled TextAsset; loose override StreamingAssets/Mods/ConversationMode/RefusalLines.txt), 26 sections x 10 lines: Generic, Gender:Male/Female, Race: 8 DFU races + Orc (ggroup 24 Orsinium), Social: Commoners/Merchants/Scholars/Nobility/Underworld, Guild: Fighters/Mages/HolyOrder/Knightly/Thieves (ggroup 4 + Underworld)/DarkBrotherhood/Bards/Necromancers/Witches. Data from TalkManager.npcData (reflection) + NPC gender. Weighted pick guild 4, social 3, race 3, gender 2, generic 1, no immediate repeat. Used for the refusal greeting and every brush-off answer. Setting General > RefusalFlavour (default on).

## In-world v0.11.17 (2026-12-15)
- User: portrait slightly see-through in front of light sources and wall/roof seam lines. Inferred: depth-based effects (halos, VO AO/fog/edges) used the room's depth behind the UI/Default composite. Added a depth-writer quad (same mesh, Daggerfall/Billboard copy, _MainTex = portrait RT, queue 2450) so the silhouette is in the depth buffer / camera depth texture; enabled when composite alpha > 0.5.
- Orc refusal lines dormant (const OrcLines=false) until NPCFR supports orc names (user passed research to the NPCFR author).

## v0.11.18 (in-world line, 2026-12-15)
- Disposition moved to the top right: "Disposition" (header colour) with the number on the next line, no mood word, no colour. Name stays at y 181. Hidden in History mode.
- Refusal flavour now also when AlwaysTalk is off: TalkToNpc prefix replicates vanilla but the "no response" / rejection message box shows a RefusalLines line (FlavourActive = RefusalFlavour && Mode 0). Harmony patches load when AlwaysTalk OR RefusalFlavour.
- New prefix on TalkManager.ExpandRandomTextRecord(int recordIndex): dislike + "won't say" answers 7250-7253, 7304 become flavour lines.
- Pressing: per-NPC counter (key TalkManager.NameNPC, forgotten after 10 min real time). Each refusal Pick counts; 2nd..5th+ use [Press1..4:<section>] (3 lines each, 26 categories incl. dormant Orc), falling back to lower tiers.
- Portrait shadows (setting Window > PortraitShadows, default on): lit pass adds the main culling mask; nearby renderers (gathered once per conversation within 50 m) are switched to ShadowsOnly (casters) or forceRenderingOff for that render; projection far plane pulled to 40 m. Portrait quads receiveShadows = true. Reason: a camera only gets shadow casters from layers in its culling mask.
- QualitySettings.pixelLightCount raised to 8 during the lit pass (vertex lights smear on the big quad).

## v0.11.19
- Refusing NPCs: Harmony prefix on SetQuestionAnswerPairInConversationListbox of the open talk window type and its bases (patched lazily at TalkToNpc, covers ADTalkWindow override). Replaces AD custom topic answers and news with RefusalLines (press tiers). Skips answers equal to RefusalLines.LastLine (already picked by GetAnswerText).

## v0.11.20
- Lower refusals: ConversationLayout.PortraitIsLower = shown portrait texture name contains "_Low" (DP picks it after the window opens). Pick tries [Lower:<cat>] / [PressN:Lower:<cat>] first (5 base + 2 per tier, 26 categories), then the normal pools. The greeting is swapped once the portrait shows (Pick(tm, count:false), only if the last NPC line is still RefusalLines.LastLine).
- Slide-in NPCs: sprite restore deferred until the slide-out finishes (npcRestorePending; also on next BeginConversation or a deadline).

## v0.11.21
- Refusal greeting held (subtitle hidden) until DP has chosen the portrait (DynamicPortraitsMain.Instance: !hasPendingRequest && activeAnimation != null; max 1 s), then picked to match and shown the next frame.
- Lower openings: each [Lower:<cat>] got 6 more (excuse me / what are you doing / hands to yourself / meaning of this / portrait-lasts-longer / creep), 11 per category.
- Name moved to the top right (y 4), disposition to the bottom right (y 181/190).

## v0.11.22
- Mod factions (faction id or any parent): 1000 Archaeologists, 1300 Red Lantern -> [Guild:<key>] (weight 6) with Press, Lower and Press Lower sections (Red Lantern twice as many).
- Player-aware: [Player:Gender/Race/Class:<x>] and [Lower:Player:...] pools (weight 2 each, base + press tiers 1-2). Placeholders %race %class %man %lad %boy %sir %he %him %his replaced from PlayerEntity (RaceTemplate.Name, Career.Name). RefusalLines.LastLine holds the expanded line.

## v0.11.23
- Faction map (ConversationServices ModFactions): id -> section, nearest in the parent chain wins, weight 6. Vanilla: 510 Social:Merchants, 511 Guild:Bards, 512 Guild:RedLantern (shared with 1300), 513 Fey, 514 Children (NoLower: never Lower lines, and only its own pool when it has one), 515 Dancers, 845 Smiths, 846/851 Questers, 847 Healers, 848 Seneschal, 240/810/811/813 Temple Missionaries/Treasurers/Blessers/Healers, 852 Ruler, 242 Noble, 853 Knight -> [Faction:<x>] (10 base, 3 per press tier, 11 Lower, 2 per Lower press tier).

## v0.11.24
- Interior/exterior awareness: RefusalLines lines prefixed {in} / {out} are only used when PlayerEnterExit.IsPlayerInside is true / false (Load builds poolsIn/poolsOut). 61 lines tagged {in} (shop, hall, forge, altar, infirmary, "step outside"...), 14 {out} (street, forest, glade, broad daylight, trough...).

## v0.11.25
- Anchor "Top"/"Bottom" (also up/down) = PortraitAnchor 3/4: always the solid-edge fit (SolidEdgeFit, "keep square" counts as fill); fill puts the whole overflow at the other end (cut 0 / 1 instead of 0.25), PortraitFocus aims the spot with focusExtraM12 = +/-(aspect-1). Stretch has no vertical overflow, so no change there. Does not move aside for History.

## v0.12.0
- GreetingLines.txt (bundled, loose copy wins): [Greet:<Angry|Neutral|Happy>:<section>] and [Greet:<mood>:Lower:<section>], same sections as refusals (70 categories normal, 69 Lower; Children has no Lower), 2592 lines. Mood = ConversationModeMain.Disposition (same as DP). Used for non-quest greetings of willing NPCs in both talk paths (FlavourGreeting). Lower greeting: held until DP chose the portrait, then swapped invisibly (RefusalLines.LastGreeting / LastGreetingMood) like refusals.
- One global setting General > CustomLines (default on) replaces RefusalFlavour; covers greetings and refusals.
- Red Lantern / Prostitutes: lewd-themed Lower greetings and 6 more lewd Lower refusals.

## v0.12.1
- User saw only vanilla greetings: their Player.log showed "Refusal lines: 1936 in 471 sections" = the v0.11.2x build (game started before v0.12.0 landed). Load log now prints the mod version and greeting section count.

## v0.12.2
- Click Lower/Upper (setting NPC > ClickLower, default on): TalkToNpc prefix calls DecideClickLower: PlayerActivate-style ray (cursor / retro / crosshair) hits the billboard plane (through feet, facing the camera, flattened); u,v in billboard fractions (v 0 = top); inside the Lower square (half width Size*h/w/2, half height Size/2) = Lower else Upper. Only for static NPCs with a PortraitFocus record that has Lower; else null (DP pitch rule). Harmony postfix on DynamicPortraitsMain.CheckLowerModeConditions sets isLowerMode = ClickLower. Logs "Click on NPC at u v: Lower/Upper portrait".

## v0.12.3 (in-world, 2026-12-15)
- New per-part anchor "Dynamic" (NPCFR PortraitFocus Anchor, case-insensitive, = 5). Fill/fit only (keep square counts as fill; stretch has no overflow so no effect). The click point on the sprite (activation ray, PortraitFocus.ClickV, runtime only, nothing stored in JSON) is mapped into the shown part's square and centred vertically; clamped so the portrait edge stays flush with the screen: cut = clamp01((c*aspect-0.5)/(aspect-1)), ConversationLayout.AnchorCut.
- Slide-out: NPC sprite reappears at 70% of the slide-out (SpriteReturnAt), not after it ends.

## v0.12.4 (in-world, 2026-12-15)
- Dynamic anchor reworked (user: click position did nothing, lower portraits looked squished; reading of "all the way to the side"): Dynamic = always a screen-height square (EffectiveFit 0, whole portrait visible), moved SIDEWAYS so the clicked point inside the part's square sits at screen centre, clamped to [-(1-1/aspect), +(1-1/aspect)] NDC so the square edge stays flush. PortraitFocus.DynamicCentre -> ConversationLayout.DynamicX; zoom focusExtraM02 = -centre. Uses ClickU + ClickHW (billboard h/w) from DecideClickLower. Log: "Dynamic anchor: click u .. -> square centre ..", and PortraitFocus log now prints the anchor number.
- Player.log 2026-12-15: 423k NullReferenceExceptions from KillNPC.Start/Update (likely Killable NPCs mod) after the town load.

## v0.12.5 (in-world, 2026-12-15)
- Dynamic anchor, both axes (user: "dynamically show placement relative to both up down left right"). Portrait zoomed past fill: side = screen width x DynamicZoom (new setting Window > DynamicZoom, 1-3, default 1.5). Clicked point (cu,cv in the part's square) goes to the screen centre; left/top clamped to [screen - side, 0] so the portrait always covers the screen. PortraitFocus.DynamicPlace -> ConversationLayout.DynamicLeft/DynamicTop (screen fractions); zoom portraitScale = aspect*zoom, focusExtraM02 = -ndcX, focusExtraM12 = -ndcYUp. Log line "Dynamic anchor: click in square ...".

## v0.12.6 (in-world, 2026-12-15)
- User: Dynamic works; portrait must always be as zoomed out as possible without edges showing. DynamicZoom fixed at 1 (= Fill screen), setting removed. On a wide screen this leaves only vertical movement.

## Build location change (2026-12-15)
- User removed Build\InWorld. The in-world build now lives at Build\conversation mode.dfmod (v0.12.6 there). Source stays in ConversationMode-InWorld\. The old ConversationMode\ folder is the frozen v0.10.9 line.

## v0.12.7 (2026-12-15)
- User: invisible portraits again. Log: game ran v0.12.6 (correct build). The invisible ones were in an interior where the sprite material is another mod's Daggerfall/Dither/Billboard (exterior/other interior: plain Daggerfall/Billboard). Inferred: dither shader fades surfaces near the camera, the portrait quad is right in front of it. Portrait material copy now switches any *Dither* shader to Shader.Find("Daggerfall/Billboard"), logged. Same dither shader is a suspect for the semi-transparent town (buildings/flats/ground).

## v0.12.8 (2026-12-15)
- User: skewed portraits sometimes show their side edges. Skew framing now uses all four projected corners in camera tangent space and the rectangle inside the trapezoid (lower top corner, higher bottom corner, inner side corners). Solid-edge portraits (edge scan on texturePortrait) also cover the screen width: view shrunk to fit inside, overflow 1/4 top 3/4 bottom, x clamped. See-through portraits keep full inner height, x = spot centre clamped. 0.5% margin. Log "Skew framing: ...".

## v0.12.9 (2026-12-15)
- Per-part "Viewpoint": "Front" (default) | "Above" | "Below" | "Left" | "Right" (case-insensitive) in PortraitFocus. Non-Front forces the posed Level path (Skew ignored). Render-only pose (PushLevelPose -> ViewpointPosition, blended by focusBlend): Above = eye height (min spot + 0.35 side), pitch down; Below = spot - 0.25 side (min floor + 0.25, max spot - 0.05), tilt up; Left/Right = orbit the stepped-back eye around the spot by +90 / -90 deg (Left = player's left) at spot height. Framing depth = full 3D distance at the final pose. Anchors (incl. Dynamic) still add their projection offsets. Logged in the PortraitFocus line.

## v0.12.10 (2026-12-15)
- User: with Left/Right viewpoint, other flats stay turned to the old view. Cause: billboards face mainCamera.forward in their own Update (real camera), the pose is render-only. Now SetupFocus gathers Billboard/MobileUnit/MobilePersonAsset within 80 m (once per conversation, excluding the talk NPC) whenever the view is posed (Level or Viewpoint); PushLevelPose turns them like DFU does (LookAt pos - forward, FaceY keeps pitch) and PopLevelPose restores their rotations. Logged count.

## v0.12.11 (2026-12-15)
- User: menu visible for a frame on activation, then hidden for the zoom. Causes: (1) the greeting hold (waiting for DP portrait) disabled the subtitle but did not start the "talking" UI hide, so the menu showed until the greeting appeared; now StartTalking() runs while greetingHeld (TalkingHidesUI). (2) layout.Refresh() now also runs in the frame the redesign is applied, before the first draw.

## v0.12.12 (2026-12-15)
- New setting Window > NoExteriorPortraits (default off): no portrait for any NPC when the player is outdoors (PlayerEnterExit.IsPlayerInside false), via LitPanel.HideForThisTalk like NoStreetPortraits (sprite stays).

## v0.12.13 (2026-12-15)
- New setting Camera > NoPortraitZoom (0.2-1, default 0.8): FOV fraction for talks where LitPanel.Visible is false (street/exterior/portraits off); no portrait-spot framing for them.

## v0.12.14 (2026-12-15)
- modpresets.json bundled (DFU ModSettingsData loads the "modpresets.json" asset): preset "Weeberfall" = the user's settings of 2026-12-15 (NoStreetPortraits off, NoExteriorPortraits on, NoPortraitZoom 0.4, rest as defaults). Add new keys to it when settings are added.

## v0.12.15 (2026-12-15)
- Preset "No portraits" = Weeberfall with Window > ShowPortrait False.

## v0.12.16 (2026-12-15)
- Weeberfall preset is now the default: modsettings.json default values = preset values (11 changed: DebugLog off, ZoomTime 0.4, NoPortraitZoom 0.4, TalkingSeconds 3, LightingStrength 1, Opacity 0.6, BackdropDarkness 0.2, NoStreetPortraits off, NoExteriorPortraits on, SpriteFadeStart 1, PortraitFadeStart 0.5). Matching C# field defaults for the street/exterior/no-portrait-zoom fields.

## v0.13.0 (2026-12-15) -- click areas moved into Dynamic Portraits 1.2.0
- DP (repo MasterRoshiHehe/DynamicPortraits, main 5a086e7, PC F:\Moddings\DFU\DynamicPortraits): CheckLowerModeConditions calls UpdateClick(recordId): activation ray, NPC found by raycast (fallback TalkManager.StaticNPC), billboard u/v, own NPCFR PortraitFocus Lower-square loader (FullSerializer). Public statics: ClickApiVersion, ClickLowerEnabled, HasClick, ClickU, ClickV, ClickHW, ClickLower (bool?), HasLowerSquare, LowerX/Y/Size. Logs "[DynamicPortraits] Click on NPC ...".
- CM: removed DecideClickLower + the CheckLowerModeConditions Harmony postfix; SyncDpClickSetting (Tick when idle + TalkToNpc prefix) writes NPC > ClickLower into DP.ClickLowerEnabled; ReadDpClick in SetupFocus feeds the Dynamic anchor. Old DP (<1.2.0): warning logged, no click areas, Dynamic centres. ClickLower no longer forces the Harmony load.

## v0.13.1 + DP 1.2.0 fixes (2026-12-15)
- DP 1.2.0 must ship precompiled (DynamicPortraits.dll.bytes, Roslyn csc 7.3); DFU runtime compiler failed on its local function and DP did not load.
- User log: StreamingAssets/Mods/0Harmony.dll missing (a Daggerfall.Harmony provider mod is installed instead). DP and CM now look for HarmonyLib in loaded assemblies first, then the DLL, retrying every 3 s (DP from Update, CM from Tick) until patched; no double patching after a partial failure.
- DP keeps the activation click for the whole conversation (portrait set again later = reuse).

## v0.14.0 (2026-12-15) -- dialogue mood (needs Dynamic Portraits 1.3.0+)
- New DynamicMood.cs (static class DpMood, namespace ConversationMode): reflection into DynamicPortraits.DynamicPortraitsMain.SetMood(string,float) / PlayReaction(string); silent no-op without DP or with DP < 1.3.0. Logs "Dialogue mood: DP SetMood found/not found" once, then "Mood ..." / "Reaction ..." per call.
- Quest offer answered (ConversationQuests.AnswerOffer): Accept = Hap mood 6 s + Win reaction; Decline = Ang mood 6 s + Los reaction.
- Refusing NPC (TalkPatches.GetAnswerText_Prefix, Refused branch): Los reaction per brush-off (DP ignores repeats of the same reaction).
- New setting Mood > DialogueMood (default on), also in both presets in modpresets.json. DpMood.Enabled is read in LoadSettings.
- Build: precompiled DLL, Roslyn csc 7.3 (dotnet SDK 8.0.402 csc.dll, -langversion:7.3) against E:\SteamLibrary\...\DaggerfallUnity_Data\Managed\*.dll; all *.cs in ConversationMode-InWorld\ compiled (now 8 files incl. DynamicMood.cs). Only old warnings (CS0162 x2 InWorldPortrait, CS0414 ConversationLayout). Packed with DfmodPacker\dfmod_pack.py from a staged Assets\Game\Mods\ConversationMode\ folder.
- Companion: Dynamic Portraits 1.3.0 (repo branch claude/project-thread-gooazn) built the same way into DynamicPortraits\Build\dynamic portraits.dfmod.

## v0.15.0 (2026-12-15) -- Immersive mode
- New setting Immersive > ImmersiveMode (default off, False in both presets). For now it only hides NPC names: the name label (every labelNameNPC field, vanilla + AD's redeclared one) shows "Stranger" until the NPC tells its name.
- Learned = any answer passing SetQuestionAnswerPairInConversationListbox (QAPair_Prefix) that contains TalkManager.NameNPC (e.g. AD "Who are you?" -> "I am @Name@..."). Without AD there's no name topic, so names stay hidden unless some answer contains them.
- Known names persist per save game: ImmersiveNames implements IHasModSaveData (ImmersiveSaveData.KnownNames, keyed by the full name string), set in Init.
- Postfix on TalkManager.GetPCGreetingText swaps the NPC's name in the player's opening line for record 7221+tone (the generic address vanilla uses for disliked NPCs) while unknown.
- Harmony now also loads when only ImmersiveMode is on. New file ImmersiveNames.cs (9 .cs compiled with mcs; DP 1.3.0 mood code from the other thread kept as is).

## v0.16.0 (2026-12-15) -- Social core + "Eyes up here" (needs Dynamic Portraits 1.4.0)
- Settings: Immersive > ImmersiveMode is now the master switch (default off); under it HideNames (default on, the v0.15.0 name hiding) and EyesUpHere (default on). Presets: master False, both subs True.
- Social.cs: Social core = per-NPC SocialNpcRecord (key NameNPC|nameSeed, counters reset per in-game day, saved in ImmersiveSaveData.SocialNpcs), SocialContext (disposition = ConversationModeMain.Disposition, faction chain, social group), ISocialRule list with events TalkStart (first Tick of a talk), PortraitShown (swap finished), Answer (QAPair_Prefix, can change the answer), TalkEnd. New social features = new ISocialRule.
- EyesUpHere rule, only while DP shows Lower + LitPanel visible + not Refused + not Children (514):
  Subtlety S = 0.5 Stealth + 0.3 Agility + 0.2 Luck; Awareness A = 50 (+15 Nobility, +20 Underworld, +5 Scholars, -10 Commoners, +20 Thieves Guild 42 / Dark Brotherhood 108 in chain);
  catch = clamp(0.05 + (60-D)/100*0.6 + (A-S)/200, 2%, 90%); tolerance = clamp((D + (Personality-50)/2 + bonus)/100, 0, 95%), bonus 40 for Prostitutes 512 / Red Lantern 1300, else max(0.5*player rep) with TG/DB in chain;
  patience = max(1, 2 + D/20 + Personality/25), x3 for 512/1300. Unnoticed: Stealth tally +1. Tolerated: patience-1, 50% a [Tolerated] line; patience 0 -> [EyesUp], rep -2, Upper rest of the day ([Again] on later Lower talks that day). Not tolerated: [Busted], rep -1 (ChangeReputation on the NPC's faction).
  Checks at portrait shown and on every answer; the line is prefixed to the answer (or added as an NPC line at the opening).
- View move (TickEyesUp): fade portrait out 0.3 s, DP SetLower(false) + DP mood Ang 5 s, SetupFocus again for the Upper spot, pan camera/projection (fov, focusTx/Ty, extra M02/M12, back, centre, side) over 0.45 s, fade in 0.3 s, then DP Los reaction.
- EyesUpLines.txt bundled (sections + :RedLantern/:Sly/:Noble variants, loose override in StreamingAssets/Mods/ConversationMode/).
- DP 1.4.0 (repo branch claude/project-thread-ucztkf, commit fb8f3c0 on top of 1.3.0): static SetLower(bool) (holds until the window closes, drops a running reaction, RefreshVisuals), IsLower, LowerSwitchCount, LowerApiVersion.

## v0.16.1 (2026-12-15) -- full topic lines, font settings
- Tester (4:3 retro ratio): player lines were cut to 2 lines with "...". No more cutting: FitRow widens a row in 6-unit steps from the column width (96) up to RowMaxWidth 160 (toward the portrait) until it fits in 2 lines, then wraps onto more lines if needed. Topic area is RowMaxWidth wide; row buttons as wide as their label. LimitLines removed.
- New section Text: Font (Game default / FONT0000 Large / FONT0001 Title / FONT0002 Small / FONT0003 Standard, via DaggerfallUI.GetFont, so font mods replacing a slot show up there) applied to every label in the window; FontSize 0.6-1.6 multiplies the label's own TextScale for the reading text only (topic rows, subtitle, history, offer text) so the fixed-row menus can't overlap. Originals restored when the skin is removed. Both in presets (0 / 1).

## v0.16.2 (2026-12-15) -- Left/Right viewpoint angle
- NPCFR PortraitFocus part: new number "ViewAngle" (0-180, default 90 when missing, so old JSONs are unchanged) = how far the Left/Right viewpoint circles around the NPC. Direction still from "Viewpoint": "Left"/"Right". 0 = front, 180 = behind. Only used with Left/Right. Agreed with the editor thread (it writes ViewAngle next to Viewpoint).

## v0.16.3 (2026-12-16) -- fit setting "Dynamic"
- Window > SolidEdgeFit gets option 3 "Dynamic": Lower portraits (with a Lower spot, not Skew) use the Dynamic anchor (Fill, centred on the click) and then follow the mouse cursor (TickFollowCursor in PortraitFocus.cs: cursor position in the view rect maps to the portrait offset, clamped so no edge shows, smoothed 1-exp(-6dt), projection extra M02/M12 moved with it). Starts after the zoom-in ends; paused during an Eyes-up move. Upper portraits and EffectiveFit treat 3 as Fill. With Fill exactly only the overflow pans (vertical on widescreen).
- Correction (user: "lower portraits, not upper"): Dynamic moved out of SolidEdgeFit (back to 3 options, Upper and default) into a new Window > LowerFit for Lower portraits only: Same as above / Keep / Stretch / Fill / Dynamic. ConversationLayout.CurrentFit() picks LowerFit while LowerShown (set in SetupFocus from DP's isLowerMode, refined by the spot). Presets: LowerFit 0.

## v0.16.4 (2026-12-16) -- cursor-follow is a per-part Anchor, not a setting
- User: the feature is per Lower portrait in the editor, not a global setting. LowerFit setting removed (and from presets); SolidEdgeFit untouched (Keep/Stretch/Fill, the old v0.10 setting for every solid-edge portrait).
- PortraitFocus Anchor "DynamicFollow" (also accepts "Dynamic Follow"/"Follow"): parsed as Dynamic (5) + spot.Follow; SetupFocus sets followCursor from it; TickFollowCursor unchanged. The editor writes "Anchor": "DynamicFollow" on the part.

## v0.16.5 (2026-12-16) -- Eyes up here also with refusing NPCs
- User: "eyes up here isn't working". Log: the rule ran (DP SetLower found, opening check "unnoticed, catch 43%"), but the NPC was refusing and Social.Answer skipped every answer while Refused. Refusing NPCs now get the per-question checks too (low standing is the main case). OnAnswer logs why it skipped a check.

## v0.16.6 (2026-12-16) -- sprite in the Eyes-up gap
- User: Lower fades out, nothing, Upper fades in. Now the NPC's world sprite fills the gap: at the start of the move (if the sprite was hidden) RestoreNpc + StartSpriteFade (transparent material copies), sprite alpha = 1 - portrait alpha during fade-out, 1 during the pan, 1 - portrait alpha during fade-in; then EndSpriteFade + HideNpc. ResetEyesUp mid-move restores the sprite's own materials.

## v0.16.7 (2026-12-16) -- Eyes up: Lower stays in the world while the camera pans
- InWorldPortrait.FreezeWorld: Apply() reuses each slot's last world corners (Slot.frozenVerts/frozenNormal) while on.
- New move: SetupFocus with forceUpperSpot (Upper framing while DP still shows Lower) -> pan 0.5 s with the Lower quads frozen, sprite fades in over the first 0.15 s behind them -> Lower fades out 0.1 s -> unfreeze, DP SetLower(false) + mood Ang, hold 0.06 s -> Upper fades in 0.15 s (was 0.3) while the sprite fades out -> HideNpc, Los reaction.

## v0.16.8 (2026-12-16) -- unaware NPCs while Eyes up here is on
- User agreed: with Immersive > ImmersiveMode + EyesUpHere on, RefusalLines.PickCore never uses [Lower:...] pools (greetings and refusal brush-offs), so the NPC starts out unaware; awareness only comes from EyesUpLines (Tolerated/Busted/EyesUp/Again). With Eyes up here off, the Lower lines work as before.

## v0.17.0 (2026-12-16) -- Consequences, step 1 (hits + walk-out)
- Spec: /mnt/project-files/research/social-minigame-ideas.md F/G/I. Strike = busts today (SocialNpcRecord.Busted; "eyes up here" counts too). EyesUpHere.Retaliate: strike 1 = line + hit chance by Retaliation.Temper (0.15 + (30-D)/150, +0.15 punchers, +0.1 Underworld/Nobility, -0.05 Merchants, -0.1 Scholars, -0.05 Red Lantern, -(Personality-50)/250, clamp 3-70%); strike 2 = hit; strike 3+ = walk-out (line, window closes after 2.2 s, SocialNpcRecord.WalkedOut -> TalkToNpc_Prefix treats the NPC as refusing until the next in-game day).
- Hits (Retaliation.Hit): punch for FightersGuild/KnightlyOrder/DarkBrotherHood/Orsinium guild groups, KnightlyGuard faction type, Underworld (not 512/1300); else slap. HitStyle setting overrides. Never: Children 514, Temple/God faction types, HolyOrder; quest NPCs (QuestMachine.IsLastNPCClickedAnActiveQuestor) get no hit and no walk-out. Dodge = clamp(0.05 + (Agi-50)/200 + (Luck-50)/400, 2-40%). Damage slap 2-6% / punch 5-12% max HP (x0.5 for 512/1300), PlayerEntity.DecreaseHealth, capped at HP-1, none below 25% HP, 10 s cooldown; punch 30% DecreaseFatigue(2-5, multiplier). Sounds: swing + Hit1-5 via DaggerfallUI.PlayOneShot. DP mood Ang 5 s.
- "Port" of red flash / camera shake: DFU itself has neither. Hits go through DecreaseHealth so health-watching feedback mods react; HitFeedbackScan logs once (Player.log "Hit feedback scan: ...") every loaded mod type named *Shake*/*Flash*/*Feedback*/*Hurt*/*DamageEffect*/*HitEffect*/*Vignette* with its methods, and calls static/Instance methods named Shake/Flash/... with no or float args. User's load order has "Better Ambience" (logs "Initializing Camera Shake Mod") and "DynamicCombatFeedback": wire them exactly from that log.
- Settings Immersive > Retaliation, WalkOut (default on, False in presets), HitStyle (Auto/Slap only/Punch only). EyesUpLines.txt: [Slap] [Punch] [Dodged] [WalkOut] (+ variants).
- Step 2 (pickpocket with NPC inventory, fines) waits on the user: vanilla static NPCs have no inventory and can't be pickpocketed (Steal mode just talks); mobile NPCs give random gold. Needs to hook whichever mod they use (Skulduggery, Kleptomania, Lootable Villagers are installed).

## v0.18.0 (2026-12-16) -- Consequences, full system (replaces the v0.17.0 ladder)
- User: v0.17.0 was too simple ("second bust = guaranteed hit"), and static NPCs can't walk. New file Retaliation.cs; old Retaliation class removed from Social.cs. Spec: research/social-minigame-ideas.md F/G/H/I/J.
- RetaliationTable.txt (bundled, loose override StreamingAssets/Mods/ConversationMode/RetaliationTable.txt): layered profiles [Default] < [Social:x] < [Type:x] < [Guild:x] < [Deity:x] (or [Temple:AlwaysThrowOut]) < [Faction:id] (chain, own faction last). Keys Ruthless 0-3, Temper, Tolerance, Dismiss, Hit Slap/Punch/None, Actions (first = first-offence reaction), Spells, Fee, Deadly.
- Every bust: anger = 0.10 + (30-D)/150 + profile Temper + per-NPC seed (+-0.12, FNV of NPC key) + 0.12 per earlier bust today + witnesses within 8 m (0.04 each, max 3) + tavern at night 0.08 + outlaw (guards, legal rep < -10) 0.08 - (Pers-50)/250 - (Etiquette or Streetwise-30)/400 - guild member (0.05+0.01 rank) - level fear for ruthless-0 NPCs; clamp 2-90%. Logged in full ("Consequences: strike N, profile [...] ...").
- Busts <= Tolerance: words only. Later: roll < anger -> Choose action within effective ruthlessness (profile +1 for members rank >= 5, capped by MaxRuthlessness): Hit 0, Fee 0, Curse 0, Fine 1 (gold + legal rep -1), ThrowOut 1, Spell 2 (Shock/Burn/Frost = 5-10% direct damage, else effect key via PlayerEffectManager.CreateSpellBundle + AssignBundle bypassing saves), Drain 3 (Drain-<random stat> 1-3), Warning 3 (Brotherhood: Warning, FinalWarning, then throat cut 60-90% current HP; lethal only with DeadlyRetaliation; dodge by Agi/Luck/Stealth; needs Deadly=Yes and disposition < 20).
- Bust >= Dismiss: chance anger+0.25 of an action first, then the NPC ends the conversation (no walking: window closes after 2.4 s, refuses until tomorrow via SocialNpcRecord.WalkedOut). With ThrowOut (not houses/ships): TransitionExterior(true) 0.4 s after the window closed (TickEject, runs every Tick).
- Temples: per deity profiles (never hurt you): Akatosh throw out fast, Arkay fatigue curse, Dibella very tolerant + fee, Julianos Drain-Intelligence 1, Kynareth/Mara throw out (Mara very tolerant), Stendarr fine, Zenithar fee/fine. Setting TempleBehaviour Per deity / Always thrown out.
- Settings Immersive: Retaliation, Dismiss (was WalkOut), HitStyle, MaxRuthlessness (default 2), DeadlyRetaliation (off), TempleBehaviour. Presets: Retaliation False, Dismiss False, MaxRuthlessness 2, Deadly False, Temple 0.
- Lines (EyesUpLines.txt): [Dismiss] [ThrowOut] [Fee] [Fine] [Curse] [Spell] [Drain] [Warning] [FinalWarning] [ThroatCut] [ThroatDodged]; variants :<Deity> then :Temple then :RedLantern/:Sly/:Noble. [WalkOut] still used if [Dismiss] is missing.
- Pickpocket step PINNED by user (2026-12-16).
- Build: 11 .cs files now (+ Retaliation.cs); dfmod has 8 assets (+ RetaliationTable.txt).

## v0.18.1 (2026-12-16)
- Eyes-up move faster to the Upper portrait: EyesPan 0.35, SpriteIn 0.1, LowerOut 0.06, Hold 0.02, FadeIn 0.08 (Upper fully in ~0.5 s instead of ~0.8 s).
- Button click: ConversationLayout.UiClick() plays SoundClips.ButtonClick (the game's click) on CM's own topic rows, offer buttons, scroll arrows, own buttons and history lines; 0.08 s debounce against double clicks from vanilla/AD handlers.
- Slap sound: user's SlapLQ.mp3 -> SlapLQ.wav (16-bit 48 kHz mono, bundled; AudioClip "SlapLQ" via mod.GetAsset). Played for slaps instead of Hit1-5 (punches keep the game's hit sounds). Log: "Slap sound loaded/missing".

## v0.19.0 (2026-12-16) -- categories as a left menu
- Setting Window > CategoriesLeft (default ON, presets True). On: the right-hand tabs are hidden; the left list first shows Talk / Places / People / Things / Work (catTalk..catWork, same presses as the tabs). Clicking Talk/Places/People/Things enters its topic list (leftTopics=true) with a "< <Category>" header button at TopicsRect.y; the topic list, rail and up arrow start LeftHeaderH (12) lower (TopY). Work asks straight away and stays in the category list. Each conversation starts at the category list. ApplyLeftMenu() runs at the end of Refresh and overrides topicArea/rail/arrow visibility. Off = old right tabs, layout unchanged.

## v0.19.1 (2026-12-16)
- Line variants also by guild group (FactionFile.GuildGroups names, e.g. [Slap:MagesGuild]); order deity > Temple > guild group > RedLantern/Sly/Noble (70%) > plain.
- EyesUpLines.txt batch 1 from the dialogue-writer thread (mods/ConversationMode/dialogue/, +116 lines, deity and guild variants).

## v0.19.2 (2026-12-16) -- portrait check (tester bug reports)
- Reports: Morgte Erarsen vanished in conversation (sprite hidden, nothing drawn); Vannyssa Greensly showed another (realistic, vanilla-looking) face, hugely zoomed; Ellina Alarsen in Lower gave a huge close-up of the Upper picture (no _Low portrait). Tester's Player.log not available; user's own log has none of these NPCs.
- PortraitCheck.cs (new, 12th .cs file): CheckPortrait(window) right after HideForThisTalk in BeginConversation. Reads the window's panelPortrait texture: null or <1% opaque (32x32 readback) -> HideForThisTalk (sprite stays, plain NoPortraitZoom); NPC has an NPCFR portrait spot but texture name has no '_' (vanilla face, not DP/replacement) -> same; DP Lower but name lacks "_Low" -> forceUpperSpot + DP SetLower(false). Log line "Portrait check: '<name>' WxH, N% opaque, NPCFR spot, DP lower -> verdict".

## v0.19.3 (2026-12-16)
- Line variants generalised (EyesUpHere.Variants/PickLine, reusable for SocialLines): always <Deity>, Temple, <GuildGroup>; 70%: RedLantern|Sly|Noble, Social:<SocialGroup>, Race:<NPC race>, Gender:<NPC gender>, Rep:Low(<=-10)|Neutral|High(>=40), PlayerRace:<race>, Player:<gender>, PlayerClass:<class no spaces>. SocialContext.Gender added. SocialLines.txt (source only, not bundled) = batch 2 + batch 3 merged.

## v0.19.4 (2026-12-16)
- Eyes up here: Upper portrait appears instantly after the switch (EyesFadeIn 0; sprite also drops at once).

## v0.19.5 (2026-12-16)
- Line files replaced by the dialogue thread's cleaned versions (no situation-specific props/activities, user rule): GreetingLines (-81), RefusalLines (-130), EyesUpLines reworded. SocialLines.txt (source only) = cleaned batches 2+3 + batch 4. Empty sections are fine (loaders skip pools with 0 lines). DLL unchanged since v0.19.4 apart from nothing (version string only in dfmod.json; dll still says what mod.ModInfo reports).

## v0.19.6 (2026-12-16) -- Upper already in place when busted
- User: the Upper portrait must be in its place (just in front of the sprite) as soon as busted kicks in. InWorldPortrait.PinLive() copies the live Lower quads as pinned slots (frozen world corners, order 100+, drawn over the live ones); DP SetLower(false) at the FIRST frame; live quads then show Upper. For skew Upper spots (world quads) SkewWorld is set to UpperWorldPoint (target centre/side/right/up, not the lerped framing), so the Upper sits at its final world place during the pan; non-skew Upper spots are screen-placed, so InWorldPortrait.SuppressLive hides live quads until arrival. On arrival: ClearPinned, SkewWorld back to SkewWorldPoint, Los reaction. Portrait quads render in their own camera and are composited over the world, so the sprite never covers them. FreezeWorld no longer used by eyes-up (kept in code).
- Same build: dev rule (user 2026-12-16) = every new feature ON by default and ON in both presets. ImmersiveMode default true, presets now ImmersiveMode/Retaliation/Dismiss True, MaxRuthlessness 3 (default too). DeadlyRetaliation stays off (can kill the character). Settings Version not bumped (would reset all of the user's settings); saved local values still win, so apply a preset to pick up the new defaults.

## v0.19.7 (2026-12-16) -- menu flicker after the greeting
- UpdateTalking: when talking ends, StopTalking restored a snapshot taken when talking began (often before that frame's layout ran, e.g. right tabs + left categories both enabled), so stale visibility showed for a frame. Now SyncRows/UpdateHistory/ApplyLeftMenu run right after StopTalking. Plus TalkGrace 0.15 s after the line's time, so a line that follows at once (greeting swap, social line) keeps the menu hidden instead of flashing it.

## v0.19.8 (2026-12-16) -- hit recoil
- Slap/punch (and spell/throat-cut hits via HitFeedback) kick the view to a random side: render-only rotation added in PushLevelPose (wrapper around PushLevelPoseCore; poses the camera itself when no Level pose is active). Slap yaw 6-10 deg + roll 2-4, punch 9-14 + roll 3-6 + small pitch; 0.05 s out, 0.35 s eased back. Player aim unchanged.

## v0.19.9 (2026-12-16)
- Lower portraits often not showing: regression from v0.19.2. At BeginConversation DP had not yet swapped in the _Low texture (Player.log: 6916903 "Lower asked but no _Low" although 6916903_Low exists), and CheckPortrait forced Upper + DP SetLower(false). Now it waits (TickLowerCheck, up to 0.75 s) and only falls back to Upper (re-running SetupFocus) if no _Low texture arrives.
- New setting Camera > SkewPortraits (default on = old behaviour; presets True): off shows Skew spots as Level (no perspective warp). User is reconsidering skew.

## v0.19.10 (2026-12-16)
- User's log was still v0.19.8 (shows "Portrait switched to Upper by API" right after the wrong check). Made the whole portrait check deferred: PortraitProblem() (0 ok, 1 none/blank, 2 vanilla face on replaced NPC, 3 Lower without _Low) is evaluated at open and every frame after (TickLowerCheck) until ok; only if still wrong after 0.75 s does it act (3 -> Upper framing + DP SetLower(false); 1/2 -> HideForThisTalk, RestoreNpc, plain NoPortraitZoom). Nothing is decided from the first frame any more.
- Still by design: after "eyes up here" (patience gone) that NPC stays Upper for the rest of the in-game day; clicks outside the editor's Lower square give Upper.

## v0.19.11 (2026-12-16)
- *Actions* in NPC lines are split out of the subtitle (SplitActions, regex \*...\*) and shown on their own line right above the speech in ColAction (light blue), or alone in the subtitle spot when the line is only an action. History keeps the raw line.
- Window > TalkingSeconds replaced by TalkingTime (Short/Medium/Long/Until clicked, default Medium; presets "1"): seconds = base + characters/speed (Short 1.0+c/25 [1.5-12], Medium 1.5+c/17 [2-20], Long 2.5+c/12 [3-30]); Until clicked = only input ends it. DP reactions/voice still extend it.

## v0.20.0 (2026-12-16) Typed speech
- TypedSpeech.cs: SpeechVoice (per-NPC voice from FNV hash of Social.NpcKey: Cps 20-42 (bell-curved), phrase length, phrase/comma/sentence/ellipsis pauses, hesitancy, drawl, rush, jitter) builds a per-glyph reveal schedule (line seed = npc seed ^ hash(text), so a line replays identically). TypedLabel : TextLabel lays out the full text and draws only the first N glyphs (reflection on private TextLabel.glyphLayout), so wrap/centring never jump.
- Subtitle is a TypedLabel; *action* line shows at once, speech starts 0.35 s later. Click while typing = show rest; next click/timeout closes. Talk time = max(reading time, typing + hold) where hold Short 0.9 / Medium 1.5 / Long 2.5 s.
- Settings Text > TypedSpeech (on), TypingSpeed 0.5-2.5 (1); both presets updated. Social.NpcKey made public.

## v0.20.1 (2026-12-16)
- Rebundled EyesUpLines (no *stage directions*, spoken sounds instead, user rule via dialogue thread). SocialLines.txt = cleaned + batch 3 (source only). The *action* splitter stays for any old/loose lines.
- Talking speed spread widened: Cps 15-50 from the NPC seed (avg of 2 uniforms).

## v0.20.2 (2026-12-16)
- Window > Layout setting removed (user: vanilla window never supported); layoutMode fixed 0.
- Consequences checked in user log: system works (slaps, dodges, fee 24 gold, strike-3 dismissal seen), but user only met Bards (ruthless 0) and Red Lantern (ruthless 0) NPCs, whose profiles only allow Hit/Fee/Dismiss. Fix: if the chosen action cannot happen (10 s global hit cooldown etc.) Choose() is retried with the tried ones skipped (up to 4).

## v0.20.3 (2026-12-16)
- Dismissal (user): window closes once the last line has finished typing/reading (TickWalkOut waits for layout.IsTalking, max 30 s). NPC no longer refuses all day; SocialNpcRecord.Dismissed (daily) = grudge: anger +0.20 each, ruthless +1, tolerance 0, dismiss 1 (next bust ends it again). WalkedOutToday no longer used for refusals.

## v0.20.4 (2026-12-16)
- ThrowsOut by building (user: more common outside temples): public buildings 85% (profile has ThrowOut or ruthless>=1) else 65%; temples 30%/15% unless TempleBehaviour = Always thrown out; +25% with a grudge; houses/ships never. No ruthless requirement any more. Logged as "throw-out chance".

## v0.20.5 (2026-12-16)
- Silent treatment (Immersive > SilentTreatment, on, both presets): on an angry roll (not on dismissal) 30% (ruthless 0) / 15% chance the NPC answers "..." to everything for the rest of the conversation (SocialContext.Silent, checked first in Social.Answer). Disposition drop + DP Ang mood.

## v0.20.6 (2026-12-16)
- Greetings sooner: with Eyes up here on (no [Lower:] lines) the greeting is never held for DP. Otherwise hold max 0.6 s (was 1.0) and a loaded DP texture (name has _) with no pending request counts as chosen.

## v0.20.7 (2026-12-16)
- Busted black flicker: during the Lower->Upper switch InWorldPortrait.Submit drops frames that are not a proper Upper picture (_Low, no "_" = vanilla/empty, <=8 px) until ExpectUpperUntil (pan + 1 s); the pinned Lower stays until UpperReady (max pan + 0.6 s). Logs "held back a non-Upper frame" once (confirms the cause).

## v0.20.8 (2026-12-16)
- Ejector (Social.cs): an NPC line that orders the player out ({eject} tag in any line file, or recognised wording: sentence-start "Out!", get out/lost, out of here/my sight, show you the door, throw/drag/escort ... out, bouncer, remove you/this, leave now; threats like "one more word and..." excluded) throws the player out after it is read, inside buildings (not ships/dungeons). Counts as a dismissal (grudge). Hook: ConversationLayout.UpdateSubtitle on each new NPC line. 80 current lines match. Tag {eject} is stripped in PlayerTokens; {eject}{in}/{eject}{out} prefixes handled.

## v0.20.9 (2026-12-16)
- Bundled writing thread {eject} pass: RefusalLines (147 tagged), EyesUpLines (14 ThrowOut tagged, Dismiss/WalkOut reworded), GreetingLines (refilled 2592-line version), SocialLines (source only).

## v0.20.10 (2026-12-16)
- PortraitTags (editor, spec portrait-focus.md): per Lower expression Show[] + Clothing. CM parses them (also tag-only records), LowerTagVariants() gives "Cloth:<Clothed|Bare|Covering>", "Look:<Breasts|Butt|Crotch|Multi>" for the Lower texture on screen (mood from _Hap/_Ang), cached for the conversation. Inserted right after deity/guild in Social.Variants (70% each). Bundled EyesUpLines with 77 tag sections.

## v0.20.11 (2026-12-16)
- User: after being thrown out (v0.20.8 eject), every portrait was invisible. Log showed no error (portrait checks ok, material copied). Cause not proven. Fixes: InWorldPortrait.HardReset() on every PlayerEnterExit transition (destroys cam/RT/composite/depth/slots, re-picks layer); TickEject waits for the slide-out (max 2 s) before TransitionExterior. Diagnostic: "Portrait state:" line 1 s after each portrait shows (cam extra components, rt, composite, slots live/drawn, frames since render, panel alpha).

## v0.20.12 (2026-12-16)
- Black box when busted (still after v0.20.7): busted sets DP mood Ang (slap/eyes up) -> DP shows frames it has created but not filled = opaque black square. Submit now skips such frames (LooksUnloaded: 6 sampled pixels all opaque black; textures that pass are cached) and keeps the slot previous texture. Logs "skipped an unloaded (black) frame" once. v0.20.11 log: portraits fine after throw-out (resets logged).

## v0.20.13 (2026-12-16)
- Throw-out plays SoundClips.NormalDoorClose (2D via DaggerfallUI.PlayOneShot) right after TransitionExterior.

## v0.21.0 (2026-12-16) Expanded Talk v1 (untested in game)
- AboutTalk.cs + AboutLines.txt (writer's file, bundled). Five rows appended to the Talk (TellMeAbout) list: Who (skipped when a topic row contains "who are you"/"your name", i.e. Advanced Dialogue's), Role, Guild, Race, Opinion of the player's race. Question text per tone from [About:Question:<Row>:<Tone>].
- Answers seeded by NPC key + building key + question: same NPC, same answer. Disposition < 0: sensitive rows (Guild/Race/Opinion) get Curt (<= -10) or Exit. Over 3 + disp/30 sensitive asks a day: Exit + disposition -1. Secretive styles tell the truth only at high disposition / same guild / rank >= 5. Repeat asks prefix a Repeat line.
- Learned facts saved per static NPC in ImmersiveNames save data (LearnedFact list); mobile NPCs keep them for the conversation only. First time a fact is learned it goes into the logbook. Name label is empty (not "Stranger") until learned.
- Known-info panel: up to 6 right-aligned labels under the name (y 15+), hidden in History and during quest offers.
- Settings Immersive > AskAboutThem, ShowKnownInfo (on, in both presets). Rows not shown for refusing NPCs.

## v0.21.1 (2026-12-16) portrait brightness (player reports: very dark to very bright in one room, temples)
- Cause (from the render path): the portrait camera renders Forward; lights beyond QualitySettings.pixelLightCount (was raised only to 8) become 4 per-vertex lights + SH. On the big portrait quad that blows out corners near candles and lights the whole quad flat via SH. The sprite (deferred) gets every light per pixel.
- Fix: during the lit portrait render pixelLightCount = 64 and every Auto light within range+3 of the NPC is set ForcePixel, restored right after. Log line "Portrait lights: N lights reach the NPC ..." once per conversation.
- PortraitShadows only adds shadows the world casts onto the portrait (rare to see); it never affected brightness.

## v0.21.2 (2026-12-16) Skew replaced by "Upright" (user: skew stretched portraits funkily, close to scrapping it)
- Spots with Angle Skew now use focusAngle 3 "Upright": render-only pose keeps the eye position (plus step-back), yaws to face the spot (no pitch), height difference = vertical lens shift (focusTy = dy/depth). Portrait plane parallel to the screen -> no trapezoid, normal screen-rect portrait (SkewMap/SkewWorld null), all anchor/Dynamic framing applies. Other flats faced via FacePosedFlats. >30 deg up/down or <0.5 m still falls back to Level. Camera > SkewPortraits off = Level as before. Old trapezoid code (focusAngle 1) is unreachable now.

## v0.21.3 (2026-12-16) code review fixes (untested in game). Report: mods/ConversationMode/code-review-v0.21.3.md
- Ejector wording check only on our own lines (Ejector.Ours fed by RefusalLines.PlayerTokens); {eject} tags unchanged.
- Subtitle reset per conversation; InWorldPortrait prunes slots idle > 900 frames; DP busy lookup retries every 5 s; Eyes-up "no check" logged once per conversation.
- Perf: Reflect two-level cache, HUD OnGUI scan cached per type, catBack text only on change, PortraitLighting.Update skipped for in-world, quad mesh static data once, typed speech glyph boxing cached.
- Removed duplicate TopField/DerivedDeclares (now Reflect), WalkedOutToday, dead skew-tilt block, unused fields.

## v0.21.4 (2026-12-16) - lighting mods check
- User dropped Darker Dungeons, Dungeon Mood Lighting, NoMoreLEDLights, First-Person-Lighting into src. Disassembled: none touch materials/shaders/renderMode/cullingMask. They only set Light colour/intensity/range/type/shadows and interior ambient (DD MatchInteriorToDungeonLight scales PlayerAmbientLight.InteriorAmbientLight; DD's Legacy Diffuse/VertexLit shader fields are never used). FPL torch is vanilla Player/SmoothFollower/Torch (follows the body, not our camera pose).
- Player.log: DML "Building Temple => applied to 23 lights" -> temples have far more lights than the pixel light limit = exactly the v0.21.1 per-vertex/SH case.
- v0.21.4: ForceLightsPerPixel also promotes ForceVertex ("Not Important") lights, restores each light's original mode; log adds vertex-only count, shadow-casting count, ambient mode.

## v0.21.5 (2026-12-16) - portrait brightness cap
- User: lighting mods raising light colour/strength can over-saturate portraits. Portrait RT already matches main HDR, so clipping is the same maths as the sprite but far more visible on a detailed picture.
- ForceLightsPerPixel now also estimates Lambert light at npcCentre (ambient + each light: 1/(1+25x) falloff faded at range, spot cone, N.L with the billboard normal, colour space aware). ApplyBrightnessCap: if brightest channel > BrightnessCap, every slot material _Color = cap/peak (hue kept), eased 4/s, snapped per conversation. Setting Window > PortraitBrightnessCap (0.5-3, default 1, 3 = off), in both presets. Log "Portrait light at the NPC: ...".

## v0.22.0 (2026-12-16) - skill-check feedback
- User: two modes, immersive default. Setting Immersive > SkillFeedback (Off / Immersive / Skill name, default 1, both presets). Independent of the ImmersiveMode master switch.
- ToneFeedback.cs watches TalkManager.lastToneIndex + toneReactionForTalkSession by reflection. A cache slot going 0 -> value = new roll; pass/fail = stored - (LivePersonality/5 + questionTypeReactionMods[GetClassicQuestionIndex(currentQuestionListItem.questionType)] + etiquette/streetwiseReactionMods[sg>=5?1:sg]) == +5 / -10 (unknown -> passed, logged). Fires when lastToneIndex changes (first roll or tone change); Normal shows nothing.
- Readout label right of the tone buttons (x ToneX+ToneW+12, y 13, wrap 150), muted green/red, fade 0.25 s in, 3 s total. Lines: ToneFeedbackLines.txt from the writing thread ([Tone:Polite|Blunt:Win|Lose] + variant keys via EyesUpHere.Variants), built-in fallbacks. Build compiles 15 .cs.

## v0.22.1 (2026-12-16) - Transparent Windows wall bug fixed
- Cause: PortraitShadows' lit pass adds the world layers to the portrait camera and turns every Renderer to ShadowsOnly/off, but Unity Terrains are not Renderers, so the street terrain (kept loaded inside buildings by Transparent Windows; TW only discards it inside the building box) was drawn in full into the portrait RT and composited over the lower walls. Log showed 7-8 shadowed lights per talk.
- Fix: BeginWorldShadows sets drawHeightmap/drawTreesAndFoliage false on Terrain.activeTerrains, EndWorldShadows restores. Build now also references UnityEngine.TerrainModule.dll (staged into Managed).

## v0.22.2 (2026-12-16) - pop-ups inside the conversation
- User: AD's "You bought X an ale for 1 gold." box should be part of the interface. Harmony postfixes on DaggerfallUI.MessageBox(string,bool,mcp) and MessageBox(string[],mcp): when the box's PreviousWindow is CM's active talk window, mcp is null and the text has no '%', the text goes to ConversationLayout.Notice (readout slot right of the tone buttons, gold, 5 s) and the box is closed at once. int/token overloads untouched (quest flows). Setting Window > PopupsInConversation (on, both presets).

## v0.22.3 (2026-12-16) - known-info box trimmed, race glance
- User: box too specific. KnownLines now only "Race: x" and "Faction: x" (None instead of "no one in particular"). Role and "Thinks of" still asked/answered/logged, just not listed.
- Race shown = name bank (SocialContext.RaceShown via AboutTalk.RaceFromNameBank: 0 Breton..7 Imperial, 8 Orc = orc name bank), mobile NPCs from MobileNPC.Race. Used for the Race answer value, %nrace and the About:Race:<Race> key.
- Glance (user, Fallout NV style): at TalkStart, Orc/Redguard/Dark Elf/High Elf/Wood Elf/Khajiit/Argonian is known without asking if LiveIntelligence + Streetwise/4 >= 40 (fact "RaceSeen", no logbook). Log "Race glance: ...".

## v0.22.4 (2026-12-16)
- USER RULE: never write anything to the player's logbook/notebook. Removed the Expanded Talk AddNote. Only the talk window's own Copy to Logbook button writes there.

## v0.22.5 (2026-12-16)
- Oblivion-style asked topics: rows the NPC already answered are drawn ColAsked grey (not hovered/selected). Key per row = questionType|caption (Item rows only) or about|q; set per NPC (Social.NpcKey) for the game session, not saved. Marked on ask (not for refused brush-offs).

## v0.22.6 (2026-12-16)
- Click spam: talk window handlers each PlayOneShot(ButtonClick); our Places/People/Things/Work press 2-3 vanilla buttons + UiClick. Harmony prefix on DaggerfallUI.PlayOneShot(SoundClips) merges ButtonClicks within 0.1 s.
- Lag diagnostics: for 3 s after open/close every frame > 70 ms (or mod Tick > 15 ms) logs "Slow frame N ms (open|close +t s), Conversation Mode used X ms [steps]"; Begin/EndConversation step timings (>2 ms) attached to the first frame. Waiting for the user's Player.log to find the cause.

## v0.22.7 (2026-12-16)
- Known-info labels and the feedback/notice label kept visible while the NPC talks (KeepWhileTalking). Race line is just the race ("Wood Elf"), Faction keeps its prefix.

## v0.22.8 (2026-12-16) - open lag
- Log (Rindirre Ivyrun, first talk): BeginConversation "start" 91.6 ms = PortraitCheck.OpaqueShare ReadPixels (GPU sync stall; also every frame during the 0.75 s check), then a 275 ms render frame (first-use shaders/shadow maps, likely). Every talk frame ~16-22 ms in Tick (incl. portrait render).
- Fix: OpaqueShare and HasSolidEdges use AsyncGPUReadback (cached per texture; -1/false while pending; PortraitCheck problem 4 "still measuring" re-waits 0.1 s). Tick logs "portrait render X ms" in the slow-frame steps.

## v0.23.0 (2026-12-16) - glance checks (spec research/social-minigame-ideas.md Q + R)
- GlanceChecks.cs, run from Social.TalkStart after the race glance. Results only in the known-info panel (facts "Glance:Look", "Glance:Seems" via AboutTalk.SetGlance; whole lines from GlanceLines.txt, seeded per NPC). Failed/gated = nothing. No logbook.
- Look (first match): temple/HolyOrder guaranteed (deity rolled Int + Etiquette/4 >= 25) > KnightlyOrder guaranteed (order name rolled Int + level >= 45; member of a knightly order = Member line) > KnightlyGuard guaranteed > Mages/Fighters guaranteed in own hall (BuildingDiscoveryData.factionID in chain), else rolled Int + magic/weapon skill/4 >= 50; member = Member line > Thieves (faction 42 or GeneralPopulace+Underworld) / Dark Brotherhood: member = Member line, else Seems "something off" if Streetwise/2 + Pickpocket/4 + Int/4 >= 70 > Witches/Necromancers: Seems hint if Int + max(Mysticism, Daedric)/4 >= 60. Then Noble (SocialGroup Nobility) rolled Etiquette + Mercantile/4 >= 45. Mood Seems rolled Personality + Etiquette/4 >= 45 (Angry/Neutral/Happy from disposition).
- Rolled = score + seeded jitter (-5..+5 per NPC+check) >= threshold. Intelligence gate for guaranteed ones: <10 never, 10-19 25% loud only, 20-29 50%, 30-39 75% (seeded per NPC per day), 40+ always.
- Lie check: Expanded Talk Guild question deflected by a Secretive NPC -> Int + Streetwise/4 + Luck/10 vs seeded deception 40-70 -> Seems = Lie line.
- Settings Immersive > GlanceChecks, IntelligenceGate (on, both presets; spec said "Social >", the mod has no Social section). Panel trim raised to 40 chars. Build compiles 16 .cs. Wealth lines (Rich/Modest/Poor), Afraid/Bored moods not used yet.

## v0.23.1 (2026-12-16) - race affinity for glances
- GlanceChecks.Affinity(npcRace): same race +15 (and same race makes Breton/Nord/Imperial race glance possible), Feuds table both ways (Dunmer-Argonian 10, Dunmer-Nord 10, Orc-Breton 10, Orc-Redguard 10, Bosmer-Khajiit 10, Redguard-Breton 5, Redguard-Imperial 5, Nord-Altmer 5, Bosmer-Altmer 5, Breton-Altmer 5, Nord-Imperial 5), Disdain one way (Altmer player vs Khajiit/Argonian/Orc -5). Added to the race glance score and every rolled check (not the Intelligence gate). Setting Immersive > RaceAffinity (on, presets). Logged in "Race glance:" and "Glance:" lines.

## v0.23.2 (2026-12-16) - race relations table revised (user lore)
- GlanceChecks.Relations: one table of rows (me, npc or *, Spot = race glance bonus, Read = other checks bonus, Both, Smart). Orc seen by others: Spot +10 / Read -5 (beasts). Wood Elf seen by others: +5/+5 (wildlings/bandits, watched). Feuds/kinship as v0.23.1 on both Spot and Read, Smart. Altmer disdain Read -5. SameRace 15 Smart. Smart rows scale by live Intelligence: <10 x-1, 10-19 x-0.5, 20-29 x0.5, 30+ x1. Same-race recognition of human races only when the scale is positive.

## v0.23.3 (2026-12-16) - Personality/Intelligence glance rework, no "Seems:", quest-offer portrait jump fix
- GlanceChecks: SocialMind = 70% Personality + 30% Intelligence (race glance, fighter stance, lie check); KnowledgeMind = 70% Intelligence + 30% Personality (deity, knightly order, mage). Rolled checks fail if min(Per, Int) < 10 (Dull); the Gate uses (Per+Int)/2 with the old bands, Dull = loud cases only at 25%. Same race = free (no roll) if both stats >= 10, else fails. Kinship/feud Smart rows scale by KnowledgeMind.
- Class respect: ClassRespect(c) = weight * (Int - 50) / 5, clamped +-10, added to every rolled read and the lie check. Weights: Nobility, Scholars, temple/HolyOrder, Mages Guild 1.0; Knightly orders 0.5; Merchants 0.25; Commoners, Underworld, Thieves/Brotherhood 0.
- REMOVED (user: panel = name, race, faction, maybe class): every "Seems:" line (mood, "something off", witches/necromancers, "lying"). Lie check still runs, log only. Glance:Seems is never shown.
- Quest offers: DP 1.4.1 no longer treats a window pushed over the talk window as a close (it reset Lower/Upper incl. SetLower, mood and the click, so after "Eyes up here" the portrait jumped back to Lower when the offer box came up). WatchHitches on quest Accept/Decline.
- DP 1.4.1 also loads reaction frames within 6 ms per frame (rest in the background, timer extended), logs "Reaction X: n frame(s) ready in Y ms". Suspected cause of the Decline spike (Los reaction fell back to the whole _Low_Ang loop, loaded synchronously).
- Weeberfall Report 1.4 = the user's DEBUG MOD: live hitch monitor ("[WeebHitch] N ms | window X | GC +n | logged around it: ..."), console weeb_hitch [ms|off]. Put dev-only diagnostics there, not in CM. Its dfmod is built into OblivionConversation\Build next to CM.

## SOCIAL DESIGN RULES (user + Discord discussion, 2026-12-16) - follow these for every future social feature
1. Personality = how you come across AND how well you read people. Intelligence = what you know (lore, heraldry, gods, magic, history). Neither alone decides a social check.
2. Why: tying people-reading to Intelligence alone punished warrior builds (Intelligence is the magic stat in Daggerfall) and made a charming, street-smart brute blind. Tying it to Personality alone made an idiot read nobility perfectly. User: "a low int idiot wouldn't know much about anything".
3. Split ~70/30: social reads (race, mood, lies, bearing, stance, persuasion feel) = 70% Personality + 30% Intelligence (GlanceChecks.SocialMind). Knowledge reads (deity, order, heraldry, witchcraft, magic) = 70% Intelligence + 30% Personality (KnowledgeMind). Constants LeadShare/DullBelow in GlanceChecks.
4. Low-stat floor: either stat below 10 ("vegetable" on the Fallout NV scale the user referenced) = no rolled reads; only the loudest cases (temple robes, guard uniform, knight armour) at a 25% chance. Same-race recognition is free with both stats >= 10, and fails below that.
5. Class scaling: the higher society (nobility, clergy, scholars, mages; knights half) respects a spark in the brain and looks down on a dullard: bonus/malus from Intelligence (pivot 50, step 5, cap 10). Commoners, merchants (small) and the underworld do not care. Use GlanceChecks.ClassRespect(c) for persuasion, bribes, intimidation etc. too; tune in that one block.
6. Lore (Daggerfall era): Orcs are seen as beasts/monsters (everyone notices one, nobody looks past the monster: spot +10, read -5). Bosmer are taken for wildlings and bandits, renowned only for arts like combat (watched closely: +5/+5). Old feuds and kinship need knowledge (scaled by KnowledgeMind: <10 inverted, 10-19 -half, 20-29 half). Altmer disdain: read -5 vs Khajiit/Argonian/Orc. Table: GlanceChecks.Relations.
7. Results are seeded per NPC (no reload exploits), skills add a quarter (Streetwise, Etiquette, weapon/magic skills), and race affinity is added to rolls, never to the Gate.
8. Panel rule: the known-info panel shows identity only (name, race, faction, maybe class / "Looks like"). No moods or vibes there. Never write to the logbook.

## v0.23.4 (2026-12-16) - Clothing tag "Exposed"
- PortraitTags Clothing value "Exposed" (dressed, but revealing) -> line variant Cloth:Exposed (PortraitFocus). tag-handoff.md updated; writing thread asked for [<Kind>:Cloth:Exposed] sections. Editor adds the tag on the app side.

## v0.23.5 + DP 1.4.2 (2026-12-16) - smooth opening (user: "the mod is useless if it can't run smooth")
- Log findings: first talk of a session = CM 92 ms "start" (NPCFR JSON parse for PortraitFocus) + a 277 ms engine frame (first portrait render: shaders/RT/shadow maps); every frame ~17-22 ms portrait render with 8 shadow-casting point lights (each a 6-face cube shadow map per camera render); HideOnGuiMods ran FindObjectsOfType<MonoBehaviour> over the whole town on every open AND every 0.5 s while talking, and logged ~30 lines per open.
- Render cache (InWorldPortrait.RenderDue): the portrait camera renders only when its signature changes (view/projection matrices, RT, cap tint, per slot: enabled, texture, alpha, bounds, queue, colour) or every 0.25 s. RT keeps the last image; renderedFrame still set each frame so the composite stays on.
- Shadow cap: portrait render keeps shadows of the PortraitShadowLights (2) strongest lights at the NPC; others light it unshadowed for that render (restored in RestoreLights).
- OnGUI HUD scan cached per scene (ScanOnGuiMods), rescanned on open only if older than 120 s; while talking only the cached list is re-checked; each hidden component logged once per session.
- Prewarm.cs (Window > Prewarm, on, presets): 2 s after a transition / game load / mod start, with only the HUD up: LoadFocusRecords, ScanOnGuiMods, InWorldPortrait.Prewarm (camera + RT + dummy quad render with a scene billboard material, per-pixel lights, world shadows). Log "Prewarm (...)". Build compiles 17 .cs (+Prewarm.cs).
- Eyes-up busted pan: Lower spot is Level (camera at spot height), Upper is Upright (eye height, yaw) -> pose jumped at pan start ("view up/right then pans left"). PushLevelPose now blends the rendered pose from the last shown one (BeginPoseBlend, poseBlendS = pan smoothstep); focusBlend set to 1 at pan start (fovT=1 had frozen it mid-zoom).
- DP 1.4.2: click areas (NPCFR JSONs) preloaded once in game (HUD up, >10 s after start), log "Click areas preloaded in X ms".

## v0.23.6 (2026-12-16) - per-part clothing tags
- PortraitTags Clothing may be an object {"Breasts": state, "Butt": state, "Crotch": state} (old string still works). Variants: Cloth:<Part>:<State> per shown part (Show order), then Cloth:<State> (first shown part's), then Look:. tag-handoff.md updated; writer asked for [<Kind>:Cloth:<Part>:<State>] sections, editor told the JSON shape.

## v0.23.7 + DP 1.5.0 + Weeberfall Report 1.5 (2026-12-16) - smoothness pass 2
- Text: ConversationLayout.Txt.Clean on every label text (typographic quotes/dashes/ellipsis/nbsp -> ASCII). DF fonts lack those glyphs ("You're" showed "?", from AD/vanilla text).
- Exit stutter: HUD mods drawing in OnGUI are no longer disabled (their OnDisable/OnEnable rebuilt minimaps etc. on exit). Prewarm Harmony-patches each found type's OnGUI with TalkPatches.OnGui_Prefix (skipped while TalkPatches.SuppressModGui), one type per frame; failed types fall back to disabling. Re-enables over 5 ms are logged ("Re-enabling X took").
- DP 1.5.0: frame cache (GetFrame) for every portrait frame incl. Upper (TextureReplacement.TryImportCifRci loads bundles WITHOUT DFU's asset cache -> every open/mood/reaction reloaded; DetermineCif loaded frame 0 per candidate each call). Preload after transitions/load: NPCs within 30 m (max 24), portraits via NPCFR FlatPortrait map (portraitRecords, all records), suffixes "", _Low, _Hap, _Ang, _Low_Hap, _Low_Ang; bundle frames via AssetBundle.LoadAssetAsync, loose PNGs one per frame; pauses while talking. Log "Preload (...)". Same-portrait re-set in the same talk (after quest boxes) keeps the animation (no 1-frame Upper flash). LoadPortraitRoutine adds cached frames at once (growing loop wrapped early = flicker).
- Report 1.5: hitch lines list Unity profiler markers over 3 ms (Recorder), "[WeebHitch] profiler markers available: n".

## v0.23.8 (2026-12-16) - lewd lines for Exposed
- ExposedLewdLines.txt (bundled, loaded with EyesUpLines). Variant keys Cloth:Exposed:Lewd and Cloth:<Part>:Exposed:Lewd tried before the plain Exposed ones when Immersive > LewdLines (on, presets) and the NPC is not in the Children faction (514).
- v0.23.9: ExposedWarmLines.txt, variant <key>:Lewd:Warm tried before :Lewd when disposition >= 40. [Flirt:Warm:Lewd] bundled, unused until a Flirt feature exists.
- v0.23.10: lewd/warm keys also for Cloth:Bare; ExposedLewdFactionLines.txt: whole-portrait <Cloth:State>:Lewd:<RedLantern|Dibella|Bards|Noble|Sly> tried after Warm, before plain Lewd.

## v0.23.12 (2026-12-16): one Meta line
User: notices sat in a weird place. Everything that is not speech (skill-check readout, notices such as "You bought X an ale",
quest offer travel info "this is a local quest") now shares ONE "Meta" line: the old offerMeta label (right side, y 62,
right-aligned, MetaY in ConversationLayout). UpdateFeedback drives it: a transient notice/skill check shows for its time,
else the quest info while an offer is open. The old readout label next to the tone buttons is gone.

## DEBUGGING WORKFLOW (Weeberfall Report 1.6, the user's debug mod) - use this before asking the user anything
Report mod source: repo DFU-Weeberfall-Dev-Tool report-mod/ (WeeberfallReport.cs, ScriptTimer.cs, MarkRecorder.cs,
JpegWriter.cs); build lands in F:\Moddings\DFU\OblivionConversation\Build\weeberfall report.dfmod (user rule).
- Marks: F7 (or console weeb_mark [note]) + AUTOMATIC marks on every hitch >= 60 ms, every talk-window open/close and
  any log line containing "[mark]" (cooldown 4 s per kind, 60 per session). Each mark = weeb_<date>_<time>.jpg (screen,
  half size) + weeb_<date>_<time>_frames.jpg (contact sheet of the last 36 frames, 6 per row, oldest top-left; the log
  line lists every tile's frame ms and the tile of the mark). Files in
  C:\Users\Glarthir\AppData\LocalLow\Daggerfall Workshop\Daggerfall Unity\WeeberfallMarks\ (device mount "Daggerfall Unity").
  Log line prefix: "Screenshot: saved" (+ failure lines "Screenshot: ..."), with local time and a state string (window,
  frame ms, timeScale, region/location/inside, game time, last CM + DP log line). To get CM/DP events marked, log a line
  containing "[mark]" in the mod (debug builds only, take them out before release).
- Script timer: Harmony times every Update/LateUpdate/FixedUpdate/OnGUI, coroutine MoveNext and window OnPush/OnPop/
  OnReturn of all game + mod assemblies (self time). Each [WeebHitch] line ends with "scripts X ms of Y ms: top methods".
  If scripts are a small part of the frame, the stall is engine-side (render, shader compile, texture upload, loading).
  Unity profiler Recorders read 0 in the release player: ignore the old "markers" field.
- [WeebState] line every 15 s: fps, worst frame, hitch count, window, timeScale, location, managed memory, GC count.
- resolved.txt: list fixed mark pictures (one file name per line) in WeeberfallMarks\resolved.txt; the mod deletes them
  at the next start (names must start with weeb_, end .jpg, no path parts). The device mount of that folder is read-only
  for threads: commit resolved.txt with device_commit_files or ask once for write access.
- Collector: F:\Moddings\DFU\OblivionConversation\tools\collect_marks.py [round] -> marks\marks-<round>\
  (mark_log_context.txt = 60 lines before / 20 after each mark with "=== mark at line N of <log>", the pictures, gzipped
  logs). Threads can read Player.log + WeeberfallMarks directly over the device mount, so the collector is optional.
- Exit/open lag findings so far: the 534 ms exit frame (twice, close +0.57 s) has CM at 0.0 ms; the first-open Lower lag
  frames (86-160 ms) are outside CM's measured code too. The script timer is what names the culprit next.

## v0.23.13: dodge sound
User: a dodge plays one of SWING02/03/04. Mapped (assumed DAGGER.SND swing order) to SwingHighPitch 106, SwingMediumPitch 347, SwingMediumPitch2 353, random. No more swing before every attempt; a landed blow plays only the hit.

## v0.23.14 + Report 1.7 (2026-12-16, from the user's first marked session)
- Bust on a question now REPLACES the answer (Social.AnswerSwallowed): only the busted line, topic un-greyed
  (ConversationLayout.UnmarkAsked), name not learned from the dropped answer. User rule.
- Escape on a quest offer = Decline inside the conversation (talk window AllowCancel off while the offer waits,
  ConversationQuests.TickOfferEscape), so the refusal reply ("Shove off!") is spoken in the conversation, not a box
  after the window closed. Next Escape leaves.
- Opening bust (busted at Social.PortraitShown) had eyesSprite false because HideNpc ran after PortraitShown -> the NPC
  was invisible during the eyes-up pan. HideNpc now runs first.
- Report 1.7: EngineTimer (player-loop step timestamps) adds "engine steps: ..." to hitch lines; mark names reserved.
- Findings from the marks: exit stall 544 ms = engine side (scripts 8.9 ms), only seen after LONG conversations
  (2 min); short ones closed clean. Managed memory grows ~100 MB/min while talking (allocation churn, likely CM) -
  next suspect list: GC/heap, audio, streaming. A fully black frame appeared once at a talk open (tile 10 of
  weeb_2026-12-16_18-42-13_frames.jpg, quest-offer open), still to explain.

## v0.23.15 + Report 1.7.1
- After the eyes-up pan arrives, the NPC sprite stays under the Upper portrait and fades out over 0.25 s (user saw a see-through square on the NPC for a few frames: first Upper frames loading/transparent with the sprite already hidden). Unconfirmed by frames.
- Report 1.7.1 auto-marks with frames AFTER: "Eyes up here: view pans" (30), "Portrait switched to" (20), "Escape on the quest offer", "Consequences: Hit" (MarkRecorder.Watch).

## v0.23.16 (first real culprits from Report 1.7)
- Quest giver open: 466 ms frame = DFU quest generation in the offer window setup ("Time to parse quest SKYRIM02A was 438ms", world-data overrides). Not ours; the zoom + portrait swap now wait for the offer (OfferSettingUp, cap 2 s), so the freeze lands on a still frame.
- Normal talk open ~75 ms: DaggerfallBaseWindow.Update 34 ms (AD window setup, untimed child), CM LateUpdate 13 ms, TalkWindow.OnPush 4 ms.
- Entering a building: PlayerActivate.Update 516 ms (DFU interior load) + 183k ModManager.EnumerateModsReverse steps (asset lookups across ~180 mods), then PlayerSendFrameComplete 136-196 ms (GPU upload). DFU/load-order cost.

## v0.23.17
- Eyes-up pan: the pinned Lower copy now fades out (InWorldPortrait.PinnedAlpha on the coverage pass, part of the render signature) while the sprite fades in, done at 60% of the pan. Cause of the "Lower stuck as a small square": NPCs whose Lower spot (e.g. S0.20 at Y0.28) lies inside the Upper framing (Y0.14 S0.42) kept the pinned Lower in view during the pan and the Upper-ready wait.

## v0.23.18
- Known-info panel: plain values only, NO labels ("Faction:", "Looks like:"); "no one in particular" faction omitted. USER RULE (said several times): never put label prefixes in the top-right panel.

## v0.23.19
- Topic rows: no yellow "last clicked" colour (only in two-click mode, where the selection is needed). USER RULE.

## v0.23.20
- Bust pan over-zoom: the layout solidEdges flag is sticky per conversation; a solid Lower (6916905_Low: left 36/128) made the see-through Upper draw as "Fill screen" (width square, head cut). Eyes-up start now ResetEdges() and SetupFocus ignores the _Low texture when forceUpperSpot; after arrival TickRefocusWatch reframes (1.5 s window) if the Upper scan turns out solid.
- Data note: 6916910 has Upper spot Y -0.40 (negative) in its NPCFR JSON; probably an editor mistake.

## v0.24.0 (2026-12-16, untested) service icon buttons
- ServiceIcons.cs (build compiles 18 .cs). Services with an icon become a row of 20x20 buttons above History; the backdrop is the
  first ingredient square of the potion maker (MASK00I0.IMG, classic rect 16,29 29x29, cut via ImageReader.GetSubTexture so UI
  replacers apply). Icons CMService_<key>.png (15, user's sheet cut to native pixel art, 10.4 px blocks -> 240x160 sheet).
- Mapping by popup button field, and for serviceButton by the popup's GuildServices `service` / merchant `currentService` enum name.
  Custom merchant services and mod-registered guild services have no icon -> stay text rows above the icon row.
- Hover: gold outline + service name right of the row. Setting Window > ServiceIcons (on, in both presets).

- v0.24.1: square shipped as CMService_square.png (cut from the user screenshot of the vanilla potion maker); runtime MASK00I0 crop removed because the user's UI reskin (likely UncannyUI) replaced it.
- v0.24.2 (user): reverted v0.24.1, square is cut from MASK00I0 at runtime again (user WANTS UI overhauls to restyle it). Guild service refusals (members only, rank, no spellbook, no ingredients) answered inside the conversation (ServiceRefusal pre-check in UseService) instead of leaving for a message box.
- v0.24.3 (user): service icon row moved right of History/Copy to Logbook/Goodbye (bottom-aligned with Goodbye), squares 15 instead of 20 (user: 75%).
- v0.24.4 (user): icon row gap 2; service labels never all caps (SentenceCase).
- v0.24.4 also: Txt.NoCaps in Txt.Clean (all text shown by the mod): all-caps strings become sentence case (user: never caps lock anywhere).
- v0.24.5 (user, untested): bust sequence (Social.cs TickBustSequence). Hits are rolled at bust time (Retaliation.Hit -> PendingHit HitPlan) and played by the sequence via Retaliation.ApplyHit. Orders: no hit = line -> eyes; punch = hit -> line -> eyes; slap + Lower tag containing "Breast" = hit -> eyes -> line; other slap (crotch/butt/untagged) = line -> eyes -> hit. Line held via ConversationModeMain.SpeechHold (layout treats it like greetingHeld); "line" step ends when typing finishes (TypedSpeech on) or talking ends (off), or on click/Enter. Log "Bust sequence: ...". Walk-out waits for the sequence; closing mid-sequence still lands a queued hit. No new bust while a sequence runs.

## v0.25.0 (2026-12-16, untested) NPC disposition framework v1 (spec research/social-minigame-ideas.md U-Y)
- Disposition.cs (class NpcDisposition; build compiles 19 .cs incl. Disposition.cs). SocialNpcRecord gains Opinion (-40..40), Met, TimesMet, LastDay, PrevDay, FriendlyDay, Facts, Flags.
- Record key now "S|nameSeed|mapId|buildingKey" (static) / "M|name" (mobile, never saved, opinion reset per conversation). Old "name|seed" records move on first meeting (Social.Record). Export keeps records with memory (+ today's counters), cap 20000 dropping oldest bare met-only records.
- Lazy decay in NpcDisposition.Decay at the next meeting: min(days,60)/4 points toward 0.
- SharedDisposition (Immersive, on): NOT a GetReactionToPlayer postfix (it can't tell which NPC is being talked to: TalkToStaticNPC calls it before SetTargetNPC); instead the existing TalkToNpc prefix adds Opinion to reactionToPlayer before greeting/refusal (refusal < -20 uses the combined value; AD and other mods read the same field). Mid-conversation Adjust writes base+Opinion back. lastToneIndex is NOT cleared: vanilla caches the tone roll per tone for the whole conversation (toneReactionForTalkSession) and the roll does not use disposition, so clearing it changes nothing.
- NpcDisposition.Adjust(ctx, delta, tier, reason): clamp, log "[ConversationMode] Opinion ...", DP mood when crossing -10/40, panel polls. Wired: tone pass +2 / fail -2 (ToneFeedback, once per tone per conversation), busted -3 (both bust paths), hit -5 / dodged -2 (Retaliation.ApplyHit), dismissal -10, prying -1 (AboutTalk, was faction rep -1), first friendly answer of the day +1 (Social.Answer). Bust -1 faction rep unchanged.
- ConversationModeMain.Disposition() now returns the combined value; the faction-rep override only picks the mood.
- Display: Window > DispositionDisplay Number/Word/Both (default Both "Warm (+34)"); bands Loathing/Hostile/Cold/Neutral/Friendly/Warm/Fond/Devoted. Immersive mode: social read 0.7 Per + 0.3 Int < 40 -> Unfriendly/Indifferent/Friendly-ish, < 25 -> Hard to tell.
- No Report-mod tools added yet (all info is in the Opinion log lines).
- v0.25.0 also: Social.Last (record of the last NPC talked to) for Weeberfall Report 1.8 weeb_opinion (show/log/set/reset/forget) + opinion summary on [WeebState].
- v0.26.0 (user, untested): Join guild inside the conversation (GuildJoin.cs; build compiles 20 .cs incl. GuildJoin.cs). UseService -> TryJoinInConversation: GuildManager.JoinGuild + IsEligibleToJoin; eligible/ineligible/welcome tokens (TEXT.RSC 606/611/612 Mages, 679-684 Fighters, 740/744/745 Temple, 750-752/5291 Knightly; mod guilds' own tokens) are macro-expanded, split into sentences (ellipsis not a split) and spoken one by one via SayLines (paced speech queue: typed out + reading pause 0.6 s + 0.02 s/char max 2.5 s, click/Enter skips; without typing waits for talking time). Yes/No become offer answers worded by the selected tone (Polite/Normal/Blunt, JoinAnswers). Accept: AddMembership, popup's guild field updated, Join service removed, welcome lines. BeginOffer gained optional accept/decline labels. Any failure falls back to the game's box.
- v0.27.0 (user, untested): Feedback.cs (build compiles 21 .cs incl. Feedback.cs). Dodge pulse: FOV x1.25 out in 0.07 s, back in 0.28 s, FreezeWorld keeps the portrait in the world, sprite faded in behind (setting Immersive > DodgePulse; skipped while a zoom or eyes-up pan runs). Opinion shake: InWorldPortrait.Shake() on any opinion loss (Adjust), 0.4 s, 14 Hz, 1.2% of view width, decaying, applied in Apply after the frozen copy (setting Immersive > OpinionShake). In-world portraits only.
- v0.27.1 (user + co-author Corgi): Dibella faithful +40 tolerance and x3 patience (looks = praise of Dibella beauty); Mara faithful -10 tolerance, embarrassed not angry (RetaliationTable Mara: Ruthless 0, no hits/fees/throw-out, Dismiss 4). Line rewrites (Dibella proud/inviting, Mara embarrassed) requested from the writing thread.

## v0.27.2 (2026-12-16)
- Bundled the writer thread's Dibella (proud, inviting) and Mara (flustered) EyesUpLines rewrite.

## v0.28.0 (2026-12-16, untested)
- Lewd-faction "Notice" lines (LewdFactionLookLines.txt from the writer thread, bundled). When a Red Lantern/Prostitutes or Dibella NPC notices the Lower stare and tolerates it, they speak up ("Like what you see?"): always the first tolerated notice of a conversation, then 50%, else the old Tolerated line chance. Keys: Notice:<RedLantern|Dibella>:<Cloth tag>[:Warm], per-part tags first (shuffled), then whole portrait; Warm at disposition >= 40. Never the same line twice in a row per NPC (session). Under Immersive > LewdLines, never Children.
- At the opening it is the opening line; during a question it is said AFTER the answer (answer not swallowed, topic stays asked) via GuildJoin SayAfterCurrent (paced speech queue).

## v0.28.1 (2026-12-16, untested)
- User bug: UI flashed in and out between paced guild-join lines. UpdateTalking now keeps the menu hidden while the speech queue has more to say (SpeechQueuePending = queued lines or a pending follow-up). With typing off, paced lines are timed by length (1.5 s + 0.05 s/char, max 6). A click that only finished the typing no longer also skips the line.
- User bug: join answers ignored the tone picker after the offer appeared. Layout.SetOfferToneLabels relabels the offer rows live when the tone changes; the chosen row's current text is what the player says.

## v0.29.0 + DP 1.6.0 (2026-12-17, untested)
- Lip sync (MouthOverlay.cs, Text > LipSync, on, in presets): the user's Rhubarb mouth shapes bundled as CMMouth_A..H (src\MouthOverlay\README.md = spec + letter mapping). NPCFR key "MouthOverlay" (format agreed with the editor thread): Upper/Lower > Neutral/Happy/Angry > X, Y (fractions of portrait image), Size (fraction of portrait height), Rotation (deg cw), Frames { "<file frame no>": overrides }. Keyed per FlatPortrait. Picture from DP 1.6.0 static FrameName(Texture) (file name), fallback tex.name. Shape = letter at the last typed glyph (TypedLabel.Codes/RevealedNow), min hold 0.065 s, X at pauses/end. In-world: its own lit slot (Submit overload with rotation), never pinned, hidden with old Skew framing.
- DP 1.6.0: FrameName API (reverse map in StoreFrame). Build: mono /tmp/roslyn/r/tools/csc.exe -langversion:7.3 (install Roslyn again if /tmp is gone).
- Tester log (TesterLog.cs): General > DebugLog now ON by default and in presets. "[ConversationMode] [Test]" lines: session (versions, mods in load order, main settings, data counts), per talk (NPC, flat, faction, sgroup/ggroup, place, building, player, disposition/opinion, portrait), talk end (duration, opinion change, busts).
- Build compiles 23 .cs (+MouthOverlay.cs, TesterLog.cs).

## v0.30.0 (2026-12-17, untested)
- Royals (user: "the punishment should be considerably higher risk"): Retaliation.IsRoyal = own faction is Nobility with a King/Queen/Prince/Princess/Emperor/Empress name (FACTION.TXT type 4 Individuals: 364 365 380-382 390-394), or 357 Gortwog. Profile [Royal] in RetaliationTable.txt (after deity, before Faction): Ruthless 1, Temper +0.4, Tolerance 0, Dismiss 2, Hit None, Actions Fine, Arrest, ThrowOut, Fee 300, LegalLoss 5 (new key, legal rep per Fine), Crime Criminal_Conspiracy (new key).
- New action Arrest (ruthless 1): ends the audience; after the conversation closes TickArrest sets PlayerEntity.CrimeCommitted, LowerRepForCrime(), CourtWindow() (moves outside, game court: fine/prison, banish/execution with bad legal rep).
- Eyes up: royals Awareness +20, tolerance bonus -30. Lines variant "Royal" before Noble; RoyalLines.txt (placeholder batch, writer thread to extend). Tester log marks ROYAL.
- Quest givers still only get words (IsQuestor), so quests can't break.

## v0.30.1 (2026-12-17)
- Writer's RoyalLines.txt bundled. Royal variants always first: Royal:Realm:<Daggerfall|Wayrest|Sentinel|Orsinium> (50%, from faction region 18/24/21/27, Gortwog = Orsinium), Royal:Gender:<x> (50%), then Royal.

## v0.31.0 (2026-12-17, untested)
- Voice clicks (VoiceClick.cs, Text > VoiceClicks on + VoiceVolume 0.6, in presets): user's ClickSound.mp3 trimmed to 26 ms mono 44.1k as CMVoiceClick.wav. Plays on newly typed letters (max ~18/s), own 2D AudioSource (ignoreListenerPause), volume x game SoundVolume. Pitch per NPC from hash of Social.NpcKey: male 0.50-0.72, female 0.80-1.02, unknown 0.65-0.85, +-3% per click; stored in SocialNpcRecord.VoicePitch (save data). Build compiles 24 .cs.

## v0.31.1 (2026-12-17)
- Line audit (user: a busted line said "you may look" and then the view went up): every line in kinds that move the view up (Busted, EyesUp, Again, Slap, Fee, ...) that granted permission to keep looking was rewritten to end with eyes up (98 lines across EyesUpLines/ExposedLewd/ExposedWarm/ExposedLewdFaction; "No fee for you" Fee lines fixed too since gold is taken). Tolerated "Please, look away" reworded. RULE for writers: only Tolerated/Notice lines may invite looking; every other kind ends the look.

## v0.31.2 (2026-12-17, untested)
- Arrest now follows the game's crime system (user): line, conversation closes (no throw-out), then CrimeCommitted = crime and: castle (IsPlayerInsideDungeonCastle) -> GameManager.MakeEnemiesHostile(); shops/taverns/houses/outdoors -> PlayerEntity.SpawnCityGuards(true); other buildings (palaces, guild halls) -> 2-5 SpawnCityGuard at the lowest outer door (same as SpawnCityGuards does indoors). Guards then do surrender/court/legal rep themselves. No direct court window anymore.

## v0.31.3 (2026-12-17, untested)
- Voice clicks: wider per-NPC range (male 0.38-0.82, female 0.72-1.18, unknown 0.55-1.0; VoiceV=2 re-rolls old saved pitches). Intonation per click: Perlin wobble +-7% per NPC, +-2% jitter, declination +4%..-4% over a sentence, question rise up to +28% over the last 5 letters before ?, statement end -5%, exclamation +8%.

## v0.31.4
- Male voice-click pitch now 0.20-0.82 (user), VoiceV=3 re-rolls.

## v0.31.5
- Voice clicks follow the lip-sync letter shapes (MouthOverlay.ShapeAt): pitch A .94 B 1 C 1.04 D 1.07 E .97 F .93 G .98 H 1.02; volume A .7, B/G .85, H .9, vowels 1.

## v0.31.6 (untested)
- Quest offers spoken as paced sentences (SayLines/SplitSpeech), Accept/Decline appear after the last line, worded by tone (QuestAnswers: Polite/Normal/Blunt, live relabel); reply boxes after answering paced too. Escape during the speech declines (clears the queue). OfferLabel returns null when no offer is active.

## v0.32.0 (2026-12-17, untested) Idle comments
- IdleTalk.cs (build compiles 25 .cs). NPC speaks up after Immersive > IdleDelay (15 s) of no click/key/scroll, then every IdleStageGap (12 s), 3 stages max, stage 3 does not repeat or end the talk. Input resets to stage 1.
- Timer paused while a line is typed/said, paced speech queued, eyes-up pan, bust sequence, walk-out pending, History open, another window on top, silent treatment.
- Lines IdleLines.txt (writer thread): [Idle:<Mood>:<Stage>], [Idle:Lower:<Mood>:<Stage>], [Idle:Refusing:<Stage>]; per variant mood section then mood-less [Idle:<Stage>:<V>]; Lower falls back to Upper, Refusing to Angry, non-neutral to Neutral. Extra variants: Busted, Tolerated (SocialContext.Tolerated), Children (now an always-variant in EyesUpHere.Variants). Cloth:/Look: variants only for Lower kinds. No immediate repeat per NPC.
- Settings Immersive > IdleComments (on), IdleDelay, IdleStageGap; both presets.

## v0.32.1 (2026-12-17, untested)
- Idle Lower lines only when the NPC is aware of the look (EyesUpHere.AwareOfLook: tolerated/noticed this talk, or busted/eyes-up today); unaware NPCs use Upper idle lines.
- Each idle stage on the Lower portrait rolls the stare check (EyesUpHere.IdleCheck, catch chance x0.5 = IdleCatchScale). Bust/tolerated/notice line replaces that stage's idle line.

## v0.32.2 (2026-12-17, untested)
- Layout.AddNpcLineKeepMenu: subtitle shows over the menu (no StartTalking); held while typing + min(reading time, 8 s). Used by idle comments and idle tolerated/notice remarks (busts still hide the menu).
- SayLines(lines, done, doneAtLastLine): quest offers run the follow-up (BeginOffer) as the last sentence starts, so Accept/Decline appear under it.

## v0.32.3 (2026-12-17, untested)
- Disposition: vanilla reactionToPlayer (faction rep + sgroup rep + bonuses, uncapped; tester saw 129 for a Red Lantern guild-mate) now counts at most BaseCap 60; Opinion range -80..+40. Combine() used in ApplyAtTalk, Adjust and Effective. Pending user's choice on the card (cap 60 / cap 60 + wider opinion [built] / leave).

## v0.32.4 + DP 1.6.1 (2026-12-17, untested) Freeze hardening
- Tester freeze (213 mods): log stopped after "PortraitFocus: anchor..." at open, before the Race glance line. No exception. Cause not proven.
- DP 1.6.1: GetReputationMoodTag faction-parent walk had no guard (a looping mod faction chain = infinite loop on the main thread) -> capped 32. ScanForFrames/ContinueFrames capped at 512 frames.
- CM: FitRow width loop bounded; "[ConversationMode] [Test] open step done: ..." breadcrumbs in BeginConversation steps and Social.TalkStart, so the next freeze log shows the last step reached.

## v0.32.4 + DP 1.6.1 (2026-12-17, untested) Freeze hardening
- Tester freeze (213 mods): log stopped after "PortraitFocus: anchor..." at open, before the Race glance line. No exception. Cause not proven.
- DP 1.6.1: GetReputationMoodTag faction-parent walk had no guard (looping mod faction chain = infinite loop) -> capped 32. ScanForFrames/ContinueFrames capped at 512 frames.
- CM: FitRow width loop bounded; "[ConversationMode] [Test] open step done: ..." / "talk start: ..." breadcrumbs so the next freeze log shows the last step reached.
- Sprite Sound Framework - Reverberated 1.4.2 (third-party fork, now the standard; src\sprite sound framework - reverberated.dfmod) REQUIRES exactly one 0Harmony 2.4.2.0 shared with Daggerfall.Harmony and errors otherwise. CM/DP used to LoadFrom StreamingAssets/Mods/0Harmony.dll when HarmonyLib wasn't loaded yet = possible second copy. Now: if an enabled mod with "harmony" in title/file exists, CM/DP wait for its library and never load the file. CM has no other SSF dependency.
- v0.32.5: service popups from other mods detected by type name *ServicePopupWindow (Leave Guild mod's LeaveGuildServicePopupWindow was not absorbed); service popup log lines always on.
- v0.32.6 + DP 1.6.2: setting General > DebugLog renamed TesterLog (saved 'False' from 12-16 was hiding tester lines; renamed key falls back to default on). DP logs every early exit of the click-area check (user: Lower never fired; old log had no 'Click on NPC' lines).

## v0.32.7 + DP 1.6.3 (2026-12-17) - patches removed by Daggerfall.Harmony
- Root cause of "nothing works" since 0.32.4: Daggerfall.Harmony's SubModule.Start() calls `UnpatchAll(null)`, which removes EVERY mod's Harmony patches. Our patches were applied before that Start ran, so TalkToNpc (AlwaysTalk, refusals in the window), the message-box absorb, OnGUI gates, DP's SetNPCPortrait postfix (Lower portraits, click areas) and reaction-roll mood were all gone. Proof in the log: no DP "Click on NPC/Click area" lines at all, no "GetReputationMoodTag" patch line, vanilla "no response" boxes after service popups.
- Daggerfall.Harmony (0.0.1) does only this: Init at StateTypes.Start makes a GameObject with SubModule; SubModule.Start() checks the loaded 0Harmony is 2.4.2.0 (Windows Forms warning box if not) and then calls new Harmony("Daggerfall.Harmony.UnpatchAll").UnpatchAll(null).
- Fix (user rejected a periodic check): no patching in Init. Init sets HarmonyLoader.NotBeforeFrame = frameCount + 2; ApplyPatches returns before that frame, so the first patch happens from Update after his Start() has wiped. Nothing runs after patching.

## v0.33.0 (2026-12-17) - Jung archetypes + disposition redesign (untested)
- Archetypes.cs + ArchetypeTable.txt (editable, loose override in StreamingAssets/Mods/ConversationMode/). Seeded pick per record key (FNV + SplitMix, own stream): layers Social:/Guild:/Deity:/Faction:<id>/Race:<name-bank race>, product clamped 0.25..4, shares 2%..40%; secondary from the same weights; intensity 60/30/10 = 0.5/1/1.5; params blended 70/30 and pulled from average by intensity. [Unique:<faction id>] fixed lore archetypes (58 from the research table). Setting Immersive > Archetypes (on, both presets).
- Behaviour: EyesUpHere catch x(0.5+Notice), tolerance +(StareTol-.5)*60, stare patience x(0.5+StareTol); Retaliation temper = arch Anger-0.3 (replaces SeedTemper), x1.5 when the archetype Fears "Stare" (Innocent, Caregiver, Ruler, Outlaw), tolerance +2/+1 by StareTol, dismiss +-1 by patience, Hit pool scaled by Hit/0.15; idle delay x Patience; negative opinion decays x Forgive. Lover always comments when it notices a stare ([Notice:Arch:Lover], user: always on); StareTol > .55 archetypes sometimes.
- Lines: Variants() puts Unique:<id> first (always), then after the always-keys Arch:<A>:Lewd(:Warm) (exposed portraits, LewdLines), Arch:<A>:Race:<R>, Arch:<A> (70%). RefusalLines.PickCore: Unique section wins outright, Arch+Race weight 7, Arch 5. Bundled ArchGreeting/Idle/EyesUp/Refusal/ToneFeedback/Lewd/About + UniqueLines.
- Disposition (Disposition.cs): total = clamp(Standing + Temperament, -70, Ceiling) + court favour + Opinion, -100..100. Standing = 25*tanh(game/50) (neg 40; lore NPCs +-10). Temperament = warmth*3 + values (player INT/STR/PER/gold/legal/guild rank/level/piety/same race, +-8) + tastes (likes/dislikes vs player memberships and social-group rep, +-6), clamp +-15. Ceiling 20..30 per archetype (user). Lore NPCs: faction rep/3 counts as earned, capped by bond: stranger 0, in service (rep 10+) 10, sworn (knight of an order of the same region or rep 50+) 20, inner circle (sworn + rep 80+) 30. Opinion -80..70. Tester log line "[Test]   disposition N = unearned ...". "Hidden" tastes in the table = dislikes an NPC never voices (castle Jester vs nobility); no taste lines exist yet.
- v0.33.1: Lover notice no longer always: 0.35+0.3*intensity+(secondary StareTol-0.5)*0.6 (mild ~50%, strong ~80%, shy secondaries lower); shy secondary sometimes speaks with its own Notice voice (user: people differ, some are shy).

## v0.34.0 (2026-12-17, untested)
- NpcMenus.cs (build compiles 27 .cs): other mods' NPC menus open the conversation. When a popup appears within 1 s of gameplay (HUD on top) and the activation ray (centre, else mouse, else QuestMachine.LastNPCClicked within 4.5 m) hits a StaticNPC/MobilePersonNPC: DaggerfallListPickerWindow items, DaggerfallMessageBox buttons (box text = NPC line) or any other popup's Button fields/labelled buttons become service rows (ServiceEntry.Run / FromMenu). Vanilla-namespace windows other than list picker/message box are skipped; quest offers skipped. Picking closes the talk and runs the item/button; a follow-up menu it opens is absorbed too. Log lines "NPC menu ..." list type, assembly and choices (or fields when nothing usable). Setting General > AbsorbNpcMenus (on, both presets). Only checked when the top window changes; no patches.
- Empty Places/People/Things categories hidden (left menu and right tabs), the rest close up (ConversationLayout CategoryMask/RestackCategories).
- TODO PRE-RELEASE: public API for other mods to hook into CM (register menus/entries/lines). User 2026-12-17: save for later, implement before release.

## v0.34.1 (2026-12-17, untested)
- Tastes.cs (build compiles 28 .cs) + TasteLines.txt bundled: once per NPC per day (50%, rolled on its first answer of the day) the NPC remarks after an answer on the strongest of: archetype Likes/Dislikes groups the player is in (PlayerIn x intensity), Hidden groups only at disposition >= 50, valued traits (Clever/Strong/Charming/Rich/Poor/Lawful/Outlaw/Famous/Pious/SameRace from PlayerFactors; score |value*factor|/2 must beat 0.5). Keys [Taste:...] with :Arch:<Primary> first. Never Children/refusing. Log "Taste remark (...)". Setting Immersive > TasteRemarks (on, presets). Also bundled the writer's updated ArchGreetingLines/ArchEyesUpLines (new kinds Dodged, WalkOut, Curse, Spell, Drain, Warning, FinalWarning, ThroatCut, ThroatDodged).

## v0.34.2 (2026-12-17)
- Writer batch bundled: ArchIdle/ArchRefusal/ArchEyesUp/ArchGreeting at 20+ lines per archetype per section. No code change.

## v0.35.0 (2026-12-17, untested) -- disposition plan step A
- GuildKnowledge.cs (build compiles 29 .cs): NPCs only count guild memberships they know. Fellow members always. Public (Fighters, Mages, HolyOrder, Knightly): 35% + 10%/rank + 2%/level. Semi (Bards, Prostitutes/1300/512, unknown mod guilds): min(70%, 35% + 5%/rank), halved unless the NPC is commoner/underworld/mobile. Secret (Thieves = GeneralPopulace + faction 42 for fellowship, DB, Necromancers, Oblivion, Fey): seeded per NPC+guild roll vs clamp(12% + 2%/rank - Streetwise/600, 2%, 25%), x2 for underworld NPCs. Applied in Disposition.PlayerIn (Guild:/Temple/Deity:/Faction: member) and the guild-rank value f[5]; Tastes inherits it. Disposition log line ends with "knows your guilds: ...". Setting Immersive > GuildSecrecy.
- Diminishing Opinion gains: positive delta x (1 - 0.7*old/70) when old > 0, fraction rounded by chance, log "Opinion gain a -> b".
- Remaining plan steps: B faction feelings both ways + fear, C guild envy, D daily mood, E Personality +-10, F visible conditions.

## v0.35.1
- Re-bundled ArchEyesUpLines (5,542 lines, 20+ per archetype for every eyes-up kind).

## v0.35.2 (2026-12-17, untested) -- disposition plan step B
- FactionFeelings.cs + editable FactionFeelings.txt (build compiles 30 .cs). Rows "<NPC group> > <player group> = v": NPC groups Social:/Guild:/Deity:/Temple/Type:<FactionTypes>/Faction:<id>; player groups = PlayerIn keys (GuildSecrecy applies). Sum capped +-10 = Parts.Feel, added inside Unearned (still under the ceiling). NPCs never judge their own group. "Fear: <group> = s" (DB 1.0, Necromancers 0.6): Fear() = s x known x clamp01(0.4 + 0.12 rank), not for fellow members; Social.Tolerance +30*fear, Retaliation fear += 0.25*fear, HitScale x (1 - 0.6 fear). Never raises liking. Logged in the disposition line. Setting Immersive > FactionFeelings.

## v0.36.0 (2026-12-17, untested) -- Talk menu step 1 (spec mods/ConversationMode/topic-menu-design.md)
- ConversationLayout BuildRows now builds Row data first (src = listbox index, shown = label, full = spoken line), then Arrange(), then MakeRowButton. Clicks go through RowClicked(Row) and use row.src for the listbox.
- ShortTopics (Window, on): label = item.caption for real topics; About rows show the Normal-tone question as label; the tone line is still what gets asked.
- SmartTopicList (Window, on): OrganizationInfo rows (2+) collapse behind "What do you know about...?" (kind 2) which opens a sub-picker with "< Back" (kind 3); order Back, new, rest, org row, asked. New = key not listed before for this NPC this session (first meeting: each category's first listing is the baseline), marked "+ ". Any exception -> flat list + one warning.
- Re-bundled writer's ArchLewd/ArchToneFeedback/ArchAbout/TasteLines top-ups (20+ per archetype).

## v0.36.1 (2026-12-17, untested) -- Talk menu step 2
- New category "Ask" (catAsk / tabAsk, after Talk) holds the Expanded Talk rows; it presses the window's Talk list with askMode on, which hides the topic rows (BuildRows askOnly) and adds AddAboutRows. Talk no longer shows About rows. Hidden when AboutTalk is off or the NPC refuses. CategoryMask bits now Talk 1, Ask 2, Places 4, People 8, Things 16, Work 32.
- RememberCategory (Window, on): last category per NPC type (Social.Current SocialGroup + first guild group; "street" for mobiles) reopens at the next talk (ReopenCategory, waits for Social.Current up to 30 frames). Work is never auto-reopened (it starts the work request).

## v0.36.2
- Re-bundled ArchAboutLines (5,797 lines; About:Guild/Repeat/Exit/Curt Arch variants).

## v0.36.3 (2026-12-17, untested) -- Talk menu step 3
- TopicRelevance (Window, on), in Arrange: rows whose ListItem.npcKnowledgeAboutItem == DoesNotKnowAboutItem and that were asked are removed (vanilla resets knowledge per NPC). Relevance score for OrganizationInfo rows: NPC's own/related faction (IsFaction2RelatedToFaction1) +3, same faction type or guild group +1, player member +1; sorts inside each group (new / rest / asked), so the org sub-picker lists the NPC's own and kindred orgs first. Mood gates from the spec skipped (would hide vanilla categories by disposition; refused NPCs already restricted).

## v0.37.0 (2026-12-17, untested) Talk menu step 4: Social category + Persuade / Bribe / Intimidate
- New category Social between Ask and Places (left menu and right tabs). Mask bits now Talk 1, Ask 2, Social 4, Places 8, People 16, Things 32, Work 64 (BitWork = 6). Hidden when no act is open; if every act gets used while it is open, the menu returns to the categories. Uses the window's Talk list underneath with topic rows hidden (SetMode(ask, social)); rows kind 4 carry an Action. Remembered like the others ("Social").
- SocialActs.cs (new, build compiles 31 .cs). Each act once per NPC per day (per-session dictionaries, rolls seeded by NPC key + day + choice, so reloads give the same result).
  - Persuade: 3 rounds in the quest-offer slot (new ConversationLayout.BeginChoices for N rows; zero rows = busy). Approaches Admire (Etiquette), Joke (PER+Streetwise), Coerce (Streetwise+STR), Boast (PER+best fighting skill + level). Chance 0.30 + (skill-40)/120 + vanilla group tone mod + archetype pref*0.1 (ArchetypeTable "Persuade = Admire x, Joke x, Coerce x, Boast x" + seeded quirk +-0.6) + disposition/300 + ClassRespect/200 - 0.15 per repeat, -0.1 refused, clamp 5-90%. Crit = roll < chance/4 when pref >= 0. Score crit +2 / success +1 / fail -1; opinion score*2 (-6..+8). Won: refused NPC opens (Refused=false, alreadyRejectedOnce=false, stays open all day via TalkToNpc_Prefix), answer tier +1 (+2 at score 3+). Score <= -2: tier -1. "Never mind"/"Enough" row; goodbye mid-game still scores the rounds played (Social.TalkEnd).
  - Bribe (not for refused or Children): 3 sums (price x0.5/1/2, affordable only). Price by social group (15/40/30/120/25) x (1.4-Greed) x seeded 0.8-1.25 x (1+level/20). Greed from ArchetypeTable "Greed", +0.15 underworld, x0.3 honest (temple deity, knights, holy order). Accept: gold taken, notice line, opinion +2..+8, tier +1 (+2 at double price). Offended (honest or seeded): -6 + angry mood. Refused: -2.
  - Intimidate (not for refused or Children): power = (STR-50)/150 + (level-5)/40 + (Streetwise-30)/200 + 0.3*FactionFeelings.Fear vs Courage (ArchetypeTable "Courage", +0.2 fighters/knights/DB/underworld, +0.15 nobles, -0.1 commoners). Success: opinion -3, tier +2, [Intimidate:Scared] greeting for the rest of the day. Fail -5; Brave (courage > 0.65) -8 + angry mood. No crime/guard call in v1.
  - Answer tier = Harmony postfix TalkPatches.ReactionTier_Postfix on TalkManager.GetReactionToPlayer_0_1_2 (vanilla tone tier 0 brush-off / 1 plain / 2 helpful), lastToneIndex reset to -1 so it is re-read; the cached tone roll is untouched.
- Lines: SocialLines.txt now bundled ([Persuade:<A>:Open|Success|Fail|Crit], [Bribe:Offer|Accept|Refuse|Offended], [Intimidate:Open|Success|Fail|Brave|Scared]); variants through EyesUpHere.PickLine (Arch keys work). New optional key [Persuade:Result:Won|Lost|Even] (closing line). Plain fallbacks in code.
- Settings Immersive > Persuade / Bribe / Intimidate (on, both presets). Row skill tags only with SkillFeedback = Skill name.
- Log lines: "Persuade round", "Persuade over", "Bribe", "Intimidate", "Social act:".

## v0.38.0 (2026-12-17, untested) -- disposition plan step C: guild envy and rivalry
- GuildEnvy.cs (build compiles 32 .cs). Only fellow members: the NPC's faction chain (walk parents) holds a guild/order/temple the player is a member of (GuildManager.GetGuild(id).IsMember). NPC rank seeded per record key: base nobility 5 / scholars 3 / commoners 1 / else 2, + 0..4. Envy = ArchetypeTable "Envy" (new key; Ruler .9, Hero/Outlaw .6, Creator/Magician .5, Everyman/Lover/Jester .3, Explorer/Sage .2, Innocent/Caregiver .1) + seeded +-0.15.
- Part (Parts.Envy, inside Unearned under the ceiling, logged as "guild envy" + why "guild X: you rank a, they b, envy e -> v"): +3 fellowship; player above: -Envy*1.5 per rank, + (0.4-Envy)*1.5 per rank when Envy < .4; within one rank and Envy >= .5: -2 rivalry; player 3+ below: +(1-Envy)*1.5, -1 if Envy >= .6. Clamp +-8.
- Promotion: SocialNpcRecord.SeenRank (new saved field, -1 default) = player's rank at the last meeting; at talk start a rise moves Opinion +-2 per rank (max 2), - for Envy >= .5.
- Remarks after an answer (before taste remarks): promotion meeting -> [GuildRank:Promoted:Envy|Proud]; otherwise once a day 25%: [GuildRank:Envy|Admire] (player 2+ above), [GuildRank:Rival], [GuildRank:Senior] (player 3+ below). Sections read from TasteLines.txt (writer asked). Silent until the lines exist.
- Setting Immersive > GuildEnvy (on, both presets).

## v0.38.1 (2026-12-17)
- Writer social lines bundled: updated SocialLines.txt (no guard calls, Persuade:Result, more Open lines, Scared greetings) + new ArchSocialLines.txt (264 sections, [<Kind>:Arch:<A>] for all social NPC answers), loaded by SocialActs.Load.
- v0.38.2: writer GuildRank remarks bundled (TasteLines.txt, 78 sections).

## v0.38.3 (2026-12-17, untested) - user's 0.38 test notes
- Ask rows: no "+" (new-row marker only on kind 0 topic rows).
- "What do you know about...": organisations split into Guilds / Temples / Knightly orders / Others (kind 5 group rows, Back returns to groups).
- Coin sound (SoundClips.GoldPieces = CHACHING) on bribe accepted and retaliation fee/fine (SocialActs.Coin()).
- On-the-job NPCs (AboutTalk.OnTheJob: Red Lantern/Prostitutes indoors, NPC inside own faction/guild building, merchants in shop/tavern/bank/library) answer job/guild with [About:Role:Open:<Tone>] / [About:Guild:Open:<Tone>] (writer lines bundled) instead of Secretive.
- Guild join: NPC reacts to yes/no via GuildJoinLines.txt [GuildJoin:Accept|Decline:<Tone>] (file not written yet; code no-ops without it; add to dfmod.json when it arrives).
- Dodge pulse queued while the eyes-up pan/zoom runs (was silently skipped), 4 s timeout. Writer's Dodged "own it" lines bundled.
- Slap glitch: composite quad now uses the portrait camera's render matrices (not main camera at render time), so another mod's camera shake after our LateUpdate moves the portrait with the world.
- Guild "Get quest" (serviceButton, GuildServices.Quests) runs inside the conversation (TryQuestInConversation): serviceQuest owner joins offerFlow in step 3 (FlowOwner); accept reply popped without QuestPopupMessage_OnClose (would pop the talk window); GuildQuestListBox picker shown as choices; quest follow-up Yes/No prompts after any answered offer shown as Yes/No choices (was absorbed by NpcMenus = stuck Yes/No rows). Follow-up window 60 frames.
- GuildEnvy: Hero/Outlaw (any non-Ruler) at disposition 60+ ("Fond", close friend) admire your rank and are proud of promotions.

## v0.38.4 (2026-12-17, untested)
- "Get quest" froze (user): with Quest Offer Locations + Leave Guild, the offer box's handler belongs to QOL's own popup, so BoxBelongsTo failed and the box stayed hidden (ParentPanel disabled) with no cancel. Now in the serviceQuest flow the first Yes/No box is the offer whoever owns it; any unread box we hid is shown again after 1 s (hiddenBox watchdog), and "other prompts" are unhidden at once.

## v0.39.0 (2026-12-17, untested) - Ask path + Social merge (user)
- Left menu main: Social + Ask only. Talk merged into Social (Talk topics + social act rows first, kind 4 sorted with Back). CategoryMask: bit 0 (Talk) never set, Social (4) always. Tabs mode: Talk tab hidden, Social tab = merged list; Places/People/Things/Work tabs unchanged (no path wording there).
- Ask = path: catAsk "May I/Can I ask you about... / Tell me about..." -> step list (catAbout yourself / Places / People / Things / Work, worded by tone, CatPhrases) -> category list. Places groups worded "a pawn shop by the name of / named / the pawn shop called..." (Singular() maps the localized TalkManager group captions; General = place, Regional = special phrases). catBack shows the growing sentence (PathSentence, wraps; headerExtra moves topicArea/rail down).
- Tone lock: ToneLocked = left menu && askPath && !askedSinceNav; other tones grey (ColLocked) and ignore clicks. A question asked (item row, about row, Work) frees it; a step/group click or Back locks again. Back from a category returns to the step list, from the step list to the main menu.
- Remembered category Talk -> Social; Ask/Places/People/Things -> opens the Ask step list.
- Quest prompts (same build): a quest action's Yes/No box (Prompt, handler namespace DaggerfallWorkshop.Game.Questing) that opens straight from gameplay at an NPC is popped (TakeQuestPrompt in NpcMenus), the conversation opens and the box is pushed back as a flow (questBoxOwner) and shown in the answer slot as Yes/No. QuestMachine only ticks with deltaTime > 0, so while any flow waits for follow-ups (FlowOwner set, no offer pending) it is ticked by hand every 0.25 s; follow-up window 90 frames. "Get quest" at an active questor stays in the conversation and ticks for the quest's pending lines (owner = QuestMachine).

## v0.39.1 (2026-12-17, untested)
- Quest accept bug (Player.log 06:58): accepting showed the accept text box AND the quest's first Prompt (price) on top of it; the prompt was read first, then SayLines(accept text, null) overwrote speechDone, so its Yes/No never appeared; leaving declined it (quest failed). Fix: SayLines with done == null keeps a pending done; a Yes/No box with a buttonless flow box under it (UI stack via reflection) is set aside (deferredPrompt) until the text under it is said, then pushed back. Flow timeout waits for it; on talk end it is pushed back as the game's own box.
- Ask path: Work worded "work?" (Normal) / "any work you've got." (Blunt); no "+" new marks in the path; the window's "Previous list" row is hidden and the sentence header steps back one level inside a Places group (navBackIndex).
- Coin sound on any change of the player's gold during a conversation (and 2 s after), e.g. quest bets; Coin() deduped 0.3 s.

## v0.39.2 (2026-12-17, untested)
- Ask path Work: Polite "employment?", Normal "any jobs that need doing?", Blunt "any jobs going." (user rejected "work?" variants).
- First-talk freeze (Player.log 07:03:36): 2197 ms frame during WaysideDirectionsTalkWindow's first setup, which loads all 816 DFLocation overrides of region 17 ("Found DFLocation override" burst); CM used 2.5 ms. Only once per session. TypedLabel.SkipLostTime: frames longer than 0.15 s no longer count as typing time (greeting was already fully typed after the freeze: no mouth/voice).
- v0.39.3: quest services (guild Get quest, questButton) are a step of the Ask path in the left menu (catQuest, worded 'any duties I might take on for you? / any tasks you need done? / a job you'll pay for.'), hidden from the service rows/icons; the player's line is the whole sentence (ServiceEntry.SaidAs).
- v0.39.4: Ask path 'yourself?' step; about rows are fixed toned questions (AboutTalk.RowLines), said as shown.
- v0.39.5: Social loses Any news / Where am I / organisations; Ask path steps 'this place?', news, 'a certain organisation...' (org kinds worded 'a guild named...', header steps back). AskTalkItem asks a Talk-list item directly with the sentence.
- v0.39.6 (user): AbsorbServices + AbsorbNpcMenus PARKED: default off, off in both presets (exception to the on-by-default rule). Plan: services/NPC menus become steps of the Ask path instead of lower-left buttons.
- v0.39.7 (user): presets = Weeberfall (user's saved values + defaults for newer keys, services parked), Immersive (no portraits, all immersive on, DeadlyRetaliation off), Interface only (no portraits, no custom lines/immersive/AlwaysTalk/mood, vanilla NPC behaviour). Old 'No portraits' preset replaced. Social category hides when empty.
- v0.39.8 (user): Window > HideSmallPortraits (on, all presets): portraits under 256x256 never drawn (LitPanel.TooSmall); PortraitCheck problem 5 -> talk to the sprite with NoPortraitZoom after the 0.75 s check.
- v0.39.9 AUDIT (user asked for a deep run-through): all 88 settings read and gating code; all 27 line files bundled, loaded, identical to the writer's copies; no exceptions in the last two Player.logs. Fixes/optimisations: (1) portrait shadow gather (FindObjectsOfType<Renderer>) ran on EVERY portrait render since the render cache (frame-gap test) -> once per conversation (ConversationSerial). (2) CullShadowCasters: world objects outside the light->portrait cone are left out of the portrait render (shadow-map draws were most of the ~17 ms). (3) Lip-sync mouth changes no longer re-render the whole portrait: base image kept in baseRt, mouth-only refresh = Blit + mouth quad passes (mouth never takes world shadows). RenderDue returns 0/1/2. (4) MaxStale 0.25 -> 1 s. (5) DP click-setting sync once a second (was reflection every frame). (6) Ask-path counts/Social availability cached 0.25 s. (7) NpcMenus ignores mod windows built on vanilla game windows (a mod pause menu opened with Esc while facing an NPC was inspected). Tester log "Talk #N ended" now lists portrait renders full / mouth-only / reused.
- v0.39.10 (user: Red Lantern dancer said 'craftwork'): Role answers skip archetype pools unless their lines use %job/%ajob (AboutTalk.JobNoun); Arch Role lines named occupations of their own. Dancers (515) are on the job in Red Lantern halls (building faction 1300) and taverns. Writer asked to rewrite [About:Role:*:Arch:*] + Open Arch Role lines with %job and add Faction:Dancers role lines.
- v0.39.11 (user): org path worded 'the guilds and orders...' > 'the guilds... / the temples... / the knightly orders... / the other groups...' > name.

## v0.39.11 (2026-12-17)
- Writer's Role rewrite bundled: every [About:Role(:Open):*:Arch:<A>] line has %job/%ajob; 139 Who/Guild arch lines made job-neutral.
- [About:Role:*:Faction:Dancers] lines (AboutLines.txt): AboutTalk.Extras adds "Faction:Dancers" (always) for faction 515.
- Fill capitalises %job/%ajob at line or sentence start ("A dancer. Obviously.").

## v0.39.12 (2026-12-17)
- User: Persuade minigame removed from the Social menu. SocialActs.PersuadeMenu = false (const) keeps CanPersuade false; PersuadeGame, chance/round/finish maths and all Persuade lines stay for reuse in the question paths. Immersive > Persuade setting removed from modsettings + presets. Bribe/Intimidate unchanged. Refused NPCs (who only saw Persuade) now get no Social rows.

## v0.40.0 (2026-12-17, untested) Contextual Responses (spec research/social-minigame-ideas.md AA+AB)
- ContextualResponses.cs: events Deflect (vanilla tier-0 answer via ReactionTier_Postfix frame + QAPair, About Curt/Exit/Prying/secretive guild), Refused (greeting via TalkToNpc flag raised in Social.TalkStart, brush-offs), Bust/Hit/Penalty/Silent/Dismiss (Social.Retaliate). Rows appear in the offer slot after the NPC line (TickResponses), once per event (Deflect/Refused once per conversation). Dismiss holds the walk-out (TickWalkOut) up to 30 s; a win calls CancelWalkOut.
- Rows: Apologize (ApologyReasons.txt excuses, max 4 seeded, + plain; retries up to 3, 2nd+ "Pathetic" may Escalate), Bribe (3 prices x1.5 for a look except 512/1300, custom sum via DaggerfallInputMessageBox numeric; SocialActs.Bribe now has priceScale and Generous/Insulted), Intimidate (ThreatKind: Strength/Blade/Magic/Shadow/Guild/Rank/Fame; fail = Escalate hit/spell/curse + maybe dismiss), Smooth (Lantern/Kin/Charm/Courtly/Street; Persuade maths), Let it go. Sub-menus lock the tone (ConversationLayout.OfferToneLock).
- Peek events: bribe/threat/Lantern/Kin success = look allowed today (ContextualResponses.LookAllowed skips eyes-up checks) + LookBackDown (DP SetLower(true) + reframe).
- Outcomes via NpcDisposition.Adjust; Deflect win = answer tier +1 and AboutTalk.OpenUp (personal questions answered today); Refused win = SocialActs.Open.
- Lines: ContextLines.txt / ArchContextLines.txt (keys dialogue/ContextKeys.md; variant sections of all keys before plain ones), fallbacks built in + old SocialLines pools. Setting Immersive > ContextualResponses (Weeberfall/Immersive on, Interface only off).

## v0.40.1 (2026-12-17)
- Writer batch 1 bundled: ApologyReasons.txt (32 excuses), ContextLines.txt (apology rows/replies), ArchContextLines.txt (apology replies per archetype). No code change.
- v0.40.2: writer batch 2 (Bribe lines) bundled. No code change.
- v0.40.3: writer batch 3 (Intimidate lines) bundled. No code change.

## v0.41.0 (2026-12-17) -- the Web + response rows inside the normal menu (thread "Study in-mod knowledge graph for logic")
Study and decision: research/runtime-web-study.md, option B (user: "Go with B"). This thread owns the code files from v0.41.0 (handover from the build thread); the build thread only bundles writer batches.
- **Web.cs + Web.txt (new, bundled; loose StreamingAssets copy wins).** One condition engine for the whole mod (moved from ContextualResponses; ApologyReasons.txt format unchanged, gains the new conditions): player stats/skills/rep/memberships/portrait tags, NPC archetype/fears/social/guild/type/faction/deity/race/royal, memory flags/facts, the event (Peek, LookEvent, Event:, Severity, Tone:, Choice:) and named groups (Is:<Group>). Sections [Group:] [Sum:] [First:] [List:], rows `cond & cond = value` (+n add, xn multiply). Full condition list at the top of Web.txt.
- Ported to Web.txt with the exact v0.40 numbers (the old code stays as the fallback and as a parity check): groups Children, Lewd (1300/512), LooksWelcome, ShadowGuild (42/108), Sly, Honest, Tough, Royal; line flavours (LineFlavour, LewdFlavour); Eyes up Awareness, StareWelcome, PatienceScale, HitDamage; EtiquetteMod/StreetwiseMod tone tables; BribePrice, Greed, Courage, BribeLookPrice; responses Goodwill, LookChance, SmoothKinds (+ SmoothApproach / SmoothWinsLook / SmoothSkill / SmoothChance / SmoothBonus: a new smooth-talk way = rows in Web.txt + "Smooth:<Kind>" lines, no code).
- Parity log: with General > DebugLog on, a table that disagrees with the built-in v0.40 rule logs one "[ConversationMode] Web: ..." line per table and NPC. Talk start logs "[Test] Web: arch ..., groups ..." (what the Web sees). After a clean test round the built-in fallbacks can be deleted.
- Not ported yet (next steps): ThreatKind scoring, PersuadeChance/Intimidate/Retaliation.Assess core curves, ApologyChance lie rule, AboutTalk class nouns, GuildKnowledge ids.
- **Response rows (user 2026-12-17):** no longer a menu of their own. Left category menu: the leads (Apologize, Bribe, Intimidate, smooth-talk ways) are ADDED to the main menu under Social / Ask, in the normal row colour and width (topic rows widen and wrap). Apologize and Bribe open a step like the Ask path: the "< ..." header shows the sentence (e.g. "< Look, I'm sorry...") and steps back; tone locked inside a step. Tab layout: rows on top of the topic list, with a back row inside a step. Asking anything else (any row, Ask step, news, work) closes the moment (ContextualResponses.PlayerMovedOn from Social.Answer). "Let it go" only stays for a dismissal. Layout API: SetResponseRows(rows, lockTone, header, back) / ClearResponseRows / OnOtherChoice.

## v0.41.1-0.41.4 (2026-12-17)
- 0.41.1 (build thread): writer's Smooth talk lines repacked.
- 0.41.2: ContextualResponses.Find resolves firstKeys (per-kind / per-reason) completely before the event chain.
- 0.41.3: LitPanel.TooSmall no longer hides NPC Flat Replacer portraits (texture name "TFAC00I0.RCI_<id>"). Galasa Nadram (portrait 6916913, flat 182_45) has 221x221 Upper art; the 256 rule hid it and the mod talked to the sprite.
- 0.41.4 (user): Text > FontSize scales EVERY conversation label (menus, headers, buttons, info panel); RowH is a property max(9, ceil(7*FontSize)+2). Cause of the mixed sizes: FontSize 0.8 shrank only topic/response rows. SocialActs.StandingMenu = false hides the standing Bribe/Intimidate rows in Social (code + lines kept).
- Todo list: mods/ConversationMode/todo.md (owned by the build thread).

## v0.42.0 (2026-12-17, web conversion part 2, untested)
- Web.cs: values in [Sum] rows and [Best] scores can be formulas (numbers, number names, + - * / ( ), min, max, clamp, abs, trunc). New table kind [Best:<Name>] (word of the highest-scoring matching row). Callers pass their own numbers (vars: Used, Pref, Goodwill, Fit, Appeal, Lie, Temper, Seed, ArchTemper, Witnesses, TavernNight, ProfileRuthless, NpcDisposition, Guild, GuildRank, HearsMore, NpcUnderworld). New numbers: BestWeapon, BestFight, BestMagic, BestRank, EtiquetteMod, StreetwiseMod, LegalRep, ApologyTries, SmoothTries. New condition NpcOwnFaction:<id>.
- Ported (built-in value kept as fallback + parity log): [Best:ThreatKind], [Sum:IntimidatePower] (Choice = threat kind), [Sum:ThreatAnger] (Choice = Fail|Brave), [Sum:PersuadeChance] (Choice = Etiquette|Charm|Street|Force), [Sum:ApologyChance], [Sum:StareAnger] (Retaliation.Assess anger before clamp), [First:JobNoun], [First:RoleShort], [First:AboutStyle] (after [About:Styles]), [List:AboutExtras], [First:GuildVisibility], [Sum:GuildKnown].
- A threat kind added in Web.txt without built-in wording uses the Strength wording until "Intimidate:Threat:<Kind>" lines exist.
- Left in code by design: clamps, dice, RetaliationTable profiles, the response flow. Next: a clean test round (no "[ConversationMode] Web:" lines), then remove the duplicated built-in rules.

## v0.42.1 (2026-12-17, build thread, untested)
- Meta feed (user): ConversationLayout.Meta(text, colour) lists events on the right above the disposition (5 lines, newest lowest, fade after 10 s); HUD text when no conversation is open or Window > MetaFeed is off. Posted by Retaliation (fee/fine, slap/punch damage, dodge, spells/curses, drain, guards called), SocialActs bribe, the refund threat. Notice() now goes to the feed.
- "..." rule (user): rows that open a further menu never end in a bare "." (ConversationLayout.Lead): Ask "yourself...", contextual Apologize/Bribe leads (ResponseRow.Opens) and their step headers.
- Ask menu: removed the 3 px gap before the work/quest rows (user).
- Refund threat (user): after a Fee/Fine for staring (Penalty event, Retaliation.FeeToday), the Intimidate row becomes "give my gold back"; success refunds the gold (legal fines: Rank/Guild threats or a 65% extra roll; legal rep not restored). Keys Intimidate:Threat:Refund(:<Kind>):<Tone>, Intimidate:Success:Refund, Intimidate:Fail|Brave:Refund.

## v0.42.2 (2026-12-17, build thread)
Bundled the writer's Intimidate refund lines (ContextLines.txt, ArchContextLines.txt). No code change.

## v0.43.0 (2026-12-17, build thread, untested) -- contextual responses as SENTENCE PATHS
Plan: mods/ConversationMode/contextual-paths-plan.md (user-approved). Keys: dialogue/ContextKeys.md "v0.43 SENTENCE PATHS".
- Every response is a path like the Ask path: the lead row opens a step, the "< ..." header is the sentence so far, the last
  click speaks the joined sentence (ContextualResponses.JoinSentence: "..."/lower-case/digit start continues; a lead ending
  on or/and/but... continues; Intimidate leads are clauses so its completions always continue; tokens %address %gold
  %deity filled after joining).
- Apologize > up to 6 fitting excuses (best Fit first) + "make it up to you..." (bribe, purpose Silence) + plain sorry.
- Bribe (purpose Talk/Look/Fix/Silence) > "How does..." > prices inside the sentence / "a sum of my choosing..." (number
  box) | "Name your price" > NPC names SocialActs.NamedPrice > pay (SocialActs.BribeDeal, no roll) / decline. Honest NPCs
  are offended at the ask. A plain refusal allows one more, higher offer.
- Intimidate > one row per ContextualResponses.ThreatMeans (Strength/Blade/Magic/Shadow/Guild/Rank/Fame), each with
  MeansPower added in SocialActs.Intimidate. Refund lead after a fee/fine. Failure closes everything.
- Smooth talk > lead per kind > SmoothWays (Compliment/Common/Jest) weighed by SmoothWay (archetype). Fail = grey row; 2nd
  fail ends smooth talk + small escalation. A won look where looks are welcome (LooksWelcome or Lover) -> DpMood "Hap".
- Grey rows: ResponseRow.Grey (tried and failed). Pathetic (2nd failed apology) closes Apologize + Smooth; Offended closes
  Bribe + Smooth. Meta feed: "They let it go/let you look", "They are angrier", "They find you pathetic", "offended"...
- New Web.txt tables: [First:Address] [List:ThreatMeans] [Sum:ThreatMeansPower] [List:SmoothWays] [Sum:SmoothWay]
  [Sum:BribeNamePrice], groups FighterNpc, ShadowMember. New lines file ContextPathLines.txt (writer sample; full batches next).

## v0.43.1 (2026-12-17, web conversion part 3, untested)
- Web.cs: a formula name the engine doesn't know (e.g. Greed in [Sum:BribeNamePrice]) no longer drops the row. It counts as 0 unless the caller passes it, and is listed once at load ("formula names that only the calling feature provides"). In 0.43.0 that row was dropped, so bribe name-prices were 0x. New var names GREED, EXTRA.
- Web.txt (appended): Sum:PlayerRead, Sum:RaceSpot, Sum:RaceRead (0.42.4, now ported in Disposition.PlayerFactors and GlanceChecks.Affinity), Sum:Severity, Groups LanternTie/DibellaTie/AnyLookTie/LewdLookTie/BothLookTies/LookTie, Sum:MakeUp, Sum:FailCost, Sum:PatheticAnger, Sum:EscalationAnger, Sum:RefundFineFail, Sum:ThreatEnd.
- ContextualResponses.cs: Severity, LookTie, win make-up, fail cost, pathetic anger, escalations, refund fail and threat end now read those tables (old values kept as builtIn for the parity log).
- Left as constants: Escalate end-talk -6 and offended -6. Not built: one act pipeline, player-tag logging. Next: user test log with DebugLog on, fix any "[ConversationMode] Web:" mismatch, then remove the duplicated built-in rules.

## v0.43.2 (2026-12-17, build thread, untested) -- one menu list
User: "it should be one list that is generated by inheriting dialogue choices from other places". Cause: in the left menu the
main menu (Social, Ask) and the Ask step (yourself / places / people / things / news / orgs / work / tasks) were separate
fixed buttons stacked by StackLeftMenu with RowH spacing, while contextual responses and topics were rows of the topic
list (wrapping, RowGap, rail) pushed down by a SetHeaderExtra offset. Now ConversationLayout.MenuRows builds those menus as
kind-7 rows of the same list (AddMenuRows; the buttons only lend wording + action via buttonActs), responses follow the
categories, the category buttons stay disabled in left mode, the main menu list starts at the top. Also bundles the
writer's full v0.43 reply batch (ContextPathLines.txt, ~20k lines).

## v0.43.3 (2026-12-17, build thread, untested) -- THE SENTENCE RULE
User (twice): every player path is branches that, completed, form ONE sentence. Rule + line format: dialogue/ContextKeys.md
"THE SENTENCE RULE". JoinSentence now drops the trailing "..." and adds one space, never changes case (the writer writes
commas before the dots: "I'm so sorry, %address,..."); HeaderText shows ",..." as "...". Valid()/LeadValid() hide lines
that restart the lead (Sorry/Forgive/Look,/Fine.), hold two sentences, apologise again in an apology row, or start with a
capital other than I-words/%tokens/names; built-ins rewritten to the rule. Checker: tools/cm-sentence-check/check.py
(report dialogue/sentence-check.md); bundle line files only at 0 breaks. Writer is rewriting all player fragments + excuses.

## v0.43.4 (2026-12-17, build thread)
Bundled the writer's sentence-rule rewrite (ContextLines, ContextPathLines, ApologyReasons): sentence check 0 breaks. No code change.

## v0.43.5 (2026-12-17, build thread)
Bundled the writer's archetype top-up (ContextPathLines.txt, 20/tone/archetype on leads, Means, Amount): sentence check 0 breaks. No code change.

## v0.43.6 (2026-12-17, build thread, untested)
- Hairline at screen edges on some portraits: filled/anchored portraits sat exactly flush with the screen edge, so rounding plus the portrait's see-through border texel left a 1 px line. PortraitFocus.cs: EdgeOverscan 0.99 narrows the FOV 1% when the portrait is scaled up or anchored (not Upright); Skew halfH uses the same constant (was 0.995).

## v0.44.0 (2026-12-17, build thread, untested)
- Services in the dialogue (user: "integrating the lower buttons for services into dialogue, that never happened"). New ServiceTalk.cs (build compiles 35 .cs). The service popup stays hidden; in the left menu the main menu gets a lead "Could you..." ([Service:Lead:<Tone>]) after the Ask lead, opening a step with one row per service the NPC's popup really offers ([Service:<Kind>:<Tone>], kinds via ServiceEntry.Kind / ServiceKind()). The player says the whole sentence, the NPC answers ([Service:Reply:<Kind>:<Mood>] > [Service:Reply:<Mood>], variants incl. Arch), then RunService (old UseService tail) opens the service window via SayLines' done callback. Join, vanilla refusals (members only, rank, no spellbook...) and quests keep their in-conversation handling.
- Grudge: Refused (brush-off), Silent, or Npc.Dismissed > 0 today -> [Service:Refuse:<Mood>], no service.
- Rent a room is a sentence step: "rent me a room for..." ([Service:Room|RoomMore:<Tone>]) > "one night / two / three nights / a week / two weeks at %gold?" (vanilla CalculateRoomCost + CalculateTradePrice with the tavern's quality; knights free). Click pays (Meta "Paid N gold" + "Room rented for N days") and calls the tavern window's own RentRoom() by reflection (fields rentedRoom/daysToRent set first) so overriding mods still run. Replies Room:Done/Free/TooLong, NoGold. No number box any more.
- Lower-left service rows/icons are not built when CategoriesLeft (all services are in the list). Old layout (CategoriesLeft off) unchanged.
- Setting renamed AbsorbServices -> General > ServicesInDialogue, default ON and in all 3 presets (new key so saved settings don't keep the old parked "off"). AbsorbNpcMenus stays parked.
- Lines: ServiceLines.txt (writer, 3,839 lines) bundled and loaded into the ContextualResponses line table. check.py now reads it (Service leads, rows, end marks per tone, Room steps end "..."): 0 breaks.

## v0.44.1 (2026-12-17, build thread, untested)
- Bug (user, Player.log): Marone Laumont (no _Low portrait) opened with "eyes up here" + Bust responses. DP was in Lower mode (pitch/click) and Social's opening check ran on SocialDp.IsLower() alone; PortraitCheck only found "Lower asked but no _Low texture" 0.75 s later. SocialContext.Lower now also needs ConversationModeMain.LowerTextureShown() (PortraitCheck.cs: the talk window's portrait texture name contains "_Low"), so every Lower rule (busts, idle checks, Lower lines, contextual responses) needs a real Lower portrait. Note: the user's log showed v0.43.2 still installed at that time.

## v0.44.2 (2026-12-17, build thread, untested)
- User saw the vanilla armourer popup (Repair / Talk / Order Weapon / Sell Items). Cause 1: the game still ran v0.43.2 (services were parked off there). Cause 2 (fixed): buttons other mods add to a service popup (OrderService 1.1.1's "Order weapon") were never read. ConversationServices.AddModButtons: every other live Button field of the popup (named by its Label or field name, talk/exit skipped) plus labelled buttons found in its NativePanel become Kind "Custom" service rows ([Service:Custom:<Tone>] with %service).

## v0.44.3 (2026-12-17, web thread) -- built-in duplicates removed where the test logs were clean
- Two tester logs (0.42.3 and 0.43.2, DebugLog on, 5 talks: stares, busts, slaps, dodge, throw-out, bribe, intimidate, deflect) had zero "[ConversationMode] Web:" mismatch lines.
- Web.txt is now the ONLY rule for: Sum:StareAnger (Retaliation.Assess; the log breakdown now lists the Web.txt rows), Awareness, PatienceScale, Greed, Group:Honest, Courage, IntimidatePower, BribeNamePrice, Severity, ThreatAnger, ThreatEnd, HitDamage, PlayerRead. Web.NoBuiltIn (NaN) = no old value: no parity check, and the call's start value when the table is missing.
- Kept as fallback (not exercised in the logs): ApologyChance, SmoothChance, LookChance, Goodwill, MakeUp, FailCost, PatheticAnger, EscalationAnger, RefundFineFail, PersuadeChance, BribeLookPrice, StareWelcome, RaceSpot/RaceRead, GuildVisibility/GuildKnown, About tables, LineVariants/LineFlavour/LewdFlavour.
- Children checks keep their hard-coded faction 514 guard on purpose (a Web.txt edit must never make a child lewd-eligible).
- Finding (not fixed here): The Merchants (510) have ggroup 11, which DFU names GuildGroups.FightersGuild, so merchants count as fighters everywhere (job "fighter", group Tough/FighterNpc, glance "seasoned sellsword"). Seen on Berala Reinhardtsen in an alchemist. Handed to the build thread.

## v0.44.4 (2026-12-17, build thread, untested)
- Web thread found it in the user's log: The Merchants (faction 510) carry ggroup 11 (FightersGuild) in FACTION.TXT, so every shopkeeper counted as a fighter (job "fighter", Tough/FighterNpc groups, "a seasoned sellsword" glance). New Social.GGroup(FactionData) returns -1 for 510, like DFU's GuildManager.GetGuildGroup; used for SocialContext.GuildGroups and every direct ggroup read (AboutTalk, Archetypes, FactionFeelings, GuildKnowledge, GlanceChecks, ConversationLayout org grouping). The "Looks like:" label in glance lines is already stripped by AboutTalk.Plain before the panel shows it.

## v0.44.5 (2026-12-17, build thread, untested)
- User still got the armourer menu on v0.44.4. Player.log: "[Order Service] Replacing Shop Menu", window -> RepairOrderWindow. OrderService 1.1.1 pushes its own popup instead of DaggerfallMerchantRepairPopupWindow, so IsServicePopup never matched (no "Service popup" log line). Fix (ConversationServices.cs): IsModShopPopup accepts any DaggerfallPopupWindow (not talk/message/list/input boxes) that has a StaticNPC field and Button fields (cached per type, logged once "Popup <type> ... -> treated as a service popup"); PopupNpc finds the NPC by any StaticNPC field. AddModButtons skips talk/exit/close/cancel names and guesses Kind from the name (repair/sell/buy/identify/train; "order" = Custom).
- Saved settings still say AbsorbServices=True (old key); ServicesInDialogue is missing there so the default (on) applies.

## v0.45.0 (2026-12-17, build thread, untested)
- Race voice barks (user): setting Text > Voice = Off / Generic (the old clicks) / Race specific (default, all 3 presets; replaces the VoiceClicks toggle). New RaceBarks.cs (build compiles 37 .cs): one bark per word while a line types (min gap 0.14 s), per NPC pitch offset 0.92-1.08 from the NPC seed, the click melody at half strength; a one-vowel tag (FemO) is used for words whose first vowel matches, else random variants with no immediate repeat. Races/genders without barks keep the generic clicks.
- Sources: OblivionConversation\src\Voices\<Race>\ (Fem*/Male*/other = both). tools/cm-voices/sync_voices.py <Voices> <mod folder> converts them (ffmpeg, mono 22 kHz wav) to ConversationMode-InWorld\Voices\CMVoice_<Race>_<Female|Male|Any>_<Tag>.wav and rewrites the manifest's CMVoice_ entries. Runtime finds them by name in ModInfo.Files. First bark: Altmer FemO.

## v0.45.1 (2026-12-17, build thread, untested)
- User names barks gender + vocal sound (FemO, FemE, later more). RaceBarks.TagVowel: a tag's first vowel letter (Y=I) is its vowel, so FemAh/MaleEe2 work. Bundled Bosmer FemE (CMVoice_Bosmer_Female_E).

## v0.46.0 (2026-12-17, web thread, untested) -- full web conversion + self-test
- Built on 0.45.1 (RaceBarks etc. merged). Build compiles 38 .cs (+ WebSelfTest.cs). Changed: AboutTalk, Archetypes, ContextualResponses, Disposition, FactionFeelings, GlanceChecks, GuildEnvy, GuildKnowledge, IdleTalk, Retaliation, ServiceTalk, Social, SocialActs, Tastes, ToneFeedback, Web.cs, Web.txt, WebSelfTest.cs.
- Every remaining hard-coded rule now reads a Web.txt table, old value kept as parity fallback: eyes-up (Subtlety, CatchChance, StareWelcomeKin, StareTolerance, StartPatience, NoticeAgain, Tolerated, ActChance, SilentChance, NoticeVoice, ArchNotice/ShyVoice), consequences (BustRuthless/Tolerance/Dismiss, HitScale, ActionRuthless, WarningAllowed, ThrowOutChance, HurtFloor, DodgeChance, HitShare, PunchWinds, FeeAmount, ThroatDodge), bribes/threats (GreedStart, BribePriceFinal, BribeAccept, BribeOffended, CourageStart, IntimidateChance/Brave, PersuadePref, BribeStep), disposition (Standing, Ceiling, Unearned, Temperament, CourtBond/RepCap/Rep, DecaySteps, GainScale, OpinionMin/Max, MoodBand, DispositionWord/Vague, SocialRead), FeelingsTotal, FearRankScale, guild envy/knowledge, tastes, glances (ClassWeight/Respect, SmartScale, GlanceScore/Need, GateChance, LieSpot, GlanceKind), About (Guarded, Curt, PryLimit, GuildTruth), contextual odds (GoodwillTotal, ToneSkill, SmoothChanceTotal, LookChanceTotal, PatheticAt/End, SmoothTooHard, EscalateChance), sentence-path gating (Group:CanApologize/CanBribe/CanIntimidate/CanSmooth), services (First:ServiceMood, Group:ServiceGrudge), VariantChance (the 70%).
- ALL opinion changes go through one table [Sum:OpinionChange] (Choice = the reason key) via NpcDisposition.Change.
- ONE act pipeline: SocialActs.Try -> [Sum:ActOdds] (Choice = Apology|Smooth|Bribe|Intimidate) -> seeded roll -> log "[ConversationMode] Act ...". Outcomes share OpinionChange, MakeUp, FailCost, EscalateChance.
- Player tags logged: "[Test] Web player: ..." next to "[Test] Web: ..." at talk start (race, class, level, stats, skills, guild ranks, legal rep, gold, fatigue, health, night, disposition/opinion/busted, Lower tags).
- SELF-TEST: WebSelfTest.cs runs once after a save loads (4 s, HUD showing) when DebugLog is on, again whenever the build or Web.txt changes (PlayerPrefs ConversationMode.WebSelfTest). ~160 factions x 13 archetype cases x 3 player profiles (stats/skills set and restored). Logs one block "[ConversationMode] Web self-test: ... RESULT: CLEAN | N MISMATCH(ES)" with per-rule counts, examples, errors, and rules it didn't compare. Nothing is saved or shown.
- Stays in code on purpose: Children (514) guards, player settings (MaxRuthlessness, TempleBehaviour, IntelligenceGate, Bribe/Intimidate on), engine mechanics (spell effects, cooldowns, sounds, arrest, vanilla tone pass/fail, CanAccessService), archetype pick (ArchetypeTable.txt data).

## v0.46.1 (2026-12-17, web thread) -- self-test freeze fix
- User: the game froze on load with 0.46.0 (twice). Cause: WebSelfTest ran all ~6,000 synthetic NPCs in one frame, and its stamp was only saved at the end, so it ran again on every load. Now: 4 ms per frame in the background, only while the HUD shows; test mode, player stats, Social.Current and the log switch are restored after every slice; stamp saved at the start; lighter (matching excuses only, one tone per smooth way). Progress lines "Web self-test: 25% done".
- Player.log of 0.46.0 also showed 7 unknown Web.txt conditions: Used:, Pathetic, Offended, Silent (new heads missing from Web.KnownHeads; added with Tried, ThrowOut) and BribeTries (added to KnownNumbers).
- Comparisons now accept a formula on the left (Cnd.LhsEx), e.g. GateChance's "trunc((PER + INT)/2) >= 40", which before read as an unknown name = 0.
- Changed: Web.cs, WebSelfTest.cs, dfmod.json (0.46.1), dll.bytes, Build dfmod.

## v0.46.2 (2026-12-17, build thread, untested)
- Built on the web thread's 0.46.1. New voice barks bundled: Nord FemAR (vowel A), Redguard FemE. Now Altmer O, Bosmer E, Nord AR, Redguard E (all female).

## v0.46.3 (2026-12-17, build thread, untested)
- Bug (user): the services lead ("Hey, friend, will you...") did nothing. ContextualResponses.TickResponses clears any response rows every frame when no contextual event is active, so the services step was wiped the frame after it opened. New ConversationLayout.ServiceRows flag (set by ServiceTalk.ServiceStep, reset in ClearResponseRows) exempts it. The lead is only shown when the NPC has non-quest services.

## v0.46.3 (2026-12-17, web thread) -- faster self-test
- 0.46.2 test reached only 25% after several minutes of play (~130 ms per synthetic NPC). Now 4 archetype cases per faction (rotating, so all 12 + none still come up), one moment per event kind, 8 ms per frame: about a quarter of the work, twice the speed. Results so far are logged at 25/50/75% ("Web self-test (50% done, results so far): ...").
- Web.txt condition "Rep:Temple of Dibella >= 20" (faction name with spaces) was read as a formula and rejected since 0.46.1; Rep:/In: left sides are names again.
- Changed: Web.cs, WebSelfTest.cs, dfmod.json (0.46.3, keeps the 0.46.2 voices), dll.bytes, Build dfmod.

## v0.46.4 (2026-12-17, build thread)
- Same-minute collision: the web thread also shipped a 0.46.3 (Web.cs/WebSelfTest.cs) whose dll lacked the build thread's 0.46.3 services fix. 0.46.4 = both merged (web 0.46.3 + ServiceRows fix), rebuilt.

## v0.46.5 (2026-12-17, build thread)
- Re-bundled the user's updated Bosmer FemE bark. No code changes.

## v0.46.6 (2026-12-17, build thread, untested)
- Bug (user): talking to a portraitless NPC (e.g. HideSmallPortraits on) faded the sprite out and back in. The sprite fade ran during the zoom while PortraitCheck was still waiting its 0.75 s before deciding "talk to the sprite" (then RestoreNpc). Now the swap is held at the fade start while PortraitCheckPending (checkUntil >= 0), and slide-in portraits don't hide the sprite early while pending.

## v0.46.7 (2026-12-17, web thread) -- first self-test result
- First full self-test (0.46.5 log): 1092 synthetic NPCs, 401,688 rule calls, 14.7 s of work over 75 s. 33,187 mismatches, all in 4 rules; every other compared rule agreed. Causes: (1) GuildEnvyPart: the test passed 0 as the old value, and the table lacked the old rounding: new [Sum:] option "Round = yes"; old rule now GuildEnvy.PartBuiltIn. (2) PersuadeChance: old value compared before its 0.05-0.90 clamp (table clamps): now clamped first. (3) SmoothChance: the test mixed approach and kind (play always pairs Courtly 0 / Charm 1 / Street 2). (4) LineVariants: Archetypes.RaceKey ignored the test race for no-archetype NPCs.
- Crash talking to Berala (alchemist, 18:13): log ends after the talk opened, no managed exception; the self-test had finished minutes before. Not the web.
- Changed: Archetypes.cs, GuildEnvy.cs, SocialActs.cs, Web.cs, WebSelfTest.cs, Web.txt, dfmod.json (0.46.7), dll.bytes, Build dfmod.

## v0.46.8 (2026-12-17, build thread, untested)
- Alchemist freeze (Player.log ended right after Talk #7 opened, no exception, no Unity crash dump): a shop popup whose NPC was also a questor. The services path called TalkToStaticNPC, vanilla pushed the quest offer instead, our window-change handler caught it, and Order Service swapped the shop menu at the same moment. Hardening: every conversation open goes through ConversationModeMain.OpenTalk(npc, why), which skips when the talk window is already on the UI stack or one was opened this frame (logs "Conversation already open; not opening another"). OnUiWindowChange (ConversationQuests) ignores nested calls raised by its own Pop/Push.
- Bosmer FemE bark re-bundled. ServiceFollowUp.cs (global services follow-up, WIP) is NOT in this build; copy in project files InWorld/src/ServiceFollowUp.cs.wip.

## v0.47.0 (2026-12-17, build thread, untested) — global services follow-up
- User: "we needed a global services implementation". New ServiceFollowUp.cs (build list: after WebSelfTest.cs). RunService now calls BeginFollowUp; for 1.5 s the next window that appears is read generically in TickServices (before TickNpcMenus):
  - DaggerfallListPickerWindow and subclasses (tavern food, training skill list, OrderService weapon types, any mod's picker): a step "I'd like..." ([Service:Pick:Lead:<Tone>]) + one row per item ("short blades.", "ale for 2 gold."); the pick runs the list's own UseSelectedItem.
  - DaggerfallMessageBox with buttons (training price Yes/No, cure disease, summoning, any confirm): the NPC says the box text as the greeting, buttons are whole answers ([Service:Answer:<Yes|No|OK|Accept|Reject|Cancel>:<Tone>], built-in per tone).
  - Box without buttons (result text): the NPC says it; Goodbye closes the box.
  - Numeric DaggerfallInputMessageBox (donations, other mods' amounts): preset sums (gold 10/50/100/500/1000, else 1/2/3/5/10) + "an amount of my own..." which brings back the game's box.
  - Chains repeat (Yes -> skill list -> result). Full windows (trade, spellbook, makers, bank, travel map) are the service itself and log "Service follow-up: ... left alone"; free-text input boxes stay vanilla.
- New keys for the writer: [Service:Pick:Lead:<Tone>], [Service:Answer:<Button>:<Tone>], [Service:Which:<Mood>] (NPC line when a list opens with no text), optional [Service:Reply:<Mood>] after a pick.
- ServiceEntry.FollowUp; follow-up entries never show in the Services lead or the lower-left rows. FlavourGreeting returns FollowUpGreeting once.

## v0.47.1 (2026-12-17, build thread)
- Writer's v0.47 service keys bundled (ServiceLines.txt, check.py 0 breaks). Lower-case Pick leads ("if I may, I'd like...") get a capital when they open the sentence.

## v0.47.2 (2026-12-17, build thread, untested)
- Alchemist quest offer + shop menu stayed vanilla in the user's 0.46.8 test: the one-open-per-frame guard counted a TalkToStaticNPC that only pushed the quest offer. OpenTalk now only counts a real talk open. TickServices takes over a shop popup another mod swapped in, and reopens the conversation over a popup left without one (2 tries).
- Custom (mod) service rows: CustomPhrase noun phrase ("an order", "a weapon order", "the <label>"); "let me use"/"see to" Custom lines removed.
- Barks at click cadence (gap 0.6 x bark length, 0.055-0.12 s); sync_voices.py trims silence.

## v0.48.0 (2026-12-17, web thread): old rule copies removed

- Built on the build thread's 0.47.2 (ConversationServices, ServiceTalk, RaceBarks, ServiceLines, dfmod.json unchanged except ModVersion).
- The v0.46.8 self-test ran clean on the PC (1092 NPCs, 348,180 calls, 0 mismatches), so every rule it compared is now Web.txt only: the old C# formulas are deleted (16 files, about 500 lines removed). The full list is in research/web-rule-map.md, "v0.48.0 status".
- Rules the test could not reach (CourtRep, GlanceScore, SocialMind, LieSpot, NoticeAgain, EscalateChance, FailCost, MakeUp, Pathetic*, taste and remark chances...) keep the old value as a DebugLog "Web:" comparison. Delete those copies once play logs stay free of "Web:" lines.
- Child guard: Web.IsChild(c) = InChain(514) OR [Group:Children]; Web.txt can only widen it. Retaliation.CanHit keeps its own hard check. Used by ContextualResponses, IdleTalk, Social, SocialActs, Tastes.
- New Web helpers: Is(name, c, e, choice), FirstNumberOnly, ListOnly (no old value). NpcDisposition.Change / ChangeAmount lost their builtIn argument. GlanceChecks.ClassWeight now reads [Sum:ClassWeight]. JobNoun / Address fall back to "worker" / "friend" only if Web.txt has no match.
- WebSelfTest still runs once per new build/Web.txt stamp (DebugLog on); for the Web-only rules it is now a smoke test (errors only).
- Compiles clean (mcs, no errors; only pre-existing unused-local warnings in AboutTalk/ServiceFollowUp).

## v0.48.1 (2026-12-17, build thread, untested; on top of web 0.48.0)
- Services run under the open conversation (RunInPlace, ServiceFollowUp.cs): silent window-stack reorder by reflection, follow-up lists/boxes/amounts answered in the same conversation, full windows open over it and return to it. Fixes the armourer open/close/restart. Fallback: old close/reopen path.

## RULES UPDATE (2026-12-17, user): development now follows the Web rules. See DEV-RULES.md (next to this file, and in the PC OblivionConversation folder). Short form: every gameplay rule is a Web.txt row read via Web.cs, never new C# formulas; new features add tags + Web.txt rows + a self-test case; child safety, settings and engine mechanics stay in code; sentence-path, one-list, whole-web, ON-by-default and no-stage-direction rules apply to everything; rule map: research/web-rule-map.md.

## v0.48.2-0.48.3 (2026-12-17, build thread)
- 0.48.2 clean voice re-import; 0.48.3 Khajiit "Nya" barks + Text > NyaVoices (off): normal barks by default, Nya where a race has only Nya, Nya preferred when on.

## v0.48.4 (2026-12-17, build thread, untested)
- TesterLog off by default + presets. New service kinds from mod button labels (LeaveGuild, Commission, Travel, ... see PC HANDOFF), %label Custom rows, "Service kind Custom:" log. Grudge refusals name the reason via Web.txt [First:GrudgeReason] + [Service:Refuse:<Reason>:<Mood>].

## v0.48.5 (2026-12-17, build thread)
- Writer refusal lines bundled (reason keys + rewritten plain refusals, archetype versions).

## v0.48.6 (2026-12-17, untested)
- Voices (user, until further notice): every clip is ONE voice. RaceBarks picks one clip per NPC from its name seed ("voice|<key>") among its race/gender pool (Nya toggle still picks the pool) and uses only that clip at click cadence. Vowel-matched mixing kept dormant behind `const bool SpliceClips = false`.
- Sentence rule for menus built in code:
  - Main menu "Social" row is now a lead (SocialLeads: "I was hoping to hear what you know of..." / "What can you tell me about..." / "Tell me what you know about..."), also the "< ..." header inside Social.
  - Social topic rows and Ask-path item rows show caption + "?"/"?"/"." so they finish the header's sentence (vanilla question still asked).
  - Org "< Back" row -> "Let me ask about something else." / "Something else.".
  - Social act labels (dormant Persuade/standing Bribe/Intimidate) are leads; persuade "Never mind"/"Enough" -> "Never mind." / "That's enough for now."
  - Guild quest picker rows "I'll take the one called <quest>."; follow-up answers with unknown button labels end in ".".
  - New public `ConversationModeMain.MenuSay(name, tone, fallback, lead)` reads [Menu:<Name>:<Tone>] (keys used: Menu:Social, Menu:Back), else the built-in.

## v0.48.7 (2026-12-17, untested)
- Bundled the writer's hand rewrite: ContextPathLines.txt (all Path:* player fragments, arch player variants deleted, + Row:LetGo/Row:Back), ServiceLines.txt (player side), ApologyReasons.txt. check.py 0 breaks.
- Bribe: the Own row ("so how would my own offer of...") now sits beside the Ask row and runs straight into the Amount line after the number box (was Ask > Own).
- Row:Back read via Worded (ContextualResponses OpenStep, non-CategoriesLeft) and SvcSay (ServiceFollowUp "never mind" row). Follow-up own amount row "an amount of my own choosing...".
- AskLeads and CatPhrases now read [Menu:Ask:<Tone>] and [Menu:Ask:<Cat>:<Tone>] (Cat = Ask, Places, People, Things, Work, Quest, News, Where, Orgs) via MenuSay; MenuSay caches per NPC (headers call it every frame).
- (v0.48.7 cont.) Blunt Ask lead "What about...", every closing CatPhrase ends "?", Social rows end "?", 78 [Menu:Social|Back] sections bundled. Ask "yourself" is a lead ("yourself, such as..."); AboutTalk RowLines are continuations ("your name?"...); the said line is the whole sentence.
- v0.48.8: bundled the writer's [Menu:Ask:<Tone>] (5 base + 20/arch per tone) and [Menu:Ask:<Cat>:<Tone>] lines (ContextPathLines.txt). Lines only.

## v0.49.0 (2026-12-17, untested): retry a refused question (user)
- A Deflect (refused question: vanilla tier-0 answer, About Curt/Exit/secretive/prying) now carries Ev.Retry = re-ask THAT question. Vanilla: same TalkManager list item via GetAnswerText with ContextualResponses.ForceAnswer (ReactionTier postfix lifts tier to >= 1), shown as a new Q/A pair. About: AboutTalk.ForceOnce bypasses the guard, prying limit and secretive guild lie.
- Deflect rows: ONE lead "I hear you, but..." (Path:Retry:Lead) > Path:Retry:Plea (apology odds via Web.txt [Sum:RetryPlea], own number Apology) / Path:Retry:Bribe (> the normal Talk bribe ask/amount/own rows) / Path:Retry:Threat (> threat means). No plain Apologize, no smooth talk for Deflect.
- A won retry: NPC accept reply (Retry:Accept or the act's own accept line) then the answer to that question. No SetBonus/OpenUp for Deflect (SetBonus returns while a Deflect is Active). Lost plea: Retry:Refuse.
- One retry chain per question per conversation (retriedThisTalk); Deflect rows are no longer once-per-talk. Dropping it (asking anything else) closes the moment; the question stays refused; asking it again in the same talk gives no new retry rows.
- Web.txt: [Group:CanRetry] (Event:Deflect), [Sum:RetryPlea]; self-test cases added.
- v0.49.1: bundled writer's retry lines (Path:Retry:*, Retry:Accept/Refuse) and the free-pass fix in Bribe:Accept/Generous + Intimidate:Success lines (ContextPathLines, ContextLines, ArchContextLines, SocialLines, ArchSocialLines). Lines only.
- v0.49.2: PortraitCheck.HasLowArt: a Lower click on an NPC with no _Low art at all (e.g. Storbarda Hilsen, RCI_6916926) frames the Upper spot at once and tells DP SetLower(false). Before, DP showed the Upper picture inside the Lower framing for ~1 s (its see-through bottom over the zoomed sprite = 'transparent lower portrait').
- v0.49.3: meta feed labels are kept while the NPC talks (KeepWhileTalking), so notices show the moment they land; feed centred vertically on the right (FeedBottomY = 100 + (FeedMax-1)*RowH/2).

## v0.50.0 (2026-12-17, untested): demand choice
- User: a fee/fine is a choice, with consequences. Retaliation.Fee() no longer takes gold when Immersive > DemandChoice (on, all presets) is on: it opens Retaliation.OpenDemand, shows "Demands N gold"/"Fine of N gold" in the meta feed and the NPC says [Demand:Fee|Fine] (ContextPathLines).
- Contextual row "Path:Demand:Lead[:Fine]" opens DemandMenu: Pay (if affordable), Haggle (half; [Sum:DemandHaggle], [Sum:DemandHaggleShare], fail may offend: [Sum:DemandHaggleOffend] + escalation), Call it out (non-fines, [Group:CanCallOut], [Sum:DemandCallOut]), Refuse. Apology/Smooth/Intimidate wins also drop the demand (replies [Demand:Waived:<how>(:Fine):<Mood>]). Bribe hidden while a demand is open; Smooth hidden for fines; LetGo hidden.
- Refusing, leaving the moment or ending the talk = ContextualResponses.DemandConsequences: Web [First:DemandRefuse] (Choice Refuse|Ignored) -> Guards / Hit / ThrowOut / Warning / Spell / Grudge (anything not possible = Grudge). Fines also cost LegalLoss x [Sum:DemandRefuseLegal]. Opinion keys DemandPaid/Haggled/HaggleOffended/CalledOut/Refused/Ignored in [Sum:OpinionChange].
- Replies [Demand:<Key>(:Fine):<Mood>(:Arch:<A>)] from the writer (end of ContextPathLines.txt, check.py 0 breaks). ThrowOut replies carry {eject}. Self-test cases added for every new rule.

## v0.50.1 (2026-12-17, untested): bug scan
- Rows clickable but not lit (user): BuildRows' main-menu and response-only branches returned without stamping aboutShown/socialShown, so a mark left from a path (e.g. leaving Ask) rebuilt the list every frame; fresh buttons never get MouseOverComponent before our colouring, but DFU still clicks them in their own Update. BuildRows now stamps every value SyncRows compares. Hover now uses a live hit test (ConversationLayout.Over: row Rectangle vs this frame's mouse, custom/retro mouse aware) for rows, offers, history, services, catBack. One-time log "Rows rebuilt every frame: ..." if a list ever churns again.
- Demand: a fee/fine that comes with a dismissal (or whose moment can't show) is paid at once as before (Raise). A demand left open because the NPC itself ended the talk (escalation/dismissal) lapses into a grudge (LapseDemand) instead of a second punishment + an Ignored line nobody hears.

## v0.50.2 (2026-12-17, untested): NPC strength, slap vs punch, scold-and-end
- Before: no NPC strength existed; damage = [Sum:HitShare] x [Sum:HitDamage] (only Lewd x0.5); punch only when the RetaliationTable profile said Hit = Punch (guards, fighters...), so slaps dominated; [Sum:ThrowOutChance] was 0.65-0.85 in every shop/tavern, so dismissals almost always threw out.
- New Web [Sum:NpcStrength] (gender, race, guild, underworld, tough, archetype, royal, NpcSeed spread; 10..100). [Sum:HitDamage] x NpcStrength/50.
- New Web [Sum:PunchChance] (own number ProfilePunch): women lean slap, men punch; Orc/Nord women, strong, tough, Outlaw punch more; Lover/Caregiver/lewd slap more. Retaliation.Punches(c, r) rolls it; HitStyle setting still forces.
- [Sum:ThrowOutChance] lowered (0.20-0.45 shops, 0.10-0.25 temples) with archetype/tough/disposition/repeat-offender modifiers: most dismissals now just scold and end the talk (existing Dismiss lines). Self-test cases PunchChance, NpcStrength.

## v0.50.3 (2026-12-17): bundled writer update of EyesUpLines/ArchEyesUpLines (26 base Dismiss scoldings, +10 per archetype, no "leave" orders, gender-neutral Punch/Slap). No code change.

## v0.50.4 (2026-12-17): user named the feature family "Second chances" (contextual apologize/bribe/threaten/smooth talk/retry/demand). Setting Immersive > SecondChances (old key ContextualResponses still read first; presets renamed), log lines "[ConversationMode] Second chances: ...". Code class stays ContextualResponses.

## v0.51.0 (2026-12-17, untested): recognition greetings + name-known gating (user-approved steps 1-2, spec section AE)
- Recognition.cs (build compiles it): the first greeting of a willing static NPC met before may be a [Recognize:<Band>(:<When>)(:<Mood>)] line (RecognitionLines.txt, writer, 543 sections) through EyesUpHere.PickLine variants. Hooked in FlavourGreeting after ScaredGreeting. Street NPCs never. Runs before Social.TalkStart, so it reads the record before this meeting (TimesMet = meetings before) and builds its own context with the new Social.FillContext (shared with TalkStart).
- Web: [First:Recognition] (MetBefore, DaysAway<=60 -> Stranger|Unsure|Seen|Familiar|Regular), [First:RecognitionWhen] (Today|Recent|Long), [Sum:RecognitionChance] (seeded roll per NPC/day), [Sum:RecognitionWhenChance] (writer: When lines only half the time so race/social/children Band:Mood variants are heard). Self-test cases added. Log "[ConversationMode] Recognition: ...". Setting Immersive > Recognition (on, all presets).
- Name gating: RefusalLines.ReadLines (every line loader) drops lines containing %pcn / %pcf / %name and logs "Name gating: N line(s) in <file> ...". Vanilla game text with %pcn is NOT touched yet (that is the later HidePlayerName step). No player-equipment/disguise condition exists in Web yet, so disguise doesn't lower recognition.

## v0.51.1 (2026-12-17): warped Upper portraits fixed (user: "all upper portraits seem warped now")
- Cause: InWorldPortrait.SetComposite took the composite quad's normal from the ray through the screen centre (ndc 0,0). With the Upright framing's vertical lens shift (most Upper spots, -0.2 to -0.4 tan) that ray is not the view axis, so the full-screen composite quad leaned back ~18 deg and the whole portrait render was keystoned (top squeezed, bottom enlarged; measured pixel size 4.9 px at the face vs 6.5 px at the hips on RCI_6916903). Lower spots are Level (no shift), so they looked fine.
- Fix: normal = the view's real forward axis (inverse view matrix * (0,0,-1)). Corners still on the same rays, so placement is unchanged; the quad is now parallel to the image plane (affine texture mapping).

## v0.51.2 (2026-12-17, untested): TONE RULE (user: "tone ALWAYS plays a part")
- Web.txt [Sum:ToneFit] (NPC's taste for Polite/Normal/Blunt by social group, archetype, fears, disposition, Tough; + half the tone's skill) is added to every act in [Sum:ActOdds] (Apology, Smooth, Bribe, Intimidate, Haggle, CallOut). ActOdds Min 0 / Max 0.95.
- Own Tone: rows in BribeAccept, BribeOffended, IntimidateChance, IntimidateBrave, ThreatAnger (blunt lands harder, angers more), SmoothWay, SmoothChanceTotal (Courtly<->Polite, Street<->Blunt), DemandHaggle, DemandHaggleOffend, DemandCallOut, LookChanceTotal, PryLimit, new [Sum:AboutGuard] (tone tips [Group:AboutGuarded] for sensitive Ask questions).
- Code: ConversationModeMain.CurTone() (internal) passed at every act call site (SocialActs.Try/BribeAccept/BribeOffends/Intimidate, SmoothChance, LookChance, AboutTalk.Guarded/PryLimit). IntimidateChance/IntimidateBrave now Web-only (no builtIn parity).
- Replies that notice the tone: ContextualResponses.Reply tries "<key>:Tone:<Polite|Normal|Blunt>" for each first key and "<what>:Tone:<T>" first, on a [Sum:ToneReplyChance] roll (0.6). Writer keys.
- Self-test: ToneFit x 3 tones x 6 acts, AboutGuard, IntimidateChance/Brave, ThreatAnger, BribeAccept/Offended, PryLimit per tone. Demand self-test calls now NoBuiltIn.
- Rule added to DEV-RULES.md (7) and research/web-rule-map.md section 5 "Tone".

## v0.51.3 (2026-12-17): bundled the writer's tone-aware replies (end of ContextLines.txt [<what>:Tone:<T>], 54 sections; ArchContextLines.txt [<what>:Tone:<T>:Arch:<A>], 648 sections; all 18 Reply whats). Arch suffix after the tone matches Find (variants are appended to the key). check.py 0 breaks.

## 0.52.0-0.53.3 (built on branch unattended-dev, merged 2026-12-18)

Work done while the user was away (from 2026-12-17 evening). **Nothing here has been tested in game.** Main stays the
known-good v0.51.3; merge only after a test run. No release tags from this branch.

## 0.52.0 (untested)
- **Tone in line variants.** New literal step `Tone` in Web.txt [List:LineVariants] (after Arch): any line kind
  accepts `[<Kind>:Tone:<Polite|Normal|Blunt>]` (the tone the player speaks in now). Writer lines added for About
  answers (57 sections, AboutLines.txt) and generic service replies (9 sections, ServiceLines.txt).
- **Tone in services.** [First:ServiceMood] gets tone rows (blunt asking sours nobles / rulers / the insolence-averse;
  polite asking softens a mildly cold NPC). New [Sum:ServiceRefuseTone]: proud or easily insulted NPCs who already
  dislike you refuse a service asked for bluntly (reason "Rude", [Service:Refuse:Rude:<Mood>], built-in fallbacks).
- **Fix: Retry replies.** The writer's `[Retry:Accept|Refuse:<Mood>]` sections (and their Arch / Race variants) were
  never looked up (the code asked for `Retry:Accept` without the mood), so the built-in "Oh, very well." always played.
  Now asked with the mood first. Includes the writer's new hand-written Arch voices (72 sections) and Race variants
  (Retry and Demand:Fee|Fine, 72 sections).
- **Khajiit player speech** (user todo item; setting Immersive > KhajiitSpeech, on, in all presets). A Khajiit player's
  own dialogue rows, the sentence header and the said line use "this one" in the third person ("This one is so sorry",
  "May this one ask you about...", "let this one make it up to you"). Vanilla topic names are untouched. Pure text
  rules in src/KhajiitSpeech.cs; tools/khajiit_speech_test runs them over sample lines (mono). Reviewed over the 2,500
  player lines in the line files. Note: the planner listed this as "wait for the user"; it is only on this branch,
  turn the setting off or drop the commit if it is not wanted yet.
- Self-test: ServiceRefuseTone, ServiceMood per tone and mood, Khajiit speech smoke call.

## 0.53.0 (untested)
- **Fix: rude-tone service refusal.** 0.52.0's `Rude = Rude` row in [First:GrudgeReason] tested a condition that does
  not exist, so the Web always answered "None" and the rude refusal never played. Now `Rude = Sum:ServiceRefuseTone >= 1`.
- **Writer batches 4-5.** ContextPathLines: 1,080 [Demand:<reply>(:Fine):<Mood>:Arch:<A>] sections replaced with
  archetype-voiced versions (Settle / Yield / Deny / Punish groups; ThrowOut lines keep {eject} first; the 24 demand
  opening sections unchanged). ServiceLines: [Service:Refuse:Rude:<Mood>] (8 lines each). ArchContextLines: 648
  [<what>:Tone:<T>:Arch:<A>] sections replaced (archetype remark on the tone + the base reply; %gold kept).
- **Town talk groundwork** (src/TownTalk.cs, setting Immersive > TownGossip, on, in all presets). Nothing visible yet;
  it is the plumbing the planned name/gossip features read (player-name-design.md 4, 7, 13).
  - Town size: [First:TownSize] (None / Hamlet / Small / Medium / Large) from the location's building count and type.
    Web condition `TownSize:<word>`, numbers `TownBuildings`, `TownType`.
  - Notable acts: every opinion-change reason (NpcDisposition.Change), every retaliation outcome (`Retaliation<Outcome>`)
    and being thrown out are offered to the town. [Sum:ActSeverity] (Choice = the act; who it was with; town size)
    decides how loud; 0 = not gossip. Acts with children are never recorded.
  - Store: one record per town in the Immersive save data, weights decay per day ([Sum:GossipDecay] 0.8, forgotten below
    [Sum:GossipForget]), capped ([Sum:GossipMaxActs] 12 per town, [Sum:GossipMaxTowns] 24). Acts at
    [Sum:GossipRegionSeverity] (9) or louder are also kept region wide.
  - Reading: numbers `TownHeat`, `TownHeard` (x [Sum:GossipReach] per NPC: merchants/underworld/Jester/Caregiver hear
    more, nobles/scholars/Sage less, small places more), `TownAct:<Act>`.
  - Tester log (when on) prints "Town talk: <act> +<weight> at <place>".
- **Typed name entry helper** (src/TextEntry.cs, unused): the vanilla input box as a text box for the future
  "(Lie) My name is..." row. Name rules: [Sum:TypedNameMax] (20) characters, letters/spaces/apostrophes/hyphens, not
  empty, not the NPC's own name.
- Self-test: TownSize, GossipReach, TownHeard, ActSeverity for 22 acts, TypedNameMax, a typed-name clean-up call.
- Skipped on purpose: Wealth/Afraid/Bored glance lines (the info panel rule since v0.23.3 is identity only, no
  "Seems"/mood lines; wiring them would break it). Room-rent title card: the nights step is already in the dialogue
  since 0.44; what is left needs an in-game look at which vanilla box still shows.

## 0.53.1 (untested)
- **Slow-frame log without the tester log.** In the 3 seconds after a talk opens or closes, any slow frame (over 70 ms,
  or the mod itself over 15 ms) is written to Player.log with the mod's step times ("Slow frame ..."). Nothing is
  written on smooth frames, so it costs nothing in normal play. Purpose: measure where open/close time goes before
  moving per-NPC work to doors/transitions (user mantra: no save bloat, no lag).

## 0.53.2 (untested)
- **PLAYER-DIALOGUE-RULES.md** (user baseline, 2026-12-18) added to docs/ and as DEV-RULES item 0.
- **Service item pickers follow rule 2.4.** The final row is a written line with the item in it
  ([Service:Pick:Item:<Tone>], writer: "the %item%price, please.") instead of the bare label. Samples:
  "I'd be grateful for the ale for 2 gold, if you please." / "I'll take the room for 1 day for 10 gold, please." /
  "Get me the short blades, now."
- **Rule 2.3 fix (writer):** the 36 old [Row:Apologize|ApologizeAgain|LetGo:...] sections in ContextLines.txt had two
  sentences per row; rewritten (Apologize rows are leads ending ",...", LetGo rows one sentence).

## 0.53.3 (untested)
- **Bark pitch span per clip group** (user 2026-12-18). Web.txt [Sum:BarkPitchSpan], Choice = <Race>_<Gender>_<tag
  without digits>, scales how far a race bark's pitch moves from 1.0 (the NPC's own offset 0.92-1.08 and the question
  melody). Khajiit_Female_Nya = 0.2 (about 0.98-1.02), every other group 1 (unchanged). Self-test case added.
