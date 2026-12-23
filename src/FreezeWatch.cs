// Conversation Mode v0.60.8: freeze watchdog (tester report: hard freeze with no crash handler right after a refused
// talk opened over a shop popup with a quest offer). The main thread leaves breadcrumbs (cheap string writes); a
// background thread notices when no frame has finished for 4 s while a conversation is open and writes the last
// breadcrumbs to Player.log, so the next log names the stuck step. Always on (costs nothing), memory only.
using System;
using System.Threading;
using UnityEngine;

namespace ConversationMode
{
    public static class FreezeWatch
    {
        static volatile string step = "-";
        static readonly string[] recent = new string[12];
        static int recentAt;
        static long lastBeat;
        static volatile bool watching;
        static long armedUntil;   // v0.60.9: activation (talk open, OpenTalk, greeting patch) watches before the window exists
        static Thread thread;
        static string reportPath;   // v0.60.11: cached on the main thread (Unity APIs are main-thread only)
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

        // v0.60.9 (audit): the activation frame runs before the conversation counts as open; arm the watch there.
        public static void Arm(string s)
        {
            StartTrace(s);
            Interlocked.Exchange(ref armedUntil, clock.ElapsedMilliseconds + 6000);
            watching = true;
            Step(s);
        }

        public static void Step(string s)
        {
            if (trace != null) TraceLine(s);
            step = s;
            recent[recentAt] = s;
            recentAt = (recentAt + 1) % recent.Length;
        }

        // Once per frame from the mod's LateUpdate.
        public static void Beat(bool conversationOpen)
        {
            Interlocked.Exchange(ref lastBeat, clock.ElapsedMilliseconds);
            watching = conversationOpen || clock.ElapsedMilliseconds < Interlocked.Read(ref armedUntil);
            if (thread == null)
            {
                try { reportPath = System.IO.Path.Combine(Application.persistentDataPath, "CM-freeze-watch.txt"); } catch { reportPath = null; }
                thread = new Thread(Run) { IsBackground = true, Name = "CM freeze watch" };
                thread.Start();
                // v0.60.11: name the camera being rendered, so a hang after "frame end" says whether it is in a render.
                Camera.onPreRender += c => { if (watching) Step(c == null ? "render (camera)" : CamStep(c)); };
                Camera.onPostRender += c => { if (watching) Step("render done (UI / next frame next)"); };
                Debug.Log("[ConversationMode] Freeze watch running; a stuck conversation frame is also written to " + (reportPath ?? "(no file)") + ".");
            }
        }

        // v0.92.2 perf: the breadcrumb per camera is built once per camera (was a name read + new string per render while talking)
        static readonly System.Collections.Generic.Dictionary<Camera, string> camSteps = new System.Collections.Generic.Dictionary<Camera, string>();
        static string CamStep(Camera c)
        {
            string s;
            if (camSteps.TryGetValue(c, out s)) return s;
            s = "render camera " + c.name;
            if (camSteps.Count > 64) camSteps.Clear();   // destroyed cameras: keep it small
            camSteps[c] = s;
            return s;
        }

        // v0.60.11: tester freeze #3 left no FREEZE WATCH line, so the report no longer relies on Debug.Log alone (it may
        // block or stay unflushed while the main thread hangs inside Unity). It is written straight to its own file first,
        // flushed to disk, and repeated every 10 s while the frame stays stuck, so a late kill still leaves it.
        // v0.60.12: tester freeze #4 left no watchdog report at all (the whole process stalls, the background thread
        // never gets to write). So for the first 4 s of every talk open, the main thread itself writes each breadcrumb
        // to CM-open-trace.txt (next to Player.log, overwritten per open, max 6000 lines) and flushes it to the OS
        // right away: whatever hangs, the last line in that file is the last step that started.
        static System.IO.FileStream trace;
        static long traceUntil;
        static int traceLines, traceFrames;
        static readonly System.Text.Encoding utf8 = new System.Text.UTF8Encoding(false);

        static void StartTrace(string why)
        {
            if (trace != null) { Interlocked.Exchange(ref traceUntil, clock.ElapsedMilliseconds + 4000); return; }
            try
            {
                if (reportPath == null) reportPath = System.IO.Path.Combine(Application.persistentDataPath, "CM-freeze-watch.txt");
                string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(reportPath), "CM-open-trace.txt");
                trace = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite);
                traceLines = 0; traceFrames = 0;
                traceUntil = clock.ElapsedMilliseconds + 4000;
                TraceLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " talk open trace (" + why + ")");
            }
            catch { trace = null; }
        }

        static void TraceLine(string s)
        {
            try
            {
                long now = clock.ElapsedMilliseconds;
                if (s.StartsWith("frame end", StringComparison.Ordinal)) traceFrames++;
                if (now > traceUntil || ++traceLines > 100000 || traceFrames > 3)   // v0.60.15: first 3 frames, finer steps
                {
                    var t = trace; trace = null;
                    t.Dispose();
                    return;
                }
                byte[] b = utf8.GetBytes(now + " " + s + "\n");
                trace.Write(b, 0, b.Length);
                trace.Flush();
            }
            catch { trace = null; }
        }

        static int reports;
        static void Run()
        {
            long nextReport = 0;
            while (true)
            {
                Thread.Sleep(500);
                long now = clock.ElapsedMilliseconds;
                long age = now - Interlocked.Read(ref lastBeat);
                if (age < 3000) { nextReport = 0; continue; }
                if (!watching || now < nextReport) continue;
                nextReport = now + 10000;
                string line;
                try
                {
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < recent.Length; i++)
                    {
                        string r = recent[(recentAt + i) % recent.Length];
                        if (r != null) sb.Append(sb.Length > 0 ? " > " : "").Append(r);
                    }
                    line = "[ConversationMode] FREEZE WATCH: no frame for " + (age / 1000) + " s during a conversation. Stuck in: " + step + ". Last steps: " + sb;
                    // v0.93.1: memory at the stall (a gap between reports = this thread was held too, e.g. a GC pause)
                    try { line += ". Managed heap " + (GC.GetTotalMemory(false) / 1048576) + " MB, GC count " + GC.CollectionCount(0) + "/" + GC.CollectionCount(GC.MaxGeneration) + ", watch thread report " + (++reports); } catch { }
                }
                catch { line = "[ConversationMode] FREEZE WATCH: no frame for " + (age / 1000) + " s. Stuck in: " + step; }
                if (reportPath != null)
                {
                    try
                    {
                        using (var fs = new System.IO.FileStream(reportPath, System.IO.FileMode.Append, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite, 4096, System.IO.FileOptions.WriteThrough))
                        using (var w = new System.IO.StreamWriter(fs))
                        {
                            w.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + line);
                            w.Flush();
                            fs.Flush(true);
                        }
                    }
                    catch { }
                }
                try { Debug.LogError(line); } catch { }
            }
        }
    }
}
