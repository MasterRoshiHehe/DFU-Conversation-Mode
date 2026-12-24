// Conversation Mode: Oblivion-style layout for any DaggerfallTalkWindow (vanilla or subclass).
//
// The window's own widgets do the work: our text buttons only press the window's own buttons
// (TriggerMouseClick) or call its own handlers, so vanilla and Advanced Dialogue logic stay intact.
// The window's own buttons are parked off screen (still enabled, so their hotkeys keep working).
//
// Coordinates are the window's 320x200 reference space.
//
//   Tone (top left)                 question preview                 History / Copy to Logbook / Goodbye
//   gold rail + topic list (left)   big portrait, bottom-anchored    Talk / Places / People / Things / Work
//                                   NPC answer as a subtitle                                      NPC name

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;

namespace ConversationMode
{
    public class ConversationLayout
    {
        // ---------------- Layout (320x200) ----------------
        static readonly Rect PortraitRect = new Rect(60, 0, 200, 200);   // full height; stretched to the real screen edges in ApplyAnchors
        static readonly Rect TopicsRect = new Rect(12, 46, 96, 120);
        static readonly Rect RailRect = new Rect(5, 46, 2, 120);
        static readonly Rect HistoryRect = new Rect(14, 6, 176, 158);   // left-anchored script view
        const float HistoryPortraitShift = 70f;  // portrait slides right while History is open
        static readonly Rect NameRect = new Rect(236, 4, 80, 9);   // v0.11.21: name top right
        const float DispositionY = 181f;   // v0.11.21: bottom right, "Disposition" with the number below
        public static bool ShowDisposition = true;   // setting Window > ShowDisposition
        const float SubtitleWidth = 230f;
        const float SubtitleBottom = 185f;
        const float CommandsX = 8f;
        const float GoodbyeY = 191f;   // bottom row; Copy to Logbook and History stack above it
        float topicHeight = 120f;
        const float RightX = 244f, RightW = 72f;
        const float ToneX = 4f, ToneW = 52f;
        // v0.41.4 (user: one text size everywhere): Text > FontSize now scales every label, menus included, so the
        // fixed menu rows grow with it (9 px up to size 1).
        static float RowH { get { return Mathf.Max(9f, Mathf.Ceil(7f * FontSize) + 2f); } }
        // v0.19.0: Window > CategoriesLeft. Categories as a menu in the left list (click in, "< Back" out)
        // instead of the tabs on the right. The topic list then starts one header row lower.
        public static bool CategoriesLeft = true;
        const float LeftHeaderH = 12f;
        static float TopY { get { return TopicsRect.y + (CategoriesLeft ? LeftHeaderH + headerExtra : 0f); } }
        static float headerExtra;   // v0.39.0: the Ask path's sentence wraps over more than one line
        Button catTalk, catAsk, catSocial, catPlaces, catPeople, catThings, catWork, catBack, catAbout, catQuest, catNews, catWhere, catOrgs;
        bool leftTopics;          // left menu: false = category list, true = topics of the chosen category
        string leftTitle = "";

        // Colours
        public static Color ColNormal = new Color(0.86f, 0.80f, 0.64f);
        public static Color ColSelected = new Color(1.00f, 0.86f, 0.30f);
        public static Color ColHover = new Color(1.00f, 1.00f, 0.85f);
        public static Color ColHeader = new Color(0.75f, 0.62f, 0.40f);
        public static Color ColGoodbye = new Color(0.92f, 0.35f, 0.28f);
        public static Color ColRail = new Color(0.80f, 0.64f, 0.30f, 0.9f);
        public static Color Parchment = new Color(0.82f, 0.72f, 0.52f, 0.92f);
        public static Color InkOnParchment = new Color(0.18f, 0.10f, 0.04f);
        public static Color ColSubtitle = new Color(1f, 1f, 0.95f);

        public bool SingleClickAsk = true;
        public bool TalkingHidesUI = true;
        public float TalkingSeconds = 5f;   // legacy, unused since v0.19.11
        public int TalkingTime = 1;         // v0.19.11 Window > TalkingTime: 0 short, 1 medium, 2 long, 3 until clicked
        public static Color ColAction = new Color(0.72f, 0.82f, 1f);   // v0.19.11: *actions* line above the speech
        TextLabel actionLabel;

        // Portraits whose left/right edges are opaque (painted backgrounds) don't blend into the world as a
        // square; they can be stretched or zoomed to the screen width instead.
        public static bool EdgeScan = true;
        public static float SlideFraction;
        public static int PortraitAnchor;     // from PortraitFocus: 0 none, 1 left, 2 right, 3 top, 4 bottom, 5 dynamic
        public static float DynamicLeft, DynamicTop;   // Dynamic anchor: portrait offset, fractions of the screen size (<= 0)
        public static float DynamicZoom = 1f;            // Dynamic anchor: 1 = Fill screen, the furthest zoom-out with no edge showing (user 2026-12-15)
        public static float AnchorCut = 0.25f;   // Top/Bottom/Dynamic: share of the fill overflow cut from the top

        // Fit for a solid-edge portrait; Top/Bottom anchors always get a fit (setting "keep square" -> fill).
        public static int EffectiveFit(bool solid)
        {
            if (PortraitAnchor == 5)
                return 2;   // Dynamic: zoomed past fill, sized in Refresh
            int fit = CurrentFit();
            if (PortraitAnchor >= 3)
                return fit != 0 ? fit : 2;
            return solid ? fit : 0;
        }    // 0 = in place, 1 = just below the screen (slide-in while zooming)

        // Screen rectangle and textures of the portrait as drawn now (for the slide-out after the window closes).
        public bool CapturePortrait(out Rect rect, List<Texture2D> textures)
        {
            rect = new Rect();
            if (mirror == null || mirror.Tex == null || !mirror.Enabled)
                return false;
            rect = mirror.Rectangle;
            textures.Add(mirror.Tex);
            foreach (LitPanel l in mirrorLayers)
                if (l != null && l.Enabled && l.Tex != null)
                    textures.Add(l.Tex);
            return true;
        }
        public static int SolidEdgeFit = 2;   // 0 keep square, 1 stretch to screen, 2 fill screen
        // Fit in use for the portrait shown now: 0 keep, 1 stretch, 2 fill.
        public static int CurrentFit()
        {
            return SolidEdgeFit;
        }
        bool solidEdges;                       // sticky for the conversation once any frame has solid edges
        static readonly Dictionary<Texture, bool> edgeCache = new Dictionary<Texture, bool>();

        // v0.22.8: async GPU readback (ReadPixels stalled the CPU until the GPU caught up, for every new portrait
        // texture, DP animation frames included). Returns false until the answer is back; the caller in the layout
        // re-asks every frame and switches to the solid-edge fit once it is known.
        struct EdgeReq { public RenderTexture rt; public UnityEngine.Rendering.AsyncGPUReadbackRequest req; }
        static readonly Dictionary<Texture, EdgeReq> edgePending = new Dictionary<Texture, EdgeReq>();
        const int EdgeW = 256, EdgeH = 128;

        // v0.23.20: the solid-edge look is per picture; Lower -> Upper (bust) must scan the Upper picture afresh.
        public bool SolidEdgesNow { get { return solidEdges; } }
        public void ResetEdges() { solidEdges = false; }

        // v0.60.9 (audit): finished readbacks nobody asked about again (DP frame/mood switches) are released here.
        internal static void SweepReadbacks(bool all)
        {
            if (edgePending.Count > 0)
            {
                var done = new List<Texture>();
                foreach (var kv in edgePending) if (kv.Key == null || kv.Value.req.done) done.Add(kv.Key);
                foreach (Texture t in done) { EdgeReq p = edgePending[t]; edgePending.Remove(t); if (p.rt != null) RenderTexture.ReleaseTemporary(p.rt); }
            }
            ConversationModeMain.SweepOpaqueReadbacks();
        }

