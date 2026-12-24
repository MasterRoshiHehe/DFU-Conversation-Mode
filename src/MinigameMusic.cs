// Conversation Mode - minigame music (v0.99.44, user 12-23 23:19: "Cocktails and Lobsters" by Alexander Nakarada,
// royalty free, credited in the README / mod description, for the Peek and Touch minigames, SD/HD copies, a music on/off
// setting; 23:25: own SD/HD choice for music). Plays while the Peek moment runs or the open hand (Touch) is out, never with a child, never under an A.S.S.
// scene (scenes have their own music). Fades in and out; the game's music is MUTED while it plays (v0.99.45, user 23:30,
// GameMusicMute) and comes back once it has faded out.
// Files: CMMusic_Minigame.bytes (OGG, HD) and CMMusic_Minigame_SD.bytes (OGG, make_sd recipe: low-pass 4.5 kHz, mono,
// 11025 Hz, 8-bit quantised), played through OggAudio.Ring (v0.99.48: a 4 s looping clip refilled ahead of the play head
// on the main thread; the 0.99.44 PCMReader stream played silence in game).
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
        const float MgFadeOut = 1.2f;   // v0.99.51 (user 12-24 01:51): no fade-in (starts at once); out = the cross-fade with the game's music

        AudioSource mgSource;
        OggAudio.Ring mgStream;
        float mgCheckAt = -1f;   // v0.99.47: one log line about the playback a few seconds after it starts
        bool mgStreamSD, mgFailed;
        float mgVol;   // 0..1 of the music volume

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
                    if (mgSource.clip != mgStream.Clip) { mgSource.clip = mgStream.Clip; mgStream.Pump(null); mgSource.Play(); mgCheckAt = Time.unscaledTime + 3f; }
                    else mgSource.UnPause();
                    if (HiddenLog) Debug.Log("[ConversationMode] Minigame music: on (" + game + ", " + (mgStreamSD ? "SD" : "HD") + ").");
                }
                mgVol = 1f;   // v0.99.51: "not fade in, but be played instantly"
            }
            else mgVol = Mathf.Max(0f, mgVol - dt / MgFadeOut);
            float master = 1f;
            try { master = DaggerfallUnity.Settings.MusicVolume; } catch { }
            if (mgSource != null) mgSource.volume = mgVol * master;
            if (mgStream != null && mgSource != null && mgSource.isPlaying) mgStream.Pump(mgSource);   // v0.99.47 refill ahead of the play head
            if (mgCheckAt > 0f && Time.unscaledTime >= mgCheckAt && mgStream != null && mgSource != null)
            {
                mgCheckAt = -1f;
                Debug.Log(string.Format("[ConversationMode] Minigame music check: playing {0}, time {1:0.0} s, volume {2:0.00} (music volume {3:0.00}), decoded {4} block(s), peak {5:0.000}{6}.",
                    mgSource.isPlaying, mgSource.time, mgSource.volume, master, mgStream.Reads, mgStream.Peak, mgStream.Error != null ? ", error " + mgStream.Error : ""));
            }
            if (mgVol <= 0f && game == null && mgSource != null && mgSource.isPlaying)
                mgSource.Pause();   // resumes where it was the next time a minigame starts in this talk
            // v0.99.45: the game's music is silent while ours plays. v0.99.51: it fades out quickly as ours starts, and when the
            // minigame ends it comes back over MgFadeOut while ours fades out over the same time (cross-fade)
            GameMusicMute.Hold("minigame", game != null && mgSource != null && mgSource.isPlaying, MgFadeOut);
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
                mgStream = OggAudio.Ring.Open(MinigameMusicAsset + (sd ? "_SD" : ""), b);
                mgStreamSD = SoundStyle.MusicSD;
                if (mgSource == null)
                {
                    GameObject go = new GameObject("ConversationMode minigame music");
                    DontDestroyOnLoad(go);
                    mgSource = go.AddComponent<AudioSource>();
                    mgSource.spatialBlend = 0f; mgSource.playOnAwake = false; mgSource.ignoreListenerPause = true; mgSource.loop = true;
                }
                mgSource.volume = 0f;
                Debug.Log("[ConversationMode] Minigame music ready (" + (sd ? "SD" : "HD") + ", " + mgStream.Rate + " Hz, " + mgStream.Channels + " ch, refilled ring).");
            }
            catch (Exception e) { mgFailed = true; Debug.LogWarning("[ConversationMode] Minigame music not loaded: " + e.Message); MinigameMusicClose(false); }
        }

        // talk end (or a failure): stop, free the stream, give the game its music back
        void MinigameMusicClose(bool talkEnd)
        {
            try { if (mgSource != null) { mgSource.Stop(); mgSource.clip = null; } } catch { }
            if (mgStream != null) { mgStream.Dispose(); mgStream = null; }
            mgVol = 0f;
            GameMusicMute.Hold("minigame", false);
            if (talkEnd) mgFailed = false;   // try again in the next talk
        }

        // self-check (no Unity objects): which minigame counts, and the asset names
        internal static string MinigameMusicTestRun()
        {
            var bad = new List<string>();
            if (MinigameMusicAsset != "CMMusic_Minigame") bad.Add("asset name");
            if (MgFadeOut <= 0f) bad.Add("fades");
            return bad.Count == 0 ? "ok" : string.Join(", ", bad.ToArray());
        }
    }
}
