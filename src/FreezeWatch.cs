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
        static Thread thread;
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

        public static void Step(string s)
        {
            step = s;
            recent[recentAt] = s;
            recentAt = (recentAt + 1) % recent.Length;
        }

        // Once per frame from the mod's LateUpdate.
        public static void Beat(bool conversationOpen)
        {
            Interlocked.Exchange(ref lastBeat, clock.ElapsedMilliseconds);
            watching = conversationOpen;
            if (thread == null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "CM freeze watch" };
                thread.Start();
            }
        }

        static void Run()
        {
            bool reported = false;
            while (true)
            {
                Thread.Sleep(1000);
                long age = clock.ElapsedMilliseconds - Interlocked.Read(ref lastBeat);
                if (age < 4000) { reported = false; continue; }
                if (reported || !watching) continue;
                reported = true;
                try
                {
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < recent.Length; i++)
                    {
                        string r = recent[(recentAt + i) % recent.Length];
                        if (r != null) sb.Append(sb.Length > 0 ? " > " : "").Append(r);
                    }
                    Debug.LogError("[ConversationMode] FREEZE WATCH: no frame for " + (age / 1000) + " s during a conversation. Stuck in: " + step + ". Last steps: " + sb);
                }
                catch { }
            }
        }
    }
}
