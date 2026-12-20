// Scene cache (v0.77.0, user 2026-12-20: "scans run right after door transitions, then only slowly. That matches
// your perf rules."; idea from Sprite Sound Framework - Reverberated, SpriteSound_DFUIntegration).
//
// CM used to search the whole scene (FindObjectsOfType) when a talk opened and about once a second while talking:
// lights for the portrait lighting, static NPCs for witnesses, billboards for the posed view. Now the lists are
// built in the background instead:
//   - after a door transition, a game load or the mod's start: 16 scans, 0.5 s apart (things appear over a few
//     frames after a transition), one kind of object per frame so no frame does more than one search;
//   - then slowly: lights every 5 s everywhere (a light spell can come up any time); static NPCs every 5 s and
//     billboards every 15 s only outside small buildings (towns and dungeons stream in as the player moves;
//     a small building loads everything at once);
//   - never while a talk is open (the game is paused, the lists stay as they are).
// Readers get the cached array; a kind that was never scanned for this scene is scanned once on the spot.
// Entries can be destroyed objects (null): every reader checks. Nothing is saved.
using System.Diagnostics;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using Debug = UnityEngine.Debug;

namespace ConversationMode
{
    public static class SceneCache
    {
        const int BurstScans = 16;
        const float BurstGap = 0.5f, SlowGap = 5f;
        const int BillboardEvery = 3;   // slow rounds (x 5 s)

        static StaticNPC[] statics = new StaticNPC[0];
        static Light[] lights = new Light[0];
        static Billboard[] billboards = new Billboard[0];
        static bool haveStatics, haveLights, haveBillboards;
        static int burstLeft, step, slowRound;
        static float nextScan = -1f;
        static string why;
        static double burstWorstMs;
        public static int Scans { get; private set; }

        static bool Log { get { return ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn; } }

        // A door transition, a game load or the mod's start: the old lists are gone, scan fast for a while.
        public static void OnTransition(string reason)
        {
            haveStatics = haveLights = haveBillboards = false;
            statics = new StaticNPC[0];
            lights = new Light[0];
            billboards = new Billboard[0];
            burstLeft = BurstScans;
            step = 0;
            burstWorstMs = 0;
            why = reason;
            nextScan = Time.realtimeSinceStartup + BurstGap;
            HarmonyLoader.Guard.CheckSoon(1f);   // another mod may patch on load
        }

        public static StaticNPC[] Statics() { if (!haveStatics) ScanStatics(); return statics; }
        public static Light[] Lights() { if (!haveLights) ScanLights(); return lights; }
        public static Billboard[] Billboards() { if (!haveBillboards) ScanBillboards(); return billboards; }

        public static StaticNPC FirstStatic()
        {
            foreach (StaticNPC s in Statics()) if (s != null) return s;
            return null;
        }

        static double ScanStatics() { var sw = Stopwatch.StartNew(); statics = Object.FindObjectsOfType<StaticNPC>(); haveStatics = true; Scans++; return sw.Elapsed.TotalMilliseconds; }
        static double ScanLights() { var sw = Stopwatch.StartNew(); lights = Object.FindObjectsOfType<Light>(); haveLights = true; Scans++; return sw.Elapsed.TotalMilliseconds; }
        static double ScanBillboards() { var sw = Stopwatch.StartNew(); billboards = Object.FindObjectsOfType<Billboard>(); haveBillboards = true; Scans++; return sw.Elapsed.TotalMilliseconds; }

        static bool InSmallBuilding()
        {
            GameManager gm = GameManager.Instance;
            return gm != null && gm.IsPlayerInside && !gm.IsPlayerInsideDungeon && !gm.IsPlayerInsideCastle;
        }

        // Every frame from the main Update. At most one search per frame.
        public static void Tick(bool talking)
        {
            if (talking || nextScan < 0f || Time.realtimeSinceStartup < nextScan) return;
            if (GameManager.Instance == null || !GameManager.Instance.IsPlayingGame()) return;
            bool burst = burstLeft > 0;
            bool small = InSmallBuilding();
            double ms = 0;
            try
            {
                if (step == 0) ms = ScanLights();
                else if (step == 1) { if (burst || !small) ms = ScanStatics(); }
                else if (burst || (!small && slowRound % BillboardEvery == 0)) ms = ScanBillboards();
            }
            catch (System.Exception e) { Debug.LogWarning("[ConversationMode] Scene scan failed: " + e.Message); }
            if (ms > burstWorstMs) burstWorstMs = ms;
            step++;
            if (step < 3) return;   // the next kind on the next frame
            step = 0;
            if (burst)
            {
                burstLeft--;
                if (burstLeft == 0 && Log)
                    Debug.Log(string.Format("[ConversationMode] Scene scans after {0}: {1} static NPC(s), {2} light(s), {3} billboard(s); worst scan {4:0.00} ms.",
                        why, statics.Length, lights.Length, billboards.Length, burstWorstMs));
            }
            else slowRound++;
            nextScan = Time.realtimeSinceStartup + (burstLeft > 0 ? BurstGap : SlowGap);
        }

        // Self-test: the cache holds what a live search finds (scanned again first, so it is current).
        public static string TestRun()
        {
            int live = Object.FindObjectsOfType<StaticNPC>().Length;
            ScanStatics();
            if (statics.Length != live) return "FAIL statics " + statics.Length + " cached vs " + live + " live";
            int liveLights = Object.FindObjectsOfType<Light>().Length;
            ScanLights();
            if (lights.Length != liveLights) return "FAIL lights " + lights.Length + " cached vs " + liveLights + " live";
            return "ok";
        }
    }
}
