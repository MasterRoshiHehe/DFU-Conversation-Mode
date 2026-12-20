// v0.66.0 race prejudice (user 2026-12-19, research/elder-scrolls-racism.md): NPCs remark on the player's race in
// Elder Scrolls lore fashion. Lines in PrejudiceLines.txt (writer):
//   [Prejudice:<Kind>:<NpcRace>:<TargetRace>:<Level>(:<variant>)]
//   Kind   = Greet (said before the greeting), Brush (a brush-off), Idle, Service (before a service reply), Opinion
//            (answer to About:Opinion)
//   Target = the player's race; NpcRace == Target = kinship lines
//   Level  = Warm | Mild | Cool | Hostile (Web.txt [Sum:PrejudiceScore] -> [First:PrejudiceLevel])
// Key order (each tried fully, variants then plain, before the next): exact, <NpcRace>:Any, Any:<Target>, Any:Any.
// Web.txt decides everything else: [Sum:PrejudiceBase] (race pairs), [Sum:PrejudiceScore], [First:PrejudiceLevel],
// [Sum:PrejudiceChance] (Choice = kind), [Sum:PrejudiceRefuseChance]. Children never speak these lines (code guard).
// Tokens: %prace (Dunmer), %aprace (a Dunmer), %praces (Dunmer / Argonians).
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;

namespace ConversationMode
{
    public static class Prejudice
    {
        public static bool Enabled = true;   // Immersive > RacePrejudice
        public static bool ForcedBrush;      // this talk was refused for the player's race: every brush-off is a Brush line

        public static readonly string[] Levels = { "Warm", "Mild", "Cool", "Hostile" };
        static Dictionary<string, List<string>> lines;
        internal static readonly Dictionary<string, string> lastLine = new Dictionary<string, string>();

