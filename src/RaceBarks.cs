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

        class Bark { public string Asset, Race, Gender, Tag; public AudioClip Clip; public bool Tried; }
        static List<Bark> all;
        static readonly Dictionary<string, int> lastPick = new Dictionary<string, int>();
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
                if (!file.StartsWith("CMVoice_", StringComparison.Ordinal) || !file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = file.Substring(0, file.Length - 4).Split('_');
                if (parts.Length < 4) continue;
                all.Add(new Bark { Asset = file.Substring(0, file.Length - 4), Race = parts[1], Gender = parts[2], Tag = parts[3] });
            }
            Debug.Log("[ConversationMode] Voice barks: " + all.Count + " bundled.");
        }

        // NPC race -> folder race key.
        public static string RaceKey(SocialContext c)
        {
            if (c == null) return null;
            string r = !string.IsNullOrEmpty(c.RaceShown) ? c.RaceShown : AboutTalk.RaceDisplay(c.Race);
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
        static bool IsNya(Bark b) { return b.Tag.IndexOf("nya", StringComparison.OrdinalIgnoreCase) >= 0; }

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
            var nya = new List<Bark>();
            foreach (Bark b in all)
                if (b.Race == race && (b.Gender == "Any" || b.Gender == g) && Allowed(c, b)) (IsNya(b) ? nya : plain).Add(b);
            List<Bark> r = Nya ? (nya.Count > 0 ? nya : plain) : (plain.Count > 0 ? plain : nya);
            return r.Count > 0 ? r : null;
        }

        static AudioClip ClipOf(Bark b)
        {
            if (b.Tried) return b.Clip;
            b.Tried = true;
            try { b.Clip = VoiceClick.mod.GetAsset<AudioClip>(b.Asset); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Voice bark " + b.Asset + " not loaded: " + e.Message); }
            return b.Clip;
        }

        // The vocal sound a file is named after (FemO, FemAh, MaleEe2): its first vowel letter; '\0' = no vowel (a free tag).
        static char TagVowel(string tag)
        {
            if ((tag ?? "").IndexOf("nya", StringComparison.OrdinalIgnoreCase) >= 0) return '\0';   // Nya barks are free tags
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
                chosen = pool[(int)(SpeechVoice.Hash("voice|" + who) % (uint)pool.Count)];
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
            AudioClip a = ClipOf(chosen);
            if (a == null) return false;
            lastAt = now;
            lastGap = Mathf.Clamp(a.length * 0.6f, 0.055f, 0.12f);
            uint h = SpeechVoice.Hash("bark|" + who);
            float own = 0.92f + (h % 1000) / 1000f * 0.16f;                       // 0.92 .. 1.08 per NPC
            float melody = 1f + (VoiceClick.Intonation(text, at, who) - 1f) * 0.5f;
            // v0.53.3 (user): some clip groups are already pitched (the Khajiit "Nya" clips), so Web.txt
            // [Sum:BarkPitchSpan] (Choice = <Race>_<Gender>_<tag without digits>) scales how far pitch may move from 1.0.
            float span = PitchSpan(c, chosen);
            own = 1f + (own - 1f) * span;
            melody = 1f + (melody - 1f) * span;
            AudioSource s = VoiceClick.Source();
            s.pitch = own * melody;
            float vol = VoiceClick.Volume;
            try { vol *= DaggerfallWorkshop.DaggerfallUnity.Settings.SoundVolume; } catch { }
            s.PlayOneShot(a, vol);
            return true;
        }
    }
}
