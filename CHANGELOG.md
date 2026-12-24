# Changelog

Condensed from [docs/development-log.md](docs/development-log.md), which has the per-version detail.

## 0.99.56 (2026-12-24)
- Walkers, enemies and creatures face the player when clicked (replaces 0.99.55). Untested in game.

## 0.99.55 (2026-12-24)
- Walking NPCs turn to their front idle frame when clicked. Untested in game.

## 0.99.54 (2026-12-24)
- Summary of 0.99.52 - 0.99.54: hands changes (0.99.52), ModStandIn.cs for modded menus (0.99.53), touch-invite and double-down rows no longer wiped (0.99.54). Untested in game.

## 0.99.51 (2026-12-24)
- Game music mute: fade filter, finds the Dynamic Music mod's player; MinigameMusic and GameMemory changes. Untested in game.

## 0.99.50 (2026-12-24)
- Fix: NVorbis StreamDecoder threw on every read under Unity's Span; OggAudio.cs updated. Untested in game.

## 0.99.49 (2026-12-24)
- A.S.S. scene music references: own tracks (CM) or vanilla songs (Song). Untested in game.

## 0.99.48 (2026-12-23)
- Summary of 0.99.46 - 0.99.48: settings restructure, Peek music ring buffer, quick replies stay open while a left sub menu is open; music files carry title/artist tags. Untested in game.

## 0.99.45 (2026-12-23)
- The game's music is muted under any Conversation Mode music (GameMusicMute.cs). Untested in game.

## 0.99.44 (2026-12-23)
- OGG support for A.S.S. sounds (OggAudio.cs, bundled NVorbis), Touch wobble pitched by size tags, minigame music (MinigameMusic.cs), new settings Text > MusicStyle and Text > CustomMusic. Untested in game.

## 0.99.40 (2026-12-23)
- Text-only: prisoner overhaul lines (TouchLines, SpaceLines, AskRepeatLines).

## 0.99.39 (2026-12-23)
- Service icons removed: services are always text rows (ServiceIcons setting, ServiceIcons.cs and the CMService_* images are gone).
- Source synced with 0.99.34 - 0.99.38 from other threads (A.S.S. view: Ass.cs, AssView.cs, and related changes). Untested in game.

## 0.99.33 (2026-12-23)
Summary of 0.86.7 - 0.99.33. All of these builds are untested in game.
- Touch (0.99.5 - 0.99.29, Touch.cs): an open-hand mode in Interact; a click is a Tap, a hold is a Squeeze, with a squeeze sound (0.99.11) and a warp of the portrait under the fingers (0.99.15, shaped by the body mask from 0.99.21). Hands grow with zoom (0.99.7). Quest NPCs are protected. The portrait animation pauses while touching (0.99.26, needs Dynamic Portraits 1.14.0). Touch on a zoomed Lower portrait now hits the right spot, and the idle hand can leave the right edge (0.99.29).
- Body masks (0.99.16 - 0.99.21, BodyMask.cs): painted Breasts / Butt / Crotch masks, read from the NPC sidecar json (0.99.17) with BodyMask_*.png as a fallback, decide which part a touch lands on.
- Double down (0.99.22, DoubleDown.cs): after an Enjoy, Tease, Flinch or Slap reaction the player can push their luck.
- Touch invites (0.99.27, TouchInvite.cs): NPCs may offer a touch: free, for a price (Red Lantern) or as an offering to Dibella's temple, with haggle, tease and decline rows. Accepting opens a timed window and switches to the Lower view (0.99.29).
- Role Prisoner (0.99.27 - 0.99.29): sidecar Role Prisoner, with lines by place (castle, prison, stronghold, lair, crypt, cave, ruin, Red Lantern, town, outside).
- Activity tag (0.99.30): sidecar Activity (Standing, Sitting, Dancing, BentOver and adult acts) and SecondPerson (Male / Female) open their own line keys and greetings; adult words never apply to children.
- NPC sidecar json (0.99.14 - 0.99.30, NpcSidecar.cs): CM keys live in StreamingAssets/ConversationMode/<NPCFR json name>, shared with Dynamic Portraits and the Weeberfall censor; the censor asks CM for the censored chance per NPC (CensorWeb.cs).
- Also: holidays (0.88, Holidays.cs), cure talk (0.91, CureTalk.cs), a performance pass (0.92), quick replies, lower pose, sentence split, sound and subtitle styles, faces, threat fists, and large NPC and player line batches (TouchLines, TouchInviteLines/Rows, DoubleDownLines/Rows, IdleWebLines, BanterRows, HolidayLines/Rows, CureLines and more).

