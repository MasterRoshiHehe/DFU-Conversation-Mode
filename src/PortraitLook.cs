// Conversation Mode v0.56.0 (user, research/portrait-look-spec.md): silent portrait look. No dialogue line, no menu row.
//   - Mouse wheel over the portrait zooms at the cursor (never while the cursor is over a menu, history or offer).
//   - Click-hold and drag pans (zoomed or at fit).
//   - Click-hold and a FAST flick (speed AND distance thresholds) down switches to the Lower portrait, up to the Upper.
//     Only with real Lower art; never for children; ignored while a bust or eyes-up move plays.
//   - Looking on the Lower portrait (zoomed in, or panning) is checked for a bust every [Sum:LookCheckEvery] seconds of
//     looking (per second, not per action: wheel spam neither farms nor dodges it), at [Sum:LookCatchScale] of the
//     normal catch chance (own numbers Zoom, LookSeconds; tone rows). Switching Upper -> Lower is one idle-strength check.
//   - Zoom resets to fit on a new conversation and stays across topics. A bust (view moves up) resets it.
//   - v0.56.2: where the editor's Upper and Lower spots overlap, zooming into that part of the Upper portrait cuts to the
//     Lower portrait at the same view ([Sum:LookSwitchZoom], [Sum:LookSwitchCover]); zooming out at fit on Lower cuts back.
// Settings: Immersive > PortraitLook (on), Immersive > LookZoomSwitch (on), Window > LookZoomMax, Window > FlickSpeed, Window > FlickDistance.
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
        public static bool LookZoomSwitch = true;   // v0.56.2: Immersive > LookZoomSwitch
        FocusRecord lookRec;          // this NPC's editor spots (SetupFocus)
        float lookSpriteHW = 2f;      // sprite height / width
        // v0.58.0 (user): the switch is a smooth transition: the view eases from the matching part of the new portrait
        // out to its fit (v0.58.2: no pinned copy any more, it left a see-through square while it faded).
        Rect switchBox; bool switchToLower; float switchT = -1f, switchFromZ, switchFromX, switchFromY;
        const float SwitchHold = 0.12f;
        Vector2 lookFlickDir = new Vector2(0f, -1f);   // screen direction Upper -> Lower (set in SetupFocus)
        public static float FlickSpeed = 2.0f;      // screen heights per second
        public static float FlickDistance = 0.12f;  // share of the screen height
        const float FlickMaxTime = 0.35f;

        // v0.77.6 CM Auto Test (CMTest.Zoom): set the look zoom as if the player had wheeled in (personal-space checks read it).
        // v0.77.8 CM Auto Test (CMTest.Stare): one forced stare check, its line said like a real look's.
        internal bool TestStare(bool caught)
        {
            SocialContext c = Social.Current;
            if (activeWindow == null || c == null) return false;
            bool ran = false;
            string line = LookRule(r => r.TestStare(c, caught, out ran));
            if (line != null) SayLookLine(line);
            return ran;
        }

        internal bool TestZoom(float z) { if (activeWindow == null) return false; lookZ = Mathf.Clamp(z, 1f, 8f); return true; }

        float lookZ = 1f, lookOffX, lookOffY;
        bool lookDrag;
        Vector2 dragStartPx, dragLastPx;
        float dragStartAt, dragOffX0, dragOffY0, dragWantX, dragWantY;
        float lookSeconds, lookActiveUntil = -1f, nextLookCheck = -1f;
        bool lookWasLower;

        bool LookTransformActive { get { return Mathf.Abs(lookZ - 1f) > 0.001f || Mathf.Abs(lookOffX) > 0.0005f || Mathf.Abs(lookOffY) > 0.0005f; } }

        void ResetLook(string why)
        {
            if (LookTransformActive && debugLog) Debug.Log(LogTag + "Portrait look: reset (" + why + ").");
            if (switchT >= 0f && !EyesUpBusy) EndSwitchAnim();
            switchT = -1f;
            flickCheckPending = false;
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

        // v0.57.1 (user): the view never leaves the portrait. Where what the screen shows is smaller than the portrait,
        // it stays inside the portrait; where it is larger (zoomed out, small portrait), the portrait stays fully in view.
        void ClampLook()
        {
            ConversationLayout lay = CurrentLayout();
            Rect r = lay != null ? lay.PortraitScreenRect() : new Rect(), v = ViewRect();
            if (r.width < 2f || r.height < 2f || v.width < 2f || v.height < 2f)
            {
                float lim = (lookZ - 1f) + 0.5f;
                lookOffX = Mathf.Clamp(lookOffX, -lim, lim);
                lookOffY = Mathf.Clamp(lookOffY, -lim, lim);
                return;
            }
            float z = lookZ;
            float a = z * (1f - 2f * (r.x - v.x) / v.width) - 1f;
            float b = 1f - z * (2f * (r.xMax - v.x) / v.width - 1f);
            // v0.59.2 (user): an anchored portrait never leaves its anchored edge. a = left edge on the screen's left
            // edge, b = right edge on the right edge, c = top edge on the top, d = bottom edge on the bottom.
            int anchor = ConversationLayout.PortraitAnchor;
            float xMin = Mathf.Min(a, b), xMax = Mathf.Max(a, b);
            // v0.59.8 (user): only the anchored edge is held; toward the other side the view may go past the portrait
            // to the edge of the normal screen view (to look at what is outside the frame).
            float zr = Mathf.Max(0f, z - 1f);
            if (anchor == 1) { xMax = a; xMin = Mathf.Min(-zr, a); }
            else if (anchor == 2) { xMin = b; xMax = Mathf.Max(zr, b); }
            lookOffX = Mathf.Clamp(lookOffX, Mathf.Min(xMin, xMax), Mathf.Max(xMin, xMax));
            float p = 1f - 2f * (r.y - v.y) / v.height, q = 2f * (r.yMax - v.y) / v.height;
            float c = 1f - z * p;
            float d = -1f - z * (1f - q);
            float yMin = Mathf.Min(c, d), yMax = Mathf.Max(c, d);
            if (anchor == 3) { yMin = c; yMax = Mathf.Max(zr, c); }
            else if (anchor == 4) { yMax = d; yMin = Mathf.Min(-zr, d); }
            lookOffY = Mathf.Clamp(lookOffY, Mathf.Min(yMin, yMax), Mathf.Max(yMin, yMax));
        }

        void TickPortraitLook()
        {
            if (activeWindow == null) return;
            TickLookDiag();
            bool lower = ConversationLayout.PortraitIsLower;
            if (lookWasLower && !lower) ResetLook("view went to the Upper portrait");
            lookWasLower = lower;
            if (!PortraitLookOn || !LitPanel.Visible || EyesUpBusy || BustSequenceActive)
            {
                if (ConversationLayout.ViewMode) LookBlockedNote(!PortraitLookOn ? "setting off" : !LitPanel.Visible ? "portrait panel hidden" : EyesUpBusy ? "eyes-up sequence busy" : "bust sequence active");
                lookDrag = false; return;
            }
            if (flickCheckPending) RunFlickCheck();
            // v0.60.3 (user: the View controls kept working in Talk mode): with the mode strip, the look controls
            // (wheel zoom, drag, flick, zoom switch) only work in View. v0.60.4 (user): Talk keeps the zoom as it is.
            if (ConversationLayout.ModeStripOn && !ConversationLayout.ViewMode)
            {
                lookDrag = false;
                if (switchT >= 0f) TickSwitchAnim();   // v0.94.0: a zoom switch that began in View still finishes in Talk
                return;
            }
            ConversationLayout lay = CurrentLayout();
            bool hover = lay != null && lay.PortraitLookHover();
            float now = Time.unscaledTime;
            if (!hover && lay != null) LookBlockedNote(lay.PortraitLookBlock() ?? "hover false");
            if (switchT >= 0f) LookBlockedNote("zoom switch animating (" + switchT.ToString("0.00") + ")");

            // ---- wheel zoom at the cursor ----
            if (switchT >= 0f) { TickSwitchAnim(); lookDrag = false; return; }
            float wheel = Input.mouseScrollDelta.y;
            bool atFit = lookZ <= 1.0001f;
            if (hover && wheel < -0.01f && atFit && lower && TryZoomSwitch(false)) { lookActiveUntil = now + 1f; wheel = 0f; }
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
                if (wheel > 0f && !lower) TryZoomSwitch(true);
            }

            // ---- drag pan / flick ----
            Vector2 px = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            if (!lookDrag && hover && Input.GetMouseButtonDown(0))
            {
                lookDrag = true;
                dragStartPx = dragLastPx = px;
                dragStartAt = now;
                dragOffX0 = lookOffX; dragOffY0 = lookOffY;
                dragWantX = dragWantY = 0f;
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
                    dragWantX += 2f * d.x / Mathf.Max(1f, view.width);
                    dragWantY += 2f * d.y / Mathf.Max(1f, view.height);
                    ClampLook();
                    lookActiveUntil = now + 1f;
                    // v0.58.0: moved onto the Lower spot. v0.68.9: only after a real drag, never for a click's jitter
                    float slop = Mathf.Max(0f, Web.Sum("LookClickSlop", Social.Current, 0f, 0.02f)) * Mathf.Max(1f, view.height);
                    if (!lower && (px - dragStartPx).magnitude >= slop && TryZoomSwitch(true)) { lookDrag = false; return; }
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
                    // v0.59.4 (user: a quick pan down on Lower jumped back to Upper): a flick only counts when the drag
                    // could not pan (already at the portrait's edge that way, or not zoomed in); a drag that moved
                    // the view is a pan, however fast.
                    float want = Mathf.Sqrt(dragWantX * dragWantX + dragWantY * dragWantY);
                    float moved = Mathf.Sqrt((lookOffX - dragOffX0) * (lookOffX - dragOffX0) + (lookOffY - dragOffY0) * (lookOffY - dragOffY0));
                    bool panned = want > 0.0001f && moved > want * 0.25f;
                    if (!panned && dt <= FlickMaxTime && dist >= FlickDistance && speed >= FlickSpeed && Mathf.Abs(along) >= 0.75f)
                    {
                        lookOffX = dragOffX0; lookOffY = dragOffY0;   // a flick is not a pan
                        Flick(along < 0f);   // v0.57.1 (user): flipped, dragging the picture away from the Lower spot reveals it
                    }
                }
            }

            // ---- per-second look checks on the Lower portrait ----
            SocialContext c = Social.Current;
            TickPersonalSpace(c, now);   // v0.58.0: how close, on any portrait
            bool looking = lower && c != null && (lookZ > 1.05f || now < lookActiveUntil);
            if (!looking) { nextLookCheck = -1f; return; }
            lookSeconds += Time.unscaledDeltaTime;
            // v0.60.9 (audit): the interval is read from Web.txt only when a check is scheduled, not every frame
            if (nextLookCheck < 0f) { nextLookCheck = now + Mathf.Max(1f, Web.Sum("LookCheckEvery", c, 0f, 6f)); return; }
            if (now < nextLookCheck) return;
            nextLookCheck = now + Mathf.Max(1f, Web.Sum("LookCheckEvery", c, 0f, 6f));
            float scale = Web.Sum("LookCatchScale", c, 0f, 0.25f, new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "Zoom", lookZ }, { "LookSeconds", lookSeconds } }, null, CurTone());
            string line = LookRule(r => r.LookCheck(c, scale, "look"));
            if (line != null) SayLookLine(line);
        }

        // v0.56.2: the projection without the portrait-look zoom (screen-placed portraits are placed from it, so the
        // zoom magnifies them like the world).
        public static Matrix4x4 WithoutLook(Matrix4x4 pm)
        {
            ConversationModeMain m = Instance;
            if (m == null || m.activeWindow == null || !m.LookTransformActive || m.lookZ < 0.001f) return pm;
            for (int col = 0; col < 4; col++)
            {
                float w = pm[3, col];
                pm[0, col] = (pm[0, col] - m.lookOffX * w) / m.lookZ;
                pm[1, col] = (pm[1, col] - m.lookOffY * w) / m.lookZ;
            }
            return pm;
        }

        // ---- v0.56.2 (user): zoom switch where the Upper and Lower spots overlap on the sprite ----
        // Sprite fractions: X 0..1 left to right, Y 0..1 top to bottom; a spot is a square Size sprite-heights tall.
        // v0.99.7 (user 12-23 00:34: "the hands [should] get incrementally bigger when zooming ... calculated from the lower/upper
        // portrait positions"): how much closer the player is than the Upper portrait at fit. Both spots live in the NPC's sprite
        // space and each portrait shows its spot square, so the Lower at fit is Upper.Size / Lower.Size closer, and the look zoom
        // multiplies that. 1 = the Upper portrait at fit (or no spots known: the look zoom alone).
        internal float LookCloseness()
        {
            float z = Mathf.Max(1f, lookZ);
            try
            {
                if (lookRec != null && lookRec.HasUpper && lookRec.HasLower && ConversationLayout.PortraitIsLower && lookRec.Lower.Size > 0.0001f)
                    z *= Mathf.Max(1f, lookRec.Upper.Size / lookRec.Lower.Size);
            }
            catch { }
            return z;
        }

        Rect SpotBox(FocusSpot sp)
        {
            float sw = sp.Size * lookSpriteHW;
            return Rect.MinMaxRect(sp.X - sw * 0.5f, sp.Y - sp.Size * 0.5f, sp.X + sw * 0.5f, sp.Y + sp.Size * 0.5f);
        }

        static float CoverOf(Rect a, Rect b)
        {
            float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            float h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            if (w <= 0f || h <= 0f || a.width <= 0f || a.height <= 0f) return 0f;
            return w * h / (a.width * a.height);
        }

        // The part of the sprite the screen shows now (the portrait image maps onto its spot square).
        bool VisibleSpriteBox(FocusSpot sp, out Rect box)
        {
            box = new Rect();
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return false;
            Rect r = lay.PortraitScreenRect(), v = ViewRect();
            if (r.width < 2f || r.height < 2f || v.width < 2f || v.height < 2f) return false;
            float nx0 = (-1f - lookOffX) / lookZ, nx1 = (1f - lookOffX) / lookZ;
            float ny0 = (-1f - lookOffY) / lookZ, ny1 = (1f - lookOffY) / lookZ;
            float gx0 = v.x + (nx0 + 1f) * 0.5f * v.width, gx1 = v.x + (nx1 + 1f) * 0.5f * v.width;
            float gyTop = v.y + (1f - ny1) * 0.5f * v.height, gyBot = v.y + (1f - ny0) * 0.5f * v.height;
            float u0 = (gx0 - r.x) / r.width, u1 = (gx1 - r.x) / r.width;
            float v0 = (gyTop - r.y) / r.height, v1 = (gyBot - r.y) / r.height;
            float sw = sp.Size * lookSpriteHW;
            box = Rect.MinMaxRect(sp.X + (u0 - 0.5f) * sw, sp.Y + (v0 - 0.5f) * sp.Size, sp.X + (u1 - 0.5f) * sw, sp.Y + (v1 - 0.5f) * sp.Size);
            return true;
        }

        // v0.99.29 (user 12-23 07:11 local: a paid touch on the zoomed Lower did nothing): a GUI point (pixels, top-left origin)
        // as a share of the portrait image (0..1 across and down; outside = off the image), with the portrait-look zoom and
        // pan undone. Before, Touch read the click against the unzoomed portrait rect, so on a zoomed view the body mask was
        // read at the wrong spot (often empty air = no touch) and clicks on the zoomed picture outside that rect did nothing.
        internal bool LookScreenToPortrait(Vector2 g, out float u, out float v)
        {
            u = v = 0.5f;
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return false;
            Rect r = lay.PortraitScreenRect(), vr = ViewRect();
            if (r.width < 2f || r.height < 2f || vr.width < 2f || vr.height < 2f) return false;
            float z = Mathf.Max(0.01f, lookZ);
            float nx = (g.x - vr.x) / vr.width * 2f - 1f, ny = 1f - (g.y - vr.y) / vr.height * 2f;   // screen NDC
            nx = (nx - lookOffX) / z; ny = (ny - lookOffY) / z;                                        // the look undone
            float gx = vr.x + (nx + 1f) * 0.5f * vr.width, gy = vr.y + (1f - ny) * 0.5f * vr.height;
            u = (gx - r.x) / r.width; v = (gy - r.y) / r.height;
            return true;
        }

        // Zoom/pan so the given sprite box fills the view on the spot now shown.
        void ShowSpriteBox(bool lowerSpot, Rect box)
        {
            if (lookRec == null) return;
            FocusSpot sp = lowerSpot ? lookRec.Lower : lookRec.Upper;
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            Rect r = lay.PortraitScreenRect(), v = ViewRect();
            if (r.width < 2f || r.height < 2f || v.width < 2f || v.height < 2f || sp.Size <= 0f) return;
            float sw = sp.Size * lookSpriteHW;
            float u0 = (box.xMin - sp.X) / sw + 0.5f, u1 = (box.xMax - sp.X) / sw + 0.5f;
            float v0 = (box.yMin - sp.Y) / sp.Size + 0.5f, v1 = (box.yMax - sp.Y) / sp.Size + 0.5f;
            float gx0 = r.x + u0 * r.width, gx1 = r.x + u1 * r.width, gy0 = r.y + v0 * r.height, gy1 = r.y + v1 * r.height;
            float nx0 = (gx0 - v.x) / v.width * 2f - 1f, nx1 = (gx1 - v.x) / v.width * 2f - 1f;
            float nyTop = 1f - (gy0 - v.y) / v.height * 2f, nyBot = 1f - (gy1 - v.y) / v.height * 2f;
            if (nyTop - nyBot < 1e-4f) return;
            float z = Mathf.Clamp(2f / (nyTop - nyBot), 1f, Mathf.Max(1f, LookZoomMax));
            lookZ = z;
            lookOffX = -z * (nx0 + nx1) * 0.5f;
            lookOffY = -z * (nyTop + nyBot) * 0.5f;
            ClampLook();
        }

        float lookSwitchLogAt;
        static string BoxStr(Rect b) { return string.Format("x{0:0.000}-{1:0.000} y{2:0.000}-{3:0.000}", b.xMin, b.xMax, b.yMin, b.yMax); }

        // v0.68.9 (user: in Lower mode, after zooming out, a click or double click threw the view back into Lower): after a
        // switch the new picture keeps the same view of the NPC, so the Lower spot is still centred on screen; the drag path
        // then switched back to Lower on the first pixel of mouse jitter during a plain click. Now a switch to Lower from a
        // drag needs a real drag ([Sum:LookClickSlop] of the screen height) and no switch happened in the last
        // [Sum:LookSwitchLock] seconds (a double click is two presses).
        float lookSwitchLockUntil = -1f;
        bool SwitchLocked() { return Time.unscaledTime < lookSwitchLockUntil; }

        bool TryZoomSwitch(bool toLower)
        {
            if (toLower && SwitchLocked()) return false;
            if (!LookZoomSwitch || lookRec == null || !lookRec.HasUpper || !lookRec.HasLower) return false;
            SocialContext c = Social.Current;
            if (toLower)
            {
                if (!SocialDp.Available || (c != null && Web.IsChild(c)) || !LowerArtForThisNpc()) return false;
                float minZoom = c != null ? Web.Sum("LookSwitchZoom", c, 0f, 1.3f) : 1.3f;
                if (lookZ < minZoom) return false;
            }
            Rect box;
            if (!VisibleSpriteBox(toLower ? lookRec.Upper : lookRec.Lower, out box)) return false;
            Rect target = SpotBox(toLower ? lookRec.Lower : lookRec.Upper);
            // v0.58.2: only the part of the screen that shows the portrait counts (a wide screen shows more than the
            // square portrait, which kept the overlap under the threshold and the switch never came).
            Rect own = SpotBox(toLower ? lookRec.Upper : lookRec.Lower);
            box = Rect.MinMaxRect(Mathf.Max(box.xMin, own.xMin), Mathf.Max(box.yMin, own.yMin), Mathf.Min(box.xMax, own.xMax), Mathf.Min(box.yMax, own.yMax));
            if (box.width <= 0f || box.height <= 0f) return false;
            float cover;
            if (toLower)
            {
                // v0.58.4 (user: the pan+zoom switch never came): the Lower spot is usually smaller than the Upper one and
                // reaches past its edge, so an overlap score (0.58.0) could never be reached with the view kept inside
                // the Upper portrait. Now: most of what the screen shows lies inside the Lower spot ([Sum:LookSwitchFit])
                // and the view is zoomed in at least to the Lower portrait's own scale (view height at most
                // [Sum:LookSwitchSize] x the Lower spot's height).
                float need = c != null ? Web.Sum("LookSwitchFit", c, 0f, 0.8f) : 0.8f;
                float sizeMax = c != null ? Web.Sum("LookSwitchSize", c, 0f, 1.2f) : 1.2f;
                cover = CoverOf(box, target);
                float sizeRatio = target.height > 0f ? box.height / target.height : 99f;
                bool ok = cover >= need && sizeRatio <= sizeMax;
                if (ok || Time.unscaledTime >= lookSwitchLogAt)
                {
                    lookSwitchLogAt = Time.unscaledTime + 1f;
                    Debug.Log(string.Format(LogTag + "Portrait look: Lower switch check zoom {0:0.00} off ({1:0.00},{2:0.00}) view box {3} Lower spot {4} inside {5:0.00}/{6:0.00} size {7:0.00}/{8:0.00} -> {9}",
                        lookZ, lookOffX, lookOffY, BoxStr(box), BoxStr(target), cover, need, sizeRatio, sizeMax, ok ? "switch" : "no"));
                }
                if (!ok) return false;
            }
            else
            {
                float need = c != null ? Web.Sum("LookSwitchCover", c, 0f, 0.5f) : 0.5f;
                cover = CoverOf(box, target);
                if (cover >= need || Time.unscaledTime >= lookSwitchLogAt)   // v0.60.9: throttled like the Lower check
                {
                    lookSwitchLogAt = Time.unscaledTime + 1f;
                    Debug.Log(string.Format(LogTag + "Portrait look: Upper switch check view box {0} Upper spot {1} inside {2:0.00}/{3:0.00} -> {4}",
                    BoxStr(box), BoxStr(target), cover, need, cover >= need ? "switch" : "no"));
                }
                if (cover < need) return false;
            }

            lookSwitchLockUntil = Time.unscaledTime + Mathf.Max(0f, Web.Sum("LookSwitchLock", c, 0f, 1.5f));
            Debug.Log(string.Format(LogTag + "Portrait look: zoom switch to the {0} portrait (fit {1:0.00}), smooth transition.", toLower ? "Lower" : "Upper", cover));
            QueueLookDiag();
            InWorldPortrait.SnapshotFade(c != null ? Web.Sum("LookSwitchFade", c, 0f, 0.3f) : 0.3f);   // v0.59.3 (user): one quick fade of the whole picture
            SocialDp.SetLower(toLower);
            { ConversationLayout lyE = CurrentLayout(); if (lyE != null) lyE.ResetEdges(); }   // v0.58.5 (user: Upper stuck at the Lower zoom): each picture is fitted afresh
            ConversationLayout.PortraitIsLower = toLower;
            Camera cam = zoomCamera != null ? zoomCamera : (GameManager.Instance != null ? GameManager.Instance.MainCamera : null);
            if (cam != null && haveOriginalFov && SetupFocus(cam))
            {
                // A cut, not a move: the same part of the NPC stays on screen, only the picture changes.
                cam.fieldOfView = fovTo;
                fovT = 1f;
                focusBlend = focusBlendFrom = focusBlendTo = 1f;
            }
            lookWasLower = toLower;
            ShowSpriteBox(toLower, box);
            switchBox = box; switchToLower = toLower; switchT = 0f;
            switchFromZ = lookZ; switchFromX = lookOffX; switchFromY = lookOffY;
            if (toLower && c != null)
            {
                // Counts as looking down (same as a flick): told "eyes up" today = caught again at once.
                string line = c.Npc != null && c.Npc.EyesUp ? LookRule(r => r.LookAgain(c)) : LookRule(r => r.IdleCheck(c));
                if (line != null) SayLookLine(line);
            }
            return true;
        }

        void TickSwitchAnim()
        {
            switchT += Time.unscaledDeltaTime;
            SocialContext c = Social.Current;
            if (switchT < SwitchHold)
            {
                // The new framing and picture settle (Dynamic Portraits hands over the new frames a frame late).
                ShowSpriteBox(switchToLower, switchBox);
                switchFromZ = lookZ; switchFromX = lookOffX; switchFromY = lookOffY;
                return;
            }
            // v0.59.7 (user: after a switch the view zoomed out and then back in): the new portrait keeps the same
            // view of the NPC (the user's original ask: "zoomed in at the same amount"); no ease back to fit.
            ShowSpriteBox(switchToLower, switchBox);
            EndSwitchAnim();
        }

        void EndSwitchAnim()
        {
            if (switchT < 0f) return;
            switchT = -1f;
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

        // v0.59.5 (user: View mode got stuck after the NPC spoke): an NPC reaction to the player's looking ends the
        // look, so View hands back to Talk BEFORE the line plays (menus restored first, then hidden for the line).
        void ExitViewMode(string why)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null || !ConversationLayout.ViewMode) return;
            Debug.Log(LogTag + "Mode strip: back to Talk (" + why + ").");
            lay.SetViewMode(false);
        }

        internal void SayLookLine(string line)
        {
            ConversationLayout lay = CurrentLayout();
            if (lay == null) return;
            ExitViewMode("NPC reacts to the look");
            if (BustSequenceActive || EyesUpBusy || WalkOutPending) AddSocialLine(line);
            else lay.AddNpcLineKeepMenu(line);
        }

        bool LowerArtForThisNpc()
        {
            Texture t = activeWindow != null ? WindowPortrait(activeWindow) : null;
            string n = PortraitName(t);
            if (string.IsNullOrEmpty(n) || n.IndexOf(".RCI_", StringComparison.OrdinalIgnoreCase) < 0) return false;   // vanilla faces have no Lower
            return n.IndexOf("_Low", StringComparison.OrdinalIgnoreCase) >= 0 || HasLowArt(n);
        }

        // v0.58.4: portrait state 0.3 s and 1.5 s after a flick or zoom switch (the "invisible square" report).
        float lookDiagA = -1f, lookDiagB = -1f;
        void QueueLookDiag() { lookDiagA = Time.unscaledTime + 0.3f; lookDiagB = Time.unscaledTime + 1.5f; }
        // v0.96.4 breadcrumb: a View-mode click or wheel the look refused, with the reason (at most one line a second).
        float lookBlockedLogAt = -10f; string lookBlockedLast;
        void LookBlockedNote(string why)
        {
            if (!(Input.GetMouseButtonDown(0) || Mathf.Abs(Input.mouseScrollDelta.y) > 0.01f)) return;
            float now = Time.unscaledTime;
            if (why == lookBlockedLast && now - lookBlockedLogAt < 1f) return;
            lookBlockedLast = why; lookBlockedLogAt = now;
            Debug.Log(LogTag + "Look blocked in View mode: " + why + (Moments.Running ? " (moment " + Moments.Name + ", " + Moments.LastPart + ")" : "") + ".");
        }

        void TickLookDiag()
        {
            float now = Time.unscaledTime;
            bool a = lookDiagA > 0f && now >= lookDiagA, b = lookDiagB > 0f && now >= lookDiagB;
            if (!a && !b) return;
            if (a) lookDiagA = -1f; else lookDiagB = -1f;
            Debug.Log(LogTag + string.Format("Portrait look state ({0}, {1}): ", a ? "0.3 s" : "1.5 s", ConversationLayout.PortraitIsLower ? "Lower" : "Upper")
                + InWorldPortrait.DiagState() + string.Format(", panel alpha {0:0.00} | ", LitPanel.Alpha) + InWorldPortrait.DiagSlots());
        }

        bool flickCheckPending;
        void RunFlickCheck()
        {
            flickCheckPending = false;
            SocialContext c = Social.Current;
            if (c == null || !ConversationLayout.PortraitIsLower) return;
            // About the same odds as idling on the Lower portrait; told "eyes up" today = caught again at once.
            string line = c.Npc != null && c.Npc.EyesUp ? LookRule(r => r.LookAgain(c)) : LookRule(r => r.IdleCheck(c));
            if (line != null) SayLookLine(line);
        }

        void Flick(bool toLower)
        {
            SocialContext c = Social.Current;
            bool lower = ConversationLayout.PortraitIsLower;
            if (toLower == lower) return;
            QueueLookDiag();
            if (toLower)
            {
                if (!SocialDp.Available) { Debug.Log(LogTag + "Portrait look: flick down ignored (no Dynamic Portraits)."); return; }
                if (c != null && Web.IsChild(c)) return;   // never for children
                if (!LowerArtForThisNpc()) { Debug.Log(LogTag + "Portrait look: flick down ignored (no Lower art)."); return; }
                Debug.Log(LogTag + "Portrait look: flick down to the Lower portrait.");
                ResetLook("switch");
                RequestLookPan(true);   // v0.58.8 (user): the bust pan, reversed
                flickCheckPending = c != null;   // the look check runs once the pan has arrived
            }
            else
            {
                Debug.Log(LogTag + "Portrait look: flick up to the Upper portrait.");
                ResetLook("switch");
                RequestLookPan(false);   // v0.58.8 (user): the exact bust pan, without the NPC's reaction
            }
        }
    }
}
