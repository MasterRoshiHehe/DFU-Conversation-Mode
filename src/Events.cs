// Conversation Mode - notable-act event stream (v0.69.0, foundation system 1; lite birthday scrapped by the user in 0.69.2, user GO 2026-12-20,
// spec research/foundations/01-event-stream.md). Plumbing only: no menu, no line reads it yet.
//
// Every notable act (the same opinion-change / retaliation / throw-out moments TownTalk already hears about) is offered to
// Record(). Web.txt decides everything: [First:EventKind] (which act kind it is, "None" = not recorded), [Sum:EventSeverity]
// (1..3, 3 = catastrophic), [List:EventChildKinds] (the only kinds recorded for children), the caps and the fade days.
// A record holds NO names and NO text: kind, NPC key, building, town, day, severity, tone and one flags int (bit 1 = the NPC
// threw the player out / called guards / retaliated for it). Limits (Web): 8 per NPC, 20 per town, a total cap; fade after
// 30 days (90 for severity 3), pruned on load / on the first record or read of a new day.
// This store also holds the Interact repeat-offender state (Assaults / Ejected, Interact.cs) - one store only.
// Saved in the Immersive save data (ImmersiveSaveData.Events), only for NPCs the player touched. TownTalk's decayed
// gossip weights stay as they were (they are a summary for the town, not records).
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop;

namespace ConversationMode
{
    [FullSerializer.fsObject("v1")]
    public class EventRec
    {
        public string K;   // act kind (Web [First:EventKind] word)
        public string N;   // NPC id: 8-hex hash of SocialNpcRecord.Key (no name stored)
        public string B;   // building key of the place it happened ("" = outside)
        public string T;   // "T:<map id>" town ("" = wilderness)
        public int D;      // in-game day
        public int S;      // severity 1..3
        public int Tn;     // spoken tone 0 Polite, 1 Normal, 2 Blunt, -1 none (no talk open)
        public int F;      // flags: 1 = the NPC ejected the player / called guards / retaliated
        // v0.76.0 system 8 (witness reactions)
        public int I;      // sequence: day*1000 + n (0 on records from before 0.76: read as day*1000)
        public int Fa;     // the target NPC's own faction id (0 = none / mobile)
        public string W;   // hashed ids of the static NPCs who saw it ("," joined, null = none). v0.80.0: inside too, with a sense code
                           // per id ("id" = saw, "id:c" heard clearly, "id:m" muffled, "id:f" faint; "-" = nobody). Inside + null = pre-0.80 record (whole building saw it).
        public int H;      // v0.80.0: in-game hour it happened (heard-not-seen linking: the victim tells its colleagues after some hours)
    }

    public static class Events
    {
        public static bool Enabled = true;   // Immersive > EventStream (under the Immersive master switch)
        public const int FlagEjected = 1;
        public const int FlagAlone = 2;   // v0.80.0: inside, nobody but the target had a clear view of the act
        static bool On { get { return Enabled && Social.Enabled; } }

        static List<EventRec> list = new List<EventRec>();
        static int pruneDay = -1;

        // ---------------- Save data (mirrors TownTalk) ----------------
        public static List<EventRec> Export() { Prune(Social.Today(), null); return new List<EventRec>(list); }

        public static void Import(List<EventRec> l)
        {
            list = new List<EventRec>();
            pruneDay = -1;
            if (l == null) return;
            foreach (EventRec r in l) if (r != null && !string.IsNullOrEmpty(r.K) && !string.IsNullOrEmpty(r.N)) list.Add(r);
            // no prune here: the world clock may not be restored yet while mod data loads; the first read/record of the day prunes
        }

        public static int Count { get { return list.Count; } }

        // ---------------- Limits (Web) ----------------
        static int Cap(string name, SocialContext c, int fallback)
        {
            float v = Web.Sum(name, c, 0f, Web.NoBuiltIn);
            return v >= 1f ? Mathf.RoundToInt(v) : fallback;
        }

        // Fade: severity 3 lives [Sum:EventFadeDaysSevere] days, the rest [Sum:EventFadeDays]; then the record is dropped.
        static void Prune(int today, SocialContext c)
        {
            if (today == pruneDay && c == null) return;
            bool newDay = today != pruneDay;
            pruneDay = today;
            if (newDay) LongMemory.Distil(list, today);   // v0.74.0 system 7: load / new day only: acts of NPCs that bonded later
            int fade = Cap("EventFadeDays", c, 30), fadeSevere = Cap("EventFadeDaysSevere", c, 90);
            list.RemoveAll(r => today - r.D > (r.S >= 3 ? fadeSevere : fade));
        }

