// v0.82.0 creature voice profiles (user go 2026-12-21 02:46, spec research/creature-voice-spec.md FINAL BRIEF).
// A creature-race NPC (NpcTags "Race:<Key>", CreatureRace) gets a voice profile from Web.txt [First:VoiceProfile]
// (Choice = the creature key). The profile's tables shape CM's own voice source only (race barks and the click fallback
// share VoiceClick.Source()); no other game sound is touched:
//   [First:VoicePitchMode] Multiply | Absolute, [Sum:VoicePitch] (multiplier on the normal pitch, or the absolute pitch that
//   ignores name bank / race / gender / age; own number Click = 1 for the click fallback, whose source sound is high),
//   [Sum:VoiceVolume], [Sum:VoiceCadence] (gap between barks/clicks), [First:VoiceReverb] (a Unity AudioReverbPreset name
//   or Off) + [Sum:VoiceReverbMix] (0..1), [Sum:VoiceEcho] (delay ms, 0 = off) + [Sum:VoiceEchoDecay] + [Sum:VoiceEchoWet],
//   [Sum:VoiceDistortion] 0..1, [Sum:VoiceLowPass] (cutoff Hz, 0 = off), [Sum:VoiceChorus] 0..1, [Sum:VoicePhaser] 0..1
//   (own all-pass phaser in OnAudioFilterRead; if it can't be added, the chorus stands in).
// Filters are switched off again when the talk ends (Social.TalkEnd) or for an NPC without a profile.
// Setting Immersive > CreatureVoices (ON). Vampire is tag-only (hidden race) and has no profile.
using System;
using UnityEngine;

namespace ConversationMode
{
    public static class CreatureVoice
    {
        public static bool Enabled = true;   // Immersive > CreatureVoices

        public class Profile
        {
            public string Name = "None";
            public bool Absolute;
            public float Pitch = 1f, ClickPitch = 1f, Volume = 1f, Cadence = 1f;
            public string Reverb = "Off";
            public float ReverbMix = 1f, Echo, EchoDecay = 0.4f, EchoWet = 0.3f, Distortion, LowPass, Chorus, Phaser;
            public float Tail;   // v0.86.7: seconds the reverb/echo keep ringing after the last bark (and past the talk's end)
            public bool Rings { get { return Echo > 0f || Chorus > 0f || Phaser > 0f || (Reverb != "Off" && ReverbMix > 0f); } }
        }

        // v0.86.7 (user 2026-12-21: effects seemed cut off by the next bark): Unity runs an AudioSource's filter chain only
        // while the source plays something, so between barks (and when the last bark ends) the reverb/echo tail stopped dead
        // and the next bark restarted it from nothing. While a ringing profile is on, the voice source plays a silent loop so
        // the filters never stop; when the talk ends the filters stay on for the profile's Tail, then the loop stops.
        static AudioClip silence;
        static float tailUntil = -1f;
        static AudioClip Silence()
        {
            if (silence != null) return silence;
            int n = 4410;
            silence = AudioClip.Create("CMVoiceSilence", n, 1, 44100, false);
            silence.SetData(new float[n], 0);
            return silence;
        }
        static void KeepAlive(AudioSource s, bool on)
        {
            if (s == null) return;
            bool ours = s.clip != null && s.clip == silence;
            if (on)
            {
                if (ours && s.isPlaying) return;
                s.clip = Silence(); s.loop = true; s.volume = 1f; s.Play();
            }
            else if (ours)
            {
                s.Stop(); s.loop = false; s.clip = null;
            }
        }
        // From LateUpdate every frame (cheap when no tail is pending): ends a talk's tail once it has rung out.
        public static void TickTail()
        {
            if (tailUntil < 0f || Time.unscaledTime < tailUntil) return;
            tailUntil = -1f;
            if (appliedFor != null) return;   // a new talk took the source over
            try { SetFilters(null, null); } catch { }
        }

