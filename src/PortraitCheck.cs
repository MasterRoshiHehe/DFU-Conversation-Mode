// Conversation Mode - portrait sanity check at the start of each talk (v0.19.2)
//
// Tester reports 2026-12-16: an NPC vanished (sprite hidden, no portrait drawn), a replaced NPC showed a
// different (vanilla) face zoomed to the replacement's portrait spot, and an NPC without a Lower portrait got
// the Upper picture framed with the Lower spot (a huge close-up). Rules:
//   - no portrait texture, or an (almost) fully transparent one  -> talk without a portrait (sprite stays)
//   - the NPC has an NPCFR portrait spot but the texture is not a replacement (vanilla face) -> same
//   - DP is in Lower mode but the texture is not a _Low one -> Upper framing, DP set back to Upper
// Everything is logged ("Portrait check: ...").

using System;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool PortraitCheckEnabled = true;

        internal static Texture WindowPortraitTex(DaggerfallTalkWindow w) { return WindowPortrait(w); }

        // v0.69.5 (tester Atlas, 12/12 Lower clicks fell back to Upper): Dynamic Portraits renames loose-PNG frames to
        // "DynamicPortrait_Cached", so tex.name never holds "_Low". The real frame name comes from DP's FrameName(Texture)
        // (bundle frames keep their names; fallback tex.name). Every portrait name check goes through here.
        public static string PortraitName(Texture tex)
        {
            if (tex == null) return null;
            string n = null;
            try { n = MouthOverlay.FrameName(tex); } catch { }
            return string.IsNullOrEmpty(n) ? tex.name : n;
        }

        // v0.44.1: true when the talk window shows a _Low portrait texture (the NPC really has a Lower portrait).
        public static bool LowerTextureShown()
        {
            if (Instance == null || Instance.activeWindow == null) return false;
            string n = PortraitName(WindowPortrait(Instance.activeWindow));
            return !string.IsNullOrEmpty(n) && n.IndexOf("_Low", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Texture WindowPortrait(DaggerfallTalkWindow w)
        {
            try
            {
                FieldInfo f = Reflect.Find(w.GetType(), "panelPortrait");
                Panel p = f != null ? f.GetValue(w) as Panel : null;
                return p != null ? p.BackgroundTexture : null;
            }
            catch { return null; }
        }

        // v0.22.8 (user: lag when a conversation opens): ReadPixels made the CPU wait for the GPU to finish every
        // queued frame (~90 ms on open, and again every frame while the check waited). Now an async GPU readback,
        // one per texture, cached. Returns -1 while the answer is not back yet.
        const int N = 32;
        static readonly System.Collections.Generic.Dictionary<int, float> opaqueCache = new System.Collections.Generic.Dictionary<int, float>();
        static readonly System.Collections.Generic.Dictionary<int, KeyValuePairRt> opaquePending = new System.Collections.Generic.Dictionary<int, KeyValuePairRt>();
        struct KeyValuePairRt { public RenderTexture rt; public UnityEngine.Rendering.AsyncGPUReadbackRequest req; }

        // v0.60.9 (audit): pending readbacks of textures that were never asked about again kept their temporary
        // RenderTexture forever. Finished ones are released at every conversation start.
        internal static void SweepOpaqueReadbacks()
        {
            if (opaquePending.Count == 0) return;
            var done = new System.Collections.Generic.List<int>();
            foreach (var kv in opaquePending) if (kv.Value.req.done) done.Add(kv.Key);
            foreach (int id in done) { KeyValuePairRt p = opaquePending[id]; opaquePending.Remove(id); if (p.rt != null) RenderTexture.ReleaseTemporary(p.rt); }
        }

        static float OpaqueShare(Texture tex)
        {
            int id = tex.GetInstanceID();
            float v;
            if (opaqueCache.TryGetValue(id, out v))
                return v;
            KeyValuePairRt p;
            if (opaquePending.TryGetValue(id, out p))
            {
                if (!p.req.done)
                    return -1f;
                opaquePending.Remove(id);
                if (p.rt != null) RenderTexture.ReleaseTemporary(p.rt);
                v = 1f;
                if (!p.req.hasError)
                {
                    int n = 0;
                    foreach (Color32 c in p.req.GetData<Color32>()) if (c.a > 64) n++;
                    v = n / (float)(N * N);
                }
                if (opaqueCache.Count > 256) opaqueCache.Clear();
                opaqueCache[id] = v;
                return v;
            }
            if (!SystemInfo.supportsAsyncGPUReadback)
                return 1f;
            try
            {
                RenderTexture rt = RenderTexture.GetTemporary(N, N, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt);
                opaquePending[id] = new KeyValuePairRt { rt = rt, req = UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32) };
                return -1f;
            }
            catch { return 1f; }
        }

        // v0.19.10: nothing is decided from the first frame's texture any more. DP (and the window) can still be
        // swapping textures when the talk opens (v0.19.2 dropped Lower that way, and a not-yet-loaded portrait
        // could have hidden it). The check runs every frame until the portrait is fine, and only acts if it is
        // still wrong after CheckWait seconds.
        float checkUntil = -1f;
        bool PortraitCheckPending { get { return checkUntil >= 0f; } }
        const float CheckWait = 0.75f;

        // 0 ok, 1 no visible portrait, 2 vanilla face on a replaced NPC, 3 Lower asked but no _Low texture
        int PortraitProblem(Texture tex, out string name, out float opaque, out bool hasSpot, out bool lower)
        {
            name = tex != null ? PortraitName(tex) ?? "" : "";
            hasSpot = false;
            try
            {
                TalkManager tm = TalkManager.Instance;
                if (tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                    hasSpot = FindFocusRecord(tm.StaticNPC) != null;
            }
            catch { }
            opaque = tex != null ? OpaqueShare(tex) : 0f;
            lower = DpLowerMode();
            if (LitPanel.TooSmall(tex)) return 5;
            if (tex != null && opaque < 0f) return 4;   // still measuring
            if (tex == null || opaque < 0.01f) return 1;
            if (hasSpot && name.IndexOf('_') < 0) return 2;
            if (lower && name.IndexOf("_Low", StringComparison.OrdinalIgnoreCase) < 0) return 3;
            return 0;
        }

        // "TFAC00I0.RCI_6916926_Ang-0" -> does "TFAC00I0.RCI_6916926_Low-0" (or a mood variant of it) exist as a loose
        // file or a mod asset? Same lookup as DP's TryLoadSingleFrame. Cached per record.
        static readonly System.Collections.Generic.Dictionary<string, bool> lowArt = new System.Collections.Generic.Dictionary<string, bool>();
        static int lowArtGen;
        static bool HasLowArt(string texName)
        {
            if (string.IsNullOrEmpty(texName)) return true;
            int us = texName.IndexOf(".RCI_", StringComparison.OrdinalIgnoreCase);
            if (us < 0) return true;   // not an NPCFR portrait name: keep the old wait
            int start = us + 5, end = start;
            while (end < texName.Length && char.IsDigit(texName[end])) end++;
            if (end == start) return true;
            string baseName = texName.Substring(0, end);   // TFAC00I0.RCI_6916926
            int g = CensorBridge.Generation;   // v0.78.0: Weeberfall's look switched: Lower art differs per look
            if (g != lowArtGen) { lowArtGen = g; lowArt.Clear(); }
            bool has;
            // v0.99.11: in Weeberfall's Mixed look the same portrait can be censored for one NPC and not for another
            string key = !CensorBridge.On && CensorBridge.TalkPortrait >= 0 && baseName.EndsWith("_" + CensorBridge.TalkPortrait) ? baseName + "|Cen" : baseName;
            if (lowArt.TryGetValue(key, out has)) return has;
            has = false;
            foreach (string suffix in new[] { "_Low", "_Low_Neu", "_Low_Hap", "_Low_Ang" })
            {
                string n = CensorBridge.Physical(baseName + suffix + "-0");   // censored: only "_Low_Cen" counts
                if (n == null) continue;
                try
                {
                    if (System.IO.File.Exists(System.IO.Path.Combine(Application.streamingAssetsPath, "Textures", "CifRci", n + ".png"))) { has = true; break; }
                    Texture2D t;
                    if (DaggerfallWorkshop.Game.Utility.ModSupport.ModManager.Instance != null
                        && DaggerfallWorkshop.Game.Utility.ModSupport.ModManager.Instance.TryGetAsset<Texture2D>(n, false, out t) && t != null) { has = true; break; }
                }
                catch { has = true; break; }   // can't tell: keep the old wait
            }
            lowArt[key] = has;
            return has;
        }

        static readonly string[] ProblemText = { "ok", "no visible portrait", "vanilla face on a replaced NPC", "Lower asked but no _Low texture", "still measuring", "smaller than 256x256" };

        void CheckPortrait(DaggerfallTalkWindow w)
        {
            forceUpperSpot = false;
            checkUntil = -1f;
            if (!PortraitCheckEnabled || LitPanel.HideForThisTalk)
                return;
            string name; float opaque; bool hasSpot, lower;
            int p = PortraitProblem(WindowPortrait(w), out name, out opaque, out hasSpot, out lower);
            if (p == 3 && !HasLowArt(name))
            {
                // v0.49.2 (user: "a lower portrait that seems transparent"): this NPC has no _Low art at all, so DP would
                // show the Upper picture inside the Lower framing (its see-through bottom over the zoomed sprite).
                // Frame the Upper spot from the start instead of waiting.
                forceUpperSpot = true;
                SocialDp.SetLower(false);
                Debug.Log("[ConversationMode] Portrait check: '" + name + "' has no _Low art; Lower click shows the Upper portrait.");
                return;
            }
            if (p != 0)
                checkUntil = Time.realtimeSinceStartup + CheckWait;
            Debug.Log(string.Format("[ConversationMode] Portrait check: '{0}', {1:0%} opaque, NPCFR spot {2}, DP lower {3} -> {4}{5}.",
                name, opaque, hasSpot, lower, ProblemText[p], p != 0 ? ", waiting for the portrait to load" : ""));
        }

        void TickLowerCheck()
        {
            if (checkUntil < 0f || activeWindow == null) return;
            string name; float opaque; bool hasSpot, lower;
            int p = PortraitProblem(WindowPortrait(activeWindow), out name, out opaque, out hasSpot, out lower);
            if (p == 0)
            {
                checkUntil = -1f;
                Debug.Log("[ConversationMode] Portrait check: now fine ('" + name + "', DP lower " + lower + ").");
                return;
            }
            if (Time.realtimeSinceStartup < checkUntil) return;
            if (p == 4) { checkUntil = Time.realtimeSinceStartup + 0.1f; return; }   // the readback is still on its way
            checkUntil = -1f;
            Camera cam = zoomCamera != null ? zoomCamera : (GameManager.Instance != null ? GameManager.Instance.MainCamera : null);
            if (p == 3)
            {
                forceUpperSpot = true;
                SocialDp.SetLower(false);
                if (cam != null && LitPanel.Visible && SetupFocus(cam))
                {
                    fovFrom = cam.fieldOfView;
                    fovT = 0f;
                    focusBlendFrom = focusBlend;
                    focusBlendTo = 1f;
                }
            }
            else
            {
                // Talk to the sprite: no portrait, plain zoom on the NPC.
                LitPanel.HideForThisTalk = true;
                RestoreNpc();
                if (cam != null && haveOriginalFov)
                {
                    fovFrom = cam.fieldOfView;
                    fovTo = originalFov * noPortraitZoom;
                    fovT = 0f;
                    focusBlendFrom = focusBlend;
                    focusBlendTo = 0f;
                }
            }
            Debug.Log("[ConversationMode] Portrait check: still " + ProblemText[p] + " after " + CheckWait + " s ('" + name + "') -> "
                + (p == 3 ? "Upper framing." : "talking to the sprite."));
        }
    }
}
