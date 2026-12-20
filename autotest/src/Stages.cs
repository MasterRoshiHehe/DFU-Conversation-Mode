// CM Auto Test: assets, save data, system self-checks, Web self-test, portraits.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Serialization;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace CMAutoTest
{
    public partial class Runner
    {
        // ---------------- Assets: every file in CM's manifest loads, line files are well formed ----------------
        static readonly Regex Token = new Regex(@"%[a-zA-Z_]+");

        IEnumerator Assets()
        {
            var files = cmMod.ModInfo.Files;
            if (files == null || files.Count == 0) { Report.Add(R.FAIL, "manifest", "CM's manifest lists no files"); yield break; }
            var inBundle = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (string a in cmMod.AssetNames) inBundle.Add(ModManager.GetAssetName(a)); } catch { }
            int ok = 0, bad = 0; long bytes = 0;
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in files)
            {
                if (Slicer.Over) yield return null;
                string name = ModManager.GetAssetName(path);
                listed.Add(name);
                string ext = name.EndsWith(".dll.bytes", StringComparison.OrdinalIgnoreCase) ? ".dll.bytes" : Path.GetExtension(name).ToLowerInvariant();
                if (ext == ".dll.bytes" || ext == ".cs") continue;   // the code itself is proven by CM running
                Report.Step = "Assets / " + name;
                AutoTestMain.Progress("assets: " + name);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string problem = null, info = "";
                try
                {
                    if (inBundle.Count > 0 && !inBundle.Contains(name)) problem = "listed in the manifest but not in the .dfmod";
                    else if (ext == ".png")
                    {
                        var t = cmMod.GetAsset<Texture2D>(name);
                        if (t == null) problem = "Texture2D did not load";
                        else { info = t.width + "x" + t.height + " " + t.format; if (t.width < 2 || t.height < 2) problem = "texture is " + info; }
                    }
                    else if (ext == ".wav")
                    {
                        var c = cmMod.GetAsset<AudioClip>(name);
                        if (c == null) problem = "AudioClip did not load";
                        else { info = c.length.ToString("0.00") + " s, " + c.frequency + " Hz, " + c.channels + " ch"; if (c.length <= 0.01f) problem = "clip is empty (" + info + ")"; }
                    }
                    else
                    {
                        var ta = cmMod.GetAsset<TextAsset>(name);
                        if (ta == null) problem = "TextAsset did not load";
                        else
                        {
                            byte[] b = ta.bytes; bytes += b.Length;
                            info = (b.Length / 1024.0).ToString("0.0") + " KB";
                            if (b.Length == 0) problem = "file is empty";
                            else if (ext == ".txt") { string warn = CheckLineFile(name, ta.text, ref info); if (warn != null) { Report.Add(R.WARN, name, warn + " (" + info + ")", sw.Elapsed.TotalMilliseconds); ok++; continue; } }
                            else if (ext == ".json") { string t = ta.text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t'); if (!t.StartsWith("{") && !t.StartsWith("[")) problem = "not JSON"; }
                        }
                    }
                }
                catch (Exception e) { problem = "exception " + e.GetType().Name + ": " + e.Message; }
                if (problem != null) { bad++; Report.Add(R.FAIL, name, problem, sw.Elapsed.TotalMilliseconds); }
                else { ok++; Report.Add(R.PASS, name, info, sw.Elapsed.TotalMilliseconds); }
            }
            var extra = new List<string>();
            foreach (string a in inBundle) if (!listed.Contains(a)) extra.Add(a);
            Report.Add(R.INFO, "asset totals", ok + " loaded, " + bad + " failed, " + (bytes / 1048576.0).ToString("0.0") + " MB of text/data" + (extra.Count > 0 ? "; in the .dfmod but not in the manifest: " + string.Join(", ", extra.ToArray()) : ""));
            // loose override files (StreamingAssets/Mods/ConversationMode) win over the bundled ones
            try
            {
                string dir = Path.Combine(Path.Combine(Application.streamingAssetsPath, "Mods"), "ConversationMode");
                if (Directory.Exists(dir))
                {
                    var loose = Directory.GetFiles(dir);
                    Report.Add(loose.Length > 0 ? R.WARN : R.INFO, "loose override folder", loose.Length > 0 ? loose.Length + " loose file(s) override the bundled ones: " + string.Join(", ", Array.ConvertAll(loose, Path.GetFileName)) : "empty");
                }
            }
            catch { }
            // CM's own load state of its rule web
            Report.Check("Web.txt loaded by CM", () =>
            {
                bool loaded = Convert.ToBoolean(Cm.Get("Web", "Loaded"));
                if (!loaded) return "FAIL Web.Loaded is false";
                var names = Cm.Call("Web", "AllRuleNames") as IList;
                return (names != null ? names.Count + " rule tables" : "") + ", stamp " + Cm.TryGet<string>("Web", "Stamp", "?");
            });
        }

        // [Key] headers followed by lines. Returns a warning text or null.
        static string CheckLineFile(string name, string text, ref string info)
        {
            var lines = text.Split('\n');
            int sections = 0, lineCount = 0, before = 0, empty = 0, bad = 0;
            var emptyKeys = new List<string>(); var dup = new List<string>();
            var seen = new HashSet<string>();
            var tokens = new SortedDictionary<string, int>();
            string cur = null; int curLines = 0;
            bool headers = false;
            foreach (string raw in lines)
            {
                string l = raw.Trim('\r', ' ', '\t', '\uFEFF');
                if (l.Length == 0 || l.StartsWith("#") || l.StartsWith("//")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    headers = true;
                    if (cur != null && curLines == 0) { empty++; if (emptyKeys.Count < 8) emptyKeys.Add(cur); }
                    cur = l; curLines = 0; sections++;
                    if (!seen.Add(l) && dup.Count < 8) dup.Add(l);
                    continue;
                }
                if (cur == null) before++;
                lineCount++; curLines++;
                if (l.IndexOf('\uFFFD') >= 0) bad++;
                foreach (Match m in Token.Matches(l)) { int n; tokens.TryGetValue(m.Value, out n); tokens[m.Value] = n + 1; }
            }
            if (cur != null && curLines == 0) { empty++; if (emptyKeys.Count < 8) emptyKeys.Add(cur); }
            info += ", " + sections + " keys, " + lineCount + " lines";
            if (tokens.Count > 0) { var tl = new List<string>(); foreach (var kv in tokens) tl.Add(kv.Key); info += ", tokens " + string.Join(" ", tl.ToArray()); }
            var w = new List<string>();
            if (!headers) return null;   // not a keyed file
            if (bad > 0) w.Add(bad + " line(s) with broken characters (encoding)");
            if (before > 0) w.Add(before + " line(s) before the first [key]");
            bool rules = name.ToLowerInvariant() == "web.txt";   // Web.txt tables may be empty on purpose (e.g. the [List:RegionNeighbours] override)
            if (empty > 0 && !rules) w.Add(empty + " key(s) with no lines (CM gives each [key] its own lines; stacked keys do not share the lines below): " + string.Join(" ", emptyKeys.ToArray()));
            if (dup.Count > 0) w.Add("duplicate keys (later one may win or merge): " + string.Join(" ", dup.ToArray()));
            return w.Count == 0 ? null : string.Join("; ", w.ToArray());
        }

        // ---------------- Save data: round trip, empty/old save paths, sizes against the caps ----------------
        IEnumerator SaveData()
        {
            Type type = null; string a = null;
            Report.Check("export (GetSaveData + serialize)", () => { a = Safety.CmExportJson(out type); return a.Length + " chars (" + (a.Length / 1024.0).ToString("0") + " KB in the save)" + (a.Length > 3000000 ? "" : ""); });
            if (a == null) yield break;
            if (a.Length > 2000000) Report.Add(R.WARN, "save size", (a.Length / 1048576.0).ToString("0.0") + " MB of CM data in one save: save bloat risk");
            yield return null;
            // sizes of every list in the save object against the known caps
            Report.Check("record counts vs caps", () =>
            {
                object d = SaveLoadManager.Deserialize(type, a);
                var caps = new Dictionary<string, int> { { "SocialNpcs", 4000 }, { "Days", 3000 }, { "NameForms", 1000 } };
                var sb = new StringBuilder(); bool near = false;
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object v = f.GetValue(d);
                    var list = v as ICollection;
                    if (list != null)
                    {
                        int cap; caps.TryGetValue(f.Name, out cap);
                        sb.Append(f.Name).Append(" ").Append(list.Count).Append(cap > 0 ? "/" + cap : "").Append(", ");
                        if (cap > 0 && list.Count > cap) return "FAIL " + f.Name + " has " + list.Count + " records, over its cap " + cap + " (" + sb + ")";
                        if (cap > 0 && list.Count > cap * 0.9) near = true;
                    }
                    else if (v != null) sb.Append(f.Name).Append(" (").Append(f.FieldType.Name).Append("), ");
                    else sb.Append(f.Name).Append(" null, ");
                }
                return (near ? "WARN near a cap: " : "") + sb.ToString().TrimEnd(',', ' ');
            });
            yield return null;
            // round trip: restore what was exported, export again, must be identical
            Report.Check("round trip (restore + export again = identical)", () =>
            {
                Safety.CmImportJson(a, type);
                Type t2; string b = Safety.CmExportJson(out t2);
                if (b == a) return "identical, " + b.Length + " chars";
                // a second round must be stable even if the first one pruned something
                Safety.CmImportJson(b, type);
                string c = Safety.CmExportJson(out t2);
                if (c == b) return "WARN first round changed the data (pruning on load?), second round stable. " + Safety.FirstDiff(b, a);
                return "FAIL not stable: " + Safety.FirstDiff(b, a);
            });
            yield return null;
            // a save without CM data (new game / CM added mid-game): NewSaveData must give a clean state
            Report.Check("save without CM data (NewSaveData) = clean state", () =>
            {
                Cm.CallOn(Safety.CmSaver(), "NewSaveData");
                Type t2; string e = Safety.CmExportJson(out t2);
                object d = SaveLoadManager.Deserialize(type, e);
                var left = new List<string>();
                foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var list = f.GetValue(d) as ICollection;
                    if (list != null && list.Count > 0) left.Add(f.Name + " " + list.Count);
                }
                Safety.CmImportJson(a, type);
                return left.Count == 0 ? "empty after NewSaveData" : "FAIL records left from the previous save (leak between saves/characters): " + string.Join(", ", left.ToArray());
            });
            yield return null;
            // an old save written by an older CM (fields missing)
            Report.Check("old save with missing fields loads", () =>
            {
                Safety.CmImportJson("{}", type);
                Safety.CmImportJson(a, type);
                return "restored from an empty object without errors";
            });
            yield return null;
            Report.Check("back to the real data after the save tests", () =>
            {
                Type t2; string now = Safety.CmExportJson(out t2);
                return now == a ? "identical to before the save tests" : "FAIL differs: " + Safety.FirstDiff(now, a);
            });
            // GameMemory: statics that CM resets on load
            Report.Check("GameMemory reset list", () =>
            {
                var t = Cm.T("GameMemory");
                if (t == null) return "SKIP GameMemory not in this CM build";
                return "INFO present (" + t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Length + " methods); unexported statics can't be checked from outside";
            });
        }

        // ---------------- System self-checks: every static TestRun() in CM, found automatically ----------------
        IEnumerator Systems()
        {
            var found = new List<MethodInfo>();
            Type[] all;
            try { all = Cm.Asm.GetTypes(); } catch (ReflectionTypeLoadException e) { all = Array.FindAll(e.Types, x => x != null); }
            foreach (var t in all)
                foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    if ((m.Name == "TestRun" || m.Name == "TestVariants" || (m.Name.StartsWith("SelfTest") && m.Name != "SelfTestReport")) && m.GetParameters().Length == 0 && m.ReturnType == typeof(string))
                        found.Add(m);
            Report.Add(R.INFO, "self-check methods found", found.Count + ": " + string.Join(", ", found.ConvertAll(m => m.DeclaringType.Name + "." + m.Name).ToArray()));
            foreach (var m in found)
            {
                if (Slicer.Over) yield return null;
                var mm = m;
                AutoTestMain.Progress("self-check " + m.DeclaringType.Name + "." + m.Name);
                Report.Check(m.DeclaringType.Name + "." + m.Name, () =>
                {
                    string r;
                    try { r = (string)mm.Invoke(null, null); } catch (TargetInvocationException e) { throw e.InnerException ?? e; }
                    if (r == null) return "WARN returned null";
                    string u = r.ToUpperInvariant();
                    if (u.Contains("BAD") || u.Contains("FAIL") || u.Contains("ERROR") || u.Contains("EXCEPTION")) return "FAIL " + r;
                    return r.Length == 0 ? "ok" : r;
                });
                yield return null;   // one system per frame: some build scratch data
            }
            // Social context of the current NPC must be clear outside talk
            Report.Check("no talk context left outside talk", () =>
            {
                object cur = Cm.Get("Social", "Current");
                object win = Cm.Main != null ? Cm.GetOn(Cm.Main, "ActiveTalkWindow") : null;
                return cur != null && win == null ? "WARN Social.Current still set while no talk window is open (stale context)" : "clear";
            });
        }

        // ---------------- Web self-test (CM's own WebSelfTest, run on demand through the CMTest hook) ----------------
        IEnumerator WebSelfTestRun()
        {
            if (Cm.M("WebSelfTest", "RunNow", 1) == null)
            {
                Report.Add(R.SKIP, "Web self-test", "this CM build has no WebSelfTest.RunNow hook (requested from the CM builder). It still runs by itself once per build when CM's TesterLog is on (Player.log, \"Web self-test\").");
                yield break;
            }
            string result = null;
            Action<string> cb = s => result = s;
            bool started = false;
            Report.Check("start", () => { object r = Cm.Call("WebSelfTest", "RunNow", cb); started = !(r is bool) || (bool)r; return started ? "started" : "FAIL RunNow refused (Web.txt not loaded or a run is already going)"; });
            if (!started) yield break;
            float until = Time.realtimeSinceStartup + 300f;
            float t0 = Time.realtimeSinceStartup;
            while (result == null && Time.realtimeSinceStartup < until && abortWhy == null) { AutoTestMain.Progress("Web self-test running (" + (Time.realtimeSinceStartup - t0).ToString("0") + " s)..."); yield return null; }
            if (result == null) { Report.Add(R.FAIL, "Web self-test", "no result within 5 minutes"); yield break; }
            var m = Regex.Match(result, @"RESULT:[^\n]*");
            bool clean = result.Contains("RESULT: CLEAN");
            bool threw = Regex.IsMatch(result, @"\d+ call\(s\) threw");
            Report.Add(clean && !threw ? R.PASS : R.FAIL, "Web self-test rules", m.Success ? m.Value : Report.OneLine(result, 400));
            // one line per rule that differs from its old-code copy, with the first example for it
            var checkedLine = Regex.Match(result, @"Checked \(comparisons per rule\):([^\n]*)");
            if (checkedLine.Success)
                foreach (Match r in Regex.Matches(checkedLine.Groups[1].Value, @"((?:First|Sum|Best|Group|List):\w+) (\d+) \((\d+) BAD\)"))
                {
                    string rule = r.Groups[1].Value;
                    var ex = Regex.Match(result, @"^\s*" + Regex.Escape(rule) + @" = ([^\[\n]*)", RegexOptions.Multiline);
                    Report.Add(R.FAIL, "Web rule " + rule, r.Groups[3].Value + " of " + r.Groups[2].Value + " calls differ from the old code" + (ex.Success ? " (e.g. " + ex.Groups[1].Value.Trim() + ")" : ""));
                }
            // store/feature self-checks the Web self-test ran (Events, LongMemoryMentions, Witness...): each failing part as its own line
            int ei = result.IndexOf("\n  Errors:");
            if (ei >= 0)
            {
                foreach (string raw in result.Substring(ei + 10).TrimStart('\r', '\n').Split('\n'))
                {
                    if (!raw.StartsWith("    ")) break;
                    string l = raw.Trim(); int b = l.LastIndexOf(" ["); if (b > 0) l = l.Substring(0, b);
                    string u = l.ToUpperInvariant();
                    int colon = l.IndexOf(": ");
                    string what = colon > 0 ? l.Substring(0, colon) : l;
                    if (u.Contains(" BAD") || u.Contains(" FAIL") || u.Contains("ERROR") || u.Contains("EXCEPTION")) Report.Add(R.FAIL, "Web self-test check " + what, colon > 0 ? l.Substring(colon + 2) : l);
                    else Report.Add(R.INFO, "Web self-test check " + what, "all parts ok, listed under Errors only because it doesn't return a bare \"ok\"");
                }
            }
            var tw = Regex.Match(result, @"Tone wiring RESULT:[^\n]*");
            if (tw.Success) Report.Add(tw.Value.Contains("NO TONE EFFECT") ? R.WARN : R.PASS, "Web self-test tone wiring", tw.Value);
            Report.Extra.AppendLine("==== WEB SELF-TEST REPORT (from CM) ====");
            Report.Extra.AppendLine(result);
        }

        // ---------------- Portraits (Dynamic Portraits link) ----------------
        IEnumerator Portraits()
        {
            Type dp = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                try { dp = asm.GetType("DynamicPortraits.DynamicPortraitsMain", false); if (dp != null) break; } catch { }
            if (dp == null) { Report.Add(R.SKIP, "Dynamic Portraits", "not loaded: CM must work without it (live talk still checks the portrait panel)"); yield break; }
            foreach (string m in new[] { "FrameName", "SetMood", "ClearMood", "PlayReaction", "SetLower" })
            {
                string mm = m;
                Report.Check("DP API " + m, () => dp.GetMethod(mm, BindingFlags.Static | BindingFlags.Public) != null ? "present" : "FAIL DynamicPortraitsMain." + mm + " missing (CM calls it)");
            }
            // CM's Harmony patch on DP's mood is applied on the first talk: checked under "Infrastructure (talk open)".
            yield return null;
        }
    }
}
