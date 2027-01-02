using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR;
using VRGame.Lipsync;
using VRGame.SoftBody;
using VRProject.MfpBridge;
using VRProject.Playable;

namespace VRGame.UI
{
    public enum PartnerDisplayMode
    {
        Normal = 0,
        Translucent = 1,
        Hidden = 2
    }

    /// <summary>
    /// Runtime controller for Tab 3 (詳細設定):
    ///   1. セーブ (5 save slots + 保存 / 読込 + 上書きの確認 modal dialog, JSON persistence across Tabs 0–3)
    ///   2. 視線追従 (ON/OFF eyeball camera gaze on CharacterFaceExpressionController while keeping head fixed to motion)
    ///   2b. パートナー表示 (inline pulldown: 通常 / 半透明 / 非表示; default 通常 — controls partner body only, live plug stays always opaque per user spec)
    ///   3. 明るさ (4 presets: 1=Midnight faint moonlight, 2=Stronger moonlight, 3=Sunset dim warm, 4=Daytime)
    ///   4. ボリューム設定 (3 sliders: メイン音量 80% / ボイス音量 100% / SE音量 70%)
    ///   5. 品質 (4 comprehensive graphics quality tiers: 低=Quest3 standalone / 中=PC default / 高 / 最高=full current baseline;
    ///      switches Unity QualitySettings/URP asset, shadows, MSAA, HDR/Bloom, DepthTexture, lilSSRT/BounceRig, OpenXR foveated rendering;
    ///      on Quest 3 / Android, locked to 低 and hides both the Quality and Synced Device rows cleanly in Tab 3)
    ///   6. 連動機器 (PC/PCVR only — omitted and hidden in Tab 3 on Quest 3 standalone)
    ///   7. 設定をリセット (restores Tab 3 defaults without erasing saved slots)
    ///
    /// Execution Order 12645: LateUpdate runs AFTER all 6 partner controllers (11400..12450) and BEFORE
    /// RuntimePlugVisualController (12650) / PlayableCumEffectController (12680) so delayed partner spawns
    /// receive Translucent / Hidden styling on frame 0 with zero 1-frame opaque flash.
    /// </summary>
    [DefaultExecutionOrder(12645)]
    public class AdvancedSettingsController : MonoBehaviour
    {
        public const int SaveSlotCount = 5;
        public const int BrightnessStageCount = 4;
        public const int QualityStageCount = 4;
        public const int PartnerDisplayModeCount = 3;

        public const int DefaultBrightnessLevel = 2; // 月明かり (default startup brightness)
        public const int DefaultShaderQualityIndex = 1; // 中 (PC default; Quest 3 / Android locks to 0 = 低)
        public const int QuestLockedQualityIndex = 0; // 低 (Quest 3 standalone fixed quality)
        public const bool DefaultEyeGazeEnabled = true;
        public const PartnerDisplayMode DefaultPartnerDisplayMode = PartnerDisplayMode.Normal;
        public const bool DefaultSubtitlesEnabled = true;

        public const int DefaultMainVolume = 80;
        public const int DefaultVoiceVolume = 100;
        public const int DefaultSeVolume = 70;
        public const float VoiceIntervalMinLimitSec = 10f;
        public const float VoiceIntervalMaxLimitSec = 120f;
        public const float DefaultVoiceIntervalMinSec = 20f;
        public const float DefaultVoiceIntervalMaxSec = 80f;
        public const int DefaultDeviceDelayMs = 0;

        public const string DefaultSaveFileName = "milltina_settings_saves_v1.json";
        public const string DemoSaveFileName = "milltina_demo_settings_saves_v1.json";

        private static string ActiveSaveFileName => DemoEditionPolicy.IsDemoEdition ? DemoSaveFileName : DefaultSaveFileName;

        /// <summary>
        /// Lightweight read-only peek used at BeforeSceneLoad so the user's auto-saved global language
        /// loads on frame 0 without waiting for SettingsMenuController.Start().
        /// </summary>
        public static bool TryReadPersistedLanguageCode(out string languageCode, string customSaveFilePath = null)
        {
            languageCode = UiLocalizationManager.DefaultLanguageCode;
            string path = !string.IsNullOrEmpty(customSaveFilePath)
                ? customSaveFilePath
                : Path.Combine(Application.persistentDataPath, ActiveSaveFileName);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return false;

            try
            {
                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json)) return false;
                SaveFileContainer parsed = JsonUtility.FromJson<SaveFileContainer>(json);
                if (parsed?.globalSettings != null &&
                    parsed.globalSettings.hasData &&
                    !string.IsNullOrWhiteSpace(parsed.globalSettings.languageCode))
                {
                    languageCode = parsed.globalSettings.languageCode.Trim();
                    return true;
                }
            }
            catch
            {
                // Ignore corrupt or legacy save file; InitializeState handles full logging & fallback.
            }