## 0.86.6 (2026-12-21)
Summary of 0.78.2 - 0.86.6, written from the version comments in the sources (no handoff file covers these versions).
- Peek and money choices (0.84.0 - 0.86.3, Peek.cs, FistsDeal.cs): ask an NPC to let you look, pay or haggle (0.85.1), and raise your fists at a price or right after a refusal; Red Lantern workers sell the look and tolerate free looks less (0.85.8); gold is shown on every transaction (0.84.4).
- Training in the conversation (0.85.0 - 0.86.1, Training.cs): skills are listed and trained inside the talk, Roleplay and Realism prices are followed (0.85.5), capped skills are listed with a "can't train you further" answer, hovered rows show one meta line (0.85.11 - 0.86.2).
- Creature voice profiles (0.82.0, CreatureVoice.cs) and tone-styled NPC subtitles (0.83.0, SubtitleStyle.cs); Redguard and Dunmer voices pitched higher (0.85.3 - 0.85.7); keyboard hotkeys (0.85.3, Hotkeys settings section, on).
- Witnesses: line of sight and hearing per NPC, "heard, not seen" (0.80.0); relation to the victim and avenge / approve reactions (0.81.0).
- Day mood: Grumpy, Cheerful, Hurried or Tired shifts second chances a little (0.79.0, DayMood.cs); a bonded NPC may lightly bring up a key memory when you are slow to answer (0.79.1, Moments.cs).
- Skimpy Lower-portrait clothing tag opens its own line keys (0.78.2 - 0.78.3, SkimpyLines.txt); Vampire and other tag-only races (0.81.2).
- Advanced Dialogue topics get their own menu category (0.81.1); a refusing NPC can still be asked about itself and may keep its name (0.81.3); donation and temple follow-ups fixed (0.79.2 - 0.79.3); selected talk icon no longer looks greyed (0.79.4); menus switch without a blink (0.82.1 - 0.82.3).
- 0.86.4 - 0.86.6: final fixes and line files (TrainAskLines, PeekLines, PeekAskLines, DayMoodLines, MemoryIdleLines, WitnessHeardLines, WitnessAvengeLines, SecondChanceWebLines, ToneFeedbackWebLines).
## 0.78.1 (2026-12-20)
- Creature races: the NPCFR `Race:<Key>` tag (set in the Weeberfall editor, list in Web.txt `[List:CreatureRaces]`) makes daedra, ghosts, spriggans and the like talk as their own race: they keep their name-bank voice, show at a glance, have no race prejudice by default and get age-neutral lines (`[Ageless]`).
- 0.78.0: Weeberfall Censored look support: `PortraitFocusCen`, `PortraitTagsCen` and `MouthOverlayCen` keys for a record's censored portrait, and the look switch is followed live.

## 0.77.20 (2026-12-20)
- 0.77.14-0.77.20, fixes found by CM Auto Test runs 3 and 4: a lasting angry face after a dismissal stays; a new talk starts its idle escalation from the beginning; a one-word name said in an answer is the First form; winning any Second-chances row in a talk that opened with a refusal lifts the refusal (0.77.18); the Ask path always shows the organisation-kind step and lists organisations under `[First:OrgKind]` (0.77.19).
- 0.77.13 (API 6): fake Lower portrait, `PortraitState` and `MouthState` readers; 0.77.12 (API 5): `Ask` and `ForceRoll`; hidden-value log lines only with the tester log on.
- CM Auto Test 0.8.3 (already on main).

## 0.77.8 (2026-12-20)
- CMTest API 3: `Stare` (one forced eyes-up check) and `IdleNow` (fire the next idle stage) for CM Auto Test 0.5.0, which gains outdoor and scenario runs.
- An accepted apology now counts as a gentle deed that lifts a child's warning (`[List:ChildWarnLiftKinds]` had no live source).
- 0.77.7: General > OwnLogFile is ON by default (CM-log.txt next to Player.log).

