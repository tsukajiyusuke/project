using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRGame.Lipsync;
using VRGame.SoftBody;

namespace VRGame.UI
{
    /// <summary>
    /// Runtime controller for the 4-tab World Space Settings Menu UI.
    /// Tab 0 (シーン・モーション): Scene selector (5 scenes), dynamic Motion selector (2-column grid),
    /// and 0..140 BPM analog speed gauge directly driving Animator MotionSpeed.
    /// Tabs 1..3 (自動遷移 / キャラクター / 環境・設定) are wired as ready page containers.
    /// </summary>
    public class SettingsMenuController : MonoBehaviour
    {
        [Serializable]
        public struct TabSlotRefs
        {
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
            public GameObject pageRoot;
        }

        [Serializable]
        public struct SceneButtonRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
        }

        [Serializable]
        public struct MotionButtonRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public GameObject playIcon;
            public TMP_Text label;
        }

        [Header("Data & Runtime Targets")]
        [SerializeField] private SettingsUiSceneCatalog catalog;
        [SerializeField] private Animator targetAnimator;
        [SerializeField] private CharacterFaceExpressionController targetFaceController;
        [SerializeField] private MotionTransitionPoseBlender motionPoseBlender;
        [SerializeField] private SceneTransitionFader sceneFader;
        [SerializeField] private PartnerEyeViewpointController eyeViewpoint;
        [SerializeField] private bool autoBindTargetInScene = true;

        [Header("Transition Feel")]
        [Range(0.10f, 5.00f)] [SerializeField] private float sameSceneMotionBlendSec = 1.0f;
        [SerializeField] private bool useBlackoutOnSceneSwitch = true;
        [SerializeField] private bool useBlackoutOnKneelBMotionSwitch = true;

        [Header("Animator Parameter Names")]
        [SerializeField] private string postureModeParam = "PostureMode";
        [SerializeField] private string motionIndexParam = "MotionIndex";
        [SerializeField] private string motionSpeedParam = "MotionSpeed";

        [Header("Initial State")]
        [SerializeField] private int initialTabIndex = 0;
        [SerializeField] private int initialSceneIndex = 2; // 膝上
        [SerializeField] private int initialMotionSlotIndex = 0; // モーション 1

        [Header("UI Slot References")]
        [SerializeField] private TabSlotRefs[] tabs = Array.Empty<TabSlotRefs>();
        [SerializeField] private SceneButtonRefs[] sceneButtons = Array.Empty<SceneButtonRefs>();
        [SerializeField] private MotionButtonRefs[] motionButtons = Array.Empty<MotionButtonRefs>();
        [SerializeField] private BpmGaugeControl bpmGauge;
        [SerializeField] private CharacterAppearanceController characterAppearance;
        [SerializeField] private AutoTransitionController autoTransition;
        [SerializeField] private AdvancedSettingsController advancedSettings;

        [Header("Quit Game UI (Top-Right Detached Card + Confirmation Modal)")]
        [SerializeField] private RectTransform quitCardRect;
        [SerializeField] private Button quitGameButton;
        [SerializeField] private GameObject quitConfirmModalRoot;
        [SerializeField] private Button quitBackdropButton;
        [SerializeField] private Button quitCancelButton;
        [SerializeField] private Button quitConfirmButton;

        [Header("Visual Theme (Dark Frosted Glass + Champagne Gold)")]
        [SerializeField] private Color tabActiveBg = new Color(0.185f, 0.168f, 0.125f, 1.00f);
        [SerializeField] private Color tabInactiveBg = new Color(0f, 0f, 0f, 0f);
        [SerializeField] private Color tabActiveBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        [SerializeField] private Color tabInactiveBorder = new Color(0f, 0f, 0f, 0f);
        [SerializeField] private Color tabActiveText = new Color(0.97f, 0.89f, 0.63f, 1f);
        [SerializeField] private Color tabInactiveText = new Color(0.82f, 0.82f, 0.86f, 1f);

        [SerializeField] private Color buttonActiveBg = new Color(0.185f, 0.168f, 0.125f, 1.00f);
        [SerializeField] private Color buttonInactiveBg = new Color(0.145f, 0.148f, 0.165f, 0.985f);
        [SerializeField] private Color buttonActiveBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        [SerializeField] private Color buttonInactiveBorder = new Color(0.40f, 0.40f, 0.44f, 0.62f);
        [SerializeField] private Color buttonActiveText = new Color(0.97f, 0.89f, 0.63f, 1f);
        [SerializeField] private Color buttonInactiveText = new Color(0.92f, 0.92f, 0.95f, 1f);

        private int _postureModeHash;
        private int _motionIndexHash;
        private int _motionSpeedHash;
        private bool _listenersBound;
        private bool _isInitializing;
        private bool _isApplyingSavedState;
        private bool _isApplyingSequenceBpm;
        private int _pendingBlackoutSceneIndex = -1;
        private int _pendingBlackoutMotionSlot = -1;
        private bool _isMotionTransitionHoldActive;
        private float _motionTransitionHoldRemainingSec;
        private bool _motionTransitionPhaseSnapped;
        private float _pendingTargetCyclePhase01;
        private float _pendingResolvedTargetNormTime;
        private bool _hasResolvedTargetNormTime;
        private Kneel02PartnerController _cachedKneel02Ctrl;
        private bool _autoTransitionControlLocked;
        private bool _sequenceControlLocked;
        private Action _quitHandlerOverride;
        private SettingsMenuInputAndPlacement _inputPlacement;

        public int ActiveTabIndex { get; private set; }
        public int ActiveSceneIndex { get; private set; }
        public int ActiveMotionSlotIndex { get; private set; }
        public bool IsSequenceControlLocked => _sequenceControlLocked;
        public int InitialSceneIndex => initialSceneIndex;
        public int InitialMotionSlotIndex => initialMotionSlotIndex;
        public int TabCount => tabs != null ? tabs.Length : 0;
        public bool IsTabButtonVisible(int tabIndex) =>
            tabs != null && tabIndex >= 0 && tabIndex < tabs.Length &&
            tabs[tabIndex].button != null && tabs[tabIndex].button.gameObject.activeSelf;

        public bool IsManualControlLocked => _autoTransitionControlLocked || _sequenceControlLocked || DemoEditionPolicy.IsDemoEdition;
        public bool IsSuppressingVoiceEvents => _isInitializing || _isApplyingSavedState;
        public bool IsApplyingSequenceBpm => _isApplyingSequenceBpm;
        public float CurrentBpm => bpmGauge != null ? bpmGauge.CurrentBpm : (catalog != null ? catalog.defaultBpm : 70f);
        public float CurrentMotionSpeed { get; private set; } = 1f;
        public SettingsUiSceneCatalog Catalog => catalog;
        public Animator TargetAnimator => targetAnimator;
        public CharacterFaceExpressionController TargetFaceController => targetFaceController;
        public CharacterAppearanceController CharacterAppearance => characterAppearance;
        public AutoTransitionController AutoTransition => autoTransition;
        public AdvancedSettingsController AdvancedSettings => advancedSettings;
        public SceneTransitionFader SceneFader => sceneFader;
        public PartnerEyeViewpointController EyeViewpoint => eyeViewpoint;
        public MotionTransitionPoseBlender MotionPoseBlender => motionPoseBlender;
        public bool UseBlackoutOnSceneSwitch => useBlackoutOnSceneSwitch;
        public bool UseBlackoutOnKneelBMotionSwitch => useBlackoutOnKneelBMotionSwitch;
        public bool IsPendingBlackoutMotionSwitch => _pendingBlackoutMotionSlot >= 0;
        public int EffectiveMotionSlotIndex => _pendingBlackoutMotionSlot >= 0 ? _pendingBlackoutMotionSlot : ActiveMotionSlotIndex;
#if UNITY_EDITOR
        public bool EditorForceBlackoutTransitionsForTesting { get; set; }
