// Conversation Mode v0.99.41 (user 2026-12-23): other mods' NPC menus, routed through the conversation.
//
// Any window another mod opens when the player clicks an NPC (a list of choices, a box with buttons, a panel of
// buttons, a full window of its own) is caught without knowing that mod:
//   WHO   - the mod is found from the window itself: its class, else the code that pushed it (a Harmony prefix on
//           UserInterfaceManager.PushWindow notes the direct caller), else the handlers hooked to it. Windows the
//           game itself or a quest opened are never taken here.
//   WHEN  - it was pushed by that mod's own code at an activate click on an NPC (not in Steal or Info mode), alone,
//           over the talk window, or over the NPC's service popup. A box with buttons counts only with two or more
//           buttons and only in the click's own frame. On a quest NPC the conversation is never started for it
//           (the menu stays as the mod made it) unless the game opened the talk window itself at that click.
//   WHAT  - the conversation opens on that NPC; the mod's window is kept hidden under it. The main menu gets one
//           entry per mod, named after the mod ([List:MenuCategories] "Mods"); it opens the mod's own choices, word
//           for word. A full window (no simple choices) is shown over the conversation by that entry.
//   RUN   - a picked row runs the mod's own handler with its window silently on top of the stack, so the mod's
//           logic (and its own CloseWindow) works unchanged. What it opens next is answered in the conversation:
//           a list or a box with buttons becomes the next rows, a text box is said and closed the way a click would
//           close it (so the mod's "next" handlers run), a full window shows over the conversation.
//   AGAIN - most menus close themselves after one pick. When the tab is opened again the mod is asked for a fresh
//           menu by repeating its own activation (IPlayerActivable / RegisterCustomActivation), so toggling rows
//           ("Follow me" / "Wait here") stay right. Where that is not possible the last menu is used again.
// A row that only opens the talk window is recognised when used (and by name) and hidden: the player is already
// talking. Nothing is saved; nothing here touches another mod's files or patches its code.
// v0.99.53: a person without an NPC part gets one for the conversation (ModStandIn.cs); clicks count from the moment the
// button goes down, and a menu that opens a moment later still belongs to its click.
// Player.log: every decision is written once per window type ("Mod menu: ...").

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Questing;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    // One mod's menu for the NPC of this conversation.
    public class ModTab
    {
        public string Title;                    // the mod's title = the name of its entry in the main menu
        public Assembly Asm;
        public MonoBehaviour Npc;
        public DaggerfallPopupWindow Root;      // the window the mod opened at the click
        public bool Full;                       // not a simple menu: one row that shows the window itself
        public bool Talked;                     // a conversation began with it
        public bool Dirty;                      // a row ran since the rows were read
        public bool NpcAtPick;                  // the NPC object was there when the last row ran
        public bool Stale;                      // the mod could not be asked for a fresh menu (logged once)
        public bool ViaActivate, HasHit;        // came from the game's own activation of the clicked object
        public RaycastHit Hit;
        public string Prompt;                   // box text the NPC says when the entry is opened
        public bool PromptSaid;
        public readonly List<ServiceEntry> Items = new List<ServiceEntry>();
        public DaggerfallPopupWindow Sub;       // a follow-up window waiting for the player's pick
        public readonly List<ServiceEntry> SubItems = new List<ServiceEntry>();
        public readonly List<DaggerfallPopupWindow> Chain = new List<DaggerfallPopupWindow>();   // text pages still open under Sub
    }

    public static class ModMenus
    {
        public static bool Enabled = true;      // General > ModMenus
        public static bool Patched;             // the Harmony prefixes are in place
        internal static bool Running;           // a row of another mod runs under the conversation right now
        internal static bool TalkAsked;         // ... and it asked for the talk window (the player is in it already)

        internal const float ClickReach = 8f;   // a little past the game's NPC activation distance (6.4)

        // ---- the activate click of this frame ----
        internal static int clickFrame = -1;
        internal static float clickAt = -100f;
        internal static bool clickHasHit;
        internal static RaycastHit clickHit;
        internal static MonoBehaviour clickNpc;

        internal static void NoteClick()
        {
            try
            {
                if (clickFrame == Time.frameCount) return;
                InputManager im = InputManager.Instance;
                // the game acts when the button comes up; a mod may act when it goes down
                if (im == null || !(im.ActionComplete(InputManager.Actions.ActivateCenterObject) || im.ActionStarted(InputManager.Actions.ActivateCenterObject))) return;
                GameManager gm = GameManager.Instance;
                Camera cam = gm != null ? gm.MainCamera : null;
                if (cam == null) return;
                clickFrame = Time.frameCount;
                clickAt = Time.realtimeSinceStartup;
                clickNpc = null;
                clickHasHit = false;
                Ray ray = ViewRay(gm, cam);
                RaycastHit hit;
                if (!Physics.Raycast(ray, out hit, ClickReach, ~(1 << LayerMask.NameToLayer("Player")))) return;
                clickHit = hit;
                clickHasHit = true;
                clickNpc = NpcOf(hit.transform);
            }
            catch { }
        }

        internal static Ray ViewRay(GameManager gm, Camera cam)
        {
            return gm.PlayerMouseLook != null && gm.PlayerMouseLook.cursorActive
                ? cam.ScreenPointToRay(Input.mousePosition) : new Ray(cam.transform.position, cam.transform.forward);
        }

        internal static MonoBehaviour NpcOf(Transform t)
        {
            if (t == null) return null;
            StaticNPC s = t.GetComponentInParent<StaticNPC>();
            if (s != null && !ModStandIn.Is(s)) return s;   // our own part on a mod's person is no NPC part of the game
            return t.GetComponentInParent<MobilePersonNPC>();
        }

        // ---- who pushed a window (Harmony prefix on UserInterfaceManager.PushWindow) ----
        internal class Push
        {
            public IUserInterfaceWindow Window;
            public Assembly Owner;              // the mod whose code pushed it; null = the game itself
            public string Title;
            public bool ViaUs, ViaQuest, ViaActivate, Clicked, HasHit;
            public bool Soon;                   // a few frames after the click (the mod waited a moment)
            public RaycastHit Hit;
            public MonoBehaviour Npc;
        }
        internal static readonly List<Push> pushes = new List<Push>(8);

        internal static Push PushOf(IUserInterfaceWindow w)
        {
            for (int i = pushes.Count - 1; i >= 0; i--)
                if (pushes[i].Window == w) return pushes[i];
            return null;
        }

        const string QuestNs = "DaggerfallWorkshop.Game.Questing";
        const string UiNs = "DaggerfallWorkshop.Game.UserInterface";   // also ...UserInterfaceWindows

        public static void PushWindow_Prefix(IUserInterfaceWindow window)
        {
            try
            {
                if (!Enabled || !(window is DaggerfallPopupWindow) || window is DaggerfallTalkWindow) return;
                NoteClick();   // before PushWindow clears the input
                var p = new Push { Window = window };
                Assembly us = typeof(ModMenus).Assembly, game = typeof(DaggerfallUI).Assembly;
                bool direct = false;
                var st = new System.Diagnostics.StackTrace(false);
                for (int i = 0; i < st.FrameCount; i++)
                {
                    MethodBase m = st.GetFrame(i).GetMethod();
                    Type dt = m != null ? m.DeclaringType : null;
                    if (dt == null)
                    {
                        // a method another mod patched with Harmony runs as a nameless copy: "DMD<...PlayerActivate::Update>"
                        if (m != null && m.Name.IndexOf("PlayerActivate", StringComparison.Ordinal) >= 0) p.ViaActivate = true;
                        continue;
                    }
                    if (dt == typeof(ModMenus)) continue;
                    Assembly a = dt.Assembly;
                    if (a == us) { p.ViaUs = true; direct = true; continue; }
                    if (a == game)
                    {
                        string ns = dt.Namespace ?? "";
                        if (dt == typeof(PlayerActivate)) p.ViaActivate = true;
                        if (ns.StartsWith(QuestNs, StringComparison.Ordinal)) p.ViaQuest = true;
                        // window and message-box helpers only pass the push on; the first other frame is the caller
                        if (!direct && dt != typeof(DaggerfallUI) && !ns.StartsWith(UiNs, StringComparison.Ordinal)) direct = true;
                        continue;
                    }
                    if (direct) continue;
                    string title = TitleOf(a);
                    if (title == null) continue;   // system / engine library frames
                    direct = true;
                    p.Owner = a;
                    p.Title = title;
                }
                if (clickFrame == Time.frameCount)
                {
                    p.Clicked = true;
                    p.HasHit = clickHasHit;
                    p.Hit = clickHit;
                    p.Npc = clickNpc;
                }
                else p.Soon = clickFrame >= 0 && Time.frameCount - clickFrame <= 5;
                pushes.Add(p);
                if (pushes.Count > 8) pushes.RemoveAt(0);
            }
            catch { }
        }

        // While a row of another mod runs under the open conversation, "talk to this NPC" is already true.
        public static bool Talk_Prefix()
        {
            if (!Running) return true;
            ConversationModeMain m = ConversationModeMain.Instance;
            if (m == null || m.ActiveTalkWindow == null) return true;
            TalkAsked = true;
            return false;
        }

        // The same, and the talk partner the mod hands over tells who a person without an NPC part really is.
        public static bool TalkMobile_Prefix(MobilePersonNPC __0)
        {
            bool go = Talk_Prefix();
            if (!go && __0 != null) ModStandIn.Learn(__0.NameNPC, (int)__0.Race, (int)__0.Gender, __0.PersonFaceRecordId);
            return go;
        }

        // ---- which mod an assembly belongs to ----
        internal static readonly Dictionary<Assembly, string> asmTitle = new Dictionary<Assembly, string>();
        static float mapAt = -100f;
        static readonly string[] EngineNames = { "UnityEngine", "Unity.", "System", "mscorlib", "Mono.", "netstandard", "0Harmony", "HarmonyLib",
            "MonoMod", "Daggerfall.Harmony", "Assembly-CSharp", "FullSerializer", "Newtonsoft", "nunit", "I18N", "ICSharpCode", "Microsoft", "DMD", "Anonymously" };

        static void BuildMap()
        {
            mapAt = Time.realtimeSinceStartup;
            try
            {
                if (ModManager.Instance == null) return;
                FieldInfo f = typeof(Mod).GetField("assemblies", BindingFlags.Instance | BindingFlags.NonPublic);
                if (f == null) return;
                foreach (Mod mod in ModManager.Instance.GetAllMods())
                {
                    if (mod == null) continue;
                    var l = f.GetValue(mod) as List<Assembly>;
                    if (l == null) continue;
                    // v0.99.43 (Atlas: a menu entry named "Daggerfall.Harmony"): a library a mod carries (0Harmony.dll and
                    // the loader in the Daggerfall.Harmony mod, MonoMod...) is not that mod's code. It is kept here as
                    // "no mod" (not left out: TitleOf would name it after the library), so its frames are passed over
                    // and the walk reaches the real caller.
                    foreach (Assembly a in l)
                        if (a != null) asmTitle[a] = IsLibrary(a) ? null : mod.Title;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Mod menu: reading the mod list failed: " + e.Message); }
        }

        // The clicked object is the menu mod's own (its component, or its hook into the click).
        internal static bool IsOwners(ModTab tab)
        {
            Transform t = tab.Hit.transform;
            if (t == null || tab.Asm == null) return false;
            foreach (MonoBehaviour mb in t.GetComponentsInParent<MonoBehaviour>())
                if (mb != null && mb.GetType().Assembly == tab.Asm) return true;
            return CanReactivate(tab);
        }

        internal static bool IsLibraryName(string n)
        {
            if (string.IsNullOrEmpty(n)) return true;
            foreach (string e in EngineNames)
            {
                // "System" and "Microsoft" only as a whole word, so a mod called "Systems of ..." stays a mod
                if (e == "System" || e == "Microsoft")
                {
                    if (n.Equals(e, StringComparison.OrdinalIgnoreCase) || n.StartsWith(e + ".", StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (n.StartsWith(e, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // By name only: the game compiles a mod's loose scripts into an in-memory (dynamic) library, which IS that mod.
        static bool IsLibrary(Assembly a)
        {
            try { return IsLibraryName(a.GetName().Name); }
            catch { return false; }
        }

        // The title of the mod an assembly belongs to; null = the game, a library or Conversation Mode itself.
        internal static string TitleOf(Assembly a)
        {
            if (a == null || a == typeof(ModMenus).Assembly || a == typeof(DaggerfallUI).Assembly) return null;
            string t;
            if (asmTitle.TryGetValue(a, out t)) return t;
            if (Time.realtimeSinceStartup - mapAt > 5f)
            {
                BuildMap();
                if (asmTitle.TryGetValue(a, out t)) return t;
            }
            // a library a mod loaded by itself: named after the library
            try
            {
                if (a.IsDynamic || a.GlobalAssemblyCache) return null;
                string n = a.GetName().Name;
                return IsLibraryName(n) ? null : n;
            }
            catch { return null; }
        }

        // The mod a window belongs to: its class, else who pushed it, else (without the push note) who listens to it.
        internal static string OwnerOf(DaggerfallPopupWindow p, Push push, out Assembly asm)
        {
            asm = p.GetType().Assembly;
            string t = TitleOf(asm);
            if (t != null) return t;
            if (push != null) { asm = push.Owner; return push.Title; }
            t = ListenerOf(p, out asm);
            if (t != null) return t;
            DaggerfallListPickerWindow picker = p as DaggerfallListPickerWindow;
            if (picker != null && picker.ListBox != null) return ListenerOf(picker.ListBox, out asm);
            return null;
        }

        static string ListenerOf(object o, out Assembly asm)
        {
            asm = null;
            try
            {
                for (Type t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!typeof(Delegate).IsAssignableFrom(f.FieldType)) continue;
                        Delegate d = f.GetValue(o) as Delegate;
                        if (d == null) continue;
                        foreach (Delegate h in d.GetInvocationList())
                        {
                            Type dt = h.Method != null ? h.Method.DeclaringType : null;
                            if (dt == null) continue;
                            string title = TitleOf(dt.Assembly);
                            if (title != null) { asm = dt.Assembly; return title; }
                        }
                    }
            }
            catch { }
            return null;
        }

        // ---- asking the mod for its menu again: the game's own activation of the clicked object ----
        // The mod's own hooks into the game's activation of the clicked object: IPlayerActivable components on it and
        // the action registered for it with PlayerActivate.RegisterCustomActivation. Only hooks of that mod.
        static bool FindActivation(ModTab tab, List<IPlayerActivable> comps, out Delegate custom)
        {
            custom = null;
            if (!tab.HasHit || tab.Asm == null) return false;
            Transform tr = tab.Hit.transform;
            if (tr == null) return false;
            foreach (MonoBehaviour mb in tr.GetComponents<MonoBehaviour>())
                if (mb is IPlayerActivable && mb.GetType().Assembly == tab.Asm) comps.Add((IPlayerActivable)mb);
            if (comps.Count > 0) return true;
            FieldInfo f = typeof(PlayerActivate).GetField("customModActivations", BindingFlags.Static | BindingFlags.NonPublic);
            IDictionary d = f != null ? f.GetValue(null) as IDictionary : null;
            if (d == null) return false;
            string name = tr.gameObject.name;
            int pos = name.IndexOf(']');
            if (pos > 0 && pos < name.Length - 1) name = name.Remove(pos + 1);
            if (!d.Contains(name)) return false;
            object entry = d[name];
            if (entry == null) return false;
            FieldInfo af = entry.GetType().GetField("Action", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Delegate act = af != null ? af.GetValue(entry) as Delegate : null;
            Type dt = act != null && act.Method != null ? act.Method.DeclaringType : null;
            if (dt == null || dt.Assembly != tab.Asm) return false;
            custom = act;
            return true;
        }

        internal static bool CanReactivate(ModTab tab)
        {
            try { Delegate d; return FindActivation(tab, new List<IPlayerActivable>(), out d); }
            catch { return false; }
        }

        internal static bool Reactivate(ModTab tab)
        {
            var comps = new List<IPlayerActivable>();
            Delegate custom;
            if (!FindActivation(tab, comps, out custom)) return false;
            foreach (IPlayerActivable pa in comps) pa.Activate(tab.Hit);
            if (custom != null) custom.DynamicInvoke(tab.Hit);
            return true;
        }

        // ---- session notes (same in every save: they describe other mods' code, not the game) ----
        internal static readonly HashSet<string> logged = new HashSet<string>();     // decisions written once
        internal static readonly HashSet<string> talkRows = new HashSet<string>();   // "<mod>|<row>" that only opens the talk window
        internal static readonly HashSet<string> denied = new HashSet<string>();     // mods whose menu replaces the talk window itself

        internal static void LogOnce(string key, string text)
        {
            if (logged.Count < 400 && logged.Add(key)) Debug.Log("[ConversationMode] Mod menu: " + text);
        }

        // Rows that open the talk window ("<mod>|<row>") are learned by seeing them do it, never guessed from their
        // name (v0.99.42: one mod's "Talk" row is a text box and its "Ask about places and people" row is the talk).
        // They are kept in CM-mod-menus.txt next to Player.log: the same for every save, never in a save.
        static bool talkRowsLoaded;
        static string TalkRowsPath()
        {
            return System.IO.Path.Combine(Application.persistentDataPath, "CM-mod-menus.txt");
        }

        internal static void LoadTalkRows()
        {
            if (talkRowsLoaded) return;
            talkRowsLoaded = true;
            try
            {
                string path = TalkRowsPath();
                if (!System.IO.File.Exists(path)) return;
                foreach (string line in System.IO.File.ReadAllLines(path))
                {
                    string l = line.Trim();
                    if (ModStandIn.ReadLine(l)) continue;
                    if (l.Length == 0 || l[0] == '#' || l.IndexOf('|') <= 0 || talkRows.Count >= 200) continue;
                    talkRows.Add(l);
                }
                if (talkRows.Count > 0) Debug.Log("[ConversationMode] Mod menu: " + talkRows.Count + " known talk row(s) read from CM-mod-menus.txt.");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Mod menu: reading CM-mod-menus.txt failed: " + e.Message); }
        }

        internal static void SaveTalkRows()
        {
            try
            {
                var lines = new List<string> { "# Conversation Mode: rows of other mods' NPC menus that open the conversation (<mod title>|<row>).", "# Learned in play. Delete a line (or this file) to make Conversation Mode learn it again." };
                lines.AddRange(talkRows);
                ModStandIn.WriteLines(lines);
                System.IO.File.WriteAllLines(TalkRowsPath(), lines.ToArray());
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Mod menu: writing CM-mod-menus.txt failed: " + e.Message); }
        }

        internal static bool IsTalkRow(string title, string label)
        {
            LoadTalkRows();
            return talkRows.Contains(title + "|" + label);
        }

        internal static bool LearnTalkRow(string title, string label)
        {
            LoadTalkRows();
            if (string.IsNullOrEmpty(label) || label.IndexOf('\n') >= 0 || talkRows.Count >= 200 || !talkRows.Add(title + "|" + label)) return false;
            SaveTalkRows();
            return true;
        }

        internal static void ForgetTalkRow(string title, string label)
        {
            if (talkRows.Remove(title + "|" + label)) SaveTalkRows();
        }

        // A box's text: what stands in quotes is spoken, the rest is narration (before the first quote and after the
        // last one; narration between two quotes counts as before). No quotes = speech null, everything in before.
        internal static void SplitQuoted(string text, out string speech, out string before, out string after)
        {
            speech = null;
            after = "";
            before = (text ?? "").Trim();
            var rx = new System.Text.RegularExpressions.Regex("[\"\u201C]([^\"\u201C\u201D]{2,})[\"\u201D]");
            System.Text.RegularExpressions.MatchCollection m = rx.Matches(before);
            if (m.Count == 0) return;
            string all = before;
            var sp = new StringBuilder();
            var nb = new StringBuilder();
            int at = 0;
            foreach (System.Text.RegularExpressions.Match x in m)
            {
                nb.Append(all.Substring(at, x.Index - at)).Append(' ');
                sp.Append(sp.Length > 0 ? " " : "").Append(x.Groups[1].Value.Trim());
                at = x.Index + x.Length;
            }
            speech = sp.ToString();
            before = System.Text.RegularExpressions.Regex.Replace(nb.ToString(), "\\s+", " ").Trim();
            after = System.Text.RegularExpressions.Regex.Replace(all.Substring(at), "\\s+", " ").Trim();
        }

        // "SpouseMenuWindow" -> "Spouse menu"
        internal static string WindowName(Type t)
        {
            string n = t.Name;
            foreach (string cut in new[] { "Daggerfall", "PopupWindow", "Window", "Popup", "Panel" })
                n = n.Replace(cut, "");
            n = n.Trim('_');
            if (n.Length == 0) return "Menu";
            var sb = new StringBuilder();
            for (int i = 0; i < n.Length; i++)
            {
                char ch = n[i];
                if (i > 0 && char.IsUpper(ch) && !char.IsUpper(n[i - 1])) sb.Append(' ');
                sb.Append(i == 0 ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
            }
            return sb.ToString().Replace('_', ' ');
        }

        // Self-check (SystemChecks style): the parts that need no game window.
        public static string TestRun()
        {
            var bad = new List<string>();
            try
            {
                if (IsTalkRow("CM self-check", "Talk")) bad.Add("a row is hidden by its name alone");
                string sp, nb, na;
                SplitQuoted("She is quiet. \"Then yes. Make me like you.\" Share your curse?", out sp, out nb, out na);
                if (sp != "Then yes. Make me like you." || nb != "She is quiet." || na != "Share your curse?") bad.Add("quoted text split: '" + sp + "' / '" + nb + "' / '" + na + "'");
                SplitQuoted("You hand over the gold.", out sp, out nb, out na);
                if (sp != null || nb != "You hand over the gold." || na != "") bad.Add("plain text split: '" + sp + "' / '" + nb + "' / '" + na + "'");
                if (WindowName(typeof(DaggerfallListPickerWindow)) != "List picker") bad.Add("WindowName = " + WindowName(typeof(DaggerfallListPickerWindow)));
                if (TitleOf(typeof(ModMenus).Assembly) != null) bad.Add("Conversation Mode counted as another mod");
                if (!IsLibraryName("0Harmony") || !IsLibraryName("MonoMod.Utils") || !IsLibraryName("Daggerfall.Harmony") || IsLibraryName("MarriageMod")) bad.Add("library names are told apart wrongly");
                foreach (KeyValuePair<Assembly, string> kv in asmTitle)
                    if (kv.Value != null && IsLibrary(kv.Key)) bad.Add("library " + kv.Key.GetName().Name + " counted as the mod '" + kv.Value + "'");
                if (TitleOf(typeof(DaggerfallUI).Assembly) != null) bad.Add("the game counted as a mod");
                if (TitleOf(typeof(string).Assembly) != null) bad.Add("mscorlib counted as a mod");
                if (TitleOf(typeof(Vector3).Assembly) != null) bad.Add("UnityEngine counted as a mod");
                if (typeof(Mod).GetField("assemblies", BindingFlags.Instance | BindingFlags.NonPublic) == null) bad.Add("Mod.assemblies not found (mod names fall back to library names)");
                if (typeof(UserInterfaceManager).GetMethod("PushWindow", new[] { typeof(IUserInterfaceWindow) }) == null) bad.Add("PushWindow not found");
                if (typeof(PlayerActivate).GetField("customModActivations", BindingFlags.Static | BindingFlags.NonPublic) == null) bad.Add("customModActivations not found (no fresh menus for custom activations)");
                ModStandIn.Test(bad);
                float refuse = Web.Sum("ModMenuRefuse", null, 0f, Web.NoBuiltIn);
                if (refuse >= 1f) bad.Add("ModMenuRefuse refuses a plain NPC");
                List<string> order = Web.ListOnly("MenuCategories", null);
                if (order != null && order.Count > 0 && !order.Contains("Mods")) bad.Add("[List:MenuCategories] has no Mods row (entries are added at the end)");
            }
            catch (Exception e) { bad.Add("error " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }

    public partial class ConversationModeMain
    {
        bool modMenusOn = true;                                  // General > ModMenus
        readonly List<ModTab> modTabs = new List<ModTab>();
        readonly Dictionary<DaggerfallPopupWindow, bool[]> modHiddenWindows = new Dictionary<DaggerfallPopupWindow, bool[]>();
        readonly HashSet<IUserInterfaceWindow> modJudged = new HashSet<IUserInterfaceWindow>();   // looked at and left alone
        readonly List<DaggerfallPopupWindow> modClosing = new List<DaggerfallPopupWindow>();     // closed once they reach the top
        IUserInterfaceWindow modSeenTop, modLateSeen;
        int modSeenCount = -1;
        float modOpenUntil = -1f;                                // a conversation for a caught menu is being opened
        ModTab modPickTab;                                       // the mod whose row ran last
        float modPickAt = -100f;
        DaggerfallPopupWindow modShown;                          // a window of a mod showing over the conversation
        int modStandInFree;                                      // frames since nobody needs the NPC part we added
        float modNpcGoneAt = -1f;                                // the NPC was removed from the world by a picked choice
        ModTab modPending;                                       // a menu left as the mod shows it, until its own row opens the talk
        int modPendingFrame;
        readonly HashSet<string> modAutoFailed = new HashSet<string>();   // mods whose known talk row did not open the talk (this session)
        bool modPatchTried;
        float modWatchAt = -1f;   // when the tick first ran; the "watching" line is written once, a little later
        bool modWatchLogged, modOffLogged;
        internal static int ModMenuVersion;

        const float ModLateWindow = 1.5f;
        const int ModChainMax = 8;

        // ---------------- for the layout ----------------
        public static string ModMenuSig()
        {
            ConversationModeMain m = Instance;
            if (m == null || m.modTabs.Count == 0) return "";
            return ModMenuVersion + ":" + m.modTabs.Count;
        }

        public int ModTabCount { get { return modTabs.Count; } }

        // null = nothing to choose there right now
        public string ModTabTitle(int i)
        {
            if (i < 0 || i >= modTabs.Count) return null;
            ModTab t = modTabs[i];
            if (t.Sub != null) return t.Title;
            foreach (ServiceEntry e in t.Items)
                if (!ModRowHidden(t, e)) return t.Title;
            return null;
        }

        public void OpenModTabAt(int i)
        {
            if (i >= 0 && i < modTabs.Count) OpenModTab(modTabs[i]);
        }

        static bool ModRowHidden(ModTab t, ServiceEntry e)
        {
            // the row that opens the mod's own talk is offered until it has told the person's name
            if (ModStandIn.Is(t.Npc as StaticNPC) && !ModStandIn.Known) return false;
            return ModMenus.IsTalkRow(t.Title, e.Label);
        }

        // ---------------- Harmony ----------------
        void PatchModMenus()
        {
            if (modPatchTried) return;
            if (!HarmonyLoader.Applied) { HarmonyLoader.ApplyPatches(); return; }   // its own retry timer; no Harmony = class and handler names only
            if (!HarmonyLoader.Guard.Ready) return;
            modPatchTried = true;
            try
            {
                const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public;
                MethodInfo push = typeof(UserInterfaceManager).GetMethod("PushWindow", Inst, null, new[] { typeof(IUserInterfaceWindow) }, null);
                MethodInfo talkS = typeof(TalkManager).GetMethod("TalkToStaticNPC", Inst, null, new[] { typeof(StaticNPC), typeof(bool), typeof(bool) }, null);
                MethodInfo talkM = typeof(TalkManager).GetMethod("TalkToMobileNPC", Inst, null, new[] { typeof(MobilePersonNPC) }, null);
                MethodInfo pushPre = typeof(ModMenus).GetMethod("PushWindow_Prefix", Stat);
                MethodInfo talkPre = typeof(ModMenus).GetMethod("Talk_Prefix", Stat);
                MethodInfo talkMPre = typeof(ModMenus).GetMethod("TalkMobile_Prefix", Stat);
                if (push == null || talkS == null || talkM == null || pushPre == null || talkPre == null || talkMPre == null)
                {
                    Debug.LogWarning(LogTag + "Mod menu: a patch target was not found (push " + (push != null) + ", static talk " + (talkS != null) + ", mobile talk " + (talkM != null) + "); mods are told apart by their window class and handlers only.");
                    return;
                }
                HarmonyLoader.Guard.Apply(push, pushPre, true);
                HarmonyLoader.Guard.Apply(talkS, talkPre, true);
                HarmonyLoader.Guard.Apply(talkM, talkMPre, true);
                ModMenus.Patched = true;
                Debug.Log(LogTag + "Mod menu: Harmony prefixes applied (PushWindow, TalkToStaticNPC, TalkToMobileNPC).");
                MethodInfo dn = typeof(StaticNPC).GetMethod("GetDisplayName", Inst);
                MethodInfo pi = typeof(TalkManager).GetMethod("GetPortraitIndexFromStaticNPCBillboard", Inst);
                if (dn != null) HarmonyLoader.Guard.Apply(dn, typeof(ModStandIn).GetMethod("DisplayName_Prefix", Stat), true);
                if (pi != null) HarmonyLoader.Guard.Apply(pi, typeof(ModStandIn).GetMethod("Portrait_Prefix", Stat), true);
                if (dn == null || pi == null) Debug.LogWarning(LogTag + "Mod menu: the game's NPC name or face lookup was not found; people of other mods get a made-up name or no portrait.");
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: patching failed (" + e.Message + "); mods are told apart by their window class and handlers only."); }
        }

        // ---------------- tick (LateUpdate, before the services tick) ----------------
        void TickModMenus(IUserInterfaceManager ui)
        {
            ModMenus.Enabled = modMenusOn && mode == 0;
            if (modClosing.Count > 0) TickModClosing(ui, ui.TopWindow);
            if (!ModMenus.Enabled)
            {
                if (modTabs.Count > 0 || modHiddenWindows.Count > 0) DropModTabs(ui, "the setting was turned off");
                if (!modOffLogged)
                {
                    modOffLogged = true;
                    modWatchLogged = false;
                    Debug.Log(LogTag + "Mod menu: not watching (" + (!modMenusOn ? "setting General > ModMenus is off" : "the conversation style is not the in-world one") + ").");
                }
                return;
            }
            PatchModMenus();
            if (!modWatchLogged)
            {
                // one line per session, so a log always tells whether the catcher ran and how
                if (modWatchAt < 0f) modWatchAt = Time.realtimeSinceStartup;
                if (ModMenus.Patched || Time.realtimeSinceStartup - modWatchAt > 20f)
                {
                    modWatchLogged = true;
                    modOffLogged = false;
                    ModMenus.LoadTalkRows();
                    Debug.Log(LogTag + "Mod menu: watching for other mods' NPC menus. Harmony prefixes " + (ModMenus.Patched ? "on" : "off (mods are told apart by window class and handlers only)")
                        + ", main menu on the " + (ConversationLayout.CategoriesLeft ? "left" : "right (menus are not taken in this layout)")
                        + ", " + ModMenus.talkRows.Count + " remembered talk row(s).");
                }
            }
            ModMenus.NoteClick();
            IUserInterfaceWindow top = ui.TopWindow;
            TickModPending(ui, top);
            bool talkUp = activeWindow != null && ui.ContainsWindow(activeWindow);
            // the conversation is over: the part we put on the mod's person comes off (a few frames later, so
            // everything that runs as a talk ends still finds it)
            if (activeWindow != null || modTabs.Count > 0 || top is DaggerfallTalkWindow) modStandInFree = 0;
            else if (ModStandIn.Current != null && ++modStandInFree > 3) ModStandIn.Release();
            if (talkUp)
            {
                TickModLate(ui, top);
                return;
            }
            if (modTabs.Count > 0)
            {
                bool opening = top is DaggerfallTalkWindow || Time.realtimeSinceStartup < modOpenUntil || pendingOffer != null || FlowOwner != null
                    || (servicePopup != null && !serviceTalkOpened);
                if (!opening) DropModTabs(ui, "no conversation is open");
            }
            if (top == null) return;
            if (DaggerfallUI.Instance != null && top == DaggerfallUI.Instance.DaggerfallHUD)
            {
                modSeenTop = top;
                modSeenCount = 1;
                if (modJudged.Count > 0) modJudged.Clear();
                return;
            }
            if (top == modSeenTop && ui.WindowCount == modSeenCount) return;   // nothing new since the last look
            List<IUserInterfaceWindow> list = StackList();
            if (list == null || list.Count < 2) return;
            modSeenTop = top;
            modSeenCount = list.Count;
            if (!ConversationLayout.CategoriesLeft) return;   // the entries live in the left-hand menu
            if (pendingOffer != null || FlowOwner != null) { modSeenTop = null; return; }   // quest offers first; look again after

            // Bottom to top: a window counts only when everything under it is the HUD, the talk window, the NPC's
            // service popup or a menu already caught.
            bool hasTalk = false;
            IUserInterfaceWindow service = null;
            ModTab first = null;
            for (int i = 1; i < list.Count; i++)
            {
                IUserInterfaceWindow w = list[i];
                if (w is DaggerfallTalkWindow) { hasTalk = true; continue; }
                if (IsModParked(w)) continue;
                if (modJudged.Contains(w)) break;
                if (IsServicePopup(w))
                {
                    if (!absorbServices) break;   // services stay popups: nothing above one is taken
                    service = w;
                    continue;
                }
                ModTab tab = JudgeModWindow(w, hasTalk);
                if (tab == null) { modJudged.Add(w); break; }
                if (first == null) first = tab;
            }
            if (first == null) return;

            // Caught: the menus go under everything else of this click, hidden.
            var order = new List<IUserInterfaceWindow> { list[0] };
            for (int i = 1; i < list.Count; i++) if (IsModParked(list[i])) order.Add(list[i]);
            for (int i = 1; i < list.Count; i++) if (!IsModParked(list[i])) order.Add(list[i]);
            SetStack(order);
            modSeenTop = null;
            modOpenUntil = Time.realtimeSinceStartup + 0.6f;
            if (hasTalk || service != null) return;   // the talk window is there, or the services tick opens it now

            StaticNPC s = first.Npc as StaticNPC;
            try
            {
                ModStandIn.Opening = ModStandIn.Is(s);
                if (s != null) OpenTalk(s, "mod menu");
                else GameManager.Instance.TalkManager.TalkToMobileNPC((MobilePersonNPC)first.Npc);
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: opening the conversation failed: " + e.Message); }
            finally { ModStandIn.Opening = false; }
            IUserInterfaceWindow now = ui.TopWindow;
            if (now is DaggerfallTalkWindow) return;
            if (ModStandIn.Is(s))
            {
                // The game refuses to talk (the player is a beast right now, or hated here): its refusal is about the
                // town, not about the mod's companion, so the mod's own menu shows as the mod made it.
                DaggerfallMessageBox no = now as DaggerfallMessageBox;
                Assembly na;
                if (no != null && !IsModParked(now) && ModMenus.OwnerOf(no, ModMenus.PushOf(now), out na) == null)
                    try { no.CloseWindow(); } catch { }
                Debug.Log(LogTag + "Mod menu: the game did not open a conversation with '" + s.gameObject.name + "'; the menu of '" + first.Title + "' shows as it is.");
                DropModTabs(ui, "the game refused the conversation");
                return;
            }
            // No talk window. If the same mod answered with another window, its menu stands in for the talk itself:
            // it cannot be routed (opening the talk only brings its menu back). It is shown as it is from now on.
            DaggerfallPopupWindow np = now as DaggerfallPopupWindow;
            if (np != null && !IsModParked(now) && !(now is DaggerfallQuestOfferWindow) && !(now is DaggerfallQuestPopupWindow))
            {
                Assembly a;
                string title = ModMenus.OwnerOf(np, ModMenus.PushOf(now), out a);
                if (title != null && title == first.Title)
                {
                    ModMenus.denied.Add(title);
                    Debug.Log(LogTag + "Mod menu: '" + title + "' opens " + np.GetType().Name + " in place of the talk window; its menu is left as it is (not routed) for this session.");
                    try { np.CloseWindow(); } catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: closing the second " + np.GetType().Name + " failed: " + e.Message); }
                    modOpenUntil = -1f;
                    DropModTabs(ui, "the mod replaces the talk window");
                }
            }
        }

        bool IsModParked(IUserInterfaceWindow w)
        {
            foreach (ModTab t in modTabs)
            {
                if (t.Root == w || t.Sub == w) return true;
                foreach (DaggerfallPopupWindow c in t.Chain) if (c == w) return true;
            }
            return false;
        }

        // A new window on the stack: is it another mod's menu for the NPC the player just clicked?
        ModTab JudgeModWindow(IUserInterfaceWindow w, bool overTalk)
        {
            DaggerfallPopupWindow p = w as DaggerfallPopupWindow;
            if (p == null || w is DaggerfallQuestPopupWindow || w is DaggerfallQuestOfferWindow || w is DaggerfallInputMessageBox) return null;
            ModMenus.Push push = ModMenus.PushOf(w);
            if (push != null && (push.ViaUs || push.ViaQuest)) return null;
            Assembly asm;
            string title = ModMenus.OwnerOf(p, push, out asm);
            if (title == null || asm == null)
            {
                // the game's own window. A list or a box with buttons right at an activate click is worth one line:
                // if a mod is behind it, this is why it was not taken.
                if (!overTalk && Time.realtimeSinceStartup - ModMenus.clickAt <= 1f && (p is DaggerfallListPickerWindow || p is DaggerfallMessageBox) && !ExtendsVanillaWindow(p.GetType()))
                    ModMenus.LogOnce(p.GetType().FullName + "|unowned", "a " + Describe(p.GetType()) + " opened at an activate click"
                        + (ModMenus.clickNpc != null ? " on " + ModMenus.clickNpc.name : ModMenus.clickHasHit && ModMenus.clickHit.transform != null ? " on '" + ModMenus.clickHit.transform.name + "' (no NPC part)" : "")
                        + ", but no mod was found behind it (" + (push == null ? "no record of who pushed it" : "pushed by the game's own code") + "); left as it is.");
                return null;
            }
            string type = p.GetType().FullName;
            string key = title + "|" + type;
            if (push != null && push.Owner == null)
            {
                // the mod's class, but the game pushed it: a replacement of one of the game's own windows
                ModMenus.LogOnce(key + "|game", "'" + title + "' window " + type + " was opened by the game itself (a replaced game window); not a mod menu.");
                return null;
            }
            foreach (ModTab t in modTabs)
                if (t.Title == title)
                {
                    ModMenus.LogOnce(key + "|second", "'" + title + "' opened a second window (" + type + ") at the same click; only its first is routed.");
                    return null;
                }
            try
            {
                List<string> skip = Web.ListOnly("ModMenuSkip", null);
                if (skip != null)
                    foreach (string sk in skip)
                        if (string.Equals(sk.Trim(), title, StringComparison.OrdinalIgnoreCase) || string.Equals(sk.Trim(), p.GetType().Name, StringComparison.OrdinalIgnoreCase))
                        {
                            ModMenus.LogOnce(key + "|skip", "'" + title + "' (" + type + ") is listed in Web.txt [List:ModMenuSkip]; left as it is.");
                            return null;
                        }
            }
            catch { }
            PlayerActivate pa = GameManager.Instance != null ? GameManager.Instance.PlayerActivate : null;
            if (pa != null && (pa.CurrentMode == DaggerfallWorkshop.PlayerActivateModes.Steal || pa.CurrentMode == DaggerfallWorkshop.PlayerActivateModes.Info))
            {
                ModMenus.LogOnce(key + "|mode", "'" + title + "' opened " + type + " in " + pa.CurrentMode + " mode; left as it is (only Talk and Grab clicks are routed).");
                return null;
            }

            // The NPC and the click.
            MonoBehaviour npc = null;
            RaycastHit hit = new RaycastHit();
            bool hasHit = false;
            bool recent = Time.realtimeSinceStartup - ModMenus.clickAt <= 1f;
            bool clicked = (push != null && push.Clicked) || recent;
            if (push != null && push.Clicked) { npc = push.Npc; hit = push.Hit; hasHit = push.HasHit; }
            else if (recent) { npc = ModMenus.clickNpc; hit = ModMenus.clickHit; hasHit = ModMenus.clickHasHit; }
            StaticNPC held = null;
            try { held = PopupNpc(p); } catch { }
            if (npc == null && held != null) npc = held;
            if (overTalk && npc == null && TalkManager.Instance != null)
                npc = TalkManager.Instance.CurrentNPCType == TalkManager.NPCType.Static ? (MonoBehaviour)TalkManager.Instance.StaticNPC : TalkManager.Instance.MobileNPC;
            if (npc == null && (clicked || !ModMenus.Patched)) npc = NpcUnderActivation();
            clicked = clicked || (push != null && push.Soon);
            bool evidence = clicked || held != null || (push != null && push.ViaActivate) || (!ModMenus.Patched && npc != null);
            // a plain box with buttons is only a menu when it came with the click itself (not a notice a moment later)
            if (p is DaggerfallMessageBox && push != null && !push.Clicked && !push.Soon && !push.ViaActivate) evidence = false;
            // Where Conversation Mode cannot or must not start the conversation itself, the menu stays as the mod shows
            // it and is kept in mind: when one of its rows opens the talk window, it joins that conversation, and the
            // row is remembered so the next click goes straight in (KeepModPending).
            if (ModMenus.denied.Contains(title))
            {
                KeepModPending(p, title, asm, push, hit, hasHit, overTalk);
                return null;
            }
            // v0.99.53: somebody the game cannot talk to by itself. A person gets an NPC part for the conversation; a
            // MobilePersonNPC the mod made itself gets one too, so it is remembered like everyone else in a house.
            GameObject person = null;
            MobilePersonNPC mob = npc as MobilePersonNPC;
            string whyNot = null;
            if (evidence && !overTalk && (npc == null || ModStandIn.ModsOwn(mob)))
            {
                EnsureSetup(p);
                var look = new ModTab { Title = title, Asm = asm, Root = p, Hit = hit, HasHit = hasHit && hit.transform != null };
                bool rows = false;
                try { rows = p.IsSetup && ReadModRoot(look); } catch { }
                if (mob != null) person = mob.gameObject;
                else if (rows && !look.Full)
                {
                    bool own = look.HasHit && ModMenus.IsOwners(look);   // the clicked object is the mod's own: nobody else is meant
                    if (look.HasHit) person = ModStandIn.PersonOf(hit.transform);
                    if (person == null && !own) person = ModStandIn.PersonInView(look.HasHit ? hit.distance + 0.5f : ModMenus.ClickReach);
                    if (person == null && look.HasHit && ModStandIn.OffersTalk(look)) person = hit.transform.gameObject;
                    if (person != null)
                    {
                        // found in view: it may be an ordinary NPC of the game after all
                        npc = ModMenus.NpcOf(person.transform);
                        mob = npc as MobilePersonNPC;
                        if (npc != null && !ModStandIn.ModsOwn(mob)) person = null;
                    }
                    else whyNot = look.HasHit ? "'" + hit.transform.name + "' is no person" : "nobody was found where the player looks";
                }
                else if (rows) whyNot = "its window is no simple menu";
                if (person != null && !(p is DaggerfallMessageBox && look.Items.Count < 2))
                {
                    if (person.GetComponentInParent<QuestResourceBehaviour>() != null)
                    {
                        ModMenus.LogOnce(key + "|quest", "'" + title + "' opened " + type + " on a quest NPC (" + person.name + "); left as it is until one of its rows opens the conversation (quest NPCs are protected).");
                        KeepModPending(p, title, asm, push, hit, hasHit, overTalk);
                        return null;
                    }
                    MonoBehaviour made = ModStandIn.Create(person, look, mob);
                    if (made != null) npc = made;
                }
            }
            if (npc == null || !evidence)
            {
                ModMenus.LogOnce(key + "|npc", "'" + title + "' opened " + Describe(p.GetType()) + ", but " + (npc == null ? "there is nobody to talk to (" + (whyNot ?? "no click on a person") + ")" : "not from a click on the NPC")
                    + "; left as it is until one of its rows opens the conversation.");
                KeepModPending(p, title, asm, push, hit, hasHit, overTalk);
                return null;
            }
            // Quest NPCs are protected: Conversation Mode never starts a conversation on one for another mod's menu.
            // Where the game (or the mod) opened the talk window itself at this click, the menu only joins it.
            if (!overTalk && (npc.GetComponent<QuestResourceBehaviour>() != null || Retaliation.IsQuestNpcObject(npc as StaticNPC)))
            {
                ModMenus.LogOnce(key + "|quest", "'" + title + "' opened " + type + " on a quest NPC (" + npc.name + ") without the talk window; left as it is until one of its rows opens the conversation (quest NPCs are protected).");
                KeepModPending(p, title, asm, push, hit, hasHit, overTalk);
                return null;
            }

            EnsureSetup(p);
            if (!p.IsSetup)
            {
                ModMenus.LogOnce(key + "|setup", "'" + title + "' opened " + type + ", which could not be set up; left as it is.");
                return null;
            }
            var tab = new ModTab { Title = title, Asm = asm, Npc = npc, Root = p, Hit = hit, HasHit = hasHit && hit.transform != null };
            if (!ReadModRoot(tab) || (p is DaggerfallMessageBox && tab.Items.Count < 2))
            {
                ModMenus.LogOnce(key + "|empty", "'" + title + "' opened " + Describe(p.GetType()) + " on " + npc.name + " with no choice to make (" + tab.Items.Count + " button(s)); left as it is.");
                return null;
            }
            // can the mod be asked for a fresh menu later? (its own hook into the game's activation of this object)
            tab.ViaActivate = tab.HasHit && (push == null || push.ViaActivate || push.Clicked) && ModMenus.CanReactivate(tab);
            var sb = new StringBuilder();
            foreach (ServiceEntry e in tab.Items) sb.Append(sb.Length > 0 ? " | " : "").Append(e.Label);
            Debug.Log(LogTag + "Mod menu: '" + title + "' opened " + Describe(p.GetType()) + " on " + npc.name + ": "
                + (tab.Full ? "a full window, one row [" : tab.Items.Count + " choice(s) [") + sb + "]"
                + (tab.Prompt != null ? ", text \"" + Shorten(tab.Prompt) + "\"" : "")
                + ". Found by " + (ModMenus.TitleOf(p.GetType().Assembly) != null ? "its class" : push != null ? "the code that pushed it" : "its handlers")
                + (tab.ViaActivate ? ", can be asked for a fresh menu" : ", cannot be asked for a fresh menu") + (overTalk ? ", over the talk window" : "") + ". It goes into the conversation.");
            HideModWindow(p);
            modTabs.Add(tab);
            ModMenuVersion++;
            return tab;
        }

        // A menu Conversation Mode does not open a conversation for by itself. Its rows are read; a row already known
        // to open the conversation is used at once (the mod's own code opens it), otherwise the menu shows as the
        // mod made it and TickModPending watches for the conversation.
        void KeepModPending(DaggerfallPopupWindow p, string title, Assembly asm, ModMenus.Push push, RaycastHit hit, bool hasHit, bool overTalk)
        {
            modPending = null;
            if (overTalk || modTabs.Count > 0) return;
            EnsureSetup(p);
            if (!p.IsSetup) return;
            var tab = new ModTab { Title = title, Asm = asm, Root = p, Hit = hit, HasHit = hasHit && hit.transform != null };
            bool ok = false;
            try { ok = ReadModRoot(tab); } catch { }
            if (!ok || (p is DaggerfallMessageBox && tab.Items.Count < 2)) return;
            tab.ViaActivate = tab.HasHit && (push == null || push.ViaActivate || push.Clicked) && ModMenus.CanReactivate(tab);
            modPending = tab;
            modPendingFrame = Time.frameCount;
            var sb = new StringBuilder();
            foreach (ServiceEntry e in tab.Items) sb.Append(sb.Length > 0 ? " | " : "").Append(e.Label);
            ModMenus.LogOnce(title + "|" + p.GetType().FullName + "|rows", "'" + title + "' menu rows: [" + sb + "].");

            IUserInterfaceManager ui = DaggerfallUI.UIManager;
            if (tab.Full || ui.TopWindow != p || modAutoFailed.Contains(title)) return;
            if (tab.HasHit && hit.transform.GetComponentInParent<QuestResourceBehaviour>() != null) return;   // v0.99.53: on a quest NPC nothing is picked for the player
            ServiceEntry talkRow = null;
            foreach (ServiceEntry e in tab.Items)
                if (ModMenus.IsTalkRow(title, e.Label)) { talkRow = e; break; }
            if (talkRow == null || (talkRow.Run == null && talkRow.Button == null)) return;
            if (CMTest.Block("ModMenu", title + ": " + talkRow.Label)) return;
            HideModWindow(p);
            try
            {
                if (talkRow.Run != null) talkRow.Run();
                else talkRow.Button.TriggerMouseClick();
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: '" + title + "' row '" + talkRow.Label + "' failed: " + (e.InnerException ?? e).Message); }
            if (ui.TopWindow is DaggerfallTalkWindow)
            {
                Debug.Log(LogTag + "Mod menu: '" + title + "' row '" + talkRow.Label + "' (known to open the conversation) used at the click.");
                AdoptModPending(ui, false);
                return;
            }
            // it did not open the conversation this time: never used by itself again
            ShowModWindow(p);
            modAutoFailed.Add(title);
            ModMenus.ForgetTalkRow(title, talkRow.Label);
            Debug.Log(LogTag + "Mod menu: '" + title + "' row '" + talkRow.Label + "' did not open the conversation this time; it is forgotten and the menu is left as it is.");
            if (!ui.ContainsWindow(p)) modPending = null;
        }

        // A menu left as the mod shows it: the moment one of its rows opens the talk window, it joins the conversation.
        void TickModPending(IUserInterfaceManager ui, IUserInterfaceWindow top)
        {
            if (modPending == null) return;
            bool on = ui.ContainsWindow(modPending.Root);
            if (on) modPendingFrame = Time.frameCount;
            bool fresh = on || Time.frameCount - modPendingFrame <= 2;
            if (top is DaggerfallTalkWindow && fresh && modTabs.Count == 0 && activeWindow == null) AdoptModPending(ui, true);
            else if (!fresh || activeWindow != null) modPending = null;
        }

        void AdoptModPending(IUserInterfaceManager ui, bool learn)
        {
            ModTab tab = modPending;
            modPending = null;
            if (tab == null) return;
            TalkManager tm = TalkManager.Instance;
            if (tm != null) tab.Npc = tm.CurrentNPCType == TalkManager.NPCType.Static ? (MonoBehaviour)tm.StaticNPC : tm.MobileNPC;
            if (tab.Npc == null)
            {
                Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' opened the talk window, but the game names no talk partner; its menu is not added.");
                return;
            }
            string used = null;
            if (learn)
            {
                // the row the player used in the mod's own menu is the one that opened the conversation
                try
                {
                    DaggerfallListPickerWindow picker = tab.Root as DaggerfallListPickerWindow;
                    ListBox lb = picker != null ? picker.ListBox : null;
                    if (lb != null && lb.SelectedIndex >= 0 && lb.SelectedIndex < lb.Count)
                    {
                        string label = SentenceCase((lb.SelectedItem ?? "").Trim());
                        foreach (ServiceEntry e in tab.Items) if (e.Label == label) used = label;
                    }
                }
                catch { }
                if (used != null) ModMenus.LearnTalkRow(tab.Title, used);
            }
            if (ui.ContainsWindow(tab.Root)) HideModWindow(tab.Root);   // the mod left it open under the talk window
            modTabs.Add(tab);
            ModMenuVersion++;
            modSeenTop = null;
            modOpenUntil = Time.realtimeSinceStartup + 0.6f;
            Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' opened the conversation itself"
                + (used != null ? " with its row '" + used + "' (remembered in CM-mod-menus.txt: the next click on such an NPC goes straight into the conversation)" : "")
                + "; its other choices are in the main menu under '" + tab.Title + "'.");
        }

        // The rows of a mod's window. False = nothing to choose.
        bool ReadModRoot(ModTab tab)
        {
            DaggerfallPopupWindow p = tab.Root;
            tab.Items.Clear();
            tab.Full = false;
            tab.Prompt = null;
            string prompt;
            if (p is DaggerfallListPickerWindow || p is DaggerfallMessageBox)
            {
                List<ServiceEntry> e = ReadMenu(p, out prompt);
                if (e.Count == 0) return false;
                tab.Items.AddRange(e);
                tab.Prompt = prompt;
            }
            else
            {
                List<ServiceEntry> e = null;
                if (!ExtendsVanillaWindow(p.GetType()) && ModPanelIsMenu(p.NativePanel, 0))
                {
                    e = ReadMenu(p, out prompt);
                    if (e.Count == 0 || e.Count > 12) e = null;
                }
                if (e != null) tab.Items.AddRange(e);
                else
                {
                    tab.Full = true;
                    tab.Items.Add(new ServiceEntry { Label = ModMenus.WindowName(p.GetType()), Kind = "Window" });
                }
            }
            foreach (ServiceEntry x in tab.Items) x.FromMenu = true;
            ModMenuVersion++;
            return true;
        }

        // A panel of buttons only. A list, a text box or a scroller in it makes it a full window.
        static bool ModPanelIsMenu(Panel panel, int depth)
        {
            if (panel == null) return true;
            if (depth > 8) return false;
            foreach (BaseScreenComponent c in panel.Components)
            {
                if (c is ListBox || c is TextBox || c is VerticalScrollBar || c is HorizontalSlider) return false;
                string n = c.GetType().Name;
                if (n.IndexOf("Scroller", StringComparison.Ordinal) >= 0 || n.IndexOf("Paperdoll", StringComparison.Ordinal) >= 0) return false;
                Panel sub = c as Panel;
                if (sub != null && !(c is Button) && !ModPanelIsMenu(sub, depth + 1)) return false;
            }
            return true;
        }

        // ---------------- hiding ----------------
        void HideModWindow(DaggerfallPopupWindow w)
        {
            if (w == null || modHiddenWindows.ContainsKey(w)) return;
            modHiddenWindows[w] = new[] { w.NativePanel == null || w.NativePanel.Enabled, w.ParentPanel == null || w.ParentPanel.Enabled };
            if (w.NativePanel != null) w.NativePanel.Enabled = false;
            if (w.ParentPanel != null) w.ParentPanel.Enabled = false;
        }

        void ShowModWindow(DaggerfallPopupWindow w)
        {
            bool[] was;
            if (w == null || !modHiddenWindows.TryGetValue(w, out was)) return;
            modHiddenWindows.Remove(w);
            if (w.NativePanel != null) w.NativePanel.Enabled = was[0];
            if (w.ParentPanel != null) w.ParentPanel.Enabled = was[1];
        }

        static IEnumerable<DaggerfallPopupWindow> ModWindowsOf(ModTab t)
        {
            if (t.Sub != null) yield return t.Sub;
            for (int i = t.Chain.Count - 1; i >= 0; i--) yield return t.Chain[i];
            if (t.Root != null) yield return t.Root;
        }

        // The conversation is over (or never came): the mods' windows are closed the way Esc would close them once
        // they are on top; a menu that never got its conversation is shown as the mod made it.
        void DropModTabs(IUserInterfaceManager ui, string why)
        {
            List<IUserInterfaceWindow> list = StackList();
            int n = modTabs.Count;
            foreach (ModTab t in modTabs)
                foreach (DaggerfallPopupWindow w in ModWindowsOf(t))
                {
                    bool onStack = list != null && list.Contains(w);
                    if (!onStack || !t.Talked) { ShowModWindow(w); modJudged.Add(w); continue; }
                    if (!modClosing.Contains(w)) modClosing.Add(w);
                }
            bool talked = false;
            foreach (ModTab t in modTabs) if (t.Talked) talked = true;
            foreach (DaggerfallPopupWindow w in new List<DaggerfallPopupWindow>(modHiddenWindows.Keys))
            {
                if (modClosing.Contains(w)) continue;
                if (talked && list != null && list.Contains(w)) modClosing.Add(w);   // a text page left behind
                else { ShowModWindow(w); modJudged.Add(w); }
            }
            modTabs.Clear();
            modPickTab = null;
            modShown = null;
            modNpcGoneAt = -1f;
            modOpenUntil = -1f;
            ModMenuVersion++;
            Debug.Log(LogTag + "Mod menu: " + n + " menu(s) let go (" + why + ")" + (modClosing.Count > 0 ? "; " + modClosing.Count + " hidden window(s) close as they reach the top." : "."));
            TickModClosing(ui, ui.TopWindow);
        }

        void TickModClosing(IUserInterfaceManager ui, IUserInterfaceWindow top)
        {
            for (int guard = 0; guard < 8 && modClosing.Count > 0; guard++)
            {
                for (int i = modClosing.Count - 1; i >= 0; i--)
                    if (!ui.ContainsWindow(modClosing[i])) { ShowModWindow(modClosing[i]); modClosing.RemoveAt(i); }
                DaggerfallPopupWindow w = ui.TopWindow as DaggerfallPopupWindow;
                if (w == null || !modClosing.Contains(w)) return;
                modClosing.Remove(w);
                ShowModWindow(w);
                try { w.CloseWindow(); }
                catch (Exception e)
                {
                    Debug.LogWarning(LogTag + "Mod menu: closing " + w.GetType().Name + " failed (" + e.Message + "); taken off the stack.");
                    List<IUserInterfaceWindow> list = StackList();
                    if (list != null && list.Remove(w)) SetStack(list);
                }
            }
        }

        // ---------------- the entry in the main menu ----------------
        void OpenModTab(ModTab tab)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || activeWindow == null) return;
            if (tab.Sub != null) { ShowModSub(tab, null); return; }   // an unanswered follow-up comes first
            RefreshModTab(tab);
            if (tab.Full)
            {
                // a window of its own: the entry shows it over the conversation
                Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' entry picked.");
                if (!CMTest.Block("ModMenu", tab.Title + ": window")) ShowModFull(tab);
                return;
            }
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (ServiceEntry e in tab.Items)
            {
                if (ModRowHidden(tab, e)) continue;
                ServiceEntry entry = e;
                string l = entry.Label;
                rows.Add(new ConversationLayout.ResponseRow { Labels = new[] { l, l, l }, Act = () => PickModRow(tab, entry, l) });
            }
            if (rows.Count == 0)
            {
                Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' has nothing to choose any more; its entry goes.");
                ModMenuVersion++;
                return;
            }
            string head = tab.Title;
            Action show = () =>
            {
                ConversationLayout l2 = CurrentLayout();
                if (l2 == null || !modTabs.Contains(tab)) return;
                l2.SetResponseRows(rows, false, new[] { head, head, head }, () => l2.ClearResponseRows());
                l2.ServiceRows = true;
                l2.OnOtherChoice = null;
            };
            if (!string.IsNullOrEmpty(tab.Prompt) && !tab.PromptSaid)
            {
                tab.PromptSaid = true;
                List<string> lines;
                head = ModPromptLines(tab.Prompt, out lines) ?? head;
                SayLines(lines, show);
            }
            else show();
            Log("Mod menu: '{0}' opened with {1} row(s).", tab.Title, rows.Count);
        }

        // Fresh rows: from the window while it lives, else by asking the mod again, else the last ones.
        void RefreshModTab(ModTab tab)
        {
            IUserInterfaceManager ui = DaggerfallUI.UIManager;
            if (tab.Root != null && ui.ContainsWindow(tab.Root))
            {
                if (tab.Dirty && !tab.Full)
                {
                    DaggerfallPopupWindow root = tab.Root;
                    var keep = new List<ServiceEntry>(tab.Items);
                    string keepPrompt = tab.Prompt;
                    bool ok = false;
                    try { ok = ReadModRoot(tab); } catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: reading " + root.GetType().Name + " again failed: " + e.Message); }
                    if (!ok) { tab.Items.Clear(); tab.Items.AddRange(keep); tab.Prompt = keepPrompt; }
                    else if (tab.Prompt != keepPrompt) tab.PromptSaid = false;
                }
                tab.Dirty = false;
                return;
            }
            if (!tab.Dirty && tab.Items.Count > 0 && tab.Root != null && !tab.Full) return;
            if (tab.ViaActivate && tab.HasHit && ReactivateModTab(tab)) return;
            if (!tab.Stale)
            {
                tab.Stale = true;
                Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' closed its menu and cannot be asked for a new one ("
                    + (!tab.ViaActivate ? "it does not use the game's activation hooks" : "its activation opened no menu")
                    + "); the last menu is used again (rows that should change after a pick may be out of date).");
            }
        }

        bool ReactivateModTab(ModTab tab)
        {
            DaggerfallTalkWindow talk = activeWindow;
            List<IUserInterfaceWindow> list = StackList();
            if (talk == null || list == null || list.Count == 0 || list[list.Count - 1] != talk) return false;
            bool fired = false;
            ModMenus.Running = true;
            ModMenus.TalkAsked = false;
            try { fired = ModMenus.Reactivate(tab); }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: asking '" + tab.Title + "' for its menu again failed: " + (e.InnerException ?? e).Message); }
            finally { ModMenus.Running = false; }
            list = StackList();
            int ti = list != null ? list.IndexOf(talk) : -1;
            if (ti < 0) return fired;   // it closed the conversation: the tick lets the menus go
            DaggerfallPopupWindow found = null;
            bool changed = false;
            for (int i = list.Count - 1; i > ti; i--)
            {
                if (list[i] is DaggerfallTalkWindow) { list.RemoveAt(i); changed = true; continue; }
                if (found == null) found = list[i] as DaggerfallPopupWindow;
            }
            if (found == null)
            {
                if (changed) SetStack(list);
                return false;
            }
            Assembly a;
            if (ModMenus.OwnerOf(found, ModMenus.PushOf(found), out a) != tab.Title)
            {
                if (changed) SetStack(list);
                SettleModStack(tab, null, 0);   // something else came up: answered like a follow-up
                return false;
            }
            EnsureSetup(found);
            DaggerfallPopupWindow old = tab.Root;
            var keep = new List<ServiceEntry>(tab.Items);
            string keepPrompt = tab.Prompt;
            bool wasFull = tab.Full;
            tab.Root = found;
            bool ok = false;
            try { ok = ReadModRoot(tab); } catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: reading the new " + found.GetType().Name + " failed: " + e.Message); }
            if (!ok)
            {
                // this time it answered with a text box: said, and the last menu stays
                tab.Root = old; tab.Items.Clear(); tab.Items.AddRange(keep); tab.Prompt = keepPrompt; tab.Full = wasFull;
                if (changed) SetStack(list);
                SettleModStack(tab, null, 0);
                return false;
            }
            HideModWindow(found);
            if (old != null && old != found) ShowModWindow(old);   // closed long ago: only its panels are set back
            list.Remove(found);
            list.Insert(list.IndexOf(talk), found);
            SetStack(list);
            if (tab.Prompt != keepPrompt) tab.PromptSaid = false;
            tab.Dirty = false;
            tab.Stale = false;
            Log("Mod menu: '{0}' gave a fresh menu ({1}, {2} row(s)).", tab.Title, found.GetType().Name, tab.Items.Count);
            return true;
        }

        // ---------------- a row is picked ----------------
        void PickModRow(ModTab tab, ServiceEntry entry, string said)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || activeWindow == null || !modTabs.Contains(tab)) return;
            lay.ClearResponseRows();
            if (CMTest.Block("ModMenu", tab.Title + ": " + entry.Label)) return;
            Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' row '" + entry.Label + "' picked.");
            if (entry.Kind == "Window") { ShowModFull(tab); return; }   // a menu that became a window after a refresh
            if (entry.Kind == "OwnAmount") { ShowModSubWindow(tab); return; }
            lay.AddPlayerLine(said ?? entry.Label);
            // Web.txt [Sum:ModMenuRefuse]: 1 = this NPC will not hear it right now (no rows by default)
            SocialContext c = Social.Current;
            try
            {
                if (c != null && !entry.FollowUp && Web.Sum("ModMenuRefuse", c, 0f, Web.NoBuiltIn, null, CurTone()) >= 1f)
                {
                    Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' row '" + entry.Label + "' refused by the NPC (Web.txt [Sum:ModMenuRefuse]).");
                    string mood = SvcMood();
                    string fb;
                    if (!SvcRefuseBuiltIn.TryGetValue(mood, out fb)) fb = "No.";
                    string line = SvcReply(null, "Service:Refuse:" + mood, fb);
                    SayLines(SplitSpeech(SvcFill(line, lay.ToneIndex(), -1, entry)), null);
                    return;
                }
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: refusal check failed: " + e.Message); }
            RunModRow(tab, entry);
        }

        // The mod's own handler runs with its window silently on top of the stack (no push, no pop, no window-change
        // event), so its CloseWindow() closes itself and not the conversation.
        void RunModRow(ModTab tab, ServiceEntry entry)
        {
            DaggerfallTalkWindow talk = activeWindow;
            bool follow = entry.FollowUp;
            DaggerfallPopupWindow w = follow ? tab.Sub : tab.Root;
            List<IUserInterfaceWindow> list = StackList();
            if (talk == null || w == null || list == null || list.Count == 0 || list[list.Count - 1] != talk || (entry.Run == null && entry.Button == null))
            {
                Debug.Log(LogTag + "Mod menu: row '" + entry.Label + "' not run (talk " + (talk != null) + ", window " + (w != null) + ", on top " + (list != null && list.Count > 0 && list[list.Count - 1] == talk) + ").");
                return;
            }
            if (follow)
            {
                // text pages opened before it go back on top in their order: the game unwinds them as it closes
                foreach (DaggerfallPopupWindow c in tab.Chain) { list.Remove(c); list.Add(c); }
                tab.Sub = null;
                tab.SubItems.Clear();
            }
            list.Remove(w);
            list.Add(w);
            if (!SetStack(list)) return;
            tab.NpcAtPick = tab.Npc != null;   // a talk partner the mod made only for the talk may be gone already
            ModMenus.Running = true;
            ModMenus.TalkAsked = false;
            try
            {
                EnsureSetup(w);
                if (entry.Run != null) entry.Run();
                else entry.Button.TriggerMouseClick();
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: '" + tab.Title + "' row '" + entry.Label + "' failed: " + (e.InnerException ?? e).Message); }
            finally { ModMenus.Running = false; }
            PruneModChain(tab);
            if (follow && !DaggerfallUI.UIManager.ContainsWindow(w)) ShowModWindow(w);
            tab.Dirty = true;
            modPickTab = tab;
            modPickAt = Time.realtimeSinceStartup;
            bool talkOnly = ModMenus.TalkAsked;
            int answered = SettleModStack(tab, w, 0);
            if (talkOnly && answered == 0 && !follow)
            {
                // the row only asked for the talk window: the player is in it. Not offered again.
                if (ModMenus.LearnTalkRow(tab.Title, entry.Label))
                    Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' row '" + entry.Label + "' only opens the talk window; it is remembered (CM-mod-menus.txt) and not offered inside the conversation.");
                ModMenuVersion++;
            }
        }

        // After a mod's code ran: put the stack in order and answer what it opened. Returns how many things came up.
        int SettleModStack(ModTab tab, DaggerfallPopupWindow ran, int depth)
        {
            DaggerfallTalkWindow talk = activeWindow;
            List<IUserInterfaceWindow> list = StackList();
            if (list == null || talk == null) return 0;
            int ti = list.IndexOf(talk);
            if (ti < 0)
            {
                Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' closed the conversation itself.");
                return 1;
            }
            // second copies of the talk window (without the Harmony guard a "Talk" row pushes it again)
            for (int i = list.Count - 1; i > ti; i--)
                if (list[i] is DaggerfallTalkWindow) { list.RemoveAt(i); ModMenus.TalkAsked = true; }
            // Our own windows go back under the conversation. Text pages still open (the chain) keep their place right
            // under the newest window: the game closes them one after the other from the top.
            var below = new List<IUserInterfaceWindow>();
            var above = new List<IUserInterfaceWindow>();
            var chain = new List<IUserInterfaceWindow>();
            for (int i = 0; i < list.Count; i++)
            {
                IUserInterfaceWindow w = list[i];
                if (w == talk) continue;
                DaggerfallPopupWindow pw = w as DaggerfallPopupWindow;
                if (i > ti && pw != null && tab.Chain.Contains(pw)) { chain.Add(w); continue; }
                bool ours = w != modShown && (w == ran || IsModParked(w) || (pw != null && modHiddenWindows.ContainsKey(pw)));
                if (i < ti || ours) below.Add(w); else above.Add(w);
            }
            IUserInterfaceWindow next = above.Count > 0 ? above[above.Count - 1] : null;
            if (next == null && chain.Count > 0)
            {
                // pages left open with nothing after them: closed from the top, the way the game unwinds them
                var st = new List<IUserInterfaceWindow>(below);
                st.Add(talk);
                st.AddRange(chain);
                SetStack(st);
                DaggerfallPopupWindow last = chain[chain.Count - 1] as DaggerfallPopupWindow;
                ModMenus.Running = true;
                try { last.CloseWindow(); }
                catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: closing " + last.GetType().Name + " failed: " + (e.InnerException ?? e).Message); }
                finally { ModMenus.Running = false; }
                tab.Chain.Remove(last);
                ShowModWindow(last);
                PruneModChain(tab);
                return depth >= ModChainMax ? 0 : SettleModStack(tab, null, depth + 1);
            }
            DaggerfallPopupWindow np = next as DaggerfallPopupWindow;
            bool readable = np != null && (np is DaggerfallListPickerWindow || np is DaggerfallMessageBox || np is DaggerfallInputMessageBox);
            string prompt = null;
            List<ServiceEntry> entries = null;
            if (readable)
            {
                EnsureSetup(np);
                try { entries = ReadFollowUp(np, out prompt); } catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: reading " + np.GetType().Name + " failed: " + e.Message); }
            }
            var final = new List<IUserInterfaceWindow>(below);
            if (next == null || entries == null)
            {
                // nothing, or a full window: it shows over the conversation as it is
                final.Add(talk);
                if (above.Count > 0) { above.RemoveAt(above.Count - 1); final.AddRange(above); final.AddRange(chain); final.Add(next); }
                SetStack(final);
                if (next != null)
                {
                    if (np != null) ShowModWindow(np);
                    modShown = np;
                    Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' opened " + next.GetType().Name + " over the conversation.");
                    return 1;
                }
                return 0;
            }
            above.Remove(next);
            if (entries.Count == 0)
            {
                // text only: said, then closed the way a click closes it, so the mod's own next step runs
                final.Add(talk);
                final.AddRange(above);
                final.AddRange(chain);
                final.Add(next);
                SetStack(final);
                HideModWindow(np);
                SayModText(prompt);
                Log("Mod menu: '{0}' text said in the conversation: {1}", tab.Title, Shorten(prompt ?? ""));
                if (depth >= ModChainMax)
                {
                    ShowModWindow(np);
                    Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' keeps opening text boxes; the rest shows as it is.");
                    return 1;
                }
                DaggerfallMessageBox box = np as DaggerfallMessageBox;
                DaggerfallMessageBox nextBox = null;
                try
                {
                    FieldInfo nf = typeof(DaggerfallMessageBox).GetField("nextMessageBox", BindingFlags.Instance | BindingFlags.NonPublic);
                    nextBox = nf != null && box != null ? nf.GetValue(box) as DaggerfallMessageBox : null;
                }
                catch { }
                ModMenus.Running = true;
                try
                {
                    if (nextBox != null) { tab.Chain.Add(np); nextBox.Show(); }
                    else { tab.Chain.Remove(np); np.CloseWindow(); }
                }
                catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: closing " + np.GetType().Name + " failed: " + (e.InnerException ?? e).Message); }
                finally { ModMenus.Running = false; }
                if (nextBox == null) ShowModWindow(np);
                PruneModChain(tab);
                return 1 + SettleModStack(tab, null, depth + 1);
            }
            // choices: the window waits hidden under the conversation (its text pages under it), its choices are the next rows
            final.AddRange(chain);
            final.Add(next);
            final.Add(talk);
            final.AddRange(above);
            SetStack(final);
            HideModWindow(np);
            tab.Sub = np;
            tab.SubItems.Clear();
            foreach (ServiceEntry e in entries) { e.FromMenu = true; e.FollowUp = true; }
            tab.SubItems.AddRange(entries);
            ModMenuVersion++;
            Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' follow-up " + np.GetType().Name + " with " + entries.Count + " choice(s)"
                + (prompt != null ? ", text \"" + Shorten(prompt) + "\"" : "") + ", answered in the conversation.");
            ShowModSub(tab, prompt);
            return 1;
        }

        // Text pages the game has closed by now are forgotten.
        void PruneModChain(ModTab tab)
        {
            for (int i = tab.Chain.Count - 1; i >= 0; i--)
                if (!DaggerfallUI.UIManager.ContainsWindow(tab.Chain[i])) { ShowModWindow(tab.Chain[i]); tab.Chain.RemoveAt(i); }
        }

        // "You hand over the gold." is a notice; anything else is said by the NPC.
        void SayModText(string text)
        {
            if (string.IsNullOrEmpty(text) || CurrentLayout() == null) return;
            text = text.Trim();
            string speech, before, after;
            ModMenus.SplitQuoted(text, out speech, out before, out after);
            if (speech != null)
            {
                // Hellia smiles at you. "Stay a while." = a notice and a spoken line
                string rest = (before + " " + after).Trim();
                if (rest.Length > 0) ConversationLayout.Meta(rest, ConversationLayout.MetaInfo);
                SayLines(SplitSpeech(speech), null);
                return;
            }
            bool narration = text.Length <= 90
                && (text.StartsWith("You ", StringComparison.Ordinal) || text.StartsWith("Your ", StringComparison.Ordinal));
            if (narration) ConversationLayout.Meta(text, ConversationLayout.MetaInfo);
            else SayLines(SplitSpeech(text), null);
        }

        // The text of a box that asks for a choice. Quoted speech is said; narration is a notice; a short question after
        // the speech ("Share your curse?") heads the rows. Returns that header (null = none) and the lines to say.
        const int ModHeadMax = 48;
        string ModPromptLines(string prompt, out List<string> lines)
        {
            string speech, before, after;
            ModMenus.SplitQuoted((prompt ?? "").Trim(), out speech, out before, out after);
            if (speech == null)
            {
                lines = SplitSpeech(before);
                return null;
            }
            lines = SplitSpeech(speech);
            if (before.Length > 0) ConversationLayout.Meta(before, ConversationLayout.MetaInfo);
            string head = null;
            int q = after.IndexOf('?');
            if (q >= 0 && q < ModHeadMax)
            {
                head = after.Substring(0, q + 1).Trim();
                after = after.Substring(q + 1).Trim();
            }
            if (after.Length > 0) ConversationLayout.Meta(after, ConversationLayout.MetaInfo);
            return head;
        }

        // The rows of a follow-up window (after the NPC has said its text).
        void ShowModSub(ModTab tab, string prompt)
        {
            string head = tab.Title;
            Action show = () =>
            {
                ConversationLayout lay = CurrentLayout();
                if (lay == null || tab.Sub == null || !modTabs.Contains(tab)) return;
                int tone = lay.ToneIndex();
                var rows = new List<ConversationLayout.ResponseRow>();
                foreach (ServiceEntry e in tab.SubItems)
                {
                    ServiceEntry entry = e;
                    string l = entry.Label;
                    if (entry.Kind == "Answer")
                    {
                        string key = (entry.Label ?? "").Trim();
                        string[] fb;
                        if (!AnswerWords.TryGetValue(key, out fb)) { string wd = key.TrimEnd('.', '!', '?') + "."; fb = new[] { wd, wd, wd }; }
                        l = SvcSay("Service:Answer:" + key, tone, fb, false);
                    }
                    else if (entry.Kind == "OwnAmount") l = "an amount of my own choosing...";
                    string said = l;
                    rows.Add(new ConversationLayout.ResponseRow { Labels = new[] { l, l, l }, Opens = entry.Kind == "OwnAmount", Act = () => PickModRow(tab, entry, said) });
                }
                lay.SetResponseRows(rows, false, new[] { head, head, head }, () => CancelModSub(tab));
                lay.ServiceRows = true;
                lay.OnOtherChoice = null;
            };
            ConversationLayout now = CurrentLayout();
            if (!string.IsNullOrEmpty(prompt) && now != null)
            {
                List<string> lines;
                head = ModPromptLines(prompt, out lines) ?? head;
                SayLines(lines, show);
            }
            else if (SpeechQueueBusy || SpeechQueuePending) SayLines(new List<string>(), show);
            else if (now != null) show();
        }

        // Back out of a follow-up: its window is closed the way Esc closes it.
        void CancelModSub(ModTab tab)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay != null) lay.ClearResponseRows();
            DaggerfallPopupWindow w = tab.Sub;
            DaggerfallTalkWindow talk = activeWindow;
            List<IUserInterfaceWindow> list = StackList();
            if (w == null || talk == null || list == null || list.Count == 0 || list[list.Count - 1] != talk) return;
            foreach (DaggerfallPopupWindow c in tab.Chain) { list.Remove(c); list.Add(c); }
            tab.Sub = null;
            tab.SubItems.Clear();
            list.Remove(w);
            list.Add(w);
            if (!SetStack(list)) return;
            ModMenus.Running = true;
            try { w.CloseWindow(); }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: closing " + w.GetType().Name + " failed: " + (e.InnerException ?? e).Message); }
            finally { ModMenus.Running = false; }
            PruneModChain(tab);
            ShowModWindow(w);
            tab.Dirty = true;
            modPickTab = tab;
            modPickAt = Time.realtimeSinceStartup;
            ModMenuVersion++;
            Log("Mod menu: '{0}' follow-up {1} cancelled.", tab.Title, w.GetType().Name);
            SettleModStack(tab, w, 0);
        }

        // "An amount of my own...": the mod's number box shows over the conversation.
        void ShowModSubWindow(ModTab tab)
        {
            DaggerfallPopupWindow w = tab.Sub;
            DaggerfallTalkWindow talk = activeWindow;
            List<IUserInterfaceWindow> list = StackList();
            if (w == null || talk == null || list == null || list.Count == 0 || list[list.Count - 1] != talk) return;
            foreach (DaggerfallPopupWindow c in tab.Chain) { list.Remove(c); list.Add(c); }
            tab.Sub = null;
            tab.SubItems.Clear();
            list.Remove(w);
            list.Add(w);
            if (!SetStack(list)) return;
            ShowModWindow(w);
            modShown = w;
            modPickTab = tab;
            tab.Dirty = true;
            ModMenuVersion++;
        }

        // A mod's full window shows over the conversation; closing it returns to the conversation.
        void ShowModFull(ModTab tab)
        {
            DaggerfallPopupWindow w = tab.Root;
            DaggerfallTalkWindow talk = activeWindow;
            IUserInterfaceManager ui = DaggerfallUI.UIManager;
            List<IUserInterfaceWindow> list = StackList();
            if (w == null || talk == null || list == null || list.Count == 0 || list[list.Count - 1] != talk) return;
            ShowModWindow(w);
            try
            {
                if (list.Contains(w))
                {
                    list.Remove(w);
                    list.Add(w);
                    if (!SetStack(list)) return;
                    w.OnReturn();
                }
                else ui.PushWindow(w);   // it closed earlier: pushed again the way the mod pushes it
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: showing " + w.GetType().Name + " failed: " + (e.InnerException ?? e).Message); }
            modShown = w;
            modPickTab = tab;
            tab.Dirty = true;
            Debug.Log(LogTag + "Mod menu: '" + tab.Title + "' window " + w.GetType().Name + " shown over the conversation.");
        }

        // While the conversation is open: a window the mod pushes a moment after its row ran (next frame, from a
        // coroutine, after its full window closed) is answered in the conversation too.
        void TickModLate(IUserInterfaceManager ui, IUserInterfaceWindow top)
        {
            if (modTabs.Count == 0) return;
            foreach (ModTab t in modTabs) t.Talked = true;
            float now = Time.realtimeSinceStartup;
            // The picked choice took the NPC out of the world (moved house, dismissed...): the conversation ends once
            // the last line is said.
            if (modPickTab != null && modPickTab.NpcAtPick && modPickTab.Npc == null)
            {
                if (modNpcGoneAt < 0f)
                {
                    modNpcGoneAt = now;
                    Debug.Log(LogTag + "Mod menu: the NPC is gone after '" + modPickTab.Title + "' ran; the conversation ends.");
                }
                ConversationLayout gl = CurrentLayout();
                bool busy = SpeechQueueBusy || SpeechQueuePending || (gl != null && gl.IsTalking);
                if (top == activeWindow && now - modNpcGoneAt > 0.4f && (!busy || now - modNpcGoneAt > 20f))
                {
                    modNpcGoneAt = -1f;
                    modPickTab = null;
                    try { activeWindow.CloseWindow(); } catch (Exception e) { Debug.LogWarning(LogTag + "Mod menu: closing the conversation failed: " + e.Message); }
                    return;
                }
            }
            if (modShown != null && !ui.ContainsWindow(modShown))
            {
                modShown = null;
                modPickAt = now;   // what it opens as it closes counts as its answer
                if (modPickTab != null) modPickTab.Dirty = true;
            }
            if (top == activeWindow) { modLateSeen = null; return; }
            if (modShown != null) return;   // a mod's own window is showing: what it opens is its own business
            DaggerfallPopupWindow hiddenTop = top as DaggerfallPopupWindow;
            if (hiddenTop != null && modHiddenWindows.ContainsKey(hiddenTop))
            {
                // one of our hidden windows ended up on top (text pages left behind by a closed box): never left there
                ModTab owner = modPickTab != null && modTabs.Contains(modPickTab) ? modPickTab : modTabs[0];
                foreach (ModTab t in modTabs) if (t.Chain.Contains(hiddenTop) || t.Sub == hiddenTop || t.Root == hiddenTop) owner = t;
                SettleModStack(owner, null, 0);
                return;
            }
            if (top == modLateSeen || modPickTab == null || now - modPickAt > ModLateWindow) return;
            modLateSeen = top;
            DaggerfallPopupWindow p = top as DaggerfallPopupWindow;
            if (p == null || p == modShown || modHiddenWindows.ContainsKey(p) || IsModParked(p)) return;
            if (!(p is DaggerfallListPickerWindow || p is DaggerfallMessageBox || p is DaggerfallInputMessageBox)) return;
            if (pendingOffer != null || FlowOwner != null || inPlaceFollowUp != null) return;
            ModMenus.Push push = ModMenus.PushOf(top);
            if (push != null && (push.ViaUs || push.ViaQuest)) return;
            Assembly a;
            if (ModMenus.OwnerOf(p, push, out a) != modPickTab.Title) return;
            if (!modTabs.Contains(modPickTab)) return;
            SettleModStack(modPickTab, null, 0);
        }
    }
}
