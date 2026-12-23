// Conversation Mode: glance checks (v0.23.0, spec: research/social-minigame-ideas.md sections Q and R).
//
// When a conversation starts, the player may read things off the NPC at a glance. Results go ONLY to the
// known-info panel ("Looks like: ..."; v0.23.3 removed every "Seems:" line, user: identity only); nothing is written anywhere else, and a failed or gated
// glance is silent.
//   Guaranteed: obvious from uniform/robes/place (temple servants, guards, knights, guild members inside their
//               own hall). Gated by Intelligence (section R).
//   Rolled:     skill/stat formulas, seeded per NPC so the same NPC always gives the same result.
//   Never:      Thieves Guild / Dark Brotherhood are never named; a sharp, street-wise player only notices that
//               something is off, a member of the same guild recognises one of their own.
// Lie detection: when a secretive NPC deflects the Guild question (Expanded Talk), a roll may show "lying".

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;

namespace ConversationMode
{
    public static class GlanceChecks
    {
        public static bool Enabled = true;            // Immersive > GlanceChecks
        public static bool IntelligenceGate = true;   // Immersive > IntelligenceGate
        public static bool RaceAffinity = true;       // Immersive > RaceAffinity (v0.23.1)

        public const int SameRace = 15;   // spot and read, Smart
        // ---- v0.23.3 SOCIAL DESIGN RULES (HANDOFF.md "Social design rules"). One tunable block. ----
        // Personality = how you come across and how well you read people. Intelligence = what you know.
        // Social reads (race, mood, lies, bearing, a fighter's stance) lead with Personality; knowledge reads
        // (deity, knightly order, magic, witchcraft) lead with Intelligence. Neither stat alone, so a warrior
        // build is never forced into a magic stat to read a room, and a dull genius still knows the heraldry.
        public const float LeadShare = 0.7f;   // leading stat share; the other stat gets the rest
        public const int DullBelow = 10;       // either stat below this: only the loudest cases, no rolled reads
        static int Per { get { return P.Stats.LivePersonality; } }
        static int Int { get { return P.Stats.LiveIntelligence; } }
        // v0.46.0: Web.txt [Sum:SocialMind] [Sum:KnowledgeMind] [Group:Dull].
        public static int SocialMind() { return Mathf.RoundToInt(Web.Sum("SocialMind", null, 0f, Mathf.RoundToInt(LeadShare * Per + (1f - LeadShare) * Int))); }
        public static int KnowledgeMind() { return Mathf.RoundToInt(Web.Sum("KnowledgeMind", null, 0f, Web.NoBuiltIn)); }
        public static bool Dull() { return Web.Is("Dull", null); }
        // Same-race recognition is free (no roll) for a normal mind: both stats at least DullBelow.
        public static bool KnowsOwnKind() { return Per >= DullBelow && Int >= DullBelow; }

