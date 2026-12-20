// Conversation Mode - self-checks for the systems that had none (v0.77.10, DEV-RULES item 8).
// Each Check returns "ok" or "FAIL <what>". They read the Web.txt rules with a synthetic NPC (SocialContext with a
// TestArch, no TalkManager) and pinned variables (variables win over live numbers), so the result does not depend on
// the save, the player or the place. Nothing here records, saves or changes game state.
// Systems: Recognition, Age, OpinionDecay, TownGossip, AskRepeat, SecondChances, Retaliation, InteractPunch,
// PersonalSpace, Services, ServiceAfter, Donations, Prejudice (+ Archetypes, Idle, GameMemory in their own files).
// What is pinned here is the DESIGN the user approved (bands, edges, children never, caps); a Web.txt edit that breaks
// it shows as a FAIL in the self-test report (Player.log "Web self-test: ... RESULT").

using System;
using System.Collections.Generic;
using DaggerfallConnect.Arena2;

namespace ConversationMode
{
    public static class SystemChecks
    {
        // ---------------- helpers ----------------
        static SocialContext Npc(Arch primary, int social = -1, int disposition = 0, bool child = false, params string[] tags)
        {
            var rec = new SocialNpcRecord { Key = "TEST|syscheck", Met = true, TimesMet = 3 };
            var c = new SocialContext { Npc = rec, NpcTags = new List<string>(tags), Gender = 0, SocialGroup = social, Disposition = disposition };
            // Intensity 0.5: NpcArch:<x> matches the primary only (the secondary counts from intensity 1)
            c.TestArch = new NpcArch { Primary = primary, Secondary = primary == Arch.Everyman ? Arch.Creator : Arch.Everyman, Intensity = 0.5f };
            if (child) c.FactionChain.Add(514);
            return c;
        }

        static Dictionary<string, float> V(params object[] kv)
        {
            var d = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = Convert.ToSingle(kv[i + 1]);
            return d;
        }

        static string F(string name, SocialContext c, string choice = null, int tone = -1, Dictionary<string, float> v = null)
        {
            return Web.First(name, c, null, tone, choice, v);
        }

        static float S(string name, SocialContext c, string choice = null, int tone = -1, Dictionary<string, float> v = null)
        {
            return Web.Sum(name, c, 0f, Web.NoBuiltIn, v ?? new Dictionary<string, float>(), null, tone, choice);
        }

        static void Want(List<string> bad, string what, string got, string want)
        {
            if (!string.Equals(got, want, StringComparison.OrdinalIgnoreCase)) bad.Add(what + " = " + (got ?? "(none)") + ", want " + want);
        }

        static void Near(List<string> bad, string what, float got, float want)
        {
            if (Math.Abs(got - want) > 0.001f) bad.Add(string.Format("{0} = {1:0.###}, want {2:0.###}", what, got, want));
        }

        static void In(List<string> bad, string what, float got, float lo, float hi)
        {
            if (float.IsNaN(got) || got < lo - 0.0001f || got > hi + 0.0001f) bad.Add(string.Format("{0} = {1:0.###}, outside {2}..{3}", what, got, lo, hi));
        }

