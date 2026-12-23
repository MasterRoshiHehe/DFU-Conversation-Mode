// Conversation Mode: prewarm (v0.23.5, user: "how much of the loading burden can we move to entering
// interior/exterior spaces or loading the game").
//
// Two seconds after a building/dungeon transition or a game load, while only the HUD is up, the work the first
// conversation used to do is done ahead, spread over a few frames:
//   1. PortraitFocus records (all NPCFR JSON files, once per session).
//   2. The scene scan for HUD mods that draw with OnGUI (cached until the next transition).
//   3. The portrait camera + render texture, and one dummy render with a billboard material, per-pixel lights and
//      the world shadow pass, so shaders/variants and the render texture exist before the first talk.
// Each step is timed in Player.log ("Prewarm (...)").

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Serialization;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool PrewarmEnabled = true;   // Window > Prewarm
        const float PrewarmDelay = 2f;
        float prewarmAt = -1f;
        string prewarmWhy;
        bool prewarmRunning, loadHooked;
        // v0.77.0 stale-load guard (SSF idea): a newer transition makes a running prewarm stop at its next frame,
        // so it never finishes work for a scene that is already gone (the new one starts right after).
        int prewarmGen;

        void SchedulePrewarm(string why)
        {
            onGuiCacheAt = -1000f;   // the old scene's components are gone
            prewarmGen++;
            SceneCache.OnTransition(why);   // v0.77.0: scene lists rebuilt in the background
            if (!PrewarmEnabled)
                return;
            prewarmAt = Time.realtimeSinceStartup + PrewarmDelay;
            prewarmWhy = why;
        }

        void HookPrewarm()
        {
            if (loadHooked)
                return;
            loadHooked = true;
            SaveLoadManager.OnLoad += sd => SchedulePrewarm("game loaded");
            SchedulePrewarm("mod started");
        }

        void TickPrewarm()
        {
            HookPrewarm();
            if (prewarmAt < 0f || prewarmRunning || Time.realtimeSinceStartup < prewarmAt)
                return;
            if (activeWindow != null || GameManager.Instance == null || GameManager.Instance.MainCamera == null
                || DaggerfallUI.Instance == null || !(DaggerfallUI.UIManager.TopWindow is DaggerfallWorkshop.Game.UserInterfaceWindows.DaggerfallHUD)
                || GameManager.IsGamePaused)
                return;   // try again next frame
            prewarmAt = -1f;
            StartCoroutine(PrewarmRoutine(prewarmWhy));
        }

        IEnumerator PrewarmRoutine(string why)
        {
            prewarmRunning = true;
            int gen = prewarmGen;
            try
            {
            IEnumerator inner = PrewarmSteps(why, gen);
            while (true)
            {
                bool more;
                try { more = inner.MoveNext(); }
                catch (System.Exception ex) { Debug.LogWarning(LogTag + "Prewarm (" + why + ") failed: " + ex.Message); break; }
                if (!more) break;
                yield return inner.Current;
                if (gen != prewarmGen)
                {
                    if (DebugLogOn) Debug.Log(LogTag + "Prewarm (" + why + ") stopped: a newer transition came first.");
                    break;
                }
            }
            }
            finally { prewarmRunning = false; }
        }

        IEnumerator PrewarmSteps(string why, int gen)
        {
            System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
            double focusMs = 0, hudMs = 0, renderMs = 0;
            try
            {
                if (focusRecords == null)
                {
                    sw.Start();
                    try { LoadFocusRecords(); } catch (System.Exception ex) { Debug.LogWarning(LogTag + "Prewarm: portrait spots: " + ex.Message); }
                    focusMs = sw.Elapsed.TotalMilliseconds;
                }
            }
            finally { }
            yield return null;

            if (activeWindow == null)
            {
                sw.Reset(); sw.Start();
                try { ScanOnGuiMods(); } catch (System.Exception ex) { Debug.LogWarning(LogTag + "Prewarm: HUD scan: " + ex.Message); }
                hudMs = sw.Elapsed.TotalMilliseconds;
            }
            yield return null;

            // v0.23.7: gate each found HUD mod type's OnGUI (one Harmony patch per frame, once per session).
            int gated = 0;
            double gateMs = 0;
            var types = new List<System.Type>();
            foreach (MonoBehaviour mb in onGuiCache)
                if (mb != null && !types.Contains(mb.GetType()) && !HarmonyLoader.IsGuiHandled(mb.GetType())) types.Add(mb.GetType());
            foreach (System.Type t in types)
            {
                if (activeWindow != null) break;
                sw.Reset(); sw.Start();
                if (HarmonyLoader.GateOnGui(t)) gated++;
                gateMs += sw.Elapsed.TotalMilliseconds;
                yield return null;
            }

            // v0.75.0 ripple: the region map (neighbours, region extents) is read once per session here, not mid-talk.
            if (activeWindow == null && PlayerTags.On) { try { Ripple.EnsureMap(); } catch (System.Exception ex) { Debug.LogWarning(LogTag + "Prewarm: region map: " + ex.Message); } yield return null; }

            // v0.67.8: race voice bark clips are built here, one per frame, never in the middle of a talk.
            sw.Reset(); sw.Start();
            int barkFrames = 0;
            while (activeWindow == null && VoiceClick.Mode == 2)
            {
                bool done = true;
                try { done = RaceBarks.PreloadStep(); } catch (System.Exception ex) { Debug.LogWarning(LogTag + "Prewarm: voice barks: " + ex.Message); }
                if (done) break;
                barkFrames++;
                yield return null;
            }
            if (barkFrames > 0) Debug.Log(LogTag + string.Format("Prewarm: {0} voice bark clip(s) built, {1:0.0} ms.", barkFrames, sw.Elapsed.TotalMilliseconds));

            if (activeWindow == null && InWorldPortrait.Enabled)
            {
                Material sample = null;
                StaticNPC npc = SceneCache.FirstStatic();
                if (npc != null)
                    foreach (MeshRenderer r in npc.GetComponentsInChildren<MeshRenderer>(true))
                        if (r.sharedMaterial != null && r.sharedMaterial.mainTexture != null) { sample = r.sharedMaterial; break; }
                if (sample == null)
                {
                    DaggerfallBillboard bb = FindObjectOfType<DaggerfallBillboard>();
                    MeshRenderer r = bb != null ? bb.GetComponent<MeshRenderer>() : null;
                    if (r != null && r.sharedMaterial != null && r.sharedMaterial.mainTexture != null) sample = r.sharedMaterial;
                }
                renderMs = InWorldPortrait.Prewarm(GameManager.Instance.MainCamera, sample);
                yield return null;
                if (activeWindow == null && hideNpcSprite && spriteFade)
                {
                    double fms = WarmFadeShader(sample);   // v0.86.8: no shader compile in the middle of the first zoom-in
                    renderMs += System.Math.Max(0, fms);
                }
            }
            Debug.Log(string.Format(LogTag + "Prewarm ({0}): portrait spots {1:0.0} ms, HUD mod scan {2:0.0} ms ({3} OnGUI components), portrait camera + warm-up render {4:0.0} ms, {5} HUD mod OnGUI gate(s) added in {6:0.0} ms.",
                why, focusMs, hudMs, onGuiCache.Count, renderMs, gated, gateMs));
        }
    }
}
