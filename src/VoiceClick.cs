// Voice clicks (v0.31.0, user 2026-12-17): a stand-in for voice acting. While an NPC line types out, the
// user's ClickSound (bundled as CMVoiceClick.wav, trimmed) plays on the letters, pitched per NPC: deeper for men,
// higher for women (the source is already high, so men go well below 1). The pitch comes from the same seed as
// the NPC's name and speech rhythm (Social.NpcKey) and is stored in the NPC's social record (save data), so an
// NPC keeps its voice. Settings Text > VoiceClicks, Text > VoiceVolume.
using System;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;

namespace ConversationMode
{
    public static class VoiceClick
    {
        public static bool Enabled = true;     // Text > Voice != Off
        public static int Mode = 2;            // v0.45.0 Text > Voice: 0 Off, 1 Generic (clicks), 2 Race specific (barks, clicks where a race has none)
        public static float Volume = 0.6f;     // Text > VoiceVolume
        internal static DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod;

        const float MinInterval = 0.055f;      // at most ~18 clicks a second
        static AudioClip clip;
        static bool loaded;
        static AudioSource source;
        static string lastText;
        static int lastCount;
        static float lastClickAt;
        static string pitchFor;
        static float pitch = 1f;
        static int clickIndex;

        // v0.31.3 (user): speech-like melody on top of the NPC's pitch.
        //  - a slow wobble (smooth noise along the clicks, per NPC) of about +-7%, plus +-2% jitter per click;
        //  - declination: a sentence starts a little high and drifts down (+4% .. -4%);
        //  - questions: over the last few letters before a '?' the pitch climbs up to +28%;
        //  - statements fall a little at the end, exclamations sit a bit higher.
        // Rhubarb shapes: A closed (P B M), B teeth (most consonants, ee), C open (e, a), D wide (ah, ar, I),
        // E rounded (o, er), F puckered (oo, w, u), G f/v, H l.
        static float ShapePitch(char shape)
        {
            switch (shape)
            {
                case 'A': return 0.94f;
                case 'B': return 1.00f;
                case 'C': return 1.04f;
                case 'D': return 1.07f;
                case 'E': return 0.97f;
                case 'F': return 0.93f;
                case 'G': return 0.98f;
                case 'H': return 1.02f;
                default: return 1f;
            }
        }

        internal static float ShapeVolume(char shape)
        {
            switch (shape)
            {
                case 'A': return 0.7f;
                case 'B': case 'G': return 0.85f;
                case 'H': return 0.9f;
                default: return 1f;   // vowels
            }
        }

        internal static float Intonation(string text, int at, string who)
        {
            float seed = (SpeechVoice.Hash("melody|" + who) % 1000) * 0.37f;
            float wobble = (Mathf.PerlinNoise(seed, clickIndex * 0.33f) - 0.5f) * 0.14f;
            float jitter = UnityEngine.Random.Range(-0.02f, 0.02f);
            float shape = 0f;
            if (text != null && at >= 0 && at < text.Length)
            {
                int start = at, end = at;
                while (start > 0 && ".!?".IndexOf(text[start - 1]) < 0) start--;
                while (end < text.Length && ".!?".IndexOf(text[end]) < 0) end++;
                char stop = end < text.Length ? text[end] : '.';
                float f = end > start ? (at - start) / (float)(end - start) : 0f;
                shape = 0.04f - 0.08f * f;   // declination
                int lettersLeft = 0;
                for (int i = at + 1; i < end; i++) if (char.IsLetterOrDigit(text[i])) lettersLeft++;
                const int Tail = 5;
                if (stop == '?')
                {
                    if (lettersLeft < Tail) shape = 0.28f * (1f - lettersLeft / (float)Tail) + 0.02f;
                }
                else if (stop == '!')
                    shape += 0.08f;
                else if (lettersLeft < 3)
                    shape -= 0.05f;
            }
            return Mathf.Clamp(1f + shape + wobble + jitter, 0.6f, 1.5f);
        }

        static AudioClip clipSD;   // v1.0 Text > SoundStyle: CMVoiceClick_SD (Daggerfall-style copy)
        static AudioClip Clip()
        {
            if (loaded) return SoundStyle.Pick(clip, clipSD);
            loaded = true;
            try { clip = mod != null ? mod.GetAsset<AudioClip>("CMVoiceClick") : null; } catch { clip = null; }
            if (clip == null) Debug.LogWarning("[ConversationMode] Voice clicks: CMVoiceClick not loaded.");
            clipSD = SoundStyle.LoadSD(mod, "CMVoiceClick");
            return SoundStyle.Pick(clip, clipSD);
        }