        static string Run(Action<List<string>> body)
        {
            var bad = new List<string>();
            try { body(bad); }
            catch (Exception e) { bad.Add("error " + e.GetType().Name + " " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join("; ", bad.ToArray());
        }

        const int Polite = 0, Normal = 1, Blunt = 2;
        static readonly int Merchants = (int)FactionFile.SocialGroups.Merchants;
        static readonly int Underworld = (int)FactionFile.SocialGroups.Underworld;

        // ---------------- Recognition (greeting bands) ----------------
        public static string Recognition()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Hero);
                Func<float, float, float, string> band = (met, days, bonded) => F("Recognition", c, null, -1, V("MetBefore", met, "DaysAway", days, "Bonded", bonded));
                Want(bad, "never met", band(0, 0, 0), "Stranger");
                Want(bad, "7 talks, 30 days", band(7, 30, 0), "Regular");
                Want(bad, "7 talks, 31 days", band(7, 31, 0), "Familiar");
                Want(bad, "3 talks, 20 days", band(3, 20, 0), "Familiar");
                Want(bad, "3 talks, 45 days", band(3, 45, 0), "Seen");
                Want(bad, "1 talk, 10 days", band(1, 10, 0), "Seen");
                Want(bad, "1 talk, 40 days", band(1, 40, 0), "Unsure");
                Want(bad, "1 talk, 41 days", band(1, 41, 0), "Stranger");
                // system 7 (user): a bonded NPC never takes the player for a stranger again
                Want(bad, "bonded, 1 talk, 300 days", band(1, 300, 1), "Seen");
                Want(bad, "bonded, 3 talks, 300 days", band(3, 300, 1), "Familiar");
                Func<float, string> when = days => F("RecognitionWhen", c, null, -1, V("DaysAway", days));
                Want(bad, "when 0 days", when(0), "Today");
                Want(bad, "when 1 day", when(1), "Recent");
                Want(bad, "when 6 days", when(6), "Recent");
                Want(bad, "when 7 days", when(7), "Long");
                foreach (Arch a in Enum.GetValues(typeof(Arch)))
                {
                    var ca = Npc(a, Merchants, 50);
                    In(bad, "RecognitionChance " + a, S("RecognitionChance", ca, null, -1, V("DaysAway", 0, "PER", 80)), 0.10f, 0.95f);
                }
                if (S("RecognitionChance", c, null, -1, V("DaysAway", 0, "PER", 50)) <= S("RecognitionChance", c, null, -1, V("DaysAway", 5, "PER", 50)))
                    bad.Add("seen today is not easier to recognise");
            });
        }

        // ---------------- Age (life stage, age answers) ----------------
        public static string Age()
        {
            return Run(bad =>
            {
                Want(bad, "tags Young", NpcAge.StageFromTags(new List<string> { "Young" }), NpcAge.Enabled ? "Young" : "Adult");
                Want(bad, "tags Old", NpcAge.StageFromTags(new List<string> { "Old" }), NpcAge.Enabled ? "Elderly" : "Adult");
                Want(bad, "no tags", NpcAge.StageFromTags(new List<string>()), "Adult");
                Want(bad, "child stage", NpcAge.Stage(Npc(Arch.Innocent, -1, 0, true)), "Child");
                Want(bad, "AgeLook Mature", F("AgeLook", Npc(Arch.Hero, -1, 0, false, "Mature")), "Mature");
                Want(bad, "AgeLook none", F("AgeLook", Npc(Arch.Hero)), "Adult");
                // answers: dislike = refuse; vain Lover lies about being old; plain NPC = vague (never a number, user 2026-12-20)
                Want(bad, "AgeReveal disliked", F("AgeReveal", Npc(Arch.Hero), "Adult", Normal, V("Disposition", -30, "Roll", 0.9f)), "Refuse");
                Want(bad, "AgeReveal Lover elderly", F("AgeReveal", Npc(Arch.Lover), "Elderly", Normal, V("Disposition", 10, "Roll", 0.9f)), "Lie");
                Want(bad, "AgeReveal plain", F("AgeReveal", Npc(Arch.Hero), "Adult", Normal, V("Disposition", 10, "Roll", 0.9f)), "Vague");
                Want(bad, "AgeReveal Ruler blunt", F("AgeReveal", Npc(Arch.Ruler), "Adult", Blunt, V("Disposition", 10, "Roll", 0.9f)), "Refuse");
                Near(bad, "AgeLie young", S("AgeLie", Npc(Arch.Lover), "Young"), 1.15f);
                Near(bad, "AgeLie elderly", S("AgeLie", Npc(Arch.Lover), "Elderly"), 0.75f);
            });
        }

        // ---------------- Opinion changes + decay ----------------
        public static string OpinionDecay()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Everyman);
                Func<string, Dictionary<string, float>, float> ch = (act, v) => S("OpinionChange", c, act, -1, v);
                if (ch("FriendlyAnswer", null) <= 0) bad.Add("FriendlyAnswer not a gain");
                foreach (string loss in new[] { "Dismissed", "HitLanded", "BustedStaring", "DemandRefused", "PunchAngry", "IntimidateFailed" })
                    if (ch(loss, null) >= 0) bad.Add(loss + " not a loss");
                foreach (float ratio in new[] { 0f, 0.5f, 1f, 3f })
                    foreach (float greed in new[] { 0f, 1f })
                        In(bad, "BribeTaken r" + ratio + " g" + greed, ch("BribeTaken", V("Ratio", ratio, "Greed", greed)), 2, 8);
                Near(bad, "OpinionMin", S("OpinionMin", c), -80);
                Near(bad, "OpinionMax", S("OpinionMax", c), 70);
                // decay: steps back toward 0 per absence; at most 15 (Forgive 1), bonded half rate, never more with fewer days
                int last = 0, lastB = 0;
                for (int d = 0; d <= 120; d += 4)
                {
                    int s = NpcDisposition.DecaySteps(d, 20, 1f, false), sb = NpcDisposition.DecaySteps(d, 20, 1f, true);
                    if (s < last || sb < lastB) bad.Add("decay goes down at " + d + " days");
                    if (sb > s) bad.Add("bonded decays faster at " + d + " days");
                    last = s; lastB = sb;
                }
                Near(bad, "decay 0 days", NpcDisposition.DecaySteps(0, -30, 1f, false), 0);
                Near(bad, "decay cap (good opinion)", NpcDisposition.DecaySteps(500, 30, 1f, false), 15);
                Near(bad, "decay cap (grudge, average forgiveness)", NpcDisposition.DecaySteps(500, -30, 1f, false), 15);
                if (NpcDisposition.DecaySteps(500, -30, 2f, false) <= NpcDisposition.DecaySteps(500, -30, 0.5f, false)) bad.Add("forgiving NPC is not quicker to forget a grudge");
                if (NpcDisposition.DecaySteps(500, -30, 1f, true) > 8) bad.Add("bonded decay over 8");
            });
        }

        // ---------------- Town gossip ----------------
        public static string TownGossip()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Everyman);
                Func<float, float, string> size = (type, b) => F("TownSize", c, null, -1, V("TownType", type, "TownBuildings", b));
                Want(bad, "not a town", size(-1, 300), "None");
                Want(bad, "city 120", size(0, 120), "Large");
                Want(bad, "city 50", size(0, 50), "Medium");
                Want(bad, "town 60", size(1, 60), "Medium");
                Want(bad, "town 20", size(1, 20), "Small");
                Want(bad, "town 5", size(1, 5), "Hamlet");
                foreach (Arch a in Enum.GetValues(typeof(Arch)))
                    In(bad, "GossipReach " + a, S("GossipReach", Npc(a, Underworld)), 0, 2);
                Near(bad, "GossipValence donation", S("GossipValence", c, "Donation"), 1);
                Near(bad, "GossipValence brawl", S("GossipValence", c, "HitLanded"), -1);
            });
        }

        // ---------------- Ask the same thing again ----------------
        public static string AskRepeat()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Hero, -1, 10);
                Func<float, string> stage = over => F("AskRepeatStage", c, null, Normal, V("Over", over));
                Want(bad, "stage, within patience", stage(-1), "1");
                Want(bad, "stage, at patience", stage(0), "1");
                Want(bad, "stage, a little over", stage(0.5f), "2");
                Want(bad, "stage, far over", stage(2), "3");
                float p = S("AskRepeatPatience", c, null, Polite), n = S("AskRepeatPatience", c, null, Normal), b = S("AskRepeatPatience", c, null, Blunt);
                if (!(p > n && n > b)) bad.Add(string.Format("tone order {0:0.##}/{1:0.##}/{2:0.##}", p, n, b));
                if (S("AskRepeatPatience", Npc(Arch.Hero, -1, 10, true), null, Normal) <= n) bad.Add("children not more patient");
                foreach (Arch a in Enum.GetValues(typeof(Arch)))
                    In(bad, "patience " + a, S("AskRepeatPatience", Npc(a, -1, -40), null, Blunt), 0, 4);
            });
        }

        // ---------------- Second chances (apology, retry, act odds) ----------------
        public static string SecondChances()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Caregiver, -1, 10);
                Func<float, float, float> apology = (sev, tries) => S("ApologyChance", c, null, Normal, V("Severity", sev, "ApologyTries", tries, "Goodwill", 0, "Fit", 0, "Appeal", 0, "Lie", 0));
                if (apology(3, 0) >= apology(1, 0)) bad.Add("worse offence is not harder to apologise for");
                if (apology(1, 2) >= apology(1, 0)) bad.Add("repeated apologies do not wear thin");
                Func<float, float> retry = ap => S("RetryPlea", c, null, Normal, V("Apology", ap));
                Near(bad, "RetryPlea 0.5", retry(0.5f), 0.45f);
                Near(bad, "RetryPlea floor", retry(0.02f), 0.05f);
                Near(bad, "RetryPlea cap", retry(0.99f), 0.85f);
                Func<int, float, float> odds = (tone, chance) => S("ActOdds", c, "Apology", tone, V("Chance", chance, "MemGood", 0, "MemGrudge", 0, "GrudgeForgive", 1));
                if (odds(Polite, 0.5f) <= odds(Blunt, 0.5f)) bad.Add("a polite apology does not beat a blunt one with a Caregiver");
                Near(bad, "ActOdds no chance", odds(Polite, 0f), 0f);
                In(bad, "ActOdds cap", odds(Polite, 2f), 0f, 0.95f);
                if (S("ActOdds", c, "Bribe", Normal, V("Chance", 0.5f, "MemGood", 100, "MemGrudge", 0, "GrudgeForgive", 1))
                    <= S("ActOdds", c, "Bribe", Normal, V("Chance", 0.5f, "MemGood", 0, "MemGrudge", 0, "GrudgeForgive", 1))) bad.Add("good memories do not help");
                if (S("ActOdds", c, "Bribe", Normal, V("Chance", 0.5f, "MemGood", 0, "MemGrudge", 100, "GrudgeForgive", 0))
                    >= S("ActOdds", c, "Bribe", Normal, V("Chance", 0.5f, "MemGood", 0, "MemGrudge", 0, "GrudgeForgive", 1))) bad.Add("an unforgiven grudge does not hurt");
            });
        }

        // ---------------- Retaliation (throw-out, demands, hits) ----------------
        public static string Retaliation()
        {
            return Run(bad =>
            {
                foreach (Arch a in Enum.GetValues(typeof(Arch)))
                    foreach (string building in new[] { "Tavern", "Temple", "House1" })
                        In(bad, "ThrowOutChance " + a + " " + building, S("ThrowOutChance", Npc(a, -1, -60), building, -1, V("CanThrowOut", 1, "Ruthless", 1, "Dismissed", 3)), 0f, 0.95f);
                var ev = Npc(Arch.Everyman);
                if (S("ThrowOutChance", ev, "Tavern", -1, V("CanThrowOut", 0, "Ruthless", 0, "Dismissed", 3))
                    <= S("ThrowOutChance", ev, "Tavern", -1, V("CanThrowOut", 0, "Ruthless", 0, "Dismissed", 0))) bad.Add("repeated dismissals do not raise the throw-out chance");
                if (S("HitDamage", ev, null, -1, V("Sum:NpcStrength", 50)) <= 0f) bad.Add("HitDamage not positive");
                Want(bad, "DemandRefuse fine", F("DemandRefuse", Npc(Arch.Hero), "Refuse", Normal, V("Fine", 1)), "Guards");
                Want(bad, "DemandRefuse ignored", F("DemandRefuse", Npc(Arch.Hero), "Ignored", Normal, V("Fine", 0)), "Grudge");
                Want(bad, "DemandRefuse outlaw", F("DemandRefuse", Npc(Arch.Outlaw), "Refuse", Normal, V("Fine", 0)), "Hit");
                Want(bad, "DemandRefuse plain", F("DemandRefuse", Npc(Arch.Hero), "Refuse", Normal, V("Fine", 0)), "ThrowOut");
            });
        }

        // ---------------- Interact: raised fists + punches ----------------
        public static string InteractPunch()
        {
            return Run(bad =>
            {
                var kid = Npc(Arch.Innocent, -1, 0, true);
                if (ConversationModeMain.FistAllowed(kid)) bad.Add("fists allowed against a child");
                Near(bad, "InteractAllowed child", S("InteractAllowed", kid, "Fist"), 0);
                Near(bad, "InteractAllowed adult", S("InteractAllowed", Npc(Arch.Hero), "Fist"), 1);
                Func<Arch, float, float, string> fists = (a, rep, ej) => F("FistsRaised", Npc(a), null, Normal, V("Repeat", rep, "Ejected", ej, "Disposition", 0));
                Want(bad, "fists Ruler", fists(Arch.Ruler, 0, 0), "Guards");
                Want(bad, "fists Caregiver", fists(Arch.Caregiver, 0, 0), "Nervous");
                Want(bad, "fists Jester", fists(Arch.Jester, 0, 0), "Amused");
                Want(bad, "fists again", fists(Arch.Everyman, 1, 0), "Wary");
                Want(bad, "fists again after a throw-out", fists(Arch.Everyman, 1, 1), "Guards");
                Func<float, string> strength = pw => F("PunchStrength", Npc(Arch.Hero), null, -1, V("Power", pw));
                Want(bad, "punch 0.9", strength(0.9f), "Hard");
                Want(bad, "punch 0.5", strength(0.5f), "Solid");
                Want(bad, "punch 0.1", strength(0.1f), "Weak");
                In(bad, "PunchHit", S("PunchHit", Npc(Arch.Hero), null, -1, V("AGI", 100, "HandToHand", 100, "LUC", 100)), 0.05f, 0.95f);
                In(bad, "PunchPower", S("PunchPower", Npc(Arch.Hero), null, -1, V("STR", 100, "HandToHand", 100, "Sum:NpcStrength", 20)), 0f, 2f);
                Func<Arch, string, float, float, string> react = (a, how, repeat, roll) => F("PunchReaction", Npc(a), how, Normal,
                    V("Repeat", repeat, "Assaults", 0, "Roll", roll, "ProfileSpells", 0, "Ruthless", 0, "Ejected", 0));
                Want(bad, "missed Jester", react(Arch.Jester, "Miss", 0, 0.9f), "Laugh");
                Want(bad, "weak punch, plain NPC", react(Arch.Everyman, "Weak", 0, 0.9f), "Angry");
                Want(bad, "hard punch, plain NPC", react(Arch.Everyman, "Hard", 0, 0.3f), "Scared");
                Want(bad, "second punch, plain NPC", react(Arch.Everyman, "Solid", 1, 0.9f), "ThrowOut");
            });
        }

        // ---------------- Personal space (leaning in) ----------------
        public static string PersonalSpace()
        {
            return Run(bad =>
            {
                Func<SocialContext, float, string> reaction = (n, strikes) => F("SpaceReaction", n, null, Normal, V("Strikes", strikes));
                var kid = Npc(Arch.Innocent, -1, 0, true);
                Want(bad, "child, first", reaction(kid, 0), "Notice");
                Want(bad, "child, many times", reaction(kid, 5), "StepBack");
                var c = Npc(Arch.Hero);
                Want(bad, "first", reaction(c, 0), "Notice");
                Want(bad, "second", reaction(c, 1), "StepBack");
                Want(bad, "third", reaction(c, 2), "Warn");
                Want(bad, "fourth", reaction(c, 3), "Dismiss");
                Want(bad, "Ruler, first", reaction(Npc(Arch.Ruler), 0), "StepBack");
                Want(bad, "mood disliked", F("SpaceMood", Npc(Arch.Hero, -1, -10)), "Angry");
                Want(bad, "mood liked", F("SpaceMood", Npc(Arch.Hero, -1, 40)), "Happy");
                Want(bad, "mood neutral", F("SpaceMood", Npc(Arch.Hero, -1, 0)), "Neutral");
                Near(bad, "SpaceZoomStart", S("SpaceZoomStart", c), 1.5f);
                Func<int, float, float> caught = (tone, zoom) => S("SpaceCatch", c, null, tone, V("Zoom", zoom, "CloseSeconds", 5, "Strikes", 0));
                if (caught(Normal, 3f) <= caught(Normal, 1.6f)) bad.Add("closer is not likelier to be noticed");
                if (caught(Polite, 2f) >= caught(Blunt, 2f)) bad.Add("tone does not change the catch chance");
                In(bad, "SpaceCatch max", caught(Blunt, 8f), 0.01f, 0.6f);
            });
        }

        // ---------------- Services (mood, refusals) ----------------
        public static string Services()
        {
            return Run(bad =>
            {
                Func<SocialContext, int, float, string> mood = (n, tone, m) => F("ServiceMood", n, null, tone, V("Mood", m));
                if (!ConversationModeMain.Refused)   // "Refused" reads the live talk
                {
                    Want(bad, "service mood bad", mood(Npc(Arch.Hero), Normal, -1), "Angry");
                    Want(bad, "service mood good", mood(Npc(Arch.Hero), Normal, 1), "Happy");
                    Want(bad, "service mood plain", mood(Npc(Arch.Hero), Normal, 0), "Neutral");
                    Want(bad, "polite softens a bad mood", mood(Npc(Arch.Hero, -1, -10), Polite, -1), "Neutral");
                }
                Near(bad, "ServiceHate hated", S("ServiceHate", Npc(Arch.Hero, -1, -60)), 1);
                Near(bad, "ServiceHate merchant keeps trading", S("ServiceHate", Npc(Arch.Hero, Merchants, -60)), 0);
                Near(bad, "ServiceHate child", S("ServiceHate", Npc(Arch.Innocent, -1, -90, true)), 0);
                Near(bad, "ServiceHate liked", S("ServiceHate", Npc(Arch.Hero, -1, 0)), 0);
                Near(bad, "ServiceRefuseTone merchant", S("ServiceRefuseTone", Npc(Arch.Ruler, Merchants, -5), null, Blunt), 0);
                Near(bad, "ServiceRefuseTone underworld blunt", S("ServiceRefuseTone", Npc(Arch.Outlaw, Underworld, -30), null, Blunt), 0);
            });
        }

        // ---------------- Organisation kinds in the Ask path (v0.77.19, Web [First:OrgKind]) ----------------
        public static string OrgKind()
        {
            return Run(bad =>
            {
                Want(bad, "Mages Guild (MagicUser, MagesGuild)", ConversationLayout.OrgKindOf(11, 10, 40), "Guilds");
                Want(bad, "Fighters Guild (Group, FightersGuild)", ConversationLayout.OrgKindOf(2, 11, 41), "Guilds");
                Want(bad, "Thieves Guild (Thieves, GeneralPopulace)", ConversationLayout.OrgKindOf(13, 4, 42), "Guilds");
                Want(bad, "Dark Brotherhood (Thieves, DarkBrotherhood)", ConversationLayout.OrgKindOf(13, 3, 108), "Others");
                Want(bad, "Necromancers (MagicUser, Necromancers)", ConversationLayout.OrgKindOf(11, 14, 0), "Others");
                Want(bad, "temple (Temple, HolyOrder)", ConversationLayout.OrgKindOf(9, 17, 82), "Temples");
                Want(bad, "knightly order (KnightlyGuard, KnightlyOrder)", ConversationLayout.OrgKindOf(10, 9, 0), "Knightly orders");
                Want(bad, "plain group", ConversationLayout.OrgKindOf(2, -1, 0), "Others");
            });
        }

        // ---------------- Service comments (what the service window did) ----------------
        public static string ServiceAfter()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Everyman);
                Func<string, float, float, float, float, string> outcome = (kind, paid, got, items, spells) =>
                    F("ServiceOutcome", c, kind, -1, V("GoldPaid", paid, "GoldGot", got, "Items", items, "Spells", spells));
                Want(bad, "travel", outcome("Travel", 500, 0, 0, 0), "None");
                Want(bad, "banking, nothing", outcome("Banking", 0, 0, 0, 0), "Nothing");
                Want(bad, "banking", outcome("Banking", 100, 0, 0, 0), "Banked");
                Want(bad, "nothing", outcome("Repair", 0, 0, 0, 0), "Nothing");
                Want(bad, "big spend", outcome("Repair", 2500, 0, 0, 0), "BigSpend");
                Want(bad, "spend", outcome("Repair", 300, 0, 0, 0), "Spend");
                Want(bad, "little", outcome("Repair", 50, 0, 0, 0), "Little");
                Want(bad, "big sale", outcome("Sell", 0, 3000, 0, 0), "BigSale");
                Want(bad, "sale", outcome("Sell", 0, 5, 0, 0), "Sale");
                Want(bad, "swap", outcome("Sell", 0, 0, 2, 0), "Swap");
            });
        }

        // ---------------- Donations ----------------
        public static string Donations()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Everyman);
                Func<float, string> tier = r => F("DonationTier", c, null, -1, V("Ratio", r));
                Want(bad, "tier 0.3", tier(0.3f), "Token");
                Want(bad, "tier 1", tier(1), "Fair");
                Want(bad, "tier 5", tier(5), "Generous");
                Want(bad, "tier 20", tier(20), "Great");
                Near(bad, "scale rank 0", S("DonationScale", c, null, -1, V("Rank", 0)), 50);
                Near(bad, "scale rank 2", S("DonationScale", c, null, -1, V("Rank", 2)), 90);
                List<string> sums = Web.ListOnly("DonationSums", c);
                if (sums == null || sums.Count < 3) bad.Add("DonationSums has " + (sums == null ? 0 : sums.Count) + " amounts");
                else for (int i = 1; i < sums.Count; i++)
                        if (float.Parse(sums[i], System.Globalization.CultureInfo.InvariantCulture) <= float.Parse(sums[i - 1], System.Globalization.CultureInfo.InvariantCulture)) bad.Add("DonationSums not ascending");
                Near(bad, "accept fair", S("DonationAccept", c, "Fair", Normal), 1);
                if (S("DonationAccept", c, "Token", Polite) < S("DonationAccept", c, "Token", Normal)) bad.Add("polite token is taken worse");
                Func<float, float> op = n => S("OpinionChange", c, "Donation", Normal, V("TierN", n, "Donations", 0));
                if (op(0) >= 0) bad.Add("token donation is not a slight");
                if (op(3) <= op(1)) bad.Add("great donation is not worth more than a fair one");
                if (S("OpinionChange", c, "Donation", Normal, V("TierN", 1, "Donations", 6)) >= op(1)) bad.Add("constant donations do not wear thin");
            });
        }

        // ---------------- Race prejudice ----------------
        public static string Prejudice()
        {
            return Run(bad =>
            {
                var c = Npc(Arch.Everyman);
                Func<float, string> level = s => F("PrejudiceLevel", c, null, -1, V("Score", s));
                Want(bad, "level -0.5", level(-0.5f), "Warm");
                Want(bad, "level 0", level(0), "Mild");
                Want(bad, "level 1", level(1), "Cool");
                Want(bad, "level 2", level(2), "Hostile");
                Func<int, float> score = tone => S("PrejudiceScore", c, null, tone, V("Base", 0.5f, "LegalRep", 0, "PER", 50));
                if (!(score(Polite) < score(Normal) && score(Normal) < score(Blunt))) bad.Add(string.Format("tone order {0:0.##}/{1:0.##}/{2:0.##}", score(Polite), score(Normal), score(Blunt)));
                if (S("PrejudiceScore", Npc(Arch.Everyman, -1, 60), null, Normal, V("Base", 0.5f, "LegalRep", 0, "PER", 50)) >= score(Normal)) bad.Add("a friend is not less prejudiced");
                Near(bad, "chance without a kind", S("PrejudiceChance", c, null, -1, V("LevelN", 2)), 0);
                Near(bad, "greet chance, mild", S("PrejudiceChance", c, "Greet", -1, V("LevelN", 1)), 0.18f);
                In(bad, "opinion chance, hostile", S("PrejudiceChance", c, "Opinion", -1, V("LevelN", 3)), 0, 0.95f);
            });
        }
    }
}
