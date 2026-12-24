// Conversation Mode - the game's music goes silent while any of the mod's own music plays (v0.99.45, user 12-23 23:30:
// "for both the ASS music and for the other music we have just implemented and/or will implement in the future, please
// make sure that currently playing in game music is muted"). Every music feature holds a key here while its music plays.
// v0.99.51 (user 12-24 01:51: "it doesn't mute the games current music ... the in game music must fade out very quickly as
// opposed to just stopping instantly. when exiting the minigame, cross fade the minigame music and the in game music"):
//  - the user plays with the Dynamic Music mod, which destroys the vanilla song players and plays through its own
//    DynamicSongPlayer, so 0.99.45-0.99.50 found nothing to mute. Every loaded MonoBehaviour type named DaggerfallSongPlayer
//    or ending in "SongPlayer" (Dynamic Music's DynamicSongPlayer; looked up once by name, no hard dependency) counts.
//  - the song players set their AudioSource volume every frame, so volume can't be faded from here and mute can't fade.
//    A small filter (MusicGain, OnAudioFilterRead) sits on each song player's GameObject and scales what it outputs,
//    MIDI synth or imported clip alike, ramping to the target over the asked time. Hold fades the game's music out in
//    FadeOutTime; the last release fades it back in over the time the caller gives (the minigame: its own fade-out, so
//    the two cross-fade). New song players (scene change) are picked up once a second and start silent while held.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;

namespace ConversationMode
{
    internal static class GameMusicMute
    {
        public const float FadeOutTime = 0.35f;   // "very quickly"
        public const float FadeInTime = 1.2f;     // default return (A.S.S. scene end)
        static readonly HashSet<string> holders = new HashSet<string>();
        static readonly Dictionary<AudioSource, MusicGain> muted = new Dictionary<AudioSource, MusicGain>();   // song player source -> its fader
        static float nextScan;
        static List<Type> playerTypes;

        public static bool Active { get { return holders.Count > 0; } }

        /// <summary>key = the music feature ("ass", "minigame"...); on = its music plays. fadeIn = seconds the game's music takes
        /// to come back when this was the last holder (&lt;0 = FadeInTime).</summary>
        public static void Hold(string key, bool on, float fadeIn = -1f)
        {
            bool was = holders.Count > 0;
            if (on) holders.Add(key); else holders.Remove(key);
            if (holders.Count > 0 && !was)
            {
                Scan(true);
                foreach (KeyValuePair<AudioSource, MusicGain> kv in muted) if (kv.Value != null) kv.Value.FadeTo(0f, FadeOutTime);
                Debug.Log("[ConversationMode] Game music fading out (" + key + ", " + muted.Count + " song player(s)).");
            }
            else if (holders.Count == 0 && was)
            {
                float t = fadeIn < 0f ? FadeInTime : fadeIn;
                foreach (KeyValuePair<AudioSource, MusicGain> kv in muted) if (kv.Value != null) kv.Value.FadeTo(1f, t);
                Debug.Log("[ConversationMode] Game music fading back in (" + key + ", " + t.ToString("0.0") + " s).");
            }
        }

        /// <summary>Every frame (cheap): while held, looks for new song players once a second; they start silent.</summary>
        public static void Tick()
        {
            if (holders.Count == 0) return;
            if (Time.unscaledTime >= nextScan) Scan(false);
        }

        static void Scan(bool first)
        {
            nextScan = Time.unscaledTime + 1f;
            try
            {
                if (playerTypes == null) playerTypes = FindPlayerTypes();
                foreach (Type t in playerTypes)
                    foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(t))
                    {
                        Component comp = o as Component;
                        if (comp == null) continue;
                        AudioSource s = comp.GetComponent<AudioSource>();
                        if (s == null || muted.ContainsKey(s)) continue;
                        MusicGain g = s.GetComponent<MusicGain>();
                        if (g == null) g = s.gameObject.AddComponent<MusicGain>();
                        bool silent = holders.Count > 0 && !first;   // one that turns up while ours plays starts silent
                        g.Set(silent ? 0f : 1f);
                        muted[s] = g;
                    }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Game music: " + e.Message); }
        }

