// CM Auto Test: the run. Each stage is a coroutine that works a few milliseconds per frame (Safety > MsPerFrame).
// Order: preflight -> snapshot -> assets -> save data -> system self-checks -> Web self-test -> portraits -> live talk
// -> restore + verify -> report.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Utility.ModSupport;
using Debug = UnityEngine.Debug;

namespace CMAutoTest
{
    public static class Slicer
    {
        static readonly Stopwatch sw = new Stopwatch();
        static int frame = -1;
        // True once this frame's budget is spent: the stage should `yield return null`.
        public static bool Over
        {
            get
            {
                if (Time.frameCount != frame) { frame = Time.frameCount; sw.Reset(); sw.Start(); return false; }
                return sw.Elapsed.TotalMilliseconds >= AutoTestMain.SliceMs;
            }
        }
    }

    public partial class Runner : MonoBehaviour
    {
        public bool Running { get; private set; }
        string abortWhy;
        bool restored;
        Snapshot snap;
        Mod cmMod;
        double busyTotal;
        readonly Stopwatch wall = new Stopwatch();

        public void Begin()
        {
            if (Running) return;
            Running = true; abortWhy = null; restored = false; snap = null; busyTotal = 0;
            Report.Reset();
            Report.Capturing = true;
            wall.Reset(); wall.Start();
            AutoTestMain.Hud("started.");
            StartCoroutine(Run());
        }

        public void Abort(string why) { if (Running && abortWhy == null) abortWhy = why; }

        // Called from the save guard: restore right now (the save is about to read the state), then stop.
        public void AbortNow(string why)
        {
            Abort(why);
            RestoreEverything();
        }

        static readonly string[] StageOrder = { "Preflight", "Assets", "Save data", "System self-checks", "Web self-test", "Portraits", "Live talk" };
        IEnumerator Stage(string name, IEnumerator body)
        {
            int n = Array.IndexOf(StageOrder, name) + 1;
            AutoTestMain.Progress("step " + n + "/" + StageOrder.Length + ": " + name + "...", true);
            Report.Section = name;
            Report.Step = name;
            while (abortWhy == null)
            {
                var sw = Stopwatch.StartNew();
                bool more;
                try { more = body.MoveNext(); }
                catch (Exception e)
                {
                    Report.Add(R.FAIL, name + " stage stopped by an exception", e.GetType().Name + ": " + e.Message + " @ " + Report.FirstFrames(e.StackTrace, 3));
                    more = false;
                }
                double ms = sw.Elapsed.TotalMilliseconds;
                Report.Busy(name, ms); busyTotal += ms;
                if (!more) yield break;
                yield return body.Current;
            }
        }

        IEnumerator Run()
        {
            yield return Stage("Preflight", Preflight());
            if (cmMod == null || !Cm.Present) { Finish(); yield break; }
            if (abortWhy == null)
            {
                try { snap = Safety.Take(); Report.Section = "Safety"; Report.Add(R.PASS, "snapshot taken", "CM data " + snap.CmJson.Length + " chars, gold " + snap.Gold + ", " + snap.Reps.Count + " faction reps, god mode was " + (snap.God ? "on" : "off")); }
                catch (Exception e) { Report.Section = "Safety"; Report.Add(R.FAIL, "snapshot failed: test stopped (it never runs without a way back)", e.Message); Finish(); yield break; }
                if (AutoTestMain.GodMode) GameManager.Instance.PlayerEntity.GodMode = true;
                SetSandbox(true);
                HoldWorld(true);
            }
            yield return Stage("Assets", Assets());
            yield return Stage("Save data", SaveData());
            yield return Stage("System self-checks", Systems());
            if (AutoTestMain.SelfTest) yield return Stage("Web self-test", WebSelfTestRun());
            else Report.NotCovered.Add("Web self-test (setting Test > WebSelfTest is off).");
            yield return Stage("Portraits", Portraits());
            yield return Stage("Live talk", LiveTalk());   // 0.5.0: the framework scenarios always run; Test > LiveTalk only adds the NPC walk
            Finish();
        }

