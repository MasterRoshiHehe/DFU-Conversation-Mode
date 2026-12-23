// Lip sync (v0.29.0, user 2026-12-16): while an NPC line types out, a mouth shape drawn by the user (Rhubarb
// lip-sync shapes A-H, 16x16, bundled as CMMouth_A..CMMouth_H) is laid over the portrait's mouth, matched to the
// letters being typed. X (idle) = no overlay, the portrait's own mouth shows.
//
// Placement: NPC Flat Replacer JSON key "MouthOverlay" (written by the Weeberfall Editor), keyed here by the
// record's FlatPortrait, so every record using that portrait shares it:
//   "MouthOverlay": { "Upper": { "Neutral": { "X": 0.5, "Y": 0.62, "Size": 0.1, "Rotation": 0,
//                                             "Frames": { "3": { "X": .., "Y": .., "Size": .., "Rotation": .. } } },
//                                "Happy": {..}, "Angry": {..} },
//                     "Lower": { same } }
// X/Y = centre of the mouth square as fractions of the portrait image (0 = left/top), Size = side as a fraction of
// the portrait height, Rotation = degrees clockwise. Frames = overrides per Dynamic Portraits frame FILE number
// (the -N of the png). A part/mood without an entry has no mouth (moods are drawn differently: no fallback).
// The shown picture (part, mood, frame) comes from the frame's file name, via Dynamic Portraits' FrameName API
// (DP 1.6.0) or the texture's own name. Full notes: src/MouthOverlay/README.md.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using FullSerializer;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    public static class MouthOverlay
    {
        public static bool Enabled = true;            // Text > LipSync
        public static readonly object SlotKey = new object();
        internal static Mod mod;

        struct Place { public float X, Y, Size, Rot; }
        class Entry { public Place Base; public Dictionary<int, Place> Frames; }
        // portrait record -> "Upper|Neutral" -> entry
        static readonly Dictionary<int, Dictionary<string, Entry>> records = new Dictionary<int, Dictionary<string, Entry>>();
        // v0.78.0: "MouthOverlayCen" = mouth places on the record's censored portrait (Weeberfall Censored look)
        static readonly Dictionary<int, Dictionary<string, Entry>> recordsCen = new Dictionary<int, Dictionary<string, Entry>>();

        public static void Clear() { records.Clear(); recordsCen.Clear(); lastTex = null; }
        public static int Count { get { return records.Count; } }

        // ---------------- Loading ----------------
        public static void Parse(string text)
        {
            ParseKey(text, "MouthOverlay", records);
            if (!string.IsNullOrEmpty(text) && text.IndexOf("MouthOverlayCen", StringComparison.Ordinal) >= 0)
                ParseKey(text, "MouthOverlayCen", recordsCen);
        }

        static void ParseKey(string text, string key, Dictionary<int, Dictionary<string, Entry>> into)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(key, StringComparison.Ordinal) < 0)
                return;
            if (text[0] == '﻿') text = text.Substring(1);
            fsData data;
            if (fsJsonParser.Parse(text, out data).Failed || data == null || !data.IsList)
                return;
            foreach (fsData item in data.AsList)
            {
                if (item == null || !item.IsDictionary) continue;
                var d = item.AsDictionary;
                fsData mo, fp;
                if (!d.TryGetValue(key, out mo) || mo == null || !mo.IsDictionary) continue;
                if (!d.TryGetValue("FlatPortrait", out fp) || fp == null) continue;
                int portrait = fp.IsInt64 ? (int)fp.AsInt64 : fp.IsDouble ? (int)fp.AsDouble : fp.IsString && int.TryParse(fp.AsString, out portrait) ? portrait : -1;
                if (portrait < 0) continue;
                var parts = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
                foreach (var pkv in mo.AsDictionary)
                {
                    string part = Norm(pkv.Key, "Upper", "Lower");
                    if (part == null || pkv.Value == null || !pkv.Value.IsDictionary) continue;
                    foreach (var mkv in pkv.Value.AsDictionary)
                    {
                        string mood = Norm(mkv.Key, "Neutral", "Happy", "Angry");
                        if (mood == null || mkv.Value == null || !mkv.Value.IsDictionary) continue;
                        var md = mkv.Value.AsDictionary;
                        Entry e = new Entry();
                        if (!ReadPlace(md, default(Place), out e.Base)) continue;
                        fsData fr;
                        if (md.TryGetValue("Frames", out fr) && fr != null && fr.IsDictionary)
                            foreach (var fkv in fr.AsDictionary)
                            {
                                int f;
                                Place p;
                                if (int.TryParse(fkv.Key.Trim(), out f) && fkv.Value != null && fkv.Value.IsDictionary && ReadPlace(fkv.Value.AsDictionary, e.Base, out p))
                                {
                                    if (e.Frames == null) e.Frames = new Dictionary<int, Place>();
                                    e.Frames[f] = p;
                                }
                            }
                        parts[part + "|" + mood] = e;
                    }
                }
                if (parts.Count > 0) into[portrait] = parts;
            }
        }

        static string Norm(string key, params string[] names)
        {
            foreach (string n in names)
                if (string.Equals(key != null ? key.Trim() : null, n, StringComparison.OrdinalIgnoreCase)) return n;
            return null;
        }

        static bool ReadPlace(Dictionary<string, fsData> d, Place fallback, out Place p)
        {
            p = fallback;
            bool any = false;
            float v;
            if (Num(d, "X", out v)) { p.X = v; any = true; }
            if (Num(d, "Y", out v)) { p.Y = v; any = true; }
            if (Num(d, "Size", out v)) { p.Size = v; any = true; }
            if (Num(d, "Rotation", out v)) { p.Rot = v; any = true; }
            return any && p.Size > 0f;
        }

        static bool Num(Dictionary<string, fsData> d, string key, out float f)
        {
            f = 0f;
            foreach (var kv in d)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                {
                    if (kv.Value.IsDouble) { f = (float)kv.Value.AsDouble; return true; }
                    if (kv.Value.IsInt64) { f = kv.Value.AsInt64; return true; }
                    if (kv.Value.IsString) return float.TryParse(kv.Value.AsString, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f);
                }
            return false;
        }

        // ---------------- Which picture is shown ----------------
        static MethodInfo dpFrameName;
        static bool dpSearched;
        static readonly Regex NameRx = new Regex(@"^(?<cif>.+?\.(?:CIF|RCI))_(?<rec>\d+)(?<suf>(?:_[A-Za-z]+)*)-(?<f>\d+)$", RegexOptions.IgnoreCase);
        static Texture lastTex;
        static Entry lastEntry;
        static int lastFrame;
        static string lastWhy;
        static int lastGen;

        // v0.77.13 CM Auto Test (CMTest.MouthState): the lip-sync state of the portrait drawn last. Read-only.
        internal static Dictionary<string, string> TestState()
        {
            return new Dictionary<string, string>
            {
                { "Shape", shown.ToString() },                         // mouth shape on screen now, X = none
                { "Frame", lastFrame.ToString() },                     // portrait frame index the overlay was placed for
                { "HasEntry", lastEntry != null ? "1" : "0" },         // a MouthOverlay record matched that portrait part + mood
                { "Why", lastWhy ?? "" },                              // e.g. "portrait 182 Upper Neutral" or why none matched
                { "Records", records.Count.ToString() },
            };
        }

        internal static string FrameName(Texture tex)
        {
            if (!dpSearched)
            {
                dpSearched = true;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = a.GetType("DynamicPortraits.DynamicPortraitsMain", false); } catch { }
                    if (t == null) continue;
                    dpFrameName = t.GetMethod("FrameName", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(Texture) }, null);
                    break;
                }
                Debug.Log("[ConversationMode] Lip sync: " + records.Count + " portrait(s) with mouth placement; Dynamic Portraits frame names " + (dpFrameName != null ? "available." : "not available (DP 1.6.0+ needed for loose portrait files)."));
            }
            string n = null;
            if (dpFrameName != null)
                try { n = dpFrameName.Invoke(null, new object[] { tex }) as string; } catch { }
            return string.IsNullOrEmpty(n) ? tex.name : n;
        }

        static Entry Resolve(Texture tex, out int frame)
        {
            frame = 0;
            int g = CensorBridge.Generation;   // v0.78.0: look switched
            if (g != lastGen) { lastGen = g; lastTex = null; }
            if (tex == lastTex) { frame = lastFrame; return lastEntry; }
            lastTex = tex;
            lastEntry = null;
            lastFrame = 0;
            string why;
            Match m = NameRx.Match(FrameName(tex) ?? "");
            if (!m.Success) why = "frame name '" + (tex.name ?? "") + "' not recognised";
            else
            {
                int rec = int.Parse(m.Groups["rec"].Value);
                lastFrame = int.Parse(m.Groups["f"].Value);
                string suf = m.Groups["suf"].Value.ToLowerInvariant();
                // v0.78.0: a censored frame ("_Cen" in the loaded name, or DP's name of a censored portrait) uses MouthOverlayCen
                // v0.99.14 (censor step 3): in the Mixed look the loaded name says it (DP names censored frames "..._Cen-N");
                // a Lower borrowed from the regular set (sidecar CenLowerFrom) keeps its regular name and mouth places.
                bool cen = suf.EndsWith("_cen") || (CensorBridge.On && CensorBridge.IsCensoredPortrait(rec));
                if (suf.EndsWith("_cen")) suf = suf.Substring(0, suf.Length - 4);
                string part = suf.Contains("_low") ? "Lower" : "Upper";
                suf = suf.Replace("_low", "");
                string mood = suf == "" ? "Neutral" : suf == "_hap" ? "Happy" : suf == "_ang" ? "Angry" : null;   // reactions/overlays: none
                Dictionary<string, Entry> parts;
                if (mood == null) why = "reaction frame";
                else if (!(cen ? recordsCen : records).TryGetValue(rec, out parts)) why = "portrait " + rec + " has no " + (cen ? "MouthOverlayCen" : "MouthOverlay");
                else if (!parts.TryGetValue(part + "|" + mood, out lastEntry)) why = "portrait " + rec + " has no " + part + " " + mood + " mouth";
                else why = "portrait " + rec + " " + part + " " + mood;
            }
            if (why != lastWhy) { lastWhy = why; Debug.Log("[ConversationMode] Lip sync: " + why + "."); }
            frame = lastFrame;
            return lastEntry;
        }

        // ---------------- Shapes ----------------
        static readonly Dictionary<char, Texture2D> shapes = new Dictionary<char, Texture2D>();
        static Texture2D Shape(char c)
        {
            Texture2D t;
            if (shapes.TryGetValue(c, out t)) return t;
            try { t = mod != null ? mod.GetAsset<Texture2D>("CMMouth_" + c) : null; } catch { t = null; }
            if (t != null) { t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp; }
            else Debug.LogWarning("[ConversationMode] Lip sync: mouth shape CMMouth_" + c + " missing.");
            shapes[c] = t;
            return t;
        }

        // Rhubarb letters: A closed (P B M), B slightly open (K S T EE and most consonants), C open (EH AE),
        // D wide (AA), E rounded (AO ER), F puckered (UW OW W), G (F V), H (L), X idle.
        public static char ShapeAt(string s, int i)
        {
            if (string.IsNullOrEmpty(s) || i < 0 || i >= s.Length) return 'X';
            char c = char.ToLowerInvariant(s[i]);
            char p = i > 0 ? char.ToLowerInvariant(s[i - 1]) : ' ';
            char n = i + 1 < s.Length ? char.ToLowerInvariant(s[i + 1]) : ' ';
            if (!char.IsLetter(c)) return c == '\'' || c == '-' ? 'B' : 'X';
            // digraphs (both letters get the shape)
            if ((c == 'p' && n == 'h') || (c == 'h' && p == 'p')) return 'G';
            if ((c == 'o' && n == 'o') || (c == 'o' && p == 'o')) return 'F';
            if ((c == 'o' && (n == 'u' || n == 'w')) || ((c == 'u' || c == 'w') && p == 'o')) return 'F';
            if ((c == 'e' && (n == 'e' || n == 'a')) || ((c == 'e' || c == 'a') && p == 'e')) return 'B';
            if ((c == 'a' && (n == 'u' || n == 'w')) || ((c == 'u' || c == 'w') && p == 'a')) return 'E';
            if ((c == 'a' && (n == 'r' || n == 'h')) || (c == 'r' && p == 'a')) return 'D';
            if (((c == 'e' || c == 'i' || c == 'u' || c == 'o') && n == 'r') || (c == 'r' && (p == 'e' || p == 'i' || p == 'u' || p == 'o'))) return 'E';
            if (c == 'h' && (p == 's' || p == 'c' || p == 't')) return 'B';
            if (c == 'u' && p == 'q') return 'F';
            if (c == 'i' && !char.IsLetter(p) && !char.IsLetter(n)) return 'D';   // "I"
            if (c == 'e' && !char.IsLetter(n) && i >= 2 && char.IsLetter(p) && char.IsLetter(s[i - 2]) && "aeiouy".IndexOf(p) < 0)
                return ShapeAt(s, i - 1);   // silent final e ("like", "here")
            switch (c)
            {
                case 'p': case 'b': case 'm': return 'A';
                case 'f': case 'v': return 'G';
                case 'l': return 'H';
                case 'w': case 'u': return 'F';
                case 'o': return 'E';
                case 'a': return 'C';
                case 'e': return 'C';
                default: return 'B';   // i y and the other consonants
            }
        }

        const float MinHold = 0.065f;   // a shape stays at least this long (fast typing would flicker)
        static char shown = 'X';
        static float shownAt;

        // The shape for this frame from the typed subtitle (X = none).
        static char CurrentShape()
        {
            if (!Enabled || !TypedLabel.TypingOn) return 'X';
            TypedLabel sub = ConversationLayout.Subtitle;
            char want = 'X';
            if (sub != null && sub.Enabled && sub.Typing && sub.Codes != null)
            {
                want = ShapeAt(sub.CodesText, sub.RevealedNow - 1);
            }
            float now = Time.unscaledTime;
            if (want != shown && (now - shownAt >= MinHold || want == 'X' && shown == 'X'))
            {
                shown = want;
                shownAt = now;
            }
            return shown;
        }

        // From LitPanel.Draw for the main portrait layer, right after it was drawn/submitted.
        public static void Draw(Rect rect, Texture tex, float alpha, Color tint, bool inWorld)
        {
            if (!Enabled || tex == null || records.Count == 0) return;
            char c = CurrentShape();
            if (c == 'X') return;
            int frame;
            Entry e = Resolve(tex, out frame);
            if (e == null) return;
            Place p;
            if (e.Frames == null || !e.Frames.TryGetValue(frame, out p)) p = e.Base;
            Texture2D m = Shape(c);
            if (m == null) return;
            float h = p.Size * rect.height;
            float w = h * (tex.height > 0 ? rect.width / rect.height * tex.height / (float)tex.width : 1f) * m.width / (float)Mathf.Max(1, m.height);
            Rect r = new Rect(rect.x + p.X * rect.width - w * 0.5f, rect.y + p.Y * rect.height - h * 0.5f, w, h);
            if (inWorld)
            {
                if (InWorldPortrait.SkewWorld != null) return;   // old Skew framing: the portrait is not at its rect
                InWorldPortrait.Submit(SlotKey, r, m, alpha, p.Rot);
                return;
            }
            Matrix4x4 old = GUI.matrix;
            Color oc = GUI.color;
            if (p.Rot != 0f) GUIUtility.RotateAroundPivot(p.Rot, r.center);
            GUI.color = new Color(tint.r, tint.g, tint.b, alpha);
            GUI.DrawTexture(r, m, ScaleMode.StretchToFill, true);
            GUI.matrix = old;
            GUI.color = oc;
        }
    }
}