        // DaggerfallSongPlayer (vanilla) + any loaded MonoBehaviour named "*SongPlayer" (Dynamic Music's DynamicSongPlayer)
        static List<Type> FindPlayerTypes()
        {
            var l = new List<Type> { typeof(DaggerfallSongPlayer) };
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] ts;
                try { ts = a.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { ts = e.Types; } catch { continue; }
                if (ts == null) continue;
                foreach (Type t in ts)
                    if (t != null && t != typeof(DaggerfallSongPlayer) && t.Name.EndsWith("SongPlayer", StringComparison.Ordinal) && typeof(MonoBehaviour).IsAssignableFrom(t) && !t.IsAbstract)
                        l.Add(t);
            }
            var names = new List<string>();
            foreach (Type t in l) names.Add(t.FullName);
            Debug.Log("[ConversationMode] Game music players: " + string.Join(", ", names.ToArray()) + ".");
            return l;
        }

        /// <summary>Talk end / safety: nothing of ours holds the game's music any more (it comes back quickly).</summary>
        public static void ReleaseAll()
        {
            if (holders.Count == 0 && muted.Count == 0) return;
            holders.Clear();
            foreach (KeyValuePair<AudioSource, MusicGain> kv in muted)
                try { if (kv.Value != null) kv.Value.FadeTo(1f, 0.3f); if (kv.Key != null) kv.Key.mute = false; } catch { }   // mute: in case 0.99.45-0.99.50 left it
            muted.Clear();
        }

        internal static string TestRun()
        {
            var bad = new List<string>();
            bool before = Active;
            Hold("cm-selftest", true);
            if (!Active) bad.Add("hold did not count");
            Hold("cm-selftest", false);
            if (Active != before) bad.Add("release did not clear");
            if (!MusicGain.TestRamp()) bad.Add("gain ramp");
            return bad.Count == 0 ? "ok" : string.Join(", ", bad.ToArray());
        }
    }

    /// <summary>Scales the audio coming out of this GameObject's AudioSource (or its synth), ramping to a target gain.
    /// Runs on the audio thread; the main thread only sets the target and the ramp speed.</summary>
    public class MusicGain : MonoBehaviour
    {
        volatile float target = 1f, perSecond = 1000f;
        float cur = 1f;
        static int rate = 48000;

        void Awake() { try { rate = Mathf.Max(8000, AudioSettings.outputSampleRate); } catch { } }

        public void FadeTo(float g, float seconds) { perSecond = seconds > 0.01f ? 1f / seconds : 1000f; target = Mathf.Clamp01(g); }
        public void Set(float g) { perSecond = 1000f; target = Mathf.Clamp01(g); cur = target; }

        void OnAudioFilterRead(float[] data, int channels) { Apply(data, channels, rate); }

        void Apply(float[] data, int channels, int sampleRate)
        {
            float t = target, c = cur;
            if (c == 1f && t == 1f) return;
            if (channels < 1) channels = 1;
            float step = perSecond / sampleRate;
            for (int i = 0; i < data.Length; i += channels)
            {
                if (c < t) { c += step; if (c > t) c = t; }
                else if (c > t) { c -= step; if (c < t) c = t; }
                for (int k = 0; k < channels && i + k < data.Length; k++) data[i + k] *= c;
            }
            cur = c;
        }

        // no Unity objects: 1 -> 0 over 0.35 s at 1000 Hz is about half way at 175 samples and silent after
        internal static bool TestRamp()
        {
            var g = (MusicGain)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(MusicGain));
            g.cur = 1f; g.target = 0f; g.perSecond = 1f / 0.35f;
            var d = new float[175];
            for (int i = 0; i < d.Length; i++) d[i] = 1f;
            g.Apply(d, 1, 1000);
            bool mid = d[d.Length - 1] > 0.4f && d[d.Length - 1] < 0.6f;
            var e = new float[400];
            for (int i = 0; i < e.Length; i++) e[i] = 1f;
            g.Apply(e, 1, 1000);
            return mid && e[e.Length - 1] == 0f && g.cur == 0f;
        }
    }
}
