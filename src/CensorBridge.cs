// v0.78.0 (user 2026-12-20, SFW integration into Weeberfall DE): Weeberfall's censor script (WeeberfallCensor.Censor)
// decides which file a portrait frame name loads while its Censor > Censored setting is on: "<name>_Cen-N", or
// missing (a censored NPC with no "_Low_Cen" art has no Lower view). CM asks it for the Lower-art check, and uses the
// censored versions of the JSON keys ("PortraitFocusCen", "PortraitTagsCen", "MouthOverlayCen") for a portrait that
// has a censored set. Found by reflection: CM works the same without Weeberfall (everything stays uncensored).
using System;
using System.Reflection;
using UnityEngine;

namespace ConversationMode
{
    internal static class CensorBridge
    {
        static bool searched;
        static Func<string, string> resolve;
        static PropertyInfo onProp, genProp;
        static float nextSearch;
        // v0.92.2 perf: assemblies already searched without the type are not searched again (a loaded assembly never gains a
        // type), so the 5 s re-check no longer walks every mod assembly when Weeberfall's censor is not installed; and On /
        // Generation are read through delegates (no reflection call + boxing every frame).
        static readonly System.Collections.Generic.HashSet<System.Reflection.Assembly> noCensor = new System.Collections.Generic.HashSet<System.Reflection.Assembly>();
        static Func<bool> onGet;
        static Func<int> genGet;
        static Func<string, string> talkName;   // v0.99.11: censor 1.1.0 Mixed look (optional)
        static Func<int> talkPortraitGet;

        static bool Find()
        {
            if (resolve != null) return true;
            if (searched && Time.realtimeSinceStartup < nextSearch) return false;
            searched = true;
            nextSearch = Time.realtimeSinceStartup + 5f;
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (noCensor.Contains(a)) continue;
                    Type t = null;
                    try { t = a.GetType("WeeberfallCensor.Censor", false); } catch { }
                    if (t == null) { noCensor.Add(a); continue; }
                    MethodInfo m = t.GetMethod("Resolve", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                    onProp = t.GetProperty("On", BindingFlags.Static | BindingFlags.Public);
                    genProp = t.GetProperty("Generation", BindingFlags.Static | BindingFlags.Public);
                    if (m == null || onProp == null || genProp == null) { Debug.LogWarning("[ConversationMode] Weeberfall censor script found, but not its Resolve/On/Generation; censored portrait settings off."); return false; }
                    resolve = (Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), m);
                    try { onGet = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), onProp.GetGetMethod()); } catch { onGet = null; }
                    try { genGet = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), genProp.GetGetMethod()); } catch { genGet = null; }
                    try
                    {
                        MethodInfo tn = t.GetMethod("TalkName", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                        PropertyInfo tp = t.GetProperty("TalkCensoredPortrait", BindingFlags.Static | BindingFlags.Public);
                        if (tn != null && tp != null)
                        {
                            talkName = (Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), tn);
                            talkPortraitGet = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), tp.GetGetMethod());
                        }
                    }
                    catch { talkName = null; talkPortraitGet = null; }
                    Debug.Log("[ConversationMode] Weeberfall censor script found: portraits follow its Censored setting" + (talkName != null ? " and its Mixed look (per NPC)." : "."));
                    return true;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Weeberfall censor lookup failed: " + e.Message); }
            return false;
        }

        public static bool On { get { try { return Find() && (onGet != null ? onGet() : (bool)onProp.GetValue(null, null)); } catch { return false; } } }
        public static int Generation { get { try { return Find() ? (genGet != null ? genGet() : (int)genProp.GetValue(null, null)) : 0; } catch { return 0; } } }

        // The file to load for a frame name; the same name when not censored, null = counts as missing.
        // v0.99.11 (censor Mixed look, step 1 proof): the talk partner's portrait record when they show their censored
        // version, else -1. Their frames then resolve censored (Physical), and IsCensoredPortrait is true for that record.
        public static int TalkPortrait { get { try { return Find() && talkPortraitGet != null ? talkPortraitGet() : -1; } catch { return -1; } } }

        public static string Physical(string name)
        {
            if (!On)
            {
                if (talkName == null) return name;
                try { return talkName(name); } catch { return name; }
            }
            try { return resolve(name); } catch { return name; }
        }

        // True while censored when this portrait has a censored set (any portrait archive).
        public static bool IsCensoredPortrait(int portrait)
        {
            if (portrait < 0) return false;
            if (!On) return TalkPortrait == portrait;   // v0.99.11 Mixed look
            foreach (string cif in new[] { "TFAC00I0.RCI", "FACES.CIF", "CHLD00I0.RCI" })
            {
                string n = cif + "_" + portrait + "-0";
                string r = Physical(n);
                if (r != null && r != n) return true;
            }
            return false;
        }

        // Self-test (no Weeberfall needed): without the script nothing changes.
        public static string TestRun()
        {
            if (Find()) return "ok";   // the script's own TestRun covers its rule
            if (Physical("TFAC00I0.RCI_6900403_Low-0") != "TFAC00I0.RCI_6900403_Low-0") return "FAIL a name changed without the censor script";
            if (IsCensoredPortrait(6900403)) return "FAIL censored portrait without the censor script";
            return "ok";
        }
    }
}