            return false;
        }

        [Serializable]
        public struct SaveSlotButtonRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text titleLabel;
            public TMP_Text timestampLabel;
        }

        [Serializable]
        public struct StageButtonRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
        }

        [Serializable]
        public struct SwitchBoxRefs
        {
            public Button boxButton;
            public TMP_Text stateLabel;
            public Image trackBackground;
            public Image trackBorder;
            public RectTransform knobRect;
        }

        [Serializable]
        public struct VolumeRowRefs
        {
            public Slider slider;
            public TMP_Text valueLabel;
        }

        [Serializable]
        public class SavedSlotRecord
        {
            public bool hasData;
            public string savedAtSingleLine = string.Empty;
            public string savedAtTwoLine = string.Empty;

            // Tab 0
            public int sceneIndex = 2;
            public int motionSlotIndex = 1;
            public float bpm = 70f;

            // Tab 1
            public AutoTransitionController.AutoTransitionSaveSnapshot autoTransition;

            // Tab 2
            public CharacterAppearanceController.CharacterAppearanceSaveSnapshot character;

            // Tab 3 (per-slot saveable items ONLY: 視線追従 / パートナー表示 / ボイスの間隔 / 明るさ)
            public bool eyeGazeEnabled = DefaultEyeGazeEnabled;
            public int partnerDisplayMode = (int)DefaultPartnerDisplayMode;
            public int brightnessLevel = DefaultBrightnessLevel;
            public float voiceIntervalMinSec = DefaultVoiceIntervalMinSec;
            public float voiceIntervalMaxSec = DefaultVoiceIntervalMaxSec;
        }

        [Serializable]
        public class GlobalSettingsRecord
        {
            public bool hasData;
            public int mainVolumePercent = DefaultMainVolume;
            public int voiceVolumePercent = DefaultVoiceVolume;
            public int seVolumePercent = DefaultSeVolume;
            public int shaderQualityIndex = DefaultShaderQualityIndex;
            public string languageCode = UiLocalizationManager.DefaultLanguageCode;
            public bool hasSubtitleSetting;
            public bool subtitlesEnabled = DefaultSubtitlesEnabled;
        }

        [Serializable]
        private class SaveFileContainer
        {
            public GlobalSettingsRecord globalSettings = new GlobalSettingsRecord();
            public SavedSlotRecord[] slots = new SavedSlotRecord[SaveSlotCount];
        }

        [Header("Core Link")]
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private ScrollRect pageScrollRect;
        [SerializeField] private RectTransform viewportRect;
        [SerializeField] private RectTransform scrollContentRect;
        [SerializeField] private RectTransform saveSectionRect;
        [SerializeField] private RectTransform gazeSectionRect;
        [SerializeField] private RectTransform partnerDisplaySectionRect;
        [SerializeField] private RectTransform brightnessSectionRect;
        [SerializeField] private RectTransform volumeSectionRect;
        [SerializeField] private RectTransform voiceIntervalSectionRect;
        [SerializeField] private RectTransform qualitySectionRect;
        [SerializeField] private RectTransform deviceSectionRect;
        [SerializeField] private RectTransform languageSectionRect;
        [SerializeField] private RectTransform resetButtonRect;

        [Header("1. Save / Load & Overwrite Modal")]
        [SerializeField] private SaveSlotButtonRefs[] saveSlotButtons = Array.Empty<SaveSlotButtonRefs>();
        [SerializeField] private Button saveActionButton;
        [SerializeField] private Image saveActionBg;
        [SerializeField] private Image saveActionBorder;
        [SerializeField] private TMP_Text saveActionLabel;
        [SerializeField] private Button loadActionButton;
        [SerializeField] private Image loadActionBg;
        [SerializeField] private Image loadActionBorder;
        [SerializeField] private TMP_Text loadActionLabel;

        [SerializeField] private GameObject overwriteModalRoot;
        [SerializeField] private Button overwriteBackdropButton;
        [SerializeField] private TMP_Text overwritePromptText;
        [SerializeField] private TMP_Text overwriteTimestampText;
        [SerializeField] private Button overwriteCancelButton;
        [SerializeField] private Button overwriteConfirmButton;

        [Header("2. Eye Gaze (視線追従)")]
        [SerializeField] private SwitchBoxRefs eyeGazeSwitch;

        [Header("2b. Partner Display (パートナー表示: 通常 / 半透明 / 非表示)")]
        [SerializeField] private Button partnerDisplayDropdownButton;
        [SerializeField] private TMP_Text partnerDisplayDropdownValueLabel;
        [SerializeField] private TMP_Text partnerDisplayDropdownChevronLabel;
        [SerializeField] private GameObject partnerDisplayOverlayRoot;
        [SerializeField] private RectTransform partnerDisplayDropdownPanel;
        [SerializeField] private Button partnerDisplayBackdropButton;
        [SerializeField] private StageButtonRefs[] partnerDisplayOptionButtons = Array.Empty<StageButtonRefs>();
        [SerializeField] private Material partnerTranslucentMaterial;

        [Header("3. Brightness (明るさ 1..4)")]
        [SerializeField] private StageButtonRefs[] brightnessButtons = Array.Empty<StageButtonRefs>();

        [Header("4. Volume (ボリューム設定)")]
        [SerializeField] private VolumeRowRefs mainVolumeRow;
        [SerializeField] private VolumeRowRefs voiceVolumeRow;
        [SerializeField] private VolumeRowRefs seVolumeRow;

        [Header("4b. Voice Interval (ボイスの間隔 10..120s)")]
        [SerializeField] private DualRangeSliderControl voiceIntervalSlider;

        [Header("5. Shader Quality (品質 低/中/高/最高)")]
        [SerializeField] private StageButtonRefs[] qualityButtons = Array.Empty<StageButtonRefs>();

        [Header("6. Synced Device Mock (連動機器)")]
        [SerializeField] private StageButtonRefs deviceConnectButton;
        [SerializeField] private StageButtonRefs deviceRunButton;
        [SerializeField] private Image deviceStatusDot;
        [SerializeField] private TMP_Text deviceStatusValueLabel;
        [SerializeField] private TMP_Text deviceDelayReadoutLabel;
        [SerializeField] private Slider deviceDelaySlider;

        [Header("6b. Language & Subtitles (言語・字幕)")]
        [SerializeField] private Button languageDropdownButton;
        [SerializeField] private TMP_Text languageDropdownValueLabel;
        [SerializeField] private TMP_Text languageDropdownChevronLabel;
        [SerializeField] private SwitchBoxRefs subtitleSwitch;
        [SerializeField] private GameObject languageModalRoot;
        [SerializeField] private RectTransform languageDropdownPanel;
        [SerializeField] private Button languageModalBackdropButton;
        [SerializeField] private Button languageModalCloseButton;
        [SerializeField] private Transform languageOptionsContainer;
        [SerializeField] private GameObject languageOptionTemplate;

        [Header("7. Reset")]
        [SerializeField] private Button resetSettingsButton;

        [Header("Optional Scene Targets (Auto-resolved in Playable Scene)")]
        [SerializeField] private Light studioKeyLight;
        [SerializeField] private Light studioFillLight;
        [SerializeField] private PlayableMapStageController mapStageController;
        [SerializeField] private LilSSRTBounceCameraRig bounceCameraRig;
        [SerializeField] private Camera targetMainCamera;
        [SerializeField] private MfpOfsWebSocketServer mfpWebSocketServer;
        [SerializeField] private MfpTCodeUdpReceiver mfpUdpReceiver;
        [SerializeField] private MfpAnimationBridge mfpAnimationBridge;

        // Visual palette
        private static readonly Color ColActiveBg = new Color(0.21f, 0.18f, 0.12f, 1.00f);
        private static readonly Color ColInactiveBg = new Color(0.145f, 0.148f, 0.165f, 0.985f);
        private static readonly Color ColActiveBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        private static readonly Color ColInactiveBorder = new Color(0.40f, 0.40f, 0.44f, 0.62f);
        private static readonly Color ColActiveText = new Color(0.98f, 0.93f, 0.76f, 1f);
        private static readonly Color ColInactiveText = new Color(0.92f, 0.92f, 0.95f, 1f);
        private static readonly Color ColSubtleText = new Color(0.74f, 0.74f, 0.78f, 1f);
        private static readonly Color ColSwitchOnBg = new Color(0.87f, 0.73f, 0.38f, 0.98f);
        private static readonly Color ColSwitchOnBorder = new Color(0.96f, 0.86f, 0.55f, 0.98f);
        private static readonly Color ColSwitchOffBg = new Color(0.22f, 0.22f, 0.25f, 0.92f);
        private static readonly Color ColSwitchOffBorder = new Color(0.40f, 0.40f, 0.44f, 0.52f);
        private static readonly Color ColKnobCream = new Color(0.99f, 0.96f, 0.82f, 1f);
        private static readonly Color ColKnobOff = new Color(0.82f, 0.82f, 0.85f, 1f);
        private static readonly Color ColStatusConnected = new Color(0.95f, 0.84f, 0.48f, 1f);
        private static readonly Color ColStatusDisconnected = new Color(0.48f, 0.48f, 0.52f, 1f);

        // Shader property IDs (MaterialPropertyBlock only — NEVER mutates .mat assets on disk)
        private static readonly int IdSsrtMenuQuality = Shader.PropertyToID("_LilSSRTAOMenuQuality");
        private static readonly int IdSsrtMenuOff = Shader.PropertyToID("_LilSSRTAOMenuOff");
        private static readonly int IdFakeBounceStrength = Shader.PropertyToID("_FakeBounceStrength");
        private static readonly int IdLightMinLimit = Shader.PropertyToID("_LightMinLimit");
        private static readonly int IdMatCap2ndEnableLighting = Shader.PropertyToID("_MatCap2ndEnableLighting");
        private static readonly int IdMatCap2ndShadowMask = Shader.PropertyToID("_MatCap2ndShadowMask");
        private static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int IdLegacyColor = Shader.PropertyToID("_Color");

        private readonly SavedSlotRecord[] _slots = new SavedSlotRecord[SaveSlotCount];
        private GlobalSettingsRecord _globalSettings = new GlobalSettingsRecord();
        private readonly List<Renderer> _characterSsrtRenderers = new List<Renderer>(40);
        private readonly List<bool> _characterSsrtIsHair = new List<bool>(40);
        private readonly List<bool> _characterSsrtIsBody = new List<bool>(40);
        private readonly List<MeshRenderer> _mapRoomRenderers = new List<MeshRenderer>(8);
        private readonly List<MeshRenderer> _mapSkyRenderers = new List<MeshRenderer>(4);
        private readonly List<MeshRenderer> _mapLightRenderers = new List<MeshRenderer>(4);
        private ReflectionProbe _mapReflectionProbe;
        private Volume _realisticGlobalVolume;
        private VolumeProfile _originalVolumeProfile;
        private VolumeProfile _runtimeVolumeProfile;
        private readonly List<VolumeComponent> _runtimeVolumeComponents = new List<VolumeComponent>(4);
        private static readonly List<XRDisplaySubsystem> s_XrDisplaySubsystems = new List<XRDisplaySubsystem>(2);
        private static readonly string[] QualityLevelTargetNames = { "Low", "Medium", "High", "Ultra" };
        private static readonly int[] QualityLevelFallbackIndices = { 1, 2, 3, 5 };
        private MaterialPropertyBlock _sharedMpb;

        private bool _allowUnityQualityLevelSwitchInEditMode;
        private bool? _questQualityLockOverrideForTesting;
        private bool _qualityLayoutCached;
        private float _origPartnerDisplayWidth;
        private bool _partnerDisplayLayoutCached;

        public bool IsVoiceIntervalSectionVisible => voiceIntervalSectionRect != null && voiceIntervalSectionRect.gameObject.activeSelf;
        public bool IsSubtitleSwitchVisible => subtitleSwitch.boxButton != null && subtitleSwitch.boxButton.gameObject.activeSelf;
        private float _origQualitySectionY;
        private float _origDeviceSectionY;
        private float _origLanguageSectionY;
        private float _origResetButtonY;
        private float _origScrollContentHeight;

        private GameObject _boundCharacterRoot;
        private CharacterFaceExpressionController _faceController;
        private KneelUprightPartnerController _kneelCtrl;
        private Kneel02PartnerController _kneel02Ctrl;
        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SupineStraddlePartnerController _supineCtrl;

        private struct PartnerRendererBackup
        {
            public Material[] originalMaterials;
            public ShadowCastingMode originalShadowCasting;
        }

        private readonly Dictionary<Renderer, PartnerRendererBackup> _partnerRendererBackups = new Dictionary<Renderer, PartnerRendererBackup>(8);
        private readonly List<Renderer> _deadPartnerRendererKeys = new List<Renderer>(8);
        private GameObject _lastStyledPartnerInstance;
        private PartnerDisplayMode _lastStyledPartnerMode = PartnerDisplayMode.Normal;

        private string _customSaveFilePath;
        private Func<DateTime> _clockOverride;
        private bool _listenersBound;
        private bool _appearanceEventsBound;
        private bool _suppressUiCallbacks;
        private bool _suppressGlobalSave;
        private readonly List<GameObject> _spawnedLanguageOptionObjects = new List<GameObject>(8);
        private bool _initialized;
        private bool _lastLiveMfpConnected;
        private int _pendingOverwriteSlotIndex = -1;

        public int SelectedSaveSlotIndex { get; private set; }
        public bool EyeGazeEnabled { get; private set; } = DefaultEyeGazeEnabled;
        public PartnerDisplayMode ActivePartnerDisplayMode { get; private set; } = DefaultPartnerDisplayMode;
        public bool IsPartnerDisplayDropdownOpen => partnerDisplayOverlayRoot != null && partnerDisplayOverlayRoot.activeSelf;
        public RectTransform PartnerDisplaySectionRect => partnerDisplaySectionRect;
        public RectTransform PartnerDisplayDropdownButtonRect => partnerDisplayDropdownButton != null ? partnerDisplayDropdownButton.GetComponent<RectTransform>() : null;
        public RectTransform PartnerDisplayDropdownPanelRect => partnerDisplayDropdownPanel;
        public string PartnerDisplayDropdownChevronText => partnerDisplayDropdownChevronLabel != null ? partnerDisplayDropdownChevronLabel.text : string.Empty;
        public string PartnerDisplayDropdownValueText => partnerDisplayDropdownValueLabel != null ? partnerDisplayDropdownValueLabel.text : string.Empty;
        public Material PartnerTranslucentMaterial => partnerTranslucentMaterial;
        public event Action<PartnerDisplayMode> OnPartnerDisplayModeChanged;
        public int BrightnessLevel { get; private set; } = DefaultBrightnessLevel; // 1..4
        public int ShaderQualityIndex { get; private set; } = DefaultShaderQualityIndex; // 0..3
        public bool IsQualityLockedToLow => _questQualityLockOverrideForTesting ?? (Application.platform == RuntimePlatform.Android);
        public bool IsDeviceSyncOmitted => _questQualityLockOverrideForTesting ?? MfpPlatformGuard.IsDeviceSyncOmitted;
        public int EffectiveDefaultQualityIndex => IsQualityLockedToLow ? QuestLockedQualityIndex : DefaultShaderQualityIndex;
        public bool IsQualitySectionVisible => qualitySectionRect != null && qualitySectionRect.gameObject.activeSelf;
        public bool IsDeviceSectionVisible => deviceSectionRect != null && deviceSectionRect.gameObject.activeSelf;
        public int MainVolumePercent { get; private set; } = DefaultMainVolume;
        public int VoiceVolumePercent { get; private set; } = DefaultVoiceVolume;
        public int SeVolumePercent { get; private set; } = DefaultSeVolume;
        public float VoiceIntervalMinSec { get; private set; } = DefaultVoiceIntervalMinSec;
        public float VoiceIntervalMaxSec { get; private set; } = DefaultVoiceIntervalMaxSec;
        public float EffectiveVoiceVolume01 => Mathf.Clamp01((MainVolumePercent / 100f) * (VoiceVolumePercent / 100f));
        public float EffectiveSeVolume01 => Mathf.Clamp01((MainVolumePercent / 100f) * (SeVolumePercent / 100f));
        public event Action<float> OnEffectiveVoiceVolumeChanged;
        public event Action<float> OnEffectiveSeVolumeChanged;
        public event Action<float, float> OnVoiceIntervalRangeChanged;
        public event Action<string> OnLanguageChanged;
        public event Action<bool> OnSubtitlesEnabledChanged;
        public string ActiveLanguageCode { get; private set; } = UiLocalizationManager.DefaultLanguageCode;
        public bool SubtitlesEnabled { get; private set; } = DefaultSubtitlesEnabled;
        public bool IsLanguageModalOpen => languageModalRoot != null && languageModalRoot.activeSelf;
        public bool IsLanguageDropdownOpen => IsLanguageModalOpen;
        public RectTransform LanguageDropdownButtonRect => languageDropdownButton != null ? languageDropdownButton.GetComponent<RectTransform>() : null;
        public RectTransform LanguageDropdownPanelRect => languageDropdownPanel;
        public string LanguageDropdownChevronText => languageDropdownChevronLabel != null ? languageDropdownChevronLabel.text : string.Empty;
        public bool IsDeviceConnected { get; private set; }
        public bool IsDeviceRunning { get; private set; }
        public int DeviceDelayMs { get; private set; } = DefaultDeviceDelayMs;
        public bool IsOverwriteModalOpen => overwriteModalRoot != null && overwriteModalRoot.activeSelf;

        public ScrollRect PageScrollRect => pageScrollRect;
        public RectTransform ViewportRect => viewportRect;
        public RectTransform ScrollContentRect => scrollContentRect;
        public RectTransform SaveSectionRect => saveSectionRect;
        public RectTransform GazeSectionRect => gazeSectionRect;
        public RectTransform BrightnessSectionRect => brightnessSectionRect;
        public RectTransform VolumeSectionRect => volumeSectionRect;
        public RectTransform VoiceIntervalSectionRect => voiceIntervalSectionRect;
        public DualRangeSliderControl VoiceIntervalSlider => voiceIntervalSlider;
        public RectTransform QualitySectionRect => qualitySectionRect;
        public RectTransform DeviceSectionRect => deviceSectionRect;
        public RectTransform LanguageSectionRect => languageSectionRect;
        public RectTransform ResetButtonRect => resetButtonRect;
        public int BoundSsrtRendererCount => _characterSsrtRenderers.Count;
        public float LastAppliedMenuQualityValue { get; private set; } = DefaultShaderQualityIndex + 1f;
        public float LastAppliedSsrtMenuOff { get; private set; } = 0f;
        public float LastAppliedFakeBounceStrength { get; private set; } = 0.30f;
        public float LastAppliedHairFakeBounceStrength { get; private set; } = 0.0f;
        public Color LastAppliedRoomTint { get; private set; } = Color.white;
        public int LastAppliedUnityQualityLevelIndex { get; private set; } = -1;
        public string LastAppliedUnityQualityLevelName { get; private set; } = string.Empty;
        public bool LastAppliedRenderPostProcessing { get; private set; } = true;
        public bool LastAppliedCameraHdr { get; private set; } = true;
        public bool LastAppliedBloomEnabled { get; private set; } = false;
        public int LastAppliedBloomMaxIterations { get; private set; } = 6;
        public LightShadows LastAppliedKeyLightShadows { get; private set; } = LightShadows.Soft;
        public float LastAppliedFoveatedRenderingLevel { get; private set; } = 0.50f;

        private void Awake()
        {
            BindListeners();
        }

        private void Start()
        {
            if (!_initialized)
                InitializeState();
            ApplyQualitySectionVisibilityLayout();
            AutoResolveSceneEnvironmentIfNeeded();
            ApplyAllEnvironmentSettingsToScene();
            SyncLiveMfpConnectionStatus(forceRefresh: true);
        }

        private void Update()
        {
            if (Application.isPlaying)
            {
                SyncLiveMfpConnectionStatus(forceRefresh: false);
                SyncLivePartnerDisplayIfChanged();
            }
        }

        private void LateUpdate()
        {
            // Partner controllers spawn/activate their instances in LateUpdate (Order 11400..12450);
            // syncing here at Order 12645 guarantees frame-0 Translucent/Hidden application with zero 1-frame opaque flash.
            if (Application.isPlaying)
            {
                SyncLivePartnerDisplayIfChanged();
            }
        }

        private void OnEnable()
        {
            UiLocalizationManager.OnLocalizationReloaded += HandleLocalizationReloaded;
            // Whenever Tab 3 becomes active (or menu opens), reset scroll to top so upper half is shown cleanly
            if (pageScrollRect != null && !_initialized)
                pageScrollRect.verticalNormalizedPosition = 1f;
        }

        private void OnDisable()
        {
            UiLocalizationManager.OnLocalizationReloaded -= HandleLocalizationReloaded;
        }

        private void HandleLocalizationReloaded()
        {
            if (voiceIntervalSlider != null)
                voiceIntervalSlider.SetValueFormat(UiLocalizationManager.Get("advanced.voice_interval.range_sec_format", "{0} 〜 {1} 秒"));
            RefreshAllVisuals();
            if (overwriteModalRoot != null && overwriteModalRoot.activeSelf && _pendingOverwriteSlotIndex >= 0)
            {
                string ts = GetSlotSavedTimestampSingleLine(_pendingOverwriteSlotIndex);
                if (overwritePromptText != null)
                    UiLocalizationManager.ApplyText(overwritePromptText, UiLocalizationManager.Format("advanced.save.overwrite_prompt_format", "スロット {0} のデータを上書きしますか？", _pendingOverwriteSlotIndex + 1));
                if (overwriteTimestampText != null)
                    UiLocalizationManager.ApplyText(overwriteTimestampText, UiLocalizationManager.Format("advanced.save.overwrite_timestamp_format", "保存日時: {0}", ts));
            }
        }

        private void OnDestroy()
        {
            UnbindAppearanceEvents();
            if (voiceIntervalSlider != null)
                voiceIntervalSlider.OnRangeChanged -= HandleVoiceIntervalSliderChanged;
            CleanupRuntimeVolumeProfile();
        }

        public void InitializeState()
        {
            if (menuController == null)
                menuController = GetComponent<SettingsMenuController>();

            EnsureSlotArrayAllocated();
            _globalSettings = new GlobalSettingsRecord();
            LoadSaveFileFromDisk();
            if (voiceIntervalSlider != null)
                voiceIntervalSlider.ConfigureBounds(VoiceIntervalMinLimitSec, VoiceIntervalMaxLimitSec, step: 1f, scrollDelta: 0f, format: UiLocalizationManager.Get("advanced.voice_interval.range_sec_format", "{0} 〜 {1} 秒"), minimumGap: 0f, enableMouseWheelScroll: false);
            BindListeners();
            BindAppearanceEventsIfPossible();

            SelectedSaveSlotIndex = 0;
            CloseOverwriteModal();
            CloseLanguageDropdownModal();
            ClosePartnerDisplayDropdown();
            ApplyQualitySectionVisibilityLayout();
            ApplyDefaultTab3ValuesInternal(applyToScene: true, applySavedGlobalSettings: ShouldLoadGlobalSettingsFromDisk());
            if (pageScrollRect != null)
                pageScrollRect.verticalNormalizedPosition = 1f;
            RefreshAllVisuals();
            _initialized = true;
        }

        public void SetAllowUnityQualityLevelSwitchInEditModeForTesting(bool allow)
        {
            _allowUnityQualityLevelSwitchInEditMode = allow;
        }

        public void SetQuestQualityLockOverrideForTesting(bool? forceLocked)
        {
            _questQualityLockOverrideForTesting = forceLocked;
            if (IsQualityLockedToLow)
                ShaderQualityIndex = QuestLockedQualityIndex;
            if (IsDeviceSyncOmitted)
            {
                IsDeviceConnected = false;
                IsDeviceRunning = false;
                DeviceDelayMs = DefaultDeviceDelayMs;
            }
            ApplyQualitySectionVisibilityLayout();
            ApplyShaderQualityToScene();
            RefreshQualityVisuals();
            RefreshDeviceVisuals();
        }

        public void CleanupRuntimeVolumeProfile()
        {
            if (_realisticGlobalVolume != null && _originalVolumeProfile != null && _realisticGlobalVolume.sharedProfile == _runtimeVolumeProfile)
                _realisticGlobalVolume.sharedProfile = _originalVolumeProfile;

            for (int i = 0; i < _runtimeVolumeComponents.Count; i++)
            {
                if (_runtimeVolumeComponents[i] != null)
                {
                    if (Application.isPlaying) Destroy(_runtimeVolumeComponents[i]);
                    else DestroyImmediate(_runtimeVolumeComponents[i]);
                }
            }
            _runtimeVolumeComponents.Clear();

            if (_runtimeVolumeProfile != null)
            {
                if (Application.isPlaying) Destroy(_runtimeVolumeProfile);
                else DestroyImmediate(_runtimeVolumeProfile);
                _runtimeVolumeProfile = null;
            }
        }

        public void SetCustomSaveFilePathForTesting(string customFilePath, Func<DateTime> clockOverride = null)
        {
            _customSaveFilePath = customFilePath;
            _clockOverride = clockOverride;
            EnsureSlotArrayAllocated();
            for (int i = 0; i < SaveSlotCount; i++)
                _slots[i] = new SavedSlotRecord();
            _globalSettings = new GlobalSettingsRecord();
            LoadSaveFileFromDisk();
            if (!string.IsNullOrEmpty(_customSaveFilePath) && _globalSettings != null && _globalSettings.hasData)
            {
                ApplyGlobalSettingsRecordToRuntime(_globalSettings, applyToScene: true);
            }
            CloseOverwriteModal();
            RefreshAllVisuals();
        }

        public bool IsSlotPopulated(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SaveSlotCount) return false;
            EnsureSlotArrayAllocated();
            return _slots[slotIndex] != null && _slots[slotIndex].hasData;
        }

        public string GetSlotSavedTimestampSingleLine(int slotIndex)
        {
            if (!IsSlotPopulated(slotIndex)) return string.Empty;
            return _slots[slotIndex].savedAtSingleLine ?? string.Empty;
        }

        public void SetScrollNormalizedPosition(float verticalNormalizedPos)
        {
            if (pageScrollRect == null) return;
            Canvas.ForceUpdateCanvases();
            pageScrollRect.verticalNormalizedPosition = Mathf.Clamp01(verticalNormalizedPos);
            Canvas.ForceUpdateCanvases();
        }

        // =========================================================================
        // 1. SAVE / LOAD / OVERWRITE CONFIRMATION MODAL
        // =========================================================================

        public void SelectSaveSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SaveSlotCount) return;
            SelectedSaveSlotIndex = slotIndex;
            RefreshSaveSlotsVisuals();
        }

        public void RequestSaveSelectedSlot()
        {
            EnsureSlotArrayAllocated();
            int idx = Mathf.Clamp(SelectedSaveSlotIndex, 0, SaveSlotCount - 1);
            SavedSlotRecord existing = _slots[idx];

            if (existing != null && existing.hasData)
            {
                OpenOverwriteModal(idx, existing.savedAtSingleLine);
                return;
            }

            CommitSaveToSlot(idx);
        }

        public void ConfirmOverwriteSave()
        {
            int targetIdx = _pendingOverwriteSlotIndex >= 0
                ? Mathf.Clamp(_pendingOverwriteSlotIndex, 0, SaveSlotCount - 1)
                : Mathf.Clamp(SelectedSaveSlotIndex, 0, SaveSlotCount - 1);
            CloseOverwriteModal();
            CommitSaveToSlot(targetIdx);
        }

        public void CancelOverwriteSave()
        {
            CloseOverwriteModal();
        }

        private void OpenOverwriteModal(int slotIndex, string existingTimestamp)
        {
            CloseLanguageDropdownModal();
            ClosePartnerDisplayDropdown();
            _pendingOverwriteSlotIndex = slotIndex;
            if (overwritePromptText != null)
                UiLocalizationManager.ApplyText(overwritePromptText, UiLocalizationManager.Format("advanced.save.overwrite_prompt_format", "スロット {0} のデータを上書きしますか？", slotIndex + 1));
            if (overwriteTimestampText != null)
                UiLocalizationManager.ApplyText(overwriteTimestampText, UiLocalizationManager.Format("advanced.save.overwrite_timestamp_format", "保存日時: {0}", existingTimestamp));
            if (overwriteModalRoot != null)
                overwriteModalRoot.SetActive(true);
        }

        public void CloseOverwriteModal()
        {
            _pendingOverwriteSlotIndex = -1;
            if (overwriteModalRoot != null)
                overwriteModalRoot.SetActive(false);
        }

        private void CommitSaveToSlot(int slotIndex)
        {
            EnsureSlotArrayAllocated();
            DateTime now = _clockOverride != null ? _clockOverride() : DateTime.Now;
            string datePart = now.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            string timePart = now.ToString("HH:mm", CultureInfo.InvariantCulture);

            var rec = new SavedSlotRecord
            {
                hasData = true,
                savedAtSingleLine = $"{datePart} {timePart}",
                savedAtTwoLine = $"{datePart}\n{timePart}",
                sceneIndex = menuController != null ? menuController.ActiveSceneIndex : 2,
                motionSlotIndex = menuController != null ? menuController.ActiveMotionSlotIndex : 0,
                bpm = menuController != null ? menuController.CurrentBpm : 70f,
                autoTransition = menuController != null && menuController.AutoTransition != null
                    ? menuController.AutoTransition.CaptureSaveSnapshot()
                    : null,
                character = menuController != null && menuController.CharacterAppearance != null
                    ? menuController.CharacterAppearance.CaptureSaveSnapshot()
                    : null,
                eyeGazeEnabled = EyeGazeEnabled,
                partnerDisplayMode = (int)ActivePartnerDisplayMode,
                brightnessLevel = BrightnessLevel,
                voiceIntervalMinSec = VoiceIntervalMinSec,
                voiceIntervalMaxSec = VoiceIntervalMaxSec
            };

            _slots[slotIndex] = rec;
            WriteSaveFileToDisk();
            RefreshSaveSlotsVisuals();
        }

        public bool LoadSelectedSlot()
        {
            EnsureSlotArrayAllocated();
            int idx = Mathf.Clamp(SelectedSaveSlotIndex, 0, SaveSlotCount - 1);
            SavedSlotRecord rec = _slots[idx];
            if (rec == null || !rec.hasData)
                return false;

            CloseOverwriteModal();

            bool _isDemo = DemoEditionPolicy.IsDemoEdition;
            if (!_isDemo)
            {
                // 1) Stop any active auto-transition first so manual lock doesn't block scene/motion restoration
                if (menuController != null && menuController.AutoTransition != null && menuController.AutoTransition.IsAutoTransitionEnabled)
                    menuController.AutoTransition.SetAutoTransitionEnabled(false);

                // 2) Restore Tab 2 (character body variant, outfit, hairstyle, parts, hair/eye HSV)
                if (menuController != null && menuController.CharacterAppearance != null && rec.character != null)
                    menuController.CharacterAppearance.ApplySaveSnapshot(rec.character);

                // 3) Restore Tab 0 (scene, motion slot, BPM)
                if (menuController != null)
                    menuController.ApplySavedTab0StateImmediate(rec.sceneIndex, rec.motionSlotIndex, rec.bpm);

                // 4) Restore Tab 1 (playlists, loop, shuffle, range sliders, speed curve, and re-enable auto-transition if saved ON)
                if (menuController != null && menuController.AutoTransition != null && rec.autoTransition != null)
                    menuController.AutoTransition.ApplySaveSnapshot(rec.autoTransition);
            }

            // 5) Restore Tab 3 saveable items ONLY (視線追従 / パートナー表示 / ボイスの間隔 / 明るさ).
            //    Volume, Shader Quality, Language & Subtitles are global persistent settings and MUST NOT be overwritten by slot loads.
            SetEyeGazeEnabled(rec.eyeGazeEnabled);
            SetPartnerDisplayModeIndex(rec.partnerDisplayMode);
            SetBrightnessLevel(rec.brightnessLevel);
            if (!_isDemo)
            {
                // Backwards compatibility for legacy save files created before voiceIntervalMinSec/MaxSec existed
                if (rec.voiceIntervalMaxSec >= VoiceIntervalMinLimitSec)
                    SetVoiceIntervalRange(rec.voiceIntervalMinSec, rec.voiceIntervalMaxSec);
                else
                    SetVoiceIntervalRange(DefaultVoiceIntervalMinSec, DefaultVoiceIntervalMaxSec);
            }

            RefreshAllVisuals();
            return true;
        }

        // =========================================================================
        // 2. EYE GAZE (視線追従 ON / OFF — Head stays fixed to current motion)
        // =========================================================================

        public void ToggleEyeGaze()
        {
            SetEyeGazeEnabled(!EyeGazeEnabled);
        }

        public void SetEyeGazeEnabled(bool enabled)
        {
            EyeGazeEnabled = enabled;
            ApplyEyeGazeToCharacter(snapImmediate: !Application.isPlaying);
            RefreshEyeGazeVisuals();
        }

        // =========================================================================
        // 2b. PARTNER DISPLAY (パートナー表示: 通常 / 半透明 / 非表示)
        // =========================================================================

        public void TogglePartnerDisplayDropdown()
        {
            if (IsPartnerDisplayDropdownOpen)
                ClosePartnerDisplayDropdown();
            else
                OpenPartnerDisplayDropdown();
        }

        public void OpenPartnerDisplayDropdown()
        {
            CloseOverwriteModal();
            CloseLanguageDropdownModal();
            RefreshPartnerDisplayVisuals();
            if (partnerDisplayOverlayRoot != null)
                partnerDisplayOverlayRoot.SetActive(true);
            PositionPartnerDisplayDropdownPanel();
            RefreshPartnerDisplayChevron();
        }

        public void ClosePartnerDisplayDropdown()
        {
            if (partnerDisplayOverlayRoot != null)
                partnerDisplayOverlayRoot.SetActive(false);
            RefreshPartnerDisplayChevron();
        }

        public void SetPartnerDisplayModeIndex(int modeIndex)
        {
            int clamped = Mathf.Clamp(modeIndex, 0, PartnerDisplayModeCount - 1);
            SetPartnerDisplayMode((PartnerDisplayMode)clamped);
        }

        public void SetPartnerDisplayMode(PartnerDisplayMode mode)
        {
            bool changed = ActivePartnerDisplayMode != mode;
            ActivePartnerDisplayMode = mode;
            ClosePartnerDisplayDropdown();
            ApplyPartnerDisplayModeToScene();
            RefreshPartnerDisplayVisuals();
            if (changed)
                OnPartnerDisplayModeChanged?.Invoke(ActivePartnerDisplayMode);
        }

        private void PositionPartnerDisplayDropdownPanel()
        {
            if (partnerDisplayDropdownPanel == null || partnerDisplayDropdownButton == null || partnerDisplayOverlayRoot == null)
                return;

            RectTransform overlayRt = partnerDisplayOverlayRoot.GetComponent<RectTransform>();
            RectTransform btnRt = partnerDisplayDropdownButton.GetComponent<RectTransform>();
            if (overlayRt == null || btnRt == null)
                return;

            Canvas.ForceUpdateCanvases();

            Vector3[] corners = new Vector3[4];
            btnRt.GetWorldCorners(corners);
            Vector3 localBL = overlayRt.InverseTransformPoint(corners[0]);
            Vector3 localBR = overlayRt.InverseTransformPoint(corners[3]);

            float btnWidth = Mathf.Max(160f, Mathf.Abs(localBR.x - localBL.x));
            const float rowHeight = 46f;
            const float rowSpacing = 4f;
            const float verticalPad = 12f;
            float panelHeight = verticalPad + PartnerDisplayModeCount * rowHeight + (PartnerDisplayModeCount - 1) * rowSpacing;

            Vector2 anchorOrigin = overlayRt.rect.center;
            partnerDisplayDropdownPanel.anchorMin = new Vector2(0.5f, 0.5f);
            partnerDisplayDropdownPanel.anchorMax = new Vector2(0.5f, 0.5f);
            partnerDisplayDropdownPanel.pivot = new Vector2(0f, 1f);
            partnerDisplayDropdownPanel.sizeDelta = new Vector2(btnWidth, panelHeight);
            partnerDisplayDropdownPanel.anchoredPosition = new Vector2(localBL.x - anchorOrigin.x, localBL.y - anchorOrigin.y - 4f);
        }

        private void RefreshPartnerDisplayChevron()
        {
            if (partnerDisplayDropdownChevronLabel != null)
                partnerDisplayDropdownChevronLabel.text = IsPartnerDisplayDropdownOpen ? "▲" : "▼";
        }

        private static string GetPartnerDisplayModeLabel(PartnerDisplayMode mode)
        {
            switch (mode)
            {
                case PartnerDisplayMode.Translucent:
                    return UiLocalizationManager.Get("advanced.partner_display.translucent", "半透明");
                case PartnerDisplayMode.Hidden:
                    return UiLocalizationManager.Get("advanced.partner_display.hidden", "非表示");
                default:
                    return UiLocalizationManager.Get("advanced.partner_display.normal", "通常");
            }
        }

        // =========================================================================
        // 3. BRIGHTNESS (明るさ 1..4)
        // =========================================================================

        public void SetBrightnessLevel(int level1To4)
        {
            BrightnessLevel = Mathf.Clamp(level1To4, 1, BrightnessStageCount);
            ApplyBrightnessToScene();
            RefreshBrightnessVisuals();
        }

        // =========================================================================
        // 4. VOLUME SETTINGS (ボリューム設定 — Main x SE live-linked to Paizuri SE)
        // =========================================================================

        public void SetMainVolumePercent(int percent)
        {
            int next = Mathf.Clamp(percent, 0, 100);
            bool changed = MainVolumePercent != next;
            MainVolumePercent = next;
            RefreshVolumeRowVisual(mainVolumeRow, MainVolumePercent);
            NotifyEffectiveVoiceVolumeChanged();
            NotifyEffectiveSeVolumeChanged();
            if (changed || (_globalSettings != null && !_globalSettings.hasData))
                SaveGlobalSettingsIfAllowed();
        }

        public void SetVoiceVolumePercent(int percent)
        {
            int next = Mathf.Clamp(percent, 0, 100);
            bool changed = VoiceVolumePercent != next;
            VoiceVolumePercent = next;
            RefreshVolumeRowVisual(voiceVolumeRow, VoiceVolumePercent);
            NotifyEffectiveVoiceVolumeChanged();
            if (changed || (_globalSettings != null && !_globalSettings.hasData))
                SaveGlobalSettingsIfAllowed();
        }

        public void SetSeVolumePercent(int percent)
        {
            int next = Mathf.Clamp(percent, 0, 100);
            bool changed = SeVolumePercent != next;
            SeVolumePercent = next;
            RefreshVolumeRowVisual(seVolumeRow, SeVolumePercent);
            NotifyEffectiveSeVolumeChanged();
            if (changed || (_globalSettings != null && !_globalSettings.hasData))
                SaveGlobalSettingsIfAllowed();
        }

        public void SetVoiceIntervalRange(float minSec, float maxSec)
        {
            float lo = Mathf.Clamp(Mathf.Round(Mathf.Min(minSec, maxSec)), VoiceIntervalMinLimitSec, VoiceIntervalMaxLimitSec);
            float hi = Mathf.Clamp(Mathf.Round(Mathf.Max(minSec, maxSec)), lo, VoiceIntervalMaxLimitSec);
            VoiceIntervalMinSec = lo;
            VoiceIntervalMaxSec = hi;
            RefreshVoiceIntervalVisuals();
            NotifyVoiceIntervalRangeChanged();
        }

        private void HandleVoiceIntervalSliderChanged(float minSec, float maxSec)
        {
            if (_suppressUiCallbacks) return;
            SetVoiceIntervalRange(minSec, maxSec);
        }

        private void NotifyEffectiveVoiceVolumeChanged()
        {
            OnEffectiveVoiceVolumeChanged?.Invoke(EffectiveVoiceVolume01);
        }

        private void NotifyEffectiveSeVolumeChanged()
        {
            OnEffectiveSeVolumeChanged?.Invoke(EffectiveSeVolume01);
        }

        private void NotifyVoiceIntervalRangeChanged()
        {
            OnVoiceIntervalRangeChanged?.Invoke(VoiceIntervalMinSec, VoiceIntervalMaxSec);
        }

        // =========================================================================
        // 5. GRAPHICS QUALITY (品質 0..3: 低 / 中 / 高 / 最高; Quest 3 locked to 低)
        // =========================================================================

        public void SetShaderQualityIndex(int qualityIndex)
        {
            int next = IsQualityLockedToLow
                ? QuestLockedQualityIndex
                : Mathf.Clamp(qualityIndex, 0, QualityStageCount - 1);
            bool changed = ShaderQualityIndex != next;
            ShaderQualityIndex = next;
            ApplyShaderQualityToScene();
            RefreshQualityVisuals();
            if (!IsQualityLockedToLow && (changed || (_globalSettings != null && !_globalSettings.hasData)))
                SaveGlobalSettingsIfAllowed();
        }

        // =========================================================================
        // 6. SYNCED DEVICE CONTROL (連動機器 — Always-Listening MultiFunPlayer Bridge) & 7. RESET
        // =========================================================================

        public void ToggleDeviceConnection()
        {
            if (IsDeviceSyncOmitted)
                return;
            SetDeviceConnected(!IsDeviceConnected);
        }

        public void SetDeviceConnected(bool connected)
        {
            if (IsDeviceSyncOmitted)
            {
                IsDeviceConnected = false;
                return;
            }
            IsDeviceConnected = connected;
            ApplyDeviceSyncSettingsToScene();
            RefreshDeviceVisuals();
        }

        public void ToggleDeviceRunning()
        {
            if (IsDeviceSyncOmitted)
                return;
            SetDeviceRunning(!IsDeviceRunning);
        }

        public void SetDeviceRunning(bool running)
        {
            if (IsDeviceSyncOmitted)
            {
                IsDeviceRunning = false;
                return;
            }
            IsDeviceRunning = running;
            ApplyDeviceSyncSettingsToScene();
            RefreshDeviceVisuals();
        }

        public void SetDeviceDelayMs(int delayMs)
        {
            if (IsDeviceSyncOmitted)
            {
                DeviceDelayMs = DefaultDeviceDelayMs;
                return;
            }
            // 1 ms precision (-200..+200 ms): -1ms sends motion 1ms earlier, +1ms sends motion 1ms later.
            DeviceDelayMs = Mathf.Clamp(delayMs, -200, 200);
            ApplyDeviceSyncSettingsToScene();
            RefreshDeviceVisuals();
        }

        // =========================================================================
        // 6b. LANGUAGE PULLDOWN & VOICE SUBTITLES (言語・字幕 — Global Settings)
        // =========================================================================

        public void ToggleLanguageDropdown()
        {
            if (IsLanguageDropdownOpen)
                CloseLanguageDropdownModal();
            else
                OpenLanguageDropdownModal();
        }

        public void OpenLanguageDropdownModal()
        {
            CloseOverwriteModal();
            ClosePartnerDisplayDropdown();
            RebuildLanguageModalOptions();
            if (languageModalRoot != null)
                languageModalRoot.SetActive(true);
            PositionLanguageDropdownPanel();
            RefreshLanguageDropdownChevron();
        }

        public void CloseLanguageDropdownModal()
        {
            if (languageModalRoot != null)
                languageModalRoot.SetActive(false);
            RefreshLanguageDropdownChevron();
        }

        private void PositionLanguageDropdownPanel()
        {
            if (languageDropdownPanel == null || languageDropdownButton == null || languageModalRoot == null)
                return;

            RectTransform overlayRt = languageModalRoot.GetComponent<RectTransform>();
            RectTransform btnRt = languageDropdownButton.GetComponent<RectTransform>();
            if (overlayRt == null || btnRt == null)
                return;

            Canvas.ForceUpdateCanvases();

            Vector3[] corners = new Vector3[4];
            btnRt.GetWorldCorners(corners);
            // corners[0] = bottom-left, corners[3] = bottom-right in world space
            Vector3 localBL = overlayRt.InverseTransformPoint(corners[0]);
            Vector3 localBR = overlayRt.InverseTransformPoint(corners[3]);

            float btnWidth = Mathf.Max(200f, Mathf.Abs(localBR.x - localBL.x));
            int itemCount = Mathf.Max(1, _spawnedLanguageOptionObjects.Count);
            const float rowHeight = 46f;
            const float rowSpacing = 4f;
            const float verticalPad = 12f; // 6 px top + 6 px bottom
            const float maxListHeight = 254f; // ~5 items visible without scrolling; scrolls cleanly if more
            float panelHeight = Mathf.Min(maxListHeight, verticalPad + itemCount * rowHeight + Mathf.Max(0, itemCount - 1) * rowSpacing);

            Vector2 anchorOrigin = overlayRt.rect.center;
            languageDropdownPanel.anchorMin = new Vector2(0.5f, 0.5f);
            languageDropdownPanel.anchorMax = new Vector2(0.5f, 0.5f);
            languageDropdownPanel.pivot = new Vector2(0f, 1f);
            languageDropdownPanel.sizeDelta = new Vector2(btnWidth, panelHeight);
            languageDropdownPanel.anchoredPosition = new Vector2(localBL.x - anchorOrigin.x, localBL.y - anchorOrigin.y - 4f);
        }

        private void RefreshLanguageDropdownChevron()
        {
            if (languageDropdownChevronLabel != null)
                languageDropdownChevronLabel.text = IsLanguageDropdownOpen ? "▲" : "▼";
        }

        public void SelectLanguage(string languageCode)
        {
            string requested = string.IsNullOrWhiteSpace(languageCode)
                ? UiLocalizationManager.DefaultLanguageCode
                : languageCode.Trim();

            UiLocalizationManager.SelectLanguage(requested);
            string resolved = UiLocalizationManager.ActiveLanguageCode;
            bool changed = !string.Equals(ActiveLanguageCode, resolved, StringComparison.OrdinalIgnoreCase);
            ActiveLanguageCode = resolved;

            CloseLanguageDropdownModal();
            RefreshLanguageAndSubtitleVisuals();
            OnLanguageChanged?.Invoke(ActiveLanguageCode);

            if (changed || _globalSettings == null || !_globalSettings.hasData ||
                string.IsNullOrWhiteSpace(_globalSettings.languageCode) || !_globalSettings.hasSubtitleSetting)
                SaveGlobalSettingsIfAllowed();
        }

        public void ToggleSubtitles()
        {
            SetSubtitlesEnabled(!SubtitlesEnabled);
        }

        public void SetSubtitlesEnabled(bool enabled)
        {
            bool changed = SubtitlesEnabled != enabled;
            SubtitlesEnabled = enabled;
            RefreshLanguageAndSubtitleVisuals();
            OnSubtitlesEnabledChanged?.Invoke(SubtitlesEnabled);

            if (changed || _globalSettings == null || !_globalSettings.hasData ||
                string.IsNullOrWhiteSpace(_globalSettings.languageCode) || !_globalSettings.hasSubtitleSetting)
                SaveGlobalSettingsIfAllowed();
        }

        private void RebuildLanguageModalOptions()
        {
            for (int i = 0; i < _spawnedLanguageOptionObjects.Count; i++)
            {
                if (_spawnedLanguageOptionObjects[i] != null)
                {
                    if (Application.isPlaying) Destroy(_spawnedLanguageOptionObjects[i]);
                    else DestroyImmediate(_spawnedLanguageOptionObjects[i]);
                }
            }
            _spawnedLanguageOptionObjects.Clear();

            if (languageOptionsContainer == null || languageOptionTemplate == null)
                return;

            languageOptionTemplate.SetActive(false);
            IReadOnlyList<LanguageOptionInfo> langs = UiLocalizationManager.AvailableLanguages;
            string currentCode = UiLocalizationManager.ActiveLanguageCode;

            for (int i = 0; i < langs.Count; i++)
            {
                LanguageOptionInfo info = langs[i];
                GameObject rowGo = Instantiate(languageOptionTemplate, languageOptionsContainer, worldPositionStays: false);
                rowGo.name = $"LanguageOption_{info.Code}";
                rowGo.SetActive(true);
                _spawnedLanguageOptionObjects.Add(rowGo);

                bool isActive = string.Equals(info.Code, currentCode, StringComparison.OrdinalIgnoreCase);
                Image bg = rowGo.GetComponent<Image>();
                if (bg != null) bg.color = isActive ? ColActiveBg : ColInactiveBg;

                Transform bdrTf = rowGo.transform.Find("Border");
                Image bdr = bdrTf != null ? bdrTf.GetComponent<Image>() : null;
                if (bdr != null) bdr.color = isActive ? ColActiveBorder : ColInactiveBorder;

                Transform lblTf = rowGo.transform.Find("Label");
                TMP_Text lbl = lblTf != null ? lblTf.GetComponent<TMP_Text>() : rowGo.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null)
                {
                    lbl.text = info.DisplayName;
                    lbl.color = isActive ? ColActiveText : ColInactiveText;
                }

                Button btn = rowGo.GetComponent<Button>();
                if (btn != null)
                {
                    string capturedCode = info.Code;
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(() => SelectLanguage(capturedCode));
                }
            }
        }

        public void ApplyDeviceSyncSettingsToScene()
        {
            if (IsDeviceSyncOmitted)
            {
                IsDeviceConnected = false;
                IsDeviceRunning = false;
                _lastLiveMfpConnected = false;
                if (Application.isPlaying)
                {
                    AutoResolveMfpBridgeIfNeeded();
                    if (mfpAnimationBridge != null)
                    {
                        mfpAnimationBridge.SetMotionOutputEnabled(false);
                        mfpAnimationBridge.enabled = false;
                    }
                    if (mfpWebSocketServer != null)
                    {
                        mfpWebSocketServer.StopServer();
                        mfpWebSocketServer.enabled = false;
                    }
                    if (mfpUdpReceiver != null)
                    {
                        mfpUdpReceiver.StopReceiver();
                        mfpUdpReceiver.enabled = false;
                    }
                }
                return;
            }

            AutoResolveMfpBridgeIfNeeded();

            if (mfpAnimationBridge != null)
            {
                mfpAnimationBridge.SetDelayOffsetMs(DeviceDelayMs);
                mfpAnimationBridge.SetMotionOutputEnabled(IsDeviceRunning);
            }

            // Always keep MFP WebSocket + UDP listening in PlayMode so MultiFunPlayer can connect anytime
            // without a manual connect button. Never open sockets during EditMode verification.
            if (!Application.isPlaying)
                return;

            if (mfpWebSocketServer != null && !mfpWebSocketServer.IsRunning)
                mfpWebSocketServer.StartServer();
            if (mfpUdpReceiver != null && !mfpUdpReceiver.IsRunning)
                mfpUdpReceiver.StartReceiver();
        }

        private void SyncLiveMfpConnectionStatus(bool forceRefresh)
        {
            if (IsDeviceSyncOmitted)
            {
                IsDeviceConnected = false;
                _lastLiveMfpConnected = false;
                return;
            }

            AutoResolveMfpBridgeIfNeeded();
            bool liveConnected =
                (mfpWebSocketServer != null && mfpWebSocketServer.IsClientConnected) ||
                (mfpAnimationBridge != null && mfpAnimationBridge.IsIntifaceDeviceConnected);
            if (forceRefresh || liveConnected != _lastLiveMfpConnected || IsDeviceConnected != liveConnected)
            {
                _lastLiveMfpConnected = liveConnected;
                IsDeviceConnected = liveConnected;
                RefreshDeviceVisuals();
            }
        }

        private void AutoResolveMfpBridgeIfNeeded()
        {
            if (mfpWebSocketServer == null)
                mfpWebSocketServer = FindFirstObjectByType<MfpOfsWebSocketServer>(FindObjectsInactive.Include);
            if (mfpUdpReceiver == null)
                mfpUdpReceiver = FindFirstObjectByType<MfpTCodeUdpReceiver>(FindObjectsInactive.Include);
            if (mfpAnimationBridge == null)
                mfpAnimationBridge = FindFirstObjectByType<MfpAnimationBridge>(FindObjectsInactive.Include);
        }

        public void ResetTab3SettingsToDefaults()
        {
            CloseOverwriteModal();
            CloseLanguageDropdownModal();
            ClosePartnerDisplayDropdown();
            ApplyDefaultTab3ValuesInternal(applyToScene: true, applySavedGlobalSettings: false);
            SaveGlobalSettingsIfAllowed();
            RefreshAllVisuals();
        }

        private void ApplyDefaultTab3ValuesInternal(bool applyToScene, bool applySavedGlobalSettings)
        {
            EyeGazeEnabled = DefaultEyeGazeEnabled;
            ActivePartnerDisplayMode = DefaultPartnerDisplayMode;
            BrightnessLevel = DefaultBrightnessLevel;
            if (applySavedGlobalSettings && _globalSettings != null && _globalSettings.hasData)
            {
                ShaderQualityIndex = IsQualityLockedToLow
                    ? QuestLockedQualityIndex
                    : Mathf.Clamp(_globalSettings.shaderQualityIndex, 0, QualityStageCount - 1);
                MainVolumePercent = Mathf.Clamp(_globalSettings.mainVolumePercent, 0, 100);
                VoiceVolumePercent = Mathf.Clamp(_globalSettings.voiceVolumePercent, 0, 100);
                SeVolumePercent = Mathf.Clamp(_globalSettings.seVolumePercent, 0, 100);
                ActiveLanguageCode = string.IsNullOrWhiteSpace(_globalSettings.languageCode)
                    ? UiLocalizationManager.DefaultLanguageCode
                    : _globalSettings.languageCode.Trim();
                SubtitlesEnabled = _globalSettings.hasSubtitleSetting ? _globalSettings.subtitlesEnabled : DefaultSubtitlesEnabled;
            }
            else
            {
                ShaderQualityIndex = EffectiveDefaultQualityIndex;
                MainVolumePercent = DefaultMainVolume;
                VoiceVolumePercent = DefaultVoiceVolume;
                SeVolumePercent = DefaultSeVolume;
                ActiveLanguageCode = UiLocalizationManager.DefaultLanguageCode;
                SubtitlesEnabled = DefaultSubtitlesEnabled;
            }
            VoiceIntervalMinSec = DefaultVoiceIntervalMinSec;
            VoiceIntervalMaxSec = DefaultVoiceIntervalMaxSec;
            IsDeviceConnected = !IsDeviceSyncOmitted && Application.isPlaying && (
                (mfpWebSocketServer != null && mfpWebSocketServer.IsClientConnected) ||
                (mfpAnimationBridge != null && mfpAnimationBridge.IsIntifaceDeviceConnected));
            IsDeviceRunning = false;
            DeviceDelayMs = DefaultDeviceDelayMs;

            if (applyToScene)
            {
                UiLocalizationManager.SelectLanguage(ActiveLanguageCode);
                ActiveLanguageCode = UiLocalizationManager.ActiveLanguageCode;
                OnLanguageChanged?.Invoke(ActiveLanguageCode);
                OnSubtitlesEnabledChanged?.Invoke(SubtitlesEnabled);
                ApplyAllEnvironmentSettingsToScene();
            }
        }

        private void ApplyGlobalSettingsRecordToRuntime(GlobalSettingsRecord rec, bool applyToScene)
        {
            if (rec == null || !rec.hasData)
                return;

            _suppressGlobalSave = true;
            try
            {
                MainVolumePercent = Mathf.Clamp(rec.mainVolumePercent, 0, 100);
                VoiceVolumePercent = Mathf.Clamp(rec.voiceVolumePercent, 0, 100);
                SeVolumePercent = Mathf.Clamp(rec.seVolumePercent, 0, 100);
                ShaderQualityIndex = IsQualityLockedToLow
                    ? QuestLockedQualityIndex
                    : Mathf.Clamp(rec.shaderQualityIndex, 0, QualityStageCount - 1);
                ActiveLanguageCode = string.IsNullOrWhiteSpace(rec.languageCode)
                    ? UiLocalizationManager.DefaultLanguageCode
                    : rec.languageCode.Trim();
                SubtitlesEnabled = rec.hasSubtitleSetting ? rec.subtitlesEnabled : DefaultSubtitlesEnabled;
                if (applyToScene)
                {
                    UiLocalizationManager.SelectLanguage(ActiveLanguageCode);
                    ActiveLanguageCode = UiLocalizationManager.ActiveLanguageCode;
                    OnLanguageChanged?.Invoke(ActiveLanguageCode);
                    OnSubtitlesEnabledChanged?.Invoke(SubtitlesEnabled);
                    ApplyShaderQualityToScene();
                    NotifyEffectiveVoiceVolumeChanged();
                    NotifyEffectiveSeVolumeChanged();
                }
            }
            finally
            {
                _suppressGlobalSave = false;
            }
        }

        // =========================================================================
        // SCENE BINDING & LIVE LIGHTING / SHADER / EYE-GAZE EXECUTION
        // =========================================================================

        public void BindSceneCharacter(GameObject characterRoot)
        {
            _boundCharacterRoot = characterRoot;
            _characterSsrtRenderers.Clear();

            if (_boundCharacterRoot != null)
            {
                _faceController = _boundCharacterRoot.GetComponent<CharacterFaceExpressionController>()
                               ?? _boundCharacterRoot.GetComponentInChildren<CharacterFaceExpressionController>(true);
                _kneelCtrl = _boundCharacterRoot.GetComponentInChildren<KneelUprightPartnerController>(true);
                _kneel02Ctrl = _boundCharacterRoot.GetComponentInChildren<Kneel02PartnerController>(true);
                _seizaCtrl = _boundCharacterRoot.GetComponentInChildren<SeizaSupinePartnerController>(true);
                _forearmCtrl = _boundCharacterRoot.GetComponentInChildren<ForearmLegGrabPartnerController>(true);
                _allFoursCtrl = _boundCharacterRoot.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
                _supineCtrl = _boundCharacterRoot.GetComponentInChildren<SupineStraddlePartnerController>(true);

                CollectCharacterSsrtRenderers();
            }
            else
            {
                _faceController = null;
                _kneelCtrl = null;
                _kneel02Ctrl = null;
                _seizaCtrl = null;
                _forearmCtrl = null;
                _allFoursCtrl = null;
                _supineCtrl = null;
            }

            BindAppearanceEventsIfPossible();
            AutoResolveSceneEnvironmentIfNeeded();
            ApplyAllEnvironmentSettingsToScene();
        }

        public void ApplyAllEnvironmentSettingsToScene()
        {
            ApplyEyeGazeToCharacter(snapImmediate: !Application.isPlaying);
            ApplyPartnerDisplayModeToScene();
            ApplyBrightnessToScene();
            ApplyShaderQualityToScene();
            NotifyEffectiveVoiceVolumeChanged();
            NotifyEffectiveSeVolumeChanged();
            NotifyVoiceIntervalRangeChanged();
            ApplyDeviceSyncSettingsToScene();
        }

        private void AutoResolveSceneEnvironmentIfNeeded()
        {
            if (_boundCharacterRoot == null && menuController != null && menuController.TargetAnimator != null)
            {
                _boundCharacterRoot = menuController.TargetAnimator.gameObject;
                _faceController = _boundCharacterRoot.GetComponentInChildren<CharacterFaceExpressionController>(true);
                _kneelCtrl = _boundCharacterRoot.GetComponentInChildren<KneelUprightPartnerController>(true);
                _kneel02Ctrl = _boundCharacterRoot.GetComponentInChildren<Kneel02PartnerController>(true);
                _seizaCtrl = _boundCharacterRoot.GetComponentInChildren<SeizaSupinePartnerController>(true);
                _forearmCtrl = _boundCharacterRoot.GetComponentInChildren<ForearmLegGrabPartnerController>(true);
                _allFoursCtrl = _boundCharacterRoot.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
                _supineCtrl = _boundCharacterRoot.GetComponentInChildren<SupineStraddlePartnerController>(true);
                CollectCharacterSsrtRenderers();
            }

            if (studioKeyLight == null || studioFillLight == null)
            {
                Light[] lights = FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] == null) continue;
                    if (studioKeyLight == null && string.Equals(lights[i].gameObject.name, "StudioKeyLight", StringComparison.Ordinal))
                        studioKeyLight = lights[i];
                    else if (studioFillLight == null && string.Equals(lights[i].gameObject.name, "StudioFillLight", StringComparison.Ordinal))
                        studioFillLight = lights[i];
                }
            }

            if (mapStageController == null)
                mapStageController = FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);

            if (bounceCameraRig == null)
                bounceCameraRig = FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);

            if (targetMainCamera == null)
                targetMainCamera = Camera.main;

            if (_mapReflectionProbe == null)
            {
                if (mapStageController != null && mapStageController.MapTransform != null)
                    _mapReflectionProbe = mapStageController.MapTransform.GetComponentInChildren<ReflectionProbe>(true);
                if (_mapReflectionProbe == null)
                    _mapReflectionProbe = FindFirstObjectByType<ReflectionProbe>(FindObjectsInactive.Include);
            }

            if (_realisticGlobalVolume == null)
            {
                Volume[] vols = FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < vols.Length; i++)
                {
                    if (vols[i] == null) continue;
                    if (string.Equals(vols[i].gameObject.name, "RealisticGlobalVolume", StringComparison.Ordinal))
                    {
                        _realisticGlobalVolume = vols[i];
                        break;
                    }
                }
                if (_realisticGlobalVolume == null)
                {
                    for (int i = 0; i < vols.Length; i++)
                    {
                        if (vols[i] != null && vols[i].isGlobal)
                        {
                            _realisticGlobalVolume = vols[i];
                            break;
                        }
                    }
                }
                if (_realisticGlobalVolume != null && _originalVolumeProfile == null && _realisticGlobalVolume.sharedProfile != _runtimeVolumeProfile)
                    _originalVolumeProfile = _realisticGlobalVolume.sharedProfile;
            }

            AutoResolveMfpBridgeIfNeeded();
            CacheMapStageRenderers();
        }

        private void CollectCharacterSsrtRenderers()
        {
            _characterSsrtRenderers.Clear();
            _characterSsrtIsHair.Clear();
            _characterSsrtIsBody.Clear();
            if (_boundCharacterRoot == null) return;

            Renderer[] allRenderers = _boundCharacterRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                bool hasSsrt = false;
                bool isHair = false;
                bool isBody = false;
                string goName = r.gameObject.name;

                if (goName.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    goName.IndexOf("kiriha", StringComparison.OrdinalIgnoreCase) >= 0)
                    isHair = true;
                if (goName.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                    isBody = true;

                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;
                    if (mat.HasProperty(IdSsrtMenuQuality) || mat.HasProperty(IdFakeBounceStrength))
                        hasSsrt = true;
                    string mn = mat.name;
                    if (mn.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("kiriha", StringComparison.OrdinalIgnoreCase) >= 0)
                        isHair = true;
                    if (mn.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                        isBody = true;
                }

                // Also walk parent hierarchy for Kiriha hairstyle roots (e.g. Kiriha25_*)
                if (!isHair)
                {
                    Transform p = r.transform.parent;
                    while (p != null && p != _boundCharacterRoot.transform)
                    {
                        string pn = p.name;
                        if (pn.IndexOf("hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            pn.IndexOf("kiriha", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            isHair = true;
                            break;
                        }
                        p = p.parent;
                    }
                }

                if (hasSsrt)
                {
                    _characterSsrtRenderers.Add(r);
                    _characterSsrtIsHair.Add(isHair);
                    _characterSsrtIsBody.Add(isBody && !isHair);
                }
            }
        }

        private void CacheMapStageRenderers()
        {
            _mapRoomRenderers.Clear();
            _mapSkyRenderers.Clear();
            _mapLightRenderers.Clear();

            if (mapStageController == null || mapStageController.MapTransform == null)
                return;

            MeshRenderer[] mrs = mapStageController.MapTransform.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if (mr == null) continue;
                string rn = mr.gameObject.name;
                if (rn.IndexOf("sky", StringComparison.OrdinalIgnoreCase) >= 0)
                    _mapSkyRenderers.Add(mr);
                else if (rn.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0)
                    _mapLightRenderers.Add(mr);
                else if (rn.IndexOf("rien", StringComparison.OrdinalIgnoreCase) < 0)
                    _mapRoomRenderers.Add(mr);
            }
        }

        private void ApplyEyeGazeToCharacter(bool snapImmediate)
        {
            AutoResolveSceneEnvironmentIfNeeded();

            // Lock Milltina's face/head orientation strictly to the current motion's partner-eye baseline
            // (never rotating her neck/head to chase live camera movement).
            if (_kneelCtrl != null) _kneelCtrl.followCameraWithHead = false;
            if (_kneel02Ctrl != null) _kneel02Ctrl.followCameraWithHead = false;
            if (_seizaCtrl != null) _seizaCtrl.followCameraWithHead = false;
            if (_forearmCtrl != null) _forearmCtrl.followCameraWithHead = false;
            if (_allFoursCtrl != null) _allFoursCtrl.followCameraWithHead = false;
            if (_supineCtrl != null) _supineCtrl.followCameraWithHead = false;

            if (_faceController != null)
                _faceController.SetCameraEyeGazeEnabled(EyeGazeEnabled, snapImmediate);
        }

        public void ApplyPartnerDisplayModeToScene()
        {
            AutoResolveSceneEnvironmentIfNeeded();

            // Per user spec (2027-01-01 review Decision 1 -> Choice C):
            // Partner Display Mode (Normal / Translucent / Hidden) controls ONLY the partner body mesh;
            // RuntimePlugVisualController remains intentionally opaque & unchanged across all modes.
            bool showPartnerMesh = ActivePartnerDisplayMode != PartnerDisplayMode.Hidden;
            if (_kneelCtrl != null) _kneelCtrl.SetShowPartnerMeshInPlayMode(showPartnerMesh);
            if (_kneel02Ctrl != null) _kneel02Ctrl.SetShowPartnerMeshInPlayMode(showPartnerMesh);
            if (_seizaCtrl != null) _seizaCtrl.SetShowPartnerMeshInPlayMode(showPartnerMesh);
            if (_forearmCtrl != null) _forearmCtrl.SetShowPartnerMeshInPlayMode(showPartnerMesh);
            if (_allFoursCtrl != null) _allFoursCtrl.SetShowPartnerMeshInPlayMode(showPartnerMesh);
            if (_supineCtrl != null) _supineCtrl.SetShowPartnerMeshInPlayMode(showPartnerMesh);

            ApplyPartnerMaterialOverrideOnAllKnownInstances();
        }

        private GameObject ResolveCurrentActivePartnerInstance()
        {
            if (_seizaCtrl != null && _seizaCtrl.ActivePartnerInstance != null) return _seizaCtrl.ActivePartnerInstance;
            if (_forearmCtrl != null && _forearmCtrl.ActivePartnerInstance != null) return _forearmCtrl.ActivePartnerInstance;
            if (_kneel02Ctrl != null && _kneel02Ctrl.ActivePartnerInstance != null) return _kneel02Ctrl.ActivePartnerInstance;
            if (_kneelCtrl != null && _kneelCtrl.ActivePartnerInstance != null) return _kneelCtrl.ActivePartnerInstance;
            if (_allFoursCtrl != null && _allFoursCtrl.ActivePartnerInstance != null) return _allFoursCtrl.ActivePartnerInstance;
            if (_supineCtrl != null && _supineCtrl.ActivePartnerInstance != null) return _supineCtrl.ActivePartnerInstance;
            return null;
        }

        private void SyncLivePartnerDisplayIfChanged()
        {
            GameObject activeInst = ResolveCurrentActivePartnerInstance();
            if (activeInst != _lastStyledPartnerInstance || ActivePartnerDisplayMode != _lastStyledPartnerMode)
            {
                ApplyPartnerDisplayModeToScene();
            }
        }

        private void ApplyPartnerMaterialOverrideOnAllKnownInstances()
        {
            if (_partnerRendererBackups.Count > 0)
            {
                _deadPartnerRendererKeys.Clear();
                foreach (var kv in _partnerRendererBackups)
                {
                    if (kv.Key == null)
                        _deadPartnerRendererKeys.Add(kv.Key);
                }
                for (int i = 0; i < _deadPartnerRendererKeys.Count; i++)
                    _partnerRendererBackups.Remove(_deadPartnerRendererKeys[i]);
            }

            ApplyPartnerMaterialOverrideOnInstance(_kneelCtrl != null ? _kneelCtrl.ActivePartnerInstance : null);
            ApplyPartnerMaterialOverrideOnInstance(_kneel02Ctrl != null ? _kneel02Ctrl.ActivePartnerInstance : null);
            ApplyPartnerMaterialOverrideOnInstance(_seizaCtrl != null ? _seizaCtrl.ActivePartnerInstance : null);
            ApplyPartnerMaterialOverrideOnInstance(_forearmCtrl != null ? _forearmCtrl.ActivePartnerInstance : null);
            ApplyPartnerMaterialOverrideOnInstance(_allFoursCtrl != null ? _allFoursCtrl.ActivePartnerInstance : null);
            ApplyPartnerMaterialOverrideOnInstance(_supineCtrl != null ? _supineCtrl.ActivePartnerInstance : null);

            _lastStyledPartnerInstance = ResolveCurrentActivePartnerInstance();
            _lastStyledPartnerMode = ActivePartnerDisplayMode;
        }

        private void ApplyPartnerMaterialOverrideOnInstance(GameObject partnerInst)
        {
            if (partnerInst == null)
                return;

            Renderer[] renderers = partnerInst.GetComponentsInChildren<Renderer>(true);
            bool useTranslucent = ActivePartnerDisplayMode == PartnerDisplayMode.Translucent && partnerTranslucentMaterial != null;
            bool visible = ActivePartnerDisplayMode != PartnerDisplayMode.Hidden;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                if (!_partnerRendererBackups.TryGetValue(r, out PartnerRendererBackup backup))
                {
                    Material[] currentMats = r.sharedMaterials;
                    var copy = new Material[currentMats != null ? currentMats.Length : 0];
                    if (currentMats != null)
                        Array.Copy(currentMats, copy, currentMats.Length);
                    backup = new PartnerRendererBackup
                    {
                        originalMaterials = copy,
                        originalShadowCasting = r.shadowCastingMode
                    };
                    _partnerRendererBackups[r] = backup;
                }

                if (useTranslucent)
                {
                    int slotCount = Mathf.Max(1, backup.originalMaterials != null ? backup.originalMaterials.Length : 1);
                    Material[] cur = r.sharedMaterials;
                    bool needsSwap = cur == null || cur.Length != slotCount;
                    if (!needsSwap)
                    {
                        for (int m = 0; m < slotCount; m++)
                        {
                            if (cur[m] != partnerTranslucentMaterial)
                            {
                                needsSwap = true;
                                break;
                            }
                        }
                    }
                    if (needsSwap)
                    {
                        var transMats = new Material[slotCount];
                        for (int m = 0; m < slotCount; m++) transMats[m] = partnerTranslucentMaterial;
                        r.sharedMaterials = transMats;
                    }
                    r.shadowCastingMode = ShadowCastingMode.Off;
                }
                else
                {
                    if (backup.originalMaterials != null && backup.originalMaterials.Length > 0)
                    {
                        Material[] cur = r.sharedMaterials;
                        bool needsRestore = cur == null || cur.Length != backup.originalMaterials.Length;
                        if (!needsRestore)
                        {
                            for (int m = 0; m < backup.originalMaterials.Length; m++)
                            {
                                if (cur[m] != backup.originalMaterials[m])
                                {
                                    needsRestore = true;
                                    break;
                                }
                            }
                        }
                        if (needsRestore)
                            r.sharedMaterials = backup.originalMaterials;
                    }
                    r.shadowCastingMode = backup.originalShadowCasting;
                }

                if (r.enabled != visible)
                    r.enabled = visible;
            }
        }

        private void ApplyBrightnessToScene()
        {
            AutoResolveSceneEnvironmentIfNeeded();

            // 1: 真夜中・ごく微かな月明かり (Grazing dim moonlight, preserves silhouette & skin micro-grain)
            // 2: 真夜中・少し強めの月明かり (Grazing moonlight with cool bounce)
            // 3: 夕日が差し込んで少し薄暗いイメージ (Golden-hour oblique window sunlight + warm lamp)
            // 4: 昼間というイメージ (Realistic oblique window daylight baseline + HDR warm lamp)
            Color keyColor, fillColor, ambSky, ambEq, ambGnd, roomTint, skyTint, lampTint, camBg;
            float keyIntensity, fillIntensity, reflectionIntensity, keyShadowStrength;
            Vector3 keyEuler;

            switch (BrightnessLevel)
            {
                case 1:
                    keyColor = new Color(0.46f, 0.59f, 0.88f, 1f);
                    keyIntensity = 0.18f;
                    keyEuler = new Vector3(23f, 136f, 0f);
                    keyShadowStrength = 0.52f;
                    fillColor = new Color(0.14f, 0.20f, 0.38f, 1f);
                    fillIntensity = 0.04f;
                    ambSky = new Color(0.052f, 0.070f, 0.135f, 1f);
                    ambEq = new Color(0.036f, 0.048f, 0.090f, 1f);
                    ambGnd = new Color(0.016f, 0.022f, 0.044f, 1f);
                    roomTint = new Color(0.090f, 0.112f, 0.185f, 1f);
                    skyTint = new Color(0.065f, 0.095f, 0.210f, 1f);
                    lampTint = new Color(0.080f, 0.096f, 0.150f, 1f);
                    camBg = new Color(0.012f, 0.016f, 0.032f, 1f);
                    reflectionIntensity = 0.12f;
                    break;

                case 2:
                    keyColor = new Color(0.54f, 0.68f, 0.96f, 1f);
                    keyIntensity = 0.38f;
                    keyEuler = new Vector3(24f, 134f, 0f);
                    keyShadowStrength = 0.64f;
                    fillColor = new Color(0.22f, 0.30f, 0.52f, 1f);
                    fillIntensity = 0.08f;
                    ambSky = new Color(0.105f, 0.135f, 0.235f, 1f);
                    ambEq = new Color(0.072f, 0.092f, 0.160f, 1f);
                    ambGnd = new Color(0.036f, 0.046f, 0.082f, 1f);
                    roomTint = new Color(0.17f, 0.21f, 0.32f, 1f);
                    skyTint = new Color(0.13f, 0.18f, 0.36f, 1f);
                    lampTint = new Color(0.16f, 0.19f, 0.28f, 1f);
                    camBg = new Color(0.026f, 0.036f, 0.066f, 1f);
                    reflectionIntensity = 0.22f;
                    break;

                case 3:
                    keyColor = new Color(1.00f, 0.67f, 0.40f, 1f);
                    keyIntensity = 1.02f;
                    keyEuler = new Vector3(17f, 126f, 0f);
                    keyShadowStrength = 0.80f;
                    fillColor = new Color(0.48f, 0.42f, 0.62f, 1f);
                    fillIntensity = 0.20f;
                    ambSky = new Color(0.38f, 0.28f, 0.31f, 1f);
                    ambEq = new Color(0.28f, 0.20f, 0.19f, 1f);
                    ambGnd = new Color(0.13f, 0.10f, 0.11f, 1f);
                    roomTint = new Color(0.70f, 0.52f, 0.42f, 1f);
                    skyTint = new Color(1.04f, 0.60f, 0.38f, 1f);
                    lampTint = new Color(1.10f, 0.78f, 0.54f, 1f);
                    camBg = new Color(0.11f, 0.08f, 0.075f, 1f);
                    reflectionIntensity = 0.48f;
                    break;

                default: // 4: 昼間 (Realistic window daylight baseline)
                    keyColor = new Color(1.00f, 0.96f, 0.91f, 1f);
                    keyIntensity = 1.38f;
                    keyEuler = new Vector3(34f, 132f, 0f);
                    keyShadowStrength = 0.86f;
                    fillColor = new Color(0.76f, 0.84f, 0.98f, 1f);
                    fillIntensity = 0.26f;
                    ambSky = new Color(0.48f, 0.46f, 0.44f, 1f);
                    ambEq = new Color(0.31f, 0.29f, 0.28f, 1f);
                    ambGnd = new Color(0.15f, 0.14f, 0.13f, 1f);
                    roomTint = Color.white;
                    skyTint = new Color(1.06f, 1.04f, 1.02f, 1f);
                    lampTint = new Color(1.22f, 1.15f, 1.00f, 1f);
                    camBg = new Color(0.135f, 0.120f, 0.108f, 1f);
                    reflectionIntensity = 1.00f;
                    break;
            }

            LastAppliedRoomTint = roomTint;

            if (studioKeyLight != null)
            {
                studioKeyLight.color = keyColor;
                studioKeyLight.intensity = keyIntensity;
                studioKeyLight.shadowStrength = keyShadowStrength;
                studioKeyLight.transform.rotation = Quaternion.Euler(keyEuler);
            }

            if (studioFillLight != null)
            {
                studioFillLight.color = fillColor;
                studioFillLight.intensity = fillIntensity;
            }

            if (studioKeyLight != null || studioFillLight != null || (_mapRoomRenderers.Count > 0))
            {
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = ambSky;
                RenderSettings.ambientEquatorColor = ambEq;
                RenderSettings.ambientGroundColor = ambGnd;
                RenderSettings.reflectionIntensity = reflectionIntensity;
            }

            if (_mapReflectionProbe != null)
                _mapReflectionProbe.intensity = reflectionIntensity;

            if (targetMainCamera != null)
                targetMainCamera.backgroundColor = camBg;

            EnsureMpb();
            ApplyUnlitTintList(_mapRoomRenderers, roomTint);
            ApplyUnlitTintList(_mapSkyRenderers, skyTint);
            ApplyUnlitTintList(_mapLightRenderers, lampTint);

            if (bounceCameraRig != null)
            {
                bounceCameraRig.SetBackgroundColor(camBg);
                if (bounceCameraRig.isActiveAndEnabled)
                    bounceCameraRig.TriggerWarmup();
            }

            // Re-sync per-renderer shader MPB (dark-scene body glow guard & hair FakeBounce suppression for Brightness <= 3)
            ApplyShaderQualityToScene();
        }

        private void ApplyUnlitTintList(List<MeshRenderer> renderers, Color tint)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                mr.GetPropertyBlock(_sharedMpb);
                _sharedMpb.SetColor(IdBaseColor, tint);
                _sharedMpb.SetColor(IdLegacyColor, tint);
                mr.SetPropertyBlock(_sharedMpb);
            }
        }

        private void ApplyShaderQualityToScene(bool triggerBounceWarmup = true)
        {
            AutoResolveSceneEnvironmentIfNeeded();
            if (_boundCharacterRoot != null && _characterSsrtRenderers.Count == 0)
                CollectCharacterSsrtRenderers();

            int activeQuality = IsQualityLockedToLow
                ? QuestLockedQualityIndex
                : Mathf.Clamp(ShaderQualityIndex, 0, QualityStageCount - 1);
            ShaderQualityIndex = activeQuality;

            // 4 comprehensive graphics quality tiers:
            //   0 (低 / Quest 3 standalone fixed): Low URP (1.00x, 4x GMEM MSAA, 1024px Soft Low 4.5m, HDR/Post/Depth OFF, Opaque 4xBox, NativeRenderPass OFF, Full Mip, Aniso Enable) + RTAO OFF + Bounce OFF + Foveation OFF
            //   1 (中 / PC default):               Medium URP (1.00x, 4x MSAA, 1024px Soft Low 6m, HDR ON, Depth ON, Opaque 2xBilinear, Full Mip, Aniso Enable) + Tonemap/ColorAdj ON / Bloom OFF + RTAO Med (2x6) + Bounce 4F + Med Foveation
            //   2 (高 / High PCVR):                High URP (1.00x, 4x MSAA, 2048px Soft Med 8m, HDR ON, Depth ON, Opaque 2xBilinear, Full Mip, Aniso ForceOn) + Bloom Light (skip=2,max=4) + RTAO High (4x4) + Bounce 2F + Low Foveation
            //   3 (最高 / Current full baseline):  Quality URP Config (1.00x, 8x MSAA, 4096px Soft High 10m, HDR ON, Depth ON, Opaque 2xBilinear, Full Mip, Aniso ForceOn) + Bloom Full (skip=1,max=6) + RTAO VeryHigh (4x8) + Bounce 1F + Foveation OFF
            float menuQualityVal = activeQuality + 1f;
            float ssrtMenuOff;
            float bounceStrength;
            bool enableBounceRig;
            int bounceFramesPerStep;
            bool enableCameraHdr;
            bool enablePostProcessing;
            bool enableBloom;
            BloomDownscaleMode bloomDownscale;
            int bloomMaxIterations;
            LightShadows keyLightShadows;
            float foveatedLevel;

            switch (activeQuality)
            {
                case 0: // 低 (Quest 3 standalone fixed — crisp 1.00x + 4x GMEM MSAA + 1024px Soft Low shadow, HDR/Post/Depth/SSRT/Bounce OFF)
                    ssrtMenuOff = 1.0f;
                    bounceStrength = 0.0f;
                    enableBounceRig = false;
                    bounceFramesPerStep = 4;
                    enableCameraHdr = false;
                    enablePostProcessing = false;
                    enableBloom = false;
                    bloomDownscale = BloomDownscaleMode.Quarter;
                    bloomMaxIterations = 3;
                    keyLightShadows = LightShadows.Soft;
                    foveatedLevel = 0.0f; // Disabled on Quest 3 Vulkan (avoids Horizon OS + Unity 6 URP Adreno 740 Preemption Fault)
                    break;
                case 1: // 中 (PC default)
                    ssrtMenuOff = 0.0f;
                    bounceStrength = 0.30f;
                    enableBounceRig = true;
                    bounceFramesPerStep = 4;
                    enableCameraHdr = true;
                    enablePostProcessing = true;
                    enableBloom = false;
                    bloomDownscale = BloomDownscaleMode.Quarter;
                    bloomMaxIterations = 4;
                    keyLightShadows = LightShadows.Soft;
                    foveatedLevel = 0.50f;
                    break;
                case 2: // 高
                    ssrtMenuOff = 0.0f;
                    bounceStrength = 0.42f;
                    enableBounceRig = true;
                    bounceFramesPerStep = 2;
                    enableCameraHdr = true;
                    enablePostProcessing = true;
                    enableBloom = true;
                    bloomDownscale = BloomDownscaleMode.Quarter;
                    bloomMaxIterations = 4;
                    keyLightShadows = LightShadows.Soft;
                    foveatedLevel = 0.25f;
                    break;
                default: // 3: 最高 (Full current baseline preserved)
                    ssrtMenuOff = 0.0f;
                    bounceStrength = 0.46f;
                    enableBounceRig = true;
                    bounceFramesPerStep = 1;
                    enableCameraHdr = true;
                    enablePostProcessing = true;
                    enableBloom = true;
                    bloomDownscale = BloomDownscaleMode.Half;
                    bloomMaxIterations = 6;
                    keyLightShadows = LightShadows.Soft;
                    foveatedLevel = 0.0f;
                    break;
            }

            // 1) Switch Unity QualitySettings & URP asset (PlayMode or explicit EditMode diagnostic test only;
            //    avoids dirtying ProjectSettings/QualitySettings.asset during unrelated EditMode tools).
            ApplyUnityQualityLevelForTier(activeQuality);

            // 2) Sync Main Camera HDR / MSAA / Post-Processing / Depth override
            LastAppliedCameraHdr = enableCameraHdr;
            LastAppliedRenderPostProcessing = enablePostProcessing;
            bool allowSceneGraphicsMutation = Application.isPlaying || _allowUnityQualityLevelSwitchInEditMode;
            if (allowSceneGraphicsMutation && targetMainCamera != null)
            {
                targetMainCamera.allowHDR = enableCameraHdr;
                targetMainCamera.allowMSAA = true;
                var urpCam = targetMainCamera.GetComponent<UniversalAdditionalCameraData>();
                if (urpCam != null)
                {
                    urpCam.renderPostProcessing = enablePostProcessing;
                    urpCam.requiresDepthOption = activeQuality == 0
                        ? CameraOverrideOption.Off
                        : CameraOverrideOption.UsePipelineSettings;
                    urpCam.requiresColorOption = CameraOverrideOption.UsePipelineSettings;
                }
            }

            // 3) Sync Global Volume Bloom tier on a HideFlags.DontSave deep-cloned VolumeProfile (never mutates .asset on disk)
            ApplyVolumeBloomTier(enablePostProcessing && enableBloom, bloomDownscale, bloomMaxIterations, allowSceneGraphicsMutation);

            // 4) Sync main directional light shadow mode (Soft across all 4 tiers; Low uses 1024px Low PCF)
            LastAppliedKeyLightShadows = keyLightShadows;
            if (allowSceneGraphicsMutation && studioKeyLight != null && studioKeyLight.shadows != keyLightShadows)
                studioKeyLight.shadows = keyLightShadows;

            // 5) Brightness-aware lilSSRT / GPZ_lilSSRT MPB sync
            // - At Quality 低, _LilSSRTAOMenuOff = 1 skips depth RTAO raymarching completely (zero depth-pass cost on Quest 3).
            // - At Brightness <= 3, additive FakeBounce on hair would wash out the configured hair color as quality rises,
            //   so hair FakeBounce is locked to 0.0 across all 4 tiers.
            // - At Brightness 1..2, scale body/face FakeBounce down and ensure body Screen MatCap2nd obeys scene lighting
            //   so Milltina's body never self-glows in dark scenes.
            float bodyBounceScale = BrightnessLevel == 1 ? 0.10f : (BrightnessLevel == 2 ? 0.22f : (BrightnessLevel == 3 ? 0.55f : 1.00f));
            float effectiveBodyBounce = bounceStrength * bodyBounceScale;
            float effectiveHairBounce = BrightnessLevel <= 3 ? 0.0f : bounceStrength;
            float lightMinLimit = BrightnessLevel == 1 ? 0.015f : (BrightnessLevel == 2 ? 0.025f : (BrightnessLevel == 3 ? 0.04f : 0.05f));

            LastAppliedMenuQualityValue = menuQualityVal;
            LastAppliedSsrtMenuOff = ssrtMenuOff;
            LastAppliedFakeBounceStrength = effectiveBodyBounce;
            LastAppliedHairFakeBounceStrength = effectiveHairBounce;

            EnsureMpb();
            for (int i = 0; i < _characterSsrtRenderers.Count; i++)
            {
                Renderer r = _characterSsrtRenderers[i];
                if (r == null) continue;
                bool isHair = i < _characterSsrtIsHair.Count && _characterSsrtIsHair[i];
                bool isBody = i < _characterSsrtIsBody.Count && _characterSsrtIsBody[i];

                r.GetPropertyBlock(_sharedMpb);
                _sharedMpb.SetFloat(IdSsrtMenuOff, ssrtMenuOff);
                _sharedMpb.SetFloat(IdSsrtMenuQuality, menuQualityVal);
                _sharedMpb.SetFloat(IdFakeBounceStrength, isHair ? effectiveHairBounce : effectiveBodyBounce);
                _sharedMpb.SetFloat(IdLightMinLimit, lightMinLimit);
                if (isBody)
                {
                    _sharedMpb.SetFloat(IdMatCap2ndEnableLighting, 1.0f);
                    _sharedMpb.SetFloat(IdMatCap2ndShadowMask, 0.55f);
                }
                r.SetPropertyBlock(_sharedMpb);
            }

            if (bounceCameraRig != null)
            {
                bounceCameraRig.framesPerStep = bounceFramesPerStep;
                if (bounceCameraRig.enabled != enableBounceRig)
                    bounceCameraRig.enabled = enableBounceRig;
                if (enableBounceRig && triggerBounceWarmup)
                    bounceCameraRig.TriggerWarmup();
            }

            // 6) Sync OpenXR foveated rendering level (active XR display devices only; safe no-op on desktop/non-VR)
            ApplyXrFoveatedRenderingLevel(foveatedLevel);
        }

        private int ResolveUnityQualityLevelIndex(int tierIndex)
        {
            int clamped = Mathf.Clamp(tierIndex, 0, QualityStageCount - 1);
            string[] names = QualitySettings.names;
            if (names != null && names.Length > 0)
            {
                string targetName = QualityLevelTargetNames[clamped];
                for (int i = 0; i < names.Length; i++)
                {
                    if (string.Equals(names[i], targetName, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
                return Mathf.Clamp(QualityLevelFallbackIndices[clamped], 0, names.Length - 1);
            }
            return clamped;
        }

        private void ApplyUnityQualityLevelForTier(int tierIndex)
        {
            int targetIdx = ResolveUnityQualityLevelIndex(tierIndex);
            string[] names = QualitySettings.names;
            LastAppliedUnityQualityLevelIndex = targetIdx;
            LastAppliedUnityQualityLevelName = (names != null && targetIdx >= 0 && targetIdx < names.Length)
                ? names[targetIdx]
                : string.Empty;

            if (!Application.isPlaying && !_allowUnityQualityLevelSwitchInEditMode)
                return;

            if (QualitySettings.GetQualityLevel() != targetIdx)
                QualitySettings.SetQualityLevel(targetIdx, applyExpensiveChanges: true);

            // Always preserve 4-bone skinning across all quality tiers to prevent breast/limb mesh artifacts.
            if (QualitySettings.skinWeights != SkinWeights.FourBones)
                QualitySettings.skinWeights = SkinWeights.FourBones;
        }

        private void ApplyVolumeBloomTier(bool bloomEnabled, BloomDownscaleMode downscaleMode, int maxIterations, bool allowProfileMutation)
        {
            LastAppliedBloomEnabled = bloomEnabled;
            LastAppliedBloomMaxIterations = maxIterations;

            if (!allowProfileMutation || _realisticGlobalVolume == null)
                return;

            if (_originalVolumeProfile == null && _realisticGlobalVolume.sharedProfile != null && _realisticGlobalVolume.sharedProfile != _runtimeVolumeProfile)
                _originalVolumeProfile = _realisticGlobalVolume.sharedProfile;

            if (_originalVolumeProfile == null)
                return;

            if (_runtimeVolumeProfile == null)
            {
                _runtimeVolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                _runtimeVolumeProfile.name = _originalVolumeProfile.name + "_RuntimeClone";
                _runtimeVolumeProfile.hideFlags = HideFlags.DontSave;
                _runtimeVolumeComponents.Clear();

                List<VolumeComponent> srcComps = _originalVolumeProfile.components;
                if (srcComps != null)
                {
                    for (int i = 0; i < srcComps.Count; i++)
                    {
                        VolumeComponent src = srcComps[i];
                        if (src == null) continue;
                        VolumeComponent copy = Instantiate(src);
                        copy.name = src.name;
                        copy.hideFlags = HideFlags.DontSave;
                        _runtimeVolumeProfile.components.Add(copy);
                        _runtimeVolumeComponents.Add(copy);
                    }
                }
                _realisticGlobalVolume.sharedProfile = _runtimeVolumeProfile;
            }

            if (_runtimeVolumeProfile.TryGet<Bloom>(out Bloom bloom) && bloom != null)
            {
                bloom.active = bloomEnabled;
                bloom.downscale.overrideState = true;
                bloom.downscale.value = downscaleMode;
                bloom.maxIterations.overrideState = true;
                bloom.maxIterations.value = maxIterations;
            }
        }

        private void ApplyXrFoveatedRenderingLevel(float level01)
        {
            float clamped = Mathf.Clamp01(level01);
            LastAppliedFoveatedRenderingLevel = clamped;
            if (!Application.isPlaying)
                return;

            s_XrDisplaySubsystems.Clear();
            SubsystemManager.GetSubsystems(s_XrDisplaySubsystems);
            for (int i = 0; i < s_XrDisplaySubsystems.Count; i++)
            {
                XRDisplaySubsystem disp = s_XrDisplaySubsystems[i];
                if (disp == null || !disp.running) continue;
                try
                {
                    disp.foveatedRenderingLevel = clamped;
                }
                catch
                {
                    // Safe no-op on OpenXR runtimes that do not expose foveated rendering.
                }
            }
        }

        private void CacheQualityLayoutOriginsIfNeeded()
        {
            if (_qualityLayoutCached)
                return;
            if (qualitySectionRect == null || deviceSectionRect == null || scrollContentRect == null)
                return;

            _origQualitySectionY = qualitySectionRect.anchoredPosition.y;
            _origDeviceSectionY = deviceSectionRect.anchoredPosition.y;
            _origLanguageSectionY = languageSectionRect != null ? languageSectionRect.anchoredPosition.y : 0f;
            _origResetButtonY = resetButtonRect != null ? resetButtonRect.anchoredPosition.y : 0f;
            _origScrollContentHeight = scrollContentRect.sizeDelta.y;
            _qualityLayoutCached = true;
        }

        private void ApplyQualitySectionVisibilityLayout()
        {
            CacheQualityLayoutOriginsIfNeeded();
            bool hideQuality = IsQualityLockedToLow;
            bool hideDevice = IsDeviceSyncOmitted;

            if (qualitySectionRect != null && qualitySectionRect.gameObject.activeSelf == hideQuality)
                qualitySectionRect.gameObject.SetActive(!hideQuality);
            if (deviceSectionRect != null && deviceSectionRect.gameObject.activeSelf == hideDevice)
                deviceSectionRect.gameObject.SetActive(!hideDevice);

            if (!_qualityLayoutCached)
                return;

            float shiftForDevice = hideQuality ? Mathf.Abs(_origDeviceSectionY - _origQualitySectionY) : 0f;
            float shiftBelowDevice;
            if (hideQuality && hideDevice)
            {
                shiftBelowDevice = languageSectionRect != null
                    ? Mathf.Abs(_origLanguageSectionY - _origQualitySectionY)
                    : (shiftForDevice + deviceSectionRect.sizeDelta.y + 12f);
            }
            else if (hideQuality)
            {
                shiftBelowDevice = shiftForDevice;
            }
            else if (hideDevice)
            {
                shiftBelowDevice = languageSectionRect != null
                    ? Mathf.Abs(_origLanguageSectionY - _origDeviceSectionY)
                    : (deviceSectionRect.sizeDelta.y + 12f);
            }
            else
            {
                shiftBelowDevice = 0f;
            }

            if (deviceSectionRect != null)
                deviceSectionRect.anchoredPosition = new Vector2(deviceSectionRect.anchoredPosition.x, _origDeviceSectionY + shiftForDevice);
            if (languageSectionRect != null)
                languageSectionRect.anchoredPosition = new Vector2(languageSectionRect.anchoredPosition.x, _origLanguageSectionY + shiftBelowDevice);
            if (resetButtonRect != null)
                resetButtonRect.anchoredPosition = new Vector2(resetButtonRect.anchoredPosition.x, _origResetButtonY + shiftBelowDevice);
            if (scrollContentRect != null)
                scrollContentRect.sizeDelta = new Vector2(scrollContentRect.sizeDelta.x, Mathf.Max(526f, _origScrollContentHeight - shiftBelowDevice));

            // Demo Edition: hide Normal voice-interval card & voice subtitle switch (voices are idle-only)
            bool isDemo = DemoEditionPolicy.IsDemoEdition;
            if (voiceIntervalSectionRect != null && voiceIntervalSectionRect.gameObject.activeSelf == isDemo)
                voiceIntervalSectionRect.gameObject.SetActive(!isDemo);
            if (partnerDisplaySectionRect != null)
            {
                if (!_partnerDisplayLayoutCached)
                {
                    _origPartnerDisplayWidth = partnerDisplaySectionRect.sizeDelta.x;
                    _partnerDisplayLayoutCached = true;
                }
                float targetPartnerW = isDemo && scrollContentRect != null && scrollContentRect.rect.width > 400f
                    ? Mathf.Max(_origPartnerDisplayWidth, scrollContentRect.rect.width - partnerDisplaySectionRect.anchoredPosition.x)
                    : _origPartnerDisplayWidth;
                partnerDisplaySectionRect.sizeDelta = new Vector2(targetPartnerW, partnerDisplaySectionRect.sizeDelta.y);
            }
            if (subtitleSwitch.boxButton != null && subtitleSwitch.boxButton.gameObject.activeSelf == isDemo)
                subtitleSwitch.boxButton.gameObject.SetActive(!isDemo);
            if (languageSectionRect != null)
            {
                Transform subLbl = languageSectionRect.Find("SubtitleLabel");
                if (subLbl != null && subLbl.gameObject.activeSelf == isDemo)
                    subLbl.gameObject.SetActive(!isDemo);
            }
        }

        private void EnsureMpb()
        {
            if (_sharedMpb == null)
                _sharedMpb = new MaterialPropertyBlock();
        }

        private void BindAppearanceEventsIfPossible()
        {
            if (_appearanceEventsBound) return;
            CharacterAppearanceController app = menuController != null ? menuController.CharacterAppearance : GetComponent<CharacterAppearanceController>();
            if (app == null) return;
            app.OnOutfitPresetChanged += HandleCharacterAppearanceMutated;
            app.OnHairPresetChanged += HandleCharacterAppearanceMutated;
            app.OnBodyVariantChanged += HandleBodyVariantMutated;
            _appearanceEventsBound = true;
        }

        private void UnbindAppearanceEvents()
        {
            if (!_appearanceEventsBound) return;
            CharacterAppearanceController app = menuController != null ? menuController.CharacterAppearance : GetComponent<CharacterAppearanceController>();
            if (app != null)
            {
                app.OnOutfitPresetChanged -= HandleCharacterAppearanceMutated;
                app.OnHairPresetChanged -= HandleCharacterAppearanceMutated;
                app.OnBodyVariantChanged -= HandleBodyVariantMutated;
            }
            _appearanceEventsBound = false;
        }

        private void HandleCharacterAppearanceMutated(int _)
        {
            if (_characterSsrtRenderers.Count == 0)
                CollectCharacterSsrtRenderers();
            ApplyShaderQualityToScene(triggerBounceWarmup: false);
        }

        private void HandleBodyVariantMutated(int _, MilltinaNoBraBodyShape __)
        {
            CollectCharacterSsrtRenderers();
            ApplyShaderQualityToScene();
            ApplyEyeGazeToCharacter(snapImmediate: false);
        }

        // =========================================================================
        // PERSISTENCE (JSON under Application.persistentDataPath or test override)
        // =========================================================================

        private string ResolveSaveFilePath()
        {
            if (!string.IsNullOrEmpty(_customSaveFilePath))
                return _customSaveFilePath;
            return Path.Combine(Application.persistentDataPath, ActiveSaveFileName);
        }

        private void EnsureSlotArrayAllocated()
        {
            for (int i = 0; i < SaveSlotCount; i++)
            {
                if (_slots[i] == null)
                    _slots[i] = new SavedSlotRecord();
            }
        }

        private bool ShouldLoadGlobalSettingsFromDisk()
        {
            return Application.isPlaying || !string.IsNullOrEmpty(_customSaveFilePath);
        }

        private bool CanPersistGlobalSettings()
        {
            return !_suppressGlobalSave && (Application.isPlaying || !string.IsNullOrEmpty(_customSaveFilePath));
        }

        private void SaveGlobalSettingsIfAllowed()
        {
            if (!CanPersistGlobalSettings())
                return;

            if (_globalSettings == null)
                _globalSettings = new GlobalSettingsRecord();

            _globalSettings.hasData = true;
            _globalSettings.mainVolumePercent = MainVolumePercent;
            _globalSettings.voiceVolumePercent = VoiceVolumePercent;
            _globalSettings.seVolumePercent = SeVolumePercent;
            _globalSettings.shaderQualityIndex = ShaderQualityIndex;
            _globalSettings.languageCode = string.IsNullOrWhiteSpace(ActiveLanguageCode)
                ? UiLocalizationManager.DefaultLanguageCode
                : ActiveLanguageCode;
            _globalSettings.hasSubtitleSetting = true;
            _globalSettings.subtitlesEnabled = SubtitlesEnabled;
            WriteSaveFileToDisk();
        }

        private void LoadSaveFileFromDisk()
        {
            EnsureSlotArrayAllocated();
            string path = ResolveSaveFilePath();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return;

            try
            {
                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json)) return;
                SaveFileContainer parsed = JsonUtility.FromJson<SaveFileContainer>(json);
                if (parsed == null) return;
                if (parsed.slots != null)
                {
                    int count = Mathf.Min(SaveSlotCount, parsed.slots.Length);
                    for (int i = 0; i < count; i++)
                        _slots[i] = parsed.slots[i] ?? new SavedSlotRecord();
                }
                if (ShouldLoadGlobalSettingsFromDisk() && parsed.globalSettings != null && parsed.globalSettings.hasData)
                {
                    _globalSettings = new GlobalSettingsRecord
                    {
                        hasData = true,
                        mainVolumePercent = Mathf.Clamp(parsed.globalSettings.mainVolumePercent, 0, 100),
                        voiceVolumePercent = Mathf.Clamp(parsed.globalSettings.voiceVolumePercent, 0, 100),
                        seVolumePercent = Mathf.Clamp(parsed.globalSettings.seVolumePercent, 0, 100),
                        shaderQualityIndex = Mathf.Clamp(parsed.globalSettings.shaderQualityIndex, 0, QualityStageCount - 1),
                        languageCode = string.IsNullOrWhiteSpace(parsed.globalSettings.languageCode)
                            ? UiLocalizationManager.DefaultLanguageCode
                            : parsed.globalSettings.languageCode.Trim(),
                        hasSubtitleSetting = parsed.globalSettings.hasSubtitleSetting,
                        subtitlesEnabled = parsed.globalSettings.hasSubtitleSetting
                            ? parsed.globalSettings.subtitlesEnabled
                            : DefaultSubtitlesEnabled
                    };
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"AdvancedSettingsController: Failed to parse save file '{path}': {ex.Message}");
            }
        }

        private void WriteSaveFileToDisk()
        {
            string path = ResolveSaveFilePath();
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var container = new SaveFileContainer
                {
                    globalSettings = _globalSettings ?? new GlobalSettingsRecord(),
                    slots = new SavedSlotRecord[SaveSlotCount]
                };
                for (int i = 0; i < SaveSlotCount; i++)
                    container.slots[i] = _slots[i] ?? new SavedSlotRecord();

                string json = JsonUtility.ToJson(container, prettyPrint: true);
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"AdvancedSettingsController: Failed to write save file '{path}': {ex.Message}");
            }
        }

        // =========================================================================
        // UI VISUAL REFRESH & LISTENER WIRING
        // =========================================================================

        public void RefreshAllVisuals()
        {
            RefreshSaveSlotsVisuals();
            RefreshEyeGazeVisuals();
            RefreshPartnerDisplayVisuals();
            RefreshBrightnessVisuals();
            RefreshVolumeRowVisual(mainVolumeRow, MainVolumePercent);
            RefreshVolumeRowVisual(voiceVolumeRow, VoiceVolumePercent);
            RefreshVolumeRowVisual(seVolumeRow, SeVolumePercent);
            RefreshVoiceIntervalVisuals();
            RefreshQualityVisuals();
            RefreshDeviceVisuals();
            RefreshLanguageAndSubtitleVisuals();
        }

        private void RefreshLanguageAndSubtitleVisuals()
        {
            ActiveLanguageCode = UiLocalizationManager.ActiveLanguageCode;
            if (languageDropdownValueLabel != null)
                UiLocalizationManager.ApplyText(languageDropdownValueLabel, UiLocalizationManager.ActiveLanguageName);
            RefreshLanguageDropdownChevron();

            if (subtitleSwitch.stateLabel != null)
            {
                string stateStr = SubtitlesEnabled
                    ? UiLocalizationManager.Get("advanced.common.on", "ON")
                    : UiLocalizationManager.Get("advanced.common.off", "OFF");
                UiLocalizationManager.ApplyText(subtitleSwitch.stateLabel, stateStr);
                subtitleSwitch.stateLabel.color = SubtitlesEnabled ? Color.white : ColSubtleText;
            }
            if (subtitleSwitch.trackBackground != null)
                subtitleSwitch.trackBackground.color = SubtitlesEnabled ? ColSwitchOnBg : ColSwitchOffBg;
            if (subtitleSwitch.trackBorder != null)
                subtitleSwitch.trackBorder.color = SubtitlesEnabled ? ColSwitchOnBorder : ColSwitchOffBorder;
            if (subtitleSwitch.knobRect != null && subtitleSwitch.trackBackground != null)
            {
                RectTransform trackRt = subtitleSwitch.trackBackground.rectTransform;
                float halfTravel = Mathf.Max(8f, (trackRt.rect.width > 1f ? trackRt.rect.width : trackRt.sizeDelta.x) * 0.5f - subtitleSwitch.knobRect.sizeDelta.x * 0.5f - 4f);
                subtitleSwitch.knobRect.anchoredPosition = new Vector2(SubtitlesEnabled ? halfTravel : -halfTravel, 0f);
                Image knobImg = subtitleSwitch.knobRect.GetComponent<Image>();
                if (knobImg != null)
                    knobImg.color = SubtitlesEnabled ? ColKnobCream : ColKnobOff;
            }
        }

        private void RefreshSaveSlotsVisuals()
        {
            EnsureSlotArrayAllocated();
            if (saveSlotButtons != null)
            {
                for (int i = 0; i < saveSlotButtons.Length && i < SaveSlotCount; i++)
                {
                    bool selected = i == SelectedSaveSlotIndex;
                    SavedSlotRecord rec = _slots[i];
                    bool hasData = rec != null && rec.hasData;
                    SaveSlotButtonRefs s = saveSlotButtons[i];

                    if (s.background != null) s.background.color = selected ? ColActiveBg : ColInactiveBg;
                    if (s.border != null) s.border.color = selected ? ColActiveBorder : ColInactiveBorder;
                    if (s.titleLabel != null)
                    {
                        UiLocalizationManager.ApplyText(s.titleLabel, UiLocalizationManager.Format("advanced.save.slot_title_format", "スロット {0}", i + 1));
                        s.titleLabel.color = selected ? Color.white : (hasData ? ColInactiveText : new Color(0.84f, 0.84f, 0.88f, 1f));
                    }
                    if (s.timestampLabel != null)
                    {
                        string emptyLbl = UiLocalizationManager.Get("advanced.save.empty", "空きデータ");
                        UiLocalizationManager.ApplyText(s.timestampLabel, hasData ? rec.savedAtTwoLine : emptyLbl);
                        s.timestampLabel.color = hasData ? ColSubtleText : new Color(0.62f, 0.62f, 0.66f, 1f);
                    }
                }
            }

            bool canLoad = IsSlotPopulated(SelectedSaveSlotIndex);
            if (loadActionButton != null)
                loadActionButton.interactable = canLoad;
            float loadDim = canLoad ? 1f : 0.58f;
            if (loadActionBg != null) loadActionBg.color = ScaleRgbKeepAlpha(ColInactiveBg, canLoad ? 1f : 0.78f);
            if (loadActionBorder != null) loadActionBorder.color = ScaleRgbKeepAlpha(ColInactiveBorder, loadDim);
            if (loadActionLabel != null) loadActionLabel.color = ScaleRgbKeepAlpha(ColInactiveText, loadDim, forceOpaqueAlpha: true);
        }

        private void RefreshEyeGazeVisuals()
        {
            if (eyeGazeSwitch.stateLabel != null)
            {
                string stateStr = EyeGazeEnabled
                    ? UiLocalizationManager.Get("advanced.common.on", "ON")
                    : UiLocalizationManager.Get("advanced.common.off", "OFF");
                UiLocalizationManager.ApplyText(eyeGazeSwitch.stateLabel, stateStr);
                eyeGazeSwitch.stateLabel.color = EyeGazeEnabled ? Color.white : ColSubtleText;
            }
            if (eyeGazeSwitch.trackBackground != null)
                eyeGazeSwitch.trackBackground.color = EyeGazeEnabled ? ColSwitchOnBg : ColSwitchOffBg;
            if (eyeGazeSwitch.trackBorder != null)
                eyeGazeSwitch.trackBorder.color = EyeGazeEnabled ? ColSwitchOnBorder : ColSwitchOffBorder;
            if (eyeGazeSwitch.knobRect != null && eyeGazeSwitch.trackBackground != null)
            {
                RectTransform trackRt = eyeGazeSwitch.trackBackground.rectTransform;
                float halfTravel = Mathf.Max(8f, (trackRt.rect.width > 1f ? trackRt.rect.width : trackRt.sizeDelta.x) * 0.5f - eyeGazeSwitch.knobRect.sizeDelta.x * 0.5f - 4f);
                eyeGazeSwitch.knobRect.anchoredPosition = new Vector2(EyeGazeEnabled ? halfTravel : -halfTravel, 0f);
                Image knobImg = eyeGazeSwitch.knobRect.GetComponent<Image>();
                if (knobImg != null)
                    knobImg.color = EyeGazeEnabled ? ColKnobCream : ColKnobOff;
            }
        }

        private void RefreshPartnerDisplayVisuals()
        {
            if (partnerDisplaySectionRect != null)
            {
                Transform hdrTf = partnerDisplaySectionRect.Find("HeaderTitle");
                TMP_Text hdrTxt = hdrTf != null ? hdrTf.GetComponent<TMP_Text>() : null;
                if (hdrTxt != null)
                    UiLocalizationManager.ApplyKey(hdrTxt, "advanced.partner_display.header", "パートナー表示");
            }
            if (partnerDisplayDropdownValueLabel != null)
                UiLocalizationManager.ApplyText(partnerDisplayDropdownValueLabel, GetPartnerDisplayModeLabel(ActivePartnerDisplayMode));
            RefreshPartnerDisplayChevron();

            if (partnerDisplayOptionButtons != null)
            {
                int activeIdx = (int)ActivePartnerDisplayMode;
                for (int i = 0; i < partnerDisplayOptionButtons.Length && i < PartnerDisplayModeCount; i++)
                {
                    StageButtonRefs opt = partnerDisplayOptionButtons[i];
                    if (opt.label != null)
                        UiLocalizationManager.ApplyText(opt.label, GetPartnerDisplayModeLabel((PartnerDisplayMode)i));
                    ApplyStageButtonVisual(opt, i == activeIdx);
                }
            }
        }

        private void RefreshBrightnessVisuals()
        {
            if (brightnessButtons == null) return;
            int activeIdx = Mathf.Clamp(BrightnessLevel - 1, 0, BrightnessStageCount - 1);
            for (int i = 0; i < brightnessButtons.Length; i++)
            {
                if (brightnessButtons[i].label != null)
                    UiLocalizationManager.ApplyKey(brightnessButtons[i].label, $"advanced.brightness.lv{i + 1}", (i + 1).ToString(CultureInfo.InvariantCulture));
                ApplyStageButtonVisual(brightnessButtons[i], i == activeIdx);
            }
        }

        private void RefreshVolumeRowVisual(VolumeRowRefs row, int percent)
        {
            _suppressUiCallbacks = true;
            try
            {
                if (row.slider != null)
                    row.slider.SetValueWithoutNotify(percent);
                if (row.valueLabel != null)
                    row.valueLabel.text = $"{percent}%";
            }
            finally
            {
                _suppressUiCallbacks = false;
            }
        }

        private void RefreshVoiceIntervalVisuals()
        {
            if (voiceIntervalSlider == null) return;
            _suppressUiCallbacks = true;
            try
            {
                voiceIntervalSlider.SetRange(VoiceIntervalMinSec, VoiceIntervalMaxSec, notify: false);
            }
            finally
            {
                _suppressUiCallbacks = false;
            }
        }

        private void RefreshQualityVisuals()
        {
            ApplyQualitySectionVisibilityLayout();
            if (qualityButtons == null) return;
            string[] qualityKeys = { "advanced.quality.low", "advanced.quality.medium", "advanced.quality.high", "advanced.quality.very_high" };
            string[] qualityDefaults = { "低", "中", "高", "最高" };
            int activeIdx = IsQualityLockedToLow
                ? QuestLockedQualityIndex
                : Mathf.Clamp(ShaderQualityIndex, 0, QualityStageCount - 1);
            for (int i = 0; i < qualityButtons.Length; i++)
            {
                if (qualityButtons[i].label != null && i < qualityKeys.Length)
                    UiLocalizationManager.ApplyKey(qualityButtons[i].label, qualityKeys[i], qualityDefaults[i]);
                ApplyStageButtonVisual(qualityButtons[i], i == activeIdx);
            }
        }

        private void RefreshDeviceVisuals()
        {
            ApplyStageButtonVisual(deviceConnectButton, IsDeviceConnected);
            ApplyStageButtonVisual(deviceRunButton, IsDeviceRunning);

            if (deviceRunButton.label != null)
            {
                string runStr = IsDeviceRunning
                    ? UiLocalizationManager.Get("advanced.device.run_stop", "動作停止")
                    : UiLocalizationManager.Get("advanced.device.run_start", "動作開始");
                UiLocalizationManager.ApplyText(deviceRunButton.label, runStr);
            }

            if (deviceStatusDot != null)
                deviceStatusDot.color = IsDeviceConnected ? ColStatusConnected : ColStatusDisconnected;
            if (deviceStatusValueLabel != null)
            {
                string statusStr = IsDeviceConnected
                    ? (IsDeviceRunning
                        ? UiLocalizationManager.Get("advanced.device.status_running", "動作中")
                        : UiLocalizationManager.Get("advanced.device.status_connected", "接続中"))
                    : UiLocalizationManager.Get("advanced.device.status_disconnected", "未接続");
                UiLocalizationManager.ApplyText(deviceStatusValueLabel, statusStr);
                deviceStatusValueLabel.color = IsDeviceConnected ? Color.white : ColSubtleText;
            }

            string signedMs = DeviceDelayMs > 0
                ? $"+{DeviceDelayMs} ms"
                : $"{DeviceDelayMs} ms";
            if (deviceDelayReadoutLabel != null)
                UiLocalizationManager.ApplyText(deviceDelayReadoutLabel, UiLocalizationManager.Format("advanced.device.delay_readout_format", "現在のディレイ : {0}", signedMs));

            if (deviceDelaySlider != null)
                deviceDelaySlider.SetValueWithoutNotify(DeviceDelayMs);
        }

        private static void ApplyStageButtonVisual(StageButtonRefs b, bool active)
        {
            if (b.background != null) b.background.color = active ? ColActiveBg : ColInactiveBg;
            if (b.border != null) b.border.color = active ? ColActiveBorder : ColInactiveBorder;
            if (b.label != null) b.label.color = active ? ColActiveText : ColInactiveText;
        }

        private static Color ScaleRgbKeepAlpha(Color c, float factor, bool forceOpaqueAlpha = false)
        {
            c.r *= factor;
            c.g *= factor;
            c.b *= factor;
            if (forceOpaqueAlpha)
                c.a = 1f;
            return c;
        }

        private void BindListeners()
        {
            if (_listenersBound) return;
            _listenersBound = true;

            if (saveSlotButtons != null)
            {
                for (int i = 0; i < saveSlotButtons.Length; i++)
                {
                    int idx = i;
                    if (saveSlotButtons[i].button != null)
                        saveSlotButtons[i].button.onClick.AddListener(() => SelectSaveSlot(idx));
                }
            }

            if (saveActionButton != null)
                saveActionButton.onClick.AddListener(RequestSaveSelectedSlot);
            if (loadActionButton != null)
                loadActionButton.onClick.AddListener(() => LoadSelectedSlot());

            if (overwriteBackdropButton != null)
                overwriteBackdropButton.onClick.AddListener(CancelOverwriteSave);
            if (overwriteCancelButton != null)
                overwriteCancelButton.onClick.AddListener(CancelOverwriteSave);
            if (overwriteConfirmButton != null)
                overwriteConfirmButton.onClick.AddListener(ConfirmOverwriteSave);

            if (eyeGazeSwitch.boxButton != null)
                eyeGazeSwitch.boxButton.onClick.AddListener(ToggleEyeGaze);

            if (brightnessButtons != null)
            {
                for (int i = 0; i < brightnessButtons.Length; i++)
                {
                    int level = i + 1;
                    if (brightnessButtons[i].button != null)
                        brightnessButtons[i].button.onClick.AddListener(() => SetBrightnessLevel(level));
                }
            }

            if (mainVolumeRow.slider != null)
                mainVolumeRow.slider.onValueChanged.AddListener(v => { if (!_suppressUiCallbacks) SetMainVolumePercent(Mathf.RoundToInt(v)); });
            if (voiceVolumeRow.slider != null)
                voiceVolumeRow.slider.onValueChanged.AddListener(v => { if (!_suppressUiCallbacks) SetVoiceVolumePercent(Mathf.RoundToInt(v)); });
            if (seVolumeRow.slider != null)
                seVolumeRow.slider.onValueChanged.AddListener(v => { if (!_suppressUiCallbacks) SetSeVolumePercent(Mathf.RoundToInt(v)); });
            if (voiceIntervalSlider != null)
            {
                voiceIntervalSlider.OnRangeChanged -= HandleVoiceIntervalSliderChanged;
                voiceIntervalSlider.OnRangeChanged += HandleVoiceIntervalSliderChanged;
            }

            if (qualityButtons != null)
            {
                for (int i = 0; i < qualityButtons.Length; i++)
                {
                    int qIdx = i;
                    if (qualityButtons[i].button != null)
                        qualityButtons[i].button.onClick.AddListener(() => SetShaderQualityIndex(qIdx));
                }
            }

            if (deviceConnectButton.button != null)
                deviceConnectButton.button.onClick.AddListener(ToggleDeviceConnection);
            if (deviceRunButton.button != null)
                deviceRunButton.button.onClick.AddListener(ToggleDeviceRunning);
            if (deviceDelaySlider != null)
                deviceDelaySlider.onValueChanged.AddListener(v => { if (!_suppressUiCallbacks) SetDeviceDelayMs(Mathf.RoundToInt(v)); });

            if (pageScrollRect != null)
                pageScrollRect.onValueChanged.AddListener(_ =>
                {
                    if (IsLanguageDropdownOpen) CloseLanguageDropdownModal();
                    if (IsPartnerDisplayDropdownOpen) ClosePartnerDisplayDropdown();
                });

            if (partnerDisplayDropdownButton != null)
                partnerDisplayDropdownButton.onClick.AddListener(TogglePartnerDisplayDropdown);
            if (partnerDisplayBackdropButton != null)
                partnerDisplayBackdropButton.onClick.AddListener(ClosePartnerDisplayDropdown);
            if (partnerDisplayOptionButtons != null)
            {
                for (int i = 0; i < partnerDisplayOptionButtons.Length && i < PartnerDisplayModeCount; i++)
                {
                    int capturedModeIdx = i;
                    if (partnerDisplayOptionButtons[i].button != null)
                        partnerDisplayOptionButtons[i].button.onClick.AddListener(() => SetPartnerDisplayModeIndex(capturedModeIdx));
                }
            }

            if (languageDropdownButton != null)
                languageDropdownButton.onClick.AddListener(ToggleLanguageDropdown);
            if (subtitleSwitch.boxButton != null)
                subtitleSwitch.boxButton.onClick.AddListener(ToggleSubtitles);
            if (languageModalBackdropButton != null)
                languageModalBackdropButton.onClick.AddListener(CloseLanguageDropdownModal);
            if (languageModalCloseButton != null)
                languageModalCloseButton.onClick.AddListener(CloseLanguageDropdownModal);

            if (resetSettingsButton != null)
                resetSettingsButton.onClick.AddListener(ResetTab3SettingsToDefaults);
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            SettingsMenuController menu,
            ScrollRect scrollRect,
            RectTransform viewport,
            RectTransform scrollContent,
            RectTransform saveSec,
            RectTransform gazeSec,
            RectTransform brightSec,
            RectTransform volSec,
            RectTransform qualSec,
            RectTransform devSec,
            RectTransform resetRect,
            SaveSlotButtonRefs[] slots,
            Button saveBtn,
            Image saveBg,
            Image saveBdr,
            TMP_Text saveLbl,
            Button loadBtn,
            Image loadBg,
            Image loadBdr,
            TMP_Text loadLbl,
            GameObject modalRoot,
            Button modalBackdropBtn,
            TMP_Text modalPromptTxt,
            TMP_Text modalTimeTxt,
            Button modalCancelBtn,
            Button modalConfirmBtn,
            SwitchBoxRefs gazeSw,
            StageButtonRefs[] brightBtns,
            VolumeRowRefs mainVol,
            VolumeRowRefs voiceVol,
            VolumeRowRefs seVol,
            StageButtonRefs[] qualBtns,
            StageButtonRefs devConnBtn,
            StageButtonRefs devRunBtn,
            Image devDot,
            TMP_Text devStatusTxt,
            TMP_Text devDelayTxt,
            Slider devDelaySld,
            Button resetBtn,
            RectTransform voiceIntSec = null,
            DualRangeSliderControl voiceIntSld = null)
        {
            menuController = menu;
            pageScrollRect = scrollRect;
            viewportRect = viewport;
            scrollContentRect = scrollContent;
            saveSectionRect = saveSec;
            gazeSectionRect = gazeSec;
            brightnessSectionRect = brightSec;
            volumeSectionRect = volSec;
            voiceIntervalSectionRect = voiceIntSec;
            qualitySectionRect = qualSec;
            deviceSectionRect = devSec;
            resetButtonRect = resetRect;

            saveSlotButtons = slots;
            saveActionButton = saveBtn;
            saveActionBg = saveBg;
            saveActionBorder = saveBdr;
            saveActionLabel = saveLbl;
            loadActionButton = loadBtn;
            loadActionBg = loadBg;
            loadActionBorder = loadBdr;
            loadActionLabel = loadLbl;

            overwriteModalRoot = modalRoot;
            overwriteBackdropButton = modalBackdropBtn;
            overwritePromptText = modalPromptTxt;
            overwriteTimestampText = modalTimeTxt;
            overwriteCancelButton = modalCancelBtn;
            overwriteConfirmButton = modalConfirmBtn;

            eyeGazeSwitch = gazeSw;
            brightnessButtons = brightBtns;
            mainVolumeRow = mainVol;
            voiceVolumeRow = voiceVol;
            seVolumeRow = seVol;
            voiceIntervalSlider = voiceIntSld;
            qualityButtons = qualBtns;
            deviceConnectButton = devConnBtn;
            deviceRunButton = devRunBtn;
            deviceStatusDot = devDot;
            deviceStatusValueLabel = devStatusTxt;
            deviceDelayReadoutLabel = devDelayTxt;
            deviceDelaySlider = devDelaySld;
            resetSettingsButton = resetBtn;
        }

        public void EditorBindLanguageAndSubtitleReferences(
            RectTransform langSec,
            Button dropdownBtn,
            TMP_Text dropdownValLbl,
            SwitchBoxRefs subSw,
            GameObject langModalRoot,
            Button langModalBackdrop,
            Button langModalClose,
            Transform langOptionsContainer,
            GameObject langOptionTemplate,
            RectTransform dropdownPanel = null,
            TMP_Text dropdownChevronLbl = null)
        {
            languageSectionRect = langSec;
            languageDropdownButton = dropdownBtn;
            languageDropdownValueLabel = dropdownValLbl;
            languageDropdownChevronLabel = dropdownChevronLbl;
            subtitleSwitch = subSw;
            languageModalRoot = langModalRoot;
            languageDropdownPanel = dropdownPanel;
            languageModalBackdropButton = langModalBackdrop;
            languageModalCloseButton = langModalClose;
            languageOptionsContainer = langOptionsContainer;
            languageOptionTemplate = langOptionTemplate;
        }

        public void EditorBindPartnerDisplayReferences(
            RectTransform partnerSec,
            Button dropdownBtn,
            TMP_Text dropdownValLbl,
            TMP_Text dropdownChevronLbl,
            GameObject overlayRoot,
            RectTransform dropdownPanel,
            Button backdropBtn,
            StageButtonRefs[] optionButtons,
            Material translucentMat)
        {
            partnerDisplaySectionRect = partnerSec;
            partnerDisplayDropdownButton = dropdownBtn;
            partnerDisplayDropdownValueLabel = dropdownValLbl;
            partnerDisplayDropdownChevronLabel = dropdownChevronLbl;
            partnerDisplayOverlayRoot = overlayRoot;
            partnerDisplayDropdownPanel = dropdownPanel;
            partnerDisplayBackdropButton = backdropBtn;
            partnerDisplayOptionButtons = optionButtons ?? Array.Empty<StageButtonRefs>();
            partnerTranslucentMaterial = translucentMat;
        }

        public void EditorBindSceneEnvironment(
            Light keyLight,
            Light fillLight,
            PlayableMapStageController mapStage,
            LilSSRTBounceCameraRig bounceRig,
            Camera mainCam)
        {
            studioKeyLight = keyLight;
            studioFillLight = fillLight;
            mapStageController = mapStage;
            bounceCameraRig = bounceRig;
            targetMainCamera = mainCam;
        }

        public void EditorBindMfpBridge(
            MfpOfsWebSocketServer wsServer,
            MfpTCodeUdpReceiver udpReceiver,
            MfpAnimationBridge bridge)
        {
            mfpWebSocketServer = wsServer;
            mfpUdpReceiver = udpReceiver;
            mfpAnimationBridge = bridge;
        }
#endif
    }
}
