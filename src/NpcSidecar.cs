// Censor step 2: NPC sidecar reader (same code in CM, DP and WeeberfallCensor).
using System;
using System.Collections.Generic;
using FullSerializer;
using UnityEngine;

namespace ConversationMode
{
    // NPC SIDECAR FILES (censor step 2, user go 2026-12-23 03:04; format doc research/npc-sidecar-format.md).
    // Everything that is not NPC Flat Replacer's own data (portrait spots, tags, mouth places, NPC tags, censor keys,
    // look, Lower borrow) lives in StreamingAssets/ConversationMode/<same file name as the NPCFR json>, so the NPCFR
    // JSONs stay plain NPCFR. A reader calls Merge(npcfrFileName, npcfrText) and parses the result as before: each
    // record gets the sidecar keys merged in. Order per key: the sidecar record (matched by replacer identity:
    // ReplaceTextureArchive + ReplaceTextureRecord + FlatPortrait, + FlatTextureName for custom-name records), then the
    // old key in the NPCFR record itself, then the sidecar's file "Default" block. A sidecar value of null removes the key.
    // No sidecar file = the text comes back unchanged (exactly today's behaviour).
    internal static class NpcSidecar
    {
        public const string Folder = "ConversationMode";
        const string SidecarLogTag = "[ConversationMode] ";
        public static readonly string[] Keys = {
            "PortraitFocus", "PortraitFocusCen", "PortraitTags", "PortraitTagsCen", "MouthOverlay", "MouthOverlayCen",
            "NpcTags", "CensoredHide", "Look", "LookCen", "CenLowerFrom", "BodyMask", "BodyMaskCen", "Outfit", "OutfitCen", "Activity", "ActivityCen", "SecondPerson", "SecondPersonCen", "ASS", "ASSCen" };
        // Keys this reader does not need (set once by the reader's own code before the first Merge, e.g. DP / censor / game
        // link: { "BodyMask", "BodyMaskCen" }), so big values it never reads are not copied into the NPCFR text. Null = all.
        public static string[] Skip;

        sealed class Side
        {
            public long Stamp;
            public Dictionary<string, fsData> Default;
            public readonly Dictionary<string, Dictionary<string, fsData>> ByIdentity = new Dictionary<string, Dictionary<string, fsData>>(StringComparer.Ordinal);
        }
        static readonly Dictionary<string, Side> sides = new Dictionary<string, Side>(StringComparer.OrdinalIgnoreCase);
        public static int Files, Records, Merged;

        public static string PathOf(string npcfrFileName)
        {
            return System.IO.Path.Combine(System.IO.Path.Combine(Application.streamingAssetsPath, Folder), System.IO.Path.GetFileName(npcfrFileName));
        }

        static int Int(Dictionary<string, fsData> d, string key, int fallback)
        {
            fsData v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v.IsInt64) return (int)v.AsInt64;
            if (v.IsDouble) return (int)v.AsDouble;
            if (v.IsString) { int i; if (int.TryParse(v.AsString, out i)) return i; }
            return fallback;
        }

        /// <summary>Replacer identity of a record (NPCFR record or sidecar record).</summary>
        public static string Identity(Dictionary<string, fsData> d)
        {
            string id = Int(d, "ReplaceTextureArchive", -1) + "|" + Int(d, "ReplaceTextureRecord", -1) + "|" + Int(d, "FlatPortrait", -1);
            fsData n;
            if (d != null && d.TryGetValue("FlatTextureName", out n) && n != null && n.IsString)
            {
                string s = n.AsString.Trim();
                if (s.Length > 0 && s != "-1") id += "|" + s;
            }
            return id;
        }

