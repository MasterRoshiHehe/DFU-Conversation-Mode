// Conversation Mode v0.44.0: services in the dialogue (user, 2026-12-17: "integrating the lower buttons for services
// into dialogue"). The NPC's service popup stays hidden; its services are one more sentence path of the one list:
// "Could you..." > "repair my gear?" / "rent me a room for..." > "three nights at 45 gold?". Only what this NPC really
// offers (the popup's own buttons). The NPC answers first (mood, archetype, faction, race... variants), then the
// service window opens. NPCs who dismissed you today or are brushing you off refuse. Lines: ServiceLines.txt
// (keys in dialogue/ContextKeys.md "v0.44 SERVICES"); built-in wording below when the files have nothing.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Formulas;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.Serialization;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Utility;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        // [Polite, Normal, Blunt]. Polite/Normal leads are questions, so their rows end "?"; Blunt rows end ".".
        static readonly string[] SvcLead = { "Would you be so kind as to...", "Could you...", "I want you to..." };
        static readonly Dictionary<string, string[]> SvcRows = new Dictionary<string, string[]>
        {
            { "Food",           new[] { "bring me something to eat and drink?", "get me something to eat and drink?", "get me something to eat and drink." } },
            { "Join",           new[] { "let me join your ranks?", "let me join up?", "sign me up." } },
            { "Repair",         new[] { "see to repairs on my gear?", "repair my gear?", "fix my gear." } },
            { "Sell",           new[] { "look over what I have to sell?", "buy some things off me?", "buy what I'm selling." } },
            { "Buy",            new[] { "show me your wares?", "show me what you have for sale?", "show me your wares." } },
            { "Banking",        new[] { "see to my banking?", "help me with my banking?", "handle my banking." } },
            { "Summon",         new[] { "summon a daedra lord on my behalf?", "summon a daedra for me?", "summon a daedra for me." } },
            { "Training",       new[] { "instruct me in your skills?", "train me?", "train me." } },
            { "Identify",       new[] { "identify an item for me?", "identify something for me?", "identify something for me." } },
            { "Donate",         new[] { "accept a donation?", "take a donation?", "take my donation." } },
            { "CureDisease",    new[] { "cure what ails me?", "cure my sickness?", "cure me." } },
            { "BuyPotions",     new[] { "sell me some potions?", "sell me potions?", "sell me potions." } },
            { "MakePotions",    new[] { "help me brew a potion?", "mix me a potion?", "mix me a potion." } },
            { "BuySpells",      new[] { "teach me some spells?", "sell me spells?", "sell me spells." } },
            { "MakeSpells",     new[] { "help me craft a spell?", "make me a spell?", "make me a spell." } },
            { "BuyMagicItems",  new[] { "show me your enchanted wares?", "sell me magic items?", "sell me magic items." } },
            { "MakeMagicItems", new[] { "enchant an item for me?", "enchant something for me?", "enchant something for me." } },
            { "SellMagicItems", new[] { "buy some enchanted items from me?", "buy my magic items?", "buy my magic items." } },
            { "Teleport",       new[] { "send me somewhere by magic?", "teleport me?", "teleport me." } },
            { "Spymaster",      new[] { "share what your spies have heard?", "tell me what your spies know?", "tell me what your spies know." } },
            { "BuySoulgems",    new[] { "sell me some soul gems?", "sell me soul gems?", "sell me soul gems." } },
            { "ReceiveArmor",   new[] { "grant me the armour my rank allows?", "give me my armour?", "hand over my armour." } },
            { "ReceiveHouse",   new[] { "grant me the house my rank allows?", "give me my house?", "hand over my house." } },
            // v0.48.4 kinds for other mods' services (writer rows in ServiceLines.txt; these are the built-in fallbacks)
            { "LeaveGuild",     new[] { "release me from my membership?", "let me leave the guild?", "let me out of the guild." } },
            { "Commission",     new[] { "take on a piece of work for me?", "take on a piece of work for me?", "take on a piece of work for me." } },
            { "Recharge",       new[] { "recharge an item of mine?", "recharge something for me?", "recharge this." } },
            { "Upgrade",        new[] { "improve some of my gear?", "upgrade my gear?", "upgrade my gear." } },
            { "Travel",         new[] { "arrange passage for me?", "get me passage somewhere?", "get me passage." } },
            { "Hire",           new[] { "find me someone to hire?", "let me hire some help?", "find me a hireling." } },
            { "Heal",           new[] { "tend to my wounds?", "heal me?", "heal me." } },
            { "Bless",          new[] { "give me a blessing?", "bless me?", "bless me." } },
            { "Craft",          new[] { "craft something new for me?", "make me something new?", "make me something new." } },
            { "PayFine",        new[] { "let me settle my fines?", "let me pay off my fines?", "take my fine money." } },
            { "Stable",         new[] { "see to a horse for me?", "sort me out with a horse?", "get me a horse." } },
            { "Custom",         new[] { "let me use your %label service?", "let me use your %label service?", "let me use your %label service." } },
        };
        static readonly string[] SvcRoom = { "let me have a room for...", "rent me a room for...", "give me a room for..." };
        static readonly string[] SvcRoomMore = { "let me keep my room for...", "keep my room for...", "keep my room for..." };
        static readonly int[] RoomDays = { 1, 2, 3, 7, 14 };
        static readonly string[] RoomNew = { "one night", "two nights", "three nights", "a week", "two weeks" };
        static readonly string[] RoomMore = { "one more night", "two more nights", "three more nights", "another week", "another two weeks" };

        static readonly Dictionary<string, string> SvcReplyBuiltIn = new Dictionary<string, string>
        {
            { "Angry", "Fine. Be quick about it." }, { "Neutral", "Very well." }, { "Happy", "Of course, gladly." },
        };
        static readonly Dictionary<string, string> SvcRefuseBuiltIn = new Dictionary<string, string>
        {
            { "Angry", "I'm not doing anything for you today." }, { "Neutral", "Not today. Ask someone else." }, { "Happy", "Not today, I'm afraid." },
        };

        // Kind of a service row, from the popup button and, for "serviceButton", the popup's service value.
        static string ServiceKind(object popup, string buttonField)
        {
            switch (buttonField)
            {
                case "roomButton": return "Room";
                case "foodButton": return "Food";
                case "joinButton": return "Join";
                case "repairButton": return "Repair";
                case "sellButton": return "Sell";
                case "summonButton": return "Summon";
                case "questButton": return "Quest";
            }
            try
            {
                Type t = popup.GetType();
                FieldInfo svcF = FindField(t, "service") ?? FindField(t, "currentService");
                object v = svcF != null ? svcF.GetValue(popup) : null;
                if (v == null) return "Custom";
                if (svcF.Name == "currentService")
                {
                    FieldInfo npcF = FindField(t, "merchantNPC");
                    StaticNPC npc = npcF != null ? npcF.GetValue(popup) as StaticNPC : null;
                    if (npc != null && Services.HasCustomMerchantService(npc.Data.factionID)) return "Custom";
                    string m = v.ToString();
                    return m == "Sell" ? "Sell" : m == "Banking" ? "Banking" : "Custom";
                }
                string n = v.ToString();
                if (n == "BuySpellsMages") return "BuySpells";
                if (n == "DaedraSummoning") return "Summon";
                if (n == "Quests") return "Quest";
                return SvcRows.ContainsKey(n) ? n : "Custom";
            }
            catch { return "Custom"; }
        }

        // ---- Shown in the main menu? ----
        public static bool ServiceLeadShown()
        {
            if (Instance == null) return false;
            if (Instance.servicePopup == null || !Instance.serviceTalkOpened) return Peek.RowWanted();   // v0.84.0: the peek request alone
            bool? member = null;
            foreach (ServiceEntry e in CurrentServices)
            {
                if (e.Quest || e.FollowUp) continue;
                if (e.Kind == "Join" || e.Kind == "LeaveGuild")
                {
                    if (member == null) member = PopupGuildMember(Instance.servicePopup);
                    if ((e.Kind == "Join") == member.Value) continue;
                }
                return true;
            }
            return Peek.RowWanted();   // v0.84.0
        }

        // v0.48.6: wording for menu rows/headers built in code: [Menu:<Name>:<Tone>] lines, else the built-in sentence.
        internal static readonly Dictionary<string, string> menuSaid = new Dictionary<string, string>();
        internal static string menuNpc;
        public static string MenuSay(string name, int tone, string[] fallback, bool lead)
        {
            // cached per NPC (headers ask for it every frame; the wording must not change while the menu is open)
            SocialContext c = Social.Current;
            string npc = c != null && c.Npc != null ? c.Npc.Key : "";
            if (npc != menuNpc) { menuSaid.Clear(); menuNpc = npc; }
            string k = name + "|" + tone;
            string s;
            if (menuSaid.TryGetValue(k, out s)) return s;
            s = SvcFill(SvcSay("Menu:" + name, tone, fallback, lead), tone, -1, null);
            if (c != null) menuSaid[k] = s;
            return s;
        }

        // v0.67.29: a player row from the writer's "<name>:<Tone>" section (e.g. Row:About:Race), cached per NPC like MenuSay.
        internal static string RowSay(string name, int tone, string[] fallback)
        {
            SocialContext c = Social.Current;
            string npc = c != null && c.Npc != null ? c.Npc.Key : "";
            if (npc != menuNpc) { menuSaid.Clear(); menuNpc = npc; }
            string k = "Row|" + name + "|" + tone;
            string s;
            if (menuSaid.TryGetValue(k, out s)) return s;
            s = SvcFill(SvcSay(name, tone, fallback, false), tone, -1, null);
            if (c != null) menuSaid[k] = s;
            return s;
        }

        // v0.96.0 (Player Writer 2 bug report 12-22): a WHOLE player reply row (training / cure Accept-Decline, banter) is a
        // complete reply, not a sentence-path fragment: capitals, two sentences and openers ("Fine. Get on with it.") are
        // allowed; only the safety check (ContextualResponses.WholeValid). RowSay keeps the fragment rule for path rows.
        internal static string RowSayWhole(string name, int tone, string[] fallback)
        {
            SocialContext c = Social.Current;
            string npc = c != null && c.Npc != null ? c.Npc.Key : "";
            if (npc != menuNpc) { menuSaid.Clear(); menuNpc = npc; }
            string k = "RowW|" + name + "|" + tone;
            string s;
            if (menuSaid.TryGetValue(k, out s)) return s;
            s = SvcFill(SvcSayWhole(name, tone, fallback), tone, -1, null);
            if (c != null) menuSaid[k] = s;
            return s;
        }

        public static string ServiceLeadText(int tone)
        {
            return SvcFill(SvcSay("Service:Lead", tone, SvcLead, true), tone, -1, null);
        }

        // v0.46.0: Web.txt [First:ServiceMood] (own number Mood = the window's -1/0/1 mood; Refused = refused talk).
        static string SvcMood()
        {
            int mood;
            Disposition(out mood);
            string b = Refused ? "Angry" : Face.LineMood(mood);   // v0.90.2
            return Web.FirstWord("ServiceMood", Social.Current, b, null, CurTone(), null,   // v0.52.0: tone counts
                new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Mood", mood } }) ?? b;
        }

        // v0.48.4: why the NPC holds a grudge today (for the refusal line): busted staring, dismissed, refused, silent.
        static string GrudgeReason()
        {
            SocialContext c = Social.Current;
            string b = c != null && c.Silent ? "Silent" : c != null && c.Npc != null && c.Npc.Dismissed > 0 ? "Dismissed"
                : c != null && c.Npc != null && c.Npc.Busted > 0 ? "Busted" : Refused ? "Refused" : "None";
            if (b == "None" && ToneRefusesService(c)) b = "Rude";   // v0.52.0
            string r = c != null ? (Web.FirstWord("GrudgeReason", c, b, null, CurTone()) ?? b) : b;   // Web.txt [First:GrudgeReason]
            return r == "None" ? null : r;
        }
        static readonly Dictionary<string, string> SvcRefuseWhy = new Dictionary<string, string>
        {
            { "Busted:Angry", "Not after the way you looked at me. You get nothing from me today." },
            { "Busted:Neutral", "After the way you stared at me? No. Not today." },
            { "Busted:Happy", "You stared at me like that and still want my help? Not today." },
            { "Dismissed:Angry", "I already sent you off once today. I'm doing nothing for you." },
            { "Dismissed:Neutral", "I sent you off once today already. Come back tomorrow." },
            { "Dismissed:Happy", "I've already sent you on your way today. Tomorrow, maybe." },
            { "Refused:Angry", "I don't do business with people I can't stand. Not today." },
            { "Refused:Neutral", "I don't care for you enough to help you today." },
            { "Refused:Happy", "I'm not in the mood to help you today." },
            { "Silent:Angry", "No. I'm done talking to you." },
            { "Silent:Neutral", "No. I'm done talking for today." },
            { "Silent:Happy", "No. I've said all I'll say today." },
            { "Rude:Angry", "Not when you ask like that. No." },
            { "Rude:Neutral", "Ask me properly and I might. Not like that." },
            { "Rude:Happy", "Manners first. Then we'll see." },
        };

        // v0.46.0: Web.txt [Group:ServiceGrudge] (refused, silent treatment, dismissed today = no services).
        static bool SvcGrudge() { return SvcGrudgeFor(Social.Current); }
        internal static bool SvcGrudgeFor(SocialContext c)
        {
            if (GrudgeLifted(c)) return false;   // v0.86.3: raised fists made them give in this talk
            bool b = Refused || (c != null && (c.Silent || (c.Npc != null && c.Npc.Dismissed > 0)));
            return c != null ? Web.IsTone("ServiceGrudge", c, CurTone()) || ToneRefusesService(c) : b;
        }

        // v0.52.0 TONE RULE: a service asked for in the wrong tone can be refused (Web.txt [Sum:ServiceRefuseTone], 1 = refuse).
        internal static bool ToneRefusesService(SocialContext c)
        {
            return c != null && Web.Sum("ServiceRefuseTone", c, 0f, Web.NoBuiltIn, null, CurTone()) >= 1f;
        }

        static ContextualResponses.Ev SvcEv()
        {
            SocialContext c = Social.Current;
            if (c == null || c.Npc == null) return null;
            return new ContextualResponses.Ev { K = ContextualResponses.Kind.Refused, C = c };
        }

        // Player wording: file line for the tone (validated against the sentence rule), else the built-in.
        static string SvcSay(string key, int tone, string[] fallback, bool lead)
        {
            string fb = fallback[Mathf.Clamp(tone, 0, fallback.Length - 1)];
            ContextualResponses.Ev e = SvcEv();
            if (e == null) return fb;
            string s = ContextualResponses.Say(e, key, tone, fallback);
            bool ok = lead ? ContextualResponses.LeadValid(s) : ContextualResponses.Valid(s);
            return ok ? s : fb;
        }

        // v0.96.0: a whole-reply row (see RowSayWhole).
        static string SvcSayWhole(string key, int tone, string[] fallback)
        {
            string fb = fallback[Mathf.Clamp(tone, 0, fallback.Length - 1)];
            ContextualResponses.Ev e = SvcEv();
            if (e == null) return fb;
            string s = ContextualResponses.Say(e, key, tone, fallback);
            return ContextualResponses.WholeValid(s) ? s : fb;
        }

        // NPC line "<key>:<Kind>:<Mood>", then "<generic>:<Mood>", with the usual variants; else the built-in.
        static string SvcReply(string specific, string generic, string fallback)
        {
            ContextualResponses.Ev e = SvcEv();
            if (e == null) return fallback;
            return ContextualResponses.Find(e, ev => ev != null && specific != null ? specific : generic, -1, fallback);
        }

        // v0.60.16: the address word alone. SvcFill("%address") used to call itself for it, so any service line that opens
        // with %address recursed until the stack ran out (tester + user hard freeze at the spell maker, Gothway Garden).
        static string SvcAddress(int tone, int gold)
        {
            ContextualResponses.Ev e = SvcEv();
            return e != null ? (ContextualResponses.Fill(e, "%address", tone, gold) ?? "") : "";
        }

        static string SvcFill(string s, int tone, int gold, ServiceEntry entry)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (s.StartsWith("%address")) { string f = SvcFill(s.Substring(8), tone, gold, entry); string a = SvcAddress(tone, gold); if (a.Length == 0) { f = f.TrimStart(',', ' '); a = f.Length > 0 ? f.Substring(0, 1) : ""; f = f.Length > 0 ? f.Substring(1) : ""; } return (a.Length > 0 ? char.ToUpperInvariant(a[0]) + a.Substring(1) : "") + f; }   // a lead may open with the address
            if (entry != null)
            {
                // v0.48.4 (writer): %label = the button label exactly as shown (no article, case kept).
                { string lab = (entry.Label ?? "").Trim().TrimEnd('.', '!', '?', ':'); if (lab.EndsWith(" service", StringComparison.OrdinalIgnoreCase)) lab = lab.Substring(0, lab.Length - 8).TrimEnd(); s = s.Replace("%label", lab); }   // v0.54.6: "your Order Service service"
                s = s.Replace("%service", Txt.NoCaps(entry.Label ?? "").ToLowerInvariant());
            }
            ContextualResponses.Ev e = SvcEv();
            if (e != null) return ContextualResponses.Fill(e, s, tone, gold);
            if (gold >= 0) s = s.Replace("%gold", gold + " gold");
            return s.Replace("%address, ", "").Replace(", %address", "").Replace("%address", "");
        }

        // ---- The step ----
        public void OpenServices()
        {
            donationFrags = null;
            ConversationLayout lay = CurrentLayout();
            bool peek = Peek.RowWanted();   // v0.84.0: the peek request row (also with no service popup)
            if (lay == null || (servicePopup == null && !peek)) return;
            int tone = lay.ToneIndex();
            var frags = new List<string> { SvcSay("Service:Lead", tone, SvcLead, true) };
            var rows = new List<ConversationLayout.ResponseRow>();
            bool member = servicePopup != null && PopupGuildMember(servicePopup);   // v0.60.10 (user): checked live, so joining/leaving in this talk counts
            foreach (ServiceEntry e in (servicePopup != null ? CurrentServices : new List<ServiceEntry>()))
            {
                if (e.Quest) continue;
                if (e.Kind == "Join" && member) continue;
                if (e.Kind == "LeaveGuild" && !member) continue;
                ServiceEntry entry = e;
                string kind = entry.Kind ?? "Custom";
                if (kind == "Room")
                {
                    string mid = RoomMid(tone);
                    rows.Add(Row(SvcFill(ContextualResponses.RowText(mid), tone, -1, entry), true, () => OpenRoomStep(entry, With(frags, mid))));
                    continue;
                }
                if (kind == "Training")
                {
                    // v0.85.0: the skill is the last part of the sentence; quote, hidden vanilla run, fade (Training.cs)
                    ConversationLayout.ResponseRow tr = null;
                    try { tr = TrainRow(entry, frags, tone); } catch (Exception te) { Debug.LogWarning("[ConversationMode] Training row: " + te.Message); }
                    if (tr != null) { rows.Add(tr); continue; }
                }
                if (kind == "CureDisease")
                {
                    // v0.91.0: Cure Disease in the conversation (CureTalk.cs): pre-checks, quote, cure
                    ConversationLayout.ResponseRow cr = null;
                    try { cr = CureRow(entry, frags, tone); } catch (Exception ce) { Debug.LogWarning("[ConversationMode] Cure row: " + ce.Message); }
                    if (cr != null) { rows.Add(cr); continue; }
                }
                string[] fb;
                if (!SvcRows.TryGetValue(kind, out fb)) fb = SvcRows["Custom"];
                if (kind == "Donate")
                {
                    // v0.68.14 (user 2026-12-20): the donation mid row runs into the amount rows ("...accept a donation of..." > "100 gold for Mara's temple?")
                    string dmid = SvcSay("Service:Donate", tone, DonateMidFallback, true);
                    if (dmid != null && dmid.TrimEnd().EndsWith("..."))
                    {
                        List<string> lead0 = frags;
                        rows.Add(Row(SvcFill(ContextualResponses.RowText(dmid), tone, -1, entry), true, () => OpenDonation(entry, lead0, dmid)));
                        continue;
                    }
                }
                string frag = SvcSay("Service:" + kind, tone, fb, false);
                rows.Add(Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, entry), false, () => SpeakService(entry, With(frags, frag), -1, 0)));
            }
            // v0.91.0: a temple member's attribute reset, taken from the game's box at the popup (CureTalk.cs)
            try { var ar = AttrRow(frags, tone); if (ar != null) rows.Add(ar); } catch (Exception ae) { Debug.LogWarning("[ConversationMode] Attribute row: " + ae.Message); }
            peekRowShown = null;
            if (peek) { try { var pr = PeekRow(frags, tone); rows.Add(pr); peekRowShown = pr; } catch (Exception pe) { Debug.LogWarning("[ConversationMode] Peek row: " + pe.Message); } }
            if (rows.Count == 0) return;
            ServiceStep(lay, rows, frags, null, () => { lay.ClearResponseRows(); });
        }

        static ConversationLayout.ResponseRow Row(string label, bool opens, Action act)
        {
            return new ConversationLayout.ResponseRow { Labels = new[] { label, label, label }, Act = act, Opens = opens };
        }

        void ServiceStep(ConversationLayout lay, List<ConversationLayout.ResponseRow> rows, List<string> frags, ServiceEntry entry, Action back)
        {
            int tone = lay.ToneIndex();
            if (!ConversationLayout.CategoriesLeft)
                rows.Add(new ConversationLayout.ResponseRow { Labels = RowBack, Act = back });
            string head = ConversationLayout.Lead(ContextualResponses.HeaderText(SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, entry)));
            lay.SetResponseRows(rows, true, ConversationLayout.CategoriesLeft ? new[] { head, head, head } : null, back);
            lay.ServiceRows = true;   // v0.46.3: the contextual-response tick cleared these the next frame (lead did nothing)
            lay.OnOtherChoice = null;
            Log("Services step: {0} row(s), '{1}'.", rows.Count, head);
        }

        string RoomMid(int tone)
        {
            bool rented = CurrentRoom() != null;
            string mid = SvcSay(rented ? "Service:RoomMore" : "Service:Room", tone, rented ? SvcRoomMore : SvcRoom, false);
            if (!mid.TrimEnd().EndsWith("...")) mid = (rented ? SvcRoomMore : SvcRoom)[Mathf.Clamp(tone, 0, 2)];
            return mid;
        }

        static RoomRental_v1 CurrentRoom()
        {
            try
            {
                PlayerEntity pe = GameManager.Instance.PlayerEntity;
                pe.RemoveExpiredRentedRooms();
                int mapId = GameManager.Instance.PlayerGPS.CurrentLocation.MapTableData.MapId;
                int key = GameManager.Instance.PlayerEnterExit.BuildingDiscoveryData.buildingKey;
                return pe.GetRentedRoom(mapId, key);
            }
            catch { return null; }
        }

        static bool FreeRooms()
        {
            try { return GameManager.Instance.GuildManager.GetGuild(FactionFile.GuildGroups.KnightlyOrder).FreeTavernRooms(); }
            catch { return false; }
        }

        int RoomPrice(int days)
        {
            if (FreeRooms()) return 0;
            int quality = 0;
            try
            {
                FieldInfo bf = servicePopup != null ? FindField(servicePopup.GetType(), "buildingData") : null;
                if (bf != null) quality = ((PlayerGPS.DiscoveredBuilding)bf.GetValue(servicePopup)).quality;
            }
            catch { }
            // v0.54.2 fix: the game's CalculateRoomCost shows a "free for Heart's Day" message box whenever the cost is 0
            // (one night on Heart's Day, day 46). Our rows price every length up front, so that box popped up just from
            // opening the step. Same rule without the box; any other length still goes through the game's formula.
            int dayOfYear = 0;
            try { dayOfYear = DaggerfallUnity.Instance.WorldTime.DaggerfallDateTime.DayOfYear; } catch { }
            if (dayOfYear == 46 && days == 1) return 0;
            return FormulaHelper.CalculateTradePrice(FormulaHelper.CalculateRoomCost(days), quality, false);
        }

        void OpenRoomStep(ServiceEntry entry, List<string> frags)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            int tone = lay.ToneIndex();
            bool rented = CurrentRoom() != null;
            bool free = FreeRooms();
            string end = tone == 2 ? "." : "?";
            var rows = new List<ConversationLayout.ResponseRow>();
            for (int i = 0; i < RoomDays.Length; i++)
            {
                int days = RoomDays[i];
                int price = RoomPrice(days);
                // v0.67.0 (user): the player no longer names the price; the innkeeper quotes it after the row.
                string frag = (rented ? RoomMore[i] : RoomNew[i]) + end;
                string nights = rented ? RoomMore[i] : RoomNew[i];
                rows.Add(Row(SvcFill(frag, tone, price, entry), false, () => { roomNights = nights; SpeakService(entry, With(frags, frag), days, price); }));
            }
            ServiceStep(lay, rows, frags, entry, () => OpenServices());
            ConversationLayout.GoldHud = true;   // v0.84.4 user rule: gold shown on every transaction
            MarkFistsDeal("Room", rows, 0, null, null, () => OpenRoomStep(entry, frags));   // v0.86.0: fists here = a threat
        }

        // The player says the whole sentence; the NPC answers; the service runs after the answer.
        void SpeakService(ServiceEntry entry, List<string> frags, int days, int price)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || entry == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, price, entry);
            lay.ClearResponseRows();
            entry.SaidAs = said;
            string mood = SvcMood();
            string kind = entry.Kind ?? "Custom";
            if (SvcGrudge())
            {
                lay.AddPlayerLine(said);
                // v0.48.4 (user: "heh. fine. not for you" - what does that mean?): the refusal names its reason first
                // ([Service:Refuse:<Busted|Dismissed|Refused|Silent>:<Mood>]), then the plain mood lines. (v0.85.0: shared, Training.cs)
                SayGrudgeRefusal(entry, tone, mood);
                return;
            }
            if (kind == "Room")
            {
                lay.AddPlayerLine(said);
                if (FreeRooms() || price <= 0) RentInConversation(entry, days, price, mood, tone);
                else QuoteRoom(entry, days, price, mood, tone);
                return;
            }
            if (TryJoinInConversation(servicePopup, entry)) return;
            string refusal = ServiceRefusal(servicePopup, entry);
            lay.AddPlayerLine(said);
            if (refusal != null)
            {
                Log("Service '{0}' refused in conversation: {1}", entry.Label, refusal);
                SayLines(SplitSpeech(refusal), null);
                return;
            }
            string reply = SvcFill(SvcReply("Service:Reply:" + kind + ":" + mood, "Service:Reply:" + mood, SvcReplyBuiltIn[mood]), tone, -1, entry);
            // v0.66.0 race prejudice: a grumble about the player's race before the reply (Web [Sum:PrejudiceChance] Service)
            string ps = Prejudice.Maybe(TalkManager.Instance, "Service", tone);
            if (!string.IsNullOrEmpty(ps)) reply = ps + " " + reply;
            Log("Service '{0}' ({1}) asked in the sentence path; it opens after the answer.", entry.Label, kind);
            SayLines(SplitSpeech(reply), () => RunService(entry));
        }

        // v0.67.0 innkeeper quote (user 2026-12-19): the innkeeper names the price (Web [Sum:RoomPriceScale] x the game's
        // price; tone, disposition, archetype, social group, race prejudice and rep move it), then the player accepts or
        // declines. Lines [Service:Room:Quote:<Deal|Fair|Steep>:<Mood>] / [Service:Room:Quote:<Mood>] (%gold, %nights),
        // rows [Service:Room:Accept|Decline:<Tone>], reply [Service:Room:Declined:<Mood>].
        static string roomNights = "";
        static readonly string[] RoomAcceptFb = { "That sounds fair. I'll take it.", "Deal. I'll take it.", "Fine. Here's the coin." };
        static readonly string[] RoomDeclineFb = { "I'm afraid I'll have to decline.", "No, that's too much for me.", "Too rich for me. Forget it." };
        static readonly Dictionary<string, string> RoomQuoteFb = new Dictionary<string, string>
        {
            { "Angry", "That'll be %gold for %nights. Take it or leave it." },
            { "Neutral", "%nights comes to %gold." },
            { "Happy", "For %nights, that's %gold. A fair price, I think." },
        };
        static readonly Dictionary<string, string> RoomDeclinedFb = new Dictionary<string, string>
        {
            { "Angry", "Suit yourself." },
            { "Neutral", "As you like. The offer stands if you change your mind." },
            { "Happy", "No harm in asking. Come back if you change your mind." },
        };

        void QuoteRoom(ServiceEntry entry, int days, int basePrice, string mood, int tone)
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Days", days }, { "Prejudice", 1 }, { "Cowed", Cowed(c) ? 1 : 0 } };
            try { if (c != null) v["Prejudice"] = Prejudice.Enabled ? Prejudice.Level(c, tone) : 1; } catch { }
            float scale = c != null ? Web.Sum("RoomPriceScale", c, 1f, Web.NoBuiltIn, v, null, tone, "Room") : 1f;
            int price = Mathf.Max(1, Mathf.RoundToInt(basePrice * Mathf.Clamp(scale, 0.3f, 3f)));
            v["Scale"] = scale;
            string band = c != null ? (Web.FirstWord("RoomPriceBand", c, "Fair", null, tone, null, v) ?? "Fair") : "Fair";
            string fb; RoomQuoteFb.TryGetValue(mood, out fb);
            string quote = SvcReply("Service:Room:Quote:" + band + ":" + mood, "Service:Room:Quote:" + mood, fb ?? RoomQuoteFb["Neutral"]);
            quote = System.Text.RegularExpressions.Regex.Replace(quote, @"(^|[.!?]\s+)%nights", mm => mm.Groups[1].Value + (string.IsNullOrEmpty(roomNights) ? "" : char.ToUpperInvariant(roomNights[0]) + roomNights.Substring(1)));
            quote = SvcFill(quote.Replace("%nights", roomNights ?? ""), tone, price, entry);
            Log("Room quote: {0} day(s), game price {1}, scale {2:0.00} -> {3} gold ({4}, {5}).", days, basePrice, scale, price, band, mood);
            SayLines(SplitSpeech(quote), () => RoomQuoteRows(entry, days, price));
        }

        // The quote's Accept / Decline rows (v0.86.0: also after raised fists knocked the price down).
        void RoomQuoteRows(ServiceEntry entry, int days, int price)
        {
            {
                ConversationLayout l2 = CurrentLayout();
                if (l2 == null) return;
                int t = l2.ToneIndex();
                string yes = SvcSay("Service:Room:Accept", t, RoomAcceptFb, false);
                string no = SvcSay("Service:Room:Decline", t, RoomDeclineFb, false);
                var rows = new List<ConversationLayout.ResponseRow>
                {
                    new ConversationLayout.ResponseRow { Labels = new[] { yes, yes, yes }, Act = () =>
                    {
                        l2.ClearResponseRows();
                        l2.AddPlayerLine(SvcFill(yes, t, price, entry));
                        RentInConversation(entry, days, price, SvcMood(), t);
                    } },
                    new ConversationLayout.ResponseRow { Labels = new[] { no, no, no }, Act = () =>
                    {
                        l2.ClearResponseRows();
                        l2.AddPlayerLine(SvcFill(no, t, price, entry));
                        string m2 = SvcMood();
                        string d; RoomDeclinedFb.TryGetValue(m2, out d);
                        string line = SvcReply(null, "Service:Room:Declined:" + m2, d ?? RoomDeclinedFb["Neutral"]);
                        Log("Room quote declined ({0} gold).", price);
                        SayLines(SplitSpeech(SvcFill(line, t, price, entry)), null);
                    } },
                };
                l2.SetResponseRows(rows, true, null, null);
                l2.ServiceRows = true;
                ConversationLayout.GoldHud = true;   // v0.84.4 user rule: gold shown on every transaction
                MarkFistsDeal("Room", rows, price, () => RentInConversation(entry, days, 0, SvcMood(), CurTone()), p => RoomQuoteRows(entry, days, p));   // v0.86.0
            }
        }

        void RentInConversation(ServiceEntry entry, int days, int price, string mood, int tone)
        {
            DaggerfallPopupWindow popup = servicePopup;
            RoomRental_v1 room = CurrentRoom();
            int already = 0;
            if (room != null)
                already = Mathf.Max(0, (int)(((long)room.expiryTime - (long)DaggerfallUnity.Instance.WorldTime.Now.ToSeconds()) / DaggerfallDateTime.SecondsPerDay));
            string line;
            if (days + already > 350)
                line = SvcReply(null, "Service:Room:TooLong", "That's far too long to keep a room.");
            else
            {
                bool free = FreeRooms();
                PlayerEntity pe = GameManager.Instance.PlayerEntity;
                if (!free && pe.GetGoldAmount() < price)
                    line = SvcReply(null, "Service:NoGold:" + mood, "You don't have %gold.");
                else if (!InvokeRent(popup, room, days))
                    line = SvcReply(null, "Service:Reply:" + mood, SvcReplyBuiltIn[mood]);
                else
                {
                    if (!free && price > 0)
                    {
                        pe.DeductGoldAmount(price);
                        ConversationLayout.Meta("Paid " + price + " gold", ConversationLayout.MetaGold);
                    }
                    ConversationLayout.Meta("Room rented for " + (days + already) + (days + already == 1 ? " day" : " days"), ConversationLayout.MetaInfo);
                    line = free ? SvcReply(null, "Service:Room:Free", "No charge for a knight of your order.")
                                : SvcReply(null, "Service:Room:Done:" + mood, "The room is yours.");
                    Log("Rented a room in conversation: {0} day(s) for {1} gold{2}.", days, price, free ? " (free, knightly order)" : "");
                }
            }
            SayLines(SplitSpeech(SvcFill(line, tone, price, entry)), null);
        }

        // Rents through the tavern window's own RentRoom (so mods that override it still run): fields set first.
        static bool InvokeRent(DaggerfallPopupWindow popup, RoomRental_v1 room, int days)
        {
            if (popup == null) return false;
            try
            {
                Type t = popup.GetType();
                FieldInfo rf = FindField(t, "rentedRoom"), df = FindField(t, "daysToRent");
                MethodInfo m = null;
                for (Type x = t; x != null && m == null; x = x.BaseType)
                    m = x.GetMethod("RentRoom", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                if (rf == null || df == null || m == null) return false;
                rf.SetValue(popup, room);
                df.SetValue(popup, days);
                m.Invoke(popup, null);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Room rental in conversation failed: " + ex.Message);
                return false;
            }
        }

    }
}
