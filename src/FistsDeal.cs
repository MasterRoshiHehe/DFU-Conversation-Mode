// Project:         Conversation Mode (Daggerfall Unity mod)
// v0.86.0 (user 2026-12-21 06:15, standing rule): raising the fists (Interact punch mode) during ANY money choice always
// counts as an intimidation attempt with a Web-tagged outcome.
//   * Second chances money steps (an open fee/fine demand, the demand menu, bribe menus and amounts, the demand haggle):
//     the Second chances threat itself (ThreatSay, threat Strength): success wins the moment / drops the demand, a failed
//     or brave answer escalates as any failed threat does.
//   * Service money steps (room nights + room quote, training skills + training quote, donation amounts): SocialActs.Intimidate
//     (threat Strength), then Web [First:FistsDealOutcome] (Choice = Success|Fail|Brave; own numbers Price, Quote (1 = a price
//     is on the table), Room, Training, Donation, Roll, Inside): Yield = free (a quote) or cowed (no quote yet: the next
//     quote this talk gets Web number Cowed) | Discount = the quote again at [Sum:FistsDealDiscount] x the price |
//     Refuse = no deal | Escalate = [First:FistsDealEscalate] HitBack|ThrowOut|Guards|Retaliate (the punch reactions).
//     NPC lines [Fists:Deal:<Outcome>(:<Escalation>):<Kind>(:Mood)] then without the kind (%gold).
//   * The peek price step has its own (Peek.cs, PeekThreatStart).
// Children never (code). Memory only: the cowed mark is per talk.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        internal class FistsDeal
        {
            public string Kind;                       // Room | Training | Donation | SecondChances
            public int Price;                         // 0 = no price quoted yet
            public ConversationLayout.ResponseRow Marker;
            public Action Free;                       // the deal at no cost (a quote only)
            public Action<int> Requote;               // the quote again at a lower price (a quote only)
            public Action Reopen;                     // the step again (no quote yet)
            public ContextualResponses.Ev Ev;         // Second chances steps
        }

        internal FistsDeal fistsDeal;
        static SocialContext cowedCtx;                // the NPC who gave in to raised fists this talk (memory only)

        public static bool Cowed(SocialContext c) { return c != null && ReferenceEquals(c, cowedCtx) && ReferenceEquals(c, Social.Current); }

        // Called right after a money step's rows are on screen (marker = one of its rows).
        internal void MarkFistsDeal(string kind, List<ConversationLayout.ResponseRow> rows, int price = 0, Action free = null, Action<int> requote = null, Action reopen = null, ContextualResponses.Ev ev = null)
        {
            if (rows == null || rows.Count == 0) { fistsDeal = null; return; }
            fistsDeal = new FistsDeal { Kind = kind, Price = price, Marker = rows[0], Free = free, Requote = requote, Reopen = reopen, Ev = ev };
        }

        static readonly Dictionary<string, string> FistsDealFb = new Dictionary<string, string>
        {
            { "Yield", "Alright, alright! No need for that. It's yours, no charge." },
            { "Cowed", "Easy! Easy... I'll make you a fair price, I swear." },
            { "Discount", "Fine! Fine... %gold, then. That's the best I can do." },
            { "Refuse", "Put those down. You'll get nothing from me this way." },
            { "Escalate", "Raise your fists at me over coin? Wrong move." },
        };

        // From OnFistsRaised. true = handled (no normal fists reaction).
        internal bool FistsDealStart(SocialContext c)
        {
            FistsDeal d = fistsDeal;
            ConversationLayout lay = CurrentLayout();
            if (d == null || c == null || c.Npc == null || lay == null || !ReferenceEquals(c, Social.Current) || !lay.HasRow(d.Marker)) return false;
            if (Web.IsChild(c) || NpcAge.Stage(c) == "Child" || Moments.Running) return false;
            if (d.Ev != null && (d.Ev.C != c || d.Ev.Used.Contains("Intimidate") || d.Ev.Closed)) return false;   // one threat per moment
            fistsDeal = null;
            lay.ClearResponseRows();
            ConversationLayout.GoldHud = false;
            c.FistsRaised = true;
            float delay = 0.6f;
            try { delay = Web.Sum("FistsReactDelay", c, 0f, Web.NoBuiltIn, null, -1, "Deal"); } catch { }
            Log("Fists raised at a money choice ({0}{1}) = an intimidation attempt.", d.Kind, d.Price > 0 ? ", " + d.Price + " gold" : "");
            QueueReaction(delay, speak => FistsDealResolve(c, d, speak));
            return true;
        }

        void FistsDealResolve(SocialContext c, FistsDeal d, bool speak)
        {
            if (c == null || c.Npc == null || Web.IsChild(c)) return;
            if (d.Ev != null)
            {
                if (!speak) return;
                c.FistsReaction = "Challenge";
                ThreatSay(d.Ev, "Strength", null, null);
                if (d.Ev.Won) { c.FistsRaised = false; c.FistsReaction = "Nervous"; }
                return;
            }
            string result = SocialActs.Intimidate(c, "Strength");
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Price", d.Price }, { "Quote", d.Price > 0 ? 1 : 0 }, { "Room", d.Kind == "Room" ? 1 : 0 }, { "Training", d.Kind == "Training" ? 1 : 0 },
                { "Donation", d.Kind == "Donation" ? 1 : 0 }, { "Cure", d.Kind == "Cure" ? 1 : 0 }, { "Roll", SocialActs.Roll(c, "fistsdeal") }, { "Inside", 0 },
            };
            try { v["Inside"] = GameManager.Instance.PlayerEnterExit.IsPlayerInsideBuilding ? 1f : 0f; } catch { }
            string outcome = Web.FirstWord("FistsDealOutcome", c, result == "Success" ? "Yield" : result == "Brave" ? "Escalate" : "Refuse", null, -1, result, v) ?? "Refuse";
            string esc = outcome == "Escalate" ? (Web.FirstWord("FistsDealEscalate", c, "Retaliate", null, -1, result, v) ?? "Retaliate") : null;
            int newPrice = d.Price;
            if (outcome == "Discount")
            {
                float f = Mathf.Clamp(Web.Sum("FistsDealDiscount", c, 0.5f, Web.NoBuiltIn, v, null, -1, result), 0.1f, 1f);
                newPrice = Mathf.Max(1, Mathf.RoundToInt(d.Price * f));
                if (d.Requote == null || d.Price <= 0 || newPrice >= d.Price) outcome = "Yield";
            }
            string said = outcome;
            if (outcome == "Yield" && (d.Free == null || d.Price <= 0)) said = "Cowed";   // no quote yet: the NPC is rattled, the price will be kind
            Log("Fists at a money choice ({0}): intimidation {1} -> {2}{3}{4}.", d.Kind, result, said, esc != null ? " (" + esc + ")" : "", outcome == "Discount" ? ", " + d.Price + " -> " + newPrice + " gold" : "");
            NpcDisposition.Change(c, "FistsDeal", 1, "raised fists over money", v);
            string mood = ContextualResponses.MoodWord();
            var keys = new List<string>();
            if (esc != null) { keys.Add("Fists:Deal:Escalate:" + esc + ":" + d.Kind + ":" + mood); keys.Add("Fists:Deal:Escalate:" + esc + ":" + d.Kind); keys.Add("Fists:Deal:Escalate:" + esc + ":" + mood); keys.Add("Fists:Deal:Escalate:" + esc); }
            keys.Add("Fists:Deal:" + said + ":" + d.Kind + ":" + mood); keys.Add("Fists:Deal:" + said + ":" + d.Kind);
            keys.Add("Fists:Deal:" + said + ":" + mood); keys.Add("Fists:Deal:" + said);
            string fb; FistsDealFb.TryGetValue(said, out fb);
            string line = SvcFill(ContextualResponses.FindKeys(c, keys, fb) ?? fb, CurTone(), newPrice, null);
            if (!speak) line = null;
            switch (outcome)
            {
                case "Yield":
                    c.FistsRaised = false;   // the threat is over: putting them down is no fresh insult
                    c.FistsReaction = "Nervous";
                    if (said == "Cowed") cowedCtx = c;
                    if (line != null) SayLines(SplitSpeech(line), () => { if (said == "Yield") { if (d.Free != null) d.Free(); } else if (d.Reopen != null) d.Reopen(); });
                    return;
                case "Discount":
                    c.FistsRaised = false;
                    c.FistsReaction = "Nervous";
                    if (line != null) SayLines(SplitSpeech(line), () => d.Requote(newPrice));
                    return;
                case "Escalate":
                    c.FistsReaction = esc == "HitBack" || esc == "Retaliate" ? "Challenge" : "Wary";
                    PunchReact(c, esc, line, speak, null, mood);
                    return;
                default:
                    c.FistsReaction = "Wary";
                    if (line != null) SayLines(SplitSpeech(line), null);
                    return;
            }
        }

        // ---- v0.86.3 (user 06:29): fists raised DIRECTLY after a denied interaction = an intimidation roll aimed at what was denied ----
        // "Directly" = no other choice made since (any row click clears it) and within [Sum:FistsDeniedWindow] seconds.
        // Denials noted: a refused greeting / refused question (Second chances moment -> the Second chances threat: a win lifts the
        // refusal or answers the question), a refused peek (SoftNo, Busted, underpay, "again so soon"), a service grudge refusal,
        // training refusals (Refuse by tone; MembersOnly / TooSoon / TooSkilled / NothingLeft are RULES the NPC can't bend).
        // Others: SocialActs.Intimidate (threat Strength) -> Web [First:FistsDeniedOutcome] (Choice = Success|Fail|Brave; own
        // numbers Peek, Service, Training, Rule (1 = can't be bent), Roll, Inside): Yield (the denied thing is granted; a rule
        // or nothing to grant = Cowed, a frightened excuse) | Refuse | Escalate ([First:FistsDeniedEscalate]).
        // NPC lines [Fists:Denied:<Yield|Cowed|Refuse|Escalate>(:<Escalation>)(:<Kind>)(:Mood)]. Children never.
        internal class Denied { public SocialContext C; public string Kind; public bool Rule; public Action Grant; public ContextualResponses.Ev Ev; public float At; }
        internal Denied denied;
        static SocialContext grudgeLiftedCtx;   // a service grudge lifted by raised fists this talk (memory only)
        public static bool GrudgeLifted(SocialContext c) { return c != null && ReferenceEquals(c, grudgeLiftedCtx) && ReferenceEquals(c, Social.Current); }

        internal void NoteDenied(SocialContext c, string kind, Action grant = null, bool rule = false, ContextualResponses.Ev ev = null)
        {
            if (c == null || c.Npc == null || Web.IsChild(c)) return;
            denied = new Denied { C = c, Kind = kind, Rule = rule, Grant = grant, Ev = ev, At = Time.realtimeSinceStartup };
            Log("Denied ({0}{1}): raised fists now would be an intimidation roll.", kind, rule ? ", a rule" : "");
        }

        public static void ChoiceMade() { if (Instance != null) Instance.denied = null; }   // any row click: no longer "directly after"

        static readonly Dictionary<string, string> FistsDeniedFb = new Dictionary<string, string>
        {
            { "Yield", "Alright! Alright, you win. Put those down." },
            { "Cowed", "Easy! I would if I could, I swear it. It's not up to me!" },
            { "Refuse", "Threaten me all you like. The answer's still no." },
            { "Escalate", "You want to settle this with fists? So be it." },
        };

        internal bool FistsDeniedStart(SocialContext c)
        {
            Denied d = denied;
            if (d == null || c == null || c.Npc == null || !ReferenceEquals(d.C, c) || !ReferenceEquals(c, Social.Current)) return false;
            float window = 15f;
            try { window = Web.Sum("FistsDeniedWindow", c, 15f, Web.NoBuiltIn); } catch { }
            if (Time.realtimeSinceStartup - d.At > window) { denied = null; return false; }
            if (Web.IsChild(c) || NpcAge.Stage(c) == "Child" || Moments.Running) return false;
            if (d.Ev != null && (d.Ev.Closed || d.Ev.Used.Contains("Intimidate"))) { denied = null; return false; }
            denied = null;
            c.FistsRaised = true;
            float delay = 0.6f;
            try { delay = Web.Sum("FistsReactDelay", c, 0f, Web.NoBuiltIn, null, -1, "Denied"); } catch { }
            Log("Fists raised right after a denial ({0}) = an intimidation roll.", d.Kind);
            QueueReaction(delay, speak => FistsDeniedResolve(c, d, speak));
            return true;
        }

        void FistsDeniedResolve(SocialContext c, Denied d, bool speak)
        {
            if (c == null || c.Npc == null || Web.IsChild(c)) return;
            if (d.Ev != null)
            {
                if (!speak) return;
                c.FistsReaction = "Challenge";
                ThreatSay(d.Ev, "Strength", null, null);
                if (d.Ev.Won) { c.FistsRaised = false; c.FistsReaction = "Nervous"; }
                return;
            }
            string result = SocialActs.Intimidate(c, "Strength");
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Peek", d.Kind == "Peek" ? 1 : 0 }, { "Service", d.Kind == "Service" ? 1 : 0 }, { "Training", d.Kind == "Training" ? 1 : 0 },
                { "Rule", d.Rule || d.Grant == null ? 1 : 0 }, { "Roll", SocialActs.Roll(c, "fistsdenied") }, { "Inside", 0 },
            };
            try { v["Inside"] = GameManager.Instance.PlayerEnterExit.IsPlayerInsideBuilding ? 1f : 0f; } catch { }
            string outcome = Web.FirstWord("FistsDeniedOutcome", c, result == "Success" ? "Yield" : result == "Brave" ? "Escalate" : "Refuse", null, -1, result, v) ?? "Refuse";
            if (outcome == "Yield" && (d.Rule || d.Grant == null)) outcome = "Cowed";
            string esc = outcome == "Escalate" ? (Web.FirstWord("FistsDeniedEscalate", c, "Retaliate", null, -1, result, v) ?? "Retaliate") : null;
            Log("Fists after a denial ({0}): intimidation {1} -> {2}{3}.", d.Kind, result, outcome, esc != null ? " (" + esc + ")" : "");
            NpcDisposition.Change(c, "FistsDenied", 1, "raised fists after being refused", v);
            string mood = ContextualResponses.MoodWord();
            var keys = new List<string>();
            if (esc != null) { keys.Add("Fists:Denied:Escalate:" + esc + ":" + d.Kind + ":" + mood); keys.Add("Fists:Denied:Escalate:" + esc + ":" + d.Kind); keys.Add("Fists:Denied:Escalate:" + esc + ":" + mood); keys.Add("Fists:Denied:Escalate:" + esc); }
            keys.Add("Fists:Denied:" + outcome + ":" + d.Kind + ":" + mood); keys.Add("Fists:Denied:" + outcome + ":" + d.Kind);
            keys.Add("Fists:Denied:" + outcome + ":" + mood); keys.Add("Fists:Denied:" + outcome);
            string fb; FistsDeniedFb.TryGetValue(outcome, out fb);
            string line = SvcFill(ContextualResponses.FindKeys(c, keys, fb) ?? fb, CurTone(), -1, null);
            if (!speak) line = null;
            switch (outcome)
            {
                case "Yield":
                    c.FistsRaised = false;
                    c.FistsReaction = "Nervous";
                    if (line != null) SayLines(SplitSpeech(line), () => { if (d.Grant != null) d.Grant(); });
                    return;
                case "Cowed":
                    c.FistsRaised = false;
                    c.FistsReaction = "Nervous";
                    if (line != null) SayLines(SplitSpeech(line), null);
                    return;
                case "Escalate":
                    c.FistsReaction = esc == "HitBack" || esc == "Retaliate" ? "Challenge" : "Wary";
                    PunchReact(c, esc, line, speak, null, mood);
                    return;
                default:
                    c.FistsReaction = "Wary";
                    if (line != null) SayLines(SplitSpeech(line), null);
                    return;
            }
        }

        public static string FistsDealTestRun()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                foreach (string t in new[] { "FistsDealOutcome", "FistsDealEscalate" }) if (!Web.HasTable("First", t)) sb.Append("missing " + t + " ");
                if (!Web.HasTable("Sum", "FistsDealDiscount")) sb.Append("missing FistsDealDiscount ");
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-fistsdeal-selftest" } };
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Price", 100 }, { "Quote", 1 }, { "Room", 1 }, { "Training", 0 }, { "Donation", 0 }, { "Roll", 0.9f }, { "Inside", 1 } };
                string s = Web.FirstWord("FistsDealOutcome", c, "x", null, -1, "Success", v), b = Web.FirstWord("FistsDealOutcome", c, "x", null, -1, "Brave", v);
                if (s != "Yield" && s != "Discount") sb.Append("success " + s + " ");
                if (b != "Escalate" && b != "Refuse") sb.Append("brave " + b + " ");
                v["Donation"] = 1; v["Room"] = 0;
                string dn = Web.FirstWord("FistsDealOutcome", c, "x", null, -1, "Success", v);
                if (dn == "Yield" || dn == "Discount") sb.Append("donation " + dn + " ");
                string e = Web.FirstWord("FistsDealEscalate", c, "x", null, -1, "Brave", v);
                if (e != "HitBack" && e != "ThrowOut" && e != "Guards" && e != "Retaliate") sb.Append("escalate " + e + " ");
                if (Cowed(c)) sb.Append("cowed leak ");
                // v0.86.3 denials
                foreach (string t in new[] { "FistsDeniedOutcome", "FistsDeniedEscalate" }) if (!Web.HasTable("First", t)) sb.Append("missing " + t + " ");
                if (!Web.HasTable("Sum", "FistsDeniedWindow")) sb.Append("missing FistsDeniedWindow ");
                var dv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Peek", 1 }, { "Service", 0 }, { "Training", 0 }, { "Rule", 0 }, { "Roll", 0.9f }, { "Inside", 1 } };
                string ds = Web.FirstWord("FistsDeniedOutcome", c, "x", null, -1, "Success", dv), db = Web.FirstWord("FistsDeniedOutcome", c, "x", null, -1, "Brave", dv);
                if (ds != "Yield" && ds != "Cowed") sb.Append("denied success " + ds + " ");
                if (db != "Escalate" && db != "Refuse") sb.Append("denied brave " + db + " ");
                if (GrudgeLifted(c)) sb.Append("grudge leak ");
            }
            catch (Exception ex) { sb.Append("threw " + ex.Message); }
            string r = sb.ToString().Trim();
            return r.Length == 0 ? "ok" : "FAIL " + r;
        }
    }
}
