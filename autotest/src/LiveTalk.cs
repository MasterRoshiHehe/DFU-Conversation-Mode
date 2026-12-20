// CM Auto Test: real talk windows. Each test NPC is clicked through the game's own click path, the window must open
// and be taken over by CM, then (when the CM build has the CMTest driver) every row is pressed in all three tones,
// steps are walked and backed out of, and any window a row opens (trade, spells, rooms...) is checked and closed.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace CMAutoTest
{
    public partial class Runner
    {
        const float OpenTimeout = 6f, StepTimeout = 2.5f;
        readonly StringBuilder tree = new StringBuilder();

        IEnumerator LiveTalk()
        {
            var gm = GameManager.Instance;
            if (!gm.IsPlayerInsideBuilding) { Report.Add(R.SKIP, "live talk", "the player is not inside a building (synthetic NPCs need an interior)"); yield break; }
            var npcs = new List<TestNpc>();
            var skipped = new List<string>();
            if (!AutoTestMain.LiveTalk) Report.NotCovered.Add("NPC dialogue walk (Test > LiveTalk off): the framework scenarios still ran.");
            else if (AutoTestMain.RoomNpcs) npcs.AddRange(Npcs.RoomNpcs(skipped)); else Report.NotCovered.Add("Room NPCs (Test > RoomNpcs off).");
            if (AutoTestMain.LiveTalk && AutoTestMain.FactionNpcs) npcs.AddRange(Npcs.FactionSamples()); else if (AutoTestMain.LiveTalk) Report.NotCovered.Add("Faction sample NPCs (Test > FactionNpcs off).");
            if (AutoTestMain.LiveTalk && AutoTestMain.ServiceNpcs) npcs.AddRange(Npcs.ServiceNpcs()); else if (AutoTestMain.LiveTalk) Report.NotCovered.Add("Service NPCs (Test > ServiceNpcs off).");
            if (skipped.Count > 0) Report.Add(R.INFO, "room NPCs skipped on purpose", string.Join("; ", skipped.ToArray()));
            int api = Cm.ApiVersion;
            if (npcs.Count == 0) Report.Add(R.WARN, "talk loop", "0 NPCs to talk to: Test > RoomNpcs, FactionNpcs and ServiceNpcs are off (or the room is empty), so only the scenario talks ran");
            Report.Add(R.INFO, "talk plan", npcs.Count + " NPCs; " + (api > 0 ? "rows walked in 3 tones, up to " + AutoTestMain.MaxPressesPerNpc + " choices each" : "open/close checks only (no CMTest driver in this CM build)"));
            if (api > 0 && Cm.M("CMTest", "Services", 0) != null) Report.NotCovered.Add("MANUAL (tested by hand): quest services (quest offers) are not pressed: the quest machine is not part of the test snapshot.");
            if (api > 0 && Cm.M("CMTest", "Services", 0) == null) Report.NotCovered.Add("Service buttons inside the talk (buy, train, repair, spells...): CMTest lists only the dialogue rows, so service NPCs are checked for the services entry but their services are not pressed.");
            if (api == 0) Report.NotCovered.Add("Pressing dialogue rows (Ask, Services, Second chances, name/age questions, donations...): needs the CMTest driver in CM.");
            tree.Length = 0; Blocked.Clear(); infraDone = false; warmed = false;
            runStartUtc = DateTime.UtcNow; slow.Clear(); framesSeen = 0; trackFrames = true; allPicks.Clear(); vampirePicks.Clear(); dpMoodChecks = 0;
            // 0.5.0: one live scenario per CM framework (Scenarios1/2.cs), each in its own report section
            if (api > 0)
            {
                yield return Scenario("Event stream", "event stream (punch, act kinds, caps, children, fading)...", EventScenario);
                yield return Scenario("Opinion and disposition", "opinion decay over days...", DecayScenario);
                yield return Scenario("Names and titles", "names, age and trust bands...", NameAgeTrustScenario);
                yield return Scenario("Variant keys and Khajiit", "line variant keys, Khajiit NPC and player...", VariantScenario);
                PutRaceBack();
                yield return Scenario("Second chances", "Second chances...", SecondChanceScenario);
                yield return Scenario("Services and service comments", "temple donation...", DonationScenario);
                yield return Scenario("Race prejudice", "race prejudice and tone...", PrejudiceToneScenario);
                yield return Scenario("Player tags", "player tags and news delivery...", TagScenario);
                yield return Scenario("Ripple and child warning", "child warnings...", ChildWarnScenario);
                yield return Scenario("Long-term memory and grudges", "long-term memory, grudges, absence...", MemoryScenario);
                // 0.6.0: the systems the codebase handoff listed that 0.5.0 did not test live
                yield return Scenario("Archetypes", "archetypes...", ArchetypeScenario);
                yield return Scenario("Menus and sentence path", "menus and steps...", MenuScenario);
                yield return Scenario("Ask about the NPC", "Ask about the NPC (answers, prying, guarded)...", AskAboutScenario);
                yield return Scenario("Ask repeat", "asking the same thing again + reload reset...", AskRepeatScenario);
                yield return Scenario("Recognition greetings", "recognition greetings...", RecognitionScenario);
                yield return Scenario("Second chances", "Second chances acts (bribe, threat, moving on)...", SecondChanceActsScenario);
                yield return Scenario("Second chances", "refusal lifted by a won Second chance (CM 0.77.18)...", RefusalLiftScenario);
                yield return Scenario("Ask about the NPC", "organisation Ask path (CM 0.77.19)...", OrgPathScenario);
                yield return Scenario("Interact (raised fists)", "raised fists...", FistsScenario);
                yield return Scenario("Eyes-up and staring", "eyes-up stares and retaliation...", StareScenario);
                yield return Scenario("Personal space", "personal space (leaning in, up to 90 s)...", SpaceScenario);
                yield return Scenario("Idle comments", "idle comments (waits for the idle timer)...", IdleScenario);
                yield return Scenario("Guild join and leave", "guild join / leave rows...", GuildJoinScenario);
                yield return Scenario("Opinion and disposition", "tone roll once per day...", ToneRollScenario);
                // 0.7.0: the gaps of the 0.6.0 audit
                yield return Scenario("Race prejudice", "race prejudice lines against the seeded rolls...", PrejudiceOracleScenario);
                yield return Scenario("Demands (pay, haggle, call out, refuse, ignore)", "demands (pay, haggle, call out, refuse, ignore)...", DemandsScenario);
                yield return Scenario("Silent treatment and walk-out", "silent treatment and walk-out (caught stares, a few minutes)...", SilentWalkOutScenario);
                yield return Scenario("Other mods' NPC menus", "other mods' NPC menus...", OtherModMenuScenario);
                yield return Scenario("Tone feedback", "tone feedback readouts...", ToneFeedbackScenario);
                yield return Scenario("Glance checks (info panel)", "glance checks and the info panel...", GlanceScenario);
                yield return Scenario("Voice barks and typed speech", "typed speech and voice barks...", VoiceTypingScenario);
                if (Cm.ApiVersion >= 6) yield return Scenario("Lewd-faction notices", "lewd-faction notices (faked Lower tags)...", LewdNoticeFakeScenario);
                yield return Scenario("Lewd-faction notices", "lewd-faction notices (real Lower tags)...", LewdNoticeScenario);
                yield return Scenario("Lower-portrait (exposed) lines", "Lower-portrait idle lines...", LowerLinesScenario);
                yield return Scenario("Dynamic Portraits Lower switch and focus", "Dynamic Portraits Lower switch...", DpLowerScenario);
                yield return Scenario("Mouth overlay (lip sync)", "lip-sync mouth overlay...", MouthScenario);
            }
            else Report.NotCovered.Add("Live framework scenarios: the CM build has no CMTest hooks.");
            if (Cm.T("Witness") != null)
            {
                IEnumerator ws = WitnessScenario();
                while (abortWhy == null)
                {
                    bool more;
                    try { more = ws.MoveNext(); }
                    catch (Exception e) { Report.Add(R.FAIL, "witness scenario crashed", e.GetType().Name + " " + e.Message + " @ " + Report.FirstFrames(e.StackTrace, 3)); more = false; }
                    if (!more) break;
                    yield return ws.Current;
                }
                CloseTalkWindows(); Npcs.DespawnAll(); Npcs.RealBuilding(snap);
                yield return null;
            }
            else Report.NotCovered.Add("Witness reactions (CM build has no Witness system).");
            if (Cm.T("AreaOpinion") != null)
            {
                IEnumerator ar = AreaScenario();
                while (abortWhy == null)
                {
                    bool more;
                    try { more = ar.MoveNext(); }
                    catch (Exception e) { Report.Add(R.FAIL, "area opinion scenario crashed", e.GetType().Name + " " + e.Message + " @ " + Report.FirstFrames(e.StackTrace, 3)); more = false; }
                    if (!more) break;
                    yield return ar.Current;
                }
                CloseTalkWindows(); Npcs.DespawnAll(); Npcs.RealBuilding(snap);
                yield return null;
            }
            else Report.NotCovered.Add("Area opinion / town gossip (CM build has no AreaOpinion system).");
            Report.Section = "Live talk";
            int i = 0;
            foreach (var t in npcs)
            {
                if (abortWhy != null) yield break;
                if (wall.Elapsed.TotalMinutes >= AutoTestMain.MaxMinutes)
                {
                    Report.Add(R.WARN, "live talk stopped at the time limit", (npcs.Count - i) + " NPC(s) not reached (Test > MaxMinutes = " + AutoTestMain.MaxMinutes + ")");
                    for (int k = i; k < npcs.Count; k++) Report.NotCovered.Add("Talk with " + npcs[k].Label + " (time limit).");
                    break;
                }
                i++;
                Report.Step = "Live talk / " + t.Label;
                AutoTestMain.Progress("talk " + i + "/" + npcs.Count + ": " + t.Label, true);
                // wait out enemies (god mode is on, but a fight would spoil the talk)
                float waitEnemies = Time.realtimeSinceStartup + 30f;
                while (gm.AreEnemiesNearby() && Time.realtimeSinceStartup < waitEnemies) yield return null;
                IEnumerator one = TalkTo(t, api, i, npcs.Count);
                while (abortWhy == null)
                {
                    bool more;
                    try { more = one.MoveNext(); }
                    catch (Exception e) { Report.Add(R.FAIL, t.Label, "test crashed: " + e.GetType().Name + " " + e.Message + " @ " + Report.FirstFrames(e.StackTrace, 3)); more = false; }
                    if (!more) break;
                    yield return one.Current;
                }
                CloseTalkWindows();
                if (t.Synthetic) { Npcs.Despawn(t); Npcs.RealBuilding(snap); }
                yield return null;
            }
            if (api > 0) { PerTalkReport(); ServiceCommentReport(); }
            FreezeCheck();
            if (abortWhy == null) yield return Scenario("Save round trip", "save round trip and new-game reset...", SaveScenario);
            if (abortWhy == null && AutoTestMain.Outdoor) { IEnumerator od = OutdoorPhase(); while (od.MoveNext() && abortWhy == null) yield return od.Current; }
            else if (abortWhy == null) Report.NotCovered.Add("Outdoor parts (Test > Outdoor is off).");
            if (api > 0) AlwaysSilentReport();
            SlowFrameReport();
            if (Blocked.Count > 0) { var bl = new List<string>(); foreach (var kv in Blocked) bl.Add(kv.Key + " x" + kv.Value); Report.Add(R.INFO, "consequences the sandbox blocked (would have happened in play)", string.Join(", ", bl.ToArray())); }
            if (tree.Length > 0) { Report.Extra.AppendLine("==== DIALOGUE ROWS WALKED ===="); Report.Extra.Append(tree); }
        }

        IEnumerator TalkTo(TestNpc t, int api, int index, int total)
        {
            if (t.Synthetic)
            {
                if (t.BType >= 0 || t.BFaction >= 0) Npcs.FakeBuilding(t, snap);
                string err = Npcs.Spawn(t);
                if (err != null) { Report.Add(R.SKIP, t.Label, "could not spawn: " + err); yield break; }
                yield return null; yield return null;   // let NPC Flat Replacer / DP see the new NPC
            }
            int eventsBefore = Cm.TryGet<int>("Events", "Count", -1);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string clickNote = Npcs.Click(t.Npc);
            // wait for the talk window (a service popup absorbed by CM opens the talk window too)
            DaggerfallTalkWindow win = null;
            IUserInterfaceWindow other = null;
            float until = Time.realtimeSinceStartup + OpenTimeout;
            while (Time.realtimeSinceStartup < until)
            {
                yield return null;
                var top = DaggerfallUI.UIManager.TopWindow;
                win = top as DaggerfallTalkWindow;
                if (win != null) break;
                if (!(top is DaggerfallHUD)) other = top;
            }
            double openMs = sw.Elapsed.TotalMilliseconds;
            if (win == null)
            {
                string what = other != null ? other.GetType().Name : "nothing";
                bool svc = t.Group.StartsWith("Service");
                bool absorb = Cm.Main != null && Convert.ToBoolean(Cm.GetOn(Cm.Main, "absorbServices"));
                Report.Add(svc && absorb ? R.FAIL : R.WARN, t.Label, "no talk window after the click; top window: " + what + (svc && absorb ? " (ServicesInDialogue is on: the service popup should open the conversation)" : "") + (clickNote != null ? "; " + clickNote : ""));
                yield break;
            }
            yield return null; yield return null; yield return null;   // CM restyles on the next frames
            var checks = new List<string>(); var fails = new List<string>(); var warns = new List<string>();
            checks.Add("opened in " + openMs.ToString("0") + " ms (" + win.GetType().Name + ")");
            // CM took the window over
            try
            {
                object active = Cm.GetOn(Cm.Main, "ActiveTalkWindow");
                if (!ReferenceEquals(active, win)) fails.Add("CM's ActiveTalkWindow is not this window");
                var skins = Cm.GetOn(Cm.Main, "skins") as IDictionary;
                object rec = skins != null && skins.Contains(win) ? skins[win] : null;
                if (rec == null) fails.Add("CM has no skin record for the window");
                else
                {
                    if (Convert.ToBoolean(Cm.GetOn(rec, "failed"))) fails.Add("CM's restyle failed");
                    if (Cm.GetOn(rec, "layout") == null) fails.Add("CM layout not built");
                }
            }
            catch (Exception e) { warns.Add("could not read CM window state: " + e.Message); }
            // the NPC context
            try
            {
                object ctx = Cm.Get("Social", "Current");
                if (ctx == null) fails.Add("Social.Current is null during talk");
                else
                {
                    object npcRec = Cm.GetOn(ctx, "Npc");
                    checks.Add("context: faction " + Cm.GetOn(ctx, "NpcFaction") + ", " + Cm.GetOn(ctx, "RaceShown") + ", disposition " + Cm.GetOn(ctx, "Disposition")
                        + (npcRec != null ? ", opinion " + Cm.GetOn(npcRec, "Opinion") + ", met " + Cm.GetOn(npcRec, "TimesMet") + "x" : ", NO NPC RECORD"));
                    if (npcRec == null) fails.Add("no NPC record in the context");
                    try { object arch = Cm.CallTyped("Archetypes", "For", new[] { Cm.T("SocialContext") }, ctx); checks.Add("archetype " + (arch != null ? Convert.ToString(Cm.GetOn(arch, "Primary")) : "none")); } catch { }
                    try { checks.Add("trust " + Cm.Call("NpcTrust", "Band", ctx)); } catch { }
                }
            }
            catch (Exception e) { warns.Add("context: " + e.Message); }
            { string keep = Report.Section; PerTalkChecks(t.Label); Report.Section = keep; }
            if (api >= 2) try { ClearPicked(); } catch { }
            // portrait
            try
            {
                var pp = MostDerivedField(win, "panelPortrait") as Panel;
                Texture tex = pp != null ? pp.BackgroundTexture : null;
                if (tex == null) warns.Add("vanilla portrait panel has no texture");
                else
                {
                    string frame = null;
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        Type dp = null; try { dp = asm.GetType("DynamicPortraits.DynamicPortraitsMain", false); } catch { }
                        if (dp == null) continue;
                        var fm = dp.GetMethod("FrameName", BindingFlags.Static | BindingFlags.Public);
                        if (fm != null) frame = fm.Invoke(null, new object[] { tex }) as string;
                    }
                    checks.Add("portrait " + tex.name + " " + tex.width + "x" + tex.height + (frame != null ? " (DP frame " + frame + ")" : ""));
                }
            }
            catch (Exception e) { warns.Add("portrait: " + e.Message); }
            // services lead for service NPCs
            if (t.Group.StartsWith("Service"))
                try { bool lead = Convert.ToBoolean(Cm.Call("ConversationModeMain", "ServiceLeadShown")); if (!lead) fails.Add("no Services entry in the menu for a service NPC"); else checks.Add("services entry shown"); }
                catch (Exception e) { warns.Add("services check: " + e.Message); }

            if (!infraDone) { infraDone = true; InfraChecks(); }
            if (api > 0)
            {
                var walk = Walk(t, win, checks, fails, warns);
                while (walk.MoveNext()) { yield return walk.Current; if (abortWhy != null) yield break; }
            }
            if (api >= 2) try { tasteLines += PickedWith("Taste:").Count; } catch { }
            int eventsAfter = Cm.TryGet<int>("Events", "Count", -1);
            if (eventsBefore >= 0 && eventsAfter >= 0) checks.Add("events stored +" + (eventsAfter - eventsBefore));
            // close it again
            CloseTalkWindows();
            yield return null; yield return null;
            if (Cm.Main != null && Cm.GetOn(Cm.Main, "ActiveTalkWindow") != null) fails.Add("CM still holds the talk window after it closed");
            if (Cm.Get("Social", "Current") != null) warns.Add("Social.Current still set after the window closed");
            var cam = GameManager.Instance.MainCamera;
            string detail = "(" + index + "/" + total + ") " + string.Join("; ", checks.ToArray());
            if (fails.Count > 0) Report.Add(R.FAIL, t.Label, string.Join("; ", fails.ToArray()) + " || " + detail);
            else if (warns.Count > 0) Report.Add(R.WARN, t.Label, string.Join("; ", warns.ToArray()) + " || " + detail);
            else Report.Add(R.PASS, t.Label, detail);
        }

        // ---------------- Infrastructure (CM 0.77.0 / DP 1.8.0): Harmony guard and scene cache, with a talk open ----------------
        bool infraDone;
        void InfraChecks()
        {
            string keep = Report.Section;
            Report.Section = "Infrastructure (talk open)";
            foreach (var pair in new[] { new[] { "ConversationMode.HarmonyLoader", "CM" }, new[] { "DynamicPortraits.HarmonyLoader", "DP" } })
            {
                string typeName = pair[0], who = pair[1];
                Report.Check(who + " Harmony guard", () =>
                {
                    Type t = null;
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) { try { t = asm.GetType(typeName, false); } catch { } if (t != null) break; }
                    if (t == null) return "SKIP " + typeName + " not loaded";
                    var gf = t.GetField("Guard", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (gf == null) return "SKIP no Harmony guard in this " + who + " build";
                    object g = gf.GetValue(null);
                    int count = Convert.ToInt32(Cm.GetOn(g, "Count")), missing = Convert.ToInt32(Cm.GetOn(g, "Missing"));
                    string tr = null; try { tr = Cm.CallOn(g, "TestRun") as string; } catch (Exception e) { tr = "TestRun threw " + e.Message; }
                    if (count == 0) return "WARN no patches registered (Harmony missing?); TestRun: " + tr;
                    if (missing > 0) return "FAIL " + missing + " of " + count + " patches missing; TestRun: " + tr;
                    string u = (tr ?? "").ToUpperInvariant();
                    if (u.Contains("BAD") || u.Contains("FAIL") || u.Contains("ERROR")) return "FAIL " + count + " patches, TestRun: " + tr;
                    return count + " patches, 0 missing; TestRun: " + tr;
                });
            }
            Report.Check("CM patch on DP GetReputationMoodTag (angry portraits)", () =>
            {
                Type dp = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) { try { dp = asm.GetType("DynamicPortraits.DynamicPortraitsMain", false); } catch { } if (dp != null) break; }
                if (dp == null) return "SKIP Dynamic Portraits not loaded";
                var target = dp.GetMethod("GetReputationMoodTag", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (target == null) return "WARN DP has no GetReputationMoodTag (CM's patch target)";
                Assembly h = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies()) try { if (asm.GetType("HarmonyLib.Harmony", false) != null) { h = asm; break; } } catch { }
                if (h == null) return "SKIP Harmony not loaded";
                var info = h.GetType("HarmonyLib.Harmony").GetMethod("GetPatchInfo", BindingFlags.Static | BindingFlags.Public).Invoke(null, new object[] { target });
                if (info == null) return "FAIL not patched although a talk is open (CM patches it on the first talk)";
                var owners = h.GetType("HarmonyLib.Patches").GetProperty("Owners").GetValue(info, null) as System.Collections.IEnumerable;
                var l = new List<string>(); if (owners != null) foreach (var o in owners) l.Add(o.ToString());
                return "patched by: " + string.Join(", ", l.ToArray());
            });
            Report.Check("SceneCache.Statics not empty", () =>
            {
                if (Cm.T("SceneCache") == null) return "SKIP no SceneCache in this CM build";
                var a = Cm.Call("SceneCache", "Statics") as Array;
                int live = UnityEngine.Object.FindObjectsOfType<StaticNPC>().Length;
                if (a == null || a.Length == 0) return live > 0 ? "FAIL empty while " + live + " StaticNPCs are in the scene" : "INFO empty (no NPCs here)";
                return a.Length + " cached, " + live + " in a live search";
            });
            Report.Section = keep;
        }

        static object MostDerivedField(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }

        // Pops every window above the HUD (talk window, service windows, message boxes the test caused).
        void CloseTalkWindows()
        {
            var ui = DaggerfallUI.UIManager;
            for (int guard = 0; guard < 8 && ui.TopWindow != null && !(ui.TopWindow is DaggerfallHUD); guard++)
            {
                var top = ui.TopWindow;
                try { var w = top as DaggerfallPopupWindow; if (w != null) w.CloseWindow(); else ui.PopWindow(); } catch { ui.PopWindow(); }
                if (ui.TopWindow == top) ui.PopWindow();
            }
        }

        // ---------------- Row walk (needs CM's CMTest driver) ----------------
        int walkPresses;

        class RowInfo { public string Text, Key; public int Kind; public bool Grey, Opens; }

        static List<RowInfo> Rows()
        {
            var l = new List<RowInfo>();
            var raw = Cm.Call("CMTest", "Rows") as IList;
            if (raw == null) return l;
            foreach (var o in raw)
            {
                var r = new RowInfo();
                try { r.Text = Convert.ToString(Cm.GetOn(o, "Text")); } catch { r.Text = Convert.ToString(o); }
                try { r.Kind = Convert.ToInt32(Cm.GetOn(o, "Kind")); } catch { }
                try { r.Grey = Convert.ToBoolean(Cm.GetOn(o, "Grey")); } catch { }
                try { r.Opens = Convert.ToBoolean(Cm.GetOn(o, "Opens")); } catch { }
                try { r.Key = Convert.ToString(Cm.GetOn(o, "Key")); } catch { }
                l.Add(r);
            }
            return l;
        }

        static string NpcLine()
        {
            try { object o = Cm.Call("CMTest", "LastNpcLines", 3); var l = o as IList; if (l != null) { var s = new List<string>(); foreach (var x in l) s.Add(Convert.ToString(x)); return string.Join(" / ", s.ToArray()); } return Convert.ToString(o); }
            catch { return null; }
        }

        static string Sig(List<RowInfo> rows) { var sb = new StringBuilder(); foreach (var r in rows) sb.Append(r.Text).Append('|'); return sb.ToString(); }

        IEnumerator Walk(TestNpc t, DaggerfallTalkWindow win, List<string> checks, List<string> fails, List<string> warns)
        {
            walkPresses = 0;
            tree.AppendLine(t.Label + ":");
            var windowsOpened = new List<string>();
            int emptyAnswers = 0, deadRows = 0;
            for (int tone = 0; tone < 3 && walkPresses < AutoTestMain.MaxPressesPerNpc; tone++)
            {
                try { Cm.Call("CMTest", "SetTone", tone); } catch (Exception e) { warns.Add("SetTone: " + e.Message); }
                yield return null;
                List<RowInfo> top = Rows();
                if (top.Count == 0) { fails.Add("no rows in tone " + tone); continue; }
                string topSig = Sig(top);
                tree.AppendLine("  tone " + tone + ": " + top.Count + " rows");
                for (int r = 0; r < top.Count && walkPresses < AutoTestMain.MaxPressesPerNpc; r++)
                {
                    if (abortWhy != null) yield break;
                    // back to the top level (the rows of this tone) before each top-level row
                    for (int b = 0; b < 4 && Sig(Rows()) != topSig; b++) { try { Cm.Call("CMTest", "Back"); } catch { } yield return null; }
                    var now = Rows();
                    if (r >= now.Count) break;
                    var row = now[r];
                    if (row.Grey) { tree.AppendLine("    - " + row.Text + "  (grey)"); continue; }
                    IEnumerator press = PressAndWatch(t, r, row, 1, windowsOpened);
                    while (press.MoveNext()) yield return press.Current;
                    if (lastPress == "dead") deadRows++;
                    if (lastPress == "silent") emptyAnswers++;
                    if (lastPress == "closed") { if (!Reopen(t)) { warns.Add("talk ended after \"" + row.Text + "\" and could not be reopened"); yield break; } yield return null; yield return null; continue; }
                    // one level into a step ("..." rows): press each row of the step once
                    if (row.Opens)
                    {
                        var step = Rows();
                        for (int s = 0; s < step.Count && s < 6 && walkPresses < AutoTestMain.MaxPressesPerNpc; s++)
                        {
                            if (step[s].Grey) continue;
                            IEnumerator p2 = PressAndWatch(t, s, step[s], 2, windowsOpened);
                            while (p2.MoveNext()) yield return p2.Current;
                            if (lastPress == "closed") { if (!Reopen(t)) yield break; yield return null; break; }
                            // 0.4.1: a second level ("about yourself..." -> name, age, work...): press each of its rows once
                            if (step[s].Opens && lastPress == "silent")
                            {
                                var sub = Rows();
                                for (int u = 0; u < sub.Count && u < 6 && walkPresses < AutoTestMain.MaxPressesPerNpc && abortWhy == null; u++)
                                {
                                    if (sub[u].Grey || sub[u].Opens) continue;
                                    IEnumerator p3 = PressAndWatch(t, u, sub[u], 3, windowsOpened);
                                    while (p3.MoveNext()) yield return p3.Current;
                                    if (lastPress == "closed") { if (!Reopen(t)) yield break; yield return null; break; }
                                    try { Cm.Call("CMTest", "Back"); } catch { }
                                    yield return null;
                                    sub = Rows();
                                }
                                try { Cm.Call("CMTest", "Back"); } catch { }
                                yield return null;
                            }
                            try { Cm.Call("CMTest", "Back"); } catch { }
                            yield return null;
                            step = Rows();
                        }
                    }
                }
            }
            if (abortWhy == null && Cm.M("CMTest", "PressService", 1) != null)
            {
                var sv = ServicesPress(t, windowsOpened, checks, warns);
                while (sv.MoveNext()) { yield return sv.Current; if (abortWhy != null) yield break; }
            }
            checks.Add(walkPresses + " choices pressed");
            if (windowsOpened.Count > 0) checks.Add("windows opened by rows: " + string.Join(", ", windowsOpened.ToArray()));
            if (deadRows > 0) warns.Add(deadRows + " row(s) did nothing when pressed (no line, no rows change, no window)");
            if (emptyAnswers > 0) checks.Add(emptyAnswers + " row(s) changed rows without an NPC line");
        }

        string lastPress, lastOpened; List<string> linesAtClose; bool lastReopened;
        readonly List<string> svcReopenOk = new List<string>(), svcReopenBad = new List<string>();
        readonly List<string> svcDoneOk = new List<string>(), svcDoneBad = new List<string>(), svcFactBad = new List<string>(); int svcFactOk;

        // ServiceAfter (CM 0.62): a full window opened over the talk and closed again -> the NPC comments, unless
        // Web [First:ServiceOutcome] says None for "nothing done" with this kind.
        void CheckServiceComment(TestNpc t, string label, string kind, string window, float waited = 0f, bool reopened = false)
        {
            try
            {
                if (!Convert.ToBoolean(Cm.Get("ConversationModeMain", "ServiceComments"))) return;
                var now = Lines(60);
                // 0.8.1: the comment's own line section (PickedKeys "Service:Done:...") counts; a changed line list only when the
                // talk was not reopened (a reopened talk has a new greeting of its own)
                var donePicks = PickedWith("Service:Done");
                bool newLine = donePicks.Count > 0 || (!reopened && (linesAtClose == null || now.Count != linesAtClose.Count || (now.Count > 0 && linesAtClose.Count > 0 && now[now.Count - 1] != linesAtClose[linesAtClose.Count - 1])));
                object ctx = Ctx();
                string outcome = ctx != null ? WebFirst("ServiceOutcome", ctx, "Done", ToneNow(), kind, V("GoldPaid", 0, "GoldGot", 0, "Items", 0, "Spells", 0, "Gold", GameManager.Instance.PlayerEntity.GoldPieces)) : "?";
                string what = t.Label + " / " + label + " (" + kind + ", " + window + ", outcome " + outcome + ")";
                if (outcome == "None") return;
                what += reopened ? " [talk reopened over the service popup, " + waited.ToString("0.0") + " s]" : "";
                if (newLine) svcDoneOk.Add(what + ": " + Report.OneLine(now.Count > 0 ? now[now.Count - 1] : "", 70));
                else svcDoneBad.Add(what + ": no comment line within " + waited.ToString("0") + " s after the window closed");
                if (reopened) (newLine ? svcReopenOk : svcReopenBad).Add(t.Label + " / " + label + " (" + window + ")");
            }
            catch (Exception e) { svcDoneBad.Add(t.Label + " / " + label + ": check failed " + e.Message); }
        }

        // Every service used with a static NPC is saved once in its learned fact "Services" (quests, join, leave excluded).
        void CheckServicesFact(TestNpc t, List<string> labels, IList list)
        {
            try
            {
                object ctx = Ctx(); if (ctx == null || labels.Count == 0) return;
                string key = KeyOf(ctx); if (key == null || key.StartsWith("M|")) return;
                string f = Fact(key, "Services") ?? "";
                var saved = new List<string>(f.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
                var missing = new List<string>(); var dup = new List<string>();
                foreach (var o in list)
                {
                    string label = Convert.ToString(Cm.GetOn(o, "Label")), kind = Convert.ToString(Cm.GetOn(o, "Kind"));
                    if (!labels.Contains(label) || kind == "Join" || kind == "LeaveGuild" || kind == "Quest") continue;
                    int n = saved.FindAll(s => s == label).Count;
                    if (n == 0) missing.Add(label + " (" + kind + ")"); else if (n > 1) dup.Add(label);
                }
                if (missing.Count == 0 && dup.Count == 0) svcFactOk++;
                else svcFactBad.Add(t.Label + ": saved '" + f + "'" + (missing.Count > 0 ? ", missing " + string.Join(", ", missing.ToArray()) : "") + (dup.Count > 0 ? ", twice " + string.Join(", ", dup.ToArray()) : ""));
            }
            catch (Exception e) { svcFactBad.Add(t.Label + ": check failed " + e.Message); }
        }

        void ServiceCommentReport()
        {
            Report.Section = "Services and service comments";
            if (svcDoneOk.Count + svcDoneBad.Count == 0) Report.Add(R.INFO, "service comments after full windows", "no full service window was opened in this run (talk loop off or no such services)");
            else Report.Add(svcDoneBad.Count == 0 ? R.PASS : R.FAIL, "the NPC comments after a full service window closes ([Service:Done:...])", svcDoneOk.Count + " commented" + (svcDoneBad.Count > 0 ? "; MISSING: " + string.Join(" | ", svcDoneBad.ToArray()) : "") + (svcDoneOk.Count > 0 ? " || e.g. " + string.Join(" | ", svcDoneOk.GetRange(0, Math.Min(4, svcDoneOk.Count)).ToArray()) : ""));
            if (svcReopenOk.Count + svcReopenBad.Count == 0) Report.Add(R.WARN, "the service comment survives the talk reopening over the service popup (CM 0.77.17, waits up to 20 s)", "no full window in this run came back through its service popup: not seen");
            else Report.Add(svcReopenBad.Count == 0 ? R.PASS : R.FAIL, "the service comment survives the talk reopening over the service popup (CM 0.77.17, waits up to 20 s)", svcReopenOk.Count + " commented after the reopen" + (svcReopenBad.Count > 0 ? "; MISSING: " + string.Join(" | ", svcReopenBad.ToArray()) : "") + (svcReopenOk.Count > 0 ? " || " + string.Join(" | ", svcReopenOk.GetRange(0, Math.Min(4, svcReopenOk.Count)).ToArray()) : ""));
            if (svcFactOk + svcFactBad.Count > 0) Report.Add(svcFactBad.Count == 0 ? R.PASS : R.FAIL, "every service used is saved once in the NPC's learned facts (Services)", svcFactOk + " NPC(s) right" + (svcFactBad.Count > 0 ? "; WRONG: " + string.Join(" | ", svcFactBad.ToArray()) : ""));
        }

        // CM 0.77.3+: the open NPC's services (CMTest.Services / PressService), pressed once each in the Normal tone.
        // Full windows (shop, spell maker...) are closed by PressAndWatch; follow-up steps are pressed one level deep.
        // Quest services are skipped (the quest machine is not part of the test's snapshot).
        IEnumerator ServicesPress(TestNpc t, List<string> windowsOpened, List<string> checks, List<string> warns)
        {
            IList list = null;
            try { list = Cm.Call("CMTest", "Services") as IList; } catch (Exception e) { warns.Add("CMTest.Services: " + e.Message); yield break; }
            if (list == null || list.Count == 0) { if (t.Group != null && t.Group.StartsWith("Service")) warns.Add("service NPC lists no services (CMTest.Services empty)"); yield break; }
            try { Cm.Call("CMTest", "SetTone", 1); } catch { }
            yield return null;
            var labels = new List<string>(); var skipped = new List<string>(); var notUsed = new List<string>();
            for (int i = 0; i < list.Count && abortWhy == null; i++)
            {
                IList now = null;
                try { now = Cm.Call("CMTest", "Services") as IList; } catch { }
                if (now == null || i >= now.Count) break;
                object v = now[i];
                string label = Convert.ToString(Cm.GetOn(v, "Label")), kind = Convert.ToString(Cm.GetOn(v, "Kind"));
                bool quest = false; try { quest = Convert.ToBoolean(Cm.GetOn(v, "Quest")); } catch { }
                if (quest) { skipped.Add(label); tree.AppendLine("    - [service] " + label + "  (quest service, skipped)"); continue; }
                int idx = i;
                // 0.8.1 (Builder 2): only a service that runs is "used" (AboutTalk.NoteService in RunService). The NPC can
                // refuse it in the conversation first (ServiceRefusal: members only, no ingredients...), and the sandbox
                // records time-passing services (training, rooms, travel, teleport) instead of running them.
                string refusal = ServiceRefusalFor(idx);
                bool timePass = kind == "Training" || kind == "Room" || kind == "Travel" || kind == "Teleport";
                var row = new RowInfo { Text = "[service] " + label + (string.IsNullOrEmpty(kind) ? "" : " (" + kind + ")") };
                ClearPicked();
                IEnumerator p = PressAndWatch(t, idx, row, 1, windowsOpened, () => Cm.Call("CMTest", "PressService", idx));
                while (p.MoveNext()) yield return p.Current;
                if (refusal != null) notUsed.Add(label + " (refused: " + Report.OneLine(refusal, 50) + ")");
                else if (timePass) notUsed.Add(label + " (sandbox: " + kind + " not run)");
                else labels.Add(label);
                if (lastPress == "closed") { if (!Reopen(t)) { warns.Add("talk ended after service \"" + label + "\" and could not be reopened"); yield break; } yield return null; yield return null; continue; }
                if (lastPress == "silent")
                {
                    // a follow-up step (rooms, training, food...): press its rows once, then back out
                    var step = Rows();
                    for (int s2 = 0; s2 < step.Count && s2 < 4 && abortWhy == null; s2++)
                    {
                        if (step[s2].Grey) continue;
                        IEnumerator p2 = PressAndWatch(t, s2, step[s2], 2, windowsOpened);
                        while (p2.MoveNext()) yield return p2.Current;
                        if (lastPress == "closed") { if (!Reopen(t)) yield break; yield return null; break; }
                        try { Cm.Call("CMTest", "Back"); } catch { }
                        yield return null;
                        step = Rows();
                    }
                }
                if (lastPress == "dead") warns.Add("service \"" + label + "\" did nothing when pressed");
                string opened = lastOpened;
                for (int b = 0; b < 4; b++) { try { Cm.Call("CMTest", "Back"); } catch { } yield return null; }
                // let the NPC's after-service comment (ServiceAfter) arrive before the next press. 0.8.1 (CM 0.77.17): CM waits
                // up to 20 s for the talk with the same NPC to be back on top, so wait up to 22 s for the line.
                float w0 = Time.realtimeSinceStartup, w = w0 + (opened != null ? 22f : 1.2f);
                while (Time.realtimeSinceStartup < w)
                {
                    yield return null;
                    if (PickedWith("Service:Done").Count > 0) { yield return null; break; }
                    if (opened != null && linesAtClose != null && !lastReopened && Time.realtimeSinceStartup - w0 > 0.5f)
                    { var ln = Lines(60); if (ln.Count != linesAtClose.Count || (ln.Count > 0 && linesAtClose.Count > 0 && ln[ln.Count - 1] != linesAtClose[linesAtClose.Count - 1])) break; }
                }
                if (opened != null && lastPress != "closed") CheckServiceComment(t, label, kind, opened, Time.realtimeSinceStartup - w0, lastReopened);
            }
            CheckServicesFact(t, labels, list);
            checks.Add("services used " + labels.Count + "/" + list.Count + (labels.Count > 0 ? ": " + string.Join(", ", labels.ToArray()) : "") + (notUsed.Count > 0 ? "; pressed but not used: " + string.Join(", ", notUsed.ToArray()) : "") + (skipped.Count > 0 ? " (quest services skipped: " + string.Join(", ", skipped.ToArray()) + ")" : ""));
        }

        // CM's own in-conversation refusal for service i of the open talk (null = it would run).
        static string ServiceRefusalFor(int i)
        {
            try
            {
                var all = Cm.Get("ConversationModeMain", "CurrentServices") as IList; if (all == null) return null;
                int n = -1;
                foreach (var e in all)
                {
                    if (e == null || Convert.ToBoolean(Cm.GetOn(e, "FollowUp"))) continue;
                    if (++n != i) continue;
                    object popup = Cm.GetOn(Cm.Main, "servicePopup");
                    return popup == null ? null : Cm.Call("ConversationModeMain", "ServiceRefusal", popup, e) as string;
                }
            }
            catch { }
            return null;
        }

        const float RowsChangedGrace = 0.6f;
        IEnumerator PressAndWatch(TestNpc t, int index, RowInfo row, int depth, List<string> windowsOpened, Func<object> pressAction = null)
        {
            lastPress = "ok"; lastOpened = null;
            walkPresses++;
            pressing = true;
            string beforeRows = Sig(Rows()), beforeLine = NpcLine();
            int errorsBefore = Report.ErrorCount;
            Report.Step = "Live talk / " + t.Label + " / " + row.Text;
            AutoTestMain.Progress(t.Label + ": \"" + Report.OneLine(row.Text, 50) + "\"");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            object ok = null;
            string pressErr = null;
            try { ok = pressAction != null ? pressAction() : Cm.Call("CMTest", "Press", index); }
            catch (Exception e) { pressErr = e.GetType().Name + ": " + e.Message; }
            string result = null;
            float until = Time.realtimeSinceStartup + StepTimeout;
            while (Time.realtimeSinceStartup < until)
            {
                yield return null;
                var top = DaggerfallUI.UIManager.TopWindow;
                if (top is DaggerfallHUD) { result = "talk closed"; lastPress = "closed"; break; }
                if (!(top is DaggerfallTalkWindow))
                {
                    result = "opened " + top.GetType().Name;
                    if (!windowsOpened.Contains(top.GetType().Name)) windowsOpened.Add(top.GetType().Name);
                    yield return null;
                    // close only the window the row opened, back to the talk window
                    lastReopened = false;
                    var talkBefore = openWin;
                    for (int g = 0; g < 4 && !(DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow) && !(DaggerfallUI.UIManager.TopWindow is DaggerfallHUD); g++)
                    {
                        if (g > 0)
                        {
                            // 0.8.1: a full service window returns to its service popup, which CM turns into a conversation again
                            // a moment later (CM-log: ~1.4 s). Give it 4 s before closing the popup.
                            var waitFor = DaggerfallUI.UIManager.TopWindow;
                            for (float u = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < u && DaggerfallUI.UIManager.TopWindow == waitFor; ) yield return null;
                            if (DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow) { lastReopened = true; break; }
                            if (DaggerfallUI.UIManager.TopWindow is DaggerfallHUD) break;
                        }
                        var w = DaggerfallUI.UIManager.TopWindow as DaggerfallPopupWindow;
                        if (w != null) w.CloseWindow(); else DaggerfallUI.UIManager.PopWindow();
                        yield return null;
                    }
                    if (DaggerfallUI.UIManager.TopWindow is DaggerfallTalkWindow && !ReferenceEquals(DaggerfallUI.UIManager.TopWindow, talkBefore)) { lastReopened = true; openWin = DaggerfallUI.UIManager.TopWindow as DaggerfallTalkWindow; }
                    if (DaggerfallUI.UIManager.TopWindow is DaggerfallHUD) lastPress = "closed";
                    lastOpened = top.GetType().Name; linesAtClose = Lines(60); 
                    break;
                }
                string line = NpcLine(), rows = Sig(Rows());
                if (line != beforeLine && !string.IsNullOrEmpty(line)) { result = "NPC: " + Report.OneLine(line, 160); break; }
                if (rows != beforeRows && result == null)
                {
                    // a "..." step: the rows change and usually no NPC line follows; wait only a short grace for one (0.3.5: was the full timeout)
                    result = "rows changed"; lastPress = "silent";
                    float grace = Time.realtimeSinceStartup + RowsChangedGrace;
                    if (grace < until) until = grace;
                }
            }
            pressing = false;
            if (result == null) { result = "nothing happened"; lastPress = "dead"; }
            int newErrors = Report.ErrorCount - errorsBefore;
            string blocked = TakeNotes();
            if (blocked != null) result += " [sandbox blocked: " + blocked + "]";
            tree.Append(new string(' ', 2 + depth * 2)).Append("- ").Append(row.Text).Append(" -> ").Append(result)
                .Append(" (").Append(sw.Elapsed.TotalMilliseconds.ToString("0")).Append(" ms)");
            if (pressErr != null) tree.Append(" PRESS FAILED: ").Append(pressErr);
            if (ok is bool && !(bool)ok) tree.Append(" (Press returned false)");
            if (newErrors > 0) tree.Append("  <<< ").Append(newErrors).Append(" error(s) logged");
            tree.AppendLine();
            if (pressErr != null || newErrors > 0)
                Report.Add(R.FAIL, t.Label + " / \"" + row.Text + "\"", (pressErr ?? "") + (newErrors > 0 ? " " + newErrors + " error/exception log line(s) while handling this choice (see the log section)" : ""));
        }

        // Consequences CM's sandbox recorded instead of applying (CMTest.Notes), counted per kind for the report.
        public static readonly Dictionary<string, int> Blocked = new Dictionary<string, int>();
        static string TakeNotes()
        {
            IList notes = null;
            try { notes = Cm.Get("CMTest", "Notes") as IList; } catch { }
            if (notes == null || notes.Count == 0) return null;
            var l = new List<string>();
            foreach (var n in notes)
            {
                string x = Convert.ToString(n); l.Add(x);
                string k = x.Split(':')[0]; int c; Blocked.TryGetValue(k, out c); Blocked[k] = c + 1;
            }
            notes.Clear();
            return string.Join("; ", l.ToArray());
        }

        // ---------------- Witness reactions (CM 0.76.0 system 8), interior case ----------------
        // A struck in the building -> B reacts once on the next talk (opinion change, Wit = the event's Seq), not again on the
        // second talk, A (the target) gets no witness reaction, a child witness gets its seen-mark.
        DaggerfallTalkWindow openWin;
        bool warmed;   // CM's prewarm (portrait camera, shaders) and DP's portrait preload run ~2.5 s after spawning/transitions
        IEnumerator Open(TestNpc t)
        {
            openWin = null;
            CloseTalkWindows();
            yield return null;
            if (!warmed) { warmed = true; float w = Time.realtimeSinceStartup + 3f; while (Time.realtimeSinceStartup < w) yield return null; }
            Npcs.Click(t.Npc);
            float until = Time.realtimeSinceStartup + OpenTimeout;
            while (Time.realtimeSinceStartup < until)
            {
                yield return null;
                openWin = DaggerfallUI.UIManager.TopWindow as DaggerfallTalkWindow;
                if (openWin != null) break;
            }
            yield return null; yield return null;
            if (openWin != null && !infraDone) { infraDone = true; InfraChecks(); }
        }

        static object CurNpcRec() { object c = Cm.Get("Social", "Current"); return c != null ? Cm.GetOn(c, "Npc") : null; }
        static int RecInt(object rec, string f) { return rec != null ? Convert.ToInt32(Cm.GetOn(rec, f)) : int.MinValue; }

        IEnumerator WitnessScenario()
        {
            Report.Section = "Witness reactions";
            Report.Step = "Witness reactions";
            AutoTestMain.Progress("witness reactions (punch, bystander, child)...", true);
            if (!GameManager.Instance.IsPlayerInsideBuilding) { Report.Add(R.SKIP, "interior witness case", "not inside a building"); yield break; }
            try { if (!Convert.ToBoolean(Cm.Get("Witness", "Enabled"))) { Report.Add(R.SKIP, "witness reactions", "Immersive > WitnessReactions is off in CM"); yield break; } } catch { }
            Report.NotCovered.Add("Witness reactions outside (city-block cells, chances by distance/night): needs the player outdoors in a town; covered only by Witness.TestRun.");
            var a = new TestNpc { Label = "witness victim A", Group = "Witness", Synthetic = true, Faction = 0, Gender = 0 };
            var b = new TestNpc { Label = "witness B", Group = "Witness", Synthetic = true, Faction = 0, Gender = 1 };
            var ch = new TestNpc { Label = "child witness C", Group = "Witness", Synthetic = true, Faction = 514, Gender = 0 };
            foreach (var t in new[] { a, b, ch }) { string err = Npcs.Spawn(t); if (err != null) { Report.Add(R.SKIP, "interior witness case", "spawn failed: " + err); yield break; } }
            yield return null; yield return null;

            // 1. the act: open A, record a landed punch against A (sandbox blocks the damage, the event is stored)
            IEnumerator o = Open(a); while (o.MoveNext()) yield return o.Current;
            if (openWin == null) { Report.Add(R.FAIL, "open talk with A", "no talk window"); yield break; }
            yield return null; yield return null;   // 0.8.1: let the talk start make A's record
            object ctxA = Cm.Get("Social", "Current");
            // 0.8.1: the store keeps a fixed number of events (Trim), so the count can stay the same: compare event order (Seq)
            int before = -1;
            { var l0 = Cm.Get("Events", "Live") as IList; if (l0 != null) foreach (var x in l0) before = Math.Max(before, Convert.ToInt32(Cm.Call("Events", "Seq", x))); }
            int seq = -1; string evInfo = "";
            Report.Check("record a punch on A (Events.Record PunchLaugh, Hit 1)", () =>
            {
                var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Hit", 1f } };
                Cm.Call("Events", "Record", ctxA, "PunchLaugh", vars);
                var live = Cm.Get("Events", "Live") as IList;
                object ev = null;
                if (live != null) foreach (var x in live) { int sq = Convert.ToInt32(Cm.Call("Events", "Seq", x)); if (sq > before && (ev == null || sq > seq)) { ev = x; seq = sq; } }
                if (ev == null) return "FAIL no event stored (kind map [First:EventKind] PunchLaugh & Hit >= 1 = StruckNpc; A's record " + (Cm.GetOn(ctxA, "Npc") == null ? "missing" : "present") + ", " + (live != null ? live.Count : 0) + " events kept)";
                evInfo = "kind " + Cm.GetOn(ev, "K") + ", sev " + Cm.GetOn(ev, "S") + ", building " + Cm.GetOn(ev, "B") + ", seq " + seq;
                return Convert.ToString(Cm.GetOn(ev, "K")) == "StruckNpc" ? evInfo : "FAIL stored as " + evInfo;
            });
            int aWitBefore = RecInt(CurNpcRec(), "Wit");
            CloseTalkWindows(); yield return null; yield return null;
            if (seq < 0) yield break;

            // 2. B's first talk: one reaction
            o = Open(b); while (o.MoveNext()) yield return o.Current;
            if (openWin == null) { Report.Add(R.FAIL, "open talk with B", "no talk window"); yield break; }
            object rb = CurNpcRec();
            int bOp1 = RecInt(rb, "Opinion"), bWit1 = RecInt(rb, "Wit");
            string line = null; try { object k = Cm.Get("Witness", "curKind"), at = Cm.Get("Witness", "curAtt"); if (k != null) line = k + "/" + at; } catch { }
            Report.Add(bWit1 == seq ? R.PASS : R.FAIL, "B reacts on the first talk", "Wit " + bWit1 + " (event seq " + seq + "), opinion " + bOp1 + " (new NPC, was 0)" + (string.IsNullOrEmpty(line) ? ", no witness reaction picked for a line" : ", reaction " + line));
            if (bWit1 == seq && bOp1 == 0) Report.Add(R.WARN, "B's opinion did not move", "Wit was set but the opinion change was 0 (WitnessDailyCap or personality rows?)");
            CloseTalkWindows(); yield return null; yield return null;

            // 3. B's second talk: no second change
            o = Open(b); while (o.MoveNext()) yield return o.Current;
            object rb2 = CurNpcRec();
            int bOp2 = RecInt(rb2, "Opinion"), bWit2 = RecInt(rb2, "Wit");
            Report.Add(bOp2 == bOp1 && bWit2 == bWit1 ? R.PASS : R.FAIL, "B does not react twice", "opinion " + bOp1 + " -> " + bOp2 + ", Wit " + bWit1 + " -> " + bWit2);
            CloseTalkWindows(); yield return null; yield return null;

            // 4. A (the target) gets no witness reaction
            o = Open(a); while (o.MoveNext()) yield return o.Current;
            int aWit = RecInt(CurNpcRec(), "Wit");
            Report.Add(aWit == aWitBefore && aWit != seq ? R.PASS : R.FAIL, "the target A gets no witness reaction", "A's Wit " + aWitBefore + " -> " + aWit);
            CloseTalkWindows(); yield return null; yield return null;

            // 5. child witness C
            o = Open(ch); while (o.MoveNext()) yield return o.Current;
            if (openWin == null) Report.Add(R.WARN, "child witness C", "no talk window");
            else
            {
                object rc = CurNpcRec();
                Report.Add(RecInt(rc, "Wit") == seq ? R.PASS : R.WARN, "child witness C", "Wit " + RecInt(rc, "Wit") + ", opinion " + RecInt(rc, "Opinion") + " (child clamp and seen-mark detail: Witness.TestRun / Ripple.TestMarkSeen)");
            }
            CloseTalkWindows(); yield return null;
        }

        // ---------------- Area opinion / town gossip (CM 0.76.1 system 9), interior case ----------------
        // Bad acts heard in town push the gossip read down (mood Wary/Hostile), good deeds (donations) push it up; the street
        // nudge stays within +-5 and is 0 for children; a static NPC's disposition gets no area points (only lines); an area
        // line is said at most once per talk and once per NPC per day.
        static float Gossip(object ctx) { return Convert.ToSingle(Cm.Call("AreaOpinion", "Number", ctx, true)); }
        static string GossipMood(object ctx) { object r = Cm.Call("AreaOpinion", "Get", ctx); return Convert.ToString(Cm.GetOn(r, "GossipMood")) + "/" + Convert.ToString(Cm.GetOn(r, "RepMood")); }

        IEnumerator AreaScenario()
        {
            Report.Section = "Area opinion (town gossip)";
            Report.Step = Report.Section;
            AutoTestMain.Progress("town gossip / area opinion...", true);
            try { if (!Convert.ToBoolean(Cm.Get("AreaOpinion", "Enabled"))) { Report.Add(R.SKIP, "area opinion", "Immersive > AreaOpinion is off in CM"); yield break; } } catch { }
            string town = null; try { town = Convert.ToString(Cm.Call("TownTalk", "TownKey")); } catch { }
            if (string.IsNullOrEmpty(town)) { Report.Add(R.SKIP, "area opinion", "not in a town (TownTalk.TownKey is empty): gossip needs a town"); yield break; }
            Report.NotCovered.Add("Area opinion on street NPCs in play (Disposition adds MobileNudge only for mobile NPCs): needs the player outdoors; the nudge function itself is checked here.");
            var d = new TestNpc { Label = "area listener D", Group = "Area", Synthetic = true, Faction = 0, Gender = 1 };
            var ch = new TestNpc { Label = "area child E", Group = "Area", Synthetic = true, Faction = 514, Gender = 0 };
            foreach (var t in new[] { d, ch }) { string err = Npcs.Spawn(t); if (err != null) { Report.Add(R.SKIP, "area opinion", "spawn failed: " + err); yield break; } }
            yield return null; yield return null;

            // child first: its nudge must be 0 whatever the gossip
            IEnumerator o = Open(ch); while (o.MoveNext()) yield return o.Current;
            object childCtx = openWin != null ? Cm.Get("Social", "Current") : null;
            CloseTalkWindows(); yield return null;

            o = Open(d); while (o.MoveNext()) yield return o.Current;
            if (openWin == null) { Report.Add(R.FAIL, "open talk with D", "no talk window"); yield break; }
            object ctx = Cm.Get("Social", "Current");
            float g0 = 0; string m0 = "";
            Report.Check("gossip read before", () => { g0 = Gossip(ctx); m0 = GossipMood(ctx); return "gossip " + g0.ToString("0.0") + ", moods (gossip/region) " + m0 + ", town " + town; });
            // bad acts heard in town
            Report.Check("8 bad acts (Intimidated) heard in town lower the gossip read", () =>
            {
                for (int k = 0; k < 8; k++) Cm.Call("TownTalk", "Record", ctx, "Intimidated", null);
                float g1 = Gossip(ctx); string m1 = GossipMood(ctx);
                gAfterBad = g1;
                if (g1 >= g0) return "FAIL gossip " + g0.ToString("0.0") + " -> " + g1.ToString("0.0") + " (should drop)";
                return (m1.StartsWith("Neutral") ? "WARN gossip mood still Neutral: " : "") + "gossip " + g0.ToString("0.0") + " -> " + g1.ToString("0.0") + ", moods " + m0 + " -> " + m1;
            });
            Report.Check("street NPC nudge stays within -5..0 after bad gossip", () =>
            {
                int n = Convert.ToInt32(Cm.Call("AreaOpinion", "MobileNudge", ctx));
                return n < -5 || n > 0 ? "FAIL MobileNudge " + n : (n == 0 ? "WARN MobileNudge 0 despite bad gossip" : "MobileNudge " + n);
            });
            if (childCtx != null) Report.Check("child gets no street nudge", () => { int n = Convert.ToInt32(Cm.Call("AreaOpinion", "MobileNudge", childCtx)); return n == 0 ? "0" : "FAIL child nudge " + n; });
            Report.Check("static NPC disposition gets no area points", () =>
            {
                var mi = Cm.M("ConversationModeMain", "Disposition", 1);
                if (mi == null) return "SKIP ConversationModeMain.Disposition(out mood) not found";
                object[] a1 = { 0 }; int withArea = Convert.ToInt32(mi.Invoke(null, a1));
                Cm.Set("AreaOpinion", "Enabled", false);
                object[] a2 = { 0 }; int without;
                try { without = Convert.ToInt32(mi.Invoke(null, a2)); } finally { Cm.Set("AreaOpinion", "Enabled", true); }
                return withArea == without ? "disposition " + withArea + " with and without area opinion" : "FAIL static disposition " + without + " -> " + withArea + " when area opinion is on";
            });
            // good deeds: donations
            Report.Check("20 donations heard in town raise the gossip read", () =>
            {
                for (int k = 0; k < 20; k++) Cm.Call("TownTalk", "Record", ctx, "Donation", null);
                float g2 = Gossip(ctx);
                return g2 > gAfterBad ? "gossip " + gAfterBad.ToString("0.0") + " -> " + g2.ToString("0.0") + ", moods " + GossipMood(ctx) : "FAIL gossip " + gAfterBad.ToString("0.0") + " -> " + g2.ToString("0.0") + " (donations should count as good)";
            });
            // one area line per talk / per NPC per day
            Report.Check("area line at most once per talk and per day", () =>
            {
                string first = null; int at = -1;
                for (int k = 0; k < 40 && first == null; k++) { first = Cm.Call("AreaOpinion", "Line", ctx, "Idle") as string; if (first != null) at = k; }
                if (first == null) return "SKIP no area line came in 40 tries (lines pending from the NPC writer, or the chance/mood gave none)";
                for (int k = 0; k < 20; k++) if (Cm.Call("AreaOpinion", "Line", ctx, "Idle") != null) return "FAIL a second area line in the same talk";
                if (childCtx != null) Cm.Call("AreaOpinion", "Line", childCtx, "Greet");   // another talk in between resets the per-talk flag
                for (int k = 0; k < 20; k++) if (Cm.Call("AreaOpinion", "Line", ctx, "Greet") != null) return "FAIL a second area line for the same NPC on the same day";
                return "one line (\"" + Report.OneLine(first, 80) + "\" after " + (at + 1) + " tries), then none in this talk or later today";
            });
            CloseTalkWindows(); yield return null;
        }
        float gAfterBad;

        bool Reopen(TestNpc t)
        {
            if (t.Npc == null) return false;
            try { Npcs.Click(t.Npc); } catch { return false; }
            return true;
        }
    }
}
