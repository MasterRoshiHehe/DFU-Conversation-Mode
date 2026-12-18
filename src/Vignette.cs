// Conversation Mode v0.56.2 (user): a vignette over the world during a conversation, BEHIND the portrait.
// v0.58.4 (user: "I still don't see the vignette"): the old screen quad was a scene object on a world layer and never
// showed. Now it is a command buffer on the main camera at BeforeForwardAlpha: drawn right after the world's solid
// pass and before every transparent object, so the portrait composite (queue 4000) and the GUI menus still draw on top.
// The mesh is a ring fan in screen space (no layers, no culling, no depth test), alpha from the vertex colours.
// Settings: Window > Vignette (on), Window > VignetteStrength, Window > VignetteSize.

using UnityEngine;
using UnityEngine.Rendering;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class Vignette
    {
        public static bool On = false;   // v0.58.9: off by default (never showed on the user's setup)
        public static float Strength = 0.7f;   // darkness at the corners, 0..1
        public static float Size = 0.55f;      // clear middle, share of the half-diagonal
        const float FadeTime = 0.35f;
        const int Segs = 48, Rings = 10;

        static Mesh mesh;
        static Material mat;
        static CommandBuffer cb;
        static Camera attached;
        static float builtSize = -1f, builtAlpha = -1f;
        static Color[] cols;
        static float[] ringT;
        static float fade;
        static bool loggedDraw;   // one log line per conversation

        // Called once per frame from the main update: fades in while a conversation is open.
        public static void Tick(bool talking)
        {
            float target = On && talking && Strength > 0.001f ? 1f : 0f;
            if (!talking) loggedDraw = false;
            fade = Mathf.MoveTowards(fade, target, Time.unscaledDeltaTime / FadeTime);
            if (fade <= 0.001f && attached != null) Detach();
        }

        static void Detach()
        {
            if (attached != null && cb != null)
                attached.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, cb);
            attached = null;
        }

        static bool Ensure()
        {
            if (mat == null)
            {
                Shader sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null)
                {
                    if (!loggedDraw) { loggedDraw = true; Debug.Log("[ConversationMode] Vignette: shader Hidden/Internal-Colored not found, not drawn."); }
                    return false;
                }
                mat = new Material(sh);
                mat.hideFlags = HideFlags.HideAndDontSave;
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_Cull", (int)CullMode.Off);
                mat.SetInt("_ZWrite", 0);
                mat.SetInt("_ZTest", (int)CompareFunction.Always);
                mat.SetColor("_Color", Color.white);
            }
            if (mesh == null || Mathf.Abs(builtSize - Size) > 0.001f)
            {
                // Rings from the clear middle (alpha 0) out to the corners (full), then one ring well past the corners.
                float inner = Mathf.Clamp(Size, 0f, 0.98f);
                int ringCount = Rings + 2;
                var v = new Vector3[ringCount * Segs];
                ringT = new float[ringCount];
                for (int r = 0; r < ringCount; r++)
                {
                    float rho = r <= Rings ? Mathf.Lerp(inner, 1f, r / (float)Rings) : 1.15f;
                    float t = r <= Rings ? r / (float)Rings : 1f;
                    ringT[r] = t * t * (3f - 2f * t);
                    float rad = rho * 1.41421356f;   // 1 = screen corner
                    for (int s = 0; s < Segs; s++)
                    {
                        float a = s * Mathf.PI * 2f / Segs;
                        v[r * Segs + s] = new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, 0.5f);
                    }
                }
                var tris = new int[(ringCount - 1) * Segs * 6];
                int k = 0;
                for (int r = 0; r < ringCount - 1; r++)
                    for (int s = 0; s < Segs; s++)
                    {
                        int a0 = r * Segs + s, a1 = r * Segs + (s + 1) % Segs, b0 = a0 + Segs, b1 = a1 + Segs;
                        tris[k++] = a0; tris[k++] = b0; tris[k++] = a1;
                        tris[k++] = a1; tris[k++] = b0; tris[k++] = b1;
                    }
                if (mesh == null) { mesh = new Mesh(); mesh.hideFlags = HideFlags.HideAndDontSave; mesh.MarkDynamic(); }
                mesh.Clear();
                mesh.vertices = v;
                mesh.triangles = tris;
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10f);
                cols = new Color[v.Length];
                builtSize = Size;
                builtAlpha = -1f;
            }
            if (cb == null) cb = new CommandBuffer { name = "ConversationMode Vignette" };
            return true;
        }

        // Main camera pre-cull, after the level pose is pushed: rebuild the tiny command list with this frame's matrices.
        public static void PreCull(Camera c)
        {
            if (c == null || GameManager.Instance == null || c != GameManager.Instance.MainCamera) return;
            if (fade <= 0.001f) { if (attached != null) Detach(); return; }
            if (!Ensure()) return;
            float alpha = Mathf.Clamp01(Strength) * fade;
            if (Mathf.Abs(alpha - builtAlpha) > 0.002f)
            {
                for (int r = 0; r < ringT.Length; r++)
                    for (int s = 0; s < Segs; s++)
                        cols[r * Segs + s] = new Color(0f, 0f, 0f, alpha * ringT[r]);
                mesh.colors = cols;
                builtAlpha = alpha;
            }
            if (attached != c)
            {
                Detach();
                c.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, cb);
                attached = c;
            }
            cb.Clear();
            cb.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            cb.DrawMesh(mesh, Matrix4x4.identity, mat, 0, 0);
            cb.SetViewProjectionMatrices(c.worldToCameraMatrix, c.projectionMatrix);
            if (!loggedDraw && fade >= 0.999f)
            {
                loggedDraw = true;
                Debug.Log(string.Format("[ConversationMode] Vignette: command buffer on camera '{0}' ({1}), strength {2:0.00}, clear middle {3:0.00}.",
                    c.name, c.actualRenderingPath, Strength, Size));
            }
        }

        public static void PostRender(Camera c) { }
    }
}
