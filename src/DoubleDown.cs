// v0.99.22 DOUBLE DOWN (user go 2026-12-23 05:27 local via the planner; spec research/double-down-flirt-plan.md, FINAL).
// Right after being caught staring or touching, the player can answer with a bold compliment instead of an apology.
// A very hard speech check (Personality first, Luck a little, the fitting social skill a little) that pays off big.
//
// Triggers (Choice of every table below):
//   Stare:Busted | Stare:EyesUp | Stare:Again   a stare bust (Second chances row next to Apologize / Smooth talk ...)
//   Stare:Noticed                               a tolerated stare the NPC noticed (timed offer, right panel)
//   Touch:Enjoy | Touch:Tease | Touch:Flinch | Touch:Slap   the Touch reaction (never after Bust / Flee)
//   Peek:Warn                                   the peek's "that's enough" warning (added to the banter replies)
//   Cover                                       the Lower covers up at the flick-down (LowerPose Rest = Cover)
// Not after violence (Hit / Penalty / Dismiss moments), never with children (code guard + [Group:CanDoubleDown]).
//
// The check: [Sum:DoubleDownChance] (own numbers FailsToday, InPeek, Squeeze) -> SocialActs.Try ([Sum:ActOdds]
// Choice:DoubleDown: tone taste, cap) + the quick-wit bonus. A fresh roll every time (no limit on tries, user 05:16);
// each failed double down on the same NPC today lowers the next ([Sum:DoubleDownChance] FailsToday).
// The outcome: [First:DoubleDownOutcome] Win | Flat | Fail (Win only when the roll won; own numbers Won, Odds, Roll).
//   Win:  opinion DoubleDownWin (event Charmed -> Charmer tag, a good memory), the bust forgiven (Busted - 1, any
//         CaughtPeeking memory dropped), face DoubleDown:Win, Lower pose by the skin rule ([First:LowerPeekPose],
//         moment DoubleDown:Win, Delighted). In a peek: [Sum:DoubleDownPeekPatience] + [Sum:DoubleDownPeekTime] and
//         the warning taken back. Outside a peek: the look is allowed for today (no camera move; the player looks
//         down when they like).
//   Flat: face DoubleDown:Flat, nothing else; the original reaction stands (in Second chances the other rows stay).
//   Fail: opinion DoubleDownFail (event FlirtFailed -> Creep tag, town talk, witnesses), face DoubleDown:Fail, Lower
//         moment DoubleDown:Fail, then [First:DoubleDownFail] Words | Bust | Slap | Escalate | Walk. Quest NPCs:
//         words only (user standing rule).
// Lines: player rows [Row:DoubleDown:<Trigger>:<Tone>] > [Row:DoubleDown:<Family>:<Tone>] > [Row:DoubleDown:<Tone>]
// (whole spoken lines, Player Writer 2); NPC [DoubleDown:<Outcome>:<Trigger>(:<Mood>)] > [DoubleDown:<Outcome>:<Family>
// (:<Mood>)] > [DoubleDown:<Outcome>(:<Mood>)] with the usual web-tag variants (NPC Writer 2). Built-in fallbacks.
// Setting Immersive > DoubleDown (ON). Memory only: ddFails (PerSave, cleared in GameMemory.ResetAll).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        internal static bool DoubleDownOn = true;   // Immersive > DoubleDown

        // npc key -> (day, failed double downs that day). Memory only.
        internal static readonly Dictionary<string, KeyValuePair<int, int>> ddFails = new Dictionary<string, KeyValuePair<int, int>>();

        int ddVersion = -1;   // the timed offer showing (ConversationLayout.ResponseVersion), -1 = none

        static int DoubleDownFailsToday(SocialContext c)
        {
            KeyValuePair<int, int> kv;
            return c != null && c.Npc != null && c.Npc.Key != null && ddFails.TryGetValue(c.Npc.Key, out kv) && kv.Key == Social.Today() ? kv.Value : 0;
        }

        static void DoubleDownNoteFail(SocialContext c)
        {
            if (c == null || c.Npc == null || c.Npc.Key == null) return;
            ddFails[c.Npc.Key] = new KeyValuePair<int, int>(Social.Today(), DoubleDownFailsToday(c) + 1);
        }

        static string DoubleDownFamily(string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return "Stare";
            int i = trigger.IndexOf(':');
            return i > 0 ? trigger.Substring(0, i) : trigger;
        }

        // May the row be offered for this trigger now?
        internal static bool DoubleDownCan(SocialContext c, string trigger)
        {
            if (!DoubleDownOn || c == null || c.Npc == null || c.Main == null) return false;
            if (Web.IsChild(c)) return false;   // child safety (code guard)
            if (c.Npc.WalkedOut || c.Silent) return false;
            return Web.Is("CanDoubleDown", c, false, null, trigger);
        }

        bool DoubleDownShowing(ConversationLayout lay) { return lay != null && ddVersion >= 0 && ddVersion == lay.ResponseVersion; }

        internal void DoubleDownClear(string why)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay != null) lay.WithOffer(() => { if (DoubleDownShowing(lay)) { lay.ClearResponseRows(); Debug.Log("[ConversationMode] Double down: offer " + why + "."); } });   // v0.99.47
            ddVersion = -1;
        }

        // ---- the row's wording ----
        static readonly string[] DdNone = { null, null, null };
        static readonly Dictionary<string, string[]> DdRowFb = new Dictionary<string, string[]>
        {
            { "Stare", new[] { "Forgive me, but can you blame me? You are well worth staring at.", "Can you blame me? You're the finest sight in this city.", "Can't help it. You're worth looking at." } },
            { "Touch", new[] { "Forgive me, I could not help myself. You are stunning.", "Sorry, I couldn't help myself. You're stunning.", "Couldn't keep my hands to myself. You're gorgeous." } },
            { "Peek", new[] { "How could anyone look away from you?", "You're far too lovely to stop looking at.", "Not done looking. You're too good to stop." } },
            { "Cover", new[] { "There is no need to hide something so lovely.", "Don't hide. You've nothing to be shy about.", "Don't cover up. You look too good for that." } },
        };

        // One label per tone (picked once). ev = the Second chances moment (its chain variants), null = a timed offer.
        internal static string[] DoubleDownLabels(ContextualResponses.Ev ev, string trigger)
        {
            string fam = DoubleDownFamily(trigger);
            string[] fb;
            if (!DdRowFb.TryGetValue(fam, out fb)) fb = DdRowFb["Stare"];
            ContextualResponses.Ev e = ev ?? SvcEv();
            var r = new string[3];
            for (int t = 0; t < 3; t++)
            {
                string s = null;
                if (e != null)
                    foreach (string key in new[] { "Row:DoubleDown:" + trigger, "Row:DoubleDown:" + fam, "Row:DoubleDown" })
                    {
                        if (key == "Row:DoubleDown:" + fam && fam == trigger) continue;
                        string w = null;
                        try { w = ContextualResponses.Say(e, key, t, DdNone); } catch { }
                        if (ContextualResponses.WholeValid(w)) { s = w; break; }
                    }
                if (s == null) s = fb[t];
                try { s = e != null ? ContextualResponses.Fill(e, s, t) : s; } catch { }
                r[t] = s;
            }
            return r;
        }

        // ---- a timed offer in the right panel (Touch, noticed stare, cover) ----
        internal void DoubleDownOffer(SocialContext c, string trigger, Dictionary<string, float> extra = null)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || !ReferenceEquals(c, Social.Current) || !DoubleDownCan(c, trigger)) return;
            if (!QuickOn()) { if (HiddenLog) Debug.Log("[ConversationMode] Double down: no timed offer (" + trigger + "): timed replies are off."); return; }
            if (BanterShowing(lay)) { lay.ClearResponseRows(); banterVersion = -1; }   // banter is the lowest priority
            if (DoubleDownShowing(lay)) { lay.ClearResponseRows(); ddVersion = -1; }   // a newer moment replaces the last offer
            if (lay.HasResponseRows || (ContextualResponses.Active != null && !ContextualResponses.Active.Closed))
            {
                Debug.Log("[ConversationMode] Double down: not offered (" + trigger + "): other rows are showing.");
                return;
            }
            string[] labels = DoubleDownLabels(null, trigger);
            Dictionary<string, float> ex = extra;
            var rows = new List<ConversationLayout.ResponseRow> { new ConversationLayout.ResponseRow { Labels = labels, Act = () => DoubleDownPick(c, trigger, null, labels, ex) } };
            lay.SetResponseRows(rows, false, null, null);
            lay.QuickRows = true;
            float w = 3f;
            try { w = Web.Sum("QuickWindow", c, 3f, Web.NoBuiltIn, null, CurTone(), "DoubleDown"); } catch { }
            float secs = QuickReadWindow(lay, c, null, "DoubleDown", w, 1f);
            lay.StartQuickClock(secs, false, null);
            ddVersion = lay.ResponseVersion;
            Debug.Log("[ConversationMode] Double down: offered after " + trigger + ".");
        }

        // The row for the peek's warning line (BanterOffer adds it to the banter replies).
        internal ConversationLayout.ResponseRow DoubleDownBanterRow(SocialContext c, string trigger)
        {
            if (!DoubleDownCan(c, trigger)) return null;
            string[] labels = DoubleDownLabels(null, trigger);
            return new ConversationLayout.ResponseRow { Labels = labels, Act = () => { banterVersion = -1; DoubleDownPick(c, trigger, null, labels, null); } };
        }

        // The row inside a stare bust's Second chances (ShowResponses).
        internal ConversationLayout.ResponseRow DoubleDownMomentRow(ContextualResponses.Ev e)
        {
            if (e == null || e.C == null || !e.Peek || e.K != ContextualResponses.Kind.Bust || e.Used.Contains("DoubleDown")) return null;
            string trigger = "Stare:" + (e.Action == "EyesUp" || e.Action == "Again" ? e.Action : "Busted");
            if (!DoubleDownCan(e.C, trigger)) return null;
            string[] labels = DoubleDownLabels(e, trigger);
            return new ConversationLayout.ResponseRow { Labels = labels, Act = () => DoubleDownPick(e.C, trigger, e, labels, null) };
        }

        static Dictionary<string, float> DoubleDownVars(SocialContext c, Dictionary<string, float> extra)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "FailsToday", DoubleDownFailsToday(c) }, { "InPeek", 0f }, { "Squeeze", 0f } };
            try { v["InPeek"] = Moments.Active(c) && Moments.Name == "Peek" ? 1f : 0f; } catch { }
            if (extra != null) foreach (var kv in extra) v[kv.Key] = kv.Value;
            return v;
        }

        // ---- the pick ----
        void DoubleDownPick(SocialContext c, string trigger, ContextualResponses.Ev e, string[] labels, Dictionary<string, float> extra)
        {
            int tone = CurTone();
            ConversationLayout lay = CurrentLayout();
            ddVersion = -1;
            if (lay == null || c == null || c.Npc == null || Web.IsChild(c)) return;
            string said = labels[Mathf.Clamp(tone, 0, 2)];
            var v = DoubleDownVars(c, extra);
            float ch = 0f, odds;
            try { ch = Web.Sum("DoubleDownChance", c, 0f, Web.NoBuiltIn, v, e, tone, trigger); } catch (Exception ex) { Debug.LogWarning("[ConversationMode] Double down chance: " + ex.Message); }
            float roll = SocialActs.Roll(c, "doubledown");
            bool ok = SocialActs.Try(c, "DoubleDown", trigger, ch, roll, e, out odds);
            try
            {
                string skB = Web.Is("Lewd", c) || c.SocialGroup == (int)DaggerfallConnect.Arena2.FactionFile.SocialGroups.Underworld ? "Streetwise" : "Etiquette";
                string sk = Web.FirstWord("DoubleDownSkill", c, skB, e, tone, trigger) ?? skB;
                SocialActs.Player.TallySkill((DaggerfallConnect.DFCareer.Skills)Enum.Parse(typeof(DaggerfallConnect.DFCareer.Skills), sk, true), 1);
            }
            catch { }
            v["Won"] = ok ? 1f : 0f; v["Odds"] = odds; v["Roll"] = roll;
            string outcome = Web.FirstWord("DoubleDownOutcome", c, ok ? "Win" : "Fail", e, tone, trigger, v) ?? (ok ? "Win" : "Fail");
            if (outcome != "Win" && outcome != "Flat" && outcome != "Fail") outcome = ok ? "Win" : "Fail";
            if (outcome == "Win" && !ok) outcome = "Flat";   // a win only comes from the roll
            Debug.Log(string.Format("[ConversationMode] Double down ({0}): odds {1:0.00}, roll {2:0.00} -> {3}{4}.", trigger, odds, roll, outcome, v["FailsToday"] > 0 ? ", " + v["FailsToday"] + " failed today" : ""));
            string reply = DoubleDownApply(c, trigger, outcome, e, v);
            if (e != null)
            {
                bool settled = outcome != "Flat" || e.Closed;
                e.Used.Add("DoubleDown");
                Speak(said, reply, () => AfterTry(e, settled));
                return;
            }
            lay.ClearResponseRows();
            lay.AddPlayerLine(said);
            if (!string.IsNullOrEmpty(reply)) SayMomentLine(reply);
        }

        static readonly Dictionary<string, string> DdNpcFb = new Dictionary<string, string>
        {
            { "Win", "Oh! Well... aren't you a bold one. I think I like that." },
            { "Flat", "Smooth. Very smooth." },
            { "Fail", "How dare you. Keep that to yourself." },
        };

        // The outcome's effects; returns the NPC's line (fallback included).
        string DoubleDownApply(SocialContext c, string trigger, string outcome, ContextualResponses.Ev e, Dictionary<string, float> v)
        {
            string fam = DoubleDownFamily(trigger);
            bool inPeek = v["InPeek"] >= 1f;
            string extraLine = null;
            if (outcome == "Win")
            {
                if (e != null) ContextualResponses.Win(e, "DoubleDown", !inPeek);   // the bust forgiven (Busted - 1), the look allowed
                else
                {
                    c.Npc.Busted = Mathf.Max(0, c.Npc.Busted - 1);
                    if (!inPeek) ContextualResponses.AllowLookToday(c, false);
                }
                try { if (LongMemory.Forget(c.Npc, "CaughtPeeking")) Debug.Log("[ConversationMode] Double down: the caught-peeking memory is forgiven."); } catch { }
                NpcDisposition.Change(c, "DoubleDownWin", 2, "doubled down and charmed them (" + trigger + ")", v);
                try { Face.Request("DoubleDown:Win", "Hap", 0f, "double down won", v); } catch { }
                if (inPeek)
                {
                    float p = 0.3f, s = 8f;
                    try { p = Web.Sum("DoubleDownPeekPatience", c, 0.3f, Web.NoBuiltIn, v, e, -1, trigger); } catch { }
                    try { s = Web.Sum("DoubleDownPeekTime", c, 8f, Web.NoBuiltIn, v, e, -1, trigger); } catch { }
                    Moments.DoubleDownPrize(p, s);
                }
                try { LowerPose.Peek(c, "DoubleDown:Win", true, false, false); } catch { }   // shows more by the skin rule
                TouchInviteQueue(c, "DoubleDown:Win");   // v0.99.27 (waits until the reply is said)
            }
            else if (outcome == "Flat")
            {
                try { Face.Request("DoubleDown:Flat", null, 0f, "double down fell flat", v); } catch { }
            }
            else
            {
                DoubleDownNoteFail(c);
                NpcDisposition.Change(c, "DoubleDownFail", 2, "doubled down and failed (" + trigger + ")", v);
                try { Face.Request("DoubleDown:Fail", "Ang", 0f, "double down failed", v); } catch { }
                try { LowerPose.Moment(c, "DoubleDown:Fail", v); } catch { }
                string how = Web.FirstWord("DoubleDownFail", c, "Words", e, CurTone(), trigger, v) ?? "Words";
                how = Retaliation.BoundSwap(c, "DoubleDown", how);   // v0.99.36 Role Prisoner: tied up (Web [First:PrisonerSwap])
                if ((how == "Slap" || how == "Escalate" || how == "Walk") && Retaliation.IsQuestNpc(c)) { Retaliation.QuestBlocked("double down " + how); how = "Words"; }
                Debug.Log("[ConversationMode] Double down failed (" + trigger + "): " + how + ".");
                switch (how)
                {
                    case "Bust":
                        // counted as caught staring (Peeper, memory, the bust tally the next retaliation reads)
                        c.Npc.Busted++;
                        NpcDisposition.Change(c, "BustedStaring", 1, "busted (double down failed)");
                        break;
                    case "Slap":
                    {
                        Retaliation.HitPlan h = null;
                        try { h = Retaliation.WitnessHit(c, false); } catch { }
                        if (h != null) QueueHit(c, h);
                        break;
                    }
                    case "Escalate":
                        if (e != null)
                            extraLine = ContextualResponses.Escalate(e, Web.Sum("EscalationAnger", c, 0f, 0.05f, null, e, -1, "DoubleDown"), false);
                        else
                            extraLine = DoubleDownRetaliate(c);
                        break;
                    case "Walk":
                        c.Npc.WalkedOut = true;
                        ScheduleWalkOut(2.4f, false);
                        if (e != null) e.Closed = true;
                        break;
                }
            }
            string mood = SvcMood();
            var keys = new List<string> {
                "DoubleDown:" + outcome + ":" + trigger + ":" + mood, "DoubleDown:" + outcome + ":" + trigger };
            if (fam != trigger) { keys.Add("DoubleDown:" + outcome + ":" + fam + ":" + mood); keys.Add("DoubleDown:" + outcome + ":" + fam); }
            keys.Add("DoubleDown:" + outcome + ":" + mood); keys.Add("DoubleDown:" + outcome);
            string line = ContextualResponses.FindKeys(c, keys, DdNpcFb[outcome]);
            if (!string.IsNullOrEmpty(extraLine)) line = string.IsNullOrEmpty(line) ? extraLine : line + " " + extraLine;
            return line;
        }

        // Outside Second chances: the NPC's own consequence profile (as a touch bust), within its ruthlessness.
        string DoubleDownRetaliate(SocialContext c)
        {
            if (!Retaliation.Enabled || Retaliation.IsQuestNpc(c) || Retaliation.IsBound(c)) return null;   // v0.99.36 + a tied-up prisoner
            Retaliation.Read r = null;
            try { r = Retaliation.Assess(c); } catch { }
            if (r == null) return null;
            string acted = null;
            var tried = new List<string> { "Arrest" };
            Retaliation.PendingHit = null;
            for (int i = 0; i < 3 && acted == null; i++)
            {
                string act = Retaliation.Choose(c, r, false, tried);
                if (act == null) break;
                tried.Add(act);
                acted = Retaliation.Do(c, r, act);
                Debug.Log("[ConversationMode] Double down: retaliation " + act + " -> " + (acted ?? "not possible now"));
            }
            if (Retaliation.PendingHit != null) { QueueHit(c, Retaliation.PendingHit); Retaliation.PendingHit = null; }
            if (acted == "Fee" || acted == "Fine") ContextualResponses.Raise(c, ContextualResponses.Kind.Penalty, acted, false, false, "DoubleDown");
            return acted != null ? EyesUpHere.Line(c, acted) : null;
        }

        // ---------------- self-check "DoubleDown" ----------------
        internal static string DoubleDownTestRun()
        {
            var bad = new List<string>();
            foreach (string t in new[] { "DoubleDownChance", "DoubleDownPeekPatience", "DoubleDownPeekTime" })
                if (!Web.HasTable("Sum", t)) bad.Add("no Sum:" + t);
            foreach (string t in new[] { "DoubleDownOutcome", "DoubleDownFail" })
                if (!Web.HasTable("First", t)) bad.Add("no First:" + t);
            if (!Web.HasGroup("CanDoubleDown")) bad.Add("no Group:CanDoubleDown");
            if (DoubleDownFamily("Touch:Slap") != "Touch" || DoubleDownFamily("Cover") != "Cover") bad.Add("family");
            int keep = Retaliation.QuestNpcTestForce;
            try
            {
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-doubledown-selftest" } };
                Retaliation.QuestNpcTestForce = 0;
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "FailsToday", 0 }, { "InPeek", 0 }, { "Squeeze", 0 } };
                foreach (string trig in new[] { "Stare:Busted", "Stare:EyesUp", "Stare:Again", "Stare:Noticed", "Touch:Enjoy", "Touch:Tease", "Touch:Flinch", "Touch:Slap", "Peek:Warn", "Cover" })
                {
                    float a = Web.Sum("DoubleDownChance", c, 0f, Web.NoBuiltIn, v, null, 1, trig);
                    if (float.IsNaN(a)) bad.Add("chance NaN " + trig);
                    float odds = SocialActs.Odds(c, "DoubleDown", a, null);
                    if (odds > 0.75f || odds < 0.005f) bad.Add(string.Format("odds {0:0.00} out of range for {1}", odds, trig));
                    v["FailsToday"] = 2;
                    float b = Web.Sum("DoubleDownChance", c, 0f, Web.NoBuiltIn, v, null, 1, trig);
                    v["FailsToday"] = 0;
                    if (!(b < a - 0.05f)) bad.Add("fails today ignored " + trig);
                    var o = new Dictionary<string, float>(v, StringComparer.OrdinalIgnoreCase) { { "Won", 1 }, { "Odds", 0.2f }, { "Roll", 0.1f } };
                    if (Web.FirstWord("DoubleDownOutcome", c, null, null, 1, trig, o) != "Win") bad.Add("win " + trig);
                    o["Won"] = 0; o["Roll"] = 0.95f;
                    if (Web.FirstWord("DoubleDownOutcome", c, null, null, 1, trig, o) != "Fail") bad.Add("far miss not Fail " + trig);
                    o["Roll"] = 0.25f;
                    if (Web.FirstWord("DoubleDownOutcome", c, null, null, 1, trig, o) != "Flat") bad.Add("near miss not Flat " + trig);
                    string f = Web.FirstWord("DoubleDownFail", c, null, null, 1, trig, o);
                    if (f != "Words" && f != "Bust" && f != "Slap" && f != "Escalate" && f != "Walk") bad.Add("fail kind '" + f + "' " + trig);
                }
                if (NpcDisposition.ChangeAmount(c, "DoubleDownWin") < 6) bad.Add("win opinion too small");
                if (NpcDisposition.ChangeAmount(c, "DoubleDownFail") > -4) bad.Add("fail opinion too small");
                if (Web.First("EventKind", c, null, -1, "DoubleDownWin") != "Charmed") bad.Add("event Charmed");
                if (Web.First("EventKind", c, null, -1, "DoubleDownFail") != "FlirtFailed") bad.Add("event FlirtFailed");
                if (LongMemory.KindId("Charmed") == 0 || LongMemory.KindId("FlirtFailed") == 0) bad.Add("memory kinds");
                if (LongMemory.KindId("Touched") == 0 || LongMemory.KindId("TouchedWelcome") == 0) bad.Add("touch memory kinds");
                var lab = DoubleDownLabels(null, "Touch:Slap");
                if (lab == null || lab.Length != 3 || Array.Exists(lab, s => string.IsNullOrEmpty(s))) bad.Add("labels");
            }
            catch (Exception ex) { bad.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            finally { Retaliation.QuestNpcTestForce = keep; }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }
}
