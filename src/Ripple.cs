// Conversation Mode - the ripple: how news of the player spreads (v0.75.0; user GO 2026-12-20 04:23, spec
// research/foundations/07-ripple.md, all 5 decisions "yes").
//
// LEDGER: the News queue PlayerTags already saves (TagSave.News, 0.72.0) is the ledger; no second queue. A ledger item
// (TagNews.L = 1) holds the origin (map pixel + region), the day, severity, the channel delay (Due), one tag and its points,
// and either a faction (guild/temple/court network) or 0 (the townsfolk). Items merge per origin region + faction + week
// + tag + severity, so a spree is one item.
// REACH (Web): network [First:RippleNetworkReach] (1 same region, 2 + neighbouring regions, 3 every branch);
//   townsfolk [First:RippleTownReach] (1-2 own region, 3 + neighbours, [Sum:RippleRegionHops] hops).
// SPEED: arrival at the place where the player meets an NPC = Due + the engine's own travel time from the origin pixel at
//   its SLOWEST settings (TravelTimeCalculator: cautious, camping, no ship, no horse, no cart) x [Sum:RippleSpeedFactor],
//   floored at 1.0 in code (never faster than a slow traveller). Computed only at meeting time, cached in memory per pixel pair.
// FOLDING: once an item has reached everywhere it can (Due + the slowest travel to the farthest corner of its reach area),
//   it is added to the settled copies (faction copy for "All", faction-in-region copies / region copies otherwise) and dropped.
// NEIGHBOURS: [List:RegionNeighbours] (Choice = region name, value = neighbour name) wins for any region it lists; other
//   regions use the table generated once per session from the world map's region data (MapsFile.GetPoliticIndex, i.e.
//   POLITIC.PAK plus any region mod's changes: land pixels of two regions touching). The generated table is written to
//   Player.log in Web.txt form with the tester log on, so it can be pasted in and edited.
// CHILD MARK: when the player meets a child, what has reached that child's location (scary tags [List:ChildWarnTags], any
//   severity 3 news) gives a level ([Sum:ChildWarnLevel]); the child rolls [Sum:ChildWarnChance] once per worse level.
//   Marked children get [Sum:ChildWarnDisposition] and wary lines ([Child:Warned:<Greet|Refuse|Deflect|Idle>(:<Why>)]).
//   The mark fades after the news has stayed below that level [Sum:ChildWarnFadeDays], and slowly with gentle deeds
//   ([List:ChildWarnLiftKinds], [Sum:ChildWarnLift]). Stored only for children met, in GameMemory (rows "Warn").
// Good news (Generous, Reliable, Charmer) uses the same rules. Hidden values: never in the UI; logs behind the tester log.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallConnect.Utility;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class Ripple
    {
        static bool Log { get { return ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn; } }

        // ---------------- Where the player is (= where the NPC met stands) ----------------
        public static bool Here(out int x, out int y, out int region)
        {
            x = y = 0; region = -1;
            try
            {
                PlayerGPS gps = GameManager.Instance.PlayerGPS;
                if (gps == null) return false;
                DFPosition p = gps.CurrentMapPixel;
                x = p.X; y = p.Y; region = gps.CurrentRegionIndex;
                return true;
            }
            catch { return false; }
        }

        // ---------------- Region map (generated once per session) ----------------
        static Dictionary<int, HashSet<int>> genNeighbours;
        static Dictionary<int, RectInt> bbox;
        static bool mapTried;

        public static void EnsureMap()
        {
            if (mapTried) return;
            mapTried = true;
            try
            {
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                MapsFile mf = DaggerfallUnity.Instance.ContentReader.MapFileReader;
                genNeighbours = new Dictionary<int, HashSet<int>>();
                var minX = new Dictionary<int, int>(); var minY = new Dictionary<int, int>(); var maxX = new Dictionary<int, int>(); var maxY = new Dictionary<int, int>();
                int w = MapsFile.MaxMapPixelX, h = MapsFile.MaxMapPixelY;
                int[] prevRow = new int[w];
                for (int y = 0; y < h; y++)
                {
                    int left = -1;
                    for (int x = 0; x < w; x++)
                    {
                        int v = mf.GetPoliticIndex(x, y);
                        int r = v >= 128 ? v - 128 : -1;   // 64 = ocean; land = 128 + region
                        if (r >= 0)
                        {
                            int a;
                            if (!minX.TryGetValue(r, out a) || x < a) minX[r] = x;
                            if (!minY.TryGetValue(r, out a) || y < a) minY[r] = y;
                            if (!maxX.TryGetValue(r, out a) || x > a) maxX[r] = x;
                            if (!maxY.TryGetValue(r, out a) || y > a) maxY[r] = y;
                            if (left >= 0 && left != r) Link(left, r);
                            if (y > 0 && prevRow[x] >= 0 && prevRow[x] != r) Link(prevRow[x], r);
                        }
                        prevRow[x] = r;
                        left = r;
                    }
                }
                bbox = new Dictionary<int, RectInt>();
                foreach (var kv in minX) bbox[kv.Key] = new RectInt(kv.Value, minY[kv.Key], maxX[kv.Key] - kv.Value, maxY[kv.Key] - minY[kv.Key]);
                Debug.Log(string.Format("[ConversationMode] Ripple: region map read ({0} regions, {1:0} ms).", bbox.Count, t0.Elapsed.TotalMilliseconds));
                if (Log) LogTable();
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Ripple: region map not readable: " + e.Message); genNeighbours = null; bbox = null; }
        }

        static void Link(int a, int b)
        {
            HashSet<int> s;
            if (!genNeighbours.TryGetValue(a, out s)) { s = new HashSet<int>(); genNeighbours[a] = s; }
            s.Add(b);
            if (!genNeighbours.TryGetValue(b, out s)) { s = new HashSet<int>(); genNeighbours[b] = s; }
            s.Add(a);
        }

        public static string RegionName(int r)
        {
            try { return r >= 0 && r < MapsFile.RegionNames.Length ? MapsFile.RegionNames[r] : null; } catch { return null; }
        }

        static int RegionIndex(string name)
        {
            try { for (int i = 0; i < MapsFile.RegionNames.Length; i++) if (string.Equals(MapsFile.RegionNames[i], name, StringComparison.OrdinalIgnoreCase)) return i; } catch { }
            return -1;
        }

        static void LogTable()
        {
            var sb = new System.Text.StringBuilder("[ConversationMode] Ripple: generated neighbour table (paste into Web.txt [List:RegionNeighbours] to edit):\n[List:RegionNeighbours]\n");
            var keys = new List<int>(genNeighbours.Keys); keys.Sort();
            foreach (int r in keys)
            {
                var ns = new List<int>(genNeighbours[r]); ns.Sort();
                foreach (int n in ns) sb.Append("Choice:").Append(RegionName(r)).Append(" = ").Append(RegionName(n)).Append('\n');
            }
            Debug.Log(sb.ToString());
        }

        // Neighbours of a region: Web.txt rows if it lists any for this region, else the generated table.
        public static List<int> Neighbours(int region)
        {
            var o = new List<int>();
            string name = RegionName(region);
            if (name == null) return o;
            List<string> web = Web.ListOnly("RegionNeighbours", null, null, -1, name);
            if (web != null && web.Count > 0)
            {
                foreach (string n in web) { int i = RegionIndex(n.Trim()); if (i >= 0 && i != region && !o.Contains(i)) o.Add(i); }
                return o;
            }
            EnsureMap();
            HashSet<int> s;
            if (genNeighbours != null && genNeighbours.TryGetValue(region, out s)) o.AddRange(s);
            return o;
        }

        // Regions within `hops` neighbour steps (the region itself included).
        public static HashSet<int> Within(int region, int hops)
        {
            var seen = new HashSet<int> { region };
            var frontier = new List<int> { region };
            for (int h = 0; h < hops && frontier.Count > 0; h++)
            {
                var next = new List<int>();
                foreach (int r in frontier) foreach (int n in Neighbours(r)) if (seen.Add(n)) next.Add(n);
                frontier = next;
            }
            return seen;
        }

        // ---------------- Reach ----------------
        // "Region" | "Neighbours" | "All" for an item (network = faction item, else townsfolk).
        public static string Reach(TagNews n)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Sev", n.Sev } };
            return Web.First(n.Faction != 0 ? "RippleNetworkReach" : "RippleTownReach", null, null, -1, null, v) ?? "Region";
        }

        static int Hops(TagNews n)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Sev", n.Sev }, { "Network", n.Faction != 0 ? 1 : 0 } };
            return Mathf.Max(1, Mathf.RoundToInt(Web.Sum("RippleRegionHops", null, 0f, Web.NoBuiltIn, v)));
        }

        // The regions an item can reach (null = everywhere).
        public static HashSet<int> Area(TagNews n)
        {
            string reach = Reach(n);
            if (reach == "All") return null;
            if (reach == "Neighbours") return Within(n.Region, Hops(n));
            return new HashSet<int> { n.Region };
        }

        public static bool Reaches(TagNews n, int region)
        {
            HashSet<int> a = Area(n);
            return a == null || a.Contains(region);
        }

        // ---------------- Speed ----------------
        public static float SpeedFactor()
        {
            float f = Web.Sum("RippleSpeedFactor", null, 0f, Web.NoBuiltIn);
            return float.IsNaN(f) || f < 1f ? 1f : f;   // never faster than a slow traveller
        }

        static readonly Dictionary<long, float> travelCache = new Dictionary<long, float>();
        internal static void ResetCache() { travelCache.Clear(); viewCache.Clear(); }

        // Slowest overland days from the player's current pixel to (x, y): the engine's travel map calculator, on foot,
        // cautious, camping out, no ship (sea pixels at the slow swimming/rowing rate), no horse, no cart.
        public static float TravelDays(int x, int y)
        {
            int px, py, pr;
            if (!Here(out px, out py, out pr)) return 0f;
            if (px == x && py == y) return 0f;
            long key = ((long)x << 48) | ((long)y << 32) | ((long)px << 16) | (long)py;
            float d;
            if (travelCache.TryGetValue(key, out d)) return d;
            try
            {
                int minutes = new DaggerfallWorkshop.Game.Utility.TravelTimeCalculator().CalculateTravelTime(new DFPosition(x, y), true, false, false, false, false);
                d = Mathf.Max(0, minutes) / 1440f;
            }
            catch { d = 0f; }
            if (travelCache.Count > 512) travelCache.Clear();
            travelCache[key] = d;
            return d;
        }

        public static int Arrival(TagNews n)
        {
            return n.Due + Mathf.CeilToInt(TravelDays(n.X, n.Y) * SpeedFactor());
        }

        // The day an item has reached every place it can: Due + the slowest travel (sea rate, the worst case) to the farthest
        // corner of its reach area.
        public const float SlowestMinutesPerPixel = 255f * 300f / 256f;   // TravelTimeCalculator: ocean, camping, cautious
        public static int FoldDay(TagNews n)
        {
            HashSet<int> a = Area(n);
            int x0 = 0, y0 = 0, x1 = MapsFile.MaxMapPixelX - 1, y1 = MapsFile.MaxMapPixelY - 1;
            if (a != null)
            {
                EnsureMap();
                bool any = false;
                foreach (int r in a)
                {
                    RectInt b;
                    if (bbox == null || !bbox.TryGetValue(r, out b)) continue;
                    if (!any) { x0 = b.xMin; y0 = b.yMin; x1 = b.xMax; y1 = b.yMax; any = true; }
                    else { x0 = Mathf.Min(x0, b.xMin); y0 = Mathf.Min(y0, b.yMin); x1 = Mathf.Max(x1, b.xMax); y1 = Mathf.Max(y1, b.yMax); }
                }
            }
            int dx = Mathf.Max(Mathf.Abs(n.X - x0), Mathf.Abs(n.X - x1)), dy = Mathf.Max(Mathf.Abs(n.Y - y0), Mathf.Abs(n.Y - y1));
            float days = Mathf.Max(dx, dy) * SlowestMinutesPerPixel / 1440f;
            return n.Due + Mathf.CeilToInt(days * SpeedFactor());
        }

        // ---------------- The NPC's view (cached per NPC, day, pixel and ledger version) ----------------
        static readonly Dictionary<string, float[]> viewCache = new Dictionary<string, float[]>();
        internal static int ledgerVersion;

        internal static bool TryView(SocialContext c, out float[] v, out string key)
        {
            int px, py, pr; Here(out px, out py, out pr);
            key = (NpcKeyOf(c) ?? "?") + "|" + Social.Today() + "|" + px + "," + py + "|" + ledgerVersion;
            return viewCache.TryGetValue(key, out v);
        }
        internal static void Store(string key, float[] v) { if (viewCache.Count > 64) viewCache.Clear(); viewCache[key] = v; }

        // ---------------- Child mark ----------------
        // id -> { level rolled at, marked 0/1, day marked, why (tag index, 99 = severe), below-since day (-1), lift x100 }
        internal static readonly Dictionary<string, int[]> marks = new Dictionary<string, int[]>();
        const int Severe = 99;

        // v0.77.17 (CM Auto Test run 3): on a first meeting the greeting runs before the NPC has a record, so the id comes from
        // the talk's record key (the same key the record gets moments later); before, a child met for the first time was never checked.
        // (Same fallback for the view cache above: record-less first meetings all shared the key "?" there.)
        static string NpcKeyOf(SocialContext c)
        {
            if (c == null) return null;
            if (c.Npc != null) return c.Npc.Key;
            string k = null;
            try { if (c.Tm != null) k = Social.RecordKey(c.Tm); } catch { }
            return string.IsNullOrEmpty(k) ? null : k;
        }
        static string ChildId(SocialContext c) { string k = NpcKeyOf(c); return k == null ? null : Events.Id(k); }

        // What has reached this child's location: the strongest scary tag and whether severity 3 news arrived.
        static int Level(SocialContext c, out int why)
        {
            why = -1;
            float scary = 0f;
            List<string> tags = Web.ListOnly("ChildWarnTags", null);
            if (tags != null)
                foreach (string tg in tags)
                {
                    int t = PlayerTags.Index(tg);
                    if (t < 0) continue;
                    float h = PlayerTags.HeardBy(c, t);
                    if (h > scary) { scary = h; why = t; }
                }
            float good = Mathf.Max(0f, Mathf.Max(PlayerTags.HeardBy(c, PlayerTags.Index("Generous")), PlayerTags.HeardBy(c, PlayerTags.Index("Reliable"))));
            bool severe = PlayerTags.SevereArrived(c);
            if (severe && why < 0) why = Severe;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Scary", scary }, { "Good", good }, { "Severe", severe ? 1 : 0 } };
            int lv = Mathf.Clamp(Mathf.RoundToInt(Web.Sum("ChildWarnLevel", c, 0f, Web.NoBuiltIn, v)), 0, 9);
            if (severe && lv >= 1 && (why < 0 || scary < 15f)) why = Severe;
            return lv;
        }

        // Called when the player meets a child (greeting). Updates the child's mark; true = warned.
        public static bool CheckChild(SocialContext c)
        {
            if (!PlayerTags.On || c == null || !Web.IsChild(c)) return false;
            try
            {
                string id = ChildId(c);
                if (id == null) return false;
                int today = Social.Today(), why;
                int lv = Level(c, out why);
                int[] m;
                if (!marks.TryGetValue(id, out m)) { m = new[] { 0, 0, 0, Severe, -1, 0 }; if (lv <= 0) return false; marks[id] = m; }
                if (lv > m[0])
                {
                    // the news got worse: one roll at this level
                    var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Level", lv } };
                    float chance = Web.Sum("ChildWarnChance", c, 0f, Web.NoBuiltIn, v);
                    float roll = SocialActs.Seeded("warn|" + id, lv, 7);
                    m[0] = lv; m[4] = -1;
                    if (roll < chance) { m[1] = 1; m[2] = today; m[3] = why; m[5] = 0; }
                    if (Log) Debug.Log(string.Format("[ConversationMode] Ripple: child {0} news level {1}: chance {2:0.00} roll {3:0.00} -> {4}.", id, lv, chance, roll, m[1] == 1 ? "warned" : "not warned"));
                }
                else if (m[1] == 1 && lv < m[0])
                {
                    // the news faded below the level it was warned at: the mark lifts after [Sum:ChildWarnFadeDays]
                    if (m[4] < 0) m[4] = today;
                    int fade = Mathf.RoundToInt(Web.Sum("ChildWarnFadeDays", c, 0f, Web.NoBuiltIn));
                    if (today - m[4] >= fade) { m[1] = 0; m[0] = lv; m[4] = -1; if (Log) Debug.Log("[ConversationMode] Ripple: child " + id + " mark faded."); }
                }
                else m[4] = -1;
                return m[1] == 1;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Ripple: child check failed: " + e.Message); return false; }
        }

        // v0.76.0 system 8 (user 04:49, Q5): a child who SAW the player's violence is warned at once, no parent needed.
        // Level [Sum:ChildWarnSeenLevel] (var Severity); why = the act's first [List:EventTags] tag that is a [List:ChildWarnTags]
        // tag (Severe for severity 3). It fades like any mark once the news around the child is lower ([Sum:ChildWarnFadeDays]).
        public static void MarkSeen(SocialContext c, string kind, int sev)
        {
            if (!PlayerTags.On || c == null || c.Npc == null || !Web.IsChild(c)) return;
            string id = ChildId(c);
            if (id == null) return;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Severity", sev } };
            int lv = Mathf.Clamp(Mathf.RoundToInt(Web.Sum("ChildWarnSeenLevel", c, 0f, Web.NoBuiltIn, v, null, -1, kind)), 0, 9);
            if (lv <= 0) return;
            int why = sev >= 3 ? Severe : -1;
            if (why < 0)
            {
                List<string> scary = Web.ListOnly("ChildWarnTags", null);
                List<string> tags = Web.ListOnly("EventTags", null, null, -1, kind);   // the act's tags (the witness is not its target)
                if (tags != null && scary != null)
                    foreach (string t in tags)
                        if (scary.Exists(s => string.Equals(s, t, StringComparison.OrdinalIgnoreCase))) { why = PlayerTags.Index(t); break; }
                if (why < 0) why = Severe;
            }
            int[] m;
            if (!marks.TryGetValue(id, out m)) { m = new[] { 0, 0, 0, Severe, -1, 0 }; marks[id] = m; }
            m[0] = Mathf.Max(m[0], lv); m[1] = 1; m[2] = Social.Today(); m[3] = why; m[4] = -1; m[5] = 0;
            if (Log) Debug.Log("[ConversationMode] Ripple: child " + id + " saw " + kind + " and is warned at once (level " + m[0] + ").");
        }

        internal static bool TestMarkSeen()
        {
            var c = new SocialContext { Npc = new SocialNpcRecord { Key = "TEST|childwitness" } };
            c.FactionChain.Add(514);
            string id = ChildId(c);
            bool had = marks.ContainsKey(id);
            try
            {
                MarkSeen(c, "StruckNpc", 2);
                return !PlayerTags.On || (Warned(c) && marks[id][0] >= 1);
            }
            finally { if (!had) marks.Remove(id); }
        }

        public static bool Warned(SocialContext c)
        {
            string id = ChildId(c);
            int[] m;
            return id != null && marks.TryGetValue(id, out m) && m[1] == 1;
        }

        static string WhyWord(SocialContext c)
        {
            int[] m; string id = ChildId(c);
            if (id == null || !marks.TryGetValue(id, out m)) return null;
            return m[3] == Severe ? "Severe" : m[3] >= 0 && m[3] < PlayerTags.Names.Length ? PlayerTags.Names[m[3]] : null;
        }

        // Gentle deeds with a marked child slowly lift its mark (Events.Record).
        public static void OnChildEvent(SocialContext c, string kind)
        {
            if (c == null || !Web.IsChild(c)) return;
            string id = ChildId(c);
            int[] m;
            if (id == null || !marks.TryGetValue(id, out m) || m[1] == 0) return;
            List<string> ok = Web.ListOnly("ChildWarnLiftKinds", null);
            if (ok == null || !ok.Exists(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase))) return;
            float lift = Web.Sum("ChildWarnLift", c, 0f, Web.NoBuiltIn, null, null, -1, kind);
            m[5] += Mathf.RoundToInt(lift * 100f);
            if (m[5] >= 100) { m[1] = 0; m[5] = 0; if (Log) Debug.Log("[ConversationMode] Ripple: child " + id + " mark lifted by kindness."); }
        }

        public static int Disposition(SocialContext c)
        {
            if (!Warned(c)) return 0;
            int[] m; marks.TryGetValue(ChildId(c), out m);
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Level", m != null ? m[0] : 1 } };
            return Mathf.RoundToInt(Web.Sum("ChildWarnDisposition", c, 0f, Web.NoBuiltIn, v));
        }

        // A wary line for a warned child, or null. part = Greet | Refuse | Deflect | Idle.
        public static string Line(SocialContext c, string part)
        {
            if (!Warned(c)) return null;
            string why = WhyWord(c);
            var keys = new List<string>();
            if (why != null) keys.Add("Child:Warned:" + part + ":" + why);
            keys.Add("Child:Warned:" + part);
            return ContextualResponses.FindKeys(c, keys, null);
        }

        public static string Line(TalkManager tm, string part)
        {
            try
            {
                SocialNpcRecord r = Social.Record(tm, false);
                if (r == null) return null;
                SocialContext c = Social.Current != null && Social.Current.Npc == r ? Social.Current : null;
                if (c == null) { c = new SocialContext { Tm = tm, Npc = r }; Social.FillContext(c, tm); }
                if (!Web.IsChild(c)) return null;
                CheckChild(c);
                return Line(c, part);
            }
            catch { return null; }
        }

        // GameMemory rows "Warn": N = child id, D = day marked, S = "level,marked,why,belowSince,lift".
        internal static void Export(List<DayMark> o)
        {
            int n = 0;
            foreach (var kv in marks)
            {
                if (n++ >= 600) break;
                int[] m = kv.Value;
                o.Add(new DayMark { K = "Warn", N = kv.Key, D = m[2], S = m[0] + "," + m[1] + "," + m[3] + "," + m[4] + "," + m[5] });
            }
        }

        internal static bool Import(DayMark d)
        {
            if (d.K != "Warn" || string.IsNullOrEmpty(d.S)) return false;
            string[] p = d.S.Split(',');
            if (p.Length < 5) return false;
            int[] m = new int[6];
            int.TryParse(p[0], out m[0]); int.TryParse(p[1], out m[1]); m[2] = d.D; int.TryParse(p[2], out m[3]); int.TryParse(p[3], out m[4]); int.TryParse(p[4], out m[5]);
            marks[d.N] = m;
            return true;
        }

        // ---------------- Self-test (WebSelfTest "Ripple") ----------------
        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                // reach by severity
                if (Reach(new TagNews { L = 1, Faction = 41, Sev = 1 }) != "Region") bad.Add("netReach1");
                if (Reach(new TagNews { L = 1, Faction = 41, Sev = 2 }) != "Neighbours") bad.Add("netReach2");
                if (Reach(new TagNews { L = 1, Faction = 41, Sev = 3 }) != "All") bad.Add("netReach3");
                if (Reach(new TagNews { L = 1, Faction = 0, Sev = 2 }) != "Region") bad.Add("townReach2");
                if (Reach(new TagNews { L = 1, Faction = 0, Sev = 3 }) != "Neighbours") bad.Add("townReach3");
                // speed never below a slow traveller
                if (SpeedFactor() < 1f) bad.Add("speed");
                // neighbour table: symmetric where generated, and a region is never its own neighbour
                EnsureMap();
                if (genNeighbours == null || genNeighbours.Count == 0) bad.Add("map");
                else foreach (var kv in genNeighbours) foreach (int n in kv.Value) { HashSet<int> back; if (n == kv.Key || !genNeighbours.TryGetValue(n, out back) || !back.Contains(kv.Key)) { bad.Add("neighbours"); break; } }
                // folding waits at least the slowest crossing of its reach area
                var far = new TagNews { L = 1, Faction = 41, Sev = 3, X = 0, Y = 0, Due = 100 };
                if (FoldDay(far) < 100 + Mathf.CeilToInt((MapsFile.MaxMapPixelX - 1) * SlowestMinutesPerPixel / 1440f)) bad.Add("foldAll");
                // child level: nothing heard = 0, severe news = at least 1
                var lv0 = Web.Sum("ChildWarnLevel", null, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Scary", 0 }, { "Good", 0 }, { "Severe", 0 } });
                var lv3 = Web.Sum("ChildWarnLevel", null, 0f, Web.NoBuiltIn, new Dictionary<string, float> { { "Scary", 0 }, { "Good", 0 }, { "Severe", 1 } });
                if (lv0 > 0.5f || lv3 < 0.5f) bad.Add("childLevel");
                List<string> lift = Web.ListOnly("ChildWarnLiftKinds", null);
                List<string> warnTags = Web.ListOnly("ChildWarnTags", null);
                if (warnTags == null || warnTags.Exists(t => t == "Generous" || t == "Reliable" || t == "Charmer")) bad.Add("childTags");
                // mark save round trip
                var keep = new Dictionary<string, int[]>(marks);
                marks.Clear(); marks["TESTCHILD"] = new[] { 2, 1, 500, 0, -1, 25 };
                var rows = new List<DayMark>(); Export(rows); marks.Clear();
                foreach (var d in rows) Import(d);
                int[] m;
                if (!marks.TryGetValue("TESTCHILD", out m) || m[0] != 2 || m[1] != 1 || m[2] != 500 || m[5] != 25) bad.Add("markRoundtrip");
                marks.Clear(); foreach (var kv in keep) marks[kv.Key] = kv.Value;
                if (lift == null) bad.Add("liftKinds");
            }
            catch (Exception e) { bad.Add("exception " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }
    }
}
