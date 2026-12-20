// Conversation Mode v0.38.0 - disposition plan step C: envy and rivalry inside guilds.
//
// Only between fellow members (an NPC whose faction chain holds a guild, order or temple the player belongs to;
// fellow members always know each other's rank). DFU NPCs have no rank of their own, so each gets a seeded
// standing in its guild (0..9: nobles start higher, commoners lower).
//   - Fellowship: +3 for a fellow member.
//   - Outranked by the player: envious archetypes (ArchetypeTable "Envy", Ruler .9 ... Caregiver .1) lose
//     Envy x 1.5 per rank of difference; generous ones (Envy below .4) gain (0.4 - Envy) x 1.5 per rank.
//   - Neck and neck (within one rank) with an envious NPC: rivalry, -2.
//   - Far below the NPC (3+ ranks): a generous senior likes an eager junior (+(1 - Envy) x 1.5); a proud one
//     looks down (-1 when Envy >= .6).
//   Sum capped +-8, part of the unearned disposition (still under the ceiling).
// Promotions: the first meeting after the player rose in that guild moves Opinion (earned, permanent) by +-2 per
// rank (max 2 ranks): envious NPCs resent it, generous ones are proud of you. Rank seen is kept per NPC record.
// Remarks: [GuildRank:Promoted:Envy|Proud] on that meeting, otherwise sometimes (25%, once a day) [GuildRank:Envy],
// [GuildRank:Admire], [GuildRank:Rival] or [GuildRank:Senior] when the part is strong (TasteLines.txt sections,
// variants and Arch keys as usual). Setting Immersive > GuildEnvy.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Guilds;

namespace ConversationMode
{
    public static class GuildEnvy
    {
        public static bool Enabled = true;   // Immersive > GuildEnvy
        const int Cap = 8;
        const float RemarkChance = 0.25f;