        static string appliedFor;     // NPC key the filters are set for
        static Profile current;        // null = no profile (plain voice)
        static GameObject filtersOn;   // the source object that carries our filters
        static AudioLowPassFilter low;
        static AudioDistortionFilter dist;
        static VoicePhaser phaser;
        static AudioChorusFilter chorus;
        static AudioEchoFilter echo;
        static AudioReverbFilter reverb;
        static bool phaserFailed;

        internal static string KeyFor(SocialContext c)
        {
            if (c == null) return null;
            string k = null;
            try { k = CreatureRace.KeyOf(c.RaceShown ?? AboutTalk.RaceDisplay(c.Race)); } catch { }
            if (k == null && c.NpcTags != null) { try { k = CreatureRace.KeyFromTags(c.NpcTags); } catch { } }
            return k != null && !CreatureRace.IsHidden(k) ? k : null;
        }

        // The profile a creature key gets (null = none). Pure Web reads, also used by the self-test.
        internal static Profile Build(SocialContext c, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            string w = Web.FirstWord("VoiceProfile", c, "None", null, -1, key);
            if (string.IsNullOrEmpty(w) || w == "None") return null;
            var p = new Profile { Name = w };
            p.Absolute = Web.FirstWord("VoicePitchMode", c, "Multiply", null, -1, w) == "Absolute";
            var click = new System.Collections.Generic.Dictionary<string, float> { { "Click", 1f } };
            var bark = new System.Collections.Generic.Dictionary<string, float> { { "Click", 0f } };
            p.Pitch = Mathf.Clamp(Web.Sum("VoicePitch", c, 1f, Web.NoBuiltIn, bark, null, -1, w), 0.2f, 2f);
            p.ClickPitch = Mathf.Clamp(Web.Sum("VoicePitch", c, 1f, Web.NoBuiltIn, click, null, -1, w), 0.1f, 2f);
            p.Volume = Mathf.Clamp(Web.Sum("VoiceVolume", c, 1f, Web.NoBuiltIn, null, -1, w), 0f, 2f);
            p.Cadence = Mathf.Clamp(Web.Sum("VoiceCadence", c, 1f, Web.NoBuiltIn, null, -1, w), 0.5f, 2f);
            p.Reverb = Web.FirstWord("VoiceReverb", c, "Off", null, -1, w) ?? "Off";
            p.ReverbMix = Mathf.Clamp01(Web.Sum("VoiceReverbMix", c, 1f, Web.NoBuiltIn, null, -1, w));
            p.Echo = Mathf.Clamp(Web.Sum("VoiceEcho", c, 0f, Web.NoBuiltIn, null, -1, w), 0f, 2000f);
            p.EchoDecay = Mathf.Clamp01(Web.Sum("VoiceEchoDecay", c, 0.4f, Web.NoBuiltIn, null, -1, w));
            p.EchoWet = Mathf.Clamp01(Web.Sum("VoiceEchoWet", c, 0.3f, Web.NoBuiltIn, null, -1, w));
            p.Distortion = Mathf.Clamp01(Web.Sum("VoiceDistortion", c, 0f, Web.NoBuiltIn, null, -1, w));
            p.LowPass = Mathf.Clamp(Web.Sum("VoiceLowPass", c, 0f, Web.NoBuiltIn, null, -1, w), 0f, 22000f);
            p.Chorus = Mathf.Clamp01(Web.Sum("VoiceChorus", c, 0f, Web.NoBuiltIn, null, -1, w));
            p.Phaser = Mathf.Clamp01(Web.Sum("VoicePhaser", c, 0f, Web.NoBuiltIn, null, -1, w));
            p.Tail = Mathf.Clamp(Web.Sum("VoiceTail", c, 0f, Web.NoBuiltIn, null, -1, w), 0f, 8f);
            return p;
        }

