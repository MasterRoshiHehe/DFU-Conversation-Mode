// Conversation Mode: quest offers inside the conversation.
//
// Vanilla: clicking an NPC who has a quest pushes DaggerfallQuestOfferWindow instead of the talk window;
// that window builds a Yes/No DaggerfallMessageBox from the quest's QuestorOffer message and, after the
// answer, a plain message box with the quest's accept or refuse message.
//
// Here: the offer window is taken off the stack before its Setup runs (its constructor has already removed
// the NPC from the questor list, so talking no longer re-triggers it), the conversation is opened, and the
// offer window is pushed again on top of it with menu = false. Every DaggerfallMessageBox that then lands
// on top of the conversation is read and taken off the stack:
//   - Yes/No boxes become an offer: the text goes to the subtitles/history, travel/meta paragraphs go to
//     the right side, and the left list shows Accept / Decline. The choice pushes the box back and clicks
//     its own Yes/No button, so the quest's own handlers run (works for custom quest packs too).
//   - Plain boxes (accept/refuse replies, "no gold" notes...) go to the subtitles and are closed normally.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Guilds;
using DaggerfallWorkshop.Game.Questing;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        bool questsInConversation = true;

        DaggerfallQuestOfferWindow pendingOffer;
        int pendingOfferFrame;
        float lastInterceptTime = -10f;
        int lastInterceptSeed;

        DaggerfallQuestOfferWindow offerFlow;   // the clicked NPC's offer currently running over the conversation
        int offerFlowFrame;
        bool offerAnswered;
        // v0.38.3 (user): a guild's "Get quest" service runs over the conversation too; its boxes belong to the popup.
        DaggerfallPopupWindow serviceQuest;
        DaggerfallMessageBox deferredPrompt;
        DaggerfallMessageBox hiddenBox;

        // The window right under 'w' on the UI stack.
        static IUserInterfaceWindow BoxUnder(IUserInterfaceManager ui, IUserInterfaceWindow w)
        {
            try
            {
                FieldInfo f = ui.GetType().GetField("windows", Any);
                var stack = f != null ? f.GetValue(ui) as System.Collections.Generic.Stack<IUserInterfaceWindow> : null;
                if (stack == null) return null;
                bool next = false;
                foreach (IUserInterfaceWindow x in stack)
                {
                    if (next) return x;
                    if (x == w) next = true;
                }
            }
            catch { }
            return null;
        }
        float hiddenAt;
        object FlowOwner { get { return (object)offerFlow ?? (object)serviceQuest ?? questBoxOwner; } }
        // v0.39.0 (user): a quest's own Yes/No prompt (e.g. "It will cost you 300 gold") that pops up when the player
        // meets its questor opens the conversation and is answered there; questBoxOwner = the prompt's quest action
        // (or the quest machine, while waiting for a questor's pending lines).
        object questBoxOwner;
        DaggerfallMessageBox pendingQuestBox;
        object pendingQuestOwner;
        int pendingQuestFrame;
        float nextQuestTick;

        // The quest action behind a Yes/No box (Prompt), or null for any other box.
        static object QuestBoxOwner(DaggerfallMessageBox mb)
        {
            try
            {
                FieldInfo f = typeof(DaggerfallMessageBox).GetField("OnButtonClick", Any);
                Delegate d = f != null ? f.GetValue(mb) as Delegate : null;
                if (d == null) return null;
                foreach (Delegate h in d.GetInvocationList())
                {
                    Type t = h.Target != null ? h.Target.GetType() : null;
                    if (t != null && t.Namespace != null && t.Namespace.StartsWith("DaggerfallWorkshop.Game.Questing", StringComparison.Ordinal))
                        return h.Target;
                }
            }
            catch { }
            return null;
        }

        // Called by the NPC menu check: a quest prompt right after clicking an NPC goes into the conversation.
        bool TakeQuestPrompt(DaggerfallMessageBox mb, StaticNPC npc)
        {
            if (!questsInConversation || mb == null || npc == null || mode != 0) return false;
            object owner = QuestBoxOwner(mb);
            if (owner == null) return false;
            List<Button> buttons = GetBoxButtons(mb);
            if (FindBoxButton(buttons, DaggerfallMessageBox.MessageBoxButtons.Yes) == null || FindBoxButton(buttons, DaggerfallMessageBox.MessageBoxButtons.No) == null)
                return false;
            DaggerfallUI.UIManager.PopWindow();
            pendingQuestBox = mb;
            pendingQuestOwner = owner;
            pendingQuestFrame = Time.frameCount;
            Debug.Log(LogTag + "Quest prompt from " + owner.GetType().Name + " moved into the conversation.");
            OpenTalk(npc, "quest");
            return true;
        }
        static readonly string[][] PromptAnswers = { new[] { "Yes.", "No." }, new[] { "Yes.", "No." }, new[] { "Yes.", "No." } };

        static bool OfferIsFromClickedNpc(DaggerfallQuestOfferWindow qo, StaticNPC npc)
        {
            try
            {
                FieldInfo f = typeof(DaggerfallQuestOfferWindow).GetField("questorNPC", Any);
                if (f == null)
                    return false;
                StaticNPC.NPCData d = (StaticNPC.NPCData)f.GetValue(qo);
                return d.nameSeed == npc.Data.nameSeed;
            }
            catch { return false; }
        }

        // True when the box's Yes/No handler belongs to the given offer window.
        static bool BoxBelongsTo(DaggerfallMessageBox mb, object owner)
        {
            try
            {
                FieldInfo f = typeof(DaggerfallMessageBox).GetField("OnButtonClick", Any);
                Delegate d = f != null ? f.GetValue(mb) as Delegate : null;
                if (d == null)
                    return false;
                foreach (Delegate h in d.GetInvocationList())
                    if (ReferenceEquals(h.Target, owner))
                        return true;
            }
            catch { }
            return false;
        }

        DaggerfallMessageBox offerBox;   // popped Yes/No box waiting for Accept / Decline

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        IUserInterfaceManager hookedUi;
        StaticNPC pendingOfferNpc;

        // DaggerfallUI updates (and sets up) a freshly pushed window before our Update runs, so the offer
        // window is caught the moment it is pushed, through the UI manager's window-change event.
        void HookWindowChange(IUserInterfaceManager ui)
        {
            if (ui == hookedUi)
                return;
            if (hookedUi != null)
                hookedUi.OnWindowChange -= OnUiWindowChange;
            hookedUi = ui;
            if (ui != null)
                ui.OnWindowChange += OnUiWindowChange;
        }

        // v0.46.8: our own PopWindow/PushWindow inside this handler raises the event again; ignore those nested calls.
        bool inWindowChange;
        void OnUiWindowChange(object sender, EventArgs e)
        {
            if (inWindowChange)
                return;
            inWindowChange = true;
            FreezeWatch.Step("window change (" + (hookedUi != null && hookedUi.TopWindow != null ? hookedUi.TopWindow.GetType().Name : "-") + ")");
            try
            {
                if (!questsInConversation || mode != 0 || hookedUi == null)
                    return;

                // Boxes of the running offer: draw the conversation behind them and hide the box itself,
                // so neither the parchment nor an empty frame flashes before the box is read next tick.
                if (activeWindow != null && FlowOwner != null)
                {
                    DaggerfallMessageBox box = hookedUi.TopWindow as DaggerfallMessageBox;
                    if (box != null && box.GetType() == typeof(DaggerfallMessageBox) && box != offerBox)
                    {
                        box.PreviousWindow = activeWindow;
                        box.ParentPanel.Enabled = false;
                        hiddenBox = box;
                        hiddenAt = Time.realtimeSinceStartup;
                    }
                    return;
                }
                DaggerfallQuestOfferWindow qo = hookedUi.TopWindow as DaggerfallQuestOfferWindow;
                if (qo == null || qo.IsSetup || qo == pendingOffer || activeWindow != null)
                    return;
                StaticNPC npc = QuestMachine.Instance != null ? QuestMachine.Instance.LastNPCClicked : null;
                int seed = npc != null ? npc.Data.nameSeed : 0;
                bool loop = seed == lastInterceptSeed && Time.unscaledTime - lastInterceptTime < 2f;
                if (loop && pendingOffer != null)
                {
                    // Castle questors keep offering: the conversation call pushed a second offer. Let that one
                    // run as vanilla and drop ours.
                    pendingOffer = null;
                    Debug.Log(LogTag + "Quest offer repeated (castle?); showing it normally.");
                }
                if (npc == null || loop || !OfferIsFromClickedNpc(qo, npc))
                    return;
                lastInterceptSeed = seed;
                lastInterceptTime = Time.unscaledTime;
                hookedUi.PopWindow();
                FieldInfo menu = typeof(DaggerfallQuestOfferWindow).GetField("menu", Any);
                if (menu != null)
                    menu.SetValue(qo, false);   // don't let the reply's OnClose close our conversation
                pendingOffer = qo;
                pendingOfferNpc = npc;
                pendingOfferFrame = -1;        // conversation is opened on the next tick
                Debug.Log(LogTag + "Quest offer caught; opening the conversation first.");
            }
            catch (Exception ex)
            {
                Debug.LogError(LogTag + "Quest offer intercept failed: " + ex);
            }
            finally { inWindowChange = false; }
        }

        void TickQuestOffers(IUserInterfaceManager ui)
        {
            HookWindowChange(ui);
            IUserInterfaceWindow top = ui.TopWindow;
            TickOfferEscape();
            // v0.38.4 (user: "Get quest" froze the menu): a box hidden for the flow that nobody reads is shown again.
            if (hiddenBox != null && (top != hiddenBox || Time.realtimeSinceStartup - hiddenAt > 1f))
            {
                if (top == hiddenBox && !hiddenBox.ParentPanel.Enabled)
                {
                    hiddenBox.ParentPanel.Enabled = true;
                    Debug.Log(LogTag + "Unread box over the conversation shown again.");
                }
                hiddenBox = null;
            }

            // 0. Offer caught by the event: open the conversation outside the UI manager's callback.
            if (pendingOffer != null && pendingOfferFrame < 0)
            {
                pendingOfferFrame = Time.frameCount;
                StaticNPC npc = pendingOfferNpc;
                pendingOfferNpc = null;
                if (npc != null)
                    OpenTalk(npc, "quest");
                return;
            }

            // 1. Fallback: an offer window that was not caught yet (still unsetup).
            DaggerfallQuestOfferWindow qo = top as DaggerfallQuestOfferWindow;
            if (qo != null && !qo.IsSetup && qo != pendingOffer && activeWindow == null)
            {
                StaticNPC npc = QuestMachine.Instance != null ? QuestMachine.Instance.LastNPCClicked : null;
                int seed = npc != null ? npc.Data.nameSeed : 0;
                bool loop = seed == lastInterceptSeed && Time.unscaledTime - lastInterceptTime < 2f;
                if (npc != null && !loop && OfferIsFromClickedNpc(qo, npc))
                {
                    lastInterceptSeed = seed;
                    lastInterceptTime = Time.unscaledTime;
                    ui.PopWindow();
                    FieldInfo menu = typeof(DaggerfallQuestOfferWindow).GetField("menu", Any);
                    if (menu != null)
                        menu.SetValue(qo, false);   // don't let the reply's OnClose close our conversation
                    pendingOffer = qo;
                    pendingOfferFrame = Time.frameCount;
                    Debug.Log(LogTag + "Quest offer moved into the conversation.");
                    OpenTalk(npc, "quest");
                    return;
                }
            }

            // 2. Conversation is up: hand the offer window back, on top of it.
            if (pendingOffer != null)
            {
                if (activeWindow != null && ui.TopWindow == activeWindow && SkinReady(activeWindow))
                {
                    DaggerfallQuestOfferWindow p = pendingOffer;
                    pendingOffer = null;
                    // GetQuest() would call CloseWindow() for an NPC already in an active quest, which pops
                    // whatever is on top: our conversation. Vanilla shows nothing in that case, so skip it.
                    if (QuestMachine.Instance != null && QuestMachine.Instance.IsLastNPCClickedAnActiveQuestor())
                    {
                        Debug.Log(LogTag + "Questor is already in an active quest; no offer.");
                        return;
                    }
                    offerFlow = p;
                    offerFlowFrame = Time.frameCount;
                    offerAnswered = false;
                    p.PreviousWindow = activeWindow;   // keep drawing the conversation while it sets up
                    ui.PushWindow(p);
                    return;
                }
                if (activeWindow == null && Time.frameCount - pendingOfferFrame > 3 && !(ui.TopWindow is DaggerfallTalkWindow))
                {
                    // The conversation didn't open (refused, suppressed...): let the offer run as vanilla.
                    DaggerfallQuestOfferWindow p = pendingOffer;
                    pendingOffer = null;
                    Debug.Log(LogTag + "Conversation did not open; showing the quest offer normally.");
                    ui.PushWindow(p);
                    return;
                }
            }

            // 2b. A quest prompt waiting for the conversation: put it back on top, to be read below.
            if (pendingQuestBox != null)
            {
                if (activeWindow != null && ui.TopWindow == activeWindow && SkinReady(activeWindow))
                {
                    DaggerfallMessageBox b = pendingQuestBox;
                    pendingQuestBox = null;
                    questBoxOwner = pendingQuestOwner;
                    pendingQuestOwner = null;
                    offerFlowFrame = Time.frameCount;
                    offerAnswered = false;
                    b.PreviousWindow = activeWindow;
                    ui.PushWindow(b);
                    return;
                }
                if (activeWindow == null && Time.frameCount - pendingQuestFrame > 10 && !(ui.TopWindow is DaggerfallTalkWindow))
                {
                    DaggerfallMessageBox b = pendingQuestBox;
                    pendingQuestBox = null;
                    pendingQuestOwner = null;
                    Debug.Log(LogTag + "Conversation did not open; showing the quest prompt normally.");
                    ui.PushWindow(b);
                    return;
                }
            }

            // v0.39.0: the quest machine only ticks with the game running, so while a quest exchange runs in the
            // conversation (after an answer) it is ticked here, a few times a second, for the quest's next lines.
            if (activeWindow != null && FlowOwner != null && offerBox == null && Time.realtimeSinceStartup >= nextQuestTick && QuestMachine.Instance != null)
            {
                nextQuestTick = Time.realtimeSinceStartup + 0.25f;
                try { QuestMachine.Instance.Tick(); } catch (Exception e) { Debug.LogWarning(LogTag + "Quest tick: " + e.Message); }
                top = ui.TopWindow;
            }

            // 3. Message boxes from the clicked NPC's quest offer are read into the conversation.
            //    Nothing else is touched: other quest popups keep their normal boxes.
            if (activeWindow == null || FlowOwner == null)
            {
                offerFlow = null;
                serviceQuest = null;
                questBoxOwner = null;
                return;
            }
            if (offerBox == null && deferredPrompt == null && Time.frameCount - offerFlowFrame > 90)
            {
                offerFlow = null;   // the offer produced nothing (or its reply was already read)
                serviceQuest = null;
                questBoxOwner = null;
                return;
            }
            if (serviceQuest != null && offerBox == null && TryQuestPicker(ui, top as DaggerfallListPickerWindow))
                return;
            // v0.39.1: a prompt set aside so the line under it could be said first goes back on top.
            if (deferredPrompt != null && top == activeWindow && speechQueue.Count == 0)
            {
                DaggerfallMessageBox b = deferredPrompt;
                deferredPrompt = null;
                b.PreviousWindow = activeWindow;
                offerFlowFrame = Time.frameCount;
                ui.PushWindow(b);
                return;
            }
            DaggerfallMessageBox mb = top as DaggerfallMessageBox;
            if (mb == null || mb.GetType() != typeof(DaggerfallMessageBox) || mb == offerBox || !mb.IsSetup)
                return;
            ConversationLayout layout = CurrentLayout();
            if (layout == null)
                return;

            List<Button> buttons = GetBoxButtons(mb);
            List<string> paragraphs = GetBoxParagraphs(mb);
            if (buttons.Count == 0)
            {
                string text = string.Join(" ", paragraphs.ToArray()).Trim();
                if (offerBox == null)
                    offerFlowFrame = Time.frameCount;   // keep reading follow-up boxes for a moment
                if (serviceQuest != null)
                {
                    // The accept reply closes the guild popup on close, which would pop our conversation instead;
                    // other close handlers (the quest list) still run.
                    ui.PopWindow();
                    RunOnCloseExcept(mb, "QuestPopupMessage_OnClose");
                }
                else
                    mb.CloseWindow();
                if (text.Length > 0)
                    SayLines(SplitSpeech(text), null);   // v0.31.6 (user): paced like the guild texts
                Log("Message box read into the conversation.");
                return;
            }

            Button yes = FindBoxButton(buttons, DaggerfallMessageBox.MessageBoxButtons.Yes);
            Button no = FindBoxButton(buttons, DaggerfallMessageBox.MessageBoxButtons.No);
            if (yes == null || no == null)
                return;
            // v0.39.1 (user: the price question never showed its Yes/No): accepting a quest shows the accept text and
            // the quest's first prompt at once, the prompt on top. The text under it is said first.
            if (deferredPrompt == null && BoxUnder(ui, mb) is DaggerfallMessageBox)
            {
                DaggerfallMessageBox under = (DaggerfallMessageBox)BoxUnder(ui, mb);
                if (under.GetType() == typeof(DaggerfallMessageBox) && GetBoxButtons(under).Count == 0)
                {
                    ui.PopWindow();
                    deferredPrompt = mb;
                    offerFlowFrame = Time.frameCount;
                    return;
                }
            }
            // v0.38.3: after the offer was answered, the quest's own Yes/No prompts (e.g. a price to agree on) are
            // answered here too instead of popping up over the conversation.
            bool followUp = offerAnswered && offerBox == null;
            // A guild's Yes/No may come from another mod's window (Quest Offer Locations offers for Leave Guild's popup),
            // so in the "Get quest" flow the first Yes/No box is the offer whoever owns it.
            bool owned = BoxBelongsTo(mb, FlowOwner) || (serviceQuest != null && offerFlow == null);
            if (!followUp && (offerAnswered || !owned))
            {
                mb.ParentPanel.Enabled = true;   // some other prompt: leave it as it is, visible
                return;
            }
            offerAnswered = false;

            var speech = new List<string>();
            var meta = new List<string>();
            foreach (string p in paragraphs)
                (IsMetaParagraph(p) ? meta : speech).Add(p);

            ui.PopWindow();
            offerBox = mb;
            // v0.31.6 (user): long quest offers are spoken as paced sentences (like the guild join texts); the
            // Accept/Decline choice appears after the last one, worded by the tone picker.
            string metaText = string.Join("\n\n", meta.ToArray());
            SayLines(SplitSpeech(string.Join(" ", speech.ToArray())), () =>
            {
                ConversationLayout lay = CurrentLayout();
                if (lay == null || offerBox != mb) return;   // answered (Escape) or closed meanwhile
                int ti = lay.ToneIndex();
                string[][] answers = followUp || (offerFlow == null && serviceQuest == null) ? PromptAnswers : QuestAnswers;
                lay.BeginOffer(metaText,
                    () => AnswerOffer(yes, "Accept"),
                    () => AnswerOffer(no, "Decline"), answers[ti][0], answers[ti][1]);
                lay.SetOfferToneLabels(i => answers[i]);
            }, true);   // v0.32.2 (user): Accept / Decline show as the last sentence starts
            // v0.23.14 (user): Escape on an offer = Decline inside the conversation, so the refusal reply is
            // spoken here instead of popping up over the game after the window closed. The next Escape leaves.
            offerNo = no;
            SetCancel(false);
            Debug.Log(LogTag + "Quest offer shown in the conversation (" + meta.Count + " meta paragraph(s)).");
        }

        Button offerNo;

        static FieldInfo FindEventField(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        // Runs the box's OnClose handlers except the named one.
        static void RunOnCloseExcept(DaggerfallMessageBox mb, string skip)
        {
            try
            {
                FieldInfo f = FindEventField(mb.GetType(), "OnClose");
                Delegate d = f != null ? f.GetValue(mb) as Delegate : null;
                if (d == null) return;
                foreach (Delegate h in d.GetInvocationList())
                    if (h.Method.Name != skip)
                        h.DynamicInvoke();
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Box close handler failed: " + e.Message); }
        }

        // GuildQuestListBox setting: the guild's quest list becomes choices in the conversation.
        bool TryQuestPicker(IUserInterfaceManager ui, DaggerfallListPickerWindow picker)
        {
            if (picker == null || !picker.IsSetup || picker.ListBox == null)
                return false;
            ConversationLayout lay = CurrentLayout();
            if (lay == null)
                return false;
            ui.PopWindow();
            var texts = new List<string>();
            var acts = new List<Action>();
            for (int i = 0; i < picker.ListBox.Count; i++)
            {
                int index = i;
                string name = picker.ListBox.GetItem(i).textLabel.Text;
                texts.Add("I'll take the one called " + (name ?? "").Trim().TrimEnd('.') + ".");   // v0.48.6: a sentence, not a bare name
                acts.Add(() =>
                {
                    ConversationLayout l = CurrentLayout();
                    if (l != null) { l.EndOffer(); l.AddPlayerLine("I'll take the one called " + (name ?? "").Trim().TrimEnd('.') + "."); }
                    offerFlowFrame = Time.frameCount;
                    DaggerfallUI.UIManager.PushWindow(picker);
                    picker.ListBox.SelectedIndex = index;
                    picker.ListBox.UseSelectedItem();   // the guild's handler pops the picker and offers that quest
                });
            }
            texts.Add("Never mind, none of these.");
            acts.Add(() =>
            {
                ConversationLayout l = CurrentLayout();
                if (l != null) { l.EndOffer(); l.AddPlayerLine("Never mind."); }
                serviceQuest = null;
            });
            offerFlowFrame = int.MaxValue / 2;   // wait for the pick
            lay.BeginChoices("", texts, acts);
            Log("Guild quest list shown in the conversation ({0} quest(s)).", picker.ListBox.Count);
            return true;
        }

        // v0.38.3 (user): "Get quest" at a guild runs inside the conversation like an NPC's own offer.
        bool TryQuestInConversation(DaggerfallPopupWindow popup, ServiceEntry entry)
        {
            DaggerfallGuildServicePopupWindow gp = popup as DaggerfallGuildServicePopupWindow;
            ConversationLayout layout = CurrentLayout();
            if (!questsInConversation || gp == null || layout == null || entry == null || entry.Button == null || activeWindow == null
                || DaggerfallUI.UIManager.TopWindow != activeWindow)
                return false;
            try
            {
                Type t = gp.GetType();
                FieldInfo bf = FindField(t, "serviceButton"), sf = FindField(t, "service"), gf = FindField(t, "guild");
                if (bf == null || sf == null || !ReferenceEquals(bf.GetValue(gp), entry.Button)) return false;
                if ((GuildServices)sf.GetValue(gp) != GuildServices.Quests) return false;
                IGuild guild = gf != null ? gf.GetValue(gp) as IGuild : null;
                if (guild == null || QuestMachine.Instance == null) return false;
                if (QuestMachine.Instance.IsLastNPCClickedAnActiveQuestor(guild as DaggerfallWorkshop.Utility.IMacroContextProvider))
                {
                    // v0.39.0 (user): she is already this player's questor: vanilla closes the popup and the quest's
                    // own lines for her come next. Here they come in the conversation (quest machine ticked).
                    layout.AddPlayerLine(entry.SaidAs ?? entry.Label);
                    questBoxOwner = QuestMachine.Instance;
                    offerAnswered = true;
                    offerFlowFrame = Time.frameCount;
                    nextQuestTick = 0f;
                    Log("Guild quest asked of an active questor: waiting for the quest's lines in the conversation.");
                    return true;
                }
                layout.AddPlayerLine(entry.SaidAs ?? entry.Label);
                serviceQuest = gp;
                offerFlowFrame = Time.frameCount;
                offerAnswered = false;
                Log("Guild quest asked in the conversation.");
                entry.Button.TriggerMouseClick();
                return true;
            }
            catch (Exception e)
            {
                serviceQuest = null;
                Debug.LogWarning(LogTag + "Guild quest in the conversation failed, using the game's boxes: " + e.Message);
                return false;
            }
        }

        static readonly string[][] QuestAnswers =
        {
            new[] { "I would be glad to help.", "I'm afraid I must decline." },   // Polite
            new[] { "I'll do it.", "Not this time." },                           // Normal
            new[] { "Fine. I'll do it.", "Find someone else." },                 // Blunt
        };

        // v0.23.16 (user: lag opening a quest giver's conversation): DFU generates the quest when the offer window
        // sets up (log "Time to parse quest ... was 438ms": world-data mods load location/block overrides), a
        // one-frame freeze that landed in the middle of the zoom. The zoom and portrait swap now wait until the
        // offer is in the conversation, so the freeze happens on a still frame right after the click (as in
        // vanilla) and the zoom then runs smoothly. Capped at 2 s.
        bool OfferSettingUp
        {
            get
            {
                if (activeWindow == null || Time.unscaledTime - talkOpenedAt > 2f)
                    return false;
                return pendingOffer != null || (offerFlow != null && offerBox == null && !offerAnswered);
            }
        }

        void SetCancel(bool allow)
        {
            try { if (activeWindow != null) activeWindow.AllowCancel = allow; } catch { }
        }

        // Called every tick: Escape while the offer waits declines it.
        void TickOfferEscape()
        {
            if (offerBox == null || offerNo == null || activeWindow == null)
                return;
            bool back = false;
            try { back = InputManager.Instance.GetBackButtonUp(); } catch { }
            if (back)
            {
                Debug.Log(LogTag + "Escape on the quest offer: declined in the conversation.");
                AnswerOffer(offerNo, "Decline");
            }
        }

        void AnswerOffer(Button button, string label)
        {
            // v0.75.1 CM Auto Test sandbox: a quest is never accepted; the offer is declined instead.
            if (label == "Accept" && offerNo != null && CMTest.Block("QuestAccept")) { button = offerNo; label = "Decline"; }
            DaggerfallMessageBox mb = offerBox;
            offerBox = null;
            offerNo = null;
            SetCancel(true);
            offerAnswered = true;
            offerFlowFrame = Time.frameCount;
            WatchHitches("quest " + label);   // v0.23.3: user reported a spike on Decline
            ClearSpeechQueue();   // v0.31.6: Escape while the offer is still being spoken
            ConversationLayout layout = CurrentLayout();
            if (layout != null)
            {
                string said = layout.OfferLabel(label == "Accept" ? 0 : 1);
                layout.EndOffer();
                layout.AddPlayerLine(string.IsNullOrEmpty(said) ? QuestAnswers[layout.ToneIndex()][label == "Accept" ? 0 : 1] : said);
            }
            Face.Request(label == "Accept" ? "Quest:Accept" : "Quest:Decline", label == "Accept" ? "Hap" : "Ang", 6f, "quest " + label);
            Face.Overlay(label == "Accept" ? "Quest:Accept" : "Quest:Decline", label == "Accept" ? "Win" : "Los", "quest " + label);
            if (mb == null)
                return;
            DaggerfallUI.UIManager.PushWindow(mb);
            button.TriggerMouseClick();   // the quest's own handler closes the box and shows the reply
        }

        // Leaving the conversation with an offer open counts as Decline, as vanilla has no way to skip it.
        void ResolveOfferOnEnd()
        {
            offerNo = null;
            SetCancel(true);
            offerFlow = null;
            serviceQuest = null;
            questBoxOwner = null;
            pendingOffer = null;
            if (deferredPrompt != null)
            {
                // Left before the prompt came back: it shows as the game's own box, unanswered.
                deferredPrompt.ParentPanel.Enabled = true;
                try { DaggerfallUI.UIManager.PushWindow(deferredPrompt); } catch { }
                deferredPrompt = null;
            }
            if (offerBox == null)
                return;
            List<Button> buttons = GetBoxButtons(offerBox);
            Button no = FindBoxButton(buttons, DaggerfallMessageBox.MessageBoxButtons.No);
            DaggerfallMessageBox mb = offerBox;
            offerBox = null;
            if (no != null)
            {
                DaggerfallUI.UIManager.PushWindow(mb);
                no.TriggerMouseClick();
            }
        }

        bool SkinReady(DaggerfallTalkWindow w)
        {
            SkinRecord rec;
            return !skinEnabled || layoutMode != 0 || (skins.TryGetValue(w, out rec) && (rec.done || rec.failed));
        }

        internal ConversationLayout CurrentLayout()
        {
            SkinRecord rec;
            if (activeWindow != null && skins.TryGetValue(activeWindow, out rec))
                return rec.layout;
            return null;
        }

        static List<Button> GetBoxButtons(DaggerfallMessageBox mb)
        {
            FieldInfo f = typeof(DaggerfallMessageBox).GetField("buttons", Any);
            List<Button> list = f != null ? f.GetValue(mb) as List<Button> : null;
            return list ?? new List<Button>();
        }

        static Button FindBoxButton(List<Button> buttons, DaggerfallMessageBox.MessageBoxButtons which)
        {
            foreach (Button b in buttons)
                if (b != null && b.Tag is DaggerfallMessageBox.MessageBoxButtons && (DaggerfallMessageBox.MessageBoxButtons)b.Tag == which)
                    return b;
            return null;
        }

        // The box's text, as paragraphs: lines are joined, a vertical gap starts a new paragraph.
        static List<string> GetBoxParagraphs(DaggerfallMessageBox mb)
        {
            var result = new List<string>();
            FieldInfo f = typeof(DaggerfallMessageBox).GetField("label", Any);
            MultiFormatTextLabel label = f != null ? f.GetValue(mb) as MultiFormatTextLabel : null;
            if (label == null)
                return result;
            StringBuilder sb = new StringBuilder();
            float lastBottom = float.MinValue;
            foreach (TextLabel l in label.TextLabels)
            {
                if (l == null)
                    continue;
                string t = (l.Text ?? "").Trim();
                bool gap = lastBottom > float.MinValue && l.Position.y - lastBottom > 3f;
                if ((gap || t.Length == 0) && sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Length = 0;
                }
                if (t.Length > 0)
                {
                    if (sb.Length > 0 && Math.Abs(l.Position.y - lastBottom) < 1f && sb.Length > 0)
                        sb.Append(' ');   // same paragraph, new line
                    else if (sb.Length > 0)
                        sb.Append(' ');
                    sb.Append(t);
                }
                lastBottom = l.Position.y + Mathf.Max(1, l.TextHeight);
            }
            if (sb.Length > 0)
                result.Add(sb.ToString());
            return result;
        }

        static readonly Regex MetaPattern = new Regex(
            @"you will need to travel|this is a local quest|days?'? travel|you have \d+ days|within \d+ days|in \d+ days|travel to the (north|south|east|west)",
            RegexOptions.IgnoreCase);

        static bool IsMetaParagraph(string p)
        {
            return MetaPattern.IsMatch(p);
        }
    }
}
