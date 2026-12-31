using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// OpenXR-native GPZ_Cum ejaculation jet + breast/cleavage pool & drip runtime controller.
    ///
    /// Execution Order 12680: runs after GPZOpenXRContactBridge (12600) and PlayableVoiceAndCountdownController (12650)
    /// so live plug tip/axis and active body variant bones are always up to date.
    ///
    /// State Machine:
    ///   - None: hidden.
    ///   - Exec (2.42s): triggered on Single-Press countdown 0.0s OR Double-Press immediate;
    ///       plays 3-pulse pulsating GPZ_Jet from the live plug tip + GPZ_Pool_A/B spreading on Milltina's breasts.
    ///   - Stay (20.0s -> held indefinitely): GPZ_Jet hides; GPZ_Pool_A/B remain attached to Chest/Breast_L/Breast_R
    ///       while dripping over 20s and stay visible indefinitely until cleared by Right Stick Click.
    ///   - Clear (0.8s -> None): triggered by VR Controller Right Stick Click (or PC Backspace);
    ///       smoothly fades out GPZ_Pool_A/B alpha while preserving their current drip pose, then hides.
    /// </summary>
    [DefaultExecutionOrder(12680)]
    public class PlayableCumEffectController : MonoBehaviour
    {
        public enum CumPhase
        {
            None = 0,
            Exec = 1,
            Stay = 2,
            Clear = 3
        }

        public const int SceneIndexKneel = 0;
        public const int SceneIndexNipple = 1;
        public const int SceneIndexLap = 2;
        public const int SceneIndexAllFours = 3;
        public const int SceneIndexSupine = 4;

        private static readonly int PropColorId = Shader.PropertyToID("_Color");

        [Header("Profile & Scene References")]
        [SerializeField] private GPZCumAnimationProfile profile;
        [SerializeField] private PlayableVoiceAndCountdownController voiceController;
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private CharacterAppearanceController appearanceController;

        [Header("Tuning")]
        [Range(0.25f, 3.0f)] [SerializeField] private float jetScaleMultiplier = 1.6f;
        [Tooltip("Optional forward offset (meters) along plug axis from plug tip for GPZ_Jet emission origin.")]
        [SerializeField] private float jetTipForwardOffsetMeters = 0.006f;

        private InputAction _clearAction;
        private bool _eventsBound;

        // Runtime state
        private CumPhase _phase = CumPhase.None;
        private float _phaseTimeSec;

        // Snapshot of last pool BlendShapes & alpha when Clear starts (prevents drip pop on fade-out)
        private readonly float[] _clearStartPoolAShapes = new float[3];
        private readonly float[] _clearStartPoolBShapes = new float[3];
        private Color _clearStartPoolAColor = Color.white;
        private Color _clearStartPoolBColor = Color.white;

        // Dynamically managed renderers (never mutates Milltina_Base.prefab)
        private GameObject _runtimeRoot;
        private Transform _jetPivotTransform;
        private SkinnedMeshRenderer _jetSkinnedRenderer;
        private SkinnedMeshRenderer _poolARenderer;
        private SkinnedMeshRenderer _poolBRenderer;
        private Transform _boundCharacterRoot;
        private Transform _boundPoolTargetRoot;
        private MilltinaNoBraBodyShape _boundBodyShape = (MilltinaNoBraBodyShape)(-1);
        private bool _boundToPartner;
        private int _lastObservedSceneIndex = -1;
        private GPZOpenXRContactBridge _cachedGpzBridge;
        private SoftBodyBreastController _cachedSoftBody;

        private MaterialPropertyBlock _jetMpb;
        private MaterialPropertyBlock _poolAMpb;
        private MaterialPropertyBlock _poolBMpb;

        private int _jetIdxRetract = -1;
        private int _jetIdxDroop = -1;
        private int _jetIdxTipCut = -1;
        private int _poolAIdxSeed = -1;
        private int _poolAIdxLess = -1;
        private int _poolAIdxDrip = -1;
        private int _poolBIdxSeed = -1;
        private int _poolBIdxLess = -1;
        private int _poolBIdxDrip = -1;

        // Cached current pose values
        private readonly float[] _curPoolAShapes = new float[3];
        private readonly float[] _curPoolBShapes = new float[3];
        private Color _curPoolAColor = new Color(0.962f, 0.942f, 0.935f, 0f);
        private Color _curPoolBColor = new Color(0.962f, 0.942f, 0.935f, 0f);

        // Public diagnostics / read-only telemetry
        public GPZCumAnimationProfile Profile => profile;
        public CumPhase Phase => _phase;
        public float PhaseTimeSec => _phaseTimeSec;
        public float ExecDurationSec => profile != null && profile.execPhase != null ? profile.execPhase.durationSec : 2.42f;
        public float StayDurationSec => profile != null && profile.stayPhase != null ? profile.stayPhase.durationSec : 20.0f;
        public float ClearDurationSec => profile != null && profile.clearPhase != null ? profile.clearPhase.durationSec : 0.8f;
        public bool IsVisible => _phase != CumPhase.None;
        public bool JetVisible => _jetSkinnedRenderer != null && _jetSkinnedRenderer.enabled;
        public bool PoolVisible => (_poolARenderer != null && _poolARenderer.enabled) || (_poolBRenderer != null && _poolBRenderer.enabled);
        public int TriggerCount { get; private set; }
        public int ClearCount { get; private set; }
        public MilltinaNoBraBodyShape ActiveVariantShape => _boundBodyShape;
        public bool IsBoundToPartner => _boundToPartner;
        public int ActiveSceneIndex => ResolveCurrentSceneIndex();
        public Vector3 LastJetWorldPos { get; private set; }
        public Vector3 LastJetWorldForward { get; private set; } = Vector3.forward;
        public float LastJetAlpha { get; private set; }
        public float LastPoolAlpha { get; private set; }
        public float LastPoolADrip => _curPoolAShapes[2];
        public SkinnedMeshRenderer JetRenderer => _jetSkinnedRenderer;
        public SkinnedMeshRenderer PoolARenderer => _poolARenderer;
        public SkinnedMeshRenderer PoolBRenderer => _poolBRenderer;
        public bool HasCompleteAssets => profile != null && profile.IsComplete;

        public void EditorBindReferences(
            GPZCumAnimationProfile animProfile,
            PlayableVoiceAndCountdownController voice,
            SettingsMenuController menu,
            CharacterAppearanceController appearance)
        {
            profile = animProfile;
            voiceController = voice;
            menuController = menu;
            appearanceController = appearance;
        }

        private void Awake()
        {
            ResolveReferencesIfNeeded();
            SetupInputActions();
            BindEvents();
        }

        private void OnEnable()
        {
            ResolveReferencesIfNeeded();
            SetupInputActions();
            BindEvents();
            _clearAction?.Enable();
        }

        private void OnDisable()
        {
            _clearAction?.Disable();
            UnbindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            if (_clearAction != null)
            {
                _clearAction.performed -= OnClearInputPerformed;
                _clearAction.Dispose();
                _clearAction = null;
            }
            DestroyRuntimeObjects();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;

            StepSimulation(Time.deltaTime);
        }

        private void SetupInputActions()
        {
            if (_clearAction != null)
                return;

            _clearAction = new InputAction("ClearCumEffect", InputActionType.Button);
            // OpenXR-agnostic Right Stick Click (matches SettingsMenuInputAndPlacement LeftHand binding pattern)
            _clearAction.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
            _clearAction.AddBinding("<XRController>{RightHand}/thumbstickClicked");
            _clearAction.AddBinding("<XRController>{RightHand}/primary2DAxisClick");
            // PC clear shortcut: R key
            _clearAction.AddBinding("<Keyboard>/r");
            _clearAction.performed += OnClearInputPerformed;
        }

        private void OnClearInputPerformed(InputAction.CallbackContext ctx)
        {
            if (!isActiveAndEnabled)
                return;

            TriggerClear();
        }

        private void BindEvents()
        {
            if (_eventsBound)
                return;

            if (voiceController != null)
                voiceController.OnCumTriggered += HandleVoiceCumTriggered;
            if (appearanceController != null)
                appearanceController.OnBodyVariantChanged += HandleBodyVariantChanged;
            if (menuController != null)
                menuController.OnSceneChanged += HandleSceneChanged;
            _eventsBound = true;
        }

        private void UnbindEvents()
        {
            if (!_eventsBound)
                return;

            if (voiceController != null)
                voiceController.OnCumTriggered -= HandleVoiceCumTriggered;
            if (appearanceController != null)
                appearanceController.OnBodyVariantChanged -= HandleBodyVariantChanged;
            if (menuController != null)
                menuController.OnSceneChanged -= HandleSceneChanged;
            _eventsBound = false;
        }

        private void HandleSceneChanged(int newSceneIndex, SettingsUiSceneCatalog.SceneEntry sceneEntry)
        {
            _lastObservedSceneIndex = newSceneIndex;
            _boundPoolTargetRoot = null;
            ResetImmediate();
        }

        private void HandleVoiceCumTriggered(bool isDoublePress)
        {
            TriggerCum();
        }

        private void HandleBodyVariantChanged(int variantIndex, MilltinaNoBraBodyShape newShape)
        {
            EnsureBoundToActiveCharacter(forceRebind: true);
            ApplyCurrentPhaseVisuals();
        }

        private int ResolveCurrentSceneIndex()
        {
            return menuController != null ? menuController.ActiveSceneIndex : SceneIndexLap;
        }

        private bool IsCumSuppressedInCurrentScene()
        {
            return ResolveCurrentSceneIndex() == SceneIndexNipple;
        }

        /// <summary>
        /// Triggers the 2.42s ejaculation animation (GPZ_Cum_Exec) followed by indefinite Stay.
        /// Suppressed completely (both Jet and Pool hidden) in Scene 1 (Nipple).
        /// Safe to call repeatedly (restarts Exec cleanly).
        /// </summary>
        public void TriggerCum()
        {
            ResolveReferencesIfNeeded();
            if (!HasCompleteAssets)
                return;

            _lastObservedSceneIndex = ResolveCurrentSceneIndex();
            if (IsCumSuppressedInCurrentScene())
            {
                ResetImmediate();
                return;
            }

            EnsureBoundToActiveCharacter(forceRebind: true);
            _phase = CumPhase.Exec;
            _phaseTimeSec = 0f;
            TriggerCount++;
            ApplyCurrentPhaseVisuals();
        }

        /// <summary>
        /// Triggers the 0.8s smooth fade-out clear animation (bound to VR Right Stick Click / PC Backspace).
        /// </summary>
        public bool TriggerClear()
        {
            if (_phase != CumPhase.Exec && _phase != CumPhase.Stay)
                return false;

            for (int i = 0; i < 3; i++)
            {
                _clearStartPoolAShapes[i] = _curPoolAShapes[i];
                _clearStartPoolBShapes[i] = _curPoolBShapes[i];
            }
            _clearStartPoolAColor = _curPoolAColor;
            _clearStartPoolBColor = _curPoolBColor;

            _phase = CumPhase.Clear;
            _phaseTimeSec = 0f;
            ClearCount++;
            ApplyCurrentPhaseVisuals();
            return true;
        }

        /// <summary>
        /// Immediately hides all cum meshes and resets state (for deterministic tests / teardown).
        /// </summary>
        public void ResetImmediate()
        {
            _phase = CumPhase.None;
            _phaseTimeSec = 0f;
            LastJetAlpha = 0f;
            LastPoolAlpha = 0f;
            for (int i = 0; i < 3; i++)
            {
                _curPoolAShapes[i] = 0f;
                _curPoolBShapes[i] = 0f;
            }
            if (_jetSkinnedRenderer != null) _jetSkinnedRenderer.enabled = false;
            if (_poolARenderer != null) _poolARenderer.enabled = false;
            if (_poolBRenderer != null) _poolBRenderer.enabled = false;
        }

        public void ResetTelemetryForTest()
        {
            TriggerCount = 0;
            ClearCount = 0;
            ResetImmediate();
        }

        /// <summary>
        /// Deterministic simulation step callable in PlayMode LateUpdate and headless/GPU batch tests.
        /// </summary>
        public void StepSimulation(float dt)
        {
            ResolveReferencesIfNeeded();
            if (!HasCompleteAssets)
                return;

            // Detect scene switches (even in headless/EditMode tests) and immediately clear Cum visuals!
            int currentScene = ResolveCurrentSceneIndex();
            if (_lastObservedSceneIndex >= 0 && currentScene != _lastObservedSceneIndex)
            {
                _lastObservedSceneIndex = currentScene;
                _boundPoolTargetRoot = null;
                ResetImmediate();
                return;
            }
            _lastObservedSceneIndex = currentScene;

            if (IsCumSuppressedInCurrentScene())
            {
                if (_phase != CumPhase.None || JetVisible || PoolVisible)
                    ResetImmediate();
                return;
            }

            // Detect body variant / active target change even if event didn't fire (e.g. EditMode tests)
            EnsureBoundToActiveCharacter(forceRebind: false);

            if (_phase == CumPhase.None)
            {
                if (_jetSkinnedRenderer != null && _jetSkinnedRenderer.enabled) _jetSkinnedRenderer.enabled = false;
                if (_poolARenderer != null && _poolARenderer.enabled) _poolARenderer.enabled = false;
                if (_poolBRenderer != null && _poolBRenderer.enabled) _poolBRenderer.enabled = false;
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                return;
            }

            float safeDt = Mathf.Max(0f, dt);
            _phaseTimeSec += safeDt;

            if (_phase == CumPhase.Exec)
            {
                float execDur = Mathf.Max(0.1f, ExecDurationSec);
                if (_phaseTimeSec >= execDur)
                {
                    _phase = CumPhase.Stay;
                    _phaseTimeSec -= execDur;
                }
            }
            else if (_phase == CumPhase.Stay)
            {
                // Clamp at end of Stay curve and HOLD indefinitely until Right Stick Click clears it!
                float stayDur = Mathf.Max(0.1f, StayDurationSec);
                if (_phaseTimeSec > stayDur)
                    _phaseTimeSec = stayDur;
            }
            else if (_phase == CumPhase.Clear)
            {
                float clearDur = Mathf.Max(0.05f, ClearDurationSec);
                if (_phaseTimeSec >= clearDur)
                {
                    ResetImmediate();
                    return;
                }
            }

            ApplyCurrentPhaseVisuals();
        }

        private void ApplyCurrentPhaseVisuals()
        {
            if (profile == null)
                return;

            EnsureRuntimeObjects();
            if (_jetSkinnedRenderer == null || _poolARenderer == null || _poolBRenderer == null)
                return;

            if (_phase == CumPhase.None)
            {
                _jetSkinnedRenderer.enabled = false;
                _poolARenderer.enabled = false;
                _poolBRenderer.enabled = false;
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                return;
            }

            if (_phase == CumPhase.Exec)
            {
                UpdateJetTransformToLivePlugTip();
                var curves = profile.execPhase;
                float t = Mathf.Clamp(_phaseTimeSec, 0f, Mathf.Max(0.01f, curves.durationSec));
                ApplyJetChannel(curves.jet, t, allowVisible: true);
                ApplyPoolChannel(_poolARenderer, _poolAMpb, curves.poolA, t, _poolAIdxSeed, _poolAIdxLess, _poolAIdxDrip, _curPoolAShapes, ref _curPoolAColor);
                ApplyPoolChannel(_poolBRenderer, _poolBMpb, curves.poolB, t, _poolBIdxSeed, _poolBIdxLess, _poolBIdxDrip, _curPoolBShapes, ref _curPoolBColor);
                LastPoolAlpha = Mathf.Max(_curPoolAColor.a, _curPoolBColor.a);
                return;
            }

            if (_phase == CumPhase.Stay)
            {
                var curves = profile.stayPhase;
                float t = Mathf.Clamp(_phaseTimeSec, 0f, Mathf.Max(0.01f, curves.durationSec));
                _jetSkinnedRenderer.enabled = false;
                LastJetAlpha = 0f;
                ApplyPoolChannel(_poolARenderer, _poolAMpb, curves.poolA, t, _poolAIdxSeed, _poolAIdxLess, _poolAIdxDrip, _curPoolAShapes, ref _curPoolAColor);
                ApplyPoolChannel(_poolBRenderer, _poolBMpb, curves.poolB, t, _poolBIdxSeed, _poolBIdxLess, _poolBIdxDrip, _curPoolBShapes, ref _curPoolBColor);
                LastPoolAlpha = Mathf.Max(_curPoolAColor.a, _curPoolBColor.a);
                return;
            }

            if (_phase == CumPhase.Clear)
            {
                _jetSkinnedRenderer.enabled = false;
                LastJetAlpha = 0f;
                var curves = profile.clearPhase;
                float clearDur = Mathf.Max(0.05f, curves.durationSec);
                float t = Mathf.Clamp(_phaseTimeSec, 0f, clearDur);
                float fade01 = 1f - Mathf.SmoothStep(0f, 1f, t / clearDur);

                // Smoothly fade from the exact pose/alpha captured when Right Stick Click was pressed
                Color cA = _clearStartPoolAColor;
                cA.a *= fade01;
                Color cB = _clearStartPoolBColor;
                cB.a *= fade01;

                ApplyPoolStaticFade(_poolARenderer, _poolAMpb, _poolAIdxSeed, _poolAIdxLess, _poolAIdxDrip, _clearStartPoolAShapes, cA);
                ApplyPoolStaticFade(_poolBRenderer, _poolBMpb, _poolBIdxSeed, _poolBIdxLess, _poolBIdxDrip, _clearStartPoolBShapes, cB);
                _curPoolAColor = cA;
                _curPoolBColor = cB;
                LastPoolAlpha = Mathf.Max(cA.a, cB.a);
            }
        }

        private void ApplyJetChannel(GPZCumAnimationProfile.MeshChannelCurves ch, float t, bool allowVisible)
        {
            Color col = ch.EvaluateColor(t);
            bool vis = allowVisible && ch.EvaluateEnabled(t) && col.a > 0.002f;
            _jetSkinnedRenderer.enabled = vis;
            LastJetAlpha = vis ? col.a : 0f;
            if (!vis)
                return;

            if (_jetIdxRetract >= 0) _jetSkinnedRenderer.SetBlendShapeWeight(_jetIdxRetract, ch.EvaluateShape0(t));
            if (_jetIdxDroop >= 0) _jetSkinnedRenderer.SetBlendShapeWeight(_jetIdxDroop, ch.EvaluateShape1(t));
            if (_jetIdxTipCut >= 0) _jetSkinnedRenderer.SetBlendShapeWeight(_jetIdxTipCut, ch.EvaluateShape2(t));

            _jetMpb.SetColor(PropColorId, col);
            _jetSkinnedRenderer.SetPropertyBlock(_jetMpb);
        }

        private static void ApplyPoolChannel(
            SkinnedMeshRenderer smr,
            MaterialPropertyBlock mpb,
            GPZCumAnimationProfile.MeshChannelCurves ch,
            float t,
            int idxSeed,
            int idxLess,
            int idxDrip,
            float[] outShapes,
            ref Color outColor)
        {
            Color col = ch.EvaluateColor(t);
            bool vis = ch.EvaluateEnabled(t) && col.a > 0.002f;
            smr.enabled = vis;
            outColor = col;

            float s0 = ch.EvaluateShape0(t);
            float s1 = ch.EvaluateShape1(t);
            float s2 = ch.EvaluateShape2(t);
            outShapes[0] = s0;
            outShapes[1] = s1;
            outShapes[2] = s2;

            if (!vis)
                return;

            if (idxSeed >= 0) smr.SetBlendShapeWeight(idxSeed, s0);
            if (idxLess >= 0) smr.SetBlendShapeWeight(idxLess, s1);
            if (idxDrip >= 0) smr.SetBlendShapeWeight(idxDrip, s2);

            mpb.SetColor(PropColorId, col);
            smr.SetPropertyBlock(mpb);
        }

        private static void ApplyPoolStaticFade(
            SkinnedMeshRenderer smr,
            MaterialPropertyBlock mpb,
            int idxSeed,
            int idxLess,
            int idxDrip,
            float[] shapes,
            Color col)
        {
            bool vis = col.a > 0.002f;
            smr.enabled = vis;
            if (!vis)
                return;

            if (idxSeed >= 0) smr.SetBlendShapeWeight(idxSeed, shapes[0]);
            if (idxLess >= 0) smr.SetBlendShapeWeight(idxLess, shapes[1]);
            if (idxDrip >= 0) smr.SetBlendShapeWeight(idxDrip, shapes[2]);

            mpb.SetColor(PropColorId, col);
            smr.SetPropertyBlock(mpb);
        }

        private void UpdateJetTransformToLivePlugTip()
        {
            if (_jetPivotTransform == null)
                return;

            // Compute Milltina's live chest orientation & breast midpoint so GPZ_Jet NEVER shoots inward into her ribcage!
            Vector3 chestFwd = Vector3.forward;
            Vector3 chestUp = Vector3.up;
            Vector3 breastMidW = transform.position + Vector3.up * 0.85f;
            bool hasChestFrame = false;
            if (_cachedSoftBody != null && _cachedSoftBody.chestBone != null)
            {
                Transform ch = _cachedSoftBody.chestBone;
                chestFwd = ch.forward.sqrMagnitude > 1e-6f ? ch.forward.normalized : Vector3.forward;
                chestUp = ch.up.sqrMagnitude > 1e-6f ? ch.up.normalized : Vector3.up;
                breastMidW = (_cachedSoftBody.breastLeft != null && _cachedSoftBody.breastRight != null)
                    ? 0.5f * (_cachedSoftBody.breastLeft.position + _cachedSoftBody.breastRight.position)
                    : ch.position + chestFwd * 0.08f;
                hasChestFrame = true;
            }

            Vector3 tipW;
            Vector3 axisW;
            bool hasPlug = false;

            if (_cachedGpzBridge != null && _cachedGpzBridge.HasLivePlugPose)
            {
                tipW = _cachedGpzBridge.LastPlugTipWorld;
                axisW = _cachedGpzBridge.LastPlugAxisWorld;
                hasPlug = true;
            }
            else if (_cachedGpzBridge != null && _cachedGpzBridge.worldPlugTransform != null && _cachedGpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Transform pt = _cachedGpzBridge.worldPlugTransform;
                axisW = pt.forward.sqrMagnitude > 1e-6f ? pt.forward.normalized : Vector3.forward;
                float pLen = _cachedGpzBridge.plugLengthMeters > 0.01f ? _cachedGpzBridge.plugLengthMeters : 0.145f;
                tipW = pt.position + axisW * pLen;
                hasPlug = true;
            }
            else if (hasChestFrame)
            {
                axisW = (chestUp * 0.65f + chestFwd * 0.76f).normalized;
                tipW = breastMidW + chestFwd * 0.11f;
            }
            else
            {
                tipW = transform.position + Vector3.up;
                axisW = Vector3.forward;
            }

            if (axisW.sqrMagnitude < 1e-6f)
                axisW = Vector3.forward;
            else
                axisW.Normalize();

            if (hasPlug && hasChestFrame)
            {
                float inwardDot = Vector3.Dot(axisW, chestFwd);
                if (inwardDot < -0.20f)
                {
                    // Vertical / nipple insertion points into chest: emit outward & upward from front cleavage entrance so jet is clearly visible!
                    axisW = (chestFwd * 0.65f + chestUp * 0.76f).normalized;
                    float frontProj = Vector3.Dot(tipW - breastMidW, chestFwd);
                    if (frontProj < 0.08f)
                        tipW = breastMidW + chestFwd * 0.095f + chestUp * 0.01f;
                }
                else
                {
                    // Normal cleavage insertion (Lap, Kneel Normal, AllFours, Supine): keep plug-tip origin & gently bias slightly outward so jet clears skin cleanly
                    axisW = (axisW * 0.85f + chestFwd * 0.22f).normalized;
                }
            }

            // Choose a gravity-consistent up vector so GPZ_Jet's downward Droop always points naturally
            Vector3 upRef = Vector3.up;
            if (Mathf.Abs(Vector3.Dot(axisW, upRef)) > 0.96f)
            {
                upRef = hasChestFrame ? chestFwd : Vector3.forward;
                if (Mathf.Abs(Vector3.Dot(axisW, upRef)) > 0.96f)
                    upRef = Vector3.right;
            }

            Quaternion rot = Quaternion.LookRotation(axisW, upRef);
            Vector3 localOff = profile != null ? profile.jetNozzleLocalOffset : Vector3.zero;
            Vector3 worldPos = tipW + axisW * jetTipForwardOffsetMeters + rot * localOff;
            float sc = Mathf.Max(0.1f, (profile != null ? profile.jetScale : 1f) * jetScaleMultiplier);

            _jetPivotTransform.SetPositionAndRotation(worldPos, rot);
            _jetPivotTransform.localScale = Vector3.one * sc;
            LastJetWorldPos = worldPos;
            LastJetWorldForward = axisW;
        }

        private void EnsureBoundToActiveCharacter(bool forceRebind)
        {
            Transform activeCharRoot = ResolveActiveCharacterRoot(out GPZOpenXRContactBridge gpz, out SoftBodyBreastController sb);
            _cachedGpzBridge = gpz;
            _cachedSoftBody = sb;

            int sceneIdx = ResolveCurrentSceneIndex();
            bool wantPartner = sceneIdx == SceneIndexAllFours && profile != null && profile.HasPartnerSubNavelPool;
            Transform partnerRoot = wantPartner ? ResolveActivePartnerRoot(activeCharRoot) : null;
            bool usePartner = wantPartner && partnerRoot != null;

            Transform targetRoot = usePartner ? partnerRoot : activeCharRoot;
            MilltinaNoBraBodyShape activeShape = sb != null ? sb.bodyShape : MilltinaNoBraBodyShape.NoBra_Big100_Cow100;

            if (!forceRebind &&
                _runtimeRoot != null &&
                _boundCharacterRoot == activeCharRoot &&
                _boundPoolTargetRoot == targetRoot &&
                _boundToPartner == usePartner &&
                _boundBodyShape == activeShape &&
                _poolARenderer != null &&
                _poolARenderer.bones != null &&
                _poolARenderer.bones.Length > 0)
            {
                return;
            }

            EnsureRuntimeObjects();
            if (targetRoot == null || profile == null)
                return;

            GPZCumAnimationProfile.VariantPoolSet variantSet = usePartner
                ? profile.partnerSubNavelPool
                : profile.FindVariantPools(activeShape);
            if (variantSet == null)
                return;

            // Build bone lookup dictionary prioritizing the live SkinnedMeshRenderer bones!
            var boneMap = new Dictionary<string, Transform>(128, StringComparer.Ordinal);
            if (usePartner)
            {
                SkinnedMeshRenderer partnerSmr = FindPrimaryBodySmr(partnerRoot);
                if (partnerSmr != null && partnerSmr.bones != null)
                {
                    foreach (Transform bt in partnerSmr.bones)
                    {
                        if (bt != null && !boneMap.ContainsKey(bt.name))
                            boneMap[bt.name] = bt;
                    }
                }
                Animator partnerAnim = partnerRoot.GetComponent<Animator>() ?? partnerRoot.GetComponentInChildren<Animator>(true);
                if (partnerAnim != null && partnerAnim.isHuman)
                {
                    Transform pHips = partnerAnim.GetBoneTransform(HumanBodyBones.Hips);
                    Transform pSpine = partnerAnim.GetBoneTransform(HumanBodyBones.Spine);
                    if (pHips != null && !boneMap.ContainsKey(pHips.name)) boneMap[pHips.name] = pHips;
                    if (pSpine != null && !boneMap.ContainsKey(pSpine.name)) boneMap[pSpine.name] = pSpine;
                }
            }
            else
            {
                if (_cachedSoftBody != null)
                {
                    if (_cachedSoftBody.chestBone != null) boneMap[_cachedSoftBody.chestBone.name] = _cachedSoftBody.chestBone;
                    if (_cachedSoftBody.breastLeft != null) boneMap[_cachedSoftBody.breastLeft.name] = _cachedSoftBody.breastLeft;
                    if (_cachedSoftBody.breastRight != null) boneMap[_cachedSoftBody.breastRight.name] = _cachedSoftBody.breastRight;
                }
                if (_cachedGpzBridge != null && _cachedGpzBridge.bodySkinnedMesh != null && _cachedGpzBridge.bodySkinnedMesh.bones != null)
                {
                    foreach (Transform bt in _cachedGpzBridge.bodySkinnedMesh.bones)
                    {
                        if (bt != null && !boneMap.ContainsKey(bt.name))
                            boneMap[bt.name] = bt;
                    }
                }
            }

            foreach (Transform t in targetRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && !boneMap.ContainsKey(t.name))
                    boneMap[t.name] = t;
            }

            BindPoolRenderer(_poolARenderer, variantSet.poolAMesh, variantSet.poolABoneNames, variantSet.poolARootBoneName, boneMap, targetRoot, out _poolAIdxSeed, out _poolAIdxLess, out _poolAIdxDrip);
            BindPoolRenderer(_poolBRenderer, variantSet.poolBMesh, variantSet.poolBBoneNames, variantSet.poolBRootBoneName, boneMap, targetRoot, out _poolBIdxSeed, out _poolBIdxLess, out _poolBIdxDrip);

            _boundCharacterRoot = activeCharRoot;
            _boundPoolTargetRoot = targetRoot;
            _boundToPartner = usePartner;
            _boundBodyShape = activeShape;
        }

        private static SkinnedMeshRenderer FindPrimaryBodySmr(Transform root)
        {
            if (root == null) return null;
            SkinnedMeshRenderer best = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (best == null || smr.sharedMesh.vertexCount > best.sharedMesh.vertexCount)
                    best = smr;
            }
            return best;
        }

        private Transform ResolveActivePartnerRoot(Transform activeCharRoot)
        {
            // 1. Live partner spawned by AllFoursUpperBodyPostureController (Scene 3)
            if (activeCharRoot != null)
            {
                var af = activeCharRoot.GetComponent<AllFoursUpperBodyPostureController>()
                    ?? activeCharRoot.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
                if (af != null && af.ActivePartnerInstance != null)
                    return af.ActivePartnerInstance.transform;
            }

            foreach (var af in FindObjectsByType<AllFoursUpperBodyPostureController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (af != null && af.ActivePartnerInstance != null)
                    return af.ActivePartnerInstance.transform;
            }

            // 2. Fallback: any active SuperheroMale / Partner Humanoid Animator in scene
            foreach (var anim in FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (anim == null || !anim.isHuman) continue;
                if (activeCharRoot != null && (anim.transform == activeCharRoot || anim.transform.IsChildOf(activeCharRoot)))
                    continue;
                string n = anim.gameObject.name;
                if (n.IndexOf("Superhero", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Partner", StringComparison.OrdinalIgnoreCase) >= 0)
                    return anim.transform;
            }

            return null;
        }

        private void BindPoolRenderer(
            SkinnedMeshRenderer smr,
            Mesh mesh,
            string[] boneNames,
            string rootBoneName,
            Dictionary<string, Transform> boneMap,
            Transform fallbackRoot,
            out int idxSeed,
            out int idxLess,
            out int idxDrip)
        {
            idxSeed = -1;
            idxLess = -1;
            idxDrip = -1;
            if (smr == null || mesh == null)
                return;

            Transform[] resolvedBones = new Transform[boneNames != null ? boneNames.Length : 0];
            for (int i = 0; i < resolvedBones.Length; i++)
            {
                string bn = boneNames[i];
                if (!string.IsNullOrEmpty(bn) && boneMap.TryGetValue(bn, out Transform bt))
                    resolvedBones[i] = bt;
                else
                    resolvedBones[i] = fallbackRoot;
            }

            Transform rootBone = fallbackRoot;
            if (!string.IsNullOrEmpty(rootBoneName) && boneMap.TryGetValue(rootBoneName, out Transform rb))
                rootBone = rb;
            else if (resolvedBones.Length > 0 && resolvedBones[0] != null)
                rootBone = resolvedBones[0];

            smr.sharedMesh = mesh;
            smr.bones = resolvedBones;
            smr.rootBone = rootBone;
            smr.sharedMaterial = profile.milkMaterial;
            smr.quality = SkinQuality.Bone4;
            smr.updateWhenOffscreen = true;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            smr.receiveShadows = false;

            idxSeed = mesh.GetBlendShapeIndex("Seed");
            idxLess = mesh.GetBlendShapeIndex("Less");
            idxDrip = mesh.GetBlendShapeIndex("Drip");
        }

        private void EnsureRuntimeObjects()
        {
            if (_jetMpb == null) _jetMpb = new MaterialPropertyBlock();
            if (_poolAMpb == null) _poolAMpb = new MaterialPropertyBlock();
            if (_poolBMpb == null) _poolBMpb = new MaterialPropertyBlock();

            if (_runtimeRoot != null)
                return;

            _runtimeRoot = new GameObject("GPZ_CumEffectRuntime");
            _runtimeRoot.hideFlags = HideFlags.DontSave;
            _runtimeRoot.transform.SetParent(transform, false);
            _runtimeRoot.transform.localPosition = Vector3.zero;
            _runtimeRoot.transform.localRotation = Quaternion.identity;
            _runtimeRoot.transform.localScale = Vector3.one;

            // 1. GPZ_Jet (SkinnedMeshRenderer with single root pivot bone for BlendShapes + plug-tip tracking)
            var jetPivotGo = new GameObject("GPZ_JetPivot");
            jetPivotGo.transform.SetParent(_runtimeRoot.transform, false);
            _jetPivotTransform = jetPivotGo.transform;

            var jetGo = new GameObject("GPZ_Jet");
            jetGo.transform.SetParent(_jetPivotTransform, false);
            _jetSkinnedRenderer = jetGo.AddComponent<SkinnedMeshRenderer>();
            if (profile != null && profile.jetMesh != null)
            {
                _jetSkinnedRenderer.sharedMesh = profile.jetMesh;
                int boneCount = Mathf.Max(1, profile.jetMesh.bindposes != null ? profile.jetMesh.bindposes.Length : 1);
                var jetBones = new Transform[boneCount];
                for (int i = 0; i < boneCount; i++) jetBones[i] = _jetPivotTransform;
                _jetSkinnedRenderer.bones = jetBones;
                _jetSkinnedRenderer.rootBone = _jetPivotTransform;
                _jetSkinnedRenderer.sharedMaterial = profile.milkMaterial;
                _jetSkinnedRenderer.quality = SkinQuality.Bone4;
                _jetSkinnedRenderer.updateWhenOffscreen = true;
                _jetSkinnedRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _jetSkinnedRenderer.receiveShadows = false;

                _jetIdxRetract = profile.jetMesh.GetBlendShapeIndex("Retract");
                _jetIdxDroop = profile.jetMesh.GetBlendShapeIndex("Droop");
                _jetIdxTipCut = profile.jetMesh.GetBlendShapeIndex("TipCut");
            }
            _jetSkinnedRenderer.enabled = false;

            // 2. GPZ_Pool_A & GPZ_Pool_B
            var poolAGo = new GameObject("GPZ_Pool_A");
            poolAGo.transform.SetParent(_runtimeRoot.transform, false);
            _poolARenderer = poolAGo.AddComponent<SkinnedMeshRenderer>();
            _poolARenderer.enabled = false;

            var poolBGo = new GameObject("GPZ_Pool_B");
            poolBGo.transform.SetParent(_runtimeRoot.transform, false);
            _poolBRenderer = poolBGo.AddComponent<SkinnedMeshRenderer>();
            _poolBRenderer.enabled = false;
        }

        private void DestroyRuntimeObjects()
        {
            if (_runtimeRoot != null)
            {
                if (Application.isPlaying) Destroy(_runtimeRoot);
                else DestroyImmediate(_runtimeRoot);
                _runtimeRoot = null;
            }
            _jetPivotTransform = null;
            _jetSkinnedRenderer = null;
            _poolARenderer = null;
            _poolBRenderer = null;
            _boundCharacterRoot = null;
            _boundPoolTargetRoot = null;
            _boundToPartner = false;
        }

        private Transform ResolveActiveCharacterRoot(out GPZOpenXRContactBridge gpz, out SoftBodyBreastController sb)
        {
            gpz = null;
            sb = null;

            if (menuController != null && menuController.TargetAnimator != null && menuController.TargetAnimator.gameObject.activeInHierarchy)
            {
                Transform root = menuController.TargetAnimator.transform;
                gpz = root.GetComponent<GPZOpenXRContactBridge>() ?? root.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                sb = root.GetComponent<SoftBodyBreastController>() ?? root.GetComponentInChildren<SoftBodyBreastController>(true);
                return root;
            }

            foreach (var candidate in FindObjectsByType<GPZOpenXRContactBridge>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (candidate != null && candidate.gameObject.activeInHierarchy)
                {
                    gpz = candidate;
                    sb = candidate.softBody != null ? candidate.softBody : candidate.GetComponent<SoftBodyBreastController>();
                    return candidate.transform;
                }
            }

            return null;
        }

        private void ResolveReferencesIfNeeded()
        {
            if (voiceController == null)
                voiceController = GetComponent<PlayableVoiceAndCountdownController>() ?? FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);
            if (menuController == null)
                menuController = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (appearanceController == null)
                appearanceController = FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
        }
    }
}
