// Conversation Mode: light the portrait like the NPC's spot in the world.
//
// The talk window is drawn with IMGUI, outside the 3D scene, so the portrait gets the scene's light by
// estimate (v0.8.5: replaced by a reading of the rendered sprite right before the cross-fade, see MeasureSprite): ambient light plus every enabled light that reaches the NPC's position (Unity's legacy
// point-light falloff), clamped and blended toward white by the strength setting. Only the portrait
// panels (LitPanel) are tinted; text and the rest of the window are untouched. Flickering torches
// are followed because the estimate is refreshed every frame (the light list every second).

using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;

namespace ConversationMode
{
    // A panel that draws its texture multiplied by the current portrait tint.
    public class LitPanel : Panel
    {
        public static Color Tint = Color.white;
        public static float Alpha = 1f;   // fades the portrait in once the zoom has finished
        public Texture2D Tex;
        public bool MouthTarget;   // v0.29.0: the main portrait layer gets the lip-sync mouth
        // Skew: maps a portrait point (u left..right, v top..bottom, 0..1) to the screen (GUI coordinates).
        public static System.Func<float, float, Vector2> SkewMap;
        const int SkewStrips = 48;

        public static bool ShowPortraits = true;   // off: no portrait at all (vanilla portraits), NPC sprite stays
        public static bool HideForThisTalk;        // e.g. street NPCs when "No portraits for street NPCs" is on
        public static bool Visible { get { return ShowPortraits && !HideForThisTalk; } }

        // v0.39.8 (user): portraits smaller than 256x256 (vanilla faces from mods not yet patched for Weeberfall)
        // are never drawn; the portrait check then talks to the sprite instead. Window > HideSmallPortraits.
        public static bool HideSmall = true;
        public const int MinSize = 256;
        // v0.41.3: NPC Flat Replacer portraits ("TFAC00I0.RCI_<id>", made for this NPC) are never too small; the size rule
        // only catches vanilla faces and face packs (Galasa Nadram's Upper art is 221x221 and was hidden).
        public static bool TooSmall(Texture t)
        {
            if (!HideSmall || t == null || (t.width >= MinSize && t.height >= MinSize)) return false;
            return t.name == null || !t.name.StartsWith("TFAC00I0.RCI_", System.StringComparison.OrdinalIgnoreCase);
        }

        public override void Draw()
        {
            if (!Enabled || !Visible)
                return;
            if (Alpha <= 0f || TooSmall(Tex))
                return;
            if (InWorldPortrait.Ready)
            {
                // In-world branch: the portrait is a quad in the scene, placed where this panel would draw.
                if (Tex != null && Alpha > 0.004f && Event.current != null && Event.current.type == EventType.Repaint)
                {
                    InWorldPortrait.Submit(this, Rectangle, Tex, Alpha);
                    if (MouthTarget) MouthOverlay.Draw(Rectangle, Tex, Alpha, Tint, true);
                }
                base.Draw();
                return;
            }
            if (Tex != null && SkewMap != null && DrawSkewed())
            {
                base.Draw();
                return;
            }
            if (Tex != null)
            {
                DaggerfallUI.DrawTexture(Rectangle, Tex, ScaleMode.StretchToFill, true, new Color(Tint.r, Tint.g, Tint.b, Alpha));
                if (MouthTarget && Event.current != null && Event.current.type == EventType.Repaint) MouthOverlay.Draw(Rectangle, Tex, Alpha, Tint, false);
            }
            base.Draw();   // children (DynamicPortraits overlay layers, also LitPanels)
        }

