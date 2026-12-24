// v0.99.38 A.S.S. (Animated Screen Sequences), user go 2026-12-23 (spec research/ass-spec.md, decisions research/ass-plan.md).
// An isolated module: scene data + loader (class Ass), record links, the talk row and the player (this file), the camera
// view (AssView.cs). Scenes are made in the Weeberfall Editor's A.S.S. workspace:
//   settings  StreamingAssets/ConversationMode/ASS/<name>.json  (loose, format 1: see ass_scene.py in the dev tool)
//   frames    <name>_<stage>-<n>.png; sounds <name>_<stage>[_<n>].bytes, music <name>[_<stage>]_music.bytes (+ _SD copies):
//             plain WAV files kept as raw bytes and made into clips here (AudioClip.Create), because loading a bundled
//             AudioClip in the middle of a talk once crashed the game (RaceBarks v0.67.8). All packed into the Weeberfall
//             .dfmod and found in the mod bundles by name. A scene with a missing frame is skipped.
//   link      sidecar key "ASS" (list of scene names) on the NPC's record; "ASSCen" for the censored look.
// The player: a talk row (menu category Together, sentence path "Shall we..." > the scene's own words) asks; Web decides
// ([First:AssAnswer]: Yes / Later / No). The scene runs inside the open talk: the world is already paused, the talk UI is
// held hidden (ConversationLayout.AssHold), frames are drawn where the portrait is drawn (in-world, lit, or flat), stage
// by stage: assets load per stage (behind the fade when there is one) and the stage before is freed. Subtitles = the talk's
// own subtitle; the right panel shows a stage's own choices, else timed replies to the NPC's lines ([List:AssReplies]).
// Esc = skip the stage, hold Esc = leave. No saving while a scene runs. Outcomes: [Sum:OpinionChange] AssDone / AssLeft /
// AssBad + the event stream (AssScene, AssSceneLewd, AssSceneBad: memory, witnesses, cooldown). Adults only (code guard),
// never for a quest NPC, never with enemies near, Censored mode = SFW scenes only. Setting Immersive > ASS.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Entity;
using DaggerfallWorkshop.Game.Serialization;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.Utility.ModSupport;
using FullSerializer;

namespace ConversationMode
{
    public class AssSound { public int Frame; public string Sound; }
    public class AssBreak { public int Frame; public string Key, Line; public bool Pause; }
    public class AssChoice { public string Text, Goto; public bool Bad; }
    public class AssFade { public bool On; public Color Colour = Color.black; public float Time; }

    public class AssStage
    {
        public string Id = "", Label = "";
        public List<string> Frames = new List<string>();
        public List<int> Holds = new List<int>();
        public float Fps = 5f;
        public string Loop = "Loop";            // Loop | Once | PingPong
        public string Advance = "Loops";        // Loops | Seconds | Click | LineEnd | Choice
        public float Count = 1f;
        public string Next = "";                // "" next in the list | "End" | a stage Id
        public string Transition = "Cut";       // Cut | Fade | Crossfade
        public float TransitionTime = 0.5f;
        public float Pitch, Height, Roll;       // the player's view during the stage
        public string Fit = "Height", Anchor = "Centre";
        public bool Lit = true;
        public string Music = "", LoopSound = "", Tag = "";
        public List<AssSound> Sounds = new List<AssSound>();
        public List<AssBreak> Breaks = new List<AssBreak>();
        public bool RandomOn; public float RandomEvery = 8f; public List<string> RandomLines = new List<string>();
        public List<AssChoice> Choices = new List<AssChoice>();
        public int ChoiceFrame;
    }

    public class AssVariant
    {
        public string Gender = "Any", Race = "Any";
        public List<AssStage> Stages = new List<AssStage>();
    }

    public class AssScene
    {
        public string Name = "", Kind = "NSFW", Trigger = "Talk", Ask = "", Music = "";
        public float Hours, GameMusic = 30f;
        public AssFade FadeIn = new AssFade(), FadeOut = new AssFade();
        public List<AssVariant> Variants = new List<AssVariant>();
        public string Root;                     // dev play (game link): loose files under <Root>/<Name>/{Textures,Sounds}
        public bool Nsfw { get { return !string.Equals(Kind, "SFW", StringComparison.OrdinalIgnoreCase); } }
    }

    public static class Ass
    {
        public static bool Enabled = true;      // Immersive > ASS
        public const string Folder = "ASS";
        public const float MaxPitch = 85f, MaxRoll = 90f, MaxHeight = 1.5f;

        // Installed content, the same in every save (GameMemory: Shared).
        internal static readonly Dictionary<string, AssScene> sceneCache = new Dictionary<string, AssScene>(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<string, long> sceneStamp = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        internal static readonly Dictionary<string, bool> usable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // This game's memory (GameMemory: PerSave): world seconds a scene with this NPC last ended, and how.
        internal static readonly Dictionary<string, double> lastEnd = new Dictionary<string, double>();
        internal static readonly Dictionary<string, int> lastBad = new Dictionary<string, int>();

        public static void Reset() { lastEnd.Clear(); lastBad.Clear(); }
        public static void ClearCache() { sceneCache.Clear(); sceneStamp.Clear(); usable.Clear(); }

        public static string SceneFolder()
        {
            return Path.Combine(Path.Combine(Application.streamingAssetsPath, NpcSidecar.Folder), Folder);
        }

        // ---------------- reading ----------------
        static string Str(Dictionary<string, fsData> d, string key, string fallback)
        {
            fsData v;
            return d != null && d.TryGetValue(key, out v) && v != null && v.IsString ? v.AsString : fallback;
        }
        static float Num(Dictionary<string, fsData> d, string key, float fallback)
        {
            fsData v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v.IsInt64) return v.AsInt64;
            if (v.IsDouble) return (float)v.AsDouble;
            float f;
            if (v.IsString && float.TryParse(v.AsString, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) return f;
            return fallback;
        }
        static bool Flag(Dictionary<string, fsData> d, string key, bool fallback)
        {
            fsData v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v.IsBool) return v.AsBool;
            if (v.IsInt64) return v.AsInt64 != 0;
            return fallback;
        }
        static Dictionary<string, fsData> Dict(Dictionary<string, fsData> d, string key)
        {
            fsData v;
            return d != null && d.TryGetValue(key, out v) && v != null && v.IsDictionary ? v.AsDictionary : null;
        }
        static List<fsData> Items(Dictionary<string, fsData> d, string key)
        {
            fsData v;
            return d != null && d.TryGetValue(key, out v) && v != null && v.IsList ? v.AsList : new List<fsData>();
        }
        static string Pick(string v, string fallback, params string[] allowed)
        {
            foreach (string a in allowed) if (string.Equals(a, v, StringComparison.OrdinalIgnoreCase)) return a;
            return fallback;
        }
        static AssFade Fade(Dictionary<string, fsData> d)
        {
            var f = new AssFade();
            if (d == null) return f;
            f.On = Flag(d, "On", false);
            f.Time = Mathf.Clamp(Num(d, "Time", 0.8f), 0f, 10f);
            f.Colour = HexColour(Str(d, "Colour", "000000"));
            return f;
        }

        /// <summary>"rrggbb" (or "#rrggbb") as a colour; black when it is not one.</summary>
        public static Color HexColour(string hex)
        {
            hex = (hex ?? "").Trim().TrimStart('#');
            int v;
            if (hex.Length != 6 || !int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v)) return Color.black;
            return new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
        }

        /// <summary>A scene from its settings text (format 1). Null + why when it cannot be read.</summary>
        public static AssScene Parse(string text, out string why)
        {
            why = null;
            if (string.IsNullOrEmpty(text)) { why = "empty file"; return null; }
            if (text[0] == '\uFEFF') text = text.Substring(1);
            fsData data;
            if (fsJsonParser.Parse(text, out data).Failed || data == null || !data.IsDictionary) { why = "not a JSON object"; return null; }
            var d = data.AsDictionary;
            var s = new AssScene();
            s.Name = Str(d, "Name", "").Trim();
            s.Kind = Pick(Str(d, "Kind", "NSFW"), "NSFW", "NSFW", "SFW");
            s.Trigger = Str(d, "Trigger", "Talk");
            s.Ask = Str(d, "Ask", "").Trim();
            s.Music = Str(d, "Music", "").Trim();
            s.Hours = Mathf.Clamp(Num(d, "Hours", 0f), 0f, 72f);
            s.GameMusic = Mathf.Clamp(Num(d, "GameMusic", 30f), 0f, 100f);
            s.FadeIn = Fade(Dict(d, "FadeIn"));
            s.FadeOut = Fade(Dict(d, "FadeOut"));
            foreach (fsData vi in Items(d, "Variants"))
            {
                if (vi == null || !vi.IsDictionary) continue;
                var vd = vi.AsDictionary;
                var v = new AssVariant { Gender = Pick(Str(vd, "Gender", "Any"), "Any", "Any", "Male", "Female"), Race = Str(vd, "Race", "Any").Trim() };
                if (v.Race.Length == 0) v.Race = "Any";
                foreach (fsData si in Items(vd, "Stages"))
                {
                    if (si == null || !si.IsDictionary) continue;
                    var sd = si.AsDictionary;
                    var t = new AssStage();
                    t.Id = Str(sd, "Id", "").Trim();
                    t.Label = Str(sd, "Label", "");
                    foreach (fsData f in Items(sd, "Frames")) if (f != null && f.IsString && f.AsString.Trim().Length > 0) t.Frames.Add(f.AsString.Trim());
                    List<fsData> holds = Items(sd, "Holds");
                    for (int i = 0; i < t.Frames.Count; i++)
                    {
                        int h = 1;
                        if (i < holds.Count && holds[i] != null) h = holds[i].IsInt64 ? (int)holds[i].AsInt64 : holds[i].IsDouble ? (int)holds[i].AsDouble : 1;
                        t.Holds.Add(Mathf.Clamp(h, 1, 999));
                    }
                    t.Fps = Mathf.Clamp(Num(sd, "Fps", 5f), 0.1f, 60f);
                    t.Loop = Pick(Str(sd, "Loop", "Loop"), "Loop", "Loop", "Once", "PingPong");
                    t.Advance = Pick(Str(sd, "Advance", "Loops"), "Loops", "Loops", "Seconds", "Click", "LineEnd", "Choice");
                    t.Count = Mathf.Clamp(Num(sd, "Count", 2f), 0.1f, 9999f);
                    t.Next = Str(sd, "Next", "").Trim();
                    t.Transition = Pick(Str(sd, "Transition", "Cut"), "Cut", "Cut", "Fade", "Crossfade");
                    t.TransitionTime = Mathf.Clamp(Num(sd, "TransitionTime", 0.5f), 0f, 10f);
                    var view = Dict(sd, "View");
                    t.Pitch = Mathf.Clamp(Num(view, "Pitch", 0f), -MaxPitch, MaxPitch);
                    t.Height = Mathf.Clamp(Num(view, "Height", 0f), -MaxHeight, MaxHeight);
                    t.Roll = Mathf.Clamp(Num(view, "Roll", 0f), -MaxRoll, MaxRoll);
                    t.Fit = Pick(Str(sd, "Fit", "Height"), "Height", "Height", "Fill", "Stretch");
                    t.Anchor = Pick(Str(sd, "Anchor", "Centre"), "Centre", "Centre", "Left", "Right", "Top", "Bottom");
                    t.Lit = Flag(sd, "Lit", true);
                    t.Music = Str(sd, "Music", "").Trim();
                    t.LoopSound = Str(sd, "LoopSound", "").Trim();
                    t.Tag = Str(sd, "Tag", "").Trim().Replace(" ", "");
                    foreach (fsData x in Items(sd, "Sounds"))
                        if (x != null && x.IsDictionary && Str(x.AsDictionary, "Sound", "").Trim().Length > 0)
                            t.Sounds.Add(new AssSound { Frame = (int)Num(x.AsDictionary, "Frame", 0f), Sound = Str(x.AsDictionary, "Sound", "").Trim() });
                    foreach (fsData x in Items(sd, "Breaks"))
                        if (x != null && x.IsDictionary)
                        {
                            var b = new AssBreak { Frame = (int)Num(x.AsDictionary, "Frame", 0f), Key = Str(x.AsDictionary, "Key", "").Trim(),
                                Line = Str(x.AsDictionary, "Line", "").Trim(), Pause = Flag(x.AsDictionary, "Pause", true) };
                            if (b.Key.Length > 0 || b.Line.Length > 0) t.Breaks.Add(b);
                        }
                    var rnd = Dict(sd, "Random");
                    t.RandomOn = Flag(rnd, "On", false);
                    t.RandomEvery = Mathf.Clamp(Num(rnd, "Every", 8f), 1f, 600f);
                    foreach (fsData x in Items(rnd, "Lines")) if (x != null && x.IsString && x.AsString.Trim().Length > 0) t.RandomLines.Add(x.AsString.Trim());
                    foreach (fsData x in Items(sd, "Choices"))
                        if (x != null && x.IsDictionary)
                            t.Choices.Add(new AssChoice { Text = Str(x.AsDictionary, "Text", "").Trim(), Goto = Str(x.AsDictionary, "Goto", "").Trim(), Bad = Flag(x.AsDictionary, "Bad", false) });
                    t.ChoiceFrame = Mathf.Max(0, (int)Num(sd, "ChoiceFrame", 0f));
                    v.Stages.Add(t);
                }
                s.Variants.Add(v);
            }
            if (s.Variants.Count == 0) { why = "no variants"; return null; }
            return s;
        }

