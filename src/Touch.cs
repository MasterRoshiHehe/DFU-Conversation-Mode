// Touch.cs - Interact mode, open hand: the touch (CM 0.99.5, Phase 1 of the hands thread's plan; named Touch by the user 12-23 00:19),
// user go 2026-12-23 00:10 "when it is ready, have it shipped here and you can start building no 1").
//
// Open hand only. Click on the portrait: the hand reaches to the click (the general hand reach, ConversationLayout.HandReach,
// shared with the punch), Touch-4 -> Touch-1 while it travels, Touch-2 on arrival. Released before [Sum:TouchHoldTime] = a
// TAP (Touch-2 for one frame, then back); still held = a SQUEEZE (Touch-2 while held). Moved further than
// [Sum:InteractClickMove] while pressed = a drag (the portrait look), nothing happens. [Sum:TouchCooldown] between touches.
//
// Part ([First:TouchPart]) from the Lower portrait's PortraitTags (Breasts / Butt / Crotch) and where the click lands; the
// Upper portrait only knows "Chest" (when the Lower is tagged Breasts) or "Body". Consent ([Sum:TouchWelcome] ->
// [First:TouchConsent] Welcome / Tolerated / Unwelcome) and the reaction ([First:TouchReaction] Enjoy / Tease / Flinch /
// Slap / Bust / Flee) are the whole web, in Web.txt. Interact is OUTSIDE tone (user): no table reads Tone.
// A squeeze held past [Sum:TouchHoldTolerance] steps consent one worse and rolls again (while held).
// Repeats in one talk: [Sum:TouchCap]; past it the welcome drops and tolerant NPCs say a Sore line first.
// Quest NPCs (user standing rule 12-22 23:46, 00:09): the touch stays possible, but Bust / Flee / Slap become Flinch.
// Never with children (code guard, as FistAllowed). Silent (no sound yet). Setting Immersive > Touch.
// Lines (NPC Writer 2): [Interact:Touch:<Reaction>:<Tap|Squeeze>:<Part>:<Mood>] with shorter fallbacks,
// [Interact:Touch:Sore:<Part>:<Mood>] / [Interact:Touch:Sore:<Mood>] / [Interact:Touch:Sore].

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool TouchEnabled = true;   // Immersive > Touch
        // v0.99.52 LONG ARMS (user 12-24 02:55 local): reach first half = LongArm\Grope\LongArm-4, second half = LongArm-5,
        // squeeze = LongArm-3 (bundled with those names). Touch-2 stays the Open <-> Fist in-between frame.
        internal const string TouchReachArt = "LongArm-4", TouchArriveArt = "LongArm-5", TouchHoldArt = "LongArm-3";

        // ---------------- availability ----------------
        public static bool TouchAllowed(SocialContext c)
        {
            if (!TouchEnabled || !InteractEnabled || c == null || c.Npc == null) return false;
            if (Web.IsChild(c)) return false;   // child safety stays in code
            return Web.Sum("TouchAllowed", c, 1f, Web.NoBuiltIn, null, -1, "Open") > 0f;
        }

        // ---------------- the gesture ----------------
        const int GIdle = 0, GReach = 1, GTap = 2, GSqueeze = 3, GBack = 4;
        int gState;
        float gStateAt, gPressAt, gReachTime = 0.2f, gFrameTime = 0.1f, gReadyAt, gNextWorse = -1f;
        Vector2 gPressPos;
        bool gReleased, gWaitUp;
        float gReachFrom;   // the reach when the hand starts back
        TouchAct gAct;

        class TouchAct
        {
            public string Part, Consent, Reaction;
            public bool Squeeze;
            public Dictionary<string, float> V;
            public int Steps;
            public BodyMask.Mask Mask;   // v0.99.21: the body mask read for this touch (null = none), for the squeeze warp's shape
        }
        BodyMask.Mask gLastMask;         // v0.99.21: set by TouchVars, taken by TouchBegin

        // v0.99.44 (user 12-23 23:18): the squeeze wobble is pitched by the size tag of the squeezed part (Web
        // [Sum:TouchWobblePitch], Choice = the part: Breasts / Chest read NpcTag Breasts:<Size>, Butt reads Butt:<Size>).
        // Own 2D source (DaggerfallUI's one-shot source has no pitch per sound), game sound volume.
        static AudioSource wobbleSource;
        internal static float TouchWobblePitch(SocialContext c, string part)
        {
            float p = Web.Sum("TouchWobblePitch", c, 1f, Web.NoBuiltIn, null, -1, part ?? "Body");
            return Mathf.Clamp(float.IsNaN(p) ? 1f : p, 0.5f, 2f);
        }
        // self-check: bigger = lower, untagged / other parts = 1, Chest reads the breast size
        internal static string TouchWobbleTestRun()
        {
            var bad = new List<string>();
            Func<string, string, float> at = (tag, part) => TouchWobblePitch(new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-wobble|0|0" }, NpcTags = tag == null ? new List<string>() : new List<string> { tag } }, part);
            float small = at("Breasts:Small", "Breasts"), med = at("Breasts:Medium", "Breasts"), large = at("Breasts:Large", "Breasts"), huge = at("Breasts:Huge", "Breasts");
            if (!(small > med && med > large && large > huge)) bad.Add("breast order " + small + "/" + med + "/" + large + "/" + huge);
            if (Mathf.Abs(at(null, "Breasts") - 1f) > 0.001f) bad.Add("untagged breasts " + at(null, "Breasts"));
            if (Mathf.Abs(at("Breasts:Huge", "Chest") - huge) > 0.001f) bad.Add("chest != breasts");
            if (!(at("Butt:Big", "Butt") < at(null, "Butt"))) bad.Add("big butt not lower");
            if (Mathf.Abs(at("Breasts:Huge", "Butt") - 1f) > 0.001f) bad.Add("butt reads breasts");
            if (Mathf.Abs(at("Butt:Big", "Crotch") - 1f) > 0.001f) bad.Add("crotch pitched");
            return bad.Count == 0 ? "ok" : string.Join(", ", bad.ToArray());
        }

        void PlaySqueezeWobble(SocialContext c, string part)
        {
            try
            {
                AudioClip clip = SoundStyle.Pick(Retaliation.SqueezeClip, Retaliation.SqueezeClipSD);
                if (clip == null) return;
                if (wobbleSource == null)
                {
                    GameObject go = new GameObject("ConversationMode Touch wobble");
                    DontDestroyOnLoad(go);
                    wobbleSource = go.AddComponent<AudioSource>();
                    wobbleSource.spatialBlend = 0f; wobbleSource.playOnAwake = false; wobbleSource.ignoreListenerPause = true;
                }
                float pitch = TouchWobblePitch(c, part);
                wobbleSource.pitch = pitch;
                float vol = 1f;
                try { vol = DaggerfallWorkshop.DaggerfallUnity.Settings.SoundVolume; } catch { }
                wobbleSource.PlayOneShot(clip, vol);
                if (HiddenLog) Debug.Log("[ConversationMode] Touch: squeeze wobble on " + part + " at pitch " + pitch.ToString("0.00") + ".");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Touch: wobble sound failed: " + e.Message); }
        }

        internal void TouchReset()
        {
            if (gState == GIdle && ConversationLayout.TouchArt == null) return;
            gState = GIdle; gAct = null; gWaitUp = false; gNextWorse = -1f;
            DpMood.SetAnimationPaused(false);   // v0.99.26
            ConversationLayout.TouchArt = null;
            InWorldPortrait.WarpStop();   // v0.99.15
        }

        // Every frame with the open hand up in Interact (TickInteract). Returns the hand reach (0 idle .. 1 at the click).
        float TickTouch(ConversationLayout lay)
        {
            float now = Time.unscaledTime;
            SocialContext c = Social.Current;
            bool down = Input.GetMouseButton(0);
            if (gWaitUp && !down) gWaitUp = false;
            switch (gState)
            {
                case GIdle:
                {
                    ConversationLayout.TouchArt = null;
                    if (gWaitUp || c == null || !TouchAllowed(c) || lay.IsTalking || EyesUpBusy || BustSequenceActive) return 0f;
                    if (!Input.GetMouseButtonDown(0) || now < gReadyAt || !lay.PortraitTouchHover()) return 0f;   // v0.99.29: the zoomed picture
                    gPressPos = Input.mousePosition; gPressAt = now; gReleased = false; gAct = null;
                    gReachTime = Mathf.Clamp(Web.Sum("TouchReachTime", c, 0.2f, Web.NoBuiltIn, null, -1, "Open"), 0.05f, 1f);
                    gFrameTime = Mathf.Clamp(Web.Sum("HandFrameTime", c, 0.1f, Web.NoBuiltIn), 0.03f, 0.5f);
                    try { lay.MarkHandTarget(); } catch { }
                    SetTouchState(GReach, now);
                    return 0f;
                }
                case GReach:
                case GTap:
                case GSqueeze:
                {
                    if (c == null || !ReferenceEquals(c, Social.Current) || !TouchAllowed(c)) { TouchBack(now, 1f); return 1f; }
                    float maxMove = Web.Sum("InteractClickMove", c, 0f, Web.NoBuiltIn, null, -1, "Fist");
                    float moved = ((Vector2)Input.mousePosition - gPressPos).magnitude / Mathf.Max(1f, Screen.height);
                    if (gAct == null && moved > maxMove)
                    {
                        // a drag (the portrait look), never a touch
                        Log("Interact: touch gesture ignored (moved {0:0.000} of screen; a touch is a click or a still hold).", moved);
                        gWaitUp = down;
                        TouchBack(now, TouchReachNow(now));
                        return gReachFrom;
                    }
                    if (!down) gReleased = true;
                    float held = now - gPressAt;
                    float holdTime = Web.Sum("TouchHoldTime", c, 0.35f, Web.NoBuiltIn, null, -1, "Open");
                    // a tap (released) or a squeeze (held); v0.99.16: a click on empty air of a masked portrait is no touch
                    if (gAct == null && (gReleased || held >= holdTime) && !TouchBegin(c, lay, !gReleased, now))
                    {
                        gWaitUp = down;
                        TouchBack(now, TouchReachNow(now));
                        return gReachFrom;
                    }
                    if (gState == GReach)
                    {
                        float r = TouchReachNow(now);
                        ConversationLayout.TouchArt = r < 0.5f ? TouchReachArt : TouchArriveArt;
                        if (r >= 1f && gAct != null)
                        {
                            SetTouchState(gAct.Squeeze ? GSqueeze : GTap, now);
                            // v0.99.11 (user 12-23 02:18): the wobble plays once when the squeeze starts (hand arrived, hold frame up); never on a tap
                            if (gAct.Squeeze && Retaliation.SqueezeClip != null) PlaySqueezeWobble(c, gAct.Part);
                            if (gAct.Squeeze) StartSqueezeWarp(c, gAct);   // v0.99.15 squeeze warp (test build)
                        }
                        return r;
                    }
                    ConversationLayout.TouchArt = TouchHoldArt;
                    if (gState == GTap) { if (now - gStateAt >= gFrameTime) TouchBack(now, 1f); return 1f; }
                    // squeeze: lasts while held; held too long = one step worse
                    if (gReleased || !down) { TouchBack(now, 1f); return 1f; }
                    if (gAct != null && gNextWorse > 0f && now >= gNextWorse) SqueezeWorse(c, now);
                    return 1f;
                }
                case GBack:
                {
                    float u = Mathf.Clamp01((now - gStateAt) / Mathf.Max(0.01f, gFrameTime));
                    ConversationLayout.TouchArt = gReachFrom > 0.5f && u < 0.5f ? TouchArriveArt : null;
                    if (u >= 1f) { SetTouchState(GIdle, now); ConversationLayout.TouchArt = null; return 0f; }
                    return gReachFrom * (1f - u);
                }
            }
            return 0f;
        }

        void SetTouchState(int s, float now)
        {
            gState = s; gStateAt = now;
            DpMood.SetAnimationPaused(s != GIdle);   // v0.99.26: the portrait animation holds from the hand's first move until it is back
        }

        // v0.99.15 squeeze warp (TEST build, hands thread review): the portrait dents at the click while the squeeze is held
        // and springs back on release. Radius per part = Web [Sum:SqueezeWarpRadius] (no body masks yet); all PROVISIONAL.
        // Setting: Web [Sum:SqueezeWarpOn] (0 = off).
        void StartSqueezeWarp(SocialContext c, TouchAct a)
        {
            try
            {
                Dictionary<string, float> v = a.V;
                if (Web.Sum("SqueezeWarpOn", c, 1f, Web.NoBuiltIn, v, null, -1, a.Part) <= 0f) return;
                float r = Web.Sum("SqueezeWarpRadius", c, 0.12f, Web.NoBuiltIn, v, null, -1, a.Part);
                float depth = Web.Sum("SqueezeWarpDepth", c, 0.18f, Web.NoBuiltIn, v, null, -1, a.Part);
                float bulge = Web.Sum("SqueezeWarpBulge", c, 0.1f, Web.NoBuiltIn, v, null, -1, a.Part);
                float inTime = Web.Sum("SqueezeWarpIn", c, 0.12f, Web.NoBuiltIn, v, null, -1, a.Part);
                float spring = Web.Sum("SqueezeWarpSpring", c, 0.45f, Web.NoBuiltIn, v, null, -1, a.Part);
                float cx, cy;
                v.TryGetValue("ClickX", out cx); v.TryGetValue("ClickY", out cy);
                InWorldPortrait.WarpSqueeze(cx, cy, r, depth, bulge, inTime, spring);
                // v0.99.21 (user 12-23 05:27 local): with a body mask under the fingers, the painted area shapes the dent
                // (ellipse from the area, scaled and clamped per part) and its blurred outline weights the push.
                string shape = "round";
                if (a.Mask != null && Web.Sum("SqueezeWarpFromMask", c, 1f, Web.NoBuiltIn, v, null, -1, a.Part) > 0f)
                {
                    int blur = Mathf.RoundToInt(Web.Sum("SqueezeWarpMaskBlur", c, 3f, Web.NoBuiltIn, v, null, -1, a.Part));
                    BodyMask.Blob bl = BodyMask.BlobAt(a.Mask, cx, cy, blur);
                    if (bl != null)
                    {
                        float scale = Web.Sum("SqueezeWarpBlobScale", c, 0.8f, Web.NoBuiltIn, v, null, -1, a.Part);
                        float lo = Web.Sum("SqueezeWarpBlobMin", c, 0.04f, Web.NoBuiltIn, v, null, -1, a.Part);
                        float hi = Web.Sum("SqueezeWarpBlobMax", c, 0.2f, Web.NoBuiltIn, v, null, -1, a.Part);
                        float round = Mathf.Clamp01(Web.Sum("SqueezeWarpBlobRound", c, 0.45f, Web.NoBuiltIn, v, null, -1, a.Part));
                        float mix = Web.Sum("SqueezeWarpMaskWeight", c, 0.75f, Web.NoBuiltIn, v, null, -1, a.Part);
                        float ea = Mathf.Clamp(bl.A * scale, lo, Mathf.Max(lo, hi));
                        float eb = Mathf.Clamp(bl.B * scale, lo, Mathf.Max(lo, hi));
                        eb = Mathf.Max(eb, ea * round);   // never a thin sliver
                        InWorldPortrait.WarpShape(ea, eb, bl.Cos, bl.Sin, bl.Weight, bl.W, bl.H, mix);
                        shape = string.Format("mask {0} ({1} cells) ellipse {2:0.000} x {3:0.000}", a.Mask.File, bl.Cells, ea, eb);
                    }
                }
                Log("Interact: squeeze warp at {0:0.00},{1:0.00} radius {2:0.00} ({3}), {4}.", cx, cy, r, a.Part, shape);
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Squeeze warp failed: " + e.Message); }
        }
        float TouchReachNow(float now) { return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - gStateAt) / Mathf.Max(0.01f, gReachTime))); }
        void TouchBack(float now, float from)
        {
            InWorldPortrait.WarpRelease();   // v0.99.15: the squeeze warp springs back (nothing when no warp runs)
            gReachFrom = from;
            gNextWorse = -1f;
            if (Input.GetMouseButton(0)) gWaitUp = true;   // a new touch needs a new press
            SetTouchState(GBack, now);
        }

        // ---------------- the act ----------------
        bool TouchBegin(SocialContext c, ConversationLayout lay, bool squeeze, float now)
        {
            c.Touches++;
            var v = TouchVars(c, lay, squeeze);
            string part = Web.FirstWord("TouchPart", c, "Body", null, -1, "Open", v) ?? "Body";
            if (part == "None")
            {
                // v0.99.16: [First:TouchPart] says the click is on no body (empty air of a masked portrait): no act, no cooldown
                c.Touches--;
                if (TouchInviteWindowOn(c)) Debug.Log(string.Format(LogTag + "Interact: touch missed the body (click {0:0.00},{1:0.00}, zoom {2:0.00}), no touch.", v["ClickX"], v["ClickY"], lookZ));
                else Log("Interact: touch missed the body (click {0:0.00},{1:0.00}), no touch.", v["ClickX"], v["ClickY"]);
                return false;
            }
            gReadyAt = now + Web.Sum("TouchCooldown", c, 1f, Web.NoBuiltIn, null, -1, "Open");
            foreach (string p in TouchParts) v[p] = p == part ? 1f : 0f;
            TouchInviteVars(c, part, v);   // v0.99.27: the invite window's numbers (InviteOn, Invited)
            var a = new TouchAct { Part = part, Squeeze = squeeze, V = v, Mask = gLastMask };
            gAct = a;
            float score = Web.Sum("TouchWelcome", c, 0f, Web.NoBuiltIn, v, null, -1, part);
            v["Score"] = score;
            a.Consent = Web.FirstWord("TouchConsent", c, "Unwelcome", null, -1, part, v) ?? "Unwelcome";
            if (squeeze)
            {
                float tol = Web.Sum("TouchHoldTolerance", c, 0f, Web.NoBuiltIn, v, null, -1, a.Consent);
                gNextWorse = tol > 0f ? now + tol : -1f;
            }
            Log("Interact: touch {0} {1} (click {2:0.00},{3:0.00}, Lower {4}), touch {5} this talk.",
                squeeze ? "squeeze" : "tap", part, v["ClickX"], v["ClickY"], v["Lower"], c.Touches);
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Interact: touch welcome {0:0.0} -> {1}.", score, a.Consent));   // hidden values: tester log only
            TouchFeel(c, a, false);
            return true;
        }

        // a squeeze held past the NPC's tolerance: consent one step worse, rolled again
        void SqueezeWorse(SocialContext c, float now)
        {
            TouchAct a = gAct;
            string worse = a.Consent == "Welcome" ? "Tolerated" : "Unwelcome";
            a.Steps++;
            a.V["HeldSteps"] = a.Steps;
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Interact: touch squeeze held past the tolerance ({0} -> {1}).", a.Consent, worse));
            a.Consent = worse;
            float tol = worse == "Unwelcome" ? 0f : Web.Sum("TouchHoldTolerance", c, 0f, Web.NoBuiltIn, a.V, null, -1, worse);
            gNextWorse = tol > 0f ? now + tol : -1f;
            TouchFeel(c, a, true);
        }

        static readonly string[] TouchParts = { "Breasts", "Butt", "Crotch", "Chest", "Body" };

        Dictionary<string, float> TouchVars(SocialContext c, ConversationLayout lay, bool squeeze)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Squeeze", squeeze ? 1f : 0f }, { "Lower", 0f }, { "ClickX", 0.5f }, { "ClickY", 0.5f },
                { "Touches", c.Touches }, { "Witnesses", 0f }, { "Roll", SocialActs.Roll(c, "touchroll") }, { "HeldSteps", 0f },
                { "HasBreasts", 0f }, { "HasButt", 0f }, { "HasCrotch", 0f }, { "Parts", 0f }, { "QuestNpc", 0f }
            };
            try
            {
                Rect pr = lay != null ? lay.PortraitScreenRect() : new Rect();
                Vector2 gm = new Vector2(gPressPos.x, Screen.height - gPressPos.y);
                float cu, cv;
                if (LookScreenToPortrait(gm, out cu, out cv))
                {
                    // v0.99.29: the spot of the picture under the click with the look zoom / pan undone (was the unzoomed rect)
                    v["ClickX"] = Mathf.Clamp01(cu);
                    v["ClickY"] = Mathf.Clamp01(cv);
                }
                else if (pr.height > 1f && pr.width > 1f)
                {
                    v["ClickX"] = Mathf.Clamp01((gm.x - pr.x) / pr.width);
                    v["ClickY"] = Mathf.Clamp01((gm.y - pr.y) / pr.height);
                }
            }
            catch { }
            try
            {
                string mood = LowerMoodNow();
                if (CMTest.Sandbox && CMTest.FakeLower >= 0) mood = CMTest.FakeLower == 1 ? "Neutral" : null;
                v["Lower"] = mood != null ? 1f : 0f;
                List<string> parts = LowerLookParts(mood ?? "Neutral");
                foreach (string p in parts) if (p == "Breasts" || p == "Butt" || p == "Crotch") { v["Has" + p] = 1f; v["Parts"] += 1f; }
            }
            catch { }
            // v0.99.16 body masks: the part painted under the click on the shown image (none = old behaviour)
            gLastMask = null;
            v["HasMask"] = 0f; v["MaskBreasts"] = 0f; v["MaskButt"] = 0f; v["MaskCrotch"] = 0f; v["MaskCrotchAny"] = 0f; v["OnArt"] = 1f;
            try
            {
                Texture shown = Instance != null && Instance.activeWindow != null ? WindowPortrait(Instance.activeWindow) : null;
                string img = PortraitName(shown);
                DaggerfallWorkshop.Game.TalkManager tm = DaggerfallWorkshop.Game.TalkManager.Instance;
                DaggerfallWorkshop.Game.StaticNPC npc = tm != null && tm.CurrentNPCType == DaggerfallWorkshop.Game.TalkManager.NPCType.Static ? tm.StaticNPC : null;
                BodyMask.Mask m = BodyMaskFor(npc, img) ?? BodyMask.FromPng(img);   // v0.99.17: the NPC's sidecar record, else a 0.99.16 PNG
                if (CMTest.Sandbox && CMTest.FakeMaskPart >= 0)
                    m = new BodyMask.Mask { W = 1, H = 1, AnyCrotch = true, File = "CMTest", Parts = new[] { (byte)CMTest.FakeMaskPart } };
                gLastMask = m;
                if (m != null)
                {
                    v["HasMask"] = 1f;
                    v["MaskCrotchAny"] = m.AnyCrotch ? 1f : 0f;
                    int part = BodyMask.PartAt(m, v["ClickX"], v["ClickY"]);
                    if (part == BodyMask.PartBreasts) v["MaskBreasts"] = 1f;
                    else if (part == BodyMask.PartButt) v["MaskButt"] = 1f;
                    else if (part == BodyMask.PartCrotch) v["MaskCrotch"] = 1f;
                }
                v["OnArt"] = BodyMask.AlphaAt(shown, v["ClickX"], v["ClickY"]) >= 0.5f ? 1f : 0f;
                if (HiddenLog) Debug.Log(LogTag + string.Format("Touch: mask {0} for {1}, at {2:0.00},{3:0.00}: B{4} Bu{5} C{6} art{7}.",
                    m != null ? m.File : "none", img ?? "?", v["ClickX"], v["ClickY"], v["MaskBreasts"], v["MaskButt"], v["MaskCrotch"], v["OnArt"]));
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Touch: body mask read failed: " + e.Message); }
            try { v["Witnesses"] = Retaliation.Witnesses(); } catch { }
            try { v["QuestNpc"] = Retaliation.IsQuestNpc(c) ? 1f : 0f; } catch { }
            int cap = Mathf.RoundToInt(Web.Sum("TouchCap", c, 3f, Web.NoBuiltIn, v, null, -1, "Open"));
            v["Over"] = Mathf.Max(0, c.Touches - cap);
            return v;
        }

        // Quest NPCs keep words and faces only (user standing rule): no slap, bust or flight
        internal static string QuestSafeTouch(SocialContext c, string reaction)
        {
            string bound = Retaliation.BoundSwap(c, "Touch", reaction);   // v0.99.36 Role Prisoner: tied up (Slap -> Flinch, Bust / Flee -> Plead)
            if (bound != reaction) return bound;
            if (reaction != "Slap" && reaction != "Bust" && reaction != "Flee") return reaction;
            return Retaliation.IsQuestNpc(c) ? "Flinch" : reaction;
        }

        void TouchFeel(SocialContext c, TouchAct a, bool held)
        {
            a.V["Roll"] = SocialActs.Roll(c, "touchroll");
            string reaction = Web.FirstWord("TouchReaction", c, "Flinch", null, -1, a.Consent, a.V) ?? "Flinch";
            if (QuestSafeTouch(c, reaction) != reaction) { if (Retaliation.IsQuestNpc(c)) Retaliation.QuestBlocked("touch reaction " + reaction); reaction = QuestSafeTouch(c, reaction); }
            if (held && reaction == a.Reaction) return;   // held on, same feeling: nothing new to say
            a.Reaction = reaction;
            c.TouchReaction = reaction;
            bool sore = !held && a.V["Over"] >= 1f && a.Consent != "Unwelcome";
            string kind = a.Squeeze ? "Squeeze" : "Tap";
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Interact: touch at {0}: {1} {2}, consent {3} -> {4}{5}.", c.Npc.Key, kind, a.Part, a.Consent, reaction, sore ? " (sore)" : ""));
            NpcDisposition.Change(c, "Touch" + reaction, 2, "touched (" + a.Part.ToLowerInvariant() + ", " + kind.ToLowerInvariant() + ")", a.V);
            try { Face.Request("Touched:" + reaction, reaction == "Enjoy" || reaction == "Tease" ? "Hap" : "Ang", 0f, "touched (" + reaction + ")", a.V); } catch { }
            try { LowerPose.Moment(c, "Touched:" + reaction, a.V); } catch { }
            string mood = SvcMood();
            var keys = new List<string>();
            if (sore) keys.AddRange(new[] { "Interact:Touch:Sore:" + a.Part + ":" + mood, "Interact:Touch:Sore:" + a.Part, "Interact:Touch:Sore:" + mood, "Interact:Touch:Sore" });
            keys.AddRange(new[] {
                "Interact:Touch:" + reaction + ":" + kind + ":" + a.Part + ":" + mood, "Interact:Touch:" + reaction + ":" + kind + ":" + a.Part,
                "Interact:Touch:" + reaction + ":" + a.Part + ":" + mood, "Interact:Touch:" + reaction + ":" + a.Part,
                "Interact:Touch:" + reaction + ":" + mood, "Interact:Touch:" + reaction });
            string line = ContextualResponses.FindKeys(c, keys, null);
            if (line == null) Log("Interact: no touch line yet for {0} (writer keys pending).", keys[keys.Count - 1]);
            float delay = Web.Sum("TouchReactDelay", c, 0.6f, Web.NoBuiltIn, a.V, null, -1, reaction);
            // the NPC breaks off a squeeze it won't stand
            if (reaction == "Slap" || reaction == "Bust" || reaction == "Flee") { gNextWorse = -1f; if (gState == GSqueeze) TouchBack(Time.unscaledTime, 1f); }
            TouchAct act = a;
            QueueReaction(delay, speak => TouchReact(c, act, reaction, line, speak));
        }

        void TouchReact(SocialContext c, TouchAct a, string reaction, string line, bool speak)
        {
            if (!speak) line = null;   // talk already closed: consequences only
            if (QuestSafeTouch(c, reaction) != reaction) { if (Retaliation.IsQuestNpc(c)) Retaliation.QuestBlocked("touch reaction " + reaction); reaction = QuestSafeTouch(c, reaction); }
            switch (reaction)
            {
                case "Slap":
                {
                    Say(line);
                    Retaliation.HitPlan h = null;
                    try { h = Retaliation.WitnessHit(c, false); } catch { }
                    if (h != null) { if (speak) QueueHit(c, h); else Retaliation.ApplyHit(c, h); }
                    if (speak) TouchDoubleDown(c, a, reaction);   // v0.99.22
                    return;
                }
                case "Bust":
                {
                    // the usual retaliation path: the NPC's own consequence profile (fine, fee, guards, throw out, spells...)
                    Say(line);
                    Retaliation.Read r = null;
                    try { r = Retaliation.Assess(c); } catch { }
                    string acted = null;
                    var tried = new List<string>();
                    Retaliation.PendingHit = null;
                    for (int i = 0; i < 4 && acted == null && r != null; i++)
                    {
                        string act = Retaliation.Choose(c, r, false, tried);
                        if (act == null) break;
                        tried.Add(act);
                        if (!speak && (act == "Fee" || act == "Fine")) continue;
                        acted = Retaliation.Do(c, r, act);
                        Log("Interact: touch bust {0} -> {1}.", act, acted ?? "not possible now");
                    }
                    if (Retaliation.PendingHit != null) { if (speak) QueueHit(c, Retaliation.PendingHit); Retaliation.PendingHit = null; }
                    if (speak && (acted == "Fee" || acted == "Fine")) ContextualResponses.Raise(c, ContextualResponses.Kind.Penalty, acted, false, false, "Touch");
                    if (acted == "Arrest") { c.Npc.WalkedOut = true; if (speak) ScheduleWalkOut(2.4f, false); }
                    return;
                }
                case "Flee":
                    Say(line);
                    c.Npc.WalkedOut = true;
                    if (speak) ScheduleWalkOut(1.6f, false);
                    return;
                default:
                    Say(line);
                    if (speak) TouchDoubleDown(c, a, reaction);   // v0.99.22 (Enjoy / Tease / Flinch)
                    if (speak && reaction == "Enjoy" && !TouchInviteWindowOn(c)) TouchInviteQueue(c, "Touch:Enjoy");   // v0.99.27
                    return;
            }
        }

        // v0.99.22 DOUBLE DOWN: after Enjoy / Tease / Flinch / Slap (never Bust / Flee) the bold compliment is offered.
        void TouchDoubleDown(SocialContext c, TouchAct a, string reaction)
        {
            if (reaction != "Enjoy" && reaction != "Tease" && reaction != "Flinch" && reaction != "Slap") return;
            if (TouchInviteWindowOn(c)) return;   // v0.99.27: an invited touch needs no bold excuse
            try
            {
                var ex = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Squeeze", a != null && a.Squeeze ? 1f : 0f } };
                DoubleDownOffer(c, "Touch:" + reaction, ex);
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Double down offer (touch): " + e.Message); }
        }

        // ---------------- self-check "Touch" ----------------
        internal static string TouchTestRun()
        {
            var bad = new List<string>();
            Vector2 sz;
            foreach (string n in new[] { TouchReachArt, TouchArriveArt, TouchHoldArt })
                if (HandTexture(n, out sz) == null || sz.x < 1f) bad.Add(n + " missing");
            foreach (string t in new[] { "TouchHoldTime", "TouchCooldown", "TouchReachTime", "TouchWelcome", "TouchHoldTolerance", "TouchCap", "TouchReactDelay", "TouchAllowed" })
                if (!Web.HasTable("Sum", t)) bad.Add("no Sum:" + t);
            foreach (string t in new[] { "TouchPart", "TouchConsent", "TouchReaction" })
                if (!Web.HasTable("First", t)) bad.Add("no First:" + t);
            foreach (string t in new[] { "SqueezeWarpOn", "SqueezeWarpRadius", "SqueezeWarpDepth", "SqueezeWarpBulge", "SqueezeWarpIn", "SqueezeWarpSpring",
                "SqueezeWarpFromMask", "SqueezeWarpBlobScale", "SqueezeWarpBlobMin", "SqueezeWarpBlobMax", "SqueezeWarpBlobRound", "SqueezeWarpMaskWeight", "SqueezeWarpMaskBlur" })
                if (!Web.HasTable("Sum", t)) bad.Add("no Sum:" + t);   // v0.99.15
            string bm = BodyMask.TestRun();
            if (bm != "ok") bad.Add("body mask: " + bm);   // v0.99.16
            string warp = InWorldPortrait.WarpTestRun();
            if (warp != "ok") bad.Add("squeeze warp: " + warp);
            int keep = Retaliation.QuestNpcTestForce;
            try
            {
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-touch-selftest" } };
                Retaliation.QuestNpcTestForce = 1;
                foreach (string r in new[] { "Slap", "Bust", "Flee" })
                    if (QuestSafeTouch(c, r) != "Flinch") bad.Add("quest NPC kept " + r);
                if (QuestSafeTouch(c, "Enjoy") != "Enjoy") bad.Add("harmless touch reaction changed");
                Retaliation.QuestNpcTestForce = 0;
                if (QuestSafeTouch(c, "Bust") != "Bust") bad.Add("non-quest NPC protected");
                // the part: one tag = that part; the Upper knows Chest / Body only; nothing tagged = Body
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Lower", 1 }, { "ClickY", 0.3f }, { "HasBreasts", 0 }, { "HasButt", 1 }, { "HasCrotch", 0 }, { "Parts", 1 } };
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", v) != "Butt") bad.Add("part Butt");
                v["HasButt"] = 0; v["Parts"] = 0;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", v) != "Body") bad.Add("part untagged");
                v["Lower"] = 0; v["HasBreasts"] = 1; v["Parts"] = 1; v["ClickY"] = 0.7f;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", v) != "Chest") bad.Add("part Chest");
                v["ClickY"] = 0.1f;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", v) != "Body") bad.Add("part Upper face");
                // v0.99.16 body masks: the mask decides over tags and height; empty air = None; no mask = the old rows
                var m = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Lower", 1 }, { "ClickY", 0.2f }, { "HasBreasts", 1 }, { "HasButt", 1 }, { "HasCrotch", 1 }, { "Parts", 3 },
                    { "HasMask", 1 }, { "OnArt", 1 }, { "MaskBreasts", 0 }, { "MaskButt", 0 }, { "MaskCrotch", 1 }, { "MaskCrotchAny", 1 } };
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Crotch") bad.Add("mask Crotch (high click)");
                m["MaskCrotch"] = 0; m["MaskButt"] = 1; m["ClickY"] = 0.8f;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Butt") bad.Add("mask Butt");
                m["MaskButt"] = 0; m["MaskBreasts"] = 1;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Breasts") bad.Add("mask Breasts (low click)");
                m["MaskBreasts"] = 0;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Body") bad.Add("mask unpainted");
                m["OnArt"] = 0; m["MaskBreasts"] = 1;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "None") bad.Add("mask empty air");
                m["OnArt"] = 1; m["Lower"] = 0;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Chest") bad.Add("mask Upper Chest");
                m["MaskBreasts"] = 0;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Body") bad.Add("mask Upper Body");
                m["HasMask"] = 0; m["Lower"] = 1; m["OnArt"] = 0; m["ClickY"] = 0.8f; m["MaskCrotch"] = 1;
                if (Web.FirstWord("TouchPart", c, "?", null, -1, "Open", m) != "Crotch") bad.Add("no mask: old rows");
                foreach (string con in new[] { "Welcome", "Tolerated", "Unwelcome" })
                {
                    var rv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Roll", 0.5f }, { "Squeeze", 0 }, { "Witnesses", 0 }, { "HeldSteps", 0 }, { "Over", 0 } };
                    string r = Web.FirstWord("TouchReaction", c, null, null, -1, con, rv);
                    if (string.IsNullOrEmpty(r)) bad.Add("no reaction for " + con);
                }
            }
            catch (Exception ex) { bad.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            finally { Retaliation.QuestNpcTestForce = keep; }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }
}
