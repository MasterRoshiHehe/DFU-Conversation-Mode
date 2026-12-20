// Conversation Mode - witness reactions (v0.76.0, foundation system 8; user GO 2026-12-20 04:50,
// spec research/foundations/08-witness-reactions.md with the user's answers of 04:49).
//
// Bystanders who saw the player do something react the next time the player talks to them: opinion, trust, a line,
// sometimes fear. Who saw it:
//   INSIDE a building: every static NPC of that building other than the target (DFU has no rooms). Nothing extra is saved:
//     the event record already holds the building key, so it is worked out when the player talks to an NPC there.
//   OUTSIDE: by city block ("cell", RMBLayout.RMBSide = 102.4 m squares laid out from the location's south-west corner):
//     static NPCs in the player's block roll [Sum:WitnessChanceHere], those in the 4 blocks next to it (N/E/S/W) roll
//     [Sum:WitnessChanceNear]. The ones who saw it are stored as hashed ids on the event (EventRec.W, cap [Sum:WitnessMax]).
//     Street (mobile) NPCs are never stored; wilderness events have no witnesses.
// A witness reacts once per event (SocialNpcRecord.Wit = the last Events.Seq it reacted to), only to events of the last
// [Sum:WitnessWindowDays] days (later the town gossip covers it). Opinion [Sum:WitnessOpinion] (capped per day by
// [Sum:WitnessDailyCap]), attitude [First:WitnessAttitude], line [Witness:<Kind>:<Attitude>(:<Mood>)] replacing the greeting,
// fear [Sum:WitnessFearChance] for [Sum:WitnessFearDays] days (a brush-off, [Witness:Fear(:<Kind>)]). Trust numbers
// WitnessBad / WitnessGood. Bonded witnesses remember SawViolence / SawKindness ([First:WitnessMemoryKind]). A child who sees
// violence is warned at once (Ripple.MarkSeen) and only ever reacts scared. The witnesses' factions carry the news
// (PlayerTags.Score). No hidden value is shown in the UI; logs only behind the tester log.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Utility;
using DaggerfallConnect.Arena2;

namespace ConversationMode
{
    public static class Witness
    {
        public static bool Enabled = true;   // Immersive > WitnessReactions
        static bool On { get { return Enabled && Social.Enabled && Events.Enabled; } }
        static bool Log { get { return ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn; } }

        // this talk's reaction (for the greeting line) and fear (for the brush-off line); memory only
        static string curKey, curKind, curAtt, fearKey, fearKind;
        public static bool ForcedBrush;
        static readonly Dictionary<string, int[]> daily = new Dictionary<string, int[]>();   // key -> {day, total |change|}

        public static void Reset() { curKey = curKind = curAtt = fearKey = fearKind = null; ForcedBrush = false; daily.Clear(); }

        static bool Listed(string table, string kind, SocialContext c)
        {
            List<string> l = Web.ListOnly(table, c);
            return l != null && l.Exists(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));
        }

        // ---------------- Cells (city blocks) ----------------
        internal static void CellOf(Vector3 p, Vector3 origin, out int x, out int z)
        {
            x = Mathf.FloorToInt((p.x - origin.x) / RMBLayout.RMBSide);
            z = Mathf.FloorToInt((p.z - origin.z) / RMBLayout.RMBSide);
        }
        internal static int Steps(int ax, int az, int bx, int bz) { return Mathf.Abs(ax - bx) + Mathf.Abs(az - bz); }

        // A static NPC's record key as Social.RecordKey builds it ("S|<nameSeed>|<mapId>|<buildingKey>").
        internal static string StaticKey(StaticNPC s, int map, int building) { return "S|" + s.Data.nameSeed + "|" + map + "|" + building; }