        /// <summary>The scene called `name` from the loose settings folder (cached by the file's time stamp), or null.</summary>
        public static AssScene Load(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            name = name.Trim();
            string path = Path.Combine(SceneFolder(), name + ".json");
            long stamp;
            try
            {
                if (!File.Exists(path))
                {
                    if (!sceneCache.ContainsKey(name)) { sceneCache[name] = null; sceneStamp[name] = 0; Debug.Log("[ConversationMode] A.S.S.: scene '" + name + "' has no settings file (" + path + ")."); }
                    return null;
                }
                stamp = File.GetLastWriteTimeUtc(path).Ticks;
            }
            catch { return null; }
            AssScene s; long old;
            if (sceneCache.TryGetValue(name, out s) && sceneStamp.TryGetValue(name, out old) && old == stamp) return s;
            s = null;
            try
            {
                string why;
                s = Parse(File.ReadAllText(path), out why);
                if (s == null) Debug.LogWarning("[ConversationMode] A.S.S.: scene '" + name + "' not usable: " + why + ".");
                else
                {
                    if (s.Name.Length == 0) s.Name = name;
                    Debug.Log(string.Format("[ConversationMode] A.S.S.: scene '{0}' read ({1}, {2} variant(s)).", s.Name, s.Kind, s.Variants.Count));
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: scene '" + name + "' not read: " + e.Message); }
            sceneCache[name] = s; sceneStamp[name] = stamp;
            foreach (string k in new List<string>(usable.Keys)) if (k.StartsWith(name + "|", StringComparison.OrdinalIgnoreCase)) usable.Remove(k);
            return s;
        }

        // ---------------- variants ----------------
        static string RaceKey(string r) { return (r ?? "").Replace(" ", "").Replace("-", "").ToLowerInvariant(); }

        /// <summary>The variant for this player: race + gender, then gender, then any (spec order). Null = none fits.</summary>
        public static AssVariant PickVariant(AssScene s, string gender, string race)
        {
            if (s == null) return null;
            AssVariant best = null; int bestScore = -1;
            foreach (AssVariant v in s.Variants)
            {
                bool anyG = v.Gender == "Any", anyR = RaceKey(v.Race) == "any";
                if (!anyG && !string.Equals(v.Gender, gender, StringComparison.OrdinalIgnoreCase)) continue;
                if (!anyR && RaceKey(v.Race) != RaceKey(race)) continue;
                int score = (!anyR && !anyG ? 3 : !anyG ? 2 : !anyR ? 1 : 0);
                if (score > bestScore) { best = v; bestScore = score; }
            }
            return best;
        }

        public static AssStage StageById(AssVariant v, string id)
        {
            if (v == null || string.IsNullOrEmpty(id)) return null;
            foreach (AssStage t in v.Stages) if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        // ---------------- assets ----------------
        public static bool InBundles(string asset)
        {
            if (string.IsNullOrEmpty(asset) || ModManager.Instance == null) return false;
            foreach (Mod m in ModManager.Instance.Mods)
            {
                try { if (m != null && m.Enabled && m.AssetBundle != null && m.AssetBundle.Contains(asset)) return true; }
                catch { }
            }
            return false;
        }

        /// <summary>Every frame of the variant is in a mod bundle and it has something to show (spec: a scene with missing
        /// frames is skipped, so Conversation Mode without the Weeberfall mod shows no broken scenes).</summary>
        public static bool Usable(AssScene s, AssVariant v)
        {
            if (s == null || v == null) return false;
            if (s.Root != null) return true;   // dev play reads loose files; a missing one is reported when it loads
            string key = s.Name + "|" + s.Variants.IndexOf(v);
            bool ok;
            if (usable.TryGetValue(key, out ok)) return ok;
            ok = false; string missing = null; int frames = 0;
            foreach (AssStage t in v.Stages)
                foreach (string f in t.Frames) { frames++; if (missing == null && !InBundles(f)) missing = f; }
            ok = frames > 0 && missing == null;
            if (!ok) Debug.Log("[ConversationMode] A.S.S.: scene '" + s.Name + "' skipped: " + (frames == 0 ? "no frames" : "frame '" + missing + "' is in no loaded mod") + ".");
            usable[key] = ok;
            return ok;
        }

        // ---------------- timing (the same rules as the editor's preview, ass_scene.py TIMING) ----------------
        public static List<int> PassOrder(AssStage t)
        {
            var o = new List<int>();
            int n = t.Frames.Count;
            for (int i = 0; i < n; i++) o.Add(i);
            if (t.Loop == "PingPong" && n > 2) for (int i = n - 2; i >= 1; i--) o.Add(i);
            return o;
        }
        public static int PassTicks(AssStage t)
        {
            int n = 0;
            foreach (int i in PassOrder(t)) n += t.Holds[i];
            return n;
        }
        /// <summary>The frame shown `seconds` after the stage started (pauses not counted), the pass it is in and its place in the pass.</summary>
        public static void FrameAt(AssStage t, float seconds, out int frame, out int pass, out int pos)
        {
            frame = -1; pass = 0; pos = 0;
            List<int> o = PassOrder(t);
            if (o.Count == 0) return;
            int total = PassTicks(t), tick = (int)(seconds * t.Fps + 1e-4f);
            if (t.Loop == "Once" && tick >= total) { frame = o[o.Count - 1]; pass = 1; pos = o.Count - 1; return; }
            if (total > 0) { pass = tick / total; tick %= total; } else tick = 0;
            for (int k = 0; k < o.Count; k++)
            {
                if (tick < t.Holds[o[k]]) { frame = o[k]; pos = k; return; }
                tick -= t.Holds[o[k]];
            }
            frame = o[o.Count - 1]; pos = o.Count - 1;
        }

        /// <summary>Where a frame of iw x ih sits in the view (the same maths as the editor's AssEditor.frame_rect).</summary>
        public static Rect FrameRect(float iw, float ih, Rect view, string fit, string anchor)
        {
            if (iw < 1f || ih < 1f) return view;
            float w, h;
            if (fit == "Stretch") { w = view.width; h = view.height; }
            else if (fit == "Fill") { float k = Mathf.Max(view.width / iw, view.height / ih); w = iw * k; h = ih * k; }
            else { h = view.height; w = view.height * iw / ih; }
            float x = (view.width - w) * 0.5f, y = (view.height - h) * 0.5f;
            if (anchor == "Left") x = 0f;
            else if (anchor == "Right") x = view.width - w;
            else if (anchor == "Top") y = 0f;
            else if (anchor == "Bottom") y = view.height - h;
            return new Rect(view.x + x, view.y + y, w, h);
        }

        // ---------------- loose files (dev play through the game link) ----------------
        internal static Texture2D LooseTexture(string path)
        {
            if (!File.Exists(path)) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!t.LoadImage(File.ReadAllBytes(path), true)) { UnityEngine.Object.Destroy(t); return null; }
            t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp;
            t.name = Path.GetFileNameWithoutExtension(path);
            return t;
        }

        // A plain PCM WAV (8 / 16 / 24 / 32 bit, 1-2 channels): where its samples are. The editor writes 16-bit RIFF / fmt / data
        // files; other chunks (LIST, C2PA...) are stepped over. False = not such a file.
        internal static bool WavInfo(byte[] w, out int ch, out int rate, out int bytes, out int dataAt, out int samples)
        {
            ch = 0; rate = 0; bytes = 0; dataAt = -1; samples = 0;
            if (w == null || w.Length < 44 || w[0] != 'R' || w[1] != 'I' || w[2] != 'F' || w[3] != 'F' || w[8] != 'W' || w[9] != 'A' || w[10] != 'V' || w[11] != 'E') return false;
            int pos = 12, bits = 0, fmt = 1, dataLen = 0;
            while (pos + 8 <= w.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(w, pos, 4);
                int size = BitConverter.ToInt32(w, pos + 4);
                if (size < 0 || pos + 8 + size > w.Length) size = w.Length - pos - 8;
                if (id == "fmt " && size >= 16)
                {
                    fmt = BitConverter.ToUInt16(w, pos + 8);
                    ch = BitConverter.ToInt16(w, pos + 10);
                    rate = BitConverter.ToInt32(w, pos + 12);
                    bits = BitConverter.ToInt16(w, pos + 22);
                }
                else if (id == "data") { dataAt = pos + 8; dataLen = size; break; }
                pos += 8 + size + (size & 1);
            }
            bytes = bits / 8;
            if ((fmt != 1 && fmt != 0xFFFE) || bits % 8 != 0 || bytes < 1 || bytes > 4 || ch < 1 || ch > 2 || rate < 4000 || rate > 96000 || dataAt < 0) return false;
            samples = dataLen / bytes;
            samples -= samples % ch;
            return samples >= ch;
        }

        internal static float WavSample(byte[] w, int at, int bytes)
        {
            switch (bytes)
            {
                case 1: return (w[at] - 128) / 128f;
                case 2: return (short)(w[at] | (w[at + 1] << 8)) / 32768f;
                case 3: return (w[at] | (w[at + 1] << 8) | ((sbyte)w[at + 2] << 16)) / 8388608f;
                default: return BitConverter.ToInt32(w, at) / 2147483648f;
            }
        }

        internal static AudioClip WavClip(string name, byte[] w)
        {
            int ch, rate, bytes, dataAt, samples;
            if (!WavInfo(w, out ch, out rate, out bytes, out dataAt, out samples)) return null;
            AudioClip a = AudioClip.Create(name, samples / ch, ch, rate, false);
            // in blocks: a long piece of music never needs one huge array
            int block = 32768 * ch;
            var data = new float[Mathf.Min(block, samples)];
            for (int done = 0; done < samples; )
            {
                int n = Mathf.Min(block, samples - done);
                if (n != data.Length) data = new float[n];
                for (int i = 0; i < n; i++) data[i] = WavSample(w, dataAt + (done + i) * bytes, bytes);
                a.SetData(data, done / ch);
                done += n;
            }
            return a;
        }
    }

    /// <summary>The scene's layer in the talk window, right after the portrait: draws the frame(s) of the moment.</summary>
    public class AssPanel : Panel
    {
        public ConversationModeMain Owner;
        public override void Draw()
        {
            if (!Enabled || Owner == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            try { Owner.AssDraw(this); }
            catch (Exception e) { ConversationModeMain.AssDrawError(e); }
        }
    }

    /// <summary>A colour over the whole screen (the scene's fades), in front of the game's UI.</summary>
    public class AssFadeLayer : MonoBehaviour
    {
        public static float Alpha;
        public static Color Colour = Color.black;
        static Texture2D tex;
        static AssFadeLayer inst;

        public static void Ensure(GameObject host)
        {
            if (inst != null || host == null) return;
            inst = host.GetComponent<AssFadeLayer>() ?? host.AddComponent<AssFadeLayer>();
        }

        void OnGUI()
        {
            if (Alpha <= 0.001f || Event.current == null || Event.current.type != EventType.Repaint) return;
            if (tex == null) { tex = new Texture2D(1, 1, TextureFormat.RGBA32, false); tex.SetPixel(0, 0, Color.white); tex.Apply(); }
            GUI.depth = -1001;
            Color old = GUI.color;
            GUI.color = new Color(Colour.r, Colour.g, Colour.b, Mathf.Clamp01(Alpha));
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), tex);
            GUI.color = old;
        }
    }

    public partial class ConversationModeMain
    {
        // ---------------- record links (sidecar ASS / ASSCen) ----------------
        class AssRecord { public int Archive, Record, ReplaceArchive, ReplaceRecord, Portrait; public List<string> Scenes, ScenesCen; }
        readonly List<AssRecord> assRecords = new List<AssRecord>();
        internal int AssRecordCount { get { return assRecords.Count; } }

        static List<string> AssNames(Dictionary<string, fsData> d, string key)
        {
            fsData a;
            if (!d.TryGetValue(key, out a) || a == null) return null;
            var raw = new List<string>();
            if (a.IsList) { foreach (fsData x in a.AsList) if (x != null && x.IsString) raw.Add(x.AsString); }
            else if (a.IsString) raw.AddRange(a.AsString.Split(',', ';', '|'));
            var o = new List<string>();
            foreach (string r in raw)
            {
                string n = (r ?? "").Trim();
                if (n.Length > 0 && !o.Exists(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase))) o.Add(n);
            }
            return o.Count > 0 ? o : null;
        }

