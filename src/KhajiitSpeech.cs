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
            "rarely", "seldom", "scarcely", "nearly", "almost", "actually", "probably",   // v0.73.1 (Player Writer 2)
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
            // v0.73.1 (Player Writer 2): past forms that equal the present stay bare after "I" ("this one hit you").
            "hit", "put", "let", "cut", "set", "read", "hurt", "shut", "quit", "upset", "cost", "spread", "overdid", "struck",
            // v0.75.1 (Player Writer 2): more irregular past forms ("this one swung", not "swungs").
            "swung", "sprang", "sang", "rang", "drove", "froze", "shook", "bit", "hid", "slid", "dug", "stuck", "spat", "wept",
            "crept", "knelt",
        };
        // v0.75.1 (Player Writer 2): "I'd" + past participle means "I had" ("I'd done it" -> "this one had done it").
        static readonly HashSet<string> Participles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "done", "been", "seen", "gone", "had", "known", "taken", "given", "eaten", "forgotten", "written", "spoken", "broken",
            "chosen", "fallen", "beaten", "bitten", "hidden", "ridden", "risen", "stolen", "sworn", "torn", "worn", "woken", "driven",
            "frozen", "shaken", "grown", "thrown", "flown", "drawn", "shown", "begun", "come", "become", "made", "said", "thought",
            "heard", "found", "lost", "left", "meant", "told", "felt", "got", "gotten", "brought", "bought", "caught", "kept", "paid",
            "sent", "spent", "built", "held", "fought", "taught", "sold", "slept", "understood", "forgiven", "mistaken", "misspoken",
            "swung", "sung", "rung", "stuck", "dug", "wept", "crept", "knelt", "hit", "hurt", "put", "let", "cut", "upset", "overdone",
        };
        // Adverbs that may sit between "I'd" and its verb ("I'd never seen").
        static readonly HashSet<string> MidAdverbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "never", "already", "just", "ever", "only", "really", "not", "always", "once", "barely", "hardly", "nearly", "almost",
            "actually", "even", "also", "truly", "simply", "rarely", "seldom", "scarcely",
        };

        // True when the "I'd" at token i is followed (maybe after one adverb) by a past participle.
        static bool IdIsHad(List<string> t, int i)
        {
            for (int k = i + 1, words = 0; k < t.Count && words < 2; k++)
            {
                string w = t[k];
                if (w.StartsWith("%")) return false;
                if (!IsWord(w)) { if (w.Trim().Length > 0) return false; continue; }
                words++;
                string lv = w.ToLowerInvariant();
                if (Participles.Contains(lv)) return true;
                if (lv.EndsWith("ed") && lv.Length > 3 && !NotPastEd.Contains(lv)) return true;
                if (!MidAdverbs.Contains(lv)) return false;
            }
            return false;
        }
        // v0.73.1 (Player Writer 2): present verbs that end in "ed" but are not past ("this one needs sleep").
        static readonly HashSet<string> NotPastEd = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "need", "feed", "heed", "bleed", "breed", "speed", "proceed", "succeed", "exceed", "embed", "shred", "plead",
        };
        static readonly Dictionary<string, string> Irregular = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "have", "has" }, { "do", "does" }, { "go", "goes" }, { "be", "is" }, { "am", "is" }, { "are", "is" }, { "were", "was" },
        };

        static readonly Regex Token = new Regex(@"%[A-Za-z]+|[A-Za-z]+(?:'[A-Za-z]+)?|[^A-Za-z%]+|%", RegexOptions.Compiled);

        // v0.73.2 (user GO 04:22, Player Writer 2): in one sentence only the FIRST first-person reference becomes "this one";
        // every later one becomes "it" (I -> it, me -> it, my -> its, mine -> its own, myself -> itself, I'm -> it is...).
        // saidBefore = the sentence so far (the path header before this row) already said "this one". A new sentence
        // (. ! ? but not "...") starts over with "this one".
        public static string Convert(string text, bool continuation = false, bool saidBefore = false)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var t = new List<string>();
            foreach (Match m in Token.Matches(text)) t.Add(m.Value);
            if (!HasFirstPerson(t)) return text;

            bool said = saidBefore;
            var o = new List<string>(t.Count + 4);
            for (int i = 0; i < t.Count; i++)
            {
                string w = t[i];
                if (w.StartsWith("%")) { o.Add(w); continue; }
                if (!IsWord(w)) { if (EndsSentence(w)) said = false; o.Add(w); continue; }
                string rep;
                if (Contractions.TryGetValue(w, out rep))
                {
                    if (w.Equals("I'd", StringComparison.OrdinalIgnoreCase) && IdIsHad(t, i)) rep = "this one had";
                    o.Add(said ? "it" + rep.Substring(8) : rep); said = true; continue;
                }
                if (w == "I")
                {
                    string subj = said ? "it" : "this one";
                    said = true;
                    // inverted question: "<aux> I" -> "<aux'> this one"
                    int pv = PrevWord(o);
                    if (pv >= 0 && Inverting.Contains(o[pv]) && IsSpace(o, pv + 1))
                    {
                        string inv;
                        if (Inverted.TryGetValue(o[pv], out inv)) o[pv] = MatchCase(o[pv], inv);
                        o.Add(subj);
                        continue;
                    }
                    o.Add(subj);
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
                if (w.Equals("me", StringComparison.OrdinalIgnoreCase)) { o.Add(MatchCase(w, said ? "it" : "this one")); said = true; continue; }
                if (w.Equals("myself", StringComparison.OrdinalIgnoreCase)) { o.Add(MatchCase(w, said ? "itself" : "this one")); said = true; continue; }
                if (w.Equals("my", StringComparison.OrdinalIgnoreCase)) { o.Add(MatchCase(w, said ? "its" : "this one's")); said = true; continue; }
                if (w.Equals("mine", StringComparison.OrdinalIgnoreCase)) { o.Add(MatchCase(w, said ? "its own" : "this one's")); said = true; continue; }
                o.Add(w);
            }
            return Capitalise(string.Concat(o.ToArray()), continuation);
        }

        // A punctuation token that ends a sentence: ! or ? or a single "." (not part of "..").
        static bool EndsSentence(string p)
        {
            for (int i = 0; i < p.Length; i++)
            {
                char ch = p[i];
                if (ch == '!' || ch == '?') return true;
                if (ch == '.' && !(i + 1 < p.Length && p[i + 1] == '.') && !(i > 0 && p[i - 1] == '.')) return true;
            }
            return false;
        }

        // v0.73.2: does the open (last, unfinished) sentence of a raw player text already hold a first-person reference?
        // Used for a path row: its header (lead + middle steps) may already have said "this one".
        public static bool OpenSentenceHasFirstPerson(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return false;
            bool said = false;
            foreach (Match m in Token.Matches(raw))
            {
                string w = m.Value;
                if (w.StartsWith("%")) continue;
                if (!IsWord(w)) { if (EndsSentence(w)) said = false; continue; }
                if (w == "I" || Contractions.ContainsKey(w) || w.Equals("me", StringComparison.OrdinalIgnoreCase) || w.Equals("my", StringComparison.OrdinalIgnoreCase)
                    || w.Equals("mine", StringComparison.OrdinalIgnoreCase) || w.Equals("myself", StringComparison.OrdinalIgnoreCase)
                    || w.Equals("this", StringComparison.OrdinalIgnoreCase) && m.Index + 8 <= raw.Length && raw.Substring(m.Index, 8).Equals("this one", StringComparison.OrdinalIgnoreCase)) said = true;
            }
            return said;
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

        // v0.73.1 self-test: the converter cases Player Writer 2 reported. "ok" or "FAIL ...".
        internal static string TestRun()
        {
            string[,] cases = {
                { "I hit you.", "This one hit you." }, { "I let it slip.", "This one let it slip." },
                { "I put it back.", "This one put it back." }, { "I need sleep.", "This one needs sleep." },
                { "I feed the cat.", "This one feeds the cat." }, { "I overdid it.", "This one overdid it." },
                { "I struck you.", "This one struck you." }, { "I rarely ask.", "This one rarely asks." },
                { "I proceed.", "This one proceeds." }, { "I asked.", "This one asked." },
                // v0.73.2: only the first reference in a sentence is "this one", later ones "it"
                { "I'm ashamed of striking you, %address, hot blood ruled my head.", "This one is ashamed of striking you, %address, hot blood ruled its head." },
                { "Forgive me for overstaying my welcome, %address, I spoke before I thought.", "Forgive this one for overstaying its welcome, %address, it spoke before it thought." },
                { "Sorry for the punch, I saw red.", "Sorry for the punch, this one saw red." },
                { "I'm sorry. I was wrong.", "This one is sorry. This one was wrong." },
                { "I wonder, am I late?", "This one wonders, is it late?" },
                { "I'm sorry, may I ask about my sword?", "This one is sorry, may it ask about its sword?" },
                { "I hurt myself, I've learned.", "This one hurt itself, it has learned." },
                { "Hmm... I think I will.", "Hmm... this one thinks it will." },
                // v0.75.1: I'd + participle = had; more irregular past forms
                { "I didn't even realise I'd done it.", "This one did not even realise it had done it." },
                { "I'd never seen it.", "This one had never seen it." },
                { "I'd like that.", "This one would like that." },
                { "I'd even ask.", "This one would even ask." },
                { "I swung too hard.", "This one swung too hard." },
                { "I knelt and wept.", "This one knelt and wept." },
            };
            for (int i = 0; i < cases.GetLength(0); i++)
            {
                string got = Convert(cases[i, 0]);
                if (got != cases[i, 1]) return "FAIL '" + cases[i, 0] + "' -> '" + got + "' (want '" + cases[i, 1] + "')";
            }
            // a path row after a header that already said "this one" (continuation)
            string[,] rows = {
                { "I'm ashamed of striking you, %address,...", "hot blood ruled my head.", "hot blood ruled its head." },
                { "Sorry for the punch,...", "I saw red.", "this one saw red." },
                { "I'm sorry. Sorry for the punch,...", "I saw red.", "this one saw red." },
                { "Forgive me,...", "I spoke before I thought.", "it spoke before it thought." },
            };
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                string got = Convert(rows[i, 1], true, OpenSentenceHasFirstPerson(rows[i, 0]));
                if (got != rows[i, 2]) return "FAIL row '" + rows[i, 0] + "' + '" + rows[i, 1] + "' -> '" + got + "' (want '" + rows[i, 2] + "')";
            }
            return "ok";
        }

        static string ThirdPerson(string v)
        {
            string r;
            string lv = v.ToLowerInvariant();
            if (lv.IndexOf('\'') >= 0) return v;   // v0.54.5: should've, could've ... never take -s
            if (Past.Contains(lv) && lv != "owe") return v;
            if (lv.EndsWith("ed") && lv.Length > 3 && !NotPastEd.Contains(lv)) return v;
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
                    else if (start && ch == 'i')   // v0.73.2: "it", "its", "itself" at a sentence start
                    {
                        int e = i; while (e < b.Length && char.IsLetter(b[e])) e++;
                        string wd = b.ToString(i, e - i);
                        if (wd == "it" || wd == "its" || wd == "itself") b[i] = 'I';
                    }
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
