// CM Auto Test 0.8.2: live scenarios part 6, for CM 0.77.18-0.77.19.
// 1. Refusal lift (CM 0.77.18, user go 16:03): in a talk that opened with a refused greeting, a stare caught inside the
//    brush-off replaces the Refused moment with a Bust. Winning that Bust (any Second chance) must also lift the refusal
//    (ConversationModeMain.Refused false, the "yourself" Ask row back, CM log "... also lifts the greeting refusal");
//    losing it must leave the refusal in place.
// 2. Organisation Ask path (CM 0.77.19): "one of the..." always opens the kind step ("guilds, namely..." /
//    "guilds, the one called..."), names read "the Thieves Guild?", and Back from a name list returns to the kind step.
// CM symbols looked up with Graphify on the 0.77.19 sources first (queries listed in the thread report), then read:
// ContextualResponses.Win, SocialActs.Open/Odds/Try, ConversationServices TalkToNpc prefix (refusal: reaction < -20),
// ConversationLayout CatPhrases/OrgPlurals/BackClicked/AboutRowsWanted, CMTest.Stare/ForceRoll/Moment.
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        // ================= Refusal lifted by a won Second chance (CM 0.77.18) =================
        IEnumerator RefusalLiftScenario()
        {
            const string S = "Second chances";
            if (!NeedApi(5, "refusal lift (Stare, ForceRoll)")) yield break;
            foreach (bool win in new[] { true, false })
            {
                string label = win ? "won Bust" : "lost Bust";
                bool done = false;
                for (int attempt = 0; attempt < 3 && !done && abortWhy == null; attempt++)
                {
                    var t = Make("refusal-lift NPC " + (win ? "W" : "L") + (attempt + 1) + " (Merchants)", 510, attempt % 2, S); if (t == null) yield break;
                    yield return null; yield return null;
                    // force the refused greeting through CM's own rule (reaction < -20): the NPC's faction rep, for this open only
                    var fd = GameManager.Instance.PlayerEntity.FactionData;
                    FactionFile.FactionData f0; bool hadF = fd.FactionDict.TryGetValue(510, out f0);
                    if (hadF) { var f1 = f0; f1.rep = -100; fd.FactionDict[510] = f1; }
                    foreach (var y in Seq(OpenCtx(t, "refusal-lift NPC (" + label + ")"))) yield return y;
                    if (hadF) fd.FactionDict[510] = f0;
                    if (ctxOpen == null) { Npcs.Despawn(t); continue; }
                    bool refused0 = RefusedNow();
                    if (!refused0) { Report.Add(R.INFO, label + ": force a refused greeting", "faction rep -100 did not refuse (" + t.Label + "); trying another NPC"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); continue; }
                    bool yourself0 = false; foreach (var y in Seq(FindYourselfRow(v => yourself0 = v))) yield return y;
                    // a stare caught inside the brush-off: the Bust moment replaces the Refused one
                    bool stared = false;
                    for (float u = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < u && !stared; )
                    { if (Ctx() == null) break; stared = Convert.ToBoolean(Cm.Call("CMTest", "Stare", true)); if (!stared) yield return null; }
                    foreach (var y in Seq(Wait(2f))) yield return y;
                    if (Ctx() != null) foreach (var y in Seq(WaitNpcDone())) yield return y;   // 0.8.3 (run 4): the Bust's rows come once the NPC has finished
                    if (!(DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow) || Ctx() == null) { Report.Add(R.INFO, label + ": stare inside the brush-off", "the NPC ended the talk (retaliation); trying another NPC"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); continue; }
                    foreach (var y in Seq(ToTop())) yield return y;
                    object ev = Cm.Get("ContextualResponses", "Active") ?? Cm.Get("ContextualResponses", "Pending");
                    string evKind = ev != null ? Convert.ToString(Cm.GetOn(ev, "K")) : "none";
                    if (!stared || evKind != "Bust") { Report.Add(R.INFO, label + ": stare inside the brush-off", "stare ran " + stared + ", moment now " + evKind + " (retaliation chose another act); trying another NPC"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); continue; }
                    // win or lose it through the real apology / smooth-talk path, odds pinned by ForceRoll
                    bool canAp = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanApologize", ev)), canBr = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanBribe", ev)), canIn = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanIntimidate", ev)), canSm = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanSmooth", ev));
                    var k6 = Rows().FindAll(x => x.Kind == 6);
                    int pick = canAp ? 1 : canSm ? 1 + (canBr ? 1 : 0) + (canIn ? 1 : 0) : -1;
                    if (pick < 0 || pick >= k6.Count) { Report.Add(R.FAIL, label + ": an apology or smooth-talk row on the Bust", "CanApologize " + canAp + ", CanSmooth " + canSm + "; rows: " + string.Join(" | ", k6.ConvertAll(x => x.Text).ToArray()) + "; " + MomentNow() + " (" + WaitedNote() + ")"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); done = true; break; }
                    Cm.Call("CMTest", "ForceRoll", "ActOdds", win ? 1.01f : 0f);
                    int lifted0 = Report.RefusalLiftLines;
                    var all = Rows(); int ix = all.FindIndex(x => x.Kind == 6 && x.Text == k6[pick].Text);
                    string said = null, path = k6[pick].Text;
                    pressing = true; Cm.Call("CMTest", "Press", ix); pressing = false;
                    for (int d = 0; d < 4 && said == null; d++)
                    {
                        foreach (var y in Seq(Wait(0.5f))) yield return y;
                        var r = Rows(); int p2 = r.FindIndex(x => x.Kind == 6 && !x.Grey);
                        if (p2 < 0) { said = NpcLine() ?? ""; break; }
                        path += " > " + r[p2].Text;
                        if (r[p2].Opens) { pressing = true; Cm.Call("CMTest", "Press", p2); pressing = false; continue; }
                        foreach (var y in Seq(PressForAnswer(p2))) yield return y;
                        said = lastAnswer ?? "";
                    }
                    foreach (var y in Seq(Wait(0.5f))) yield return y;
                    if (Ctx() != null) foreach (var y in Seq(WaitNpcDone(15f))) yield return y;
                    Cm.Call("CMTest", "ClearForced");
                    bool refused1 = RefusedNow();
                    int liftLines = Report.RefusalLiftLines - lifted0;
                    bool yourself1 = false; foreach (var y in Seq(FindYourselfRow(v => yourself1 = v))) yield return y;
                    string info = "path \"" + path + "\"; NPC: " + Report.OneLine(said, 90) + "; Refused " + refused0 + " -> " + refused1 + ", 'yourself' row " + yourself0 + " -> " + yourself1 + ", log lines " + liftLines;
                    if (win) Report.Add(!refused1 && yourself1 && liftLines > 0 ? R.PASS : R.FAIL, "a won Second chance on a Bust inside a refused talk lifts the refusal (Refused off, 'yourself' row back, log line) (CM 0.77.18)", info);
                    else Report.Add(refused1 && !yourself1 && liftLines == 0 ? R.PASS : R.FAIL, "a lost Second chance on a Bust inside a refused talk leaves the refusal (Refused on, 'yourself' row hidden) (CM 0.77.18)", info);
                    foreach (var y in Seq(CloseAll())) yield return y;
                    Npcs.Despawn(t);
                    done = true;
                }
                if (!done) Report.Add(R.FAIL, label + " on a refused talk", "NOT COVERED: 3 NPCs tried, none gave a refused talk with a Bust moment to answer (see the INFO lines)");
            }
            try { Cm.Call("CMTest", "ClearForced"); } catch { }
        }

        static bool RefusedNow() { try { return Convert.ToBoolean(Cm.Get("ConversationModeMain", "Refused")); } catch { return false; } }

        // Walks the main menu's categories (one level) for the Ask "yourself?" row; back to the main menu after.
        IEnumerator FindYourselfRow(Action<bool> result)
        {
            bool found = false;
            foreach (var y in Seq(ToTop())) yield return y;
            var top = Rows();
            if (top.Exists(x => (x.Text ?? "").IndexOf("yourself", StringComparison.OrdinalIgnoreCase) >= 0 && !x.Grey)) found = true;
            for (int i = 0; i < top.Count && !found; i++)
            {
                if (top[i].Kind == 6 || top[i].Kind == 0 || top[i].Kind == 1 || !top[i].Opens || top[i].Grey) continue;
                string sig = Sig(Rows());
                pressing = true; try { Cm.Call("CMTest", "Press", i); } catch { } pressing = false;
                yield return null; yield return null; yield return null;
                var r = Rows();
                if (Sig(r) != sig && r.Exists(x => (x.Text ?? "").IndexOf("yourself", StringComparison.OrdinalIgnoreCase) >= 0 && !x.Grey)) found = true;
                foreach (var y in Seq(ToTop())) yield return y;
                top = Rows();
            }
            result(found);
        }

        // ================= Organisation Ask path (CM 0.77.19) =================
        IEnumerator OrgPathScenario()
        {
            const string S = "Ask about the NPC";
            var n = Make("org path NPC (Merchants)", 510, 0, S); if (n == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(n, "org path NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 20);
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            foreach (var y in Seq(ToTop())) yield return y;
            // find "one of the..." one or two levels down
            bool atOrgs = false;
            var top = Rows();
            for (int i = 0; i < top.Count && !atOrgs; i++)
            {
                if (top[i].Kind == 6 || top[i].Kind == 0 || top[i].Kind == 1 || !top[i].Opens || top[i].Grey) continue;
                pressing = true; try { Cm.Call("CMTest", "Press", i); } catch { } pressing = false;
                yield return null; yield return null; yield return null;
                var r = Rows(); int oi = r.FindIndex(x => (x.Text ?? "").IndexOf("one of the", StringComparison.OrdinalIgnoreCase) >= 0 && !x.Grey);
                if (oi >= 0) { pressing = true; try { Cm.Call("CMTest", "Press", oi); } catch { } pressing = false; yield return null; yield return null; yield return null; atOrgs = true; break; }
                foreach (var y in Seq(ToTop())) yield return y;
                top = Rows();
            }
            if (!atOrgs) { Report.Add(R.FAIL, "Ask > \"one of the...\" (organisations)", "no \"one of the...\" row under any main-menu category; top rows: " + Report.OneLine(Sig(top), 200)); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(n); yield break; }
            var kinds = Rows().FindAll(x => x.Kind == 5);
            var badKind = kinds.FindAll(x => !((x.Text ?? "").EndsWith(", namely...") || (x.Text ?? "").EndsWith(", the one called...")));
            Report.Add(kinds.Count > 0 && badKind.Count == 0 ? R.PASS : R.FAIL, "\"one of the...\" always opens the kind step, each kind continuing the sentence (CM 0.77.19)", kinds.Count + " kind row(s): " + string.Join(" | ", kinds.ConvertAll(x => x.Text).ToArray()) + (kinds.Count == 0 ? "; rows: " + Report.OneLine(Sig(Rows()), 200) : ""));
            if (kinds.Count == 0) { foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(n); yield break; }
            string kindSig = Sig(Rows());
            int ki = Rows().FindIndex(x => x.Kind == 5 && !x.Grey);
            pressing = true; try { Cm.Call("CMTest", "Press", ki); } catch { } pressing = false;
            yield return null; yield return null; yield return null;
            var names = Rows().FindAll(x => (x.Kind == 0 || x.Kind == 2) && !x.Opens && !string.IsNullOrEmpty(x.Text));
            var capThe = names.FindAll(x => x.Text.StartsWith("The "));
            Report.Add(names.Count > 0 && capThe.Count == 0 ? R.PASS : R.FAIL, "a kind lists its organisations, names read \"the X?\" after \"namely...\" (CM 0.77.19)", names.Count + " name(s): " + Report.OneLine(string.Join(" | ", names.ConvertAll(x => x.Text).ToArray()), 200));
            try { Cm.Call("CMTest", "Back"); } catch { }
            yield return null; yield return null; yield return null;
            Report.Add(Sig(Rows()) == kindSig ? R.PASS : R.FAIL, "Back from an organisation list returns to the kind step (CM 0.77.19)", "rows now: " + Report.OneLine(Sig(Rows()), 200));
            // asking one of them still answers (the topic walk the Ask repeat check uses)
            if (names.Count > 0)
            {
                pressing = true; try { Cm.Call("CMTest", "Press", ki); } catch { } pressing = false;
                yield return null; yield return null; yield return null;
                int ni = Rows().FindIndex(x => (x.Kind == 0 || x.Kind == 2) && x.Text == names[0].Text);
                if (ni >= 0) { foreach (var y in Seq(PressForAnswer(ni))) yield return y; }
                Report.Add(ni >= 0 && !string.IsNullOrEmpty(lastAnswer) ? R.PASS : R.FAIL, "asking about an organisation through the kind step gets an answer", "\"" + names[0].Text + "\" -> " + Report.OneLine(lastAnswer, 120));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(n);
        }
    }
}
