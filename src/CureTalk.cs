// Conversation Mode v0.91.0: Cure Disease inside the conversation (user go 2026-12-21 16:26 UTC on NPC Writer 2's card,
// "New in-talk cure + lines"; facts research/healers-and-curing.md, vanilla DaggerfallGuildServiceCureDisease v1.1.1).
//
//   1. The row stays "Could you..." > "cure what ails me?" ([Service:CureDisease:<Tone>]). Pre-checks before the healer agrees:
//      the grudge; nothing curable -> [Service:Cure:NoDisease], or when only poison / turned vampirism / lycanthropy is there
//      [Service:Cure:CantCure:<Poison|Vampire|Werebeast>] (temples cure none of them, as in the game).
//   2. Free: [Sum:CureFree] >= 1 (the game's own free days South Winds Prayer, First and Second Harvest are rows there):
//      cured at once, [Service:Cure:HolidayFree] on those days, else [Service:Cure:Cured].
//   3. Otherwise the game's own price (250 per disease, a vampire/were infection counts as one; Arkay's rank discount; temple
//      quality and region; halved on the North Winds Festival; the player's bargaining) x [Sum:CurePriceScale] (0.3..3),
//      [First:CurePriceBand] Deal|Fair|Steep, [Sum:CureRefuse] >= 1 = [Service:Cure:Refuse] (raised fists after it = a threat).
//      Not enough gold: [Service:Cure:NoGold] (%gold).
//   4. Quote [Service:Cure:Quote:Holiday:<Mood>] (North Winds) > [Service:Cure:Quote:<Band>:<Mood>] > [Service:Cure:Quote:<Mood>]
//      > [Service:Cure:Quote] (%gold); rows [Service:Cure:Accept|Decline:<Tone>] (CureAskLines.txt); gold shown (rule 26);
//      raised fists = FistsDeal "Cure" (rule 27). Accept: gold taken, every disease and the infection cured (the game's own
//      CureAllDiseases), "Paid N gold", [Service:Cure:Cured]. Decline: [Service:Cure:Declined].
//   5. An outsider to this temple may hear [Service:Cure:JoinHint] once per NPC (per session) after a cure or NoGold
//      ([Sum:CureJoinHint] = chance).
//   6. Temple members' free healing (the game does it in the guild popup's OnPush, before the talk opens): CM restores the health
//      itself just before, so the game's "You are healed." box never shows, and takes the game's attribute-reset Yes/No box off
//      the stack. The NPC adds [Service:Cure:FreeHeal] after the greeting (+ [Service:Cure:AttrReset:Ask] when attributes are
//      damaged), the meta feed says "Health restored"; the services menu gets "restore what I've lost?" ([Service:AttrReset:<Tone>])
//      -> [Service:Cure:AttrReset:Done] + the game's CureAllAttributes.
// Every NPC key above tries "<key>:<Mood>" before "<key>", each with the usual variant sections; the TempleMember step
// (Member | Outsider, Social.VariantSteps, Web [List:LineVariants]) lets lines differ for the temple's own members.
// Old path (the game's box answered in the talk) when another mod replaced the cure window or registered its own service.
// Lines: CureLines.txt (NPC), CureAskLines.txt (player). Setting Immersive > CureInTalk.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.MagicAndEffects;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility;
using DaggerfallWorkshop.Game.Formulas;

namespace ConversationMode
{
    public static class CureTalk
    {
        public static bool Enabled = true;   // setting Immersive > CureInTalk

        // once per NPC per session: the join hint (memory only, cleared with the save)
        internal static readonly HashSet<string> hinted = new HashSet<string>();
        public static void Reset() { hinted.Clear(); healAt = -1f; healPending = false; attrPopup = null; }

        // free healing at the popup (6)
        static bool healPending;          // health restored by CM for this popup; the NPC says so after the greeting
        static float healAt = -1f;
        static bool attrExpected;
        internal static DaggerfallGuildServicePopupWindow attrPopup;   // the popup whose attribute box CM took over
        internal static bool MetaPending;

