// CM Auto Test 0.7.0: live scenarios part 4, closing the coverage gaps of the 0.6.0 audit (coordinator 2026-12-20 07:29):
// race prejudice line oracle (seeded rolls recomputed, every kind that rolls), demands (pay / haggle / call out / refuse /
// ignore), the silent treatment and the walk-out timer, other mods' NPC menus (a real list-picker absorbed into the talk),
// tone feedback readouts, glance checks (CMTest.PanelLines, ApiVersion 4 = CM 0.77.10), typed speech pacing and race voice
// barks, Dynamic Portraits moods, slow frames over the whole run, and the systems that must stay silent (vampire lines,
// Liar/Reliable/Charmer/Coward tags, GiftGiven/Helped events). Every CM symbol used here was looked up with Graphify on
// the 0.77.10 sources first (queries listed in the thread report).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Questing;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace CMAutoTest
{
    public partial class Runner
    {
        // ================= shared helpers =================
        static readonly string[] BankRace = { "Breton", "Redguard", "Nord", "DarkElf", "HighElf", "WoodElf", "Khajiit", "Imperial", "Orc" };
        static readonly string[] PrejLevels = { "Warm", "Mild", "Cool", "Hostile" };

        // The NPC's name bank (Archetypes.RaceKey reads AboutTalk.RaceFromNameBank(nameBank) live from the StaticNPC).
        static void SetBank(TestNpc t, int bank)
        {
            var f = typeof(StaticNPC).GetField("npcData", BindingFlags.Instance | BindingFlags.NonPublic);
            object d = f.GetValue(t.Npc);
            var nb = d.GetType().GetField("nameBank");
            nb.SetValue(d, Enum.ToObject(nb.FieldType, bank));
            f.SetValue(t.Npc, d);
        }

        // SocialActs.Roll(c, salt) = Seeded(key, day*4096 + n, hash(salt)), n = how often that salt rolled for the NPC today.
        static int SaltHash(string salt) { uint sh = 2166136261; unchecked { foreach (char ch in salt) { sh ^= ch; sh *= 16777619; } } return (int)(sh & 0x7fffffff); }
        static int RollN(string key, string salt)
        {
            var d = Cm.Get("SocialActs", "rollCount") as IDictionary;
            int day = Convert.ToInt32(Cm.Get("SocialActs", "rollDay"));
            if (d == null || day != Today()) return 0;
            object v = d[key + "|" + salt];
            return v == null ? 0 : Convert.ToInt32(v);
        }
        static float RollNext(string key, string salt) { int n = RollN(key, salt); return Seeded(key, Today() * 4096 + (n & 4095), SaltHash(salt)); }
        static float Seeded(string a, int b, int c) { return Convert.ToSingle(Cm.Call("SocialActs", "Seeded", a, b, c)); }

        static object EvNow() { return Cm.Get("ContextualResponses", "Active") ?? Cm.Get("ContextualResponses", "Pending"); }
        static object KindVal(string k) { return Enum.Parse(Cm.T("ContextualResponses+Kind"), k); }
        static bool WebIs(string name, object ctx, object ev) { return Convert.ToBoolean(Cm.Call("Web", "Is", name, ctx, ev, null)); }
        static bool Contains(object coll, string s) { try { return coll != null && Convert.ToBoolean(Cm.CallOn(coll, "Contains", s)); } catch { return false; } }

        // Every line section picked during the run (ClearPicked stashes them here first).
        static readonly HashSet<string> allPicks = new HashSet<string>();
        static readonly List<string> vampirePicks = new List<string>();
        static void StashPicks()
        {
            foreach (var p in Picked())
            {
                allPicks.Add(p);
                if (p.IndexOf("Vampire", StringComparison.OrdinalIgnoreCase) >= 0 && vampirePicks.Count < 12) vampirePicks.Add("[" + Report.Step + "] " + p);
            }
        }

        // ================= slow frames over the whole run =================
        bool trackFrames;
        readonly List<KeyValuePair<float, string>> slow = new List<KeyValuePair<float, string>>();
        int framesSeen;
        void TrackFrame()
        {
            if (!trackFrames) return;
            framesSeen++;
            float dt = Time.unscaledDeltaTime;
            if (dt < 0.25f || slow.Count >= 400) return;
            string tag = Report.Step != null && Report.Step.IndexOf("utdoor", StringComparison.Ordinal) >= 0 ? "(outdoor transition) "
                : Report.Section == "Save round trip" || Report.Section == "Per-save memory isolation" ? "(test-made: save export/import) " : "";
            slow.Add(new KeyValuePair<float, string>(dt, tag + (Report.Step ?? "?") + (DaggerfallUI.UIManager.TopWindow != null ? " / top " + DaggerfallUI.UIManager.TopWindow.GetType().Name : "")));
        }

        void SlowFrameReport()
        {
            trackFrames = false;
            Report.Section = "Slow frames";
            var hard = slow.FindAll(k => k.Key >= 1f && !k.Value.StartsWith("("));
            var soft = slow.FindAll(k => k.Key < 1f && !k.Value.StartsWith("("));
            var trans = slow.FindAll(k => k.Value.StartsWith("("));
            Func<List<KeyValuePair<float, string>>, string> list = l =>
            {
                var c = new List<KeyValuePair<float, string>>(l); c.Sort((a, b) => b.Key.CompareTo(a.Key));
                var s = new List<string>(); for (int i = 0; i < c.Count && i < 10; i++) s.Add((c[i].Key * 1000f).ToString("0") + " ms at " + c[i].Value);
                return string.Join(" | ", s.ToArray());
            };
            Report.Add(hard.Count == 0 ? R.PASS : R.FAIL, "no frame over 1 s while CM ran in this run (" + framesSeen + " frames watched; DFU's outdoor loading and the test's own save export/import excluded)", hard.Count == 0 ? "none" : hard.Count + " frame(s): " + list(hard));
            Report.Add(soft.Count == 0 ? R.PASS : R.WARN, "frames between 250 ms and 1 s (hitches the player would feel)", soft.Count == 0 ? "none" : soft.Count + " frame(s), worst: " + list(soft));
            if (trans.Count > 0) Report.Add(R.INFO, "long frames caused by DFU loading or by the test itself (not counted)", list(trans));
        }

        // ================= always-silent systems: must never fire in this CM build =================
        void AlwaysSilentReport()
        {
            Report.Section = "Always-silent systems";
            StashPicks();
            Report.Add(vampirePicks.Count == 0 ? R.PASS : R.FAIL, "no vampire line was ever said (nothing in CM sets VampireClue, so the Vampire variant step must stay silent)", vampirePicks.Count == 0 ? allPicks.Count + " distinct line sections picked during the run, none with Vampire" : string.Join("; ", vampirePicks.ToArray()));
            var tags = new List<string>(); var bad = new List<string>();
            try
            {
                var names = Cm.Get("PlayerTags", "Names") as string[];
                foreach (string n in new[] { "Liar", "Reliable", "Charmer", "Coward" })
                {
                    int ix = Array.IndexOf(names, n);
                    float v = Convert.ToSingle(Cm.Call("PlayerTags", "True", ix));
                    tags.Add(n + " " + v.ToString("0.##"));
                    if (Math.Abs(v) > 0.0001f) bad.Add(n);
                }
                Report.Add(bad.Count == 0 ? R.PASS : R.FAIL, "Liar / Reliable / Charmer / Coward stay at 0 (no act feeds them yet)", string.Join(", ", tags.ToArray()));
            }
            catch (Exception e) { Report.Add(R.FAIL, "player tag totals readable", e.Message); }
            try
            {
                var live = Cm.Get("Events", "Live") as IList;
                int gift = 0, help = 0, total = live != null ? live.Count : -1;
                if (live != null) foreach (var r in live) { string k = Convert.ToString(Cm.GetOn(r, "K")); if (k == "GiftGiven") gift++; else if (k == "Helped") help++; }
                Report.Add(total >= 0 && gift == 0 && help == 0 ? R.PASS : R.FAIL, "no GiftGiven / Helped event exists (reserved kinds, no act maps to them yet)", total < 0 ? "Events.Live unreadable" : total + " events stored, GiftGiven " + gift + ", Helped " + help);
            }
            catch (Exception e) { Report.Add(R.FAIL, "event list readable", e.Message); }
        }

        // ================= race prejudice: every line that rolls, against the seeded roll recomputed by the test =================
        static bool PrejBase(string kind, string npc, string target, int lv)
        {
            var d = Cm.Get("Prejudice", "lines") as IDictionary; if (d == null) return false;
            string L = PrejLevels[Mathf.Clamp(lv, 0, 3)], root = "Prejudice:" + kind + ":";
            var bases = new List<string> { root + npc + ":" + target + ":" + L, root + npc + ":Any:" + L };
            if (npc != target) { bases.Add(root + "Any:" + target + ":" + L); bases.Add(root + "Any:Any:" + L); }
            foreach (string b in bases) { var l = d[b] as IList; if (l != null && l.Count > 0) return true; }
            return false;
        }
        int PrejLevel(object ctx, int tone) { return Convert.ToInt32(Cm.Call("Prejudice", "Level", ctx, tone)); }
        float PrejChance(object ctx, string kind, int tone, string npc, string player, int lv) { return WebSum("PrejudiceChance", ctx, V("SameRace", npc == player ? 1 : 0, "LevelN", lv), tone, kind); }

        IEnumerator PrejudiceOracleScenario()
        {
            const string S = "Race prejudice";
            if (!NeedApi(2, "race prejudice line oracle (PickedKeys)")) yield break;
            try { if (!Convert.ToBoolean(Cm.Get("Prejudice", "Enabled"))) { Report.Add(R.SKIP, "race prejudice lines", "Immersive > RacePrejudice is off"); yield break; } } catch { }
            string player = Convert.ToString(Cm.Call("Prejudice", "PlayerRace"));
            var p = Make("prejudice NPC", 0, 1, S); if (p == null) yield break;
            SetBank(p, player == "Breton" ? 2 : 0);
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(p, "prejudice NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 40);
            object ctx = ctxOpen; string key = KeyOf(ctx);
            // the level of this NPC toward the player's race, for every race it could be
            var table = new List<string>(); var bad = new List<string>(); int best = -1, bestLv = -1;
            for (int b = 0; b < BankRace.Length; b++)
            {
                SetBank(p, b);
                string nr = Convert.ToString(Cm.Call("Prejudice", "NpcRace", ctx));
                if (nr != BankRace[b]) bad.Add("name bank " + b + " read as " + nr);
                int lv = PrejLevel(ctx, -1);
                table.Add(nr + " " + PrejLevels[lv] + " (greet " + (PrejChance(ctx, "Greet", -1, nr, player, lv) * 100f).ToString("0") + "%)");
                if (nr != player && lv > bestLv) { bestLv = lv; best = b; }
            }
            Report.Add(bad.Count == 0 ? R.PASS : R.FAIL, "the NPC's race is read from its name bank for prejudice", bad.Count == 0 ? BankRace.Length + " races read correctly" : string.Join("; ", bad.ToArray()));
            Report.Add(R.INFO, "this NPC's attitude to a " + player + " player by NPC race ([First:PrejudiceLevel], greet chance)", string.Join(", ", table.ToArray()));
            if (best < 0) { Report.Add(R.FAIL, "a race other than the player's", "none"); yield break; }
            SetBank(p, best);
            string npc = BankRace[best];
            Report.Step = "Race prejudice / " + npc + " NPC, " + player + " player";
            // Opinion question: Prejudice.Maybe(c, "Opinion", tone) rolls SocialActs.Roll(c, "prej:Opinion")
            Cm.Call("CMTest", "SetTone", 1); yield return null;
            int lvO = PrejLevel(ctx, 1); float chO = PrejChance(ctx, "Opinion", 1, npc, player, lvO);
            int n0 = RollN(key, "prej:Opinion"); float rO = RollNext(key, "prej:Opinion");
            ClearPicked();
            foreach (var y in Seq(PressKey("about|4"))) yield return y;
            int n1 = RollN(key, "prej:Opinion"); var pO = PickedWith("Prejudice:Opinion:");
            if (!keyFound) Report.Add(R.FAIL, "Ask > what do you think of my race", "row about|4 not found; rows: " + Report.OneLine(lastRowsSeen, 200));
            else if (n1 != n0 + 1) Report.Add(R.WARN, "opinion-of-your-race answer: prejudice roll", "the roll did not run (question deflected or guarded); answer: " + Report.OneLine(lastAnswer, 120));
            else
            {
                bool exp = rO < chO, hasBase = PrejBase("Opinion", npc, player, lvO), got = pO.Count > 0;
                bool ok = exp ? (got || !hasBase) : !got;
                Report.Add(ok ? R.PASS : R.FAIL, "the opinion-of-your-race answer is a prejudice line exactly when the seeded roll passes ([Sum:PrejudiceChance] Opinion)", "level " + PrejLevels[lvO] + ", roll " + rO.ToString("0.000") + " vs chance " + chO.ToString("0.000") + " -> " + (exp ? "line expected" : "no line expected") + (exp && !hasBase ? " (no base section for this level, a variant may or may not apply)" : "") + "; picked: " + (got ? string.Join(",", pO.ToArray()) : "none") + "; answer: " + Report.OneLine(lastAnswer, 100));
            }
            // Idle remarks: IdleTalk -> Prejudice.Maybe(c, "Idle") rolls "prej:Idle" (unless a town/region line took the stage)
            var idleRes = new List<string>(); int idleChecked = 0, idleBad = 0;
            for (int k = 0; k < 3; k++)
            {
                int lvI = PrejLevel(ctx, -1); float chI = PrejChance(ctx, "Idle", -1, npc, player, lvI);
                int ni = RollN(key, "prej:Idle"); float rI = RollNext(key, "prej:Idle");
                ClearPicked();
                bool ran = false;
                for (float u = Time.realtimeSinceStartup + 8f; Time.realtimeSinceStartup < u && !ran; ) { ran = Convert.ToBoolean(Cm.Call("CMTest", "IdleNow")); if (!ran) yield return null; }
                foreach (var y in Seq(Until(() => Picked().Count > 0, 5f))) yield return y;
                foreach (var y in Seq(Wait(0.5f))) yield return y;
                int ni2 = RollN(key, "prej:Idle"); var pI = PickedWith("Prejudice:Idle:");
                if (ni2 != ni + 1) { idleRes.Add("stage " + (k + 1) + ": no prejudice roll (" + string.Join(",", Picked().ToArray()) + ")"); continue; }
                idleChecked++;
                bool exp = rI < chI, hasBase = PrejBase("Idle", npc, player, lvI), got = pI.Count > 0;
                if (!(exp ? (got || !hasBase) : !got)) idleBad++;
                idleRes.Add("stage " + (k + 1) + ": roll " + rI.ToString("0.000") + " vs " + chI.ToString("0.000") + " -> " + (got ? pI[0] : "no prejudice line"));
            }
            if (idleChecked == 0) Report.Add(R.WARN, "idle prejudice remarks", "no idle stage rolled for prejudice: " + string.Join("; ", idleRes.ToArray()));
            else Report.Add(idleBad == 0 ? R.PASS : R.FAIL, "idle remarks about the player's race follow the seeded roll ([Sum:PrejudiceChance] Idle), " + idleChecked + " stage(s)", string.Join("; ", idleRes.ToArray()));
            foreach (var y in Seq(CloseAll())) yield return y;
            // Greeting: Prejudice.Maybe(tm, "Greet") rolls Seeded(key, today, 4411): one roll per NPC and day. Six days.
            var gRes = new List<string>(); int gChecked = 0, gBad = 0, gLines = 0;
            for (int d = 0; d < 6 && abortWhy == null; d++)
            {
                Days(d);
                ClearPicked();
                foreach (var y in Seq(OpenCtx(p, "prejudice NPC day +" + d))) yield return y;
                if (ctxOpen == null) break;
                foreach (var y in Seq(Wait(0.5f))) yield return y;
                bool refused = false, forced = false;
                try { refused = Convert.ToBoolean(Cm.Get("ConversationModeMain", "Refused")); forced = Convert.ToBoolean(Cm.Get("Prejudice", "ForcedBrush")); } catch { }
                var pg = PickedWith("Prejudice:Greet:"); var pb = PickedWith("Prejudice:Brush:");
                if (refused)
                {
                    gRes.Add("day +" + d + ": refused" + (forced ? " for the player's race (ForcedBrush)" : "") + ", brush " + (pb.Count > 0 ? pb[0] : "no prejudice brush line"));
                    if (forced && pb.Count == 0 && PrejBase("Brush", npc, player, PrejLevel(ctxOpen, -1))) { gBad++; gRes.Add("  ^ a race refusal must say a Brush line"); }
                }
                else
                {
                    gChecked++;
                    int lvG = PrejLevel(ctxOpen, -1); float chG = PrejChance(ctxOpen, "Greet", -1, npc, player, lvG);
                    float rG = Seeded(key, Today(), 4411);
                    bool exp = rG < chG, hasBase = PrejBase("Greet", npc, player, lvG), got = pg.Count > 0;
                    if (got) gLines++;
                    bool ok = exp ? (got || !hasBase) : !got;
                    if (!ok) gBad++;
                    gRes.Add("day +" + d + ": roll " + rG.ToString("0.000") + " vs " + chG.ToString("0.000") + " -> " + (got ? pg[0] : "no prejudice greeting") + (ok ? "" : " WRONG"));
                }
                foreach (var y in Seq(CloseAll())) yield return y;
            }
            Days(0);
            Report.Add(gChecked > 0 && gBad == 0 ? R.PASS : R.FAIL, "greetings open with a race remark exactly when the per-day seeded roll passes, " + gChecked + " greeting(s), " + gLines + " with a remark", string.Join("; ", gRes.ToArray()));
            Npcs.Despawn(p);
            // Same race: kinship lines only, never an outsider (Any:<race>) sneer
            int own = Array.IndexOf(BankRace, player);
            if (own < 0) Report.Add(R.INFO, "same-race NPC", "the player's race (" + player + ") has no name bank: not checked");
            else
            {
                var sr = Make("same-race NPC", 0, 0, S); if (sr == null) yield break;
                SetBank(sr, own);
                yield return null; yield return null;
                ClearPicked();
                foreach (var y in Seq(OpenCtx(sr, "same-race NPC"))) yield return y;
                if (ctxOpen != null)
                {
                    SetOpinion(ctxOpen, 40);
                    foreach (var y in Seq(PressKey("about|4"))) yield return y;
                    for (int k = 0; k < 3; k++) { bool ran = false; for (float u = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < u && !ran; ) { ran = Convert.ToBoolean(Cm.Call("CMTest", "IdleNow")); if (!ran) yield return null; } foreach (var y in Seq(Wait(1.5f))) yield return y; }
                    var all = PickedWith("Prejudice:");
                    var outsider = all.FindAll(x => x.Split(':').Length > 2 && x.Split(':')[2] == "Any");
                    Report.Add(outsider.Count == 0 ? R.PASS : R.FAIL, "a " + player + " NPC never uses outsider (Any:<race>) lines on a " + player + " player", (all.Count == 0 ? "no prejudice line said" : string.Join(", ", all.ToArray())));
                }
                foreach (var y in Seq(CloseAll())) yield return y;
                Npcs.Despawn(sr);
            }
            // Children: never a prejudice line
            var kid = Make("prejudice child", 514, 1, S); if (kid == null) yield break;
            SetBank(kid, best);
            yield return null; yield return null;
            ClearPicked();
            foreach (var y in Seq(OpenCtx(kid, "prejudice child"))) yield return y;
            if (ctxOpen != null)
            {
                foreach (var y in Seq(PressKey("about|4"))) yield return y;
                for (int k = 0; k < 2; k++) { bool ran = false; for (float u = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < u && !ran; ) { ran = Convert.ToBoolean(Cm.Call("CMTest", "IdleNow")); if (!ran) yield return null; } foreach (var y in Seq(Wait(1.5f))) yield return y; }
                var kp = PickedWith("Prejudice:");
                Report.Add(kp.Count == 0 ? R.PASS : R.FAIL, "a child never says a prejudice line (greeting, opinion answer, idle)", kp.Count == 0 ? "none" : string.Join(", ", kp.ToArray()));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(kid);
        }

        // ================= demands: a fee the player answers (pay, haggle, call out, refuse, ignore) =================
        object OpenDemandFor(string key)
        {
            object d = Cm.Get("Retaliation", "OpenDemand");
            if (d == null || Convert.ToBoolean(Cm.GetOn(d, "Done"))) return null;
            return Convert.ToString(Cm.GetOn(d, "Key")) == key ? d : null;
        }

        IEnumerator DemandsScenario()
        {
            const string S = "Demands (pay, haggle, call out, refuse, ignore)";
            if (!NeedApi(3, "demands")) yield break;
            try { if (!Convert.ToBoolean(Cm.Get("Retaliation", "DemandEnabled"))) { Report.Add(R.SKIP, "demands", "Retaliation.DemandEnabled is off"); yield break; } } catch { }
            var pe = GameManager.Instance.PlayerEntity;
            if (pe.GoldPieces < 3000) pe.GoldPieces = 3000;   // restored with the snapshot
            // 1. the real path: caught stares at a Red Lantern worker (RetaliationTable [Faction:1300] Actions = Fee, Hit)
            var r0 = Make("demand NPC (real stare)", 1300, 1, S); if (r0 == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(r0, "demand NPC (real stare)"))) yield return y;
            if (ctxOpen != null)
            {
                string k0 = KeyOf(ctxOpen); var tried = new List<string>(); bool got = false;
                for (int s = 0; s < 4 && !got; s++)
                {
                    if (Ctx() == null) break;
                    bool ran = false;
                    for (float u = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < u && !ran; ) { if (Ctx() == null) break; ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", true)); if (!ran) yield return null; }
                    foreach (var y in Seq(Wait(5f))) yield return y;
                    got = OpenDemandFor(k0) != null;
                    tried.Add("bust " + (s + 1) + ": " + (got ? "demand" : (TakeNotes() ?? "no fee")));
                }
                if (got) Report.Add(R.PASS, "a caught stare at a Red Lantern worker can end in a demanded fee (the real retaliation path)", string.Join("; ", tried.ToArray()));
                else Report.Add(R.WARN, "a caught stare at a Red Lantern worker can end in a demanded fee (the real retaliation path)", "the seeded retaliation roll chose no fee in " + tried.Count + " busts (" + string.Join("; ", tried.ToArray()) + "); the answers below use Retaliation.Do(\"Fee\") + the Penalty moment, the same calls a fee retaliation makes");
                foreach (var y in Seq(CloseAll())) yield return y;
            }
            Npcs.Despawn(r0);
            // 2. one demand per answer, raised the way EyesUpHere.Retaliate does it
            foreach (string mode in new[] { "Pay", "Haggle", "CallOut", "Refuse", "Ignore" })
            {
                if (abortWhy != null) yield break;
                Report.Step = "Demands / " + mode;
                var t = Make("demand NPC (" + mode + ")", 1300, 1, S); if (t == null) yield break;
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(t, "demand NPC " + mode))) yield return y;
                if (ctxOpen == null) { Npcs.Despawn(t); continue; }
                SetOpinion(ctxOpen, 0);
                object ctx = ctxOpen, rec = RecOf(ctx); string key = KeyOf(ctx);
                int gold0 = pe.GoldPieces, fined0 = EvCount(key, "Fined");
                string acted = null;
                try
                {
                    object read = Cm.Call("Retaliation", "Assess", ctx);
                    acted = Convert.ToString(Cm.Call("Retaliation", "Do", ctx, read, "Fee"));
                    Cm.Call("ContextualResponses", "Raise", ctx, KindVal("Penalty"), acted, true, false, null);
                }
                catch (Exception e) { Report.Add(R.FAIL, mode + ": raise a fee", e.GetType().Name + " " + e.Message); }
                foreach (var y in Seq(WaitNpcDone())) yield return y;   // 0.8.3 (run 4): the demand row shows once the NPC has finished
                foreach (var y in Seq(ToTop())) yield return y;   // 0.8.1 (Builder 2): with categories on the left the demand row shows only in the main menu
                object d = OpenDemandFor(key);
                if (d == null) { Report.Add(R.FAIL, mode + ": the fee is an open demand", "Retaliation.Do returned " + (acted ?? "null") + ", no open demand for this NPC"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); continue; }
                int amount = IntOf(d, "Amount"); bool fine = Convert.ToBoolean(Cm.GetOn(d, "Fine"));
                object vars = Cm.Call("ConversationModeMain", "DemandVars", d);
                if (mode == "Pay")
                {
                    Report.Add(pe.GoldPieces == gold0 ? R.PASS : R.FAIL, "a fee is demanded, not taken (" + amount + " gold)", "gold " + gold0 + " -> " + pe.GoldPieces);
                    Report.Add(EvCount(key, "Fined") > fined0 ? R.PASS : R.FAIL, "the fee is stored as a Fined event", "Fined " + fined0 + " -> " + EvCount(key, "Fined"));
                }
                if (mode == "Ignore")
                {
                    int expI = ChangeAmount(ctx, "DemandIgnored", vars as Dictionary<string, float>);
                    int opI0 = IntOf(rec, "Opinion");
                    TakeNotes();
                    foreach (var y in Seq(CloseAll())) yield return y;
                    foreach (var y in Seq(Wait(0.5f))) yield return y;
                    bool done = Convert.ToBoolean(Cm.GetOn(d, "Done"));
                    int opI1 = IntOf(rec, "Opinion"); string src = "talk record";
                    if (HasHook("Record")) { var sv = Cm.Call("CMTest", "Record", key) as Dictionary<string, string>; string o; if (sv != null && sv.TryGetValue("Opinion", out o)) { opI1 = int.Parse(o); src = "saved record (CMTest.Record, talk closed)"; } }
                    Report.Add(done && pe.GoldPieces == gold0 && opI1 <= opI0 + expI ? R.PASS : R.FAIL, "a demand left unanswered when the talk ends counts as ignored (DemandIgnored, demand closed, no gold taken)", "closed " + done + ", gold " + gold0 + " -> " + pe.GoldPieces + ", opinion " + opI0 + " -> " + opI1 + " from the " + src + " (DemandIgnored " + expI + "); sandbox notes: " + (TakeNotes() ?? "none"));
                    Npcs.Despawn(t);
                    continue;
                }
                var rows = Rows();
                int lead = rows.FindIndex(x => x.Kind == 6 && x.Opens && (x.Text ?? "").Contains(amount.ToString()));
                if (lead < 0) { Report.Add(R.FAIL, mode + ": the \"About that " + amount + " gold...\" row", "no kind-6 row with the amount: " + Report.OneLine(Sig(rows), 200) + "; " + MomentNow() + " (" + WaitedNote() + ")"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); continue; }
                if (mode == "Pay") Report.Add(R.PASS, "the demand shows as a Second chances row that names the sum", rows[lead].Text);
                pressing = true; Cm.Call("CMTest", "Press", lead); pressing = false;
                foreach (var y in Seq(Wait(0.4f))) yield return y;
                object ev = EvNow();
                int half = ev != null ? Convert.ToInt32(Cm.Call("ConversationModeMain", "HalfOf", d, ev)) : amount / 2;
                bool canPay = pe.GoldPieces >= amount, canH = ev != null && pe.GoldPieces >= half && WebIs("CanHaggle", ctx, ev);
                bool canC = ev != null && !fine && WebIs("CanCallOut", ctx, ev);
                bool left = true; try { left = Convert.ToBoolean(Cm.Get("ConversationLayout", "CategoriesLeft")); } catch { }
                var all = Rows(); var k6 = all.FindAll(x => x.Kind == 6);
                int expRows = (canPay ? 1 : 0) + (canH ? 1 : 0) + (canC ? 1 : 0) + 1 + (left ? 0 : 1);
                Report.Add(k6.Count == expRows ? R.PASS : R.FAIL, mode + ": the demand step offers " + (canPay ? "Pay, " : "") + (canH ? "Haggle (" + half + "), " : "") + (canC ? "Call out, " : "") + "Refuse" + (left ? "" : ", Back") + " as Web allows", k6.Count + " rows: " + string.Join(" | ", k6.ConvertAll(x => x.Text).ToArray()));
                int pos = mode == "Pay" ? (canPay ? 0 : -1) : mode == "Haggle" ? (canH ? (canPay ? 1 : 0) : -1) : mode == "CallOut" ? (canC ? (canPay ? 1 : 0) + (canH ? 1 : 0) : -1) : (canPay ? 1 : 0) + (canH ? 1 : 0) + (canC ? 1 : 0);
                if (pos < 0 || pos >= k6.Count) { Report.Add(R.INFO, mode + " row", "not offered for this NPC/demand (Web said no), nothing to press"); foreach (var y in Seq(CloseAll())) yield return y; Npcs.Despawn(t); continue; }
                int ix = all.FindIndex(x => x.Text == k6[pos].Text && x.Kind == 6);
                int op0 = IntOf(rec, "Opinion"), g0 = pe.GoldPieces;
                var dv = vars as Dictionary<string, float>;
                int expPaid = ChangeAmount(ctx, "DemandPaid", dv), expHag = ChangeAmount(ctx, "DemandHaggled", dv), expCall = ChangeAmount(ctx, "DemandCalledOut", dv), expRef = ChangeAmount(ctx, "DemandRefused", dv);
                string predicted = mode == "Refuse" ? WebFirst("DemandRefuse", ctx, "Grudge", ToneNow(), "Refuse", dv) : null;
                ClearPicked(); TakeNotes();
                foreach (var y in Seq(PressForAnswer(ix))) yield return y;
                foreach (var y in Seq(Wait(1.5f))) yield return y;
                string notes = TakeNotes();
                bool closed = Convert.ToBoolean(Cm.GetOn(d, "Done"));
                int op1 = IntOf(rec, "Opinion"), g1 = pe.GoldPieces;
                string said = "NPC: " + Report.OneLine(lastAnswer, 100) + "; picked: " + string.Join(",", PickedWith("Demand:").ToArray()) + "; notes: " + (notes ?? "none");
                object tried = ev != null ? Cm.GetOn(ev, "Tried") : null;
                switch (mode)
                {
                    case "Pay":
                        Report.Add(g0 - g1 == amount && closed && op1 - op0 == expPaid ? R.PASS : R.FAIL, "paying takes exactly the sum, closes the demand and costs/earns DemandPaid", "gold " + g0 + " -> " + g1 + " (sum " + amount + "), closed " + closed + ", opinion " + op0 + " -> " + op1 + " (DemandPaid " + expPaid + "); " + said);
                        object fee = Cm.Call("Retaliation", "FeeToday", ctx);
                        Report.Add(fee != null && IntOf(fee, "Amount") == amount ? R.PASS : R.FAIL, "a paid fee is remembered for today (Retaliation.FeeToday, the Intimidate refund row reads it)", fee != null ? "amount " + IntOf(fee, "Amount") : "none");
                        break;
                    case "Haggle":
                        bool acc = g0 - g1 == half && closed && op1 - op0 == expHag, rej = g1 == g0 && (Contains(tried, "Demand:Haggle") || Ctx() == null);
                        Report.Add(acc || rej ? R.PASS : R.FAIL, "haggling either pays exactly " + half + " gold and closes the demand, or keeps the gold and greys the row", (acc ? "accepted" : rej ? "refused" : "neither") + ": gold " + g0 + " -> " + g1 + ", closed " + closed + ", opinion " + op0 + " -> " + op1 + " (DemandHaggled " + expHag + "); " + said);
                        break;
                    case "CallOut":
                        bool win = closed && g1 == g0 && op1 - op0 == expCall, lose = !closed && g1 == g0 && Contains(tried, "Demand:CallOut") || (Ctx() == null && g1 == g0);
                        Report.Add(win || lose ? R.PASS : R.FAIL, "calling out the fee either drops it (no gold, DemandCalledOut) or fails and greys the row", (win ? "won" : lose ? "lost" : "neither") + ": gold " + g0 + " -> " + g1 + ", closed " + closed + ", opinion " + op0 + " -> " + op1 + " (DemandCalledOut " + expCall + "); " + said);
                        break;
                    case "Refuse":
                        Report.Add(closed && g1 == g0 && op1 < op0 ? R.PASS : R.FAIL, "refusing closes the demand, keeps the gold and lowers the opinion (DemandRefused)", "closed " + closed + ", gold " + g0 + " -> " + g1 + ", opinion " + op0 + " -> " + op1 + " (DemandRefused " + expRef + ")");
                        bool outcomeSeen = PickedWith("Demand:Refused:" + predicted).Count > 0 || (predicted == "Guards" && (notes ?? "").Contains("Arrest")) || (predicted == "Hit" && notes != null) || predicted == "Grudge" || predicted == "Warning";
                        Report.Add(outcomeSeen ? R.PASS : R.WARN, "the refusal outcome is the one Web [First:DemandRefuse] picks (" + predicted + ")", said);
                        Report.Add(!pe.Arrested && GameManager.Instance.IsPlayerInsideBuilding ? R.PASS : R.FAIL, "a refused demand's guards / hit / throw-out are held by the sandbox", "arrested " + pe.Arrested + ", inside " + GameManager.Instance.IsPlayerInsideBuilding);
                        break;
                }
                foreach (var y in Seq(CloseAll())) yield return y;
                Npcs.Despawn(t);
            }
        }

        // ================= silent treatment, dismissal, the walk-out timer, DP mood =================
        static Type DpType()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null; try { t = a.GetType("DynamicPortraits.DynamicPortraitsMain", false); } catch { }
                if (t != null) return t;
            }
            return null;
        }
        static string DpMoodNow(out string err)
        {
            err = null;
            Type t = DpType(); if (t == null) { err = "Dynamic Portraits is not loaded"; return null; }
            var ip = t.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            object dp = ip != null ? ip.GetValue(null, null) : null; if (dp == null) { err = "DP has no instance"; return null; }
            var f = t.GetField("moodOverride", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) { err = "DP field moodOverride not found"; return null; }
            return Convert.ToString(f.GetValue(dp));
        }
        int dpMoodChecks;
        void DpMoodCheck(string when)
        {
            string keep = Report.Section; Report.Section = "Dynamic Portraits moods";
            string err; string m = DpMoodNow(out err);
            bool allow = true; try { Type t = DpType(); if (t != null) allow = Convert.ToBoolean(t.GetField("AllowExternalMood").GetValue(null)); } catch { }
            if (err != null) Report.Add(R.FAIL, "DP mood after " + when, err);
            else if (!allow) Report.Add(R.SKIP, "DP mood after " + when, "DP Mood > AllowExternal is off");
            else { dpMoodChecks++; Report.Add(m == "_Ang" ? R.PASS : R.FAIL, "CM turns the DP portrait angry on " + when + " (DpMood.Mood(\"Ang\") -> DP moodOverride _Ang)", "DP moodOverride = '" + m + "'"); }
            Report.Section = keep;
        }

        IEnumerator SilentWalkOutScenario()
        {
            const string S = "Silent treatment and walk-out";
            if (!NeedApi(3, "silent treatment (CMTest.Stare)")) yield break;
            bool silentOn = Cm.TryGet<bool>("Retaliation", "SilentEnabled", true), dismissOn = Cm.TryGet<bool>("Retaliation", "DismissEnabled", true);
            bool silentSeen = false, dismissSeen = false; var log = new List<string>();
            bool forceable = HasHook("ForceRoll") && HasHook("ClearForced");
            Report.Add(R.INFO, "how the outcomes are reached", forceable ? "CMTest.ForceRoll pins [Sum:ActChance] and [Sum:SilentChance] (1.01 for the silence, 0 for the dismissal); strike thresholds, Assess and the act itself are real" : "no ForceRoll hook in this CM build: real seeded rolls only");
            for (int n = 0; n < 8 && !(silentSeen && dismissSeen) && abortWhy == null; n++)
            {
                var t = Make("silent / walk-out NPC " + (n + 1), n % 3 == 2 ? 510 : 0, n % 2, S); if (t == null) yield break;
                yield return null; yield return null;
                foreach (var y in Seq(OpenCtx(t, "silent/walk-out " + (n + 1)))) yield return y;
                if (ctxOpen == null) { Npcs.Despawn(t); continue; }
                SetOpinion(ctxOpen, 0);
                object ctx = ctxOpen, rec = RecOf(ctx);
                // CM 0.77.12 (CMTest API 5): pin the two Web rolls so the run reaches both outcomes instead of hoping the
                // seeded rolls fall right. Silence first (ActChance + SilentChance always pass), then the dismissal (both 0:
                // the NPC stays calm and the strike count alone ends the talk). The strike thresholds stay real.
                if (forceable)
                {
                    Cm.Call("CMTest", "ClearForced");
                    Cm.Call("CMTest", "ForceRoll", "ActChance", silentSeen ? 0f : 1.01f);
                    Cm.Call("CMTest", "ForceRoll", "SilentChance", silentSeen ? 0f : 1.01f);
                }
                for (int s = 0; s < 10 && abortWhy == null; s++)
                {
                    if (Ctx() == null) break;
                    bool ran = false;
                    for (float u = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < u && !ran; ) { if (Ctx() == null) break; ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", true)); if (!ran) yield return null; }
                    foreach (var y in Seq(Wait(5f))) yield return y;
                    string notes = TakeNotes() ?? "";
                    bool silent = Ctx() != null && Convert.ToBoolean(Cm.GetOn(Ctx(), "Silent"));
                    bool walked = Convert.ToBoolean(Cm.GetOn(rec, "WalkedOut")) || notes.Contains("WalkOut");
                    log.Add("NPC " + (n + 1) + " bust " + (s + 1) + ": " + (silent ? "silent" : walked ? "dismissed" : "other") + (notes.Length > 0 ? " [" + notes + "]" : ""));
                    if (silent && !silentSeen)
                    {
                        silentSeen = true;
                        var k6 = Rows().FindAll(x => x.Kind == 6);
                        Report.Add(k6.Count > 0 ? R.PASS : R.FAIL, "the silent treatment raises a Second chances moment (apologize to end it)", k6.Count + " rows: " + string.Join(" | ", k6.ConvertAll(x => x.Text).ToArray()));
                        DpMoodCheck("the silent treatment");
                        topicPath = null; foreach (var y in Seq(ToTop())) yield return y;
                        foreach (var y in Seq(FindTopic(3, new List<int>()))) yield return y;
                        if (topicPath == null) Report.Add(R.FAIL, "a silent NPC answers \"...\"", "no vanilla topic row to ask");
                        else
                        {
                            var ans = new List<string>(); var prob = new List<string>();
                            foreach (var y in Seq(AskTopic(ans, prob))) yield return y;
                            string a = ans.Count > 0 ? (ans[0] ?? "") : "";
                            Report.Add(a.Trim().TrimEnd('.').Length == 0 || a.Trim().EndsWith("...") && a.Trim().Length <= 6 ? R.PASS : R.FAIL, "a silent NPC answers every question with \"...\" until the talk ends", "asked '" + topicText + "': " + Report.OneLine(a, 100) + (prob.Count > 0 ? " (" + prob[0] + ")" : ""));
                        }
                        foreach (var y in Seq(CloseAll())) yield return y;
                        foreach (var y in Seq(OpenCtx(t, "silent NPC again"))) yield return y;
                        if (ctxOpen != null) Report.Add(!Convert.ToBoolean(Cm.GetOn(ctxOpen, "Silent")) ? R.PASS : R.FAIL, "the silent treatment lasts for that conversation only", "new talk: Silent " + Cm.GetOn(ctxOpen, "Silent"));
                        break;
                    }
                    if (walked && !dismissSeen)
                    {
                        dismissSeen = true;
                        Report.Add(notes.Contains("WalkOut") ? R.PASS : R.FAIL, "a dismissal schedules the walk-out (sandbox-held: WalkOut note)", "notes: " + notes + ", Dismissed " + IntOf(rec, "Dismissed"));
                        DpMoodCheck("a dismissal");
                        // the walk-out timer itself (ConversationModeMain.ScheduleWalkOut(2.4 s)): the sandbox held the call, so the test
                        // makes the same call with the sandbox paused for that one statement (never thrown out), and times it.
                        object ev = EvNow();
                        bool holds = ev != null && Convert.ToString(Cm.GetOn(ev, "K")) == "Dismiss";
                        Cm.Set("CMTest", "Sandbox", false);
                        try { Cm.CallOn(Cm.Main, "ScheduleWalkOut", 2.4f, false); } finally { Cm.Set("CMTest", "Sandbox", true); }
                        float t0 = Time.realtimeSinceStartup;
                        var win = DaggerfallUI.UIManager.TopWindow as DaggerfallTalkWindow;
                        foreach (var y in Seq(Until(() => !(DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow), 4f))) yield return y;
                        float early = Time.realtimeSinceStartup - t0;
                        bool stillOpen = !untilOk;
                        Report.Add(!holds || stillOpen ? R.PASS : R.FAIL, "while the dismissal moment waits for an answer, the talk is held open past the 2.4 s walk-out", holds ? (stillOpen ? "open after 4 s" : "closed after " + early.ToString("0.0") + " s") : "no Dismiss moment (rows: " + Report.OneLine(Sig(Rows()), 120) + ")");
                        if (stillOpen)
                        {
                            var rr = Rows(); int letGo = rr.FindLastIndex(x => x.Kind == 6 && !x.Grey);
                            float t1 = Time.realtimeSinceStartup;
                            if (letGo >= 0) { pressing = true; Cm.Call("CMTest", "Press", letGo); pressing = false; }
                            foreach (var y in Seq(Until(() => !(DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow), 30f))) yield return y;
                            float took = Time.realtimeSinceStartup - t1;
                            Report.Add(untilOk && took < 15f ? R.PASS : R.FAIL, "after \"" + (letGo >= 0 ? rr[letGo].Text : "?") + "\" the NPC walks out once its line is done", untilOk ? "talk closed " + took.ToString("0.0") + " s after the press (" + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s after the walk-out was scheduled)" : "still open after 30 s");
                        }
                        Report.Add(!PlayerE().Arrested && GameManager.Instance.IsPlayerInsideBuilding ? R.PASS : R.FAIL, "the walk-out only ends the talk (no throw-out, no arrest)", "inside " + GameManager.Instance.IsPlayerInsideBuilding);
                        break;
                    }
                }
                foreach (var y in Seq(CloseAll())) yield return y;
                Npcs.Despawn(t);
            }
            if (forceable) { try { Cm.Call("CMTest", "ClearForced"); } catch { } }
            if (!silentSeen) Report.Add(silentOn ? R.FAIL : R.SKIP, "the silent treatment happened in this run", silentOn ? "NOT REACHED: silence never happened in " + log.Count + " busts (" + string.Join("; ", log.ToArray()) + ")" : "Immersive > SilentTreatment is off");
            if (!dismissSeen) Report.Add(dismissOn ? R.FAIL : R.SKIP, "a dismissal happened in this run", dismissOn ? "NOT REACHED in " + log.Count + " busts" : "Immersive > Dismiss is off");
            Report.Add(R.INFO, "busts made", string.Join("; ", log.ToArray()));
        }
        static DaggerfallWorkshop.Game.Entity.PlayerEntity PlayerE() { return GameManager.Instance.PlayerEntity; }

        // ================= other mods' NPC menus (NpcMenus.cs): a mod's list menu absorbed into the talk =================
        int menuPickedIndex = -1;
        bool absorbRestore;   // NPC menu absorbing was switched on for the check: Scenario() puts it back if the check stopped early
        IEnumerator OtherModMenuScenario()
        {
            const string S = "Other mods' NPC menus";
            if (!NeedApi(1, "other mods' NPC menus")) yield break;
            bool absorb = false; try { absorb = Convert.ToBoolean(Cm.GetOn(Cm.Main, "absorbNpcMenus")); } catch { }
            // General > AbsorbNpcMenus is off by default: switched on in memory for this check only, put back after
            if (!absorb) { try { Cm.SetOn(Cm.Main, "absorbNpcMenus", true); absorbRestore = true; Report.Add(R.INFO, "General > AbsorbNpcMenus", "off in your settings: turned on in memory for this check, set back afterwards"); } catch (Exception e) { Report.Add(R.FAIL, "turn on NPC menu absorbing", e.Message); yield break; } }
            var t = Make("menu NPC", 0, 0, S); if (t == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(CloseAll())) yield return y;
            // the NPC the player clicked (NpcMenus reads the activation ray, then QuestMachine.LastNPCClicked within 4.5 m)
            var qm = QuestMachine.Instance; object oldClicked = null; FieldInfo lf = null; PropertyInfo lp = null;
            try
            {
                lp = typeof(QuestMachine).GetProperty("LastNPCClicked", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                lf = typeof(QuestMachine).GetField("lastNPCClicked", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                oldClicked = lp != null ? lp.GetValue(qm, null) : null;
                if (lp != null && lp.CanWrite) lp.SetValue(qm, t.Npc, null); else if (lf != null) lf.SetValue(qm, t.Npc);
            }
            catch { }
            for (int k = 0; k < 6; k++) yield return null;   // gameplay (the HUD) on top: CM notes the time
            menuPickedIndex = -1;
            pressing = true;   // the stray-popup guard must leave this window alone
            var picker = new DaggerfallListPickerWindow(DaggerfallUI.UIManager, DaggerfallUI.UIManager.TopWindow);
            picker.ListBox.AddItem("CMAutoTest choice A");
            picker.ListBox.AddItem("CMAutoTest choice B");
            picker.OnItemPicked += (i, s) => { menuPickedIndex = i; picker.CloseWindow(); };
            DaggerfallUI.UIManager.PushWindow(picker);
            foreach (var y in Seq(Until(() => DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow, 6f))) yield return y;
            bool opened = untilOk;
            var labels = new List<string>();
            IList sv = null; try { sv = Cm.Call("CMTest", "Services") as IList; } catch { }
            if (sv != null) foreach (var o in sv) labels.Add(Convert.ToString(Cm.GetOn(o, "Label")));
            Report.Add(opened && labels.Contains("CMAutoTest choice A") && labels.Contains("CMAutoTest choice B") ? R.PASS : R.FAIL, "a mod's list menu opened on an NPC becomes the conversation, its items listed as rows", "talk opened " + opened + "; rows: " + string.Join(" | ", labels.ToArray()) + "; top now " + (DaggerfallUI.UIManager.TopWindow != null ? DaggerfallUI.UIManager.TopWindow.GetType().Name : "none"));
            int bi = labels.IndexOf("CMAutoTest choice B");
            if (opened && bi >= 0)
            {
                Cm.Call("CMTest", "PressService", bi);
                foreach (var y in Seq(Until(() => menuPickedIndex >= 0, 5f))) yield return y;
                Report.Add(menuPickedIndex == 1 ? R.PASS : R.FAIL, "picking the row runs the mod's own handler with the same item (choice B = index 1)", "handler got index " + menuPickedIndex + ", top now " + (DaggerfallUI.UIManager.TopWindow != null ? DaggerfallUI.UIManager.TopWindow.GetType().Name : "none"));
            }
            // clean up whatever is left
            for (int k = 0; k < 4; k++)
            {
                var top = DaggerfallUI.UIManager.TopWindow;
                if (top == null || top is DaggerfallHUD) break;
                if (top is DaggerfallTalkWindow) CloseTalkWindows(); else { var w = top as DaggerfallPopupWindow; if (w != null) w.CloseWindow(); else DaggerfallUI.UIManager.PopWindow(); }
                yield return null;
            }
            pressing = false;
            if (!absorb) { try { Cm.SetOn(Cm.Main, "absorbNpcMenus", false); } catch { } absorbRestore = false; }
            try { if (lp != null && lp.CanWrite) lp.SetValue(qm, oldClicked, null); else if (lf != null) lf.SetValue(qm, oldClicked); } catch { }
            Npcs.Despawn(t);
            // Advanced Dialogue: its rows sit under the AdvancedDialogue menu category when the mod is loaded
            Report.Section = "Advanced Dialogue";
            Mod ad = null;
            try { foreach (var m in ModManager.Instance.GetAllMods()) if (m != null && m.Title != null && m.Title.IndexOf("Advanced Dialogue", StringComparison.OrdinalIgnoreCase) >= 0) { ad = m; break; } } catch { }
            if (ad == null || !ad.Enabled) { Report.NotCovered.Add("Advanced Dialogue rows: Advanced Dialogue is not loaded in this game, nothing to check."); yield break; }
            var a = Make("AD NPC", 0, 1, "Advanced Dialogue"); if (a == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(a, "AD NPC"))) yield return y;
            if (ctxOpen != null)
            {
                foreach (var y in Seq(ToTop())) yield return y;
                var rows = Rows();
                int adRow = rows.FindIndex(x => x.Kind == 7 && (x.Text ?? "").IndexOf("Advanced", StringComparison.OrdinalIgnoreCase) >= 0);
                Report.Add(adRow >= 0 ? R.PASS : R.FAIL, "with Advanced Dialogue loaded, its rows show under the Advanced Dialogue menu category", adRow >= 0 ? rows[adRow].Text : "no such row: " + Report.OneLine(Sig(rows), 200));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(a);
        }

        // ================= tone feedback: the readout of the vanilla tone roll =================
        IEnumerator ToneFeedbackScenario()
        {
            const string S = "Tone feedback";
            if (!NeedApi(2, "tone feedback (PickedKeys)")) yield break;
            int mode = Cm.TryGet<int>("ToneFeedback", "Mode", 1);
            if (mode == 0) { Report.Add(R.SKIP, "tone feedback", "Immersive > SkillFeedback is Off"); yield break; }
            var t = Make("tone feedback NPC", 510, 0, S); if (t == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(t, "tone feedback NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            SetOpinion(ctxOpen, 10);
            foreach (int tone in new[] { 0, 2 })
            {
                string tn = tone == 0 ? "Polite" : "Blunt";
                Cm.Call("CMTest", "SetTone", tone);
                foreach (var y in Seq(Wait(3.6f))) yield return y;
                topicPath = null; foreach (var y in Seq(ToTop())) yield return y;
                foreach (var y in Seq(FindTopic(3, new List<int>()))) yield return y;
                if (topicPath == null) { Report.Add(R.FAIL, "tone feedback (" + tn + ")", "no vanilla topic row to ask"); break; }
                var ans = new List<string>(); var prob = new List<string>();
                foreach (var y in Seq(AskTopic(ans, prob))) yield return y;
                int pv = -1; try { pv = ((int[])Cm.Get("ToneFeedback", "passed"))[tone]; } catch { }
                foreach (var y in Seq(Wait(3.6f))) yield return y;   // a readout on screen holds Poll for 3 s
                ClearPicked();
                Cm.Call("CMTest", "SetTone", 1);
                foreach (var y in Seq(Wait(0.4f))) yield return y;
                Cm.Call("CMTest", "SetTone", tone);
                foreach (var y in Seq(Wait(0.8f))) yield return y;
                var pk = PickedWith("Tone:");
                if (mode == 2) { Report.Add(pk.Count == 0 ? R.PASS : R.FAIL, "SkillName mode shows the skill readout, no tone line (" + tn + ")", pk.Count == 0 ? "no Tone: line" : string.Join(",", pk.ToArray())); continue; }
                if (pv < 0) { Report.Add(R.WARN, "tone feedback (" + tn + ")", "the " + tn + " roll could not be told (passed[" + tone + "] = " + pv + "); picked " + string.Join(",", pk.ToArray())); continue; }
                string want = "Tone:" + tn + ":" + (pv != 0 ? "Win" : "Lose");
                Report.Add(pk.Exists(x => x.StartsWith(want, StringComparison.Ordinal)) ? R.PASS : R.FAIL, "switching back to " + tn + " shows the readout for the roll that happened (" + want + ")", "roll " + (pv != 0 ? "passed" : "failed") + "; picked: " + (pk.Count > 0 ? string.Join(",", pk.ToArray()) : "none"));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(t);
        }

        // ================= glance checks: the info panel (CMTest.PanelLines, ApiVersion 4) =================
        static string PlainGlance(string s)
        {
            s = (s ?? "").Trim();
            int c = s.IndexOf(':');
            if (c > 0 && c < 16) s = s.Substring(c + 1).Trim();
            foreach (string art in new[] { "a ", "an ", "the " }) if (s.StartsWith(art, StringComparison.OrdinalIgnoreCase)) { s = s.Substring(art.Length); break; }
            s = s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
            return s.Length > 40 ? s.Substring(0, 39) + "." : s;
        }
        static List<string> Panel() { var l = new List<string>(); try { var o = Cm.Call("CMTest", "PanelLines") as IList; if (o != null) foreach (var x in o) l.Add(Convert.ToString(x)); } catch { } return l; }

        IEnumerator GlanceScenario()
        {
            const string S = "Glance checks (info panel)";
            if (!NeedApi(4, "glance checks (CMTest.PanelLines)")) yield break;
            try { if (!Convert.ToBoolean(Cm.Get("GlanceChecks", "Enabled"))) { Report.Add(R.SKIP, "glance checks", "Immersive > GlanceChecks is off"); yield break; } } catch { }
            var gmgr = GameManager.Instance.GuildManager;
            // 1. a Mages Guild member inside its own hall: guaranteed when the daily gate passes
            var m = new TestNpc { Label = "glance mage (in its hall)", Group = "Scenario", Synthetic = true, Faction = 40, Gender = 1, BFaction = 40, BType = (int)DFLocation.BuildingTypes.GuildHall };
            Npcs.FakeBuilding(m, snap);
            string err = Npcs.Spawn(m);
            if (err != null) { Report.Add(R.FAIL, "spawn glance mage", err); Npcs.RealBuilding(snap); yield break; }
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(m, "glance mage"))) yield return y;
            if (ctxOpen != null)
            {
                object ctx = ctxOpen; string key = KeyOf(ctx);
                string kind = Convert.ToString(Cm.Call("GlanceChecks", "Kind", ctx));
                bool hall = Convert.ToBoolean(Cm.Call("GlanceChecks", "InOwnHall", ctx));
                bool member = Convert.ToBoolean(Cm.Call("GlanceChecks", "PlayerIn", FactionFile.GuildGroups.MagesGuild));
                bool gate = Convert.ToBoolean(Cm.Call("GlanceChecks", "Gate", ctx, false));
                string look = Fact(key, "Glance:Look");
                var panel = Panel();
                if (kind != "Mage" || !hall) Report.Add(R.FAIL, "the test mage reads as a Mages Guild member in its own hall", "GlanceKind " + kind + ", in own hall " + hall);
                else
                {
                    bool exp = member || gate;
                    Report.Add((look != null) == exp ? R.PASS : R.FAIL, "a mage in its own hall is recognised exactly when the daily gate passes ([Sum:GateChance]" + (member ? ", the player is a member: always" : "") + ")", "gate " + gate + ", glance '" + (look ?? "none") + "'");
                    if (look != null) Report.Add(panel.Contains(PlainGlance(look)) ? R.PASS : R.FAIL, "the glance shows in the info panel as a plain value (no \"Looks like:\" label)", "panel: " + string.Join(" | ", panel.ToArray()));
                    Report.Add(!panel.Exists(x => x.StartsWith("Looks like", StringComparison.OrdinalIgnoreCase) || x.StartsWith("Seems", StringComparison.OrdinalIgnoreCase)) ? R.PASS : R.FAIL, "no label lines (Looks like / Seems) in the panel", string.Join(" | ", panel.ToArray()));
                }
                // a told guild replaces the glance guess
                SetOpinion(ctx, 60);
                foreach (var y in Seq(PressKey("about|2"))) yield return y;
                string told = Fact(key, "Guild"); var panel2 = Panel();
                if (string.IsNullOrEmpty(told) || told == "no one in particular") Report.Add(R.INFO, "a told guild replaces the glance line", "the NPC did not name a guild (answer: " + Report.OneLine(lastAnswer, 100) + ")");
                else Report.Add(panel2.Contains(told.Length > 40 ? told.Substring(0, 39) + "." : told) && (look == null || PlainGlance(look) == told || !panel2.Contains(PlainGlance(look))) ? R.PASS : R.FAIL, "once the NPC names its guild, that answer replaces the glance guess in the panel", "told '" + told + "', glance '" + (look ?? "none") + "'; panel: " + string.Join(" | ", panel2.ToArray()));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(m); Npcs.RealBuilding(snap);
            // 2. a Thieves Guild member: never named to a non-member
            var th = Make("glance thief (Thieves Guild)", 42, 0, S); if (th == null) yield break;
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(th, "glance thief"))) yield return y;
            if (ctxOpen != null)
            {
                bool tgMember = false; try { var g = gmgr.GetGuild(42); tgMember = g != null && g.IsMember(); } catch { }
                string look = Fact(KeyOf(ctxOpen), "Glance:Look");
                if (tgMember) Report.Add(look != null ? R.PASS : R.FAIL, "a Thieves Guild member recognises one of their own", "glance '" + (look ?? "none") + "'");
                else Report.Add(look == null ? R.PASS : R.FAIL, "the Thieves Guild is never named to a non-member (no glance line)", "glance '" + (look ?? "none") + "', panel: " + string.Join(" | ", Panel().ToArray()));
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(th);
        }

        // ================= typed speech pacing + race voice barks =================
        IEnumerator VoiceTypingScenario()
        {
            const string S = "Voice barks and typed speech";
            if (!NeedApi(1, "typed speech")) yield break;
            bool typingOn = Cm.TryGet<bool>("TypedLabel", "TypingOn", true); int vmode = Cm.TryGet<int>("VoiceClick", "Mode", 2);
            float speed = Cm.TryGet<float>("TypedLabel", "Speed", 1f);
            var t = Make("voice NPC (Khajiit)", 0, 1, S); if (t == null) yield break;
            SetBank(t, 6);
            yield return null; yield return null;
            SetBank(t, 6);   // 0.8.1: again after the spawn frames (a flat replacer may set the bank of a new billboard NPC)
            foreach (var y in Seq(OpenCtx(t, "voice NPC"))) yield return y;
            if (ctxOpen == null) yield break;
            {
                string rs = Convert.ToString(Cm.GetOn(ctxOpen, "RaceShown"));
                if (rs != "Khajiit")
                {
                    // the copied flat's replacer race won over the test's name bank: the bark check is about CM's race -> clip
                    // mapping, so give the live context the Khajiit race and forget the cached clip pick
                    Report.Add(R.INFO, "voice NPC race (test setup)", "the spawned flat came up as '" + rs + "' (flat replacer); set RaceShown Khajiit on the live context");
                    Cm.SetOn(ctxOpen, "RaceShown", "Khajiit");
                    try { Cm.Call("RaceBarks", "ResetPicks"); } catch { }
                }
            }
            SetOpinion(ctxOpen, 30);
            string key = KeyOf(ctxOpen);
            if (!typingOn) Report.Add(R.SKIP, "typed speech pacing", "Text > TypedSpeech is off");
            else
            {
                object sub = Cm.Get("ConversationLayout", "Subtitle");
                FieldInfo ft = sub != null ? sub.GetType().GetField("times", BindingFlags.Instance | BindingFlags.NonPublic) : null;
                object runTimes = null; float runStart = -1f, runExpected = 0f, runEnd = -1f; int lastRev = -1, revDrops = 0, runLen = 0, finalRev = 0; string runText = null;
                bool before = true; object oldTimes = ft != null ? ft.GetValue(sub) : null;
                IEnumerator pk = PressKey("about|1");
                float hard = Time.realtimeSinceStartup + 25f;
                bool pressDone = false;
                while (Time.realtimeSinceStartup < hard)
                {
                    if (!pressDone) { if (!pk.MoveNext()) pressDone = true; }
                    if (sub != null && ft != null)
                    {
                        object tm = ft.GetValue(sub);
                        bool typing = Convert.ToBoolean(Cm.GetOn(sub, "Typing"));
                        if (tm != null && tm != oldTimes && runTimes == null && typing) { runTimes = tm; runStart = Time.unscaledTime; var arr = (float[])tm; runExpected = arr[arr.Length - 1]; runLen = arr.Length; runText = Convert.ToString(Cm.GetOn(sub, "Text")); before = false; }
                        if (runTimes != null && runEnd < 0f)
                        {
                            if (tm != runTimes) runEnd = Time.unscaledTime;   // replaced by the next line
                            else
                            {
                                int rev = Convert.ToInt32(Cm.GetOn(sub, "RevealedNow"));
                                if (rev < lastRev) revDrops++;
                                lastRev = rev;
                                if (!typing) { runEnd = Time.unscaledTime; finalRev = rev; }
                            }
                        }
                    }
                    if (pressDone && (runEnd > 0f || (before && Time.realtimeSinceStartup > hard - 20f))) break;
                    yield return null;
                }
                if (runTimes == null) Report.Add(R.FAIL, "the NPC's answer is typed out", "no typing run seen after asking (subtitle " + (sub != null) + ", times field " + (ft != null) + ")");
                else
                {
                    float took = runEnd - runStart;
                    Report.Add(revDrops == 0 && finalRev == runLen ? R.PASS : R.FAIL, "letters appear one after another until the whole line shows", runLen + " glyphs, revealed at the end " + finalRev + ", backward steps " + revDrops + "; line: " + Report.OneLine(runText, 80));
                    Report.Add(runEnd > 0f && took >= runExpected * 0.85f - 0.1f && took <= runExpected * 1.3f + 0.6f ? R.PASS : R.FAIL, "typing takes the time the NPC's voice schedule says (Text > TypingSpeed " + speed + ")", "schedule " + runExpected.ToString("0.00") + " s, measured " + (runEnd > 0f ? took.ToString("0.00") + " s" : "did not finish"));
                }
                try
                {
                    Func<string, float> cps = k => Convert.ToSingle(Cm.GetOn(Cm.Call("SpeechVoice", "FromSeed", Cm.Call("SpeechVoice", "Hash", k)), "Cps"));
                    float a1 = cps(key), a2 = cps(key), b1 = cps(key + "x");
                    Report.Add(a1 == a2 ? R.PASS : R.FAIL, "an NPC's speaking pace is fixed by its key (same voice every time)", "Cps " + a1.ToString("0.0") + " / " + a2.ToString("0.0") + " (another NPC: " + b1.ToString("0.0") + ")");
                }
                catch (Exception e) { Report.Add(R.FAIL, "speech voice readable", e.Message); }
            }
            // race voice barks: RaceBarks.PickFor caches one clip per NPC ("<key>|<pool size>")
            if (vmode != 2) Report.Add(R.SKIP, "race voice barks", "Text > Voice is not Race specific (mode " + vmode + ")");
            else
            {
                Func<string> clip = () =>
                {
                    var fp = Cm.Get("RaceBarks", "fitPick") as IDictionary; if (fp == null) return null;
                    foreach (DictionaryEntry kv in fp) if (Convert.ToString(kv.Key).StartsWith(key + "|", StringComparison.Ordinal)) return Convert.ToString(Cm.GetOn(kv.Value, "Asset"));
                    return null;
                };
                int pool = -1; try { var pl = Cm.Call("RaceBarks", "For", Ctx() ?? ctxOpen) as IList; pool = pl != null ? pl.Count : 0; } catch { }
                string c1 = clip();
                if (pool <= 0) Report.Add(R.FAIL, "a Khajiit NPC speaks with Khajiit bark clips", "no bark pool for this NPC (RaceBarks.For = " + pool + "): no clips bundled for its race/gender, or voice barks did not load");
                else if (c1 == null) Report.Add(R.FAIL, "a Khajiit NPC speaks with Khajiit bark clips", "pool of " + pool + " clips, but no clip was picked while the answer was typed (sound off? VoiceClick)");
                else
                {
                    Report.Add(c1.IndexOf("Khajiit", StringComparison.OrdinalIgnoreCase) >= 0 || c1.IndexOf("Ohmes", StringComparison.OrdinalIgnoreCase) >= 0 ? R.PASS : R.FAIL, "a Khajiit NPC speaks with a clip of its race group", c1 + " (pool " + pool + ")");
                    foreach (var y in Seq(CloseAll())) yield return y;
                    foreach (var y in Seq(OpenCtx(t, "voice NPC again"))) yield return y;
                    if (ctxOpen != null)
                    {
                        foreach (var y in Seq(PressKey("about|3"))) yield return y;
                        foreach (var y in Seq(Wait(3f))) yield return y;
                        string c2 = clip();
                        Report.Add(c2 == c1 ? R.PASS : R.FAIL, "one NPC keeps one voice clip across talks (one clip = one voice)", c1 + " -> " + (c2 ?? "none"));
                    }
                }
            }
            foreach (var y in Seq(CloseAll())) yield return y;
            Npcs.Despawn(t);
        }

        // ================= lewd-faction notice lines (need a Lower portrait's cloth tags) =================
        IEnumerator LewdNoticeScenario()
        {
            const string S = "Lewd-faction notices";
            if (!NeedApi(3, "lewd-faction notices (CMTest.Stare)")) yield break;
            // CM 0.77.12 (CMTest.Npcs): a real Red Lantern / lewd-faction NPC in this scene may carry an NPCFR Lower portrait
            // with cloth tags; use it first. Real NPCs are never despawned. Otherwise a synthetic one (no Lower portrait).
            TestNpc t = null; bool real = false; var realTried = new List<string>();
            if (HasHook("Npcs"))
            {
                var views = Cm.Call("CMTest", "Npcs") as System.Collections.IList;
                if (views != null) foreach (object v in views)
                {
                    string chain = "," + Convert.ToString(Cm.GetOn(v, "Chain")) + ",";
                    if (Convert.ToBoolean(Cm.GetOn(v, "Child")) || !(chain.Contains(",1300,") || chain.Contains(",512,"))) continue;
                    var sn = Cm.GetOn(v, "Npc") as StaticNPC;
                    if (sn == null || !sn.gameObject.activeInHierarchy || sn.GetComponent<QuestResourceBehaviour>()) continue;
                    realTried.Add(sn.DisplayName);
                    t = new TestNpc { Label = sn.DisplayName + " [scene NPC, lewd faction]", Group = "Room", Npc = sn, Faction = sn.Data.factionID, Synthetic = false };
                    real = true; break;
                }
            }
            Report.Add(R.INFO, "NPC used", real ? "real scene NPC " + t.Label + " (found with CMTest.Npcs)" : HasHook("Npcs") ? "no lewd-faction NPC in this scene (CMTest.Npcs), synthetic one" : "no Npcs hook, synthetic one");
            if (t == null) { t = Make("lewd notice NPC (Red Lantern)", 1300, 1, S); if (t == null) yield break; }
            yield return null; yield return null;
            foreach (var y in Seq(OpenCtx(t, "lewd notice NPC"))) yield return y;
            if (ctxOpen == null) { if (!real) Npcs.Despawn(t); yield break; }
            SetOpinion(ctxOpen, 40);
            List<string> tags = null; try { tags = Cm.CallOn(Cm.Main, "LowerTagVariants") as List<string>; } catch { }
            var cloth = tags != null ? tags.FindAll(x => x.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase)) : new List<string>();
            ClearPicked();
            bool ran = false;
            for (float u = Time.realtimeSinceStartup + 10f; Time.realtimeSinceStartup < u && !ran; ) { ran = Convert.ToBoolean(Cm.Call("CMTest", "Stare", false)); if (!ran) yield return null; }
            foreach (var y in Seq(Wait(2.5f))) yield return y;
            var notice = PickedWith("Notice:"); var lewd = notice.FindAll(x => x.StartsWith("Notice:RedLantern", StringComparison.Ordinal));
            if (cloth.Count == 0)
            {
                Report.Add(R.INFO, "first tolerated look at a Red Lantern worker", "picked: " + (notice.Count > 0 ? string.Join(",", notice.ToArray()) : "none") + "; Lower tags: " + (tags != null ? string.Join(",", tags.ToArray()) : "none"));
                if (Cm.ApiVersion < 6) Report.NotCovered.Add("Lewd-faction notice lines (Notice:RedLantern:<cloth>): EyesUpHere.NoticeLine needs the cloth tags of the NPC's Lower portrait (PortraitFocus.LowerTagVariants); " + (real ? "the scene's lewd-faction NPC " + t.Label + " has none" : "no lewd-faction NPC in this scene and the synthetic one uses a vanilla flat") + ". Needs a CMTest hook to set Lower tags (requested from Builder 2, 2026-12-20).");
            }
            else Report.Add(ran && lewd.Count > 0 ? R.PASS : R.FAIL, "a Red Lantern worker speaks up on the first noticed look (Notice:RedLantern:<cloth>)", (real ? "real NPC; " : "") + "cloth tags " + string.Join(",", cloth.ToArray()) + "; picked: " + (notice.Count > 0 ? string.Join(",", notice.ToArray()) : "none"));
            foreach (var y in Seq(CloseAll())) yield return y;
            if (!real) Npcs.Despawn(t);
        }
    }
}
