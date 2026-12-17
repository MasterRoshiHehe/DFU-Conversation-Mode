# Oblivion-style conversation mode for DFU: feasibility study

Verdict: feasible, medium effort, low-to-moderate risk. Recommended: build the full mode as a replacement window class, and ship the compact view as a layout setting of the same window rather than a separate mod.

Based on a read of the DFU engine source (master) and the DynamicPortraits (DP) mod source. Nothing has been run in game.

## 1. How talk works in the engine

- Click path: `PlayerActivate.ActivateStaticNPC / ActivateMobileNPC` -> `TalkManager.TalkToStaticNPC / TalkToMobileNPC` -> `TalkToNpc()` -> `DaggerfallUI.UIManager.PushWindow(DaggerfallUI.Instance.TalkWindow)`.
- All the talk logic (topics, greeting, reaction rolls, quest answers, notebook copy) lives in `TalkManager` and in `DaggerfallTalkWindow`. `TalkManager` calls into the window instance for `SetNPCPortrait`, `UpdateNameNPC` and others, and `DaggerfallUI.Instance.TalkWindow` is typed as `DaggerfallTalkWindow`.
- The window is a `DaggerfallPopupWindow`. Its `Draw()` draws the previous window (HUD) first, so the 3D world and HUD stay visible behind it. `ScreenDimColor` is forced to clear. Vanilla only blocks the world with an opaque 320x200 `mainPanel` (background image TALK01I0.IMG). If we never add that panel, the world shows through. A semi-transparent look is simply `Panel.BackgroundColor` with alpha.
- `PauseWhileOpened` is true: `UserInterfaceManager.AddWindow` calls `GameManager.PauseGame(true)`, so `Time.timeScale = 0` and `InputManager.IsPaused = true`. Anything animated by us (zoom, fades) must use `Time.unscaledDeltaTime`. DP already does this.
- `UIWindowFactory.RegisterCustomUIWindow(UIWindowType.Talk, typeof(MyTalkWindow))` is the official swap point. It also calls `ReinstantiatePersistentWindowInstances`, so `DaggerfallUI.Instance.TalkWindow` becomes our class. Our class must derive from `DaggerfallTalkWindow`.
- `TalkManager` exposes the current partner: `StaticNPC` (lastTargetStaticNPC) and `MobileNPC` (lastTargetMobileNPC). This is how we find the sprite to hide.

## 2. Feasibility per feature

**Window replacement / transparent UI: yes.**
Subclass `DaggerfallTalkWindow`, override `Setup()` and build our own panel layout. The fields are `protected` (`listboxTopic`, `listboxConversation`, buttons, scrollbars, `panelPortrait`, `labelNameNPC`), so we can reuse the vanilla logic by re-parenting and repositioning those components, instead of rewriting the topic and answer code. Option A (recommended): reuse the vanilla widgets, new layout, skip the background image, add semi-transparent dark panels, and restyle the text. Option B: write a fresh window that talks to `TalkManager` directly. This is much more work and breaks more mods.
Note: `Setup()` hard-codes the 320x200 reference space and many coordinates, so the layout work is mostly tedious positioning and testing at several resolutions and UI scales.

**Camera zoom: yes, with caveats.**
Simplest and safest: tween `Camera.fieldOfView` (main camera) from the settings FOV to about 0.6x on push, and back on pop, using unscaled time. No player movement, no collision or trigger side effects, and `StartGameBehaviour` only sets FOV once at start. Optional: rotate the camera (`PlayerMouseLook` yaw/pitch) to centre the NPC's head. I did not verify how `PlayerMouseLook` stores its rotation state, so test it on a prototype. Do not translate the player transform while paused.
Restore the FOV on pop, on `CancelWindow`, on scene or save-load teardown, and in a safety net in `Update()` (see risks).

**Hide the NPC sprite: yes.**
Static NPC is a GameObject with `StaticNPC` plus a `DaggerfallBillboard` and `MeshRenderer`. Mobile NPC has a `MobilePersonBillboard` on a child. Set `MeshRenderer.enabled = false` on push, true on pop. The billboard code already treats a disabled renderer as not visible and skips rotation, so this is a supported state. Only hide the renderer, never the GameObject or the collider (activation raycasts and quest logic use them).

**Portrait with DynamicPortraits: yes, needs a small contract change in DP.**
DP patches `DaggerfallTalkWindow.SetNPCPortrait` with a Harmony postfix. A subclass that calls `base.SetNPCPortrait()` still triggers it. DP already supports a subclass (it patches `ADTalkWindow` from Advanced Dialogue the same way), so there is precedent. The problems:
1. DP finds the portrait panel by a size/position heuristic (`FindPortraitPanel`: 40-120 x 60-140, aspect 0.6-1.6, position relative to window root). A custom layout can silently fail it. Fix: let DP find a panel with a known `Tag`, for example `"DynamicPortraitTarget"`, before falling back to the heuristic. The small edit is in your own mod.
2. DP requires `UIManager.TopWindow == currentTalkWindow`, otherwise it tears down. Our window stays top, so fine.
3. DP's `_Low` variant decision uses camera pitch and NPC distance, evaluated in `OnPortraitSet`, which runs before `PushWindow`. So the zoom/aim must start after push (in `OnPush`/first `Update`) or DP will see a changed pitch. Keep that order.
4. The 5 fps frame rate (FrameTime 0.2) and reaction overlays (`_Win`/`_Los`) work on whatever panel DP is handed, so a larger "close-up" portrait just needs a larger panel (DP uses `StretchToFill`).
With no DP installed, the vanilla portrait texture goes into our panel via the vanilla `SetNPCPortrait`.

