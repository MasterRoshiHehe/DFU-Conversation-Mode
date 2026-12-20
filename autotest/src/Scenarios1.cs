// CM Auto Test 0.5.0: live scenarios part 1 - event stream, interact punch, opinion/disposition, retaliation,
// names, age, trust. Each check reads CM's real stored state after a real in-game action (talk window, rows,
// portrait punch). Where an act has no live path the test can drive, the act goes through CM's real act pipeline
// (NpcDisposition.Change, the call every act site makes) and the line says "(pipeline)".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        static int FactionOfSocial(FactionFile.SocialGroups sg)
        {
            var fd = GameManager.Instance.PlayerEntity.FactionData;
            foreach (var kv in fd.FactionDict)
                if (kv.Value.sgroup == (int)sg && kv.Value.type == (int)FactionFile.FactionTypes.Group) return kv.Key;
            return -1;
        }

        // ================= Event stream + interact + opinion + retaliation =================
        IEnumerator EventScenario()
        {
            const string S = "Event stream";
            var p = Make("event target P (Merchants)", 510, 0, S); if (p == null) yield break;
            var q = Make("event target Q (no faction)", 0, 1, S); if (q == null) yield break;
            var kid = Make("event child C", 514, 0, S); if (kid == null) yield break;
            yield return null; yield return null;

            // ---- 1. the real portrait punch on P ----
            IEnumerator o = OpenCtx(p, "P"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            string pKey = KeyOf(ctxOpen);
            int op0 = IntOf(RecOf(ctxOpen), "Opinion"), disp0 = RefreshDisp(ctxOpen), tone = ToneNow();
            int today = Today();
            IEnumerator lp = LivePunch(p, 6); while (lp.MoveNext()) yield return lp.Current;
            Report.Section = "Interact (punch)";
            Report.Add(punchLanded ? R.PASS : R.WARN, "portrait punch on an adult (CMTest.Punch)", punchLanded ? "landed, reaction " + punchReaction : "6 punches, none landed (PunchHit rolls) or the hook refused: the event checks below use the act pipeline instead");
            Report.Section = S;
            bool live = punchLanded;
            if (!live)
            {
                if (Ctx() == null) { o = OpenCtx(p, "P again"); while (o.MoveNext()) yield return o.Current; if (ctxOpen == null) yield break; }
                Cm.Call("NpcDisposition", "Change", Ctx(), "PunchAngry", 2, "CM Auto Test (pipeline)", V("Hit", 1));
            }
            object ev = LastEvent(pKey, "StruckNpc");
            object ctx = Ctx() ?? ctxOpen;
            int expSev = Mathf.Clamp(Mathf.RoundToInt(WebSum("EventSeverity", ctx, V("Hit", 1), tone, "StruckNpc")), 1, 3);
            if (ev == null) Report.Add(R.FAIL, "landed punch stored as StruckNpc" + (live ? "" : " (pipeline)"), "no StruckNpc event for P");
            else
            {
                var bad = new List<string>();
                if (Convert.ToString(Cm.GetOn(ev, "N")) != EvId(pKey)) bad.Add("NPC id");
                if (IntOf(ev, "S") != expSev) bad.Add("severity " + IntOf(ev, "S") + " (Web [Sum:EventSeverity] says " + expSev + ")");
                if (IntOf(ev, "D") != today) bad.Add("day " + IntOf(ev, "D") + " (today " + today + ")");
                string bk = Convert.ToString(Cm.Call("Events", "BuildingKey"));
                if (Convert.ToString(Cm.GetOn(ev, "B")) != bk) bad.Add("building " + Cm.GetOn(ev, "B") + " (here " + bk + ")");
                string town = Convert.ToString(Cm.Call("TownTalk", "TownKey")) ?? "";
                if (Convert.ToString(Cm.GetOn(ev, "T")) != town) bad.Add("town " + Cm.GetOn(ev, "T") + " (here " + town + ")");
                if (live && IntOf(ev, "Tn") != tone) bad.Add("tone " + IntOf(ev, "Tn") + " (spoken " + tone + ")");
                if (IntOf(ev, "I") / 1000 != today) bad.Add("sequence " + IntOf(ev, "I"));
                Report.Add(bad.Count == 0 ? R.PASS : R.FAIL, "landed punch stored as StruckNpc" + (live ? " (live punch)" : " (pipeline)"), (bad.Count > 0 ? "WRONG: " + string.Join(", ", bad.ToArray()) + " || " : "") + EvText(ev));
            }
            // opinion + disposition moved the same way
            Report.Section = "Opinion and disposition";
            object recP = RecOf(Ctx() ?? ctxOpen);
            int op1 = IntOf(recP, "Opinion");
            int disp1 = Ctx() != null ? RefreshDisp(Ctx()) : int.MinValue;
            Report.Add(op1 <= op0 ? R.PASS : R.FAIL, "a landed punch never raises the saved opinion", "opinion " + op0 + " -> " + op1 + " (reaction " + (punchReaction ?? "pipeline") + ")");
            if (disp1 != int.MinValue && op1 != op0) Report.Add(Math.Sign(disp1 - disp0) == Math.Sign(op1 - op0) ? R.PASS : R.FAIL, "live disposition follows the opinion", "disposition " + disp0 + " -> " + disp1 + ", opinion " + op0 + " -> " + op1);
            // retaliation: ejecting reactions are blocked by the sandbox and flagged on the event
            Report.Section = "Retaliation, fines, ejection";
            if (live && ev != null)
            {
                bool eject = punchReaction == "ThrowOut" || punchReaction == "Guards" || punchReaction == "Retaliate";
                bool flag = (IntOf(ev, "F") & 1) != 0;
                Report.Add(flag == eject ? R.PASS : R.FAIL, "ejected flag on the event matches the reaction", "reaction " + punchReaction + ", flag " + flag);
                int blocked = 0; foreach (var kv in Blocked) blocked += kv.Value;
                if (eject) Report.Add(blocked > 0 ? R.PASS : R.FAIL, "the eject/guards/retaliate consequence was caught by the sandbox", "blocked so far: " + blocked);
                else Report.Add(R.INFO, "reaction did not eject", punchReaction);
            }
            // pipeline: a reaction that throws the player out (no hit) is an Ejected event with the flag
            {
                object c2 = Ctx();
                if (c2 == null) { o = OpenCtx(p, "P again"); while (o.MoveNext()) yield return o.Current; c2 = ctxOpen; }
                if (c2 != null)
                {
                    Cm.Call("NpcDisposition", "Change", c2, "PunchThrowOut", 2, "CM Auto Test (pipeline)", V("Hit", 0, "EjectNow", 1));
                    object ej = LastEvent(pKey, "Ejected");
                    Report.Add(ej != null && (IntOf(ej, "F") & 1) != 0 ? R.PASS : R.FAIL, "thrown out without a hit = Ejected event with the ejected flag (pipeline)", EvText(ej));
                    Cm.Call("NpcDisposition", "Change", c2, "RetaliationFine", 1, "CM Auto Test (pipeline)", null);
                    Report.Add(LastEvent(pKey, "Fined") != null ? R.PASS : R.FAIL, "a fine is stored as Fined (pipeline)", EvText(LastEvent(pKey, "Fined")));
                }
            }
            Report.Section = S;
            yield return CloseAllRoutine();

            // ---- 2. act kinds through the real act pipeline on Q ----
            o = OpenCtx(q, "Q"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            string qKey = KeyOf(ctxOpen);
            var acts = new[] {
                new object[] { "Donation", V("TierN", 1), "Donated" }, new object[] { "Intimidated", null, "Threatened" },
                new object[] { "BustedStaring", null, "CaughtPeeking" }, new object[] { "SpaceWarn", null, "PersonalSpace" },
                new object[] { "BribeTaken", null, "BribePaid" }, new object[] { "DemandRefused", null, "DemandRefused" },
            };
            var kinds = new StringBuilder(); var wrong = new List<string>();
            foreach (var a in acts)
            {
                int n0 = Cm.Get("Events", "Count") is int ? (int)Cm.Get("Events", "Count") : 0;
                Cm.Call("NpcDisposition", "Change", ctxOpen, (string)a[0], 1, "CM Auto Test (pipeline)", a[1]);
                object e = LastEvent(qKey, (string)a[2]);
                bool okk = e != null && IntOf(e, "D") == Today();
                kinds.Append(a[0]).Append("->").Append(e != null ? Convert.ToString(Cm.GetOn(e, "K")) : "nothing").Append("; ");
                if (!okk) wrong.Add(a[0] + " (expected " + a[2] + ")");
            }
            Report.Add(wrong.Count == 0 ? R.PASS : R.FAIL, "every act kind is stored as the planned event kind (pipeline)", (wrong.Count > 0 ? "WRONG: " + string.Join(", ", wrong.ToArray()) + " || " : "") + kinds);
            int beforeMiss = Convert.ToInt32(Cm.Call("Events", "CountNpc", qKey, "", 0));
            Cm.Call("NpcDisposition", "Change", ctxOpen, "PunchAngry", 2, "CM Auto Test (pipeline)", V("Hit", 0));
            int afterMiss = Convert.ToInt32(Cm.Call("Events", "CountNpc", qKey, "", 0));
            Report.Add(afterMiss == beforeMiss ? R.PASS : R.FAIL, "a missed punch is no event", beforeMiss + " -> " + afterMiss + " events for Q");
            // per-NPC cap
            int cap = Mathf.RoundToInt(WebSum("EventMaxPerNpc", ctxOpen, null, -1, null)); if (cap < 1) cap = 8;
            for (int i = 0; i < cap + 4; i++) Cm.Call("Events", "Record", ctxOpen, "Intimidated", null);
            int qn = Convert.ToInt32(Cm.Call("Events", "CountNpc", qKey, "", 0));
            Report.Add(qn == cap ? R.PASS : R.FAIL, "per-NPC cap keeps the newest " + cap, qn + " events stored for Q after " + (cap + 4) + " more acts");
            yield return CloseAllRoutine();

            // ---- 3. children: no punch, gentle kinds only ----
            o = OpenCtx(kid, "child C"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen != null)
            {
                bool punched = true; try { punched = Convert.ToBoolean(Cm.Call("CMTest", "Punch")); } catch { }
                Report.Section = "Interact (punch)";
                Report.Add(!punched ? R.PASS : R.FAIL, "a child can never be punched", "CMTest.Punch returned " + punched);
                Report.Section = S;
                string cKey = KeyOf(ctxOpen);
                Cm.Call("Events", "Record", ctxOpen, "Intimidated", null);
                Cm.Call("Events", "Record", ctxOpen, "BustedStaring", null);
                bool thr = LastEvent(cKey, "Threatened") != null, peek = LastEvent(cKey, "CaughtPeeking") != null;
                Report.Add(thr && !peek ? R.PASS : R.FAIL, "children store only the kinds in [List:EventChildKinds]", "Threatened stored " + thr + " (should be), CaughtPeeking stored " + peek + " (should not be)");
            }
            yield return CloseAllRoutine();

            // ---- 4. severity 3 (a noble) and fading by day jump ----
            int noble = FactionOfSocial(FactionFile.SocialGroups.Nobility);
            string nKey = null;
            if (noble > 0)
            {
                var n = Make("noble N", noble, 1, S);
                if (n != null)
                {
                    yield return null; yield return null;
                    o = OpenCtx(n, "noble N"); while (o.MoveNext()) yield return o.Current;
                    if (ctxOpen != null)
                    {
                        nKey = KeyOf(ctxOpen);
                        Cm.Call("NpcDisposition", "Change", ctxOpen, "PunchAngry", 2, "CM Auto Test (pipeline)", V("Hit", 1));
                        object ne = LastEvent(nKey, "StruckNpc");
                        Report.Add(ne != null && IntOf(ne, "S") == 3 ? R.PASS : R.FAIL, "striking a noble is severity 3", EvText(ne));
                    }
                    yield return CloseAllRoutine();
                }
            }
            else Report.Add(R.WARN, "severity 3 case", "no Nobility group faction found in the faction file");
            if (!HasDays) { Report.Add(R.FAIL, "fade by days", "CM has no CMTest.DayOffset (needs CM 0.77.5+)"); yield break; }
            int sevP = ev != null ? IntOf(ev, "S") : 2;
            Days(31);
            int pLeft = Convert.ToInt32(Cm.Call("Events", "CountNpc", pKey, "StruckNpc", 0));
            int nLeft = nKey != null ? Convert.ToInt32(Cm.Call("Events", "CountNpc", nKey, "StruckNpc", 0)) : -1;
            Report.Add(sevP < 3 && pLeft == 0 ? R.PASS : R.FAIL, "a normal event fades after 30 days", "31 days later: " + pLeft + " StruckNpc left for P (sev " + sevP + ")");
            if (nKey != null) Report.Add(nLeft == 1 ? R.PASS : R.FAIL, "a severe event is still kept after 31 days", nLeft + " left for the noble");
            Days(91);
            if (nKey != null) { nLeft = Convert.ToInt32(Cm.Call("Events", "CountNpc", nKey, "StruckNpc", 0)); Report.Add(nLeft == 0 ? R.PASS : R.FAIL, "a severe event fades after 90 days", "91 days later: " + nLeft + " left"); }
            Days(0);
        }

        object CloseAllRoutine() { CloseTalkWindows(); return null; }

        // ================= Opinion decay (non-bonded NPC) =================
        IEnumerator DecayScenario()
        {
            const string S = "Opinion and disposition";
            if (!HasDays) { Report.Add(R.FAIL, "decay over days", "needs CMTest.DayOffset (CM 0.77.5+)"); yield break; }
            var d = Make("decay NPC D", 0, 0, S); if (d == null) yield break;
            yield return null; yield return null;
            IEnumerator o = OpenCtx(d, "D"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, -20);
            float forgive = 1f;
            try { object a = Cm.CallTyped("Archetypes", "For", new[] { Cm.T("SocialContext") }, ctxOpen); if (a != null) forgive = Convert.ToSingle(Cm.GetOn(a, "Forgive")); } catch { }
            int bonded = IntOf(RecOf(ctxOpen), "Bond");
            CloseTalkWindows(); yield return null; yield return null;
            Days(8);
            o = OpenCtx(d, "D 8 days later"); while (o.MoveNext()) yield return o.Current;
            if (ctxOpen == null) yield break;
            int op = IntOf(RecOf(ctxOpen), "Opinion");
            int steps = Convert.ToInt32(Cm.Call("NpcDisposition", "DecaySteps", 8, -20, forgive, bonded > 0));
            int exp = Math.Min(0, -20 + steps);
            Report.Add(op > -20 && op <= 0 ? (op == exp ? R.PASS : R.WARN) : R.FAIL, "a grudge fades toward 0 over days away (not past 0)", "opinion -20 -> " + op + " after 8 days (expected " + exp + ", forgive " + forgive.ToString("0.00") + ")");
            Report.Section = "Recognition greetings";
            object rec = RecOf(ctxOpen);
            Report.Add(IntOf(rec, "TimesMet") == 2 && IntOf(rec, "LastDay") == Today() && IntOf(rec, "PrevDay") == Today() - 8 ? R.PASS : R.FAIL, "meeting bookkeeping (TimesMet, LastDay, PrevDay)",
                "TimesMet " + IntOf(rec, "TimesMet") + " (2), LastDay " + IntOf(rec, "LastDay") + " (" + Today() + "), PrevDay " + IntOf(rec, "PrevDay") + " (" + (Today() - 8) + ")");
            int away = AwayAtOpen(rec);
            Report.Add(away == 8 ? R.PASS : R.FAIL, "days away seen by the greeting", away + " (8; NpcDisposition.awayAtOpen, captured at the open)");
            string band = Convert.ToString(Cm.Call("Web", "FirstWord", "Recognition", ctxOpen, "Stranger", null, -1, null, V("MetBefore", IntOf(rec, "TimesMet"), "DaysAway", 8, "AwayDays", 8)));
            Report.Add(R.INFO, "recognition band after 2 meetings, 8 days", band + "; greeting: " + Report.OneLine(Convert.ToString(Cm.Get("RefusalLines", "LastGreeting")), 160));
            Days(0);
        }

        // ================= Names, age, trust =================
        class NameCase { public string Label, Want; public int Opinion, Tone, Gender, Faction; public bool Search; }

        IEnumerator NameAgeTrustScenario()
        {
            var cases = new List<NameCase> {
                new NameCase { Label = "name R (disposition <= -30)", Want = "Refuse", Opinion = -80, Tone = 1, Gender = 0, Faction = 0 },
                new NameCase { Label = "name W (Wary)", Want = "Wary", Opinion = -25, Tone = 2, Gender = 1, Faction = 0, Search = true },
                new NameCase { Label = "name S (Stranger)", Want = "Stranger", Opinion = 0, Tone = 1, Gender = 0, Faction = 0 },
                new NameCase { Label = "name T (Trusting)", Want = "Trusting", Opinion = 25, Tone = 0, Gender = 1, Faction = 0, Search = true },
                new NameCase { Label = "name child K", Want = "Child", Opinion = 0, Tone = 1, Gender = 0, Faction = 514 },
            };
            var bandsSeen = new HashSet<string>();
            var lines = Cm.Get("AboutTalk", "lines") as IDictionary;
            string unknown = Cm.TryGet<string>("ImmersiveNames", "UnknownName", null);
            foreach (var nc in cases)
            {
                if (abortWhy != null) yield break;
                Report.Section = "Names and titles";
                var t = Make(nc.Label, nc.Faction, nc.Gender, "Names and titles"); if (t == null) continue;
                yield return null; yield return null;
                IEnumerator o = OpenCtx(t, nc.Label); while (o.MoveNext()) yield return o.Current;
                if (ctxOpen == null) continue;
                object ctx = ctxOpen; string key = KeyOf(ctx);
                // label before anything is told
                string lab0 = LabelName(openWin);
                Report.Add(unknown == null || lab0 == unknown ? R.PASS : R.FAIL, nc.Label + ": no name shown before it is given", "label '" + lab0 + "' (unknown = '" + unknown + "')");
                // bring the NPC into its band
                Cm.Call("CMTest", "SetTone", nc.Tone); yield return null;
                SetOpinion(ctx, nc.Opinion);
                string band = Band(ctx, nc.Tone);
                // 0.8.1: [First:TrustBand] makes anyone met fewer than 2 times a Stranger, and a first meeting can't reach
                // Trust 30 on opinion alone (0.5*disposition + 2*TimesMet ...): the Trusting case is a NPC met 3 times before.
                if (nc.Want == "Trusting") { Cm.SetOn(RecOf(ctx), "TimesMet", 3); band = Band(ctx, nc.Tone); }
                if (nc.Search && band != nc.Want)
                {
                    for (int op = nc.Want == "Wary" ? -29 : 15; (nc.Want == "Wary" ? op <= 10 : op <= 69) && band != nc.Want; op += 2)
                        for (int tn = 0; tn < 3 && band != nc.Want; tn++)
                        {
                            Cm.Call("CMTest", "SetTone", tn); SetOpinion(ctx, op);
                            if (RefreshDisp(ctx) <= -30) continue;
                            band = Band(ctx, tn); nc.Tone = tn; nc.Opinion = op;
                        }
                    yield return null;
                }
                int disp = RefreshDisp(ctx);
                int tone = ToneNow();
                band = Band(ctx, tone);
                bandsSeen.Add(band);
                Report.Section = "Trust bands";
                if (nc.Want == "Refuse" && disp > -30) Report.Add(R.FAIL, nc.Label + ": bring disposition to -30 or lower", "opinion -80 gives disposition " + disp + " only: the refusal rule could not be tested");
                if (nc.Want != "Refuse" && nc.Want != "Child")
                    Report.Add(band == nc.Want ? R.PASS : R.FAIL, nc.Label + ": reach trust band " + nc.Want, "band " + band + " at opinion " + nc.Opinion + ", disposition " + disp + ", tone " + tone + ", met " + IntOf(RecOf(ctx), "TimesMet") + ", trust " + TrustScore(ctx, tone).ToString("0.0"));
                // ---- name ----
                Report.Section = "Names and titles";
                string full = GameManager.Instance.TalkManager.NameNPC ?? "";
                object[] ta = { ctx, null };
                string tkind = Convert.ToString(Cm.CallArgs("NameReveal", "Title", ta)); string tw = Convert.ToString(ta[1] ?? "");
                object[] sa = { full, null, null }; Cm.CallArgs("NameReveal", "Split", sa); string last = Convert.ToString(sa[2] ?? "");
                bool hasTitle = Convert.ToBoolean(Cm.Call("NameReveal", "NameHasTitle", ctx, full));
                float roll = AnswerRoll(ctx, 0);
                string form = hasTitle ? "Full" : Convert.ToString(Cm.Call("NameReveal", "Decide", ctx, tone, roll, false, tkind, last.Length > 0));
                string eff = Convert.ToString(Cm.Call("NameReveal", "Effective", form, full, tw));
                string shown = Convert.ToString(Cm.Call("NameReveal", "Shown", eff, full, tw));
                int deflects = Cm.TryGet<int>("ContextualResponses", "DeflectsRaised", 0);
                IEnumerator pk = PressKey("about|0"); while (pk.MoveNext()) yield return pk.Current;
                if (!keyFound) { Report.Add(R.FAIL, nc.Label + ": Ask > name row", "no row with key about|0 found under Ask; top rows: " + lastRowsSeen); CloseTalkWindows(); continue; }
                string nf = Fact(key, "NameForm"), nn = Fact(key, "Name");
                object[] ga = { null }; string given = Convert.ToString(Cm.CallArgs("ImmersiveNames", "Given", ga)); string gform = Convert.ToString(ga[0]);
                var bad = new List<string>();
                if (eff == "Refuse")
                {
                    if (nn != null) bad.Add("a Name fact was stored for a refusal ('" + nn + "')");
                    if (!Convert.ToBoolean(Cm.Call("ImmersiveNames", "HideCurrent"))) bad.Add("name not hidden after a refusal");
                    if (Cm.TryGet<int>("ContextualResponses", "DeflectsRaised", 0) <= deflects) bad.Add("no deflect raised (Second chances cause)");
                }
                else
                {
                    if (nf != eff) bad.Add("stored form " + nf + " (decided " + eff + ")");
                    if (nn != shown) bad.Add("stored name '" + nn + "' (should be '" + shown + "')");
                    if (given != shown) bad.Add("ImmersiveNames.Given '" + given + "'");
                    yield return null;
                    string lab = LabelName(openWin);
                    if (lab != shown) bad.Add("window label '" + lab + "'");
                }
                Report.Add(bad.Count == 0 ? R.PASS : R.FAIL, nc.Label + ": the name answer is stored as decided", (bad.Count > 0 ? "WRONG: " + string.Join("; ", bad.ToArray()) + " || " : "") + "band " + band + ", tone " + tone + ", disposition " + disp + ", roll " + roll.ToString("0.00") + ", form " + eff + ", shown '" + shown + "'; answer: " + Report.OneLine(lastAnswer, 140));
                // design rules (independent of CM's own tables)
                string rule = null; bool ruleOk = true;
                if (nc.Want == "Child") { rule = "a child gives its first name"; ruleOk = eff == "First" || hasTitle; }
                else if (disp <= -30) { rule = "disposition <= -30 refuses the name"; ruleOk = eff == "Refuse"; }
                // 0.8.1: a one-word name (no last name, no title) can only be given as that one word
                else if (band == "Wary" && last.Length == 0 && tw.Length == 0) { rule = "a Wary NPC with a one-word name gives that word (no first-name-only choice exists)"; ruleOk = eff == "First" || eff == "Full"; }
                else if (band == "Wary") { rule = "a Wary NPC never gives its first name alone"; ruleOk = eff != "First"; }
                else if (band == "Trusting" && nc.Opinion < 40 && IntOf(RecOf(ctx), "TimesMet") < 4) { rule = "a Trusting NPC gives its first name"; ruleOk = eff == "First" || hasTitle; }
                if (rule != null) Report.Add(ruleOk ? R.PASS : R.FAIL, nc.Label + ": design rule: " + rule, "form " + eff + (hasTitle ? " (name carries a title: Full)" : ""));
                // no downgrade + repeat: ask again in another tone
                if (eff != "Refuse")
                {
                    Cm.Call("CMTest", "SetTone", (tone + 2) % 3); yield return null;
                    pk = PressKey("about|0"); while (pk.MoveNext()) yield return pk.Current;
                    Report.Add(Fact(key, "NameForm") == eff && Fact(key, "Name") == shown ? R.PASS : R.FAIL, nc.Label + ": asking again changes nothing (no downgrade)", "form " + Fact(key, "NameForm") + ", name '" + Fact(key, "Name") + "'; answer: " + Report.OneLine(lastAnswer, 120));
                    Cm.Call("CMTest", "SetTone", tone); yield return null;
                }
                // ---- age ----
                Report.Section = "Age answers";
                RefreshDisp(ctx);
                disp = RefreshDisp(ctx);
                string stage = Convert.ToString(Cm.Call("NpcAge", "Stage", ctx));
                string reveal = Convert.ToString(Cm.Call("AboutTalk", "AgeRevealKind", ctx, AnswerRoll(ctx, 5)));
                pk = PressKey("about|5"); while (pk.MoveNext()) yield return pk.Current;
                if (!keyFound) Report.Add(Cm.TryGet<bool>("NpcAge", "Enabled", true) ? R.FAIL : R.SKIP, nc.Label + ": Ask > age row", "no row with key about|5");
                else
                {
                    string af = Fact(key, "Age");
                    var ab = new List<string>();
                    if (af != reveal) ab.Add("stored '" + af + "' (decided " + reveal + ")");
                    if (Array.IndexOf(new[] { "Vague", "Refuse", "Lie", "Tease" }, af) < 0) ab.Add("kind '" + af + "' is not Vague/Refuse/Lie/Tease");
                    string ans = lastAnswer ?? "";
                    foreach (char ch in ans) if (char.IsDigit(ch)) { ab.Add("the answer has a number"); break; }
                    if (lines != null && af != "Refuse")
                        foreach (string other in new[] { "Child", "Young", "Adult", "Mature", "Elderly" })
                        {
                            if (other == stage) continue;
                            foreach (string sfx in new[] { "", ":Happy", ":Neutral", ":Angry" })
                            {
                                var l = lines.Contains("About:Age:" + af + ":" + other + sfx) ? lines["About:Age:" + af + ":" + other + sfx] as IList : null;
                                if (l == null) continue;
                                foreach (var x in l) { string s = Convert.ToString(x); if (s.IndexOf('%') < 0 && s.Length > 12 && ans.Contains(s)) ab.Add("line from the " + other + " stage"); }
                            }
                        }
                    if (disp <= -20 && af != "Refuse") ab.Add("design: disposition " + disp + " <= -20 must refuse");
                    Report.Add(ab.Count == 0 ? R.PASS : R.FAIL, nc.Label + ": age answer", (ab.Count > 0 ? "WRONG: " + string.Join("; ", ab.ToArray()) + " || " : "") + "stage " + stage + ", band " + Band(ctx, ToneNow()) + ", disposition " + disp + ", kind " + af + "; answer: " + Report.OneLine(ans, 140));
                }
                // ---- trust inputs on this live NPC ----
                Report.Section = "Trust bands";
                if (nc.Want == "Stranger")
                {
                    float pol = TrustScore(ctx, 0), nor = TrustScore(ctx, 1), blu = TrustScore(ctx, 2);
                    Report.Add(pol > nor && nor > blu ? R.PASS : R.FAIL, "tone order on a live NPC: Polite > Normal > Blunt", pol.ToString("0.0") + " / " + nor.ToString("0.0") + " / " + blu.ToString("0.0"));
                    SetOpinion(ctx, -40); float lo = TrustScore(ctx, 1); SetOpinion(ctx, 0); float mid = TrustScore(ctx, 1); SetOpinion(ctx, 40); float hi = TrustScore(ctx, 1);
                    Report.Add(lo < mid && mid < hi ? R.PASS : R.FAIL, "opinion raises trust", "opinion -40/0/40 -> trust " + lo.ToString("0.0") + " / " + mid.ToString("0.0") + " / " + hi.ToString("0.0"));
                    SetOpinion(ctx, 0);
                    object rec = RecOf(ctx); int tm0 = IntOf(rec, "TimesMet");
                    Cm.SetOn(rec, "TimesMet", 3); float t3 = TrustScore(ctx, 1); Cm.SetOn(rec, "TimesMet", 4); float t4 = TrustScore(ctx, 1);
                    Cm.SetOn(rec, "TimesMet", 10); float t10 = TrustScore(ctx, 1); Cm.SetOn(rec, "TimesMet", 15); float t15 = TrustScore(ctx, 1);
                    Report.Add(t4 > t3 && Near(t10, t15) ? R.PASS : R.FAIL, "times met raise trust up to 10 meetings", "3/4/10/15 met -> " + t3.ToString("0.0") + " / " + t4.ToString("0.0") + " / " + t10.ToString("0.0") + " / " + t15.ToString("0.0"));
                    Cm.SetOn(rec, "TimesMet", 3); string nb = Band(ctx, 1); bandsSeen.Add(nb);
                    Report.Add(nb == "Neutral" ? R.PASS : R.WARN, "met 3 times at opinion 0 = Neutral", "band " + nb + ", trust " + TrustScore(ctx, 1).ToString("0.0"));
                    Cm.SetOn(rec, "TimesMet", tm0);
                }
                CloseTalkWindows(); yield return null; yield return null;
                // reopen: the given name is still known and shown
                if (eff != "Refuse")
                {
                    o = OpenCtx(t, nc.Label + " again"); while (o.MoveNext()) yield return o.Current;
                    if (ctxOpen != null) { Report.Section = "Names and titles"; yield return null; Report.Add(LabelName(openWin) == shown ? R.PASS : R.FAIL, nc.Label + ": the given name is shown on the next talk", "label '" + LabelName(openWin) + "'"); }
                    CloseTalkWindows(); yield return null;
                }
                Npcs.Despawn(t);
            }
            Report.Section = "Trust bands";
            var missing = new List<string>();
            foreach (string b in new[] { "Wary", "Stranger", "Neutral", "Trusting" }) if (!bandsSeen.Contains(b)) missing.Add(b);
            Report.Add(missing.Count == 0 ? R.PASS : R.FAIL, "every trust band reached on live NPCs", missing.Count == 0 ? "Wary, Stranger, Neutral, Trusting" : "never reached: " + string.Join(", ", missing.ToArray()));
        }
    }
}
