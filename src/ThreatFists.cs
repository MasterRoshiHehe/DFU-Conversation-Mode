// v0.94.0 (user go 2026-12-22 16:35, research/threat-fists-spec.md): THREATS OPEN THE FISTS, v1.
//   * Physical threat (Second chances Intimidate, Strength odds): the NPC's outcome line, then the Interact fists come up.
//     Lowering them plays the result out (Success = the win; Fail/Brave = the usual escalation).
//     Success + a punch = BETRAYAL: the win is lost, Web [First:ThreatBetrayal] (Guards | HitBack | ThrowOut | Flee), opinion
//     ThreatBetrayal on top of the punch's own.
//     Fail/Brave + a punch: GiveIn is checked first, at most [Sum:ThreatPunchTries] punches per threat: Web [Sum:ThreatGiveIn]
//     (own numbers ThreatFail, ThreatBrave, ThreatTries, Power, Hit, Courage, Witnesses; Choice = Weak|Solid|Hard|Miss). GiveIn =
//     the threat's win plays out, opinion ThreatGiveIn, act Coerced, lasting Ang face (Threat:GiveIn), Lower pose Cover.
//     No GiveIn = the normal [First:PunchReaction] rows (own numbers ThreatSuccess/ThreatFail/ThreatBrave/ThreatTries).
//   * Plain threat (no fists): raising the fists by hand within [Sum:ThreatEscalateWindow] s of its result = it becomes a
//     Physical threat, re-rolled as Strength (counts in ThreatsToday). Line [Threat:Escalate(:<Success|Fail|Brave>)(:Mood)].
// Children never (CanIntimidate + FistAllowed). Memory only (instance fields, nothing saved).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        internal class ThreatFist
        {
            public ContextualResponses.Ev E;
            public SocialContext C;
            public string Threat;          // reply key part (Strength)
            public string Result;          // Success | Fail | Brave
            public Retaliation.FeeRecord Refund;
            public int Tries;              // punches checked for GiveIn
            public bool Raised;            // the fists are up for this threat
            public bool AlreadyWon;        // an escalated plain threat that had already won
        }
        internal ThreatFist threatFist;
        internal static bool ThreatFistsOn = true;   // setting Immersive > ThreatFists

        internal class PlainThreat { public ContextualResponses.Ev E; public SocialContext C; public string Result; public Retaliation.FeeRecord Refund; public float At; }
        internal PlainThreat plainThreat;

        ThreatFist ThreatFistFor(SocialContext c)
        {
            ThreatFist tf = threatFist;
            if (tf == null) return null;
            if (c == null || !ReferenceEquals(tf.C, c) || !ReferenceEquals(c, Social.Current)) { threatFist = null; return null; }
            return tf.Raised ? tf : null;
        }

        static int ThreatPunchMax(SocialContext c)
        {
            try { return Mathf.Max(0, Mathf.RoundToInt(Web.Sum("ThreatPunchTries", c, 2f, Web.NoBuiltIn))); } catch { return 2; }
        }

        // Physical: say the outcome, then raise the fists (the result waits for them to come down).
        void StartThreatFists(ContextualResponses.Ev e, string threat, string line, Retaliation.FeeRecord refund, string kind)
        {
            threatFist = new ThreatFist { E = e, C = e.C, Threat = threat, Result = kind, Refund = refund };
            Log("Threat: physical ({0}) -> {1}; fist mode, the hand comes up, then the NPC answers.", threat, kind);
            // v0.95.9 (user 12-22 18:00: "after my threat is clicked, the mode is changed to fist mode, then the hand will
            // come up and only after that, the NPC will react"). No Busy() offer slot here: an open offer sends Interact
            // back to Talk (TickViewMode), which was the 0.95.7 bug. The answer is queued like a fists reaction
            // ([Sum:ThreatFistLineDelay] after the switch; the hand takes ConversationLayout.FistRaiseTime to come up).
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            lay.ClearResponseRows();
            lay.EndOffer();
            lay.OfferToneLock = false;
            lay.AddPlayerLine(line);
            string npcLine = LongMemory.TakeDecision(ThreatOutcomeLine(e, threat, refund, kind));
            if (!FistAllowed(e.C))
            {
                // no fist mode possible: the old order (answer, then the result)
                Speak(null, npcLine, RaiseThreatFists);
                return;
            }
            RaiseThreatFists();
            if (string.IsNullOrEmpty(npcLine)) return;
            float delay = ConversationLayout.FistRaiseTime + 0.3f;
            try { delay = Mathf.Max(ConversationLayout.FistRaiseTime, Web.Sum("ThreatFistLineDelay", e.C, delay, Web.NoBuiltIn)); } catch { }
            QueueReaction(delay, speak => { if (speak) SayLines(new List<string> { npcLine }, null); });
        }

        void RaiseThreatFists()
        {
            ThreatFist tf = threatFist;
            ConversationLayout lay = CurrentLayout();
            if (tf == null) return;
            if (lay == null || !ReferenceEquals(tf.C, Social.Current) || !FistAllowed(tf.C))
            {
                threatFist = null;
                if (lay != null) ThreatPlayOut(tf.E, tf.Threat, null, tf.Refund, tf.Result, true);
                return;
            }
            lay.EndOffer();   // v0.95.8: any busy offer slot closed first, or TickViewMode lowers the fists the next frame
            if (ConversationLayout.FistsUp) ThreatFistsUp(tf.C);   // already in fist mode: no mode change, set it up here
            else lay.EnterFist();                                   // v0.97.0: Talk/View -> Interact with the fist; open hand -> Open-3 -> fist; -> OnFistsRaised -> ThreatFistsUp
        }

        // From OnFistsRaised. true = handled (no normal fists reaction).
        internal bool ThreatFistsUp(SocialContext c)
        {
            ThreatFist tf = threatFist;
            if (tf == null || tf.Raised || c == null || !ReferenceEquals(tf.C, c)) return false;
            tf.Raised = true;
            c.FistsRaised = true;
            c.FistsReaction = tf.Result == "Success" ? "Nervous" : tf.Result == "Brave" ? "Challenge" : "Wary";
            fistsSaidAt = Time.unscaledTime;
            // v0.95.8 (user: "add a grace period so I can at least have the hand display before they react"): for
            // [Sum:ThreatFistGrace] seconds only the player (mode button / hotkey) can put the fists away; anything else
            // that tries is held off and logged with its caller.
            float grace = 2.5f;
            try { grace = Mathf.Max(0f, Web.Sum("ThreatFistGrace", c, 2.5f, Web.NoBuiltIn)); } catch { }
            ConversationLayout.FistGraceUntil = Time.unscaledTime + grace;
            Log("Threat: fists up ({0}); lowering them plays the result out (grace {1:0.0} s).", tf.Result, grace);
            return true;
        }

        // From OnFistsLowered. true = handled (no Fists apology moment).
        internal bool ThreatFistsDown(SocialContext c)
        {
            ThreatFist tf = ThreatFistFor(c);
            if (tf == null) return false;
            threatFist = null;
            c.FistsRaised = false;
            Log("Threat: fists lowered without a punch -> the {0} result plays out.", tf.Result);
            if (tf.AlreadyWon && tf.Result == "Success") { CloseResponses(tf.E); return true; }
            ThreatPlayOut(tf.E, tf.Threat, null, tf.Refund, tf.Result, true);
            return true;
        }

        // From Punch, after [First:PunchReaction]. Returns the reaction to use instead (null = keep it).
        internal string ThreatPunchReaction(SocialContext c, ThreatFist tf, string strength, Dictionary<string, float> v)
        {
            int tone = CurTone();
            try { v["Courage"] = SocialActs.Courage(c); } catch { v["Courage"] = 0.5f; }
            try { v["Witnesses"] = Retaliation.Witnesses(); } catch { v["Witnesses"] = 0f; }
            if (tf.Result == "Success")
            {
                string r = Web.FirstWord("ThreatBetrayal", c, "HitBack", null, tone, strength, v) ?? "HitBack";
                if (r != "Guards" && r != "HitBack" && r != "ThrowOut" && r != "Flee") r = "HitBack";
                threatFist = null;
                tf.E.Closed = true;
                NpcDisposition.Change(c, "ThreatBetrayal", 2, "punched after giving in to a threat", v);
                Log("Threat: punched after the NPC gave in = betrayal -> {0}.", r);
                return "Betrayal:" + r;
            }
            int max = ThreatPunchMax(c);
            tf.Tries++;
            v["ThreatTries"] = tf.Tries;
            if (tf.Tries <= max)
            {
                float ch = 0f;
                try { ch = Mathf.Clamp01(Web.Sum("ThreatGiveIn", c, 0f, Web.NoBuiltIn, v, null, tone, strength)); } catch { }
                float roll = SocialActs.Roll(c, "threatgivein" + tf.Tries);
                Log("Threat: punch {0}/{1} after a {2} threat: give-in chance {3:0.00}, roll {4:0.00}.", tf.Tries, max, tf.Result, ch, roll);
                if (roll < ch) { threatFist = null; return "GiveIn"; }
            }
            if (tf.Tries >= max)
            {
                // no more give-in checks: the punches are the answer now; the moment is over
                threatFist = null;
                tf.E.Closed = true;
                if (tf.E.K == ContextualResponses.Kind.Refused) ContextualResponses.MarkRefusedTried(c);
            }
            return null;
        }

        static readonly string GiveInFb = "Stop! Stop... alright, you win. Just stop hitting me.";

        void ThreatGiveIn(SocialContext c, ThreatFist tf, string line, bool speak)
        {
            try { TownTalk.Record(c, "Coerced"); } catch { }
            try { Face.Request("Threat:GiveIn", "Ang", 0f, "gave in to the fists"); } catch { }
            try { LowerPose.Moment(c, "Threat:GiveIn"); } catch { }
            c.FistsReaction = "Nervous";
            if (!speak) return;   // the talk closed first: nothing to win any more
            if (tf.AlreadyWon) { Say(line ?? GiveInFb); return; }
            ThreatPlayOut(tf.E, tf.Threat, null, tf.Refund, "Success", true, SvcFill(line ?? GiveInFb, CurTone(), -1, null));
        }

        // ---------------- plain threat -> raised fists ----------------
        void NotePlainThreat(ContextualResponses.Ev e, Retaliation.FeeRecord refund, string kind)
        {
            if (e == null || e.C == null || Web.IsChild(e.C)) return;
            plainThreat = new PlainThreat { E = e, C = e.C, Result = kind, Refund = refund, At = Time.realtimeSinceStartup };
        }

        // From OnFistsRaised. true = handled.
        internal bool ThreatEscalateStart(SocialContext c)
        {
            PlainThreat p = plainThreat;
            if (p == null || c == null || !ReferenceEquals(p.C, c) || !ReferenceEquals(c, Social.Current)) return false;
            float window = 15f;
            try { window = Web.Sum("ThreatEscalateWindow", c, 15f, Web.NoBuiltIn); } catch { }
            plainThreat = null;
            // v0.95.0: a newer choice on screen (a timed offer, a money step: rule 27 FistsDeal) wins over the old plain threat
            { ConversationLayout ql = CurrentLayout(); if (ql != null && ql.HasResponseRows) return false; }
            if (Time.realtimeSinceStartup - p.At > window || Web.IsChild(c) || !FistAllowed(c) || Moments.Running) return false;
            c.FistsRaised = true;
            fistsSaidAt = Time.unscaledTime;
            float delay = 0.6f;
            try { delay = Web.Sum("FistsReactDelay", c, 0f, Web.NoBuiltIn, null, -1, "Threat"); } catch { }
            Log("Threat: fists raised after a plain threat ({0}) = a physical threat, re-rolled as Strength.", p.Result);
            QueueReaction(delay, speak => ThreatEscalate(c, p, speak));
            return true;
        }

        void ThreatEscalate(SocialContext c, PlainThreat p, bool speak)
        {
            if (!speak || c == null || c.Npc == null) return;
            string kind = SocialActs.Intimidate(c, "Strength");
            string mood = ContextualResponses.MoodWord();
            string esc = ContextualResponses.FindKeys(c, new List<string> {
                "Threat:Escalate:" + p.Result + ":" + mood, "Threat:Escalate:" + p.Result, "Threat:Escalate:" + mood, "Threat:Escalate" }, "Oh, so now it's fists?");
            bool won = p.Result == "Success";
            p.E.Closed = false;
            threatFist = new ThreatFist { E = p.E, C = c, Threat = "Strength", Result = kind, Refund = won ? null : p.Refund, Raised = true, AlreadyWon = won };
            c.FistsReaction = kind == "Success" ? "Nervous" : kind == "Brave" ? "Challenge" : "Wary";
            string outLine = ThreatOutcomeLine(p.E, "Strength", threatFist.Refund, kind);
            var lines = new List<string>();
            if (!string.IsNullOrEmpty(esc)) lines.Add(SvcFill(esc, CurTone(), -1, null));
            if (!string.IsNullOrEmpty(outLine)) lines.Add(outLine);
            if (lines.Count > 0) SayLines(lines, null);
        }

        // ---------------- self-check ----------------
        internal static string ThreatFistsTestRun()
        {
            var bad = new List<string>();
            try
            {
                foreach (string t in new[] { "Sum:ThreatPunchTries", "Sum:ThreatGiveIn", "First:ThreatBetrayal", "Sum:ThreatEscalateWindow", "Sum:ThreatFistGrace", "Sum:ThreatFistLineDelay" })
                    if (!Web.HasTable(t.Split(':')[0], t.Split(':')[1])) bad.Add("no " + t);
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-threatfists-selftest" } };
                if (ThreatPunchMax(c) != 2) bad.Add("ThreatPunchTries " + ThreatPunchMax(c) + " (want 2)");
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ThreatFail", 1 }, { "ThreatBrave", 0 }, { "ThreatTries", 1 }, { "Courage", 0.2f }, { "Witnesses", 0 }, { "Hit", 1 }, { "Power", 0.5f } };
                float fail = Web.Sum("ThreatGiveIn", c, 0f, Web.NoBuiltIn, v, null, 1, "Hard");
                v["ThreatFail"] = 0; v["ThreatBrave"] = 1;
                float brave = Web.Sum("ThreatGiveIn", c, 0f, Web.NoBuiltIn, v, null, 1, "Hard");
                if (!(fail > brave)) bad.Add("Fail not more likely to give in than Brave (" + fail + " vs " + brave + ")");
                float braveWeak = Web.Sum("ThreatGiveIn", c, 0f, Web.NoBuiltIn, v, null, 1, "Weak");
                if (braveWeak > 0.001f) bad.Add("Brave + Weak gives in " + braveWeak);
                string b = Web.FirstWord("ThreatBetrayal", c, "x", null, 1, "Solid", v);
                if (b != "Guards" && b != "HitBack" && b != "ThrowOut" && b != "Flee") bad.Add("betrayal reaction " + b);
                var pv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ThreatBrave", 1 }, { "ThreatTries", 1 }, { "Assaults", 0 }, { "Repeat", 0 }, { "Roll", 0.5f } };
                if (Web.FirstWord("PunchReaction", c, "x", null, -1, "Weak", pv) != "Laugh") bad.Add("Brave + Weak punch not Laugh");
                if (Web.First("LowerPose", c, null, -1, "Threat:GiveIn", null) != "Cover") bad.Add("GiveIn Lower pose not Cover");
                if (Web.Sum("OpinionChange", c, 0f, Web.NoBuiltIn, null, null, -1, "ThreatGiveIn") > -9f) bad.Add("GiveIn opinion loss too small");
            }
            catch (Exception e) { bad.Add("exception " + e.GetType().Name + " " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }
}
