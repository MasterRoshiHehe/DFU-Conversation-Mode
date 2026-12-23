// Conversation Mode v0.35.0: who knows which guilds the player belongs to (disposition plan point 4).
//
// An NPC only reacts to a membership it knows about. Fellow members always know. Otherwise:
//   Public      Fighters Guild, Mages Guild, temples, knightly orders: known by reputation. The higher the rank and
//               the player's level, the more people have heard (35% + 10% per rank + 2% per level, at most 100%).
//   Semi-public Bards, Prostitutes / Red Lantern and unknown guilds from other mods: mostly known to members and
//               regulars (35% + 5% per rank, at most 70%; commoners and the underworld hear twice as much as others).
//   Secret      Thieves Guild, Dark Brotherhood, Necromancers, daedra cults, the Fey: a small chance that word got
//               around (12% + 2% per rank - Streetwise / 6, between 2% and 25%; the underworld hears twice as much).
//               Whether this NPC heard is a fixed roll per NPC and guild (seeded), so it never flickers between talks.
// The known share multiplies everything the NPC reads from a membership: its archetype's liked / disliked groups,
// the guild-rank value, and the taste remarks.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Guilds;

namespace ConversationMode
{
    public static class GuildKnowledge
    {
        public static bool Enabled = true;   // Immersive > GuildSecrecy

        const int ThievesGuild = 42, DarkBrotherhood = 108, Prostitutes = 512, RedLantern = 1300;

        enum Vis { Public, Semi, Secret }

        class NpcInfo
        {
            public string Key;
            public HashSet<int> Groups = new HashSet<int>();
            public HashSet<int> Factions = new HashSet<int>();
            public int SocialGroup = -1;
        }
        static NpcInfo last;

        static Vis Visibility(FactionFile.GuildGroups g, int factionId)
        {
            if (factionId == RedLantern || factionId == Prostitutes) return Vis.Semi;
            switch (g)
            {
                case FactionFile.GuildGroups.FightersGuild:
                case FactionFile.GuildGroups.MagesGuild:
                case FactionFile.GuildGroups.HolyOrder:
                case FactionFile.GuildGroups.KnightlyOrder:
                    return Vis.Public;
                case FactionFile.GuildGroups.GeneralPopulace:   // the Thieves Guild as a player guild
                case FactionFile.GuildGroups.DarkBrotherHood:
                case FactionFile.GuildGroups.Necromancers:
                case FactionFile.GuildGroups.Oblivion:
                case FactionFile.GuildGroups.TheFey:
                    return Vis.Secret;
                default:
                    return Vis.Semi;
            }
        }