        void RestoreEverything()
        {
            if (restored) return;
            restored = true;
            try { CloseTalkWindows(); } catch { }
            try { PutRaceBack(); } catch { }
            try { if (HasDays) Days(0); } catch { }
            SetSandbox(false);
            HoldWorld(false);
            try { Npcs.DespawnAll(); } catch { }
            if (snap == null) return;
            Report.Section = "Safety";
            try { Report.Add(R.INFO, "changes made during the test (before restore)", Safety.Diff(snap)); } catch (Exception e) { Report.Add(R.WARN, "diff failed", e.Message); }
            string err = Safety.Restore(snap);
            if (err.Length > 0) Report.Add(R.FAIL, "restore", err); else Report.Add(R.PASS, "restore", "CM data, gold, health, god mode, crime, legal and faction reputation, building data put back");
            try
            {
                string v = Safety.Verify(snap);
                Report.Add(v.Length == 0 ? R.PASS : R.FAIL, "verify CM data equals the snapshot after restore", v.Length == 0 ? "identical" : v);
                string d = Safety.Diff(snap);
                Report.Add(d == "nothing changed" || !d.Contains("gold") && !d.Contains("rep") && !d.Contains("crime") ? R.PASS : R.FAIL, "verify player state after restore", d);
            }
            catch (Exception e) { Report.Add(R.FAIL, "verify", e.Message); }
        }

        static void SetSandbox(bool on)
        {
            try { Cm.Set("CMTest", "Sandbox", on); if (!on) { var n = Cm.Get("CMTest", "Notes") as System.Collections.IList; if (n != null) n.Clear(); } }
            catch { }   // older CM without CMTest: nothing to switch
        }

        void Finish()
        {
            if (abortWhy != null) { Report.Section = "Safety"; Report.Add(R.WARN, "test stopped early", abortWhy); }
            RestoreEverything();
            try { BuildCoverage(); } catch (Exception e) { Report.Add(R.FAIL, "coverage table", e.Message); }
            Report.Capturing = false;
            AutoTestMain.ClearToggle();
            wall.Stop();
            string header = "CM AUTO TEST REPORT  (CM Auto Test " + AutoTestMain.Version + ")\n"
                + "Started " + Report.Started.ToString("yyyy-MM-dd HH:mm:ss") + ", took " + wall.Elapsed.TotalSeconds.ToString("0") + " s (test work " + (busyTotal / 1000).ToString("0.0") + " s, the rest spread over frames).\n"
                + EnvLine;
            string path;
            Report.Write(header, "End of report. Hand this file to the CM threads for troubleshooting.", out path);
            Running = false;
            AutoTestMain.Progress("DONE", true);
            // a box that pauses the game, so the end can't be missed
            try
            {
                DaggerfallUI.MessageBox(new[] {
                    abortWhy != null ? "CM Auto Test STOPPED early." : "CM Auto Test is DONE.",
                    "",
                    Report.Count(R.PASS) + " pass, " + Report.Count(R.FAIL) + " fail,",
                    Report.Count(R.WARN) + " warn, " + Report.Count(R.SKIP) + " skipped.",
                    "",
                    "Report: CM-AutoTest-latest.txt",
                    "(in the same folder as Player.log)",
                    "",
                    WentOutside ? "You were moved outside the building." : "",
                    "Reload your save now,",
                    "don't save over it." });
            }
            catch (Exception e) { Debug.LogWarning("[CMAutoTest] done box: " + e.Message); }
            AutoTestMain.Hud("DONE: " + Report.Count(R.PASS) + " pass, " + Report.Count(R.FAIL) + " fail, " + Report.Count(R.WARN) + " warn. Report: " + (path ?? "(could not write)"), 15f);
        }

        // ================= Stages =================
        string EnvLine = "";

