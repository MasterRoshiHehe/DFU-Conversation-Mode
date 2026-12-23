// Conversation Mode - holidays and festivals, phase 1 = lines only (v0.88.0, user go 2026-12-21 14:50 + 15:53;
// spec research/holidays-cm-spec.md, design research/build-notes/holidays-build-design.md).
// CM keeps its OWN calendar in Web.txt ([List:Holidays], [List:DaedraDays]); vanilla's GetHolidayId and its arrival
// popup are untouched. Nothing is saved: every answer is date math, cached per NPC per day (memory only).
// What it does:
//   - Web words (any table): Holiday:<N>, HolidayEve:<N>, HolidayAfter:<N> (this NPC's occasions today / tomorrow /
//     yesterday, its region's holidays included), DaedraDay:<Prince>, HolidayKeen:<K>, HolidayWhen:<Day|Eve|After>,
//     Month:<MorningStar..EveningStar>, Season:<S>, Moon:<Masser|Secunda>:<Phase>, DarkMoon (both moons new),
//     Region:<name>, RegionRace:<Breton|Redguard>; numbers DayOfYear, DayOfMonth, Month (1-12).
//   - KEENNESS (user 15:42): every NPC has its own feeling per occasion from [First:HolidayKeen] (Choice = the occasion,
//     own numbers ByRegion / Eve / After / Daedra): Devoted | Celebrates | Mentions | Ignores | Scorns.
//   - a greeting aside (once per NPC per day, [Sum:HolidayAsideChance]); it goes before the day-mood aside.
//   - an idle line (once per talk, [Sum:HolidayIdleChance]).
//   - Ask: "...the occasion today?" on occasion days; the NPC explains it its own way ([Holiday:Explain:...]).
//   - [Sum:DayMood] rows (celebrants up, solemn days down).
//   - the player's festive greeting (main menu "Say" category, sentence path, 5 web-tagged types, tone counts).
// Children: their own ":Children" sections only, and never the adult-only occasions (Waking Day, Aduros Nau), which
// also stay silent while the Weeberfall censor is on. Setting Immersive > Holidays.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Utility;

namespace ConversationMode
{
    public static class Holidays
    {
        public static bool Enabled = true;   // Immersive > Holidays
        static Dictionary<string, List<string>> lines;

        // CM Auto Test / self-test overrides (-1 = the real date / region)
        public static int TestDoy = -1, TestRegion = -1;

        public static readonly string[] Keens = { "Ignores", "Scorns", "Mentions", "Celebrates", "Devoted" };
        static int KeenN(string k) { int i = Array.IndexOf(Keens, k); return i < 0 ? 0 : i; }
        static bool Friendly(string k) { return k == "Devoted" || k == "Celebrates" || k == "Mentions"; }

        // adult-only occasions (DF's own texts call them orgiastic): never for children, only while uncensored
        static readonly HashSet<string> AdultOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "WakingDay", "AdurosNau" };

        internal class Occ { public string Name, When, Keen; public bool ByRegion, Daedra; }
        internal class Entry { public int Day; public List<Occ> Occs = new List<Occ>(); public Occ Prime; }

        // memory only (GameMemory PerSave: cleared by ResetAll)
        internal static readonly Dictionary<string, Entry> cache = new Dictionary<string, Entry>();
        internal static readonly HashSet<string> spoke = new HashSet<string>();     // aside said today ("npc|day")
        internal static readonly HashSet<string> greeted = new HashSet<string>();   // player greeted today ("npc|day")
        static SocialContext idleCtx;   // the talk that already had its holiday idle line

        // while the lists or the keenness run: the date/region/occasion the calendar words read
        static DaggerfallDateTime evalDt;
        static int evalRegion = -1;
        static Occ evalOcc;
        static bool computing;