        static NpcInfo Info(TalkManager tm)
        {
            string key = Social.RecordKey(tm) ?? "?";
            if (last != null && last.Key == key) return last;
            NpcInfo n = new NpcInfo { Key = key };
            try
            {
                if (tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                {
                    int id = tm.StaticNPC.Data.factionID;
                    for (int guard = 0; id != 0 && guard < 32; guard++)
                    {
                        FactionFile.FactionData d;
                        if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) break;
                        n.Factions.Add(d.id);
                        n.Groups.Add(Social.GGroup(d));
                        if (n.SocialGroup < 0) n.SocialGroup = d.sgroup;
                        id = d.parent;
                    }
                    // v0.99.14 (the bard fix): a replacer with a sidecar Look Role is no bard, so no fellow-bard knowledge
                    // (the same rule as Social.ApplyRole; never for children).
                    string role = ConversationModeMain.Instance != null ? ConversationModeMain.Instance.NpcRoleFor(tm.StaticNPC, -1) : null;
                    if (role != null && !n.Factions.Contains(514)
                        && !ConversationModeMain.Instance.NpcTagsFor(tm.StaticNPC).Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase)))
                        n.Groups.Remove((int)FactionFile.GuildGroups.Bards);
                    // v0.99.36 PRISONER OVERHAUL A: a prisoner knows nothing of the guild that holds it and counts as no fellow
                    if (role != null && string.Equals(role, "Prisoner", StringComparison.OrdinalIgnoreCase) && !n.Factions.Contains(514)
                        && !ConversationModeMain.Instance.NpcTagsFor(tm.StaticNPC).Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase)))
                    { n.Factions.Clear(); n.Groups.Clear(); }
                }
            }
            catch { }
            last = n;
            return n;
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static bool IsFellow(NpcInfo n, FactionFile.GuildGroups g, int factionId)
        {
            if (factionId != 0 && n.Factions.Contains(factionId)) return true;
            // Common folk are GeneralPopulace too: only Thieves Guild NPCs count as fellow thieves.
            if (g == FactionFile.GuildGroups.GeneralPopulace) return n.Factions.Contains(ThievesGuild);
            if (g == FactionFile.GuildGroups.DarkBrotherHood) return n.Factions.Contains(DarkBrotherhood) || n.Groups.Contains((int)g);
            return g != FactionFile.GuildGroups.None && n.Groups.Contains((int)g);
        }

        // 0..1: how much of the player's membership in this guild the NPC knows about.
        public static float Known(TalkManager tm, FactionFile.GuildGroups g, int factionId, int rank)
        {
            if (!Enabled) return 1f;
            if (g == FactionFile.GuildGroups.None && factionId != 0)
            {
                FactionFile.FactionData fd;
                if (GameManager.Instance.PlayerEntity.FactionData.GetFactionData(factionId, out fd))
                    g = (FactionFile.GuildGroups)Social.GGroup(fd);
            }
            NpcInfo n = Info(tm);
            var sv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "SocialGroup", n.SocialGroup } };
            // v0.46.0: Web.txt [Sum:FellowKnows] (how much a fellow member knows of the player's place in their guild).
            if (IsFellow(n, g, factionId)) return Mathf.Clamp01(Web.Sum("FellowKnows", null, 0f, 1f, sv));
            bool hearsMore = n.SocialGroup == (int)FactionFile.SocialGroups.Underworld || n.SocialGroup == (int)FactionFile.SocialGroups.Commoners || n.SocialGroup < 0;
            // v0.46.0: Web.txt [Sum:HearsMore] (1 = street folk hear more talk; own number SocialGroup, -1 = street NPC).
            hearsMore = Web.Sum("HearsMore", null, 0f, hearsMore ? 1f : 0f, sv) >= 1f;
            var pe = GameManager.Instance.PlayerEntity;
            // v0.42.0: Web.txt [First:GuildVisibility] (Choice = the guild group, Guild = its faction id) and
            // [Sum:GuildKnown] (Choice = Public | Semi | Secret).
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Guild", factionId }, { "GuildRank", rank }, { "HearsMore", hearsMore ? 1f : 0f },
                { "NpcUnderworld", n.SocialGroup == (int)FactionFile.SocialGroups.Underworld ? 1f : 0f },
            };
            string visB = Visibility(g, factionId).ToString();
            string vis = Web.FirstWord("GuildVisibility", null, visB, null, -1, g.ToString(), vars) ?? visB;
            float share;
            switch (visB)
            {
                case "Public": share = Mathf.Clamp01(0.35f + 0.1f * rank + 0.02f * pe.Level); break;
                case "Semi": { float k = Mathf.Min(0.7f, 0.35f + 0.05f * rank); share = hearsMore ? k : k * 0.5f; break; }
                default:
                    {
                        float streetwise = pe.Skills.GetLiveSkillValue(DFCareer.Skills.Streetwise);
                        share = Mathf.Clamp(0.12f + 0.02f * rank - streetwise / 600f, 0.02f, 0.25f);
                        if (n.SocialGroup == (int)FactionFile.SocialGroups.Underworld) share *= 2f;
                        break;
                    }
            }
            if (vis == visB) share = Web.Sum("GuildKnown", null, 0f, share, vars, null, -1, vis);
            else share = Web.Sum("GuildKnown", null, 0f, 0f, vars, null, -1, vis);   // an edited visibility: no built-in to compare
            if (!Same(vis, "Secret")) return Mathf.Clamp01(share);
            return Roll(n.Key + "|guild|" + (int)g + "|" + factionId) < share ? 1f : 0f;
        }

        // Known share for the player's membership in a guild group (0 when not a member).
        public static float KnownMembership(TalkManager tm, FactionFile.GuildGroups g)
        {
            try
            {
                var gm = GameManager.Instance.GuildManager;
                if (!gm.HasJoined(g)) return 0f;
                IGuild guild = gm.GetGuild(g);
                int rank = guild != null ? guild.Rank : 0;
                int fid = guild != null ? guild.GetFactionId() : 0;
                return Known(tm, g, fid, rank);
            }
            catch { return 0f; }
        }

        // Deterministic 0..1 from a string (FNV-1a, then SplitMix64 finaliser).
        static double Roll(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; }
            h += 0x9E3779B97F4A7C15UL;
            h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
            h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
            h ^= h >> 31;
            return (h >> 11) * (1.0 / 9007199254740992.0);
        }

        // Tester log: what this NPC knows of the player's guilds, e.g. "MagesGuild 75%, GeneralPopulace hidden".
        public static string Describe(TalkManager tm)
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var kv in GameManager.Instance.GuildManager.GetMembershipData(false))
                {
                    FactionFile.GuildGroups g = (FactionFile.GuildGroups)kv.Key;
                    float k = KnownMembership(tm, g);
                    sb.Append(sb.Length > 0 ? ", " : "").Append(g == FactionFile.GuildGroups.GeneralPopulace ? "ThievesGuild" : g.ToString())
                      .Append(' ').Append(k <= 0f ? "hidden" : Mathf.RoundToInt(k * 100f) + "%");
                }
                return sb.Length > 0 ? sb.ToString() : "no guilds";
            }
            catch { return "?"; }
        }
    }
}
