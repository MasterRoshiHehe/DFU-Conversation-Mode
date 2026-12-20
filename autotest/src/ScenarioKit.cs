// CM Auto Test 0.5.0: shared tools for the live framework scenarios (Scenarios*.cs).
// Every CM framework gets a live scenario in a report section named after the system (Systems below). The coverage
// table at the top of the report is built from those sections: a system with no PASS/FAIL/WARN line gets a FAIL
// "NOT COVERED" line, so nothing can sit untested without showing as a failure.
// Also here: the quiet-world hold (no random enemies, quest machine paused) and the popup guard (stray message boxes
// from quests / encounters / other mods are logged and closed so the run never waits for a click).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Questing;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        // ---------------- The system list (one report section each) ----------------
        public static readonly string[][] SystemList = {
            new[] { "Event stream", "live punch on a merchant (CMTest.Punch) + act pipeline per act kind; kind/severity/day/building/town/tone stored, per-NPC cap, child kinds, fade 30 d / severe 90 d by day jump" },
            new[] { "Interact (punch)", "real portrait punch on adults; refused for children" },
            new[] { "Opinion and disposition", "punch/acts move the saved opinion and the live disposition the same way; decay toward 0 after days away" },
            new[] { "Names and titles", "Ask > name in each trust band; stored form = CM's decision, design rules (refuse <= -30, Wary never first name, children first name, Trusting first name), window label, no downgrade, survives reopen" },
            new[] { "Age answers", "Ask > age per NPC; Vague/Refuse/Lie/Tease only, no number, refuse at disposition <= -20, never another look stage's lines" },
            new[] { "Trust bands", "live NPC brought into Wary/Stranger/Neutral/Trusting; tone order Polite > Normal > Blunt; opinion and times met move trust; TimesMet cap" },
            new[] { "Player tags", "punches on a merchant: points per act, bands Noticed/Known/Notorious, news delays (faction 1-2 d, region 7-14 d) by day jump, nudge within cap and by attitude, weekly drift, ledger folded into faction/region copies" },
            new[] { "Ripple and child warning", "news reach (faction network vs townsfolk), arrival after travel, warned child by roll, wary disposition, fade 14 d after the news drops; kindness lift reachability" },
            new[] { "Variant keys and Khajiit", "live contexts: tone, age stage, vampire (clue gated), children route, archetype order; Khajiit NPC race keys + this-one speech; Khajiit player key order + player rows" },
            new[] { "Long-term memory and grudges", "bond at 5 meetings, memories from a live punch + donation with design weights, grudge floor holds after 60 days, forgiveness lifts it, Month absence greeting, mention cooldown 3 d and one per talk" },
            new[] { "Witness reactions", "interior: bystander reacts once, target none, child marked" },
            new[] { "Witness reactions (outdoor)", "outside after the exterior transition: block/neighbour witness ids on the event" },
            new[] { "Area opinion (town gossip)", "gossip down after bad acts, up after donations, street nudge clamp, area line once per talk" },
            new[] { "Area opinion on street NPCs (outdoor)", "outside: a street NPC's disposition includes the gossip nudge within +-5" },
            new[] { "Recognition greetings", "met NPCs: TimesMet/LastDay/PrevDay bookkeeping per talk, recognition band after days away" },
            new[] { "Second chances", "a refusal raises a contextual row; pressing it gets an answer; no contextual rows without a cause" },
            new[] { "Retaliation, fines, ejection", "punch reactions that eject/arrest/hurt are blocked by the sandbox and recorded; ejected flag on the event" },
            new[] { "Services and service comments", "every service pressed in the talk loop; donation at a temple is recorded as a Donated event and saved as a used service" },
            new[] { "Web rules and tone", "Web self-test; tone changes outcomes (trust, act odds) on live contexts", "Web self-test" },
            new[] { "Race prejudice", "Ask > opinion stores a level value; the opinion answer, idle remarks and greetings over 6 days say a prejudice line exactly when CM's seeded roll passes (the test recomputes each roll); race read from the name bank; a same-race NPC never uses outsider lines; children never" },
            new[] { "Save round trip", "CM data exported through its save interface, re-imported and exported again: identical; every system's state (events, tags, memories, warn marks, facts) survives" },
            new[] { "Per-save memory isolation", "new-game reset clears every system, then the snapshot restore brings it all back" },
            new[] { "Infrastructure (talk open)", "Harmony guards (CM, DP), DP mood patch, scene cache, no freeze-watch report during the run" },
            new[] { "Archetypes", "same NPC keeps its archetype across talks, 9 days and a load; archetype spread over every NPC talked to (none over 40% from 40 NPCs)" },
            new[] { "Faction feelings, envy, tastes", "every talk: feelings +-10, envy +-8, ceiling 20-30, unearned = clamp(standing+temper+feelings+envy); taste check ran after answers" },
            new[] { "Menus and sentence path", "main menu categories open non-empty steps, Back returns, tone changes step wording, main menu back after an answer" },
            new[] { "Ask about the NPC", "same question twice = same answer, fact saved; prying past [Sum:PryLimit] costs TooManyQuestions + Deflect; guarded NPC deflects the guild question" },
            new[] { "Ask repeat", "a vanilla topic asked 6 times: counted, stages as [Sum:AskRepeatPatience]/[First:AskRepeatStage], '...' at stage 3, opinion cost per stage" },
            new[] { "Interact (raised fists)", "RaiseFists: reaction, opinion per table, its line, no second reaction within 10 s, never at a child" },
            new[] { "Personal space", "View mode + zoom 3x held: reactions escalate, PersonalSpace event, dismissal walk-out blocked, zoom 1 stops it" },
            new[] { "Idle comments", "real idle timer gives stage 1; IdleNow stages 2 and 3; no 4th" },
            new[] { "Guild join and leave", "a guild hall service NPC's Join/Leave row reaches the step, the sandbox blocks the real membership change" },
            new[] { "Quest offers in the talk", "not pressed", "", "accepting a quest would start a real quest; the quest machine is not part of the test snapshot, so the test cannot put it back", "MANUAL" },
            new[] { "Glance checks (info panel)", "a mage in its own hall is recognised exactly when the daily gate passes, shown as a plain panel value and replaced by the told guild; the Thieves Guild is never named to a non-member (CMTest.PanelLines)" },
            new[] { "Eyes-up and staring", "Stare: tolerated look costs patience, caught = bust + CaughtPeeking + opinion drop + Second chances rows, again-bust, retaliation profiles of 3 factions, never a child" },
            new[] { "Demands (pay, haggle, call out, refuse, ignore)", "a caught stare at a Red Lantern worker ends in a fee (real path); fees raised as a retaliation does: demanded not taken, Fined event, the step offers the rows Web allows, pay takes the exact sum, haggle pays half or greys, call out drops it or greys, refuse closes it with the Web outcome (sandbox-held), ignoring it at the end of the talk counts as ignored" },
            new[] { "Silent treatment and walk-out", "caught stares until an NPC goes silent (\"...\" to every question, that talk only, a Second chances moment) and one dismisses the player: the walk-out waits while the dismissal can be answered, then the NPC walks out once its line is done" },
            new[] { "Dynamic Portraits moods", "the silent treatment and a dismissal turn the DP portrait angry (DP moodOverride _Ang)" },
            new[] { "Dynamic Portraits Lower switch and focus", "DP SetLower(true/false) on a scene NPC with NPCFR Lower art (else a vanilla face): PortraitState DpLower / LowerShown / Lower / Frame / tags; ShowLower fake leaves DP alone; focus spot + anchor reported", "", "needs CM 0.77.13 (CMTest API 6: PortraitState) and Dynamic Portraits loaded" },
            new[] { "Other mods' NPC menus", "a list menu pushed on an NPC the way another mod does it is absorbed: the talk opens with its items as rows, a picked row runs the mod's own handler with the right item" },
            new[] { "Advanced Dialogue", "with Advanced Dialogue loaded, its rows sit under the Advanced Dialogue menu category", "", "Advanced Dialogue is not loaded in the game the test ran in", "MANUAL" },
            new[] { "Tone feedback", "after a polite and a blunt roll, switching back to that tone shows the Win/Lose readout that matches the roll" },
            new[] { "Voice barks and typed speech", "an answer types out letter by letter in the time the NPC's voice schedule says, pace fixed per NPC; a Khajiit NPC barks with a Khajiit clip and keeps that clip across talks" },
            new[] { "Mouth overlay (lip sync)", "MouthState while a scene NPC with a MouthOverlay record answers: mouth shapes change while typing, closed (X) after", "", "needs CM 0.77.13 (CMTest API 6: MouthState)" },
            new[] { "Lewd-faction notices", "faked Lower tags: a Red Lantern worker says Notice:RedLantern:<shown cloth> on the first tolerated look; an ordinary NPC never does", "", "needs CM 0.77.13 (CMTest API 6: SetLowerTags / ShowLower)" },
            new[] { "Lower-portrait (exposed) lines", "faked Lower portrait: unaware NPC -> Upper idle, after a tolerated look -> Idle:Lower, Upper again -> Upper idle, child never", "", "needs CM 0.77.13 (CMTest API 6: ShowLower)" },
            new[] { "Slow frames", "every frame of the run watched: none over 1 s, hitches of 250 ms to 1 s listed with the step they happened in" },
            new[] { "Always-silent systems", "after the whole run: no vampire line was said, Liar/Reliable/Charmer/Coward at 0, no GiftGiven/Helped event" },
            new[] { "Real save/load isolation", "not driven", "", "the test never writes a save (user rule), and loading a save during the run would end the run and throw away unsaved play; isolation is checked through CM's own export/import and the new-game reset (Per-save memory isolation row)", "MANUAL" },
        };

        // Builder 2's handoff (CODEBASE-HANDOFF-for-autotest.md, "System index"): the 29 CM systems and the report sections
        // that test each one. A handoff row is FAIL when any of its sections failed or was not covered.
        public static readonly string[][] HandoffMap = {
            new[] { "1", "Web engine + tone", "Web rules and tone|Tone feedback|Menus and sentence path" },
            new[] { "2", "Archetypes", "Archetypes" },
            new[] { "3", "Disposition / opinion", "Opinion and disposition" },
            new[] { "4", "Faction feelings, guild knowledge, guild envy, tastes", "Faction feelings, envy, tastes|Guild join and leave" },
            new[] { "5", "Menus + sentence path", "Menus and sentence path" },
            new[] { "6", "Ask about the NPC", "Ask about the NPC|Glance checks (info panel)" },
            new[] { "7", "Names / titles", "Names and titles" },
            new[] { "8", "Age", "Age answers" },
            new[] { "9", "Ask repeat", "Ask repeat" },
            new[] { "10", "Second chances (apology, bribe, intimidate, smooth, demands)", "Second chances|Demands (pay, haggle, call out, refuse, ignore)" },
            new[] { "11", "Eyes-up, retaliation, fines, ejects", "Eyes-up and staring|Retaliation, fines, ejection|Silent treatment and walk-out|Lewd-faction notices|Lower-portrait (exposed) lines" },
            new[] { "12", "Recognition", "Recognition greetings" },
            new[] { "13", "Town gossip", "Area opinion (town gossip)" },
            new[] { "14", "Services, follow-ups, ServiceAfter, inn, other mods' menus", "Services and service comments|Other mods' NPC menus|Advanced Dialogue|Quest offers in the talk" },
            new[] { "15", "Donations", "Services and service comments" },
            new[] { "16", "Race prejudice", "Race prejudice" },
            new[] { "17", "Interact: fists, punch", "Interact (punch)|Interact (raised fists)" },
            new[] { "18", "Personal space", "Personal space" },
            new[] { "19", "Event stream", "Event stream|Always-silent systems" },
            new[] { "20", "Trust", "Trust bands" },
            new[] { "21", "Player tags", "Player tags|Always-silent systems" },
            new[] { "22", "Variants / Khajiit speech", "Variant keys and Khajiit|Always-silent systems" },
            new[] { "23", "Long-term memory / grudge / absence", "Long-term memory and grudges" },
            new[] { "24", "Ripple + child warn", "Ripple and child warning" },
            new[] { "25", "Witness reactions", "Witness reactions|Witness reactions (outdoor)" },
            new[] { "26", "Area opinion", "Area opinion (town gossip)|Area opinion on street NPCs (outdoor)" },
            new[] { "27", "Idle comments", "Idle comments" },
            new[] { "28", "GameMemory (per-save isolation)", "Per-save memory isolation|Save round trip|Real save/load isolation" },
            new[] { "29", "HarmonyGuard / SceneCache / LogFile / FreezeWatch / Prewarm + presentation (section 6)", "Infrastructure (talk open)|Slow frames|Voice barks and typed speech|Mouth overlay (lip sync)|Dynamic Portraits moods|Dynamic Portraits Lower switch and focus" },
        };

        void BuildCoverage()
        {
            trackFrames = false;
            var sb = Report.Coverage;
            sb.Length = 0;
            var verdicts = new Dictionary<string, string>();
            sb.AppendLine("==== COVERAGE: EVERY CM FRAMEWORK, ITS LIVE SCENARIO, RESULT ====");
            foreach (var sys in SystemList)
            {
                int p = 0, f = 0, w = 0, s = 0;
                foreach (var r in Report.Results)
                    if (r.Section == sys[0] || (sys.Length > 2 && sys[2].Length > 0 && Array.IndexOf(sys[2].Split('|'), r.Section) >= 0)) { if (r.Status == R.PASS) p++; else if (r.Status == R.FAIL) f++; else if (r.Status == R.WARN) w++; else if (r.Status == R.SKIP) s++; }
                string verdict;
                string why = sys.Length > 3 && sys[3].Length > 0 ? sys[3] : null;
                bool manual = sys.Length > 4 && sys[4] == "MANUAL";
                if (p + f + w == 0 && manual)
                {
                    // 0.8.3 (user 17:35): quest offers, Advanced Dialogue and real save/load are tested by hand; not a fail
                    string keep = Report.Section; Report.Section = sys[0];
                    Report.Add(R.INFO, "MANUAL", "tested by hand (user 2026-12-20): " + why);
                    Report.Section = keep;
                    verdict = "MANUAL";
                }
                else if (p + f + w == 0)
                {
                    string keep = Report.Section; Report.Section = sys[0];
                    Report.Add(R.FAIL, "NOT COVERED", why != null ? why : "no live check ran for this system in this run" + (s > 0 ? " (" + s + " skipped)" : ""));
                    Report.Section = keep;
                    f = 1; verdict = "FAIL (NOT COVERED)";
                }
                else verdict = f > 0 ? "FAIL" : w > 0 ? "PASS with warnings" : "PASS";
                verdicts[sys[0]] = verdict;
                sb.Append(verdict.PadRight(20)).Append(sys[0]).Append("  [").Append(p).Append(" pass, ").Append(f).Append(" fail, ").Append(w).Append(" warn, ").Append(s).Append(" skip]")
                  .AppendLine().Append("                    live: ").AppendLine(p + f + w == 0 && why != null ? (verdict == "MANUAL" ? "MANUAL (tested by hand): " : "NOT COVERED: ") + why : sys[1]);
            }
            sb.AppendLine();
            sb.AppendLine("==== COVERAGE AGAINST THE 29 SYSTEMS OF BUILDER 2'S HANDOFF (any FAIL or NOT COVERED part = FAIL; MANUAL = tested by hand) ====");
            int ok = 0, bad = 0;
            foreach (var h in HandoffMap)
            {
                var parts = new List<string>(); bool fail = false, warn = false;
                foreach (string sec in h[2].Split('|'))
                {
                    string v; if (!verdicts.TryGetValue(sec, out v)) v = "FAIL (NOT COVERED)";
                    if (v.StartsWith("FAIL")) fail = true; else if (v != "PASS" && v != "MANUAL") warn = true;
                    parts.Add(sec + ": " + v);
                }
                if (fail) bad++; else ok++;
                sb.Append((fail ? "FAIL" : warn ? "PASS with warnings" : "PASS").PadRight(20)).Append(h[0].PadLeft(2)).Append(". ").AppendLine(h[1])
                  .Append("                    ").AppendLine(string.Join(" | ", parts.ToArray()));
            }
            sb.AppendLine(ok + " of 29 handoff systems fully pass, " + bad + " have a FAIL or NOT COVERED part.");
        }

        // ---------------- Quiet world: no random encounters, no quest ticks, stray popups closed ----------------
        bool holdOn, oldPreventSpawns, questWasEnabled;
        bool pressing;   // a row press is running: PressAndWatch handles any window it opens

        void HoldWorld(bool on)
        {
            try
            {
                var pe = GameManager.Instance.PlayerEntity;
                var qm = QuestMachine.Instance;
                if (on && !holdOn)
                {
                    oldPreventSpawns = pe.PreventEnemySpawns; pe.PreventEnemySpawns = true;
                    questWasEnabled = qm != null && qm.enabled;
                    if (qm != null) qm.enabled = false;   // QuestMachine.Update -> Tick: no quest timers, no quest popups
                    holdOn = true;
                }
                else if (!on && holdOn)
                {
                    pe.PreventEnemySpawns = oldPreventSpawns;
                    if (qm != null && questWasEnabled) qm.enabled = true;
                    holdOn = false;
                }
            }
            catch (Exception e) { Debug.LogWarning("[CMAutoTest] world hold: " + e.Message); }
        }

        void LateUpdate()
        {
            if (Running && !restored) TrackFrame();
            if (!Running || restored || pressing) return;
            try
            {
                var top = DaggerfallUI.UIManager.TopWindow;
                var mb = top as DaggerfallMessageBox;
                if (mb == null) return;
                Report.Popups.Add("[" + Report.Step + "] " + top.GetType().Name + ": " + Report.OneLine(WindowText(mb), 300));
                mb.CloseWindow();
                if (DaggerfallUI.UIManager.TopWindow == top) DaggerfallUI.UIManager.PopWindow();
            }
            catch { }
        }

        static string WindowText(object w)
        {
            var sb = new StringBuilder();
            for (Type t = w.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    object v = null; try { v = f.GetValue(w); } catch { }
                    var tl = v as TextLabel;
                    if (tl != null && !string.IsNullOrEmpty(tl.Text)) sb.Append(tl.Text).Append(' ');
                    var ml = v as MultiFormatTextLabel;
                    if (ml != null) foreach (var l in ml.TextLabels) if (l != null && !string.IsNullOrEmpty(l.Text)) sb.Append(l.Text).Append(' ');
                }
            return sb.ToString().Trim();
        }

        // ---------------- Day jumps (CM 0.77.5 CMTest.DayOffset: CM's own day only, the game clock never moves) ----------------
        static bool HasDays { get { return Cm.Has("CMTest", "DayOffset"); } }
        static void Days(int n) { Cm.Set("CMTest", "DayOffset", n); }
        static int DayOffsetNow { get { return Cm.TryGet<int>("CMTest", "DayOffset", 0); } }
        static int Today() { return Convert.ToInt32(Cm.Call("Social", "Today")); }

        // ---------------- Context helpers ----------------
        static object Ctx() { return Cm.Get("Social", "Current"); }
        static object RecOf(object ctx) { return ctx != null ? Cm.GetOn(ctx, "Npc") : null; }
        static string KeyOf(object ctx) { object r = RecOf(ctx); return r != null ? Convert.ToString(Cm.GetOn(r, "Key")) : null; }
        static int IntOf(object o, string f) { return Convert.ToInt32(Cm.GetOn(o, f)); }
        // 0.8.1: the Second chances moment that is open now (ContextualResponses.Active/Pending) and the layout's response rows,
        // for reports where rows are missing.
        static string MomentNow()
        {
            try
            {
                object a = Cm.Get("ContextualResponses", "Active"), p = Cm.Get("ContextualResponses", "Pending");
                Func<object, string> d = e => e == null ? "none" : Cm.GetOn(e, "K") + "/" + Cm.GetOn(e, "Action") + (Convert.ToBoolean(Cm.GetOn(e, "Closed")) ? " (closed)" : "");
                int rr = -1;
                try { object l = Cm.CallOn(Cm.Main, "CurrentLayout"); var f = l != null ? Cm.GetOn(l, "responseRows") as IList : null; rr = f != null ? f.Count : 0; } catch { }
                return "active " + d(a) + ", pending " + d(p) + ", layout response rows " + rr;
            }
            catch (Exception e) { return "unreadable: " + e.Message; }
        }
        // 0.8.3 (run 4: 12 fails read the rows while the NPC was still talking): CM shows a Second chances moment's rows only
        // once the NPC has finished (ConversationModeMain.TickResponses: layout IsTalking / OfferActive, SpeechQueuePending,
        // BustSequenceActive, EyesUpBusy). NpcBusy names what still holds it; WaitNpcDone waits until none does and the
        // pending moment (if any) was promoted, for 3 quiet frames, at most max seconds.
        static string NpcBusy()
        {
            var b = new List<string>();
            try
            {
                object m = Cm.Main, l = m != null ? Cm.CallOn(m, "CurrentLayout") : null;
                Func<object, string, bool> on = (o, n) => { try { return o != null && Convert.ToBoolean(Cm.GetOn(o, n)); } catch { return false; } };
                if (on(l, "IsTalking")) b.Add("talking");
                if (on(l, "OfferActive")) b.Add("offer");
                if (on(m, "SpeechQueuePending")) b.Add("speech queue");
                if (on(m, "BustSequenceActive")) b.Add("bust sequence");
                if (on(m, "EyesUpBusy")) b.Add("eyes-up");
            }
            catch { }
            return string.Join("+", b.ToArray());
        }
        static float lastNpcWait;
        static IEnumerator WaitNpcDone(float max = 30f)
        {
            float t0 = Time.realtimeSinceStartup, u = t0 + max; int quiet = 0;
            while (Time.realtimeSinceStartup < u)
            {
                bool pend = false; try { pend = Cm.Get("ContextualResponses", "Pending") != null; } catch { }
                if (NpcBusy().Length == 0 && !pend) { if (++quiet >= 3) break; } else quiet = 0;
                yield return null;
            }
            lastNpcWait = Time.realtimeSinceStartup - t0;
        }
        static string WaitedNote() { string b = NpcBusy(); return "waited " + lastNpcWait.ToString("0.0") + " s for the NPC" + (b.Length > 0 ? ", still busy: " + b : ""); }
        // 0.8.1: the days away CM captured when this talk's first decay moved LastDay (NpcDisposition.awayAtOpen; the greeting
        // reads it before Meet raises TimesMet, so calling AwayDays after the open gives 0). -1 = nothing captured today.
        static int AwayAtOpen(object rec)
        {
            try
            {
                string key = Convert.ToString(Cm.GetOn(rec, "Key"));
                var d = Cm.Get("NpcDisposition", "awayAtOpen") as System.Collections.IDictionary;
                if (d == null || key == null || !d.Contains(key)) return -1;
                int[] a = d[key] as int[];
                return a != null && a[0] == Today() ? a[1] : -1;
            }
            catch { return -1; }
        }
        static string EvId(string key) { return Convert.ToString(Cm.Call("Events", "Id", key)); }

        static Dictionary<string, float> V(params object[] kv)
        {
            var d = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[Convert.ToString(kv[i])] = Convert.ToSingle(kv[i + 1]);
            return d;
        }

        // Web.Sum(name, c, start, builtIn, vars, e, tone, choice, why)
        static float WebSum(string name, object ctx, Dictionary<string, float> vars, int tone, string choice)
        {
            Type web = Cm.T("Web");
            foreach (var m in web.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Sum") continue;
                var ps = m.GetParameters();
                if (ps.Length != 9 || ps[4].ParameterType != typeof(Dictionary<string, float>)) continue;
                try { return Convert.ToSingle(m.Invoke(null, new object[] { name, ctx, 0f, float.NaN, vars, null, tone, choice, null })); }
                catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            }
            throw new MissingMemberException("Web.Sum(vars) not found");
        }

        static int DispNow(out int mood)
        {
            object[] a = { 0 };
            int d = Convert.ToInt32(Cm.CallArgs("ConversationModeMain", "Disposition", a));
            mood = Convert.ToInt32(a[0]);
            return d;
        }

        // Live disposition into the context (CM recomputes it the same way before every answer).
        static int RefreshDisp(object ctx) { int m; int d = DispNow(out m); Cm.SetOn(ctx, "Disposition", d); return d; }

        // Opinion to an exact value through CM's own Adjust (writes the talk's disposition like any act would).
        static int SetOpinion(object ctx, int target)
        {
            object rec = RecOf(ctx);
            Cm.SetOn(rec, "Opinion", 0);
            ResyncReaction(ctx, 0);   // 0.8.1: setting Opinion directly left the old opinion baked into reactionToPlayer
            if (target != 0) Cm.Call("NpcDisposition", "Adjust", ctx, target, 0, "CM Auto Test setup");
            return RefreshDisp(ctx);
        }

        // Mirrors NpcDisposition.Adjust: once the talk's opinion is applied, TalkManager.reactionToPlayer holds
        // Combine(baseReaction, opinion), so a direct Opinion write must rewrite it the same way.
        static void ResyncReaction(object ctx, int opinion)
        {
            try
            {
                if (!Convert.ToBoolean(Cm.Get("NpcDisposition", "applied"))) return;
                if (!ReferenceEquals(ctx, Cm.Get("Social", "Current"))) return;
                int baseR = Convert.ToInt32(Cm.Get("NpcDisposition", "baseReaction"));
                int v = Convert.ToInt32(Cm.Call("NpcDisposition", "Combine", baseR, opinion));
                var f = typeof(DaggerfallWorkshop.Game.TalkManager).GetField("reactionToPlayer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (f != null && DaggerfallWorkshop.Game.TalkManager.Instance != null) f.SetValue(DaggerfallWorkshop.Game.TalkManager.Instance, v);
            }
            catch { }
        }

        static string Band(object ctx, int tone) { return Convert.ToString(Cm.Call("NpcTrust", "Band", ctx, tone)); }
        static float TrustScore(object ctx, int tone) { return Convert.ToSingle(Cm.Call("NpcTrust", "Score", ctx, tone)); }
        static int ToneNow() { try { return Convert.ToInt32(Cm.Call("CMTest", "Tone")); } catch { return 1; } }

        static Dictionary<string, string> Facts(string key, bool create)
        {
            return Cm.Call("AboutTalk", "FactsByKey", key, create) as Dictionary<string, string>;
        }

        static string Fact(string key, string field)
        {
            var f = Facts(key, false); string v;
            return f != null && f.TryGetValue(field, out v) ? v : null;
        }

        // The answer roll AboutTalk uses for question q (Rng(c, "q" + q), first NextDouble).
        static float AnswerRoll(object ctx, int q)
        {
            var rng = Cm.Call("AboutTalk", "Rng", ctx, "q" + q) as System.Random;
            return (float)rng.NextDouble();
        }

        static List<string> Lines(int n)
        {
            var l = new List<string>();
            try { var o = Cm.Call("CMTest", "LastNpcLines", n) as IList; if (o != null) foreach (var x in o) l.Add(Convert.ToString(x)); } catch { }
            return l;
        }

        static string LabelName(DaggerfallTalkWindow w)
        {
            if (w == null) return null;
            var l = MostDerivedField(w, "labelNameNPC") as TextLabel;
            return l != null ? l.Text : null;
        }

        static IEnumerator Wait(float s) { float u = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < u) yield return null; }

        // Spawns a synthetic NPC in front of the player (or null + a FAIL line).
        TestNpc Make(string label, int faction, int gender, string section)
        {
            var t = new TestNpc { Label = label, Group = "Scenario", Synthetic = true, Faction = faction, Gender = gender };
            string err = Npcs.Spawn(t);
            if (err != null) { Report.Add(R.FAIL, "spawn " + label, err); return null; }
            return t;
        }

        // Opens the talk with t and returns the context (null + FAIL when no window opened).
        object ctxOpen;
        IEnumerator OpenCtx(TestNpc t, string what)
        {
            ctxOpen = null;
            IEnumerator o = Open(t); while (o.MoveNext()) yield return o.Current;
            if (openWin == null) { Report.Add(R.FAIL, "open talk: " + what, "no talk window opened (top window: " + (DaggerfallUI.UIManager.TopWindow != null ? DaggerfallUI.UIManager.TopWindow.GetType().Name : "none") + ")"); yield break; }
            yield return null; yield return null;
            ctxOpen = Ctx();
            if (ctxOpen == null) Report.Add(R.FAIL, "open talk: " + what, "talk window open but Social.Current is null");
            else { string keep = Report.Section; PerTalkChecks(what); Report.Section = keep; }
        }

        IEnumerator CloseAll() { CloseTalkWindows(); yield return null; yield return null; }

        // ---------------- Pressing a row by its key (Ask > about rows...) ----------------
        public string lastAnswer, lastRowsSeen; public bool keyFound;
        IEnumerator PressKey(string key, int maxDepth = 3)
        {
            keyFound = false; lastAnswer = null; lastViaAsk = false;
            for (int b = 0; b < 5; b++) { try { Cm.Call("CMTest", "Back"); } catch { } yield return null; }
            int q;
            if (key.StartsWith("about|", StringComparison.Ordinal) && int.TryParse(key.Substring(6), out q) && HasHook("Ask"))
            {
                // CM 0.77.12 CMTest.Ask(q) = ConversationLayout.TestAsk: the row's own click path (answer, grey mark, retry)
                lastRowsSeen = "(CMTest.Ask " + q + ")";
                IEnumerator a = AnswerAfter(() => Convert.ToBoolean(Cm.Call("CMTest", "Ask", q)));
                while (a.MoveNext()) yield return a.Current;
                if (askAccepted) { keyFound = true; lastViaAsk = true; yield break; }
            }
            var top = Rows(); var tl = new List<string>(); foreach (var r in top) tl.Add(r.Text + " [" + r.Key + "]");
            lastRowsSeen = string.Join(" | ", tl.ToArray());
            IEnumerator f = FindAndPress(key, maxDepth);
            while (f.MoveNext()) yield return f.Current;
        }

        IEnumerator FindAndPress(string key, int depth)
        {
            var rows = Rows();
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Key == key && !rows[i].Grey)
                {
                    keyFound = true;
                    IEnumerator a = PressForAnswer(i); while (a.MoveNext()) yield return a.Current;
                    yield break;
                }
            if (depth <= 0) yield break;
            string sig = Sig(rows);
            for (int i = 0; i < rows.Count && !keyFound; i++)
            {
                var r = rows[i];
                if (!r.Opens || r.Grey || (r.Kind != 7 && r.Kind != 1)) continue;
                pressing = true;
                try { Cm.Call("CMTest", "Press", i); } catch { }
                yield return null; yield return null;
                pressing = false;
                if (Sig(Rows()) == sig) continue;
                IEnumerator f = FindAndPress(key, depth - 1);
                while (f.MoveNext()) yield return f.Current;
                if (keyFound) yield break;
                try { Cm.Call("CMTest", "Back"); } catch { }
                yield return null; yield return null;
                rows = Rows(); sig = Sig(rows);
            }
        }

        // Presses row i and waits for the NPC's answer (new lines in the conversation list; settles 0.6 s).
        IEnumerator PressForAnswer(int i) { return AnswerAfter(() => Convert.ToBoolean(Cm.Call("CMTest", "Press", i))); }
        public bool lastViaAsk; bool askAccepted;
        IEnumerator AnswerAfter(Func<bool> act)
        {
            var before = Lines(8);
            string b = string.Join("\n", before.ToArray());
            pressing = true; askAccepted = false;
            try { askAccepted = act(); } catch (Exception e) { lastAnswer = "PRESS FAILED " + e.Message; pressing = false; yield break; }
            if (!askAccepted) { pressing = false; yield break; }
            float until = Time.realtimeSinceStartup + 4f, settle = -1f;
            string last = b;
            while (Time.realtimeSinceStartup < until)
            {
                yield return null;
                if (DaggerfallUI.UIManager.TopWindow is DaggerfallHUD) break;
                var now = Lines(8);
                string s = string.Join("\n", now.ToArray());
                if (s != last) { last = s; settle = Time.realtimeSinceStartup + 0.6f; }
                if (settle > 0 && Time.realtimeSinceStartup > settle) break;
            }
            pressing = false;
            var after = Lines(8);
            lastAnswer = after.Count > 0 ? after[after.Count - 1] : null;
            if (string.Join("\n", after.ToArray()) == b) lastAnswer = null;
        }

        // ---------------- The real portrait punch (CMTest.Punch), retried until one lands ----------------
        public bool punchLanded; public string punchReaction;
        IEnumerator LivePunch(TestNpc t, int tries)
        {
            punchLanded = false; punchReaction = null;
            string key = KeyOf(Ctx());
            int before = key != null ? Convert.ToInt32(Cm.Call("Events", "CountNpc", key, "StruckNpc", 0)) : 0;
            for (int k = 0; k < tries && !punchLanded; k++)
            {
                if (DaggerfallUI.UIManager.TopWindow is DaggerfallHUD || Ctx() == null)
                {
                    IEnumerator o = OpenCtx(t, "reopen after the punch reaction"); while (o.MoveNext()) yield return o.Current;
                    if (ctxOpen == null) yield break;
                }
                bool ok = false;
                float until = Time.realtimeSinceStartup + 8f;
                while (Time.realtimeSinceStartup < until)
                {
                    try { ok = Convert.ToBoolean(Cm.Call("CMTest", "Punch")); } catch (MissingMemberException) { yield break; }
                    if (ok) break;
                    yield return null;
                }
                if (!ok) { Report.Add(R.WARN, "punch hook refused for 8 s", "CMTest.Punch stayed false (Interact off, talking, or a bust sequence)"); yield break; }
                IEnumerator w = Wait(2.5f); while (w.MoveNext()) yield return w.Current;
                object c = Ctx();
                if (c != null) try { punchReaction = Convert.ToString(Cm.GetOn(c, "PunchReaction")); } catch { }
                int now = Convert.ToInt32(Cm.Call("Events", "CountNpc", key, "StruckNpc", 0));
                if (now > before) punchLanded = true;
                TakeNotes();
            }
        }

        // The newest stored event of an NPC (null = none).
        static object LastEvent(string key, string kind)
        {
            var live = Cm.Get("Events", "Live") as IList;
            string id = EvId(key);
            if (live == null) return null;
            for (int i = live.Count - 1; i >= 0; i--)
            {
                object e = live[i];
                if (Convert.ToString(Cm.GetOn(e, "N")) == id && (kind == null || Convert.ToString(Cm.GetOn(e, "K")) == kind)) return e;
            }
            return null;
        }

        static string EvText(object e)
        {
            if (e == null) return "none";
            return "kind " + Cm.GetOn(e, "K") + ", sev " + Cm.GetOn(e, "S") + ", day " + Cm.GetOn(e, "D") + ", building " + Cm.GetOn(e, "B") + ", town " + Cm.GetOn(e, "T") + ", tone " + Cm.GetOn(e, "Tn") + ", flags " + Cm.GetOn(e, "F") + ", seq " + Cm.GetOn(e, "I");
        }

        // Runs one scenario coroutine; an exception becomes a FAIL in its section, NPCs and windows are cleaned up after.
        IEnumerator Scenario(string section, string progress, Func<IEnumerator> body)
        {
            Report.Section = section; Report.Step = section;
            AutoTestMain.Progress(progress, true);
            IEnumerator e = null;
            try { e = body(); } catch (Exception ex) { Report.Add(R.FAIL, section + " scenario could not start", ex.GetType().Name + " " + ex.Message); }
            while (e != null && abortWhy == null)
            {
                bool more;
                try { more = e.MoveNext(); }
                catch (MissingMemberException ex) { Report.Section = section; Report.Add(R.FAIL, "scenario stopped: CM member missing", ex.Message); more = false; }
                catch (Exception ex) { Report.Section = section; Report.Add(R.FAIL, section + " scenario crashed", ex.GetType().Name + " " + ex.Message + " @ " + Report.FirstFrames(ex.StackTrace, 3)); more = false; }
                if (!more) break;
                yield return e.Current;
            }
            pressing = false;
            if (absorbRestore) { try { Cm.SetOn(Cm.Main, "absorbNpcMenus", false); } catch { } absorbRestore = false; }
            if (HasHook("ClearForced")) { try { Cm.Call("CMTest", "ClearForced"); } catch { } }
            ClearLowerFake();
            if (dpLowerTouched) { try { Cm.Call("SocialDp", "SetLower", false); } catch { } dpLowerTouched = false; }
            CloseTalkWindows(); Npcs.DespawnAll(); Npcs.RealBuilding(snap);
            try { if (HasDays) Days(0); } catch { }
            try { Cm.Call("CMTest", "SetTone", 1); } catch { }
            yield return null; yield return null;
        }

        static bool Near(float a, float b, float tol = 0.06f) { return Math.Abs(a - b) <= tol; }
    }
}