        IEnumerator Preflight()
        {
            var gm = GameManager.Instance;
            var sb = new StringBuilder();
            sb.Append("DFU ").Append(VersionInfo.DaggerfallUnityVersion).Append(", Unity ").Append(Application.unityVersion);
            cmMod = FindMod("Conversation Mode", "0ee11bf8-892f-4ce1-b17e-8e5e00800385");
            Mod dp = FindMod("Dynamic Portraits", null);
            sb.Append(", CM ").Append(cmMod != null ? cmMod.ModInfo.ModVersion : "MISSING");
            sb.Append(", CMTest hooks API ").Append(Cm.ApiVersion);
            sb.Append(", Dynamic Portraits ").Append(dp != null ? dp.ModInfo.ModVersion + (dp.Enabled ? "" : " (disabled)") : "not installed");
            bool harmony = false;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) try { if (a.GetType("HarmonyLib.Harmony", false) != null) { harmony = true; break; } } catch { }
            sb.Append(", Harmony ").Append(harmony ? "yes" : "no");
            if (cmMod == null) { Report.Add(R.FAIL, "Conversation Mode", "not found or not enabled: nothing to test"); EnvLine = sb.ToString(); yield break; }
            if (!Cm.Present) { Report.Add(R.FAIL, "Conversation Mode assembly", "CM is listed but its code is not loaded (ConversationModeMain type missing)"); EnvLine = sb.ToString(); yield break; }
            Report.Add(R.PASS, "Conversation Mode found", cmMod.ModInfo.ModVersion + (Cm.Main != null ? ", running" : ", but ConversationModeMain.Instance is null"));
            if (Cm.Main == null) Report.Add(R.FAIL, "ConversationModeMain.Instance", "null: CM did not start");
            Report.Add(Cm.ApiVersion >= 6 ? R.PASS : R.WARN, "CMTest hooks (this Auto Test targets CM 0.77.20, API 6)", Cm.ApiVersion >= 6 ? "API " + Cm.ApiVersion : Cm.ApiVersion > 0 ? "API " + Cm.ApiVersion + " is older than the target: checks that need API 5-6 (Ask, Npcs, Record, ForceRoll, ShowLower, SetLowerTags, PortraitState, MouthState) fall back or SKIP" : "not in this CM build: the talk-window walk and on-demand Web self-test are skipped");
            // where the test runs
            string where = gm.IsPlayerInsideBuilding ? "building " + gm.PlayerEnterExit.BuildingDiscoveryData.buildingType + " (quality " + gm.PlayerEnterExit.BuildingDiscoveryData.quality + ", faction " + gm.PlayerEnterExit.BuildingDiscoveryData.factionID + ")"
                : gm.IsPlayerInsideDungeon ? "dungeon" : "outside";
            sb.Append("\nPlace: ").Append(gm.PlayerGPS.CurrentLocation.Name).Append(", region ").Append(gm.PlayerGPS.CurrentRegionName).Append(", ").Append(where);
            sb.Append(". Player level ").Append(gm.PlayerEntity.Level).Append(", ").Append(gm.PlayerEntity.Race).Append(" ").Append(gm.PlayerEntity.Gender);
            // load order (helps with tester reports)
            var mods = ModManager.Instance.GetAllMods();
            var ml = new StringBuilder();
            int on = 0;
            foreach (var m in mods) if (m.Enabled) { on++; ml.Append(on > 1 ? ", " : "").Append(m.Title).Append(" ").Append(m.ModInfo.ModVersion); }
            sb.Append("\nMods enabled (load order, ").Append(on).Append("): ").Append(ml);
            EnvLine = sb.ToString();
            // CM settings that change what runs
            object main = Cm.Main;
            if (main != null)
                foreach (string f in new[] { "mode", "debugLog", "absorbServices", "absorbNpcMenus", "alwaysTalk" })
                    try { Report.Add(R.INFO, "CM setting " + f, Convert.ToString(Cm.GetOn(main, f))); } catch { }
            yield return null;
        }

        static Mod FindMod(string title, string guid)
        {
            Mod m = null;
            try { if (guid != null) m = ModManager.Instance.GetModFromGUID(guid); } catch { }
            if (m == null) try { m = ModManager.Instance.GetMod(title); } catch { }
            if (m == null)
                foreach (var x in ModManager.Instance.GetAllMods()) if (x.Title != null && x.Title.Equals(title, StringComparison.OrdinalIgnoreCase)) { m = x; break; }
            return m != null && m.Enabled ? m : null;
        }
    }
}
