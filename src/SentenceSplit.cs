// v0.93.0 (user 2026-12-22, research/sentence-split-final-spec.md): ONE SENTENCE PER MESSAGE, global.
// Every NPC line that reaches the conversation subtitle (vanilla answers, this mod's lines, quest text and any other mod's
// text written into the talk window's reply list) is cut here and shown sentence by sentence by ConversationLayout; the
// list item stays whole, so History keeps one entry. Setting Text > OneSentencePerMessage.
//
// Rules: a sentence ends after . ! ? (plus closing quotes/brackets) only when a capital letter or an opening quote follows;
// never inside "..." or an ellipsis; never after an abbreviation (St., Mr., Dr., titles), an initial ("J.") or inside a
// number ("3.5"); quoted speech stays whole. Short sentences are never merged.
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ConversationMode
{
    public static class SentenceSplit
    {
        static readonly HashSet<string> Abbrev = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "St", "Mr", "Mrs", "Ms", "Dr", "Sr", "Jr", "Lt", "Capt", "Gen", "Col", "Sgt", "Cpl", "Prof", "Rev", "Mt", "Ft",
            "No", "vs", "etc", "e.g", "i.e", "approx", "Lord", "Lady", "Sir", "Dame", "Hon", "Bros", "Co"
        };

        static bool Closer(char ch) { return ch == '"' || ch == '\'' || ch == '\u201D' || ch == '\u2019' || ch == ')' || ch == ']'; }
        static bool Opener(char ch) { return ch == '"' || ch == '\'' || ch == '\u201C' || ch == '\u2018'; }

        public static List<string> Split(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            string t = Regex.Replace(text, @"\s+", " ").Trim();
            if (t.Length == 0) return list;
            int start = 0;
            bool inStraight = false;   // inside "..." (straight double quotes)
            int curly = 0;             // inside \u201C...\u201D
            for (int i = 0; i < t.Length; i++)
            {
                char ch = t[i];
                bool closedQuote = false;
                if (ch == '"') { inStraight = !inStraight; closedQuote = !inStraight; }
                else if (ch == '\u201C') { curly++; continue; }
                else if (ch == '\u201D') { if (curly > 0) curly--; closedQuote = curly == 0; }
                if (ch == '"' || ch == '\u201D')
                {
                    // a quote that closes right after . ! ? ends the sentence when a capital / opening quote follows
                    if (!closedQuote || inStraight || curly > 0 || i == 0) continue;
                    char before = t[i - 1];
                    if (before != '.' && before != '!' && before != '?') continue;
                    if (i + 2 >= t.Length || t[i + 1] != ' ') continue;
                    char nx = t[i + 2];
                    if (!(char.IsUpper(nx) || Opener(nx))) continue;
                    string qs = t.Substring(start, i + 1 - start).Trim();
                    if (qs.Length > 0) list.Add(qs);
                    start = i + 2;
                    i = i + 1;
                    continue;
                }
                if (ch != '.' && ch != '!' && ch != '?') continue;
                if (inStraight || curly > 0) continue;   // quoted speech stays whole
                if (ch == '.')
                {
                    // ellipsis: "..." (any run of dots) never ends a sentence
                    if ((i > 0 && t[i - 1] == '.') || (i + 1 < t.Length && t[i + 1] == '.')) continue;
                    // number "3.5"
                    if (i > 0 && i + 1 < t.Length && char.IsDigit(t[i - 1]) && char.IsDigit(t[i + 1])) continue;
                    // the word before the dot: abbreviation or single initial
                    int w = i - 1;
                    while (w >= 0 && (char.IsLetter(t[w]) || t[w] == '.')) w--;
                    string word = t.Substring(w + 1, i - w - 1);
                    if (word.Length == 1 && char.IsUpper(word[0])) continue;
                    if (word.Length > 0 && Abbrev.Contains(word)) continue;
                }
                // run of terminators ("?!") and closers
                int end = i;
                while (end + 1 < t.Length && (t[end + 1] == '!' || t[end + 1] == '?')) end++;
                while (end + 1 < t.Length && Closer(t[end + 1]) && t[end + 1] != '"') end++;
                if (end + 2 >= t.Length || t[end + 1] != ' ') { i = end; continue; }
                char next = t[end + 2];
                if (!(char.IsUpper(next) || Opener(next))) { i = end; continue; }
                string s = t.Substring(start, end + 1 - start).Trim();
                if (s.Length > 0) list.Add(s);
                start = end + 2;
                i = end + 1;
            }
            string rest = t.Substring(Math.Min(start, t.Length)).Trim();
            if (rest.Length > 0) list.Add(rest);
            return list;
        }

        public static string TestRun()
        {
            var bad = new List<string>();
            Action<string, int> n = (s, want) => { int got = Split(s).Count; if (got != want) bad.Add("'" + s + "' = " + got + " (want " + want + ")"); };
            n("Yes. You look tired.", 2);
            n("What? No! Never.", 3);
            n("Ah... well, maybe.", 1);
            n("Wait... What is that?", 1);
            n("Speak to St. Jiub. He waits by the gate.", 2);
            n("It costs 3.5 gold. Pay up.", 2);
            n("Ask J. Doe about it. He knows.", 2);
            n("He said \"Go home. Now.\" Then he left.", 2);
            n("Yes. you look tired.", 1);
            n("Really?! I had no idea.", 2);
            n("", 0);
            n("One sentence only", 1);
            var q = Split("He said \"Go home. Now.\" Then he left.");
            if (q.Count == 2 && q[0] != "He said \"Go home. Now.\"") bad.Add("quote kept whole: " + q[0]);
            // the old call sites no longer pre-split while the setting is on (one item -> the layout splits)
            bool was = ConversationLayout.OneSentence;
            try
            {
                ConversationLayout.OneSentence = true;
                if (ConversationModeMain.SplitSpeech("Yes. You look tired.").Count != 1) bad.Add("SplitSpeech still pre-splits");
                ConversationLayout.OneSentence = false;
                if (ConversationModeMain.SplitSpeech("Yes. You look tired.").Count != 2) bad.Add("SplitSpeech off-parity");
            }
            finally { ConversationLayout.OneSentence = was; }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }
}
