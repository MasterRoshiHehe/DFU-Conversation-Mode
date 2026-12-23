// Conversation Mode - the game's music is MUTED while any of the mod's own music plays (v0.99.45, user 12-23 23:30:
// "for both the ASS music and for the other music we have just implemented and/or will implement in the future, please
// make sure that currently playing in game music is muted"). Every music feature holds a key here while its music plays.
// How: DaggerfallSongPlayer.Gain only scales the MIDI synth (imported soundtracks ignore it) and its Update sets the
// AudioSource volume every frame, so the song players' AudioSources get mute = true (which Update never touches) and the
// old mute state comes back when the last key is released. New song players (scene change) are picked up once a second.

using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;

namespace ConversationMode
{
    internal static class GameMusicMute
    {
        static readonly HashSet<string> holders = new HashSet<string>();
        static readonly Dictionary<AudioSource, bool> muted = new Dictionary<AudioSource, bool>();   // source -> its mute before
        static float nextScan;

        public static bool Active { get { return holders.Count > 0; } }

        /// <summary>key = the music feature ("ass", "minigame"...); on = its music plays.</summary>
        public static void Hold(string key, bool on)
        {
            bool was = holders.Count > 0;
            if (on) holders.Add(key); else holders.Remove(key);
            if (holders.Count > 0 && !was) { nextScan = 0f; Tick(); Debug.Log("[ConversationMode] Game music muted (" + key + ")."); }
            else if (holders.Count == 0 && was) { Restore(); Debug.Log("[ConversationMode] Game music back (" + key + ")."); }
        }

        /// <summary>Every frame (cheap): while held, keeps every song player muted, scanning for new ones once a second.</summary>
        public static void Tick()
        {
            if (holders.Count == 0) return;
            float now = Time.unscaledTime;
            if (now >= nextScan)
            {
                nextScan = now + 1f;
                try
                {
                    foreach (DaggerfallSongPlayer p in Object.FindObjectsOfType<DaggerfallSongPlayer>())
                    {
                        if (p == null) continue;
                        AudioSource s = p.AudioSource;
                        if (s != null && !muted.ContainsKey(s)) muted[s] = s.mute;
                    }
                }
                catch { }
            }
            foreach (KeyValuePair<AudioSource, bool> kv in muted)
                if (kv.Key != null && !kv.Key.mute) kv.Key.mute = true;
        }

        static void Restore()
        {
            foreach (KeyValuePair<AudioSource, bool> kv in muted)
                try { if (kv.Key != null) kv.Key.mute = kv.Value; } catch { }
            muted.Clear();
        }

        /// <summary>Talk end / safety: nothing of ours holds the game's music any more.</summary>
        public static void ReleaseAll()
        {
            if (holders.Count == 0 && muted.Count == 0) return;
            holders.Clear();
            Restore();
        }

        internal static string TestRun()
        {
            var bad = new List<string>();
            bool before = Active;
            Hold("cm-selftest", true);
            if (!Active) bad.Add("hold did not count");
            Hold("cm-selftest", false);
            if (Active != before) bad.Add("release did not clear");
            return bad.Count == 0 ? "ok" : string.Join(", ", bad.ToArray());
        }
    }
}
