// Conversation Mode v0.33.0: Jung / Mark & Pearson archetypes (user 2026-12-17).
// Every NPC gets a primary + secondary archetype (70/30 blend) and an intensity from its record key (seeded,
// never the global Random). The pick is weighted by social group, guild, deity, faction, and race, with every
// archetype kept between 2% and 40% (never certain, never impossible). Unique lore NPCs (FACTION.TXT
// individuals) have a fixed archetype from ArchetypeTable.txt. The archetype drives behaviour (stare tolerance,
// notice, anger, hits, patience, forgiveness, warmth, tastes) and dialogue (Arch:<A>, Arch:<A>:Race:<R>,
// Unique:<id> line variants). Design: research/"Jung archetypes for DFU NPCs.md".
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game.Guilds;

namespace ConversationMode
{
    public enum Arch { Innocent, Everyman, Hero, Outlaw, Explorer, Creator, Ruler, Magician, Lover, Caregiver, Jester, Sage }

    public class ArchParams
    {
        public float StareTolerance = 0.5f, Notice = 0.5f, Anger = 0.3f, Hit = 0.15f, Forgive = 1f, Patience = 1f, Warmth = 0f;
        // What the archetype values in the player (-2..+2): INT STR PER Wealth Law Guild Fame Piety Race
        public float[] Values = new float[9];
        public List<string> Likes = new List<string>(), Dislikes = new List<string>(), Hidden = new List<string>();
        public List<string> Fears = new List<string>();
        public float Ceiling = 25f;   // most unearned disposition this archetype gives (user: 20..30 by personality)
        // v0.37.0 social acts: how the archetype takes each Persuade approach (-2..+2: Admire Joke Coerce Boast),
        // how open it is to bribes (Greed 0..1) and how hard it is to frighten (Courage 0..1).
        public float[] Persuade = new float[4];
        public float Greed = 0.4f, Courage = 0.5f;
        public float Envy = 0.4f;   // v0.38.0: how much a fellow guild member resents being outranked (0..1)
    }

    public class NpcArch
    {
        public Arch Primary, Secondary;
        public float Intensity = 1f;     // 0.5 mild, 1 normal, 1.5 strong
        public int Unique;               // FACTION.TXT individual id, 0 = seeded pick
        public string Why;

        // Parameter blended 70/30 and pulled from the average NPC toward the archetype by intensity.
        float Blend(Func<ArchParams, float> f, float def, float min, float max)
        {
            float a = f(Archetypes.Get(Primary)), b = f(Archetypes.Get(Secondary));
            float v = def + Intensity * (0.7f * a + 0.3f * b - def);
            return Mathf.Clamp(v, min, max);
        }
        public float StareTolerance { get { return Blend(p => p.StareTolerance, 0.5f, 0f, 1f); } }
        public float Notice { get { return Blend(p => p.Notice, 0.5f, 0f, 1f); } }
        public float Anger { get { return Blend(p => p.Anger, 0.3f, 0f, 1f); } }
        public float Hit { get { return Blend(p => p.Hit, 0.15f, 0f, 1f); } }
        public float Forgive { get { return Blend(p => p.Forgive, 1f, 0.3f, 3f); } }
        public float Patience { get { return Blend(p => p.Patience, 1f, 0.3f, 2f); } }
        public float Warmth { get { return Blend(p => p.Warmth, 0f, -3f, 3f); } }
        public float Ceiling { get { return Blend(p => p.Ceiling, 25f, 20f, 30f); } }
        public float Value(int i) { return Blend(p => p.Values[i], 0f, -3f, 3f); }
        public float PersuadePref(int i) { return Blend(p => p.Persuade[i], 0f, -3f, 3f); }
        public float Greed { get { return Blend(p => p.Greed, 0.4f, 0f, 1f); } }
        public float Courage { get { return Blend(p => p.Courage, 0.5f, 0f, 1f); } }
        public float Envy { get { return Blend(p => p.Envy, 0.4f, 0f, 1f); } }
        public bool Fears(string trigger)
        {
            return Archetypes.Get(Primary).Fears.Contains(trigger) || (Intensity >= 1f && Archetypes.Get(Secondary).Fears.Contains(trigger));
        }
        public override string ToString()
        {
            return Primary + "/" + Secondary + " " + (Intensity < 0.75f ? "mild" : Intensity > 1.25f ? "strong" : "normal") + (Unique != 0 ? " (lore, " + Unique + ")" : "");
        }
    }