## 0.77.6 (2026-12-20)
- CMTest API 2: `PickedKeys`, `State()`, `RaiseFists()`, `Zoom()`, `Moment()` for the optional CM Auto Test (CMTest.cs is now part of the mod; CM Auto Test 0.4.x walks menus and presses each service).
- Last of the 0.77 series: Harmony guard (0.77.0: uses Daggerfall.Harmony's copy, lists every 0Harmony copy in Player.log, re-checks that CM's patches are still in place), own log file (General > OwnLogFile, off by default: CM-log.txt next to Player.log), scene cache (0.77.0: lights, statics and billboards scanned in slices after door transitions, then slowly, so no per-frame world scans).

## 0.69.0 - 0.76.1 (2026-12-20): the foundation systems
- Notable-act event stream (0.69.0). NPCs never state a number for their age, only a vague, evasive or teasing answer (0.69.2); being fined by Red Lantern workers counts for less (0.69.3).
- What name an NPC gives: revealed-name record (0.70.0). Trust score (0.71.0). Invisible player tags and a persistent news queue (0.72.0).
- Long-term NPC memory: key memories sway second chances, grudges and absence (0.74.0). The ripple: how news of the player spreads, plus child-warning marks (0.75.0). Witness reactions (0.76.0). Area opinion, so good deeds are talked about too (0.76.1).

## 0.61.0 - 0.68.x (2026-12-19)
- Services: after a service that opened the inventory or a window, the talk returns cleanly (0.62.0). Interact mode, step 1: raised fists, punches, guards escalate (0.63.0 - 0.67.15), with InteractLines.txt (5,373 lines).
- Age tag: NPCFR `NpcTags` Child/Young/Adult/Mature/Elderly, age stretched per race (0.65.0). Race prejudice remarks (0.66.0). Voice age ranges per voice pack (0.68.x).
- 0.67.x: crash fix for the first voice bark (raw WAV `.bytes`, clips made at prewarm); repeat-question system (AskRepeat, `[Sum:AskRepeatPatience]`; stage 3 answers "..."); "What did I do?" second-chances row; services close only on hatred; one opinion gain per tone per NPC per day; opinion drops show an angry mood and the Dynamic Portraits reaction; per-save game memory (GameMemory.cs); raised-fists apology.
- Data: new line files AgeLines, AreaLines, AskRepeatLines, ChildWarnLines, DonationLines, InnLines, InteractLines, MemoryLines, NameLines, PrejudiceLines, ServiceDoneLines, WhyLines, WitnessLines; Vignette.cs removed (vignette was scrapped in 0.60.x).
## 0.60.8 (2026-12-18)
- Freeze watchdog (always on, memory only): if no frame finishes for 4 s during a conversation, Player.log gets "FREEZE WATCH ... Stuck in: <step>" with the last breadcrumbs, to find a tester's hard freeze.

## 0.60.7 (2026-12-18)
- "Earlier today" brush-off lines ([Earlier:*] in RefusalLines.txt, 360 lines: base, 12 archetypes, children, social groups, races, guilds).

## 0.60.6 (2026-12-18)
- Second chances: a random brush-off at the greeting offers no Apology (only smooth talk, bribe and threats). Apology needs a cause the player knows: a mark left in this conversation (TalkCause) or the NPC saying the brush-off is about earlier today ([Earlier:*] refusal lines, EarlierSaid). Per-NPC net opinion change today is kept in memory only (never saved).
- Opening on Lower: [Sum:LookOpenGrace] 2.5 s grace before the first "eyes up here" check; looking up within it means no check.

## 0.60.5 (2026-12-18)
- Mood notices ("They are angrier", "offended", "pathetic", "won't forget this") removed; instead the disposition value glows red/green and shakes left-right (worse) or up-down (better). Setting Window > DispositionFeedback, [Sum:DispFeedbackTime]/[Sum:DispFeedbackShake].

## 0.60.2 - 0.60.4 (2026-12-18)
- Talk and View buttons each select their own mode (View no longer toggles). View controls (zoom, pan, flick) do nothing in Talk mode; the zoom is kept.

## 0.59.8 - 0.60.1 (2026-12-18)
- Anchored Lower portraits can be looked at toward the opposite side while the anchored edge stays put.
- Vignette scrapped (settings removed). Box backgrounds parked and off.

## 0.59.7 (2026-12-18)
- Zoom switch keeps the same view on the new portrait (no ease back to fit, which read as "zooms out, then in again").

## 0.59.6 (2026-12-18)
- Vignette: no longer drawn into the portrait picture (the portrait camera also drew it, so it sat in front of the portrait); own quad from this frame's camera, so it no longer lags.

