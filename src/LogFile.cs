// Own log file (v0.77.0, user 2026-12-20: "Own log file: it writes to its own file that can be turned on and off
// live, without touching Player.log."; idea from Sprite Sound Framework - Reverberated's SpriteSoundLog).
//
// Setting General > OwnLogFile (OFF by default, like the tester log: testers' Player.log files keep CM's lines
// unless they turn it on). While on, every Unity log line that starts with "[ConversationMode]" (CM's normal
// lines, tester log lines, freeze-watch lines) goes to CM-log.txt instead of Player.log. Warnings, errors and
// exceptions go to BOTH files, so a tester's Player.log still shows anything that went wrong.
//   - File: next to Player.log (Application.persistentDataPath), the same folder as CM-freeze-watch.txt.
//   - The first time it is turned on in a game session, the last session's file is kept as CM-log-prev.txt and a
//     fresh file starts; turning it off and on again in the same session appends ("resumed").
//   - It is a filter in front of Unity's log handler; every other mod's line passes through untouched. If another
//     mod replaces the handler after us, CM's lines simply stay in Player.log.
//   - A disk error turns the file off for the session (one warning) and lines go to Player.log again.
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ConversationMode
{
    public static class LogFile
    {
        const string Prefix = "[ConversationMode]";
        const string FileName = "CM-log.txt", PrevName = "CM-log-prev.txt";

        sealed class Filter : ILogHandler
        {
            public ILogHandler Next;
            public void LogFormat(LogType type, Object context, string format, params object[] args)
            {
                if (Enabled && !failed && args != null && args.Length == 1 && format == "{0}")
                {
                    string s = args[0] as string;
                    if (s != null && s.StartsWith(Prefix, StringComparison.Ordinal) && Write(type, s) && type == LogType.Log)
                        return;   // plain lines only in our file; warnings and errors also reach Player.log
                }
                Next.LogFormat(type, context, format, args);
            }
            public void LogException(Exception exception, Object context) { Next.LogException(exception, context); }
        }

        static readonly object Gate = new object();
        static Filter filter;
        static StreamWriter writer;
        static bool rotated, failed;
        public static bool Enabled { get; private set; }
        public static string Path { get; private set; }

        public static void SetEnabled(bool on)
        {
            lock (Gate)
            {
                if (on == Enabled) return;
                if (!on)
                {
                    Write(LogType.Log, Prefix + " Own log file turned off; lines go to Player.log again.");
                    Enabled = false;
                    Close();
                    Debug.Log(Prefix + " Own log file off.");
                    return;
                }
                failed = false;
                if (!Open()) return;
                if (filter == null)
                {
                    filter = new Filter { Next = Debug.unityLogger.logHandler };
                    Debug.unityLogger.logHandler = filter;
                    Application.quitting += () => { lock (Gate) { Enabled = false; Close(); } };
                }
                else if (Debug.unityLogger.logHandler != filter)
                {
                    // another mod put its own handler in front since: chain behind it again (never drop theirs)
                    filter.Next = Debug.unityLogger.logHandler;
                    Debug.unityLogger.logHandler = filter;
                }
                Enabled = true;
                Debug.Log(Prefix + " Own log file on: CM's lines now go to " + Path + " (warnings and errors also stay in Player.log).");
            }
        }

        static bool Open()
        {
            try
            {
                string folder = Application.persistentDataPath;
                Path = System.IO.Path.Combine(folder, FileName);
                string prev = System.IO.Path.Combine(folder, PrevName);
                var stream = new FileStream(Path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                bool resumed = rotated;
                try
                {
                    if (!rotated && stream.Length > 0)
                        using (var backup = new FileStream(prev, FileMode.Create, FileAccess.Write, FileShare.Read))
                            stream.CopyTo(backup);
                    if (rotated) stream.Position = stream.Length;
                    else { stream.Position = 0; stream.SetLength(0); }
                    rotated = true;
                    writer = new StreamWriter(stream, new UTF8Encoding(false));
                    stream = null;   // the writer owns it now
                    writer.AutoFlush = true;
                    writer.WriteLine((resumed ? "# CM log resumed (same session) " : "# CM log session opened ")
                        + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                }
                finally { if (stream != null) stream.Dispose(); }
                return true;
            }
            catch (Exception ex)
            {
                failed = true;
                Close();
                Debug.LogWarning(Prefix + " Own log file can't be written (" + ex.Message + "); CM's lines stay in Player.log.");
                return false;
            }
        }

        static bool Write(LogType type, string line)
        {
            lock (Gate)
            {
                if (writer == null || failed) return false;
                try
                {
                    string level = type == LogType.Log ? "" : type == LogType.Warning ? "WARN " : "ERROR ";
                    writer.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + level + line);
                    return true;
                }
                catch (Exception)
                {
                    failed = true;
                    Close();
                    return false;   // the caller passes the line on to Player.log
                }
            }
        }

        static void Close()
        {
            StreamWriter w = writer;
            writer = null;
            if (w != null) { try { w.Dispose(); } catch { } }
        }

        // Self-test: when on, the file is open.
        public static string TestRun()
        {
            if (!Enabled) return "ok";
            return writer != null ? "ok" : "FAIL on but no file open";
        }
    }
}
