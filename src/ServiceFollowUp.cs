// Conversation Mode v0.47.0 (user 2026-12-17: "we needed a global services implementation"): every follow-up a
// service opens is answered inside the conversation, for every service of every NPC (vanilla or another mod's popup).
// After a service row runs, the next window that appears within a moment is read generically:
//   - DaggerfallListPickerWindow (and subclasses: tavern menu, training skills, OrderService's weapon types, guild
//     quest pickers...): each item is a row continuing "I'd like..." ([Service:Pick:<Tone>]).
//   - DaggerfallMessageBox with buttons (prices, Yes/No confirmations, cure disease, summoning...): the NPC says the
//     box text, the buttons are answers worded by tone ([Service:Answer:<Button>:<Tone>]).
//   - DaggerfallMessageBox without buttons (results: "you are not hungry", "trained", spymaster news): the NPC says it.
//   - DaggerfallInputMessageBox with a numeric box (donations, other mods' amounts): sums worded in the sentence plus
//     "an amount of my own..." which shows the vanilla box.
// Full windows (trade, spellbook, spell/potion/item makers, banking, travel map) are the service itself and open as
// they are. Anything else is left alone and logged ("Service follow-up: ... left alone"), so it can be added.
// Each pick runs the window's own handler (UseSelectedItem / the button / the input event), so the game's logic,
// and any mod's, runs unchanged; the next follow-up is caught again, so chains (Yes -> skill list) stay in the talk.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        StaticNPC followNpc;
        float followUntil = -1f;
        bool followOpenStep;
        string followSaid;   // the sentence the player used to ask for the service (context for the next step)
        public static string FollowUpGreeting;   // said instead of the greeting when the conversation reopens for a follow-up
        const float FollowWindow = 1.5f;

        static readonly string[] PickLead = { "I would like...", "I'd like...", "Give me..." };

        void BeginFollowUp(DaggerfallPopupWindow popup, ServiceEntry entry)
        {
            StaticNPC n = popup != null ? PopupNpc(popup) : null;
            if (n == null && TalkManager.Instance != null) n = TalkManager.Instance.StaticNPC;
            if (n != null) followNpc = n;
            followUntil = Time.realtimeSinceStartup + FollowWindow;
            followSaid = entry != null ? entry.SaidAs : null;
        }

        // From TickServices while no conversation and no service popup is up. True = absorbed.
        bool TickFollowUp(IUserInterfaceWindow top)
        {
            if (followNpc == null || followUntil < 0f) return false;
            if (pendingOffer != null || FlowOwner != null) return false;   // quest offers have their own path
            if (Time.realtimeSinceStartup > followUntil) { followUntil = -1f; return false; }
            if (DaggerfallUI.Instance != null && top == DaggerfallUI.Instance.DaggerfallHUD) return false;
            DaggerfallPopupWindow p = top as DaggerfallPopupWindow;
            if (p == null || top is DaggerfallTalkWindow || top is DaggerfallQuestPopupWindow) return false;
            if (!(p is DaggerfallListPickerWindow || p is DaggerfallMessageBox || p is DaggerfallInputMessageBox))
            {
                Debug.Log(LogTag + "Service follow-up: " + p.GetType().FullName + " (" + (p.GetType().BaseType != null ? p.GetType().BaseType.Name : "-") + ") is a full window or unknown; left alone.");
                followUntil = -1f;
                return false;
            }
            EnsureSetup(p);   // v0.54.6: never wait for the game to draw it first
            if (!p.IsSetup) return false;
            string prompt;
            List<ServiceEntry> entries = ReadFollowUp(p, out prompt);
            if (entries == null) { followUntil = -1f; return false; }
            followUntil = -1f;
            foreach (ServiceEntry e in entries) { e.FromMenu = false; e.FollowUp = true; }
            servicePopup = p;
            serviceTalkOpened = false;
            CurrentServices.Clear();
            CurrentServices.AddRange(entries);
            ServicesVersion++;
            FollowUpGreeting = !string.IsNullOrEmpty(prompt) ? prompt : entries.Count > 0 ? FollowLine("Service:Which", "Which will it be?") : null;
            followOpenStep = entries.Count > 0;
            Debug.Log(LogTag + "Service follow-up: " + p.GetType().Name + " with " + entries.Count + " choice(s)" + (prompt != null ? ", text \"" + Shorten(prompt) + "\"" : "") + ", answered in the conversation.");
            try { OpenTalk(followNpc, "service follow-up"); }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Service follow-up: reopening the talk failed: " + ex.Message); ClearService(true); return false; }
            return true;
        }

        static string FollowLine(string key, string fallback)
        {
            string mood = SvcMood();
            return SvcReply(null, key + ":" + mood, fallback);
        }

        // null = not readable (leave the vanilla window); empty list = text only (the NPC says it).
        List<ServiceEntry> ReadFollowUp(DaggerfallPopupWindow p, out string prompt)
        {
            prompt = null;
            try
            {
                DaggerfallInputMessageBox ib = p as DaggerfallInputMessageBox;
                if (ib != null)
                {
                    if (ib.TextBox == null || !ib.TextBox.Numeric) return null;   // free text (names...) stays vanilla
                    prompt = InputPrompt(ib);
                    bool gold = (prompt ?? "").IndexOf("gold", StringComparison.OrdinalIgnoreCase) >= 0 || p.GetType().Name.IndexOf("Donat", StringComparison.OrdinalIgnoreCase) >= 0;
                    int[] sums = gold ? new[] { 10, 50, 100, 500, 1000 } : new[] { 1, 2, 3, 5, 10 };
                    var r = new List<ServiceEntry>();
                    foreach (int n0 in sums)
                    {
                        int n = n0;
                        r.Add(new ServiceEntry { Label = gold ? n + " gold" : n.ToString(), Kind = "Amount", Run = () => { ib.TextBox.Text = n.ToString(); ib.textBox_OnAcceptUserInputHandler(ib.TextBox, n.ToString()); } });
                    }
                    r.Add(new ServiceEntry { Label = "an amount of my own", Kind = "OwnAmount", Run = null, Button = null });
                    return r;
                }
                List<ServiceEntry> e = ReadMenu(p, out prompt);
                DaggerfallMessageBox box = p as DaggerfallMessageBox;
                if (box != null)
                {
                    if (prompt == null) { List<string> paras = GetBoxParagraphs(box); if (paras.Count > 0) prompt = string.Join(" ", paras.ToArray()); }
                    foreach (ServiceEntry x in e) x.Kind = "Answer";
                    if (e.Count == 0 && string.IsNullOrEmpty(prompt)) return null;
                    return e;
                }
                foreach (ServiceEntry x in e) x.Kind = "Pick";
                return e.Count > 0 ? e : null;
            }
            catch (Exception ex)
            {
                Debug.LogWarning(LogTag + "Service follow-up read failed for " + p.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        static string InputPrompt(DaggerfallInputMessageBox ib)
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                Collect(ib.NativePanel, sb, 0, ib.TextBox);
                string s = sb.ToString().Trim();
                return s.Length > 0 ? s : null;
            }
            catch { return null; }
        }

        static void Collect(Panel panel, System.Text.StringBuilder sb, int depth, BaseScreenComponent skip)
        {
            if (panel == null || depth > 6) return;
            foreach (BaseScreenComponent c in panel.Components)
            {
                if (c == skip) continue;
                TextLabel tl = c as TextLabel;
                if (tl != null && !string.IsNullOrEmpty(tl.Text)) sb.Append(tl.Text.Trim()).Append(' ');
                MultiFormatTextLabel ml = c as MultiFormatTextLabel;
                if (ml != null) foreach (TextLabel l in ml.TextLabels) if (!string.IsNullOrEmpty(l.Text)) sb.Append(l.Text.Trim()).Append(' ');
                Panel sub = c as Panel;
                if (sub != null) Collect(sub, sb, depth + 1, skip);
            }
        }

        // Called once the reopened conversation is up: the follow-up step.
        void TickFollowUpStep()
        {
            if (!followOpenStep || activeWindow == null) return;
            ConversationLayout lay = CurrentLayout();
            if (lay == null || !serviceTalkOpened) return;
            followOpenStep = false;
            OpenFollowUp(lay);
        }

        static readonly Dictionary<string, string[]> AnswerWords = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Yes",    new[] { "Yes, please.", "Yes.", "Fine, do it." } },
            { "No",     new[] { "No, thank you.", "No.", "Forget it." } },
            { "OK",     new[] { "Very well.", "Alright.", "Fine." } },
            { "Accept", new[] { "I accept.", "Deal.", "Deal." } },
            { "Reject", new[] { "I must decline.", "No deal.", "No." } },
            { "Cancel", new[] { "Never mind, thank you.", "Never mind.", "Forget it." } },
        };

        void OpenFollowUp(ConversationLayout lay)
        {
            int tone = lay.ToneIndex();
            var rows = new List<ConversationLayout.ResponseRow>();
            bool answers = true;
            foreach (ServiceEntry e in CurrentServices) if (e.Kind != "Answer") answers = false;
            if (answers)
            {
                // Confirmations: whole answers in the main menu (each one sentence).
                foreach (ServiceEntry e in CurrentServices)
                {
                    ServiceEntry entry = e;
                    string key = (entry.Label ?? "").Trim();
                    string[] fb;
                    if (!AnswerWords.TryGetValue(key, out fb)) { string w = key.TrimEnd('.', '!', '?') + "."; fb = new[] { w, w, w }; }   // v0.48.6: an answer is a sentence
                    string said = SvcSay("Service:Answer:" + key, tone, fb, false);
                    rows.Add(new ConversationLayout.ResponseRow { Labels = new[] { said, said, said }, Act = () => FollowPick(entry, said) });
                }
                lay.SetResponseRows(rows, true, null, null);
                lay.ServiceRows = true;
                return;
            }
            string lead = SvcSay("Service:Pick:Lead", tone, PickLead, true);
            if (!lead.TrimEnd().EndsWith("...")) lead = PickLead[Mathf.Clamp(tone, 0, 2)];
            if (lead.Length > 0 && char.IsLower(lead[0])) lead = char.ToUpperInvariant(lead[0]) + lead.Substring(1);   // "if I may, I'd like..." opens the sentence
            var frags = new List<string> { lead };
            string end = ".";
            foreach (ServiceEntry e in CurrentServices)
            {
                ServiceEntry entry = e;
                if (entry.Kind == "OwnAmount")
                {
                    string own = "an amount of my own choosing...";
                    rows.Add(new ConversationLayout.ResponseRow { Labels = new[] { own, own, own }, Opens = true, Act = () => FollowOwnAmount() });
                    continue;
                }
                // v0.53.2 PLAYER-DIALOGUE-RULES 2.4: the final row is a written line with the item in it
                // ([Service:Pick:Item:<Tone>], "the %item%price, please."), never the bare label after "...".
                string item = ItemRow(entry.Label, tone, end);
                string said = JoinFollow(lead, item, tone);
                rows.Add(new ConversationLayout.ResponseRow { Labels = new[] { item, item, item }, Act = () => FollowPick(entry, said) });
            }
            string head = ConversationLayout.Lead(ContextualResponses.HeaderText(SvcFill(lead, tone, -1, null)));
            if (!ConversationLayout.CategoriesLeft)
                {
                string nm = SvcSay("Row:Back", tone, new[] { "...never mind.", "...never mind.", "...never mind." }, false);
                rows.Add(new ConversationLayout.ResponseRow { Labels = new[] { nm, nm, nm }, Act = () => lay.ClearResponseRows() });   // v0.48.7: writer's Row:Back
            }
            lay.SetResponseRows(rows, true, ConversationLayout.CategoriesLeft ? new[] { head, head, head } : null, () => lay.ClearResponseRows());
            lay.ServiceRows = true;
        }

        static string JoinFollow(string lead, string item, int tone)
        {
            return SvcFill(ContextualResponses.JoinSentence(new List<string> { lead, item }, false), tone, -1, null);
        }

        static readonly string[] ItemRowFallback = { "the %item%price, please.", "the %item%price.", "the %item%price." };

        static string ItemRow(string label, int tone, string end)
        {
            string phrase = ItemPhrase(label);
            string price = "";
            var m = System.Text.RegularExpressions.Regex.Match(phrase, @"^(.*?)( for \d+ gold)$");
            if (m.Success) { phrase = m.Groups[1].Value.Trim(); price = m.Groups[2].Value; }
            phrase = System.Text.RegularExpressions.Regex.Replace(phrase, @"^(the|a|an|some)\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (phrase.Length == 0) return ItemPhrase(label) + end;
            string t = SvcSay("Service:Pick:Item", tone, ItemRowFallback, false);
            if (t == null || t.IndexOf("%item", StringComparison.Ordinal) < 0) t = ItemRowFallback[Mathf.Clamp(tone, 0, 2)];
            return t.Replace("%item", phrase).Replace("%price", price);
        }

        // "Short Blades" -> "short blades"; keeps capitals of names (a word with a capital after the first letter, or "I").
        static string ItemPhrase(string label)
        {
            string s = (label ?? "").Trim().TrimEnd('.', '!', '?');
            // "Ale (2 gold)" -> "ale for 2 gold"; any other bracket is dropped (no brackets in spoken lines).
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\(\s*(\d+)\s*(gold|gp)\s*\)", " for $1 gold", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*[\(\[][^\)\]]*[\)\]]", "").Trim();
            var words = s.Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (w.Length == 0 || w == "I") continue;
                bool inner = false;
                for (int k = 1; k < w.Length; k++) if (char.IsUpper(w[k])) inner = true;
                if (!inner && char.IsUpper(w[0]) && (w.Length == 1 || char.IsLower(w[1]))) words[i] = char.ToLowerInvariant(w[0]) + w.Substring(1);
            }
            return string.Join(" ", words);
        }

        void FollowPick(ServiceEntry entry, string said)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            lay.ClearResponseRows();
            lay.AddPlayerLine(said);
            entry.SaidAs = said;
            Debug.Log(LogTag + "Service follow-up: picked '" + entry.Label + "'.");
            string mood = SvcMood();
            string reply = entry.Kind == "Answer" ? null : SvcReply(null, "Service:Reply:" + mood, null);
            if (string.IsNullOrEmpty(reply)) RunService(entry);
            else SayLines(SplitSpeech(reply), () => RunService(entry));
        }

        // ---- v0.48.1 (user: "it opens the menu, closes it and restarts the UI. Everything's gotta be contained") ----
        // A service is run WITHOUT closing the conversation. The UI manager's window stack is reordered silently (no
        // OnPush/OnPop, no window-change event): the hidden popup (or the follow-up window being answered) is put on
        // top for the one call to its button / list handler, so its own CloseWindow() closes itself and not the talk.
        // Whatever the handler opened is then taken off the stack again before it is ever drawn:
        //   - a list / button box / text box / numeric box: answered as the next step of this same conversation;
        //   - a full window (trade, spellbook, makers, bank, travel map): left on top of the conversation; closing it
        //     returns to the conversation.
        // The original popup (still alive or not) stays parked under the talk. Any failure falls back to the old path.
        static FieldInfo stackField;
        static List<IUserInterfaceWindow> StackList()
        {
            try
            {
                if (stackField == null) stackField = typeof(UserInterfaceManager).GetField("windows", BindingFlags.Instance | BindingFlags.NonPublic);
                var st = stackField != null ? stackField.GetValue(DaggerfallUI.UIManager) as Stack<IUserInterfaceWindow> : null;
                if (st == null) return null;
                var l = new List<IUserInterfaceWindow>(st.ToArray());
                l.Reverse();   // bottom .. top
                return l;
            }
            catch { return null; }
        }
        static bool SetStack(List<IUserInterfaceWindow> bottomToTop)
        {
            try
            {
                var st = stackField != null ? stackField.GetValue(DaggerfallUI.UIManager) as Stack<IUserInterfaceWindow> : null;
                if (st == null) return false;
                st.Clear();
                foreach (IUserInterfaceWindow w in bottomToTop) st.Push(w);
                return true;
            }
            catch { return false; }
        }

        DaggerfallPopupWindow basePopup;                    // the NPC's own service popup, parked under the talk
        readonly List<ServiceEntry> baseServices = new List<ServiceEntry>();
        bool inPlaceRun;

        bool RunInPlace(ServiceEntry entry)
        {
            DaggerfallTalkWindow talk = activeWindow;
            DaggerfallPopupWindow popup = servicePopup;
            if (talk == null || popup == null || entry == null || entry.Quest || inPlaceRun) { Debug.Log(LogTag + "Service '" + (entry != null ? entry.Label : "?") + "': not run in place (talk " + (talk != null) + ", popup " + (popup != null) + ", quest " + (entry != null && entry.Quest) + ")."); return false; }
            if (!(DaggerfallUI.UIManager is UserInterfaceManager)) return false;
            List<IUserInterfaceWindow> list = StackList();
            if (list == null || list.Count == 0 || list[list.Count - 1] != talk) { Debug.Log(LogTag + "Service '" + entry.Label + "': not run in place, the conversation is not the top window (" + (list != null && list.Count > 0 ? list[list.Count - 1].GetType().Name : "-") + ")."); return false; }
            bool parked = list.Contains(popup);
            if (parked && list.IndexOf(popup) > list.IndexOf(talk)) { Debug.Log(LogTag + "Service '" + entry.Label + "': not run in place, its window is above the conversation."); return false; }
            if (!entry.FollowUp)
            {
                basePopup = popup;
                baseServices.Clear();
                baseServices.AddRange(CurrentServices);
            }
            list.Remove(popup);
            list.Add(popup);
            if (!SetStack(list)) return false;
            Log("Service '{0}' runs under the conversation ({1}).", entry.Label, popup.GetType().Name);
            inPlaceRun = true;
            try
            {
                EnsureSetup(popup);   // v0.54.4
                if (entry.FromMenu) hudSeenAt = Time.realtimeSinceStartup;
                if (entry.Run != null) entry.Run();
                else if (entry.Button != null) entry.Button.TriggerMouseClick();
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Service '" + entry.Label + "' failed: " + ex.Message); }
            finally { inPlaceRun = false; }

            list = StackList();
            if (list == null) return true;
            int ti = list.IndexOf(talk);
            if (ti < 0)
            {
                // The handler closed the conversation itself: whatever it opened is shown as it is.
                Debug.Log(LogTag + "Service '" + entry.Label + "' closed the conversation itself; its next window is answered in a reopened conversation.");
                ClearService(false);
                // v0.54.4 (user: Order Service's armourer list + "Sound good?" box stayed vanilla): a service that pops the
                // talk itself still gets its next list / box / amount answered in the conversation (it reopens).
                if (!entry.Quest)
                {
                    BeginFollowUp(popup, entry);
                    // v0.54.6 (user: "the scroll blinks for a frame, I don't want to see it at all"): the window it just
                    // pushed is answered now, in the same frame, before the game ever draws it.
                    DaggerfallPopupWindow nw = DaggerfallUI.UIManager.TopWindow as DaggerfallPopupWindow;
                    if (nw != null && nw != popup && (nw is DaggerfallListPickerWindow || nw is DaggerfallMessageBox || nw is DaggerfallInputMessageBox))
                    {
                        EnsureSetup(nw);
                        if (!TickFollowUp(nw)) Debug.Log(LogTag + "Service follow-up: " + nw.GetType().Name + " could not be answered at once; it shows as it is.");
                    }
                }
                return true;
            }
            IUserInterfaceWindow next = null;
            for (int i = list.Count - 1; i > ti; i--)
                if (list[i] != popup) { next = list[i]; break; }
            bool popupAlive = list.Contains(popup);
            var below = new List<IUserInterfaceWindow>();
            var above = new List<IUserInterfaceWindow>();
            for (int i = 0; i < list.Count; i++)
            {
                IUserInterfaceWindow w = list[i];
                if (w == talk || w == popup || w == next) continue;
                if (i < ti) below.Add(w); else above.Add(w);
            }
            if (popupAlive && parked) below.Add(popup);   // a follow-up window that stayed open is dropped
            // v0.54.7 (user: after selling, the "Could you..." path was gone until the talk was reopened): the NPC's own
            // service popup closes itself when its button runs (Sell, Food...). It is parked under the talk again, so its
            // services stay in this conversation; it is closed for good when the conversation ends.
            if (basePopup != null && !list.Contains(basePopup) && !below.Contains(basePopup))
            {
                below.Add(basePopup);
                Debug.Log(LogTag + "Service '" + entry.Label + "': " + basePopup.GetType().Name + " closed itself; kept under the conversation so its services stay.");
            }
            DaggerfallPopupWindow np = next as DaggerfallPopupWindow;
            string prompt = null;
            List<ServiceEntry> entries = null;
            bool readable = np != null && !(next is DaggerfallTalkWindow)
                && (np is DaggerfallListPickerWindow || np is DaggerfallMessageBox || np is DaggerfallInputMessageBox);
            if (readable) entries = ReadFollowUp(np, out prompt);
            var final = new List<IUserInterfaceWindow>(below) { talk };
            final.AddRange(above);
            bool full = next != null && entries == null;
            if (full) final.Add(next);   // a full window (trade...) opens over the conversation
            SetStack(final);
            if (full)
                Debug.Log(LogTag + "Service '" + entry.Label + "' opened " + next.GetType().Name + " over the conversation.");

            ConversationLayout lay = CurrentLayout();
            if (entries != null)
            {
                foreach (ServiceEntry e in entries) { e.FromMenu = false; e.FollowUp = true; }
                servicePopup = np;
                CurrentServices.Clear();
                CurrentServices.AddRange(entries);
                ServicesVersion++;
                Debug.Log(LogTag + "Service follow-up: " + np.GetType().Name + " with " + entries.Count + " choice(s)" + (prompt != null ? ", text \"" + Shorten(prompt) + "\"" : "") + ", answered in place.");
                string say = !string.IsNullOrEmpty(prompt) ? prompt : entries.Count > 0 ? FollowLine("Service:Which", "Which will it be?") : null;
                if (entries.Count == 0)
                {
                    // text only: the NPC says it and the service is done
                    BackToBaseServices();
                    if (lay != null && say != null) SayLines(SplitSpeech(say), null);
                }
                else if (lay != null)
                {
                    if (say != null) SayLines(SplitSpeech(say), () => { ConversationLayout l2 = CurrentLayout(); if (l2 != null) OpenFollowUp(l2); });
                    else OpenFollowUp(lay);
                }
            }
            else
                BackToBaseServices();
            return true;
        }

        // v0.54.4 (user: "buying food and drinks from the innkeeper doesn't work"): a window answered in the conversation
        // is never drawn, so the game never ran its Setup(). A list picker only wires its list to OnItemPicked in Setup,
        // so picking "Ale" did nothing (no gold, no health). The window is set up first, the way the game would.
        static MethodInfo setupMethod;
        static FieldInfo isSetupField;
        static void EnsureSetup(DaggerfallPopupWindow w)
        {
            if (w == null || w.IsSetup) return;
            try
            {
                if (setupMethod == null) setupMethod = typeof(DaggerfallBaseWindow).GetMethod("Setup", BindingFlags.Instance | BindingFlags.NonPublic);
                if (isSetupField == null) isSetupField = typeof(DaggerfallBaseWindow).GetField("isSetup", BindingFlags.Instance | BindingFlags.NonPublic);
                if (setupMethod == null || isSetupField == null) return;
                setupMethod.Invoke(w, null);   // virtual: runs the window's own Setup
                isSetupField.SetValue(w, true);
                Debug.Log(LogTag + "Service: set up " + w.GetType().Name + " before answering it in the conversation.");
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "Service: setting up " + w.GetType().Name + " failed: " + (ex.InnerException ?? ex).Message); }
        }

        // The chain is over: the NPC's own services come back (if its popup still lives under the talk).
        void BackToBaseServices()
        {
            CurrentServices.Clear();
            if (basePopup != null && DaggerfallUI.UIManager.ContainsWindow(basePopup))
            {
                servicePopup = basePopup;
                CurrentServices.AddRange(baseServices);
            }
            else
            {
                servicePopup = null;
                serviceTalkOpened = false;
            }
            ServicesVersion++;
        }

        // "An amount of my own...": the vanilla number box comes back on top of the talk.
        void FollowOwnAmount()
        {
            if (servicePopup == null) return;
            DaggerfallPopupWindow box = servicePopup;
            DaggerfallTalkWindow talk = activeWindow;
            ClearService(true);
            if (talk != null && DaggerfallUI.UIManager.TopWindow == talk) talk.CloseWindow();
            Log("Service follow-up: the player names an amount in the game's box.");
        }
    }
}
