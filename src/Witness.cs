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
//
// v0.80.0 (task 3, user go 2026-12-20 22:00; spec 08-witness-reactions.md, BRAINSTORM 06:15 + USER ANSWERS 06:32):
// HEARD, NOT SEEN. Inside, the whole building no longer saw it: at act time every static NPC of the building gets a sense from
// rays (player's head -> NPC's head, walls and closed doors counted) and loudness: Saw / HeardClear / HeardMuffled / HeardFaint /
// None ([First:WitnessSense]). A clear view still has to win the notice roll [Sum:WitnessNoticeChance] (severe acts almost always
// noticed); a failed roll = heard clearly. Loudness [Sum:ActLoudness] (the player's part, Stealth quietens it) and
// [Sum:ReactionLoudness] (the victim's yell / fighting back, never Stealth), place noise, night and who hears better all sit in
// [Sum:HearLevel]. Stored per event in EventRec.W with a code per id. Hearers are linked to the player only when the player was
// alone with the victim (EventRec flag), or the victim told them ([Sum:VictimTellHours]); the first talk within
// [Sum:WitnessFirstTalkHours] makes them Suspicious (half link) ([Sum:WitnessLink]). Unlinked hearers never blame the player:
// no opinion, no memory, no child mark, attitude [First:HeardAttitude] (Curious/Worried/Scared/Suspicious/Shrug), lines
// [Witness:Heard:...]. Saw witnesses can Shrug too ([First:WitnessAttitude] rows; a shrug moves no opinion). Outside is unchanged
// (block rolls = saw). No sound is played (user: the mod is conversation-only).
//
// v0.81.0 (avenge / approve, user go 2026-12-20 22:16; spec 10-witness-avenge.md FINAL): when the act happens, each witness's
// RELATION to the victim is stored with it ("/k" Kin = same family name in the same building, "/h" Household, "/c" the victim is a
// child, "/f" same faction or guild, "/r" Rival = an enemy faction or a race it is hostile to; [First:VictimRelation]). At talk
// time a witness who saw it (or heard it clearly and knows it was the player) may AVENGE the victim: [Sum:WitnessAvengeChance] +
// [First:WitnessAvenge] = None / Scold / Slap / Punch / Hurt (bonded with the player). Slap/Punch run the real Retaliation hit
// (dodge, damage share, CMTest Damage guard) right at the talk start, then the line [Witness:Avenge:...]; the hit raises the
// Second chances Hit moment. Kin can slap even when afraid of the player, a punch needs courage. A rival APPROVES a bad act
// (opinion up, [Witness:<Kind>:Approve:Rival]). Children never avenge and never approve a bad act (code guards).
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
        static int curSense = Saw; static string curLink; static bool fearHeard;   // v0.80.0
        static string curRel, avengeKey, avengeAct, avengeKind, avengeRel;          // v0.81.0
        static bool avengeStruck;
        public static string LastAvenge;   // v0.81.0: the last avenge decision (CMTest / Auto Test diagnostics, memory only)
        public static bool ForcedBrush;
        public static string LastInside;   // v0.80.0: the last inside act's senses (CMTest / Auto Test diagnostics, memory only)

        // v0.80.0 sense codes (EventRec.W per id: "" = saw, ":c" clear, ":m" muffled, ":f" faint)
        public const int None = 0, Faint = 1, Muffled = 2, Clear = 3, Saw = 4;
        static readonly Dictionary<string, int[]> daily = new Dictionary<string, int[]>();   // key -> {day, total |change|}

        public static void Reset() { curKey = curKind = curAtt = fearKey = fearKind = curLink = LastInside = null; curRel = avengeKey = avengeAct = avengeKind = avengeRel = LastAvenge = null; avengeStruck = false; curSense = Saw; fearHeard = false; ForcedBrush = false; daily.Clear(); }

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
            // v0.99.14 the bard fix. The regular Look (which = 0): this is also what the censor's Mixed chance reads, and
            // that chance decides which version shows, so it never asks for the censored one (no loop).
            try { if (ConversationModeMain.Instance != null) Social.ApplyRole(c, ConversationModeMain.Instance.NpcRoleFor(s, 0)); } catch { }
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
                // v0.80.0: inside = line of sight + hearing per NPC (was: the whole building saw it)
                int building = 0; int.TryParse(r.B, out building);
                InsideSenses(c, r, all, map, building, factions);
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
            StaticNPC victimOut = FindVictim(all, r.N, map, 0);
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
                string orel = RelCode(RelationOf(c, victimOut, wc, s, false));   // v0.81.0
                hits.Add(new KeyValuePair<float, string>(d + roll, orel.Length > 0 ? id + "/" + orel : id));   // own block first, then the luckier rolls
                AddFactions(factions, s.Data.factionID, c);
            }
            hits.Sort((a, b) => a.Key.CompareTo(b.Key));
            var ids = new List<string>();
            for (int i = 0; i < hits.Count && ids.Count < max; i++) if (!ids.Contains(hits[i].Value)) ids.Add(hits[i].Value);
            r.W = ids.Count > 0 ? string.Join(",", ids.ToArray()) : null;   // outside: "id" or "id/<rel>" (saw)
            if (Log) Debug.Log(string.Format("[ConversationMode] Witness: {0} outside in block {1},{2}: {3} saw it.", r.K, px, pz, ids.Count));
            return factions;
        }

        // ---------------- Inside: sight and hearing (v0.80.0) ----------------
        static void InsideSenses(SocialContext c, EventRec r, StaticNPC[] all, int map, int building, List<int> factions)
        {
            Vector3 ear = Ear();
            int max = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessMaxInside", c, 0f, Web.NoBuiltIn)));
            StaticNPC victim = FindVictim(all, r.N, map, building);
            var hits = new List<KeyValuePair<float, string>>();
            bool anyClear = false;
            int n = 0;
            var sb = new System.Text.StringBuilder();
            foreach (StaticNPC s in all)
            {
                if (s == null || !s.isActiveAndEnabled) continue;
                string key = StaticKey(s, map, building), id = Events.Id(key);
                if (id == null || id == r.N) continue;
                Vector3 head = Head(s);
                int walls, doors; Obstacles(ear, head, out walls, out doors);
                float dist = Vector3.Distance(ear, head);
                SocialContext wc = ContextFor(s, key);
                bool clear;
                int sense = SenseOf(wc, r, key, walls, doors, dist, out clear);
                if (clear) anyClear = true;
                n++;
                if (sb.Length < 600) sb.AppendFormat("{0}{1}={2}(w{3} d{4} {5:0.0}m)", sb.Length > 0 ? " " : "", id, SenseWord(sense), walls, doors, dist);
                if (sense == None) continue;
                string rel = RelCode(RelationOf(c, victim, wc, s, true));
                hits.Add(new KeyValuePair<float, string>((Saw - sense) * 1000f + dist, (sense == Saw ? id : id + ":" + SenseCode(sense)) + (rel.Length > 0 ? "/" + rel : "")));
                if (sense == Saw) AddFactions(factions, s.Data.factionID, c);   // only those who saw it carry the news at once
            }
            hits.Sort((a, b) => a.Key.CompareTo(b.Key));
            var ids = new List<string>();
            for (int i = 0; i < hits.Count && ids.Count < max; i++) ids.Add(hits[i].Value);
            r.W = ids.Count > 0 ? string.Join(",", ids.ToArray()) : "-";
            if (!anyClear) r.F |= Events.FlagAlone;
            LastInside = r.K + " alone=" + (!anyClear ? 1 : 0) + " W=" + r.W + " | " + sb;
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Witness: inside " + LastInside + " (" + n + " NPCs checked).");
        }

        // One NPC's sense of an act inside. clear = an unblocked view within [Sum:WitnessSightRange].
        internal static int SenseOf(SocialContext wc, EventRec r, string key, int walls, int doors, float dist, out bool clear)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", r.S }, { "Walls", walls }, { "Doors", doors }, { "Distance", dist } };
            float range = Web.Sum("WitnessSightRange", wc, 0f, Web.NoBuiltIn, v, null, r.Tn, r.K);
            clear = walls + doors == 0 && dist <= range;
            v["Clear"] = clear ? 1 : 0;
            float act = Web.Sum("ActLoudness", wc, 0f, Web.NoBuiltIn, v, null, r.Tn, r.K);         // the player's part (Stealth quietens it)
            float react = Web.Sum("ReactionLoudness", wc, 0f, Web.NoBuiltIn, v, null, r.Tn, r.K);   // the victim's yell: never Stealth (user 06:32)
            v["Loud"] = Mathf.Max(act, react);
            v["Level"] = Web.Sum("HearLevel", wc, 0f, Web.NoBuiltIn, v, null, r.Tn, r.K);
            float notice = Web.Sum("WitnessNoticeChance", wc, 0f, Web.NoBuiltIn, v, null, r.Tn, r.K);
            v["Noticed"] = clear && SocialActs.Seeded("wnot|" + key, Events.Seq(r), 13) < notice ? 1 : 0;
            return SenseFromWord(Web.FirstWord("WitnessSense", wc, "None", null, r.Tn, r.K, v));
        }

        internal static int SenseFromWord(string w)
        {
            if (string.IsNullOrEmpty(w)) return None;
            switch (w.ToLowerInvariant())
            {
                case "saw": return Saw;
                case "heardclear": return Clear;
                case "heardmuffled": return Muffled;
                case "heardfaint": return Faint;
                default: return None;
            }
        }
        static string SenseCode(int s) { return s == Clear ? "c" : s == Muffled ? "m" : s == Faint ? "f" : ""; }
        internal static string SenseWord(int s) { return s == Saw ? "Saw" : s == Clear ? "Clear" : s == Muffled ? "Muffled" : s == Faint ? "Faint" : "None"; }

        static Vector3 Ear()
        {
            try
            {
                Camera cam = GameManager.Instance.MainCamera;
                if (cam != null) return cam.transform.position;
                return GameManager.Instance.PlayerObject.transform.position + Vector3.up * 0.8f;
            }
            catch { return Vector3.zero; }
        }

        static Vector3 Head(StaticNPC s)
        {
            Renderer rd = s.GetComponent<Renderer>();
            if (rd != null) { Bounds b = rd.bounds; return new Vector3(b.center.x, b.max.y - Mathf.Min(0.3f, b.size.y * 0.15f), b.center.z); }
            return s.transform.position + Vector3.up * 0.5f;
        }

        // Walls and closed doors between two points. A ray stops at the first collider, so it steps past each one (mesh colliders
        // only hit their front faces, so a wall is counted once). NPC billboards, creatures, the player and loose objects don't count.
        internal static void Obstacles(Vector3 a, Vector3 b, out int walls, out int doors)
        {
            walls = doors = 0;
            Vector3 d = b - a; float left = d.magnitude;
            if (left < 0.01f) return;
            d /= left;
            Vector3 o = a;
            for (int i = 0; i < 12 && left > 0.02f; i++)
            {
                RaycastHit h;
                if (!Physics.Raycast(o, d, out h, left, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) break;
                if (!Ignorable(h.collider))
                {
                    if (h.collider.GetComponentInParent<DaggerfallActionDoor>() != null) doors++; else walls++;
                }
                float step = h.distance + 0.05f;
                o += d * step; left -= step;
            }
        }

        static bool Ignorable(Collider col)
        {
            if (col == null || col is CharacterController) return true;
            if (col.GetComponentInParent<StaticNPC>() != null || col.GetComponentInParent<DaggerfallBillboard>() != null) return true;
            if (col.GetComponentInParent<DaggerfallWorkshop.Game.Entity.DaggerfallEntityBehaviour>() != null || col.GetComponentInParent<MobilePersonNPC>() != null) return true;
            if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic) return true;
            return false;
        }

        // ---------------- Relation to the victim (v0.81.0) ----------------
        static StaticNPC FindVictim(StaticNPC[] all, string victimId, int map, int building)
        {
            if (all == null || victimId == null) return null;
            foreach (StaticNPC s in all)
                if (s != null && Events.Id(StaticKey(s, map, building)) == victimId) return s;
            return null;
        }

        static string Surname(StaticNPC s)
        {
            try
            {
                string n = s != null ? s.DisplayName : null;
                if (string.IsNullOrEmpty(n)) return null;
                string[] parts = n.Trim().Split(' ');
                if (parts.Length < 2) return null;
                string last = parts[parts.Length - 1];
                return last.Length >= 3 ? last : null;
            }
            catch { return null; }
        }

        // Kin / Household / Child / Faction / Rival / None ([First:VictimRelation]); vc = the victim's context (Events.Record).
        internal static string RelationOf(SocialContext vc, StaticNPC victim, SocialContext wc, StaticNPC w, bool sameBuilding)
        {
            try
            {
                if (vc == null || wc == null) return "None";
                string sv = Surname(victim), sw = Surname(w);
                int kin = sameBuilding && sv != null && sw != null && string.Equals(sv, sw, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                int sameFaction = 0;
                if (vc.NpcFaction != 0 && wc.FactionChain.Contains(vc.NpcFaction)) sameFaction = 1;
                foreach (int gg in vc.GuildGroups) if (gg > 0 && gg != (int)FactionFile.GuildGroups.GeneralPopulace && wc.GuildGroups.Contains(gg)) sameFaction = 1;
                int enemy = Enemies(wc.FactionChain, vc.FactionChain) || Enemies(vc.FactionChain, wc.FactionChain) ? 1 : 0;
                string wr = Prejudice.NpcRace(wc), vr = Prejudice.NpcRace(vc);
                float raceBase = 0f;
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "SameRace", wr == vr ? 1 : 0 } };
                if (wr != null && vr != null && wr != vr) raceBase = Web.Sum("PrejudiceBase", wc, 0f, Web.NoBuiltIn, v, null, -1, wr + "_" + vr);
                return RelationWord(wc, kin, sameBuilding ? 1 : 0, sameFaction, enemy, raceBase, Web.IsChild(vc) ? 1 : 0, Web.IsChild(wc) ? 1 : 0);
            }
            catch { return "None"; }
        }

        internal static string RelationWord(SocialContext wc, int kin, int sameBuilding, int sameFaction, int enemy, float raceBase, int victimChild, int witnessChild)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                { { "Kin", kin }, { "SameBuilding", sameBuilding }, { "SameFaction", sameFaction }, { "EnemyFaction", enemy }, { "RaceBase", raceBase }, { "VictimChild", victimChild }, { "WitnessChild", witnessChild } };
            return Web.FirstWord("VictimRelation", wc, "None", null, -1, null, v) ?? "None";
        }

        // True when a faction of `a` lists a faction of `b` as an enemy (DFU faction data enemy1-3).
        static bool Enemies(List<int> a, List<int> b)
        {
            if (a == null || b == null || b.Count == 0) return false;
            foreach (int id in a)
            {
                FactionFile.FactionData d;
                if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d) || d.id == 0) continue;
                if ((d.enemy1 != 0 && b.Contains(d.enemy1)) || (d.enemy2 != 0 && b.Contains(d.enemy2)) || (d.enemy3 != 0 && b.Contains(d.enemy3))) return true;
            }
            return false;
        }

        internal static string RelCode(string w)
        {
            switch ((w ?? "").ToLowerInvariant())
            {
                case "kin": return "k";
                case "household": return "h";
                case "child": return "c";
                case "faction": return "f";
                case "rival": return "r";
                default: return "";
            }
        }
        internal static string RelFromCode(string code)
        {
            switch (code)
            {
                case "k": return "Kin";
                case "h": return "Household";
                case "c": return "Child";
                case "f": return "Faction";
                case "r": return "Rival";
                default: return "None";
            }
        }
        // Web number VictimRelation: Kin 3 / Household 2 / Child 2 / Faction 1 / None 0 / Rival -1.
        internal static int RelValue(string w)
        {
            switch ((w ?? "").ToLowerInvariant())
            {
                case "kin": return 3;
                case "household": case "child": return 2;
                case "faction": return 1;
                case "rival": return -1;
                default: return 0;
            }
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

        // ---------------- Who saw (or heard) what ----------------
        // This NPC's sense of an event: Saw / Clear / Muffled / Faint / None. Inside records from before 0.80 (W null) = the
        // whole building saw it, as then.
        internal static int SenseIn(EventRec e, string id, string building, string town) { string rel; return SenseIn(e, id, building, town, out rel); }

        // v0.81.0: also the stored relation to the victim ("" = none stored: a record from before 0.81).
        internal static int SenseIn(EventRec e, string id, string building, string town, out string rel)
        {
            rel = "";
            if (e == null || id == null || e.N == id || e.T != town || string.IsNullOrEmpty(town)) return None;
            if (!string.IsNullOrEmpty(e.B))
            {
                if (e.B != building) return None;
                if (e.W == null) return Saw;
                return SenseInList(e.W, id, out rel);
            }
            if (building != "" || string.IsNullOrEmpty(e.W)) return None;
            return SenseInList(e.W, id, out rel) == Saw ? Saw : None;
        }

        internal static int SenseInList(string w, string id) { string rel; return SenseInList(w, id, out rel); }

        // An entry is "id[:c|m|f][/k|h|c|f|r]".
        internal static int SenseInList(string w, string id, out string rel)
        {
            rel = "";
            if (string.IsNullOrEmpty(w) || w == "-") return None;
            foreach (string entry in w.Split(','))
            {
                string part = entry;
                int slash = part.IndexOf('/');
                string rc = slash >= 0 ? part.Substring(slash + 1) : "";
                if (slash >= 0) part = part.Substring(0, slash);
                int colon = part.IndexOf(':');
                string pid = colon < 0 ? part : part.Substring(0, colon);
                if (pid != id) continue;
                rel = rc.Length > 0 ? RelFromCode(rc) : "";
                if (colon < 0) return Saw;
                string code = part.Substring(colon + 1);
                return code == "c" ? Clear : code == "m" ? Muffled : code == "f" ? Faint : None;
            }
            return None;
        }

        internal struct Hit { public EventRec E; public int Sense; public string Rel; }

        // Events this NPC saw or heard: newer than `after` (sequence), within `days` days of today. Oldest first.
        internal static List<Hit> Seen(List<EventRec> src, string id, string building, string town, int after, int today, int days)
        {
            var l = new List<Hit>();
            if (src == null || src.Count == 0) return l;
            List<string> kinds = null;
            foreach (EventRec e in src)
            {
                if (Events.Seq(e) <= after || today - e.D > days) continue;
                string rel;
                int sense = SenseIn(e, id, building, town, out rel);
                if (sense == None) continue;
                if (kinds == null) kinds = Web.ListOnly("WitnessKinds", null) ?? new List<string>();
                if (kinds.Exists(k => string.Equals(k, e.K, StringComparison.OrdinalIgnoreCase))) l.Add(new Hit { E = e, Sense = sense, Rel = rel });
            }
            return l;
        }

        static int Window(SocialContext c) { return Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessWindowDays", c, 0f, Web.NoBuiltIn))); }

        static int Valence(string kind)
        {
            float v = Web.Sum("MemoryValence", null, 0f, Web.NoBuiltIn, null, null, -1, kind);
            return v > 0.01f ? 1 : v < -0.01f ? -1 : 0;
        }

        // Hours since the act (CM day + the hour it happened).
        internal static int HoursSince(EventRec e, int today, int hour) { return Mathf.Max(0, (today - e.D) * 24 + hour - e.H); }
        static int HourNow() { try { return DaggerfallUnity.Instance.WorldTime.Now.Hour; } catch { return 12; } }

        static Dictionary<string, float> Vars(SocialContext c, EventRec e, int sense, float link) { return Vars(c, e, sense, link, null); }

        static Dictionary<string, float> Vars(SocialContext c, EventRec e, int sense, float link, string rel)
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
                { "Sense", sense }, { "Heard", sense == Saw ? 0 : 1 }, { "Linked", sense == Saw ? 1 : link },
                // v0.81.0: the stored relation; records without one fall back to the old faction tie
                { "VictimRelation", !string.IsNullOrEmpty(rel) ? RelValue(rel) : tie },
            };
        }

        // How sure a hearer is that it was the player: 1 = linked (alone with the victim, or the victim told them), 0.5 = suspicious
        // (the player is the first one it meets soon after), 0 = just a noise. word = Saw / Alone / Told / Suspicious / "".
        internal static float Link(SocialContext c, EventRec e, int sense, int today, int hour, out string word)
        {
            word = "";
            if (sense == Saw) { word = "Saw"; return 1f; }
            int hrs = HoursSince(e, today, hour);
            var v = Vars(c, e, sense, 0f);
            v["HoursSince"] = hrs;
            float tell = Web.Sum("VictimTellHours", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K);
            float first = Web.Sum("WitnessFirstTalkHours", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K);
            v["Alone"] = (e.F & Events.FlagAlone) != 0 ? 1 : 0;
            v["Told"] = tell >= 0f && hrs >= tell ? 1 : 0;
            v["FirstTalk"] = hrs <= first ? 1 : 0;
            float link = Web.Sum("WitnessLink", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K);
            if (link >= 1f) word = v["Alone"] >= 1f ? "Alone" : "Told";
            else if (link >= 0.5f) word = "Suspicious";
            return link;
        }

        // One event's opinion change for this witness. Children never admire a bad act (child safety, in code).
        internal static int Opinion(SocialContext c, EventRec e, int sense, float link, string rel = null)
        {
            var v = Vars(c, e, sense, link, rel);
            int d = Mathf.RoundToInt(Web.Sum("WitnessOpinion", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K));
            return ChildSafe(d, (int)v["Valence"], Web.IsChild(c));
        }
        internal static int ChildSafe(int delta, int valence, bool child) { return child && valence < 0 ? Mathf.Min(delta, 0) : delta; }

        // Saw / linked: [First:WitnessAttitude]. Unlinked or suspicious hearers: [First:HeardAttitude].
        static string Attitude(SocialContext c, EventRec e, int delta, bool fear, int sense, float link, string rel = null)
        {
            var v = Vars(c, e, sense, link, rel); v["Delta"] = delta; v["Fear"] = fear ? 1 : 0;
            bool blame = sense == Saw || link >= 1f;
            string a = blame ? (Web.FirstWord("WitnessAttitude", c, "Disapprove", null, e.Tn, e.K, v) ?? "Disapprove")
                             : (Web.FirstWord("HeardAttitude", c, "Curious", null, e.Tn, e.K, v) ?? "Curious");
            if (Web.IsChild(c) && (int)v["Valence"] < 0) a = "Scared";   // child safety: a child who saw or heard something bad is only ever scared
            return a;
        }

        // ---------------- Talk time ----------------
        // From the TalkToNpc prefix, before disposition / greeting / refusal: applies what this NPC saw or heard since it last reacted.
        public static void OnTalkOpen(TalkManager tm)
        {
            curKey = curKind = curAtt = fearKey = fearKind = curLink = curRel = null; curSense = Saw; fearHeard = false; ForcedBrush = false;
            avengeKey = avengeAct = avengeKind = avengeRel = null; avengeStruck = false;
            if (!On || tm == null || tm.CurrentNPCType != TalkManager.NPCType.Static || tm.StaticNPC == null) return;
            try
            {
                string key = Social.RecordKey(tm), id = Events.Id(key), building = Events.BuildingKey(), town = TownTalk.TownKey() ?? "";
                if (id == null || town == "") return;
                SocialNpcRecord r = Social.Record(tm, false);
                int today = Social.Today(), hour = HourNow();
                var probe = new SocialContext { Tm = tm, Npc = r ?? new SocialNpcRecord { Key = key } };
                List<Hit> seen = Seen(Events.Live, id, building, town, r != null ? r.Wit : 0, today, Window(probe));
                if (seen.Count == 0) return;
                var c = new SocialContext { Tm = tm, Npc = r ?? new SocialNpcRecord { Key = key } };
                Social.FillContext(c, tm);
                // which of these still need a reaction: saw / linked ones newer than Wit; unlinked hearers only once (WitH)
                var todo = new List<Hit>(); var links = new List<float>(); var words = new List<string>();
                foreach (Hit h in seen)
                {
                    string w; float link = Link(c, h.E, h.Sense, today, hour, out w);
                    if (h.Sense != Saw && link < 1f && r != null && Events.Seq(h.E) <= r.WitH) continue;
                    todo.Add(h); links.Add(link); words.Add(w);
                }
                if (todo.Count == 0) return;
                r = Social.Record(tm, true);
                c.Npc = r;
                if (r.LastDay > 0) NpcDisposition.Decay(r, today);   // absence decay first (same day = no-op later), then the new feelings
                int total = 0, best = -1, bestAbs = -1, maxSeq = r.Wit, maxHeard = r.WitH;
                var deltas = new int[todo.Count];
                for (int i = 0; i < todo.Count; i++)
                {
                    EventRec e = todo[i].E; int sense = todo[i].Sense; float link = links[i];
                    bool blame = sense == Saw || link >= 1f;
                    deltas[i] = Opinion(c, e, sense, link, todo[i].Rel);
                    if (Attitude(c, e, deltas[i], false, sense, link, todo[i].Rel) == "Shrug") deltas[i] = 0;   // some don't care (user 06:32)
                    total += deltas[i];
                    int a = Mathf.Abs(deltas[i]) * 4 + e.S + (blame ? 2 : 0);   // the most striking one gets the line (newest on ties)
                    if (a >= bestAbs) { bestAbs = a; best = i; }
                    if (blame)
                    {
                        if (Events.Seq(e) > maxSeq) maxSeq = Events.Seq(e);
                        Remember(c, e, sense);
                        ChildMark(c, e);   // a child is warned only when it knows it was the player (user 06:32, point 10)
                    }
                    else if (Events.Seq(e) > maxHeard) maxHeard = Events.Seq(e);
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
                r.Wit = maxSeq; r.WitH = maxHeard;
                try { LongMemory.CheckBond(r, 0); } catch { }
                EventRec be = todo[best].E;
                bool fear = FearOf(c, key, be, todo[best].Sense, links[best]);
                curKey = key; curKind = be.K; curSense = todo[best].Sense; curLink = words[best]; curRel = todo[best].Rel;
                curAtt = Attitude(c, be, deltas[best], fear, curSense, links[best], curRel);
                // v0.81.0: someone close to the victim may avenge it (only those who saw it or know it was the player)
                if (!fear && (curSense == Saw || links[best] >= 1f))
                {
                    string act = Avenge(c, key, be, curSense, links[best], curRel);
                    if (act != "None") { avengeKey = key; avengeAct = act; avengeKind = be.K; avengeRel = string.IsNullOrEmpty(curRel) ? "None" : curRel; }
                    LastAvenge = id + " " + be.K + " rel=" + (curRel ?? "") + " -> " + act;
                    if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Witness: avenge " + LastAvenge + ".");
                }
                if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Witness: {0} noticed {1} act(s), opinion {2} -> {3} ({4:+0;-0} of {5:+0;-0}), reacts to {6} ({7}, {8}) as {9}.",
                    id, todo.Count, old, r.Opinion, applied, total, be.K, SenseWord(curSense), curLink, curAtt));
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Witness: talk check failed: " + ex.Message); }
        }

        // None / Scold / Slap / Punch / Hurt. Children never avenge (child safety, in code); a hit only when one can happen now.
        internal static string Avenge(SocialContext c, string key, EventRec e, int sense, float link, string rel)
        {
            if (!Listed("WitnessAvengeKinds", e.K, c)) return "None";
            var v = Vars(c, e, sense, link, rel);
            v["Bonded"] = LongMemory.Bonded(c.Npc) ? 1 : 0;
            v["PlayerFear"] = Web.Sum("WitnessPlayerFear", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K);
            v["CanStrike"] = Retaliation.StrikeAllowed(c) ? 1 : 0;
            float chance = Web.Sum("WitnessAvengeChance", c, 0f, Web.NoBuiltIn, v, null, e.Tn, e.K);
            v["Avenge"] = SocialActs.Seeded("wav|" + key, Events.Seq(e), 17) < chance ? 1 : 0;
            string act = Web.FirstWord("WitnessAvenge", c, "None", null, e.Tn, e.K, v) ?? "None";
            return AvengeGuard(act, Web.IsChild(c), v["CanStrike"] >= 1f);
        }
        internal static string AvengeGuard(string act, bool child, bool canStrike)
        {
            if (child) return "None";
            if ((act == "Slap" || act == "Punch") && !canStrike) return "Scold";
            return string.IsNullOrEmpty(act) ? "None" : act;
        }

        // From Social.TalkStart (the talk context exists now): the avenging witness strikes (real Retaliation hit, played by the
        // bust sequence) and the Second chances Hit moment opens, so the player can apologise.
        public static void TalkStart(SocialContext ctx)
        {
            if (avengeKey == null || avengeStruck || ctx == null || ctx.Npc == null || ctx.Npc.Key != avengeKey) return;
            string act = avengeAct;
            avengeStruck = true;   // once per talk; the greeting line still reads avengeAct
            if (act != "Slap" && act != "Punch") return;
            if (Retaliation.IsQuestNpc(ctx)) { avengeAct = "Scold"; Retaliation.QuestBlocked("witness " + act); return; }   // v0.99.4
            if (Retaliation.IsBound(ctx)) { avengeAct = Retaliation.BoundSwap(ctx, "Witness", act); if (avengeAct == act) avengeAct = "Scold"; return; }   // v0.99.36
            try
            {
                Retaliation.HitPlan h = Retaliation.WitnessHit(ctx, act == "Punch");
                if (h == null) { avengeAct = "Scold"; return; }
                if (ctx.Main != null) ctx.Main.QueueHit(ctx, h); else Retaliation.ApplyHit(ctx, h);
                ContextualResponses.Raise(ctx, ContextualResponses.Kind.Hit, "Hit");
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Witness: " + act + " to avenge the victim (" + avengeRel + ").");
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Witness: avenge hit failed: " + ex.Message); }
        }

        // A bonded witness keeps a key memory of serious acts and of kindness ([First:WitnessMemoryKind]; children gentle only).
        // v0.80.0: only when it saw it or knows it was the player (own numbers Severity, Heard).
        static void Remember(SocialContext c, EventRec e, int sense)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", e.S }, { "Heard", sense == Saw ? 0 : 1 } };
            string mk = Web.FirstWord("WitnessMemoryKind", c, "None", null, e.Tn, e.K, v);
            if (string.IsNullOrEmpty(mk) || mk == "None") return;
            // v0.84.0: a few small memories need no bond ([List:WitnessMemoryUnbonded], e.g. a lewd house worker who saw a paid peek)
            if (!LongMemory.Bonded(c.Npc) && !Listed("WitnessMemoryUnbonded", mk, c)) return;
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
        static bool FearOf(SocialContext c, string key, EventRec e, int sense, float link)
        {
            int days = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessFearDays", c, 0f, Web.NoBuiltIn)));
            if (Social.Today() - e.D > days) return false;
            float chance = Web.Sum("WitnessFearChance", c, 0f, Web.NoBuiltIn, Vars(c, e, sense, link), null, e.Tn, e.K);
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
                int today = Social.Today(), hour = HourNow();
                int days = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("WitnessFearDays", c, 0f, Web.NoBuiltIn)));
                List<Hit> seen = Seen(Events.Live, id, building, town, 0, today, days);
                for (int i = seen.Count - 1; i >= 0; i--)
                {
                    string w; float link = Link(c, seen[i].E, seen[i].Sense, today, hour, out w);
                    if (FearOf(c, key, seen[i].E, seen[i].Sense, link))
                    {
                        fearKey = key; fearKind = seen[i].E.K; fearHeard = seen[i].Sense != Saw; ForcedBrush = true;
                        if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Witness: " + id + " is too frightened to talk (" + SenseWord(seen[i].Sense) + " " + seen[i].E.K + ").");
                        return true;
                    }
                }
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Witness: fear check failed: " + ex.Message); }
            return false;
        }

        static string MoodWord(int mood) { return Face.LineMood(mood); }   // v0.90.2

        static SocialContext LineContext(TalkManager tm)
        {
            var c = new SocialContext { Tm = tm, Npc = Social.Record(tm, false) };
            Social.FillContext(c, tm);
            int m; c.Disposition = ConversationModeMain.Disposition(out m);
            return c;
        }

        // The keys of a witness line, kind lines first, general (variant) lines second. v0.80.0 heard keys (agreed with NPC Writer 2):
        //   saw:       [Witness:<Kind>:<Att>(:<Mood>)] / [Witness:<Att>(:<Mood>)]
        //   linked:    [Witness:Heard:<Told|Alone>:<Kind>:<Att>] / [Witness:Heard:<Told|Alone>:<Att>(:<Mood>)]
        //   unlinked:  [Witness:Heard:<Att>:<Kind>(:<Mood>)] / [Witness:Heard:<Att>:<Clear|Muffled|Faint>], [Witness:Heard:<Att>(:<Mood>)]
        internal static void LineKeys(int sense, string link, string kind, string att, string m, out List<string> kindKeys, out List<string> general) { LineKeys(sense, link, kind, att, m, null, null, out kindKeys, out general); }

        // v0.81.0: avenge [Witness:Avenge:<Act>:<Kind>(:<Rel>)] / [Witness:Avenge:<Act>(:<Rel>)]; a rival's approval
        // [Witness:<Kind>:Approve:Rival] / [Witness:Approve:Rival] first.
        internal static void LineKeys(int sense, string link, string kind, string att, string m, string avenge, string rel, out List<string> kindKeys, out List<string> general)
        {
            if (!string.IsNullOrEmpty(avenge) && avenge != "None")
            {
                kindKeys = new List<string>(); general = new List<string>();
                if (!string.IsNullOrEmpty(rel) && rel != "None") { kindKeys.Add("Witness:Avenge:" + avenge + ":" + kind + ":" + rel); general.Add("Witness:Avenge:" + avenge + ":" + rel); }
                kindKeys.Add("Witness:Avenge:" + avenge + ":" + kind);
                general.Add("Witness:Avenge:" + avenge);
                return;
            }
            if (sense == Saw)
            {
                kindKeys = new List<string> { "Witness:" + kind + ":" + att + ":" + m, "Witness:" + kind + ":" + att };
                general = new List<string> { "Witness:" + att + ":" + m, "Witness:" + att };
                if (att == "Approve" && rel == "Rival") { kindKeys.Insert(0, "Witness:" + kind + ":Approve:Rival"); general.Insert(0, "Witness:Approve:Rival"); }
            }
            else if (link == "Told" || link == "Alone")
            {
                kindKeys = new List<string> { "Witness:Heard:" + link + ":" + kind + ":" + att };
                general = new List<string> { "Witness:Heard:" + link + ":" + att + ":" + m, "Witness:Heard:" + link + ":" + att };
            }
            else
            {
                kindKeys = new List<string> { "Witness:Heard:" + att + ":" + kind + ":" + m, "Witness:Heard:" + att + ":" + kind };
                general = new List<string> { "Witness:Heard:" + att + ":" + SenseWord(sense), "Witness:Heard:" + att + ":" + m, "Witness:Heard:" + att };
            }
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
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                    { { "Sense", curSense }, { "Heard", curSense == Saw ? 0 : 1 }, { "Linked", curLink == "Saw" || curLink == "Told" || curLink == "Alone" ? 1 : curLink == "Suspicious" ? 0.5f : 0 }, { "Shrug", att == "Shrug" ? 1 : 0 } };
                // v0.81.0: an avenging witness always speaks (its line goes with the blow)
                string av = avengeKey != null && avengeKey == c.Npc.Key ? avengeAct : null;
                if (av != null && av != "None")
                {
                    List<string> ak, ag; LineKeys(curSense, curLink, kind, att, m, av, avengeRel, out ak, out ag);
                    string al = Pick2(c, ak, ag, kind);
                    if (!string.IsNullOrEmpty(al)) return al;
                }
                if (SocialActs.Seeded("wline|" + c.Npc.Key, Social.Today(), 3) >= Web.Sum("WitnessLineChance", c, 0f, Web.NoBuiltIn, v, null, -1, kind)) return null;
                List<string> kk, gk; LineKeys(curSense, curLink, kind, att, m, null, curRel, out kk, out gk);
                return Pick2(c, kk, gk, kind);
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

        // The brush-off of a frightened witness, or null. v0.80.0: hearers use [Witness:Fear:Heard(:<Kind>)].
        public static string FearLine(TalkManager tm)
        {
            if (!ForcedBrush || fearKey == null || tm == null || fearKey != Social.RecordKey(tm)) return null;
            try
            {
                SocialContext c = LineContext(tm);
                if (fearHeard) return Pick2(c, new List<string> { "Witness:Fear:Heard:" + fearKind }, new List<string> { "Witness:Fear:Heard" }, fearKind);
                return Pick2(c, new List<string> { "Witness:Fear:" + fearKind }, new List<string> { "Witness:Fear" }, fearKind);
            }
            catch { return null; }
        }

        // ---------------- Trust numbers (Web WitnessBad / WitnessGood) ----------------
        // Summed severity of the bad / good acts this NPC saw (or heard and knows were the player's) within the window.
        public static float Sum(SocialContext c, int sign)
        {
            if (!On || c == null || c.Npc == null || string.IsNullOrEmpty(c.Npc.Key) || c.Npc.Key.StartsWith("M|")) return 0f;
            try
            {
                string town = TownTalk.TownKey() ?? "";
                if (town == "") return 0f;
                float s = 0f;
                int today = Social.Today(), hour = HourNow();
                foreach (Hit h in Seen(Events.Live, Events.Id(c.Npc.Key), Events.BuildingKey(), town, 0, today, Window(c)))
                {
                    if (Valence(h.E.K) != sign) continue;
                    if (h.Sense == Saw) { s += h.E.S; continue; }
                    string w; if (Link(c, h.E, h.Sense, today, hour, out w) >= 1f) s += h.E.S * 0.6f;   // told / alone: weaker than seeing it
                }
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
                // v0.80.0 heard-not-seen
                var h = new List<EventRec>
                {
                    new EventRec { K = "StruckNpc", N = "victim", B = "90", T = "T:1", D = today, S = 2, I = today * 1000 + 5, H = 10, W = "eye1,ear1:c,ear2:m,ear3:f", Tn = -1 },
                    new EventRec { K = "StruckNpc", N = "victim", B = "91", T = "T:1", D = today, S = 2, I = today * 1000 + 6, H = 10, W = "-", Tn = -1 },
                };
                sb.Append(" senses ").Append(SenseIn(h[0], "eye1", "90", "T:1") == Saw && SenseIn(h[0], "ear1", "90", "T:1") == Clear && SenseIn(h[0], "ear2", "90", "T:1") == Muffled
                    && SenseIn(h[0], "ear3", "90", "T:1") == Faint && SenseIn(h[0], "deaf", "90", "T:1") == None && SenseIn(h[1], "eye1", "91", "T:1") == None
                    && SenseIn(l[0], "anyone", "77", "T:1") == Saw ? "ok" : "BAD");
                sb.Append(" seenHeard ").Append(Seen(h, "ear2", "90", "T:1", 0, today, win).Count == 1 && Seen(h, "deaf", "90", "T:1", 0, today, win).Count == 0 ? "ok" : "BAD");
                Func<float, float, float, float, string> sense = (clear, noticed, level, dist) => Web.FirstWord("WitnessSense", null, "None", null, -1, "StruckNpc",
                    new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Clear", clear }, { "Noticed", noticed }, { "Level", level }, { "Distance", dist }, { "Severity", 2 } });
                string s1 = sense(1, 1, 8, 4), s2 = sense(1, 0, 8, 4), s3 = sense(0, 0, 4, 8), s4 = sense(0, 0, 0.2f, 8), s5 = sense(1, 0, 0, 4);
                sb.Append(" senseTable ").Append(s1 == "Saw" && s2 == "HeardClear" && s3 == "HeardMuffled" && s4 == "None" && s5 == "None" ? "ok" : "BAD (" + s1 + "/" + s2 + "/" + s3 + "/" + s4 + "/" + s5 + ")");
                var lv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", 2 } };
                float reactL = Web.Sum("ReactionLoudness", null, 0f, Web.NoBuiltIn, lv, null, -1, "StruckNpc");
                float donL = Mathf.Max(Web.Sum("ActLoudness", null, 0f, Web.NoBuiltIn, lv, null, -1, "Donated"), Web.Sum("ReactionLoudness", null, 0f, Web.NoBuiltIn, lv, null, -1, "Donated"));
                sb.Append(" loud ").Append(reactL > 0f && donL <= 0f ? "ok" : "BAD (" + reactL + "/" + donL + ")");
                var wv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Loud", 8 }, { "Walls", 0 }, { "Doors", 0 }, { "Distance", 3 } };
                float open = Web.Sum("HearLevel", null, 0f, Web.NoBuiltIn, wv, null, -1, "StruckNpc");
                wv["Walls"] = 1; float oneWall = Web.Sum("HearLevel", null, 0f, Web.NoBuiltIn, wv, null, -1, "StruckNpc");
                wv["Walls"] = 0; wv["Doors"] = 1; float door = Web.Sum("HearLevel", null, 0f, Web.NoBuiltIn, wv, null, -1, "StruckNpc");
                sb.Append(" walls ").Append(open > door && door > oneWall ? "ok" : "BAD (" + open + "/" + door + "/" + oneWall + ")");
                string lw;
                var alone = new EventRec { K = "StruckNpc", N = "victim", B = "90", T = "T:1", D = today, S = 2, I = today * 1000 + 7, H = 10, F = Events.FlagAlone, Tn = -1 };
                bool okAlone = Link(null, alone, Muffled, today, 10, out lw) >= 1f && lw == "Alone";
                bool okFirst = Link(null, h[0], Muffled, today, 10, out lw) >= 0.5f && lw == "Suspicious";
                bool okNoise = Link(null, h[0], Muffled, today, 13, out lw) < 0.5f && lw == "";
                bool okTold = Link(null, h[0], Muffled, today + 1, 10, out lw) >= 1f && lw == "Told";
                bool okSaw = Link(null, h[0], Saw, today, 10, out lw) >= 1f && lw == "Saw";
                sb.Append(" link ").Append(okAlone && okFirst && okNoise && okTold && okSaw ? "ok" : "BAD (" + okAlone + okFirst + okNoise + okTold + okSaw + ")");
                int unl = Opinion(null, h[0], Muffled, 0f), sus = Opinion(null, h[0], Muffled, 0.5f), lnk = Opinion(null, h[0], Muffled, 1f), saw = Opinion(null, h[0], Saw, 1f);
                sb.Append(" heardOpinion ").Append(unl == 0 && sus <= 0 && sus > lnk && lnk < 0 && lnk > saw ? "ok" : "BAD (" + unl + "/" + sus + "/" + lnk + "/" + saw + ")");
                string att0 = Attitude(null, h[0], 0, false, Muffled, 0f), att1 = Attitude(null, h[0], 0, false, Muffled, 0.5f);
                sb.Append(" heardAtt ").Append(att0 != null && att0 != "Suspicious" && att1 == "Suspicious" ? "ok" : "BAD (" + att0 + "/" + att1 + ")");
                List<string> kk, gk;
                LineKeys(Muffled, "", "StruckNpc", "Curious", "Neutral", out kk, out gk);
                bool k1 = kk[1] == "Witness:Heard:Curious:StruckNpc" && gk[0] == "Witness:Heard:Curious:Muffled" && gk[2] == "Witness:Heard:Curious";
                LineKeys(Clear, "Told", "StruckNpc", "Disapprove", "Angry", out kk, out gk);
                bool k2 = kk[0] == "Witness:Heard:Told:StruckNpc:Disapprove" && gk[1] == "Witness:Heard:Told:Disapprove";
                LineKeys(Saw, "Saw", "StruckNpc", "Shrug", "Happy", out kk, out gk);
                bool k3 = kk[1] == "Witness:StruckNpc:Shrug" && gk[1] == "Witness:Shrug";
                sb.Append(" keys ").Append(k1 && k2 && k3 ? "ok" : "BAD");
                // v0.81.0 avenge / approve
                string ra, rb, rc;
                bool e1 = SenseInList("a1/k,a2:c/r,a3", "a1", out ra) == Saw && ra == "Kin";
                bool e2 = SenseInList("a1/k,a2:c/r,a3", "a2", out rb) == Clear && rb == "Rival";
                bool e3 = SenseInList("a1/k,a2:c/r,a3", "a3", out rc) == Saw && rc == "";
                sb.Append(" relEntries ").Append(e1 && e2 && e3 ? "ok" : "BAD");
                string hh = RelationWord(null, 0, 1, 0, 0, 0f, 0, 0);
                bool rw = RelationWord(null, 1, 1, 0, 0, 0f, 0, 0) == "Kin" && RelationWord(null, 0, 0, 0, 0, 0f, 1, 0) == "Child"
                    && RelationWord(null, 0, 0, 0, 0, 0f, 1, 1) != "Child" && RelationWord(null, 0, 0, 1, 1, 0f, 0, 0) == "Rival"
                    && RelationWord(null, 0, 0, 0, 0, 2f, 0, 0) == "Rival" && RelationWord(null, 0, 0, 1, 0, 0f, 0, 0) == "Faction"
                    && RelationWord(null, 0, 0, 0, 0, 0f, 0, 0) == "None" && (hh == "Household" || (Web.PlaceWord() == "Tavern" && hh == "None"));
                sb.Append(" relation ").Append(rw ? "ok" : "BAD");
                Func<string, float, float, float, float, float, float, float, string> av = (kind, avenge, rel, sn, sev, courage, fear, bonded) =>
                    Web.FirstWord("WitnessAvenge", null, "None", null, -1, kind, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                    { { "Avenge", avenge }, { "VictimRelation", rel }, { "Sense", sn }, { "Severity", sev }, { "ArchCourage", courage }, { "PlayerFear", fear }, { "Bonded", bonded }, { "CanStrike", 1 } });
                string a0 = av("StruckNpc", 0, 3, Saw, 2, 0.6f, 0, 0), a1 = av("StruckNpc", 1, 3, Saw, 2, 0.6f, 0, 0), a2 = av("StruckNpc", 1, 3, Saw, 2, 0.3f, 0.8f, 0),
                       a3 = av("StruckNpc", 1, 2, Saw, 2, 0.6f, 0.8f, 0), a4 = av("Threatened", 1, 2, Saw, 2, 0.6f, 0, 0), a5 = av("Threatened", 1, 2, Saw, 2, 0.3f, 0, 0),
                       a6 = av("StruckNpc", 1, 3, Muffled, 2, 0.6f, 0, 0), a7 = av("StruckNpc", 1, 2, Saw, 2, 0.6f, 0, 1);
                bool avOk = a0 == "None" && a1 == "Punch" && a2 == "Slap" && a3 == "Scold" && a4 == "Slap" && a5 == "Scold" && a6 == "Scold" && a7 == "Hurt";
                sb.Append(" avenge ").Append(avOk ? "ok" : "BAD (" + a0 + "/" + a1 + "/" + a2 + "/" + a3 + "/" + a4 + "/" + a5 + "/" + a6 + "/" + a7 + ")");
                sb.Append(" avengeGuard ").Append(AvengeGuard("Punch", true, true) == "None" && AvengeGuard("Slap", false, false) == "Scold" && AvengeGuard("Punch", false, true) == "Punch" ? "ok" : "BAD");
                int rivalOp = Opinion(null, h[0], Saw, 1f, "Rival"), kinOp = Opinion(null, h[0], Saw, 1f, "Kin"), noneOp = Opinion(null, h[0], Saw, 1f, "None");
                sb.Append(" approve ").Append(rivalOp > 0 && kinOp < noneOp && noneOp < 0 ? "ok" : "BAD (" + rivalOp + "/" + kinOp + "/" + noneOp + ")");
                LineKeys(Saw, "Saw", "StruckNpc", "Disapprove", "Angry", "Slap", "Kin", out kk, out gk);
                bool k4 = kk[0] == "Witness:Avenge:Slap:StruckNpc:Kin" && kk[1] == "Witness:Avenge:Slap:StruckNpc" && gk[0] == "Witness:Avenge:Slap:Kin" && gk[1] == "Witness:Avenge:Slap";
                LineKeys(Saw, "Saw", "StruckNpc", "Approve", "Happy", null, "Rival", out kk, out gk);
                bool k5 = kk[0] == "Witness:StruckNpc:Approve:Rival" && gk[0] == "Witness:Approve:Rival" && gk[2] == "Witness:Approve";
                sb.Append(" avengeKeys ").Append(k4 && k5 ? "ok" : "BAD");
            }
            catch (Exception e) { sb.Append(" FAIL ").Append(e.Message); }
            string s = sb.ToString();
            return s.Contains("BAD") || s.Contains("FAIL") ? "FAIL " + s : "ok";   // v0.77.1: a bare "ok" when every part passed (WebSelfTest.Check)
        }
    }
}
