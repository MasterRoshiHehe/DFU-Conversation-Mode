// Harmony guard (v0.77.0, user 2026-12-20: "his 1.4.3 fix for mods going silent when a second Harmony copy is
// loaded"; idea from Sprite Sound Framework - Reverberated 1.4.3, see research/ssf-reverberated-study.md).
//
// Before this, CM took the first loaded assembly that had HarmonyLib.Harmony and never looked again. When two
// copies of 0Harmony are loaded (Better Town Performance ships its own), patches made through one copy can drop
// the other copy's patches, and the mod goes silent with nothing in the log.
//
//   1. Library: Daggerfall.Harmony's own copy first (the one every other mod shares), else the first loaded copy.
//      Every copy is listed in Player.log; more than one is a warning naming them.
//   2. Every patch CM makes is remembered (original, our method, prefix/postfix).
//   3. Check: one frame after patching, 2 s later, then every 20 s and 1 s after each door transition / game load,
//      Harmony.GetPatchInfo must still list OUR owner id with OUR method. A missing one is added again (at most
//      3 times per method, each time a warning). Only our own patches are ever added; nothing of another mod is
//      removed (no UnpatchAll).
//   4. Other copies: if another copy has patches on one of our methods but does not know ours, that copy rebuilt
//      the method without us. That is only reported (once per method): re-patching would fight the other mod.
//
// Everything goes through reflection: CM has no compile-time reference to Harmony.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    public sealed class HarmonyGuard
    {
        const int MaxReapply = 3;
        const float FirstCheckDelay = 2f, CheckEvery = 20f;

        sealed class Entry
        {
            public MethodBase Original;
            public MethodInfo Method;
            public bool Prefix;
            public int Reapplied;
            public bool GaveUp, ForeignWarned;
        }

        readonly string tag, id;
        readonly List<Entry> entries = new List<Entry>();
        readonly List<KeyValuePair<string, MethodInfo>> otherCopies = new List<KeyValuePair<string, MethodInfo>>();
        object harmony;
        MethodInfo patchMethod, getPatchInfo;
        bool fiveParams;
        Type harmonyMethodType;
        int checkFrame = -1;
        float nextCheck = -1f;
        bool firstReported;

        public int Count { get { return entries.Count; } }
        public int Reapplied { get; private set; }
        public int Missing { get; private set; }
        public int ForeignDrops { get; private set; }
        public int Checks { get; private set; }
        public string LibraryName { get; private set; }
        public bool Ready { get { return harmony != null && patchMethod != null; } }

        public HarmonyGuard(string logTag, string harmonyId)
        {
            tag = logTag;
            id = harmonyId;
        }

        static bool HasHarmony(Assembly a)
        {
            try { return a != null && a.GetType("HarmonyLib.Harmony", false) != null; } catch { return false; }
        }

        // Daggerfall.Harmony's copy: its HarmonyRef derives from HarmonyLib.Harmony (the same check SSF does).
        static Assembly ProviderLibrary()
        {
            try
            {
                var mm = ModManager.Instance;
                if (mm == null) return null;
                foreach (Mod m in mm.GetAllMods())
                {
                    if (m == null || !m.Enabled) continue;
                    string n = ((m.Title ?? "") + "|" + (m.FileName ?? "")).ToLowerInvariant();
                    if (!n.Contains("harmony")) continue;
                    Type r = null;
                    try { r = m.GetCompiledType("Daggerfall.Harmony.HarmonyRef"); } catch { }
                    if (r != null && r.BaseType != null && HasHarmony(r.BaseType.Assembly)) return r.BaseType.Assembly;
                }
            }
            catch { }
            return null;
        }

        static List<Assembly> AllLibraries()
        {
            var list = new List<Assembly>();
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (HasHarmony(a)) list.Add(a);
            return list;
        }

        // The library to patch with, or null when none is loaded yet. Logs the choice and every copy once.
        public Assembly PickLoaded()
        {
            List<Assembly> all = AllLibraries();
            if (all.Count == 0) return null;
            Assembly provider = ProviderLibrary();
            Assembly lib = provider != null && all.Contains(provider) ? provider : all[0];
            var names = new List<string>();
            for (int i = 0; i < all.Count; i++)
                names.Add("#" + (i + 1) + " " + all[i].FullName + (all[i] == lib ? " (used)" : ""));
            string line = tag + "Harmony library: " + lib.GetName().Name + " " + lib.GetName().Version
                + (provider != null && lib == provider ? " from Daggerfall.Harmony" : " (first loaded copy)") + "; loaded copies: " + string.Join(" | ", names.ToArray());
            if (all.Count > 1)
                Debug.LogWarning(line + ". More than one Harmony copy is loaded (a mod ships its own 0Harmony). Patches made through another copy can silently drop ours; CM checks its patches and adds missing ones again.");
            else
                Debug.Log(line);
            return lib;
        }

        // Builds the Harmony instance and finds Patch / GetPatchInfo. False = unusable library.
        public bool Init(Assembly lib)
        {
            Type harmonyType = lib.GetType("HarmonyLib.Harmony");
            harmonyMethodType = lib.GetType("HarmonyLib.HarmonyMethod");
            if (harmonyType == null || harmonyMethodType == null) { Debug.LogError(tag + "Harmony types not found."); return false; }
            LibraryName = lib.GetName().Name + " " + lib.GetName().Version;
            foreach (MethodInfo m in harmonyType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "Patch") continue;
                ParameterInfo[] p = m.GetParameters();
                if ((p.Length == 4 || p.Length == 5) && p[0].ParameterType == typeof(MethodBase) && p[1].ParameterType.Name == "HarmonyMethod")
                {
                    patchMethod = m;
                    fiveParams = p.Length == 5;
                    break;
                }
            }
            if (patchMethod == null) { Debug.LogError(tag + "Harmony Patch method not found."); return false; }
            getPatchInfo = harmonyType.GetMethod("GetPatchInfo", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(MethodBase) }, null);
            if (getPatchInfo == null) Debug.LogWarning(tag + "Harmony.GetPatchInfo not found; patches can't be checked after start-up.");
            harmony = harmonyType.GetConstructor(new[] { typeof(string) }).Invoke(new object[] { id });

            otherCopies.Clear();
            foreach (Assembly a in AllLibraries())
            {
                if (a == lib) continue;
                Type t = a.GetType("HarmonyLib.Harmony", false);
                MethodInfo g = t != null ? t.GetMethod("GetPatchInfo", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(MethodBase) }, null) : null;
                if (g != null) otherCopies.Add(new KeyValuePair<string, MethodInfo>(a.FullName, g));
            }
            checkFrame = Time.frameCount + 1;
            return true;
        }

        // Patches and remembers it. Throws like Harmony does (callers keep their own try/catch).
        public void Apply(MethodBase original, MethodInfo method, bool prefix)
        {
            Invoke(original, method, prefix);
            foreach (Entry e in entries)
                if (e.Original == original && e.Method == method && e.Prefix == prefix) return;
            entries.Add(new Entry { Original = original, Method = method, Prefix = prefix });
        }

        void Invoke(MethodBase original, MethodInfo method, bool prefix)
        {
            object hm = harmonyMethodType.GetConstructor(new[] { typeof(MethodInfo) }).Invoke(new object[] { method });
            object[] args = fiveParams
                ? new object[] { original, prefix ? hm : null, prefix ? null : hm, null, null }
                : new object[] { original, prefix ? hm : null, prefix ? null : hm, null };
            patchMethod.Invoke(harmony, args);
        }

        // Door transition / game load: check soon (another mod may patch on load).
        public void CheckSoon(float delay)
        {
            if (!Ready || entries.Count == 0) return;
            float t = Time.realtimeSinceStartup + delay;
            if (nextCheck < 0f || t < nextCheck) nextCheck = t;
        }

        // Call every frame; does nothing until a check is due.
        public void Tick()
        {
            if (!Ready || entries.Count == 0 || getPatchInfo == null) return;
            float now = Time.realtimeSinceStartup;
            if (checkFrame >= 0)
            {
                if (Time.frameCount < checkFrame) return;
                checkFrame = -1;
                Check();
                nextCheck = now + FirstCheckDelay;
                return;
            }
            if (nextCheck >= 0f && now < nextCheck) return;
            Check();
            nextCheck = now + CheckEvery;
        }

        static object Member(object o, string name)
        {
            if (o == null) return null;
            Type t = o.GetType();
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public);
            if (f != null) return f.GetValue(o);
            PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            return p != null ? p.GetValue(o, null) : null;
        }

        // info = Harmony's Patches object for a method; list = "Prefixes" / "Postfixes".
        bool Lists(object info, string list, MethodInfo method)
        {
            IEnumerable patches = Member(info, list) as IEnumerable;
            if (patches == null) return false;
            foreach (object p in patches)
                if (Member(p, "owner") as string == id && method.Equals(Member(p, "PatchMethod"))) return true;
            return false;
        }

        bool KnowsOwner(object info)
        {
            foreach (string list in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
            {
                IEnumerable patches = Member(info, list) as IEnumerable;
                if (patches == null) continue;
                foreach (object p in patches)
                    if (Member(p, "owner") as string == id) return true;
            }
            return false;
        }

        static bool AnyPatches(object info)
        {
            foreach (string list in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
            {
                IEnumerable patches = Member(info, list) as IEnumerable;
                if (patches != null) foreach (object p in patches) return true;
            }
            return false;
        }

        static string Name(MethodBase m) { return m.DeclaringType != null ? m.DeclaringType.Name + "." + m.Name : m.Name; }

        // Returns the number of our patches that are in place right now (missing ones are added again first).
        public int Check()
        {
            if (!Ready || getPatchInfo == null) return entries.Count;
            Checks++;
            int ok = 0, missing = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (Entry e in entries)
            {
                bool present;
                try { present = Lists(getPatchInfo.Invoke(null, new object[] { e.Original }), e.Prefix ? "Prefixes" : "Postfixes", e.Method); }
                catch { present = true; }   // can't tell: never re-patch on a failed read
                if (!present)
                {
                    missing++;
                    if (e.Reapplied < MaxReapply)
                    {
                        e.Reapplied++;
                        Reapplied++;
                        try
                        {
                            Invoke(e.Original, e.Method, e.Prefix);
                            Debug.LogWarning(tag + "Harmony check: our " + (e.Prefix ? "prefix" : "postfix") + " on " + Name(e.Original)
                                + " was gone (another mod removed or replaced it); added again (" + e.Reapplied + "/" + MaxReapply + ").");
                            present = true;
                        }
                        catch (Exception ex) { Debug.LogWarning(tag + "Harmony check: adding " + Name(e.Original) + " again failed: " + ex.Message); }
                    }
                    else if (!e.GaveUp)
                    {
                        e.GaveUp = true;
                        Debug.LogWarning(tag + "Harmony check: " + Name(e.Original) + " keeps losing our patch; stopped adding it again. Another mod clears patches repeatedly; that CM feature may not work.");
                    }
                }
                if (present) ok++;
                if (!e.ForeignWarned)
                    foreach (var other in otherCopies)
                    {
                        object info = null;
                        try { info = other.Value.Invoke(null, new object[] { e.Original }); } catch { }
                        if (info == null || !AnyPatches(info) || KnowsOwner(info)) continue;
                        e.ForeignWarned = true;
                        ForeignDrops++;
                        Debug.LogWarning(tag + "Harmony check: another Harmony copy (" + other.Key + ") has patched " + Name(e.Original)
                            + " without knowing CM's patch, so CM's hook there may be silent. Remove the extra 0Harmony copy (keep Daggerfall.Harmony's).");
                        break;
                    }
            }
            Missing = missing;
            if (!firstReported)
            {
                firstReported = true;
                Debug.Log(string.Format(tag + "Harmony check: {0} of {1} patch(es) in place after start-up ({2}), {3:0.00} ms.", ok, entries.Count, LibraryName, sw.Elapsed.TotalMilliseconds));
            }
            else if (missing > 0 || ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn)
                Debug.Log(string.Format(tag + "Harmony check #{0}: {1} of {2} in place, {3} were missing, {4:0.00} ms.", Checks, ok, entries.Count, missing, sw.Elapsed.TotalMilliseconds));
            return ok;
        }

        // Self-test: every remembered patch is in place (after the check's own repair).
        public string TestRun()
        {
            if (!Ready) return "ok";   // Harmony not available: nothing to check
            if (entries.Count == 0) return "FAIL no patches remembered";
            int ok = Check();
            return ok == entries.Count ? "ok" : "FAIL " + (entries.Count - ok) + " of " + entries.Count + " patch(es) missing";
        }
    }
}