        // ---------------- Recording ----------------
        // act = the opinion-change / retaliation key (TownTalk.Record's act). vars = the moment's own numbers (Hit, EjectNow...).
        public static void Record(SocialContext c, string act, Dictionary<string, float> vars)
        {
            if (!On || string.IsNullOrEmpty(act) || c == null || c.Npc == null || string.IsNullOrEmpty(c.Npc.Key)) return;
            try
            {
                int today = Social.Today();
                Prune(today, c);
                string kind = Web.FirstWord("EventKind", c, "None", null, -1, act, vars) ?? "None";
                if (kind == "None" || kind.Length == 0) return;
                // children: gentle kinds only
                if (Web.IsChild(c))
                {
                    List<string> ok = Web.ListOnly("EventChildKinds", c);
                    if (ok == null || !ok.Exists(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase))) return;
                }
                int tone = ConversationModeMain.SpokenTone(); if (tone < 0 || tone > 2) tone = -1;   // -1 = no talk open (no tone)
                int sev = Mathf.Clamp(Mathf.RoundToInt(Web.Sum("EventSeverity", c, 0f, Web.NoBuiltIn, vars, null, tone, kind)), 1, 3);
                var r = new EventRec { K = kind, N = Id(c.Npc.Key), B = BuildingKey(), T = TownTalk.TownKey() ?? "", D = today, S = sev, Tn = tone };
                r.I = NextSeq(today);
                try { r.H = DaggerfallUnity.Instance.WorldTime.Now.Hour; } catch { }   // v0.80.0
                if (vars != null) { float e; if (vars.TryGetValue("EjectNow", out e) && e >= 1f) r.F |= FlagEjected; }
                list.Add(r);
                Trim(r, c);
                try { Ripple.OnChildEvent(c, kind); } catch { }   // v0.75.0 ripple: gentle deeds lift a child's warning
                try { LongMemory.OnEvent(c, r); } catch (Exception me) { Debug.Log("[ConversationMode] Memory: " + me.Message); }   // v0.74.0 system 7
                List<int> seen = null;
                try { seen = Witness.OnRecord(c, r); } catch (Exception we) { Debug.Log("[ConversationMode] Witness: " + we.Message); }   // v0.76.0 system 8
                try { PlayerTags.Score(c, kind, sev, vars, seen); } catch (Exception te) { Debug.Log("[ConversationMode] Tags: " + te.Message); }   // v0.72.0 system 4
                if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn) Debug.Log(string.Format("[ConversationMode] Events: {0} (act {1}) sev {2} tone {3} flags {4} at {5} ({6} stored).", kind, act, sev, tone, r.F, r.N, list.Count));
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Events: could not record " + act + ": " + ex.Message); }
        }

        // v0.76.0: event order within a day (witnesses remember the last one they reacted to).
        public static int Seq(EventRec r) { return r.I > 0 ? r.I : r.D * 1000; }
        static int NextSeq(int day)
        {
            int s = day * 1000;
            foreach (EventRec x in list) if (x.D == day && Seq(x) >= s) s = Seq(x) + 1;
            return s;
        }

        // v0.76.0 (witness reactions): the stored records, pruned for today. Read only.
        internal static List<EventRec> Live { get { Prune(Social.Today(), null); return list; } }

        internal static string BuildingKey()
        {
            try
            {
                PlayerEnterExit pee = GameManager.Instance.PlayerEnterExit;
                return pee != null && pee.IsPlayerInside ? pee.BuildingDiscoveryData.buildingKey.ToString() : "";
            }
            catch { return ""; }
        }

        // The oldest records go first: past the per-NPC cap, the per-town cap and the total cap.
        static void Trim(EventRec last, SocialContext c)
        {
            int perNpc = Cap("EventMaxPerNpc", c, 8), perTown = Cap("EventMaxPerTown", c, 20), total = Cap("EventMaxTotal", c, 400);
            DropOldest(x => x.N == last.N, perNpc);
            if (!string.IsNullOrEmpty(last.T)) DropOldest(x => x.T == last.T, perTown);
            while (list.Count > total) list.RemoveAt(0);
        }

