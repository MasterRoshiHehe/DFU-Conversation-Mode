// v0.99.27 NPC TOUCH INVITES (user go 2026-12-23 06:33 local via the planner; spec research/touch-invite-plan.md, the
// FINAL sections of 06:01 and 06:08 at the bottom). A fitting NPC invites the player to Touch them. The reply shows in the
// right panel (timed, like banter / double down; Talk, View and Interact alike).
//
// When: rolled at fitting moments (the trigger = Choice of every table): Greeting (the talk opens), Peek:Start (an agreed
// peek begins; own number Delighted), Peek:Idle (a peek idle line), Look:Lower (the view goes to the Lower outside a peek),
// Touch:Enjoy (a touch was enjoyed), DoubleDown:Win, Banter:Good (a good banter reply), Idle (an idle comment). Not once
// per talk: [Sum:TouchInviteChance] (whole web) and a gap between offers ([Sum:TouchInviteGap], grows with declines,
// shrinks with liking; prostitutes ask more often). Gate [Group:CanTouchInvite]; children never (code).
// Kind: [First:TouchInviteKind] Free | Price (Red Lantern / prostitutes: a plain price, %gold) | Offering (Dibellan
// sex workers: an offering to the House, which feeds the temple donation roll). Price = [Sum:TouchInvitePrice].
// Part: [First:TouchInvitePart] Breasts | Butt | Chest | Any (own numbers HasBreasts/HasButt/HasCrotch from the Lower tags).
// Rows: [List:TouchInviteRows] (Choice = the kind): Accept | Pay | Offer | Haggle | Tease | Decline, worded by
// [Row:TouchInvite:<Row>:<Kind>:<Tone>] > [Row:TouchInvite:<Row>:<Tone>] (whole spoken lines, %gold; Player Writer 2).
// Gold shown on paid offers (rule 26); raised fists on a paid offer = the money-choice threat (rule 27, FistsDeal "Touch").
//   Accept / Pay / Offer: the gold paid (an offering also rolls the vanilla temple reputation gain for Dibella), opinion
//     TouchInviteAccept, face TouchInvite:Accept, Lower moment TouchInvite:Accept, then the INVITE WINDOW: Interact opens
//     with the open hand; for [Sum:TouchInviteWindow] seconds or [Sum:TouchInviteTouches] touches (whichever ends first)
//     the touch tables get own numbers InviteOn = 1 and Invited = 1 when the part matches ([First:TouchInviteMatch],
//     Choice "<invited>:<touched>"). Cap, hold tolerance and cooldown still apply. The window ends with a line.
//   Haggle (paid, once per offer): [Sum:TouchInviteHaggle] roll (Mercantile) -> the price x [Sum:TouchInviteHaggleCut].
//   Tease: a quick-wit roll ([Sum:TouchInviteTease] through SocialActs.Try "TouchInviteTease") -> TouchInviteTeaseWin or
//     "Suit yourself". The offer ends.
//   Decline: declines today + 1 (the gap grows), opinion TouchInviteDecline. Paid kinds may follow up at once
//     ([First:TouchInviteFollowUp] Lower | Sweeten | Other | None, at most [Sum:TouchInviteRounds] follow-ups).
//   Silence: the offer lapses (paid kinds count it as a decline). Line [Interact:TouchInvite:Lapse...] if any.
// Busted moment (a stare bust in Second chances): "offer to touch" row ([Group:CanTouchBribe]); Price / Offering kinds
// take their price, others roll [Sum:TouchBribeChance]. A win forgives the bust (as a won Second chance) and opens the
// window; a loss is opinion TouchBribeFail and the other rows stay.
// NPC lines [Interact:TouchInvite:<Step>...] (NPC Writer 2), keys in mods/ConversationMode/keys/touch-invite-keys-0.99.27.md.
// Setting Immersive > TouchInvites (ON). Memory only: tiNext / tiDeclines (PerSave).
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        internal static bool TouchInviteOn = true;   // Immersive > TouchInvites

        // npc key -> realtime before which no new offer comes; npc key -> (day, declines that day). Memory only.
        internal static readonly Dictionary<string, float> tiNext = new Dictionary<string, float>();
        internal static readonly Dictionary<string, KeyValuePair<int, int>> tiDeclines = new Dictionary<string, KeyValuePair<int, int>>();

        class TiOffer
        {
            public SocialContext C;
            public string Trigger, Kind, Part, Step;
            public int Price, Round;
            public bool Haggled, Sweet;
            public ContextualResponses.Ev Ev;   // the Busted moment (bribe to touch), else null
        }
        class TiWindow
        {
            public SocialContext C;
            public string Part, Kind;
            public float Until;
            public int Left;
            public bool Ending;
        }

        TiOffer tiOffer;            // the offer showing (rows of tiVersion)
        int tiVersion = -1;
        TiWindow tiWin;             // the invite window running
        SocialContext tiPendC;      // an invite rolled, waiting for a free moment
        string tiPendTrigger;
        Dictionary<string, float> tiPendExtra;
        float tiPendAt, tiPendUntil;

        static float TiNow { get { return Time.realtimeSinceStartup; } }

        static string TiFamily(string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return "Idle";
            int i = trigger.IndexOf(':');
            return i > 0 ? trigger.Substring(0, i) : trigger;
        }

        static int TiDeclinesToday(SocialContext c)
        {
            KeyValuePair<int, int> kv;
            return c != null && c.Npc != null && c.Npc.Key != null && tiDeclines.TryGetValue(c.Npc.Key, out kv) && kv.Key == Social.Today() ? kv.Value : 0;
        }

        static void TiNoteDecline(SocialContext c)
        {
            if (c == null || c.Npc == null || c.Npc.Key == null) return;
            tiDeclines[c.Npc.Key] = new KeyValuePair<int, int>(Social.Today(), TiDeclinesToday(c) + 1);
        }

        internal static bool TouchInviteCan(SocialContext c, string trigger)
        {
            if (!TouchInviteOn || c == null || c.Npc == null || c.Main == null) return false;
            if (Web.IsChild(c) || NpcAge.Stage(c) == "Child") return false;   // child safety (code guard)
            if (c.Npc.WalkedOut || c.Silent || !TouchAllowed(c)) return false;
            return Web.Is("CanTouchInvite", c, false, null, trigger);
        }

        internal bool TouchInviteWindowOn(SocialContext c) { return tiWin != null && c != null && ReferenceEquals(tiWin.C, c) && !tiWin.Ending; }

        bool TiShowing(ConversationLayout lay) { return lay != null && tiVersion >= 0 && tiVersion == lay.ResponseVersion; }

        internal void TouchInviteClear(string why)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay != null) lay.WithOffer(() => { if (TiShowing(lay)) { lay.ClearResponseRows(); ConversationLayout.GoldHud = false; Debug.Log("[ConversationMode] Touch invite: offer " + why + "."); } });   // v0.99.47
            tiVersion = -1; tiOffer = null;
        }

        // The numbers every invite table gets.
        Dictionary<string, float> TiVars(SocialContext c, Dictionary<string, float> extra)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "DeclinesToday", TiDeclinesToday(c) }, { "InPeek", 0f }, { "Delighted", 0f }, { "LowerArt", 0f },
                { "HasBreasts", 0f }, { "HasButt", 0f }, { "HasCrotch", 0f }, { "Touches", c != null ? c.Touches : 0 },
                { "Round", 0f }, { "Price", 0f }, { "Offering", 0f }, { "Gold", PlayerGold() }, { "PartRoll", 0.5f },
            };
            try { v["PartRoll"] = SocialActs.Roll(c, "touchinvitepart"); } catch { }
            try { v["InPeek"] = Moments.Active(c) && Moments.Name == "Peek" ? 1f : 0f; } catch { }
            try
            {
                string mood = LowerMoodNow();
                v["LowerArt"] = LowerArtForThisNpc() ? 1f : 0f;
                foreach (string p in LowerLookParts(mood ?? "Neutral")) if (p == "Breasts" || p == "Butt" || p == "Crotch") v["Has" + p] = 1f;
            }
            catch { }
            if (extra != null) foreach (var kv in extra) v[kv.Key] = kv.Value;
            return v;
        }

        // ---------------- the roll (from each offer point) ----------------
        internal void TouchInviteQueue(SocialContext c, string trigger, Dictionary<string, float> extra = null)
        {
            try
            {
                if (!ReferenceEquals(c, Social.Current) || !TouchInviteCan(c, trigger) || !QuickOn()) return;
                if (TouchInviteWindowOn(c) || tiOffer != null) return;
                if (tiPendC != null && ReferenceEquals(tiPendC, c) && TiNow < tiPendUntil) return;   // one waiting at a time
                float next;
                if (c.Npc.Key != null && tiNext.TryGetValue(c.Npc.Key, out next) && TiNow < next)
                {
                    if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Touch invite ({0}): too soon after the last offer ({1:0} s left).", trigger, next - TiNow));
                    return;
                }
                var v = TiVars(c, extra);
                string kind = Web.FirstWord("TouchInviteKind", c, "Free", null, -1, trigger, v) ?? "Free";
                v["Price"] = kind == "Price" ? 1f : 0f; v["Offering"] = kind == "Offering" ? 1f : 0f;
                float ch = Web.Sum("TouchInviteChance", c, 0f, Web.NoBuiltIn, v, null, CurTone(), trigger);
                float roll = SocialActs.Roll(c, "touchinvite:" + trigger);
                if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Touch invite ({0}, {1}): chance {2:0.000}, roll {3:0.000}.", trigger, kind, ch, roll));
                if (roll >= ch) return;
                tiPendC = c; tiPendTrigger = trigger; tiPendExtra = extra;
                float delay = 1.2f, wait = 10f;
                try { delay = Web.Sum("TouchInviteDelay", c, 1.2f, Web.NoBuiltIn, v, null, -1, trigger); } catch { }
                try { wait = Web.Sum("TouchInviteWait", c, 10f, Web.NoBuiltIn, v, null, -1, trigger); } catch { }
                tiPendAt = TiNow + Mathf.Max(0f, delay); tiPendUntil = tiPendAt + Mathf.Max(1f, wait);
                Debug.Log("[ConversationMode] Touch invite: rolled after " + trigger + " (" + kind + "), waiting for a free moment.");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Touch invite roll: " + e.Message); }
        }

        bool TiFree(ConversationLayout lay)
        {
            if (lay == null || lay.IsTalking || lay.HistoryOpen || SpeechQueueBusy || SpeechQueuePending || EyesUpBusy || BustSequenceActive || WalkOutPending) return false;
            if (BanterShowing(lay)) return true;   // banter is the lowest priority
            return !lay.HasResponseRows && (ContextualResponses.Active == null || ContextualResponses.Active.Closed);
        }

        // Every frame with a talk open (TickCore, after TickIdle).
        void TouchInviteTick()
        {
            SocialContext c = Social.Current;
            ConversationLayout lay = CurrentLayout();
            if (tiWin != null && (c == null || !ReferenceEquals(tiWin.C, c))) { tiWin = null; DpMood.SetAnimationPaused(false); }
            if (tiOffer != null && (c == null || !ReferenceEquals(tiOffer.C, c))) { tiOffer = null; tiVersion = -1; }
            if (tiPendC != null && (c == null || !ReferenceEquals(tiPendC, c) || TiNow > tiPendUntil))
            {
                if (ReferenceEquals(tiPendC, c)) Debug.Log("[ConversationMode] Touch invite: no free moment came; dropped.");
                tiPendC = null;
            }
            if (c == null || lay == null) return;
            // the window: time up, or the touches used once the hand is back and the last reaction was said
            if (tiWin != null && !tiWin.Ending)
            {
                bool timeUp = TiNow >= tiWin.Until, used = tiWin.Left <= 0;
                if ((timeUp && gState == GIdle) || (used && gState == GIdle && !lay.IsTalking && !SpeechQueueBusy && !SpeechQueuePending))
                    TouchInviteEnd(c, timeUp ? "Time" : "Used");
            }
            if (tiPendC != null && TiNow >= tiPendAt && TiFree(lay) && gState == GIdle)
            {
                SocialContext pc = tiPendC; string trig = tiPendTrigger; var ex = tiPendExtra;
                tiPendC = null;
                if (TouchInviteCan(pc, trig) && !TouchInviteWindowOn(pc)) TouchInviteOffer(pc, trig, ex, null, null);
            }
        }

        // ---------------- the offer ----------------
        static readonly Dictionary<string, string> TiNpcFb = new Dictionary<string, string>
        {
            { "Offer:Free", "Go on... you can touch, if you like." },
            { "Offer:Price", "For %gold, you can touch. Interested?" },
            { "Offer:Offering", "An offering of %gold to the House, and you may touch. Dibella loves a generous heart." },
            { "FollowUp:Lower", "Alright, for you... %gold. Last offer." },
            { "FollowUp:Sweeten", "Same price, and I'll give you longer. How's that?" },
            { "FollowUp:Other", "Something else, then? Anywhere you like, same price." },
            { "Haggle:Win", "Haggling, are we? Fine. %gold." },
            { "Haggle:Fail", "It's %gold. Take it or leave it." },
            { "Accepted", "Mm. Go on, then." },
            { "Declined", "Suit yourself." },
            { "Tease:Win", "Ha! Cheeky. I like that." },
            { "Tease:Fail", "Suit yourself." },
            { "End", "That's enough for now." },
            { "NoGold", "Come back when your purse is heavier." },
            { "Bribe:Win", "Hm. Well... since you're offering. Go on, then." },
            { "Bribe:Fail", "You think you can buy your way out of this? How dare you." },
        };

        string TiLine(SocialContext c, string step, TiOffer o, string fbKey = null)
        {
            string mood = SvcMood();
            string kind = o != null ? o.Kind : "Free", part = o != null ? o.Part : "Any", fam = o != null ? TiFamily(o.Trigger) : "Idle";
            string b = "Interact:TouchInvite:" + step;
            var keys = new List<string> {
                b + ":" + fam + ":" + kind + ":" + part + ":" + mood, b + ":" + fam + ":" + kind + ":" + part, b + ":" + fam + ":" + kind,
                b + ":" + kind + ":" + part + ":" + mood, b + ":" + kind + ":" + part, b + ":" + kind + ":" + mood, b + ":" + kind,
                b + ":" + mood, b };
            // v0.99.33 (NPC Writer 2's batch has [End:<Kind>], [End:Race:Khajiit]...): a two-part step ("End:Time", "Tease:Win")
            // also tries its first part's keys last, so a section for the step family as a whole is reached
            int ci = step.IndexOf(':');
            if (ci > 0)
            {
                string h = "Interact:TouchInvite:" + step.Substring(0, ci);
                keys.AddRange(new[] { h + ":" + kind + ":" + part + ":" + mood, h + ":" + kind + ":" + part, h + ":" + kind + ":" + mood, h + ":" + kind, h + ":" + mood, h });
            }
            string fb;
            if (!TiNpcFb.TryGetValue(fbKey ?? step, out fb) && !TiNpcFb.TryGetValue(step + ":" + kind, out fb)) fb = null;
            string line = ContextualResponses.FindKeys(c, keys, fb);
            return string.IsNullOrEmpty(line) ? null : SvcFill(line, CurTone(), o != null ? o.Price : -1, null);
        }

        static readonly Dictionary<string, string[]> TiRowFb = new Dictionary<string, string[]>
        {
            { "Accept", new[] { "I would like that very much.", "I'd like that.", "Don't mind if I do." } },
            { "Pay", new[] { "Very well, %gold it is.", "Deal. Here's %gold.", "Here's %gold." } },
            { "Offer", new[] { "Gladly. Please accept %gold for the House.", "Here's %gold for the House.", "%gold for the House. Here." } },
            { "Haggle", new[] { "Surely that is a little steep?", "Bit steep, isn't it?", "Too much." } },
            { "Tease", new[] { "Only if you ask me nicely.", "Maybe, if you ask nicely.", "Make me." } },
            { "Decline", new[] { "Thank you, but no.", "Maybe another time.", "No thanks." } },
            { "Bribe:Free", new[] { "Perhaps %gold would ease the offence, and buy me a touch?", "How about %gold, and we call it even with a touch?", "%gold says you let me touch instead." } },
            { "Bribe:Price", new[] { "Then let me pay your price, %gold, for a touch instead.", "How about I pay %gold for a touch instead?", "%gold for a touch. Call it even." } },
            { "Bribe:Offering", new[] { "Allow me to make an offering of %gold to the House, for a touch.", "How about %gold for the House, and a touch?", "%gold for the House. And a touch." } },
        };

        // keys: [Row:TouchInvite:<Row>:<Kind>:<Part>] > [<Row>:<Part>] > [<Row>:<Kind>] > [<Row>] (+ the tone; v0.99.29 the part, Player
        // Writer 2: a row must fit the invited part). Bribe rows carry the kind in the row name already.
        string[] TiRowLabels(string row, string kind, int price, string part)
        {
            string[] fb;
            if (!TiRowFb.TryGetValue(row, out fb)) fb = TiRowFb["Decline"];
            var r = new string[3];
            for (int t = 0; t < 3; t++)
            {
                string s = null;
                string b = "Row:TouchInvite:" + row;
                string[] keys = row.StartsWith("Bribe:", StringComparison.Ordinal)
                    ? new[] { b + ":" + part, b }
                    : new[] { b + ":" + kind + ":" + part, b + ":" + part, b + ":" + kind, b };
                foreach (string key in keys)
                {
                    string w = null;
                    try { w = SvcSayWhole(key, t, new string[] { null, null, null }); } catch { }
                    if (ContextualResponses.WholeValid(w)) { s = w; break; }
                }
                r[t] = SvcFill(s ?? fb[t], t, price, null);
            }
            return r;
        }

        // step: null = a first offer, else a follow-up / haggle line ("FollowUp:Lower", "Haggle:Win" ...).
        void TouchInviteOffer(SocialContext c, string trigger, Dictionary<string, float> extra, TiOffer prev, string step)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || !ReferenceEquals(c, Social.Current) || Web.IsChild(c)) return;
            if (BanterShowing(lay)) { lay.ClearResponseRows(); banterVersion = -1; }
            var v = TiVars(c, extra);
            TiOffer o = prev;
            if (o == null)
            {
                o = new TiOffer { C = c, Trigger = trigger };
                o.Kind = Web.FirstWord("TouchInviteKind", c, "Free", null, -1, trigger, v) ?? "Free";
                if (o.Kind != "Free" && o.Kind != "Price" && o.Kind != "Offering") o.Kind = "Free";
                v["Price"] = o.Kind == "Price" ? 1f : 0f; v["Offering"] = o.Kind == "Offering" ? 1f : 0f;
                o.Part = Web.FirstWord("TouchInvitePart", c, "Any", null, -1, trigger, v) ?? "Any";
                if (o.Kind != "Free") o.Price = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("TouchInvitePrice", c, 0f, Web.NoBuiltIn, v, null, -1, o.Kind)));
            }
            o.Step = step;
            tiOffer = o;
            // the gap before the next offer starts now
            try
            {
                v["Round"] = o.Round;
                float gap = Web.Sum("TouchInviteGap", c, 90f, Web.NoBuiltIn, v, null, -1, o.Kind);
                if (c.Npc.Key != null) tiNext[c.Npc.Key] = TiNow + Mathf.Max(5f, gap);
            }
            catch { }
            string line = TiLine(c, step ?? "Offer", o);
            if (!string.IsNullOrEmpty(line)) lay.AddNpcLineKeepMenu(line);
            try { Face.Request("TouchInvite:Offer", "Hap", 0f, "invites a touch", v); } catch { }
            List<string> rowNames = Web.ListOnly("TouchInviteRows", c, null, CurTone(), o.Kind);
            if (rowNames.Count == 0) rowNames = o.Kind == "Free" ? new List<string> { "Accept", "Tease", "Decline" } : new List<string> { o.Kind == "Price" ? "Pay" : "Offer", "Haggle", "Decline" };
            int gold = PlayerGold();
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (string rn in rowNames)
            {
                string r = rn;
                if ((r == "Pay" || r == "Offer") && (o.Kind == "Free" || gold < o.Price)) continue;
                if (r == "Accept" && o.Kind != "Free") continue;
                if (r == "Haggle" && (o.Kind == "Free" || o.Haggled)) continue;
                string[] labels = TiRowLabels(r, o.Kind, o.Price, o.Part);
                rows.Add(new ConversationLayout.ResponseRow { Labels = labels, Act = () => TouchInvitePick(o, r, labels) });
            }
            if (rows.Count == 0) return;
            lay.SetResponseRows(rows, false, null, null);
            lay.QuickRows = true;
            float w = 4f;
            try { w = Web.Sum("QuickWindow", c, 4f, Web.NoBuiltIn, null, CurTone(), "TouchInvite"); } catch { }
            lay.StartQuickClock(QuickReadWindow(lay, c, null, "TouchInvite", w, 2f), false, null);
            tiVersion = lay.ResponseVersion;
            if (o.Kind != "Free")
            {
                ConversationLayout.GoldHud = true;   // rule 26: gold shown on every transaction
                TiOffer oo = o;
                MarkFistsDeal("Touch", rows, o.Price, () => TouchInviteAccept(oo, true), p => { oo.Price = p; TouchInviteOffer(oo.C, oo.Trigger, null, oo, "Fists:Discount"); });   // rule 27
            }
            Debug.Log("[ConversationMode] Touch invite: offered after " + trigger + " (" + o.Kind + (o.Price > 0 ? " " + o.Price + " gold" : "") + ", part " + o.Part + (step != null ? ", " + step : "") + ", " + rows.Count + " rows).");
        }

        // ---------------- the picks ----------------
        void TouchInvitePick(TiOffer o, string row, string[] labels)
        {
            ConversationLayout lay = CurrentLayout();
            tiVersion = -1;
            if (lay == null || o == null || o.C == null || o.C.Npc == null || Web.IsChild(o.C)) { tiOffer = null; return; }
            SocialContext c = o.C;
            int tone = CurTone();
            lay.ClearResponseRows();
            ConversationLayout.GoldHud = false;
            lay.AddPlayerLine(labels[Mathf.Clamp(tone, 0, 2)]);
            Debug.Log("[ConversationMode] Touch invite: picked " + row + ".");
            switch (row)
            {
                case "Accept": case "Pay": case "Offer": TouchInviteAccept(o, false); return;
                case "Haggle": TouchInviteHaggle(o); return;
                case "Tease": TouchInviteTease(o); return;
                default: TouchInviteDeclined(o, false); return;
            }
        }

        // free = the price waived (raised fists made them yield)
        void TouchInviteAccept(TiOffer o, bool free)
        {
            SocialContext c = o.C;
            tiOffer = null; tiVersion = -1;
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c == null || !ReferenceEquals(c, Social.Current) || Web.IsChild(c)) return;
            int price = free ? 0 : o.Price;
            if (price > 0)
            {
                if (PlayerGold() < price) { SayMomentLine(TiLine(c, "NoGold", o)); return; }
                try { GameManager.Instance.PlayerEntity.DeductGoldAmount(price); SocialActs.Coin(); } catch { }
                if (o.Kind == "Offering") TiOfferingRep(price);
            }
            var v = TiVars(c, null);
            v["Price"] = price; v["Paid"] = price > 0 ? 1f : 0f;
            NpcDisposition.Change(c, "TouchInviteAccept", 1, "accepted their invitation to touch" + (price > 0 ? " (" + price + " gold)" : ""), v);
            try { Face.Request("TouchInvite:Accept", "Hap", 0f, "invite accepted", v); } catch { }
            try { LowerPose.Moment(c, "TouchInvite:Accept", v); } catch { }
            float secs = 20f, touches = 4f;
            try { secs = Web.Sum("TouchInviteWindow", c, 20f, Web.NoBuiltIn, v, null, -1, o.Kind); } catch { }
            try { touches = Web.Sum("TouchInviteTouches", c, 4f, Web.NoBuiltIn, v, null, -1, o.Kind); } catch { }
            if (o.Sweet)
            {
                float mul = 1.5f;
                try { mul = Web.Sum("TouchInviteSweeten", c, 1.5f, Web.NoBuiltIn, v, null, -1, o.Kind); } catch { }
                secs *= Mathf.Max(1f, mul); touches *= Mathf.Max(1f, mul);
            }
            tiWin = new TiWindow { C = c, Part = o.Part, Kind = o.Kind, Until = TiNow + Mathf.Max(3f, secs), Left = Mathf.Max(1, Mathf.RoundToInt(touches)) };
            Debug.Log(string.Format("[ConversationMode] Touch invite: accepted ({0}{1}), window {2:0} s or {3} touches, part {4}.", o.Kind, price > 0 ? ", " + price + " gold" : free ? ", free" : "", secs, tiWin.Left, o.Part));
            SayMomentLine(TiLine(c, "Accepted", o));
            // straight into Interact with the open hand (user 06:01)
            try { if (ConversationLayout.ModeStripOn) { if (ConversationLayout.InteractMode) { if (ConversationLayout.HandFist) lay.SetHand(false); } else lay.SetMode(2); } }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Touch invite: Interact switch: " + e.Message); }
            // v0.99.29 (user 12-23 07:11 local: "when ... I am allowed to [touch], make sure I am put in the lower mode when the
            // hand is equipped"): the view pans to the Lower portrait (the peek's pan, no stare check); nothing when there is
            // no Lower art or it is already shown.
            try
            {
                bool wasLower = c.Lower;
                bool ok = PeekPan(true);
                // v0.99.34 (user 12-23 08:36 local): an NPC without Lower art keeps the Upper view with the open hand out.
                Debug.Log(ok ? "[ConversationMode] Touch invite: view to the Lower portrait (" + (wasLower ? "already shown" : "pan") + ")." : "[ConversationMode] Touch invite: no Lower art, the open hand stays on the Upper portrait.");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Touch invite: Lower pan: " + e.Message); }
        }

        // An offering to the House of Dibella: the vanilla donation's only effect, a (2 x amount / |rep|) + 1 percent
        // chance of +1 reputation with the goddess (temple-donation.md; vanilla-faithful, no blessing).
        static void TiOfferingRep(int amount)
        {
            try
            {
                int fid = (int)DaggerfallWorkshop.Game.Guilds.Temple.Divines.Dibella;
                var fd = GameManager.Instance.PlayerEntity.FactionData;
                int rep = Mathf.Abs(fd.GetReputation(fid));
                int pct = Mathf.Clamp(2 * amount / Mathf.Max(1, rep) + 1, 1, 100);
                bool gain = UnityEngine.Random.Range(0, 100) < pct;
                if (gain) fd.ChangeReputation(fid, 1, true);
                Debug.Log("[ConversationMode] Touch invite: offering of " + amount + " gold to the House of Dibella" + (gain ? ", Dibella's favour +1." : "."));
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Touch invite offering: " + e.Message); }
        }

        void TouchInviteHaggle(TiOffer o)
        {
            SocialContext c = o.C;
            o.Haggled = true;
            var v = TiVars(c, null);
            v["Price"] = o.Price;
            float ch = 0.3f;
            try { ch = Web.Sum("TouchInviteHaggle", c, 0.3f, Web.NoBuiltIn, v, null, CurTone(), o.Kind); } catch { }
            float roll = SocialActs.Roll(c, "touchinvitehaggle" + o.Round);
            try { SocialActs.Player.TallySkill(DaggerfallConnect.DFCareer.Skills.Mercantile, 1); } catch { }
            bool won = roll < ch;
            if (won)
            {
                float cut = 0.7f;
                try { cut = Web.Sum("TouchInviteHaggleCut", c, 0.7f, Web.NoBuiltIn, v, null, -1, o.Kind); } catch { }
                o.Price = Mathf.Max(1, Mathf.RoundToInt(o.Price * Mathf.Clamp(cut, 0.1f, 1f)));
            }
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Touch invite: haggle chance {0:0.00}, roll {1:0.00} -> {2}, price {3}.", ch, roll, won ? "won" : "lost", o.Price));
            else Debug.Log("[ConversationMode] Touch invite: haggle " + (won ? "won" : "lost") + ", price " + o.Price + ".");
            TouchInviteOffer(c, o.Trigger, null, o, won ? "Haggle:Win" : "Haggle:Fail");
        }

        void TouchInviteTease(TiOffer o)
        {
            SocialContext c = o.C;
            tiOffer = null;
            var v = TiVars(c, null);
            float ch = 0.3f, odds;
            try { ch = Web.Sum("TouchInviteTease", c, 0.3f, Web.NoBuiltIn, v, null, CurTone(), o.Kind); } catch { }
            float roll = SocialActs.Roll(c, "touchinvitetease");
            bool won = SocialActs.Try(c, "TouchInviteTease", o.Kind, ch, roll, null, out odds);
            Debug.Log(string.Format("[ConversationMode] Touch invite: teased back -> {0}.", won ? "Win" : "Fail"));
            if (won)
            {
                NpcDisposition.Change(c, "TouchInviteTeaseWin", 1, "teased back at their invitation", v);
                try { Face.Request("TouchInvite:Tease:Win", "Hap", 0f, "tease landed", v); } catch { }
            }
            SayMomentLine(TiLine(c, won ? "Tease:Win" : "Tease:Fail", o));
        }

        // lapsed = the timed reply ran out (silence)
        void TouchInviteDeclined(TiOffer o, bool lapsed)
        {
            SocialContext c = o.C;
            tiOffer = null; tiVersion = -1;
            if (c == null || c.Npc == null) return;
            if (!lapsed || o.Kind != "Free") TiNoteDecline(c);
            var v = TiVars(c, null);
            v["Lapsed"] = lapsed ? 1f : 0f; v["Round"] = o.Round;
            if (!lapsed) NpcDisposition.Change(c, "TouchInviteDecline", 1, "turned down their invitation to touch", v);
            // a paid offer may come back at once (user 06:08: web-tagged follow-ups)
            if (o.Kind != "Free" && o.Ev == null)
            {
                float rounds = 2f;
                try { rounds = Web.Sum("TouchInviteRounds", c, 2f, Web.NoBuiltIn, v, null, -1, o.Kind); } catch { }
                v["Roll"] = SocialActs.Roll(c, "touchinvitefollow" + o.Round);
                string f = o.Round < Mathf.RoundToInt(rounds) ? (Web.FirstWord("TouchInviteFollowUp", c, "None", null, -1, o.Kind, v) ?? "None") : "None";
                if (f == "Lower" || f == "Sweeten" || f == "Other")
                {
                    o.Round++;
                    o.Haggled = false;
                    if (f == "Lower")
                    {
                        float cut = 0.75f;
                        try { cut = Web.Sum("TouchInviteDiscount", c, 0.75f, Web.NoBuiltIn, v, null, -1, o.Kind); } catch { }
                        o.Price = Mathf.Max(1, Mathf.RoundToInt(o.Price * Mathf.Clamp(cut, 0.1f, 1f)));
                    }
                    else if (f == "Sweeten") o.Sweet = true;
                    else o.Part = "Any";
                    Debug.Log("[ConversationMode] Touch invite: declined; follow-up " + f + " (" + o.Price + " gold).");
                    TouchInviteOffer(c, o.Trigger, null, o, "FollowUp:" + f);
                    return;
                }
            }
            string line = TiLine(c, lapsed ? "Lapse" : "Declined", o, lapsed ? "-" : null);
            if (!string.IsNullOrEmpty(line)) SayMomentLine(line);
        }

        // The window is over (time up or the touches used).
        void TouchInviteEnd(SocialContext c, string why)
        {
            TiWindow w = tiWin;
            tiWin = null;
            if (w == null) return;
            Debug.Log("[ConversationMode] Touch invite: window over (" + why + ").");
            var o = new TiOffer { C = c, Trigger = "End", Kind = w.Kind, Part = w.Part };
            string line = TiLine(c, "End:" + why, o, "End");
            if (!string.IsNullOrEmpty(line)) SayMomentLine(line);
        }

        // The timed reply ran out (QuickLapse).
        void TouchInviteLapse()
        {
            TiOffer o = tiOffer;
            TouchInviteClear("lapsed");
            if (o != null) TouchInviteDeclined(o, true);
        }

        // ---------------- in the touch (TouchBegin): the window's numbers ----------------
        internal void TouchInviteVars(SocialContext c, string part, Dictionary<string, float> v)
        {
            v["InviteOn"] = 0f; v["Invited"] = 0f;
            if (!TouchInviteWindowOn(c)) return;
            v["InviteOn"] = 1f;
            string m = Web.FirstWord("TouchInviteMatch", c, "No", null, -1, tiWin.Part + ":" + part) ?? "No";
            v["Invited"] = m == "Yes" ? 1f : 0f;
            tiWin.Left--;
            Debug.Log(string.Format("[ConversationMode] Touch invite: touch on {0} during the window ({1}invited part), {2} left.", part, m == "Yes" ? "" : "not the ", Mathf.Max(0, tiWin.Left)));   // v0.99.29: always logged
        }

        // ---------------- the Busted moment: offer to touch ----------------
        internal ConversationLayout.ResponseRow TouchBribeRow(ContextualResponses.Ev e)
        {
            if (e == null || e.C == null || !e.Peek || e.K != ContextualResponses.Kind.Bust || e.Used.Contains("TouchBribe")) return null;
            SocialContext c = e.C;
            if (!TouchInviteOn || Web.IsChild(c) || NpcAge.Stage(c) == "Child" || c.Npc == null || c.Npc.WalkedOut || !TouchAllowed(c)) return null;
            if (!Web.Is("CanTouchBribe", c, false, e, "Busted")) return null;
            var v = TiVars(c, null);
            string kind = Web.FirstWord("TouchInviteKind", c, "Free", e, -1, "Busted", v) ?? "Free";
            if (kind != "Price" && kind != "Offering") kind = "Free";
            v["Price"] = kind == "Price" ? 1f : 0f; v["Offering"] = kind == "Offering" ? 1f : 0f;
            int price = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("TouchInvitePrice", c, 0f, Web.NoBuiltIn, v, e, -1, "Bribe:" + kind)));
            if (PlayerGold() < price) return null;
            var o = new TiOffer { C = c, Trigger = "Busted", Kind = kind, Price = price, Ev = e };
            o.Part = Web.FirstWord("TouchInvitePart", c, "Any", e, -1, "Busted", v) ?? "Any";
            string[] labels = TiRowLabels("Bribe:" + kind, kind, price, o.Part);
            return new ConversationLayout.ResponseRow { Labels = labels, Act = () => TouchBribePick(o, labels) };
        }

        void TouchBribePick(TiOffer o, string[] labels)
        {
            ContextualResponses.Ev e = o.Ev;
            SocialContext c = o.C;
            if (e == null || c == null || c.Npc == null || Web.IsChild(c)) return;
            e.Used.Add("TouchBribe");
            int tone = CurTone();
            string said = labels[Mathf.Clamp(tone, 0, 2)];
            var v = TiVars(c, null);
            v["Price"] = o.Price; v["Severity"] = e.Severity;
            float ch = 0f;
            try { ch = Web.Sum("TouchBribeChance", c, 0f, Web.NoBuiltIn, v, e, tone, o.Kind); } catch { }
            float roll = SocialActs.Roll(c, "touchbribe");
            bool won = roll < ch && PlayerGold() >= o.Price;
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] Touch invite: offer to touch on a bust ({0}, {1} gold): chance {2:0.00}, roll {3:0.00} -> {4}.", o.Kind, o.Price, ch, roll, won ? "Win" : "Fail"));
            else Debug.Log("[ConversationMode] Touch invite: offer to touch on a bust (" + o.Kind + ") -> " + (won ? "Win" : "Fail") + ".");
            if (!won)
            {
                e.Tried.Add("TouchBribe");
                NpcDisposition.Change(c, "TouchBribeFail", 1, "offered gold to touch after being caught", v);
                try { Face.Request("TouchBribe:Fail", "Ang", 0f, "touch bribe refused", v); } catch { }
                Speak(said, TiLine(c, "Bribe:Fail", o), () => AfterTry(e, false));
                return;
            }
            try { GameManager.Instance.PlayerEntity.DeductGoldAmount(o.Price); SocialActs.Coin(); } catch { }
            if (o.Kind == "Offering") TiOfferingRep(o.Price);
            ContextualResponses.Win(e, "TouchBribe", false);   // the bust forgiven (and any demand dropped)
            NpcDisposition.Change(c, "TouchBribeWin", 1, "paid to touch instead of apologizing (" + o.Price + " gold)", v);
            string line = TiLine(c, "Bribe:Win", o);
            TiOffer oo = new TiOffer { C = c, Trigger = "Busted", Kind = o.Kind, Part = o.Part, Price = 0 };
            Speak(said, line, () => { AfterTry(e, true); TouchInviteAccept(oo, true); });
        }

        // v0.99.27 Role Prisoner: where the prisoner is held (the first Web [Group:Held<Place>] that holds), null = none.
        static readonly string[] PrisonerPlaces = { "Castle", "Prison", "Stronghold", "Lair", "Crypt", "Cave", "Ruin", "Lantern", "Town", "Outside" };   // v0.99.29 Lantern
        internal static string PrisonerPlace()
        {
            try
            {
                SocialContext c = Social.Current ?? new SocialContext { Npc = new SocialNpcRecord { Key = "cm-place" } };
                foreach (string p in PrisonerPlaces) if (Web.Is("Held" + p, c, false, null, null)) return p;
            }
            catch { }
            return null;
        }

        // ---------------- self-check "TouchInvite" ----------------
        internal static string TouchInviteTestRun()
        {
            var bad = new List<string>();
            foreach (string t in new[] { "TouchInviteChance", "TouchInviteGap", "TouchInvitePrice", "TouchInviteWindow", "TouchInviteTouches", "TouchInviteHaggle",
                "TouchInviteHaggleCut", "TouchInviteTease", "TouchInviteRounds", "TouchInviteDiscount", "TouchInviteSweeten", "TouchInviteDelay", "TouchInviteWait", "TouchBribeChance" })
                if (!Web.HasTable("Sum", t)) bad.Add("no Sum:" + t);
            foreach (string t in new[] { "TouchInviteKind", "TouchInvitePart", "TouchInviteMatch", "TouchInviteFollowUp" })
                if (!Web.HasTable("First", t)) bad.Add("no First:" + t);
            if (!Web.HasGroup("CanTouchInvite")) bad.Add("no Group:CanTouchInvite");
            if (!Web.HasGroup("CanTouchBribe")) bad.Add("no Group:CanTouchBribe");
            foreach (string p in PrisonerPlaces) if (!Web.HasGroup("Held" + p)) bad.Add("no Group:Held" + p);   // v0.99.29
            try   // v0.99.29 Activity: children never keep a lewd act or a partner; adults keep all
            {
                var kid = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-activity-kid" } };
                kid.FactionChain.Add(514);
                Social.SetActivity(kid, new List<string> { "Dancing", "Intercourse", "PleasureOral" }, "Male");
                if (kid.Activities == null || kid.Activities.Count != 1 || kid.Activities[0] != "Dancing" || kid.SecondPerson != null) bad.Add("activity child guard");
                var adult = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-activity-adult" } };
                Social.SetActivity(adult, new List<string> { "Dancing", "Intercourse" }, "Female");
                if (adult.Activities == null || adult.Activities.Count != 2 || adult.SecondPerson != "Female") bad.Add("activity adult");
            }
            catch (Exception e) { bad.Add("activity: " + e.Message); }
            if (TiFamily("Peek:Idle") != "Peek" || TiFamily("Greeting") != "Greeting") bad.Add("family");
            try
            {
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-touchinvite-selftest" } };
                foreach (string k in new[] { "Free", "Price", "Offering" })
                    if (Web.ListOnly("TouchInviteRows", c, null, 1, k).Count < 2) bad.Add("rows " + k);
                // the part match: Any matches all; Breasts <-> Chest; Butt only Butt
                foreach (var m in new[] { new[] { "Any:Crotch", "Yes" }, new[] { "Breasts:Chest", "Yes" }, new[] { "Chest:Breasts", "Yes" }, new[] { "Butt:Butt", "Yes" }, new[] { "Butt:Breasts", "No" }, new[] { "Breasts:Butt", "No" } })
                    if ((Web.FirstWord("TouchInviteMatch", c, "No", null, -1, m[0]) ?? "No") != m[1]) bad.Add("match " + m[0]);
                // the window: the invited part is welcome; another part is never welcome
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Score", -50 }, { "InviteOn", 1 }, { "Invited", 1 }, { "Over", 0 } };
                if (Web.FirstWord("TouchConsent", c, "?", null, -1, "Breasts", v) != "Welcome") bad.Add("invited part not Welcome");
                v["Invited"] = 0; v["Score"] = 80;
                if (Web.FirstWord("TouchConsent", c, "?", null, -1, "Crotch", v) == "Welcome") bad.Add("other part Welcome in the window");
                v["InviteOn"] = 0;
                if (Web.FirstWord("TouchConsent", c, "?", null, -1, "Crotch", v) != "Welcome") bad.Add("no window: score ignored");
                // the gap: declines make it longer; a paid kind asks sooner
                var g = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "DeclinesToday", 0 }, { "Round", 0 } };
                float g0 = Web.Sum("TouchInviteGap", c, 90f, Web.NoBuiltIn, g, null, -1, "Free");
                g["DeclinesToday"] = 2;
                float g2 = Web.Sum("TouchInviteGap", c, 90f, Web.NoBuiltIn, g, null, -1, "Free");
                g["DeclinesToday"] = 0;
                float gp = Web.Sum("TouchInviteGap", c, 90f, Web.NoBuiltIn, g, null, -1, "Price");
                if (!(g2 > g0)) bad.Add("gap ignores declines");
                if (!(gp < g0)) bad.Add("paid gap not shorter");
                // v0.99.34: no Lower art must not lower the chance (the invite works on the Upper portrait too)
                var lc = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "LowerArt", 1 }, { "DeclinesToday", 0 }, { "Price", 0 }, { "Offering", 0 } };
                float l1 = Web.Sum("TouchInviteChance", c, 0f, Web.NoBuiltIn, lc, null, -1, "Touch:Enjoy");
                lc["LowerArt"] = 0;
                float l0 = Web.Sum("TouchInviteChance", c, 0f, Web.NoBuiltIn, lc, null, -1, "Touch:Enjoy");
                if (Mathf.Abs(l1 - l0) > 0.0001f) bad.Add("no Lower art changes the invite chance");
                foreach (string k in new[] { "Price", "Offering" })
                {
                    var f = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Roll", 0.01f }, { "Round", 0 }, { "DeclinesToday", 1 } };
                    string fu = Web.FirstWord("TouchInviteFollowUp", c, "None", null, -1, k, f);
                    if (fu != "Lower" && fu != "Sweeten" && fu != "Other" && fu != "None") bad.Add("follow-up '" + fu + "' " + k);
                }
                if (NpcDisposition.ChangeAmount(c, "TouchInviteAccept") <= 0) bad.Add("accept opinion not positive");
                if (NpcDisposition.ChangeAmount(c, "TouchBribeFail") >= 0) bad.Add("bribe fail opinion not negative");
                foreach (string row in new[] { "Accept", "Pay", "Offer", "Haggle", "Tease", "Decline", "Bribe:Free", "Bribe:Price", "Bribe:Offering" })
                    if (!TiRowFb.ContainsKey(row)) bad.Add("no row fallback " + row);
            }
            catch (Exception ex) { bad.Add("exception " + ex.GetType().Name + " " + ex.Message); }
            // v0.99.36 PRISONER OVERHAUL: guild stripped, tied up (PrisonerSwap), no money layers, no avenge, helpless, no festivity
            try
            {
                var pr = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-prisoner-selftest" }, NpcFaction = 1300 };
                pr.FactionChain.Add(1300); pr.GuildGroups.Add(0); pr.FactionTypes.Add(0);
                Social.ApplyRole(pr, "Prisoner");
                if (pr.FactionChain.Count != 0 || pr.NpcFaction != 0 || pr.CaptorChain == null || !pr.CaptorChain.Contains(1300)) bad.Add("prisoner guild not stripped");
                if (Web.Is("Lewd", pr, false, null, null)) bad.Add("prisoner still Lewd");
                if (!Retaliation.IsBound(pr)) bad.Add("prisoner not bound");
                foreach (var m in new[] { new[] { "Touch", "Slap", "Flinch" }, new[] { "Touch", "Bust", "Plead" }, new[] { "Touch", "Flee", "Plead" },
                    new[] { "DoubleDown", "Walk", "Words" }, new[] { "DoubleDown", "Escalate", "Words" }, new[] { "Space", "Dismiss", "Plead" },
                    new[] { "Punch", "HitBack", "Scared" }, new[] { "Punch", "Laugh", "Scared" }, new[] { "LowerPose", "Cover", "Normal" },
                    new[] { "Witness", "Punch", "Scold" }, new[] { "Touch", "Enjoy", "Enjoy" } })
                    if (Retaliation.BoundSwap(pr, m[0], m[1]) != m[2]) bad.Add("swap " + m[0] + ":" + m[1]);
                var free = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-prisoner-free" } };
                if (Retaliation.IsBound(free) || Retaliation.BoundSwap(free, "Touch", "Slap") != "Slap") bad.Add("free NPC treated as bound");
                var kidp = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-prisoner-kid" } };
                kidp.FactionChain.Add(514);
                Social.ApplyRole(kidp, "Prisoner");
                if (kidp.Role != null || Retaliation.IsBound(kidp)) bad.Add("child got the prisoner role");
                var pv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Price", 0 }, { "Offering", 0 } };
                if ((Web.FirstWord("TouchInviteKind", pr, "Free", null, -1, "Greeting", pv) ?? "Free") != "Free") bad.Add("prisoner invite not free");
                if (Web.Is("CanTouchBribe", pr, false, null, "Busted")) bad.Add("prisoner touch bribe");
                var wv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "VictimRelation", 3 }, { "Severity", 3 }, { "ArchCourage", 1 }, { "PlayerFear", 0 }, { "Bonded", 0 }, { "Heard", 0 } };
                if (Web.Sum("WitnessAvengeChance", pr, 0f, Web.NoBuiltIn, wv, null, -1, null) > 0f) bad.Add("prisoner avenges");
                var iv = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Courage", 0.9f }, { "Power", 0f }, { "ThreatsToday", 0 }, { "Witnesses", 0 }, { "GuardNear", 0 } };
                if (Web.Sum("IntimidateBrave", pr, 0f, Web.NoBuiltIn, iv, null, 2, null) > 0f) bad.Add("prisoner brave");
                if (!(Web.Sum("IntimidateChance", pr, 0f, Web.NoBuiltIn, iv, null, 1, null) > Web.Sum("IntimidateChance", free, 0f, Web.NoBuiltIn, iv, null, 1, null))) bad.Add("prisoner not easier to threaten");
                if ((Web.FirstWord("HolidayKeen", pr, "Mentions", null, -1, "HeartsDay", null) ?? "") != "Ignores") bad.Add("prisoner keeps the holiday");
                if (!(Web.Sum("PrisonerKindness", pr, 1f, Web.NoBuiltIn, null, null, -1, "FriendlyAnswer") > 1f)) bad.Add("kindness not more");
                if (Web.Sum("PrisonerAnswerLimit", pr, 0f, Web.NoBuiltIn, null, null, -1, "Work") > 0f || Web.Sum("PrisonerAnswerLimit", pr, 0f, Web.NoBuiltIn, null, null, -1, "News") > 0f) bad.Add("prisoner answer limit on work/news");
            }
            catch (Exception ex) { bad.Add("prisoner exception " + ex.GetType().Name + " " + ex.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }
}
