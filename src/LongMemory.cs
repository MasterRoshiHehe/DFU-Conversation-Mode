// Conversation Mode - long-term NPC memory (v0.74.0, foundation system 7; user GO 2026-12-20 04:03, spec
// research/foundations/01b-long-term-memory.md; record packing NOT approved and not done).
//
// BOND: an NPC is "bonded" once it has met the player 5+ times, its opinion went beyond +-30, or a severity 2-3 act happened
// with it (Web [First:Bond]). The bond is latched on SocialNpcRecord.Bond: a bonded record is never pruned, never treated as
// a stranger again (Web [First:Recognition] rows), and its opinion decays at half rate ([Sum:DecaySteps] Bonded rows).
//
// KEY MEMORIES (SocialNpcRecord.Mem): up to [Sum:MemoryMaxPerNpc] (16) packed numbers per bonded NPC. A memory is an act kind
// (the event stream's word, stable id from [Sum:MemoryKindId]), its weight ([Sum:MemoryWeight]; 0 = not a key memory), the day
// it last happened, severity, spoken tone, how many times (duplicates merge, count 1..31) and when it was last mentioned.
// No names, no text. Children: only kinds in [List:MemoryChildKinds]. When full, the weakest goes (or the new one, if weakest).
// New acts become memories at once (user 04:02); acts of NPCs that only bond later are distilled from the event stream on
// the first read of a new day / after loading (Events.Prune -> Distil). Mobile (street) NPCs have no memory.
//
// GRUDGES (user 04:08): a bonded NPC's bad opinion decays (half rate) but stops at [Sum:GrudgeFloor] while grudge memories
// exist; the player's effort (good memories + opinion won back, [Sum:GrudgeForgive]) lifts the floor to 0 (forgiven, >= 1),
// after which the grudge is mentioned less and less ([Sum:MemoryMentionChance], never below 1%).
//
// LINES (MemoryLines.txt, through ContextualResponses.FindKeys): A greeting follow-up [Memory:Greet:<Kind>(:<Era>)(:<Mood>)],
// B the same act again [Memory:Again:<Kind>(:<Mood>)], C deciding [Memory:Decide:<Kind>:<Yes|No>(:<Mood>)] /
// [Memory:Decide:<Good|Grudge>:<Yes|No>(:<Mood>)]; absence greetings [Recognize:Away:<Tier>(:<Mood>)] (Recognition.cs).
// One mention per talk; a memory is not re-mentioned for [Sum:MemoryMentionCooldownDays]; a fresh severe act overrides both.
// Hidden values (weights, rolls, forgiveness) never reach the UI; their log lines only behind the tester log.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class LongMemory
    {
        public static bool Enabled = true;   // Immersive > LongMemory
        static bool On { get { return Enabled && Social.Enabled; } }
        public const int FlagRemembered = 2;   // EventRec.F: already a key memory (or never one: child, not key)
        public const int FlagV74 = 8;          // EventRec.F: recorded by 0.74+ (child status known)

        // ---------------- Packing (one long per memory, 50 bits) ----------------
        public struct Mem
        {
            public int Day;      // in-game day it last happened (20 bits)
            public int Mention;  // days after Day it was last mentioned (0..254), 255 = not since it last happened
            public int Kind;     // [Sum:MemoryKindId] (6 bits)
            public int Count;    // 1..31
            public int Weight;   // 0..127
            public int Sev;      // 1..3
            public int Tone;     // 0..2, 3 = none
        }

        public static long Pack(Mem m)
        {
            long v = (long)(m.Day & 0xFFFFF);
            v |= (long)(m.Mention & 0xFF) << 20;
            v |= (long)(m.Kind & 0x3F) << 28;
            v |= (long)(Mathf.Clamp(m.Count, 1, 31) & 0x1F) << 34;
            v |= (long)(Mathf.Clamp(m.Weight, 0, 127) & 0x7F) << 39;
            v |= (long)(Mathf.Clamp(m.Sev, 1, 3) & 0x3) << 46;
            v |= (long)(m.Tone & 0x3) << 48;
            return v;
        }

        public static Mem Unpack(long v)
        {
            return new Mem
            {
                Day = (int)(v & 0xFFFFF), Mention = (int)((v >> 20) & 0xFF), Kind = (int)((v >> 28) & 0x3F),
                Count = (int)((v >> 34) & 0x1F), Weight = (int)((v >> 39) & 0x7F), Sev = (int)((v >> 46) & 0x3), Tone = (int)((v >> 48) & 0x3),
            };
        }

        // ---------------- Per-talk state (memory only, cleared by GameMemory and at every talk start) ----------------
        internal static int mentionsThisTalk;
        internal static string talkKey;
        static Dictionary<string, int> kindIds; static Dictionary<int, string> idWords;   // cached from [Sum:MemoryKindId] per Web load
        static Dictionary<string, int> valence;
        static int kindsFor = -1;

        internal static void Reset() { mentionsThisTalk = 0; talkKey = null; pendingDecide = null; }

        // The per-talk count resets at talk end (Social.TalkEnd) and when another NPC is talked to.
        static void TalkCheck(SocialContext c)
        {
            string k = c != null && c.Npc != null ? c.Npc.Key : null;
            if (k != talkKey) { talkKey = k; mentionsThisTalk = 0; }
        }

        static bool Log { get { return ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn; } }

        // ---------------- Kinds ----------------
        static readonly string[] AllKinds = { "StruckNpc", "StruckByNpc", "Ejected", "Fined", "BribePaid", "DemandRefused", "CaughtPeeking",
            "Threatened", "Donated", "PersonalSpace", "GiftGiven", "Helped", "Apologised", "BribeRefused",
            "SawViolence", "SawKindness",
            "SawPeekPaid", "PeekShown", "PeekPaid",
            "Touched", "TouchedWelcome",   // v0.99.22: ids 20-21 were in Web.txt since 0.99.5 but missing here, so touch memories were never kept
            "Charmed", "FlirtFailed" };   // v0.99.22 double down (ids 22-23)   // v0.84.0 peek request (ids 17-19, valence 0: never mentioned)   // v0.76.0 system 8: a bonded witness's memories

        static void Kinds()
        {
            if (kindIds != null && kindsFor == Web.LoadCount) return;
            kindIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            idWords = new Dictionary<int, string>();
            valence = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string k in AllKinds)
            {
                int id = Mathf.RoundToInt(Web.Sum("MemoryKindId", null, 0f, Web.NoBuiltIn, null, null, -1, k));
                if (id < 1 || id > 63 || idWords.ContainsKey(id)) continue;
                kindIds[k] = id; idWords[id] = k;
                float va = Web.Sum("MemoryValence", null, 0f, Web.NoBuiltIn, null, null, -1, k);
                valence[k] = va > 0.01f ? 1 : va < -0.01f ? -1 : 0;
            }
            kindsFor = Web.LoadCount;
        }

        public static int KindId(string kind) { Kinds(); int id; return kind != null && kindIds.TryGetValue(kind, out id) ? id : 0; }
        public static string KindWord(int id) { Kinds(); string w; return idWords.TryGetValue(id, out w) ? w : null; }

        // +1 good memory, -1 grudge, 0 neither ([Sum:MemoryValence]).
        public static int Valence(string kind)
        {
            Kinds(); int v;
            return kind != null && valence.TryGetValue(kind, out v) ? v : 0;
        }

        static bool ChildOk(string kind)
        {
            List<string> ok = Web.ListOnly("MemoryChildKinds", null);
            return ok != null && ok.Exists(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));
        }

        static bool Mobile(SocialNpcRecord r) { return r == null || r.Key == null || r.Key.StartsWith("M|"); }

        // ---------------- Bond ----------------
        // [First:Bond] with vars TimesMet, Opinion, Severity. Latched: once bonded, always bonded.
        public static string BondReason(int timesMet, int opinion, int severity)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "TimesMet", timesMet }, { "Opinion", opinion }, { "Severity", severity } };
            return Web.First("Bond", null, null, -1, null, v) ?? "None";
        }

        public static bool CheckBond(SocialNpcRecord r, int severity)
        {
            if (!On || Mobile(r)) return false;
            if (r.Bond > 0) return true;
            string why = BondReason(r.TimesMet, r.Opinion, severity);
            if (string.IsNullOrEmpty(why) || why == "None") return false;
            r.Bond = 1;
            if (Log) Debug.Log("[ConversationMode] Memory: " + Events.Id(r.Key) + " bonded (" + why + ").");
            return true;
        }

        public static bool Bonded(SocialNpcRecord r) { return r != null && r.Bond > 0 && !Mobile(r); }

        // ---------------- Adding ----------------
        // An act the event stream just stored (Events.Record). Returns true when it is (now) a key memory.
        public static bool OnEvent(SocialContext c, EventRec ev)
        {
            if (!On || c == null || c.Npc == null || ev == null) return false;
            ev.F |= FlagV74;
            bool child = Web.IsChild(c);
            if (child && !ChildOk(ev.K)) { ev.F |= FlagRemembered; return false; }   // children: gentle kinds only, never later
            if (!CheckBond(c.Npc, ev.S)) return false;   // distilled later if the NPC bonds while the event still lives
            ev.F |= FlagRemembered;
            return Add(c.Npc, c, ev.K, ev.S, ev.Tn, ev.D);
        }

        internal static bool Add(SocialNpcRecord r, SocialContext c, string kind, int sev, int tone, int day)
        {
            int id = KindId(kind);
            if (id == 0) return false;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", sev } };
            int w = Mathf.Clamp(Mathf.RoundToInt(Web.Sum("MemoryWeight", c, 0f, Web.NoBuiltIn, v, null, tone, kind)), 0, 127);
            if (w <= 0) return false;
            if (r.Mem == null) r.Mem = new List<long>();
            for (int i = 0; i < r.Mem.Count; i++)
            {
                Mem m = Unpack(r.Mem[i]);
                if (m.Kind != id) continue;
                m.Count = Mathf.Min(31, m.Count + 1);
                m.Weight = Mathf.Max(m.Weight, w);
                m.Sev = Mathf.Max(m.Sev, sev);
                if (day >= m.Day) { m.Day = day; m.Tone = tone < 0 || tone > 2 ? 3 : tone; }
                m.Mention = 255;   // happened again: may be mentioned at once
                r.Mem[i] = Pack(m);
                if (Log) Debug.Log(string.Format("[ConversationMode] Memory: {0} {1} merged (x{2}, weight {3}).", Events.Id(r.Key), kind, m.Count, m.Weight));
                return true;
            }
            var nm = new Mem { Day = day, Mention = 255, Kind = id, Count = 1, Weight = w, Sev = sev, Tone = tone < 0 || tone > 2 ? 3 : tone };
            int cap = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("MemoryMaxPerNpc", c, 0f, Web.NoBuiltIn)));
            if (r.Mem.Count >= cap)
            {
                int weak = -1; Mem wm = default(Mem);
                for (int i = 0; i < r.Mem.Count; i++)
                {
                    Mem m = Unpack(r.Mem[i]);
                    if (weak < 0 || m.Weight < wm.Weight || (m.Weight == wm.Weight && m.Day < wm.Day)) { weak = i; wm = m; }
                }
                if (weak < 0 || wm.Weight > nm.Weight || (wm.Weight == nm.Weight && wm.Day > nm.Day)) return false;   // the new one is the weakest
                r.Mem.RemoveAt(weak);
                while (r.Mem.Count >= cap) r.Mem.RemoveAt(0);
            }
            r.Mem.Add(Pack(nm));
            if (Log) Debug.Log(string.Format("[ConversationMode] Memory: {0} {1} remembered (weight {2}, {3} kept).", Events.Id(r.Key), kind, w, r.Mem.Count));
            return true;
        }

        // ---------------- Distil (load / new day: Events.Prune) ----------------
        // Events of bonded NPCs that are not memories yet (the NPC bonded after the act) become memories before they fade.
        public static void Distil(List<EventRec> list, int today)
        {
            if (!On || list == null || list.Count == 0) return;
            try
            {
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                bool any = false;
                foreach (EventRec e in list) if ((e.F & FlagRemembered) == 0) { any = true; break; }
                if (!any) return;
                var byId = new Dictionary<string, SocialNpcRecord>();
                foreach (SocialNpcRecord r in Social.AllRecords())
                    if (Bonded(r)) { string id = Events.Id(r.Key); if (id != null) byId[id] = r; }
                int n = 0;
                foreach (EventRec e in list)
                {
                    if ((e.F & FlagRemembered) != 0) continue;
                    SocialNpcRecord r;
                    if (!byId.TryGetValue(e.N ?? "", out r)) continue;
                    e.F |= FlagRemembered;
                    if ((e.F & FlagV74) == 0 && !ChildOk(e.K)) continue;   // pre-0.74 act: child status unknown, gentle kinds only
                    if (Add(r, null, e.K, e.S, e.Tn, e.D)) n++;
                }
                if (Log) Debug.Log(string.Format("[ConversationMode] Memory: distilled {0} act(s) for {1} bonded NPC(s) in {2:0.0} ms.", n, byId.Count, t0.Elapsed.TotalMilliseconds));
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Memory: distil failed: " + ex.Message); }
        }

        // ---------------- Strength, forgiveness, floor ----------------
        static float Strength(Mem m)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Weight", m.Weight }, { "Count", m.Count } };
            return Web.Sum("MemoryStrength", null, 0f, Web.NoBuiltIn, v);
        }

        // Sum of the strengths of the good (sign 1) or grudge (sign -1) memories.
        public static float Sum(SocialNpcRecord r, int sign)
        {
            if (!On || r == null || r.Mem == null || r.Mem.Count == 0) return 0f;
            float s = 0f;
            foreach (long p in r.Mem)
            {
                Mem m = Unpack(p);
                string k = KindWord(m.Kind);
                if (k != null && Valence(k) == sign) s += Strength(m);
            }
            return s;
        }

        // v0.92.0 (Lower pose): the strength of this NPC's memories of one kind (0 = none, or faded away).
        public static float KindStrength(SocialNpcRecord r, string kind)
        {
            if (!On || r == null || r.Mem == null || r.Mem.Count == 0) return 0f;
            int id = KindId(kind);
            if (id == 0) return 0f;
            float s = 0f;
            foreach (long p in r.Mem) { Mem m = Unpack(p); if (m.Kind == id) s += Strength(m); }
            return s;
        }

        // v0.99.22 double down: a won bold compliment forgives the act (its memories of that kind are dropped). true = any dropped.
        public static bool Forget(SocialNpcRecord r, string kind)
        {
            if (r == null || r.Mem == null || r.Mem.Count == 0) return false;
            int id = KindId(kind);
            if (id == 0) return false;
            int n = r.Mem.RemoveAll(p => Unpack(p).Kind == id);
            if (n > 0 && Log) Debug.Log(string.Format("[ConversationMode] Memory: {0} {1} forgiven ({2} dropped).", Events.Id(r.Key), kind, n));
            return n > 0;
        }

        // [Sum:GrudgeForgive]: >= 1 = forgiven.
        public static float Forgive(SocialNpcRecord r)
        {
            if (r == null) return 0f;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "MemGood", Sum(r, 1) }, { "MemGrudge", Sum(r, -1) }, { "Opinion", r.Opinion } };
            return Web.Sum("GrudgeForgive", null, 0f, Web.NoBuiltIn, v);
        }

        // [Sum:GrudgeFloor] (<= 0): the highest a bonded NPC's bad opinion decays to while it holds a grudge. 0 = no floor.
        public static int GrudgeFloor(SocialNpcRecord r)
        {
            if (!On || !Bonded(r)) return 0;
            float grudge = Sum(r, -1);
            if (grudge <= 0f) return 0;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "MemGrudge", grudge }, { "GrudgeForgive", Forgive(r) } };
            return Mathf.Min(0, Mathf.RoundToInt(Web.Sum("GrudgeFloor", null, 0f, Web.NoBuiltIn, v)));
        }

        // ---------------- Mentions ----------------
        class Cand { public int Index; public Mem M; public string Kind; public int Val; public float Score; }

        static string MoodWord(int mood) { return Face.LineMood(mood); }   // v0.90.2

        public static string Era(int days)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Days", days } };
            return Web.First("MemoryEra", null, null, -1, null, v) ?? "Recent";
        }

        // The candidates for a moment, best first. sign 0 = any, 1 = good only, -1 = grudges only; kind = only that kind.
        static List<Cand> Candidates(SocialContext c, int sign, string onlyKind, bool ignoreLimits, bool idle = false)
        {
            var o = new List<Cand>();
            SocialNpcRecord r = c != null ? c.Npc : null;
            if (!On || !Bonded(r) || r.Mem == null || r.Mem.Count == 0) return o;
            int today = Social.Today();
            bool child = Web.IsChild(c);
            int fresh = Mathf.RoundToInt(Web.Sum("MemoryFreshDays", c, 0f, Web.NoBuiltIn));
            int cool = Mathf.RoundToInt(Web.Sum("MemoryMentionCooldownDays", c, 0f, Web.NoBuiltIn));
            float forgive = Forgive(r);
            // a fresh severe grudge (with low opinion) pushes good memories aside ([Sum:MemoryPick] FreshGrudge rows)
            bool freshGrudge = false;
            var all = new List<Cand>();
            for (int i = 0; i < r.Mem.Count; i++)
            {
                Mem m = Unpack(r.Mem[i]);
                string k = KindWord(m.Kind);
                if (k == null) continue;
                var cd = new Cand { Index = i, M = m, Kind = k, Val = Valence(k) };
                if (cd.Val < 0 && m.Sev >= 2 && today - m.Day <= fresh) freshGrudge = true;
                all.Add(cd);
            }
            foreach (Cand cd in all)
            {
                if (onlyKind != null && !string.Equals(cd.Kind, onlyKind, StringComparison.OrdinalIgnoreCase)) continue;
                if (sign != 0 && cd.Val != sign) continue;
                if (cd.Val == 0) continue;
                if (child && !ChildOk(cd.Kind)) continue;
                bool freshSevere = cd.M.Sev >= 2 && today - cd.M.Day <= fresh;
                if (!ignoreLimits && !freshSevere)
                {
                    if (mentionsThisTalk >= 1) continue;   // one mention per talk
                    if (cd.M.Mention != 255 && today - (cd.M.Day + cd.M.Mention) < cool) continue;   // per memory, never per NPC
                }
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Weight", cd.M.Weight }, { "Count", cd.M.Count }, { "Days", today - cd.M.Day }, { "Severity", cd.M.Sev },
                    { "Good", cd.Val > 0 ? 1 : 0 }, { "Grudge", cd.Val < 0 ? 1 : 0 }, { "Fresh", today - cd.M.Day <= fresh ? 1 : 0 },
                    { "FreshGrudge", freshGrudge ? 1 : 0 }, { "GrudgeForgive", forgive }, { "Idle", idle ? 1 : 0 },
                };
                cd.Score = Web.Sum("MemoryPick", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone(), cd.Kind);
                if (cd.Score > 0f) o.Add(cd);
            }
            o.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : b.M.Day.CompareTo(a.M.Day));
            return o;
        }

        // [Sum:MemoryMentionChance] for the chosen memory at a moment (Choice = Greet|Again|Decide).
        static bool Voiced(SocialContext c, Cand cd, string moment)
        {
            int today = Social.Today();
            int fresh = Mathf.RoundToInt(Web.Sum("MemoryFreshDays", c, 0f, Web.NoBuiltIn));
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Good", cd.Val > 0 ? 1 : 0 }, { "Grudge", cd.Val < 0 ? 1 : 0 }, { "Severity", cd.M.Sev }, { "Count", cd.M.Count },
                { "Fresh", today - cd.M.Day <= fresh ? 1 : 0 }, { "GrudgeForgive", Forgive(c.Npc) },
            };
            float chance = Web.Sum("MemoryMentionChance", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone(), moment);
            float roll = SocialActs.Roll(c, "memory" + moment);
            if (Log) Debug.Log(string.Format("[ConversationMode] Memory: {0} {1} at {2}: chance {3:0.00} roll {4:0.00} -> {5}.", Events.Id(c.Npc.Key), cd.Kind, moment, chance, roll, roll < chance ? "said" : "not said"));
            return roll < chance;
        }

        static void Mark(SocialContext c, Cand cd)
        {
            int today = Social.Today();
            Mem m = cd.M;
            m.Mention = Mathf.Clamp(today - m.Day, 0, 254);
            if (cd.Index >= 0 && cd.Index < c.Npc.Mem.Count) c.Npc.Mem[cd.Index] = Pack(m);
            mentionsThisTalk++;
        }

        static string Find(SocialContext c, List<string> keys)
        {
            return ContextualResponses.FindKeys(c, keys, null);
        }

        // A: one memory after the greeting (or null).
        public static string GreetLine(SocialContext c, int mood)
        {
            if (!On || c == null || c.Npc == null) return null;
            try
            {
                TalkCheck(c);
                List<Cand> cands = Candidates(c, 0, null, false);
                if (cands.Count == 0 || !Voiced(c, cands[0], "Greet")) return null;
                Cand cd = cands[0];
                string m = MoodWord(mood), era = Era(Social.Today() - cd.M.Day), b = "Memory:Greet:" + cd.Kind;
                var keys = new List<string>();
                if (cd.Val < 0 && Forgive(c.Npc) >= 1f) { keys.Add(b + ":Forgiven:" + m); keys.Add(b + ":Forgiven"); }
                keys.Add(b + ":" + era + ":" + m); keys.Add(b + ":" + era); keys.Add(b + ":" + m); keys.Add(b);
                string line = Find(c, keys);
                if (line == null) return null;
                Mark(c, cd);
                return line;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Memory: greet failed: " + e.Message); return null; }
        }

        // A from the greeting hook (ConversationServices.FlavourGreeting): the talk's context isn't built yet.
        public static string GreetLine(TalkManager tm, int mood)
        {
            if (!On || tm == null) return null;
            try
            {
                SocialNpcRecord r = Social.Record(tm, false);
                if (!Bonded(r) || r.Mem == null || r.Mem.Count == 0) return null;
                var c = new SocialContext { Tm = tm, Npc = r };
                Social.FillContext(c, tm);
                int m2; c.Disposition = ConversationModeMain.Disposition(out m2);
                return GreetLine(c, mood);
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Memory: greet failed: " + e.Message); return null; }
        }

        // D (v0.79.1, user go 2026-12-20 21:21): a light mention while the player is slow to answer (IdleTalk.Pick). Same
        // candidates, cooldown and children rules as A; never a second mention in the talk (a fresh severe act does not
        // override that here); [Sum:MemoryMentionChance] Choice:Idle keeps it light (rarer, no severity-3 memories).
        // Keys [Memory:Idle:<Kind>(:Forgiven)(:<Era>)(:<Mood>)] in MemoryIdleLines.txt, with the usual web-tag variants.
        public static string IdleLine(SocialContext c, int mood)
        {
            if (!On || c == null || c.Npc == null) return null;
            try
            {
                TalkCheck(c);
                if (mentionsThisTalk >= 1) return null;
                List<Cand> cands = Candidates(c, 0, null, false, true);
                if (cands.Count == 0 || !Voiced(c, cands[0], "Idle")) return null;
                Cand cd = cands[0];
                string m = MoodWord(mood), era = Era(Social.Today() - cd.M.Day), b = "Memory:Idle:" + cd.Kind;
                var keys = new List<string>();
                if (cd.Val < 0 && Forgive(c.Npc) >= 1f) { keys.Add(b + ":Forgiven:" + m); keys.Add(b + ":Forgiven"); }
                keys.Add(b + ":" + era + ":" + m); keys.Add(b + ":" + era); keys.Add(b + ":" + m); keys.Add(b);
                // generic fallback by valence (writer 21:22)
                string g = "Memory:Idle:" + (cd.Val > 0 ? "Good" : "Grudge");
                keys.Add(g + ":" + m); keys.Add(g);
                // children: only their own ":Children" sections, never an adult line as fallback
                if (Web.IsChild(c)) for (int i = 0; i < keys.Count; i++) keys[i] = keys[i] + ":Children";
                string line = Find(c, keys);
                if (line == null) return null;
                Mark(c, cd);
                return line;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Memory: idle failed: " + e.Message); return null; }
        }

        // B: the player does the same thing again. Call BEFORE the act is recorded (an existing memory of the kind).
        public static string AgainLine(SocialContext c, string kind, bool severe, int mood)
        {
            if (!On || c == null || c.Npc == null || string.IsNullOrEmpty(kind)) return null;
            try
            {
                TalkCheck(c);
                List<Cand> cands = Candidates(c, 0, kind, severe);   // a fresh severe act overrides cooldown and the per-talk limit
                if (cands.Count == 0 || !Voiced(c, cands[0], "Again")) return null;
                string m = MoodWord(mood);
                string line = Find(c, new List<string> { "Memory:Again:" + kind + ":" + m, "Memory:Again:" + kind });
                if (line == null) return null;
                Mark(c, cands[0]);
                return line;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Memory: again failed: " + e.Message); return null; }
        }

        static readonly Dictionary<string, string> DecideFallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Good:Yes", "After all you have done for me, how could I say no?" },
            { "Grudge:No", "Not after what you did." },
        };

        // C: a decision. yes = the NPC answers / accepts (good memories), no = refuses (grudges). Returns a lead-in or null.
        public static string DecideLine(SocialContext c, bool yes, int mood)
        {
            if (!On || c == null || c.Npc == null) return null;
            try
            {
                TalkCheck(c);
                List<Cand> cands = Candidates(c, yes ? 1 : -1, null, false);
                if (cands.Count == 0 || !Voiced(c, cands[0], "Decide")) return null;
                Cand cd = cands[0];
                string m = MoodWord(mood), yn = yes ? "Yes" : "No", gv = cd.Val > 0 ? "Good" : "Grudge";
                string line = Find(c, new List<string> {
                    "Memory:Decide:" + cd.Kind + ":" + yn + ":" + m, "Memory:Decide:" + cd.Kind + ":" + yn,
                    "Memory:Decide:" + gv + ":" + yn + ":" + m, "Memory:Decide:" + gv + ":" + yn });
                if (line == null) DecideFallback.TryGetValue(gv + ":" + yn, out line);
                if (line == null) return null;
                Mark(c, cd);
                return line;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Memory: decide failed: " + e.Message); return null; }
        }

        // C for Second chances: SocialActs.Try leaves the outcome here; the reply that follows in the same frame takes it.
        static SocialContext pendingDecide; static bool pendingYes; static int pendingFrame = -1;
        internal static void NoteDecision(SocialContext c, bool ok) { pendingDecide = c; pendingYes = ok; pendingFrame = Time.frameCount; }
        internal static string TakeDecision(string npcLine)
        {
            SocialContext c = pendingDecide;
            pendingDecide = null;
            if (c == null || pendingFrame != Time.frameCount || string.IsNullOrEmpty(npcLine)) return npcLine;
            int mood; ConversationModeMain.Disposition(out mood);
            string lead = DecideLine(c, pendingYes, mood);
            return string.IsNullOrEmpty(lead) ? npcLine : lead + " " + npcLine;
        }

        // ---------------- Absence (Recognition.cs) ----------------
        // [First:AbsenceTier] Week | Fortnight | Month | Year | None, bonded NPCs only.
        public static string AbsenceTier(SocialContext c, int awayDays)
        {
            if (!On || c == null || !Bonded(c.Npc)) return "None";
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "AwayDays", awayDays } };
            return Web.First("AbsenceTier", c, null, -1, null, v) ?? "None";
        }

        static readonly Dictionary<string, string> AwayFallback = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Week", "Hey, I was wondering where you went." },
            { "Fortnight", "I thought you had forgotten about me." },
            { "Month", "Long time no see!" },
            { "Year", "Wait, is that you? It's been so long!" },
        };

        public static string AwayLine(SocialContext c, string tier, int mood, int awayDays)
        {
            if (string.IsNullOrEmpty(tier) || tier == "None") return null;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "AwayDays", awayDays } };
            float chance = Web.Sum("AbsenceGreetChance", c, 0f, Web.NoBuiltIn, v, null, -1, tier);
            if (SocialActs.Roll(c, "absence") >= chance) return null;
            string m = MoodWord(mood);
            string line = Find(c, new List<string> { "Recognize:Away:" + tier + ":" + m, "Recognize:Away:" + tier });
            if (line == null) { string fb; if (AwayFallback.TryGetValue(tier, out fb)) line = RefusalLines.PlayerTokens(fb); }
            return line;
        }

        // ---------------- Save stats (timing log, tester log only) ----------------
        public static void Stats(out int bonded, out int memories)
        {
            bonded = 0; memories = 0;
            foreach (SocialNpcRecord r in Social.AllRecords())
                if (Bonded(r)) { bonded++; if (r.Mem != null) memories += r.Mem.Count; }
        }

        // Self-test of the mention rules on the live context with a scratch record (restored afterwards).
        public static string TestMentions(SocialContext c)
        {
            if (c == null) return "ok";
            SocialNpcRecord live = c.Npc; int savedTalk = mentionsThisTalk; string savedKey = talkKey;
            var sb = new System.Text.StringBuilder();
            try
            {
                int today = Social.Today();
                var r = new SocialNpcRecord { Key = "TEST|mention", Bond = 1, Opinion = 0, Met = true, TimesMet = 6, Mem = new List<long>() };
                c.Npc = r; talkKey = r.Key; mentionsThisTalk = 0;
                r.Mem.Add(Pack(new Mem { Day = today - 5, Mention = 255, Kind = KindId("Donated"), Count = 1, Weight = 45, Sev = 2, Tone = 0 }));
                r.Mem.Add(Pack(new Mem { Day = today - 30, Mention = 255, Kind = KindId("StruckNpc"), Count = 1, Weight = 40, Sev = 2, Tone = 2 }));
                bool child = Web.IsChild(c);
                List<Cand> a = Candidates(c, 0, null, false);
                sb.Append("cands ").Append(child || a.Count == 2 ? "ok" : "FAIL (" + a.Count + ")");
                Cand d = a.Find(x => x.Kind == "Donated");
                if (d != null) Mark(c, d);
                // v0.77.1 (CM Auto Test): ignoreLimits=true skips the cooldown itself, so the cooldown is checked with the
                // limits on and the one-per-talk limit lifted for that one call
                mentionsThisTalk = 0;
                sb.Append(" cooldown ").Append(child || Candidates(c, 1, null, false).Count == 0 ? "ok" : "FAIL");
                mentionsThisTalk = 1;
                sb.Append(" perTalk ").Append(child || Candidates(c, -1, null, false).Count == 0 ? "ok" : "FAIL");
                r.Mem.Add(Pack(new Mem { Day = today, Mention = 255, Kind = KindId("Ejected"), Count = 1, Weight = 40, Sev = 2, Tone = 2 }));
                List<Cand> f = Candidates(c, -1, null, false);
                sb.Append(" freshSevere ").Append(child || (f.Count == 1 && f[0].Kind == "Ejected") ? "ok" : "FAIL");
                // a fresh severe grudge with low opinion pushes good memories aside
                r.Mem[0] = Pack(new Mem { Day = today - 5, Mention = 255, Kind = KindId("Donated"), Count = 1, Weight = 45, Sev = 2, Tone = 0 });
                mentionsThisTalk = 0;
                sb.Append(" pushAside ").Append(child || Candidates(c, 1, null, false).Count == 0 ? "ok" : "FAIL");
                // children never get violent memories in lines
                if (child) sb.Append(" child ").Append(Candidates(c, -1, null, true).Count == 0 ? "ok" : "FAIL");
                // v0.79.1 moment D: idle mentions stay light (no severity-3 memory) and never make a second mention in a talk
                mentionsThisTalk = 0;
                r.Mem.Clear();
                r.Mem.Add(Pack(new Mem { Day = today - 40, Mention = 255, Kind = KindId("StruckNpc"), Count = 1, Weight = 60, Sev = 3, Tone = 2 }));
                sb.Append(" idleLight ").Append(child || (Candidates(c, 0, null, false, true).Count == 0 && Candidates(c, 0, null, false).Count == 1) ? "ok" : "FAIL");
                mentionsThisTalk = 1;
                sb.Append(" idlePerTalk ").Append(IdleLine(c, 0) == null ? "ok" : "FAIL");
            }
            catch (Exception e) { sb.Append(" FAIL error ").Append(e.Message); }
            finally { c.Npc = live; mentionsThisTalk = savedTalk; talkKey = savedKey; }
            string s = sb.ToString();
            return s.Contains("FAIL") ? s : "ok";
        }

        // ---------------- Self-test (WebSelfTest "LongMemory") ----------------
        public static string TestRun()
        {
            var sb = new System.Text.StringBuilder();
            int savedTalk = mentionsThisTalk; string savedKey = talkKey;
            try
            {
                int today = Social.Today();
                // pack round trip
                var pm = new Mem { Day = today, Mention = 3, Kind = 9, Count = 7, Weight = 101, Sev = 3, Tone = 2 };
                Mem back = Unpack(Pack(pm));
                sb.Append("pack ").Append(back.Day == pm.Day && back.Mention == 3 && back.Kind == 9 && back.Count == 7 && back.Weight == 101 && back.Sev == 3 && back.Tone == 2 ? "ok" : "FAIL");
                // bond rule
                bool b1 = BondReason(5, 0, 1) != "None", b2 = BondReason(1, 31, 1) != "None", b3 = BondReason(1, -31, 1) != "None",
                     b4 = BondReason(1, 0, 2) != "None", b5 = BondReason(4, 30, 1) == "None";
                sb.Append(" bond ").Append(b1 && b2 && b3 && b4 && b5 ? "ok" : "FAIL");
                // kinds: every live memory kind has an id and a valence
                sb.Append(" kinds ").Append(KindId("StruckNpc") > 0 && KindId("Donated") > 0 && Valence("StruckNpc") < 0 && Valence("Donated") > 0 ? "ok" : "FAIL");
                // add / merge / cap / weakest dropped
                var r = new SocialNpcRecord { Key = "TEST|memory", Bond = 1, Mem = new List<long>() };
                Add(r, null, "Donated", 1, 0, today - 40);
                Add(r, null, "Donated", 2, 1, today - 5);
                Mem dm = Unpack(r.Mem[0]);
                sb.Append(" merge ").Append(r.Mem.Count == 1 && dm.Count == 2 && dm.Day == today - 5 && dm.Sev == 2 && dm.Mention == 255 ? "ok" : "FAIL");
                int cap = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("MemoryMaxPerNpc", null, 0f, Web.NoBuiltIn)));
                var full = new SocialNpcRecord { Key = "TEST|full", Bond = 1, Mem = new List<long>() };
                for (int i = 0; i < cap; i++) full.Mem.Add(Pack(new Mem { Day = today - 100 + i, Mention = 255, Kind = 40 + (i % 20), Count = 1, Weight = 10 + i, Sev = 2, Tone = 3 }));
                bool added = Add(full, null, "StruckNpc", 2, 2, today);
                bool weakGone = true; foreach (long p in full.Mem) if (Unpack(p).Weight == 10) weakGone = false;
                sb.Append(" cap ").Append(added && full.Mem.Count == cap && weakGone ? "ok" : "FAIL");
                // a new memory weaker than all kept ones is not added
                var strong = new SocialNpcRecord { Key = "TEST|strong", Bond = 1, Mem = new List<long>() };
                for (int i = 0; i < cap; i++) strong.Mem.Add(Pack(new Mem { Day = today, Mention = 255, Kind = 40 + (i % 20), Count = 1, Weight = 127, Sev = 3, Tone = 3 }));
                sb.Append(" weakest ").Append(!Add(strong, null, "Donated", 1, 0, today) && strong.Mem.Count == cap ? "ok" : "FAIL");
                // non-key acts are not memories (a severity-1 fine)
                var nk = new SocialNpcRecord { Key = "TEST|nk", Bond = 1, Mem = new List<long>() };
                sb.Append(" notKey ").Append(!Add(nk, null, "Fined", 1, 1, today) ? "ok" : "FAIL");
                // children: violent kinds are never key memories
                sb.Append(" child ").Append(!ChildOk("StruckNpc") && !ChildOk("Ejected") && !ChildOk("Threatened") ? "ok" : "FAIL");
                // grudge floor: a punch memory sets a floor below 0; good deeds and regained opinion lift it to 0 (forgiven)
                var g = new SocialNpcRecord { Key = "TEST|grudge", Bond = 1, Opinion = -40, Mem = new List<long>() };
                Add(g, null, "StruckNpc", 2, 2, today - 10);
                int floor0 = GrudgeFloor(g);
                for (int i = 0; i < 4; i++) Add(g, null, "Donated", 3, 0, today - i);
                g.Opinion = 10;
                float fg = Forgive(g); int floor1 = GrudgeFloor(g);
                sb.Append(" grudge ").Append(floor0 < 0 && fg >= 1f && floor1 == 0 ? "ok" : "FAIL (floor " + floor0 + " -> " + floor1 + ", forgive " + fg.ToString("0.00") + ")");
                // half-rate decay for bonded NPCs (60 days away: 15 normal, about 8 bonded)
                var dv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Days", 60 }, { "Opinion", 20 }, { "Forgive", 1 }, { "Bonded", 0 } };
                int dn = Mathf.RoundToInt(Web.Sum("DecaySteps", null, 0f, Web.NoBuiltIn, dv));
                dv["Bonded"] = 1;
                int db = Mathf.RoundToInt(Web.Sum("DecaySteps", null, 0f, Web.NoBuiltIn, dv));
                sb.Append(" decay ").Append(dn == 15 && db >= 6 && db <= 8 ? "ok" : "FAIL (" + dn + "/" + db + ")");
                // era bands and absence tiers
                sb.Append(" era ").Append(Era(3) == "Recent" && Era(60) == "Earlier" && Era(400) == "Long" ? "ok" : "FAIL");
                var tc = new SocialContext { Npc = new SocialNpcRecord { Key = "TEST|away", Bond = 1, TimesMet = 6, Met = true } };
                sb.Append(" away ").Append(AbsenceTier(tc, 3) == "None" && AbsenceTier(tc, 8) == "Week" && AbsenceTier(tc, 20) == "Fortnight" && AbsenceTier(tc, 90) == "Month" && AbsenceTier(tc, 400) == "Year" ? "ok" : "FAIL");
                tc.Npc.Bond = 0;
                sb.Append(" awayUnbonded ").Append(AbsenceTier(tc, 400) == "None" ? "ok" : "FAIL");
            }
            catch (Exception e) { sb.Append(" FAIL error ").Append(e.Message); }
            finally { mentionsThisTalk = savedTalk; talkKey = savedKey; }
            string s = sb.ToString();
            return s.Contains("FAIL") ? s : "ok";
        }
    }
}
