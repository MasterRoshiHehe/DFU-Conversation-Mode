// Conversation Mode - face engine, step 1 (v0.87.0; planner spec research/portrait-mood-overhaul-brainstorm.md, user 2026-12-21
// 06:37 "all 8 ideas as ONE system", 06:40 GO + CM owns the face, 15:53 "have everything we queued up build").
//
// "What the NPC feels right now" -> what the upper (and Lower) portrait shows. Step 1 = the engine with the SAME faces as before:
//   - Face.Request(moment, face, seconds, why): every place that used to call DpMood.Mood directly (34 call sites) now names a
//     MOMENT. Web.txt decides the face ([First:FaceReact]: Ang | Hap | Neutral | Skip), how long it holds ([Sum:FaceHold],
//     0 = the rest of the talk), its priority ([Sum:FacePriority]) and a minimum hold ([Sum:FaceMinHold]) - Choice = the moment.
//     The call site's old face and seconds are the built-in rule (parity log), so the Web rows start out as today's behaviour.
//   - Face.Overlay(moment, kind, why): the Win / Los reaction overlays ([First:FaceOverlay]: Win | Los | None).
//   - One stack instead of 34 independent timers: a timed face sits on top of the lasting face, which sits on top of the REST
//     face; when a timed face ends the portrait goes back to the lasting / rest face (before, DP went back to reputation).
//   - REST face: [First:FaceRest] at talk start (Rep = Dynamic Portraits' reputation read, as before; Ang | Hap | Neutral).
//     With DP 1.10.0+ (MoodApiVersion 2) CM owns the face for the whole talk (DP's own two-roll streak shift is off; CM reads
//     DP's roll counters and asks [First:FaceReact] for Roll:WinStreak / Roll:LosStreak instead).
//   - INNER STATE (hidden, memory only, never saved, never shown): FEEL (-100..100) from [Sum:FeelStart] at talk start, moved by
//     every moment ([Sum:FeelShift], Choice = the moment; opinion changes pass Delta), easing back towards the start
//     ([Sum:FeelSettle] points per second); INTENSITY 0..1 from [Sum:FeelIntensity]. Web numbers Feel / FeelStart / FeelIntensity.
//     Step 1 only tracks it (tester log, CMTest.FaceState); steps 2-4 let it drive the rest face, line faces, masks and drift.
// Setting Mood > FaceSystem (on). Off = the old direct DpMood calls.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public static class Face
    {
        public static bool Enabled = true;   // Mood > FaceSystem

        // ---- per talk, memory only ----
        static object talk;
        static string rest = "Rep";      // Rep | Ang | Hap | "" (neutral)
        static string lasting;           // null = none; "" = neutral; Ang; Hap
        static string timed;             // null = none
        static float timedUntil, timedSince;
        static float timedPri;
        static string pushed;            // what DP was last told (null = nothing yet this talk)
        static float settleRate;
        static float restSince, restHold, restCheckAt;
        public static float Hostile;   // v0.89.2 (user 16:03: still smiling after a punch): hostile moments this talk ([Sum:FaceHostile]); Web var Hostile   // v0.87.1 step 2: the rest face follows the feel (hysteresis + minimum hold)
        // v0.87.2 step 3: expressiveness, social mask, leaks
        internal static float Expressiveness = 1f;
        static string trueRest = "";     // what the feel says (the mask may cover it)
        static string mask;              // null = none; "Hap" professional smile; "" composed
        static float leakAt, leakEvery;
        static bool leakNoticed;
        internal static int Leaks;
        // v0.87.3 step 4: idle drift + moment faces
        static float idleCheckAt;
        static bool impatientShown, greetDone;
        static int rollSeen = -1;
        internal static float Feel, FeelStart, Intensity;
        internal static string LastMoment, LastFace, LastShown;
        internal static int Requests, Skipped;

        static float Now { get { return Time.unscaledTime; } }

        static string Word(string face) { return face == "Ang" ? "Ang" : face == "Hap" ? "Hap" : "Neutral"; }
        static string FromWord(string w)
        {
            if (string.IsNullOrEmpty(w)) return null;
            if (w.Equals("Ang", StringComparison.OrdinalIgnoreCase) || w.Equals("Angry", StringComparison.OrdinalIgnoreCase)) return "Ang";
            if (w.Equals("Hap", StringComparison.OrdinalIgnoreCase) || w.Equals("Happy", StringComparison.OrdinalIgnoreCase)) return "Hap";
            if (w.Equals("Neutral", StringComparison.OrdinalIgnoreCase) || w.Equals("None", StringComparison.OrdinalIgnoreCase)) return "";
            return null;   // Skip / unknown
        }

        // The lasting Ang / Hap set in this talk (null = none or neutral), as DpMood.Lasting was.
        internal static string Lasting
        {
            get
            {
                if (!Enabled) return DpMood.Lasting;
                return ReferenceEquals(Social.Current, talk) && !string.IsNullOrEmpty(lasting) ? lasting : null;
            }
        }

        // What the portrait is showing now ("Ang" | "Hap" | "" | "Rep").
        internal static string Shown
        {
            get
            {
                if (timed != null && Now < timedUntil) return timed;
                if (lasting != null) return lasting;
                return rest;
            }
        }

        static void SyncTalk()
        {
            object cur = Social.Current;
            if (ReferenceEquals(cur, talk)) return;
            talk = cur;
            lasting = null; timed = null; pushed = null;
        }

        static Dictionary<string, float> Vars(Dictionary<string, float> extra)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Feel", Feel }, { "FeelStart", FeelStart }, { "FeelIntensity", Intensity },
                { "Expressiveness", Expressiveness }, { "Masked", mask != null ? 1f : 0f }, { "Hostile", Hostile } };
            if (extra != null) foreach (var kv in extra) v[kv.Key] = kv.Value;
            return v;
        }

        // ---------------- Talk start / end ----------------
        public static void Begin(SocialContext c)
        {
            talk = Social.Current;
            lasting = null; timed = null; pushed = null; LastMoment = null; LastFace = null; Requests = 0; Skipped = 0;
            rollSeen = DpMood.RollSerial();
            Feel = FeelStart = 0f; Intensity = 0f; settleRate = 0f; rest = "Rep"; Hostile = 0f; Acts = 0;
            Expressiveness = 1f; trueRest = ""; mask = null; leakNoticed = false; Leaks = 0; impatientShown = false; greetDone = false;
            if (!Enabled) return;
            try
            {
                FeelStart = Mathf.Clamp(Web.Sum("FeelStart", c, 0f, Web.NoBuiltIn), -100f, 100f);
                Feel = FeelStart;
                Intensity = Mathf.Clamp01(Web.Sum("FeelIntensity", c, 0f, Web.NoBuiltIn, Vars(null)));
                settleRate = Mathf.Max(0f, Web.Sum("FeelSettle", c, 0f, Web.NoBuiltIn, Vars(null)));
                Expressiveness = Mathf.Clamp(Web.Sum("FaceExpressiveness", c, 1f, Web.NoBuiltIn, Vars(null)), 0.2f, 2f);
                trueRest = EvalRest(c, "Rep");
                mask = EvalMask(c);
                rest = mask ?? trueRest;
                leakEvery = Mathf.Max(1f, Web.Sum("FaceLeakEvery", c, 6f, Web.NoBuiltIn, Vars(null)));
                leakAt = Now + leakEvery;
                restSince = Now; restCheckAt = Now;
                restHold = Mathf.Max(0f, Web.Sum("FaceRestHold", c, 2f, Web.NoBuiltIn, Vars(null)));
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Face start: " + e.Message); }
            DpMood.SetRest(rest == "Rep" ? "rep" : rest);   // DP 1.10.0+: CM owns the face for this talk
            if (ConversationModeMain.HiddenLog)
                Debug.Log(string.Format("[ConversationMode] Face start: rest {0}{4}, feel {1:0.#} (intensity {2:0.##}, settle {3:0.##}/s, expressiveness {5:0.##}).",
                    rest == "Rep" ? "Rep" : Word(rest), Feel, Intensity, settleRate, mask != null ? " (mask over " + Word(trueRest) + ")" : "", Expressiveness));
        }

        public static void End()
        {
            DpMood.SetRest(null);   // DP decides again (vanilla talks, other mods)
            talk = null; lasting = null; timed = null; pushed = null;
        }

        // v0.87.1 step 2: [First:FaceRest] from the feel; own number RestWas (-1 Ang, 0 Neutral, 1 Hap) for hysteresis.
        static string EvalRest(SocialContext c, string was)
        {
            var v = Vars(new Dictionary<string, float> { { "RestWas", was == "Ang" ? -1f : was == "Hap" ? 1f : 0f } });
            string r = Web.First("FaceRest", c, null, -1, null, v) ?? "Neutral";
            return r.Equals("Rep", StringComparison.OrdinalIgnoreCase) ? "Rep" : (FromWord(r) ?? "");
        }

        static bool MidLine()
        {
            try { ConversationModeMain m = ConversationModeMain.Instance; ConversationLayout l = m != null ? m.CurrentLayout() : null; return l != null && l.IsTalking; }
            catch { return false; }
        }

        // v0.87.2 step 3: SOCIAL MASK ([First:FaceMask]: Hap = a professional smile, Neutral = composure, None = no mask).
        static string EvalMask(SocialContext c)
        {
            string m = Web.First("FaceMask", c, null, -1, null, Vars(new Dictionary<string, float> { { "RestWas", trueRest == "Ang" ? -1f : trueRest == "Hap" ? 1f : 0f } }));
            if (string.IsNullOrEmpty(m) || m.Equals("None", StringComparison.OrdinalIgnoreCase)) return null;
            return FromWord(m);
        }

        // The rest face moves with the feel, never mid-sentence, at most once per [Sum:FaceRestHold] seconds.
        static void CheckRest()
        {
            if (Now < restCheckAt) return;
            restCheckAt = Now + 0.25f;
            if (Now - restSince < restHold || MidLine()) return;
            SocialContext c = Social.Current;
            string tr = EvalRest(c, trueRest);
            string mk = EvalMask(c);
            string r = mk ?? tr;
            trueRest = tr; mask = mk;
            if (r == rest) return;
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Face rest {0} -> {1} (feel {2:0.#}{3}).", rest == "Rep" ? "Rep" : Word(rest), r == "Rep" ? "Rep" : Word(r), Feel, mk != null ? ", mask over " + Word(tr) : ""));
            rest = r; restSince = Now;
            DpMood.SetRest(rest == "Rep" ? "rep" : rest);
            Apply();
        }

        // v0.87.2 step 3: LEAKS. While a mask covers a different true face, every [Sum:FaceLeakEvery] seconds the true face
        // may flash for [Sum:FaceLeakHold] seconds ([Sum:FaceLeak] chance, own number Gap = 1 or 2 face steps apart); a sharp
        // player is never told in words (v0.89.0, user 15:42: no flavour notices; [Sum:FaceLeakNotice] unused).
        static void CheckLeak()
        {
            if (mask == null || trueRest == mask || trueRest == "Rep" || Now < leakAt || MidLine()) return;
            leakAt = Now + leakEvery;
            SocialContext c = Social.Current;
            float gap = (trueRest == "Ang" && mask == "Hap") || (trueRest == "Hap" && mask == "Ang") ? 2f : 1f;
            var v = new Dictionary<string, float> { { "Gap", gap } };
            float chance = Mathf.Clamp01(Web.Sum("FaceLeak", c, 0f, Web.NoBuiltIn, Vars(v), null, -1, "Leak"));
            if (UnityEngine.Random.value >= chance) return;
            float hold = Mathf.Clamp(Web.Sum("FaceLeakHold", c, 0.6f, Web.NoBuiltIn, Vars(v), null, -1, "Leak"), 0.2f, 3f);
            Leaks++;
            Request("Leak:" + Word(trueRest), trueRest, hold, "the mask slips (" + Word(mask) + " over " + Word(trueRest) + ")", v);
            // v0.89.0 (user 15:42): no narration notice for a slip ("the polite face slips..."); only the face shows it.
        }

        // v0.87.1 step 2: LINE FACES. Each NPC line (SubtitleStyle.OnNewLine, before typing starts) may carry a face from
        // its section's mood key ([First:FaceLine]: Ang | Hap | Skip; LinePart:Happy / LinePart:Angry ...), held for
        // [Sum:FaceLineHold] seconds (own number Chars = the line's length), then the face eases back. A line face never
        // covers a lasting face or a stronger moment face.
        public static void OnLine(SocialContext c, string shown)
        {
            if (!Enabled || c == null) return;
            try
            {
                SyncTalk();
                var v = Vars(new Dictionary<string, float> { { "Chars", (shown ?? "").Length } });
                string w = Web.First("FaceLine", c, null, -1, "Line", v);
                string f = FromWord(w);
                if (f == null || f == "") return;
                if (lasting != null) return;
                float hold = Mathf.Clamp(Web.Sum("FaceLineHold", c, 3f, Web.NoBuiltIn, v, null, -1, "Line"), 0.5f, 12f);
                Request("Line:" + (f == "Hap" ? "Happy" : "Angry"), f, hold, "line mood");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Face line: " + e.Message); }
        }

        // ---------------- v0.87.3 step 4 ----------------
        // TONE MICRO-REACTION: the player's line in a tone shows a short expression before the answer
        // ([First:FaceTone] by tone x archetype / social group / feel: Ang | Hap | Skip; [Sum:FaceToneHold]).
        public static void OnPlayerLine()
        {
            if (!Enabled || Social.Current == null) return;
            try
            {
                SyncTalk();
                int tone = ConversationModeMain.CurTone();
                string w = Web.First("FaceTone", Social.Current, null, tone, null, Vars(null));
                string f = FromWord(w);
                if (f == null || f == "") return;
                float hold = Mathf.Clamp(Web.Sum("FaceToneHold", Social.Current, 1.2f, Web.NoBuiltIn, Vars(null), null, tone, "Tone"), 0.3f, 4f);
                Request("Tone:" + ContextualResponses.ToneName(tone) + ":" + (f == "Hap" ? "Happy" : "Angry"), f, hold, "tone reaction");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Face tone: " + e.Message); }
        }

        // IDLE DRIFT: in silences an occasional smile ([Sum:FaceIdleSmile] per [Sum:FaceIdleEvery] s) and impatience once the
        // player idles past [Sum:FacePatience] seconds (archetype patience, day mood).
        static void CheckIdle()
        {
            if (Now < idleCheckAt) return;
            SocialContext c = Social.Current;
            ConversationModeMain m = ConversationModeMain.Instance;
            if (c == null || m == null) return;
            float idle = m.IdleFor;
            float every = Mathf.Max(2f, Web.Sum("FaceIdleEvery", c, 8f, Web.NoBuiltIn, Vars(null)));
            idleCheckAt = Now + 1f;
            if (idle < 1f || MidLine()) { if (idle < 1f) impatientShown = false; return; }
            var v = new Dictionary<string, float> { { "Idle", idle } };
            float patience = Web.Sum("FacePatience", c, 25f, Web.NoBuiltIn, Vars(v));
            if (!impatientShown && idle >= patience)
            {
                impatientShown = true;
                Request("IdleImpatient", "Ang", 3f, "kept waiting " + idle.ToString("0") + " s", v);
                return;
            }
            if (idle % every < 1f && idle >= every)
            {
                float chance = Mathf.Clamp01(Web.Sum("FaceIdleSmile", c, 0f, Web.NoBuiltIn, Vars(v)));
                if (UnityEngine.Random.value < chance) Request("IdleSmile", "Hap", 1.5f, "a smile in the silence", v);
            }
        }

        // MOMENT FACES at the greeting, once the portrait is shown ([First:FaceGreet]: Reunion | Grudge | WitnessApprove |
        // WitnessDisapprove | None; own numbers AwayDays, Bonded, MemGrudge, WitnessGood, WitnessBad come from the Web).
        public static void OnPortraitShown()
        {
            if (!Enabled || greetDone) return;
            greetDone = true;
            SocialContext c = Social.Current;
            if (c == null) return;
            try
            {
                pushed = null;
                Apply();   // the face the engine has now, in case DP opened its window after the talk start
                int away = c.Npc != null ? NpcDisposition.AwayDays(c.Npc, Social.Today()) : 0;
                var v = new Dictionary<string, float> { { "AwayDays", away } };
                string g = Web.First("FaceGreet", c, null, -1, null, Vars(v));
                if (string.IsNullOrEmpty(g) || g.Equals("None", StringComparison.OrdinalIgnoreCase)) return;
                string built = g == "Reunion" || g == "WitnessApprove" ? "Hap" : "Ang";
                float sec = g == "Reunion" ? 4f : g == "Grudge" ? 6f : g == "WitnessApprove" ? 2f : 3f;
                Request("Greet:" + g, built, sec, "greeting moment", v);
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Face greeting: " + e.Message); }
        }

        // ---------------- Moments ----------------
        // face: "Ang" | "Hap" | "" / null (neutral); seconds <= 0 = the rest of the talk. These are the old built-in values.
        public static void Request(string moment, string face, float seconds, string why, Dictionary<string, float> vars = null)
        {
            if (!Enabled) { DpMood.Mood(face, seconds, why); return; }
            SyncTalk();
            SocialContext c = Social.Current;
            Requests++;
            LastMoment = moment;
            Coverage(c, moment);
            var v = Vars(vars);
            string w = Web.FirstWord("FaceReact", c, Word(face ?? ""), null, -1, moment, v) ?? Word(face ?? "");
            float hold = Web.Sum("FaceHold", c, seconds, Web.NoBuiltIn, v, null, -1, moment);   // v0.87.2: expressiveness scales holds, no parity any more
            float pri = Web.Sum("FacePriority", c, 1f, Web.NoBuiltIn, v, null, -1, moment);
            Shift(moment, vars);
            AddHostile(c, moment, v);
            if (w != null && w.Equals("Rest", StringComparison.OrdinalIgnoreCase))
            {
                // v0.87.3: back to the rest face (a grudge softened by an apology, a moment that is over)
                lasting = null; timed = null; LastFace = "Rest";
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face back to rest (" + moment + ": " + why + ")");
                Apply();
                return;
            }
            string f = FromWord(w);
            if (f == null) { Skipped++; if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face " + moment + ": skipped (" + why + ")."); return; }
            if (hold <= 0f)
            {
                lasting = f;
                timed = null;
            }
            else
            {
                if (lasting != null && f == lasting)
                {
                    Skipped++;
                    if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face " + Word(f) + " " + hold + "s (" + why + ") kept as the lasting " + Word(lasting) + ".");
                    return;
                }
                if (timed != null && Now < timedUntil)
                {
                    float minHold = Web.Sum("FaceMinHold", c, 0f, Web.NoBuiltIn, v, null, -1, moment);
                    if (pri < timedPri || (pri == timedPri && Now - timedSince < minHold))
                    {
                        Skipped++;
                        if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face " + Word(f) + " " + hold + "s (" + why + ") under the stronger " + Word(timed) + ".");
                        return;
                    }
                }
                timed = f; timedSince = Now; timedUntil = Now + hold; timedPri = pri;
            }
            LastFace = Word(f);
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face " + Word(f) + (hold > 0f ? " " + hold.ToString("0.#") + "s" : " (lasting)") + " (" + moment + ": " + why + ")");
            SubtitleStyle.NoteFace(f);
            Apply();
        }

        // v0.89.2: a hostile moment (punch, raised fists, threats...) counts toward Hostile; the social mask drops
        // ([First:FaceMask] Hostile row) and the rest face is checked again at once, not after the rest hold.
        static void AddHostile(SocialContext c, string moment, Dictionary<string, float> v)
        {
            try
            {
                float h = Web.Sum("FaceHostile", c, 0f, Web.NoBuiltIn, v, null, -1, moment);
                if (h > 0f) { Hostile += h; restSince = -999f; restCheckAt = 0f; if (c != null && c.Lower) LowerPose.Moment(c, "Hostile"); }   // v0.92.0
            }
            catch { }
        }

        // v0.90.1 (face audit A, user pick 16:21): ONE act hook. TownTalk.Record (which NpcDisposition.Change, Win,
        // AskPeek, Ejector, Peek.NoteRefused and Retaliation.Do call) passes every act of the current talk here as the moment
        // "Act:<key>". It moves the feel ([Sum:FeelShift]), counts toward Hostile ([Sum:FaceHostile]) and shows a face only
        // where [First:FaceReact] gives one (default Skip; rows by Kind:<word> from [First:MomentKind]). New acts need Web
        // rows only, no code. Call-site faces stay as they were.
        public static void OnAct(SocialContext c, string act, Dictionary<string, float> vars = null)
        {
            if (!Enabled || c == null || string.IsNullOrEmpty(act)) return;
            try
            {
                SyncTalk();
                string moment = "Act:" + act;
                Acts++;
                Coverage(c, moment);
                var v = Vars(vars);
                string w = Web.FirstWord("FaceReact", c, "Skip", null, -1, moment, v) ?? "Skip";
                if (w.Equals("Skip", StringComparison.OrdinalIgnoreCase))
                {
                    LastMoment = moment;
                    Shift(moment, vars);
                    AddHostile(c, moment, v);
                    return;
                }
                Request(moment, FromWord(w) ?? "", 4f, "act " + act, vars);
            }
            catch (Exception e) { if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face act " + act + ": " + e.Message); }
        }
        public static int Acts;   // acts seen this talk (CMTest / self-check)

        // v0.90.3 (face audit E): the face state for every Web table (only for the talk the face engine is running).
        static bool Live { get { return Enabled && talk != null && ReferenceEquals(talk, Social.Current); } }
        public static float HostileNow { get { return Live ? Hostile : 0f; } }
        public static float RequestsNow { get { return Live ? Requests : 0f; } }
        public static string LastMomentNow { get { return Live ? LastMoment : null; } }
        public static string ShownWord { get { if (!Live) return "None"; string s = Shown; return s == "Rep" ? "Rep" : Word(s); } }

        // v0.90.3 (face audit F): coverage. A moment or act with no [First:MomentKind] row is logged once per session
        // (debug log only), and the known act keys are checked by the self-check and Auto Test.
        internal static readonly HashSet<string> Unmapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static void Coverage(SocialContext c, string moment)
        {
            try
            {
                if (Unmapped.Contains(moment)) return;
                if (Web.MomentKind(c, moment) != "None") return;
                Unmapped.Add(moment);
                ConversationModeMain m = ConversationModeMain.Instance;
                if (m != null && m.DebugLogOn) Debug.Log("[ConversationMode] Face coverage: moment " + moment + " has no [First:MomentKind] row.");
            }
            catch { }
        }
        // Every act key the code records today (NpcDisposition.Change / TownTalk.Record). New keys: add here AND a
        // [First:MomentKind] row; the self-check fails until both exist.
        internal static readonly string[] KnownActs =
        {
            "PeekShown", "FistsRaised", "FistsRaisedGuards", "TonePassed", "ToneFailed", "PromotionEnvious", "PromotionProud",
            "DemandIgnored", "DemandRefused", "TooManyQuestions", "SpaceWarn", "SpaceStepBack", "SpaceDismissed", "ResponseEnded",
            "PunchAngry", "PunchLaugh", "PunchRespect", "PunchFlee", "PunchHitBack", "PunchGuards", "PunchThrowOut", "PunchRetaliate", "PunchScared",
            "PeekUnderpaid", "PeekThreat", "PeekSoftNo", "PeekPaid", "PeekOverstay", "PeekBeg", "PeekAgain", "PeekAsked", "PeekRefused",
            "Intimidated", "IntimidateFailed", "IntimidateBrave", "HolidayGreet", "HitLanded", "HitDodged", "FriendlyAnswer",
            "FistsDenied", "FistsDeal", "Donation", "Dismissed", "DemandPaid", "DemandHaggled", "DemandHaggleOffended", "DemandCalledOut",
            "BustedStaring", "BustedPatience", "BribeTheirPrice", "BribeTaken", "BribeRefused", "BribeOffended", "BribeAskedOffended",
            "AskRepeatRefused", "AskRepeatAnnoyed", "ApologyAccepted", "ThrownOut", "RetaliationFee", "RetaliationFine", "RetaliationHit",
            "ThreatGiveIn", "ThreatBetrayal", "Coerced",   // v0.94.0
            "DoubleDownWin", "DoubleDownFail",   // v0.99.22
            "TouchInviteAccept", "TouchInviteDecline", "TouchInviteTeaseWin", "TouchBribeWin", "TouchBribeFail",   // v0.99.27
        };

        // v0.90.2 (face audit D, user pick 16:21): ONE line mood for every line picker (Angry | Neutral | Happy section).
        // Built-in = today's disposition band (exact parity); [First:LineMood] may override it from the face state
        // (own numbers Mood = -1/0/1, Feel, Hostile...), so what the NPC says matches the face. Outside a talk the face
        // engine has begun (greeting before the portrait, other NPCs) the band is used as it is.
        public static string LineMood(int mood)
        {
            return LineMoodWord(mood < 0 ? "Angry" : mood > 0 ? "Happy" : "Neutral");
        }
        public static string LineMoodWord(string band)
        {
            string b = string.IsNullOrEmpty(band) ? "Neutral" : band;
            if (!Enabled) return b;
            try
            {
                SocialContext c = Social.Current;
                if (c == null || !ReferenceEquals(talk, c)) return b;
                var v = Vars(new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Mood", b == "Angry" ? -1f : b == "Happy" ? 1f : 0f } });
                string w = Web.FirstWord("LineMood", c, b, null, -1, null, v);
                return w == "Angry" || w == "Happy" || w == "Neutral" ? w : b;
            }
            catch { return b; }
        }

        // Win / Los reaction overlay (the old DpMood.React), through [First:FaceOverlay].
        // v0.90.0 (audit fix C, user pick 16:21): an overlay is a full moment too: it moves the feel ([Sum:FeelShift]) and
        // counts toward Hostile ([Sum:FaceHostile]), so rows such as ResponseWin / BribeTaken / IntimidateFailed fire.
        public static void Overlay(string moment, string kind, string why, Dictionary<string, float> vars = null)
        {
            if (!Enabled) { DpMood.React(kind, why); return; }
            SyncTalk();
            var v = Vars(vars);
            LastMoment = moment;
            Shift(moment, vars);
            AddHostile(Social.Current, moment, v);
            string k = Web.FirstWord("FaceOverlay", Social.Current, kind, null, -1, moment, v) ?? kind;
            if (string.IsNullOrEmpty(k) || k.Equals("None", StringComparison.OrdinalIgnoreCase)) { if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Face overlay " + moment + ": none."); return; }
            DpMood.React(k, why);
        }

        // A moment that moves the inner state only (opinion changes, rolls).
        public static void Shift(string moment, Dictionary<string, float> vars = null)
        {
            if (!Enabled || string.IsNullOrEmpty(moment)) return;
            try
            {
                SocialContext c = Social.Current;
                float d = Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(vars), null, -1, moment);
                if (d == 0f) return;
                float old = Feel;
                Feel = Mathf.Clamp(Feel + d, -100f, 100f);
                Intensity = Mathf.Clamp01(Web.Sum("FeelIntensity", c, 0f, Web.NoBuiltIn, Vars(null)));
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Feel {0:0.#} -> {1:0.#} ({2}).", old, Feel, moment));
            }
            catch { }
        }

        // The shown face -> Dynamic Portraits (only when it changes).
        static void Apply()
        {
            string s = Shown;
            if (s == pushed) return;
            pushed = s;
            if (s == "Rep") DpMood.Clear("face back to rest (reputation)");
            else DpMood.Push(s);
            LastShown = s;
        }

        // ---------------- Every frame (LateUpdate) ----------------
        public static void Tick()
        {
            if (!Enabled) return;
            if (timed != null && Now >= timedUntil)
            {
                timed = null;
                if (ReferenceEquals(Social.Current, talk)) Apply();
            }
            if (talk == null || !ReferenceEquals(Social.Current, talk)) return;
            if (settleRate > 0f && Feel != FeelStart)
            {
                float step = settleRate * Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                Feel = Mathf.Abs(FeelStart - Feel) <= step ? FeelStart : Feel + Mathf.Sign(FeelStart - Feel) * step;
            }
            CheckRest();
            CheckLeak();
            CheckIdle();
            // DP 1.10.0+: DP no longer shifts the mood after two won / lost answer rolls while CM owns the face; CM does it here.
            int serial = DpMood.RollSerial();
            if (serial >= 0 && serial != rollSeen)
            {
                rollSeen = serial;
                int win, los;
                DpMood.RollStreaks(out win, out los);
                Shift(win > 0 ? "Roll:Win" : "Roll:Los");
                if (los >= 2 && Shown != "Ang") Request("Roll:LosStreak", "Ang", 0f, los + " lost rolls in a row");
                else if (win >= 2 && Shown != "Hap") Request("Roll:WinStreak", "Hap", 0f, win + " won rolls in a row");
            }
        }

        // ---------------- CM Auto Test (CMTest.FaceState) ----------------
        internal static Dictionary<string, string> State()
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return new Dictionary<string, string>
            {
                { "Enabled", Enabled ? "1" : "0" },
                { "Rest", rest == "Rep" ? "Rep" : Word(rest) },
                { "Lasting", lasting == null ? "" : Word(lasting) },
                { "Timed", timed != null && Now < timedUntil ? Word(timed) : "" },
                { "TimedLeft", timed != null && Now < timedUntil ? (timedUntil - Now).ToString("0.00", ci) : "0" },
                { "Shown", Shown == "Rep" ? "Rep" : Word(Shown) },
                { "Feel", Feel.ToString("0.##", ci) },
                { "FeelStart", FeelStart.ToString("0.##", ci) },
                { "Intensity", Intensity.ToString("0.##", ci) },
                { "LastMoment", LastMoment ?? "" },
                { "LastFace", LastFace ?? "" },
                { "Requests", Requests.ToString() },
                { "Skipped", Skipped.ToString() },
                { "DpOwner", DpMood.OwnerApi ? "1" : "0" },
                { "TrueRest", Word(trueRest) },
                { "Mask", mask == null ? "" : Word(mask) },
                { "Expressiveness", Expressiveness.ToString("0.##", ci) },
                { "Leaks", Leaks.ToString() },
            };
        }

        // ---------------- Self-test ----------------
        // Every old call site's moment keeps its old face and hold; the stack goes back to lasting / rest; the inner state stays in range.
        static readonly string[][] Parity =
        {
            // moment, old face (Ang/Hap/Neutral), old seconds
            new[] { "ExpandedTalk:Happy", "Hap", "3" }, new[] { "ExpandedTalk:Angry", "Ang", "3" }, new[] { "ExpandedTalk:Neutral", "Neutral", "3" },
            new[] { "AskRepeat", "Ang", "4" }, new[] { "ResponseEscalation", "Ang", "0" }, new[] { "BribeOffended", "Ang", "0" },
            new[] { "LookWelcome", "Hap", "0" }, new[] { "Quest:Accept", "Hap", "6" }, new[] { "Quest:Decline", "Ang", "6" },
                        new[] { "OpinionDrop", "Ang", "4" }, new[] { "PeekExpected", "Ang", "0" }, new[] { "PeekUpper", "Neutral", "0" },
            new[] { "PeekWarning", "Ang", "0" }, new[] { "PeekOver", "Neutral", "0" }, new[] { "PeekDelighted", "Hap", "0" },
            new[] { "SpaceStepBack", "Ang", "4" }, new[] { "SpaceWarning", "Ang", "8" }, new[] { "SpaceDismissal", "Ang", "0" },
            new[] { "SilentTreatment", "Ang", "0" }, new[] { "Dismissed", "Ang", "0" }, new[] { "Punch", "Ang", "5" }, new[] { "Slap", "Ang", "5" },
            new[] { "EyesUp", "Ang", "5" }, new[] { "PersuadedToTalk", "Neutral", "0" }, new[] { "ThreatStoodUp", "Ang", "0" },
            new[] { "Roll:LosStreak", "Ang", "0" }, new[] { "Roll:WinStreak", "Hap", "0" },
        };
        static readonly string[][] OverlayParity =
        {
            new[] { "ResponseWin", "Win" }, new[] { "ResponseLos", "Los" }, new[] { "Response:Win:Apology", "Win" }, new[] { "Response:Los:Bribe", "Los" }, new[] { "AskRepeat", "Los" }, new[] { "Quest:Accept", "Win" },
            new[] { "Quest:Decline", "Los" }, new[] { "RefusedBrushOff", "Los" }, new[] { "OpinionDrop", "Los" }, new[] { "EyesUp", "Los" },
            new[] { "BribeTaken", "Win" }, new[] { "BribeRefused", "Los" }, new[] { "IntimidateFailed", "Los" },
        };

        public static string TestRun()
        {
            var fails = new List<string>();
            bool was = Enabled;
            object talkWas = talk; string restWas = rest, lastingWas = lasting, timedWas = timed, pushedWas = pushed;
            float untilWas = timedUntil, sinceWas = timedSince, priWas = timedPri, feelWas = Feel, startWas = FeelStart, intWas = Intensity;
            try
            {
                if (!Web.Loaded) return "ok";
                foreach (string t in new[] { "First:FaceReact", "Sum:FaceHold", "Sum:FacePriority", "Sum:FaceMinHold", "First:FaceOverlay", "First:FaceRest",
                    "Sum:FeelStart", "Sum:FeelShift", "Sum:FeelSettle", "Sum:FeelIntensity", "Sum:FaceRestHold", "First:FaceLine", "Sum:FaceLineHold",
                    "Sum:FaceExpressiveness", "First:FaceMask", "Sum:FaceLeakEvery", "Sum:FaceLeak", "Sum:FaceLeakHold", "Sum:FaceLeakNotice",
                    "First:FaceTone", "Sum:FaceToneHold", "Sum:FacePatience", "Sum:FaceIdleEvery", "Sum:FaceIdleSmile", "First:FaceGreet", "Sum:FaceHostile" })
                    if (!Web.HasTable(t.Substring(0, t.IndexOf(':')), t.Substring(t.IndexOf(':') + 1))) fails.Add("Web.txt has no [" + t + "]");
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-face|0|0" }, NpcTags = new List<string>(), Gender = 0 };
                foreach (string[] p in Parity)
                {
                    float sec = float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture);
                    string w = Web.First("FaceReact", c, null, -1, p[0], Vars(null));
                    float h = Web.Sum("FaceHold", c, sec, Web.NoBuiltIn, Vars(null), null, -1, p[0]);
                    if (!string.Equals(w, p[1], StringComparison.OrdinalIgnoreCase)) fails.Add(p[0] + " face " + (w ?? "(none)") + ", was " + p[1]);
                    if (Mathf.Abs(h - sec) > 0.001f) fails.Add(p[0] + " hold " + h + ", was " + sec);
                }
                foreach (string[] p in OverlayParity)
                {
                    string k = Web.First("FaceOverlay", c, null, -1, p[0], Vars(null));
                    if (!string.Equals(k, p[1], StringComparison.OrdinalIgnoreCase)) fails.Add(p[0] + " overlay " + (k ?? "(none)") + ", was " + p[1]);
                }
                // step 2: the rest face follows the feel, with hysteresis; the opinion band no longer sets a face
                foreach (string b in new[] { "OpinionBand:Low", "OpinionBand:Mid", "OpinionBand:High" })
                    if (!string.Equals(Web.First("FaceReact", c, null, -1, b, Vars(null)), "Skip", StringComparison.OrdinalIgnoreCase)) fails.Add(b + " still sets a face");
                float feelKeep = Feel;
                Feel = 70f; if (EvalRest(c, "") != "Hap") fails.Add("a strong good feel does not rest Hap");
                Feel = -70f; if (EvalRest(c, "") != "Ang") fails.Add("a strong bad feel does not rest Ang");
                Feel = 5f; if (EvalRest(c, "") != "") fails.Add("a mild feel does not rest Neutral");
                Feel = 35f; if (EvalRest(c, "Hap") != "Hap") fails.Add("no hysteresis: a held Hap drops at feel 35");
                Feel = 35f; if (EvalRest(c, "") == "Hap") fails.Add("no hysteresis: feel 35 starts a Hap rest");
                Feel = feelKeep;
                // line faces from the mood key
                SubtitleStyle.Apply(c, "Greeting:Angry", null, null, false);
                if (Web.First("FaceLine", c, null, -1, "Line", Vars(null)) != "Ang") fails.Add("an Angry line does not show Ang");
                SubtitleStyle.Apply(c, "Greeting:Happy:Arch:Jester", null, null, false);
                if (Web.First("FaceLine", c, null, -1, "Line", Vars(null)) != "Hap") fails.Add("a Happy line does not show Hap");
                SubtitleStyle.Apply(c, "Greeting:Neutral", null, null, false);
                if (Web.First("FaceLine", c, null, -1, "Line", Vars(null)) != "Skip") fails.Add("a Neutral line changes the face");
                SubtitleStyle.ResetNow();
                // step 3: expressiveness in range, a working merchant smiles, a strong feel breaks the mask
                float ex = Web.Sum("FaceExpressiveness", c, 1f, Web.NoBuiltIn, Vars(null));
                if (ex < 0.2f || ex > 2f) fails.Add("expressiveness " + ex + " out of range");
                Feel = 0f;
                if (Web.First("FaceMask", c, null, -1, null, Vars(new Dictionary<string, float> { { "Services", 2f } })) != "Hap") fails.Add("a working merchant has no professional smile");
                Feel = -80f;
                if (Web.First("FaceMask", c, null, -1, null, Vars(new Dictionary<string, float> { { "Services", 2f } })) != "None") fails.Add("a furious merchant still smiles");
                Feel = feelKeep;
                if (Web.Sum("FaceLeak", c, 0f, Web.NoBuiltIn, Vars(new Dictionary<string, float> { { "Gap", 2f } }), null, -1, "Leak") <= 0f) fails.Add("a mask never leaks");
                // step 4: greeting moments, tone default, patience
                Feel = 10f;
                if (Web.First("FaceGreet", c, null, -1, null, Vars(new Dictionary<string, float> { { "Bonded", 1f }, { "AwayDays", 10f }, { "MemGrudge", 0f }, { "WitnessBad", 0f }, { "WitnessGood", 0f } })) != "Reunion") fails.Add("a bonded NPC after 10 days has no reunion face");
                if (Web.First("FaceGreet", c, null, -1, null, Vars(new Dictionary<string, float> { { "Bonded", 0f }, { "AwayDays", 0f }, { "MemGrudge", 3f }, { "GrudgeForgive", 0f }, { "WitnessBad", 0f }, { "WitnessGood", 0f } })) != "Grudge") fails.Add("a grudge has no grudge face");
                Feel = feelKeep;
                if (!string.Equals(Web.First("FaceReact", c, null, -1, "ApologyAccepted", Vars(null)), "Rest", StringComparison.OrdinalIgnoreCase)) fails.Add("an accepted apology does not soften the face");
                // v0.89.2 (user 16:03): a punch shows Ang for the rest of the talk and drops a merchant's smile
                foreach (string pr in new[] { "Punched:Angry", "Punched:Scared", "Punched:Retaliate", "Punched:Miss" })
                {
                    if (!string.Equals(Web.First("FaceReact", c, null, -1, pr, Vars(null)), "Ang", StringComparison.OrdinalIgnoreCase)) fails.Add(pr + " is not Ang");
                    if (Web.Sum("FaceHold", c, 5f, Web.NoBuiltIn, Vars(null), null, -1, pr) != 0f) fails.Add(pr + " does not last the talk");
                    if (Web.Sum("FaceHostile", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, pr) < 1f) fails.Add(pr + " is not hostile");
                }
                if (string.Equals(Web.First("FaceReact", c, null, -1, "Punched:Laugh", Vars(null)), "Hap", StringComparison.OrdinalIgnoreCase)) fails.Add("a punch can still bring a smile");
                // v0.90.0 fix C: overlays move the feel, the act rides along, a * choice row catches unknown acts
                float fa = Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "Response:Win:Apology");
                float fp = Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "Response:Win:SomethingNew");
                if (Mathf.Abs(fa - 8f) > 0.01f) fails.Add("Response:Win:Apology feel " + fa + ", expected 8 (set over the * row)");
                if (Mathf.Abs(fp - 6f) > 0.01f) fails.Add("Choice:Response:Win:* did not catch a new act (" + fp + ")");
                if (Web.Sum("FaceHostile", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "IntimidateFailed") < 1f) fails.Add("a failed threat is not hostile");
                if (!string.Equals(Web.First("FaceOverlay", c, null, -1, "Response:Los:Smooth", Vars(null)), "Los", StringComparison.OrdinalIgnoreCase)) fails.Add("Response:Los:* overlay is not Los");
                // v0.90.1 fix A/B: acts by kind
                if (!Web.HasTable("First", "MomentKind")) fails.Add("Web.txt has no [First:MomentKind]");
                if (Web.MomentKind(c, "Act:Donation") != "Gift") fails.Add("Act:Donation kind " + Web.MomentKind(c, "Act:Donation"));
                if (Web.MomentKind(c, "Punched:Angry") != "Hostile") fails.Add("Punched:Angry kind " + Web.MomentKind(c, "Punched:Angry"));
                if (Web.MomentKind(c, "Act:PunchAngry") != "Covered") fails.Add("Act:PunchAngry is not Covered (double face)");
                if (!string.Equals(Web.First("FaceReact", c, null, -1, "Act:Donation", Vars(null)), "Hap", StringComparison.OrdinalIgnoreCase)) fails.Add("a donation shows no smile");
                if (!string.Equals(Web.First("FaceReact", c, null, -1, "Act:SomethingNew", Vars(null)), "Skip", StringComparison.OrdinalIgnoreCase)) fails.Add("an unknown act changes the face");
                if (Web.Sum("FaceHostile", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "Act:FistsDeal") < 1f) fails.Add("a money threat act is not hostile");
                if (Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "Act:Donation") <= 0f) fails.Add("a donation does not warm the feel");
                // v0.90.2 fix D: the line mood keeps the band unless the face state says otherwise
                if (!Web.HasTable("First", "LineMood")) fails.Add("Web.txt has no [First:LineMood]");
                foreach (float md in new[] { -1f, 0f, 1f })
                {
                    string band = md < 0 ? "Angry" : md > 0 ? "Happy" : "Neutral";
                    string calm = Web.FirstWord("LineMood", c, band, null, -1, null, Vars(new Dictionary<string, float> { { "Mood", md }, { "Hostile", 0f }, { "Feel", 0f } }));
                    if (calm != band) fails.Add("line mood " + band + " became " + calm + " with no face state (parity)");
                }
                if (Web.FirstWord("LineMood", c, "Happy", null, -1, null, Vars(new Dictionary<string, float> { { "Mood", 1f }, { "Hostile", 1f } })) != "Angry") fails.Add("a punched NPC still picks Happy lines");
                // v0.90.3 fix E/F: face state numbers parse, every known act maps to a kind, FeelStart reads the new layers
                foreach (string t in new[] { "FaceHostile", "FaceRequests", "Prejudice", "Taste" })
                    if (!Web.KnownNumber(t)) fails.Add("Web number " + t + " unknown");
                foreach (string act in KnownActs)
                    if (Web.MomentKind(c, "Act:" + act) == "None") fails.Add("act " + act + " has no [First:MomentKind] row");
                foreach (string mo in new[] { "Leak:Ang", "Line:Happy", "Tone:Blunt:Angry", "IdleSmile", "Greet:Reunion", "Roll:LosStreak", "OpinionBand:Low", "Punched:Angry", "Fists:Wary", "Response:Win:Apology" })
                    if (Web.MomentKind(c, mo) == "None") fails.Add("moment " + mo + " has no kind");
                float hostileKeep = Hostile;
                Feel = 0f; Hostile = 1f;
                if (Web.First("FaceMask", c, null, -1, null, Vars(new Dictionary<string, float> { { "Services", 2f } })) != "None") fails.Add("a punched merchant still smiles");
                Hostile = hostileKeep; Feel = feelKeep;
                if (Web.Sum("FacePatience", c, 25f, Web.NoBuiltIn, Vars(null)) <= 0f) fails.Add("no patience");
                // the stack: lasting Ang, a timed Hap on top, then back to Ang (not to reputation)
                talk = new object(); rest = "Rep"; lasting = "Ang"; timed = "Hap"; timedSince = Now; timedUntil = Now - 0.01f; timedPri = 1f;
                if (Shown != "Ang") fails.Add("an ended timed face does not go back to the lasting face");
                lasting = null; timed = null;
                if (Shown != "Rep") fails.Add("no face set does not show the rest face");
                // inner state in range
                for (int i = 0; i < 20; i++)
                {
                    var ci = new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-face|" + i + "|0", Opinion = (i * 13) % 150 - 80 }, NpcTags = new List<string>(), Gender = i % 2 };
                    float fs = Web.Sum("FeelStart", ci, 0f, Web.NoBuiltIn);
                    if (float.IsNaN(fs)) fails.Add("FeelStart NaN");
                }
                Feel = 0f;
                float dBad = Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "Punch");
                float dGood = Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(null), null, -1, "Quest:Accept");
                if (dBad >= 0f) fails.Add("a punch does not lower the feel");
                if (dGood <= 0f) fails.Add("an accepted quest does not raise the feel");
                float dOp = Web.Sum("FeelShift", c, 0f, Web.NoBuiltIn, Vars(new Dictionary<string, float> { { "Delta", -5f } }), null, -1, "Opinion");
                if (dOp >= 0f) fails.Add("an opinion drop does not lower the feel");
            }
            catch (Exception e) { fails.Add("exception " + e.GetType().Name + " " + e.Message); }
            finally
            {
                Enabled = was; talk = talkWas; rest = restWas; lasting = lastingWas; timed = timedWas; pushed = pushedWas;
                timedUntil = untilWas; timedSince = sinceWas; timedPri = priWas; Feel = feelWas; FeelStart = startWas; Intensity = intWas;
            }
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.ToArray());
        }
    }
}
