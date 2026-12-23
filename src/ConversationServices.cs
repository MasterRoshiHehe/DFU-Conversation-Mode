// Conversation Mode: service popups and refused NPCs.
//
// Services: when a service popup (tavern, guild, shop, bank, repair, coven) opens, the conversation opens on
// top of it straight away and the popup is hidden. Its other buttons become rows in the conversation window;
// pressing one closes the conversation and presses the popup's own button, so the popup's own code runs.
// Goodbye closes the popup as well. When a service brings the popup back to the top (cancelled room rental,
// closed training window), the conversation opens again.
//
// Refused NPCs (needs StreamingAssets/Mods/0Harmony.dll): a Harmony prefix replaces TalkManager.TalkToNpc so
// the window always opens. A refusing NPC greets you with their brush-off line and answers every question with it.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Utility;
using DaggerfallConnect.Arena2;
using DaggerfallWorkshop.Game.Items;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public class ServiceEntry
    {
        public string Label;
        public Button Button;
        // v0.99.39: Icon removed with the service icons (user)
        public Action Run;    // v0.34.0: used instead of Button (list picker items of other mods' NPC menus)
        public bool FromMenu; // v0.34.0: from another mod's NPC menu (a follow-up menu it opens is absorbed too)
        public bool Quest;    // v0.39.3: asks for a quest (guild "Get quest", coven quests): offered in the Ask path
        public string SaidAs; // the line the player says when it is used (Ask path wording), null = Label
        public bool FollowUp; // v0.47.0: a follow-up window of a service (ServiceFollowUp.cs), answered as its own step
        public bool Donation; // v0.68.11: a temple donation amount (ServiceFollowUp.cs DonateRun)
        public string Kind;   // v0.44.0: Room, Food, Repair, Training... (ServiceTalk.cs), the row's sentence and line keys
    }

    public partial class ConversationModeMain
    {
        // ---------------- Services ----------------
        DaggerfallPopupWindow servicePopup;
        bool serviceTalkOpened;
        float serviceStartAt;   // v0.47.2
        int serviceRetries;
        Color servicePopupBackColor;
        public static readonly List<ServiceEntry> CurrentServices = new List<ServiceEntry>();
        public static int ServicesVersion;

        // Popup type -> (button field, label). "serviceButton" takes its label from the popup's serviceLabel.
        static readonly string[][] ServiceButtons =
        {
            new[] { "roomButton", "Rent a room" },
            new[] { "foodButton", "Food and drink" },
            new[] { "joinButton", "Join guild" },
            new[] { "serviceButton", null },
            new[] { "repairButton", "Repair" },
            new[] { "sellButton", "Sell" },
            new[] { "summonButton", "Summon daedra" },
            new[] { "questButton", "Quest" },
        };

        static readonly string[] NpcFields = { "merchantNPC", "serviceNPC", "witchNPC" };

        static bool IsServicePopup(IUserInterfaceWindow w)
        {
            return w is DaggerfallTavernWindow ||
                   w is DaggerfallGuildServicePopupWindow ||
                   w is DaggerfallMerchantServicePopupWindow ||
                   w is DaggerfallMerchantRepairPopupWindow ||
                   w is DaggerfallWitchesCovenPopupWindow ||
                   // v0.32.5: other mods' service popups (e.g. Leave Guild's LeaveGuildServicePopupWindow), by name;
                   // StartService reads their NPC and buttons by the vanilla field names and leaves them alone if absent.
                   (w is DaggerfallPopupWindow && w.GetType().Name.EndsWith("ServicePopupWindow", StringComparison.Ordinal))
                   || IsModShopPopup(w);
        }

        // v0.44.5 (user: OrderService's "RepairOrderWindow" replaces the armourer's shop menu and was never caught):
        // any other popup that holds the NPC it was opened for (a StaticNPC field) and has buttons is a service popup.
        static readonly Dictionary<Type, bool> modShopTypes = new Dictionary<Type, bool>();
        static bool IsModShopPopup(IUserInterfaceWindow w)
        {
            DaggerfallPopupWindow p = w as DaggerfallPopupWindow;
            if (p == null || w is DaggerfallTalkWindow || w is DaggerfallMessageBox || w is DaggerfallListPickerWindow || w is DaggerfallInputMessageBox) return false;
            Type t = w.GetType();
            bool r;
            if (modShopTypes.TryGetValue(t, out r)) return r;
            bool npc = false, button = false;
            for (Type x = t; x != null && x != typeof(DaggerfallPopupWindow); x = x.BaseType)
                foreach (FieldInfo fi in x.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (typeof(StaticNPC).IsAssignableFrom(fi.FieldType)) npc = true;
                    else if (typeof(Button).IsAssignableFrom(fi.FieldType)) button = true;
                }
            r = npc && button;
            modShopTypes[t] = r;
            Debug.Log(LogTag + "Popup " + t.FullName + " (base " + (t.BaseType != null ? t.BaseType.Name : "-") + "): NPC field " + npc + ", buttons " + button + (r ? " -> treated as a service popup." : "."));
            return r;
        }

        static StaticNPC PopupNpc(DaggerfallPopupWindow popup)
        {
            foreach (string f in NpcFields)
            {
                FieldInfo fi = FindField(popup.GetType(), f);
                StaticNPC n = fi != null ? fi.GetValue(popup) as StaticNPC : null;
                if (n != null) return n;
            }
            for (Type x = popup.GetType(); x != null && x != typeof(DaggerfallPopupWindow); x = x.BaseType)
                foreach (FieldInfo fi in x.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (typeof(StaticNPC).IsAssignableFrom(fi.FieldType))
                    {
                        StaticNPC n = fi.GetValue(popup) as StaticNPC;
                        if (n != null) return n;
                    }
            return null;
        }

        void TickServices(IUserInterfaceManager ui)
        {
            if (servicePopup != null && !ui.ContainsWindow(servicePopup))
            {
                // v0.48.1: a follow-up window answered in place is never on the stack; the NPC's own popup still is.
                // v0.79.2: while that follow-up still waits for the player's pick (inPlaceFollowUp), nothing is over yet.
                if (servicePopup == inPlaceFollowUp && activeWindow != null && ui.ContainsWindow(activeWindow)) { }
                else if (basePopup != null && basePopup != servicePopup && ui.ContainsWindow(basePopup)) BackToBaseServices();
                else ClearService(false);
            }

            IUserInterfaceWindow top = ui.TopWindow;
            if (activeWindow != null)
            {
                TickServiceAfter(ui);   // v0.62.0
                TickFollowUpStep();
                TickCure();   // v0.91.0: "Health restored" after a temple member's free healing
                return;
            }

            if (servicePopup == null)
            {
                // Setup() is lazy: wait until the popup has built its buttons.
                if (IsServicePopup(top))
                {
                    if (absorbServices && ((DaggerfallPopupWindow)top).IsSetup)
                        StartService((DaggerfallPopupWindow)top);
                }
                else if (TickFollowUp(top)) { }   // v0.47.0: a service's follow-up window (list, box, amount)
                else if (absorbNpcMenus)
                    TickNpcMenus(top);
            }
            else if (!serviceTalkOpened && top != servicePopup && IsServicePopup(top) && ((DaggerfallPopupWindow)top).IsSetup && absorbServices)
            {
                // v0.47.2 (alchemist): another mod (Order Service) swapped the shop popup for a new one before the
                // conversation opened: take the new one.
                Log("Service popup replaced by {0} before the conversation opened; taking the new one.", top.GetType().Name);
                StartService((DaggerfallPopupWindow)top);
            }
            else if (!serviceTalkOpened && top == servicePopup && pendingOffer == null && FlowOwner == null
                && Time.realtimeSinceStartup - serviceStartAt > 0.3f && serviceRetries < 2)
            {
                // v0.47.2: the popup is back on top and no conversation opened (a quest offer or box came first and
                // went its own way): open the conversation over it again.
                serviceRetries++;
                StaticNPC n = PopupNpc(servicePopup);
                Log("Service popup {0} still without a conversation; opening it again (try {1}).", servicePopup.GetType().Name, serviceRetries);
                serviceStartAt = Time.realtimeSinceStartup;
                if (n != null) OpenTalk(n, "service popup again");
            }
            else if (top == servicePopup && serviceTalkOpened)
            {
                // The conversation was closed with Goodbye or Esc: the popup goes too.
                DaggerfallPopupWindow p = servicePopup;
                ClearService(true);
                Log("Conversation ended over {0}; closing it.", p.GetType().Name);
                p.CloseWindow();
            }
        }

        // v0.46.8 (alchemist freeze): every place that opens a conversation goes through here. A shop popup whose NPC
        // also had a quest made the services path, the quest-offer path and another mod's popup swap all open a
        // talk at once. Never open a second conversation while one is on the stack, and at most one per frame.
        static int lastOpenTalkFrame = -1;
        public static bool OpenTalk(StaticNPC npc, string why)
        {
            if (npc == null) return false;
            try
            {
                IUserInterfaceManager ui = DaggerfallUI.UIManager;
                DaggerfallTalkWindow talk = DaggerfallUI.Instance != null ? DaggerfallUI.Instance.TalkWindow : null;
                if (talk != null && ui != null && ui.ContainsWindow(talk))
                {
                    Debug.Log(LogTag + "Conversation already open; not opening another (" + why + ").");
                    return false;
                }
                if (Time.frameCount == lastOpenTalkFrame)
                {
                    Debug.Log(LogTag + "Conversation opened this frame already; skipped (" + why + ").");
                    return false;
                }
                lastOpenTalkFrame = Time.frameCount;
                FreezeWatch.Arm("OpenTalk (" + why + ")");
                GameManager.Instance.TalkManager.TalkToStaticNPC(npc);
                // v0.47.2: a questor gets the quest offer window instead of the talk; that is no conversation, so the
                // quest path may open the real one in the same frame (0.46.8 skipped it and the offer went vanilla).
                talk = DaggerfallUI.Instance != null ? DaggerfallUI.Instance.TalkWindow : null;
                if (talk == null || !ui.ContainsWindow(talk))
                    lastOpenTalkFrame = -1;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError(LogTag + "Opening the conversation failed (" + why + "): " + ex);
                return false;
            }
        }

        // True when the player is a member of the guild a guild service popup belongs to (true if it can't be told).
        static bool PopupGuildMember(DaggerfallPopupWindow popup)
        {
            try
            {
                FieldInfo gg = FindField(popup.GetType(), "guildGroup");
                if (gg != null && gg.FieldType == typeof(FactionFile.GuildGroups))
                    return GameManager.Instance.GuildManager.GetGuild((FactionFile.GuildGroups)gg.GetValue(popup)).IsMember();
                FieldInfo gf = FindField(popup.GetType(), "guild");
                DaggerfallWorkshop.Game.Guilds.IGuild g = gf != null ? gf.GetValue(popup) as DaggerfallWorkshop.Game.Guilds.IGuild : null;
                if (g != null) return g.IsMember();
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Guild member check: " + e.Message); }
            return true;
        }

        void StartService(DaggerfallPopupWindow popup)
        {
            StaticNPC npc = PopupNpc(popup);   // v0.44.5: also mods' popups with their own field names

            if (popup != servicePopup) serviceRetries = 0;
            basePopup = null;
            servicePopup = popup;
            serviceTalkOpened = false;
            serviceStartAt = Time.realtimeSinceStartup;
            CurrentServices.Clear();
            ServicesVersion++;
            if (npc == null)
            {
                Debug.Log(LogTag + "Service popup " + popup.GetType().Name + " (" + popup.GetType().BaseType.Name + "): no NPC found, leaving it alone.");
                return;
            }

            foreach (string[] sb in ServiceButtons)
            {
                FieldInfo fi = FindField(popup.GetType(), sb[0]);
                Button b = fi != null ? fi.GetValue(popup) as Button : null;
                if (b == null || b.Parent == null || !b.Enabled)   // e.g. joinButton exists but is not added for members
                    continue;
                string label = sb[1];
                if (label == null)
                {
                    FieldInfo lf = FindField(popup.GetType(), "serviceLabel");
                    TextLabel tl = lf != null ? lf.GetValue(popup) as TextLabel : null;
                    label = tl != null && !string.IsNullOrEmpty(tl.Text) ? tl.Text : "Services";
                }
                bool quest = sb[0] == "questButton";
                if (sb[0] == "serviceButton")
                {
                    FieldInfo sf = FindField(popup.GetType(), "service");
                    try { quest = sf != null && sf.FieldType == typeof(GuildServices) && (GuildServices)sf.GetValue(popup) == GuildServices.Quests; } catch { }
                }
                CurrentServices.Add(new ServiceEntry { Label = SentenceCase(label), Button = b, Quest = quest, Kind = quest ? "Quest" : KindOrGuess(ServiceKind(popup, sb[0]), label) });
            }
            AddModButtons(popup);   // v0.44.2: buttons other mods add to a service popup (e.g. OrderService's "Order weapon")
            // v0.60.10 (user: "the option to leave a guild I am not a member of"): the Leave Guild mod's button is there for
            // everyone; the row only shows for members of this popup's guild (same member test as vanilla's Join button).
            if (CurrentServices.Exists(e => e.Kind == "LeaveGuild" || e.Kind == "Join"))
                Debug.Log(LogTag + "Service popup " + popup.GetType().Name + ": guild member " + PopupGuildMember(popup) + " (Join row only for non-members, leave-guild row only for members).");
            ServicesVersion++;

            Debug.Log(LogTag + "Service popup " + popup.GetType().Name + ": " + CurrentServices.Count + " service(s), opening the conversation.");
            // The popup stays on the stack under the talk window; it is hidden once the talk window is open.
            OpenTalk(npc, "service popup");
        }

        // v0.44.2 (user: an armourer's popup from another mod still showed "Order weapon"): every other live button of the
        // popup becomes a Custom service row, named by its own label or its field name ("orderWeaponButton" -> "Order weapon").
        static readonly HashSet<string> SkipButtons = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "talkButton", "exitButton", "closeButton", "cancelButton" };
        void AddModButtons(DaggerfallPopupWindow popup)
        {
            try
            {
                var known = new HashSet<Button>();
                foreach (ServiceEntry e in CurrentServices) if (e.Button != null) known.Add(e.Button);
                foreach (string f in SkipButtons) { FieldInfo fi = FindField(popup.GetType(), f); Button b = fi != null ? fi.GetValue(popup) as Button : null; if (b != null) known.Add(b); }
                foreach (string[] sb in ServiceButtons) { FieldInfo fi = FindField(popup.GetType(), sb[0]); Button b = fi != null ? fi.GetValue(popup) as Button : null; if (b != null) known.Add(b); }
                var found = new List<KeyValuePair<Button, string>>();
                for (Type t = popup.GetType(); t != null && t != typeof(DaggerfallPopupWindow); t = t.BaseType)
                    foreach (FieldInfo fi in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!typeof(Button).IsAssignableFrom(fi.FieldType) || SkipButtons.Contains(fi.Name) || SkipName(fi.Name)) continue;
                        Button b = fi.GetValue(popup) as Button;
                        if (b == null || known.Contains(b) || b.Parent == null || !b.Enabled) continue;
                        known.Add(b);
                        found.Add(new KeyValuePair<Button, string>(b, ButtonName(b, fi.Name)));
                    }
                if (popup.NativePanel != null) ScanButtons(popup.NativePanel, known, found, 0);
                foreach (var kv in found)
                {
                    if (string.IsNullOrEmpty(kv.Value)) continue;
                    if (SkipName(kv.Value)) continue;
                    CurrentServices.Add(new ServiceEntry { Label = SentenceCase(kv.Value), Button = kv.Key, Kind = GuessKind(kv.Value) });
                    Debug.Log(LogTag + "Service popup " + popup.GetType().Name + ": extra button '" + kv.Value + "' from another mod.");
                }
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Extra popup buttons: " + e.Message); }
        }

        static void ScanButtons(Panel p, HashSet<Button> known, List<KeyValuePair<Button, string>> found, int depth)
        {
            if (p == null || depth > 4) return;
            foreach (BaseScreenComponent c in p.Components)
            {
                Button b = c as Button;
                if (b != null)
                {
                    if (!known.Contains(b) && b.Enabled && b.Label != null && !string.IsNullOrEmpty(b.Label.Text)
                        && !SkipButtons.Contains(b.Label.Text.Trim() + "Button") && b.Label.Text.Trim().ToLowerInvariant() != "exit" && b.Label.Text.Trim().ToLowerInvariant() != "talk")
                    {
                        known.Add(b);
                        found.Add(new KeyValuePair<Button, string>(b, b.Label.Text.Trim()));
                    }
                    continue;
                }
                Panel sub = c as Panel;
                if (sub != null) ScanButtons(sub, known, found, depth + 1);
            }
        }

        static bool SkipName(string n)
        {
            string l = n.ToLowerInvariant();
            return l.Contains("talk") || l.Contains("exit") || l.Contains("close") || l.Contains("cancel") || l.Contains("goodbye");
        }

        // v0.44.5: mods' popup buttons that are plain vanilla services get the vanilla wording ("repair my gear?").
        // v0.48.4: a "Custom" service (another mod's popup, e.g. Leave Guild) gets a real kind from its label when one fits.
        static string KindOrGuess(string kind, string label)
        {
            if (kind != "Custom" || string.IsNullOrEmpty(label)) return kind;
            return GuessKind(label);
        }

        static readonly HashSet<string> customKindsLogged = new HashSet<string>();
        static string GuessKind(string name)
        {
            string l = name.ToLowerInvariant().Replace(" ", "");
            // v0.48.4: other mods' service labels -> kinds with their own rows (writer, ServiceLines.txt)
            if (l.Contains("leave") || l.Contains("quit") || l.Contains("resign")) return "LeaveGuild";
            if (l.Contains("recharge")) return "Recharge";
            if (l.Contains("upgrade") || l.Contains("improve")) return "Upgrade";
            if (l.Contains("travel") || l.Contains("transport") || l.Contains("passage") || l.Contains("ship")) return "Travel";
            if (l.Contains("hire") || l.Contains("companion")) return "Hire";
            if (l.Contains("heal")) return "Heal";
            if (l.Contains("bless")) return "Bless";
            if (l.Contains("order") || l.Contains("commission")) return "Commission";
            if (l.Contains("craft") || l.Contains("forge") || l.Contains("smith")) return "Craft";
            if (l.Contains("fine") || l.Contains("bounty") || l.Contains("pay")) return "PayFine";
            if (l.Contains("horse") || l.Contains("stable") || l.Contains("mount")) return "Stable";
            if (l.Contains("join")) return "Join";
            if (l.Contains("donat")) return "Donate";
            if (l.Contains("cure")) return "CureDisease";
            if (l.Contains("bank")) return "Banking";
            if (l.Contains("teleport")) return "Teleport";
            if (l.Contains("enchant")) return "MakeMagicItems";
            if (l.Contains("potion")) return "BuyPotions";
            if (l.Contains("spell")) return "BuySpells";
            if (l.Contains("food") || l.Contains("drink")) return "Food";
            if (l.Contains("repair")) return "Repair";
            if (l.Contains("sell")) return "Sell";
            if (l.Contains("buy") || l.Contains("trade") || l.Contains("wares")) return "Buy";
            if (l.Contains("identify")) return "Identify";
            if (l.Contains("train")) return "Training";
            if (customKindsLogged.Add(name)) Debug.Log(LogTag + "Service kind Custom: " + name);   // v0.60.9: once per name   // v0.48.4 (writer): so new kinds can be added
            return "Custom";
        }

        static string ButtonName(Button b, string field)
        {
            if (b.Label != null && !string.IsNullOrEmpty(b.Label.Text)) return b.Label.Text.Trim();
            string n = field.TrimStart('_');
            if (n.EndsWith("Button", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 6);
            if (n.Length == 0) return null;
            n = System.Text.RegularExpressions.Regex.Replace(n, "(?<=[a-z])(?=[A-Z])", " ");
            return char.ToUpperInvariant(n[0]) + n.Substring(1).ToLowerInvariant();
        }

        void OnTalkOpenedOverService()
        {
            serviceTalkOpened = true;
            ShowServicePopup(false);
            if (menuPrompt != null)
            {
                ConversationLayout layout = CurrentLayout();
                if (layout != null)
                    layout.AddNpcLine(menuPrompt);
                menuPrompt = null;
            }
        }

        void ShowServicePopup(bool show)
        {
            if (servicePopup == null)
                return;
            if (servicePopup.NativePanel != null)
                servicePopup.NativePanel.Enabled = show;
            if (servicePopup.ParentPanel != null)
            {
                if (!show)
                {
                    servicePopupBackColor = servicePopup.ParentPanel.BackgroundColor;
                    servicePopup.ParentPanel.BackgroundColor = Color.clear;
                }
                else
                {
                    servicePopup.ParentPanel.BackgroundColor = servicePopupBackColor;
                }
            }
        }

        void ClearService(bool restore)
        {
            if (restore && serviceTalkOpened)
                ShowServicePopup(true);
            servicePopup = null;
            inPlaceFollowUp = null;
            serviceTalkOpened = false;
            menuPrompt = null;
            CurrentServices.Clear();
            ServicesVersion++;
        }

        // Called by the layout when a service row is clicked.
        public void UseService(ServiceEntry entry)
        {
            if (entry == null || (entry.Button == null && entry.Run == null) || servicePopup == null)
                return;
            Log("Using service '{0}'.", entry.Label);
            // v0.24.2 (user): refusals stay in the conversation. Services the NPC would turn down (members only,
            // rank too low, no spellbook, no ingredients) are answered here as a line instead of leaving the
            // conversation for a message box over the popup.
            if (TryJoinInConversation(servicePopup, entry))   // v0.26.0: the join offer is spoken, Yes/No as answers
                return;
            string refusal = ServiceRefusal(servicePopup, entry);
            if (refusal != null)
            {
                Log("Service '{0}' refused in conversation: {1}", entry.Label, refusal);
                ConversationLayout layout = CurrentLayout();
                if (layout != null)
                {
                    layout.AddPlayerLine(entry.SaidAs ?? entry.Label);
                    layout.AddNpcLine(refusal);
                }
                return;
            }
            if (TryQuestInConversation(servicePopup, entry))
                return;
            RunService(entry);
        }

        // v0.44.0: opens the service itself (closes the conversation over the hidden popup and presses its button).
        void RunService(ServiceEntry entry)
        {
            if (entry == null || servicePopup == null) return;
            // v0.75.1 CM Auto Test sandbox: guild joins/leaves through the vanilla or another mod's window, and
            // training, room rent, travel and teleport (they pass game time or move the player) are recorded, not run.
            if ((entry.Kind == "Join" || entry.Kind == "LeaveGuild") && CMTest.Block(entry.Kind == "Join" ? "GuildJoin" : "GuildLeave", entry.Label)) return;
            if ((entry.Kind == "Training" || entry.Kind == "Room" || entry.Kind == "Travel" || entry.Kind == "Teleport") && CMTest.Block("TimePass", entry.Kind)) return;
            if (!entry.Quest && entry.Kind != "Join" && entry.Kind != "LeaveGuild")
                AboutTalk.NoteService(entry.Label);   // v0.61.0 (user): a used service stays in this NPC's info panel
            if (RunInPlace(entry)) return;   // v0.48.1: the conversation stays open; the service runs under it
            DaggerfallPopupWindow popup = servicePopup;
            DaggerfallTalkWindow talk = activeWindow;
            ClearService(true);
            if (talk != null && DaggerfallUI.UIManager.TopWindow == talk)
                talk.CloseWindow();
            if (DaggerfallUI.UIManager.TopWindow != popup)
                Debug.Log(LogTag + "Service '" + entry.Label + "': its window " + popup.GetType().Name + " is gone; nothing to run.");
            if (DaggerfallUI.UIManager.TopWindow == popup)
            {
                if (!entry.Quest)
                    BeginFollowUp(popup, entry);   // v0.47.0: whatever the service opens next is answered in the talk
                if (entry.FromMenu)
                    hudSeenAt = Time.realtimeSinceStartup;   // a follow-up menu the pick opens comes back into the conversation
                if (entry.Run != null)
                    entry.Run();
                else
                    entry.Button.TriggerMouseClick();
            }
        }

        // The line the service popup would show in a message box instead of opening the service; null = it opens.
        static string ServiceRefusal(DaggerfallPopupWindow popup, ServiceEntry entry)
        {
            try
            {
                DaggerfallGuildServicePopupWindow gp = popup as DaggerfallGuildServicePopupWindow;
                if (gp == null || entry.Button == null)
                    return null;
                FieldInfo bf = FindField(gp.GetType(), "serviceButton");
                if (bf == null || !ReferenceEquals(bf.GetValue(gp), entry.Button))
                    return null;
                FieldInfo gf = FindField(gp.GetType(), "guild");
                FieldInfo sf = FindField(gp.GetType(), "service");
                IGuild guild = gf != null ? gf.GetValue(gp) as IGuild : null;
                if (guild == null || sf == null)
                    return null;
                GuildServices service = (GuildServices)sf.GetValue(gp);
                if (!guild.CanAccessService(service))
                {
                    if (guild.IsMember())
                        return TokensText(DaggerfallUnity.Instance.TextProvider.GetRandomTokens(DaggerfallGuildServicePopupWindow.InsufficientRankId), guild);
                    return TextManager.Instance.GetLocalizedText("serviceMembersOnly");
                }
                if (Services.GetCustomGuildService((int)service, out Services.CustomGuildService custom))
                    return null;
                PlayerEntity pe = GameManager.Instance.PlayerEntity;
                if (service == GuildServices.MakeSpells && !pe.Items.Contains(ItemGroups.MiscItems, (int)MiscItems.Spellbook))
                    return TextManager.Instance.GetLocalizedText("noSpellbook");
                if (service == GuildServices.MakePotions)
                {
                    foreach (ItemCollection c in new[] { pe.Items, pe.WagonItems })
                        for (int i = 0; i < c.Count; i++)
                            if (c.GetItem(i).IsIngredient)
                                return null;
                    return TokensText(DaggerfallUnity.Instance.TextProvider.GetRSCTokens(DaggerfallGuildServicePopupWindow.NoPotionIngredients), null);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ConversationMode] Service refusal check failed: " + e.Message);
            }
            return null;
        }

        static string TokensText(TextFile.Token[] tokens, IMacroContextProvider mcp)
        {
            if (tokens == null)
                return null;
            if (mcp != null)
                MacroHelper.ExpandMacros(ref tokens, mcp);
            var sb = new System.Text.StringBuilder();
            foreach (TextFile.Token t in tokens)
            {
                if (!string.IsNullOrEmpty(t.text))
                    sb.Append(t.text.Trim()).Append(' ');
            }
            string r = sb.ToString().Trim();
            return r.Length > 0 ? r : null;
        }

        static string SentenceCase(string s)
        {
            return string.IsNullOrEmpty(s) ? s : Txt.NoCaps(s);
        }

        static FieldInfo FindField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (fi != null)
                    return fi;
            }
            return null;
        }

        // ---------------- Disposition ----------------
        // Same value DynamicPortraits uses for its mood: TalkManager's reaction to the player, overridden by the
        // first faction up the NPC's faction chain whose reputation is <= -10 or >= 40. Mood -1 angry, 0, 1 happy.
        static FieldInfo reactionField;
        static bool reactionSearched;
        public static int Disposition(out int mood)
        {
            int eff = 0, shown = 0;
            TalkManager tm = TalkManager.Instance;
            try
            {
                if (!reactionSearched)
                {
                    reactionSearched = true;
                    reactionField = typeof(TalkManager).GetField("reactionToPlayer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                if (tm != null && reactionField != null)
                    eff = (int)reactionField.GetValue(tm);
                eff = NpcDisposition.Effective(eff);   // v0.25.0: vanilla + this NPC's opinion
                shown = eff;
                if (tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null
                    && GameManager.Instance != null && GameManager.Instance.PlayerEntity != null)
                {
                    int id = tm.StaticNPC.Data.factionID;
                    for (int guard = 0; id != 0 && guard < 32; guard++)
                    {
                        DaggerfallConnect.Arena2.FactionFile.FactionData d;
                        GameManager.Instance.PlayerEntity.FactionData.GetFactionData(id, out d);
                        if (d.id == 0)
                            break;
                        if (d.rep <= -10 || d.rep >= 40)
                        {
                            eff = d.rep;
                            break;
                        }
                        id = d.parent;
                    }
                }
            }
            catch { }
            mood = eff <= -10 ? -1 : eff >= 40 ? 1 : 0;
            if (Refused)
                mood = -1;
            // v0.25.0: the number is the combined disposition; the faction-rep override above only picks the mood
            // (same rule as Dynamic Portraits).
            return shown;
        }

        // ---------------- Refused NPCs ----------------
        public static bool Refused;
        public static int RefusalRecord;

        public bool AlwaysTalkActive
        {
            get { return alwaysTalk && mode == 0; }
        }

        public bool FlavourActive
        {
            get { return (RefusalLines.Enabled || RefusalLines.GreetingsEnabled) && mode == 0; }
        }
    }

    public static class TalkPatches
    {
        // v0.23.7: true while a conversation hides HUD mods; gated OnGUI methods are skipped.
        public static bool SuppressModGui;
        public static bool OnGui_Prefix() { return !SuppressModGui; }

        public static bool AbsorbMessageBoxes = true;   // Window > PopupsInConversation (v0.22.2)

        static float lastButtonClick = -1f;
        // v0.86.8: the game's asset unload on a window close waits until the talk's zoom-out has settled.
        public static bool UnloadUnused_Prefix()
        {
            try { return !ConversationModeMain.DeferUnload(); } catch { return true; }
        }

        public static bool PlayOneShot_Prefix(DaggerfallWorkshop.SoundClips clip)
        {
            if (clip != DaggerfallWorkshop.SoundClips.ButtonClick)
                return true;
            float now = Time.realtimeSinceStartup;
            if (now - lastButtonClick < 0.1f)
                return false;
            lastButtonClick = now;
            return true;
        }

        public static void MessageBox_Postfix(string message, DaggerfallWorkshop.Utility.IMacroContextProvider mcp, DaggerfallMessageBox __result)
        {
            Absorb(message, mcp, __result);
        }

        public static void MessageBoxLines_Postfix(string[] message, DaggerfallWorkshop.Utility.IMacroContextProvider mcp, DaggerfallMessageBox __result)
        {
            Absorb(message != null ? string.Join(" ", message) : null, mcp, __result);
        }

        // Only a buttonless box opened right over the conversation's own talk window, with plain text (no macros).
        static void Absorb(string text, DaggerfallWorkshop.Utility.IMacroContextProvider mcp, DaggerfallMessageBox box)
        {
            try
            {
                if (!AbsorbMessageBoxes || box == null || mcp != null || string.IsNullOrEmpty(text))
                    return;
                if (ModMenus.Running) return;   // v0.99.42: a box from another mod's row is answered by ModMenus.cs (SettleModStack)
                ConversationModeMain m = ConversationModeMain.Instance;
                DaggerfallTalkWindow talk = m != null ? m.ActiveTalkWindow : null;
                if (talk == null || box.PreviousWindow != talk || text.IndexOf('%') >= 0)
                    return;
                // v0.93.0 (one sentence per message, global): the box's text is said by the NPC like any other line (paced
                // after the current one, split into sentences by the layout, one history entry). Setting off = the old notice.
                if (ConversationLayout.OneSentence && m.CurrentLayout() != null)
                    m.SayLines(new List<string> { text.Trim() }, null);
                else
                    ConversationLayout.Notice(text.Trim());
                if (DaggerfallUI.UIManager.TopWindow == box)
                    box.CloseWindow();
                Debug.Log("[ConversationMode] Message box shown in the conversation: " + text.Trim());
            }
            catch (Exception ex)
            {
                Debug.Log("[ConversationMode] Message box catch: " + ex.Message);
            }
        }

        const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const int DislikeGreeting = 7206;

        static object Get(object o, string f)
        {
            return typeof(TalkManager).GetField(f, Inst).GetValue(o);
        }

        static void Set(object o, string f, object v)
        {
            typeof(TalkManager).GetField(f, Inst).SetValue(o, v);
        }

        static object Call(object o, string m, params object[] args)
        {
            return typeof(TalkManager).GetMethod(m, Inst).Invoke(o, args);
        }

        public static string Expand(TalkManager tm, int record)
        {
            return (string)Call(tm, "ExpandRandomTextRecord", record);
        }

        // Replaces TalkManager.TalkToNpc (private). Same steps, minus the two places where a refusal
        // shows a message box instead of the window.
        // Dynamic Portraits: a refusing NPC shows its angry (_Ang) variant; DP falls back to neutral when there is none.
        // Dynamic Portraits decides Lower from the camera pitch; a click inside the Lower square overrides it.
        public static void DpMood_Postfix(ref string __result)
        {
            if (ConversationModeMain.Refused)
                __result = "_Ang";
        }

        public static bool TalkToNpc_Prefix(TalkManager __instance)
        {
            FreezeWatch.Arm("TalkToNpc (greeting / refusal)");
            Witness.OnTalkOpen(__instance);   // v0.76.0 system 8: what this NPC saw the player do (opinion first, line later)
            NpcDisposition.ApplyAtTalk(__instance);   // v0.25.0 SharedDisposition: before greeting / refusal
            HarmonyLoader.TryPatchDynamicPortraits();
            HarmonyLoader.TryPatchTalkWindow();
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null)
                return true;
            ConversationModeMain.SyncDpClickSetting();
            if (!m.AlwaysTalkActive && !m.FlavourActive)
                return true;
            if (!m.AlwaysTalkActive)
                return VanillaTalkWithFlavour(__instance, m);
            try
            {
                string suppress;
                var racial = GameManager.Instance.PlayerEffectManager.GetRacialOverrideEffect();
                if (racial != null && racial.GetSuppressTalk(out suppress))
                    return true;

                ConversationModeMain.Refused = false;
                Prejudice.ForcedBrush = false;
                BrushReason.Clear();   // v0.89.0
                RefusalLines.LastGreeting = null;
                int reaction = (int)Get(__instance, "reactionToPlayer");
                bool wasRejected = (bool)Get(__instance, "alreadyRejectedOnce");
                // v0.20.3 (user): an NPC that ended the conversation can be talked to again (with a grudge, see Retaliation.Assess).
                // v0.37.0: an NPC persuaded to talk today stays open for the rest of the day.
                bool persuaded = SocialActs.OpenToday(__instance);
                bool hard = !persuaded && (reaction < -20 || wasRejected);

                string greeting = hard ? null : (string)Call(__instance, "GetNPCQuestGreeting");
                int record = 0;
                bool refused = hard;
                bool fearRefused = false, rolledNo = false;   // v0.89.0 brush-off reason
                if (string.IsNullOrEmpty(greeting))
                {
                    Set(__instance, "alreadyRejectedOnce", false);
                    record = (int)Call(__instance, "GetNPCGreetingRecord");
                    bool rejectedNow = (bool)Get(__instance, "alreadyRejectedOnce");
                    Set(__instance, "alreadyRejectedOnce", wasRejected || rejectedNow);
                    if (persuaded) { rejectedNow = false; Set(__instance, "alreadyRejectedOnce", false); }
                    if (hard && !rejectedNow)
                        record = DislikeGreeting;
                    refused = hard || rejectedNow;
                    rolledNo = rejectedNow && !hard;
                    // v0.66.0 race prejudice: a hostile NPC may refuse the player's race outright today (Web [Sum:PrejudiceRefuseChance])
                    Prejudice.ForcedBrush = false;
                    // v0.99.4: never for a quest NPC (this mod's own refusals; the game's are kept)
                    bool questNpc = __instance.CurrentNPCType == TalkManager.NPCType.Static && Retaliation.IsQuestNpcObject(__instance.StaticNPC);
                    if (!refused && !persuaded && !questNpc && Prejudice.Refuses(__instance))
                    {
                        refused = true;
                        Prejudice.ForcedBrush = true;
                        record = DislikeGreeting;
                    }
                    // v0.76.0 system 8: a witness of something serious may be too frightened to talk for a while
                    if (!refused && !persuaded && !questNpc && Witness.Fears(__instance))
                    {
                        refused = true;
                        record = DislikeGreeting;
                        fearRefused = true;
                    }
                    greeting = Expand(__instance, record);
                    if (!refused)
                        greeting = FlavourGreeting(__instance, greeting);
                }

                ConversationModeMain.Refused = refused;
                ConversationModeMain.RefusalRecord = record;
                if (refused) BrushReason.Note(Prejudice.ForcedBrush, fearRefused, hard, rolledNo);   // v0.89.0: what a paid answer reveals
                ConversationLayout.PortraitIsLower = false;   // known once the portrait shows
                ContextualResponses.EarlierSaid = false;
                if (refused)
                {
                    string flavour = RefusalLines.Pick(__instance);
                    if (!string.IsNullOrEmpty(flavour))
                        greeting = flavour;
                    // v0.60.6 (user): only a cause the player knows allows a sorry. When today's lower opinion comes
                    // from the player's own acts, the NPC says so; a plain random brush-off offers no apology.
                    try
                    {
                        SocialNpcRecord rec = Social.Record(__instance, false);
                        bool earlier = rec != null && (NpcDisposition.NetToday(rec.Key) < 0 || (rec.Day == Social.Today() && (rec.Busted > 0 || rec.Dismissed > 0)));
                        if (earlier && Social.Enabled)
                        {
                            greeting = RefusalLines.PickEarlier(__instance);
                            ContextualResponses.EarlierSaid = true;
                            if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Brush-off is about earlier today (opinion " + NpcDisposition.NetToday(rec.Key) + " today, busted " + rec.Busted + ", dismissed " + rec.Dismissed + ").");
                        }
                        else Debug.Log("[ConversationMode] Brush-off is random (nothing the player did today): no apology.");
                    }
                    catch (Exception ex) { Debug.Log("[ConversationMode] Brush-off cause: " + ex.Message); }
                }
                Set(__instance, "npcGreetingText", greeting);

                if (!(bool)Get(__instance, "sameTalkTargetAsBefore"))
                    __instance.ResetNPCKnowledge();

                DaggerfallUI.UIManager.PushWindow(DaggerfallUI.Instance.TalkWindow);

                Set(__instance, "lastToneIndex", -1);
                int[] tones = (int[])Get(__instance, "toneReactionForTalkSession");
                tones[0] = tones[1] = tones[2] = 0;

                if (refused)
                {
                    Debug.Log("[ConversationMode] NPC refuses to talk; opening the window with the brush-off line.");
                    ContextualResponses.RefusedAtGreeting = true;   // v0.40.0: raised once the conversation's context exists
                }
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError("[ConversationMode] TalkToNpc patch failed, using vanilla: " + e);
                ConversationModeMain.Refused = false;
                return true;
            }
        }

        // AlwaysTalk off: vanilla behaviour (refusals stay a message box), but the box shows a flavour line.
        static bool VanillaTalkWithFlavour(TalkManager tm, ConversationModeMain m)
        {
            if (!m.FlavourActive)
                return true;
            try
            {
                ConversationModeMain.Refused = false;
                ConversationLayout.PortraitIsLower = false;
                RefusalLines.LastGreeting = null;
                string suppress;
                var racial = GameManager.Instance.PlayerEffectManager.GetRacialOverrideEffect();
                if (racial != null && racial.GetSuppressTalk(out suppress))
                    return true;

                int reaction = (int)Get(tm, "reactionToPlayer");
                if (reaction < -20 || (bool)Get(tm, "alreadyRejectedOnce"))
                {
                    string f = RefusalLines.Pick(tm);
                    if (string.IsNullOrEmpty(f))
                        return true;
                    DaggerfallUI.MessageBox(f);
                    return false;
                }

                string greeting = (string)Call(tm, "GetNPCQuestGreeting");
                if (string.IsNullOrEmpty(greeting))
                {
                    int record = (int)Call(tm, "GetNPCGreetingRecord");
                    if ((bool)Get(tm, "alreadyRejectedOnce"))
                    {
                        string f = RefusalLines.Pick(tm);
                        if (!string.IsNullOrEmpty(f))
                            DaggerfallUI.MessageBox(f);
                        else
                            DaggerfallUI.MessageBox(DaggerfallWorkshop.DaggerfallUnity.Instance.TextProvider.GetRandomTokens(record));
                        return false;
                    }
                    greeting = FlavourGreeting(tm, Expand(tm, record));
                }
                Set(tm, "npcGreetingText", greeting);
                if (!(bool)Get(tm, "sameTalkTargetAsBefore"))
                    tm.ResetNPCKnowledge();
                DaggerfallUI.UIManager.PushWindow(DaggerfallUI.Instance.TalkWindow);
                Set(tm, "lastToneIndex", -1);
                int[] tones = (int[])Get(tm, "toneReactionForTalkSession");
                tones[0] = tones[1] = tones[2] = 0;
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError("[ConversationMode] TalkToNpc flavour patch failed, using vanilla: " + e);
                return true;
            }
        }

        // Greeting of a willing NPC (not a quest greeting): a line from GreetingLines.txt matching the mood
        // Dynamic Portraits shows (angry / neutral / happy), else the vanilla greeting.
        // v0.91.0 (CureTalk.cs): around the guild popup's OnPush (free healing / attribute box of temple members)
        // v0.92.3 (perf thread, Player-prev.log): vanilla TalkManager.GetFactionName casts GetGuild(HolyOrder, building faction)
        // to Temple. When the building is not a Divine's temple (outdoors, a mod or test NPC, faction 0) GetGuild returns a
        // non-member guild, the cast throws inside the greeting macro and the talk never opens (vanilla fails the same way).
        // Then the NPC's own faction name stands in. Everything else runs the vanilla method.
        static FieldInfo npcDataField;
        public static bool GetFactionName_Prefix(TalkManager __instance, ref string __result)
        {
            try
            {
                if (npcDataField == null) npcDataField = typeof(TalkManager).GetField("npcData", Inst);
                var nd = npcDataField != null ? npcDataField.GetValue(__instance) as TalkManager.NPCData : null;
                if (nd == null || nd.guildGroup != FactionFile.GuildGroups.HolyOrder) return true;
                IGuild g = GameManager.Instance.GuildManager.GetGuild(nd.guildGroup, (int)GameManager.Instance.PlayerEnterExit.FactionID);
                if (g is Temple) return true;
                __result = !string.IsNullOrEmpty(nd.factionData.name) ? nd.factionData.name : (nd.pcFactionName ?? "");
                return false;
            }
            catch { return true; }
        }

        public static bool GuildPopupOnPush_Prefix(DaggerfallGuildServicePopupWindow __instance)
        {
            try { CureTalk.BeforePopupPush(__instance); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Cure: popup prefix: " + e.Message); }
            return true;
        }
        public static void GuildPopupOnPush_Postfix(DaggerfallGuildServicePopupWindow __instance)
        {
            try { CureTalk.AfterPopupPush(__instance); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Cure: popup postfix: " + e.Message); }
        }

        static string FlavourGreeting(TalkManager tm, string vanilla)
        {
            string g = FlavourGreetingInner(tm, vanilla);
            try { return CureTalk.GreetAdd(tm, g); }   // v0.91.0: a temple member's free healing, said after the greeting
            catch { return g; }
        }

        static string FlavourGreetingInner(TalkManager tm, string vanilla)
        {
            try
            {
                if (!string.IsNullOrEmpty(ConversationModeMain.FollowUpGreeting))
                {
                    // v0.47.0: the conversation reopened for a service's follow-up: the NPC says what the window said.
                    string f = ConversationModeMain.FollowUpGreeting;
                    ConversationModeMain.FollowUpGreeting = null;
                    RefusalLines.LastGreeting = f;
                    return f;
                }
                int mood;
                ConversationModeMain.Disposition(out mood);
                // The portrait isn't chosen yet: not Lower for now (swapped by the layout if a Lower portrait shows).
                ConversationLayout.PortraitIsLower = false;
                string g = SocialActs.ScaredGreeting(tm) ?? Recognition.Greeting(tm, mood) ?? RefusalLines.PickGreeting(tm, mood, false);   // v0.37.0, v0.51.0 recognition
                // v0.75.0 ripple: a child warned about the player greets warily
                string cw = Ripple.Line(tm, "Greet");
                if (!string.IsNullOrEmpty(cw)) g = cw;
                // v0.76.0 system 8: a witness speaks of what it saw instead of the greeting
                string wl = Witness.GreetLine(tm, mood);
                if (!string.IsNullOrEmpty(wl)) g = wl;
                // v0.76.1 system 9: otherwise what the town / region says about the player may colour the opening
                else if (string.IsNullOrEmpty(cw)) { string al = AreaOpinion.GreetLine(tm); if (!string.IsNullOrEmpty(al)) g = al; }
                // v0.74.0 system 7 (moment A): a bonded NPC may recall one key memory right after its greeting
                if (!string.IsNullOrEmpty(g)) { string mem = LongMemory.GreetLine(tm, mood); if (!string.IsNullOrEmpty(mem)) g = g + " " + mem; }
                RefusalLines.LastGreeting = string.IsNullOrEmpty(g) ? null : g;
                RefusalLines.LastGreetingMood = mood;
                // v0.66.0 race prejudice: a remark on the player's race before the greeting (Web [Sum:PrejudiceChance] Greet)
                string pre = Prejudice.Maybe(tm, "Greet");
                if (!string.IsNullOrEmpty(pre)) return pre + " " + (string.IsNullOrEmpty(g) ? vanilla : g);
                // v0.79.0 day mood: otherwise a short aside about the NPC's day before the greeting (once per NPC per day)
                if (string.IsNullOrEmpty(cw) && string.IsNullOrEmpty(wl))
                {
                    string ho = Holidays.GreetAside(tm);   // v0.88.0 holidays: the occasion wins over the day mood (one aside per greeting)
                    if (!string.IsNullOrEmpty(ho)) return ho + " " + (string.IsNullOrEmpty(g) ? vanilla : g);
                    string dm = DayMood.GreetAside(tm);
                    if (!string.IsNullOrEmpty(dm)) return dm + " " + (string.IsNullOrEmpty(g) ? vanilla : g);
                }
                return string.IsNullOrEmpty(g) ? vanilla : g;
            }
            catch { return vanilla; }
        }

        // Vanilla "doesn't like you and won't say" answers (per social group, directions and other topics).
        static readonly int[] DislikeBrushOffs = { 7250, 7251, 7252, 7253, 7304 };

        public static bool ExpandRandomTextRecord_Prefix(TalkManager __instance, int recordIndex, ref string __result)
        {
            if (Array.IndexOf(DislikeBrushOffs, recordIndex) < 0)
                return true;
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null || !m.FlavourActive)
                return true;
            string f = RefusalLines.Pick(__instance);
            if (string.IsNullOrEmpty(f))
                return true;
            __result = f;
            return false;
        }

        // Every answer that reaches the conversation list (vanilla topics, Advanced Dialogue's own topics, news)
        // passes here; a refusing NPC gets a brush-off instead. Lines GetAnswerText already picked pass through.
        // v0.99.36 PRISONER OVERHAUL E (user go 12-23 08:57 local, with the rule "quest NPCs must be respected"): a Role
        // Prisoner may answer a directions / place / person / thing / organisation question with a "I've been locked up" line
        // (Web [Sum:PrisonerAnswerLimit], Choice = the question type). NEVER Work (quest offers), News (rumours carry quest
        // hints), any Quest* question, or a quest NPC; the vanilla quest and service flow is untouched.
        static readonly Dictionary<string, string[]> PrisonerAnswerFb = new Dictionary<string, string[]>
        {
            { "Ask:Prisoner", new[] { "I've been locked up here. I wouldn't know.", "How would I know? I haven't seen daylight in a while.", "Ask someone who isn't chained up." } },
        };
        internal static string PrisonerAnswer(SocialContext c, string answer)
        {
            if (string.IsNullOrEmpty(answer) || !Retaliation.IsBound(c) || Retaliation.IsQuestNpc(c)) return answer;
            TalkManager tm = TalkManager.Instance;
            TalkManager.ListItem li = tm != null ? tm.CurrentQuestionListItem : null;
            if (li == null || li.type != TalkManager.ListItemType.Item) return answer;
            TalkManager.QuestionType qt = li.questionType;
            if (qt != TalkManager.QuestionType.LocalBuilding && qt != TalkManager.QuestionType.Regional && qt != TalkManager.QuestionType.Person
                && qt != TalkManager.QuestionType.Thing && qt != TalkManager.QuestionType.OrganizationInfo) return answer;
            string type = qt.ToString();
            float chance = Web.Sum("PrisonerAnswerLimit", c, 0f, Web.NoBuiltIn, null, null, ConversationModeMain.CurTone(), type);
            float roll = SocialActs.Roll(c, "prisonerask:" + type + ":" + li.caption);
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Prisoner answer ({0}): chance {1:0.00}, roll {2:0.00}.", type, chance, roll));
            if (roll >= chance) return answer;
            int mood;
            ConversationModeMain.Disposition(out mood);
            string m = Face.LineMood(mood);
            string[] fb = PrisonerAnswerFb["Ask:Prisoner"];
            string line = ContextualResponses.FindKeys(c, new List<string> { "Ask:Prisoner:" + type + ":" + m, "Ask:Prisoner:" + type, "Ask:Prisoner:" + m, "Ask:Prisoner" },
                fb[UnityEngine.Random.Range(0, fb.Length)]);
            Debug.Log("[ConversationMode] Prisoner answer: a " + type + " question answered as a prisoner.");
            return RefusalLines.PlayerTokens(line);
        }

        public static void QAPair_Prefix(string question, ref string answer)
        {
            if (ConversationModeMain.Refused && answer != RefusalLines.LastLine)
            {
                try
                {
                    string f = RefusalLines.Pick(TalkManager.Instance);
                    if (!string.IsNullOrEmpty(f))
                        answer = f;
                }
                catch { }
            }
            // Social rules (Eyes up here) may react to the question; a bust replaces the answer (v0.23.14).
            try { answer = Social.Answer(question, answer); } catch { }
            // v0.67.13: the same question asked again today is noticed (AskRepeat.cs); not for brush-offs or deflections
            try
            {
                if (!Social.AnswerSwallowed && Social.Current != null && !Social.Current.Silent && !ConversationModeMain.Refused
                    && Time.frameCount - ContextualResponses.TierZeroFrame > 2)
                    answer = AskRepeat.Apply(Social.Current, answer);
            }
            catch (Exception ex) { Debug.LogWarning("[ConversationMode] Ask repeat: " + ex.Message); }
            // v0.99.36 PRISONER OVERHAUL E: a prisoner knows little of the world outside its cell
            try
            {
                if (!Social.AnswerSwallowed && Social.Current != null && !Social.Current.Silent && !ConversationModeMain.Refused
                    && Time.frameCount - ContextualResponses.TierZeroFrame > 2)
                    answer = PrisonerAnswer(Social.Current, answer);
            }
            catch (Exception ex) { Debug.LogWarning("[ConversationMode] Prisoner answer: " + ex.Message); }
            // v0.40.0 Contextual Responses: a brush-off (refusing NPC) or a vanilla tier-0 answer opens the response rows.
            try
            {
                if (!Social.AnswerSwallowed && Social.Current != null && !Social.Current.Silent)
                {
                    if (ConversationModeMain.Refused) ContextualResponses.Raise(Social.Current, ContextualResponses.Kind.Refused, "BrushOff");
                    else if (Time.frameCount - ContextualResponses.TierZeroFrame <= 2)
                    {
                        ContextualResponses.Raise(Social.Current, ContextualResponses.Kind.Deflect, "Tier");
                        TalkManager.ListItem li = TalkManager.Instance != null ? TalkManager.Instance.CurrentQuestionListItem : null;
                        string qq = question;
                        if (li != null) ContextualResponses.SetRetry("tier|" + question, () => { if (ConversationModeMain.Instance != null) ConversationModeMain.Instance.RetryVanilla(qq, li); });   // v0.49.0
                    }
                }
            }
            catch { }
            // Immersive mode: an answer that contains the NPC's name tells it to the player (not when swallowed).
            if (!Social.AnswerSwallowed)
                try { ImmersiveNames.OnAnswer(answer); } catch { }
        }

        // Immersive mode: the player's opening line must not use a name the player doesn't know yet.
        public static void PCGreeting_Postfix(TalkManager __instance, DaggerfallTalkWindow.TalkTone talkTone, ref string __result)
        {
            try { __result = ImmersiveNames.ScrubPlayerLine(__instance, talkTone, __result); } catch { }
        }

        // v0.37.0: a won persuasion, a taken bribe or a frightened NPC lifts the answer tier (0 brush-off, 1 plain,
        // 2 helpful) for that NPC for the day; a badly lost persuasion lowers it. Additive on vanilla's tone roll.
        public static void ReactionTier_Postfix(ref int __result)
        {
            try
            {
                int b = SocialActs.AnswerBonus();
                if (b != 0) __result = Mathf.Clamp(__result + b, 0, 2);
                if (ContextualResponses.ForceAnswer) __result = Mathf.Max(__result, 1);   // v0.49.0: a won retry
                ContextualResponses.TierZeroFrame = __result == 0 ? Time.frameCount : -10;   // v0.40.0 deflection
            }
            catch { }
        }

        // A refusing NPC answers every question with a brush-off.
        public static bool GetAnswerText_Prefix(TalkManager __instance, ref string __result)
        {
            if (!ConversationModeMain.Refused)
                return true;
            try
            {
                string flavour = RefusalLines.Pick(__instance);
                __result = !string.IsNullOrEmpty(flavour) ? flavour : Expand(__instance, ConversationModeMain.RefusalRecord);
                Face.Overlay("RefusedBrushOff", "Los", "refused NPC brush-off");
                return false;
            }
            catch
            {
                return true;
            }
        }
    }

    // Manual Harmony loader (same approach as DynamicPortraits): needs StreamingAssets/Mods/0Harmony.dll
    public static class HarmonyLoader
    {
        const string HarmonyAssemblyPath = "Mods/0Harmony.dll";
        const string HarmonyPatchId = "com.masterroshihehe.conversationmode";

        static bool applied;
        static object harmonyObj;   // non-null once patching works (the guard holds the real instance)
        // v0.77.0: every patch goes through the guard (provider's Harmony copy, patches checked and re-added)
        public static readonly HarmonyGuard Guard = new HarmonyGuard("[ConversationMode] ", HarmonyPatchId);
        static bool dpPatched;
        static float dpNextTry;

        // Dynamic Portraits decides its mood in DynamicPortraitsMain.GetReputationMoodTag (private); a postfix
        // makes it "_Ang" while the NPC refuses to talk. Tried until DP's assembly is found (or never, without DP).
        public static void TryPatchDynamicPortraits()
        {
            if (dpPatched || harmonyObj == null || Time.realtimeSinceStartup < dpNextTry)
                return;
            dpNextTry = Time.realtimeSinceStartup + 10f;
            try
            {
                Type dp = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    dp = a.GetType("DynamicPortraits.DynamicPortraitsMain", false);
                    if (dp != null) break;
                }
                if (dp == null)
                    return;
                dpPatched = true;
                MethodInfo original = dp.GetMethod("GetReputationMoodTag", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                MethodInfo postfix = typeof(TalkPatches).GetMethod("DpMood_Postfix", BindingFlags.Static | BindingFlags.Public);
                if (original == null || postfix == null || original.ReturnType != typeof(string))
                {
                    Debug.Log("[ConversationMode] Dynamic Portraits found, but its mood method is not; refusing NPCs keep their normal mood.");
                    return;
                }
                Guard.Apply(original, postfix, false);
                Debug.Log("[ConversationMode] Harmony patch applied: DynamicPortraitsMain.GetReputationMoodTag (angry portraits for refusing NPCs).");

            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Dynamic Portraits mood patch failed: " + ex.Message);
            }
        }

        // The answer-list method of the talk window in use (vanilla, or an override such as Advanced Dialogue's).
        static readonly HashSet<Type> qaPatched = new HashSet<Type>();
        public static void TryPatchTalkWindow()
        {
            if (harmonyObj == null)
                return;
            try
            {
                var w = DaggerfallUI.Instance != null ? DaggerfallUI.Instance.TalkWindow : null;
                if (w == null)
                    return;
                const BindingFlags Decl = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                for (Type t = w.GetType(); t != null && t != typeof(object); t = t.BaseType)
                {
                    MethodInfo original = t.GetMethod("SetQuestionAnswerPairInConversationListbox", Decl);
                    if (original == null || qaPatched.Contains(t))
                        continue;
                    qaPatched.Add(t);
                    Patch(original, "QAPair_Prefix");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Talk window answer patch failed: " + ex.Message);
            }
        }

        static float nextHarmonyTry;
        static bool harmonyMissingLogged;
        public static bool Applied { get { return applied; } }


        // v0.32.4 / DP 1.6.1: a Harmony provider mod (Daggerfall.Harmony) is installed: wait for ITS library and never
        // load a second 0Harmony.dll from disk. Two copies break mods that require exactly one shared library
        // (Sprite Sound Framework - Reverberated: "Expected one 0Harmony 2.4.2.0 shared with Daggerfall.Harmony").
        static bool HarmonyProviderModEnabled()
        {
            try
            {
                var mm = DaggerfallWorkshop.Game.Utility.ModSupport.ModManager.Instance;
                if (mm == null) return false;
                foreach (var m in mm.GetAllMods())
                {
                    if (m == null || !m.Enabled) continue;
                    string n = ((m.Title ?? "") + "|" + (m.FileName ?? "")).ToLowerInvariant();
                    if (n.Contains("harmony") && !n.Contains("conversation") && !n.Contains("portrait")) return true;
                }
            }
            catch { }
            return false;
        }

        // v0.32.7: Daggerfall.Harmony's SubModule.Start() calls UnpatchAll(null), which removes EVERY mod's patches.
        // Its GameObject is made in the same Start-stage init as ours, so its Start() runs on the next frame.
        // We patch from Update a couple of frames after our init, i.e. after that wipe. No checks run afterwards.
        public static int NotBeforeFrame = int.MaxValue;

        static bool providerWaitLogged;

        public static void ApplyPatches()
        {
            if (applied)
                return;
            if (Time.frameCount < NotBeforeFrame)
                return;
            if (Time.realtimeSinceStartup < nextHarmonyTry)
                return;
            nextHarmonyTry = Time.realtimeSinceStartup + 3f;
            try
            {
                // v0.13.1: use Harmony already loaded by another mod (a Harmony provider mod) first, else the DLL on disk.
                // v0.77.0: Daggerfall.Harmony's own copy wins over any other loaded copy; every copy is listed.
                Assembly harmonyAssembly = Guard.PickLoaded();
                if (harmonyAssembly == null && HarmonyProviderModEnabled())
                {
                    if (!providerWaitLogged) { providerWaitLogged = true; Debug.Log("[ConversationMode] Harmony provider mod enabled; waiting for its library (no second 0Harmony.dll)."); }
                    return;
                }
                if (harmonyAssembly == null)
                {
                    string fullPath = Path.Combine(Application.streamingAssetsPath, HarmonyAssemblyPath);
                    if (!File.Exists(fullPath))
                    {
                        if (!harmonyMissingLogged)
                        {
                            harmonyMissingLogged = true;
                            Debug.LogWarning("[ConversationMode] Harmony not loaded yet and no DLL at " + fullPath + "; retrying every few seconds.");
                        }
                        return;
                    }
                    harmonyAssembly = Assembly.LoadFrom(fullPath);
                }
                applied = true;
                if (!Guard.Init(harmonyAssembly)) return;
                harmonyObj = Guard;
                const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                Patch(
                    typeof(TalkManager).GetMethod("TalkToNpc", Inst, null, Type.EmptyTypes, null), "TalkToNpc_Prefix");
                Patch(
                    typeof(TalkManager).GetMethod("GetAnswerText", Inst), "GetAnswerText_Prefix");
                Patch(
                    typeof(TalkManager).GetMethod("ExpandRandomTextRecord", Inst, null, new[] { typeof(int) }, null), "ExpandRandomTextRecord_Prefix");
                PatchPostfix(
                    typeof(TalkManager).GetMethod("GetPCGreetingText", Inst), "PCGreeting_Postfix");
                PatchPostfix(
                    typeof(TalkManager).GetMethod("GetReactionToPlayer_0_1_2", Inst), "ReactionTier_Postfix");   // v0.37.0
                // v0.22.2: plain message boxes raised over the conversation (Advanced Dialogue's "You bought X an
                // ale", "not enough gold", ...) become a notice line inside the conversation.
                PatchPostfix(
                    typeof(DaggerfallUI).GetMethod("MessageBox", new[] { typeof(string), typeof(bool), typeof(DaggerfallWorkshop.Utility.IMacroContextProvider) }), "MessageBox_Postfix");
                // v0.22.6: the talk window's own handlers each play the click, so one press of ours that drives two or
                // three of its buttons (Places = Where is + Location) clicked 2-3 times. Clicks closer than 0.1 s merge.
                Patch(
                    typeof(DaggerfallWorkshop.DaggerfallGC).GetMethod("ThrottledUnloadUnusedAssets", BindingFlags.Static | BindingFlags.Public), "UnloadUnused_Prefix");   // v0.86.8
                Patch(
                    typeof(DaggerfallUI).GetMethod("PlayOneShot", new[] { typeof(DaggerfallWorkshop.SoundClips) }), "PlayOneShot_Prefix");
                PatchPostfix(
                    typeof(DaggerfallUI).GetMethod("MessageBox", new[] { typeof(string[]), typeof(DaggerfallWorkshop.Utility.IMacroContextProvider) }), "MessageBoxLines_Postfix");
                // v0.92.3: vanilla GetFactionName throws for a HolyOrder NPC outside a Divine's temple (talk never opened)
                Patch(typeof(TalkManager).GetMethod("GetFactionName", Inst, null, Type.EmptyTypes, null), "GetFactionName_Prefix");
                // v0.91.0: a temple member's free healing and attribute box move into the conversation (CureTalk.cs)
                Patch(
                    typeof(DaggerfallGuildServicePopupWindow).GetMethod("OnPush", Inst, null, Type.EmptyTypes, null), "GuildPopupOnPush_Prefix");
                PatchPostfix(
                    typeof(DaggerfallGuildServicePopupWindow).GetMethod("OnPush", Inst, null, Type.EmptyTypes, null), "GuildPopupOnPush_Postfix");
            }
            catch (Exception ex)
            {
                Debug.LogError("[ConversationMode] Error applying Harmony patches: " + ex);
            }
        }

        static void PatchPostfix(MethodInfo original, string postfixName)
        {
            MethodInfo postfix = typeof(TalkPatches).GetMethod(postfixName, BindingFlags.Static | BindingFlags.Public);
            if (original == null || postfix == null)
            {
                Debug.LogError("[ConversationMode] Patch target not found for " + postfixName);
                return;
            }
            Guard.Apply(original, postfix, false);
            Debug.Log("[ConversationMode] Harmony patch applied: " + original.DeclaringType.Name + "." + original.Name + " (postfix)");
        }

        // v0.23.7: HUD mods that draw in OnGUI are silenced by a prefix on their OnGUI instead of disabling the
        // component. Disabling ran their OnDisable/OnEnable (minimaps, music, torches rebuild there): the re-enable
        // after a conversation was the exit stutter. Patched once per type, from the prewarm, one type per call.
        static readonly HashSet<Type> guiGated = new HashSet<Type>();
        static readonly HashSet<Type> guiFailed = new HashSet<Type>();
        public static bool IsGuiGated(Type t) { return guiGated.Contains(t); }
        public static bool IsGuiHandled(Type t) { return guiGated.Contains(t) || guiFailed.Contains(t); }
        public static bool GateOnGui(Type t)
        {
            if (harmonyObj == null || t == null) return false;
            if (guiGated.Contains(t)) return true;
            if (guiFailed.Contains(t)) return false;
            try
            {
                MethodInfo m = t.GetMethod("OnGUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null || m.IsAbstract || m.GetMethodBody() == null) { guiFailed.Add(t); return false; }
                MethodInfo prefix = typeof(TalkPatches).GetMethod("OnGui_Prefix", BindingFlags.Static | BindingFlags.Public);
                Guard.Apply(m, prefix, true);
                guiGated.Add(t);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] OnGUI gate for " + t.FullName + " failed: " + ex.Message);
                guiFailed.Add(t);   // don't retry; that type falls back to being disabled
                return false;
            }
        }

        static void Patch(MethodInfo original, string prefixName)
        {
            MethodInfo prefix = typeof(TalkPatches).GetMethod(prefixName, BindingFlags.Static | BindingFlags.Public);
            if (original == null || prefix == null)
            {
                Debug.LogError("[ConversationMode] Patch target not found for " + prefixName);
                return;
            }
            Guard.Apply(original, prefix, true);
            Debug.Log("[ConversationMode] Harmony patch applied: " + original.DeclaringType.Name + "." + original.Name);
        }
    }
}

namespace ConversationMode
{
    // Flavour lines for NPCs that refuse to talk, by guild, social group, race and gender (RefusalLines.txt).
    public static class RefusalLines
    {
        public static bool Enabled = true;   // setting General > RefusalFlavour
        const bool OrcLines = false;
        static Dictionary<string, List<string>> pools, poolsIn, poolsOut, active;
        static string last;
        public static string LastLine;

        // Pressing: each refusal from the same NPC counts; from the second one on, lines come from the
        // [PressN:...] sections (N = 1..MaxPress), more annoyed each time. Forgotten after ForgetSeconds.
        const int MaxPress = 4;
        const float ForgetSeconds = 600f;
        static readonly Dictionary<string, KeyValuePair<int, float>> presses = new Dictionary<string, KeyValuePair<int, float>>();

        static int CurrentPress(TalkManager tm)
        {
            string key = null;
            try { key = tm.NameNPC; } catch { }
            KeyValuePair<int, float> kv;
            if (string.IsNullOrEmpty(key) || !presses.TryGetValue(key, out kv))
                return 0;
            return Mathf.Clamp(kv.Key - 1, 0, MaxPress);
        }

        static int NextPress(TalkManager tm)
        {
            string key = null;
            try { key = tm.NameNPC; } catch { }
            if (string.IsNullOrEmpty(key))
                return 0;
            float now = Time.realtimeSinceStartup;
            KeyValuePair<int, float> kv;
            int count = presses.TryGetValue(key, out kv) && now - kv.Value < ForgetSeconds ? kv.Key : 0;
            presses[key] = new KeyValuePair<int, float>(count + 1, now);
            return Mathf.Min(count, MaxPress);
        }
        const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // A loose copy in StreamingAssets/Mods/ConversationMode/ wins over the one bundled in the .dfmod.
        internal static string ReadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod, string file)
        {
            try
            {
                string loose = Path.Combine(Path.Combine(Path.Combine(Application.streamingAssetsPath, "Mods"), "ConversationMode"), file);
                // v0.83.0: an optional writer tag "{Shout}" at a line's start is stripped here (never shown) and kept for the subtitle style
                bool web = file.EndsWith("Web.txt", StringComparison.OrdinalIgnoreCase);
                if (File.Exists(loose))
                    return web ? NameGate(file, File.ReadAllText(loose)) : SubtitleStyle.StripTags(NameGate(file, File.ReadAllText(loose)));
                if (mod != null)
                {
                    TextAsset ta = mod.GetAsset<TextAsset>(file);
                    if (ta != null) return web ? NameGate(file, ta.text) : SubtitleStyle.StripTags(NameGate(file, ta.text));
                }
            }
            catch (Exception ex) { Debug.LogWarning("[ConversationMode] " + file + " not loaded: " + ex.Message); }
            return "";
        }

        // v0.51.0 name-known gating (user-approved step 2 of the player-name plan): no NPC knows the player's name yet,
        // so every line that would say it (%pcn, %pcf, %name) is held back by the loader, for every line file. When the
        // name feature comes, these lines move to a pool used only when the NPC knows the name.
        static readonly string[] NameTokens = { "%pcn", "%pcf", "%name" };
        static string NameGate(string file, string text)
        {
            if (string.IsNullOrEmpty(text) || file.EndsWith("Web.txt", StringComparison.OrdinalIgnoreCase)) return text;
            bool any = false;
            foreach (string t in NameTokens) if (text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) { any = true; break; }
            if (!any) return text;
            var keep = new System.Text.StringBuilder(text.Length);
            int held = 0;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.TrimStart();
                bool needsName = false;
                if (!l.StartsWith("#") && !l.StartsWith("["))
                    foreach (string t in NameTokens) if (l.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) { needsName = true; break; }
                if (needsName) { held++; continue; }
                keep.Append(raw).Append('\n');
            }
            Debug.Log("[ConversationMode] Name gating: " + held + " line(s) in " + file + " use the player's name and are held back (no NPC knows it).");
            return keep.ToString();
        }

        public static bool GreetingsEnabled = true;   // setting General > GreetingFlavour

        // Greeting for an NPC who is willing to talk: [Greet:Angry|Neutral|Happy:<section>], same categories as refusals.
        public static string LastGreeting;   // the custom greeting shown this conversation (null = vanilla / quest)
        public static int LastGreetingMood;

        public static string PickGreeting(TalkManager tm, int mood, bool allowLower)
        {
            if (!GreetingsEnabled)
                return null;
            string root = "Greet:" + Face.LineMood(mood) + ":";   // v0.90.2
            return PickCore(tm, false, root, false, allowLower);
        }

        public static void Load(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            string text = ReadLines(mod, "RefusalLines.txt") + "\n" + ReadLines(mod, "GreetingLines.txt")
                + "\n" + ReadLines(mod, "ArchRefusalLines.txt") + "\n" + ReadLines(mod, "ArchGreetingLines.txt") + "\n" + ReadLines(mod, "UniqueLines.txt");   // v0.33.0
            pools = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            poolsIn = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            poolsOut = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text))
                return;
            List<string> cur = null, curIn = null, curOut = null;
            int count = 0;
            foreach (string raw in text.Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#"))
                    continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string key = l.Substring(1, l.Length - 2).Trim();
                    if (!pools.TryGetValue(key, out cur))
                        pools[key] = cur = new List<string>();
                    if (!poolsIn.TryGetValue(key, out curIn))
                        poolsIn[key] = curIn = new List<string>();
                    if (!poolsOut.TryGetValue(key, out curOut))
                        poolsOut[key] = curOut = new List<string>();
                    continue;
                }
                if (cur == null)
                    continue;
                // {in} = only said indoors (shops, halls, dungeons), {out} = only said outdoors (streets, glades).
                bool onlyIn = l.StartsWith("{in}") || l.StartsWith("{eject}{in}"), onlyOut = l.StartsWith("{out}") || l.StartsWith("{eject}{out}");
                if (onlyIn || onlyOut)
                    l = l.Replace(onlyIn ? "{in}" : "{out}", "").Trim();
                cur.Add(l);
                if (!onlyOut) curIn.Add(l);
                if (!onlyIn) curOut.Add(l);
                count++;
            }
            int greetSections = 0;
            foreach (string k in pools.Keys)
                if (k.StartsWith("Greet:", StringComparison.OrdinalIgnoreCase)) greetSections++;
            Debug.Log("[ConversationMode] v" + (mod != null ? mod.ModInfo.ModVersion : "?") + " custom lines: " + count + " in " + pools.Count
                + " sections (" + greetSections + " greeting sections).");
        }

        static object NpcDataField(object npcData, string name)
        {
            if (npcData == null) return null;
            FieldInfo f = npcData.GetType().GetField(name, Inst);
            return f != null ? f.GetValue(npcData) : null;
        }

        // v0.60.6 (user): a brush-off that comes from something the player did earlier today says so out loud, so the
        // apology offered after it has a cause the player knows. [Earlier:Generic|Arch:<A>|Race:<R>|...] sections
        // (same variant keys as refusals, no press tiers), built-in lines until the writer's batch is in.
        static readonly string[] EarlierFallback = {
            "After what you did earlier? I don't think so.",
            "You again. Not after earlier today.",
            "I haven't forgotten earlier. Go away.",
        };
        public static string PickEarlier(TalkManager tm)
        {
            string l = Enabled ? PickCore(tm, false, "Earlier:", false, false) : null;
            return !string.IsNullOrEmpty(l) ? l : EarlierFallback[UnityEngine.Random.Range(0, EarlierFallback.Length)];
        }

        public static string Pick(TalkManager tm)
        {
            return Pick(tm, true);
        }

        // count = false: no new press (used to swap a line already counted, e.g. the greeting once a Lower portrait shows).
        public static string Pick(TalkManager tm, bool count)
        {
            if (!Enabled)
                return null;
            // v0.76.0 system 8: a frightened witness
            string wf = Witness.FearLine(tm);
            if (!string.IsNullOrEmpty(wf)) { LastLine = wf; return wf; }
            // v0.75.0 ripple: a child warned about the player
            string cw = Ripple.Line(tm, "Refuse");
            if (!string.IsNullOrEmpty(cw)) { LastLine = cw; return cw; }
            // v0.66.0 race prejudice: a brush-off aimed at the player's race (always when race was the reason today)
            if (ConversationModeMain.Instance != null)
            {
                string pb = Prejudice.ForcedBrush && ConversationModeMain.Refused ? Prejudice.ForcedLine(tm, "Brush") : Prejudice.Maybe(tm, "Brush");
                if (!string.IsNullOrEmpty(pb)) { LastLine = pb; return pb; }
            }
            return PickCore(tm, count, "", true, true);
        }

        // root: section prefix ("" = refusals, "Greet:Happy:" etc.); refusal: press tiers and Lower apply.
        static string PickCore(TalkManager tm, bool count, string root, bool refusal, bool allowLower)
        {
            if (pools == null || pools.Count == 0 || tm == null)
                return null;
            try
            {
                FieldInfo fd = typeof(TalkManager).GetField("npcData", Inst);
                object data = fd != null ? fd.GetValue(tm) : null;
                object race = NpcDataField(data, "race");
                object social = NpcDataField(data, "socialGroup");
                object guildObj = NpcDataField(data, "guildGroup");
                int guild = guildObj != null ? Convert.ToInt32(guildObj) : -1;
                int sg = social != null ? Convert.ToInt32(social) : -1;

                string gender = null;
                if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                    gender = tm.StaticNPC.Data.gender.ToString();
                else if (tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null)
                    gender = tm.MobileNPC.Gender.ToString();

                string guildKey = null;
                switch (guild)
                {
                    case 3: guildKey = "DarkBrotherhood"; break;
                    case 4: if (sg == 4) guildKey = "ThievesGuild"; break;
                    case 5: guildKey = "Bards"; break;
                    case 9: guildKey = "KnightlyOrder"; break;
                    case 10: guildKey = "MagesGuild"; break;
                    case 11: guildKey = "FightersGuild"; break;
                    case 14: guildKey = "Necromancers"; break;
                    case 17: guildKey = "HolyOrder"; break;
                    case 22: guildKey = "Witches"; break;
                }
                // Factions added by other mods (checked up the parent chain, so their sub-factions count too).
                string modFaction = ModFactionKey(data);
                string roleKey = null, rolePlaceKey = null;   // v0.99.27: [<root>Role:<Role>] and [<root>Role:Prisoner:<Place>]
                // v0.99.14 (the bard fix): the replacer's sidecar Look Role overrides the job: no Bards lines; a Courtesan
                // takes the Red Lantern's lines (as Web.txt [Group:Lewd] does). Never for children.
                try
                {
                    if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null && ConversationModeMain.Instance != null && modFaction != "Faction:Children")
                    {
                        string role = ConversationModeMain.Instance.NpcRoleFor(tm.StaticNPC, -1);
                        if (role != null && !ConversationModeMain.Instance.NpcTagsFor(tm.StaticNPC).Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase)))
                        {
                            if (guildKey == "Bards") guildKey = null;
                            if (modFaction == "Guild:Bards") modFaction = null;
                            if (string.Equals(role, "Courtesan", StringComparison.OrdinalIgnoreCase)) modFaction = "Guild:RedLantern";
                            roleKey = "Role:" + role;
                            if (string.Equals(role, "Prisoner", StringComparison.OrdinalIgnoreCase))
                            {
                                string pl = ConversationModeMain.PrisonerPlace(); if (pl != null) rolePlaceKey = "Role:Prisoner:" + pl;
                                guildKey = null; modFaction = null;   // v0.99.36 PRISONER OVERHAUL A: not one of the captors (no guild / Red Lantern lines)
                            }
                        }
                    }
                }
                catch { }
                // v0.99.29 (user 12-23 07:38 local, Activity tag dialogue): [<root>Activity:<Word>:<Male|Female>] (the partner,
                // SecondPerson) and [<root>Activity:<Word>] for each sidecar Activity word. Children never (no lewd words, and
                // no Activity sections at all for them: their own lines only).
                var actKeys = new List<string>(); var actWithKeys = new List<string>();
                try
                {
                    if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null && ConversationModeMain.Instance != null && modFaction != "Faction:Children"
                        && !ConversationModeMain.Instance.NpcTagsFor(tm.StaticNPC).Exists(x => string.Equals(x, "Child", StringComparison.OrdinalIgnoreCase)))
                    {
                        string sec;
                        List<string> acts = ConversationModeMain.Instance.NpcActivityFor(tm.StaticNPC, out sec);
                        if (acts != null)
                            foreach (string a in acts)
                            {
                                if (sec != null && (a == "PleasureOral" || a == "PleasureHands" || a == "Intercourse")) actWithKeys.Add("Activity:" + a + ":" + sec);
                                actKeys.Add("Activity:" + a);
                            }
                    }
                }
                catch { }
                // v0.99.34 (NPC Writer 2's lewd Activity batch): [<root>Activity:<Act>:<Tag>], the lewd act with one of the NPC's
                // own web tags (Social's ActivityWeb step), from the current talk when it is this NPC. Weighs most of all.
                var actWebKeys = new List<string>();
                try
                {
                    SocialContext sc = Social.Current;
                    if (actKeys.Count > 0 && sc != null && sc.Npc != null && sc.Npc.Key != null && tm.StaticNPC != null
                        && sc.Npc.Key.StartsWith("S|" + tm.StaticNPC.Data.nameSeed + "|", StringComparison.Ordinal) && !Web.IsChild(sc))
                        actWebKeys = EyesUpHere.ActivityWebKeysFor(sc);
                }
                catch { }

                // The player: [Player:Gender:...], [Player:Race:...], [Player:Class:...] (and Lower: versions).
                string pGender = null, pRace = null, pClass = null;
                try
                {
                    var pe = GameManager.Instance.PlayerEntity;
                    pGender = pe.Gender.ToString();
                    pRace = pe.Race.ToString();
                    if (pe.Career != null && !string.IsNullOrEmpty(pe.Career.Name))
                        pClass = pe.Career.Name.Replace(" ", "");
                }
                catch { }

                // Orc lines stay dormant until NPC Flat Replacer supports orc names (user, 2026-12-15).
                string raceKey = guild == 24 ? (OrcLines ? "Orc" : null) : (race != null ? race.ToString() : null);
                string socialKey = null;
                switch (sg)
                {
                    case 0: socialKey = "Commoners"; break;
                    case 1: socialKey = "Merchants"; break;
                    case 2: socialKey = "Scholars"; break;
                    case 3: socialKey = "Nobility"; break;
                    case 4: socialKey = "Underworld"; break;
                }

                string uniqueKey = Archetypes.UniqueKey(tm);
                List<string> archKeys = Archetypes.LineKeys(tm);
                // v0.65.1 age tag: [<root>Age:<Young|Mature|Elderly>] (writer age batch 2). Children keep their own lines.
                string ageKey = null;
                try
                {
                    if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null && ConversationModeMain.Instance != null)
                    {
                        string ag = NpcAge.StageFromTags(ConversationModeMain.Instance.NpcTagsFor(tm.StaticNPC));
                        if (ag == "Young" || ag == "Mature" || ag == "Elderly") ageKey = "Age:" + ag;
                    }
                }
                catch { }
                // Weighted choice of section: the more specific, the likelier. Pressed again: the PressN pools.
                bool inside = false;
                try { inside = GameManager.Instance.PlayerEnterExit.IsPlayerInside; } catch { }
                active = inside ? poolsIn : poolsOut;
                var choices = new List<KeyValuePair<List<string>, int>>();
                int press = !refusal ? 0 : count ? NextPress(tm) : CurrentPress(tm);
                // Lower portrait (the player is looking where they shouldn't): [Lower:...] / [PressN:Lower:...] first.
                // v0.16.8: with Eyes up here on, the NPC starts out unaware: no [Lower:] lines (greetings and
                // brush-offs); being noticed is the minigame's job (EyesUpLines.txt).
                bool eyesUpOn = Social.Enabled && EyesUpHere.Enabled;
                bool lower = allowLower && !eyesUpOn && ConversationLayout.PortraitIsLower && (modFaction == null || !NoLower.Contains(modFaction));
                bool child = modFaction != null && NoLower.Contains(modFaction);
                for (int pass = lower ? 0 : 1; pass < 2 && choices.Count == 0; pass++)
                for (int tier = press; tier >= 0 && choices.Count == 0; tier--)
                {
                    string pre = root + (tier > 0 ? "Press" + tier + ":" : "") + (pass == 0 ? "Lower:" : "");
                    Add(choices, modFaction != null ? pre + modFaction : null, 6, "Faction");
                    Add(choices, guildKey != null && !child ? pre + "Guild:" + guildKey : null, 4, "Guild");
                    if (child && choices.Count > 0)
                        continue;   // children use their own lines only
                    // v0.33.0: a lore NPC's own section wins outright; the archetype voice weighs most after the factions.
                    if (uniqueKey != null)
                    {
                        List<string> up;
                        if (active.TryGetValue(pre + uniqueKey, out up) && up.Count > 0) { choices.Clear(); choices.Add(new KeyValuePair<List<string>, int>(up, 1)); break; }
                    }
                    // v0.99.27 (NPC Writer 2, Role Prisoner): the sidecar Role's own sections weigh most after a lore NPC's
                    // v0.99.34 (user 12-23 08:38 local): the pleasure and intercourse acts always weigh far above everything else
                    // (what the NPC is doing right now); Web [Sum:RefusalWeight] ActivityWith / ActivityLewd / Activity.
                    foreach (string ak2 in actWebKeys) Add(choices, pre + ak2, 80, "ActivityWeb");   // v0.99.34
                    foreach (string ak2 in actWithKeys) Add(choices, pre + ak2, 60, "ActivityWith");   // v0.99.29 (only the lewd acts take a partner)
                    foreach (string ak2 in actKeys)
                    {
                        string aw = ak2.Substring("Activity:".Length);
                        bool lewdAct = aw == "PleasuringSelf" || aw == "PleasureOral" || aw == "PleasureHands" || aw == "Intercourse";
                        Add(choices, pre + ak2, lewdAct ? 40 : 10, lewdAct ? "ActivityLewd" : "Activity");
                    }
                    Add(choices, rolePlaceKey != null ? pre + rolePlaceKey : null, 9, "RolePlace");
                    Add(choices, roleKey != null ? pre + roleKey : null, 8, "Role");
                    for (int ak = 0; ak < archKeys.Count; ak++)
                        Add(choices, pre + archKeys[ak], ak == 0 && archKeys.Count > 1 ? 7 : 5, ak == 0 && archKeys.Count > 1 ? "ArchLead" : "Arch");
                    Add(choices, ageKey != null ? pre + ageKey : null, 4, "Age");
                    Add(choices, socialKey != null ? pre + "Social:" + socialKey : null, 3, "Social");
                    Add(choices, raceKey != null ? pre + "Race:" + raceKey : null, 3, "Race");
                    Add(choices, gender != null ? pre + "Gender:" + gender : null, 2, "Gender");
                    Add(choices, pre + "Generic", 1, "Generic");
                    // About the player: base and first two pressed tiers only (the later tiers are pure anger).
                    if (tier <= 2)
                    {
                        string pp = root + (pass == 0 ? "Lower:" : "") + "Player:";
                        Add(choices, pGender != null ? pp + "Gender:" + pGender : null, 2, "PlayerGender");
                        Add(choices, pRace != null && !SameRaceAsPlayer(tm, raceKey, pRace) ? pp + "Race:" + pRace : null, 2, "PlayerRace");
                        Add(choices, pClass != null ? pp + "Class:" + pClass : null, 2, "PlayerClass");
                    }
                }
                if (choices.Count == 0)
                    return null;
                int total = 0;
                foreach (var c in choices) total += c.Value;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    int roll = UnityEngine.Random.Range(0, total);
                    List<string> pool = choices[0].Key;
                    foreach (var c in choices)
                    {
                        if (roll < c.Value) { pool = c.Key; break; }
                        roll -= c.Value;
                    }
                    string line = pool[UnityEngine.Random.Range(0, pool.Count)];
                    if (line != last || attempt == 3)
                    {
                        if (CMTest.Sandbox) foreach (var kv in active) if (ReferenceEquals(kv.Value, pool)) { CMTest.Picked(kv.Key); break; }   // v0.77.9
                        last = line;
                        if (!refusal)
                            return PlayerTokens(line);
                        LastLine = PlayerTokens(line);
                        return LastLine;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Refusal line pick failed: " + ex.Message);
            }
            return null;
        }

        // Mod factions by faction ID (the NPC's faction or any of its parents).
        // Section (without tier/Lower prefix) per faction ID; the NPC's faction or its nearest listed parent wins.
        static readonly Dictionary<int, string> ModFactions = new Dictionary<int, string>
        {
            { 1000, "Guild:Archaeologists" },
            { 1300, "Guild:RedLantern" },
            { 512, "Guild:RedLantern" },           // The Prostitutes share the Red Lantern's lines (user)
            { 510, "Social:Merchants" },
            { 511, "Guild:Bards" },
            { 513, "Faction:Fey" },
            { 514, "Faction:Children" },
            { 515, "Faction:Dancers" },
            { 845, "Faction:Smiths" },
            { 846, "Faction:Questers" },
            { 851, "Faction:Questers" },           // Fighter Questers
            { 847, "Faction:Healers" },
            { 848, "Faction:Seneschal" },
            { 240, "Faction:TempleMissionaries" },
            { 810, "Faction:TempleTreasurers" },
            { 811, "Faction:TempleBlessers" },
            { 813, "Faction:TempleHealers" },
            { 852, "Faction:Ruler" },
            { 242, "Faction:Noble" },
            { 853, "Faction:Knight" },
        };

        // Factions that never get the Lower (ogling) lines.
        static readonly HashSet<string> NoLower = new HashSet<string> { "Faction:Children" };

        static string ModFactionKey(object npcData)
        {
            try
            {
                object fdObj = NpcDataField(npcData, "factionData");
                if (fdObj == null)
                    return null;
                var fd = (DaggerfallConnect.Arena2.FactionFile.FactionData)fdObj;
                var factions = GameManager.Instance.PlayerEntity.FactionData;
                for (int guard = 0; guard < 8; guard++)
                {
                    string key;
                    if (ModFactions.TryGetValue(fd.id, out key))
                        return key;
                    if (fd.parent == 0 || fd.parent == fd.id || !factions.GetFactionData(fd.parent, out fd))
                        break;
                }
            }
            catch { }
            return null;
        }

        // Placeholders about the player: %race %class %man %lad %boy %sir %he %him %his
        // v0.64.6 (user): races are shown by their own names (Dunmer, Altmer, Bosmer). Internal keys and Web.txt
        // tags keep the engine names ("Dark Elf"); only text the player reads goes through this.
        static readonly System.Text.RegularExpressions.Regex LoreRaceRx = new System.Text.RegularExpressions.Regex(
            @"\b(Dark|High|Wood)[ -]?(Elf|Elves|Elven)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
        internal static string LoreRaces(string line)
        {
            if (string.IsNullOrEmpty(line) || line.IndexOf("lf", StringComparison.OrdinalIgnoreCase) < 0 && line.IndexOf("lve", StringComparison.OrdinalIgnoreCase) < 0) return line;
            return LoreRaceRx.Replace(line, m =>
            {
                string w = m.Groups[1].Value.ToLowerInvariant();
                return w == "dark" ? "Dunmer" : w == "high" ? "Altmer" : "Bosmer";
            });
        }

        internal static string PlayerTokens(string line)
        {
            line = LoreRaces(line);
            // v0.20.8: {eject} = saying this line throws the player out (Ejector); the tag is not shown.
            if (line != null && line.IndexOf("{eject}", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                line = System.Text.RegularExpressions.Regex.Replace(line, @"\{eject\}", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
                string expanded = PlayerTokensCore(line);
                Ejector.Tag(expanded);
                return expanded;
            }
            string result = PlayerTokensCore(line);
            Ejector.Ours(result);
            return result;
        }

        static string PlayerTokensCore(string line)
        {
            if (line.IndexOf('%') < 0)
                return line;
            try
            {
                var pe = GameManager.Instance.PlayerEntity;
                bool f = pe.Gender == DaggerfallWorkshop.Game.Entity.Genders.Female;
                string race = pe.RaceTemplate != null && !string.IsNullOrEmpty(pe.RaceTemplate.Name) ? pe.RaceTemplate.Name : pe.Race.ToString();
                string cls = pe.Career != null && !string.IsNullOrEmpty(pe.Career.Name) ? pe.Career.Name.ToLowerInvariant() : "wanderer";
                return line.Replace("%race", LoreRaces(race)).Replace("%class", cls)
                    .Replace("%man", f ? "woman" : "man").Replace("%lad", f ? "lass" : "lad").Replace("%boy", f ? "girl" : "boy")
                    .Replace("%sir", f ? "madam" : "sir").Replace("%him", f ? "her" : "him").Replace("%his", f ? "her" : "his")
                    .Replace("%he", f ? "she" : "he");
            }
            catch { return line; }
        }

        // v0.67.22: the section weights are Web.txt [Sum:RefusalWeight] rows (Choice = the kind of section); the old number is the fallback.
        // v0.67.27 (tester: a Redguard teacher told a Redguard player "This isn't Hammerfell, Redguard"): the [Player:Race:X]
        // sections are how others see the player's race, so an NPC of the player's own race never uses them. Both the engine's
        // race and the name-bank race (NPCFR) count, so a wrong saved race cannot turn kin into an outsider.
        static bool SameRaceAsPlayer(TalkManager tm, string npcRace, string playerRace)
        {
            string a = npcRace != null ? npcRace.Replace(" ", "") : null, b = null;
            try { b = Archetypes.RaceKey(tm); } catch { }
            string p = playerRace.Replace(" ", "");
            return string.Equals(a, p, StringComparison.OrdinalIgnoreCase) || string.Equals(b, p, StringComparison.OrdinalIgnoreCase);
        }

        static int RefusalWeight(string kind, int old)
        {
            SocialContext c = Social.Current;
            if (c == null || !Web.HasTable("Sum", "RefusalWeight")) return old;
            return Mathf.Max(1, Mathf.RoundToInt(Web.Sum("RefusalWeight", c, 0f, old, null, -1, kind)));
        }

        static void Add(List<KeyValuePair<List<string>, int>> choices, string key, int weight, string kind)
        {
            weight = RefusalWeight(kind, weight);
            List<string> pool;
            Dictionary<string, List<string>> d = active ?? pools;
            if (key != null && d.TryGetValue(key, out pool) && pool.Count > 0)
                choices.Add(new KeyValuePair<List<string>, int>(pool, weight));
        }
    }
}