        // The player's curable count, as the game counts it (diseases + a vampire/were infection that hasn't turned yet).
        public static int Curable(out bool infection)
        {
            infection = false;
            try
            {
                int n = GameManager.Instance.PlayerEffectManager.DiseaseCount;
                if (GameManager.Instance.PlayerEntity.TimeToBecomeVampireOrWerebeast != 0) { n++; infection = true; }
                return n;
            }
            catch { return 0; }
        }

        // What a temple can't cure, when that is all there is: Poison | Vampire | Werebeast | null.
        public static string Uncurable()
        {
            try
            {
                EntityEffectManager m = GameManager.Instance.PlayerEffectManager;
                if (m.HasVampirism()) return "Vampire";
                if (m.HasLycanthropy()) return "Werebeast";
                if (m.PoisonCount > 0) return "Poison";
            }
            catch { }
            return null;
        }

        // The game's free (South Winds Prayer, First/Second Harvest) and half-price (North Winds Festival) days, here and now.
        public static void HolidayFlags(out bool free, out bool half)
        {
            free = half = false;
            try
            {
                uint minutes = DaggerfallUnity.Instance.WorldTime.DaggerfallDateTime.ToClassicDaggerfallTime();
                int id = FormulaHelper.GetHolidayId(minutes, GameManager.Instance.PlayerGPS.CurrentRegionIndex);
                free = id == (int)DFLocation.Holidays.South_Winds_Prayer || id == (int)DFLocation.Holidays.First_Harvest || id == (int)DFLocation.Holidays.Second_Harvest;
                half = id == (int)DFLocation.Holidays.North_Winds_Festival;
            }
            catch { }
        }

        // The game's own price (DaggerfallGuildServiceCureDisease.CureDiseaseService), before CM's scale.
        public static int GamePrice(IGuild guild, int count, bool half)
        {
            int cost = 250 * Mathf.Max(1, count);
            try { if (guild != null) cost = guild.ReducedCureCost(cost); } catch { }
            int quality = 10;
            try { quality = GameManager.Instance.PlayerEnterExit.BuildingDiscoveryData.quality; } catch { }
            try { cost = FormulaHelper.CalculateCost(cost, quality); } catch { }
            if (half) cost /= 2;
            try { cost = FormulaHelper.CalculateTradePrice(cost, quality, false); } catch { }
            return Mathf.Max(1, cost);
        }

        public static Dictionary<string, float> Vars(SocialContext c, int tone, int gamePrice, int count, bool infection, IGuild guild, bool freeDay, bool halfDay)
        {
            bool member = false; int rank = -1, rep = 0;
            try { if (guild != null) { member = guild.IsMember(); rank = member ? guild.Rank : -1; rep = GameManager.Instance.PlayerEntity.FactionData.GetReputation(guild.GetFactionId()); } } catch { }
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
            {
                { "Price", gamePrice }, { "Diseases", count }, { "Infection", infection ? 1 : 0 }, { "Member", member ? 1 : 0 }, { "Rank", rank },
                { "TempleRep", rep }, { "FreeHoliday", freeDay ? 1 : 0 }, { "HalfHoliday", halfDay ? 1 : 0 }, { "Prejudice", 1 },
                { "Cowed", ConversationModeMain.Cowed(c) ? 1 : 0 },
            };
            try { v["Level"] = GameManager.Instance.PlayerEntity.Level; } catch { v["Level"] = 1; }
            try { if (c != null) v["Prejudice"] = Prejudice.Enabled ? Prejudice.Level(c, tone) : 1; } catch { }
            string un = Uncurable();
            v["Vampire"] = un == "Vampire" ? 1 : 0; v["Werebeast"] = un == "Werebeast" ? 1 : 0;
            try { v["Poisoned"] = GameManager.Instance.PlayerEffectManager.PoisonCount > 0 ? 1 : 0; } catch { v["Poisoned"] = 0; }
            return v;
        }