## 3. Risks

| Risk | Severity | Notes / mitigation |
|---|---|---|
| Other mods that replace the talk window (Advanced Dialogue / ADTalkWindow, other UI mods) | High | Only one class can be registered for `UIWindowType.Talk`; last loaded wins. Mitigate: load order notes, detect and log a conflict, offer a setting to disable. Make our class tolerant of being subclassed. |
| Other mods that Harmony-patch `DaggerfallTalkWindow` members (DP, Advanced Dialogue) | Medium | Keep the vanilla method names and call `base` in overrides so postfixes still fire. |
| Sprite stays hidden after an abnormal exit (exception in `Setup`, quest popup, death, load game while talking) | Medium | Restore in `OnPop`, in `Dispose`/scene unload, and via a watchdog that re-enables the stored renderer whenever `TopWindow != this`. Null-check (NPC may be destroyed). |
| FOV stuck zoomed | Medium | Same watchdog; store the original FOV from `DaggerfallUnity.Settings.FieldOfView` or the camera at push time. |
| Input / pause: window pauses the game, `InputManager.IsPaused`, Esc/back handling | Low | Inherited from the popup base. Do not change `PauseWhileOpen`. Keep `CancelWindow` behaviour. Controller/keyboard navigation of lists may need checking since vanilla relies on mouse focus. |
| Save / quest / talk logic | Low | We do not touch `TalkManager`; we only change presentation. Quest-offer windows (`QuestOffer`) are a separate `UIWindowType` and keep the vanilla look (consider a later pass). Guild-service talk buttons call into the same window class via the Talk type, so they still work. |
| Layout at odd resolutions / UI scales; text-fit; localisation | Medium | Test 16:9, 21:9, 4:3, and the "scaled UI" settings. |
| First-person weapon / HUD overlapping the overlay | Low | `PauseGame(true, hideHUD: true)` option; or draw above HUD. |
| Interiors/dungeon NPCs with extra lighting/shadow billboards | Low | Shadows are children renderers; hide the child `MeshRenderer`s too (`GetComponentsInChildren`). |
| Camera look-at jitter if rotating `PlayerMouseLook` while paused | Medium | Skip rotation in v1; use FOV only. |

## 4. Fallback: compact view

The same `DaggerfallTalkWindow` subclass with no zoom, no sprite hiding, and a smaller transparent layout at the bottom or side of the screen. It shares ~70% of the code with the full mode (layout, restyle, DP panel tag). Recommend building it as a setting (`Mode: Cinematic / Compact / Vanilla`) so the user can pick and so a problem with the zoom never blocks the UI work.

## 5. Task breakdown (rough, in order)

1. Project skeleton: mod `.dfmod.json`, `Init` hook, `RegisterCustomUIWindow(Talk, ...)`, settings (mode, FOV factor, opacity). ~0.5 day
2. Window skeleton: subclass, `Setup()` without the background, re-parent vanilla widgets into a transparent layout, name label, conversation and topic lists. ~2-3 days
3. Compact layout variant. ~1 day
4. Camera: FOV tween on unscaled time, restore watchdog. ~0.5 day
5. Hide/restore NPC sprite (static + mobile, children), with the watchdog. ~0.5 day
6. Portrait: big portrait panel with a DP `Tag`; DP patch to prefer the tag (small edit to DynamicPortraitsMain.cs). ~0.5 day
7. Styling pass (fonts, colours, fade in/out, optional name plate). ~1-2 days
8. Compat testing: with and without DP, with Advanced Dialogue, controller, resolutions, quest offers, death/load mid-talk. ~2 days
9. Docs and dfmod packaging via the existing tooling. ~0.5 day

Total roughly 8-11 working days for a polished version. A prototype of steps 1, 2 (minimal), 4, 5 would take 1-2 days and answers the open questions below.

## 6. Open questions to answer in a prototype

- Does `PlayerMouseLook` allow a clean camera aim at the NPC head while paused?
- Is the FOV tween visible while `Time.timeScale == 0`? (Camera rendering is not paused, so it should be.)
- Are the vanilla widgets usable when moved out of `mainPanel` (focus, scrollbar hooks)?
- Which windows are pushed on top of Talk (message boxes, quest popup)? They must still draw on top of ours.

## Recommendation

