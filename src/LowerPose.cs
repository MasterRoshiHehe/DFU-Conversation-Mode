// Conversation Mode v0.92.0: the Lower portrait POSE (user go 2026-12-21 17:09 UTC "yes send it"; spec
// research/lower-pose-spec.md, design research/lower-mood-rules-brainstorm.md).
//
// The Lower is a POSE, never a mood: Normal = the _Low file (the Upper pose close up), Show = _Low_Hap (exposing the part),
// Cover = _Low_Ang (covering up). Dynamic Portraits 1.11.0+ SetLowerPose makes the Low files follow it; the Upper face (rest,
// shop mask, line faces, leaks, tone, drift, punch faces) never changes it. Older DP: no-op (the Lower follows the mood as before).
//
//   - Decided only at flick-down ("Rest") and at Lower moments, through Web [First:LowerPose] (Choice = the moment) ->
//     Show | Normal | Cover | Skip, held for [Sum:LowerPoseHold] seconds (0 = while the Lower is shown).
//   - SHOW only by consent: an agreed peek / welcomed look via [First:LowerPeekPose] (own numbers NormalSkin, ShowSkin = 1 when
//     that mood's PortraitTags clothing is in [List:LewdCloth], Delighted, Forced, Paid). A forced peek (threat / punch) = Normal.
//   - COVER only with a reason: a modest NPC noticing the look ("Noticed"), a bust ("Busted:<kind>"), the peek warning, the
//     peek refusal memory, today's busts / an active CaughtPeeking memory not forgiven / a heard Peeper or Creep tag (Rest rows),
//     Face.Hostile (Rest rows + the "Hostile" moment while the Lower is shown). Nothing new is saved.
// Setting Mood > LowerPose (ON). Children have no Lower art (code guards elsewhere stay).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public static class LowerPose
    {
        public static bool Enabled = true;   // Mood > LowerPose

        // ---- per talk, memory only ----
        static object talk;
        static string pose = "Normal";      // what DP was told
        static float until;                 // > 0 = timed (unscaled time); 0 = while the Lower is shown
        static string pending;              // decided while the Upper was shown (agreed peek before the pan): used at flick-down
        static float pendingHold;
        static string pendingMoment;
        static bool wasLower, pushedOnce;
        internal static string LastMoment, LastWhy;
        internal static int Decisions;

        public static string Current { get { return ReferenceEquals(talk, Social.Current) ? pose : null; } }

        static float Now { get { return Time.unscaledTime; } }

        static void Sync(SocialContext c)
        {
            if (ReferenceEquals(talk, c)) return;
            talk = c; pose = "Normal"; until = 0f; pending = null; pendingMoment = null; wasLower = false; pushedOnce = false;
            LastMoment = null; LastWhy = null; Decisions = 0;
        }

        // Per frame with a talk open (TickCore, next to Peek.TickLower).
        public static void Tick(SocialContext c)
        {
            if (c == null) return;
            Sync(c);
            if (!Enabled) return;
            if (!pushedOnce) { pushedOnce = true; DpMood.SetLowerPose(pose); }   // DP stops following the mood for the Low files
            bool low = c.Lower;
            if (low && !wasLower)
            {
                wasLower = true;
                if (pending != null) { string p = pending; pending = null; Set(c, p, pendingHold, pendingMoment, "decided before the flick"); }
                else Decide(c, "Rest", null, "flick-down");
                try { if (!Moments.Active(c) && ConversationModeMain.Instance != null) ConversationModeMain.Instance.TouchInviteQueue(c, "Look:Lower"); } catch { }   // v0.99.27
            }
            else if (!low && wasLower)
            {
                wasLower = false;
                if (until <= 0f && pose != "Normal") Set(c, "Normal", 0f, "Upper", "back on the Upper portrait");
            }
            else if (low && until > 0f && Now >= until)
            {
                until = 0f;
                Decide(c, "Rest", null, "timed pose over");
            }
        }

        // A Lower moment: [First:LowerPose] Choice = moment. Skip / no row = nothing changes.
        public static void Moment(SocialContext c, string moment, Dictionary<string, float> vars = null)
        {
            if (!Enabled || c == null || !ReferenceEquals(c, Social.Current) || Web.IsChild(c)) return;
            Sync(c);
            Decide(c, moment, vars, moment);
        }

        // An agreed / forced peek or a welcomed look: [First:LowerPeekPose] (the skin rule), then held like any moment.
        public static void Peek(SocialContext c, string moment, bool delighted, bool forced, bool paid)
        {
            if (!Enabled || c == null || !ReferenceEquals(c, Social.Current) || Web.IsChild(c)) return;
            Sync(c);
            var v = Vars(c, null);
            ConversationModeMain m = ConversationModeMain.Instance;
            v["NormalSkin"] = m != null && m.LowerSkin("Neutral", c) ? 1f : 0f;
            v["ShowSkin"] = m != null && m.LowerSkin("Happy", c) ? 1f : 0f;
            v["Delighted"] = delighted ? 1f : 0f;
            v["Forced"] = forced ? 1f : 0f;
            v["Paid"] = paid ? 1f : 0f;
            string p = Norm(Web.First("LowerPeekPose", c, null, -1, moment, v)) ?? (forced ? "Normal" : delighted ? "Show" : "Normal");
            p = Retaliation.BoundSwap(c, "LowerPose", p);   // v0.99.36 Role Prisoner: hands bound, no Cover
            if (p == "Skip") return;
            float hold = Hold(c, moment, v);
            Decisions++;
            if (c.Lower) Set(c, p, hold, moment, "peek pose");
            else { pending = p; pendingHold = hold; pendingMoment = moment; LastMoment = moment; LastWhy = "peek pose (at the flick)"; }
        }

        static void Decide(SocialContext c, string moment, Dictionary<string, float> extra, string why)
        {
            try
            {
                var v = Vars(c, extra);
                string p = Retaliation.BoundSwap(c, "LowerPose", Norm(Web.First("LowerPose", c, null, -1, moment, v)));   // v0.99.36 Role Prisoner: hands bound, no Cover
                Decisions++;
                if (p == null || p == "Skip") { if (moment == "Rest") Set(c, "Normal", 0f, moment, why); return; }
                float hold = Hold(c, moment, v);
                if (c.Lower) Set(c, p, hold, moment, why);
                else { pending = p; pendingHold = hold; pendingMoment = moment; }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Lower pose: " + e.Message); }
        }

        static float Hold(SocialContext c, string moment, Dictionary<string, float> v)
        {
            try { return Mathf.Max(0f, Web.Sum("LowerPoseHold", c, 0f, Web.NoBuiltIn, v, null, -1, moment)); } catch { return 0f; }
        }

        static void Set(SocialContext c, string p, float hold, string moment, string why)
        {
            until = hold > 0f ? Now + hold : 0f;
            LastMoment = moment; LastWhy = why;
            if (p == pose) return;
            pose = p;
            DpMood.SetLowerPose(p);
            // v0.99.22 double down: covering up at the flick-down offers the bold compliment (other cover moments have their own trigger)
            if (p == "Cover" && moment == "Rest" && ConversationModeMain.Instance != null)
                try { ConversationModeMain.Instance.DoubleDownOffer(c, "Cover"); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Double down offer (cover): " + e.Message); }
            if (ConversationModeMain.HiddenLog)
                Debug.Log("[ConversationMode] Lower pose " + p + " (" + moment + ", " + why + (hold > 0f ? ", " + hold.ToString("0.#") + " s" : "") + ").");
        }

        static string Norm(string w)
        {
            if (string.IsNullOrEmpty(w)) return null;
            string s = w.Trim().ToLowerInvariant();
            return s == "show" ? "Show" : s == "cover" ? "Cover" : s == "normal" ? "Normal" : s == "skip" ? "Skip" : null;
        }

        // Own numbers: Hostile (Face), CaughtPeeking (strength of that long memory, 0 = none or faded), Forgiven (1 = the
        // NPC's grudges are forgiven, [Sum:GrudgeForgive] >= 1), Lower (1 = shown now). Web numbers BUSTED, PEEKREFUSED, FEEL,
        // TagBand:<Tag>:<Band> conditions etc. work as everywhere.
        static Dictionary<string, float> Vars(SocialContext c, Dictionary<string, float> extra)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Hostile", Face.Hostile }, { "Lower", c != null && c.Lower ? 1f : 0f }, { "CaughtPeeking", 0f }, { "Forgiven", 0f },
            };
            try
            {
                if (c != null && c.Npc != null)
                {
                    v["CaughtPeeking"] = LongMemory.KindStrength(c.Npc, "CaughtPeeking");
                    v["Forgiven"] = LongMemory.Forgive(c.Npc) >= 1f ? 1f : 0f;
                }
            }
            catch { }
            if (extra != null) foreach (var kv in extra) v[kv.Key] = kv.Value;
            return v;
        }

        // ---------------- Self-test ----------------
        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                foreach (string t in new[] { "First:LowerPose", "First:LowerPeekPose", "Sum:LowerPoseHold" })
                    if (!Web.HasTable(t.Split(':')[0], t.Split(':')[1])) bad.Add("no " + t);
                SocialContext c = Social.Current;
                if (c != null && !Web.IsChild(c))
                {
                    var v = Vars(c, null);
                    // agreed peek: clothed Normal + bare Show = Show; a forced peek = Normal
                    v["NormalSkin"] = 0f; v["ShowSkin"] = 1f; v["Delighted"] = 0f; v["Forced"] = 0f; v["Paid"] = 0f;
                    string a = Norm(Web.First("LowerPeekPose", c, null, -1, "Peek", v));
                    if (a != "Show") bad.Add("agreed clothed->bare = " + (a ?? "none"));
                    v["Forced"] = 1f;
                    string f = Norm(Web.First("LowerPeekPose", c, null, -1, "Peek", v));
                    if (f != "Normal") bad.Add("forced = " + (f ?? "none"));
                    // rest: hostile = Cover; an active CaughtPeeking memory = Cover, forgiven = not Cover by that row
                    var r = Vars(c, null);
                    r["Hostile"] = 1f;
                    if (Norm(Web.First("LowerPose", c, null, -1, "Rest", r)) != "Cover") bad.Add("hostile rest not Cover");
                    r["Hostile"] = 0f; r["CaughtPeeking"] = 2f; r["Forgiven"] = 0f;
                    if (Norm(Web.First("LowerPose", c, null, -1, "Rest", r)) != "Cover") bad.Add("caught memory not Cover");
                    // v0.92.4 many witnesses: a noticed look in front of a crowd = Cover (lewd folk and Dibella's never count)
                    var w = Vars(c, null);
                    w["Witnesses"] = 3f;
                    bool shameless = Web.Is("Lewd", c) || Retaliation.Deity(c) == "Dibella";
                    string wn = Norm(Web.First("LowerPose", c, null, -1, "Noticed", w));
                    if (!shameless && wn != "Cover") bad.Add("crowd noticed = " + (wn ?? "none"));
                    if (shameless && wn == "Cover") bad.Add("lewd crowd noticed covers");
                    // an Upper line face moment is no Lower moment
                    string lf = Norm(Web.First("LowerPose", c, null, -1, "Line:Happy", r));
                    if (lf != null && lf != "Skip") bad.Add("line face moves the pose: " + lf);
                }
            }
            catch (Exception e) { bad.Add("exception " + e.GetType().Name + " " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }
    }
}
