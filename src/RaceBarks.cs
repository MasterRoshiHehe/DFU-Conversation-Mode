// Race voice barks (v0.45.0, user 2026-12-17): short recorded voice sounds per race and gender, played on the words
// while a line types out (Text > Voice = Race specific). Source files: OblivionConversation\src\Voices\<Race>\
// (Fem*/Male* names, see tools/cm-voices/sync_voices.py), bundled as CMVoice_<Race>_<Female|Male|Any>_<Tag>.wav.
// A one-vowel tag (A E I O U) is used for words whose first vowel matches; otherwise variants are random with no
// immediate repeat. Every NPC keeps a small pitch offset of its own (same seed as the generic clicks); the generic
// melody (questions rise, statements fall) is applied at half strength. Races or genders without barks keep the
// generic clicks.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game.Entity;

namespace ConversationMode
{
    public static class RaceBarks
    {
        static string spanKey;
        static float spanVal = 1f;

        public static string GroupOf(string race, string gender, string tag)
        {
            string t = (tag ?? "").TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            return race + "_" + gender + "_" + t;
        }

        static float PitchSpan(SocialContext c, Bark b)
        {
            string group = GroupOf(b.Race, b.Gender, b.Tag);
            string key = (c != null && c.Npc != null ? c.Npc.Key : "?") + "|" + group;
            if (key == spanKey) return spanVal;
            spanKey = key;
            spanVal = Mathf.Clamp(Web.Sum("BarkPitchSpan", c, 0f, Web.NoBuiltIn, null, -1, group), 0f, 2f);
            return spanVal;
        }

        class Bark { public string Asset, Race, Gender, Tag, Pitch; public float Comp = float.NaN; public AudioClip Clip, ClipSD; public bool Tried, TriedSD, Raw; public string StepClip, StepPlay; }
        static List<Bark> all;
        internal static readonly Dictionary<string, int> lastPick = new Dictionary<string, int>();
        static float lastGap = 0.055f;
        static float lastAt = -1f;

        static void Load()
        {
            if (all != null) return;
            all = new List<Bark>();
            var mod = VoiceClick.mod;
            if (mod == null || mod.ModInfo == null || mod.ModInfo.Files == null) return;
            foreach (string path in mod.ModInfo.Files)
            {
                int slash = path.LastIndexOf('/');
                string file = slash >= 0 ? path.Substring(slash + 1) : path;
                if (!file.StartsWith("CMVoice_", StringComparison.Ordinal)) continue;
                // v0.67.8: barks ship as raw WAV bytes (.bytes TextAssets) and become clips in code (AudioClip.Create);
                // .wav entries (bundled AudioClips) are still read for older manifests.
                bool raw = file.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase);
                if (!raw && !file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = file.Substring(0, file.LastIndexOf('.'));
                string[] parts = stem.Split('_');
                if (parts.Length < 4) continue;
                // v0.67.31: optional 5th part = the file's "-High|Mid|Low" pitch suffix (balances age pitching); any other suffix is ignored
                string suf = parts.Length > 4 ? parts[4] : null;
                bool isPitch = suf == "High" || suf == "Mid" || suf == "Low";
                all.Add(new Bark { Asset = stem, Race = parts[1], Gender = parts[2], Tag = parts[3], Pitch = isPitch ? suf : null, Raw = raw });
            }
            Debug.Log("[ConversationMode] Voice barks: " + all.Count + " bundled.");
        }

        // v0.67.8 (crash at a Nord blacksmith, 2026-12-19: the game died natively inside VoiceClick.Tick the first time
        // her bark clip was loaded/played mid-talk): every bark clip is now built ahead, at prewarm (game load / door
        // transition, outside any talk), from the WAV bytes with AudioClip.Create, so the talk never loads audio from the
        // asset bundle. One clip per prewarm call, logged; a clip that fails stays null and that NPC gets the clicks.
        public static bool PreloadStep()
        {
            Load();
            if (all == null) return true;
            foreach (Bark b in all)
            {
                if (b.Tried && (!SoundStyle.SD || b.TriedSD)) continue;   // v1.0: build the active sound style's clip
                FreezeWatch.Step("RaceBarks preload " + b.Asset);
                ClipOf(b);
                return false;
            }
            return true;
        }

