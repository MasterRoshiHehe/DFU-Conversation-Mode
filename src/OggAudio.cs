// Conversation Mode - OGG Vorbis sounds (v0.99.44, user 12-23: A.S.S. saves its sounds as OGG, the minigame music is OGG).
// Unity 2019.4 cannot turn OGG bytes into a clip, so the bytes (a .bytes TextAsset) are decoded with NVorbis
// (MIT, source in NVorbis/, built into this dll) into PCM on a worker thread, then become a clip on the main thread
// with AudioClip.Create, the same proven path as the WAV barks (no bundle AudioClip is ever loaded during a talk).

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;

namespace ConversationMode
{
    /// <summary>Decoded sound: interleaved samples.</summary>
    internal class Pcm
    {
        public float[] Data;
        public int Channels, Rate, Frames;
    }

    internal static class OggAudio
    {
        // a longer file is cut here (memory: 20 minutes of 48 kHz stereo is ~460 MB of floats)
        const int MaxSeconds = 15 * 60;

        /// <summary>"OggS" at the start: an OGG file (WAV files start with "RIFF").</summary>
        public static bool IsOgg(byte[] b)
        {
            return b != null && b.Length >= 4 && b[0] == 'O' && b[1] == 'g' && b[2] == 'g' && b[3] == 'S';
        }

        /// <summary>Decodes a whole OGG Vorbis file. Pure managed code: safe on any thread. null + error on failure.</summary>
        public static Pcm Decode(byte[] bytes, out string error)
        {
            error = null;
            try
            {
                using (var r = new NVorbis.VorbisReader(new MemoryStream(bytes, false), true))
                {
                    int ch = r.Channels, rate = r.SampleRate;
                    if (ch < 1 || ch > 8 || rate < 1000 || rate > 192000) { error = "unsupported format (" + ch + " ch, " + rate + " Hz)"; return null; }
                    long max = (long)MaxSeconds * rate * ch;
                    var chunks = new List<float[]>();
                    int block = 16384 * ch, total = 0;
                    while (total < max)
                    {
                        var buf = new float[block];
                        int n = r.ReadSamples(buf, 0, block);
                        if (n <= 0) break;
                        n -= n % ch;
                        if (n < block) Array.Resize(ref buf, n);
                        chunks.Add(buf);
                        total += n;
                        if (n < block && r.IsEndOfStream) break;
                    }
                    if (total == 0) { error = "no audio in the file"; return null; }
                    var all = new float[total];
                    int at = 0;
                    foreach (float[] c in chunks) { Array.Copy(c, 0, all, at, c.Length); at += c.Length; }
                    return new Pcm { Data = all, Channels = ch, Rate = rate, Frames = total / ch };
                }
            }
            catch (Exception e) { error = Ring.Why(e); return null; }
        }

        /// <summary>A clip from decoded samples. Main thread only.</summary>
        public static AudioClip Clip(string name, Pcm p)
        {
            if (p == null || p.Frames <= 0) return null;
            AudioClip a = AudioClip.Create(name, p.Frames, p.Channels, p.Rate, false);
            // in blocks, like the WAV clips
            int block = 32768 * p.Channels, samples = p.Frames * p.Channels;
            var data = new float[Mathf.Min(block, samples)];
            for (int done = 0; done < samples; )
            {
                int n = Mathf.Min(block, samples - done);
                if (n != data.Length) data = new float[n];
                Array.Copy(p.Data, done, data, 0, n);
                a.SetData(data, done / p.Channels);
                done += n;
            }
            return a;
        }

        /// <summary>A decode running on a worker thread.</summary>
        public class Job
        {
            public string Name;
            public Pcm Result;
            public string Error;
            Thread thread;
            public bool Done { get { return thread == null || !thread.IsAlive; } }

            public static Job Start(string name, byte[] bytes)
            {
                var j = new Job { Name = name };
                j.thread = new Thread(() => { string err; j.Result = Decode(bytes, out err); j.Error = err; });
                j.thread.IsBackground = true;
                j.thread.Name = "CM ogg " + name;
                try { j.thread.Start(); }
                catch (Exception e) { j.thread = null; string err; j.Result = Decode(bytes, out err); j.Error = err ?? (e.Message + " (decoded on the main thread)"); }
                return j;
            }

            /// <summary>Waits for the decode (blocks only if it is still running) and makes the clip (main thread).</summary>
            public AudioClip Finish()
            {
                if (thread != null) thread.Join();
                if (Result == null)
                {
                    Debug.LogWarning("[ConversationMode] OGG '" + Name + "' not decoded: " + (Error ?? "unknown error"));
                    return null;
                }
                AudioClip a = Clip(Name, Result);
                Result = null;   // the samples now live in the clip
                return a;
            }
        }

