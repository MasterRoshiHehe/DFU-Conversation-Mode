// Conversation Mode - NPC disposition framework v1 (v0.25.0)
// Spec: research/social-minigame-ideas.md sections U-Y.
//
// Effective disposition = vanilla disposition (TalkManager.reactionToPlayer: faction rep, social group, biography,
// reaction mods; never edited at the source) + this NPC's Opinion (-80..+40, vanilla part capped at 60, saved per static NPC in
// SocialNpcRecord). Memory (met, times met, last meeting, facts, flags) is permanent; Opinion decays lazily at the
// next meeting: effective days away = min(days, 60), 1 point toward 0 per 4 of them.
//
// Every change goes through Social.Adjust (here: NpcDisposition.Adjust): it clamps, logs "[ConversationMode] Opinion",
// moves the DP mood when a mood threshold is crossed and the panel picks the new value up the next frame.
//
// SharedDisposition (Immersive, on): the TalkToNpc prefix adds Opinion to reactionToPlayer before the greeting /
// refusal is decided (so refusal at < -20 uses the combined value and Advanced Dialogue / other mods reading the
// field see it), and mid-conversation changes write base + Opinion back into the field.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallConnect.Arena2;

namespace ConversationMode
{
    public static class NpcDisposition
    {
        public static bool SharedEnabled = true;   // Immersive > SharedDisposition
        public static int Display = 2;
        public static bool ShakeOnLoss = true;     // Immersive > OpinionShake             // Window > DispositionDisplay: 0 Number, 1 Word, 2 Both

        // v0.33.0 disposition redesign (user 2026-12-17): hard -100..100 (100 = madly in love). Opinion is what the
        // player EARNED with this NPC and is the only way past the unearned ceiling.
        public const int OpinionMin = -80, OpinionMax = 70;
        const int DecayDaysCap = 60, DaysPerPoint = 4;

        // The conversation the opinion was written into (SharedDisposition): its vanilla base.
        static bool applied;
        static int baseReaction;
        static FieldInfo fReaction;

