using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// OpenXR-native GPZ_Cum ejaculation jet + breast/partner pool &amp; drip runtime controller.
    ///
    /// Execution Order 12680: runs after GPZOpenXRContactBridge (12600) and PlayableVoiceAndCountdownController (12650)
    /// so live plug tip/axis and active character/partner bones are always up to date.
    ///
    /// Scene Rules:
    ///   - Scene 0 (Kneel), Scene 2 (Lap), Scene 4 (Supine): Milltina upper cleavage root (3 body variants).
    ///   - Scene 1 (Nipple): BOTH GPZ_Jet and GPZ_Pool suppressed (completely hidden).
    ///   - Scene 3 (AllFours): Partner front lower abdomen below navel (SuperheroMale Hips/Spine).
    ///   - Scene Switch: Immediately clears both Jet and Pool to None.
    ///
    /// Decoupled Jet &amp; Pool State Machine:
    ///   - First trigger (Pool None/Clear): plays 2.42s GPZ_Jet spray AND progressively spreads GPZ_Pool_A/B
    ///     outward across the skin (SpreadCollapse BlendShape + shader _CumSpread organic radial reveal) -> Stay (indefinite).
    ///   - Re-trigger while Pool already attached (Exec/Stay): plays 2.42s GPZ_Jet spray ONLY, keeping existing
    ///     GPZ_Pool_A/B completely untouched (zero flicker/disappearance, no duplicate pool reset).
    ///   - Clear (VR Right Stick Click / PC R key): stops Jet and smoothly fades Pool over 0.8s -> None.
    ///   - Real-time GPU Plug Anti-Penetration Wrap &amp; Elastic Stretch: passes live plug capsule + stroke velocity
    ///     via MaterialPropertyBlock to VRGame/URP/CumMilk so the pool wraps &amp; stretches over the plug instead of clipping.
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
        private static readonly int PropCumSpreadId = Shader.PropertyToID("_CumSpread");
        private static readonly int PropCumPlugBaseId = Shader.PropertyToID("_CumPlugBase");
        private static readonly int PropCumPlugAxisId = Shader.PropertyToID("_CumPlugAxis");
        private static readonly int PropCumPlugPushId = Shader.PropertyToID("_CumPlugPush");
        private static readonly int PropCumPlugOutBiasId = Shader.PropertyToID("_CumPlugOutBias");

        [Header("Profile & Scene References")]
        [SerializeField] private GPZCumAnimationProfile profile;
        [SerializeField] private PlayableVoiceAndCountdownController voiceController;
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private CharacterAppearanceController appearanceController;

        [Header("Jet Tuning")]
        [Range(0.25f, 3.0f)] [SerializeField] private float jetScaleMultiplier = 1.6f;
        [Tooltip("Optional forward offset (meters) along plug axis from plug tip for GPZ_Jet emission origin.")]
        [SerializeField] private float jetTipForwardOffsetMeters = 0.006f;

        [Header("Plug Anti-Penetration Wrap & Elastic Stretch")]
        [SerializeField] private bool enablePlugWrapStretch = true;
        [Range(0.001f, 0.015f)] [SerializeField] private float plugWrapClearanceMeters = 0.0045f;
        [Range(0.015f, 0.065f)] [SerializeField] private float plugWrapSkirtMeters = 0.038f;
        [Range(0.0f, 0.045f)] [SerializeField] private float plugAxialStretchMeters = 0.024f;
        [Tooltip("Minimum visual plug radius (meters) including glans rim so liquid never clips through the rendered mesh.")]
        [Range(0.014f, 0.035f)] [SerializeField] private float minVisualPlugRadiusMeters = 0.021f;

        private InputAction _clearAction;
        private bool _eventsBound;

        // Decoupled Jet & Pool runtime state
        private bool _jetActive;
        private float _jetTimeSec;
        private CumPhase _poolPhase = CumPhase.None;
        private float _poolTimeSec;

        // Smooth filtered plug stroke bias for elastic axial stretch ([-1..+1])
        private bool _hasPrevPlugProj;
        private float _prevPlugProj;
        private float _smoothedStrokeBias;

        // Snapshot of last pool BlendShapes, spread & alpha when Clear starts (prevents jump on fade-out)
        private readonly float[] _clearStartPoolAShapes = new float[4]; // Seed, Less, Drip, SpreadCollapse
        private readonly float[] _clearStartPoolBShapes = new float[4];
        private Color _clearStartPoolAColor = Color.white;
        private Color _clearStartPoolBColor = Color.white;
        private float _clearStartSpreadA = 1.4f;
        private float _clearStartSpreadB = 1.4f;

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
        private RuntimePlugVisualController _cachedPlugVisual;

        private MaterialPropertyBlock _jetMpb;
        private MaterialPropertyBlock _poolAMpb;
        private MaterialPropertyBlock _poolBMpb;

        private int _jetIdxRetract = -1;
        private int _jetIdxDroop = -1;
        private int _jetIdxTipCut = -1;
        private int _poolAIdxSeed = -1;
        private int _poolAIdxLess = -1;
        private int _poolAIdxDrip = -1;
        private int _poolAIdxSpreadCollapse = -1;
        private int _poolBIdxSeed = -1;
        private int _poolBIdxLess = -1;
        private int _poolBIdxDrip = -1;
        private int _poolBIdxSpreadCollapse = -1;

        // Cached current pose values
        private readonly float[] _curPoolAShapes = new float[4];
        private readonly float[] _curPoolBShapes = new float[4];
        private Color _curPoolAColor = new Color(0.97f, 0.96f, 0.95f, 0f);
        private Color _curPoolBColor = new Color(0.97f, 0.96f, 0.95f, 0f);
        private float _curPoolASpread01;
        private float _curPoolBSpread01;
        private float _curPoolAShaderSpread;
        private float _curPoolBShaderSpread;

        // Public diagnostics / read-only telemetry
        public GPZCumAnimationProfile Profile => profile;
        public CumPhase PoolPhase => _poolPhase;
        public bool JetActive => _jetActive;
        public CumPhase Phase
        {
            get
            {
                if (_poolPhase == CumPhase.Clear) return CumPhase.Clear;
                if (_jetActive) return CumPhase.Exec;
                if (_poolPhase == CumPhase.Stay || _poolPhase == CumPhase.Exec) return CumPhase.Stay;
                return CumPhase.None;
            }
        }
        public float PhaseTimeSec => _jetActive ? _jetTimeSec : _poolTimeSec;
        public float PoolTimeSec => _poolTimeSec;
        public float ExecDurationSec => profile != null && profile.execPhase != null ? profile.execPhase.durationSec : 2.42f;
        public float StayDurationSec => profile != null && profile.stayPhase != null ? profile.stayPhase.durationSec : 20.0f;
        public float ClearDurationSec => profile != null && profile.clearPhase != null ? profile.clearPhase.durationSec : 0.8f;
        public bool IsVisible => _jetActive || _poolPhase != CumPhase.None;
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
        public float LastPoolASpreadCollapse => _curPoolAShapes[3];
        public float LastPoolASpread01 => _curPoolASpread01;
        public float LastPoolBSpread01 => _curPoolBSpread01;
        public bool LastPlugWrapActive { get; private set; }
        public Vector3 LastPlugWrapBase { get; private set; }
        public Vector3 LastPlugWrapAxis { get; private set; } = Vector3.forward;
        public float LastPlugWrapRadius { get; private set; }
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
            ApplyCurrentPhaseVisuals(0f);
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
        /// Triggers the 2.42s ejaculation spray animation (GPZ_Jet).
        /// - If Pool is not yet attached (None/Clear): starts smooth spreading appearance (Exec -> indefinite Stay).
        /// - If Pool is ALREADY attached (Exec/Stay): plays Jet spray ONLY while keeping existing Pool completely untouched!
        /// - Suppressed completely (both Jet and Pool hidden) in Scene 1 (Nipple).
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

            bool poolAlreadyAttached = _poolPhase == CumPhase.Stay || _poolPhase == CumPhase.Exec;
            EnsureBoundToActiveCharacter(forceRebind: !poolAlreadyAttached);

            // Always play/restart the 2.42s pulsating Jet spray
            _jetActive = true;
            _jetTimeSec = 0f;

            // Only start a new spreading Pool if not already attached (never blink/erase existing pool!)
            if (!poolAlreadyAttached)
            {
                _poolPhase = CumPhase.Exec;
                _poolTimeSec = 0f;
            }

            TriggerCount++;
            ApplyCurrentPhaseVisuals(0f);
        }

        /// <summary>
        /// Triggers the 0.8s smooth fade-out clear animation (bound to VR Right Stick Click / PC R key).
        /// </summary>
        public bool TriggerClear()
        {
            if (!_jetActive && _poolPhase != CumPhase.Exec && _poolPhase != CumPhase.Stay)
                return false;

            _jetActive = false;
            _jetTimeSec = 0f;
            if (_jetSkinnedRenderer != null) _jetSkinnedRenderer.enabled = false;
            LastJetAlpha = 0f;

            if (_poolPhase == CumPhase.Exec || _poolPhase == CumPhase.Stay)
            {
                for (int i = 0; i < 4; i++)
                {
                    _clearStartPoolAShapes[i] = _curPoolAShapes[i];
                    _clearStartPoolBShapes[i] = _curPoolBShapes[i];
                }
                _clearStartPoolAColor = _curPoolAColor;
                _clearStartPoolBColor = _curPoolBColor;
                _clearStartSpreadA = _curPoolAShaderSpread;
                _clearStartSpreadB = _curPoolBShaderSpread;

                _poolPhase = CumPhase.Clear;
                _poolTimeSec = 0f;
            }
            else
            {
                _poolPhase = CumPhase.None;
                _poolTimeSec = 0f;
            }

            ClearCount++;
            ApplyCurrentPhaseVisuals(0f);
            return true;
        }

        /// <summary>
        /// Immediately hides all cum meshes and resets both Jet and Pool state.
        /// </summary>
        public void ResetImmediate()
        {
            _jetActive = false;
            _jetTimeSec = 0f;
            _poolPhase = CumPhase.None;
            _poolTimeSec = 0f;
            _hasPrevPlugProj = false;
            _smoothedStrokeBias = 0f;
            LastJetAlpha = 0f;
            LastPoolAlpha = 0f;
            LastPlugWrapActive = false;
            _curPoolASpread01 = 0f;
            _curPoolBSpread01 = 0f;
            _curPoolAShaderSpread = 0f;
            _curPoolBShaderSpread = 0f;
            for (int i = 0; i < 4; i++)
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
                if (IsVisible || JetVisible || PoolVisible)
                    ResetImmediate();
                return;
            }

            // Detect body variant / active target change even if event didn't fire (e.g. EditMode tests)
            EnsureBoundToActiveCharacter(forceRebind: false);

            if (!_jetActive && _poolPhase == CumPhase.None)
            {
                if (_jetSkinnedRenderer != null && _jetSkinnedRenderer.enabled) _jetSkinnedRenderer.enabled = false;
                if (_poolARenderer != null && _poolARenderer.enabled) _poolARenderer.enabled = false;
                if (_poolBRenderer != null && _poolBRenderer.enabled) _poolBRenderer.enabled = false;
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                LastPlugWrapActive = false;
                return;
            }

            float safeDt = Mathf.Max(0f, dt);

            // 1. Advance Jet timer independently (2.42s)
            if (_jetActive)
            {
                _jetTimeSec += safeDt;
                float execDur = Mathf.Max(0.1f, ExecDurationSec);
                if (_jetTimeSec >= execDur)
                {
                    _jetActive = false;
                    _jetTimeSec = 0f;
                }
            }

            // 2. Advance Pool timer independently (Exec 2.42s -> Stay 20s clamped & held indefinitely -> Clear 0.8s -> None)
            if (_poolPhase != CumPhase.None)
            {
                _poolTimeSec += safeDt;
                if (_poolPhase == CumPhase.Exec)
                {
                    float execDur = Mathf.Max(0.1f, ExecDurationSec);
                    if (_poolTimeSec >= execDur)
                    {
                        _poolPhase = CumPhase.Stay;
                        _poolTimeSec -= execDur;
                    }
                }
                else if (_poolPhase == CumPhase.Stay)
                {
                    float stayDur = Mathf.Max(0.1f, StayDurationSec);
                    if (_poolTimeSec > stayDur)
                        _poolTimeSec = stayDur;
                }
                else if (_poolPhase == CumPhase.Clear)
                {
                    float clearDur = Mathf.Max(0.05f, ClearDurationSec);
                    if (_poolTimeSec >= clearDur)
                    {
                        ResetImmediate();
                        return;
                    }
                }
            }

            ApplyCurrentPhaseVisuals(safeDt);
        }

        private void ApplyCurrentPhaseVisuals(float dt)
        {
            if (profile == null)
                return;

            EnsureRuntimeObjects();
            if (_jetSkinnedRenderer == null || _poolARenderer == null || _poolBRenderer == null)
                return;

            // 1. Update GPZ_Jet independently
            if (_jetActive)
            {
                UpdateJetTransformToLivePlugTip();
                var execCurves = profile.execPhase;
                float jt = Mathf.Clamp(_jetTimeSec, 0f, Mathf.Max(0.01f, execCurves.durationSec));
                ApplyJetChannel(execCurves.jet, jt, allowVisible: true);
            }
            else
            {
                _jetSkinnedRenderer.enabled = false;
                LastJetAlpha = 0f;
            }

            // 2. Update GPZ_Pool_A & GPZ_Pool_B independently
            if (_poolPhase == CumPhase.None)
            {
                _poolARenderer.enabled = false;
                _poolBRenderer.enabled = false;
                LastPoolAlpha = 0f;
                LastPlugWrapActive = false;
                return;
            }

            // Compute live plug capsule wrap & elastic axial stretch parameters once per frame
            ComputeLivePlugWrapParams(dt, out Vector4 plugBaseVec, out Vector4 plugAxisVec, out Vector4 plugPushVec, out Vector4 plugOutBiasVec);

            if (_poolPhase == CumPhase.Exec)
            {
                var curves = profile.execPhase;
                float t = Mathf.Clamp(_poolTimeSec, 0f, Mathf.Max(0.01f, curves.durationSec));

                // Smooth organic radial spread synchronized with Jet Pulses 1-2 (Pool A) & Pulses 2-3 (Pool B)!
                // Ease-out exponents keep geometry expansion & shader radial reveal in harmony (avoiding double-squared tiny mid-area)
                float spreadA01 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.20f, 1.35f, t));
                float spreadB01 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.95f, 2.35f, t));
                float alphaRampA = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.45f, t));
                float alphaRampB = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.92f, 1.25f, t));

                _curPoolASpread01 = spreadA01;
                _curPoolBSpread01 = spreadB01;
                _curPoolAShaderSpread = spreadA01 > 0.001f ? Mathf.Lerp(0.08f, 1.38f, Mathf.Pow(spreadA01, 0.65f)) : 0f;
                _curPoolBShaderSpread = spreadB01 > 0.001f ? Mathf.Lerp(0.08f, 1.38f, Mathf.Pow(spreadB01, 0.65f)) : 0f;

                ApplyPoolChannel(
                    _poolARenderer, _poolAMpb, curves.poolA, t,
                    _poolAIdxSeed, _poolAIdxLess, _poolAIdxDrip, _poolAIdxSpreadCollapse,
                    spreadA01, _curPoolAShaderSpread, alphaRampA,
                    plugBaseVec, plugAxisVec, plugPushVec, plugOutBiasVec,
                    _curPoolAShapes, ref _curPoolAColor);

                ApplyPoolChannel(
                    _poolBRenderer, _poolBMpb, curves.poolB, t,
                    _poolBIdxSeed, _poolBIdxLess, _poolBIdxDrip, _poolBIdxSpreadCollapse,
                    spreadB01, _curPoolBShaderSpread, alphaRampB,
                    plugBaseVec, plugAxisVec, plugPushVec, plugOutBiasVec,
                    _curPoolBShapes, ref _curPoolBColor);

                LastPoolAlpha = Mathf.Max(_curPoolAColor.a, _curPoolBColor.a);
                return;
            }

            if (_poolPhase == CumPhase.Stay)
            {
                var curves = profile.stayPhase;
                float t = Mathf.Clamp(_poolTimeSec, 0f, Mathf.Max(0.01f, curves.durationSec));
                _curPoolASpread01 = 1f;
                _curPoolBSpread01 = 1f;
                _curPoolAShaderSpread = 1.40f;
                _curPoolBShaderSpread = 1.40f;

                ApplyPoolChannel(
                    _poolARenderer, _poolAMpb, curves.poolA, t,
                    _poolAIdxSeed, _poolAIdxLess, _poolAIdxDrip, _poolAIdxSpreadCollapse,
                    1f, _curPoolAShaderSpread, 1f,
                    plugBaseVec, plugAxisVec, plugPushVec, plugOutBiasVec,
                    _curPoolAShapes, ref _curPoolAColor);

                ApplyPoolChannel(
                    _poolBRenderer, _poolBMpb, curves.poolB, t,
                    _poolBIdxSeed, _poolBIdxLess, _poolBIdxDrip, _poolBIdxSpreadCollapse,
                    1f, _curPoolBShaderSpread, 1f,
                    plugBaseVec, plugAxisVec, plugPushVec, plugOutBiasVec,
                    _curPoolBShapes, ref _curPoolBColor);

                LastPoolAlpha = Mathf.Max(_curPoolAColor.a, _curPoolBColor.a);
                return;
            }

            if (_poolPhase == CumPhase.Clear)
            {
                var curves = profile.clearPhase;
                float clearDur = Mathf.Max(0.05f, curves.durationSec);
                float t = Mathf.Clamp(_poolTimeSec, 0f, clearDur);
                float fade01 = 1f - Mathf.SmoothStep(0f, 1f, t / clearDur);

                Color cA = _clearStartPoolAColor;
                cA.a *= fade01;
                Color cB = _clearStartPoolBColor;
                cB.a *= fade01;

                ApplyPoolStaticFade(
                    _poolARenderer, _poolAMpb, _poolAIdxSeed, _poolAIdxLess, _poolAIdxDrip, _poolAIdxSpreadCollapse,
                    _clearStartPoolAShapes, _clearStartSpreadA, cA,
                    plugBaseVec, plugAxisVec, plugPushVec, plugOutBiasVec);

                ApplyPoolStaticFade(
                    _poolBRenderer, _poolBMpb, _poolBIdxSeed, _poolBIdxLess, _poolBIdxDrip, _poolBIdxSpreadCollapse,
                    _clearStartPoolBShapes, _clearStartSpreadB, cB,
                    plugBaseVec, plugAxisVec, plugPushVec, plugOutBiasVec);

                _curPoolAColor = cA;
                _curPoolBColor = cB;
                LastPoolAlpha = Mathf.Max(cA.a, cB.a);
            }
        }

        private void ComputeLivePlugWrapParams(
            float dt,
            out Vector4 plugBaseVec,
            out Vector4 plugAxisVec,
            out Vector4 plugPushVec,
            out Vector4 plugOutBiasVec)
        {
            plugBaseVec = Vector4.zero;
            plugAxisVec = new Vector4(0f, 0f, 1f, 0.017f);
            plugPushVec = Vector4.zero;
            plugOutBiasVec = new Vector4(0f, 0f, 1f, 0f);
            LastPlugWrapActive = false;

            if (!enablePlugWrapStretch || (_cachedGpzBridge == null && _cachedPlugVisual == null))
                return;

            Vector3 pBase, pAxis;
            float pLen, pRad;
            bool hasLiveVisual = _cachedPlugVisual != null
                && _cachedPlugVisual.IsPlugVisible
                && Vector3.Distance(_cachedPlugVisual.LastVisualBaseWorld, _cachedPlugVisual.LastVisualTipWorld) > 0.04f;

            if (_cachedGpzBridge != null && _cachedGpzBridge.HasLivePlugPose)
            {
                bool isNip = _cachedGpzBridge.activeSocketMode == CleavageSocketMode.NippleLeft ||
                             _cachedGpzBridge.activeSocketMode == CleavageSocketMode.NippleRight;
                pRad = Mathf.Max(minVisualPlugRadiusMeters, isNip ? _cachedGpzBridge.nipplePlugRadiusMeters : _cachedGpzBridge.plugRadiusMeters);

                if (hasLiveVisual && _boundToPartner)
                {
                    // On Partner (AllFours), pool sits right above the pelvis-locked visual plug base
                    pBase = _cachedPlugVisual.LastVisualBaseWorld;
                    Vector3 pTip = _cachedPlugVisual.LastVisualTipWorld;
                    Vector3 seg = pTip - pBase;
                    pLen = seg.magnitude + 0.004f;
                    pAxis = seg.normalized;
                }
                else if (hasLiveVisual)
                {
                    // On Milltina upper cleavage, align strictly with the exact rendered visual tip + upper shaft axis
                    pAxis = _cachedGpzBridge.LastPlugAxisWorld;
                    if (pAxis.sqrMagnitude < 1e-6f) pAxis = Vector3.forward;
                    else pAxis.Normalize();
                    pLen = Mathf.Max(0.06f, Vector3.Distance(_cachedGpzBridge.LastPlugBaseWorld, _cachedGpzBridge.LastPlugTipWorld)) + 0.005f;
                    Vector3 pTip = _cachedPlugVisual.LastVisualTipWorld + pAxis * 0.004f;
                    pBase = pTip - pAxis * pLen;
                }
                else
                {
                    pBase = _cachedGpzBridge.LastPlugBaseWorld;
                    pAxis = _cachedGpzBridge.LastPlugAxisWorld;
                    pLen = Vector3.Distance(pBase, _cachedGpzBridge.LastPlugTipWorld) + 0.005f;
                }
            }
            else if (hasLiveVisual)
            {
                pBase = _cachedPlugVisual.LastVisualBaseWorld;
                Vector3 pTip = _cachedPlugVisual.LastVisualTipWorld;
                Vector3 seg = pTip - pBase;
                pLen = seg.magnitude + 0.004f;
                pAxis = seg.normalized;
                pRad = minVisualPlugRadiusMeters;
            }
            else if (_cachedGpzBridge != null && _cachedGpzBridge.worldPlugTransform != null && _cachedGpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Transform pt = _cachedGpzBridge.worldPlugTransform;
                pBase = pt.position;
                pAxis = pt.forward.sqrMagnitude > 1e-6f ? pt.forward.normalized : Vector3.forward;
                pLen = Mathf.Max(0.04f, _cachedGpzBridge.plugLengthMeters) + 0.005f;
                pRad = Mathf.Max(minVisualPlugRadiusMeters, _cachedGpzBridge.plugRadiusMeters);
            }
            else
            {
                return;
            }

            if (pAxis.sqrMagnitude < 1e-6f)
                pAxis = Vector3.forward;
            else
                pAxis.Normalize();
            pLen = Mathf.Max(0.04f, pLen);

            // Preferred outward direction so liquid wraps OVER the visible front of the plug
            Vector3 outBias;
            Vector3 refPosW;
            if (_boundToPartner)
            {
                // Supine partner belly faces world +Y; if plug axis is nearly vertical, blend toward partner spine/head direction so outPerp never flips
                Vector3 partnerHeadBias = Vector3.forward;
                if (_boundPoolTargetRoot != null)
                {
                    Animator pAnim = _boundPoolTargetRoot.GetComponent<Animator>() ?? _boundPoolTargetRoot.GetComponentInChildren<Animator>(true);
                    Transform pHips = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Transform pSpine = (pAnim != null && pAnim.isHuman) ? pAnim.GetBoneTransform(HumanBodyBones.Spine) : null;
                    if (pHips != null && pSpine != null && (pSpine.position - pHips.position).sqrMagnitude > 1e-6f)
                        partnerHeadBias = (pSpine.position - pHips.position).normalized;
                }
                outBias = Mathf.Abs(Vector3.Dot(Vector3.up, pAxis)) > 0.85f
                    ? (Vector3.up * 0.45f + partnerHeadBias * 0.89f).normalized
                    : Vector3.up;
                refPosW = _boundPoolTargetRoot != null ? _boundPoolTargetRoot.position : pBase;
            }
            else if (_cachedSoftBody != null && _cachedSoftBody.chestBone != null)
            {
                outBias = _cachedSoftBody.chestBone.forward.sqrMagnitude > 1e-6f
                    ? _cachedSoftBody.chestBone.forward.normalized
                    : Vector3.forward;
                refPosW = _cachedSoftBody.chestBone.position;
            }
            else
            {
                outBias = Vector3.forward;
                refPosW = transform.position;
            }

            // Compute smooth filtered stroke stretch bias along plug axis
            float proj = Vector3.Dot((pBase + pAxis * pLen) - refPosW, pAxis);
            if (_hasPrevPlugProj && dt > 1e-4f)
            {
                float vel = (proj - _prevPlugProj) / dt; // meters/sec
                float targetBias = Mathf.Clamp(vel / 0.35f, -1f, 1f);
                float alpha = 1f - Mathf.Exp(-dt / 0.08f);
                _smoothedStrokeBias = Mathf.Lerp(_smoothedStrokeBias, targetBias, alpha);
            }
            else if (!_hasPrevPlugProj)
            {
                _smoothedStrokeBias = 0f;
            }
            _prevPlugProj = proj;
            _hasPrevPlugProj = true;

            plugBaseVec = new Vector4(pBase.x, pBase.y, pBase.z, pLen);
            plugAxisVec = new Vector4(pAxis.x, pAxis.y, pAxis.z, pRad);
            plugPushVec = new Vector4(1f, plugWrapClearanceMeters, plugWrapSkirtMeters, plugAxialStretchMeters);
            plugOutBiasVec = new Vector4(outBias.x, outBias.y, outBias.z, _smoothedStrokeBias);

            LastPlugWrapActive = true;
            LastPlugWrapBase = pBase;
            LastPlugWrapAxis = pAxis;
            LastPlugWrapRadius = pRad;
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
            _jetMpb.SetFloat(PropCumSpreadId, 2.0f);
            _jetMpb.SetVector(PropCumPlugPushId, Vector4.zero);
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
            int idxSpreadCollapse,
            float spread01,
            float shaderSpread,
            float alphaMul,
            Vector4 plugBaseVec,
            Vector4 plugAxisVec,
            Vector4 plugPushVec,
            Vector4 plugOutBiasVec,
            float[] outShapes,
            ref Color outColor)
        {
            Color col = ch.EvaluateColor(t);
            col.a *= Mathf.Clamp01(alphaMul);
            bool vis = spread01 > 0.002f && col.a > 0.002f;
            smr.enabled = vis;
            outColor = col;

            float s0 = ch.EvaluateShape0(t);
            float s1 = ch.EvaluateShape1(t);
            float s2 = ch.EvaluateShape2(t);
            float geomExpand = spread01 > 0.001f ? Mathf.Pow(Mathf.Clamp01(spread01), 0.55f) : 0f;
            float s3 = (1f - geomExpand) * 100f;
            outShapes[0] = s0;
            outShapes[1] = s1;
            outShapes[2] = s2;
            outShapes[3] = s3;

            if (!vis)
                return;

            if (idxSeed >= 0) smr.SetBlendShapeWeight(idxSeed, s0);
            if (idxLess >= 0) smr.SetBlendShapeWeight(idxLess, s1);
            if (idxDrip >= 0) smr.SetBlendShapeWeight(idxDrip, s2);
            if (idxSpreadCollapse >= 0) smr.SetBlendShapeWeight(idxSpreadCollapse, s3);

            mpb.SetColor(PropColorId, col);
            mpb.SetFloat(PropCumSpreadId, shaderSpread);
            mpb.SetVector(PropCumPlugBaseId, plugBaseVec);
            mpb.SetVector(PropCumPlugAxisId, plugAxisVec);
            mpb.SetVector(PropCumPlugPushId, plugPushVec);
            mpb.SetVector(PropCumPlugOutBiasId, plugOutBiasVec);
            smr.SetPropertyBlock(mpb);
        }

        private static void ApplyPoolStaticFade(
            SkinnedMeshRenderer smr,
            MaterialPropertyBlock mpb,
            int idxSeed,
            int idxLess,
            int idxDrip,
            int idxSpreadCollapse,
            float[] shapes,
            float shaderSpread,
            Color col,
            Vector4 plugBaseVec,
            Vector4 plugAxisVec,
            Vector4 plugPushVec,
            Vector4 plugOutBiasVec)
        {
            bool vis = col.a > 0.002f && shaderSpread > 0.002f;
            smr.enabled = vis;
            if (!vis)
                return;

            if (idxSeed >= 0) smr.SetBlendShapeWeight(idxSeed, shapes[0]);
            if (idxLess >= 0) smr.SetBlendShapeWeight(idxLess, shapes[1]);
            if (idxDrip >= 0) smr.SetBlendShapeWeight(idxDrip, shapes[2]);
            if (idxSpreadCollapse >= 0) smr.SetBlendShapeWeight(idxSpreadCollapse, shapes[3]);

            mpb.SetColor(PropColorId, col);
            mpb.SetFloat(PropCumSpreadId, shaderSpread);
            mpb.SetVector(PropCumPlugBaseId, plugBaseVec);
            mpb.SetVector(PropCumPlugAxisId, plugAxisVec);
            mpb.SetVector(PropCumPlugPushId, plugPushVec);
            mpb.SetVector(PropCumPlugOutBiasId, plugOutBiasVec);
            smr.SetPropertyBlock(mpb);
        }

        private void UpdateJetTransformToLivePlugTip()
        {
            if (_jetPivotTransform == null)
                return;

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
                    axisW = (chestFwd * 0.65f + chestUp * 0.76f).normalized;
                    float frontProj = Vector3.Dot(tipW - breastMidW, chestFwd);
                    if (frontProj < 0.08f)
                        tipW = breastMidW + chestFwd * 0.095f + chestUp * 0.01f;
                }
                else
                {
                    axisW = (axisW * 0.85f + chestFwd * 0.22f).normalized;
                }
            }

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
            if (_cachedPlugVisual == null || !_cachedPlugVisual.gameObject.activeInHierarchy)
            {
                _cachedPlugVisual = activeCharRoot != null
                    ? (activeCharRoot.GetComponent<RuntimePlugVisualController>() ?? activeCharRoot.GetComponentInChildren<RuntimePlugVisualController>(true))
                    : null;
                if (_cachedPlugVisual == null)
                    _cachedPlugVisual = FindFirstObjectByType<RuntimePlugVisualController>(FindObjectsInactive.Exclude);
            }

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

            BindPoolRenderer(_poolARenderer, variantSet.poolAMesh, variantSet.poolABoneNames, variantSet.poolARootBoneName, boneMap, targetRoot,
                out _poolAIdxSeed, out _poolAIdxLess, out _poolAIdxDrip, out _poolAIdxSpreadCollapse);
            BindPoolRenderer(_poolBRenderer, variantSet.poolBMesh, variantSet.poolBBoneNames, variantSet.poolBRootBoneName, boneMap, targetRoot,
                out _poolBIdxSeed, out _poolBIdxLess, out _poolBIdxDrip, out _poolBIdxSpreadCollapse);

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
            out int idxDrip,
            out int idxSpreadCollapse)
        {
            idxSeed = -1;
            idxLess = -1;
            idxDrip = -1;
            idxSpreadCollapse = -1;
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
            idxSpreadCollapse = mesh.GetBlendShapeIndex("SpreadCollapse");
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