        /// <summary>A long OGG (music) played through a short looping clip that is refilled just ahead of the play head
        /// (v0.99.47: replaces the 0.99.44 PCMReader stream, which played silence in game). Decoding runs on the main
        /// thread a little each frame (~4 ms per second of 44.1 kHz stereo), memory holds the compressed bytes and a
        /// 4-second clip. The track loops. Call Pump every frame while it plays.</summary>
        public class Ring : IDisposable
        {
            const float RingSeconds = 4f, LeadSeconds = 2f;
            static bool checkedOnce;   // session only (a decoder check, nothing of a save)
            NVorbis.VorbisReader reader;
            public AudioClip Clip;
            public string Name;
            public int Channels, Rate;
            int ringFrames, lastTime, wraps;
            long written;
            float[] chunk;
            public int Reads, Loops;
            public float Peak;          // loudest sample decoded so far (log check)
            public string Error;        // first decode error (log check)

            public static Ring Open(string name, byte[] bytes)
            {
                // v0.99.50: the first music of a session checks the decoder on the tiny embedded OGG and logs the result, so a
                // decoder that fails in game shows in the log by name (0.99.48 failed silently on every read)
                if (!checkedOnce) { checkedOnce = true; string t = TestRun(); Debug.Log("[ConversationMode] OGG decoder check: " + t + "."); }
                var r = new Ring { Name = name };
                r.reader = new NVorbis.VorbisReader(new MemoryStream(bytes, false), true);
                r.Channels = r.reader.Channels; r.Rate = r.reader.SampleRate;
                if (r.Channels < 1 || r.Channels > 8 || r.Rate < 1000) { string m = "unsupported OGG (" + r.Channels + " ch, " + r.Rate + " Hz)"; r.Dispose(); throw new Exception(m); }
                r.ringFrames = Mathf.CeilToInt(RingSeconds * r.Rate);
                r.chunk = new float[4096 * r.Channels];
                r.Clip = AudioClip.Create(name, r.ringFrames, r.Channels, r.Rate, false);
                r.Clip.SetData(new float[r.ringFrames * r.Channels], 0);
                return r;
            }

            /// <summary>Fills the clip up to LeadSeconds ahead of the source's play head (source may be null before Play).</summary>
            public void Pump(AudioSource src)
            {
                if (reader == null || Clip == null) return;
                long play = 0;
                if (src != null && src.clip == Clip)
                {
                    int t = src.timeSamples;
                    if (t < lastTime) wraps++;
                    lastTime = t;
                    play = (long)wraps * ringFrames + t;
                }
                if (written < play) written = play;   // a long hitch: skip what was missed instead of replaying it
                long want = play + (long)(LeadSeconds * Rate);
                int guard = 64;
                while (written < want && guard-- > 0)
                {
                    int at = (int)(written % ringFrames);
                    int frames = (int)Math.Min(Math.Min(want - written, ringFrames - at), chunk.Length / Channels);
                    int got = Fill(chunk, frames);
                    if (got <= 0) break;
                    float[] data = got * Channels == chunk.Length ? chunk : Sub(chunk, got * Channels);
                    Clip.SetData(data, at);
                    written += got;
                }
            }

            // v0.99.50: the exception with the first line of its stack, so a failure in game names where it happened
            internal static string Why(Exception e)
            {
                string st = e.StackTrace ?? "";
                int nl = st.IndexOf('\n');
                return e.GetType().Name + ": " + e.Message + (st.Length > 0 ? " (" + (nl > 0 ? st.Substring(0, nl) : st).Trim() + ")" : "");
            }

            static float[] Sub(float[] a, int n) { var b = new float[n]; Array.Copy(a, b, n); return b; }

            /// <summary>Decodes up to 'frames' frames into buf (interleaved), starting the track over at its end. No Unity calls.</summary>
            internal int Fill(float[] buf, int frames)
            {
                int need = frames * Channels, done = 0, empty = 0;
                while (done < need && empty < 2)
                {
                    int n = 0;
                    try { n = reader.ReadSamples(buf, done, need - done); }
                    catch (Exception e) { if (Error == null) Error = Why(e); n = 0; }
                    n -= n % Channels;
                    if (n <= 0)
                    {
                        empty++;
                        try { reader.SamplePosition = 0; Loops++; } catch (Exception e) { if (Error == null) Error = Why(e); break; }
                        continue;
                    }
                    empty = 0;
                    for (int i = done; i < done + n; i++) { float v = buf[i] < 0 ? -buf[i] : buf[i]; if (v > Peak) Peak = v; }
                    done += n; Reads++;
                }
                return done / Channels;
            }

            public void Dispose()
            {
                if (reader != null) { try { reader.Dispose(); } catch { } reader = null; }
                if (Clip != null) { try { UnityEngine.Object.Destroy(Clip); } catch { } Clip = null; }
            }

            // test hook (no Unity calls)
            internal static Ring TestOpen(byte[] bytes) { var r = new Ring(); r.reader = new NVorbis.VorbisReader(new MemoryStream(bytes, false), true); r.Channels = r.reader.Channels; r.Rate = r.reader.SampleRate; return r; }
        }

