// v0.84.0 (user go 2026-12-21 04:13, spec research/peek-request-spec.md): the INTERACTION MOMENT engine.
// A small, reusable frame for minigame-style interactions inside a talk (the peek request is the first; hug, kiss, dance,
// drink together... later). One moment at a time, memory only (never saved).
//   Start(c, def, tag)       enter (the caller has already decided the odds in Web.txt)
//   idle ticks               while the moment runs, TickIdle calls IdleTick at [Sum:<Name>IdleEvery] seconds (the usual idle
//                            escalation is paused). Each tick rolls [Sum:<Name>Patience] (chance the NPC is still happy to go
//                            on; own numbers Ticks, Warned, Seconds + the def's own vars). The first failed roll = the Warn line
//                            (a hint to stop); still going at the next tick = the def's Overstay (penalty, end line, view taken
//                            back) and a relook window ([Sum:<Name>RelookWindow] seconds) in which looking again = busted.
//                            Otherwise an idle line from the def's pool on a [Sum:<Name>IdleLineChance] roll.
//   end triggers             the talk closes, the player leaves the state (def.StillOn false: e.g. view mode back to the Upper),
//                            any offence (a negative opinion change or a bust/hit/penalty/dismiss/silent moment), or Stop().
// Hidden values (rolls, chances) are never shown; their log lines only print behind ConversationModeMain.HiddenLog.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public static class Moments
    {
        public class Def
        {
            public string Name;                                       // Web table prefix and line key part ("Peek")
            public Func<SocialContext, bool> StillOn;                 // false = the player left the state
            public Func<SocialContext, bool> Arrived;                 // true once the state is reached (e.g. the pan to the Lower ended)
            public Func<SocialContext, string, string> Line;          // (c, part) -> NPC line for Idle / Warn / End / Done, or null
            public Action<SocialContext> Overstay;                    // patience out after the warning: penalty + take the view back
            public Action<SocialContext, string> Ended;               // (c, reason) after any end
            public Func<SocialContext, Dictionary<string, float>> Vars;   // the moment's own Web numbers (Paid, Free...)
            public float ArriveTimeout = 6f;                          // never reached = ended ("NoArrive")
        }

        static Def def;
        static SocialContext ctx;
        static string tag;
        static bool arrived, warned, selfChange;
        static int ticks;
        static float startAt, arriveBy;
        // relook window after an overstay (the NPC took the view back): key = NPC record key
        static string relookKey, relookName;
        static float relookUntil;

        public static string LastEnd;    // "<Name>:<reason>" of the last moment (CM Auto Test)
        public static string LastPart;   // last line part said by the engine (Idle / Warn / End / Done)

        public static bool Running { get { return def != null; } }
        public static string Name { get { return def != null ? def.Name : null; } }
        public static string Tag { get { return tag; } }
        public static bool Warned { get { return warned; } }
        public static int Ticks { get { return ticks; } }
        public static bool Active(SocialContext c) { return def != null && c != null && ReferenceEquals(c, ctx); }

        public static bool Start(SocialContext c, Def d, string t)
        {
            if (c == null || c.Npc == null || d == null || string.IsNullOrEmpty(d.Name)) return false;
            if (Web.IsChild(c)) return false;   // child safety (code guard): no interaction moments with children
            if (def != null) End("Replaced");
            def = d; ctx = c; tag = t; arrived = false; warned = false; ticks = 0;
            startAt = Time.realtimeSinceStartup; arriveBy = startAt + Mathf.Max(1f, d.ArriveTimeout);
            relookKey = null;
            Debug.Log("[ConversationMode] Moment: " + d.Name + " started" + (string.IsNullOrEmpty(t) ? "" : " (" + t + ")") + ".");
            return true;
        }

        public static void Stop(string why) { if (def != null) End(why); }

        static Dictionary<string, float> Vars()
        {
            Dictionary<string, float> v = null;
            try { if (def != null && def.Vars != null) v = def.Vars(ctx); } catch { }
            if (v == null) v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            v["Ticks"] = ticks;
            v["Warned"] = warned ? 1f : 0f;
            v["Seconds"] = Time.realtimeSinceStartup - startAt;
            return v;
        }

        // Seconds between idle ticks while the moment runs (TickIdle).
        public static float IdleDue(SocialContext c)
        {
            if (!Active(c)) return 9999f;
            return Mathf.Max(2f, Web.Sum(def.Name + "IdleEvery", c, 0f, Web.NoBuiltIn, Vars(), null, ConversationModeMain.CurTone()));
        }

        // One idle tick: returns the NPC line to say (or null). Runs the patience roll.
        public static string IdleTick(SocialContext c)
        {
            if (!Active(c) || !arrived) return null;
            ticks++;
            Dictionary<string, float> v = Vars();
            if (warned)
            {
                if (def.StillOn != null && !def.StillOn(c)) return null;   // left in time (Tick ends it on the next frame)
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Moment: " + def.Name + " overstayed after the warning (tick " + ticks + ").");
                Def d = def;
                string end = SafeLine(c, "End");
                selfChange = true;
                try { if (d.Overstay != null) d.Overstay(c); }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] Moment overstay: " + e.Message); }
                finally { selfChange = false; }
                End("Overstay");
                float w = Web.Sum(d.Name + "RelookWindow", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone());
                if (w > 0f && c.Npc != null) { relookKey = c.Npc.Key; relookName = d.Name; relookUntil = Time.realtimeSinceStartup + w; }
                LastPart = "End";
                return end;
            }
            float keep = Web.Sum(def.Name + "Patience", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone());
            float roll = SocialActs.Roll(c, def.Name.ToLowerInvariant() + "patience");
            if (roll >= keep)
            {
                warned = true;
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Moment: {0} patience out (roll {1:0.00} >= {2:0.00}, tick {3}), warning.", def.Name, roll, keep, ticks));
                LastPart = "Warn";
                return SafeLine(c, "Warn");
            }
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Moment: {0} patience holds (roll {1:0.00} < {2:0.00}, tick {3}).", def.Name, roll, keep, ticks));
            float lc = Web.Sum(def.Name + "IdleLineChance", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone());
            if (SocialActs.Roll(c, def.Name.ToLowerInvariant() + "idleline") >= lc) return null;
            LastPart = "Idle";
            return SafeLine(c, "Idle");
        }

        static string SafeLine(SocialContext c, string part)
        {
            try { return def != null && def.Line != null ? def.Line(c, part) : null; }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Moment line: " + e.Message); return null; }
        }

        // Per frame (TickCore, also with no talk open).
        public static void Tick(ConversationModeMain m)
        {
            if (relookKey != null && Time.realtimeSinceStartup > relookUntil) relookKey = null;
            if (def == null) return;
            SocialContext c = Social.Current;
            if (m == null || !m.TalkOpen || c == null || !ReferenceEquals(c, ctx)) { End("Closed"); return; }
            if (!arrived)
            {
                bool there = false;
                try { there = def.Arrived == null || def.Arrived(c); } catch { }
                if (there) { arrived = true; return; }
                if (Time.realtimeSinceStartup > arriveBy) End("NoArrive");
                return;
            }
            bool on = true;
            try { on = def.StillOn == null || def.StillOn(c); } catch { }
            if (!on)
            {
                string done = SafeLine(c, "Done");
                End("Left");
                if (!string.IsNullOrEmpty(done)) { LastPart = "Done"; m.SayMomentLine(done); }
            }
        }

        // Any offence ends the moment (no line of its own: the offence brings its own).
        public static void OnOffence(SocialContext c, string why)
        {
            if (selfChange || def == null || c == null || c.Npc == null || ctx == null || ctx.Npc == null || c.Npc.Key != ctx.Npc.Key) return;
            End("Offended (" + why + ")");
        }

        // After an overstay: the player looks at the same state again inside the window -> true once (the caller busts).
        public static bool TakeRelook(SocialContext c, string name)
        {
            if (relookKey == null || c == null || c.Npc == null || c.Npc.Key != relookKey || relookName != name) return false;
            if (Time.realtimeSinceStartup > relookUntil) { relookKey = null; return false; }
            relookKey = null;
            return true;
        }
        public static bool InRelook(SocialContext c, string name)
        {
            return relookKey != null && c != null && c.Npc != null && c.Npc.Key == relookKey && relookName == name && Time.realtimeSinceStartup <= relookUntil;
        }

        static void End(string why)
        {
            Def d = def; SocialContext c = ctx;
            def = null; ctx = null;
            if (d == null) return;
            LastEnd = d.Name + ":" + why;
            Debug.Log("[ConversationMode] Moment: " + d.Name + " ended (" + why + ", " + ticks + " idle tick(s)" + (warned ? ", warned" : "") + ").");
            try { if (d.Ended != null) d.Ended(c, why); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Moment end: " + e.Message); }
        }

        // Talk end / game load: nothing carries over.
        public static void Reset()
        {
            if (def != null) End("Closed");
            relookKey = null;
        }

        // Self-check: engine flow on a synthetic context (no talk, no Web reads beyond defaults). "ok" on success.
        public static string TestRun()
        {
            if (def != null) return "ok (skipped: a moment is running)";
            var sb = new System.Text.StringBuilder();
            Def sd = def; SocialContext sc = ctx; string st = tag; bool sa = arrived, sw = warned; int stk = ticks;
            string srk = relookKey, srn = relookName; float sru = relookUntil; string sle = LastEnd;
            try
            {
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-moment-selftest" } };
                bool still = true; string ended = null;
                var d = new Def { Name = "SelfTest", StillOn = x => still, Arrived = x => true, Ended = (x, w) => ended = w };
                if (!Start(c, d, "t")) sb.Append("start ");
                if (!Active(c)) sb.Append("active ");
                arrived = true;
                OnOffence(new SocialContext { Npc = new SocialNpcRecord { Key = "other" } }, "x");
                if (!Active(c)) sb.Append("offence-other ");
                OnOffence(c, "x");
                if (Active(c) || ended == null || !ended.StartsWith("Offended")) sb.Append("offence ");
                relookKey = "cm-moment-selftest"; relookName = "SelfTest"; relookUntil = Time.realtimeSinceStartup + 5f;
                if (!InRelook(c, "SelfTest") || !TakeRelook(c, "SelfTest") || TakeRelook(c, "SelfTest")) sb.Append("relook ");
                Start(c, d, null);
                Stop("test");
                if (Running || ended != "test") sb.Append("stop ");
            }
            catch (Exception e) { sb.Append("threw " + e.Message); }
            finally
            {
                def = sd; ctx = sc; tag = st; arrived = sa; warned = sw; ticks = stk;
                relookKey = srk; relookName = srn; relookUntil = sru; LastEnd = sle;
            }
            return sb.Length == 0 ? "ok" : "FAIL " + sb.ToString().Trim();
        }
    }

    public partial class ConversationModeMain
    {
        public bool TalkOpen { get { return activeWindow != null; } }

        // A moment's own line (Done after the player stopped): over the menu like an idle line.
        internal void SayMomentLine(string line)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || string.IsNullOrEmpty(line)) return;
            line = SvcFill(line, CurTone(), -1, null);
            if (BustSequenceActive || EyesUpBusy || WalkOutPending) AddSocialLine(line);
            else lay.AddNpcLineKeepMenu(line);
        }
    }
}
