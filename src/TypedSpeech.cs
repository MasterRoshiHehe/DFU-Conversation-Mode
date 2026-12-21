// Conversation Mode v0.20.0: typed speech.
// The NPC's line appears as if spoken: words come in breath groups, slow down at the end of a phrase,
// pause at commas, sentence ends and ellipses, sometimes hesitate before a long word. How an NPC talks
// (pace, phrase length, pauses, drawl, hesitation, unevenness) comes from a seed of the NPC's identity,
// so the same NPC always sounds the same and every NPC sounds a little different.
//
// The label lays out the FULL text (wrapping, centring, size are final from the first frame) and only
// draws the first N glyphs, so nothing jumps while the line types out.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game.UserInterface;

namespace ConversationMode
{
    // One NPC's way of speaking. All values are derived from the seed.
    public class SpeechVoice
    {
        public float Cps;            // characters per second at normal pace
        public float PhraseWords;    // mean words per breath group
        public float PhrasePause;    // short pause between breath groups
        public float CommaPause;
        public float SentencePause;
        public float EllipsisPause;
        public float Hesitancy;      // chance of a thinking beat before a long word / at a sentence start
        public float Drawl;          // how much the last word of a phrase is stretched (0.1 .. 0.8)
        public float Rush;           // how much the middle of a phrase speeds up (0 .. 0.35)
        public float Jitter;         // per-character unevenness (0.05 .. 0.3)

