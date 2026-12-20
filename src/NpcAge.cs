// Conversation Mode v0.65.0 AGE TAG (user 2026-12-19, spec research/age-tag-spec.md, lifespans research/race-lifespans.md).
// Our NPCFR JSON "NpcTags" may hold one life stage: Child | Young | Adult | Mature | Elderly (the Weeberfall editor's Age
// picker writes it). Untagged = Adult. Faction 514 (and the Child tag, via [Group:Children]) is a child for every safety
// rule; an age tag never makes anyone fair game for lewd or violent content.
// The stage is how old the NPC LOOKS in human terms; Web.txt [Sum:AgeScale] stretches it to the race's lifespan
// (Altmer x4, Dunmer/Bosmer x2, Orc x0.8, Breton x1.1, others x1; the end of childhood is capped at x2).
// Years = a number inside the stage's band, seeded from the NPC (stable, nothing saved). No age glance: the number is
// only ever said by the NPC when asked ("how old are you", AboutTalk Q.Age), never shown in the info panel.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ConversationMode
{
    public static class NpcAge
    {
        public static bool Enabled = true;   // Immersive > AgeTag
        public static readonly string[] Stages = { "Child", "Young", "Adult", "Mature", "Elderly" };

        // The life stage the NPC looks (Web [First:AgeLook] over NpcTag:<word>); a child by faction is always Child.
        public static string Stage(SocialContext c)
        {
            if (c == null) return "Adult";
            try
            {
                if (Web.IsChild(c)) return "Child";
                if (!Enabled) return "Adult";
                string s = Web.FirstWord("AgeLook", c, "Adult", null, -1, null);
                return Array.IndexOf(Stages, s) >= 0 ? s : "Adult";
            }
            catch { return "Adult"; }
        }

        // The same from a tag list alone (archetype weights are drawn before a talk context exists).
        public static string StageFromTags(List<string> tags)
        {
            if (!Enabled || tags == null) return "Adult";
            foreach (string t in tags)
                foreach (string s in Stages)
                    if (string.Equals(t, s, StringComparison.OrdinalIgnoreCase)) return s;
            foreach (string t in tags)
                if (string.Equals(t, "Old", StringComparison.OrdinalIgnoreCase)) return "Elderly";
            return "Adult";
        }

        // Years, race-scaled, stable per NPC (seeded from its key). lie > 0 = the number a vain NPC gives instead.
        public static int Years(SocialContext c)
        {
            string st = Stage(c);
            float scale = 1f;
            try { scale = Mathf.Clamp(Web.Sum("AgeScale", c, 0f, Web.NoBuiltIn), 0.3f, 10f); } catch { }
            // human-equivalent bands (user 2026-12-19): Child <18, Young 18-25, Adult 26-39, Mature 40-59, Elderly 60+
            float young = 18f * scale, adult = 26f * scale, mature = 40f * scale, old = 60f * scale;
            float childEnd = 18f * Mathf.Min(scale, 2f);
            float lo, hi;
            switch (st)
            {
                case "Child": lo = Mathf.Max(5f, childEnd * 0.45f); hi = childEnd - 1f; break;
                case "Young": lo = young; hi = adult - 1f; break;
                case "Mature": lo = mature; hi = old - 1f; break;
                case "Elderly": lo = old; hi = old + 25f * scale; break;
                default: lo = adult; hi = mature - 1f; break;
            }
            string key = c != null && c.Npc != null ? c.Npc.Key : (c != null && c.Tm != null ? c.Tm.NameNPC : "?");
            uint h = SpeechVoice.Hash("age|" + key);
            float f = (h % 10007) / 10006f;
            return Mathf.RoundToInt(lo + (hi - lo) * f);
        }

        // Voice bark pitch by age and race (Web [Sum:BarkAgePitch], Choice = stage), cached per NPC for the talk.
        static readonly Dictionary<string, float> pitchCache = new Dictionary<string, float>();
        public static float BarkPitch(SocialContext c, string who)
        {
            if (c == null || string.IsNullOrEmpty(who)) return 1f;
            float p;
            if (pitchCache.TryGetValue(who, out p)) return p;
            p = 1f;
            try { p = Mathf.Clamp(Web.Sum("BarkAgePitch", c, 0f, Web.NoBuiltIn, null, -1, Stage(c)), 0.6f, 1.6f); } catch { }
            if (pitchCache.Count > 64) pitchCache.Clear();
            pitchCache[who] = p;
            return p;
        }
    }
}
