// v0.95.0 (user go 2026-12-22 16:59, research/quick-replies-spec.md): DYNAMIC RESPONSES (timed replies), phase 1.
// The engine, and every existing Second chances moment moved into it. Rows, odds, Web tables, lines and outcomes are
// unchanged; what changes is where and how long they show:
//   * Right panel (ConversationLayout.UpdateQuickPanel): an optional header (the sentence so far), a plain tone word, the
//     rows. The left menu stays the normal menu. Mouse only (1-3 stay the tone hotkeys).
//   * Clock: starts when the rows first show, runs while they show and the NPC is not speaking. Browsing menus and switching
//     tone never move it. [Sum:QuickWindow] for the leads (x setting Immersive > QuickReplyTime), [Sum:QuickStepWindow] for
//     a step (a fresh, shorter window; no Back row). Back at the leads after a step or an answer = what was left of the
//     leads' clock (at least a step window). The rows fade as it runs out.
//   * Lapse: leads -> [First:QuickSilence] (Skip by default = the same as moving on today; a reaction word adds a spoken
//     line [Quick:Silence:<Word>:...] and a face). A lapsed step -> the NPC reacts to the abandoned offer ([Quick:Lapse:...],
//     face Quick:Lapse), then the moment is over. A Dismiss lapse = they walk out (the moment closes, the walk-out goes ahead).
//   * Priority: [Sum:QuickPriority] (Choice = the moment kind). A higher one replaces the showing one (which closes as if the
//     player moved on, no reaction); an equal or lower one is dropped while one shows.
//   * Quick wit: a pick in the first third of the window adds [Sum:QuickSpeed] to the act's odds (SocialActs.Try), only
//     when the reply already fits (rows in Web.txt), capped small.
// Setting Immersive > QuickReplies off (or the old topic-list layout) = the old left-menu Second chances, no timer.
// No hidden values shown, no text about the NPC's mind (rule 28). Memory only (no statics collections).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        string quickStep;                       // the step menu now opening (Demand, Retry, Apology, Bribe, Intimidate, Smooth...)
        ContextualResponses.Ev quickEv;         // the moment the clock belongs to
        float quickLeadLeft = -1f;              // what the leads' clock had left when a step opened
        static int quickFastFrame = -1;

        internal static void QuickPicked(float fractionLeft)
        {
            quickFastFrame = fractionLeft >= 2f / 3f ? Time.frameCount : -1;   // first third of the window
        }
        internal static bool QuickFastNow { get { return quickFastFrame == Time.frameCount; } }

        static bool QuickOn() { return ConversationLayout.QuickPanel && ConversationLayout.CategoriesLeft; }

        internal static float QuickWindowFor(ContextualResponses.Ev e)
        {
            float w = 6f;
            try { w = Web.Sum("QuickWindow", e != null ? e.C : Social.Current, 6f, Web.NoBuiltIn, e, CurTone(), e != null ? e.K.ToString() : null); } catch { }
            return Mathf.Max(1f, w) * Mathf.Clamp(ConversationLayout.QuickTimeScale, 0.5f, 4f);
        }
        internal static float QuickStepWindowFor(ContextualResponses.Ev e, string step)
        {
            float w = 4f;
            try { w = Web.Sum("QuickStepWindow", e != null ? e.C : Social.Current, 4f, Web.NoBuiltIn, e, CurTone(), step ?? (e != null ? e.K.ToString() : null)); } catch { }
            return Mathf.Max(1f, w) * Mathf.Clamp(ConversationLayout.QuickTimeScale, 0.5f, 4f);
        }
        // v0.97.9 (user go 12-22 21:53, tester: the replies fade too fast for the amount of text): window = thinking time
        // (the table: [Sum:QuickWindow] leads, [Sum:QuickStepWindow] steps) + reading time ([Sum:QuickReadPerWord] x the words
        // on screen: header + every row), capped by [Sum:QuickWindowMax]; steps at least 4 s; the QuickReplyTime setting
        // scales the result. Not hover-paused.
        internal static float QuickReadWindow(ConversationLayout lay, SocialContext c, ContextualResponses.Ev e, string choice, float thinking, float min)
        {
            int words = 0;
            try { if (lay != null) words = lay.QuickWordsOnScreen(); } catch { }
            float per = 0.3f, max = 14f;
            try { per = Web.Sum("QuickReadPerWord", c, 0.3f, Web.NoBuiltIn, e, CurTone(), choice); } catch { }
            try { max = Web.Sum("QuickWindowMax", c, 14f, Web.NoBuiltIn, e, CurTone(), choice); } catch { }
            float s = Mathf.Max(1f, thinking) + Mathf.Max(0f, per) * words;
            s = Mathf.Max(min, Mathf.Min(s, Mathf.Max(min, max)));
            return s * Mathf.Clamp(ConversationLayout.QuickTimeScale, 0.5f, 4f);
        }
        static float QuickThink(string table, ContextualResponses.Ev e, string choice, float def)
        {
            float w = def;
            try { w = Web.Sum(table, e != null ? e.C : Social.Current, def, Web.NoBuiltIn, e, CurTone(), choice); } catch { }
            return w;
        }
        internal static float QuickLeadWindow(ConversationLayout lay, ContextualResponses.Ev e)
        {
            string k = e != null ? e.K.ToString() : null;
            return QuickReadWindow(lay, e != null ? e.C : Social.Current, e, k, QuickThink("QuickWindow", e, k, 3f), 1f);
        }
        internal static float QuickStepReadWindow(ConversationLayout lay, ContextualResponses.Ev e, string step)
        {
            string k = step ?? (e != null ? e.K.ToString() : null);
            return QuickReadWindow(lay, e != null ? e.C : Social.Current, e, k, QuickThink("QuickStepWindow", e, k, 2.5f), 4f);
        }
        internal static float QuickPriority(ContextualResponses.Ev e)
        {
            try { return Web.Sum("QuickPriority", e.C, 10f, Web.NoBuiltIn, e, -1, e.K.ToString()); } catch { return 10f; }
        }

        // Right after a Second chances menu was handed to the layout (ShowResponses: leads; OpenStep: a step).
        void QuickOffer(ConversationLayout lay, ContextualResponses.Ev e, bool step)
        {
            if (lay == null || e == null || !QuickOn() || !lay.HasResponseRows) return;
            float secs;
            if (step)
            {
                if (ReferenceEquals(quickEv, e) && !lay.QuickIsStep) quickLeadLeft = lay.QuickLeft;
                secs = QuickStepReadWindow(lay, e, quickStep);
            }
            else
            {
                float left = ReferenceEquals(quickEv, e) ? (lay.QuickIsStep ? quickLeadLeft : lay.QuickLeft) : -1f;
                secs = left > 0f ? Mathf.Max(left, QuickStepReadWindow(lay, e, null)) : QuickLeadWindow(lay, e);
                quickLeadLeft = -1f;
            }
            quickEv = e;
            lay.QuickRows = true;
            lay.StartQuickClock(secs, step, step ? quickStep : null);
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Timed reply: {0} {1} for {2}, {3:0.0} s.", step ? "step" : "offer", step ? (quickStep ?? "?") : "", e.K, secs));
            quickStep = null;
        }

        // From TickResponses, before a new moment shows. true = drop the new one.
        bool QuickDropNew(ConversationLayout lay, ContextualResponses.Ev e)
        {
            if (lay != null && lay.QuickParked) { bool r = false; lay.WithOffer(() => r = QuickDropNewCore(lay, e)); return r; }   // v0.99.47: the offer kept aside counts
            return QuickDropNewCore(lay, e);
        }

        bool QuickDropNewCore(ConversationLayout lay, ContextualResponses.Ev e)
        {
            ContextualResponses.Ev cur = ContextualResponses.Active;
            if (!QuickOn() || lay == null || !lay.QuickTimed || cur == null || cur.Closed || ReferenceEquals(cur, e)) return false;
            float pn = QuickPriority(e), pc = QuickPriority(cur);
            if (pn <= pc)
            {
                Debug.Log("[ConversationMode] Timed reply: " + e.K + " dropped (a " + cur.K + " offer is showing).");
                e.Closed = true;
                return true;
            }
            Debug.Log("[ConversationMode] Timed reply: " + e.K + " replaces the showing " + cur.K + " offer.");
            CloseResponses(cur, true, false);
            return false;
        }

        // The clock ran out (ConversationLayout.UpdateQuickPanel).
        internal void QuickLapse(ConversationLayout lay)
        {
            if (BanterShowing(lay)) { BanterClear("lapsed (silence = Skip)"); return; }   // v0.96.0: banter silence is always Skip
            if (DoubleDownShowing(lay)) { DoubleDownClear("lapsed (silence = nothing)"); return; }   // v0.99.22: an unused double down changes nothing
            if (TiShowing(lay)) { TouchInviteLapse(); return; }   // v0.99.27: an unanswered touch invitation lapses
            ContextualResponses.Ev e = ContextualResponses.Active;
            bool step = lay.QuickIsStep;
            string stepName = lay.QuickStepName ?? "Step";
            SocialContext c = e != null ? e.C : Social.Current;
            int tone = CurTone();
            string mood = ContextualResponses.MoodWord();
            string kind = e != null ? e.K.ToString() : "None";
            string line = null, face = null;
            try
            {
                if (step)
                {
                    face = "Quick:Lapse";
                    line = ContextualResponses.FindKeys(c, new List<string> {
                        "Quick:Lapse:" + stepName + ":" + mood, "Quick:Lapse:" + stepName, "Quick:Lapse:" + kind + ":" + mood, "Quick:Lapse:" + kind,
                        "Quick:Lapse:" + mood, "Quick:Lapse" }, "Never mind, then.");
                }
                else
                {
                    string sil = Web.FirstWord("QuickSilence", c, "Skip", e, tone, kind) ?? "Skip";
                    if (sil != "Skip")
                    {
                        face = "Quick:Silence:" + sil;
                        line = ContextualResponses.FindKeys(c, new List<string> {
                            "Quick:Silence:" + sil + ":" + kind + ":" + mood, "Quick:Silence:" + sil + ":" + kind, "Quick:Silence:" + sil + ":" + mood, "Quick:Silence:" + sil }, null);
                    }
                }
            }
            catch (Exception ex) { Debug.LogWarning("[ConversationMode] Timed reply lapse: " + ex.Message); }
            Debug.Log("[ConversationMode] Timed reply: " + (step ? "step " + stepName : "offer") + " lapsed (" + kind + ")" + (line != null ? ", the NPC reacts." : "."));
            quickEv = null; quickLeadLeft = -1f;
            lay.QuickMovedOn();   // = the player moved on (OnOtherChoice -> CloseResponses; a Dismiss walk-out goes ahead)
            if (e != null && !e.Closed) CloseResponses(e, true, false);
            if (face != null) { try { Face.Request(face, "Ang", 3f, "timed reply lapsed"); } catch { } }
            if (!string.IsNullOrEmpty(line) && CurrentLayout() != null)
                SayLines(SplitSpeech(e != null ? ContextualResponses.Fill(e, line, tone) : SvcFill(line, tone, -1, null)), null);
        }

        // ---------------- v0.96.0 DYNAMIC RESPONSES PHASE 2: MINIGAME BANTER ----------------
        // User go 2026-12-22 18:32, research/quick-replies-moments-ideas.md (FINAL SPEC). When a Moments minigame with
        // Def.Banter (the peek) says an Idle or Warn line, timed banter replies show in the right panel (the same timed offer
        // as Second chances, visible in Talk / View / Interact). Low priority: offered only when no other rows show; any
        // Second chances moment simply replaces them. Rows: [List:<Name>BanterReplies] (Choice = the line kind) worded by
        // [Row:Banter:<Name>:<LineKind>:<Reply>:<Tone>] (Player Writer 2; built-in fallbacks until then). The pick:
        // [Sum:<Name>BanterFit] (Choice = "<Reply>:<LineKind>", the moment's own numbers + Fast, OnWarn, Won) >= 1 Good, <= -0.5 Bad.
        //   Good: a prize while fewer than [Sum:<Name>BanterMax] were won this moment: [First:<Name>BanterPrize] (Choice =
        //         the reply) Patience | Time | Random -> [Sum:<Name>BanterPatience] onto the next roll or [Sum:<Name>BanterTime]
        //         seconds before the next tick. On a Warn line a Good reply takes the warning back. Opinion BanterGood.
        //   Bad:  [Sum:<Name>BanterBadPatience] off the next roll and the next tick [Sum:<Name>BanterBadTime] s sooner (no
        //         opinion loss: a negative opinion change ends the moment as an offence).
        // The NPC answers [<Name>:Banter:<Fit>:<LineKind>] / [<Name>:Banter:<Fit>] (NPC Writer 2), face Hap / Ang. Silence =
        // Skip. Adults only (Moments refuse children; checked again here). Setting Immersive > MinigameBanter. Memory only.
        internal static bool MinigameBanterOn = true;
        int banterVersion = -1;
        string banterName, banterKind;
        bool banterWarn;

        bool BanterShowing(ConversationLayout lay) { return lay != null && banterVersion >= 0 && banterVersion == lay.ResponseVersion && lay.QuickTimed; }

        internal void BanterClear(string why)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay != null) lay.WithOffer(() => { if (BanterShowing(lay)) { lay.ClearResponseRows(); Debug.Log("[ConversationMode] Timed reply: banter " + why + "."); } });   // v0.99.47
            banterVersion = -1;
        }

        static readonly string[] BanterNoRow = { "...", "...", "..." };
        static string[] BanterFallback(string reply)
        {
            switch (reply)
            {
                case "TeaseBack": return new[] { "You are one to talk.", "Look who's talking.", "Says you." };
                case "Compliment": return new[] { "You look wonderful.", "You look really good.", "Not bad at all." };
                case "Sheepish": return new[] { "Forgive me, I was miles away.", "Sorry, I got distracted.", "What? I'm looking." };
                case "Honest": return new[] { "Honestly, yes.", "Yes, it is.", "Yes." };
                case "Deflect": return new[] { "I would rather not say.", "Let's not talk about that.", "Never mind that." };
                case "Reassure": return new[] { "There is nothing to be shy about.", "You've nothing to hide.", "Relax." };
                case "Joke": return new[] { "I have seen worse in a mirror.", "I've seen worse.", "Could be worse." };
                case "Thank": return new[] { "Thank you, truly.", "Thanks.", "Worth every coin." };
                case "Plead": return new[] { "Just a little longer, please?", "Just a little longer?", "A little longer." };
                case "Apologize": return new[] { "Forgive me, I will stop.", "Sorry, I'll stop.", "Fine, fine." };
            }
            return BanterNoRow;
        }

        // From IdleTalk, right after a moment's Idle / Warn line was handed to the layout.
        internal void BanterOffer(SocialContext c, ConversationLayout lay)
        {
            if (!MinigameBanterOn || !QuickOn() || lay == null || c == null || c.Npc == null || !Moments.BanterOn || !Moments.Active(c)) return;
            string part = Moments.LastPart;
            if (part != "Idle" && part != "Warn") return;
            if (Web.IsChild(c)) return;   // child safety (code guard)
            if (BanterShowing(lay)) { lay.ClearResponseRows(); banterVersion = -1; }   // a new line's banter replaces the last one
            if (lay.HasResponseRows || (ContextualResponses.Active != null && !ContextualResponses.Active.Closed))
            {
                Debug.Log("[ConversationMode] Timed reply: banter not offered (other rows are showing).");
                return;
            }
            string name = Moments.Name, kind = Moments.LastKind ?? "Tease";
            List<string> replies = Web.ListOnly(name + "BanterReplies", c, null, CurTone(), kind);
            // v0.99.22 double down: the peek's warning also offers the bold compliment (as one more reply)
            ConversationLayout.ResponseRow dd = part == "Warn" && name == "Peek" ? DoubleDownBanterRow(c, "Peek:Warn") : null;
            if (replies.Count == 0 && dd == null) return;
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (string r in replies)
            {
                string reply = r;
                string[] fb = BanterFallback(reply);
                string[] labels = new string[3];
                for (int t = 0; t < 3; t++) labels[t] = RowSayWhole("Row:Banter:" + name + ":" + kind + ":" + reply, t, fb);
                rows.Add(new ConversationLayout.ResponseRow { Labels = labels, Act = () => BanterPick(c, name, kind, reply, labels) });
            }
            if (dd != null) rows.Add(dd);
            lay.SetResponseRows(rows, false, null, null);
            lay.QuickRows = true;
            float w = 3f;
            try { w = Web.Sum("QuickWindow", c, 3f, Web.NoBuiltIn, null, CurTone(), "Banter"); } catch { }
            float secs = QuickReadWindow(lay, c, null, "Banter", w, 1f);   // v0.97.9: + reading time
            lay.StartQuickClock(secs, false, null);
            banterVersion = lay.ResponseVersion; banterName = name; banterKind = kind; banterWarn = part == "Warn";
            Debug.Log("[ConversationMode] Timed reply: " + name + " banter on a" + (banterWarn ? " Warn" : "n Idle") + " line (" + kind + "), " + rows.Count + " replies.");
        }

        void BanterPick(SocialContext c, string name, string kind, string reply, string[] labels)
        {
            bool fast = QuickFastNow;
            bool onWarn = banterWarn;
            int tone = CurTone();
            ConversationLayout lay = CurrentLayout();
            banterVersion = -1;
            if (lay == null) return;
            lay.ClearResponseRows();
            lay.AddPlayerLine(labels[Mathf.Clamp(tone, 0, 2)]);
            if (c == null || !Moments.Active(c) || Moments.Name != name) return;   // the moment ended meanwhile: words only
            Dictionary<string, float> v = Moments.Vars();   // the moment's own numbers (Ticks, Warned, Paid, Ratio...) +
            v["Fast"] = fast ? 1f : 0f; v["OnWarn"] = onWarn ? 1f : 0f; v["Won"] = Moments.BanterGoodCount;
            float fit = 0f;
            try { fit = Web.Sum(name + "BanterFit", c, 0f, Web.NoBuiltIn, v, null, tone, reply + ":" + kind); } catch { }
            string f = fit >= 1f ? "Good" : fit <= -0.5f ? "Bad" : "Flat";
            string prize = null;
            if (f == "Good")
            {
                float max = 3f;
                try { max = Web.Sum(name + "BanterMax", c, 3f, Web.NoBuiltIn, v, null, tone); } catch { }
                if (Moments.BanterGoodCount < Mathf.RoundToInt(max))
                {
                    prize = "Random";
                    try { prize = Web.FirstWord(name + "BanterPrize", c, "Random", null, tone, reply, v) ?? "Random"; } catch { }
                    if (prize != "Patience" && prize != "Time") prize = SocialActs.Roll(c, "banterprize" + Moments.BanterGoodCount) < 0.5f ? "Patience" : "Time";
                    float amount = prize == "Time" ? 4f : 0.15f;
                    try { amount = Web.Sum(name + "Banter" + prize, c, amount, Web.NoBuiltIn, v, null, tone, reply); } catch { }
                    Moments.BanterGood(prize, amount, onWarn);
                }
                try { NpcDisposition.Change(c, "BanterGood", 1, "a good reply during " + name.ToLowerInvariant()); } catch { }
                try { Face.Request(name + ":Banter:Good", "Hap", 3f, "banter reply landed"); } catch { }
                TouchInviteQueue(c, "Banter:Good");   // v0.99.27
            }
            else if (f == "Bad")
            {
                float p = 0.15f, s = 3f;
                try { p = Web.Sum(name + "BanterBadPatience", c, 0.15f, Web.NoBuiltIn, v, null, tone, reply); } catch { }
                try { s = Web.Sum(name + "BanterBadTime", c, 3f, Web.NoBuiltIn, v, null, tone, reply); } catch { }
                Moments.BanterBad(p, s);
                try { Face.Request(name + ":Banter:Bad", "Ang", 3f, "banter reply fell flat"); } catch { }
            }
            Debug.Log("[ConversationMode] Timed reply: " + name + " banter " + reply + " on " + kind + " -> " + f + (prize != null ? " (prize " + prize + ")" : "") + ".");
            string fbLine = f == "Good" ? "Hm. Well said." : f == "Bad" ? "Careful, now." : null;
            string line = ContextualResponses.FindKeys(c, new List<string> { name + ":Banter:" + f + ":" + kind, name + ":Banter:" + f }, fbLine);
            if (!string.IsNullOrEmpty(line)) SayMomentLine(line);
        }

        // SocialActs.Try: the quick-wit bonus (0 unless the pick came in the first third of the window).
        internal static float QuickSpeedBonus(SocialContext c, string act, float odds, ContextualResponses.Ev e)
        {
            if (!QuickFastNow || !QuickOn()) return 0f;
            try
            {
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Fast", 1f }, { "Odds", odds } };
                return Mathf.Clamp(Web.Sum("QuickSpeed", c, 0f, Web.NoBuiltIn, v, e, CurTone(), act), 0f, 0.1f);
            }
            catch { return 0f; }
        }

        // ---------------- self-check ----------------
        internal static string QuickReplyTestRun()
        {
            var bad = new List<string>();
            try
            {
                foreach (string t in new[] { "QuickWindow", "QuickStepWindow", "QuickPriority", "QuickSpeed", "QuickReadPerWord", "QuickWindowMax" })
                    if (!Web.HasTable("Sum", t)) bad.Add("no Sum:" + t);
                if (!Web.HasTable("First", "QuickSilence")) bad.Add("no First:QuickSilence");
                // v0.96.0 minigame banter (peek)
                foreach (string bt in new[] { "PeekBanterFit", "PeekBanterPatience", "PeekBanterTime", "PeekBanterMax", "PeekBanterBadPatience", "PeekBanterBadTime" })
                    if (!Web.HasTable("Sum", bt)) bad.Add("no Sum:" + bt);
                if (!Web.HasTable("First", "PeekBanterPrize")) bad.Add("no First:PeekBanterPrize");
                foreach (string lk in new[] { "Tease", "Ask", "Shy", "Pleased", "Impatient" })
                    if (Web.ListOnly("PeekBanterReplies", new SocialContext { Npc = new SocialNpcRecord { Key = "cm-banter-selftest" } }, null, 1, lk).Count < 2) bad.Add("PeekBanterReplies " + lk);
                foreach (string rk in new[] { "TeaseBack", "Compliment", "Sheepish", "Honest", "Deflect", "Reassure", "Joke", "Thank", "Plead", "Apologize" })
                    if (ReferenceEquals(BanterFallback(rk), BanterNoRow)) bad.Add("no fallback " + rk);
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-quickreply-selftest" } };
                float w = Web.Sum("QuickWindow", c, 6f, Web.NoBuiltIn, null, null, 1, "Refused");
                float sw = Web.Sum("QuickStepWindow", c, 4f, Web.NoBuiltIn, null, null, 1, "Bribe");
                if (w < 1.5f || w > 6f) bad.Add("lead thinking time " + w);
                if (sw < 1.5f || sw > 5f) bad.Add("step thinking time " + sw);
                // v0.97.9 reading time: more words = longer, capped; steps at least 4 s
                float per = Web.Sum("QuickReadPerWord", c, 0.3f, Web.NoBuiltIn, null, null, 1, "Refused");
                float wmax = Web.Sum("QuickWindowMax", c, 14f, Web.NoBuiltIn, null, null, 1, "Refused");
                if (per < 0.15f || per > 0.5f) bad.Add("read per word " + per);
                if (wmax < 8f || wmax > 20f) bad.Add("window max " + wmax);
                if (ConversationLayout.WordCount("Look, putting my fists up was a mistake...") != 8) bad.Add("word count " + ConversationLayout.WordCount("Look, putting my fists up was a mistake..."));
                if (ConversationLayout.WordCount("If you don't shut your mouth...") != 6) bad.Add("word count don't");
                if (sw >= w) bad.Add("step window not shorter (" + sw + " vs " + w + ")");
                if ((Web.FirstWord("QuickSilence", c, "x", null, 1, "Refused") ?? "x") != "Skip") bad.Add("silence not Skip by default");
                var fast = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Fast", 1f }, { "Odds", 0.6f } };
                float b = Web.Sum("QuickSpeed", c, 0f, Web.NoBuiltIn, fast, null, 1, "Apology");
                if (b <= 0f || b > 0.06f) bad.Add("speed bonus " + b + " (want small, above 0)");
                fast["Odds"] = 0.1f;
                if (Web.Sum("QuickSpeed", c, 0f, Web.NoBuiltIn, fast, null, 1, "Apology") > 0.0001f) bad.Add("speed bonus rescues a bad fit");
                fast["Fast"] = 0f; fast["Odds"] = 0.6f;
                if (Web.Sum("QuickSpeed", c, 0f, Web.NoBuiltIn, fast, null, 1, "Apology") > 0.0001f) bad.Add("speed bonus without a fast pick");
                if (Web.Sum("QuickPriority", c, 10f, Web.NoBuiltIn, null, null, -1, "Refused") < 5f) bad.Add("Second chances priority low");
            }
            catch (Exception ex) { bad.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }

    // v0.95.5/0.95.6 (user 12-22 17:29/17:36: the timed replies "aren't fading out"; 17:40 "it follows the players font
    // for the game"): DFU's font shaders, both Daggerfall/PixelFont (classic) and Daggerfall/SDFFont (smooth, the default),
    // return float4(color.rgb, glyph alpha), so a TextLabel's TextColor alpha is ignored and text can't fade.
    // FadeLabel keeps the player's font: while its alpha is below 1 it draws itself at full strength into a screen-sized
    // render texture, then puts that picture on screen with the alpha (GUI.color). At full alpha it is a plain TextLabel.
    public class FadeLabel : DaggerfallWorkshop.Game.UserInterface.TextLabel
    {
        static RenderTexture fadeRT;
        static bool fadeFailedLogged;

        public override void Draw()
        {
            float a = TextColor.a;
            if (a >= 0.995f) { base.Draw(); return; }
            if (a <= 0.004f) return;   // fully faded: nothing to draw
            Event ev = Event.current;
            if (ev != null && ev.type != EventType.Repaint) return;   // text only paints on Repaint
            int sw = Screen.width, sh = Screen.height;
            if (sw <= 0 || sh <= 0) return;
            Rect r;
            try { r = Rectangle; } catch { base.Draw(); return; }
            RenderTexture prev = RenderTexture.active;
            Color keepText = TextColor, keepShadow = ShadowColor;
            try
            {
                if (fadeRT == null || fadeRT.width != sw || fadeRT.height != sh)
                {
                    if (fadeRT != null) { fadeRT.Release(); UnityEngine.Object.Destroy(fadeRT); }
                    fadeRT = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGB32);
                    fadeRT.hideFlags = HideFlags.HideAndDontSave;
                    fadeRT.Create();
                    Debug.Log("[ConversationMode] Fading text: " + sw + "x" + sh + " buffer ready.");
                }
                RenderTexture.active = fadeRT;
                GL.PushMatrix();
                GL.LoadPixelMatrix(0, sw, sh, 0);   // GUI coordinates, y down
                GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
                Color full = keepText; full.a = 1f;
                Color fullShadow = keepShadow; fullShadow.a = 1f;
                TextColor = full;
                ShadowColor = fullShadow;
                base.Draw();
                GL.PopMatrix();
                RenderTexture.active = prev;
                // the label plus its drop shadow (down/right), then the picture with the fade
                float pad = Mathf.Ceil(Mathf.Max(2f, 2f * LocalScale.x));
                Rect dr = new Rect(r.x - 1f, r.y - 1f, r.width + pad + 2f, r.height + pad + 2f);
                Rect uv = new Rect(dr.x / sw, 1f - (dr.y + dr.height) / sh, dr.width / sw, dr.height / sh);
                Color gc = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a);
                GUI.DrawTextureWithTexCoords(dr, fadeRT, uv, true);
                GUI.color = gc;
            }
            catch (Exception ex)
            {
                RenderTexture.active = prev;
                if (!fadeFailedLogged) { fadeFailedLogged = true; Debug.LogWarning("[ConversationMode] Fading text failed, drawing it unfaded: " + ex.Message); }
                TextColor = keepText; ShadowColor = keepShadow;
                base.Draw();
            }
            finally { TextColor = keepText; ShadowColor = keepShadow; }
        }
    }
}