        public static bool HasSolidEdges(Texture tex)
        {
            if (tex == null)
                return false;
            // v0.60.9 (audit): no GPU readback for placeholder textures (tiny or unnamed, e.g. a 64x64 stand-in)
            if (string.IsNullOrEmpty(tex.name) || LitPanel.TooSmall(tex))
                return false;
            bool solid;
            if (edgeCache.TryGetValue(tex, out solid))
                return solid;
            EdgeReq p;
            if (edgePending.TryGetValue(tex, out p))
            {
                if (!p.req.done)
                    return false;
                edgePending.Remove(tex);
                if (p.rt != null) RenderTexture.ReleaseTemporary(p.rt);
                solid = false;
                if (!p.req.hasError)
                {
                    // The outermost column on each side. Solid when the picture is cut off there over more than
                    // a fifth of its height (a painted background, or a body cropped by the frame), or over an
                    // eighth on both sides at once.
                    var px = p.req.GetData<Color32>();
                    int W = EdgeW, H = EdgeH, leftOpaque = 0, rightOpaque = 0;
                    for (int y = 0; y < H; y++)
                    {
                        if (px[y * W].a > 128) leftOpaque++;
                        if (px[y * W + W - 1].a > 128) rightOpaque++;
                    }
                    solid = leftOpaque > H / 5 || rightOpaque > H / 5 || (leftOpaque > H / 8 && rightOpaque > H / 8);
                    Debug.Log("[ConversationMode] Portrait edge scan '" + tex.name + "': left " + leftOpaque + "/" + H + ", right " + rightOpaque + "/" + H + (solid ? " -> solid" : " -> see-through"));
                }
                if (edgeCache.Count > 512) edgeCache.Clear();
                edgeCache[tex] = solid;
                return solid;
            }
            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                edgeCache[tex] = false;
                return false;
            }
            try
            {
                RenderTexture rt = RenderTexture.GetTemporary(EdgeW, EdgeH, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(tex, rt);
                edgePending[tex] = new EdgeReq { rt = rt, req = UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32) };
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ConversationMode] Portrait edge scan failed: " + ex.Message);
                edgeCache[tex] = false;
            }
            return false;
        }

        // "NPC is talking": after a new subtitle everything but portrait, subtitle and name is hidden
        // for TalkingSeconds, or longer while DynamicPortraits still plays a reaction or voice line.
        // A click or key press brings the UI back early.
        bool talking;
        public bool HistoryOpen { get { return history; } }
        public bool IsTalking { get { return talking || (subtitle != null && subtitle.Typing) || SentencesPending; } }
        // v0.93.0: a line still has sentences to show counts as typing (paced speech, bust steps wait for the last one)
        public bool SpeechTyping { get { return (subtitle != null && subtitle.Typing) || SentencesPending; } }

        // ---------------- v0.93.0 ONE SENTENCE PER MESSAGE (global, SentenceSplit.cs) ----------------
        // The newest NPC item of the reply list is cut into sentences here; the subtitle shows them one by one (a click or
        // the reading pause moves on), the item itself stays whole (History = one entry). Setting Text > OneSentencePerMessage.
        public static bool OneSentence = true;
        readonly List<string> sentences = new List<string>();
        int sentIdx;
        float sentTypedAt = -1f, sentShownAt;
        int sentClickFrame = -1;
        bool sentKeepMenu;   // the line was said over the menu: the menu comes back with the last sentence
        string sentNpcKey;
        public bool SentencesPending { get { return sentences.Count > 1 && sentIdx < sentences.Count - 1; } }
        public bool SentenceClickedNow { get { return sentClickFrame == Time.frameCount; } }

        void TickSentences()
        {
            if (sentences.Count < 2 || sentIdx >= sentences.Count - 1) return;
            if (history) { while (sentIdx < sentences.Count - 1) NextSentence(); return; }
            bool click = Time.frameCount > talkingStartFrame + 1 && KeySkip();
            float now = Time.unscaledTime;
            if (subtitle.Typing)
            {
                sentTypedAt = -1f;
                // with the UI kept on screen UpdateTalking does not run: finish the typing here
                if (click && !talking) { subtitle.Complete(); sentClickFrame = Time.frameCount; }
                return;
            }
            bool next;
            string cur = sentences[sentIdx];
            if (TypedLabel.TypingOn)
            {
                if (sentTypedAt < 0f) { sentTypedAt = now; return; }   // a click that finished the typing is no skip
                next = click || now - sentTypedAt >= Mathf.Min(2.5f, 0.6f + 0.02f * cur.Length);
            }
            else next = click || now - sentShownAt >= Mathf.Min(6f, 1.5f + 0.05f * cur.Length);
            if (!next) return;
            if (click) sentClickFrame = Time.frameCount;
            NextSentence();
        }

        void NextSentence()
        {
            sentIdx++;
            string s = sentences[sentIdx];
            subtitle.Text = SubtitleStyle.StyleText(Txt.Clean(s));
            ApplyFont(subtitle);
            talkingChars = s.Length;
            sentTypedAt = -1f;
            sentShownAt = Time.unscaledTime;
            subtitle.Begin(sentNpcKey, 0.05f);
            if (talking) { talkingUntil = Time.unscaledTime + TalkSeconds(); talkingStartFrame = Time.frameCount; }
            if (sentIdx >= sentences.Count - 1 && sentKeepMenu)
            {
                // v0.32.2 said over the menu: as before, but at the last sentence
                sentKeepMenu = false;
                keepMenuLine = true;
                keepMenuUntil = -1f;
                if (talking) { StopTalking(); SyncRows(); UpdateHistory(); ApplyLeftMenu(); }
            }
        }
        float talkingUntil;
        int talkingStartFrame;
        readonly Dictionary<BaseScreenComponent, bool> talkSnapshot = new Dictionary<BaseScreenComponent, bool>();

        // ---------------- State ----------------
        readonly object window;
        Panel mainPanel;
        Panel portrait;
        LitPanel mirror;
        ListBox topics, replies;
        TypedLabel subtitle;
        public static TypedLabel Subtitle;   // v0.29.0: read by the lip sync
        public Texture PortraitTexture { get { return mirror != null ? mirror.Tex : null; } }
        Panel rail;
        Button origTellMeAbout, origWhereIs, origLocation, origPerson, origThings, origWork;
        Button origPolite, origNormal, origBlunt, origOkay, origLogbook, origGoodbye;
        Button tabTalk, tabAsk, tabSocial, tabPlaces, tabPeople, tabThings, tabWork;
        Button tonePolite, toneNormal, toneBlunt;
        Button btnHistory, btnLogbook, btnGoodbye;
        Button convUp, convDown;
        readonly List<LitPanel> mirrorLayers = new List<LitPanel>();
        readonly Dictionary<Button, TextLabel> labels = new Dictionary<Button, TextLabel>();
        readonly List<BaseScreenComponent> added = new List<BaseScreenComponent>();
        readonly List<Saved> saved = new List<Saved>();
        // Edge anchoring: the window is a 320x200 panel centred on screen, so on a wide screen there is
        // empty space left and right of it. These components are pushed out by that space every frame.
        readonly List<KeyValuePair<BaseScreenComponent, Vector2>> anchoredLeft = new List<KeyValuePair<BaseScreenComponent, Vector2>>();
        readonly List<KeyValuePair<BaseScreenComponent, Vector2>> anchoredRight = new List<KeyValuePair<BaseScreenComponent, Vector2>>();
        HorizontalAlignment savedNameAlign;
        TextLabel nameLabelRef;
        TextLabel dispositionLabel, dispositionValue;
        TextLabel goldTop;                       // v0.68.11 (user): the held gold, top centre, on the donation amount page
        public static bool GoldHud;              // set by the donation amount page (ServiceFollowUp.cs), cleared with the response rows
        int goldTopShown = int.MinValue;
        int dispositionShown = int.MinValue;
        // v0.60.5 (user): a disposition change makes the readout glow red/green and shake (left-right when it drops,
        // up-down when it rises) instead of "they are angrier" notices. Window > DispositionFeedback.
        public static bool DispFeedbackOn = true;
        float dispAnimT = -1f; int dispAnimSign;
        bool history;
        // History: our own script-style view of the window's conversation list (the list itself stays
        // hidden so the logbook and Advanced Dialogue keep using it untouched).
        Panel historyArea;
        readonly List<TextLabel> historyLines = new List<TextLabel>();
        int historyCount = -1;
        int historyFirst;
        int historySelected = -1;
        bool historyWasOpen;
        float portraitShift;
        TextLabel toneHeader;
        // v0.23.12 (user): ONE "Meta" line for everything that is not speech: skill checks, notices (bought ale ...)
        // and the quest offer's travel info. It sits where the quest info used to be (right side, y 62).
        string feedbackText;
        string questMeta = "";
        string metaShown;
        float feedbackStart = -100f;
        float feedbackSeconds = ToneFeedback.ShowSeconds;
        Color feedbackColor;
        static string pendingNotice;
        // v0.22.2: a message box caught over the conversation is shown in the readout slot (gold, longer).
        // v0.42.1 (user): popup-style notices go to the meta feed on the right.
        public static void Notice(string text) { Meta(text, MetaGold); }

        // ---------------- Meta feed (v0.42.1, user) ----------------
        // What just happened to the player, on the right above the disposition: "Paid 40 gold", "Slapped for 6 damage",
        // "Dodged the slap"... Any feature posts with Meta(text, colour). Newest at the bottom, fades after FeedSeconds.
        // With no conversation open (or Window > MetaFeed off) the line goes to the game's HUD text instead.
        public static bool MetaFeedOn = true;   // Window > MetaFeed
        // v0.58.9 (tester idea, user's fallback for the vignette): darkened see-through boxes behind each block of text.
        public static bool BoxBacks = false;   // v0.60.1 (user): parked, off       // Window > BoxBackgrounds
        public static float BoxBackAlpha = 0.45f; // Window > BoxBackgroundStrength
        readonly List<Panel> boxBacks = new List<Panel>();
        readonly bool[] boxLogged = new bool[7];
        public static readonly Color MetaGold = new Color(0.95f, 0.82f, 0.40f);
        public static readonly Color MetaBad = new Color(0.92f, 0.52f, 0.45f);
        public static readonly Color MetaGood = new Color(0.62f, 0.86f, 0.55f);
        public static readonly Color MetaInfo = new Color(0.80f, 0.80f, 0.78f);
        struct MetaLine { public string Text; public Color Col; public float At; public string Slot; }   // v0.86.2: Slot = one line replaced in place (hover)
        static readonly List<MetaLine> metaLines = new List<MetaLine>();
        static float lastRefreshAny = -10f;
        const int FeedMax = 5;
        const float FeedSeconds = 10f;
        // v0.49.3 (user): the feed sat mid-screen on the right, newest lowest.
        // v0.95.4 (user 12-22 17:25): the feed moves to the top centre, where the held gold shows (below the gold
        // while it is up), newest lowest; the middle of the right side is for the timed replies now.
        const float FeedTopY = 4f;
        readonly List<TextLabel> feedLabels = new List<TextLabel>();

        // v0.58.6 (user): notices from the last conversation don't carry into the next one.
        public static void ClearMeta() { metaLines.Clear(); }

        public static void Meta(string text, Color col)
        {
            if (string.IsNullOrEmpty(text)) return;
            bool open = Time.realtimeSinceStartup - lastRefreshAny < 0.5f;
            Debug.Log("[ConversationMode] Meta: " + text + (open && MetaFeedOn ? "" : " (HUD)"));
            if (!open || !MetaFeedOn)
            {
                try { DaggerfallUI.AddHUDText(text); } catch { }
                return;
            }
            metaLines.Add(new MetaLine { Text = text, Col = col, At = Time.realtimeSinceStartup });
            if (metaLines.Count > 12) metaLines.RemoveAt(0);
        }

        // v0.86.2 (user 06:28): ONE line per slot, replaced in place (no stack, no scrolling), held while the slot is live.
        public static void MetaSlot(string slot, string text, Color col)
        {
            float now = Time.realtimeSinceStartup;
            int i = metaLines.FindIndex(m => m.Slot == slot);
            if (string.IsNullOrEmpty(text)) { if (i >= 0) metaLines.RemoveAt(i); return; }
            if (i >= 0)
            {
                MetaLine m = metaLines[i];
                if (m.Text != text) { m.Text = text; m.Col = col; }
                m.At = Mathf.Max(m.At, now - 1f);   // held: never fades while live (fade-in done once)
                metaLines[i] = m;
                return;
            }
            metaLines.Add(new MetaLine { Text = text, Col = col, At = now, Slot = slot });
            if (metaLines.Count > 12) metaLines.RemoveAt(0);
        }

        void BuildMetaFeed()
        {
            feedLabels.Clear();
            for (int i = 0; i < FeedMax; i++)
            {
                TextLabel l = Label("", new Vector2(158f, FeedTopY + i * RowH), ColNormal);
                l.Enabled = false;
                feedLabels.Add(l);
            }
        }

        void UpdateMetaFeed()
        {
            lastRefreshAny = Time.realtimeSinceStartup;
            if (feedLabels.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            for (int r = metaLines.Count - 1; r >= 0; r--)   // v0.92.2 perf: was RemoveAll with a new closure every frame
                if (now - metaLines[r].At > FeedSeconds) metaLines.RemoveAt(r);
            int n = Mathf.Min(FeedMax, metaLines.Count);
            float top = FeedTopY + (goldTop != null && goldTop.Enabled ? RowH : 0f);   // below the held gold while it shows
            for (int i = 0; i < feedLabels.Count; i++)
            {
                TextLabel l = feedLabels[i];
                int mi = metaLines.Count - n + (i - (FeedMax - n));   // bottom-aligned: the newest sits lowest
                bool on = !history && MetaFeedOn && i >= FeedMax - n && mi >= 0 && mi < metaLines.Count;
                if (!on) { l.Enabled = false; continue; }
                MetaLine m = metaLines[mi];
                string t = Txt.NoCaps(Txt.Clean(m.Text));
                if (l.Text != t) l.Text = t;
                Color c = m.Col;
                c.a = Mathf.Clamp01(Mathf.Min((now - m.At) / 0.25f, (FeedSeconds - (now - m.At)) / 1.0f));
                l.TextColor = c;
                l.ShadowColor = new Color(0f, 0f, 0f, 0.9f * c.a);
                l.Enabled = true;
                l.Position = new Vector2(158f - l.TextWidth * 0.5f, top + (i - (FeedMax - n)) * RowH);   // top centre, oldest at the top
            }
        }

        // v0.42.1 (user): a line that opens a further menu never ends in a bare "." but in "...".
        public static string Lead(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string t = s.TrimEnd();
            if (t.EndsWith(".") && !t.EndsWith("...")) return t.TrimEnd('.') + "...";
            return t;
        }
        const float NoticeSeconds = 5f;
        // Own topic rows: each row shows the full line the player will say, wrapped.
        Row hoverMetaNow, hoverMetaRow;   // v0.85.11
        class Row { public Button button; public TextLabel label; public string raw, full, shown, key; public int lines = -1; public int about = -1; public int src = -1; public int kind; public bool org, isNew, grey; public string side, hoverMeta; public TextLabel sideLabel; public int score; public TalkManager.ListItem item; public Action act; }   // kind: 0 topic, 1 about, 2 organisation row, 3 back, 4 social act, 6 contextual response

        // v0.22.5 (user, Oblivion style): questions this NPC has already answered are drawn grey. Remembered per NPC
        // v0.67.19: saved with the game (GameMemory.cs), so a loaded save or another character never sees another run's marks.
        public static Color ColAsked = new Color(0.56f, 0.54f, 0.50f);
        internal static readonly Dictionary<string, HashSet<string>> asked = new Dictionary<string, HashSet<string>>();
        internal static readonly Dictionary<string, int> askedDay = new Dictionary<string, int>();   // last day a question was marked

        static HashSet<string> AskedSet(bool create)
        {
            string npc = TalkManager.Instance != null ? Social.NpcKey(TalkManager.Instance) : null;
            if (npc == null) return null;
            HashSet<string> h;
            if (!asked.TryGetValue(npc, out h) && create) { h = new HashSet<string>(); asked[npc] = h; }
            return h;
        }

        static bool WasAsked(string key)
        {
            if (key == null) return false;
            HashSet<string> h = AskedSet(false);
            return h != null && h.Contains(key);
        }

        static void MarkAsked(string key)
        {
            if (key == null) return;
            HashSet<string> h = AskedSet(true);
            if (h != null) h.Add(key);
            string npc = TalkManager.Instance != null ? Social.NpcKey(TalkManager.Instance) : null;
            if (npc != null) askedDay[npc] = Social.Today();   // v0.67.19: saved with the game (GameMemory), pruned by age
        }

        static void UnmarkAsked(string key)
        {
            if (key == null) return;
            HashSet<string> h = AskedSet(false);
            if (h != null) h.Remove(key);
        }

        string FirstTopicKey(TalkManager.QuestionType qt)
        {
            try
            {
                List<TalkManager.ListItem> list = Reflect.Field<object>(window, "listCurrentTopics") as List<TalkManager.ListItem>;
                if (list != null) foreach (TalkManager.ListItem it in list) if (it != null && it.type == TalkManager.ListItemType.Item && it.questionType == qt) return TopicKey(it);
                // the Tell-me-about list may not be the current one: the Where-am-I topic's key is fixed
                return qt == TalkManager.QuestionType.WhereAmI ? whereKey : null;
            }
            catch { return null; }
        }
        static string whereKey;

        static string TopicKey(TalkManager.ListItem item)
        {
            return item != null && item.type == TalkManager.ListItemType.Item ? item.questionType + "|" + item.caption : null;
        }
        readonly List<Row> rows = new List<Row>();
        Panel topicArea;
        Button rowsUp, rowsDown;
        object lastTopicList;
        int lastTopicCount = -1;
        string lastTone;
        int firstRow;
        int selectedRow = int.MinValue;
        bool keepScroll;
        int servicesVersion = -1;
        readonly List<Button> serviceButtons = new List<Button>();

        struct Saved
        {
            public BaseScreenComponent c;
            public Vector2 pos, size;
            public bool enabled;
            public Color backColor;
        }

        public string MissingField { get; private set; }

        public ConversationLayout(object window)
        {
            this.window = window;
        }

        static readonly string[] Required =
        {
            "mainPanel", "panelPortrait", "panelNameNPC", "labelNameNPC", "textlabelPlayerSays",
            "listboxTopic", "listboxConversation",
            "buttonTellMeAbout", "buttonWhereIs", "buttonCategoryLocation", "buttonCategoryPerson",
            "buttonCategoryThings", "buttonCategoryWork", "buttonOkay", "buttonGoodbye", "buttonLogbook",
            "buttonCheckboxTonePolite", "buttonCheckboxToneNormal", "buttonCheckboxToneBlunt", "panelTone",
            "verticalScrollBarTopic", "horizontalSliderTopic", "verticalScrollBarConversation",
            "buttonTopicUp", "buttonTopicDown", "buttonTopicLeft", "buttonTopicRight",
            "buttonConversationUp", "buttonConversationDown",
        };

        // Returns false (and changes nothing) if any widget is missing.
        public bool Apply()
        {
            foreach (string f in Required)
            {
                if (Reflect.Field<object>(window, f) == null)
                {
                    MissingField = f;
                    return false;
                }
            }

            FreezeWatch.Step("layout L446");
            mainPanel = F<Panel>("mainPanel");
            FreezeWatch.Step("layout L448");
            mainPanel.BackgroundTexture = null;
            FreezeWatch.Step("layout L450");
            mainPanel.BackgroundColor = Color.clear;

            // ---- Portrait: hidden vanilla-size panel (DynamicPortraits keeps animating it) + big mirror,
            // inserted as mainPanel's first child so all text draws over it.
            FreezeWatch.Step("layout L455");
            portrait = F<Panel>("panelPortrait");
            FreezeWatch.Step("layout L457");
            Save(portrait);
            FreezeWatch.Step("layout L459");
            if (portrait.Tag == null)
                portrait.Tag = ConversationModeMain.PortraitTag;
            FreezeWatch.Step("layout L462");
            portrait.Enabled = false;
            FreezeWatch.Step("layout L464");
            mirror = new LitPanel();
            FreezeWatch.Step("layout L466");
            mirror.Position = PortraitRect.position;
            FreezeWatch.Step("layout L468");
            mirror.Size = PortraitRect.size;
            FreezeWatch.Step("layout L470");
            mirror.BackgroundTextureLayout = BackgroundLayout.StretchToFill;
            FreezeWatch.Step("layout L472");
            mirror.MouthTarget = true;   // v0.29.0 lip sync
            var children = new List<BaseScreenComponent>();
            FreezeWatch.Step("layout L475");
            foreach (BaseScreenComponent c in mainPanel.Components) children.Add(c);
            FreezeWatch.Step("layout L477");
            mainPanel.Components.Clear();
            FreezeWatch.Step("layout L479");
            mainPanel.Components.Add(mirror);
            FreezeWatch.Step("layout L481");
            foreach (BaseScreenComponent c in children) mainPanel.Components.Add(c);
            FreezeWatch.Step("layout L483");
            boxBacks.Clear();
            FreezeWatch.Step("layout L485");
            for (int i = 0; i < boxLogged.Length; i++) boxLogged[i] = false;
            FreezeWatch.Step("layout L487");
            for (int i = 0; i < 7; i++)   // v0.58.9: above the portrait, below all text
            {
                Panel bb = new Panel();
                bb.Enabled = false;
                bb.BackgroundColor = Color.clear;
                Add(bb);
                boxBacks.Add(bb);
            }

            // ---- Name, bottom right
            FreezeWatch.Step("layout L498");
            Panel namePanel = F<Panel>("panelNameNPC");
            FreezeWatch.Step("layout L500");
            TextLabel nameLabel = F<TextLabel>("labelNameNPC");
            FreezeWatch.Step("layout L502");
            Move(namePanel, NameRect.position, NameRect.size);
            FreezeWatch.Step("layout L504");
            Move(nameLabel, Vector2.zero, NameRect.size);
            FreezeWatch.Step("layout L506");
            nameLabel.TextColor = ColSelected;
            FreezeWatch.Step("layout L508");
            nameLabel.ShadowPosition = new Vector2(1, 1);
            FreezeWatch.Step("layout L510");
            nameLabelRef = nameLabel;
            FreezeWatch.Step("layout L512");
            savedNameAlign = nameLabel.HorizontalAlignment;
            FreezeWatch.Step("layout L514");
            nameLabel.HorizontalAlignment = HorizontalAlignment.Right;
            FreezeWatch.Step("layout L516");
            AnchorRight(namePanel);

            // ---- Question preview, top centre
            // The question now lives in the topic rows themselves.
            FreezeWatch.Step("layout L521");
            Hide(F<TextLabel>("textlabelPlayerSays"));

            // ---- Park the window's own buttons off screen (handlers and hotkeys stay live)
            FreezeWatch.Step("layout L525");
            origTellMeAbout = Park("buttonTellMeAbout");
            FreezeWatch.Step("layout L527");
            origWhereIs = Park("buttonWhereIs");
            FreezeWatch.Step("layout L529");
            origLocation = Park("buttonCategoryLocation");
            FreezeWatch.Step("layout L531");
            origPerson = Park("buttonCategoryPerson");
            FreezeWatch.Step("layout L533");
            origThings = Park("buttonCategoryThings");
            FreezeWatch.Step("layout L535");
            origWork = Park("buttonCategoryWork");
            FreezeWatch.Step("layout L537");
            origPolite = Park("buttonCheckboxTonePolite");
            FreezeWatch.Step("layout L539");
            origNormal = Park("buttonCheckboxToneNormal");
            FreezeWatch.Step("layout L541");
            origBlunt = Park("buttonCheckboxToneBlunt");
            FreezeWatch.Step("layout L543");
            origOkay = Park("buttonOkay");
            FreezeWatch.Step("layout L545");
            origLogbook = Park("buttonLogbook");
            FreezeWatch.Step("layout L547");
            origGoodbye = Park("buttonGoodbye");
            FreezeWatch.Step("layout L549");
            Hide(F<BaseScreenComponent>("panelTone"));

            // ---- Topic list, left, with a gold rail
            // The window's own list stays as the data source (select + use), but is not drawn.
            FreezeWatch.Step("layout L554");
            topics = F<ListBox>("listboxTopic");
            FreezeWatch.Step("layout L556");
            Hide(topics);
            FreezeWatch.Step("layout L558");
            topicArea = new Panel();
            FreezeWatch.Step("layout L560");
            topicArea.Position = new Vector2(TopicsRect.x, TopY);
            FreezeWatch.Step("layout L562");
            topicArea.Size = new Vector2(RowMaxWidth, TopicsRect.height);
            FreezeWatch.Step("layout L564");
            topicArea.OnMouseScrollUp += (s) => ScrollRows(-1);
            FreezeWatch.Step("layout L566");
            topicArea.OnMouseScrollDown += (s) => ScrollRows(1);
            FreezeWatch.Step("layout L568");
            Add(topicArea);
            FreezeWatch.Step("layout L570");
            AnchorLeft(topicArea);
            FreezeWatch.Step("layout L572");
            rail = new Panel();
            FreezeWatch.Step("layout L574");
            rail.Position = new Vector2(RailRect.x, TopY);
            FreezeWatch.Step("layout L576");
            rail.Size = RailRect.size;
            FreezeWatch.Step("layout L578");
            rail.BackgroundColor = ColRail;
            FreezeWatch.Step("layout L580");
            Add(rail);
            FreezeWatch.Step("layout L582");
            AnchorLeft(rail);
            FreezeWatch.Step("layout L584");
            Button up = F<Button>("buttonTopicUp"), down = F<Button>("buttonTopicDown");
            FreezeWatch.Step("layout L586");
            Hide(up);
            FreezeWatch.Step("layout L588");
            Hide(down);
            FreezeWatch.Step("layout L590");
            rowsUp = ArrowButton(up, new Vector2(RailRect.x - 2.5f, TopY - 13), -1);
            FreezeWatch.Step("layout L592");
            rowsDown = ArrowButton(down, new Vector2(RailRect.x - 2.5f, RailRect.yMax + 1), 1);
            FreezeWatch.Step("layout L594");
            AnchorLeft(rowsUp);
            FreezeWatch.Step("layout L596");
            AnchorLeft(rowsDown);
            FreezeWatch.Step("layout L598");
            Hide(F<BaseScreenComponent>("verticalScrollBarTopic"));
            FreezeWatch.Step("layout L600");
            Hide(F<BaseScreenComponent>("horizontalSliderTopic"));
            FreezeWatch.Step("layout L602");
            Hide(F<Button>("buttonTopicLeft"));
            FreezeWatch.Step("layout L604");
            Hide(F<Button>("buttonTopicRight"));

            // ---- Tone, top left (placeholder for the persuasion-style wheel)
            FreezeWatch.Step("layout L608");
            toneHeader = Label("Tone", new Vector2(ToneX, 4), ColHeader);
            FreezeWatch.Step("layout L610");
            AnchorLeft(toneHeader);
            FreezeWatch.Step("layout L612");
            float y = 13;
            FreezeWatch.Step("layout L614");
            tonePolite = OwnButton("Polite", ToneX + 4, y, ToneW, () => ToneClick(0, origPolite)); y += RowH;
            FreezeWatch.Step("layout L616");
            toneNormal = OwnButton("Normal", ToneX + 4, y, ToneW, () => ToneClick(1, origNormal)); y += RowH;
            FreezeWatch.Step("layout L618");
            toneBlunt = OwnButton("Blunt", ToneX + 4, y, ToneW, () => ToneClick(2, origBlunt));
            FreezeWatch.Step("layout L620");
            AnchorLeft(tonePolite); AnchorLeft(toneNormal); AnchorLeft(toneBlunt);
            FreezeWatch.Step("layout L622");
            BuildModeStrip();   // v0.57.0 Talk / View / Interact

            // ---- Bottom left, under the topics: history, logbook, goodbye
            FreezeWatch.Step("layout L626");
            btnHistory = OwnButton("History", CommandsX, GoodbyeY - 2 * RowH, 0, () => { history = !history; });
            FreezeWatch.Step("layout L628");
            btnLogbook = OwnButton("Copy to Logbook", CommandsX, GoodbyeY - RowH, 0, CopyToLogbook);
            FreezeWatch.Step("layout L630");
            btnLogbook.OnRightMouseClick += (s, p) => Reflect.Invoke(window, "ButtonLogbook_OnRightMouseClick", origLogbook, Vector2.zero);
            FreezeWatch.Step("layout L632");
            btnGoodbye = OwnButton("Goodbye", CommandsX, GoodbyeY, 0, () => Press(origGoodbye));
            FreezeWatch.Step("layout L634");
            AnchorLeft(btnHistory); AnchorLeft(btnLogbook); AnchorLeft(btnGoodbye);

            // ---- Right: topic categories
            FreezeWatch.Step("layout L638");
            y = 62;
            FreezeWatch.Step("layout L640");
            tabTalk = OwnButton("Talk", RightX, y, RightW, () => { SetAsk(false); Press(origTellMeAbout); Remember("Talk"); }); y += RowH;
            FreezeWatch.Step("layout L642");
            tabAsk = OwnButton("Ask", RightX, y, RightW, () => { SetAsk(true); Press(origTellMeAbout); Remember("Ask"); }); y += RowH;
            FreezeWatch.Step("layout L644");
            tabSocial = OwnButton("Social", RightX, y, RightW, () => { SetMode(false, true); Press(origTellMeAbout); Remember("Social"); }); y += RowH + 3;
            FreezeWatch.Step("layout L646");
            tabPlaces = OwnButton("Places", RightX, y, RightW, () => { SetAsk(false); Press(origWhereIs); Press(origLocation); Remember("Places"); }); y += RowH;
            FreezeWatch.Step("layout L648");
            tabPeople = OwnButton("People", RightX, y, RightW, () => { SetAsk(false); Press(origWhereIs); Press(origPerson); Remember("People"); }); y += RowH;
            FreezeWatch.Step("layout L650");
            tabThings = OwnButton("Things", RightX, y, RightW, () => { SetAsk(false); Press(origWhereIs); Press(origThings); Remember("Things"); }); y += RowH + 3;
            FreezeWatch.Step("layout L652");
            tabWork = OwnButton("Work", RightX, y, RightW, () => { SetAsk(false); Press(origWhereIs); Press(origWork); Press(origOkay); });
            FreezeWatch.Step("layout L654");
            foreach (Button b in new[] { tabTalk, tabAsk, tabSocial, tabPlaces, tabPeople, tabThings, tabWork })
            {
                labels[b].HorizontalAlignment = HorizontalAlignment.Right;
                AnchorRight(b);
            }

            // ---- v0.19.0: the same categories as a menu in the left list
            FreezeWatch.Step("layout L662");
            y = TopicsRect.y;
            FreezeWatch.Step("layout L664");
            float cx = TopicsRect.x;
            // v0.39.0 (user): Talk and Social are one category; Ask opens a path worded by the tone ("Can I ask you
            // about..." > "the directions to..." > "a pawn shop named..." > the name) holding you / Places / People /
            // Things / Work.
            FreezeWatch.Step("layout L669");
            catTalk = OwnButton("Talk", cx, y, RightW, () => EnterCategory("Social", origTellMeAbout, null)); y += RowH;
            FreezeWatch.Step("layout L671");
            catAsk = OwnButton("Ask", cx, y, RightW, OpenAskMenu); y += RowH;
            FreezeWatch.Step("layout L673");
            catSocial = OwnButton("Social", cx, y, RightW, () => EnterCategory("Social", origTellMeAbout, null)); y += RowH + 3;
            FreezeWatch.Step("layout L675");
            catPlaces = OwnButton("Places", cx, y, RightW, () => EnterAskSub("Places", origWhereIs, origLocation)); y += RowH;
            FreezeWatch.Step("layout L677");
            catPeople = OwnButton("People", cx, y, RightW, () => EnterAskSub("People", origWhereIs, origPerson)); y += RowH;
            FreezeWatch.Step("layout L679");
            catThings = OwnButton("Things", cx, y, RightW, () => EnterAskSub("Things", origWhereIs, origThings)); y += RowH + 3;
            FreezeWatch.Step("layout L681");
            catWork = OwnButton("Work", cx, y, RightW, AskWork); y += RowH;
            FreezeWatch.Step("layout L683");
            catAbout = OwnButton("you...", cx, y, RightW, () => EnterAskSub("Ask", origTellMeAbout, null));
            FreezeWatch.Step("layout L685");
            catQuest = OwnButton("tasks", cx, y, RightW, AskQuest);
            // v0.39.5 (user): the Talk list's news / where am I / organisations are steps of the Ask path too.
            FreezeWatch.Step("layout L688");
            catNews = OwnButton("news", cx, y, RightW, () => AskTalkItem(TalkManager.QuestionType.News, "News"));
            FreezeWatch.Step("layout L690");
            catWhere = OwnButton("place", cx, y, RightW, () => AskTalkItem(TalkManager.QuestionType.WhereAmI, "Where"));
            FreezeWatch.Step("layout L692");
            catOrgs = OwnButton("orgs", cx, y, RightW, () => { EnterAskSub("Orgs", origTellMeAbout, null); orgOpen = true; });
            FreezeWatch.Step("layout L694");
            catBack = OwnButton("< Back", cx, TopicsRect.y, RightW, BackClicked);
            FreezeWatch.Step("layout L696");
            TextLabel backLabel = labels[catBack];
            FreezeWatch.Step("layout L698");
            backLabel.WrapText = true;
            FreezeWatch.Step("layout L700");
            backLabel.WrapWords = true;
            FreezeWatch.Step("layout L702");
            backLabel.MaxWidth = (int)RowMaxWidth;
            FreezeWatch.Step("layout L704");
            foreach (Button b in new[] { catTalk, catAsk, catSocial, catPlaces, catPeople, catThings, catWork, catAbout, catQuest, catNews, catWhere, catOrgs, catBack })
                AnchorLeft(b);

            // ---- Conversation history (only in History mode); the newest answer is the subtitle
            FreezeWatch.Step("layout L709");
            replies = F<ListBox>("listboxConversation");
            FreezeWatch.Step("layout L711");
            Hide(replies);
            FreezeWatch.Step("layout L713");
            convUp = F<Button>("buttonConversationUp");
            FreezeWatch.Step("layout L715");
            convDown = F<Button>("buttonConversationDown");
            FreezeWatch.Step("layout L717");
            Hide(convUp);
            FreezeWatch.Step("layout L719");
            Hide(convDown);
            FreezeWatch.Step("layout L721");
            historyArea = new Panel();
            FreezeWatch.Step("layout L723");
            historyArea.Position = HistoryRect.position;
            FreezeWatch.Step("layout L725");
            historyArea.Size = HistoryRect.size;
            FreezeWatch.Step("layout L727");
            historyArea.OnMouseScrollUp += (s) => ScrollHistory(-1);
            FreezeWatch.Step("layout L729");
            historyArea.OnMouseScrollDown += (s) => ScrollHistory(1);
            FreezeWatch.Step("layout L731");
            Add(historyArea);
            FreezeWatch.Step("layout L733");
            AnchorLeft(historyArea);
            FreezeWatch.Step("layout L735");
            BuildOfferWidgets();
            FreezeWatch.Step("layout L737");
            Hide(F<BaseScreenComponent>("verticalScrollBarConversation"));

            // Disposition, top right (the value DynamicPortraits uses for happy / neutral / angry).
            FreezeWatch.Step("layout L741");
            dispositionLabel = Label("Disposition", new Vector2(316 - 40, DispositionY), ColHeader);
            FreezeWatch.Step("layout L743");
            AnchorRight(dispositionLabel);
            FreezeWatch.Step("layout L745");
            dispositionValue = Label("", new Vector2(316 - 10, DispositionY + RowH), ColNormal);
            FreezeWatch.Step("layout L747");
            AnchorRight(dispositionValue);
            goldTop = Label("", new Vector2(158f, 4f), ColHeader);
            goldTop.Enabled = false;
            FreezeWatch.Step("layout L749");
            dispositionShown = int.MinValue;
            FreezeWatch.Step("layout L751");
            BuildKnownInfo();
            FreezeWatch.Step("layout L753");
            BuildMetaFeed();
            FreezeWatch.Step("layout L755");
            ResetGreetingHold();

            FreezeWatch.Step("layout L758");
            subtitle = new TypedLabel();
            FreezeWatch.Step("layout L760");
            Subtitle = subtitle;
            FreezeWatch.Step("layout L762");
            subtitle.WrapText = true;
            FreezeWatch.Step("layout L764");
            subtitle.WrapWords = true;
            FreezeWatch.Step("layout L766");
            subtitle.MaxWidth = (int)SubtitleWidth;
            FreezeWatch.Step("layout L768");
            sizedLabels.Add(subtitle);
            FreezeWatch.Step("layout L770");
            subtitle.HorizontalTextAlignment = TextLabel.HorizontalTextAlignmentSetting.Center;
            FreezeWatch.Step("layout L772");
            subtitle.TextColor = ColSubtitle;
            FreezeWatch.Step("layout L774");
            subtitle.ShadowPosition = new Vector2(1, 1);
            FreezeWatch.Step("layout L776");
            subtitle.ShadowColor = new Color(0, 0, 0, 0.9f);
            FreezeWatch.Step("layout L778");
            Add(subtitle);

            FreezeWatch.Step("layout L781");
            actionLabel = new TextLabel();
            FreezeWatch.Step("layout L783");
            actionLabel.WrapText = true;
            FreezeWatch.Step("layout L785");
            actionLabel.WrapWords = true;
            FreezeWatch.Step("layout L787");
            actionLabel.MaxWidth = (int)SubtitleWidth;
            FreezeWatch.Step("layout L789");
            sizedLabels.Add(actionLabel);
            FreezeWatch.Step("layout L791");
            actionLabel.HorizontalTextAlignment = TextLabel.HorizontalTextAlignmentSetting.Center;
            FreezeWatch.Step("layout L793");
            actionLabel.TextColor = ColAction;
            FreezeWatch.Step("layout L795");
            actionLabel.ShadowPosition = new Vector2(1, 1);
            FreezeWatch.Step("layout L797");
            actionLabel.ShadowColor = new Color(0, 0, 0, 0.9f);
            FreezeWatch.Step("layout L799");
            actionLabel.Enabled = false;
            FreezeWatch.Step("layout L801");
            Add(actionLabel);

            FreezeWatch.Step("layout L804");
            Refresh();
            return true;
        }

        float lastRefreshReal = -1f;

        // Called every frame while the window is open.
        public void Refresh()
        {
            if (mainPanel == null)
                return;
            FreezeWatch.Beat(true);   // the talk window's own update also counts as a live frame

            FreezeWatch.Step("layout SyncPortrait");
            SyncPortrait();
            FreezeWatch.Step("layout L820");
            UpdateDisposition();
            FreezeWatch.Step("layout L822");
            UpdateKnownInfo();
            FreezeWatch.Step("layout L824");
            UpdateMetaFeed();
            FreezeWatch.Step("layout quick replies");
            UpdateQuickPanel();   // v0.95.0
            FreezeWatch.Step("layout L826");
            UpdateFeedback();
            FreezeWatch.Step("layout L828");
            ApplyAnchors();

            FreezeWatch.Step("layout services");
            if (servicesVersion != ConversationModeMain.ServicesVersion)
                RebuildServices();
            FreezeWatch.Step("layout SyncRows");
            SyncRows();
            FreezeWatch.Step("layout L836");
            UpdateLowerGreeting();
            FreezeWatch.Step("layout L838");
            float nowReal = Time.realtimeSinceStartup;
            FreezeWatch.Step("layout L840");
            if (lastRefreshReal > 0f && nowReal - lastRefreshReal > 0.15f && subtitle != null)
                subtitle.SkipLostTime(nowReal - lastRefreshReal - 1f / 60f);
            FreezeWatch.Step("layout L843");
            lastRefreshReal = nowReal;
            FreezeWatch.Step("layout subtitle");
            UpdateSubtitle();
            FreezeWatch.Step("layout L847");
            fontsChanged = false;
            FreezeWatch.Step("layout L849");
            ApplyFontsUnder(mainPanel, 0);
            FreezeWatch.Step("layout L851");
            if (fontsChanged)
            {
                dispositionShown = int.MinValue;
                servicesVersion = -1;   // v0.24.3: the icon row sits right of the command buttons, whose width follows the font
            }   // re-anchor the right-aligned disposition with the new widths

            FreezeWatch.Step("layout L858");
            replies.Enabled = false;
            FreezeWatch.Step("layout L860");
            convUp.Enabled = false;
            FreezeWatch.Step("layout L862");
            convDown.Enabled = false;
            FreezeWatch.Step("layout history");
            UpdateHistory();

            FreezeWatch.Step("layout L867");
            string option = Reflect.Value(window, "selectedTalkOption");
            FreezeWatch.Step("layout L869");
            string category = Reflect.Value(window, "selectedTalkCategory");
            FreezeWatch.Step("layout L871");
            string tone = Reflect.Value(window, "selectedTalkTone");
            FreezeWatch.Step("layout L873");
            bool tellMe = option == "TellMeAbout";
            FreezeWatch.Step("layout L875");
            Paint(tabTalk, tellMe && !askMode && !socialMode);
            FreezeWatch.Step("layout L877");
            Paint(tabAsk, tellMe && askMode);
            FreezeWatch.Step("layout L879");
            Paint(tabSocial, tellMe && socialMode);
            FreezeWatch.Step("layout L881");
            Paint(tabPlaces, !tellMe && category == "Location");
            FreezeWatch.Step("layout L883");
            Paint(tabPeople, !tellMe && category == "People");
            FreezeWatch.Step("layout L885");
            Paint(tabThings, !tellMe && category == "Things");
            FreezeWatch.Step("layout L887");
            Paint(tabWork, !tellMe && category == "Work");
            FreezeWatch.Step("layout L889");
            Paint(tonePolite, tone == "Polite");
            FreezeWatch.Step("layout L891");
            Paint(toneNormal, tone == "Normal");
            FreezeWatch.Step("layout L893");
            Paint(toneBlunt, tone == "Blunt");
            FreezeWatch.Step("layout L895");
            if (ToneLocked)
            {
                // v0.39.0 (user): inside the Ask path the other tones are greyed out until the question is asked.
                int ti = ToneIndex();   // v0.92.2 perf: no new array every frame
                if (ti != 0) labels[tonePolite].TextColor = ColLocked;
                if (ti != 1) labels[toneNormal].TextColor = ColLocked;
                if (ti != 2) labels[toneBlunt].TextColor = ColLocked;
            }
            FreezeWatch.Step("layout L904");
            Paint(btnHistory, history);
            FreezeWatch.Step("layout L906");
            Paint(btnLogbook, false);
            FreezeWatch.Step("layout L908");
            Paint(btnGoodbye, false);
            FreezeWatch.Step("layout L910");
            if (!btnGoodbye.MouseOverComponent)
                labels[btnGoodbye].TextColor = ColGoodbye;
            FreezeWatch.Step("layout L913");
            foreach (Button b in serviceButtons)
                Paint(b, false);
            FreezeWatch.Step("layout L916");
            ApplyLeftMenu();

            FreezeWatch.Step("layout L921");
            UpdateTalking();
            if (AssHold) { UpdateBoxBacks(); SyncActionLine(); return; }   // v0.99.38 A.S.S.: no hotkeys, view mode or fist ticks under a scene
            try { TickHotkeys(); } catch (Exception hk) { Debug.LogWarning("[ConversationMode] Hotkeys: " + hk.Message); }   // v0.85.3
            FreezeWatch.Step("layout L923");
            TickViewMode();   // v0.57.0
            TickFistLower();   // v0.63.9
            TickRootAfterAnswer();   // v0.67.2
            UpdateBoxBacks();   // v0.59.9: after talking/View visibility, so boxes follow their content this frame
            UpdateOfferTone();
            FreezeWatch.Step("layout L927");
            SyncActionLine();
        }

        // ---------------- v0.57.0 (user spec research/interaction-buttons-spec.md): Talk / View / Interact ----------------
        // A horizontal icon strip at the top, right of the tone buttons, with the game's own classic interaction-mode
        // icons (Resources Icons/classic-talk, classic-info = the eye, classic-grab). Talk = the dialogue UI.
        // View = every menu hidden (portrait, subtitles, notices, disposition and popups stay), the portrait look
        // controls (wheel zoom, drag pan, flick, zoom switch) have the whole screen; Talk brings the menus back.
        // Interact = physical acts; shown only when at least one act can be chosen (none exist yet, so hidden).
        // Setting Window > InteractionButtons (on).
        public static bool ModeStripOn = true;
        public static bool ViewMode { get; private set; }
        public static bool InteractMode { get; private set; }   // v0.63.0
        static bool Hidden { get { return ViewMode || InteractMode; } }
        Button btnModeTalk, btnModeView, btnModeInteract;
        Button handFist;   // v0.63.0: the hand poses replace the Tone row in Interact (only Fist so far)
        // v0.97.0 OPEN HAND (user go 2026-12-22 20:23, research/open-hand-plan.md FINAL SPEC step 1, mode only): Interact
        // opens with the open hand (neutral); Fist is a deliberate pick on the hand row ("Open hand" / "Fist"). Equip
        // Open-0 -> 1 -> 2 (idle), put away 2 -> 1 -> 0, Open <-> Fist both ways through Open-3, [Sum:HandFrameTime] a frame.
        // The open hand does nothing yet (no click act, no NPC reaction). OnFistsRaised / OnFistsLowered only fire for the
        // fist. A physical threat with the open hand up goes through Open-3 into the fist (EnterFist).
        Button handOpen;
        public static bool HandFist { get; private set; }
        public static bool FistsUp { get { return InteractMode && HandFist; } }
        public static float HandFrameTime = 0.1f;
        const int HandNone = 0, HandEquip = 1, HandPutAway = 2, HandToFist = 3, HandToOpen = 4, HandFistEquip = 5, HandFistPutAway = 6;
        int handAnim;
        float handAnimAt;
        bool enterWithFist;
        Panel fistPanel;
        static float ModeBoxH { get { return Mathf.Max(5f, Mathf.Round(6f * FontSize)); } }
        static float ModeBoxW { get { return ModeBoxH + 3f; } }
        const float ModeY = 4.5f;
        Panel modeMark;
        readonly Dictionary<BaseScreenComponent, bool> viewSnapshot = new Dictionary<BaseScreenComponent, bool>();

        static Texture2D ModeIcon(string name)
        {
            Texture2D t = null;
            try { t = Resources.Load<Texture2D>("Icons/" + name); } catch { }
            if (t != null) t.filterMode = FilterMode.Point;
            else Debug.Log("[ConversationMode] Mode strip: icon Icons/" + name + " not found, text label used.");
            return t;
        }

        Button ModeButton(string name, string fallback, float x, float h, Action onClick, out float w)
        {
            Texture2D t = ModeIcon(name);
            Button b;
            if (t != null)
            {
                // v0.57.1 (user): one small box per icon, the icon fitted inside it, on the Tone label's line
                w = ModeBoxW;
                b = new Button();
                b.Position = new Vector2(x, ModeY);
                b.Size = new Vector2(w, h);
                b.BackgroundTexture = t;
                b.BackgroundTextureLayout = BackgroundLayout.ScaleToFit;
                b.ToolTipText = fallback;
                modeIcons[b] = t;
                b.OnMouseClick += (s, p) => { UiClick(); onClick(); };
                buttonActs[b] = onClick;
                Add(b);
            }
            else
            {
                b = OwnButton(fallback, x, ModeY, 0, onClick);
                w = b.Size.x;
            }
            AnchorLeft(b);
            return b;
        }

        // v0.63.6 (user): the modes you are not in are greyed out, the current one keeps its colours.
        readonly Dictionary<Button, Texture2D> modeIcons = new Dictionary<Button, Texture2D>();
        static readonly Dictionary<Texture2D, Texture2D> greyIcons = new Dictionary<Texture2D, Texture2D>();
        static Texture2D GreyIcon(Texture2D src) { return ToneIcon(src, false); }
        // v0.79.4 (user 21:44: the selected talk icon looked greyed out): the current mode's icon is lifted towards white.
        static readonly Dictionary<Texture2D, Texture2D> brightIcons = new Dictionary<Texture2D, Texture2D>();
        static Texture2D BrightIcon(Texture2D src) { return ToneIcon(src, true); }
        static Texture2D ToneIcon(Texture2D src, bool bright)
        {
            if (src == null) return null;
            Texture2D g;
            Dictionary<Texture2D, Texture2D> cache = bright ? brightIcons : greyIcons;
            if (cache.TryGetValue(src, out g)) return g;
            g = src;
            RenderTexture prev = RenderTexture.active, rt = null;
            try
            {
                rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(src, rt);   // works for textures that are not readable
                RenderTexture.active = rt;
                Texture2D t = new Texture2D(src.width, src.height, TextureFormat.ARGB32, false);
                t.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
                Color32[] px = t.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    if (bright)
                    {
                        // halfway to white, so it reads as lit rather than greyed (alpha unchanged)
                        px[i] = new Color32((byte)(px[i].r + (255 - px[i].r) * 0.55f), (byte)(px[i].g + (255 - px[i].g) * 0.55f), (byte)(px[i].b + (255 - px[i].b) * 0.55f), px[i].a);
                        continue;
                    }
                    byte l = (byte)((px[i].r * 30 + px[i].g * 59 + px[i].b * 11) / 100 * 0.6f);
                    px[i] = new Color32(l, l, l, (byte)(px[i].a * 0.8f));
                }
                t.SetPixels32(px);
                t.filterMode = src.filterMode;
                t.wrapMode = TextureWrapMode.Clamp;
                t.Apply(false, true);
                g = t;
            }
            catch (Exception e) { Debug.LogWarning("[ConversationMode] Mode strip: grey icon failed: " + e.Message); }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
            cache[src] = g;
            return g;
        }

        void PaintModeIcons(Button cur)
        {
            foreach (var kv in modeIcons)
            {
                if (kv.Key == null) continue;
                Texture2D want = kv.Key != cur ? GreyIcon(kv.Value) : (cur == btnModeTalk ? BrightIcon(kv.Value) : kv.Value);
                if (want != null && kv.Key.BackgroundTexture != want) kv.Key.BackgroundTexture = want;
            }
        }

        void BuildModeStrip()
        {
            // Right next to the Tone label, on its line, all the same size (about the label's letter height).
            float h = ModeBoxH, w;
            float x = ToneX + (toneHeader != null ? toneHeader.TextWidth : 18f) + 5f;
            btnModeTalk = ModeButton("classic-talk", "Talk", x, h, () => UserSetMode(0), out w); x += w + 3f;
            btnModeView = ModeButton("classic-info", "View", x, h, () => UserSetMode(1), out w); x += w + 3f;
            btnModeInteract = ModeButton("classic-grab", "Interact", x, h, () => UserSetMode(2), out w);
            // v0.63.0: hand poses in the Tone row's place (plain text, like the tones)
            Vector2 tp = tonePolite != null ? tonePolite.Position : new Vector2(ToneX + 4, 16f);
            // v0.97.0: "Open hand" in the first tone slot, "Fist" in the second (plain text rows, like the tones)
            Vector2 tp2 = toneNormal != null ? toneNormal.Position : new Vector2(tp.x + ToneW + 2f, tp.y);
            handOpen = OwnButton("Open hand", tp.x, tp.y, ToneW, () => { UiClick(); SetHand(false); });
            handOpen.Enabled = false;
            AnchorLeft(handOpen);
            handFist = OwnButton("Fist", tp2.x, tp2.y, ToneW, () => { UiClick(); SetHand(true); });
            handFist.Enabled = false;
            AnchorLeft(handFist);
            fistPanel = new Panel();
            fistPanel.BackgroundTextureLayout = BackgroundLayout.StretchToFill;
            fistPanel.Enabled = false;
            Add(fistPanel);
            modeMark = new Panel();
            modeMark.BackgroundColor = ColHeader;
            modeMark.Size = new Vector2(ModeBoxW - 4f, 0.5f);
            Add(modeMark);
            AnchorLeft(modeMark);
        }

        // Physical acts the player can choose now (slap, punch, touch, pickpocket...): none built yet.
        bool AnyInteractAct() { return ConversationModeMain.InteractAvailable(); }   // v0.63.0: the fist

        bool IsStrip(BaseScreenComponent c)
        {
            return c == btnModeTalk || c == btnModeView || c == btnModeInteract || c == modeMark || c == handFist || c == handOpen || c == fistPanel
                || (quickArea != null && c == quickArea);   // v0.95.0: a timed offer stays in View / Interact (its clock runs there too)
        }

        // ---------------- v0.85.3 (user 2026-12-21 05:30): keyboard hotkeys (settings section Hotkeys, ON) ----------------
        // Mode strip keys (F1 Talk, F2 View, F3 Interact), tone keys (1 Polite, 2 Normal, 3 Blunt), the left menu with WASD
        // and/or the arrows (up/down = move, left = back, right = open a "..." row) and Enter to confirm. Only while the talk
        // window is the top window (a typing box over it gets every key). The game's own talk shortcuts that use the same keys
        // (A Tell me about, W Where is, F1-F3 tones in DFU's defaults) are switched off on the parked buttons while CM runs
        // and given back when the window is restored.
        public static bool HotkeysOn = true, MenuWasd = true, MenuArrows = true;
        public static KeyCode KeyTalk = KeyCode.F1, KeyView = KeyCode.F2, KeyInteract = KeyCode.F3;
        public static KeyCode KeyPolite = KeyCode.Alpha1, KeyNormal = KeyCode.Alpha2, KeyBlunt = KeyCode.Alpha3, KeyConfirm = KeyCode.Return;
        int kbRow = -1;
        Vector3 kbMouse;
        readonly Dictionary<Button, HotkeySequence> savedHotkeys = new Dictionary<Button, HotkeySequence>();

        public static KeyCode ParseKey(string s, KeyCode fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            string t = s.Trim();
            if (t.Length == 1 && char.IsDigit(t[0])) t = "Alpha" + t;   // "1" -> the number row key
            if (t.Equals("Enter", StringComparison.OrdinalIgnoreCase)) t = "Return";
            try { return (KeyCode)Enum.Parse(typeof(KeyCode), t, true); }
            catch { Debug.LogWarning("[ConversationMode] Hotkeys: unknown key '" + s + "', using " + fallback + "."); return fallback; }
        }

        void MuteVanillaHotkeys()
        {
            if (savedHotkeys.Count > 0) return;
            foreach (Button b in new[] { origTellMeAbout, origWhereIs, origPolite, origNormal, origBlunt })
            {
                if (b == null || savedHotkeys.ContainsKey(b)) continue;
                savedHotkeys[b] = b.Hotkey;
                b.Hotkey = HotkeySequence.None;
            }
        }

        void RestoreVanillaHotkeys()
        {
            foreach (var kv in savedHotkeys) if (kv.Key != null) kv.Key.Hotkey = kv.Value;
            savedHotkeys.Clear();
        }

        static bool Down(KeyCode k) { return k != KeyCode.None && Input.GetKeyDown(k); }

        void TickHotkeys()
        {
            if (!HotkeysOn || mainPanel == null) { kbRow = -1; if (savedHotkeys.Count > 0) RestoreVanillaHotkeys(); return; }
            MuteVanillaHotkeys();
            if (DaggerfallUI.UIManager == null || !ReferenceEquals(DaggerfallUI.UIManager.TopWindow, window)) return;
            if (kbRow >= 0 && (Input.mousePosition - kbMouse).sqrMagnitude > 9f) kbRow = -1;   // the mouse moved: it highlights again
            if (ModeStripOn && !history && !offerActive && btnModeTalk != null)
            {
                if (Down(KeyTalk)) UserSetMode(0);
                else if (Down(KeyView)) UserSetMode(1);
                else if (Down(KeyInteract) && btnModeInteract != null && AnyInteractAct()) UserSetMode(2);
            }
            if (!history && tonePolite != null && tonePolite.Enabled)
            {
                if (Down(KeyPolite)) ToneClick(0, origPolite);
                else if (Down(KeyNormal)) ToneClick(1, origNormal);
                else if (Down(KeyBlunt)) ToneClick(2, origBlunt);
            }
            if (talking || Hidden || history || offerActive) return;
            bool up = (MenuWasd && Input.GetKeyDown(KeyCode.W)) || (MenuArrows && Input.GetKeyDown(KeyCode.UpArrow));
            bool down = (MenuWasd && Input.GetKeyDown(KeyCode.S)) || (MenuArrows && Input.GetKeyDown(KeyCode.DownArrow));
            bool left = (MenuWasd && Input.GetKeyDown(KeyCode.A)) || (MenuArrows && Input.GetKeyDown(KeyCode.LeftArrow));
            bool right = (MenuWasd && Input.GetKeyDown(KeyCode.D)) || (MenuArrows && Input.GetKeyDown(KeyCode.RightArrow));
            bool confirm = Down(KeyConfirm) || (KeyConfirm == KeyCode.Return && Input.GetKeyDown(KeyCode.KeypadEnter));
            if (!(up || down || left || right || confirm)) return;
            kbMouse = Input.mousePosition;
            int n = rows.Count;
            if (up || down)
            {
                if (n == 0) return;
                if (kbRow < 0 || kbRow >= n) kbRow = Mathf.Clamp(firstRow, 0, n - 1);
                else kbRow = Mathf.Clamp(kbRow + (down ? 1 : -1), 0, n - 1);
                if (kbRow < firstRow) firstRow = kbRow;
                else
                {
                    int lastShown = -1;
                    for (int i = 0; i < n; i++) if (rows[i].button != null && rows[i].button.Enabled) lastShown = i;
                    if (lastShown >= 0 && kbRow > lastShown) ScrollRows(kbRow - lastShown);
                }
                return;
            }
            if (left)
            {
                if (catBack != null && catBack.Enabled) { UiClick(); BackClicked(); kbRow = 0; }
                return;
            }
            if (kbRow < 0 || kbRow >= n) return;
            Row r = rows[kbRow];
            string t = r.shown ?? r.full ?? "";
            bool opens = t.TrimEnd().EndsWith("...") || r.kind == 2 || r.kind == 5;
            if (right && !opens) return;
            UiClick();
            RowClicked(r);
            kbRow = 0;
        }

        // v0.63.5: the flags are static and shared by every talk window; a fresh window starts in Talk.
        public static void ResetModeFlags() { ViewMode = false; InteractMode = false; HandFist = false; }

        public void SetViewMode(bool on) { SetMode(on ? 1 : 0); }

        // v0.95.8: a threat's fists can't be put away by code during the grace (ThreatFists.ThreatFistsUp sets it); the
        // player's own mode button / hotkey always works (UserSetMode). Talk end clears it first.
        public static float FistGraceUntil = -1f;
        bool modeByUser, graceLogged;
        void UserSetMode(int m) { modeByUser = true; try { SetMode(m); } finally { modeByUser = false; } }

        // v0.63.0: 0 Talk, 1 View, 2 Interact. View and Interact both hide the menus.
        public void SetMode(int m)
        {
            int old = ViewMode ? 1 : InteractMode ? 2 : 0;
            if (m == old) return;
            if (old == 2 && !modeByUser && Time.unscaledTime < FistGraceUntil)
            {
                if (!graceLogged)
                {
                    graceLogged = true;
                    string who = "";
                    try
                    {
                        var st = new System.Diagnostics.StackTrace(1, false);
                        for (int i = 0; i < st.FrameCount && i < 4; i++) { var mb = st.GetFrame(i).GetMethod(); if (mb != null) who += (who.Length > 0 ? " < " : "") + mb.Name; }
                    }
                    catch { }
                    Debug.Log("[ConversationMode] Threat fists: kept up during the grace period (code asked for mode " + m + ": " + who + ").");
                }
                return;
            }
            if (old == 2) graceLogged = false;
            bool wasHidden = Hidden;
            ViewMode = m == 1;
            InteractMode = m == 2;
            // v0.97.0: Interact opens with the open hand unless a physical threat asked for the fist (EnterFist)
            bool wasFist = old == 2 && HandFist;
            if (m == 2) { HandFist = enterWithFist; ReadHandFrameTime(); }
            enterWithFist = false;
            if (wasFist && ConversationModeMain.Instance != null) ConversationModeMain.Instance.OnFistsLowered();
            if (m == 2 && HandFist && ConversationModeMain.Instance != null) ConversationModeMain.Instance.OnFistsRaised();
            // v0.63.9 (user): fists rise from below when equipped and drop out of view when put away
            // v0.97.1 (user 20:37): the hands are frame animations from the bundled art, no slide: fist Fist-0 -> Fist-1,
            // open hand Open-0 -> 1 -> 2; put away the same frames backwards, then hidden.
            if (m == 2 && old != 2) { handAnim = HandFist ? HandFistEquip : HandEquip; handAnimAt = Time.unscaledTime; }
            if (old == 2 && m != 2)
            {
                if (fistPanel != null && fistPanel.Enabled) { handAnim = wasFist ? HandFistPutAway : HandPutAway; handAnimAt = Time.unscaledTime; }
                else handAnim = HandNone;
                HandFist = false;
            }
            if (!InteractMode)
            {
                if (fistPanel != null && handAnim != HandPutAway && handAnim != HandFistPutAway) fistPanel.Enabled = false;
                if (handFist != null) handFist.Enabled = false;
                if (handOpen != null) handOpen.Enabled = false;
            }
            if (wasHidden == Hidden)
            {
                Debug.Log("[ConversationMode] Mode strip: " + (m == 1 ? "View" : "Interact (" + (HandFist ? "fist" : "open hand") + ")") + ".");
                return;
            }
            if (Hidden)
            {
                viewSnapshot.Clear();
                foreach (BaseScreenComponent c in mainPanel.Components)
                    if (c != null && !KeepWhileTalking(c) && !IsStrip(c))
                    {
                        bool en;
                        viewSnapshot[c] = talking && talkSnapshot.TryGetValue(c, out en) ? en : c.Enabled;
                    }
                Debug.Log("[ConversationMode] Mode strip: " + (m == 1 ? "View (menus hidden, look controls on the whole screen)." : "Interact (menus hidden, " + (HandFist ? "fist raised" : "open hand") + ")."));
            }
            else
            {
                foreach (var kv in viewSnapshot)
                    if (kv.Key != null)
                    {
                        if (talking) talkSnapshot[kv.Key] = kv.Value;
                        else kv.Key.Enabled = kv.Value;
                    }
                viewSnapshot.Clear();
                if (!talking)
                {
                    SyncRows();
                    UpdateHistory();
                    ApplyLeftMenu();
                }
                Debug.Log("[ConversationMode] Mode strip: Talk" + (talking ? " (NPC talking, menus return after the line)." : "."));
            }
        }

        void TickViewMode()
        {
            if (btnModeTalk == null) return;
            bool strip = ModeStripOn && !history;
            if (Hidden && (!strip || offerActive)) SetMode(0);   // a quest offer needs its answer rows
            bool canInteract = AnyInteractAct();
            if (InteractMode && !canInteract) SetMode(0);
            bool show = strip && (Hidden || !talking);
            btnModeTalk.Enabled = show;
            btnModeView.Enabled = show;
            btnModeInteract.Enabled = show && canInteract;
            Button cur = ViewMode ? btnModeView : InteractMode ? btnModeInteract : btnModeTalk;
            modeMark.Enabled = show;
            modeMark.Position = new Vector2(cur.Position.x + 2f, cur.Position.y + cur.Size.y + 0.5f);
            if (show) PaintModeIcons(cur);
            if (handFist != null)
            {
                handFist.Enabled = InteractMode && show;
                if (handFist.Enabled) Paint(handFist, HandFist);
            }
            if (handOpen != null)
            {
                handOpen.Enabled = InteractMode && show;
                if (handOpen.Enabled) Paint(handOpen, !HandFist);
            }
            if (!Hidden) return;
            ScreenComponentCollection vcs = mainPanel.Components;   // v0.92.2 perf: index loop, name panel read once
            Panel vName = F<Panel>("panelNameNPC");
            for (int vi = 0; vi < vcs.Count; vi++)
            {
                BaseScreenComponent c = vcs[vi];
                if (c != null && !KeepWhileTalkingWith(c, vName) && !IsStrip(c))
                {
                    if (!viewSnapshot.ContainsKey(c))
                    {
                        bool en;
                        viewSnapshot[c] = talking && talkSnapshot.TryGetValue(c, out en) ? en : c.Enabled;
                    }
                    c.Enabled = false;
                }
            }
        }

        // v0.63.0: the raised fists at the bottom of the screen (classic hand-to-hand frames), drawn over the portrait.
        // v0.63.3 (user): the fists sit where Daggerfall draws hand-to-hand (FPSWeapon on a 320x200 screen: idle
        // right-aligned 15% in from the right edge, strikes centred, bottom on the screen bottom) and follow the
        // cursor, but the cut-off bottom edge of the art never lifts above the bottom of the screen.
        // v0.97.1 (user 12-22 20:37): every hand frame is the user's bundled art (Open-0..3, Fist-0/1, the jab 2-0..4), sized
        // by the BUNDLED frame's own pixel size in UI units (320x200), so a loose HD override (CMHand_<name>.png, any
        // resolution) or DREAM's HD game hands can never change the size on screen. Placement keeps the v0.63 rules: the idle
        // fist (Fist-1) at the vanilla spot under the cursor, Fist-0 on the same corner, open-hand frames centred on the
        // idle fist's spot with the same bottom, strike frames where FPSWeapon puts them relative to the idle hand.
        public void ShowFists(int record, int frame)
        {
            if (fistPanel == null) return;
            string art = HandArtNow(record, frame);
            if (art == null) { fistPanel.Enabled = false; return; }
            Vector2 size, idleSize;
            Texture2D t = ConversationModeMain.HandTexture(art, out size);
            if (t == null) { fistPanel.Enabled = false; return; }
            ConversationModeMain.HandTexture(ConversationModeMain.FistIdleArt, out idleSize);
            if (idleSize.x < 1f) idleSize = size;
            float pw = mainPanel != null && mainPanel.Size.x > 1f ? mainPanel.Size.x : 320f;
            float ph = mainPanel != null && mainPanel.Size.y > 1f ? mainPanel.Size.y : 200f;
            // v0.97.3 (user 12-22 21:14: "still a bit too small", compared with the HUD's hands): the game's FPSWeapon draws a
            // frame at (screen width / 320, screen height / 200) per art pixel, whatever our panel's scale is; turn that into
            // our panel's units so the hands are exactly as big as the HUD's.
            float kx = 1f, ky = 1f;
            try
            {
                Rect pr = mainPanel != null ? mainPanel.Rectangle : new Rect();
                if (pr.width > 1f && pr.height > 1f) { kx = Screen.width / 320f * (pw / pr.width); ky = Screen.height / 200f * (ph / pr.height); }
            }
            catch { kx = ky = 1f; }
            // v0.97.6 (user 12-22 21:32: "about the same size now, but still waaaaay too small ... make them larger"): one size
            // factor for every hand frame (open, fist, punches), setting Immersive > HandSize (2.5 by default since 0.97.8).
            kx *= HandSize; ky *= HandSize;
            // v0.99.7 (user 12-23 00:34): closer = bigger hands. The closeness (1 = Upper at fit, ConversationModeMain.LookCloseness)
            // grows the hand by [Sum:HandZoomGrowth] per step, capped at [Sum:HandZoomMax] (read when Interact opens).
            float hz = HandZoomFactor();
            kx *= hz; ky *= hz;
            float iw = idleSize.x * kx, ih = idleSize.y * ky;
            // idle hand: vanilla spot, then moved so its knuckles sit under the cursor
            float ix = pw * 0.85f - iw, iy = ph - ih;
            Vector2 m;
            if (FistMouse(out m))
            {
                // v0.63.4 (user): the cursor is the AIM point, up-left of the fist. [Sum:FistAimX]/[Sum:FistAimY].
                Vector2 aim = FistAimOffset();
                ix = m.x + aim.x - iw * 0.35f;
                iy = m.y + aim.y - ih * 0.2f;
            }
            // v0.99.29 (user 12-23 07:11 local: the hand must "move past the right side of the screen" to reach anchored
            // portraits): on the right only [Sum:HandEdgeKeep] of the hand's width has to stay on screen (was half).
            ix = Mathf.Clamp(ix, -iw * 0.5f, pw - iw * Mathf.Clamp(HandEdgeKeep, 0.02f, 1f));
            iy = Mathf.Clamp(iy, ph - ih, ph - ih * 0.25f);
            float w = size.x * kx, h = size.y * ky, x, y;
            // v0.98.0: every frame (open hand, fist, jab, uppercut) is centred on the idle frame and shares its bottom, as the
            // game's FPSWeapon centres its frames (the fist is now the jab's own 2-4 / 2-0, so the jab lines up exactly).
            x = ix + (iw - w) * 0.5f; y = iy + ih - h;
            // v0.99.52 LONG ARMS (user 12-24 02:55 local: "make sure ... their top is the same place as the previous ones top, so
            // we don't have to reposition them"): a long-arm frame keeps its TOP where the old 99x100 frames' top was (the idle
            // box top); the rest of the arm runs down past the screen bottom.
            if (IsLongArm(art)) y = iy;
            // v0.99.2 (user 12-22 23:00-23:02): a punch travels from the idle spot to the click (PunchReach 0..1). The frame's
            // fist point (0.3 across, 0.2 down, measured on the Gemini Fist-3) goes to the click, but the frame's bottom edge
            // never rises above the screen bottom (no gap under the arm): sideways it goes all the way, up only as far as the
            // art reaches. No shrink (anchored at the bottom it would pull the fist off the target).
            // v0.99.5 (touch plan 0b): the same reach for every gesture (HandReach; punch and touch). Each frame has its own
            // hand point (HandPoint: the fist's knuckles, the open hand's palm) that goes to the click.
            if (HandReach > 0f && punchTargetSet)
            {
                Vector2 hp = HandPoint(art);
                float fx = x + w * hp.x, fy = y + h * hp.y;
                x = Mathf.Lerp(fx, punchTarget.x, HandReach) - w * hp.x;
                y = Mathf.Max(Mathf.Lerp(fy, punchTarget.y, HandReach) - h * hp.y, ph - h);
            }
            if (handSlide > 0f) y += handSlide * Mathf.Max(0f, ph - y);   // v0.99.0: equip / put away slide (0 up, 1 just below the screen)
            fistPanel.BackgroundTexture = t;
            fistPanel.Size = new Vector2(w, h);
            fistPanel.Position = new Vector2(x, y);
            fistPanel.Enabled = true;
        }

        float handSlide;                       // v0.99.0: 0 = in place, 1 = just below the screen
        // v0.99.2: 0 = idle spot, 1 = the hand at the click (set by TickInteract). v0.99.5: was PunchReach; now any gesture.
        public static float HandReach;
        // v0.99.5 touch: the open-hand frame a touch shows now (Touch-4 / Touch-1 / Touch-2), null = the idle open hand
        public static string TouchArt;
        Vector2 punchTarget;
        bool punchTargetSet;
        // v0.99.2: the click a gesture travels to, in mainPanel units (the cursor when it starts). v0.99.5: was MarkPunchTarget.
        public void MarkHandTarget() { Vector2 m; punchTargetSet = FistMouse(out m); punchTarget = m; }
        // v0.99.5: the point of a frame (share of its width / height from the top left) that goes to the click. Fist frames:
        // the knuckles (0.3, 0.2, measured on the Gemini Fist-3). Open-hand frames: the palm (0.45, 0.42, measured on Touch-1/2/4).
        static Vector2 HandPoint(string art)
        {
            // v0.99.6 (hands thread review): every open-hand frame (Slap-1 and Touch-*) uses the palm, so the hand does not jump
            // when the touch's way back switches to Slap-1 halfway (the palm on Slap-1 is also at 0.45, 0.42)
            if (IsLongArm(art)) return new Vector2(0.49f, 0.19f);   // v0.99.52: long-arm palm (measured on LongSlap-2, LongArm-3/4/5: 0.48-0.51, 0.18-0.19)
            return art != null && art.StartsWith("Fist-", StringComparison.Ordinal) ? new Vector2(0.3f, 0.2f) : new Vector2(0.45f, 0.42f);
        }
        // v0.99.52: the long-arm open-hand frames (top-aligned in ShowFists, own palm point)
        static bool IsLongArm(string art) { return art != null && (art.StartsWith("LongArm-", StringComparison.Ordinal) || art.StartsWith("LongSlap-", StringComparison.Ordinal)); }
        public static float HandSize = 1.2f;   // v0.99.2 (user 12-22 22:56: their saved 1.2 is the default); v0.97.8 (user 12-22 21:49: "2.5 is fine"); v0.97.6: Immersive > HandSize, x the game's hand scale
        public const float FistRaiseTime = 0.3f;   // ThreatFists' minimum line delay (the fist's equip frames fit inside it)
        // v0.97.0/0.97.1: the hand frame to show now (an art name, or null = nothing), advancing the equip / put-away /
        // Open <-> Fist switch. record/frame = the fist's strike (record 0 = idle).
        string HandArtNow(int record, int frame)
        {
            float now = Time.unscaledTime;
            int k = handAnim != HandNone ? Mathf.FloorToInt((now - handAnimAt) / Mathf.Max(0.01f, HandFrameTime)) : 0;
            // v0.99.0 (user 12-22 22:40): equip from outside the mode = the idle frame (fist Fist-2, open hand Slap-1) slides
            // up from below; put away = it slides back down, then hidden. Both take FistRaiseTime (ThreatFists' line delay
            // minimum). Open <-> Fist goes through Touch-2.
            float u = Mathf.Clamp01((now - handAnimAt) / FistRaiseTime);
            handSlide = 0f;
            switch (handAnim)
            {
                case HandEquip: case HandFistEquip:
                    if (u < 1f) { handSlide = (1f - u) * (1f - u); return handAnim == HandFistEquip ? ConversationModeMain.FistIdleArt : ConversationModeMain.OpenIdleArt; }
                    handAnim = HandNone; break;
                case HandPutAway: case HandFistPutAway:
                    if (u < 1f) { handSlide = u * u; return handAnim == HandFistPutAway ? ConversationModeMain.FistIdleArt : ConversationModeMain.OpenIdleArt; }
                    handAnim = HandNone; return null;
                case HandToFist: if (k < 1) return ConversationModeMain.HandSwitchArt; handAnim = HandNone; break;   // Slap-1 -> Touch-2 -> fist
                case HandToOpen: if (k < 1) return ConversationModeMain.HandSwitchArt; handAnim = HandNone; break;   // fist -> Touch-2 -> Slap-1
            }
            if (!InteractMode) return null;
            if (!HandFist) return TouchArt ?? ConversationModeMain.OpenIdleArt;   // v0.99.5: a touch's own frames
            return ConversationModeMain.FistArtName(record, frame);
        }

        public static float HandZoomGrowth = 0.35f, HandZoomMax = 2.5f;
        public static float HandEdgeKeep = 0.1f;   // v0.99.29 share of the hand's width kept on screen at the right edge
        static float HandZoomFactor()
        {
            float k = 1f;
            try { if (ConversationModeMain.Instance != null) k = ConversationModeMain.Instance.LookCloseness(); } catch { }
            return Mathf.Clamp(1f + (k - 1f) * HandZoomGrowth, 1f, Mathf.Max(1f, HandZoomMax));
        }

        void ReadHandFrameTime()
        {
            try { HandZoomGrowth = Mathf.Max(0f, Web.Sum("HandZoomGrowth", Social.Current, 0.35f, Web.NoBuiltIn)); HandZoomMax = Web.Sum("HandZoomMax", Social.Current, 2.5f, Web.NoBuiltIn); } catch { }   // v0.99.7
            try { HandEdgeKeep = Web.Sum("HandEdgeKeep", Social.Current, 0.1f, Web.NoBuiltIn); } catch { }   // v0.99.29
            try { HandFrameTime = Mathf.Clamp(Web.Sum("HandFrameTime", Social.Current, 0.1f, Web.NoBuiltIn), 0.03f, 0.5f); } catch { HandFrameTime = 0.1f; }
        }

        // v0.97.0: the hand row. Open <-> Fist through Open-3; the fist coming up is a raise (OnFistsRaised: threats, money
        // choices, the NPC's reaction), going back to the open hand a lowering (OnFistsLowered: apology moment, a threat's
        // result plays out). The player's pick always works, also in a threat's grace period (like UserSetMode).
        public void SetHand(bool fist)
        {
            if (!InteractMode || fist == HandFist) return;
            HandFist = fist;
            handAnim = fist ? HandToFist : HandToOpen;
            handAnimAt = Time.unscaledTime;
            Debug.Log("[ConversationMode] Interact: hand " + (fist ? "open -> fist" : "fist -> open") + ".");
            if (ConversationModeMain.Instance == null) return;
            if (fist) ConversationModeMain.Instance.OnFistsRaised(); else ConversationModeMain.Instance.OnFistsLowered();
        }

        // v0.97.0: a physical threat needs the fist: from Talk / View straight into Interact with the fist (it slides up as
        // before); with the open hand up, through Open-3 into the fist. Both end in OnFistsRaised.
        public void EnterFist()
        {
            if (InteractMode) { if (!HandFist) SetHand(true); return; }
            enterWithFist = true;
            SetMode(2);
            enterWithFist = false;
        }

        void TickFistLower()
        {
            if ((handAnim == HandPutAway || handAnim == HandFistPutAway) && !InteractMode) ShowFists(0, 0);   // v0.97.1 put-away frames
        }

        public static float FistAimX = 0.31f, FistAimY = 0.23f;
        Vector2 FistAimOffset()
        {
            try
            {
                Rect pr = PortraitScreenRect();
                Rect r = mainPanel.Rectangle;
                if (pr.height < 1f || r.height < 1f) return Vector2.zero;
                float toUnits = mainPanel.Size.y / r.height;   // screen pixels -> panel units
                return new Vector2(pr.height * FistAimX * toUnits, pr.height * FistAimY * toUnits);
            }
            catch { return Vector2.zero; }
        }

        // cursor in the fist panel's parent units (mainPanel), false if it can't be read
        bool FistMouse(out Vector2 local)
        {
            local = Vector2.zero;
            try
            {
                if (mainPanel == null) return false;
                Vector2 m = new Vector2(InputManager.Instance.MousePosition.x, Screen.height - InputManager.Instance.MousePosition.y);
                Rect r = mainPanel.Rectangle;
                if (r.width < 1f || r.height < 1f) return false;
                local = new Vector2((m.x - r.x) / r.width * mainPanel.Size.x, (m.y - r.y) / r.height * mainPanel.Size.y);
                return true;
            }
            catch { return false; }
        }

        // ---------------- Services (tavern, guild, shop...) ----------------
        // Rows along the bottom left, one per service the NPC's popup offered.
        void RebuildServices()
        {
            servicesVersion = ConversationModeMain.ServicesVersion;
            foreach (Button b in serviceButtons)
            {
                mainPanel.Components.Remove(b);
                added.Remove(b);
                labels.Remove(b);
                buttonActs.Remove(b);   // v0.60.9 (audit): grew by one per rebuild
                anchoredLeft.RemoveAll(kv => kv.Key == b);
            }
            serviceButtons.Clear();

            // v0.99.39 (user): the service icons are gone (the art was from TES3); every service is a text row.
            var textEntries = new List<ServiceEntry>();
            foreach (ServiceEntry e in ConversationModeMain.CurrentServices)
            {
                if (CategoriesLeft || e.FollowUp) continue;   // v0.47.0 follow-ups are their own step; v0.39.3: quests are a step of the Ask path; v0.44.0 (user): every service is a sentence path of the list
                textEntries.Add(e);
            }

            float bottom = GoodbyeY - 2 * RowH;
            float top = bottom - (textEntries.Count > 0 ? 3 + textEntries.Count * RowH : 0);
            float y = top;
            foreach (ServiceEntry e in textEntries)
            {
                ServiceEntry entry = e;
                Button b = OwnButton(entry.Label, CommandsX, y, 0, () =>
                {
                    if (ConversationModeMain.Instance != null)
                        ConversationModeMain.Instance.UseService(entry);
                });
                labels[b].TextColor = ColSelected;
                serviceButtons.Add(b);
                AnchorLeft(b);
                y += RowH;
            }
            SetTopicBottom(top - 16);
        }

        // Topic area, rail and down arrow end at 'bottom' (the arrow sits just under the rail).
        float topicBottom = -1f;
        void SetTopicBottom(float bottom)
        {
            topicBottom = bottom;
            topicHeight = Mathf.Max(30f, bottom - TopY);
            topicArea.Size = new Vector2(RowMaxWidth, topicHeight);
            rail.Size = new Vector2(RailRect.width, topicHeight);
            for (int i = 0; i < anchoredLeft.Count; i++)
                if (anchoredLeft[i].Key == rowsDown)
                    anchoredLeft[i] = new KeyValuePair<BaseScreenComponent, Vector2>(rowsDown, new Vector2(RailRect.x - 2.5f, TopY + topicHeight + 1));
        }

        Button[] tabButtons, catButtons;
        string catBackTitle;

        void EnterCategory(string title, Button first, Button second)
        {
            if (title == "Social") { askMenu = false; askPath = false; }
            orgOpen = false; orgGroup = null;
            SetMode(title == "Ask", title == "Social");
            Remember(title);
            Press(first);
            if (second != null) Press(second);
            leftTopics = true;
            leftTitle = title;
            firstRow = 0;
        }

        // Left category menu: which of the category list / topic list is showing.
        void ApplyLeftMenu()
        {
            bool open = history;
            bool free = !open && !offerActive;
            bool left = CategoriesLeft;
            if (tabButtons == null)
            {
                tabButtons = new[] { tabTalk, tabAsk, tabSocial, tabPlaces, tabPeople, tabThings, tabWork };
                catButtons = new[] { catTalk, catAsk, catSocial, catPlaces, catPeople, catThings, catWork };
            }
            int shownMask = CategoryMask();
            if (shownMask != lastCategoryMask)
                RestackCategories(shownMask);
            if (reopenPending && free && (Social.Current != null || ++reopenFrames > 30))
            {
                reopenPending = false;
                string remembered;
                reopenCategory = lastCategory.TryGetValue(NpcTypeKey(), out remembered) ? remembered : null;
                ReopenCategory(shownMask);
            }
            for (int i = 0; i < tabButtons.Length; i++)
                tabButtons[i].Enabled = free && !left && (shownMask & (1 << i)) != 0;
            bool respStep = InRespStep;
            bool mainMenu = free && left && !leftTopics && !askMenu && !respStep;
            bool subMenu = free && left && !leftTopics && askMenu && !respStep;
            for (int i = 0; i < catButtons.Length; i++)
            {
                Button b = catButtons[i];
                bool on = (shownMask & (1 << i)) != 0;
                b.Enabled = i <= 2 ? mainMenu && on : subMenu && (on || i == BitWork);
                Paint(b, false);
            }
            catAbout.Enabled = subMenu && AskAvailable();
            Paint(catAbout, false);
            catQuest.Enabled = subMenu && QuestEntry() != null;
            Paint(catQuest, false);
            catNews.Enabled = subMenu && TellCount(TalkManager.QuestionType.News) > 0;
            Paint(catNews, false);
            catWhere.Enabled = subMenu && TellCount(TalkManager.QuestionType.WhereAmI) > 0;
            Paint(catWhere, false);
            catOrgs.Enabled = subMenu && TellCount(TalkManager.QuestionType.OrganizationInfo) > 0;
            Paint(catOrgs, false);
            if (left) StackLeftMenu(shownMask);
            if (left)
            {
                // v0.43.2: the menus are rows of the topic list now (AddMenuRows); the buttons only lend wording + actions.
                catTalk.Enabled = false; catAsk.Enabled = false; catSocial.Enabled = false; catPlaces.Enabled = false;   // v0.92.2 perf: no array per frame
                catPeople.Enabled = false; catThings.Enabled = false; catWork.Enabled = false; catAbout.Enabled = false;
                catQuest.Enabled = false; catNews.Enabled = false; catWhere.Enabled = false; catOrgs.Enabled = false;
            }
            catBack.Enabled = free && left && (leftTopics || askMenu || respStep);
            if (catBack.Enabled)
            {
                string title = respStep ? respHeader[Mathf.Clamp(ToneIndex(), 0, respHeader.Length - 1)] : askPath ? PathSentence() : leftTitle == "Social" ? "Advanced Dialogue" : leftTitle;
                if (catBackTitle != title)
                {
                    catBackTitle = title;
                    labels[catBack].Text = Txt.Clean("< " + KhajiitText(title, false));   // setting Text re-lays the label out: only on change
                }
                Paint(catBack, false);
                if (!Over(catBack)) labels[catBack].TextColor = ColHeader;
                TextLabel bl = labels[catBack];
                catBack.Size = new Vector2(Mathf.Max(RightW, bl.TextWidth + 2), Mathf.Max(RowH, bl.TextHeight + 1));
                SetHeaderExtra(Mathf.Max(0f, bl.TextHeight + 3f - LeftHeaderH));
            }
            else if (left)
                SetHeaderExtra(mainMenu ? -LeftHeaderH : 0f);   // v0.43.2: the main menu's list starts at the top (no sentence header)
            if (!left || open)
                return;
            bool showTopics = (leftTopics || mainMenu || subMenu || (responseRows != null && respStep)) && !offerActive;
            topicArea.Enabled = showTopics;
            rail.Enabled = showTopics || offerActive;
            if (!showTopics)
            {
                rowsUp.Enabled = false;
                rowsDown.Enabled = false;
            }
        }

        // ---------------- Ask path (v0.39.0, user) ----------------
        // The Ask category is a sentence that grows with each step, worded by the tone picked in the main menu:
        // "Can I ask you about..." > "the directions to..." > "a pawn shop named..." > the shop's name. While inside
        // the path the other tones are greyed out; asking the question (or going back to the main menu) frees them.
        bool askMenu;          // the Ask step list (you / places / people / things / work) is open, or a step under it
        bool askPath;          // inside the Ask path
        bool askedSinceNav;    // a question was asked since the last step
        // v0.67.2 (user bug): once a question's answer is over, the menu goes back to the root menu (tone locked in the path).
        bool rootAfterAnswer, rootSawTalk;
        float rootAskedAt;
        void AskDone()
        {
            askedSinceNav = true;
            if (!CategoriesLeft) return;
            rootAfterAnswer = true;
            rootSawTalk = false;
            rootAskedAt = Time.unscaledTime;
        }
        void RootSwitch()
        {
            rootAfterAnswer = false;
            GoMainMenu();
            lastTopicList = null;
            firstRow = 0;
        }
        // v0.82.3 (user: no blink at all; 0.82.1 switched while the NPC talked and the blink moved to the click): the switch
        // back to the main menu happens inside the frame the talk ends, BEFORE the menus are shown again, so the first frame
        // with menus already has the main menu rows. Called from UpdateTalking's end branch.
        void RootSwitchAtTalkEnd()
        {
            if (!rootAfterAnswer || !rootSawTalk) return;
            if (!askPath && !leftTopics && !askMenu) { rootAfterAnswer = false; return; }
            if (offerActive || InRespStep || history) return;
            RootSwitch();
        }
        void TickRootAfterAnswer()
        {
            if (!rootAfterAnswer) return;
            if (!askPath && !leftTopics && !askMenu) { rootAfterAnswer = false; return; }   // already left the path
            if (IsTalking) { rootSawTalk = true; return; }
            // wait for the answer to be spoken (or 1.5 s if nothing was said, e.g. a service window opened)
            if (!rootSawTalk && Time.unscaledTime - rootAskedAt < 1.5f) return;
            if (offerActive || InRespStep || history) return;
            RootSwitch();
            // v0.82.1: menus already visible: build the main menu in this same frame (no frame of the old rows)
            SyncRows();
            ApplyLeftMenu();
        }
        string pathCat;        // "Ask" (about you), "Places", "People", "Things"
        string pathGroup;      // worded group inside Places ("a pawn shop named...")
        public static Color ColLocked = new Color(0.32f, 0.31f, 0.29f);

        static readonly string[] AskLeads = { "May I ask you about...", "Can I ask you about...", "What about..." };
        static readonly string[] RowEnd = { "?", "?", "?" };   // every lead is a question frame
        static readonly string[] BackRow = { "Let me ask about something else.", "Let me ask about something else.", "Something else." };
        static string AskLead(int t) { return ConversationModeMain.MenuSay("Ask", t, AskLeads, true); }
        static string CatPhrase(string cat, int t) { return ConversationModeMain.MenuSay("Ask:" + cat, t, CatPhrases[cat], false); }
        static readonly Dictionary<string, string[]> CatPhrases = new Dictionary<string, string[]>
        {
            { "Ask",    new[] { "yourself?", "yourself?", "yourself, then?" } },   // v0.68.5: completes the question; each row is a new full question ("What's your name?")
            { "Places", new[] { "the way to...", "the directions to...", "where to find..." } },
            { "People", new[] { "a certain person...", "someone named...", "somebody called..." } },
            { "Things", new[] { "a certain matter...", "something called...", "this thing..." } },
            { "Work",   new[] { "employment?", "any jobs that need doing?", "any jobs going?" } },
            { "Quest",  new[] { "any duties you need done?", "any tasks you need done?", "a job you'll pay for?" } },
            { "News",   new[] { "any news of late?", "what's been happening?", "the latest news?" } },
            { "Where",  new[] { "this place?", "this place?", "this place?" } },
            { "Occasion", new[] { "the occasion today?", "the occasion today?", "all the fuss today?" } },   // v0.88.0 holidays
            { "Orgs",   new[] { "one of the...", "one of the...", "one of the..." } },   // v0.77.19 (user-approved org path): kind rows continue it
        };

        bool ToneLocked { get { return (CategoriesLeft && askPath && !offerActive && !history) || (offerActive && OfferToneLock && !history) || (ResponseToneLock && responseRows != null && !offerActive && !history); } }
        public bool ResponseToneLock;   // v0.41.0: a response sub-menu (excuses, bribe sums) keeps the tone it was opened with
        public bool OfferToneLock;   // v0.40.0: response sub-menus keep the tone they were opened with
        public bool OfferActive { get { return offerActive; } }

        void ToneClick(int index, Button original)
        {
            if (ToneLocked && index != ToneIndex()) return;
            Press(original);
        }

        void OpenAskMenu()
        {
            orgOpen = false; orgGroup = null;
            askMenu = true;
            askPath = true;
            askedSinceNav = false;
            pathCat = null;
            pathGroup = null;
            leftTopics = false;
            Remember("Ask");
        }

        void EnterAskSub(string cat, Button first, Button second)
        {
            EnterCategory(cat, first, second);
            askMenu = true;
            askPath = true;
            askedSinceNav = false;
            pathCat = cat;
            pathGroup = null;
            lastTopicList = null;
        }

        static ServiceEntry QuestEntry()
        {
            foreach (ServiceEntry e in ConversationModeMain.CurrentServices)
                if (e.Quest) return e;
            return null;
        }

        // v0.39.3 (user): the guild's "Get quest" is asked from the Ask path, worded like the rest of the sentence.
        void AskQuest()
        {
            ServiceEntry e = QuestEntry();
            if (e == null || ConversationModeMain.Instance == null) return;
            int t = ToneIndex();
            e.SaidAs = AskLead(t).TrimEnd('.') + " " + CatPhrase("Quest", t);
            AskDone();
            ConversationModeMain.Instance.UseService(e);
        }

        // How many rows of a kind the window's Talk (tell me about) list holds; -1 = not built yet.
        // v0.39.9 (audit): the menu asks these several times a frame; the answers are kept for a quarter second.
        static float tellCountsAt = -1f;
        static object tellCountsList;
        static int tellNews, tellWhere, tellOrgs;
        static int TellCount(TalkManager.QuestionType qt)
        {
            TalkManager tm0 = TalkManager.Instance;
            object l0 = tm0 != null ? tm0.ListTopicTellMeAbout : null;
            if (l0 == null || l0 != tellCountsList || Time.realtimeSinceStartup - tellCountsAt > 0.25f)
            {
                tellCountsList = l0;
                tellCountsAt = Time.realtimeSinceStartup;
                tellNews = CountTell(TalkManager.QuestionType.News);
                tellWhere = CountTell(TalkManager.QuestionType.WhereAmI);
                tellOrgs = CountTell(TalkManager.QuestionType.OrganizationInfo);
            }
            return qt == TalkManager.QuestionType.News ? tellNews : qt == TalkManager.QuestionType.WhereAmI ? tellWhere
                : qt == TalkManager.QuestionType.OrganizationInfo ? tellOrgs : CountTell(qt);
        }

        static int CountTell(TalkManager.QuestionType qt)
        {
            TalkManager tm = TalkManager.Instance;
            List<TalkManager.ListItem> list = tm != null ? tm.ListTopicTellMeAbout : null;
            if (list == null) return qt == TalkManager.QuestionType.OrganizationInfo ? 0 : -1;
            int n = 0;
            foreach (TalkManager.ListItem it in list)
                if (it != null && it.type == TalkManager.ListItemType.Item && (qt == TalkManager.QuestionType.OrganizationInfo ? RealOrg(it) : it.questionType == qt)) n++;
            return n;
        }

        // v0.81.1 (user 2026-12-21 00:14: "AD as its own separate category on CM's main menu"): Advanced Dialogue marks its own
        // topics (Any advice?, Who are you?, places, deities...) as OrganizationInfo without a real faction. Only a topic that
        // resolves to a real faction is an organisation (Ask path, org picker); the rest stay in the Advanced Dialogue category.
        internal static bool RealOrg(TalkManager.ListItem it)
        {
            if (it == null || it.type != TalkManager.ListItemType.Item || it.questionType != TalkManager.QuestionType.OrganizationInfo || it.factionID <= 0) return false;
            try
            {
                DaggerfallConnect.Arena2.FactionFile.FactionData fd;
                return GameManager.Instance.PlayerEntity.FactionData.GetFactionData(it.factionID, out fd) && fd.id != 0;
            }
            catch { return false; }
        }

        bool OrgPath { get { return CategoriesLeft && askPath && leftTopics && pathCat == "Orgs"; } }

        // v0.77.19 (user-approved org path fix, Player Writer 2): the kind row continues "one of the..." with the plural kind
        // and hands over to the name row: "one of the guilds, namely..." (Polite) / "one of the guilds, the one called..." (Normal, Blunt).
        static readonly string[] OrgPlurals = { "guilds", "temples", "knightly orders", "other groups" };
        static string OrgGroupPhrase(string group, int tone)
        {
            int i = Array.IndexOf(OrgGroups, group);
            return OrgPlurals[i < 0 ? 3 : i] + (tone == 0 ? ", namely..." : ", the one called...");
        }

        // v0.39.5 (user): "Any news?" / "Where am I?" asked straight from the Ask path, worded like the sentence.
        void AskTalkItem(TalkManager.QuestionType qt, string cat)
        {
            int t = ToneIndex();
            string said = AskLead(t).TrimEnd('.') + " " + CatPhrase(cat, t);
            SetMode(false, false);
            Press(origTellMeAbout);
            List<TalkManager.ListItem> list = Reflect.Field<object>(window, "listCurrentTopics") as List<TalkManager.ListItem>;
            if (list == null) return;
            int index = -1;
            for (int i = 0; i < list.Count && i < topics.Count; i++)
                if (list[i] != null && list[i].type == TalkManager.ListItemType.Item && list[i].questionType == qt) { index = i; break; }
            if (index < 0) return;
            AskDone();
            selectedRow = index;
            topics.SelectIndex(index);
            FieldInfo tf = Reflect.Find(window.GetType(), "selectedTalkTone");
            if (tf != null) QuestionFor(index, list[index], tf.GetValue(window));
            FieldInfo q = Reflect.Find(window.GetType(), "currentQuestion");
            if (q != null) q.SetValue(window, said);
            if (ConversationModeMain.Refused && Reflect.HasMethod(window, "SetQuestionAnswerPairInConversationListbox"))
            {
                Reflect.Invoke(window, "SetQuestionAnswerPairInConversationListbox", said, TalkPatches.Expand(TalkManager.Instance, ConversationModeMain.RefusalRecord));
                return;
            }
            string key = TopicKey(list[index]);
            if (qt == TalkManager.QuestionType.WhereAmI) whereKey = key;
            if (!ConversationModeMain.Refused) MarkAsked(key);
            Social.AnswerSwallowed = false;
            topics.UseSelectedItem();
            if (Social.AnswerSwallowed) UnmarkAsked(key);
            Social.AnswerSwallowed = false;
            lastTopicList = null;
        }

        // v0.88.0 holidays: the NPC explains today's occasion its own way (keenness, Holidays.Explain)
        void AskOccasion()
        {
            SocialContext c = Social.Current;
            if (c == null) return;
            int t = ToneIndex();
            string said = AskLead(t).TrimEnd('.') + " " + CatPhrase("Occasion", t);
            string key = Holidays.OccasionKey(c);
            string answer;
            try { answer = Holidays.Explain(c); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Holidays: explain: " + e.Message); answer = "..."; }
            AskDone();
            MarkAsked(key);
            ShowQA(said, answer);
            keepScroll = true;
        }

        void AskWork()
        {
            SetAsk(false);
            Press(origWhereIs);
            Press(origWork);
            Press(origOkay);
            AskDone();
        }

        int navBackIndex = -1;   // the window's "Previous list" row inside a Places group (hidden in the path)

        void BackClicked()
        {
            if (InRespStep)
            {
                Action b = respBack;   // v0.41.0: a response step steps back to the leads
                respHeader = null;
                ResponseToneLock = false;
                responseVersion = ++versionCounter;
                if (b != null) b();
                return;
            }
            if (OrgPath && orgGroup != null)   // v0.77.19: the kind step always shows in the path, so Back always returns to it
            {
                orgGroup = null;   // v0.39.5: back to the kinds of organisation
                askedSinceNav = false;
                lastTopicList = null;
                firstRow = 0;
                return;
            }
            orgOpen = false; orgGroup = null;
            if (leftTopics && askPath && navBackIndex >= 0 && navBackIndex < topics.Count)
            {
                // Inside a group: one step back, to the kinds of place.
                askedSinceNav = false;
                topics.SelectIndex(navBackIndex);
                topics.UseSelectedItem();
                navBackIndex = -1;
                lastTopicList = null;
                firstRow = 0;
                return;
            }
            if (leftTopics)
            {
                leftTopics = false;
                if (askMenu) { askedSinceNav = false; pathCat = null; pathGroup = null; }
                else askPath = false;
                return;
            }
            askMenu = false;
            askPath = false;
            askedSinceNav = false;
            pathCat = null;
            pathGroup = null;
        }

        string PathSentence()
        {
            int t = ToneIndex();
            var parts = new List<string> { AskLead(t) };
            string[] cp;
            if (leftTopics && pathCat != null && CatPhrases.TryGetValue(pathCat, out cp)) parts.Add(CatPhrase(pathCat, t));   // v0.77.19: Orgs keeps "one of the..." too
            if (leftTopics && pathGroup != null) parts.Add(pathGroup);
            for (int i = 0; i < parts.Count - 1; i++) parts[i] = parts[i].TrimEnd('.');
            return string.Join(" ", parts.ToArray());
        }

        static string Article(string noun) { return "aeiou".IndexOf(char.ToLowerInvariant(noun[0])) >= 0 ? "an " : "a "; }

        // Singular names of the vanilla Places groups (by their localized captions).
        static Dictionary<string, string> groupSingular;
        static string Singular(string caption)
        {
            if (groupSingular == null)
            {
                groupSingular = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string[][] map =
                {
                    new[] { "Alchemists", "alchemist" }, new[] { "Armorers", "armorer" }, new[] { "Banks", "bank" },
                    new[] { "Bookstores", "bookstore" }, new[] { "Clothingstores", "clothing store" }, new[] { "Gemstores", "gem store" },
                    new[] { "Generalstores", "general store" }, new[] { "Guilds", "guild hall" }, new[] { "Libraries", "library" },
                    new[] { "Pawnshops", "pawn shop" }, new[] { "Taverns", "tavern" }, new[] { "Weaponsmiths", "weaponsmith" },
                    new[] { "Localtemples", "temple" }, new[] { "General", "place" }, new[] { "Regional", "#regional" },
                };
                foreach (string[] m in map)
                {
                    string loc = null;
                    try { loc = TextManager.Instance.GetLocalizedText(m[0]); } catch { }
                    if (!string.IsNullOrEmpty(loc)) groupSingular[loc.Trim()] = m[1];
                    groupSingular[m[0]] = m[1];
                }
            }
            string v;
            return caption != null && groupSingular.TryGetValue(caption.Trim(), out v) ? v : null;
        }

        static readonly string[] RegionalPhrases = { "any such place in the region...", "a place elsewhere in the region...", "anywhere else around here..." };

        static string GroupPhrase(string caption, int tone)
        {
            string noun = Singular(caption);
            if (noun == "#regional") return RegionalPhrases[tone];
            if (noun == null) return string.IsNullOrEmpty(caption) ? "..." : caption.Trim().ToLowerInvariant() + "...";
            switch (tone)
            {
                case 0: return Article(noun) + noun + " by the name of...";
                case 2: return "the " + noun + " called...";
                default: return Article(noun) + noun + " named...";
            }
        }

        // Inside a group the window's list starts with its "previous list" row; the group is the parent item whose
        // children are this list.
        static string CurrentGroupPhrase(List<TalkManager.ListItem> list, int tone)
        {
            if (list == null || list.Count == 0 || list[0] == null || list[0].type != TalkManager.ListItemType.NavigationBack) return null;
            List<TalkManager.ListItem> parents = list[0].listParentItems;
            if (parents == null) return null;
            foreach (TalkManager.ListItem p in parents)
                if (p != null && p.type == TalkManager.ListItemType.ItemGroup && p.listChildItems == list)
                    return GroupPhrase(p.caption, tone);
            return null;
        }

        // v0.52.0 (user todo): a Khajiit player speaks of itself as "this one" (Immersive > KhajiitSpeech). Our own
        // dialogue rows, the sentence header and the said line; vanilla topic names (kind 0) and organisations (2) stay.
        public static bool KhajiitSpeechOn = true;
        internal static bool KhajiitPlayer()
        {
            try { return KhajiitSpeechOn && GameManager.Instance.PlayerEntity.Race == DaggerfallWorkshop.Game.Entity.Races.Khajiit; } catch { return false; }
        }
        internal static string KhajiitText(string text, bool continuation, bool saidBefore = false)
        {
            return KhajiitPlayer() ? KhajiitSpeech.Convert(text, continuation, saidBefore) : text;
        }
        // v0.54.4 (user: "I spoke to a khajiit that spoke in first person"): every NPC line a Khajiit says (ours, the
        // writer's fallbacks without a Race:Khajiit variant, vanilla answers and quest text) is put into "this one"
        // speech when it still has I / me / my. Same rules and setting as the player side (Immersive > KhajiitSpeech).
        // Each converted line is logged once, so the writer can see which lines still lack a Khajiit variant.
        int khNpc = -1;
        readonly Dictionary<ListBox.ListItem, string> khSeen = new Dictionary<ListBox.ListItem, string>();
        static readonly HashSet<string> khLogged = new HashSet<string>();
        bool KhajiitNpc()
        {
            if (khNpc < 0)
            {
                string r = null;
                try { if (TalkManager.Instance != null) r = Archetypes.RaceKey(TalkManager.Instance); } catch { }
                khNpc = KhajiitSpeechOn && r == "Khajiit" ? 1 : 0;
            }
            return khNpc == 1;
        }
        string KhajiitNpcText(string text)
        {
            if (string.IsNullOrEmpty(text) || !KhajiitNpc()) return text;
            try { return KhajiitSpeech.Convert(text, false); } catch { return text; }
        }
        void KhajiitNpcItem(ListBox.ListItem item)
        {
            if (!KhajiitNpc() || item.textLabel == null) return;
            string t = item.textLabel.Text;
            string seen;
            if (string.IsNullOrEmpty(t) || (khSeen.TryGetValue(item, out seen) && seen == t)) return;
            string k = KhajiitNpcText(t);
            khSeen[item] = k;
            if (k == t) return;
            item.textLabel.Text = k;
            if (khLogged.Add(t) && khLogged.Count <= 300)
                Debug.Log("[ConversationMode] Khajiit voice: first-person line put into Khajiit speech: \"" + t + "\"");
        }

        string Kh(Row r, string text)
        {
            if (r == null || r.kind == 0 || r.kind == 2 || string.IsNullOrEmpty(text)) return text;
            bool cont = InRespStep || askPath;
            // v0.73.2: a row after a header that already said "this one" in the same sentence says "it" / "its"
            bool said = false;
            if (cont && KhajiitPlayer())
                try { said = KhajiitSpeech.OpenSentenceHasFirstPerson(InRespStep ? respHeader[Mathf.Clamp(ToneIndex(), 0, respHeader.Length - 1)] : PathSentence()); } catch { }
            return KhajiitText(text, cont, said);
        }

        void SetButtonText(Button b, string text)
        {
            TextLabel l;
            if (b == null || !labels.TryGetValue(b, out l)) return;
            string t = Txt.Clean(text);
            if (l.Text == t) return;
            l.Text = t;
            b.Size = new Vector2(Mathf.Max(RightW, l.TextWidth + 2), RowH);
        }

        int stackKey = int.MinValue;
        void StackLeftMenu(int mask)
        {
            int t = ToneIndex();
            SetButtonText(catAsk, AskLead(t));
            SetButtonText(catAbout, CatPhrase("Ask", t));
            SetButtonText(catPlaces, CatPhrase("Places", t));
            SetButtonText(catPeople, CatPhrase("People", t));
            SetButtonText(catThings, CatPhrase("Things", t));
            SetButtonText(catWork, CatPhrase("Work", t));
            SetButtonText(catQuest, CatPhrase("Quest", t));
            SetButtonText(catNews, CatPhrase("News", t));
            SetButtonText(catWhere, CatPhrase("Where", t));
            SetButtonText(catOrgs, CatPhrase("Orgs", t));
            bool quest = QuestEntry() != null;
            bool news = TellCount(TalkManager.QuestionType.News) > 0, where = TellCount(TalkManager.QuestionType.WhereAmI) > 0, orgs = TellCount(TalkManager.QuestionType.OrganizationInfo) > 0;
            int key = mask * 8 + (askMenu ? 1 : 0) + (AskAvailable() ? 2 : 0) + (quest ? 1 << 20 : 0) + (news ? 1 << 21 : 0) + (where ? 1 << 22 : 0) + (orgs ? 1 << 23 : 0) + Mathf.RoundToInt(headerExtra) * 4096;
            if (key == stackKey) return;
            stackKey = key;
            float y = TopicsRect.y;
            SetAnchorY(anchoredLeft, catSocial, y); y += RowH;
            SetAnchorY(anchoredLeft, catAsk, y);
            y = TopY;   // the steps sit under the sentence header
            if (AskAvailable()) { SetAnchorY(anchoredLeft, catAbout, y); y += RowH; }
            if (where) { SetAnchorY(anchoredLeft, catWhere, y); y += RowH; }
            if (news) { SetAnchorY(anchoredLeft, catNews, y); y += RowH; }
            foreach (KeyValuePair<Button, int> kv in new[] { new KeyValuePair<Button, int>(catPlaces, 8), new KeyValuePair<Button, int>(catPeople, 16), new KeyValuePair<Button, int>(catThings, 32) })
                if ((mask & kv.Value) != 0) { SetAnchorY(anchoredLeft, kv.Key, y); y += RowH; }
            if (orgs) { SetAnchorY(anchoredLeft, catOrgs, y); y += RowH; }
            SetAnchorY(anchoredLeft, catWork, y);   // v0.42.1 (user): no gap before the work rows
            if (quest) SetAnchorY(anchoredLeft, catQuest, y + RowH);
        }

        void SetHeaderExtra(float extra)
        {
            extra = Mathf.Round(extra);
            if (Mathf.Approximately(extra, headerExtra)) return;
            headerExtra = extra;
            SetAnchorY(anchoredLeft, topicArea, TopY);
            SetAnchorY(anchoredLeft, rail, TopY);
            SetAnchorY(anchoredLeft, rowsUp, TopY - 13);
            if (topicBottom > 0f) SetTopicBottom(topicBottom);
            stackKey = int.MinValue;
        }

        // v0.34.0 (user): categories with nothing to ask about (some NPCs have empty Places, People or Things) are hidden
        // and the rest close up. Bit i = tabButtons[i] / catButtons[i]; Talk and Work always show.
        int lastCategoryMask = -1;

        // v0.36.1: bits Talk 1, Ask 2 (only when there is something to ask the NPC), Places 4, People 8, Things 16, Work 32.
        // v0.37.0: Social is bit 4 (only while a social act is open to the player): Places 8, People 16, Things 32, Work 64.
        const int BitWork = 6;
        static int CategoryMask()
        {
            // v0.39.0 (user): Talk is part of Social, which always shows; Ask always shows (Work is in it).
            int mask = 2 | (1 << BitWork);
            TalkManager tm = TalkManager.Instance;
            if (!CategoriesLeft || SocialAvailable(tm)) mask |= 4;   // v0.39.7: empty Social hides
            if (tm == null) return mask | 8 | 16 | 32;
            if (HasTopics(tm.ListTopicLocation)) mask |= 8;
            if (HasTopics(tm.ListTopicPerson)) mask |= 16;
            if (HasTopics(tm.ListTopicThings)) mask |= 32;
            return mask;
        }

        static float socialAt = -1f;
        static bool socialAvail;
        static bool SocialAvailable(TalkManager tm)
        {
            if (Time.realtimeSinceStartup - socialAt > 0.25f)
            {
                socialAt = Time.realtimeSinceStartup;
                socialAvail = OtherTalkTopics(tm);
            }
            return socialAvail;
        }

        // Talk-list rows that stay in Social (not news / where am I / organisations, which are Ask steps).
        static bool OtherTalkTopics(TalkManager tm)
        {
            List<TalkManager.ListItem> list = tm != null ? tm.ListTopicTellMeAbout : null;
            if (list == null) return true;
            foreach (TalkManager.ListItem it in list)
                if (it != null && it.type == TalkManager.ListItemType.Item && it.questionType != TalkManager.QuestionType.News
                    && it.questionType != TalkManager.QuestionType.WhereAmI && !RealOrg(it))   // v0.81.1: AD's own "organisation" topics stay here
                    return true;
            return false;
        }

        // v0.81.3 (user 2026-12-21: never asked for it): a refusing NPC can still be asked about itself; Web [First:NameGive] and
        // [Sum:AboutGuard] Refused rows decide whether it answers. The old "hidden when the NPC refuses" (v0.21.0) was assumed.
        internal static bool AskAvailable() { return AboutTalk.Active; }

        static bool HasTopics(List<TalkManager.ListItem> list)
        {
            if (list == null) return true;   // not built yet: keep the category
            foreach (TalkManager.ListItem it in list)
            {
                if (it == null) continue;
                if (it.type == TalkManager.ListItemType.Item) return true;
                if (it.type == TalkManager.ListItemType.ItemGroup && it.listChildItems != null && HasTopics(it.listChildItems)) return true;
            }
            return false;
        }

        void RestackCategories(int mask)
        {
            lastCategoryMask = mask;
            float ty = 62, cy = TopicsRect.y;
            for (int i = 0; i < tabButtons.Length; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                if (i == BitWork) { ty += 3; cy += 3; }   // gap before Work
                SetAnchorY(anchoredRight, tabButtons[i], ty);
                SetAnchorY(anchoredLeft, catButtons[i], cy);
                ty += RowH; cy += RowH;
                if (i <= 2 && (mask & (~0 << (i + 1)) & 7) == 0) { ty += 3; cy += 3; }   // gap after the Talk / Ask / Social group
            }
        }

        static void SetAnchorY(List<KeyValuePair<BaseScreenComponent, Vector2>> list, BaseScreenComponent c, float y)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Key == c)
                    list[i] = new KeyValuePair<BaseScreenComponent, Vector2>(c, new Vector2(list[i].Value.x, y));
        }

        // The talk window is reused between conversations: start each one in the normal view.
        public void OnConversationStart()
        {
            if (Hidden) SetMode(0);   // v0.57.0: every conversation starts in Talk
            handAnim = HandNone; if (fistPanel != null) fistPanel.Enabled = false;   // v0.63.9 / v0.97.1
            orgOpen = false; orgGroup = null;
            khNpc = -1; khSeen.Clear();   // v0.54.4
            lastRefreshReal = -1f;
            dispositionShown = int.MinValue; dispAnimT = -1f;   // v0.60.9 (audit): no glow/shake on open against the last NPC's value
            if (talking) StopTalking();
            keepMenuNext = keepMenuLine = false;
            sentences.Clear(); sentIdx = 0; sentKeepMenu = false;   // v0.93.0
            SweepReadbacks(true);
            PruneLabelMaps();
            newThisTalk.Clear();
            baselined.Clear();
            string npcKey = TalkManager.Instance != null ? Social.NpcKey(TalkManager.Instance) : null;
            npcSeenBefore = npcKey != null && seenTopics.ContainsKey(npcKey);
            askMode = false;
            socialMode = false;
            askMenu = false;
            askPath = false;
            askedSinceNav = false;
            pathCat = null;
            pathGroup = null;
            // v0.54.3 (user): every conversation starts at the main menu, even with the same NPC again: no remembered
            // category, no open response step, no tone lock left over.
            reopenPending = false;
            reopenCategory = null;
            reopenFrames = 0;
            responseRows = null;
            respHeader = null;
            respBack = null;
            ResponseToneLock = false;
            OfferToneLock = false;
            parked = null; menuReplaced = null; inAside = false; mainMenuPending = false;   // v0.99.47
            ToneFeedback.Reset();
            feedbackStart = -100f;
            feedbackText = null;
            if (offerMeta != null) offerMeta.Enabled = false;
            leftTopics = false;
            leftTitle = "";
            history = false;
            historyWasOpen = false;
            portraitShift = 0f;
            historyCount = -1;
            ConversationModeMain.LookShiftPixels = 0f;
            solidEdges = false;
            EndOffer();
            lastNpcIndex = -1;
            lastSubtitle = null;        // v0.21.3: the same greeting from the same NPC types out again next time
            lastSubtitleIndex = -2;
            catBackTitle = null;
            ResetGreetingHold();
        }

        // ---------------- v0.95.0 Dynamic responses (timed replies), user go 2026-12-22 16:59 ----------------
        // research/quick-replies-spec.md. A timed offer (the Second chances rows) is drawn in the middle of the right panel
        // instead of the left menu: an optional header (the sentence so far), a plain tone word and the rows. The clock
        // (ConversationModeMain.QuickOffer sets it) runs while the rows show and the NPC isn't speaking; menus, categories
        // and tone switches never move it; the rows fade as it runs out; at 0 the offer lapses (QuickLapse).
        //
        // v0.95.5 (user 12-22 17:31: "build and document it so we can easily just integrate it into the left hand menu
        // if I change my mind"): the ENGINE (clock, priority, lapse, quick-wit bonus) is split from the DISPLAY.
        //   QuickTimed      = a timed offer is live (engine; the clock ticks in QuickTick wherever the rows are drawn).
        //   QuickOnLeft     = THE ONE SWITCH for where the rows are drawn. false = right side (UpdateQuickPanel, today);
        //                     true = the normal left menu rows (AddResponseRows), faded per row in the row loop
        //                     (search "QuickOnLeft"), click through RowClicked with the same quick-wit bonus.
        //   QuickShown      = timed AND drawn on the right (only the right-side display code reads it).
        // Left-mode limits (not built while the right side is the choice): a step still shows the normal left Back row,
        // and the rows only show in the main menu or the step, like any response rows (the clock keeps running while
        // the player browses, so that is not a cheese). Doc: mods/ConversationMode/quick-replies-display.md.
        public static bool QuickPanel = true;          // setting Immersive > QuickReplies (off = the old left-menu rows, no clock)
        public static float QuickTimeScale = 1f;       // setting Immersive > QuickReplyTime (accessibility)
        public static bool QuickOnLeft = false;        // display switch (see above); not a setting yet (user still deciding)
        public bool QuickRows;                         // the current response rows are a timed offer
        public bool QuickTimed { get { return (QuickPanel || AssHold) && CategoriesLeft && QuickRows && responseRows != null && responseRows.Count > 0; } }   // v0.99.38: a scene's choices use the right panel whatever the QuickReplies setting
        public bool QuickShown { get { return QuickTimed && !QuickOnLeft; } }
        public float QuickWindow { get; private set; }
        public float QuickLeft { get; private set; }
        public bool QuickIsStep { get; private set; }
        public string QuickStepName { get; private set; }
        public float QuickShownAt { get; private set; }
        int quickClockVersion = -1;
        // ---- v0.99.47: the timed offer is its own menu (user 12-24 00:42) ----
        // "make sure the dynamic response menu is it's own menu and isn't affected by the lefthand menu ... it should only
        // be hidden by fading out or by the player progressing the conversation". The left menu's steps (Services, a mod's
        // menu, the holiday greeting, Together) and the timed offers share one row slot (responseRows), so opening a step
        // used to drop the offer. Now, while a left step is open, the offer is kept aside in `parked`: the right panel keeps
        // drawing it and its clock keeps running, and every offer action (draw, tick, lapse, click, close) runs with the
        // offer swapped back into the slot for that moment (RunAside), so the offer systems see their own rows and version.
        // When the left step closes, the offer goes back into the slot. Asking a topic, picking a reply or the clock
        // running out still end it as before. Versions come from one counter, so a swapped-back slot keeps its own id.
        class RowSlot
        {
            public List<ResponseRow> Rows; public string[] Header; public Action Back, Other; public bool ToneLock, Service, Gold, Quick;
            public int Version, ClockVersion, FirstRow; public float Window, Left, ShownAt; public bool IsStep; public string StepName;
        }
        RowSlot parked, menuReplaced;
        bool inAside, mainMenuPending;
        int versionCounter;
        public bool QuickParked { get { return parked != null; } }
        // A left-menu step: rows with a header, set up by a step of the services path / a mod's menu (ServiceRows), not an offer.
        bool IsMenuStep { get { return CategoriesLeft && responseRows != null && respHeader != null && ServiceRows && !QuickRows && !AssHold; } }

        RowSlot SaveSlot()
        {
            return new RowSlot {
                Rows = responseRows, Header = respHeader, Back = respBack, Other = OnOtherChoice, ToneLock = ResponseToneLock, Service = ServiceRows,
                Gold = GoldHud, Quick = QuickRows, Version = responseVersion, ClockVersion = quickClockVersion, FirstRow = firstRow,
                Window = QuickWindow, Left = QuickLeft, ShownAt = QuickShownAt, IsStep = QuickIsStep, StepName = QuickStepName };
        }

        void LoadSlot(RowSlot s)
        {
            responseRows = s != null ? s.Rows : null;
            respHeader = s != null ? s.Header : null;
            respBack = s != null ? s.Back : null;
            OnOtherChoice = s != null ? s.Other : null;
            ResponseToneLock = s != null && s.ToneLock;
            ServiceRows = s != null && s.Service;
            GoldHud = s != null && s.Gold;
            QuickRows = s != null && s.Quick;
            responseVersion = s != null ? s.Version : ++versionCounter;
            quickClockVersion = s != null ? s.ClockVersion : -1;
            if (s != null) { firstRow = s.FirstRow; QuickWindow = s.Window; QuickLeft = s.Left; QuickShownAt = s.ShownAt; QuickIsStep = s.IsStep; QuickStepName = s.StepName; }
        }

        // Runs an offer action with the offer in the row slot, then puts the left step back. The offer that comes out
        // (cleared, the same, or a next timed step) decides what is kept aside.
        void RunAside(Action a)
        {
            if (inAside || parked == null) { a(); return; }
            RowSlot menu = SaveSlot();
            bool menuOpen = menu.Rows != null;
            LoadSlot(parked);
            parked = null;
            inAside = true;
            try { a(); }
            catch (Exception ex) { Debug.LogWarning("[ConversationMode] Timed reply (set aside): " + ex.Message); }
            finally
            {
                inAside = false;
                if (menuOpen)
                {
                    bool offerLeft = responseRows != null && responseRows.Count > 0;
                    if (offerLeft && QuickTimed) { parked = SaveSlot(); LoadSlot(menu); }
                    else if (!offerLeft) LoadSlot(menu);
                    else { mainMenuPending = false; }   // untimed rows from the offer take the left, as before v0.99.47
                    lastTopicList = null;
                }
            }
        }

        // For the offer systems (Second chances, double down, banter, touch invites): run their own check/clear on the offer
        // wherever it is (in the slot, or kept aside while a left step is open).
        public void WithOffer(Action a) { if (parked != null && !inAside) RunAside(a); else a(); }

        // A left-menu entry (Services, a mod's menu, holiday greeting, Together): with a timed offer on the right, the offer
        // stays (kept aside) instead of lapsing; without one, the old "moving on" (OtherChoice) as before.
        void OpenFromMenu(Action open)
        {
            if (QuickShown && !inAside && parked == null)
            {
                parked = SaveSlot();
                responseRows = null; respHeader = null; respBack = null; OnOtherChoice = null; ResponseToneLock = false; ServiceRows = false;
                QuickRows = false; GoldHud = false; responseVersion = ++versionCounter; lastTopicList = null;
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Timed reply: kept on the right while a menu step opens.");
                open();
                if (responseRows == null && parked != null) { LoadSlot(parked); parked = null; lastTopicList = null; }   // nothing opened on the left
                return;
            }
            OtherChoice();
            open();
        }

        // Next layout tick after SetResponseRows: a new timed offer that replaced an open left step goes to the right panel
        // and the step comes back; untimed rows that were held from the main menu go there now.
        void ParkReplacedOffer()
        {
            RowSlot m = menuReplaced;
            menuReplaced = null;
            if (m != null && m.Rows != null && QuickTimed && !QuickOnLeft && !AssHold && respHeader == null)
            {
                if (parked != null) Debug.Log("[ConversationMode] Timed reply: a newer offer replaces the one kept aside.");
                parked = SaveSlot();
                LoadSlot(m);
                lastTopicList = null;
                mainMenuPending = false;
                if (ConversationModeMain.HiddenLog) Debug.Log("[ConversationMode] Timed reply: offer moved to the right, the menu step stays open.");
            }
            if (mainMenuPending)
            {
                mainMenuPending = false;
                if (CategoriesLeft && responseRows != null && respHeader == null && !QuickShown) GoMainMenu();
            }
        }

        internal static bool AsideTestRun(out string why)
        {
            why = null;
            bool qp = QuickPanel, cl = CategoriesLeft, ql = QuickOnLeft;
            QuickPanel = true; CategoriesLeft = true; QuickOnLeft = false;
            try
            {
                var l = (ConversationLayout)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ConversationLayout));
                var offer = new List<ResponseRow> { new ResponseRow { Labels = new[] { "a", "a", "a" } } };
                var step = new List<ResponseRow> { new ResponseRow { Labels = new[] { "b", "b", "b" } } };
                l.responseRows = offer; l.QuickRows = true; l.responseVersion = l.versionCounter = 5; l.quickClockVersion = 5; l.QuickLeft = 3f;
                l.parked = l.SaveSlot();
                l.responseRows = step; l.respHeader = new[] { "h", "h", "h" }; l.ServiceRows = true; l.QuickRows = false; l.responseVersion = ++l.versionCounter;
                int seen = -1; List<ResponseRow> seenRows = null;
                l.RunAside(() => { seen = l.responseVersion; seenRows = l.responseRows; });
                if (seen != 5 || seenRows != offer) { why = "aside did not swap the offer in (" + seen + ")"; return false; }
                if (l.responseRows != step || l.responseVersion != 6) { why = "the step was not put back"; return false; }
                // QuickTimed needs CategoriesLeft; without it the kept offer is dropped (untimed) or kept: either way the step stays
                l.RunAside(() => { l.responseRows = null; });
                if (l.parked != null || l.responseRows != step) { why = "a cleared offer was kept or the step lost"; return false; }
                return true;
            }
            catch (Exception e) { why = e.GetType().Name + ": " + e.Message; return false; }
            finally { QuickPanel = qp; CategoriesLeft = cl; QuickOnLeft = ql; }
        }

        public void StartQuickClock(float seconds, bool step, string stepName)
        {
            QuickWindow = Mathf.Max(0.5f, seconds);
            QuickLeft = QuickWindow;
            QuickIsStep = step;
            QuickStepName = stepName;
            quickClockVersion = responseVersion;
            QuickShownAt = -1f;
        }
        public float QuickFraction { get { return QuickWindow > 0f ? Mathf.Clamp01(QuickLeft / QuickWindow) : 0f; } }
        // v0.97.9 (user go 12-22 21:53, tester: "fade too fast for the amount of text"): the words the player has to read in
        // the offer now on screen, the sentence-so-far header and every row, in the current tone.
        public int QuickWordsOnScreen()
        {
            int tone = ToneIndex(), n = 0;
            try
            {
                if (respHeader != null && respHeader.Length > 0) n += WordCount(respHeader[Mathf.Clamp(tone, 0, respHeader.Length - 1)]);
                if (responseRows != null)
                    foreach (ResponseRow rr in responseRows)
                        if (rr != null && rr.Labels != null && rr.Labels.Length > 0) n += WordCount(rr.Labels[Mathf.Clamp(tone, 0, rr.Labels.Length - 1)]);
            }
            catch { }
            return n;
        }
        public static int WordCount(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0; bool inWord = false;
            for (int i = 0; i < s.Length; i++)
            {
                bool w = char.IsLetterOrDigit(s[i]);
                if (w && !inWord) n++;
                inWord = w || (inWord && (s[i] == '\'' || s[i] == '-'));
            }
            return n;
        }

        const float QuickW = 128f;
        Panel quickArea;
        TextLabel quickHeadLabel, quickToneLabel;
        readonly List<Button> quickButtons = new List<Button>();
        readonly List<TextLabel> quickRowLabels = new List<TextLabel>();
        int quickBuiltVersion = -1, quickBuiltTone = -1;
        float quickBuiltRowH = -1f;
        static readonly string[] QuickToneWords = { "Polite", "Normal", "Blunt" };

        // The engine: the clock runs while a timed offer is live (either display) and the NPC is not speaking.
        void QuickTick()
        {
            if (!QuickTimed || quickClockVersion != responseVersion) return;
            if (QuickShownAt < 0f) QuickShownAt = Time.realtimeSinceStartup;
            if (!IsTalking) QuickLeft -= Time.unscaledDeltaTime;
            if (QuickLeft <= 0f)
            {
                if (quickArea != null) quickArea.Enabled = false;
                ConversationModeMain m = ConversationModeMain.Instance;
                if (m != null) m.QuickLapse(this);
                else OtherChoice();
            }
        }

        // Alpha of a timed row/header: full to nothing over the window (both displays).
        // v0.96.0 (user 12-22 18:38: "too linear ... a more curved fade out, so it's easier to read them"): an ease-in curve,
        // alpha = 1 - elapsed^QuickFadeCurve. The replies stay nearly solid most of the window and fade fast near the end
        // (curve 3: 97% at a third, 88% at half, 49% at 80%, 0 at the end). 1 = the old linear fade.
        public static float QuickFadeCurve = 3f;   // user 18:41: "stays a little long on the initial less transparent state and then it rolls off"
        float QuickAlpha { get { float e = 1f - QuickFraction; return Mathf.Clamp01(1f - Mathf.Pow(e, Mathf.Max(1f, QuickFadeCurve))); } }

        // The right-side display.
        void UpdateQuickPanel()
        {
            ParkReplacedOffer();
            if (parked != null) { RunAside(UpdateQuickPanelCore); return; }   // v0.99.47: draw + clock of the offer set aside
            UpdateQuickPanelCore();
        }

        void UpdateQuickPanelCore()
        {
            QuickTick();
            if (mainPanel == null) return;
            bool show = QuickShown && quickClockVersion == responseVersion;
            if (!show)
            {
                if (quickArea != null && quickArea.Enabled) quickArea.Enabled = false;
                return;
            }
            int tone = ToneIndex();
            if (quickArea == null)
            {
                quickArea = new Panel();
                quickArea.Position = new Vector2(316 - QuickW, 80f);
                quickArea.Size = new Vector2(QuickW, 40);
                Add(quickArea);
                AnchorRight(quickArea);
                quickBuiltVersion = -1;
            }
            if (quickBuiltVersion != responseVersion || quickBuiltTone != tone || quickBuiltRowH != RowH || fontsChanged) BuildQuickRows(tone);
            else if (QuickLineSig() != quickBuiltLines) LayoutQuick();   // v0.97.5: a label re-wrapped after the build
            quickArea.Enabled = true;
            // v0.95.4 (user 12-22 17:25): everything in the offer (rows, sentence-so-far header, tone word) fades evenly
            // from full to nothing over the window; at nothing the rows are switched off (QuickLapse below).
            float a = QuickAlpha;
            if (quickHeadLabel != null) { Color hc = quickHeadButton != null && respBack != null && Over(quickHeadButton) ? ColSelected : ColHeader; hc.a = a; quickHeadLabel.TextColor = hc; quickHeadLabel.ShadowColor = new Color(0, 0, 0, 0.8f * a); }
            for (int i = 0; i < quickButtons.Count && i < quickRowLabels.Count; i++)
            {
                Button b = quickButtons[i];
                ResponseRow rr = i < responseRows.Count ? responseRows[i] : null;
                bool over = Over(b);
                Color baseC = rr != null && (rr.Grey || rr.Dim) ? ColAsked : (over ? ColSelected : ColNormal);
                // v0.97.9 (user go 21:53): the row under the mouse shows at full strength while the others keep fading. The
                // clock still runs, and at the deadline the hovered row goes with the rest (QuickLapse).
                float ra = over ? 1f : a;
                baseC.a = ra;
                quickRowLabels[i].TextColor = baseC;
                quickRowLabels[i].ShadowColor = new Color(0, 0, 0, 0.8f * ra);
            }
        }

        int quickBuiltLines = -1;
        // v0.97.5: the wrapped line counts of the shown header + rows (changes when a label re-wraps after its build)
        int QuickLineSig()
        {
            int s = quickHeadLabel != null ? quickHeadLabel.NumTextLines : 0;
            for (int i = 0; i < quickRowLabels.Count; i++) s = s * 7 + quickRowLabels[i].NumTextLines;
            return s;
        }

        void BuildQuickRows(int tone)
        {
            foreach (Button b in quickButtons) quickArea.Components.Remove(b);
            quickButtons.Clear();
            quickRowLabels.Clear();
            if (quickHeadLabel != null) quickArea.Components.Remove(quickHeadLabel);
            if (quickHeadButton != null) quickArea.Components.Remove(quickHeadButton);
            quickHeadButton = null;
            if (quickToneLabel != null) quickArea.Components.Remove(quickToneLabel);
            quickHeadLabel = quickToneLabel = null;
            quickBuiltVersion = responseVersion;
            quickBuiltTone = tone;
            quickBuiltRowH = RowH;
            float y = 0f;
            // v0.95.5 (user 12-22 17:30: "I didn't approve that tone display"): no tone word above the offer.
            if (respHeader != null)
            {
                string h = respHeader[Mathf.Clamp(tone, 0, respHeader.Length - 1)];
                if (KhajiitPlayer()) h = KhajiitText(h, false);
                quickHeadLabel = QuickLabel(h, ColHeader, 1f);
                // v0.96.2 (user 12-22 18:48: "I can't use the header ... to go back"): the header is the Back button, as in
                // the left menu (BackClicked's response-step branch: back to the leads).
                quickArea.Components.Remove(quickHeadLabel);
                quickHeadLabel.Position = new Vector2(1, 1);
                quickHeadButton = new Button();
                quickHeadButton.BackgroundColor = Color.clear;
                quickHeadButton.Components.Add(quickHeadLabel);
                float hw = Mathf.Min(QuickW, quickHeadLabel.TextWidth + 2f);
                quickHeadButton.Size = new Vector2(hw, RowHeightFor(quickHeadLabel));   // v0.97.5: same row height rule as the left menu
                quickHeadButton.Position = new Vector2(QuickW - hw, y);
                quickHeadButton.OnMouseClick += (s, p) => QuickHeaderClicked();
                quickArea.Components.Add(quickHeadButton);
                y += quickHeadButton.Size.y;
            }
            bool said = false;
            if (respHeader != null && KhajiitPlayer())
                try { said = KhajiitSpeech.OpenSentenceHasFirstPerson(respHeader[Mathf.Clamp(tone, 0, respHeader.Length - 1)]); } catch { }
            for (int i = 0; i < responseRows.Count; i++)
            {
                ResponseRow rr = responseRows[i];
                string text = rr.Labels != null && rr.Labels.Length > 0 ? rr.Labels[Mathf.Clamp(tone, 0, rr.Labels.Length - 1)] : "";
                if (rr.Opens) text = Lead(text);
                if (KhajiitPlayer()) text = KhajiitText(text, respHeader != null, said);
                Button b = new Button();
                b.BackgroundColor = Color.clear;
                TextLabel l = QuickLabel(text, ColNormal, 1f);
                quickArea.Components.Remove(l);
                l.Position = new Vector2(1, 1);
                b.Components.Add(l);
                float w = Mathf.Min(QuickW, l.TextWidth + 2f);
                // v0.97.5 (user 12-22 21:29, tester screenshot on a square screen: wrapped replies overlapped): the left menu's
                // row height (RowHeightFor: every wrapped line x 1.25 + 2), and a rebuild whenever a label re-wraps later
                // (font scale / SDF fonts change after the build; UpdateQuickPanel compares the line counts).
                b.Size = new Vector2(w, RowHeightFor(l));
                b.Position = new Vector2(QuickW - w, y);
                ResponseRow captured = rr;
                b.OnMouseClick += (s, p) => QuickClicked(captured);
                quickArea.Components.Add(b);
                quickButtons.Add(b);
                quickRowLabels.Add(l);
                y += b.Size.y;
            }
            LayoutQuick();
        }

        // v0.97.5: sizes and stacks the header + rows from their labels' current wrapping (left menu rule, no overlap).
        void LayoutQuick()
        {
            float y = 0f;
            if (quickHeadButton != null && quickHeadLabel != null)
            {
                float hw = Mathf.Min(QuickW, quickHeadLabel.TextWidth + 2f);
                quickHeadButton.Size = new Vector2(hw, RowHeightFor(quickHeadLabel));
                quickHeadButton.Position = new Vector2(QuickW - hw, y);
                y += quickHeadButton.Size.y;
            }
            for (int i = 0; i < quickButtons.Count && i < quickRowLabels.Count; i++)
            {
                Button b = quickButtons[i];
                TextLabel l = quickRowLabels[i];
                float w = Mathf.Min(QuickW, l.TextWidth + 2f);
                b.Size = new Vector2(w, RowHeightFor(l));
                b.Position = new Vector2(QuickW - w, y);
                y += b.Size.y;
            }
            quickBuiltLines = QuickLineSig();
            quickArea.Size = new Vector2(QuickW, Mathf.Max(10f, y));
            // v0.95.4 (user 12-22 17:25): centred on the middle of the right side (the 200-high UI), right-aligned
            Vector2 pos = new Vector2(316 - QuickW, Mathf.Round(100f - y * 0.5f));
            for (int i = 0; i < anchoredRight.Count; i++)
                if (anchoredRight[i].Key == quickArea) anchoredRight[i] = new KeyValuePair<BaseScreenComponent, Vector2>(quickArea, pos);
        }

        TextLabel QuickLabel(string text, Color c, float scale)
        {
            // v0.95.5 (user 12-22 17:29, "they aren't fading out" / still placed wrong): a wrapped label is always MaxWidth
            // wide, so the text sat left in the panel; Right alignment puts every line against the screen edge. FadeLabel
            // draws the classic pixel font with real alpha (DFU's Daggerfall/PixelFont shader drops the colour's alpha).
            TextLabel l = new FadeLabel();
            l.WrapText = true;
            l.WrapWords = true;
            l.HorizontalTextAlignment = TextLabel.HorizontalTextAlignmentSetting.Right;
            l.MaxWidth = (int)QuickW - 2;
            sizedLabels.Add(l);
            ApplyFont(l);
            if (scale != 1f) l.TextScale = l.TextScale * scale;
            l.Text = Txt.Clean(text ?? "");
            l.TextColor = c;
            l.ShadowPosition = new Vector2(1, 1);
            l.ShadowColor = new Color(0, 0, 0, 0.8f);
            quickArea.Components.Add(l);
            return l;
        }

        Button quickHeadButton;
        // v0.96.2: the timed step's header steps back to the leads, like the left menu's header / Back row.
        void QuickHeaderClicked()
        {
            if (parked != null && !inAside) { RunAside(QuickHeaderClicked); return; }   // v0.99.47: the offer is set aside while a left step is open
            if (!QuickShown || respHeader == null || respBack == null) return;
            UiClick();
            ConversationModeMain.ChoiceMade();
            Action b = respBack;
            respHeader = null;
            ResponseToneLock = false;
            responseVersion = ++versionCounter;
            b();
            lastTopicList = null;
        }

        void QuickClicked(ResponseRow rr)
        {
            if (parked != null && !inAside) { RunAside(() => QuickClicked(rr)); return; }   // v0.99.47
            if (rr == null || rr.Grey || rr.Act == null || !QuickShown || !responseRows.Contains(rr)) return;
            UiClick();
            ConversationModeMain.ChoiceMade();
            ConversationModeMain.QuickPicked(QuickFraction);
            rr.Act();
            lastTopicList = null;
        }

        // A lapsed offer: the same as moving on (the old "say something else" path).
        public void QuickMovedOn() { OtherChoice(); }

        // ---------------- Quest offers ----------------
        // Accept / Decline take the place of the topics; the quest's travel notes stand on the right.
        bool offerActive;
        Panel offerArea;
        TextLabel offerMeta;          // v0.23.12: the Meta line (see UpdateFeedback)
        const float MetaY = 62f;
        readonly List<Button> offerButtons = new List<Button>();

        void BuildOfferWidgets()
        {
            offerArea = new Panel();
            offerArea.Position = TopicsRect.position;
            offerArea.Size = new Vector2(TopicsRect.width, 40);
            offerArea.Enabled = false;
            Add(offerArea);
            AnchorLeft(offerArea);

            offerMeta = new TextLabel();
            offerMeta.MaxWidth = 110;
            sizedLabels.Add(offerMeta);
            offerMeta.WrapText = true;
            offerMeta.WrapWords = true;
            offerMeta.TextColor = ColHeader;
            offerMeta.ShadowPosition = new Vector2(1, 1);
            offerMeta.ShadowColor = new Color(0, 0, 0, 0.9f);
            offerMeta.Position = new Vector2(316 - 110, MetaY);
            offerMeta.Enabled = false;
            Add(offerMeta);
            AnchorRight(offerMeta);
        }

        // v0.68.11: plain number of gold the player holds, top centre, live (the amount page may stay up after a donation).
        void UpdateGoldTop()
        {
            if (goldTop == null) return;
            if (!GoldHud || history || responseRows == null) { goldTop.Enabled = false; goldTopShown = int.MinValue; return; }
            int gold = 0;
            try { gold = GameManager.Instance.PlayerEntity.GetGoldAmount(); } catch { }
            if (gold != goldTopShown || !goldTop.Enabled)
            {
                goldTopShown = gold;
                goldTop.Text = Txt.Clean(gold + " gold");
                goldTop.Position = new Vector2(158f - goldTop.TextWidth * 0.5f, 4f);
                goldTop.Enabled = true;
            }
        }

        void UpdateDisposition()
        {
            UpdateGoldTop();
            if (dispositionLabel == null)
                return;
            if (!ShowDisposition || history)
            {
                dispositionLabel.Enabled = false;
                dispositionValue.Enabled = false;
                return;
            }
            if (!talking)
            {
                dispositionLabel.Enabled = true;
                dispositionValue.Enabled = true;
            }
            int mood;
            int value = ConversationModeMain.Disposition(out mood);
            if (value != dispositionShown && dispositionShown != int.MinValue && DispFeedbackOn)
            {
                dispAnimT = 0f;
                dispAnimSign = value < dispositionShown ? -1 : 1;
            }
            TickDispositionFeedback();
            if (value == dispositionShown && dispositionLabel.TextWidth > 0)
                return;
            dispositionShown = value;
            dispositionValue.Text = NpcDisposition.Format(value);   // v0.25.0: Word (+number) per Window > DispositionDisplay
            for (int i = 0; i < anchoredRight.Count; i++)
            {
                if (anchoredRight[i].Key == dispositionLabel)
                    anchoredRight[i] = new KeyValuePair<BaseScreenComponent, Vector2>(dispositionLabel, new Vector2(316 - dispositionLabel.TextWidth, DispositionY));
                else if (anchoredRight[i].Key == dispositionValue)
                    anchoredRight[i] = new KeyValuePair<BaseScreenComponent, Vector2>(dispositionValue, new Vector2(316 - dispositionValue.TextWidth, DispositionY + RowH));
            }
        }

        void TickDispositionFeedback()
        {
            Vector2 offset = Vector2.zero;
            Color col = ColNormal;
            if (dispAnimT >= 0f)
            {
                SocialContext c = Social.Current;
                float dur = Mathf.Max(0.1f, Web.Sum("DispFeedbackTime", c, 0f, 0.9f));
                float amp = Web.Sum("DispFeedbackShake", c, 0f, 1.5f);
                dispAnimT += Time.unscaledDeltaTime;
                float f = Mathf.Clamp01(dispAnimT / dur);
                float decay = 1f - f;
                float wave = Mathf.Sin(dispAnimT * 40f) * amp * decay;
                offset = dispAnimSign < 0 ? new Vector2(wave, 0f) : new Vector2(0f, wave);
                Color glow = dispAnimSign < 0 ? new Color(1f, 0.25f, 0.2f) : new Color(0.35f, 1f, 0.35f);
                col = Color.Lerp(ColNormal, glow, Mathf.Clamp01(decay * 1.5f));
                dispositionValue.ShadowColor = new Color(glow.r, glow.g, glow.b, 0.6f * decay);
                if (f >= 1f) { dispAnimT = -1f; dispositionValue.ShadowColor = new Color(0f, 0f, 0f, 0.9f); }
            }
            dispositionValue.TextColor = col;
            for (int i = 0; i < anchoredRight.Count; i++)
                if (anchoredRight[i].Key == dispositionValue)
                    anchoredRight[i] = new KeyValuePair<BaseScreenComponent, Vector2>(dispositionValue, new Vector2(316 - dispositionValue.TextWidth + offset.x, DispositionY + RowH + offset.y));
        }

        // ---------------- Contextual responses (v0.41.0) ----------------
        // User (2026-12-17): the response rows are options ADDED on top of the normal menu, in whatever category is
        // open, in the regular row colour and width. Asking anything else closes them (OnOtherChoice).
        public class ResponseRow { public string[] Labels; public Action Act; public bool Opens, Grey, Dim; public string Side, HoverMeta; }   // v0.85.11: HoverMeta = a meta feed line while the row is hovered (training: current skill)   // v0.85.1: Dim = drawn grey but still pressable (peek again)   // v0.85.0: Side = small value on the right (training: the skill now)   // v0.43.0: Grey = tried and failed (shown, does nothing)   // Opens: leads to a step ("..." rule)
        List<ResponseRow> responseRows;
        int responseVersion, responseShown = -1;
        bool lastRespOnly;
        public Action OnOtherChoice;
        public bool HasResponseRows { get { return responseRows != null; } }
        public int ResponseVersion { get { return responseVersion; } }   // v0.96.0 (banter offers)
        public bool HasRow(ResponseRow r) { return r != null && responseRows != null && responseRows.Contains(r); }   // v0.85.8
        public bool ServiceRows;   // v0.46.3: the rows are the services path (not a contextual event's), keep them

        // Left category menu: the leads (Apologize, Bribe...) sit in the main menu under Social / Ask; a lead with choices
        // (excuses, sums) opens a step of its own with the sentence as the "< ..." header that steps back (user).
        string[] respHeader;     // by tone; non-null = inside a response step
        Action respBack;

        public void SetResponseRows(List<ResponseRow> list, bool lockTone, string[] header = null, Action back = null)
        {
            if (offerActive) EndOffer();
            // v0.99.47: a left-menu step (services, a mod's menu...) about to be replaced; if the new rows turn out to be a
            // timed offer, UpdateQuickPanel moves the offer to the right panel and gives the step back (ParkReplacedOffer).
            menuReplaced = !inAside && header == null && list != null && IsMenuStep ? SaveSlot() : null;
            QuickRows = false;   // v0.95.0: a timed offer sets it again right after (ConversationModeMain.QuickOffer)
            GoldHud = false;   // v0.85.0: each step that is a transaction sets it again after this (user rule: gold shown on every transaction)
            responseRows = list;
            ResponseToneLock = lockTone;
            respHeader = header;
            respBack = back;
            responseVersion = ++versionCounter;
            firstRow = 0;
            lastTopicList = null;
            // v0.99.47 (user 12-24 00:42): a timed offer is its own menu on the right and leaves the left menu where it is;
            // only rows that end up drawn on the left go back to the main menu (decided next layout tick, see UpdateQuickPanel).
            if (CategoriesLeft && header == null && list != null) { if (QuickPanel && !QuickOnLeft && !inAside) mainMenuPending = true; else if (!inAside) GoMainMenu(); }
        }

        // The left menu's first level (Social / Ask), where the response leads are added.
        void GoMainMenu()
        {
            orgOpen = false; orgGroup = null;
            leftTopics = false;
            askMenu = false;
            askPath = false;
            askedSinceNav = false;
            pathCat = null;
            pathGroup = null;
        }

        // Rows the topic area shows instead of the window's topics: the response leads in the main menu, or a step.
        // v0.43.2 (user: "one list that is generated by inheriting dialogue choices from other places"): in the left menu
        // the main menu (Social, Ask + any contextual responses) and the Ask step (yourself, places, people, things,
        // news, organisations, work, tasks) are built as ordinary rows of the one topic list, so every choice has the
        // same font, wrapping, spacing, hover and rail. The category buttons only supply their wording and action.
        bool MenuRows { get { return CategoriesLeft && !history && !offerActive && !leftTopics && !InRespStep; } }
        string menuShown;
        string MenuSignature()
        {
            if (!MenuRows) return null;
            int t = ToneIndex();
            return (askMenu ? "A" : "M") + CategoryMask() + "|" + t + "|" + (AskAvailable() ? 1 : 0) + (QuestEntry() != null ? 1 : 0)
                + (TellCount(TalkManager.QuestionType.News) > 0 ? 1 : 0) + (TellCount(TalkManager.QuestionType.WhereAmI) > 0 ? 1 : 0)
                + (TellCount(TalkManager.QuestionType.OrganizationInfo) > 0 ? 1 : 0)
                + "|" + (ConversationModeMain.ServiceLeadShown() ? ConversationModeMain.ServicesVersion : -1)   // v0.44.0
                + "|" + HolidayRowsSig()   // v0.88.0 holidays: festive greeting (Say) + occasion question
                + "|" + ConversationModeMain.AssRowsSig()   // v0.99.38 A.S.S.: the scenes this NPC can be asked for (Together)
                + "|" + ConversationModeMain.ModMenuSig();   // v0.99.41: other mods' menus for this NPC (Mods)
        }

        // v0.88.0 holidays: which holiday rows show (the menu is rebuilt when this changes)
        static string HolidayRowsSig()
        {
            try
            {
                SocialContext c = Social.Current;
                if (c == null || !Holidays.Enabled) return "--";
                return (Holidays.GreetRow(c) ? "G" : "-") + (Holidays.OccasionRow(c) ? (WasAsked(Holidays.OccasionKey(c)) ? "a" : "O") : "-");
            }
            catch { return "--"; }
        }

        static readonly string[] MenuOrderBuiltIn = { "Ask", "Services", "Give", "Say", "Touch", "Make", "Business", "Together", "AboutEarlier", "AdvancedDialogue", "Mods", "More" };
        static List<string> menuOrder;
        static List<string> MenuOrder()
        {
            if (menuOrder == null)
            {
                List<string> l = null;
                try { l = Web.ListOnly("MenuCategories", null); } catch { }
                menuOrder = l != null && l.Count > 0 ? l : new List<string>(MenuOrderBuiltIn);
                if (!menuOrder.Contains("Ask")) menuOrder.Insert(0, "Ask");
                if (!menuOrder.Contains("Mods"))   // v0.99.41: a loose Web.txt from before the Mods category
                {
                    int ad = menuOrder.IndexOf("AdvancedDialogue");
                    menuOrder.Insert(ad >= 0 ? ad + 1 : menuOrder.Count, "Mods");
                }
            }
            return menuOrder;
        }

        void AddMenuRows()
        {
            int t = ToneIndex();
            int mask = CategoryMask();
            var menu = new List<Row>();
            Action<Button, string, bool> add = (b, text, opens) =>
            {
                Action act;
                if (b == null || !buttonActs.TryGetValue(b, out act)) return;
                string shown = opens ? Lead(text) : text;
                // v0.67.17 (user: "the question isn't greyed out after being asked"): a single-question row (this place?)
                // carries its topic key so an asked one is drawn grey like any asked topic
                string key = b == catWhere ? FirstTopicKey(TalkManager.QuestionType.WhereAmI) : null;
                menu.Add(new Row { full = shown, shown = shown, kind = 7, act = act, key = key });
            };
            if (!askMenu)
            {
                // v0.55.0 (user, menu categories): one row (or group of rows) per category, ALWAYS in the Web.txt
                // [List:MenuCategories] order; a category with nothing to choose is skipped, the rest never move.
                // The contextual Second chances rows (already in `rows`) are the AboutEarlier group.
                var earlier = new List<Row>(rows);
                rows.Clear();
                foreach (string cat in MenuOrder())
                {
                    switch (cat)
                    {
                        case "Ask":
                            add(catAsk, AskLead(t), true);
                            break;
                        case "Services":
                            // v0.44.0 (user): the NPC's services are a sentence path of the one list, not lower-left buttons.
                            if (ConversationModeMain.ServiceLeadShown())
                            {
                                string sl = Lead(ConversationModeMain.ServiceLeadText(t));
                                menu.Add(new Row { full = sl, shown = sl, kind = 7, act = () => OpenFromMenu(() => { if (ConversationModeMain.Instance != null) ConversationModeMain.Instance.OpenServices(); }) });
                            }
                            break;
                        case "AboutEarlier":
                            menu.AddRange(earlier);
                            earlier.Clear();
                            break;
                        case "AdvancedDialogue":
                            // Advanced Dialogue's (and other mods') talk topics: the old "Social" step, own category.
                            if ((mask & 4) != 0) add(catSocial, "Advanced Dialogue", true);   // v0.68.8 (user): supported, not integrated: one plain entry that opens AD's own topics
                            break;
                        case "Mods":
                            // v0.99.41 (user): another mod's menu for this NPC = one plain entry named after that mod (ModMenus.cs)
                            if (ConversationModeMain.Instance != null)
                                for (int mi = 0; mi < ConversationModeMain.Instance.ModTabCount; mi++)
                                {
                                    string mt = ConversationModeMain.Instance.ModTabTitle(mi);
                                    if (string.IsNullOrEmpty(mt)) continue;
                                    int modIndex = mi;
                                    mt = Txt.NoCaps(mt);
                                    menu.Add(new Row { full = mt, shown = mt, kind = 7, act = () => OpenFromMenu(() => { if (ConversationModeMain.Instance != null) ConversationModeMain.Instance.OpenModTabAt(modIndex); }) });
                                }
                            break;
                        case "Say":
                            // v0.88.0 holidays: the player's festive greeting on an occasion day (sentence path, Holidays.cs)
                            if (Holidays.GreetRow(Social.Current))
                            {
                                string hl = Lead(ConversationModeMain.HolidayLeadText(t));
                                menu.Add(new Row { full = hl, shown = hl, kind = 7, act = () => OpenFromMenu(() => { if (ConversationModeMain.Instance != null) ConversationModeMain.Instance.OpenHolidayGreet(); }) });
                            }
                            break;
                        case "Together":
                            // v0.99.38 A.S.S.: "Shall we..." > one row per scene linked to this NPC's record (Ass.cs)
                            if (ConversationModeMain.AssRowsSig().Length > 0)
                            {
                                string al = Lead(ConversationModeMain.AssLeadText(t));
                                menu.Add(new Row { full = al, shown = al, kind = 7, act = () => OpenFromMenu(() => { if (ConversationModeMain.Instance != null) ConversationModeMain.Instance.OpenAss(); }) });
                            }
                            break;
                        // Give, Touch, Make, Business, More: reserved, nothing to choose yet.
                    }
                }
                menu.AddRange(earlier);   // never lose a contextual row, even with a Web.txt that leaves AboutEarlier out
            }
            else
            {
                if (AskAvailable()) add(catAbout, CatPhrase("Ask", t), true);
                if (TellCount(TalkManager.QuestionType.WhereAmI) > 0) add(catWhere, CatPhrase("Where", t), false);
                if (TellCount(TalkManager.QuestionType.News) > 0) add(catNews, CatPhrase("News", t), false);
                if (Holidays.OccasionRow(Social.Current))
                {
                    // v0.88.0 holidays: "Can I ask you about..." > "the occasion today?" (only on an occasion day)
                    string oq = CatPhrase("Occasion", t), okey = Holidays.OccasionKey(Social.Current);
                    menu.Add(new Row { full = oq, shown = oq, kind = 7, key = okey, act = () => AskOccasion() });
                }
                if ((mask & 8) != 0) add(catPlaces, CatPhrase("Places", t), true);
                if ((mask & 16) != 0) add(catPeople, CatPhrase("People", t), true);
                if ((mask & 32) != 0) add(catThings, CatPhrase("Things", t), true);
                if (TellCount(TalkManager.QuestionType.OrganizationInfo) > 0) add(catOrgs, CatPhrase("Orgs", t), true);
                add(catWork, CatPhrase("Work", t), false);
                if (QuestEntry() != null) add(catQuest, CatPhrase("Quest", t), false);
            }
            rows.InsertRange(0, menu);
        }

        bool RespOnly { get { return CategoriesLeft && responseRows != null && !QuickShown && (respHeader != null || (!leftTopics && !askMenu)); } }
        bool InRespStep { get { return CategoriesLeft && responseRows != null && respHeader != null && !QuickShown; } }   // v0.95.0: timed rows sit in the right panel, the left menu stays normal

        public void ClearResponseRows()
        {
            GoldHud = false;
            QuickRows = false;
            if (responseRows == null) return;
            ServiceRows = false;
            responseRows = null;
            respHeader = null;
            respBack = null;
            ResponseToneLock = false;
            OnOtherChoice = null;
            responseVersion = ++versionCounter;
            lastTopicList = null;
        }

        // v0.41.0 (user): the response rows are extra options; saying anything else lets the moment pass.
        void OtherChoice()
        {
            if (responseRows == null) return;
            Action a = OnOtherChoice;
            ClearResponseRows();
            if (a != null) a();
        }

        void AddResponseRows()
        {
            responseShown = responseVersion;
            lastRespOnly = RespOnly;
            if (responseRows == null || responseRows.Count == 0) return;
            if (QuickShown) return;   // v0.95.0: drawn in the right panel (UpdateQuickPanel)
            if (CategoriesLeft && !lastRespOnly) return;   // left menu: only in the main menu / a response step, never inside a path
            int t = ToneIndex();
            for (int i = responseRows.Count - 1; i >= 0; i--)
            {
                ResponseRow rr = responseRows[i];
                string text = rr.Labels != null && rr.Labels.Length > 0 ? rr.Labels[Mathf.Clamp(t, 0, rr.Labels.Length - 1)] : "";
                if (rr.Opens) text = Lead(text);
                rows.Insert(0, new Row { full = text, shown = text, kind = 6, act = rr.Grey ? null : rr.Act, grey = rr.Grey || rr.Dim, side = rr.Side, hoverMeta = rr.HoverMeta });
            }
        }

        // v0.37.0: any number of answers in the quest-offer slot (social acts: approaches, bribe sums, never mind).
        public void BeginChoices(string meta, IList<string> texts, IList<Action> actions)
        {
            if (mainPanel == null || texts == null || actions == null)
                return;
            foreach (Button b in offerButtons)
            {
                offerArea.Components.Remove(b);
                labels.Remove(b);
            }
            offerButtons.Clear();
            offerToneLabels = null;
            float y = 0f;
            for (int i = 0; i < texts.Count && i < actions.Count; i++)
            {
                Button b = OfferRow(texts[i], y, actions[i]);
                offerButtons.Add(b);
                y += b.Size.y + 2f;
            }
            offerArea.Size = new Vector2(TopicsRect.width, Mathf.Max(40f, y));
            questMeta = Txt.Clean(meta ?? "");
            offerActive = true;
            history = false;
        }

        public void BeginOffer(string meta, Action accept, Action decline, string acceptLabel = null, string declineLabel = null)
        {
            if (mainPanel == null)
                return;
            foreach (Button b in offerButtons)
            {
                offerArea.Components.Remove(b);
                labels.Remove(b);
            }
            offerButtons.Clear();
            offerToneLabels = null;
            offerButtons.Add(OfferRow(acceptLabel ?? "Accept", 0, accept));
            offerButtons.Add(OfferRow(declineLabel ?? "Decline", RowH + 4, decline));
            questMeta = Txt.Clean(meta ?? "");
            offerActive = true;
            history = false;
        }

        // v0.28.1 (user): answers worded by the tone picker follow it live (index 0 Polite, 1 Normal, 2 Blunt).
        Func<int, string[]> offerToneLabels;
        int offerToneShown = -1;
        public int ToneIndex()
        {
            string tone = window != null ? Reflect.Value(window, "selectedTalkTone") : null;
            return tone == "Polite" ? 0 : tone == "Blunt" ? 2 : 1;
        }
        public void SetOfferToneLabels(Func<int, string[]> labelsByTone)
        {
            offerToneLabels = labelsByTone;
            offerToneShown = -1;
            UpdateOfferTone();
        }
        public string OfferLabel(int i)
        {
            if (!offerActive) return null;
            if (i < 0 || i >= offerButtons.Count) return null;
            TextLabel l;
            return labels.TryGetValue(offerButtons[i], out l) ? l.Text : null;
        }
        void UpdateOfferTone()
        {
            if (!offerActive || offerToneLabels == null) return;
            int ti = ToneIndex();
            if (ti == offerToneShown) return;
            offerToneShown = ti;
            string[] texts = offerToneLabels(ti);
            for (int i = 0; texts != null && i < texts.Length && i < offerButtons.Count; i++)
            {
                TextLabel l;
                if (!labels.TryGetValue(offerButtons[i], out l)) continue;
                l.Text = Txt.Clean(texts[i]);
                offerButtons[i].Size = new Vector2(TopicsRect.width, l.TextHeight + 2);
            }
        }

        public void EndOffer()
        {
            OfferToneLock = false;
            offerToneLabels = null;
            offerActive = false;
            questMeta = "";
        }

        Button OfferRow(string text, float y, Action onClick)
        {
            Button b = new Button();
            b.Position = new Vector2(0, y);
            b.BackgroundColor = Color.clear;
            TextLabel l = new TextLabel();
            l.Text = Txt.Clean(text);
            l.Position = new Vector2(1, 1);
            l.ShadowPosition = new Vector2(1, 1);
            l.ShadowColor = new Color(0, 0, 0, 0.8f);
            l.TextColor = ColSelected;
            b.Components.Add(l);
            b.Size = new Vector2(TopicsRect.width, l.TextHeight + 2);
            b.OnMouseClick += (s, p) => { UiClick(); if (onClick != null) onClick(); };
            labels[b] = l;
            offerArea.Components.Add(b);
            return b;
        }

        // Lines written by the mod into the window's own conversation list (so History and the logbook
        // see them as well).
        public void AddNpcLine(string text)
        {
            if (string.IsNullOrEmpty(text) || replies == null)
                return;
            ListBox.ListItem item;
            replies.AddItem(text, out item);
        }

        // v0.32.2 (user): a line said over the menu (idle comments, the last sentence of a quest offer): the subtitle
        // shows but the topics / answers stay on screen.
        bool keepMenuNext, keepMenuLine;
        float keepMenuUntil = -1f;
        public void AddNpcLineKeepMenu(string text)
        {
            if (string.IsNullOrEmpty(text) || replies == null) return;
            keepMenuNext = true;
            AddNpcLine(text);
        }

        void TickKeepMenuLine()
        {
            if (!keepMenuLine) return;
            if (history || talking) { keepMenuLine = false; return; }
            if (subtitle.Typing) { keepMenuUntil = -1f; return; }
            float now = Time.unscaledTime;
            if (keepMenuUntil < 0f) keepMenuUntil = now + Mathf.Min(ReadingSeconds(talkingChars), 8f);
            if (now >= keepMenuUntil) keepMenuLine = false;
        }

        public void AddPlayerLine(string text)
        {
            if (string.IsNullOrEmpty(text) || replies == null)
                return;
            text = KhajiitText(text, false);   // v0.52.0
            ListBox.ListItem item;
            replies.AddItem(text, out item);
            item.textColor = DaggerfallUI.DaggerfallQuestionTextColor;
            try { Face.OnPlayerLine(); } catch { }   // v0.87.3 face engine: tone micro-reaction
        }

        // ---------------- History ----------------
        // A script: "Name: line" / "You: line", newest at the bottom. Click a line to pick it for
        // Copy to Logbook. While open, the topics, tone and tabs step aside and the portrait slides right.
        void UpdateHistory()
        {
            bool open = history;
            historyArea.Enabled = open;
            topicArea.Enabled = !open && !offerActive;
            offerArea.Enabled = !open && offerActive;
            if (toneHeader != null) toneHeader.Enabled = !open;
            // v0.92.2 perf: set one by one (was two new arrays every frame)
            tonePolite.Enabled = !open; toneNormal.Enabled = !open; toneBlunt.Enabled = !open;
            bool tabsOn = !open && !offerActive;
            tabTalk.Enabled = tabsOn; tabAsk.Enabled = tabsOn; tabSocial.Enabled = tabsOn; tabPlaces.Enabled = tabsOn;
            tabPeople.Enabled = tabsOn; tabThings.Enabled = tabsOn; tabWork.Enabled = tabsOn;
            foreach (Button b in serviceButtons)
                b.Enabled = !open && !offerActive;
            if (offerActive)
            {
                foreach (Button b in offerButtons)
                {
                    TextLabel l = labels[b];
                    bool hover = Over(b);
                    b.BackgroundColor = hover ? Parchment : Color.clear;
                    l.TextColor = hover ? InkOnParchment : ColSelected;
                    l.ShadowPosition = hover ? Vector2.zero : new Vector2(1, 1);
                }
            }
            if (!open)
            {
                historyWasOpen = false;
                return;
            }

            if (replies.Count != historyCount)
                BuildHistory();
            if (!historyWasOpen)
            {
                historyWasOpen = true;
                historySelected = -1;
                ScrollHistoryToEnd();
            }

            float y = 0;
            for (int i = 0; i < historyLines.Count; i++)
            {
                TextLabel l = historyLines[i];
                float lh = RowHeightFor(l);
                bool show = i >= historyFirst && y + lh <= HistoryRect.height;
                l.Enabled = show;
                if (!show)
                    continue;
                l.Position = new Vector2(0, y);
                y += lh + 2;
                bool hover = Over(l);
                bool question = IsQuestion(i);
                l.BackgroundColor = hover || i == historySelected ? Parchment : Color.clear;
                l.TextColor = hover || i == historySelected ? InkOnParchment : question ? ColSelected : ColSubtitle;
                ListBox.ListItem item = replies.GetItem(i);
                bool copied = item != null && item.shadowColor == Color.blue;
                l.ShadowColor = copied ? new Color(0.3f, 0.45f, 1f, 1f) : new Color(0, 0, 0, 0.9f);
                l.ShadowPosition = hover || i == historySelected ? Vector2.zero : new Vector2(1, 1);
            }
            rowsUp.Enabled = historyFirst > 0;
            rowsDown.Enabled = historyLines.Count > 0 && !historyLines[historyLines.Count - 1].Enabled;
        }

        bool IsQuestion(int i)
        {
            ListBox.ListItem item = replies.GetItem(i);
            return item != null && item.textColor == DaggerfallUI.DaggerfallQuestionTextColor;
        }

        void BuildHistory()
        {
            bool atEnd = historyLines.Count == 0 || historyLines[historyLines.Count - 1].Enabled;
            foreach (TextLabel l in historyLines)
                historyArea.Components.Remove(l);
            historyLines.Clear();
            historyCount = replies.Count;

            TextLabel nameLabel = F<TextLabel>("labelNameNPC");
            string npc = nameLabel != null && !string.IsNullOrEmpty(nameLabel.Text) ? nameLabel.Text.Trim().Split(' ')[0] : "NPC";
            for (int i = 0; i < replies.Count; i++)
            {
                ListBox.ListItem item = replies.GetItem(i);
                string text = item != null && item.textLabel != null ? item.textLabel.Text : "";
                TextLabel l = new TextLabel();
                l.MaxWidth = (int)HistoryRect.width;
                sizedLabels.Add(l);
                l.WrapText = true;
                l.WrapWords = true;
                l.Text = Txt.Clean((IsQuestion(i) ? "You: " : npc + ": ") + text);
                int index = i;
                l.OnMouseClick += (s, p) => { UiClick(); historySelected = historySelected == index ? -1 : index; };
                historyArea.Components.Add(l);
                historyLines.Add(l);
            }
            if (atEnd)
                ScrollHistoryToEnd();
        }

        void ScrollHistoryToEnd()
        {
            float h = 0;
            historyFirst = historyLines.Count;
            for (int i = historyLines.Count - 1; i >= 0; i--)
            {
                h += RowHeightFor(historyLines[i]) + 2;
                if (h > HistoryRect.height + 3)
                    break;
                historyFirst = i;
            }
        }

        void ScrollHistory(int delta)
        {
            if (delta > 0 && historyLines.Count > 0 && historyLines[historyLines.Count - 1].Enabled)
                return;
            historyFirst = Mathf.Clamp(historyFirst + delta, 0, Mathf.Max(0, historyLines.Count - 1));
        }

        // ---------------- NPC talking: hide the UI ----------------
        const float TalkGrace = 0.15f;

        // v0.19.11: reading time from the line's length. Short/Medium/Long = base + characters / speed;
        // Until clicked = stays until a click or key.
        float ReadingSeconds(int chars)
        {
            switch (TalkingTime)
            {
                case 0: return Mathf.Clamp(1.0f + chars / 25f, 1.5f, 12f);
                case 2: return Mathf.Clamp(2.5f + chars / 12f, 3f, 30f);
                case 3: return 100000f;
                default: return Mathf.Clamp(1.5f + chars / 17f, 2f, 20f);
            }
        }

        int talkingChars;

        // v0.20.0: with typed speech the line stays at least a short hold after it has finished typing.
        float HoldAfterTyping()
        {
            switch (TalkingTime)
            {
                case 0: return 0.9f;
                case 2: return 2.5f;
                case 3: return 100000f;
                default: return 1.5f;
            }
        }

        float TalkSeconds()
        {
            float read = ReadingSeconds(talkingChars);
            float typing = subtitle != null ? subtitle.SecondsLeft : 0f;
            return typing > 0f ? Mathf.Max(read, typing + HoldAfterTyping()) : read;
        }

        void StartTalking()
        {
            talkingUntil = Time.unscaledTime + TalkSeconds();
            talkingStartFrame = Time.frameCount;
            if (talking)
                return;
            talking = true;
            talkSnapshot.Clear();
            foreach (BaseScreenComponent c in mainPanel.Components)
                if (c != null && !KeepWhileTalking(c))
                    talkSnapshot[c] = c.Enabled;
        }

        bool KeepWhileTalking(BaseScreenComponent c) { return KeepWhileTalkingWith(c, F<Panel>("panelNameNPC")); }

        // ---------------- v0.99.38 A.S.S. (Ass.cs): a scene inside the talk ----------------
        // AssHold keeps the "NPC is talking" state (every menu hidden) for as long as the scene runs; AssAttach puts the
        // scene's picture panel into the window right after the portrait (so the subtitle and the right panel's choices
        // draw over it) and from then on only that panel, the subtitle and the choices show.
        public bool AssHold { get; private set; }
        public bool AssQuiet;            // the scene line on screen has been read: hide the subtitle until the next line
        Panel assPanel;
        int assLineIndex = -1;

        public void AssHoldBegin()
        {
            AssHold = true;
            assLineIndex = lastSubtitleIndex;
            if (!talking) StartTalking();
        }

        public void AssHoldEnd()
        {
            if (!AssHold) return;
            AssDetach();
            AssHold = false;
            AssQuiet = false;
            // the menus come back through the normal end of "talking" (UpdateTalking, next frame)
            talkingUntil = Mathf.Min(talkingUntil, Time.unscaledTime);
        }

        public void AssAttach(Panel p)
        {
            if (p == null || mainPanel == null) return;
            AssDetach();
            // the collection has no insert: rebuilt with the scene's panel right after the portrait
            var all = new List<BaseScreenComponent>();
            ScreenComponentCollection cs = mainPanel.Components;
            for (int i = 0; i < cs.Count; i++) all.Add(cs[i]);
            int at = all.IndexOf(mirror) + 1;
            all.Insert(Mathf.Clamp(at, 0, all.Count), p);
            cs.Clear();
            foreach (BaseScreenComponent c in all) cs.Add(c);
            p.Position = Vector2.zero;
            p.Size = mainPanel.Size;
            p.Enabled = true;
            assPanel = p;
        }

        public void AssDetach()
        {
            if (assPanel == null) return;
            try { if (mainPanel != null) mainPanel.Components.Remove(assPanel); } catch { }
            assPanel = null;
            // what only the scene hid (the portrait, the name, the opinion readout...) shows again, as it does while the
            // NPC talks; the menus stay hidden until the talking ends
            Panel nameNpc = F<Panel>("panelNameNPC");
            foreach (BaseScreenComponent c in new List<BaseScreenComponent>(talkSnapshot.Keys))
                if (c != null && KeepWhileTalkingWith(c, nameNpc)) { c.Enabled = talkSnapshot[c]; talkSnapshot.Remove(c); }
        }

        /// <summary>The scene line on screen has been typed out and read (or clicked away).</summary>
        public bool AssLineDone { get { return !SpeechTyping && Time.unscaledTime >= talkingUntil; } }

        /// <summary>A click / key during a scene: finishes the typing, moves to the next sentence (TickSentences does that
        /// itself) or ends the reading pause. False = there was no line to click away (the scene may use the click).</summary>
        public bool AssClick()
        {
            if (SentenceClickedNow) return true;
            if (subtitle != null && subtitle.Typing)
            {
                subtitle.Complete();
                if (!SentencesPending) talkingUntil = Mathf.Max(Time.unscaledTime + HoldAfterTyping(), Time.unscaledTime + ReadingSeconds(talkingChars) * 0.4f);
                talkingStartFrame = Time.frameCount;
                return true;
            }
            if (SentencesPending) return true;
            if (subtitle != null && subtitle.Enabled && Time.unscaledTime < talkingUntil) { talkingUntil = Time.unscaledTime; return true; }
            return false;
        }

        public bool AssMouseOnRows { get { return quickArea != null && quickArea.Enabled && quickArea.MouseOverComponent; } }

        // v0.92.2 perf: the name panel is read by reflection once per loop, not once per component every frame
        bool KeepWhileTalkingWith(BaseScreenComponent c, Panel nameNpc)
        {
            // v0.99.38 A.S.S.: while a scene plays only its picture, the subtitle and the right panel's choices show
            if (AssHold && assPanel != null) return c == assPanel || c == subtitle || c == actionLabel || (quickArea != null && c == quickArea);
            // v0.22.7: the known-info lines stay with the name, and the skill/notice readout must show while the NPC answers.
            return c == mirror || c == fistPanel || c == subtitle || c == actionLabel || c == dispositionLabel || c == dispositionValue || c == nameNpc
                || c == offerMeta || (c is TextLabel && knownLabels.Contains((TextLabel)c))
                || (c is TextLabel && feedLabels.Contains((TextLabel)c));   // v0.49.3 (user): notices show the moment they land
        }

        // Skipping/finishing a line: any key or click; in View mode clicks are for looking, so only keys.
        static bool KeyboardKeyDown()
        {
            foreach (KeyCode k in new[] { KeyCode.Space, KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Escape, KeyCode.Tab, KeyCode.Backspace })
                if (Input.GetKeyDown(k)) return true;
            return false;
        }

        public static bool KeySkip()
        {
            // v0.58.3 (user): clicks skip as before; only in View mode (mouse = looking) they don't.
            bool mouse = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
            if (mouse && Hidden) return Input.anyKeyDown && KeyboardKeyDown();
            return Input.anyKeyDown;
        }

        void UpdateTalking()
        {
            // The subtitle belongs to the "NPC is talking" moment: once the dialogue UI is back it goes
            // (the line stays readable in History).
            TickKeepMenuLine();
            if (AssHold && !talking) StartTalking();   // v0.99.38 A.S.S.: a scene always holds the menus hidden
            if (TalkingHidesUI && !talking && !offerActive && !keepMenuLine)
                subtitle.Enabled = false;
            if (!talking)
                return;
            bool input = Time.frameCount > talkingStartFrame + 1 &&
                         KeySkip();   // v0.58.3: clicks too, except in View mode
            if (SentenceClickedNow) input = false;   // v0.93.0: that click moved to the next sentence
            // v0.19.7: a short grace after the line's time, so a line that follows straight after (greeting swap,
            // a social line) keeps the menu hidden instead of showing it for a few frames.
            bool expired = Time.unscaledTime >= talkingUntil + TalkGrace && !DynamicPortraitsBusy();
            // v0.99.38 A.S.S.: a scene holds the "NPC is talking" state (menus hidden) until it ends; its clicks and keys
            // go through AssClick (Ass.cs), never through here
            if (AssHold) { input = false; expired = false; talkingUntil = Mathf.Max(talkingUntil, Time.unscaledTime); }
            // v0.20.0: a click while the line is still being typed shows the rest of it first.
            if (input && !history && subtitle.Typing)
            {
                subtitle.Complete();
                talkingUntil = Mathf.Max(Time.unscaledTime + HoldAfterTyping(), Time.unscaledTime + ReadingSeconds(talkingChars) * 0.4f);
                talkingStartFrame = Time.frameCount;
                input = false;
                expired = false;
            }
            // v0.28.1 (user): paced speech (guild join) keeps the menu hidden between its lines; the speech queue
            // moves on by itself or on a click, so the UI no longer flashes in and out between sentences.
            // v0.93.0: more sentences of this line to come: the line goes on (TickSentences moves it)
            if (!history && SentencesPending)
            {
                input = false;
                expired = false;
                talkingUntil = Mathf.Max(talkingUntil, Time.unscaledTime);
            }
            ConversationModeMain cm = ConversationModeMain.Instance;
            if (!history && cm != null && cm.SpeechQueuePending)
            {
                input = false;
                expired = false;
                talkingUntil = Mathf.Max(talkingUntil, Time.unscaledTime);
            }
            if (!AssHold && (input || expired || history))
            {
                RootSwitchAtTalkEnd();   // v0.82.3: main menu rows ready before the menus come back
                StopTalking();
                // v0.19.7: the snapshot was taken when talking began (often before this frame's layout ran), so
                // its values can be stale for a frame: re-run the layout's own visibility now (the flicker).
                SyncRows();
                UpdateHistory();
                ApplyLeftMenu();
                if (!offerActive)
                    subtitle.Enabled = false;
                return;
            }
            ScreenComponentCollection tcs = mainPanel.Components;   // v0.92.2 perf: index loop, name panel read once (every talking frame)
            Panel tName = F<Panel>("panelNameNPC");
            for (int ti = 0; ti < tcs.Count; ti++)
            {
                BaseScreenComponent c = tcs[ti];
                if (c != null && !KeepWhileTalkingWith(c, tName))
                {
                    if (!talkSnapshot.ContainsKey(c))
                        talkSnapshot[c] = c.Enabled;
                    c.Enabled = false;
                }
            }
        }

        void StopTalking()
        {
            talking = false;
            foreach (var kv in talkSnapshot)
                if (kv.Key != null)
                    kv.Key.Enabled = kv.Value;
            talkSnapshot.Clear();
        }

        // DynamicPortraits: a reaction portrait (overrideTimer > 0) or a voice line (audioSource playing).
        static MonoBehaviour dpMain;
        static FieldInfo dpTimer, dpAudio;
        static bool dpSearched;
        static float dpRetryAt;
        static Type dpMainType;

        static bool DynamicPortraitsBusy()
        {
            try
            {
                // v0.21.3: searched again every few seconds while not found (DP may load late or be recreated),
                // instead of once per session.
                if (dpMain == null && (!dpSearched || Time.realtimeSinceStartup >= dpRetryAt))
                {
                    dpSearched = true;
                    dpRetryAt = Time.realtimeSinceStartup + 15f;
                    // v0.60.9 (audit): look the type up once and search only that type (was a scan of every
                    // MonoBehaviour in the town every 5 s when DP is absent)
                    if (dpMainType == null)
                        foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            dpMainType = asm.GetType("DynamicPortraits.DynamicPortraitsMain", false);
                            if (dpMainType != null) break;
                        }
                    MonoBehaviour found = dpMainType != null ? UnityEngine.Object.FindObjectOfType(dpMainType) as MonoBehaviour : null;
                    foreach (MonoBehaviour mb in found != null ? new[] { found } : new MonoBehaviour[0])
                    {
                        {
                            dpMain = mb;
                            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                            dpTimer = mb.GetType().GetField("overrideTimer", Any);
                            dpAudio = mb.GetType().GetField("audioSource", Any);
                            break;
                        }
                    }
                }
                if (dpMain == null)
                    return false;
                if (dpTimer != null && Convert.ToSingle(dpTimer.GetValue(dpMain)) > 0f)
                    return true;
                AudioSource a = dpAudio != null ? dpAudio.GetValue(dpMain) as AudioSource : null;
                return a != null && a.isPlaying;
            }
            catch
            {
                return false;
            }
        }

        // ---------------- Edge anchoring ----------------
        const float EdgePad = 0f;   // ToneX / right column already keep a few units from the edge

        void AnchorLeft(BaseScreenComponent c)
        {
            anchoredLeft.Add(new KeyValuePair<BaseScreenComponent, Vector2>(c, c.Position));
        }

        void AnchorRight(BaseScreenComponent c)
        {
            anchoredRight.Add(new KeyValuePair<BaseScreenComponent, Vector2>(c, c.Position));
        }

        void ApplyAnchors()
        {
            float scale = mainPanel.LocalScale.x;
            if (scale <= 0f)
                return;
            Rect r = mainPanel.Rectangle;
            // Text is anchored to the sides of the 3D view (in retro mode with aspect correction that is the
            // pillarboxed area, the bars beside it may hold HUD frames).
            Rect viewArea = ConversationModeMain.ViewRect();
            float left = Mathf.Max(0f, (r.xMin - viewArea.xMin) / scale - EdgePad);
            float right = Mathf.Max(0f, (viewArea.xMax - r.xMax) / scale - EdgePad);
            foreach (var kv in anchoredLeft)
                if (kv.Key != null) kv.Key.Position = new Vector2(kv.Value.x - left, kv.Value.y);

            // Portrait: from the top of the 3D view to its bottom, centred, shaped like a square in the world.
            // The 3D view is the whole screen, or the pillarboxed area of retro mode's aspect correction.
            // In retro mode the world is also stretched (camera aspect differs from the view's), so the
            // portrait is stretched the same way to keep lining up with the sprite.
            if (mirror != null)
            {
                float scaleY = mainPanel.LocalScale.y > 0f ? mainPanel.LocalScale.y : scale;
                Rect view = ConversationModeMain.ViewRect();
                float camAspect = ConversationModeMain.CameraAspect(view);
                float k = view.height > 0f && camAspect > 0f ? (view.width / view.height) / camAspect : 1f;
                float top = (r.yMin - view.yMin) / scaleY;
                float bottom = (view.yMax - r.yMax) / scaleY;
                float h = 200f + top + bottom;                       // view height, panel Y units
                float screenLeft = (r.xMin - view.xMin) / scale;
                float screenRight = (view.xMax - r.xMax) / scale;
                float w = 320f + screenLeft + screenRight;            // view width, panel X units
                float sqW = view.height * k / scale;                  // world-square width at full view height
                bool wide = view.width > view.height * k + 1f;
                bool solid = EdgeScan && solidEdges;
                int fit = EffectiveFit(solid);
                Vector2 size = new Vector2(sqW, h);
                float viewCentre = (320f + screenRight - screenLeft) * 0.5f;
                Vector2 pos = new Vector2(viewCentre - sqW * 0.5f, -top);
                if ((PortraitAnchor == 1 || PortraitAnchor == 2) && wide)   // explicit editor choice wins over the edge scan
                {
                    // Anchored to a side of the view (set per portrait in the editor) instead of a fit mode.
                    pos = PortraitAnchor == 1 ? new Vector2(-screenLeft, -top) : new Vector2(320f + screenRight - sqW, -top);
                }
                else if (PortraitAnchor == 5)
                {
                    // Dynamic: zoomed past fill, placed around the clicked point (clamped in PortraitFocus).
                    float z = Mathf.Max(1f, DynamicZoom);
                    size = new Vector2(w * z, (view.width / k) / scaleY * z);
                    pos = new Vector2(-screenLeft + DynamicLeft * w, -top + DynamicTop * h);
                }
                else if (fit == 1 && wide)
                {
                    size = new Vector2(w, h);
                    pos = new Vector2(-screenLeft, -top);
                }
                else if (fit == 2 && wide)
                {
                    // Uniform zoom to the view width; the overflow comes off a quarter at the top, three
                    // quarters at the bottom, so the face stays in view.
                    float fillH = (view.width / k) / scaleY;
                    size = new Vector2(w, fillH);
                    // Top / Bottom anchors put the whole overflow at the other end.
                    float cut = PortraitAnchor >= 3 ? AnchorCut : 0.25f;
                    pos = new Vector2(-screenLeft, -top - (fillH - h) * cut);
                }
                if (mirror.Size != size)
                {
                    mirror.Size = size;
                    foreach (LitPanel layer in mirrorLayers)
                        layer.Size = size;
                }
                // Solid-edge portraits don't move aside for History (their edges would show).
                float target = history && !solid && PortraitAnchor == 0 ? HistoryPortraitShift : 0f;
                portraitShift = Mathf.MoveTowards(portraitShift, target, Time.unscaledDeltaTime * 400f);
                if (SlideFraction > 0f)
                    pos.y += SlideFraction * (200f + bottom - pos.y);
                mirror.Position = new Vector2(pos.x + portraitShift, pos.y);
                ConversationModeMain.LookShiftPixels = portraitShift * scale;
            }
            foreach (var kv in anchoredRight)
                if (kv.Key != null) kv.Key.Position = new Vector2(kv.Value.x + right, kv.Value.y);
        }

        // ---------------- Topic list ----------------
        float churnStart; int churnCount; bool churnLogged;
        void SyncRows()
        {
            object list = Reflect.Field<object>(window, "listCurrentTopics");
            string tone = Reflect.Value(window, "selectedTalkTone");
            if (list != lastTopicList || topics.Count != lastTopicCount || tone != lastTone || aboutShown != AboutRowsWanted()
                || (socialMode && socialShown != SocialActs.Version) || responseShown != responseVersion || lastRespOnly != RespOnly || menuShown != MenuSignature())
            {
                // v0.50.1: a list rebuilt every frame (rows never settle) is logged once with its reasons.
                if (!churnLogged)
                {
                    float now = Time.unscaledTime;
                    if (now - churnStart > 2f) { churnStart = now; churnCount = 0; }
                    if (++churnCount > 60)
                    {
                        churnLogged = true;
                        Debug.Log("[ConversationMode] Rows rebuilt every frame: list " + (list != lastTopicList) + ", count " + (topics.Count != lastTopicCount)
                            + ", tone " + (tone != lastTone) + ", about " + (aboutShown != AboutRowsWanted()) + ", social " + (socialMode && socialShown != SocialActs.Version)
                            + ", responses " + (responseShown != responseVersion) + ", respOnly " + (lastRespOnly != RespOnly) + ", menu " + menuShown + " -> " + MenuSignature());
                    }
                }
                BuildRows(list as List<TalkManager.ListItem>);
            }
            LayoutRows();
        }

        // v0.36.0 Talk menu step 1 (spec topic-menu-design.md section 3.2): short labels, organisation topics behind
        // one row with a sub-picker, asked rows sink, new rows first with a marker. SmartTopics off (or any failure)
        // keeps the flat list in the window's order.
        public static bool ShortTopics = true;   // Window > ShortTopics
        public static bool SmartTopics = true;   // Window > SmartTopicList
        const string OrgHeader = "What do you know about...?";
        const string NewMark = "+ ";
        bool orgOpen;                              // the organisation sub-picker is showing
        string orgGroup;                           // v0.38.3: the kind of organisation picked inside it (null = the kinds)
        int orgGroupCount;
        static readonly string[] OrgGroups = { "Guilds", "Temples", "Knightly orders", "Others" };

        // v0.77.19 (user-approved org path fix): which kind an organisation is listed under comes from Web.txt [First:OrgKind]
        // (own numbers OrgType = FactionFile type, OrgGuildGroup = DFU GuildGroups, OrgId = faction id). Before, every Group/
        // MagicUser/Thieves/Generic faction was a guild, so the Dark Brotherhood and the Necromancers showed as guilds.
        static string OrgGroupOf(Row r)
        {
            try
            {
                DaggerfallConnect.Arena2.FactionFile.FactionData fd;
                if (r.item != null && GameManager.Instance.PlayerEntity.FactionData.GetFactionData(r.item.factionID, out fd))
                    return OrgKindOf(fd.type, Social.GGroup(fd), fd.id);
            }
            catch { }
            return OrgGroups[3];
        }

        internal static string OrgKindOf(int type, int guildGroup, int id)
        {
            var v = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase) { { "OrgType", type }, { "OrgGuildGroup", guildGroup }, { "OrgId", id } };
            string k = Web.First("OrgKind", null, null, -1, null, v);
            switch (k)
            {
                case "Guilds": return OrgGroups[0];
                case "Temples": return OrgGroups[1];
                case "Knights": return OrgGroups[2];
                default: return OrgGroups[3];
            }
        }
        static bool smartFailedLogged;
        internal static readonly Dictionary<string, HashSet<string>> seenTopics = new Dictionary<string, HashSet<string>>();
        readonly HashSet<string> newThisTalk = new HashSet<string>();
        readonly HashSet<string> baselined = new HashSet<string>();   // categories already listed once this talk (first meeting)
        bool npcSeenBefore;

        // v0.50.1 (user: rows sometimes clickable but not highlighted): every value SyncRows compares is stamped after
        // any build. The main-menu and response-only builds returned without stamping the about/social/response marks,
        // so a mark left over from a path (e.g. leaving Ask with About rows shown) rebuilt the list every frame: fresh
        // buttons never had their hover flag set, so nothing lit up although clicks still landed.
        void BuildRows(List<TalkManager.ListItem> list)
        {
            BuildRowsCore(list);
            responseShown = responseVersion;
            lastRespOnly = RespOnly;
            aboutShown = AboutRowsWanted();
            if (socialMode) socialShown = SocialActs.Version;
            menuShown = MenuSignature();
        }

        void BuildRowsCore(List<TalkManager.ListItem> list)
        {
            lastTopicList = list;
            lastTopicCount = topics.Count;
            lastTone = Reflect.Value(window, "selectedTalkTone");
            foreach (Row r in rows)
                topicArea.Components.Remove(r.button);
            rows.Clear();
            if (!keepScroll)
            {
                firstRow = 0;
                selectedRow = int.MinValue;
            }
            keepScroll = false;

            object toneObj = null;
            FieldInfo tf = Reflect.Find(window.GetType(), "selectedTalkTone");
            if (tf != null) toneObj = tf.GetValue(window);

            if (MenuRows)
            {
                menuShown = MenuSignature();
                AddResponseRows();   // the main menu's contextual responses (never in the Ask step), after the categories
                AddMenuRows();
                foreach (Row r in rows)
                    MakeRowButton(r);
                return;
            }
            menuShown = null;
            if (RespOnly)
            {
                AddResponseRows();
                foreach (Row r in rows)
                    MakeRowButton(r);
                return;
            }
            bool socialOnly = socialMode && Reflect.Value(window, "selectedTalkOption") == "TellMeAbout";
            bool askOnly = askMode && Reflect.Value(window, "selectedTalkOption") == "TellMeAbout";
            bool worded = CategoriesLeft && askPath && leftTopics && !askMode;
            int wordTone = ToneIndex();
            pathGroup = worded ? CurrentGroupPhrase(list, wordTone) : null;
            bool orgPath = worded && pathCat == "Orgs";
            if (orgPath) orgOpen = true;
            navBackIndex = -1;
            for (int i = 0; i < topics.Count && !askOnly; i++)
            {
                string raw = null, shown;
                TalkManager.ListItem item = list != null && i < list.Count ? list[i] : null;
                if (worded && item != null && item.type == TalkManager.ListItemType.NavigationBack)
                {
                    navBackIndex = i;   // v0.39.1 (user): no "Previous list" row; the sentence header steps back instead
                    continue;
                }
                // v0.39.5 (user): news, where am I and the organisations live in the Ask path, not in Social.
                bool realOrg = RealOrg(item);   // v0.81.1: AD topics without a real faction are not organisations
                bool pathTopic = item != null && item.type == TalkManager.ListItemType.Item && (item.questionType == TalkManager.QuestionType.News
                    || item.questionType == TalkManager.QuestionType.WhereAmI || realOrg);
                if (socialOnly && CategoriesLeft && pathTopic) continue;
                if (orgPath && !realOrg) continue;
                if (item != null && item.type == TalkManager.ListItemType.Item && toneObj != null)
                {
                    raw = QuestionFor(i, item, toneObj);
                }
                if (!string.IsNullOrEmpty(raw))
                    shown = raw;
                else
                {
                    ListBox.ListItem li = topics.GetItem(i);
                    shown = li != null && li.textLabel != null ? li.textLabel.Text : "";
                    raw = null;
                }
                string label = shown;
                if (ShortTopics && raw != null && item != null && !string.IsNullOrEmpty(item.caption))
                    label = item.caption.Trim();
                if (worded && item != null && item.type == TalkManager.ListItemType.ItemGroup)
                    label = GroupPhrase(item.caption, wordTone);   // v0.39.0: e.g. a pawn shop named...
                else if (CategoriesLeft && worded && raw != null && item != null && item.type == TalkManager.ListItemType.Item
                    && !string.IsNullOrEmpty(item.caption))
                {
                    label = item.caption.Trim().TrimEnd('?') + RowEnd[Mathf.Clamp(wordTone, 0, 2)];   // v0.48.6: the row finishes the header's sentence; v0.81.1: never "??"
                    // v0.77.19 (user-approved org path): "...namely the Thieves Guild?", not "namely The Thieves Guild?"
                    if (item.questionType == TalkManager.QuestionType.OrganizationInfo && label.StartsWith("The ")) label = "the " + label.Substring(4);
                }
                rows.Add(new Row
                {
                    raw = raw, full = shown, shown = label, key = TopicKey(item), src = i, item = item,
                    org = realOrg,
                });
            }
            if (socialOnly)
            {
                // v0.39.0 (user): Social = the Talk topics plus the social acts (first).
                socialShown = SocialActs.Version;
            }
            if (!orgOpen)
                AddAboutRows();
            else
                aboutShown = AboutRowsWanted();

            if (SmartTopics)
            {
                List<Row> backup = new List<Row>(rows);
                try { Arrange(); }
                catch (Exception e)
                {
                    rows.Clear();
                    rows.AddRange(backup);
                    orgOpen = false; orgGroup = null;
                    if (!smartFailedLogged) { smartFailedLogged = true; Debug.LogWarning("[ConversationMode] Topic list regrouping failed, showing the flat list: " + e.Message); }
                }
            }
            if (orgPath) pathGroup = orgGroup != null ? OrgGroupPhrase(orgGroup, wordTone) : null;
            AddResponseRows();
            foreach (Row r in rows)
                MakeRowButton(r);
        }

        public static bool TopicRelevance = true;   // Window > TopicRelevance

        // How much this topic matters to this NPC: an organisation it belongs to (or one of its kin: same temple
        // family, its guild's parent) +3, the same kind of organisation (temple, order, guild) +1, and one the player
        // belongs to +1. Everything else 0 (keeps the window's order).
        static int Relevance(Row r)
        {
            TalkManager.ListItem it = r.item;
            if (it == null || it.questionType != TalkManager.QuestionType.OrganizationInfo || it.factionID <= 0) return 0;
            int score = 0;
            try
            {
                TalkManager tm = TalkManager.Instance;
                var fd = GameManager.Instance.PlayerEntity.FactionData;
                if (tm != null && tm.StaticNPC != null)
                {
                    int npcFaction = tm.StaticNPC.Data.factionID;
                    if (npcFaction == it.factionID || fd.IsFaction2RelatedToFaction1(npcFaction, it.factionID)) score += 3;
                    DaggerfallConnect.Arena2.FactionFile.FactionData a, b;
                    if (fd.GetFactionData(npcFaction, out a) && fd.GetFactionData(it.factionID, out b) && (a.type == b.type || (Social.GGroup(a) == Social.GGroup(b) && Social.GGroup(a) > 0)))
                        score += 1;
                }
                var g = GameManager.Instance.GuildManager.GetGuild(it.factionID);
                if (g != null && g.IsMember()) score += 1;
            }
            catch { }
            return score;
        }

        void MakeRowButton(Row row)
        {
            row.button = new Button();
            row.button.BackgroundColor = Color.clear;
            row.label = new FadeLabel();   // v0.95.5: real alpha for the pixel font (left display of timed rows); same as TextLabel at full alpha
            row.label.WrapText = true;
            row.label.WrapWords = true;
            sizedLabels.Add(row.label);
            ApplyFont(row.label);
            FitRow(row.label, Kh(row, row.shown));
            row.label.Position = new Vector2(1, 1);
            row.label.ShadowPosition = new Vector2(1, 1);
            row.label.ShadowColor = new Color(0, 0, 0, 0.8f);
            row.button.Components.Add(row.label);
            row.button.Size = new Vector2(RowWidthFor(row.label), RowHeightFor(row.label));
            if (!string.IsNullOrEmpty(row.side))
            {
                // v0.85.0: a small plain value on the right of the row (training: the skill's current value), like the held gold
                row.sideLabel = new TextLabel();
                row.sideLabel.TextScale = row.label.TextScale * 0.8f;
                sizedLabels.Add(row.sideLabel);
                ApplyFont(row.sideLabel);
                row.sideLabel.Text = Txt.Clean(row.side);
                row.sideLabel.ShadowPosition = new Vector2(1, 1);
                row.sideLabel.ShadowColor = new Color(0, 0, 0, 0.8f);
                row.sideLabel.TextColor = ColAsked;
                row.button.Components.Add(row.sideLabel);
                PlaceSide(row);
            }
            Row captured = row;
            row.button.OnMouseClick += (s, p) => { UiClick(); RowClicked(captured); };
            topicArea.Components.Add(row.button);
        }

        void Arrange()
        {
            bool talk = Reflect.Value(window, "selectedTalkOption") == "TellMeAbout";
            string option = Reflect.Value(window, "selectedTalkOption") ?? "";

            // New topics: rows this NPC did not list before (this game session). On the first meeting each category's
            // first listing is the baseline, so only topics that appear later during the talk are marked.
            string npc = TalkManager.Instance != null ? Social.NpcKey(TalkManager.Instance) : null;
            HashSet<string> seen = null;
            if (npc != null && !seenTopics.TryGetValue(npc, out seen)) { seen = new HashSet<string>(); seenTopics[npc] = seen; }
            bool baseline = !npcSeenBefore && baselined.Add(option);
            foreach (Row r in rows)
            {
                if (r.key == null || seen == null || r.kind != 0) continue;   // v0.38.3: Ask rows are never "new" (user: all had a +)
                if (seen.Add(r.key) && !baseline) newThisTalk.Add(r.key);
                r.isNew = newThisTalk.Contains(r.key) && !WasAsked(r.key);
            }

            // v0.36.3 (menu step 3): relevance. Dead ends vanish: a topic this NPC turned out to know nothing about,
            // once asked. Then rows are scored for this NPC (its own organisations and kindred ones first) and the
            // score orders rows inside their group; nothing else is hidden.
            if (TopicRelevance)
            {
                int before = rows.Count;
                rows.RemoveAll(r => r.item != null && r.key != null && WasAsked(r.key)
                    && r.item.npcKnowledgeAboutItem == TalkManager.NPCKnowledgeAboutItem.DoesNotKnowAboutItem);
                if (rows.Count != before) Debug.Log("[ConversationMode] Topic list: " + (before - rows.Count) + " dead end(s) hidden.");
                foreach (Row r in rows) r.score = Relevance(r);
            }

            // Organisations ("Tell me about <guild/temple/order>", 34 of them in vanilla): one row with a sub-picker.
            int orgCount = 0;
            bool orgNew = false;
            foreach (Row r in rows) if (r.org) { orgCount++; orgNew |= r.isNew; }
            if (!talk || orgCount < 2)
                { orgOpen = false; orgGroup = null; }
            else if (orgOpen)
            {
                rows.RemoveAll(r => !r.org);
                // v0.38.3 (user: still a massive list): a second level by kind of organisation.
                var groups = new List<string>();
                var groupNew = new Dictionary<string, bool>();
                foreach (Row r in rows)
                {
                    string g = OrgGroupOf(r);
                    if (!groups.Contains(g)) { groups.Add(g); groupNew[g] = false; }
                    groupNew[g] |= r.isNew;
                }
                groups.Sort((x, y) => Array.IndexOf(OrgGroups, x).CompareTo(Array.IndexOf(OrgGroups, y)));
                orgGroupCount = groups.Count;
                if (groups.Count <= 1 && !OrgPath) orgGroup = null;
                if ((groups.Count > 1 || OrgPath) && orgGroup == null)   // v0.77.19 (user-approved): the Ask path always shows the kind step
                {
                    rows.Clear();
                    foreach (string g in groups)
                        rows.Add(new Row { shown = OrgPath ? OrgGroupPhrase(g, ToneIndex()) : g, full = g, kind = 5, isNew = groupNew[g] });
                }
                else if (orgGroup != null)
                    rows.RemoveAll(r => OrgGroupOf(r) != orgGroup);
                if (!OrgPath) rows.Insert(0, new Row { shown = "< " + ConversationModeMain.MenuSay("Back", ToneIndex(), BackRow, false), full = "Back", kind = 3 });   // v0.48.6: a sentence   // the path's header steps back
            }
            else
            {
                rows.RemoveAll(r => r.org);
                rows.Add(new Row { shown = OrgHeader, full = OrgHeader, kind = 2, isNew = orgNew });
            }

            // Order: Back, new, the rest as the window lists them, the organisation row, then everything asked.
            var order = new Dictionary<Row, int>();
            for (int i = 0; i < rows.Count; i++) order[rows[i] ] = i;
            Func<Row, int> group = r => r.kind == 3 || r.kind == 4 ? 0 : r.kind == 5 ? 2 : r.kind == 2 ? 3 : WasAsked(r.key) ? 4 : r.isNew ? 1 : 2;
            rows.Sort((a, b) =>
            {
                int ga = group(a), gb = group(b);
                if (ga != gb) return ga.CompareTo(gb);
                if (a.score != b.score) return b.score.CompareTo(a.score);
                return order[a].CompareTo(order[b]);
            });
            foreach (Row r in rows)
                if (r.isNew && r.kind != 3 && !(CategoriesLeft && askPath)) r.shown = NewMark + r.shown;   // v0.39.1: no marks in the Ask path
        }

        // ---------------- Expanded Talk (v0.21.0) ----------------
        // Five "about you" rows at the end of the Talk list. Advanced Dialogue's own "Who are you?" topic is used
        // when it is there (never two rows asking the name).
        bool aboutShown;

        bool AboutRowsWanted()
        {
            return askMode && AskAvailable() && Reflect.Value(window, "selectedTalkOption") == "TellMeAbout";
        }

        // ---------------- Ask category + remembered category (v0.36.1, menu step 2) ----------------
        // Ask holds the questions about the NPC (Expanded Talk); it uses the window's Talk list underneath, with the
        // topic rows hidden. The last category used with an NPC type (social group + guild) is reopened next time.
        public static bool RememberCategory = false;   // v0.54.3: removed (user: always start at the main menu); setting no longer read
        bool askMode;
        string reopenCategory;
        bool reopenPending;
        int reopenFrames;
        static readonly Dictionary<string, string> lastCategory = new Dictionary<string, string>();

        void SetAsk(bool on) { SetMode(on, false); }

        // v0.37.0 (menu step 4): Social, like Ask, uses the window's Talk list underneath with its topic rows hidden;
        // its rows are the social acts open to the player (SocialActs.cs).
        bool socialMode;
        int socialShown = -1;

        void SetMode(bool ask, bool social)
        {
            if (askMode == ask && socialMode == social) return;
            askMode = ask;
            socialMode = social;
            orgOpen = false; orgGroup = null;
            lastTopicList = null;
            firstRow = 0;
        }

        static string NpcTypeKey()
        {
            SocialContext c = Social.Current;
            if (c == null || c.SocialGroup < 0) return "street";
            return c.SocialGroup + "|" + (c.GuildGroups.Count > 0 ? c.GuildGroups[0] : -1);
        }

        void Remember(string category)
        {
            if (RememberCategory) lastCategory[NpcTypeKey()] = category;
        }

        // Called while the menu is free (no history, no quest offer): open the remembered category once.
        void ReopenCategory(int mask)
        {
            string cat = reopenCategory;
            reopenCategory = null;
            if (cat == null || !RememberCategory) return;
            int bit = cat == "Talk" ? 2 : cat == "Ask" ? 1 : cat == "Social" ? 2 : cat == "Places" ? 3 : cat == "People" ? 4 : cat == "Things" ? 5 : -1;
            if (cat == "Talk") cat = "Social";   // v0.39.0: Talk is part of Social
            if (bit < 0 || (mask & (1 << bit)) == 0) return;
            if (CategoriesLeft && bit != 2)
            {
                OpenAskMenu();   // v0.39.0: the Ask path starts at its first step
                return;
            }
            Button first = bit <= 2 ? origTellMeAbout : origWhereIs;
            Button second = bit == 3 ? origLocation : bit == 4 ? origPerson : bit == 5 ? origThings : null;
            if (CategoriesLeft)
                EnterCategory(cat, first, second);
            else
            {
                SetMode(bit == 1, bit == 2);
                Press(first);
                if (second != null) Press(second);
            }
        }

        void AddAboutRows()
        {
            aboutShown = AboutRowsWanted();
            if (!aboutShown)
                return;
            bool hasWho = false;
            List<TalkManager.ListItem> talkList = lastTopicList as List<TalkManager.ListItem>;
            if (talkList != null)
                foreach (TalkManager.ListItem it in talkList)
                {
                    string t = it != null ? (it.caption ?? "").ToLowerInvariant() : "";
                    if (t.Contains("who are you") || t.Contains("your name")) { hasWho = true; break; }
                }
            string tone = Reflect.Value(window, "selectedTalkTone");
            for (int q = 0; q < AboutTalk.QuestionCount; q++)
            {
                if (q == (int)AboutTalk.Q.Who && hasWho)
                    continue;
                if (q == (int)AboutTalk.Q.Age && !NpcAge.Enabled) continue;   // v0.65.0
                string full = AboutTalk.QuestionLine((AboutTalk.Q)q, tone);
                if (string.IsNullOrEmpty(full))
                    continue;
                string label = full;
                if (CategoriesLeft && askPath)
                {
                    // v0.39.4 (user): in the Ask path each row is a whole question in the chosen tone, said as shown.
                    string row = AboutTalk.RowLine((AboutTalk.Q)q, tone);
                    if (!string.IsNullOrEmpty(row)) { label = row; full = PathSentence().TrimEnd('.') + " " + row; }   // v0.48.6: said as one sentence
                }
                else if (ShortTopics)
                {
                    string plain = AboutTalk.QuestionLine((AboutTalk.Q)q, "Normal");
                    if (!string.IsNullOrEmpty(plain)) label = plain;
                }
                rows.Add(new Row { raw = null, full = full, shown = label, about = q, key = "about|" + q, kind = 1 });
            }
        }

        int RowId(Row r) { return r.about >= 0 ? -100 - r.about : r.src; }

        // A question/answer pair into the window's conversation list (vanilla or Advanced Dialogue).
        public void ShowQA(string question, string answer)
        {
            if (window != null && Reflect.HasMethod(window, "SetQuestionAnswerPairInConversationListbox"))
                Reflect.Invoke(window, "SetQuestionAnswerPairInConversationListbox", question, answer);
            lastTopicList = null;
        }

        bool AskAbout(Row row)
        {
            if (row == null || row.about < 0)
                return false;
            if (!SingleClickAsk && selectedRow != RowId(row))
            {
                selectedRow = RowId(row);
                return true;
            }
            selectedRow = RowId(row);
            string answer = AboutTalk.Answer((AboutTalk.Q)row.about);
            MarkAsked(row.key);
            AskDone();
            ShowQA(row.full, answer);
            // v0.49.0 (user): a refused question can be pressed for ("could I still ask..."); a won retry answers it.
            AboutTalk.Q rq = (AboutTalk.Q)row.about;
            string said = row.full;
            ContextualResponses.SetRetry("about|" + row.about, () =>
            {
                AboutTalk.ForceOnce = true;
                string a;
                try { a = AboutTalk.Answer(rq); } finally { AboutTalk.ForceOnce = false; }
                ShowQA(said, a);
            });
            lastTopicList = null;
            keepScroll = true;
            return true;
        }

        // Known info: what the player has learned about this NPC, under the name on the right.
        const int KnownMax = 6;
        const float KnownY = 15f;
        readonly List<TextLabel> knownLabels = new List<TextLabel>();
        int knownVersion = -1;

        // v0.22.0: skill-check feedback. Fades in, holds, fades out over ToneFeedback.ShowSeconds (unscaled time,
        // the game is paused while talking).
        void UpdateFeedback()
        {
            if (offerMeta == null)
                return;
            string text;
            Color col;
            if (pendingNotice != null)
            {
                feedbackText = Txt.Clean(pendingNotice);
                pendingNotice = null;
                feedbackColor = ColSelected;
                feedbackStart = Time.unscaledTime;
                feedbackSeconds = NoticeSeconds;
            }
            else if (ToneFeedback.Poll(out text, out col))
            {
                feedbackText = Txt.Clean(text);
                feedbackColor = col;
                feedbackStart = Time.unscaledTime;
                feedbackSeconds = ToneFeedback.ShowSeconds;
            }
            float t = Time.unscaledTime - feedbackStart;
            bool transient = feedbackText != null && t >= 0f && t < feedbackSeconds;
            string want = null;
            Color c = ColHeader;
            if (!history)
            {
                if (transient)
                {
                    want = feedbackText;
                    c = feedbackColor;
                    c.a = Mathf.Clamp01(Mathf.Min(1f, t / 0.25f, (feedbackSeconds - t) / 0.6f));
                }
                else if (offerActive && questMeta.Length > 0)
                    want = questMeta;   // the quest info stands while the offer is open
            }
            offerMeta.Enabled = want != null;
            if (want == null)
                return;
            if (want != metaShown)
            {
                metaShown = want;
                offerMeta.Text = Txt.NoCaps(want);
                // Right-align against the screen edge (base x is re-applied by the anchors).
                for (int i = 0; i < anchoredRight.Count; i++)
                    if (anchoredRight[i].Key == offerMeta)
                        anchoredRight[i] = new KeyValuePair<BaseScreenComponent, Vector2>(offerMeta, new Vector2(316 - offerMeta.TextWidth, MetaY));
            }
            offerMeta.TextColor = c;
            offerMeta.ShadowColor = new Color(0f, 0f, 0f, 0.9f * c.a);
        }

        void BuildKnownInfo()
        {
            knownLabels.Clear();
            knownVersion = -1;
            for (int i = 0; i < KnownMax; i++)
            {
                TextLabel l = Label("", new Vector2(316 - 40, KnownY + i * RowH), ColNormal);
                l.Enabled = false;
                AnchorRight(l);
                knownLabels.Add(l);
            }
        }

        void UpdateKnownInfo()
        {
            if (knownLabels.Count == 0)
                return;
            bool show = AboutTalk.ShowKnown && AboutTalk.Active && !history && !offerActive;
            if (!show)
            {
                foreach (TextLabel l in knownLabels) l.Enabled = false;
                return;
            }
            if (knownVersion != AboutTalk.factsVersion)
            {
                knownVersion = AboutTalk.factsVersion;
                List<string> lines = AboutTalk.KnownLines() ?? new List<string>();
                for (int i = 0; i < knownLabels.Count; i++)
                    knownLabels[i].Text = Txt.Clean(i < lines.Count ? lines[i] : "");
            }
            // Right-aligned against the screen edge (widths change with the font settings).
            for (int k = 0; k < anchoredRight.Count; k++)
            {
                int i = knownLabels.IndexOf(anchoredRight[k].Key as TextLabel);
                if (i >= 0)
                    anchoredRight[k] = new KeyValuePair<BaseScreenComponent, Vector2>(knownLabels[i], new Vector2(316 - knownLabels[i].TextWidth, KnownY + i * RowH));
            }
            foreach (TextLabel l in knownLabels)
                l.Enabled = !string.IsNullOrEmpty(l.Text);
        }

        // Player lines are always shown in full (v0.16.1). A row starts at the normal column width; a line that
        // would need more than two lines there gets a wider row, up to RowMaxWidth (towards the portrait), and
        // only wraps onto more lines when even that is not enough. Row height leaves room for fonts that draw
        // taller than the classic glyph height (SDF/replacement fonts), so rows never overlap.
        const int MaxRowLines = 2;
        const float RowGap = 4f;
        const float RowMaxWidth = 160f;

        static void FitRow(TextLabel label, string text)
        {
            if (label.Text != text)
                label.Text = Txt.Clean(text);
            int w = (int)TopicsRect.width - 2;
            if (label.MaxWidth != w)
                label.MaxWidth = w;
            for (int guard = 0; guard < 40 && label.NumTextLines > MaxRowLines && w < RowMaxWidth - 2; guard++)   // v0.32.4: bounded
            {
                w = Mathf.Min(w + 6, (int)RowMaxWidth - 2);
                label.MaxWidth = w;
            }
        }

        // ---------------- Text settings (v0.16.1) ----------------
        // Text > Font: 0 = leave each label's own font, 1..4 = DFU font slot FONT0000..FONT0003 (font mods
        // replace these slots, SDF included). Text > FontSize: multiplies every label's own text scale.
        public static int FontChoice = 0;
        public static float FontSize = 1f;
        readonly Dictionary<TextLabel, float> baseScale = new Dictionary<TextLabel, float>();
        readonly Dictionary<TextLabel, DaggerfallFont> baseFont = new Dictionary<TextLabel, DaggerfallFont>();
        // v0.41.4: every label is resized (menus too; their row height follows RowH). The font choice applies to all text.
        readonly HashSet<TextLabel> sizedLabels = new HashSet<TextLabel>();

        // v0.60.9 (audit): row, history and service labels were added for every rebuild and never removed (grew all
        // session). Labels no longer in the UI tree (no parent) are dropped at each conversation start.
        void PruneLabelMaps()
        {
            if (baseScale.Count < 64) return;
            var dead = new List<TextLabel>();
            foreach (TextLabel l in baseScale.Keys) if (!Attached(l)) dead.Add(l);
            foreach (TextLabel l in dead) { baseScale.Remove(l); baseFont.Remove(l); sizedLabels.Remove(l); }
            sizedLabels.RemoveWhere(l => !Attached(l));
        }

        // DFU's Components.Remove keeps Parent set, so "still in the UI" = every step is in its parent's list.
        static bool Attached(BaseScreenComponent c)
        {
            if (c == null) return false;
            for (BaseScreenComponent p = c; p.Parent != null; p = p.Parent)
            {
                Panel pp = p.Parent as Panel;
                if (pp == null) return true;   // not a panel parent (e.g. a button's own label): can't tell, keep
                bool found = false;
                foreach (BaseScreenComponent x in pp.Components) if (x == p) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }
        bool fontsChanged;
        static DaggerfallFont chosenFont;
        static int chosenFontFor = -1;

        static DaggerfallFont ChosenFont()
        {
            if (FontChoice <= 0) return null;
            if (chosenFontFor != FontChoice)
            {
                chosenFontFor = FontChoice;
                chosenFont = null;
                try { chosenFont = DaggerfallUI.Instance.GetFont((DaggerfallFont.FontName)Mathf.Clamp(FontChoice - 1, 0, 3)); }
                catch (Exception e) { Debug.LogWarning("[ConversationMode] Font slot " + (FontChoice - 1) + " not loaded: " + e.Message); }
            }
            return chosenFont;
        }

        void ApplyFont(TextLabel l)
        {
            if (l == null) return;
            float scale;
            if (!baseScale.TryGetValue(l, out scale))
            {
                scale = l.TextScale;
                baseScale[l] = scale;
                baseFont[l] = l.Font;
            }
            DaggerfallFont f = ChosenFont() ?? baseFont[l];
            if (f != null && l.Font != f)
            {
                l.Font = f;
                fontsChanged = true;
            }
            float want = scale * FontSize;   // v0.41.4: every label, so rows, headers and menus match
            bool styledSub = ReferenceEquals(l, subtitle);
            if (styledSub) want *= SubtitleStyle.Scale;   // v0.83.0 style size (MaxWidth already compensates for TextScale)
            if (Mathf.Abs(l.TextScale - want) > 0.001f)
            {
                l.TextScale = want;
                if (!styledSub) fontsChanged = true;   // a styled subtitle size is no reason to re-anchor the panel (services rebuild)
            }
        }

        void ApplyFontsUnder(BaseScreenComponent c, int depth)
        {
            if (c == null || depth > 8) return;
            TextLabel l = c as TextLabel;
            if (l != null) { ApplyFont(l); return; }
            Panel p = c as Panel;
            if (p == null) return;
            ScreenComponentCollection pcs = p.Components;   // v0.92.2 perf: index loop (runs over the whole window every frame)
            for (int i = 0; i < pcs.Count; i++)
                ApplyFontsUnder(pcs[i], depth + 1);
        }

        void RestoreFonts()
        {
            foreach (var kv in baseScale)
            {
                if (kv.Key == null) continue;
                DaggerfallFont f;
                if (baseFont.TryGetValue(kv.Key, out f) && f != null && kv.Key.Font != f) kv.Key.Font = f;
                if (Mathf.Abs(kv.Key.TextScale - kv.Value) > 0.001f) kv.Key.TextScale = kv.Value;
            }
            baseScale.Clear();
            baseFont.Clear();
            sizedLabels.Clear();
        }

        static float RowWidthFor(TextLabel label)
        {
            return Mathf.Max(TopicsRect.width, label.MaxWidth + 2);
        }

        static float RowHeightFor(TextLabel label)
        {
            int lines = Mathf.Max(1, label.NumTextLines);
            float glyph = label.Font != null ? label.Font.GlyphHeight * label.TextScale : 7f;
            return Mathf.Max(label.TextHeight, lines * glyph) * 1.25f + 2f;
        }

        // v0.50.1 (user: rows sometimes clickable but not highlighted): hover from a live hit test of the row's rectangle
        // against this frame's mouse, not MouseOverComponent. That flag is only set in the component's own Update, so
        // it lags a frame, is false for a row rebuilt this frame and stays stale on disabled components.
        // v0.58.9: one dark box per block (rows, NPC line, tone, top-right info, feed, name, history), sized to what
        // is shown this frame; nothing shown = no box (View mode hides them all).
        // v0.60.0 (user: boxes stayed when their fields were gone): a component counts only when it is really drawn:
        // itself and every parent enabled (rows sit inside the topic column, which hides while the NPC talks), text
        // not empty, text not faded out. The box takes the strongest text alpha of what it covers, so it fades with it.
        bool Drawn(BaseScreenComponent c, out float a)
        {
            a = 0f;
            if (c == null || !c.Enabled) return false;
            for (BaseScreenComponent p = c.Parent; p != null; p = p.Parent)
            {
                if (!p.Enabled) { boxHiddenParent = true; return false; }
                if (p == mainPanel) break;
            }
            TextLabel l = c as TextLabel;
            if (l != null)
            {
                if (string.IsNullOrEmpty(l.Text)) return false;
                a = l.TextColor.a;
                return a > 0.02f;
            }
            a = 1f;
            return true;
        }
        bool boxHiddenParent, boxHiddenLogged;
        float boxA;

        void Grow(ref Rect u, ref bool any, BaseScreenComponent c)
        {
            float a;
            if (!Drawn(c, out a)) return;
            Rect r;
            try { r = c.Rectangle; } catch { return; }
            if (r.width < 1f || r.height < 1f) return;
            u = any ? Rect.MinMaxRect(Mathf.Min(u.xMin, r.xMin), Mathf.Min(u.yMin, r.yMin), Mathf.Max(u.xMax, r.xMax), Mathf.Max(u.yMax, r.yMax)) : r;
            any = true;
            boxA = Mathf.Max(boxA, a);
        }

        // v0.59.9 (user): each box sticks to the screen edge it sits against (solid there) and fades out softly on
        // every side that is not against anything. The fade lives in a small generated texture per box.
        const float BoxPad = 2f, BoxFade = 10f, BoxEdgeSnap = 14f;
        readonly Texture2D[] boxTex = new Texture2D[7];
        readonly string[] boxTexKey = new string[7];

        Texture2D BoxTexture(int i, float w, float h, int solidMask, float alpha)
        {
            string key = string.Format("{0:0}x{1:0}m{2}a{3:0.00}", w, h, solidMask, alpha);
            if (boxTex[i] != null && boxTexKey[i] == key) return boxTex[i];
            const int n = 64;
            Texture2D t = boxTex[i];
            if (t == null)
            {
                t = new Texture2D(n, n, TextureFormat.RGBA32, false);
                t.wrapMode = TextureWrapMode.Clamp;
                t.filterMode = FilterMode.Bilinear;
                boxTex[i] = t;
            }
            float fx = Mathf.Clamp(BoxFade / Mathf.Max(1f, w), 0.02f, 0.5f), fy = Mathf.Clamp(BoxFade / Mathf.Max(1f, h), 0.02f, 0.5f);
            Color32[] px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n, v = 1f - (y + 0.5f) / n;   // v: 0 top, 1 bottom (texture rows go up)
                    float k = 1f;
                    if ((solidMask & 1) == 0) k *= Ramp(u / fx);           // left
                    if ((solidMask & 2) == 0) k *= Ramp((1f - u) / fx);    // right
                    if ((solidMask & 4) == 0) k *= Ramp(v / fy);           // top
                    if ((solidMask & 8) == 0) k *= Ramp((1f - v) / fy);    // bottom
                    px[y * n + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(255f * alpha * k));
                }
            t.SetPixels32(px);
            t.Apply(false);
            boxTexKey[i] = key;
            return t;
        }

        static float Ramp(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        void SetBack(int i, bool any, Rect u, Rect mp, float sx, float sy)
        {
            if (i >= boxBacks.Count) return;
            Panel b = boxBacks[i];
            if (!any || !BoxBacks || BoxBackAlpha <= 0.001f) { if (b.Enabled) b.Enabled = false; return; }
            // Content in panel units, plus the padding.
            float x0 = (u.xMin - mp.xMin) / sx - BoxPad, y0 = (u.yMin - mp.yMin) / sy - BoxPad;
            float x1 = (u.xMax - mp.xMin) / sx + BoxPad, y1 = (u.yMax - mp.yMin) / sy + BoxPad;
            // The screen in panel units.
            float sL = -mp.xMin / sx, sR = (Screen.width - mp.xMin) / sx, sT = -mp.yMin / sy, sB = (Screen.height - mp.yMin) / sy;
            int solid = 0;
            if (x0 - sL <= BoxEdgeSnap) { x0 = sL; solid |= 1; } else x0 -= BoxFade;
            if (sR - x1 <= BoxEdgeSnap) { x1 = sR; solid |= 2; } else x1 += BoxFade;
            if (y0 - sT <= BoxEdgeSnap) { y0 = sT; solid |= 4; } else y0 -= BoxFade;
            if (sB - y1 <= BoxEdgeSnap) { y1 = sB; solid |= 8; } else y1 += BoxFade;
            float w = x1 - x0, h = y1 - y0;
            b.Position = new Vector2(x0, y0);
            b.Size = new Vector2(w, h);
            if (b.BackgroundColor != Color.clear) b.BackgroundColor = Color.clear;
            float fadeA = Mathf.Round(Mathf.Clamp01(boxA) * 20f) / 20f;   // quantized: the texture is rebuilt at most 20x per fade
            if (fadeA <= 0.001f) { if (b.Enabled) b.Enabled = false; return; }
            b.BackgroundTexture = BoxTexture(i, w, h, solid, Mathf.Clamp01(BoxBackAlpha) * fadeA);
            b.BackgroundTextureLayout = BackgroundLayout.StretchToFill;
            b.Enabled = true;
            if (!boxLogged[i])
            {
                boxLogged[i] = true;
                Debug.Log(string.Format("[ConversationMode] Box background {0}: {1:0},{2:0} {3:0}x{4:0} panel units, solid edges {5}.", i, x0, y0, w, h, solid));
            }
        }

        void UpdateBoxBacks()
        {
            if (boxBacks.Count == 0 || mainPanel == null) return;
            Rect mp;
            try { mp = mainPanel.Rectangle; } catch { return; }
            // v0.59.0 (user: "black boxes and lines"): children are placed with the panel's LocalScale from its
            // top-left plus margins, not with Rectangle / Size (those differ when the panel scales to fit).
            Vector2 ls = mainPanel.LocalScale;
            float sx = ls.x, sy = ls.y;
            if (sx <= 0.0001f || sy <= 0.0001f) return;
            mp = new Rect(mp.xMin + mainPanel.LeftMargin * sx, mp.yMin + mainPanel.TopMargin * sy, mp.width, mp.height);
            Rect u = new Rect(); bool any;

            any = false; boxA = 0f;   // 0: the choice rows
            if (!history) foreach (Row r in rows) if (r != null && r.label != null && r.label.Enabled && !string.IsNullOrEmpty(r.label.Text)) Grow(ref u, ref any, r.button);
            SetBack(0, any, u, mp, sx, sy);

            any = false; boxA = 0f;   // 1: the NPC's line
            Grow(ref u, ref any, subtitle); Grow(ref u, ref any, actionLabel);
            SetBack(1, any, u, mp, sx, sy);

            any = false; boxA = 0f;   // 2: tone
            Grow(ref u, ref any, toneHeader); Grow(ref u, ref any, tonePolite); Grow(ref u, ref any, toneNormal); Grow(ref u, ref any, toneBlunt);
            SetBack(2, any, u, mp, sx, sy);

            any = false; boxA = 0f;   // 3: top-right info
            Grow(ref u, ref any, dispositionLabel); Grow(ref u, ref any, dispositionValue);
            foreach (TextLabel l in knownLabels) Grow(ref u, ref any, l);
            SetBack(3, any, u, mp, sx, sy);

            any = false; boxA = 0f;   // 4: notice feed
            foreach (TextLabel l in feedLabels) Grow(ref u, ref any, l);
            SetBack(4, any, u, mp, sx, sy);

            any = false; boxA = 0f;   // 5: name
            Grow(ref u, ref any, nameLabelRef);
            SetBack(5, any, u, mp, sx, sy);

            any = false; boxA = 0f;   // 6: history
            if (history) Grow(ref u, ref any, historyArea);
            SetBack(6, any, u, mp, sx, sy);
            if (boxHiddenParent && !boxHiddenLogged)
            {
                boxHiddenLogged = true;
                Debug.Log("[ConversationMode] Box backgrounds: left out fields that are switched on but sit in a hidden panel (e.g. menu rows while the NPC talks).");
            }
            boxHiddenParent = false;
        }

        // v0.56.0 portrait look: the cursor is on the portrait and not on any menu, history, offer or tone row.
        // v0.56.2: the portrait's screen rectangle (GUI pixels, y down), for the zoom switch.
        public Rect PortraitScreenRect()
        {
            try { return mirror != null && mirror.Enabled ? mirror.Rectangle : new Rect(); }
            catch { return new Rect(); }
        }

        public bool PortraitLookHover()
        {
            if (mirror == null || !mirror.Enabled || history || offerActive) return false;
            if (!Over(mirror)) return false;
            // v0.58.7 (user: a Lower portrait anchored to the left side could not be zoomed or panned): the topic column
            // covers that side, so only the rows and buttons themselves block the look, not the whole column.
            if (Over(historyArea) || Over(offerArea)) return false;
            foreach (Button b in new[] { tonePolite, toneNormal, toneBlunt, handFist, handOpen, btnModeTalk, btnModeView, btnModeInteract })
                if (b != null && b.Enabled && Over(b)) return false;
            foreach (Row r in rows)
                if (r != null && r.button != null && r.button.Enabled && Over(r.button)) return false;
            if (quickArea != null && quickArea.Enabled)
                foreach (Button qb in quickButtons) if (Over(qb)) return false;   // v0.95.0 timed reply rows
            return true;
        }

        // v0.99.29 Touch: like PortraitLookHover, but "on the portrait" is the picture as shown, zoomed and panned
        // (ConversationModeMain.LookScreenToPortrait), so a zoomed-in Lower can be touched anywhere it is seen.
        public bool PortraitTouchHover()
        {
            if (mirror == null || !mirror.Enabled || history || offerActive) return false;
            float u, v;
            ConversationModeMain m = ConversationModeMain.Instance;
            Vector2 g = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            bool on = m != null && m.LookScreenToPortrait(g, out u, out v) ? (u >= 0f && u <= 1f && v >= 0f && v <= 1f) : Over(mirror);
            if (!on) return false;
            if (Over(historyArea) || Over(offerArea)) return false;
            foreach (Button b in new[] { tonePolite, toneNormal, toneBlunt, handFist, handOpen, btnModeTalk, btnModeView, btnModeInteract })
                if (b != null && b.Enabled && Over(b)) return false;
            foreach (Row r in rows)
                if (r != null && r.button != null && r.button.Enabled && Over(r.button)) return false;
            if (quickArea != null && quickArea.Enabled)
                foreach (Button qb in quickButtons) if (Over(qb)) return false;
            return true;
        }

        // v0.96.4 (user 12-22 19:58: the View-mode look froze after a banter reply on the peek's warning; cause not found
        // in the log): why the look is refused right now, for the "Look blocked" breadcrumb. null = the look may start.
        public string PortraitLookBlock()
        {
            if (mirror == null) return "no portrait";
            if (!mirror.Enabled) return "portrait disabled";
            if (history) return "history open";
            if (offerActive) return "offer slot open";
            if (!Over(mirror)) return "cursor off the portrait";
            if (Over(historyArea)) return "over history";
            if (Over(offerArea)) return "over offer area";
            foreach (Button b in new[] { tonePolite, toneNormal, toneBlunt, handFist, handOpen, btnModeTalk, btnModeView, btnModeInteract })
                if (b != null && b.Enabled && Over(b)) return "over a strip/tone button";
            int ri = 0;
            foreach (Row r in rows) { if (r != null && r.button != null && r.button.Enabled && Over(r.button)) return "over menu row " + ri + " (topic area " + (topicArea != null && topicArea.Enabled ? "on" : "off") + ")"; ri++; }
            if (quickArea != null && quickArea.Enabled)
                foreach (Button qb in quickButtons) if (Over(qb)) return "over a timed reply";
            return null;
        }

        bool Over(BaseScreenComponent b)
        {
            if (b == null || !b.Enabled) return false;
            try
            {
                Vector2 m = mainPanel != null ? mainPanel.MousePosition : new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                if (mainPanel != null && mainPanel.CustomMousePosition == null)
                    m = new Vector2(InputManager.Instance.MousePosition.x, Screen.height - InputManager.Instance.MousePosition.y);
                return b.Rectangle.Contains(m);
            }
            catch { return b.MouseOverComponent; }
        }

        // Rows from firstRow down while they fit; the rest are hidden.
        static void PlaceSide(Row r)
        {
            if (r.sideLabel == null) return;
            r.sideLabel.Position = new Vector2(Mathf.Max(r.label.TextWidth + 6f, r.button.Size.x - r.sideLabel.TextWidth - 2f), 1f + Mathf.Max(0f, (r.label.TextHeight / Mathf.Max(1, r.label.NumTextLines) - r.sideLabel.TextHeight) * 0.5f));
        }

        void LayoutRows()
        {
            float y = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                // Labels re-wrap when their scale or font rendering (SDF / replacement fonts) changes, which
                // happens after they are built: re-limit and re-measure whenever the line count changes.
                if (r.label.NumTextLines != r.lines)
                {
                    FitRow(r.label, Kh(r, r.shown ?? r.full));
                    r.lines = r.label.NumTextLines;
                    r.button.Size = new Vector2(RowWidthFor(r.label), RowHeightFor(r.label));
                    PlaceSide(r);
                }
                bool show = i >= firstRow && y + r.button.Size.y <= topicHeight;
                r.button.Enabled = show;
                if (!show)
                    continue;
                r.button.Position = new Vector2(0, y);
                y += r.button.Size.y + RowGap;
                bool hover = kbRow >= 0 ? i == kbRow : Over(r.button);   // v0.85.3: the keyboard row while keys steer the menu
                if (hover && r.hoverMeta != null) hoverMetaNow = r;
                r.button.BackgroundColor = hover ? Parchment : Color.clear;
                r.label.TextColor = hover ? InkOnParchment : (r.grey || WasAsked(r.key)) ? ColAsked : (!SingleClickAsk && RowId(r) == selectedRow && r.kind < 2) ? ColSelected : ColNormal;   // v0.23.19 (user): no yellow for the last clicked row   // v0.23.11 (user): asked = grey even if it was the last one pressed
                r.label.ShadowPosition = hover ? Vector2.zero : new Vector2(1, 1);
                if (r.sideLabel != null) { r.sideLabel.TextColor = hover ? InkOnParchment : ColAsked; r.sideLabel.ShadowPosition = r.label.ShadowPosition; }
                if (QuickOnLeft && r.kind == 6 && QuickTimed)   // v0.95.5: left display of a timed offer fades too
                {
                    float qa = hover ? 1f : QuickAlpha;   // v0.97.9: the hovered row stays solid
                    Color lc = r.label.TextColor; lc.a = qa; r.label.TextColor = lc;
                    r.label.ShadowColor = new Color(0, 0, 0, qa);
                    if (r.sideLabel != null) { Color sc = r.sideLabel.TextColor; sc.a = qa; r.sideLabel.TextColor = sc; }
                    if (hover) { Color pc = Parchment; pc.a *= qa; r.button.BackgroundColor = pc; }
                }
            }
            // v0.85.11 (user 06:13): the hovered row's meta line. v0.86.2 (user 06:28): ONE line, replaced in place as the
            // hover moves, kept while the step with such rows is shown, gone when the step is left.
            if (hoverMetaNow != null) hoverMetaRow = hoverMetaNow;
            bool stepLive = false;
            if (hoverMetaRow != null) for (int i = 0; i < rows.Count && !stepLive; i++) if (ReferenceEquals(rows[i], hoverMetaRow)) stepLive = true;
            if (!stepLive || history) { if (hoverMetaRow != null) MetaSlot("hover", null, MetaInfo); hoverMetaRow = null; }
            else MetaSlot("hover", hoverMetaRow.hoverMeta, MetaInfo);
            hoverMetaNow = null;
            if (!history)
            {
                rowsUp.Enabled = firstRow > 0;
                rowsDown.Enabled = rows.Count > 0 && !rows[rows.Count - 1].button.Enabled;
            }
        }

        void ScrollRows(int delta)
        {
            if (history)
            {
                ScrollHistory(delta);
                return;
            }
            int next = Mathf.Clamp(firstRow + delta, 0, Mathf.Max(0, rows.Count - 1));
            if (delta > 0 && rows.Count > 0 && rows[rows.Count - 1].button.Enabled)
                return; // already at the end
            firstRow = next;
        }

        // The line the window itself would show for this row: its own UpdateQuestion (so Advanced
        // Dialogue's custom topics like "Buy an ale" get AD's wording), falling back to TalkManager.
        string QuestionFor(int index, TalkManager.ListItem item, object toneObj)
        {
            try
            {
                if (Reflect.HasMethod(window, "UpdateQuestion"))
                {
                    Reflect.Invoke(window, "UpdateQuestion", index);
                    string q = Reflect.Value(window, "currentQuestion");
                    if (!string.IsNullOrEmpty(q))
                        return q;
                }
                return TalkManager.Instance.GetQuestionText(item, (DaggerfallTalkWindow.TalkTone)toneObj);
            }
            catch
            {
                return null;
            }
        }

        // v0.75.1 CM Auto Test accessor (written by the CM Auto Test thread; used only by CMTest.cs)
        internal List<CMTest.RowView> TestRows()
        {
            var l = new List<CMTest.RowView>();
            foreach (Row r in rows)
            {
                string t = r.shown ?? r.full ?? "";
                l.Add(new CMTest.RowView { Text = t, Key = r.key, Kind = r.kind, Grey = r.grey, Opens = t.EndsWith("...") || r.kind == 2 || r.kind == 5 });
            }
            return l;
        }

        internal bool TestPress(int i)
        {
            if (i < 0 || i >= rows.Count || rows[i].grey) return false;
            RowClicked(rows[i]);
            return true;
        }

        // v0.77.12 CM Auto Test (CMTest.Ask): ask one of our About questions by number, through the same path as a click
        // (AskAbout: answer, asked mark, Second chances retry). Uses the visible row when there is one, else the question
        // in the current tone as the main list would show it.
        internal bool TestAsk(int q)
        {
            if (q < 0 || q >= AboutTalk.QuestionCount) return false;
            Row row = rows.Find(r => r.about == q);
            if (row == null)
            {
                string full = AboutTalk.QuestionLine((AboutTalk.Q)q, Reflect.Value(window, "selectedTalkTone"));
                if (string.IsNullOrEmpty(full)) return false;
                row = new Row { raw = null, full = full, shown = full, about = q, key = "about|" + q, kind = 1 };
            }
            selectedRow = RowId(row);
            return AskAbout(row);
        }

        internal bool TestBack()
        {
            BackClicked();
            return true;
        }

        static readonly string[] TestToneButtons = { "buttonCheckboxTonePolite", "buttonCheckboxToneNormal", "buttonCheckboxToneBlunt" };
        internal bool TestSetTone(int t)
        {
            if (t < 0 || t > 2) return false;
            if (t == ToneIndex()) return true;
            if (ToneLocked) return false;
            Press(F<Button>(TestToneButtons[t]));
            return ToneIndex() == t;
        }

        internal List<string> TestLines(int n)
        {
            var l = new List<string>();
            if (replies == null) return l;
            var items = replies.ListItems;
            for (int i = Mathf.Max(0, items.Count - n); i < items.Count; i++) l.Add(items[i].textLabel != null ? items[i].textLabel.Text : "");
            return l;
        }

        void RowClicked(Row row)
        {
            if (row == null)
                return;
            ConversationModeMain.ChoiceMade();   // v0.86.3: a new choice = no longer "directly after" a denial
            if (row.kind == 4 || row.kind == 6 || row.kind == 7)
            {
                if (row.kind == 6 && QuickOnLeft && QuickTimed && row.act != null) ConversationModeMain.QuickPicked(QuickFraction);   // v0.95.5 left display
                if (row.act != null) row.act();
                lastTopicList = null;
                return;
            }
            // v0.39.0: a question asked frees the tone; moving along the path locks it again.
            askedSinceNav = row.kind <= 1 && (row.item == null || row.item.type == TalkManager.ListItemType.Item);
            if (askedSinceNav) AskDone();
            if (row.kind == 5)
            {
                orgGroup = row.full;   // v0.38.3: one kind of organisation
                lastTopicList = null;
                firstRow = 0;
                return;
            }
            if (row.kind == 2 || row.kind == 3)
            {
                if (row.kind == 3 && orgGroup != null && orgGroupCount > 1)
                    orgGroup = null;          // back to the kinds of organisation
                else
                {
                    orgOpen = row.kind == 2;   // open / close the organisation picker
                    orgGroup = null;
                }
                lastTopicList = null;
                firstRow = 0;
                return;
            }
            if (row.kind == 1) OtherChoice();
            if (AskAbout(row))
                return;
            int index = row.src;
            if (index < 0)
                return;
            if (!SingleClickAsk && selectedRow != index)
            {
                selectedRow = index;
                topics.SelectIndex(index);
                return;
            }
            OtherChoice();
            selectedRow = index;
            topics.SelectIndex(index);   // the window updates its question (and TalkManager's subject) for this row
            if (row != null && row.raw != null)
            {
                // Ask exactly the line that was shown, not a fresh random variant.
                FieldInfo q = Reflect.Find(window.GetType(), "currentQuestion");
                List<TalkManager.ListItem> list = lastTopicList as List<TalkManager.ListItem>;
                FieldInfo tf = Reflect.Find(window.GetType(), "selectedTalkTone");
                if (list != null && index < list.Count && tf != null)
                    QuestionFor(index, list[index], tf.GetValue(window));   // restores TalkManager's subject for this row
                if (q != null)
                    q.SetValue(window, row.raw);

                // Refusing NPC: brush-off for every question. Advanced Dialogue answers its own topics
                // (Buy an ale, advice, news, custom dialogue) without TalkManager.GetAnswerText, so the
                // answer is written here instead of letting the window pick one (which could also cost gold).
                if (ConversationModeMain.Refused && Reflect.HasMethod(window, "SetQuestionAnswerPairInConversationListbox"))
                {
                    string brushOff = TalkPatches.Expand(TalkManager.Instance, ConversationModeMain.RefusalRecord);
                    Reflect.Invoke(window, "SetQuestionAnswerPairInConversationListbox", row.raw, brushOff);
                    return;
                }
            }
            object listBefore = Reflect.Field<object>(window, "listCurrentTopics");
            if (row != null && !ConversationModeMain.Refused)
                MarkAsked(row.key);
            Social.AnswerSwallowed = false;
            topics.UseSelectedItem();
            if (Social.AnswerSwallowed && row != null)
                UnmarkAsked(row.key);   // v0.23.14: busted instead of answered -> never asked
            Social.AnswerSwallowed = false;
            // Rebuild the rows: the window may have changed wording (AD's "first time" lines) or added topics.
            lastTopicList = null;
            keepScroll = Reflect.Field<object>(window, "listCurrentTopics") == listBefore;
        }

        Button ArrowButton(Button original, Vector2 pos, int delta)
        {
            Button b = new Button();
            b.Position = pos;
            b.Size = new Vector2(7, 12);
            b.BackgroundTexture = original.BackgroundTexture;
            b.BackgroundTextureLayout = BackgroundLayout.StretchToFill;
            b.OnMouseClick += (s, p) => { UiClick(); ScrollRows(delta); };
            Add(b);
            return b;
        }

        // ---------------- Subtitle ----------------
        string lastSubtitle;
        int lastSubtitleIndex = -2;
        int lastNpcIndex = -1;

        // A Lower (_Low) portrait is chosen by Dynamic Portraits after the window opens. A refusing NPC's greeting
        // is held back until the portrait has been chosen, then picked to match it (Lower or not) and shown the
        // frame after (v0.11.21).
        public static bool PortraitIsLower;
        bool lowerGreetingDone;
        bool greetingHeld;
        int greetingShowFrame = -1;
        float greetingHoldStart;
        const float GreetingHoldMax = 0.6f;   // v0.20.6: was 1.0   // seconds; DP without a portrait for this NPC never reports one

        void ResetGreetingHold()
        {
            PortraitIsLower = false;
            lowerGreetingDone = false;
            greetingHeld = false;
            greetingShowFrame = -1;
            greetingHoldStart = Time.realtimeSinceStartup;
        }

        static Type dpType;
        static bool DpPortraitChosen()
        {
            try
            {
                if (dpType == null)
                    foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        dpType = a.GetType("DynamicPortraits.DynamicPortraitsMain", false);
                        if (dpType != null) break;
                    }
                Type t = dpType;
                if (t == null)
                    return true;
                PropertyInfo ip = t.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object inst = ip != null ? ip.GetValue(null, null) : null;
                if (inst == null)
                    return true;
                const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                FieldInfo pending = t.GetField("hasPendingRequest", I);
                FieldInfo anim = t.GetField("activeAnimation", I);
                if (pending == null || anim == null)
                    return true;
                if ((bool)pending.GetValue(inst))
                    return false;
                return anim.GetValue(inst) != null;
            }
            catch { return true; }
        }

        static bool DpPending()
        {
            try
            {
                if (dpType == null) return false;
                PropertyInfo ip = dpType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object inst = ip != null ? ip.GetValue(null, null) : null;
                FieldInfo pending = dpType.GetField("hasPendingRequest", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return inst != null && pending != null && (bool)pending.GetValue(inst);
            }
            catch { return false; }
        }

        void UpdateLowerGreeting()
        {
            Texture2D tex = portrait != null ? portrait.BackgroundTexture as Texture2D : null;
            PortraitIsLower = tex != null && (ConversationModeMain.PortraitName(tex) ?? "").IndexOf("_Low", StringComparison.Ordinal) >= 0;   // v0.69.5: DP frame name
            if (lowerGreetingDone)
            {
                greetingHeld = Time.frameCount < greetingShowFrame;
                return;
            }
            bool customGreeting = !ConversationModeMain.Refused && RefusalLines.LastGreeting != null;
            if ((!ConversationModeMain.Refused && !customGreeting) || replies == null)
            {
                lowerGreetingDone = true;
                greetingHeld = false;
                return;
            }
            // v0.20.6 (user: greetings sooner): with Eyes up here on there are no [Lower:] greetings or brush-offs,
            // so nothing has to wait for Dynamic Portraits' Upper/Lower choice: show the greeting at once.
            if (Social.Enabled && EyesUpHere.Enabled)
            {
                lowerGreetingDone = true;
                greetingHeld = false;
                return;
            }
            greetingHeld = true;
            bool chosen = tex != null && (DpPortraitChosen() || ((ConversationModeMain.PortraitName(tex) ?? "").IndexOf(".RCI_", StringComparison.OrdinalIgnoreCase) >= 0 && !DpPending()));
            if (!chosen && Time.realtimeSinceStartup - greetingHoldStart < GreetingHoldMax)
                return;
            lowerGreetingDone = true;
            greetingShowFrame = Time.frameCount + 1;
            if (!PortraitIsLower)
                return;
            for (int i = replies.Count - 1; i >= 0; i--)
            {
                ListBox.ListItem item = replies.GetItem(i);
                if (item == null || item.textLabel == null || item.textColor == DaggerfallUI.DaggerfallQuestionTextColor)
                    continue;
                string said = customGreeting ? RefusalLines.LastGreeting : RefusalLines.LastLine;
                if (item.textLabel.Text != said && item.textLabel.Text != KhajiitNpcText(said))
                    return;
                string line = customGreeting
                    ? RefusalLines.PickGreeting(TalkManager.Instance, RefusalLines.LastGreetingMood, true)
                    : RefusalLines.Pick(TalkManager.Instance, false);
                if (!string.IsNullOrEmpty(line))
                    item.textLabel.Text = Txt.Clean(line);
                return;
            }
        }

        void UpdateSubtitle()
        {
            string text = "";
            for (int i = 0; i < replies.Count; i++)
            {
                ListBox.ListItem item = replies.GetItem(i);
                if (item == null || item.textLabel == null)
                    continue;
                // DFU's "modern conversation style" paints a coloured bar behind every reply; drop it.
                if (item.textLabel.BackgroundColor != Color.clear)
                    item.textLabel.BackgroundColor = Color.clear;
                // The subtitle is what the NPC said last (player lines are not subtitled).
                if (item.textColor != DaggerfallUI.DaggerfallQuestionTextColor)
                {
                    KhajiitNpcItem(item);   // v0.54.4

                    text = item.textLabel.Text ?? "";
                    lastNpcIndex = i;
                }
            }
            if (greetingHeld || ConversationModeMain.SpeechHold)   // v0.24.5: a busted line waits for its turn in the bust sequence
            {
                subtitle.Enabled = false;
                // v0.12.11: the menu belongs to after the greeting, so it is hidden while the greeting waits for
                // the portrait too (it used to show for a frame or more, then vanish when the line appeared).
                if (TalkingHidesUI)
                    StartTalking();
                return;
            }
            subtitle.Enabled = !history && text.Length > 0 && !string.IsNullOrEmpty(speechText);
            if (AssHold && AssQuiet && lastNpcIndex == lastSubtitleIndex && text == lastSubtitle) subtitle.Enabled = false;   // v0.99.38 A.S.S.: a scene line that was read goes
            if (lastNpcIndex != lastSubtitleIndex || text != lastSubtitle)
            {
                AssQuiet = false;
                lastSubtitle = text;
                lastSubtitleIndex = lastNpcIndex;
                SplitActions(text, out speechText, out actionText);
                // v0.93.0 one sentence per message: the whole line sets the style and face, the subtitle shows sentence 1
                sentences.Clear(); sentIdx = 0; sentTypedAt = -1f; sentShownAt = Time.unscaledTime; sentKeepMenu = false;
                if (OneSentence)
                {
                    try { List<string> parts = SentenceSplit.Split(speechText); if (parts.Count > 1) sentences.AddRange(parts); }
                    catch (Exception e) { Debug.LogWarning("[ConversationMode] Sentence split: " + e.Message); }
                }
                // v0.83.0 tone-styled subtitles: one style per new line (Web [First:SubtitleStyle]); caps after Clean, grey whispers
                try { SubtitleStyle.OnNewLine(Social.Current, speechText); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Subtitle style: " + e.Message); }
                subtitle.Text = SubtitleStyle.StyleText(Txt.Clean(sentences.Count > 1 ? sentences[0] : speechText));
                subtitle.TextColor = SubtitleStyle.GreyText ? SubtitleStyle.Grey : ColSubtitle;
                ApplyFont(subtitle);   // v0.83.0: the style size before typing starts (typing reads the laid-out glyphs)
                actionLabel.Text = Txt.Clean(actionText);
                talkingChars = sentences.Count > 1 ? sentences[0].Length + actionText.Length : text.Length;
                // v0.20.0: the speech types out in this NPC's own rhythm; an *action* shows first, speech after a beat.
                string npcKey = null;
                try { npcKey = Social.NpcKey(TalkManager.Instance); } catch { }
                sentNpcKey = npcKey;
                subtitle.Begin(npcKey, actionText.Length > 0 ? 0.35f : 0.05f);
                try { Ejector.OnLineShown(text); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Ejector: " + e.Message); }
                if (keepMenuNext && sentences.Count > 1)
                {
                    // v0.93.0: a line said over the menu talks through its sentences; the menu returns with the last one
                    keepMenuNext = false;
                    sentKeepMenu = true;
                    keepMenuLine = false;
                    if (text.Length > 0 && TalkingHidesUI)
                        StartTalking();
                }
                else if (keepMenuNext)
                {
                    // v0.32.2: said over the menu; a line still "talking" before it lets the menu back now
                    keepMenuNext = false;
                    keepMenuLine = true;
                    keepMenuUntil = -1f;
                    if (talking)
                    {
                        StopTalking();
                        SyncRows();
                        UpdateHistory();
                        ApplyLeftMenu();
                    }
                }
                else
                {
                    keepMenuLine = false;
                    if (text.Length > 0 && TalkingHidesUI)
                        StartTalking();
                }
            }
            if (AssHold && text.Length > 0 && lastNpcIndex == lastSubtitleIndex && assLineIndex != lastNpcIndex)
            {
                // v0.99.38 A.S.S.: every line of a scene counts as "talking" (also with Window > TalkingHidesUI off), so the
                // scene can tell when it has been read
                assLineIndex = lastNpcIndex;
                StartTalking();
            }
            try { TickSentences(); } catch (Exception e) { Debug.LogWarning("[ConversationMode] Sentences: " + e.Message); sentences.Clear(); }   // v0.93.0
            subtitle.Position = new Vector2(160f - subtitle.TextWidth * 0.5f, SubtitleBottom - subtitle.TextHeight) + SubtitleStyle.ShakeOffset();   // v0.83.0 shout burst / shaky tremble
        }

        string speechText = "", actionText = "";
        static readonly System.Text.RegularExpressions.Regex ActionRx = new System.Text.RegularExpressions.Regex(@"\*([^*]+)\*");

        // v0.19.11: "*slaps you* Keep your eyes to yourself." -> action "slaps you", speech "Keep your eyes...".
        static void SplitActions(string text, out string speech, out string action)
        {
            List<string> acts = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in ActionRx.Matches(text ?? ""))
                acts.Add(m.Groups[1].Value.Trim());
            speech = ActionRx.Replace(text ?? "", " ");
            speech = System.Text.RegularExpressions.Regex.Replace(speech, @"\s{2,}", " ").Trim();
            action = string.Join(" ", acts.ToArray());
            if (action.Length > 0)
                action = "*" + action + "*";
        }

        // The action line sits right above the speech (or in its place when the NPC says nothing).
        void SyncActionLine()
        {
            if (actionLabel == null) return;
            bool show = !history && !greetingHeld && !string.IsNullOrEmpty(actionText)
                        && (subtitle.Enabled || string.IsNullOrEmpty(speechText)) && (!TalkingHidesUI || talking || offerActive);
            actionLabel.Enabled = show;
            if (!show) return;
            float bottom = string.IsNullOrEmpty(speechText) || !subtitle.Enabled ? SubtitleBottom : subtitle.Position.y - 1f;
            actionLabel.Position = new Vector2(160f - actionLabel.TextWidth * 0.5f, bottom - actionLabel.TextHeight);
        }

        void CopyToLogbook()
        {
            if (history && historySelected >= 0 && historySelected < replies.Count)
                replies.SelectIndex(historySelected);
            else if (replies.Count > 0)
                replies.SelectIndex(replies.Count - 1);
            Press(origLogbook);
        }

        // ---------------- Portrait ----------------
        void SyncPortrait()
        {
            if (portrait == null || mirror == null)
                return;
            mirror.Tex = portrait.BackgroundTexture;
            if (EdgeScan && !solidEdges && CurrentFit() != 0 && mirror.Tex != null && HasSolidEdges(mirror.Tex))
                solidEdges = true;
            // DynamicPortraits adds overlay panels (reactions) as children of the portrait panel.
            int n = 0;
            ScreenComponentCollection pcs = portrait.Components;   // v0.92.2 perf: index loop (every frame)
            for (int pi = 0; pi < pcs.Count; pi++)
            {
                Panel src = pcs[pi] as Panel;
                if (src == null || src.BackgroundTexture == null || !src.Enabled)
                    continue;
                if (n >= mirrorLayers.Count)
                {
                    LitPanel layer = new LitPanel();
                    layer.Position = Vector2.zero;
                    layer.Size = mirror.Size;
                    layer.BackgroundTextureLayout = BackgroundLayout.StretchToFill;
                    mirror.Components.Add(layer);
                    mirrorLayers.Add(layer);
                }
                mirrorLayers[n].Tex = src.BackgroundTexture;
                mirrorLayers[n].Enabled = true;
                n++;
            }
            for (int i = n; i < mirrorLayers.Count; i++)
                mirrorLayers[i].Enabled = false;
        }

        // ---------------- Restore ----------------
        public void Restore()
        {
            RestoreVanillaHotkeys();   // v0.85.3
            if (topics != null)
            {
            }
            if (mainPanel != null)
            {
                if (mirror != null)
                    mainPanel.Components.Remove(mirror);
                foreach (BaseScreenComponent c in added)
                    mainPanel.Components.Remove(c);
            }
            if (talking)
                StopTalking();
            lastSubtitle = null;
            lastSubtitleIndex = -2;
            catBackTitle = null;
            mirror = null;
            mirrorLayers.Clear();
            historyLines.Clear();
            historyCount = -1;
            historyArea = null;
            offerArea = null;
            quickArea = null; quickHeadLabel = null; quickToneLabel = null; quickButtons.Clear(); quickBuiltVersion = -1;   // v0.95.0
            offerMeta = null;
            metaShown = null;
            offerButtons.Clear();
            offerActive = false;
            history = false;
            historyWasOpen = false;
            portraitShift = 0f;
            ConversationModeMain.LookShiftPixels = 0f;
            anchoredLeft.Clear();
            anchoredRight.Clear();
            if (nameLabelRef != null)
                nameLabelRef.HorizontalAlignment = savedNameAlign;
            nameLabelRef = null;
            RestoreFonts();
            added.Clear();
            labels.Clear();
            serviceButtons.Clear();
            servicesVersion = -1;
            rows.Clear();
            topicArea = null;
            lastTopicList = null;
            lastTopicCount = -1;
            for (int i = saved.Count - 1; i >= 0; i--)
            {
                Saved s = saved[i];
                if (s.c == null) continue;
                s.c.Position = s.pos;
                s.c.Size = s.size;
                s.c.Enabled = s.enabled;
                s.c.BackgroundColor = s.backColor;
                ListBox lb = s.c as ListBox;
                if (lb != null)
                    lb.RectRestrictedRenderArea = new Rect(s.pos, s.size);
                TextLabel tl = s.c as TextLabel;
                if (tl != null)
                    tl.MaxWidth = (int)s.size.x;
            }
            saved.Clear();
            mainPanel = null;
        }

        // ---------------- Helpers ----------------
        T F<T>(string name) where T : class
        {
            return Reflect.Field<T>(window, name);
        }

        void Save(BaseScreenComponent c)
        {
            saved.Add(new Saved { c = c, pos = c.Position, size = c.Size, enabled = c.Enabled, backColor = c.BackgroundColor });
        }

        void Move(BaseScreenComponent c, Vector2 pos, Vector2? size)
        {
            Save(c);
            c.Position = pos;
            if (size.HasValue)
                c.Size = size.Value;
        }

        void MoveList(ListBox lb, Vector2 pos, Vector2 size)
        {
            Move(lb, pos, size);
            lb.RectRestrictedRenderArea = new Rect(pos, size);
        }

        void Hide(BaseScreenComponent c)
        {
            if (c == null) return;
            Save(c);
            c.Enabled = false;
        }

        Button Park(string field)
        {
            Button b = F<Button>(field);
            Move(b, new Vector2(-1000, -1000), null);
            return b;
        }

        static void Press(Button b)
        {
            if (b != null)
                b.TriggerMouseClick();
        }

        void Add(BaseScreenComponent c)
        {
            mainPanel.Components.Add(c);
            added.Add(c);
        }

        TextLabel Label(string text, Vector2 pos, Color color)
        {
            TextLabel l = new TextLabel();
            l.Text = Txt.Clean(text);
            l.Position = pos;
            l.TextColor = color;
            l.ShadowPosition = new Vector2(1, 1);
            l.ShadowColor = new Color(0, 0, 0, 0.8f);
            Add(l);
            return l;
        }

        // v0.18.1: the game's button click sound (SoundClips.ButtonClick) on the mod's own clickable text and buttons.
        // Debounced so a vanilla/AD handler that also clicks in the same moment doesn't double it.
        static float lastClick = -1f;
        public static void UiClick()
        {
            if (Time.realtimeSinceStartup - lastClick < 0.08f) return;
            lastClick = Time.realtimeSinceStartup;
            try { DaggerfallUI.Instance.PlayOneShot(DaggerfallWorkshop.SoundClips.ButtonClick); } catch { }
        }

        readonly Dictionary<Button, Action> buttonActs = new Dictionary<Button, Action>();   // v0.43.2: menu rows reuse them
        Button OwnButton(string text, float x, float y, float w, Action onClick)
        {
            Button b = new Button();
            b.Position = new Vector2(x, y);
            b.Size = new Vector2(w, RowH);
            b.BackgroundColor = Color.clear;
            b.OnMouseClick += (s, p) => { UiClick(); onClick(); };
            buttonActs[b] = onClick;
            TextLabel l = new TextLabel();
            l.Text = Txt.Clean(text);
            l.Position = new Vector2(0, 1);
            l.ShadowPosition = new Vector2(1, 1);
            l.ShadowColor = new Color(0, 0, 0, 0.8f);
            l.TextColor = ColNormal;
            b.Components.Add(l);
            if (w <= 0)
                b.Size = new Vector2(l.TextWidth + 2, RowH);
            labels[b] = l;
            Add(b);
            return b;
        }

        void Paint(Button b, bool selected)
        {
            TextLabel l;
            if (b == null || !labels.TryGetValue(b, out l))
                return;
            if (Over(b))
                l.TextColor = ColHover;
            else
                l.TextColor = selected ? ColSelected : ColNormal;
        }
    }

    // Reflection that reads the most-derived declaration of a field. Advanced Dialogue redeclares every
    // protected field of DaggerfallTalkWindow, so the base declaration holds a dead copy.
    public static class Reflect
    {
        // v0.21.3: cached per type, then per name (no key string built on every call: this runs several times a frame).
        static readonly Dictionary<Type, Dictionary<string, FieldInfo>> cache = new Dictionary<Type, Dictionary<string, FieldInfo>>();
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static FieldInfo Find(Type rt, string name)
        {
            Dictionary<string, FieldInfo> byName;
            if (!cache.TryGetValue(rt, out byName))
            {
                byName = new Dictionary<string, FieldInfo>();
                cache[rt] = byName;
            }
            FieldInfo fi;
            if (byName.TryGetValue(name, out fi))
                return fi;
            for (Type t = rt; t != null && fi == null; t = t.BaseType)
            {
                fi = t.GetField(name, Flags);
                if (t == typeof(DaggerfallTalkWindow))
                    break;
            }
            byName[name] = fi;
            return fi;
        }

        public static T Field<T>(object obj, string name) where T : class
        {
            FieldInfo fi = Find(obj.GetType(), name);
            return fi != null ? fi.GetValue(obj) as T : null;
        }

        public static string Value(object obj, string name)
        {
            FieldInfo fi = Find(obj.GetType(), name);
            if (fi == null) return null;
            object v = fi.GetValue(obj);
            if (v == null) return null;
            if (!(v is Enum)) return v.ToString();
            // v0.60.9 (audit): enum names cached (Enum.ToString is slow in Mono and runs ~10x a frame)
            string n;
            if (!enumNames.TryGetValue(v, out n)) { n = v.ToString(); if (enumNames.Count < 512) enumNames[v] = n; }
            return n;
        }
        static readonly Dictionary<object, string> enumNames = new Dictionary<object, string>();
        static readonly Dictionary<Type, Dictionary<string, MethodInfo>> methods = new Dictionary<Type, Dictionary<string, MethodInfo>>();
        static MethodInfo FindMethod(Type rt, string method)
        {
            Dictionary<string, MethodInfo> byName;
            if (!methods.TryGetValue(rt, out byName)) methods[rt] = byName = new Dictionary<string, MethodInfo>();
            MethodInfo mi;
            if (byName.TryGetValue(method, out mi)) return mi;
            for (Type t = rt; t != null && mi == null; t = t.BaseType) mi = t.GetMethod(method, Flags);
            byName[method] = mi;
            return mi;
        }

        public static bool DerivedDeclares(Type rt, string name)
        {
            for (Type t = rt; t != null && t != typeof(DaggerfallTalkWindow); t = t.BaseType)
                if (t.GetField(name, Flags) != null)
                    return true;
            return false;
        }

        public static bool HasMethod(object obj, string method)
        {
            return FindMethod(obj.GetType(), method) != null;   // v0.60.9: cached
        }

        public static object Invoke(object obj, string method, params object[] args)
        {
            MethodInfo mi = FindMethod(obj.GetType(), method);
            return mi != null ? mi.Invoke(obj, args) : null;
        }
    }

    // v0.23.7 (user: "You're" showed as "You?re"): Daggerfall's fonts have no typographic quotes/dashes, so
    // missing glyphs drew as '?'. Every text the conversation shows goes through Clean (AD, vanilla, our lines).
    public static class Txt
    {
        // v0.24.4 (user): text in the conversation UI is never all caps (DFU's service labels, some mod topics
        // and popup texts are). An all-caps string becomes sentence case; mixed-case text is left alone.
        public static string NoCaps(string s)
        {
            int upper = 0;
            foreach (char c in s)
            {
                if (char.IsLower(c)) return s;
                if (char.IsUpper(c)) upper++;
            }
            if (upper < 2) return s;
            char[] a = s.ToLowerInvariant().ToCharArray();
            bool start = true;
            for (int i = 0; i < a.Length; i++)
            {
                char c = a[i];
                if (char.IsLetter(c))
                {
                    bool word = (i == 0 || !char.IsLetter(a[i - 1])) && (i + 1 >= a.Length || !char.IsLetter(a[i + 1]));
                    if (start || (c == 'i' && word)) a[i] = char.ToUpperInvariant(c);
                    start = false;
                }
                else if (c == '.' || c == '!' || c == '?' || c == '\n')
                    start = true;
            }
            return new string(a);
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = NoCaps(s);
            bool any = false;
            foreach (char c in s) if (c > 126) { any = true; break; }
            if (!any) return s;
            var b = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\u2018': case '\u2019': case '\u201A': case '\u201B': case '\u2032': case '\u00B4': case '\u0060': b.Append('\''); break;
                    case '\u201C': case '\u201D': case '\u201E': case '\u201F': case '\u2033': case '\u00AB': case '\u00BB': b.Append('"'); break;
                    case '\u2013': case '\u2014': case '\u2015': case '\u2212': b.Append('-'); break;
                    case '\u2026': b.Append("..."); break;
                    case '\u00A0': case '\u2009': case '\u200A': case '\u2002': case '\u2003': b.Append(' '); break;
                    case '\u200B': case '\uFEFF': break;
                    default: b.Append(c); break;
                }
            }
            return b.ToString();
        }
    }
}
