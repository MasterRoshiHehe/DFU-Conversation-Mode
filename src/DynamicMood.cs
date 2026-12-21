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
                    break;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] DP mood lookup failed: " + e.Message); }
            if (first || setMood != null) Debug.Log("[ConversationMode] Dialogue mood: DP SetMood " + (setMood != null ? "found" : "not found (needs Dynamic Portraits 1.3.0+)")
                + ", PlayReaction " + (playReaction != null ? "found" : "not found"));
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
