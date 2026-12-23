// v0.83.0 tone-styled NPC subtitles (user go 2026-12-21 02:53, plan mods/ConversationMode/subtitle-styles/plan.md).
// Each new NPC subtitle gets one style from Web.txt [First:SubtitleStyle]: Shout | Raised | Shaky | Quiet | Whisper | None.
// The style comes from what produced the line, never from the text alone:
//   - the line section the picker took (CMTest.Picked reports every pick; the last one since the previous subtitle is used),
//     conditions LinePart:<any colon part of the section> and LineKey:<section prefix>;
//   - an optional writer tag "{Shout}" at the start of a line in any line file (stripped by the loader, never shown;
//     writers don't have to add any), condition WriterTag:<T>;
//   - the face mood set for this line (Face.Request / DpMood: Ang / Hap / none), condition Face:<Ang|Hap|None>;
//   - Exclaim (the line ends in "!") and every ordinary web condition (DayMood, archetype, Children, tone...).
// What a style does is Web rows too (Choice = the style): [Sum:SubtitleScale], [First:SubtitleCaps] (Yes/No),
// [Sum:SubtitleShake] (pixels) + [Sum:SubtitleShakeTime] (seconds, 0 = the whole line), [First:SubtitleGrey] (Yes/No),
// [Sum:SubtitleTypeSpeed], [Sum:SubtitlePause] (extra seconds at some word gaps), [Sum:SubtitleBarkVolume],
// [Sum:WhisperLeanScale] + [Sum:WhisperLeanTime] (Upper portrait comes closer, no FOV change).
// Only CM's own subtitle is styled; history, logbook and *actions* stay plain. Caps are applied after Txt.Clean (the no-caps
// rule still covers vanilla and other mods' text). Nothing is saved. Settings Text > SubtitleStyles (+ sub-toggles).
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ConversationMode
{
    public static class SubtitleStyle
    {
        public static bool On = true, CapsOn = true, SizeOn = true, GreyOn = true, ShakeOn = true, VoiceOn = true, LeanOn = true;
        public static Color Grey = new Color(0.66f, 0.66f, 0.64f);

        static readonly List<string> picks = new List<string>();                      // sections picked since the last subtitle
        static readonly List<KeyValuePair<string, string>> tagged = new List<KeyValuePair<string, string>>();   // plain text part -> writer tag
        static string faceNow;        // face mood noted since the last subtitle ("Ang", "Hap", "" = neutral, null = none set)

        // The style of the subtitle now showing.
        public static string Style = "None";
        public static string Section, WriterTag;
        public static bool Exclaim, Caps, GreyText;
        public static float Scale = 1f, Shake, ShakeTime, TypeSpeed = 1f, Pause, Volume = 1f;
        static float lineStart;
        static string lineFace;

        // Whisper lean-in: eased portrait scale.
        static float leanWant = 1f, leanNow = 1f, leanTime = 0.35f;

        public static void NotePick(string section)
        {
            if (string.IsNullOrEmpty(section)) return;
            if (picks.Count >= 16) picks.RemoveAt(0);
            picks.Add(section);
        }

        public static void NoteFace(string mood) { faceNow = mood ?? ""; }

        // Loader hook: "{Shout} Get out!" -> "Get out!", remembering the tag for the line's plain text.
        static readonly string[] Tags = { "Shout", "Raised", "Shaky", "Quiet", "Whisper", "None" };
        public static string StripTags(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return text;
            var sb = new StringBuilder(text.Length);
            foreach (string raw in text.Split('\n'))
            {
                string l = raw;
                string t = l.TrimStart();
                if (t.StartsWith("{"))
                {
                    int close = t.IndexOf('}');
                    string tag = close > 1 ? t.Substring(1, close - 1).Trim() : null;
                    string known = null;
                    if (tag != null) foreach (string k in Tags) if (string.Equals(k, tag, StringComparison.OrdinalIgnoreCase)) known = k;
                    if (known != null)
                    {
                        l = t.Substring(close + 1).TrimStart();
                        string part = PlainPart(l);
                        if (part != null && tagged.Count < 4000) tagged.Add(new KeyValuePair<string, string>(part, known));
                    }
                }
                sb.Append(l).Append('\n');
            }
            if (sb.Length > 0) sb.Length--;
            return sb.ToString();
        }

        // The longest run of the line without %codes (what still matches after the codes are filled in), at least 8 letters.
        static string PlainPart(string line)
        {
            string best = null;
            foreach (string seg in System.Text.RegularExpressions.Regex.Split(line ?? "", @"%[A-Za-z0-9]+|\{[^}]*\}|\*[^*]*\*"))
            {
                string s = seg.Trim();
                if (s.Length >= 8 && (best == null || s.Length > best.Length)) best = s;
            }
            return best;
        }

        static string TagFor(string shown)
        {
            if (tagged.Count == 0 || string.IsNullOrEmpty(shown)) return null;
            foreach (var kv in tagged)
                if (shown.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0) return kv.Value;
            return null;
        }

        // Condition values for Web.cs.
        internal static bool LinePart(string arg)
        {
            if (string.IsNullOrEmpty(Section) || string.IsNullOrEmpty(arg)) return false;
            foreach (string p in Section.Split(':')) if (string.Equals(p, arg, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        internal static bool LineKey(string arg) { return !string.IsNullOrEmpty(Section) && arg != null && Section.StartsWith(arg, StringComparison.OrdinalIgnoreCase); }
        internal static bool HasWriterTag(string arg) { return WriterTag != null && string.Equals(WriterTag, arg, StringComparison.OrdinalIgnoreCase); }
        internal static bool Face(string arg)
        {
            string f = string.IsNullOrEmpty(lineFace) ? "None" : lineFace;
            return string.Equals(f, arg, StringComparison.OrdinalIgnoreCase);
        }

        // A new NPC subtitle (called once per line from ConversationLayout.UpdateSubtitle, before typing starts).
        public static void OnNewLine(SocialContext c, string shown)
        {
            string section = picks.Count > 0 ? picks[picks.Count - 1] : null;
            string face = faceNow;
            picks.Clear();
            faceNow = null;
            Apply(c, section, TagFor(shown), face, (shown ?? "").TrimEnd().EndsWith("!"));
            try { global::ConversationMode.Face.OnLine(c, shown); } catch { }   // v0.87.1 face engine step 2: the face follows the line's mood key
        }

        // Works the style out (also used by the self-test). Plain values when styles are off.
        internal static void Apply(SocialContext c, string section, string writerTag, string face, bool exclaim)
        {
            Section = section; WriterTag = writerTag; lineFace = face; Exclaim = exclaim;
            Style = "None";
            Scale = 1f; Shake = 0f; ShakeTime = 0f; TypeSpeed = 1f; Pause = 0f; Volume = 1f; Caps = false; GreyText = false;
            lineStart = Time.unscaledTime;
            if (On)
            {
                try
                {
                    int tone = -1; try { tone = ConversationModeMain.CurTone(); } catch { }
                    string s = Web.FirstWord("SubtitleStyle", c, "None", null, tone);
                    Style = string.IsNullOrEmpty(s) ? "None" : s;
                    if (Style != "None")
                    {
                        if (SizeOn) Scale = Mathf.Clamp(Web.Sum("SubtitleScale", c, 1f, Web.NoBuiltIn, null, -1, Style), 0.6f, 1.6f);
                        if (CapsOn) Caps = Web.FirstWord("SubtitleCaps", c, "No", null, -1, Style) == "Yes";
                        if (ShakeOn)
                        {
                            Shake = Mathf.Clamp(Web.Sum("SubtitleShake", c, 0f, Web.NoBuiltIn, null, -1, Style), 0f, 6f);
                            ShakeTime = Mathf.Clamp(Web.Sum("SubtitleShakeTime", c, 0f, Web.NoBuiltIn, null, -1, Style), 0f, 10f);
                        }
                        if (GreyOn) GreyText = Web.FirstWord("SubtitleGrey", c, "No", null, -1, Style) == "Yes";
                        if (VoiceOn)
                        {
                            TypeSpeed = Mathf.Clamp(Web.Sum("SubtitleTypeSpeed", c, 1f, Web.NoBuiltIn, null, -1, Style), 0.4f, 2.5f);
                            Pause = Mathf.Clamp(Web.Sum("SubtitlePause", c, 0f, Web.NoBuiltIn, null, -1, Style), 0f, 1f);
                            Volume = Mathf.Clamp(Web.Sum("SubtitleBarkVolume", c, 1f, Web.NoBuiltIn, null, -1, Style), 0f, 2f);
                        }
                    }
                }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] Subtitle style failed: " + e.Message); Style = "None"; }
            }
            leanWant = 1f;
            if (On && LeanOn && Style != "None")
            {
                try
                {
                    leanWant = Mathf.Clamp(Web.Sum("WhisperLeanScale", c, 1f, Web.NoBuiltIn, null, -1, Style), 1f, 1.5f);
                    leanTime = Mathf.Clamp(Web.Sum("WhisperLeanTime", c, 0.35f, Web.NoBuiltIn, null, -1, Style), 0.05f, 3f);
                }
                catch { leanWant = 1f; }
            }
            if (ConversationModeMain.Instance != null && ConversationModeMain.Instance.DebugLogOn)
                Debug.Log("[ConversationMode] Subtitle style " + Style + " (section " + (section ?? "-") + ", tag " + (writerTag ?? "-") + ", face " + (face ?? "-") + (exclaim ? ", !" : "") + ").");
        }

        // The talk closed (or the line ended with nothing styled after it): plain again, portrait eases back.
        public static void Reset()
        {
            Style = "None"; Section = null; WriterTag = null; lineFace = null; Exclaim = false;
            Scale = 1f; Shake = 0f; ShakeTime = 0f; TypeSpeed = 1f; Pause = 0f; Volume = 1f; Caps = false; GreyText = false;
            leanWant = 1f;
            picks.Clear();
            faceNow = null;
        }
        public static void ResetNow() { Reset(); leanNow = 1f; }

        // Caps after Txt.Clean (the subtitle only).
        public static string StyleText(string cleaned)
        {
            if (!Caps || string.IsNullOrEmpty(cleaned)) return cleaned;
            return cleaned.ToUpperInvariant();
        }

        // Whole-line offset: a burst that fades (ShakeTime > 0) or a tremble for the whole line (ShakeTime 0).
        public static Vector2 ShakeOffset()
        {
            if (Shake <= 0f) return Vector2.zero;
            float t = Time.unscaledTime - lineStart;
            float amp = Shake;
            if (ShakeTime > 0f)
            {
                if (t >= ShakeTime) return Vector2.zero;
                amp *= 1f - t / ShakeTime;
            }
            float x = (Mathf.PerlinNoise(t * 22f, 0.3f) - 0.5f) * 2f * amp;
            float y = (Mathf.PerlinNoise(0.7f, t * 22f) - 0.5f) * 2f * amp;
            return new Vector2(Mathf.Round(x), Mathf.Round(y));
        }

        // Extra reveal time at some word gaps (shaky speech): seeded by the line so it stays the same line to line.
        public static void AddPauses(float[] times, int[] codes, uint seed)
        {
            if (Pause <= 0f || times == null || codes == null || times.Length != codes.Length) return;
            float add = 0f;
            uint h = seed | 1u;
            for (int i = 0; i < times.Length; i++)
            {
                if (i > 0 && codes[i - 1] == ' ' && codes[i] != ' ')
                {
                    h = h * 1664525u + 1013904223u;
                    if ((h >> 24) % 100 < 35) add += Pause * (0.5f + ((h >> 8) & 255) / 255f);
                }
                times[i] += add;
            }
        }

        // Called every portrait render: the eased lean scale (1 = none). Upper portraits only.
        public static float LeanScale()
        {
            float target = ConversationLayout.PortraitIsLower || Social.Current == null ? 1f : leanWant;
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 4f / Mathf.Max(0.05f, leanTime));   // eased in/out
            leanNow = Mathf.Lerp(leanNow, target, k);
            if (Mathf.Abs(leanNow - target) < 0.0005f) leanNow = target;
            return leanNow;
        }

        // Self-test: sample sections -> expected styles, caps after Clean, reset, tag strip.
        public static string TestRun(SocialContext c)
        {
            bool was = On, wasCaps = CapsOn;
            string saveSection = Section, saveTag = WriterTag, saveFace = lineFace, saveStyle = Style;
            bool saveEx = Exclaim;
            try
            {
                On = true; CapsOn = true;
                var cases = new[]
                {
                    new[] { "Retaliation:ThrowOut:Angry", "", "", "Shout" },
                    new[] { "Witness:Avenge:Punch:StruckNpc", "", "", "Shout" },
                    new[] { "Witness:Avenge:Scold:StruckNpc", "", "", "None|Raised|Quiet|Shaky" },
                    new[] { "Context:Punch:Angry", "", "Ang", "Shout" },
                    new[] { "Witness:Fear:Heard", "", "", "Shaky" },
                    new[] { "Idle:Neutral:3", "Whisper", "", "Whisper" },
                    new[] { "Greeting:Happy", "", "", "None|Quiet" },
                };
                foreach (string[] k in cases)
                {
                    Apply(c, k[0], k[1].Length > 0 ? k[1] : null, k[2].Length > 0 ? k[2] : null, false);
                    bool ok = false;
                    foreach (string want in k[3].Split('|')) if (Style == want) ok = true;
                    if (Web.Is("Children", c) && Style != "None") ok = true;   // child rows may soften
                    if (!ok) return k[0] + (k[1].Length > 0 ? " {" + k[1] + "}" : "") + " gave " + Style + ", wanted " + k[3];
                }
                Apply(c, null, "Shout", null, true);
                if (Style == "Shout")
                {
                    if (StyleText(Txt.Clean("Get out of here")) != "GET OUT OF HERE") return "shout caps lost after Clean";
                    if (SizeOn && Scale <= 1f) return "shout not bigger";
                }
                Apply(c, null, "Whisper", null, false);
                if (Style == "Whisper" && GreyOn && !GreyText) return "whisper not grey";
                if (Style == "Whisper" && LeanOn && leanWant <= 1f) return "whisper has no lean-in";
                Apply(c, null, null, null, false);
                if (Style != "None" && !Web.Is("Children", c)) { /* DayMood / web rows may style a plain line */ }
                Reset();
                if (Style != "None" || Scale != 1f || Caps || GreyText || Volume != 1f) return "reset left a style";
                string s = StripTags("{Shout} Get out of my shop, %ra!\nPlain line here.");
                if (s.IndexOf('{') >= 0 || !s.StartsWith("Get out of my shop")) return "writer tag not stripped: " + s;
                if (TagFor("Get out of my shop, Breton!") != "Shout") return "writer tag not found again";
                tagged.RemoveAt(tagged.Count - 1);
                return "ok";
            }
            finally
            {
                On = was; CapsOn = wasCaps;
                Section = saveSection; WriterTag = saveTag; lineFace = saveFace; Style = saveStyle; Exclaim = saveEx;
                Reset();
            }
        }
    }
}