        static void DropOldest(Predicate<EventRec> match, int cap)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++) if (match(list[i])) n++;
            for (int i = 0; i < list.Count && n > cap; i++)
                if (match(list[i])) { list.RemoveAt(i); i--; n--; }
        }

        // v0.69.6: records store no names; the NPC is an 8-hex hash of its key (name + name seed).
        public static string Id(string npcKey) { return string.IsNullOrEmpty(npcKey) ? null : SpeechVoice.Hash("ev|" + npcKey).ToString("x8"); }

        // ---------------- Reading ----------------
        // Records of one kind ("" = any) for an NPC key, newest `days` days (<= 0 = all stored).
        public static int CountNpc(string npcKey, string kind, int days)
        {
            if (string.IsNullOrEmpty(npcKey)) return 0;
            string id = Id(npcKey);
            int today = Social.Today(), n = 0;
            Prune(today, null);
            foreach (EventRec r in list)
                if (r.N == id && (string.IsNullOrEmpty(kind) || string.Equals(r.K, kind, StringComparison.OrdinalIgnoreCase)) && (days <= 0 || today - r.D <= days)) n++;
            return n;
        }

        public static int CountTown(string town, string kind)
        {
            if (string.IsNullOrEmpty(town)) return 0;
            Prune(Social.Today(), null);
            int n = 0;
            foreach (EventRec r in list)
                if (r.T == town && (string.IsNullOrEmpty(kind) || string.Equals(r.K, kind, StringComparison.OrdinalIgnoreCase))) n++;
            return n;
        }

        // Interact (repeat offender): landed punches on this NPC in the memory window, and whether it ejected the player.
        public static int Assaults(string npcKey, int days) { return CountNpc(npcKey, "StruckNpc", days); }

        public static bool Ejected(string npcKey, int days)
        {
            if (string.IsNullOrEmpty(npcKey)) return false;
            string id = Id(npcKey);
            int today = Social.Today();
            Prune(today, null);
            foreach (EventRec r in list) if (r.N == id && (r.F & FlagEjected) != 0 && today - r.D <= days) return true;
            return false;
        }

        // ---------------- Self-test (WebSelfTest "EventStore"): works on a scratch list, the live one is restored ----------------
        public static string TestRun()
        {
            List<EventRec> live = list; int livePrune = pruneDay;
            var sb = new System.Text.StringBuilder();
            try
            {
                list = new List<EventRec>(); pruneDay = -1;
                int today = Social.Today();
                // caps: 12 records for one NPC -> per-NPC cap
                int perNpc = Cap("EventMaxPerNpc", null, 8), perTown = Cap("EventMaxPerTown", null, 20);
                for (int i = 0; i < perNpc + 4; i++) { var r = new EventRec { K = "StruckNpc", N = "T1", T = "T:1", D = today, S = 1 }; list.Add(r); Trim(r, null); }
                sb.Append("perNpc ").Append(list.FindAll(x => x.N == "T1").Count == perNpc ? "ok" : "BAD");
                // per town cap
                for (int i = 0; i < perTown + 6; i++) { var r = new EventRec { K = "Fined", N = "N" + i, T = "T:2", D = today, S = 1 }; list.Add(r); Trim(r, null); }
                sb.Append(" perTown ").Append(list.FindAll(x => x.T == "T:2").Count == perTown ? "ok" : "BAD");
                // fade: 31 days old sev 1 goes, sev 3 stays until 90
                int fade = Cap("EventFadeDays", null, 30), fadeS = Cap("EventFadeDaysSevere", null, 90);
                list.Clear(); pruneDay = -1;
                list.Add(new EventRec { K = "Fined", N = "A", T = "T:3", D = today - fade - 1, S = 1 });
                list.Add(new EventRec { K = "StruckNpc", N = "B", T = "T:3", D = today - fade - 1, S = 3 });
                list.Add(new EventRec { K = "StruckNpc", N = "C", T = "T:3", D = today - fadeS - 1, S = 3 });
                Prune(today, null);
                sb.Append(" fade ").Append(list.Count == 1 && list[0].N == "B" ? "ok" : "BAD");
                // ejected flag + assaults
                list.Clear(); pruneDay = -1;
                list.Add(new EventRec { K = "StruckNpc", N = Id("Z"), T = "T:4", D = today, S = 2, F = FlagEjected });
                sb.Append(" interact ").Append(Assaults("Z", 7) == 1 && Ejected("Z", 7) && !Ejected("Y", 7) ? "ok" : "BAD");
                // save round trip
                var copy = Export(); list.Clear(); Import(copy);
                sb.Append(" roundtrip ").Append(list.Count == 1 ? "ok" : "BAD");
                // children: kinds outside [List:EventChildKinds] are dropped (Record needs a child context; checked by the Web list)
                List<string> ck = Web.ListOnly("EventChildKinds", null);
                // v0.77.1: since v0.72.0 (user) violence against a child IS recorded (tags remember it, extra Menace); nothing
                // lewd (peeking, personal space) and nothing the child did to the player may ever be
                sb.Append(" childKinds ").Append(ck != null && ck.Contains("StruckNpc") && ck.Contains("Threatened")
                    && !ck.Exists(k => k == "StruckByNpc" || k == "CaughtPeeking" || k == "PersonalSpace") ? "ok" : "BAD");
            }
            catch (Exception e) { sb.Append(" ERROR ").Append(e.Message); }
            finally { list = live; pruneDay = livePrune; }
            string s = sb.ToString();
            return s.Contains("BAD") || s.Contains("ERROR") ? "FAIL" + s : "ok";   // v0.77.3: a bare "ok" when every part passed
        }
    }
}
