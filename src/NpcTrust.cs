// Conversation Mode - trust score (v0.71.0, foundation system 3).
// ONE answer to "does this NPC trust the player?", computed when asked, never saved (no save data).
// Web.txt [Sum:Trust] (disposition, rep with the NPC's faction, legal rep, times met, archetype, tone; player tags from
// system 4 join later) -> [First:TrustBand] (own number Trust): Wary | Stranger | Neutral | Trusting.
// Web numbers: Trust, FactionRep. Web condition: TrustBand:<band>. Features read the band instead of their own checks.
// Children: trust is read normally; it never unlocks lewd or violent content (those gates stay in code).

using System.Collections.Generic;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class NpcTrust
    {
        [System.ThreadStatic] static int depth;   // [Sum:Trust] must never read Trust/TrustBand itself

        public static float Score(SocialContext c, int tone)
        {
            if (c == null || depth > 0) return 0f;
            depth++;
            try { return Web.Sum("Trust", c, 0f, Web.NoBuiltIn, null, null, tone); }
            finally { depth--; }
        }

        public static string Band(SocialContext c, int tone)
        {
            if (c == null || depth > 0) return "Neutral";
            float t = Score(c, tone);
            return Web.First("TrustBand", c, null, tone, null, new Dictionary<string, float> { { "Trust", t } }) ?? "Neutral";
        }

        // ---------------- Self-test (v0.77.4, DEV-RULES item 8; CM Auto Test run 2 asked for it) ----------------
        // Every input of [Sum:Trust] is passed as a variable (variables win over live numbers), so the result does not
        // depend on the save: band edges, the tone rows, the TimesMet cap and the outlaw legal-rep flip.
        static Dictionary<string, float> TestVars(float disp, float legal, float met)
        {
            return new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase)
            {
                { "Disposition", disp }, { "FactionRep", 10 }, { "LegalRep", legal }, { "TimesMet", met }, { "TagNudge", 0 },
                { "MemGood", 0 }, { "MemGrudge", 0 }, { "GrudgeForgive", 1 }, { "WitnessBad", 0 }, { "WitnessGood", 0 },
            };
        }

        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                var rec = new SocialNpcRecord { Key = "TEST|trust", Met = true, TimesMet = 5 };
                var c = new SocialContext { Npc = rec, NpcTags = new List<string>(), Gender = 0 };
                c.TestArch = new NpcArch { Primary = Arch.Hero, Secondary = Arch.Jester, Intensity = 1f };
                System.Func<float, float, string> band = (t, met) => Web.First("TrustBand", c, null, 1, null,
                    new Dictionary<string, float>(System.StringComparer.OrdinalIgnoreCase) { { "Trust", t }, { "TimesMet", met } });
                if (band(-10.01f, 5) != "Wary") bad.Add("wary edge " + band(-10.01f, 5));
                if (band(-10f, 5) != "Neutral") bad.Add("neutral low edge " + band(-10f, 5));
                if (band(29.99f, 5) != "Neutral") bad.Add("neutral high edge " + band(29.99f, 5));
                if (band(30f, 5) != "Trusting") bad.Add("trusting edge " + band(30f, 5));
                if (band(0f, 1) != "Stranger") bad.Add("stranger " + band(0f, 1));
                if (band(40f, 1) != "Trusting") bad.Add("trusting beats stranger " + band(40f, 1));
                if (band(-20f, 1) != "Wary") bad.Add("wary beats stranger " + band(-20f, 1));
                System.Func<int, float, float, float, float> sum = (tone, disp, legal, met) => Web.Sum("Trust", c, 0f, Web.NoBuiltIn, TestVars(disp, legal, met), null, tone);
                float polite = sum(0, 20, 30, 3), normal = sum(1, 20, 30, 3), blunt = sum(2, 20, 30, 3);
                if (!(polite > normal && normal > blunt)) bad.Add(string.Format("tone order {0:0.#}/{1:0.#}/{2:0.#}", polite, normal, blunt));
                if (System.Math.Abs(sum(1, 20, 30, 10) - sum(1, 20, 30, 25)) > 0.01f) bad.Add("TimesMet cap");
                if (sum(1, 20, 30, 5) <= sum(1, 20, 30, 4)) bad.Add("TimesMet counts");
                if (sum(1, 40, 30, 3) <= sum(1, 0, 30, 3)) bad.Add("disposition counts");
                if (sum(1, 20, 50, 3) <= sum(1, 20, 0, 3)) bad.Add("clean record helps");
                c.TestArch = new NpcArch { Primary = Arch.Outlaw, Secondary = Arch.Jester, Intensity = 1f };
                if (sum(1, 20, 50, 3) >= sum(1, 20, 0, 3)) bad.Add("outlaw flip");
                if (Score(null, 1) != 0f) bad.Add("null context");
            }
            catch (System.Exception e) { bad.Add("error " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }

        // The player's reputation with the NPC's own faction, or with the first faction up its chain that has one
        // (guild service sub-factions like the Academics carry no reputation of their own).
        public static float FactionRep(SocialContext c)
        {
            if (c == null) return 0f;
            try
            {
                var fd = GameManager.Instance.PlayerEntity.FactionData;
                if (c.NpcFaction != 0)
                {
                    int r = fd.GetReputation(c.NpcFaction);
                    if (r != 0) return r;
                }
                foreach (int id in c.FactionChain)
                {
                    int r = fd.GetReputation(id);
                    if (r != 0) return r;
                }
            }
            catch { }
            return 0f;
        }
    }
}
