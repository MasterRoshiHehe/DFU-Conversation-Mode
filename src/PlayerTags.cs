// Conversation Mode - invisible player tags (v0.72.0, foundation system 4).
// 11 point scores (-100..100) of what the player is known for: Brawler, Bully, Generous, Briber, Peeper, Liar, Reliable,
// Charmer, Coward, Menace, Creep. Scored from the event stream (Events.cs, system 1) through Web.txt:
//   [List:EventTags] (Choice = event kind) -> which tags an event feeds; [Sum:TagPoints] (Choice = tag, own number Sev).
// Storage (user approved 2026-12-20):
//   GLOBAL true score per tag (what the player really did), updated at once.
//   HEARD copies per FACTION touched and per REGION touched: the event's points arrive there only when the news does
//   ([Sum:TagFactionDelayDays] ~1-2 days for the involved NPC's factions, [Sum:TagRegionDelayDays] ~1-2 weeks for the
//   region it happened in). No per-town and no per-NPC tag store. Spreading further (guild networks, neighbouring
//   regions, travel time) is the later ripple system.
//   Every score drifts [Sum:TagDriftPerWeek] (1) point per week toward 0.
// An NPC reads the stronger of its factions' and its region's heard copies (Web number Tag:<Name>, condition
// TagBand:<Name>:<Band>), and its archetype/faction decide admire or wary ([Sum:TagAttitude]) for a disposition nudge
// capped at [Sum:TagNudgeCap] (10) that also feeds the trust score. HIDDEN: nothing here is ever shown in the UI;
// values reach Player.log only with the tester log on. Saved in ImmersiveSaveData.Tags (a few hundred numbers at most).

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    [FullSerializer.fsObject("v1")]
    public class TagHeard
    {
        public int Id;            // faction id or region index
        public int Day;           // last drift day
        public List<float> V = new List<float>();
    }

    [FullSerializer.fsObject("v1")]
    public class TagNews
    {
        public int Due;           // in-game day the news arrives
        public int Faction;       // 0 = region news
        public int Region = -1;
        public int Tag;
        public float Pts;
        // v0.75.0 ripple ledger (L = 1): origin map pixel, event day, severity. Region = origin region, Faction 0 = townsfolk.
        public int L;
        public int Day;
        public int X, Y;
        public int Sev = 1;
    }

    [FullSerializer.fsObject("v1")]
    public class TagSave
    {
        public List<float> G = new List<float>();
        public int GDay;
        public List<TagHeard> Factions = new List<TagHeard>();
        public List<TagHeard> Regions = new List<TagHeard>();
        public List<TagNews> News = new List<TagNews>();
        public List<TagHeard> FactionRegions = new List<TagHeard>();   // v0.75.0: faction copies limited to one region (Id = faction*1000 + region)
    }

    public static class PlayerTags
    {
        public static readonly string[] Names = { "Brawler", "Bully", "Generous", "Briber", "Peeper", "Liar", "Reliable", "Charmer", "Coward", "Menace", "Creep" };
        public static bool On = true;   // Immersive > PlayerTags

        const int MaxNews = 400, MaxFactions = 80, MaxRegions = 64, MaxFactionRegions = 240;
        static readonly Dictionary<int, TagHeard> factionRegions = new Dictionary<int, TagHeard>();   // v0.75.0 ripple
        static float[] g = new float[Names.Length];
        static int gDay = -1;
        static readonly Dictionary<int, TagHeard> factions = new Dictionary<int, TagHeard>();
        static readonly Dictionary<int, TagHeard> regions = new Dictionary<int, TagHeard>();
        static readonly List<TagNews> news = new List<TagNews>();

        public static int Index(string name)
        {
            for (int i = 0; i < Names.Length; i++) if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // ---------------- Drift ----------------
        static float PerWeek()
        {
            float v = Web.Sum("TagDriftPerWeek", null, 0f, Web.NoBuiltIn);
            return float.IsNaN(v) || v < 0f ? 1f : v;
        }

        static void DriftValues(IList<float> v, ref int day, int today)
        {
            if (day < 0) { day = today; return; }
            int weeks = (today - day) / 7;
            if (weeks <= 0) return;
            float step = weeks * PerWeek();
            for (int i = 0; i < v.Count; i++)
                v[i] = v[i] > 0f ? Mathf.Max(0f, v[i] - step) : Mathf.Min(0f, v[i] + step);
            day += weeks * 7;
        }

        static void DriftGlobal(int today) { DriftValues(g, ref gDay, today); }

        static TagHeard Heard(Dictionary<int, TagHeard> d, int id, bool create, int today)
        {
            TagHeard h;
            if (!d.TryGetValue(id, out h))
            {
                if (!create) return null;
                h = new TagHeard { Id = id, Day = today };
                for (int i = 0; i < Names.Length; i++) h.V.Add(0f);
                d[id] = h;
            }
            while (h.V.Count < Names.Length) h.V.Add(0f);
            int day = h.Day;
            DriftValues(h.V, ref day, today);
            h.Day = day;
            return h;
        }

        // ---------------- News delivery ----------------
        static int deliveredDay = -1;
        static void Deliver(int today)
        {
            if (today == deliveredDay || news.Count == 0) { deliveredDay = today; return; }
            deliveredDay = today;
            int folded = 0;
            for (int i = news.Count - 1; i >= 0; i--)
            {
                TagNews n = news[i];
                if (n.L == 1)
                {
                    // v0.75.0 ripple: an item that has reached every place it can is folded into the settled copies
                    if (Ripple.FoldDay(n) > today) continue;
                    news.RemoveAt(i); folded++;
                    if (n.Tag < 0 || n.Tag >= Names.Length) continue;
                    float v = Drifted(n.Pts, n.Due, today);
                    if (Mathf.Abs(v) < 0.05f) continue;
                    HashSet<int> area = Ripple.Area(n);
                    if (n.Faction != 0 && area == null) Add(Heard(factions, n.Faction, true, today), n.Tag, v);
                    else if (n.Faction != 0) foreach (int r in area) Add(Heard(factionRegions, n.Faction * 1000 + r, true, today), n.Tag, v);
                    else if (area != null) foreach (int r in area) Add(Heard(regions, r, true, today), n.Tag, v);
                    continue;
                }
                if (n.Due > today) continue;
                news.RemoveAt(i);
                if (n.Tag < 0 || n.Tag >= Names.Length) continue;
                TagHeard h = n.Faction != 0 ? Heard(factions, n.Faction, true, today) : n.Region >= 0 ? Heard(regions, n.Region, true, today) : null;
                if (h != null) h.V[n.Tag] = Mathf.Clamp(h.V[n.Tag] + n.Pts, -100f, 100f);
            }
            if (folded > 0) Ripple.ledgerVersion++;
            Trim(factions, MaxFactions);
            Trim(regions, MaxRegions);
            Trim(factionRegions, MaxFactionRegions);
        }

        static void Add(TagHeard h, int t, float v) { if (h != null) h.V[t] = Mathf.Clamp(h.V[t] + v, -100f, 100f); }

        // A ledger item's points, drifted toward 0 from the day they arrived.
        static float Drifted(float pts, int arrived, int today)
        {
            if (today <= arrived) return pts;
            float step = ((today - arrived) / 7) * PerWeek();
            return pts > 0f ? Mathf.Max(0f, pts - step) : Mathf.Min(0f, pts + step);
        }

        // Too many copies: the faintest (smallest total) go first.
        static void Trim(Dictionary<int, TagHeard> d, int max)
        {
            if (d.Count <= max) return;
            List<TagHeard> all = new List<TagHeard>(d.Values);
            all.Sort((a, b) => Weight(a).CompareTo(Weight(b)));
            for (int i = 0; i < all.Count - max; i++) d.Remove(all[i].Id);
        }
        static float Weight(TagHeard h) { float s = 0f; foreach (float v in h.V) s += Mathf.Abs(v); return s; }

        static int Region()
        {
            try { return GameManager.Instance.PlayerGPS.CurrentRegionIndex; } catch { return -1; }
        }

        // ---------------- Scoring (called by Events.Record for every stored event) ----------------
        public static void Score(SocialContext c, string kind, int sev, Dictionary<string, float> vars, List<int> witnessFactions = null)
        {
            if (!On || c == null || string.IsNullOrEmpty(kind)) return;
            int today = Social.Today();
            Deliver(today);
            DriftGlobal(today);
            List<string> tags = Web.ListOnly("EventTags", c, null, -1, kind);
            if (tags == null || tags.Count == 0) return;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Sev", sev } };
            if (vars != null) foreach (var kv in vars) if (!v.ContainsKey(kv.Key)) v[kv.Key] = kv.Value;
            // the NPC's factions that pass news on ([List:TagNewsFactionTypes]: guilds, temples, courts... not provinces/people)
            List<string> types = Web.ListOnly("TagNewsFactionTypes", c);
            List<int> hear = new List<int>();
            for (int i = 0; i < c.FactionChain.Count; i++)
            {
                string tn = i < c.FactionTypes.Count ? ((FactionFile.FactionTypes)c.FactionTypes[i]).ToString() : "";
                if (types != null && types.Exists(t => string.Equals(t, tn, StringComparison.OrdinalIgnoreCase))) hear.Add(c.FactionChain[i]);
            }
            // v0.76.0 system 8: the witnesses' factions carry the news too (same delay and travel rules)
            if (witnessFactions != null && types != null)
                foreach (int wf in witnessFactions)
                {
                    if (hear.Contains(wf)) continue;
                    FactionFile.FactionData d;
                    if (!GameManager.Instance.PlayerEntity.FactionData.GetFactionData(wf, out d) || d.id == 0) continue;
                    string tn = ((FactionFile.FactionTypes)d.type).ToString();
                    if (types.Exists(t => string.Equals(t, tn, StringComparison.OrdinalIgnoreCase))) hear.Add(wf);
                }
            int region = Region();
            int ox, oy, orr; Ripple.Here(out ox, out oy, out orr);
            uint seed = SpeechVoice.Hash("tag|" + kind + "|" + today + "|" + (c.Npc != null ? c.Npc.Key : "?") + "|" + news.Count);
            var dv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Roll", (seed % 1000u) / 1000f }, { "Sev", sev } };
            int fDelay = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("TagFactionDelayDays", c, 0f, Web.NoBuiltIn, dv)));
            int rDelay = Mathf.Max(0, Mathf.RoundToInt(Web.Sum("TagRegionDelayDays", c, 0f, Web.NoBuiltIn, dv)));
            var why = new System.Text.StringBuilder();
            foreach (string tag in tags)
            {
                int t = Index(tag);
                if (t < 0) continue;
                float pts = Web.Sum("TagPoints", c, 0f, Web.NoBuiltIn, v, null, -1, Names[t]);
                if (float.IsNaN(pts) || pts == 0f) continue;
                g[t] = Mathf.Clamp(g[t] + pts, -100f, 100f);
                // v0.75.0 ripple: ledger items (origin, severity); merged per origin region + faction + week + tag + severity
                if (region >= 0)
                {
                    foreach (int f in hear) AddNews(f, region, today, today + fDelay, ox, oy, sev, t, pts);
                    AddNews(0, region, today, today + rDelay, ox, oy, sev, t, pts);
                }
                why.Append(" " + Names[t] + " +" + pts.ToString("0.#") + " (" + g[t].ToString("0.#") + ")");
            }
            int cap = Mathf.RoundToInt(Web.Sum("RippleLedgerCap", c, 0f, Web.NoBuiltIn));
            if (cap < 50) cap = MaxNews;
            while (news.Count > cap) { FoldNow(news[0], today); news.RemoveAt(0); }   // oldest news folded early
            Ripple.ledgerVersion++;
            if (why.Length > 0 && ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn)
                Debug.Log("[ConversationMode] Tags: " + kind + " sev " + sev + ":" + why + "; news to " + hear.Count + " faction(s) in " + fDelay + " d, region " + region + " in " + rDelay + " d.");
        }

        static void AddNews(int faction, int region, int day, int due, int x, int y, int sev, int t, float pts)
        {
            int week = day / 7;
            foreach (TagNews n in news)
                if (n.L == 1 && n.Faction == faction && n.Region == region && n.Day / 7 == week && n.Tag == t && n.Sev == sev)
                {
                    n.Pts = Mathf.Clamp(n.Pts + pts, -100f, 100f);
                    return;
                }
            news.Add(new TagNews { L = 1, Faction = faction, Region = region, Day = day, Due = due, X = x, Y = y, Sev = Mathf.Clamp(sev, 1, 3), Tag = t, Pts = pts });
        }

        // Ledger over its cap: the oldest item is settled where it has surely arrived (its own region / faction-in-region).
        static void FoldNow(TagNews n, int today)
        {
            if (n.L != 1 || n.Tag < 0 || n.Tag >= Names.Length) return;
            float v = Drifted(n.Pts, n.Due, today);
            if (Mathf.Abs(v) < 0.05f) return;
            if (n.Faction != 0) Add(Heard(factionRegions, n.Faction * 1000 + n.Region, true, today), n.Tag, v);
            else Add(Heard(regions, n.Region, true, today), n.Tag, v);
        }

        // v0.75.0 ripple: has severity 3 news (any tag) arrived where the player stands (townsfolk or this NPC's networks)?
        public static bool SevereArrived(SocialContext c)
        {
            int today = Social.Today(), px, py, pr;
            if (!Ripple.Here(out px, out py, out pr)) return false;
            foreach (TagNews n in news)
            {
                if (n.L != 1 || n.Sev < 3) continue;
                if (n.Faction != 0 && (c == null || !c.FactionChain.Contains(n.Faction))) continue;
                if (Ripple.Reaches(n, pr) && Ripple.Arrival(n) <= today) return true;
            }
            return false;
        }

        // ---------------- Reading ----------------
        public static float True(int t)
        {
            if (t < 0 || t >= Names.Length) return 0f;
            DriftGlobal(Social.Today());
            return g[t];
        }

        // What this NPC has heard: the stronger of its factions' and its region's copies.
        // v0.75.0 ripple: each channel = its settled copies + every ledger item that has ARRIVED where the player stands
        // (reach by severity, slow-traveller speed). Faction channel: the faction copy + its copy for this region; townsfolk:
        // the region copy. Cached per NPC, day, map pixel and ledger version (computed only when NPCs are met).
        public static float HeardBy(SocialContext c, int t)
        {
            if (!On || c == null || t < 0 || t >= Names.Length) return 0f;
            int today = Social.Today();
            Deliver(today);
            float[] view; string key;
            if (!Ripple.TryView(c, out view, out key)) { view = View(c, today); Ripple.Store(key, view); }
            return view[t];
        }

        static float[] View(SocialContext c, int today)
        {
            var best = new float[Names.Length];
            int px, py, r;
            Ripple.Here(out px, out py, out r);
            var arrivedOk = new Dictionary<TagNews, bool>();
            Func<TagNews, bool> arrived = n =>
            {
                bool ok;
                if (!arrivedOk.TryGetValue(n, out ok)) { ok = r >= 0 && Ripple.Reaches(n, r) && Ripple.Arrival(n) <= today; arrivedOk[n] = ok; }
                return ok;
            };
            var ch = new float[Names.Length];
            foreach (int f in c.FactionChain)
            {
                Array.Clear(ch, 0, ch.Length);
                TagHeard h = Heard(factions, f, false, today);
                if (h != null) for (int t = 0; t < ch.Length; t++) ch[t] += h.V[t];
                if (r >= 0) { h = Heard(factionRegions, f * 1000 + r, false, today); if (h != null) for (int t = 0; t < ch.Length; t++) ch[t] += h.V[t]; }
                foreach (TagNews n in news)
                    if (n.L == 1 && n.Faction == f && n.Tag >= 0 && n.Tag < ch.Length && arrived(n)) ch[n.Tag] += Drifted(n.Pts, Ripple.Arrival(n), today);
                for (int t = 0; t < ch.Length; t++) { float v = Mathf.Clamp(ch[t], -100f, 100f); if (Mathf.Abs(v) > Mathf.Abs(best[t])) best[t] = v; }
            }
            if (r >= 0)
            {
                Array.Clear(ch, 0, ch.Length);
                TagHeard h = Heard(regions, r, false, today);
                if (h != null) for (int t = 0; t < ch.Length; t++) ch[t] += h.V[t];
                foreach (TagNews n in news)
                    if (n.L == 1 && n.Faction == 0 && n.Tag >= 0 && n.Tag < ch.Length && arrived(n)) ch[n.Tag] += Drifted(n.Pts, Ripple.Arrival(n), today);
                for (int t = 0; t < ch.Length; t++) { float v = Mathf.Clamp(ch[t], -100f, 100f); if (Mathf.Abs(v) > Mathf.Abs(best[t])) best[t] = v; }
            }
            return best;
        }

        public static string Band(SocialContext c, float score)
        {
            return Web.First("TagBand", c, null, -1, null, new Dictionary<string, float> { { "Score", score } }) ?? "None";
        }

        // Disposition nudge from what the NPC heard: sum of score/100 x attitude (-1 wary .. +1 admire) x cap, clamped.
        public static int Nudge(SocialContext c)
        {
            if (!On || c == null) return 0;
            float cap = Web.Sum("TagNudgeCap", c, 0f, Web.NoBuiltIn);
            if (float.IsNaN(cap) || cap <= 0f) return 0;
            float sum = 0f;
            for (int t = 0; t < Names.Length; t++)
            {
                float s = HeardBy(c, t);
                if (s == 0f) continue;
                float att = Web.Sum("TagAttitude", c, 0f, Web.NoBuiltIn, null, null, -1, Names[t]);
                if (!float.IsNaN(att)) sum += s / 100f * Mathf.Clamp(att, -1f, 1f) * cap;
            }
            return Mathf.RoundToInt(Mathf.Clamp(sum, -cap, cap));
        }

        // Tester log only ([Test] Web player): true and heard scores.
        public static string Describe(SocialContext c)
        {
            var sb = new System.Text.StringBuilder("tags");
            for (int t = 0; t < Names.Length; t++)
            {
                float tr = True(t), hd = HeardBy(c, t);
                if (tr != 0f || hd != 0f) sb.Append(" " + Names[t] + " " + tr.ToString("0") + "/" + hd.ToString("0"));
            }
            sb.Append(", nudge " + Nudge(c) + ", news pending " + news.Count);
            return sb.ToString();
        }

        // ---------------- Save ----------------
        public static TagSave Export()
        {
            var s = new TagSave { GDay = gDay };
            s.G.AddRange(g);
            s.Factions.AddRange(factions.Values);
            s.Regions.AddRange(regions.Values);
            s.News.AddRange(news);
            s.FactionRegions.AddRange(factionRegions.Values);
            return s;
        }

        public static void Import(TagSave s)
        {
            g = new float[Names.Length]; gDay = -1; factions.Clear(); regions.Clear(); news.Clear(); factionRegions.Clear(); deliveredDay = -1;
            Ripple.ledgerVersion++; Ripple.ResetCache();
            if (s == null) return;
            if (s.G != null) for (int i = 0; i < s.G.Count && i < g.Length; i++) g[i] = Mathf.Clamp(s.G[i], -100f, 100f);
            gDay = s.GDay;
            if (s.Factions != null) foreach (var h in s.Factions) if (h != null) factions[h.Id] = h;
            if (s.Regions != null) foreach (var h in s.Regions) if (h != null) regions[h.Id] = h;
            if (s.News != null) foreach (var n in s.News) if (n != null) news.Add(n);
            if (s.FactionRegions != null) foreach (var h in s.FactionRegions) if (h != null) factionRegions[h.Id] = h;
        }

        // ---------------- Self-test (scratch state, restored) ----------------
        public static string TestRun()
        {
            TagSave keep = Export();
            List<string> bad = new List<string>();
            try
            {
                Import(null);
                // drift: 20 points, 3 weeks later -> 17 (1/week default)
                var v = new List<float> { 20f, -5f };
                int day = 100;
                DriftValues(v, ref day, 121);
                if (Mathf.Abs(v[0] - (20f - 3f * PerWeek())) > 0.01f || day != 121) bad.Add("drift");
                if (v[1] > 0f) bad.Add("driftNeg");
                // news: heard copy only after it is due
                int today = Social.Today();
                news.Add(new TagNews { Due = today + 2, Faction = 41, Tag = 0, Pts = 8f });
                news.Add(new TagNews { Due = today, Region = 17, Tag = 9, Pts = 4f });
                deliveredDay = -1; Deliver(today);
                if (factions.ContainsKey(41)) bad.Add("earlyNews");
                if (!regions.ContainsKey(17) || Mathf.Abs(regions[17].V[9] - 4f) > 0.01f) bad.Add("regionNews");
                deliveredDay = -1; Deliver(today + 2);
                if (!factions.ContainsKey(41) || Mathf.Abs(factions[41].V[0] - 8f) > 0.01f) bad.Add("factionNews");
                // round trip
                g[2] = 12f;
                TagSave s = Export();
                Import(s);
                if (Mathf.Abs(g[2] - 12f) > 0.01f || !factions.ContainsKey(41) || !regions.ContainsKey(17)) bad.Add("roundtrip");
                if (Index("Creep") != 10 || Index("nope") != -1) bad.Add("index");
                // v0.75.0 ripple ledger: merging, arrival where the player stands, reach, folding
                Import(null);
                int px, py, pr;
                if (Ripple.Here(out px, out py, out pr) && pr >= 0)
                {
                    AddNews(41, pr, today, today, px, py, 1, 0, 4f);
                    AddNews(41, pr, today, today, px, py, 1, 0, 3f);
                    if (news.Count != 1 || Mathf.Abs(news[0].Pts - 7f) > 0.01f) bad.Add("ledgerMerge");
                    var tc = new SocialContext(); tc.FactionChain.Add(41);
                    Ripple.ledgerVersion++;
                    if (Mathf.Abs(View(tc, today)[0] - 7f) > 0.01f) bad.Add("ledgerArrived");
                    news[0].Due = today + 1; Ripple.ledgerVersion++;
                    if (Mathf.Abs(View(tc, today)[0]) > 0.01f) bad.Add("ledgerEarly");
                    news[0].Due = today; news[0].Region = -5; Ripple.ledgerVersion++;
                    if (Mathf.Abs(View(tc, today)[0]) > 0.01f) bad.Add("ledgerReach");
                    var other = new SocialContext(); other.FactionChain.Add(42);
                    news[0].Region = pr; Ripple.ledgerVersion++;
                    if (Mathf.Abs(View(other, today)[0]) > 0.01f) bad.Add("ledgerFaction");
                    if (Ripple.FoldDay(news[0]) < news[0].Due) bad.Add("foldDay");
                    // townsfolk item: any NPC here hears it once it arrived
                    AddNews(0, pr, today, today, px, py, 2, 9, 5f); Ripple.ledgerVersion++;
                    if (Mathf.Abs(View(other, today)[9] - 5f) > 0.01f) bad.Add("ledgerTown");
                    // folding settles a "Region" item into the faction-in-region copy
                    TagNews fn = news[0]; fn.Due = today - 500; fn.Pts = 100f; deliveredDay = -1; Deliver(today);
                    if (news.Contains(fn) || !factionRegions.ContainsKey(41 * 1000 + pr)) bad.Add("fold");
                }
            }
            catch (Exception e) { bad.Add("exception " + e.Message); }
            finally { Import(keep); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }
    }
}
