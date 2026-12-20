// CM Auto Test 0.6.0: live scenarios part 3, for the systems Builder 2's codebase handoff (CODEBASE-HANDOFF-for-autotest.md)
// lists that 0.5.0 did not test live: archetypes, faction feelings / guild envy / tastes, menus and the sentence path,
// Ask about the NPC (seeded answers, prying limit, guarded NPCs), Ask repeat + the reload reset, raised fists, personal
// space, idle comments, eyes-up staring (with retaliation), recognition lines, Second chances acts (bribe, intimidate,
// moving on, tone lock). Uses the CMTest hooks of CM 0.77.6 (ApiVersion 2: State, PickedKeys, RaiseFists, Zoom, Moment)
// and CM 0.77.8 (ApiVersion 3: Stare, IdleNow). A hook that is missing gives SKIP lines, which the coverage table turns
// into FAIL "NOT COVERED".
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        // ---------------- helpers (ApiVersion 2/3) ----------------
        static IEnumerable Seq(IEnumerator e) { while (e.MoveNext()) yield return e.Current; }

        static Dictionary<string, string> St(int tone = -1)
        {
            var d = new Dictionary<string, string>();
            var o = Cm.Call("CMTest", "State", tone) as IDictionary;
            if (o != null) foreach (DictionaryEntry kv in o) d[Convert.ToString(kv.Key)] = Convert.ToString(kv.Value);
            return d;
        }
        static string Sv(Dictionary<string, string> d, string k) { string v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        static int Si(Dictionary<string, string> d, string k) { int v; return int.TryParse(Sv(d, k), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : int.MinValue; }

        static List<string> Picked()
        {
            var l = new List<string>();
            var o = Cm.Get("CMTest", "PickedKeys") as IList;
            if (o != null) foreach (var x in o) l.Add(Convert.ToString(x));
            return l;
        }
        static void ClearPicked() { StashPicks(); var o = Cm.Get("CMTest", "PickedKeys") as IList; if (o != null) o.Clear(); }
        static List<string> PickedWith(string prefix) { var l = new List<string>(); foreach (var p in Picked()) if (p.StartsWith(prefix, StringComparison.Ordinal)) l.Add(p); return l; }

        static bool HasHook(string m) { return Cm.M("CMTest", m) != null; }
        static object Layout() { return Cm.Main != null ? Cm.CallOn(Cm.Main, "CurrentLayout") : null; }
        static int ChangeAmount(object ctx, string key, Dictionary<string, float> vars = null) { return Convert.ToInt32(Cm.Call("NpcDisposition", "ChangeAmount", ctx, key, vars)); }
        static int EvCount(string key, string kind) { return Convert.ToInt32(Cm.Call("Events", "CountNpc", key, kind, 0)); }
        static int LineCount() { return Lines(60).Count; }
        static string WebFirst(string name, object ctx, string builtIn, int tone, string choice, Dictionary<string, float> vars)
        {
            return Convert.ToString(Cm.Call("Web", "FirstWord", name, ctx, builtIn, null, tone, choice, vars));
        }

        // Waits up to s seconds for f() to be true (checked every frame).
        bool untilOk;
        IEnumerator Until(Func<bool> f, float s)
        {
            untilOk = false;
            float end = Time.realtimeSinceStartup + s;
            while (Time.realtimeSinceStartup < end) { bool v = false; try { v = f(); } catch { } if (v) { untilOk = true; yield break; } yield return null; }
        }

        // Back to the top of the menu (up to 6 Back steps).
        IEnumerator ToTop()
        {
            for (int b = 0; b < 6; b++) { bool ok = false; try { ok = Convert.ToBoolean(Cm.Call("CMTest", "Back")); } catch { } yield return null; if (!ok) break; }
            yield return null;
        }

        bool NeedApi(int v, string what)
        {
            int api = Cm.ApiVersion;
            if (api >= v) return true;
            Report.Add(R.SKIP, what, "needs CMTest ApiVersion " + v + " (CM " + (v <= 1 ? "0.75.1" : v == 2 ? "0.77.6" : v == 3 ? "0.77.8" : v == 4 ? "0.77.10" : v == 5 ? "0.77.12" : "0.77.13") + " or newer); this CM build has ApiVersion " + api);
            return false;
        }

        // ---------------- per-talk checks fed from every talk the test opens (scenarios and the talk loop) ----------------
        readonly Dictionary<string, string> archByNpc = new Dictionary<string, string>();
        int feelSamples, feelBad; readonly List<string> feelFails = new List<string>(); readonly List<string> feelInfo = new List<string>();
        int envySeen;

        // Called with a talk open: records the archetype and checks the unearned disposition parts against the design.
        void PerTalkChecks(string label)
        {
            object ctx = Ctx(); if (ctx == null) return;
            string key = KeyOf(ctx); if (key == null) return;
            try { object a = Cm.CallTyped("Archetypes", "For", new[] { Cm.T("SocialContext") }, ctx); if (a != null && !key.StartsWith("M|")) archByNpc[key] = Convert.ToString(Cm.GetOn(a, "Primary")); } catch { }
            if (key.StartsWith("M|")) return;
            try
            {
                object p = Cm.Get("NpcDisposition", "cur");
                if (p == null) return;
                int stand = IntOf(p, "Standing"), temp = IntOf(p, "Temper"), feel = IntOf(p, "Feel"), envy = IntOf(p, "Envy"), ceil = IntOf(p, "Ceiling"), une = IntOf(p, "Unearned");
                feelSamples++;
                var bad = new List<string>();
                if (Math.Abs(feel) > 10) bad.Add("faction feelings " + feel + " (cap +-10)");
                if (Math.Abs(envy) > 8) bad.Add("guild envy " + envy + " (cap +-8)");
                if (ceil < 20 || ceil > 30) bad.Add("unearned ceiling " + ceil + " (design 20-30 by personality)");
                int exp = Mathf.Clamp(stand + temp + feel + envy, -70, ceil);
                if (une != exp) bad.Add("unearned " + une + " but standing " + stand + " + temperament " + temp + " + feelings " + feel + " + envy " + envy + " clamped to -70.." + ceil + " = " + exp);
                // the feelings part is what FactionFeelings computes for this NPC now
                try
                {
                    object tm = Cm.GetOn(ctx, "Tm");
                    int again = Convert.ToInt32(Cm.Call("FactionFeelings", "Feelings", tm, new StringBuilder()));
                    if (again != feel) bad.Add("feelings part " + feel + " but FactionFeelings.Feelings says " + again);
                    if (Cm.Call("GuildEnvy", "Find", tm) != null) { envySeen++; feelInfo.Add(label + ": fellow guild member, envy part " + envy); }
                }
                catch { }
                if (bad.Count > 0) { feelBad++; if (feelFails.Count < 12) feelFails.Add(label + ": " + string.Join("; ", bad.ToArray())); }
            }
            catch { }
        }

        // After all talks: archetype spread + feelings summary.
        void PerTalkReport()
        {
            Report.Section = "Archetypes";
            var tally = new Dictionary<string, int>();
            foreach (var kv in archByNpc) { int n; tally.TryGetValue(kv.Value ?? "none", out n); tally[kv.Value ?? "none"] = n + 1; }
            var parts = new List<string>(); string top = null; int topN = 0;
            foreach (var kv in tally) { parts.Add(kv.Key + " " + kv.Value); if (kv.Value > topN) { topN = kv.Value; top = kv.Key; } }
            int total = archByNpc.Count;
            if (total == 0) Report.Add(R.FAIL, "archetype spread over the NPCs talked to", "no archetype read in any talk");
            else if (total < 40) Report.Add(R.INFO, "archetype spread over " + total + " NPCs (too few to judge the 40% rule)", string.Join(", ", parts.ToArray()));
            else Report.Add(topN * 100 <= 40 * total ? R.PASS : R.FAIL, "no archetype over 40% across " + total + " NPCs", string.Join(", ", parts.ToArray()) + (topN * 100 > 40 * total ? " || " + top + " is " + (topN * 100 / total) + "%" : ""));
            if (tally.ContainsKey("none")) Report.Add(R.FAIL, "every static NPC has an archetype", tally["none"] + " NPC(s) without one");

            Report.Section = "Faction feelings, envy, tastes";
            if (feelSamples == 0) Report.Add(R.FAIL, "unearned disposition parts read during talks", "NpcDisposition's parts were never readable");
            else Report.Add(feelBad == 0 ? R.PASS : R.FAIL, "unearned disposition parts within design on " + feelSamples + " talks (feelings +-10, envy +-8, ceiling 20-30, unearned = clamp(standing+temper+feelings+envy, -70, ceiling), feelings = FactionFeelings now)", feelBad == 0 ? "all within" : feelBad + " talk(s) wrong: " + string.Join(" | ", feelFails.ToArray()));
            Report.Add(R.INFO, "fellow guild members met (guild envy part active)", envySeen + (feelInfo.Count > 0 ? ": " + string.Join("; ", feelInfo.GetRange(0, Math.Min(6, feelInfo.Count)).ToArray()) : " (the player shares no guild with the NPCs talked to)"));
            try
            {
                bool on = Convert.ToBoolean(Cm.Get("Tastes", "Enabled"));
                var tried = Cm.Get("Tastes", "triedDay") as IDictionary;
                if (!on) Report.Add(R.SKIP, "taste remarks", "Immersive > Tastes is off");
                else Report.Add(tried != null && tried.Count > 0 ? R.PASS : R.FAIL, "taste remark check ran after answers (Tastes.triedDay)", (tried != null ? tried.Count : 0) + " NPC(s) checked (which taste line was said is not observable: Tastes has its own line lookup that does not report to CMTest.PickedKeys)");
            }
            catch (Exception e) { Report.Add(R.FAIL, "taste remarks readable", e.Message); }
        }
        int tasteLines;
        DateTime runStartUtc;

        // CM's FreezeWatch writes CM-freeze-watch.txt (and CM-open-trace.txt on talk opens) next to Player.log when the main
        // thread stalls over 3 s. A file written during this run = a freeze during the test.
        void FreezeCheck()
        {
            Report.Section = "Infrastructure (talk open)";
            string f = System.IO.Path.Combine(Application.persistentDataPath, "CM-freeze-watch.txt");
            bool exists = System.IO.File.Exists(f);
            DateTime m = exists ? System.IO.File.GetLastWriteTimeUtc(f) : DateTime.MinValue;
            bool during = exists && m >= runStartUtc;
            Report.Add(!during ? R.PASS : R.FAIL, "no CM freeze-watch report during the run (main thread never stalled 3 s)", during ? "CM-freeze-watch.txt written at " + m.ToLocalTime().ToString("HH:mm:ss") + ": a freeze happened, send that file" : exists ? "file is older than this run" : "no file");
        }

        // ================= Guild join / leave rows (sandbox blocks the real join) =================
        // 0.8.3 (run 4: a level-1 character qualified for no guild, so no join offer came): raise every skill to 80 and the
        // Fighters/Mages Guild standing to at least 10 for this check only, then put both back (Safety's snapshot also holds them).
        IEnumerator GuildJoinScenario()
        {
            var pe0 = GameManager.Instance.PlayerEntity;
            var sk = new short[DaggerfallWorkshop.Game.Entity.DaggerfallSkills.Count];
            for (int i = 0; i < sk.Length; i++) { sk[i] = pe0.Skills.GetPermanentSkillValue((DaggerfallConnect.DFCareer.Skills)i); if (sk[i] < 80) pe0.Skills.SetPermanentSkillValue((DaggerfallConnect.DFCareer.Skills)i, 80); }
            var reps = new Dictionary<int, int>();
            foreach (var c in Npcs.ServiceNpcs()) if ((c.Label.StartsWith("FG_") || c.Label.StartsWith("MG_")) && c.BFaction > 0 && !reps.ContainsKey(c.BFaction)) { reps[c.BFaction] = pe0.FactionData.GetReputation(c.BFaction); if (reps[c.BFaction] < 10) pe0.FactionData.SetReputation(c.BFaction, 10); }
            try { foreach (var y in Seq(GuildJoinCore())) yield return y; }
            finally
            {
                for (int i = 0; i < sk.Length; i++) pe0.Skills.SetPermanentSkillValue((DaggerfallConnect.DFCareer.Skills)i, sk[i]);
                foreach (var kv in reps) pe0.FactionData.SetReputation(kv.Key, kv.Value);
            }
        }

        IEnumerator GuildJoinCore()
        {
            if (!NeedApi(1, "guild join rows")) yield break;
            const string S = "Guild join and leave";
            if (Cm.M("CMTest", "Services") == null) { Report.Add(R.SKIP, "guild join", "no CMTest.Services in this CM build"); yield break; }
            var gm = GameManager.Instance;
            var cands = Npcs.ServiceNpcs().FindAll(t => t.Label.StartsWith("FG_") || t.Label.StartsWith("MG_"));
            bool done = false; var notEligible = new HashSet<int>();
            foreach (var t in cands)
            {
                if (done || abortWhy != null) break;
                if (notEligible.Contains(t.BFaction)) continue;
                Npcs.FakeBuilding(t, snap);
                string err = Npcs.Spawn(t); if (err != null) { Npcs.RealBuilding(snap); continue; }
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(t, t.Label))) yield return y;
                if (ctxOpen == null) { Npcs.Despawn(t); Npcs.RealBuilding(snap); continue; }
                IList sv = null; try { sv = Cm.Call("CMTest", "Services") as IList; } catch { }
                int ix = -1; string kind = null, label = null;
                if (sv != null) for (int i = 0; i < sv.Count; i++) { string k = Convert.ToString(Cm.GetOn(sv[i], "Kind")); if (k == "Join" || k == "LeaveGuild") { ix = i; kind = k; label = Convert.ToString(Cm.GetOn(sv[i], "Label")); break; } }
                if (ix < 0) { foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); Npcs.RealBuilding(snap); continue; }
                done = true;
                var guild = gm.GuildManager.GetGuild(t.BFaction);
                bool member0 = guild != null && guild.IsMember();
                TakeNotes();
                Cm.Call("CMTest", "PressService", ix);
                foreach (var y in Seq(Wait(1f))) yield return y;
                // 0.8.1: a join is offered in the conversation (TryJoinInConversation): the NPC says its offer, then Yes/No
                // answer buttons (ConversationLayout.BeginOffer, not menu rows). Wait for them and press Yes.
                string offerInfo = "";
                if (kind == "Join")
                {
                    object lay = null; bool offered = false;
                    float until = Time.realtimeSinceStartup + 10f;
                    while (Time.realtimeSinceStartup < until)
                    {
                        try { lay = Cm.CallOn(Cm.Main, "CurrentLayout"); offered = lay != null && Convert.ToBoolean(Cm.GetOn(lay, "offerActive")); } catch { }
                        if (offered || lay == null) break;
                        yield return null;
                    }
                    if (offered)
                    {
                        var btns = Cm.GetOn(lay, "offerButtons") as IList;
                        if (btns != null && btns.Count > 0) { pressing = true; try { Cm.CallOn(btns[0], "TriggerMouseClick"); offerInfo = "offer answered Yes; "; } catch (Exception e) { offerInfo = "Yes click failed: " + e.Message + "; "; } pressing = false; }
                        foreach (var y in Seq(Wait(1f))) yield return y;
                    }
                    else
                    {
                        // the guild turned the character down (not eligible): try the next guild's NPC
                        Report.Add(R.INFO, "join offer at " + t.Label, "no Yes/No offer within 10 s (character not eligible?); NPC: " + Report.OneLine(NpcLine(), 120));
                        TakeNotes(); done = false; notEligible.Add(t.BFaction);
                        foreach (var y in Seq(CloseAll())) yield return y;
                        Npcs.Despawn(t); Npcs.RealBuilding(snap);
                        continue;
                    }
                }
                // a follow-up step (confirm / explain): press its first rows, deepest first
                for (int d = 0; d < 3 && kind != "Join"; d++)
                {
                    if (DaggerfallUI.UIManager.TopWindow is DaggerfallHUD) break;
                    if (!(DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow)) { CloseTalkWindowsTop(); yield return null; continue; }
                    var r = Rows(); int pick = r.FindIndex(x => x.Kind == 6 && !x.Grey);
                    if (pick < 0) break;
                    pressing = true; try { Cm.Call("CMTest", "Press", pick); } catch { } pressing = false;
                    foreach (var y in Seq(Wait(0.8f))) yield return y;
                }
                string notes = TakeNotes() ?? "";
                bool member1 = guild != null && guild.IsMember();
                bool blocked = notes.Contains(kind == "Join" ? "GuildJoin" : "GuildLeave");
                Report.Add(blocked && member0 == member1 ? R.PASS : R.FAIL, "pressing \"" + label + "\" (" + kind + ") at " + t.Label + " reaches the join/leave step and the sandbox blocks the real change", offerInfo + "sandbox notes: " + (notes.Length > 0 ? notes : "none") + "; member " + member0 + " -> " + member1);
                foreach (var y in Seq(CloseAll())) yield return y;
                Npcs.Despawn(t); Npcs.RealBuilding(snap);
            }
            if (!done) Report.Add(R.FAIL, "a Join / Leave service row that reaches the join step", "no Fighters/Mages Guild service NPC offered Join (with a Yes/No offer the character is eligible for) or LeaveGuild in CMTest.Services");
        }
        void CloseTalkWindowsTop()
        {
            var top = DaggerfallUI.UIManager.TopWindow;
            if (top == null || top is DaggerfallHUD || top is DaggerfallTalkWindow) return;
            var w = top as DaggerfallPopupWindow; if (w != null) w.CloseWindow(); else DaggerfallUI.UIManager.PopWindow();
        }

        // ================= Tone rolls warm an NPC once per tone per day (tester exploit fix) =================
        IEnumerator ToneRollScenario()
        {
            if (!NeedApi(1, "tone roll once per day")) yield break;
            const string S = "Opinion and disposition";
            string result = null;
            for (int n = 0; n < 4 && result == null; n++)
            {
                var t = Make("tone-roll NPC " + (n + 1), 510, n % 2, S); if (t == null) yield break;
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(t, "tone roll " + (n + 1)))) yield return y;
                if (ctxOpen == null) yield break;
                SetOpinion(ctxOpen, 5);
                Cm.Call("CMTest", "SetTone", 0); yield return null;
                topicPath = null; foreach (var y in Seq(ToTop())) yield return y;
                pathTxt.Clear(); foreach (var y in Seq(FindTopic(3, new List<int>()))) yield return y;
                if (topicPath == null) { Report.Add(R.FAIL, "tone roll", "no vanilla topic row to ask"); yield break; }
                var ans = new List<string>(); var prob = new List<string>();
                foreach (var y in Seq(AskTopic(ans, prob))) yield return y;
                object rec = CurNpcRec() ?? RecOf(ctxOpen);
                int mask = IntOf(rec, "ToneMask"), day = IntOf(rec, "ToneDay");
                foreach (var y in Seq(CloseAll())) yield return y;
                if ((mask & 1) == 0) { Npcs.Despawn(t); continue; }   // the polite roll failed here: try another NPC
                // a new conversation the same day: the polite roll may pass again but gives no second gain
                foreach (var y in Seq(OpenCtx(t, "tone roll " + (n + 1) + " again"))) yield return y;
                if (ctxOpen == null) yield break;
                Cm.Call("CMTest", "SetTone", 0); yield return null;
                int op0 = IntOf(RecOf(ctxOpen), "Opinion");
                foreach (var y in Seq(AskTopic(ans, prob))) yield return y;
                int op1 = IntOf(CurNpcRec() ?? RecOf(ctxOpen), "Opinion");
                result = (op1 - op0 <= 0 ? "PASS" : "FAIL") + "|polite roll passed in talk 1 (ToneMask " + mask + ", day " + day + " = today " + Today() + "); talk 2 same day: opinion " + op0 + " -> " + op1 + " (must not rise)";
                foreach (var y in Seq(CloseAll())) yield return y;
                Npcs.Despawn(t);
            }
            if (result == null) Report.Add(R.WARN, "a passed polite tone roll warms an NPC only once a day", "the polite (Etiquette) roll failed with 4 NPCs: no pass to check");
            else Report.Add(result.StartsWith("PASS") ? R.PASS : R.FAIL, "a passed polite tone roll warms an NPC only once a day (ToneDay/ToneMask)", result.Substring(5));
        }

        // ================= Archetypes: stable per NPC across talks, days and a load =================
        IEnumerator ArchetypeScenario()
        {
            if (!NeedApi(2, "archetype stability (State().Arch)")) yield break;
            var x = Make("archetype NPC X (Merchants)", 510, 0, "Archetypes"); if (x == null) yield break;
            yield return null; yield return null;
            var seen = new List<string>();
            for (int k = 0; k < 4; k++)
            {
                if (k == 2) Days(9);
                if (k == 3) { Days(0); Type t; string j = Safety.CmExportJson(out t); Safety.CmImportJson(j, t); yield return null; }
                foreach (var y in Seq(OpenCtx(x, "X talk " + (k + 1)))) yield return y;
                if (ctxOpen == null) yield break;
                seen.Add(Sv(St(), "Arch"));
                foreach (var y in Seq(CloseAll())) yield return y;
            }
            bool same = seen.Count == 4 && !string.IsNullOrEmpty(seen[0]) && seen.TrueForAll(a => a == seen[0]);
            Report.Add(same ? R.PASS : R.FAIL, "the same NPC keeps its archetype across talks, 9 days later and after a load (seeded)", string.Join(" / ", seen.ToArray()));
        }

        // ================= Menus and the sentence path =================
        IEnumerator MenuScenario()
        {
            if (!NeedApi(1, "menus")) yield break;
            var m = Make("menu NPC (Merchants)", 510, 1, "Menus and sentence path"); if (m == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(m, "menu NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 20);
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            var top = Rows(); string topSig = Sig(top);
            var cats = top.FindAll(r => r.Kind == 7);
            Report.Add(cats.Count > 0 ? R.PASS : R.FAIL, "main menu shows category rows (kind 7)", top.Count + " rows: " + Report.OneLine(topSig, 300));
            var dead = new List<string>(); var noBack = new List<string>(); var greys = new List<string>(); int opened = 0;
            for (int i = 0; i < top.Count; i++)
            {
                if (top[i].Grey) { greys.Add(top[i].Text); continue; }
                if (!top[i].Opens || (top[i].Kind != 7 && top[i].Kind != 1)) continue;
                foreach (var y in Seq(ToTop())) yield return y;
                if (Sig(Rows()) != topSig) { noBack.Add("could not get back to the main menu before \"" + top[i].Text + "\""); break; }
                pressing = true; try { Cm.Call("CMTest", "Press", i); } catch { } pressing = false;
                foreach (var y in Seq(Wait(0.3f))) yield return y;
                var step = Rows();
                if (step.Count == 0 || Sig(step) == topSig) dead.Add(top[i].Text); else opened++;
                try { Cm.Call("CMTest", "Back"); } catch { }
                foreach (var y in Seq(Wait(0.2f))) yield return y;
                if (Sig(Rows()) != topSig) noBack.Add("\"" + top[i].Text + "\": Back gave " + Report.OneLine(Sig(Rows()), 120));
            }
            Report.Add(dead.Count == 0 && opened > 0 ? R.PASS : R.FAIL, "every \"...\" row of the main menu opens a non-empty step", opened + " opened" + (dead.Count > 0 ? "; DEAD: " + string.Join(", ", dead.ToArray()) : ""));
            Report.Add(noBack.Count == 0 ? R.PASS : R.FAIL, "Back from each step returns to the same main menu", noBack.Count == 0 ? "all returned" : string.Join(" | ", noBack.ToArray()));
            if (greys.Count > 0) Report.Add(R.INFO, "grey rows in the main menu", string.Join(", ", greys.ToArray()));
            // tone changes the wording of the Ask step's rows
            int askIx = top.FindIndex(r => r.Kind == 7 && r.Opens && !r.Grey);
            if (askIx >= 0)
            {
                var sigs = new string[3];
                for (int t = 0; t < 3; t += 2)
                {
                    Cm.Call("CMTest", "SetTone", t); yield return null; yield return null;
                    foreach (var y in Seq(ToTop())) yield return y;
                    pressing = true; try { Cm.Call("CMTest", "Press", askIx); } catch { } pressing = false;
                    foreach (var y in Seq(Wait(0.3f))) yield return y;
                    sigs[t] = Sig(Rows());
                    foreach (var y in Seq(ToTop())) yield return y;
                }
                Report.Add(sigs[0] != sigs[2] ? R.PASS : R.FAIL, "tone changes the wording of the first step's rows (\"" + top[askIx].Text + "\")", "polite: " + Report.OneLine(sigs[0], 160) + " || blunt: " + Report.OneLine(sigs[2], 160));
                Cm.Call("CMTest", "SetTone", 1); yield return null;
            }
            // the main menu comes back after an answer
            foreach (var y in Seq(PressKey("about|1"))) yield return y;
            foreach (var y in Seq(Wait(0.4f))) yield return y;
            var after = Rows();
            bool back = after.Exists(r => r.Kind == 7);
            Report.Add(keyFound && back ? R.PASS : R.FAIL, "after an answer the main menu is back", keyFound ? "answer: " + Report.OneLine(lastAnswer, 100) + " || rows now: " + Report.OneLine(Sig(after), 160) : "Ask > role row not found; rows seen: " + Report.OneLine(lastRowsSeen, 200));
        }

        // ================= Ask about the NPC: seeded answers, prying limit, guarded NPCs =================
        IEnumerator AskAboutScenario()
        {
            if (!NeedApi(1, "Ask about the NPC")) yield break;
            const string S = "Ask about the NPC";
            var a = Make("ask NPC A (Merchants)", 510, 0, S); if (a == null) yield break;
            var g = Make("ask NPC G (guarded)", 510, 1, S); if (g == null) yield break;
            yield return null; yield return null;
            // AT1: same question twice, same answer (seeded per NPC + building + question)
            foreach (var y in Seq(OpenCtx(a, "A"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 25);
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            foreach (var y in Seq(PressKey("about|1"))) yield return y;
            string a1 = lastAnswer; bool f1 = keyFound;
            foreach (var y in Seq(PressKey("about|1"))) yield return y;
            string a2 = lastAnswer;
            if (!f1) Report.Add(R.FAIL, "Ask > role found", "no about|1 row; rows: " + Report.OneLine(lastRowsSeen, 200));
            // 0.8.1: CM puts a repeat opener ("I said so earlier.") before the same answer on purpose
            else Report.Add(a1 != null && a2 != null && (a1 == a2 || a2.EndsWith(a1)) ? R.PASS : R.FAIL, "the same question twice gives the same answer (seeded; a repeat opener before it is allowed)", "1st: " + Report.OneLine(a1, 120) + " || 2nd: " + Report.OneLine(a2, 120));
            string role = Fact(KeyOf(Ctx() ?? ctxOpen), "Role");
            Report.Add(!string.IsNullOrEmpty(role) ? R.PASS : R.FAIL, "the answer is saved as a learned fact (Role)", "Role = '" + role + "'");
            // AT2: prying in Blunt tone: more sensitive questions than [Sum:PryLimit] -> TooManyQuestions + a Deflect moment
            Cm.Call("CMTest", "SetTone", 2); yield return null;
            object ctx = Ctx();
            bool guarded = Convert.ToBoolean(Cm.Call("AboutTalk", "Guarded", ctx, 2));
            int limit = Convert.ToInt32(Cm.Call("AboutTalk", "PryLimit", ctx));
            if (guarded) Report.Add(R.WARN, "prying limit", "A is guarded in Blunt tone at disposition " + RefreshDisp(ctx) + ": sensitive questions are deflected before the limit counts");
            else if (limit > 3) Report.Add(R.WARN, "prying limit", "[Sum:PryLimit] is " + limit + " for A in Blunt tone: only 3 sensitive questions exist, the limit can't be passed in one talk");
            else
            {
                int deflects0 = Convert.ToInt32(Cm.Get("ContextualResponses", "DeflectsRaised"));
                int op0 = IntOf(RecOf(ctx), "Opinion");
                int expDrop = ChangeAmount(ctx, "TooManyQuestions");
                var asked = new List<string>(); int n = 0, overDelta = 0, dBefore = 0, dAfter = 0; bool over = false;
                foreach (string q in new[] { "about|2", "about|3", "about|4" })
                {
                    n++;
                    int ob = IntOf(CurNpcRec() ?? RecOf(ctx), "Opinion"); int db = Convert.ToInt32(Cm.Get("ContextualResponses", "DeflectsRaised"));
                    foreach (var y in Seq(PressKey(q))) yield return y;
                    if (n == limit + 1) { over = true; overDelta = IntOf(CurNpcRec() ?? RecOf(ctx), "Opinion") - ob; dBefore = db; dAfter = Convert.ToInt32(Cm.Get("ContextualResponses", "DeflectsRaised")); }
                    asked.Add(q + (keyFound ? "" : " (row missing)") + ": " + Report.OneLine(lastAnswer, 60));
                }
                int op1 = IntOf(RecOf(Ctx() ?? ctx), "Opinion");
                int deflects1 = Convert.ToInt32(Cm.Get("ContextualResponses", "DeflectsRaised"));
                bool ok = over && overDelta == expDrop && dAfter > dBefore;
                if (limit == 3) Report.Add(R.INFO, "prying limit", "PryLimit 3 in Blunt tone: 3 sensitive questions stay within it; opinion " + op0 + " -> " + op1);
                else Report.Add(ok ? R.PASS : R.FAIL, "more sensitive questions than [Sum:PryLimit] (" + limit + ") cost opinion (TooManyQuestions " + expDrop + ") and raise a Deflect", "question " + (limit + 1) + ": opinion change " + overDelta + ", deflect raised " + (dAfter > dBefore) + "; whole run opinion " + op0 + " -> " + op1 + " || " + string.Join(" | ", asked.ToArray()));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            // AT3: a guarded NPC (disposition below 0) deflects the guild question
            foreach (var y in Seq(OpenCtx(g, "G"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, -45);
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            ctx = Ctx();
            bool gGuard = Convert.ToBoolean(Cm.Call("AboutTalk", "Guarded", ctx, 1));
            int d0 = Convert.ToInt32(Cm.Get("ContextualResponses", "DeflectsRaised"));
            foreach (var y in Seq(PressKey("about|2"))) yield return y;
            int d1 = Convert.ToInt32(Cm.Get("ContextualResponses", "DeflectsRaised"));
            string gf = Fact(KeyOf(Ctx() ?? ctx), "Guild");
            if (!keyFound) Report.Add(R.FAIL, "guarded NPC: guild row found", "rows: " + Report.OneLine(lastRowsSeen, 200));
            else if (!gGuard) Report.Add(R.WARN, "guarded NPC deflects the guild question", "G is not guarded at disposition " + RefreshDisp(ctx) + " (Web [Sum:AboutGuard]); answer: " + Report.OneLine(lastAnswer, 100));
            else Report.Add(d1 > d0 && string.IsNullOrEmpty(gf) ? R.PASS : R.FAIL, "a guarded NPC (disposition " + RefreshDisp(ctx) + ") deflects the guild question, nothing learned", "deflects " + d0 + " -> " + d1 + ", Guild fact '" + gf + "', answer: " + Report.OneLine(lastAnswer, 100));
        }

        // ================= Ask repeat + the reload reset (GameMemory) =================
        List<int> topicPath; string topicText;
        // 0.8.1: the row texts along the path; AskTopic finds each row by its text (moment rows or asked topics shift indexes)
        readonly List<string> pathTxt = new List<string>(); List<string> topicTexts;
        readonly HashSet<string> deadTopics = new HashSet<string>(); object lastAskedRow;
        // 0.8.3: the layout's own Row object for a shown text (its TalkManager ListItem says what the NPC knows after the ask)
        static object LayoutRowByText(string text)
        {
            try
            {
                object lay = Cm.CallOn(Cm.Main, "CurrentLayout");
                var rows = lay != null ? Cm.GetOn(lay, "rows") as IList : null;
                if (rows != null) foreach (object r in rows) if (Convert.ToString(Cm.GetOn(r, "shown") ?? Cm.GetOn(r, "full")) == text) return r;
            }
            catch { }
            return null;
        }
        static string KnowledgeOf(object row)
        {
            try { object it = row != null ? Cm.GetOn(row, "item") : null; return it != null ? Convert.ToString(Cm.GetOn(it, "npcKnowledgeAboutItem")) : "?"; } catch { return "?"; }
        }
        IEnumerator FindTopic(int depth, List<int> path)
        {
            var rows = Rows();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.Kind != 0 || r.Grey || r.Opens || string.IsNullOrEmpty(r.Text)) continue;
                string lt = r.Text.ToLowerInvariant();
                if (lt.Contains("news") || lt.Contains("work") || lt.Contains("rumo")) continue;
                if (deadTopics.Contains(r.Text)) continue;   // 0.8.3: topics this NPC knew nothing about (CM hides them once asked)
                topicPath = new List<int>(path); topicPath.Add(i); topicText = r.Text; topicTexts = new List<string>(pathTxt); topicTexts.Add(r.Text); yield break;
            }
            if (depth <= 0) yield break;
            string sig = Sig(rows);
            for (int i = 0; i < rows.Count && topicPath == null; i++)
            {
                var r = rows[i];
                if (!r.Opens || r.Grey || (r.Kind != 7 && r.Kind != 2 && r.Kind != 5)) continue;
                pressing = true; try { Cm.Call("CMTest", "Press", i); } catch { } pressing = false;
                yield return null; yield return null; yield return null;
                if (Sig(Rows()) == sig) continue;
                path.Add(i); pathTxt.Add(r.Text);
                foreach (var y in Seq(FindTopic(depth - 1, path))) yield return y;
                path.RemoveAt(path.Count - 1); pathTxt.RemoveAt(pathTxt.Count - 1);
                if (topicPath != null) yield break;
                try { Cm.Call("CMTest", "Back"); } catch { }
                yield return null; yield return null;
                rows = Rows(); sig = Sig(rows);
            }
        }

        IEnumerator AskTopic(List<string> answers, List<string> problems)
        {
            foreach (var y in Seq(ToTop())) yield return y;
            for (int k = 0; k < topicPath.Count - 1; k++)
            {
                int at = topicPath[k];
                if (topicTexts != null && k < topicTexts.Count) { int byText = Rows().FindIndex(x => x.Text == topicTexts[k] && x.Kind != 6); if (byText >= 0) at = byText; }
                pressing = true; try { Cm.Call("CMTest", "Press", at); } catch { } pressing = false;
                yield return null; yield return null; yield return null;
            }
            var rows = Rows(); int last = rows.FindIndex(x => x.Text == topicText && x.Kind == 0);
            if (last < 0) { problems.Add("the topic row '" + topicText + "' is gone (rows: " + Report.OneLine(Sig(rows), 160) + ")"); yield break; }
            lastAskedRow = LayoutRowByText(topicText);
            foreach (var y in Seq(PressForAnswer(last))) yield return y;
            answers.Add(lastAnswer);
        }

        IEnumerator AskRepeatScenario()
        {
            if (!NeedApi(1, "Ask repeat")) yield break;
            const string S = "Ask repeat";
            try { if (!Convert.ToBoolean(Cm.Get("AskRepeat", "Enabled"))) { Report.Add(R.SKIP, "Ask repeat", "Immersive > AskRepeat is off"); yield break; } } catch { }
            var n = Make("ask-repeat NPC (Merchants)", 510, 0, S); if (n == null) yield break;
            yield return null; yield return null;
            Type st; string before = Safety.CmExportJson(out st);   // the "save" before any asking
            foreach (var y in Seq(OpenCtx(n, "repeat NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 15);
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            string key = KeyOf(ctxOpen);
            // 0.8.3 (run 4): a topic the NPC knows nothing about is a dead end CM hides once asked (by design, v0.36.3).
            // Ask a topic the NPC knows: after the first ask, if its ListItem says DoesNotKnowAboutItem, try the next topic.
            deadTopics.Clear();
            object ctx = Ctx();
            float patience = WebSum("AskRepeatPatience", ctx, null, 1, null);
            int op0 = IntOf(RecOf(ctx), "Opinion");
            int annoyed = ChangeAmount(ctx, "AskRepeatAnnoyed"), refused = ChangeAmount(ctx, "AskRepeatRefused");
            var answers = new List<string>(); var problems = new List<string>(); var stages = new List<int>(); var deltas = new List<int>();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                topicPath = null; topicText = null;
                foreach (var y in Seq(ToTop())) yield return y;
                pathTxt.Clear(); foreach (var y in Seq(FindTopic(3, new List<int>()))) yield return y;
                if (topicPath == null) break;
                answers.Clear(); problems.Clear();
                int opF = IntOf(CurNpcRec() ?? RecOf(ctx), "Opinion");
                foreach (var y in Seq(AskTopic(answers, problems))) yield return y;
                string know = KnowledgeOf(lastAskedRow);
                if (problems.Count == 0 && know != "DoesNotKnowAboutItem") { deltas.Add(IntOf(CurNpcRec() ?? RecOf(ctx), "Opinion") - opF); break; }
                Report.Add(R.INFO, "Ask repeat topic", "\"" + topicText + "\": the NPC knows nothing about it (" + know + "), CM hides such a dead end once asked; trying another topic");
                deadTopics.Add(topicText); topicPath = null;
            }
            if (topicPath == null) { Report.Add(R.FAIL, "a vanilla topic row (kind 0) the NPC knows about, to ask again", "none found within 3 menu levels" + (deadTopics.Count > 0 ? " (dead ends: " + string.Join(" | ", new List<string>(deadTopics).ToArray()) + ")" : "")); yield break; }
            for (int k = 1; k < 6; k++)
            {
                int opB = IntOf(CurNpcRec() ?? RecOf(ctx), "Opinion");
                if (k > 0)
                {
                    string w = WebFirst("AskRepeatStage", Ctx() ?? ctx, "1", 1, null, V("Over", k - patience, "Repeats", k));
                    stages.Add(w == "3" ? 3 : w == "2" ? 2 : 1);
                }
                foreach (var y in Seq(AskTopic(answers, problems))) yield return y;
                deltas.Add(IntOf(CurNpcRec() ?? RecOf(ctx), "Opinion") - opB);
                if (problems.Count > 0) break;
            }
            if (problems.Count > 0) { Report.Add(R.FAIL, "asking \"" + topicText + "\" 6 times", string.Join("; ", problems.ToArray())); yield break; }
            var counts = Cm.Get("AskRepeat", "counts") as IDictionary;
            int counted = -1; string ck = null;
            if (counts != null) foreach (DictionaryEntry kv in counts) if (Convert.ToString(kv.Key).StartsWith(key + "|") && Convert.ToInt32(kv.Value) > counted) { counted = Convert.ToInt32(kv.Value); ck = Convert.ToString(kv.Key); }   // 0.8.3: dead-end topics asked once are counted too
            Report.Add(counted == 6 ? R.PASS : R.FAIL, "the same topic asked 6 times is counted 6 times today", "counter " + counted + " for '" + ck + "'");
            var bad = new List<string>(); var opBad = new List<string>(); bool refusedOnce = false;
            for (int k = 1; k < answers.Count; k++)
            {
                int sg = stages[k - 1];
                string ans = answers[k] ?? "";
                if (sg == 3 && ans.Trim() != "...") bad.Add("ask " + (k + 1) + " stage 3 but said '" + Report.OneLine(ans, 60) + "'");
                if (sg < 3 && (ans.Trim() == "..." || ans == answers[0])) bad.Add("ask " + (k + 1) + " stage " + sg + " but no 'as I said' lead: '" + Report.OneLine(ans, 60) + "'");
                int expOp = sg == 2 ? annoyed : (sg == 3 && !refusedOnce) ? refused : 0;
                if (sg == 3) refusedOnce = true;
                if (k < deltas.Count && deltas[k] != expOp) opBad.Add("ask " + (k + 1) + " stage " + sg + ": opinion " + deltas[k] + ", table " + expOp);
            }
            Report.Add(bad.Count == 0 ? R.PASS : R.FAIL, "repeats escalate as [Sum:AskRepeatPatience] " + patience.ToString("0.#") + " / [First:AskRepeatStage] say (stages " + string.Join(",", stages.ConvertAll(x => x.ToString()).ToArray()) + ")",
                (bad.Count > 0 ? "WRONG: " + string.Join("; ", bad.ToArray()) + " || " : "") + "topic \"" + topicText + "\"; answers: " + string.Join(" | ", answers.ConvertAll(x => Report.OneLine(x, 50)).ToArray()));
            Report.Add(opBad.Count == 0 ? R.PASS : R.FAIL, "opinion cost of each repeat (AskRepeatAnnoyed " + annoyed + " per stage 2, AskRepeatRefused " + refused + " once at stage 3)", opBad.Count == 0 ? "per-ask changes " + string.Join(",", deltas.ConvertAll(x => x.ToString()).ToArray()) : string.Join("; ", opBad.ToArray()));
            // GM1: loading a save made before the asks forgets them; loading one made after keeps them (same day)
            foreach (var y in Seq(CloseAll())) yield return y;
            Report.Section = "Per-save memory isolation";
            string after = Safety.CmExportJson(out st);
            Safety.CmImportJson(before, st); yield return null;
            counts = Cm.Get("AskRepeat", "counts") as IDictionary;
            bool gone = counts == null || ck == null || !counts.Contains(ck);
            Report.Add(gone ? R.PASS : R.FAIL, "loading a save from before the asks forgets them (no \"again?\" from an unsaved run)", gone ? "counter cleared" : "counter still " + counts[ck]);
            Safety.CmImportJson(after, st); yield return null;
            counts = Cm.Get("AskRepeat", "counts") as IDictionary;
            int back = counts != null && ck != null && counts.Contains(ck) ? Convert.ToInt32(counts[ck]) : -1;
            Report.Add(back == 6 ? R.PASS : R.FAIL, "loading a save made after the asks (same day) keeps them", "counter " + back);
        }

        // ================= Interact: raised fists =================
        IEnumerator FistsScenario()
        {
            if (!NeedApi(2, "raised fists (CMTest.RaiseFists)")) yield break;
            const string S = "Interact (raised fists)";
            try { if (!Convert.ToBoolean(Cm.Get("ConversationModeMain", "InteractEnabled"))) { Report.Add(R.SKIP, "raised fists", "Immersive > InteractMode is off"); yield break; } } catch { }
            var f = Make("fists NPC (Merchants)", 510, 0, S); if (f == null) yield break;
            var kid = Make("fists child", 514, 1, S); if (kid == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(f, "fists NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 10);
            object ctx = Ctx(); string key = KeyOf(ctx);
            int op0 = IntOf(RecOf(ctx), "Opinion");
            int expF = ChangeAmount(ctx, "FistsRaised"), expG = ChangeAmount(ctx, "FistsRaisedGuards");
            ClearPicked();
            bool ok = Convert.ToBoolean(Cm.Call("CMTest", "RaiseFists"));
            if (!ok) { Report.Add(R.FAIL, "raise fists at an adult", "CMTest.RaiseFists returned false"); yield break; }
            foreach (var y in Seq(Wait(3f))) yield return y;
            ctx = Ctx() ?? ctx;
            string reaction = Convert.ToString(Cm.GetOn(ctx, "FistsReaction"));
            bool raised = Convert.ToBoolean(Cm.GetOn(ctx, "FistsRaised"));
            int op1 = IntOf(RecOf(ctx), "Opinion");
            int exp = reaction == "Guards" ? expG : expF;
            var lines = PickedWith("Interact:Fists:");
            Report.Add(raised && !string.IsNullOrEmpty(reaction) ? R.PASS : R.FAIL, "the NPC reacts to raised fists ([First:FistsRaised])", "reaction " + reaction + ", raised " + raised);
            Report.Add(op1 - op0 == exp ? R.PASS : R.FAIL, "raised fists cost the table's opinion (" + (reaction == "Guards" ? "FistsRaisedGuards" : "FistsRaised") + ")", "opinion " + op0 + " -> " + op1 + ", table says " + exp);
            Report.Add(lines.Count > 0 && lines[0].StartsWith("Interact:Fists:" + reaction) ? R.PASS : R.FAIL, "the reaction line is the " + reaction + " line", lines.Count > 0 ? string.Join(", ", lines.ToArray()) : "no Interact:Fists line picked (PickedKeys); last NPC line: " + Report.OneLine(NpcLine(), 100));
            if (reaction == "Guards") Report.Add(R.INFO, "guards reaction", "sandbox notes: " + (TakeNotes() ?? "none"));
            ClearPicked();
            int op2 = IntOf(RecOf(ctx), "Opinion");
            Cm.Call("CMTest", "RaiseFists");
            foreach (var y in Seq(Wait(2f))) yield return y;
            Report.Add(IntOf(RecOf(Ctx() ?? ctx), "Opinion") == op2 && PickedWith("Interact:Fists:").Count == 0 ? R.PASS : R.FAIL, "raising them again within 10 s gives no new reaction", "opinion " + op2 + " -> " + IntOf(RecOf(Ctx() ?? ctx), "Opinion") + ", lines " + PickedWith("Interact:Fists:").Count);
            foreach (var y in Seq(CloseAll())) yield return y;
            foreach (var y in Seq(OpenCtx(kid, "child"))) yield return y;
            if (ctxOpen == null) yield break;
            bool kidOk = Convert.ToBoolean(Cm.Call("CMTest", "RaiseFists"));
            Report.Add(!kidOk ? R.PASS : R.FAIL, "fists can't be raised at a child", "RaiseFists returned " + kidOk);
        }

        // ================= Personal space (View mode + Zoom) =================
        IEnumerator SpaceScenario()
        {
            if (!NeedApi(2, "personal space (CMTest.Zoom)")) yield break;
            const string S = "Personal space";
            try { if (!Convert.ToBoolean(Cm.Get("ConversationModeMain", "PersonalSpaceOn"))) { Report.Add(R.SKIP, "personal space", "Immersive > PersonalSpace is off"); yield break; } } catch { }
            // 0.8.1 (Builder 2): the space check runs in the portrait look code, which returns early while CM talks to the
            // NPC's sprite (no portrait: spawned test NPCs). Use a real scene NPC whose portrait is shown; spawned NPC last.
            TestNpc p = null; var spaceTried = new List<string>();
            var spaceCands = new List<TestNpc>(SceneNpcs(6));
            for (int ci = 0; ci <= spaceCands.Count && p == null && abortWhy == null; ci++)
            {
                TestNpc c0 = ci < spaceCands.Count ? spaceCands[ci] : Make("space NPC (Merchants)", 510, 1, S);
                if (c0 == null) break;
                if (ci == spaceCands.Count) { yield return null; yield return null; }
                foreach (var y in Seq(OpenCtx(c0, "space NPC " + c0.Label))) yield return y;
                if (ctxOpen == null) continue;
                foreach (var y in Seq(Wait(1.5f))) yield return y;   // CM decides portrait vs sprite after up to 0.75 s
                bool shown = false; try { shown = Convert.ToBoolean(Cm.Get("LitPanel", "Visible")); } catch { }
                if (shown) { p = c0; break; }
                spaceTried.Add(c0.Label);
                foreach (var y in Seq(CloseAll())) yield return y;
                if (ci == spaceCands.Count) Npcs.Despawn(c0);
            }
            if (p == null) { Report.Add(R.FAIL, "an NPC notices the player leaning in", "NOT COVERED: no NPC with a shown portrait to lean in on (tried " + (spaceTried.Count > 0 ? string.Join(", ", spaceTried.ToArray()) : "none") + ")"); yield break; }
            Report.Add(R.INFO, "personal space NPC", p.Label + (spaceTried.Count > 0 ? " (no portrait shown: " + string.Join(", ", spaceTried.ToArray()) + ")" : ""));
            SetOpinion(ctxOpen, 10);
            object ctx = Ctx(); string key = KeyOf(ctx);
            int ev0 = EvCount(key, "PersonalSpace");
            var order = new[] { "Notice", "StepBack", "Warn", "Dismiss" };
            var seen = new List<string>(); var opBad = new List<string>();
            int strikes = 0;
            float end = Time.realtimeSinceStartup + 90f;
            bool viewOk = true;
            ClearPicked();
            while (Time.realtimeSinceStartup < end && seen.Count < 4)
            {
                if (DaggerfallUI.UIManager.TopWindow is DaggerfallHUD || Ctx() == null) break;
                // the look controls (and with them the space check) only run in View mode
                try { object lay = Layout(); if (lay != null && !Convert.ToBoolean(Cm.Get("ConversationLayout", "ViewMode"))) Cm.CallOn(lay, "SetMode", 1); } catch { viewOk = false; }
                try { Cm.Call("CMTest", "Zoom", 3f); } catch { }
                int now = IntOf(Ctx(), "SpaceStrikes");
                if (now > strikes)
                {
                    strikes = now;
                    int opBefore = IntOf(RecOf(Ctx()), "Opinion");
                    yield return null; yield return null;
                    var sp = PickedWith("Space:"); ClearPicked();
                    string kind = null;
                    foreach (var k in order) foreach (var s in sp) if (s.StartsWith("Space:" + k)) kind = k;
                    seen.Add(kind ?? "?(" + string.Join(",", sp.ToArray()) + ")");
                    if (kind == "Dismiss") break;
                }
                yield return null;
            }
            Report.Add(R.INFO, "space reactions seen while leaning in (zoom 3x, View mode, up to 90 s)", seen.Count > 0 ? string.Join(" -> ", seen.ToArray()) : "none" + (viewOk ? "" : " (could not switch to View mode)"));
            if (seen.Count == 0)
            {
                float pc = -1f; try { pc = WebSum("SpaceCatch", ctx, V("Zoom", 3f, "CloseSeconds", 30f, "Strikes", 0f), 1, null); } catch { }
                Report.Add(R.FAIL, "an NPC notices the player leaning in", "no reaction in 90 s; [Sum:SpaceCatch] at zoom 3 = " + pc.ToString("0.00") + " per check");
            }
            else
            {
                bool rising = true; int last = -1;
                foreach (var s in seen) { int ix = Array.IndexOf(order, s); if (ix < 0 || ix < last) rising = false; last = Math.Max(last, ix); }
                Report.Add(rising ? R.PASS : R.FAIL, "reactions escalate Notice -> StepBack -> Warn -> Dismiss", string.Join(" -> ", seen.ToArray()));
                bool hard = seen.Exists(s => s == "StepBack" || s == "Warn" || s == "Dismiss");
                int ev1 = EvCount(key, "PersonalSpace");
                if (hard) Report.Add(ev1 > ev0 ? R.PASS : R.FAIL, "a step-back / warning / dismissal is stored as a PersonalSpace event", "events " + ev0 + " -> " + ev1);
                if (seen.Contains("Dismiss")) { string notes = TakeNotes(); Report.Add(notes != null && notes.Contains("WalkOut") ? R.PASS : R.FAIL, "the dismissal's walk-out is blocked by the sandbox", notes ?? "no sandbox note"); }
            }
            // leaning back stops the checks
            if (Ctx() != null && !(DaggerfallUI.UIManager.TopWindow is DaggerfallHUD))
            {
                try { Cm.Call("CMTest", "Zoom", 1f); } catch { }
                int s0 = IntOf(Ctx(), "SpaceStrikes");
                foreach (var y in Seq(Wait(12f))) yield return y;
                if (Ctx() != null) Report.Add(IntOf(Ctx(), "SpaceStrikes") == s0 ? R.PASS : R.FAIL, "at zoom 1 (leaning back) nothing more happens for 12 s", "strikes " + s0 + " -> " + IntOf(Ctx(), "SpaceStrikes"));
                try { object lay = Layout(); if (lay != null) Cm.CallOn(lay, "SetMode", 0); } catch { }
            }
        }

        // ================= Idle comments =================
        IEnumerator IdleScenario()
        {
            const string S = "Idle comments";
            try { if (!Convert.ToBoolean(Cm.Get("IdleTalk", "Enabled"))) { Report.Add(R.SKIP, "idle comments", "Immersive > IdleComments is off"); yield break; } } catch { }
            var n = Make("idle NPC (Merchants)", 510, 0, S); if (n == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(n, "idle NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            // 1. the real timer: Immersive > IdleDelay (x archetype patience) without input -> stage 1
            float delay = Cm.TryGet<float>("IdleTalk", "Delay", 15f), pat = 1f;
            try { object a = Cm.CallTyped("Archetypes", "For", new[] { Cm.T("SocialContext") }, Ctx()); if (a != null) pat = Convert.ToSingle(Cm.GetOn(a, "Patience")); } catch { }
            foreach (var y in Seq(Wait(2f))) yield return y;   // greeting lines settle
            int c0 = LineCount();
            float due = delay * pat;
            foreach (var y in Seq(Until(() => LineCount() > c0, due + 8f))) yield return y;
            Report.Add(untilOk ? R.PASS : R.FAIL, "after " + due.ToString("0") + " s without input the NPC speaks up (idle stage 1)", untilOk ? "line: " + Report.OneLine(NpcLine(), 120) : "no new line in " + (due + 8f).ToString("0") + " s");
            if (!NeedApi(3, "idle stages 2-3 (CMTest.IdleNow)")) yield break;
            // 2. stages 2 and 3 via IdleNow, then no 4th
            var said = new List<string>();
            for (int k = 0; k < 2; k++)
            {
                int c1 = LineCount();
                bool ok = Convert.ToBoolean(Cm.Call("CMTest", "IdleNow"));
                if (!ok) { said.Add("IdleNow refused at stage " + (k + 2)); break; }
                foreach (var y in Seq(Until(() => LineCount() > c1, 5f))) yield return y;
                said.Add(untilOk ? Report.OneLine(NpcLine(), 80) : "(no line)");
            }
            Report.Add(said.Count == 2 && !said.Exists(s => s == "(no line)" || s.StartsWith("IdleNow")) ? R.PASS : R.FAIL, "idle stages 2 and 3 each say a line", string.Join(" | ", said.ToArray()));
            bool fourth = Convert.ToBoolean(Cm.Call("CMTest", "IdleNow"));
            Report.Add(!fourth ? R.PASS : R.FAIL, "no 4th idle stage (stage 3 is the last)", "IdleNow after stage 3 returned " + fourth);
            // 3. (CM 0.77.17) a talk that opens right after another, with no frame between them (a service popup reopening the
            // talk does this), starts its idle escalation from stage 0
            var n2 = Make("idle NPC 2 (Merchants)", 510, 1, S); if (n2 == null) yield break;
            yield return null; yield return null;
            int stBefore = -1; try { stBefore = Convert.ToInt32(Cm.GetOn(Cm.Main, "idleStage")); } catch { }
            object ctxBefore = Ctx();
            CloseTalkWindows();
            // 0.8.3 (run 4): the player's click is refused while the old window is still on the stack this frame; open the
            // talk the way a service popup's reopen does (TalkManager.TalkToStaticNPC), same frame, then wait for CM to pick it up.
            string clickErr = null; try { GameManager.Instance.TalkManager.TalkToStaticNPC(n2.Npc, false); } catch (Exception e) { clickErr = e.GetType().Name + " " + e.Message; }
            bool newTalk = false;
            for (float u = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < u && !newTalk; ) { yield return null; newTalk = Ctx() != null && !ReferenceEquals(Ctx(), ctxBefore); }
            int stAfter = -1; try { stAfter = Convert.ToInt32(Cm.GetOn(Cm.Main, "idleStage")); } catch { }
            if (clickErr != null || !newTalk) Report.Add(R.FAIL, "a talk opened right after another starts idle from stage 0", "could not open the second talk in the same frame: " + (clickErr ?? "no new talk within 3 s (top window " + (DaggerfallUI.UIManager.TopWindow != null ? DaggerfallUI.UIManager.TopWindow.GetType().Name : "none") + ")"));
            else Report.Add(stBefore == 3 && stAfter == 0 ? R.PASS : R.FAIL, "a talk opened right after another (no frame between) starts idle from stage 0 (CM 0.77.17)", "stage " + stBefore + " at the close -> " + stAfter + " in the new talk");
            openWin = DaggerfallUI.UIManager.TopWindow as DaggerfallTalkWindow;
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(n2);
        }

        // ================= Eyes-up staring + retaliation (CMTest.Stare) =================
        IEnumerator StareScenario()
        {
            const string S = "Eyes-up and staring";
            if (!NeedApi(3, "eyes-up stare check (CMTest.Stare)")) yield break;
            var a = Make("stare NPC A (Merchants)", 510, 1, S); if (a == null) yield break;
            var kid = Make("stare child", 514, 1, S); if (kid == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(a, "stare A"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 10);
            object ctx = Ctx(); string key = KeyOf(ctx); object rec = RecOf(ctx);
            int pat0 = IntOf(rec, "Patience"), bust0 = IntOf(rec, "Busted");
            bool ran = false;
            for (float until = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < until && !ran; ) { ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", false)); if (!ran) yield return null; }
            foreach (var y in Seq(Wait(2f))) yield return y;
            rec = RecOf(Ctx() ?? ctx);
            int pat1 = IntOf(rec, "Patience"), bust1 = IntOf(rec, "Busted");
            Report.Add(ran && ((pat1 == pat0 - 1 && bust1 == bust0) || (pat0 <= 1 && bust1 == bust0 + 1)) ? R.PASS : R.FAIL, "a noticed-but-tolerated look costs one patience (a bust at patience 0)", "ran " + ran + ", patience " + pat0 + " -> " + pat1 + ", busted " + bust0 + " -> " + bust1);
            // caught: BustedStaring, Busted+1, CaughtPeeking event, a retaliation by profile (irreversible parts blocked)
            int peek0 = EvCount(key, "CaughtPeeking"), op0 = IntOf(rec, "Opinion");
            var pe = GameManager.Instance.PlayerEntity; var bk = GameManager.Instance.PlayerEnterExit.BuildingDiscoveryData.buildingKey;
            TakeNotes();
            ran = false;
            for (float until = Time.realtimeSinceStartup + 15f; Time.realtimeSinceStartup < until && !ran; ) { if (Ctx() == null) break; ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", true)); if (!ran) yield return null; }
            foreach (var y in Seq(Wait(2f))) yield return y;
            // 0.8.3 (run 4): the Bust's rows come after the bust sequence and the NPC's line; wait, then look in the main menu
            if (Ctx() != null) { foreach (var y in Seq(WaitNpcDone())) yield return y; foreach (var y in Seq(ToTop())) yield return y; }
            string notes = TakeNotes();
            rec = CurNpcRec() ?? rec;
            int bust2 = IntOf(rec, "Busted"), peek1 = EvCount(key, "CaughtPeeking"), op1 = IntOf(rec, "Opinion");
            bool rowsUp = Ctx() != null && Rows().Exists(r => r.Kind == 6);
            Report.Add(ran && bust2 == bust1 + 1 ? R.PASS : R.FAIL, "a caught stare is a bust (Busted +1)", "ran " + ran + ", busted " + bust1 + " -> " + bust2);
            Report.Add(peek1 > peek0 ? R.PASS : R.FAIL, "the bust is stored as a CaughtPeeking event", "events " + peek0 + " -> " + peek1);
            Report.Add(op1 < op0 ? R.PASS : R.FAIL, "the bust lowers the opinion (BustedStaring and the retaliation)", "opinion " + op0 + " -> " + op1);
            Report.Add(rowsUp || DaggerfallUI.UIManager.TopWindow is DaggerfallHUD || notes != null ? R.PASS : R.FAIL, "the bust raises Second chances rows (or the NPC ends the talk)", "kind-6 rows " + rowsUp + ", talk open " + (Ctx() != null) + ", sandbox notes: " + (notes ?? "none") + (rowsUp ? "" : "; " + MomentNow() + " (" + WaitedNote() + ")"));
            Report.Section = "Retaliation, fines, ejection";
            Report.Add(!pe.Arrested && GameManager.Instance.IsPlayerInsideBuilding && GameManager.Instance.PlayerEnterExit.BuildingDiscoveryData.buildingKey == bk ? R.PASS : R.FAIL, "a stare retaliation never arrests, ejects or moves the player during the test (sandbox)", "notes: " + (notes ?? "none") + ", arrested " + pe.Arrested);
            Report.Section = S;
            // the "again" bust after being told "eyes up"
            if (Ctx() != null && !(DaggerfallUI.UIManager.TopWindow is DaggerfallHUD))
            {
                bool eyes = Convert.ToBoolean(Cm.GetOn(rec, "EyesUp"));
                ran = false;
                for (float until = Time.realtimeSinceStartup + 15f; Time.realtimeSinceStartup < until && !ran; ) { if (Ctx() == null) break; ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", false)); if (!ran) yield return null; }
                foreach (var y in Seq(Wait(4f))) yield return y;
                int bust3 = IntOf(CurNpcRec() ?? rec, "Busted");
                if (eyes) Report.Add(bust3 == bust2 + 1 ? R.PASS : R.FAIL, "looking again after \"eyes up\" is an instant bust", "busted " + bust2 + " -> " + bust3 + ", ran " + ran);
                else Report.Add(R.INFO, "\"eyes up\" not set after the bust", "EyesUp false (the NPC's profile took another path); again-bust not checked");
                TakeNotes();
            }
            // retaliation profiles: caught stares at NPCs of other factions; record what each did
            Report.Section = "Retaliation, fines, ejection";
            var kinds = new List<string>(); int fined0 = Cm.TryGet<int>("Events", "Count", 0);
            foreach (int fac in new[] { 0, 41, 40 })
            {
                var r = Make("stare profile NPC faction " + fac, fac, fac % 2, S); if (r == null) continue;
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(r, "profile " + fac))) yield return y;
                if (ctxOpen == null) continue;
                string rk = KeyOf(ctxOpen); int fined = EvCount(rk, "Fined"), ej = EvCount(rk, "Ejected"); int gold = pe.GoldPieces;
                ran = false;
                for (float until = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < until && !ran; ) { if (Ctx() == null) break; ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", true)); if (!ran) yield return null; }
                foreach (var y in Seq(Wait(6f))) yield return y;
                kinds.Add("faction " + fac + ": " + (TakeNotes() ?? "no blocked consequence") + ", fined events +" + (EvCount(rk, "Fined") - fined) + ", gold " + (pe.GoldPieces - gold) + ", last line: " + Report.OneLine(NpcLine(), 60));
                foreach (var y in Seq(CloseAll())) yield return y;
                Npcs.Despawn(r);
            }
            Report.Add(kinds.Count > 0 ? R.PASS : R.FAIL, "caught stares run each NPC's retaliation profile (what happened, sandbox notes)", string.Join(" | ", kinds.ToArray()));
            Report.Add(!pe.Arrested && GameManager.Instance.IsPlayerInsideBuilding ? R.PASS : R.FAIL, "no arrest / ejection got through the sandbox", "arrested " + pe.Arrested + ", inside " + GameManager.Instance.IsPlayerInsideBuilding);
            Report.Section = S;
            foreach (var y in Seq(OpenCtx(kid, "stare child"))) yield return y;
            if (ctxOpen == null) yield break;
            bool kidRan = Convert.ToBoolean(Cm.Call("CMTest", "Stare", true));
            Report.Add(!kidRan ? R.PASS : R.FAIL, "no stare check with a child", "Stare returned " + kidRan);
        }

        // ================= Recognition greeting lines =================
        IEnumerator RecognitionScenario()
        {
            if (!NeedApi(2, "recognition lines (PickedKeys)")) yield break;
            const string S = "Recognition greetings";
            try { if (!Convert.ToBoolean(Cm.Get("Recognition", "Enabled"))) { Report.Add(R.SKIP, "recognition", "Immersive > Recognition is off"); yield break; } } catch { }
            var got = new List<string>(); var bad = new List<string>(); int laterOpens = 0, laterHits = 0;
            for (int n = 0; n < 3; n++)
            {
                var t = Make("recognition NPC " + (n + 1), n == 1 ? 0 : 510, n % 2, S); if (t == null) yield break;
                yield return null; yield return null;
                for (int k = 0; k < 4; k++)
                {
                    ClearPicked();
                    foreach (var y in Seq(OpenCtx(t, "recognition " + (n + 1) + "/" + (k + 1)))) yield return y;
                    if (ctxOpen == null) yield break;
                    foreach (var y in Seq(Wait(0.6f))) yield return y;
                    var rc = PickedWith("Recognize:");
                    if (k == 0 && rc.Count > 0) bad.Add("NPC " + (n + 1) + " first meeting greeted as known: " + string.Join(",", rc.ToArray()));
                    if (k > 0) { laterOpens++; if (rc.Count > 0) { laterHits++; got.Add("NPC " + (n + 1) + " talk " + (k + 1) + ": " + rc[0]); } }
                    foreach (var y in Seq(CloseAll())) yield return y;
                }
                Npcs.Despawn(t);
            }
            Report.Add(bad.Count == 0 ? R.PASS : R.FAIL, "a first meeting is never a recognition greeting", bad.Count == 0 ? "3 NPCs, none" : string.Join("; ", bad.ToArray()));
            Report.Add(laterHits > 0 ? R.PASS : R.FAIL, "met-again NPCs greet as known (some of " + laterOpens + " later talks, [Sum:RecognitionChance])", laterHits + " recognition greeting(s): " + string.Join("; ", got.ToArray()));
        }

        // ================= Second chances acts: rows for a moment, bribe, intimidate, moving on, tone lock =================
        static readonly Regex GoldRx = new Regex(@"(\d+)\s*gold", RegexOptions.IgnoreCase);
        IEnumerator SecondChanceActsScenario()
        {
            if (!NeedApi(2, "Second chances acts (CMTest.Moment)")) yield break;
            const string S = "Second chances";
            var b = Make("bribe NPC (Merchants)", 510, 0, S); if (b == null) yield break;
            var i = Make("threat NPC (no faction)", 0, 1, S); if (i == null) yield break;
            var mv = Make("moving-on NPC (Merchants)", 510, 1, S); if (mv == null) yield break;
            yield return null; yield return null;
            var pe = GameManager.Instance.PlayerEntity;
            if (pe.GoldPieces < 3000) pe.GoldPieces = 3000;   // restored with the snapshot
            // ---- Refused moment: which rows, in which order ----
            foreach (var y in Seq(OpenCtx(b, "bribe NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 0);
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            Cm.Call("CMTest", "Moment", "Refused");
            foreach (var y in Seq(WaitNpcDone())) yield return y;   // 0.8.3: rows show once the NPC has finished
            foreach (var y in Seq(ToTop())) yield return y;   // 0.8.1 (Builder 2): with categories on the left the moment's rows show only in the main menu
            object ev = Cm.Get("ContextualResponses", "Active") ?? Cm.Get("ContextualResponses", "Pending");
            var rows = Rows(); var k6 = rows.FindAll(r => r.Kind == 6);
            if (ev == null) { Report.Add(R.FAIL, "a Refused moment is active after CMTest.Moment", "ContextualResponses.Active and Pending are null; kind-6 rows " + k6.Count); yield break; }
            bool canAp = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanApologize", ev)), canBr = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanBribe", ev)), canIn = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanIntimidate", ev)), canSm = Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanSmooth", ev));
            int smooth = 0; if (canSm) try { smooth = ((IList)Cm.Call("ConversationModeMain", "SmoothKinds", ev)).Count; } catch { }
            int expRows = 1 + (canAp ? 1 : 0) + (canBr ? 1 : 0) + (canIn ? 1 : 0) + smooth;   // Why, Apology, Bribe, Intimidate, one per smooth way
            Report.Add(k6.Count == expRows ? R.PASS : R.FAIL, "a brush-off moment offers exactly the rows Web allows (Why" + (canAp ? ", Apologize" : "") + (canBr ? ", Bribe" : "") + (canIn ? ", Intimidate" : "") + (smooth > 0 ? ", " + smooth + " smooth talk" : "") + ")", k6.Count + " kind-6 rows: " + string.Join(" | ", k6.ConvertAll(r => r.Text).ToArray()) + (k6.Count == expRows ? "" : "; " + MomentNow() + " (" + WaitedNote() + ")"));
            Report.Add(!canAp ? R.PASS : R.FAIL, "no apology without a cause the player knows ([Group:PlayerCause])", "CanApologize " + canAp + " for a test moment with no player act");
            // ---- Bribe: lead -> ask -> amounts -> the middle sum ----
            if (!canBr) Report.Add(R.WARN, "bribe", "Web [Group:CanBribe] says no bribe for this NPC/moment: bribe not tested here");
            else if (k6.Count == 0) Report.Add(R.FAIL, "bribe", "no response rows to press (see the row check above)");
            else
            {
                int bi = rows.IndexOf(k6[Math.Min(k6.Count - 1, 1 + (canAp ? 1 : 0))]);
                string key = KeyOf(Ctx());
                pressing = true; Cm.Call("CMTest", "Press", bi); pressing = false;
                foreach (var y in Seq(Wait(0.4f))) yield return y;
                bool locked = !Convert.ToBoolean(Cm.Call("CMTest", "SetTone", 2));
                Report.Add(locked ? R.PASS : R.FAIL, "the tone is locked inside a Second chances step", "SetTone returned " + !locked);
                Cm.Call("CMTest", "SetTone", 1);
                var step = Rows();
                pressing = true; Cm.Call("CMTest", "Press", 0); pressing = false;   // "...would ... be enough?" -> the amounts
                foreach (var y in Seq(Wait(0.4f))) yield return y;
                var amounts = Rows().FindAll(r => r.Kind == 6 && GoldRx.IsMatch(r.Text ?? ""));
                if (amounts.Count == 0) Report.Add(R.FAIL, "bribe amounts step", "no rows with a gold amount after the bribe ask; step rows: " + Report.OneLine(Sig(step), 160) + " || now: " + Report.OneLine(Sig(Rows()), 160));
                else
                {
                    var mid = amounts[amounts.Count / 2];
                    int amount = int.Parse(GoldRx.Match(mid.Text).Groups[1].Value);
                    int ix = Rows().FindIndex(r => r.Text == mid.Text);
                    int g0 = pe.GoldPieces, paid0 = EvCount(key, "BribePaid"), op0 = IntOf(RecOf(Ctx()), "Opinion");
                    foreach (var y in Seq(PressForAnswer(ix))) yield return y;
                    foreach (var y in Seq(Wait(1.5f))) yield return y;
                    int g1 = pe.GoldPieces, paid1 = EvCount(key, "BribePaid"), op1 = IntOf(CurNpcRec() ?? RecOf(ctxOpen), "Opinion");
                    bool taken = g0 - g1 == amount, kept = g1 == g0;
                    Report.Add(taken || kept ? R.PASS : R.FAIL, "a bribe of " + amount + " gold takes exactly that sum or nothing", "gold " + g0 + " -> " + g1 + "; NPC: " + Report.OneLine(lastAnswer, 100));
                    Report.Add((taken && paid1 == paid0 + 1) || (kept && paid1 == paid0) ? R.PASS : R.FAIL, "a BribePaid event only when the money was taken", "taken " + taken + ", BribePaid " + paid0 + " -> " + paid1);
                    Report.Add(R.INFO, "bribe opinion change", op0 + " -> " + op1 + " (" + (taken ? "BribeTaken" : "refused/offended") + ")");
                }
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            // ---- Intimidate: every threat is a Threatened event, won or lost ----
            foreach (var y in Seq(OpenCtx(i, "threat NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 0);
            Cm.Call("CMTest", "Moment", "Refused");
            foreach (var y in Seq(WaitNpcDone())) yield return y;   // 0.8.3: rows show once the NPC has finished
            foreach (var y in Seq(ToTop())) yield return y;   // 0.8.1 (Builder 2): with categories on the left the moment's rows show only in the main menu
            ev = Cm.Get("ContextualResponses", "Active") ?? Cm.Get("ContextualResponses", "Pending");
            bool ap2 = ev != null && Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanApologize", ev)), br2 = ev != null && Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanBribe", ev)), in2 = ev != null && Convert.ToBoolean(Cm.Call("ConversationModeMain", "CanIntimidate", ev));
            if (!in2) Report.Add(R.WARN, "intimidate", "Web [Group:CanIntimidate] says no threat for this NPC/moment: intimidate not tested here");
            else
            {
                string key = KeyOf(Ctx());
                int th0 = EvCount(key, "Threatened");
                var k6b = Rows().FindAll(x => x.Kind == 6); var allb = Rows();
                int ii = k6b.Count > 0 ? allb.FindIndex(x => x.Text == k6b[Math.Min(k6b.Count - 1, 1 + (ap2 ? 1 : 0) + (br2 ? 1 : 0))].Text) : -1;
                if (ii < 0) Report.Add(R.FAIL, "a threat is stored as a Threatened event (won or lost)", "no Intimidate row to press: " + Report.OneLine(Sig(allb), 200));
                else { pressing = true; Cm.Call("CMTest", "Press", ii); pressing = false; }
                string said = null;
                for (int d = 0; d < 4 && said == null && ii >= 0; d++)
                {
                    foreach (var y in Seq(Wait(0.4f))) yield return y;
                    var r = Rows(); int pick = r.FindIndex(x => x.Kind == 6 && !x.Grey);
                    if (pick < 0) break;
                    bool opens = r[pick].Opens;
                    if (opens) { pressing = true; Cm.Call("CMTest", "Press", pick); pressing = false; continue; }
                    foreach (var y in Seq(PressForAnswer(pick))) yield return y;
                    said = lastAnswer ?? "";
                }
                foreach (var y in Seq(Wait(1.5f))) yield return y;
                int th1 = EvCount(key, "Threatened");
                if (ii >= 0) Report.Add(th1 == th0 + 1 ? R.PASS : R.FAIL, "a threat is stored as a Threatened event (won or lost)", "Threatened " + th0 + " -> " + th1 + "; NPC: " + Report.OneLine(said, 100));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            // ---- moving on: any other choice lets the moment pass, no opinion change ----
            foreach (var y in Seq(OpenCtx(mv, "moving-on NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 5);
            Cm.Call("CMTest", "Moment", "Refused");
            foreach (var y in Seq(WaitNpcDone())) yield return y;   // 0.8.3: rows show once the NPC has finished
            foreach (var y in Seq(ToTop())) yield return y;   // 0.8.1 (Builder 2): with categories on the left the moment's rows show only in the main menu
            int opm0 = IntOf(RecOf(Ctx()), "Opinion");
            var rr = Rows(); int other = rr.FindIndex(x => x.Kind == 7 && x.Opens && !x.Grey);
            if (other < 0) Report.Add(R.FAIL, "moving on from a moment", "no normal menu row beside the response rows: " + Report.OneLine(Sig(rr), 200));
            else
            {
                pressing = true; Cm.Call("CMTest", "Press", other); pressing = false;
                foreach (var y in Seq(Wait(0.4f))) yield return y;
                foreach (var y in Seq(ToTop())) yield return y;
                bool gone = !Rows().Exists(x => x.Kind == 6);
                int opm1 = IntOf(RecOf(Ctx()), "Opinion");
                Report.Add(gone && opm1 == opm0 ? R.PASS : R.FAIL, "picking anything else lets the moment pass with no opinion change", "response rows gone " + gone + ", opinion " + opm0 + " -> " + opm1);
            }
            // ---- a Deflect moment offers the retry row ----
            Cm.Call("CMTest", "Moment", "Deflect");
            foreach (var y in Seq(WaitNpcDone())) yield return y;   // 0.8.3: rows show once the NPC has finished
            foreach (var y in Seq(ToTop())) yield return y;
            var dr = Rows().FindAll(x => x.Kind == 6);
            Report.Add(dr.Count > 0 ? R.PASS : R.FAIL, "a Deflect moment offers response rows", dr.Count + ": " + string.Join(" | ", dr.ConvertAll(x => x.Text).ToArray()));
        }
    }
}
