// Conversation Mode for Daggerfall Unity 1.1.1
// Oblivion-style talk: camera zooms toward the NPC, the NPC's world sprite is hidden,
// and the talk window becomes a see-through overlay.
//
// Compatibility design: this mod never registers its own Talk window. It watches the UI stack
// and works on whatever DaggerfallTalkWindow is open (vanilla, Advanced Dialogue's ADTalkWindow,
// or any other subclass). Everything it changes is restored when the conversation ends.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using DaggerfallWorkshop;
using DaggerfallWorkshop.Game;
using DaggerfallWorkshop.Game.UserInterface;
using DaggerfallWorkshop.Game.UserInterfaceWindows;
using DaggerfallWorkshop.Game.Utility.ModSupport;
using DaggerfallWorkshop.Game.Utility.ModSupport.ModSettings;

namespace ConversationMode
{
    public partial class ConversationModeMain : MonoBehaviour
    {
        const string LogTag = "[ConversationMode] ";
        const float SwapStart = 0.8f;   // fraction of the zoom before the sprite/portrait cross-fade starts
        public const string PortraitTag = "DynamicPortraitTarget";

        static Mod mod;
        public static ConversationModeMain Instance { get; private set; }

        // ---------------- Settings ----------------
        // Mode: 0 = Cinematic, 1 = Off (vanilla behaviour)
        int mode = 0;
        bool zoomEnabled = true;
        float zoomFactor = 0.6f;     // target FOV = original FOV * zoomFactor
        float zoomTime = 0.35f;      // seconds, unscaled
        bool hideNpcSprite = true;
        float maxHideDistance = 12f; // metres; never hide an NPC farther than this
        bool hideHud = true;
        bool skinEnabled = true;
        float windowOpacity = 0.55f; // alpha multiplier for the window art
        float backdropAlpha = 0.15f; // black tint behind the window art
        bool hideShadowedLayer = true;
        bool absorbServices = true;    // v0.44.0: General > ServicesInDialogue (was AbsorbServices, parked off in v0.39.6; new key so the new default applies)
        bool absorbNpcMenus = false;  // v0.34.0: other mods' NPC menus (list pickers, button popups, boxes) become rows  // service popups (tavern, guild, shop) become rows in the conversation
        bool alwaysTalk = true;      // NPCs who refuse to talk still open the window and brush you off
        bool oneClickAsk = true;
        bool portraitLighting = true;   // tint the portrait with the light at the NPC's spot
        float lightingStrength = 0.85f;
        bool talkingHidesUi = true;   // hide the dialogue UI while the NPC 'speaks' a new line
        int talkingTime = 1;   // v0.19.11 Window > TalkingTime
        int layoutMode = 0;          // always the redesign (v0.20.2: the Layout setting was removed, user: vanilla window never supported)
        bool debugLog = false;   // General > TesterLog. v0.48.4 (user: it lags the game): OFF by default and in presets; turn on only for a diagnostic build
        public bool DebugLogOn { get { return debugLog; } }
        // v0.77.9-0.99.56 (user rule 2026-12-20 03:11): log lines that carry hidden values (chances, rolls, opinion numbers) only with the tester log
        internal static bool HiddenLog { get { return Instance != null && Instance.debugLog; } }

        // ---------------- Runtime state ----------------
        DaggerfallTalkWindow activeWindow;
        public DaggerfallTalkWindow ActiveTalkWindow { get { return activeWindow; } }
        Camera zoomCamera;
        float originalFov;
        bool haveOriginalFov;
        float fovFrom, fovTo, fovT = 1f;
        bool restoringFov;
        float focusBlendFrom, focusBlendTo;

        readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        bool hudDisabledByUs;
        readonly List<BaseScreenComponent> hiddenBackdrops = new List<BaseScreenComponent>();

        readonly HashSet<Type> loggedTypes = new HashSet<Type>();
        readonly Dictionary<DaggerfallTalkWindow, SkinRecord> skins = new Dictionary<DaggerfallTalkWindow, SkinRecord>();

        class SkinRecord
        {
            public bool done;
            public bool failed;
            public int attempts;
            public Panel mainPanel;
            public Texture2D originalBackground;
            public Texture2D skinnedBackground;
            public Color originalBackColor;
            public readonly List<KeyValuePair<Texture2D, Color32[]>> editedTextures = new List<KeyValuePair<Texture2D, Color32[]>>();
            public readonly List<BaseScreenComponent> disabledComponents = new List<BaseScreenComponent>();
            public ConversationLayout layout;
        }

        // Texture fields that hold the per-window button art (sampled from the background at Setup).
        static readonly string[] ButtonTextureFields =
        {
            "textureTellMeAboutGrayedOut", "textureWhereIsGrayedOut",
            "textureTellMeAboutHighlighted", "textureWhereIsHighlighted",
            "textureCategoryLocationGrayedOut", "textureCategoryPersonGrayedOut",
            "textureCategoryThingGrayedOut", "textureCategoryWorkGrayedOut",
            "textureCategoryLocationHighlighted", "textureCategoryPersonHighlighted",
            "textureCategoryThingHighlighted", "textureCategoryWorkHighlighted",
        };

        // ---------------- Mod entry ----------------
        [Invoke(StateManager.StateTypes.Start, 0)]
        public static void Init(InitParams initParams)
        {
            mod = initParams.Mod;
            MouthOverlay.mod = mod;
            VoiceClick.mod = mod;
            mod.SaveDataInterface = new ImmersiveNames();
            DaggerfallWorkshop.Game.Utility.StartGameBehaviour.OnNewGame += ImmersiveNames.OnNewGame;   // v0.67.19
            EyesUpHere.LoadLines(initParams.Mod);
            AboutTalk.LoadLines(initParams.Mod);
            ToneFeedback.LoadLines(initParams.Mod);
            GlanceChecks.LoadLines(initParams.Mod);
            IdleTalk.LoadLines(initParams.Mod);
            Prejudice.LoadLines(initParams.Mod);   // v0.66.0
            DayMood.LoadLines(initParams.Mod);     // v0.79.0 day mood asides
            Holidays.LoadLines(initParams.Mod);    // v0.88.0 holiday asides, idle, explain, greeting replies
            Web.Load(initParams.Mod);          // v0.41.0 Web.txt (groups and tables every feature reads)
            Archetypes.Load(initParams.Mod);   // v0.33.0
            Tastes.Load(initParams.Mod);       // v0.34.1
            FactionFeelings.Load(initParams.Mod);   // v0.35.2
            SocialActs.Load(initParams.Mod);        // v0.37.0
            ContextualResponses.Load(initParams.Mod);       // v0.40.0 ApologyReasons.txt
            ContextualResponses.LoadLines(initParams.Mod);  // v0.40.0 ContextLines.txt + ArchContextLines.txt
            Recognition.Load(initParams.Mod);               // v0.51.0 RecognitionLines.txt
            GuildEnvy.Load(initParams.Mod);         // v0.38.0
            LoadJoinLines(initParams.Mod);          // v0.38.3
            Retaliation.LoadTable(initParams.Mod);
            Retaliation.LoadSounds(initParams.Mod);
            GameObject go = new GameObject("ConversationMode");
            DontDestroyOnLoad(go);
            ConversationModeMain main = go.AddComponent<ConversationModeMain>();
            RefusalLines.Load(initParams.Mod);

            try
            {
                mod.LoadSettingsCallback = main.LoadSettings;
                mod.LoadSettings();
            }
            catch (Exception e)
            {
                Debug.LogWarning(LogTag + "Settings not loaded, using defaults: " + e.Message);
            }

            // v0.32.7: patched from Update after Daggerfall.Harmony's start-up wipe (see HarmonyLoader.NotBeforeFrame).
            HarmonyLoader.NotBeforeFrame = Time.frameCount + 2;

            Instance = main;
            mod.IsReady = true;
            Debug.Log(LogTag + "Initialised.");
        }