        public static int Quote(SocialContext c, int tone, Dictionary<string, float> v, out bool free, out float scale, out string band, out bool refuse)
        {
            int gamePrice = Mathf.RoundToInt(v["Price"]);
            free = c != null && Web.Sum("CureFree", c, 0f, Web.NoBuiltIn, v, null, tone, "Cure") >= 1f;
            scale = c != null ? Web.Sum("CurePriceScale", c, 1f, Web.NoBuiltIn, v, null, tone, "Cure") : 1f;
            scale = Mathf.Clamp(scale, 0.3f, 3f);
            v["Scale"] = scale;
            band = c != null ? (Web.FirstWord("CurePriceBand", c, "Fair", null, tone, "Cure", v) ?? "Fair") : "Fair";
            refuse = !free && c != null && Web.Sum("CureRefuse", c, 0f, Web.NoBuiltIn, v, null, tone, "Cure") >= 1f;
            return Mathf.Max(1, Mathf.RoundToInt(gamePrice * scale));
        }

        static Type ReplacedBy()
        {
            try
            {
                FieldInfo f = typeof(UIWindowFactory).GetField("uiWindowImplementations", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var d = f != null ? f.GetValue(null) as Dictionary<UIWindowType, Type> : null;
                Type t;
                if (d == null || !d.TryGetValue(UIWindowType.GuildServiceCureDisease, out t) || t == null) return null;
                return t != typeof(DaggerfallGuildServiceCureDisease) ? t : null;
            }
            catch { return null; }
        }
        public static bool WindowReplaced() { return ReplacedBy() != null; }

        static IGuild PopupGuild(DaggerfallPopupWindow popup)
        {
            if (popup == null) return null;
            FieldInfo gf = ConversationModeMain.FieldOf(popup.GetType(), "guild");
            return gf != null ? gf.GetValue(popup) as IGuild : null;
        }

        static bool PopupIsTemple(DaggerfallPopupWindow popup, out IGuild guild)
        {
            guild = PopupGuild(popup);
            return guild is Temple;
        }

        // ---- (6) the guild popup's OnPush (Harmony prefix / postfix) ----
        internal static void BeforePopupPush(DaggerfallGuildServicePopupWindow popup)
        {
            attrExpected = false;
            if (!Enabled || !ConversationModeMain.ServicesAbsorbed()) return;
            IGuild guild;
            if (!PopupIsTemple(popup, out guild) || !guild.FreeHealing()) return;
            PlayerEntity pe = GameManager.Instance.PlayerEntity;
            if (pe.CurrentHealth < pe.MaxHealth)
            {
                pe.SetHealth(pe.MaxHealth);   // the game's box ("You are healed.") is skipped: its check sees full health
                healPending = true; healAt = Time.realtimeSinceStartup; MetaPending = true;
                ConversationModeMain.LogS("Cure: temple member's free healing done by CM before the popup (the game's box skipped).");
            }
            try
            {
                EntityEffectManager m = pe.EntityBehaviour.GetComponent<EntityEffectManager>();
                attrExpected = m != null && m.HasDamagedAttributes();
            }
            catch { }
        }

        internal static void AfterPopupPush(DaggerfallGuildServicePopupWindow popup)
        {
            if (!attrExpected) return;
            attrExpected = false;
            if (ConversationModeMain.DropAttrBox(popup))
            {
                attrPopup = popup;
                if (healAt < 0f || Time.realtimeSinceStartup - healAt > 5f) healAt = Time.realtimeSinceStartup;
                ConversationModeMain.LogS("Cure: the game's attribute-reset box taken off; offered in the talk.");
            }
        }

        // The attribute row is offered while this popup is the service popup and attributes are still damaged.
        public static bool AttrRowWanted(DaggerfallPopupWindow servicePopup)
        {
            if (!Enabled || servicePopup == null || !ReferenceEquals(servicePopup, attrPopup)) return false;
            try
            {
                EntityEffectManager m = GameManager.Instance.PlayerEntity.EntityBehaviour.GetComponent<EntityEffectManager>();
                return m != null && m.HasDamagedAttributes();
            }
            catch { return false; }
        }

        // From FlavourGreeting: the free healing line (and the attribute offer) after the greeting, within 10 s of the popup.
        internal static string GreetAdd(TalkManager tm, string g)
        {
            if (string.IsNullOrEmpty(g) || healAt < 0f) return g;
            bool fresh = Time.realtimeSinceStartup - healAt < 10f;
            bool heal = healPending, attr = attrPopup != null && fresh;
            healPending = false;
            healAt = -1f;
            if (!fresh || (!heal && !attr)) return g;
            try
            {
                SocialContext c = Prejudice.Context(tm);
                int mood;
                ConversationModeMain.Disposition(out mood);
                string m = Face.LineMood(mood);
                string add = "";
                if (heal) add = Line(c, "FreeHeal", m, FreeHealFb);
                if (attr) add = (add + " " + Line(c, "AttrReset:Ask", m, AttrAskFb)).Trim();
                return string.IsNullOrEmpty(add) ? g : g + " " + add;
            }
            catch { return g; }
        }

        static readonly string FreeHealFb = "There. Your wounds are mended, as is your right in this temple.";
        static readonly string AttrAskFb = "Something still saps your strength. Ask, and I'll set it right.";

        // NPC line: extra keys first, then "Service:Cure:<part>:<mood>", then "Service:Cure:<part>"; each with its variants.
        internal static string Line(SocialContext c, string part, string mood, string fb, params string[] extra)
        {
            var keys = new List<string>();
            if (extra != null) foreach (string k in extra) if (!string.IsNullOrEmpty(k)) keys.Add(k);
            keys.Add("Service:Cure:" + part + ":" + mood);
            keys.Add("Service:Cure:" + part);
            string s = c != null ? ContextualResponses.FindKeys(c, keys, fb) : fb;
            return string.IsNullOrEmpty(s) ? fb : s;
        }

        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                foreach (string t in new[] { "Sum:CureFree", "Sum:CurePriceScale", "First:CurePriceBand", "Sum:CureRefuse", "Sum:CureJoinHint" })
                    if (!Web.HasTable(t.Split(':')[0], t.Split(':')[1])) bad.Add("no " + t);
                SocialContext c = Social.Current;
                if (c != null)
                {
                    var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Price", 300 }, { "Diseases", 1 }, { "Infection", 0 }, { "Member", 0 }, { "Rank", -1 }, { "TempleRep", 0 },
                        { "FreeHoliday", 1 }, { "HalfHoliday", 0 }, { "Prejudice", 1 }, { "Cowed", 0 }, { "Level", 5 }, { "Vampire", 0 }, { "Werebeast", 0 }, { "Poisoned", 0 },
                    };
                    bool free, refuse; float scale; string band;
                    Quote(c, 1, v, out free, out scale, out band, out refuse);
                    if (!free) bad.Add("free holiday not free");
                    v["FreeHoliday"] = 0;
                    int q = Quote(c, 1, v, out free, out scale, out band, out refuse);
                    if (free) bad.Add("paid day free");
                    if (scale < 0.3f || scale > 3f || q < 1) bad.Add("scale " + scale);
                    if (band != "Deal" && band != "Fair" && band != "Steep") bad.Add("band " + band);
                }
                List<string> steps = Web.ListOnly("LineVariants", c);
                if (steps != null && !steps.Exists(s => s.TrimEnd('!') == "TempleMember")) bad.Add("no TempleMember step");
            }
            catch (Exception e) { bad.Add("exception " + e.GetType().Name + " " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(",", bad.ToArray());
        }
    }