        // Drawn as horizontal strips, each placed where that band of the spot square projects, so the
        // portrait takes the same foreshortening and taper as the billboard seen from above or below.
        bool DrawSkewed()
        {
            Vector2 top = SkewMap(0.5f, 0f);
            if (float.IsNaN(top.x))
                return false;
            float slide = ConversationLayout.SlideFraction * Mathf.Max(0f, Screen.height - top.y);
            Color old = GUI.color;
            GUI.color = new Color(Tint.r, Tint.g, Tint.b, Alpha);
            for (int i = 0; i < SkewStrips; i++)
            {
                float v0 = i / (float)SkewStrips, v1 = (i + 1) / (float)SkewStrips;
                Vector2 a = SkewMap(0f, v0), b = SkewMap(1f, v0), c = SkewMap(0f, v1), d = SkewMap(1f, v1);
                if (float.IsNaN(a.x) || float.IsNaN(b.x) || float.IsNaN(c.x) || float.IsNaN(d.x))
                    continue;
                float x0 = (a.x + c.x) * 0.5f, x1 = (b.x + d.x) * 0.5f;
                float y0 = (a.y + b.y) * 0.5f, y1 = (c.y + d.y) * 0.5f;
                Rect r = new Rect(Mathf.Min(x0, x1), y0 + slide, Mathf.Abs(x1 - x0), (y1 - y0) + 0.5f);
                if (x1 < x0)
                    GUI.DrawTextureWithTexCoords(r, Tex, new Rect(1f, 1f - v1, -1f, v1 - v0), true);
                else
                    GUI.DrawTextureWithTexCoords(r, Tex, new Rect(0f, 1f - v1, 1f, v1 - v0), true);
            }
            GUI.color = old;
            return true;
        }
    }

    public static class PortraitLighting
    {
        static Light[] lights = new Light[0];
        static float nextLightScan;
        static Color current = Color.white;

        public static void Reset()
        {
            current = Color.white;
            LitPanel.Tint = Color.white;
            nextLightScan = 0f;
            hasMeasured = false;
        }

        // ---------------- Measured from the rendered sprite ----------------
        static bool hasMeasured;
        static Color measured = Color.white;
        static float lastEstimate = 1f, estimateAtMeasure = 1f;

        public static void SetMeasured(Color m)
        {
            measured = m;
            hasMeasured = true;
            estimateAtMeasure = Mathf.Max(0.02f, lastEstimate);
            snapNext = true;
        }
        static bool snapNext;

        // Call at the end of a frame in which the NPC's sprite was rendered normally.
        // Samples the sprite quad on screen and its texture at the same UVs; light = screen / texture.
        public static bool MeasureSprite(GameObject npc, Camera cam, out Color light)
        {
            light = Color.white;
            MeshFilter mf = null;
            MeshRenderer mr = null;
            foreach (MeshRenderer r in npc.GetComponentsInChildren<MeshRenderer>())
            {
                if (r == null || !r.enabled) continue;
                MeshFilter f = r.GetComponent<MeshFilter>();
                if (f != null && f.sharedMesh != null && f.sharedMesh.vertexCount >= 4) { mr = r; mf = f; break; }
            }
            if (mr == null || mr.sharedMaterial == null)
                return false;
            Texture tex = mr.sharedMaterial.mainTexture;
            if (tex == null)
                return false;

            Mesh mesh = mf.sharedMesh;
            Vector3[] verts = mesh.vertices;
            Vector2[] uvs = mesh.uv;
            if (verts.Length < 4 || uvs.Length != verts.Length)
                return false;
            // Corners of the quad by local position: bottom-left, bottom-right, top-left, top-right.
            int bl = -1, br = -1, tl = -1, tr = -1;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                minX = Mathf.Min(minX, verts[i].x); maxX = Mathf.Max(maxX, verts[i].x);
                minY = Mathf.Min(minY, verts[i].y); maxY = Mathf.Max(maxY, verts[i].y);
            }
            float midX = (minX + maxX) * 0.5f, midY = (minY + maxY) * 0.5f;
            for (int i = 0; i < 4; i++)
            {
                bool right = verts[i].x > midX, top = verts[i].y > midY;
                if (!right && !top) bl = i; else if (right && !top) br = i; else if (!right) tl = i; else tr = i;
            }
            if (bl < 0 || br < 0 || tl < 0 || tr < 0)
                return false;

