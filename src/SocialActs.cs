// Conversation Mode v0.37.0 - Social category (Talk menu step 4, spec topic-menu-design.md 3.4): Persuade, Bribe,
// Intimidate as acts inside the conversation (spec research/social-minigame-ideas.md A, K3, K4).
//
// Persuade: three rounds; each round the player picks an approach (Admire, Joke, Coerce, Boast) in the quest-offer
//   slot, says its line, and the NPC answers. Odds per round: the approach's skill (Admire = Etiquette, Joke =
//   Personality + Streetwise, Coerce = Streetwise + Strength, Boast = Personality + best fighting skill + level), the
//   social group's taste for manners or street talk (vanilla's tone tables), the NPC's archetype (ArchetypeTable.txt
//   Persuade row) plus a seeded quirk of its own, disposition, class respect for a sharp mind, and -15% for every
//   repeat of the same approach. Crit +2, success +1, fail -1; the total moves opinion (score x 2, -6..+8).
// Bribe: three sums around the NPC's price (social group, level, its Greed), the ones the player can afford.
//   Accepted: gold handed over, opinion up. Refused: -2. Offended (honest people, temples, knights): -6.
// Intimidate: Strength, level, Streetwise and the fear of a dreaded guild against the NPC's Courage. Success: the NPC
//   answers out of fear (opinion -3, scared greeting for the rest of the day). Fail: -5; a brave NPC -8.
// What a win buys (additive on vanilla, design rule 1/4): answer quality one step up for that NPC for the day (a
//   Harmony postfix on TalkManager.GetReactionToPlayer_0_1_2, the tone-roll tier), two steps for a big win or a
//   frightened NPC; a refusing NPC opens up (Persuade only, spec: refused NPCs only see Persuade). A bad persuasion
//   loss is one step down. Each act once per NPC per day. All rolls are seeded per NPC, day and choice (no reload
//   fishing). Children: Persuade only. Lines: SocialLines.txt.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;

namespace ConversationMode
{
    public static class SocialActs
    {
        public static bool PersuadeOn = false, BribeOn = true, IntimidateOn = true;   // Immersive > Persuade / Bribe / Intimidate
        public static int Version;   // bumps when an act is used (the Social list rebuilds)

        public static readonly string[] Approaches = { "Admire", "Joke", "Coerce", "Boast" };
        public const int Rounds = 3;
        const int Children = 514;

