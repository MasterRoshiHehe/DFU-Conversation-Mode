// Conversation Mode: skill-check feedback for the Polite/Blunt tone roll (v0.22.0).
//
// Vanilla TalkManager rolls Etiquette (Polite) or Streetwise (Blunt) once per tone per conversation
// (GetReactionToPlayer_0_1_2: +5 on a passed skill roll, -10 on a failed one, cached in
// toneReactionForTalkSession) and only re-reads it when the tone changes (lastToneIndex). Nothing of it is
// shown. This watches those fields and, when a tone is first rolled or the tone changes, shows either a
// narrator readout from ToneFeedbackLines.txt ("Your manners win them over.") or "Etiquette: Passed".
// Normal tone has no skill roll, so it shows nothing.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class ToneFeedback
    {
        public const int Off = 0, Immersive = 1, SkillName = 2;
        public static int Mode = Immersive;   // Immersive > SkillFeedback
        public const float ShowSeconds = 3f;
        public static readonly Color ColPass = new Color(0.62f, 0.86f, 0.55f);
        public static readonly Color ColFail = new Color(0.92f, 0.52f, 0.45f);

        static Dictionary<string, List<string>> lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, string[]> defaults = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Tone:Polite:Win", new[] { "Your courtesy is well received." } },
            { "Tone:Polite:Lose", new[] { "Your courtesy falls flat." } },
            { "Tone:Blunt:Win", new[] { "Your bluntness earns their respect." } },
            { "Tone:Blunt:Lose", new[] { "Your bluntness lands badly." } },
        };

        public static void LoadLines(DaggerfallWorkshop.Game.Utility.ModSupport.Mod mod)
        {
            lines = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string text = RefusalLines.ReadLines(mod, "ToneFeedbackLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ArchToneFeedbackLines.txt") + "\n" + RefusalLines.ReadLines(mod, "ToneFeedbackWebLines.txt");   // v0.82.2: per web tag
            List<string> cur = null;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                if (l.StartsWith("[") && l.EndsWith("]"))
                {
                    string k = l.Substring(1, l.Length - 2).Trim();
                    if (!lines.TryGetValue(k, out cur)) { cur = new List<string>(); lines[k] = cur; }
                    continue;
                }
                if (cur != null) cur.Add(l);
            }
            Debug.Log("[ConversationMode] Skill feedback: " + lines.Count + " line sections.");
        }

        // ---- Watching TalkManager ----
        const BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static FieldInfo fLastTone, fCache, fItem, fNpcData, fQMods, fEtqMods, fStrMods;
        static MethodInfo mClassicIndex;
        static bool reflected, reflectOk;

        static int seenTone = -1;
        static readonly int[] seenCache = new int[3];
        static readonly int[] passed = { -1, -1, -1 };   // per tone this conversation: 1 passed, 0 failed, -1 unknown

        public static void Reset()
        {
            seenTone = -1;
            for (int i = 0; i < 3; i++) { seenCache[i] = 0; passed[i] = -1; }
        }

        static void Reflect()
        {
            reflected = true;
            Type t = typeof(TalkManager);
            fLastTone = t.GetField("lastToneIndex", Inst);
            fCache = t.GetField("toneReactionForTalkSession", Inst);
            fItem = t.GetField("currentQuestionListItem", Inst);
            fNpcData = t.GetField("npcData", Inst);
            fQMods = t.GetField("questionTypeReactionMods", Inst);
            fEtqMods = t.GetField("etiquetteReactionMods", Inst);
            fStrMods = t.GetField("streetwiseReactionMods", Inst);
            mClassicIndex = t.GetMethod("GetClassicQuestionIndex", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            reflectOk = fLastTone != null && fCache != null;
            if (!reflectOk)
                Debug.LogWarning("[ConversationMode] Skill feedback: TalkManager tone fields not found, feedback off.");
        }

        // Called every frame while the talk window is open. Returns true (with text and colour) when a readout
        // should start now.
        public static bool Poll(out string text, out Color color)
        {
            text = null;
            color = ColPass;
            TalkManager tm = TalkManager.Instance;
            if (tm == null)
                return false;
            if (!reflected) Reflect();
            if (!reflectOk)
                return false;
            int tone;
            int[] cache;
            try
            {
                tone = (int)fLastTone.GetValue(tm);
                cache = fCache.GetValue(tm) as int[];
            }
            catch { return false; }
            if (cache == null || cache.Length < 3)
                return false;

            // A new roll: a tone's cached reaction went from 0 to a value. Work out pass/fail from it right away,
            // while currentQuestionListItem is still the question that rolled it.
            for (int i = 0; i < 3; i++)
            {
                if (cache[i] != seenCache[i])
                {
                    seenCache[i] = cache[i];
                    if (cache[i] != 0 && i != 1)
                    {
                        passed[i] = PassedRoll(tm, i, cache[i]);
                        // v0.25.0: a tone roll moves the NPC's opinion (once per tone per conversation, like vanilla's cache).
                        // v0.67.12 (tester exploit: leave and re-enter, ask again, opinion up every time): a passed tone roll
                        // warms an NPC once per tone per in-game day, not once per conversation. Failures still count.
                        bool gain = passed[i] >= 0;
                        SocialNpcRecord rec = Social.Current != null ? Social.Current.Npc : null;
                        if (gain && passed[i] != 0 && rec != null)
                        {
                            int day = Social.Today();
                            if (rec.ToneDay != day) { rec.ToneDay = day; rec.ToneMask = 0; }
                            if ((rec.ToneMask & (1 << i)) != 0) { gain = false; if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Tone " + (i == 0 ? "polite" : "blunt") + " passed again today: no opinion gain."); }
                            else rec.ToneMask |= 1 << i;
                        }
                        if (gain)
                            NpcDisposition.Change(Social.Current, passed[i] != 0 ? "TonePassed" : "ToneFailed", 0, (i == 0 ? "polite" : "blunt") + " tone " + (passed[i] != 0 ? "passed" : "failed"));
                    }
                }
            }
            if (tone == seenTone)
                return false;
            seenTone = tone;
            if (tone != 0 && tone != 2 || Mode == Off)
                return false;
            bool win = passed[tone] != 0;   // unknown counts as passed
            color = win ? ColPass : ColFail;
            if (Mode == SkillName)
                text = (tone == 0 ? "Etiquette" : "Streetwise") + ": " + (win ? "Passed" : "Failed");
            else
                text = Pick("Tone:" + (tone == 0 ? "Polite" : "Blunt") + ":" + (win ? "Win" : "Lose"));
            return !string.IsNullOrEmpty(text);
        }

        // The stored reaction = Personality/5 + question mod + social-group tone mod + (+5 passed | -10 failed).
        static int PassedRoll(TalkManager tm, int tone, int stored)
        {
            try
            {
                int sg = 1;
                object nd = fNpcData != null ? fNpcData.GetValue(tm) : null;
                if (nd != null)
                {
                    FieldInfo f = nd.GetType().GetField("socialGroup");
                    if (f != null) sg = Convert.ToInt32(f.GetValue(nd));
                }
                if (sg >= 5) sg = 1;
                int qmod = 0;
                TalkManager.ListItem item = fItem != null ? fItem.GetValue(tm) as TalkManager.ListItem : null;
                short[] qm = fQMods != null ? fQMods.GetValue(tm) as short[] : null;
                if (item != null && qm != null && mClassicIndex != null)
                {
                    int ci = (int)mClassicIndex.Invoke(null, new object[] { item.questionType });
                    if (ci >= 0 && ci < qm.Length) qmod = qm[ci];
                }
                short[] tmods = (tone == 0 ? fEtqMods : fStrMods) != null ? (tone == 0 ? fEtqMods : fStrMods).GetValue(tm) as short[] : null;
                int smod = tmods != null && sg >= 0 && sg < tmods.Length ? tmods[sg] : 0;
                int baseVal = GameManager.Instance.PlayerEntity.Stats.LivePersonality / 5 + qmod + smod;
                int diff = stored - baseVal;
                if (diff == 5) return 1;
                if (diff == -10) return 0;
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Skill feedback: could not tell the roll (stored " + stored + ", base " + baseVal + ").");
            }
            catch (Exception ex)
            {
                Debug.Log("[ConversationMode] Skill feedback: " + ex.Message);
            }
            return -1;
        }

        static string Pick(string kind)
        {
            System.Random rng = new System.Random();
            List<string> pool = null, p;
            string took = null;   // v0.77.9 CM Auto Test
            SocialContext c = Social.Current;
            if (c != null)
            {
                try
                {
                    int always;
                    List<string> v = EyesUpHere.Variants(c, out always);
                    for (int i = 0; i < v.Count && pool == null; i++)
                        if (lines.TryGetValue(kind + ":" + v[i], out p) && p.Count > 0 && (i < always || rng.NextDouble() < 0.7))
                        { pool = p; took = kind + ":" + v[i]; }
                }
                catch { }
            }
            if (pool == null && lines.TryGetValue(kind, out p) && p.Count > 0)
            { pool = p; took = kind; }
            if (pool == null)
            {
                string[] d;
                if (!defaults.TryGetValue(kind, out d)) return null;
                pool = new List<string>(d);
                took = kind + " (built-in)";
            }
            CMTest.Picked(took);
            return pool[rng.Next(pool.Count)];
        }
    }
}
