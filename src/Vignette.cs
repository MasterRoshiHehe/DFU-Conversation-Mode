// Conversation Mode v0.56.2 (user): a vignette over the world during a conversation, BEHIND the portrait.
// History: 0.56.2-0.57.2 own screen quad (never seen), 0.58.4 main-camera command buffer (ran, never seen).
// v0.59.3 (user: "did you give up on the vignette?"): it now rides on the portrait composite itself
// (InWorldPortrait.SetComposite): a second quad on the composite's own mesh, layer and timing, one queue below it.
// The composite is visibly on screen, so whatever stopped the vignette before cannot stop this one.
// Only this file builds the texture and the alpha; InWorldPortrait places and draws it.
// Settings: Window > Vignette (on), Window > VignetteStrength, Window > VignetteSize.

using UnityEngine;

namespace ConversationMode
{
    public static class Vignette
    {
        public static bool On = false;   // v0.59.9 (user): vignette scrapped, box backgrounds instead; settings removed
        public static float Strength = 0.7f;   // darkness at the corners, 0..1
        public static float Size = 0.55f;      // clear middle, share of the half-diagonal
        const float FadeTime = 0.35f;

        static Texture2D tex;
        static float texSize = -1f;
        static float fade;
        static bool loggedDraw;

        public static float Alpha { get { return Mathf.Clamp01(Strength) * fade; } }

        // Called once per frame from the main update: fades in while a conversation is open.
        public static void Tick(bool talking)
        {
            float target = On && talking && Strength > 0.001f ? 1f : 0f;
            if (!talking) loggedDraw = false;
            fade = Mathf.MoveTowards(fade, target, Time.unscaledDeltaTime / FadeTime);
        }

        public static Texture2D Texture
        {
            get
            {
                if (tex == null || Mathf.Abs(texSize - Size) > 0.001f)
                {
                    const int n = 128;
                    if (tex == null)
                    {
                        tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
                        tex.wrapMode = TextureWrapMode.Clamp;
                        tex.filterMode = FilterMode.Bilinear;
                        tex.name = "ConversationMode Vignette";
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
                return tex;
            }
        }

        public static void LogDrawn(int layer, int queue)
        {
            if (loggedDraw || fade < 0.999f) return;
            loggedDraw = true;
            Debug.Log(string.Format("[ConversationMode] Vignette: drawn with the portrait composite (layer {0}, queue {1}), strength {2:0.00}, clear middle {3:0.00}.",
                layer, queue, Strength, Size));
        }

        // Old camera hooks, kept so the callers stay the same.
        public static void PreCull(Camera c) { }
        public static void PostRender(Camera c) { }
    }
}
