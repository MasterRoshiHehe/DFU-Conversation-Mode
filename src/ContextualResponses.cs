// Conversation Mode v0.40.0 - Contextual Responses (spec research/social-minigame-ideas.md AA + AB; replaces the
// Persuade minigame). No minigame: after something happens in the conversation, a short set of response rows takes
// the menu's place, right after the NPC's line, once per event:
//   Deflect  - the NPC brushed a question off (vanilla answer tier 0, or a Curt/Exit/secretive Expanded Talk answer)
//   Refused  - the NPC refuses to talk (greeting or a brush-off)
//   Bust     - caught staring (Eyes up here), with or without a slap/punch (Hit) or a fee/fine/curse/spell (Penalty)
//   Silent   - the NPC has stopped answering
//   Dismiss  - the NPC ends the conversation (the walk-out waits for the player's answer, 30 s at most)
// Rows: Apologize (excuses from ApologyReasons.txt that fit the player), Bribe (three sums + a sum of your own), Intimidate
// (threat by the player's strongest means), Smooth talk (Charm / Jest / Boast by skills; "keep looking" for a staring bust
// with Personality and a Red Lantern / Dibella / shared-guild tie) and Let it go. Rows the player can't use are hidden.
// Wording follows the tone picker; inside a sub-menu the tone is locked.
// Every roll weighs the whole web (user rule 2026-12-17): the NPC's archetype (Forgive, Warmth, Greed, Courage, Values,
// Persuade prefs, Fears), opinion and today's memory (busts, dismissals, flags), class respect, race affinity, social
// group tone tables, guild/temple/faction ties, the player's skills/stats/level/gold, and how bad the misstep was.
// Rolls are seeded per NPC, day, event and choice (no reload fishing). Opinion only through NpcDisposition.Adjust.

