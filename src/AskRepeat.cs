// Conversation Mode v0.67.13 (user 2026-12-19: asking "this place?" again gave the same answer every time; "I need there to
// be a system in place where they will be like 'I just told you' and have a tolerance for being asked multiple times").
// The same vanilla topic (Where am I, Where is, Tell me about, quest topics; not "Any news" or work) asked again of the same
// NPC on the same day escalates: stage 1 = a patient "as I said" before the answer, stage 2 = annoyed before the answer,
// stage 3 = "..." only (v0.67.17). Web.txt: [Sum:AskRepeatPatience] (archetype, social, disposition, tone, children...) and
// [First:AskRepeatStage] (var Over = repeats - patience); opinion rows AskRepeatAnnoyed / AskRepeatRefused.
// Lines [Ask:Repeat:<1|2|3>:<Happy|Neutral|Angry>] then [Ask:Repeat:<n>] (+ the usual variants, Tone:<T> included),
// file AskRepeatLines.txt. Memory only (cleared each in-game day, capped): nothing is saved.
using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class AskRepeat
    {
        public static bool Enabled = true;   // Immersive > AskRepeat
        internal static int day = -1;
        internal static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        internal static readonly HashSet<string> exhausted = new HashSet<string>();
        static readonly string[][] BuiltIn =
        {
            new[] { "As I said,", "Like I told you,", "Again, then." },
            new[] { "I just told you that.", "Were you not listening? Fine.", "Again? Alright." },
            new[] { "I've told you already. Ask someone else.", "No. I've answered that enough.", "I'm not saying it again." },
        };

        // Returns the answer to show (prefixed, or replaced at stage 3).
        public static string Apply(SocialContext c, string answer)
        {
            if (!Enabled || c == null || c.Npc == null || string.IsNullOrEmpty(answer) || ConversationModeMain.Refused) return answer;
            TalkManager tm = TalkManager.Instance;
            TalkManager.ListItem li = tm != null ? tm.CurrentQuestionListItem : null;
            if (li == null || li.type != TalkManager.ListItemType.Item) return answer;
            if (li.questionType == TalkManager.QuestionType.News || li.questionType == TalkManager.QuestionType.Work
                || li.questionType == TalkManager.QuestionType.NoQuestion) return answer;
            int today = Social.Today();
            if (today != day) { day = today; counts.Clear(); exhausted.Clear(); }
            if (counts.Count > 400) { counts.Clear(); exhausted.Clear(); }
            string key = c.Npc.Key + "|" + li.questionType + "|" + li.caption;
            int before;
            counts.TryGetValue(key, out before);
            counts[key] = before + 1;
            if (before <= 0) return answer;

            int tone = ConversationModeMain.CurTone();
            float patience = Web.Sum("AskRepeatPatience", c, 0f, Web.NoBuiltIn, null, tone, null);
            var vars = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Over", before - patience }, { "Repeats", before } };
            string st = Web.FirstWord("AskRepeatStage", c, "1", null, tone, null, vars) ?? "1";
            int stage = st == "3" ? 3 : st == "2" ? 2 : 1;
            int mood;
            ConversationModeMain.Disposition(out mood);
            string m = Face.LineMood(mood);   // v0.90.2
            string[] b = BuiltIn[stage - 1];
            string line = ContextualResponses.FindKeys(c, new List<string> { "Ask:Repeat:" + stage + ":" + m, "Ask:Repeat:" + stage },
                b[UnityEngine.Random.Range(0, b.Length)]);
            line = RefusalLines.PlayerTokens(line);
            if (ConversationModeMain.HiddenLog) Debug.Log(string.Format("[ConversationMode] Ask repeat: '{0}' asked {1} time(s) before today, patience {2:0.0}, stage {3}.", li.caption, before, patience, stage));
            if (stage == 2) NpcDisposition.Change(c, "AskRepeatAnnoyed", 0, "asked the same thing again");
            if (stage == 3)
            {
                // v0.67.17 (user): patience gone = the NPC just says "..." (no letters, so no voice and no mouth
                // movement) with the angry portrait. The opinion cost comes once per question, not every time.
                if (exhausted.Add(key)) NpcDisposition.Change(c, "AskRepeatRefused", 0, "kept asking the same thing");
                try { Face.Request("AskRepeat", "Ang", 4f, "asked the same thing again"); Face.Overlay("AskRepeat", "Los", "patience gone"); } catch { }
                return "...";
            }
            return line + " " + answer;
        }
    }
}
