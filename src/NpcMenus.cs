// Conversation Mode v0.34.0: other mods' NPC menus inside the conversation.
//
// Mods that give an NPC its own menu (followers, custom NPCs with a service, ...) push a window of their own when
// the NPC is clicked. Without knowing those mods, any popup that opens straight from gameplay while the player is
// pointing at an NPC is read here:
//   - DaggerfallListPickerWindow: every list item becomes a row; picking it selects the item and "uses" it, so the
//     mod's own OnItemPicked handler runs unchanged.
//   - DaggerfallMessageBox with buttons: the box text is said by the NPC, the buttons become rows.
//   - any other DaggerfallPopupWindow: its buttons (label text, or the field name when the art is baked in) become rows.
// The menu window stays on the stack, hidden under the conversation (the same path as the vanilla service popups),
// and a picked row closes the conversation and clicks the real button. Nothing is patched and nothing runs between
// clicks: the check happens once, when a new window appears on top.
// Every absorbed or skipped menu is written to Player.log with its type and choices ("NPC menu ...").

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Questing;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        IUserInterfaceWindow menuSeen;     // last top window looked at (each window is looked at once)
        float hudSeenAt = -100f;           // last time gameplay (the HUD) was on top
        string menuPrompt;                 // box text the NPC says once the conversation is open

        const float MenuClickWindow = 1.0f;   // the menu must open within this many seconds of leaving gameplay
        const float MenuNpcReach = 4.5f;

        static readonly string[] SkipButtonWords = { "scroll", "up", "down", "previous", "next", "exit", "close", "cancel", "arrow" };

        // A mod window built on a vanilla game window other than the plain popup / list / message box (e.g. a mod's
        // pause menu, which opened with Esc while the player happened to face an NPC).
        static bool ExtendsVanillaWindow(Type t)
        {
            for (Type b = t.BaseType; b != null && b != typeof(DaggerfallPopupWindow); b = b.BaseType)
                if (b.Namespace != null && b.Namespace.StartsWith("DaggerfallWorkshop", StringComparison.Ordinal)
                    && b != typeof(DaggerfallListPickerWindow) && b != typeof(DaggerfallMessageBox))
                    return true;
            return false;
        }

        void TickNpcMenus(IUserInterfaceWindow top)
        {
            if (top == null)
                return;
            if (DaggerfallUI.Instance != null && top == DaggerfallUI.Instance.DaggerfallHUD)
            {
                hudSeenAt = Time.realtimeSinceStartup;
                menuSeen = top;
                return;
            }
            if (top == menuSeen)
                return;
            DaggerfallPopupWindow popup = top as DaggerfallPopupWindow;
            if (popup == null || top is DaggerfallTalkWindow)
            {
                menuSeen = top;
                return;
            }
            if (!popup.IsSetup)
                return;   // look again once it has built its controls
            menuSeen = top;
            if (Time.realtimeSinceStartup - hudSeenAt > MenuClickWindow)
                return;   // not opened straight from gameplay
            if (pendingOffer != null || FlowOwner != null || top is DaggerfallQuestPopupWindow)
                return;   // quest offers have their own path

            Type t = top.GetType();
            bool vanilla = t.Namespace != null && t.Namespace.StartsWith("DaggerfallWorkshop", StringComparison.Ordinal);
            bool known = t == typeof(DaggerfallListPickerWindow) || top is DaggerfallMessageBox;
            if (vanilla && !known)
                return;   // vanilla windows (inventory, spellbook, ...) are never NPC menus
            if (!vanilla && ExtendsVanillaWindow(t))
                return;   // v0.39.9 (audit): a mod's version of a vanilla window (pause menu, inventory...) isn't an NPC menu

            MonoBehaviour npc = NpcUnderActivation();
            if (npc == null)
            {
                if (!vanilla)
                    Debug.Log(LogTag + "NPC menu check: " + Describe(t) + " opened, but the player is not pointing at an NPC; leaving it alone.");
                return;
            }

            if (TakeQuestPrompt(top as DaggerfallMessageBox, npc as StaticNPC))
                return;   // v0.39.0: quest Yes/No prompts are answered in the conversation's answer slot

            string prompt;
            List<ServiceEntry> entries = ReadMenu(popup, out prompt);
            if (entries.Count == 0)
            {
                // Button-less boxes (quest "say" text, NPC info) stay as they are.
                if (!(top is DaggerfallMessageBox))
                    Debug.Log(LogTag + "NPC menu " + Describe(t) + " on " + npc.name + ": no choices found, leaving it alone. Fields: " + FieldList(t));
                return;
            }

            var sb = new StringBuilder();
            foreach (ServiceEntry e in entries)
                sb.Append(sb.Length > 0 ? " | " : "").Append(e.Label);
            Debug.Log(LogTag + "NPC menu " + Describe(t) + " on " + npc.name + ": " + entries.Count + " choice(s) [" + sb + "]"
                + (prompt != null ? ", text \"" + Shorten(prompt) + "\"" : "") + ", opening the conversation.");

            servicePopup = popup;
            serviceTalkOpened = false;
            CurrentServices.Clear();
            foreach (ServiceEntry e in entries)
                e.FromMenu = true;
            CurrentServices.AddRange(entries);
            ServicesVersion++;
            menuPrompt = prompt;

            StaticNPC s = npc as StaticNPC;
            if (s != null)
                OpenTalk(s, "npc menu");
            else
                GameManager.Instance.TalkManager.TalkToMobileNPC((MobilePersonNPC)npc);
        }

        // The NPC the player clicked: the activation ray from the screen centre, else from the mouse cursor.
        static MonoBehaviour NpcUnderActivation()
        {
            Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            if (cam == null)
                return null;
            var rays = new List<Ray> { new Ray(cam.transform.position, cam.transform.forward) };
            try { rays.Add(cam.ScreenPointToRay(Input.mousePosition)); } catch { }
            foreach (Ray ray in rays)
            {
                RaycastHit hit;
                if (!Physics.Raycast(ray, out hit, MenuNpcReach))
                    continue;
                StaticNPC s = hit.transform.GetComponentInParent<StaticNPC>();
                if (s != null)
                    return s;
                MobilePersonNPC m = hit.transform.GetComponentInParent<MobilePersonNPC>();
                if (m != null)
                    return m;
            }
            // The click may have been on the NPC while the cursor has since moved: the quest machine keeps the last
            // clicked static NPC; take it only if it stands within reach.
            StaticNPC last = QuestMachine.Instance != null ? QuestMachine.Instance.LastNPCClicked : null;
            if (last != null && Vector3.Distance(last.transform.position, cam.transform.position) <= MenuNpcReach)
                return last;
            return null;
        }

        static List<ServiceEntry> ReadMenu(DaggerfallPopupWindow popup, out string prompt)
        {
            prompt = null;
            var entries = new List<ServiceEntry>();
            try
            {
                DaggerfallListPickerWindow picker = popup as DaggerfallListPickerWindow;
                if (picker != null)
                {
                    ListBox lb = picker.ListBox;
                    for (int i = 0; lb != null && i < lb.Count; i++)
                    {
                        ListBox.ListItem li = lb.GetItem(i);
                        if (li == null || li.textLabel == null || !li.Enabled || string.IsNullOrEmpty(li.textLabel.Text))
                            continue;
                        int index = i;
                        entries.Add(new ServiceEntry
                        {
                            Label = SentenceCase(li.textLabel.Text.Trim()),
                            Run = () => { lb.SelectedIndex = index; lb.UseSelectedItem(); },
                        });
                    }
                    return entries;
                }

                DaggerfallMessageBox box = popup as DaggerfallMessageBox;
                if (box != null)
                {
                    foreach (Button b in GetBoxButtons(box))
                    {
                        if (b == null || !b.Enabled)
                            continue;
                        string label = b.Tag is DaggerfallMessageBox.MessageBoxButtons
                            ? ((DaggerfallMessageBox.MessageBoxButtons)b.Tag).ToString()
                            : (b.Label != null ? b.Label.Text : null);
                        if (string.IsNullOrEmpty(label))
                            continue;
                        entries.Add(new ServiceEntry { Label = SentenceCase(label), Button = b });
                    }
                    if (entries.Count > 0)
                    {
                        List<string> paras = GetBoxParagraphs(box);
                        if (paras.Count > 0)
                            prompt = string.Join(" ", paras.ToArray());
                    }
                    return entries;
                }

                // Any other popup: its Button fields first (they carry the mod's own names), then labelled buttons
                // found in its panels.
                var seen = new HashSet<Button>();
                for (Type t = popup.GetType(); t != null && t != typeof(DaggerfallPopupWindow); t = t.BaseType)
                {
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!typeof(Button).IsAssignableFrom(f.FieldType))
                            continue;
                        Button b = f.GetValue(popup) as Button;
                        if (b == null || seen.Contains(b) || b.Parent == null || !b.Enabled)
                            continue;
                        seen.Add(b);
                        string label = b.Label != null && !string.IsNullOrEmpty(b.Label.Text) ? b.Label.Text : NameFromField(f.Name);
                        if (UsableLabel(label))
                            entries.Add(new ServiceEntry { Label = SentenceCase(label.Trim()), Button = b });
                    }
                }
                CollectLabelledButtons(popup.NativePanel, seen, entries, 0);
            }
            catch (Exception e)
            {
                Debug.LogWarning(LogTag + "NPC menu read failed for " + popup.GetType().Name + ": " + e.Message);
                entries.Clear();
            }
            return entries;
        }

        static void CollectLabelledButtons(Panel panel, HashSet<Button> seen, List<ServiceEntry> entries, int depth)
        {
            if (panel == null || depth > 8)
                return;
            foreach (BaseScreenComponent c in panel.Components)
            {
                Button b = c as Button;
                if (b != null && !seen.Contains(b) && b.Enabled)
                {
                    seen.Add(b);
                    string label = b.Label != null ? b.Label.Text : null;
                    if (UsableLabel(label))
                        entries.Add(new ServiceEntry { Label = SentenceCase(label.Trim()), Button = b });
                }
                Panel p = c as Panel;
                if (p != null)
                    CollectLabelledButtons(p, seen, entries, depth + 1);
            }
        }

        static bool UsableLabel(string label)
        {
            if (string.IsNullOrEmpty(label) || label.Trim().Length == 0)
                return false;
            string l = label.Trim().ToLowerInvariant();
            foreach (string w in SkipButtonWords)
                if (l == w || l.StartsWith(w + " ", StringComparison.Ordinal) || l.EndsWith(" " + w, StringComparison.Ordinal))
                    return false;
            return true;
        }

        // "followMeButton" -> "Follow me"
        static string NameFromField(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            string n = name.TrimStart('_');
            if (n.EndsWith("Button", StringComparison.Ordinal)) n = n.Substring(0, n.Length - 6);
            else if (n.StartsWith("button", StringComparison.OrdinalIgnoreCase)) n = n.Substring(6);
            if (n.Length == 0)
                return null;
            var sb = new StringBuilder();
            for (int i = 0; i < n.Length; i++)
            {
                char ch = n[i];
                if (i > 0 && char.IsUpper(ch) && !char.IsUpper(n[i - 1]))
                    sb.Append(' ');
                sb.Append(i == 0 ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        static string Describe(Type t)
        {
            return t.FullName + " (" + (t.BaseType != null ? t.BaseType.Name : "?") + ", " + t.Assembly.GetName().Name + ")";
        }

        static string FieldList(Type t)
        {
            var sb = new StringBuilder();
            for (; t != null && t != typeof(DaggerfallPopupWindow); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    sb.Append(sb.Length > 0 ? ", " : "").Append(f.FieldType.Name).Append(' ').Append(f.Name);
            return sb.ToString();
        }

        static string Shorten(string s)
        {
            return s.Length > 80 ? s.Substring(0, 80) + "..." : s;
        }
    }
}
