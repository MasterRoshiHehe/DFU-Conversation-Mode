// Conversation Mode v0.51.0: recognition greetings (user, 2026-12-17; spec research/social-minigame-ideas.md section AE).
// An NPC the player has met before may greet them as someone it knows. Only the first greeting of a conversation,
// never the player's name (no NPC knows it yet). Who recognises whom, how well, and how often is all Web.txt:
//   [First:Recognition]      band: Stranger (no recognition) | Unsure | Seen | Familiar | Regular
//   [First:RecognitionWhen]  time away: Today | Recent | Long
//   [Sum:RecognitionChance]  the chance a band other than Stranger is voiced this time
//   [Sum:RecognitionWhenChance] the chance the time-away lines are used
// Own numbers for those tables: MetBefore (meetings before this one), DaysAway (days since the last one, at most 60).
// Lines: RecognitionLines.txt [Recognize:<Band>(:<When>)(:<Mood>)] + the usual variant suffixes (EyesUpHere.PickLine).
// Setting Immersive > Recognition.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class Recognition
    {
        public static bool Enabled = true;   // Immersive > Recognition
        static Dictionary<string, List<string>> lines;
        static bool Log { get { return ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn; } }   // v0.74.0: hidden values, tester log only

        // Fallbacks until the writer's file is bundled (one per band, neutral, event-free, no name).
        static readonly Dictionary<string, string> Fallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Unsure", "Have we met? You look familiar." },
            { "Seen", "Oh, it's you again." },
            { "Familiar", "Back again, I see." },
            { "Regular", "There you are again. What is it this time?" },
        };

        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "RecognitionLines.txt");
            List<string> cur = null;
            int n = 0;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    if (!lines.TryGetValue(k, out cur)) { cur = new List<string>(); lines[k] = cur; }
                    continue;
                }
                if (cur != null) { cur.Add(l); n++; }
            }
            Debug.Log("[ConversationMode] Recognition: " + n + " lines in " + lines.Count + " sections.");
        }

        // The greeting of a willing NPC the player has met before, or null (the normal greeting is used).
        public static string Greeting(TalkManager tm, int mood)
        {
            if (!Enabled || !Social.Enabled || tm == null) return null;
            try
            {
                SocialNpcRecord r = Social.Record(tm, false);
                // Street NPCs are conversation-only: no memory of earlier meetings.
                if (r == null || !r.Met || r.TimesMet < 1 || r.Key == null || r.Key.StartsWith("M|")) return null;
                var c = new SocialContext { Tm = tm, Npc = r };
                Social.FillContext(c, tm);
                int m2;
                c.Disposition = ConversationModeMain.Disposition(out m2);
                int today = Social.Today();
                // v0.74.0: the time away as it was when this talk opened (the opinion decay had already moved LastDay to
                // today, so DaysAway was always 0 and the time-away lines never fired)
                int away = NpcDisposition.AwayDays(r, today);
                int days = r.LastDay > 0 ? Mathf.Clamp(away, 0, 60) : 60;
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "MetBefore", r.TimesMet }, { "DaysAway", days }, { "AwayDays", away } };
                // v0.74.0 system 7: a bonded NPC back after a week or more greets the player as someone it missed
                string tier = LongMemory.AbsenceTier(c, away);
                if (tier != "None")
                {
                    string al = LongMemory.AwayLine(c, tier, mood, away);
                    if (al != null) { if (Log) Debug.Log("[ConversationMode] Recognition: " + r.Key + " absence " + tier + " (" + away + " days)."); return al; }
                }
                string band = Web.FirstWord("Recognition", c, "Stranger", null, -1, null, v) ?? "Stranger";
                if (band.Equals("Stranger", StringComparison.OrdinalIgnoreCase))
                {
                    if (Log) Debug.Log("[ConversationMode] Recognition: " + r.Key + " met " + r.TimesMet + "x, " + days + " day(s) away -> stranger.");
                    return null;
                }
                float chance = Web.Sum("RecognitionChance", c, 0f, Web.NoBuiltIn, v);
                float roll = SocialActs.Seeded(r.Key, today, r.TimesMet + 7);
                if (roll >= chance)
                {
                    if (Log) Debug.Log(string.Format("[ConversationMode] Recognition: {0} {1} (met {2}x, {3} day(s) away), not voiced (roll {4:0.00} >= {5:0.00}).", r.Key, band, r.TimesMet, days, roll, chance));
                    return null;
                }
                string when = Web.FirstWord("RecognitionWhen", c, null, null, -1, null, v);
                // The time-away lines are one flavour among others: [Sum:RecognitionWhenChance] (else Band:Mood with its
                // race / social / children variants).
                if (when != null && SocialActs.Roll(c, "recogwhen") >= Web.Sum("RecognitionWhenChance", c, 0f, Web.NoBuiltIn, v)) when = null;
                string m = mood < 0 ? "Angry" : mood > 0 ? "Happy" : "Neutral";
                var kinds = new List<string>();
                if (!string.IsNullOrEmpty(when)) { kinds.Add("Recognize:" + band + ":" + when + ":" + m); kinds.Add("Recognize:" + band + ":" + when); }
                kinds.Add("Recognize:" + band + ":" + m);
                kinds.Add("Recognize:" + band);
                string line = null;
                foreach (string k in kinds)
                {
                    line = EyesUpHere.PickLine(lines, c, k);
                    if (line != null) break;
                }
                if (line == null)
                {
                    string fb;
                    if (!Fallback.TryGetValue(band, out fb)) return null;
                    line = RefusalLines.PlayerTokens(fb);
                }
                if (Log) Debug.Log(string.Format("[ConversationMode] Recognition: {0} {1}{2}, {3} (met {4}x, {5} day(s) away, roll {6:0.00} < {7:0.00}).", r.Key, band, when != null ? "/" + when : "", m, r.TimesMet, days, roll, chance));
                return line;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Recognition: " + e.Message); return null; }
        }
    }
}
