// Portrait mood from the dialogue: reflection calls into Dynamic Portraits 1.3.0+ (SetMood / PlayReaction).
// Without DP, or with an older DP, every call is a silent no-op.
using System;
using System.Reflection;
using UnityEngine;

namespace ConversationMode
{
    public static class DpMood
    {
        public static bool Enabled = true;   // setting Mood > DialogueMood
        static bool searched;
        static float retryAt;
        static MethodInfo setMood, playReaction;
        static MethodInfo setLowerPose;                    // v0.92.0 Lower pose (DP 1.11.0, LowerPoseApiVersion 1)
        static MethodInfo setAnimPaused;                   // v0.99.26: DP 1.14.0 SetAnimationPaused(bool), the touch holds the frame loop
        static MethodInfo clearMood, setRestMood;          // v0.87.0 face engine: ClearMood (API 1), SetRestMood (DP 1.10.0, API 2)
        static System.Reflection.FieldInfo rollSerial, rollWin, rollLos;   // DP 1.10.0: answer-roll counters while CM owns the face

        static void Find()
        {
            // v0.60.9 (audit): DP's assembly may load after the first call; retry every 10 s until found
            if (searched && (setMood != null || Time.realtimeSinceStartup < retryAt)) return;
            bool first = !searched;
            searched = true;
            retryAt = Time.realtimeSinceStartup + 10f;
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType("DynamicPortraits.DynamicPortraitsMain", false);
                    if (t == null) continue;
                    setMood = t.GetMethod("SetMood", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string), typeof(float) }, null);
                    playReaction = t.GetMethod("PlayReaction", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                    clearMood = t.GetMethod("ClearMood", BindingFlags.Static | BindingFlags.Public, null, Type.EmptyTypes, null);
                    setRestMood = t.GetMethod("SetRestMood", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                    setLowerPose = t.GetMethod("SetLowerPose", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                    setAnimPaused = t.GetMethod("SetAnimationPaused", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(bool) }, null);
                    rollSerial = t.GetField("RollSerial", BindingFlags.Static | BindingFlags.Public);
                    rollWin = t.GetField("RollWinStreak", BindingFlags.Static | BindingFlags.Public);
                    rollLos = t.GetField("RollLosStreak", BindingFlags.Static | BindingFlags.Public);
                    break;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP mood lookup failed: " + e.Message); }
            if (first || setMood != null) Debug.Log("[ConversationMode] Dialogue mood: DP SetMood " + (setMood != null ? "found" : "not found (needs Dynamic Portraits 1.3.0+)")
                + ", PlayReaction " + (playReaction != null ? "found" : "not found") + ", face owner " + (setRestMood != null ? "found" : "not found (needs Dynamic Portraits 1.10.0+)"));
        }

        // mood: "Ang" | "Hap" | "" (neutral); seconds <= 0 = until the window closes.
        // v0.77.17 (CM Auto Test run 3: a dismissal's lasting angry face went neutral 5 s later): a timed mood that equals the
        // lasting mood already set in this talk is skipped, so its timer can't end the lasting one. Memory only, per talk.
        static object lastingTalk;
        static string lastingMood;

        // v0.84.0: the lasting mood set in this talk (null = none), so a feature can put its own face on and take it off again
        internal static string Lasting { get { return ReferenceEquals(Social.Current, lastingTalk) ? lastingMood : null; } }

        public static void Mood(string mood, float seconds, string why)
        {
            SubtitleStyle.NoteFace(mood);   // v0.83.0: the line's face mood for the subtitle style (works without DP too)
            if (!Enabled) return;
            if (mood == null) mood = "";   // v0.60.9 (audit): neutral is "" for DP
            Find();
            if (setMood == null) return;
            object talk = Social.Current;
            if (!ReferenceEquals(talk, lastingTalk)) { lastingTalk = talk; lastingMood = null; }
            if (seconds <= 0f) lastingMood = mood.Length > 0 ? mood : null;
            else if (lastingMood != null && mood == lastingMood)
            {
                Debug.Log("[ConversationMode] Mood " + mood + " " + seconds + "s (" + why + ") kept as the lasting " + mood + ".");
                return;
            }
            Debug.Log("[ConversationMode] Mood " + mood + " " + seconds + "s (" + why + ")");
            try { setMood.Invoke(null, new object[] { mood, seconds }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP SetMood failed: " + e.Message); }
        }

        // ---------------- v0.87.0 face engine (Face.cs) ----------------
        internal static bool OwnerApi { get { Find(); return setRestMood != null; } }

        // The shown face as a lasting DP override ("Ang" | "Hap" | "" neutral); Face.cs times it itself.
        internal static void Push(string mood)
        {
            SubtitleStyle.NoteFace(mood);
            if (!Enabled) return;
            Find();
            if (setMood == null) return;
            try { setMood.Invoke(null, new object[] { mood ?? "", 0f }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP SetMood failed: " + e.Message); }
        }

        // Back to the rest face: DP's reputation read (or the rest set with SetRest on DP 1.10.0+).
        internal static void Clear(string why)
        {
            SubtitleStyle.NoteFace(null);
            if (!Enabled) return;
            Find();
            if (clearMood == null) { if (setMood != null) Push(""); return; }
            Debug.Log("[ConversationMode] Mood back to rest (" + why + ")");
            try { clearMood.Invoke(null, null); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP ClearMood failed: " + e.Message); }
        }

        // DP 1.10.0+: the face DP shows when no override is set ("rep" = DP's reputation read, CM still owns the talk;
        // null = DP decides on its own again). No-op on older DP.
        internal static void SetRest(string mood)
        {
            if (!Enabled && mood != null) return;
            Find();
            if (setRestMood == null) return;
            try { setRestMood.Invoke(null, new object[] { mood }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP SetRestMood failed: " + e.Message); }
        }

        // v0.92.0: DP 1.11.0+ Lower pose ("Normal" | "Show" | "Cover"; null = the Low files follow the mood again). No-op on older DP.
        internal static bool LowerPoseApi { get { Find(); return setLowerPose != null; } }
        internal static void SetLowerPose(string pose)
        {
            Find();
            if (setLowerPose == null) return;
            try { setLowerPose.Invoke(null, new object[] { pose }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP SetLowerPose failed: " + e.Message); }
        }

        // v0.99.26 (user 12-23: "when groping, if the portrait is animated, make sure the animation is paused the second the touch
        // is initiated"): DP 1.14.0+ holds its frame loop while a touch runs. Not gated by the mood setting (it is no face change).
        // No-op on older DP. DP also lets go by itself once the talk window closes.
        internal static bool AnimPauseApi { get { Find(); return setAnimPaused != null; } }
        // no own "already sent" memory: DP lets go by itself when the talk closes, and DP ignores repeats
        internal static void SetAnimationPaused(bool paused)
        {
            Find();
            if (setAnimPaused == null) return;
            try { setAnimPaused.Invoke(null, new object[] { paused }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP SetAnimationPaused failed: " + e.Message); }
        }

        // DP 1.10.0+: answer rolls counted while CM owns the face (-1 = no counters).
        internal static int RollSerial()
        {
            if (!Enabled) return -1;
            Find();
            try { return rollSerial != null ? (int)rollSerial.GetValue(null) : -1; } catch { return -1; }
        }
        internal static void RollStreaks(out int win, out int los)
        {
            win = los = 0;
            try { if (rollWin != null) win = (int)rollWin.GetValue(null); if (rollLos != null) los = (int)rollLos.GetValue(null); } catch { }
        }

        public static void React(string kind, string why)
        {
            if (!Enabled) return;
            Find();
            if (playReaction == null) return;
            Debug.Log("[ConversationMode] Reaction " + kind + " (" + why + ")");
            try { playReaction.Invoke(null, new object[] { kind }); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP PlayReaction failed: " + e.Message); }
        }
    }
}