        static AudioClip FromWav(string name, byte[] w)
        {
            if (w == null || w.Length < 44 || w[0] != 'R' || w[1] != 'I' || w[2] != 'F' || w[3] != 'F') return null;
            int pos = 12, ch = 0, rate = 0, bits = 0, dataAt = -1, dataLen = 0;
            while (pos + 8 <= w.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(w, pos, 4);
                int size = BitConverter.ToInt32(w, pos + 4);
                if (size < 0 || pos + 8 + size > w.Length) size = w.Length - pos - 8;
                if (id == "fmt " && size >= 16)
                {
                    ch = BitConverter.ToInt16(w, pos + 10);
                    rate = BitConverter.ToInt32(w, pos + 12);
                    bits = BitConverter.ToInt16(w, pos + 22);
                }
                else if (id == "data") { dataAt = pos + 8; dataLen = size; }
                pos += 8 + size + (size & 1);
            }
            if (bits != 16 || ch < 1 || ch > 2 || rate < 4000 || rate > 96000 || dataAt < 0) return null;
            int frames = dataLen / (2 * ch);
            if (frames < 1) return null;
            var data = new float[frames * ch];
            for (int i = 0; i < data.Length; i++) data[i] = BitConverter.ToInt16(w, dataAt + i * 2) / 32768f;
            AudioClip a = AudioClip.Create(name, frames, ch, rate, false);
            a.SetData(data, 0);
            return a;
        }

        // NPC race -> folder race key.
        public static string RaceKey(SocialContext c)
        {
            if (c == null) return null;
            string r = !string.IsNullOrEmpty(c.RaceShown) ? c.RaceShown : AboutTalk.RaceDisplay(c.Race);
            if (CreatureRace.IsCreature(r))   // v0.78.1: a creature keeps its name bank race's voice folder ([First:VoiceRaceKey] may give its own)
            {
                r = null;
                try { if (c.Tm != null && c.Tm.StaticNPC != null) r = AboutTalk.RaceFromNameBank((int)c.Tm.StaticNPC.Data.nameBank); } catch { }
                if (r == null) r = AboutTalk.RaceDisplay(c.Race);
            }
            if (string.IsNullOrEmpty(r)) return null;
            switch (r.Replace(" ", "").ToLowerInvariant())
            {
                case "highelf": case "altmer": return "Altmer";
                case "woodelf": case "bosmer": return "Bosmer";
                case "darkelf": case "dunmer": return "Dunmer";
                case "breton": return "Breton";
                case "redguard": return "Redguard";
                case "nord": return "Nord";
                case "imperial": return "Imperial";
                case "khajiit": return "Khajiit";
                case "argonian": return "Argonian";
                case "orc": case "orsimer": return "Orc";
            }
            return null;
        }

        // v0.48.3 (user): files with "Nya" in the name are the playful Khajiit barks. Normal barks are the default;
        // Text > NyaVoices prefers the Nya ones. A race/gender with only one kind uses that kind either way.
        public static bool Nya;
        // Dormant: mixing vowel clips inside one NPC's speech (needs many files per voice). Off until the user asks.
        const bool SpliceClips = false;
        // v0.67.31 (user): clips are recorded at High / Mid / Low pitch (file name suffix). Voice choice prefers the clip whose
        // pitch suits the NPC's age (Web [Sum:BarkClipFit], Choice = <Stage>_<Pitch>, highest wins, name seed breaks ties), and
        // each clip is pulled toward Mid by [Sum:BarkClipPitch] before the age shift, so High/Mid/Low clips sound alike in range.
        static readonly Dictionary<string, Bark> fitPick = new Dictionary<string, Bark>();
        static Bark PickFor(SocialContext c, List<Bark> pool, string who)
        {
            string key = who + "|" + pool.Count;
            Bark hit;
            if (fitPick.TryGetValue(key, out hit)) return hit;
            string stage = NpcAge.Stage(c);
            float best = float.NegativeInfinity;
            var top = new List<Bark>();
            foreach (Bark b in pool)
            {
                float f = Web.Sum("BarkClipFit", c, 0f, Web.NoBuiltIn, null, -1, stage + "_" + (b.Pitch ?? "None"));
                if (f > best + 0.0001f) { best = f; top.Clear(); top.Add(b); }
                else if (Mathf.Abs(f - best) <= 0.0001f) top.Add(b);
            }
            hit = top[(int)(SpeechVoice.Hash("voice|" + who) % (uint)top.Count)];
            if (fitPick.Count > 64) fitPick.Clear();
            fitPick[key] = hit;
            return hit;
        }
        internal static void ResetPicks() { fitPick.Clear(); }
        static float ClipComp(SocialContext c, Bark b)
        {
            if (float.IsNaN(b.Comp)) b.Comp = b.Pitch == null ? 1f : Mathf.Clamp(Web.Sum("BarkClipPitch", c, 0f, Web.NoBuiltIn, null, -1, b.Pitch), 0.7f, 1.4f);
            return b.Comp;
        }

