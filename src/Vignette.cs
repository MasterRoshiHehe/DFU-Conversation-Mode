// Conversation Mode v0.56.2 (user): a vignette over the world during a conversation, BEHIND the portrait.
// One screen quad on the main camera, drawn after the world (queue 3999) and before the portrait composite (4000),
// ZTest off (UI/Default), so the world, its sprites and the room darken toward the edges while the portrait stays clean.
// The menus are GUI and always draw on top. Not UI itself, so it stays when the UI is hidden (view mode).
// Only enabled from the main camera's pre-cull to its post-render, so the portrait camera never draws it.
// Settings: Window > Vignette (on), Window > VignetteStrength, Window > VignetteSize.

using UnityEngine;
using UnityEngine.Rendering;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class Vignette
    {
        public static bool On = true;
        public static float Strength = 0.7f;   // darkness at the corners, 0..1
        public static float Size = 0.55f;      // clear middle, share of the half-diagonal
        const float FadeTime = 0.35f;

        static GameObject go;
        static Mesh mesh;
        static MeshRenderer mr;
        static Material mat;
        static Texture2D tex;
        static float texSize = -1f;
        static float fade;
        static readonly Vector3[] verts = new Vector3[4];
        static readonly Color[] cols = new Color[4];
        static bool loggedDraw;   // one log line per conversation (v0.57.2)

        // Called once per frame from the main update: fades in while a conversation is open.
        public static void Tick(bool talking)
        {
            float target = On && talking && Strength > 0.001f ? 1f : 0f;
            if (!talking) loggedDraw = false;
            fade = Mathf.MoveTowards(fade, target, Time.unscaledDeltaTime / FadeTime);
        }

        static bool Ensure()
        {
            if (tex == null || Mathf.Abs(texSize - Size) > 0.001f)
            {
                const int n = 128;
                if (tex == null)
                {
                    tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.filterMode = FilterMode.Bilinear;
                }
                Color32[] px = new Color32[n * n];
                float inner = Mathf.Clamp01(Size);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.41421356f;   // 0 centre .. 1 corner
                        float t = inner >= 0.999f ? 0f : Mathf.Clamp01((d - inner) / (1f - inner));
                        t = t * t * (3f - 2f * t);
                        px[y * n + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(255f * t));
                    }
                tex.SetPixels32(px);
                tex.Apply(false);
                texSize = Size;
            }
            if (mat == null)
            {
                Shader sh = Shader.Find("UI/Default");
                if (sh == null) sh = Shader.Find("Sprites/Default");
                if (sh == null) { if (!loggedDraw) { loggedDraw = true; Debug.Log("[ConversationMode] Vignette: no UI/Default or Sprites/Default shader, not drawn."); } return false; }
                mat = new Material(sh);
                mat.renderQueue = 3999;
            }
            mat.mainTexture = tex;
            if (go == null)
            {
                go = new GameObject("ConversationMode Vignette");
                Object.DontDestroyOnLoad(go);
                go.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh();
                mesh.MarkDynamic();
                mr = go.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sharedMaterial = mat;
                mr.enabled = false;
                mesh.vertices = verts;
                mesh.uv = new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) };
                mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            }
            return true;
        }

        public static void PreCull(Camera c)
        {
            if (fade <= 0.001f || c == null || GameManager.Instance == null || c != GameManager.Instance.MainCamera) return;
            if (!Ensure()) return;
            // The view corners at twice the near distance, from the matrices this camera renders with (look zoom
            // and pose included), so the quad always covers exactly the screen.
            Matrix4x4 inv = (c.projectionMatrix * c.worldToCameraMatrix).inverse;
            Vector3 eye = c.transform.position;
            float dist = c.nearClipPlane * 2f;
            Vector3 fwd = c.transform.forward;
            Vector2[] ndc = { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(-1, -1), new Vector2(1, -1) };
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = inv.MultiplyPoint(new Vector3(ndc[i].x, ndc[i].y, 0f));
                Vector3 dir = (p - eye).normalized;
                float k = Vector3.Dot(dir, fwd);
                if (k < 1e-4f) return;
                verts[i] = eye + dir * (dist / k);
            }
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            float a = Mathf.Clamp01(Strength) * fade;
            for (int i = 0; i < 4; i++) cols[i] = new Color(1f, 1f, 1f, a);
            mesh.vertices = verts;
            mesh.colors = cols;
            mesh.RecalculateBounds();
            go.layer = InWorldPortrait.FirstRenderedLayer(c);
            mat.color = Color.white;
            mr.enabled = true;
            if (!loggedDraw && fade >= 0.999f)
            {
                loggedDraw = true;
                Debug.Log(string.Format("[ConversationMode] Vignette: drawn (strength {0:0.00}, clear middle {1:0.00}, layer {2}, queue {3}, shader {4}).",
                    Strength, Size, go.layer, mat.renderQueue, mat.shader != null ? mat.shader.name : "none"));
            }
        }

        public static void PostRender(Camera c)
        {
            if (mr != null) mr.enabled = false;
        }
    }
}
