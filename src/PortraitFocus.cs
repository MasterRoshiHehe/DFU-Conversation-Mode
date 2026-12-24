// PortraitFocus: zoom to the portrait spot set in the Weeberfall Editor.
// Spec: DFU-Weeberfall-Dev-Tool docs/portrait-focus.md. An extra "PortraitFocus" key on an NPC Flat Replacer
// record holds an Upper and a Lower square (fractions of the in-game billboard). The camera is aimed at the square
// with an off-axis projection shift and the field of view is chosen so the square fills the screen height,
// which is where the full-height portrait sits. Without data the normal zoom is used.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using FullSerializer;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.Utility.ModSupport;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        struct FocusSpot { public float X, Y, Size; public int Angle; public bool HasSlide, SlideIn; public float SlideDelay; public int Anchor; public bool Follow; public int View; public float ViewAngle; }   // View: 0 Front, 1 Above, 2 Below, 3 Left, 4 Right   // Anchor: 0 none, 1 left, 2 right, 3 top, 4 bottom, 5 dynamic   // Angle: 0 None, 1 Skew, 2 Level

        class FocusRecord
        {
            public int Archive, Record, ReplaceArchive, ReplaceRecord, Portrait;
            public bool HasUpper, HasLower, SlideIn;
            public FocusSpot Upper, Lower;
            // v0.20.10: "PortraitTags" per Lower expression (Neutral/Happy/Angry): what the picture shows
            // (Breasts/Butt/Crotch) and the clothing state (Clothed/Bare/Covering/Exposed/Skimpy). Used for line variants.
            public Dictionary<string, string[]> TagLook;
            public Dictionary<string, string> TagCloth;
            public Dictionary<string, Dictionary<string, string>> TagPartCloth;   // v0.23.6: mood -> part -> state
        }

        List<FocusRecord> tagOnlyRecords = new List<FocusRecord>();
        // v0.78.0: "PortraitFocusCen" / "PortraitTagsCen" = the same keys for the record's censored portrait (Weeberfall
        // Censored look). Used only while censored and the portrait has a censored set; never mixed with the normal ones.
        List<FocusRecord> focusRecordsCen = new List<FocusRecord>();
        List<FocusRecord> tagOnlyRecordsCen = new List<FocusRecord>();

        // v0.54.0 (user 2026-12-18): our own extra NPCFR JSON key "NpcTags": ["Ohmes", ...] (NPCFR ignores it). Plain
        // words, read into the web as NpcTag:<word> (Ohmes-style Khajiit get the Nya voice, no full-cat looks lines...).
        class TagRecord { public int Archive, Record, ReplaceArchive, ReplaceRecord, Portrait; public List<string> Tags; }
        static readonly List<TagRecord> npcTagRecords = new List<TagRecord>();
        // v0.99.14 (censor step 3, the bard fix): sidecar "Look" / "LookCen" {"Role": "<word>"} per replacer. A Role overrides
        // the vanilla job: any Role turns the Bards guild group off, "Courtesan" makes the NPC count as Red Lantern for lines
        // (Web [Group:Lewd]). Web tag NpcRole:<word>. Kept apart from npcTagRecords so untagged NPCs match exactly as before.
        class RoleRecord { public int Archive, Record, ReplaceArchive, ReplaceRecord, Portrait; public string Role, RoleCen; }
        readonly List<RoleRecord> roleRecords = new List<RoleRecord>();
        // v0.99.29 (user 12-23 07:36-07:39 local, editor 0.7.46): the sidecar Activity / ActivityCen word lists and the
        // SecondPerson / SecondPersonCen partner (Male | Female). The Cen keys are for the censored look only (no fallback).
        class ActRecord { public int Archive, Record, ReplaceArchive, ReplaceRecord, Portrait; public List<string> Act, ActCen; public string Second, SecondCen; }
        readonly List<ActRecord> actRecords = new List<ActRecord>();
        // v0.99.17 (user 12-23 03:44 local): sidecar "BodyMask" / "BodyMaskCen" per replacer (BodyMask.cs has the format).
        // Raw fsData kept; each mask is decoded the first time a touch asks for it (Masks, per record).
        class MaskRecord
        {
            public int Archive, Record, ReplaceArchive, ReplaceRecord, Portrait;
            public Dictionary<string, fsData> Reg, Cen;
            public readonly Dictionary<string, BodyMask.Mask> Masks = new Dictionary<string, BodyMask.Mask>(StringComparer.Ordinal);
        }
        readonly List<MaskRecord> maskRecords = new List<MaskRecord>();

        List<FocusRecord> focusRecords;
        bool focusEnabled = true;
        bool npcSlideIn;   // PortraitFocus "SlideIn" of the current NPC's portrait (per part, top level as fallback)
        float npcSlideDelay;

        // ---------------- Angle: Skew / Level ----------------
        int focusAngle;
        Vector3 focusCentre, focusRight, focusUp = Vector3.up;
        const float SkewToLevelDistance = 0.5f;   // closer than this (horizontal, world units ~ metres) Skew becomes Level
        const float MaxSkewDegrees = 30f;   // steeper views tilt the square toward the camera (close up / looking down or up)
        float focusSide;
        int focusView;
        float focusViewAngle = 90f;   // Left/Right orbit in degrees (JSON "ViewAngle", 0-180)        // Viewpoint of the shown part (v0.12.9): 0 Front, 1 Above, 2 Below, 3 Left, 4 Right
        float focusFeetY;     // floor under the NPC (Below never puts the eye under it)

        // Skew: where a point of the portrait (u 0..1 left to right, v 0..1 top to bottom) lies on screen
        // (GUI coordinates) when the portrait is the spot square, upright and turned like the billboard.
        Vector2 SkewPoint(float u, float v)
        {
            Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            if (cam == null)
                return new Vector2(float.NaN, float.NaN);
            Vector3 w = focusCentre + focusRight * (u - 0.5f) * focusSide + focusUp * (0.5f - v) * focusSide;
            bool posed = PushLevelPose(cam);
            Vector3 p = cam.WorldToViewportPoint(w);
            if (posed)
                PopLevelPose(cam);
            if (p.z <= 0.01f)
                return new Vector2(float.NaN, float.NaN);
            Rect view = ViewRect();   // retro mode draws the 3D view into a pillarboxed area
            return new Vector2(view.x + p.x * view.width, view.y + (1f - p.y) * view.height);
        }

        Vector3 SkewWorldPoint(float u, float v)
        {
            return focusCentre + focusRight * (u - 0.5f) * focusSide + focusUp * (0.5f - v) * focusSide;
        }

        // Level: the camera is posed only for rendering (pre-cull .. post-render), so player look code and
        // saved games never see it.
        static bool cameraHooks;
        // Step back: when the player stands too close for the spot to fit the view, the camera is moved back
        // (render-only, like the Level pose) along the line to the NPC.
        Vector3 focusBack;   // world offset added to the camera position at full blend
        Camera posedCamera;
        Vector3 posedSavedPos;
        Quaternion posedSavedRot;

        void EnsureCameraHooks()
        {
            if (cameraHooks)
                return;
            cameraHooks = true;
            Camera.onPreCull += c =>
            {
                if (Instance == null)
                    return;
                if (!InWorldPortrait.IsPortraitCamera(c))
                    Instance.PushLevelPose(c);
                InWorldPortrait.PreCull(c, Instance);
            };
            Camera.onPostRender += c => { if (Instance != null) Instance.PopLevelPose(c); InWorldPortrait.PostRender(c); };
        }

        // v0.19.8: hit recoil (user: a slap kicks the view to a random side). Render-only like the Level pose:
        // the player's real aim never changes. Fast kick out, eased return.
        static float recoilStart = -10f, recoilYaw, recoilRoll, recoilPitch;
        const float RecoilOut = 0.05f, RecoilBack = 0.35f;

        public static void Recoil(bool punch)
        {
            float side = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            recoilYaw = side * (punch ? UnityEngine.Random.Range(9f, 14f) : UnityEngine.Random.Range(6f, 10f));
            recoilRoll = -side * (punch ? UnityEngine.Random.Range(3f, 6f) : UnityEngine.Random.Range(2f, 4f));
            recoilPitch = punch ? UnityEngine.Random.Range(-2f, 3f) : UnityEngine.Random.Range(-1f, 1.5f);
            recoilStart = Time.realtimeSinceStartup;
        }

        static float RecoilAmount()
        {
            float t = Time.realtimeSinceStartup - recoilStart;
            if (t < 0f || t > RecoilOut + RecoilBack) return 0f;
            if (t < RecoilOut) { float k = t / RecoilOut; return 1f - (1f - k) * (1f - k); }
            float b = (t - RecoilOut) / RecoilBack;
            return (1f - b) * (1f - b) * (1f - b);
        }

        // v0.23.5 (user: busted on a Lower portrait = view jumped up/right, then panned): the Lower spot is shown
        // Level (camera at the spot's height) and the Upper spot Upright (camera at eye height, yawed), so the pose
        // changed in one frame when "Eyes up here" switched spots. The pan now blends the rendered camera pose from
        // the last one shown (PoseFrom) to the new one, over the same smoothstep as the rest of the pan.
        Vector3 lastPoseOffset; Quaternion lastPoseRot = Quaternion.identity; bool lastPoseValid;
        bool poseBlendOn; Vector3 poseFromOffset; Quaternion poseFromRot; float poseBlendS = 1f;

        void BeginPoseBlend()
        {
            poseBlendOn = lastPoseValid;
            poseFromOffset = lastPoseOffset;
            poseFromRot = lastPoseRot;
            poseBlendS = 0f;
        }

        public bool PushLevelPose(Camera cam)
        {
            bool posed = PushLevelPoseCore(cam);
            if (cam != null && GameManager.Instance != null && cam == GameManager.Instance.MainCamera && (posed || posedCamera == null))
            {
                if (poseBlendOn && poseBlendS < 1f)
                {
                    if (!posed)
                    {
                        posedSavedPos = cam.transform.position;
                        posedSavedRot = cam.transform.rotation;
                        posedCamera = cam;
                        posed = true;
                    }
                    cam.transform.position = Vector3.Lerp(posedSavedPos + poseFromOffset, cam.transform.position, poseBlendS);
                    cam.transform.rotation = Quaternion.Slerp(poseFromRot, cam.transform.rotation, poseBlendS);
                }
                lastPoseOffset = posed ? cam.transform.position - posedSavedPos : Vector3.zero;
                lastPoseRot = cam.transform.rotation;
                lastPoseValid = true;
            }
            posed = AssPushView(cam, posed);   // v0.99.38 A.S.S.: the scene stage's view (AssView.cs), render-only like the recoil
            float r = RecoilAmount();
            if (r <= 0.0001f || cam == null || GameManager.Instance == null || cam != GameManager.Instance.MainCamera)
                return posed;
            if (!posed)
            {
                if (posedCamera != null) return false;
                posedSavedPos = cam.transform.position;
                posedSavedRot = cam.transform.rotation;
                posedCamera = cam;
            }
            cam.transform.rotation = cam.transform.rotation * Quaternion.Euler(recoilPitch * r, recoilYaw * r, recoilRoll * r);
            return true;
        }

        bool PushLevelPoseCore(Camera cam)
        {
            if (posedCamera != null || cam == null || !focusActive || focusBlend <= 0.001f)
                return false;
            if (focusAngle != 2 && focusAngle != 3 && focusBack == Vector3.zero)
                return false;
            if (GameManager.Instance == null || cam != GameManager.Instance.MainCamera)
                return false;
            Transform t = cam.transform;
            posedSavedPos = t.position;
            posedSavedRot = t.rotation;
            if (focusAngle == 3)
            {
                Vector3 at = posedSavedPos + focusBack;
                Vector3 fdir = focusCentre - at;
                fdir.y = 0f;
                if (fdir.sqrMagnitude < 1e-4f)
                    return false;
                t.position = posedSavedPos + focusBack * focusBlend;
                t.rotation = Quaternion.Slerp(posedSavedRot, Quaternion.LookRotation(fdir.normalized, Vector3.up), focusBlend);
                posedCamera = cam;
                FacePosedFlats(t.forward);
                return true;
            }
            if (focusAngle != 2)
            {
                t.position = posedSavedPos + focusBack * focusBlend;
                posedCamera = cam;
                return true;
            }
            if (focusView != 0)
            {
                Vector3 vpos = ViewpointPosition(posedSavedPos, focusBlend);
                Vector3 vdir = focusCentre - ViewpointPosition(posedSavedPos, 1f);
                if (vdir.sqrMagnitude < 1e-4f)
                    return false;
                t.position = vpos;
                t.rotation = Quaternion.Slerp(posedSavedRot, Quaternion.LookRotation(vdir.normalized, Vector3.up), focusBlend);
                posedCamera = cam;
                FacePosedFlats(t.forward);
                return true;
            }
            Vector3 target = posedSavedPos + focusBack + Vector3.up * (focusCentre.y - posedSavedPos.y);
            Vector3 dir = focusCentre - target;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f)
                return false;
            t.position = Vector3.Lerp(posedSavedPos, target, focusBlend);
            t.rotation = Quaternion.Slerp(posedSavedRot, Quaternion.LookRotation(dir.normalized, Vector3.up), focusBlend);
            posedCamera = cam;
            FacePosedFlats(t.forward);
            return true;
        }

        // Viewpoint (v0.12.9), render-only camera pose like Level, at blend 0..1 from the real eye position.
        //   Above: stays at eye height (at least a little above the spot) and pitches down at it, no crouch.
        //   Below: sinks below the spot (crouch, never under the floor) and tilts up at it.
        //   Left / Right: orbits around the spot on a circle (same horizontal distance), ViewAngle (JSON, 0-180, default 90) degrees to the
        //   player's left or right, at the spot's height, ending side-on to the NPC.
        Vector3 ViewpointPosition(Vector3 eye, float blend)
        {
            Vector3 start = eye + focusBack * blend;
            if (focusView == 1)
            {
                float y = Mathf.Max(eye.y, focusCentre.y + focusSide * 0.35f);
                return new Vector3(start.x, Mathf.Lerp(eye.y, y, blend), start.z);
            }
            if (focusView == 2)
            {
                float y = Mathf.Max(focusFeetY + 0.25f, focusCentre.y - focusSide * 0.25f);
                y = Mathf.Min(y, focusCentre.y - 0.05f);
                return new Vector3(start.x, Mathf.Lerp(eye.y, y, blend), start.z);
            }
            Vector3 off = eye + focusBack - focusCentre;
            off.y = 0f;
            float angle = (focusView == 3 ? focusViewAngle : -focusViewAngle) * blend;
            Vector3 p = focusCentre + Quaternion.Euler(0f, angle, 0f) * off;
            p.y = Mathf.Lerp(eye.y, focusCentre.y, blend);
            return p;
        }

        // v0.12.10: other flats (billboards, street people, enemies) face the camera from their own Update, which
        // sees the real camera, not the render-only pose. While the posed view renders they are turned to face it
        // the same way the game does (parallel to the view, FaceY flats also pitch), then put back afterwards so
        // the game state never changes. The NPC being talked to is left alone. Gathered once per conversation.
        struct PosedFlat { public Transform t; public Renderer r; public bool faceY; public Quaternion saved; }
        readonly List<PosedFlat> posedFlats = new List<PosedFlat>();
        bool posedFlatsTurned;
        int posedGatherTalk = -1, talkSerial; GameObject posedGatherNpc;
        const float PosedFlatRange = 80f;

        void GatherPosedFlats(Camera cam, GameObject talkNpc)
        {
            posedFlats.Clear();
            if (cam == null)
                return;
            Vector3 c = cam.transform.position;
            float r2 = PosedFlatRange * PosedFlatRange;
            Transform skip = talkNpc != null ? talkNpc.transform : null;
            foreach (Billboard b in SceneCache.Billboards())   // v0.77.0: built after transitions, not at talk open
                if (b != null) AddPosedFlat(b.transform, b.FaceY, c, r2, skip);
            foreach (MobileUnit m in UnityEngine.Object.FindObjectsOfType<MobileUnit>())
                AddPosedFlat(m.transform, false, c, r2, skip);
            foreach (MobilePersonAsset m in UnityEngine.Object.FindObjectsOfType<MobilePersonAsset>())
                AddPosedFlat(m.transform, false, c, r2, skip);
            Debug.Log(LogTag + "Posed view: " + posedFlats.Count + " other flats keep facing the camera.");
        }

        void AddPosedFlat(Transform t, bool faceY, Vector3 c, float r2, Transform skip)
        {
            if (t == null || (t.position - c).sqrMagnitude > r2)
                return;
            if (skip != null && (t == skip || t.IsChildOf(skip) || skip.IsChildOf(t)))
                return;
            posedFlats.Add(new PosedFlat { t = t, r = t.GetComponent<Renderer>(), faceY = faceY });
        }

        void FacePosedFlats(Vector3 forward)
        {
            if (posedFlats.Count == 0)
                return;
            for (int i = 0; i < posedFlats.Count; i++)
            {
                PosedFlat f = posedFlats[i];
                if (f.t == null)
                    continue;
                f.saved = f.t.rotation;
                posedFlats[i] = f;
                if (f.r != null && !f.r.enabled)
                    continue;
                Vector3 view = -new Vector3(forward.x, f.faceY ? forward.y : 0f, forward.z);
                if (view.sqrMagnitude > 1e-6f)
                    f.t.LookAt(f.t.position + view);
            }
            posedFlatsTurned = true;
        }

        void RestorePosedFlats()
        {
            if (!posedFlatsTurned)
                return;
            posedFlatsTurned = false;
            foreach (PosedFlat f in posedFlats)
                if (f.t != null)
                    f.t.rotation = f.saved;
        }

        public void PopLevelPose(Camera cam)
        {
            if (posedCamera == null || cam != posedCamera)
                return;
            posedCamera.transform.position = posedSavedPos;
            posedCamera.transform.rotation = posedSavedRot;
            posedCamera = null;
            RestorePosedFlats();
        }

        // Projection shift toward the focus spot, as tangent ratios (camera-space x/depth, y/depth).
        bool focusActive;
        float focusTx, focusTy;
        float focusExtraM12, focusExtraM02;
        float focusBlend;

        // ---------------- Loading ----------------
        void LoadFocusRecords()
        {
            focusRecords = new List<FocusRecord>();
            tagOnlyRecords.Clear();
            focusRecordsCen.Clear();
            tagOnlyRecordsCen.Clear();
            npcTagRecords.Clear();   // v0.60.9 (audit): a reload duplicated them
            roleRecords.Clear();     // v0.99.14
            actRecords.Clear();      // v0.99.29
            assRecords.Clear();      // v0.99.38 A.S.S. scene links
            maskRecords.Clear();     // v0.99.17
            borrowedLower.Clear();   // v0.99.14
            MouthOverlay.Clear();
            int files = 0;
            try
            {
                string dir = Path.Combine(Application.streamingAssetsPath, "FlatReplacements");
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir, "*.json"))
                    {
                        string json = NpcSidecar.Merge(Path.GetFileName(f), File.ReadAllText(f));   // v0.99.11 sidecar (ConversationMode)
                        ParseFocusJson(json);
                        MouthOverlay.Parse(json);
                        files++;
                    }
                }
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "PortraitFocus: loose files: " + ex.Message); }

            try
            {
                if (ModManager.Instance != null)
                {
                    foreach (Mod m in ModManager.Instance.GetAllMods())
                    {
                        if (m == null || !m.Enabled || m.ModInfo == null || m.ModInfo.Files == null)
                            continue;
                        foreach (string path in m.ModInfo.Files)
                        {
                            string p = path.Replace('\\', '/');
                            if (!p.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                                || p.IndexOf("/FlatReplacements/", StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                            TextAsset ta = m.GetAsset<TextAsset>(Path.GetFileName(p));
                            if (ta == null)
                                continue;
                            string json = NpcSidecar.Merge(Path.GetFileName(p), ta.text);   // v0.99.11 sidecar
                            ParseFocusJson(json);
                            MouthOverlay.Parse(json);
                            files++;
                        }
                    }
                }
            }
            catch (Exception ex) { Debug.LogWarning(LogTag + "PortraitFocus: mod files: " + ex.Message); }

            Debug.Log(LogTag + "PortraitFocus: " + focusRecords.Count + " NPC record(s) with portrait spots in " + files + " NPCFR file(s); " + MouthOverlay.Count + " portrait(s) with a lip-sync mouth." + (NpcSidecar.Files > 0 ? " Sidecar files: " + NpcSidecar.Files + " (" + NpcSidecar.Records + " record(s))." : ""));
        }

        void ParseFocusJson(string text)
        {
            ParseFocusJsonKeys(text, "");
            if (!string.IsNullOrEmpty(text) && text.IndexOf("Cen\"", StringComparison.Ordinal) >= 0)
                ParseFocusJsonKeys(text, "Cen");   // v0.78.0 censored portrait keys
        }

        // suffix "" = PortraitFocus / PortraitTags (+ NpcTags), "Cen" = PortraitFocusCen / PortraitTagsCen.
        void ParseFocusJsonKeys(string text, string suffix)
        {
            bool cen = suffix.Length > 0;
            List<FocusRecord> intoFocus = cen ? focusRecordsCen : focusRecords, intoTags = cen ? tagOnlyRecordsCen : tagOnlyRecords;
            if (string.IsNullOrEmpty(text) || (text.IndexOf("PortraitFocus", StringComparison.Ordinal) < 0 && text.IndexOf("PortraitTags", StringComparison.Ordinal) < 0
                && text.IndexOf("NpcTags", StringComparison.Ordinal) < 0 && text.IndexOf("\"Look", StringComparison.Ordinal) < 0
                && text.IndexOf("\"BodyMask", StringComparison.Ordinal) < 0
                && text.IndexOf("\"Activity", StringComparison.Ordinal) < 0 && text.IndexOf("\"SecondPerson", StringComparison.Ordinal) < 0
                && text.IndexOf("\"ASS", StringComparison.Ordinal) < 0))   // v0.99.37: a file with only Activity keys was skipped (found by the A.S.S. builder)
                return;
            if (text[0] == '﻿')
                text = text.Substring(1);
            fsData data;
            if (fsJsonParser.Parse(text, out data).Failed || data == null || !data.IsList)
                return;
            foreach (fsData item in data.AsList)
            {
                if (item == null || !item.IsDictionary)
                    continue;
                var d = item.AsDictionary;
                fsData npcTags;
                if (!cen && d.TryGetValue("NpcTags", out npcTags) && npcTags != null && npcTags.IsList)
                {
                    var list = new List<string>();
                    foreach (fsData t in npcTags.AsList)
                        if (t != null && t.IsString && !string.IsNullOrEmpty(t.AsString.Trim())) list.Add(t.AsString.Trim());
                    if (list.Count > 0)
                        npcTagRecords.Add(new TagRecord
                        {
                            Archive = JsonInt(d, "TextureArchive"), Record = JsonInt(d, "TextureRecord"),
                            ReplaceArchive = JsonInt(d, "ReplaceTextureArchive"), ReplaceRecord = JsonInt(d, "ReplaceTextureRecord"),
                            Portrait = JsonInt(d, "FlatPortrait"), Tags = list,
                        });
                }
                if (!cen)
                {
                    AssReadRecord(d);   // v0.99.38 A.S.S.: scene names linked to this record (ASS / ASSCen)
                    string role = LookRole(d, "Look"), roleCen = LookRole(d, "LookCen");   // v0.99.14
                    if (role != null || roleCen != null)
                        roleRecords.Add(new RoleRecord
                        {
                            Archive = JsonInt(d, "TextureArchive"), Record = JsonInt(d, "TextureRecord"),
                            ReplaceArchive = JsonInt(d, "ReplaceTextureArchive"), ReplaceRecord = JsonInt(d, "ReplaceTextureRecord"),
                            Portrait = JsonInt(d, "FlatPortrait"), Role = role, RoleCen = roleCen,
                        });
                    List<string> act = ActivityWords(d, "Activity"), actCen = ActivityWords(d, "ActivityCen");   // v0.99.29
                    string sec = PartnerWord(d, "SecondPerson"), secCen = PartnerWord(d, "SecondPersonCen");
                    if (act != null || actCen != null || sec != null || secCen != null)
                        actRecords.Add(new ActRecord
                        {
                            Archive = JsonInt(d, "TextureArchive"), Record = JsonInt(d, "TextureRecord"),
                            ReplaceArchive = JsonInt(d, "ReplaceTextureArchive"), ReplaceRecord = JsonInt(d, "ReplaceTextureRecord"),
                            Portrait = JsonInt(d, "FlatPortrait"), Act = act, ActCen = actCen, Second = sec, SecondCen = secCen,
                        });
                    fsData bm, bmCen;   // v0.99.17 body masks
                    bool hasBm = d.TryGetValue("BodyMask", out bm) && bm != null && bm.IsDictionary;
                    bool hasBmCen = d.TryGetValue("BodyMaskCen", out bmCen) && bmCen != null && bmCen.IsDictionary;
                    if (hasBm || hasBmCen)
                        maskRecords.Add(new MaskRecord
                        {
                            Archive = JsonInt(d, "TextureArchive"), Record = JsonInt(d, "TextureRecord"),
                            ReplaceArchive = JsonInt(d, "ReplaceTextureArchive"), ReplaceRecord = JsonInt(d, "ReplaceTextureRecord"),
                            Portrait = JsonInt(d, "FlatPortrait"), Reg = hasBm ? bm.AsDictionary : null, Cen = hasBmCen ? bmCen.AsDictionary : null,
                        });
                }
                fsData focus;
                bool hasFocus = d.TryGetValue("PortraitFocus" + suffix, out focus) && focus != null && focus.IsDictionary;
                fsData tags;
                bool hasTags = d.TryGetValue("PortraitTags" + suffix, out tags) && tags != null && tags.IsDictionary;
                if (!hasFocus && !hasTags)
                    continue;
                var rec = new FocusRecord
                {
                    Archive = JsonInt(d, "TextureArchive"),
                    Record = JsonInt(d, "TextureRecord"),
                    ReplaceArchive = JsonInt(d, "ReplaceTextureArchive"),
                    ReplaceRecord = JsonInt(d, "ReplaceTextureRecord"),
                    Portrait = JsonInt(d, "FlatPortrait"),
                };
                if (hasTags)
                    ParseTags(rec, tags.AsDictionary);
                if (!hasFocus)
                {
                    if (rec.TagLook != null) intoTags.Add(rec);
                    continue;
                }
                rec.HasUpper = JsonSpot(focus.AsDictionary, "Upper", out rec.Upper);
                rec.HasLower = JsonSpot(focus.AsDictionary, "Lower", out rec.Lower);
                fsData slide;
                if (focus.AsDictionary.TryGetValue("SlideIn", out slide) && slide != null && slide.IsBool)
                    rec.SlideIn = slide.AsBool;
                if (rec.HasUpper || rec.HasLower || rec.SlideIn)
                    intoFocus.Add(rec);
                else if (rec.TagLook != null)
                    intoTags.Add(rec);
            }
        }

        static void ParseTags(FocusRecord rec, Dictionary<string, fsData> tags)
        {
            foreach (var kv in tags)
            {
                if (kv.Value == null || !kv.Value.IsDictionary) continue;
                string mood = kv.Key.Trim();
                var d = kv.Value.AsDictionary;
                List<string> look = new List<string>();
                fsData show;
                if (d.TryGetValue("Show", out show) && show != null && show.IsList)
                    foreach (fsData s in show.AsList)
                        if (s != null && s.IsString && s.AsString.Trim().Length > 0) look.Add(s.AsString.Trim());
                string cloth = null;
                Dictionary<string, string> parts = null;
                fsData c;
                if (d.TryGetValue("Clothing", out c) && c != null && c.IsString)
                    cloth = ClothState(c.AsString);   // old files: one state for the whole portrait
                else if (c != null && c.IsDictionary)
                {
                    // v0.23.6 (user): a state per part, "Clothing": { "Breasts": "Exposed", "Butt": "Clothed", "Crotch": "Covering" }
                    foreach (KeyValuePair<string, fsData> pc in c.AsDictionary)
                    {
                        string part = PartName(pc.Key);
                        string st = pc.Value != null && pc.Value.IsString ? ClothState(pc.Value.AsString) : null;
                        if (part == null || st == null) continue;
                        if (parts == null) parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        parts[part] = st;
                    }
                    if (parts != null)
                    {
                        // the whole-portrait state (old Cloth:<State> sections) = the first shown part that has one
                        foreach (string l in look) { string ps; if (parts.TryGetValue(l, out ps)) { cloth = ps; break; } }
                        if (cloth == null) foreach (string ps in parts.Values) { cloth = ps; break; }
                    }
                }
                if (look.Count == 0 && cloth == null) continue;
                if (rec.TagLook == null) { rec.TagLook = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase); rec.TagCloth = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
                rec.TagLook[mood] = look.ToArray();
                if (cloth != null) rec.TagCloth[mood] = cloth;
                if (parts != null)
                {
                    if (rec.TagPartCloth == null) rec.TagPartCloth = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                    rec.TagPartCloth[mood] = parts;
                }
            }
        }

        // v0.20.10: line variants for the Lower portrait on screen (or the last one shown in this conversation):
        // "Cloth:<Clothed|Bare|Covering|Exposed|Skimpy>" then "Look:<Breasts|Butt|Crotch|Multi>".
        List<string> lastLowerTags;
        public List<string> LowerTagVariants()
        {
            if (CMTest.Sandbox && CMTest.FakeLowerTags != null) return new List<string>(CMTest.FakeLowerTags);   // v0.77.13 CM Auto Test
            try
            {
                Texture tex = activeWindow != null ? WindowPortraitTex(activeWindow) : null;
                string n = tex != null ? PortraitName(tex) ?? "" : "";
                if (n.IndexOf("_Low", StringComparison.Ordinal) < 0)
                    return lastLowerTags;
                string mood = n.IndexOf("_Hap", StringComparison.Ordinal) >= 0 ? "Happy" : n.IndexOf("_Ang", StringComparison.Ordinal) >= 0 ? "Angry" : "Neutral";
                List<string> v = TagsForMood(mood);
                lastLowerTags = v;
                return v;
            }
            catch { return lastLowerTags; }
        }

        // v0.99.5: the CURRENT NPC's tag record (PortraitTags), as TagsForMood always found it (split out for the touch part).
        FocusRecord TagRecordNow()
        {
            TalkManager tm = TalkManager.Instance;
            StaticNPC npc = tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static ? tm.StaticNPC : null;
            FocusRecord r = FindFocusRecord(npc);
            if (r == null || r.TagLook == null)
            {
                r = null;
                if (npc != null)
                {
                    int archive = npc.Data.billboardArchiveIndex, record = npc.Data.billboardRecordIndex, portrait = CurrentPortraitId();
                    foreach (FocusRecord t in (CensorBridge.IsCensoredPortrait(portrait) ? tagOnlyRecordsCen : tagOnlyRecords))
                    {
                        bool texMatch = (t.Archive == archive && t.Record == record) || (t.ReplaceArchive == archive && t.ReplaceRecord == record);
                        if (portrait >= 0 && t.Portrait == portrait) { r = t; break; }
                        if (texMatch && r == null) r = t;
                    }
                }
            }
            return r;
        }

        // v0.99.5 touch: the parts (Breasts / Butt / Crotch) the CURRENT NPC's Lower portrait shows for a mood, from its
        // PortraitTags. CM Auto Test: the fake Lower tags ("Look:<Part>", "Cloth:<Part>:<State>").
        internal List<string> LowerLookParts(string mood)
        {
            var parts = new List<string>();
            try
            {
                if (CMTest.Sandbox && CMTest.FakeLowerTags != null)
                {
                    foreach (string t in CMTest.FakeLowerTags)
                    {
                        string[] a = (t ?? "").Split(':');
                        string p = a.Length >= 2 && (a[0] == "Look" || a[0] == "Cloth") ? PartName(a[1]) : null;
                        if (p != null && !parts.Contains(p)) parts.Add(p);
                    }
                    return parts;
                }
                FocusRecord r = TagRecordNow();
                string[] look;
                if (r != null && r.TagLook != null && r.TagLook.TryGetValue(mood ?? "Neutral", out look))
                    foreach (string l in look) { string p = PartName(l) ?? l; if (!parts.Contains(p)) parts.Add(p); }
            }
            catch { }
            return parts;
        }

        // v0.99.5 touch: the mood of the Lower portrait on screen (Neutral / Happy / Angry), null = the Upper is shown
        internal string LowerMoodNow()
        {
            try
            {
                Texture tex = activeWindow != null ? WindowPortraitTex(activeWindow) : null;
                string n = tex != null ? PortraitName(tex) ?? "" : "";
                if (n.IndexOf("_Low", StringComparison.Ordinal) < 0) return null;
                return n.IndexOf("_Hap", StringComparison.Ordinal) >= 0 ? "Happy" : n.IndexOf("_Ang", StringComparison.Ordinal) >= 0 ? "Angry" : "Neutral";
            }
            catch { return null; }
        }

        // v0.84.0 (peek request): the tag lookup of LowerTagVariants for any mood of the CURRENT NPC's Lower portrait,
        // whether or not the Lower is on screen ("Neutral" = the row wording of the peek request).
        List<string> TagsForMood(string mood)
        {
            FocusRecord r = TagRecordNow();
            List<string> v = new List<string>();
            if (r != null && r.TagLook != null)
            {
                string cloth;
                string[] look;
                // v0.23.6: per part first, "Cloth:<Part>:<State>" for each shown part that has a state
                // (several parts: in the order the editor lists them), then the whole-portrait "Cloth:<State>".
                Dictionary<string, string> parts;
                if (r.TagPartCloth != null && r.TagPartCloth.TryGetValue(mood, out parts) && r.TagLook.TryGetValue(mood, out look))
                    foreach (string part in look)
                    {
                        string st;
                        if (parts.TryGetValue(part, out st)) v.Add("Cloth:" + (PartName(part) ?? part) + ":" + st);
                    }
                if (r.TagCloth.TryGetValue(mood, out cloth)) v.Add("Cloth:" + cloth);
                if (r.TagLook.TryGetValue(mood, out look) && look.Length > 0)
                    v.Add("Look:" + (look.Length > 1 ? "Multi" : look[0]));
            }
            return v;
        }

        // v0.92.0 (Lower pose skin rule): does this mood's Lower art show skin ([List:LewdCloth] clothing, whole or per part)?
        internal bool LowerSkin(string mood, SocialContext c)
        {
            try
            {
                List<string> tags = CMTest.Sandbox && CMTest.FakeLowerTags != null ? new List<string>(CMTest.FakeLowerTags) : TagsForMood(mood);
                foreach (string t in tags) if (IsLewdCloth(t, c)) return true;
            }
            catch { }
            return false;
        }

        internal List<string> NeutralLowerTags()
        {
            if (CMTest.Sandbox && CMTest.FakeLowerTags != null) return new List<string>(CMTest.FakeLowerTags);
            try { return TagsForMood("Neutral"); } catch { return new List<string>(); }
        }

        // Clothing values, any capitalisation. Exposed (v0.23.4) = dressed, but revealing. Skimpy (v0.78.2) see below.
        static string ClothState(string raw)
        {
            string a = (raw ?? "").Trim().ToLowerInvariant();
            return a == "clothed" ? "Clothed" : (a == "not clothed" || a == "notclothed" || a == "bare" || a == "naked") ? "Bare"
                 : a == "covering" ? "Covering" : a == "exposed" ? "Exposed" : a == "skimpy" ? "Skimpy" : null;
        }

        // v0.78.2 (user): Skimpy = a deliberately provocative, barely-covering outfit (a little areola or underboob on
        // show by design); Exposed = deliberately exposing. Which states open the lewd keys (ArchLewd, TagsLewd) is
        // Web.txt [List:LewdCloth]; built-in Exposed, Bare, Skimpy.
        static readonly List<string> LewdClothBuiltIn = new List<string> { "Exposed", "Bare", "Skimpy" };
        public static bool IsLewdCloth(string variant, SocialContext c)
        {
            if (variant == null || !variant.StartsWith("Cloth:", StringComparison.OrdinalIgnoreCase)) return false;
            string st = variant.Substring(variant.LastIndexOf(':') + 1);
            foreach (string s in Web.List("LewdCloth", c, LewdClothBuiltIn))
                if (string.Equals(s, st, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // v0.78.2 self-test: clothing words read, Skimpy kept apart from Exposed, lewd states as the built-in list.
        public static string ClothTestRun()
        {
            var fails = new List<string>();
            if (ClothState(" Skimpy ") != "Skimpy") fails.Add("'Skimpy' not read");
            if (ClothState("exposed") != "Exposed") fails.Add("'exposed' not read");
            if (ClothState("not clothed") != "Bare") fails.Add("'not clothed' not read as Bare");
            if (ClothState("skimpy") == "Exposed") fails.Add("Skimpy merged into Exposed");
            foreach (string s in LewdClothBuiltIn)
                if (!IsLewdCloth("Cloth:Breasts:" + s, null)) fails.Add("Cloth:Breasts:" + s + " does not open lewd keys");
            if (IsLewdCloth("Cloth:Clothed", null) || IsLewdCloth("Cloth:Covering", null)) fails.Add("Clothed/Covering open lewd keys");
            if (IsLewdCloth("Look:Breasts", null)) fails.Add("Look: tag counted as clothing");
            return fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails.ToArray());
        }

        static string PartName(string raw)
        {
            string a = (raw ?? "").Trim().ToLowerInvariant();
            return a == "breasts" ? "Breasts" : a == "butt" ? "Butt" : a == "crotch" ? "Crotch" : null;
        }

        // v0.99.14: "Look": {"Role": "Courtesan"} -> "Courtesan" (one word: letters/digits only; anything else = no Role).
        static string LookRole(Dictionary<string, fsData> d, string key)
        {
            fsData look, role;
            if (!d.TryGetValue(key, out look) || look == null || !look.IsDictionary) return null;
            if (!look.AsDictionary.TryGetValue("Role", out role) || role == null || !role.IsString) return null;
            string r = role.AsString.Trim();
            if (r.Length == 0 || r.Length > 32) return null;
            foreach (char ch in r) if (!char.IsLetterOrDigit(ch)) return null;
            return char.ToUpperInvariant(r[0]) + r.Substring(1).ToLowerInvariant();   // "courtesan" -> "Courtesan"
        }

        // v0.99.29 Activity words: a list (editor 0.7.46) or one string (0.7.45; also split on , ; | / +). Old 0.7.45 words
        // OralMale/OralFemale -> PleasureOral, IntercourseMale/IntercourseFemale -> Intercourse. Unknown words are dropped.
        internal static readonly string[] ActivityAll = { "Standing", "Sitting", "Dancing", "BentOver", "PleasuringSelf", "PleasureOral", "PleasureHands", "Intercourse" };
        internal static readonly string[] ActivityLewd = { "PleasuringSelf", "PleasureOral", "PleasureHands", "Intercourse" };
        static List<string> ActivityWords(Dictionary<string, fsData> d, string key)
        {
            fsData a;
            if (!d.TryGetValue(key, out a) || a == null) return null;
            var raw = new List<string>();
            if (a.IsList) { foreach (fsData x in a.AsList) if (x != null && x.IsString) raw.Add(x.AsString); }
            else if (a.IsString) raw.AddRange(a.AsString.Split(',', ';', '|', '/', '+'));
            var outp = new List<string>();
            foreach (string r0 in raw)
            {
                string r = (r0 ?? "").Trim().Replace(" ", "");
                if (r.Equals("OralMale", StringComparison.OrdinalIgnoreCase) || r.Equals("OralFemale", StringComparison.OrdinalIgnoreCase)) r = "PleasureOral";
                if (r.Equals("IntercourseMale", StringComparison.OrdinalIgnoreCase) || r.Equals("IntercourseFemale", StringComparison.OrdinalIgnoreCase)) r = "Intercourse";
                foreach (string w in ActivityAll)
                    if (string.Equals(w, r, StringComparison.OrdinalIgnoreCase) && !outp.Contains(w)) outp.Add(w);
            }
            return outp.Count > 0 ? outp : null;
        }
        static string PartnerWord(Dictionary<string, fsData> d, string key)
        {
            fsData a;
            if (!d.TryGetValue(key, out a) || a == null || !a.IsString) return null;
            string s = a.AsString.Trim();
            return s.Equals("Male", StringComparison.OrdinalIgnoreCase) ? "Male" : s.Equals("Female", StringComparison.OrdinalIgnoreCase) ? "Female" : null;
        }

        // v0.99.29: the Activity words + SecondPerson of a static NPC's replacer, matched like NpcRoleFor; the censored look
        // reads only ActivityCen / SecondPersonCen. Children: the caller drops the lewd words (SocialContext.SetActivity).
        internal List<string> NpcActivityFor(StaticNPC npc, out string second)
        {
            second = null;
            if (focusRecords == null)
                LoadFocusRecords();
            if (npc == null || actRecords.Count == 0)
                return null;
            int archive = npc.Data.billboardArchiveIndex, record = npc.Data.billboardRecordIndex;
            int portrait = BillboardPortrait(npc);
            TalkManager tm = TalkManager.Instance;
            bool talking = tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC == npc;
            if (portrait < 0 && talking) portrait = CurrentPortraitId();
            ActRecord byTexture = null, byPortrait = null, best = null;
            foreach (ActRecord r in actRecords)
            {
                bool tex = (r.Archive == archive && r.Record == record) || (r.ReplaceArchive == archive && r.ReplaceRecord == record);
                bool por = portrait >= 0 && r.Portrait == portrait;
                if (tex && por) { best = r; break; }
                if (tex && byTexture == null) byTexture = r;
                if (por && byPortrait == null) byPortrait = r;
            }
            best = best ?? byPortrait ?? byTexture;
            if (best == null) return null;
            bool cen = CensorBridge.On ? CensorBridge.IsCensoredPortrait(portrait) : (talking && portrait >= 0 && CensorBridge.TalkPortrait == portrait);
            second = cen ? best.SecondCen : best.Second;
            return cen ? best.ActCen : best.Act;
        }
        internal int ActivityRecordCount { get { return actRecords.Count; } }

        static int JsonInt(Dictionary<string, fsData> d, string key)
        {
            fsData v;
            if (!d.TryGetValue(key, out v) || v == null) return -1;
            if (v.IsInt64) return (int)v.AsInt64;
            if (v.IsDouble) return (int)v.AsDouble;
            int i;
            if (v.IsString && int.TryParse(v.AsString, out i)) return i;
            return -1;
        }

        static bool JsonFloat(Dictionary<string, fsData> d, string key, out float f)
        {
            f = 0f;
            fsData v;
            if (!d.TryGetValue(key, out v) || v == null) return false;
            if (v.IsDouble) { f = (float)v.AsDouble; return true; }
            if (v.IsInt64) { f = v.AsInt64; return true; }
            return false;
        }

        static bool JsonSpot(Dictionary<string, fsData> focus, string key, out FocusSpot spot)
        {
            spot = new FocusSpot();
            fsData v;
            if (!focus.TryGetValue(key, out v) || v == null || !v.IsDictionary)
                return false;
            var d = v.AsDictionary;
            fsData angle;
            if (d.TryGetValue("Angle", out angle) && angle != null && angle.IsString)
            {
                string a = angle.AsString.Trim().ToLowerInvariant();
                spot.Angle = a == "skew" ? 1 : a == "level" ? 2 : 0;
            }
            fsData anchor;
            if (d.TryGetValue("Anchor", out anchor) && anchor != null && anchor.IsString)
            {
                string a = anchor.AsString.Trim().ToLowerInvariant();
                // "DynamicFollow" (old JSONs) now reads as plain Dynamic: cursor-follow was removed in v0.56.1.
                spot.Follow = a == "dynamicfollow" || a == "dynamic follow" || a == "follow";
                spot.Anchor = a == "left" ? 1 : a == "right" ? 2 : (a == "top" || a == "up") ? 3 : (a == "bottom" || a == "down") ? 4 : (a == "dynamic" || spot.Follow) ? 5 : 0;
            }
            fsData viewpoint;
            if (d.TryGetValue("Viewpoint", out viewpoint) && viewpoint != null && viewpoint.IsString)
            {
                string a = viewpoint.AsString.Trim().ToLowerInvariant();
                spot.View = a == "above" ? 1 : a == "below" ? 2 : a == "left" ? 3 : a == "right" ? 4 : 0;
            }
            // v0.16.2: how far the Left/Right viewpoint circles around the NPC, 0-180 degrees (old JSONs: 90).
            float viewAngle;
            spot.ViewAngle = JsonFloat(d, "ViewAngle", out viewAngle) ? Mathf.Clamp(viewAngle, 0f, 180f) : 90f;
            fsData slide;
            if (d.TryGetValue("SlideIn", out slide) && slide != null && slide.IsBool)
            {
                spot.HasSlide = true;
                spot.SlideIn = slide.AsBool;
            }
            float delay;
            if (JsonFloat(d, "SlideDelay", out delay))
                spot.SlideDelay = Mathf.Clamp(delay, 0f, 60f);
            return JsonFloat(d, "X", out spot.X) && JsonFloat(d, "Y", out spot.Y) && JsonFloat(d, "Size", out spot.Size)
                && spot.Size > 0.001f;
        }

        // ---------------- Matching ----------------
        int CurrentPortraitId()
        {
            // DynamicPortraits stores the record id that was passed to SetNPCPortrait (NPCFR's FlatPortrait).
            try
            {
                Type t = FindType("DynamicPortraits.DynamicPortraitsMain") ?? FindType("DynamicPortraitsMain");
                if (t == null) return -1;
                PropertyInfo ip = t.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object inst = ip != null ? ip.GetValue(null, null) : null;
                if (inst == null) return -1;
                FieldInfo f = t.GetField("currentRecordId", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return f != null ? (int)f.GetValue(inst) : -1;
            }
            catch { return -1; }
        }

        static bool DpLowerMode()
        {
            try
            {
                Type t = FindType("DynamicPortraits.DynamicPortraitsMain") ?? FindType("DynamicPortraitsMain");
                if (t == null) return false;
                FieldInfo f = t.GetField("isLowerMode", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                return f != null && (bool)f.GetValue(null);
            }
            catch { return false; }
        }

        static readonly Dictionary<string, Type> typeCache = new Dictionary<string, Type>();
        static Type FindType(string name)
        {
            Type cached;
            if (typeCache.TryGetValue(name, out cached))
                return cached;
            Type found = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    found = a.GetType(name, false);
                    if (found == null && name.IndexOf('.') < 0)
                    {
                        foreach (Type t in a.GetTypes())
                            if (t.Name == name) { found = t; break; }
                    }
                }
                catch { }
                if (found != null) break;
            }
            typeCache[name] = found;
            return found;
        }

        // ---- Click areas (v0.13.0: owned by Dynamic Portraits 1.2.0+) ----
        // Dynamic Portraits works out where the activation click hit the NPC's sprite and whether it was inside the
        // editor's Lower square (that decides its Lower/Upper portrait). This mod only reads the result (for the
        // Dynamic anchor) and passes the NPC > ClickLower setting on. Without DP 1.2.0 there is no click data:
        // Dynamic anchors centre the portrait instead.
        public static bool ClickLowerEnabled = true;   // setting NPC > ClickLower, handed to DP
        public static float? ClickV;   // where the click hit the billboard, 0 = top (for the Dynamic anchor)
        public static float ClickU, ClickHW = 1f;   // horizontal click point (0 = left) and billboard height / width

        static FieldInfo dpClickEnabled, dpHasClick, dpClickU, dpClickV, dpClickHW;
        static bool dpClickSearched, dpClickWarned;
        static float dpClickNextSearch;

        static bool FindDpClickApi()
        {
            if (dpHasClick != null)
                return true;
            if (dpClickSearched && Time.realtimeSinceStartup < dpClickNextSearch)
                return false;
            dpClickSearched = true;
            dpClickNextSearch = Time.realtimeSinceStartup + 10f;
            typeCache.Remove("DynamicPortraits.DynamicPortraitsMain");
            Type t = FindType("DynamicPortraits.DynamicPortraitsMain");
            if (t == null)
                return false;
            const BindingFlags F = BindingFlags.Static | BindingFlags.Public;
            dpClickEnabled = t.GetField("ClickLowerEnabled", F);
            dpClickU = t.GetField("ClickU", F);
            dpClickV = t.GetField("ClickV", F);
            dpClickHW = t.GetField("ClickHW", F);
            FieldInfo has = t.GetField("HasClick", F);
            if (has == null || dpClickU == null || dpClickV == null || dpClickHW == null)
            {
                if (!dpClickWarned)
                {
                    dpClickWarned = true;
                    Debug.LogWarning(LogTag + "Dynamic Portraits is older than 1.2.0: no click areas (Lower square click, Dynamic anchor click). Update Dynamic Portraits.");
                }
                dpClickNextSearch = float.MaxValue;
                return false;
            }
            dpHasClick = has;
            Debug.Log(LogTag + "Using Dynamic Portraits' click areas.");
            return true;
        }

        // Hands the ClickLower setting to DP (before the activation is processed).
        static float nextDpClickSync;
        public static void SyncDpClickSetting()
        {
            try
            {
                // v0.39.9: checked once a second, not every frame (reflection + boxing on every frame outside talks).
                if (Time.unscaledTime < nextDpClickSync) return;
                nextDpClickSync = Time.unscaledTime + 1f;
                if (FindDpClickApi() && dpClickEnabled != null && (bool)dpClickEnabled.GetValue(null) != ClickLowerEnabled)
                    dpClickEnabled.SetValue(null, ClickLowerEnabled);
            }
            catch { }
        }

        // Reads DP's click for this conversation (called when the zoom starts, after DP has handled the click).
        static void ReadDpClick()
        {
            ClickV = null;
            try
            {
                if (!FindDpClickApi() || !(bool)dpHasClick.GetValue(null))
                    return;
                ClickU = (float)dpClickU.GetValue(null);
                ClickV = (float)dpClickV.GetValue(null);
                ClickHW = (float)dpClickHW.GetValue(null);
            }
            catch { ClickV = null; }
        }

        // Dynamic anchor (v0.12.5): the portrait is zoomed past "Fill screen" (square side = screen width x
        // DynamicZoom), so it overflows on every side, and placed so the point clicked inside the part's square sits
        // at the screen centre, in both directions. Clamped so the portrait always covers the screen: clicking near
        // an edge keeps that edge flush with the screen edge. Units: screen height = 1, screen width = aspect.
        // Outputs the portrait's left/top offset as fractions of the screen size and its centre in NDC.
        const float EdgeOverscan = 0.99f;   // v0.43.6: filled / anchored portraits are zoomed in 1% past the screen edges

        static void DynamicPlace(FocusSpot spot, float aspect, out float leftFrac, out float topFrac, out float ndcX, out float ndcYUp)
        {
            float side = aspect * Mathf.Max(1f, ConversationLayout.DynamicZoom);
            float cu = 0.5f, cv = 0.5f;
            if (ClickV.HasValue && spot.Size > 0.0001f)
            {
                float halfU = spot.Size * ClickHW * 0.5f;
                if (halfU > 0.0001f)
                    cu = Mathf.Clamp01((ClickU - (spot.X - halfU)) / (2f * halfU));
                cv = Mathf.Clamp01((ClickV.Value - (spot.Y - spot.Size * 0.5f)) / spot.Size);
            }
            float left = Mathf.Clamp(aspect * 0.5f - cu * side, aspect - side, 0f);
            float top = Mathf.Clamp(0.5f - cv * side, 1f - side, 0f);
            leftFrac = left / aspect;
            topFrac = top;
            ndcX = (left + side * 0.5f - aspect * 0.5f) / (aspect * 0.5f);
            ndcYUp = -(top + side * 0.5f - 0.5f) / 0.5f;
            Debug.Log(string.Format(LogTag + "Dynamic anchor: click in square {0:0.00},{1:0.00} -> portrait left {2:0.00} top {3:0.00} (screen fractions), size {4:0.00} screen heights.", cu, cv, leftFrac, topFrac, side));
        }

        // The same ray PlayerActivate fires: from the mouse cursor when it is free, else from the crosshair.
        static Ray ActivationRay(Camera cam)
        {
            try
            {
                if (GameManager.Instance.PlayerMouseLook.cursorActive)
                {
                    if (DaggerfallUnity.Settings.RetroRenderingMode > 0 && cam.targetTexture != null)
                    {
                        float largeHud = 0;
                        if (DaggerfallUI.Instance.DaggerfallHUD != null && DaggerfallUI.Instance.DaggerfallHUD.LargeHUD.Enabled && DaggerfallUnity.Settings.LargeHUDDocked)
                            largeHud = DaggerfallUI.Instance.DaggerfallHUD.LargeHUD.ScreenHeight;
                        float xm = Input.mousePosition.x / Screen.width;
                        float ym = (Input.mousePosition.y - largeHud) / (Screen.height - largeHud);
                        return cam.ScreenPointToRay(new Vector2(cam.targetTexture.width * xm, cam.targetTexture.height * ym));
                    }
                    return cam.ScreenPointToRay(Input.mousePosition);
                }
            }
            catch { }
            return new Ray(cam.transform.position, cam.transform.forward);
        }

        // The NpcTags of the current static NPC's JSON record (texture + portrait both match first, then portrait, then texture).
        internal List<string> NpcTagsFor(StaticNPC npc)
        {
            if (focusRecords == null)
                LoadFocusRecords();
            if (npc == null || npcTagRecords.Count == 0)
                return new List<string>();
            int archive = npc.Data.billboardArchiveIndex, record = npc.Data.billboardRecordIndex, portrait = CurrentPortraitId();
            TagRecord byTexture = null, byPortrait = null;
            foreach (TagRecord r in npcTagRecords)
            {
                bool tex = (r.Archive == archive && r.Record == record) || (r.ReplaceArchive == archive && r.ReplaceRecord == record);
                bool por = portrait >= 0 && r.Portrait == portrait;
                if (tex && por) return r.Tags;
                if (tex && byTexture == null) byTexture = r;
                if (por && byPortrait == null) byPortrait = r;
            }
            TagRecord best = byPortrait ?? byTexture;
            return best != null ? best.Tags : new List<string>();
        }

        // v0.99.14 (censor step 3): the Role of a static NPC's replacer (sidecar Look/LookCen), null = none (vanilla job).
        // which: 0 = the regular Look, 1 = LookCen, -1 = the version the NPC shows (LookCen while it shows its censored
        // portrait in a talk, or the global Censored look; LookCen falls back to Look when it has no Role of its own).
        // The portrait comes from NPC Flat Replacer's billboard (works outside a talk), else the talk portrait.
        internal string NpcRoleFor(StaticNPC npc, int which)
        {
            if (focusRecords == null)
                LoadFocusRecords();
            if (npc == null || roleRecords.Count == 0)
                return null;
            int archive = npc.Data.billboardArchiveIndex, record = npc.Data.billboardRecordIndex;
            int portrait = BillboardPortrait(npc);
            TalkManager tm = TalkManager.Instance;
            bool talking = tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC == npc;
            if (portrait < 0 && talking) portrait = CurrentPortraitId();
            RoleRecord byTexture = null, byPortrait = null, best = null;
            foreach (RoleRecord r in roleRecords)
            {
                bool tex = (r.Archive == archive && r.Record == record) || (r.ReplaceArchive == archive && r.ReplaceRecord == record);
                bool por = portrait >= 0 && r.Portrait == portrait;
                if (tex && por) { best = r; break; }
                if (tex && byTexture == null) byTexture = r;
                if (por && byPortrait == null) byPortrait = r;
            }
            best = best ?? byPortrait ?? byTexture;
            if (best == null) return null;
            bool cen = which == 1;
            if (which < 0)
                cen = CensorBridge.On ? CensorBridge.IsCensoredPortrait(portrait) : (talking && portrait >= 0 && CensorBridge.TalkPortrait == portrait);
            return cen && best.RoleCen != null ? best.RoleCen : best.Role;
        }

        // v0.99.17: the body mask of the talk NPC's replacer for the frame on screen (BodyMask.KeysFor: Upper/Lower, mood key
        // first, then the plain slot; a _Cen frame reads only BodyMaskCen). Null = no mask (Touch works as before).
        internal BodyMask.Mask BodyMaskFor(StaticNPC npc, string frame)
        {
            if (focusRecords == null)
                LoadFocusRecords();
            if (npc == null || maskRecords.Count == 0)
                return null;
            int archive = npc.Data.billboardArchiveIndex, record = npc.Data.billboardRecordIndex;
            int portrait = BillboardPortrait(npc);
            TalkManager tm = TalkManager.Instance;
            bool talking = tm != null && tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC == npc;
            if (portrait < 0 && talking) portrait = CurrentPortraitId();
            MaskRecord byTexture = null, byPortrait = null, best = null;
            foreach (MaskRecord r in maskRecords)
            {
                bool tex = (r.Archive == archive && r.Record == record) || (r.ReplaceArchive == archive && r.ReplaceRecord == record);
                bool por = portrait >= 0 && r.Portrait == portrait;
                if (tex && por) { best = r; break; }
                if (tex && byTexture == null) byTexture = r;
                if (por && byPortrait == null) byPortrait = r;
            }
            best = best ?? byPortrait ?? byTexture;
            if (best == null) return null;
            bool cen;
            string[] keys = BodyMask.KeysFor(frame, out cen);
            Dictionary<string, fsData> set = cen ? best.Cen : best.Reg;
            if (set == null) return null;
            foreach (string k in keys)
            {
                string mk = (cen ? "Cen:" : "") + k;
                BodyMask.Mask m;
                if (!best.Masks.TryGetValue(mk, out m))
                {
                    fsData d;
                    m = set.TryGetValue(k, out d) ? BodyMask.Decode(d, (cen ? "BodyMaskCen." : "BodyMask.") + k + " (" + best.ReplaceArchive + "_" + best.ReplaceRecord + ", portrait " + best.Portrait + ")") : null;
                    best.Masks[mk] = m;
                }
                if (m != null) return m;
            }
            return null;
        }
        internal int MaskRecordCount { get { return maskRecords.Count; } }

        // NPC Flat Replacer's FlatPortrait of a static NPC (ReplacementBillboard.CustomPortraitRecord), -1 = none / unknown.
        static PropertyInfo rbHasPortrait, rbPortraitRec;
        static Type rbType;
        internal static int BillboardPortrait(StaticNPC npc)
        {
            try
            {
                Billboard b = npc.GetComponent<Billboard>();
                if (b == null) return -1;
                Type bt = b.GetType();
                if (bt.Name != "ReplacementBillboard") return -1;
                if (rbType != bt)
                {
                    rbType = bt;
                    rbHasPortrait = bt.GetProperty("HasCustomPortrait", BindingFlags.Instance | BindingFlags.Public);
                    rbPortraitRec = bt.GetProperty("CustomPortraitRecord", BindingFlags.Instance | BindingFlags.Public);
                }
                if (rbHasPortrait == null || rbPortraitRec == null || !(bool)rbHasPortrait.GetValue(b, null)) return -1;
                return (int)rbPortraitRec.GetValue(b, null);
            }
            catch { return -1; }
        }

        internal int RoleRecordCount { get { return roleRecords.Count; } }

        FocusRecord FindFocusRecord(StaticNPC npc)
        {
            if (focusRecords == null)
                LoadFocusRecords();
            if (npc == null)
                return null;

            int archive = npc.Data.billboardArchiveIndex;
            int record = npc.Data.billboardRecordIndex;
            int portrait = CurrentPortraitId();
            bool cen = CensorBridge.IsCensoredPortrait(portrait);
            List<FocusRecord> list = cen ? focusRecordsCen : focusRecords;   // v0.78.0
            if (list.Count == 0)
                return null;
            FocusRecord found = MatchFocus(list, archive, record, portrait);
            // v0.99.14 (censor step 3, Lower borrow): in the Mixed look a censored NPC may show the REGULAR Lower art (sidecar
            // CenLowerFrom). When its censored record has no Lower spot, that Lower uses the regular record's Lower spot and
            // Lower tags (the picture is the regular one). Its Upper stays the censored one. The global Censored look never
            // borrows (no Lower there).
            if (cen && found != null && !found.HasLower && !CensorBridge.On && LowerBorrowable(portrait))
            {
                FocusRecord merged;
                if (!borrowedLower.TryGetValue(found, out merged))
                {
                    FocusRecord reg = MatchFocus(focusRecords, archive, record, portrait);
                    merged = found;
                    if (reg != null && reg.HasLower)
                        merged = new FocusRecord
                        {
                            Archive = found.Archive, Record = found.Record, ReplaceArchive = found.ReplaceArchive, ReplaceRecord = found.ReplaceRecord, Portrait = found.Portrait,
                            HasUpper = found.HasUpper, Upper = found.Upper, SlideIn = found.SlideIn,
                            HasLower = true, Lower = reg.Lower,
                            TagLook = found.TagLook ?? reg.TagLook, TagCloth = found.TagLook != null ? found.TagCloth : reg.TagCloth,
                            TagPartCloth = found.TagLook != null ? found.TagPartCloth : reg.TagPartCloth,
                        };
                    borrowedLower[found] = merged;
                }
                found = merged;
            }
            return found;
        }

        static FocusRecord MatchFocus(List<FocusRecord> list, int archive, int record, int portrait)
        {
            FocusRecord byTexture = null, byPortrait = null;
            foreach (FocusRecord r in list)
            {
                bool tex = (r.Archive == archive && r.Record == record) || (r.ReplaceArchive == archive && r.ReplaceRecord == record);
                bool por = portrait >= 0 && r.Portrait == portrait;
                if (tex && por) return r;
                if (tex && byTexture == null) byTexture = r;
                if (por && byPortrait == null) byPortrait = r;
            }
            return byPortrait ?? byTexture;
        }

        // v0.99.14: the censored record -> the same record with the regular Lower spot (built once per record).
        readonly Dictionary<FocusRecord, FocusRecord> borrowedLower = new Dictionary<FocusRecord, FocusRecord>();

        // v0.99.14: true when the censor lets the talk partner's censored version show at least one REGULAR Lower mood
        // (its Lower name comes back unchanged instead of "_Cen" or missing).
        static bool LowerBorrowable(int portrait)
        {
            if (portrait < 0) return false;
            foreach (string cif in new[] { "TFAC00I0.RCI", "FACES.CIF" })
                foreach (string mood in new[] { "", "_Hap", "_Ang" })
                {
                    string n = cif + "_" + portrait + "_Low" + mood + "-0";
                    if (CensorBridge.Physical(n) == n) return true;
                }
            return false;
        }

        // ---------------- Framing ----------------
        // Returns true and sets fovTo / focus shift when the NPC has a portrait spot.
        public static bool SkewEnabled = true;   // Camera > SkewPortraits
        public static bool UpperLevelOnly = true;   // v0.68.10 (user): Camera > UpperLevelOnly, Upper portraits are always Level
        bool spotIsUpper;

        // v0.77.13 CM Auto Test (CMTest.PortraitState): what the open talk's portrait shows right now. Read-only.
        internal Dictionary<string, string> TestPortraitState()
        {
            var d = new Dictionary<string, string>();
            Texture tex = activeWindow != null ? WindowPortraitTex(activeWindow) : null;
            d["Texture"] = tex != null ? tex.name ?? "" : "";
            d["Frame"] = tex != null ? MouthOverlay.FrameName(tex) ?? "" : "";
            d["DpLower"] = SocialDp.IsLower() ? "1" : "0";                 // DP is in Lower mode (camera pitch / click)
            d["LowerShown"] = LowerTextureShown() ? "1" : "0";            // the shown texture really is a _Low one
            d["Lower"] = Social.Current != null && Social.Current.Lower ? "1" : "0";   // what CM's rules read (fakes included)
            d["SpotUpper"] = spotIsUpper ? "1" : "0";                      // PortraitFocus used the Upper spot
            d["Anchor"] = ConversationLayout.PortraitAnchor.ToString();    // 0 none, 1 left, 2 right, 3 top, 4 bottom, 5 dynamic
            List<string> tags = LowerTagVariants();
            d["LowerTags"] = tags != null ? string.Join(",", tags.ToArray()) : "";
            return d;
        }
        bool forceUpperSpot;   // Eyes up here: frame the Upper spot while DP still shows Lower

        bool SetupFocus(Camera cam)
        {
            focusActive = false;
            focusTx = focusTy = 0f;
            npcSlideIn = false;
            npcSlideDelay = 0f;
            if (cam == null)
                return false;
            TalkManager tm = GameManager.Instance != null ? GameManager.Instance.TalkManager : null;
            if (tm == null || tm.CurrentNPCType != TalkManager.NPCType.Static || tm.StaticNPC == null)
                return false;

            lookFlickDir = new Vector2(0f, -1f);   // no spots: Lower is below
            lookRec = null;
            FocusRecord rec = FindFocusRecord(tm.StaticNPC);
            if (rec == null)
                return false;
            npcSlideIn = rec.SlideIn;
            if (!(rec.HasUpper || rec.HasLower))
                return false;
            ReadDpClick();
            bool lower = !forceUpperSpot && DpLowerMode();
            FocusSpot spot;
            if (lower && rec.HasLower) spot = rec.Lower;
            else if (rec.HasUpper) spot = rec.Upper;
            else spot = rec.Lower;
            spotIsUpper = !(lower && rec.HasLower) && rec.HasUpper;
            if (spot.HasSlide)
                npcSlideIn = spot.SlideIn;
            npcSlideDelay = spot.SlideDelay;
            // v0.56.1 (user): the old "DynamicFollow" cursor-follow is gone; portrait look (zoom/pan) replaces it.
            ConversationLayout.PortraitAnchor = spot.Anchor;
            if (!focusEnabled)
                return false;

            Renderer rend = null;
            foreach (Renderer r in tm.StaticNPC.GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer) { rend = r; break; }
            if (rend == null)
                return false;
            Bounds b = rend.bounds;
            float w = Mathf.Sqrt(b.size.x * b.size.x + b.size.z * b.size.z);
            float h = b.size.y;
            if (w < 0.01f || h < 0.01f)
                return false;
            // v0.56.1: flick direction for portrait look = from the Upper spot to the Lower spot on the sprite
            // (editor-placed, side by side or above/below). Screen y grows upward, sprite Y grows downward.
            lookRec = rec;
            lookSpriteHW = h / w;
            if (rec.HasUpper && rec.HasLower)
            {
                Vector2 dir = new Vector2((rec.Lower.X - rec.Upper.X) * w, -(rec.Lower.Y - rec.Upper.Y) * h);
                if (dir.sqrMagnitude > 1e-6f) lookFlickDir = dir.normalized;
            }

            Vector3 right = cam.transform.right;
            right.y = 0f;
            if (right.sqrMagnitude < 1e-4f) right = Vector3.right;
            right.Normalize();
            Vector3 feet = new Vector3(b.center.x, b.min.y, b.center.z);
            Vector3 centre = feet + right * (spot.X - 0.5f) * w + Vector3.up * (1f - spot.Y) * h;
            float side = spot.Size * h;

            // Too close for the spot to fit at a comfortable zoom: step the view back (blocked by walls behind).
            focusBack = Vector3.zero;
            Vector3 realPos = cam.transform.position;
            {
                Vector3 flatTo = centre - realPos;
                flatTo.y = 0f;
                float dist = flatTo.magnitude;
                float fitFov = Mathf.Clamp(originalFov * 0.8f, 20f, 80f);
                float need = Mathf.Max(0.9f, side * 0.5f / Mathf.Tan(fitFov * 0.5f * Mathf.Deg2Rad));
                if (dist < need)
                {
                    Vector3 backDir = dist > 0.01f ? -flatTo / dist : -FlatForward(cam);
                    float back = need - dist;
                    // v0.11.14: no longer stopped by a wall behind the player; the step back must be the full
                    // distance or Level framing ends up stretched. Walls seen from behind are culled anyway and
                    // the portrait is drawn over the view.
                    if (back > 0.01f)
                    {
                        focusBack = backDir * back;
                        Debug.Log(string.Format(LogTag + "PortraitFocus: {0:0.00} from the spot, stepping the view back {1:0.00}.", dist, back));
                    }
                }
            }
            cam.transform.position = realPos + focusBack;   // the framing below is worked out from there
            try
            {
            Vector3 v = cam.worldToCameraMatrix.MultiplyPoint(centre);
            float depth = -v.z;
            if (depth < 0.05f)
            {
                focusBack = Vector3.zero;
                return false;
            }

            focusAngle = spot.Angle;
            if (focusAngle == 1)
                focusAngle = SkewEnabled ? 3 : 2;   // v0.21.2: Skew is shown Upright (v0.19.9: SkewPortraits off = Level)
            focusView = spot.View;
            focusViewAngle = spot.ViewAngle;
            focusFeetY = feet.y;
            if (focusView != 0)
                focusAngle = 2;   // a viewpoint is a posed view like Level (Skew does not apply)
            // v0.68.10 (user: Upper portraits warp when seen from a wrong angle): Upper is Level only (no Upright/skew, no
            // Above/Below/Left/Right viewpoint, no plain unposed view); Lower is untouched. Camera > UpperLevelOnly.
            if (UpperLevelOnly && spotIsUpper) { focusAngle = 2; focusView = 0; }
            if (focusAngle == 3)
            {
                // Skew from very close up, or looking steeply down/up at the spot, looks wrong whatever the framing:
                // use Level instead (the camera is stepped back far enough for the spot to fit, see above).
                Vector3 flatNear = centre - realPos;
                float vertical = flatNear.y;
                flatNear.y = 0f;
                float steep = Mathf.Atan2(Mathf.Abs(vertical), Mathf.Max(0.001f, flatNear.magnitude + focusBack.magnitude)) * Mathf.Rad2Deg;
                if (flatNear.magnitude < SkewToLevelDistance || steep > MaxSkewDegrees)
                {
                    focusAngle = 2;
                    Debug.Log(string.Format(LogTag + "PortraitFocus: {0:0.00} m from the NPC, {1:0} deg up/down: Upright shown as Level.", flatNear.magnitude, steep));
                }
            }
            // v0.60.9 (audit): gathered once per conversation (zoom switches and refocus re-ran three scene scans)
            if (focusAngle == 2 || focusAngle == 3)
            {
                if (posedGatherTalk != talkSerial || posedGatherNpc != tm.StaticNPC.gameObject)
                {
                    posedGatherTalk = talkSerial; posedGatherNpc = tm.StaticNPC.gameObject;
                    GatherPosedFlats(cam, tm.StaticNPC.gameObject);
                }
            }
            else { posedFlats.Clear(); posedGatherTalk = -1; }
            focusCentre = centre;
            focusRight = right;
            focusSide = side;
            focusUp = Vector3.up;
            if (focusAngle == 3)
            {
                // Upright (v0.21.2, replaces the Skew trapezoid, which stretched the portrait): the view stays at
                // the player's eye, turns (yaw only, no pitch) to face the spot, and the height difference is a
                // vertical lens shift. The portrait plane is then parallel to the screen, so the picture is never
                // distorted, while the room keeps the player's own viewpoint (looking down at a short NPC etc.).
                Vector3 eye = cam.transform.position;
                Vector3 flat = centre - eye;
                float dy = flat.y;
                flat.y = 0f;
                if (flat.magnitude < 0.05f)
                    focusAngle = 0;
                else
                {
                    focusRight = Vector3.Cross(Vector3.up, flat.normalized).normalized;
                    depth = flat.magnitude;
                    v = new Vector3(0f, dy, -depth);
                }
            }
            if (focusAngle == 2)
            {
                // Level: the camera rises/sinks to the spot and looks straight at it, so aim by pose, not shift.
                Vector3 flat = centre - cam.transform.position;
                flat.y = 0f;
                if (focusView != 0)
                {
                    focusCentre = centre;   // ViewpointPosition needs these before the framing below
                    focusSide = side;
                    flat = centre - ViewpointPosition(realPos, 1f);   // full distance, the view looks straight at the spot
                }
                if (flat.magnitude < 0.05f)
                    focusAngle = 0;
                else
                {
                    depth = flat.magnitude;
                    v = new Vector3(0f, 0f, -depth);
                }
            }

            // Solid-edge portraits drawn with "Fill screen" are a square as wide as the screen, sitting a bit
            // low (overflow cut 1/4 top, 3/4 bottom): frame the spot to that square instead of the screen height.
            // "Stretch" keeps the screen height, so the spot matches vertically and is just wider on screen.
            float portraitScale = 1f;
            focusExtraM12 = 0f;
            focusExtraM02 = 0f;
            float aspect = cam.aspect > 0.01f ? cam.aspect : (Screen.height > 0 ? Screen.width / (float)Screen.height : 1f);
            if (focusAngle != 1 && spot.Anchor == 5)
            {
                float lf, tf, nx, ny;
                DynamicPlace(spot, aspect, out lf, out tf, out nx, out ny);
                ConversationLayout.DynamicLeft = lf;
                ConversationLayout.DynamicTop = tf;
                portraitScale = aspect * Mathf.Max(1f, ConversationLayout.DynamicZoom);
                focusExtraM02 = -nx;
                focusExtraM12 = -ny;
            }
            else if (focusAngle != 1 && spot.Anchor >= 3 && aspect > 1.01f)
            {
                // Top / Bottom (v0.11.25): the solid-edge fit (stretch or fill) still applies, but a filled
                // square sits flush with the top or bottom of the screen instead of 1/4 : 3/4.
                if (ConversationLayout.EffectiveFit(true) == 2)
                {
                    portraitScale = aspect;
                    float cut = spot.Anchor == 3 ? 0f : 1f;
                    ConversationLayout.AnchorCut = cut;
                    focusExtraM12 = (aspect - 1f) * (1f - 2f * cut);
                }
            }
            else if (focusAngle != 1 && spot.Anchor != 0 && aspect > 1.01f)
            {
                // Anchored (explicit editor choice, honoured even if our edge scan says see-through): a
                // screen-height square flush to the left or right edge. Its centre sits (1 - 1/aspect) NDC
                // away from the screen centre; aim the spot there.
                float c = 1f - 1f / aspect;
                focusExtraM02 = spot.Anchor == 1 ? c : -c;
            }
            else if (focusAngle != 1 && ConversationLayout.EdgeScan && aspect > 1.01f && activeWindow != null)
            {
                Texture2D tex = Reflect.Field<Texture2D>(activeWindow, "texturePortrait");
                // v0.23.20: going up after a bust the window still holds the Lower picture; its edges say nothing
                // about the Upper one (a solid Lower made the Upper view "Fill screen" = far too close).
                if (forceUpperSpot && tex != null && (PortraitName(tex) ?? "").Contains("_Low"))
                    tex = null;
                if (tex != null && ConversationLayout.HasSolidEdges(tex))
                {
                    if (ConversationLayout.CurrentFit() == 2)
                    {
                        portraitScale = aspect;
                        focusExtraM12 = (aspect - 1f) * 0.5f;   // centre of that square, in NDC below screen centre
                    }
                }
            }
            float fov = 2f * Mathf.Atan(side * 0.5f / depth / portraitScale) * Mathf.Rad2Deg;
            // v0.43.6 (user: "a tiny transparent line, as if perfectly synced to the edge of my screen"): a portrait
            // that fills or is anchored to the screen sat exactly flush with the edge, so rounding (and a portrait's
            // own see-through border texel, several screen pixels wide when filled) could leave a hairline. Zoom in 1%
            // so every flush edge lies past the screen edge; the clamps above keep the portrait covering the screen.
            if (focusAngle != 1 && (portraitScale > 1.0001f || spot.Anchor != 0))
                fov = 2f * Mathf.Atan(Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * EdgeOverscan) * Mathf.Rad2Deg;
            fovTo = Mathf.Clamp(fov, 3f, originalFov);
            focusTx = Mathf.Clamp(v.x / depth, -2f, 2f);
            focusTy = Mathf.Clamp(v.y / depth, -2f, 2f);
            if (focusAngle == 1)
            {
                // Skew (v0.12.8): frame the upright square from its four projected corners (camera tangent space,
                // x/depth, y/depth). Seen from above, below or off to the side it is a trapezoid, so the framing uses
                // the rectangle that lies inside it (inner edges: the lower of the two top corners, the higher of the
                // two bottom corners, the inner of each side's two corners). The view then never shows past a corner.
                // Solid-edge portraits must also fill the screen width: the view is shrunk to fit inside that
                // rectangle (overflow cut 1/4 top, 3/4 bottom, like Fill screen). See-through portraits keep the
                // full height and may be narrower than the screen (their sides are transparent).
                Matrix4x4 view = cam.worldToCameraMatrix;
                Vector3 halfR = focusRight * side * 0.5f, halfU = focusUp * side * 0.5f;
                Vector3 ctl = view.MultiplyPoint(centre - halfR + halfU), ctr = view.MultiplyPoint(centre + halfR + halfU);
                Vector3 cbl = view.MultiplyPoint(centre - halfR - halfU), cbr = view.MultiplyPoint(centre + halfR - halfU);
                if (ctl.z < -0.05f && ctr.z < -0.05f && cbl.z < -0.05f && cbr.z < -0.05f)
                {
                    Vector2 tl = new Vector2(ctl.x / -ctl.z, ctl.y / -ctl.z), tr = new Vector2(ctr.x / -ctr.z, ctr.y / -ctr.z);
                    Vector2 bl = new Vector2(cbl.x / -cbl.z, cbl.y / -cbl.z), br = new Vector2(cbr.x / -cbr.z, cbr.y / -cbr.z);
                    float top = Mathf.Min(tl.y, tr.y), bottom = Mathf.Max(bl.y, br.y);
                    float left = Mathf.Max(tl.x, bl.x), rightX = Mathf.Min(tr.x, br.x);
                    float innerH = top - bottom, innerW = rightX - left;
                    if (innerH > 0.001f && innerW > 0.001f)
                    {
                        bool solidSkew = false;
                        Texture2D skewTex = activeWindow != null ? Reflect.Field<Texture2D>(activeWindow, "texturePortrait") : null;
                        if (skewTex != null && ConversationLayout.EdgeScan)
                            solidSkew = ConversationLayout.HasSolidEdges(skewTex);
                        float halfH = innerH * 0.5f;
                        float cy = (top + bottom) * 0.5f;
                        float cx = Mathf.Clamp(v.x / depth, left, rightX);
                        if (solidSkew && innerW < innerH * aspect)
                        {
                            halfH = innerW * 0.5f / aspect;
                            cy = top - halfH - (innerH - 2f * halfH) * 0.25f;
                            cx = (left + rightX) * 0.5f;
                        }
                        else if (solidSkew)
                        {
                            float halfW = halfH * aspect;
                            cx = Mathf.Clamp(cx, left + halfW, rightX - halfW);
                        }
                        // Tiny safety margin so rounding never shows a one-pixel edge.
                        halfH *= EdgeOverscan;   // v0.43.6: 1% (was 0.5%)
                        fovTo = Mathf.Clamp(2f * Mathf.Atan(halfH) * Mathf.Rad2Deg, 3f, originalFov);
                        focusTx = Mathf.Clamp(cx, -2f, 2f);
                        focusTy = Mathf.Clamp(cy, -2f, 2f);
                        Debug.Log(string.Format(LogTag + "Skew framing: inner {0:0.000} x {1:0.000} (tan), {2}, view half-height {3:0.000}, centre {4:0.000},{5:0.000}.",
                            innerW, innerH, solidSkew ? "solid edges: fills the width" : "see-through", halfH, cx, cy));
                    }
                }
            }
            focusActive = true;
            LitPanel.SkewMap = focusAngle == 1 ? (Func<float, float, Vector2>)SkewPoint : null;
            InWorldPortrait.SkewWorld = focusAngle == 1 ? (Func<float, float, Vector3>)SkewWorldPoint : null;
            InWorldPortrait.SkewSlideDrop = focusSide * 1.2f;
            Debug.Log(string.Format(LogTag + "PortraitFocus: anchor " + spot.Anchor + ", viewpoint " + (new[] { "Front", "Above", "Below", "Left", "Right" })[Mathf.Clamp(focusView, 0, 4)] + ", angle " + (focusAngle == 1 ? "Skew" : focusAngle == 2 ? "Level" : focusAngle == 3 ? "Upright" : "None") + ", {0} spot X{1:0.00} Y{2:0.00} S{3:0.00} -> FOV {4:0.0}, shift {5:0.00},{6:0.00}",
                lower ? "Lower" : "Upper", spot.X, spot.Y, spot.Size, fovTo, focusTx, focusTy));
            return true;
            }
            finally
            {
                cam.transform.position = realPos;
            }
        }

        static Vector3 FlatForward(Camera cam)
        {
            Vector3 f = cam.transform.forward;
            f.y = 0f;
            return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
        }
    }
}
