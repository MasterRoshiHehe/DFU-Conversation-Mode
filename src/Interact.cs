// Conversation Mode v0.63.0 Interact mode, step 1: FIST (user 2026-12-19: "lets start with the fist mode, go ahead and
// build it, we can use that for troubleshooting and planning the other modes"; spec research/interact-mode-spec.md).
// The mode strip's Interact button (shown only while an act can be chosen) hides the menus like View and replaces the
// Tone row with the hand poses (plain text; only "Fist" so far). Fist raises the classic hand-to-hand fists
// (ARENA2 WEAPON10.CIF; a loose StreamingAssets/Textures CMFists_<record>-<frame>.png replaces a frame without a
// rebuild) and the NPC reacts to the raised fists (user: "I would like npcs to react to it from the web tags"):
// Web.txt [First:FistsRaised]. A click on the portrait (short press, hardly moved: [Sum:InteractClickMove] /
// [Sum:InteractClickTime]; a drag does nothing, so nothing happens by accident) throws a punch: [Sum:PunchHit],
// [Sum:PunchPower] -> [First:PunchStrength], [First:PunchReaction] (Laugh, Respect, Angry, HitBack, Guards, Scared,
// ThrowOut), opinion through [Sum:OpinionChange] (Fists*/Punch* keys, also town gossip via [Sum:ActSeverity]).
// Interact is outside tone (spec answer 1): no tone rows. Children never get the fist (code + [Sum:InteractAllowed]).
// NPC lines: [Interact:Fists:<Reaction>:<Mood>], [Interact:Punch:<Reaction>:<Strength|Miss>:<Mood>] then
// [Interact:Punch:<Reaction>:<Mood>], usual variants. Memory only; nothing saved but the opinion change.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Formulas;
using DaggerfallWorkshop.Game.Items;
using DaggerfallWorkshop.Utility;
using DaggerfallWorkshop.Utility.AssetInjection;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool InteractEnabled = true;   // Immersive > InteractMode

        // ---------------- availability ----------------
        public static bool FistAllowed(SocialContext c)
        {
            if (!InteractEnabled || c == null || c.Npc == null) return false;
            if (Web.IsChild(c)) return false;   // child safety stays in code
            return Web.Sum("InteractAllowed", c, 1f, Web.NoBuiltIn, null, -1, "Fist") > 0f;
        }

        // v0.77.5 CM Auto Test: the real portrait punch on the open talk (CMTest.Punch). False when fists aren't allowed
        // (children, Interact off, no talk) or a punch / bust / line is already playing.
        internal bool TestPunch()
        {
            SocialContext c = Social.Current;
            ConversationLayout lay = CurrentLayout();
            if (activeWindow == null || lay == null || c == null || !FistAllowed(c) || lay.IsTalking || EyesUpBusy || BustSequenceActive) return false;
            Punch(c);
            return true;
        }

        public static bool InteractAvailable()
        {
            return Instance != null && Instance.activeWindow != null && FistAllowed(Social.Current);
        }

        // ---------------- fist art ----------------
        const string FistCif = "WEAPON10.CIF";
        static readonly Dictionary<int, Texture2D> fistFrames = new Dictionary<int, Texture2D>();
        public static Texture2D FistFrame(int record, int frame)
        {
            int key = record * 100 + frame;
            Texture2D t;
            if (fistFrames.TryGetValue(key, out t)) return t;
            t = null;
            try
            {
                Texture2D loose;
                if (TextureReplacement.TryImportTexture("CMFists_" + record + "-" + frame, true, out loose) && loose != null) t = loose;
            }
            catch { }
            if (t == null)
            {
                try
                {
                    ImageData d = ImageReader.GetImageData(FistCif, record, frame, true, true);
                    t = d.texture;
                }
                catch (Exception e) { Debug.LogWarning(LogTag + "Fists: " + FistCif + " record " + record + " frame " + frame + " not loaded: " + e.Message); }
            }
            if (t != null) t.filterMode = FilterMode.Point;
            fistFrames[key] = t;
            return t;
        }

        // v0.97.0/0.97.1 hand art (user 12-22 20:37): the user's frames bundled with their exact names (.png): Open-0..3,
        // Fist-0 (equip, half out of frame) and Fist-1 (idle), the vanilla jab 2-0..4 (punch record 2). A loose
        // StreamingAssets/Textures CMHand_<name>.png (any resolution, e.g. an HD patch) replaces a frame without a rebuild;
        // the size on screen always comes from the bundled frame (so HD art and DREAM never change it). The game's own
        // WEAPON10.CIF is used no more for these frames.
        static readonly Dictionary<string, Texture2D> handTex = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Vector2> handSize = new Dictionary<string, Vector2>();
        public static Texture2D HandTexture(string name, out Vector2 size)
        {
            size = Vector2.zero;
            if (string.IsNullOrEmpty(name)) return null;
            Texture2D t;
            if (handTex.TryGetValue(name, out t)) { handSize.TryGetValue(name, out size); return t; }
            if (name.StartsWith("CIF:"))
            {
                // a punch record with no bundled frames: the game's art, sized as the old code did
                string[] p = name.Substring(4).Split('-');
                int r = 0, f = 0;
                int.TryParse(p[0], out r); if (p.Length > 1) int.TryParse(p[1], out f);
                t = FistFrame(r, f);
                size = t != null ? new Vector2(t.width, t.height) : Vector2.zero;
            }
            else
            {
                Texture2D bundled = null, loose = null;
                try { bundled = mod != null ? mod.GetAsset<Texture2D>(name) : null; } catch { bundled = null; }
                try { Texture2D l; if (TextureReplacement.TryImportTexture("CMHand_" + name, true, out l) && l != null) loose = l; } catch { }
                t = loose ?? bundled;
                Texture2D sz = bundled ?? loose;
                size = sz != null ? new Vector2(sz.width, sz.height) : Vector2.zero;
                if (t == null) Debug.LogWarning(LogTag + "Interact: hand frame " + name + " missing.");
                else if (loose != null) Debug.Log(LogTag + string.Format("Interact: hand frame {0} from loose CMHand_{0}.png ({1}x{2}, shown at {3}x{4}).", name, loose.width, loose.height, size.x, size.y));
            }
            if (t != null) { t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp; }
            handTex[name] = t;
            handSize[name] = size;
            return t;
        }
        public static Texture2D OpenHandFrame(int frame) { Vector2 s; return HandTexture(OpenIdleArt, out s); }
        // The fist frame's art name: idle = Fist-1, the jab (record 2) = the bundled 2-<frame>.
        // v0.98.0 (user 12-22 22:03: "just use ... jab 2-0.PNG and 2-4.PNG for the fist itself"): the fist is the jab's own
        // frames, so the fist and the punches share one size and spot (as in vanilla). 2-0 = equip / put away (low, partly
        // out of frame, the old Fist-0 role), 2-4 = idle (arm up, the old Fist-1 role). The user's Fist-0/1 art is no longer used.
        // v0.99.0 GEMINI HANDS (user 12-22 22:40): the user's Gemini sheets, cut to true pixels on one 99x100 canvas (arm on
        // the same bottom spot), bundled as Fist-1..4, Slap-1, Touch-2. Fist-2 = idle fist, Slap-1 = idle open hand (both
        // slide up from below on equip), Touch-2 = the in-between frame for Open <-> Fist. The jab = Fist-1 (first pose)
        // -> Fist-4 (travelling) -> Fist-3 (hits). The uppercut keeps the game's 5-0..4 frames for now. Open-0..3 and the
        // vanilla jab 2-0..4 are no longer packed.
        // v0.99.52 LONG ARMS (user 12-24 02:55 local, hands thread): the open hand uses the user's long-arm Gemini frames
        // (src\Interact\Gemini\LongArm, cut at half size so the hand matches the old size): idle = LongArm\Slap\Slap-2,
        // bundled as LongSlap-2. Long frames sit with their TOP where the old 99x100 frames' top was (ShowFists), so the
        // hand is in the same spot and the arm reaches far up without lifting off the screen bottom.
        internal const string FistIdleArt = "Fist-2", OpenIdleArt = "LongSlap-2", HandSwitchArt = "Touch-2";
        static readonly string[] JabArt = { "Fist-1", "Fist-4", "Fist-3" };
        internal static int PunchFrames(int record) { return JabArt.Length; }
        internal static string FistArtName(int record, int frame)
        {
            if (record == 0) return FistIdleArt;
            return JabArt[Mathf.Clamp(frame, 0, JabArt.Length - 1)];   // v0.97.1 (user 20:40): only jab + uppercut exist
        }

        // v0.97.0 self-check: the four open-hand frames load, the frame time table exists.
        internal static string OpenHandTestRun()
        {
            var bad = new List<string>();
            Vector2 sz;
            foreach (string n in new[] { "Fist-1", "Fist-2", "Fist-3", "Fist-4", OpenIdleArt, HandSwitchArt })
                if (HandTexture(n, out sz) == null || sz.x < 1f) bad.Add(n + " missing");
            if (!Web.HasTable("Sum", "HandFrameTime")) bad.Add("no Sum:HandFrameTime");
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }

        // ---------------- raised / lowered ----------------
        float fistsSaidAt = -100f;
        float punchReadyAt;
        int punchAnimFrame = -1;
        int punchRecord = PunchRecord;
        float punchFrameTime = 0.1f;
        float fistAimNext;
        // v0.64.0 (user): the punch is WEAPON10 record 2 (FPSWeapon StrikeDownLeft, the game's jab), 5 frames played
        // forward at the game's own melee frame time (FormulaHelper.GetMeleeWeaponAnimTime, player Speed).
        // v0.64.1 (user): record 4 is the other jab, record 5 the uppercut. Web [First:PunchMove] picks one from where
        // the click lands: Uppercut 5, JabLeft 4 (sweeps right to left), JabRight 2 (comes in from the lower left).
        const int PunchRecord = 2;
        // v0.97.1 (user 20:40): only the jab (2) and the uppercut (5); any other word (old JabLeft / JabRight) = the jab.
        // v0.99.1 (user 12-22 22:51: "while I test, remove the uppercut for now"): every punch is the jab; [First:PunchMove]
        // is still read and logged, so the uppercut can come back as record 5 with its frames re-packed.
        static int PunchMoveRecord(string move) { return 2; }
        float punchAnimStart;
        float punchReturnAt = -100f;   // v0.99.2: when the fist starts easing back from the click
        bool pressDown;
        Vector2 pressPos;
        float pressAt;

        // v0.67.3 (user): a repeat offender. The NPC remembers recent assaults (punches) and being made to throw the player
        // out for one, as one small flag each ("Assault:<day>:<count>", "AssaultEjected:<day>"), kept for
        // [Sum:AssaultMemoryDays]. Vars Assaults / Ejected / TownEjected feed [Sum:RepeatAssaultPressure]; a roll under it
        // sets var Repeat = 1 for [First:PunchReaction] and [First:FistsRaised] (more throw-outs, hit-backs, guards).
        // v0.69.0 (foundation system 1): the state lives in the event stream (Events.cs, one store): Assaults = punches that
        // landed on this NPC within the memory window, Ejected = it threw the player out / called guards / retaliated.
        static int MemoryDays(SocialContext c) { return Mathf.Max(1, Mathf.RoundToInt(Web.Sum("AssaultMemoryDays", c, 7f, Web.NoBuiltIn))); }
        public static int Assaults(SocialContext c)
        {
            return c != null && c.Npc != null ? Events.Assaults(c.Npc.Key, MemoryDays(c)) : 0;
        }
        public static bool Ejected(SocialContext c)
        {
            return c != null && c.Npc != null && Events.Ejected(c.Npc.Key, MemoryDays(c));
        }
        static void RepeatVars(SocialContext c, Dictionary<string, float> v)
        {
            v["Assaults"] = Assaults(c);
            v["Ejected"] = Ejected(c) ? 1f : 0f;
            float town = 0f;
            try { town = TownTalk.Act(c, "ThrownOut"); } catch { }
            v["TownEjected"] = town;
            float pressure = Web.Sum("RepeatAssaultPressure", c, 0f, Web.NoBuiltIn, v);
            v["Repeat"] = SocialActs.Roll(c, "repeatassault") < pressure ? 1f : 0f;
            if (pressure > 0f) if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] " + string.Format("Interact: repeat offender check at {0}: assaults {1}, ejected {2}, town {3:0.0} -> pressure {4:0.00}, repeat {5}.", c.Npc.Key, v["Assaults"], v["Ejected"], town, pressure, v["Repeat"]));
        }

        public void OnFistsRaised()
        {
            SocialContext c = Social.Current;
            if (c == null) return;
            punchReadyAt = Time.unscaledTime + 0.4f;
            if (ThreatFistsUp(c)) return;            // v0.94.0: a physical threat raised them (ThreatFists.cs)
            if (ThreatEscalateStart(c)) return;      // v0.94.0: fists raised by hand right after a plain threat
            if (PeekThreatStart(c) || FistsDealStart(c) || FistsDeniedStart(c)) { fistsSaidAt = Time.unscaledTime; return; }   // v0.86.0 rule: any money choice   // v0.85.10 (user 06:11): fists at the peek price = a threat
            if (Time.unscaledTime - fistsSaidAt < 10f) { Log("Interact: fists raised again (no new reaction within 10 s)."); return; }
            fistsSaidAt = Time.unscaledTime;
            var fv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            RepeatVars(c, fv);
            string reaction = Web.FirstWord("FistsRaised", c, "Wary", null, -1, "Fist", fv) ?? "Wary";
            NpcDisposition.Change(c, reaction == "Guards" ? "FistsRaisedGuards" : "FistsRaised", 1, "raised fists");
            c.FistsRaised = true;
            c.FistsReaction = reaction;
            string mood = SvcMood();
            Log("Interact: fists raised at {0}: {1} (mood {2}).", c.Npc.Key, reaction, mood);
            try { Face.Request("Fists:" + reaction, "Ang", 6f, "fists raised (" + reaction + ")"); } catch { }   // v0.89.2
            // v0.63.7 (user): the NPC reacts a beat later, not on the click
            float delay = Web.Sum("FistsReactDelay", c, 0f, Web.NoBuiltIn, null, -1, reaction);
            QueueReaction(delay, speak =>
            {
                if (reaction == "Guards")
                {
                    try { Retaliation.Do(c, Retaliation.Assess(c), "Warning"); } catch (Exception e) { Debug.LogWarning(LogTag + "Interact: warning failed: " + e.Message); }
                }
                if (speak) Say(ContextualResponses.FindKeys(c, new List<string> { "Interact:Fists:" + reaction + ":" + mood, "Interact:Fists:" + reaction }, null));
            });
        }

        // v0.63.7: one pending reaction at a time. It runs when due; if the talk closes first it runs at once
        // without the line, so no consequence (warning, hit back, arrest, throw-out) is lost.
        Action<bool> pendingReaction;
        float pendingReactionAt = -1f;
        void QueueReaction(float delay, Action<bool> act)
        {
            FlushInteractReaction(true);   // an older one fires now
            pendingReaction = act;
            pendingReactionAt = Time.unscaledTime + Mathf.Max(0f, delay);
            Log("Interact: reaction in {0:0.00} s.", delay);
        }
        void FlushInteractReaction(bool speak)
        {
            Action<bool> a = pendingReaction;
            pendingReaction = null;
            pendingReactionAt = -1f;
            if (a == null) return;
            try { a(speak && CurrentLayout() != null); }
            catch (Exception e) { Debug.LogWarning(LogTag + "Interact: reaction failed: " + e.Message); }
        }
        public void EndInteractReaction() { FlushInteractReaction(false); }

        public void OnFistsLowered()
        {
            pressDown = false;
            punchAnimFrame = -1;
            Log("Interact: fists lowered.");
            // v0.67.19 (user): "an apology option when going back to talk mode, in case the player pressed it by mistake".
            // Lowering raised fists without a punch opens a Second chances moment with the cause "Fists" (rows, replies and
            // excuses keyed :Fists). A punch already has its own cause. Web.txt [Group:FistsApology] gates it.
            SocialContext c = Social.Current;
            if (ThreatFistsDown(c)) return;          // v0.94.0: a physical threat's result plays out (no apology moment)
            if (c == null || c.Npc == null || !c.FistsRaised || c.Punched || Web.IsChild(c)) return;
            c.FistsRaised = false;
            if (!ContextualResponses.HasCauseLines("Fists")) { Log("Interact: fists lowered; apology moment waits for the writer's :Fists lines."); return; }
            if (!Web.Is("FistsApology", c, (ContextualResponses.Ev)null)) { Log("Interact: fists lowered, no apology moment (Web [Group:FistsApology])."); return; }
            ContextualResponses.Raise(c, ContextualResponses.Kind.Bust, "Fists", false, false, "Fists");
        }

        // v0.67.19 (user): idle lines while the fists stay up, by the NPC's attitude (this talk's fists / punch reaction).
        // Keys [Interact:Idle:AfterPunch:<Laugh|Respect|Angry|Scared>:<N>(:<Mood>)] after a punch, else
        // [Interact:Idle:<Amused|Wary|Nervous|Challenge|BackAway|Guards>:<N>(:<Mood>)]; web-tag variants on any key
        // (FindKeys: variants of every key first). Talk only: an idle line never acts. null = the normal idle lines.
        internal static string InteractIdle(SocialContext c, int stage)
        {
            if (c == null || Web.IsChild(c) || (c.FistsReaction == null && c.PunchReaction == null)) return null;
            string m = ContextualResponses.MoodWord(), s = stage.ToString();
            var keys = new List<string>();
            string p = c.PunchReaction;
            if (p == "Laugh" || p == "Respect" || p == "Angry" || p == "Scared")
            {
                keys.Add("Interact:Idle:AfterPunch:" + p + ":" + s + ":" + m);
                keys.Add("Interact:Idle:AfterPunch:" + p + ":" + s);
            }
            if (c.FistsReaction != null)
            {
                keys.Add("Interact:Idle:" + c.FistsReaction + ":" + s + ":" + m);
                keys.Add("Interact:Idle:" + c.FistsReaction + ":" + s);
            }
            return keys.Count > 0 ? ContextualResponses.FindKeys(c, keys, null) : null;
        }

        void Say(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            line = SvcFill(line, CurTone(), -1, null);
            if (CurrentLayout() != null) SayLines(SplitSpeech(line), null);
        }

        // ---------------- every frame while talking ----------------
        void TickInteract()
        {
            ConversationLayout lay = CurrentLayout();
            if (pendingReaction != null && Time.unscaledTime >= pendingReactionAt) FlushInteractReaction(true);
            if (lay == null || !ConversationLayout.InteractMode) { pressDown = false; ConversationLayout.HandReach = 0f; TouchReset(); return; }
            // punch animation (a punch record, 5 frames at 10 fps), then back to idle.
            // v0.63.3: WEAPON10 record 6 (StrikeUp) is the KICK, as are 1 and 3; punches are 5 (jab), 2 and 4 (hooks).
            // v0.99.2 (user 12-22 23:00, card "Fist travels to the click"): the fist reaches from its idle spot to the click
            // over the frames before the hit frame, holds there on the hit, and eases back to idle over one frame time.
            float reach = 0f;
            int nFrames = PunchFrames(punchRecord);
            float ft = Mathf.Max(0.01f, punchFrameTime);
            if (punchAnimFrame >= 0)
            {
                float el = Time.unscaledTime - punchAnimStart;
                int f = Mathf.FloorToInt(el / ft);
                if (f >= nFrames) { punchAnimFrame = -1; punchReturnAt = punchAnimStart + nFrames * ft; }   // v0.99.0: jab 3 frames
                else { punchAnimFrame = f; reach = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(el / (ft * Mathf.Max(1, nFrames - 1)))); }
            }
            if (punchAnimFrame < 0 && Time.unscaledTime < punchReturnAt + ft) reach = 1f - Mathf.Clamp01((Time.unscaledTime - punchReturnAt) / ft);
            // v0.99.5 touch: the open hand's own gesture (Touch.cs) moves the hand while the fist is down
            if (!ConversationLayout.HandFist) { pressDown = false; reach = TickTouch(lay); }
            else TouchReset();
            ConversationLayout.HandReach = reach;
            lay.ShowFists(punchAnimFrame >= 0 ? punchRecord : 0, punchAnimFrame >= 0 ? punchAnimFrame : 0);
            if (!ConversationLayout.HandFist) return;   // v0.97.0 / v0.99.5: the open hand touches (TickTouch), never punches

            SocialContext c = Social.Current;
            if (c != null && Time.unscaledTime >= fistAimNext)
            {
                // v0.63.4: aim gap read once a second (not per frame); Lower = the Lower (body) portrait is shown
                fistAimNext = Time.unscaledTime + 1f;
                var v = new Dictionary<string, float> { { "Lower", ConversationLayout.PortraitIsLower ? 1f : 0f } };
                ConversationLayout.FistAimX = Web.Sum("FistAimX", c, 0f, Web.NoBuiltIn, v, null, -1, "Fist");
                ConversationLayout.FistAimY = Web.Sum("FistAimY", c, 0f, Web.NoBuiltIn, v, null, -1, "Fist");
            }
            if (c == null || !FistAllowed(c) || lay.IsTalking || EyesUpBusy || BustSequenceActive) { pressDown = false; return; }
            Vector2 px = Input.mousePosition;
            float now = Time.unscaledTime;
            if (!pressDown && Input.GetMouseButtonDown(0) && lay.PortraitLookHover())
            {
                pressDown = true; pressPos = px; pressAt = now;
                return;
            }
            if (pressDown && !Input.GetMouseButton(0))
            {
                pressDown = false;
                float moved = (px - pressPos).magnitude / Mathf.Max(1f, Screen.height);
                float held = now - pressAt;
                float maxMove = Web.Sum("InteractClickMove", c, 0f, Web.NoBuiltIn, null, -1, "Fist");
                float maxTime = Web.Sum("InteractClickTime", c, 0f, Web.NoBuiltIn, null, -1, "Fist");
                if (moved > maxMove || held > maxTime)
                {
                    Log("Interact: fist gesture ignored (moved {0:0.000} of screen, held {1:0.00} s; a punch is a short click).", moved, held);
                    return;
                }
                if (now < punchReadyAt) return;
                punchReadyAt = now + Web.Sum("PunchCooldown", c, 0f, Web.NoBuiltIn, null, -1, "Fist");
                Punch(c);
            }
        }

        void Punch(SocialContext c)
        {
            punchAnimFrame = 0;
            punchReturnAt = -100f;
            try { ConversationLayout pl = CurrentLayout(); if (pl != null) pl.MarkHandTarget(); } catch { }   // v0.99.2: where the fist travels
            // vars: Zoom = portrait height on screen / screen height; ClickX/ClickY = click inside the portrait (0..1, top-left 0)
            var mv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Zoom", 1f }, { "ClickX", 0.5f }, { "ClickY", 0.5f } };
            try
            {
                ConversationLayout lay = CurrentLayout();
                Rect pr = lay != null ? lay.PortraitScreenRect() : new Rect();
                Vector2 gm = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                if (pr.height > 1f && pr.width > 1f && Screen.height > 0)
                {
                    mv["Zoom"] = pr.height / Screen.height;
                    mv["ClickX"] = Mathf.Clamp01((gm.x - pr.x) / pr.width);
                    mv["ClickY"] = Mathf.Clamp01((gm.y - pr.y) / pr.height);
                }
            }
            catch { }
            string move = Web.FirstWord("PunchMove", c, "Jab", null, -1, "Fist", mv) ?? "Jab";
            punchRecord = PunchMoveRecord(move);
            Log("Interact: punch move {0} (record {1}; zoom {2:0.00}, click {3:0.00},{4:0.00}).", move, punchRecord, mv["Zoom"], mv["ClickX"], mv["ClickY"]);
            try { punchFrameTime = Mathf.Clamp(FormulaHelper.GetMeleeWeaponAnimTime(GameManager.Instance.PlayerEntity, WeaponTypes.Melee, ItemHands.None), 0.04f, 0.3f); }
            catch { punchFrameTime = 0.1f; }
            punchAnimStart = Time.unscaledTime;
            float hitChance = Web.Sum("PunchHit", c, 0f, Web.NoBuiltIn, null, -1, "Fist");
            bool hit = SocialActs.Roll(c, "punchhit") < hitChance;
            float power = hit ? Web.Sum("PunchPower", c, 0f, Web.NoBuiltIn, null, -1, "Fist") : 0f;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Power", power }, { "Hit", hit ? 1f : 0f } };
            string strength = hit ? (Web.FirstWord("PunchStrength", c, "Weak", null, -1, "Fist", v) ?? "Weak") : "Miss";
            // v0.64.2: the NPC's consequence profile (RetaliationTable.txt) feeds the reaction and a Retaliate act
            Retaliation.Read rr = null;
            try { rr = Retaliation.Assess(c); } catch { }
            int boost = Mathf.RoundToInt(Web.Sum("PunchRuthless", c, 0f, Web.NoBuiltIn, v, null, -1, strength));
            if (rr != null) rr.Ruthless = Mathf.Min(rr.Ruthless + boost, Retaliation.MaxRuthless);
            v["ProfileSpells"] = rr != null && rr.P != null && rr.P.Spells != null ? rr.P.Spells.Count : 0;
            v["Ruthless"] = rr != null ? rr.Ruthless : 0;
            v["Roll"] = SocialActs.Roll(c, "punchroll");
            RepeatVars(c, v);
            // v0.94.0: punched during a physical threat's fists (own numbers ThreatSuccess/ThreatFail/ThreatBrave/ThreatTries)
            ThreatFist tf = ThreatFistFor(c);
            v["ThreatSuccess"] = tf != null && tf.Result == "Success" ? 1f : 0f;
            v["ThreatFail"] = tf != null && tf.Result == "Fail" ? 1f : 0f;
            v["ThreatBrave"] = tf != null && tf.Result == "Brave" ? 1f : 0f;
            v["ThreatTries"] = tf != null ? tf.Tries + 1 : 0f;
            string reaction = Web.FirstWord("PunchReaction", c, "Angry", null, -1, strength, v) ?? "Angry";
            // v0.86.0 (user 06:18): punched after knocking the peek price down -> may be frightened into showing
            bool peekYield = hit && PeekPunchYield(c, strength, v);
            if (peekYield) reaction = "Scared";
            string threatTurn = tf != null && !peekYield ? ThreatPunchReaction(c, tf, strength, v) : null;
            bool giveIn = threatTurn == "GiveIn";
            if (giveIn) reaction = "Scared";
            else if (threatTurn != null && threatTurn.StartsWith("Betrayal:")) reaction = threatTurn.Substring(9);
            // v0.99.4: a quest NPC is angry or scared, never flees, throws out, calls guards, hits back or retaliates
            if (QuestSafeReaction(c, reaction) != reaction) { if (Retaliation.IsQuestNpc(c)) Retaliation.QuestBlocked("punch reaction " + reaction); reaction = QuestSafeReaction(c, reaction); }
            c.PunchReaction = reaction;
            v["EjectNow"] = reaction == "ThrowOut" || reaction == "Guards" || reaction == "Retaliate" ? 1f : 0f;   // v0.69.0: read by Events.Record
            if (hit) Retaliation.PlayPunch(strength == "Hard" ? SoundClips.Hit3 : SoundClips.Hit1);   // v0.95.7 (user): own punch sound
            else try { DaggerfallUI.Instance.PlayOneShot(SoundClips.SwingMediumPitch); } catch { }
            ConversationLayout.Meta(hit ? "Punch: " + strength.ToLowerInvariant() + " hit" : "Punch: missed", hit ? ConversationLayout.MetaBad : ConversationLayout.MetaInfo);
            // v0.74.0 system 7 (moment B): a second landed punch may recall the first (read before this one is recorded)
            string again = null;
            if (hit) try { int am; ConversationModeMain.Disposition(out am); again = LongMemory.AgainLine(c, "StruckNpc", true, am); } catch { }
            NpcDisposition.Change(c, "Punch" + reaction, 2, "punched (" + strength.ToLowerInvariant() + ")", v);
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] " + string.Format("Interact: punch at {0}: chance {1:0.00} -> {2}, power {3:0.00} -> {4}, reaction {5} (guard-like {6}, tough {7}).", c.Npc.Key, hitChance, hit ? "hit" : "miss", power, strength, reaction, Web.Is("GuardLike", c) ? 1 : 0, Web.Is("Tough", c) ? 1 : 0));   // v0.67.15: always logged

            string mood = SvcMood();
            var lineKeys = new List<string>();
            if (giveIn) lineKeys.AddRange(new[] { "Threat:GiveIn:" + strength + ":" + mood, "Threat:GiveIn:" + mood, "Threat:GiveIn" });
            else if (threatTurn != null) lineKeys.AddRange(new[] { "Threat:Betrayal:" + reaction + ":" + mood, "Threat:Betrayal:" + reaction, "Threat:Betrayal:" + mood, "Threat:Betrayal" });
            if (!giveIn) lineKeys.AddRange(new[] { "Interact:Punch:" + reaction + ":" + strength + ":" + mood, "Interact:Punch:" + reaction + ":" + mood, "Interact:Punch:" + reaction });
            string line = ContextualResponses.FindKeys(c, lineKeys, null);
            if (!string.IsNullOrEmpty(again) && !string.IsNullOrEmpty(line)) line = line + " " + again;
            float delay = Web.Sum("PunchReactDelay", c, 0f, Web.NoBuiltIn, v, null, -1, reaction);
            string mood0 = mood;
            // v0.89.2 (user 16:03: NPCs still smiled after a punch): the punch itself sets the face at once, by reaction
            // (Web [First:FaceReact] / [Sum:FaceHold] / [Sum:FeelShift] / [Sum:FaceHostile], Choice Punched:<Reaction|Miss|PeekYield>).
            try { Face.Request("Punched:" + (peekYield ? "PeekYield" : hit ? reaction : "Miss"), "Ang", 0f, "punched (" + strength.ToLowerInvariant() + ", " + reaction + ")"); } catch { }
            if (peekYield) { QueueReaction(delay, speak => PeekPunchShow(c, speak)); return; }
            if (giveIn)
            {
                // v0.94.0: the NPC gives in under the fists: the threat's win plays out (ThreatFists.cs)
                NpcDisposition.Change(c, "ThreatGiveIn", 2, "gave in to the fists", v);
                string gl = line;
                QueueReaction(delay, speak => ThreatGiveIn(c, tf, gl, speak));
                return;
            }
            QueueReaction(delay, speak => PunchReact(c, reaction, line, speak, rr, mood0));
        }

        // v0.99.4 self-check "QuestNpc": with the test hook forcing a quest NPC, no reaction or retaliation has consequences
        internal static string QuestGuardTestRun()
        {
            var bad = new List<string>();
            int keep = Retaliation.QuestNpcTestForce;
            try
            {
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-questguard-selftest" } };
                Retaliation.QuestNpcTestForce = 1;
                foreach (string r in new[] { "Flee", "Guards", "ThrowOut", "HitBack", "Retaliate" })
                    if (QuestSafeReaction(c, r) == r) bad.Add("reaction " + r + " kept");
                if (QuestSafeReaction(c, "Flee") != "Scared") bad.Add("Flee not Scared");
                if (QuestSafeReaction(c, "Laugh") != "Laugh") bad.Add("harmless reaction changed");
                foreach (string a in new[] { "Hit", "Arrest", "Fine", "Fee", "Spell", "Curse", "Drain", "Warning" })
                    if (Retaliation.Do(c, null, a) != null) bad.Add("retaliation " + a + " ran");
                Retaliation.QuestNpcTestForce = 0;
                if (QuestSafeReaction(c, "Guards") != "Guards") bad.Add("non-quest NPC protected");
            }
            catch (Exception ex) { bad.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            finally { Retaliation.QuestNpcTestForce = keep; }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }

        // v0.99.4: quest NPCs keep words and faces only
        static string QuestSafeReaction(SocialContext c, string reaction)
        {
            string bound = Retaliation.BoundSwap(c, "Punch", reaction);   // v0.99.36 Role Prisoner: tied up (no hit back, flight, guards, laugh)
            if (bound != reaction) return bound;
            if (reaction != "Flee" && reaction != "Guards" && reaction != "ThrowOut" && reaction != "HitBack" && reaction != "Retaliate") return reaction;
            return Retaliation.IsQuestNpc(c) ? (reaction == "Flee" ? "Scared" : "Angry") : reaction;
        }

        void PunchReact(SocialContext c, string reaction, string line, bool speak, Retaliation.Read r, string mood)
        {
            if (!speak) line = null;   // talk already closed: consequences only (the player left before the reaction)
            if (QuestSafeReaction(c, reaction) != reaction) { if (Retaliation.IsQuestNpc(c)) Retaliation.QuestBlocked("reaction " + reaction); reaction = QuestSafeReaction(c, reaction); line = null; }   // v0.99.4 (fists deal / peek paths)
            if (r == null) try { r = Retaliation.Assess(c); } catch { }
            switch (reaction)
            {
                case "Retaliate":
                {
                    // the profile's own acts (Spell, Curse, Drain, Fine, Fee, Warning, Hit, Arrest), skipping any
                    // that can't happen now, as the staring consequences do (Social.cs)
                    string acted = null;
                    var tried = new List<string>();
                    Retaliation.PendingHit = null;
                    for (int i = 0; i < 4 && acted == null && r != null; i++)
                    {
                        string a = Retaliation.Choose(c, r, false, tried);
                        if (a == null) break;
                        tried.Add(a);
                        if (!speak && (a == "Fee" || a == "Fine")) continue;   // no demand to answer once the talk is gone
                        acted = Retaliation.Do(c, r, a);
                        Log("Interact: retaliation {0} -> {1}.", a, acted ?? "not possible now");
                    }
                    // v0.67.15: nothing in the profile could happen now -> the NPC hits back instead of doing nothing
                    if (acted == null && r != null && (acted = Retaliation.Do(c, r, "Hit")) != null) Log("Interact: retaliation fallback -> Hit.");
                    if (Retaliation.PendingHit != null) { if (speak) QueueHit(c, Retaliation.PendingHit); Retaliation.PendingHit = null; }
                    if (speak)
                    {
                        string say = acted != null ? ContextualResponses.FindKeys(c, new List<string> {
                            "Interact:Punch:Act:" + acted + ":" + mood, "Interact:Punch:Act:" + acted }, null) : null;
                        Say(say ?? line ?? ContextualResponses.FindKeys(c, new List<string> { "Interact:Punch:Angry:" + mood, "Interact:Punch:Angry" }, null));
                        if (acted == "Fee" || acted == "Fine") ContextualResponses.Raise(c, ContextualResponses.Kind.Penalty, acted, false, false, "Punch");   // v0.67.4: was flagged as staring
                    }
                    if (acted == "Arrest") { c.Npc.WalkedOut = true; if (speak) ScheduleWalkOut(2.4f, false); }
                    return;
                }
                case "Flee":
                    // the NPC runs off (no throw-out: it is the NPC who leaves)
                    Say(line ?? (speak ? ContextualResponses.FindKeys(c, new List<string> { "Interact:Punch:Scared:" + mood, "Interact:Punch:Scared" }, null) : null));
                    c.Npc.WalkedOut = true;
                    if (speak) ScheduleWalkOut(1.6f, false);
                    return;
                case "HitBack":
                    Say(line);
                    if (r != null && Retaliation.Do(c, r, "Hit") != null && Retaliation.PendingHit != null) { if (speak) QueueHit(c, Retaliation.PendingHit); Retaliation.PendingHit = null; }
                    return;
                case "Guards":
                    Say(line);
                    if (r != null && Retaliation.Do(c, r, "Arrest") != null) { c.Npc.WalkedOut = true; if (speak) ScheduleWalkOut(2.4f, false); }
                    return;
                case "ThrowOut":
                    Say(line);
                    if (r != null && GameManager.Instance.PlayerEnterExit.IsPlayerInsideBuilding && Retaliation.ThrowOutChance(c, r, GameManager.Instance.PlayerEnterExit.BuildingType) > 0f)
                    {
                        c.Npc.WalkedOut = true;
                        c.Npc.Dismissed++;
                        if (speak) ScheduleWalkOut(2.4f, true);
                    }
                    return;
                default:
                    Say(line);
                    // v0.67.4 (user): a punch the NPC stays angry or scared about opens Second chances for the punch itself
                    if (speak && (reaction == "Angry" || reaction == "Scared"))
                        ContextualResponses.Raise(c, ContextualResponses.Kind.Bust, "Punch", false, false, "Punch");
                    return;
            }
        }
    }
}
