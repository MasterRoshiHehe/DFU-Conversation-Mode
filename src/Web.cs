// Conversation Mode v0.41.0 - the Web (research/runtime-web-study.md, option B, user 2026-12-17).
//
// One place where "who is this NPC, who is the player, what just happened" is answered, and one editable text file
// (Web.txt) that says what those facts do. Every feature asks the Web instead of re-deriving groups, faction ids and
// per-group numbers on its own, so a new feature (or a line writer) automatically sees the whole web: skills, stats,
// factions, guilds, temples, archetypes, rep, opinion, memory, portrait tags, the event and the chosen tone.
//
// Conditions (also used by ApologyReasons.txt, unchanged): "PER >= 60", "Etiquette > 40", "Gold >= 100",
// "Race:Khajiit", "Member:1300", "Rep:Dibella >= 20", "Cloth:Exposed", "NpcArch:Lover", "NpcSocial:Nobility",
// "NpcGuild:Temple", "NpcFaction:1300", "NpcDeity:Dibella", "Is:<Group>", "Peek", "Event:Bust", "Tone:Blunt" ...
// (full list in Web.txt). A leading "!" negates. Rows join conditions with "&".
//
// Web.txt sections:
//   [Group:<Name>]  Any = c, c, ...   All = c, c, ...        a named group, tested with "Is:<Name>"
//   [Sum:<Name>]    <conds> = +n | -n | xn    (Base = n)     rows that match add / multiply, in file order
//   [First:<Name>]  <conds> = value          (Default = v)  the first matching row's value (number or word)
//   [List:<Name>]   <conds> = value                         every matching row's value, in file order
//   [Best:<Name>]   <conds> = Word: expr                    the word of the matching row with the highest score
// v0.42.0: a Sum row's value (and a Best row's score) may be an expression: numbers, any number name (STR, Level,
// Etiquette, Rep:Dibella, Disposition, the call's own values such as Used or Fit), + - * / ( ), min(a,b), max(a,b),
// trunc(a) (towards zero, like the old integer maths), clamp(a,lo,hi), abs(a), log10(a). In:<key> = how much the player
// belongs to a group (Guild:<g>, Temple, Deity:<god>, Social:<s>, Faction:<id>...; 0..1, known memberships only). "x" before it multiplies instead.
// A loose StreamingAssets/Mods/ConversationMode/Web.txt wins over the bundled one (no rebuild). A missing section
// means the built-in rule is used. While the tester log is on, a table that disagrees with the built-in rule it
// replaced logs one "[ConversationMode] Web:" line per NPC (expected after an intended edit, a bug otherwise).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;

namespace ConversationMode
{
    public static class Web
    {
        // ---------------- Data ----------------
        public class Cnd
        {
            public string Text, Head, Arg, Lhs, Op;
            public float Rhs;
            public bool Neg, NpcOnly, Bad;
            public Expr LhsEx;   // v0.46.1: a formula on the left of a comparison (e.g. trunc((PER + INT)/2) >= 40)
            public Expr RhsEx;   // v0.84.4: a name or formula on the right (e.g. Roll < Chance); before, only a number worked
            public string HeadKey, HeadColon;   // v0.92.2 perf: Head.ToLowerInvariant() and Head + ":" made once at parse, not per test
        }

        class Row { public List<Cnd> When = new List<Cnd>(); public string Value; public bool Mul, Set; public float Num; public bool IsNum; public string Label; public Expr Ex; }

        class Table
        {
            public string Kind, Name;
            public List<Row> Rows = new List<Row>();
            public bool Round;      // v0.46.7: [Sum:] "Round = yes" rounds the total (banker's, like Mathf.RoundToInt) before Min/Max
            public Expr Min, Max;   // v0.46.0: [Sum:] "Min = " / "Max = " clamp the result (numbers or formulas)
            public bool HasBase, HasDefault;
            public float Base;
            public string Default;
        }

        class Group { public List<Cnd> Any = new List<Cnd>(), All = new List<Cnd>(); public bool NpcOnly = true; }

        static readonly Dictionary<string, Table> tables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        // v0.92.2 perf: the same tables by kind, so a lookup needs no "Sum:" + name string per call
        static readonly Dictionary<string, Table> sumTables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Table> firstTables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Table> listTables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Table> bestTables = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, Table> KindTables(string kind)
        {
            if (string.Equals(kind, "Sum", StringComparison.OrdinalIgnoreCase)) return sumTables;
            if (string.Equals(kind, "First", StringComparison.OrdinalIgnoreCase)) return firstTables;
            if (string.Equals(kind, "List", StringComparison.OrdinalIgnoreCase)) return listTables;
            if (string.Equals(kind, "Best", StringComparison.OrdinalIgnoreCase)) return bestTables;
            return null;
        }
        // v0.92.2 perf: the parity / self-test bookkeeping (Seen, Mismatch) does nothing unless the self-test runs or the
        // tester log is on, so its strings (names, formatted numbers, joined lists) are only built then.
        static bool Watching { get { return Testing || (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn); } }
        static readonly Dictionary<string, Group> groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Cnd> parsed = new Dictionary<string, Cnd>(StringComparer.Ordinal);

        // What is being evaluated: the conversation, and optionally the event, the tone and the choice being weighed.
        public struct Ctx
        {
            public SocialContext C;
            public ContextualResponses.Ev E;
            public int Tone;          // -1 = none, 0 Polite, 1 Normal, 2 Blunt
            public string Choice;     // e.g. the smooth-talk kind
            public Dictionary<string, float> Vars;   // v0.42.0: the call's own numbers (Used, Fit, Goodwill...)
        }
        static Ctx Of(SocialContext c) { return new Ctx { C = c, Tone = -1 }; }

        // v0.90.1 (face audit B, user pick 16:21): a moment's kind (Hostile | Threat | Insult | Refusal | Gift | Praise |
        // Money | Warm | Cold | Covered | None) from [First:MomentKind] (Choice = the moment), so tables can key on
        // Kind:<word> instead of one row per moment name. A MomentKind row may not itself use Kind: (guarded).
        [ThreadStatic] static bool inKind;
        public static string MomentKind(SocialContext c, string moment)
        {
            return MomentKind(new Ctx { C = c, Tone = -1, Choice = moment });
        }
        static string MomentKind(Ctx x)
        {
            if (inKind || string.IsNullOrEmpty(x.Choice)) return "None";
            string memo;
            if (kindMemoOk && kindMemo.TryGetValue(x.Choice, out memo)) return memo;
            inKind = true;
            try
            {
                string k = First("MomentKind", x.C, x.E, x.Tone, x.Choice, x.Vars) ?? "None";
                if (kindMemoOk && kindMemo.Count < 2048) kindMemo[x.Choice] = k;
                return k;
            }
            catch { return "None"; }
            finally { inKind = false; }
        }

        // v0.92.2 perf: every Kind:<word> row used to run the whole [First:MomentKind] table (93 rows) again. When every
        // row of that table only reads the moment (Choice:...), its answer is a pure function of the moment, so it is
        // remembered per moment until Web.txt loads again. A MomentKind row reading anything else turns this off.
        static readonly Dictionary<string, string> kindMemo = new Dictionary<string, string>(StringComparer.Ordinal);
        static bool kindMemoOk;
        static bool MomentKindIsPure()
        {
            Table t;
            if (!firstTables.TryGetValue("MomentKind", out t)) return false;
            foreach (Row r in t.Rows)
                foreach (Cnd k in r.When)
                    if (k == null || k.Bad || k.Op != null || (k.HeadKey != "choice" && k.HeadKey != "true")) return false;
            return true;
        }

        public static string Stamp = "";   // v0.46.0: mod version + Web.txt hash (self-test runs once per stamp)
        public static bool Loaded { get { return tables.Count > 0 || groups.Count > 0; } }
        public static bool Has(string kind, string name) { return HasTable(kind, name); }