        // ---- self-check (no Unity calls): decodes a tiny embedded OGG (0.1 s, 8 kHz mono, made with ffmpeg/libvorbis) ----
        const string TinyOgg = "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pZTSQQghhFJK6SCEEEIppXQQQgihlFIKAAAqcAAACLBRZHOCkaBCQ1YCAHkAAIAxSjknJaVGKcYgpBRboxRjEFJqrWIMQkqtxVgxBiGl1mLsIKTUWoy1dhBSai3GWkNKrcVYa84hpdZirDXX1FqMtebce2otxlpzzrkAANwFBwCwAxtFNicYCSo0ZCUAkAcAQCCkFGOMOYeUYowx55xDSjHGmHPOKcYYc8455xRjjDnnnHOMMeecc845xphzzjnnnHPOOeegg5A555xz0EHonHPOOQghdM455xyEEAoAACpwAAAIsFFkc4KRoEJDVgIA4QAAgDGUUkoppZRSSqijlFJKKaWUUgIhpZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoplVJKKaWUUkoppZRSSimlACDfCgcA/wcbZ1hJOiscDS40ZCUAEA4AABjDGISMOSclpYYxCKV0TkpJJTWMQSilcxJSSimD0FpqpaTSUkoZhJRiCyGVlFoKpbRWaymptZRSKCnFGktKqaXWMuckpJJaS622mDkHpaTWWmqtxRBCSrG11lJrsXVSUkmttdZabS2klFprLcbWYmwlpZZaa6nF1lpMqbUWW0stxtZiS63F2GKLMcYaCwDgbnAAgEiwcYaVpLPC0eBCQ1YCACEBAAQySjnnnIMQQgghUoox56CDEEIIIURKMeacgxBCCCGEjDHnIIQQQgihlJAx5hyEEEIIIYRSOucghFBKCaWUUkrnHIQQQgillFJKCSGEEEIopZRSSikhhBBKKaWUUkopJYQQQiillFJKKaWEEEIopZRSSimllBBCKKWUUkoppZQSQgihlFJKKaWUUkIIpZRSSimllFJKKCGEUkoppZRSSgkllFJKKaWUUkopIZRSSimllFJKKaUAAIADBwCAACPoJKPKImw04cIDEAAAAAIAAkwAgQGCglEIAoQRCAAAAAAACAD4AABICoCIiGjmDA4QEhQWGBocHiAiJAAAAAAAAAAAAAAAAARPZ2dTAAQgAwAAAAAAAN0ySJ4CAAAAqk1xaQUdEBAbF5qZmZHrDewrAKgAoqKGaZjGxnPBNE3vuq7rfp4CppmZs5NXALAFAAAAAIhwCaKZmXXlFQAoAAAAAICwUgCilZnt5A2sAwAVACgXDct/fwCv73i2WsOfmxaGzJMAn1YLgAqAfHiJYermtiF1ztytAA==";

        internal static string TestRun()
        {
            List<string> bad = SelfTest(Convert.FromBase64String(TinyOgg));
            return bad.Count == 0 ? "ok" : string.Join(", ", bad.ToArray());
        }

        internal static List<string> SelfTest(byte[] sample)
        {
            var bad = new List<string>();
            if (!IsOgg(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0 })) bad.Add("IsOgg OggS");
            if (IsOgg(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' })) bad.Add("IsOgg RIFF");
            if (IsOgg(null) || IsOgg(new byte[2])) bad.Add("IsOgg short");
            string err;
            if (Decode(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 1, 2, 3 }, out err) != null || err == null) bad.Add("garbage decoded");
            if (sample != null)
            {
                // ring reading (music): same samples as the full decode, and the track starts over at its end
                try
                {
                    Pcm full = Decode(sample, out err);
                    Ring st = Ring.TestOpen(sample);
                    int ch = Math.Max(1, st.Channels);
                    var a = new float[400 * ch];
                    int got = st.Fill(a, 400);
                    bool same = full != null && got == 400;
                    for (int i = 0; same && i < 400 * ch; i++) if (Math.Abs(a[i] - full.Data[i]) > 1e-4f) same = false;
                    if (!same) bad.Add("ring read differs");
                    var longer = new float[full != null ? (full.Frames + 300) * ch : 1];
                    int got2 = full != null ? st.Fill(longer, full.Frames + 300) : 0;
                    if (full != null && (got2 != full.Frames + 300 || st.Loops < 1)) bad.Add("ring did not loop (" + got2 + ", loops " + st.Loops + ")");
                    if (st.Error != null) bad.Add("ring error " + st.Error);
                    st.Dispose();
                }
                catch (Exception e) { bad.Add("ring: " + e.Message); }
                Pcm p = Decode(sample, out err);
                if (p == null) bad.Add("sample: " + err);
                else if (p.Frames < 700 || p.Frames > 900 || p.Channels != 1 || p.Rate != 8000 || p.Data.Length != p.Frames * p.Channels) bad.Add("sample size " + p.Frames + "/" + p.Channels + "/" + p.Rate);
            }
            return bad;
        }
    }
}