        // Class respect (user 2026-12-16): the higher society (nobility, clergy, scholars, mages) respects a
        // spark in the brain and looks down on a dullard; commoners, merchants and the underworld barely care.
        // Numbers in Web.txt [Sum:ClassWeight] / [Sum:ClassRespect]. Added to the rolled
        // reads of that NPC (and meant for any future social check: persuasion, bribes, etc.).
        public static float ClassWeight(SocialContext c) { return c == null ? 0f : Web.Sum("ClassWeight", c, 0f, Web.NoBuiltIn); }
        public static int ClassRespect(SocialContext c)
        {
            // Web.txt [Sum:ClassWeight] and [Sum:ClassRespect] (own number Weight).
            float w = ClassWeight(c);
            return Mathf.RoundToInt(Web.Sum("ClassRespect", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Weight", w } }));
        }

        // Smart rows (kinship, feuds) by KnowledgeMind: knowing old grudges is knowledge; a dull mind muddles
        // kin and old grudges (sees what it expects).
        public static float SmartScale(int intel)
        {
            return Web.Sum("SmartScale", null, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Mind", intel } });   // v0.46.0
        }

        public static string PlayerRace()
        {
            try
            {
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                string n = AboutTalk.RaceDisplay((int)p.Race);
                if (n == null && p.RaceTemplate != null) n = p.RaceTemplate.Name;
                return n;
            }
            catch { return null; }
        }

        public static int Affinity(string npcRace, out string why) { int read; return Affinity(npcRace, out read, out why); }

        // Returns the race-glance bonus; read = bonus for the other checks; why = reasons for the log.
        public static int Affinity(string npcRace, out int read, out string why)
        {
            why = null; read = 0;
            if (!RaceAffinity || npcRace == null) return 0;
            string me = PlayerRace();
            if (me == null) return 0;
            float k = SmartScale(KnowledgeMind());
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            if (Eq(me, npcRace))
            {
                sb.Append("same race x" + k.ToString("0.#"));
            }
            // v0.42.4: Web.txt [Sum:RaceSpot] / [Sum:RaceRead] (Race:<player> & NpcRace:<npc> rows; Smart = the
            // Intelligence scale for kinship and feuds; SameRace = 1 for the same race).
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Smart", k }, { "SameRace", Eq(me, npcRace) ? 1f : 0f } };
            SocialContext c = Social.Current;
            float spot = Web.Sum("RaceSpot", c, 0f, Web.NoBuiltIn, vars);
            float rd = Web.Sum("RaceRead", c, 0f, Web.NoBuiltIn, vars);
            read = Mathf.RoundToInt(rd);
            why = sb.Length > 0 ? sb.ToString() : null;
            return Mathf.RoundToInt(spot);
        }

        static bool Eq(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static int affinity;   // for the NPC of this conversation

        // Panel texts from GlanceLines.txt (writing thread), whole lines incl. "Looks like: " / "Seems: ".
        static Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            List<string> cur = null;
            foreach (string raw in (RefusalLines.ReadLines(mod, "GlanceLines.txt") ?? "").Split('\n'))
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
            Debug.Log("[ConversationMode] Glance checks: " + lines.Count + " line sections.");
        }

        // A line for this kind, the same one for this NPC every time; fallback when the file has none.
        static string Line(SocialContext c, string kind, string fallback)
        {
            List<string> pool;
            if (!lines.TryGetValue("Glance:" + kind, out pool) || pool.Count == 0) return fallback;
            return pool[(int)(Seeded(c, "line:" + kind, false) * pool.Count) % pool.Count];
        }

        // v0.87.2 face engine step 3: a sharp player notices the mask slip. [Glance:Leak:<TrueFace>:<Mask>] > [Glance:Leak:<TrueFace>]
        // (faces Ang | Hap | Neutral); built-in otherwise. Never a number.
        internal static string LeakLine(SocialContext c, string trueFace, string mask)
        {
            List<string> pool;
            // v0.88.3 (NPC Writer 2): web-tag variants first, the usual EyesUpHere.Variants chain (Race, Arch, Social, guild
            // group, deity, RedLantern/Sly/Noble, Rep...) plus "GuardLike" in front for guard-like NPCs, each on the usual
            // VariantChance roll (always-steps always): [Glance:Leak:<True>:<Mask>:<V>] > [Glance:Leak:<True>:<V>], then plain.
            if (lines != null)
            {
                int always = 0;
                var vs = new List<string>();
                try { vs = EyesUpHere.Variants(c, out always); } catch { vs = new List<string>(); always = 0; }
                bool guard = false;
                try { guard = c != null && Web.Is("GuardLike", c); } catch { }
                bool front = guard && !vs.Contains("GuardLike");
                if (front) { vs.Insert(0, "GuardLike"); if (always > 0) always++; }   // the always-steps shift one place down
                for (int i = 0; i < vs.Count; i++)
                {
                    bool must = i < always && !(front && i == 0);
                    foreach (string k in new[] { "Glance:Leak:" + trueFace + ":" + mask + ":" + vs[i], "Glance:Leak:" + trueFace + ":" + vs[i] })
                        if (lines.TryGetValue(k, out pool) && pool.Count > 0 && (must || UnityEngine.Random.value < Web.VariantChance()))
                        {
                            CMTest.Picked(k);
                            return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]);
                        }
                }
            }
            foreach (string k in new[] { "Glance:Leak:" + trueFace + ":" + mask, "Glance:Leak:" + trueFace })
                if (lines != null && lines.TryGetValue(k, out pool) && pool.Count > 0) { CMTest.Picked(k); return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]); }
            if (trueFace == "Ang") return mask == "Hap" ? "The smile doesn't reach their eyes. Something you did annoyed them." : "Behind the calm, a flash of irritation.";
            if (trueFace == "Hap") return "Their composure slips, just for a moment, into a smile.";
            return "For a moment the polite face slips, and there's nothing much behind it.";
        }