    public partial class ConversationModeMain
    {
        static readonly string[] CureAcceptFb = { "That seems fair. Please, go ahead.", "That's fair. Go ahead.", "Fine. Get on with it." };
        static readonly string[] CureDeclineFb = { "I'm afraid I can't spare that much.", "That's too much for me.", "Too much. Forget it." };
        static readonly string[] AttrRowFb = { "restore what my ailments have taken from me?", "restore what I've lost?", "restore what I've lost." };
        static readonly Dictionary<string, string> CureFb = new Dictionary<string, string>
        {
            { "NoDisease", "You carry no sickness that I can see. Go in health." },
            { "CantCure:Poison", "That is poison, not sickness. Our rites can't draw it out; find a potion or a spell for that." },
            { "CantCure:Vampire", "What you carry is past any cure this temple can give." },
            { "CantCure:Werebeast", "The beast's blood is in you now. No prayer of ours will lift it." },
            { "HolidayFree", "On this holy day the cure is given freely. Be well." },
            { "Quote", "Curing you will cost %gold." },
            { "NoGold", "The cure costs %gold, and you haven't enough." },
            { "Refuse", "Not when you ask like that. Find another healer." },
            { "Cured", "It is done. The sickness has left you." },
            { "Declined", "As you wish. Don't wait too long." },
            { "JoinHint", "Those who serve this temple are healed here freely. Think on it." },
            { "AttrReset:Done", "There. You are yourself again." },
        };