        static Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<string, int> remarkDay = new Dictionary<string, int>();
        static string pendingPromotion;   // "Envy" / "Proud" for this conversation's remark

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
                    cur = null;
                    if (!k.StartsWith("GuildRank:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!lines.TryGetValue(k, out cur)) { cur = new List<string>(); lines[k] = cur; }
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
        }

        // ---------------- The shared guild ----------------
        public class Shared
        {
            public IGuild Guild;
            public int PlayerRank, NpcRank;
            public float Envy;
            public string Name;
        }

        static float Seeded(string key, int salt)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in key ?? "") { h ^= ch; h *= 16777619; }
                h ^= (uint)salt; h *= 16777619;
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        public static Shared Find(TalkManager tm)
        {
            if (!Enabled || tm == null || tm.CurrentNPCType != TalkManager.NPCType.Static || tm.StaticNPC == null) return null;
            try
            {
                var fdb = GameManager.Instance.PlayerEntity.FactionData;
                var gm = GameManager.Instance.GuildManager;
                int id = tm.StaticNPC.Data.factionID;
                int socialGroup = -1;
                for (int guard = 0; id != 0 && guard < 8; guard++)
                {
                    FactionFile.FactionData fd;
                    if (!fdb.GetFactionData(id, out fd)) break;
                    if (socialGroup < 0) socialGroup = fd.sgroup;
                    IGuild g = gm.GetGuild(id);
                    if (g != null && g.IsMember())
                    {
                        string key = Social.RecordKey(tm) ?? "";
                        int baseRank = socialGroup == (int)FactionFile.SocialGroups.Nobility ? 5
                            : socialGroup == (int)FactionFile.SocialGroups.Scholars ? 3
                            : socialGroup == (int)FactionFile.SocialGroups.Commoners ? 1 : 2;
                        float rq = Seeded(key, 81), eq = Seeded(key, 82);
                        int npcRank = Mathf.Clamp(baseRank + Mathf.FloorToInt(rq * 5f), 0, 9);
                        NpcArch a = Archetypes.For(tm);
                        float envy = Mathf.Clamp01((a != null ? a.Envy : 0.4f) + (eq - 0.5f) * 0.3f);
                        // v0.46.0: Web.txt [Sum:NpcGuildRank] / [Sum:GuildEnvy]. Runs before the talk window, so the NPC's
                        // numbers are own numbers: SocialGroup (0 Commoners, 1 Merchants, 2 Scholars, 3 Nobility,
                        // 4 Underworld), Quirk (0..1 fixed per NPC), ArchEnvy.
                        var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "SocialGroup", socialGroup }, { "Quirk", rq }, { "ArchEnvy", a != null ? a.Envy : 0.4f } };
                        npcRank = Mathf.RoundToInt(Web.Sum("NpcGuildRank", null, 0f, npcRank, v));
                        v["Quirk"] = eq;
                        envy = Web.Sum("GuildEnvy", null, 0f, envy, v);
                        return new Shared { Guild = g, PlayerRank = g.Rank, NpcRank = npcRank, Envy = envy, Name = fd.name };
                    }
                    if (fd.parent == 0 || fd.parent == id) break;
                    id = fd.parent;
                }
            }
            catch { }
            return null;
        }

        // ---------------- Disposition part ----------------
        public static int Part(TalkManager tm, StringBuilder why)
        {
            Shared s = Find(tm);
            if (s == null) return 0;
            int diff = s.PlayerRank - s.NpcRank;
            int part = PartOf(diff, s.Envy);
            if (why != null)
                why.Append("; guild ").Append(s.Name).Append(": you rank ").Append(s.PlayerRank).Append(", they ").Append(s.NpcRank)
                   .Append(", envy ").Append(s.Envy.ToString("0.00")).Append(" -> ").Append(part.ToString("+0;-0"));
            return part;
        }


        // ---------------- Promotions (talk start) ----------------
        // v0.46.0: Web.txt [Sum:GuildEnvyPart] (own numbers Diff = player rank - NPC rank, Envy).
        internal static int PartOf(int diff, float envy)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Diff", diff }, { "Envy", envy } };
            return Mathf.RoundToInt(Web.Sum("GuildEnvyPart", null, 0f, Web.NoBuiltIn, v));
        }

        // v0.46.0: Web.txt [Sum:PromotionEnvious] (1 = envious; own numbers Envy, CloseFriend) and [First:GuildRemark]
        // (own numbers Diff, Envy, CloseFriend).
        internal static bool Envious(SocialContext c, float envy, bool close)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Envy", envy }, { "CloseFriend", close ? 1f : 0f } };
            return Web.Sum("PromotionEnvious", c, 0f, Web.NoBuiltIn, v) >= 1f;
        }

        internal static string RemarkKind(SocialContext c, int diff, float envy, bool close)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Diff", diff }, { "Envy", envy }, { "CloseFriend", close ? 1f : 0f } };
            return Web.First("GuildRemark", c, null, -1, null, v);
        }

        public static void TalkStart(SocialContext c)
        {
            pendingPromotion = null;
            if (!Enabled || !Social.Enabled || c == null || c.Npc == null) return;
            Shared s = Find(c.Tm);
            if (s == null) return;
            int seen = c.Npc.SeenRank;
            c.Npc.SeenRank = s.PlayerRank;
            if (seen < 0 || s.PlayerRank <= seen) return;
            int ranks = Mathf.Min(2, s.PlayerRank - seen);
            bool envious = Envious(c, s.Envy, CloseFriend());
            pendingPromotion = envious ? "Envy" : "Proud";
            NpcDisposition.Change(c, envious ? "PromotionEnvious" : "PromotionProud", 1, "your promotion in " + s.Name + (envious ? " (envious)" : " (proud of you)"),
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ranks", ranks } });
        }

        // v0.38.3 (user): envious Heroes and Outlaws can still admire a close friend's rank and be proud of a
        // friend's promotion (Rulers stay envious). Close friend = disposition 60+ ("Fond"), which needs earned opinion.
        public const int CloseFriendDisposition = 60;
        static bool CloseFriend()
        {
            try
            {
                NpcArch a = Archetypes.For(Social.Current);
                int mood;
                bool b = a != null && a.Primary != Arch.Ruler && ConversationModeMain.Disposition(out mood) >= CloseFriendDisposition;
                return Web.Is("CloseFriend", Social.Current, b);   // v0.46.0: Web.txt [Group:CloseFriend]
            }
            catch { return false; }
        }

        // ---------------- Remarks (after an answer) ----------------
        public static string Remark(SocialContext c)
        {
            if (!Enabled || c == null || c.Npc == null || lines.Count == 0 || ConversationModeMain.Refused) return null;
            int today = Social.Today(), d;
            if (remarkDay.TryGetValue(c.Npc.Key, out d) && d == today) return null;
            string kind = null;
            if (pendingPromotion != null)
                kind = "Promoted:" + pendingPromotion;
            else
            {
                Shared s = Find(c.Tm);
                if (s == null) return null;
                remarkDay[c.Npc.Key] = today;
                if (SocialActs.Roll(c, "guildremark") > Web.Sum("GuildRemarkChance", c, 0f, RemarkChance)) return null;   // Web.txt [Sum:GuildRemarkChance]
                kind = RemarkKind(c, s.PlayerRank - s.NpcRank, s.Envy, CloseFriend());
            }
            pendingPromotion = null;
            remarkDay[c.Npc.Key] = today;
            if (kind == null) return null;
            string line = EyesUpHere.PickLine(lines, c, "GuildRank:" + kind);
            if (line != null) Debug.Log("[ConversationMode] Guild rank remark (" + kind + "): " + line);
            return line;
        }
    }
}