        static Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> persuadeDay = new Dictionary<string, int>();
        static readonly Dictionary<string, int> bribeDay = new Dictionary<string, int>();
        static readonly Dictionary<string, int> intimidateDay = new Dictionary<string, int>();
        static readonly Dictionary<string, int> openDay = new Dictionary<string, int>();
        static readonly Dictionary<string, int> scaredDay = new Dictionary<string, int>();
        static readonly Dictionary<string, KeyValuePair<int, int>> bonus = new Dictionary<string, KeyValuePair<int, int>>();

        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "SocialLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ArchSocialLines.txt");   // v0.38.1 archetype voices
            if (string.IsNullOrEmpty(text)) { Debug.LogWarning("[ConversationMode] SocialLines.txt not found: social acts use plain lines."); return; }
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
            Debug.Log("[ConversationMode] Social lines: " + lines.Count + " sections.");
        }

        // v0.38.3 (user): every money event plays the game's own coin sound (the shops' "cha-ching", SoundClips.GoldPieces).
        static float lastCoin = -10f;
        public static void Coin()
        {
            if (Time.realtimeSinceStartup - lastCoin < 0.3f) return;
            lastCoin = Time.realtimeSinceStartup;
            try { DaggerfallWorkshop.Game.DaggerfallUI.Instance.PlayOneShot(DaggerfallWorkshop.SoundClips.GoldPieces); } catch { }
        }

        // ---------------- Lines ----------------
        public static string Line(SocialContext c, string kind)
        {
            try { return EyesUpHere.PickLine(lines, c, kind); }
            catch { return null; }
        }

        // ---------------- Availability ----------------
        static SocialContext Ready()
        {
            SocialContext c = Social.Current;
            if (!Social.Enabled || c == null || c.Npc == null || c.Tm == null || string.IsNullOrEmpty(c.Npc.Key)) return null;
            return c;
        }

        static bool UsedToday(Dictionary<string, int> d, string key)
        {
            int day;
            return key != null && d.TryGetValue(key, out day) && day == Social.Today();
        }

        static void Use(Dictionary<string, int> d, string key)
        {
            if (key != null) d[key] = Social.Today();
            Version++;
        }

        internal const bool PersuadeMenu = false;
        // v0.41.4 (user): the standing Bribe / Intimidate rows are gone from Social; the contextual responses
        // (ContextualResponses.cs) replace them. Logic and lines stay for reuse.
        internal const bool StandingMenu = false;

        public static bool CanPersuade()
        {
            SocialContext c = Ready();
            // v0.39.12 (user): the Persuade minigame is gone from the menu; logic + lines kept for reuse in the question paths.
            return PersuadeMenu && PersuadeOn && c != null && !UsedToday(persuadeDay, c.Npc.Key);
        }

        public static bool CanBribe()
        {
            SocialContext c = Ready();
            return BribeOn && c != null && !ConversationModeMain.Refused && !Web.IsChild(c)
                && !UsedToday(bribeDay, c.Npc.Key) && BribeOffers(c).Count > 0;
        }

        public static bool CanIntimidate()
        {
            SocialContext c = Ready();
            return IntimidateOn && c != null && !ConversationModeMain.Refused && !Web.IsChild(c)
                && !UsedToday(intimidateDay, c.Npc.Key);
        }

        public static bool AnyAvailable()
        {
            try { return game != null || CanPersuade() || (StandingMenu && (CanBribe() || CanIntimidate())); }
            catch { return false; }
        }

        // The Social list: verbs, in a fixed order (spec: muscle memory). Skill tags only with SkillFeedback = Skill name.
        public static List<KeyValuePair<string, Action>> Rows()
        {
            var r = new List<KeyValuePair<string, Action>>();
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null || game != null) return r;
            bool tags = ToneFeedback.Mode == ToneFeedback.SkillName;
            if (CanPersuade()) r.Add(new KeyValuePair<string, Action>(tags ? "Let me convince you of something... [Etiquette]" : "Let me convince you of something...", m.StartPersuade));
            if (StandingMenu && CanBribe()) r.Add(new KeyValuePair<string, Action>(tags ? "Perhaps some gold would help... [Gold]" : "Perhaps some gold would help...", m.StartBribe));
            if (StandingMenu && CanIntimidate()) r.Add(new KeyValuePair<string, Action>(tags ? "You would do well to listen to me... [Streetwise]" : "You would do well to listen to me...", m.StartIntimidate));
            return r;
        }

        // ---------------- Effects that outlast the act ----------------
        // Answer tier bonus for the NPC being talked to (TalkPatches.ReactionTier_Postfix).
        public static int AnswerBonus()
        {
            SocialContext c = Social.Current;
            if (c == null || c.Npc == null || c.Npc.Key == null) return 0;
            KeyValuePair<int, int> b;
            return bonus.TryGetValue(c.Npc.Key, out b) && b.Key == Social.Today() ? b.Value : 0;
        }

        // Makes vanilla re-roll the answer tier on the next question.
        internal static void ResetTone(SocialContext c)
        {
            try
            {
                FieldInfo f = typeof(TalkManager).GetField("lastToneIndex", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                TalkManager tm = c != null && c.Tm != null ? c.Tm : TalkManager.Instance;
                if (f != null && tm != null) f.SetValue(tm, -1);
            }
            catch { }
        }

        internal static void SetBonus(SocialContext c, int value)
        {
            if (c == null || c.Npc == null || value == 0) return;
            // v0.49.0 (user): a retried refused question is answered once; no day-long bonus from that act.
            ContextualResponses.Ev a = ContextualResponses.Active;
            if (a != null && a.K == ContextualResponses.Kind.Deflect && a.C == c && !a.Closed) { ResetTone(c); return; }
            int now = AnswerBonus();
            int v = value > 0 ? Mathf.Max(now, value) : (now <= 0 ? Mathf.Min(now, value) : now);
            v = Mathf.Clamp(v, -1, 2);
            bonus[c.Npc.Key] = new KeyValuePair<int, int>(Social.Today(), v);
            // the window re-reads the tier on the next answer (the tone roll itself stays cached)
            try
            {
                FieldInfo f = typeof(TalkManager).GetField("lastToneIndex", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null && c.Tm != null) f.SetValue(c.Tm, -1);
            }
            catch { }
            Debug.Log("[ConversationMode] Social act: answer tier bonus " + v + " for " + c.Npc.Key + " today.");
        }

        // A refusing NPC talks after all (this conversation and, if talked to again, the rest of the day).
        internal static void Open(SocialContext c)
        {
            if (c == null || c.Npc == null) return;
            openDay[c.Npc.Key] = Social.Today();
            if (!ConversationModeMain.Refused) return;
            ConversationModeMain.Refused = false;
            try
            {
                FieldInfo f = typeof(TalkManager).GetField("alreadyRejectedOnce", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null && c.Tm != null) f.SetValue(c.Tm, false);
            }
            catch { }
            DpMood.Mood("", 0f, "persuaded to talk");
            Debug.Log("[ConversationMode] Social act: the refusing NPC talks now.");
        }

        public static bool OpenToday(TalkManager tm)
        {
            string key = Social.RecordKey(tm);
            return UsedToday(openDay, key);
        }

        // A frightened NPC greets the player meekly for the rest of the day.
        public static string ScaredGreeting(TalkManager tm)
        {
            string key = Social.RecordKey(tm);
            List<string> pool;
            if (!UsedToday(scaredDay, key) || !lines.TryGetValue("Intimidate:Scared", out pool) || pool.Count == 0) return null;
            return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]);
        }

        // ---------------- The act pipeline (v0.46.0) ----------------
        // Every social act the player tries (Apology, Smooth, Look, Bribe, Intimidate) rolls through here:
        //   the act's own chance (its Web.txt table) -> [Sum:ActOdds] (Choice = the act; own number Chance; the shared
        //   limits) -> a seeded roll (stable per NPC, day and try, so reloading can't reroll) -> one log line.
        // The outcome then goes through the same shared steps for every act: the opinion table [Sum:OpinionChange]
        // (NpcDisposition.Change), DP mood, and ContextualResponses.Win / Lose / Escalate ([Sum:MakeUp], [Sum:FailCost],
        // [Sum:EscalateChance]).
        public static bool Try(SocialContext c, string act, string detail, float chance, float roll, ContextualResponses.Ev e, out float odds)
        {
            // v0.51.2 TONE RULE (user): the tone the player speaks in always counts ([Sum:ToneFit] inside [Sum:ActOdds]).
            odds = Web.Sum("ActOdds", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Chance", chance } }, e, ConversationModeMain.CurTone(), act);
            bool ok = roll < odds;
            Debug.Log(string.Format("[ConversationMode] Act {0}{1}: chance {2:0.00} roll {3:0.00} -> {4}.", act,
                string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")", odds, roll, ok ? "worked" : "failed"));
            return ok;
        }

        // ---------------- Seeded rolls ----------------
        internal static float Seeded(string a, int b, int c2)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in a ?? "") { h ^= ch; h *= 16777619; }
                h ^= (uint)b; h *= 16777619;
                h ^= (uint)c2; h *= 16777619;
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        internal static PlayerEntity Player { get { return GameManager.Instance.PlayerEntity; } }
        internal static int Skill(DFCareer.Skills s) { return Player.Skills.GetLiveSkillValue(s); }

        internal static int Disposition()
        {
            int mood;
            try { return ConversationModeMain.Disposition(out mood); } catch { return 0; }
        }

        // ---------------- Persuade ----------------
        public class PersuadeGame
        {
            public SocialContext C;
            public int Round, Score;
            public int[] Used = new int[4];
        }
        static PersuadeGame game;
        public static PersuadeGame Game { get { return game; } }

        public static void BeginPersuade(SocialContext c) { game = new PersuadeGame { C = c }; Version++; }
        public static void EndGame() { if (game != null) { game = null; Version++; } }

        // The conversation ended in the middle of a persuasion: the rounds played still count.
        public static void TalkEnd()
        {
            if (game == null) return;
            try { FinishPersuade(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Persuade end failed: " + e.Message); game = null; }
        }

        // Vanilla's tone tables per social group (commoners, merchants, scholars, nobility, underworld).
        internal static readonly int[] EtiquetteMods = { -10, 5, 10, 15, -15 };
        internal static readonly int[] StreetwiseMods = { 10, 5, -10, -15, 15 };

        // v0.41.0: the same tables from Web.txt ([First:EtiquetteMod] / [First:StreetwiseMod]); the arrays are the fallback.
        internal static int EtiquetteMod(SocialContext c)
        {
            int g = c.SocialGroup >= 0 && c.SocialGroup < 5 ? c.SocialGroup : 1;
            float v = Web.FirstNumberOnly("EtiquetteMod", c);
            return float.IsNaN(v) ? EtiquetteMods[g] : Mathf.RoundToInt(v);
        }
        internal static int StreetwiseMod(SocialContext c)
        {
            int g = c.SocialGroup >= 0 && c.SocialGroup < 5 ? c.SocialGroup : 1;
            float v = Web.FirstNumberOnly("StreetwiseMod", c);
            return float.IsNaN(v) ? StreetwiseMods[g] : Mathf.RoundToInt(v);
        }

        internal static float Pref(SocialContext c, int ap)
        {
            float q = Seeded(c.Npc.Key, 77, ap);
            NpcArch a = Archetypes.For(c);
            // v0.46.0: Web.txt [Sum:PersuadePref] (own numbers ArchPref = the archetype's taste for the approach, Quirk 0..1).
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ArchPref", a != null ? a.PersuadePref(ap) : 0f }, { "Quirk", q } };
            return Web.Sum("PersuadePref", c, 0f, Web.NoBuiltIn, v, null, -1, ApproachNames[Mathf.Clamp(ap, 0, 3)]);
        }

        internal static readonly string[] ApproachNames = { "Etiquette", "Charm", "Street", "Force" };

        public static float PersuadeChance(SocialContext c, int ap, int used)
        {
            PlayerEntity p = Player;
            int per = p.Stats.LivePersonality, str = p.Stats.LiveStrength;
            int et = Skill(DFCareer.Skills.Etiquette), sw = Skill(DFCareer.Skills.Streetwise);
            int fight = Mathf.Max(Mathf.Max(Skill(DFCareer.Skills.LongBlade), Skill(DFCareer.Skills.ShortBlade)),
                Mathf.Max(Mathf.Max(Skill(DFCareer.Skills.Axe), Skill(DFCareer.Skills.BluntWeapon)), Mathf.Max(Skill(DFCareer.Skills.HandToHand), Skill(DFCareer.Skills.Archery))));
            float skill; int groupMod;
            switch (ap)
            {
                case 0: skill = et; groupMod = EtiquetteMod(c); break;
                case 1: skill = (per + sw) / 2f; groupMod = StreetwiseMod(c) / 2; break;
                case 2: skill = (sw + str) / 2f; groupMod = StreetwiseMod(c); break;
                default: skill = (per + fight) / 2f + p.Level; groupMod = 0; break;
            }
            float pref = Pref(c, ap);
            float chance = 0.30f + (skill - 40f) / 120f + groupMod / 100f + pref * 0.10f + Disposition() / 300f
                + GlanceChecks.ClassRespect(c) / 200f - 0.15f * used;
            if (ConversationModeMain.Refused) chance -= 0.10f;
            // v0.42.0: Web.txt [Sum:PersuadeChance], the approach as Choice:Etiquette|Charm|Street|Force.
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Used", used }, { "Pref", pref } };
            chance = Web.Sum("PersuadeChance", c, 0f, Web.NoBuiltIn, vars, null, -1, ApproachNames[Mathf.Clamp(ap, 0, 3)]);   // v0.46.7: the table clamps too
            return Mathf.Clamp(chance, 0.05f, 0.90f);
        }

        static readonly DFCareer.Skills[] ApproachSkill = { DFCareer.Skills.Etiquette, DFCareer.Skills.Streetwise, DFCareer.Skills.Streetwise, DFCareer.Skills.Etiquette };

        // One round: "Crit", "Success" or "Fail".
        public static string PersuadeRound(int ap)
        {
            if (game == null) return "Fail";
            SocialContext c = game.C;
            if (game.Round == 0) Use(persuadeDay, c.Npc.Key);
            float chance = PersuadeChance(c, ap, game.Used[ap]);
            float roll = Seeded(c.Npc.Key, Social.Today() * 16 + game.Round, 100 + ap * 10 + game.Used[ap]);
            string result = roll < chance * 0.25f && Pref(c, ap) >= 0f ? "Crit" : roll < chance ? "Success" : "Fail";
            game.Score += result == "Crit" ? 2 : result == "Success" ? 1 : -1;
            game.Used[ap]++;
            game.Round++;
            try { Player.TallySkill(ApproachSkill[ap], 1); } catch { }
            DpMood.React(result == "Fail" ? "Los" : "Win", "persuade " + Approaches[ap]);
            Debug.Log(string.Format("[ConversationMode] Persuade round {0}: {1} chance {2:0.00} roll {3:0.00} pref {4:+0.0;-0.0} -> {5} (score {6}).",
                game.Round, Approaches[ap], chance, roll, Pref(c, ap), result, game.Score));
            return result;
        }

        // Ends the game; returns "Won", "Lost" or "Even" (null when no round was played).
        public static string FinishPersuade()
        {
            PersuadeGame g = game;
            EndGame();
            if (g == null || g.Round == 0) return null;
            SocialContext c = g.C;
            NpcDisposition.Change(c, "Persuade", 1, "persuade (score " + g.Score + ")",
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Score", g.Score } });
            string result = g.Score > 0 ? "Won" : g.Score < 0 ? "Lost" : "Even";
            if (g.Score > 0)
            {
                Open(c);
                SetBonus(c, g.Score >= 3 ? 2 : 1);
            }
            else if (g.Score <= -2)
                SetBonus(c, -1);
            Debug.Log("[ConversationMode] Persuade over: score " + g.Score + ", " + result + ".");
            return result;
        }

        // ---------------- Bribe ----------------
        internal static float Greed(SocialContext c)
        {
            NpcArch a = Archetypes.For(c);
            float quirk = Seeded(c.Npc.Key, 78, 0);
            float g = (a != null ? a.Greed : 0.4f) + (quirk - 0.5f) * 0.3f;
            // v0.46.0: Web.txt [Sum:GreedStart] (the archetype's greed and a quirk fixed per NPC, own number Quirk 0..1).
            g = Web.Sum("GreedStart", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Quirk", quirk } });
            g = Web.Sum("Greed", c, g, Web.NoBuiltIn);   // Web.txt [Sum:Greed] (v0.44.3: only rule)
            return Mathf.Clamp01(g);
        }

        internal static bool Honest(SocialContext c)
        {
            return Web.Is("Honest", c);   // Web.txt [Group:Honest] (v0.44.3: only rule)
        }

        internal static int Price(SocialContext c)
        {
            float wb = Web.FirstNumberOnly("BribePrice", c);   // v0.41.0: Web.txt [First:BribePrice]
            float greed = Greed(c), quirk = Seeded(c.Npc.Key, 79, 0);
            // v0.46.0: Web.txt [Sum:BribePriceFinal], own numbers BasePrice ([First:BribePrice]), Greed, Quirk (0..1).
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "BasePrice", float.IsNaN(wb) ? BasePriceOf(c) : wb }, { "Greed", greed }, { "Quirk", quirk } };
            return Mathf.RoundToInt(Web.Sum("BribePriceFinal", c, 0f, Web.NoBuiltIn, v));
        }

        static float BasePriceOf(SocialContext c)
        {
            switch ((FactionFile.SocialGroups)c.SocialGroup)
            {
                case FactionFile.SocialGroups.Commoners: return 15f;
                case FactionFile.SocialGroups.Merchants: return 40f;
                case FactionFile.SocialGroups.Scholars: return 30f;
                case FactionFile.SocialGroups.Nobility: return 120f;
                case FactionFile.SocialGroups.Underworld: return 25f;
                default: return 20f;
            }
        }

        // v0.46.0: Web.txt [Sum:BribeAccept] (own numbers Ratio = offer / price, Greed) and [Sum:BribeOffended] (the
        // chance a refused bribe offends: honest NPCs always; own numbers Greed, Roll 0..1 fixed per NPC and day).
        internal static float BribeAccept(SocialContext c, float ratio, float greed)
        {
            return Web.Sum("BribeAccept", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ratio", ratio }, { "Greed", greed } }, null, ConversationModeMain.CurTone());
        }

        internal static bool BribeOffends(SocialContext c, float greed, float roll)
        {
            return Web.Sum("BribeOffended", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Greed", greed }, { "Roll", roll } }, null, ConversationModeMain.CurTone()) >= 1f;
        }

        public static List<int> BribeOffers(SocialContext c)
        {
            var r = new List<int>();
            int gold = 0;
            try { gold = Player.GoldPieces; } catch { }
            int price = Price(c);
            foreach (float f in new[] { 0.5f, 1f, 2f })
            {
                int a = Mathf.Max(5, Mathf.RoundToInt(price * f / 5f) * 5);
                if (a <= gold && !r.Contains(a)) r.Add(a);
            }
            return r;
        }

        // "Accept", "Refuse" or "Offended".
        // v0.40.0: priceScale > 1 when the bribe buys more than an answer (a look); "Generous" = accepted at 2x the price
        // or more, "Insulted" = refused at under half of it.
        public static string Bribe(SocialContext c, int amount, float priceScale = 1f)
        {
            Use(bribeDay, c.Npc.Key);
            float greed = Greed(c), ratio = amount / (Price(c) * Mathf.Max(0.1f, priceScale));
            float accept = BribeAccept(c, ratio, greed);
            float roll = Seeded(c.Npc.Key, Social.Today(), 200 + amount);
            string kind;
            if (Try(c, "Bribe", amount + " gold", accept, roll, null, out accept))
            {
                kind = ratio >= 2f ? "Generous" : "Accept";   // (word choice: Generous = 2x the price, Insulted = under half)
                try { Player.GoldPieces = Mathf.Max(0, Player.GoldPieces - amount); } catch { }
                Coin();
                ConversationLayout.Meta("Paid " + amount + " gold", ConversationLayout.MetaGold);   // v0.42.1
                NpcDisposition.Change(c, "BribeTaken", 1, "bribe " + amount,
                    new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ratio", ratio }, { "Greed", greed } });
                SetBonus(c, ratio >= 2f ? 2 : 1);
                DpMood.React("Win", "bribe taken");
            }
            else if (BribeOffends(c, greed, Seeded(c.Npc.Key, Social.Today(), 300)))
            {
                kind = "Offended";
                NpcDisposition.Change(c, "BribeOffended", 1, "bribe offered (offended)");
                DpMood.Mood("Ang", 0f, "offended by a bribe");
            }
            else
            {
                kind = ratio < 0.5f ? "Insulted" : "Refuse";
                NpcDisposition.Change(c, "BribeRefused", 1, "bribe refused" + (ratio < 0.5f ? " (insultingly low)" : ""),
                    new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ratio", ratio }, { "Greed", greed } });
                DpMood.React("Los", "bribe refused");
            }
            Debug.Log(string.Format("[ConversationMode] Bribe {0} gold: price {1}, greed {2:0.00}, accept {3:0.00}, roll {4:0.00} -> {5}.",
                amount, Price(c), greed, accept, roll, kind));
            return kind;
        }

        // v0.43.0: the price the NPC names when asked ("Name your price"): its own price, a little greedier.
        internal static int NamedPrice(SocialContext c, float priceScale)
        {
            float g = Greed(c);
            float f = Web.Sum("BribeNamePrice", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Greed", g } });   // Web.txt [Sum:BribeNamePrice], own number Greed
            int a = Mathf.RoundToInt(Price(c) * Mathf.Max(0.1f, priceScale) * f / 5f) * 5;
            return Mathf.Max(5, a);
        }

        // v0.43.0: the player pays the price the NPC named: taken, no roll (the NPC set it).
        internal static void BribeDeal(SocialContext c, int amount)
        {
            Use(bribeDay, c.Npc.Key);
            try { Player.GoldPieces = Mathf.Max(0, Player.GoldPieces - amount); } catch { }
            Coin();
            ConversationLayout.Meta("Paid " + amount + " gold", ConversationLayout.MetaGold);
            float gr = Greed(c);
            NpcDisposition.Change(c, "BribeTheirPrice", 1, "bribe paid at their price " + amount,
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Greed", gr } });
            SetBonus(c, 1);
            DpMood.React("Win", "bribe taken (their price)");
            Debug.Log("[ConversationMode] Bribe: paid the NPC's own price, " + amount + " gold.");
        }

        // ---------------- Intimidate ----------------
        static float Courage(SocialContext c)
        {
            NpcArch a = Archetypes.For(c);
            float cq = Seeded(c.Npc.Key, 80, 0);
            float v = (a != null ? a.Courage : 0.5f) + (cq - 0.5f) * 0.3f;
            // v0.46.0: Web.txt [Sum:CourageStart] (own number Quirk 0..1).
            v = Web.Sum("CourageStart", c, 0f, v, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Quirk", cq } });
            v = Web.Sum("Courage", c, v, Web.NoBuiltIn);   // Web.txt [Sum:Courage] (v0.44.3: only rule)
            return Mathf.Clamp(v, 0.05f, 0.95f);
        }

        // "Success", "Fail" or "Brave".
        public static string Intimidate(SocialContext c, string threat = null)
        {
            Use(intimidateDay, c.Npc.Key);
            PlayerEntity p = Player;
            // Web.txt [Sum:IntimidatePower], the threat kind as Choice (Strength, Blade, Magic, Shadow, Guild...). v0.44.3: only rule.
            float power = Web.Sum("IntimidatePower", c, 0f, Web.NoBuiltIn, null, null, -1, threat);
            // v0.43.0 (user): each threat has its own weight: what the player really has behind it, and how this NPC
            // takes that kind of threat (a mage shrugs at spells, a noble at rank...). Web.txt [Sum:ThreatMeansPower].
            if (threat != null) power += ContextualResponses.MeansPower(c, threat);
            float courage = Courage(c);
            float chance = Mathf.Clamp(0.45f + power - (courage - 0.5f), 0.05f, 0.90f);
            var iv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Power", power }, { "Courage", courage } };
            int tone = ConversationModeMain.CurTone();
            chance = Web.Sum("IntimidateChance", c, 0f, Web.NoBuiltIn, iv, null, tone);   // v0.46.0: Web.txt [Sum:IntimidateChance]; v0.51.2 Web-only, tone rows
            float roll = Seeded(c.Npc.Key, Social.Today(), 400);
            try { p.TallySkill(DFCareer.Skills.Streetwise, 1); } catch { }
            string kind;
            if (Try(c, "Intimidate", threat, chance, roll, null, out chance))
            {
                kind = "Success";
                scaredDay[c.Npc.Key] = Social.Today();
                NpcDisposition.Change(c, "Intimidated", 1, "intimidated");
                SetBonus(c, 2);
            }
            else if (Web.Sum("IntimidateBrave", c, 0f, Web.NoBuiltIn, iv, null, tone) >= 1f)   // v0.46.0: Web.txt [Sum:IntimidateBrave]
            {
                kind = "Brave";
                NpcDisposition.Change(c, "IntimidateBrave", 1, "intimidation stood up to");
                DpMood.Mood("Ang", 0f, "stood up to a threat");
            }
            else
            {
                kind = "Fail";
                NpcDisposition.Change(c, "IntimidateFailed", 1, "intimidation failed");
                DpMood.React("Los", "intimidation failed");
            }
            Debug.Log(string.Format("[ConversationMode] Intimidate: power {0:0.00}, courage {1:0.00}, chance {2:0.00}, roll {3:0.00} -> {4}.",
                power, courage, chance, roll, kind));
            return kind;
        }
    }

    public partial class ConversationModeMain
    {
        static readonly string[] PersuadeFallbackOpen = { "You strike me as someone worth knowing.", "Here's one you'll like.", "You'd do well to hear me out.", "I've done things worth hearing about." };
        static readonly List<string> NoTexts = new List<string>();
        static readonly List<Action> NoActions = new List<Action>();

        void Busy(ConversationLayout lay) { lay.BeginChoices("", NoTexts, NoActions); }

        // ---------------- Persuade ----------------
        internal void StartPersuade()
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || !SocialActs.CanPersuade()) return;
            SocialActs.BeginPersuade(c);
            PersuadeChoices();
        }

        void PersuadeChoices()
        {
            ConversationLayout lay = CurrentLayout();
            SocialActs.PersuadeGame g = SocialActs.Game;
            if (lay == null || g == null) { SocialActs.EndGame(); return; }
            var texts = new List<string>();
            var acts = new List<Action>();
            for (int i = 0; i < SocialActs.Approaches.Length; i++)
            {
                int ap = i;
                texts.Add(SocialActs.Approaches[i]);
                acts.Add(() => PersuadeRound(ap));
            }
            texts.Add(g.Round == 0 ? "Never mind." : "That's enough for now.");
            acts.Add(PersuadeFinish);
            lay.BeginChoices("Round " + (g.Round + 1) + " of " + SocialActs.Rounds, texts, acts);
        }

        void PersuadeRound(int ap)
        {
            ConversationLayout lay = CurrentLayout();
            SocialActs.PersuadeGame g = SocialActs.Game;
            if (lay == null || g == null) { SocialActs.EndGame(); return; }
            Busy(lay);
            string name = SocialActs.Approaches[ap];
            lay.AddPlayerLine(SocialActs.Line(g.C, "Persuade:" + name + ":Open") ?? PersuadeFallbackOpen[ap]);
            string result = SocialActs.PersuadeRound(ap);
            string answer = SocialActs.Line(g.C, "Persuade:" + name + ":" + result);
            if (answer == null && result == "Crit") answer = SocialActs.Line(g.C, "Persuade:" + name + ":Success");
            if (answer == null) answer = result == "Fail" ? "Hm. No." : "Hm. Go on.";
            Action next = g.Round < SocialActs.Rounds ? (Action)PersuadeChoices : PersuadeFinish;
            SayLines(new List<string> { answer }, next, true);
        }

        void PersuadeFinish()
        {
            ConversationLayout lay = CurrentLayout();
            SocialActs.PersuadeGame g = SocialActs.Game;
            SocialContext c = g != null ? g.C : null;
            string result = SocialActs.FinishPersuade();
            if (lay != null) lay.EndOffer();
            if (result == null || c == null) return;
            string closing = SocialActs.Line(c, "Persuade:Result:" + result);
            if (!string.IsNullOrEmpty(closing)) SayLines(new List<string> { closing }, null);
        }

        // ---------------- Bribe ----------------
        internal void StartBribe()
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || !SocialActs.CanBribe()) return;
            var texts = new List<string>();
            var acts = new List<Action>();
            foreach (int amount in SocialActs.BribeOffers(c))
            {
                int a = amount;
                texts.Add(a + " gold");
                acts.Add(() => BribeOffer(c, a));
            }
            texts.Add("Never mind.");
            acts.Add(() => { ConversationLayout l = CurrentLayout(); if (l != null) l.EndOffer(); });
            lay.BeginChoices("", texts, acts);
        }

        void BribeOffer(SocialContext c, int amount)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c != Social.Current) { if (lay != null) lay.EndOffer(); return; }
            Busy(lay);
            lay.AddPlayerLine(SocialActs.Line(c, "Bribe:Offer") ?? "Perhaps a little coin would help.");
            string kind = SocialActs.Bribe(c, amount);
            if (kind == "Generous") kind = "Accept";
            if (kind == "Insulted") kind = "Refuse";
            string answer = SocialActs.Line(c, "Bribe:" + kind) ?? (kind == "Accept" ? "Well, now." : "Keep your coin.");
            SayLines(new List<string> { answer }, () => { ConversationLayout l = CurrentLayout(); if (l != null) l.EndOffer(); }, true);
        }

        // ---------------- Intimidate ----------------
        internal void StartIntimidate()
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || !SocialActs.CanIntimidate()) return;
            Busy(lay);
            lay.AddPlayerLine(SocialActs.Line(c, "Intimidate:Open") ?? "Talk. Or you'll wish you had.");
            string kind = SocialActs.Intimidate(c);
            string answer = SocialActs.Line(c, "Intimidate:" + kind);
            if (answer == null && kind == "Brave") answer = SocialActs.Line(c, "Intimidate:Fail");
            if (answer == null) answer = kind == "Success" ? "Fine. What do you want to know?" : "You don't scare me.";
            SayLines(new List<string> { answer }, () => { ConversationLayout l = CurrentLayout(); if (l != null) l.EndOffer(); }, true);
        }
    }
}