        // ---------------- Loading ----------------
        public static int LoadCount;   // v0.74.0: bumps on every Web.txt load (caches keyed to it)
        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            LoadCount++;
            tables.Clear(); variantChance = -1f;
            sumTables.Clear(); firstTables.Clear(); listTables.Clear(); bestTables.Clear();
            numNames.Clear(); kindMemo.Clear(); kindMemoOk = false;
            groups.Clear();
            Expr.Unknown.Clear();
            parsed.Clear();
            npcCache.Clear();
            string text = RefusalLines.ReadLines(mod, "Web.txt");
            if (string.IsNullOrEmpty(text)) { Debug.LogWarning("[ConversationMode] Web.txt not found: built-in rules only."); return; }
            // v0.46.0: the self-test runs again when the mod build or Web.txt changes.
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in text) { h ^= ch; h *= 16777619; }
                Stamp = typeof(Web).Assembly.GetName().Version + "|" + (mod != null && mod.ModInfo != null ? mod.ModInfo.ModVersion : "loose") + "|" + h.ToString("x8");
            }
            WebSelfTest.Hook();
            Table t = null;
            Group g = null;
            int lineNo = 0;
            foreach (string raw in text.Split('\n'))
            {
                lineNo++;
                string l = raw;
                int hash = l.IndexOf('#');
                if (hash >= 0) l = l.Substring(0, hash);
                l = l.Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string head = l.Substring(1, l.Length - 2).Trim();
                    int colon = head.IndexOf(':');
                    t = null; g = null;
                    if (colon <= 0) { Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": section without a kind: " + l); continue; }
                    string kind = head.Substring(0, colon).Trim(), name = head.Substring(colon + 1).Trim();
                    if (kind.Equals("Group", StringComparison.OrdinalIgnoreCase)) { g = new Group(); groups[name] = g; }
                    else if (kind.Equals("Sum", StringComparison.OrdinalIgnoreCase) || kind.Equals("First", StringComparison.OrdinalIgnoreCase) || kind.Equals("List", StringComparison.OrdinalIgnoreCase) || kind.Equals("Best", StringComparison.OrdinalIgnoreCase))
                    {
                        t = new Table { Kind = kind.Substring(0, 1).ToUpperInvariant() + kind.Substring(1).ToLowerInvariant(), Name = name };
                        tables[t.Kind + ":" + name] = t;
                        KindTables(t.Kind)[name] = t;
                    }
                    else Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": unknown section kind '" + kind + "'.");
                    continue;
                }
                int eq = AssignAt(l);
                if (eq <= 0) { Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": no '=' in '" + l + "'."); continue; }
                string lhs = l.Substring(0, eq).Trim(), rhs = l.Substring(eq + 1).Trim();
                if (g != null)
                {
                    List<Cnd> into = lhs.Equals("All", StringComparison.OrdinalIgnoreCase) ? g.All : lhs.Equals("Any", StringComparison.OrdinalIgnoreCase) ? g.Any : null;
                    if (into == null) { Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": groups take Any = / All =."); continue; }
                    foreach (string p in rhs.Split(',')) if (p.Trim().Length > 0) into.Add(Parse(p.Trim()));
                    continue;
                }
                if (t == null) continue;
                if (lhs.Equals("Base", StringComparison.OrdinalIgnoreCase)) { t.HasBase = float.TryParse(rhs, NumberStyles.Float, CultureInfo.InvariantCulture, out t.Base); continue; }
                if (lhs.Equals("Default", StringComparison.OrdinalIgnoreCase)) { t.HasDefault = true; t.Default = rhs; continue; }
                if (t.Kind == "Sum" && lhs.Equals("Round", StringComparison.OrdinalIgnoreCase)) { t.Round = rhs.Trim().ToLowerInvariant() != "no"; continue; }
                if (t.Kind == "Sum" && (lhs.Equals("Min", StringComparison.OrdinalIgnoreCase) || lhs.Equals("Max", StringComparison.OrdinalIgnoreCase)))
                {
                    string err;
                    Expr lim = Expr.Compile(rhs, out err);
                    if (lim == null) { Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": [Sum:" + t.Name + "] bad " + lhs + " '" + rhs + "': " + err + "."); continue; }
                    if (lhs.Equals("Min", StringComparison.OrdinalIgnoreCase)) t.Min = lim; else t.Max = lim;
                    continue;
                }
                Row r = new Row { Label = lhs, Value = rhs };
                foreach (string p in lhs.Split('&')) if (p.Trim().Length > 0) r.When.Add(Parse(p.Trim()));
                string v = rhs;
                if (t.Kind == "Best")
                {
                    int cl = v.IndexOf(':');
                    if (cl <= 0) { Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": [Best:" + t.Name + "] rows are 'conds = Word: score'."); continue; }
                    r.Value = v.Substring(0, cl).Trim();
                    v = v.Substring(cl + 1).Trim();
                }
                else if (v.StartsWith("x") || v.StartsWith("X") || v.StartsWith("*")) { r.Mul = true; v = v.Substring(1).Trim(); }
                else if (t.Kind == "Sum" && v.StartsWith("set ", StringComparison.OrdinalIgnoreCase)) { r.Set = true; v = v.Substring(4).Trim(); }   // v0.46.0: replaces the value so far
                r.IsNum = float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out r.Num);
                if ((t.Kind == "Sum" || t.Kind == "Best") && !r.IsNum)
                {
                    string err;
                    r.Ex = Expr.Compile(v, out err);
                    if (r.Ex == null) { Debug.LogWarning("[ConversationMode] Web.txt line " + lineNo + ": [" + t.Kind + ":" + t.Name + "] bad value '" + rhs + "': " + err + "."); continue; }
                }
                t.Rows.Add(r);
            }
            foreach (var kv in groups)
            {
                bool npc = true;
                foreach (Cnd k in kv.Value.Any) npc &= k.NpcOnly;
                foreach (Cnd k in kv.Value.All) npc &= k.NpcOnly;
                kv.Value.NpcOnly = npc;
            }
            kindMemoOk = MomentKindIsPure();
            int bad = 0;
            foreach (Cnd k in parsed.Values) if (k.Bad) { bad++; Debug.LogWarning("[ConversationMode] Web.txt: unknown condition '" + k.Text + "'."); }
            if (Expr.Unknown.Count > 0)
                Debug.Log("[ConversationMode] Web.txt: formula names that only the calling feature provides (0 otherwise): " + string.Join(", ", Expr.Unknown.ToArray()) + ".");
            Debug.Log("[ConversationMode] Web: " + groups.Count + " groups, " + tables.Count + " tables" + (bad > 0 ? ", " + bad + " unknown conditions" : "") + ".");
        }

        // The '=' that assigns (not part of >=, <=, !=, ==); the last one on the line.
        static int AssignAt(string l)
        {
            for (int i = l.Length - 1; i > 0; i--)
            {
                if (l[i] != '=') continue;
                char before = l[i - 1], after = i + 1 < l.Length ? l[i + 1] : ' ';
                if (before == '>' || before == '<' || before == '!' || before == '=' || after == '=') continue;
                return i;
            }
            return -1;
        }

        // ---------------- Conditions ----------------
        static readonly string[] Ops = { ">=", "<=", "!=", "==", ">", "<" };
        static readonly HashSet<string> NpcHeads = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "npcarch", "npcprimary", "npcsocial", "npcguild", "npcfaction", "npcdeity", "npcrace", "npcgender", "npcfears",
            "npcroyal", "npctype", "children", "npcownfaction", "npctag", "npcrole",
            "hasservice", "playercaptor",   // v0.99.36 prisoner overhaul
        };
        static readonly HashSet<string> KnownHeads = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "race", "gender", "member", "membergroup", "cloth", "look", "sameguild", "night", "children", "is", "flag", "fact",
            "peek", "lookevent", "event", "tone", "choice", "looktie", "refused", "lower", "playerclass", "true", "npcownfaction",
            "npcarch", "npcprimary", "npcsocial", "npcguild", "npcfaction", "npcdeity", "npcrace", "npcgender", "npcfears", "npcroyal", "npctype",
            "used", "tried", "pathetic", "offended", "throwout", "silent",   // v0.46.1
            "townsize",   // v0.53.0
            "npctag",     // v0.54.0
            "npcrole",    // v0.99.14 NpcRole:<word> (sidecar Look Role)
            "hasservice", "playercaptor",   // v0.99.36 HasService (a real service in this talk), PlayerCaptor (player in the prisoner's captors' guild)
            "age",        // v0.65.0
            "trustband", "tagband",   // v0.71.0 / v0.72.0
            "daymood", "timeofday",   // v0.79.0
            "place",      // v0.80.0 Place:<Tavern|Temple|...|Outside|Dungeon> (where the player is)
            "activity", "secondperson",   // v0.99.29 Activity:<word> (sidecar Activity list), SecondPerson:<Male|Female>
            "buildingfaction",   // v0.99.29 BuildingFaction:<id|name> (the building the player is in belongs to that faction or one under it)
            "dungeontype",   // v0.99.27 DungeonType:<Castle|Prison|Crypt|...|NoDungeon> (the dungeon the player is in; Castle = a royal castle block)
            "linepart", "linekey", "writertag", "face", "exclaim",   // v0.83.0 subtitle styles (the line now being shown)
            "month", "season", "moon", "darkmoon", "region", "regionrace",   // v0.88.0 calendar (Holidays.cs)
            "holiday", "holidayeve", "holidayafter", "daedraday", "holidaykeen", "holidaywhen",   // v0.88.0 holidays
            "kind",       // v0.90.1 face audit B: Kind:<word> = [First:MomentKind] of the call's Choice (the moment)
            "faceshown", "lastmoment",   // v0.90.3 face audit E: FaceShown:<Ang|Hap|Neutral|Rep>, LastMoment:<name> (trailing * allowed)
        };
        static readonly HashSet<string> KnownNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "STR", "INT", "WIL", "AGI", "END", "PER", "SPD", "LUC", "LEVEL", "GOLD", "FATIGUE", "HEALTH", "DISPOSITION", "OPINION",
            "SEVERITY", "BUSTED", "DISMISSED", "ARMOR", "TIMESMET", "BUILDINGQUALITY", "SERVICES", "TRUST", "FACTIONREP", "TAGNUDGE", "VAMPIRECLUE", "BONDED", "MEMGOOD", "MEMGRUDGE", "GRUDGEFORGIVE", "WITNESSBAD", "WITNESSGOOD", "AREAGOSSIP", "AREAREP", "DAYMOOD", "DAYSEED", "CLICK", "FEAR", "CLASSRESPECT", "RANK", "TRIES",
            // v0.42.0
            "BESTWEAPON", "BESTFIGHT", "BESTMAGIC", "BESTRANK", "ETIQUETTEMOD", "STREETWISEMOD", "APOLOGYTRIES", "SMOOTHTRIES",
            // v0.46.0
            "HASARCH", "ARCHINTENSITY", "ARCHNOTICE", "ARCHANGER", "ARCHHIT", "ARCHFORGIVE", "ARCHPATIENCE", "ARCHWARMTH", "ARCHCEILING",
            "ARCHSTARETOLERANCE", "ARCHGREED", "ARCHCOURAGE", "ARCHUNIQUE", "NPCSEED", "HOUR", "BRIBETRIES",
            // the call's own values (0 when the caller does not pass them)
            "USED", "PREF", "GOODWILL", "FIT", "APPEAL", "LIE",
            "TEMPER", "SEED", "ARCHTEMPER", "WITNESSES", "TAVERNNIGHT", "PROFILERUTHLESS", "NPCDISPOSITION", "LEGALREP",
            "GUILD", "GUILDRANK", "HEARSMORE", "NPCUNDERWORLD",
            "KNOWNRANK", "PIETY", "SAMERACE", "SMART", "EXTRA", "GREED",
            // v0.53.0 town talk
            "TOWNBUILDINGS", "TOWNTYPE", "TOWNHEAT", "TOWNHEARD",
            // v0.80.0 heard-not-seen witnesses (the caller's own values)
            "SENSE", "HEARD", "LINKED", "ALONE", "TOLD", "FIRSTTALK", "HOURSSINCE", "CLEAR", "NOTICED", "LEVEL", "LOUD", "WALLS", "DOORS", "DISTANCE", "SHRUG",
            // v0.81.0 avenge / approve
            "PEEKREFUSED",   // v0.84.0 peek request: refused, the small memory is active (1/0)
            "THREATSTODAY", "TOWNTHREATS", "GUARDNEAR",   // v0.86.9 intimidation balance
            "FEEL", "FEELSTART", "FEELINTENSITY",   // v0.87.0 face engine inner state
            "FACEHOSTILE", "FACEREQUESTS", "PREJUDICE", "TASTE",   // v0.90.3 face audit E: the face state + prejudice/taste for every table
            "DAYOFYEAR", "DAYOFMONTH", "MONTH",   // v0.88.0 calendar (the date the holiday lists are checked for)
            "VICTIMRELATION", "KIN", "SAMEBUILDING", "SAMEFACTION", "ENEMYFACTION", "RACEBASE", "VICTIMCHILD", "WITNESSCHILD", "PLAYERFEAR", "CANSTRIKE", "AVENGE",
        };
        public static bool KnownNumber(string s)
        {
            return KnownNumbers.Contains(s) || s.StartsWith("Rep:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Sum:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("In:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("TownAct:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Tag:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("TagTrue:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("NpcEvents:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("TownEvents:", StringComparison.OrdinalIgnoreCase) || IsSkill(s);
        }

        // v0.84.4 self-check: conditions the parser could not read (they are never true; this hid every peek "yes").
        internal static string BadConditions()
        {
            var l = new List<string>();
            foreach (Cnd k in parsed.Values) if (k.Bad) l.Add(k.Text);
            return l.Count == 0 ? "ok" : "FAIL " + l.Count + " unknown: " + string.Join(" | ", l.ToArray());
        }

        public static Cnd Parse(string s)
        {
            Cnd k;
            if (parsed.TryGetValue(s, out k)) return k;
            k = new Cnd { Text = s };
            string body = s.Trim();
            if (body.StartsWith("!")) { k.Neg = true; body = body.Substring(1).Trim(); }
            foreach (string o in Ops)
            {
                int i = body.IndexOf(o, StringComparison.Ordinal);
                if (i <= 0) continue;
                k.Op = o;
                k.Lhs = body.Substring(0, i).Trim();
                string rhsText = body.Substring(i + o.Length).Trim();
                if (!float.TryParse(rhsText, NumberStyles.Float, CultureInfo.InvariantCulture, out k.Rhs))
                {
                    // v0.84.4 (user 05:03: every peek was refused): "Roll < Chance" was an unknown condition, so it was never true.
                    string rerr = null;
                    k.RhsEx = rhsText.Length > 0 ? Expr.Compile(rhsText, out rerr) : null;
                    if (k.RhsEx == null || rerr != null) { k.RhsEx = null; k.Bad = true; }
                    else if (System.Text.RegularExpressions.Regex.IsMatch(rhsText, @"^[A-Za-z_][A-Za-z0-9_:]*$") && !KnownNumber(rhsText) && !Expr.Unknown.Contains(rhsText)) Expr.Unknown.Add(rhsText);
                }
                // Rep:<faction name> may hold spaces ("Rep:Temple of Dibella"); anything else with operators or brackets is a formula.
                bool plain = true;
                if (!k.Lhs.StartsWith("Rep:", StringComparison.OrdinalIgnoreCase) && !k.Lhs.StartsWith("In:", StringComparison.OrdinalIgnoreCase))
                    foreach (char ch in k.Lhs) if (!(char.IsLetterOrDigit(ch) || ch == '_' || ch == ':')) { plain = false; break; }
                if (!plain)
                {
                    string err;
                    k.LhsEx = Expr.Compile(k.Lhs, out err);
                    if (err != null) k.Bad = true;
                }
                // v0.46.0: a name the Web does not know is the calling feature's own number (0 when not passed).
                else if (!KnownNumber(k.Lhs) && !Expr.Unknown.Contains(k.Lhs)) Expr.Unknown.Add(k.Lhs);
                break;
            }
            if (k.Op == null)
            {
                int colon = body.IndexOf(':');
                k.Head = colon > 0 ? body.Substring(0, colon).Trim() : body;
                k.Arg = colon > 0 ? body.Substring(colon + 1).Trim() : "";
                if (!KnownHeads.Contains(k.Head)) k.Bad = true;
                k.NpcOnly = NpcHeads.Contains(k.Head);
                if (k.Head.Equals("is", StringComparison.OrdinalIgnoreCase)) k.NpcOnly = false;   // resolved per group at test time
                k.HeadKey = k.Head.ToLowerInvariant();
                k.HeadColon = k.Head + ":";
            }
            parsed[s] = k;
            return k;
        }

        static bool IsSkill(string s)
        {
            try { Enum.Parse(typeof(DFCareer.Skills), s, true); return true; }
            catch { return false; }
        }

        // ApologyReasons.txt and anything else with a single condition string.
        public static bool Cond(string cnd, SocialContext c, ContextualResponses.Ev e = null)
        {
            return Test(Parse(cnd), new Ctx { C = c, E = e, Tone = -1 });
        }

        static int depth;
        public static bool Test(Cnd k, Ctx x)
        {
            if (k == null) return false;
            bool v;
            try { v = k.Op != null ? Compare(k, x) : Flag(k, x); }
            catch { v = false; }
            return k.Neg ? !v : v;
        }

        static bool AllTrue(List<Cnd> list, Ctx x)
        {
            foreach (Cnd k in list) if (!Test(k, x)) return false;
            return true;
        }

        static bool Compare(Cnd k, Ctx x)
        {
            float val;
            if (k.LhsEx != null) val = k.LhsEx.Eval(x);
            else { bool unknown; val = NumberRaw(k.Lhs, x, out unknown); if (unknown) return false; }   // v0.92.2: as the old throw (Test -> false)
            float rhs = k.RhsEx != null ? k.RhsEx.Eval(x) : k.Rhs;
            switch (k.Op)
            {
                case ">=": return val >= rhs;
                case "<=": return val <= rhs;
                case ">": return val > rhs;
                case "<": return val < rhs;
                case "!=": return val != rhs;
                default: return val == rhs;
            }
        }

        static bool Flag(Cnd k, Ctx x)
        {
            SocialContext c = x.C;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            string arg = k.Arg;
            switch (k.HeadKey ?? k.Head.ToLowerInvariant())
            {
                case "true": return true;
                case "is": return Is(arg, c, x);
                // ---- the player ----
                case "race": return Same(GlanceChecks.PlayerRace(), arg);
                case "gender": return Same(p.Gender.ToString(), arg);
                case "playerclass": return p.Career != null && Same(p.Career.Name, arg);
                case "member": { int id = FactionId(arg); return id != 0 && IsMember(id); }
                case "membergroup": return MemberOfGroup(arg);
                case "cloth": case "look":
                {
                    List<string> tags = c != null && c.Main != null ? c.Main.LowerTagVariants() : null;
                    if (tags == null) return false;
                    foreach (string t in tags)
                        if (t.StartsWith(k.HeadColon ?? k.Head + ":", StringComparison.OrdinalIgnoreCase) && t.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    return false;
                }
                case "sameguild": { bool member; Retaliation.GuildRank(c, out member); return member; }
                case "looktie": return ContextualResponses.LookTie(c);
                case "night": { int h = DaggerfallUnity.Instance.WorldTime.Now.Hour; return h >= 20 || h < 5; }
                case "refused": return ConversationModeMain.Refused;
                case "linepart": return SubtitleStyle.LinePart(arg);   // v0.83.0: any colon part of the picked line section
                case "linekey": return SubtitleStyle.LineKey(arg);     // v0.83.0: the section starts with this
                case "writertag": return SubtitleStyle.HasWriterTag(arg);
                case "face": return SubtitleStyle.Face(arg);           // v0.83.0: Ang | Hap | None (face mood set for this line)
                case "exclaim": return SubtitleStyle.Exclaim;
                case "lower": return c != null && c.Lower;
                case "silent": return c != null && c.Silent;   // v0.46.0: the silent treatment
                // ---- the NPC ----
                case "children": return c != null && c.InChain(514);
                case "townsize": return Same(TownTalk.Size(c), arg);   // v0.53.0 town talk groundwork
                case "npctag": return c != null && c.HasTag(arg);   // v0.54.0 our NPCFR JSON "NpcTags"
                case "npcrole": return c != null && c.Role != null && Same(c.Role, arg);   // v0.99.14 sidecar Look Role (the bard fix)
                // v0.99.36 PRISONER OVERHAUL: HasService = this talk offers a real service (shop, training, cure... not only a quest);
                // PlayerCaptor = the player belongs to a guild of the place holding this prisoner (its captors).
                case "hasservice": return c != null && ReferenceEquals(c, Social.Current) && ConversationModeMain.CurrentServices.Exists(sv => sv != null && !sv.Quest);
                case "playercaptor":
                    if (c == null || c.CaptorChain == null) return false;
                    try { foreach (int id in c.CaptorChain) { var g = GameManager.Instance.GuildManager.GetGuild(id); if (g != null && g.IsMember()) return true; } } catch { }
                    return false;
                case "trustband": return c != null && Same(NpcTrust.Band(c, x.Tone), arg);   // v0.71.0 system 3
                case "daymood": return c != null && Same(DayMood.Word(c) ?? "None", arg);   // v0.79.0 DayMood:<Grumpy|Cheerful|Hurried|Tired|None>
                case "timeofday": return Same(DayMood.TimeOfDay(), arg);   // v0.79.0 TimeOfDay:<Dawn|Day|Evening|Night>
                case "activity": return c != null && c.HasActivity(arg) && !(IsChild(c) && Array.IndexOf(ConversationModeMain.ActivityLewd, arg) >= 0);   // v0.99.29 (children: code guard)
                case "secondperson": return c != null && c.SecondPerson != null && !IsChild(c) && Same(c.SecondPerson, arg);   // v0.99.29
                case "buildingfaction": return InBuildingOf(FactionId(arg));   // v0.99.29 (Red Lantern prisoners)
                case "dungeontype": return Same(DungeonWord(), arg);   // v0.99.27 (Role Prisoner: where the prisoner is held)
                case "place": return Same(PlaceWord(), arg);   // v0.80.0 witness hearing (tavern noise, quiet temple)
                case "month": case "season": case "moon": case "darkmoon": case "region": case "regionrace":
                case "holiday": case "holidayeve": case "holidayafter": case "daedraday": case "holidaykeen": case "holidaywhen":
                    return Holidays.Cond(k.HeadKey ?? k.Head.ToLowerInvariant(), arg, c);   // v0.88.0 calendar + holidays
                case "tagband":   // v0.72.0 system 4: TagBand:<Tag>:<Band>, the band of the score this NPC heard
                {
                    int cut = arg != null ? arg.IndexOf(':') : -1;
                    if (c == null || cut <= 0) return false;
                    return Same(PlayerTags.Band(c, PlayerTags.HeardBy(c, PlayerTags.Index(arg.Substring(0, cut)))), arg.Substring(cut + 1));
                }
                case "age": return c != null && Same(NpcAge.Stage(c), arg);   // v0.65.0 life stage (Child/Young/Adult/Mature/Elderly)
                case "npcarch":
                {
                    NpcArch a = Archetypes.For(c);
                    return a != null && (Same(a.Primary.ToString(), arg) || (a.Intensity >= 1f && Same(a.Secondary.ToString(), arg)));
                }
                case "npcprimary": { NpcArch a = Archetypes.For(c); return a != null && Same(a.Primary.ToString(), arg); }
                case "npcfears": { NpcArch a = Archetypes.For(c); return a != null && a.Fears(arg); }
                case "npcsocial": return c.SocialGroup >= 0 && Same(((FactionFile.SocialGroups)c.SocialGroup).ToString(), arg);
                case "npcguild":
                    if (Same(arg, "Temple")) return Retaliation.Deity(c) != null;
                    foreach (int gg in c.GuildGroups) if (Same(((FactionFile.GuildGroups)gg).ToString(), arg)) return true;
                    return false;
                case "npctype":
                    foreach (int ft in c.FactionTypes) if (Same(((FactionFile.FactionTypes)ft).ToString(), arg)) return true;
                    return false;
                case "npcownfaction": { int id = FactionId(arg); return id != 0 && c.NpcFaction == id; }   // v0.42.0: its own faction, not a parent
                case "npcfaction": { int id = FactionId(arg); return id != 0 && c.InChain(id); }
                case "npcdeity": return Same(Retaliation.Deity(c), arg);
                case "npcrace": return Same(c.RaceShown ?? AboutTalk.RaceDisplay(c.Race), arg);
                case "npcgender": return c.Gender >= 0 && Same(((Genders)c.Gender).ToString(), arg);
                case "npcroyal": return Retaliation.IsRoyal(c);
                // ---- memory ----
                case "flag": return c != null && c.Npc != null && c.Npc.Flags != null && c.Npc.Flags.Contains(arg);
                case "fact": return c != null && c.Npc != null && c.Npc.Facts != null && c.Npc.Facts.Contains(arg);
                // ---- the moment ----
                case "peek": return x.E != null && x.E.Peek;
                case "lookevent": return x.E != null && x.E.Peek && x.E.K != ContextualResponses.Kind.Dismiss;
                case "event": return x.E != null && Same(x.E.K.ToString(), arg);
                case "tone": return x.Tone >= 0 && Same(ContextualResponses.ToneName(x.Tone), arg);
                case "choice":   // v0.90.0: a trailing * matches every choice that starts with the rest (Choice:Punched:*)
                    if (x.Choice == null) return false;
                    if (arg.EndsWith("*")) return x.Choice.Replace(" ", "").StartsWith(arg.Substring(0, arg.Length - 1).Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
                    return Same(x.Choice, arg);
                case "kind": return x.Choice != null && Same(MomentKind(x), arg);   // v0.90.1
                case "faceshown": return Same(Face.ShownWord, arg);   // v0.90.3
                case "lastmoment":
                {
                    string lm = Face.LastMomentNow;
                    if (lm == null) return false;
                    if (arg.EndsWith("*")) return lm.StartsWith(arg.Substring(0, arg.Length - 1), StringComparison.OrdinalIgnoreCase);
                    return Same(lm, arg);
                }
                case "used": return x.E != null && x.E.Used.Contains(arg);   // v0.46.0: a response already used this moment
                case "tried": return x.E != null && x.E.Tried.Contains(arg);
                case "pathetic": return x.E != null && x.E.Pathetic;
                case "offended": return x.E != null && x.E.Offended;
                case "throwout": return x.E != null && x.E.ThrowOut;
            }
            return false;
        }

        static readonly DFCareer.Skills[] WeaponSkills = { DFCareer.Skills.LongBlade, DFCareer.Skills.ShortBlade, DFCareer.Skills.Axe, DFCareer.Skills.BluntWeapon, DFCareer.Skills.Archery };

        static int BestOf(PlayerEntity p, params DFCareer.Skills[] list)
        {
            int b = 0;
            foreach (DFCareer.Skills s in list) b = Mathf.Max(b, p.Skills.GetLiveSkillValue(s));
            return b;
        }

        // v0.92.2 perf: what a number name is (upper-case form, prefix kind, trimmed argument, skill), worked out once per
        // name instead of on every evaluation (ToUpperInvariant, Substring/Trim and Enum.Parse allocated or threw each time).
        sealed class NumName
        {
            public string Upper, Arg;
            public int Prefix;   // 0 none, 1 Sum:, 2 NpcEvents:, 3 TownEvents:, 4 TagTrue:, 5 Tag:, 6 TownAct:, 7 In:, 8 Rep:
            public bool SkillTried, SkillOk;
            public DFCareer.Skills Skill;
        }
        static readonly Dictionary<string, NumName> numNames = new Dictionary<string, NumName>(StringComparer.Ordinal);
        static readonly string[] NumPrefixes = { null, "Sum:", "NpcEvents:", "TownEvents:", "TagTrue:", "Tag:", "TownAct:", "In:", "Rep:" };

        static NumName NameOf(string lhs)
        {
            NumName n;
            if (numNames.TryGetValue(lhs, out n)) return n;
            n = new NumName { Upper = lhs.ToUpperInvariant() };
            for (int i = 1; i < NumPrefixes.Length; i++)
                if (lhs.StartsWith(NumPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    n.Prefix = i;
                    n.Arg = lhs.Substring(NumPrefixes[i].Length).Trim();
                    if (i == 1) n.Arg = "Sum:" + n.Arg;   // the [Sum:] table key
                    break;
                }
            if (numNames.Count < 4096) numNames[lhs] = n;
            return n;
        }

        // Callers outside the Web get the old behaviour: a name that is nothing throws (as Enum.Parse did).
        public static float Number(string lhs, Ctx x)
        {
            bool unknown;
            float v = NumberRaw(lhs, x, out unknown);
            if (unknown) throw new ArgumentException("'" + lhs + "' is not a Web number name");
            return v;
        }

        // unknown = true where the old code threw from Enum.Parse (not a number name, not a skill); the callers treat it
        // exactly as they treated that exception (0 in a formula, false in a comparison), without the cost of throwing.
        static float NumberRaw(string lhs, Ctx x, out bool unknown)
        {
            unknown = false;
            SocialContext c = x.C;
            PlayerEntity p = GameManager.Instance.PlayerEntity;
            float var;
            if (x.Vars != null && x.Vars.TryGetValue(lhs, out var)) return var;
            NumName nn = NameOf(lhs);
            switch (nn.Upper)
            {
                case "USED": case "PREF": case "GOODWILL": case "FIT": case "APPEAL": case "LIE":
                case "TEMPER": case "SEED": case "ARCHTEMPER": case "TAVERNNIGHT": case "PROFILERUTHLESS":
                case "GUILD": case "GUILDRANK": case "HEARSMORE": case "NPCUNDERWORLD":
                case "KNOWNRANK": case "PIETY": case "SAMERACE": case "EXTRA": case "GREED": return 0f;
                case "SMART": return 1f;
                case "WITNESSES": return Retaliation.Witnesses();   // v0.92.4: live bystander count (own-number Witnesses still wins)
                case "NPCDISPOSITION": return c != null ? c.Disposition : 0;
                case "LEGALREP": return Retaliation.LegalRepPublic();
                case "BESTWEAPON": return BestOf(p, WeaponSkills);
                case "BESTFIGHT": return Mathf.Max(BestOf(p, WeaponSkills), p.Skills.GetLiveSkillValue(DFCareer.Skills.HandToHand));
                case "BESTMAGIC": return BestOf(p, DFCareer.Skills.Destruction, DFCareer.Skills.Mysticism);
                case "BESTRANK":
                {
                    int best = 0;
                    try { foreach (IGuild g in GameManager.Instance.GuildManager.GetMemberships()) best = Mathf.Max(best, g.Rank); } catch { }
                    return best;
                }
                case "ETIQUETTEMOD": return c != null ? SocialActs.EtiquetteMod(c) : 0;
                case "STREETWISEMOD": return c != null ? SocialActs.StreetwiseMod(c) : 0;
                case "APOLOGYTRIES": return x.E != null ? x.E.ApologyTries : 0;
                case "SMOOTHTRIES": return x.E != null ? x.E.SmoothTries : 0;
                case "BRIBETRIES": return x.E != null ? x.E.BribeTries : 0;
                case "STR": return p.Stats.LiveStrength;
                case "INT": return p.Stats.LiveIntelligence;
                case "WIL": return p.Stats.LiveWillpower;
                case "AGI": return p.Stats.LiveAgility;
                case "END": return p.Stats.LiveEndurance;
                case "PER": return p.Stats.LivePersonality;
                case "SPD": return p.Stats.LiveSpeed;
                case "LUC": return p.Stats.LiveLuck;
                case "LEVEL": return p.Level;
                case "ARMOR":   // v0.55.2: the player's worn armour, averaged over the body: 0 naked/clothes, 3 leather, 9 steel, 21 daedric
                    {
                        sbyte[] av = p.ArmorValues;
                        if (av == null || av.Length == 0) return 0f;
                        float sum = 0f;
                        foreach (sbyte a in av) sum += Mathf.Max(0, 100 - a) / 5f;
                        return sum / av.Length;
                    }
                case "GOLD": return p.GoldPieces;
                case "FATIGUE": return p.MaxFatigue > 0 ? 100f * p.CurrentFatigue / p.MaxFatigue : 100f;
                case "HEALTH": return p.MaxHealth > 0 ? 100f * p.CurrentHealth / p.MaxHealth : 100f;
                case "DISPOSITION": return SocialActs.Disposition();
                case "OPINION": return c != null && c.Npc != null ? c.Npc.Opinion : 0;
                case "BUSTED": return c != null && c.Npc != null ? c.Npc.Busted : 0;
                case "PEEKREFUSED": return Peek.RefusedActive(c) ? 1f : 0f;   // v0.84.0
                case "THREATSTODAY": return SocialActs.ThreatsToday(c);   // v0.86.9: earlier threats at this NPC today
                case "TOWNTHREATS": return TownTalk.ThreatCount(c);       // v0.86.9: threats the town has heard of lately (decaying)
                case "GUARDNEAR": return Retaliation.GuardsNear();        // v0.86.9: guards within earshot
                case "FEEL": return Face.Feel;                             // v0.87.0 face engine: what the NPC feels now (-100..100, hidden)
                case "FEELSTART": return Face.FeelStart;
                case "FEELINTENSITY": return Face.Intensity;
                case "FACEHOSTILE": return Face.HostileNow;                 // v0.90.3: hostile moments this talk (0 outside the face's talk)
                case "FACEREQUESTS": return Face.RequestsNow;
                case "PREJUDICE": try { return c != null && Prejudice.Enabled ? Prejudice.Level(c) : 0; } catch { return 0; }   // 0 warm .. 3 hostile to the player's race
                case "TASTE": return c != null ? Tastes.Score(c) : 0f;   // likes minus dislikes of the player's groups/traits (archetype)
                case "DISMISSED": return c != null && c.Npc != null ? c.Npc.Dismissed : 0;
                // v0.60.6: a cause the player knows about: a mark left in THIS conversation, or the NPC saying out loud
                // that it is about something earlier today ([Refused:Earlier] brush-off)
                case "TALKCAUSE": return c != null && c.Npc != null && (c.Npc.Busted > c.BustedAtOpen || c.Npc.Dismissed > c.DismissedAtOpen || NpcDisposition.NetToday(c.Npc.Key) < c.NetAtOpen) ? 1f : 0f;
                case "EARLIERSAID": return ContextualResponses.EarlierSaid ? 1f : 0f;
                case "AGEYEARS": return c != null ? NpcAge.Years(c) : 0f;   // v0.65.0 race-scaled years (seeded)
                case "TIMESMET": return c != null && c.Npc != null ? c.Npc.TimesMet : 0;
                case "BUILDINGQUALITY":   // v0.70.0: the building's quality (1..20, 0 outside), as the game shows it on shop signs
                    try { var pee = GameManager.Instance.PlayerEnterExit; return pee != null && pee.IsPlayerInsideBuilding ? pee.BuildingDiscoveryData.quality : 0; } catch { return 0; }
                case "SERVICES": return ConversationModeMain.CurrentServices.Count;
                case "BONDED": return c != null && LongMemory.Bonded(c.Npc) ? 1 : 0;    // v0.74.0 system 7
                case "AREAGOSSIP": return AreaOpinion.Number(c, true);   // v0.76.1 system 9 (hidden)
                case "AREAREP": return AreaOpinion.Number(c, false);
                case "DAYOFYEAR": case "DAYOFMONTH": case "MONTH": return Holidays.Number(nn.Upper);   // v0.88.0
                case "DAYMOOD": return DayMood.Value(c);   // v0.79.0 hidden day mood (-10..10)
                case "DAYSEED": return DayMood.Seed(c);    // v0.79.0 -1..1 per NPC per day
                case "WITNESSBAD": return Witness.Sum(c, -1);    // v0.76.0 system 8: severity of bad acts it saw (window)
                case "WITNESSGOOD": return Witness.Sum(c, 1);
                case "MEMGOOD": return c != null ? LongMemory.Sum(c.Npc, 1) : 0;         // strength of good key memories
                case "MEMGRUDGE": return c != null ? LongMemory.Sum(c.Npc, -1) : 0;      // strength of grudge key memories
                case "GRUDGEFORGIVE": return c != null && c.Npc != null ? LongMemory.Forgive(c.Npc) : 0;   // >= 1 = forgiven
                case "TRUST": return NpcTrust.Score(c, x.Tone);         // v0.71.0 system 3 ([Sum:Trust])
                case "FACTIONREP": return NpcTrust.FactionRep(c);       // v0.71.0 rep with the NPC's own faction
                case "VAMPIRECLUE":   // v0.73.0: revealed-record clue level about this NPC being a vampire (fact "VampireClue"; nothing sets it yet)
                {
                    if (c == null || c.Npc == null) return 0f;
                    var vf = AboutTalk.FactsByKey(c.Npc.Key, false);
                    string vs; float vc;
                    return vf != null && vf.TryGetValue("VampireClue", out vs) && float.TryParse(vs, NumberStyles.Float, CultureInfo.InvariantCulture, out vc) ? vc : 0f;
                }
                case "TAGNUDGE": return PlayerTags.Nudge(c);            // v0.72.0 system 4 (capped disposition nudge from heard tags)   // v0.70.0: service rows this NPC offers right now
                case "SEVERITY": return x.E != null ? x.E.Severity : 0;
                case "TRIES": return x.E != null ? x.E.ApologyTries + x.E.SmoothTries : 0;
                case "FEAR": return c != null ? FactionFeelings.Fear(c.Tm) : 0f;
                case "CLASSRESPECT": return c != null ? GlanceChecks.ClassRespect(c) : 0f;
                case "RANK": { bool m; return c != null ? Retaliation.GuildRank(c, out m) : 0; }
                // v0.46.0: the NPC's archetype parameters (ArchetypeTable.txt, blended by intensity); HasArch 0 = none
                case "HASARCH": return Archetypes.For(c) != null ? 1f : 0f;
                case "ARCHINTENSITY": { NpcArch a = Archetypes.For(c); return a != null ? a.Intensity : 0f; }
                case "ARCHNOTICE": { NpcArch a = Archetypes.For(c); return a != null ? a.Notice : 0.5f; }
                case "ARCHANGER": { NpcArch a = Archetypes.For(c); return a != null ? a.Anger : 0.3f; }
                case "ARCHHIT": { NpcArch a = Archetypes.For(c); return a != null ? a.Hit : 0.15f; }
                case "ARCHFORGIVE": { NpcArch a = Archetypes.For(c); return a != null ? a.Forgive : 1f; }
                case "ARCHPATIENCE": { NpcArch a = Archetypes.For(c); return a != null ? a.Patience : 1f; }
                case "ARCHWARMTH": { NpcArch a = Archetypes.For(c); return a != null ? a.Warmth : 0f; }
                case "ARCHCEILING": { NpcArch a = Archetypes.For(c); return a != null ? a.Ceiling : 30f; }
                case "ARCHSTARETOLERANCE": { NpcArch a = Archetypes.For(c); return a != null ? a.StareTolerance : 0.5f; }
                case "ARCHGREED": { NpcArch a = Archetypes.For(c); return a != null ? a.Greed : 0.4f; }
                case "ARCHCOURAGE": { NpcArch a = Archetypes.For(c); return a != null ? a.Courage : 0.5f; }
                case "ARCHUNIQUE": { NpcArch a = Archetypes.For(c); return a != null && a.Unique != 0 ? 1f : 0f; }
                case "NPCSEED": return c != null && c.Npc != null ? SocialActs.Seeded(c.Npc.Key, 0, 0) : 0.5f;
                case "TOWNBUILDINGS": return TownTalk.Buildings();   // v0.53.0 town talk groundwork
                case "TOWNTYPE": return TownTalk.LocType();
                case "TOWNHEAT": return TownTalk.Heat(c);
                case "TOWNHEARD": return TownTalk.Heard(c);
                case "HOUR": try { return DaggerfallUnity.Instance.WorldTime.Now.Hour; } catch { return 12f; }
            }
            // v0.46.0: Sum:<Name> = another [Sum:] table's value in the same moment (its start 0).
            switch (nn.Prefix)
            {
                case 1:
                {
                    Table st;
                    if (depth > 8 || !tables.TryGetValue(nn.Arg, out st)) return 0f;
                    depth++;
                    try
                    {
                        float v = st.HasBase ? st.Base : 0f;
                        foreach (Row r in st.Rows)
                        {
                            if (!AllTrue(r.When, x)) continue;
                            float n = r.Ex != null ? r.Ex.Eval(x) : r.Num;
                            v = r.Set ? n : r.Mul ? v * n : v + n;
                        }
                        if (st.Round) v = Mathf.Round(v);
                        if (st.Min != null) v = Mathf.Max(v, st.Min.Eval(x));
                        if (st.Max != null) v = Mathf.Min(v, st.Max.Eval(x));
                        return v;
                    }
                    finally { depth--; }
                }
                case 2:   // v0.69.0: stored events of one kind for this NPC
                    return c != null && c.Npc != null ? Events.CountNpc(c.Npc.Key, nn.Arg, 0) : 0f;
                case 3:   // v0.69.0: stored events of one kind in this town
                    return Events.CountTown(TownTalk.TownKey(), nn.Arg);
                case 4:   // v0.72.0: the player's true tag score (global)
                    return PlayerTags.True(PlayerTags.Index(nn.Arg));
                case 5:   // v0.72.0: the tag score this NPC has heard
                    return PlayerTags.HeardBy(c, PlayerTags.Index(nn.Arg));
                case 6:   // v0.53.0: weight of one act in town gossip
                    return TownTalk.Act(c, nn.Arg);
                case 7:   // v0.42.4: Disposition.PlayerIn keys
                    return NpcDisposition.PlayerIn(nn.Arg, c != null ? c.Tm : TalkManager.Instance);
                case 8:
                {
                    int id = FactionId(nn.Arg);
                    return id != 0 ? p.FactionData.GetReputation(id) : 0;
                }
            }
            if (!nn.SkillTried)
            {
                nn.SkillTried = true;
                try { nn.Skill = (DFCareer.Skills)Enum.Parse(typeof(DFCareer.Skills), lhs, true); nn.SkillOk = true; }
                catch { nn.SkillOk = false; }
            }
            if (!nn.SkillOk) { unknown = true; return 0f; }
            return p.Skills.GetLiveSkillValue(nn.Skill);
        }

        // ---------------- Groups ----------------
        // NPC-only groups are cached per conversation (they cannot change while talking).
        static SocialContext npcCacheCtx;
        static readonly Dictionary<string, bool> npcCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public static bool HasGroup(string name) { return groups.ContainsKey(name); }

        public static bool Is(string name, SocialContext c) { return Is(name, c, Of(c)); }

        static bool Is(string name, SocialContext c, Ctx x)
        {
            Group g;
            if (!groups.TryGetValue(name, out g)) return false;
            if (g.NpcOnly && c != null)
            {
                if (npcCacheCtx != c) { npcCache.Clear(); npcCacheCtx = c; }
                bool cached;
                if (npcCache.TryGetValue(name, out cached)) return cached;
            }
            if (depth > 8) return false;   // a group that names itself
            depth++;
            bool v;
            try
            {
                v = AllTrue(g.All, x);
                if (v && g.Any.Count > 0)
                {
                    bool any = false;
                    foreach (Cnd k in g.Any) if (Test(k, x)) { any = true; break; }
                    v = any;
                }
            }
            finally { depth--; }
            if (g.NpcOnly && c != null) npcCache[name] = v;
            return v;
        }

        // A group, or the built-in answer when Web.txt has no such group.
        // The child-safety guard (kept in code on purpose): faction 514 (Children) is ALWAYS a child, whatever Web.txt
        // says; Web.txt [Group:Children] can only add more NPCs, never remove one.
        // v0.80.0: the building type the player is in (DFLocation.BuildingTypes name), "Dungeon" or "Outside".
        public static string PlaceWord()
        {
            try
            {
                var pe = GameManager.Instance.PlayerEnterExit;
                if (pe.IsPlayerInsideBuilding) return pe.BuildingType.ToString();
                return pe.IsPlayerInsideDungeon ? "Dungeon" : "Outside";
            }
            catch { return "Outside"; }
        }

        // v0.99.27: the dungeon the player is in: "Castle" inside a royal castle block (Daggerfall, Wayrest, Sentinel),
        // else the DFRegion.DungeonTypes name (Prison, Crypt, OrcStronghold ...); "NoDungeon" outside any dungeon.
        public static string DungeonWord()
        {
            try
            {
                var pe = GameManager.Instance.PlayerEnterExit;
                if (!pe.IsPlayerInsideDungeon) return "NoDungeon";
                if (pe.IsPlayerInsideDungeonCastle) return "Castle";
                return GameManager.Instance.PlayerGPS.CurrentLocation.MapTableData.DungeonType.ToString();
            }
            catch { return "NoDungeon"; }
        }

        // v0.99.29 (user 12-23 07:13 local: prisoners in the Red Lantern): the building the player is in has this faction
        // (BuildingDiscoveryData.factionID) or a faction under it. False outside buildings or for id 0.
        public static bool InBuildingOf(int id)
        {
            if (id == 0) return false;
            try
            {
                var pe = GameManager.Instance.PlayerEnterExit;
                if (pe == null || !pe.IsPlayerInsideBuilding) return false;
                int f = pe.BuildingDiscoveryData.factionID;
                var fd = GameManager.Instance.PlayerEntity.FactionData;
                for (int i = 0; i < 8 && f != 0; i++)
                {
                    if (f == id) return true;
                    DaggerfallConnect.Arena2.FactionFile.FactionData d;
                    if (!fd.GetFactionData(f, out d) || d.parent == f) break;
                    f = d.parent;
                }
            }
            catch { }
            return false;
        }

        public static bool IsChild(SocialContext c)
        {
            return c != null && (c.InChain(514) || Is("Children", c));
        }

        // v0.48.0: Web.txt only (no old value to compare), for the rules the self-test verified.
        public static bool Is(string name, SocialContext c, ContextualResponses.Ev e, string choice = null)
        {
            return e == null && choice == null ? Is(name, c) : Is(name, c, new Ctx { C = c, E = e, Tone = -1, Choice = choice });
        }

        // v0.67.23 (tone audit): a group evaluated with the live tone, so Tone: rows (also inside the [Sum:] tables it reads) can fire.
        public static bool IsTone(string name, SocialContext c, int tone)
        {
            return Is(name, c, new Ctx { C = c, E = null, Tone = tone, Choice = null });
        }

        public static bool Is(string name, SocialContext c, bool builtIn, ContextualResponses.Ev e = null, string choice = null)
        {
            if (!groups.ContainsKey(name)) return builtIn;
            bool v = e == null && choice == null ? Is(name, c) : Is(name, c, new Ctx { C = c, E = e, Tone = -1, Choice = choice });
            if (Watching)
            {
                Seen("Group:" + name);
                if (v != builtIn) Mismatch("Group:" + name, c, v ? "yes" : "no", builtIn ? "yes" : "no");
            }
            return v;
        }

        // ---------------- Tables ----------------
        // [Sum:<name>]: start (or Base) with every matching row added / multiplied in file order. builtIn = the value the
        // old hard-coded rule gave (used when the table is missing, and compared while the tester log is on).
        // v0.44.3: the old built-in rule was removed after a clean test round (no "Web:" mismatch in the tester logs);
        // Web.txt is now the only rule. Without the table the call gives its start value.
        public const float NoBuiltIn = float.NaN;

        public static float Sum(string name, SocialContext c, float start, float builtIn, ContextualResponses.Ev e = null, int tone = -1, string choice = null, StringBuilder why = null)
        {
            return Sum(name, c, start, builtIn, null, e, tone, choice, why);
        }

        // v0.42.0: with the call's own numbers (vars), which the table's expressions can use.
        public static float Sum(string name, SocialContext c, float start, float builtIn, Dictionary<string, float> vars, ContextualResponses.Ev e = null, int tone = -1, string choice = null, StringBuilder why = null)
        {
            Table t;
            if (!sumTables.TryGetValue(name ?? "", out t)) return float.IsNaN(builtIn) ? start : builtIn;
            float forced;   // v0.77.12 CM Auto Test: CMTest.ForceRoll pins a table's answer (sandbox runs only)
            if (CMTest.Sandbox && CMTest.Forced.Count > 0 && CMTest.Forced.TryGetValue(name, out forced)) return forced;
            Ctx x = new Ctx { C = c, E = e, Tone = tone, Choice = choice, Vars = vars };
            float v = t.HasBase ? t.Base : start;
            foreach (Row r in t.Rows)
            {
                if (!AllTrue(r.When, x)) continue;
                float n = r.Ex != null ? r.Ex.Eval(x) : r.Num;
                v = r.Set ? n : r.Mul ? v * n : v + n;
                if (why != null) why.Append(why.Length > 0 ? ", " : "").Append(r.Label).Append(' ').Append(r.Set ? "= " : r.Mul ? "x" : n >= 0 ? "+" : "").Append(n.ToString("0.##", CultureInfo.InvariantCulture));
            }
            if (t.Round) v = Mathf.Round(v);
            if (t.Min != null) v = Mathf.Max(v, t.Min.Eval(x));
            if (t.Max != null) v = Mathf.Min(v, t.Max.Eval(x));
            if (!float.IsNaN(builtIn) && Watching) Seen("Sum:" + name);
            if (!float.IsNaN(builtIn) && Mathf.Abs(v - builtIn) > 0.0005f && Watching) Mismatch("Sum:" + name, c, v.ToString("0.###", CultureInfo.InvariantCulture), builtIn.ToString("0.###", CultureInfo.InvariantCulture));
            return v;
        }

        // [First:<name>]: the first matching row's value; null when nothing matches and there is no Default.
        public static string First(string name, SocialContext c, ContextualResponses.Ev e = null, int tone = -1, string choice = null, Dictionary<string, float> vars = null)
        {
            Table t;
            if (!firstTables.TryGetValue(name ?? "", out t)) return null;
            Ctx x = new Ctx { C = c, E = e, Tone = tone, Choice = choice, Vars = vars };
            foreach (Row r in t.Rows)
                if (AllTrue(r.When, x)) return r.Value;
            return t.HasDefault ? t.Default : null;
        }

        public static bool HasTable(string kind, string name)
        {
            Dictionary<string, Table> d = KindTables(kind);
            return d != null ? d.ContainsKey(name ?? "") : tables.ContainsKey(kind + ":" + name);
        }

        // v0.91.1 self-test helper: the multiplier of the [Sum:<name>] row whose conditions read exactly `label` (NaN = none).
        internal static float RowFactor(string name, string label)
        {
            Table t;
            if (!sumTables.TryGetValue(name ?? "", out t)) return float.NaN;
            foreach (Row r in t.Rows)
                if (r.Mul && r.IsNum && string.Equals((r.Label ?? "").Trim(), label, StringComparison.OrdinalIgnoreCase)) return r.Num;
            return float.NaN;
        }

        // A word from [First:<name>] with the built-in answer as fallback (null = nothing).
        public static string FirstWord(string name, SocialContext c, string builtIn, ContextualResponses.Ev e = null, int tone = -1, string choice = null, Dictionary<string, float> vars = null)
        {
            if (!HasTable("First", name)) return builtIn;
            string v = First(name, c, e, tone, choice, vars);
            if (!Watching) return v;
            Seen("First:" + name);
            if (!string.Equals(v, builtIn, StringComparison.OrdinalIgnoreCase)) Mismatch("First:" + name, c, v ?? "(none)", builtIn ?? "(none)");
            return v;
        }

        // v0.47.2: a number from [First:<name>], Web.txt only; float.NaN when nothing matches or the table is missing.
        public static float FirstNumberOnly(string name, SocialContext c, ContextualResponses.Ev e = null, int tone = -1, string choice = null)
        {
            string s = First(name, c, e, tone, choice);
            float v;
            return s != null && float.TryParse(s.TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : float.NaN;
        }

        // A number from [First:<name>]; float.NaN when nothing matches.
        public static float FirstNumber(string name, SocialContext c, float builtIn, ContextualResponses.Ev e = null, int tone = -1, string choice = null)
        {
            if (!HasTable("First", name)) return builtIn;
            string s = First(name, c, e, tone, choice);
            float v;
            if (s == null || !float.TryParse(s.TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) v = float.NaN;
            if (!Watching) return v;
            bool same = float.IsNaN(v) ? float.IsNaN(builtIn) : !float.IsNaN(builtIn) && Mathf.Abs(v - builtIn) <= 0.0005f;
            Seen("First:" + name);
            if (!same) Mismatch("First:" + name, c, float.IsNaN(v) ? "(none)" : v.ToString("0.###", CultureInfo.InvariantCulture), float.IsNaN(builtIn) ? "(none)" : builtIn.ToString("0.###", CultureInfo.InvariantCulture));
            return v;
        }

        // [Best:<name>]: the word of the matching row with the highest score (the earlier row wins a tie).
        public static string Best(string name, SocialContext c, string builtIn, Dictionary<string, float> vars = null, ContextualResponses.Ev e = null, int tone = -1, string choice = null)
        {
            Table t;
            if (!bestTables.TryGetValue(name ?? "", out t)) return builtIn;
            Ctx x = new Ctx { C = c, E = e, Tone = tone, Choice = choice, Vars = vars };
            string best = null;
            float bv = float.MinValue;
            foreach (Row r in t.Rows)
            {
                if (!AllTrue(r.When, x)) continue;
                float n = r.Ex != null ? r.Ex.Eval(x) : r.Num;
                if (n > bv) { bv = n; best = r.Value; }
            }
            if (best == null && t.HasDefault) best = t.Default;
            if (!Watching) return best ?? builtIn;
            Seen("Best:" + name);
            if (!string.Equals(best, builtIn, StringComparison.OrdinalIgnoreCase)) Mismatch("Best:" + name, c, best ?? "(none)", builtIn ?? "(none)");
            return best ?? builtIn;
        }

        // ---------------- Expressions (v0.42.0) ----------------
        public class Expr
        {
            string op;          // "n" number, "v" name, "+-*/", "neg", or a function name
            float num;
            string name;
            Expr a, b, c;

            // v0.92.2 perf: the operator as a small number (worked out on the first evaluation), not a string switch per node
            int code;
            static int CodeOf(string op)
            {
                switch (op)
                {
                    case "n": return 1; case "v": return 2; case "+": return 3; case "-": return 4; case "*": return 5; case "/": return 6;
                    case "neg": return 7; case "min": return 8; case "max": return 9; case "abs": return 10; case "log10": return 11;
                    case "round": return 12; case "floor": return 13; case "ceil": return 14; case "tanh": return 15; case "sqrt": return 16;
                    case "trunc": return 17; case "clamp": return 18;
                }
                return -1;
            }

            public float Eval(Ctx x)
            {
                if (code == 0) code = CodeOf(op);
                switch (code)
                {
                    case 1: return num;
                    case 2: try { bool unknown; float nv = NumberRaw(name, x, out unknown); return unknown ? 0f : nv; } catch { return 0f; }
                    case 3: return a.Eval(x) + b.Eval(x);
                    case 4: return a.Eval(x) - b.Eval(x);
                    case 5: return a.Eval(x) * b.Eval(x);
                    case 6: { float d = b.Eval(x); return d == 0f ? 0f : a.Eval(x) / d; }
                    case 7: return -a.Eval(x);
                    case 8: return Mathf.Min(a.Eval(x), b.Eval(x));
                    case 9: return Mathf.Max(a.Eval(x), b.Eval(x));
                    case 10: return Mathf.Abs(a.Eval(x));
                    case 11: return Mathf.Log10(a.Eval(x));
                    case 12: return Mathf.Round(a.Eval(x));
                    case 13: return Mathf.Floor(a.Eval(x));
                    case 14: return Mathf.Ceil(a.Eval(x));
                    case 15: return (float)Math.Tanh(a.Eval(x));
                    case 16: { float v = a.Eval(x); return v > 0f ? Mathf.Sqrt(v) : 0f; }
                    case 17: { float v = a.Eval(x); return v < 0f ? Mathf.Ceil(v) : Mathf.Floor(v); }
                    case 18: return Mathf.Clamp(a.Eval(x), b.Eval(x), c.Eval(x));
                }
                return 0f;
            }

            // Recursive descent: sum := prod (('+'|'-') prod)*; prod := unary (('*'|'/') unary)*; unary := '-' unary | atom.
            string src; int pos; string error;
            public static readonly List<string> Unknown = new List<string>();

            public static Expr Compile(string s, out string err)
            {
                var p = new Expr { src = s, pos = 0 };
                Expr e = p.ParseSum();
                p.Skip();
                if (p.error == null && p.pos < s.Length) p.error = "unexpected '" + s.Substring(p.pos) + "'";
                err = p.error;
                return p.error == null ? e : null;
            }

            void Skip() { while (pos < src.Length && char.IsWhiteSpace(src[pos])) pos++; }
            bool Eat(char ch) { Skip(); if (pos < src.Length && src[pos] == ch) { pos++; return true; } return false; }

            Expr ParseSum()
            {
                Expr l = ParseProd();
                while (error == null)
                {
                    if (Eat('+')) l = new Expr { op = "+", a = l, b = ParseProd() };
                    else if (Eat('-')) l = new Expr { op = "-", a = l, b = ParseProd() };
                    else break;
                }
                return l;
            }

            Expr ParseProd()
            {
                Expr l = ParseUnary();
                while (error == null)
                {
                    if (Eat('*')) l = new Expr { op = "*", a = l, b = ParseUnary() };
                    else if (Eat('/')) l = new Expr { op = "/", a = l, b = ParseUnary() };
                    else break;
                }
                return l;
            }

            Expr ParseUnary()
            {
                if (Eat('-')) return new Expr { op = "neg", a = ParseUnary() };
                if (Eat('+')) return ParseUnary();
                return ParseAtom();
            }

            Expr ParseAtom()
            {
                Skip();
                if (pos >= src.Length) { error = "value ends too early"; return new Expr { op = "n" }; }
                if (Eat('('))
                {
                    Expr e = ParseSum();
                    if (!Eat(')')) error = "missing ')'";
                    return e;
                }
                int start = pos;
                char ch = src[pos];
                if (char.IsDigit(ch) || ch == '.')
                {
                    while (pos < src.Length && (char.IsDigit(src[pos]) || src[pos] == '.')) pos++;
                    float v;
                    if (!float.TryParse(src.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) error = "bad number";
                    return new Expr { op = "n", num = v };
                }
                if (char.IsLetter(ch) || ch == '_')
                {
                    while (pos < src.Length && (char.IsLetterOrDigit(src[pos]) || src[pos] == '_' || src[pos] == ':')) pos++;
                    string id = src.Substring(start, pos - start);
                    string fn = id.ToLowerInvariant();
                    if ((fn == "min" || fn == "max" || fn == "abs" || fn == "trunc" || fn == "clamp" || fn == "log10"
                        || fn == "round" || fn == "floor" || fn == "ceil" || fn == "tanh" || fn == "sqrt") && Eat('('))
                    {
                        var e = new Expr { op = fn, a = ParseSum() };
                        if (fn == "min" || fn == "max" || fn == "clamp") { if (!Eat(',')) error = fn + " needs more values"; else e.b = ParseSum(); }
                        if (fn == "clamp") { if (!Eat(',')) error = "clamp needs 3 values"; else e.c = ParseSum(); }
                        if (!Eat(')')) error = "missing ')'";
                        return e;
                    }
                    // v0.43.1: a name the Web does not know is kept (0 unless the caller passes it as its own number) and
                    // reported once at load, so a new caller number (e.g. Greed) needs no Web.cs change.
                    if (!KnownNumber(id) && !Unknown.Contains(id)) Unknown.Add(id);
                    return new Expr { op = "v", name = id };
                }
                error = "unexpected '" + ch + "'";
                pos++;
                return new Expr { op = "n" };
            }
        }

        // [List:<name>]: every matching row's value, in file order.
        // v0.48.0: Web.txt only; an empty list when the table is missing.
        public static List<string> ListOnly(string name, SocialContext c, ContextualResponses.Ev e = null, int tone = -1, string choice = null)
        {
            if (!listTables.ContainsKey(name ?? "")) return new List<string>();
            return List(name, c, null, e, tone, choice) ?? new List<string>();
        }

        public static List<string> List(string name, SocialContext c, List<string> builtIn, ContextualResponses.Ev e = null, int tone = -1, string choice = null)
        {
            Table t;
            if (!listTables.TryGetValue(name ?? "", out t)) return builtIn;
            Ctx x = new Ctx { C = c, E = e, Tone = tone, Choice = choice };
            var r = new List<string>();
            foreach (Row row in t.Rows)
                if (AllTrue(row.When, x) && !r.Contains(row.Value)) r.Add(row.Value);
            if (!Watching) return r;
            if (builtIn != null) Seen("List:" + name);
            if (builtIn != null && string.Join("|", r.ToArray()) != string.Join("|", builtIn.ToArray()))
                Mismatch("List:" + name, c, string.Join(", ", r.ToArray()), string.Join(", ", builtIn.ToArray()));
            return r;
        }

        // ---------------- Parity log ----------------
        static readonly HashSet<string> reported = new HashSet<string>();

        // v0.46.0 self-test (WebSelfTest.cs): while it runs, every comparison is counted per rule and every mismatch is
        // collected (no DebugLog needed), with the synthetic NPC it happened on.
        public static bool Testing;
        public static string TestCase;
        public static readonly Dictionary<string, int> TestSeen = new Dictionary<string, int>();
        public static readonly Dictionary<string, int> TestBad = new Dictionary<string, int>();
        public static readonly List<string> TestExamples = new List<string>();

        static void Seen(string what)
        {
            if (!Testing) return;
            int n; TestSeen.TryGetValue(what, out n); TestSeen[what] = n + 1;
        }

        // v0.77.1 (CM Auto Test run 1: 692,687 "mismatches" in 24 rules): since v0.48.0 every compared rule is Web.txt
        // only. Rules added after that pass a FALLBACK (used when the table is missing), not an old built-in answer, so a
        // difference there is not an error. Only these legacy rules (old C# value kept as parity) and every [Group:]
        // check (child guards) still count as mismatches; for the rest only "no row matched" is counted (TestFallback, v0.77.10).
        static readonly HashSet<string> ParityRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Sum:CourtRep", "Sum:EscalateChance", "Sum:FailCost", "Sum:GlanceScore", "Sum:MakeUp", "Sum:NoticeAgain",
            "Sum:PatheticAnger", "Sum:PatheticAt", "Sum:PatheticEnd", "Sum:SocialMind", "Sum:TasteRemarkChance", "Sum:TasteThreshold", "Sum:LieSpot",
        };
        public static readonly Dictionary<string, int> TestFallback = new Dictionary<string, int>();
        static bool IsParity(string what) { return what.StartsWith("Group:", StringComparison.Ordinal) || ParityRules.Contains(what); }

        static void Mismatch(string what, SocialContext c, string web, string builtIn)
        {
            if (!IsParity(what))
            {
                // v0.77.10: a Web-only rule answering differently from the fallback is the table doing its job (it was
                // counted here before: the 47,803 "mismatches" of Recognition, RecognitionWhen, DemandRefuse, ServiceMood,
                // SpaceMood, SpaceReaction and RetryPlea were all that; each table ends in a Default row). Only count the
                // real gap: NO row matched, so the code's fallback took over.
                if (Testing && web == "(none)") { int f; TestFallback.TryGetValue(what, out f); TestFallback[what] = f + 1; }
                return;
            }
            if (Testing)
            {
                int n; TestBad.TryGetValue(what, out n); TestBad[what] = n + 1;
                if (n < 3 && TestExamples.Count < 300) TestExamples.Add(what + " = " + web + ", old code " + builtIn + " [" + TestCase + "]");
                return;
            }
            try
            {
                if (ConversationModeMain.Instance == null || !ConversationModeMain.Instance.DebugLogOn) return;
                string who = c != null && c.Npc != null ? c.Npc.Key : "?";
                if (!reported.Add(what + "|" + who) || reported.Count > 400) return;
                Debug.Log("[ConversationMode] Web: " + what + " = " + web + ", the v0.40 built-in rule gave " + builtIn + " (" + who + "). Expected only after an edit of Web.txt.");
            }
            catch { }
        }

        // ---------------- What the Web sees (tester log, Weeberfall Report) ----------------
        public static string Describe(SocialContext c)
        {
            var sb = new StringBuilder();
            try
            {
                NpcArch a = Archetypes.For(c);
                if (a != null) sb.Append("arch ").Append(a).Append("; ");
                if (c.SocialGroup >= 0) sb.Append("social ").Append((FactionFile.SocialGroups)c.SocialGroup).Append("; ");
                if (c.GuildGroups.Count > 0)
                {
                    sb.Append("guild ");
                    foreach (int g in c.GuildGroups) sb.Append((FactionFile.GuildGroups)g).Append(' ');
                    sb.Append("; ");
                }
                string d = Retaliation.Deity(c);
                if (d != null) sb.Append("deity ").Append(d).Append("; ");
                sb.Append("race ").Append(c.RaceShown ?? AboutTalk.RaceDisplay(c.Race)).Append("; ");
                sb.Append("factions ").Append(string.Join(">", c.FactionChain.ConvertAll(i => i.ToString()).ToArray())).Append("; ");
                var yes = new List<string>();
                foreach (string g in groups.Keys) if (Is(g, c)) yes.Add(g);
                sb.Append("groups ").Append(yes.Count > 0 ? string.Join(", ", yes.ToArray()) : "none");
            }
            catch (Exception ex) { sb.Append("(").Append(ex.Message).Append(")"); }
            return sb.ToString();
        }

        // v0.46.0: every rule name in the loaded Web.txt ("Sum:X", "First:X", "List:X", "Best:X", "Group:X"), for the self-test's
        // coverage report.
        public static List<string> AllRuleNames()
        {
            var r = new List<string>(tables.Keys);
            foreach (string g in groups.Keys) r.Add("Group:" + g);
            r.Sort(StringComparer.OrdinalIgnoreCase);
            return r;
        }

        // v0.46.0: the chance each matching line variant is used (the rest fall through to the next, [List:LineVariants]).
        // Web.txt [Sum:VariantChance]; read once per load.
        static float variantChance = -1f;
        public static float VariantChance()
        {
            if (variantChance < 0f) variantChance = Mathf.Clamp01(Sum("VariantChance", null, 0f, 0.7f));
            return variantChance;
        }

        // v0.46.0: the player's side of the web, logged next to the NPC's ([Test] Web player: ...), so a tester log shows
        // every tag a rule could have read: race, gender, class, level, key stats/skills, guild memberships with rank,
        // legal standing, gold, fatigue, health, night, the look tags of the moment.
        public static string DescribePlayer(SocialContext c = null)
        {
            var sb = new StringBuilder();
            try
            {
                PlayerEntity p = GameManager.Instance.PlayerEntity;
                Ctx x = Of(c);
                sb.Append("race ").Append(GlanceChecks.PlayerRace()).Append("; ");
                sb.Append("gender ").Append(p.Gender).Append("; ");
                sb.Append("class ").Append(p.Career != null ? p.Career.Name : "?").Append("; ");
                sb.Append("level ").Append(p.Level).Append("; ");
                sb.AppendFormat("PER {0} INT {1} STR {2} WIL {3} LUC {4}; ", p.Stats.LivePersonality, p.Stats.LiveIntelligence, p.Stats.LiveStrength, p.Stats.LiveWillpower, p.Stats.LiveLuck);
                sb.AppendFormat("Etiquette {0} Streetwise {1} Stealth {2} BestWeapon {3} BestMagic {4} BestRank {5}; ",
                    p.Skills.GetLiveSkillValue(DFCareer.Skills.Etiquette), p.Skills.GetLiveSkillValue(DFCareer.Skills.Streetwise),
                    p.Skills.GetLiveSkillValue(DFCareer.Skills.Stealth), Number("BestWeapon", x), Number("BestMagic", x), Number("BestRank", x));
                var guilds = new List<string>();
                try
                {
                    foreach (IGuild g in GameManager.Instance.GuildManager.GetMemberships())
                        guilds.Add(g.GetFactionId() + " rank " + g.Rank);
                }
                catch { }
                sb.Append("guilds ").Append(guilds.Count > 0 ? string.Join(", ", guilds.ToArray()) : "none").Append("; ");
                sb.Append("legal rep ").Append(Retaliation.LegalRepPublic()).Append("; ");
                sb.AppendFormat("gold {0}; fatigue {1:0}%; health {2:0}%; ", p.GoldPieces, Number("Fatigue", x), Number("Health", x));
                sb.Append(Test(Parse("Night"), x) ? "night; " : "day; ");
                if (c != null)
                {
                    List<string> tags = c.Main != null ? c.Main.LowerTagVariants() : null;
                    if (tags == null) tags = new List<string>();
                    sb.Append("NPC disposition ").Append(c.Disposition).Append("; ");
                    try { sb.Append(PlayerTags.Describe(c)).Append("; trust ").Append(NpcTrust.Score(c, -1).ToString("0")).Append(" ").Append(NpcTrust.Band(c, -1)).Append("; "); } catch { }   // v0.72.0 hidden values, tester log only
                    if (c.Npc != null) sb.AppendFormat("opinion {0}, met {1}, busted {2}, dismissed {3}; ", c.Npc.Opinion, c.Npc.TimesMet, c.Npc.Busted, c.Npc.Dismissed);
                    if (tags.Count > 0) sb.Append("tags ").Append(string.Join(", ", tags.ToArray()));
                }
            }
            catch (Exception ex) { sb.Append("(").Append(ex.Message).Append(")"); }
            return sb.ToString();
        }

        // ---------------- Helpers (moved from ContextualResponses v0.40.0) ----------------
        public static bool Same(string a, string b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a.Replace(" ", ""), b.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
        }

        public static int FactionId(string s)
        {
            int id;
            if (int.TryParse(s, out id)) return id;
            try
            {
                var d = GameManager.Instance.PlayerEntity.FactionData.FactionNameToIDDict;
                if (d != null && d.TryGetValue(s, out id)) return id;
                foreach (var kv in d) if (Same(kv.Key, s) || Same(kv.Key, "The " + s)) return kv.Value;
            }
            catch { }
            return 0;
        }

        // MemberGroup:<GuildGroups name | Temple | ThievesGuild>: the player belongs to any guild of that group.
        public static bool MemberOfGroup(string group)
        {
            try
            {
                GuildManager gm = GameManager.Instance.GuildManager;
                foreach (IGuild g in gm.GetMemberships())
                {
                    string name;
                    if (g is ThievesGuild) name = "ThievesGuild";
                    else if (g is DarkBrotherhood) name = "DarkBrotherHood";
                    else if (g is Temple) name = "Temple";
                    else if (g is KnightlyOrder) name = "KnightlyOrder";
                    else if (g is MagesGuild) name = "MagesGuild";
                    else if (g is FightersGuild) name = "FightersGuild";
                    else name = gm.GetGuildGroup(g.GetFactionId()).ToString();
                    if (Same(name, group) || (name == "Temple" && Same(group, "HolyOrder"))) return true;
                }
            }
            catch { }
            return false;
        }

        public static bool IsMember(int factionId)
        {
            try
            {
                IGuild g = GameManager.Instance.GuildManager.GetGuild(factionId);
                return g != null && g.IsMember();
            }
            catch { return false; }
        }
    }
}
