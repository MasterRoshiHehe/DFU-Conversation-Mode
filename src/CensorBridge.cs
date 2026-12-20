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
                    Type t = null;
                    try { t = a.GetType("WeeberfallCensor.Censor", false); } catch { }
                    if (t == null) continue;
                    MethodInfo m = t.GetMethod("Resolve", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string) }, null);
                    onProp = t.GetProperty("On", BindingFlags.Static | BindingFlags.Public);
                    genProp = t.GetProperty("Generation", BindingFlags.Static | BindingFlags.Public);
                    if (m == null || onProp == null || genProp == null) { Debug.LogWarning("[ConversationMode] Weeberfall censor script found, but not its Resolve/On/Generation; censored portrait settings off."); return false; }
                    resolve = (Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), m);
                    Debug.Log("[ConversationMode] Weeberfall censor script found: portraits follow its Censored setting.");
                    return true;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Weeberfall censor lookup failed: " + e.Message); }
            return false;
        }

        public static bool On { get { try { return Find() && (bool)onProp.GetValue(null, null); } catch { return false; } } }
        public static int Generation { get { try { return Find() ? (int)genProp.GetValue(null, null) : 0; } catch { return 0; } } }

        // The file to load for a frame name; the same name when not censored, null = counts as missing.
        public static string Physical(string name)
        {
            if (!On) return name;
            try { return resolve(name); } catch { return name; }
        }

        // True while censored when this portrait has a censored set (any portrait archive).
        public static bool IsCensoredPortrait(int portrait)
        {
            if (portrait < 0 || !On) return false;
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
