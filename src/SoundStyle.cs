using UnityEngine;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    // v1.0 (user 2026-12-23 "Sounds good" to pre-baked 90s copies): Text > SoundStyle SD/HD. SD plays the Daggerfall-style
    // copies of CM's own sounds (<Name>_SD.wav, Voices/CMVoiceSD_*.bytes; made by tools/cm-voices/make_sd.py: low-pass,
    // mono, 11025 Hz, 8-bit quantized, stored as 16-bit WAV). HD plays the original files. Both SFX sets load at game
    // start (tiny); barks build the active set at prewarm. A missing SD copy always falls back to the HD file.
    public static class SoundStyle
    {
        public static bool SD = true;   // default SD (Text > SoundStyle option 0)
        // v0.99.44 (user 12-23 23:25, settings cleanup): music has its own SD/HD choice (Text > MusicStyle, default HD):
        // the minigame music and A.S.S. scene music pick their "_SD" copy by this, sounds keep SoundStyle.
        public static bool MusicSD = false;

        // Loads "<name>_SD" as an AudioClip, or null when the mod has no SD copy.
        public static AudioClip LoadSD(Mod mod, string name)
        {
            if (mod == null) return null;
            try { return mod.HasAsset(name + "_SD") ? mod.GetAsset<AudioClip>(name + "_SD") : null; }
            catch (System.Exception e) { Debug.LogWarning("[ConversationMode] " + name + "_SD not loaded: " + e.Message); return null; }
        }

        // The clip to play now: the SD copy when SD is on and it exists, else the HD clip.
        public static AudioClip Pick(AudioClip hd, AudioClip sd) { return SD && sd != null ? sd : hd; }

        // Bundled asset name of a bark's SD copy (CMVoice_<...> -> CMVoiceSD_<...>).
        public static string BarkSD(string asset)
        {
            return asset != null && asset.StartsWith("CMVoice_", System.StringComparison.Ordinal) ? "CMVoiceSD_" + asset.Substring(8) : null;
        }
    }
}
