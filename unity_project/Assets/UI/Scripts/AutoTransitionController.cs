using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Runtime controller for Tab 1 (自動遷移) of the World Space Settings Menu UI.
    /// Manages per-scene playlists (up to 20 items per scene), independent Loop & Shuffle toggles,
    /// inline "+ モーションを追加" scene-motion picker popup, per-item dual-range parameters
    /// (BPM range, reach-peak duration range, transition duration range), 5 velocity curve types
    /// cycled via left/right graph arrows, post-peak deceleration toggle, and continuous BPM/motion driving.
    /// </summary>
    public class AutoTransitionController : MonoBehaviour
    {
        public const int MaxPlaylistItems = 20;
        public const float ReachTimeMinLimitSec = 5f;
        public const float ReachTimeMaxLimitSec = 500f;
        public const float TransitionTimeMinLimitSec = 10f;
        public const float TransitionTimeMaxLimitSec = 500f;

        [Serializable]
        public struct TogglePillRefs
        {
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
        }

        [Serializable]
        public struct SwitchToggleRefs
        {
            public Button button;
            public Image trackBackground;
            public Image trackBorder;
            public RectTransform knobRect;
        }

        [Serializable]
        public struct PlaylistChipRefs
        {
            public GameObject root;
            public Button selectButton;
            public Button removeButton;
            public Image background;
            public Image border;
            public TMP_Text label;
            public TMP_Text removeLabel;
        }

        [Serializable]
        public struct PickerMotionButtonRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
        }

        [Serializable]
        public class PlaylistItem
        {
            public int motionSlotIndex;
            public float minBpm = 70f;
            public float maxBpm = 140f;
            public float reachMinSec = 10f;
            public float reachMaxSec = 20f;
            public float transitionMinSec = 25f;
            public float transitionMaxSec = 40f;
            public SpeedCurveType curveType = SpeedCurveType.SCurve;
            public bool decelerateAfterPeak = true;

            public PlaylistItem Clone()
            {
                return new PlaylistItem
                {
                    motionSlotIndex = motionSlotIndex,
                    minBpm = minBpm,
                    maxBpm = maxBpm,
                    reachMinSec = reachMinSec,
                    reachMaxSec = reachMaxSec,
                    transitionMinSec = transitionMinSec,
                    transitionMaxSec = transitionMaxSec,
                    curveType = curveType,
                    decelerateAfterPeak = decelerateAfterPeak
                };
            }
        }

        [Serializable]
        public class ScenePlaylistState
        {
            public List<PlaylistItem> items = new List<PlaylistItem>();
            public int selectedIndex;
        }

        [Header("Core Link")]
        [SerializeField] private SettingsMenuController menuController;

        [Header("Header Controls")]
        [SerializeField] private TMP_Text playlistCountText;
        [SerializeField] private RectTransform sceneBadgeRect;
        [SerializeField] private TMP_Text sceneBadgeText;
        [SerializeField] private TogglePillRefs loopPill;
        [SerializeField] private TogglePillRefs shufflePill;
        [SerializeField] private TMP_Text autoToggleLabel;
        [SerializeField] private SwitchToggleRefs autoToggleSwitch;

        [Header("Playlist Strip")]
        [SerializeField] private ScrollRect playlistScrollRect;
        [SerializeField] private PlaylistChipRefs[] playlistChips = Array.Empty<PlaylistChipRefs>();
        [SerializeField] private Button addMotionButton;
        [SerializeField] private CanvasGroup addMotionCanvasGroup;

        [Header("Selected Item Settings Card")]
        [SerializeField] private CanvasGroup settingsCardCanvasGroup;
        [SerializeField] private TMP_Text selectedSettingHeaderText;
        [SerializeField] private DualRangeSliderControl bpmRangeSlider;
        [SerializeField] private DualRangeSliderControl reachTimeSlider;
        [SerializeField] private DualRangeSliderControl transitionTimeSlider;
        [SerializeField] private TMP_Text curveTitleText;
        [SerializeField] private Button curvePrevButton;
        [SerializeField] private Button curveNextButton;
        [SerializeField] private SpeedCurveGraphControl curveGraph;
        [SerializeField] private SwitchToggleRefs decelerateSwitch;

        [Header("Add Motion Picker Popup")]
        [SerializeField] private GameObject pickerPopupRoot;
        [SerializeField] private Button pickerBackdropCloseButton;
        [SerializeField] private Button pickerCloseButton;
        [SerializeField] private TMP_Text pickerTitleText;
        [SerializeField] private PickerMotionButtonRefs[] pickerMotionButtons = Array.Empty<PickerMotionButtonRefs>();

        [Header("Playback Options")]
        [SerializeField] private bool loopEnabled = true;
        [SerializeField] private bool shuffleEnabled = false;
        [SerializeField] private bool autoTransitionEnabled = false;

        // Theme colors matching Tab 0 & Tab 2
        private static readonly Color ColActiveBg = new Color(0.185f, 0.168f, 0.125f, 1.00f);
        private static readonly Color ColInactiveBg = new Color(0.145f, 0.148f, 0.165f, 0.985f);
        private static readonly Color ColActiveBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        private static readonly Color ColInactiveBorder = new Color(0.40f, 0.40f, 0.44f, 0.62f);
        private static readonly Color ColActiveText = new Color(0.97f, 0.89f, 0.63f, 1f);
        private static readonly Color ColInactiveText = new Color(0.92f, 0.92f, 0.95f, 1f);
        private static readonly Color ColSubtleText = new Color(0.76f, 0.76f, 0.80f, 1f);
        private static readonly Color ColSwitchOnBg = new Color(0.87f, 0.73f, 0.38f, 0.98f);
        private static readonly Color ColSwitchOnBorder = new Color(0.96f, 0.86f, 0.55f, 0.98f);
        private static readonly Color ColSwitchOffBg = new Color(0.22f, 0.22f, 0.25f, 0.92f);
        private static readonly Color ColSwitchOffBorder = new Color(0.40f, 0.40f, 0.44f, 0.52f);

        private ScenePlaylistState[] _scenePlaylists = Array.Empty<ScenePlaylistState>();
        private readonly List<int> _shuffleOrder = new List<int>(MaxPlaylistItems);
        private readonly System.Random _shuffleRng = new System.Random(Guid.NewGuid().GetHashCode() ^ Environment.TickCount);
        private int _shuffleCursor;
        private int _playingItemIndex;
        private float _elapsedInItemSec;
        private float _sampledReachSec = 15f;
        private float _sampledTransitionSec = 30f;
        private float _lastEvaluatedBpm = 70f;
        private bool _useDeterministicMidpoint;
        private bool _listenersBound;
        private bool _suppressSliderCallbacks;
        private bool _initialized;

        public bool IsAutoTransitionEnabled => autoTransitionEnabled;
        public bool IsLoopEnabled => loopEnabled;
        public bool IsShuffleEnabled => shuffleEnabled;
        public bool IsPickerOpen => pickerPopupRoot != null && pickerPopupRoot.activeSelf;
        public int PlayingItemIndex => _playingItemIndex;
        public int ShuffleCursor => _shuffleCursor;
        public IReadOnlyList<int> CurrentShuffleOrder => _shuffleOrder;
        public float ActiveElapsedSec => _elapsedInItemSec;
        public float ActiveSampledReachSec => _sampledReachSec;
        public float ActiveSampledTransitionSec => _sampledTransitionSec;
        public float LastEvaluatedBpm => _lastEvaluatedBpm;
        public bool IsLoopInteractable => loopPill.button != null && loopPill.button.interactable;
        public bool IsShuffleInteractable => shufflePill.button != null && shufflePill.button.interactable;
        public bool IsAutoToggleInteractable => autoToggleSwitch.button != null && autoToggleSwitch.button.interactable;
        public bool IsAddMotionInteractable => addMotionButton != null && addMotionButton.interactable;
        public DualRangeSliderControl BpmRangeSlider => bpmRangeSlider;
        public DualRangeSliderControl ReachTimeSlider => reachTimeSlider;
        public DualRangeSliderControl TransitionTimeSlider => transitionTimeSlider;

        public int CurrentPlaylistCount
        {
            get
            {
                ScenePlaylistState st = GetActiveScenePlaylist();
                return st != null ? st.items.Count : 0;
            }
        }

        public int SelectedPlaylistIndex
        {
            get
            {
                ScenePlaylistState st = GetActiveScenePlaylist();
                return st != null ? st.selectedIndex : -1;
            }
        }

        private void Awake()
        {
            BindListeners();
        }

        private void OnEnable()
        {
            UiLocalizationManager.OnLocalizationReloaded += HandleLocalizationReloaded;
        }

        private void OnDisable()
        {
            UiLocalizationManager.OnLocalizationReloaded -= HandleLocalizationReloaded;
        }

        private void HandleLocalizationReloaded()
        {
            ConfigureSliderRanges();
            RefreshAllVisuals();
            RefreshMotionPickerButtons();
        }

        private void OnDestroy()
        {
            if (menuController != null)
                menuController.OnSceneChanged -= HandleMenuSceneChanged;

            if (bpmRangeSlider != null)
                bpmRangeSlider.OnRangeChanged -= HandleBpmRangeSliderChanged;
            if (reachTimeSlider != null)
                reachTimeSlider.OnRangeChanged -= HandleReachSliderChanged;
            if (transitionTimeSlider != null)
                transitionTimeSlider.OnRangeChanged -= HandleTransitionSliderChanged;
        }

        private void Update()
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            if (!Application.isPlaying || !autoTransitionEnabled)
                return;

            StepSimulation(Time.deltaTime);
        }

        public void InitializeState()
        {
            if (DemoEditionPolicy.IsDemoEdition)
            {
                autoTransitionEnabled = false;
                CloseMotionPicker();
                _initialized = true;
                return;
            }
            if (menuController == null)
                menuController = GetComponent<SettingsMenuController>();

            BindListeners();
            ConfigureSliderRanges();
            EnsureScenePlaylistsInitialized();
            autoTransitionEnabled = false;
            CloseMotionPicker();
            if (menuController != null)
                menuController.SetManualControlLocked(false);
            RefreshAllVisuals();
            _initialized = true;
        }

        private void ConfigureSliderRanges()
        {
            float minBpm = 0f;
            float maxBpm = 140f;
            if (menuController != null && menuController.Catalog != null)
            {
                minBpm = menuController.Catalog.minBpm;
                maxBpm = menuController.Catalog.maxBpm;
            }

            string bpmFmt = UiLocalizationManager.Get("auto_transition.range_bpm_format", "{0} 〜 {1} BPM");
            string secFmt = UiLocalizationManager.Get("auto_transition.range_sec_format", "{0} 〜 {1} 秒");

            if (bpmRangeSlider != null)
                bpmRangeSlider.ConfigureBounds(minBpm, maxBpm, step: 1f, scrollDelta: 5f, format: bpmFmt, minimumGap: 0f, enableMouseWheelScroll: true);

            if (reachTimeSlider != null)
                reachTimeSlider.ConfigureBounds(ReachTimeMinLimitSec, ReachTimeMaxLimitSec, step: 1f, scrollDelta: 0f, format: secFmt, minimumGap: 0f, enableMouseWheelScroll: false);

            if (transitionTimeSlider != null)
                transitionTimeSlider.ConfigureBounds(TransitionTimeMinLimitSec, TransitionTimeMaxLimitSec, step: 1f, scrollDelta: 0f, format: secFmt, minimumGap: 0f, enableMouseWheelScroll: false);
        }

        private void EnsureScenePlaylistsInitialized()
        {
            SettingsUiSceneCatalog catalog = menuController != null ? menuController.Catalog : null;
            int sceneCount = catalog != null && catalog.scenes != null ? catalog.scenes.Length : 5;
            if (_scenePlaylists != null && _scenePlaylists.Length == sceneCount && _initialized)
                return;

            // Playlists start completely empty (0 / 20) per scene until the user adds motions.
            _scenePlaylists = new ScenePlaylistState[sceneCount];
            for (int s = 0; s < sceneCount; s++)
            {
                _scenePlaylists[s] = new ScenePlaylistState
                {
                    items = new List<PlaylistItem>(),
                    selectedIndex = 0
                };
            }
        }

        public PlaylistItem GetSelectedItem()
        {
            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || st.items.Count == 0)
                return null;

            st.selectedIndex = Mathf.Clamp(st.selectedIndex, 0, st.items.Count - 1);
            return st.items[st.selectedIndex];
        }

        public PlaylistItem GetPlaylistItem(int index)
        {
            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || index < 0 || index >= st.items.Count)
                return null;
            return st.items[index];
        }

        public void SetLoopEnabled(bool enabled)
        {
            if (autoTransitionEnabled)
                return;
            loopEnabled = enabled;
            RefreshHeaderVisuals();
        }

        public void ToggleLoop()
        {
            if (autoTransitionEnabled)
                return;
            SetLoopEnabled(!loopEnabled);
        }

        public void SetShuffleEnabled(bool enabled)
        {
            if (autoTransitionEnabled)
                return;
            shuffleEnabled = enabled;
            RefreshHeaderVisuals();
        }

        public void ToggleShuffle()
        {
            if (autoTransitionEnabled)
                return;
            SetShuffleEnabled(!shuffleEnabled);
        }

        public void SetAutoTransitionEnabled(bool enabled, bool deterministicMidpoint = false)
        {
            if (DemoEditionPolicy.IsDemoEdition)
            {
                autoTransitionEnabled = false;
                CloseMotionPicker();
                return;
            }
            _useDeterministicMidpoint = deterministicMidpoint;
            ScenePlaylistState st = GetActiveScenePlaylist();
            if (enabled && (st == null || st.items.Count == 0))
                enabled = false;

            autoTransitionEnabled = enabled;
            if (autoTransitionEnabled)
                CloseMotionPicker();

            if (menuController != null)
                menuController.SetManualControlLocked(autoTransitionEnabled);

            if (autoTransitionEnabled)
            {
                // Always start from the head of the playlist/loop (index 0 when sequential,
                // or index 0 of a freshly shuffled full order when shuffle is ON).
                int startIdx = 0;

                if (shuffleEnabled)
                {
                    RebuildShuffleOrder(avoidFirstIndex: -1);
                    startIdx = _shuffleOrder.Count > 0 ? _shuffleOrder[0] : 0;
                    _shuffleCursor = 0;
                }
                else
                {
                    _shuffleOrder.Clear();
                    _shuffleCursor = 0;
                }

                BeginPlayingItem(startIdx, applyMotionSwitch: true);
            }
            else
            {
                _shuffleOrder.Clear();
                _shuffleCursor = 0;
                _elapsedInItemSec = 0f;
            }

            RefreshAllVisuals();
        }

        public void ToggleAutoTransition()
        {
            SetAutoTransitionEnabled(!autoTransitionEnabled, _useDeterministicMidpoint);
        }

        public void SelectPlaylistItem(int index)
        {
            if (autoTransitionEnabled)
                return;

            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || index < 0 || index >= st.items.Count)
                return;

            st.selectedIndex = index;
            RefreshPlaylistStripVisuals();
            RefreshSelectedCardVisuals();
        }

        public bool AddPlaylistItem(int motionSlotIndex)
        {
            if (autoTransitionEnabled)
                return false;

            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || st.items.Count >= MaxPlaylistItems)
                return false;

            int motionCount = GetActiveSceneMotionCount();
            int clampedMotion = motionCount > 0 ? Mathf.Clamp(motionSlotIndex, 0, motionCount - 1) : 0;

            var newItem = new PlaylistItem
            {
                motionSlotIndex = clampedMotion,
                minBpm = 70f,
                maxBpm = 140f,
                reachMinSec = 10f,
                reachMaxSec = 20f,
                transitionMinSec = 25f,
                transitionMaxSec = 40f,
                curveType = SpeedCurveType.SCurve,
                decelerateAfterPeak = true
            };

            st.items.Add(newItem);
            st.selectedIndex = st.items.Count - 1;

            CloseMotionPicker();
            RefreshAllVisuals();

            if (playlistScrollRect != null)
            {
                Canvas.ForceUpdateCanvases();
                playlistScrollRect.horizontalNormalizedPosition = 1f;
            }

            return true;
        }

        public bool RemovePlaylistItem(int index)
        {
            if (autoTransitionEnabled)
                return false;

            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || index < 0 || index >= st.items.Count)
                return false;

            st.items.RemoveAt(index);

            if (st.items.Count == 0)
            {
                st.selectedIndex = 0;
                _playingItemIndex = 0;
            }
            else
            {
                if (st.selectedIndex >= st.items.Count)
                    st.selectedIndex = st.items.Count - 1;
                else if (index < st.selectedIndex)
                    st.selectedIndex = Mathf.Max(0, st.selectedIndex - 1);
            }

            RefreshAllVisuals();
            return true;
        }

        public void OpenMotionPicker()
        {
            if (autoTransitionEnabled)
                return;

            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || st.items.Count >= MaxPlaylistItems || pickerPopupRoot == null)
                return;

            RefreshMotionPickerButtons();
            pickerPopupRoot.SetActive(true);
            pickerPopupRoot.transform.SetAsLastSibling();
        }

        public void CloseMotionPicker()
        {
            if (pickerPopupRoot != null)
                pickerPopupRoot.SetActive(false);
        }

        public void SelectPrevCurve()
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            int next = ((int)item.curveType - 1 + SpeedCurveGraphControl.CurveTypeCount) % SpeedCurveGraphControl.CurveTypeCount;
            SetSelectedCurveType((SpeedCurveType)next);
        }

        public void SelectNextCurve()
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            int next = ((int)item.curveType + 1) % SpeedCurveGraphControl.CurveTypeCount;
            SetSelectedCurveType((SpeedCurveType)next);
        }

        public void SetSelectedCurveType(SpeedCurveType curveType)
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.curveType = curveType;
            RefreshCurveVisuals(item);
        }

        public void SetSelectedBpmRange(float minBpm, float maxBpm)
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            float limMin = bpmRangeSlider != null ? bpmRangeSlider.MinLimit : 0f;
            float limMax = bpmRangeSlider != null ? bpmRangeSlider.MaxLimit : 140f;
            item.minBpm = Mathf.Clamp(Mathf.Min(minBpm, maxBpm), limMin, limMax);
            item.maxBpm = Mathf.Clamp(Mathf.Max(minBpm, maxBpm), item.minBpm, limMax);
            RefreshSelectedCardVisuals();
        }

        public void SetSelectedReachTimeRange(float minSec, float maxSec)
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.reachMinSec = Mathf.Clamp(Mathf.Min(minSec, maxSec), ReachTimeMinLimitSec, ReachTimeMaxLimitSec);
            item.reachMaxSec = Mathf.Clamp(Mathf.Max(minSec, maxSec), item.reachMinSec, ReachTimeMaxLimitSec);
            RefreshSelectedCardVisuals();
        }

        public void SetSelectedTransitionTimeRange(float minSec, float maxSec)
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.transitionMinSec = Mathf.Clamp(Mathf.Min(minSec, maxSec), TransitionTimeMinLimitSec, TransitionTimeMaxLimitSec);
            item.transitionMaxSec = Mathf.Clamp(Mathf.Max(minSec, maxSec), item.transitionMinSec, TransitionTimeMaxLimitSec);
            RefreshSelectedCardVisuals();
        }

        public void SetSelectedDecelerateAfterPeak(bool decelerate)
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.decelerateAfterPeak = decelerate;
            ApplySwitchVisual(decelerateSwitch, item.decelerateAfterPeak);
        }

        public void ToggleSelectedDecelerateAfterPeak()
        {
            if (autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            SetSelectedDecelerateAfterPeak(!item.decelerateAfterPeak);
        }

        /// <summary>
        /// Advances the auto-transition state machine by deltaTime seconds.
        /// Evaluates the active item's velocity transition curve (including post-peak hold or deceleration)
        /// and advances to the next playlist entry when the sampled transition duration is reached.
        /// </summary>
        public void StepSimulation(float deltaTime)
        {
            if (!autoTransitionEnabled || deltaTime < 0f)
                return;
            if (menuController != null && menuController.IsSequenceControlLocked)
                return;
            if (menuController != null && menuController.SceneFader != null && menuController.SceneFader.IsFading)
                return;

            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || st.items.Count == 0)
            {
                autoTransitionEnabled = false;
                if (menuController != null)
                    menuController.SetManualControlLocked(false);
                RefreshAllVisuals();
                return;
            }

            _playingItemIndex = Mathf.Clamp(_playingItemIndex, 0, st.items.Count - 1);
            _elapsedInItemSec += deltaTime;

            // Advance across playlist item boundary if transition duration elapsed
            int safetySteps = 0;
            while (_elapsedInItemSec >= _sampledTransitionSec && safetySteps < 8)
            {
                safetySteps++;
                float overshoot = _elapsedInItemSec - _sampledTransitionSec;
                if (!TryAdvanceToNextPlaylistItem(st, out int nextIndex))
                {
                    // Reached end of playlist with Loop OFF -> clamp at final end pose/speed and unlock
                    _elapsedInItemSec = _sampledTransitionSec;
                    PlaylistItem endItem = st.items[_playingItemIndex];
                    float finalBpm = EvaluateItemBpmAtTime(endItem, _sampledTransitionSec, _sampledReachSec, _sampledTransitionSec);
                    ApplyLiveBpm(finalBpm);
                    autoTransitionEnabled = false;
                    if (menuController != null)
                        menuController.SetManualControlLocked(false);
                    RefreshAllVisuals();
                    return;
                }

                BeginPlayingItem(nextIndex, applyMotionSwitch: true);
                _elapsedInItemSec = Mathf.Min(overshoot, _sampledTransitionSec * 0.5f);
            }

            PlaylistItem activeItem = st.items[_playingItemIndex];
            float bpm = EvaluateItemBpmAtTime(activeItem, _elapsedInItemSec, _sampledReachSec, _sampledTransitionSec);
            ApplyLiveBpm(bpm);
        }

        public static float EvaluateItemBpmAtTime(
            PlaylistItem item,
            float elapsedSec,
            float reachSec,
            float transitionSec)
        {
            if (item == null)
                return 70f;

            float effTrans = Mathf.Max(0.2f, transitionSec);
            float effReach = Mathf.Clamp(reachSec, 0.05f, effTrans);
            float t = Mathf.Clamp(elapsedSec, 0f, effTrans);

            if (t <= effReach)
            {
                float u = Mathf.Clamp01(t / effReach);
                float k = SpeedCurveGraphControl.EvaluateNormalized(item.curveType, u);
                return Mathf.Lerp(item.minBpm, item.maxBpm, k);
            }

            if (!item.decelerateAfterPeak)
                return item.maxBpm;

            float decelSpan = effTrans - effReach;
            if (decelSpan <= 1e-3f)
                return item.minBpm;

            float v = Mathf.Clamp01((t - effReach) / decelSpan);
            // Symmetric continuous deceleration from maxBpm (at v=0) back to minBpm (at v=1)
            float decelK = SpeedCurveGraphControl.EvaluateNormalized(item.curveType, 1f - v);
            return Mathf.Lerp(item.minBpm, item.maxBpm, decelK);
        }

        private void BeginPlayingItem(int index, bool applyMotionSwitch)
        {
            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || st.items.Count == 0)
                return;

            _playingItemIndex = Mathf.Clamp(index, 0, st.items.Count - 1);
            st.selectedIndex = _playingItemIndex;
            PlaylistItem item = st.items[_playingItemIndex];

            _elapsedInItemSec = 0f;
            if (_useDeterministicMidpoint)
            {
                _sampledReachSec = 0.5f * (item.reachMinSec + item.reachMaxSec);
                _sampledTransitionSec = 0.5f * (item.transitionMinSec + item.transitionMaxSec);
            }
            else
            {
                _sampledReachSec = UnityEngine.Random.Range(item.reachMinSec, item.reachMaxSec);
                _sampledTransitionSec = UnityEngine.Random.Range(item.transitionMinSec, item.transitionMaxSec);
            }

            _sampledTransitionSec = Mathf.Max(0.5f, _sampledTransitionSec);
            _sampledReachSec = Mathf.Clamp(_sampledReachSec, 0.1f, _sampledTransitionSec);

            if (applyMotionSwitch && menuController != null)
            {
                int motionCount = GetActiveSceneMotionCount();
                int targetSlot = motionCount > 0 ? Mathf.Clamp(item.motionSlotIndex, 0, motionCount - 1) : 0;
                if (menuController.EffectiveMotionSlotIndex != targetSlot)
                    menuController.SelectMotionSlotFromAutoTransition(targetSlot);
            }

            float startBpm = EvaluateItemBpmAtTime(item, 0f, _sampledReachSec, _sampledTransitionSec);
            ApplyLiveBpm(startBpm);

            RefreshPlaylistStripVisuals();
            RefreshSelectedCardVisuals();
        }

        private bool TryAdvanceToNextPlaylistItem(ScenePlaylistState st, out int nextIndex)
        {
            nextIndex = 0;
            int count = st.items.Count;
            if (count <= 0)
                return false;

            if (!shuffleEnabled)
            {
                if (_playingItemIndex + 1 < count)
                {
                    nextIndex = _playingItemIndex + 1;
                    return true;
                }

                if (loopEnabled)
                {
                    nextIndex = 0;
                    return true;
                }

                return false;
            }

            // Shuffle mode (Fisher-Yates bag visits all items once per pass, including item 0)
            if (_shuffleOrder.Count != count)
                RebuildShuffleOrder(avoidFirstIndex: -1);

            if (_shuffleCursor + 1 < _shuffleOrder.Count)
            {
                _shuffleCursor++;
                nextIndex = _shuffleOrder[_shuffleCursor];
                return true;
            }

            if (!loopEnabled)
                return false;

            int prevLast = _playingItemIndex;
            RebuildShuffleOrder(avoidFirstIndex: prevLast);
            _shuffleCursor = 0;
            nextIndex = _shuffleOrder.Count > 0 ? _shuffleOrder[0] : 0;
            return true;
        }

        private void RebuildShuffleOrder(int avoidFirstIndex = -1)
        {
            _shuffleOrder.Clear();
            ScenePlaylistState st = GetActiveScenePlaylist();
            if (st == null || st.items.Count == 0)
            {
                _shuffleCursor = 0;
                return;
            }

            int count = st.items.Count;
            for (int i = 0; i < count; i++)
                _shuffleOrder.Add(i);

            // Unbiased Fisher-Yates shuffle across ALL playlist items [0..count-1] so even the
            // first configured item is equally subject to shuffle on initial start & each pass.
            for (int i = count - 1; i > 0; i--)
            {
                int j = _useDeterministicMidpoint
                    ? (i * 7 + 3) % (i + 1)
                    : _shuffleRng.Next(0, i + 1);
                int tmp = _shuffleOrder[i];
                _shuffleOrder[i] = _shuffleOrder[j];
                _shuffleOrder[j] = tmp;
            }

            if (count >= 2 && avoidFirstIndex >= 0 && _shuffleOrder[0] == avoidFirstIndex)
            {
                int swapIdx = _useDeterministicMidpoint ? (count - 1) : _shuffleRng.Next(1, count);
                int tmp = _shuffleOrder[0];
                _shuffleOrder[0] = _shuffleOrder[swapIdx];
                _shuffleOrder[swapIdx] = tmp;
            }

            _shuffleCursor = 0;
        }

        private void ApplyLiveBpm(float bpm)
        {
            _lastEvaluatedBpm = bpm;
            if (menuController != null)
                menuController.SetBpmContinuous(bpm, fromAutoTransition: true);
        }

        private void HandleMenuSceneChanged(int sceneIdx, SettingsUiSceneCatalog.SceneEntry scene)
        {
            EnsureScenePlaylistsInitialized();
            CloseMotionPicker();

            if (autoTransitionEnabled)
            {
                ScenePlaylistState st = GetActiveScenePlaylist();
                if (st != null && st.items.Count > 0)
                {
                    if (shuffleEnabled)
                        RebuildShuffleOrder(avoidFirstIndex: -1);
                    int startIdx = shuffleEnabled && _shuffleOrder.Count > 0 ? _shuffleOrder[0] : 0;
                    BeginPlayingItem(startIdx, applyMotionSwitch: true);
                }
                else
                {
                    autoTransitionEnabled = false;
                }
            }

            RefreshAllVisuals();
        }

        private void HandleBpmRangeSliderChanged(float minVal, float maxVal)
        {
            if (_suppressSliderCallbacks || autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.minBpm = minVal;
            item.maxBpm = maxVal;
            RefreshCurveVisuals(item);
        }

        private void HandleReachSliderChanged(float minVal, float maxVal)
        {
            if (_suppressSliderCallbacks || autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.reachMinSec = minVal;
            item.reachMaxSec = maxVal;
        }

        private void HandleTransitionSliderChanged(float minVal, float maxVal)
        {
            if (_suppressSliderCallbacks || autoTransitionEnabled) return;
            PlaylistItem item = GetSelectedItem();
            if (item == null) return;
            item.transitionMinSec = minVal;
            item.transitionMaxSec = maxVal;
        }

        public void RefreshAllVisuals()
        {
            RefreshHeaderVisuals();
            RefreshPlaylistStripVisuals();
            RefreshSelectedCardVisuals();
        }

        private void RefreshHeaderVisuals()
        {
            ScenePlaylistState st = GetActiveScenePlaylist();
            int count = st != null ? st.items.Count : 0;

            if (playlistCountText != null)
                playlistCountText.text = $"({count} / {MaxPlaylistItems})";

            string sceneName = GetActiveSceneDisplayName();
            if (sceneBadgeText != null)
            {
                UiLocalizationManager.ApplyText(sceneBadgeText, sceneName);
                if (sceneBadgeRect != null)
                {
                    float prefW = Mathf.Clamp(sceneName.Length * 18f + 26f, 58f, 150f);
                    sceneBadgeRect.sizeDelta = new Vector2(prefW, sceneBadgeRect.sizeDelta.y);
                }
            }

            bool locked = autoTransitionEnabled;
            ApplyPillVisual(loopPill, loopEnabled, locked);
            ApplyPillVisual(shufflePill, shuffleEnabled, locked);

            if (autoToggleLabel != null)
            {
                string toggleStr = autoTransitionEnabled
                    ? UiLocalizationManager.Get("auto_transition.auto_on", "自動遷移 ON")
                    : UiLocalizationManager.Get("auto_transition.auto_off", "自動遷移 OFF");
                UiLocalizationManager.ApplyText(autoToggleLabel, toggleStr);
                autoToggleLabel.color = autoTransitionEnabled ? ColInactiveText : ColSubtleText;
            }

            if (autoToggleSwitch.button != null)
                autoToggleSwitch.button.interactable = count > 0 || autoTransitionEnabled;
            ApplySwitchVisual(autoToggleSwitch, autoTransitionEnabled);
        }

        private void RefreshPlaylistStripVisuals()
        {
            ScenePlaylistState st = GetActiveScenePlaylist();
            int count = st != null ? st.items.Count : 0;
            int selected = st != null ? Mathf.Clamp(st.selectedIndex, 0, Mathf.Max(0, count - 1)) : -1;
            bool locked = autoTransitionEnabled;

            if (playlistChips != null)
            {
                for (int i = 0; i < playlistChips.Length; i++)
                {
                    bool visible = i < count;
                    PlaylistChipRefs chip = playlistChips[i];
                    if (chip.root != null)
                        chip.root.SetActive(visible);

                    if (!visible)
                        continue;

                    bool isSel = i == selected;
                    if (chip.selectButton != null)
                    {
                        ColorBlock cb = chip.selectButton.colors;
                        cb.disabledColor = Color.white;
                        chip.selectButton.colors = cb;
                        chip.selectButton.interactable = !locked;
                    }
                    if (chip.removeButton != null)
                        chip.removeButton.interactable = !locked;

                    string motionName = GetMotionDisplayName(st.items[i].motionSlotIndex);
                    if (chip.label != null)
                    {
                        UiLocalizationManager.ApplyText(chip.label, UiLocalizationManager.Format("auto_transition.playlist_item_format", "{0}. {1}", i + 1, motionName));
                        chip.label.color = isSel ? ColActiveText : ColInactiveText;
                    }
                    if (chip.removeLabel != null)
                    {
                        Color rmCol = isSel ? ColActiveText : ColSubtleText;
                        if (locked) rmCol.a *= 0.35f;
                        chip.removeLabel.color = rmCol;
                    }
                    if (chip.background != null)
                        chip.background.color = isSel ? ColActiveBg : ColInactiveBg;
                    if (chip.border != null)
                        chip.border.color = isSel ? ColActiveBorder : ColInactiveBorder;
                }
            }

            bool canAdd = !locked && count < MaxPlaylistItems;
            if (addMotionButton != null)
                addMotionButton.interactable = canAdd;
            if (addMotionCanvasGroup != null)
                addMotionCanvasGroup.alpha = canAdd ? 1f : 0.48f;
        }

        private void RefreshSelectedCardVisuals()
        {
            ScenePlaylistState st = GetActiveScenePlaylist();
            bool hasItems = st != null && st.items.Count > 0;
            bool editable = hasItems && !autoTransitionEnabled;

            if (settingsCardCanvasGroup != null)
            {
                // Keep CanvasGroup.alpha = 1.0 so text inside never turns see-through
                settingsCardCanvasGroup.alpha = 1f;
                settingsCardCanvasGroup.interactable = editable;
                settingsCardCanvasGroup.blocksRaycasts = editable;
            }
            if (selectedSettingHeaderText != null)
                selectedSettingHeaderText.color = editable ? ColActiveText : ColSubtleText;

            if (bpmRangeSlider != null) bpmRangeSlider.SetInteractable(editable);
            if (reachTimeSlider != null) reachTimeSlider.SetInteractable(editable);
            if (transitionTimeSlider != null) transitionTimeSlider.SetInteractable(editable);
            if (curvePrevButton != null) curvePrevButton.interactable = editable;
            if (curveNextButton != null) curveNextButton.interactable = editable;
            if (decelerateSwitch.button != null) decelerateSwitch.button.interactable = editable;

            if (!hasItems)
            {
                if (selectedSettingHeaderText != null)
                    UiLocalizationManager.ApplyKey(selectedSettingHeaderText, "auto_transition.selected_none", "選択中の設定 (なし)");
                return;
            }

            int selIdx = Mathf.Clamp(st.selectedIndex, 0, st.items.Count - 1);
            st.selectedIndex = selIdx;
            PlaylistItem item = st.items[selIdx];
            string motionName = GetMotionDisplayName(item.motionSlotIndex);

            if (selectedSettingHeaderText != null)
            {
                string hdrStr = autoTransitionEnabled
                    ? UiLocalizationManager.Format("auto_transition.selected_locked_format", "選択中の設定 ({0}. {1})  ロック中", selIdx + 1, motionName)
                    : UiLocalizationManager.Format("auto_transition.selected_format", "選択中の設定 ({0}. {1})", selIdx + 1, motionName);
                UiLocalizationManager.ApplyText(selectedSettingHeaderText, hdrStr);
            }

            _suppressSliderCallbacks = true;
            try
            {
                if (bpmRangeSlider != null)
                    bpmRangeSlider.SetRange(item.minBpm, item.maxBpm, notify: false);
                if (reachTimeSlider != null)
                    reachTimeSlider.SetRange(item.reachMinSec, item.reachMaxSec, notify: false);
                if (transitionTimeSlider != null)
                    transitionTimeSlider.SetRange(item.transitionMinSec, item.transitionMaxSec, notify: false);
            }
            finally
            {
                _suppressSliderCallbacks = false;
            }

            RefreshCurveVisuals(item);
            ApplySwitchVisual(decelerateSwitch, item.decelerateAfterPeak, locked: !editable);
        }

        private void RefreshCurveVisuals(PlaylistItem item)
        {
            if (item == null) return;

            int curveIdx = (int)item.curveType;
            string curveName = SpeedCurveGraphControl.GetCurveDisplayName(item.curveType);
            if (curveTitleText != null)
            {
                curveTitleText.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "<color=#F2DE9C>{0}</color>  <size=90%><color=#ADADB7>{1} / {2}</color></size>",
                    curveName,
                    curveIdx + 1,
                    SpeedCurveGraphControl.CurveTypeCount);
            }

            if (curveGraph != null)
                curveGraph.SetState(item.curveType, item.minBpm, item.maxBpm);
        }

        private void RefreshMotionPickerButtons()
        {
            string sceneName = GetActiveSceneDisplayName();
            if (pickerTitleText != null)
                UiLocalizationManager.ApplyText(pickerTitleText, UiLocalizationManager.Format("auto_transition.picker_title_format", "モーションを追加 ({0})", sceneName));

            int motionCount = GetActiveSceneMotionCount();
            if (pickerMotionButtons == null)
                return;

            for (int i = 0; i < pickerMotionButtons.Length; i++)
            {
                bool visible = i < motionCount;
                PickerMotionButtonRefs btnRef = pickerMotionButtons[i];
                if (btnRef.root != null)
                    btnRef.root.SetActive(visible);
                if (visible && btnRef.label != null)
                    UiLocalizationManager.ApplyText(btnRef.label, GetMotionDisplayName(i));
            }
        }

        private static void ApplyPillVisual(TogglePillRefs pill, bool active, bool locked = false)
        {
            if (pill.button != null)
            {
                ColorBlock cb = pill.button.colors;
                cb.disabledColor = Color.white;
                pill.button.colors = cb;
                pill.button.interactable = !locked;
            }
            float dim = locked ? 0.62f : 1f;
            if (pill.background != null)
            {
                Color c = active ? ColActiveBg : ColInactiveBg;
                pill.background.color = new Color(c.r * dim, c.g * dim, c.b * dim, c.a);
            }
            if (pill.border != null)
            {
                Color c = active ? ColActiveBorder : ColInactiveBorder;
                pill.border.color = new Color(c.r, c.g, c.b, c.a * (locked ? 0.55f : 1f));
            }
            if (pill.label != null)
            {
                Color c = active ? ColActiveText : ColSubtleText;
                pill.label.color = new Color(c.r * dim, c.g * dim, c.b * dim, c.a);
            }
        }

        private static void ApplySwitchVisual(SwitchToggleRefs sw, bool isOn, bool locked = false)
        {
            float dim = locked ? 0.58f : 1f;
            if (sw.trackBackground != null)
            {
                Color c = isOn ? ColSwitchOnBg : ColSwitchOffBg;
                sw.trackBackground.color = new Color(c.r * dim, c.g * dim, c.b * dim, c.a);
            }
            if (sw.trackBorder != null)
            {
                Color c = isOn ? ColSwitchOnBorder : ColSwitchOffBorder;
                sw.trackBorder.color = new Color(c.r * dim, c.g * dim, c.b * dim, c.a);
            }
            if (sw.knobRect != null)
            {
                float knobOffset = 15.5f;
                if (sw.trackBackground != null)
                {
                    RectTransform tr = sw.trackBackground.rectTransform;
                    if (tr != null && tr.sizeDelta.x > 20f)
                        knobOffset = (tr.sizeDelta.x - sw.knobRect.sizeDelta.x) * 0.5f - 4f;
                }
                sw.knobRect.anchoredPosition = new Vector2(isOn ? knobOffset : -knobOffset, 0f);
            }
        }

        private ScenePlaylistState GetActiveScenePlaylist()
        {
            EnsureScenePlaylistsInitialized();
            if (_scenePlaylists == null || _scenePlaylists.Length == 0)
                return null;

            int sceneIdx = menuController != null ? menuController.ActiveSceneIndex : 2;
            sceneIdx = Mathf.Clamp(sceneIdx, 0, _scenePlaylists.Length - 1);
            return _scenePlaylists[sceneIdx];
        }

        private int GetActiveSceneMotionCount()
        {
            SettingsUiSceneCatalog catalog = menuController != null ? menuController.Catalog : null;
            if (catalog == null || catalog.scenes == null || catalog.scenes.Length == 0)
                return 0;

            int sceneIdx = Mathf.Clamp(menuController != null ? menuController.ActiveSceneIndex : 2, 0, catalog.scenes.Length - 1);
            SettingsUiSceneCatalog.SceneEntry sc = catalog.scenes[sceneIdx];
            return sc != null && sc.motions != null ? sc.motions.Length : 0;
        }

        private string GetActiveSceneDisplayName()
        {
            if (menuController != null)
                return menuController.GetLocalizedSceneDisplayName(menuController.ActiveSceneIndex);

            return UiLocalizationManager.Get("scene_motion.scenes.2", "膝上");
        }

        private string GetMotionDisplayName(int motionSlotIndex)
        {
            if (menuController != null)
                return menuController.GetLocalizedMotionDisplayName(menuController.ActiveSceneIndex, motionSlotIndex);

            return UiLocalizationManager.Format("scene_motion.motion_format", "モーション {0}", motionSlotIndex + 1);
        }

        private void BindListeners()
        {
            if (_listenersBound) return;
            _listenersBound = true;

            if (menuController == null)
                menuController = GetComponent<SettingsMenuController>();
            if (menuController != null)
                menuController.OnSceneChanged += HandleMenuSceneChanged;

            if (loopPill.button != null)
                loopPill.button.onClick.AddListener(ToggleLoop);
            if (shufflePill.button != null)
                shufflePill.button.onClick.AddListener(ToggleShuffle);
            if (autoToggleSwitch.button != null)
                autoToggleSwitch.button.onClick.AddListener(ToggleAutoTransition);

            if (playlistChips != null)
            {
                for (int i = 0; i < playlistChips.Length; i++)
                {
                    int idx = i;
                    if (playlistChips[i].selectButton != null)
                        playlistChips[i].selectButton.onClick.AddListener(() => SelectPlaylistItem(idx));
                    if (playlistChips[i].removeButton != null)
                        playlistChips[i].removeButton.onClick.AddListener(() => RemovePlaylistItem(idx));
                }
            }

            if (addMotionButton != null)
                addMotionButton.onClick.AddListener(OpenMotionPicker);

            if (curvePrevButton != null)
                curvePrevButton.onClick.AddListener(SelectPrevCurve);
            if (curveNextButton != null)
                curveNextButton.onClick.AddListener(SelectNextCurve);

            if (decelerateSwitch.button != null)
                decelerateSwitch.button.onClick.AddListener(ToggleSelectedDecelerateAfterPeak);

            if (bpmRangeSlider != null)
                bpmRangeSlider.OnRangeChanged += HandleBpmRangeSliderChanged;
            if (reachTimeSlider != null)
                reachTimeSlider.OnRangeChanged += HandleReachSliderChanged;
            if (transitionTimeSlider != null)
                transitionTimeSlider.OnRangeChanged += HandleTransitionSliderChanged;

            if (pickerBackdropCloseButton != null)
                pickerBackdropCloseButton.onClick.AddListener(CloseMotionPicker);
            if (pickerCloseButton != null)
                pickerCloseButton.onClick.AddListener(CloseMotionPicker);

            if (pickerMotionButtons != null)
            {
                for (int i = 0; i < pickerMotionButtons.Length; i++)
                {
                    int mIdx = i;
                    if (pickerMotionButtons[i].button != null)
                        pickerMotionButtons[i].button.onClick.AddListener(() => AddPlaylistItem(mIdx));
                }
            }
        }

        [Serializable]
        public class AutoTransitionSaveSnapshot
        {
            public bool loopEnabled = true;
            public bool shuffleEnabled = false;
            public bool autoTransitionEnabled = false;
            public ScenePlaylistState[] scenePlaylists = Array.Empty<ScenePlaylistState>();
        }

        public AutoTransitionSaveSnapshot CaptureSaveSnapshot()
        {
            EnsureScenePlaylistsInitialized();
            var copyPlaylists = new ScenePlaylistState[_scenePlaylists.Length];
            for (int s = 0; s < _scenePlaylists.Length; s++)
            {
                var src = _scenePlaylists[s];
                var dst = new ScenePlaylistState
                {
                    selectedIndex = src != null ? src.selectedIndex : -1,
                    items = new List<PlaylistItem>(src != null && src.items != null ? src.items.Count : 0)
                };
                if (src != null && src.items != null)
                {
                    for (int i = 0; i < src.items.Count; i++)
                    {
                        if (src.items[i] != null)
                            dst.items.Add(src.items[i].Clone());
                    }
                }
                copyPlaylists[s] = dst;
            }

            return new AutoTransitionSaveSnapshot
            {
                loopEnabled = loopEnabled,
                shuffleEnabled = shuffleEnabled,
                autoTransitionEnabled = autoTransitionEnabled,
                scenePlaylists = copyPlaylists
            };
        }

        public void ApplySaveSnapshot(AutoTransitionSaveSnapshot snapshot)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            if (snapshot == null) return;
            EnsureScenePlaylistsInitialized();
            CloseMotionPicker();

            // First stop active auto-transition so Tab 0/1 state unlocks cleanly
            if (autoTransitionEnabled)
                SetAutoTransitionEnabled(false);

            loopEnabled = snapshot.loopEnabled;
            shuffleEnabled = snapshot.shuffleEnabled;

            if (snapshot.scenePlaylists != null)
            {
                int count = Mathf.Min(_scenePlaylists.Length, snapshot.scenePlaylists.Length);
                for (int s = 0; s < count; s++)
                {
                    var src = snapshot.scenePlaylists[s];
                    var dst = _scenePlaylists[s] ?? (_scenePlaylists[s] = new ScenePlaylistState());
                    dst.items.Clear();
                    if (src != null && src.items != null)
                    {
                        for (int i = 0; i < src.items.Count && dst.items.Count < MaxPlaylistItems; i++)
                        {
                            if (src.items[i] != null)
                            {
                                var cloned = src.items[i].Clone();
                                cloned.reachMinSec = Mathf.Clamp(Mathf.Min(cloned.reachMinSec, cloned.reachMaxSec), ReachTimeMinLimitSec, ReachTimeMaxLimitSec);
                                cloned.reachMaxSec = Mathf.Clamp(Mathf.Max(cloned.reachMinSec, cloned.reachMaxSec), cloned.reachMinSec, ReachTimeMaxLimitSec);
                                cloned.transitionMinSec = Mathf.Clamp(Mathf.Min(cloned.transitionMinSec, cloned.transitionMaxSec), TransitionTimeMinLimitSec, TransitionTimeMaxLimitSec);
                                cloned.transitionMaxSec = Mathf.Clamp(Mathf.Max(cloned.transitionMinSec, cloned.transitionMaxSec), cloned.transitionMinSec, TransitionTimeMaxLimitSec);
                                dst.items.Add(cloned);
                            }
                        }
                    }
                    dst.selectedIndex = dst.items.Count > 0
                        ? Mathf.Clamp(src != null ? src.selectedIndex : 0, 0, dst.items.Count - 1)
                        : -1;
                }
            }

            RefreshAllVisuals();
            if (snapshot.autoTransitionEnabled && CurrentPlaylistCount > 0)
                SetAutoTransitionEnabled(true);
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            SettingsMenuController menuCtrl,
            TMP_Text countTxt,
            RectTransform badgeRt,
            TMP_Text badgeTxt,
            TogglePillRefs loopRef,
            TogglePillRefs shuffleRef,
            TMP_Text autoLbl,
            SwitchToggleRefs autoSw,
            ScrollRect scrollRect,
            PlaylistChipRefs[] chips,
            Button addBtn,
            CanvasGroup addCg,
            CanvasGroup cardCg,
            TMP_Text selHdrTxt,
            DualRangeSliderControl bpmSlider,
            DualRangeSliderControl reachSlider,
            DualRangeSliderControl transSlider,
            TMP_Text curveHdrTxt,
            Button prevBtn,
            Button nextBtn,
            SpeedCurveGraphControl graphCtrl,
            SwitchToggleRefs decelSw,
            GameObject popupGo,
            Button backdropBtn,
            Button popupCloseBtn,
            TMP_Text popupTitleTxt,
            PickerMotionButtonRefs[] popupMotionBtns)
        {
            menuController = menuCtrl;
            playlistCountText = countTxt;
            sceneBadgeRect = badgeRt;
            sceneBadgeText = badgeTxt;
            loopPill = loopRef;
            shufflePill = shuffleRef;
            autoToggleLabel = autoLbl;
            autoToggleSwitch = autoSw;
            playlistScrollRect = scrollRect;
            playlistChips = chips;
            addMotionButton = addBtn;
            addMotionCanvasGroup = addCg;
            settingsCardCanvasGroup = cardCg;
            selectedSettingHeaderText = selHdrTxt;
            bpmRangeSlider = bpmSlider;
            reachTimeSlider = reachSlider;
            transitionTimeSlider = transSlider;
            curveTitleText = curveHdrTxt;
            curvePrevButton = prevBtn;
            curveNextButton = nextBtn;
            curveGraph = graphCtrl;
            decelerateSwitch = decelSw;
            pickerPopupRoot = popupGo;
            pickerBackdropCloseButton = backdropBtn;
            pickerCloseButton = popupCloseBtn;
            pickerTitleText = popupTitleTxt;
            pickerMotionButtons = popupMotionBtns;
        }
#endif
    }
}
