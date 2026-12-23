// Conversation Mode - Town talk groundwork (v0.53.0, branch unattended-dev, untested)
// Internal plumbing for the planned player-name and gossip features (player-name-design.md sections 4, 7, 13).
// Nothing here is shown to the player yet.
//
//  * Town size: Web.txt [First:TownSize] reads the location's building count / type (conditions TownSize:<word>,
//    numbers TownBuildings / TownType). Approved by the user (decision 13.6).
//  * Notable acts: every opinion change (NpcDisposition.Change reason) and every retaliation outcome is offered to
//    Record(). Web.txt [Sum:ActSeverity] (Choice = the act) decides how much the town hears of it; 0 = nothing.
//  * Town gossip store: one small record per town (map id), acts with a weight that decays per day
//    ([Sum:GossipDecay]), capped per town ([Sum:GossipMaxActs]) and in total ([Sum:GossipMaxTowns]), saved with
//    the Immersive save data. Catastrophic acts ([Sum:GossipRegionSeverity]) are also kept region wide.
//  * Reading: numbers TownHeat (sum of weights here), TownAct:<Kind> (weight of one act here, region record added),
//    TownHeard (TownHeat x [Sum:GossipReach] for this NPC). No feature reads them yet.
// Children never take part: acts with a child NPC are not recorded.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop;

namespace ConversationMode
{
    [FullSerializer.fsObject("v1")]
    public class TownRecord
    {
        public string Loc;                 // "T:<map id>" (a town) or "R:<region index>" (region-wide)
        public int Day;                    // in-game day the weights were last decayed to
        public List<TownAct> Acts = new List<TownAct>();
    }

    [FullSerializer.fsObject("v1")]
    public class TownAct
    {
        public string Kind;
        public float Weight;
    }

    public static class TownTalk
    {
        public static bool Enabled = true;   // Immersive > TownGossip (under the Immersive master switch)
        static bool On { get { return Enabled && Social.Enabled; } }

        static readonly List<TownRecord> towns = new List<TownRecord>();

        // ---------------- Save data ----------------
        public static List<TownRecord> Export() { return new List<TownRecord>(towns); }

        public static void Import(List<TownRecord> list)
        {
            towns.Clear();
            if (list == null) return;
            foreach (TownRecord t in list)
                if (t != null && !string.IsNullOrEmpty(t.Loc))
                {
                    if (t.Acts == null) t.Acts = new List<TownAct>();
                    towns.Add(t);
                }
        }

        // ---------------- Where are we ----------------
        public static string TownKey()
        {
            try
            {
                PlayerGPS gps = GameManager.Instance.PlayerGPS;
                return gps != null && gps.HasCurrentLocation ? "T:" + gps.CurrentMapID : null;
            }
            catch { return null; }
        }

        public static string RegionKey()
        {
            try { return "R:" + GameManager.Instance.PlayerGPS.CurrentRegionIndex; }
            catch { return null; }
        }

        public static float Buildings()
        {
            try
            {
                PlayerGPS gps = GameManager.Instance.PlayerGPS;
                return gps != null && gps.HasCurrentLocation ? gps.CurrentLocation.Exterior.BuildingCount : 0f;
            }
            catch { return 0f; }
        }

        // DFRegion.LocationTypes as a number (0 city, 1 hamlet, 2 village, 3 farm, 5 temple, 6 tavern, 8 wealthy home...);
        // -1 = not in a location (wilderness).
        public static float LocType()
        {
            try
            {
                PlayerGPS gps = GameManager.Instance.PlayerGPS;
                return gps != null && gps.HasCurrentLocation ? (int)gps.CurrentLocationType : -1f;
            }
            catch { return -1f; }
        }

        public static string Size(SocialContext c)
        {
            return Web.FirstWord("TownSize", c, "None") ?? "None";
        }