        static FieldInfo ReactionField()
        {
            if (fReaction == null)
                fReaction = typeof(TalkManager).GetField("reactionToPlayer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return fReaction;
        }

        static int Clamp100(int v) { return Mathf.Clamp(v, -100, 100); }

        // ---------------- Composition (v0.33.0) ----------------
        // Disposition = clamp(Standing + Temperament, -70, Ceiling) + Earned, clamped to -100..100.
        //   Standing    the game's own reaction (faction + social group rep, biography...), curved: at most +25 / -40;
        //               lore NPCs only +-10 (their favour has to be earned).
        //   Temperament the NPC's archetype: warmth, what it rates in the player (stats, wealth, law, guild rank, fame,
        //               piety, same race), the groups it likes or dislikes. At most +-15.
        //   Ceiling     20..30 by personality (user): a warm Jester gives more before you earned it than a Ruler.
        //   Earned      Opinion (this NPC's own memory of you) + for lore NPCs their faction reputation, capped by the
        //               player's bond with that court (stranger 0, in service +10, sworn +20, inner circle +30).
        public class Parts
        {
            public int Base, Standing, Temper, Feel, Envy, Ceiling, Unearned, Rep, RepCap, Total, Tags;
            public string Bond, Why;
        }
        static Parts cur;          // this conversation's parts (without opinion)
        static string curKey;
        static int curBase = int.MinValue;

        static Parts Compose(TalkManager tm, int baseValue, SocialNpcRecord r)
        {
            string key = r != null ? r.Key : Social.RecordKey(tm);
            if (cur != null && key == curKey && baseValue == curBase) return cur;
            Parts p = new Parts { Base = baseValue, Ceiling = 30 };
            NpcArch a = null;
            try { a = Archetypes.For(tm); } catch { }
            bool unique = a != null && a.Unique != 0;
            // v0.46.0: Web.txt [Sum:Standing] / [Sum:Ceiling] / [Sum:Unearned]. The talk may not have its context yet
            // (this runs before the window opens), so the NPC's numbers are passed as own numbers, never read from it.
            var dv = ArchVars(a);
            dv["GameBase"] = baseValue;
            p.Standing = Mathf.RoundToInt(Web.Sum("Standing", null, 0f, Web.NoBuiltIn, dv));
            var why = new System.Text.StringBuilder();
            if (a != null) p.Temper = Temperament(tm, a, why);
            p.Ceiling = Mathf.RoundToInt(Web.Sum("Ceiling", null, 0f, Web.NoBuiltIn, dv));
            // v0.35.2: how the NPC's groups feel about the player's (FactionFeelings.txt), +-10.
            var feelWhy = new System.Text.StringBuilder();
            try { p.Feel = FactionFeelings.Feelings(tm, feelWhy); } catch { }
            // v0.38.0 (plan step C): envy and rivalry with a fellow guild member, +-8.
            var envyWhy = new System.Text.StringBuilder();
            try { p.Envy = GuildEnvy.Part(tm, envyWhy); } catch { }
            dv["Standing"] = p.Standing; dv["Temper"] = p.Temper; dv["Feel"] = p.Feel; dv["Envy"] = p.Envy; dv["Ceil"] = p.Ceiling;
            p.Unearned = Mathf.RoundToInt(Web.Sum("Unearned", null, 0f, Web.NoBuiltIn, dv));
            if (feelWhy.Length > 0) why.Append(feelWhy);
            if (envyWhy.Length > 0) why.Append(envyWhy);
            if (unique) UniqueRep(tm, a, p);
            // v0.72.0 system 4: what this NPC has heard of the player's deeds (invisible tags), capped nudge, outside the ceiling
            try
            {
                SocialContext tc = Social.Current != null && Social.Current.Tm == tm ? Social.Current : null;
                if (tc == null) { tc = new SocialContext { Tm = tm, Npc = r }; Social.FillContext(tc, tm); }
                p.Tags = PlayerTags.Nudge(tc);
                // v0.76.1 system 9: street NPCs (no records) also go by the fresh town talk, at most +-5
                if (tm != null && tm.CurrentNPCType == TalkManager.NPCType.Mobile) p.Tags += AreaOpinion.MobileNudge(tc);
                // v0.75.0 ripple: a child whose parents warned it about the player (checked as the talk opens)
                if (Web.IsChild(tc)) { Ripple.CheckChild(tc); p.Tags += Ripple.Disposition(tc); }
            }
            catch { p.Tags = 0; }
            p.Why = why.ToString();
            cur = p; curKey = key; curBase = baseValue;
            return p;
        }

        // v0.46.0: an archetype's numbers as a Web table's own numbers (HasArch 0 = none: average values).
        internal static Dictionary<string, float> ArchVars(NpcArch a)
        {
            return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "HasArch", a != null ? 1f : 0f }, { "ArchUnique", a != null && a.Unique != 0 ? 1f : 0f },
                { "ArchCeiling", a != null ? a.Ceiling : 30f }, { "ArchWarmth", a != null ? a.Warmth : 0f },
                { "ArchIntensity", a != null ? a.Intensity : 0f }, { "ArchForgive", a != null ? a.Forgive : 1f },
            };
        }

        static int Total(Parts p, int opinion)
        {
            return Clamp100(p.Unearned + p.Rep + p.Tags + opinion);
        }

        static int Combine(int baseValue, int opinion)
        {
            TalkManager tm = TalkManager.Instance;
            SocialNpcRecord r = Social.Current != null ? Social.Current.Npc : null;
            return Total(Compose(tm, baseValue, r), opinion);
        }

        // -1..1 readings of the player, in ArchParams.Values order: INT STR PER Wealth Law Guild Fame Piety Race
        internal static readonly string[] ReadNames = { "INT", "STR", "PER", "Wealth", "Law", "Guild", "Fame", "Piety", "Race" };