// Second chances (user name, v0.50.4): the contextual acts (apologize, bribe, threaten, smooth talk, press a refused
// question, answer a demand) that appear when a moment goes wrong.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public static class ContextualResponses
    {
        public static bool Enabled = true;   // Immersive > ContextualResponses
        public enum Kind { Deflect, Refused, Bust, Hit, Penalty, Silent, Dismiss }
        const int Children = 514, RedLantern = 1300, Prostitutes = 512;

        public class Ev
        {
            public Kind K;
            public string Action;      // the NPC's act (Hit, Fee, Fine, Curse...) or the source ("About", "Tier")
            public int Severity;       // 1 light .. 5 heavy
            public bool Peek;          // came from staring (Eyes up here)
            public string Cause;       // v0.67.4: the player's own act behind it (Punch, Fists, Space), first in the line chain
            public bool ThrowOut;      // Dismiss: the NPC would throw the player out
            public SocialContext C;
            public int Serial;
            public float At;
            public int ApologyTries, SmoothTries, BribeTries;
            public bool Pathetic, Offended;   // v0.43.0: a 2nd failed apology / an offended bribe close some paths
            public readonly HashSet<string> Used = new HashSet<string>();
            public readonly HashSet<string> Tried = new HashSet<string>();   // v0.43.0: failed choices, shown grey
            public bool Closed;
            // v0.49.0 (user): a refused question (Deflect) is retried by "could I still ask...": a won act answers THAT
            // question at once (Retry), with no free pass for the rest of the day.
            public Retaliation.Demand Demand;   // v0.50.0: an unpaid fee/fine the player answers
            public string WaivedHow;
            public Action Retry;
            public string RetryKey;
            public bool Won;
        }

        // Set while a won retry asks the refused question again: vanilla's tone roll is lifted to a plain answer.
        public static bool ForceAnswer;
        static readonly HashSet<string> retriedThisTalk = new HashSet<string>();

        // Called right after a Deflect was raised for one question. One retry chain per question per conversation.
        public static void SetRetry(string key, Action retry)
        {
            Ev e = Pending;
            if (e == null || e.K != Kind.Deflect || e.Retry != null || retry == null) return;
            if (key != null && retriedThisTalk.Contains(key)) { Pending = null; Debug.Log("[ConversationMode] Second chances: '" + key + "' was already pressed for; no retry."); return; }
            e.Retry = retry;
            e.RetryKey = key;
        }
        public static void MarkRetried(Ev e) { if (e != null && e.RetryKey != null) retriedThisTalk.Add(e.RetryKey); }

        static int serial;
        public static int TierZeroFrame = -10;          // frame of the last vanilla tier-0 (brush-off) answer
        public static bool EarlierSaid;   // v0.60.6: the brush-off said it is about something the player did earlier today
        public static bool RefusedAtGreeting;           // set by the TalkToNpc patch, raised when the context exists
        public static Ev Pending, Active;
        internal static readonly Dictionary<string, int> lookAllowed = new Dictionary<string, int>();
        internal static readonly Dictionary<string, int> refusedTried = new Dictionary<string, int>();

        internal static int Severity(Kind k, SocialContext c)
        {
            // Web.txt [Sum:Severity], Choice = the event kind (v0.44.3: only rule).
            int s = Mathf.RoundToInt(Web.Sum("Severity", c, 0f, Web.NoBuiltIn, null, null, -1, k.ToString()));
            return Mathf.Clamp(s, 1, 5);
        }

        // ---------------- Events ----------------
        internal static int DeflectsRaised;   // v0.74.0: lets AboutTalk.Answer tell an answer from a refusal (memory lead-in)
        public static void Raise(SocialContext c, Kind k, string action = null, bool peek = false, bool throwOut = false, string cause = null)
        {
            if (k == Kind.Deflect) DeflectsRaised++;
            if (k != Kind.Deflect && k != Kind.Refused) Moments.OnOffence(c, k.ToString());   // v0.84.0: any offence ends an interaction moment
            // v0.50.1: a demand the player gets no moment to answer (the NPC ends the talk with it, or the moment can't
            // show) is settled the old way, paid at once, instead of counting as ignored at the end of the talk.
            Retaliation.Demand dm = Retaliation.OpenDemand;
            bool demandHere = (action == "Fee" || action == "Fine") && dm != null && !dm.Done && c != null && c.Npc != null && dm.Key == c.Npc.Key;
            if (!Enabled || !Social.Enabled || c == null || c.Npc == null || c.Main == null
                || (Active != null && Active.C == c && Active.K == Kind.Dismiss && k != Kind.Dismiss)
                || (k == Kind.Refused && UsedToday(refusedTried, c.Npc.Key))   // one try per refusing NPC a day
                || shownThisTalk.Contains(k) || k == Kind.Dismiss && demandHere)
            {
                if (demandHere) { Debug.Log("[ConversationMode] Demand: no moment to answer it (" + k + "), paid as before."); Retaliation.PayDemand(dm, dm.Amount); }
                if (k != Kind.Dismiss || c == null || c.Npc == null || c.Main == null || !Enabled || !Social.Enabled) return;
                if (Active != null && Active.C == c && Active.K == Kind.Dismiss) return;
                if (shownThisTalk.Contains(k)) return;
                demandHere = false;
            }
            if (cause == null && action == "Space") cause = "Space";
            if (cause == "Punch") c.Punched = true;
            Ev e = new Ev { K = k, Action = action, Peek = peek, ThrowOut = throwOut, Cause = cause, C = c, Serial = ++serial, At = Time.realtimeSinceStartup };
            if (demandHere) e.Demand = dm;
            e.Severity = Severity(k, c);
            Pending = e;
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Second chances: event " + k + (action != null ? " (" + action + ")" : "") + (peek ? ", staring" : "") + (cause != null ? ", cause " + cause : "") + ", severity " + e.Severity + ".");
        }

        // v0.50.1: a demand left open because the NPC itself ended the talk (an escalation, a dismissal) lapses into a
        // grudge: the walk-out was the consequence, so no second act (guards, hit) on top of it.
        public static void LapseDemand(Retaliation.Demand d, string why)
        {
            if (d == null || d.Done) return;
            Retaliation.CloseDemand(d);
            try { if (d.C != null && d.C.Npc != null) NpcDisposition.Change(d.C, "DemandIgnored", 2, "demand left unpaid (" + why + ")"); } catch { }
            Debug.Log("[ConversationMode] Demand: lapsed, " + why + ".");
        }

        // Deflections and brush-offs can come with every question: their rows show once per conversation.
        static readonly HashSet<Kind> shownThisTalk = new HashSet<Kind>();
        public static void TalkEnd()
        {
            // v0.50.0: walking away from an unanswered demand counts as refusing it.
            Retaliation.Demand d = Retaliation.OpenDemand;
            if (d != null && !d.Done && d.C != null && d.C.Npc != null && d.C.Npc.WalkedOut) LapseDemand(d, "the NPC ended the talk");
            else if (d != null && !d.Done) { try { ConversationModeMain.DemandConsequences(d, null, "Ignored"); } catch (Exception ex) { Debug.LogWarning("[ConversationMode] Demand: " + ex.Message); } }
            Pending = null; Active = null; shownThisTalk.Clear(); retriedThisTalk.Clear(); ForceAnswer = false;
        }

        // v0.41.0 (user): the response rows are extra options in the normal menu; a question asked through any path
        // (rows, Ask steps, news, work...) means the player let the moment pass. The rows go on the next frame.
        public static void PlayerMovedOn()
        {
            if (Active == null || Active.Closed) return;
            Active.Closed = true;
            Debug.Log("[ConversationMode] Second chances: the player asked something else (" + Active.K + ").");
            Active = null;
        }
        public static void Shown(Ev e) { if (e.K == Kind.Refused) shownThisTalk.Add(e.K); MarkRetried(e); }   // v0.49.0: Deflect gates per question
        public static void MarkRefusedTried(SocialContext c) { if (c != null && c.Npc != null) refusedTried[c.Npc.Key] = Social.Today(); }

        // A Dismiss waits for the player's answer (30 s at most).
        public static bool HoldsWalkOut()
        {
            Ev e = Active ?? Pending;
            return e != null && e.K == Kind.Dismiss && !e.Closed && Time.realtimeSinceStartup - e.At < 30f;
        }

        public static bool LookAllowed(SocialContext c)
        {
            return c != null && c.Npc != null && (UsedToday(lookAllowed, c.Npc.Key) || Peek.Showing(c));   // v0.84.0: the NPC is showing (peek moment, memory only)
        }

        static bool UsedToday(Dictionary<string, int> d, string key)
        {
            int day;
            return key != null && d.TryGetValue(key, out day) && day == Social.Today();
        }

        // ---------------- Apology reasons (ApologyReasons.txt) ----------------
        public class Excuse
        {
            public string Id;
            public List<string> All = new List<string>(), AnyOf = new List<string>();
            public string On = "Any";        // Any | Peek | Talk | Bust | Deflect | Refused | Silent | Dismiss | Hit | Penalty
            public float Fit = 0f;           // -2..+2 how convincing it is
            public string Appeal;            // INT STR PER Wealth Law Guild Fame Piety Race: the NPC's archetype Value that weighs it
            public bool Lie;                 // an NPC that Fears Lies takes it worse
            public List<string>[] Lines = { new List<string>(), new List<string>(), new List<string>() };
            // v0.73.1: "Polite:Khajiit = ..." lines for a Khajiit player (Immersive > KhajiitSpeech); else Lines auto-converted.
            public List<string>[] KLines = { new List<string>(), new List<string>(), new List<string>() };
        }
        internal static List<Excuse> excuses = new List<Excuse>();

        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            excuses = new List<Excuse>();
            string text = RefusalLines.ReadLines(mod, "ApologyReasons.txt");
            Excuse cur = null;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    cur = new Excuse { Id = k.StartsWith("Excuse:", StringComparison.OrdinalIgnoreCase) ? k.Substring(7) : k };
                    excuses.Add(cur);
                    continue;
                }
                if (cur == null) continue;
                int eq = l.IndexOf('=');
                if (eq <= 0) continue;
                string key = l.Substring(0, eq).Trim(), val = l.Substring(eq + 1).Trim();
                switch (key.ToLowerInvariant())
                {
                    case "when": foreach (string p in val.Split(',')) if (p.Trim().Length > 0) cur.All.Add(p.Trim()); break;
                    case "whenany": foreach (string p in val.Split(',')) if (p.Trim().Length > 0) cur.AnyOf.Add(p.Trim()); break;
                    case "on": cur.On = val; break;
                    case "fit": float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out cur.Fit); break;
                    case "appeal": cur.Appeal = val; break;
                    case "lie": cur.Lie = val.Equals("true", StringComparison.OrdinalIgnoreCase) || val == "1"; break;
                    case "polite": cur.Lines[0].Add(val); break;
                    case "normal": cur.Lines[1].Add(val); break;
                    case "blunt": cur.Lines[2].Add(val); break;
                    case "polite:khajiit": cur.KLines[0].Add(val); break;
                    case "normal:khajiit": cur.KLines[1].Add(val); break;
                    case "blunt:khajiit": cur.KLines[2].Add(val); break;
                }
            }
            excuses.RemoveAll(x => x.Lines[0].Count + x.Lines[1].Count + x.Lines[2].Count == 0);
            foreach (Excuse x in excuses)   // v0.41.0: conditions go through the Web; report the ones it doesn't know once
                foreach (string cnd in x.All.Concat(x.AnyOf))
                    if (Web.Parse(cnd).Bad) Debug.LogWarning("[ConversationMode] ApologyReasons: unknown condition '" + cnd + "' in " + x.Id + ".");
            Debug.Log("[ConversationMode] Second chances: " + excuses.Count + " apology reasons.");
        }

        static bool OnMatches(string on, Ev e)
        {
            foreach (string part in on.Split('|'))
            {
                string o = part.Trim();
                if (o.Equals("Any", StringComparison.OrdinalIgnoreCase)) return true;
                if (o.Equals("Peek", StringComparison.OrdinalIgnoreCase) && e.Peek) return true;
                if (o.Equals("Talk", StringComparison.OrdinalIgnoreCase) && !e.Peek) return true;
                if (o.Equals(e.K.ToString(), StringComparison.OrdinalIgnoreCase)) return true;
                if (o.Equals("Space", StringComparison.OrdinalIgnoreCase) && e.Action == "Space") return true;   // v0.58.0 personal space
                if (e.Cause != null && o.Equals(e.Cause, StringComparison.OrdinalIgnoreCase)) return true;   // v0.67.4 Punch, Fists
            }
            return false;
        }

        public static List<Excuse> ExcusesFor(Ev e)
        {
            var r = new List<Excuse>();
            foreach (Excuse x in excuses)
            {
                if (!OnMatches(x.On, e)) continue;
                bool ok = true;
                foreach (string cnd in x.All) if (!Web.Cond(cnd, e.C, e)) { ok = false; break; }
                if (!ok) continue;
                if (x.AnyOf.Count > 0)
                {
                    bool any = false;
                    foreach (string cnd in x.AnyOf) if (Web.Cond(cnd, e.C, e)) { any = true; break; }
                    if (!any) continue;
                }
                r.Add(x);
            }
            // At most four, picked per NPC and day so the list doesn't reshuffle on every bust.
            if (r.Count > 4)
            {
                string k = e.C.Npc.Key;
                r.Sort((a, b) => SocialActs.Seeded(k + a.Id, Social.Today(), 9).CompareTo(SocialActs.Seeded(k + b.Id, Social.Today(), 9)));
                r.RemoveRange(4, r.Count - 4);
            }
            return r;
        }

        // Conditions: "PER >= 60", "Etiquette > 40", "Level < 5", "Gold >= 100", "Fatigue < 30" (percent), "Health < 40",
        // "Race:Khajiit", "Gender:Female", "Member:1300", "Rep:Dibella >= 20" (faction name or id), "Cloth:Clothed",
        // "Look:<tag>", "NpcArch:Lover", "NpcSocial:Nobility", "NpcGuild:Temple", "NpcFaction:1300", "NpcDeity:Dibella",
        // "NpcRace:Nord", "NpcGender:Male", "SameGuild", "Night". A leading "!" negates.
        public static bool Cond(string cnd, SocialContext c) { return Web.Cond(cnd, c); }   // v0.41.0: the Web's condition engine
        static bool Same(string a, string b) { return Web.Same(a, b); }
        static int FactionId(string s) { return Web.FactionId(s); }
        static bool IsMember(int factionId) { return Web.IsMember(factionId); }

        // Player ties that make a lewd look less of an offence to this NPC: the Red Lantern / Prostitutes, Dibella's
        // temple, or the NPC's own guild.
        public static bool LookTie(SocialContext c)
        {
            return Web.Is("LookTie", c);   // Web.txt [Group:LookTie] (v0.48.0: the only rule)
        }

        static int Rep(int id)
        {
            if (id == 0) return 0;
            try { return GameManager.Instance.PlayerEntity.FactionData.GetReputation(id); } catch { return 0; }
        }

        // ---------------- The maths ----------------
        static readonly string[] ValueNames = { "INT", "STR", "PER", "Wealth", "Law", "Guild", "Fame", "Piety", "Race" };

        // The skill the chosen tone speaks with, scaled 0..1 around 40, plus the social group's taste for it.
        internal static float ToneSkill(SocialContext c, int tone)
        {
            return Web.Sum("ToneSkill", c, 0f, Web.NoBuiltIn, null, tone);   // Web.txt [Sum:ToneSkill]
        }

        // The NPC's general readiness to make up: archetype, opinion, memory, respect, race, tone.
        // Web.txt [Sum:Goodwill] (archetype, disposition, class respect, fears, memory flags...) and [Sum:GoodwillTotal]
        // (own numbers Affinity = race kinship / feud, Feelings = faction feelings; adds the tone skill and dismissals).
        internal static float Goodwill(Ev e, int tone)
        {
            SocialContext c = e.C;
            float aff = 0f, feel = 0f;
            try { string why; aff = GlanceChecks.Affinity(c.RaceShown ?? AboutTalk.RaceDisplay(c.Race), out why); } catch { }
            try { feel = FactionFeelings.Feelings(c.Tm, null); } catch { }
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Affinity", aff }, { "Feelings", feel } };
            return Web.Sum("GoodwillTotal", c, 0f, Web.NoBuiltIn, v, e, tone);
        }

        static float Roll(Ev e, string what, int n)
        {
            return SocialActs.Seeded(e.C.Npc.Key + "|" + e.K + "|" + what, Social.Today() * 64 + (e.Serial % 64), n);
        }

        // Web.txt [Sum:ApologyChance] (own numbers Goodwill, Fit = the excuse's fit, Appeal = how much the NPC values what
        // the excuse appeals to, Lie).
        public static float ApologyChance(Ev e, Excuse x, int tone)
        {
            float appeal = 0f;
            if (x != null)
            {
                NpcArch a = Archetypes.For(e.C);
                int vi = x.Appeal != null ? Array.FindIndex(ValueNames, v => Same(v, x.Appeal)) : -1;
                if (a != null && vi >= 0) appeal = a.Value(vi);
            }
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Goodwill", Goodwill(e, tone) }, { "Fit", x != null ? x.Fit : 0f }, { "Appeal", appeal }, { "Lie", x != null && x.Lie ? 1f : 0f },
            };
            return Mathf.Clamp(Web.Sum("ApologyChance", e.C, 0f, Web.NoBuiltIn, vars, e, tone), 0.05f, 0.90f);
        }

        // Smooth talk: the old Persuade approach maths, one roll, harder the worse it was.
        // Web.txt [Sum:SmoothChanceTotal] (own number Persuade = [Sum:PersuadeChance] for the approach; adds
        // [Sum:SmoothChance] per kind).
        public static float SmoothChance(Ev e, int approach, string kind = null)
        {
            float pc = SocialActs.PersuadeChance(e.C, approach, e.SmoothTries);
            return Web.Sum("SmoothChanceTotal", e.C, 0f, Web.NoBuiltIn, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Persuade", pc } }, e, ConversationModeMain.CurTone(), kind);   // v0.51.2: tone counts (TONE RULE)
        }

        // Web.txt [Sum:LookChanceTotal] (Personality, stare tolerance, disposition, severity, [Sum:LookChance]).
        public static float LookChance(Ev e)
        {
            return Web.Sum("LookChanceTotal", e.C, 0f, Web.NoBuiltIn, e, ConversationModeMain.CurTone());   // v0.51.2: tone counts
        }

        // ---------------- Outcomes ----------------
        // Success: the misstep is smoothed over (or the look is allowed).
        public static void Win(Ev e, string how, bool allowLook)
        {
            SocialContext c = e.C;
            if (e.Demand != null && !e.Demand.Done)
            {
                // v0.50.0: a won apology / smooth talk / threat drops the demand.
                Retaliation.CloseDemand(e.Demand);
                e.WaivedHow = how;
                ConversationLayout.Meta(e.Demand.Fine ? "The fine is dropped" : "They drop the demand", ConversationLayout.MetaGood);
                Debug.Log("[ConversationMode] Demand: waived by " + how + ".");
            }
            switch (e.K)
            {
                case Kind.Deflect:
                    // v0.49.0 (user): no free pass; the refused question itself is answered (Ev.Retry, after the reply).
                    e.Won = true;
                    break;
                case Kind.Refused:
                    SocialActs.Open(c);
                    break;
                case Kind.Silent:
                    c.Silent = false;
                    break;
                case Kind.Dismiss:
                    c.Main.CancelWalkOut();
                    c.Npc.WalkedOut = false;
                    c.Npc.Dismissed = Mathf.Max(0, c.Npc.Dismissed - 1);
                    break;
            }
            // v0.77.18 (user go 2026-12-20 16:03, Eldyeisse report): in a talk that opened with a refusal, winning ANY Second
            // chance also lifts the refusal. A stare caught during the brush-off replaced the refusal's own moment, so the
            // player paid and apologised and the NPC still would not talk about herself.
            if (e.K != Kind.Refused && ConversationModeMain.Refused)
            {
                SocialActs.Open(c);
                Debug.Log("[ConversationMode] Second chances: " + how + " won on " + e.K + " also lifts the greeting refusal.");
            }
            if (e.Peek || e.K == Kind.Hit || e.K == Kind.Penalty || e.K == Kind.Bust)
                c.Npc.Busted = Mathf.Max(0, c.Npc.Busted - 1);
            int back = how == "Apology" ? 1 + e.Severity : how == "Smooth" ? 2 + e.Severity : 0;
            back = Mathf.RoundToInt(Web.Sum("MakeUp", c, 0f, back, null, e, -1, how));   // v0.43.1: Web.txt [Sum:MakeUp], Choice = how
            if (back > 0) NpcDisposition.Adjust(c, back, 1, "made up (" + how + ", " + e.K + ")");
            // v0.77.8 (CM Auto Test finding: [List:ChildWarnLiftKinds] had no live source): an accepted apology is an act the
            // event stream keeps (Web [First:EventKind] ApologyAccepted -> Apologised): lifts a child's warning, may be a memory
            if (how == "Apology") TownTalk.Record(c, "ApologyAccepted");
            if (how == "Apology") Face.Request("ApologyAccepted", null, 0f, "apology accepted");   // v0.87.3 face engine: a grudge face softens
            if (allowLook) AllowLook(c);
            // v0.89.4 (user rule 28, 12-21 17:16): no notice about the NPC's state of mind ("They let it go")
            Face.Overlay("Response:Win:" + how, "Win", "response " + how);   // v0.90.0: the act travels with the moment (rows Choice:Response:Win:<How>, then Response:Win:*)
            Debug.Log("[ConversationMode] Second chances: " + how + " worked on " + e.K + (allowLook ? ", the look is allowed" : "") + ".");
        }

        // v0.99.22 double down: the look allowed for today without the camera moving (pan = false), or as AllowLook.
        internal static void AllowLookToday(SocialContext c, bool pan)
        {
            if (c == null || c.Npc == null) return;
            if (pan && c.Main != null) { AllowLook(c); return; }
            lookAllowed[c.Npc.Key] = Social.Today();
            c.Npc.EyesUp = false;
            c.Npc.Patience = 99;
            c.Tolerated = true;
        }

        static void AllowLook(SocialContext c)
        {
            lookAllowed[c.Npc.Key] = Social.Today();
            c.Npc.EyesUp = false;
            c.Npc.Patience = 99;
            c.Tolerated = true;
            c.Main.LookBackDown();
        }

        // Failure: costs by severity; may make the NPC act (hit, spell...) or end the conversation.
        public static void Lose(Ev e, string how, int extra)
        {
            SocialContext c = e.C;
            int cost = 1 + e.Severity / 2 + extra;
            // v0.43.1: Web.txt [Sum:FailCost], Choice = how; Extra = the caller's extra cost.
            cost = Mathf.RoundToInt(Web.Sum("FailCost", c, 0f, cost, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Extra", extra } }, e, -1, how));
            cost = Mathf.Clamp(cost, 1, 8);
            NpcDisposition.Adjust(c, -cost, 1, "response failed (" + how + ", " + e.K + ")");
            Face.Overlay("Response:Los:" + how, "Los", "response " + how);   // v0.90.0
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Second chances: " + how + " failed on " + e.K + ", opinion -" + cost + ".");
        }

        // An angry escalation after a failed threat or a pathetic apology: hit / spell / curse within the NPC's
        // ruthlessness, then maybe the end of the conversation (thrown out by building odds). Returns the act's line.
        public static string Escalate(Ev e, float anger, bool endTalk)
        {
            SocialContext c = e.C;
            if (!Retaliation.Enabled || Retaliation.IsQuestNpc(c)) return null;   // v0.99.4: any quest NPC (was the questor only)
            if (Retaliation.IsBound(c)) { Retaliation.BoundBlocked("escalation"); return null; }   // v0.99.36 Role Prisoner: tied up
            Retaliation.Read r = Retaliation.Assess(c);
            string acted = null;
            float roll = UnityEngine.Random.value;
            // v0.46.0: Web.txt [Sum:EscalateChance] (own numbers Anger = the NPC's read anger, Extra = the act's anger).
            float esc = Web.Sum("EscalateChance", c, 0f, Mathf.Clamp01(r.Anger + anger),
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Anger", r.Anger }, { "Extra", anger } }, e);
            if (roll < esc)
            {
                var tried = new List<string> { "Fee", "Fine", "Arrest", "Warning", "Drain" };
                for (int i = 0; i < 3 && acted == null; i++)
                {
                    string act = Retaliation.Choose(c, r, false, tried);
                    if (act == null) break;
                    tried.Add(act);
                    acted = Retaliation.Do(c, r, act);
                    Debug.Log("[ConversationMode] Second chances: escalation " + act + " -> " + (acted ?? "not possible now"));
                }
                if (Retaliation.PendingHit != null) { c.Main.QueueHit(c, Retaliation.PendingHit); Retaliation.PendingHit = null; }
            }
            if (endTalk && Retaliation.DismissEnabled)
            {
                c.Npc.WalkedOut = true;
                c.Npc.Dismissed++;
                NpcDisposition.Change(c, "ResponseEnded", 2, "ended the conversation after a failed response");
                bool throwOut = Retaliation.ThrowsOut(c, r);
                c.Main.ScheduleWalkOut(2.4f, throwOut);
                Face.Request("ResponseEscalation", "Ang", 0f, "response escalation");
                e.Closed = true;
                Debug.Log("[ConversationMode] Second chances: the NPC ends the conversation" + (throwOut ? " and throws you out." : "."));
                string end = EyesUpHere.Line(c, throwOut ? "ThrowOut" : "Dismiss");
                return Join(acted != null && e.Peek ? EyesUpHere.Line(c, acted) : null, end);
            }
            return acted != null && e.Peek ? EyesUpHere.Line(c, acted) : null;
        }

        static string Join(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b;
            if (string.IsNullOrEmpty(b)) return a;
            return a + " " + b;
        }

        // ---------------- v0.43.0 sentence paths: joining, tokens, address, threats ----------------
        // Fragments join into one spoken sentence (spec ContextKeys.md "v0.43 SENTENCE PATHS"): a fragment that starts with
        // "..." or a lower-case letter continues the sentence before it ("How does..." + "50 gold sound?" -> "How does 50
        // gold sound?"); an upper-case start is a new sentence ("I am so sorry, miss..." + "I zoned out." -> "...miss. I
        // zoned out.").
        // v0.43.3 THE SENTENCE RULE (user, 2026-12-17, repeated): the category steps are branches that, completed, form ONE
        // sentence. The header is the sentence so far; every row is only the NEXT words of it; the finished path is one
        // sentence. Line format (agreed with the writer, ContextKeys.md "SENTENCE RULE"): a lead or middle step ends in
        // "..." with any comma the sentence needs written before the dots ("I'm so sorry, %address,..."); the next part is
        // written in its own correct case ("I must have zoned out.", "it's hard not to notice."). Joining drops the dots and
        // puts one space between; case is never changed. The header shows ",..." as "...".
        // Lines that break the rule (restart with "Sorry.", two sentences in one row) are hidden: Valid().
        public static string JoinSentence(IList<string> frags, bool clause = true)
        {
            string acc = null;
            foreach (string f0 in frags)
            {
                if (string.IsNullOrEmpty(f0)) continue;
                string f = f0.Trim();
                if (f.StartsWith("...")) f = f.Substring(3).TrimStart();
                else if (f.StartsWith("\u2026")) f = f.Substring(1).TrimStart();
                if (f.Length == 0) continue;
                if (acc == null) { acc = f; continue; }
                string prev = acc.TrimEnd();
                if (prev.EndsWith("...")) prev = prev.Substring(0, prev.Length - 3).TrimEnd();
                else if (prev.EndsWith("\u2026")) prev = prev.Substring(0, prev.Length - 1).TrimEnd();
                acc = prev + " " + f;
            }
            return acc ?? "";
        }

        // The sentence so far as a header: a comma written before the trailing dots is not shown ("sorry, miss,..." ->
        // "sorry, miss...").
        public static string HeaderText(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = s.TrimEnd();
            if (s.EndsWith(",...")) s = s.Substring(0, s.Length - 4) + "...";
            return s;
        }

        // Words that open a new apology / restart the lead: a row must never begin with them (the lead said it already).
        static readonly string[] Openers = { "sorry", "forgive", "pardon", "apologies", "my apologies", "i apologise", "i apologize", "i'm sorry",
            "i am sorry", "look,", "fine,", "fine.", "listen", "please,", "well,", "ah,", "oh,", "alright", "all right", "okay", "ok,", "hey", "so,", "yes", "no," };

        // A fragment that may follow a lead in a path (the sentence rule): no restart of the lead, one sentence only
        // (a trailing "..." is fine), and an apology row never apologises again.
        // A lead / middle step: one sentence that trails off ("...") or a complete question (the bribe lead).
        public static bool LeadValid(string lead)
        {
            if (string.IsNullOrEmpty(lead)) return false;
            string f = lead.Trim();
            if (!(f.EndsWith("...") || f.EndsWith("\u2026") || f.EndsWith("?"))) return false;
            string body = f.TrimEnd('.', '?', ',', ' ', '\u2026');
            for (int i = 0; i < body.Length - 1; i++)
                if ((body[i] == '.' || body[i] == '!' || body[i] == '?') && body[i + 1] == ' ') return false;
            return true;
        }

        // Capitalised words a continuation may start with (names; everything else starting with a capital restarts).
        static readonly string[] Names = { "Dibella", "Mara", "Akatosh", "Arkay", "Julianos", "Kynareth", "Stendarr", "Zenithar", "Tamriel",
            "Valenwood", "Hammerfell", "Skyrim", "Morrowind", "Elsweyr", "Black Marsh", "High Rock", "Daggerfall", "Wayrest", "Sentinel",
            "Red Lantern", "Lantern", "Iliac Bay", "Bay", "Dark Brotherhood", "Thieves Guild", "Mages Guild", "Fighters Guild", "Daedra", "Mundus", "Sheogorath", "Molag", "Mehrunes" };
        static bool CapitalOk(string f)
        {
            if (f.Length == 0 || !char.IsUpper(f[0])) return true;
            if (f == "I" || f.StartsWith("I ") || f.StartsWith("I'") || f.StartsWith("I\u2019") || f.StartsWith("I,")) return true;
            foreach (string n in Names) if (f.StartsWith(n, StringComparison.Ordinal)) return true;
            return false;
        }

        public static bool Valid(string frag, bool apology = false, bool capital = false)
        {
            if (string.IsNullOrEmpty(frag)) return false;
            string f = RowText(frag).Trim().TrimStart(',').Trim();
            if (f.Length == 0) return false;
            if (!capital && f[0] != '%' && !CapitalOk(f)) return false;   // a capital = a new sentence
            string low = f.ToLowerInvariant();
            foreach (string o in Openers) if (low.StartsWith(o)) return false;
            if (apology && (low.Contains("sorry") || low.Contains("apolog") || low.Contains("forgive me") || low.Contains("pardon"))) return false;
            string body = f.EndsWith("...") ? f.Substring(0, f.Length - 3) : f;
            body = body.TrimEnd('.', '!', '?', '"', '\'', ' ');
            for (int i = 0; i < body.Length - 1; i++)
                if ((body[i] == '.' || body[i] == '!' || body[i] == '?') && body[i + 1] == ' ') return false;   // two sentences
            return true;
        }

        // v0.96.0: a whole player reply (not a path fragment): any capital, more than one sentence and openers are fine;
        // only text that can't be shown as a spoken reply is refused (stage directions, brackets, markup, a lead "...").
        public static bool WholeValid(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string f = s.Trim();
            if (f.Length == 0 || f.Length > 160) return false;
            if (f.IndexOfAny(new[] { '[', ']', '{', '}', '<', '>', '*', '(', ')' }) >= 0) return false;
            if (f.EndsWith("...") || f.EndsWith("\u2026") || f.StartsWith("...")) return false;
            return true;
        }

        // A fragment as a row shows it: without the leading "..." that joins it to the sentence.
        public static string RowText(string f)
        {
            if (string.IsNullOrEmpty(f)) return f;
            f = f.Trim();
            if (f.StartsWith("...")) f = f.Substring(3).TrimStart();
            else if (f.StartsWith("\u2026")) f = f.Substring(1).TrimStart();
            return HeaderText(f);
        }

        // Tokens of the path lines: %address, %gold, %deity (after the usual player tokens).
        public static string Fill(Ev e, string s, int tone, int gold = -1)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('%') < 0) return s;
            if (s.IndexOf("%address", StringComparison.OrdinalIgnoreCase) >= 0) s = s.Replace("%address", Address(e.C, tone, e));
            if (gold >= 0) s = s.Replace("%gold", gold + " gold");
            if (s.IndexOf("%deity", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string d = null;
                try { d = Retaliation.Deity(e.C); } catch { }
                s = s.Replace("%deity", string.IsNullOrEmpty(d) ? "the gods" : d);
            }
            return s;
        }

        // How the player addresses the NPC: the NPC (gender, rank, group, calling) and the player's tone together.
        // Web.txt [First:Address] (Tone:<x> rows).
        public static string Address(SocialContext c, int tone, Ev e = null)
        {
            return Web.First("Address", c, e, tone) ?? "friend";
        }

        // The player's best weapon skill (also a Web.txt number, BestWeapon).
        public static int BestWeapon()
        {
            int b = 0;
            foreach (DFCareer.Skills s in new[] { DFCareer.Skills.LongBlade, DFCareer.Skills.ShortBlade, DFCareer.Skills.Axe, DFCareer.Skills.BluntWeapon, DFCareer.Skills.Archery })
                b = Mathf.Max(b, SocialActs.Skill(s));
            return b;
        }

        // Every threat the player can credibly make (user: one row per means). Web.txt [List:ThreatMeans].
        public static List<string> ThreatMeans(Ev e)
        {
            return Web.ListOnly("ThreatMeans", e.C, e);
        }

        // How much a threat of this kind adds to the player's power, for this NPC. Web.txt [Sum:ThreatMeansPower], Choice = means.
        public static float MeansPower(SocialContext c, string means)
        {
            return Web.Sum("ThreatMeansPower", c, 0f, Web.NoBuiltIn, null, null, -1, means);
        }

        // Smooth talk: the follow-ups a lead offers (user: a lead, then a choice). Web.txt [List:SmoothWays], Choice = lead.
        public static List<string> SmoothWays(Ev e, string kind)
        {
            return Web.ListOnly("SmoothWays", e.C, e, -1, kind);
        }

        // How the NPC's personality takes each way. Web.txt [Sum:SmoothWay], Choice = the way.
        public static float SmoothWay(Ev e, string way, int tone)
        {
            return Web.Sum("SmoothWay", e.C, 0f, Web.NoBuiltIn, e, tone, way);
        }

        // ---------------- Lines (ContextLines.txt + ArchContextLines.txt, keys in dialogue/ContextKeys.md) ----------------
        static Dictionary<string, List<string>> ctxLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            ctxLines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "ContextLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ArchContextLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ContextPathLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ServiceLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ServiceDoneLines.txt") + "\n" + RefusalLines.ReadLines(mod, "InteractLines.txt") + "\n" + RefusalLines.ReadLines(mod, "InnLines.txt") + "\n" + RefusalLines.ReadLines(mod, "AskRepeatLines.txt") + "\n" + RefusalLines.ReadLines(mod, "WhyLines.txt") + "\n" + RefusalLines.ReadLines(mod, "DonationLines.txt") + "\n" + RefusalLines.ReadLines(mod, "MemoryLines.txt") + "\n" + RefusalLines.ReadLines(mod, "MemoryIdleLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ChildWarnLines.txt") + "\n" + RefusalLines.ReadLines(mod, "WitnessLines.txt") + "\n" + RefusalLines.ReadLines(mod, "WitnessHeardLines.txt") + "\n" + RefusalLines.ReadLines(mod, "WitnessAvengeLines.txt") + "\n" + RefusalLines.ReadLines(mod, "AreaLines.txt") + "\n" + RefusalLines.ReadLines(mod, "SecondChanceWebLines.txt") + "\n" + RefusalLines.ReadLines(mod, "PeekAskLines.txt") + "\n" + RefusalLines.ReadLines(mod, "PeekLines.txt") + "\n" + RefusalLines.ReadLines(mod, "TrainAskLines.txt") + "\n" + RefusalLines.ReadLines(mod, "TrainLines.txt") + "\n" + RefusalLines.ReadLines(mod, "HolidayRows.txt") + "\n" + RefusalLines.ReadLines(mod, "CureLines.txt") + "\n" + RefusalLines.ReadLines(mod, "CureAskLines.txt") + "\n" + RefusalLines.ReadLines(mod, "TouchLines.txt") + "\n" + RefusalLines.ReadLines(mod, "BanterRows.txt") + "\n" + RefusalLines.ReadLines(mod, "DoubleDownLines.txt") + "\n" + RefusalLines.ReadLines(mod, "DoubleDownRows.txt") + "\n" + RefusalLines.ReadLines(mod, "TouchInviteLines.txt") + "\n" + RefusalLines.ReadLines(mod, "TouchInviteRows.txt");   // v0.99.27: + touch invites   // v0.99.22: + double down (NPC Writer 2 lines, Player Writer 2 rows)   // v0.99.13: + peek banter replies (Player Writer 2, user go 12-23 03:13)   // v0.99.7: + open-hand touch (NPC Writer 2)   // v0.91.0: + cure in talk (NPC lines, player rows)   // v0.88.0: + festive greeting rows   // v0.85.0: + training (player rows, NPC lines)   // v0.84.0: + peek request (player rows, NPC lines)   // v0.82.2: + Second chances replies per web tag   // v0.81.0: + avenge / approve   // v0.80.1: + heard-not-seen witnesses   // v0.76.0: + witness reactions   // v0.74.0: + long-term memory   // v0.67.19: + what did I do?   // v0.67.13: + ask repeat   // v0.67.1: + innkeeper quote   // v0.63.1: + interact   // v0.62.2: + service comments   // v0.44.0: + services   // v0.43.0: + sentence paths
            List<string> cur = null;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    if (!ctxLines.TryGetValue(k, out cur)) { cur = new List<string>(); ctxLines[k] = cur; }
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
            Debug.Log("[ConversationMode] Second chances: " + ctxLines.Count + " line sections.");
        }

        // The event's lookup chain (most specific first). Dismiss never falls back to Peek (no "look, then" there).
        // v0.67.19: true when the line files have sections for this cause (e.g. "Apology:Accept:Fists"), so a new cause
        // only shows once its lines exist (no borrowed staring or punch wording).
        public static bool HasCauseLines(string cause)
        {
            if (ctxLines == null || string.IsNullOrEmpty(cause)) return false;
            string a = "Apology:Accept:" + cause, l = "Path:Apology:Lead:" + cause;
            foreach (string k in ctxLines.Keys) if (k.StartsWith(a, StringComparison.OrdinalIgnoreCase) || k.StartsWith(l, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static List<string> Chain(Ev e)
        {
            var r = new List<string> { e.K.ToString() };
            if (!string.IsNullOrEmpty(e.Cause) && e.Cause != e.K.ToString()) r.Insert(0, e.Cause);   // v0.67.4 cause first
            if (e.K == Kind.Silent) r.Add("Dismiss");
            else if (e.Peek && e.K != Kind.Dismiss) r.Add("Peek");
            return r;
        }

        // v0.52.0: the window's mood as a line-key word (Angry / Neutral / Happy). Fix: the writer's [Retry:Accept|Refuse:<Mood>]
        // sections were never looked up (the reply asked for Retry:Accept without the mood).
        public static string MoodWord() { int m; ConversationModeMain.Disposition(out m); return Face.LineMood(m); }   // v0.90.2

        public static string ToneName(int tone) { return tone == 0 ? "Polite" : tone == 2 ? "Blunt" : "Normal"; }

        // v0.84.0: a line section exists (peek row keys pick the most specific key the writer covered)
        internal static bool HasSection(string key) { return ctxLines != null && !string.IsNullOrEmpty(key) && ctxLines.ContainsKey(key); }

        // keyFor(ev) builds the key for one event name (null = no event part). seed >= 0: a stable pick per NPC, day and
        // event (row labels must not change while shown).
        public static string Find(Ev e, Func<string, string> keyFor, int seed, string fallback, params string[] firstKeys)
        {
            UnityEngine.Random.State st = UnityEngine.Random.state;
            if (seed >= 0) UnityEngine.Random.InitState((int)(SocialActs.Seeded(e.C.Npc.Key, Social.Today(), seed + 1000 * e.Serial) * int.MaxValue));
            try
            {
                var first = new List<string>();
                if (firstKeys != null) foreach (string k in firstKeys) if (!string.IsNullOrEmpty(k)) first.Add(k);
                var chain = new List<string>();
                foreach (string ev in Chain(e)) chain.Add(keyFor(ev));
                chain.Add(keyFor(null));
                // v0.41.2 (writer): per-kind / per-reason firstKeys resolve completely first (their variants, then their
                // plain sections), so [Smooth:Fail:Kin:Peek] beats an event-less [Smooth:Fail:Arch:<A>]. Then the event
                // chain: every key's variant sections (Arch etc.) before any plain section, so an event-less Arch set wins
                // over a plain event section. Last: the old SocialLines pools.
                int always;
                List<string> variants = EyesUpHere.Variants(e.C, out always);
                // v0.64.4 (user: apology wording on a first meeting): with no cause the player knows about (a random
                // brush-off), no row or reply may sound like a sorry or a forgiving
                noSorry = NoCause(e);
                string hit = Pick(first, variants, always) ?? Pick(chain, variants, always);
                if (hit != null) return hit;
                var keys = new List<string>(first);
                keys.AddRange(chain);
                foreach (string k in keys)
                {
                    string l = SocialActs.Line(e.C, k);
                    if (!string.IsNullOrEmpty(l) && !(noSorry && SoundsSorry(l))) return l;
                }
                return fallback;
            }
            finally { noSorry = false; if (seed >= 0) UnityEngine.Random.state = st; }
        }

        // v0.63.1: several keys in order; every key's variant sections before any plain section (as Find does).
        public static string FindKeys(SocialContext c, List<string> keys, string fallback)
        {
            if (c == null || keys == null) return fallback;
            int always;
            List<string> variants = EyesUpHere.Variants(c, out always);
            // v0.99.18: noSorry is left over from the last Find (thread-static); FindKeys has no player cause to judge, so it
            // never filters (Touch "Sore" lines say "sore", which the sorry filter would drop)
            bool keep = noSorry;
            noSorry = false;
            try { return Pick(keys, variants, always) ?? fallback; }
            finally { noSorry = keep; }
        }

        static int AlwaysMinLines()
        {
            try { return Mathf.Max(1, Mathf.RoundToInt(Web.Sum("AlwaysMinLines", null, 0f, 3f))); } catch { return 3; }
        }

        static string Pick(List<string> keys, List<string> variants, int always)
        {
            foreach (string k in keys)
                for (int i = 0; i < variants.Count; i++)
                {
                    List<string> pool;
                    if (!ctxLines.TryGetValue(k + ":" + variants[i], out pool) || (pool = NoSorryPool(pool)).Count == 0) continue;
                    // v0.89.0 (user 15:57, the Bards' one "sad song" line every time): an always-step wins outright only
                    // with at least [Sum:AlwaysMinLines] lines; a thinner one takes the usual variant roll.
                    if ((i < always && pool.Count >= AlwaysMinLines()) || UnityEngine.Random.value < Web.VariantChance()) { CMTest.Picked(k + ":" + variants[i]); return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]); }
                }
            foreach (string k in keys)
            {
                List<string> pool;
                if (ctxLines.TryGetValue(k, out pool) && (pool = NoSorryPool(pool)).Count > 0) { CMTest.Picked(k); return RefusalLines.PlayerTokens(pool[UnityEngine.Random.Range(0, pool.Count)]); }
            }
            return null;
        }

        // v0.64.4: lines that apologise or forgive, dropped while the event has no player cause ([Group:PlayerCause]).
        [ThreadStatic] static bool noSorry;
        static readonly System.Text.RegularExpressions.Regex SorryWords = new System.Text.RegularExpressions.Regex(
            @"\b(sorry|forgiv\w*|forgave|apolog\w*|beg your pardon|no harm meant|meant no harm|my mistake|my fault|didn'?t mean|did not mean|my lapse|amends|grudges?|out of line|unbecoming|my bad|cross|sore|stay (angry|mad|cross)|angry at|hard feelings|make (it|this|that) up|my aim|than this|start (over|again)|fresh start|let (it|this|that) (go|pass|slide)|bygones|smooth (this|it|things) over|sour us|drop it|in my defen[cs]e|worse things have happened|better than that|call it even|my manners|stay angry|than my aim)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
        internal static bool SoundsSorry(string line) { return !string.IsNullOrEmpty(line) && SorryWords.IsMatch(line); }
        static List<string> NoSorryPool(List<string> pool)
        {
            if (!noSorry || pool == null) return pool;
            List<string> keep = null;
            for (int i = 0; i < pool.Count; i++)
            {
                bool bad = SoundsSorry(pool[i]);
                if (bad && keep == null) { keep = new List<string>(pool.Count); for (int j = 0; j < i; j++) keep.Add(pool[j]); }
                else if (!bad && keep != null) keep.Add(pool[i]);
            }
            return keep ?? pool;
        }
        internal static bool NoCause(Ev e)
        {
            try { return e != null && e.C != null && !Web.Is("PlayerCause", e.C, e); } catch { return false; }
        }

        // NPC reply "<what>:<Ev>", then "<what>" (old SocialLines pools), then the built-in line.
        public static string Reply(Ev e, string what, string fallback, params string[] firstKeys)
        {
            if (e.WaivedHow != null)
            {
                int wm; ConversationModeMain.Disposition(out wm);
                string wmood = Face.LineMood(wm), wk = "Demand:Waived:" + e.WaivedHow;
                var fk = new List<string>();
                if (e.Demand != null && e.Demand.Fine) { fk.Add(wk + ":Fine:" + wmood); fk.Add(wk + ":Fine"); }
                fk.Add(wk + ":" + wmood); fk.Add(wk);
                if (firstKeys != null) fk.AddRange(firstKeys);
                firstKeys = fk.ToArray();
                e.WaivedHow = null;
            }
            // v0.51.2 TONE RULE: replies that notice the tone. "<key>:Tone:<Polite|Normal|Blunt>" for each first key and
            // for "<what>" are tried first, on a Web.txt [Sum:ToneReplyChance] roll so tone lines never starve the others.
            int tone = ConversationModeMain.CurTone();
            if (Roll(e, "toneReply:" + what, e.Serial) < Web.Sum("ToneReplyChance", e.C, 0f, Web.NoBuiltIn, e, tone, what))
            {
                string tk = ":Tone:" + ToneName(tone);
                var tl = new List<string>();
                if (firstKeys != null) foreach (string k in firstKeys) if (k != null) tl.Add(k + tk);
                tl.Add(what + tk);
                if (firstKeys != null) tl.AddRange(firstKeys);
                firstKeys = tl.ToArray();
            }
            return Find(e, ev => ev == null ? what : what + ":" + ev, -1, fallback, firstKeys);
        }

        // Player line "<what>:<Ev>:<Tone>", then "<what>:<Tone>", then the built-in wording for the tone.
        public static string Say(Ev e, string what, int tone, string[] fallback)
        {
            string t = ToneName(tone);
            // v0.67.9 (user, angry: "the option to apologize for no reason"): with no cause the player knows about (a random
            // brush-off), "<key>:NoCause:<Tone>" sections are tried first, and the built-in wording is a fresh attempt
            // to win the NPC over, never a patch-up ("don't stay cross", "better company than this").
            bool none = NoCause(e);
            string[] fb = fallback;
            if (none) { string[] nf = NoCauseFallback(what); if (nf != null) fb = nf; }
            // v0.73.0 system 5: a Khajiit player tries "<key>:Khajiit" right before each normal key (Immersive > KhajiitSpeech)
            List<string> firsts = PlayerKeyOrder(what, t, Chain(e), none, ConversationLayout.KhajiitPlayer());
            string r = Find(e, ev => ev == null ? what + ":" + t : what + ":" + ev + ":" + t, (what.GetHashCode() & 0xFFF) * 4 + tone,
                fb[Mathf.Clamp(tone, 0, fb.Length - 1)], firsts != null ? firsts.ToArray() : null);
            // a smooth-talk lead that opens like an excuse ("Honestly,...", "Don't be like that,...") reads as an apology
            if (none && r != null && what.StartsWith("Path:Smooth:Lead:", StringComparison.Ordinal) && ExcuseLead.IsMatch(r))
            {
                string[] nl = NoCauseLeads[Mathf.Clamp(tone, 0, 2)];
                r = nl[(int)(Roll(e, "noCauseLead:" + what, e.Serial) * nl.Length) % nl.Length];
            }
            return r;
        }

        // v0.73.0 system 5 (player-side variants): the first keys of a player row. Without a player variant this is just the
        // NoCause key (as before). A Khajiit player gets every key in the normal order with its ":Khajiit" form tried first:
        // [what:NoCause:T:Khajiit, what:NoCause:T,] what:<ev>:T:Khajiit, what:<ev>:T, ..., what:T:Khajiit, what:T.
        internal static List<string> PlayerKeyOrder(string what, string t, List<string> chain, bool none, bool khajiit)
        {
            if (!khajiit) return none ? new List<string> { what + ":NoCause:" + t } : null;
            var ks = new List<string>();
            if (none) { ks.Add(what + ":NoCause:" + t + ":Khajiit"); ks.Add(what + ":NoCause:" + t); }
            if (chain != null) foreach (string ev in chain) { ks.Add(what + ":" + ev + ":" + t + ":Khajiit"); ks.Add(what + ":" + ev + ":" + t); }
            ks.Add(what + ":" + t + ":Khajiit"); ks.Add(what + ":" + t);
            return ks;
        }

        static readonly System.Text.RegularExpressions.Regex ExcuseLead = new System.Text.RegularExpressions.Regex(
            @"\b(honest(ly)?|truth|don'?t be|look here|listen,? I|I swear|believe me|to be fair|in fairness)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
        static readonly string[][] NoCauseLeads =
        {
            new[] { "If you could spare me a moment, %address,...", "Perhaps you'd humour me, %address,...", "If I may, %address,..." },
            new[] { "Come on,...", "Just a moment,...", "Hear me out,..." },
            new[] { "Come on,...", "One minute,...", "Hear me out,..." },
        };

        // v0.67.9: built-in no-cause wording [Polite, Normal, Blunt] for the smooth-talk path.
        static string[] NoCauseFallback(string what)
        {
            if (what == null) return null;
            if (what.StartsWith("Path:Smooth:Lead:", StringComparison.Ordinal))
                return new[] { "If I may, %address,...", "Look,...", "Look,..." };
            if (what.StartsWith("Path:Smooth:Way:", StringComparison.Ordinal))
            {
                if (what.EndsWith(":Compliment", StringComparison.Ordinal))
                    return new[] { "you strike me as someone worth a moment of my time.", "you look like someone who knows what's what.", "you look like you know things." };
                if (what.EndsWith(":Common", StringComparison.Ordinal))
                    return new[] { "we're not so different, you and I.", "we're the same sort, you and me.", "we're the same sort." };
                if (what.EndsWith(":Jest", StringComparison.Ordinal))
                    return new[] { "I promise I'm better company than I look.", "I'm more fun than I look.", "I'm good company, promise." };
            }
            return null;
        }

        public static float RollPublic(Ev e, string what, int n) { return Roll(e, what, n); }
    }

    // ---------------- UI ----------------
    // v0.43.0 (user, 2026-12-17): every response is a SENTENCE PATH like the Ask path. The lead row opens a step whose
    // "< ..." header is the sentence so far; each click adds a fragment; the last click speaks the whole sentence
    // (ContextualResponses.JoinSentence). Apologize > excuses (or "make it up to you" > bribe); Bribe > "How does..." >
    // prices in the sentence / a sum of your own (number box), or "Name your price" > pay / decline; Intimidate > one
    // threat per means the player really has; Smooth talk > lead > follow-ups (Compliment / Common / Jest). Failed
    // choices stay grey; what is still offered depends on how the last try went (plan section 4).
    public partial class ConversationModeMain
    {
        // Built-in wording [Polite, Normal, Blunt] for when the line files have nothing. A row is what the player says.
        static readonly string[] RowApologize = { "I am so very sorry, %address,...", "I'm sorry, %address,...", "Sorry,..." };
        static readonly string[] RowApologizeAgain = { "Please, hear me out, %address,...", "Let me try that again,...", "Alright, listen,..." };
        static readonly string[] RowSorry = { "I forgot my manners.", "that was out of line.", "my mistake." };
        static readonly string[] RowSilence = { "allow me to make amends,...", "let me make it up to you,...", "maybe this helps you forget,..." };
        static readonly string[] RowBribeFix = { "Perhaps some coin would smooth this over,...", "Come on, I'm sure a little gold could change your mind,...", "Gold fixes most things,..." };
        static readonly string[] RowBribeTalk = { "Perhaps some coin would help you speak freely,...", "Come on, I'm sure a little gold could change your mind,...", "Gold loosens tongues,..." };
        static readonly string[] RowBribeLook = { "Perhaps I might pay for the privilege of looking,...", "Come on, surely a little gold buys a look,...", "Everything has a price,..." };
        static readonly string[] RowBribeAsk = { "so would...", "so how does...", "so will..." };
        static readonly string[] RowBribeAmount = { "%gold be acceptable, %address?", "%gold sound, %address?", "%gold do it?" };
        static readonly string[] RowBribeOwn = { "so how would my own offer of...", "so how does my own offer of...", "so what about my own offer of..." };
        static readonly string[] RowBribeHaggle = { "so what would you consider fair?", "so name your price.", "so how much?" };
        static readonly string[] RowBribePay = { "Very well. Agreed.", "Deal.", "Fine. Take it." };
        static readonly string[] RowBribeDecline = { "That is rather too rich for me.", "Too much.", "Forget it." };
        // v0.49.0 retry path: "I hear you, but..." > plea / gold / threat, each aimed at the refused question.
        static readonly string[] RowRetryLead = { "I understand, %address, but...", "I hear you, but...", "Listen,..." };
        static readonly string[] RowRetryPlea = { "might you make an exception, just this once?", "could you answer it anyway, as a favour?", "just answer the question, would you?" };
        static readonly string[] RowRetryBribe = { "perhaps some coin would change your mind,...", "maybe a little gold changes your mind,...", "maybe gold loosens your tongue,..." };
        static readonly string[] RowRetryThreat = { "I would advise you to answer, or...", "you'll answer me, or...", "answer me, or..." };
        static readonly string[] RowLetGo = { "Let us leave it there.", "Never mind.", "Forget it." };
        static readonly string[] RowBack = { "...on second thought.", "...never mind.", "...forget it." };
        static readonly string[] RowThreatLead = { "I would advise you to hold your tongue, or...", "If you don't shut your mouth,...", "Keep that up and..." };
        static readonly string[] RowRefundLead = { "You will return my gold, or...", "You'll give my gold back, or...", "Hand my gold back, or..." };
        static readonly Dictionary<string, string[]> ThreatMeansWords = new Dictionary<string, string[]>
        {
            { "Strength", new[] { "...I shall see that %deity meets you sooner than planned.", "...I'll shut it for you, and it won't open again.", "...you'll be picking up your teeth." } },
            { "Blade",    new[] { "...my blade will finish this conversation for us.", "...you'll find out how sharp my blade is.", "...my steel does the talking." } },
            { "Magic",    new[] { "...I shall show you what a spell does to a body.", "...I'll burn the words right out of you.", "...you'll be a smoking stain." } },
            { "Shadow",   new[] { "...you may find you sleep less soundly, for doors are no trouble to me.", "...one night you won't wake up.", "...you'll never see me coming." } },
            { "Guild",    new[] { "...those I answer to will take an interest in you.", "...my guild will pay you a visit.", "...my friends come asking about you." } },
            { "Rank",     new[] { "...you will answer to someone of my rank.", "...my rank will make your life very hard.", "...I'll have you dealt with, and I have the rank for it." } },
            { "Fame",     new[] { "...you will become another tale they tell about me.", "...you'll be part of my next story.", "...you know what happens next, because you've heard the tales." } },
        };
        static readonly Dictionary<string, string[]> SmoothWords = new Dictionary<string, string[]>
        {
            { "Lantern", new[] { "Surely, among people like us,...", "Come on, between people like us,...", "You and I both know that..." } },
            { "Kin",     new[] { "We are of the same fold, you and I, so...", "Come on, we're on the same side, so...", "We're the same kind, so..." } },
            { "Charm",   new[] { "If I may,...", "Come now,...", "Look,..." } },   // v0.64.4: no "Forgive me" (no cause needed)
            { "Courtly", new[] { "If you would permit me to say so,...", "If you'll allow me,...", "Let me put it properly:..." } },
            { "Street",  new[] { "We both know how this goes, so...", "Come on, we both know how these things go, so...", "Spare me the act, because..." } },
        };
        static readonly Dictionary<string, string[]> SmoothWayWords = new Dictionary<string, string[]>
        {
            { "Compliment", new[] { "someone as gracious as you surely has better things to do than hold a grudge.", "you're far too clever to let a little thing like this sour us.", "you're better than this, and we both know it." } },
            { "Common",     new[] { "people like us ought to look out for one another.", "we're the same sort, you and I, so let it pass.", "we're on the same side here, so drop it." } },
            { "Jest",       new[] { "in my defence, it has been a very long day.", "worse things have happened to better people.", "if that's the worst I do today, call it a good day." } },
        };
        // Smooth kind -> Persuade approach whose maths it uses (0 Admire = Etiquette, 1 Joke = Personality, 2 Coerce = Streetwise)
        static readonly Dictionary<string, int> SmoothApproach = new Dictionary<string, int> { { "Kin", 0 }, { "Charm", 1 }, { "Courtly", 0 }, { "Street", 2 } };
        const int MaxExcuseRows = 6;

        // Called every frame while a conversation is open: shows a raised event's rows once the NPC has finished.
        void TickResponses()
        {
            ContextualResponses.Ev e = ContextualResponses.Pending;
            if (e == null)
            {
                // v0.41.0: rows left over from a finished event (conversation ended, event closed elsewhere)
                ConversationLayout l0 = CurrentLayout();
                if (l0 != null && l0.HasResponseRows && !l0.ServiceRows && !BanterShowing(l0) && !DoubleDownShowing(l0) && !TiShowing(l0) && (ContextualResponses.Active == null || ContextualResponses.Active.Closed)) l0.ClearResponseRows();   // v0.96.0: banter rows have no event. v0.99.54 (user 12-24 03:13 "I don't get the option to accept them anywhere"): touch invites and double down have no event either; this line wiped their rows the frame after they were offered
                return;
            }
            ConversationLayout lay = CurrentLayout();
            if (e.C != Social.Current) { ContextualResponses.Pending = null; return; }
            if (lay == null) return;   // v0.60.9 (audit): first talk of a session, the layout is built next frame
            if (lay.IsTalking || SpeechQueuePending || BustSequenceActive || EyesUpBusy || lay.OfferActive) return;
            if (e.K != ContextualResponses.Kind.Dismiss && WalkOutPending) { ContextualResponses.Pending = null; return; }
            if (QuickDropNew(lay, e)) { ContextualResponses.Pending = null; return; }   // v0.95.0 priority
            ContextualResponses.Pending = null;
            ContextualResponses.Active = e;
            ContextualResponses.Shown(e);
            FreezeWatch.Step("Second chances rows (" + e.K + ")");
            ShowResponses(e);
        }

        static bool LookEvent(ContextualResponses.Ev e) { return e.Peek && e.K != ContextualResponses.Kind.Dismiss; }

        // The row's wording for each tone (picked once, so it does not change while shown), tokens filled.
        static string[] Worded(ContextualResponses.Ev e, string key, string[] fallback, int gold = -1)
        {
            var r = new string[3];
            for (int t = 0; t < 3; t++)
            {
                r[t] = ContextualResponses.Say(e, key, t, fallback);
                // v0.43.3 sentence rule: a lead is one sentence that trails off (or a question); else the built-in one
                if (!ContextualResponses.LeadValid(r[t]) && ContextualResponses.LeadValid(fallback[Mathf.Clamp(t, 0, fallback.Length - 1)])) r[t] = fallback[Mathf.Clamp(t, 0, fallback.Length - 1)];
            }
            if (gold >= 0) for (int t = 0; t < 3; t++) if (r[t] != null) r[t] = r[t].Replace("%gold", gold + " gold");
            return r;
        }

        // One tone's wording (inside a path the tone is locked).
        // Tokens other than %gold stay until the sentence is joined (a %deity at the start must not be lower-cased).
        static string Word(ContextualResponses.Ev e, string key, string[] fallback, int tone, int gold = -1, bool cont = true, bool apology = false, bool capital = false)
        {
            string s = ContextualResponses.Say(e, key, tone, fallback);
            // v0.43.3 sentence rule: a continuation that restarts the sentence or holds two sentences is not used
            if (cont && !ContextualResponses.Valid(s, apology, capital)) s = fallback[Mathf.Clamp(tone, 0, fallback.Length - 1)];
            return gold >= 0 && s != null ? s.Replace("%gold", gold + " gold") : s;
        }

        // What a row shows / what the player says (tokens filled).
        static string Shown(ContextualResponses.Ev e, string frag) { return ContextualResponses.Fill(e, ContextualResponses.RowText(frag), CurTone()); }
        static string Said(ContextualResponses.Ev e, List<string> frags, bool clause = false) { return ContextualResponses.Fill(e, ContextualResponses.JoinSentence(frags, clause), CurTone()); }
        // v0.51.2: the tone the player speaks in now (0 Polite, 1 Normal, 2 Blunt); every act passes it to Web.txt (TONE RULE).
        // v0.52.0: -1 when no conversation layout is open (no tone spoken).
        // v0.67.23: the self-test forces a tone to prove each feature really reads it (-1 = off, always off in play).
        internal static int ToneOverride = -1;
        internal static int SpokenTone() { if (ToneOverride >= 0) return ToneOverride; ConversationLayout lay = Instance != null ? Instance.CurrentLayout() : null; return lay != null ? lay.ToneIndex() : -1; }
        internal static int CurTone() { if (ToneOverride >= 0) return ToneOverride; ConversationLayout lay = Instance != null ? Instance.CurrentLayout() : null; return lay != null ? lay.ToneIndex() : 1; }

        int Tone() { ConversationLayout lay = CurrentLayout(); return lay != null ? lay.ToneIndex() : 1; }

        static bool LeadEndsQuestion(List<string> frags) { return frags.Count > 0 && frags[frags.Count - 1] != null && frags[frags.Count - 1].TrimEnd().EndsWith("?"); }

        static List<string> With(List<string> frags, string f) { var r = new List<string>(frags); r.Add(f); return r; }

        // ---- What may be offered now (plan section 4) ----
        // v0.46.0: which responses a moment offers comes from Web.txt [Group:CanApologize|CanBribe|CanIntimidate|CanSmooth].
        // The Children guard and the player's Bribe/Intimidate settings stay in code on purpose.
        static bool dmRowShown(ContextualResponses.Ev e) { return e.Demand != null && !e.Demand.Done; }
        internal static bool CanApologize(ContextualResponses.Ev e) { return Web.Is("CanApologize", e.C, e); }
        internal static bool CanBribe(ContextualResponses.Ev e)
        {
            SocialContext c = e.C;
            if (Web.IsChild(c) || !SocialActs.BribeOn) return false;
            return Web.Is("CanBribe", c, e)
                && Prices(e, "Fix").Count > 0;
        }
        internal static bool CanIntimidate(ContextualResponses.Ev e)
        {
            SocialContext c = e.C;
            if (Web.IsChild(c) || !SocialActs.IntimidateOn) return false;
            return Web.Is("CanIntimidate", c, e);
        }
        internal static bool CanSmooth(ContextualResponses.Ev e) { return Web.Is("CanSmooth", e.C, e); }

        static string BribePurpose(ContextualResponses.Ev e)
        {
            if (LookEvent(e)) return "Look";
            if (e.K == ContextualResponses.Kind.Deflect || e.K == ContextualResponses.Kind.Refused) return "Talk";
            return "Fix";
        }

        void ShowResponses(ContextualResponses.Ev e)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || e.Closed) { CloseResponses(e, false); return; }
            SocialContext c = e.C;
            var list = new List<ConversationLayout.ResponseRow>();

            if (e.K == ContextualResponses.Kind.Deflect)
            {
                // v0.49.0 (user): only "could I still ask..." retries a refused question; a plain apology doesn't.
                if (e.Retry == null || !Web.Is("CanRetry", c, e)) { CloseResponses(e); return; }
                string[] w = Worded(e, "Path:Retry:Lead", RowRetryLead);
                if (CanApologize(e) || CanBribe(e) || CanIntimidate(e))
                    list.Add(new ConversationLayout.ResponseRow { Labels = w, Opens = true, Act = () => RetryMenu(e, new List<string> { w[Tone()] }) });
            }
            else
            {
            Retaliation.Demand dm = e.Demand != null && !e.Demand.Done ? e.Demand : null;
            if (dm != null)
            {
                string[] w = Worded(e, dm.Fine ? "Path:Demand:Lead:Fine" : "Path:Demand:Lead", Worded(e, "Path:Demand:Lead", RowDemandLead), dm.Amount);
                list.Add(new ConversationLayout.ResponseRow { Labels = w, Opens = true, Act = () => DemandMenu(e, new List<string> { w[Tone()] }) });
            }
            // v0.67.16 (user: "an option ... along the lines of 'what did I do?' so I can get an explanation"): offered
            // with Apologize, once per moment. The NPC explains the cause or deflects (Web [Sum:WhyExplainChance]).
            if ((CanApologize(e) || e.K == ContextualResponses.Kind.Refused) && !e.Used.Contains("Why") && e.Cause != "Fists")
            {
                string[] w = Worded(e, "Row:Why", RowWhy);
                list.Add(new ConversationLayout.ResponseRow { Labels = w, Act = () => WhyAsk(e, w[Tone()]) });
            }
            if (CanApologize(e))
            {
                string[] w = e.ApologyTries == 0
                    ? Worded(e, "Path:Apology:Lead", Worded(e, "Row:Apologize", RowApologize))
                    : Worded(e, "Path:Apology:Again", Worded(e, "Row:ApologizeAgain", RowApologizeAgain));
                list.Add(new ConversationLayout.ResponseRow { Labels = w, Opens = true, Act = () => ApologyMenu(e, new List<string> { w[Tone()] }) });
            }
            if (CanBribe(e) && dm == null)
            {
                string p = BribePurpose(e);
                string[] fb = p == "Look" ? RowBribeLook : p == "Talk" ? RowBribeTalk : RowBribeFix;
                string[] w = Worded(e, "Path:Bribe:Lead:" + p, Worded(e, "Bribe:Offer", fb));
                list.Add(new ConversationLayout.ResponseRow { Labels = w, Opens = true, Act = () => BribeMenu(e, p, new List<string> { w[Tone()] }) });
            }
            if (CanIntimidate(e))
            {
                Retaliation.FeeRecord fee = e.K == ContextualResponses.Kind.Penalty ? Retaliation.FeeToday(c) : null;
                if (fee != null && fee.Amount <= 0) fee = null;
                string[] w = fee != null ? Worded(e, "Path:Intimidate:Refund:Lead", RowRefundLead) : Worded(e, "Path:Intimidate:Lead", RowThreatLead);
                list.Add(new ConversationLayout.ResponseRow { Labels = w, Opens = true, Act = () => IntimidateMenu(e, fee, new List<string> { w[Tone()] }) });
            }
            if (CanSmooth(e) && (dm == null || !dm.Fine))
                foreach (string kind in SmoothKinds(e))
                {
                    string k = kind;
                    if (ContextualResponses.SmoothWays(e, k).TrueForAll(w0 => e.Tried.Contains("Smooth:" + k + ":" + w0))) continue;
                    string[] fb;
                    if (!SmoothWords.TryGetValue(k, out fb)) fb = SmoothWords["Charm"];   // a kind added in Web.txt
                    string[] w = Worded(e, "Path:Smooth:Lead:" + k, fb);
                    list.Add(new ConversationLayout.ResponseRow { Labels = w, Opens = true, Act = () => SmoothMenu(e, k, new List<string> { w[Tone()] }) });
                }
            }
            // v0.99.22 DOUBLE DOWN (user go 12-23 05:27): a bold compliment instead of an apology after a stare bust
            {
                ConversationLayout.ResponseRow dd = DoubleDownMomentRow(e);
                if (dd != null) list.Add(dd);
            }
            // v0.99.27 TOUCH INVITES (user 06:08): offer gold to touch instead of apologizing
            ConversationLayout.ResponseRow tb = TouchBribeRow(e);
            if (tb != null) list.Add(tb);
            // v0.41.0 (user): the rows sit in the normal menu, so "let it go" = say something else. Only a dismissal keeps
            // it (the NPC is waiting to walk out).
            if (e.K == ContextualResponses.Kind.Dismiss && (e.Demand == null || e.Demand.Done))
                list.Add(new ConversationLayout.ResponseRow { Labels = Worded(e, "Row:LetGo", RowLetGo), Act = () => CloseResponses(e) });
            if (list.Count == 0 || (list.Count == 1 && e.K == ContextualResponses.Kind.Dismiss && e.Used.Count > 0 && !CanApologize(e) && !CanBribe(e)))
            {
                if (list.Count == 0) { CloseResponses(e); return; }
            }
            foreach (var rr in list)
                if (rr.Labels != null) { var f = new string[rr.Labels.Length]; for (int t = 0; t < f.Length; t++) f[t] = ContextualResponses.HeaderText(ContextualResponses.Fill(e, rr.Labels[t], t)); rr.Labels = f; }
            lay.SetResponseRows(list, false);
            QuickOffer(lay, e, false);   // v0.95.0 timed replies (right panel)
            if (e.K == ContextualResponses.Kind.Refused || e.K == ContextualResponses.Kind.Deflect) NoteDenied(e.C, "SecondChances", null, false, e);   // v0.86.3: fists now = the threat
            if (e.Demand != null && !e.Demand.Done) { ConversationLayout.GoldHud = true; MarkFistsDeal("SecondChances", list, 0, null, null, null, e); }
            else if (tb != null && lay.HasRow(tb)) ConversationLayout.GoldHud = true;   // v0.99.27 rule 26: the offer to touch names a price   // v0.85.0 user rule: gold shown on every transaction; v0.86.0 fists = a threat
            lay.OnOtherChoice = () => { Debug.Log("[ConversationMode] Second chances: the player moved on (" + e.K + ")."); CloseResponses(e, true, false); };
            // v0.64.4: why each row is there (user report: apology options on a first meeting)
            var kinds = new List<string>();
            if (dmRowShown(e)) kinds.Add("Demand");
            if (e.K != ContextualResponses.Kind.Deflect)
            {
                if ((CanApologize(e) || e.K == ContextualResponses.Kind.Refused) && e.Cause != "Fists") kinds.Add("Why");
                if (CanApologize(e)) kinds.Add("Apology");
                if (CanBribe(e)) kinds.Add("Bribe");
                if (CanIntimidate(e)) kinds.Add("Intimidate");
                if (CanSmooth(e)) kinds.Add("Smooth:" + string.Join("/", SmoothKinds(e).ToArray()));
                if (e.Peek && e.K == ContextualResponses.Kind.Bust && !e.Used.Contains("DoubleDown") && DoubleDownCan(e.C, "Stare:" + (e.Action == "EyesUp" || e.Action == "Again" ? e.Action : "Busted"))) kinds.Add("DoubleDown");   // v0.99.22
            }
            else kinds.Add("Retry");
            SocialContext dc = e.C;
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Second chances: " + list.Count + " rows for " + e.K + " [" + string.Join(", ", kinds.ToArray()) + "]; player cause " + (ContextualResponses.NoCause(e) ? "NO" : "yes")
                + " (busted " + (dc != null && dc.Npc != null ? dc.Npc.Busted + " from " + dc.BustedAtOpen : "?") + ", dismissed " + (dc != null && dc.Npc != null ? dc.Npc.Dismissed + " from " + dc.DismissedAtOpen : "?")
                + ", opinion today " + (dc != null && dc.Npc != null ? NpcDisposition.NetToday(dc.Npc.Key) + " from " + dc.NetAtOpen : "?") + ", earlier said " + ContextualResponses.EarlierSaid
                + ", met " + (dc != null && dc.Npc != null ? dc.Npc.TimesMet.ToString() : "?") + ", npc " + (dc != null && dc.Npc != null ? dc.Npc.Key : "?") + ").");
        }

        internal static List<string> SmoothKinds(ContextualResponses.Ev e)
        {
            // Web.txt [List:SmoothKinds]: which smooth-talk ways the player has. The Children guard stays in code:
            // no Lantern (look) talk with a child, whatever Web.txt says.
            List<string> r = Web.ListOnly("SmoothKinds", e.C, e);
            if (e.C.InChain(514)) r.Remove("Lantern");
            return r;
        }

        // A look costs more than an answer (except where looking is the trade).
        internal static float PriceScale(ContextualResponses.Ev e)
        {
            return Web.Sum("BribeLookPrice", e.C, 1f, Web.NoBuiltIn, e);   // v0.41.0: Web.txt
        }

        // Three prices from the NPC's own price (greed, wealth, group, the player's level, the look surcharge) that the
        // player can pay. A second try after a refusal starts higher.
        internal static List<int> Prices(ContextualResponses.Ev e, string purpose)
        {
            var r = new List<int>();
            int gold = 0;
            try { gold = SocialActs.Player.GoldPieces; } catch { }
            int price = Mathf.RoundToInt(SocialActs.Price(e.C) * PriceScale(e));
            for (int i = 0; i < 3; i++)
            {
                // Web.txt [Sum:BribeStep] (Choice = Low | Mid | High), the share of the NPC's price offered.
                float f = Web.Sum("BribeStep", e.C, 0f, Web.NoBuiltIn, e, -1, i == 0 ? "Low" : i == 1 ? "Mid" : "High");
                int a = Mathf.Max(5, Mathf.RoundToInt(price * f / 5f) * 5);
                if (a <= gold && !r.Contains(a)) r.Add(a);
            }
            return r;
        }

        // ---- Common ----
        static readonly string[] RowWhy = { "Forgive me, but what have I done?", "Wait, what did I do?", "What did I do?" };

        // v0.67.16: "What did I do?". Cause = the event's own cause (Punch, Space, Peek...) then its kind (Bust, Penalty,
        // Dismiss, Silent, Hit...), "Earlier" when the brush-off is about earlier today. Lines [Why:Explain:<Cause>:<Mood>]
        // (event chain, variants incl. Tone) or [Why:Deflect:<Mood>]; built-in wording otherwise.
        void WhyAsk(ContextualResponses.Ev e, string said)
        {
            e.Used.Add("Why");
            int tone = Tone();
            int mood;
            Disposition(out mood);
            string m = Face.LineMood(mood);   // v0.90.2
            string cause = ContextualResponses.NoCause(e) ? "NoCause" : ContextualResponses.EarlierSaid && e.K == ContextualResponses.Kind.Refused ? "Earlier" : (e.Cause ?? e.K.ToString());
            float chance = Web.Sum("WhyExplainChance", e.C, 0f, Web.NoBuiltIn, e, tone, cause);
            bool explain = ContextualResponses.RollPublic(e, "why", e.Serial) < chance;
            string fb;
            if (!explain) fb = m == "Angry" ? "You know exactly what you did." : "Don't play the fool with me.";
            else if (!WhyBuiltIn.TryGetValue(cause, out fb)) fb = "You know what you did. Think about it.";
            // v0.67.19: FindKeys tries the web-tag variants of every key before any plain section, so the writer's
            // spread on the mood-less [Why:Explain:<Cause>:<variant>] and [Why:Deflect:<variant>] keys is reached.
            string k = e.K.ToString();
            var keys = explain
                ? new List<string> { "Why:Explain:" + cause + ":" + m, "Why:Explain:" + cause }
                : new List<string> { "Why:Deflect:" + cause + ":" + m, "Why:Deflect:" + m, "Why:Deflect" };
            if (explain && cause != k) { keys.Add("Why:Explain:" + k + ":" + m); keys.Add("Why:Explain:" + k); }
            string reply = ContextualResponses.FindKeys(e.C, keys, fb);
            reply = ContextualResponses.Fill(e, reply, tone);
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Second chances: 'what did I do?' on " + e.K + " (cause " + cause + "), explain chance " + chance.ToString("0.00") + " -> " + (explain ? "explains" : "deflects") + ".");
            Speak(said, reply, () => ShowResponses(e));
        }
        static readonly Dictionary<string, string> WhyBuiltIn = new Dictionary<string, string>
        {
            { "Bust", "You were staring at me. Don't pretend you weren't." },
            { "Peek", "Your eyes were all over me. I noticed." },
            { "Space", "You were standing far too close." },
            { "Punch", "You struck me. Did you think I'd forget already?" },
            { "Fists", "You just raised your fists at me." },
            { "Hit", "You laid hands on me." },
            { "Penalty", "You know the rules, and you broke them." },
            { "Dismiss", "You'd worn out my patience." },
            { "Silent", "I've nothing more to say to you after that." },
            { "Earlier", "After what happened earlier today? You need to ask?" },
            { "Refused", "Nothing. I simply don't want to talk today." },
            { "NoCause", "Nothing, nothing at all. I'm just not in the mood today." },
        };

        void Speak(string playerLine, string npcLine, Action next)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            lay.ClearResponseRows();
            Busy(lay);
            lay.OfferToneLock = false;
            lay.AddPlayerLine(playerLine);
            npcLine = LongMemory.TakeDecision(npcLine);   // v0.74.0 system 7 (moment C): a Second chances outcome may recall a key memory
            if (string.IsNullOrEmpty(npcLine)) { if (next != null) next(); return; }
            SayLines(new List<string> { npcLine }, next, true);
        }

        void CloseResponses(ContextualResponses.Ev e, bool closeEvent = true, bool endOffer = true)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay != null) { lay.OfferToneLock = false; lay.WithOffer(lay.ClearResponseRows); if (endOffer) lay.EndOffer(); }   // v0.99.47: also an offer kept aside
            if (e != null && closeEvent && e.Demand != null && !e.Demand.Done && (e.Closed || (e.C != null && e.C.Npc != null && e.C.Npc.WalkedOut)))
                ContextualResponses.LapseDemand(e.Demand, "the NPC ended the talk");   // v0.50.1: no second punishment
            else if (e != null && closeEvent && e.Demand != null && !e.Demand.Done)
            {
                // v0.50.0 (user): moving on without answering a demand counts as refusing it, with consequences.
                string o = DemandConsequences(e.Demand, e, "Ignored");
                string say = DemandReply(e, "Demand:Ignored", "Don't think I'll forget that.", -1, o);
                if (!e.C.Silent) EyesUpHere.NoticeFollowUp = say;   // follows the next answer
            }
            if (e != null && closeEvent) e.Closed = true;
            if (ContextualResponses.Active == e) ContextualResponses.Active = null;
        }

        // After a try: the rows again (retry or another way) unless settled.
        void AfterTry(ContextualResponses.Ev e, bool settled)
        {
            if (e.Won && e.Retry != null)
            {
                // v0.49.0: the NPC gave in, so it answers the refused question now.
                Action r = e.Retry;
                e.Retry = null;
                CloseResponses(e);
                Debug.Log("[ConversationMode] Second chances: retry won, asking '" + e.RetryKey + "' again.");
                try { r(); } catch (Exception ex) { Debug.LogWarning("[ConversationMode] Second chances: retry failed: " + ex.Message); }
                return;
            }
            if (settled || e.Closed) { CloseResponses(e); return; }
            ShowResponses(e);
        }

        static ConversationLayout.ResponseRow Fixed(string text, Action act, bool opens = false, bool grey = false)
        {
            return new ConversationLayout.ResponseRow { Labels = new[] { text, text, text }, Act = act, Opens = opens, Grey = grey };
        }

        // A step of a path: frags = the sentence so far (shown as the "< ..." header); back = one step back.
        void OpenStep(ContextualResponses.Ev e, List<ConversationLayout.ResponseRow> rows, List<string> frags, Action back = null, bool clause = false, bool gold = false)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            if (back == null) back = () => ShowResponses(e);
            if (!ConversationLayout.CategoriesLeft)
                rows.Add(new ConversationLayout.ResponseRow { Labels = Worded(e, "Row:Back", RowBack), Act = back });   // v0.48.7: writer's Row:Back
            string head = ConversationLayout.Lead(ContextualResponses.HeaderText(Said(e, frags, clause)));
            string[] h = { head, head, head };
            lay.SetResponseRows(rows, true, ConversationLayout.CategoriesLeft ? h : null, back);
            QuickOffer(lay, e, true);   // v0.95.0 timed replies: a step = a fresh, shorter window, no Back
            if (gold) { ConversationLayout.GoldHud = true; MarkFistsDeal("SecondChances", rows, 0, null, null, null, e); }   // v0.85.0 user rule: the held gold shows on every transaction; v0.86.0 fists = a threat
            lay.OnOtherChoice = () => { Debug.Log("[ConversationMode] Second chances: the player moved on (" + e.K + ")."); CloseResponses(e, true, false); };
        }

        // ---------------- Demands (v0.50.0, user) ----------------
        // "About that 19 gold,..." > pay / haggle / call them out / refuse. Apologize, smooth talk and threats sit beside it
        // in the main menu (a won one drops the demand, ContextualResponses.Win). Odds and outcomes: Web.txt "Demand".
        static readonly string[] RowDemandLead = { "About that %gold, %address,...", "About that %gold,...", "Your %gold?..." };
        static readonly string[] RowDemandPay = { "very well, here it is.", "fine, here it is.", "take it and be done." };
        static readonly string[] RowDemandHaggle = { "would %half settle the matter?", "would %half do?", "%half, and that's generous." };
        static readonly string[] RowDemandRefuse = { "I'm afraid I won't be paying it.", "I'm not paying that.", "you won't see a coin of it." };
        static readonly string[] RowDemandCallOut = { "you do put it all on display, so surely the looking is free.", "you put it all on show, so the looking's free.", "you flaunt it, so don't charge me for looking." };

        internal static Dictionary<string, float> DemandVars(Retaliation.Demand d)
        {
            int gold = 0;
            try { gold = SocialActs.Player.GoldPieces; } catch { }
            return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Amount", d != null ? d.Amount : 0 }, { "Fine", d != null && d.Fine ? 1f : 0f }, { "Greed", d != null && d.C != null ? SocialActs.Greed(d.C) : 0.5f }, { "Gold", gold },
            };
        }

        internal static int HalfOf(Retaliation.Demand d, ContextualResponses.Ev e)
        {
            float share = Mathf.Clamp(Web.Sum("DemandHaggleShare", d.C, 0f, Web.NoBuiltIn, DemandVars(d), e), 0.1f, 0.95f);
            return Mathf.Max(1, Mathf.RoundToInt(d.Amount * share));
        }

        static string DKey(Retaliation.Demand d, string key) { return d.Fine ? key + ":Fine" : key; }

        string DemandReply(ContextualResponses.Ev e, string what, string fb, int gold = -1, string extraFirst = null)
        {
            Retaliation.Demand d = e.Demand;
            int mood;
            Disposition(out mood);
            string m = Face.LineMood(mood);   // v0.90.2
            var first = new List<string>();
            if (d != null && d.Fine) { first.Add(what + ":Fine:" + m); first.Add(what + ":Fine"); }
            first.Add(what + ":" + m);
            string s = ContextualResponses.Reply(e, what, fb, first.ToArray());
            if (s == null) return null;
            if (gold < 0 && d != null) gold = d.Amount;
            return ContextualResponses.Fill(e, s.Replace("%gold", gold + " gold"), Tone(), gold);
        }

        void DemandMenu(ContextualResponses.Ev e, List<string> frags)
        {
            quickStep = "Demand";   // v0.95.0 timed replies
            Retaliation.Demand d = e.Demand;
            if (d == null || d.Done) { ShowResponses(e); return; }
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            int gold = 0;
            try { gold = SocialActs.Player.GoldPieces; } catch { }
            int half = HalfOf(d, e);
            Func<string, string[], string> word = (k, fb) => Word(e, DKey(d, k), new[] { Word(e, k, fb, 0, d.Amount), Word(e, k, fb, 1, d.Amount), Word(e, k, fb, 2, d.Amount) }, tone, d.Amount).Replace("%half", half + " gold");
            if (gold >= d.Amount)
            {
                string p = word("Path:Demand:Pay", RowDemandPay);
                rows.Add(Fixed(Shown(e, p), () => DemandPay(e, Said(e, With(frags, p)))));
            }
            if (gold >= half && Web.Is("CanHaggle", e.C, e))
            {
                string h = word("Path:Demand:Haggle", RowDemandHaggle);
                rows.Add(Fixed(Shown(e, h), () => DemandHaggle(e, Said(e, With(frags, h)), half), false, e.Tried.Contains("Demand:Haggle")));
            }
            if (!d.Fine && !Web.IsChild(e.C) && Web.Is("CanCallOut", e.C, e))
            {
                string co = word("Path:Demand:CallOut", RowDemandCallOut);
                rows.Add(Fixed(Shown(e, co), () => DemandCallOut(e, Said(e, With(frags, co))), false, e.Tried.Contains("Demand:CallOut")));
            }
            string r = word("Path:Demand:Refuse", RowDemandRefuse);
            rows.Add(Fixed(Shown(e, r), () => DemandRefuse(e, Said(e, With(frags, r)))));
            OpenStep(e, rows, frags, null, false, true);   // v0.86.0: a money step (gold shown, fists = a threat)
        }

        void DemandPay(ContextualResponses.Ev e, string line)
        {
            Retaliation.Demand d = e.Demand;
            Retaliation.PayDemand(d, d.Amount);
            NpcDisposition.Change(e.C, "DemandPaid", 1, "paid the demand", DemandVars(d));
            Speak(line, DemandReply(e, "Demand:Paid", d.Fine ? "The matter is settled." : "Good."), () => AfterPaidLook(e, LookEvent(e), d.Amount, d.Fine ? "fine" : "fee"));
        }

        void DemandHaggle(ContextualResponses.Ev e, string line, int half)
        {
            Retaliation.Demand d = e.Demand;
            e.Used.Add("Haggle");
            var v = DemandVars(d);
            float ch = Web.Sum("DemandHaggle", e.C, 0f, Web.NoBuiltIn, v, e, Tone());
            float roll = ContextualResponses.RollPublic(e, "haggle", e.Serial);
            try { SocialActs.Player.TallySkill(DFCareer.Skills.Mercantile, 1); } catch { }
            bool ok = SocialActs.Try(e.C, "Haggle", d.Amount + " -> " + half + " gold", ch, roll, e, out ch);
            if (ok)
            {
                Retaliation.PayDemand(d, half);
                NpcDisposition.Change(e.C, "DemandHaggled", 1, "haggled the demand down", v);
                Speak(line, DemandReply(e, "Demand:Haggle:Accept", "Fine. %gold, and we're done.", half), () => AfterPaidLook(e, LookEvent(e), half, d.Fine ? "fine haggled" : "fee haggled"));
                return;
            }
            e.Tried.Add("Demand:Haggle");
            bool offended = ContextualResponses.RollPublic(e, "haggleOffend", e.Serial) < Web.Sum("DemandHaggleOffend", e.C, 0f, Web.NoBuiltIn, v, e, Tone());
            string reply = DemandReply(e, offended ? "Demand:Haggle:Offended" : "Demand:Haggle:Refuse", offended ? "You insult me." : "The full sum. Now.");
            if (offended)
            {
                NpcDisposition.Change(e.C, "DemandHaggleOffended", 1, "insulting haggle", v);
                string act = ContextualResponses.Escalate(e, Web.Sum("EscalationAnger", e.C, 0f, 0.1f, null, e, -1, "HaggleOffended"), false);
                if (act != null) reply = reply + " " + act;
            }
            Speak(line, reply, () => AfterTry(e, e.Closed));
        }

        void DemandCallOut(ContextualResponses.Ev e, string line)
        {
            Retaliation.Demand d = e.Demand;
            var v = DemandVars(d);
            float ch = Web.Sum("DemandCallOut", e.C, 0f, Web.NoBuiltIn, v, e, Tone());
            float roll = ContextualResponses.RollPublic(e, "callOut", e.Serial);
            try { SocialActs.Player.TallySkill(DFCareer.Skills.Streetwise, 1); } catch { }
            bool ok = SocialActs.Try(e.C, "CallOut", null, ch, roll, e, out ch);
            if (ok)
            {
                Retaliation.CloseDemand(d);
                ConversationLayout.Meta("They drop the demand", ConversationLayout.MetaGood);
                NpcDisposition.Change(e.C, "DemandCalledOut", 1, "called out the demand", v);
                Speak(line, DemandReply(e, "Demand:CallOut:Win", "Hmph. Fine. Keep your coin."), () => AfterTry(e, true));
                return;
            }
            e.Tried.Add("Demand:CallOut");
            string reply = DemandReply(e, "Demand:CallOut:Fail", "Showing isn't free for the likes of you.");
            string act = ContextualResponses.Escalate(e, Web.Sum("EscalationAnger", e.C, 0f, 0.1f, null, e, -1, "CallOutFailed"), false);
            if (act != null) reply = reply + " " + act;
            Speak(line, reply, () => AfterTry(e, e.Closed));
        }

        void DemandRefuse(ContextualResponses.Ev e, string line)
        {
            string outcome = DemandConsequences(e.Demand, e, "Refuse");
            Speak(line, DemandReply(e, "Demand:Refused:" + outcome, outcome == "Guards" ? "Guards!" : "You'll regret that."), () => AfterTry(e, true));
        }

        // Refusing (or walking away from) a demand. Web.txt [First:DemandRefuse] picks what the NPC does, Choice =
        // Refuse | Ignored: Guards, Hit, ThrowOut, Warning, Spell or Grudge. A refused fine also costs legal standing
        // ([Sum:DemandRefuseLegal] x the profile's legal loss). Returns the outcome done (Grudge when the act can't happen).
        internal static string DemandConsequences(Retaliation.Demand d, ContextualResponses.Ev e, string choice)
        {
            if (d == null || d.Done) return "Grudge";
            Retaliation.CloseDemand(d);
            SocialContext c = d.C ?? (e != null ? e.C : null);
            if (c == null || c.Npc == null) return "Grudge";
            var v = DemandVars(d);
            string outcome = Web.FirstWord("DemandRefuse", c, "Grudge", e, CurTone(), choice, v) ?? "Grudge";
            bool questNpc = Retaliation.IsQuestNpc(c) || Retaliation.IsBound(c);   // v0.99.4: a quest NPC only holds a grudge (v0.99.36: a tied-up prisoner too)
            if (questNpc && outcome != "Grudge") { Retaliation.QuestBlocked("refused demand " + outcome); outcome = "Grudge"; }
            NpcDisposition.Change(c, choice == "Ignored" ? "DemandIgnored" : "DemandRefused", 2, (d.Fine ? "fine " : "demand ") + choice.ToLowerInvariant(), v);
            if (d.Fine && !questNpc)
            {
                int loss = Mathf.RoundToInt(d.LegalLoss * Web.Sum("DemandRefuseLegal", c, 0f, Web.NoBuiltIn, v, e, -1, choice));
                try
                {
                    PlayerEntity p = GameManager.Instance.PlayerEntity;
                    int region = GameManager.Instance.PlayerGPS.CurrentRegionIndex;
                    p.RegionData[region].LegalRep = (short)Mathf.Max(-100, p.RegionData[region].LegalRep - loss);
                }
                catch { }
                if (loss > 0) ConversationLayout.Meta("Legal standing -" + loss, ConversationLayout.MetaBad);
            }
            Retaliation.Read r = d.R ?? Retaliation.Assess(c);
            bool open = Social.Current == c && c.Main != null;
            string done = "Grudge";
            switch (outcome)
            {
                case "Guards":
                    if (Retaliation.Do(c, r, "Arrest") != null) { done = outcome; if (open) { c.Npc.WalkedOut = true; c.Main.ScheduleWalkOut(2.4f, false); if (e != null) e.Closed = true; } }
                    break;
                case "Hit":
                    if (open && Retaliation.Do(c, r, "Hit") != null)
                    {
                        done = outcome;
                        if (Retaliation.PendingHit != null) { c.Main.QueueHit(c, Retaliation.PendingHit); Retaliation.PendingHit = null; }
                    }
                    break;
                case "ThrowOut":
                    if (open && Retaliation.ThrowOutChance(c, r, GameManager.Instance.PlayerEnterExit.BuildingType) > 0f && GameManager.Instance.PlayerEnterExit.IsPlayerInsideBuilding)
                    {
                        done = outcome;
                        c.Npc.WalkedOut = true;
                        c.Npc.Dismissed++;
                        c.Main.ScheduleWalkOut(2.4f, true);
                        if (e != null) e.Closed = true;
                    }
                    break;
                case "Warning":
                    if (Retaliation.Do(c, r, "Warning") != null) done = outcome;
                    break;
                case "Spell":
                    if (open && Retaliation.Do(c, r, r.Deity != null ? "Curse" : "Spell") != null) done = outcome;
                    break;
            }
            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Demand: " + choice + " -> " + outcome + (done != outcome ? " (not possible now: grudge)" : "") + ".");
            return done;
        }

        // ---------------- Retry a refused question (v0.49.0) ----------------
        // A vanilla topic: the same list item asked again with the tone roll lifted to a plain answer, shown as a new
        // question/answer pair (the same question line).
        public void RetryVanilla(string question, TalkManager.ListItem item)
        {
            ConversationLayout lay = CurrentLayout();
            TalkManager tm = TalkManager.Instance;
            if (lay == null || tm == null || item == null) return;
            SocialContext c = Social.Current;
            SocialActs.ResetTone(c);
            string answer;
            ContextualResponses.ForceAnswer = true;
            try { answer = tm.GetAnswerText(item); }
            finally { ContextualResponses.ForceAnswer = false; }
            SocialActs.ResetTone(c);   // the next question rolls normally again
            lay.ShowQA(question, answer);
        }

        void RetryMenu(ContextualResponses.Ev e, List<string> frags)
        {
            quickStep = "Retry";   // v0.95.0 timed replies
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            Action self = () => RetryMenu(e, frags);
            if (CanApologize(e))
            {
                string p = Word(e, "Path:Retry:Plea", RowRetryPlea, tone);
                rows.Add(Fixed(Shown(e, p), () => RetryPlea(e, Said(e, With(frags, p)), tone), false, e.Tried.Contains("Excuse:plea")));
            }
            if (CanBribe(e))
            {
                string b = Word(e, "Path:Retry:Bribe", RowRetryBribe, tone);
                rows.Add(Fixed(Shown(e, b), () => BribeMenu(e, "Talk", With(frags, b), self), true));
            }
            if (CanIntimidate(e))
            {
                string t = Word(e, "Path:Retry:Threat", RowRetryThreat, tone);
                rows.Add(Fixed(Shown(e, t), () => IntimidateMenu(e, null, With(frags, t)), true));
            }
            OpenStep(e, rows, frags);
        }

        // A plea: the apology odds for a plain sorry, then Web.txt [Sum:RetryPlea] (own number Apology).
        void RetryPlea(ContextualResponses.Ev e, string line, int tone)
        {
            float ap = ContextualResponses.ApologyChance(e, null, tone);
            float ch = Web.Sum("RetryPlea", e.C, 0f, ap, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Apology", ap } }, e, tone);
            float roll = ContextualResponses.RollPublic(e, "retryPlea" + tone, e.ApologyTries);
            bool ok = SocialActs.Try(e.C, "Apology", "retry plea, " + e.Action, ch, roll, e, out ch);
            try { SocialActs.Player.TallySkill(tone == 2 ? DFCareer.Skills.Streetwise : DFCareer.Skills.Etiquette, 1); } catch { }
            if (ok)
            {
                ContextualResponses.Win(e, "Apology", false);
                Speak(line, ContextualResponses.Reply(e, "Retry:Accept", "Oh, very well.", "Retry:Accept:" + ContextualResponses.MoodWord()), () => AfterTry(e, true));
                return;
            }
            e.Tried.Add("Excuse:plea");
            e.ApologyTries++;
            e.Used.Add("Apology");
            ContextualResponses.Lose(e, "Apology", e.ApologyTries - 1);
            Speak(line, ContextualResponses.Reply(e, "Retry:Refuse", "I said no.", "Retry:Refuse:" + ContextualResponses.MoodWord()), () => AfterTry(e, false));
        }

        // ---------------- Apologize ----------------
        // "I am so sorry, miss..." > the excuses that fit this player and this moment (ApologyReasons.txt conditions:
        // race, stats, skills, rep, guilds, fatigue, health, the NPC's portrait tags, severity...), at most six, the best
        // fitting first; "Let me make it up to you..." (bribe as an apology); a plain sorry.
        void ApologyMenu(ContextualResponses.Ev e, List<string> frags)
        {
            quickStep = "Apology";   // v0.95.0 timed replies
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            var fits = ContextualResponses.ExcusesFor(e);
            fits = fits.OrderByDescending(x => x.Fit).ThenBy(x => SocialActs.Seeded(e.C.Npc.Key + x.Id, Social.Today(), e.Serial)).Take(MaxExcuseRows).ToList();
            foreach (ContextualResponses.Excuse x in fits)
            {
                List<string> pool = x.Lines[tone].Count > 0 ? x.Lines[tone] : x.Lines[1].Count > 0 ? x.Lines[1] : x.Lines[0].Count > 0 ? x.Lines[0] : x.Lines[2];
                if (ConversationLayout.KhajiitPlayer() && x.KLines[tone].Count > 0) pool = x.KLines[tone];   // v0.73.1 own Khajiit form
                pool = pool.Where(l => ContextualResponses.Valid(l, true)).ToList();   // v0.43.3: only lines that continue the lead
                if (pool.Count == 0) continue;
                string line = ContextualResponses.Fill(e, RefusalLines.PlayerTokens(pool[Mathf.Min(pool.Count - 1, (int)(SocialActs.Seeded(e.C.Npc.Key + x.Id, Social.Today(), tone) * pool.Count))]), tone);
                ContextualResponses.Excuse xx = x;
                bool tried = e.Tried.Contains("Excuse:" + x.Id);
                rows.Add(Fixed(Shown(e, line), () => Apologize(e, xx, Said(e, With(frags, line)), tone), false, tried));
            }
            if (CanBribe(e))
            {
                string s = Word(e, "Path:Apology:Silence", RowSilence, tone, -1, true, true);
                rows.Add(Fixed(Shown(e, s), () => BribeMenu(e, "Silence", With(frags, s), () => ApologyMenu(e, frags)), true));
            }
            string plain = Word(e, "Apology:Plain", RowSorry, tone, -1, true, true);
            rows.Add(Fixed(Shown(e, plain), () => Apologize(e, null, Said(e, With(frags, plain)), tone), false, e.Tried.Contains("Excuse:plain")));
            OpenStep(e, rows, frags);
        }

        void Apologize(ContextualResponses.Ev e, ContextualResponses.Excuse x, string line, int tone)
        {
            float ch = ContextualResponses.ApologyChance(e, x, tone);
            float roll = ContextualResponses.RollPublic(e, "apology" + (x != null ? x.Id : "") + tone, e.ApologyTries);
            bool ok = SocialActs.Try(e.C, "Apology", (x != null ? x.Id : "plain") + ", " + e.K, ch, roll, e, out ch);   // v0.46.0: the act pipeline
            try { SocialActs.Player.TallySkill(tone == 2 ? DFCareer.Skills.Streetwise : DFCareer.Skills.Etiquette, 1); } catch { }
            string rid = x != null ? x.Id : null;
            if (ok)
            {
                ContextualResponses.Win(e, "Apology", false);
                Speak(line, ContextualResponses.Reply(e, "Apology:Accept", "Very well. Let us say no more of it.", rid != null ? "Apology:Accept:" + rid : null), () => AfterTry(e, true));
                return;
            }
            e.Tried.Add("Excuse:" + (rid ?? "plain"));
            e.ApologyTries++;
            ContextualResponses.Lose(e, "Apology", e.ApologyTries - 1);
            string reply;
            // v0.46.0: Web.txt [Sum:PatheticAt] (failed apologies before the NPC finds the player pathetic).
            if (e.ApologyTries >= Mathf.RoundToInt(Web.Sum("PatheticAt", e.C, 0f, 2f, e)))
            {
                // "Pathetic" (user): a second failed apology may make the NPC lose its temper or end the conversation
                // (archetype anger, severity, tries); no more apologies or smooth talk after it.
                e.Pathetic = true;
                NpcArch a = Archetypes.For(e.C);
                float anger = 0.10f * e.ApologyTries + (a != null ? a.Anger - 0.3f : 0f) + 0.05f * e.Severity;
                anger = Web.Sum("PatheticAnger", e.C, 0f, anger, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "ArchTemper", a != null ? a.Anger - 0.3f : 0f } }, e);   // v0.43.1
                // v0.46.0: Web.txt [Sum:PatheticEnd] (own number Anger; 1 = always ends).
                float endCh = Web.Sum("PatheticEnd", e.C, 0f, e.ApologyTries >= 3 ? 1.01f : anger * 0.5f,
                    new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Anger", anger } }, e);
                bool end = e.K != ContextualResponses.Kind.Dismiss && ContextualResponses.RollPublic(e, "apologyEnd", e.ApologyTries) < endCh;
                string act = ContextualResponses.Escalate(e, anger - 0.3f, end);
                reply = ContextualResponses.Reply(e, "Apology:Pathetic", "Pathetic. Spare me.");
                if (act != null) reply = reply + " " + act;
                if (e.K == ContextualResponses.Kind.Dismiss) e.Closed = true;
            }
            else
                reply = ContextualResponses.Reply(e, "Apology:Refuse", "Words are cheap.", rid != null ? "Apology:Refuse:" + rid : null);
            Speak(line, reply, () => AfterTry(e, e.Closed));
        }

        // ---------------- Bribe ----------------
        // Lead > "How does..." > "50 gold sound, my dear?" (prices in the sentence) or "a sum of my choosing..." (number
        // box), or "Name your price." > the NPC names its price > pay / decline. Purpose: Talk, Look, Fix or Silence (an
        // apology from the Apologize step).
        void BribeMenu(ContextualResponses.Ev e, string purpose, List<string> frags, Action back = null)
        {
            quickStep = "Bribe";   // v0.95.0 timed replies
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            Action self = () => BribeMenu(e, purpose, frags, back);
            string ask = Word(e, "Path:Bribe:Ask:" + purpose, RowBribeAsk, tone, -1, true, false, LeadEndsQuestion(frags));
            rows.Add(Fixed(Shown(e, ask), () => BribeAmounts(e, purpose, With(frags, ask), self), true));
            if (!e.Tried.Contains("Bribe:Haggle"))
            {
                string h = Word(e, "Path:Bribe:Haggle:" + purpose, RowBribeHaggle, tone, -1, true, false, LeadEndsQuestion(frags));
                rows.Add(Fixed(Shown(e, h), () => BribeHaggle(e, purpose, With(frags, h), self)));
            }
            // v0.48.7 (writer): "so how would my own offer of..." sits beside the Ask row and runs straight into the amount line.
            string own = Word(e, "Path:Bribe:Own", RowBribeOwn, tone, -1, true, false, LeadEndsQuestion(frags));
            rows.Add(Fixed(Shown(e, own), () => BribeOwn(e, purpose, With(frags, own), self), true));
            OpenStep(e, rows, frags, back, false, true);
        }

        void BribeAmounts(ContextualResponses.Ev e, string purpose, List<string> frags, Action back)
        {
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (int amount in Prices(e, purpose))
            {
                int a = amount;
                string end = Word(e, "Path:Bribe:Amount:" + purpose, RowBribeAmount, tone, a);
                if (end.IndexOf(a + " gold", StringComparison.Ordinal) < 0) end = a + " gold. " + end;   // a line without %gold
                rows.Add(Fixed(Shown(e, end), () => BribeTry(e, a, Said(e, With(frags, end)), purpose)));
            }
            OpenStep(e, rows, frags, back, false, true);
        }

        // A sum of the player's own: the game's numeric input box, then the amount line spoken with it.
        void BribeOwn(ContextualResponses.Ev e, string purpose, List<string> frags, Action back)
        {
            Action again = back ?? (() => ShowResponses(e));
            try
            {
                DaggerfallInputMessageBox box = new DaggerfallInputMessageBox(DaggerfallUI.UIManager, DaggerfallUI.UIManager.TopWindow as DaggerfallBaseWindow);
                box.SetTextBoxLabel("Gold: ");
                box.TextBox.Numeric = true;
                box.TextBox.MaxCharacters = 6;
                box.OnGotUserInput += (sender, input) =>
                {
                    int amount;
                    if (!int.TryParse(input, out amount) || amount <= 0) { again(); return; }
                    if (amount > SocialActs.Player.GoldPieces) { ConversationLayout.Notice("You don't have that much gold."); again(); return; }
                    int tone = Tone();
                    string end = Word(e, "Path:Bribe:Amount:" + purpose, RowBribeAmount, tone, amount);
                    if (end.IndexOf(amount + " gold", StringComparison.Ordinal) < 0) end = amount + " gold. " + end;
                    BribeTry(e, amount, Said(e, With(frags, end)), purpose);
                };
                box.Show();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Second chances: gold input box failed: " + ex.Message);
                again();
            }
        }

        // "Name your price": an honest NPC is offended at once; anyone else names a price the player may pay (taken, no
        // roll) or decline (back to the offer, haggling used up).
        void BribeHaggle(ContextualResponses.Ev e, string purpose, List<string> frags, Action back)
        {
            string line = Said(e, frags);
            e.Tried.Add("Bribe:Haggle");
            if (SocialActs.Honest(e.C))
            {
                e.Used.Add("Bribe");
                e.Offended = true;
                NpcDisposition.Change(e.C, "BribeAskedOffended", 1, "bribe asked for (offended)");
                Face.Request("BribeOffended", "Ang", 0f, "offended by a bribe");
                string reply = ContextualResponses.Reply(e, "Bribe:Offended", "How dare you.", "Bribe:Offended:" + purpose);
                if (e.Peek) { string act = ContextualResponses.Escalate(e, Web.Sum("EscalationAnger", e.C, 0f, 0.1f, null, e, -1, "BribeOffended"), false); if (act != null) reply = reply + " " + act; }
                Speak(line, reply, () => AfterTry(e, false));
                return;
            }
            int price = SocialActs.NamedPrice(e.C, PriceScale(e));
            string named = ContextualResponses.Fill(e, ContextualResponses.Reply(e, "Bribe:Name", "%gold. Not a coin less.", "Bribe:Name:" + purpose), Tone(), price);
            if (named.IndexOf(price + " gold", StringComparison.Ordinal) < 0) named = price + " gold. " + named;
            Speak(line, named, () =>
            {
                int tone = Tone();
                var rows = new List<ConversationLayout.ResponseRow>();
                int gold = 0;
                try { gold = SocialActs.Player.GoldPieces; } catch { }
                if (price <= gold)
                {
                    string pay = Word(e, "Path:Bribe:Pay", RowBribePay, tone, price, false);
                    rows.Add(Fixed(Shown(e, pay), () => BribePaid(e, price, Shown(e, pay), purpose)));
                }
                string no = Word(e, "Path:Bribe:Decline", RowBribeDecline, tone, -1, false);
                rows.Add(Fixed(Shown(e, no), () => Speak(Shown(e, no), ContextualResponses.Reply(e, "Bribe:Declined", "Suit yourself."), () => AfterTry(e, false))));
                quickStep = "BribeCounter";   // v0.95.0
                OpenStep(e, rows, new List<string> { line }, () => AfterTry(e, false), false, true);
            });
        }

        void BribePaid(ContextualResponses.Ev e, int amount, string line, string purpose)
        {
            SocialActs.BribeDeal(e.C, amount);
            e.Used.Add("Bribe");
            bool look = purpose == "Look" || (purpose != "Silence" && LookEvent(e));
            bool reveal = RevealsReason(e, purpose);
            ContextualResponses.Win(e, purpose == "Silence" ? "Apology" : "Bribe", look);
            string why = reveal ? PaidReason(e) : null;
            Speak(line, why ?? ContextualResponses.Reply(e, "Bribe:Accept", look ? "Hmph. Look, then. You've paid for it." : "Well, now. That changes things.", "Bribe:Accept:" + purpose), () => AfterPaidLook(e, look, amount, "bribe"));
        }

        // v0.89.0 (user pick 15:39): gold paid on a brush-off with no cause the player knows buys the real reason
        // (BrushReason, Web [First:BrushReason]), not only an open talk. No meta hint (user 15:42: no flavour notices).
        static bool RevealsReason(ContextualResponses.Ev e, string purpose)
        {
            return purpose == "Talk" && e.K == ContextualResponses.Kind.Refused && ContextualResponses.NoCause(e);
        }
        string PaidReason(ContextualResponses.Ev e)
        {
            try
            {
                int mood;
                Disposition(out mood);
                string m = Face.LineMood(mood);   // v0.90.2
                string r = BrushReason.Of(e.C, e);
                if (HiddenLog) Debug.Log("[ConversationMode] Second chances: paid brush-off reason " + r + " (race " + BrushReason.Race + ", fear " + BrushReason.Fear + ", hard " + BrushReason.Hard + ", roll " + BrushReason.Roll + ").");
                return BrushReason.Line(e, r, m);
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] Paid reason: " + ex.Message); return null; }
        }

        // v0.85.8 (user 06:07): a look paid for after a bust starts the peek (after the Second chances step closed).
        void AfterPaidLook(ContextualResponses.Ev e, bool look, int amount, string why)
        {
            bool retry = e.Won && e.Retry != null;
            AfterTry(e, true);
            if (look && !retry) PeekAfterPaidLook(e.C, amount, why);
        }

        void BribeTry(ContextualResponses.Ev e, int amount, string line, string purpose)
        {
            string kind = SocialActs.Bribe(e.C, amount, PriceScale(e));
            e.BribeTries++;
            if (kind == "Accept" || kind == "Generous")
            {
                e.Used.Add("Bribe");
                bool look = purpose == "Look" || (purpose != "Silence" && LookEvent(e));
                bool reveal = RevealsReason(e, purpose);
                ContextualResponses.Win(e, purpose == "Silence" ? "Apology" : "Bribe", look);
                string why = reveal ? PaidReason(e) : null;
                Speak(line, why ?? ContextualResponses.Reply(e, "Bribe:" + kind, look ? "Hmph. Look, then. You've paid for it." : "Well, now. That changes things.", "Bribe:" + kind + ":" + purpose), () => AfterPaidLook(e, look, amount, "bribe"));
                return;
            }
            if (e.K == ContextualResponses.Kind.Refused) ContextualResponses.MarkRefusedTried(e.C);
            // A plain refusal allows one more (higher) offer; an insult or offence ends bribing (offence also smooth talk).
            if (kind != "Refuse") e.Used.Add("Bribe");
            if (kind == "Offended") { e.Offended = true; }   // v0.60.5 (user): no mood notices; the disposition readout glows/shakes instead
            string fb = kind == "Offended" ? "How dare you." : kind == "Insulted" ? "That? You insult me." : "Keep your coin.";
            string reply = ContextualResponses.Reply(e, "Bribe:" + kind, fb, "Bribe:" + kind + ":" + purpose);
            if (kind == "Offended" && e.Peek)
            {
                string act = ContextualResponses.Escalate(e, Web.Sum("EscalationAnger", e.C, 0f, 0.1f, null, e, -1, "BribeOffended"), false);
                if (act != null) reply = reply + " " + act;
            }
            Speak(line, reply, () => AfterTry(e, false));
        }

        // ---------------- Intimidate ----------------
        // "If you don't shut your mouth..." > one threat per means the player really has (strength, blade, magic, shadow,
        // a feared guild, rank, fame), each with its own odds (ContextualResponses.MeansPower). After a fee or fine the
        // lead demands the gold back. A failed threat ends every other way (user).
        // v0.94.0 (user go 12-22 16:35, research/threat-fists-spec.md): TWO rows. Physical (Strength odds; the fists come up
        // after the NPC's outcome line, the result plays out when they go down; ThreatFists.cs) and Plain (one general threat,
        // no fists, odds from the player's strongest [List:ThreatMeans] power, hidden). The means-tailored rows are parked.
        // Children never get here (CanIntimidate); Physical needs the fist (FistAllowed), else it resolves at once as before.
        static readonly string[] RowThreatPlain = { "...you will come to regret it.", "...you'll regret it.", "...you'll be sorry." };
        void IntimidateMenu(ContextualResponses.Ev e, Retaliation.FeeRecord fee, List<string> frags)
        {
            quickStep = "Intimidate";   // v0.95.0 timed replies
            if (!ThreatFistsOn) { IntimidateMenuMeans(e, fee, frags); return; }
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            string[] sfb = ThreatMeansWords["Strength"];
            string strengthKey = "Path:Intimidate:Means:Strength" + (fee != null ? ":Refund" : "");
            string[] strength = { Word(e, strengthKey, sfb, 0), Word(e, strengthKey, sfb, 1), Word(e, strengthKey, sfb, 2) };
            string phys = Word(e, "Path:Intimidate:Physical" + (fee != null ? ":Refund" : ""), strength, tone);
            rows.Add(Fixed(Shown(e, phys), () => ThreatSayAs(e, "Strength", "Strength", Said(e, With(frags, phys), true), fee, 1)));
            string plain = Word(e, "Path:Intimidate:Plain" + (fee != null ? ":Refund" : ""), RowThreatPlain, tone);
            rows.Add(Fixed(Shown(e, plain), () => ThreatSayAs(e, "Plain", BestThreatMeans(e), Said(e, With(frags, plain), true), fee, 2)));
            OpenStep(e, rows, frags, null, true);
        }

        // Setting Immersive > ThreatFists off: one row per means (the pre-0.94 menu).
        void IntimidateMenuMeans(ContextualResponses.Ev e, Retaliation.FeeRecord fee, List<string> frags)
        {
            quickStep = "Intimidate";   // v0.95.0 timed replies
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (string m in ContextualResponses.ThreatMeans(e))
            {
                string means = m;
                string[] fb;
                if (!ThreatMeansWords.TryGetValue(means, out fb)) fb = ThreatMeansWords["Strength"];
                string t = fee != null ? Word(e, "Path:Intimidate:Means:" + means + ":Refund", new[] { Word(e, "Path:Intimidate:Means:" + means, fb, 0), Word(e, "Path:Intimidate:Means:" + means, fb, 1), Word(e, "Path:Intimidate:Means:" + means, fb, 2) }, tone)
                                       : Word(e, "Path:Intimidate:Means:" + means, fb, tone);
                rows.Add(Fixed(Shown(e, t), () => ThreatSay(e, means, Said(e, With(frags, t), true), fee)));
            }
            OpenStep(e, rows, frags, null, true);
        }

        // The means behind a plain threat: the one with the most power for this NPC ([Sum:IntimidatePower] + [Sum:ThreatMeansPower]).
        internal static string BestThreatMeans(ContextualResponses.Ev e)
        {
            string best = "Strength";
            float top = float.MinValue;
            foreach (string m in ContextualResponses.ThreatMeans(e))
            {
                float pw = 0f;
                try { pw = Web.Sum("IntimidatePower", e.C, 0f, Web.NoBuiltIn, null, null, -1, m) + ContextualResponses.MeansPower(e.C, m); } catch { }
                if (pw > top) { top = pw; best = m; }
            }
            return best;
        }

        // The old one-step threat (raised fists at a money choice / after a denial: the fists are already up).
        void ThreatSay(ContextualResponses.Ev e, string threat, string line, Retaliation.FeeRecord refund = null)
        {
            ThreatSayAs(e, threat, threat, line, refund, 0);
        }

        // mode 0 = resolve now (old), 1 = Physical (fist session), 2 = Plain (resolve now, raised fists may escalate it).
        // threat = the reply key part (Strength, Plain, ...); odds = the means the odds use.
        void ThreatSayAs(ContextualResponses.Ev e, string threat, string odds, string line, Retaliation.FeeRecord refund, int mode)
        {
            int tone = Tone();
            e.Used.Add("Intimidate");
            string kind = SocialActs.Intimidate(e.C, odds);
            // A legal fine is the law's money: handing it back takes more fear (rank and a feared guild carry weight).
            // v0.43.1: Web.txt [Sum:RefundFineFail], Choice = the threat kind.
            if (refund != null && kind == "Success" && refund.Fine
                && ContextualResponses.RollPublic(e, "refundFine", 0) < Web.Sum("RefundFineFail", e.C, 0f, odds != "Rank" && odds != "Guild" ? 0.35f : 0f, null, e, tone, odds))
                kind = "Fail";
            if (e.C.Npc.Flags != null && !e.C.Npc.Flags.Contains("threatened")) e.C.Npc.Flags.Add("threatened");
            if (mode == 1 && FistAllowed(e.C) && CurrentLayout() != null) { StartThreatFists(e, threat, line, refund, kind); return; }
            ThreatPlayOut(e, threat, line, refund, kind, false);
            if (mode == 2) NotePlainThreat(e, refund, kind);
        }

        // The threat's result. lineSaid = the outcome line was already spoken (a fist session ending): only the payoff /
        // escalation runs and only the escalation's own words are said.
        // npcLine = said instead of the outcome line (a give-in under the fists).
        void ThreatPlayOut(ContextualResponses.Ev e, string threat, string line, Retaliation.FeeRecord refund, string kind, bool lineSaid, string npcLine = null)
        {
            int tone = Tone();
            string outLine = npcLine ?? (lineSaid ? null : ThreatOutcomeLine(e, threat, refund, kind));   // before the payoff changes the demand / refund
            if (refund != null && refund.Amount > 0 && kind == "Success")
            {
                try { SocialActs.Player.GoldPieces += refund.Amount; } catch { }
                SocialActs.Coin();
                ConversationLayout.Meta("Got " + refund.Amount + " gold back", ConversationLayout.MetaGood);
                Debug.Log("[ConversationMode] Second chances: threat (" + threat + ") won back " + refund.Amount + " gold" + (refund.Fine ? " (fine; legal standing unchanged)" : "") + ".");
                refund.Amount = 0;
                ContextualResponses.Win(e, "Intimidate", false);
                Speak(line, outLine, () => AfterTry(e, true));
                return;
            }
            if (kind == "Success" && e.Demand != null && !e.Demand.Done)
            {
                // v0.86.0 (raised fists at a demand): the NPC drops it
                Retaliation.CloseDemand(e.Demand);
                ConversationLayout.Meta("They drop the demand", ConversationLayout.MetaGood);
                ContextualResponses.Win(e, "Intimidate", LookEvent(e));
                Speak(line, outLine, () => AfterTry(e, true));
                return;
            }
            if (kind == "Success")
            {
                ContextualResponses.Win(e, "Intimidate", LookEvent(e));
                Speak(line, outLine, () => AfterTry(e, true));
                return;
            }
            // A failed threat ends the exchange: the NPC may strike, cast, or end the conversation.
            // Web.txt [Sum:ThreatAnger] and [Sum:ThreatEnd] (the chance a failed threat ends the talk), Choice = Fail | Brave.
            // v0.44.3: the only rules.
            float anger = Web.Sum("ThreatAnger", e.C, 0f, Web.NoBuiltIn, null, e, tone, kind);
            float endCh = Web.Sum("ThreatEnd", e.C, 0f, Web.NoBuiltIn, null, e, tone, kind);
            bool end = e.K != ContextualResponses.Kind.Dismiss && ContextualResponses.RollPublic(e, "threatEnd", 0) < endCh;
            string act = ContextualResponses.Escalate(e, anger, end);
            string reply = outLine ?? "";
            if (act != null) reply = (reply + " " + act).Trim();
            // v0.86.9 (balance report): a failed threat within earshot of a guard calls the guards. Web [First:ThreatFailGuards]
            // (Choice = Fail | Brave). The shout reuses NPC Writer 2's Fists:Deal:Escalate:Guards lines.
            bool callGuards = false;
            if (!Web.IsChild(e.C) && !Retaliation.IsQuestNpc(e.C) && !Retaliation.IsBound(e.C)) { try { callGuards = Web.FirstWord("ThreatFailGuards", e.C, "None", e, tone, kind) == "Guards"; } catch { } }
            if (callGuards)
            {
                string mood = ContextualResponses.MoodWord();
                string shout = ContextualResponses.FindKeys(e.C, new List<string> { "Fists:Deal:Escalate:Guards:" + mood, "Fists:Deal:Escalate:Guards" }, "Guards! Guards!");
                if (!string.IsNullOrEmpty(shout)) reply = (reply + " " + shout).Trim();
                Retaliation.Read rr = null;
                try { rr = Retaliation.Assess(e.C); } catch { }
                if (rr != null && Retaliation.Do(e.C, rr, "Arrest") != null) { e.C.Npc.WalkedOut = true; ScheduleWalkOut(2.4f, false); }
                Debug.Log("[ConversationMode] Second chances: failed threat with a guard in earshot -> the guards are called.");
            }
            if (e.K == ContextualResponses.Kind.Refused) ContextualResponses.MarkRefusedTried(e.C);
            // v0.89.4 (user rule 28): no "They aren't scared" / "They stand up to you" notice
            e.Closed = true;
            Speak(line, reply, () => AfterTry(e, true));
        }

        // The NPC's answer to the threat itself (no payoff, no escalation): the same keys as before.
        string ThreatOutcomeLine(ContextualResponses.Ev e, string threat, Retaliation.FeeRecord refund, string kind)
        {
            if (kind == "Success")
            {
                if (refund != null)
                    return ContextualResponses.Reply(e, "Intimidate:Success:Refund", "Fine! Take your gold, then.", "Intimidate:Success:" + threat + ":Refund");
                if (e.Demand != null && !e.Demand.Done)
                    return ContextualResponses.Reply(e, "Intimidate:Success:Demand", "Alright! Alright. Keep your coin.", "Intimidate:Success:" + threat + ":Demand");
                bool look = LookEvent(e);
                return ContextualResponses.Reply(e, "Intimidate:Success", look ? "Fine. Fine. Look all you want." : "Alright. Alright. No need for that.", "Intimidate:Success:" + threat);
            }
            return ContextualResponses.Reply(e, "Intimidate:" + kind, kind == "Brave" ? "You don't frighten me." : "Is that meant to scare me?",
                refund != null ? "Intimidate:" + kind + ":" + threat + ":Refund" : null, refund != null ? "Intimidate:" + kind + ":Refund" : null, "Intimidate:" + kind + ":" + threat);
        }

        // ---------------- Smooth talk ----------------
        // A lead the player has earned (Lantern, Kin, Charm, Courtly, Street) > its follow-ups (Compliment, Common, Jest),
        // each weighed by the NPC's personality (ContextualResponses.SmoothWay). A failed way goes grey; a second failure
        // ends smooth talk and may anger the NPC. A won look where looks are welcome shows the happy portrait.
        void SmoothMenu(ContextualResponses.Ev e, string kind, List<string> frags)
        {
            quickStep = "Smooth";   // v0.95.0 timed replies
            int tone = Tone();
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (string w0 in ContextualResponses.SmoothWays(e, kind))
            {
                string way = w0;
                string[] fb;
                if (!SmoothWayWords.TryGetValue(way, out fb)) fb = SmoothWayWords["Compliment"];
                string t = Word(e, "Path:Smooth:Way:" + kind + ":" + way, fb, tone);
                bool tried = e.Tried.Contains("Smooth:" + kind + ":" + way);
                rows.Add(Fixed(Shown(e, t), () => SmoothSay(e, kind, way, Said(e, With(frags, t))), false, tried));
            }
            OpenStep(e, rows, frags);
        }

        void SmoothSay(ContextualResponses.Ev e, string kind, string way, string line)
        {
            int tone = Tone();
            // v0.41.0: how each kind works comes from Web.txt: [First:SmoothApproach] (0 Etiquette, 1 Personality,
            // 2 Streetwise, Look = the look chance), [First:SmoothWinsLook], [Sum:SmoothBonus], [First:SmoothSkill].
            int ap;
            string apB = kind == "Lantern" ? "Look" : (SmoothApproach.TryGetValue(kind, out ap) ? ap : 0).ToString();
            string approach = Web.FirstWord("SmoothApproach", e.C, apB, e, -1, kind) ?? apB;
            string winsB = kind == "Lantern" || kind == "Kin" ? "yes" : "no";
            bool look = LookEvent(e) && (Web.FirstWord("SmoothWinsLook", e.C, winsB, e, -1, kind) ?? winsB) == "yes";
            if (!int.TryParse(approach, out ap)) ap = 0;
            float ch = approach == "Look" ? ContextualResponses.LookChance(e)
                : ContextualResponses.SmoothChance(e, ap, kind) + Web.Sum("SmoothBonus", e.C, 0f, kind == "Kin" ? 0.15f : 0f, e, -1, kind);
            ch += ContextualResponses.SmoothWay(e, way, tone);   // v0.43.0: the follow-up suits this personality or not
            float roll = ContextualResponses.RollPublic(e, "smooth" + kind + way, e.SmoothTries);
            bool ok = SocialActs.Try(e.C, "Smooth", kind + "/" + way, ch, roll, e, out ch);   // v0.46.0: the act pipeline (clamp in [Sum:ActOdds])
            e.SmoothTries++;
            try
            {
                string skB = kind == "Street" ? "Streetwise" : "Etiquette";
                string sk = Web.FirstWord("SmoothSkill", e.C, skB, e, -1, kind) ?? skB;
                SocialActs.Player.TallySkill((DFCareer.Skills)Enum.Parse(typeof(DFCareer.Skills), sk, true), 1);
            }
            catch { }
            if (ok)
            {
                e.Used.Add("Smooth");
                ContextualResponses.Win(e, "Smooth", look);
                NpcArch a = Archetypes.For(e.C);
                bool welcome = look && (Web.Is("LooksWelcome", e.C, e.C.InChain(1300) || e.C.InChain(512) || e.C.Role == "Courtesan" || Retaliation.Deity(e.C) == "Dibella")
                    || (a != null && a.Primary.ToString() == "Lover"));
                if (welcome) Face.Request("LookWelcome", "Hap", 0f, "a welcomed look");   // user: the happy Lower portrait where it exists
                if (welcome) LowerPose.Peek(e.C, "LookWelcome", false, false, false);   // v0.92.0: an invited look shows by the skin rule
                string fb = look ? (welcome ? "Mm. Since you ask so sweetly, I don't mind at all." : "Hmph. Since you ask so sweetly. Look, then.") : "Hm. Fair enough. Let's move on.";
                Speak(line, ContextualResponses.Reply(e, "Smooth:Success", fb, welcome ? "Smooth:Success:Look:Welcome" : null, "Smooth:Success:" + kind + ":" + way, "Smooth:Success:" + kind + ":" + e.K), () => AfterTry(e, true));
                return;
            }
            e.Tried.Add("Smooth:" + kind + ":" + way);
            string reply = ContextualResponses.Reply(e, "Smooth:Fail", "Hm. No.", "Smooth:Fail:" + kind + ":" + way, "Smooth:Fail:" + kind + ":" + e.K);
            if (e.SmoothTries >= Mathf.RoundToInt(Web.Sum("SmoothTooHard", e.C, 0f, 2f, e)))   // v0.46.0: Web.txt [Sum:SmoothTooHard]
            {
                // Twice is trying too hard: no more smooth talk, and it may sting.
                e.Used.Add("Smooth");
                ContextualResponses.Lose(e, "Smooth", 1 + (look ? 1 : 0));
                string act = ContextualResponses.Escalate(e, Web.Sum("EscalationAnger", e.C, 0f, 0.05f, null, e, -1, "SmoothTwice"), false);
                if (act != null) reply = reply + " " + act;
            }
            else
                ContextualResponses.Lose(e, "Smooth", look ? 1 : 0);
            if (e.K == ContextualResponses.Kind.Refused) ContextualResponses.MarkRefusedTried(e.C);
            Speak(line, reply, () => AfterTry(e, false));
        }
    }
}