        // ---------------- Recording ----------------
        // Offered every notable act. The Web decides whether the town hears it and how loudly.
        public static void Record(SocialContext c, string act, Dictionary<string, float> vars = null)
        {
            Events.Record(c, act, vars);   // v0.69.0 foundation system 1: the same moments feed the event stream
            if (c != null && ReferenceEquals(c, Social.Current)) Face.OnAct(c, act, vars);   // v0.90.1 face audit A: every recorded act reaches the face (Act:<key>)
            if (!On || string.IsNullOrEmpty(act) || c == null || Web.IsChild(c)) return;
            try
            {
                float sev = Web.Sum("ActSeverity", c, 0f, Web.NoBuiltIn, null, -1, act);
                if (sev <= 0f) return;
                string town = TownKey();
                if (town != null) Add(town, act, sev, c);
                if (sev >= Web.Sum("GossipRegionSeverity", c, 0f, Web.NoBuiltIn, null, -1, act))
                {
                    string region = RegionKey();
                    if (region != null) Add(region, act, sev, c);
                }
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Town talk: could not record " + act + ": " + ex.Message); }
        }

        static void Add(string loc, string act, float sev, SocialContext c)
        {
            TownRecord t = Find(loc, true, c);
            TownAct a = t.Acts.Find(x => string.Equals(x.Kind, act, StringComparison.OrdinalIgnoreCase));
            if (a == null) { a = new TownAct { Kind = act }; t.Acts.Add(a); }
            a.Weight += sev;
            int maxActs = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("GossipMaxActs", c, 0f, Web.NoBuiltIn)));
            if (t.Acts.Count > maxActs)
            {
                t.Acts.Sort((x, y) => y.Weight.CompareTo(x.Weight));
                t.Acts.RemoveRange(maxActs, t.Acts.Count - maxActs);
            }
            // most recently touched town last, so the cap drops the stalest
            towns.Remove(t); towns.Add(t);
            int maxTowns = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("GossipMaxTowns", c, 0f, Web.NoBuiltIn)));
            while (towns.Count > maxTowns) towns.RemoveAt(0);
            if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn)
                Debug.Log(string.Format("[ConversationMode] Town talk: {0} +{1:0.##} at {2} (now {3:0.##}).", act, sev, loc, a.Weight));
        }

        // The record for a place, decayed to today. create = make one when missing.
        static TownRecord Find(string loc, bool create, SocialContext c)
        {
            if (loc == null) return null;
            TownRecord t = towns.Find(x => x.Loc == loc);
            int today = Social.Today();
            if (t == null)
            {
                if (!create) return null;
                t = new TownRecord { Loc = loc, Day = today };
                towns.Add(t);
                return t;
            }
            if (today > t.Day)
            {
                float keep = Mathf.Clamp01(Web.Sum("GossipDecay", c, 0f, Web.NoBuiltIn));
                float factor = Mathf.Pow(keep, Mathf.Min(today - t.Day, 365));
                float floor = Web.Sum("GossipForget", c, 0f, Web.NoBuiltIn);
                foreach (TownAct a in t.Acts) a.Weight *= factor;
                t.Acts.RemoveAll(a => a.Weight < floor);
                t.Day = today;
                if (t.Acts.Count == 0 && !create) { towns.Remove(t); return null; }
            }
            return t;
        }

        // ---------------- Reading (Web numbers) ----------------
        public static float Heat(SocialContext c)
        {
            TownRecord t = Find(TownKey(), false, c);
            float sum = 0f;
            if (t != null) foreach (TownAct a in t.Acts) sum += a.Weight;
            return sum;
        }

        // v0.86.9: roughly how many threats this town has heard of lately: each threat act's decayed weight over its severity.
        static readonly string[] ThreatActs = { "Intimidated", "IntimidateFailed", "IntimidateBrave" };
        public static float ThreatCount(SocialContext c)
        {
            float n = 0f;
            foreach (string k in ThreatActs)
            {
                float w = Act(c, k);
                if (w <= 0f) continue;
                float sev = Web.Sum("ActSeverity", c, 0f, Web.NoBuiltIn, null, -1, k);
                n += w / Mathf.Max(0.5f, sev);
            }
            return n;
        }

        public static float Act(SocialContext c, string kind)
        {
            float sum = 0f;
            foreach (string loc in new[] { TownKey(), RegionKey() })
            {
                TownRecord t = Find(loc, false, c);
                if (t == null) continue;
                TownAct a = t.Acts.Find(x => string.Equals(x.Kind, kind, StringComparison.OrdinalIgnoreCase));
                if (a != null) sum += a.Weight;
            }
            return sum;
        }

        // v0.76.1 system 9 (area opinion): the talk here split by [Sum:GossipValence] (Choice = act; +1 good, -1 bad): summed
        // weights of good and of bad acts (town + region-wide record) and the loudest act on each side.
        public static void Signed(SocialContext c, out float good, out float bad, out string topGood, out string topBad)
        {
            good = 0f; bad = 0f; topGood = null; topBad = null;
            float bestG = 0f, bestB = 0f;
            foreach (string loc in new[] { TownKey(), RegionKey() })
            {
                TownRecord t = Find(loc, false, c);
                if (t == null) continue;
                foreach (TownAct a in t.Acts)
                {
                    float v = Web.Sum("GossipValence", c, 0f, Web.NoBuiltIn, null, -1, a.Kind);
                    if (v > 0f) { good += a.Weight; if (a.Weight > bestG) { bestG = a.Weight; topGood = a.Kind; } }
                    else if (v < 0f) { bad += a.Weight; if (a.Weight > bestB) { bestB = a.Weight; topBad = a.Kind; } }
                }
            }
        }

        public static float Heard(SocialContext c)
        {
            if (c == null || Web.IsChild(c)) return 0f;
            return Heat(c) * Web.Sum("GossipReach", c, 0f, Web.NoBuiltIn);
        }
    }
}
