// Conversation Mode - area opinion (v0.76.1, foundation system 9; spec research/foundations/09-area-opinion.md, user answers
// 2026-12-20 04:49 / 04:51, build after system 8).
//
// How the place feels about the player, worked out when it is needed and never saved. TWO separate reads (user: "the richer option"):
//   GOSSIP (this town, fresh, fades in days): TownTalk weights here split good/bad by [Sum:GossipValence], times the NPC's
//     [Sum:GossipReach] -> [Sum:AreaGossip] -> [First:AreaGossipMood] Hostile/Wary/Neutral/Warm/Celebrated. The loudest act on
//     the winning side -> [First:AreaGossipAct] (a broad word such as Brawl or Generous, never details the code doesn't know).
//   REPUTATION (the region, arrived through the ripple, slow): the region's arrived tag copy (townsfolk view, no faction)
//     weighted by [Sum:AreaTagWeight] + regional legal rep -> [Sum:AreaRep] -> [First:AreaRepMood] (same 5 bands); the strongest
//     tag names the line.
// Lines: [Area:Gossip:<Mood>:<Greet|Idle>(:<Act>)] and [Area:Rep:<Mood>:<Greet|Idle>(:<Tag>)] + web tag variants; Neutral says
// nothing. At most one area line per talk and per NPC per day: [Sum:AreaLineChance] decides if, [Sum:AreaGossipFirst] which read.
// No opinion points for static NPCs (their tag nudge already counts the same news). Street (mobile) NPCs: [Sum:AreaMobileNudge]
// from the gossip read only (the region read already reaches them through the tag nudge), at most +-5. Children: gentle lines only
// (their warning stays the ripple child mark), never a disposition change from this. Hidden values never in the UI.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class AreaOpinion
    {
        public static bool Enabled = true;   // Immersive > AreaOpinion
        static bool On { get { return Enabled && Social.Enabled; } }
        static bool Log { get { return ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn; } }

        static readonly Dictionary<string, int> spokeDay = new Dictionary<string, int>();   // NPC key -> day of its last area line
        static string talkKey; static bool talkSpoke;

        public static void Reset() { spokeDay.Clear(); talkKey = null; talkSpoke = false; }

        public class Read
        {
            public float Gossip, Rep;
            public string GossipMood = "Neutral", RepMood = "Neutral", GossipAct, RepTag;
        }

        // ---------------- The two reads ----------------
        public static float GossipScore(SocialContext c, out string act)
        {
            float good, bad; string tg, tb;
            TownTalk.Signed(c, out good, out bad, out tg, out tb);
            float reach = c != null && !Web.IsChild(c) ? Web.Sum("GossipReach", c, 0f, Web.NoBuiltIn) : 1f;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Good", good }, { "Bad", bad }, { "Reach", reach } };
            float s = Web.Sum("AreaGossip", c, 0f, Web.NoBuiltIn, v);
            string top = s >= 0f ? tg : tb;
            act = top != null ? Web.FirstWord("AreaGossipAct", c, null, null, -1, top) : null;
            return s;
        }

        public static float RepScore(SocialContext c, out string tag)
        {
            tag = null;
            var area = new SocialContext { Npc = new SocialNpcRecord { Key = "AREA|" + (TownTalk.RegionKey() ?? "?") } };   // townsfolk view: no factions
            float tags = 0f, best = 0f;
            for (int t = 0; t < PlayerTags.Names.Length; t++)
            {
                float h = PlayerTags.HeardBy(area, t);
                if (h == 0f) continue;
                float w = Web.Sum("AreaTagWeight", c, 0f, Web.NoBuiltIn, null, -1, PlayerTags.Names[t]);
                float part = h * w;
                tags += part;
                if (Mathf.Abs(part) > Mathf.Abs(best)) { best = part; tag = PlayerTags.Names[t]; }
            }
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "TagScore", tags } };
            float s = Web.Sum("AreaRep", c, 0f, Web.NoBuiltIn, v);
            if (tag != null && (s >= 0f) != (best >= 0f)) tag = null;   // the tag must agree with the overall feeling
            return s;
        }

        static string Band(string table, SocialContext c, float score)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Score", score } };
            return Web.FirstWord(table, c, "Neutral", null, -1, null, v) ?? "Neutral";
        }

        public static Read Get(SocialContext c)
        {
            var r = new Read();
            if (!On) return r;
            try
            {
                string act = null, tag = null;
                if (TownTalk.Enabled) r.Gossip = GossipScore(c, out act);
                if (PlayerTags.On) r.Rep = RepScore(c, out tag);
                r.GossipMood = Band("AreaGossipMood", c, r.Gossip); r.GossipAct = act;
                r.RepMood = Band("AreaRepMood", c, r.Rep); r.RepTag = tag;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Area: read failed: " + e.Message); }
            return r;
        }

        // Web numbers AreaGossip / AreaRep
        public static float Number(SocialContext c, bool gossip)
        {
            if (!On) return 0f;
            try { string w; return gossip ? GossipScore(c, out w) : RepScore(c, out w); } catch { return 0f; }
        }

        // ---------------- Street NPCs ----------------
        public static int MobileNudge(SocialContext c)
        {
            if (!On || c == null || Web.IsChild(c)) return 0;
            try
            {
                string act;
                float g = TownTalk.Enabled ? GossipScore(c, out act) : 0f;
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Gossip", g } };
                return Clamp5(Mathf.RoundToInt(Web.Sum("AreaMobileNudge", c, 0f, Web.NoBuiltIn, v)));
            }
            catch { return 0; }
        }
        internal static int Clamp5(int v) { return Mathf.Clamp(v, -5, 5); }   // user 04:51: street NPCs max 5

        // ---------------- Lines ----------------
        static void TalkCheck(SocialContext c)
        {
            string k = c != null && c.Npc != null ? c.Npc.Key : null;
            if (k != talkKey) { talkKey = k; talkSpoke = false; }
        }

        // part = Greet | Idle. One area line per talk and per NPC per day.
        public static string Line(SocialContext c, string part)
        {
            if (!On || c == null || c.Npc == null || string.IsNullOrEmpty(c.Npc.Key)) return null;
            try
            {
                TalkCheck(c);
                int today = Social.Today(), d;
                if (talkSpoke || (spokeDay.TryGetValue(c.Npc.Key, out d) && d == today)) return null;
                Read r = Get(c);
                bool gOk = r.GossipMood != "Neutral", rOk = r.RepMood != "Neutral";
                if (!gOk && !rOk) return null;
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Gossip", r.Gossip }, { "Rep", r.Rep } };
                float chance = Web.Sum("AreaLineChance", c, 0f, Web.NoBuiltIn, v, null, -1, part);
                if (UnityEngine.Random.value >= chance) return null;
                bool gossip = gOk && (!rOk || UnityEngine.Random.value < Web.Sum("AreaGossipFirst", c, 0f, Web.NoBuiltIn, v));
                string fam = gossip ? "Gossip" : "Rep", mood = gossip ? r.GossipMood : r.RepMood, extra = gossip ? r.GossipAct : r.RepTag;
                // two passes (variant sections win over plain lines): the act/tag lines first on [Sum:AreaActLineChance],
                // the general mood lines with their web-tag variants otherwise; children always general first
                var gen = new List<string> { "Area:" + fam + ":" + mood + ":" + part };
                string line;
                if (string.IsNullOrEmpty(extra)) line = ContextualResponses.FindKeys(c, gen, null);
                else
                {
                    var spec = new List<string> { "Area:" + fam + ":" + mood + ":" + part + ":" + extra };
                    bool specFirst = !Web.IsChild(c) && UnityEngine.Random.value < Web.Sum("AreaActLineChance", c, 0f, Web.NoBuiltIn, null, null, -1, extra);
                    line = specFirst ? (ContextualResponses.FindKeys(c, spec, null) ?? ContextualResponses.FindKeys(c, gen, null))
                                     : (ContextualResponses.FindKeys(c, gen, null) ?? ContextualResponses.FindKeys(c, spec, null));
                }
                if (string.IsNullOrEmpty(line)) return null;
                talkSpoke = true; spokeDay[c.Npc.Key] = today;
                if (spokeDay.Count > 512) spokeDay.Clear();
                if (Log) Debug.Log(string.Format("[ConversationMode] Area: {0} line ({1} {2}{3}); gossip {4:0.#} {5}, rep {6:0.#} {7}.",
                    part, fam, mood, extra != null ? " " + extra : "", r.Gossip, r.GossipMood, r.Rep, r.RepMood));
                return line;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Area: line failed: " + e.Message); return null; }
        }

        public static string GreetLine(TalkManager tm)
        {
            if (!On || tm == null) return null;
            try
            {
                SocialNpcRecord rec = Social.Record(tm, false);
                string key = Social.RecordKey(tm);
                var c = new SocialContext { Tm = tm, Npc = rec ?? new SocialNpcRecord { Key = key } };
                Social.FillContext(c, tm);
                int m; c.Disposition = ConversationModeMain.Disposition(out m);
                return Line(c, "Greet");
            }
            catch { return null; }
        }

        // ---------------- Self-test (WebSelfTest "AreaOpinion") ----------------
        public static string TestRun()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                string[] want = { "Hostile", "Wary", "Neutral", "Warm", "Celebrated" };
                float[] gs = { -40f, -12f, 0f, 12f, 40f };
                bool okG = true, okR = true;
                for (int i = 0; i < gs.Length; i++)
                {
                    if (Band("AreaGossipMood", null, gs[i]) != want[i]) okG = false;
                    if (Band("AreaRepMood", null, gs[i] * 2f) != want[i]) okR = false;
                }
                sb.Append("gossipBands ").Append(okG ? "ok" : "BAD").Append(" repBands ").Append(okR ? "ok" : "BAD");
                float vd = Web.Sum("GossipValence", null, 0f, Web.NoBuiltIn, null, -1, "Donation");
                float vp = Web.Sum("GossipValence", null, 0f, Web.NoBuiltIn, null, -1, "PunchAngry");
                sb.Append(" valence ").Append(vd > 0f && vp < 0f ? "ok" : "BAD");
                var hv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Good", 0 }, { "Bad", 20 }, { "Reach", 1 } };
                float hot = Web.Sum("AreaGossip", null, 0f, Web.NoBuiltIn, hv);
                sb.Append(" hotTown ").Append(Band("AreaGossipMood", null, hot) == "Hostile" || Band("AreaGossipMood", null, hot) == "Wary" ? "ok" : "BAD (" + hot + ")");
                var gv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "TagScore", 30 * Web.Sum("AreaTagWeight", null, 0f, Web.NoBuiltIn, null, -1, "Generous") } };
                float gen = Web.Sum("AreaRep", null, 0f, Web.NoBuiltIn, gv);
                sb.Append(" generousRegion ").Append(Band("AreaRepMood", null, gen) == "Warm" || Band("AreaRepMood", null, gen) == "Celebrated" ? "ok" : "BAD (" + gen + ")");
                var mv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Gossip", -500 } };
                int mn = Clamp5(Mathf.RoundToInt(Web.Sum("AreaMobileNudge", null, 0f, Web.NoBuiltIn, mv)));
                sb.Append(" mobileCap ").Append(mn == -5 ? "ok" : "BAD (" + mn + ")");
                sb.Append(" act ").Append(Web.FirstWord("AreaGossipAct", null, null, null, -1, "PunchAngry") == "Brawl" && Web.FirstWord("AreaGossipAct", null, null, null, -1, "Donation") == "Generous" ? "ok" : "BAD");
            }
            catch (Exception e) { sb.Append(" FAIL ").Append(e.Message); }
            string s = sb.ToString();
            return s.Contains("BAD") || s.Contains("FAIL") ? "FAIL " + s : "ok";   // v0.77.1: a bare "ok" when every part passed (WebSelfTest.Check)
        }
    }
}