            // Read the world without any UI on top: retro mode already renders into the camera's own texture;
            // otherwise render this frame once more into a temporary texture (same view, lights, shadows,
            // post effects; no talk window, subtitles or HUD over the sprite).
            RenderTexture own = null;
            RenderTexture source = cam.targetTexture;
            if (source == null)
            {
                own = RenderTexture.GetTemporary(Mathf.Max(16, Screen.width), Mathf.Max(16, Screen.height), 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = own;
                source = own;
            }
            try
            {
                if (own != null)
                    cam.Render();
                return MeasureFrom(source, mr, mf, verts, uvs, bl, br, tl, tr, tex, cam, out light);
            }
            finally
            {
                if (own != null)
                {
                    cam.targetTexture = null;
                    RenderTexture.ReleaseTemporary(own);
                }
            }
        }

        static bool MeasureFrom(RenderTexture source, MeshRenderer mr, MeshFilter mf, Vector3[] verts, Vector2[] uvs,
            int bl, int br, int tl, int tr, Texture tex, Camera cam, out Color light)
        {
            light = Color.white;
            Transform t = mf.transform;
            Vector3[] scr = new Vector3[4];
            int[] idx = { bl, br, tl, tr };
            for (int i = 0; i < 4; i++)
            {
                scr[i] = cam.WorldToScreenPoint(t.TransformPoint(verts[idx[i]]));
                if (scr[i].z <= 0.01f)
                    return false;
            }
            float sx0 = Mathf.Min(Mathf.Min(scr[0].x, scr[1].x), Mathf.Min(scr[2].x, scr[3].x));
            float sx1 = Mathf.Max(Mathf.Max(scr[0].x, scr[1].x), Mathf.Max(scr[2].x, scr[3].x));
            float sy0 = Mathf.Min(Mathf.Min(scr[0].y, scr[1].y), Mathf.Min(scr[2].y, scr[3].y));
            float sy1 = Mathf.Max(Mathf.Max(scr[0].y, scr[1].y), Mathf.Max(scr[2].y, scr[3].y));
            int srcW = source.width, srcH = source.height;
            int rx0 = Mathf.Clamp(Mathf.FloorToInt(sx0), 0, srcW - 1);
            int ry0 = Mathf.Clamp(Mathf.FloorToInt(sy0), 0, srcH - 1);
            int rx1 = Mathf.Clamp(Mathf.CeilToInt(sx1), 0, srcW);
            int ry1 = Mathf.Clamp(Mathf.CeilToInt(sy1), 0, srcH);
            int rw = rx1 - rx0, rh = ry1 - ry0;
            if (rw < 8 || rh < 8)
                return false;

            Texture2D shot = null, albedo = null;
            RenderTexture rt = null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                shot = new Texture2D(rw, rh, TextureFormat.RGB24, false);
                RenderTexture.active = source;
                shot.ReadPixels(new Rect(rx0, ry0, rw, rh), 0, 0, false);
                shot.Apply(false);

                int aw = Mathf.Clamp(tex.width, 1, 512), ah = Mathf.Clamp(tex.height, 1, 512);
                rt = RenderTexture.GetTemporary(aw, ah, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                albedo = new Texture2D(aw, ah, TextureFormat.RGBA32, false);
                albedo.ReadPixels(new Rect(0, 0, aw, ah), 0, 0, false);
                albedo.Apply(false);
                RenderTexture.active = prev;

                Vector2 uvBL = uvs[bl], uvBR = uvs[br], uvTL = uvs[tl], uvTR = uvs[tr];
                Vector2 texScale = mr.sharedMaterial.mainTextureScale, texOffset = mr.sharedMaterial.mainTextureOffset;
                // Per-texel light = rendered / texture colour; the median per channel ignores outliers (specular
                // glints, bloom, fog edges, pixels of things in front of the NPC).
                var lr = new List<float>(); var lg = new List<float>(); var lb = new List<float>();
                int n = 0;
                const int GX = 32, GY = 64;
                for (int gy = 0; gy < GY; gy++)
                {
                    // Skip the lowest strip (feet/floor contact, shadows of the base) and the top edge.
                    float v = (gy + 0.5f) / GY;
                    if (v < 0.05f || v > 0.97f) continue;
                    for (int gx = 0; gx < GX; gx++)
                    {
                        float u = (gx + 0.5f) / GX;
                        Vector3 sp = Vector3.Lerp(Vector3.Lerp(scr[0], scr[1], u), Vector3.Lerp(scr[2], scr[3], u), v);
                        Vector2 uv = Vector2.Lerp(Vector2.Lerp(uvBL, uvBR, u), Vector2.Lerp(uvTL, uvTR, u), v);
                        uv = Vector2.Scale(uv, texScale) + texOffset;
                        Color a = albedo.GetPixelBilinear(uv.x, uv.y);
                        if (a.a < 0.9f) continue;
                        float lum = a.r + a.g + a.b;
                        if (lum < 0.15f) continue;   // near-black texels say nothing about light
                        int px = Mathf.FloorToInt(sp.x) - rx0, py = Mathf.FloorToInt(sp.y) - ry0;
                        if (px < 0 || py < 0 || px >= rw || py >= rh) continue;
                        Color c = shot.GetPixel(px, py);
                        if (a.r > 0.08f) lr.Add(c.r / a.r);
                        if (a.g > 0.08f) lg.Add(c.g / a.g);
                        if (a.b > 0.08f) lb.Add(c.b / a.b);
                        n++;
                    }
                }
                if (n < 40 || lr.Count < 20 || lg.Count < 20 || lb.Count < 20)
                    return false;
                light = new Color(
                    Mathf.Clamp(Median(lr), 0.05f, 1f),
                    Mathf.Clamp(Median(lg), 0.05f, 1f),
                    Mathf.Clamp(Median(lb), 0.05f, 1f), 1f);
                return true;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (shot != null) Object.Destroy(shot);
                if (albedo != null) Object.Destroy(albedo);
            }
        }