        public static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s ?? "") { h ^= ch; h *= 16777619; }
            return h;
        }

        public static SpeechVoice FromSeed(uint seed)
        {
            System.Random r = new System.Random((int)(seed & 0x7fffffff));
            Func<float, float, float> R = (a, b) => a + (float)r.NextDouble() * (b - a);
            SpeechVoice v = new SpeechVoice();
            // Most people sit near the middle; a few are clearly fast or slow talkers.
            // v0.20.1: wider spread (user: speeds must clearly differ per NPC), still more average than extreme.
            float pace = (float)((r.NextDouble() + r.NextDouble()) / 2.0);
            v.Cps = Mathf.Lerp(15f, 50f, pace);
            v.PhraseWords = R(2.5f, 6.5f);
            v.PhrasePause = R(0.05f, 0.22f);
            v.CommaPause = R(0.14f, 0.36f);
            v.SentencePause = R(0.32f, 0.70f);
            v.EllipsisPause = R(0.45f, 0.95f);
            v.Hesitancy = r.NextDouble() < 0.35 ? R(0.10f, 0.30f) : R(0f, 0.06f);
            v.Drawl = R(0.10f, 0.80f);
            v.Rush = R(0f, 0.35f);
            v.Jitter = R(0.05f, 0.30f);
            // Slow talkers pause a bit longer, fast talkers clip their pauses.
            float pauseScale = Mathf.Lerp(1.25f, 0.8f, pace);
            v.PhrasePause *= pauseScale; v.CommaPause *= pauseScale; v.SentencePause *= pauseScale; v.EllipsisPause *= pauseScale;
            return v;
        }

        // Reveal time (seconds from the start) of every glyph code.
        public float[] Schedule(int[] codes, uint lineSeed, float speed)
        {
            int n = codes.Length;
            float[] t = new float[n];
            if (n == 0) return t;
            System.Random r = new System.Random((int)(lineSeed & 0x7fffffff));
            Func<float> U = () => (float)r.NextDouble();
            speed = Mathf.Clamp(speed, 0.25f, 4f);

            // Words: [start, end) glyph ranges, plus what follows each word.
            var starts = new System.Collections.Generic.List<int>();
            var ends = new System.Collections.Generic.List<int>();
            for (int i = 0; i < n; i++)
            {
                bool sp = IsSpace(codes[i]);
                if (!sp && (i == 0 || IsSpace(codes[i - 1]))) starts.Add(i);
                if (!sp && (i == n - 1 || IsSpace(codes[i + 1]))) ends.Add(i + 1);
            }

            // Exclamations are said faster, questions lift and stretch the last word.
            float time = 0f;
            int wordInPhrase = 0;
            float phraseTarget = NextPhrase(U);
            int wi = 0;
            bool sentenceStart = true;
            for (int i = 0; i < n; i++)
            {
                int c = codes[i];
                if (IsSpace(c)) { t[i] = time; continue; }

                // Start of a word.
                if (wi < starts.Count && starts[wi] == i)
                {
                    int wEnd = ends[wi];
                    int letters = 0;
                    for (int k = i; k < wEnd; k++) if (char.IsLetter((char)codes[k])) letters++;
                    if (!sentenceStart && wordInPhrase >= phraseTarget && !EndsWithPause(codes, wi > 0 ? ends[wi - 1] : 0))
                    {
                        time += PhrasePause * (0.6f + 0.8f * U());
                        wordInPhrase = 0;
                        phraseTarget = NextPhrase(U);
                    }
                    if ((sentenceStart && U() < Hesitancy * 0.6f) || (letters >= 7 && U() < Hesitancy))
                        time += 0.15f + 0.3f * U();
                    sentenceStart = false;
                    wordInPhrase++;
                    wi++;
                }

                int cur = Mathf.Max(0, wi - 1);
                int ws = starts[cur], we = ends[cur];
                char sentEnd = SentenceEnd(codes, we);
                bool lastInPhrase = wordInPhrase >= phraseTarget || sentEnd != '\0' || IsPauseChar(LastChar(codes, we));

                // Pace across the breath group: a touch slow at the start, quicker in the middle, slower at the end.
                float pos = phraseTarget <= 1 ? 0.5f : Mathf.Clamp01((wordInPhrase - 1) / Mathf.Max(1f, phraseTarget - 1));
                float curve = 1f - Rush * Mathf.Sin(pos * Mathf.PI);
                float charDur = curve / Cps;
                if (lastInPhrase) charDur *= 1f + Drawl * Mathf.Clamp01((i - ws + 1f) / Mathf.Max(1, we - ws));
                if (sentEnd == '!') charDur *= 0.85f;
                if (sentEnd == '?' && lastInPhrase) charDur *= 1.15f;
                char ch = (char)c;
                if ("aeiouyAEIOUY".IndexOf(ch) >= 0) charDur *= 1.12f;
                else if (!char.IsLetterOrDigit(ch)) charDur *= 0.5f;
                charDur *= 1f + Jitter * (U() * 2f - 1f);
                time += Mathf.Max(0.004f, charDur);
                t[i] = time;

                // Pauses after punctuation (shown first, then the pause).
                if (i + 1 < n && !IsPauseChar((char)codes[i + 1]))
                {
                    float p = PauseAfter(codes, i);
                    if (p > 0f)
                    {
                        time += p * (0.75f + 0.5f * U());
                        wordInPhrase = 0;
                        phraseTarget = NextPhrase(U);
                        if (IsSentenceChar((char)c)) sentenceStart = true;
                    }
                }
            }
            for (int i = 0; i < n; i++) t[i] /= speed;
            return t;
        }

        float NextPhrase(Func<float> U)
        {
            return Mathf.Max(1f, Mathf.Round(PhraseWords * (0.6f + 0.8f * U())));
        }

        float PauseAfter(int[] codes, int i)
        {
            char c = (char)codes[i];
            // "..." or a lone ellipsis glyph
            if (c == '.' && i >= 2 && codes[i - 1] == '.' && codes[i - 2] == '.') return EllipsisPause;
            if (c == '.' && i + 1 < codes.Length && codes[i + 1] == '.') return 0f;
            if (c == '.' || c == '!' || c == '?') return SentencePause;
            if (c == ',' || c == ';') return CommaPause;
            if (c == ':') return CommaPause * 1.2f;
            if (c == '-' && (i + 1 >= codes.Length || IsSpace(codes[i + 1]))) return CommaPause * 1.2f;
            return 0f;
        }

        static bool IsSpace(int c) { return c == ' ' || c == '\n' || c == '\r' || c == '\t'; }
        static bool IsSentenceChar(char c) { return c == '.' || c == '!' || c == '?'; }
        static bool IsPauseChar(char c) { return IsSentenceChar(c) || c == ',' || c == ';' || c == ':' || c == '-'; }
        static char LastChar(int[] codes, int end) { return end > 0 ? (char)codes[end - 1] : '\0'; }

        static bool EndsWithPause(int[] codes, int end)
        {
            return IsPauseChar(LastChar(codes, end));
        }

        // Which sentence mark ends the word (".", "!", "?", possibly after a quote), else '\0'.
        static char SentenceEnd(int[] codes, int end)
        {
            for (int k = end - 1; k >= 0 && k >= end - 3; k--)
            {
                char c = (char)codes[k];
                if (IsSentenceChar(c)) return c;
                if (c != '"' && c != '\'' && c != ')') break;
            }
            return '\0';
        }
    }

    // A TextLabel that lays out its whole text but draws only the glyphs that have been "said".
    public class TypedLabel : TextLabel
    {
        public static bool TypingOn = true;   // Text > TypedSpeech
        public static float Speed = 1f;      // Text > TypingSpeed

        static FieldInfo layoutField, codeField;
        static bool reflected, reflectOk;

        float[] times;
        float startTime;
        bool complete = true;
        IList partial;
        int partialFilled;
        object boxedFrom, boxedFont;
        string boxedText;
        float boxedScale;
        readonly List<object> boxed = new List<object>();

        static bool Reflect()
        {
            if (reflected) return reflectOk;
            reflected = true;
            try
            {
                layoutField = typeof(TextLabel).GetField("glyphLayout", BindingFlags.Instance | BindingFlags.NonPublic);
                if (layoutField != null)
                {
                    Type elem = layoutField.FieldType.GetGenericArguments()[0];
                    codeField = elem.GetField("code", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
                reflectOk = layoutField != null && codeField != null;
            }
            catch (Exception e) { Debug.Log("[ConversationMode] Typed speech unavailable: " + e.Message); }
            if (!reflectOk) Debug.Log("[ConversationMode] Typed speech unavailable (TextLabel layout not found).");
            return reflectOk;
        }

        // Start typing the current text for this voice. Returns the seconds until the last glyph shows.
        public float Begin(string npcKey, float delay)
        {
            boxedFrom = null;
            times = null;
            complete = true;
            if (!TypingOn || string.IsNullOrEmpty(Text) || !Reflect())
                return 0f;
            IList full = layoutField.GetValue(this) as IList;
            if (full == null || full.Count == 0)
                return 0f;
            int[] codes = new int[full.Count];
            for (int i = 0; i < codes.Length; i++)
                codes[i] = (int)codeField.GetValue(full[i]);
            Codes = codes;
            char[] chars = new char[codes.Length];
            for (int i = 0; i < codes.Length; i++) chars[i] = (char)codes[i];
            CodesText = new string(chars);
            uint seed = SpeechVoice.Hash(string.IsNullOrEmpty(npcKey) ? "?" : npcKey);
            SpeechVoice voice = SpeechVoice.FromSeed(seed);
            bool styled = ReferenceEquals(this, ConversationLayout.Subtitle);   // v0.83.0: the subtitle's style sets typing speed + pauses
            times = voice.Schedule(codes, seed ^ SpeechVoice.Hash(Text), styled ? Speed * SubtitleStyle.TypeSpeed : Speed);
            if (styled) SubtitleStyle.AddPauses(times, codes, seed ^ SpeechVoice.Hash(Text));
            startTime = Time.unscaledTime + delay;
            complete = false;
            return delay + times[times.Length - 1];
        }

        public bool Typing
        {
            get
            {
                if (complete || times == null) return false;
                if (Time.unscaledTime - startTime >= times[times.Length - 1]) complete = true;
                return !complete;
            }
        }

        public void Complete() { complete = true; }

        // v0.39.2 (user: first talk after loading froze, then the greeting was already typed, no mouth or voice): time
        // lost in a long frame doesn't count as typing time.
        public void SkipLostTime(float seconds) { if (!complete && times != null && seconds > 0f) startTime += seconds; }

        // v0.29.0 lip sync: the laid-out glyphs as text, and how many of them show now.
        public int[] Codes;
        public string CodesText = "";
        public int RevealedNow { get { return Codes == null ? 0 : Revealed(Codes.Length); } }

        public float SecondsLeft
        {
            get { return Typing ? startTime + times[times.Length - 1] - Time.unscaledTime : 0f; }
        }

        int Revealed(int count)
        {
            if (!Typing || times == null || times.Length != count) return count;
            float e = Time.unscaledTime - startTime;
            int lo = 0, hi = times.Length;   // first index with time > e
            while (lo < hi) { int m = (lo + hi) / 2; if (times[m] <= e) lo = m + 1; else hi = m; }
            return lo;
        }

        public override void Draw()
        {
            if (!reflectOk || times == null || complete)
            {
                base.Draw();
                return;
            }
            IList full = layoutField.GetValue(this) as IList;
            int n = full != null ? Revealed(full.Count) : 0;
            if (full == null || n >= full.Count)
            {
                base.Draw();
                return;
            }
            if (partial == null)
                partial = (IList)Activator.CreateInstance(layoutField.FieldType);
            // v0.21.3: the glyphs are structs; reading them through IList boxes a copy each time. Box them once per
            // layout (it only changes when the text, font or scale changes) instead of every glyph every frame.
            if (!ReferenceEquals(boxedFrom, full) || boxed.Count != full.Count || !ReferenceEquals(boxedText, Text) || boxedScale != TextScale || !ReferenceEquals(boxedFont, Font))
            {
                boxedFrom = full;
                boxedText = Text;
                boxedScale = TextScale;
                boxedFont = Font;
                boxed.Clear();
                for (int i = 0; i < full.Count; i++)
                    boxed.Add(full[i]);
                partialFilled = 0;
                partial.Clear();
            }
            if (n < partialFilled)
            {
                partial.Clear();
                partialFilled = 0;
            }
            for (int i = partialFilled; i < n; i++)
                partial.Add(boxed[i]);
            partialFilled = n;
            layoutField.SetValue(this, partial);
            try
            {
                base.Draw();
            }
            finally
            {
                if (layoutField.GetValue(this) == partial)
                {
                    if (partial.Count == n)
                        layoutField.SetValue(this, full);
                    else
                    {
                        // The label re-laid itself out (window resized / scale changed) into our list: keep that.
                        IList fresh = (IList)Activator.CreateInstance(layoutField.FieldType);
                        foreach (object g in partial) fresh.Add(g);
                        layoutField.SetValue(this, fresh);
                        partial.Clear();
                        partialFilled = 0;
                        boxedFrom = null;
                    }
                }
            }
        }
    }
}