        // Lets CureTalk read popup fields / log / see the setting without new public surface elsewhere.
        internal static FieldInfo FieldOf(Type t, string name) { return FindField(t, name); }
        internal static void LogS(string msg) { if (Instance != null) Instance.Log("{0}", msg); }
        internal static bool ServicesAbsorbed() { return Instance != null && Instance.absorbServices; }

        // The game's attribute-reset Yes/No box, pushed in the popup's OnPush: off the stack (true = found).
        internal static bool DropAttrBox(DaggerfallPopupWindow popup)
        {
            List<IUserInterfaceWindow> l = StackList();
            if (l == null) return false;
            int pi = l.IndexOf(popup);
            for (int i = l.Count - 1; i > pi && i >= 0; i--)
            {
                DaggerfallMessageBox mb = l[i] as DaggerfallMessageBox;
                if (mb == null) continue;
                int yes = 0;
                try { foreach (Button b in GetBoxButtons(mb)) if (b != null && b.Tag is DaggerfallMessageBox.MessageBoxButtons) yes++; } catch { }
                if (yes < 2) continue;   // the rank promotion box has no buttons: left alone
                l.RemoveAt(i);
                return SetStack(l);
            }
            return false;
        }

        // From TickServices while a talk is open: the factual meta line for the free healing.
        void TickCure()
        {
            if (!CureTalk.MetaPending || CurrentLayout() == null) return;
            CureTalk.MetaPending = false;
            ConversationLayout.Meta("Health restored", ConversationLayout.MetaInfo);
        }

        class CureInfo { public IGuild Guild; }

        CureInfo CureFor(ServiceEntry entry)
        {
            if (!CureTalk.Enabled || entry == null || entry.Kind != "CureDisease" || entry.Button == null) return null;
            try
            {
                DaggerfallGuildServicePopupWindow gp = servicePopup as DaggerfallGuildServicePopupWindow;
                if (gp == null) return null;
                FieldInfo bf = FindField(gp.GetType(), "serviceButton");
                if (bf == null || !ReferenceEquals(bf.GetValue(gp), entry.Button)) return null;
                FieldInfo sf = FindField(gp.GetType(), "service"), gf = FindField(gp.GetType(), "guild");
                if (sf == null || gf == null || (GuildServices)sf.GetValue(gp) != GuildServices.CureDisease) return null;
                Services.CustomGuildService custom;
                if (Services.GetCustomGuildService((int)GuildServices.CureDisease, out custom)) { Log("Cure: another mod runs the cure service; old path."); return null; }
                if (CureTalk.WindowReplaced()) { Log("Cure: another mod replaced the cure window; old path."); return null; }
                IGuild guild = gf.GetValue(gp) as IGuild;
                if (guild == null) return null;
                return new CureInfo { Guild = guild };
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Cure: read failed: " + ex.Message); return null; }
        }

        // From OpenServices: the cure row (null = the old one-step row).
        ConversationLayout.ResponseRow CureRow(ServiceEntry entry, List<string> frags, int tone)
        {
            if (CureFor(entry) == null) return null;
            string frag = SvcSay("Service:CureDisease", tone, SvcRows["CureDisease"], false);
            return Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, entry), false, () => CureAsk(entry, With(frags, frag), false));
        }