        // v0.54.0 (user): Web.txt [Sum:BarkAllowed] (Choice = clip group) > 0 = this NPC may use the clip; e.g. the Nya clips
        // only for NPCs tagged Ohmes in our NPCFR JSON ("NpcTags"). Cached per NPC and group.
        static string allowedFor;
        static readonly Dictionary<string, bool> allowed = new Dictionary<string, bool>();
        static bool Allowed(SocialContext c, Bark b)
        {
            string who = c != null && c.Npc != null ? c.Npc.Key : "?";
            if (who != allowedFor) { allowedFor = who; allowed.Clear(); }
            string group = GroupOf(b.Race, b.Gender, b.Tag);
            bool ok;
            if (!allowed.TryGetValue(group, out ok))
            {
                ok = Web.Sum("BarkAllowed", c, 0f, Web.NoBuiltIn, null, -1, group) > 0f;
                allowed[group] = ok;
            }
            return ok;
        }

        static List<Bark> For(SocialContext c)
        {
            Load();
            string race = RaceKey(c);
            if (race == null || all.Count == 0) return null;
            string g = c.Gender == (int)Genders.Female ? "Female" : c.Gender == (int)Genders.Male ? "Male" : null;
            var plain = new List<Bark>();
            // v0.60.13 (user: Ohmes clips moved to their own src\Voices\Ohmes folder): Web.txt [First:VoiceRaceKey] may give
            // an NPC another voice folder (Ohmes-style Khajiit -> Ohmes). Without clips for that folder and gender, its race's own.
            string to = null;
            try { to = Web.FirstWord("VoiceRaceKey", c, "Keep"); } catch { }
            if (!string.IsNullOrEmpty(to) && to != "Keep")
                foreach (Bark b in all)
                    if (b.Race == to && (b.Gender == "Any" || b.Gender == g) && Allowed(c, b)) plain.Add(b);
            if (plain.Count == 0)
                foreach (Bark b in all)
                    if (b.Race == race && (b.Gender == "Any" || b.Gender == g) && Allowed(c, b)) plain.Add(b);
            return plain.Count > 0 ? plain : null;   // v0.68.13: Ohmes clips are an ordinary race voice set (no Nya special case)
        }

        static AudioClip ClipOf(Bark b)
        {
            // v1.0 Text > SoundStyle SD: the bark's Daggerfall-style copy (Voices/CMVoiceSD_*.bytes), built the same way;
            // no SD copy (or it fails) -> the HD clip below.
            if (SoundStyle.SD && b.Raw)
            {
                if (!b.TriedSD)
                {
                    b.TriedSD = true;
                    string sd = SoundStyle.BarkSD(b.Asset);
                    try
                    {
                        TextAsset t = sd != null && VoiceClick.mod.HasAsset(sd) ? VoiceClick.mod.GetAsset<TextAsset>(sd) : null;
                        b.ClipSD = t != null ? FromWav(sd, t.bytes) : null;
                        if (b.ClipSD != null && (b.ClipSD.length <= 0f || b.ClipSD.length > 5f)) b.ClipSD = null;
                        if (b.ClipSD != null) Debug.Log(string.Format("[ConversationMode] Voice bark {0}: SD ready ({1:0.000} s).", sd, b.ClipSD.length));
                    }
                    catch (Exception e) { b.ClipSD = null; Debug.LogWarning("[ConversationMode] Voice bark " + sd + " not loaded: " + e.Message); }
                }
                if (b.ClipSD != null) return b.ClipSD;
            }
            if (b.Tried) return b.Clip;
            b.Tried = true;
            try
            {
                if (b.Raw)
                {
                    TextAsset t = VoiceClick.mod.GetAsset<TextAsset>(b.Asset);
                    b.Clip = t != null ? FromWav(b.Asset, t.bytes) : null;
                }
                else b.Clip = VoiceClick.mod.GetAsset<AudioClip>(b.Asset);
                if (b.Clip != null && (b.Clip.length <= 0f || b.Clip.length > 5f)) b.Clip = null;
                Debug.Log("[ConversationMode] Voice bark " + b.Asset + (b.Clip != null ? string.Format(": ready ({0:0.000} s).", b.Clip.length) : ": not usable, clicks instead."));
            }
            catch (Exception e) { b.Clip = null; Debug.LogWarning("[ConversationMode] Voice bark " + b.Asset + " not loaded: " + e.Message); }
            return b.Clip;
        }

        // The vocal sound a file is named after (FemO, FemAh, MaleEe2): its first vowel letter; '\0' = no vowel (a free tag).
        static char TagVowel(string tag)
        {
            foreach (char ch in tag ?? "")
            {
                char u = char.ToUpperInvariant(ch);
                if ("AEIOUY".IndexOf(u) >= 0) return u == 'Y' ? 'I' : u;
                if (char.IsDigit(ch)) break;
            }
            return '\0';
        }