        internal static float[] PlayerFactors(TalkManager tm)
        {
            float[] f = new float[9];
            try
            {
                var pe = GameManager.Instance.PlayerEntity;
                // v0.35.0: only guild ranks this NPC knows about count (GuildKnowledge: secret guilds stay secret).
                float best = 0f;
                foreach (var kv in GameManager.Instance.GuildManager.GetMembershipData(false))
                    best = Mathf.Max(best, kv.Value.rank * GuildKnowledge.KnownMembership(tm, (FactionFile.GuildGroups)kv.Key));
                float piety = 0f;
                foreach (int d in Retaliation.DivineIds)
                {
                    FactionFile.FactionData fd;
                    if (pe.FactionData.GetFactionData(d, out fd)) piety = Mathf.Max(piety, fd.rep);
                }
                string nr = Archetypes.RaceKey(tm);
                float sameRace = nr != null && nr.Equals(pe.Race.ToString(), StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
                // Web.txt [Sum:PlayerRead] (Choice = INT STR PER Wealth Law Guild Fame Piety Race). v0.44.3: the only rule.
                var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "KnownRank", best }, { "Piety", piety }, { "SameRace", sameRace } };
                SocialContext c = Social.Current;
                for (int i = 0; i < f.Length; i++) f[i] = Web.Sum("PlayerRead", c, 0f, Web.NoBuiltIn, vars, null, -1, ReadNames[i]);
            }
            catch { }
            return f;
        }

        static int Temperament(TalkManager tm, NpcArch a, System.Text.StringBuilder why)
        {
            float[] f = PlayerFactors(tm);
            float dot = 0f;
            for (int i = 0; i < f.Length; i++) dot += a.Value(i) * f[i];
            float values = Mathf.Clamp(dot * 2f, -8f, 8f);
            // Tastes: the groups the archetype likes / dislikes, read from the player's memberships and standing.
            float liked = 0f, disliked = 0f;
            ArchParams pp = Archetypes.Get(a.Primary);
            foreach (string k in pp.Likes) liked += PlayerIn(k, tm);
            foreach (string k in pp.Dislikes) disliked += PlayerIn(k, tm);
            float taste = Mathf.Clamp((3f * liked - 3f * disliked) * a.Intensity, -6f, 6f);
            // v0.46.0: Web.txt [Sum:Temperament], own numbers ValueDot (the archetype's values x how the player comes
            // across, [Sum:PlayerRead]), Liked / Disliked (how much the player belongs to the groups it likes / dislikes).
            var v = ArchVars(a);
            v["ValueDot"] = dot; v["Liked"] = liked; v["Disliked"] = disliked;
            int r = Mathf.RoundToInt(Web.Sum("Temperament", null, 0f, Web.NoBuiltIn, v));
            why.AppendFormat("warmth {0:+0.0;-0.0}, values {1:+0.0;-0.0}, tastes {2:+0.0;-0.0}", a.Warmth * 3f, values, taste);
            return r;
        }

        // How much the player belongs to a group key, 0..1 (negative for a bad name with a social group).
        internal static float PlayerIn(string key) { return PlayerIn(key, TalkManager.Instance); }

        // v0.35.0: memberships count only as far as this NPC knows about them (GuildKnowledge).
        internal static float PlayerIn(string key, TalkManager tm)
        {
            try
            {
                var pe = GameManager.Instance.PlayerEntity;
                var gm = GameManager.Instance.GuildManager;
                if (key.StartsWith("Guild:", StringComparison.OrdinalIgnoreCase))
                {
                    string g = key.Substring(6);
                    if (g.Equals("ThievesGuild", StringComparison.OrdinalIgnoreCase)) g = "GeneralPopulace";
                    FactionFile.GuildGroups gg = (FactionFile.GuildGroups)Enum.Parse(typeof(FactionFile.GuildGroups), g, true);
                    return GuildKnowledge.KnownMembership(tm, gg);
                }
                if (key.Equals("Temple", StringComparison.OrdinalIgnoreCase))
                    return GuildKnowledge.KnownMembership(tm, FactionFile.GuildGroups.HolyOrder);
                if (key.StartsWith("Deity:", StringComparison.OrdinalIgnoreCase))
                {
                    IGuild t;
                    if (gm.GetJoinedGuildOfGuildGroup(FactionFile.GuildGroups.HolyOrder, out t))
                    {
                        string deity = ((Temple.Divines)t.GetFactionId()).ToString();
                        return deity.Equals(key.Substring(6), StringComparison.OrdinalIgnoreCase) ? GuildKnowledge.KnownMembership(tm, FactionFile.GuildGroups.HolyOrder) : 0f;
                    }
                    return 0f;
                }
                if (key.StartsWith("Social:", StringComparison.OrdinalIgnoreCase))
                {
                    int sg = (int)(FactionFile.SocialGroups)Enum.Parse(typeof(FactionFile.SocialGroups), key.Substring(7), true);
                    return Mathf.Clamp(pe.SGroupReputations[sg] / 50f, -1f, 1f);
                }
                if (key.StartsWith("Faction:", StringComparison.OrdinalIgnoreCase))
                {
                    int id = int.Parse(key.Substring(8));
                    IGuild g = gm.GetGuild(id);
                    if (g != null && g.IsMember()) return GuildKnowledge.Known(tm, FactionFile.GuildGroups.None, id, g.Rank);
                    FactionFile.FactionData fd;
                    return pe.FactionData.GetFactionData(id, out fd) ? Mathf.Clamp(fd.rep / 50f, -1f, 1f) : 0f;
                }
            }
            catch { }
            return 0f;
        }

        // Lore NPCs (user): their faction reputation counts as earned favour, up to a bracket set by the player's bond
        // with that court. Stranger (rep < 10): nothing. In service (rep 10+): +10. Sworn (a knight of an order of the
        // same region, or rep 50+): +20. Inner circle (sworn AND rep 80+): +30.
        static void UniqueRep(TalkManager tm, NpcArch a, Parts p)
        {
            try
            {
                var pe = GameManager.Instance.PlayerEntity;
                int id = tm.StaticNPC != null ? tm.StaticNPC.Data.factionID : 0;
                FactionFile.FactionData fd;
                if (id == 0 || !pe.FactionData.GetFactionData(id, out fd)) return;
                int rep = fd.rep;
                FactionFile.FactionData parent;
                if (fd.parent != 0 && pe.FactionData.GetFactionData(fd.parent, out parent)) rep = Mathf.Max(rep, parent.rep);
                bool sworn = false;
                IGuild order;
                if (GameManager.Instance.GuildManager.GetJoinedGuildOfGuildGroup(FactionFile.GuildGroups.KnightlyOrder, out order))
                {
                    FactionFile.FactionData od;
                    if (pe.FactionData.GetFactionData(order.GetFactionId(), out od) && (od.region == fd.region || fd.region < 0)) sworn = true;
                }
                if (rep >= 80 && sworn) { p.RepCap = 30; p.Bond = "inner circle"; }
                else if (sworn || rep >= 50) { p.RepCap = 20; p.Bond = "sworn"; }
                else if (rep >= 10) { p.RepCap = 10; p.Bond = "in service"; }
                else { p.RepCap = 0; p.Bond = "stranger"; }
                p.Rep = Mathf.Clamp(rep / 3, -20, p.RepCap);
                // v0.46.0: Web.txt [First:CourtBond], [Sum:CourtRepCap], [Sum:CourtRep] (own numbers CourtRep, Sworn, Cap).
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "CourtRep", rep }, { "Sworn", sworn ? 1f : 0f } };
                p.Bond = Web.FirstWord("CourtBond", null, p.Bond, null, -1, null, v) ?? p.Bond;
                p.RepCap = Mathf.RoundToInt(Web.Sum("CourtRepCap", null, 0f, p.RepCap, v));
                v["Cap"] = p.RepCap;
                p.Rep = Mathf.RoundToInt(Web.Sum("CourtRep", null, 0f, p.Rep, v));
            }
            catch { }
        }

        // Tester log / Report: the breakdown of the current NPC's disposition.
        public static string Breakdown()
        {
            Parts p = cur;
            SocialContext c = Social.Current;
            if (p == null) return null;
            int op = c != null && c.Npc != null ? c.Npc.Opinion : 0;
            NpcArch a = Archetypes.For(c);
            return string.Format("disposition {0} = unearned {1} (standing {2} from game {3} + temperament {4} + faction feelings {10} + guild envy {11} [{5}], ceiling {6}){7} + opinion {8}; archetype {9}",
                Total(p, op), p.Unearned, p.Standing, p.Base, p.Temper, p.Why, p.Ceiling,
                p.Bond != null ? " + court favour " + p.Rep + " (" + p.Bond + ", cap " + p.RepCap + ")" : "", op, a != null ? a.ToString() : "none", p.Feel, p.Envy);
        }

        // v0.74.0: days away captured when a talk's first decay moved LastDay (key -> day, days away, TimesMet then). Memory only.
        internal static readonly Dictionary<string, int[]> awayAtOpen = new Dictionary<string, int[]>();
        public static int AwayDays(SocialNpcRecord r, int today)
        {
            if (r == null) return 0;
            int[] a;
            if (r.Key != null && awayAtOpen.TryGetValue(r.Key, out a) && a[0] == today && a[2] == r.TimesMet && r.LastDay == today) return a[1];
            return r.LastDay > 0 ? Mathf.Max(0, today - r.LastDay) : 0;
        }

        // Lazy decay, once per new day of meeting. Also moves LastDay/PrevDay.
        public static void Decay(SocialNpcRecord r, int today)
        {
            if (r == null) return;
            if (r.LastDay > 0 && today > r.LastDay)
            {
                if (r.Opinion != 0)
                {
                    // v0.33.0: forgiving archetypes let a grudge go sooner (Caregiver 2x), grudge holders slower
                    // (Ruler, Outlaw 0.6x). Fondness fades at the normal rate.
                    float forgive = 1f;
                    if (r.Opinion < 0)
                        try { NpcArch na = Archetypes.For(TalkManager.Instance); if (na != null) forgive = na.Forgive; } catch { }
                    int steps = DecaySteps(today - r.LastDay, r.Opinion, forgive, LongMemory.Bonded(r));   // v0.74.0: bonded = half rate
                    if (steps > 0)
                    {
                        int old = r.Opinion;
                        r.Opinion = r.Opinion > 0 ? Mathf.Max(0, r.Opinion - steps) : Mathf.Min(0, r.Opinion + steps);
                        // v0.74.0 (user 04:08): a bonded NPC's grudge decays only to a floor until the player has earned forgiveness
                        if (old < 0)
                        {
                            int floor = 0;
                            try { floor = LongMemory.GrudgeFloor(r); } catch { }
                            if (floor < 0 && old <= floor && r.Opinion > floor) r.Opinion = floor;   // above the floor (won back) it fades on
                        }
                        if (r.Opinion != old)
                            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Opinion {0}: {1} -> {2} (decay, {3} days away).", r.Key, old, r.Opinion, today - r.LastDay));
                    }
                }
                // v0.74.0: the time away as it was at this talk's open (the greeting reads it after LastDay moved)
                awayAtOpen[r.Key] = new int[] { today, today - r.LastDay, r.TimesMet };
                r.PrevDay = r.LastDay;
                r.LastDay = today;
            }
        }

        // v0.46.0: Web.txt [Sum:DecaySteps] (points the opinion moves back toward 0), own numbers Days (away),
        // Opinion, Forgive (the archetype's, 1 = average; only for a grudge).
        internal static int DecaySteps(int daysAway, int opinion, float forgive, bool bonded = false)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Days", daysAway }, { "Opinion", opinion }, { "Forgive", forgive }, { "Bonded", bonded ? 1 : 0 } };
            return Mathf.RoundToInt(Web.Sum("DecaySteps", null, 0f, Web.NoBuiltIn, v));
        }

        // Talk start (Social.TalkStart): memory bookkeeping.
        public static void Meet(SocialNpcRecord r, int today)
        {
            if (r == null) return;
            if (r.Key != null && r.Key.StartsWith("M|"))
                r.Opinion = 0;   // mobile NPCs: opinion lives for one conversation only
            Decay(r, today);
            if (r.LastDay <= 0) r.LastDay = today;
            r.Met = true;
            r.TimesMet++;
            try { LongMemory.CheckBond(r, 0); } catch { }   // v0.74.0 system 7: met 5+ times bonds
        }

        // Called from the TalkToNpc prefix, after vanilla set reactionToPlayer and before greeting / refusal.
        public static void ApplyAtTalk(TalkManager tm)
        {
            applied = false;
            if (!Social.Enabled || !SharedEnabled || tm == null) return;
            try
            {
                FieldInfo f = ReactionField();
                if (f == null) return;
                SocialNpcRecord r = Social.Record(tm, false);
                if (r != null)
                {
                    if (r.Key != null && r.Key.StartsWith("M|")) r.Opinion = 0;
                    Decay(r, Social.Today());
                }
                baseReaction = (int)f.GetValue(tm);
                applied = true;
                int opinion = r != null ? r.Opinion : 0;
                Parts parts = Compose(tm, baseReaction, r);
                int total = Total(parts, opinion);
                // v0.99.4: this mod never lowers a quest NPC's reaction below the game's own, so it can't push one into refusing
                // the talk (which also skips the quest greeting)
                if (total < baseReaction && tm.CurrentNPCType == TalkManager.NPCType.Static && Retaliation.IsQuestNpcObject(tm.StaticNPC))
                {
                    Retaliation.QuestBlocked("greeting lowered from " + baseReaction + " to " + total);
                    total = baseReaction;
                }
                f.SetValue(tm, total);
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Disposition " + (r != null ? r.Key : "?") + ": " + Breakdown2(parts, opinion)
                    + "; knows your guilds: " + GuildKnowledge.Describe(tm));
            }
            catch (Exception e)
            {
                applied = false;
                Debug.LogWarning("[ConversationMode] SharedDisposition failed: " + e.Message);
            }
        }

        public static void TalkEnd() { applied = false; cur = null; curKey = null; curBase = int.MinValue; }

        static string Breakdown2(Parts p, int op)
        {
            return string.Format("{0} = unearned {1} (game {2} -> standing {3}, temperament {4}, faction feelings {9}, guild envy {10} [{5}], ceiling {6}){7} + opinion {8}",
                Total(p, op), p.Unearned, p.Base, p.Standing, p.Temper, p.Why, p.Ceiling, p.Bond != null ? " + court favour " + p.Rep + " (" + p.Bond + ")" : "", op, p.Feel, p.Envy);
        }

        // The combined value shown and used by the mod. raw = reactionToPlayer as the talk window has it.
        public static int Effective(int raw)
        {
            if (applied) return raw;   // already contains the opinion
            SocialContext c = Social.Current;
            int opinion = c != null && c.Npc != null && Social.Enabled ? c.Npc.Opinion : 0;
            return Combine(raw, opinion);
        }

        // v0.46.0: an opinion change by event key, Web.txt [Sum:OpinionChange] (Choice = key; vars = the moment's own
        // numbers, e.g. Ratio and Greed for a bribe). v0.48.0: Web.txt only (the old amounts were removed after a clean self-test).
        public static int ChangeAmount(SocialContext c, string key, Dictionary<string, float> vars = null)
        {
            float amount = Web.Sum("OpinionChange", c, 0f, Web.NoBuiltIn, vars, null, ConversationModeMain.SpokenTone(), key);
            // v0.99.36 PRISONER OVERHAUL D: kindness means more to a prisoner (Web [Sum:PrisonerKindness], Choice = the key)
            if (amount > 0f && Retaliation.IsBound(c))
                try { amount *= Mathf.Max(0f, Web.Sum("PrisonerKindness", c, 1f, Web.NoBuiltIn, vars, null, ConversationModeMain.SpokenTone(), key)); } catch { }
            return Mathf.RoundToInt(amount);
        }

        public static void Change(SocialContext c, string key, int tier, string reason, Dictionary<string, float> vars = null)
        {
            if (!Social.Enabled || c == null || c.Npc == null) return;
            TownTalk.Record(c, key, vars);   // v0.53.0: the act may become town gossip ([Sum:ActSeverity])
            Adjust(c, ChangeAmount(c, key, vars), tier, reason);
        }

        // v0.60.6 (user): "Apology appears only when a cause you know about exists". Every opinion change comes from
        // something the player did (Change keys + Second chances results), so the net change per NPC today tells whether
        // the player left a bad mark earlier today. Memory only, never saved; forgotten at the next day.
        internal static readonly Dictionary<string, KeyValuePair<int, int>> today = new Dictionary<string, KeyValuePair<int, int>>();
        static void NoteToday(string key, int delta)
        {
            if (string.IsNullOrEmpty(key) || delta == 0) return;
            int d = Social.Today();
            KeyValuePair<int, int> kv;
            int net = today.TryGetValue(key, out kv) && kv.Key == d ? kv.Value : 0;
            today[key] = new KeyValuePair<int, int>(d, net + delta);
        }
        public static int NetToday(string key)
        {
            KeyValuePair<int, int> kv;
            return !string.IsNullOrEmpty(key) && today.TryGetValue(key, out kv) && kv.Key == Social.Today() ? kv.Value : 0;
        }

        public static void Adjust(SocialContext c, int delta, int tier, string reason)
        {
            if (!Social.Enabled || c == null || c.Npc == null || delta == 0) return;
            if (delta < 0) Moments.OnOffence(c, reason);   // v0.84.0: any offence ends an interaction moment (its own penalty excepted)
            SocialNpcRecord r = c.Npc;
            int old = r.Opinion;
            // v0.35.0 (plan point 9): gains shrink the fonder the NPC already is (full at 0, 65% at 35, 30% at 70),
            // so the top end stays special. Fractions round up by chance. Losses are never softened.
            if (delta > 0 && old > 0)
            {
                float scaled = delta * GainScale(c, old);
                int whole = Mathf.FloorToInt(scaled);
                if (SocialActs.Roll(c, "gainscale") < scaled - whole) whole++;
                if (whole != delta)
                    if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Opinion gain {0} -> {1} (already at {2}).", delta, whole, old));
                delta = whole;
                if (delta == 0) return;
            }
            int now = Mathf.Clamp(old + delta, Limit("OpinionMin", OpinionMin), Limit("OpinionMax", OpinionMax));
            if (now == old) return;
            int moodBefore = 0, moodAfter = 0, before = 0, after = 0;
            try
            {
                int m;
                before = ConversationModeMain.Disposition(out m);
                moodBefore = MoodBand(before);
            }
            catch { }
            r.Opinion = now;
            try { LongMemory.CheckBond(r, 0); } catch { }   // v0.74.0 system 7: opinion beyond +-30 bonds
            if (applied && ReferenceEquals(c, Social.Current))
            {
                try
                {
                    FieldInfo f = ReactionField();
                    if (f != null && TalkManager.Instance != null)
                        f.SetValue(TalkManager.Instance, Combine(baseReaction, now));
                }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] SharedDisposition write failed: " + e.Message); }
            }
            try
            {
                int m;
                after = ConversationModeMain.Disposition(out m);
                moodAfter = MoodBand(after);
            }
            catch { }
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Opinion {0}: {1} -> {2} ({3:+0;-0}, tier {4}, {5}); disposition {6} -> {7}.",
                r.Key, old, now, delta, tier, reason, before, after));
            NoteToday(r.Key, now - old);
            if (now != old && ReferenceEquals(c, Social.Current))   // v0.87.0 face engine: the inner feel moves with every opinion change
                try { Face.Shift("Opinion", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Delta", now - old } }); } catch { }
            if (now < old && ReferenceEquals(c, Social.Current) && ShakeOnLoss)
                InWorldPortrait.Shake();   // v0.27.0 (user): the portrait shakes when the NPC thinks less of you
            if (moodAfter != moodBefore && ReferenceEquals(c, Social.Current) && !ConversationModeMain.Refused)
                Face.Request(moodAfter < 0 ? "OpinionBand:Low" : moodAfter > 0 ? "OpinionBand:High" : "OpinionBand:Mid", moodAfter < 0 ? "Ang" : moodAfter > 0 ? "Hap" : "", 0f, "opinion " + reason);
            // v0.67.18 (user): any opinion drop during the talk shows a negative portrait, even when the mood band
            // stays the same. The Los reaction also cuts off a positive reaction from vanilla's answer roll.
            if (now < old && ReferenceEquals(c, Social.Current) && !ConversationModeMain.Refused)
            {
                try
                {
                    if (moodAfter == moodBefore) Face.Request("OpinionDrop", "Ang", 4f, "opinion drop: " + reason);
                    Face.Overlay("OpinionDrop", "Los", "opinion drop: " + reason);
                }
                catch { }
            }
        }

        // v0.46.0: Web.txt [Sum:GainScale] (gains shrink the fonder the NPC already is; own number Old), and the opinion
        // limits [Sum:OpinionMin] / [Sum:OpinionMax].
        internal static float GainScale(SocialContext c, int old)
        {
            return Web.Sum("GainScale", c, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Old", old } });
        }

        internal static int Limit(string name, int builtIn) { return Mathf.RoundToInt(Web.Sum(name, null, 0f, builtIn)); }

        public static void AdjustCurrent(int delta, int tier, string reason)
        {
            Adjust(Social.Current, delta, tier, reason);
        }

        // v0.46.0: Web.txt [First:MoodBand] (own number Value): Low / Neutral / High. Also the Rep:<band> line variants
        // and the idle mood.
        internal static string Band(SocialContext c, int v)
        {
            return Web.First("MoodBand", c, null, -1, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Value", v } }) ?? "Neutral";
        }

        static int MoodBand(int v) { string b = Band(Social.Current, v); return b == "Low" ? -1 : b == "High" ? 1 : 0; }

        // ---------------- Display ----------------
        public static string Word(int v)
        {
            string b = WordBuiltIn(v);
            return Web.FirstWord("DispositionWord", null, b, null, -1, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Value", v } }) ?? b;   // v0.46.0
        }

        static string WordBuiltIn(int v)
        {
            if (v <= -61) return "Loathing";
            if (v <= -21) return "Hostile";
            if (v <= -1) return "Cold";
            if (v <= 9) return "Neutral";
            if (v <= 29) return "Friendly";
            if (v <= 59) return "Warm";
            if (v <= 79) return "Fond";
            return "Devoted";
        }

        // Immersive mode: how well the player reads people, 70% Personality + 30% Intelligence (0..100).
        static int SocialRead()
        {
            try
            {
                var st = GameManager.Instance.PlayerEntity.Stats;
                return Mathf.RoundToInt(Web.Sum("SocialRead", null, 0f, Mathf.RoundToInt(0.7f * st.LivePersonality + 0.3f * st.LiveIntelligence)));   // v0.46.0
            }
            catch { return 100; }
        }

        public static string Format(int v)
        {
            string number = v > 0 ? "+" + v : v.ToString();
            if (Social.Enabled)
            {
                int read = SocialRead();
                string vb = read < 25 ? "Hard to tell" : read < 40 ? (v <= -1 ? "Unfriendly" : v <= 9 ? "Indifferent" : "Friendly-ish") : null;
                // v0.46.0: Web.txt [First:DispositionVague] (own numbers Read, Value): what a poor reader of people sees.
                string vague = Web.FirstWord("DispositionVague", null, vb, null, -1, null, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Read", read }, { "Value", v } });
                if (vague != null) return vague;
            }
            switch (Display)
            {
                case 0: return number;
                case 1: return Word(v);
                default: return Word(v) + " (" + number + ")";
            }
        }
    }
}