        // Called before each bark/click: the profile for this NPC (null = plain voice), filters set once per NPC.
        public static Profile For(SocialContext c, AudioSource s)
        {
            string who = c != null && c.Npc != null ? c.Npc.Key : null;
            if (!Enabled || who == null) { if (appliedFor != null) Clear(); return null; }
            if (who == appliedFor) { if (current != null && current.Rings) KeepAlive(s, true); return current; }
            appliedFor = who;
            tailUntil = -1f;
            current = null;
            try { current = Build(c, KeyFor(c)); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Creature voice: profile failed: " + e.Message); }
            try { SetFilters(s, current); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Creature voice: filters failed: " + e.Message); }
            if (current != null) Debug.Log("[ConversationMode] Creature voice: profile " + current.Name + " for " + who + ".");
            return current;
        }

        // Pitch for a bark (normal = the pitch the race voice code worked out, melody = this letter's intonation share).
        public static float BarkPitch(Profile p, float normal, float melody)
        {
            if (p == null) return normal;
            return p.Absolute ? p.Pitch * melody : normal * p.Pitch;
        }
        public static float ClickPitch(Profile p, float npcPitch)
        {
            if (p == null) return npcPitch;
            return p.Absolute ? p.ClickPitch : npcPitch * p.ClickPitch;
        }

        // Talk ended: a ringing profile keeps its filters (and the silent loop) for its Tail, then TickTail switches them off.
        public static void Clear()
        {
            Profile was = current;
            appliedFor = null;
            current = null;
            if (was != null && was.Rings && was.Tail > 0f && filtersOn != null) { tailUntil = Time.unscaledTime + was.Tail; return; }
            tailUntil = -1f;
            try { SetFilters(null, null); } catch { }
        }

        static void Ensure(AudioSource s)
        {
            if (s == null || filtersOn == s.gameObject) return;
            GameObject go = s.gameObject;
            filtersOn = go;
            // chain order = component order: low-pass, distortion, phaser, chorus, echo, reverb
            low = go.GetComponent<AudioLowPassFilter>() ?? go.AddComponent<AudioLowPassFilter>();
            dist = go.GetComponent<AudioDistortionFilter>() ?? go.AddComponent<AudioDistortionFilter>();
            if (!phaserFailed)
            {
                try { phaser = go.GetComponent<VoicePhaser>() ?? go.AddComponent<VoicePhaser>(); }
                catch (Exception e) { phaserFailed = true; phaser = null; Debug.LogWarning("[ConversationMode] Creature voice: phaser not available, chorus instead: " + e.Message); }
                if (phaser == null) phaserFailed = true;
            }
            chorus = go.GetComponent<AudioChorusFilter>() ?? go.AddComponent<AudioChorusFilter>();
            echo = go.GetComponent<AudioEchoFilter>() ?? go.AddComponent<AudioEchoFilter>();
            reverb = go.GetComponent<AudioReverbFilter>() ?? go.AddComponent<AudioReverbFilter>();
            low.enabled = dist.enabled = chorus.enabled = echo.enabled = reverb.enabled = false;
            if (phaser != null) phaser.enabled = false;
        }

        static void SetFilters(AudioSource s, Profile p)
        {
            if (p == null)
            {
                if (filtersOn == null) return;
                if (low != null) low.enabled = false;
                if (dist != null) dist.enabled = false;
                if (phaser != null) phaser.enabled = false;
                if (chorus != null) chorus.enabled = false;
                if (echo != null) echo.enabled = false;
                if (reverb != null) reverb.enabled = false;
                try { KeepAlive(filtersOn.GetComponent<AudioSource>(), false); } catch { }
                return;
            }
            Ensure(s);
            if (filtersOn == null) return;
            low.enabled = p.LowPass > 0f;
            if (low.enabled) { low.cutoffFrequency = p.LowPass; low.lowpassResonanceQ = 1f; }
            dist.enabled = p.Distortion > 0f;
            if (dist.enabled) dist.distortionLevel = p.Distortion;
            float chorusAmt = p.Chorus;
            if (p.Phaser > 0f && phaser == null) chorusAmt = Mathf.Max(chorusAmt, p.Phaser * 0.6f);   // fallback (user: chorus if the phaser fails)
            if (phaser != null) { phaser.Depth = p.Phaser; phaser.enabled = p.Phaser > 0f; }
            chorus.enabled = chorusAmt > 0f;
            if (chorus.enabled)
            {
                chorus.dryMix = 1f;
                chorus.wetMix1 = chorusAmt; chorus.wetMix2 = chorusAmt; chorus.wetMix3 = chorusAmt * 0.5f;
                chorus.delay = 40f; chorus.rate = 0.8f; chorus.depth = 0.03f + 0.07f * chorusAmt;
            }
            echo.enabled = p.Echo > 0f;
            if (echo.enabled) { echo.delay = p.Echo; echo.decayRatio = p.EchoDecay; echo.wetMix = p.EchoWet; echo.dryMix = 1f; }
            AudioReverbPreset rp;
            bool rv = TryPreset(p.Reverb, out rp) && p.ReverbMix > 0f;
            reverb.enabled = rv;
            if (rv)
            {
                reverb.reverbPreset = rp;
                if (p.ReverbMix < 1f)
                {
                    // softer than the preset: lower the reverb and reflection levels (mB) by the mix
                    float mb = 2000f * Mathf.Log10(Mathf.Max(0.01f, p.ReverbMix));
                    reverb.room = Mathf.Clamp(reverb.room + mb, -10000f, 0f);
                    reverb.reverbLevel = Mathf.Clamp(reverb.reverbLevel + mb, -10000f, 2000f);
                    reverb.reflectionsLevel = Mathf.Clamp(reverb.reflectionsLevel + mb, -10000f, 1000f);
                }
            }
            KeepAlive(s, p.Rings);
        }

        internal static bool TryPreset(string word, out AudioReverbPreset rp)
        {
            rp = AudioReverbPreset.Off;
            if (string.IsNullOrEmpty(word) || word == "Off" || word == "None") return false;
            try { rp = (AudioReverbPreset)Enum.Parse(typeof(AudioReverbPreset), word, true); }
            catch { return false; }
            return rp != AudioReverbPreset.Off && rp != AudioReverbPreset.User;
        }

        // Self-test: every profile in range, every profile reachable from a listed creature key, presets valid, phaser maths sane.
        public static string TestRun(SocialContext c)
        {
            var seen = new System.Collections.Generic.HashSet<string>();
            int profiles = 0;
            foreach (var kv in CreatureRace.All)
            {
                Profile p;
                try { p = Build(c, kv.Key); } catch (Exception e) { return "profile for " + kv.Key + " threw " + e.Message; }
                if (p == null) continue;
                profiles++;
                seen.Add(p.Name);
                if (p.Volume <= 0f) return kv.Key + ": volume 0";
                if (p.Reverb != "Off") { AudioReverbPreset rp; if (!TryPreset(p.Reverb, out rp)) return kv.Key + ": unknown reverb preset " + p.Reverb; }
                if (p.Absolute && (p.Pitch < 0.5f || p.Pitch > 2f)) return kv.Key + ": absolute pitch " + p.Pitch + " outside 0.5..2";
                if (BarkPitch(p, 1f, 1f) <= 0f || ClickPitch(p, 0.5f) <= 0f) return kv.Key + ": pitch <= 0";
            }
            foreach (string must in new[] { "Giant", "Ghost", "Goblin", "Spriggan", "FlameAtronach", "DaedraSeductress" })
                if (Build(c, must) == null) return "no profile for " + must;
            Profile g = Build(c, "Giant");
            if (!g.Absolute || Mathf.Abs(g.Pitch - 0.5f) > 0.001f || g.LowPass <= 0f) return "Giant is not absolute 0.5 + low-pass";
            if (Mathf.Abs(BarkPitch(g, 1.3f, 1f) - BarkPitch(g, 0.8f, 1f)) > 0.001f) return "Giant pitch still follows the normal pitch";
            Profile gob = Build(c, "Goblin");
            if (gob.Absolute || BarkPitch(gob, 1f, 1f) <= 1.05f) return "Goblin not raised over its normal pitch";
            if (Build(c, "FlameAtronach").Phaser <= 0f) return "Flame Atronach has no phaser";
            if (Build(c, "Vampire") != null) return "Vampire has a voice profile";
            if (Build(c, "Dremora") != null) return "Dremora has a profile (user: waits)";
            foreach (string must in new[] { "Ghost", "FlameAtronach", "DaedraSeductress", "Spriggan" })
            {
                Profile r = Build(c, must);
                if (!r.Rings) return must + ": no reverb/echo/chorus/phaser (user: effects must be noticeable)";
                if (r.Tail <= 0f) return must + ": no tail time (VoiceTail)";
            }
            if (Build(c, "Ghost").Echo <= 0f || Build(c, "Ghost").EchoWet < 0.4f) return "Ghost echo too faint";
            string ph = VoicePhaser.SelfTest();
            if (ph != "ok") return "phaser: " + ph;
            return "ok";
        }
    }

    // A small phaser: 6 first-order all-pass stages per channel whose break frequency is swept by a slow sine, mixed with the
    // dry signal (notches move through the sound). Runs on the audio thread; Depth 0..1 = mix and feedback.
    public class VoicePhaser : MonoBehaviour
    {
        public volatile float Depth;
        const int Stages = 6;
        float[,] z = new float[8, Stages];
        float[] fb = new float[8];
        double phase;
        int rate = 44100;

        void Awake() { try { rate = AudioSettings.outputSampleRate; } catch { } }

        void OnAudioFilterRead(float[] data, int channels)
        {
            float d = Depth;
            if (d <= 0f || channels <= 0) return;
            Process(data, channels, d, rate, ref phase, z, fb);
        }

        internal static void Process(float[] data, int channels, float d, int rate, ref double phase, float[,] z, float[] fb)
        {
            if (channels > 8) channels = 8;
            double step = 2.0 * Math.PI * 0.45 / Math.Max(8000, rate);   // 0.45 Hz sweep
            float feedback = 0.2f + 0.3f * d, mix = 0.5f * d;
            for (int i = 0; i + channels - 1 < data.Length; i += channels)
            {
                double lfo = 0.5 + 0.5 * Math.Sin(phase);
                phase += step;
                if (phase > 2.0 * Math.PI) phase -= 2.0 * Math.PI;
                double f = 300.0 + 2700.0 * lfo;                               // 300 .. 3000 Hz
                double t = Math.Tan(Math.PI * f / Math.Max(8000, rate));
                float a = (float)((t - 1.0) / (t + 1.0));
                for (int ch = 0; ch < channels; ch++)
                {
                    float x = data[i + ch];
                    float y = x + fb[ch] * feedback;
                    for (int s = 0; s < Stages; s++)
                    {
                        float o = a * y + z[ch, s];
                        z[ch, s] = y - a * o;
                        y = o;
                    }
                    if (float.IsNaN(y) || float.IsInfinity(y)) { y = 0f; for (int s = 0; s < Stages; s++) z[ch, s] = 0f; }
                    fb[ch] = Mathf.Clamp(y, -1f, 1f);
                    data[i + ch] = x * (1f - mix) + y * mix;
                }
            }
        }

        internal static string SelfTest()
        {
            var buf = new float[2 * 4410];
            for (int i = 0; i < buf.Length; i += 2) { float v = Mathf.Sin(i * 0.05f) * 0.8f; buf[i] = v; buf[i + 1] = v; }
            double ph = 0; var z = new float[8, Stages]; var fb = new float[8];
            Process(buf, 2, 1f, 44100, ref ph, z, fb);
            float peak = 0f;
            foreach (float v in buf) { if (float.IsNaN(v) || float.IsInfinity(v)) return "NaN"; peak = Mathf.Max(peak, Mathf.Abs(v)); }
            if (peak > 2f) return "unstable (peak " + peak.ToString("0.00") + ")";
            if (peak < 0.05f) return "silent";
            return "ok";
        }
    }
}