        // The facts of a static NPC nobody is talking to (faction chain, race, gender, archetype) for Web rows.
        internal static SocialContext ContextFor(StaticNPC s, string key)
        {
            var c = new SocialContext { Npc = new SocialNpcRecord { Key = key } };
            int id = s.Data.factionID;
            c.NpcFaction = id;
            c.Race = (int)s.Data.race;
            c.RaceShown = CreatureRace.RaceOf(s);   // v0.78.1: creature race tag first, then the name bank
            c.Gender = (int)s.Data.gender;
            for (int guard = 0; id != 0 && guard < 32; guard++)
            {
                FactionFile.FactionData d;
                if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) break;
                c.FactionChain.Add(d.id); c.FactionTypes.Add(d.type); c.GuildGroups.Add(Social.GGroup(d));
                if (c.SocialGroup < 0) c.SocialGroup = d.sgroup;
                id = d.parent;
            }
            try { c.TestArch = Archetypes.For(s, key); } catch { }
            try { c.NpcTags = ConversationModeMain.Instance != null ? ConversationModeMain.Instance.NpcTagsFor(s) : new List<string>(); } catch { c.NpcTags = new List<string>(); }
            return c;
        }

        // ---------------- Record time (Events.Record, before the tags are scored) ----------------
        // Fills the event's target faction and outdoor witnesses; returns the witnesses' factions (ripple channels) or null.
        public static List<int> OnRecord(SocialContext c, EventRec r)
        {
            if (c == null || r == null) return null;
            r.Fa = c.NpcFaction;
            if (!On || !Listed("WitnessKinds", r.K, c)) return null;
            if (string.IsNullOrEmpty(r.T)) return null;   // wilderness: no town, no witnesses
            var factions = new List<int>();
            int map = 0;
            try { map = GameManager.Instance.PlayerGPS.CurrentMapID; } catch { }
            StaticNPC[] all = SceneCache.Statics();   // v0.77.0: built after transitions
            if (!string.IsNullOrEmpty(r.B))
            {
                // inside: the whole building saw it (worked out again at talk time; here only the news channels)
                int building = 0; int.TryParse(r.B, out building);
                foreach (StaticNPC s in all)
                {
                    if (s == null || !s.isActiveAndEnabled) continue;
                    string id = Events.Id(StaticKey(s, map, building));
                    if (id == r.N) continue;
                    AddFactions(factions, s.Data.factionID, c);
                }
                return factions;
            }
            DaggerfallLocation loc = null;
            try { loc = GameManager.Instance.StreamingWorld.CurrentPlayerLocationObject; } catch { }
            if (loc == null) return null;
            Vector3 origin = loc.transform.position;
            int px, pz; CellOf(GameManager.Instance.PlayerObject.transform.position, origin, out px, out pz);
            int max = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessMax", c, 0f, Web.NoBuiltIn)));
            var hits = new List<KeyValuePair<float, string>>();
            var sv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", r.S } };
            foreach (StaticNPC s in all)
            {
                if (s == null || !s.isActiveAndEnabled) continue;
                int sx, sz; CellOf(s.transform.position, origin, out sx, out sz);
                int d = Steps(px, pz, sx, sz);
                if (d > 1) continue;
                string key = StaticKey(s, map, 0), id = Events.Id(key);
                if (id == r.N) continue;
                SocialContext wc = ContextFor(s, key);
                float chance = Web.Sum(d == 0 ? "WitnessChanceHere" : "WitnessChanceNear", wc, 0f, Web.NoBuiltIn, sv, null, -1, r.K);
                float roll = SocialActs.Seeded("wit|" + key, Events.Seq(r), 11);
                if (roll >= chance) continue;
                hits.Add(new KeyValuePair<float, string>(d + roll, id));   // own block first, then the luckier rolls
                AddFactions(factions, s.Data.factionID, c);
            }
            hits.Sort((a, b) => a.Key.CompareTo(b.Key));
            var ids = new List<string>();
            for (int i = 0; i < hits.Count && ids.Count < max; i++) if (!ids.Contains(hits[i].Value)) ids.Add(hits[i].Value);
            r.W = ids.Count > 0 ? string.Join(",", ids.ToArray()) : null;
            if (Log) Debug.Log(string.Format("[ConversationMode] Witness: {0} outside in block {1},{2}: {3} saw it.", r.K, px, pz, ids.Count));
            return factions;
        }

        // A witness's own faction chain, minus the target's (that one hears it anyway).
        static void AddFactions(List<int> into, int id, SocialContext target)
        {
            for (int guard = 0; id != 0 && guard < 32; guard++)
            {
                FactionFile.FactionData d;
                if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) break;
                if (!target.FactionChain.Contains(d.id) && !into.Contains(d.id)) into.Add(d.id);
                id = d.parent;
            }
        }

        // ---------------- Who saw what ----------------
        static bool SawIt(EventRec e, string id, string building, string town)
        {
            if (e == null || id == null || e.N == id || e.T != town || string.IsNullOrEmpty(town)) return false;
            if (!string.IsNullOrEmpty(e.B)) return e.B == building;
            return !string.IsNullOrEmpty(e.W) && building == "" && Array.IndexOf(e.W.Split(','), id) >= 0;
        }

        // Events this NPC saw: newer than `after` (sequence), within `days` days of today. Oldest first.
        internal static List<EventRec> Seen(List<EventRec> src, string id, string building, string town, int after, int today, int days)
        {
            var l = new List<EventRec>();
            if (src == null || src.Count == 0) return l;
            List<string> kinds = null;
            foreach (EventRec e in src)
            {
                if (Events.Seq(e) <= after || today - e.D > days || !SawIt(e, id, building, town)) continue;
                if (kinds == null) kinds = Web.ListOnly("WitnessKinds", null) ?? new List<string>();
                if (kinds.Exists(k => string.Equals(k, e.K, StringComparison.OrdinalIgnoreCase))) l.Add(e);
            }
            return l;
        }

        static int Window(SocialContext c) { return Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessWindowDays", c, 0f, Web.NoBuiltIn))); }

        static int Valence(string kind)
        {
            float v = Web.Sum("MemoryValence", null, 0f, Web.NoBuiltIn, null, null, -1, kind);
            return v > 0.01f ? 1 : v < -0.01f ? -1 : 0;
        }

        static Dictionary<string, float> Vars(SocialContext c, EventRec e)
        {
            int tie = 0, noble = 0;
            try
            {
                if (e.Fa != 0)
                {
                    if (c.FactionChain.Contains(e.Fa)) tie = 1;
                    FactionFile.FactionData d;
                    if (GameManager.Instance.PlayerEntity.FactionData.GetFactionData(e.Fa, out d) && d.id != 0)
                    {
                        int gg = Social.GGroup(d);
                        if (gg > 0 && gg != (int)FactionFile.GuildGroups.GeneralPopulace && c.GuildGroups.Contains(gg)) tie = 1;
                        if (d.sgroup == (int)FactionFile.SocialGroups.Nobility) noble = 1;
                    }
                }
            }
            catch { }
            return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Severity", e.S }, { "Valence", Valence(e.K) }, { "VictimTie", tie }, { "VictimNoble", noble }, { "DaysAgo", Social.Today() - e.D },
            };
        }

        // One event's opinion change for this witness. Children never admire a bad act (child safety, in code).
        internal static int Opinion(SocialContext c, EventRec e)
        {
            var v = Vars(c, e);
            int d = Mathf.RoundToInt(Web.Sum("WitnessOpinion", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K));
            return ChildSafe(d, (int)v["Valence"], Web.IsChild(c));
        }
        internal static int ChildSafe(int delta, int valence, bool child) { return child && valence < 0 ? Mathf.Min(delta, 0) : delta; }

        static string Attitude(SocialContext c, EventRec e, int delta, bool fear)
        {
            var v = Vars(c, e); v["Delta"] = delta; v["Fear"] = fear ? 1 : 0;
            string a = Web.FirstWord("WitnessAttitude", c, "Disapprove", null, e.Tn, e.K, v) ?? "Disapprove";
            if (Web.IsChild(c) && (int)v["Valence"] < 0) a = "Scared";   // child safety: a child who saw something bad is only ever scared
            return a;
        }

        // ---------------- Talk time ----------------
        // From the TalkToNpc prefix, before disposition / greeting / refusal: applies what this NPC saw since it last reacted.
        public static void OnTalkOpen(TalkManager tm)
        {
            curKey = curKind = curAtt = fearKey = fearKind = null; ForcedBrush = false;
            if (!On || tm == null || tm.CurrentNPCType != TalkManager.NPCType.Static || tm.StaticNPC == null) return;
            try
            {
                string key = Social.RecordKey(tm), id = Events.Id(key), building = Events.BuildingKey(), town = TownTalk.TownKey() ?? "";
                if (id == null || town == "") return;
                SocialNpcRecord r = Social.Record(tm, false);
                int today = Social.Today();
                var probe = new SocialContext { Tm = tm, Npc = r ?? new SocialNpcRecord { Key = key } };
                List<EventRec> seen = Seen(Events.Live, id, building, town, r != null ? r.Wit : 0, today, Window(probe));
                if (seen.Count == 0) return;
                r = Social.Record(tm, true);
                if (r.LastDay > 0) NpcDisposition.Decay(r, today);   // absence decay first (same day = no-op later), then the new feelings
                var c = new SocialContext { Tm = tm, Npc = r };
                Social.FillContext(c, tm);
                int total = 0, best = -1, bestAbs = -1, maxSeq = r.Wit;
                var deltas = new int[seen.Count];
                for (int i = 0; i < seen.Count; i++)
                {
                    EventRec e = seen[i];
                    deltas[i] = Opinion(c, e);
                    total += deltas[i];
                    int a = Mathf.Abs(deltas[i]) * 4 + e.S;   // the most striking one gets the line (newest on ties)
                    if (a >= bestAbs) { bestAbs = a; best = i; }
                    if (Events.Seq(e) > maxSeq) maxSeq = Events.Seq(e);
                    Remember(c, e);
                    ChildMark(c, e);
                }
                // per-day cap of what witnessing can move
                int cap = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessDailyCap", c, 0f, Web.NoBuiltIn)));
                int[] dd;
                if (!daily.TryGetValue(key, out dd) || dd[0] != today) { dd = new[] { today, 0 }; daily[key] = dd; }
                int room = Mathf.Max(0, cap - dd[1]);
                int applied = Mathf.Clamp(total, -room, room);
                dd[1] += Mathf.Abs(applied);
                int old = r.Opinion;
                r.Opinion = Mathf.Clamp(old + applied, NpcDisposition.Limit("OpinionMin", -100), NpcDisposition.Limit("OpinionMax", 100));
                r.Wit = maxSeq;
                try { LongMemory.CheckBond(r, 0); } catch { }
                EventRec be = seen[best];
                bool fear = FearOf(c, key, be);
                curKey = key; curKind = be.K; curAtt = Attitude(c, be, deltas[best], fear);
                if (Log) Debug.Log(string.Format("[ConversationMode] Witness: {0} saw {1} act(s), opinion {2} -> {3} ({4:+0;-0} of {5:+0;-0}), reacts to {6} as {7}.",
                    id, seen.Count, old, r.Opinion, applied, total, be.K, curAtt));
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Witness: talk check failed: " + ex.Message); }
        }

        // A bonded witness keeps a key memory of serious acts and of kindness ([First:WitnessMemoryKind]; children gentle only).
        static void Remember(SocialContext c, EventRec e)
        {
            if (!LongMemory.Bonded(c.Npc)) return;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", e.S } };
            string mk = Web.FirstWord("WitnessMemoryKind", c, "None", null, e.Tn, e.K, v);
            if (string.IsNullOrEmpty(mk) || mk == "None") return;
            if (Web.IsChild(c) && !Listed("MemoryChildKinds", mk, c)) return;
            LongMemory.Add(c.Npc, c, mk, e.S, e.Tn, e.D);
        }

        // A child who saw violence is warned at once (user 04:49, Q5): no parent needed.
        static void ChildMark(SocialContext c, EventRec e)
        {
            if (!Web.IsChild(c) || !Listed("ChildWarnSeenKinds", e.K, c)) return;
            Ripple.MarkSeen(c, e.K, e.S);
        }

        // Fear: after a serious act some witnesses won't talk for a while. One seeded roll per witness and event.
        static bool FearOf(SocialContext c, string key, EventRec e)
        {
            int days = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessFearDays", c, 0f, Web.NoBuiltIn)));
            if (Social.Today() - e.D > days) return false;
            float chance = Web.Sum("WitnessFearChance", c, 0f, Web.NoBuiltIn, Vars(c, e), null, e.Tn, e.K);
            return chance > 0f && SocialActs.Seeded("wfear|" + key, Events.Seq(e), 5) < chance;
        }

        // From the greeting hook: true = this NPC is too frightened to talk (a brush-off; no apology on offer).
        public static bool Fears(TalkManager tm)
        {
            if (!On || tm == null || tm.CurrentNPCType != TalkManager.NPCType.Static || tm.StaticNPC == null) return false;
            try
            {
                string key = Social.RecordKey(tm), id = Events.Id(key), building = Events.BuildingKey(), town = TownTalk.TownKey() ?? "";
                if (id == null || town == "") return false;
                var c = new SocialContext { Tm = tm, Npc = Social.Record(tm, false) ?? new SocialNpcRecord { Key = key } };
                Social.FillContext(c, tm);
                int days = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessFearDays", c, 0f, Web.NoBuiltIn)));
                List<EventRec> seen = Seen(Events.Live, id, building, town, 0, Social.Today(), days);
                for (int i = seen.Count - 1; i >= 0; i--)
                    if (FearOf(c, key, seen[i]))
                    {
                        fearKey = key; fearKind = seen[i].K; ForcedBrush = true;
                        if (Log) Debug.Log("[ConversationMode] Witness: " + id + " is too frightened to talk (saw " + seen[i].K + ").");
                        return true;
                    }
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Witness: fear check failed: " + ex.Message); }
            return false;
        }

        static string MoodWord(int mood) { return mood < 0 ? "Angry" : mood > 0 ? "Happy" : "Neutral"; }

        static SocialContext LineContext(TalkManager tm)
        {
            var c = new SocialContext { Tm = tm, Npc = Social.Record(tm, false) };
            Social.FillContext(c, tm);
            int m; c.Disposition = ConversationModeMain.Disposition(out m);
            return c;
        }

        // The witness line that replaces this talk's greeting, or null. Once per reaction.
        public static string GreetLine(TalkManager tm, int mood)
        {
            if (!On || tm == null || curKey == null || curKey != Social.RecordKey(tm)) return null;
            try
            {
                SocialContext c = LineContext(tm);
                string kind = curKind, att = curAtt, m = MoodWord(mood);
                curKey = null;
                if (SocialActs.Seeded("wline|" + c.Npc.Key, Social.Today(), 3) >= Web.Sum("WitnessLineChance", c, 0f, Web.NoBuiltIn, null, null, -1, kind)) return null;
                return Pick2(c, new List<string> { "Witness:" + kind + ":" + att + ":" + m, "Witness:" + kind + ":" + att },
                    new List<string> { "Witness:" + att + ":" + m, "Witness:" + att }, kind);
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Witness: line failed: " + ex.Message); return null; }
        }

        // v0.76.2: the web-tag variants (archetype, race...) sit on the general attitude keys, and variant sections win over plain
        // lines in FindKeys, so one lookup would almost never reach the act-specific lines. Two lookups instead: the act's own
        // lines first on [Sum:WitnessKindLineChance], the general (variant) lines otherwise. Children always take the general
        // keys first, where their gentle Children lines are.
        static string Pick2(SocialContext c, List<string> kindKeys, List<string> generalKeys, string kind)
        {
            bool kindFirst = !Web.IsChild(c) && UnityEngine.Random.value < Web.Sum("WitnessKindLineChance", c, 0f, Web.NoBuiltIn, null, null, -1, kind);
            return kindFirst ? (ContextualResponses.FindKeys(c, kindKeys, null) ?? ContextualResponses.FindKeys(c, generalKeys, null))
                             : (ContextualResponses.FindKeys(c, generalKeys, null) ?? ContextualResponses.FindKeys(c, kindKeys, null));
        }

        // The brush-off of a frightened witness, or null.
        public static string FearLine(TalkManager tm)
        {
            if (!ForcedBrush || fearKey == null || tm == null || fearKey != Social.RecordKey(tm)) return null;
            try
            {
                SocialContext c = LineContext(tm);
                return Pick2(c, new List<string> { "Witness:Fear:" + fearKind }, new List<string> { "Witness:Fear" }, fearKind);
            }
            catch { return null; }
        }

        // ---------------- Trust numbers (Web WitnessBad / WitnessGood) ----------------
        // Summed severity of the bad / good acts this NPC saw within the window (reacted to or not).
        public static float Sum(SocialContext c, int sign)
        {
            if (!On || c == null || c.Npc == null || string.IsNullOrEmpty(c.Npc.Key) || c.Npc.Key.StartsWith("M|")) return 0f;
            try
            {
                string town = TownTalk.TownKey() ?? "";
                if (town == "") return 0f;
                float s = 0f;
                foreach (EventRec e in Seen(Events.Live, Events.Id(c.Npc.Key), Events.BuildingKey(), town, 0, Social.Today(), Window(c)))
                    if (Valence(e.K) == sign) s += e.S;
                return s;
            }
            catch { return 0f; }
        }

        // ---------------- Self-test (WebSelfTest "Witness") ----------------
        public static string TestRun()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                int today = Social.Today();
                int x, z;
                CellOf(new Vector3(150f, 0f, 10f), Vector3.zero, out x, out z);
                sb.Append("cell ").Append(x == 1 && z == 0 ? "ok" : "BAD");
                sb.Append(" near ").Append(Steps(1, 0, 2, 0) == 1 && Steps(1, 0, 2, 1) == 2 ? "ok" : "BAD");
                var l = new List<EventRec>
                {
                    new EventRec { K = "StruckNpc", N = "victim", B = "77", T = "T:1", D = today, S = 2, I = today * 1000 + 1, Tn = -1 },
                    new EventRec { K = "StruckNpc", N = "victim", B = "", T = "T:1", D = today, S = 2, I = today * 1000 + 2, W = "saw1,saw2", Tn = -1 },
                    new EventRec { K = "Donated", N = "victim", B = "", T = "T:1", D = today - 9, S = 1, I = (today - 9) * 1000, W = "saw1", Tn = -1 },
                };
                int win = Window(null);
                sb.Append(" inside ").Append(Seen(l, "other", "77", "T:1", 0, today, win).Count == 1 ? "ok" : "BAD");
                sb.Append(" target ").Append(Seen(l, "victim", "77", "T:1", 0, today, win).Count == 0 ? "ok" : "BAD");
                sb.Append(" otherBuilding ").Append(Seen(l, "other", "78", "T:1", 0, today, win).Count == 0 ? "ok" : "BAD");
                sb.Append(" outsideSaw ").Append(Seen(l, "saw2", "", "T:1", 0, today, win).Count == 1 ? "ok" : "BAD");
                sb.Append(" outsideNot ").Append(Seen(l, "passer", "", "T:1", 0, today, win).Count == 0 ? "ok" : "BAD");
                sb.Append(" window ").Append(Seen(l, "saw1", "", "T:1", 0, today, win).Count == 1 ? "ok" : "BAD");   // the 9-day-old one is past the window
                sb.Append(" once ").Append(Seen(l, "other", "77", "T:1", today * 1000 + 1, today, win).Count == 0 ? "ok" : "BAD");
                sb.Append(" child ").Append(ChildSafe(5, -1, true) == 0 && ChildSafe(-5, -1, true) == -5 && ChildSafe(5, 1, true) == 5 ? "ok" : "BAD");
                var sv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", 2 }, { "Valence", -1 }, { "VictimTie", 0 }, { "VictimNoble", 0 }, { "DaysAgo", 0 } };
                float bad = Web.Sum("WitnessOpinion", null, 0f, Web.NoBuiltIn, sv, null, -1, "StruckNpc");
                sv["Valence"] = 1;
                float good = Web.Sum("WitnessOpinion", null, 0f, Web.NoBuiltIn, sv, null, -1, "Donated");
                sb.Append(" opinion ").Append(bad < 0f && good > 0f ? "ok" : "BAD (" + bad + "/" + good + ")");
                var cv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", 2 } };
                float here = Web.Sum("WitnessChanceHere", null, 0f, Web.NoBuiltIn, cv, null, -1, "StruckNpc");
                float near = Web.Sum("WitnessChanceNear", null, 0f, Web.NoBuiltIn, cv, null, -1, "StruckNpc");
                sb.Append(" chance ").Append(here > near && near > 0f ? "ok" : "BAD (" + here + "/" + near + ")");
                sb.Append(" kinds ").Append(Listed("WitnessKinds", "StruckNpc", null) && !Listed("WitnessKinds", "PersonalSpace", null) ? "ok" : "BAD");
                sb.Append(" memKind ").Append(LongMemory.KindId("SawViolence") > 0 && LongMemory.KindId("SawKindness") > 0 ? "ok" : "BAD");
                sb.Append(" childMark ").Append(Ripple.TestMarkSeen() ? "ok" : "BAD");
            }
            catch (Exception e) { sb.Append(" FAIL ").Append(e.Message); }
            string s = sb.ToString();
            return s.Contains("BAD") || s.Contains("FAIL") ? "FAIL " + s : "ok";   // v0.77.1: a bare "ok" when every part passed (WebSelfTest.Check)
        }
    }
}
