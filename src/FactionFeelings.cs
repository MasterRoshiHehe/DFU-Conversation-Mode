// Conversation Mode v0.35.2: faction feelings both ways (disposition plan point 5). Table: FactionFeelings.txt.
//
// Feelings: every row "<NPC group> > <player group> = v" where the NPC is in the group adds v x (how much the player
// is in the other group, as far as this NPC knows it). The sum is capped at +-10 and joins Standing + Temperament
// (still under the unearned ceiling). Fellow members are not judged by their own group's rows against itself.
// Fear: "Fear: <player group> = s" makes NPCs who know the player belongs (and are not members themselves) more careful:
// Fear() 0..1 raises stare tolerance and lowers anger and hit chance in Retaliation. It never raises liking.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Guilds;

namespace ConversationMode
{
    public static class FactionFeelings
    {
        public static bool Enabled = true;   // Immersive > FactionFeelings

        struct Row { public string Npc, Player; public float Value; }
        static readonly List<Row> rows = new List<Row>();
        static readonly List<KeyValuePair<string, float>> fears = new List<KeyValuePair<string, float>>();

        static string cacheKey;
        static HashSet<string> cacheGroups;

        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            rows.Clear();
            fears.Clear();
            string text = RefusalLines.ReadLines(mod, "FactionFeelings.txt");
            if (string.IsNullOrEmpty(text)) return;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                int eq = l.LastIndexOf('=');
                if (eq < 0) continue;
                float v;
                if (!float.TryParse(l.Substring(eq + 1).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) continue;
                string left = l.Substring(0, eq).Trim();
                if (left.StartsWith("Fear:", StringComparison.OrdinalIgnoreCase))
                {
                    fears.Add(new KeyValuePair<string, float>(left.Substring(5).Trim(), Mathf.Clamp01(v)));
                    continue;
                }
                int gt = left.IndexOf('>');
                if (gt < 0) continue;
                rows.Add(new Row { Npc = left.Substring(0, gt).Trim(), Player = left.Substring(gt + 1).Trim(), Value = Mathf.Clamp(v, -10f, 10f) });
            }
            Debug.Log("[ConversationMode] Faction feelings: " + rows.Count + " rows, " + fears.Count + " feared groups.");
        }

        // The NPC's own groups, in the table's key format.
        static HashSet<string> Groups(TalkManager tm)
        {
            string key = Social.RecordKey(tm) ?? "?";
            if (cacheGroups != null && key == cacheKey) return cacheGroups;
            var g = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                {
                    int id = tm.StaticNPC.Data.factionID;
                    int sg = -1;
                    for (int guard = 0; id != 0 && guard < 32; guard++)
                    {
                        FactionFile.FactionData d;
                        if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) break;
                        if (sg < 0) sg = d.sgroup;
                        g.Add("Faction:" + d.id);
                        if (Enum.IsDefined(typeof(FactionFile.FactionTypes), d.type)) g.Add("Type:" + (FactionFile.FactionTypes)d.type);
                        if (Social.GGroup(d) == (int)FactionFile.GuildGroups.GeneralPopulace && (d.sgroup == (int)FactionFile.SocialGroups.Underworld || d.id == 42))
                            g.Add("Guild:ThievesGuild");
                        else if (Social.GGroup(d) != (int)FactionFile.GuildGroups.GeneralPopulace && Enum.IsDefined(typeof(FactionFile.GuildGroups), Social.GGroup(d)))
                            g.Add("Guild:" + (FactionFile.GuildGroups)Social.GGroup(d));
                        if (Array.IndexOf(Retaliation.DivineIds, d.id) >= 0) { g.Add("Deity:" + (Temple.Divines)d.id); g.Add("Temple"); }
                        id = d.parent;
                    }
                    if (sg >= 0 && Enum.IsDefined(typeof(FactionFile.SocialGroups), sg)) g.Add("Social:" + (FactionFile.SocialGroups)sg);
                }
                else
                    g.Add("Social:Commoners");   // street folk
            }
            catch { }
            cacheKey = key;
            cacheGroups = g;
            return g;
        }

        // Feelings part for Disposition, -10..10, with a short reason for the log.
        public static int Feelings(TalkManager tm, System.Text.StringBuilder why)
        {
            if (!Enabled || rows.Count == 0 || tm == null) return 0;
            HashSet<string> mine = Groups(tm);
            float sum = 0f;
            var parts = new System.Text.StringBuilder();
            foreach (Row r in rows)
            {
                if (!mine.Contains(r.Npc) || mine.Contains(r.Player)) continue;   // members don't judge their own group
                float inn = NpcDisposition.PlayerIn(r.Player, tm);
                if (Mathf.Abs(inn) < 0.05f) continue;
                float add = r.Value * inn;
                sum += add;
                parts.Append(parts.Length > 0 ? ", " : "").Append(r.Player).Append(' ').Append(add.ToString("+0.0;-0.0"));
            }
            // Web.txt [Sum:FeelingsTotal] (own number Feelings = the sum of FactionFeelings.txt rows; it clamps -10..10).
            int result = Mathf.RoundToInt(Web.Sum("FeelingsTotal", null, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Feelings", sum } }));
            if (why != null && parts.Length > 0) why.Append("; feelings ").Append(parts);
            return result;
        }

        // 0..1: how careful this NPC is because it knows the player belongs to a feared group.
        public static float Fear(TalkManager tm)
        {
            if (!Enabled || fears.Count == 0 || tm == null) return 0f;
            HashSet<string> mine = Groups(tm);
            float f = 0f;
            foreach (var kv in fears)
            {
                if (mine.Contains(kv.Key)) continue;   // fellow members respect, they don't fear
                float inn = NpcDisposition.PlayerIn(kv.Key, tm);
                if (inn <= 0f) continue;
                int rank = 0;
                try
                {
                    string g = kv.Key.StartsWith("Guild:", StringComparison.OrdinalIgnoreCase) ? kv.Key.Substring(6) : null;
                    if (g != null)
                    {
                        if (g.Equals("ThievesGuild", StringComparison.OrdinalIgnoreCase)) g = "GeneralPopulace";
                        IGuild guild = GameManager.Instance.GuildManager.GetGuild((FactionFile.GuildGroups)Enum.Parse(typeof(FactionFile.GuildGroups), g, true));
                        if (guild != null) rank = guild.Rank;
                    }
                }
                catch { }
                f = Mathf.Max(f, kv.Value * inn * FearRankScale(rank));
            }
            return Mathf.Clamp01(f);
        }

        // v0.46.0: Web.txt [Sum:FearRankScale]: how much the player's rank in a feared guild adds (own number GuildRank).
        internal static float FearRankScale(int rank)
        {
            return Web.Sum("FearRankScale", null, 0f, Mathf.Clamp01(0.4f + 0.12f * rank), new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "GuildRank", rank } });
        }

        public static string Describe(TalkManager tm)
        {
            var sb = new System.Text.StringBuilder();
            int v = Feelings(tm, sb);
            float fear = Fear(tm);
            return "feelings " + v.ToString("+0;-0;0") + (sb.Length > 0 ? " (" + sb.ToString().TrimStart(';', ' ') + ")" : "") + (fear > 0f ? ", fear " + fear.ToString("0.00") : "");
        }
    }
}
