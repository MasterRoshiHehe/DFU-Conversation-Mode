// Conversation Mode: the portrait as a quad in the 3D world (in-world branch, v0.11.x).
//
// Every portrait layer (base + DynamicPortraits overlays) is a quad placed in the scene where the NPC stands,
// lit by the game's own lights with the same light model as DFU billboards (Lambert, normal = up + facing),
// so the portrait takes the light of the NPC's spot instead of an estimated tint.
//
// Placement: LitPanel still lays the portrait out in screen space (anchors, fill, history shift, slide). The
// corners of that screen rectangle are cast onto a plane through the NPC facing the camera, so the quad covers
// exactly the pixels the overlay would. Skew uses the spot square in the world.
//
// v0.11.4: the quads live on an unused layer and are drawn by a private camera that copies the main camera's
// pose and projection (Level pose included) into a render texture, right before the main camera renders. That
// texture is shown on a quad just in front of the main camera's near plane (overlay queue; v0.11.5, a command
// buffer blit showed nothing), so it is blended in before its image effects
// (Visual Overhaul tonemapping, retro postprocess), so walls/floors can't cut the portrait and nothing else in
// the scene is drawn differently. (v0.11.1 cleared the depth buffer instead, which let light halos and other
// transparent effects show through walls.) Shadows are not received.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public static class InWorldPortrait
    {
        public static bool Enabled = true;   // setting Window > PortraitInWorld
        public static bool Shadows = true;   // setting Window > PortraitShadows
        public static float BrightnessCap = 1f;   // setting Window > PortraitBrightnessCap (v0.21.5; 3 = off)

        static Material baseMaterial;
        static Vector3 npcCentre;

        // Skew: world position of a portrait point (u left..right, v top..bottom). Null = screen rectangle.
        public static Func<float, float, Vector3> SkewWorld;
        public static float SkewSlideDrop;   // minimum world units the skewed quad drops at SlideFraction 1

        class Slot
        {
            public GameObject go;
            public MeshRenderer mr;
            public Mesh mesh;
            public Material mat, maskMat;
            public Rect rect;
            public Texture tex;
            public int order;
            public float alpha = 1f;
            public int frame = -10;
            public bool skew;
            public Vector3[] frozenVerts;   // v0.16.7: last world corners, reused while FreezeWorld is on
            public Vector3 frozenNormal;
            public bool pinned;             // v0.19.6: a copy left in the world (Eyes up here: the Lower picture)
            public float rot;               // v0.29.0: degrees clockwise around the rect centre (lip-sync mouth)
            public bool mouth;
        }

        // v0.19.6: Eyes up here keeps the Lower picture where it is in the world (pinned copies of the live
        // quads) while the live quads already show the Upper portrait in its final place. SuppressLive hides the
        // live quads when the Upper is not placed in the world (non-skew spots), until the camera arrives.
        public static bool SuppressLive;

        // v0.20.7 (user: black flicker when busted switches Lower -> Upper): while Dynamic Portraits swaps to the
        // Upper portrait it can hand over a frame that is still the _Low picture, or the vanilla face / an empty
        // texture. Until ExpectUpperUntil those frames are not shown (the live quad just stays hidden behind the
        // pinned Lower copy); UpperReady turns true at the first proper Upper frame.
        public static float ExpectUpperUntil = -1f;
        public static bool UpperReady;
        static bool rejectLogged;

        // v0.58.8: the same wait works the other way (flick down = the bust pan reversed): then only _Low frames count.
        public static bool ExpectLowerPicture;

        static bool NotUpper(Texture tex)
        {
            string n = tex != null ? tex.name : null;
            if (string.IsNullOrEmpty(n) || n.IndexOf('_') < 0 || tex.width <= 8 || tex.height <= 8) return true;
            bool low = n.IndexOf("_Low", StringComparison.Ordinal) >= 0;
            return ExpectLowerPicture ? !low : low;
        }

        public static void ExpectUpper(float seconds)
        {
            if (seconds <= 0f) ExpectLowerPicture = false;
            ExpectUpperUntil = seconds > 0f ? Time.realtimeSinceStartup + seconds : -1f;
            UpperReady = seconds <= 0f;
            rejectLogged = false;
        }
        static readonly List<object> pinnedKeys = new List<object>();

        public static void PinLive()
        {
            ClearPinned();
            List<Slot> live = new List<Slot>();
            foreach (Slot s in slots.Values)
                if (!s.pinned && !s.mouth && s.frame >= Time.frameCount - 2 && s.tex != null && s.frozenVerts != null)
                    live.Add(s);
            foreach (Slot s in live)
            {
                Slot p = new Slot();
                p.tex = s.tex;
                p.rect = s.rect;
                p.alpha = 1f;
                p.order = 100 + s.order;   // drawn over the live (Upper) quads
                p.pinned = true;
                p.frozenVerts = (Vector3[])s.frozenVerts.Clone();
                p.frozenNormal = s.frozenNormal;
                object key = new object();
                slots[key] = p;
                pinnedKeys.Add(key);
            }
        }

        public static bool HasPinned { get { return pinnedKeys.Count > 0; } }
        // v0.23.17 (user: the Lower picture stuck on the NPC as a small square after a bust): the pinned Lower copy
        // fades out during the eyes-up pan (the sprite fades in behind it), through the coverage pass's alpha.
        public static float PinnedAlpha = 1f;

        public static void ClearPinned()
        {
            foreach (object k in pinnedKeys)
            {
                Slot s;
                if (!slots.TryGetValue(k, out s)) continue;
                if (s.go != null) UnityEngine.Object.Destroy(s.go);
                if (s.mat != null) UnityEngine.Object.Destroy(s.mat);
                if (s.maskMat != null) UnityEngine.Object.Destroy(s.maskMat);
                if (s.mesh != null) UnityEngine.Object.Destroy(s.mesh);
                slots.Remove(k);
            }
            pinnedKeys.Clear();
        }

        // v0.16.7: while true, every portrait quad keeps the world corners it had when the freeze began, so the
        // camera can pan away from it (Eyes up here: the Lower portrait stays where it is in the world).
        public static bool FreezeWorld;
        static readonly Dictionary<object, Slot> slots = new Dictionary<object, Slot>();
        static int submitFrame = -1, submitCount;
        static readonly Vector3[] verts = new Vector3[4];
        static readonly Vector3[] normals = new Vector3[4];
        static readonly Vector2[] uvs = { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) };
        static readonly int[] tris = { 0, 1, 2, 2, 1, 3 };
        static readonly Color[] quadColors = { Color.white, Color.white, Color.white, Color.white };

        public static bool Ready { get { return Enabled && baseMaterial != null && PortraitLayer() >= 0; } }

        // ---------------- Shaders, layer ----------------
        static Shader portraitShader, compositeShader, maskShader;
        static bool shadersSearched;
        static int portraitLayer = -2;

        static void FindShaders()
        {
            if (shadersSearched)
                return;
            shadersSearched = true;
            foreach (string n in new[] { "Legacy Shaders/Transparent/Diffuse", "Transparent/Diffuse" })
                if ((portraitShader = Shader.Find(n)) != null)
                    break;
            maskShader = Shader.Find("Sprites/Default");
            foreach (string n in new[] { "UI/Default", "Sprites/Default" })
                if ((compositeShader = Shader.Find(n)) != null)
                    break;
            Debug.Log("[ConversationMode] In-world portrait shaders: " + (portraitShader != null ? portraitShader.name : "none")
                + ", composite " + (compositeShader != null ? compositeShader.name : "none") + ".");
        }

        // An unnamed layer nothing else uses; the main camera stops drawing it, the portrait camera draws only it.
        static int PortraitLayer()
        {
            if (portraitLayer == -2)
            {
                portraitLayer = -1;
                for (int l = 31; l >= 8; l--)
                {
                    if (string.IsNullOrEmpty(LayerMask.LayerToName(l)))
                    {
                        portraitLayer = l;
                        break;
                    }
                }
                Debug.Log("[ConversationMode] In-world portrait layer: " + portraitLayer);
            }
            return portraitLayer;
        }

        // ---------------- Portrait camera + composite ----------------
        static Camera portraitCam;
        static RenderTexture rt;
        static Material compositeMat;
        static int renderedFrame = -10;
        static float compositeAlpha = 1f;
        // Diagnostics (logged a few times per conversation).
        static int diagMain, diagPortrait, diagSubmit;
        const bool DiagEnabled = false;   // v0.11.11: off (the RT readback stalled the zoom)
        public static void ResetDiag() { diagMain = diagPortrait = diagSubmit = diagRead = 0; }
        static void Diag(ref int counter, string msg)
        {
            if (!DiagEnabled || counter >= 3) return;
            counter++;
            Debug.Log("[ConversationMode] InWorld diag: " + msg);
        }

        static Camera MainCam()
        {
            return GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
        }

        public static bool IsPortraitCamera(Camera c)
        {
            return c != null && c == portraitCam;
        }

        static void EnsureCamera(Camera main)
        {
            if (portraitCam == null)
            {
                GameObject go = new GameObject("ConversationMode Portrait Camera");
                UnityEngine.Object.DontDestroyOnLoad(go);
                portraitCam = go.AddComponent<Camera>();
                portraitCam.enabled = false;
            }
            portraitCam.clearFlags = CameraClearFlags.SolidColor;
            portraitCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            portraitCam.cullingMask = 1 << portraitLayer;
            portraitCam.depth = main.depth - 1f;   // renders before the main camera in the same frame
            portraitCam.renderingPath = RenderingPath.Forward;
            portraitCam.allowHDR = main.allowHDR;
            portraitCam.allowMSAA = false;
            portraitCam.useOcclusionCulling = false;
            portraitCam.nearClipPlane = main.nearClipPlane;
            portraitCam.farClipPlane = main.farClipPlane;

            int w = main.targetTexture != null ? main.targetTexture.width : Mathf.Max(16, main.pixelWidth);
            int h = main.targetTexture != null ? main.targetTexture.height : Mathf.Max(16, main.pixelHeight);
            RenderTextureFormat fmt = main.allowHDR ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.ARGB32;
            if (rt == null || rt.width != w || rt.height != h || rt.format != fmt)
            {
                if (rt != null)
                {
                    portraitCam.targetTexture = null;
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
                rt = new RenderTexture(w, h, 16, fmt);
                rt.name = "ConversationMode Portrait";
                rt.Create();
            }
            portraitCam.targetTexture = rt;
        }

        // Composite: a quad just in front of the main camera's near plane covering the whole view, textured with
        // the portrait render (UI/Default, unlit, alpha-blended, overlay queue), so it is drawn after the scene's
        // transparents and before the camera's image effects.
        static GameObject screenGo, depthGo;
        static MeshRenderer screenMr, depthMr;
        // v0.59.3: vignette and switch-fade quads ride on the composite's mesh (see Vignette.cs).
        static GameObject vigGo, snapGo;
        static MeshRenderer vigMr, snapMr;
        static Material vigMat, snapMat;
        static Mesh vigMesh;
        static readonly Vector3[] vigVerts = new Vector3[4];
        static RenderTexture snapRt;
        static float snapAlpha, snapFadeTime = 0.25f;
        static int snapTickFrame = -1;

        // v0.59.3 (user: "just have it be a quickish fade between the two"): a copy of the whole portrait picture as
        // it is now, laid over the screen and faded out as one image while the new portrait takes over underneath.
        public static void SnapshotFade(float seconds)
        {
            if (rt == null || !rt.IsCreated()) return;
            if (snapRt == null || snapRt.width != rt.width || snapRt.height != rt.height)
            {
                if (snapRt != null) { snapRt.Release(); UnityEngine.Object.Destroy(snapRt); }
                snapRt = new RenderTexture(rt.width, rt.height, 0, rt.format);
                snapRt.name = "ConversationMode Switch Snapshot";
            }
            Graphics.Blit(rt, snapRt);
            snapAlpha = 1f;
            snapFadeTime = Mathf.Max(0.05f, seconds);
        }

        static MeshRenderer ScreenLayer(ref GameObject go, ref Material mat, string name, int queue)
        {
            if (go == null)
            {
                go = new GameObject(name);
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<MeshFilter>();
                MeshRenderer r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            if (mat == null)
            {
                mat = new Material(compositeShader);
                mat.renderQueue = queue;
            }
            go.GetComponent<MeshFilter>().sharedMesh = screenMesh;
            go.layer = screenGo.layer;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return mr;
        }

        static void UpdateScreenLayers(bool on)
        {
            if (!on || screenGo == null || screenMesh == null || compositeShader == null)
            {
                if (vigMr != null) vigMr.enabled = false;
                if (snapMr != null) snapMr.enabled = false;
                return;
            }
            float va = Vignette.Alpha;
            vigMr = ScreenLayer(ref vigGo, ref vigMat, "ConversationMode Vignette", 3999);
            // v0.59.6 (user: it lagged behind the camera): the composite keeps the corners of the view the portrait was
            // rendered with (so the portrait stays on the NPC); the vignette belongs to the screen, so it gets its
            // own quad from the camera's matrices of THIS frame.
            Camera cam = MainCam();
            if (va > 0.001f && cam != null)
            {
                if (vigMesh == null)
                {
                    vigMesh = new Mesh();
                    vigMesh.MarkDynamic();
                    vigMesh.vertices = vigVerts;
                    vigMesh.uv = new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0) };
                    vigMesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
                    vigMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
                }
                Matrix4x4 inv = (cam.projectionMatrix * cam.worldToCameraMatrix).inverse;
                Vector3 eye = cam.transform.position;
                Vector3 fwd = cam.worldToCameraMatrix.inverse.MultiplyVector(Vector3.back).normalized;
                float dd = cam.nearClipPlane * 2.5f;   // a hair behind the composite (2x near), so it stays under it
                Vector2[] cn = { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(-1, -1), new Vector2(1, -1) };
                for (int i = 0; i < 4; i++)
                {
                    Vector3 far = inv.MultiplyPoint(new Vector3(cn[i].x, cn[i].y, 1f));
                    Vector3 near = inv.MultiplyPoint(new Vector3(cn[i].x, cn[i].y, -1f));
                    Vector3 dir = (far - near).normalized;
                    vigVerts[i] = eye + dir * (dd / Mathf.Max(1e-4f, Vector3.Dot(dir, fwd)));
                }
                vigMesh.vertices = vigVerts;
                vigMesh.RecalculateBounds();
                vigGo.GetComponent<MeshFilter>().sharedMesh = vigMesh;
                vigMat.mainTexture = Vignette.Texture;
                vigMat.color = new Color(1f, 1f, 1f, va);
                vigMr.enabled = true;
                Vignette.LogDrawn(vigGo.layer, vigMat.renderQueue);
            }
            else vigMr.enabled = false;

            if (snapTickFrame != Time.frameCount)
            {
                snapTickFrame = Time.frameCount;
                if (snapAlpha > 0f) snapAlpha = Mathf.Max(0f, snapAlpha - Time.unscaledDeltaTime / snapFadeTime);
            }
            snapMr = ScreenLayer(ref snapGo, ref snapMat, "ConversationMode Switch Fade", 4001);
            if (snapAlpha > 0.001f && snapRt != null)
            {
                float k = snapAlpha * snapAlpha * (3f - 2f * snapAlpha);
                snapMat.mainTexture = snapRt;
                snapMat.color = new Color(1f, 1f, 1f, k);
                snapMr.enabled = true;
            }
            else snapMr.enabled = false;
        }
        static Material depthMat;
        static Mesh screenMesh;
        static readonly Vector3[] screenVerts = new Vector3[4];
        static readonly Color[] screenColors = new Color[4];

        static void SetComposite(Camera main, bool on)
        {
            if (!on || main == null || rt == null || compositeShader == null)
            {
                UpdateScreenLayers(false);
                if (screenMr != null)
                    screenMr.enabled = false;
                if (depthMr != null)
                    depthMr.enabled = false;
                return;
            }
            if (screenGo == null)
            {
                screenGo = new GameObject("ConversationMode Portrait Composite");
                UnityEngine.Object.DontDestroyOnLoad(screenGo);
                screenGo.AddComponent<MeshFilter>().sharedMesh = screenMesh = new Mesh();
                screenMesh.MarkDynamic();
                screenMr = screenGo.AddComponent<MeshRenderer>();
                screenMr.shadowCastingMode = ShadowCastingMode.Off;
                screenMr.receiveShadows = false;
            }
            if (compositeMat == null)
            {
                compositeMat = new Material(compositeShader);
                compositeMat.renderQueue = 4000;
            }
            compositeMat.mainTexture = rt;
            screenGo.layer = FirstRenderedLayer(main);
            screenMr.sharedMaterial = compositeMat;

            // Corners of the view at twice the near distance, from the matrices the camera renders with.
            // v0.38.3 (user: on a slap the portrait followed the view while the sprite stayed): the view directions
            // come from the matrices the portrait was rendered with, not from the camera as it renders now. A camera
            // shake from another mod (or our recoil) that turns the view after the portrait render then moves the
            // portrait with the world instead of with the screen. A pure turn is reprojected exactly at any depth.
            Matrix4x4 inv = portraitCam != null
                ? (portraitCam.projectionMatrix * portraitCam.worldToCameraMatrix).inverse
                : (main.projectionMatrix * main.worldToCameraMatrix).inverse;
            Vector3 eye = main.transform.position;
            float d = main.nearClipPlane * 2f;
            // v0.51.1 (user: "all upper portraits seem warped now"): the quad must be parallel to the image plane, so
            // its normal is the view's real forward axis. The ray through the screen centre (ndc 0,0) is NOT that axis
            // when the projection is shifted (Upright framing shifts the lens up/down, -0.3 tan or more on most Upper
            // spots): the quad then leaned back ~18 deg and the picture was keystoned (bottom bigger, top squeezed).
            Matrix4x4 view = portraitCam != null ? portraitCam.worldToCameraMatrix : main.worldToCameraMatrix;
            Vector3 fwd = view.inverse.MultiplyVector(Vector3.back).normalized;   // camera space looks down -z
            Vector2[] ndc = { new Vector2(-1, 1), new Vector2(1, 1), new Vector2(-1, -1), new Vector2(1, -1) };
            for (int i = 0; i < 4; i++)
            {
                Vector3 far = inv.MultiplyPoint(new Vector3(ndc[i].x, ndc[i].y, 1f));
                Vector3 near = inv.MultiplyPoint(new Vector3(ndc[i].x, ndc[i].y, -1f));
                Vector3 dir = (far - near).normalized;
                float along = Vector3.Dot(dir, fwd);
                screenVerts[i] = eye + dir * (d / Mathf.Max(1e-4f, along));
                screenColors[i] = new Color(1f, 1f, 1f, compositeAlpha);
            }
            screenMesh.vertices = screenVerts;
            screenMesh.colors = screenColors;
            screenMesh.uv = uvs;
            screenMesh.triangles = tris;
            screenMesh.RecalculateBounds();
            screenMr.enabled = true;
            UpdateScreenLayers(true);

            // v0.11.17: the composite quad writes no depth, so effects that read the depth buffer (light halos,
            // Visual Overhaul's ambient occlusion / fog / edges) still saw the room behind the portrait and showed
            // through it. A second quad in the same place, in the alpha-test queue with the billboard material
            // (cut out by the portrait's coverage), puts the portrait's silhouette into the depth buffer and the
            // camera's depth texture. Its own colour is then painted over by the composite.
            if (baseMaterial != null)
            {
                if (depthGo == null)
                {
                    depthGo = new GameObject("ConversationMode Portrait Depth");
                    UnityEngine.Object.DontDestroyOnLoad(depthGo);
                    depthGo.AddComponent<MeshFilter>().sharedMesh = screenMesh;
                    depthMr = depthGo.AddComponent<MeshRenderer>();
                    depthMr.shadowCastingMode = ShadowCastingMode.Off;
                    depthMr.receiveShadows = false;
                }
                if (depthMat == null || depthMat.shader != baseMaterial.shader)
                {
                    if (depthMat != null) UnityEngine.Object.Destroy(depthMat);
                    depthMat = new Material(baseMaterial);
                    depthMat.renderQueue = 2450;
                    if (depthMat.HasProperty("_Color")) depthMat.color = Color.white;
                }
                depthMat.mainTexture = rt;
                depthGo.layer = screenGo.layer;
                depthMr.sharedMaterial = depthMat;
                depthMr.enabled = compositeAlpha > 0.5f;   // while fading in, let the world show through
            }
        }

        internal static int FirstRenderedLayer(Camera cam)
        {
            if ((cam.cullingMask & 1) != 0)
                return 0;
            for (int l = 0; l < 32; l++)
                if ((cam.cullingMask & (1 << l)) != 0)
                    return l;
            return 0;
        }

        // v0.20.11 (user: after being thrown out every portrait was invisible): throw everything away so the next
        // conversation builds camera, render texture, composite quads and portrait quads from scratch. Called on
        // every building/dungeon transition.
        public static void HardReset(string why)
        {
            try
            {
                foreach (Slot s in slots.Values)
                {
                    if (s.go != null) UnityEngine.Object.Destroy(s.go);
                    if (s.mat != null) UnityEngine.Object.Destroy(s.mat);
                    if (s.maskMat != null) UnityEngine.Object.Destroy(s.maskMat);
                    if (s.mesh != null) UnityEngine.Object.Destroy(s.mesh);
                }
                slots.Clear();
                pinnedKeys.Clear();
                if (portraitCam != null) { portraitCam.targetTexture = null; UnityEngine.Object.Destroy(portraitCam.gameObject); }
                portraitCam = null;
                if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                rt = null;
                if (baseRt != null) { baseRt.Release(); UnityEngine.Object.Destroy(baseRt); }
                baseRt = null;
                baseValid = false;
                InvalidateRender();
                if (screenGo != null) UnityEngine.Object.Destroy(screenGo);
                if (depthGo != null) UnityEngine.Object.Destroy(depthGo);
                if (screenMesh != null) UnityEngine.Object.Destroy(screenMesh);
                screenGo = depthGo = null; screenMr = depthMr = null; screenMesh = null;
                if (vigGo != null) UnityEngine.Object.Destroy(vigGo);
                if (snapGo != null) UnityEngine.Object.Destroy(snapGo);
                vigGo = snapGo = null; vigMr = snapMr = null; snapAlpha = 0f;
                if (compositeMat != null) UnityEngine.Object.Destroy(compositeMat);
                if (depthMat != null) UnityEngine.Object.Destroy(depthMat);
                compositeMat = depthMat = null;
                worldRenderers.Clear(); worldModes.Clear(); worldForced.Clear();
                worldGatherFrame = -1000;
                portraitLayer = -2;
                SuppressLive = false;
                FreezeWorld = false;
                ExpectUpperUntil = -1f;
                UpperReady = true;
                compositeAlpha = 1f;
                Debug.Log("[ConversationMode] In-world portrait: reset (" + why + ").");
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] In-world portrait reset: " + e.Message); }
        }

        // One line of state, logged once per conversation after the portrait should be on screen.
        public static string DiagState()
        {
            Camera main = MainCam();
            int live = 0, enabled = 0;
            foreach (Slot s in slots.Values)
            {
                if (s.tex != null && (s.pinned || (!SuppressLive && s.frame >= Time.frameCount - 1))) live++;
                if (s.mr != null && s.mr.enabled) enabled++;
            }
            string comps = "";
            if (portraitCam != null)
                foreach (Component c in portraitCam.GetComponents<Component>())
                    if (!(c is Transform) && !(c is Camera)) comps += c.GetType().Name + " ";
            return string.Format("ready {0}, layer {1}, cam {2}{3}, rt {4}, composite {5} layer {6} alpha {7:0.00}, depth {8}, main mask {9:X}, slots {10} live {11} drawn {12}, rendered {13} frames ago, suppress {14}, expectUpper {15}, mat {16}",
                Ready, portraitLayer, portraitCam != null, comps.Length > 0 ? " +[" + comps.Trim() + "]" : "",
                rt != null ? rt.width + "x" + rt.height + (rt.IsCreated() ? "" : " NOT CREATED") : "none",
                screenMr != null && screenMr.enabled, screenGo != null ? screenGo.layer : -1, compositeAlpha,
                depthMr != null && depthMr.enabled, main != null ? main.cullingMask : 0, slots.Count, live, enabled,
                Time.frameCount - renderedFrame, SuppressLive, ExpectUpperUntil > 0f, baseMaterial != null ? baseMaterial.shader.name : "none");
        }

        // v0.58.4 (user: an invisible square stays where the Lower portrait was after going back to Upper): every slot.
        public static string DiagSlots()
        {
            var sb = new System.Text.StringBuilder();
            foreach (KeyValuePair<object, Slot> kv in slots)
            {
                Slot s = kv.Value;
                sb.AppendFormat("[{0}: tex {1}, on {2}, active {3}, pinned {4}, alpha {5:0.00}, age {6}, rect {7:0},{8:0} {9:0}x{10:0}, q {11}] ",
                    kv.Key, s.tex != null ? s.tex.name : "none", s.mr != null && s.mr.enabled, s.go != null && s.go.activeSelf,
                    s.pinned, s.alpha, Time.frameCount - s.frame, s.rect.x, s.rect.y, s.rect.width, s.rect.height,
                    s.mat != null ? s.mat.renderQueue : -1);
            }
            return sb.Length > 0 ? sb.ToString().Trim() : "no slots";
        }

        // ---------------- Conversation ----------------
        // Call when the conversation opens.
        public static void Begin(GameObject npc, Vector3 centre)
        {
            ResetDiag();
            InvalidateRender();
            npcCentre = centre;
            SkewWorld = null;
            SkewSlideDrop = 0f;
            FindShaders();
            Material src = null;
            if (npc != null)
                foreach (MeshRenderer r in npc.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.mainTexture != null) { src = r.sharedMaterial; break; }
            if (baseMaterial != null)
                UnityEngine.Object.Destroy(baseMaterial);
            // v0.11.7: a copy of the sprite's own material (Daggerfall/Billboard: Lambert, alpha test). Alpha-blended
            // surface shaders (Legacy Transparent/Diffuse) don't write alpha, so the portrait render stayed fully
            // transparent and nothing showed; the alpha-tested billboard shader writes 1 where the portrait is.
            baseMaterial = src != null && compositeShader != null ? new Material(src) : null;
            if (baseMaterial != null && src.shader != null && src.shader.name.IndexOf("Dither", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // v0.12.7: dithered billboard shaders (another mod's 'Daggerfall/Dither/Billboard') dither surfaces away
                // close to the camera, and the portrait quad sits right in front of it, so the portrait came out
                // invisible. Use the plain alpha-tested billboard shader instead.
                Shader plain = Shader.Find("Daggerfall/Billboard");
                if (plain != null)
                {
                    baseMaterial.shader = plain;
                    Debug.Log("[ConversationMode] In-world portrait: sprite uses '" + src.shader.name + "', switched to 'Daggerfall/Billboard'.");
                }
                else
                    Debug.LogWarning("[ConversationMode] In-world portrait: sprite uses '" + src.shader.name + "' and 'Daggerfall/Billboard' was not found.");
            }
            if (baseMaterial != null)
            {
                baseMaterial.mainTextureScale = Vector2.one;
                baseMaterial.mainTextureOffset = Vector2.zero;
                foreach (string p in new[] { "_BumpMap", "_ParallaxMap", "_MetallicGlossMap", "_OcclusionMap", "_DetailAlbedoMap", "_DetailNormalMap", "_EmissionMap" })
                    if (baseMaterial.HasProperty(p))
                        baseMaterial.SetTexture(p, null);
                baseMaterial.DisableKeyword("_NORMALMAP");
                baseMaterial.DisableKeyword("_PARALLAXMAP");
                baseMaterial.DisableKeyword("_METALLICGLOSSMAP");
                baseMaterial.DisableKeyword("_EMISSION");
                if (baseMaterial.HasProperty("_Color"))
                {
                    Color c = baseMaterial.color;
                    c.a = 1f;
                    baseMaterial.color = c;
                }
                Debug.Log("[ConversationMode] In-world portrait material: copy of the sprite's '" + src.shader.name + "'.");
            }
            else
                Debug.Log("[ConversationMode] In-world portrait unavailable (" + (src == null ? "no sprite material" : "no composite shader") + "); drawing it on screen.");
            foreach (Slot s in slots.Values)
                if (s.mat != null) { UnityEngine.Object.Destroy(s.mat); s.mat = null; }
        }

        // From LitPanel.Draw / the slide-out OnGUI, on Repaint: this layer is visible this frame at rect.
        // v0.29.0: the lip-sync mouth, a small layer over the portrait (never held back or pinned).
        public static void Submit(object key, Rect rect, Texture tex, float alpha, float rotation)
        {
            if (!Ready || tex == null || key == null)
                return;
            if (submitFrame != Time.frameCount)
            {
                submitFrame = Time.frameCount;
                submitCount = 0;
            }
            Slot s;
            if (!slots.TryGetValue(key, out s))
            {
                s = new Slot();
                s.mouth = true;
                slots[key] = s;
            }
            s.rect = rect;
            s.tex = tex;
            s.alpha = alpha;
            s.rot = rotation;
            s.order = submitCount++;
            s.frame = Time.frameCount;
            s.skew = false;
        }

        public static void Submit(object key, Rect rect, Texture tex, float alpha)
        {
            if (!Ready || tex == null || key == null)
                return;
            if (ExpectUpperUntil > 0f && Time.realtimeSinceStartup < ExpectUpperUntil)
            {
                if (NotUpper(tex))
                {
                    if (!rejectLogged)
                    {
                        rejectLogged = true;
                        Debug.Log("[ConversationMode] Eyes up here: held back a non-Upper frame '" + (tex.name ?? "") + "' " + tex.width + "x" + tex.height + " during the switch.");
                    }
                    return;
                }
                UpperReady = true;
            }
            if (submitFrame != Time.frameCount)
            {
                submitFrame = Time.frameCount;
                submitCount = 0;
            }
            Slot s;
            bool had = slots.TryGetValue(key, out s);
            // v0.20.12 (user: a black box flashes when busted): a portrait frame Dynamic Portraits has created but
            // not filled yet (mood switch to Angry, reaction frames) is an opaque black square. Keep the previous
            // picture for that frame instead (or nothing, for a new layer).
            if (LooksUnloaded(tex))
            {
                if (!had || s.tex == null || s.tex == tex)
                    return;
                tex = s.tex;
            }
            if (!had)
            {
                s = new Slot();
                slots[key] = s;
            }
            s.rect = rect;
            s.tex = tex;
            s.alpha = alpha;
            s.order = submitCount++;
            s.frame = Time.frameCount;
            s.skew = SkewWorld != null;
            if (DiagEnabled) Diag(ref diagSubmit, string.Format("submit frame {0} key {1} rect {2} tex {3} alpha {4:0.00} skew {5}", Time.frameCount, key.GetType().Name, rect, tex.name, alpha, s.skew));
        }

        static readonly HashSet<Texture> loadedOk = new HashSet<Texture>();
        static bool unloadedLogged;

        // An opaque, pure black texture (corners and centre) = not loaded yet. Portraits have see-through corners
        // or at least some colour. Once a texture passes it is not checked again.
        static bool LooksUnloaded(Texture tex)
        {
            Texture2D t = tex as Texture2D;
            if (t == null || loadedOk.Contains(tex))
                return false;
            try
            {
                int w = t.width - 1, h = t.height - 1;
                Color[] px = { t.GetPixel(0, 0), t.GetPixel(w, 0), t.GetPixel(0, h), t.GetPixel(w, h), t.GetPixel(w / 2, h / 2), t.GetPixel(w / 2, h / 3) };
                bool black = true;
                foreach (Color c in px)
                    if (c.a < 0.99f || c.r + c.g + c.b > 0.02f) { black = false; break; }
                if (!black)
                {
                    if (loadedOk.Count > 4000) loadedOk.Clear();
                    loadedOk.Add(tex);
                    return false;
                }
                if (!unloadedLogged)
                {
                    unloadedLogged = true;
                    Debug.Log("[ConversationMode] In-world portrait: skipped an unloaded (black) frame '" + (tex.name ?? "") + "'.");
                }
                return true;
            }
            catch
            {
                loadedOk.Add(tex);   // not readable: can't tell, draw it
                return false;
            }
        }

        static void EnsureObject(Slot s)
        {
            if (s.go == null)
            {
                s.go = new GameObject("ConversationMode Portrait");
                UnityEngine.Object.DontDestroyOnLoad(s.go);
                s.go.AddComponent<MeshFilter>().sharedMesh = s.mesh = new Mesh();
                s.mesh.MarkDynamic();
                s.mr = s.go.AddComponent<MeshRenderer>();
                s.mr.shadowCastingMode = ShadowCastingMode.Off;
                s.mr.receiveShadows = true;   // v0.11.18: shadows the world casts on the NPC fall on the portrait too
            }
            if (s.mat == null)
                s.mat = new Material(baseMaterial);
            s.mat.renderQueue = baseMaterial.renderQueue + s.order;   // overlays after the base portrait (also nudged toward the camera)
            s.go.layer = portraitLayer;
            s.mr.sharedMaterial = s.mat;
        }

        static bool AnyLive()
        {
            if (!Ready)
                return false;
            foreach (Slot s in slots.Values)
                if ((s.pinned || (!SuppressLive && s.frame >= Time.frameCount - 1)) && s.tex != null)
                    return true;
            return false;
        }

        // ---------------- Camera callbacks ----------------
        // Every camera's pre-cull (from ConversationModeMain's hook, after the Level pose was pushed for the main
        // camera).
        public static void PreCull(Camera c, ConversationModeMain owner)
        {
            Camera main = MainCam();
            if (main == null || c == null)
                return;
            if (c == portraitCam)
                return;   // rendered by hand from LateUpdate (RenderNow)
            if (c != main)
                return;

            bool live = AnyLive();
            if (DiagEnabled && live) Diag(ref diagMain, string.Format("main precull frame {0}: live {1}, portraitCam {2}, rendered frame {3}, main depth {4} mask {5:X} target {6}",
                Time.frameCount, live, portraitCam == null ? "none" : (portraitCam.enabled ? "on" : "off") + " depth " + portraitCam.depth,
                renderedFrame, main.depth, main.cullingMask, main.targetTexture == null ? "screen" : main.targetTexture.name));
            if (live)
            {
                EnsureCamera(main);
                main.cullingMask &= ~(1 << portraitLayer);
            }
            SetComposite(main, live && renderedFrame == Time.frameCount);
        }

        static int diagRead;
        // Every camera's post-render: check once or twice that the portrait render actually holds pixels.
        public static void PostRender(Camera c)
        {
            if (!DiagEnabled || c == null || c != portraitCam || rt == null || diagRead >= 4 || renderedFrame != Time.frameCount)
                return;
            diagRead++;
            RenderTexture prev = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                Texture2D t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                Color32[] px = t.GetPixels32();
                int visible = 0, coloured = 0;
                for (int i = 0; i < px.Length; i += 7)
                {
                    if (px[i].a > 25) visible++;
                    if (px[i].r + px[i].g + px[i].b > 24) coloured++;
                }
                Debug.Log("[ConversationMode] InWorld diag: portrait render holds ~" + (visible * 7) + " opaque / ~" + (coloured * 7) + " coloured of " + px.Length + " pixels.");
                foreach (Slot sl in slots.Values)
                    if (sl.mr != null)
                        Debug.Log(string.Format("[ConversationMode] InWorld diag: quad enabled {0} active {1} isVisible {2} bounds {3} layer {4} camMask {5:X} cam pos {6} fwd {7} near {8} far {9} tex {10} matQueue {11} cutoff {12}",
                            sl.mr.enabled, sl.go.activeInHierarchy, sl.mr.isVisible, sl.mr.bounds, sl.go.layer, c.cullingMask, c.transform.position, c.transform.forward,
                            c.nearClipPlane, c.farClipPlane, sl.mat.mainTexture != null ? sl.mat.mainTexture.name : "null", sl.mat.renderQueue,
                            sl.mat.HasProperty("_Cutoff") ? sl.mat.GetFloat("_Cutoff").ToString("0.00") : "-"));
                UnityEngine.Object.Destroy(t);
            }
            catch (Exception ex) { Debug.Log("[ConversationMode] InWorld diag: readback failed: " + ex.Message); }
            finally { RenderTexture.active = prev; }
        }

        // v0.11.8: called at the end of LateUpdate (after the zoom and projection shift are set for this frame):
        // place the quads and render the portrait camera by hand, before any camera of this frame renders.
        public static void RenderNow(ConversationModeMain owner)
        {
            Camera main = MainCam();
            if (main == null || !AnyLive())
                return;
            EnsureCamera(main);
            portraitCam.enabled = false;
            RenderPortraits(main, owner);
            // v0.23.5 (user: lag while talking): the portrait camera re-renders only when something it shows has
            // changed (view, lens, portrait frame, quad, tint, render texture) or every MaxStale seconds for light
            // changes. The game is paused while talking, so most frames are identical; the render texture keeps the
            // last image. Portrait frames change at 5 fps, so this cuts ~20 ms frames to a few per second.
            int due = RenderDue(main);
            if (due == 0)
            {
                skippedRenders++;
                return;
            }
            // v0.39.9 (audit: every lip-sync mouth change re-rendered the whole portrait with world shadows, ~17 ms,
            // many times a second while a line types out): the portrait without its mouth is kept in a second
            // texture; when only the mouth changed, that copy is put back and just the small mouth quad is drawn on
            // it. The mouth never takes world shadows (in both paths, so it looks the same either way).
            if (due == 1 && MouthOnly(main))
                return;
            // v0.11.9: the billboard shader doesn't write alpha, so the render is done twice: first the portrait's
            // coverage (Sprites/Default in black: rgb 0, alpha = texture alpha), then the lit portrait on top,
            // which fills in the colour and leaves that alpha.
            try
            {
                bool mask = maskShader != null;
                bool mouthOn = HideMouths();
                if (mask)
                {
                    SwapMaterials(true);
                    portraitCam.clearFlags = CameraClearFlags.SolidColor;
                    portraitCam.Render();

                    SwapMaterials(false);
                    portraitCam.clearFlags = CameraClearFlags.Depth;
                }
                bool world = Shadows && BeginWorldShadows(main);
                // Lights past the per-pixel limit fall back to per-vertex lighting, which on a 4-vertex quad as big
                // as the portrait smears the light (fine on the small sprite). Light the portrait per pixel only.
                // v0.21.1 (player reports: portraits from very dark to very bright in the same room, worst in temples
                // with many candles): with more lights than the per-pixel limit, Unity's forward path hands the rest
                // to per-vertex lights and spherical harmonics. On a quad as big as the portrait, four corner
                // vertices near a candle blow out one side while the rest goes flat, and SH lights the whole quad
                // without falloff. The sprite (deferred) gets every light per pixel, so the portrait now does too:
                // the pixel light limit is lifted and every light in range is made per-pixel for this one render.
                int pixelLights = QualitySettings.pixelLightCount;
                if (pixelLights < MaxPixelLights)
                    QualitySettings.pixelLightCount = MaxPixelLights;
                ForceLightsPerPixel(main, pixelLights, true);
                if (world) CullShadowCasters();
                try
                {
                    portraitCam.Render();
                }
                finally
                {
                    RestoreLights();
                    if (QualitySettings.pixelLightCount != pixelLights)
                        QualitySettings.pixelLightCount = pixelLights;
                    if (world)
                        EndWorldShadows();
                }
                portraitCam.clearFlags = CameraClearFlags.SolidColor;
                SaveBase();
                if (mouthOn) { ShowMouthsOnly(); RenderMouthPasses(main); }
                RestoreSlotStates();
            }
            catch (Exception ex)
            {
                SwapMaterials(false);
                RestoreSlotStates();
                portraitCam.clearFlags = CameraClearFlags.SolidColor;
                Debug.LogWarning("[ConversationMode] In-world portrait render: " + ex.Message);
            }
        }

        // ---- Mouth-only refresh (v0.39.9) ----
        static RenderTexture baseRt;
        static bool baseValid;
        static readonly List<MeshRenderer> stateMr = new List<MeshRenderer>();
        static readonly List<bool> stateOn = new List<bool>();

        static void Remember(MeshRenderer mr)
        {
            stateMr.Add(mr);
            stateOn.Add(mr.enabled);
        }

        static void RestoreSlotStates()
        {
            for (int i = 0; i < stateMr.Count; i++)
                if (stateMr[i] != null) stateMr[i].enabled = stateOn[i];
            stateMr.Clear();
            stateOn.Clear();
        }

        // Hides the mouth quads for the main render; true if one is showing.
        static bool HideMouths()
        {
            stateMr.Clear(); stateOn.Clear();
            bool any = false;
            foreach (Slot sl in slots.Values)
            {
                if (sl.mr == null || !sl.mouth) continue;
                Remember(sl.mr);
                if (sl.mr.enabled) { any = true; sl.mr.enabled = false; sl.mr.receiveShadows = false; }
            }
            return any;
        }

        // Leaves only the mouth quads on (their states were saved by HideMouths, the rest are saved here).
        static void ShowMouthsOnly()
        {
            int saved = stateMr.Count;
            for (int i = 0; i < saved; i++)
                if (stateMr[i] != null) stateMr[i].enabled = stateOn[i];
            foreach (Slot sl in slots.Values)
            {
                if (sl.mr == null || sl.mouth) continue;
                Remember(sl.mr);
                sl.mr.enabled = false;
            }
        }

        static void SaveBase()
        {
            baseValid = false;
            if (rt == null) return;
            if (baseRt == null || baseRt.width != rt.width || baseRt.height != rt.height || baseRt.format != rt.format)
            {
                if (baseRt != null) { baseRt.Release(); UnityEngine.Object.Destroy(baseRt); }
                baseRt = new RenderTexture(rt.width, rt.height, 0, rt.format);
                baseRt.name = "ConversationMode Portrait Base";
                baseRt.Create();
            }
            Graphics.Blit(rt, baseRt);
            baseValid = true;
        }

        static void RenderMouthPasses(Camera main)
        {
            if (maskShader != null)
            {
                SwapMaterials(true);
                portraitCam.clearFlags = CameraClearFlags.Depth;
                portraitCam.Render();
                SwapMaterials(false);
            }
            portraitCam.clearFlags = CameraClearFlags.Depth;
            int pixelLights = QualitySettings.pixelLightCount;
            if (pixelLights < MaxPixelLights)
                QualitySettings.pixelLightCount = MaxPixelLights;
            ForceLightsPerPixel(main, pixelLights, false);
            try { portraitCam.Render(); }
            finally
            {
                RestoreLights();
                if (QualitySettings.pixelLightCount != pixelLights)
                    QualitySettings.pixelLightCount = pixelLights;
                portraitCam.clearFlags = CameraClearFlags.SolidColor;
            }
        }

        static bool MouthOnly(Camera main)
        {
            if (!baseValid || baseRt == null || rt == null || baseRt.width != rt.width || baseRt.height != rt.height)
                return false;
            try
            {
                Graphics.Blit(baseRt, rt);
                stateMr.Clear(); stateOn.Clear();
                foreach (Slot sl in slots.Values)
                    if (sl.mr != null && sl.mouth) sl.mr.receiveShadows = false;
                ShowMouthsOnly();
                bool any = false;
                foreach (Slot sl in slots.Values)
                    if (sl.mr != null && sl.mouth && sl.mr.enabled) any = true;
                if (any) RenderMouthPasses(main);
                mouthRenders++;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] In-world portrait mouth render: " + ex.Message);
                return false;
            }
            finally
            {
                RestoreSlotStates();
                SwapMaterials(false);
                portraitCam.clearFlags = CameraClearFlags.SolidColor;
            }
        }
        public static int mouthRenders;

        // ---- Render cache (v0.23.5) ----
        public static bool RenderCache = true;
        const float MaxStale = 1.0f;   // v0.39.9 (audit): the game is paused while talking; 4 refreshes a second were wasted (~17 ms each)
        static readonly List<float> sigNow = new List<float>(64), sigLast = new List<float>(64);
        static readonly List<float> mouthNow = new List<float>(16), mouthLast = new List<float>(16);
        static float lastFullRender = -100f;
        public static int skippedRenders, fullRenders;

        static void Sig(Matrix4x4 m) { for (int i = 0; i < 16; i++) sigNow.Add(m[i]); }
        static void Sig(Vector3 v) { sigNow.Add(v.x); sigNow.Add(v.y); sigNow.Add(v.z); }

        // 0 nothing changed, 1 only the mouth changed, 2 full render.
        static int RenderDue(Camera main)
        {
            sigNow.Clear();
            mouthNow.Clear();
            Sig(portraitCam.worldToCameraMatrix);
            Sig(portraitCam.projectionMatrix);
            sigNow.Add(rt != null ? rt.GetInstanceID() : 0);
            sigNow.Add(capScale);
            sigNow.Add(PinnedAlpha);
            foreach (Slot sl in slots.Values)
            {
                bool on = sl.mr != null && sl.mr.enabled;
                if (sl.mouth)
                {
                    mouthNow.Add(on ? 1f : 0f);
                    if (!on) continue;
                    mouthNow.Add(sl.tex != null ? sl.tex.GetInstanceID() : 0);
                    mouthNow.Add(sl.alpha);
                    Bounds mb = sl.mr.bounds;
                    mouthNow.Add(mb.center.x); mouthNow.Add(mb.center.y); mouthNow.Add(mb.center.z);
                    mouthNow.Add(mb.extents.x); mouthNow.Add(mb.extents.y); mouthNow.Add(mb.extents.z);
                    continue;
                }
                sigNow.Add(on ? 1f : 0f);
                if (!on) continue;
                sigNow.Add(sl.tex != null ? sl.tex.GetInstanceID() : 0);
                sigNow.Add(sl.alpha);
                Bounds b = sl.mr.bounds;
                Sig(b.center); Sig(b.extents);
                sigNow.Add(sl.mat != null ? sl.mat.renderQueue : 0);
                if (sl.mat != null && sl.mat.HasProperty("_Color")) { Color mc = sl.mat.color; sigNow.Add(mc.r); sigNow.Add(mc.g); sigNow.Add(mc.b); sigNow.Add(mc.a); }
                sigNow.Add(sl.mat != null && sl.mat.mainTexture != null ? sl.mat.mainTexture.GetInstanceID() : 0);
            }
            bool same = RenderCache && sigNow.Count == sigLast.Count && Time.realtimeSinceStartup - lastFullRender < MaxStale;
            if (same)
                for (int i = 0; i < sigNow.Count; i++)
                    if (sigNow[i] != sigLast[i]) { same = false; break; }
            bool mouthSame = mouthNow.Count == mouthLast.Count;
            if (mouthSame)
                for (int i = 0; i < mouthNow.Count; i++)
                    if (mouthNow[i] != mouthLast[i]) { mouthSame = false; break; }
            mouthLast.Clear();
            mouthLast.AddRange(mouthNow);
            if (same)
                return mouthSame ? 0 : 1;
            sigLast.Clear();
            sigLast.AddRange(sigNow);
            lastFullRender = Time.realtimeSinceStartup;
            fullRenders++;
            return 2;
        }

        public static void InvalidateRender() { sigLast.Clear(); baseValid = false; }

        // ---- Shadow-casting lights cap (v0.23.5) ----
        // Every shadowed point light renders a 6-face cube shadow map for each camera render; with 8 of them near
        // the NPC the portrait render alone cost ~20 ms. The portrait keeps shadows from the strongest few lights
        // at the NPC; the others still light it, without shadows, for that one render.
        public const int PortraitShadowLights = 2;
        static readonly List<Light> shadowOff = new List<Light>();
        static readonly List<LightShadows> shadowOffModes = new List<LightShadows>();
        static readonly List<KeyValuePair<float, Light>> shadowRank = new List<KeyValuePair<float, Light>>();

        // ---- Prewarm (v0.23.5) ----
        // After entering/leaving a building or loading a game: allocate the camera and render texture and draw a
        // dummy quad once with a copy of a billboard material, the per-pixel lights and the shadow pass, so Unity
        // compiles/uploads everything then instead of on the first conversation (the ~280 ms first-talk frame).
        public static double Prewarm(Camera main, Material sample)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            if (!Enabled || main == null || sample == null)
                return 0;
            FindShaders();
            if (PortraitLayer() < 0 || compositeShader == null)
                return 0;
            EnsureCamera(main);
            GameObject go = null;
            Material m = null, mm = null;
            Vector3 savedCentre = npcCentre;
            try
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Collider col = go.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.Destroy(col);
                go.name = "ConversationMode Prewarm";
                go.layer = portraitLayer;
                Transform t = go.transform;
                t.position = main.transform.position + main.transform.forward * 2f;
                t.rotation = Quaternion.LookRotation(main.transform.forward, Vector3.up);
                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                m = new Material(sample);
                if (sample.shader != null && sample.shader.name.IndexOf("Dither", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Shader plain = Shader.Find("Daggerfall/Billboard");
                    if (plain != null) m.shader = plain;
                }
                portraitCam.transform.position = main.transform.position;
                portraitCam.transform.rotation = main.transform.rotation;
                portraitCam.worldToCameraMatrix = main.worldToCameraMatrix;
                portraitCam.projectionMatrix = main.projectionMatrix;
                if (maskShader != null)
                {
                    mm = new Material(maskShader);
                    mm.mainTexture = m.mainTexture;
                    mr.sharedMaterial = mm;
                    portraitCam.clearFlags = CameraClearFlags.SolidColor;
                    portraitCam.Render();
                }
                mr.sharedMaterial = m;
                portraitCam.clearFlags = CameraClearFlags.Depth;
                npcCentre = t.position;
                bool world = Shadows && BeginWorldShadows(main);
                int pixelLights = QualitySettings.pixelLightCount;
                if (pixelLights < MaxPixelLights) QualitySettings.pixelLightCount = MaxPixelLights;
                ForceLightsPerPixel(main, pixelLights, false);
                try { portraitCam.Render(); }
                finally
                {
                    RestoreLights();
                    if (QualitySettings.pixelLightCount != pixelLights) QualitySettings.pixelLightCount = pixelLights;
                    if (world) EndWorldShadows();
                }
                portraitCam.clearFlags = CameraClearFlags.SolidColor;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Prewarm render: " + ex.Message);
            }
            finally
            {
                npcCentre = savedCentre;
                if (go != null) UnityEngine.Object.Destroy(go);
                if (m != null) UnityEngine.Object.Destroy(m);
                if (mm != null) UnityEngine.Object.Destroy(mm);
                InvalidateRender();
            }
            return sw.Elapsed.TotalMilliseconds;
        }

        // ---- Per-pixel lights (v0.21.1) ----
        const int MaxPixelLights = 64;
        static readonly List<Light> forcedLights = new List<Light>();
        static readonly List<LightRenderMode> forcedModes = new List<LightRenderMode>();
        static Light[] allLights = new Light[0];
        static float lightsScanAt = -100f;
        static int lightsLoggedSerial = -1;
        public static int ConversationSerial;

        static void ForceLightsPerPixel(Camera main, int gameLimit, bool tint)
        {
            forcedLights.Clear();
            forcedModes.Clear();
            shadowRank.Clear();
            if (Time.realtimeSinceStartup - lightsScanAt > 1f)
            {
                allLights = UnityEngine.Object.FindObjectsOfType<Light>();
                lightsScanAt = Time.realtimeSinceStartup;
            }
            int reach = 0, auto = 0, vertex = 0, shadowed = 0;
            Vector3 normal = BillboardNormal(Facing(main));
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Color ambient = linear ? RenderSettings.ambientLight.linear : RenderSettings.ambientLight;
            Vector3 light = new Vector3(ambient.r, ambient.g, ambient.b);
            Vector3 c = npcCentre;
            foreach (Light l in allLights)
            {
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy || l.type == LightType.Directional)
                    continue;
                if ((l.transform.position - c).sqrMagnitude > (l.range + 3f) * (l.range + 3f))
                    continue;
                reach++;
                Vector3 got = LightAt(l, c, normal, linear);
                light += got;
                if (l.shadows != LightShadows.None)
                {
                    shadowed++;
                    shadowRank.Add(new KeyValuePair<float, Light>(Mathf.Max(got.x, Mathf.Max(got.y, got.z)), l));
                }
                // v0.21.4: "Not Important" (ForceVertex) lights too. The deferred sprite ignores the render mode and
                // gets every light per pixel, so the portrait must as well.
                if (l.renderMode != LightRenderMode.ForcePixel)
                {
                    if (l.renderMode == LightRenderMode.ForceVertex) vertex++; else auto++;
                    forcedModes.Add(l.renderMode);
                    l.renderMode = LightRenderMode.ForcePixel;
                    forcedLights.Add(l);
                }
            }
            if (shadowRank.Count > PortraitShadowLights)
            {
                shadowRank.Sort((x, y) => y.Key.CompareTo(x.Key));
                for (int i = PortraitShadowLights; i < shadowRank.Count; i++)
                {
                    shadowOff.Add(shadowRank[i].Value);
                    shadowOffModes.Add(shadowRank[i].Value.shadows);
                    shadowRank[i].Value.shadows = LightShadows.None;
                }
            }
            if (tint)
                ApplyBrightnessCap(light);
            if (tint && lightsLoggedSerial != ConversationSerial)
            {
                lightsLoggedSerial = ConversationSerial;
                Debug.Log(string.Format("[ConversationMode] Portrait light at the NPC: {0:0.00} (brightest channel; 1 = full texture brightness), cap {1:0.00}, portrait scaled x{2:0.00}.",
                    Mathf.Max(light.x, Mathf.Max(light.y, light.z)), BrightnessCap, capScale));
                Debug.Log(string.Format("[ConversationMode] Portrait lights: {0} lights reach the NPC ({1} auto + {2} vertex-only made per-pixel for the portrait, {3} cast shadows, the portrait keeps the strongest {8}), game pixel light limit {4} (portrait render uses {5}), ambient {6} ({7}).",
                    reach, auto, vertex, shadowed, gameLimit, Mathf.Max(gameLimit, MaxPixelLights), RenderSettings.ambientLight, RenderSettings.ambientMode, PortraitShadowLights));
            }
        }

        // v0.21.5 (user: lighting mods that raise light colour/strength blow the portrait out): estimate the light
        // the billboard shader (Lambert) gets at the NPC from every light + ambient. When its brightest channel goes
        // past BrightnessCap, the portrait's colour is scaled down evenly so bright parts of the picture don't clip
        // to flat colour; the light's hue is kept. Shadows are not counted (the estimate can only be too high).
        static float capScale = 1f;
        static int capSerial = -1;

        static Vector3 LightAt(Light l, Vector3 p, Vector3 n, bool linear)
        {
            Vector3 d = l.transform.position - p;
            float r = Mathf.Max(l.range, 0.01f);
            float x = d.sqrMagnitude / (r * r);
            if (x >= 1f)
                return Vector3.zero;
            // Unity's built-in point light falloff (attenuation texture), faded to 0 at the range.
            float atten = 1f / (1f + 25f * x) * Mathf.Clamp01((1f - x) * 5f);
            Vector3 dir = d.normalized;
            if (l.type == LightType.Spot && Vector3.Angle(l.transform.forward, -dir) > l.spotAngle * 0.5f)
                return Vector3.zero;
            float ndl = Mathf.Max(0f, Vector3.Dot(n, dir));
            Color c = linear ? l.color.linear : l.color;
            float k = l.intensity * atten * ndl;
            return new Vector3(c.r * k, c.g * k, c.b * k);
        }

        static void ApplyBrightnessCap(Vector3 light)
        {
            float peak = Mathf.Max(light.x, Mathf.Max(light.y, light.z));
            float target = BrightnessCap < 2.99f && peak > BrightnessCap ? BrightnessCap / peak : 1f;
            // Eased so flickering lights don't pump the portrait; snapped at the start of a conversation.
            if (capSerial != ConversationSerial) { capSerial = ConversationSerial; capScale = target; }
            else capScale = Mathf.Lerp(capScale, target, Mathf.Clamp01(Time.unscaledDeltaTime * 4f));
            Color tint = new Color(capScale, capScale, capScale, 1f);
            foreach (Slot s in slots.Values)
                if (s.mat != null && s.mat.HasProperty("_Color"))
                    s.mat.color = tint;
        }

        static void RestoreLights()
        {
            for (int i = 0; i < forcedLights.Count; i++)
                if (forcedLights[i] != null) forcedLights[i].renderMode = forcedModes[i];
            forcedLights.Clear();
            forcedModes.Clear();
            for (int i = 0; i < shadowOff.Count; i++)
                if (shadowOff[i] != null) shadowOff[i].shadows = shadowOffModes[i];
            shadowOff.Clear();
            shadowOffModes.Clear();
        }

        // ---- Shadows (v0.11.18) ----
        // A camera only gets shadow casters from layers in its culling mask, so the portrait camera, which sees
        // only the portrait layer, rendered it without the shadows the world throws on the NPC. For the lit pass
        // the world's layers are added, with every nearby renderer switched to "shadows only" (casters) or off
        // (non-casters) for that one render, and the far plane pulled in to WorldRadius so nothing farther draws.
        const float WorldRadius = 40f;
        static readonly List<Renderer> worldRenderers = new List<Renderer>();
        static readonly List<ShadowCastingMode> worldModes = new List<ShadowCastingMode>();
        static readonly List<bool> worldForced = new List<bool>();
        // v0.22.1: Unity Terrains are not Renderers, so they were drawn in full into the lit pass. Vanilla unloads the
        // exterior inside buildings, but Transparent Windows keeps it, and the street terrain showed up over the
        // lower walls while talking. They are switched off for the lit render (their shadows on the NPC go too).
        static readonly List<Terrain> worldTerrains = new List<Terrain>();
        static readonly List<bool> terrainHeightmap = new List<bool>();
        static readonly List<bool> terrainTrees = new List<bool>();
        static int worldGatherFrame = -1000;
        static Vector3 worldGatherEye;
        static bool worldLogged;

        static void GatherWorld(Camera main)
        {
            float t0 = Time.realtimeSinceStartup;
            worldRenderers.Clear();
            Vector3 eye = main.transform.position;
            float r2 = (WorldRadius + 10f) * (WorldRadius + 10f);
            int mask = main.cullingMask & ~(1 << portraitLayer);
            foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || ((1 << r.gameObject.layer) & mask) == 0)
                    continue;
                if (r.bounds.SqrDistance(eye) > r2)
                    continue;
                worldRenderers.Add(r);
            }
            worldGatherEye = eye;
            if (!worldLogged)
            {
                worldLogged = true;
                Debug.Log(string.Format("[ConversationMode] Portrait shadows: {0} nearby renderers, gathered in {1:0.0} ms.",
                    worldRenderers.Count, (Time.realtimeSinceStartup - t0) * 1000f));
            }
        }

        static bool BeginWorldShadows(Camera main)
        {
            // Gathered once per conversation (the game is paused while talking), again if the camera moved far.
            // v0.39.9 (audit): was "more than 2 frames since the last render", which since the render cache (renders
            // ~5x a second) meant a FindObjectsOfType<Renderer> scan on every single portrait render.
            if (worldGatherFrame != ConversationSerial || worldRenderers.Count == 0 || (main.transform.position - worldGatherEye).sqrMagnitude > 25f)
                GatherWorld(main);
            worldGatherFrame = ConversationSerial;

            worldModes.Clear();
            worldForced.Clear();
            for (int i = 0; i < worldRenderers.Count; i++)
            {
                Renderer r = worldRenderers[i];
                if (r == null)
                {
                    worldModes.Add(ShadowCastingMode.Off);
                    worldForced.Add(false);
                    continue;
                }
                ShadowCastingMode m = r.shadowCastingMode;
                worldModes.Add(m);
                worldForced.Add(r.forceRenderingOff);
                if (m == ShadowCastingMode.Off)
                    r.forceRenderingOff = true;
                else
                    r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            if (screenMr != null) screenMr.forceRenderingOff = true;
            if (depthMr != null) depthMr.forceRenderingOff = true;
            worldTerrains.Clear();
            terrainHeightmap.Clear();
            terrainTrees.Clear();
            foreach (Terrain t in Terrain.activeTerrains)
            {
                if (t == null) continue;
                worldTerrains.Add(t);
                terrainHeightmap.Add(t.drawHeightmap);
                terrainTrees.Add(t.drawTreesAndFoliage);
                t.drawHeightmap = false;
                t.drawTreesAndFoliage = false;
            }

            portraitCam.cullingMask = main.cullingMask | (1 << portraitLayer);
            // Same view as main (lens shift included), far plane pulled in.
            Matrix4x4 p = main.projectionMatrix;
            float n = main.nearClipPlane, f = Mathf.Min(main.farClipPlane, WorldRadius);
            if (f > n * 2f && Mathf.Abs(p.m32 + 1f) < 1e-3f)
            {
                p.m22 = -(f + n) / (f - n);
                p.m23 = -2f * f * n / (f - n);
                portraitCam.projectionMatrix = p;
                portraitCam.farClipPlane = f;
            }
            return true;
        }

        // v0.39.9 (audit: ~16 ms per portrait render): only world objects that can stand between a kept shadow light
        // and the portrait can shadow it. Everything else is left out of this one render (its shadow-map draws were
        // most of the cost). Conservative cone test: light -> portrait's bounding sphere, widened by each object's own
        // bounding sphere. With the sun casting shadows nothing is culled.
        static readonly List<Vector3> casterLights = new List<Vector3>(4);
        static void CullShadowCasters()
        {
            for (int i = 0; i < allLights.Length; i++)
            {
                Light l = allLights[i];
                if (l != null && l.enabled && l.type == LightType.Directional && l.shadows != LightShadows.None && l.gameObject.activeInHierarchy)
                    return;
            }
            bool any = false;
            Bounds q = new Bounds();
            foreach (Slot sl in slots.Values)
            {
                if (sl.mr == null || !sl.mr.enabled) continue;
                if (!any) { q = sl.mr.bounds; any = true; } else q.Encapsulate(sl.mr.bounds);
            }
            if (!any) return;
            casterLights.Clear();
            for (int i = 0; i < shadowRank.Count && i < PortraitShadowLights; i++)
                if (shadowRank[i].Value != null) casterLights.Add(shadowRank[i].Value.transform.position);
            Vector3 qc = q.center;
            float qr = q.extents.magnitude;
            int culled = 0;
            for (int i = 0; i < worldRenderers.Count; i++)
            {
                Renderer r = worldRenderers[i];
                if (r == null || r.forceRenderingOff || r.shadowCastingMode != ShadowCastingMode.ShadowsOnly) continue;
                Bounds b = r.bounds;
                Vector3 bc = b.center;
                float br = b.extents.magnitude;
                bool between = false;
                for (int k = 0; k < casterLights.Count && !between; k++)
                {
                    Vector3 lp = casterLights[k];
                    Vector3 seg = qc - lp;
                    float len2 = seg.sqrMagnitude;
                    if (len2 < 1e-6f) { between = true; break; }
                    float t = Mathf.Clamp01(Vector3.Dot(bc - lp, seg) / len2);
                    Vector3 onSeg = lp + seg * t;
                    float allow = qr * t + br + 0.1f;
                    if ((bc - onSeg).sqrMagnitude <= allow * allow) between = true;
                }
                if (!between) { r.forceRenderingOff = true; culled++; }
            }
            if (cullLoggedSerial != ConversationSerial)
            {
                cullLoggedSerial = ConversationSerial;
                Debug.Log(string.Format("[ConversationMode] Portrait shadows: {0} of {1} nearby objects can't shadow the portrait from its {2} shadow light(s); left out of the portrait render.",
                    culled, worldRenderers.Count, casterLights.Count));
            }
        }
        static int cullLoggedSerial = -1;

        static void EndWorldShadows()
        {
            for (int i = 0; i < worldRenderers.Count && i < worldModes.Count; i++)
            {
                Renderer r = worldRenderers[i];
                if (r == null)
                    continue;
                if (r.shadowCastingMode != worldModes[i])
                    r.shadowCastingMode = worldModes[i];
                if (r.forceRenderingOff != worldForced[i])
                    r.forceRenderingOff = worldForced[i];
            }
            if (screenMr != null) screenMr.forceRenderingOff = false;
            if (depthMr != null) depthMr.forceRenderingOff = false;
            for (int i = 0; i < worldTerrains.Count; i++)
            {
                Terrain t = worldTerrains[i];
                if (t == null) continue;
                t.drawHeightmap = terrainHeightmap[i];
                t.drawTreesAndFoliage = terrainTrees[i];
            }
            worldTerrains.Clear();
            portraitCam.cullingMask = 1 << portraitLayer;
            Camera main = MainCam();
            if (main != null)
                portraitCam.farClipPlane = main.farClipPlane;
        }

        static void SwapMaterials(bool mask)
        {
            foreach (Slot s in slots.Values)
            {
                if (s.mr == null || s.mat == null)
                    continue;
                if (mask)
                {
                    if (s.maskMat == null)
                    {
                        s.maskMat = new Material(maskShader);
                        s.maskMat.color = new Color(0f, 0f, 0f, 1f);
                    }
                    s.maskMat.mainTexture = s.mat.mainTexture;
                    s.maskMat.color = new Color(0f, 0f, 0f, s.pinned ? Mathf.Clamp01(PinnedAlpha) : 1f);   // v0.23.17
                    s.maskMat.renderQueue = 3000 + s.order;
                    s.mr.sharedMaterial = s.maskMat;
                }
                else
                    s.mr.sharedMaterial = s.mat;
            }
        }

        static void RenderPortraits(Camera main, ConversationModeMain owner)
        {
            // v0.59.6 (user: the vignette sat in front of the portrait): the portrait camera also draws main's layers,
            // so the vignette and the switch-fade quads must be off while the portrait is rendered (main's pre-cull
            // turns them back on).
            if (vigMr != null) vigMr.enabled = false;
            if (snapMr != null) snapMr.enabled = false;
            bool posed = owner != null && owner.PushLevelPose(main);
            try
            {
                Transform t = portraitCam.transform;
                t.position = main.transform.position;
                t.rotation = main.transform.rotation;
                portraitCam.worldToCameraMatrix = main.worldToCameraMatrix;
                portraitCam.projectionMatrix = main.projectionMatrix;

                PruneSlots();
                float a = 0f;
                foreach (Slot s in slots.Values)
                {
                    bool live = Ready && s.tex != null && (s.pinned || (!SuppressLive && s.frame >= Time.frameCount - 1));
                    if (!live)
                    {
                        if (s.mr != null)
                            s.mr.enabled = false;
                        continue;
                    }
                    try
                    {
                        EnsureObject(s);
                        if (s.mat.mainTexture != s.tex)
                            s.mat.mainTexture = s.tex;
                        if (s.pinned) { Apply(s, s.frozenNormal); s.mr.enabled = true; }
                        else s.mr.enabled = s.skew ? PlaceSkewed(s, main) : PlaceOnScreenRect(s, main);
                        if (s.mr.enabled)
                            a = Mathf.Max(a, s.alpha);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning("[ConversationMode] In-world portrait: " + ex.Message);
                        if (s.mr != null) s.mr.enabled = false;
                    }
                }
                compositeAlpha = a;
                renderedFrame = Time.frameCount;
                if (DiagEnabled)
                foreach (Slot s in slots.Values)
                    if (s.mr != null && s.mr.enabled)
                        Diag(ref diagPortrait, string.Format("portrait cam frame {0}: quad layer {1} order {2} v0 {3} v3 {4} eye {5} alpha {6:0.00} rt {7}x{8} {9} shader {10}",
                            Time.frameCount, s.go.layer, s.order, verts[0], verts[3], main.transform.position, compositeAlpha,
                            rt != null ? rt.width : 0, rt != null ? rt.height : 0, rt != null ? rt.format.ToString() : "-", s.mat.shader.name));
            }
            finally
            {
                if (posed)
                    owner.PopLevelPose(main);
            }
        }

        // v0.21.3: a layer that has not been drawn for a while (an old conversation's portrait, a slide-out
        // texture, a reaction overlay) is destroyed instead of being kept, and looped over, for the whole session.
        const int SlotIdleFrames = 900;
        static readonly List<object> staleKeys = new List<object>();

        static void PruneSlots()
        {
            if (Time.frameCount % 120 != 0)
                return;
            staleKeys.Clear();
            foreach (KeyValuePair<object, Slot> kv in slots)
                if (!kv.Value.pinned && Time.frameCount - kv.Value.frame > SlotIdleFrames)
                    staleKeys.Add(kv.Key);
            foreach (object k in staleKeys)
            {
                Slot s = slots[k];
                if (s.go != null) UnityEngine.Object.Destroy(s.go);
                if (s.mat != null) UnityEngine.Object.Destroy(s.mat);
                if (s.maskMat != null) UnityEngine.Object.Destroy(s.maskMat);
                if (s.mesh != null) UnityEngine.Object.Destroy(s.mesh);
                slots.Remove(k);
            }
        }

        // v0.27.0 (user, Stardew style): a quick sideways shake when the NPC thinks less of the player.
        static float shakeStart = -10f;
        const float ShakeTime = 0.4f, ShakeHz = 14f, ShakeWidth = 0.012f;   // amplitude: share of the view's width
        public static void Shake() { shakeStart = Time.realtimeSinceStartup; }

        static Vector3 ShakeOffset(Vector3 a, Vector3 b)
        {
            float t = Time.realtimeSinceStartup - shakeStart;
            if (t < 0f || t > ShakeTime) return Vector3.zero;
            Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            if (cam == null) return Vector3.zero;
            float d = Vector3.Distance(cam.transform.position, (a + b) * 0.5f);
            float viewWidth = 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect;
            float amp = viewWidth * ShakeWidth * (1f - t / ShakeTime);
            return cam.transform.right * amp * Mathf.Sin(t * ShakeHz * 2f * Mathf.PI);
        }

        static void Apply(Slot s, Vector3 normal)
        {
            if ((FreezeWorld || s.pinned) && s.frozenVerts != null)
            {
                for (int i = 0; i < 4; i++) verts[i] = s.frozenVerts[i];
                normal = s.frozenNormal;
            }
            else
            {
                if (s.frozenVerts == null) s.frozenVerts = new Vector3[4];
                for (int i = 0; i < 4; i++) s.frozenVerts[i] = verts[i];
                s.frozenNormal = normal;
            }
            for (int i = 0; i < 4; i++)
                normals[i] = normal;
            Vector3 shake = ShakeOffset(verts[0], verts[3]);   // v0.27.0: after the frozen copy, so it never sticks
            if (shake != Vector3.zero)
                for (int i = 0; i < 4; i++) verts[i] += shake;
            s.mesh.vertices = verts;
            s.mesh.normals = normals;
            if (s.mesh.vertexCount != 4 || s.mesh.GetIndexCount(0) != 6)
            {
                // v0.21.3: UVs, colours and triangles never change; set them once per mesh, not every frame.
                s.mesh.uv = uvs;
                s.mesh.colors = quadColors;
                s.mesh.triangles = tris;
            }
            s.mesh.RecalculateBounds();
        }

        static bool PlaceSkewed(Slot s, Camera cam)
        {
            if (SkewWorld == null)
                return false;
            Vector3 n = Facing(cam);
            // Slide: start fully below the bottom of the view (like the on-screen version), so nothing shows
            // while SlideDelay holds it.
            Vector3 drop = Vector3.zero;
            if (ConversationLayout.SlideFraction > 0f)
            {
                Vector3 top = SkewWorld(0.5f, 0f), centre = SkewWorld(0.5f, 0.5f);
                float need = SkewSlideDrop;
                Rect view = ConversationModeMain.ViewRect();
                Vector3 eye = cam.transform.position;
                Matrix4x4 inv = (ConversationModeMain.WithoutLook(cam.projectionMatrix) * cam.worldToCameraMatrix).inverse;
                Vector3 dir = RayDir(inv, view, new Vector2(view.center.x, view.yMax), eye);
                float denom = Vector3.Dot(dir, -n);
                if (denom > 1e-4f)
                {
                    float t = Vector3.Dot(centre - eye, -n) / denom;
                    if (t > 0f)
                        need = Mathf.Max(need, top.y - (eye + dir * t).y + 0.05f);
                }
                drop = Vector3.down * (ConversationLayout.SlideFraction * need);
            }
            Vector3 lift = n * (0.01f + 0.004f * s.order);
            verts[0] = SkewWorld(0f, 0f) + drop + lift;
            verts[1] = SkewWorld(1f, 0f) + drop + lift;
            verts[2] = SkewWorld(0f, 1f) + drop + lift;
            verts[3] = SkewWorld(1f, 1f) + drop + lift;
            Apply(s, BillboardNormal(n));
            return true;
        }


        // DFU billboards turn to -camera.forward (flattened) and carry the normal (up + facing), normalised;
        // the quad uses the same so Lambert lighting matches the sprite.
        static Vector3 Facing(Camera cam)
        {
            Vector3 f = -cam.transform.forward;
            f.y = 0f;
            return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.back;
        }
        static Vector3 BillboardNormal(Vector3 facing)
        {
            return (Vector3.up + facing).normalized;
        }

        static readonly Vector2[] rectCorners = new Vector2[4];

        static bool PlaceOnScreenRect(Slot s, Camera cam)
        {
            Rect view = ConversationModeMain.ViewRect();
            if (view.width < 1f || view.height < 1f)
                return false;
            // v0.56.2: placed from the view WITHOUT the portrait-look zoom, so the zoom magnifies the portrait
            // like the world behind it (before, the quad was re-fitted to the screen rect and never zoomed).
            Matrix4x4 inv = (ConversationModeMain.WithoutLook(cam.projectionMatrix) * cam.worldToCameraMatrix).inverse;
            Vector3 eye = cam.transform.position;

            // Plane facing the camera (billboard style: upright, turned toward the viewer) through the NPC.
            Vector3 n = Facing(cam);
            float npcDepth = Vector3.Dot(npcCentre - eye, -n);   // distance along -n from the eye to the NPC plane
            if (npcDepth <= cam.nearClipPlane * 2f)
                return false;

            float depth = npcDepth - (0.02f + 0.004f * s.order);   // just in front of the sprite's plane

            Vector3 planePoint = eye - n * depth;
            Vector2[] corners = rectCorners;
            corners[0] = new Vector2(s.rect.xMin, s.rect.yMin); corners[1] = new Vector2(s.rect.xMax, s.rect.yMin);
            corners[2] = new Vector2(s.rect.xMin, s.rect.yMax); corners[3] = new Vector2(s.rect.xMax, s.rect.yMax);
            if (s.rot != 0f)
            {
                // GUI space has y down, so a positive angle turns clockwise on screen
                float a = s.rot * Mathf.Deg2Rad, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                Vector2 c = s.rect.center;
                for (int i = 0; i < 4; i++)
                {
                    Vector2 d = corners[i] - c;
                    corners[i] = c + new Vector2(d.x * ca - d.y * sa, d.x * sa + d.y * ca);
                }
            }
            for (int i = 0; i < 4; i++)
            {
                Vector3 dir = RayDir(inv, view, corners[i], eye);
                float denom = Vector3.Dot(dir, -n);
                if (denom <= 1e-4f)
                    return false;
                float t = Vector3.Dot(planePoint - eye, -n) / denom;
                verts[i] = eye + dir * t;
            }
            Apply(s, BillboardNormal(n));
            return true;
        }

        // Direction from the eye through a GUI point (top-left origin, pixels) of the 3D view.
        static Vector3 RayDir(Matrix4x4 inv, Rect view, Vector2 g, Vector3 eye)
        {
            float x = 2f * (g.x - view.x) / view.width - 1f;
            float y = 1f - 2f * (g.y - view.y) / view.height;
            Vector3 far = inv.MultiplyPoint(new Vector3(x, y, 1f));
            Vector3 near = inv.MultiplyPoint(new Vector3(x, y, -1f));
            Vector3 d = far - near;
            return d.sqrMagnitude > 0f ? d.normalized : (far - eye).normalized;
        }
    }
}
