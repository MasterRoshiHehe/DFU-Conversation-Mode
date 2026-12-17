// Conversation Mode - typed text entry helper (v0.53.0, branch unattended-dev, untested, not used by any feature yet)
// Groundwork for the planned player-name feature (player-name-design.md decision 13.3 and owner review 15.2):
// a lie row "(Lie) My name is..." lets the player TYPE the name to give. This reuses the vanilla
// DaggerfallInputMessageBox (the same box the custom bribe amount uses), with a plain text box instead of a numeric one.
// Rules for a typed name (design 14, proposals): at most [Sum:TypedNameMax] characters (20), letters, spaces,
// apostrophes and hyphens only, not empty, not the NPC's own name.

using System;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public static class TextEntry
    {
        public static int MaxNameLength(SocialContext c)
        {
            return Mathf.Clamp(Mathf.RoundToInt(Web.Sum("TypedNameMax", c, 0f, Web.NoBuiltIn)), 1, 40);
        }

        // The typed name cleaned up, or null when it can't be used. Collapses spaces, capitalises each word.
        public static string CleanName(string input, string npcName, int max)
        {
            if (string.IsNullOrEmpty(input)) return null;
            var sb = new StringBuilder();
            bool space = true;
            foreach (char ch in input.Trim())
            {
                if (char.IsLetter(ch) || ch == '\'' || ch == '-')
                {
                    sb.Append(space ? char.ToUpperInvariant(ch) : ch);
                    space = false;
                }
                else if (ch == ' ')
                {
                    if (!space) sb.Append(' ');
                    space = true;
                }
                else return null;   // digits, punctuation, % tokens: refused
            }
            string name = sb.ToString().Trim();
            if (name.Length == 0 || name.Length > max) return null;
            bool hasLetter = false;
            foreach (char ch in name) if (char.IsLetter(ch)) { hasLetter = true; break; }
            if (!hasLetter) return null;
            if (!string.IsNullOrEmpty(npcName))
            {
                if (string.Equals(name, npcName.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
                foreach (string part in npcName.Split(' '))
                    if (part.Length > 2 && string.Equals(name, part, StringComparison.OrdinalIgnoreCase)) return null;
            }
            return name;
        }

        // Opens the vanilla text box over the conversation. ok gets the cleaned name; a name that breaks the rules
        // calls retry (with a notice). Escape closes the box with no call, like the gold box.
        public static void AskName(SocialContext c, string label, Action<string> ok, Action retry)
        {
            int max = MaxNameLength(c);
            string npcName = null;
            try { npcName = TalkManager.Instance != null ? TalkManager.Instance.NameNPC : null; } catch { }
            try
            {
                DaggerfallInputMessageBox box = new DaggerfallInputMessageBox(DaggerfallUI.UIManager, DaggerfallUI.UIManager.TopWindow as DaggerfallBaseWindow);
                box.SetTextBoxLabel(string.IsNullOrEmpty(label) ? "Name: " : label);
                box.TextBox.Numeric = false;
                box.TextBox.MaxCharacters = max;
                box.OnGotUserInput += (sender, input) =>
                {
                    string name = CleanName(input, npcName, max);
                    if (name == null)
                    {
                        ConversationLayout.Notice("That name won't do.");
                        if (retry != null) retry();
                        return;
                    }
                    if (ok != null) ok(name);
                };
                box.Show();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Text entry: name box failed: " + ex.Message);
                if (retry != null) retry();
            }
        }
    }
}
