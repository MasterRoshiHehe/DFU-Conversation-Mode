// CM Auto Test: result collection, captured log errors, performance numbers and the report file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CMAutoTest
{
    public enum R { PASS, FAIL, WARN, SKIP, INFO }

    public class Result
    {
        public string Section, Name, Detail; public R Status; public double Ms;
    }

    public static class Report
    {
        public static readonly List<Result> Results = new List<Result>();
        public static readonly List<string> NotCovered = new List<string>();
        public static readonly StringBuilder Extra = new StringBuilder();
        public static readonly StringBuilder Coverage = new StringBuilder();   // per-system coverage table (top of the report)
        public static readonly List<string> Popups = new List<string>();       // popups the test closed itself   // long blocks (WebSelfTest report, row trees)
        public static string Section = "Setup";
        public static string Step = "";                                     // shown next to captured log errors
        public static DateTime Started;
        static readonly Dictionary<R, int> counts = new Dictionary<R, int>();

        public static void Reset()
        {
            Results.Clear(); NotCovered.Clear(); Extra.Length = 0; Coverage.Length = 0; Popups.Clear(); counts.Clear(); logs.Clear(); logOrder.Clear();
            stageMs.Clear(); slowFrames.Clear(); frames = 0; frameSum = 0; Section = "Setup"; Step = ""; Started = DateTime.Now;
        }

        public static void Add(R status, string name, string detail = null, double ms = -1)
        {
            Results.Add(new Result { Section = Section, Name = name, Detail = detail, Status = status, Ms = ms });
            int n; counts.TryGetValue(status, out n); counts[status] = n + 1;
        }

        public static int Count(R s) { int n; return counts.TryGetValue(s, out n) ? n : 0; }

        // Runs a check: a returned string starting "FAIL"/"WARN"/"SKIP"/"INFO" sets that status, anything else is PASS
        // with the string as detail. A missing CM member is a SKIP (that CM build does not have it), any other exception a FAIL.
        public static void Check(string name, Func<string> f)
        {
            Step = Section + " / " + name;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string r; R st;
            try
            {
                r = f() ?? "";
                st = r.StartsWith("FAIL") ? R.FAIL : r.StartsWith("WARN") ? R.WARN : r.StartsWith("SKIP") ? R.SKIP : r.StartsWith("INFO") ? R.INFO : R.PASS;
                if (st != R.PASS) r = r.Substring(4).TrimStart(':', ' ');
            }
            catch (MissingMemberException e) { st = R.SKIP; r = "not in this CM build: " + e.Message; }
            catch (Exception e) { st = R.FAIL; r = "exception " + e.GetType().Name + ": " + e.Message + " @ " + FirstFrames(e.StackTrace, 2); }
            Add(st, name, r, sw.Elapsed.TotalMilliseconds);
        }

        public static string FirstFrames(string stack, int n)
        {
            if (string.IsNullOrEmpty(stack)) return "";
            var lines = stack.Split('\n');
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length && i < n; i++) sb.Append(i > 0 ? " | " : "").Append(lines[i].Trim());
            return sb.ToString();
        }

        // ---------------- Log capture (errors, exceptions and CM warnings while the test runs) ----------------
        class LogEntry { public string Type, Text, Stack, FirstStep; public int Count; }
        static readonly Dictionary<string, LogEntry> logs = new Dictionary<string, LogEntry>();
        static readonly List<string> logOrder = new List<string>();
        static readonly object logLock = new object();
        public static bool Capturing;

        // 0.8.2: CM 0.77.18 logs "Second chances: <how> won on <Kind> also lifts the greeting refusal." (plain Log line)
        public static int RefusalLiftLines;
        public static void OnLog(string text, string stack, LogType type)
        {
            if (!Capturing) return;
            if (text != null && text.Contains("also lifts the greeting refusal")) System.Threading.Interlocked.Increment(ref RefusalLiftLines);
            bool cm = text != null && text.Contains("[ConversationMode]");
            if (type == LogType.Log) return;
            if (type == LogType.Warning && !cm && !(text != null && text.Contains("Failed to load asset"))) return;
            if (text != null && text.StartsWith("[CMAutoTest]")) return;
            string key = type + "|" + (text ?? "");
            if (key.Length > 400) key = key.Substring(0, 400);
            lock (logLock)
            {
                LogEntry e;
                if (!logs.TryGetValue(key, out e))
                {
                    if (logs.Count >= 300) return;
                    e = new LogEntry { Type = type.ToString(), Text = text, Stack = FirstFrames(stack, 4), FirstStep = Step };
                    logs[key] = e; logOrder.Add(key);
                }
                e.Count++;
            }
        }

        public static int ErrorCount
        {
            get { lock (logLock) { int n = 0; foreach (var e in logs.Values) if (e.Type != "Warning") n += e.Count; return n; } }
        }

        // ---------------- Performance ----------------
        static readonly Dictionary<string, double> stageMs = new Dictionary<string, double>();
        static readonly List<KeyValuePair<double, string>> slowFrames = new List<KeyValuePair<double, string>>();
        static int frames; static double frameSum;
        public static void Busy(string stage, double ms) { double v; stageMs.TryGetValue(stage, out v); stageMs[stage] = v + ms; }
        public static void Frame(double ms)
        {
            frames++; frameSum += ms;
            if (ms < 50) return;
            slowFrames.Add(new KeyValuePair<double, string>(ms, Step));
            if (slowFrames.Count > 60) { slowFrames.Sort((a, b) => b.Key.CompareTo(a.Key)); slowFrames.RemoveRange(30, slowFrames.Count - 30); }
        }

        // ---------------- Writing ----------------
        public static string Write(string header, string footer, out string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine(header);
            sb.AppendLine();
            sb.AppendLine("SUMMARY: " + Count(R.PASS) + " pass, " + Count(R.FAIL) + " fail, " + Count(R.WARN) + " warn, " + Count(R.SKIP) + " skipped, "
                + ErrorCount + " error/exception log line(s) during the test.");
            sb.AppendLine("Status meaning: PASS works as planned; FAIL broken or not as planned; WARN works but looks wrong or risky; SKIP not tested here (reason given); INFO numbers only.");
            sb.AppendLine();
            if (Coverage.Length > 0) { sb.Append(Coverage); sb.AppendLine(); }
            var bad = Results.FindAll(r => r.Status == R.FAIL);
            if (bad.Count > 0)
            {
                sb.AppendLine("==== FAILURES (" + bad.Count + ") ====");
                foreach (var r in bad) Line(sb, r, true);
                sb.AppendLine();
            }
            var warn = Results.FindAll(r => r.Status == R.WARN);
            if (warn.Count > 0)
            {
                sb.AppendLine("==== WARNINGS (" + warn.Count + ") ====");
                foreach (var r in warn) Line(sb, r, true);
                sb.AppendLine();
            }
            string sec = null;
            foreach (var r in Results)
            {
                if (r.Section != sec) { sec = r.Section; sb.AppendLine(); sb.AppendLine("==== " + sec + " ===="); }
                Line(sb, r, false);
            }
            sb.AppendLine();
            lock (logLock)
            {
                sb.AppendLine("==== LOG ERRORS / EXCEPTIONS / CM WARNINGS DURING THE TEST (" + logs.Count + " distinct) ====");
                if (logs.Count == 0) sb.AppendLine("none");
                foreach (string k in logOrder)
                {
                    var e = logs[k];
                    sb.AppendLine("[" + e.Type + " x" + e.Count + "] " + OneLine(e.Text, 500));
                    sb.AppendLine("    first seen at: " + e.FirstStep + (string.IsNullOrEmpty(e.Stack) ? "" : "  stack: " + e.Stack));
                }
            }
            sb.AppendLine();
            sb.AppendLine("==== PERFORMANCE ====");
            sb.AppendLine("Frames while the test ran: " + frames + ", average " + (frames > 0 ? (frameSum / frames).ToString("0.0") : "-") + " ms.");
            var st = new List<KeyValuePair<string, double>>(stageMs);
            st.Sort((a, b) => b.Value.CompareTo(a.Value));
            foreach (var kv in st) sb.AppendLine("  busy " + kv.Value.ToString("0").PadLeft(7) + " ms  " + kv.Key);
            slowFrames.Sort((a, b) => b.Key.CompareTo(a.Key));
            sb.AppendLine("Slowest frames (>= 50 ms), with the step that ran:");
            if (slowFrames.Count == 0) sb.AppendLine("  none");
            for (int i = 0; i < slowFrames.Count && i < 25; i++) sb.AppendLine("  " + slowFrames[i].Key.ToString("0").PadLeft(6) + " ms  " + slowFrames[i].Value);
            if (Extra.Length > 0) { sb.AppendLine(); sb.Append(Extra); }
            sb.AppendLine();
            sb.AppendLine("==== POPUPS THE TEST CLOSED (quests, encounters, other mods) ====");
            if (Popups.Count == 0) sb.AppendLine("none");
            foreach (string s2 in Popups) sb.AppendLine("- " + s2);
            sb.AppendLine();
            sb.AppendLine("==== NOT COVERED BY THIS RUN ====");
            foreach (string s in NotCovered) sb.AppendLine("- " + s);
            sb.AppendLine();
            sb.AppendLine(footer);

            string text = sb.ToString();
            string dir = Application.persistentDataPath;
            path = Path.Combine(dir, "CM-AutoTest-" + Started.ToString("yyyyMMdd-HHmmss") + ".txt");
            try
            {
                File.WriteAllText(path, text, Encoding.UTF8);
                File.WriteAllText(Path.Combine(dir, "CM-AutoTest-latest.txt"), text, Encoding.UTF8);
            }
            catch (Exception e) { Debug.LogError("[CMAutoTest] could not write the report: " + e.Message); path = null; }
            return text;
        }

        static void Line(StringBuilder sb, Result r, bool withSection)
        {
            sb.Append("[").Append(r.Status).Append("] ");
            if (withSection) sb.Append(r.Section).Append(" / ");
            sb.Append(r.Name);
            if (!string.IsNullOrEmpty(r.Detail)) sb.Append(": ").Append(OneLine(r.Detail, 1200));
            if (r.Ms >= 0) sb.Append("  (").Append(r.Ms.ToString(r.Ms < 10 ? "0.00" : "0")).Append(" ms)");
            sb.AppendLine();
        }

        public static string OneLine(string s, int max)
        {
            if (s == null) return "";
            s = s.Replace("\r", "").Replace("\n", " | ");
            return s.Length > max ? s.Substring(0, max) + "..." : s;
        }
    }
}
