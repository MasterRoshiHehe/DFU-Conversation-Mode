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
        public static void Mood(string mood, float seconds, string why)
        {
            if (!Enabled) return;
            if (mood == null) mood = "";   // v0.60.9 (audit): neutral is "" for DP
            Find();
            if (setMood == null) return;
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