## 0.59.5 (2026-12-18)
- An NPC reaction to looking (look check line, eyes-up, personal-space step back/warn/dismiss) switches View back to Talk before the line, so menus and controls come back. Logged as "Mode strip: back to Talk (...)".

## 0.59.4 (2026-12-18)
- A fast drag that pans the view is never a flick; a flick only counts when the drag could not pan (at the edge that way, or not zoomed in).

## 0.59.3 (2026-12-18)
- Vignette rebuilt on the portrait composite itself (same mesh, layer and timing, queue 3999); on by default again.
- Box backgrounds off by default.
- Zoom switch: the 0.59.1 pinned-quad crossfade is gone; instead the whole picture is snapshotted and faded out as one image over [Sum:LookSwitchFade] 0.3 s.

## 0.59.2 (2026-12-18)
- Portrait look respects the portrait's anchor: a left/right (or top/bottom) anchored portrait never pans away from its anchored edge.

## 0.59.1 (2026-12-18)
- Zoom switch crossfades: the old picture is pinned, wrong frames are held back until the new portrait is ready, then the old one fades out over 0.35 s.

## 0.59.0 (2026-12-18)
- Box backgrounds placed with the panel's own scale and margins (0.58.9 drew stray black boxes and lines); empty rows don't count; one log line per box.

## 0.58.9 (2026-12-18)
- Box backgrounds (Window > BoxBackgrounds, BoxBackgroundStrength 0.45): dark see-through boxes behind the rows, NPC line, tone, info, notices, name and history. Replaces the vignette, which is now off by default.

## 0.58.8 (2026-12-18)
- Portrait-look flick uses the bust ("eyes up here") pan itself: flick up = that pan without the NPC's reaction, flick down = the same pan reversed. The look check after a flick down runs once the pan arrives.

## 0.58.7 (2026-12-18)
- Portrait look works on portraits anchored to the left side: only the menu rows and buttons block zoom/pan, not the whole topic column.

## 0.58.6 (2026-12-18)
- The right-side notice feed is cleared when a new conversation opens (notices from the last NPC no longer carry over).

## 0.58.5 (2026-12-18)
- Back on Upper (flick up or zoom out), the Upper portrait is fitted afresh: the Lower picture's solid-edge Fill-screen size no longer sticks to it.

## 0.58.4 (2026-12-18)
- Vignette redrawn as a command buffer on the main camera (before transparents), so it sits under the portraits and actually shows.
- Zoom switch to Lower: most of the view inside the Lower spot + zoomed to about its scale ([Sum:LookSwitchSize]); switch back by zooming out needs 0.5 cover (was 0.85).
- Logs: every Lower/Upper switch check, and the portrait state (all slots) 0.3 s and 1.5 s after a flick or switch.

## 0.58.3 (2026-12-18)
- Fix (user): mouse clicks skip lines again; only in View mode (where the mouse is for looking) clicks don't skip, keys still do.

## 0.58.2 (2026-12-18)
- Fix: panning and zooming onto the Lower area never switched (the wide screen showed more than the square portrait, so the overlap stayed under the threshold); only the part showing the portrait counts now.
- Flick up is now a plain reframe to the Upper portrait (like the flick down), not the "eyes up" bust pan.
- Fix: a see-through square where the Lower portrait was after switching back (the faded pinned copy); the zoom switch no longer pins a copy.

## 0.58.1 (2026-12-18)
- Writer: full personal-space lines (SpaceLines.txt, 1,444 lines: moods, tones, races, children, Red Lantern, 21 per archetype per kind) and 8 "Space" apology excuses.
- Red Lantern / Prostitutes always get their work-minded space lines (ahead of archetype variants).

## 0.58.0 (2026-12-18)
- Zoom switch reworked (user): Upper -> Lower happens when the view has been moved (drag) and zoomed (wheel) to where the Lower portrait fits ([Sum:LookSwitchFit] overlap 0.7), and it is a smooth transition: the old picture is pinned and fades while the view eases to the new portrait's fit ([Sum:LookSwitchTime] 0.45 s). Wheel out at fit on Lower returns to Upper the same way, ending at the Upper fit (fixes Upper staying at the Lower zoom).
- Personal space (user spec research/personal-space-spec.md): zooming in on any portrait from [Sum:SpaceZoomStart] 1.5x may be noticed ([Sum:SpaceCatch]: zoom, time held close, earlier reactions, tone, archetype, race manner, awareness, opinion, nobility/royals). Reactions escalate by [First:SpaceReaction]: Notice (view eases back), StepBack (view to fit, wary), Warn (opinion, Second chances "Space"), Dismiss (ends the talk). Children Notice/StepBack only; Red Lantern / Prostitutes no opinion loss; Blunt loses more. Town gossip via [Sum:ActSeverity]. Lines SpaceLines.txt (starter set; writer batch to follow). Setting Immersive > PersonalSpace (on).

