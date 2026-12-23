// Conversation Mode v0.34.1: taste remarks (TasteLines.txt from the writer).
//
// Once per NPC per day, after one of its answers, an NPC may remark on what it likes or dislikes about the player:
//   - groups from its archetype's Likes / Dislikes (ArchetypeTable.txt) the player belongs to (Disposition.PlayerIn);
//   - traits its archetype values (Values row) that the player clearly shows (Disposition.PlayerFactors):
//     Clever (INT), Strong (STR), Charming (PER), Rich/Poor (Wealth), Lawful/Outlaw (Law), Famous, Pious, SameRace;
//   - Hidden groups (dislikes too dangerous to voice) only at high disposition (>= 50), as a confidence.
// The strongest reading wins; weak readings say nothing. Lines: [Taste:<Like|Dislike|Hidden>:<Group>] and
// [Taste:Trait:<T>:<Like|Dislike>], each with optional :Arch:<A> variants (tried first). Never Children.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class Tastes
    {
        public static bool Enabled = true;   // Immersive > TasteRemarks
        const float Chance = 0.5f;
        const int HiddenDisposition = 50;

        static Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<string, int> triedDay = new Dictionary<string, int>();

        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "TasteLines.txt");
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
            Debug.Log("[ConversationMode] Taste lines: " + lines.Count + " sections.");
        }

        // v0.90.3 (face audit E): Web number Taste = what this NPC's archetype likes minus dislikes about the player
        // (groups and traits), scaled by its intensity. Hidden; used by [Sum:FeelStart].
        public static float Score(SocialContext c)
        {
            try
            {
                if (!Enabled || !Archetypes.Enabled || c == null || c.Tm == null) return 0f;
                NpcArch a = Archetypes.For(c);
                if (a == null) return 0f;
                ArchParams p = Archetypes.Get(a.Primary);
                float s = 0f;
                foreach (string g in p.Likes) s += NpcDisposition.PlayerIn(g, c.Tm);
                foreach (string g in p.Dislikes) s -= NpcDisposition.PlayerIn(g, c.Tm);
                return Mathf.Clamp(s * a.Intensity, -3f, 3f);
            }
            catch { return 0f; }
        }

        // A remark for this answer, or null. Rolled once per NPC per day (on its first answer of the day).
        public static string Remark(SocialContext c)
        {
            if (!Enabled || !Archetypes.Enabled || c == null || c.Npc == null || c.Tm == null || lines.Count == 0)
                return null;
            if (Web.IsChild(c) || ConversationModeMain.Refused)   // v0.41.0
                return null;
            int today = Social.Today();
            int d;
            if (triedDay.TryGetValue(c.Npc.Key ?? "", out d) && d == today) return null;
            triedDay[c.Npc.Key ?? ""] = today;
            if (SocialActs.Roll(c, "tasteremark") > Web.Sum("TasteRemarkChance", c, 0f, Chance)) return null;   // v0.46.0: Web.txt

            NpcArch a = Archetypes.For(c);
            if (a == null) return null;
            int mood;
            int disposition = ConversationModeMain.Disposition(out mood);

            string bestKey = null;
            float best = Web.Sum("TasteThreshold", c, 0f, 0.5f);   // weaker readings say nothing (v0.46.0: Web.txt)
            ArchParams p = Archetypes.Get(a.Primary);
            foreach (string g in p.Likes) Consider("Taste:Like:" + g, NpcDisposition.PlayerIn(g, c.Tm) * a.Intensity, ref bestKey, ref best);
            foreach (string g in p.Dislikes) Consider("Taste:Dislike:" + g, NpcDisposition.PlayerIn(g, c.Tm) * a.Intensity, ref bestKey, ref best);
            if (Web.Is("ConfidesHidden", c, disposition >= HiddenDisposition))   // v0.46.0: Web.txt [Group:ConfidesHidden]
                foreach (string g in p.Hidden) Consider("Taste:Hidden:" + g, NpcDisposition.PlayerIn(g, c.Tm) * a.Intensity, ref bestKey, ref best);

            float[] f = NpcDisposition.PlayerFactors(c.Tm);
            Trait("Clever", null, a.Value(0), f[0], ref bestKey, ref best);
            Trait("Strong", null, a.Value(1), f[1], ref bestKey, ref best);
            Trait("Charming", null, a.Value(2), f[2], ref bestKey, ref best);
            Trait("Rich", "Poor", a.Value(3), f[3], ref bestKey, ref best);
            Trait("Lawful", "Outlaw", a.Value(4), f[4], ref bestKey, ref best);
            Trait("Famous", null, a.Value(6), f[6], ref bestKey, ref best);
            Trait("Pious", null, a.Value(7), f[7], ref bestKey, ref best);
            Trait("SameRace", null, a.Value(8), f[8], ref bestKey, ref best);
            if (bestKey == null) return null;

            List<string> pool;
            string took = bestKey + ":Arch:" + a.Primary;
            if (!lines.TryGetValue(took, out pool) || pool.Count == 0)
            {
                took = bestKey;
                if (!lines.TryGetValue(bestKey, out pool) || pool.Count == 0)
                    return null;
            }
            CMTest.Picked(took);   // v0.77.9
            string line = RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]);
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Taste remark (" + bestKey + ", " + a.Primary + "): " + line);
            return line;
        }

        static void Consider(string key, float score, ref string bestKey, ref float best)
        {
            if (score > best && lines.ContainsKey(key)) { best = score; bestKey = key; }
        }

        // value: how much the archetype prizes the trait (-3..3); factor: the player's reading (-1..1).
        // high = the name for a high reading, low = the name for a low one (null: low readings are no trait).
        static void Trait(string high, string low, float value, float factor, ref string bestKey, ref float best)
        {
            if (Mathf.Abs(value) < 0.5f) return;
            string name = factor >= 0.5f ? high : factor <= -0.5f ? low : null;
            if (name == null) return;
            bool likes = (value > 0f) == (factor > 0f);
            float score = Mathf.Abs(value) * Mathf.Abs(factor) / 2f;
            score = Web.Sum("TraitTasteScore", Social.Current, 0f, score, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Value", value }, { "Factor", factor } });   // v0.46.0
            Consider("Taste:Trait:" + name + ":" + (likes ? "Like" : "Dislike"), score, ref bestKey, ref best);
        }
    }
}
