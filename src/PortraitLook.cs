// Conversation Mode v0.56.0 (user, research/portrait-look-spec.md): silent portrait look. No dialogue line, no menu row.
//   - Mouse wheel over the portrait zooms at the cursor (never while the cursor is over a menu, history or offer).
//   - Click-hold and drag pans (zoomed or at fit).
//   - Click-hold and a FAST flick (speed AND distance thresholds) down switches to the Lower portrait, up to the Upper.
//     Only with real Lower art; never for children; ignored while a bust or eyes-up move plays.
//   - Looking on the Lower portrait (zoomed in, or panning) is checked for a bust every [Sum:LookCheckEvery] seconds of
//     looking (per second, not per action: wheel spam neither farms nor dodges it), at [Sum:LookCatchScale] of the
//     normal catch chance (own numbers Zoom, LookSeconds; tone rows). Switching Upper -> Lower is one idle-strength check.
//   - Zoom resets to fit on a new conversation and stays across topics. A bust (view moves up) resets it.
// Settings: Immersive > PortraitLook (on), Window > LookZoomMax, Window > FlickSpeed, Window > FlickDistance.
// The view change is one more transform on the camera projection (UpdateLookShift): no per-frame heavy work.

using System;
using System.Collections.Generic;
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        public static bool PortraitLookOn = true;
        public static float LookZoomMax = 4f;
        Vector2 lookFlickDir = new Vector2(0f, -1f);   // screen direction Upper -> Lower (set in SetupFocus)
        public static float FlickSpeed = 2.0f;      // screen heights per second
        public static float FlickDistance = 0.12f;  // share of the screen height
        const float FlickMaxTime = 0.35f;

        float lookZ = 1f, lookOffX, lookOffY;
        bool lookDrag;
        Vector2 dragStartPx, dragLastPx;
        float dragStartAt, dragOffX0, dragOffY0;
        float lookSeconds, lookActiveUntil = -1f, nextLookCheck = -1f;
        bool lookWasLower;

        bool LookTransformActive { get { return Mathf.Abs(lookZ - 1f) > 0.001f || Mathf.Abs(lookOffX) > 0.0005f || Mathf.Abs(lookOffY) > 0.0005f; } }

        void ResetLook(string why)
        {
            if (LookTransformActive && debugLog) Debug.Log(LogTag + "Portrait look: reset (" + why + ").");
            lookZ = 1f; lookOffX = lookOffY = 0f;
            lookDrag = false;
            lookSeconds = 0f;
            lookActiveUntil = -1f;
            nextLookCheck = -1f;
        }

        // Applied after the History glance and the portrait-spot framing: ndc' = Z * ndc + off.
        void ApplyLookTransform(ref Matrix4x4 pm)
        {
            if (!LookTransformActive) return;
            for (int col = 0; col < 4; col++)
            {
                float w = pm[3, col];
                pm[0, col] = lookZ * pm[0, col] + lookOffX * w;
                pm[1, col] = lookZ * pm[1, col] + lookOffY * w;
            }
        }

        Vector2 MouseNdc()
        {
            Rect view = ViewRect();
            Vector3 m = Input.mousePosition;
            float guiY = Screen.height - m.y;
            float x = (m.x - view.x) / Mathf.Max(1f, view.width) * 2f - 1f;
            float y = 1f - (guiY - view.y) / Mathf.Max(1f, view.height) * 2f;
            return new Vector2(x, y);
        }

        void ClampLook()
        {
            float lim = (lookZ - 1f) + 0.5f;
            lookOffX = Mathf.Clamp(lookOffX, -lim, lim);
            lookOffY = Mathf.Clamp(lookOffY, -lim, lim);
        }

        void TickPortraitLook()
        {
            if (activeWindow == null) return;
            bool lower = ConversationLayout.PortraitIsLower;
            if (lookWasLower && !lower) ResetLook("view went to the Upper portrait");
            lookWasLower = lower;
            if (!PortraitLookOn || !LitPanel.Visible || EyesUpBusy || BustSequenceActive) { lookDrag = false; return; }
            ConversationLayout lay = CurrentLayout();
            bool hover = lay != null && lay.PortraitLookHover();
            float now = Time.unscaledTime;

            // ---- wheel zoom at the cursor ----
            float wheel = Input.mouseScrollDelta.y;
            if (hover && Mathf.Abs(wheel) > 0.01f)
            {
                float zn = Mathf.Clamp(lookZ * Mathf.Pow(1.15f, wheel), 1f, Mathf.Max(1f, LookZoomMax));
                float k = zn / lookZ;
                Vector2 cpt = MouseNdc();
                lookOffX = cpt.x - k * (cpt.x - lookOffX);
                lookOffY = cpt.y - k * (cpt.y - lookOffY);
                lookZ = zn;
                if (zn <= 1.0001f) { lookOffX *= 0.5f; lookOffY *= 0.5f; }
                ClampLook();
                lookActiveUntil = now + 1f;
            }

            // ---- drag pan / flick ----
            Vector2 px = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            if (!lookDrag && hover && Input.GetMouseButtonDown(0))
            {
                lookDrag = true;
                dragStartPx = dragLastPx = px;
                dragStartAt = now;
                dragOffX0 = lookOffX; dragOffY0 = lookOffY;
            }
            if (lookDrag)
            {
                Rect view = ViewRect();
                Vector2 d = px - dragLastPx;
                dragLastPx = px;
                if (d.sqrMagnitude > 0.01f)
                {
                    lookOffX += 2f * d.x / Mathf.Max(1f, view.width);
                    lookOffY += 2f * d.y / Mathf.Max(1f, view.height);
                    ClampLook();
                    lookActiveUntil = now + 1f;
                }
                if (!Input.GetMouseButton(0))
                {
                    lookDrag = false;
                    float h = Mathf.Max(1f, view.height);
                    Vector2 travel = px - dragStartPx;
                    float dt = Mathf.Max(0.001f, now - dragStartAt);
                    float dist = travel.magnitude / h;
                    float speed = dist / dt;
                    // v0.56.1: the flick is measured along the Upper->Lower line set in the editor (lookFlickDir);
                    // towards Lower goes down to the Lower portrait, the opposite way back up. Within ~40 degrees.
                    float along = travel.magnitude > 0.5f ? Vector2.Dot(travel.normalized, lookFlickDir) : 0f;
                    if (dt <= FlickMaxTime && dist >= FlickDistance && speed >= FlickSpeed && Mathf.Abs(along) >= 0.75f)
                    {
                        lookOffX = dragOffX0; lookOffY = dragOffY0;   // a flick is not a pan
                        Flick(along > 0f);
                    }
                }
            }

            // ---- per-second look checks on the Lower portrait ----
            SocialContext c = Social.Current;
            bool looking = lower && c != null && (lookZ > 1.05f || now < lookActiveUntil);
            if (!looking) { nextLookCheck = -1f; return; }
            lookSeconds += Time.unscaledDeltaTime;
            float every = Mathf.Max(1f, Web.Sum("LookCheckEvery", c, 0f, 6f));
            if (nextLookCheck < 0f) nextLookCheck = now + every;
            if (now < nextLookCheck) return;
            nextLookCheck = now + every;
            float scale = Web.Sum("LookCatchScale", c, 0f, 0.25f, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Zoom", lookZ }, { "LookSeconds", lookSeconds } }, null, CurTone());
            string line = LookRule(r => r.LookCheck(c, scale, "look"));
            if (line != null) SayLookLine(line);
        }

        static string LookRule(Func<EyesUpHere, string> f)
        {
            foreach (ISocialRule r in Social.Rules)
                if (r is EyesUpHere)
                {
                    try { return f((EyesUpHere)r); }
                    catch (Exception e) { Debug.LogWarning(LogTag + "Portrait look check: " + e.Message); return null; }
                }
            return null;
        }

        void SayLookLine(string line)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            if (BustSequenceActive || EyesUpBusy || WalkOutPending) AddSocialLine(line);
            else lay.AddNpcLineKeepMenu(line);
        }

        bool LowerArtForThisNpc()
        {
            Texture t = activeWindow != null ? WindowPortrait(activeWindow) : null;
            string n = t != null ? t.name : null;
            if (string.IsNullOrEmpty(n) || n.IndexOf(".RCI_", StringComparison.OrdinalIgnoreCase) < 0) return false;   // vanilla faces have no Lower
            return n.IndexOf("_Low", StringComparison.OrdinalIgnoreCase) >= 0 || HasLowArt(n);
        }

        void Flick(bool toLower)
        {
            SocialContext c = Social.Current;
            bool lower = ConversationLayout.PortraitIsLower;
            if (toLower == lower) return;
            if (toLower)
            {
                if (!SocialDp.Available) { Debug.Log(LogTag + "Portrait look: flick down ignored (no Dynamic Portraits)."); return; }
                if (c != null && Web.IsChild(c)) return;   // never for children
                if (!LowerArtForThisNpc()) { Debug.Log(LogTag + "Portrait look: flick down ignored (no Lower art)."); return; }
                Debug.Log(LogTag + "Portrait look: flick down to the Lower portrait.");
                ResetLook("switch");
                LookBackDown();
                if (c != null)
                {
                    // About the same odds as idling on the Lower portrait; told "eyes up" today = caught again at once.
                    string line = c.Npc != null && c.Npc.EyesUp ? LookRule(r => r.LookAgain(c)) : LookRule(r => r.IdleCheck(c));
                    if (line != null) SayLookLine(line);
                }
            }
            else
            {
                Debug.Log(LogTag + "Portrait look: flick up to the Upper portrait.");
                ResetLook("switch");
                RequestEyesUp(false);
            }
        }
    }
}