Go ahead. Build in this order: a prototype (window swap + FOV zoom + sprite hide), then the compact layout, then styling and DP integration. Add a small `Tag`-based lookup to DynamicPortraits first, since it unblocks the portrait part and is a few lines in a mod you control. Use Sonnet-class threads for layout work; reserve a stronger model for the `PlayerMouseLook` and Harmony compatibility questions if they get hairy.

---

## Addendum: Advanced Dialogue compatibility (v0.3.3 analysed)

Source: `F:\Moddings\DFU\OblivionConversation\src\advanced dialogue.dfmod` (compiled DLL only, no .cs source). I read its type and method metadata and its strings. I did not decompile the method bodies.

What it is:
- `ADTalkWindow : DaggerfallTalkWindow` is registered with `UIWindowFactory.RegisterCustomUIWindow(UIWindowType.Talk, ...)`. It overrides about 40 members (`Setup`, `SetupButtons`, `OnPush`, `OnPop`, `Update`, `SetNPCPortrait`, `UpdateNameNPC`, topic list, scrollbars and so on). Its `Setup` loads the same vanilla images (TALK01I0/02I0/03I0.IMG), so it is a near-copy of the vanilla window with its own filter-based dialogue logic.
- It has optional dependencies on "hidden map locations" and "uncannyui". `uncannyui` is another UI mod that may also touch the talk window, so it needs checking.

Consequence for the design: a second `RegisterCustomUIWindow(Talk)` would fight AD (last loaded wins, and the loser's logic disappears). That makes a replacement window the wrong approach if AD must work.

**Revised recommendation: overlay controller, no window registration.**
- A mod `MonoBehaviour` watches `DaggerfallUI.UIManager.TopWindow`. When it is a `DaggerfallTalkWindow` (vanilla or AD, since AD derives from it), start the conversation mode.
- Zoom (FOV tween) and sprite hide/restore need nothing from the window class, so they work with any talk window.
- Restyle after the window's own `Setup`: reach the protected widgets of the base class by reflection (`mainPanel`, `panelPortrait`, lists, buttons). AD inherits the same fields, so one code path serves both. Drop the `mainPanel` background image, add a semi-transparent backdrop panel, and reposition or scale as needed. Run it once when the window first becomes top and `isSetup` is true.
- DP keeps working unchanged: its postfixes on `SetNPCPortrait` already cover both the vanilla and AD classes. We only hand DP the portrait panel (the `Tag` change).
- Load order then barely matters, because we never replace anything. We only need to run after `uncannyui` if it restyles the same widgets.

Cost and open points:
- Restyling by reflection is more fragile than owning the layout. If a widget's position is reset each frame by AD (e.g. `UpdateScrollBars*`), we need a per-frame fix-up. Check this in the prototype.
- Unknown: whether scaling `mainPanel` also scales its children in DFU's panel system. If not, we reposition children individually.
- Unknown: what `uncannyui` changes. Needs its `.dfmod` for the same metadata check.
- Fallback if the reflection approach proves too fragile: ship our own window only when AD is not installed, and run the overlay controller mode when it is.

Prototype scope is now: overlay controller + FOV zoom + sprite hide + a reflection restyle of the vanilla window, then re-test with AD.

### Addendum 2: Advanced Dialogue source read (github.com/drcarademono/advanced-dialogue)

Confirmed from `ADDialogue.cs` and `ADTalkWindow.cs` (2,872 lines):
- `ADDialogue.Init` calls `UIWindowFactory.RegisterCustomUIWindow(UIWindowType.Talk, typeof(ADTalkWindow))`, with no setting to turn the window off. It uses no Harmony. It also checks for the Climates & Calories mod.
- `ADTalkWindow.Setup()` is a copy of the vanilla one: same `mainPanel` (320x200, TALK01I0.IMG background), `panelPortrait` added to `NativePanel` at (119,65) 64x64, same lists and scrollbars, same protected fields. Because it derives from `DaggerfallTalkWindow`, the overlay controller approach works for both.
- Both windows (vanilla and AD) sample their button highlight and grayed-out colours from pixels of the background image at Setup, and the category buttons and tone checkboxes are drawn as part of that background image. So the buttons have no labels of their own.

What that means for the look:
- **Cheap skin (compatible with AD and others):** keep the 320x200 layout and bake an alpha-reduced copy of the background texture (the texture is readable) into `mainPanel.BackgroundTexture` after Setup. The layout stays vanilla, with a see-through backdrop over the zoomed world. Low risk, small code.
- **Full redesign (a bar of text options at the bottom, a large portrait):** the baked-in button art means we have to draw the button captions ourselves. That is real UI work and is where AD and uncannyui conflicts would show up. Do this as a later phase, optionally only when the active talk window is vanilla or AD (the two we have source for).
- Revised prototype: controller + FOV zoom + sprite hide + alpha-baked background, then judge the look.
- `uncannyui` is still unchecked; AD's source has no reference to it, so it is likely only a texture or style mod (needs confirming).
