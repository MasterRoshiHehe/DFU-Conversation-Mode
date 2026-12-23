// v0.84.0 (user go 2026-12-21 04:13, spec research/peek-request-spec.md "FINAL"): asking to see the NPC's Lower portrait.
// A Services row ("Do you think you could..." > "...let me have a little peek at what's under there?"), only for adult NPCs
// (never children: code guard; life stage Young and up) that HAVE Lower art. The row wording: PeekAskLines.txt by the
// player's Personality band ([First:PerBand], Per0..Per90 + Per100 = the "super smooth" reward), tone, and the NEUTRAL
// Lower's Cloth/Look tags. The NPC's answer, all Web.txt: [Sum:PeekChance] (willing at all), [Sum:PeekPayWant] (wants
// paying), [Sum:PeekFirstFree] (first time free), [Sum:PeekDelight] (delighted: Hap face), [Sum:PeekHardNo] (a refusal that
// is a bust) -> [First:PeekOutcome] Yes / Delighted / Price / Free / SoftNo / Busted. Price = [Sum:PeekPrice], pay step
// (exact / more / less / never mind); under-paying offends unless [Sum:PeekUnderpayAccept].
// A yes starts the "Peek" interaction moment (Moments.cs): pan to the Lower, the stare checks are off while it runs
// (ContextualResponses.LookAllowed), idle lines + the patience timer, warning, overstay penalty + view taken back,
// relook = busted (EyesUpHere.PeekBust: the usual bust path). Events PeekAsked / PeekShown / PeekPaid feed witnesses,
// memory and tags ([First:EventKind]). Hidden values (chances, rolls, prices before they are said) are never shown.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class Peek
    {
        public static bool Enabled = true;   // Immersive > PeekRequest

        // asks per NPC today (memory only, per save: GameMemory)
        internal static readonly Dictionary<string, int[]> asked = new Dictionary<string, int[]>();
        // v0.85.1 (user 05:24): when this NPC's last peek ended (world seconds) and how: 0 shown, 1 refused, 2 declined to pay. Memory only, per save.
        internal static readonly Dictionary<string, double[]> lastEnd = new Dictionary<string, double[]>();
        static readonly string[] EndKinds = { "Shown", "Refused", "Declined" };
        // v0.88.1 (user 2026-12-21 15:59): after an NPC "no" the row turns into a BEG (lower odds, web-tagged reactions) instead
        // of going grey. Begs per NPC today (memory only, per save: GameMemory).
        internal static readonly Dictionary<string, int[]> begs = new Dictionary<string, int[]>();
        static SocialContext rowCtx;
        static bool rowArt, rowAdult, askedThisTalk;
        static float rowRecheck;

        // the running peek
        internal static SocialContext showCtx;
        internal static string showTag;       // Paid / Free / Asked
        internal static bool showDelighted, showAng;
        internal static int showPaid, showPrice;

        // CM Auto Test / log
        public static string LastOutcome, LastRowKey, LastPart;
        public static int LastBeg;   // v0.88.1
        public static int LastPrice;

        public static void Reset() { asked.Clear(); lastEnd.Clear(); begs.Clear(); rowCtx = null; askedThisTalk = false; showCtx = null; angCtx = null; lowerCtx = null; }

        public static int AskedToday(SocialContext c)
        {
            int[] a;
            return c != null && c.Npc != null && asked.TryGetValue(c.Npc.Key, out a) && a[0] == Social.Today() ? a[1] : 0;
        }
        internal static void NoteAskedPublic(SocialContext c) { NoteAsked(c); }

        static double NowSeconds() { try { return DaggerfallWorkshop.DaggerfallUnity.Instance.WorldTime.Now.ToSeconds(); } catch { return 0; } }

        // v0.85.1: the peek (or its refusal) is over; the row stays, greyed, while it is "too soon" ([Sum:PeekAgainSoon]).
        internal static void NoteEnd(SocialContext c, int kind)
        {
            if (c == null || c.Npc == null) return;
            lastEnd[c.Npc.Key] = new[] { NowSeconds(), kind };
        }

        // "Shown" / "Refused" / "Declined" while it is too soon to ask again, else null. Web [Sum:PeekAgainSoon] = game minutes,
        // own numbers Shown / Refused / Declined (1 for the last outcome), Minutes (since then).
        internal static string SoonKind(SocialContext c)
        {
            double[] e;
            if (c == null || c.Npc == null || !lastEnd.TryGetValue(c.Npc.Key, out e)) return null;
            float minutes = (float)((NowSeconds() - e[0]) / 60.0);
            int k = Mathf.Clamp((int)e[1], 0, 2);
            var v = V();
            v["Shown"] = k == 0 ? 1 : 0; v["Refused"] = k == 1 ? 1 : 0; v["Declined"] = k == 2 ? 1 : 0; v["Minutes"] = minutes;
            float soon = Web.Sum("PeekAgainSoon", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone());
            return minutes < soon ? EndKinds[k] : null;
        }
        public static int BegsToday(SocialContext c)
        {
            int[] a;
            return c != null && c.Npc != null && begs.TryGetValue(c.Npc.Key, out a) && a[0] == Social.Today() ? a[1] : 0;
        }
        internal static void NoteBeg(SocialContext c)
        {
            if (c == null || c.Npc == null) return;
            begs[c.Npc.Key] = new[] { Social.Today(), BegsToday(c) + 1 };
        }
        // A beg is offered after an NPC "no" (SoftNo, Busted, a refused haggle...) while begs are left today ([Sum:PeekBegMax],
        // own number Begs). Children never (the row never shows for them).
        public static bool CanBeg(SocialContext c)
        {
            if (!Enabled || c == null || c.Npc == null || Web.IsChild(c)) return false;
            var v = V(); v["Begs"] = BegsToday(c);
            float max = Web.Sum("PeekBegMax", c, 0f, Web.NoBuiltIn, v, null, ConversationModeMain.CurTone());
            return BegsToday(c) < max;
        }
        // The beg row's key (no tone): [Peek:Beg:Again] after the first beg; else [Peek:Beg:Look:<Look>] for the neutral Lower's
        // Look tags, then [Peek:Beg]. Only keys with a section are used (tone or Khajiit form).
        public static string BegKey(SocialContext c, List<string> tags, int tone)
        {
            string t = ContextualResponses.ToneName(tone);
            var keys = new List<string>();
            if (BegsToday(c) > 0) keys.Add("Peek:Beg:Again");
            if (tags != null) foreach (string g in tags) if (g.StartsWith("Look:")) keys.Add("Peek:Beg:" + g);
            foreach (string k in keys)
                if (ContextualResponses.HasSection(k + ":" + t) || ContextualResponses.HasSection(k + ":" + t + ":Khajiit")) return k;
            return "Peek:Beg";
        }

        static void NoteAsked(SocialContext c)
        {
            if (c == null || c.Npc == null) return;
            int n = AskedToday(c);
            asked[c.Npc.Key] = new[] { Social.Today(), n + 1 };
        }

        // The stare checks are off while the NPC is showing (no save mark: the moment is memory only).
        public static bool Showing(SocialContext c)
        {
            return showCtx != null && c != null && c.Npc != null && showCtx.Npc != null && showCtx.Npc.Key == c.Npc.Key && Moments.Active(showCtx) && Moments.Name == "Peek";
        }

        // ---- USER ADDITION 04:26: refused, then looking anyway ----
        // A SoftNo / Busted answer leaves a small memory ("a perv who will probably take his chances"): the event PeekRefused
        // ([First:EventKind], stored with the event stream, nothing new in the save). While it lasts ([Sum:PeekRefusedDays]):
        // Web number PEEKREFUSED = 1 (catch odds up in [Sum:CatchChance]), the stare lines try "<Kind>:PeekRefused" first, and
        // the NPC shows its Lower Ang portrait whenever the Lower is on screen.
        public static bool RefusedActive(SocialContext c)
        {
            if (!Enabled || c == null || c.Npc == null || string.IsNullOrEmpty(c.Npc.Key)) return false;
            try
            {
                string id = Events.Id(c.Npc.Key);
                if (id == null) return false;
                int today = Social.Today();
                float days = Web.Sum("PeekRefusedDays", c, 0f, Web.NoBuiltIn);
                foreach (EventRec r in Events.Live)
                    if (r.K == "PeekRefused" && r.N == id && today - r.D < days) return true;
            }
            catch { }
            return false;
        }

        static SocialContext angCtx, lowerCtx;
        static bool wasLower, refusedNow;
        // Per frame with a talk open (TickCore): entering the Lower with the memory active = the Ang face while it is shown.
        public static void TickLower(ConversationModeMain m)
        {
            SocialContext c = Social.Current;
            if (!ReferenceEquals(c, lowerCtx)) { lowerCtx = c; wasLower = false; angCtx = null; refusedNow = c != null && RefusedActive(c); }
            if (c == null) return;
            bool low = c.Lower;
            if (low == wasLower) return;
            wasLower = low;
            if (low)
            {
                try { m.PeekRowHide(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Peek row hide: " + e.Message); }
                refusedNow = RefusedActive(c);
                if (refusedNow && !Showing(c) && !Web.IsChild(c) && Face.Lasting == null)
                {
                    Face.Request("PeekExpected", "Ang", 0f, "peek refused earlier: expects the look");
                    angCtx = c;
                }
            }
            else if (ReferenceEquals(angCtx, c))
            {
                angCtx = null;
                if (Face.Lasting == "Ang") Face.Request("PeekUpper", "", 0f, "back on the Upper portrait");
            }
        }

        internal static void NoteRefused(SocialContext c)
        {
            TownTalk.Record(c, "PeekRefused");
            refusedNow = true;
            NoteDeniedPeek(c);
        }

        // v0.86.3: fists right after a refused peek = an intimidation roll; a win = a free (frightened) show
        internal static void NoteDeniedPeek(SocialContext c)
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m != null && c != null) m.NoteDenied(c, "Peek", () => m.PeekForced(c));
        }

        // Is the row offered? Called every frame through ServiceLeadShown (menu signature): the art check is cached per talk.
        public static bool RowWanted()
        {
            ConversationModeMain m = ConversationModeMain.Instance;
            SocialContext c = Social.Current;
            if (!Enabled || !Social.Enabled || m == null || !m.TalkOpen || c == null || c.Npc == null || c.Main == null) return false;
            if (!ReferenceEquals(c, rowCtx))
            {
                rowCtx = c; rowArt = false; rowRecheck = 0f; askedThisTalk = false;
                rowAdult = !Web.IsChild(c) && NpcAge.Stage(c) != "Child";   // once per talk (this runs every frame)
            }
            if (!rowAdult || c.Silent || c.Npc.WalkedOut || Moments.Running) return false;   // v0.85.1: an asked row stays (greyed), no askedThisTalk gate
            if (c.Lower) return false;   // v0.85.8 (user 06:07): hidden while the Lower portrait is on screen
            if (!SocialDp.Available) return false;
            if (!rowArt && Time.realtimeSinceStartup >= rowRecheck)
            {
                rowRecheck = Time.realtimeSinceStartup + 0.5f;   // the portrait may load a few frames after the talk opens
                try { rowArt = m.PeekLowerArt(); } catch { rowArt = false; }
            }
            return rowArt;
        }

        internal static void MarkAsked() { askedThisTalk = true; }

        static Dictionary<string, float> V() { return new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase); }

        // The row's line key (without the tone): Cloth:<Part>:<State> / Cloth:<State> / Look:<Look> at the PER band, then the
        // band alone, then plain. Only keys with a section in the line files (tone or Khajiit form) are used.
        public static string AskKey(SocialContext c, List<string> tags, int tone)
        {
            string band = Web.FirstWord("PerBand", c, "Per50", null, tone, null) ?? "Per50";
            string t = ContextualResponses.ToneName(tone);
            var keys = new List<string>();
            if (tags != null)
            {
                foreach (string g in tags) if (g.StartsWith("Cloth:") && g.Split(':').Length == 3) keys.Add("Peek:Ask:" + g + ":" + band);
                foreach (string g in tags) if (g.StartsWith("Cloth:") && g.Split(':').Length == 2) keys.Add("Peek:Ask:" + g + ":" + band);
                foreach (string g in tags) if (g.StartsWith("Look:")) keys.Add("Peek:Ask:" + g + ":" + band);
            }
            keys.Add("Peek:Ask:" + band);
            foreach (string k in keys)
                if (ContextualResponses.HasSection(k + ":" + t) || ContextualResponses.HasSection(k + ":" + t + ":Khajiit")) return k;
            return "Peek:Ask";
        }

        // The NPC's answer. price: the asking price when the outcome is Price.
        public static string Decide(SocialContext c, int tone, out int price) { return Decide(c, tone, out price, 0); }

        // beg = 1 for the first beg after a "no", 2 for the next... (0 = a normal ask). A beg scales the willingness by
        // [Sum:PeekBegChance] (own numbers Beg, Begs); every other table can read Beg too (PeekHardNo, PeekPayWant...).
        public static string Decide(SocialContext c, int tone, out int price, int beg)
        {
            var v = V();
            v["AskedToday"] = AskedToday(c);
            v["Witnesses"] = Retaliation.Witnesses();
            v["Beg"] = beg;
            float chance = Web.Sum("PeekChance", c, 0f, Web.NoBuiltIn, v, null, tone);
            if (beg > 0) { v["Begs"] = beg; chance *= Mathf.Max(0f, Web.Sum("PeekBegChance", c, 0.5f, Web.NoBuiltIn, v, null, tone)); }
            float pay = Web.Sum("PeekPayWant", c, 0f, Web.NoBuiltIn, v, null, tone);
            float free = Web.Sum("PeekFirstFree", c, 0f, Web.NoBuiltIn, v, null, tone);
            float delight = Web.Sum("PeekDelight", c, 0f, Web.NoBuiltIn, v, null, tone);
            float hard = Web.Sum("PeekHardNo", c, 0f, Web.NoBuiltIn, v, null, tone);
            float coin = Web.Sum("PeekForCoin", c, 0f, Web.NoBuiltIn, v, null, tone);   // v0.84.4
            v["Chance"] = chance; v["PayWant"] = pay; v["FirstFree"] = free; v["Delight"] = delight; v["HardNo"] = hard; v["ForCoin"] = coin;
            v["CoinRoll"] = SocialActs.Roll(c, "peekcoin");
            v["Roll"] = SocialActs.Roll(c, "peekask");
            v["PayRoll"] = SocialActs.Roll(c, "peekpay");
            v["FreeRoll"] = SocialActs.Roll(c, "peekfree");
            v["DelightRoll"] = SocialActs.Roll(c, "peekdelight");
            v["HardRoll"] = SocialActs.Roll(c, "peekhard");
            string o = Web.FirstWord("PeekOutcome", c, "SoftNo", null, tone, null, v) ?? "SoftNo";
            if (Web.IsChild(c)) o = "SoftNo";   // child safety (the row never shows for children anyway)
            price = 0;
            if (o == "Price") price = Mathf.Max(1, Mathf.RoundToInt(Web.Sum("PeekPrice", c, 0f, Web.NoBuiltIn, v, null, tone)));
            LastOutcome = o; LastPrice = price; LastBeg = beg;
            if (ConversationModeMain.HiddenLog)
                Debug.Log(string.Format("[ConversationMode] Peek: chance {0:0.00} (roll {1:0.00}), pay {2:0.00}, free {3:0.00}, delight {4:0.00}, hard {5:0.00}, for coin {9:0.00} (roll {10:0.00}), asked {6}x today -> {7}{8}.",
                    chance, v["Roll"], pay, free, delight, hard, v["AskedToday"], o, o == "Price" ? " " + price : "", coin, v["CoinRoll"]));
            else Debug.Log("[ConversationMode] Peek: asked, outcome " + o + ".");
            return o;
        }

        public static int PayAmount(SocialContext c, string kind, int price, int tone)
        {
            var v = V(); v["Price"] = price;
            float f = Web.Sum("PeekPay" + kind, c, 0f, Web.NoBuiltIn, v, null, tone);
            return Mathf.Max(1, Mathf.RoundToInt(f));
        }

        // NPC line: the keys in order (variant sections first, as everywhere), else the built-in.
        public static string Line(SocialContext c, string fallback, params string[] keys)
        {
            var l = new List<string>();
            foreach (string k in keys) if (!string.IsNullOrEmpty(k)) l.Add(k);
            return ContextualResponses.FindKeys(c, l, fallback);
        }

        public static string Mood() { return ContextualResponses.MoodWord(); }

        // The moment definition (one per show).
        internal static Moments.Def Def(ConversationModeMain m)
        {
            return new Moments.Def
            {
                Name = "Peek",
                ArriveTimeout = 6f,
                Banter = true,   // v0.96.0 (user go 18:32): idle / warn lines offer timed banter replies
                Arrived = c => c.Lower && !m.EyesUpBusy,
                StillOn = c => c.Lower || m.EyesUpBusy,
                Vars = c =>
                {
                    var v = V();
                    v["Paid"] = showPaid; v["Price"] = showPrice;
                    v["Ratio"] = showPrice > 0 ? (float)showPaid / showPrice : 0f;
                    v["Free"] = showTag == "Free" ? 1f : 0f;
                    v["Delighted"] = showDelighted ? 1f : 0f;
                    return v;
                },
                Line = (c, part) =>
                {
                    string mood = Mood(), tag = showTag ?? "Asked";
                    LastPart = part;
                    switch (part)
                    {
                        case "Idle": return Line(c, null, "Moment:Peek:Idle:" + tag, "Moment:Peek:Idle:" + mood, "Moment:Peek:Idle");
                        case "Warn":
                            // USER ADDITION 04:26: the final warning shows the Lower Ang portrait
                            if (Face.Lasting == null || Face.Lasting == "Hap") { Face.Request("PeekWarning", "Ang", 0f, "peek warning"); showAng = true; }
                            LowerPose.Moment(c, "PeekWarning");   // v0.92.0: covers up
                            return Line(c, "That's about enough looking, I think.", "Moment:Peek:Warn:" + tag, "Moment:Peek:Warn:" + mood, "Moment:Peek:Warn");
                        case "End": return Line(c, "Alright, that's enough now.", "Moment:Peek:End:" + tag, "Moment:Peek:End:" + mood, "Moment:Peek:End");
                        case "Done": return Line(c, null, "Moment:Peek:Done:" + tag, "Moment:Peek:Done:" + mood, "Moment:Peek:Done");
                    }
                    return null;
                },
                Overstay = c =>
                {
                    // a small penalty by web tags, no scolding, no violence (the NPC agreed); the view is taken back up
                    NpcDisposition.Change(c, "PeekOverstay", 1, "kept looking after the hint (peek)");
                    m.PeekPan(false);
                },
                Ended = (c, why) =>
                {
                    if (showDelighted || showAng) Face.Request("PeekOver", "", 0f, "peek over");
                    LowerPose.Moment(c, "PeekOver");   // v0.92.0
                    NoteEnd(c, 0);   // v0.85.1
                    try { ConversationLayout lay = m.CurrentLayout(); if (lay != null && m.TalkOpen) lay.SetMode(0); } catch { }   // v0.85.3: back to Talk
                    // v0.94.0 (user bug 12-22 16:43: zoomed out at the bottom of the Lower, the zoom switch cut to the Upper
                    // with the same part of the NPC kept on screen, the peek ended "Left" and the view stayed looking at the
                    // ground): every end brings the view home to the normal Upper framing (Overstay already pans it up).
                    if (why != "Overstay" && why != "Closed" && m.TalkOpen) m.PeekViewHome("peek " + why);
                    showCtx = null; showAng = false;
                },
            };
        }

        // Self-check (Web rows exist and give sane values on a synthetic adult; children never). "ok" on success.
        public static string TestRun()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-peek-selftest" } };
                foreach (string t in new[] { "PeekChance", "PeekPayWant", "PeekFirstFree", "PeekDelight", "PeekHardNo", "PeekPrice", "PeekPatience", "PeekIdleEvery", "PeekIdleLineChance", "PeekRelookWindow", "PeekUnderpayAccept", "PeekPayMore", "PeekPayLess" })
                    if (!Web.HasTable("Sum", t)) sb.Append("missing " + t + " ");
                foreach (string t in new[] { "PeekOutcome", "PerBand" })
                    if (!Web.HasTable("First", t)) sb.Append("missing " + t + " ");
                var v = V();
                if (!Web.HasTable("Sum", "PeekForCoin")) sb.Append("missing PeekForCoin ");
                foreach (string t in new[] { "PeekAgainSoon", "PeekRateUp", "PeekRateUpPrice" }) if (!Web.HasTable("Sum", t)) sb.Append("missing " + t + " ");
                // v0.88.1 beg: tables, a first beg is a long shot (below 1x), a later beg lower still, ordinary NPCs allow one at least
                foreach (string t in new[] { "PeekBegChance", "PeekBegMax" }) if (!Web.HasTable("Sum", t)) sb.Append("missing " + t + " ");
                var bv1 = V(); bv1["Beg"] = 1; bv1["Begs"] = 1;
                var bv2 = V(); bv2["Beg"] = 2; bv2["Begs"] = 2;
                float b1 = Web.Sum("PeekBegChance", c, 0.5f, Web.NoBuiltIn, bv1, null, 1), b2 = Web.Sum("PeekBegChance", c, 0.5f, Web.NoBuiltIn, bv2, null, 1);
                if (b1 >= 1f) sb.Append("beg not below a normal ask (" + b1 + ") ");
                if (b2 >= b1) sb.Append("second beg not lower (" + b2 + " vs " + b1 + ") ");
                if (Web.Sum("PeekBegMax", c, 0f, Web.NoBuiltIn, V(), null, 1) < 1f) sb.Append("no beg for an ordinary NPC ");
                // v0.85.10 fists at the price
                if (!Web.HasTable("Sum", "PeekThreatDiscount")) sb.Append("missing PeekThreatDiscount ");
                foreach (string t in new[] { "PeekThreatOutcome", "PeekThreatEscalate", "PeekPunchOutcome" }) if (!Web.HasTable("First", t)) sb.Append("missing " + t + " ");
                var tv = V(); tv["Price"] = 100; tv["Roll"] = 0.9f; tv["Inside"] = 1;
                string ty = Web.FirstWord("PeekThreatOutcome", c, "x", null, -1, "Success", tv), tb = Web.FirstWord("PeekThreatOutcome", c, "x", null, -1, "Brave", tv);
                if (ty != "Yield" && ty != "Discount") sb.Append("threat success " + ty + " ");
                if (tb != "Escalate" && tb != "Refuse") sb.Append("threat brave " + tb + " ");
                string te = Web.FirstWord("PeekThreatEscalate", c, "x", null, -1, "Brave", tv);
                if (te != "HitBack" && te != "ThrowOut" && te != "Guards" && te != "Retaliate") sb.Append("threat escalate " + te + " ");
                var sv = V(); sv["Shown"] = 1; sv["Minutes"] = 1;
                if (Web.Sum("PeekAgainSoon", c, 0f, Web.NoBuiltIn, sv, null, 1) < 5f) sb.Append("againsoon ");
                v["Roll"] = 0f; v["Chance"] = 1f; v["PayRoll"] = 1f; v["PayWant"] = 0f; v["DelightRoll"] = 1f; v["Delight"] = 0f; v["HardRoll"] = 1f; v["HardNo"] = 0f; v["FreeRoll"] = 1f; v["FirstFree"] = 0f; v["CoinRoll"] = 1f; v["ForCoin"] = 0f;
                if (Web.FirstWord("PeekOutcome", c, "x", null, 1, null, v) != "Yes") sb.Append("yes ");
                v["PayRoll"] = 0f; v["PayWant"] = 1f;
                if (Web.FirstWord("PeekOutcome", c, "x", null, 1, null, v) != "Price") sb.Append("price ");
                v["Roll"] = 1f; v["Chance"] = 0f; v["CoinRoll"] = 0f; v["ForCoin"] = 1f;
                if (Web.FirstWord("PeekOutcome", c, "x", null, 1, null, v) != "Price") sb.Append("forcoin ");
                v["CoinRoll"] = 1f; v["ForCoin"] = 0f;
                v["HardRoll"] = 0f; v["HardNo"] = 1f;
                if (Web.FirstWord("PeekOutcome", c, "x", null, 1, null, v) != "Busted") sb.Append("busted ");
                v["HardRoll"] = 1f; v["HardNo"] = 0f;
                if (Web.FirstWord("PeekOutcome", c, "x", null, 1, null, v) != "SoftNo") sb.Append("softno ");
                float p = Web.Sum("PeekPrice", c, 0f, Web.NoBuiltIn, V(), null, 1);
                if (p < 1f) sb.Append("price<1 ");
                string kid = Web.FirstWord("PerBand", c, "x", null, 1, null);
                if (string.IsNullOrEmpty(kid) || !kid.StartsWith("Per")) sb.Append("band ");
                var child = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-peek-child" } };
                child.FactionChain.Add(514);
                if (Moments.Start(child, new Moments.Def { Name = "Peek" }, null)) { Moments.Stop("test"); sb.Append("child "); }
            }
            catch (Exception e) { sb.Append("threw " + e.Message); }
            return sb.Length == 0 ? "ok" : "FAIL " + sb.ToString().Trim();
        }
    }

    public partial class ConversationModeMain
    {
        static readonly string[] PeekAskFallback =
        {
            "allow me a discreet look at what you're keeping covered?",
            "let me have a little peek at what's under there?",
            "show me what's under there.",
        };
        static readonly string[] PeekPayLeadFallback = { "Very well,...", "Alright,...", "Fine,..." };
        static readonly string[] PeekPayExactFallback = { "here's %gold.", "here's %gold.", "here's %gold." };
        static readonly string[] PeekPayMoreFallback = { "please, take %gold, it's worth it.", "take %gold, it's worth it.", "take %gold." };
        static readonly string[] PeekPayLessFallback = { "would you accept %gold?", "would you take %gold?", "%gold, take it or leave it." };
        static readonly string[] PeekPayNoFallback = { "perhaps another time.", "never mind, then.", "forget it." };

        internal bool PeekLowerArt() { return LowerArtForThisNpc(); }

        // v0.84.2 (user: after a refused peek the menu stayed empty and the mode buttons were dead): Speak() opens an empty
        // choice step (Busy) that only its follow-up closes; every peek reply now closes it (CloseResponses, as Second chances
        // do in AfterTry) before its own next step, so the menu and the mode strip come back.
        void PeekSpeak(string said, string line, Action next)
        {
            Speak(said, line, () =>
            {
                try { CloseResponses(null); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Peek: close step: " + e.Message); }
                if (next != null) next();
            });
        }

        // The Services row (added by OpenServices).
        ConversationLayout.ResponseRow PeekRow(List<string> frags, int tone)
        {
            SocialContext c = Social.Current;
            List<string> tags = null;
            try { tags = NeutralLowerTags(); } catch { }
            string key = Peek.AskKey(c, tags, tone);
            Peek.LastRowKey = key;
            string frag = RowSay(key, tone, PeekAskFallback);
            string soon = Peek.SoonKind(c);
            if (soon == "Refused" && Peek.CanBeg(c))
            {
                // v0.88.1 (user 15:59): after a "no" the player can beg (lower odds, the NPC's own reactions), not a grey row
                string bk = Peek.BegKey(c, tags, tone);
                Peek.LastRowKey = bk;
                string bf = RowSay(bk, tone, bk == "Peek:Beg:Again" ? PeekBegAgainFallback : PeekBegFallback);
                return Row(SvcFill(ContextualResponses.RowText(bf), tone, -1, null), false, () => AskPeek(With(frags, bf), Peek.BegsToday(c) + 1));
            }
            if (soon != null)
            {
                // v0.85.1 (user 05:24): the row stays after a peek, greyed; asking again so soon gets a line about it
                var r = Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, null), false, () => AskPeekAgain(With(frags, frag), soon));
                r.Dim = true;
                return r;
            }
            return Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, null), false, () => AskPeek(With(frags, frag)));
        }

        static readonly Dictionary<string, string> PeekAgainFb = new Dictionary<string, string>
        {
            { "Shown", "Again? Already? Give it a rest." },
            { "Refused", "I already told you no." },
            { "Declined", "You didn't want to pay a moment ago." },
        };

        void AskPeekAgain(List<string> frags, string kind)
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || c.Npc == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, null);
            string mood = Peek.Mood();
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { kind, 1 } };
            NpcDisposition.Change(c, "PeekAgain", 1, "asked for another peek so soon", v);
            string fb; PeekAgainFb.TryGetValue(kind, out fb);
            string line = Peek.Line(c, fb ?? PeekAgainFb["Shown"], "Peek:AgainSoon:" + kind + ":" + mood, "Peek:AgainSoon:" + kind, "Peek:AgainSoon:" + mood, "Peek:AgainSoon");
            Debug.Log("[ConversationMode] Peek: asked again too soon (" + kind + ").");
            PeekSpeak(said, SvcFill(line, tone, -1, null), null);
            Peek.NoteDeniedPeek(c);   // v0.86.3
        }

        internal void PeekForced(SocialContext c) { if (PeekLowerArtSafe()) StartPeek(c, "Threat", false, 0, 0); }
        bool PeekLowerArtSafe() { try { return SocialDp.Available && PeekLowerArt(); } catch { return false; } }

        bool peekHaggled;   // v0.85.1: the "aw, come on..." second chance is offered once per ask
        bool peekRateUp;    // v0.85.1: the price menu now open is the raised rate (RateUp:Paid / RateUp:Declined lines)

        // v0.88.1: the player's beg, completing the Services lead ("Do you think you could..." > "...")
        // v0.88.2 (Player Writer 2): one-sentence rows, no Openers words (they follow the peek lead)
        static readonly string[] PeekBegFallback = { "let me see a little more of you after all, just this once?", "show me a bit more of you after all, if I ask really nicely?", "show me a bit more of you, just once, come on." };
        static readonly string[] PeekBegAgainFallback = { "let me see a little more of you, just this one time, and I'll never ask again?", "give me a peek, just one, and I swear I'll never ask again?", "show me a bit more of you, just once, and I swear I'll never ask again." };

        void AskPeek(List<string> frags) { AskPeek(frags, 0); }

        void AskPeek(List<string> frags, int beg)
        {
            peekHaggled = false; peekRateUp = false;
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || c.Npc == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, null);
            Peek.MarkAsked();
            int price;
            string o = Peek.Decide(c, tone, out price, beg);
            Peek.NoteAskedPublic(c);
            TownTalk.Record(c, "PeekAsked");
            string mood = Peek.Mood();
            // v0.88.1 beg: [Peek:Beg:<Outcome>:<Mood>] > [Peek:Beg:<Outcome>] first (web-tag variants as everywhere), then the
            // normal lines; a beg costs a little opinion ([Sum:OpinionChange] Choice:PeekBeg, own numbers Beg, Yes).
            string bo = null;
            if (beg > 0)
            {
                Peek.NoteBeg(c);
                bool yes = o == "Yes" || o == "Delighted" || o == "Free" || o == "Price";
                NpcDisposition.Change(c, "PeekBeg", 1, "begged for a peek (" + o + ")",
                    new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Beg", beg }, { "Yes", yes ? 1f : 0f } });
                string bfb;
                PeekBegLineFb.TryGetValue(o, out bfb);
                bo = Peek.Line(c, null, "Peek:Beg:" + o + ":" + mood, "Peek:Beg:" + o);
                if (string.IsNullOrEmpty(bo)) bo = bfb;
                Debug.Log("[ConversationMode] Peek: begged (" + beg + "), outcome " + o + ".");
            }
            switch (o)
            {
                case "Yes":
                case "Delighted":
                {
                    bool d = o == "Delighted";
                    string line = bo ?? (d ? Peek.Line(c, "Ha! Well, since you asked so nicely...", "Peek:Delighted:" + mood, "Peek:Delighted", "Peek:Yes:" + mood, "Peek:Yes")
                                    : Peek.Line(c, "Oh... alright, then. Just a look.", "Peek:Yes:" + mood, "Peek:Yes"));
                    NpcDisposition.Change(c, "PeekShown", 1, "showed the player (peek)");
                    PeekSpeak(said, SvcFill(line, tone, -1, null), () => StartPeek(c, "Asked", d, 0, 0));
                    break;
                }
                case "Free":
                {
                    string line = bo ?? Peek.Line(c, "Normally that costs. The first one's free.", "Peek:Free:" + mood, "Peek:Free");
                    NpcDisposition.Change(c, "PeekShown", 1, "showed the player, first time free (peek)");
                    PeekSpeak(said, SvcFill(line, tone, -1, null), () => StartPeek(c, "Free", false, 0, 0));
                    break;
                }
                case "Price":
                {
                    string line = bo ?? Peek.Line(c, "It'll cost you. %gold.", Web.Is("PeekPoor", c) ? "Peek:Price:Poor" : null, "Peek:Price:" + mood, "Peek:Price");
                    PeekSpeak(said, SvcFill(line, tone, price, null), () => OpenPeekPay(c, price));
                    break;
                }
                case "Busted":
                {
                    EyesUpHere rule = null;
                    foreach (ISocialRule r in Social.Rules) if (r is EyesUpHere) rule = (EyesUpHere)r;
                    string acted = null;
                    Peek.NoteRefused(c);
                    try { acted = rule != null ? rule.PeekBust(c, "PeekBusted") : null; }
                    catch (Exception e) { Debug.LogWarning("[ConversationMode] Peek bust: " + e.Message); }
                    Peek.NoteEnd(c, 1);
                    string line = bo ?? Peek.Line(c, "How dare you ask me that!", "Peek:Busted:" + mood, "Peek:Busted");
                    if (!string.IsNullOrEmpty(acted) && acted != "...") line = line + " " + acted;
                    else if (acted == "...") line = "...";   // the silent treatment
                    PeekSpeak(said, SvcFill(line, tone, -1, null), null);
                    break;
                }
                default:
                {
                    string line = bo ?? Peek.Line(c, "Ha! No. Nice try, though.", "Peek:SoftNo:" + mood, "Peek:SoftNo");
                    if (beg == 0) NpcDisposition.Change(c, "PeekSoftNo", 1, "turned down a peek request");
                    Peek.NoteRefused(c);
                    Peek.NoteEnd(c, 1);
                    PeekSpeak(said, SvcFill(line, tone, -1, null), null);
                    break;
                }
            }
        }

        // v0.88.1 built-in beg answers, used only when the writer's normal outcome lines are missing too
        static readonly Dictionary<string, string> PeekBegLineFb = new Dictionary<string, string>
        {
            { "Yes", "Oh, stop it. Fine. One look, and then you hush." },
            { "Delighted", "Ha! Look at you. Alright, you've earned it." },
            { "Free", "Gods, that face. Fine, this one's free." },
            { "Price", "Begging is cheap. A look isn't. %gold." },
            { "SoftNo", "Begging won't help you." },
            { "Busted", "Have you no shame at all?" },
        };

        void OpenPeekPay(SocialContext c, int price)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c == null || !ReferenceEquals(c, Social.Current)) return;
            int tone = lay.ToneIndex();
            int gold = PlayerGold();
            string lead = SvcSay("Peek:Pay:Lead", tone, PeekPayLeadFallback, true);
            var frags = new List<string> { lead };
            var rows = new List<ConversationLayout.ResponseRow>();
            int more = Peek.PayAmount(c, "More", price, tone), less = Peek.PayAmount(c, "Less", price, tone);
            Action<string, string[], int> add = (key, fb, amount) =>
            {
                string f = SvcSay(key, tone, fb, false);
                rows.Add(Row(SvcFill(ContextualResponses.RowText(f), tone, amount, null), false, () => PayPeek(c, With(frags, f), amount, price)));
            };
            if (gold >= price) add("Peek:Pay:Exact", PeekPayExactFallback, price);
            if (gold >= more && more > price) add("Peek:Pay:More", PeekPayMoreFallback, more);
            if (gold >= less && less < price) add("Peek:Pay:Less", PeekPayLessFallback, less);
            string nf = SvcSay("Peek:Pay:No", tone, PeekPayNoFallback, false);
            rows.Add(Row(SvcFill(ContextualResponses.RowText(nf), tone, -1, null), false, () => PayPeek(c, With(frags, nf), 0, price)));
            ServiceStep(lay, rows, frags, null, () => { lay.ClearResponseRows(); });
            ConversationLayout.GoldHud = true;   // v0.84.4 user rule (05:10): the held gold shows on every transaction
            peekPayMarker = rows.Count > 0 ? rows[0] : null; peekPayPrice = price;   // v0.85.10: fists here = a threat
        }

        void PayPeek(SocialContext c, List<string> frags, int amount, int price, bool haggled = false)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c == null || c.Npc == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, amount, null);
            if (amount <= 0)
            {
                Peek.NoteEnd(c, 2);
                string dm = Peek.Mood();
                PeekSpeak(said, SvcFill(Peek.Line(c, "Your loss.", peekRateUp ? "Peek:RateUp:Declined:" + dm : null, peekRateUp ? "Peek:RateUp:Declined" : null, "Peek:PayDeclined:" + dm, "Peek:PayDeclined"), tone, price, null), null);
                peekRateUp = false;
                return;
            }
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Ratio", price > 0 ? (float)amount / price : 1f }, { "Price", price }, { "Paid", amount }, { "Haggled", haggled ? 1 : 0 }, { "Insist", haggled && amount < price ? 1 : 0 } };
            if (amount < price)
            {
                float ok = Web.Sum("PeekUnderpayAccept", c, 0f, Web.NoBuiltIn, v, null, tone);
                if (SocialActs.Roll(c, haggled ? "peekunderpay2" : "peekunderpay") >= ok)
                {
                    NpcDisposition.Change(c, "PeekUnderpaid", 1, "offered too little for a peek", v);
                    string m = Peek.Mood();
                    string under = haggled ? Peek.Line(c, "No. Not for that. We're done.", "Peek:Haggle:Low:Refuse:" + m, "Peek:Haggle:Low:Refuse", "Peek:Paid:Under:" + m, "Peek:Paid:Under")
                                           : Peek.Line(c, "That's an insult. Keep your coins.", "Peek:Paid:Under:" + m, "Peek:Paid:Under");
                    // v0.85.1 (user 05:24): the first refused low offer leaves a second chance, "aw, come on..." back into the price menu
                    bool offer = !peekHaggled && !haggled;
                    if (!offer) { Peek.NoteEnd(c, 1); Peek.NoteDeniedPeek(c); }   // v0.86.3
                    PeekSpeak(said, SvcFill(under, tone, amount, null), offer ? (Action)(() => OfferPeekHaggle(c, price)) : null);
                    return;
                }
            }
            if (PlayerGold() < amount) { PeekSpeak(said, SvcFill(Peek.Line(c, "Your loss.", "Peek:PayDeclined"), tone, price, null), null); return; }
            try { GameManager.Instance.PlayerEntity.DeductGoldAmount(amount); SocialActs.Coin(); } catch { }
            ConversationLayout.Meta("Paid " + amount + " gold", ConversationLayout.MetaGold);
            bool over = amount > price;
            v["Paid"] = 1f;
            float delight = Web.Sum("PeekDelight", c, 0f, Web.NoBuiltIn, v, null, tone);
            bool d = SocialActs.Roll(c, "peekdelightpaid") < delight;
            NpcDisposition.Change(c, "PeekPaid", 1, "paid for a peek", v);
            string pm = Peek.Mood();
            string hk = !haggled ? null : amount < price ? "Peek:Haggle:Low:Accept" : over ? "Peek:Haggle:CaveOver" : "Peek:Haggle:Cave";
            string line = Peek.Line(c, "Pleasure doing business.", peekRateUp ? "Peek:RateUp:Paid:" + pm : null, peekRateUp ? "Peek:RateUp:Paid" : null,
                hk != null ? hk + ":" + pm : null, hk, over ? "Peek:Paid:Over" : null, "Peek:Paid");
            peekRateUp = false;
            PeekSpeak(said, SvcFill(line, tone, amount, null), () => StartPeek(c, "Paid", d, amount, price));
        }

        // v0.85.1 (user 05:24) the haggle second chance: one row in the menu ("Aw, come on...", [Peek:Haggle:Row:<Tone>], ends "...")
        // that opens the price menu again with caving-in wording ([Peek:Haggle:Exact|More|Less|No:<Tone>], %gold). Offering the
        // first price again can meet "the rate has gone up" ([Sum:PeekRateUp] chance, [Sum:PeekRateUpPrice] new price).
        static readonly string[] PeekHaggleRowFb = { "Oh, come now...", "Aw, come on...", "Aw, come on..." };
        static readonly string[] PeekHaggleExactFb = { "very well, %gold it is.", "you win, here's your %gold.", "here, %gold. Happy now?" };
        static readonly string[] PeekHaggleMoreFb = { "take %gold, and not a coin more.", "here, %gold, happy now?", "%gold, then. Now show me." };
        static readonly string[] PeekHaggleLessFb = { "surely %gold is fair for a glance?", "you know %gold is all it's worth.", "you know %gold is all you're worth." };
        static readonly string[] PeekHaggleNoFb = { "then never mind.", "forget it, then.", "forget it." };

        void OfferPeekHaggle(SocialContext c, int price)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c == null || !ReferenceEquals(c, Social.Current)) { Peek.NoteEnd(c, 1); return; }
            peekHaggled = true;
            int tone = lay.ToneIndex();
            string row = SvcSay("Peek:Haggle:Row", tone, PeekHaggleRowFb, true);
            if (row == null || !row.TrimEnd().EndsWith("...")) row = PeekHaggleRowFb[Mathf.Clamp(tone, 0, 2)];
            string shown = SvcFill(ContextualResponses.RowText(row), tone, price, null);
            var rows = new List<ConversationLayout.ResponseRow>
            {
                new ConversationLayout.ResponseRow { Labels = new[] { shown, shown, shown }, Opens = true, Act = () => OpenPeekHaggle(c, price, row) },
            };
            lay.SetResponseRows(rows, true, null, null);
            lay.ServiceRows = true;
            lay.OnOtherChoice = () => { Peek.NoteEnd(c, 1); Debug.Log("[ConversationMode] Peek: the haggle chance passed."); };
            ConversationLayout.GoldHud = true;   // user rule: gold shown on every transaction
            Debug.Log("[ConversationMode] Peek: low offer refused; haggle row offered.");
        }

        void OpenPeekHaggle(SocialContext c, int price, string rowText)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c == null || !ReferenceEquals(c, Social.Current)) return;
            int tone = lay.ToneIndex();
            int gold = PlayerGold();
            var frags = new List<string> { rowText };
            var rows = new List<ConversationLayout.ResponseRow>();
            int more = Peek.PayAmount(c, "More", price, tone), less = Peek.PayAmount(c, "Less", price, tone);
            Action<string, string[], int, Action<List<string>>> add = (key, fb, amount, act) =>
            {
                string f = SvcSay(key, tone, fb, false);
                rows.Add(Row(SvcFill(ContextualResponses.RowText(f), tone, amount, null), false, () => act(With(frags, f))));
            };
            if (gold >= price) add("Peek:Haggle:Exact", PeekHaggleExactFb, price, fr => PeekHaggleExact(c, fr, price));
            if (gold >= more && more > price) add("Peek:Haggle:More", PeekHaggleMoreFb, more, fr => PayPeek(c, fr, more, price, true));
            if (gold >= less && less < price) add("Peek:Haggle:Less", PeekHaggleLessFb, less, fr => PayPeek(c, fr, less, price, true));
            add("Peek:Haggle:No", PeekHaggleNoFb, -1, fr => PayPeek(c, fr, 0, price, true));
            ServiceStep(lay, rows, frags, null, () => { Peek.NoteEnd(c, 1); lay.ClearResponseRows(); });
            ConversationLayout.GoldHud = true;
            peekPayMarker = rows.Count > 0 ? rows[0] : null; peekPayPrice = price;   // v0.85.10: fists here = a threat
        }

        // The first price after all: maybe "the rate has gone up" (then the normal price menu at the new price, no second haggle).
        void PeekHaggleExact(SocialContext c, List<string> frags, int price)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || c == null) return;
            int tone = lay.ToneIndex();
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Price", price }, { "Haggled", 1 } };
            float chance = Web.Sum("PeekRateUp", c, 0f, Web.NoBuiltIn, v, null, tone);
            float roll = SocialActs.Roll(c, "peekrateup");
            if (roll < chance)
            {
                int np = Mathf.Max(price + 1, Mathf.RoundToInt(Web.Sum("PeekRateUpPrice", c, price * 1.25f, Web.NoBuiltIn, v, null, tone)));
                Debug.Log(string.Format("[ConversationMode] Peek: rate went up, {0} -> {1} gold.", price, np));
                string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, price, null);
                string line = Peek.Line(c, "Oh no, the rate's gone up. %gold now.", "Peek:RateUp:" + Peek.Mood(), "Peek:RateUp");
                peekRateUp = true;
                PeekSpeak(said, SvcFill(line, tone, np, null), () => OpenPeekPay(c, np));
                return;
            }
            PayPeek(c, frags, price, price, true);
        }

        // v0.85.8 (user 06:07): the services step on screen when the Lower comes up is rebuilt without the peek row
        // (back to the main menu when it was the only row).
        internal ConversationLayout.ResponseRow peekRowShown;
        internal void PeekRowHide()
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || peekRowShown == null || !lay.HasRow(peekRowShown)) { peekRowShown = null; return; }
            peekRowShown = null;
            Log("Peek: the Lower came up, the services step is rebuilt without the peek row.");
            lay.ClearResponseRows();
            OpenServices();
        }

        // v0.85.8 (user 06:07): paying after a bust counts as a peek: the fee or fine demanded for a look (paid or haggled down)
        // and the Second chances bribe for a look ("pay for the privilege of looking"). Same rules as the request: adults only,
        // Lower art needed, no other moment running. Call it after the Second chances step closed.
        internal bool PeekAfterPaidLook(SocialContext c, int amount, string why)
        {
            if (!Peek.Enabled || !Social.Enabled || c == null || c.Npc == null || !ReferenceEquals(c, Social.Current)) return false;
            if (Web.IsChild(c) || NpcAge.Stage(c) == "Child" || Moments.Running || !SocialDp.Available) return false;
            bool art = false;
            try { art = PeekLowerArt(); } catch { }
            if (!art) { Log("Peek: paid look ({0}) but no Lower art; no peek.", why); return false; }
            Log("Peek: paid look after a bust ({0}, {1} gold) starts the peek.", why, amount);
            StartPeek(c, "Paid", false, amount, amount);
            return true;
        }

        // ---- v0.85.10 (user 06:11): raising the fists while the NPC waits for the peek price = an intimidation attempt ----
        // SocialActs.Intimidate with the threat Strength (all its Web rows: IntimidatePower, ThreatMeansPower, Courage,
        // IntimidateChance, IntimidateBrave), then Web [First:PeekThreatOutcome] (Choice = Success|Fail|Brave):
        // Yield = shows for free (tag "Threat"), Discount = a lower price ([Sum:PeekThreatDiscount]) and the price menu again,
        // Refuse = no peek (refused memory), Escalate = [First:PeekThreatEscalate] HitBack|ThrowOut|Guards|Retaliate (the punch
        // reactions). NPC lines [Peek:Threat:<Outcome>(:<Escalation>)(:Mood)] (%gold). Fists stay up after Refuse/Escalate, so
        // the punch and the lowered-fists apology work as always. Adults only (code).
        internal ConversationLayout.ResponseRow peekPayMarker;
        internal int peekPayPrice;

        internal bool PeekPriceOnScreen(SocialContext c)
        {
            ConversationLayout lay = CurrentLayout();
            return Peek.Enabled && c != null && c.Npc != null && ReferenceEquals(c, Social.Current) && lay != null && peekPayMarker != null
                && lay.HasRow(peekPayMarker) && !Web.IsChild(c) && NpcAge.Stage(c) != "Child" && !Moments.Running;
        }

        static readonly Dictionary<string, string> PeekThreatFb = new Dictionary<string, string>
        {
            { "Yield", "Alright, alright! Put those down. Just... look, then." },
            { "Discount", "Easy! Fine... %gold, then. Not a coin less." },
            { "Refuse", "Swing if you like. You're still not getting a look." },
            { "Escalate", "You raise your fists at me? Wrong move." },
        };

        // From OnFistsRaised (the reaction a beat later). true = handled here (no normal fists reaction).
        internal bool PeekThreatStart(SocialContext c)
        {
            if (!PeekPriceOnScreen(c)) return false;
            ConversationLayout lay = CurrentLayout();
            int price = peekPayPrice;
            peekPayMarker = null;
            lay.ClearResponseRows();
            ConversationLayout.GoldHud = false;
            c.FistsRaised = true;
            float delay = 0.6f;
            try { delay = Web.Sum("FistsReactDelay", c, 0f, Web.NoBuiltIn, null, -1, "PeekThreat"); } catch { }
            Log("Peek: fists raised at the price ({0} gold) = an intimidation attempt.", price);
            QueueReaction(delay, speak => PeekThreat(c, price, speak));
            return true;
        }

        void PeekThreat(SocialContext c, int price, bool speak)
        {
            if (c == null || c.Npc == null || Web.IsChild(c)) return;
            string result = SocialActs.Intimidate(c, "Strength");
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            v["Price"] = price; v["Roll"] = SocialActs.Roll(c, "peekthreat");
            v["Inside"] = GameManager.Instance.PlayerEnterExit.IsPlayerInsideBuilding ? 1f : 0f;
            string outcome = Web.FirstWord("PeekThreatOutcome", c, result == "Success" ? "Yield" : result == "Brave" ? "Escalate" : "Refuse", null, -1, result, v) ?? "Refuse";
            string esc = outcome == "Escalate" ? (Web.FirstWord("PeekThreatEscalate", c, "Retaliate", null, -1, result, v) ?? "Retaliate") : null;
            int newPrice = price;
            if (outcome == "Discount")
            {
                float f = Mathf.Clamp(Web.Sum("PeekThreatDiscount", c, 0.5f, Web.NoBuiltIn, v, null, -1, result), 0.1f, 1f);
                newPrice = Mathf.Max(1, Mathf.RoundToInt(price * f));
                if (newPrice >= price || PlayerGold() < newPrice) outcome = "Yield";   // nothing to knock off / can't pay it: gives in
            }
            Log("Peek threat: intimidation {0} -> {1}{2}{3}.", result, outcome, esc != null ? " (" + esc + ")" : "", outcome == "Discount" ? ", price " + price + " -> " + newPrice : "");
            NpcDisposition.Change(c, "PeekThreat", 1, "raised fists over the peek price", v);
            string mood = Peek.Mood();
            var keys = new List<string>();
            if (esc != null) { keys.Add("Peek:Threat:Escalate:" + esc + ":" + mood); keys.Add("Peek:Threat:Escalate:" + esc); }
            keys.Add("Peek:Threat:" + outcome + ":" + mood); keys.Add("Peek:Threat:" + outcome);
            string fb; PeekThreatFb.TryGetValue(outcome, out fb);
            string line = SvcFill(ContextualResponses.FindKeys(c, keys, fb) ?? fb, CurTone(), newPrice, null);
            if (!speak) line = null;
            switch (outcome)
            {
                case "Yield":
                    c.FistsRaised = false;   // the threat is over: putting them down is no fresh insult
                    c.FistsReaction = "Nervous";
                    if (line != null) PeekSpeak(null, line, () => StartPeek(c, "Threat", false, 0, price));
                    return;
                case "Discount":
                    c.FistsRaised = false;
                    c.FistsReaction = "Nervous";
                    peekDiscountCtx = c;   // v0.86.0: a punch now may frighten them into showing (PeekPunchYield)
                    if (line != null) PeekSpeak(null, line, () => OpenPeekPay(c, newPrice));
                    return;
                case "Escalate":
                    Peek.NoteEnd(c, 1);
                    c.FistsReaction = esc == "HitBack" || esc == "Retaliate" ? "Challenge" : "Wary";
                    PunchReact(c, esc, line, speak, null, mood);
                    return;
                default:
                    Peek.NoteEnd(c, 1);
                    Peek.NoteRefused(c);
                    c.FistsReaction = "Wary";
                    if (line != null) PeekSpeak(null, line, null);
                    return;
            }
        }

        // ---- v0.86.0 (user 06:18): the NPC knocked the price down after raised fists, and the player PUNCHES anyway ----
        // A landed punch while that discounted price step is still on screen: Web [First:PeekPunchOutcome] (Choice = the
        // punch strength Weak|Solid|Hard, own numbers Roll, Power) Peek = frightened into showing (moment tag "Punched",
        // opening line [Peek:Punch:Yield(:Mood)]) | Normal = the usual punch reaction. The punch's own consequences stay
        // either way (opinion "PunchScared", events, witnesses, gossip, memory); only the reaction act is replaced.
        internal SocialContext peekDiscountCtx;

        internal bool PeekPunchYield(SocialContext c, string strength, Dictionary<string, float> v)
        {
            if (c == null || !ReferenceEquals(c, peekDiscountCtx) || !PeekPriceOnScreen(c)) return false;
            string o = Web.FirstWord("PeekPunchOutcome", c, "Normal", null, -1, strength, v) ?? "Normal";
            Log("Peek: punched after the discount ({0}) -> {1}.", strength, o);
            if (o != "Peek") return false;
            peekDiscountCtx = null;
            return true;
        }

        void PeekPunchShow(SocialContext c, bool speak)
        {
            if (c == null || !ReferenceEquals(c, Social.Current) || Web.IsChild(c)) return;
            int price = peekPayPrice;
            peekPayMarker = null;
            ConversationLayout lay = CurrentLayout();
            if (lay != null) lay.ClearResponseRows();
            ConversationLayout.GoldHud = false;
            c.FistsRaised = false;
            if (!speak) return;
            string mood = Peek.Mood();
            string line = SvcFill(Peek.Line(c, "Stop! Stop... alright. Look, then. Just look.", "Peek:Punch:Yield:" + mood, "Peek:Punch:Yield"), CurTone(), price, null);
            PeekSpeak(null, line, () => StartPeek(c, "Punched", false, 0, price));
        }

        void StartPeek(SocialContext c, string tag, bool delighted, int paid, int price)
        {
            if (activeWindow == null || c == null || c.Npc == null || !ReferenceEquals(c, Social.Current) || Web.IsChild(c)) return;
            Peek.showCtx = c; Peek.showTag = tag; Peek.showDelighted = delighted; Peek.showAng = false; Peek.showPaid = paid; Peek.showPrice = price;
            c.Npc.EyesUp = false;
            c.Tolerated = true;
            if (!Moments.Start(c, Peek.Def(this), tag)) { Peek.showCtx = null; return; }
            if (delighted) Face.Request("PeekDelighted", "Hap", 0f, "peek, delighted");
            if (tag != "Threat" && tag != "Punched")   // v0.99.27: never after a forced peek
                TouchInviteQueue(c, "Peek:Start", new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Delighted", delighted ? 1f : 0f } });
            // v0.92.0 Lower pose: Show only by consent (skin rule); a forced peek (threat / punch) stays Normal
            LowerPose.Peek(c, "Peek:" + tag, delighted, tag == "Threat" || tag == "Punched", tag == "Paid");
            if (!PeekPan(true)) { Moments.Stop("NoLower"); return; }
            // v0.85.3 (user 05:30): the peek starts in View mode (the other modes stay pressable); it ends back in Talk
            try { ConversationLayout lay = CurrentLayout(); if (lay != null && ConversationLayout.ModeStripOn) lay.SetMode(1); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Peek view mode: " + e.Message); }
        }

        // The view to the Lower (true) or back to the Upper (false): the portrait-look flick's pan, with no stare check.
        internal bool PeekPan(bool toLower)
        {
            SocialContext c = Social.Current;
            if (activeWindow == null) return false;
            bool lower = ConversationLayout.PortraitIsLower;
            if (toLower)
            {
                if (c != null && c.Lower) return true;
                if (!SocialDp.Available || (c != null && Web.IsChild(c)) || !LowerArtForThisNpc()) return false;
                ResetLook("switch");
                if (RequestLookPan(true)) return true;
                LookBackDown();
                return true;
            }
            if (!lower && (c == null || !c.Lower) && !LookTransformActive) return true;   // v0.94.0: a zoomed / panned Upper view comes home too
            ResetLook("switch");
            if (!RequestLookPan(false)) LookBackUp();
            return true;
        }

        // v0.94.0: after a peek, the view goes back to the plain Upper framing (no look zoom / pan left over), unless a bust
        // or eyes-up pan already owns the camera.
        internal void PeekViewHome(string why)
        {
            if (activeWindow == null || EyesUpBusy || BustSequenceActive) return;
            bool lower = ConversationLayout.PortraitIsLower;
            if (!lower && !LookTransformActive && switchT < 0f) return;
            Debug.Log(LogTag + "Portrait look: view back to the Upper portrait (" + why + (lower ? ", was Lower" : ", look zoom " + lookZ.ToString("0.00")) + ").");
            PeekPan(false);
        }
    }
}
