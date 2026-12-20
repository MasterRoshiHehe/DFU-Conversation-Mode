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
        public List<string> KnownNames = new List<string>();   // pre-0.70 full names; v0.70.0 (user): reset, no longer read or written
        public List<string> NameForms = new List<string>();    // v0.70.0 mobile NPCs: "name\tForm\tShown" (statics: AboutTalk learned facts)
        public List<SocialNpcRecord> SocialNpcs = new List<SocialNpcRecord>();
        public List<LearnedFact> Learned = new List<LearnedFact>();   // v0.21.0 Expanded Talk
        public List<TownRecord> Towns = new List<TownRecord>();       // v0.53.0 town gossip store (TownTalk.cs)
        public List<EventRec> Events = new List<EventRec>();          // v0.69.0 notable-act event stream (Events.cs)
        public List<DayMark> Days = new List<DayMark>();
        public TagSave Tags;                                          // v0.72.0 invisible player tags (PlayerTags.cs)              // v0.67.19 today's marks + asked questions (GameMemory.cs)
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

        // v0.70.0 (system 2): mobile NPCs' given name forms by full name: Form + "\t" + Shown. Static NPCs keep theirs in
        // AboutTalk's learned facts ("Name", "NameForm"). Old KnownNames (full names) are reset with this update (user).
        static readonly Dictionary<string, string> known = new Dictionary<string, string>();
        static readonly List<string> knownOrder = new List<string>();
        const int MaxMobileNames = 1000;
        static readonly Dictionary<Type, List<FieldInfo>> labelFields = new Dictionary<Type, List<FieldInfo>>();

        // ---------------- Save data ----------------
        public Type SaveDataType { get { return typeof(ImmersiveSaveData); } }

        static void Clear() { known.Clear(); knownOrder.Clear(); }

        static void Put(string name, string form, string shown)
        {
            if (!known.ContainsKey(name)) knownOrder.Add(name);
            known[name] = form + "\t" + (shown ?? "");
        }

        public object NewSaveData()
        {
            Clear();
            Social.Import(null);
            AboutTalk.Import(null);
            TownTalk.Import(null);
            ConversationMode.Events.Import(null);
            PlayerTags.Import(null);
            GameMemory.ResetAll("save without Conversation Mode data");
            return new ImmersiveSaveData();
        }

        public object GetSaveData()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();   // v0.74.0 system 7: save cost timing (tester log only)
            ImmersiveSaveData d = new ImmersiveSaveData();
            int skip = Mathf.Max(0, knownOrder.Count - MaxMobileNames);
            for (int i = skip; i < knownOrder.Count; i++)
            {
                string e;
                if (known.TryGetValue(knownOrder[i], out e)) d.NameForms.Add(knownOrder[i] + "\t" + e);
            }
            d.SocialNpcs = Social.Export();
            d.Learned = AboutTalk.Export();
            d.Towns = TownTalk.Export();
            d.Events = ConversationMode.Events.Export();
            d.Days = GameMemory.Export();
            d.Tags = PlayerTags.Export();
            if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn) SaveTiming("save", d, sw);
            return d;
        }

        // v0.74.0 system 7: the real cost of the mod's save data. Our own export/import time, the record counts and the JSON
        // size (measured by serialising once more; the extra time is reported apart). Tester log only.
        static void SaveTiming(string what, ImmersiveSaveData d, System.Diagnostics.Stopwatch sw)
        {
            try
            {
                double ours = sw.Elapsed.TotalMilliseconds;
                int bonded, mem; LongMemory.Stats(out bonded, out mem);
                long bytes = -1; double ser = 0;
                var s2 = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    FullSerializer.fsData data;
                    new FullSerializer.fsSerializer().TrySerialize(typeof(ImmersiveSaveData), d, out data);
                    bytes = FullSerializer.fsJsonPrinter.CompressedJson(data).Length;
                }
                catch { }
                ser = s2.Elapsed.TotalMilliseconds;
                Debug.Log(string.Format("[ConversationMode] Save data {0}: {1:0.0} ms (ours), {2} NPC records ({3} bonded, {4} key memories), {5} events, {6} learned, ~{7} KB JSON (serialise {8:0.0} ms).",
                    what, ours, d.SocialNpcs != null ? d.SocialNpcs.Count : 0, bonded, mem, d.Events != null ? d.Events.Count : 0, d.Learned != null ? d.Learned.Count : 0, bytes >= 0 ? (bytes / 1024).ToString() : "?", ser));
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Save timing failed: " + e.Message); }
        }

        public void RestoreSaveData(object saveData)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();   // v0.74.0 load cost timing (tester log only)
            Clear();
            ImmersiveSaveData d = saveData as ImmersiveSaveData;
            if (d != null && d.NameForms != null)
                foreach (string row in d.NameForms)
                {
                    if (string.IsNullOrEmpty(row)) continue;
                    string[] p = row.Split('\t');
                    if (p.Length >= 3 && p[0].Length > 0) Put(p[0], p[1], p[2]);
                }
            if (d != null && d.KnownNames != null && d.KnownNames.Count > 0)
                Debug.Log("[ConversationMode] Immersive mode: " + d.KnownNames.Count + " old known name(s) reset (v0.70.0 name forms).");
            Social.Import(d != null ? d.SocialNpcs : null);
            AboutTalk.Import(d != null ? d.Learned : null);
            TownTalk.Import(d != null ? d.Towns : null);
            ConversationMode.Events.Import(d != null ? d.Events : null);
            PlayerTags.Import(d != null ? d.Tags : null);
            GameMemory.Import(d != null ? d.Days : null);
            Debug.Log("[ConversationMode] Immersive mode: " + known.Count + " known NPC name(s) restored.");
            if (d != null && ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn) SaveTiming("load", d, sw);
        }

        // v0.67.19: a new character starts with no memory at all (DFU does not reload mod data on a new game).
        public static void OnNewGame()
        {
            Clear();
            Social.Import(null);
            AboutTalk.Import(null);
            TownTalk.Import(null);
            ConversationMode.Events.Import(null);
            PlayerTags.Import(null);
            GameMemory.ResetAll("new game");
        }

        // ---------------- Queries ----------------
        static string CurrentName()
        {
            try { return TalkManager.Instance != null ? TalkManager.Instance.NameNPC : null; }
            catch { return null; }
        }

        static bool CurrentIsStatic(TalkManager tm)
        {
            try { return tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null; } catch { return false; }
        }

        // v0.70.0: what the current NPC has told the player of its name (null = nothing yet) and the form given.
        public static string Given(out string form)
        {
            form = null;
            TalkManager tm = TalkManager.Instance;
            string n = CurrentName();
            if (string.IsNullOrEmpty(n)) return null;
            if (CurrentIsStatic(tm))
            {
                Dictionary<string, string> f = AboutTalk.FactsByKey(Social.RecordKey(tm), false);
                string shown;
                if (f == null || !f.TryGetValue("NameForm", out form)) { form = null; return null; }
                f.TryGetValue("Name", out shown);
                return string.IsNullOrEmpty(shown) ? null : shown;
            }
            string e;
            if (!known.TryGetValue(n, out e)) return null;
            string[] p = e.Split('\t');
            form = p[0];
            return p.Length > 1 && p[1].Length > 0 ? p[1] : null;
        }

        // v0.70.0: the NPC gave a form of its name. A later answer never takes knowledge away (Full beats First).
        public static void SetGiven(string form, string shown)
        {
            TalkManager tm = TalkManager.Instance;
            string n = CurrentName();
            if (string.IsNullOrEmpty(n) || string.IsNullOrEmpty(form)) return;
            string oldForm;
            string old = Given(out oldForm);
            if (old != null && NameReveal.Rank(oldForm) >= NameReveal.Rank(form)) return;
            if (form == "Refuse" && oldForm != null) return;
            if (CurrentIsStatic(tm))
            {
                Dictionary<string, string> f = AboutTalk.FactsByKey(Social.RecordKey(tm), true);
                if (f == null) return;
                f["NameForm"] = form;
                if (string.IsNullOrEmpty(shown)) f.Remove("Name"); else f["Name"] = shown;
                AboutTalk.factsVersion++;
            }
            else Put(n, form, shown);
            if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn) Debug.Log("[ConversationMode] Name: " + form + (string.IsNullOrEmpty(shown) ? " (nothing given)" : " -> '" + shown + "'") + ".");
        }

        // True while the current NPC's name must stay hidden (nothing given yet).
        public static bool HideCurrent()
        {
            if (!Enabled)
                return false;
            string form;
            return !string.IsNullOrEmpty(CurrentName()) && Given(out form) == null;
        }

        public static bool IsKnown(string name)
        {
            if (!Enabled) return true;
            string form;
            return name != null && name == CurrentName() && Given(out form) != null;
        }

        // An answer the NPC gave (vanilla or another mod's): if it contains the NPC's full name, the player now knows it.
        public static void OnAnswer(string answer)
        {
            if (!Enabled || string.IsNullOrEmpty(answer))
                return;
            string n = CurrentName();
            if (string.IsNullOrEmpty(n) || answer.IndexOf(n, StringComparison.OrdinalIgnoreCase) < 0)
                return;
            // v0.77.20 (CM Auto Test runs 3+4): a one-word name said in an answer is the First form, not "Full" (the NPC's own
            // "Call me Sheghtsa." was turned into Full here right after the name answer stored First).
            string given = NameReveal.Effective("Full", n, "");
            string form;
            Given(out form);
            if (form != null && NameReveal.Rank(form) >= NameReveal.Rank(given)) return;
            SetGiven(given, given == "First" ? n.Trim() : n);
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
            string shown = n;
            if (Enabled) { string form; shown = Given(out form) ?? UnknownName; }   // v0.70.0: exactly the form given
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
            if (string.IsNullOrEmpty(line) || !Enabled)
                return line;
            string n = CurrentName();
            if (string.IsNullOrEmpty(n) || line.IndexOf(n, StringComparison.Ordinal) < 0)
                return line;
            string gf;
            string given = Given(out gf);
            if (gf == "Full") return line;
            if (!string.IsNullOrEmpty(given)) return line.Replace(n, given);   // v0.70.0: the form the NPC gave
            string generic = null;
            try { generic = TalkPatches.Expand(tm, 7221 + DaggerfallTalkWindow.TalkToneToIndex(tone)); } catch { }
            if (string.IsNullOrEmpty(generic) || generic.IndexOf(n, StringComparison.Ordinal) >= 0)
                generic = "friend";
            return line.Replace(n, generic);
        }
    }
}