        // From ParseFocusJsonKeys (uncensored pass): one NPCFR record with its sidecar keys merged in.
        void AssReadRecord(Dictionary<string, fsData> d)
        {
            List<string> a = AssNames(d, "ASS"), b = AssNames(d, "ASSCen");
            if (a == null && b == null) return;
            assRecords.Add(new AssRecord
            {
                Archive = JsonInt(d, "TextureArchive"), Record = JsonInt(d, "TextureRecord"),
                ReplaceArchive = JsonInt(d, "ReplaceTextureArchive"), ReplaceRecord = JsonInt(d, "ReplaceTextureRecord"),
                Portrait = JsonInt(d, "FlatPortrait"), Scenes = a, ScenesCen = b,
            });
        }

        /// <summary>The scene names linked to a static NPC's replacer, matched like NpcActivityFor. The censored look reads only
        /// ASSCen. cen = the NPC is shown censored.</summary>
        internal List<string> NpcScenesFor(StaticNPC npc, out bool cen)
        {
            cen = false;
            if (focusRecords == null)
                LoadFocusRecords();
            if (npc == null || assRecords.Count == 0)
                return null;
            int archive = npc.Data.billboardArchiveIndex, record = npc.Data.billboardRecordIndex;
            int portrait = BillboardPortrait(npc);
            TalkManager tm = TalkManager.Instance;
            bool talking = tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC == npc;
            if (portrait < 0 && talking) portrait = CurrentPortraitId();
            AssRecord byTexture = null, byPortrait = null, best = null;
            foreach (AssRecord r in assRecords)
            {
                bool tex = (r.Archive == archive && r.Record == record) || (r.ReplaceArchive == archive && r.ReplaceRecord == record);
                bool por = portrait >= 0 && r.Portrait == portrait;
                if (tex && por) { best = r; break; }
                if (tex && byTexture == null) byTexture = r;
                if (por && byPortrait == null) byPortrait = r;
            }
            best = best ?? byPortrait ?? byTexture;
            if (best == null) return null;
            cen = CensorBridge.On ? CensorBridge.IsCensoredPortrait(portrait) : (talking && portrait >= 0 && CensorBridge.TalkPortrait == portrait);
            return cen ? best.ScenesCen : best.Scenes;
        }

        // ---------------- who can be asked ----------------
        internal class AssOffer { public AssScene Scene; public AssVariant Variant; }

        static string AssPlayerGender()
        {
            try { return GameManager.Instance.PlayerEntity.Gender == Genders.Female ? "Female" : "Male"; } catch { return "Male"; }
        }

        // Child safety and quest protection, in code (never a Web rule): no scene of any kind with a child, none with a quest NPC.
        static bool AssAllowed(SocialContext c)
        {
            if (!Ass.Enabled || !Social.Enabled || c == null || c.Npc == null || c.Tm == null) return false;
            if (c.Tm.CurrentNPCType != TalkManager.NPCType.Static || c.Tm.StaticNPC == null) return false;
            try { if (Web.IsChild(c) || NpcAge.Stage(c) == "Child") return false; } catch { return false; }
            try { if (Retaliation.IsQuestNpc(c)) return false; } catch { return false; }
            return true;
        }

        static bool AssEnemiesNear()
        {
            try { return GameManager.Instance != null && GameManager.Instance.AreEnemiesNearby(); } catch { return false; }
        }

        string assOfferKey; float assOfferAt = -10f; List<AssOffer> assOfferList;
        readonly List<AssOffer> assNoOffers = new List<AssOffer>();   // always empty
        const float AssOfferEvery = 0.5f;   // seconds

        /// <summary>The scenes this NPC can be asked for right now. Worked out twice a second per NPC, not every frame: the
        /// menu's signature asks every frame, and the answer looks at files on disk (a scene saved by the editor while the
        /// game runs is picked up) and at the NPCs around.</summary>
        internal List<AssOffer> AssOffers(SocialContext c)
        {
            if (assScene != null) return assNoOffers;
            string key = c != null && c.Npc != null ? c.Npc.Key : null;
            float now = Time.unscaledTime;
            if (assOfferKey == key && assOfferList != null && now >= assOfferAt && now - assOfferAt < AssOfferEvery) return assOfferList;
            var o = new List<AssOffer>();
            assOfferAt = now; assOfferKey = key; assOfferList = o;
            try
            {
                if (!AssAllowed(c)) return o;
                bool cen;
                List<string> names = NpcScenesFor(c.Tm.StaticNPC, out cen);
                if (names == null) return o;
                if (AssEnemiesNear()) return o;
                bool sfwOnly = cen || CensorBridge.On;   // Censored mode: SFW scenes only
                string gender = AssPlayerGender(), race = null;
                try { race = Prejudice.PlayerRace(); } catch { }
                foreach (string n in names)
                {
                    AssScene s = Ass.Load(n);
                    if (s == null || !string.Equals(s.Trigger, "Talk", StringComparison.OrdinalIgnoreCase)) continue;
                    if (sfwOnly && s.Nsfw) continue;
                    AssVariant v = Ass.PickVariant(s, gender, race);
                    if (v == null || !Ass.Usable(s, v)) continue;
                    o.Add(new AssOffer { Scene = s, Variant = v });
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: offers: " + e.Message); }
            return o;
        }

        /// <summary>Menu signature part: the main menu is rebuilt when the offered scenes change.</summary>
        internal static string AssRowsSig()
        {
            ConversationModeMain m = Instance;
            if (m == null || !Ass.Enabled) return "";
            List<AssOffer> o = m.AssOffers(Social.Current);
            if (o.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            foreach (AssOffer x in o) sb.Append(x.Scene.Name).Append(',');
            return sb.ToString();
        }

        // ---------------- the talk row (sentence path: "Shall we..." > the scene's own words) ----------------
        static readonly string[] AssLeadFb = { "Might we...", "Shall we...", "Let's..." };
        static readonly string[] AssAskFb = { "spend a little time together?", "spend some time together?", "have some time to ourselves?" };

        internal static string AssLeadText(int tone) { return MenuSay("ASS", tone, AssLeadFb, true); }

        static string AssAskFrag(AssScene s, int tone)
        {
            // the author's own words (Ask) are the built-in; a writer's [Row:ASS:<scene>:<Tone>] line wins
            string own = s.Ask.Length > 0 && ContextualResponses.Valid(s.Ask) ? s.Ask : AssAskFb[Mathf.Clamp(tone, 0, 2)];
            return SvcSay("Row:ASS:" + s.Name, tone, new[] { own, own, own }, false);
        }

        public void OpenAss()
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null) return;
            List<AssOffer> offers = AssOffers(c);
            if (offers.Count == 0) return;
            int tone = lay.ToneIndex();
            var frags = new List<string> { SvcSay("Menu:ASS", tone, AssLeadFb, true) };
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (AssOffer o0 in offers)
            {
                AssOffer o = o0;
                string frag = AssAskFrag(o.Scene, tone);
                rows.Add(Row(SvcFill(ContextualResponses.RowText(frag), tone, -1, null), false, () => AssAsked(o, With(frags, frag))));
            }
            ServiceStep(lay, rows, frags, null, () => { lay.ClearResponseRows(); });
        }

        static Dictionary<string, float> AssVars(SocialContext c, AssScene s)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            v["Nsfw"] = s != null && s.Nsfw ? 1f : 0f;
            v["Witnesses"] = 0f;
            try { v["Witnesses"] = Retaliation.Witnesses(); } catch { }
            string key = c != null && c.Npc != null ? c.Npc.Key : null;
            float hours = 100000f; int bad = 0;
            if (key != null)
            {
                double end;
                if (Ass.lastEnd.TryGetValue(key, out end))
                {
                    try { hours = Mathf.Max(0f, (float)((DaggerfallUnity.Instance.WorldTime.Now.ToSeconds() - end) / 3600.0)); } catch { }
                    Ass.lastBad.TryGetValue(key, out bad);
                }
                else
                {
                    // after a load the memory above is empty: the event stream (saved) remembers the day and hour
                    try
                    {
                        string id = Events.Id(key);
                        int today = Social.Today(), hourNow = DaggerfallUnity.Instance.WorldTime.Now.Hour;
                        foreach (EventRec r in Events.Live)
                        {
                            if (r.N != id || r.K == null || !r.K.StartsWith("AssScene", StringComparison.Ordinal)) continue;
                            float h = (today - r.D) * 24f + (hourNow - r.H);
                            if (h < hours) { hours = Mathf.Max(0f, h); bad = r.K == "AssSceneBad" ? 1 : 0; }
                        }
                    }
                    catch { }
                }
            }
            v["HoursSince"] = hours;
            v["Bad"] = bad;
            return v;
        }

        static string AssLine(SocialContext c, AssScene s, string part, string fallback)
        {
            string mood = "";
            try { mood = ContextualResponses.MoodWord(); } catch { }
            var keys = new List<string>();
            if (s != null) { keys.Add("ASS:" + s.Name + ":" + part + ":" + mood); keys.Add("ASS:" + s.Name + ":" + part); }
            keys.Add("ASS:" + part + ":" + mood); keys.Add("ASS:" + part);
            return ContextualResponses.FindKeys(c, keys, fallback);
        }

