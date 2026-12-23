// Conversation Mode - idle comments (v0.32.0, user)
// When the player takes too long to pick a topic or an answer, the NPC speaks up ("...Hello?", "You were saying?",
// "Your staring is getting a little uncomfortable"). Three stages that escalate; stage 3 is the last line of the
// stretch (no repeat, the conversation goes on). Any click, key or scroll starts the count again from stage 1.
//
// The timer only runs while the conversation is simply waiting for the player: not while a line is being said or
// typed, while paced speech is queued, during an eyes-up pan or bust, before a walk-out, with History open, while
// another window (service, popup) is on top, or when the NPC is giving the silent treatment.
//
// Lines: IdleLines.txt (written by the dialogue thread). Section names:
//   [Idle:<Angry|Neutral|Happy>:<1|2|3>]          Upper portrait, mood from disposition (<= -10 / >= 40)
//   [Idle:Lower:<Mood>:<Stage>]                   Lower portrait shown AND the NPC knows about the look (tolerated,
//                                                 noticed or busted); unaware NPCs use the Upper lines. Never Children.
// Each idle stage on the Lower portrait also rolls the eyes-up stare check at half the usual catch chance.
//   [Idle:Refusing:<Stage>]                       the NPC refuses to talk (Always talk brush-off)
// Variant sections add ":<Variant>" (the same keys as the other line files, plus Busted / Tolerated and Children).
// Per variant the mood section is tried first, then the mood-less one: [Idle:<Mood>:<Stage>:<V>], [Idle:<Stage>:<V>]
// (Lower: [Idle:Lower:<Mood>:<Stage>:<V>], [Idle:Lower:<Stage>:<V>]). Then the base sections. Lower falls back to
// the Upper lines, Refusing to the Angry ones.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class IdleTalk
    {
        public static bool Enabled = true;     // Immersive > IdleComments
        public static float Delay = 15f;       // Immersive > IdleDelay: seconds of no input before stage 1
        public static float StageGap = 12f;    // Immersive > IdleStageGap: seconds between stages

        const int Children = 514;
        static Dictionary<string, List<string>> lines;
        internal static readonly Dictionary<string, string> lastLine = new Dictionary<string, string>();

        public static int LineCount { get { int n = 0; if (lines != null) foreach (var l in lines.Values) n += l.Count; return n; } }

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "IdleLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ArchIdleLines.txt")
                + "\n" + RefusalLines.ReadLines(mod, "SkimpyLines.txt")   // v0.78.3: Idle:Lower:<n>:Cloth:...Skimpy sections
                + "\n" + RefusalLines.ReadLines(mod, "DayMoodLines.txt")   // v0.79.0: Idle:<Mood>:<n>:DayMood:<Word> sections
                + "\n" + RefusalLines.ReadLines(mod, "IdleWebLines.txt");   // v0.91.3: NPC Writer 2's web-tag idle batch (same-named sections append)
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

        static bool Has(string key, out List<string> pool)
        {
            return lines.TryGetValue(key, out pool) && pool.Count > 0;
        }

        // ---------------- Self-test (v0.77.10, DEV-RULES item 8) ----------------
        // Every mood has a base line at every idle stage (the chain ends on Idle:Neutral:<s> / Idle:<s>), the refused
        // talk has its own line per stage, and no section mixes the Children variant with Lower/Lewd content.
        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                if (lines == null || lines.Count == 0) return "FAIL no idle lines loaded";
                List<string> p;
                for (int st = 1; st <= 3; st++)
                {
                    string s = st.ToString();
                    foreach (string m in new[] { "Angry", "Happy", "Neutral" })
                        if (!Has("Idle:" + m + ":" + s, out p) && !Has("Idle:" + s, out p) && !Has("Idle:Neutral:" + s, out p)) bad.Add("no base line for " + m + " stage " + s);
                    if (!Has("Idle:Refusing:" + s, out p)) bad.Add("no refusing line, stage " + s);
                }
                foreach (string k in lines.Keys)
                    if (k.IndexOf("Children", StringComparison.OrdinalIgnoreCase) >= 0
                        && (k.IndexOf(":Lower", StringComparison.OrdinalIgnoreCase) >= 0 || k.IndexOf("Lewd", StringComparison.OrdinalIgnoreCase) >= 0 || k.IndexOf("Cloth:", StringComparison.OrdinalIgnoreCase) >= 0))
                        bad.Add("child section with lewd/look content: " + k);
            }
            catch (Exception e) { bad.Add("error " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }

        // The idle line for this stage, or null.
        public static string Pick(SocialContext c, int stage, bool refused)
        {
            if (lines == null || lines.Count == 0 || c == null) return null;
            string band = NpcDisposition.Band(c, c.Disposition);   // v0.46.0: Web.txt [First:MoodBand]
            string mood = refused ? "Angry" : Face.LineMoodWord(band == "Low" ? "Angry" : band == "High" ? "Happy" : "Neutral");   // v0.90.2
            bool child = Web.IsChild(c);   // v0.41.0
            if (child && Ripple.Warned(c)) { string cw = Ripple.Line(c, "Idle"); if (!string.IsNullOrEmpty(cw)) return cw; }   // v0.75.0 ripple
            // v0.32.0 (user): Lower lines only once the NPC knows about the look; an unaware NPC just finds the
            // silence odd (Upper lines).
            bool lower = !child && !refused && c.Lower && EyesUpHere.AwareOfLook(c);
            string s = stage.ToString();
            // v0.66.0 race prejudice: an idle remark about the player's race (Web [Sum:PrejudiceChance] Idle)
            if (!refused && !lower)
            {
                // v0.79.1 system 7 moment D: a bonded NPC may lightly bring up a key memory (one mention per talk)
                string mi = LongMemory.IdleLine(c, mood == "Angry" ? -1 : mood == "Happy" ? 1 : 0);
                if (!string.IsNullOrEmpty(mi)) return mi;
                string ai = AreaOpinion.Line(c, "Idle");   // v0.76.1 system 9: town / region talk (once per talk)
                if (!string.IsNullOrEmpty(ai)) return ai;
                string hi = Holidays.IdleLine(c);   // v0.88.0 holidays (once per talk)
                if (!string.IsNullOrEmpty(hi)) return hi;
                string pi = Prejudice.Maybe(c, "Idle");
                if (!string.IsNullOrEmpty(pi)) return pi;
            }

            // [kind with mood, kind without mood] pairs, best first
            var chain = new List<string[]>();
            if (refused) chain.Add(new[] { "Idle:Refusing:" + s, null });
            if (lower) chain.Add(new[] { "Idle:Lower:" + mood + ":" + s, "Idle:Lower:" + s });
            chain.Add(new[] { "Idle:" + mood + ":" + s, "Idle:" + s });
            if (mood != "Neutral") chain.Add(new[] { "Idle:Neutral:" + s, null });

            int always;
            List<string> baseVariants;
            try { baseVariants = EyesUpHere.Variants(c, out always); }
            catch { baseVariants = new List<string>(); always = 0; }
            // this talk's eyes-up state: a strong flavour, tried right after the always-variants
            var state = new List<string>();
            if (c.Npc != null && (c.Npc.Busted > 0 || c.Npc.EyesUp)) state.Add("Busted");
            if (c.Tolerated) state.Add("Tolerated");
            baseVariants.InsertRange(Mathf.Min(always, baseVariants.Count), state);

            string key = c.Npc != null ? c.Npc.Key ?? "" : "";
            string last;
            lastLine.TryGetValue(key, out last);

            foreach (string[] kind in chain)
            {
                bool lowerKind = kind[0].StartsWith("Idle:Lower:", StringComparison.Ordinal);
                List<string> pool = null, p;
                string took = null;   // v0.77.9 CM Auto Test
                for (int i = 0; i < baseVariants.Count && pool == null; i++)
                {
                    string v = baseVariants[i];
                    // what the Lower portrait shows only flavours the Lower lines
                    if (!lowerKind && (v.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase) || v.StartsWith("Look:", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    List<string> found = null; string fk = null;
                    if (Has(kind[0] + ":" + v, out p)) { found = p; fk = kind[0] + ":" + v; }
                    else if (kind[1] != null && Has(kind[1] + ":" + v, out p)) { found = p; fk = kind[1] + ":" + v; }
                    if (found == null) continue;
                    if (i < always || UnityEngine.Random.value < Web.VariantChance()) { pool = found; took = fk; }
                }
                if (pool == null && Has(kind[0], out p)) { pool = p; took = kind[0]; }
                if (pool == null && kind[1] != null && Has(kind[1], out p)) { pool = p; took = kind[1]; }
                if (pool == null) continue;
                CMTest.Picked(took);
                string line = pool[UnityEngine.Random.Range(0, pool.Count)];
                // no immediate repeat for this NPC
                for (int t = 0; t < 4 && pool.Count > 1 && line == last; t++)
                    line = pool[UnityEngine.Random.Range(0, pool.Count)];
                lastLine[key] = line;
                return RefusalLines.PlayerTokens(line);
            }
            return null;
        }
    }

    public partial class ConversationModeMain
    {
        float idleSince = -1f;
        internal float IdleFor { get { return idleSince < 0f ? 0f : Time.realtimeSinceStartup - idleSince; } }   // v0.87.3 face idle drift
        int idleStage;
        SocialContext idleCtx;   // v0.77.17: the talk the idle stage belongs to
        bool idleForce;   // v0.77.8 CM Auto Test (CMTest.IdleNow): the next idle stage fires on the next free frame

        internal bool TestIdleNow()
        {
            if (!IdleTalk.Enabled || activeWindow == null || (idleStage >= 3 && !Moments.Active(Social.Current))) return false;
            idleForce = true;
            return true;
        }

        void ResetIdle()
        {
            idleSince = -1f;
            idleStage = 0;
        }

        void TickIdle()
        {
            if (!IdleTalk.Enabled || activeWindow == null) { ResetIdle(); idleForce = false; return; }
            // v0.77.17 (CM Auto Test run 3): a new talk starts its idle escalation from the beginning, even when it opened
            // right after the last one with no frame in between (service popups reopening the talk); before, stage 3 carried over.
            if (!ReferenceEquals(Social.Current, idleCtx)) { idleCtx = Social.Current; ResetIdle(); }
            float now = Time.realtimeSinceStartup;
            bool moment = Moments.Active(Social.Current);   // v0.84.0: an interaction moment's idle ticks are the NPC's patience, not the player's idleness
            if (!moment && (Input.anyKeyDown || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f))
            {
                idleSince = now;
                idleStage = 0;
                return;
            }
            SocialContext c = Social.Current;
            ConversationLayout lay = CurrentLayout();
            bool paused = c == null || c.Silent || lay == null || lay.IsTalking || lay.HistoryOpen
                || SpeechQueueBusy || SpeechQueuePending || EyesUpBusy || BustSequenceActive || WalkOutPending
                || DaggerfallUI.UIManager.TopWindow != activeWindow;
            if (paused || idleSince < 0f)
            {
                // the wait starts over once the conversation is free again (stage kept: a line just said by us
                // doesn't restart the escalation)
                idleSince = now;
                return;
            }
            if (moment)
            {
                // v0.84.0 interaction moment (Moments.cs): its own tick interval, patience roll, warning / overstay / idle lines
                if (now - idleSince < Moments.IdleDue(c) && !idleForce) return;
                idleForce = false;
                idleSince = now;
                string ml = null;
                try { ml = Moments.IdleTick(c); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Moment idle: " + e.Message); }
                if (!string.IsNullOrEmpty(ml))
                {
                    ml = SvcFill(ml, CurTone(), -1, null);
                    if (BustSequenceActive || EyesUpBusy || WalkOutPending) AddSocialLine(ml);
                    else { lay.AddNpcLineKeepMenu(ml); BanterOffer(c, lay); if (Moments.Name == "Peek") TouchInviteQueue(c, "Peek:Idle"); }   // v0.96.0 timed banter replies; v0.99.27 invite
                }
                return;
            }
            if (idleStage >= 3) return;
            float due = idleStage == 0 ? IdleTalk.Delay : IdleTalk.StageGap;
            try { NpcArch na = Archetypes.For(TalkManager.Instance); if (na != null) due *= na.Patience; } catch { }   // v0.33.0: Jester 0.4x, Sage 1.6x
            if (now - idleSince < due && !idleForce) return;
            idleForce = false;
            idleStage++;
            idleSince = now;
            // v0.32.0 (user): idling on the Lower portrait risks a stare check, at a lower chance than an answer.
            // A bust or tolerated remark takes the idle line's place (the bust plays its usual sequence).
            if (ConversationLayout.FistsUp)   // v0.97.0: the fists' idle lines need the fist (not the open hand)
            {
                string il = null;
                try { il = InteractIdle(c, idleStage); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Interact idle: " + e.Message); }
                if (il != null)
                {
                    if (debugLog) Debug.Log("[ConversationMode] Interact idle, stage " + idleStage + ": " + il);
                    lay.AddNpcLineKeepMenu(SvcFill(il, CurTone(), -1, null));
                    return;
                }
            }
            if (c.Lower)
            {
                EyesUpHere rule = null;
                foreach (ISocialRule r in Social.Rules) if (r is EyesUpHere) rule = (EyesUpHere)r;
                string caught = null;
                try { caught = rule != null ? rule.IdleCheck(c) : null; }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] Idle stare check: " + e.Message); }
                if (caught != null)
                {
                    if (debugLog) Debug.Log("[ConversationMode] Idle stare check caught the look: " + caught);
                    if (BustSequenceActive || EyesUpBusy || WalkOutPending) AddSocialLine(caught);
                    else lay.AddNpcLineKeepMenu(caught);   // tolerated / notice remark: over the menu like an idle line
                    return;
                }
                if (BustSequenceActive || EyesUpBusy || WalkOutPending) return;
            }
            string line = IdleTalk.Pick(c, idleStage, Refused);
            if (line == null) return;
            if (debugLog) Debug.Log("[ConversationMode] Idle comment, stage " + idleStage + ": " + line);
            lay.AddNpcLineKeepMenu(line);   // v0.32.2 (user): idle comments never hide the menu
            TouchInviteQueue(c, "Idle");   // v0.99.27 a warm idle moment may become an invitation (Web decides)
        }
    }
}