        void LoadSettings(DaggerfallWorkshop.Game.Utility.ModSupport.ModSettings.ModSettings settings, ModSettingsChange change)
        {
            mode = Get(() => settings.GetInt("General", "Mode"), mode);
            hideHud = Get(() => settings.GetBool("General", "HideHUD"), hideHud);
            debugLog = Get(() => settings.GetBool("General", "TesterLog"), debugLog);
            LogFile.SetEnabled(Get(() => settings.GetBool("General", "OwnLogFile"), LogFile.Enabled));   // v0.77.0, live
            zoomEnabled = Get(() => settings.GetBool("CameraAndZoom", "Zoom"), zoomEnabled);
            focusEnabled = Get(() => settings.GetBool("CameraAndZoom", "PortraitFocus"), focusEnabled);
            SkewEnabled = Get(() => settings.GetBool("CameraAndZoom", "SkewPortraits"), SkewEnabled);
            UpperLevelOnly = Get(() => settings.GetBool("CameraAndZoom", "UpperLevelOnly"), UpperLevelOnly);   // v0.68.10
            zoomFactor = Mathf.Clamp(Get(() => settings.GetFloat("CameraAndZoom", "ZoomFactor"), zoomFactor), 0.2f, 1f);
            zoomTime = Mathf.Max(0f, Get(() => settings.GetFloat("CameraAndZoom", "ZoomTime"), zoomTime));
            noPortraitZoom = Mathf.Clamp(Get(() => settings.GetFloat("CameraAndZoom", "NoPortraitZoom"), noPortraitZoom), 0.2f, 1f);
            hideNpcSprite = Get(() => settings.GetBool("CameraAndZoom", "HideSprite"), hideNpcSprite);
            ClickLowerEnabled = Get(() => settings.GetBool("CameraAndZoom", "ClickLower"), ClickLowerEnabled);
            maxHideDistance = Get(() => settings.GetFloat("CameraAndZoom", "MaxHideDistance"), maxHideDistance);
            skinEnabled = Get(() => settings.GetBool("TalkWindow", "SeeThrough"), skinEnabled);
            windowOpacity = Mathf.Clamp01(Get(() => settings.GetFloat("TalkWindow", "Opacity"), windowOpacity));
            backdropAlpha = Mathf.Clamp01(Get(() => settings.GetFloat("TalkWindow", "BackdropDarkness"), backdropAlpha));
            hideShadowedLayer = Get(() => settings.GetBool("Compatibility", "HideShadowedLayer"), hideShadowedLayer);
            absorbServices = Get(() => settings.GetBool("Compatibility", "ServicesInDialogue"), absorbServices);
            absorbNpcMenus = Get(() => settings.GetBool("General", "AbsorbNpcMenus"), absorbNpcMenus);
            modMenusOn = Get(() => settings.GetBool("Compatibility", "ModMenus"), modMenusOn);   // v0.99.41 other mods' NPC menus as main-menu entries (ModMenus.cs)
            alwaysTalk = Get(() => settings.GetBool("Conversation", "AlwaysTalk"), alwaysTalk);
            RefusalLines.Enabled = Get(() => settings.GetBool("Conversation", "CustomLines"), RefusalLines.Enabled);
            RefusalLines.GreetingsEnabled = RefusalLines.Enabled;   // one global switch (user)
            talkingHidesUi = Get(() => settings.GetBool("TalkWindow", "TalkingHidesUI"), talkingHidesUi);
            talkingTime = Mathf.Clamp(Get(() => settings.GetInt("TalkWindow", "TalkingTime"), talkingTime), 0, 3);
            portraitLighting = Get(() => settings.GetBool("Portraits", "PortraitLighting"), portraitLighting);
            lightingStrength = Get(() => settings.GetFloat("Portraits", "LightingStrength"), lightingStrength);
            InWorldPortrait.Enabled = Get(() => settings.GetBool("Portraits", "PortraitInWorld"), InWorldPortrait.Enabled);
            InWorldPortrait.Shadows = Get(() => settings.GetBool("Portraits", "PortraitShadows"), InWorldPortrait.Shadows);
            PrewarmEnabled = Get(() => settings.GetBool("Compatibility", "Prewarm"), PrewarmEnabled);
            TalkPatches.AbsorbMessageBoxes = Get(() => settings.GetBool("Compatibility", "PopupsInConversation"), TalkPatches.AbsorbMessageBoxes);
            ConversationLayout.MetaFeedOn = Get(() => settings.GetBool("TalkWindow", "MetaFeed"), ConversationLayout.MetaFeedOn);   // v0.42.1
            InWorldPortrait.BrightnessCap = Get(() => settings.GetFloat("Portraits", "PortraitBrightnessCap"), InWorldPortrait.BrightnessCap);
            spriteFade = Get(() => settings.GetBool("CameraAndZoom", "SpriteFade"), spriteFade);
            portraitFade = Get(() => settings.GetBool("CameraAndZoom", "PortraitFade"), portraitFade);
            spriteFadeStart = Mathf.Clamp01(Get(() => settings.GetFloat("CameraAndZoom", "SpriteFadeStart"), spriteFadeStart));
            portraitFadeStart = Mathf.Clamp01(Get(() => settings.GetFloat("CameraAndZoom", "PortraitFadeStart"), portraitFadeStart));
            ConversationLayout.ShowDisposition = Get(() => settings.GetBool("TalkWindow", "ShowDisposition"), ConversationLayout.ShowDisposition);
            NpcDisposition.Display = Get(() => settings.GetInt("TalkWindow", "DispositionDisplay"), NpcDisposition.Display);
            ConversationLayout.CategoriesLeft = Get(() => settings.GetBool("TalkWindow", "CategoriesLeft"), ConversationLayout.CategoriesLeft);
            ConversationLayout.ShortTopics = Get(() => settings.GetBool("TalkWindow", "ShortTopics"), ConversationLayout.ShortTopics);
            ConversationLayout.SmartTopics = Get(() => settings.GetBool("TalkWindow", "SmartTopicList"), ConversationLayout.SmartTopics);
            ConversationLayout.TopicRelevance = Get(() => settings.GetBool("TalkWindow", "TopicRelevance"), ConversationLayout.TopicRelevance);
            noStreetPortraits = Get(() => settings.GetBool("Portraits", "NoStreetPortraits"), noStreetPortraits);
            DpMood.Enabled = Get(() => settings.GetBool("Portraits", "DialogueMood"), DpMood.Enabled);
            Face.Enabled = Get(() => settings.GetBool("Portraits", "FaceSystem"), Face.Enabled);   // v0.87.0 face engine
            noExteriorPortraits = Get(() => settings.GetBool("Portraits", "NoExteriorPortraits"), noExteriorPortraits);
            LitPanel.ShowPortraits = Get(() => settings.GetBool("Portraits", "ShowPortrait"), LitPanel.ShowPortraits);
            slideMode = Get(() => settings.GetInt("Portraits", "SlidePortrait"), slideMode);
            LitPanel.HideSmall = Get(() => settings.GetBool("Portraits", "HideSmallPortraits"), LitPanel.HideSmall);
            ConversationLayout.EdgeScan = Get(() => settings.GetBool("Portraits", "PortraitEdgeScan"), ConversationLayout.EdgeScan);
            ConversationLayout.SolidEdgeFit = Mathf.Clamp(Get(() => settings.GetInt("Portraits", "SolidEdgeFit"), ConversationLayout.SolidEdgeFit), 0, 2);
            questsInConversation = Get(() => settings.GetBool("Compatibility", "QuestsInConversation"), questsInConversation);
            oneClickAsk = Get(() => settings.GetBool("TalkWindow", "OneClickAsk"), oneClickAsk);
            ConversationLayout.FontChoice = Get(() => settings.GetInt("General", "Font"), ConversationLayout.FontChoice);
            ConversationLayout.FontSize = Mathf.Clamp(Get(() => settings.GetFloat("General", "FontSize"), ConversationLayout.FontSize), 0.6f, 1.6f);
            Retaliation.SilentEnabled = Get(() => settings.GetBool("InteractAndConsequences", "SilentTreatment"), Retaliation.SilentEnabled);
            Retaliation.DemandEnabled = Get(() => settings.GetBool("OpinionAndSocialActs", "DemandChoice"), Retaliation.DemandEnabled);
            Recognition.Enabled = Get(() => settings.GetBool("Conversation", "Recognition"), Recognition.Enabled);
            Events.Enabled = Get(() => settings.GetBool("OpinionAndSocialActs", "EventStream"), Events.Enabled);   // v0.69.0
            PlayerTags.On = Get(() => settings.GetBool("OpinionAndSocialActs", "PlayerTags"), PlayerTags.On);   // v0.72.0
            LongMemory.Enabled = Get(() => settings.GetBool("Immersive", "LongMemory"), LongMemory.Enabled);   // v0.74.0 system 7
            Witness.Enabled = Get(() => settings.GetBool("Immersive", "WitnessReactions"), Witness.Enabled);   // v0.76.0 system 8
            AreaOpinion.Enabled = Get(() => settings.GetBool("Immersive", "AreaOpinion"), AreaOpinion.Enabled);   // v0.76.1 system 9
            DayMood.Enabled = Get(() => settings.GetBool("NpcPersonality", "DayMood"), DayMood.Enabled);   // v0.79.0 day mood
            Holidays.Enabled = Get(() => settings.GetBool("NpcPersonality", "Holidays"), Holidays.Enabled);   // v0.88.0 holidays
            CreatureVoice.Enabled = Get(() => settings.GetBool("NpcPersonality", "CreatureVoices"), CreatureVoice.Enabled);   // v0.82.0 creature voice profiles
            Peek.Enabled = Get(() => settings.GetBool("Adult", "PeekRequest"), Peek.Enabled);
            CureTalk.Enabled = Get(() => settings.GetBool("Conversation", "CureInTalk"), CureTalk.Enabled);
            LowerPose.Enabled = Get(() => settings.GetBool("Portraits", "LowerPose"), LowerPose.Enabled);   // v0.92.0 Lower portrait pose   // v0.91.0 cure disease in the talk
            Training.Enabled = Get(() => settings.GetBool("Conversation", "TrainingInTalk"), Training.Enabled);   // v0.85.0 training in the sentence path   // v0.84.0 peek request + interaction moment
            TownTalk.Enabled = Get(() => settings.GetBool("OpinionAndSocialActs", "TownGossip"), TownTalk.Enabled);   // v0.53.0
            ConversationLayout.KhajiitSpeechOn = Get(() => settings.GetBool("Conversation", "KhajiitSpeech"), ConversationLayout.KhajiitSpeechOn);   // v0.52.0
            PortraitLookOn = Get(() => settings.GetBool("PortraitLook", "PortraitLook"), PortraitLookOn);   // v0.56.0
            LookZoomSwitch = Get(() => settings.GetBool("PortraitLook", "LookZoomSwitch"), LookZoomSwitch);   // v0.56.2
            PersonalSpaceOn = Get(() => settings.GetBool("InteractAndConsequences", "PersonalSpace"), PersonalSpaceOn);   // v0.58.0
            LookZoomMax = Get(() => settings.GetFloat("PortraitLook", "LookZoomMax"), LookZoomMax);
            FlickSpeed = Get(() => settings.GetFloat("PortraitLook", "FlickSpeed"), FlickSpeed);
            FlickDistance = Get(() => settings.GetFloat("PortraitLook", "FlickDistance"), FlickDistance);
            ConversationLayout.DispFeedbackOn = Get(() => settings.GetBool("TalkWindow", "DispositionFeedback"), ConversationLayout.DispFeedbackOn);   // v0.60.5
            ConversationLayout.BoxBacks = Get(() => settings.GetBool("TalkWindow", "BoxBackgrounds"), ConversationLayout.BoxBacks);   // v0.58.9
            ConversationLayout.BoxBackAlpha = Get(() => settings.GetFloat("TalkWindow", "BoxBackgroundStrength"), ConversationLayout.BoxBackAlpha);
            ConversationLayout.ModeStripOn = Get(() => settings.GetBool("TalkWindow", "InteractionButtons"), ConversationLayout.ModeStripOn);   // v0.57.0
            // v0.85.3 (user 05:30) keyboard hotkeys
            ConversationLayout.HotkeysOn = Get(() => settings.GetBool("Hotkeys", "Enabled"), ConversationLayout.HotkeysOn);
            ConversationLayout.MenuWasd = Get(() => settings.GetBool("Hotkeys", "MenuWASD"), ConversationLayout.MenuWasd);
            ConversationLayout.MenuArrows = Get(() => settings.GetBool("Hotkeys", "MenuArrows"), ConversationLayout.MenuArrows);
            ConversationLayout.KeyTalk = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "Talk"), "F1"), KeyCode.F1);
            ConversationLayout.KeyView = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "View"), "F2"), KeyCode.F2);
            ConversationLayout.KeyInteract = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "Interact"), "F3"), KeyCode.F3);
            ConversationLayout.KeyPolite = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "Polite"), "1"), KeyCode.Alpha1);
            ConversationLayout.KeyNormal = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "Normal"), "2"), KeyCode.Alpha2);
            ConversationLayout.KeyBlunt = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "Blunt"), "3"), KeyCode.Alpha3);
            ConversationLayout.KeyConfirm = ConversationLayout.ParseKey(Get(() => settings.GetString("Hotkeys", "Confirm"), "Return"), KeyCode.Return);
            AboutTalk.Enabled = Get(() => settings.GetBool("Conversation", "AskAboutThem"), AboutTalk.Enabled);
            NpcAge.Enabled = Get(() => settings.GetBool("NpcPersonality", "AgeTag"), NpcAge.Enabled);   // v0.65.0
            Prejudice.Enabled = Get(() => settings.GetBool("NpcPersonality", "RacePrejudice"), Prejudice.Enabled);   // v0.66.0
            AskRepeat.Enabled = Get(() => settings.GetBool("Conversation", "AskRepeat"), AskRepeat.Enabled);   // v0.67.13
            NpcDisposition.SharedEnabled = Get(() => settings.GetBool("OpinionAndSocialActs", "SharedDisposition"), NpcDisposition.SharedEnabled);
            NpcDisposition.ShakeOnLoss = Get(() => settings.GetBool("OpinionAndSocialActs", "OpinionShake"), NpcDisposition.ShakeOnLoss);
            Retaliation.DodgePulseEnabled = Get(() => settings.GetBool("InteractAndConsequences", "DodgePulse"), Retaliation.DodgePulseEnabled);
            AboutTalk.ShowKnown = Get(() => settings.GetBool("Conversation", "ShowKnownInfo"), AboutTalk.ShowKnown);
            TypedLabel.TypingOn = Get(() => settings.GetBool("TextAndSubtitles", "TypedSpeech"), TypedLabel.TypingOn);
            ConversationLayout.OneSentence = Get(() => settings.GetBool("TextAndSubtitles", "OneSentencePerMessage"), ConversationLayout.OneSentence);   // v0.93.0
            // v0.83.0 tone-styled subtitles
            SubtitleStyle.On = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleStyles"), SubtitleStyle.On);
            SubtitleStyle.CapsOn = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleCaps"), SubtitleStyle.CapsOn);
            SubtitleStyle.SizeOn = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleSize"), SubtitleStyle.SizeOn);
            SubtitleStyle.GreyOn = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleWhisperGrey"), SubtitleStyle.GreyOn);
            SubtitleStyle.ShakeOn = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleShake"), SubtitleStyle.ShakeOn);
            SubtitleStyle.VoiceOn = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleVoice"), SubtitleStyle.VoiceOn);
            SubtitleStyle.LeanOn = Get(() => settings.GetBool("TextAndSubtitles", "SubtitleWhisperLean"), SubtitleStyle.LeanOn);
            MouthOverlay.Enabled = Get(() => settings.GetBool("TextAndSubtitles", "LipSync"), MouthOverlay.Enabled);
            VoiceClick.Mode = Mathf.Clamp(Get(() => settings.GetInt("General", "Voice"), VoiceClick.Mode), 0, 2);   // v0.45.0: Off / Generic / Race specific
            VoiceClick.Enabled = VoiceClick.Mode > 0;
            RaceBarks.Nya = Get(() => settings.GetBool("General", "NyaVoices"), RaceBarks.Nya);   // v0.48.3
            VoiceClick.Volume = Get(() => settings.GetFloat("General", "VoiceVolume"), VoiceClick.Volume);
            SoundStyle.SD = Get(() => settings.GetInt("General", "SoundStyle"), SoundStyle.SD ? 0 : 1) == 0;   // v0.99.9 (user go 12-23 02:03, sound toggle thread): 0 = SD (90s), 1 = HD
            TypedLabel.Speed = Mathf.Clamp(Get(() => settings.GetFloat("TextAndSubtitles", "TypingSpeed"), TypedLabel.Speed), 0.5f, 2.5f);
            Social.Enabled = Get(() => settings.GetBool("General", "ImmersiveMode"), Social.Enabled);
            ImmersiveNames.HideNames = Get(() => settings.GetBool("Conversation", "HideNames"), ImmersiveNames.HideNames);
            EyesUpHere.Enabled = Get(() => settings.GetBool("InteractAndConsequences", "EyesUpHere"), EyesUpHere.Enabled);
            ContextualResponses.Enabled = Get(() => settings.GetBool("Immersive", "ContextualResponses"), ContextualResponses.Enabled);
            ContextualResponses.Enabled = Get(() => settings.GetBool("OpinionAndSocialActs", "SecondChances"), ContextualResponses.Enabled);   // v0.50.4 (user): the feature is called "Second chances"; old key still read
            ThreatFistsOn = Get(() => settings.GetBool("OpinionAndSocialActs", "ThreatFists"), ThreatFistsOn);   // v0.94.0
            ConversationLayout.QuickPanel = Get(() => settings.GetBool("OpinionAndSocialActs", "QuickReplies"), ConversationLayout.QuickPanel);   // v0.95.0
            ConversationLayout.QuickTimeScale = Get(() => settings.GetFloat("OpinionAndSocialActs", "QuickReplyTime"), ConversationLayout.QuickTimeScale);   // v0.95.0
            ConversationLayout.HandSize = Mathf.Clamp(Get(() => settings.GetFloat("InteractAndConsequences", "HandSize"), ConversationLayout.HandSize), 0.5f, 4f);   // v0.97.6
            MinigameBanterOn = Get(() => settings.GetBool("Adult", "MinigameBanter"), MinigameBanterOn);   // v0.96.0
            CustomMusicOn = Get(() => settings.GetBool("General", "CustomMusic"), CustomMusicOn);   // v0.99.44 (user 12-23): the mod's own music (minigames, A.S.S. scenes)
            SoundStyle.MusicSD = Get(() => settings.GetInt("General", "MusicStyle"), SoundStyle.MusicSD ? 0 : 1) == 0;   // v0.99.44: 0 = SD, 1 = HD (default)
            InteractEnabled = Get(() => settings.GetBool("InteractAndConsequences", "InteractMode"), InteractEnabled);   // v0.63.0
            TouchEnabled = Get(() => settings.GetBool("InteractAndConsequences", "Touch"), TouchEnabled);   // v0.99.5 touch Phase 1
            DoubleDownOn = Get(() => settings.GetBool("InteractAndConsequences", "DoubleDown"), DoubleDownOn);   // v0.99.22 double down
            TouchInviteOn = Get(() => settings.GetBool("InteractAndConsequences", "TouchInvites"), TouchInviteOn);   // v0.99.27 touch invites
            Ass.Enabled = Get(() => settings.GetBool("Adult", "ASS"), Ass.Enabled);   // v0.99.38 A.S.S. scenes
            ServiceComments = Get(() => settings.GetBool("Conversation", "ServiceComments"), ServiceComments);   // v0.62.0
            Retaliation.Enabled = Get(() => settings.GetBool("InteractAndConsequences", "Retaliation"), Retaliation.Enabled);
            Retaliation.DismissEnabled = Get(() => settings.GetBool("InteractAndConsequences", "Dismiss"), Retaliation.DismissEnabled);
            Retaliation.MaxRuthless = Mathf.Clamp(Get(() => settings.GetInt("InteractAndConsequences", "MaxRuthlessness"), Retaliation.MaxRuthless), 0, 3);
            Retaliation.Deadly = Get(() => settings.GetBool("InteractAndConsequences", "DeadlyRetaliation"), Retaliation.Deadly);
            Retaliation.TempleMode = Mathf.Clamp(Get(() => settings.GetInt("InteractAndConsequences", "TempleBehaviour"), Retaliation.TempleMode), 0, 1);
            Retaliation.HitStyle = Mathf.Clamp(Get(() => settings.GetInt("InteractAndConsequences", "HitStyle"), Retaliation.HitStyle), 0, 2);
            ToneFeedback.Mode = Mathf.Clamp(Get(() => settings.GetInt("OpinionAndSocialActs", "SkillFeedback"), ToneFeedback.Mode), 0, 2);
            GlanceChecks.Enabled = Get(() => settings.GetBool("NpcPersonality", "GlanceChecks"), GlanceChecks.Enabled);
            GlanceChecks.IntelligenceGate = Get(() => settings.GetBool("NpcPersonality", "IntelligenceGate"), GlanceChecks.IntelligenceGate);
            GlanceChecks.RaceAffinity = Get(() => settings.GetBool("NpcPersonality", "RaceAffinity"), GlanceChecks.RaceAffinity);
            IdleTalk.Enabled = Get(() => settings.GetBool("Conversation", "IdleComments"), IdleTalk.Enabled);
            Archetypes.Enabled = Get(() => settings.GetBool("NpcPersonality", "Archetypes"), Archetypes.Enabled);
            Tastes.Enabled = Get(() => settings.GetBool("NpcPersonality", "TasteRemarks"), Tastes.Enabled);
            GuildKnowledge.Enabled = Get(() => settings.GetBool("NpcPersonality", "GuildSecrecy"), GuildKnowledge.Enabled);
            FactionFeelings.Enabled = Get(() => settings.GetBool("NpcPersonality", "FactionFeelings"), FactionFeelings.Enabled);
            GuildEnvy.Enabled = Get(() => settings.GetBool("NpcPersonality", "GuildEnvy"), GuildEnvy.Enabled);
            SocialActs.BribeOn = Get(() => settings.GetBool("OpinionAndSocialActs", "Bribe"), SocialActs.BribeOn);
            SocialActs.IntimidateOn = Get(() => settings.GetBool("OpinionAndSocialActs", "Intimidate"), SocialActs.IntimidateOn);
            IdleTalk.Delay = Mathf.Clamp(Get(() => settings.GetFloat("Conversation", "IdleDelay"), IdleTalk.Delay), 5f, 120f);
            IdleTalk.StageGap = Mathf.Clamp(Get(() => settings.GetFloat("Conversation", "IdleStageGap"), IdleTalk.StageGap), 5f, 120f);
            EyesUpHere.LewdLines = Get(() => settings.GetBool("Adult", "LewdLines"), EyesUpHere.LewdLines);

            // Turned on from the in-game settings window: patch now (turning it off is handled by the patch itself).
            if ((alwaysTalk || RefusalLines.Enabled || RefusalLines.GreetingsEnabled || Social.Enabled) && Instance != null)
                HarmonyLoader.ApplyPatches();

            // Skins are rebuilt with the new values on the next conversation.
            RestoreAllSkins();
            Log("Settings loaded: mode={0} zoom={1}x{2} opacity={3}", mode, zoomEnabled, zoomFactor, windowOpacity);
        }

        static T Get<T>(Func<T> getter, T fallback)
        {
            try { return getter(); }
            catch { return fallback; }
        }

        // ---------------- Main loop ----------------
        // LateUpdate: the talk window's lazy Setup() runs in DaggerfallUI.Update, and the UI is drawn
        // in OnGUI, so changes made here are in place before the first frame is drawn.
        void LateUpdate()
        {
            try { CreatureVoice.TickTail(); } catch { }   // v0.86.7: creature voice reverb/echo ring out after the talk
            try { Retaliation.TickCasts(); } catch { }   // v0.86.7: a spell reaction lands after its cast delay
            try { TickExitSettle(); } catch { }   // v0.86.8: held-back work after the zoom-out
            try { Face.Tick(); } catch { }   // v0.87.0 face engine: timed faces end, the inner feel settles
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                // v0.60.9 (audit): an error while a talk opens used to end it, push the quest box back and reopen it the
                // next frame, every frame (looks like a freeze). Now: log (rate-limited), end only a real conversation,
                // and never reopen the window that failed while it stays on the stack.
                tickErrors++;
                // v0.60.14: tester freeze #5 ended right after an exception left the layout refresh; name it in the trace first.
                try { FreezeWatch.Step("ERROR caught: " + e.GetType().Name + ": " + e.Message + " | " + (e.StackTrace ?? "").Replace("\n", " | ")); } catch { }
                if (tickErrors <= 3 || tickErrors % 200 == 0)
                    Debug.LogError(LogTag + "Error, restoring everything (#" + tickErrors + "): " + e);
                FreezeWatch.Step("error logged, ending the talk");
                if (activeWindow != null)
                {
                    failedWindow = activeWindow;
                    try { EndConversation(); } catch (Exception e2) { Debug.LogError(LogTag + "Error while restoring: " + e2.Message); activeWindow = null; }
                }
            }
        }

        // v0.22.6 (user: lag spikes on open/close): every slow frame in the first seconds after a conversation
        // opens or closes is logged with what the mod spent in it, to find the cause.
        float hitchWatchUntil = -1f, hitchFrom;
        string hitchWhat;
        static readonly System.Diagnostics.Stopwatch tickWatch = new System.Diagnostics.Stopwatch();
        static string lastSteps;

        void WatchHitches(string what)
        {
            // v0.53.1 (user: smooth, no lag): always watched, without the tester log. It only writes a line when a frame
            // in the 3 s after opening/closing a talk is slow (over 70 ms, or the mod itself over 15 ms), so it costs nothing
            // otherwise and the next Player.log shows where open/close time goes.
            hitchWhat = what;
            hitchFrom = Time.realtimeSinceStartup;
            hitchWatchUntil = hitchFrom + 3f;
        }

        void CheckHitch(double tickMs)
        {
            if (hitchWatchUntil < 0f) return;
            if (Time.realtimeSinceStartup > hitchWatchUntil) { hitchWatchUntil = -1f; return; }
            float dt = Time.unscaledDeltaTime * 1000f;
            if (dt > 70f || tickMs > 15.0)
                Debug.Log(string.Format(LogTag + "Slow frame {0:0} ms ({1} +{2:0.00} s), Conversation Mode used {3:0.0} ms{4}.",
                    dt, hitchWhat, Time.realtimeSinceStartup - hitchFrom, tickMs, lastSteps != null ? " [" + lastSteps + "]" : ""));
            lastSteps = null;
        }

        static void Step(System.Diagnostics.Stopwatch sw, ref string steps, string name)
        {
            double ms = sw.Elapsed.TotalMilliseconds;
            // v0.32.4: breadcrumbs for freeze reports (the last line in Player.log shows where it stopped)
            if (Instance != null && Instance.debugLog) Debug.Log("[ConversationMode] [Test] open step done: " + name);
            FreezeWatch.Step("open step after " + name);
            if (ms > 2.0) steps = (steps == null ? "" : steps + ", ") + name + " " + ms.ToString("0.0");
            sw.Reset(); sw.Start();
        }

        void Tick()
        {
            tickWatch.Reset(); tickWatch.Start();
            FreezeWatch.Beat(activeWindow != null);   // v0.60.8
            FreezeWatch.Step("frame start");
            try { TickCore(); }
            finally
            {
                tickWatch.Stop();
                CheckHitch(tickWatch.Elapsed.TotalMilliseconds);
                FreezeWatch.Step("frame end (engine / other mods / UI next)");
            }
        }

        float coinCheckUntil = -1f;
        int lastGold = -1;

        void TickCore()
        {
            FreezeWatch.Step("FinishPendingRestore");
            if (npcRestorePending && (slideOutTex.Count == 0 || slideOutT >= SpriteReturnAt || Time.realtimeSinceStartup > npcRestoreDeadline))
                FinishPendingRestore();
            if (DaggerfallUI.Instance == null)
                return;
            IUserInterfaceManager ui = DaggerfallUI.UIManager;
            FreezeWatch.Step("RestorePendingHud");
            if (activeWindow == null && pendingHudRestore.Count > 0)
                RestorePendingHud(HudRestorePerFrame);
            if (ui == null)
                return;

            // v0.99.41: other mods' NPC menus (ModMenus.cs). Before the services tick: a caught menu goes under the
            // service popup / talk window of the same click.
            FreezeWatch.Step("TickModMenus");
            TickModMenus(ui);
            FreezeWatch.Step("TickServices");
            if ((absorbServices || absorbNpcMenus) && mode == 0)
                TickServices(ui);
            FreezeWatch.Step("TickQuestOffers");
            if (questsInConversation && mode == 0)
                TickQuestOffers(ui);

            if (activeWindow == null)
            {
                FreezeWatch.Step("SyncDpClickSetting");
                SyncDpClickSetting();   // DP decides Lower/Upper from the click at the next activation
                if (!HarmonyLoader.Applied && (alwaysTalk || RefusalLines.Enabled || RefusalLines.GreetingsEnabled || Social.Enabled))
                    HarmonyLoader.ApplyPatches();   // Harmony may only become available after another mod loads it
                DaggerfallTalkWindow top = ui.TopWindow as DaggerfallTalkWindow;
                if (failedWindow != null && !ui.ContainsWindow(failedWindow)) failedWindow = null;
                if (top != null && mode == 0 && top != failedWindow)
                {
                    FreezeWatch.Arm("BeginConversation");
                    BeginConversation(top);
                }
            }
            else if (!ui.ContainsWindow(activeWindow) || mode != 0)
            {
                // Watchdog: talk window closed by any path (Goodbye, Esc, death, load, exception).
                EndConversation();
            }

            if (activeWindow != null)
            {
                ImmersiveNames.ApplyToWindow(activeWindow);   // before the layout copies the name into the history
                if (!socialStarted)
                {
                    socialStarted = true;
                    if (debugLog) Debug.Log("[ConversationMode] [Test] open step done: names applied, talk start next");
                    Social.TalkStart(this);
                    TouchInviteQueue(Social.Current, "Greeting");   // v0.99.27 a greeting about their body or service
                    TesterTalkStart();
                }
                FreezeWatch.Step("TrySkin");   // v0.60.11
                if (skinEnabled)
                    TrySkin(activeWindow);
                FreezeWatch.Step("portrait swap / zoom fade");
                // Cross-fade while zooming: sprite out, portrait in.
                if (npcSwapPending)
                {
                    // Swap only in the last part of the zoom, so it reads as the NPC coming into focus.
                    float start = Mathf.Clamp(Mathf.Min(spriteFadeStart, 1f - 0.12f / swapDuration), 0f, 0.99f);   // at least ~0.12 s of fade
                    // The light is read on the first frame of the zoom, before the portrait shows;
                    // the sprite keeps its own material until its fade starts.
                    float measureAt = 0f;   // first frame: the portrait is not drawn yet, so it can't spoil the reading
                    // A per-portrait slide delay holds the slide (and the sprite fade at its end) after the talk opens.
                    bool delayed = (slideIn && Time.unscaledTime - talkOpenedAt < npcSlideDelay) || OfferSettingUp;
                    if (!delayed)
                        swapT = Mathf.Min(1f, swapT + AnimDt() / swapDuration);
                    // v0.46.6 (user: portraitless NPCs faded out and back in): while the portrait check is still deciding
                    // (missing / too small / vanilla face, up to 0.75 s) the sprite fade is held, so an NPC that ends up
                    // without a portrait never loses its sprite.
                    if (PortraitCheckPending && swapT > start) swapT = start;
                    if (swapStage < 2 && swapT >= measureAt)
                    {
                        swapT = measureAt;   // hold until the sprite's light has been read
                        if (swapStage == 0)
                        {
                            swapStage = 1;
                            StartCoroutine(MeasureLight(conversationSerial));
                        }
                    }
                    if (swapStage == 2 && swapT >= start)
                    {
                        swapStage = 3;
                        if (hideNpcSprite && LitPanel.Visible && spriteFade && !spriteHiddenEarly)
                            StartSpriteFade();
                    }
                    float k = Mathf.Clamp01((swapT - start) / (1f - start));
                    float a = k * k * (3f - 2f * k);
                    float sp = Mathf.Clamp01(swapT);
                    ConversationLayout.SlideFraction = slideIn ? 1f - sp * sp * (3f - 2f * sp) : 0f;
                    // Portrait: sliding ones are opaque; others fade in over the whole zoom. The sprite only
                    // fades out in the last part (a).
                    LitPanel.Alpha = swapStage < 2 ? 0f : slideIn ? 1f
                        : portraitFade ? PortraitFadeAlpha(sp)
                        : (swapT >= 1f ? 1f : 0f);   // no fade: the portrait appears when the zoom ends
                    SetSpriteAlpha(1f - a);
                    if (swapT >= 1f)
                    {
                        npcSwapPending = false;
                        EndSpriteFade();
                        // v0.23.14: hide first, THEN tell the social rules: a bust right at the opening starts the
                        // eyes-up pan, which brings the hidden sprite back for the move (was invisible during it).
                        if (hideNpcSprite && LitPanel.Visible)
                            HideNpc();
                        Social.PortraitShown();
                        diagAt = Time.unscaledTime + 1.0f;
                    }
                }
                KeepNpcHidden();
                HideScreenDimmers();
                if (portraitLighting && npcLightPos.HasValue && !InWorldPortrait.Ready)   // v0.21.3: in-world portraits are lit by the scene; the tint is unused there
                {
                    FreezeWatch.Step("PortraitLighting.Update");
                    PortraitLighting.Update(npcLightPos.Value, lightingStrength, lightSnap);
                    lightSnap = false;
                }
                else
                    LitPanel.Tint = Color.white;
                if (hideHud)
                    HideHudMods(false);
            }

            FreezeWatch.Step("UpdateFov");
            UpdateFov();
            if (activeWindow != null && AssRunning)
            {
                // v0.99.38 A.S.S.: a scene has the talk to itself: speech goes on (its lines are the talk's own subtitle),
                // everything else that reacts, idles, looks around or offers things waits until it ends
                FreezeWatch.Step("AssTick");
                TickSpeechQueue();
                VoiceClick.Tick();
                try { AssTick(); } catch (Exception ae) { Debug.LogWarning("[ConversationMode] A.S.S.: " + ae.Message + "\n" + ae.StackTrace); AssAbort("an error"); }
            }
            else if (activeWindow != null)
            {
                AssAfterTick();
                FreezeWatch.Step("TickEyesUp");
                TickEyesUp();
                foreach (ISocialRule sr in Social.Rules) { EyesUpHere eu = sr as EyesUpHere; if (eu != null) eu.TickOpenGrace(); }   // v0.60.6
                FreezeWatch.Step("TickRefocusWatch");
                TickRefocusWatch();
                FreezeWatch.Step("TickBustSequence");
                TickBustSequence();
                FreezeWatch.Step("TickSpeechQueue");
                TickSpeechQueue();
                FreezeWatch.Step("TickResponses");
                TickResponses();   // v0.40.0
                FreezeWatch.Step("TickIdle");
                TickIdle();
                FreezeWatch.Step("TouchInviteTick");
                TouchInviteTick();   // v0.99.27
                FreezeWatch.Step("TickDodgePulse");
                TickDodgePulse();
                FreezeWatch.Step("VoiceClick.Tick");
                VoiceClick.Tick();
                FreezeWatch.Step("TickWalkOut");
                TickWalkOut();
                FreezeWatch.Step("TickLowerCheck");
                TickLowerCheck();
                FreezeWatch.Step("TickPortraitLook");
                TickPortraitLook();   // v0.56.0
                FreezeWatch.Step("TickInteract");
                TickInteract();   // v0.63.0
                FreezeWatch.Step("Peek.TickLower");
                try { Peek.TickLower(this); } catch (Exception pe) { Debug.LogWarning("[ConversationMode] Peek lower tick: " + pe.Message); }   // v0.84.0
                try { LowerPose.Tick(Social.Current); } catch (Exception lp) { Debug.LogWarning("[ConversationMode] Lower pose tick: " + lp.Message); }   // v0.92.0
            }
            FreezeWatch.Step("Moments.Tick");
            try { if (!AssRunning) Moments.Tick(this); } catch (Exception me) { Debug.LogWarning("[ConversationMode] Moment tick: " + me.Message); }   // v0.84.0 interaction moments
            FreezeWatch.Step("TickMinigameMusic");
            try { TickMinigameMusic(); } catch (Exception mm) { Debug.LogWarning("[ConversationMode] Minigame music tick: " + mm.Message); }   // v0.99.44
            try { GameMusicMute.Tick(); } catch { }   // v0.99.45 the game's music stays muted under ours
            if (activeWindow != null) FaceFront(false);   // v0.99.55 keep it on the front frame
            else if (faceFor != null) { faceFor = null; faceAsset = null; faceUnit = null; }
            FreezeWatch.Step("UpdateLookShift");
            UpdateLookShift();
            FreezeWatch.Step("HookTransitions");
            HookTransitions();
            FreezeWatch.Step("TickPrewarm");
            TickPrewarm();
            FreezeWatch.Step("SceneCache.Tick");
            SceneCache.Tick(activeWindow != null);   // v0.77.0
            HarmonyLoader.Guard.Tick();   // v0.77.0: our patches still in place?
            if (diagAt > 0f && Time.unscaledTime >= diagAt)
            {
                diagAt = -1f;
                if (activeWindow != null && LitPanel.Visible)
                    Debug.Log(LogTag + "Portrait state: " + InWorldPortrait.DiagState() + string.Format(", panel alpha {0:0.00}", LitPanel.Alpha));
            }
            FreezeWatch.Step("TickEject");
            TickEject();
            // v0.39.1 (user: a quest bet took gold without a sound): any change to the player's gold while talking (and
            // for 2 s after, while quest lines finish) plays the coin sound. Only checked during conversations.
            if (activeWindow != null || slideOutT < 1f)
                coinCheckUntil = Time.realtimeSinceStartup + 2f;
            if (Time.realtimeSinceStartup < coinCheckUntil)
            {
                int gold = GameManager.Instance != null && GameManager.Instance.PlayerEntity != null ? GameManager.Instance.PlayerEntity.GoldPieces : -1;
                if (lastGold >= 0 && gold >= 0 && gold != lastGold) SocialActs.Coin();
                lastGold = gold;
            }
            else lastGold = -1;
            FreezeWatch.Step("Retaliation.TickArrest");
            Retaliation.TickArrest(activeWindow != null || slideOutT < 1f);
            System.Diagnostics.Stopwatch rw = System.Diagnostics.Stopwatch.StartNew();
            FreezeWatch.Step("InWorldPortrait.RenderNow");
            InWorldPortrait.RenderNow(this);
            double rms = rw.Elapsed.TotalMilliseconds;
            if (rms > 3.0) lastSteps = (lastSteps == null ? "" : lastSteps + ", ") + "portrait render " + rms.ToString("0.0");
        }

        // ---------------- Portrait lighting ----------------
        Vector3? npcLightPos;
        bool npcSwapPending;
        bool spriteHiddenEarly;   // slide-in: sprite hidden at the click, so no light reading / fade from it
        int swapStage;            // 0 zooming, 1 reading the sprite's light, 2 light read, 3 cross-fading
        int conversationSerial;
        float diagAt = -1f;   // v0.20.11: one state line per conversation, 1 s after the portrait should show
        bool transitionHooked;

        void HookTransitions()
        {
            if (transitionHooked) return;
            transitionHooked = true;
            PlayerEnterExit.OnTransitionInterior += e => { InWorldPortrait.HardReset("entered a building"); SchedulePrewarm("entered a building"); };
            PlayerEnterExit.OnTransitionExterior += e => { InWorldPortrait.HardReset("went outside"); SchedulePrewarm("went outside"); };
            PlayerEnterExit.OnTransitionDungeonInterior += e => { InWorldPortrait.HardReset("entered a dungeon"); SchedulePrewarm("entered a dungeon"); };
            PlayerEnterExit.OnTransitionDungeonExterior += e => { InWorldPortrait.HardReset("left a dungeon"); SchedulePrewarm("left a dungeon"); };
        }

        // Right before the cross-fade, the sprite is still drawn by the game's own shader, with every light,
        // shadow and post effect (Visual Overhaul etc.) applied. Read that frame back and compare it with
        // the sprite's texture: the ratio is exactly how the scene lights this NPC.
        System.Collections.IEnumerator MeasureLight(int serial)
        {
            yield return new WaitForEndOfFrame();
            if (serial != conversationSerial || activeWindow == null)
                yield break;
            if (spriteHiddenEarly)
            {
                swapStage = 2;
                yield break;
            }
            swapStage = 2;
        }

        // ---------------- Portrait slide ----------------
        float talkOpenedAt;
        bool noStreetPortraits = false;
        float noPortraitZoom = 0.4f;   // FOV fraction for NPCs shown without a portrait (1 = no zoom)
        bool noExteriorPortraits = true;   // v0.12.12: no portrait for any NPC outdoors (NPCFR does not cover exteriors yet)
        bool spriteFade = true, portraitFade = true;   // off: the sprite is swapped for the portrait at the end of the zoom
        float spriteFadeStart = SwapStart, portraitFadeStart = 0f;   // fraction of the zoom when each fade begins
        int slideMode;   // 0 per NPC (PortraitFocus "SlideIn"), 1 always, 2 never
        bool slideIn { get { return slideMode == 1 || (slideMode == 0 && npcSlideIn); } }
        readonly List<Texture2D> slideOutTex = new List<Texture2D>();
        Rect slideOutRect;
        Color slideOutTint;
        float slideOutT = 1f, slideOutDuration = 0.35f;

        float PortraitFadeAlpha(float zoom)
        {
            float st = Mathf.Min(portraitFadeStart, 1f - 0.12f / Mathf.Max(0.13f, swapDuration));
            float k = st >= 0.999f ? (zoom >= 1f ? 1f : 0f) : Mathf.Clamp01((zoom - st) / (1f - st));
            return k * k * (3f - 2f * k);
        }

        void StartSlideOut(ConversationLayout layout)
        {
            slideOutTex.Clear();
            if (!slideIn || !LitPanel.Visible || layout == null || !layout.CapturePortrait(out slideOutRect, slideOutTex) || slideOutTex.Count == 0)
                return;
            slideOutTint = LitPanel.Tint;
            slideOutT = 0f;
            slideOutDuration = zoomEnabled && zoomTime > 0.05f ? zoomTime : 0.3f;
        }

        // The talk window is gone by now, so the portrait's last frame is drawn here while it slides down.
        void OnGUI()
        {
            if (slideOutT >= 1f || slideOutTex.Count == 0 || Event.current.type != EventType.Repaint)
                return;
            slideOutT = Mathf.Min(1f, slideOutT + AnimDt() / slideOutDuration);
            if (slideOutT >= SpriteReturnAt)
                FinishPendingRestore(); // sprite comes back while the slide-out finishes
            float s = slideOutT * slideOutT * (3f - 2f * slideOutT);
            Rect r = slideOutRect;
            r.y += s * (Screen.height - r.y);
            GUI.depth = 1;
            Color old = GUI.color;
            GUI.color = new Color(slideOutTint.r, slideOutTint.g, slideOutTint.b, 1f);
            foreach (Texture2D t in slideOutTex)
                if (t != null)
                {
                    if (InWorldPortrait.Ready)
                        InWorldPortrait.Submit(t, r, t, 1f);
                    else
                        GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true);
                }
            GUI.color = old;
            if (slideOutT >= 1f)
            {
                slideOutTex.Clear();
                FinishPendingRestore();
            }
        }

        bool npcRestorePending;
        const float SpriteReturnAt = 0.7f; // share of the slide-out after which the NPC sprite shows again
        float npcRestoreDeadline;

        void FinishPendingRestore()
        {
            if (!npcRestorePending)
                return;
            npcRestorePending = false;
            RestoreNpc();
        }
        bool lightSnap;

        // Centre of the NPC's sprite (the renderers are hidden later, their bounds stay valid now).
        Vector3? FindNpcLightPosition()
        {
            TalkManager tm = TalkManager.Instance;
            if (tm == null)
                return null;
            GameObject target = null;
            if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                target = tm.StaticNPC.gameObject;
            else if (tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null)
                target = tm.MobileNPC.Asset != null ? tm.MobileNPC.Asset.gameObject : tm.MobileNPC.gameObject;
            if (target == null)
                return null;
            Renderer r = target.GetComponentInChildren<Renderer>();
            return r != null ? r.bounds.center : target.transform.position + Vector3.up;
        }

        // ---------------- Look aside (History) ----------------
        // While History is open the portrait slides right; the view pans the same distance by shifting the
        // camera's projection, so it reads as the player glancing aside rather than the NPC moving.
        public static float LookShiftPixels;

        // Where the 3D view is drawn on screen, in GUI pixels (top-left origin): the whole screen, or the
        // pillarboxed area when retro mode's aspect correction is on (DaggerfallUI.CustomScreenRect).
        public static Rect ViewRect()
        {
            if (DaggerfallUI.Instance != null && DaggerfallUI.Instance.CustomScreenRect.HasValue)
                return DaggerfallUI.Instance.CustomScreenRect.Value;
            return new Rect(0, 0, Screen.width, Screen.height);
        }

        // The main camera's aspect (retro mode renders to a 320x200 / 640x400 texture whatever the view).
        public static float CameraAspect(Rect view)
        {
            Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            if (cam != null && cam.aspect > 0.01f)
                return cam.aspect;
            return view.height > 0f ? view.width / view.height : 1f;
        }
        Camera shiftedCamera;
        bool cameraShifted;

        void UpdateLookShift()
        {
            Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            float px = activeWindow != null ? LookShiftPixels : 0f;
            float fb = focusActive ? focusBlend : 0f;
            bool look = activeWindow != null && LookTransformActive;   // v0.56.0 portrait look
            if (cam == null || (Mathf.Abs(px) < 0.5f && fb < 0.001f && !look) || Screen.width <= 0)
            {
                ClearLookShift();
                return;
            }
            if (shiftedCamera != null && shiftedCamera != cam)
                ClearLookShift();
            cam.ResetProjectionMatrix();   // picks up the current (zoomed) field of view
            Matrix4x4 pm = cam.projectionMatrix;
            Rect view = ViewRect();
            pm.m02 -= 2f * px / Mathf.Max(1f, view.width);
            if (fb > 0f)
            {
                // Aim at the portrait spot: move its projection to the screen centre.
                pm.m02 += (pm.m00 * focusTx + focusExtraM02) * fb;
                pm.m12 += (pm.m11 * focusTy + focusExtraM12) * fb;
            }
            if (look) ApplyLookTransform(ref pm);
            cam.projectionMatrix = pm;
            shiftedCamera = cam;
            cameraShifted = true;
        }

        void ClearLookShift()
        {
            if (!cameraShifted)
                return;
            if (shiftedCamera != null)
                shiftedCamera.ResetProjectionMatrix();
            shiftedCamera = null;
            cameraShifted = false;
        }

        void BeginConversation(DaggerfallTalkWindow window)
        {
            talkSerial++;   // v0.60.9: one gather of posed flats per conversation
            WatchHitches("open");
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string steps = null;
            FinishPendingRestore();
            activeWindow = window;
            ConversationLayout.ClearMeta();   // v0.58.6
            SkinRecord existing;
            if (skins.TryGetValue(window, out existing) && existing.layout != null)
                existing.layout.OnConversationStart();
            else
                ConversationLayout.ResetModeFlags();   // v0.63.5: a new talk window (other window type) must not inherit View/Interact
            if (servicePopup != null)
                OnTalkOpenedOverService();

            Type t = window.GetType();
            if (loggedTypes.Add(t))
                Debug.Log(LogTag + "Talk window type: " + t.FullName + (t == typeof(DaggerfallTalkWindow) ? " (vanilla)" : " (subclass)"));

            // Zoom starts after the push, so DynamicPortraits has already chosen its _Low variant.
            // Street NPCs (people walking around towns) can go without a portrait: the sprite stays instead.
            TalkManager tmNow = TalkManager.Instance;
            bool outdoors = GameManager.Instance != null && GameManager.Instance.PlayerEnterExit != null && !GameManager.Instance.PlayerEnterExit.IsPlayerInside;
            LitPanel.HideForThisTalk = (noStreetPortraits && tmNow != null && tmNow.CurrentNPCType == TalkManager.NPCType.Mobile)
                                       || (noExteriorPortraits && outdoors)
                                       || ModStandIn.NoPortrait(tmNow);   // v0.99.53: another mod's person nobody has a face for
            CheckPortrait(window);   // v0.19.2: missing / vanilla / non-Lower portraits
            Step(sw, ref steps, "start");
            npcSlideIn = false;
            npcSlideDelay = 0f;
            ResetLook("new conversation");   // v0.56.0: zoom resets to fit on a new conversation
            talkOpenedAt = Time.unscaledTime;
            focusAngle = 0;
            focusView = 0;
            LitPanel.SkewMap = null;
            ConversationLayout.PortraitAnchor = 0;
            ConversationLayout.AnchorCut = 0.25f;
            ConversationLayout.DynamicLeft = 0f;
            ConversationLayout.DynamicTop = 0f;
            FaceFront(true);   // v0.99.55: a turning sprite (walker, enemy, creature) shows its front frame before anything looks at it
            {
                GameObject npcGo = NpcObject();
                Vector3? c = FindNpcLightPosition();
                InWorldPortrait.Begin(npcGo, c.HasValue ? c.Value : (npcGo != null ? npcGo.transform.position + Vector3.up : Vector3.zero));
            }
            Step(sw, ref steps, "portrait");
            EnsureCameraHooks();
            if (!fadeShaderWarm && hideNpcSprite && spriteFade)   // v0.86.8: only if prewarm hasn't done it yet
            {
                double wms = -1;
                try { wms = WarmFadeShader(NpcSampleMaterial()); } catch { }
                if (DebugLogOn) Debug.Log(LogTag + "Sprite fade shader warmed at open (" + wms.ToString("0.0") + " ms), before the zoom moves.");
            }
            if (zoomEnabled)
                StartZoomIn();
            Step(sw, ref steps, "zoom");

            FreezeWatch.Step("open: light position");   // v0.93.1 (Atlas hang between zoom and hide HUD): finer breadcrumbs
            npcLightPos = FindNpcLightPosition();
            PortraitLighting.Reset();
            lightSnap = true;

            // The sprite stays until the zoom-in has finished; then it is swapped for the portrait.
            npcSwapPending = true;
            LitPanel.Alpha = 0f;
            swapT = 0f;
            swapDuration = zoomEnabled && zoomTime > 0.05f ? zoomTime : 0.3f;
            swapStage = 0;
            conversationSerial++;
            InWorldPortrait.ConversationSerial = conversationSerial;
            // Sliding portraits: the sprite goes the moment the NPC is clicked (the portrait rises in its place).
            spriteHiddenEarly = false;
            if (slideIn && hideNpcSprite && LitPanel.Visible && !PortraitCheckPending)
            {
                FreezeWatch.Step("open: hide NPC sprite");
                HideNpc();
                spriteHiddenEarly = true;
            }

            if (hideHud)
                HideHudMods(true);
            Step(sw, ref steps, "hide HUD");

            if (hideHud && DaggerfallUI.Instance.DaggerfallHUD != null && DaggerfallUI.Instance.DaggerfallHUD.Enabled)
            {
                DaggerfallUI.Instance.DaggerfallHUD.Enabled = false;
                hudDisabledByUs = true;
            }
            lastSteps = steps;
            if (debugLog) Debug.Log("[ConversationMode] [Test] open step done: begin finished");
        }

        // Other mods that darken the screen behind every UI window (UI Backdrop adds a full-screen panel
        // to the top window's ParentPanel). The conversation should show the world, so hide them while talking.
        void HideScreenDimmers()
        {
            HideScreenDimmers(activeWindow.ParentPanel);
            if (servicePopup != null)
                HideScreenDimmers(servicePopup.ParentPanel);
        }

        void HideScreenDimmers(Panel parent)
        {
            if (parent == null)
                return;
            foreach (BaseScreenComponent c in parent.Components)
            {
                if (c == null || !c.Enabled || c.Name == null)
                    continue;
                if (c.Name == "UIBackdropMod.BackdropPanel")
                {
                    c.Enabled = false;
                    if (!hiddenBackdrops.Contains(c))
                        hiddenBackdrops.Add(c);
                    Log("Hid screen dimmer '{0}'.", c.Name);
                }
            }
        }

        bool socialStarted;

        int tickErrors;
        DaggerfallTalkWindow failedWindow;

        static void Safe(Action a, string what)
        {
            FreezeWatch.Step("end of talk: " + what);   // v0.60.14
            try { a(); } catch (Exception e) { Debug.LogError(LogTag + "End of talk, " + what + " failed: " + e.Message); }
        }

        void EndConversation()
        {
            WatchHitches("close");
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string steps = null;
            Safe(TesterTalkEnd, "tester log");
            Safe(Social.TalkEnd, "social");
            Step(sw, ref steps, "social");
            socialStarted = false;
            lastLowerTags = null;
            walkOutAt = -1f;
            Safe(() => AssAbort("the talk ended"), "scene");   // v0.99.38 A.S.S.
            Safe(() => MinigameMusicClose(true), "minigame music");   // v0.99.44
            Safe(GameMusicMute.ReleaseAll, "game music");   // v0.99.45
            Safe(FlushBustSequence, "bust sequence");
            Safe(ClearSpeechQueue, "speech queue");
            Safe(() => EndDodgePulse(true), "dodge pulse");
            Safe(ResetEyesUp, "eyes up");
            Safe(EndInteractReaction, "interact reaction");   // v0.63.7: a pending punch/fist reaction still counts
            Safe(() => { ConversationLayout.FistGraceUntil = -1f; ConversationLayout l = CurrentLayout(); if (l != null) l.SetMode(0); ConversationLayout.ResetModeFlags(); }, "mode strip");   // v0.63.5 (user): always back to Talk
            Safe(() => StartSlideOut(CurrentLayout()), "slide out");
            LitPanel.SkewMap = null;
            InWorldPortrait.SkewWorld = null;
            ConversationLayout.SlideFraction = 0f;
            if (failedWindow == null) Safe(ResolveOfferOnEnd, "quest offer");   // never push windows from the error path
            foreach (BaseScreenComponent c in hiddenBackdrops)
                if (c != null) c.Enabled = true;
            hiddenBackdrops.Clear();
            activeWindow = null;
            Refused = false;
            npcSwapPending = false;
            EndSpriteFade();
            LitPanel.Alpha = 1f;
            Step(sw, ref steps, "misc");
            Safe(() => RestoreHudMods(), "HUD mods");
            Step(sw, ref steps, "restore HUD");
            // Sliding portraits: the sprite comes back only once the portrait has slid out (v0.11.20).
            if (slideOutT < 1f && slideOutTex.Count > 0)
            {
                npcRestorePending = true;
                npcRestoreDeadline = Time.realtimeSinceStartup + slideOutDuration + 1f;
            }
            else
                RestoreNpc();
            if (hudDisabledByUs)
            {
                if (DaggerfallUI.Instance != null && DaggerfallUI.Instance.DaggerfallHUD != null)
                    DaggerfallUI.Instance.DaggerfallHUD.Enabled = true;
                hudDisabledByUs = false;
            }
            StartZoomOut();
            BeginExitSettle();   // v0.86.8
            Step(sw, ref steps, "npc/zoom");
            lastSteps = steps;
        }

        // ---------------- HUD mods ----------------
        // HUD mods (minimaps, compasses, custom bars) mostly draw with Unity UI canvases or extra cameras,
        // outside DaggerfallHUD. Hide every active canvas and every on-screen overlay camera while talking.
        readonly List<Behaviour> hiddenHudBehaviours = new List<Behaviour>();
        static Type canvasType;
        static PropertyInfo canvasIsRoot;
        float nextHudScan;
        // v0.21.3: whether a component type draws with OnGUI and should be hidden, decided once per type (the scan
        // runs twice a second over every MonoBehaviour in the scene while talking).
        static readonly Dictionary<Type, bool> onGuiHide = new Dictionary<Type, bool>();

        void HideHudMods(bool log)
        {
            // Rescan a few times a second in case a mod re-enables or creates its UI.
            if (!log && Time.unscaledTime < nextHudScan)
                return;
            nextHudScan = Time.unscaledTime + 1f;   // v0.60.9 (audit): was 0.5 s (scene scans)
            if (log) FreezeWatch.Step("open: OnGUI mods");
            HideOnGuiMods(log);
            if (log) FreezeWatch.Step("open: canvas scan");

            if (canvasType == null)
                canvasType = Type.GetType("UnityEngine.Canvas, UnityEngine.UIModule");
            if (canvasType != null)
            {
                foreach (UnityEngine.Object o in FindObjectsOfType(canvasType))
                {
                    Behaviour b = o as Behaviour;
                    if (b == null || !b.enabled || !b.gameObject.activeInHierarchy)
                        continue;
                    // Only root canvases; nested ones go with their root.
                    if (canvasIsRoot == null)
                        canvasIsRoot = canvasType.GetProperty("isRootCanvas");
                    PropertyInfo isRoot = canvasIsRoot;
                    if (isRoot != null && !(bool)isRoot.GetValue(b, null))
                        continue;
                    if (log) FreezeWatch.Step("open: disable canvas " + b.gameObject.name);
                    b.enabled = false;
                    hiddenHudBehaviours.Add(b);
                    if (hidLogged.Add("canvas|" + b.gameObject.name))
                        Debug.Log(LogTag + "Hid HUD canvas '" + b.gameObject.name + "'.");
                }
            }

            Camera main = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            if (log) FreezeWatch.Step("open: overlay cameras");
            foreach (Camera cam in Camera.allCameras)
            {
                if (cam == null || cam == main || !cam.enabled || cam.targetTexture != null)
                    continue;
                // Never the engine's own cameras: in retro mode with aspect correction the camera that
                // presents the world (RetroPresentation / ViewportChanger) has a pillarboxed, partial rect,
                // and hiding it leaves the screen black behind the portrait.
                if (cam.GetComponent<DaggerfallWorkshop.Utility.RetroPresentation>() != null
                    || cam.GetComponent<DaggerfallWorkshop.Utility.ViewportChanger>() != null
                    || cam.GetComponentInParent<DaggerfallWorkshop.Utility.RetroRenderer>() != null
                    || cam.GetComponentInParent<GameManager>() != null)
                    continue;
                // An overlay camera drawing to part of the screen (minimap style), above the main view.
                Rect r = cam.rect;
                bool partial = r.width < 0.99f || r.height < 0.99f;
                if (!partial)
                    continue;
                cam.enabled = false;
                hiddenHudBehaviours.Add(cam);
                Debug.Log(LogTag + "Hid overlay camera '" + cam.gameObject.name + "'.");
            }
        }

        // Mods that draw their HUD in OnGUI (GUI.DrawTexture etc.) are drawn over or under the talk window
        // regardless of DaggerfallHUD. Disabling the component stops its OnGUI (and its Update, which is
        // harmless while the game is paused for the conversation).
        static readonly string[] OnGuiKeep = { "portrait", "dialog", "harmony", "conversation", "talk" };

        // v0.23.5 (user: lag on open): FindObjectsOfType<MonoBehaviour> over a whole town (every billboard is one)
        // ran on every open and twice a second while talking, and every hidden component was logged each time.
        // Now the scene is scanned once after each transition / load (Prewarm) and on open only when that scan is
        // missing or older than OnGuiRescan seconds; while talking only the cached list is re-checked.
        // Each component type is logged once per session.
        static readonly List<MonoBehaviour> onGuiCache = new List<MonoBehaviour>();
        static float onGuiCacheAt = -1000f;
        const float OnGuiRescan = 120f;
        static readonly HashSet<string> hidLogged = new HashSet<string>();

        public void ScanOnGuiMods()
        {
            onGuiCache.Clear();
            Assembly own = typeof(ConversationModeMain).Assembly;
            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (MonoBehaviour mb in FindObjectsOfType<MonoBehaviour>())
            {
                if (mb == null || !mb.enabled || !mb.gameObject.activeInHierarchy)
                    continue;
                Type t = mb.GetType();
                bool candidate;
                if (!onGuiHide.TryGetValue(t, out candidate))
                {
                    Assembly a0 = t.Assembly;
                    string an0 = a0.GetName().Name;
                    candidate = a0 != own
                        && !(an0 == "Assembly-CSharp" || an0 == "Assembly-CSharp-firstpass" || an0.StartsWith("Unity") || an0.StartsWith("System"))
                        && t.GetMethod("OnGUI", Any) != null;
                    onGuiHide[t] = candidate;
                }
                if (!candidate)
                    continue;
                string an = t.Assembly.GetName().Name;
                string id = (t.FullName + " " + an + " " + mb.gameObject.name).ToLowerInvariant();
                bool keep = false;
                foreach (string k in OnGuiKeep)
                    if (id.Contains(k)) { keep = true; break; }
                if (keep)
                    continue;
                onGuiCache.Add(mb);
            }
            onGuiCacheAt = Time.realtimeSinceStartup;
        }

        void HideOnGuiMods(bool opening)
        {
            if (onGuiCacheAt < 0f || (opening && Time.realtimeSinceStartup - onGuiCacheAt > OnGuiRescan))
            {
                if (opening) FreezeWatch.Step("open: OnGUI scene scan");
                ScanOnGuiMods();
            }
            TalkPatches.SuppressModGui = true;
            foreach (MonoBehaviour mb in onGuiCache)
            {
                if (mb == null || !mb.enabled || !mb.gameObject.activeInHierarchy)
                    continue;
                if (HarmonyLoader.IsGuiGated(mb.GetType()))
                    continue;   // its OnGUI is skipped while talking; nothing to disable or re-enable
                if (opening) FreezeWatch.Step("open: disable " + mb.GetType().FullName);   // runs that mod's OnDisable
                mb.enabled = false;
                hiddenHudBehaviours.Add(mb);
                Type t = mb.GetType();
                if (hidLogged.Add(t.FullName + "|" + mb.gameObject.name))
                    Debug.Log(LogTag + "Hid OnGUI mod component " + t.FullName + " (" + t.Assembly.GetName().Name + ") on '" + mb.gameObject.name + "'.");
            }
        }

        // Mod components hidden during the talk come back a few per frame: re-enabling them all at once
        // (their OnEnable, first Update and OnGUI) made the frame after the conversation hitch.
        readonly List<Behaviour> pendingHudRestore = new List<Behaviour>();
        const int HudRestorePerFrame = 2;

        void RestoreHudMods(bool now = false)
        {
            TalkPatches.SuppressModGui = false;
            pendingHudRestore.AddRange(hiddenHudBehaviours);
            hiddenHudBehaviours.Clear();
            if (now)
                RestorePendingHud(int.MaxValue);
        }

        void RestorePendingHud(int max)
        {
            int n = 0;
            while (pendingHudRestore.Count > 0 && n < max)
            {
                Behaviour b = pendingHudRestore[0];
                pendingHudRestore.RemoveAt(0);
                if (b == null)
                    continue;
                System.Diagnostics.Stopwatch rsw = System.Diagnostics.Stopwatch.StartNew();
                try { b.enabled = true; }
                catch (Exception ex) { Debug.LogWarning(LogTag + "Restoring " + b.GetType().Name + ": " + ex.Message); }
                double rms = rsw.Elapsed.TotalMilliseconds;
                if (rms > 5.0)
                    Debug.Log(string.Format(LogTag + "Re-enabling {0} on '{1}' took {2:0.0} ms.", b.GetType().FullName, b.gameObject != null ? b.gameObject.name : "?", rms));
                n++;
            }
        }

        void OnDestroy()
        {
            EndSpriteFade();
            ClearLookShift();
            RestoreHudMods(true);
            RestoreNpc();
            if (zoomCamera != null && haveOriginalFov)
                zoomCamera.fieldOfView = originalFov;
            focusBlend = 0f;
            focusActive = false;
        }

        // ---------------- Smooth entry / exit (v0.86.8, user 2026-12-21: lag when leaving, "whatever is necessary to make
        // entering and exiting feel smooth") ----------------
        // Measured in the user's CM-log (06:42-06:49): every exit hitch (76-584 ms) came 0.24-0.76 s after the close with
        // Conversation Mode itself at 0.0 ms; they were the throw-out's move to the street (exterior load) landing in the
        // middle of the zoom-out. Every window close also runs the game's own asset unload (DaggerfallGC, at most every
        // 180 s), whose spike lands in the zoom-out the same way. The first talk of a session had a 657 ms frame right after
        // the sprite-fade shader was first used (shader compile), mid zoom-in. So:
        //  - a slow frame never makes the zoom, fade or slide jump: each frame moves them by at most 1/30 s (AnimDt);
        //  - the throw-out waits for the zoom-out to finish (TickEject);
        //  - the game's asset unload asked for while the talk closes waits until the zoom-out (and a throw-out) is done;
        //  - the sprite-fade shader is warmed at prewarm, or, only if that hasn't happened yet, in the open frame before
        //    the zoom moves.
        const float MaxAnimStep = 1f / 30f;
        internal static float AnimDt() { return Mathf.Min(Time.unscaledDeltaTime, MaxAnimStep); }
        internal static bool exitSettling;
        static bool unloadDeferred;
        static float exitSettleUntil = -1f;
        internal static int DeferredUnloads;   // count, for CMTest / the self-check

        // From the DaggerfallGC.ThrottledUnloadUnusedAssets prefix: true = hold it until the exit has settled.
        internal static bool DeferUnload()
        {
            ConversationModeMain m = Instance;
            if (m == null) return false;
            bool closingTalk = false;
            try { closingTalk = m.activeWindow != null && DaggerfallUI.UIManager != null && !DaggerfallUI.UIManager.ContainsWindow(m.activeWindow); } catch { }
            if (!closingTalk && !exitSettling) return false;
            if (!unloadDeferred) DeferredUnloads++;
            unloadDeferred = true;
            if (!exitSettling) { exitSettling = true; exitSettleUntil = Time.realtimeSinceStartup + 5f; }
            return true;
        }

        void BeginExitSettle()
        {
            exitSettling = true;
            exitSettleUntil = Time.realtimeSinceStartup + 5f;   // never longer than this
        }

        // Every frame: once the zoom-out, the slide-out and any throw-out are done, run what was held back.
        void TickExitSettle()
        {
            if (!exitSettling) return;
            if (activeWindow != null) { exitSettleUntil = Time.realtimeSinceStartup + 5f; return; }   // a new talk opened: hold until it closes
            bool busy = (restoringFov && fovT < 1f) || slideOutT < 1f || ejectAt >= 0f;
            if (busy && Time.realtimeSinceStartup < exitSettleUntil) return;
            exitSettling = false;
            exitSettleUntil = -1f;
            if (unloadDeferred)
            {
                unloadDeferred = false;
                try { DaggerfallWorkshop.DaggerfallGC.ThrottledUnloadUnusedAssets(); } catch { }
                if (DebugLogOn) Debug.Log(LogTag + "Exit settled: the game's asset unload runs now.");
            }
        }

        // Self-check: the animation step cap and the settle state machine.
        public static string SmoothTestRun()
        {
            if (MaxAnimStep <= 0f || MaxAnimStep > 0.05f) return "animation step cap " + MaxAnimStep;
            if (AnimDt() > MaxAnimStep + 0.0001f) return "AnimDt above the cap";
            if (Instance == null) return "ok";
            if (exitSettling) return "ok";   // a real exit is settling; don't disturb it
            if (Instance.activeWindow == null && DeferUnload()) { exitSettling = false; unloadDeferred = false; return "unload deferred with no talk closing"; }
            return "ok";
        }

        // ---------------- v0.99.55/56: every turning sprite faces the player ----------------
        // User 12-24 03:21: "for 360 characters ... make sure that they will use the "idle" sprite where they are facing the
        // player the second they are clicked and then after forced into that sprite, then the CM zoom in can happen".
        // 03:25: "it has to be true for all NPC type sprites like them" / "some mods add the ability to talk to enemies as well".
        // Two kinds of sprite turn with the view, and every mod's version is built on one of the game's two base parts:
        //  - walking people (MobilePersonAsset: 8 directions while walking, one front idle frame). Their idle frame only
        //    shows under the game's own rule (player still, weapon away, close, no enemies). CM sets IsIdle and redraws now.
        //  - enemies and creatures (MobileUnit: 5 drawn directions, mirrored to 8, chosen from the angle between the
        //    camera and the body's facing). CM turns the body (the unit's parent) to the camera, puts it in its Idle state
        //    and redraws now.
        // The part is looked up on the talk partner's object, whatever opened the talk (the game, ModStandIn, another
        // mod's talk on an enemy), so a mod NPC with a walking or enemy sprite is covered as well. It is held while the talk
        // runs (the camera moves during the zoom); after the talk the game's own movement takes over again.
        // Not covered: a mod that draws its own turning sprite without either base part (none known).
        MobilePersonAsset faceAsset;
        MobileUnit faceUnit;
        GameObject faceFor;                      // the talk partner the two above were found on
        static readonly Dictionary<Type, System.Reflection.MethodInfo> faceRedraw = new Dictionary<Type, System.Reflection.MethodInfo>();

        static void FaceRedraw(object part)
        {
            Type t = part.GetType();
            System.Reflection.MethodInfo m;
            if (!faceRedraw.TryGetValue(t, out m))
            {
                for (Type u = t; u != null && m == null; u = u.BaseType)
                    m = u.GetMethod("UpdateOrientation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                faceRedraw[t] = m;
            }
            if (m != null) m.Invoke(part, null);
        }

        void FaceFront(bool now)
        {
            try
            {
                if (now || faceFor == null)
                {
                    GameObject go = NpcObject();
                    if (go == null) { faceFor = null; faceAsset = null; faceUnit = null; return; }
                    if (now || go != faceFor)
                    {
                        faceFor = go;
                        TalkManager tm = TalkManager.Instance;
                        faceAsset = tm != null && tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null ? tm.MobileNPC.Asset : null;
                        if (faceAsset == null) faceAsset = go.GetComponentInChildren<MobilePersonAsset>();
                        if (faceAsset == null) faceAsset = go.GetComponentInParent<MobilePersonAsset>();
                        faceUnit = null;
                        if (faceAsset == null)
                        {
                            DaggerfallWorkshop.Game.Entity.DaggerfallEntityBehaviour eb = go.GetComponentInParent<DaggerfallWorkshop.Game.Entity.DaggerfallEntityBehaviour>();
                            if (eb != null) faceUnit = eb.GetComponentInChildren<MobileUnit>();
                            if (faceUnit == null) faceUnit = go.GetComponentInChildren<MobileUnit>();
                            if (faceUnit == null) faceUnit = go.GetComponentInParent<MobileUnit>();
                        }
                    }
                }
                if (faceAsset != null)
                {
                    bool was = faceAsset.IsIdle;
                    if (!was) faceAsset.IsIdle = true;
                    if (now)
                    {
                        FaceRedraw(faceAsset);
                        if (DebugLogOn) Debug.Log(LogTag + "Walking sprite turned to its front idle frame" + (was ? " (was idle already)" : "") + " (" + faceAsset.GetType().Name + ").");
                    }
                }
                else if (faceUnit != null)
                {
                    Transform body = faceUnit.transform.parent;
                    Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
                    if (body == null || cam == null) return;
                    Vector3 d = cam.transform.position - body.position;
                    d.y = 0;
                    bool turned = false;
                    if (d.sqrMagnitude > 0.0001f && Vector3.Angle(new Vector3(body.forward.x, 0, body.forward.z), d) > 1f)
                    {
                        body.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
                        turned = true;
                    }
                    MobileStates st = faceUnit.EnemyState;
                    if (st != MobileStates.Idle && !faceUnit.IsPlayingOneShot()) faceUnit.ChangeEnemyState(MobileStates.Idle);
                    if (now || turned) FaceRedraw(faceUnit);
                    if (now && DebugLogOn) Debug.Log(LogTag + "Enemy/creature sprite turned to face the player (was " + st + ", " + faceUnit.GetType().Name + ").");
                }
            }
            catch (Exception e) { Debug.LogWarning(LogTag + "Front facing: " + e.Message); faceAsset = null; faceUnit = null; }
        }

        // ---------------- Camera ----------------
        void StartZoomIn()
        {
            Camera cam = GameManager.Instance != null ? GameManager.Instance.MainCamera : null;
            if (cam == null)
                return;

            // If a zoom-out is still running, keep the FOV stored before the previous talk.
            if (!haveOriginalFov || cam != zoomCamera)
            {
                originalFov = cam.fieldOfView;
                haveOriginalFov = true;
            }
            zoomCamera = cam;
            restoringFov = false;
            fovFrom = cam.fieldOfView;
            fovTo = originalFov * zoomFactor;
            focusBlendFrom = focusBlend;
            if (!LitPanel.Visible)
            {
                // v0.12.13: NPCs shown without a portrait (street/exterior settings, portraits off) get their own
                // plain zoom on the sprite instead of the portrait-spot framing.
                fovTo = originalFov * noPortraitZoom;
                focusBlendTo = 0f;
            }
            else
                focusBlendTo = SetupFocus(cam) ? 1f : 0f;
            fovT = 0f;
        }

        void StartZoomOut()
        {
            if (zoomCamera == null || !haveOriginalFov)
            {
                haveOriginalFov = false;
                return;
            }
            restoringFov = true;
            fovFrom = zoomCamera.fieldOfView;
            fovTo = originalFov;
            focusBlendFrom = focusBlend;
            focusBlendTo = 0f;
            fovT = 0f;
        }

        void UpdateFov()
        {
            if (zoomCamera == null || !haveOriginalFov || fovT >= 1f)
                return;

            if (!restoringFov && OfferSettingUp)
                return;   // v0.23.16: hold the zoom while a quest offer is being generated (see OfferSettingUp)
            fovT = zoomTime > 0f ? Mathf.Min(1f, fovT + AnimDt() / zoomTime) : 1f;
            float s = fovT * fovT * (3f - 2f * fovT); // smoothstep
            zoomCamera.fieldOfView = Mathf.Lerp(fovFrom, fovTo, s);
            focusBlend = Mathf.Lerp(focusBlendFrom, focusBlendTo, s);

            if (fovT >= 1f && restoringFov)
            {
                zoomCamera.fieldOfView = originalFov;
                restoringFov = false;
                haveOriginalFov = false;
                focusBlend = 0f;
                focusActive = false;
            }
        }

        // ---------------- NPC sprite ----------------
        void HideNpc()
        {
            RestoreNpc();
            TalkManager tm = TalkManager.Instance;
            if (tm == null)
                return;

            GameObject target = null;
            if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                target = tm.StaticNPC.gameObject;
            else if (tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null)
                target = tm.MobileNPC.Asset != null ? tm.MobileNPC.Asset.gameObject : tm.MobileNPC.gameObject;

            if (target == null)
            {
                Log("No NPC object to hide.");
                return;
            }

            if (GameManager.Instance.PlayerObject != null)
            {
                float d = Vector3.Distance(GameManager.Instance.PlayerObject.transform.position, target.transform.position);
                if (d > maxHideDistance)
                {
                    Log("NPC {0} is {1:0.0} m away, not hiding.", target.name, d);
                    return;
                }
            }

            // Renderers only: never the GameObject or colliders (activation and quests use them).
            foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
            {
                if (r != null && r.enabled)
                {
                    r.enabled = false;
                    hiddenRenderers.Add(r);
                }
            }
            Log("Hid {0} renderer(s) on {1}.", hiddenRenderers.Count, target.name);
        }

        void KeepNpcHidden()
        {
            for (int i = 0; i < hiddenRenderers.Count; i++)
            {
                Renderer r = hiddenRenderers[i];
                if (r != null && r.enabled)
                    r.enabled = false;
            }
        }

        // ---------------- Sprite fade ----------------
        // Daggerfall's billboard shader is alpha-tested (cut-out), so it can't fade. For the length of the
        // fade the NPC's renderers get transparent copies of their materials (same texture, UVs and colour),
        // then the originals are put back and the renderers are switched off as before.
        float swapT, swapDuration = 0.3f;
        readonly List<KeyValuePair<Renderer, Material[]>> fadeOriginals = new List<KeyValuePair<Renderer, Material[]>>();
        readonly List<Material> fadeMaterials = new List<Material>();
        static Shader fadeShader;
        static bool fadeShaderSearched;

        static bool fadeShaderWarm;
        internal static Shader FadeShader()
        {
            if (!fadeShaderSearched)
            {
                fadeShaderSearched = true;
                foreach (string n in new[] { "Legacy Shaders/Transparent/Diffuse", "Transparent/Diffuse", "Sprites/Default" })
                {
                    fadeShader = Shader.Find(n);
                    if (fadeShader != null)
                    {
                        Debug.Log(LogTag + "Sprite fade shader: " + n);
                        break;
                    }
                }
                if (fadeShader == null)
                    Debug.Log(LogTag + "No transparent shader found; the sprite will switch off without a fade.");
            }
            return fadeShader;
        }

        // v0.86.8: the first use of the fade shader compiled it mid zoom-in (657 ms frame). Draw it once off screen first.
        internal static double WarmFadeShader(Material sample)
        {
            if (fadeShaderWarm) return 0;
            Shader sh = FadeShader();
            if (sh == null) { fadeShaderWarm = true; return 0; }
            double ms = InWorldPortrait.WarmShader(GameManager.Instance != null ? GameManager.Instance.MainCamera : null, sh, sample != null ? sample.mainTexture : null);
            if (ms >= 0) fadeShaderWarm = true;
            return ms;
        }

        void StartSpriteFade()
        {
            EndSpriteFade();
            if (FadeShader() == null)
                return;

            GameObject target = NpcObject();
            if (target == null || !WithinHideDistance(target))
                return;
            foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled)
                    continue;
                Material[] originals = r.sharedMaterials;
                Material[] copies = new Material[originals.Length];
                for (int i = 0; i < originals.Length; i++)
                {
                    Material src = originals[i];
                    if (src == null)
                        continue;
                    Material m = new Material(fadeShader);
                    if (src.HasProperty("_MainTex"))
                    {
                        m.mainTexture = src.mainTexture;
                        m.mainTextureOffset = src.mainTextureOffset;
                        m.mainTextureScale = src.mainTextureScale;
                    }
                    m.color = src.HasProperty("_Color") ? src.color : Color.white;
                    copies[i] = m;
                    fadeMaterials.Add(m);
                }
                fadeOriginals.Add(new KeyValuePair<Renderer, Material[]>(r, originals));
                r.sharedMaterials = copies;
            }
        }

        Material NpcSampleMaterial()
        {
            GameObject target = NpcObject();
            if (target == null) return null;
            foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.mainTexture != null) return r.sharedMaterial;
            return null;
        }

        void SetSpriteAlpha(float a)
        {
            foreach (Material m in fadeMaterials)
            {
                if (m == null) continue;
                Color c = m.color;
                c.a = a;
                m.color = c;
            }
        }

        void EndSpriteFade()
        {
            foreach (var kv in fadeOriginals)
                if (kv.Key != null)
                    kv.Key.sharedMaterials = kv.Value;
            fadeOriginals.Clear();
            foreach (Material m in fadeMaterials)
                if (m != null) Destroy(m);
            fadeMaterials.Clear();
        }

        GameObject NpcObject()
        {
            TalkManager tm = TalkManager.Instance;
            if (tm == null)
                return null;
            if (tm.CurrentNPCType == TalkManager.NPCType.Static && tm.StaticNPC != null)
                return tm.StaticNPC.gameObject;
            if (tm.CurrentNPCType == TalkManager.NPCType.Mobile && tm.MobileNPC != null)
                return tm.MobileNPC.Asset != null ? tm.MobileNPC.Asset.gameObject : tm.MobileNPC.gameObject;
            return null;
        }

        bool WithinHideDistance(GameObject target)
        {
            if (GameManager.Instance.PlayerObject == null)
                return true;
            return Vector3.Distance(GameManager.Instance.PlayerObject.transform.position, target.transform.position) <= maxHideDistance;
        }

        void RestoreNpc()
        {
            foreach (Renderer r in hiddenRenderers)
            {
                if (r != null) // NPC may have been destroyed
                    r.enabled = true;
            }
            hiddenRenderers.Clear();
        }

        // ---------------- See-through skin ----------------
        void TrySkin(DaggerfallTalkWindow window)
        {
            SkinRecord rec;
            if (!skins.TryGetValue(window, out rec))
            {
                rec = new SkinRecord();
                skins[window] = rec;
            }
            if (rec.done)
            {
                if (rec.layout != null)
                    rec.layout.Refresh();
                return;
            }
            if (rec.failed)
                return;

            // Setup() is lazy: wait until the window has built its panels.
            Panel main = TopField<Panel>(window, "mainPanel");
            if (main == null)
            {
                if (++rec.attempts > 120)
                {
                    rec.failed = true;
                    Debug.LogWarning(LogTag + "Field 'mainPanel' not found on " + window.GetType().FullName + ". See-through skin disabled; zoom and sprite hide still work.");
                }
                return;
            }

            rec.mainPanel = main;
            rec.originalBackColor = main.BackgroundColor;
            rec.originalBackground = main.BackgroundTexture;

            // Subclasses that redeclare the base fields (Advanced Dialogue does) run the vanilla Setup too,
            // leaving a full vanilla layer underneath. Once our layer is see-through it would show.
            if (hideShadowedLayer)
                DisableShadowedLayer(window, rec);

            if (layoutMode == 0)
            {
                ConversationLayout layout = new ConversationLayout(window);
                layout.SingleClickAsk = oneClickAsk;
                layout.TalkingHidesUI = talkingHidesUi;
                layout.TalkingTime = talkingTime;
                if (layout.Apply())
                {
                    // Button art has the captions baked in: make it fully transparent, labels replace it.
                    MakeButtonArt(window, rec, 0f);
                    rec.layout = layout;
                    rec.done = true;
                    // v0.12.11: refresh in the same frame, before the first draw, so the menu is already hidden
                    // for the greeting/zoom instead of showing for one frame first.
                    layout.Refresh();
                    Log("Redesign applied to {0}; {1} shadowed widget(s) hidden.", window.GetType().Name, rec.disabledComponents.Count);
                    return;
                }
                Debug.LogWarning(LogTag + "Redesign needs field '" + layout.MissingField + "', not found on " + window.GetType().FullName + ". Using the classic see-through layout.");
            }

            // 1. Background art, alpha-scaled copy (never edit the original, it may be shared).
            if (rec.originalBackground != null)
            {
                Texture2D copy = AlphaCopy(rec.originalBackground, windowOpacity);
                if (copy != null)
                {
                    rec.skinnedBackground = copy;
                    main.BackgroundTexture = copy;
                }
                else
                {
                    Debug.LogWarning(LogTag + "Background texture is not readable (texture replacement?). Window art stays opaque.");
                }
            }
            main.BackgroundColor = new Color(0f, 0f, 0f, backdropAlpha);

            // 2. Button art (per-window textures sampled from the background); edited in place, restorable.
            MakeButtonArt(window, rec, windowOpacity);

            // 4. Tag the portrait panel so DynamicPortraits (once updated) can find it reliably.
            Panel portrait = TopField<Panel>(window, "panelPortrait");
            if (portrait != null && portrait.Tag == null)
                portrait.Tag = PortraitTag;

            rec.done = true;
            Log("Skinned {0}: {1} button texture(s), {2} shadowed widget(s) hidden.",
                window.GetType().Name, rec.editedTextures.Count, rec.disabledComponents.Count);
        }

        static void MakeButtonArt(DaggerfallTalkWindow window, SkinRecord rec, float alpha)
        {
            var seen = new HashSet<Texture2D>();
            foreach (string name in ButtonTextureFields)
            {
                Texture2D tex = TopField<Texture2D>(window, name);
                if (tex == null || !seen.Add(tex))
                    continue;
                Color32[] original;
                if (AlphaInPlace(tex, alpha, out original))
                    rec.editedTextures.Add(new KeyValuePair<Texture2D, Color32[]>(tex, original));
            }
        }

        void DisableShadowedLayer(DaggerfallTalkWindow window, SkinRecord rec)
        {
            Type baseType = typeof(DaggerfallTalkWindow);
            if (window.GetType() == baseType)
                return;
            if (!DerivedDeclares(window.GetType(), "mainPanel"))
                return; // subclass reuses the base fields: only one layer exists

            // Everything the derived classes reference is live and must stay.
            var live = new HashSet<object>();
            for (Type t = window.GetType(); t != null && t != baseType; t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (typeof(BaseScreenComponent).IsAssignableFrom(f.FieldType))
                    {
                        object v = f.GetValue(window);
                        if (v != null) live.Add(v);
                    }

            Panel native = window.NativePanel;
            foreach (FieldInfo f in baseType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!typeof(BaseScreenComponent).IsAssignableFrom(f.FieldType))
                    continue;
                BaseScreenComponent c = f.GetValue(window) as BaseScreenComponent;
                if (c == null || live.Contains(c) || !c.Enabled)
                    continue;
                if (c.Parent != native)
                    continue; // children of the base mainPanel go with it
                c.Enabled = false;
                rec.disabledComponents.Add(c);
            }
        }

        void RestoreAllSkins()
        {
            foreach (var kv in skins)
                RestoreSkin(kv.Value);
            skins.Clear();
        }

        static void RestoreSkin(SkinRecord rec)
        {
            if (!rec.done)
                return;
            if (rec.layout != null)
                rec.layout.Restore();
            if (rec.mainPanel != null)
            {
                if (rec.layout != null || (rec.skinnedBackground != null && rec.mainPanel.BackgroundTexture == rec.skinnedBackground))
                    rec.mainPanel.BackgroundTexture = rec.originalBackground;
                rec.mainPanel.BackgroundColor = rec.originalBackColor;
            }
            foreach (var kv in rec.editedTextures)
            {
                if (kv.Key == null) continue;
                kv.Key.SetPixels32(kv.Value);
                kv.Key.Apply(false, false);
            }
            foreach (BaseScreenComponent c in rec.disabledComponents)
                if (c != null) c.Enabled = true;
            if (rec.skinnedBackground != null)
                Destroy(rec.skinnedBackground);
        }

        static Texture2D AlphaCopy(Texture2D src, float alpha)
        {
            try
            {
                Color32[] px = src.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                    px[i].a = (byte)(px[i].a * alpha);
                Texture2D dst = new Texture2D(src.width, src.height, TextureFormat.ARGB32, false);
                dst.SetPixels32(px);
                dst.filterMode = src.filterMode;
                dst.wrapMode = TextureWrapMode.Clamp;
                dst.Apply(false, false);
                return dst;
            }
            catch (Exception)
            {
                return null; // not readable
            }
        }

        static bool AlphaInPlace(Texture2D tex, float alpha, out Color32[] original)
        {
            original = null;
            try
            {
                original = tex.GetPixels32();
                Color32[] px = (Color32[])original.Clone();
                for (int i = 0; i < px.Length; i++)
                    px[i].a = (byte)(px[i].a * alpha);
                tex.SetPixels32(px);
                tex.Apply(false, false);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---------------- Reflection helpers ----------------
        // Advanced Dialogue redeclares every protected field of DaggerfallTalkWindow, so the live value
        // is the one declared on the most-derived type. Walk from the runtime type down to the base.
        // v0.21.3: one implementation (Reflect, ConversationLayout.cs) instead of a second copy here.
        static T TopField<T>(object obj, string name) where T : class
        {
            return Reflect.Field<T>(obj, name);
        }

        static bool DerivedDeclares(Type rt, string name)
        {
            return Reflect.DerivedDeclares(rt, name);
        }

        void Log(string format, params object[] args)
        {
            if (debugLog)
                Debug.Log(LogTag + string.Format(format, args));
        }
    }
}