    public static class Archetypes
    {
        public static bool Enabled = true;   // Immersive > Archetypes
        public const int Count = 12;
        public static readonly string[] ValueNames = { "INT", "STR", "PER", "Wealth", "Law", "Guild", "Fame", "Piety", "Race" };
        public static readonly string[] PersuadeNames = { "Admire", "Joke", "Coerce", "Boast" };

        static ArchParams[] parms;
        static readonly Dictionary<string, float[]> weights = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<int, NpcArch> uniques = new Dictionary<int, NpcArch>();
        static readonly Dictionary<string, NpcArch> cache = new Dictionary<string, NpcArch>();

        public static ArchParams Get(Arch a)
        {
            if (parms == null) parms = Defaults();
            return parms[(int)a];
        }

        static ArchParams[] Defaults()
        {
            var r = new ArchParams[Count];
            for (int i = 0; i < Count; i++) r[i] = new ArchParams();
            return r;
        }

        // ---------------- ArchetypeTable.txt ----------------
        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            parms = Defaults();
            weights.Clear();
            uniques.Clear();
            cache.Clear();
            string text = RefusalLines.ReadLines(mod, "ArchetypeTable.txt");
            if (string.IsNullOrEmpty(text)) { Debug.LogWarning("[ConversationMode] ArchetypeTable.txt not found: every NPC is average."); return; }
            string section = null;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw;
                int hash = l.IndexOf('#');
                if (hash >= 0) l = l.Substring(0, hash);
                l = l.Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith("[") && l.EndsWith("]")) { section = l.Substring(1, l.Length - 2).Trim(); continue; }
                int eq = l.IndexOf('=');
                if (section == null || eq < 0) continue;
                string k = l.Substring(0, eq).Trim(), v = l.Substring(eq + 1).Trim();
                try { Apply(section, k, v); }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] ArchetypeTable [" + section + "] " + k + ": " + e.Message); }
            }
            Debug.Log("[ConversationMode] Archetypes: " + weights.Count + " weight layer(s), " + uniques.Count + " lore NPC(s).");
        }

        static float F(string s) { return float.Parse(s.Trim(), CultureInfo.InvariantCulture); }

        static bool TryArch(string s, out Arch a)
        {
            try { a = (Arch)Enum.Parse(typeof(Arch), s.Trim(), true); return true; }
            catch { a = Arch.Everyman; return false; }
        }

        static List<string> List(string v)
        {
            var r = new List<string>();
            foreach (string p in v.Split(',')) { string t = p.Trim(); if (t.Length > 0) r.Add(t); }
            return r;
        }

        static void Apply(string section, string k, string v)
        {
            Arch a;
            if (section.StartsWith("Archetype:", StringComparison.OrdinalIgnoreCase) && TryArch(section.Substring(10), out a))
            {
                ArchParams p = parms[(int)a];
                switch (k.ToLowerInvariant())
                {
                    case "staretolerance": p.StareTolerance = F(v); break;
                    case "notice": p.Notice = F(v); break;
                    case "anger": p.Anger = F(v); break;
                    case "hit": p.Hit = F(v); break;
                    case "forgive": p.Forgive = F(v); break;
                    case "patience": p.Patience = F(v); break;
                    case "warmth": p.Warmth = F(v); break;
                    case "ceiling": p.Ceiling = F(v); break;
                    case "likes": p.Likes = List(v); break;
                    case "dislikes": p.Dislikes = List(v); break;
                    case "hidden": p.Hidden = List(v); break;
                    case "fears": p.Fears = List(v); break;
                    case "greed": p.Greed = F(v); break;
                    case "courage": p.Courage = F(v); break;
                    case "envy": p.Envy = F(v); break;
                    case "persuade":
                        foreach (string part in v.Split(','))
                        {
                            string[] kv = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            if (kv.Length != 2) continue;
                            int i = Array.FindIndex(PersuadeNames, n => n.Equals(kv[0], StringComparison.OrdinalIgnoreCase));
                            if (i >= 0) p.Persuade[i] = F(kv[1]);
                        }
                        break;
                    case "values":
                        foreach (string part in v.Split(','))
                        {
                            string[] kv = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            if (kv.Length != 2) continue;
                            int i = Array.FindIndex(ValueNames, n => n.Equals(kv[0], StringComparison.OrdinalIgnoreCase));
                            if (i >= 0) p.Values[i] = F(kv[1]);
                        }
                        break;
                }
                return;
            }
            if (section.StartsWith("Weights:", StringComparison.OrdinalIgnoreCase) && TryArch(k, out a))
            {
                string layer = section.Substring(8).Trim();
                float[] w;
                if (!weights.TryGetValue(layer, out w)) { w = new float[Count]; for (int i = 0; i < Count; i++) w[i] = 1f; weights[layer] = w; }
                w[(int)a] = F(v);
                return;
            }
            if (section.StartsWith("Unique:", StringComparison.OrdinalIgnoreCase))
            {
                int id = int.Parse(section.Substring(7).Trim(), CultureInfo.InvariantCulture);
                NpcArch u;
                if (!uniques.TryGetValue(id, out u)) { u = new NpcArch { Unique = id, Primary = Arch.Ruler, Secondary = Arch.Sage, Intensity = 1f, Why = "lore" }; uniques[id] = u; }
                switch (k.ToLowerInvariant())
                {
                    case "primary": if (TryArch(v, out a)) u.Primary = a; break;
                    case "secondary": if (TryArch(v, out a)) u.Secondary = a; break;
                    case "intensity": u.Intensity = F(v); break;
                }
            }
        }

        // ---------------- The NPC's archetype ----------------
        public static NpcArch For(SocialContext c) { return c == null ? null : c.TestArch ?? For(c.Tm); }

        public static NpcArch For(TalkManager tm)
        {
            if (Web.Testing && Social.Current != null && Social.Current.TestArch != null) return Social.Current.TestArch;   // v0.46.0 self-test
            if (!Enabled || tm == null) return null;
            string key = Social.RecordKey(tm);
            if (key == null) return null;
            NpcArch a;
            if (cache.TryGetValue(key, out a)) return a;
            try { a = Pick(tm, key); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Archetype pick failed: " + e.Message); a = null; }
            if (a != null) cache[key] = a;
            return a;
        }

        // The race as the player sees it, as a line/weight key (NPCFR name bank first: bank 8 = Orc).
        public static string RaceKey(TalkManager tm)
        {
            if (Web.Testing && Social.Current != null)   // v0.46.0 self-test (v0.46.7: also for its no-archetype NPCs)
                return (Social.Current.RaceShown ?? "").Replace(" ", "");
            try
            {
                string r = null;
                if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                    r = CreatureRace.RaceOf(tm.StaticNPC) ?? tm.StaticNPC.Data.race.ToString();   // v0.78.1 creature tag first
                else if (tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null)
                    r = tm.MobileNPC.Race.ToString();
                return r != null ? r.Replace(" ", "") : null;
            }
            catch { return null; }
        }

        // v0.76.0 (witness reactions): the archetype of a static NPC from its record key, without a conversation.
        public static NpcArch For(StaticNPC sn, string key)
        {
            if (!Enabled || sn == null || key == null) return null;
            NpcArch a;
            if (cache.TryGetValue(key, out a)) return a;
            try { a = Pick(sn, null, key); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Archetype pick failed: " + e.Message); a = null; }
            if (a != null) cache[key] = a;
            return a;
        }

        static string StaticRaceKey(StaticNPC sn)
        {
            try { string r = CreatureRace.RaceOf(sn) ?? sn.Data.race.ToString(); return r != null ? r.Replace(" ", "") : null; }   // v0.78.1
            catch { return null; }
        }

        static NpcArch Pick(TalkManager tm, string key) { return Pick(tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static ? tm.StaticNPC : null, tm, key); }

        // v0.76.0: also for a static NPC nobody is talking to (witness reactions); tm may be null.
        static NpcArch Pick(StaticNPC sn, TalkManager tm, string key)
        {
            var layers = new List<string>();
            int sg = -1;
            if (sn != null)
            {
                int id = sn.Data.factionID;
                var chain = new List<FactionFile.FactionData>();
                for (int guard = 0; id != 0 && guard < 32; guard++)
                {
                    FactionFile.FactionData d;
                    if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) break;
                    chain.Add(d);
                    id = d.parent;
                }
                // Unique lore NPCs: their own (individual) faction decides, nearest first.
                foreach (var d in chain)
                {
                    NpcArch u;
                    if (uniques.TryGetValue(d.id, out u)) return u;
                }
                foreach (var d in chain)
                {
                    if (sg < 0) sg = d.sgroup;
                    string gg = Enum.IsDefined(typeof(FactionFile.GuildGroups), Social.GGroup(d)) ? Enum.GetName(typeof(FactionFile.GuildGroups), Social.GGroup(d)) : null;
                    if (Social.GGroup(d) == (int)FactionFile.GuildGroups.GeneralPopulace && d.sgroup == (int)FactionFile.SocialGroups.Underworld) gg = "ThievesGuild";
                    if (gg != null && gg != "GeneralPopulace" && gg != "None") AddOnce(layers, "Guild:" + gg);
                    if (Array.IndexOf(Retaliation.DivineIds, d.id) >= 0) AddOnce(layers, "Deity:" + ((Temple.Divines)d.id));
                    AddOnce(layers, "Faction:" + d.id);
                }
            }
            if (sg >= 0 && Enum.IsDefined(typeof(FactionFile.SocialGroups), sg)) layers.Insert(0, "Social:" + Enum.GetName(typeof(FactionFile.SocialGroups), sg));
            string race = sn != null && !Web.Testing ? StaticRaceKey(sn) : RaceKey(tm);
            if (race != null) layers.Add("Race:" + race);
            // v0.65.0 age tag: [Weights:Age:<stage>] (older lean Sage/Ruler/Caregiver, younger Innocent/Explorer/Jester)
            try
            {
                if (sn != null && ConversationModeMain.Instance != null)
                {
                    string ag = NpcAge.StageFromTags(ConversationModeMain.Instance.NpcTagsFor(sn));
                    if (ag != "Adult") layers.Add("Age:" + ag);
                }
            }
            catch { }

            float[] w = new float[Count];
            for (int i = 0; i < Count; i++) w[i] = 1f;
            var used = new List<string>();
            foreach (string l in layers)
            {
                float[] lw;
                if (!weights.TryGetValue(l, out lw)) continue;
                used.Add(l);
                for (int i = 0; i < Count; i++) w[i] *= lw[i];
            }
            for (int i = 0; i < Count; i++) w[i] = Mathf.Clamp(w[i], 0.25f, 4f);
            Bound(w, 0.02f, 0.40f);

            ulong s = Hash(key) ^ 0xA5C3E1F7D2B49687UL;
            Arch primary = Draw(w, ref s, -1);
            float[] w2 = (float[])w.Clone();
            w2[(int)primary] = 0f;
            Arch secondary = Draw(w2, ref s, -1);
            double r = Next(ref s);
            float intensity = r < 0.6 ? 0.5f : r < 0.9 ? 1f : 1.5f;
            return new NpcArch { Primary = primary, Secondary = secondary, Intensity = intensity, Why = used.Count > 0 ? string.Join(", ", used.ToArray()) : "no weights" };
        }

        // ---------------- Self-test (v0.77.10, DEV-RULES item 8) ----------------
        // The user's archetype rules (2026-12-17): weighted by background but never 100% (every share 2%..40% after any
        // layer), strength 60% mild / 30% normal / 10% strong, primary != secondary, the same NPC key always gets the
        // same archetype, unearned ceiling 20..30. Uses the real draw (Bound, Draw, Next) on test keys; nothing is cached.
        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                for (int i = 0; i < Count; i++)
                {
                    ArchParams p = Get((Arch)i);
                    if (p == null) { bad.Add("no params for " + (Arch)i); continue; }
                    if (p.Ceiling < 20f || p.Ceiling > 30f) bad.Add((Arch)i + " ceiling " + p.Ceiling);
                }
                var layersToTry = new List<float[]>(weights.Values);
                float[] extreme = new float[Count];
                for (int i = 0; i < Count; i++) extreme[i] = i == 0 ? 100f : 0.001f;
                layersToTry.Add(extreme);
                foreach (float[] lw in layersToTry)
                {
                    float[] w = new float[Count];
                    for (int i = 0; i < Count; i++) w[i] = Mathf.Clamp(lw[i], 0.25f, 4f);
                    Bound(w, 0.02f, 0.40f);
                    float sum = 0f, max = 0f, min = 1f;
                    foreach (float x in w) { sum += x; max = Mathf.Max(max, x); min = Mathf.Min(min, x); }
                    if (max > 0.4001f || min < 0.0199f || Mathf.Abs(sum - 1f) > 0.01f) { bad.Add(string.Format("weights not bounded (max {0:0.###}, min {1:0.###}, sum {2:0.##})", max, min, sum)); break; }
                }
                float[] flat = new float[Count];
                for (int i = 0; i < Count; i++) flat[i] = 1f;
                Bound(flat, 0.02f, 0.40f);
                int[] picks = new int[Count];
                int mild = 0, normal = 0, strong = 0, same = 0;
                const int N = 3000;
                for (int k = 0; k < N; k++)
                {
                    ulong s = Hash("S|selftest|" + k) ^ 0xA5C3E1F7D2B49687UL, s2 = s;
                    Arch a = Draw(flat, ref s, -1);
                    if (Draw(flat, ref s2, -1) != a) bad.Add("draw is not repeatable");
                    float[] w2 = (float[])flat.Clone(); w2[(int)a] = 0f;
                    if (Draw(w2, ref s, -1) == a) same++;
                    double r = Next(ref s);
                    if (r < 0.6) mild++; else if (r < 0.9) normal++; else strong++;
                    picks[(int)a]++;
                    if (bad.Count > 5) break;
                }
                if (same > 0) bad.Add("secondary equals primary " + same + "x");
                for (int i = 0; i < Count; i++)
                    if (picks[i] < N * 0.04f || picks[i] > N * 0.13f) bad.Add((Arch)i + " drawn " + picks[i] + "/" + N + " with flat weights");
                if (mild < N * 0.55f || mild > N * 0.65f) bad.Add("mild " + mild + "/" + N);
                if (normal < N * 0.25f || normal > N * 0.35f) bad.Add("normal " + normal + "/" + N);
                if (strong < N * 0.07f || strong > N * 0.13f) bad.Add("strong " + strong + "/" + N);
            }
            catch (Exception e) { bad.Add("error " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }

        static void AddOnce(List<string> l, string s) { if (!l.Contains(s)) l.Add(s); }

        // Normalise, then hold every share between floor and cap (iteratively: fixing one moves the others).
        static void Bound(float[] w, float floor, float cap)
        {
            bool[] fixedAt = new bool[w.Length];
            for (int it = 0; it < 12; it++)
            {
                float fixedSum = 0f, freeSum = 0f;
                for (int i = 0; i < w.Length; i++) { if (fixedAt[i]) fixedSum += w[i]; else freeSum += w[i]; }
                float scale = freeSum > 0f ? (1f - fixedSum) / freeSum : 0f;
                bool changed = false;
                for (int i = 0; i < w.Length; i++)
                {
                    if (fixedAt[i]) continue;
                    w[i] *= scale;
                    if (w[i] < floor) { w[i] = floor; fixedAt[i] = true; changed = true; }
                    else if (w[i] > cap) { w[i] = cap; fixedAt[i] = true; changed = true; }
                }
                if (!changed) break;
            }
        }

        static Arch Draw(float[] w, ref ulong s, int skip)
        {
            float total = 0f;
            foreach (float x in w) total += x;
            double r = Next(ref s) * total;
            for (int i = 0; i < w.Length; i++)
            {
                if (r < w[i]) return (Arch)i;
                r -= w[i];
            }
            return (Arch)(w.Length - 1);
        }

        static ulong Hash(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (char ch in s) { h ^= ch; h *= 1099511628211UL; }
            return h;
        }

        static double Next(ref ulong s)   // SplitMix64: its own stream, never the game's Random
        {
            s += 0x9E3779B97F4A7C15UL;
            ulong z = s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / 9007199254740992.0);
        }

        // ---------------- Line variants ----------------
        // Keys tried for this NPC, most specific first: Arch:<A>:Race:<R>, Arch:<A> (primary), then the secondary's.
        public static List<string> LineKeys(TalkManager tm)
        {
            var v = new List<string>();
            NpcArch a = For(tm);
            if (a == null) return v;
            string race = RaceKey(tm);
            if (race != null) v.Add("Arch:" + a.Primary + ":Race:" + race);
            v.Add("Arch:" + a.Primary);
            return v;
        }

        public static string UniqueKey(TalkManager tm)
        {
            NpcArch a = For(tm);
            return a != null && a.Unique != 0 ? "Unique:" + a.Unique : null;
        }
    }
}