        void AssAsked(AssOffer o, List<string> frags)
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = Social.Current;
            if (lay == null || c == null || c.Npc == null || o == null) return;
            int tone = lay.ToneIndex();
            string said = SvcFill(ContextualResponses.JoinSentence(frags, false), tone, -1, null);
            string answer = "No";
            Dictionary<string, float> v = AssVars(c, o.Scene);
            try
            {
                v["Soon"] = Web.Sum("AssAgainSoon", c, 0f, Web.NoBuiltIn, v, null, tone, o.Scene.Name);
                v["Chance"] = Web.Sum("AssChance", c, 0f, Web.NoBuiltIn, v, null, tone, o.Scene.Name);
                v["Roll"] = SocialActs.Roll(c, "ass" + o.Scene.Name);
                answer = Web.FirstWord("AssAnswer", c, "No", null, tone, o.Scene.Name, v) ?? "No";
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: answer: " + e.Message); }
            if (!AssAllowed(c) || AssEnemiesNear()) answer = "No";   // child safety / quest NPC / danger, whatever the table says
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] A.S.S.: asked for '{0}': chance {1:0.00}, roll {2:0.00}, {3:0.#} h since the last (again after {4:0.#} h) -> {5}.",
                o.Scene.Name, v.ContainsKey("Chance") ? v["Chance"] : 0f, v.ContainsKey("Roll") ? v["Roll"] : 0f, v["HoursSince"], v.ContainsKey("Soon") ? v["Soon"] : 0f, answer));
            else Debug.Log("[ConversationMode] A.S.S.: asked for '" + o.Scene.Name + "', answer " + answer + ".");
            if (answer == "Yes")
            {
                string yes = AssLine(c, o.Scene, "Yes", null);
                PeekSpeak(said, string.IsNullOrEmpty(yes) ? null : SvcFill(yes, tone, -1, null), () => AssBegin(o.Scene, o.Variant, c));
                return;
            }
            bool later = answer == "Later";
            try { if (!later) NpcDisposition.Change(c, "AssRefused", 1, "asked for time together, refused", v); } catch { }
            string line = AssLine(c, o.Scene, later ? "Later" : "No", later ? "Not again so soon." : "No. Not now.");
            PeekSpeak(said, SvcFill(line, tone, -1, null), null);
        }

        // ---------------- the player ----------------
        // phase: 0 none, 1 waiting for the answer line, 2 fading the talk out, 3 loading a stage (covered), 4 fading in,
        //        5 playing, 6 fading out to the next stage, 7 fading out to the end, 8 fading the talk back in
        AssScene assScene; AssVariant assVariant; AssStage assStage; SocialContext assC;
        int assPhase, assNextIndex = -1;
        float assPhaseT, assPhaseLen;
        string assEnd;                            // how it ends: Done | Left | Bad
        AssPanel assPanel;
        bool assDev;
        static bool assSaveHooked; static bool assNoSave;
        // the stage on screen
        Texture2D[] assTex; bool[] assTexLoose;
        readonly Dictionary<string, AudioClip> assClips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        int assLoadAt; AssStage assLoading; Texture2D[] assLoadTex; bool[] assLoadLoose;
        float assClock, assStageTime, assRandomIn;
        int assFrame = -1, assPasses, assLastKey = -1;
        readonly HashSet<int> assFired = new HashSet<int>();
        bool assLineOn, assPause, assChoicesOn;
        int assChoiceVersion = -1, assReplyVersion = -1, assBadReplies;
        float assReplyUntil = -1f;
        string assReplyKind;
        // crossfade: the last frame of the stage before
        Texture2D assOldTex; bool assOldLoose; Rect assOldRect; float assCrossT, assCrossLen; bool assOldLit;
        RenderTexture assBlend; bool assBlendBroken;
        // Esc: tap = skip the stage, hold = leave
        float assEscDown = -1f; bool assEscUsed;
        const float AssEscHold = 0.8f;
        // sound
        AudioSource assSfx, assLoop, assMusic;
        string assMusicName, assLoopName;
        float assMusicVol;
        readonly List<KeyValuePair<DaggerfallSongPlayer, float>> assGains = new List<KeyValuePair<DaggerfallSongPlayer, float>>();
        static int assDrawErrors;

        internal bool AssRunning { get { return assScene != null; } }
        internal static bool AssActive { get { return Instance != null && Instance.assScene != null; } }

        internal static void AssDrawError(Exception e)
        {
            if (assDrawErrors++ < 3) Debug.LogWarning("[ConversationMode] A.S.S.: draw: " + e.Message);
        }

        void AssBegin(AssScene s, AssVariant v, SocialContext c)
        {
            ConversationLayout lay = CurrentLayout();
            if (assScene != null || s == null || v == null || lay == null || c == null || v.Stages.Count == 0) return;
            if (!AssAllowed(c)) return;   // adults only, never a quest NPC (checked again where the scene really starts)
            assScene = s; assVariant = v; assC = c; assStage = null; assEnd = null; assNextIndex = 0;
            assBadReplies = 0; assDrawErrors = 0; assBlendBroken = false;
            assPhase = 1; assPhaseT = 0f; assPhaseLen = 8f;
            assEscDown = -1f; assEscUsed = false;
            lay.AssHoldBegin();
            SetCancel(false);
            if (!assSaveHooked)
            {
                try { SaveLoadManager.Instance.RegisterPreventSaveCondition(() => assNoSave); assSaveHooked = true; }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: save guard: " + e.Message); }
            }
            assNoSave = true;
            AssFadeLayer.Ensure(gameObject);
            Debug.Log(string.Format("[ConversationMode] A.S.S.: scene '{0}' starts ({1}, variant {2}/{3}, {4} stage(s)){5}.", s.Name, s.Kind, v.Gender, v.Race, v.Stages.Count, s.Root != null ? ", loose files (dev play)" : ""));
        }

        /// <summary>Game link "Play in game": plays a scene from its settings text with loose frames and sounds under root
        /// (the Weeberfall mod's ASS folder), with the NPC of the open talk. Returns what happened, for the tool's log.</summary>
        public static string DevPlay(string sceneJson, string root)
        {
            try
            {
                ConversationModeMain m = Instance;
                if (m == null) return "Conversation Mode is not running.";
                if (!Ass.Enabled) return "A.S.S. is switched off (Conversation Mode settings: Immersive > ASS).";
                SocialContext c = Social.Current;
                ConversationLayout lay = m.CurrentLayout();
                if (c == null || lay == null) return "Open a conversation with an NPC first.";
                if (m.assScene != null) return "A scene is already playing.";
                if (ConversationLayout.ViewMode || ConversationLayout.InteractMode) return "Switch the talk back to Talk mode first (not View or Interact).";
                if (!AssAllowed(c)) return "Not with this NPC (a child, a quest NPC, or not a placed NPC).";
                if (AssEnemiesNear()) return "Not while enemies are near.";
                string why;
                AssScene s = Ass.Parse(sceneJson, out why);
                if (s == null) return "The scene could not be read: " + why + ".";
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return "The ASS folder was not found: " + root;
                s.Root = root;
                string race = null;
                try { race = Prejudice.PlayerRace(); } catch { }
                AssVariant v = Ass.PickVariant(s, AssPlayerGender(), race);
                if (v == null || v.Stages.Count == 0) return "No variant of the scene fits this character (" + AssPlayerGender() + ", " + (race ?? "?") + ").";
                lay.ClearResponseRows();
                m.AssBegin(s, v, c);
                m.assDev = m.assScene == s;
                return m.assScene == s ? "Playing '" + s.Name + "' (variant " + v.Gender + " / " + v.Race + ", " + v.Stages.Count + " stage(s)). A test play: no time passes and the NPC keeps no memory of it." : "The scene did not start.";
            }
            catch (Exception e) { return "Error: " + e.Message; }
        }

        // ----- assets of a stage -----
        Texture2D AssLoadFrame(string name, out bool loose)
        {
            loose = false;
            if (assScene.Root != null)
            {
                loose = true;
                return Ass.LooseTexture(Path.Combine(Path.Combine(Path.Combine(assScene.Root, assScene.Name), "Textures"), name + ".png"));
            }
            Texture2D t;
            return ModManager.Instance != null && ModManager.Instance.TryGetAsset<Texture2D>(name, null, out t) ? t : null;
        }

        // A scene sound by name: raw WAV bytes (a TextAsset in a mod bundle, or a loose file in dev play) made into a clip
        // here. Never a bundled AudioClip: see the note at the top. Made when its stage loads, kept until the stage goes.
        AudioClip AssClip(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            AudioClip a;
            if (assClips.TryGetValue(name, out a)) return a;
            a = null;
            // v0.99.44: an OGG already decoding (started at the stage load) only waits for its worker here
            OggAudio.Job job;
            if (assOgg.TryGetValue(name, out job))
            {
                assOgg.Remove(name);
                try { a = job.Finish(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: sound '" + name + "': " + e.Message); a = null; }
                if (a == null) Debug.Log("[ConversationMode] A.S.S.: sound '" + name + "' could not be decoded (OGG).");
                assClips[name] = a;
                return a;
            }
            try
            {
                byte[] wav = AssSoundBytes(name);
                // v0.99.44 (user 12-23): the editor saves OGG Vorbis ("OggS"); older saves are RIFF WAV
                if (wav != null) a = OggAudio.IsOgg(wav) ? new OggAudio.Job { Name = name, Result = DecodeNow(name, wav) }.Finish() : Ass.WavClip(name, wav);
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: sound '" + name + "': " + e.Message); a = null; }
            if (a == null) Debug.Log("[ConversationMode] A.S.S.: sound '" + name + "' not found (or not a plain PCM WAV / OGG Vorbis).");
            assClips[name] = a;
            return a;
        }

        static Pcm DecodeNow(string name, byte[] ogg)
        {
            string err;
            Pcm p = OggAudio.Decode(ogg, out err);
            if (p == null) Debug.LogWarning("[ConversationMode] A.S.S.: sound '" + name + "' (OGG): " + err);
            else if (HiddenLog) Debug.Log("[ConversationMode] A.S.S.: sound '" + name + "' decoded now (OGG, " + p.Frames + " frames).");
            return p;
        }

        // v0.99.44: a scene's or stage's Music (not a frame sound / loop sound)
        bool AssIsMusic(string name)
        {
            if (string.IsNullOrEmpty(name) || assScene == null) return false;
            if (string.Equals(name, assScene.Music, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (AssStage st in new[] { assStage, assLoading })
                if (st != null && string.Equals(name, st.Music, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // v0.99.44: OGG sounds of the stage being loaded, decoding on worker threads (name -> job)
        readonly Dictionary<string, OggAudio.Job> assOgg = new Dictionary<string, OggAudio.Job>(StringComparer.OrdinalIgnoreCase);

        // Starts the OGG decode of a sound (WAV ones are made at once, as before). true = nothing left running for it.
        bool AssStartSound(string name)
        {
            if (string.IsNullOrEmpty(name) || assClips.ContainsKey(name)) return true;
            OggAudio.Job job;
            if (assOgg.TryGetValue(name, out job)) return job.Done;
            byte[] b = null;
            try { b = AssSoundBytes(name); } catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: sound '" + name + "': " + e.Message); }
            if (b == null || !OggAudio.IsOgg(b)) { AssClip(name); return true; }
            assOgg[name] = OggAudio.Job.Start(name, b);
            return false;
        }

        // The sound file's bytes: loose files (dev play) or the bundle's TextAsset. null = not there.
        byte[] AssSoundBytes(string name)
        {
            byte[] wav = null;
            bool sd = AssIsMusic(name) ? SoundStyle.MusicSD : SoundStyle.SD;   // v0.99.44: music has its own SD/HD choice
            {
                if (assScene.Root != null)
                {
                    string dir = Path.Combine(Path.Combine(assScene.Root, assScene.Name), "Sounds");
                    foreach (string f in new[] { sd ? name + "_SD.bytes" : null, name + ".bytes", sd ? name + "_SD.wav" : null, name + ".wav" })
                        if (f != null && File.Exists(Path.Combine(dir, f))) { wav = File.ReadAllBytes(Path.Combine(dir, f)); break; }
                }
                else if (ModManager.Instance != null)
                {
                    TextAsset t = null;
                    if (sd && Ass.InBundles(name + "_SD")) ModManager.Instance.TryGetAsset<TextAsset>(name + "_SD", null, out t);
                    if (t == null && Ass.InBundles(name)) ModManager.Instance.TryGetAsset<TextAsset>(name, null, out t);
                    if (t != null) { wav = t.bytes; Resources.UnloadAsset(t); }
                }
            }
            return wav;
        }

        void AssFreeClip(string name)
        {
            AudioClip a;
            if (!assClips.TryGetValue(name, out a)) return;
            try { if (a != null) Destroy(a); } catch { }
            assClips.Remove(name);
        }

        void AssFreeClips(string keep)
        {
            if (keep == null) assOgg.Clear();   // v0.99.44: unfinished decodes just end on their worker threads
            foreach (string k in new List<string>(assClips.Keys))
                if (keep == null || !string.Equals(k, keep, StringComparison.OrdinalIgnoreCase)) AssFreeClip(k);
        }

        static void AssFreeTex(Texture2D t, bool loose)
        {
            if (t == null) return;
            try { if (loose) Destroy(t); else Resources.UnloadAsset(t); } catch { }
        }

        // A frame used twice in a stage is one picture (AssLoadStep): freed once, by its first place in the list.
        static void AssFreeAll(Texture2D[] tex, bool[] loose, Texture2D keep)
        {
            if (tex == null) return;
            for (int i = 0; i < tex.Length; i++)
            {
                if (tex[i] == null || tex[i] == keep || Array.IndexOf(tex, tex[i]) < i) continue;
                AssFreeTex(tex[i], loose[i]);
            }
        }

        void AssFreeStage(Texture2D keep)
        {
            AssFreeAll(assTex, assTexLoose, keep);
            assTex = null; assTexLoose = null;
        }

        // Loads the frames of assLoading; budget = seconds this call may take (<= 0: all of them now). true = done.
        bool AssLoadStep(float budget)
        {
            AssStage t = assLoading;
            if (t == null) return true;
            if (assLoadTex == null) { assLoadTex = new Texture2D[t.Frames.Count]; assLoadLoose = new bool[t.Frames.Count]; assLoadAt = 0; }
            float start = Time.realtimeSinceStartup;
            // a frame used twice in a stage is loaded once
            while (assLoadAt < t.Frames.Count)
            {
                int i = assLoadAt++;
                int same = t.Frames.IndexOf(t.Frames[i]);
                if (same < i) { assLoadTex[i] = assLoadTex[same]; assLoadLoose[i] = false; continue; }
                try { assLoadTex[i] = AssLoadFrame(t.Frames[i], out assLoadLoose[i]); }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: frame '" + t.Frames[i] + "': " + e.Message); }
                if (assLoadTex[i] == null) Debug.Log("[ConversationMode] A.S.S.: frame '" + t.Frames[i] + "' not found.");
                if (budget > 0f && Time.realtimeSinceStartup - start > budget) return false;
            }
            // the stage's sounds too, so nothing loads while it plays. v0.99.44: OGG ones decode on worker threads; a
            // budgeted load waits for them (the stage shows once they are done), an unbudgeted one finishes them now.
            bool ready = AssStartSound(t.LoopSound);
            foreach (AssSound x in t.Sounds) ready &= AssStartSound(x.Sound);
            string mus = t.Music.Length > 0 ? t.Music : assScene.Music;
            if (AssMusicRef(mus)) mus = null;   // v0.99.49: CM: / Song: music is streamed / played by the game when the stage shows
            ready &= !CustomMusicOn || AssStartSound(mus);
            if (!ready && budget > 0f) return false;
            AssClip(t.LoopSound);
            foreach (AssSound x in t.Sounds) AssClip(x.Sound);
            if (CustomMusicOn) AssClip(mus);
            return true;
        }

        // ----- sound -----
        AudioSource AssSource(ref AudioSource s, string name, bool loop)
        {
            if (s != null) return s;
            GameObject go = new GameObject("ConversationMode ASS " + name);
            DontDestroyOnLoad(go);
            s = go.AddComponent<AudioSource>();
            s.spatialBlend = 0f; s.playOnAwake = false; s.ignoreListenerPause = true; s.loop = loop;
            return s;
        }

        static float AssSoundVolume() { try { return DaggerfallUnity.Settings.SoundVolume; } catch { return 1f; } }
        static float AssMusicVolume() { try { return DaggerfallUnity.Settings.MusicVolume; } catch { return 1f; } }

        void AssPlaySound(string name)
        {
            AudioClip a = AssClip(name);
            if (a == null) return;
            try { AssSource(ref assSfx, "sounds", false).PlayOneShot(a, AssSoundVolume()); } catch { }
        }

        void AssSetLoop(string name)
        {
            if (string.Equals(name ?? "", assLoopName ?? "", StringComparison.OrdinalIgnoreCase) && assLoop != null && (assLoop.isPlaying || string.IsNullOrEmpty(name))) return;
            assLoopName = name ?? "";
            try
            {
                AudioSource s = AssSource(ref assLoop, "loop", true);
                s.Stop();
                AudioClip a = AssClip(name);
                if (a == null) { s.clip = null; return; }
                s.clip = a; s.volume = AssSoundVolume(); s.Play();
            }
            catch { }
        }

        // The scene's own music (a stage's, else the scene's); the game's music is lowered to GameMusic %, to nothing while
        // the scene has music of its own.
        void AssSetMusic(string name)
        {
            name = CustomMusicOn ? (name ?? "") : "";   // v0.99.44: Text > CustomMusic off = the game's music stays
            if (string.Equals(name, assMusicName ?? "", StringComparison.OrdinalIgnoreCase) && (name.Length == 0 || (assMusic != null && assMusic.isPlaying))) { AssGameMusic(name.Length > 0); return; }
            if (name.StartsWith("Song:", StringComparison.Ordinal) && string.Equals(name, assMusicName ?? "", StringComparison.Ordinal) && assSongPlayer != null) { AssGameMusic(false, true); return; }
            string old = assMusicName;
            assMusicName = name;
            AssCloseRing();
            AssStopSong(!name.StartsWith("Song:", StringComparison.Ordinal));   // another song keeps the manager held; other music gives it back
            try
            {
                AudioSource s = AssSource(ref assMusic, "music", true);
                s.Stop(); s.clip = null;
                if (!string.IsNullOrEmpty(old) && !string.Equals(old, name, StringComparison.OrdinalIgnoreCase)) AssFreeClip(old);
                if (name.StartsWith("Song:", StringComparison.Ordinal))
                {
                    // v0.99.49 (user 12-24 00:45): a vanilla song, played by the game's own song player (imported soundtracks apply)
                    if (!AssStartSong(name.Substring(5))) assMusicName = "";
                    AssGameMusic(false, assSongPlayer != null);
                    return;
                }
                AudioClip a = null;
                if (name.StartsWith("CM:", StringComparison.Ordinal)) { assRing = AssOpenCmMusic(name.Substring(3)); if (assRing != null) { a = assRing.Clip; assRing.Pump(null); } }
                else a = AssClip(name);
                if (a != null) { s.clip = a; assMusicVol = 0f; s.volume = 0f; s.Play(); }
                else assMusicName = "";
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: music '" + name + "': " + e.Message); assMusicName = ""; AssCloseRing(); }
            AssGameMusic(!string.IsNullOrEmpty(assMusicName));
        }

        // ---- v0.99.49 scene music refs (user 12-24 00:45 "let me be able to choose from the music I am adding to CM as well
        // as all vanilla tracks"; contract with the A.S.S. editor 0.8.0): "CM:<asset>" = CM's own music (CMMusic_*, the _SD
        // copy by Text > MusicStyle), streamed like the minigame music (OggAudio.Ring, never a full decode); "Song:<SongFiles
        // name>" = a vanilla song, played by the game's song player so an imported soundtrack applies, looped, with the song
        // manager held off so it can't switch it, and the game's music put back after. CustomMusic off skips both. ----
        OggAudio.Ring assRing;
        DaggerfallSongPlayer assSongPlayer;
        SongManager assSongManager;
        SongFiles assSong = SongFiles.song_none;
        bool assSongWasOn, assSongHeld;

        static bool AssMusicRef(string name) { return name != null && (name.StartsWith("CM:", StringComparison.Ordinal) || name.StartsWith("Song:", StringComparison.Ordinal)); }

        OggAudio.Ring AssOpenCmMusic(string asset)
        {
            Mod m = mod;
            if (m == null || string.IsNullOrEmpty(asset)) return null;
            TextAsset t = null;
            bool sd = false;
            if (SoundStyle.MusicSD && m.HasAsset(asset + "_SD")) { t = m.GetAsset<TextAsset>(asset + "_SD"); sd = t != null; }
            if (t == null && m.HasAsset(asset)) t = m.GetAsset<TextAsset>(asset);
            if (t == null) { Debug.Log("[ConversationMode] A.S.S.: music 'CM:" + asset + "' is not in Conversation Mode."); return null; }
            byte[] b = t.bytes;
            Resources.UnloadAsset(t);
            if (!OggAudio.IsOgg(b)) { Debug.Log("[ConversationMode] A.S.S.: music 'CM:" + asset + "' is not OGG."); return null; }
            OggAudio.Ring r = OggAudio.Ring.Open(asset + (sd ? "_SD" : ""), b);
            if (HiddenLog) Debug.Log("[ConversationMode] A.S.S.: music 'CM:" + asset + "' streamed (" + (sd ? "SD" : "HD") + ", " + r.Rate + " Hz).");
            return r;
        }

        void AssCloseRing()
        {
            if (assRing == null) return;
            try { if (assMusic != null && assMusic.clip == assRing.Clip) { assMusic.Stop(); assMusic.clip = null; } } catch { }
            assRing.Dispose();
            assRing = null;
        }

        static FieldInfo assPlaySongField;
        bool AssStartSong(string song)
        {
            SongFiles sf;
            if (string.IsNullOrEmpty(song) || !Enum.IsDefined(typeof(SongFiles), song)) { Debug.Log("[ConversationMode] A.S.S.: music 'Song:" + song + "' is not a Daggerfall song name."); return false; }
            sf = (SongFiles)Enum.Parse(typeof(SongFiles), song, false);
            if (sf == SongFiles.song_none) return false;
            SongManager sm = FindObjectOfType<SongManager>();
            DaggerfallSongPlayer p = sm != null ? sm.SongPlayer : null;
            if (p == null) { Debug.Log("[ConversationMode] A.S.S.: music 'Song:" + song + "': no song player in the game."); return false; }
            if (!assSongHeld)
            {
                // remember whether the game's music was on (SongManager.playSong, private), then hold the manager off:
                // StopPlaying sets playSong false, which stops it starting or switching songs while the scene runs
                if (assPlaySongField == null) assPlaySongField = Reflect.Find(typeof(SongManager), "playSong");
                assSongWasOn = true;
                try { if (assPlaySongField != null) assSongWasOn = (bool)assPlaySongField.GetValue(sm); } catch { }
                sm.StopPlaying();
                assSongHeld = true;
            }
            assSongManager = sm; assSongPlayer = p; assSong = sf;
            p.Play(sf);
            if (HiddenLog) Debug.Log("[ConversationMode] A.S.S.: music 'Song:" + song + "' on the game's song player.");
            return true;
        }

        // keeps the song going (the song player does not loop an imported song by itself)
        void AssSongTick()
        {
            if (assSongPlayer == null || assSong == SongFiles.song_none) return;
            try { if (!assSongPlayer.IsPlaying) assSongPlayer.Play(assSong); } catch { }
        }

        // giveBack: the scene is over, the game's song manager carries on as it was
        void AssStopSong(bool giveBack)
        {
            if (assSongPlayer != null) { try { assSongPlayer.Stop(); } catch { } }
            assSongPlayer = null; assSong = SongFiles.song_none;
            if (giveBack && assSongHeld)
            {
                assSongHeld = false;
                try { if (assSongManager != null && assSongWasOn) assSongManager.StartPlaying(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: game music back: " + e.Message); }
                assSongManager = null;
            }
        }

        void AssGameMusic(bool ownMusic, bool gameSong = false)
        {
            try
            {
                if (assGains.Count == 0)
                    foreach (DaggerfallSongPlayer p in FindObjectsOfType<DaggerfallSongPlayer>())
                        if (p != null) assGains.Add(new KeyValuePair<DaggerfallSongPlayer, float>(p, p.Gain));
                // v0.99.45 (user 23:30): the scene's own music MUTES the game's music (GameMusicMute; Gain only reaches MIDI);
                // without own music the scene's GameMusic % still lowers it
                GameMusicMute.Hold("ass", ownMusic);
                // v0.99.49: a Song: ref plays ON the game's song player, so that player keeps its full volume (not muted, not lowered)
                float k = ownMusic || gameSong ? 1f : Mathf.Clamp01(assScene != null ? assScene.GameMusic / 100f : 1f);
                foreach (KeyValuePair<DaggerfallSongPlayer, float> kv in assGains) if (kv.Key != null) kv.Key.Gain = kv.Value * k;
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: game music: " + e.Message); }
        }

        void AssRestoreGameMusic()
        {
            AssStopSong(true);   // v0.99.49: a Song: ref gives the song player back to the game's song manager
            GameMusicMute.Hold("ass", false);   // v0.99.45
            foreach (KeyValuePair<DaggerfallSongPlayer, float> kv in assGains)
                try { if (kv.Key != null) kv.Key.Gain = kv.Value; } catch { }
            assGains.Clear();
        }

        void AssStopSounds()
        {
            try { if (assLoop != null) { assLoop.Stop(); assLoop.clip = null; } } catch { }
            try { if (assMusic != null) { assMusic.Stop(); assMusic.clip = null; } } catch { }
            AssCloseRing();   // v0.99.49
            try { if (assSfx != null) assSfx.Stop(); } catch { }
            assLoopName = null; assMusicName = null;
        }

        // ----- stages -----
        int AssIndexOf(string target)
        {
            // "" = the next stage in the list, "End" = the end, else a stage Id. -1 = the scene ends.
            int cur = assStage != null ? assVariant.Stages.IndexOf(assStage) : -1;
            if (string.IsNullOrEmpty(target)) return cur + 1 < assVariant.Stages.Count ? cur + 1 : -1;
            if (string.Equals(target, "End", StringComparison.OrdinalIgnoreCase)) return -1;
            AssStage t = Ass.StageById(assVariant, target);
            return t != null ? assVariant.Stages.IndexOf(t) : -1;
        }

        void AssClearRows()
        {
            ConversationLayout lay = CurrentLayout();
            if (lay != null && lay.HasResponseRows && (lay.ResponseVersion == assChoiceVersion || lay.ResponseVersion == assReplyVersion)) lay.ClearResponseRows();
            assChoicesOn = false; assChoiceVersion = -1; assReplyVersion = -1; assReplyUntil = -1f;
        }

        // The stage moves on (its rule, a choice, a skip): to `target`.
        void AssGoto(string target)
        {
            if (assPhase != 5) return;
            AssClearRows();
            int next = AssIndexOf(target);
            if (next < 0) { AssFinish("Done"); return; }
            AssStage nt = assVariant.Stages[next];
            assNextIndex = next;
            if (nt.Transition == "Fade" && nt.TransitionTime > 0.01f)
            {
                AssFadeLayer.Colour = Color.black;
                assPhase = 6; assPhaseT = 0f; assPhaseLen = nt.TransitionTime * 0.5f;
                return;
            }
            AssEnterNext(nt.Transition == "Crossfade" && nt.TransitionTime > 0.01f ? nt.TransitionTime : 0f);
        }

        // Cut / crossfade: the next stage loads now (a short hitch on a big stage) and shows at once.
        void AssEnterNext(float cross)
        {
            AssStage nt = assVariant.Stages[assNextIndex];
            Texture2D keep = null; bool keepLoose = false;
            if (cross > 0f && assTex != null && assFrame >= 0 && assFrame < assTex.Length && assTex[assFrame] != null)
            {
                keep = assTex[assFrame]; keepLoose = assTexLoose[assFrame];
                assOldRect = Ass.FrameRect(keep.width, keep.height, ViewRect(), assStage.Fit, assStage.Anchor);
                assOldLit = assStage.Lit;
            }
            AssDropOld();
            AssFreeStage(keep);
            assLoading = nt; assLoadTex = null;
            AssLoadStep(0f);
            if (keep != null) { assOldTex = keep; assOldLoose = keepLoose; assCrossT = 0f; assCrossLen = cross; }
            AssEnterLoaded();
            assPhase = 5;
        }

        void AssDropOld()
        {
            if (assOldTex != null)
            {
                bool used = false;
                if (assTex != null) foreach (Texture2D t in assTex) if (t == assOldTex) used = true;
                if (!used) AssFreeTex(assOldTex, assOldLoose);
            }
            assOldTex = null; assCrossLen = 0f;
            if (assBlend != null) { RenderTexture.ReleaseTemporary(assBlend); assBlend = null; }
        }

        // The loaded stage becomes the stage on screen.
        void AssEnterLoaded()
        {
            AssStage t = assLoading;
            assTex = assLoadTex; assTexLoose = assLoadLoose;
            assLoading = null; assLoadTex = null; assLoadLoose = null;
            assStage = t;
            assClock = 0f; assStageTime = 0f; assPasses = 0; assLastKey = -1;
            assFrame = t.Frames.Count > 0 ? 0 : -1;
            assFired.Clear(); assPause = false; assChoicesOn = false; assRandomIn = t.RandomEvery;
            AssSetView(t.Pitch, t.Height, t.Roll, assPhase == 3);
            AssSetLoop(t.LoopSound);
            AssSetMusic(t.Music.Length > 0 ? t.Music : assScene.Music);
            // the sounds of the stage before go (a sound both stages use stays)
            foreach (string k in new List<string>(assClips.Keys))
            {
                bool used = string.Equals(k, t.LoopSound, StringComparison.OrdinalIgnoreCase) || string.Equals(k, assMusicName ?? "", StringComparison.OrdinalIgnoreCase);
                foreach (AssSound x in t.Sounds) if (string.Equals(k, x.Sound, StringComparison.OrdinalIgnoreCase)) used = true;
                if (!used) AssFreeClip(k);
            }
            if (HiddenLog) Debug.Log(string.Format("[ConversationMode] A.S.S.: stage '{0}' ({1} frame(s), {2} fps, {3}, moves on by {4}).", t.Id, t.Frames.Count, t.Fps, t.Loop, t.Advance));
            AssOnFrame();
        }

        void AssSay(string text, bool pause)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || string.IsNullOrEmpty(text)) return;
            int tone = lay.ToneIndex();
            try { text = SvcFill(text, tone, -1, null); } catch { }
            lay.AssQuiet = false;
            lay.AddNpcLine(text);
            assLineOn = true; assPause = pause;
            AssOfferReplies(lay);
        }

        // A frame starts: its sounds, its dialogue break (once), the stage's choices from their frame on.
        // held = a "Once" stage that has reached its end and keeps its last frame up: no sound again.
        void AssOnFrame(bool held = false)
        {
            AssStage t = assStage;
            int i = assFrame;
            if (t == null || i < 0) return;
            if (!held) foreach (AssSound x in t.Sounds) if (x.Frame == i) AssPlaySound(x.Sound);
            for (int k = 0; k < t.Breaks.Count; k++)
            {
                AssBreak b = t.Breaks[k];
                if (b.Frame != i || assFired.Contains(k)) continue;
                assFired.Add(k);
                string line = null;
                if (b.Key.Length > 0)
                {
                    var keys = new List<string> { "ASS:" + assScene.Name + ":" + b.Key };
                    if (t.Tag.Length > 0) keys.Add("ASS:Interaction:" + t.Tag + ":" + b.Key);
                    line = ContextualResponses.FindKeys(assC, keys, b.Line.Length > 0 ? b.Line : null);
                }
                else line = b.Line;
                if (!string.IsNullOrEmpty(line)) AssSay(line, b.Pause);
            }
            if (t.Advance == "Choice" && !assChoicesOn && (i >= t.ChoiceFrame || assPasses > 0)) AssShowChoices();
        }

        // The stage's own choices, in the right panel (they stay until one is picked: the timed-offer clock only runs while
        // the NPC is not "talking", and a scene holds that state).
        void AssShowChoices()
        {
            AssStage t = assStage;
            ConversationLayout lay = CurrentLayout();
            assChoicesOn = true;
            if (lay == null || t.Choices.Count == 0 || !ConversationLayout.CategoriesLeft)
            {
                // nothing to pick (or the old topic-list layout, which has no right panel): the stage moves on by a click
                assChoiceVersion = -1;
                return;
            }
            var rows = new List<ConversationLayout.ResponseRow>();
            for (int k = 0; k < t.Choices.Count; k++)
            {
                AssChoice ch = t.Choices[k];
                string fb = ch.Text.Length > 0 ? ch.Text : "...";
                string[] labels = new string[3];
                for (int tn = 0; tn < 3; tn++) labels[tn] = RowSayWhole("Row:ASS:" + assScene.Name + ":" + t.Id + ":" + (k + 1), tn, new[] { fb, fb, fb });
                rows.Add(new ConversationLayout.ResponseRow { Labels = labels, Act = () => AssChoose(ch, labels) });
            }
            if (lay.HasResponseRows) lay.ClearResponseRows();
            lay.SetResponseRows(rows, false, null, null);
            lay.ServiceRows = true;
            lay.QuickRows = true;
            lay.StartQuickClock(3600f, false, null);
            assChoiceVersion = lay.ResponseVersion; assReplyVersion = -1;
        }

        void AssChoose(AssChoice ch, string[] labels)
        {
            ConversationLayout lay = CurrentLayout();
            if (assPhase != 5 || lay == null || ch == null) return;
            lay.ClearResponseRows();
            assChoiceVersion = -1; assChoicesOn = false;
            try { lay.AddPlayerLine(labels[Mathf.Clamp(lay.ToneIndex(), 0, 2)]); } catch { }
            Debug.Log("[ConversationMode] A.S.S.: choice '" + ch.Text + "' -> " + (ch.Bad ? "bad ending" : ch.Goto.Length > 0 ? ch.Goto : "next stage") + ".");
            if (ch.Bad) { AssFinish("Bad"); return; }
            AssGoto(ch.Goto);
        }

        // Timed replies to the NPC's scene line (stages without choices of their own): [List:AssReplies] (Choice = the stage's
        // interaction tag, or Any), worded by [Row:ASS:Reply:<Reply>:<Tone>] (the banter wording as the built-in).
        void AssOfferReplies(ConversationLayout lay)
        {
            AssStage t = assStage;
            if (t == null || lay == null || assChoicesOn || t.Advance == "Choice" || !MinigameBanterOn || !QuickOn()) return;
            if (lay.HasResponseRows && lay.ResponseVersion != assReplyVersion) return;
            string kind = t.Tag.Length > 0 ? t.Tag : "Any";
            List<string> replies = null;
            try
            {
                replies = Web.ListOnly("AssReplies", assC, null, CurTone(), kind);
                if ((replies == null || replies.Count == 0) && kind != "Any") { kind = "Any"; replies = Web.ListOnly("AssReplies", assC, null, CurTone(), kind); }   // a tag with no rows of its own
            }
            catch { }
            if (replies == null || replies.Count == 0) return;
            var rows = new List<ConversationLayout.ResponseRow>();
            foreach (string r in replies)
            {
                string reply = r;
                string[] fb = AssReplyFb(reply);
                string[] labels = new string[3];
                for (int tn = 0; tn < 3; tn++) labels[tn] = RowSayWhole("Row:ASS:Reply:" + reply, tn, fb);
                rows.Add(new ConversationLayout.ResponseRow { Labels = labels, Act = () => AssReply(reply, kind, labels) });
            }
            if (lay.HasResponseRows) lay.ClearResponseRows();
            lay.SetResponseRows(rows, false, null, null);
            lay.ServiceRows = true;
            lay.QuickRows = true;
            lay.StartQuickClock(3600f, false, null);
            assReplyVersion = lay.ResponseVersion; assReplyKind = kind; assReplyUntil = -1f;
        }

        // Built-in wording of a reply (a writer's [Row:ASS:Reply:<Reply>:<Tone>] line wins).
        static string[] AssReplyFb(string reply)
        {
            switch (reply)
            {
                case "Compliment": return new[] { "You are a delight.", "You're lovely, you know.", "Not bad at all." };
                case "TeaseBack": return new[] { "You are one to talk.", "Look who's talking.", "Says you." };
                case "Joke": return new[] { "And here I thought I was the charming one.", "Careful, I might get used to this.", "Don't let it go to your head." };
                case "Thank": return new[] { "Thank you, truly.", "Thank you.", "Thanks." };
                case "Reassure": return new[] { "There is no hurry at all.", "Take your time.", "Relax." };
                case "Honest": return new[] { "Honestly, yes.", "Yes, it is.", "Yes." };
            }
            return BanterFallback(reply);
        }

        void AssReply(string reply, string kind, string[] labels)
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = assC;
            if (assPhase != 5 || lay == null || c == null) return;
            int tone = CurTone();
            lay.ClearResponseRows();
            assReplyVersion = -1; assReplyUntil = -1f;
            lay.AddPlayerLine(labels[Mathf.Clamp(tone, 0, 2)]);
            Dictionary<string, float> v = AssVars(c, assScene);
            v["BadReplies"] = assBadReplies;
            float fit = 0f;
            try { fit = Web.Sum("AssReplyFit", c, 0f, Web.NoBuiltIn, v, null, tone, reply + ":" + kind); } catch { }
            string f = fit >= 1f ? "Good" : fit <= -0.5f ? "Bad" : "Flat";
            string bad = "Words";
            if (f == "Good")
            {
                try { if (!assDev) NpcDisposition.Change(c, "AssReplyGood", 1, "a good reply during a scene", v); } catch { }
                try { Face.Request("ASS:Reply:Good", "Hap", 3f, "scene reply landed"); } catch { }
            }
            else if (f == "Bad")
            {
                assBadReplies++;
                v["BadReplies"] = assBadReplies;
                try { bad = Web.FirstWord("AssBadReply", c, "Words", null, tone, reply + ":" + kind, v) ?? "Words"; } catch { }
                try { Face.Request("ASS:Reply:Bad", "Ang", 3f, "scene reply fell flat"); } catch { }
            }
            Debug.Log("[ConversationMode] A.S.S.: reply " + reply + " (" + kind + ") -> " + f + (f == "Bad" ? ", " + bad : "") + ".");
            if (f == "Bad" && bad == "End") { AssFinish("Bad"); return; }
            string fbLine = f == "Good" ? "Mm. Well said." : f == "Bad" ? "Careful, now." : null;
            string line = ContextualResponses.FindKeys(c, new List<string> { "ASS:" + assScene.Name + ":Reply:" + f, "ASS:Reply:" + f + ":" + kind, "ASS:Reply:" + f }, fbLine);
            if (!string.IsNullOrEmpty(line))
            {
                try { line = SvcFill(line, tone, -1, null); } catch { }
                lay.AssQuiet = false;
                lay.AddNpcLine(line);
                assLineOn = true;   // no pause, no new replies to a reply
            }
        }

        // The scene ends: how = Done (ran to its end) | Left (hold Esc) | Bad (a bad choice or reply).
        void AssFinish(string how)
        {
            if (assScene == null || assPhase >= 7) return;
            if (assPhase < 3) { AssAbort("left before it began"); return; }
            assEnd = how;
            AssClearRows();
            AssFade f = assScene.FadeOut;
            if (assPhase >= 3 && f.On && f.Time > 0.01f)
            {
                AssFadeLayer.Colour = f.Colour;
                if (assPhase != 3 && assPhase != 6)
                {
                    // from where the cover is now (a scene left while it is still fading in must not flash clear)
                    assPhase = 7; assPhaseLen = f.Time; assPhaseT = Mathf.Clamp01(AssFadeLayer.Alpha) * f.Time;
                    return;
                }
                // already covered (loading / between stages): close behind the cover, then fade the talk back in
                AssFadeLayer.Alpha = 1f;
                AssClose();
                assPhase = 8; assPhaseT = 0f; assPhaseLen = f.Time;
                return;
            }
            AssClose();
            AssFadeLayer.Alpha = 0f;
            AssDone();
        }

        // Everything of the scene goes; the talk's own picture and menus return.
        void AssClose()
        {
            ConversationLayout lay = CurrentLayout();
            AssStopSounds();
            AssRestoreGameMusic();
            AssDropOld();
            AssFreeStage(null);
            AssFreeAll(assLoadTex, assLoadLoose, null);
            assLoading = null; assLoadTex = null; assLoadLoose = null;
            AssFreeClips(null);
            AssSetView(0f, 0f, 0f, true);
            assStage = null; assFrame = -1; assLineOn = false; assPause = false;
            if (lay != null) { lay.AssDetach(); lay.AssQuiet = false; }
            assPanel = null;
        }

        // After the last fade: time passes, the NPC's opinion and memory, the last word.
        void AssDone()
        {
            AssScene s = assScene; SocialContext c = assC; string how = assEnd ?? "Done"; bool dev = assDev;
            assScene = null; assVariant = null; assC = null; assPhase = 0; assEnd = null; assDev = false;
            assNoSave = false;
            ConversationLayout lay = CurrentLayout();
            if (lay != null) lay.AssHoldEnd();
            assCancelBack = true;   // Esc closes the talk again once the key is up (AssAfterTick)
            if (s == null) return;
            Debug.Log("[ConversationMode] A.S.S.: scene '" + s.Name + "' ended (" + how + ")" + (dev ? ", a test play from the dev tool: no outcome." : "."));
            if (c == null || c.Npc == null || !ReferenceEquals(c, Social.Current)) return;
            if (dev) return;   // "Play in game" is for looking at a scene: no time passes, no opinion, memory or cooldown
            try
            {
                if (s.Hours > 0f && how != "Bad") DaggerfallUnity.Instance.WorldTime.Now.RaiseTime(s.Hours * 3600f);
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: time: " + e.Message); }
            try
            {
                Ass.lastEnd[c.Npc.Key] = DaggerfallUnity.Instance.WorldTime.Now.ToSeconds();
                Ass.lastBad[c.Npc.Key] = how == "Bad" ? 1 : 0;
            }
            catch { }
            Dictionary<string, float> v = AssVars(c, s);
            v["BadReplies"] = assBadReplies;
            string act = how == "Bad" ? "AssBad" : how == "Left" ? "AssLeft" : "AssDone";
            try { NpcDisposition.Change(c, act, 1, "a scene together (" + s.Name + ", " + how + ")", v); }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: outcome: " + e.Message); }
            try { if (how != "Left") Face.Request("ASS:" + how, how == "Bad" ? "Ang" : "Hap", 3f, "scene ended"); } catch { }
            if (lay == null) return;
            string line = AssLine(c, s, "End:" + how, how == "Bad" ? "That is quite enough." : null);
            if (!string.IsNullOrEmpty(line))
            {
                try { line = SvcFill(line, lay.ToneIndex(), -1, null); } catch { }
                SayLines(SplitSpeech(line), null);
            }
        }

        /// <summary>The talk closes (Goodbye can't be reached during a scene; this is death, a load, an error): everything
        /// of the scene is dropped at once, with no outcome.</summary>
        internal void AssAbort(string why)
        {
            if (assScene == null) return;
            Debug.Log("[ConversationMode] A.S.S.: scene '" + assScene.Name + "' dropped (" + why + ").");
            try { AssClearRows(); } catch { }
            try { AssClose(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] A.S.S.: close: " + e.Message); }
            AssFadeLayer.Alpha = 0f;
            assScene = null; assVariant = null; assC = null; assPhase = 0; assEnd = null; assDev = false;
            assNoSave = false;
            try { ConversationLayout lay = CurrentLayout(); if (lay != null) lay.AssHoldEnd(); } catch { }
            assCancelBack = true;
        }

        // Every frame of a talk with no scene running: after a scene, Esc may close the talk again, but only once the key
        // that left the scene has been let go (its release must not close the conversation as well).
        bool assCancelBack;
        void AssAfterTick()
        {
            if (!assCancelBack) return;
            if (Input.GetKey(KeyCode.Escape) || Input.GetKeyUp(KeyCode.Escape)) return;
            assCancelBack = false;
            SetCancel(true);
        }

        // ----- the frame loop (from TickCore while a scene runs) -----
        void AssTick()
        {
            if (assScene == null) return;
            ConversationLayout lay = CurrentLayout();
            if (lay == null || !ReferenceEquals(assC, Social.Current)) { AssAbort("the talk changed"); return; }
            float dt = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            assPhaseT += dt;
            float k = assPhaseLen > 0.001f ? Mathf.Clamp01(assPhaseT / assPhaseLen) : 1f;
            AssViewTick(dt);
            AssMusicTick(dt);
            switch (assPhase)
            {
                case 1:   // the answer line is being said; then the talk fades out
                    if (!Input.GetKeyDown(KeyCode.Escape) && (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
                        lay.AssClick();   // the answer can be clicked away like any line
                    if (assPhaseT > 0.15f && (lay.AssLineDone || assPhaseT >= assPhaseLen))
                    {
                        AssFade f = assScene.FadeIn;
                        if (f.On && f.Time > 0.01f) { AssFadeLayer.Colour = f.Colour; assPhase = 2; assPhaseT = 0f; assPhaseLen = f.Time; }
                        else { AssCover(); }
                    }
                    else AssEscTick(false);
                    break;
                case 2:
                    AssFadeLayer.Alpha = k;
                    if (k >= 1f) AssCover();
                    break;
                case 3:   // covered (or a cut at the start): the stage loads a few frames at a time
                    if (AssLoadStep(AssFadeLayer.Alpha >= 0.99f ? 0.012f : 0f))
                    {
                        AssEnterLoaded();
                        assPhase = 4; assPhaseT = 0f;
                        assPhaseLen = AssFadeLayer.Alpha >= 0.99f ? assPhaseLen : 0f;
                    }
                    break;
                case 4:
                    AssFadeLayer.Alpha = assPhaseLen > 0.001f ? 1f - k : 0f;
                    AssPlay(lay, dt);
                    if (assPhase == 4 && k >= 1f) { AssFadeLayer.Alpha = 0f; assPhase = 5; }
                    break;
                case 5:
                    AssPlay(lay, dt);
                    break;
                case 6:   // fade to black, then the next stage loads behind it
                    AssFadeLayer.Alpha = k;
                    if (k >= 1f)
                    {
                        float half = assPhaseLen;
                        // covered: the stage before is freed first, then the next one loads (never two stages in memory)
                        try { if (assLoop != null) assLoop.Stop(); } catch { }
                        assLoopName = null;
                        AssDropOld();
                        AssFreeStage(null);
                        assFrame = -1;
                        assLoading = assVariant.Stages[assNextIndex]; assLoadTex = null;
                        assPhase = 3; assPhaseT = 0f; assPhaseLen = half;
                    }
                    break;
                case 7:
                    AssFadeLayer.Alpha = k;
                    if (k >= 1f) { AssClose(); assPhase = 8; assPhaseT = 0f; }
                    break;
                case 8:
                    AssFadeLayer.Alpha = 1f - k;
                    if (k >= 1f) { AssFadeLayer.Alpha = 0f; AssDone(); }
                    break;
            }
        }

        // The screen is covered (or there is no fade): the talk's picture goes, the scene's layer comes, stage 1 loads.
        void AssCover()
        {
            ConversationLayout lay = CurrentLayout();
            SocialContext c = assC;
            if (lay == null || !AssAllowed(c)) { AssAbort("not allowed"); return; }
            bool faded = assScene.FadeIn.On && assScene.FadeIn.Time > 0.01f;
            AssFadeLayer.Colour = assScene.FadeIn.Colour;
            AssFadeLayer.Alpha = faded ? 1f : 0f;
            try { ResetLook("a scene starts"); } catch { }   // a zoomed / panned portrait view would magnify the scene's picture too
            assPanel = new AssPanel { Owner = this };
            lay.AssAttach(assPanel);
            lay.AssQuiet = true;
            assLoading = assVariant.Stages[0]; assLoadTex = null; assNextIndex = 0;
            assPhase = 3; assPhaseT = 0f; assPhaseLen = faded ? assScene.FadeIn.Time : 0f;
        }

        void AssMusicTick(float dt)
        {
            try
            {
                if (assRing != null && assMusic != null && assMusic.isPlaying && assMusic.clip == assRing.Clip) assRing.Pump(assMusic);   // v0.99.49 CM: music
                AssSongTick();   // v0.99.49 Song: music
                if (assMusic != null && assMusic.isPlaying)
                {
                    // in over half a second; with the scene's fade when it ends
                    float want = AssMusicVolume() * (assPhase >= 7 ? 1f - Mathf.Clamp01(assPhaseT / Mathf.Max(0.01f, assPhaseLen)) : 1f);
                    assMusicVol = Mathf.MoveTowards(assMusicVol, want, dt * 2f * Mathf.Max(0.05f, AssMusicVolume()));
                    if (assPhase >= 7) assMusicVol = Mathf.Min(assMusicVol, want);
                    assMusic.volume = assMusicVol;
                }
                if (assLoop != null && assLoop.isPlaying) assLoop.volume = AssSoundVolume() * (assPhase >= 7 ? 1f - Mathf.Clamp01(assPhaseT / Mathf.Max(0.01f, assPhaseLen)) : 1f);
            }
            catch { }
        }

        // Esc: a tap skips the stage, holding it leaves the scene. true = Esc was used this frame.
        bool AssEscTick(bool canSkip)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) { assEscDown = Time.unscaledTime; assEscUsed = false; return true; }
            if (assEscDown >= 0f && Input.GetKey(KeyCode.Escape))
            {
                if (!assEscUsed && Time.unscaledTime - assEscDown >= AssEscHold)
                {
                    assEscUsed = true;
                    Debug.Log("[ConversationMode] A.S.S.: Esc held, leaving the scene.");
                    AssFinish("Left");
                }
                return true;
            }
            if (assEscDown >= 0f && Input.GetKeyUp(KeyCode.Escape))
            {
                bool tap = !assEscUsed;
                assEscDown = -1f;
                if (tap && canSkip && assPhase == 5 && assStage != null)
                {
                    Debug.Log("[ConversationMode] A.S.S.: Esc, stage '" + assStage.Id + "' skipped.");
                    AssGoto(assStage.Next);
                }
                return true;
            }
            return false;
        }

        // One frame of the stage on screen (the same rules as the editor's preview).
        void AssPlay(ConversationLayout lay, float dt)
        {
            AssStage t = assStage;
            if (t == null) return;
            if (assOldTex != null)
            {
                assCrossT += dt;
                if (assCrossT >= assCrossLen) AssDropOld();
            }
            // input: Esc, then a click / key (finishes the line on screen, else moves a click stage on)
            bool esc = AssEscTick(true);
            if (assScene == null || assPhase >= 6 || assStage != t) return;
            bool click = !esc && (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
            if (click && Input.GetMouseButtonDown(0) && lay.AssMouseOnRows) click = false;   // that click picks a row
            if (click && !lay.AssClick())
            {
                if (t.Advance == "Click" || (t.Advance == "Choice" && assChoicesOn && assChoiceVersion < 0)) { AssGoto(t.Next); return; }
            }
            // the line on screen
            bool lineBusy = assLineOn && !lay.AssLineDone;
            if (assLineOn && !lineBusy)
            {
                assLineOn = false; assPause = false;
                lay.AssQuiet = true;
                if (assReplyVersion >= 0 && assReplyUntil < 0f)
                {
                    float w = 4f;
                    try { w = Web.Sum("AssReplyWindow", assC, 4f, Web.NoBuiltIn, (Dictionary<string, float>)null, null, CurTone(), assReplyKind); } catch { }
                    assReplyUntil = Time.unscaledTime + Mathf.Max(1f, w) * Mathf.Clamp(ConversationLayout.QuickTimeScale, 0.5f, 4f);
                }
            }
            if (assReplyVersion >= 0 && assReplyUntil >= 0f && Time.unscaledTime >= assReplyUntil)
            {
                if (lay.HasResponseRows && lay.ResponseVersion == assReplyVersion) lay.ClearResponseRows();
                assReplyVersion = -1; assReplyUntil = -1f;
            }
            // the stage's choices must be on screen until one is picked (a row click that came too early, during the
            // fade-in, or anything else that cleared the panel)
            if (assPhase == 5 && assChoicesOn && assChoiceVersion >= 0 && !(lay.HasResponseRows && lay.ResponseVersion == assChoiceVersion))
                AssShowChoices();
            // frames
            if (t.Frames.Count > 0 && !(assPause && lineBusy))
            {
                assClock += dt;
                int i, p, pos;
                Ass.FrameAt(t, assClock, out i, out p, out pos);
                int key = p * 100000 + pos;
                if (key != assLastKey)
                {
                    assLastKey = key; assFrame = i;
                    assPasses = t.Loop != "Once" ? p : (assClock * t.Fps >= Ass.PassTicks(t) ? 1 : 0);
                    AssOnFrame(t.Loop == "Once" && p >= 1);
                    if (assScene == null || assStage != t || assPhase >= 6) return;
                }
            }
            assStageTime += dt;
            // random lines
            if (t.RandomOn && !assLineOn)
            {
                assRandomIn -= dt;
                if (assRandomIn <= 0f)
                {
                    assRandomIn = t.RandomEvery;
                    var keys = new List<string> { "ASS:" + assScene.Name + ":" + t.Id + ":Random", "ASS:" + assScene.Name + ":Random" };
                    if (t.Tag.Length > 0) keys.Add("ASS:Interaction:" + t.Tag);
                    string fb = t.RandomLines.Count > 0 ? t.RandomLines[UnityEngine.Random.Range(0, t.RandomLines.Count)] : null;
                    string line = ContextualResponses.FindKeys(assC, keys, fb);
                    if (!string.IsNullOrEmpty(line)) AssSay(line, false);
                }
            }
            // moving on
            bool onceDone = t.Loop == "Once" && assClock * t.Fps >= Ass.PassTicks(t);
            bool go = false;
            if (t.Advance == "Loops") go = assPasses >= Mathf.Max(1, (int)t.Count) || onceDone;
            else if (t.Advance == "Seconds") go = assStageTime >= t.Count;
            else if (t.Advance == "LineEnd")
            {
                // breaks on frames the stage does not have can never be said: they do not hold the stage
                int can = 0;
                foreach (AssBreak b in t.Breaks) if (b.Frame >= 0 && b.Frame < t.Frames.Count) can++;
                go = can > 0 ? (assFired.Count >= can && !assLineOn) : (assPasses >= 1 || onceDone);
            }
            else if (t.Advance == "Choice" && t.Choices.Count == 0) go = assPasses >= 1 || onceDone;   // nothing to choose
            if (t.Frames.Count == 0 && (t.Advance == "Loops" || t.Advance == "LineEnd")) go = !assLineOn;
            if (go) AssGoto(t.Next);
        }

        // ----- drawing (AssPanel.Draw, Repaint only) -----
        internal void AssDraw(AssPanel p)
        {
            AssStage t = assStage;
            if (assScene == null || t == null || assTex == null || assFrame < 0 || assFrame >= assTex.Length) return;
            Texture2D tex = assTex[assFrame];
            if (tex == null) return;
            Rect view = ViewRect();
            Rect r = Ass.FrameRect(tex.width, tex.height, view, t.Fit, t.Anchor);
            bool lit = t.Lit && InWorldPortrait.Ready;
            bool cross = assOldTex != null && assCrossLen > 0f;
            float oldA = cross ? Mathf.Clamp01(1f - assCrossT / assCrossLen) : 0f;
            if (lit)
            {
                if (cross && oldA > 0.004f)
                {
                    // the room's light must fall on both pictures: they are mixed into one picture first
                    Texture mix = AssMix(view, tex, r, oldA);
                    if (mix != null)
                    {
                        InWorldPortrait.SubmitFlat(p, view, mix, 1f);
                        InWorldPortrait.InvalidateRender();   // the same picture object with new content: render it again
                        return;
                    }
                }
                InWorldPortrait.SubmitFlat(p, r, tex, 1f);
                if (cross && oldA > 0.004f) DaggerfallUI.DrawTexture(assOldRect, assOldTex, ScaleMode.StretchToFill, true, new Color(LitPanel.Tint.r, LitPanel.Tint.g, LitPanel.Tint.b, oldA));
                return;
            }
            // on screen (no in-world portraits, or the stage is not lit): the portrait tint stands in for the room's light
            Color tint = t.Lit ? LitPanel.Tint : Color.white;
            DaggerfallUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true, new Color(tint.r, tint.g, tint.b, 1f));
            if (cross && oldA > 0.004f) { Color ot = assOldLit ? LitPanel.Tint : Color.white; DaggerfallUI.DrawTexture(assOldRect, assOldTex, ScaleMode.StretchToFill, true, new Color(ot.r, ot.g, ot.b, oldA)); }
        }

        // Crossfade, lit: the new frame with the old one over it (fading out), drawn into one picture the size of the view.
        Texture AssMix(Rect view, Texture2D tex, Rect r, float oldA)
        {
            if (assBlendBroken) return null;
            RenderTexture prev = RenderTexture.active;
            bool pushed = false;
            try
            {
                float k = Mathf.Min(1f, 1080f / Mathf.Max(1f, view.height));
                int w = Mathf.Max(16, Mathf.RoundToInt(view.width * k)), h = Mathf.Max(16, Mathf.RoundToInt(view.height * k));
                if (assBlend != null && (assBlend.width != w || assBlend.height != h)) { RenderTexture.ReleaseTemporary(assBlend); assBlend = null; }
                if (assBlend == null)
                {
                    assBlend = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    assBlend.filterMode = FilterMode.Point; assBlend.name = "ASS crossfade";
                }
                RenderTexture.active = assBlend;
                GL.PushMatrix(); pushed = true;
                GL.LoadPixelMatrix(0, w, h, 0);
                GL.Clear(true, true, new Color(0f, 0f, 0f, 0f));
                Rect a = new Rect((r.x - view.x) * k, (r.y - view.y) * k, r.width * k, r.height * k);
                Rect b = new Rect((assOldRect.x - view.x) * k, (assOldRect.y - view.y) * k, assOldRect.width * k, assOldRect.height * k);
                Rect uv = new Rect(0f, 0f, 1f, 1f);
                Graphics.DrawTexture(a, tex, uv, 0, 0, 0, 0, new Color(0.5f, 0.5f, 0.5f, 0.5f));
                Graphics.DrawTexture(b, assOldTex, uv, 0, 0, 0, 0, new Color(0.5f, 0.5f, 0.5f, 0.5f * oldA));
                return assBlend;
            }
            catch (Exception e)
            {
                assBlendBroken = true;
                Debug.LogWarning("[ConversationMode] A.S.S.: crossfade picture: " + e.Message + " (the old frame is drawn unlit instead).");
                return null;
            }
            finally
            {
                if (pushed) GL.PopMatrix();
                RenderTexture.active = prev;
            }
        }

        // ---------------- self-check (WebSelfTest "Ass") ----------------
        internal static string AssTestRun()
        {
            var bad = new List<string>();
            try
            {
                foreach (string t in new[] { "AssChance", "AssAgainSoon", "AssReplyFit", "AssReplyWindow" })
                    if (!Web.HasTable("Sum", t)) bad.Add("no Sum:" + t);
                foreach (string t in new[] { "AssAnswer", "AssBadReply" })
                    if (!Web.HasTable("First", t)) bad.Add("no First:" + t);
                // v0.99.49 scene music refs
                if (!AssMusicRef("CM:CMMusic_Minigame") || !AssMusicRef("Song:song_tavern") || AssMusicRef("CMMusic_Minigame") || AssMusicRef(null)) bad.Add("music ref parse");
                if (!Enum.IsDefined(typeof(SongFiles), "song_tavern") || Enum.IsDefined(typeof(SongFiles), "Song_Tavern")) bad.Add("song names");
                var c = new SocialContext { Npc = new SocialNpcRecord { Key = "cm-ass-selftest" } };
                // the answer table: a clear yes, the cooldown, a lost roll
                var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "HoursSince", 100f }, { "Soon", 2f }, { "Chance", 1f }, { "Roll", 0.5f }, { "Nsfw", 0f }, { "Bad", 0f } };
                if (Web.FirstWord("AssAnswer", c, "No", null, 1, "Test", v) != "Yes") bad.Add("AssAnswer yes");
                v["HoursSince"] = 1f;
                if (Web.FirstWord("AssAnswer", c, "No", null, 1, "Test", v) != "Later") bad.Add("AssAnswer later");
                v["HoursSince"] = 100f; v["Chance"] = 0.2f;
                if (Web.FirstWord("AssAnswer", c, "Yes", null, 1, "Test", v) != "No") bad.Add("AssAnswer no");
                if (Web.ListOnly("AssReplies", c, null, 1, "Any").Count < 2) bad.Add("AssReplies Any");
                foreach (string act in new[] { "AssDone", "AssLeft", "AssBad" })
                {
                    var ev = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Nsfw", 1f } };
                    string kind = Web.FirstWord("EventKind", c, "None", null, -1, act, ev);
                    string want = act == "AssBad" ? "AssSceneBad" : "AssSceneLewd";
                    if (kind != want) bad.Add("EventKind " + act + " = " + kind);
                    ev["Nsfw"] = 0f;
                    kind = Web.FirstWord("EventKind", c, "None", null, -1, act, ev);
                    if (kind != (act == "AssBad" ? "AssSceneBad" : "AssScene")) bad.Add("EventKind " + act + " (SFW) = " + kind);
                }
                if (Web.Sum("OpinionChange", c, 0f, Web.NoBuiltIn, (Dictionary<string, float>)null, null, 1, "AssBad") >= 0f) bad.Add("OpinionChange AssBad is not a loss");
                // settings text -> scene
                string why;
                AssScene s = Ass.Parse("{\"Format\":1,\"Name\":\"T\",\"Kind\":\"SFW\",\"Hours\":2,\"FadeIn\":{\"On\":true,\"Colour\":\"ff0000\",\"Time\":1.5},\"Variants\":["
                    + "{\"Gender\":\"Any\",\"Race\":\"Any\",\"Stages\":[{\"Id\":\"1\",\"Frames\":[\"a\",\"b\",\"c\",\"d\"],\"Holds\":[1,3,1,1],\"Fps\":4,\"Loop\":\"PingPong\",\"Advance\":\"Choice\","
                    + "\"View\":{\"Pitch\":-120,\"Height\":0.5,\"Roll\":10},\"Breaks\":[{\"Frame\":1,\"Key\":\"hello\",\"Line\":\"Hi.\",\"Pause\":true}],\"Choices\":[{\"Text\":\"Go\",\"Goto\":\"End\",\"Bad\":true}]}]},"
                    + "{\"Gender\":\"Female\",\"Race\":\"Any\",\"Stages\":[]},{\"Gender\":\"Female\",\"Race\":\"Dark Elf\",\"Stages\":[]},{\"Gender\":\"Any\",\"Race\":\"Nord\",\"Stages\":[]}]}", out why);
                if (s == null) bad.Add("parse: " + why);
                else
                {
                    AssStage t = s.Variants[0].Stages[0];
                    if (s.Nsfw || s.Hours != 2f || !s.FadeIn.On || s.FadeIn.Colour.r < 0.99f || s.FadeIn.Colour.g > 0.01f || s.FadeIn.Time != 1.5f) bad.Add("parse scene fields");
                    if (t.Frames.Count != 4 || t.Holds[1] != 3 || t.Fps != 4f || t.Loop != "PingPong" || t.Advance != "Choice" || t.Pitch != -Ass.MaxPitch || t.Roll != 10f
                        || t.Breaks.Count != 1 || !t.Breaks[0].Pause || t.Choices.Count != 1 || !t.Choices[0].Bad || t.Choices[0].Goto != "End") bad.Add("parse stage fields");
                    // variant order: race + gender, gender, race, any
                    if (Ass.PickVariant(s, "Female", "DarkElf") != s.Variants[2]) bad.Add("variant race+gender");
                    if (Ass.PickVariant(s, "Female", "Breton") != s.Variants[1]) bad.Add("variant gender");
                    if (Ass.PickVariant(s, "Male", "Nord") != s.Variants[3]) bad.Add("variant race");
                    if (Ass.PickVariant(s, "Male", "Breton") != s.Variants[0]) bad.Add("variant any");
                    // timing: ping-pong order 0 1 2 3 2 1, holds 1 3 1 1 -> 10 ticks a pass, 4 ticks a second
                    int f, p, pos;
                    if (Ass.PassTicks(t) != 10) bad.Add("pass ticks " + Ass.PassTicks(t));
                    Ass.FrameAt(t, 0f, out f, out p, out pos); if (f != 0 || p != 0) bad.Add("frame at 0");
                    Ass.FrameAt(t, 0.26f, out f, out p, out pos); if (f != 1) bad.Add("frame at 0.26 = " + f);
                    Ass.FrameAt(t, 0.99f, out f, out p, out pos); if (f != 1) bad.Add("frame at 0.99 = " + f);
                    Ass.FrameAt(t, 1.01f, out f, out p, out pos); if (f != 2) bad.Add("frame at 1.01 = " + f);
                    Ass.FrameAt(t, 1.51f, out f, out p, out pos); if (f != 2 || pos != 4) bad.Add("frame at 1.51 = " + f + "/" + pos);
                    Ass.FrameAt(t, 2.51f, out f, out p, out pos); if (f != 0 || p != 1) bad.Add("frame at 2.51 = " + f + " pass " + p);
                    t.Loop = "Once";
                    Ass.FrameAt(t, 30f, out f, out p, out pos); if (f != 3 || p != 1) bad.Add("once holds the last frame");
                }
                // placing: 320x200 in a 1600x900 view
                Rect view = new Rect(0, 0, 1600, 900);
                Rect a = Ass.FrameRect(320, 200, view, "Height", "Centre");
                if (Mathf.Abs(a.width - 1440f) > 0.5f || Mathf.Abs(a.x - 80f) > 0.5f || a.height != 900f) bad.Add("rect Height " + a);
                a = Ass.FrameRect(320, 200, view, "Fill", "Top");
                if (Mathf.Abs(a.width - 1600f) > 0.5f || Mathf.Abs(a.height - 1000f) > 0.5f || a.y != 0f) bad.Add("rect Fill " + a);
                a = Ass.FrameRect(320, 200, view, "Stretch", "Left");
                if (a.width != 1600f || a.height != 900f) bad.Add("rect Stretch " + a);
                // children and quest NPCs are refused in code whatever the tables say
                if (AssAllowed(null)) bad.Add("allowed without an NPC");
            }
            catch (Exception e) { bad.Add("error " + e.Message); }
            return bad.Count == 0 ? "ok" : "FAIL " + string.Join(", ", bad.ToArray());
        }
    }
}