#endif
        public bool IsMotionTransitionHoldActive => _isMotionTransitionHoldActive;
        public float SameSceneMotionBlendSec => sameSceneMotionBlendSec;
        public float PendingTargetCyclePhase01 => _pendingTargetCyclePhase01;
        public RectTransform QuitCardRect => quitCardRect;
        public Button QuitGameButton => quitGameButton;
        public bool IsQuitConfirmModalOpen => quitConfirmModalRoot != null && quitConfirmModalRoot.activeSelf;

        public event Action<int> OnTabChanged;
        public event Action OnQuitGameRequested;
        public event Action<int, SettingsUiSceneCatalog.SceneEntry> OnSceneChanged;
        public event Action<int, SettingsUiSceneCatalog.MotionEntry> OnMotionChanged;
        /// <summary>Fired when a motion slot is explicitly chosen (isAutoTransition=false for manual click, true for Tab 1 AutoTransition).</summary>
        public event Action<int, SettingsUiSceneCatalog.MotionEntry, bool> OnMotionSelectionTriggered;
        public event Action<float, float> OnBpmAndSpeedChanged;
        /// <summary>Fired right when a smooth motion transition starts: (durationSec, targetCyclePhase01 in [0..1)).</summary>
        public event Action<float, float> OnMotionTransitionStarted;
        /// <summary>Fired when the smooth motion transition finishes and the incoming motion resumes at targetCyclePhase01.</summary>
        public event Action OnMotionTransitionCompleted;

        private void Awake()
        {
            CacheParameterHashes();
            BindListeners();
        }

        private void OnEnable()
        {
            UiLocalizationManager.OnLocalizationReloaded += HandleLocalizationReloaded;
        }

        private void Start()
        {
            if (autoBindTargetInScene && targetAnimator == null)
                TryAutoBindCharacterTargets();

            InitializeState();
        }

        private void HandleLocalizationReloaded()
        {
            ApplyLocalizedLabels();
        }

        public void ApplyLocalizedLabels()
        {
            UiLocalizationManager.EnsureLoaded();

            // Refresh all static UiLocalizedText components under this menu (including inactive tab pages & modals)
            UiLocalizedText[] staticTexts = GetComponentsInChildren<UiLocalizedText>(includeInactive: true);
            for (int i = 0; i < staticTexts.Length; i++)
            {
                if (staticTexts[i] != null)
                    staticTexts[i].ApplyLocalization();
            }

            // Refresh Tab bar labels
            string[] tabKeys =
            {
                "menu.tabs.scene_motion",
                "menu.tabs.auto_transition",
                "menu.tabs.character",
                "menu.tabs.advanced"
            };
            if (tabs != null)
            {
                for (int i = 0; i < tabs.Length && i < tabKeys.Length; i++)
                {
                    if (tabs[i].label != null)
                        UiLocalizationManager.ApplyKey(tabs[i].label, tabKeys[i], tabs[i].label.text);
                }
            }

            RefreshSceneButtonLabels();
            SettingsUiSceneCatalog.SceneEntry activeScene = GetActiveSceneEntry();
            if (activeScene != null)
                RebuildMotionButtonsForScene(activeScene);

            if (bpmGauge != null)
                bpmGauge.RefreshLocalization();
        }

        public string GetLocalizedSceneDisplayName(int sceneIndex)
        {
            if (catalog == null || catalog.scenes == null || sceneIndex < 0 || sceneIndex >= catalog.scenes.Length)
                return UiLocalizationManager.Format("scene_motion.scene_fallback_format", "シーン {0}", sceneIndex + 1);

            SettingsUiSceneCatalog.SceneEntry sc = catalog.scenes[sceneIndex];
            if (sc == null)
                return UiLocalizationManager.Format("scene_motion.scene_fallback_format", "シーン {0}", sceneIndex + 1);

            string fallback = !string.IsNullOrEmpty(sc.displayName)
                ? sc.displayName
                : UiLocalizationManager.Format("scene_motion.scene_fallback_format", "シーン {0}", sceneIndex + 1);

            return UiLocalizationManager.Get($"scene_motion.scenes.{sceneIndex}", fallback);
        }

        public string GetLocalizedMotionDisplayName(int sceneIndex, int motionSlotIndex)
        {
            string perSceneKey = $"scene_motion.motions.{sceneIndex}.{motionSlotIndex}";
            if (UiLocalizationManager.TryGetActiveOverride(perSceneKey, out string perSceneOverride) &&
                !string.IsNullOrEmpty(perSceneOverride))
            {
                return perSceneOverride;
            }

            if (UiLocalizationManager.TryGetActiveOverride("scene_motion.motion_format", out string _))
            {
                string formatted = UiLocalizationManager.Format("scene_motion.motion_format", "モーション {0}", motionSlotIndex + 1);
                if (!string.IsNullOrEmpty(formatted))
                    return formatted;
            }

            string builtinPerScene = UiLocalizationManager.Get(perSceneKey, string.Empty);
            if (!string.IsNullOrEmpty(builtinPerScene))
                return builtinPerScene;

            if (catalog != null && catalog.scenes != null && sceneIndex >= 0 && sceneIndex < catalog.scenes.Length)
            {
                SettingsUiSceneCatalog.SceneEntry sc = catalog.scenes[sceneIndex];
                if (sc != null && sc.motions != null && motionSlotIndex >= 0 && motionSlotIndex < sc.motions.Length &&
                    !string.IsNullOrEmpty(sc.motions[motionSlotIndex].displayName))
                {
                    return sc.motions[motionSlotIndex].displayName;
                }
            }
            return UiLocalizationManager.Format("scene_motion.motion_format", "モーション {0}", motionSlotIndex + 1);
        }

        private void Update()
        {
            if (!_isMotionTransitionHoldActive)
                return;

            _motionTransitionHoldRemainingSec -= Time.deltaTime;
            bool blenderDone = motionPoseBlender != null && !motionPoseBlender.IsBlending && _motionTransitionHoldRemainingSec <= 0f;
            if (_motionTransitionHoldRemainingSec <= 0f || blenderDone)
            {
                _isMotionTransitionHoldActive = false;
                _motionTransitionHoldRemainingSec = 0f;
                _hasResolvedTargetNormTime = false;
                OnMotionTransitionCompleted?.Invoke();
            }
        }

        /// <summary>
        /// Captures the outgoing motion's exact live position within a single round-trip stroke cycle [0..1)
        /// using the currently active Animator clip's own length so the incoming motion continues smoothly
        /// from the exact same cycle phase without ever passing through the initial pose.
        /// </summary>
        public float CaptureCurrentCyclePhase01()
        {
            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null)
                return 0f;

            bool inTrans = targetAnimator.IsInTransition(0);
            AnimatorStateInfo st = inTrans
                ? targetAnimator.GetNextAnimatorStateInfo(0)
                : targetAnimator.GetCurrentAnimatorStateInfo(0);
            AnimatorClipInfo[] clips = inTrans
                ? targetAnimator.GetNextAnimatorClipInfo(0)
                : targetAnimator.GetCurrentAnimatorClipInfo(0);
            float clipLen = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.length : 0f;
            int cycles = ResolveCyclesForClipLength(ActiveSceneIndex, ActiveMotionSlotIndex, clipLen);
            return Mathf.Repeat(st.normalizedTime * cycles, 1f);
        }

        /// <summary>
        /// Samples the active Animator state's exact monotonically advancing round-trip stroke progress
        /// (st.normalizedTime * cycles) and within-cycle phase [0..1) so per-stroke runtime hooks
        /// (e.g., sequential Idling / N_Idling voices) fire strictly at the start of each round-trip cycle.
        /// </summary>
        public bool TrySampleMotionCycleProgress(
            out int stateHash,
            out float totalCycleProgress,
            out float cyclePhase01,
            out float rawNormalizedTime)
        {
            stateHash = 0;
            totalCycleProgress = 0f;
            cyclePhase01 = 0f;
            rawNormalizedTime = 0f;

            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null)
                return false;

            bool inTrans = targetAnimator.IsInTransition(0);
            AnimatorStateInfo st = inTrans
                ? targetAnimator.GetNextAnimatorStateInfo(0)
                : targetAnimator.GetCurrentAnimatorStateInfo(0);
            AnimatorClipInfo[] clips = inTrans
                ? targetAnimator.GetNextAnimatorClipInfo(0)
                : targetAnimator.GetCurrentAnimatorClipInfo(0);

            float clipLen = (clips != null && clips.Length > 0 && clips[0].clip != null) ? clips[0].clip.length : 0f;
            if (clipLen <= 0.05f && catalog != null && catalog.scenes != null &&
                ActiveSceneIndex >= 0 && ActiveSceneIndex < catalog.scenes.Length)
            {
                var sc = catalog.scenes[ActiveSceneIndex];
                if (sc != null && sc.motions != null &&
                    ActiveMotionSlotIndex >= 0 && ActiveMotionSlotIndex < sc.motions.Length)
                {
                    clipLen = sc.motions[ActiveMotionSlotIndex].clipDurationSec;
                }
            }

            int cycles = ResolveCyclesForClipLength(ActiveSceneIndex, ActiveMotionSlotIndex, clipLen);
            stateHash = st.fullPathHash;
            rawNormalizedTime = st.normalizedTime;
            totalCycleProgress = rawNormalizedTime * cycles;
            cyclePhase01 = Mathf.Repeat(totalCycleProgress, 1f);
            return true;
        }

        /// <summary>
        /// Converts a within-1-cycle phase [0..1) into the destination clip's normalizedTime [0..1/cycles).
        /// Pass explicitClipLenSec &gt; 0 whenever known to avoid ever reading an outgoing clip's length.
        /// </summary>
        public float ComputeNormalizedTimeForCyclePhase(float cyclePhase01, int sceneIndex, int motionSlotIndex, float explicitClipLenSec = 0f)
        {
            int cycles = explicitClipLenSec > 0.05f
                ? ResolveCyclesForClipLength(sceneIndex, motionSlotIndex, explicitClipLenSec)
                : ResolveCyclesInCurrentClip(sceneIndex, motionSlotIndex);
            return Mathf.Repeat(cyclePhase01, 1f) / Mathf.Max(1, cycles);
        }

        public int ResolveCyclesForClipLength(int sceneIndex, int motionSlotIndex, float clipLenSec)
        {
            float baseBpm = 0f;
            if (catalog != null && catalog.scenes != null && sceneIndex >= 0 && sceneIndex < catalog.scenes.Length)
            {
                var sc = catalog.scenes[sceneIndex];
                if (sc != null && sc.motions != null && motionSlotIndex >= 0 && motionSlotIndex < sc.motions.Length)
                    baseBpm = sc.motions[motionSlotIndex].baseBpmOverride;
            }

            if (baseBpm > 0.1f && clipLenSec > 0.05f)
                return Mathf.Max(1, Mathf.RoundToInt(baseBpm * clipLenSec / 60f));

            return 1;
        }

        public int ResolveCyclesInCurrentClip(int sceneIndex, int motionSlotIndex)
        {
            float clipLen = 0f;
            if (targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
            {
                AnimatorClipInfo[] clips = targetAnimator.IsInTransition(0)
                    ? targetAnimator.GetNextAnimatorClipInfo(0)
                    : targetAnimator.GetCurrentAnimatorClipInfo(0);
                if (clips != null && clips.Length > 0 && clips[0].clip != null)
                    clipLen = clips[0].clip.length;
            }

            return ResolveCyclesForClipLength(sceneIndex, motionSlotIndex, clipLen);
        }

        /// <summary>
        /// Immediately switches targetAnimator into the destination state matching current PostureMode/MotionIndex
        /// at the exact normalizedTime corresponding to cyclePhase01 (computed strictly from the destination clip's
        /// own length!), bypassing Unity's 0.25s crossfade through t=0 and keeping MotionSpeed live (zero stutter).
        /// Uses catalog.animatorStateName + clipDurationSec directly when available to avoid any probe Update(0f)
        /// that would abort an AnyState transition and cause a 1-frame partner/mesh flicker.
        /// </summary>
        private bool JumpAnimatorToDestinationAtCyclePhase(int sceneIndex, int motionSlotIndex, float cyclePhase01)
        {
            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null || !targetAnimator.isActiveAndEnabled)
                return false;

            int destHash = 0;
            float destClipLen = 0f;

            if (catalog != null && catalog.scenes != null && sceneIndex >= 0 && sceneIndex < catalog.scenes.Length)
            {
                var sc = catalog.scenes[sceneIndex];
                if (sc != null && sc.motions != null && motionSlotIndex >= 0 && motionSlotIndex < sc.motions.Length)
                {
                    var m = sc.motions[motionSlotIndex];
                    if (!string.IsNullOrWhiteSpace(m.animatorStateName))
                    {
                        destHash = Animator.StringToHash(m.animatorStateName);
                        destClipLen = m.clipDurationSec;
                    }
                }
            }

            // Fallback only if catalog metadata was not yet populated
            if (destHash == 0)
            {
                int prevHash = targetAnimator.GetCurrentAnimatorStateInfo(0).fullPathHash;
                targetAnimator.Update(0f);
                if (!targetAnimator.IsInTransition(0) && targetAnimator.GetCurrentAnimatorStateInfo(0).fullPathHash == prevHash)
                    targetAnimator.Update(1e-4f);

                bool inTrans = targetAnimator.IsInTransition(0);
                AnimatorStateInfo destInfo = inTrans
                    ? targetAnimator.GetNextAnimatorStateInfo(0)
                    : targetAnimator.GetCurrentAnimatorStateInfo(0);
                AnimatorClipInfo[] destClips = inTrans
                    ? targetAnimator.GetNextAnimatorClipInfo(0)
                    : targetAnimator.GetCurrentAnimatorClipInfo(0);

                destHash = destInfo.fullPathHash;
                destClipLen = (destClips != null && destClips.Length > 0 && destClips[0].clip != null)
                    ? destClips[0].clip.length
                    : 0f;
            }

            if (destHash == 0)
                return false;

            float targetNorm = ComputeNormalizedTimeForCyclePhase(cyclePhase01, sceneIndex, motionSlotIndex, destClipLen);
            _pendingResolvedTargetNormTime = targetNorm;
            _hasResolvedTargetNormTime = true;
            _motionTransitionPhaseSnapped = true;

            targetAnimator.Play(destHash, 0, targetNorm);
            bool suppressTeardown = motionPoseBlender != null && motionPoseBlender.IsBlending;
            if (suppressTeardown)
                SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown = true;
            try
            {
                targetAnimator.Update(0f);
            }
            finally
            {
                if (suppressTeardown)
                    SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown = false;
            }

            // Re-affirm active partner GameObject immediately across ALL 6 partner controllers
            // so zero 1-frame partner disappearance/pose flicker can occur before LateUpdate renders!
            var seizaCtrl = targetAnimator.GetComponent<SeizaSupinePartnerController>();
            if (seizaCtrl != null && seizaCtrl.enabled && seizaCtrl.SeizaPartnerActive)
                seizaCtrl.StepPreSoftBody(0f);
            var forearmCtrl = targetAnimator.GetComponent<ForearmLegGrabPartnerController>();
            if (forearmCtrl != null && forearmCtrl.enabled && forearmCtrl.ForearmLegGrabActive)
                forearmCtrl.StepPreSoftBody();
            var kneelCtrl = targetAnimator.GetComponent<KneelUprightPartnerController>();
            if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive)
                kneelCtrl.StepPreSoftBody(0f);
            var kneel02Ctrl = ResolveKneel02Controller();
            if (kneel02Ctrl != null && kneel02Ctrl.enabled && kneel02Ctrl.Kneel02PartnerActive)
                kneel02Ctrl.StepPostSoftBody();
            var afCtrl = targetAnimator.GetComponent<AllFoursUpperBodyPostureController>();
            if (afCtrl != null && afCtrl.enabled && afCtrl.allFoursActive)
                afCtrl.StepAllFoursPosture();
            var supineCtrl = targetAnimator.GetComponent<SupineStraddlePartnerController>();
            if (supineCtrl != null && supineCtrl.enabled && supineCtrl.SupineStraddleActive)
                supineCtrl.StepPreSoftBody();

            return true;
        }

        private void OnDisable()
        {
            UiLocalizationManager.OnLocalizationReloaded -= HandleLocalizationReloaded;
            _pendingBlackoutSceneIndex = -1;
            _pendingBlackoutMotionSlot = -1;
            _isMotionTransitionHoldActive = false;
            _motionTransitionHoldRemainingSec = 0f;
            _motionTransitionPhaseSnapped = false;
            _hasResolvedTargetNormTime = false;
            CloseQuitConfirmModal();
        }

        private void OnDestroy()
        {
            if (bpmGauge != null)
                bpmGauge.OnBpmChanged -= HandleBpmChanged;
            if (_inputPlacement != null)
                _inputPlacement.OnMenuOpenChanged -= HandleMenuOpenChanged;
        }

        public void SetQuitHandlerForTesting(Action handler)
        {
            _quitHandlerOverride = handler;
        }

        public void RequestQuitGame()
        {
            if (quitConfirmModalRoot != null)
                quitConfirmModalRoot.SetActive(true);
            else
                ConfirmQuitGame();
        }

        public void CancelQuitGame()
        {
            CloseQuitConfirmModal();
        }

        public void CloseQuitConfirmModal()
        {
            if (quitConfirmModalRoot != null)
                quitConfirmModalRoot.SetActive(false);
        }

        public void ConfirmQuitGame()
        {
            CloseQuitConfirmModal();
            OnQuitGameRequested?.Invoke();

            if (_quitHandlerOverride != null)
            {
                _quitHandlerOverride();
                return;
            }

#if UNITY_EDITOR
            if (Application.isPlaying)
                UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void HandleMenuOpenChanged(bool isOpen)
        {
            if (!isOpen)
                CloseQuitConfirmModal();
        }

        public void BindCharacterTargets(Animator animator, CharacterFaceExpressionController faceController = null)
        {
            targetAnimator = animator;
            if (faceController != null)
                targetFaceController = faceController;
            else if (animator != null && targetFaceController == null)
                targetFaceController = animator.GetComponentInParent<CharacterFaceExpressionController>()
                    ?? animator.GetComponentInChildren<CharacterFaceExpressionController>(true);

            if (characterAppearance == null)
                characterAppearance = GetComponent<CharacterAppearanceController>();
            if (characterAppearance != null && targetAnimator != null)
            {
                characterAppearance.BindCharacter(targetAnimator.gameObject);
                SyncSceneAppearanceRestrictions(GetActiveSceneEntry());
            }

            ApplyCurrentStateToTargets();
        }

        public void TryAutoBindCharacterTargets()
        {
            if (targetFaceController == null)
                targetFaceController = FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Exclude);

            if (targetAnimator == null && targetFaceController != null)
                targetAnimator = targetFaceController.GetComponent<Animator>();

            if (targetAnimator == null)
            {
                Animator[] animators = FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                for (int i = 0; i < animators.Length; i++)
                {
                    Animator anim = animators[i];
                    if (anim == null || anim.runtimeAnimatorController == null) continue;
                    if (HasParameter(anim, postureModeParam) && HasParameter(anim, motionSpeedParam))
                    {
                        targetAnimator = anim;
                        break;
                    }
                }
            }

            if (motionPoseBlender == null && targetAnimator != null)
                motionPoseBlender = targetAnimator.GetComponent<MotionTransitionPoseBlender>()
                    ?? FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Exclude);
            if (sceneFader == null)
                sceneFader = FindFirstObjectByType<SceneTransitionFader>(FindObjectsInactive.Exclude);
            if (eyeViewpoint == null)
                eyeViewpoint = FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Exclude);
            if (characterAppearance == null)
                characterAppearance = GetComponent<CharacterAppearanceController>();
            if (characterAppearance != null && targetAnimator != null)
            {
                characterAppearance.BindCharacter(targetAnimator.gameObject);
                SyncSceneAppearanceRestrictions(GetActiveSceneEntry());
            }
            if (advancedSettings == null)
                advancedSettings = GetComponent<AdvancedSettingsController>();
            if (advancedSettings != null && targetAnimator != null)
                advancedSettings.BindSceneCharacter(targetAnimator.gameObject);
        }

        public void InitializeState()
        {
            _isInitializing = true;
            try
            {
                CacheParameterHashes();
                BindListeners();
                CloseQuitConfirmModal();
                if (characterAppearance == null)
                    characterAppearance = GetComponent<CharacterAppearanceController>();
                if (characterAppearance != null)
                {
                    characterAppearance.InitializeState();
                    if (targetAnimator != null)
                        characterAppearance.BindCharacter(targetAnimator.gameObject);
                }

                if (autoTransition == null)
                    autoTransition = GetComponent<AutoTransitionController>();

                if (catalog != null && bpmGauge != null)
                {
                    bpmGauge.ConfigureRange(
                        catalog.minBpm,
                        catalog.maxBpm,
                        catalog.defaultBpm,
                        catalog.snapStepBpm,
                        catalog.scrollStepBpm);
                    bpmGauge.SetBpm(catalog.defaultBpm, notify: false);
                }

                RefreshSceneButtonLabels();
                ApplyDemoEditionTabVisibility();
                int startTab = DemoEditionPolicy.IsDemoEdition
                    ? Mathf.Clamp(DemoEditionPolicy.DemoAllowedTabIndex, 0, Mathf.Max(0, tabs.Length - 1))
                    : Mathf.Clamp(initialTabIndex, 0, Mathf.Max(0, tabs.Length - 1));
                SelectTab(startTab);

                int sceneCount = catalog != null && catalog.scenes != null ? catalog.scenes.Length : 0;
                if (sceneCount > 0)
                {
                    int clampedScene = Mathf.Clamp(initialSceneIndex, 0, sceneCount - 1);
                    ApplySceneSelectionImmediate(clampedScene, applyDefaultMotion: false);

                    var scene = catalog.scenes[clampedScene];
                    int motionCount = scene != null && scene.motions != null ? scene.motions.Length : 0;
                    int clampedSlot = motionCount > 0 ? Mathf.Clamp(initialMotionSlotIndex, 0, motionCount - 1) : 0;
                    ApplyMotionSelectionImmediate(clampedSlot, smoothBlend: false);
                }
                else
                {
                    ApplyCurrentSpeedToAnimator();
                }

                if (autoTransition != null)
                {
                    if (DemoEditionPolicy.IsDemoEdition)
                    {
                        autoTransition.SetAutoTransitionEnabled(false);
                        if (Application.isPlaying)
                            autoTransition.enabled = false;
                    }
                    else
                    {
                        autoTransition.InitializeState();
                    }
                }

                if (advancedSettings == null)
                    advancedSettings = GetComponent<AdvancedSettingsController>();
                if (advancedSettings != null)
                {
                    advancedSettings.InitializeState();
                    if (targetAnimator != null)
                        advancedSettings.BindSceneCharacter(targetAnimator.gameObject);
                }

                ApplyLocalizedLabels();
            }
            finally
            {
                _isInitializing = false;
            }
        }

        /// <summary>
        /// In Demo Edition (PzSimDemo), shows ONLY Tab 3 (詳細設定) and hides Tabs 0/1/2 cleanly.
        /// Full Edition restores all 4 tabs.
        /// </summary>
        public void ApplyDemoEditionTabVisibility()
        {
            if (tabs == null || tabs.Length == 0)
                return;

            bool isDemo = DemoEditionPolicy.IsDemoEdition;
            int allowedTab = Mathf.Clamp(DemoEditionPolicy.DemoAllowedTabIndex, 0, tabs.Length - 1);
            for (int i = 0; i < tabs.Length; i++)
            {
                bool showButton = !isDemo || i == allowedTab;
                if (tabs[i].button != null && tabs[i].button.gameObject.activeSelf != showButton)
                    tabs[i].button.gameObject.SetActive(showButton);
                if (isDemo && i != allowedTab && tabs[i].pageRoot != null && tabs[i].pageRoot.activeSelf)
                    tabs[i].pageRoot.SetActive(false);
            }
        }

        public void SelectTab(int tabIndex)
        {
            if (tabs == null || tabs.Length == 0) return;
            ApplyDemoEditionTabVisibility();
            if (DemoEditionPolicy.IsDemoEdition)
                tabIndex = DemoEditionPolicy.DemoAllowedTabIndex;
            ActiveTabIndex = Mathf.Clamp(tabIndex, 0, tabs.Length - 1);

            for (int i = 0; i < tabs.Length; i++)
            {
                bool active = i == ActiveTabIndex;
                TabSlotRefs t = tabs[i];
                if (t.background != null) t.background.color = active ? tabActiveBg : tabInactiveBg;
                if (t.border != null)
                {
                    t.border.enabled = active;
                    t.border.color = active ? tabActiveBorder : tabInactiveBorder;
                }
                if (t.label != null) t.label.color = active ? tabActiveText : tabInactiveText;
                if (t.pageRoot != null) t.pageRoot.SetActive(active);
            }

            OnTabChanged?.Invoke(ActiveTabIndex);
        }

        public void SetManualControlLocked(bool locked)
        {
            _autoTransitionControlLocked = locked;
            RefreshCombinedControlLockVisuals();
        }

        /// <summary>
        /// Locks ALL motion/scene transitions and speed changes (both manual input and Tab 1 AutoTransition)
        /// during an active Climax/Finish or Outburst voice sequence without clobbering AutoTransition's lock flag.
        /// </summary>
        public void SetSequenceControlLocked(bool locked)
        {
            _sequenceControlLocked = locked;
            RefreshCombinedControlLockVisuals();
        }

        private void RefreshCombinedControlLockVisuals()
        {
            bool locked = IsManualControlLocked;
            if (bpmGauge != null)
                bpmGauge.SetInputLocked(locked);

            RefreshSceneSelectionVisuals();
            int motionCount = 0;
            if (catalog != null && catalog.scenes != null &&
                ActiveSceneIndex >= 0 && ActiveSceneIndex < catalog.scenes.Length &&
                catalog.scenes[ActiveSceneIndex] != null && catalog.scenes[ActiveSceneIndex].motions != null)
            {
                motionCount = catalog.scenes[ActiveSceneIndex].motions.Length;
            }
            RefreshMotionSelectionVisuals(motionCount);
        }

        public void SelectScene(int sceneIndex, bool applyDefaultMotion = true)
        {
            if (DemoEditionPolicy.IsDemoEdition && !_isInitializing)
                return;
            if (IsManualControlLocked)
                return;
            if (catalog == null || catalog.scenes == null || catalog.scenes.Length == 0)
                return;

            int targetScene = Mathf.Clamp(sceneIndex, 0, catalog.scenes.Length - 1);
            if (_pendingBlackoutSceneIndex >= 0 && targetScene == _pendingBlackoutSceneIndex)
                return;

            bool isDifferentScene = targetScene != ActiveSceneIndex;

            if (Application.isPlaying && !_isInitializing && useBlackoutOnSceneSwitch && isDifferentScene && sceneFader != null)
            {
                // Capture outgoing single-cycle stroke phase BEFORE switching scene so the new scene's
                // motion and stroker continue smoothly from the matching position inside 1 round-trip!
                float outgoingCyclePhase = CaptureCurrentCyclePhase01();

                // Highlight the pending target scene right away for crisp click feedback,
                // while keeping ActiveSceneIndex bound to the live scene until mid-black switch.
                _pendingBlackoutMotionSlot = -1;
                _pendingBlackoutSceneIndex = targetScene;
                RefreshSceneSelectionVisuals();

                sceneFader.RunBlackoutTransition(
                    onMidBlackSwitch: () =>
                    {
                        if (motionPoseBlender != null) motionPoseBlender.CancelBlend();
                        ApplySceneSelectionImmediate(targetScene, applyDefaultMotion, preserveCyclePhase: true, inheritedCyclePhase01: outgoingCyclePhase);
                    },
                    settleFramesAtBlack: 3,
                    onPostSettleAtBlack: () =>
                    {
                        if (eyeViewpoint != null) eyeViewpoint.SnapImmediatelyNow();
                    });
                return;
            }

            ApplySceneSelectionImmediate(targetScene, applyDefaultMotion, preserveCyclePhase: false, inheritedCyclePhase01: 0f);
        }

        private void ApplySceneSelectionImmediate(
            int targetScene,
            bool applyDefaultMotion,
            bool preserveCyclePhase = false,
            float inheritedCyclePhase01 = 0f)
        {
            _pendingBlackoutSceneIndex = -1;
            _pendingBlackoutMotionSlot = -1;
            _isMotionTransitionHoldActive = false;
            _motionTransitionHoldRemainingSec = 0f;
            _motionTransitionPhaseSnapped = false;
            _hasResolvedTargetNormTime = false;
            ResolveKneel02Controller()?.CancelWithdrawTransition();

            ActiveSceneIndex = Mathf.Clamp(targetScene, 0, catalog.scenes.Length - 1);
            SettingsUiSceneCatalog.SceneEntry scene = catalog.scenes[ActiveSceneIndex];

            RefreshSceneSelectionVisuals();
            RebuildMotionButtonsForScene(scene);

            if (targetFaceController != null && scene != null)
                targetFaceController.SetSceneMode(scene.expressionSceneMode, resetExcitedFlag: true);

            SyncSceneAppearanceRestrictions(scene);

            if (applyDefaultMotion)
            {
                // CRITICAL: NEVER invoke MotionTransitionPoseBlender across scenes (would blend old scene legs
                // into AllFours and hold partner at old scene position during camera eye-snap!).
                // Instead, jump directly to the incoming scene's Motion 0 at the inherited within-1-cycle phase
                // with live BPM (zero freeze / zero initial-pose detour) and let MFP morph smoothly over 1.0s!
                ApplyMotionSelectionImmediate(0, smoothBlend: false);
                if (preserveCyclePhase && Application.isPlaying && !_isInitializing)
                {
                    float phase = Mathf.Repeat(inheritedCyclePhase01, 1f);
                    _pendingTargetCyclePhase01 = phase;
                    _isMotionTransitionHoldActive = true;
                    _motionTransitionHoldRemainingSec = sameSceneMotionBlendSec;
                    JumpAnimatorToDestinationAtCyclePhase(ActiveSceneIndex, 0, phase);
                    OnMotionTransitionStarted?.Invoke(sameSceneMotionBlendSec, phase);
                }
                else if (!_isInitializing)
                {
                    // Even on non-phase-preserving scene entries, snap Animator to the destination pose before
                    // resetting hair SpringBone world-space tails so hair initializes at the NEW Head position!
                    JumpAnimatorToDestinationAtCyclePhase(ActiveSceneIndex, 0, 0f);
                }
            }
            else
            {
                ApplyCurrentStateToTargets();
            }

            // Reset hair VRMSpringBone world-space Verlet tails AFTER Animator has jumped to the new scene pose
            // (e.g. Lap Y=0.70m -> Supine Y=0.03m) so hair initializes cleanly at the destination Head position!
            if (targetAnimator != null)
            {
                var springDriver = targetAnimator.GetComponent<VrmSpringBoneLateDriver>();
                if (springDriver != null && springDriver.enabled)
                    springDriver.ResetHairSpringSnapshots();
            }

            OnSceneChanged?.Invoke(ActiveSceneIndex, scene);
        }

        private SettingsUiSceneCatalog.SceneEntry GetActiveSceneEntry()
        {
            if (catalog == null || catalog.scenes == null || catalog.scenes.Length == 0)
                return null;
            int idx = Mathf.Clamp(ActiveSceneIndex, 0, catalog.scenes.Length - 1);
            return catalog.scenes[idx];
        }

        private static bool IsKneelBScene(SettingsUiSceneCatalog.SceneEntry scene)
        {
            return scene != null &&
                string.Equals(scene.sceneId, "Scene_Kneel_NSeries", StringComparison.Ordinal);
        }

        private void SyncSceneAppearanceRestrictions(SettingsUiSceneCatalog.SceneEntry scene)
        {
            if (characterAppearance == null) return;
            characterAppearance.SetSceneTopsForcedOff(IsKneelBScene(scene));
        }

        public void SelectMotionSlot(int motionSlotIndex)
        {
            if (DemoEditionPolicy.IsDemoEdition && !_isInitializing)
                return;
            if (IsManualControlLocked)
                return;
            SelectMotionSlotInternal(motionSlotIndex, isAutoTransition: false);
        }

        /// <summary>
        /// Steps the active scene's motion slot by delta (+1 for next / Y button, -1 for previous / X button)
        /// with circular wrap-around (first -> last on -1, last -> first on +1).
        /// Strictly disabled while AutoTransition is active or a climax voice sequence lock is held.
        /// </summary>
        public bool StepActiveMotionSlotWrapped(int delta)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (delta == 0)
                return false;
            if (IsManualControlLocked)
                return false;
            if (autoTransition != null && autoTransition.IsAutoTransitionEnabled)
                return false;
            if (_pendingBlackoutSceneIndex >= 0 || _pendingBlackoutMotionSlot >= 0 || (sceneFader != null && sceneFader.IsFading))
                return false;
            if (catalog == null || catalog.scenes == null || ActiveSceneIndex < 0 || ActiveSceneIndex >= catalog.scenes.Length)
                return false;

            SettingsUiSceneCatalog.SceneEntry scene = catalog.scenes[ActiveSceneIndex];
            if (scene == null || scene.motions == null || scene.motions.Length <= 1)
                return false;

            int count = scene.motions.Length;
            int targetSlot = ((ActiveMotionSlotIndex + delta) % count + count) % count;
            SelectMotionSlotInternal(targetSlot, isAutoTransition: false);
            return true;
        }

        /// <summary>
        /// Steps the active scene by delta (+1 for next / A button, -1 for previous / B button)
        /// with circular wrap-around (first -> last on -1, last -> first on +1).
        /// Strictly disabled while AutoTransition is active, a climax voice sequence lock is held,
        /// or a blackout scene transition is currently fading.
        /// </summary>
        public bool StepActiveSceneWrapped(int delta)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (delta == 0)
                return false;
            if (IsManualControlLocked)
                return false;
            if (autoTransition != null && autoTransition.IsAutoTransitionEnabled)
                return false;
            if (_pendingBlackoutSceneIndex >= 0 || _pendingBlackoutMotionSlot >= 0 || (sceneFader != null && sceneFader.IsFading))
                return false;
            if (catalog == null || catalog.scenes == null || catalog.scenes.Length <= 1)
                return false;

            int count = catalog.scenes.Length;
            int targetScene = ((ActiveSceneIndex + delta) % count + count) % count;
            SelectScene(targetScene, applyDefaultMotion: true);
            return true;
        }

        /// <summary>
        /// Drives a same-scene motion switch from AutoTransitionController while manual Tab 0 input is locked,
        /// updating Tab 0's active motion button highlight and Animator smoothly in real time.
        /// Blocked while an active Climax/Finish or Outburst sequence lock is held.
        /// </summary>
        public void SelectMotionSlotFromAutoTransition(int motionSlotIndex)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            if (_sequenceControlLocked)
                return;
            SelectMotionSlotInternal(motionSlotIndex, isAutoTransition: true);
        }

        private void SelectMotionSlotInternal(int motionSlotIndex, bool isAutoTransition)
        {
            if (_pendingBlackoutSceneIndex >= 0)
                return;
            if (catalog == null || catalog.scenes == null || ActiveSceneIndex < 0 || ActiveSceneIndex >= catalog.scenes.Length)
                return;

            SettingsUiSceneCatalog.SceneEntry scene = catalog.scenes[ActiveSceneIndex];
            if (scene == null || scene.motions == null || scene.motions.Length == 0)
                return;

            int targetSlot = Mathf.Clamp(motionSlotIndex, 0, scene.motions.Length - 1);
            bool runtimeTransitionActive = Application.isPlaying
#if UNITY_EDITOR
                || EditorForceBlackoutTransitionsForTesting
#endif
                ;
            bool canPlayTransition = runtimeTransitionActive && !_isInitializing;

            // In 膝立ち B (Scene_Kneel_NSeries), hide the motion switch completely behind a full blackout fade
            // (Desktop PC & OpenXR VR) so zero pose/root/plug transition movement is ever visible.
            if (IsKneelBScene(scene))
            {
                if (sceneFader != null && sceneFader.IsFading && _pendingBlackoutMotionSlot < 0)
                    return;
                if (_pendingBlackoutMotionSlot >= 0 && targetSlot == _pendingBlackoutMotionSlot)
                    return;

                bool isDifferentMotion = targetSlot != ActiveMotionSlotIndex || _pendingBlackoutMotionSlot >= 0;

                if (canPlayTransition && useBlackoutOnKneelBMotionSwitch && isDifferentMotion && sceneFader != null)
                {
                    float outgoingCyclePhase = CaptureCurrentCyclePhase01();
                    int capturedScene = ActiveSceneIndex;

                    // Highlight the target motion button immediately while fading to black,
                    // keeping ActiveMotionSlotIndex on the outgoing live motion until pure black.
                    _pendingBlackoutMotionSlot = targetSlot;
                    RefreshMotionSelectionVisuals(scene.motions.Length);

                    sceneFader.RunBlackoutTransition(
                        onMidBlackSwitch: () =>
                        {
                            if (ActiveSceneIndex != capturedScene)
                            {
                                _pendingBlackoutMotionSlot = -1;
                                return;
                            }
                            ApplyKneelBMotionSwitchBehindBlack(
                                capturedScene,
                                targetSlot,
                                outgoingCyclePhase,
                                isAutoTransition,
                                preserveCyclePhase: true);
                        },
                        settleFramesAtBlack: 4,
                        onPostSettleAtBlack: null);
                    return;
                }

                // EditMode verification, same-slot click, or missing fader fallback:
                // switch instantaneously without visible pose blend or plug withdrawal.
                if (isDifferentMotion)
                {
                    float outgoingCyclePhase = canPlayTransition ? CaptureCurrentCyclePhase01() : 0f;
                    ApplyKneelBMotionSwitchBehindBlack(
                        ActiveSceneIndex,
                        targetSlot,
                        outgoingCyclePhase,
                        isAutoTransition,
                        preserveCyclePhase: canPlayTransition);
                }
                else
                {
                    ApplyMotionSelectionImmediate(targetSlot, smoothBlend: false);
                    if (!_isInitializing)
                        OnMotionSelectionTriggered?.Invoke(targetSlot, scene.motions[targetSlot], isAutoTransition);
                }
                return;
            }

            ApplyMotionSelectionImmediate(targetSlot, smoothBlend: canPlayTransition);
            if (!_isInitializing)
                OnMotionSelectionTriggered?.Invoke(targetSlot, scene.motions[targetSlot], isAutoTransition);
        }

        private void ApplyKneelBMotionSwitchBehindBlack(
            int sceneIndex,
            int targetSlot,
            float outgoingCyclePhase,
            bool isAutoTransition,
            bool preserveCyclePhase)
        {
            _pendingBlackoutMotionSlot = -1;
            if (catalog == null || catalog.scenes == null || sceneIndex < 0 || sceneIndex >= catalog.scenes.Length)
                return;

            SettingsUiSceneCatalog.SceneEntry scene = catalog.scenes[sceneIndex];
            if (scene == null || scene.motions == null || scene.motions.Length == 0)
                return;

            targetSlot = Mathf.Clamp(targetSlot, 0, scene.motions.Length - 1);

            if (motionPoseBlender != null)
                motionPoseBlender.CancelBlend();
            Kneel02PartnerController kneel02 = ResolveKneel02Controller();
            if (kneel02 != null)
                kneel02.CancelWithdrawTransition();

            // Instant switch with smoothBlend=false so MotionTransitionPoseBlender never plays visible motion.
            ApplyMotionSelectionImmediate(targetSlot, smoothBlend: false);

            bool runtimeTransitionActive = Application.isPlaying
#if UNITY_EDITOR
                || EditorForceBlackoutTransitionsForTesting
#endif
                ;
            float phase = preserveCyclePhase ? Mathf.Repeat(outgoingCyclePhase, 1f) : 0f;
            if (preserveCyclePhase && runtimeTransitionActive && !_isInitializing)
            {
                _pendingTargetCyclePhase01 = phase;
                _isMotionTransitionHoldActive = true;
                _motionTransitionHoldRemainingSec = sameSceneMotionBlendSec;
            }

            // Jump Animator directly into the destination Kneel B state (bypassing 0.25s AnyState crossfade)
            // and snap Milltina root / partner rig / SoftBody / Hair snapshots behind pure black.
            JumpAnimatorToDestinationAtCyclePhase(sceneIndex, targetSlot, phase);

            if (targetAnimator != null)
            {
                var softBody = targetAnimator.GetComponent<SoftBodyBreastController>()
                            ?? targetAnimator.GetComponentInChildren<SoftBodyBreastController>(true);
                if (softBody != null)
                    softBody.ResetSimulationState();

                var springDriver = targetAnimator.GetComponent<VrmSpringBoneLateDriver>();
                if (springDriver != null && springDriver.enabled)
                    springDriver.ResetHairSpringSnapshots();
            }

            if (preserveCyclePhase && runtimeTransitionActive && !_isInitializing)
                OnMotionTransitionStarted?.Invoke(sameSceneMotionBlendSec, phase);

            if (!_isInitializing)
                OnMotionSelectionTriggered?.Invoke(targetSlot, scene.motions[targetSlot], isAutoTransition);
        }

        private Kneel02PartnerController ResolveKneel02Controller()
        {
            if (_cachedKneel02Ctrl != null) return _cachedKneel02Ctrl;
            if (targetAnimator != null)
            {
                _cachedKneel02Ctrl = targetAnimator.GetComponent<Kneel02PartnerController>()
                                  ?? targetAnimator.GetComponentInChildren<Kneel02PartnerController>(true);
            }
            return _cachedKneel02Ctrl;
        }

        private void ApplyMotionSelectionImmediate(
            int motionSlotIndex,
            bool smoothBlend,
            float customBlendSec = -1f,
            bool forceBlend = false)
        {
            if (catalog == null || catalog.scenes == null || ActiveSceneIndex < 0 || ActiveSceneIndex >= catalog.scenes.Length)
                return;

            SettingsUiSceneCatalog.SceneEntry scene = catalog.scenes[ActiveSceneIndex];
            if (scene == null || scene.motions == null || scene.motions.Length == 0)
                return;

            int targetSlot = Mathf.Clamp(motionSlotIndex, 0, scene.motions.Length - 1);
            bool isDifferentMotion = forceBlend || targetSlot != ActiveMotionSlotIndex;

            // Smooth S-curve post-IK blend across same-scene motion switches (1.0s default):
            // 1) Snapshot outgoing live pose BEFORE changing Animator.
            // 2) Immediately jump Animator into destination state at the exact matching cycle phase
            //    with LIVE BPM (zero MotionSpeed=0 freeze, zero 0.25s detour through initial pose t=0!).
            // 3) MotionTransitionPoseBlender smoothly blends into the live playing destination over 1.0s,
            //    and MfpAnimationBridge morphs the stroker in-place over 1.0s without backward seek!
            if (smoothBlend && isDifferentMotion && motionPoseBlender != null)
            {
                float outgoingCyclePhase = CaptureCurrentCyclePhase01();
                float blendSec = customBlendSec > 0.02f ? customBlendSec : sameSceneMotionBlendSec;
                motionPoseBlender.BeginSmoothBlend(blendSec);

                ActiveMotionSlotIndex = targetSlot;
                RefreshMotionSelectionVisuals(scene.motions.Length);

                _pendingTargetCyclePhase01 = outgoingCyclePhase;
                _isMotionTransitionHoldActive = true;
                _motionTransitionHoldRemainingSec = blendSec;

                ApplyCurrentStateToTargets();
                JumpAnimatorToDestinationAtCyclePhase(ActiveSceneIndex, ActiveMotionSlotIndex, outgoingCyclePhase);
                // Immediately apply smooth=0 snapshot restoration so even LateUpdate() callers
                // (PC E/Q keyboard shortcuts or VR controller shortcuts after [12550]) NEVER render 1 unblended frame!
                motionPoseBlender.StepBlend(0f);

                OnMotionTransitionStarted?.Invoke(blendSec, outgoingCyclePhase);
                OnMotionChanged?.Invoke(ActiveMotionSlotIndex, scene.motions[ActiveMotionSlotIndex]);
                return;
            }
            else if (!smoothBlend)
            {
                _isMotionTransitionHoldActive = false;
                _motionTransitionHoldRemainingSec = 0f;
                _motionTransitionPhaseSnapped = false;
                _hasResolvedTargetNormTime = false;
            }

            ActiveMotionSlotIndex = targetSlot;
            RefreshMotionSelectionVisuals(scene.motions.Length);
            ApplyCurrentStateToTargets();

            OnMotionChanged?.Invoke(ActiveMotionSlotIndex, scene.motions[ActiveMotionSlotIndex]);
        }

        public void SetBpm(float bpm)
        {
            if (DemoEditionPolicy.IsDemoEdition && !_isInitializing)
                return;
            if (IsManualControlLocked)
                return;

            if (bpmGauge != null)
            {
                bpmGauge.SetBpm(bpm, notify: true, snap: true);
            }
            else
            {
                HandleBpmChanged(bpm);
            }
        }

        /// <summary>
        /// Updates BPM and Animator MotionSpeed with continuous floating-point precision
        /// (used by AutoTransitionController so smooth curve acceleration has zero 1-BPM stair-stepping
        /// and updates Tab 0's BPM gauge needle and digital readout in real time even while manual input is locked).
        /// </summary>
        public void SetBpmContinuous(float bpm, bool fromAutoTransition = false)
        {
            if (DemoEditionPolicy.IsDemoEdition && !_isInitializing)
                return;
            if (_sequenceControlLocked)
                return;
            if (IsManualControlLocked && !fromAutoTransition)
                return;

            if (bpmGauge != null)
            {
                bpmGauge.SetBpm(bpm, notify: true, snap: false);
            }
            else
            {
                HandleBpmChanged(bpm);
            }
        }

        /// <summary>
        /// Authorized BPM override used by PlayableVoiceAndCountdownController (e.g., 8-second post-Cum 30 BPM
        /// slowdown and restore) while manual/auto-transition controls remain locked.
        /// </summary>
        public void SetBpmFromSequence(float bpm)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            _isApplyingSequenceBpm = true;
            try
            {
                if (bpmGauge != null)
                    bpmGauge.SetBpm(bpm, notify: true, snap: false);
                else
                    HandleBpmChanged(bpm);
            }
            finally
            {
                _isApplyingSequenceBpm = false;
            }
        }

        private void HandleBpmChanged(float newBpm)
        {
            ApplyCurrentSpeedToAnimator();
            OnBpmAndSpeedChanged?.Invoke(newBpm, CurrentMotionSpeed);
        }

        private void ApplyCurrentStateToTargets()
        {
            if (catalog != null && catalog.scenes != null &&
                ActiveSceneIndex >= 0 && ActiveSceneIndex < catalog.scenes.Length)
            {
                SettingsUiSceneCatalog.SceneEntry scene = catalog.scenes[ActiveSceneIndex];
                if (scene != null && targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
                {
                    targetAnimator.SetInteger(_postureModeHash, scene.postureMode);
                    if (scene.motions != null && ActiveMotionSlotIndex >= 0 && ActiveMotionSlotIndex < scene.motions.Length)
                        targetAnimator.SetInteger(_motionIndexHash, scene.motions[ActiveMotionSlotIndex].motionIndex);
                }
            }

            ApplyCurrentSpeedToAnimator();
        }

        private void ApplyCurrentSpeedToAnimator()
        {
            float bpm = CurrentBpm;
            CurrentMotionSpeed = catalog != null
                ? catalog.ComputeMotionSpeed(bpm, ActiveSceneIndex, ActiveMotionSlotIndex)
                : Mathf.Max(0f, bpm / 70f);

            if (targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
            {
                targetAnimator.SetFloat(_motionSpeedHash, CurrentMotionSpeed);
            }
        }

        /// <summary>
        /// Re-applies the active scene/motion/speed state cleanly onto a freshly Rebound Animator
        /// (used after a blackout T-pose body-variant switch so zero residue remains from the old variant).
        /// </summary>
        public void ReapplyCurrentStateAfterRebind()
        {
            _pendingBlackoutMotionSlot = -1;
            _isMotionTransitionHoldActive = false;
            _motionTransitionHoldRemainingSec = 0f;
            _motionTransitionPhaseSnapped = false;
            _hasResolvedTargetNormTime = false;
            if (motionPoseBlender != null)
                motionPoseBlender.CancelBlend();
            ResolveKneel02Controller()?.CancelWithdrawTransition();

            ApplyCurrentStateToTargets();
            SettingsUiSceneCatalog.SceneEntry activeScene = GetActiveSceneEntry();
            if (activeScene != null && activeScene.motions != null)
                RefreshMotionSelectionVisuals(activeScene.motions.Length);

            if (targetAnimator != null && targetAnimator.isActiveAndEnabled && targetAnimator.runtimeAnimatorController != null)
            {
                // Jump straight into the active scene/motion destination state (bypassing the 0.25s AnyState
                // crossfade from upright T-pose/entry state) so partner poses & Supine camera snap immediately
                // on the exact destination posture across all 3 body variants!
                if (!JumpAnimatorToDestinationAtCyclePhase(ActiveSceneIndex, ActiveMotionSlotIndex, 0f))
                    targetAnimator.Update(0f);
                var handRig = targetAnimator.GetComponent<SelfHandBreastRigController>();
                if (handRig != null)
                    handRig.SnapAllWeightsAndTargetsNow();
            }
        }

        private void RefreshSceneButtonLabels()
        {
            if (sceneButtons == null) return;
            int sceneCount = catalog != null && catalog.scenes != null ? catalog.scenes.Length : 0;
            for (int i = 0; i < sceneButtons.Length; i++)
            {
                bool visible = i < sceneCount;
                if (sceneButtons[i].root != null)
                    sceneButtons[i].root.SetActive(visible);
                if (visible && sceneButtons[i].label != null && catalog.scenes[i] != null)
                    UiLocalizationManager.ApplyText(sceneButtons[i].label, GetLocalizedSceneDisplayName(i));
            }
        }

        private void RefreshSceneSelectionVisuals()
        {
            if (sceneButtons == null) return;
            int highlightedScene = _pendingBlackoutSceneIndex >= 0 ? _pendingBlackoutSceneIndex : ActiveSceneIndex;
            bool locked = IsManualControlLocked;
            for (int i = 0; i < sceneButtons.Length; i++)
            {
                bool active = i == highlightedScene;
                SceneButtonRefs s = sceneButtons[i];
                if (s.button != null)
                {
                    ColorBlock cb = s.button.colors;
                    cb.disabledColor = Color.white;
                    s.button.colors = cb;
                    s.button.interactable = !locked;
                }
                float dim = locked && !active ? 0.58f : 1f;
                if (s.background != null) s.background.color = ScaleRgbKeepAlpha(active ? buttonActiveBg : buttonInactiveBg, locked && !active ? 0.78f : 1f);
                if (s.border != null) s.border.color = ScaleRgbKeepAlpha(active ? buttonActiveBorder : buttonInactiveBorder, dim);
                if (s.label != null) s.label.color = ScaleRgbKeepAlpha(active ? buttonActiveText : buttonInactiveText, dim, forceOpaqueAlpha: true);
            }
        }

        private void RebuildMotionButtonsForScene(SettingsUiSceneCatalog.SceneEntry scene)
        {
            if (motionButtons == null) return;
            int count = scene != null && scene.motions != null ? scene.motions.Length : 0;
            int sceneIdx = ActiveSceneIndex;
            if (catalog != null && catalog.scenes != null && scene != null)
            {
                for (int s = 0; s < catalog.scenes.Length; s++)
                {
                    if (ReferenceEquals(catalog.scenes[s], scene))
                    {
                        sceneIdx = s;
                        break;
                    }
                }
            }

            for (int i = 0; i < motionButtons.Length; i++)
            {
                bool visible = i < count;
                if (motionButtons[i].root != null)
                    motionButtons[i].root.SetActive(visible);

                if (visible && motionButtons[i].label != null)
                    UiLocalizationManager.ApplyText(motionButtons[i].label, GetLocalizedMotionDisplayName(sceneIdx, i));
            }
        }

        private void RefreshMotionSelectionVisuals(int visibleCount)
        {
            if (motionButtons == null) return;
            int highlightedSlot = _pendingBlackoutMotionSlot >= 0 ? _pendingBlackoutMotionSlot : ActiveMotionSlotIndex;
            bool locked = IsManualControlLocked;
            for (int i = 0; i < motionButtons.Length; i++)
            {
                if (i >= visibleCount) continue;
                bool active = i == highlightedSlot;
                MotionButtonRefs m = motionButtons[i];
                if (m.button != null)
                {
                    ColorBlock cb = m.button.colors;
                    cb.disabledColor = Color.white;
                    m.button.colors = cb;
                    m.button.interactable = !locked;
                }
                float dim = locked && !active ? 0.58f : 1f;
                if (m.background != null) m.background.color = ScaleRgbKeepAlpha(active ? buttonActiveBg : buttonInactiveBg, locked && !active ? 0.78f : 1f);
                if (m.border != null) m.border.color = ScaleRgbKeepAlpha(active ? buttonActiveBorder : buttonInactiveBorder, dim);
                if (m.label != null) m.label.color = ScaleRgbKeepAlpha(active ? buttonActiveText : buttonInactiveText, dim, forceOpaqueAlpha: true);
                if (m.playIcon != null) m.playIcon.SetActive(active);
            }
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

            if (tabs != null)
            {
                for (int i = 0; i < tabs.Length; i++)
                {
                    int idx = i;
                    if (tabs[i].button != null)
                        tabs[i].button.onClick.AddListener(() => SelectTab(idx));
                }
            }

            if (sceneButtons != null)
            {
                for (int i = 0; i < sceneButtons.Length; i++)
                {
                    int idx = i;
                    if (sceneButtons[i].button != null)
                        sceneButtons[i].button.onClick.AddListener(() => SelectScene(idx, applyDefaultMotion: true));
                }
            }

            if (motionButtons != null)
            {
                for (int i = 0; i < motionButtons.Length; i++)
                {
                    int idx = i;
                    if (motionButtons[i].button != null)
                        motionButtons[i].button.onClick.AddListener(() => SelectMotionSlot(idx));
                }
            }

            if (bpmGauge != null)
                bpmGauge.OnBpmChanged += HandleBpmChanged;

            if (quitGameButton != null)
                quitGameButton.onClick.AddListener(RequestQuitGame);
            if (quitBackdropButton != null)
                quitBackdropButton.onClick.AddListener(CancelQuitGame);
            if (quitCancelButton != null)
                quitCancelButton.onClick.AddListener(CancelQuitGame);
            if (quitConfirmButton != null)
                quitConfirmButton.onClick.AddListener(ConfirmQuitGame);

            if (_inputPlacement == null)
                _inputPlacement = GetComponent<SettingsMenuInputAndPlacement>();
            if (_inputPlacement != null)
            {
                _inputPlacement.OnMenuOpenChanged -= HandleMenuOpenChanged;
                _inputPlacement.OnMenuOpenChanged += HandleMenuOpenChanged;
            }
        }

        private void CacheParameterHashes()
        {
            _postureModeHash = Animator.StringToHash(postureModeParam);
            _motionIndexHash = Animator.StringToHash(motionIndexParam);
            _motionSpeedHash = Animator.StringToHash(motionSpeedParam);
        }

        private static bool HasParameter(Animator anim, string paramName)
        {
            if (anim == null || string.IsNullOrEmpty(paramName)) return false;
            AnimatorControllerParameter[] ps = anim.parameters;
            for (int i = 0; i < ps.Length; i++)
            {
                if (ps[i].name == paramName) return true;
            }
            return false;
        }

        /// <summary>
        /// Deterministically restores Tab 0 scene, motion slot, and BPM when loading a saved slot from Tab 3,
        /// bypassing manual-lock guards and async blackout coroutines while snapping camera viewpoint immediately.
        /// </summary>
        public void ApplySavedTab0StateImmediate(int sceneIndex, int motionSlotIndex, float bpm)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            bool prevAutoLocked = _autoTransitionControlLocked;
            bool prevSeqLocked = _sequenceControlLocked;
            _isApplyingSavedState = true;
            _autoTransitionControlLocked = false;
            _sequenceControlLocked = false;
            try
            {
                if (motionPoseBlender != null)
                    motionPoseBlender.CancelBlend();

                if (catalog != null && catalog.scenes != null && catalog.scenes.Length > 0)
                {
                    int clampedScene = Mathf.Clamp(sceneIndex, 0, catalog.scenes.Length - 1);
                    bool sceneChanged = clampedScene != ActiveSceneIndex;
                    ApplySceneSelectionImmediate(clampedScene, applyDefaultMotion: false);

                    var scene = catalog.scenes[clampedScene];
                    int motionCount = scene != null && scene.motions != null ? scene.motions.Length : 0;
                    int clampedSlot = motionCount > 0 ? Mathf.Clamp(motionSlotIndex, 0, motionCount - 1) : 0;
                    ApplyMotionSelectionImmediate(clampedSlot, smoothBlend: false);

                    if (sceneChanged && eyeViewpoint != null && Application.isPlaying)
                        eyeViewpoint.SnapImmediatelyNow();
                }

                if (bpmGauge != null)
                    bpmGauge.SetBpm(bpm, notify: true, snap: false);
                else
                    HandleBpmChanged(bpm);
            }
            finally
            {
                _isApplyingSavedState = false;
                _autoTransitionControlLocked = prevAutoLocked;
                _sequenceControlLocked = prevSeqLocked;
                if (prevAutoLocked || prevSeqLocked)
                    RefreshCombinedControlLockVisuals();
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            SettingsUiSceneCatalog sceneCatalog,
            TabSlotRefs[] tabRefs,
            SceneButtonRefs[] sceneBtnRefs,
            MotionButtonRefs[] motionBtnRefs,
            BpmGaugeControl gauge,
            CharacterAppearanceController appearance = null,
            AutoTransitionController autoTrans = null,
            AdvancedSettingsController advSettings = null,
            RectTransform quitCard = null,
            Button quitBtn = null,
            GameObject quitModalRoot = null,
            Button quitBackdropBtn = null,
            Button quitCancelBtn = null,
            Button quitConfirmBtn = null)
        {
            catalog = sceneCatalog;
            tabs = tabRefs;
            sceneButtons = sceneBtnRefs;
            motionButtons = motionBtnRefs;
            bpmGauge = gauge;
            characterAppearance = appearance;
            autoTransition = autoTrans;
            advancedSettings = advSettings;
            quitCardRect = quitCard;
            quitGameButton = quitBtn;
            quitConfirmModalRoot = quitModalRoot;
            quitBackdropButton = quitBackdropBtn;
            quitCancelButton = quitCancelBtn;
            quitConfirmButton = quitConfirmBtn;
        }
        public void EditorSetInitialSceneAndMotion(int sceneIndex, int motionSlotIndex)
        {
            initialSceneIndex = sceneIndex;
            initialMotionSlotIndex = motionSlotIndex;
        }
#endif
    }
}
