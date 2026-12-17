// Conversation Mode - Immersive mode (v0.15.0)
// Hides an NPC's name until the NPC has told it to the player in an answer (for example Advanced Dialogue's
// "Who are you?"). Learned names are kept per save game (IHasModSaveData), so a re-encountered NPC is known.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    [FullSerializer.fsObject("v1")]
    public class ImmersiveSaveData
    {
        public List<string> KnownNames = new List<string>();
        public List<SocialNpcRecord> SocialNpcs = new List<SocialNpcRecord>();
        public List<LearnedFact> Learned = new List<LearnedFact>();   // v0.21.0 Expanded Talk
        public List<TownRecord> Towns = new List<TownRecord>();       // v0.53.0 town gossip store (TownTalk.cs)
    }

    [FullSerializer.fsObject("v1")]
    public class LearnedFact
    {
        public string Key, Field, Value;
    }

    public class ImmersiveNames : IHasModSaveData
    {
        public static bool HideNames = true;   // Immersive > HideNames, under the master switch Immersive > ImmersiveMode
        public static bool Enabled { get { return Social.Enabled && HideNames; } }
        public const string UnknownName = "";   // v0.21.0 (user): a hidden name shows nothing, not "Stranger"

        static readonly HashSet<string> known = new HashSet<string>();
        static readonly Dictionary<Type, List<FieldInfo>> labelFields = new Dictionary<Type, List<FieldInfo>>();

        // ---------------- Save data ----------------
        public Type SaveDataType { get { return typeof(ImmersiveSaveData); } }

        public object NewSaveData()
        {
            known.Clear();
            Social.Import(null);
            AboutTalk.Import(null);
            TownTalk.Import(null);
            return new ImmersiveSaveData();
        }

        public object GetSaveData()
        {
            ImmersiveSaveData d = new ImmersiveSaveData();
            d.KnownNames.AddRange(known);
            d.SocialNpcs = Social.Export();
            d.Learned = AboutTalk.Export();
            d.Towns = TownTalk.Export();
            return d;
        }

        public void RestoreSaveData(object saveData)
        {
            known.Clear();
            ImmersiveSaveData d = saveData as ImmersiveSaveData;
            if (d != null && d.KnownNames != null)
                foreach (string n in d.KnownNames)
                    if (!string.IsNullOrEmpty(n))
                        known.Add(n);
            Social.Import(d != null ? d.SocialNpcs : null);
            AboutTalk.Import(d != null ? d.Learned : null);
            TownTalk.Import(d != null ? d.Towns : null);
            Debug.Log("[ConversationMode] Immersive mode: " + known.Count + " known NPC name(s) restored.");
        }

        // ---------------- Queries ----------------
        static string CurrentName()
        {
            try { return TalkManager.Instance != null ? TalkManager.Instance.NameNPC : null; }
            catch { return null; }
        }

        // True while the current NPC's name must stay hidden.
        public static bool HideCurrent()
        {
            if (!Enabled)
                return false;
            string n = CurrentName();
            return !string.IsNullOrEmpty(n) && !known.Contains(n);
        }

        // v0.21.0: Expanded Talk's "Who are you?" tells the name directly (its lines use the first name only).
        public static void Learn(string name)
        {
            if (!Enabled || string.IsNullOrEmpty(name) || known.Contains(name)) return;
            known.Add(name);
            Debug.Log("[ConversationMode] Immersive mode: learned the name " + name + " (asked).");
        }

        public static bool IsKnown(string name) { return !Enabled || (name != null && known.Contains(name)); }

        // An answer the NPC gave: if it contains the NPC's full name, the player now knows it.
        public static void OnAnswer(string answer)
        {
            if (!Enabled || string.IsNullOrEmpty(answer))
                return;
            string n = CurrentName();
            if (string.IsNullOrEmpty(n) || known.Contains(n))
                return;
            if (answer.IndexOf(n, StringComparison.OrdinalIgnoreCase) < 0)
                return;
            known.Add(n);
            Debug.Log("[ConversationMode] Immersive mode: learned the name " + n + ".");
        }

        // ---------------- Window ----------------
        // Every labelNameNPC field of the window (Advanced Dialogue redeclares vanilla's, so there can be two).
        public static void ApplyToWindow(DaggerfallTalkWindow window)
        {
            if (window == null)
                return;
            string n = CurrentName();
            if (string.IsNullOrEmpty(n))
                return;
            string shown = HideCurrent() ? UnknownName : n;
            Type wt = window.GetType();
            List<FieldInfo> fields;
            if (!labelFields.TryGetValue(wt, out fields))
            {
                fields = new List<FieldInfo>();
                const BindingFlags Decl = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                for (Type t = wt; t != null && t != typeof(object); t = t.BaseType)
                {
                    FieldInfo f = t.GetField("labelNameNPC", Decl);
                    if (f != null && typeof(TextLabel).IsAssignableFrom(f.FieldType))
                        fields.Add(f);
                }
                labelFields[wt] = fields;
            }
            foreach (FieldInfo f in fields)
            {
                TextLabel l = f.GetValue(window) as TextLabel;
                if (l != null && l.Text != shown)
                    l.Text = shown;
            }
        }

        // The player's opening line ("Excuse me, %n...") uses the NPC's name when the NPC likes the player.
        public static string ScrubPlayerLine(TalkManager tm, DaggerfallTalkWindow.TalkTone tone, string line)
        {
            if (string.IsNullOrEmpty(line) || !HideCurrent())
                return line;
            string n = CurrentName();
            if (line.IndexOf(n, StringComparison.Ordinal) < 0)
                return line;
            string generic = null;
            try { generic = TalkPatches.Expand(tm, 7221 + DaggerfallTalkWindow.TalkToneToIndex(tone)); } catch { }
            if (string.IsNullOrEmpty(generic) || generic.IndexOf(n, StringComparison.Ordinal) >= 0)
                generic = "friend";
            return line.Replace(n, generic);
        }
    }
}
