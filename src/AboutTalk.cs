// Conversation Mode v0.21.0: Expanded Talk, ask NPCs about themselves.
// Spec: research/social-minigame-ideas.md sections L, M, N, O.
// Five extra rows at the end of the Talk list: Who are you (only when Advanced Dialogue has no such topic) /
// What do you do here / Which guild do you serve / What are you / What do you think of <player's race>.
// Answers come from AboutLines.txt and are a pure function of the NPC (name seed), the building and the question,
// so the same NPC always gives the same answer. What the player learns is kept per NPC with the save game
// (static NPCs only) and shown in a small "known info" list under the name.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public static class AboutTalk
    {
        public static bool Enabled = true;     // Immersive > AskAboutThem
        public static bool ShowKnown = true;   // Immersive > ShowKnownInfo

        public enum Q { Who = 0, Role = 1, Guild = 2, Race = 3, Opinion = 4, Age = 5 }   // v0.65.0: + Age
        static readonly string[] QName = { "Who", "Role", "Guild", "Race", "Opinion", "Age" };
        public const int QuestionCount = 6;
        static readonly string[] AgeQuestion = { "If I may ask, how old are you?", "How old are you?", "How old are you, then?" };

        static Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string> styles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // ---------------- Lines ----------------
        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            styles.Clear();
            string text = RefusalLines.ReadLines(mod, "AboutLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ArchAboutLines.txt") + "\n" + RefusalLines.ReadLines(mod, "AgeLines.txt") + "\n" + RefusalLines.ReadLines(mod, "NameLines.txt");   // v0.69.6: + stage age lines; v0.70.1: + name forms
            List<string> cur = null;
            bool styleSection = false;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    styleSection = k.Equals("About:Styles", StringComparison.OrdinalIgnoreCase);
                    if (!lines.TryGetValue(k, out cur)) { cur = new List<string>(); lines[k] = cur; }
                    continue;
                }
                if (styleSection)
                {
                    // "ThievesGuild = Secretive", "Type:Temple = Proud", "Social:Merchants = Neutral", "Faction:1300 = Neutral"
                    int eq = l.IndexOf('=');
                    if (eq > 0) styles[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
            Debug.Log("[ConversationMode] Expanded Talk: " + lines.Count + " line sections" + (styles.Count > 0 ? ", " + styles.Count + " style overrides" : "") + ".");
        }

        // Built-in fallbacks (used only when AboutLines.txt has no section for a line).
        static readonly Dictionary<string, string[]> defaults = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "About:Question:Who:Polite", new[] { "May I ask your name?" } },
            { "About:Question:Who:Normal", new[] { "Who are you?" } },
            { "About:Question:Who:Blunt", new[] { "Who are you, then?" } },
            { "About:Question:Role:Polite", new[] { "If I may ask, what do you do?" } },
            { "About:Question:Role:Normal", new[] { "What do you do here?" } },
            { "About:Question:Role:Blunt", new[] { "So what do you do?" } },
            { "About:Question:Guild:Polite", new[] { "Pardon me, which order do you serve?" } },
            { "About:Question:Guild:Normal", new[] { "Which guild are you with?" } },
            { "About:Question:Guild:Blunt", new[] { "You with a guild or what?" } },
            { "About:Question:Race:Polite", new[] { "May I ask where your people are from?" } },
            { "About:Question:Race:Normal", new[] { "What are you?" } },
            { "About:Question:Race:Blunt", new[] { "What are you supposed to be?" } },
            { "About:Question:Opinion:Polite", new[] { "What is your opinion of the %target?" } },
            { "About:Question:Opinion:Normal", new[] { "What do you think of %target folk?" } },
            { "About:Question:Opinion:Blunt", new[] { "What's your problem with the %target?" } },
            { "About:Who", new[] { "I'm %npc." } },
            { "About:Role", new[] { "I get by, like most folk." } },
            { "About:Guild:Proud", new[] { "I serve %faction, and proudly." } },
            { "About:Guild:Neutral", new[] { "%faction, if you must know." } },
            { "About:Guild:Secretive", new[] { "Guild? I don't know what you mean." } },
            { "About:Guild:Truth", new[] { "Very well. I serve %faction. Keep it to yourself." } },
            { "About:Race", new[] { "%nrace. You can see that for yourself." } },
            { "About:Opinion", new[] { "The %target? Some are good, some not. Like anyone." } },
            { "About:Repeat", new[] { "As I said before." } },
            { "About:Exit", new[] { "I would rather not say. Ask me something else." } },
            { "About:Curt", new[] { "No." } },
        };

        static string Mood(SocialContext c)
        {
            string band = NpcDisposition.Band(c, c.Disposition);   // v0.46.0: Web.txt [First:MoodBand]
            return Face.LineMoodWord(band == "Low" ? "Angry" : band == "High" ? "Happy" : "Neutral");   // v0.90.2
        }

        // v0.46.0: Web.txt [Group:AboutGuarded] (sensitive questions get deflected), [Group:AboutCurt] (the deflection is
        // a flat "No."), [Sum:PryLimit] (sensitive questions a day before it annoys) and [Group:GuildTruth] (a secretive
        // NPC tells the truth; own numbers Member, GuildRank, OpenedUp).
        // v0.51.2 TONE RULE: [Sum:AboutGuard] starts from the group's answer and lets the tone tip it (polite asking softens a
        // mild dislike, blunt prying makes the lukewarm clam up).
        // v0.67.23: Web [First:AgeReveal] with the live tone (it used to get -1, so its Tone rows never fired).
        internal static string AgeRevealKind(SocialContext c, float roll)
        {
            string k = Web.FirstWord("AgeReveal", c, "Vague", null, ConversationModeMain.CurTone(), NpcAge.Stage(c), new Dictionary<string, float> { { "Roll", roll } }) ?? "Vague";
            return k == "Number" ? "Vague" : k;   // v0.69.2 (user): never a number (v0.69.6: Lie = a vague false claim)
        }

        internal static bool Guarded(SocialContext c) { return Guarded(c, ConversationModeMain.CurTone()); }
        internal static bool Guarded(SocialContext c, int tone)
        {
            float start = Web.Is("AboutGuarded", c) ? 1f : 0f;
            return Web.Sum("AboutGuard", c, start, Web.NoBuiltIn, null, tone) >= 1f;
        }
        internal static bool Curt(SocialContext c) { return Web.Is("AboutCurt", c); }
        internal static int PryLimit(SocialContext c) { return Mathf.RoundToInt(Web.Sum("PryLimit", c, 0f, Web.NoBuiltIn, null, ConversationModeMain.CurTone())); }
        internal static bool GuildTruth(SocialContext c, bool member, int rank, bool openedUp)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Member", member ? 1f : 0f }, { "GuildRank", rank }, { "OpenedUp", openedUp ? 1f : 0f } };
            return Web.Sum("GuildTruth", c, 0f, Web.NoBuiltIn, v) >= 1f;
        }

        static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s ?? "") { h ^= ch; h *= 16777619; }
            return h;
        }

        static string BuildingKey()
        {
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                if (pe != null && pe.IsPlayerInsideBuilding) return pe.BuildingDiscoveryData.buildingKey.ToString();
            }
            catch { }
            return "out";
        }

        static string NpcKey(SocialContext c)
        {
            return c != null && c.Npc != null ? c.Npc.Key : (c != null && c.Tm != null ? c.Tm.NameNPC : "?");
        }

        // Seeded version of the EyesUpLines picker: same variant order (extras first, then deity/guild "always",
        // then the 70% variants), but every roll comes from the NPC + building + question seed.
        // v0.39.10 (user: a Red Lantern dancer said she does craftwork): the archetype's Role lines described an
        // occupation of their own (Creator = crafts, Sage = study...). For "what do you do" the job comes first:
        // archetype pools are used only for lines written around the job (%job / %ajob).
        static string Pick(SocialContext c, string kind, List<string> extras, int extrasAlways, System.Random rng, string fallbackKind = null, bool jobOnly = false)
        {
            int always;
            List<string> v = new List<string>();
            if (extras != null) v.AddRange(extras);
            List<string> std = EyesUpHere.Variants(c, out always);
            v.AddRange(std);
            int alwaysCount = (extras != null ? Mathf.Min(extrasAlways, extras.Count) : 0);
            List<string> pool = null, special;
            string took = null;
            for (int i = 0; i < v.Count && pool == null; i++)
            {
                if (!lines.TryGetValue(kind + ":" + v[i], out special) || special.Count == 0) continue;
                if (jobOnly && v[i].StartsWith("Arch:", StringComparison.Ordinal))
                {
                    special = special.FindAll(l => l.Contains("%job") || l.Contains("%ajob"));
                    if (special.Count == 0) continue;
                }
                bool isAlways = i < alwaysCount || (i >= (extras != null ? extras.Count : 0) && i - (extras != null ? extras.Count : 0) < always);
                if (isAlways || rng.NextDouble() < 0.7) { pool = special; took = kind + ":" + v[i]; }
            }
            if (pool == null && (!lines.TryGetValue(kind, out pool) || pool.Count == 0))
            {
                pool = null;
                string fb = fallbackKind ?? kind;
                // Drop trailing parts until something exists (About:Guild:Proud:Happy -> About:Guild:Proud -> ...)
                for (string k = fb; k.IndexOf(':') > 0 && pool == null; k = k.Substring(0, k.LastIndexOf(':')))
                {
                    List<string> p;
                    if (k != kind && lines.TryGetValue(k, out p) && p.Count > 0) { pool = p; took = k; break; }
                    string[] d;
                    if (defaults.TryGetValue(k, out d)) { pool = new List<string>(d); took = k + " (built-in)"; break; }
                }
                if (pool == null) return null;
            }
            CMTest.Picked(took ?? kind);   // v0.77.6 CM Auto Test
            return pool[rng.Next(pool.Count)];
        }

        // v0.69.6: only the variant sections of a key (same order and 70% rolls as Pick), null when none is used.
        static string VariantOnly(SocialContext c, string kind, List<string> extras, int extrasAlways, System.Random rng)
        {
            int always;
            List<string> v = new List<string>();
            if (extras != null) v.AddRange(extras);
            v.AddRange(EyesUpHere.Variants(c, out always));
            int alwaysCount = extras != null ? Mathf.Min(extrasAlways, extras.Count) : 0;
            for (int i = 0; i < v.Count; i++)
            {
                List<string> special;
                if (!lines.TryGetValue(kind + ":" + v[i], out special) || special.Count == 0) continue;
                bool isAlways = i < alwaysCount || (i >= (extras != null ? extras.Count : 0) && i - (extras != null ? extras.Count : 0) < always);
                if (isAlways || rng.NextDouble() < 0.7) { CMTest.Picked(kind + ":" + v[i]); return special[rng.Next(special.Count)]; }
            }
            return null;
        }

        static System.Random Rng(SocialContext c, string what)
        {
            return new System.Random((int)(Hash(NpcKey(c) + "|" + BuildingKey() + "|" + what) & 0x7fffffff));
        }

        static string RaceName(int race)
        {
            switch ((Races)race)
            {
                case Races.DarkElf: return "Dark Elf";
                case Races.HighElf: return "High Elf";
                case Races.WoodElf: return "Wood Elf";
                default: return Enum.IsDefined(typeof(Races), race) ? ((Races)race).ToString() : null;
            }
        }

        static string PlayerRaceName()
        {
            try
            {
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                if (p.RaceTemplate != null && !string.IsNullOrEmpty(p.RaceTemplate.Name)) return p.RaceTemplate.Name;
                return RaceName((int)p.Race);
            }
            catch { return "traveller"; }
        }

        static string FactionName(SocialContext c)
        {
            try
            {
                FactionFile.FactionData d;
                // The first faction of the chain that is a guild/order/temple, else the NPC's own faction.
                foreach (int id in c.FactionChain)
                    if (GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d)
                        && (Social.GGroup(d) == (int)FactionFile.GuildGroups.MagesGuild || Social.GGroup(d) == (int)FactionFile.GuildGroups.FightersGuild
                            || Social.GGroup(d) == (int)FactionFile.GuildGroups.KnightlyOrder || Social.GGroup(d) == (int)FactionFile.GuildGroups.HolyOrder
                            || Social.GGroup(d) == (int)FactionFile.GuildGroups.DarkBrotherHood || Social.GGroup(d) == (int)FactionFile.GuildGroups.Witches
                            || Social.GGroup(d) == (int)FactionFile.GuildGroups.Necromancers || (Social.GGroup(d) == (int)FactionFile.GuildGroups.Bards && c.Role == null)   // v0.99.14 the bard fix
                            || d.type == (int)FactionFile.FactionTypes.Temple || id == 42))
                        return d.name;
                if (c.NpcFaction != 0 && GameManager.Instance.PlayerEntity.FactionData.GetFactionData(c.NpcFaction, out d))
                    return d.name;
            }
            catch { }
            return "no one in particular";
        }

        // v0.22.3: the race the player sees, from the NPC's name bank (NPCFR sets it per replacement; the orc name
        // bank uses Monster1 = 8). Vanilla NPCs get their region's bank.
        public static string RaceFromNameBank(int bank)
        {
            switch (bank)
            {
                case 0: return "Breton";
                case 1: return "Redguard";
                case 2: return "Nord";
                case 3: return "Dark Elf";
                case 4: return "High Elf";
                case 5: return "Wood Elf";
                case 6: return "Khajiit";
                case 7: return "Imperial";
                case 8: return "Orc";
                default: return null;
            }
        }

        public static string RaceDisplay(int race) { return RaceName(race); }

        // v0.64.6 (tester Atlas: NPCs still Breton after removing incompatible NPCFR jsons): one line per talk open with
        // every race source, and saved race facts that no longer match the NPC's race now are corrected (a race seen or
        // told while other replacement jsons were loaded stays in the save otherwise).
        static void RaceCheck(SocialContext c, string race)
        {
            try
            {
                string bank = "?", engine = RaceName(c.Race) ?? c.Race.ToString(), flat = "?";
                if (c.Tm != null && c.Tm.StaticNPC != null)
                {
                    var d = c.Tm.StaticNPC.Data;
                    bank = d.nameBank.ToString() + " (" + (int)d.nameBank + ")";
                    flat = d.billboardArchiveIndex + "." + d.billboardRecordIndex;
                }
                Dictionary<string, string> f = IsStatic(c) ? Facts(c.Npc.Key, false) : null;
                string told = null, seen = null;
                if (f != null) { f.TryGetValue("Race", out told); f.TryGetValue("RaceSeen", out seen); }
                string msg = string.Format("Race check: {0} ({1}), flat {2}: shown {3} from name bank {4}; engine race {5}; saved told {6}, saved seen {7}.",
                    c.Tm != null ? c.Tm.NameNPC : "?", c.Npc != null ? c.Npc.Key : "?", flat, race ?? "none", bank, engine, told ?? "-", seen ?? "-");
                Debug.Log("[ConversationMode] " + msg);
                FreezeWatch.Step(msg);
                if (f == null || string.IsNullOrEmpty(race)) return;
                bool fixedAny = false;
                if (!string.IsNullOrEmpty(seen) && !string.Equals(seen, race, StringComparison.OrdinalIgnoreCase)) { f.Remove("RaceSeen"); fixedAny = true; }
                if (!string.IsNullOrEmpty(told) && !string.Equals(told, race, StringComparison.OrdinalIgnoreCase) && RaceFromText(told) != null && RaceFromText(told) != race) { f["Race"] = race; fixedAny = true; }
                if (fixedAny)
                {
                    factsVersion++;
                    Debug.Log("[ConversationMode] Race check: saved race (" + (told ?? seen) + ") no longer matches this NPC (" + race + "); corrected.");
                }
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Race check failed: " + e.Message); }
        }

        // a saved race fact as one of our race names (null when it isn't one, e.g. a free-text answer)
        static string RaceFromText(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            foreach (string r in new[] { "Breton", "Redguard", "Nord", "Dark Elf", "High Elf", "Wood Elf", "Khajiit", "Argonian", "Orc", "Imperial" })
                if (v.IndexOf(r, StringComparison.OrdinalIgnoreCase) >= 0) return r;
            foreach (var kv in CreatureRace.All)   // v0.78.1
                if (v.IndexOf(kv.Value, StringComparison.OrdinalIgnoreCase) >= 0) return kv.Value;
            return null;
        }

        // Races you can tell apart at a glance. A human-looking Breton, Nord or Imperial needs asking.
        static readonly HashSet<string> Distinct = new HashSet<string> { "Orc", "Redguard", "Dark Elf", "High Elf", "Wood Elf", "Khajiit", "Argonian" };
        public const int GlanceNeeded = 40;   // "about average"; SocialMind + Streetwise/4 + race bonus

        static string Shown(SocialContext c) { return !string.IsNullOrEmpty(c.RaceShown) ? c.RaceShown : RaceName(c.Race); }

        // At the start of a talk: a visibly distinct race is known without asking if the player is sharp enough
        // (Intelligence; Streetwise gives a street-smart but dim character some insight). Shown in the known-info
        // box, no logbook note, and asking still gets the NPC's own answer.
        public static void Glance(SocialContext c)
        {
            if (!Enabled || c == null) return;
            string race = Shown(c);
            RaceCheck(c, race);
            if (race == null) return;
            string why;
            int bonus = GlanceChecks.Affinity(race, out why);
            // v0.23.1: kin recognise their own even among the human-looking races (Breton, Nord, Imperial).
            bool sameRace = string.Equals(GlanceChecks.PlayerRace(), race, StringComparison.OrdinalIgnoreCase) && GlanceChecks.RaceAffinity
                            ;
            if (!Distinct.Contains(race) && !CreatureRace.IsCreature(race) && !sameRace) return;   // v0.78.1: creatures show at a glance
            Dictionary<string, string> f = CurrentFacts(true);
            if (f == null || f.ContainsKey("Race") || f.ContainsKey("RaceSeen")) return;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            // v0.23.3 (Social design rules): race is a social read = SocialMind (70% Personality, 30% Intelligence)
            // + Streetwise/4 + race bonus. Same race is free for a normal mind (both stats >= 10), else it fails.
            // A dull mind (either stat < 10) only gets the loud cases: 25% seeded, no roll.
            int social = GlanceChecks.SocialMind(), street = p.Skills.GetLiveSkillValue(DFCareer.Skills.Streetwise);
            int score = social + street / 4 + bonus;
            bool ok; string how;
            if (sameRace) { ok = GlanceChecks.KnowsOwnKind(); how = ok ? "same race, free" : "same race, a stat below 10"; }
            else if (GlanceChecks.Dull()) { ok = GlanceChecks.Gate(c, true); how = "dull mind, loud cases only"; }
            else { ok = score >= GlanceNeeded; how = "rolled"; }
            Debug.Log(string.Format("[ConversationMode] Race glance: {0}, social {1} (Per {9}, Int {10}) + Streetwise {2}/4 + race bonus {3:+0;-0;0} ({4}, player {5}) = {6} (needs {7}; {11}) -> {8}.",
                race, social, street, bonus, why ?? "none", GlanceChecks.PlayerRace() ?? "?", score, GlanceNeeded, ok ? "seen" : "not seen",
                p.Stats.LivePersonality, p.Stats.LiveIntelligence, how));
            if (!ok) return;
            f["RaceSeen"] = race;
            factsVersion++;
        }

        // v0.39.10: the NPC's job as a lower-case noun for %job lines ("dancer", "priestess", "merchant").
        public static string JobNoun(SocialContext c)
        {
            return Web.First("JobNoun", c) ?? "worker";   // Web.txt [First:JobNoun] (v0.48.0: the only rule)
        }


        static string RoleShort(SocialContext c)
        {
            string b = RoleShortBuiltIn(c);
            return Web.FirstWord("RoleShort", c, b) ?? b;   // v0.42.0: Web.txt [First:RoleShort]
        }

        static string RoleShortBuiltIn(SocialContext c)
        {
            if (c.FactionTypes.Contains((int)FactionFile.FactionTypes.Temple)) return "Temple";
            if (c.FactionTypes.Contains((int)FactionFile.FactionTypes.KnightlyGuard)) return "Guard";
            if (c.GuildGroups.Contains((int)FactionFile.GuildGroups.MagesGuild)) return "Mage";
            if (c.GuildGroups.Contains((int)FactionFile.GuildGroups.FightersGuild)) return "Fighter";
            if (c.GuildGroups.Contains((int)FactionFile.GuildGroups.KnightlyOrder)) return "Knight";
            if (c.GuildGroups.Contains((int)FactionFile.GuildGroups.Bards)) return "Bard";
            switch ((FactionFile.SocialGroups)c.SocialGroup)
            {
                case FactionFile.SocialGroups.Merchants: return "Merchant";
                case FactionFile.SocialGroups.Scholars: return "Scholar";
                case FactionFile.SocialGroups.Nobility: return "Noble";
                case FactionFile.SocialGroups.Underworld: return "Keeps to the shadows";
                case FactionFile.SocialGroups.Commoners: return "Commoner";
            }
            return "Gets by";
        }

        // Proud / Neutral / Secretive, from the [About:Styles] table, else the defaults below.
        static string Style(SocialContext c)
        {
            string s;
            if (c.NpcFaction != 0 && styles.TryGetValue("Faction:" + c.NpcFaction, out s)) return s;
            foreach (int g in c.GuildGroups)
                if (Enum.IsDefined(typeof(FactionFile.GuildGroups), g) && styles.TryGetValue(Enum.GetName(typeof(FactionFile.GuildGroups), g), out s)) return s;
            foreach (int t in c.FactionTypes)
                if (Enum.IsDefined(typeof(FactionFile.FactionTypes), t) && styles.TryGetValue("Type:" + Enum.GetName(typeof(FactionFile.FactionTypes), t), out s)) return s;
            if (Enum.IsDefined(typeof(FactionFile.SocialGroups), c.SocialGroup) && styles.TryGetValue("Social:" + Enum.GetName(typeof(FactionFile.SocialGroups), c.SocialGroup), out s)) return s;

            string b = StyleBuiltIn(c);
            return Web.FirstWord("AboutStyle", c, b) ?? b;   // v0.42.0: Web.txt [First:AboutStyle] (after AboutLines' [About:Styles])
        }

        static string StyleBuiltIn(SocialContext c)
        {
            if (c.InChain(42) || c.GuildGroups.Contains((int)FactionFile.GuildGroups.DarkBrotherHood)
                || c.GuildGroups.Contains((int)FactionFile.GuildGroups.Witches) || c.GuildGroups.Contains((int)FactionFile.GuildGroups.Necromancers)
                || c.FactionTypes.Contains((int)FactionFile.FactionTypes.WitchesCoven) || c.FactionTypes.Contains((int)FactionFile.FactionTypes.VampireClan)
                || c.FactionTypes.Contains((int)FactionFile.FactionTypes.Thieves))
                return "Secretive";
            if (c.FactionTypes.Contains((int)FactionFile.FactionTypes.Temple) || c.FactionTypes.Contains((int)FactionFile.FactionTypes.KnightlyGuard)
                || c.FactionTypes.Contains((int)FactionFile.FactionTypes.Courts)
                || c.GuildGroups.Contains((int)FactionFile.GuildGroups.MagesGuild) || c.GuildGroups.Contains((int)FactionFile.GuildGroups.FightersGuild)
                || c.GuildGroups.Contains((int)FactionFile.GuildGroups.KnightlyOrder) || c.GuildGroups.Contains((int)FactionFile.GuildGroups.HolyOrder)
                || c.SocialGroup == (int)FactionFile.SocialGroups.Nobility)
                return "Proud";
            return "Neutral";
        }

        // v0.38.3 (user): an NPC working where its trade is plain to see (a Red Lantern dancer in the house, a guild member
        // in its own hall, a merchant in a shop) doesn't play coy about what it does or whom it serves.
        public static bool OnTheJob(SocialContext c)
        {
            try
            {
                PlayerEnterExit pe = GameManager.Instance.PlayerEnterExit;
                if (c == null || pe == null || !pe.IsPlayerInsideBuilding || c.Tm == null || c.Tm.CurrentNPCType != TalkManager.NPCType.Static) return false;
                if (Web.Is("Lewd", c)) return true;
                int bf = pe.BuildingDiscoveryData.factionID;
                // v0.39.10: dancers perform where they're found (Red Lantern halls, taverns)
                if (c.NpcFaction == 515 && (bf == 1300 || pe.BuildingType == DFLocation.BuildingTypes.Tavern)) return true;
                if (bf != 0 && (c.InChain(bf) || bf == c.NpcFaction)) return true;
                if (bf != 0)
                {
                    FactionFile.FactionData fd;
                    if (GameManager.Instance.PlayerEntity.FactionData.GetFactionData(bf, out fd) && Social.GGroup(fd) > 0 && c.GuildGroups.Contains(Social.GGroup(fd))) return true;
                }
                if (c.SocialGroup == (int)FactionFile.SocialGroups.Merchants)
                {
                    DFLocation.BuildingTypes t = pe.BuildingType;
                    if (t == DFLocation.BuildingTypes.Tavern || t == DFLocation.BuildingTypes.Bank || t == DFLocation.BuildingTypes.Alchemist
                        || t == DFLocation.BuildingTypes.Armorer || t == DFLocation.BuildingTypes.Bookseller || t == DFLocation.BuildingTypes.ClothingStore
                        || t == DFLocation.BuildingTypes.FurnitureStore || t == DFLocation.BuildingTypes.GemStore || t == DFLocation.BuildingTypes.GeneralStore
                        || t == DFLocation.BuildingTypes.PawnShop || t == DFLocation.BuildingTypes.WeaponSmith || t == DFLocation.BuildingTypes.Library)
                        return true;
                }
            }
            catch { }
            return false;
        }

        static bool HasOpen(string prefix)
        {
            foreach (string k in lines.Keys)
                if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The tone the player asked in (Polite / Normal / Blunt).
        static string AskTone()
        {
            try
            {
                var f = typeof(TalkManager).GetField("currentTalkTone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                object v = f != null && TalkManager.Instance != null ? f.GetValue(TalkManager.Instance) : null;
                string s = v != null ? v.ToString() : "Normal";
                return s == "Polite" || s == "Blunt" ? s : "Normal";
            }
            catch { return "Normal"; }
        }

        // v0.40.0: a response (apology, bribe, threat, smooth talk) after a deflection: it answers personal questions today.
        internal static readonly Dictionary<string, int> openedUp = new Dictionary<string, int>();
        public static bool ForceOnce;
        public static void OpenUp(SocialContext c) { if (c != null) openedUp[NpcKey(c)] = Social.Today(); }
        static bool OpenedUp(SocialContext c) { int d; return c != null && openedUp.TryGetValue(NpcKey(c), out d) && d == Social.Today(); }

        static List<string> Extras(SocialContext c)
        {
            List<string> e = new List<string>();
            if (c.InChain(42)) e.Add("ThievesGuild");
            if (c.InChain(515)) e.Add("Faction:Dancers");   // v0.39.11: dancers' own Role lines (writer)
            return Web.List("AboutExtras", c, e);   // v0.42.0: Web.txt [List:AboutExtras] (extra line variants)
        }

        static string Fill(SocialContext c, string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            string full = c.Tm != null ? c.Tm.NameNPC ?? "" : "";
            string first = full.Split(' ')[0];
            if (line.Contains("%ajob") || line.Contains("%job"))
            {
                string job = JobNoun(c);
                if (string.IsNullOrEmpty(job)) job = "worker";   // v0.60.9 (audit): empty [First:JobNoun] threw
                string ajob = ("aeiou".IndexOf(job[0]) >= 0 ? "an " : "a ") + job;
                // v0.39.10 (writer): a token that starts a sentence is capitalised ("%ajob. Obviously." -> "A dancer. ...").
                line = System.Text.RegularExpressions.Regex.Replace(line, @"(^|[.!?]\s+)?%(ajob|job)", mm =>
                {
                    string v = mm.Groups[2].Value == "ajob" ? ajob : job;
                    if (mm.Groups[1].Success) v = char.ToUpperInvariant(v[0]) + v.Substring(1);
                    return (mm.Groups[1].Success ? mm.Groups[1].Value : "") + v;
                });
            }
            if (line.Contains("%first") || line.Contains("%last") || line.Contains("%title") || line.Contains("%full"))
            {
                // v0.70.0 name forms: %first / %last / %title (function title, Lord/Lady, honorific) / %full
                string f0, l0, tw;
                NameReveal.Split(full, out f0, out l0);
                NameReveal.Title(c, out tw);
                line = line.Replace("%first", f0).Replace("%last", l0.Length > 0 ? l0 : f0).Replace("%title", tw).Replace("%full", full);
            }
            line = line.Replace("%npc", first).Replace("%target", PlayerRaceName())
                       .Replace("%nrace", Shown(c) ?? "").Replace("%faction", FactionName(c));
            return RefusalLines.PlayerTokens(line);
        }

        // ---------------- Learned (saved per static NPC) ----------------
        static readonly Dictionary<string, Dictionary<string, string>> learned = new Dictionary<string, Dictionary<string, string>>();
        internal static readonly Dictionary<string, string> sessionFacts = new Dictionary<string, string>();   // mobile NPCs: this talk only
        internal static readonly Dictionary<string, int> pried = new Dictionary<string, int>();                // sensitive asks per NPC today
        internal static int priedDay = -1;

        public static List<LearnedFact> Export()
        {
            List<LearnedFact> l = new List<LearnedFact>();
            foreach (var kv in learned)
                foreach (var f in kv.Value)
                    l.Add(new LearnedFact { Key = kv.Key, Field = f.Key, Value = f.Value });
            return l;
        }

        public static void Import(List<LearnedFact> facts)
        {
            learned.Clear();
            if (facts == null) return;
            foreach (LearnedFact f in facts)
            {
                if (f == null || string.IsNullOrEmpty(f.Key) || string.IsNullOrEmpty(f.Field)) continue;
                Facts(f.Key, true)[f.Field] = f.Value ?? "";
            }
            // v0.70.0 (user): old name knowledge is reset with the name-form system; a "Name" without "NameForm" is pre-0.70.
            int reset = 0;
            foreach (var d in learned.Values)
                if (d.ContainsKey("Name") && !d.ContainsKey("NameForm")) { d.Remove("Name"); reset++; }
            if (reset > 0) Debug.Log("[ConversationMode] Name: " + reset + " old learned name(s) reset (v0.70.0 name forms).");
        }

        internal static Dictionary<string, string> FactsByKey(string key, bool create) { return string.IsNullOrEmpty(key) ? null : Facts(key, create); }
        internal static void ForgetKey(string key) { if (!string.IsNullOrEmpty(key)) learned.Remove(key); }   // self-test scratch records

        static Dictionary<string, string> Facts(string key, bool create)
        {
            Dictionary<string, string> d;
            if (!learned.TryGetValue(key, out d) && create) { d = new Dictionary<string, string>(); learned[key] = d; }
            return d;
        }

        static bool IsStatic(SocialContext c)
        {
            return c != null && c.Tm != null && c.Tm.CurrentNPCType == TalkManager.NPCType.Static && c.Npc != null;
        }

        static Dictionary<string, string> CurrentFacts(bool create)
        {
            SocialContext c = Social.Current;
            if (c == null) return null;
            return IsStatic(c) ? Facts(c.Npc.Key, create) : sessionFacts;
        }

        static void Remember(SocialContext c, string field, string value, string answerForLog)
        {
            Dictionary<string, string> f = CurrentFacts(true);
            if (f == null) return;
            bool isNew = !f.ContainsKey(field);
            f[field] = value;
            factsVersion++;
            // v0.22.4 (user): nothing is ever written to the player's logbook; that is the player's to keep.
        }

        public static int factsVersion;

        // v0.23.0: glance check results ("Look", "Seems"), whole panel lines. null clears.
        public static void SetGlance(string key, string text)
        {
            Dictionary<string, string> f = CurrentFacts(true);
            if (f == null) return;
            string k = "Glance:" + key;
            string old;
            f.TryGetValue(k, out old);
            if (text == null) f.Remove(k); else f[k] = text;
            if (old != text) factsVersion++;
        }

        // v0.61.0 (user): "if it is a service NPC, whenever I have interacted with whatever service they provide, that should
        // be permanently in the npc info panel". One saved field per static NPC, the used services' labels joined by "|".
        public static void NoteService(string label)
        {
            if (string.IsNullOrEmpty(label)) return;
            label = label.Trim().TrimEnd('.', '!', '?', ':');
            Dictionary<string, string> f = CurrentFacts(true);
            if (f == null || label.Length == 0) return;
            string old;
            f.TryGetValue("Services", out old);
            foreach (string u in (old ?? "").Split('|'))
                if (string.Equals(u, label, StringComparison.OrdinalIgnoreCase)) return;
            f["Services"] = string.IsNullOrEmpty(old) ? label : old + "|" + label;
            factsVersion++;
        }

        public static void TalkEnd()
        {
            sessionFacts.Clear();
            factsVersion++;
        }

        // ---------------- Rows ----------------
        public static bool Active { get { return Enabled && Social.Current != null; } }

        public static string QuestionLine(Q q, string tone)
        {
            SocialContext c = Social.Current;
            if (c == null) return QName[(int)q];
            if (tone != "Polite" && tone != "Blunt") tone = "Normal";
            string kind = "About:Question:" + QName[(int)q] + ":" + tone;
            string fb = q == Q.Age ? AgeQuestion[tone == "Polite" ? 0 : tone == "Blunt" ? 2 : 1] : QName[(int)q];
            return Fill(c, Pick(c, kind, null, 0, Rng(c, "ask" + (int)q + tone)) ?? fb);
        }

        // v0.39.4 (user): fixed row questions for the Ask path ("May I ask you about yourself?" > row), one per tone.
        // v0.48.6 (user, sentence rule): continuations of "...about yourself, such as..." (the Ask path header).
        static readonly string[,] RowLines =
        {
            { "What is your name?", "What's your name?", "What's your name?" },
            { "What is your trade?", "What do you do for a living?", "What's your work?" },
            { "Do you belong to any guild or order?", "Are you in a guild?", "You in a guild?" },
            { "Where do your people hail from?", "Where are your people from?", "What's your race?" },
            { "How do you regard the %target?", "What do you think of the %target?", "What do you really think of the %target?" },
            { "How old are you, if that isn't too forward?", "How old are you?", "How old are you?" },   // v0.65.0
        };

        public static string RowLine(Q q, string tone)
        {
            SocialContext c = Social.Current;
            int t = tone == "Polite" ? 0 : tone == "Blunt" ? 2 : 1;
            int i = (int)q;
            if (c == null || i < 0 || i >= RowLines.GetLength(0)) return null;
            // v0.67.29: the writer's [Row:About:<Q>:<Tone>] sections first (v0.68.5: full questions, said after "...about yourself?"); the table is the fallback
            return Fill(c, ConversationModeMain.RowSay("Row:About:" + QName[i], t, new[] { RowLines[i, 0], RowLines[i, 1], RowLines[i, 2] }));
        }

        // The answer to one of our rows (may be a refusal). The window shows it like any other answer.
        // v0.74.0 system 7 (moment C): a bonded NPC may lead its answer (good memory) or refusal (grudge) with a key memory.
        public static string Answer(Q q)
        {
            int before = ContextualResponses.DeflectsRaised;
            string a = AnswerCore(q);
            try
            {
                SocialContext c = Social.Current;
                // v0.75.0 ripple: a warned child's refusal says what its parents told it
                if (c != null && ContextualResponses.DeflectsRaised != before && Ripple.Warned(c))
                {
                    string cw = Ripple.Line(c, "Deflect");
                    if (!string.IsNullOrEmpty(cw)) return cw;
                }
                if (c != null && !string.IsNullOrEmpty(a) && a != "...")
                {
                    int mood; ConversationModeMain.Disposition(out mood);
                    string lead = LongMemory.DecideLine(c, ContextualResponses.DeflectsRaised == before, mood);
                    if (!string.IsNullOrEmpty(lead)) a = lead + " " + a;
                }
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Memory: answer lead failed: " + e.Message); }
            return a;
        }

        static string AnswerCore(Q q)
        {
            SocialContext c = Social.Current;
            if (c == null) return "...";
            int mood;
            c.Disposition = ConversationModeMain.Disposition(out mood);
            string m = Mood(c);
            System.Random rng = Rng(c, "q" + (int)q);
            List<string> ex = Extras(c);
            Dictionary<string, string> facts = CurrentFacts(false);
            string field = q == Q.Who ? "Name" : q == Q.Role ? "Role" : q == Q.Guild ? "Guild" : q == Q.Race ? "Race" : q == Q.Age ? "Age" : "Thinks of " + PlayerRaceName();
            bool repeat = facts != null && facts.ContainsKey(field);

            // Disposition gate: below 0 only Who / Role are answered.
            bool sensitive = q == Q.Guild || q == Q.Race || q == Q.Opinion;
            bool forced = ForceOnce;   // v0.49.0: a won retry of this refused question
            ForceOnce = false;
            if (sensitive && Guarded(c) && !repeat && !OpenedUp(c) && !forced)
            {
                ContextualResponses.Raise(c, ContextualResponses.Kind.Deflect, "About");   // v0.40.0
                return Fill(c, Pick(c, Curt(c) ? "About:Curt" : "About:Exit", ex, ex.Count, rng));
            }

            // Prying: more than a few sensitive questions in a day annoys the NPC (Exit line, disposition -1).
            if (sensitive && !repeat && !forced)
            {
                int today = 0;
                today = Social.Today();   // v0.77.5: one day source (CM Auto Test day offset)
                if (today != priedDay) { pried.Clear(); priedDay = today; }
                int n;
                pried.TryGetValue(NpcKey(c), out n);
                pried[NpcKey(c)] = ++n;
                if (n > PryLimit(c))
                {
                    NpcDisposition.Change(c, "TooManyQuestions", 0, "too many personal questions");   // v0.25.0: opinion, no longer faction rep
                    ContextualResponses.Raise(c, ContextualResponses.Kind.Deflect, "Prying");   // v0.40.0
                    return Fill(c, Pick(c, "About:Exit", ex, ex.Count, new System.Random()));
                }
            }

            string answer, value;
            switch (q)
            {
                case Q.Who:
                {
                    // v0.70.0 (system 2): the NPC gives ONE form of its name (Web [First:NameGive]); the window shows exactly that.
                    string full = c.Tm != null ? c.Tm.NameNPC ?? "" : "";
                    string tw, nf0, nl0;
                    string tkind = NameReveal.Title(c, out tw);
                    NameReveal.Split(full, out nf0, out nl0);
                    string form;
                    if (!(repeat && facts.TryGetValue("NameForm", out form)))
                        form = NameReveal.NameHasTitle(c, full) ? "Full"
                             : NameReveal.Decide(c, ConversationModeMain.CurTone(), (float)rng.NextDouble(), forced, tkind, nl0.Length > 0);
                    form = NameReveal.Effective(form, full, tw);
                    answer = WhoLine(c, form, m, ex, rng);
                    value = NameReveal.Shown(form, full, tw);
                    if (!repeat) ImmersiveNames.SetGiven(form, value);
                    if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn) Debug.Log("[ConversationMode] Name: title " + tkind + (tw.Length > 0 ? " '" + tw + "'" : "") + ", gives " + form + ".");
                    if (form == "Refuse")
                    {
                        ContextualResponses.Raise(c, ContextualResponses.Kind.Deflect, "About");
                        Face.Request("ExpandedTalk:" + (m == "Happy" ? "Happy" : m == "Angry" ? "Angry" : "Neutral"), m == "Happy" ? "Hap" : m == "Angry" ? "Ang" : null, 3f, "expanded talk");
                        return string.IsNullOrEmpty(answer) ? "..." : answer;   // nothing learned: the question may be asked again
                    }
                    break;
                }
                case Q.Role:
                    answer = null;
                    if (OnTheJob(c) && HasOpen("About:Role:Open"))   // v0.38.3 (user): at work where it's obvious, no coyness about the job
                        answer = Fill(c, Pick(c, "About:Role:Open:" + AskTone(), ex, ex.Count, rng, "About:Role:Open", true));
                    if (string.IsNullOrEmpty(answer))
                        answer = Fill(c, Pick(c, "About:Role:" + m, ex, ex.Count, rng, "About:Role", true));
                    value = RoleShort(c);
                    break;
                case Q.Guild:
                {
                    string style = Style(c);
                    if (OnTheJob(c))
                    {
                        if (!HasOpen("About:Guild:Open")) { if (style == "Secretive") style = "Neutral"; goto plain; }
                        string open = Fill(c, Pick(c, "About:Guild:Open:" + AskTone(), ex, ex.Count, rng, "About:Guild:Open"));
                        if (!string.IsNullOrEmpty(open)) { answer = open; value = FactionName(c); break; }
                        if (style == "Secretive") style = "Neutral";
                    }
                    plain:
                    bool member;
                    int rank = Retaliation.GuildRank(c, out member);
                    bool truth = style == "Secretive" && (forced || GuildTruth(c, member, rank, OpenedUp(c)));
                    if (truth)
                    {
                        answer = Fill(c, Pick(c, "About:Guild:Truth", ex, ex.Count, rng));
                        value = FactionName(c);
                    }
                    else
                    {
                        answer = Fill(c, Pick(c, "About:Guild:" + style + ":" + m, ex, ex.Count, rng, "About:Guild:" + style));
                        value = style == "Secretive" ? "Won't say" : FactionName(c);
                        if (style == "Secretive")
                        {
                            try { GlanceChecks.Deflected(c); } catch (Exception e) { Debug.Log("[ConversationMode] Lie check: " + e.Message); }
                            ContextualResponses.Raise(c, ContextualResponses.Kind.Deflect, "About");   // v0.40.0
                        }
                    }
                    break;
                }
                case Q.Race:
                {
                    string rn = Shown(c) != null ? Shown(c).Replace(" ", "") : "Unknown";
                    answer = Fill(c, Pick(c, "About:Race:" + rn + ":" + m, ex, ex.Count, rng, "About:Race"));
                    value = Shown(c) ?? "Unknown";
                    break;
                }
                case Q.Age:
                {
                    // v0.65.0 (user): speech only, never in the info panel. Web [First:AgeReveal] = Number | Vague |
                    // Refuse | Lie | Tease by archetype, vanity, tone, opinion, race. %age = the bare number ("34").
                    string reveal = AgeRevealKind(c, (float)rng.NextDouble());
                                        string key = "About:Age:" + reveal;
                    string ln;
                    // v0.69.4 (user): an answer never leaves the NPC's look stage (no young-looking NPC saying it is old).
                    // Vague and Tease lines come only from stage sections [About:Age:<Vague|Tease>:<Stage>(:Mood)] (+ variants
                    // on the mood-less key); without them the built-in, age-neutral "Guess." lines. Refuse lines say nothing of
                    // age, so they stay shared.
                    if (reveal == "Refuse") ln = Pick(c, key + ":" + m, ex, ex.Count, rng, key);
                    else if (Web.Is("Ageless", c)) ln = null;   // v0.78.1: daedra/ghosts/spriggans have no life stage: age-neutral lines only
                    else
                    {
                        string sk = key + ":" + NpcAge.Stage(c);
                        // variants sit on the mood-less stage key ([About:Age:Vague:Young:Arch:Lover]); then the stage+mood, then the stage base
                        ln = VariantOnly(c, sk, ex, ex.Count, rng);
                        if (string.IsNullOrEmpty(ln) && (lines.ContainsKey(sk) || lines.ContainsKey(sk + ":" + m))) ln = Pick(c, sk + ":" + m, ex, ex.Count, rng, sk);
                        if (string.IsNullOrEmpty(ln)) ln = AgeBuiltIn("Tease", rng);
                    }
                    if (string.IsNullOrEmpty(ln)) ln = AgeBuiltIn(reveal, rng);
                    answer = Fill(c, ln);   // v0.69.6: no %age (never a number)
                    value = reveal;
                    if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn) Debug.Log("[ConversationMode] Age: " + NpcAge.Stage(c) + ", answer " + reveal + ".");
                    if (reveal == "Refuse") ContextualResponses.Raise(c, ContextualResponses.Kind.Deflect, "About");
                    break;
                }
                default:
                {
                    // v0.66.0 race prejudice: the NPC's view of the player's race (Web [Sum:PrejudiceChance] Opinion)
                    int tn = ConversationModeMain.CurTone();
                    string po = Prejudice.Maybe(c, "Opinion", tn);
                    if (!string.IsNullOrEmpty(po))
                    {
                        answer = Fill(c, po);
                        value = Prejudice.OpinionValue(Prejudice.Level(c, tn));
                        break;
                    }
                    answer = Fill(c, Pick(c, "About:Opinion:" + m, ex, ex.Count, rng, "About:Opinion"));
                    value = m == "Happy" ? "Warmly" : m == "Angry" ? "Coolly" : "No strong feelings";
                    break;
                }
            }
            if (string.IsNullOrEmpty(answer)) answer = "...";
            if (repeat)
            {
                string again = Fill(c, Pick(c, "About:Repeat:" + m, ex, ex.Count, new System.Random(), "About:Repeat"));
                return string.IsNullOrEmpty(again) ? answer : again + " " + answer;
            }
            Remember(c, field, value, answer);
            Face.Request("ExpandedTalk:" + (m == "Happy" ? "Happy" : m == "Angry" ? "Angry" : "Neutral"), m == "Happy" ? "Hap" : m == "Angry" ? "Ang" : null, 3f, "expanded talk");
            return answer;
        }

        // v0.70.0: the name answer for a form. Lines [About:Who:<Form>(:<Mood>)] (+ variants on the mood-less form key);
        // First also uses the older [About:Who:<Mood>] lines (they say %npc = the first name); built-ins otherwise.
        static string WhoLine(SocialContext c, string form, string m, List<string> ex, System.Random rng)
        {
            string fk = "About:Who:" + form;
            string ln = VariantOnly(c, fk, ex, ex.Count, rng);
            if (string.IsNullOrEmpty(ln) && (lines.ContainsKey(fk) || lines.ContainsKey(fk + ":" + m))) ln = Pick(c, fk + ":" + m, ex, ex.Count, rng, fk);
            if (string.IsNullOrEmpty(ln) && form == "First") ln = Pick(c, "About:Who:" + m, ex, ex.Count, rng, "About:Who");
            if (string.IsNullOrEmpty(ln))
            {
                string[] pool;
                switch (form)
                {
                    case "TitleLast": pool = new[] { "%title %last.", "It's %title %last." }; break;
                    case "Title": pool = new[] { "%title will do.", "That's %title to you." }; break;
                    case "Full": pool = new[] { "%full.", "I'm %full." }; break;
                    case "Refuse": pool = new[] { "My name is my own business.", "I'd rather not say." }; break;
                    default: pool = new[] { "%first.", "I'm %first." }; break;
                }
                ln = pool[rng.Next(pool.Length)];
                CMTest.Picked("About:Who:" + form + " (built-in)");
            }
            return Fill(c, ln);
        }

        static string AgeBuiltIn(string reveal, System.Random rng)
        {
            string[] pool;
            switch (reveal)
            {
                case "Refuse": pool = new[] { "That's not something I share.", "Mind your own years." }; break;
                case "Tease": pool = new[] { "Guess.", "How old do I look?" }; break;   // v0.69.4: age-neutral (fits every stage)
                case "Vague": pool = new[] { "Guess.", "How old do I look?" }; break;
                default: pool = new[] { "Guess.", "How old do I look?" }; break;   // v0.69.2: never a number
            }
            CMTest.Picked("About:Age:" + reveal + " (built-in)");
            return pool[rng.Next(pool.Length)];
        }

        // ---------------- Known info (right column) ----------------
        public static List<string> KnownLines()
        {
            List<string> l = new List<string>();
            if (!ShowKnown || !Enabled) return l;
            Dictionary<string, string> f = CurrentFacts(false);
            if (f == null) return l;
            // v0.22.3 (user: too specific): only the basics, race and faction.
            string v;
            if ((f.TryGetValue("Race", out v) || f.TryGetValue("RaceSeen", out v)) && !string.IsNullOrEmpty(v)) l.Add(Trim(RefusalLines.LoreRaces(v)));   // v0.22.7 (user): just "Wood Elf"; v0.64.6: shown as "Bosmer"
            // v0.23.18 (user, repeated): plain values, no "Faction:" / "Looks like:" labels.
            if (f.TryGetValue("Guild", out v) && !string.IsNullOrEmpty(v) && v != "no one in particular")
                l.Add(Trim(v));
            // v0.61.0 (user): once the NPC told you their affiliation, that answer replaces the glance guess.
            bool told = f.TryGetValue("Guild", out v) && !string.IsNullOrEmpty(v) && v != "no one in particular";
            if (!told && f.TryGetValue("Glance:Look", out v) && !string.IsNullOrEmpty(v)) l.Add(Trim(Plain(v)));
            // v0.61.0 (user): every service used with this NPC, one plain line each, kept for good.
            if (f.TryGetValue("Services", out v) && !string.IsNullOrEmpty(v))
                foreach (string sv in v.Split('|'))
                    if (sv.Length > 0) l.Add(Trim(sv));
            // v0.23.3 (user): no "Seems:" line; the panel holds name, race, faction (and class) only.
            if (l.Count > 6) l.RemoveRange(6, l.Count - 6);
            return l;
        }

        // "Looks like: a Fighters Guild veteran" -> "Fighters Guild veteran"
        static string Plain(string s)
        {
            s = s.Trim();
            int c = s.IndexOf(':');
            if (c > 0 && c < 16) s = s.Substring(c + 1).Trim();
            foreach (string art in new[] { "a ", "an ", "the " })
                if (s.StartsWith(art, System.StringComparison.OrdinalIgnoreCase)) { s = s.Substring(art.Length); break; }
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        static string Trim(string s) { return s.Length > 40 ? s.Substring(0, 39) + "." : s; }
    }
}
