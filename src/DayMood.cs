// Conversation Mode - daily / time-of-day mood (v0.79.0, user go 2026-12-20 21:12, backlog row 8).
// A hidden offset of at most +-10, seeded per NPC per day (record key + day) and shaped by archetype, social group and
// time of day (Web.txt [Sum:DayMood]), with a mood word (Web.txt [First:DayMoodWord]: Grumpy / Cheerful / Hurried /
// Tired, None most days). Never added to the shown disposition, never stored in opinion, nothing saved.
// What it does:
//   - Web number DayMood (any table) and condition DayMood:<Word> / TimeOfDay:<Dawn|Day|Evening|Night>;
//     [Sum:ActOdds] has a DayMood row (second chances).
//   - a short aside before the greeting (DayMoodLines.txt [DayMood:<Word>:<Time>] / [DayMood:<Word>], days without a
//     word: SocialLines.txt [Mood:<Time>]) on a [Sum:DayMoodAsideChance] roll, at most once per NPC per day.
//   - line variant step "DayMood:<Word>" (Web.txt [List:LineVariants]) for every other line file; never for children.
// Children: their aside comes only from sections ending ":Children". Setting Immersive > DayMood.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class DayMood
    {
        public static bool Enabled = true;   // Immersive > DayMood
        static Dictionary<string, List<string>> lines;

        // memory only: today's value per NPC key (cleared with the day / on load), and who already spoke its aside today
        internal struct Entry { public int Day, Hour; public float Value; public string Word; }
        internal static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();
        internal static readonly HashSet<string> spoke = new HashSet<string>();
        static int spokeDay = int.MinValue;
        static bool busy;   // no re-entry while the Web tables run

        public static void Reset() { cache.Clear(); spoke.Clear(); spokeDay = int.MinValue; }

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "DayMoodLines.txt") + "\n" + RefusalLines.ReadLines(mod, "SocialLines.txt");
            if (string.IsNullOrEmpty(text)) return;
            List<string> cur = null;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    // only the mood sections (SocialLines.txt holds the social acts too)
                    if (k.StartsWith("DayMood:", StringComparison.OrdinalIgnoreCase) || k.StartsWith("Mood:", StringComparison.OrdinalIgnoreCase))
                    { if (!lines.TryGetValue(k, out cur)) { cur = new List<string>(); lines[k] = cur; } }
                    else cur = null;
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
        }

        public static int LineCount { get { int n = 0; if (lines != null) foreach (var l in lines.Values) n += l.Count; return n; } }

        static string KeyOf(SocialContext c)
        {
            if (c == null) return null;
            if (c.Npc != null && !string.IsNullOrEmpty(c.Npc.Key)) return c.Npc.Key;
            try { return c.Tm != null ? Social.RecordKey(c.Tm) : null; } catch { return null; }
        }

        static int Hour() { try { return DaggerfallUnity.Instance.WorldTime.Now.Hour; } catch { return 12; } }

        // Dawn 5-8, Day 9-16, Evening 17-20, Night 21-4 (Web.txt [First:TimeOfDay], own number Hour).
        public static string TimeOfDay()
        {
            int h = Hour();
            string b = h >= 5 && h < 9 ? "Dawn" : h >= 9 && h < 17 ? "Day" : h >= 17 && h < 21 ? "Evening" : "Night";
            try { return Web.FirstWord("TimeOfDay", null, b) ?? b; } catch { return b; }
        }

        // -1..1, fixed per NPC and day (no reload fishing, nothing saved).
        public static float Seed(SocialContext c)
        {
            string k = KeyOf(c);
            return k == null ? 0f : SocialActs.Seeded(k, Social.Today(), 7741) * 2f - 1f;
        }

        static Entry Get(SocialContext c)
        {
            var none = new Entry { Value = 0f, Word = null };
            if (!Enabled || c == null || busy) return none;
            string k = KeyOf(c);
            if (k == null) return none;
            int day = Social.Today(), hour = Hour();
            Entry e;
            if (cache.TryGetValue(k, out e) && e.Day == day && e.Hour == hour) return e;
            if (cache.Count > 400) cache.Clear();
            busy = true;
            try
            {
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "DaySeed", Seed(c) }, { "Hour", hour } };
                float val = Mathf.Clamp(Web.Sum("DayMood", c, 0f, Web.NoBuiltIn, v), -10f, 10f);
                v["DayMood"] = val;
                string w = Web.First("DayMoodWord", c, null, -1, null, v);
                if (string.IsNullOrEmpty(w) || w == "None") w = null;
                e = new Entry { Day = day, Hour = hour, Value = val, Word = w };
                cache[k] = e;
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Day mood: {0} {1:0.0} {2} ({3}).", k, val, w ?? "none", TimeOfDay()));
                return e;
            }
            catch { return none; }
            finally { busy = false; }
        }

        public static float Value(SocialContext c) { return Get(c).Value; }
        public static string Word(SocialContext c) { return Get(c).Word; }

        // The aside before the greeting (ConversationServices.FlavourGreeting). Null = none today.
        public static string GreetAside(TalkManager tm)
        {
            if (!Enabled || lines == null || lines.Count == 0 || tm == null) return null;
            try
            {
                SocialContext c = Prejudice.Context(tm);
                string k = KeyOf(c);
                if (k == null) return null;
                int day = Social.Today();
                if (day != spokeDay) { spoke.Clear(); spokeDay = day; }
                if (spoke.Contains(k)) return null;
                string w = Word(c), t = TimeOfDay();
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "DayMood", Value(c) }, { "HasWord", w != null ? 1f : 0f } };
                float chance = Web.Sum("DayMoodAsideChance", c, 0f, Web.NoBuiltIn, v);
                if (chance <= 0f || SocialActs.Seeded(k, day, 7742) >= chance) return null;
                string line = null;
                if (Web.IsChild(c))
                {
                    // children: only their own sections
                    if (w != null) line = Plain("DayMood:" + w + ":" + t + ":Children") ?? Plain("DayMood:" + w + ":Children");
                    else line = Plain("Mood:" + t + ":Children");
                }
                else if (w != null) line = PickWord(c, "DayMood:" + w + ":" + t, "DayMood:" + w);
                else line = EyesUpHere.PickLine(lines, c, "Mood:" + t);
                if (string.IsNullOrEmpty(line)) return null;
                spoke.Add(k);
                return line;
            }
            catch { return null; }
        }

        // The web-tag variants first (time-specific, then the word's own: "DayMood:<W>:<T>:<v>", "DayMood:<W>:<v>"), each on
        // the usual 70% roll; then the time and word base sections together.
        static string PickWord(SocialContext c, string timeKey, string wordKey)
        {
            int always;
            List<string> vs;
            try { vs = EyesUpHere.Variants(c, out always); } catch { vs = new List<string>(); always = 0; }
            List<string> p;
            for (int i = 0; i < vs.Count; i++)
                foreach (string k in new[] { timeKey + ":" + vs[i], wordKey + ":" + vs[i] })
                    if (lines.TryGetValue(k, out p) && p.Count > 0 && (i < always || UnityEngine.Random.value < Web.VariantChance()))
                    {
                        CMTest.Picked(k);
                        return RefusalLines.PlayerTokens(p[UnityEngine.Random.Range(0, p.Count)]);
                    }
            var pool = new List<string>();
            if (lines.TryGetValue(timeKey, out p)) pool.AddRange(p);
            if (lines.TryGetValue(wordKey, out p)) pool.AddRange(p);
            if (pool.Count == 0) return null;
            CMTest.Picked(lines.ContainsKey(timeKey) ? timeKey : wordKey);
            return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]);
        }

        static string Plain(string key)
        {
            List<string> p;
            if (!lines.TryGetValue(key, out p) || p.Count == 0) return null;
            CMTest.Picked(key);
            return RefusalLines.PlayerTokens(p[UnityEngine.Random.Range(0, p.Count)]);
        }

        // Self-test: the Web tables exist, the value stays inside +-10, the same NPC keeps its value, the word list.
        public static string TestRun()
        {
            var fails = new List<string>();
            try
            {
                if (Web.Loaded)
                {
                    foreach (string t in new[] { "Sum:DayMood", "First:DayMoodWord", "First:TimeOfDay", "Sum:DayMoodAsideChance" })
                        if (!Web.HasTable(t.Substring(0, t.IndexOf(':')), t.Substring(t.IndexOf(':') + 1))) fails.Add("Web.txt has no [" + t + "]");
                    var seen = new HashSet<string>();
                    for (int i = 0; i < 40; i++)
                    {
                        var c = new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-daymood|" + i + "|0" }, NpcTags = new List<string>(), Gender = i % 2 };
                        bool was = Enabled; Enabled = true;
                        float a = Value(c), b = Value(c);
                        string w = Word(c);
                        Enabled = was;
                        if (a < -10f || a > 10f) fails.Add("value " + a + " out of range");
                        if (a != b) fails.Add("value not stable for one NPC");
                        if (w != null && w != "Grumpy" && w != "Cheerful" && w != "Hurried" && w != "Tired") fails.Add("unknown word " + w);
                        if (w != null) seen.Add(w);
                    }
                    var big = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "DayMood", -10f } };
                    var good = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "DayMood", 10f } };
                    var cx = new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-daymood-odds|0|0" }, NpcTags = new List<string>() };
                    if (Web.Sum("ActOdds", cx, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Chance", 0.5f }, { "DayMood", 10f } }, null, 1, "Bribe")
                        <= Web.Sum("ActOdds", cx, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Chance", 0.5f }, { "DayMood", -10f } }, null, 1, "Bribe"))
                        fails.Add("a good day mood does not help second chances");
                    if (Web.First("DayMoodWord", cx, null, -1, null, good) != "Cheerful") fails.Add("DayMood 10 is not Cheerful");
                    string bw = Web.First("DayMoodWord", cx, null, -1, null, big);
                    if (bw == null || bw == "Cheerful" || bw == "None") fails.Add("DayMood -10 has no bad word");
                }
                cache.Clear();
            }
            catch (Exception e) { fails.Add("exception " + e.GetType().Name + " " + e.Message); }
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.ToArray());
        }
    }
}
