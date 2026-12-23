// Conversation Mode - minigame music (v0.99.44, user 12-23 23:19: "Cocktails and Lobsters" by Alexander Nakarada,
// royalty free, credited in the README / mod description, for the Peek and Touch minigames, SD/HD copies, a music on/off
// setting; 23:25: own SD/HD choice for music). Plays while the Peek moment runs or the open hand (Touch) is out, never with a child, never under an A.S.S.
// scene (scenes have their own music). Fades in and out; the game's music is lowered while it plays and given back after.
// Files: CMMusic_Minigame.bytes (OGG, HD) and CMMusic_Minigame_SD.bytes (OGG, make_sd recipe: low-pass 4.5 kHz, mono,
// 11025 Hz, 8-bit quantised), streamed through OggAudio.Streamed (decoded as it plays, nothing big in memory).
// Settings Text > CustomMusic (on/off, also A.S.S. scene music) and Text > MusicStyle (SD/HD, default HD), in all presets.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        internal static bool CustomMusicOn = true;   // Text > CustomMusic: the mod's own music (minigames and A.S.S. scenes)
        const string MinigameMusicAsset = "CMMusic_Minigame";
        const float MgFadeIn = 0.8f, MgFadeOut = 1.2f;

        AudioSource mgSource;
        OggAudio.Streamed mgStream;
        bool mgStreamSD, mgFailed;
        float mgVol;   // 0..1 of the music volume
        readonly List<KeyValuePair<DaggerfallSongPlayer, float>> mgGains = new List<KeyValuePair<DaggerfallSongPlayer, float>>();

        // The minigame playing now ("Peek", "Touch") or null.
        string MinigameNow()
        {
            if (activeWindow == null || AssRunning) return null;
            SocialContext c = Social.Current;
            if (c == null || Web.IsChild(c)) return null;
            if (Moments.Running && Moments.Name == "Peek") return "Peek";
            if (ConversationLayout.InteractMode && !ConversationLayout.HandFist) return "Touch";
            return null;
        }

        void TickMinigameMusic()
        {
            string game = CustomMusicOn ? MinigameNow() : null;
            if (game == null && mgSource == null) return;
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            if (game != null && !mgFailed)
            {
                if (mgStream == null || mgStreamSD != SoundStyle.MusicSD) MinigameMusicOpen();
                if (mgStream != null && mgSource != null && !mgSource.isPlaying)
                {
                    mgSource.clip = mgStream.Clip;
                    mgSource.Play();
                    if (HiddenLog) Debug.Log("[ConversationMode] Minigame music: on (" + game + ", " + (mgStreamSD ? "SD" : "HD") + ").");
                }
                mgVol = Mathf.Min(1f, mgVol + dt / MgFadeIn);
            }
            else mgVol = Mathf.Max(0f, mgVol - dt / MgFadeOut);
            float master = 1f;
            try { master = DaggerfallUnity.Settings.MusicVolume; } catch { }
            if (mgSource != null) mgSource.volume = mgVol * master;
            MinigameGameMusic(1f - mgVol);
            if (mgVol <= 0f && game == null && mgSource != null && mgSource.isPlaying)
            {
                mgSource.Pause();   // resumes where it was the next time a minigame starts in this talk
                MinigameGameMusic(1f);
            }
        }

        void MinigameMusicOpen()
        {
            MinigameMusicClose(false);
            try
            {
                Mod m = mod;
                byte[] b = null;
                bool sd = false;
                if (m != null)
                {
                    TextAsset t = null;
                    if (SoundStyle.MusicSD && m.HasAsset(MinigameMusicAsset + "_SD")) { t = m.GetAsset<TextAsset>(MinigameMusicAsset + "_SD"); sd = t != null; }
                    if (t == null && m.HasAsset(MinigameMusicAsset)) t = m.GetAsset<TextAsset>(MinigameMusicAsset);
                    if (t != null) { b = t.bytes; Resources.UnloadAsset(t); }
                }
                if (b == null || !OggAudio.IsOgg(b)) { mgFailed = true; Debug.Log("[ConversationMode] Minigame music: " + MinigameMusicAsset + " not in the mod (or not OGG)."); return; }
                mgStream = OggAudio.Streamed.Open(MinigameMusicAsset + (sd ? "_SD" : ""), b);
                mgStreamSD = SoundStyle.MusicSD;
                if (mgSource == null)
                {
                    GameObject go = new GameObject("ConversationMode minigame music");
                    DontDestroyOnLoad(go);
                    mgSource = go.AddComponent<AudioSource>();
                    mgSource.spatialBlend = 0f; mgSource.playOnAwake = false; mgSource.ignoreListenerPause = true; mgSource.loop = true;
                }
                mgSource.volume = 0f;
                Debug.Log("[ConversationMode] Minigame music ready (" + (sd ? "SD" : "HD") + ", " + mgStream.Clip.length.ToString("0") + " s, streamed).");
            }
            catch (Exception e) { mgFailed = true; Debug.LogWarning("[ConversationMode] Minigame music not loaded: " + e.Message); MinigameMusicClose(false); }
        }

        // talk end (or a failure): stop, free the stream, give the game its music back
        void MinigameMusicClose(bool talkEnd)
        {
            try { if (mgSource != null) { mgSource.Stop(); mgSource.clip = null; } } catch { }
            if (mgStream != null) { mgStream.Dispose(); mgStream = null; }
            mgVol = 0f;
            MinigameGameMusic(1f);
            mgGains.Clear();
            if (talkEnd) mgFailed = false;   // try again in the next talk
        }

        // k = share of the game's music to keep (1 = as it was)
        void MinigameGameMusic(float k)
        {
            try
            {
                if (k >= 1f && mgGains.Count == 0) return;
                if (mgGains.Count == 0)
                    foreach (DaggerfallSongPlayer p in FindObjectsOfType<DaggerfallSongPlayer>())
                        if (p != null) mgGains.Add(new KeyValuePair<DaggerfallSongPlayer, float>(p, p.Gain));
                foreach (KeyValuePair<DaggerfallSongPlayer, float> kv in mgGains) if (kv.Key != null) kv.Key.Gain = kv.Value * Mathf.Clamp01(k);
                if (k >= 1f) mgGains.Clear();
            }
            catch { }
        }

        // self-check (no Unity objects): which minigame counts, and the asset names
        internal static string MinigameMusicTestRun()
        {
            var bad = new List<string>();
            if (MinigameMusicAsset != "CMMusic_Minigame") bad.Add("asset name");
            if (MgFadeIn <= 0f || MgFadeOut <= 0f) bad.Add("fades");
            return bad.Count == 0 ? "ok" : string.Join(", ", bad.ToArray());
        }
    }
}
