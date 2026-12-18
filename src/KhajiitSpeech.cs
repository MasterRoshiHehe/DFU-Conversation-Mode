// Conversation Mode v0.52.0 (user todo 2026-12-17): Khajiit players speak Khajiit style in their dialogue choices:
// "I" becomes "this one" in the third person, as Khajiit NPC lines do ("this one is sorry", "this one wants",
// "let this one see"). Setting Immersive > KhajiitSpeech (on). Pure text, no game types, so it can be tested on its own
// (tools/khajiit_speech_test). Player lines only; NPC lines are written by hand.
//
// Rules, in order:
//   contractions / auxiliaries after I   I'm -> this one is, I've -> this one has, I'll -> this one will, I don't ->
//                                         this one does not, I can't -> this one cannot ...
//   inverted questions                    am I -> is this one, do I -> does this one, have I -> has this one,
//                                         can/may/could/should/would/will/shall/must I -> <modal> this one
//   I + (adverbs) + verb                  I just want -> this one just wants (third-person -s: wish -> wishes,
//                                         try -> tries, go -> goes, have -> has, do -> does, be -> is)
//   me / myself -> this one, my / mine -> this one's
// "This one" is capitalised at the start of a sentence (start of the text unless it is a continuation, or after . ! ?).
// %tokens are never touched.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ConversationMode
{
    public static class KhajiitSpeech
    {
        static readonly Dictionary<string, string> AfterI = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "am", "is" }, { "was", "was" }, { "have", "has" }, { "had", "had" }, { "do", "does" }, { "did", "did" },
            { "will", "will" }, { "would", "would" }, { "shall", "shall" }, { "should", "should" }, { "can", "can" },
            { "could", "could" }, { "may", "may" }, { "might", "might" }, { "must", "must" }, { "cannot", "cannot" },
            { "wasn't", "was not" }, { "haven't", "has not" }, { "hadn't", "had not" }, { "don't", "does not" },
            { "didn't", "did not" }, { "won't", "will not" }, { "wouldn't", "would not" }, { "can't", "cannot" },
            { "couldn't", "could not" }, { "shouldn't", "should not" }, { "mustn't", "must not" }, { "ain't", "is not" },
        };
        static readonly Dictionary<string, string> Contractions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "I'm", "this one is" }, { "I've", "this one has" }, { "I'll", "this one will" }, { "I'd", "this one would" },
        };
        static readonly HashSet<string> Inverting = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "am", "do", "does", "did", "have", "has", "had", "can", "may", "could", "should", "would", "will", "shall", "must", "might",
            "was", "were", "are", "is", "don't", "didn't", "can't", "won't", "shouldn't", "wouldn't", "couldn't", "haven't", "wasn't",
        };
        static readonly Dictionary<string, string> Inverted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "am", "is" }, { "do", "does" }, { "have", "has" }, { "don't", "doesn't" }, { "haven't", "hasn't" }, { "are", "is" }, { "were", "was" },
        };
        static readonly HashSet<string> Adverbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "just", "only", "really", "never", "always", "also", "still", "truly", "simply", "merely", "already", "even", "rather",
            "honestly", "certainly", "sometimes", "often", "usually", "genuinely", "sincerely", "humbly", "hereby", "too", "so",
            "do", "deeply", "badly", "barely", "hardly", "once", "kindly", "respectfully", "very", "much",
        };
        // Words that follow "I" but are not verbs to conjugate.
        static readonly HashSet<string> NotVerbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "and", "or", "but", "too", "myself", "alone", "here", "there", "then", "now", "again", "a", "an", "the",
        };
        // Past tense and other forms that never take a third-person -s.
        static readonly HashSet<string> Past = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "forgot", "said", "made", "came", "went", "saw", "thought", "took", "got", "gave", "knew", "meant", "told", "felt",
            "left", "lost", "found", "heard", "kept", "brought", "bought", "caught", "ran", "sat", "stood", "understood", "spoke",
            "wrote", "ate", "drank", "fell", "forgave", "paid", "slept", "wore", "swore", "tore", "broke", "chose", "began", "drew",
            "threw", "grew", "flew", "rode", "rose", "woke", "won", "lit", "led", "fought", "sought", "taught", "sold", "spent",
            "sent", "built", "held", "became", "forgotten", "mistook", "misspoke", "overstepped", "owe", "ought",
        };
        static readonly Dictionary<string, string> Irregular = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "have", "has" }, { "do", "does" }, { "go", "goes" }, { "be", "is" }, { "am", "is" }, { "are", "is" }, { "were", "was" },
        };

        static readonly Regex Token = new Regex(@"%[A-Za-z]+|[A-Za-z]+(?:'[A-Za-z]+)?|[^A-Za-z%]+|%", RegexOptions.Compiled);

        public static string Convert(string text, bool continuation = false)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var t = new List<string>();
            foreach (Match m in Token.Matches(text)) t.Add(m.Value);
            if (!HasFirstPerson(t)) return text;

            var o = new List<string>(t.Count + 4);
            for (int i = 0; i < t.Count; i++)
            {
                string w = t[i];
                if (w.StartsWith("%")) { o.Add(w); continue; }
                string rep;
                if (Contractions.TryGetValue(w, out rep)) { o.Add(rep); continue; }
                if (w == "I")
                {
                    // inverted question: "<aux> I" -> "<aux'> this one"
                    int pv = PrevWord(o);
                    if (pv >= 0 && Inverting.Contains(o[pv]) && IsSpace(o, pv + 1))
                    {
                        string inv;
                        if (Inverted.TryGetValue(o[pv], out inv)) o[pv] = MatchCase(o[pv], inv);
                        o.Add("this one");
                        continue;
                    }
                    o.Add("this one");
                    // I + adverbs + verb
                    int j = i + 1;
                    var between = new List<string>();
                    while (j + 1 < t.Count && IsSpaceTok(t[j]) && IsWord(t[j + 1]) && Adverbs.Contains(t[j + 1]) && !(t[j + 1].Equals("do", StringComparison.OrdinalIgnoreCase) && !(j + 3 < t.Count && IsSpaceTok(t[j + 2]) && IsWord(t[j + 3]))))
                    {
                        between.Add(t[j]); between.Add(t[j + 1]); j += 2;
                    }
                    if (j + 1 < t.Count && IsSpaceTok(t[j]) && IsWord(t[j + 1]))
                    {
                        string v = t[j + 1];
                        string conj;
                        if (between.Count == 0 && AfterI.TryGetValue(v, out conj)) { o.Add(t[j]); o.Add(conj); i = j + 1; continue; }
                        if (between.Count > 0 && between[between.Count - 1].Equals("do", StringComparison.OrdinalIgnoreCase))
                        {
                            // "I do hope" -> "this one does hope"
                            between[between.Count - 1] = "does";
                            o.AddRange(between); o.Add(t[j]); o.Add(v); i = j + 1; continue;
                        }
                        if (!NotVerbs.Contains(v) && !AfterI.ContainsKey(v) && char.IsLower(v[0]))
                        {
                            o.AddRange(between); o.Add(t[j]); o.Add(ThirdPerson(v)); i = j + 1; continue;
                        }
                        if (between.Count > 0 && AfterI.TryGetValue(v, out conj)) { o.AddRange(between); o.Add(t[j]); o.Add(conj); i = j + 1; continue; }
                    }
                    o.AddRange(between);
                    i = j - 1;
                    continue;
                }
                if (w.Equals("me", StringComparison.OrdinalIgnoreCase) || w.Equals("myself", StringComparison.OrdinalIgnoreCase)) { o.Add(MatchCase(w, "this one")); continue; }
                if (w.Equals("my", StringComparison.OrdinalIgnoreCase) || w.Equals("mine", StringComparison.OrdinalIgnoreCase)) { o.Add(MatchCase(w, "this one's")); continue; }
                o.Add(w);
            }
            return Capitalise(string.Concat(o.ToArray()), continuation);
        }

        static bool HasFirstPerson(List<string> t)
        {
            foreach (string w in t)
                if (w == "I" || Contractions.ContainsKey(w) || w.Equals("me", StringComparison.OrdinalIgnoreCase) || w.Equals("my", StringComparison.OrdinalIgnoreCase)
                    || w.Equals("mine", StringComparison.OrdinalIgnoreCase) || w.Equals("myself", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool IsWord(string s) { return s.Length > 0 && char.IsLetter(s[0]); }
        static bool IsSpaceTok(string s) { return s == " "; }
        static bool IsSpace(List<string> o, int i) { return i == o.Count - 1 && o[i] == " " || (i < o.Count && o[i] == " "); }
        static int PrevWord(List<string> o)
        {
            if (o.Count >= 2 && o[o.Count - 1] == " " && IsWord(o[o.Count - 2])) return o.Count - 2;
            return -1;
        }

        static string ThirdPerson(string v)
        {
            string r;
            string lv = v.ToLowerInvariant();
            if (lv.IndexOf('\'') >= 0) return v;   // v0.54.5: should've, could've ... never take -s
            if (Past.Contains(lv) && lv != "owe") return v;
            if (lv.EndsWith("ed") && lv.Length > 3) return v;
            if (Irregular.TryGetValue(v, out r)) return r;
            string l = v.ToLowerInvariant();
            if (l.EndsWith("s") || l.EndsWith("sh") || l.EndsWith("ch") || l.EndsWith("x") || l.EndsWith("z") || l.EndsWith("o")) return v + "es";
            if (l.Length > 1 && l.EndsWith("y") && "aeiou".IndexOf(l[l.Length - 2]) < 0) return v.Substring(0, v.Length - 1) + "ies";
            return v + "s";
        }

        static string MatchCase(string like, string word)
        {
            if (like.Length > 0 && char.IsUpper(like[0]) && word.Length > 0) return char.ToUpperInvariant(word[0]) + word.Substring(1);
            return word;
        }

        // "this one" at a sentence start becomes "This one" (the text's own start unless it continues a sentence).
        static string Capitalise(string s, bool continuation)
        {
            var b = new StringBuilder(s);
            bool start = !continuation;
            for (int i = 0; i < b.Length; i++)
            {
                char ch = b[i];
                if (char.IsLetter(ch))
                {
                    if (start && ch == 't' && i + 8 <= b.Length && b.ToString(i, 8) == "this one") b[i] = 'T';
                    start = false;
                }
                else if (ch == '.' || ch == '!' || ch == '?')
                {
                    // "..." at the end of a lead is not a sentence end for what follows inside the same text
                    bool ellipsis = (i + 1 < b.Length && b[i + 1] == '.') || (i > 0 && b[i - 1] == '.');
                    if (!ellipsis) start = true;
                }
                else if (ch == '%') start = false;
            }
            return b.ToString();
        }
    }
}