## 0.57.2 (2026-12-18)
- Fix: the vignette never showed (its quad had no vertex colours, and UI/Default multiplies by them). Default strength 0.7; one "Vignette: drawn" log line per conversation.

## 0.57.1 (2026-12-18)
- Talk/View icons: one small box each (about the Tone label's letter height), right next to the Tone label on its line.
- Flick direction flipped (user).
- Portrait look: panning and zooming never leave the portrait's area (a view smaller than the portrait stays inside it; a portrait smaller than the view stays fully on screen).

## 0.57.0 (2026-12-18)
- Interaction buttons (user spec research/interaction-buttons-spec.md): Talk / View / Interact icons at the top, right of the tone buttons, using the game's classic interaction-mode icons (talk bubble, eye, hand). View hides every menu (portrait, subtitles, notices and disposition stay) so the look controls have the whole screen; Talk brings the menus back; a quest offer returns to Talk; every conversation starts in Talk. Interact stays hidden until its first physical act exists. Setting Window > InteractionButtons (on).

## 0.56.2 (2026-12-18)
- Zoom switch (user): where the editor's Upper and Lower spots overlap on the sprite, zooming into that part of the Upper portrait cuts to the Lower portrait showing the same part of the NPC at the matching zoom; wheel out at fit on Lower cuts back to Upper the same way. The cut to Lower counts as looking down (one check, like a flick). Web.txt [Sum:LookSwitchZoom] 1.3, [Sum:LookSwitchCover] 0.85. Setting Immersive > LookZoomSwitch (on).
- Fix (0.56.0): screen-placed portraits did not zoom with the look zoom (they were re-fitted to the screen each frame); they are now placed from the un-zoomed view, so the zoom magnifies them.
- Vignette (user): during a conversation the world darkens toward the screen edges, drawn behind the portrait (the portrait stays clean, menus on top), also in view mode. Settings Window > Vignette (on), VignetteStrength 0.6, VignetteSize 0.55.

## 0.56.1 (2026-12-18)
- Portrait look: the flick follows the Upper->Lower line placed in the editor (side by side or above/below); towards the Lower spot = Lower, the opposite way = Upper (vertical when an NPC has no spots).
- Lines are skipped/finished with keys only; mouse clicks no longer skip (the mouse is for looking).
- Removed the old "DynamicFollow" cursor-follow view; old JSONs with that anchor read as plain Dynamic.

## 0.56.0 (2026-12-18)
- Silent portrait look (user spec research/portrait-look-spec.md, PortraitLook.cs): mouse wheel over the portrait zooms at the cursor (not over menus), click-drag pans, a fast flick down/up switches to the Lower/Upper portrait (real Lower art only, never children). Looking closely at a Lower portrait is checked per seconds of looking ([Sum:LookCheckEvery], [Sum:LookCatchScale] with Zoom, LookSeconds, tone) through the normal caught/eyes-up path; a flick down is one idle-strength check. Zoom resets on a new conversation, stays across topics, resets when the view goes Upper. Settings Immersive > PortraitLook, Window > LookZoomMax/FlickSpeed/FlickDistance (on in all presets). Self-test cases added.

## 0.55.2 (2026-12-18)
- Hits retuned (user): slaps 2-7% of max health x strength x ruthlessness, capped at 20%. Punches 8-20% x strength x ruthlessness x [Sum:PunchSoak] (player armour via new web number ARMOR, Endurance, level, Hand-to-Hand), capped at 50%; still never lethal. Punches wind the player 60% of the time for 2-25 stamina ([Sum:PunchWindAmount]).

## 0.55.1 (2026-12-18)
- Fix: Apologize was offered after a plain brush-off greeting. An apology now needs a player cause (Web.txt [Group:PlayerCause]): caught staring, hit or fined for it, dismissed, silent treatment, a refused question's plea, or an earlier bust/dismissal by this NPC.

## 0.55.0 (2026-12-18)
- Main menu categories (user spec research/menu-categories-spec.md): Web.txt [List:MenuCategories] sets one fixed order (Ask, Services, Give, Say, Touch, Make, Business, Together, AboutEarlier, AdvancedDialogue, More). Categories with nothing to choose are hidden; the rest never move. Today's rows: Ask, Services, Second chances rows (About earlier), Advanced Dialogue/other talk topics (the old Social row, now after them). Give/Say/Touch/Make/Business/Together/More are reserved until their features exist. Self-test case added.

## 0.54.8 (2026-12-18)
- Writer: Normal-tone shop sell rows reworded ("buy a few things off me?").

## 0.54.7 (2026-12-18)
- Fix: after a service (selling, food...) the "Could you..." path vanished until the conversation was reopened. The NPC's service popup closes itself when its button runs; it is now kept under the conversation, so its services stay.

## 0.54.6 (2026-12-18)
- Order Service: when a service closes the conversation and opens a list or box, it is answered in the same frame, so the vanilla scroll never shows. Follow-up windows are set up instead of waiting for a drawn frame. Service steps that cannot run now always log why.
- Writer: Commission rows ("take on a piece of work for me?"), Craft rows, "no business with you today" refusals; %label drops a trailing " Service".

## 0.54.5 (2026-12-18)
- Fix: shops offered "show me your wares" but the game's shop button only sells your things (buying is from the shelves). The row now says you want to sell.
- Khajiit speech converter: "I do what I do" and "should've" fixed. Writer: 36 hand-written Race:Khajiit sections (services, Second chances, demands), Ask "Where" rows reworded ("the place we're in?"), 90 lowercase sentence starts fixed in the exposed lines.

## 0.54.4 (2026-12-18)
- Fix: buying food and drink at the tavern did nothing. A list answered in the conversation was never set up by the game, so picking an item never reached the tavern; windows are now set up before they are answered.
- Fix: Order Service's armourer order list and its "Sound good?" box stayed vanilla. When a service closes the conversation itself, its next list/box is now answered in a reopened conversation.
- Khajiit NPCs: every NPC line still in the first person (our lines without a Khajiit variant, vanilla answers, quest text) is put into "this one" speech; each converted line is logged once. Race:Khajiit lines now always win when a section exists (Web.txt [List:LineVariants]).

## 0.54.3 (2026-12-18)
- Every conversation starts at the main menu, even when re-entering with the same NPC (RememberCategory setting removed).

## 0.54.2 (2026-12-18)
- Fix: opening the room-rent step on Heart's Day popped up the game's "room is free" box; the free night now reads without "at 0 gold".

## 0.54.1 (2026-12-18)
- Writer's hand-written Race:Ohmes lines (179 sections) replace the auto copies.

## 0.54.0 (2026-12-18)
- NPC tags from our own NPCFR JSON key "NpcTags" (e.g. ["Ohmes"]); web condition NpcTag:<word>.
- Ohmes-style Khajiit: only they use the Nya voice clips (Web [Sum:BarkAllowed]); their race lines use Race:Ohmes keys (Khajiit speech without full-cat looks; first version auto-copied from the Khajiit lines without fur/whisker/muzzle lines, writer to replace).

## 0.53.3 (2026-12-18)
- Bark pitch span per voice clip group (Web.txt [Sum:BarkPitchSpan]); the Khajiit "Nya" clips stay close to their recorded pitch.
- Player dialogue rules baseline (docs/PLAYER-DIALOGUE-RULES.md, DEV-RULES item 0).
- Service item pickers end in a written line with the item ("I'd like the ale for 2 gold, please.") instead of a bare label.
- Old apology/let-go rows rewritten to one sentence per row.
- Slow open/close frames are logged without the tester log (only when a frame is slow).

## 0.53.0 (2026-12-18)
- Town talk groundwork: town size tag, notable acts recorded as capped, fading town gossip (setting Immersive > TownGossip). Nothing visible yet.
- Typed-name entry helper (unused, for the planned name feature).
- Fix: the rude-tone service refusal never triggered.
- Writer: archetype-voiced demand replies, rude service refusals, tone replies per archetype.

## 0.52.0 (2026-12-18)
- Tone line variants for every line kind; tone changes service moods and can make proud NPCs refuse a bluntly asked service.
- Fix: mood-specific replies to a pressed refused question never played.
- Khajiit player speech: a Khajiit player's own dialogue uses "this one" (setting Immersive > KhajiitSpeech).
- Writer: tone About answers, tone service replies, archetype and race retry replies.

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
