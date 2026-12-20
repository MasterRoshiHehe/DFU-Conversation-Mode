// CM Auto Test: companion mod for Conversation Mode. Tick Test > RunTest in the mod settings and close them: 10 seconds
// after the game is running again (inside a building) the test starts by itself, goes through CM's systems, assets,
// talk windows and save data, puts everything back, writes CM-AutoTest-<time>.txt next to Player.log and unticks RunTest.
// The game is never saved by the test. Press End to stop a running test (everything is restored and a partial report written).
using System;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Serialization;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility.ModSupport;
using DaggerfallWorkshop.Game.Utility.ModSupport.ModSettings;

namespace CMAutoTest
{
    public class AutoTestMain : MonoBehaviour
    {
        public const string Version = "0.5.0";
        public static Mod mod;
        public static AutoTestMain Instance;

        // settings
        public static bool Armed, LiveTalk = true, RoomNpcs = true, FactionNpcs = true, ServiceNpcs = true, SelfTest = true, RequireInside = true, GodMode = true, Outdoor = true;
        public static int SliceMs = 6, MaxPressesPerNpc = 25, MaxMinutes = 20;

        public bool Running { get { return runner != null && runner.Running; } }
        Runner runner;
        float calmSince = -1f, nextNag;

        [Invoke(StateManager.StateTypes.Start, 0)]
        public static void Init(InitParams p)
        {
            mod = p.Mod;
            var go = new GameObject("CMAutoTest");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<AutoTestMain>();
            Instance.runner = go.AddComponent<Runner>();
            mod.LoadSettingsCallback = Instance.LoadSettings;
            mod.LoadSettings();
            Application.logMessageReceivedThreaded += Report.OnLog;
            SaveLoadManager.OnStartLoad += d => { if (Instance.Running) Instance.runner.Abort("a save started loading"); };
            SaveGuard.Install();
            mod.IsReady = true;
            Debug.Log("[CMAutoTest] " + Version + " ready. Tick Test > RunTest in the mod settings to run the Conversation Mode test.");
        }

        void LoadSettings(ModSettings s, ModSettingsChange change)
        {
            Armed = s.GetBool("Test", "RunTest");
            LiveTalk = s.GetBool("Test", "LiveTalk");
            RoomNpcs = s.GetBool("Test", "RoomNpcs");
            FactionNpcs = s.GetBool("Test", "FactionNpcs");
            ServiceNpcs = s.GetBool("Test", "ServiceNpcs");
            SelfTest = s.GetBool("Test", "WebSelfTest");
            try { Outdoor = s.GetBool("Test", "Outdoor"); } catch { Outdoor = true; }
            MaxPressesPerNpc = s.GetInt("Test", "MaxChoicesPerNpc");
            MaxMinutes = s.GetInt("Test", "MaxMinutes");
            RequireInside = s.GetBool("Safety", "RequireInside");
            GodMode = s.GetBool("Safety", "GodMode");
            SliceMs = s.GetInt("Safety", "MsPerFrame");
            calmSince = -1f;
        }

        // Unticks RunTest in the saved settings (so it runs once per tick).
        public static void ClearToggle()
        {
            Armed = false;
            try
            {
                var d = ModSettingsData.Make(mod);
                d.LoadLocalValues();
                ToggleKey k;
                if (d.TryGetKey<ToggleKey>("Test", "RunTest", out k)) { k.Value = false; d.Save(); }
            }
            catch (Exception e) { Debug.LogWarning("[CMAutoTest] could not untick RunTest: " + e.Message); }
        }

        public static void Hud(string msg, float seconds = 4f)
        {
            try { DaggerfallUI.AddHUDText("CM Auto Test: " + msg, seconds); } catch { }
            Debug.Log("[CMAutoTest] " + msg);
        }

        // Live progress on the HUD message line (throttled so the line doesn't flood; stage changes always show).
        static float nextProgress;
        static string lastProgress;
        public static void Progress(string msg, bool force = false)
        {
            if (msg == lastProgress) return;
            if (!force && Time.unscaledTime < nextProgress) return;
            nextProgress = Time.unscaledTime + 1.5f;
            lastProgress = msg;
            try { DaggerfallUI.AddHUDText("CM test: " + msg, 2f); } catch { }
        }

        static bool GameRunning
        {
            get
            {
                var gm = GameManager.Instance;
                return gm != null && gm.PlayerEntity != null && DaggerfallUI.UIManager != null && DaggerfallUI.UIManager.TopWindow is DaggerfallHUD
                    && !GameManager.IsGamePaused && !SaveLoadManager.Instance.LoadInProgress && gm.StateManager.CurrentState == StateManager.StateTypes.Game;
            }
        }

        void Update()
        {
            if (Running)
            {
                Report.Frame(Time.unscaledDeltaTime * 1000.0);
                if (Input.GetKeyDown(KeyCode.End)) runner.Abort("End key pressed");
                return;
            }
            if (!Armed) { calmSince = -1f; return; }
            if (!GameRunning) { calmSince = -1f; return; }
            if (RequireInside && !GameManager.Instance.IsPlayerInsideBuilding)
            {
                calmSince = -1f;
                if (Time.unscaledTime >= nextNag) { nextNag = Time.unscaledTime + 20f; Hud("waiting: step inside a building to start the test (Safety > RequireInside)."); }
                return;
            }
            if (calmSince < 0f) { calmSince = Time.unscaledTime; Hud("starts in 10 seconds. Don't touch anything; press End to stop it."); }
            if (Time.unscaledTime - calmSince < 10f) return;
            calmSince = -1f;
            ClearToggle();   // unticked at the start too: a crash mid-test never loops the test on the next load
            runner.Begin();
        }
    }

    // A save while the test runs (quick save key, other mods) first gets everything put back, then the test stops.
    public static class SaveGuard
    {
        public static bool Installed;
        public static void Install()
        {
            try
            {
                Assembly h = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    try { if (asm.GetType("HarmonyLib.Harmony", false) != null) { h = asm; break; } } catch { }
                if (h == null) { Debug.Log("[CMAutoTest] Harmony not loaded: no save guard (don't save while the test runs)."); return; }
                var target = typeof(SerializablePlayer).GetMethod("GetSaveData", BindingFlags.Instance | BindingFlags.Public);
                var harmony = Activator.CreateInstance(h.GetType("HarmonyLib.Harmony"), "cm.autotest.saveguard");
                var hm = Activator.CreateInstance(h.GetType("HarmonyLib.HarmonyMethod"), typeof(SaveGuard).GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public));
                foreach (var m in harmony.GetType().GetMethods())
                {
                    if (m.Name != "Patch") continue;
                    var ps = m.GetParameters();
                    if (ps.Length < 2 || ps[0].ParameterType != typeof(MethodBase)) continue;
                    var args = new object[ps.Length];
                    args[0] = target; args[1] = hm;
                    m.Invoke(harmony, args);
                    Installed = true;
                    break;
                }
                Debug.Log("[CMAutoTest] save guard " + (Installed ? "installed." : "not installed (Harmony.Patch not found)."));
            }
            catch (Exception e) { Debug.LogWarning("[CMAutoTest] save guard failed: " + e.Message); }
        }

        public static void Prefix()
        {
            var i = AutoTestMain.Instance;
            if (i != null && i.Running) i.GetComponent<Runner>().AbortNow("the game was saved while the test ran (everything was put back before the save)");
        }
    }
}