        static char FirstVowel(string text, int at)
        {
            for (int i = at; i < text.Length && char.IsLetter(text[i]); i++)
            {
                char ch = char.ToUpperInvariant(text[i]);
                if ("AEIOU".IndexOf(ch) >= 0) return ch;
            }
            return '\0';
        }

        // Called for a newly revealed letter; true = handled (a bark played or this letter is inside a word).
        public static bool Tick(SocialContext c, string text, int at, float now)
        {
            List<Bark> pool = For(c);
            if (pool == null) return false;
            // v0.47.2 (user: barks came with gaps, the beep came far more often): barks keep the clicks' cadence, on any
            // revealed letter (not once per word), spaced by a little over half the last bark's length (0.055-0.12 s).
            if (lastAt >= 0f && now >= lastAt && now - lastAt < lastGap) return true;
            // a vowel-tagged bark for the vowel being typed (else this word's first vowel), else any
            int ws = at;
            while (ws > 0 && char.IsLetter(text[ws - 1])) ws--;
            char cur = char.ToUpperInvariant(text[at]);
            char v = "AEIOU".IndexOf(cur) >= 0 ? cur : FirstVowel(text, ws);
            string who = c != null && c.Npc != null ? c.Npc.Key : "?";
            Bark chosen;
            if (!SpliceClips)
            {
                // v0.48.6 (user 2026-12-17, until further notice): every clip is ONE voice. An NPC keeps the same clip
                // (picked from its name seed) for all its barks; clips are never mixed inside one person's speech.
                chosen = PickFor(c, pool, who);
            }
            else
            {
                var pick = new List<Bark>();
                if (v != '\0') foreach (Bark b in pool) if (TagVowel(b.Tag) == v) pick.Add(b);   // v0.45.1: "O", "Ah", "Ee", "Oo2"...
                if (pick.Count == 0) pick = pool;
                int last;
                lastPick.TryGetValue(who, out last);
                int i = pick.Count == 1 ? 0 : UnityEngine.Random.Range(0, pick.Count);
                if (pick.Count > 1 && pick[i].GetHashCode() == last) i = (i + 1) % pick.Count;
                chosen = pick[i];
                lastPick[who] = chosen.GetHashCode();
            }
            // v0.67.8: clips are built at prewarm; one not ready yet is built now only for a raw (.bytes) bark
            FreezeWatch.Step(chosen.StepClip ?? (chosen.StepClip = "RaceBarks clip " + chosen.Asset));
            AudioClip a = chosen.Tried || chosen.TriedSD || chosen.Raw ? ClipOf(chosen) : null;
            if (a == null) return false;
            lastAt = now;
            AudioSource s = VoiceClick.Source();
            CreatureVoice.Profile prof = CreatureVoice.For(c, s);   // v0.82.0 creature voice profile (null = plain voice)
            lastGap = Mathf.Clamp(a.length * 0.6f, 0.055f, 0.12f) * (prof != null ? prof.Cadence : 1f);
            uint h = SpeechVoice.Hash("bark|" + who);
            float own = 0.92f + (h % 1000) / 1000f * 0.16f;                       // 0.92 .. 1.08 per NPC
            float melody = 1f + (VoiceClick.Intonation(text, at, who) - 1f) * 0.5f;
            // v0.53.3 (user): some clip groups are already pitched (the Khajiit "Nya" clips), so Web.txt
            // [Sum:BarkPitchSpan] (Choice = <Race>_<Gender>_<tag without digits>) scales how far pitch may move from 1.0.
            float span = PitchSpan(c, chosen);
            own = 1f + (own - 1f) * span;
            melody = 1f + (melody - 1f) * span;
            float pitch = own * melody * NpcAge.BarkPitch(c, who) * ClipComp(c, chosen);   // v0.65.0: Web [Sum:BarkAgePitch] (note: pitch also changes speed)
            pitch = CreatureVoice.BarkPitch(prof, pitch, melody);   // v0.82.0: multiplier, or absolute (Giant) ignoring race/gender/age
            if (float.IsNaN(pitch) || float.IsInfinity(pitch)) pitch = 1f;
            s.pitch = Mathf.Clamp(pitch, 0.5f, 2f);
            FreezeWatch.Step(chosen.StepPlay ?? (chosen.StepPlay = "RaceBarks play " + chosen.Asset));
            float vol = VoiceClick.Volume * (prof != null ? prof.Volume : 1f) * SubtitleStyle.Volume;   // v0.83.0 line style volume
            try { vol *= DaggerfallWorkshop.DaggerfallUnity.Settings.SoundVolume; } catch { }
            s.PlayOneShot(a, vol);
            return true;
        }
    }
}