        public static void Reset() { cache.Clear(); spoke.Clear(); greeted.Clear(); idleCtx = null; townCache.Clear(); lastCtx = null; lastEntry = null; }

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "HolidayLines.txt");
            if (string.IsNullOrEmpty(text)) return;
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
        }

        public static int LineCount { get { int n = 0; if (lines != null) foreach (var l in lines.Values) n += l.Count; return n; } }

        // ---------------- Calendar ----------------
        static DaggerfallDateTime Now(int dayShift)
        {
            DaggerfallDateTime dt = DaggerfallUnity.Instance.WorldTime.Now.Clone();
            long shift = (long)dayShift + (CMTest.Sandbox ? CMTest.DayOffset : 0);
            if (TestDoy > 0) shift += TestDoy - dt.DayOfYear;
            if (shift != 0)
            {
                long s = (long)dt.ToSeconds() + shift * 86400L;
                dt.FromSeconds((ulong)Math.Max(0L, s));
            }
            return dt;
        }

        static DaggerfallDateTime Cal() { if (evalDt != null) return evalDt; try { return Now(0); } catch { return null; } }

        static int Region()
        {
            if (evalRegion >= 0) return evalRegion;
            if (TestRegion >= 0) return TestRegion;
            try { return GameManager.Instance.PlayerGPS.CurrentRegionIndex; } catch { return -1; }
        }

        static string Norm(string s)
        {
            if (s == null) return "";
            var b = new System.Text.StringBuilder();
            foreach (char ch in s) if (char.IsLetterOrDigit(ch)) b.Append(ch);
            return b.ToString();
        }

        public static string RegionName()
        {
            int r = Region();
            try { return r >= 0 && r < MapsFile.RegionNames.Length ? Norm(MapsFile.RegionNames[r]) : ""; } catch { return ""; }
        }

        // Web conditions (Web.Flag); false while the occasion lists are being built (no Holiday words inside them)
        public static bool Cond(string head, string arg, SocialContext c)
        {
            try
            {
                DaggerfallDateTime dt = Cal();
                switch (head)
                {
                    case "month": { if (dt == null) return false; int m; return int.TryParse(arg, out m) ? dt.MonthOfYear == m : Web.Same(dt.MonthValue.ToString(), arg); }
                    case "season": return dt != null && Web.Same(dt.SeasonValue.ToString(), arg);
                    case "moon":
                    {
                        if (dt == null || arg == null) return false;
                        int cut = arg.IndexOf(':');
                        if (cut <= 0) return false;
                        string which = arg.Substring(0, cut), ph = arg.Substring(cut + 1);
                        LunarPhases p = which.StartsWith("Mas", StringComparison.OrdinalIgnoreCase) ? dt.MassarLunarPhase : dt.SecundaLunarPhase;
                        return Web.Same(p.ToString(), ph);
                    }
                    case "darkmoon": return dt != null && dt.MassarLunarPhase == LunarPhases.New && dt.SecundaLunarPhase == LunarPhases.New;
                    case "region": return Web.Same(RegionName(), Norm(arg));
                    case "regionrace":
                    {
                        int r = Region();
                        if (r < 0 || r >= MapsFile.RegionRaces.Length) return false;
                        return Web.Same(MapsFile.RegionRaces[r] == 1 ? "Redguard" : "Breton", arg);
                    }
                }
                if (computing) return false;
                switch (head)
                {
                    case "daedraday":
                        foreach (Occ o in TownToday()) if (o.Daedra && Web.Same(o.Name, "Daedra" + arg)) return true;
                        return false;
                    case "holiday": return Has(c, arg, "Day");
                    case "holidayeve": return Has(c, arg, "Eve");
                    case "holidayafter": return Has(c, arg, "After");
                    case "holidaykeen": { Occ o = evalOcc ?? (c != null ? Get(c).Prime : null); return o != null && Web.Same(o.Keen, arg); }
                    case "holidaywhen": { Occ o = evalOcc ?? (c != null ? Get(c).Prime : null); return o != null && Web.Same(o.When, arg); }
                }
            }
            catch { }
            return false;
        }

        // Web numbers DAYOFYEAR / DAYOFMONTH / MONTH
        public static float Number(string upper)
        {
            DaggerfallDateTime dt = Cal();
            if (dt == null) return 0f;
            switch (upper)
            {
                case "DAYOFYEAR": return dt.DayOfYear;
                case "DAYOFMONTH": return dt.DayOfMonth;
                case "MONTH": return dt.MonthOfYear;
            }
            return 0f;
        }

        static bool Has(SocialContext c, string name, string when)
        {
            List<Occ> l = c != null ? Get(c).Occs : TownToday();
            foreach (Occ o in l) if (o.When == when && Web.Same(o.Name, name)) return true;
            return false;
        }

        // The occasions of one day: [List:Holidays] + [List:DaedraDays] (values = prince names, "Daedra" + prince).
        static List<string> Names(SocialContext c, int dayShift)
        {
            var r = new List<string>();
            DaggerfallDateTime keep = evalDt; bool was = computing;
            try
            {
                evalDt = Now(dayShift);
                computing = true;
                foreach (string n in Web.ListOnly("Holidays", c)) if (!r.Contains(n)) r.Add(n);
                foreach (string p in Web.ListOnly("DaedraDays", c)) if (!r.Contains("Daedra" + p)) r.Add("Daedra" + p);
            }
            catch { }
            finally { evalDt = keep; computing = was; }
            return r;
        }

        // the town's (region's) own list: rows with no NPC condition (c = null)
        internal static readonly Dictionary<string, List<string>> townCache = new Dictionary<string, List<string>>();
        static List<string> Town(int dayShift)
        {
            int day = Social.Today() + dayShift, reg = Region();
            string k = day + "|" + reg + "|" + TestDoy;
            List<string> l;
            if (townCache.TryGetValue(k, out l)) return l;
            if (townCache.Count > 60) townCache.Clear();
            l = Names(null, dayShift);
            townCache[k] = l;
            return l;
        }

        static List<Occ> TownToday()
        {
            var r = new List<Occ>();
            foreach (string n in Town(0)) r.Add(new Occ { Name = n, When = "Day", Keen = n.StartsWith("Daedra") ? "Ignores" : "Celebrates", ByRegion = !n.StartsWith("Daedra"), Daedra = n.StartsWith("Daedra") });
            return r;
        }

        static string KeyOf(SocialContext c)
        {
            if (c == null) return null;
            if (c.Npc != null && !string.IsNullOrEmpty(c.Npc.Key)) return c.Npc.Key;
            try { return c.Tm != null ? Social.RecordKey(c.Tm) : null; } catch { return null; }
        }

        internal static Entry Get(SocialContext c)
        {
            var none = new Entry();
            if (!Enabled || c == null || computing || !Web.Loaded) return none;
            int day = Social.Today(), reg = Region();
            // fast path: the menu asks every frame for the open talk
            if (c == lastCtx && day == lastDay && reg == lastReg && TestDoy == lastDoy && lastEntry != null) return lastEntry;
            string k = KeyOf(c);
            if (k == null) return none;
            Entry e;
            string ck = k + "|" + reg + "|" + TestDoy;
            if (cache.TryGetValue(ck, out e) && e.Day == day) { Remember(c, day, reg, e); return e; }
            if (cache.Count > 400) cache.Clear();
            e = new Entry { Day = day };
            cache[ck] = e;   // re-entry during the keenness sees an empty entry, never loops
            try
            {
                List<string> today = Names(c, 0), tom = Names(c, 1), yest = Names(c, -1);
                List<string> town0 = Town(0), town1 = Town(1), townY = Town(-1);
                foreach (string n in today) e.Occs.Add(new Occ { Name = n, When = "Day", ByRegion = town0.Contains(n), Daedra = n.StartsWith("Daedra") });
                foreach (string n in tom) if (!today.Contains(n)) e.Occs.Add(new Occ { Name = n, When = "Eve", ByRegion = town1.Contains(n), Daedra = n.StartsWith("Daedra") });
                foreach (string n in yest) if (!today.Contains(n)) e.Occs.Add(new Occ { Name = n, When = "After", ByRegion = townY.Contains(n), Daedra = n.StartsWith("Daedra") });
                int best = -1;
                foreach (Occ o in e.Occs)
                {
                    o.Keen = KeenOf(c, o);
                    if (o.Keen == "Ignores" && !o.ByRegion) continue;
                    int score = KeenN(o.Keen) * 2 + (o.ByRegion ? 3 : 0) + (o.When == "Day" ? 4 : 0);
                    if (score > best) { best = score; e.Prime = o; }
                }
                if (ConversationModeMain.HiddenLog && e.Occs.Count > 0)
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (Occ o in e.Occs) sb.Append(sb.Length > 0 ? ", " : "").Append(o.Name).Append(' ').Append(o.When).Append(' ').Append(o.Keen).Append(o.ByRegion ? " (region)" : "");
                    Debug.Log("[ConversationMode] Holidays: " + k + ": " + sb);
                }
            }
            catch (Exception ex) { Debug.LogWarning("[ConversationMode] Holidays: " + ex.Message); }
            Remember(c, day, reg, e);
            return e;
        }

        static SocialContext lastCtx; static int lastDay = int.MinValue, lastReg = -2, lastDoy = -2; static Entry lastEntry;
        static void Remember(SocialContext c, int day, int reg, Entry e) { lastCtx = c; lastDay = day; lastReg = reg; lastDoy = TestDoy; lastEntry = e; }

        static Dictionary<string, float> Vars(Occ o)
        {
            return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "ByRegion", o.ByRegion ? 1f : 0f }, { "Eve", o.When == "Eve" ? 1f : 0f }, { "After", o.When == "After" ? 1f : 0f },
                { "Daedra", o.Daedra ? 1f : 0f }, { "KeenN", KeenN(o.Keen) },
            };
        }

        static string KeenOf(SocialContext c, Occ o)
        {
            string b = o.ByRegion ? "Celebrates" : "Ignores";
            Occ keep = evalOcc;
            try
            {
                evalOcc = o;
                string k = Web.First("HolidayKeen", c, null, -1, o.Name, Vars(o));
                if (string.IsNullOrEmpty(k) || Array.IndexOf(Keens, k) < 0) k = b;
                if (Web.IsChild(c) && k == "Scorns") k = "Ignores";   // children don't scorn a festival
                return k;
            }
            catch { return b; }
            finally { evalOcc = keep; }
        }

        static bool Allowed(SocialContext c, Occ o)
        {
            if (o == null) return false;
            if (AdultOnly.Contains(o.Name) && (Web.IsChild(c) || CensorBridge.On)) return false;
            return true;
        }

        // ---------------- Names ----------------
        static readonly Dictionary<string, string> Display = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "NewLife", "the New Life Festival" }, { "ScourDay", "Scour Day" }, { "Ovanka", "Ovank'a" }, { "SouthWindsPrayer", "South Wind's Prayer" },
            { "DayOfLights", "the Day of Lights" }, { "WakingDay", "Waking Day" }, { "MadPelagius", "Mad Pelagius" }, { "Othroktide", "Othroktide" },
            { "DayOfRelease", "the Day of Release" }, { "HeartsDay", "Heart's Day" }, { "PerseveranceDay", "Perseverance Day" }, { "AdurosNau", "Aduros Nau" },
            { "FirstPlanting", "First Planting" }, { "DayOfWaiting", "the Day of Waiting" }, { "FlowerDay", "Flower Day" }, { "FestivalOfBlades", "the Festival of Blades" },
            { "Gardtide", "Gardtide" }, { "DayOfTheDead", "the Day of the Dead" }, { "DayOfShame", "the Day of Shame" }, { "JestersDay", "Jester's Day" },
            { "SecondPlanting", "Second Planting" }, { "MarukhsDay", "Marukh's Day" }, { "FireFestival", "the Fire Festival" }, { "FishingDay", "Fishing Day" },
            { "DrighRZimb", "Drigh R'Zimb" }, { "MidYear", "the Mid Year Celebration" }, { "DancingDay", "Dancing Day" }, { "Tibedetha", "Tibedetha" },
            { "MerchantsFestival", "the Merchants' Festival" }, { "DivadEtept", "Divad Etep't" }, { "SunsRest", "Sun's Rest" }, { "FieryNight", "Fiery Night" },
            { "MaidenKatrica", "Maiden Katrica" }, { "KoomuAlazeri", "Koomu Alazer'i" }, { "FeastOfTheTiger", "the Feast of the Tiger" }, { "AppreciationDay", "Appreciation Day" },
            { "HarvestsEnd", "Harvest's End" }, { "TalesAndTallows", "Tales and Tallows" }, { "Khurat", "Khurat" }, { "Riglametha", "Riglametha" },
            { "ChildrensDay", "Children's Day" }, { "DirijTereur", "Dirij Tereur" }, { "WitchesFestival", "the Witches Festival" }, { "BrokenDiamonds", "Broken Diamonds" },
            { "EmperorsDay", "Emperor's Day" }, { "SerpentsDance", "the Serpent's Dance" }, { "MoonFestival", "the Moon Festival" }, { "HelAnseilak", "Hel Anseilak" },
            { "WarriorsFestival", "the Warriors Festival" }, { "NorthWindsPrayer", "North Wind's Prayer" }, { "BaranthDo", "Baranth Do" }, { "Chila", "Chil'a" },
            { "Saturalia", "Saturalia" }, { "OldLife", "the Old Life Festival" },
            { "FeastOfTheDead", "the Feast of the Dead" }, { "Hogithum", "Hogithum" }, { "DarkMoon", "the Dark Moon" },
            { "Vakka", "Vakka" }, { "Xeech", "Xeech" }, { "Sisei", "Sisei" }, { "ChukkaSei", "Chukka-Sei" }, { "RootTalk", "Root Talk" },
            { "ThtithilGah", "Thtithil-Gah" }, { "ShajaNushmeeko", "Shaja-Nushmeeko" }, { "SaxhleelGathering", "the elders' gathering" }, { "Xulomaht", "Xulomaht" },
        };

        public static string DisplayName(string n, SocialContext c = null)
        {
            if (n == null) return "";
            try { string w = Web.First("HolidayName", c, null, -1, n); if (!string.IsNullOrEmpty(w)) return w; } catch { }
            string d;
            if (Display.TryGetValue(n, out d)) return d;
            if (n.StartsWith("Daedra")) return Spaced(n.Substring(6)) + "'s summoning day";
            return Spaced(n);
        }

        static string Spaced(string s)
        {
            var b = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++) { if (i > 0 && char.IsUpper(s[i]) && !char.IsUpper(s[i - 1])) b.Append(' '); b.Append(s[i]); }
            return b.ToString();
        }

        // the name without a leading "the" ("New Life Festival", "Day of the Dead"): %holiday
        public static string Bare(string display)
        {
            if (display != null && display.StartsWith("the ", StringComparison.OrdinalIgnoreCase)) return display.Substring(4);
            return display ?? "";
        }

        // %theholiday = "the New Life Festival" (capitalised at a sentence start), %holiday = "New Life Festival"
        internal static string Tokens(string s, string display)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string cap = display.Length > 0 ? char.ToUpperInvariant(display[0]) + display.Substring(1) : display;
            s = System.Text.RegularExpressions.Regex.Replace(s, @"(^|[.!?]\s+)%theholiday", m => m.Groups[1].Value + cap);
            return s.Replace("%theholiday", display).Replace("%holiday", Bare(display));
        }

        static string Fill(string s, Occ o, SocialContext c)
        {
            if (string.IsNullOrEmpty(s) || o == null) return s;
            return RefusalLines.PlayerTokens(Tokens(s, DisplayName(o.Name, c)));
        }

        // ---------------- Lines ----------------
        // Adult: (variants on N:K:W) > N:K:W > (Day) N:K > (friendly) N:W > (friendly, Day) N. Children: N:K:W:Children >
        // N:W:Children > (Day) N:Children. suffix ":Idle" for idle lines.
        static string PickFor(SocialContext c, Occ o, string suffix)
        {
            if (lines == null || lines.Count == 0 || o == null || !Allowed(c, o)) return null;
            string n = "Holiday:" + o.Name, k = o.Keen, w = o.When;
            var keys = new List<string>();
            bool child = Web.IsChild(c);
            if (child)
            {
                keys.Add(n + ":" + k + ":" + w + suffix + ":Children");
                keys.Add(n + ":" + w + suffix + ":Children");
                if (w == "Day") keys.Add(n + suffix + ":Children");
                foreach (string key in keys) { string l = Plain(key); if (l != null) return Fill(l, o, c); }
                return null;
            }
            keys.Add(n + ":" + k + ":" + w + suffix);
            if (w == "Day") keys.Add(n + ":" + k + suffix);
            if (Friendly(k)) { keys.Add(n + ":" + w + suffix); if (w == "Day") keys.Add(n + suffix); }
            // web-tag variants on the most specific keys first, each on the usual roll
            int always;
            List<string> vs;
            try { vs = EyesUpHere.Variants(c, out always); } catch { vs = new List<string>(); always = 0; }
            List<string> p;
            for (int i = 0; i < vs.Count; i++)
                foreach (string key in keys)
                    if (lines.TryGetValue(key + ":" + vs[i], out p) && p.Count > 0 && (i < always || UnityEngine.Random.value < Web.VariantChance()))
                    {
                        CMTest.Picked(key + ":" + vs[i]);
                        return Fill(p[UnityEngine.Random.Range(0, p.Count)], o, c);
                    }
            foreach (string key in keys) { string l = Plain(key); if (l != null) return Fill(l, o, c); }
            return null;
        }

        static string Plain(string key)
        {
            List<string> p;
            if (lines == null || !lines.TryGetValue(key, out p) || p.Count == 0) return null;
            CMTest.Picked(key);
            return p[UnityEngine.Random.Range(0, p.Count)];
        }

        // the occasions worth a line, best first
        static List<Occ> Spoken(SocialContext c)
        {
            var l = new List<Occ>();
            foreach (Occ o in Get(c).Occs) if (o.Keen != "Ignores" && Allowed(c, o)) l.Add(o);
            l.Sort((a, b) => (KeenN(b.Keen) * 2 + (b.When == "Day" ? 4 : 0) + (b.ByRegion ? 3 : 0)).CompareTo(KeenN(a.Keen) * 2 + (a.When == "Day" ? 4 : 0) + (a.ByRegion ? 3 : 0)));
            return l;
        }

        // The aside before the greeting (ConversationServices.FlavourGreeting), tried before the day-mood aside.
        public static string GreetAside(TalkManager tm)
        {
            if (!Enabled || lines == null || lines.Count == 0 || tm == null) return null;
            try
            {
                SocialContext c = Prejudice.Context(tm);
                string k = KeyOf(c);
                if (k == null) return null;
                int day = Social.Today();
                string sk = k + "|" + day;
                if (spoke.Contains(sk)) return null;
                foreach (Occ o in Spoken(c))
                {
                    float chance = Web.Sum("HolidayAsideChance", c, 0f, Web.NoBuiltIn, Vars(o), null, -1, o.Name);
                    if (chance <= 0f || SocialActs.Seeded(k + o.Name, day, 7751) >= chance) continue;
                    string line = PickFor(c, o, "");
                    if (string.IsNullOrEmpty(line)) continue;
                    spoke.Add(sk);
                    if (spoke.Count > 2000) spoke.Clear();
                    return line;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Holidays: aside: " + e.Message); }
            return null;
        }

        // One idle line per talk (IdleTalk.Pick).
        public static string IdleLine(SocialContext c)
        {
            if (!Enabled || lines == null || lines.Count == 0 || c == null || idleCtx == c) return null;
            try
            {
                foreach (Occ o in Spoken(c))
                {
                    float chance = Web.Sum("HolidayIdleChance", c, 0f, Web.NoBuiltIn, Vars(o), null, -1, o.Name);
                    if (chance <= 0f || UnityEngine.Random.value >= chance) continue;
                    string line = PickFor(c, o, ":Idle");
                    if (string.IsNullOrEmpty(line)) continue;
                    idleCtx = c;
                    return line;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Holidays: idle: " + e.Message); }
            return null;
        }

        // ---------------- Ask: "...the occasion today?" ----------------
        // The occasion today this NPC would talk about: its keenest Day occasion (region holidays count even when ignored).
        internal static Occ Occasion(SocialContext c)
        {
            Occ best = null; int bs = -1;
            foreach (Occ o in Get(c).Occs)
            {
                if (o.When != "Day" || !Allowed(c, o)) continue;
                if (!o.ByRegion && KeenN(o.Keen) < 2) continue;   // its own observance only when it keeps it
                int s = KeenN(o.Keen) * 2 + (o.ByRegion ? 3 : 0);
                if (s > bs) { bs = s; best = o; }
            }
            return best;
        }

        public static bool OccasionRow(SocialContext c) { return Enabled && c != null && !ConversationModeMain.Refused && Occasion(c) != null; }
        public static string OccasionKey(SocialContext c) { Occ o = Occasion(c); return o != null ? "occasion|" + o.Name + "|" + Social.Today() : null; }

        static readonly Dictionary<string, string> Lore = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "NewLife", "The new year. Free ale in the taverns and toasts to the Emperor, whatever folk grumble about his taxes." },
            { "ScourDay", "It started as cleaning up after New Life. Now it's just a second party." },
            { "Ovanka", "A holy day. We pray to Stendarr for a mild and merciful year." },
            { "SouthWindsPrayer", "Every faith prays for a good planting season, and the temples heal a few of the worthy for free." },
            { "DayOfLights", "A holy day for the farmers and fishers. We pray for good harvests and good catches." },
            { "WakingDay", "We wake the spirits of nature after the winter. It tends to get out of hand." },
            { "MadPelagius", "A mock memorial to the mad Emperor Pelagius. Nobody takes it seriously." },
            { "Othroktide", "Baron Othrok took Dwynnen back from the undead at Wightmoor. We've celebrated it ever since." },
            { "DayOfRelease", "Aiden Direnni's victory over the Alessian army. Drinking, dancing and toasts." },
            { "HeartsDay", "The Legend of the Lovers, Polydor and Eloisa. The inns give a free room to anyone who asks." },
            { "PerseveranceDay", "It began as a memorial to those who died resisting the Camoran Usurper. Now it's a loud festival." },
            { "AdurosNau", "Springtide revelry. Not a day for the overly virtuous." },
            { "FirstPlanting", "Symbolic sowing. Neighbours settle their feuds, and the temples run free clinics." },
            { "DayOfWaiting", "A dragon devours the wicked today, they say. Sensible folk lock their doors." },
            { "FlowerDay", "The children pick flowers and the grown folk dance and sing." },
            { "FestivalOfBlades", "The first Redguard victory over the giant goblins. We cut effigies to pieces in the streets." },
            { "Gardtide", "A festival for Druagaa, the goddess of flowers. Hardly anyone keeps it any more." },
            { "DayOfTheDead", "The dead rise for vengeance on this day. It isn't a day for merriment." },
            { "DayOfShame", "The Crimson Ship returns with the plague dead. Nobody leaves home." },
            { "JestersDay", "Pranks all over town, and the powerful get mocked. Mind your purse." },
            { "SecondPlanting", "Like First Planting: feuds put aside, and the last free clinic of the year." },
            { "MarukhsDay", "We pray for strength against temptation, as the prophet Marukh taught." },
            { "FireFestival", "One of the biggest days in High Rock. It started as a show of magical and military might." },
            { "FishingDay", "The fishers party so loudly they scare the fish off for weeks." },
            { "DrighRZimb", "Jubilation for the sun, Daibethe, in the hottest season." },
            { "MidYear", "The temples bless at half price, and fool adventurers go delving." },
            { "DancingDay", "Pomp and merriment for every class. The Red Prince Atryck made it popular." },
            { "Tibedetha", "Tiber's Day. Alcaire celebrates the son who never came home." },
            { "MerchantsFestival", "Every shop outside the guilds sells at half price today." },
            { "DivadEtept", "We mourn Divad, son of Frandar Hunding." },
            { "SunsRest", "By law every shop is shut. The temples and taverns stay open, and folk rest." },
            { "FieryNight", "A wild night on the hottest day of the year. Nobody remembers why any more." },
            { "MaidenKatrica", "The warrior maiden who saved the county. The biggest party of the year here." },
            { "KoomuAlazeri", "Solemn thanks for the harvest." },
            { "FeastOfTheTiger", "A harvest feast from village to village. A celebration, not a day for brooding." },
            { "AppreciationDay", "A quiet thanksgiving for the harvest, to Mara." },
            { "HarvestsEnd", "The work's done. Cheap drink in the taverns and drunk farmhands everywhere." },
            { "TalesAndTallows", "Superstitious folk keep quiet and stay off the dark streets tonight. The Mages Guild sells cheap." },
            { "Khurat", "The best young scholars are taken into the priesthoods today, and everyone prays for the clergy's wisdom." },
            { "Riglametha", "Pageants for Lainlyn's blessings." },
            { "ChildrensDay", "It began as a memorial to children stolen by vampires. Now it's a festival of youth." },
            { "DirijTereur", "Sacred to Frandar Hunding. Readings from the Book of Circles, and the temples are full." },
            { "WitchesFestival", "Sorcery against religion. The covens gather outside town, and wise folk stay in." },
            { "BrokenDiamonds", "Silent prayer for Empress Kintyra, who died in an Imperial dungeon." },
            { "EmperorsDay", "The Emperor's birthday. There used to be carnivals. Now hardly anyone bothers." },
            { "SerpentsDance", "A great street festival. Some say it was once a rite for a snake god." },
            { "MoonFestival", "A feast for Secunda, the moon." },
            { "HelAnseilak", "We honour the Hel Ansei, the sword-saints of old Yokuda." },
            { "WarriorsFestival", "Weapons at half price, and the young fools start brawls in the streets." },
            { "NorthWindsPrayer", "Thanks for the harvest and for a mild winter." },
            { "BaranthDo", "Goodbye to the Beast of Last Year. Demon pageants for the new year." },
            { "Chila", "A sacred new-year blessing. Consecrated ashes, then parades, balls and tournaments." },
            { "Saturalia", "Gifts, parties and parades." },
            { "OldLife", "The end of the year. A time to ask forgiveness for old sins before you commit new ones." },
            { "FeastOfTheDead", "Back home the skalds recite the names of Ysgramor's companions today, and everyone shouts along." },
            { "Hogithum", "Azura's day. The priests hold their ritual in the forest." },
            { "DarkMoon", "Both moons are dark tonight." },
        };

        static readonly string[] ExplainScorns = { "%theholiday, they call it. Don't ask me to celebrate.", "%theholiday. Not that I hold with it." };
        static readonly string[] ExplainIgnores = { "%theholiday, I think. It means nothing to me.", "Some festival. %theholiday, I believe." };
        static readonly string[] ExplainKeen = { "It's %theholiday.", "%theholiday, of course." };

        // [Holiday:Explain:<N>:<K>] > [Holiday:Explain:<N>] (friendly) > [Holiday:Explain:<K>] > built-in.
        public static string Explain(SocialContext c)
        {
            Occ o = Occasion(c);
            if (o == null) return "...";
            string n = "Holiday:Explain:" + o.Name, line;
            if (Web.IsChild(c))
                line = Plain(n + ":" + o.Keen + ":Children") ?? Plain(n + ":Children") ?? Plain("Holiday:Explain:Children");
            else
            {
                line = null;
                var keys = new List<string> { n + ":" + o.Keen };
                if (Friendly(o.Keen)) keys.Add(n);
                keys.Add("Holiday:Explain:" + o.Keen);
                foreach (string k in keys) { line = Plain(k); if (line != null) break; }
            }
            if (line == null)
            {
                string lore;
                var rng = new System.Random((KeyOf(c) ?? "").GetHashCode() ^ Social.Today());
                if (o.Keen == "Scorns") line = ExplainScorns[rng.Next(ExplainScorns.Length)];
                else if (o.Keen == "Ignores") line = ExplainIgnores[rng.Next(ExplainIgnores.Length)];
                else line = ExplainKeen[rng.Next(ExplainKeen.Length)] + (Lore.TryGetValue(o.Name, out lore) ? " " + lore : "");
                CMTest.Picked("Holiday:Explain (built-in)");
            }
            return Fill(line, o, c);
        }

        // ---------------- The player's festive greeting (main menu "Say") ----------------
        // The occasion the player can see: a region holiday today, or the NPC's own festival when it plainly keeps it.
        internal static Occ GreetOccasion(SocialContext c)
        {
            Occ best = null; int bs = -1;
            foreach (Occ o in Get(c).Occs)
            {
                if (o.When != "Day" || o.Daedra || !Allowed(c, o)) continue;
                if (!o.ByRegion && KeenN(o.Keen) < 3) continue;
                int s = (o.ByRegion ? 10 : 0) + KeenN(o.Keen);
                if (s > bs) { bs = s; best = o; }
            }
            return best;
        }

        public static bool GreetRow(SocialContext c)
        {
            if (!Enabled || c == null || ConversationModeMain.Refused) return false;
            string k = KeyOf(c);
            return k != null && !greeted.Contains(k + "|" + Social.Today()) && GreetOccasion(c) != null;
        }

        internal static void NoteGreeted(SocialContext c)
        {
            string k = KeyOf(c);
            if (k == null) return;
            greeted.Add(k + "|" + Social.Today());
            if (greeted.Count > 2000) greeted.Clear();
        }

        internal static Dictionary<string, float> GreetVars(Occ o) { return Vars(o); }
        internal static string Name(Occ o, SocialContext c) { return DisplayName(o.Name, c); }

        internal static T WithOccasion<T>(Occ o, Func<T> f)
        {
            Occ keep = evalOcc;
            try { evalOcc = o; return f(); }
            finally { evalOcc = keep; }
        }

        static readonly Dictionary<string, string[]> GreetReplyFb = new Dictionary<string, string[]>
        {
            { "Good", new[] { "And a fine %holiday to you too!", "Thank you. The same to you." } },
            { "Flat", new[] { "Mm. Yes. %holiday.", "If you say so." } },
            { "Offended", new[] { "Is that meant to be funny?", "Not today of all days." } },
            { "Good:Children", new[] { "Happy %holiday to you too!" } },
            { "Flat:Children", new[] { "Mm-hm." } },   // v0.90.4: no "okay" (line rule)
            { "Offended:Children", new[] { "That's not nice." } },
        };

        // [Holiday:Greet:<Type>:<Out>:<Mood>] > [Holiday:Greet:<Type>:<Out>] > [Holiday:Greet:<Out>] (+ variants), children
        // [Holiday:Greet:<Type>:<Out>:Children] > [Holiday:Greet:<Out>:Children]; else the built-in.
        internal static string GreetReply(SocialContext c, Occ o, string type, string outcome, string mood)
        {
            string line = null;
            bool child = Web.IsChild(c);
            if (lines != null && lines.Count > 0)
            {
                if (child) line = Plain("Holiday:Greet:" + type + ":" + outcome + ":Children") ?? Plain("Holiday:Greet:" + outcome + ":Children");
                else
                {
                    var keys = new List<string> { "Holiday:Greet:" + type + ":" + outcome + ":" + mood, "Holiday:Greet:" + type + ":" + outcome, "Holiday:Greet:" + outcome };
                    int always; List<string> vs;
                    try { vs = EyesUpHere.Variants(c, out always); } catch { vs = new List<string>(); always = 0; }
                    List<string> p;
                    for (int i = 0; i < vs.Count && line == null; i++)
                        foreach (string key in keys)
                            if (lines.TryGetValue(key + ":" + vs[i], out p) && p.Count > 0 && (i < always || UnityEngine.Random.value < Web.VariantChance()))
                            { CMTest.Picked(key + ":" + vs[i]); line = p[UnityEngine.Random.Range(0, p.Count)]; break; }
                    if (line == null) foreach (string key in keys) { line = Plain(key); if (line != null) break; }
                }
            }
            if (line == null)
            {
                string[] fb;
                if (!GreetReplyFb.TryGetValue(outcome + (child ? ":Children" : ""), out fb)) fb = GreetReplyFb["Flat"];
                line = fb[UnityEngine.Random.Range(0, fb.Length)];
                CMTest.Picked("Holiday:Greet:" + outcome + " (built-in)");
            }
            return Fill(line, o, c);
        }

        // ---------------- CM Auto Test + self-test ----------------
        public static Dictionary<string, string> State(SocialContext c)
        {
            var d = new Dictionary<string, string>();
            DaggerfallDateTime dt = Cal();
            d["Enabled"] = Enabled ? "1" : "0";
            d["DayOfYear"] = dt != null ? dt.DayOfYear.ToString() : "";
            d["Region"] = RegionName();
            d["Town"] = string.Join(",", Town(0).ToArray());
            if (c != null)
            {
                Entry e = Get(c);
                var l = new List<string>();
                foreach (Occ o in e.Occs) l.Add(o.Name + ":" + o.When + ":" + o.Keen + (o.ByRegion ? ":R" : ""));
                d["Occasions"] = string.Join(",", l.ToArray());
                d["Prime"] = e.Prime != null ? e.Prime.Name : "";
                Occ oc = Occasion(c); d["Occasion"] = oc != null ? oc.Name : "";
                Occ go = GreetOccasion(c); d["GreetOccasion"] = go != null ? go.Name : "";
                d["GreetRow"] = GreetRow(c) ? "1" : "0";
            }
            d["Lines"] = LineCount.ToString();
            return d;
        }

        static SocialContext Fake(string key, string race, int social, bool child)
        {
            var c = new SocialContext { Npc = new SocialNpcRecord { Key = key }, NpcTags = new List<string>(), Gender = 0, SocialGroup = social, RaceShown = race };
            if (child) c.NpcTags.Add("Child");
            return c;
        }

        public static string TestRun()
        {
            var fails = new List<string>();
            int keepDoy = TestDoy, keepReg = TestRegion; bool was = Enabled;
            try
            {
                if (!Web.Loaded) return "ok";
                foreach (string t in new[] { "List:Holidays", "List:DaedraDays", "First:HolidayKeen", "Sum:HolidayAsideChance", "Sum:HolidayIdleChance", "List:HolidayGreetTypes", "Sum:HolidayGreetFit", "First:HolidayGreetOutcome" })
                    if (!Web.HasTable(t.Substring(0, t.IndexOf(':')), t.Substring(t.IndexOf(':') + 1))) fails.Add("Web.txt has no [" + t + "]");
                Enabled = true;
                // fixed date + region: New Life everywhere (day 1), Heart's Day (46), Day of Shame now in Sentinel (110, region 20)
                Reset(); TestDoy = 1; TestRegion = 17;
                if (!Town(0).Contains("NewLife")) fails.Add("New Life not on day 1 in Daggerfall");
                if (!Town(0).Contains("DaedraClavicusVile")) fails.Add("Clavicus Vile day 1 missing");
                Reset(); TestDoy = 110; TestRegion = 20;
                if (!Town(0).Contains("DayOfShame")) fails.Add("Day of Shame not in Sentinel");
                Reset(); TestRegion = 19;
                if (Town(0).Contains("DayOfShame")) fails.Add("Day of Shame still in Betony");
                // tag holiday that vanilla never fires: Flower Day (85) kept by a Breton anywhere, not by the town
                Reset(); TestDoy = 85; TestRegion = 0;
                if (Town(0).Contains("FlowerDay")) fails.Add("Flower Day fired for the Alik'r town");
                var br = Fake("S|cm-selftest-holiday-breton|0|0", "Breton", 0, false);
                Entry e = Get(br);
                Occ fd = e.Occs.Find(o => o.Name == "FlowerDay" && o.When == "Day");
                if (fd == null) fails.Add("a Breton has no Flower Day");
                else if (!Friendly(fd.Keen)) fails.Add("a Breton " + fd.Keen + " Flower Day");
                if (Get(Fake("S|cm-selftest-holiday-rg|0|0", "Redguard", 0, false)).Occs.Exists(o => o.Name == "FlowerDay" && o.When == "Day")) fails.Add("a Redguard keeps Flower Day");
                // eve / after: day 45 = Heart's Day eve, day 47 = after
                Reset(); TestDoy = 45; TestRegion = 17;
                if (!Get(br).Occs.Exists(o => o.Name == "HeartsDay" && o.When == "Eve")) fails.Add("no Heart's Day eve");
                Reset(); TestDoy = 47;
                if (!Get(br).Occs.Exists(o => o.Name == "HeartsDay" && o.When == "After")) fails.Add("no Heart's Day after");
                // keenness rows: a regional holiday is celebrated, a Daedra day ignored by an ordinary NPC
                Reset(); TestDoy = 1;
                e = Get(br);
                Occ nl = e.Occs.Find(o => o.Name == "NewLife");
                if (nl == null || !Friendly(nl.Keen)) fails.Add("New Life not celebrated by a Breton commoner");
                Occ cv = e.Occs.Find(o => o.Name == "DaedraClavicusVile");
                if (cv != null && cv.Keen != "Ignores" && cv.Keen != "Scorns") fails.Add("a commoner " + cv.Keen + " Clavicus Vile's day");
                if (!Cond("holiday", "NewLife", br)) fails.Add("Holiday:NewLife false on day 1");
                if (Cond("holiday", "HeartsDay", br)) fails.Add("Holiday:HeartsDay true on day 1");
                if (!Cond("daedraday", "ClavicusVile", br)) fails.Add("DaedraDay:ClavicusVile false on day 1");
                // children: never the adult-only occasions, never Scorns
                Reset(); TestDoy = 18; TestRegion = 4;
                var kid = Fake("S|cm-selftest-holiday-kid|0|0", "Breton", 0, true);
                kid.FactionChain = new List<int> { 514 };
                Occ wd = Get(kid).Occs.Find(o => o.Name == "WakingDay" && o.When == "Day");
                if (wd != null && Allowed(kid, wd)) fails.Add("Waking Day allowed for a child");
                foreach (Occ o in Get(kid).Occs) if (o.Keen == "Scorns") fails.Add("a child scorns " + o.Name);
                if (lines != null)
                    foreach (string k in lines.Keys)
                        if (k.EndsWith(":Children") && (k.StartsWith("Holiday:WakingDay") || k.StartsWith("Holiday:AdurosNau"))) fails.Add("child section for an adult-only holiday: " + k);
                // greeting fit: a jest on a solemn day offends, a warm wish on New Life does not
                Reset(); TestDoy = 103; TestRegion = 17;
                Occ dd = Get(br).Occs.Find(o => o.Name == "DayOfTheDead" && o.When == "Day");
                if (dd == null) fails.Add("no Day of the Dead in Daggerfall");
                else
                {
                    float jest = WithOccasion(dd, () => Web.Sum("HolidayGreetFit", br, 0f, Web.NoBuiltIn, Vars(dd), null, 1, "Jest"));
                    string out1 = Web.First("HolidayGreetOutcome", br, null, 1, "Jest", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Fit", jest } });
                    if (out1 != "Offended" && !Web.Cond("NpcArch:Jester", br) && !Web.Cond("NpcArch:Outlaw", br)) fails.Add("a jest on the Day of the Dead is " + (out1 ?? "null") + " (fit " + jest + ")");
                }
                Reset(); TestDoy = 1;
                Occ nl2 = Get(br).Occs.Find(o => o.Name == "NewLife");
                if (nl2 != null)
                {
                    float warm = WithOccasion(nl2, () => Web.Sum("HolidayGreetFit", br, 0f, Web.NoBuiltIn, Vars(nl2), null, 1, "Warm"));
                    if (warm < 0f) fails.Add("a warm New Life wish fits " + warm);
                }
                if (Web.ListOnly("HolidayGreetTypes", br, null, 1, "NewLife").Count == 0) fails.Add("no greeting types on New Life");
            }
            catch (Exception ex) { fails.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            finally { TestDoy = keepDoy; TestRegion = keepReg; Enabled = was; Reset(); }
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.ToArray());
        }
    }

    // ---------------- The festive greeting step (sentence path) ----------------
    public partial class ConversationModeMain
    {
        static readonly string[] HolLeadFb = { "Allow me to wish you...", "Oh, and I wish you...", "Here's wishing you..." };
        static readonly Dictionary<string, string[]> HolGreetFb = new Dictionary<string, string[]>
        {
            { "Warm",   new[] { "a joyful %holiday!", "a happy %holiday!", "a good %holiday!" } },
            { "Devout", new[] { "the blessings of the Divines this %holiday.", "the gods' blessings this %holiday.", "the gods' favour this %holiday, for what it's worth." } },
            { "Formal", new[] { "every good fortune this %holiday.", "all the best this %holiday.", "the usual %holiday wishes." } },
            { "Jest",   new[] { "a %holiday merrier than your last, if that's possible.", "a %holiday you'll actually remember!", "a %holiday hangover worth bragging about!" } },
            { "Kin",    new[] { "a %holiday the way my people wish it.", "a %holiday as my people say it.", "a %holiday, my people's way." } },
        };

        // the lead, kept per NPC and tone (the menu row and the step header must say the same words)
        static string HolLead(int tone)
        {
            SocialContext c = Social.Current;
            string npc = c != null && c.Npc != null ? c.Npc.Key : "";
            if (npc != menuNpc) { menuSaid.Clear(); menuNpc = npc; }
            string k = "HolLead|" + tone, s;
            if (menuSaid.TryGetValue(k, out s)) return s;
            s = SvcSay("Row:Holiday:Lead", tone, HolLeadFb, true);
            if (c != null) menuSaid[k] = s;
            return s;
        }

        internal static string HolidayLeadText(int tone) { return SvcFill(HolLead(tone), tone, -1, null); }

        static string HolSay(string type, string holiday, int tone, string disp)
        {
            string[] fb;
            if (!HolGreetFb.TryGetValue(type, out fb)) fb = HolGreetFb["Warm"];
            string g = SvcSay("Row:Holiday:Greet:" + type, tone, fb, false);
            // v0.89.5 (Player Writer 2, user go 16:15): kin greetings per player race, [Row:Holiday:Greet:Kin:<Race>:<Tone>]
            if (type == "Kin")
            {
                string pr = null;
                try { pr = Prejudice.PlayerRace(); } catch { }
                if (!string.IsNullOrEmpty(pr)) g = SvcSay("Row:Holiday:Greet:Kin:" + pr.Replace(" ", ""), tone, new[] { g, g, g }, false);
            }
            string s = SvcSay("Row:Holiday:Greet:" + type + ":" + holiday, tone, new[] { g, g, g }, false);
            return s.Replace("%theholiday", disp).Replace("%holiday", Holidays.Bare(disp));   // mid-sentence: never capitalised
        }

        public void OpenHolidayGreet()
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null) return;
            Holidays.Occ o = Holidays.GreetOccasion(c);
            if (o == null) return;
            int tone = lay.ToneIndex();
            string disp = Holidays.Name(o, c);
            var frags = new List<string> { HolLead(tone) };
            var rows = new List<ConversationLayout.ResponseRow>();
            List<string> types = Holidays.WithOccasion(o, () => Web.ListOnly("HolidayGreetTypes", c, null, tone, o.Name));
            if (types.Count == 0) types = new List<string> { "Warm", "Formal", "Devout", "Jest", "Kin" };
            foreach (string t0 in types)
            {
                string type = t0;
                string frag = HolSay(type, o.Name, tone, disp);
                rows.Add(Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, null), false, () => HolidayGreetChosen(o, type, With(frags, frag))));
            }
            ServiceStep(lay, rows, frags, null, () => { lay.ClearResponseRows(); });
        }

        void HolidayGreetChosen(Holidays.Occ o, string type, List<string> frags)
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || c.Npc == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, null);
            Dictionary<string, float> v = Holidays.GreetVars(o);
            try { v["SameRace"] = Web.Same(GlanceChecks.PlayerRace(), c.RaceShown ?? AboutTalk.RaceDisplay(c.Race)) ? 1f : 0f; } catch { v["SameRace"] = 0f; }
            float fit = Holidays.WithOccasion(o, () => Web.Sum("HolidayGreetFit", c, 0f, Web.NoBuiltIn, v, null, tone, type));
            v["Fit"] = fit;
            string b = fit >= 2f ? "Good" : fit <= -1.5f ? "Offended" : "Flat";
            string outcome = Holidays.WithOccasion(o, () => Web.FirstWord("HolidayGreetOutcome", c, b, null, tone, type, v)) ?? b;
            if (outcome != "Good" && outcome != "Offended") outcome = "Flat";
            v["Good"] = outcome == "Good" ? 1f : 0f;
            v["Offended"] = outcome == "Offended" ? 1f : 0f;
            Holidays.NoteGreeted(c);
            NpcDisposition.Change(c, "HolidayGreet", 1, "festive greeting (" + type + ", " + outcome + ")", v);
            int mood;
            Disposition(out mood);
            string m = Face.LineMood(mood);   // v0.90.2
            string line = Holidays.GreetReply(c, o, type, outcome, m);
            Face.Request("HolidayGreet:" + outcome, outcome == "Good" ? "Hap" : outcome == "Offended" ? "Ang" : null, 3f, "festive greeting");
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Holidays: greeting {0} on {1}: fit {2:0.##} -> {3}.", type, o.Name, fit, outcome));
            PeekSpeak(said, SvcFill(line, tone, -1, null), null);
        }
    }
}
