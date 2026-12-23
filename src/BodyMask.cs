// v0.99.16 BODY MASKS for Touch (user go 2026-12-23 03:38 local; spec research/body-mask-spec.md section 3).
// v0.99.17 (user 12-23 03:44 local: "just have them stored inside the jsons that the NPCs other info is stored in"): a mask
// lives in the NPC's sidecar record (StreamingAssets/ConversationMode/<npcfr name>.json, research/npc-sidecar-format.md):
//   "BodyMask":    {"Upper": {"W":64,"H":64,"By":"scan","Rows":["", "12.20B32.", ...]}, "Lower": {...},
//                   "Upper_Hap", "Upper_Ang", "Lower_Hap", "Lower_Ang" (optional; else the slot's plain key)}
//   "BodyMaskCen": the same for the censored portrait (no fallback to BodyMask, like every Cen key).
// A mask covers the whole portrait image (0..1 across and down); W x H is only its grid. Rows top to bottom, run-length
// count + letter: "." nothing, "B" Breasts, "U" Butt, "C" Crotch; "" = empty row; a row must add up to W (else it is
// read as empty). Unknown letters = nothing. The 0.99.16 BodyMask_<image>.png files stay a FALLBACK (no sidecar mask).
// Masks are decoded on first use and kept on their sidecar record (instance data, rebuilt with the NPCFR records).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FullSerializer;
using UnityEngine;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    internal static class BodyMask
    {
        public const int PartNone = 0, PartBreasts = 1, PartButt = 2, PartCrotch = 3;

        internal sealed class Mask
        {
            public int W, H;
            public byte[] Parts;       // row 0 = the TOP row, W per row
            public bool AnyCrotch;     // at least one crotch cell (a scan can miss a clothed crotch)
            public string File;        // where it came from (for the log)
            public int BadRows;
        }

        static int PartOf(char ch)
        {
            switch (ch)
            {
                case 'B': return PartBreasts;
                case 'U': return PartButt;
                case 'C': return PartCrotch;
                default: return PartNone;
            }
        }

        /// <summary>One run-length row into parts[offset..offset+w). False (row left empty) when it does not add up to w.</summary>
        internal static bool DecodeRow(string row, byte[] parts, int offset, int w)
        {
            if (string.IsNullOrEmpty(row)) return true;
            int x = 0, n = 0;
            bool digits = false;
            var tmp = new byte[w];
            for (int i = 0; i < row.Length; i++)
            {
                char ch = row[i];
                if (ch >= '0' && ch <= '9') { n = n * 10 + (ch - '0'); digits = true; if (n > 100000) return false; continue; }
                if (char.IsWhiteSpace(ch)) continue;
                if (!digits || n <= 0 || x + n > w) return false;
                byte p = (byte)PartOf(ch);
                for (int k = 0; k < n; k++) tmp[x + k] = p;
                x += n; n = 0; digits = false;
            }
            if (digits || x != w) return false;
            Array.Copy(tmp, 0, parts, offset, w);
            return true;
        }

        /// <summary>A mask object {"W","H","Rows"} from the sidecar, or null when it is not one.</summary>
        internal static Mask Decode(fsData d, string where)
        {
            if (d == null || !d.IsDictionary) return null;
            var o = d.AsDictionary;
            int w = Int(o, "W"), h = Int(o, "H");
            fsData rows;
            if (w <= 0 || h <= 0 || w > 4096 || h > 4096 || !o.TryGetValue("Rows", out rows) || rows == null || !rows.IsList) return null;
            var m = new Mask { W = w, H = h, Parts = new byte[w * h], File = where };
            List<fsData> list = rows.AsList;
            for (int y = 0; y < h && y < list.Count; y++)
            {
                fsData r = list[y];
                string s = r != null && r.IsString ? r.AsString : null;
                if (!DecodeRow(s, m.Parts, y * w, w)) m.BadRows++;
            }
            if (list.Count != h) m.BadRows += Math.Abs(list.Count - h);
            foreach (byte p in m.Parts) if (p == PartCrotch) { m.AnyCrotch = true; break; }
            if (m.BadRows > 0) Debug.LogWarning("[ConversationMode] Touch: body mask " + where + ": " + m.BadRows + " row(s) did not fit the " + w + "x" + h + " grid (read as empty).");
            return m;
        }

        static int Int(Dictionary<string, fsData> o, string k)
        {
            fsData v;
            if (!o.TryGetValue(k, out v) || v == null) return 0;
            if (v.IsInt64) return (int)v.AsInt64;
            if (v.IsDouble) return (int)v.AsDouble;
            return 0;
        }

        static readonly Regex FrameRx = new Regex(@"-(\d+)$");

        /// <summary>The sidecar keys to try for a shown frame name (App Builder's lookup, 12-23): the slot (Upper / Lower)
        /// with its mood and frame ("Lower_Hap-3"), the same at frame 0 ("Lower_Hap"), then for _Hap/_Ang the plain slot
        /// (same frame, then frame 0). A frame number above 0 adds "-n"; frame 0 is the plain key.</summary>
        internal static string[] KeysFor(string frame, out bool cen)
        {
            frame = frame ?? "";
            if (frame.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) frame = frame.Substring(0, frame.Length - 4);
            cen = frame.IndexOf("_Cen", StringComparison.OrdinalIgnoreCase) >= 0;
            string slot = frame.IndexOf("_Low", StringComparison.OrdinalIgnoreCase) >= 0 ? "Lower" : "Upper";
            string mood = frame.IndexOf("_Hap", StringComparison.Ordinal) >= 0 ? "_Hap" : frame.IndexOf("_Ang", StringComparison.Ordinal) >= 0 ? "_Ang" : null;
            Match fm = FrameRx.Match(frame);
            int n = fm.Success ? int.Parse(fm.Groups[1].Value) : 0;
            var l = new List<string>();
            foreach (string b in mood != null ? new[] { slot + mood, slot } : new[] { slot })
            {
                if (n > 0) l.Add(b + "-" + n);
                l.Add(b);
            }
            return l.ToArray();
        }

        // ---------------- fallback: the 0.99.16 BodyMask_<image>.png files (App Builder 12-23: keep as a fallback) ----------------
        // Textures/BodyMasks/BodyMask_<image>.png loose in StreamingAssets (wins) or a mod asset; 1/4 size; red Breasts, blue Butt,
        // green Crotch, alpha under 128 = nothing. Lookup (bodymask.py lookup): own name, chain frame 0, base mood; _Cen: own only.
        public const string Prefix = "BodyMask_";
        static readonly Dictionary<string, Mask> pngCache = new Dictionary<string, Mask>(StringComparer.Ordinal);   // mask name -> mask (null = none); Shared
        static readonly Regex ChainRx = new Regex(@"^(.*)-(\d+)$");

        internal static List<string> PngTries(string image)
        {
            var l = new List<string>();
            if (string.IsNullOrEmpty(image)) return l;
            if (image.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) image = image.Substring(0, image.Length - 4);
            l.Add(image);
            Match m = ChainRx.Match(image);
            string chain = m.Success ? m.Groups[1].Value : image;
            int n = m.Success ? int.Parse(m.Groups[2].Value) : -1;
            if (n > 0) l.Add(chain + "-0");
            string b = null;
            if (chain.IndexOf("_cen", StringComparison.OrdinalIgnoreCase) < 0)
                foreach (string mood in new[] { "_Hap", "_Ang" })
                {
                    int i = chain.IndexOf(mood, StringComparison.Ordinal);
                    if (i > 0) { b = chain.Substring(0, i) + chain.Substring(i + mood.Length); break; }
                }
            if (b != null) { if (n >= 0) l.Add(b + "-" + n); l.Add(b + "-0"); }
            for (int i = l.Count - 1; i > 0; i--) if (l.IndexOf(l[i]) < i) l.RemoveAt(i);
            return l;
        }

        internal static Mask FromPng(string image)
        {
            foreach (string t in PngTries(image))
            {
                Mask m = LoadPng(Prefix + t);
                if (m != null) return m;
            }
            return null;
        }

        static Mask LoadPng(string name)
        {
            Mask m;
            if (pngCache.TryGetValue(name, out m)) return m;
            m = null;
            try
            {
                Texture2D tex = null;
                bool ours = false;
                string loose = Path.Combine(Path.Combine(Path.Combine(Application.streamingAssetsPath, "Textures"), "BodyMasks"), name + ".png");
                if (File.Exists(loose))
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    ours = true;
                    if (!tex.LoadImage(File.ReadAllBytes(loose))) { UnityEngine.Object.Destroy(tex); tex = null; ours = false; }
                }
                if (tex == null && ModManager.Instance != null)
                {
                    Texture2D t;
                    if (ModManager.Instance.TryGetAsset<Texture2D>(name, false, out t)) tex = t;
                }
                if (tex != null)
                {
                    int w = tex.width, h = tex.height;
                    Color32[] px = ReadPixels(tex);
                    if (ours) UnityEngine.Object.Destroy(tex);
                    if (px != null && px.Length == w * h)
                    {
                        m = new Mask { W = w, H = h, Parts = new byte[w * h], File = name + ".png" };
                        for (int y = 0; y < h; y++)       // texture row 0 = the bottom; Parts row 0 = the top
                            for (int x = 0; x < w; x++)
                            {
                                byte p = (byte)PngPart(px[(h - 1 - y) * w + x]);
                                m.Parts[y * w + x] = p;
                                if (p == PartCrotch) m.AnyCrotch = true;
                            }
                        Debug.Log("[ConversationMode] Touch: body mask " + name + ".png (" + w + "x" + h + ").");
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Touch: body mask " + name + " unreadable: " + e.Message); m = null; }
            pngCache[name] = m;
            return m;
        }

        // A bundled texture may not be readable: then it is drawn into a small RenderTexture and read back once.
        static Color32[] ReadPixels(Texture2D tex)
        {
            try { if (tex.isReadable) return tex.GetPixels32(); } catch { }
            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                copy.Apply(false);
                Color32[] px = copy.GetPixels32();
                UnityEngine.Object.Destroy(copy);
                return px;
            }
            finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
        }

        internal static int PngPart(Color32 c)
        {
            if (c.a < 128) return PartNone;
            if (c.r >= 128 && c.g < 128 && c.b < 128) return PartBreasts;
            if (c.b >= 128 && c.r < 128 && c.g < 128) return PartButt;
            if (c.g >= 128 && c.r < 128 && c.b < 128) return PartCrotch;
            return PartNone;
        }

        /// <summary>The part under a point of the image (u left..right, v top..bottom, 0..1).</summary>
        internal static int PartAt(Mask m, float u, float v)
        {
            if (m == null || m.W <= 0 || m.H <= 0 || m.Parts == null) return PartNone;
            int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(u) * m.W), 0, m.W - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(v) * m.H), 0, m.H - 1);
            return m.Parts[y * m.W + x];
        }

        // ---------------- v0.99.21 blob under the click (user 12-23 05:27 local: "you can now have the squeeze thing from the masks") ----------------
        internal sealed class Blob
        {
            public float Cu, Cv;          // centre of the painted area (UV, v from the top)
            public float A, B, Cos, Sin;  // ellipse semi-axes (UV) and the major axis direction
            public int Cells, W, H;
            public float[] Weight;        // W x H, row 0 = top: 1 inside the area, blurred out to 0 (smooth, so the grid never tears)
        }

        /// <summary>The connected painted area (same part, 4-neighbours) under a point, with its ellipse and a smooth weight
        /// field; null when the point is on no part.</summary>
        internal static Blob BlobAt(Mask m, float u, float v, int blurCells)
        {
            if (m == null || m.Parts == null || m.W <= 0 || m.H <= 0) return null;
            int w = m.W, h = m.H;
            int sx = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(u) * w), 0, w - 1), sy = Mathf.Clamp(Mathf.FloorToInt(Mathf.Clamp01(v) * h), 0, h - 1);
            byte part = m.Parts[sy * w + sx];
            if (part == PartNone) return null;
            var inside = new float[w * h];
            var stack = new Stack<int>();
            stack.Push(sy * w + sx); inside[sy * w + sx] = 1f;
            double su = 0, sv = 0, suu = 0, svv = 0, suv = 0; int n = 0;
            while (stack.Count > 0)
            {
                int i = stack.Pop(), x = i % w, y = i / w;
                double cu = (x + 0.5) / w, cv = (y + 0.5) / h;
                su += cu; sv += cv; suu += cu * cu; svv += cv * cv; suv += cu * cv; n++;
                if (x > 0 && inside[i - 1] == 0f && m.Parts[i - 1] == part) { inside[i - 1] = 1f; stack.Push(i - 1); }
                if (x < w - 1 && inside[i + 1] == 0f && m.Parts[i + 1] == part) { inside[i + 1] = 1f; stack.Push(i + 1); }
                if (y > 0 && inside[i - w] == 0f && m.Parts[i - w] == part) { inside[i - w] = 1f; stack.Push(i - w); }
                if (y < h - 1 && inside[i + w] == 0f && m.Parts[i + w] == part) { inside[i + w] = 1f; stack.Push(i + w); }
            }
            double mu = su / n, mv = sv / n;
            double xx = suu / n - mu * mu, yy = svv / n - mv * mv, xy = suv / n - mu * mv;
            double tr = xx + yy, det = xx * yy - xy * xy, root = Math.Sqrt(Math.Max(0.0, tr * tr / 4 - det));
            double l1 = tr / 2 + root, l2 = Math.Max(0.0, tr / 2 - root);
            double th = 0.5 * Math.Atan2(2 * xy, xx - yy);
            float pad = 0.5f / Mathf.Max(w, h);   // half a cell: a one-cell area still has a size
            var b = new Blob
            {
                Cu = (float)mu, Cv = (float)mv, Cells = n, W = w, H = h,
                A = (float)(2 * Math.Sqrt(l1)) + pad, B = (float)(2 * Math.Sqrt(l2)) + pad,
                Cos = (float)Math.Cos(th), Sin = (float)Math.Sin(th),
            };
            int r = Mathf.Clamp(blurCells, 0, 16);
            b.Weight = r > 0 ? BoxBlur(BoxBlur(inside, w, h, r), w, h, r) : inside;
            return b;
        }

        static float[] BoxBlur(float[] f, int w, int h, int r)
        {
            var tmp = new float[w * h];
            var o = new float[w * h];
            float k = 1f / (2 * r + 1);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float s = 0f;
                    for (int d = -r; d <= r; d++) s += f[y * w + Mathf.Clamp(x + d, 0, w - 1)];
                    tmp[y * w + x] = s * k;
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float s = 0f;
                    for (int d = -r; d <= r; d++) s += tmp[Mathf.Clamp(y + d, 0, h - 1) * w + x];
                    o[y * w + x] = s * k;
                }
            return o;
        }

        /// <summary>The art's alpha (0..1) at a point of the image; 1 when the texture can't be read (counts as on the art).</summary>
        internal static float AlphaAt(Texture tex, float u, float v)
        {
            Texture2D t = tex as Texture2D;
            if (t == null) return 1f;
            try { return t.isReadable ? t.GetPixelBilinear(Mathf.Clamp01(u), 1f - Mathf.Clamp01(v)).a : 1f; }
            catch { return 1f; }
        }

        // Self-test (Touch self-check): keys per frame, run-length rows, pixel order. No files needed.
        internal static string TestRun()
        {
            bool cen;
            if (string.Join("|", KeysFor("TFAC00I0.RCI_69002_Low_Hap-2", out cen)) != "Lower_Hap-2|Lower_Hap|Lower-2|Lower" || cen) return "keys Lower_Hap-2";
            if (string.Join("|", KeysFor("TFAC00I0.RCI_69002_Low_Ang-0", out cen)) != "Lower_Ang|Lower" || cen) return "keys Lower_Ang-0";
            if (string.Join("|", KeysFor("TFAC00I0.RCI_69002-0", out cen)) != "Upper" || cen) return "keys Upper";
            if (string.Join("|", KeysFor("TFAC00I0.RCI_69002_Low_Cen-1", out cen)) != "Lower-1|Lower" || !cen) return "keys Cen";
            if (string.Join("|", PngTries("TFAC00I0.RCI_69002_Low_Hap-2").ToArray()) != "TFAC00I0.RCI_69002_Low_Hap-2|TFAC00I0.RCI_69002_Low_Hap-0|TFAC00I0.RCI_69002_Low-2|TFAC00I0.RCI_69002_Low-0") return "png tries";
            if (string.Join("|", PngTries("TFAC00I0.RCI_69002_Low_Hap_Cen-1").ToArray()) != "TFAC00I0.RCI_69002_Low_Hap_Cen-1|TFAC00I0.RCI_69002_Low_Hap_Cen-0") return "png tries Cen";
            if (PngPart(new Color32(255, 0, 0, 255)) != PartBreasts || PngPart(new Color32(0, 0, 255, 255)) != PartButt || PngPart(new Color32(0, 255, 0, 255)) != PartCrotch || PngPart(new Color32(255, 0, 0, 100)) != PartNone) return "png colours";
            var p = new byte[4];
            if (!DecodeRow("1B2.1C", p, 0, 4) || p[0] != PartBreasts || p[1] != 0 || p[2] != 0 || p[3] != PartCrotch) return "row";
            if (DecodeRow("2B1.", p, 0, 4) || DecodeRow("B3.", p, 0, 4) || DecodeRow("5U", p, 0, 4) || DecodeRow("4", p, 0, 4)) return "bad row accepted";
            if (!DecodeRow("", p, 0, 4)) return "empty row";
            fsData d;
            if (fsJsonParser.Parse("{\"W\":2,\"H\":2,\"By\":\"hand\",\"Rows\":[\"1B1.\",\"1U1C\"]}", out d).Failed) return "json";
            Mask m = Decode(d, "selftest");
            if (m == null || m.BadRows != 0 || !m.AnyCrotch) return "decode";
            if (PartAt(m, 0.1f, 0.1f) != PartBreasts || PartAt(m, 0.9f, 0.1f) != PartNone || PartAt(m, 0.1f, 0.9f) != PartButt || PartAt(m, 0.9f, 0.9f) != PartCrotch) return "pixel order (v from the top)";
            if (fsJsonParser.Parse("{\"W\":2,\"H\":2,\"Rows\":[\"3B\"]}", out d).Failed) return "json 2";
            m = Decode(d, "selftest2");
            if (m == null || m.BadRows != 2 || PartAt(m, 0.1f, 0.1f) != PartNone) return "bad rows";
            // v0.99.21 blob: a 4x2 bar on the left of an 8x4 mask, clicked inside: its own cells only, wide not tall
            if (fsJsonParser.Parse("{\"W\":8,\"H\":4,\"Rows\":[\"\",\"4B1.3B\",\"4B4.\",\"\"]}", out d).Failed) return "json 3";
            m = Decode(d, "selftest3");
            Blob bl = BlobAt(m, 0.2f, 0.4f, 0);
            if (bl == null || bl.Cells != 8) return "blob cells " + (bl != null ? bl.Cells : -1);
            if (Mathf.Abs(bl.Cu - 0.25f) > 0.001f || Mathf.Abs(bl.Cv - 0.5f) > 0.001f) return "blob centre";
            if (!(bl.A > bl.B) || Mathf.Abs(bl.Cos) < 0.99f) return "blob shape";
            if (BlobAt(m, 0.55f, 0.4f, 0) != null) return "blob on nothing";
            if (BlobAt(m, 0.8f, 0.4f, 2).Cells != 3) return "blob joined across the gap";
            return "ok";
        }
    }
}