        static Side Load(string npcfrFileName)
        {
            string path = PathOf(npcfrFileName);
            long stamp;
            try { if (!System.IO.File.Exists(path)) { sides.Remove(npcfrFileName); return null; } stamp = System.IO.File.GetLastWriteTimeUtc(path).Ticks; }
            catch { return null; }
            Side s;
            if (sides.TryGetValue(npcfrFileName, out s) && s.Stamp == stamp) return s;
            s = new Side { Stamp = stamp };
            try
            {
                string text = System.IO.File.ReadAllText(path);
                if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
                fsData data;
                if (fsJsonParser.Parse(text, out data).Failed || data == null || !data.IsDictionary)
                {
                    Debug.LogWarning(SidecarLogTag + "Sidecar " + System.IO.Path.GetFileName(path) + " is not a JSON object; ignored.");
                    s.Default = null;
                }
                else
                {
                    var root = data.AsDictionary;
                    fsData def, recs;
                    if (root.TryGetValue("Default", out def) && def != null && def.IsDictionary) s.Default = def.AsDictionary;
                    if (root.TryGetValue("Records", out recs) && recs != null && recs.IsList)
                        foreach (fsData r in recs.AsList)
                            if (r != null && r.IsDictionary) s.ByIdentity[Identity(r.AsDictionary)] = r.AsDictionary;
                    Files++;
                    Records += s.ByIdentity.Count;
                }
            }
            catch (Exception e) { Debug.LogWarning(SidecarLogTag + "Sidecar " + System.IO.Path.GetFileName(path) + " not read: " + e.Message); }
            sides[npcfrFileName] = s;
            return s;
        }

        /// <summary>The NPCFR JSON text with this file's sidecar merged into every record; the same text when there is
        /// no sidecar or the text is not an NPCFR list.</summary>
        public static string Merge(string npcfrFileName, string text)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(npcfrFileName)) return text;
            Side s = Load(npcfrFileName);
            if (s == null || (s.Default == null && s.ByIdentity.Count == 0)) return text;
            try
            {
                string t = text[0] == '\uFEFF' ? text.Substring(1) : text;
                fsData data;
                if (fsJsonParser.Parse(t, out data).Failed || data == null || !data.IsList) return text;
                foreach (fsData item in data.AsList)
                {
                    if (item == null || !item.IsDictionary) continue;
                    var d = item.AsDictionary;
                    Dictionary<string, fsData> rec;
                    s.ByIdentity.TryGetValue(Identity(d), out rec);
                    foreach (string key in Keys)
                    {
                        if (Skip != null && Array.IndexOf(Skip, key) >= 0) continue;
                        fsData v;
                        if (rec != null && rec.TryGetValue(key, out v))
                        {
                            if (v == null || v.IsNull) d.Remove(key); else d[key] = v;
                            Merged++;
                        }
                        else if (d.ContainsKey(key)) { }   // the old key in the NPCFR record
                        else if (s.Default != null && s.Default.TryGetValue(key, out v) && v != null && !v.IsNull) d[key] = v;
                    }
                }
                return fsJsonPrinter.CompressedJson(data);
            }
            catch (Exception e) { Debug.LogWarning(SidecarLogTag + "Sidecar merge for " + npcfrFileName + " failed: " + e.Message); return text; }
        }

        /// <summary>Self-test on made-up text (no files needed).</summary>
        public static string TestRun()
        {
            var fails = new List<string>();
            fsData a, b;
            fsJsonParser.Parse("{\"ReplaceTextureArchive\":182,\"ReplaceTextureRecord\":3,\"FlatPortrait\":6918203,\"FlatTextureName\":\"-1\"}", out a);
            fsJsonParser.Parse("{\"ReplaceTextureArchive\":182,\"ReplaceTextureRecord\":3,\"FlatPortrait\":6918203}", out b);
            if (Identity(a.AsDictionary) != Identity(b.AsDictionary)) fails.Add("identity: FlatTextureName -1 must not count");
            if (Identity(a.AsDictionary) != "182|3|6918203") fails.Add("identity " + Identity(a.AsDictionary));
            if (Merge("no-such-file-" + Guid.NewGuid().ToString("N") + ".json", "[{\"FlatPortrait\":1}]") != "[{\"FlatPortrait\":1}]") fails.Add("no sidecar must keep the text");
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.ToArray());
        }
    }
}