        static float Median(List<float> v)
        {
            v.Sort();
            return v[v.Count / 2];
        }

        // Call every frame while talking. strength 0 = untouched portrait, 1 = full scene lighting.
        public static void Update(Vector3 npcPosition, float strength, bool snap)
        {
            if (Time.unscaledTime >= nextLightScan)
            {
                lights = Object.FindObjectsOfType<Light>();
                nextLightScan = Time.unscaledTime + 1f;
            }

            Color sum = RenderSettings.ambientLight * Mathf.Max(0f, RenderSettings.ambientIntensity);
            foreach (Light l in lights)
            {
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy || l.intensity <= 0f)
                    continue;
                switch (l.type)
                {
                    case LightType.Directional:
                        sum += l.color * l.intensity * 0.6f;   // billboards face the camera, not the sun
                        break;
                    case LightType.Point:
                    case LightType.Spot:
                        Vector3 to = npcPosition - l.transform.position;
                        float d = to.magnitude;
                        if (d >= l.range || l.range <= 0f)
                            continue;
                        if (l.type == LightType.Spot && d > 0.01f &&
                            Vector3.Angle(l.transform.forward, to) > l.spotAngle * 0.5f)
                            continue;
                        float t = d / l.range;
                        float atten = 1f / (1f + 25f * t * t);
                        float fade = 1f - t * t;
                        sum += l.color * l.intensity * atten * fade * fade;
                        break;
                }
            }

            lastEstimate = (sum.r + sum.g + sum.b) / 3f;
            Color target;
            if (hasMeasured)
            {
                // Measured light, following flicker of the estimate (torches) around the moment it was read.
                float f = Mathf.Clamp(lastEstimate / estimateAtMeasure, 0.8f, 1.2f);
                target = new Color(Mathf.Clamp01(measured.r * f), Mathf.Clamp01(measured.g * f), Mathf.Clamp01(measured.b * f), 1f);
            }
            else
                target = new Color(Mathf.Clamp(sum.r, 0.12f, 1f), Mathf.Clamp(sum.g, 0.12f, 1f), Mathf.Clamp(sum.b, 0.12f, 1f), 1f);
            target = Color.Lerp(Color.white, target, Mathf.Clamp01(strength));
            current = snap || snapNext ? target : Color.Lerp(current, target, Mathf.Clamp01(Time.unscaledDeltaTime * 6f));
            snapNext = false;
            current.a = 1f;
            LitPanel.Tint = current;
        }
    }
}
