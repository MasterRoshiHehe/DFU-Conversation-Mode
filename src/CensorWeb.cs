// v0.99.14 (censor step 3, user go 2026-12-23 "step 3"; spec research/censor-mixed-spec.md, decisions in
// research/npc-look-tags-brainstorm.md, USER 01:33 #6): WeeberfallCensor's Mixed look asks Conversation Mode, by
// reflection, how likely one NPC is to show its censored version. The answer comes from the web:
//   - the start is the censor's slider (Censor > CensoredChance, 0-100, default 50);
//   - Web.txt [Sum:CensorOdds] multiplies the censored ODDS (archetype, faction, Role, deity, age...), so a factor
//     of 4 turns 50% into 80% and 0.25 turns it into 20%; the slider's ends stay put (0 = nobody, 100 = everybody);
//   - Web.txt [Sum:UncensoredFloor] (about 10) keeps a chance that any NPC with both versions shows uncensored.
// The NPC is read like a witness (Witness.ContextFor: faction chain, race, gender, archetype, NpcTags, the regular
// Look Role), never the censored Look (that would ask the censor back). Stable: the same NPC gives the same answer.
// REFLECTION TARGET: WeeberfallCensor calls CensorWeb.Chance(GameObject, float). Never add an overload.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallConnect.Arena2;

namespace ConversationMode
{
    public static class CensorWeb
    {
        /// <summary>The chance (0-100) that this static NPC shows its censored version, starting from the censor's slider
        /// (baseline 0-100). -1 = Conversation Mode can't tell (not a static NPC, web not ready): the censor then uses its
        /// slider as it is.</summary>
        public static float Chance(GameObject npc, float baseline)
        {
            try
            {
                if (npc == null) return -1f;
                StaticNPC s = npc.GetComponent<StaticNPC>();
                if (s == null) return -1f;
                int map = 0, building = 0;
                try { map = GameManager.Instance.PlayerGPS.CurrentMapID; } catch { }
                try
                {
                    PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                    if (pe != null && pe.IsPlayerInsideBuilding) building = pe.BuildingDiscoveryData.buildingKey;
                }
                catch { }
                SocialContext c = Witness.ContextFor(s, Witness.StaticKey(s, map, building));
                return ChanceFor(c, baseline);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ConversationMode] Censor chance failed: " + e.Message);
                return -1f;
            }
        }

        internal static float ChanceFor(SocialContext c, float baseline)
        {
            float b = Mathf.Clamp(baseline, 0f, 100f);
            float factor = Mathf.Max(0f, Web.Sum("CensorOdds", c, 1f, Web.NoBuiltIn));
            float p;
            if (b <= 0f) p = 0f;
            else if (b >= 100f) p = 100f;
            else
            {
                float odds = b / (100f - b) * factor;
                p = 100f * odds / (1f + odds);
            }
            float floor = Mathf.Clamp(Web.Sum("UncensoredFloor", c, 10f, Web.NoBuiltIn), 0f, 100f);
            return Mathf.Clamp(Mathf.Min(p, 100f - floor), 0f, 100f);
        }

        static SocialContext Fake(int key, params int[] chain)
        {
            var c = new SocialContext { Npc = new SocialNpcRecord { Key = "S|cm-selftest-censorweb|" + key + "|0" }, NpcTags = new List<string>() };
            foreach (int id in chain) { c.FactionChain.Add(id); c.FactionTypes.Add(0); c.GuildGroups.Add((int)FactionFile.GuildGroups.GeneralPopulace); }
            return c;
        }

        // Self-test (WebSelfTest "CensorWeb"): the formula, the floor, the Role rules. Needs no censor and no NPC.
        internal static string TestRun()
        {
            var plain = Fake(1);
            float floor = Mathf.Clamp(Web.Sum("UncensoredFloor", plain, 10f, Web.NoBuiltIn), 0f, 100f);
            if (ChanceFor(plain, 0f) != 0f) return "slider 0 should give 0";
            if (Mathf.Abs(ChanceFor(plain, 100f) - (100f - floor)) > 0.01f) return "slider 100 should stop at the uncensored floor";
            float mid = ChanceFor(plain, 50f);
            if (Mathf.Abs(Web.Sum("CensorOdds", plain, 1f, Web.NoBuiltIn) - 1f) < 0.0001f && Mathf.Abs(mid - 50f) > 0.01f) return "untagged NPC at 50 gave " + mid;
            if (ChanceFor(plain, 30f) > ChanceFor(plain, 70f)) return "a higher slider must not lower the chance";
            // Role: any Role drops the Bards guild group (kept aligned), Courtesan joins the Red Lantern's group
            var bard = Fake(2, 9999);
            bard.GuildGroups[0] = (int)FactionFile.GuildGroups.Bards;
            Social.ApplyRole(bard, "Entertainer");
            if (bard.Role != "Entertainer" || bard.GuildGroups.Count != 1 || bard.GuildGroups[0] != (int)FactionFile.GuildGroups.None) return "Role did not drop the Bards group";
            var court = Fake(3);
            Social.ApplyRole(court, "Courtesan");
            if (!Web.Is("Lewd", court)) return "Role Courtesan is not in [Group:Lewd]";
            if (ChanceFor(court, 50f) >= ChanceFor(plain, 50f)) return "a Courtesan should be less likely censored";
            var child = Fake(4, 514);
            child.GuildGroups[0] = (int)FactionFile.GuildGroups.Bards;
            Social.ApplyRole(child, "Courtesan");
            if (child.Role != null || child.GuildGroups[0] != (int)FactionFile.GuildGroups.Bards) return "a Role applied to a child";
            var tagChild = Fake(5); tagChild.NpcTags.Add("Child");
            Social.ApplyRole(tagChild, "Courtesan");
            if (tagChild.Role != null) return "a Role applied to an Age:Child NPC";
            var none = Fake(6); none.GuildGroups.Add((int)FactionFile.GuildGroups.Bards); none.FactionChain.Add(9998); none.FactionTypes.Add(0);
            Social.ApplyRole(none, null);
            if (none.Role != null || none.GuildGroups[0] != (int)FactionFile.GuildGroups.Bards) return "no Role changed the NPC";
            var noble = Fake(7); noble.SocialGroup = (int)FactionFile.SocialGroups.Nobility;
            if (ChanceFor(noble, 50f) <= ChanceFor(plain, 50f)) return "a noble should be more likely censored";
            return "ok";
        }
    }
}