        public static int LineCount { get { int n = 0; if (lines != null) foreach (var l in lines.Values) n += l.Count; return n; } }

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "PrejudiceLines.txt");
            if (string.IsNullOrEmpty(text)) return;
            List<string> cur = null;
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
                if (cur != null) cur.Add(l);
            }
            Debug.Log("[ConversationMode] Prejudice lines: " + LineCount + " in " + lines.Count + " sections.");
        }

        // ---------------- races ----------------
        // Line key of a race: Breton, Redguard, Nord, Imperial, DarkElf, HighElf, WoodElf, Orc, Khajiit, Argonian.
        static string Key(string race)
        {
            if (string.IsNullOrEmpty(race)) return null;
            string r = race.Replace(" ", "");
            switch (r.ToLowerInvariant())
            {
                case "dunmer": return "DarkElf";
                case "altmer": return "HighElf";
                case "bosmer": return "WoodElf";
                case "orsimer": return "Orc";
                case "ohmes": case "ohmesraht": return "Khajiit";
            }
            return r;
        }

        public static string NpcRace(SocialContext c)
        {
            if (c == null) return null;
            string r = null;
            try { r = Archetypes.RaceKey(c.Tm); } catch { }
            if (string.IsNullOrEmpty(r)) r = c.RaceShown;
            return Key(r);
        }

        public static string PlayerRace()
        {
            try { return Key(GameManager.Instance.PlayerEntity.Race.ToString()); } catch { return null; }
        }

        static readonly Dictionary<string, string[]> Nouns = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Breton", new[] { "Breton", "a Breton", "Bretons" } },
            { "Redguard", new[] { "Redguard", "a Redguard", "Redguards" } },
            { "Nord", new[] { "Nord", "a Nord", "Nords" } },
            { "Imperial", new[] { "Imperial", "an Imperial", "Imperials" } },
            { "DarkElf", new[] { "Dunmer", "a Dunmer", "Dunmer" } },
            { "HighElf", new[] { "Altmer", "an Altmer", "Altmer" } },
            { "WoodElf", new[] { "Bosmer", "a Bosmer", "Bosmer" } },
            { "Orc", new[] { "Orc", "an Orc", "Orcs" } },
            { "Khajiit", new[] { "Khajiit", "a Khajiit", "Khajiit" } },
            { "Argonian", new[] { "Argonian", "an Argonian", "Argonians" } },
        };

        public static string Tokens(string line)
        {
            if (string.IsNullOrEmpty(line) || line.IndexOf("%", StringComparison.Ordinal) < 0) return line;
            string[] n;
            string pr = PlayerRace() ?? "Breton";
            if (!Nouns.TryGetValue(pr, out n)) n = new[] { pr, "a " + pr, pr + "s" };
            // longest tokens first; a token opening a sentence keeps the capital the noun has ("an" -> "An")
            line = System.Text.RegularExpressions.Regex.Replace(line, @"(^|[.!?]\s+)%aprace", m => m.Groups[1].Value + char.ToUpperInvariant(n[1][0]) + n[1].Substring(1));
            return line.Replace("%aprace", n[1]).Replace("%praces", n[2]).Replace("%prace", n[0]).Replace("%target", n[0]);
        }

        // ---------------- context ----------------
        public static SocialContext Context(TalkManager tm)
        {
            if (tm == null) return null;
            if (Social.Current != null && Social.Current.Tm == tm) return Social.Current;
            try
            {
                var c = new SocialContext { Tm = tm, Npc = Social.Record(tm, false) };
                Social.FillContext(c, tm);
                int m;
                c.Disposition = ConversationModeMain.Disposition(out m);
                return c;
            }
            catch { return null; }
        }

        static bool Allowed(SocialContext c)
        {
            if (!Enabled || c == null || lines == null) return false;
            try { if (Web.IsChild(c)) return false; } catch { return false; }   // children never
            return NpcRace(c) != null && PlayerRace() != null;
        }

        static Dictionary<string, float> Vars(SocialContext c, string npc, string target, int level)
        {
            return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "SameRace", npc == target ? 1f : 0f },
                { "LevelN", level },
            };
        }

        // The attitude level (0 Warm .. 3 Hostile) of this NPC toward the player's race.
        public static int Level(SocialContext c, int tone = -1)
        {
            string npc = NpcRace(c), target = PlayerRace();
            var v = Vars(c, npc, target, 0);
            // the race pair from [Sum:PrejudiceBase] (Choice = <NpcRace>_<Target>), then this NPC's own leanings
            v["Base"] = Web.Sum("PrejudiceBase", c, 0f, Web.NoBuiltIn, v, null, -1, npc + "_" + target);
            float score = Web.Sum("PrejudiceScore", c, 0f, Web.NoBuiltIn, v, null, tone, null);
            v["Score"] = score;
            string lv = Web.FirstWord("PrejudiceLevel", c, "Mild", null, tone, null, v);
            int i = Array.FindIndex(Levels, s => string.Equals(s, lv, StringComparison.OrdinalIgnoreCase));
            return i < 0 ? 1 : i;
        }

        // Chance roll for a kind; seeded per NPC/day/kind for Greet and Brush so the same NPC acts the same today.
        static bool Rolls(SocialContext c, string kind, int level, int tone)
        {
            var v = Vars(c, NpcRace(c), PlayerRace(), level);
            float chance = Web.Sum("PrejudiceChance", c, 0f, Web.NoBuiltIn, v, null, tone, kind);
            float roll = SocialActs.Seeded(c.Npc != null ? c.Npc.Key : null, Social.Today(), 4411);
            if (kind != "Greet") roll = SocialActs.Roll(c, "prej:" + kind);
            return roll < chance;
        }

        // A line of this kind, or null (no chance roll).
        public static string Line(SocialContext c, string kind, int level, int tone = -1)
        {
            if (!Allowed(c)) return null;
            string npc = NpcRace(c), target = PlayerRace();
            string lv = Levels[Mathf.Clamp(level, 0, 3)];
            string root = "Prejudice:" + kind + ":";
            string[] bases = { root + npc + ":" + target + ":" + lv, root + npc + ":Any:" + lv, root + "Any:" + target + ":" + lv, root + "Any:Any:" + lv };
            if (npc == target) bases = new[] { bases[0], bases[1] };   // kinship: never an outsider sneer
            // writer request: Any:<Target> (classic slurs) sometimes beats <NpcRace>:Any ([Sum:PrejudiceTargetFirstChance])
            else if (SocialActs.Roll(c, "prejtarget") < Web.Sum("PrejudiceTargetFirstChance", c, 0f, Web.NoBuiltIn, null, tone, kind))
                bases = new[] { bases[0], bases[2], bases[1], bases[3] };

            int always;
            List<string> variants;
            try { variants = EyesUpHere.Variants(c, out always); }
            catch { variants = new List<string>(); always = 0; }
            if (tone >= 0) variants.Insert(Mathf.Min(always, variants.Count), "Tone:" + (tone == 0 ? "Polite" : tone == 2 ? "Blunt" : "Normal"));

            List<string> pool = null, p;
            string usedKey = null;
            // writer request: the web-tag spread of Any:Any (variant sections only) first, by [Sum:PrejudiceWebTagChance]
            if (npc != target && SocialActs.Roll(c, "prejwebtag") < Web.Sum("PrejudiceWebTagChance", c, 0f, Web.NoBuiltIn, null, tone, kind))
            {
                string aa = bases[bases.Length - 1];
                for (int i = 0; i < variants.Count && pool == null; i++)
                {
                    string vk = variants[i];
                    if (vk.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase) || vk.StartsWith("Look:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!lines.TryGetValue(aa + ":" + vk, out p) || p.Count == 0) continue;
                    if (i < always || UnityEngine.Random.value < Web.VariantChance()) { pool = p; usedKey = aa + ":" + vk; }
                }
            }
            if (pool == null)
            foreach (string b in bases)
            {
                for (int i = 0; i < variants.Count && pool == null; i++)
                {
                    string vk = variants[i];
                    if (vk.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase) || vk.StartsWith("Look:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!lines.TryGetValue(b + ":" + vk, out p) || p.Count == 0) continue;
                    if (i < always || UnityEngine.Random.value < Web.VariantChance()) { pool = p; usedKey = b + ":" + vk; }
                }
                if (pool == null && lines.TryGetValue(b, out p) && p.Count > 0) { pool = p; usedKey = b; }
                if (pool != null) break;
            }
            if (pool == null) return null;
            CMTest.Picked(usedKey);   // v0.77.9 CM Auto Test
            string key = c.Npc != null ? c.Npc.Key ?? "" : "";
            string last;
            lastLine.TryGetValue(key, out last);
            string line = pool[UnityEngine.Random.Range(0, pool.Count)];
            for (int t = 0; t < 4 && pool.Count > 1 && line == last; t++)
                line = pool[UnityEngine.Random.Range(0, pool.Count)];
            lastLine[key] = line;
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Prejudice: " + kind + " " + npc + " > " + target + " " + lv + " from [" + usedKey + "].");
            return RefusalLines.PlayerTokens(Tokens(line));
        }

        // A line of this kind at the NPC's level, no chance roll.
        public static string ForcedLine(TalkManager tm, string kind)
        {
            try { SocialContext c = Context(tm); return Allowed(c) ? Line(c, kind, Level(c)) : null; }
            catch { return null; }
        }

        // A line of this kind if the Web chance passes, else null.
        public static string Maybe(SocialContext c, string kind, int tone = -1)
        {
            try
            {
                if (!Allowed(c)) return null;
                int level = Level(c, tone);
                if (!Rolls(c, kind, level, tone)) return null;
                return Line(c, kind, level, tone);
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Prejudice " + kind + " failed: " + e.Message); return null; }
        }

        public static string Maybe(TalkManager tm, string kind, int tone = -1) { return Maybe(Context(tm), kind, tone); }

        // Hostile enough to refuse the talk today (seeded per NPC and day).
        public static bool Refuses(TalkManager tm)
        {
            try
            {
                SocialContext c = Context(tm);
                if (!Allowed(c)) return false;
                int level = Level(c);
                var v = Vars(c, NpcRace(c), PlayerRace(), level);
                float chance = Web.Sum("PrejudiceRefuseChance", c, 0f, Web.NoBuiltIn, v);
                if (chance <= 0f) return false;
                string key = c.Npc != null && c.Npc.Key != null ? c.Npc.Key : tm.NameNPC ?? "";
                bool no = SocialActs.Seeded(key, Social.Today(), 4412) < chance;
                if (no) if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Prejudice: {0} ({1} > {2}, {3}) refuses to talk (chance {4:0.00}).", key, NpcRace(c), PlayerRace(), Levels[level], chance));
                return no;
            }
            catch { return false; }
        }

        // About:Opinion panel value by level.
        public static string OpinionValue(int level)
        {
            switch (level) { case 0: return "Warmly"; case 2: return "Coolly"; case 3: return "With contempt"; default: return "No strong feelings"; }
        }
    }
}