        static string DeityKey(string god)
        {
            if (god == null) return null;
            foreach (string g in new[] { "Akatosh", "Arkay", "Dibella", "Julianos", "Kynareth", "Mara", "Stendarr", "Zenithar" })
                if (god.IndexOf(g, StringComparison.OrdinalIgnoreCase) >= 0 || (g == "Zenithar" && god.Equals("Zen", StringComparison.OrdinalIgnoreCase)))
                    return g;
            return null;
        }

        static PlayerEntity P { get { return GameManager.Instance.PlayerEntity; } }
        static int Skill(DFCareer.Skills s) { return P.Skills.GetLiveSkillValue(s); }

        static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s ?? "") { h ^= ch; h *= 16777619; }
            return h;
        }

        // 0..1, the same for this NPC and salt (and day, if given).
        static float Seeded(SocialContext c, string salt, bool daily)
        {
            string key = (c.Npc != null ? c.Npc.Key : (c.Tm != null ? c.Tm.NameNPC : "?")) + "|" + salt + (daily ? "|" + Social.Today() : "");
            return (Hash(key) % 10000) / 10000f;
        }

        // A rolled check: the formula's score against a threshold, with a seeded +-5 so borderline players
        // see some NPCs and not others (fixed per NPC, no reload exploits).
        static int respect;   // ClassRespect for the NPC of this conversation
        static bool Rolled(SocialContext c, string salt, int score, int needed)
        {
            if (Dull()) return false;   // v0.23.3: low-stat floor, only loud guaranteed cases remain
            int jitter = Mathf.RoundToInt(Seeded(c, salt, false) * 10f) - 5;
            // v0.46.0: Web.txt [Sum:GlanceScore] / [Sum:GlanceNeed], Choice = the read (deity, order, mage, fighter, noble).
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Social", SocialMind() }, { "Know", KnowledgeMind() } };
            score = Mathf.RoundToInt(Web.Sum("GlanceScore", c, 0f, score, v, null, -1, salt));
            needed = Mathf.RoundToInt(Web.Sum("GlanceNeed", c, 0f, needed, null, null, -1, salt));
            return score + affinity + respect + jitter >= needed;
        }

        // Section R: guaranteed facts are only guaranteed for a normal mind. v0.23.3: the mind is the average
        // of Personality and Intelligence; either stat below DullBelow = loudest cases only (25%).
        public static bool Gate(SocialContext c, bool loud)
        {
            if (!IntelligenceGate) return true;
            return Seeded(c, "gate", true) < GateChance(c, loud);
        }

        // v0.46.0: Web.txt [Sum:GateChance] (own number Loud = 1 for a loud case: robes, armour, a uniform).
        internal static float GateChance(SocialContext c, bool loud)
        {
            return Web.Sum("GateChance", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Loud", loud ? 1f : 0f } });
        }

        static bool InChainGuild(SocialContext c, FactionFile.GuildGroups g) { return c.GuildGroups.Contains((int)g); }

        // The Thieves Guild is faction 42 (GuildGroups.GeneralPopulace with the Underworld social group).
        const int ThievesGuildId = 42;
        static bool IsThief(SocialContext c)
        {
            return c.InChain(ThievesGuildId) || (InChainGuild(c, FactionFile.GuildGroups.GeneralPopulace) && c.SocialGroup == (int)FactionFile.SocialGroups.Underworld);
        }

        static string FactionNameOfType(SocialContext c, FactionFile.FactionTypes type)
        {
            try
            {
                FactionFile.FactionData d;
                foreach (int id in c.FactionChain)
                    if (P.FactionData.GetFactionData(id, out d) && d.type == (int)type) return d.name;
            }
            catch { }
            return null;
        }

        static string FactionNameOfGroup(SocialContext c, FactionFile.GuildGroups g)
        {
            try
            {
                FactionFile.FactionData d;
                foreach (int id in c.FactionChain)
                    if (P.FactionData.GetFactionData(id, out d) && Social.GGroup(d) == (int)g) return d.name;
            }
            catch { }
            return null;
        }

        static bool InOwnHall(SocialContext c)
        {
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                if (pe == null || !pe.IsPlayerInsideBuilding) return false;
                int bf = pe.BuildingDiscoveryData.factionID;
                return bf != 0 && c.FactionChain.Contains(bf);
            }
            catch { return false; }
        }

        static bool PlayerIn(FactionFile.GuildGroups g)
        {
            try { IGuild guild = GameManager.Instance.GuildManager.GetGuild(g); return guild != null && guild.IsMember(); }
            catch { return false; }
        }

        static int BestWeapon()
        {
            int b = 0;
            foreach (DFCareer.Skills s in new[] { DFCareer.Skills.LongBlade, DFCareer.Skills.ShortBlade, DFCareer.Skills.Axe,
                DFCareer.Skills.BluntWeapon, DFCareer.Skills.Archery, DFCareer.Skills.HandToHand })
                b = Mathf.Max(b, Skill(s));
            return b;
        }

        // Called at the start of every conversation (after the race glance).
        public static void TalkStart(SocialContext c)
        {
            if (!Enabled || !AboutTalk.Enabled || c == null) return;
            int intel = Int, social = SocialMind(), know = KnowledgeMind();
            respect = ClassRespect(c);
            string affWhy;
            Affinity(c.RaceShown ?? AboutTalk.RaceDisplay(c.Race), out affinity, out affWhy);
            bool mineMember;
            string look = null, seems = null, why = "";   // seems stays null since v0.23.3

            string kind = Kind(c);
            // 1. Temples (robes, holy symbols): guaranteed; the god rolled by Intelligence + Etiquette/4 >= 25.
            if (kind == "Temple")
            {
                if (Gate(c, true))
                {
                    string god = DeityKey(FactionNameOfType(c, FactionFile.FactionTypes.God));
                    bool deity = god != null && Rolled(c, "deity", know + Skill(DFCareer.Skills.Etiquette) / 4, 25);
                    look = deity ? Line(c, "Deity:" + god, "Looks like: a servant of " + god) : Line(c, "Temple", "Looks like: a temple servant");
                    why = "temple" + (deity ? " + deity" : "");
                }
            }
            // 2. Knights (armour, heraldry) and guards (uniform): guaranteed; the order rolled by Intelligence + level.
            else if (kind == "Knight")
            {
                if (Gate(c, true))
                {
                    string order = FactionNameOfGroup(c, FactionFile.GuildGroups.KnightlyOrder);
                    bool mine = PlayerIn(FactionFile.GuildGroups.KnightlyOrder) && Retaliation.GuildRank(c, out mineMember) >= 0 && mineMember;
                    bool named = order != null && (mine || Rolled(c, "order", know + P.Level, 45));
                    look = mine ? Line(c, "Member:KnightlyOrder", "A fellow knight of your order.")
                         : named ? "Looks like: " + order : Line(c, "Knight", "Looks like: a knight");
                    why = "knight" + (named ? " + order" : "");
                }
            }
            else if (kind == "Guard")
            {
                if (Gate(c, true)) { look = Line(c, "Guard", "Looks like: a guard"); why = "guard"; }
            }
            // 3. Mages / Fighters Guild: guaranteed inside their own hall, rolled elsewhere.
            else if (kind == "Mage")
            {
                bool hall = InOwnHall(c);
                int magic = Mathf.Max(Skill(DFCareer.Skills.Alteration), Skill(DFCareer.Skills.Mysticism));
                if (PlayerIn(FactionFile.GuildGroups.MagesGuild) && (hall || Gate(c, false))) { look = Line(c, "Member:MagesGuild", "One of your guild."); why = "mage, member"; }
                else if (hall ? Gate(c, false) : Rolled(c, "mage", know + magic / 4, 50)) { look = Line(c, "MagesGuild", "Looks like: a mage"); why = hall ? "mage (hall)" : "mage (rolled)"; }
            }
            else if (kind == "Fighter")
            {
                bool hall = InOwnHall(c);
                if (PlayerIn(FactionFile.GuildGroups.FightersGuild) && (hall || Gate(c, false))) { look = Line(c, "Member:FightersGuild", "One of your guild."); why = "fighter, member"; }
                else if (hall ? Gate(c, false) : Rolled(c, "fighter", social + BestWeapon() / 4, 50)) { look = Line(c, "FightersGuild", "Looks like: a fighter"); why = hall ? "fighter (hall)" : "fighter (rolled)"; }
            }
            // 4. Secretive: never named. A member knows their own; a sharp, street-wise eye only sees something off.
            else if (kind == "Secret")
            {
                bool thief = IsThief(c);
                string k = thief ? "Thieves" : "Brotherhood";
                bool member;
                try
                {
                    IGuild guild = thief ? GameManager.Instance.GuildManager.GetGuild(ThievesGuildId) : GameManager.Instance.GuildManager.GetGuild(FactionFile.GuildGroups.DarkBrotherHood);
                    member = guild != null && guild.IsMember();
                }
                catch { member = false; }
                // v0.23.3 (user): no "Seems:" vibes in the panel; a non-member sees nothing.
                if (member) { look = Line(c, "Member:" + k, thief ? "One of us." : "One of the Family."); why = "secret, member"; }
            }
            // Witches / necromancers: v0.23.3 removed (it was a "Seems:" vibe line; panel = identity only).
            // 5. Nobles (clothes, bearing): rolled by Etiquette + Mercantile/4.
            if (look == null && Web.Is("LooksNoble", c, c.SocialGroup == (int)FactionFile.SocialGroups.Nobility)
                && Rolled(c, "noble", Skill(DFCareer.Skills.Etiquette) + Skill(DFCareer.Skills.Mercantile) / 4, 45))
            { look = Line(c, "Noble", "Looks like: a noble"); why += (why.Length > 0 ? ", " : "") + "noble"; }

            // 6. Mood: removed v0.23.3 (user never wanted "Seems:" in the panel: name, race, faction, class only).

            AboutTalk.SetGlance("Look", look);
            AboutTalk.SetGlance("Seems", null);
            Debug.Log(string.Format("[ConversationMode] Glance: looks like {0}, seems {1} ({2}; Personality {6}, Intelligence {3}, social {7}, knowledge {8}{9}, class respect {10:+0;-0;0}, race bonus {4:+0;-0;0}{5}).",
                look ?? "-", seems ?? "-", why.Length > 0 ? why : "nothing obvious", intel, affinity, affWhy != null ? " " + affWhy : "",
                Per, social, know, Dull() ? ", DULL: loud cases only" : "", respect));
        }

        // v0.46.0: Web.txt [First:GlanceKind]: what the NPC visibly is (Temple, Knight, Guard, Mage, Fighter, Secret).
        internal static string Kind(SocialContext c)
        {
            return Web.First("GlanceKind", c);
        }

        // Expanded Talk: a secretive NPC just deflected the Guild question.
        public static void Deflected(SocialContext c)
        {
            if (!Enabled || c == null) return;
            if (Dull()) { if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Lie check: a stat below " + DullBelow + " -> not noticed."); return; }
            int score = SocialMind() + Skill(DFCareer.Skills.Streetwise) / 4 + P.Stats.LiveLuck / 10 + ClassRespect(c);
            float dq = Seeded(c, "deception", false);
            int deception = 40 + Mathf.RoundToInt(dq * 30f);
            // v0.46.0: Web.txt [Sum:LieSpotScore] / [Sum:LieDeception] (own number Quirk 0..1, fixed per NPC).
            score = Mathf.RoundToInt(Web.Sum("LieSpotScore", c, 0f, score, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Social", SocialMind() } }));
            deception = Mathf.RoundToInt(Web.Sum("LieDeception", c, 0f, deception, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Quirk", dq } }));
            bool caught = score >= deception;
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Lie check: {0} vs deception {1} -> {2}.", score, deception, caught ? "lying" : "not noticed"));
            // v0.23.3: log only, nothing in the panel (user: no "Seems:" lines). Kept for future social features.
        }
    }
}