        internal static AudioSource Source()
        {
            if (source != null) return source;
            GameObject go = new GameObject("ConversationMode VoiceClick");
            UnityEngine.Object.DontDestroyOnLoad(go);
            source = go.AddComponent<AudioSource>();
            source.spatialBlend = 0f;
            source.playOnAwake = false;
            source.ignoreListenerPause = true;
            source.ignoreListenerVolume = false;
            return source;
        }

        // v0.31.3 (user: more diverse): male 0.20-0.82 (v0.31.4), female 0.72-1.18, unknown 0.55-1.0 (the source sound is
        // already high). VoiceV marks pitches stored with this range (older saved ones are rolled again).
        const int VoiceVersion = 3;
        public static float PitchFor(SocialContext c)
        {
            if (c != null && c.Npc != null && c.Npc.VoicePitch > 0f && c.Npc.VoiceV == VoiceVersion) return c.Npc.VoicePitch;
            string key = null;
            try { key = Social.NpcKey(TalkManager.Instance); } catch { }
            uint h = SpeechVoice.Hash("voice|" + (key ?? "?"));
            float r = (h % 10000) / 10000f;
            int g = c != null ? c.Gender : -1;
            float p = g == (int)Genders.Male ? Mathf.Lerp(0.20f, 0.82f, r)
                    : g == (int)Genders.Female ? Mathf.Lerp(0.72f, 1.18f, r)
                    : Mathf.Lerp(0.55f, 1.0f, r);
            if (c != null && c.Npc != null) { c.Npc.VoicePitch = p; c.Npc.VoiceV = VoiceVersion; }   // remembered with the NPC (saved with the social data)
            return p;
        }

        // From the main update while a conversation is open.
        public static void Tick()
        {
            TypedLabel sub = ConversationLayout.Subtitle;
            if (!Enabled || !TypedLabel.TypingOn || sub == null || !sub.Enabled || !sub.Typing || sub.Codes == null)
            {
                if (sub == null || !sub.Typing) { lastText = null; lastCount = 0; }
                return;
            }
            string text = sub.CodesText;
            int n = sub.RevealedNow;
            if (!ReferenceEquals(text, lastText)) { lastText = text; lastCount = 0; }
            if (n <= lastCount) return;
            bool letter = false;
            int at = -1;
            for (int i = lastCount; i < n && i < text.Length; i++)
                if (char.IsLetterOrDigit(text[i])) { letter = true; at = i; }
            lastCount = n;
            if (!letter) return;
            float now = Time.unscaledTime;
            if (now - lastClickAt < MinInterval) return;
            SocialContext c = Social.Current;
            if (Mode == 2 && RaceBarks.Tick(c, text, at, now)) return;   // v0.45.0: race voice barks
            AudioClip a = Clip();
            if (a == null) return;
            CreatureVoice.Profile prof = CreatureVoice.For(c, Source());   // v0.82.0 creature voice profile on the click fallback too
            if (prof != null && now - lastClickAt < MinInterval * prof.Cadence) return;
            string who = c != null && c.Npc != null ? c.Npc.Key : "?";
            if (who != pitchFor) { pitchFor = who; pitch = PitchFor(c); Debug.Log("[ConversationMode] Voice clicks: pitch " + pitch.ToString("0.00") + " for " + who + "."); }
            lastClickAt = now;
            clickIndex++;
            AudioSource s = Source();
            // v0.31.5 (user): the melody follows the same letter logic as the lip-sync mouths: open vowels ring
            // higher and fuller, rounded and closed shapes lower and softer.
            char shape = MouthOverlay.ShapeAt(text, at);
            s.pitch = CreatureVoice.ClickPitch(prof, pitch) * Intonation(text, at, who) * ShapePitch(shape);
            float vol = Volume * ShapeVolume(shape) * (prof != null ? prof.Volume : 1f) * SubtitleStyle.Volume;   // v0.83.0 line style volume
            try { vol *= DaggerfallWorkshop.DaggerfallUnity.Settings.SoundVolume; } catch { }
            s.PlayOneShot(a, vol);
        }
    }
}