        // From OpenServices: the attribute reset row after the free healing (6).
        ConversationLayout.ResponseRow AttrRow(List<string> frags, int tone)
        {
            if (!CureTalk.AttrRowWanted(servicePopup)) return null;
            string frag = SvcSay("Service:AttrReset", tone, AttrRowFb, false);
            return Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, null), false, () => AttrReset(With(frags, frag)));
        }

        string CureLine(string part, string mood, int gold, int tone, ServiceEntry entry, params string[] extra)
        {
            string fb;
            if (!CureFb.TryGetValue(part, out fb)) fb = CureFb["Cured"];
            return SvcFill(CureTalk.Line(Social.Current, part, mood, fb, extra), tone, gold, entry);
        }

        void SayCure(string line, Action done = null) { SayLines(SplitSpeech(line), done); }

        void CureAsk(ServiceEntry entry, List<string> frags, bool forced)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || entry == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, entry);
            lay.ClearResponseRows();
            entry.SaidAs = said;
            if (!forced) lay.AddPlayerLine(said);
            string mood = SvcMood();
            SocialContext c = Social.Current;
            if (SvcGrudge() && !forced) { SayGrudgeRefusal(entry, tone, mood); return; }
            CureInfo info = CureFor(entry);
            if (info == null || (c != null && Web.IsChild(c)))
            {
                Log("Cure: the healer's window is gone; old path.");
                SayLines(SplitSpeech(SvcFill(SvcReply("Service:Reply:CureDisease:" + mood, "Service:Reply:" + mood, SvcReplyBuiltIn[mood]), tone, -1, entry)), () => RunService(entry));
                return;
            }
            bool infection;
            int count = CureTalk.Curable(out infection);
            if (count <= 0)
            {
                string un = CureTalk.Uncurable();
                Log("Cure: nothing curable ({0}).", un ?? "healthy");
                SayCure(un != null ? CureLine("CantCure:" + un, mood, -1, tone, entry) : CureLine("NoDisease", mood, -1, tone, entry));
                return;
            }
            bool freeDay, halfDay;
            CureTalk.HolidayFlags(out freeDay, out halfDay);
            int gamePrice = CureTalk.GamePrice(info.Guild, count, halfDay);
            var v = CureTalk.Vars(c, tone, gamePrice, count, infection, info.Guild, freeDay, halfDay);
            bool free, refuse; float scale; string band;
            int price = CureTalk.Quote(c, tone, v, out free, out scale, out band, out refuse);
            Log("Cure quote: {0} disease(s){1}, game price {2}, scale {3:0.00} -> {4} gold ({5}, {6}){7}{8}.", count, infection ? " incl. infection" : "",
                gamePrice, scale, price, band, mood, free ? ", FREE" + (freeDay ? " (holiday)" : "") : "", refuse ? ", refuses" : "");
            if (free)
            {
                CureNow(entry, 0);
                SayCure(freeDay ? CureLine("HolidayFree", mood, -1, tone, entry) : CureLine("Cured", mood, -1, tone, entry));
                return;
            }
            if (refuse && !forced)
            {
                SayCure(CureLine("Refuse", mood, price, tone, entry));
                NoteDenied(c, "Service", () => CureAsk(entry, frags, true));   // raised fists after it: a win = the quote after all
                return;
            }
            if (GameManager.Instance.PlayerEntity.GetGoldAmount() < price)
            {
                ConversationLayout.GoldHud = true;
                SayCure(CureLine("NoGold", mood, price, tone, entry), () => CureJoinHint(info, mood, tone, entry));
                return;
            }
            string quote = CureLine("Quote", mood, price, tone, entry, halfDay ? "Service:Cure:Quote:Holiday:" + mood : null, "Service:Cure:Quote:" + band + ":" + mood);
            SayCure(quote, () => CureQuoteRows(entry, info, price));
        }

        void CureQuoteRows(ServiceEntry entry, CureInfo info, int price)
        {
            ConversationLayout l2 = CurrentLayout();
            if (l2 == null) return;
            int t = l2.ToneIndex();
            string yes = SvcSayWhole("Service:Cure:Accept", t, CureAcceptFb);
            string no = SvcSayWhole("Service:Cure:Decline", t, CureDeclineFb);
            var rows = new List<ConversationLayout.ResponseRow>
            {
                new ConversationLayout.ResponseRow { Labels = new[] { yes, yes, yes }, Act = () =>
                {
                    l2.ClearResponseRows();
                    l2.AddPlayerLine(SvcFill(yes, t, price, entry));
                    string m2 = SvcMood();
                    if (GameManager.Instance.PlayerEntity.GetGoldAmount() < price) { SayCure(CureLine("NoGold", m2, price, t, entry)); return; }
                    CureNow(entry, price);
                    SayCure(CureLine("Cured", m2, price, t, entry), () => CureJoinHint(info, m2, t, entry));
                } },
                new ConversationLayout.ResponseRow { Labels = new[] { no, no, no }, Act = () =>
                {
                    l2.ClearResponseRows();
                    l2.AddPlayerLine(SvcFill(no, t, price, entry));
                    Log("Cure quote declined ({0} gold).", price);
                    SayCure(CureLine("Declined", SvcMood(), price, t, entry));
                } },
            };
            l2.SetResponseRows(rows, true, null, null);
            l2.ServiceRows = true;
            ConversationLayout.GoldHud = true;   // rule 26: gold shown on every transaction
            // rule 27: raised fists here = a threat (cured for nothing, or this quote again at a lower price)
            MarkFistsDeal("Cure", rows, price, () =>
            {
                CureNow(entry, 0);
                SayCure(CureLine("Cured", SvcMood(), -1, CurTone(), entry));
            }, p => CureQuoteRows(entry, info, p));
        }

        // The cure itself, as the game does it (CureAllDiseases + the vampire/were infection cleared).
        void CureNow(ServiceEntry entry, int price)
        {
            PlayerEntity pe = GameManager.Instance.PlayerEntity;
            int before = pe.GetGoldAmount();
            if (CMTest.Block("Cure", "CureDisease")) { Log("Cure: sandbox, the cure is recorded, not run."); }
            else
            {
                if (price > 0) pe.DeductGoldAmount(price);
                GameManager.Instance.PlayerEffectManager.CureAllDiseases();
                pe.TimeToBecomeVampireOrWerebeast = 0;
            }
            AboutTalk.NoteService(entry != null ? entry.Label : "Cure Disease");
            if (price > 0) ConversationLayout.Meta("Paid " + price + " gold", ConversationLayout.MetaGold);
            Log("Cure: done, {0} gold (gold {1} -> {2}).", price, before, pe.GetGoldAmount());
        }

        // (5) once per NPC per session, an outsider may hear that members are healed for free.
        void CureJoinHint(CureInfo info, string mood, int tone, ServiceEntry entry)
        {
            SocialContext c = Social.Current;
            if (c == null || c.Npc == null || info == null || info.Guild == null) return;
            try { if (info.Guild.IsMember()) return; } catch { return; }
            string k = c.Npc.Key;
            if (string.IsNullOrEmpty(k) || CureTalk.hinted.Contains(k)) return;
            float chance = Web.Sum("CureJoinHint", c, 0f, Web.NoBuiltIn, null, null, tone, "Cure");
            if (chance <= 0f || UnityEngine.Random.value >= chance) return;
            CureTalk.hinted.Add(k);
            SayCure(CureLine("JoinHint", mood, -1, tone, entry));
        }

        // (6) "Could you..." > "restore what I've lost?": the game's CureAllAttributes (member's free benefit).
        void AttrReset(List<string> frags)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            int tone = lay.ToneIndex();
            lay.ClearResponseRows();
            lay.AddPlayerLine(SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, null));
            string mood = SvcMood();
            if (SvcGrudge()) { SayGrudgeRefusal(new ServiceEntry { Label = "Restore attributes", Kind = "AttrReset" }, tone, mood); return; }
            try
            {
                if (!CMTest.Block("Cure", "AttrReset"))
                {
                    EntityEffectManager m = GameManager.Instance.PlayerEntity.EntityBehaviour.GetComponent<EntityEffectManager>();
                    if (m != null) m.CureAllAttributes();
                }
                CureTalk.attrPopup = null;
                ConversationLayout.Meta("Attributes restored", ConversationLayout.MetaInfo);
                Log("Cure: attributes restored (temple member).");
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Cure: attribute reset failed: " + e.Message); }
            SayCure(CureLine("AttrReset:Done", mood, -1, tone, null));
        }
    }
}
