using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// OpenXR-native GPZ_Cum ejaculation jet + viscous liquid Particle System runtime controller.
    ///
    /// Execution Order 12680: runs after GPZOpenXRContactBridge (12600) and PlayableVoiceAndCountdownController (12650)
    /// so live plug tip/axis and active character/partner bones are always up to date.
    ///
    /// Viscous Liquid Particle System Architecture (Option 1 — PCVR &amp; Meta Quest 3 friendly):
    ///   - GPZ_Jet: Existing 2.42s pulsating jet spray anchored to live plug tip.
    ///   - GPZ_ViscousBlobs_PS (ParticleSystem, 3D flattened organic droplet mesh):
    ///       Cohesive pool domes, viscous teardrop drip-heads, and fine satellite splatter bound to a prebaked
    ///       16x16 dual-bone-skinned surface patch (zero clipping &amp; zero floating across all 3 Milltina variants
    ///       and Scene 3 Partner front sub-navel abdomen, including live SoftBody breast bounce!).
    ///   - GPZ_ViscousDripTrails_PS (ParticleSystem with Trails module, Local rigid Chest/Hips frame):
    ///       Renders 3D cylindrical-normal wet viscous drip streaks behind sliding drip-heads (zero mid-air lag).
    ///   - GPZ_ViscousStrings_PS (ParticleSystem, 3D pinched viscous filament mesh):
    ///       Dynamic sticky fluid threads stretching between attached cleavage liquid and the live moving plug
    ///       with volume-conserving necking, gravity sag, and smooth snap/re-attach.
    ///   - GPZ_ViscousSplash_PS (ParticleSystem, ballistic arrival droplets):
    ///       Flying micro-droplets synced to the 3 jet pulses bridging the jet stream to the skin impact clusters.
    ///
    /// Scene Rules:
    ///   - Scene 0 (Kneel), Scene 2 (Lap), Scene 4 (Supine): Milltina upper cleavage root &amp; inner breast slopes (3 variants).
    ///   - Scene 1 (Nipple): BOTH Jet and all viscous liquid Particle Systems completely suppressed.
    ///   - Scene 3 (AllFours): Partner supine upward-facing front sub-navel abdomen (Hips/Spine).
    ///   - Scene Switch: Immediately clears Jet and all Particle Systems to None.
    ///   - Re-trigger while liquid is attached: Plays Jet + additive wave of blobs/drips/splashes WITHOUT erasing existing liquid.
    ///   - Clear (VR Right Stick Click / PC R key): Stops Jet and smoothly fades all blobs, trails, and strings over 0.8s -> None.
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

        private enum BlobKind : byte
        {
            Pool = 0,
            DripHead = 1,
            Satellite = 2
        }

        private struct ViscousBlob
        {
            public bool active;
            public BlobKind kind;
            public float u;
            public float v;
            public float velU;
            public float velV;
            public float age;
            public float bloomDur;
            public float baseWidth;
            public float baseLength;
            public float baseHeight;
            public float skinOffset;
            public float yawOffsetDeg;
            public float viscosityDrag;
            public float gravityScale;
            public float meanderPhase;
            public float meanderFreq;
            public float dripBudgetSec;
            public float travelMeters;
            public float opacityMul;
            public uint trailSeed;
            public bool hasTrail;
            public bool hasSmoothedLocal;
            public Vector3 smoothedTrailLocalPos;
            public Vector3 lastWorldPos;
            public Vector3 lastWorldNormal;
        }

        private struct ViscousString
        {
            public bool active;
            public int sourceBlobIndex;
            public float u;
            public float v;
            public float plugAxialFrac;
            public float plugAngleRad;
            public float baseRadius;
            public float maxLen;
            public float age;
            public float maxAge;
        }

        public const int SceneIndexKneel = 0;
        public const int SceneIndexNipple = 1;
        public const int SceneIndexLap = 2;
        public const int SceneIndexAllFours = 3;
        public const int SceneIndexSupine = 4;

        private const int MaxBlobs = 160;
        private const int MaxDripTrails = 18;
        private const int MaxStrings = 8;
        private const int MaxSplashParticles = 40;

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

        [Header("Viscous Liquid Particle Tuning")]
        [Range(0.5f, 2.0f)] [SerializeField] private float liquidScaleMultiplier = 1.0f;
        [Range(0.2f, 2.5f)] [SerializeField] private float dripSpeedMultiplier = 1.0f;
        [SerializeField] private bool enablePlugViscousStrings = true;

        [Header("Plug Anti-Penetration Wrap & Elastic Stretch")]
        [SerializeField] private bool enablePlugWrapStretch = true;
        [Range(0.001f, 0.015f)] [SerializeField] private float plugWrapClearanceMeters = 0.0045f;
        [Range(0.015f, 0.065f)] [SerializeField] private float plugWrapSkirtMeters = 0.038f;
        [Range(0.0f, 0.045f)] [SerializeField] private float plugAxialStretchMeters = 0.024f;
        [Tooltip("Minimum visual plug radius (meters) including glans rim so liquid never clips through the rendered mesh.")]
        [Range(0.014f, 0.035f)] [SerializeField] private float minVisualPlugRadiusMeters = 0.021f;

        private InputAction _clearAction;
        private bool _eventsBound;

        // Decoupled Jet & Viscous Liquid runtime state
        private bool _jetActive;
        private float _jetTimeSec;
        private CumPhase _poolPhase = CumPhase.None;
        private float _poolTimeSec;
        private float _clearFade01 = 1f;

        // Wave pulse scheduler (fires on first trigger AND additively on re-triggers!)
        private bool _waveActive;
        private bool _waveIsAdditive;
        private float _waveTimeSec;
        private int _wavePulsesEmitted;

        // Deterministic PRNG for organic splatter placement & variation
        private uint _rngState = 0x51A7C3D9u;
        private uint _nextTrailSeed = 1000u;

        // Smooth filtered plug stroke bias & velocity
        private bool _hasPrevPlugProj;
        private float _prevPlugProj;
        private float _smoothedStrokeBias;
        private float _plugAxialVelocity;

        // Runtime objects (never mutates Milltina_Base.prefab)
        private GameObject _runtimeRoot;
        private Transform _jetPivotTransform;
        private SkinnedMeshRenderer _jetSkinnedRenderer;

        private ParticleSystem _blobsPs;
        private ParticleSystemRenderer _blobsPsRenderer;
        private ParticleSystem _dripTrailsPs;
        private ParticleSystemRenderer _dripTrailsPsRenderer;
        private Transform _dripTrailsTransform;
        private ParticleSystem _stringsPs;
        private ParticleSystemRenderer _stringsPsRenderer;
        private ParticleSystem _splashPs;
        private ParticleSystemRenderer _splashPsRenderer;

        // Preallocated zero-GC simulation buffers
        private readonly ViscousBlob[] _blobs = new ViscousBlob[MaxBlobs];
        private readonly ViscousString[] _strings = new ViscousString[MaxStrings];
        private readonly ParticleSystem.Particle[] _blobParticleBuf = new ParticleSystem.Particle[MaxBlobs];
        private readonly ParticleSystem.Particle[] _trailParticleBuf = new ParticleSystem.Particle[MaxDripTrails + 8];
        private readonly ParticleSystem.Particle[] _stringParticleBuf = new ParticleSystem.Particle[MaxStrings];
        private int _activeBlobCount;
        private int _activeDripTrailCount;
        private int _activeStringCount;
        private float _meanDripTravelMeters;
        private Vector3 _activeLiquidCenterWorld;

        // Bound character / partner skinned surface patch state
        private Transform _boundCharacterRoot;
        private Transform _boundPoolTargetRoot;
        private MilltinaNoBraBodyShape _boundBodyShape = (MilltinaNoBraBodyShape)(-1);
        private bool _boundToPartner;
        private int _lastObservedSceneIndex = -1;
        private GPZOpenXRContactBridge _cachedGpzBridge;
        private SoftBodyBreastController _cachedSoftBody;
        private RuntimePlugVisualController _cachedPlugVisual;

        private GPZCumAnimationProfile.ViscousSurfacePatch _activePatch;
        private Transform[] _patchBones = Array.Empty<Transform>();
        private Matrix4x4[] _patchBoneMatrices = Array.Empty<Matrix4x4>();
        private Transform _patchPrimaryBone;
        private Vector3[] _skinnedGridPos = Array.Empty<Vector3>();
        private Vector3[] _skinnedGridNrm = Array.Empty<Vector3>();

        private MaterialPropertyBlock _jetMpb;
        private MaterialPropertyBlock _liquidMpb;
        private MaterialPropertyBlock _noWrapMpb;

        private int _jetIdxRetract = -1;
        private int _jetIdxDroop = -1;
        private int _jetIdxTipCut = -1;

        // Cached plug capsule state for current frame
        private bool _framePlugValid;
        private Vector3 _framePlugBase;
        private Vector3 _framePlugAxis = Vector3.forward;
        private float _framePlugLen = 0.14f;
        private float _framePlugRad = 0.021f;
        private Vector3 _framePlugOutBias = Vector3.forward;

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
        public bool PoolVisible => _blobsPsRenderer != null && _blobsPsRenderer.enabled && _activeBlobCount > 0 && LastPoolAlpha > 0.002f;
        public int TriggerCount { get; private set; }
        public int ClearCount { get; private set; }
        public MilltinaNoBraBodyShape ActiveVariantShape => _boundBodyShape;
        public bool IsBoundToPartner => _boundToPartner;
        public int ActiveSceneIndex => ResolveCurrentSceneIndex();
        public Vector3 LastJetWorldPos { get; private set; }
        public Vector3 LastJetWorldForward { get; private set; } = Vector3.forward;
        public float LastJetAlpha { get; private set; }
        public float LastPoolAlpha { get; private set; }
        public int ActiveBlobCount => _activeBlobCount;
        public int ActiveDripTrailCount => _activeDripTrailCount;
        public int ActiveStringCount => _activeStringCount;
        public int ActiveSplashCount => _splashPs != null ? _splashPs.particleCount : 0;
        public float MeanDripTravelMeters => _meanDripTravelMeters;
        public Vector3 ActiveLiquidCenterWorld => _activeLiquidCenterWorld;
        public bool LastPlugWrapActive { get; private set; }
        public Vector3 LastPlugWrapBase { get; private set; }
        public Vector3 LastPlugWrapAxis { get; private set; } = Vector3.forward;
        public float LastPlugWrapRadius { get; private set; }
        public float LastPlugWrapLength => _framePlugLen;
        public bool EnablePlugViscousStrings => enablePlugViscousStrings;
        public SkinnedMeshRenderer JetRenderer => _jetSkinnedRenderer;
        public ParticleSystem BlobsParticleSystem => _blobsPs;
        public ParticleSystemRenderer BlobsParticleRenderer => _blobsPsRenderer;
        public ParticleSystem DripTrailsParticleSystem => _dripTrailsPs;
        public ParticleSystemRenderer DripTrailsParticleRenderer => _dripTrailsPsRenderer;
        public ParticleSystem StringsParticleSystem => _stringsPs;
        public ParticleSystemRenderer StringsParticleRenderer => _stringsPsRenderer;
        public ParticleSystem SplashParticleSystem => _splashPs;
        public ParticleSystemRenderer SplashParticleRenderer => _splashPsRenderer;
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

        public void SetLiquidRenderersEnabledForCapture(bool enabled)
        {
            if (_blobsPsRenderer != null) _blobsPsRenderer.enabled = enabled && _activeBlobCount > 0;
            if (_dripTrailsPsRenderer != null) _dripTrailsPsRenderer.enabled = enabled && _activeDripTrailCount > 0;
            if (_stringsPsRenderer != null) _stringsPsRenderer.enabled = enabled && _activeStringCount > 0;
            if (_splashPsRenderer != null) _splashPsRenderer.enabled = enabled && ActiveSplashCount > 0;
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
            _clearAction.AddBinding("<XRController>{RightHand}/{Primary2DAxisClick}");
            _clearAction.AddBinding("<XRController>{RightHand}/thumbstickClicked");
            _clearAction.AddBinding("<XRController>{RightHand}/primary2DAxisClick");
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
        /// Triggers the 2.42s ejaculation spray (GPZ_Jet) + viscous liquid particle wave.
        /// - If no liquid is attached (None/Clear): starts Exec -> indefinite Stay with 3 progressive arrival waves.
        /// - If liquid is ALREADY attached (Exec/Stay): plays Jet spray AND accumulates additional viscous blobs/drips
        ///   on top without erasing or blinking existing liquid!
        /// - Completely suppressed in Scene 1 (Nipple).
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

            bool alreadyAttached = _poolPhase == CumPhase.Stay || _poolPhase == CumPhase.Exec;
            EnsureBoundToActiveCharacter(forceRebind: !alreadyAttached);

            _jetActive = true;
            _jetTimeSec = 0f;

            if (!alreadyAttached)
            {
                ClearAllParticleState();
                _poolPhase = CumPhase.Exec;
                _poolTimeSec = 0f;
                _clearFade01 = 1f;
                _waveIsAdditive = false;
            }
            else
            {
                _clearFade01 = 1f;
                _waveIsAdditive = true;
            }

            _waveActive = true;
            _waveTimeSec = 0f;
            _wavePulsesEmitted = 0;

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
            _waveActive = false;
            if (_jetSkinnedRenderer != null) _jetSkinnedRenderer.enabled = false;
            LastJetAlpha = 0f;

            if (_poolPhase == CumPhase.Exec || _poolPhase == CumPhase.Stay)
            {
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
        /// Immediately hides GPZ_Jet and clears all viscous liquid Particle Systems to None.
        /// </summary>
        public void ResetImmediate()
        {
            _jetActive = false;
            _jetTimeSec = 0f;
            _poolPhase = CumPhase.None;
            _poolTimeSec = 0f;
            _clearFade01 = 1f;
            _waveActive = false;
            _waveTimeSec = 0f;
            _wavePulsesEmitted = 0;
            _hasPrevPlugProj = false;
            _smoothedStrokeBias = 0f;
            _plugAxialVelocity = 0f;
            LastJetAlpha = 0f;
            LastPoolAlpha = 0f;
            LastPlugWrapActive = false;

            ClearAllParticleState();
            if (_jetSkinnedRenderer != null) _jetSkinnedRenderer.enabled = false;
        }

        public void ResetTelemetryForTest()
        {
            TriggerCount = 0;
            ClearCount = 0;
            _rngState = 0x51A7C3D9u;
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

            EnsureBoundToActiveCharacter(forceRebind: false);

            if (!_jetActive && _poolPhase == CumPhase.None)
            {
                if (_jetSkinnedRenderer != null && _jetSkinnedRenderer.enabled) _jetSkinnedRenderer.enabled = false;
                DisableLiquidRenderers();
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                LastPlugWrapActive = false;
                return;
            }

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);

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

            // 2. Advance additive/initial arrival wave timer
            if (_waveActive)
            {
                _waveTimeSec += safeDt;
                float execDur = Mathf.Max(0.1f, ExecDurationSec);
                if (_waveTimeSec >= execDur + 0.15f && _wavePulsesEmitted >= 3)
                    _waveActive = false;
            }

            // 3. Advance Pool lifecycle (Exec 2.42s -> Stay indefinite -> Clear 0.8s -> None)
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
                    _clearFade01 = 1f - Mathf.SmoothStep(0f, 1f, _poolTimeSec / clearDur);
                }
            }

            ApplyCurrentPhaseVisuals(safeDt);
        }

        private void ApplyCurrentPhaseVisuals(float dt)
        {
            if (profile == null)
                return;

            EnsureRuntimeObjects();
            if (_jetSkinnedRenderer == null || _blobsPs == null || _dripTrailsPs == null || _stringsPs == null || _splashPs == null)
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

            // 2. Update Viscous Liquid Particle Systems
            if (_poolPhase == CumPhase.None || _activePatch == null || !_activePatch.IsValid)
            {
                DisableLiquidRenderers();
                LastPoolAlpha = 0f;
                LastPlugWrapActive = false;
                return;
            }

            // Skin the active 16x16 surface patch once for this frame (Milltina 3 variants or Partner sub-navel)
            UpdateSkinnedSurfaceGrid();

            // Sync rigid unit-scale local frame for ParticleSystem.Trails to Chest / Hips
            if (_patchPrimaryBone != null && _dripTrailsTransform != null)
            {
                _dripTrailsTransform.SetPositionAndRotation(_patchPrimaryBone.position, _patchPrimaryBone.rotation);
                _dripTrailsTransform.localScale = Vector3.one;
            }

            // Compute live plug capsule parameters once per frame
            ComputeLivePlugWrapParams(dt, out Vector4 plugBaseVec, out Vector4 plugAxisVec, out Vector4 plugPushVec, out Vector4 plugOutBiasVec);

            // Spawn choreographed arrival waves aligned to the 3 jet pulses (0.20s, 0.88s, 1.52s)
            if (_waveActive && _poolPhase != CumPhase.Clear)
            {
                if (_wavePulsesEmitted == 0 && _waveTimeSec >= 0.20f)
                {
                    SpawnArrivalPulse(0, _waveIsAdditive);
                    _wavePulsesEmitted = 1;
                }
                if (_wavePulsesEmitted == 1 && _waveTimeSec >= 0.88f)
                {
                    SpawnArrivalPulse(1, _waveIsAdditive);
                    _wavePulsesEmitted = 2;
                }
                if (_wavePulsesEmitted == 2 && _waveTimeSec >= 1.52f)
                {
                    SpawnArrivalPulse(2, _waveIsAdditive);
                    _wavePulsesEmitted = 3;
                }
            }

            float globalAlpha = (_poolPhase == CumPhase.Clear) ? _clearFade01 : 1f;

            // Step surface-conforming viscous blob physics & push to GPZ_ViscousBlobs_PS + GPZ_ViscousDripTrails_PS
            StepViscousBlobsAndTrails(dt, globalAlpha);

            // Step dynamic plug-to-skin viscous threads (GPZ_ViscousStrings_PS)
            StepViscousPlugStrings(dt, globalAlpha);

            // Step ballistic arrival droplets (GPZ_ViscousSplash_PS)
            if (_splashPs.particleCount > 0 && dt > 1e-5f)
                _splashPs.Simulate(dt, false, false, false);
            if (_splashPsRenderer != null)
                _splashPsRenderer.enabled = _splashPs.particleCount > 0 && globalAlpha > 0.004f;

            // Update MaterialPropertyBlocks (plug anti-penetration wrap on blobs & trails)
            _liquidMpb.SetVector(PropCumPlugBaseId, plugBaseVec);
            _liquidMpb.SetVector(PropCumPlugAxisId, plugAxisVec);
            _liquidMpb.SetVector(PropCumPlugPushId, plugPushVec);
            _liquidMpb.SetVector(PropCumPlugOutBiasId, plugOutBiasVec);
            _blobsPsRenderer.SetPropertyBlock(_liquidMpb);
            _dripTrailsPsRenderer.SetPropertyBlock(_liquidMpb);

            _noWrapMpb.SetVector(PropCumPlugPushId, Vector4.zero);
            _stringsPsRenderer.SetPropertyBlock(_noWrapMpb);
            _splashPsRenderer.SetPropertyBlock(_noWrapMpb);

            LastPoolAlpha = _activeBlobCount > 0 ? Mathf.Clamp01(0.92f * globalAlpha) : 0f;
        }

        private void SpawnArrivalPulse(int pulseIndex, bool additive)
        {
            if (_activePatch == null || !_activePatch.IsValid)
                return;

            Vector2 center = _activePatch.impactUvCenter;
            Vector2 spread = _activePatch.impactUvSpread;

            // Compact sub-cluster lobe offsets matching previous GPZ_Pool_A/B footprint
            float lobeBiasU = pulseIndex == 0 ? 0.0f : (pulseIndex == 1 ? -0.048f : 0.050f);
            float lobeBiasV = pulseIndex == 0 ? 0.012f : (pulseIndex == 1 ? -0.018f : -0.010f);
            if (_boundToPartner)
            {
                lobeBiasU *= 0.85f;
                lobeBiasV *= 0.90f;
            }

            // Refined liquid quantity matching previous GPZ_Pool_A/B visual volume (~623px skin / ~2,485px silhouette) using ~1/5-scale droplets
            int poolCount = additive ? (pulseIndex == 0 ? 7 : 6) : (pulseIndex == 0 ? 28 : (pulseIndex == 1 ? 26 : 22));
            int dripCount = additive ? 1 : (pulseIndex == 0 ? 3 : (pulseIndex == 1 ? 3 : 2));
            int satCount = additive ? (pulseIndex < 2 ? 3 : 2) : (pulseIndex == 0 ? 10 : (pulseIndex == 1 ? 10 : 8));

            // 1. Cohesive Pool Core Blobs (~3.5..6.5mm flattened domes = ~1/5 original size, proud enough to clear curved breast skin)
            for (int i = 0; i < poolCount; i++)
            {
                float r = Mathf.Pow(NextRand01(), 0.68f);
                float ang = NextRand01() * Mathf.PI * 2f;
                float u = Mathf.Clamp(center.x + lobeBiasU + Mathf.Cos(ang) * r * spread.x * 0.58f, 0.14f, 0.86f);
                float v = Mathf.Clamp(center.y + lobeBiasV + Mathf.Sin(ang) * r * spread.y * 0.62f, 0.20f, 0.91f);

                float w = Mathf.Lerp(0.0035f, 0.0065f, NextRand01()) * liquidScaleMultiplier;
                float l = w * Mathf.Lerp(0.95f, 1.35f, NextRand01());
                float h = Mathf.Lerp(0.0015f, 0.0028f, NextRand01()) * liquidScaleMultiplier;

                AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.Pool,
                    u = u,
                    v = v,
                    velU = (NextRand01() - 0.5f) * 0.008f,
                    velV = -NextRand01() * 0.008f,
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.22f, 0.38f, NextRand01()),
                    baseWidth = w,
                    baseLength = l,
                    baseHeight = h,
                    skinOffset = 0.0028f + NextRand01() * 0.0007f,
                    yawOffsetDeg = NextRand01() * 360f,
                    viscosityDrag = Mathf.Lerp(13.0f, 19.0f, NextRand01()),
                    gravityScale = Mathf.Lerp(0.015f, 0.040f, NextRand01()),
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = Mathf.Lerp(0.8f, 1.6f, NextRand01()),
                    dripBudgetSec = Mathf.Lerp(1.2f, 2.4f, NextRand01()),
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.90f, 1.0f, NextRand01()),
                    hasTrail = false,
                });
            }

            // 2. Viscous Drip Heads (delicate ~2.0..3.4mm teardrops = ~1/5 original size, paired with slender ParticleSystem.Trails!)
            for (int i = 0; i < dripCount; i++)
            {
                float frac = dripCount > 1 ? (float)i / (dripCount - 1) : 0.5f;
                float spreadU = Mathf.Lerp(-spread.x * 0.52f, spread.x * 0.52f, frac) + (NextRand01() - 0.5f) * 0.04f;
                float u = Mathf.Clamp(center.x + lobeBiasU * 0.6f + spreadU, 0.18f, 0.82f);
                float v = Mathf.Clamp(center.y + lobeBiasV - Mathf.Lerp(0.005f, 0.045f, NextRand01()), 0.25f, 0.89f);

                float w = Mathf.Lerp(0.0020f, 0.0034f, NextRand01()) * liquidScaleMultiplier;
                float h = Mathf.Lerp(0.0013f, 0.0022f, NextRand01()) * liquidScaleMultiplier;
                uint seed = _nextTrailSeed++;

                int slot = AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.DripHead,
                    u = u,
                    v = v,
                    velU = (NextRand01() - 0.5f) * 0.015f,
                    velV = -Mathf.Lerp(0.010f, 0.028f, NextRand01()),
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.16f, 0.28f, NextRand01()),
                    baseWidth = w,
                    baseLength = w * 1.55f,
                    baseHeight = h,
                    skinOffset = 0.0030f,
                    yawOffsetDeg = 0f,
                    viscosityDrag = Mathf.Lerp(4.8f, 7.2f, NextRand01()),
                    gravityScale = Mathf.Lerp(0.11f, 0.20f, NextRand01()) * dripSpeedMultiplier,
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = Mathf.Lerp(1.2f, 2.4f, NextRand01()),
                    dripBudgetSec = Mathf.Lerp(3.0f, 5.8f, NextRand01()),
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.92f, 1.0f, NextRand01()),
                    trailSeed = seed,
                    hasTrail = true,
                });

                if (slot >= 0)
                    EmitDripTrailCarrier(slot);
            }

            // 3. Outer Splatter Satellite Droplets (tiny ~1.3..2.6mm glossy spray micro-drops = ~1/5 original size)
            for (int i = 0; i < satCount; i++)
            {
                float r = Mathf.Lerp(0.45f, 1.10f, NextRand01());
                float ang = NextRand01() * Mathf.PI * 2f;
                float u = Mathf.Clamp(center.x + Mathf.Cos(ang) * r * spread.x * 0.72f, 0.10f, 0.90f);
                float v = Mathf.Clamp(center.y + Mathf.Sin(ang) * r * spread.y * 0.85f, 0.16f, 0.92f);

                float w = Mathf.Lerp(0.0013f, 0.0026f, NextRand01()) * liquidScaleMultiplier;
                float h = Mathf.Lerp(0.0010f, 0.0016f, NextRand01()) * liquidScaleMultiplier;

                AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.Satellite,
                    u = u,
                    v = v,
                    velU = 0f,
                    velV = 0f,
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.10f, 0.22f, NextRand01()),
                    baseWidth = w,
                    baseLength = w * Mathf.Lerp(1.0f, 1.38f, NextRand01()),
                    baseHeight = h,
                    skinOffset = 0.0028f,
                    yawOffsetDeg = NextRand01() * 360f,
                    viscosityDrag = 24.0f,
                    gravityScale = 0.010f,
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = 1.0f,
                    dripBudgetSec = 0.6f,
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.84f, 0.98f, NextRand01()),
                    hasTrail = false,
                });
            }

            // 4. Ballistic Arrival Splash Droplets flying from nozzle/jet toward the target skin
            EmitArrivalSplashBurst(pulseIndex);
        }

        private int AllocateBlob(ViscousBlob blob)
        {
            // Prefer empty slot first
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active)
                {
                    _blobs[i] = blob;
                    return i;
                }
            }

            // If full (after repeated re-triggers), recycle oldest Satellite first, else oldest same-kind
            int bestIdx = -1;
            float bestAge = -1f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (_blobs[i].kind == BlobKind.Satellite && _blobs[i].age > bestAge)
                {
                    bestAge = _blobs[i].age;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0)
            {
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (_blobs[i].kind == blob.kind && _blobs[i].age > bestAge)
                    {
                        bestAge = _blobs[i].age;
                        bestIdx = i;
                    }
                }
            }
            if (bestIdx < 0)
                bestIdx = 0;

            _blobs[bestIdx] = blob;
            return bestIdx;
        }

        private void EmitDripTrailCarrier(int blobIndex)
        {
            if (_dripTrailsPs == null || _dripTrailsTransform == null)
                return;

            // Enforce trail budget cleanly
            if (_dripTrailsPs.particleCount >= MaxDripTrails)
            {
                int oldestSlot = -1;
                float oldestAge = -1f;
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (i != blobIndex && _blobs[i].active && _blobs[i].hasTrail && _blobs[i].age > oldestAge)
                    {
                        oldestAge = _blobs[i].age;
                        oldestSlot = i;
                    }
                }
                if (oldestSlot >= 0)
                    _blobs[oldestSlot].hasTrail = false;
            }

            ref ViscousBlob b = ref _blobs[blobIndex];
            EvaluateSurface(b.u, b.v, out Vector3 pW, out Vector3 nW, out _, out _);
            Vector3 trailWorld = pW + nW * (b.skinOffset + 0.0014f);
            Vector3 localPos = _dripTrailsTransform.InverseTransformPoint(trailWorld);
            b.smoothedTrailLocalPos = localPos;
            b.hasSmoothedLocal = true;
            b.lastWorldPos = pW;
            b.lastWorldNormal = nW;

            var ep = new ParticleSystem.EmitParams
            {
                position = localPos,
                velocity = Vector3.zero,
                startSize = Mathf.Clamp(b.baseWidth * 0.72f, 0.0014f, 0.0026f),
                startLifetime = 100000f,
                startColor = new Color32(250, 248, 246, 232),
                randomSeed = b.trailSeed,
            };
            _dripTrailsPs.Emit(ep, 1);
        }

        private void EmitArrivalSplashBurst(int pulseIndex)
        {
            if (_splashPs == null || _activePatch == null)
                return;

            EvaluateSurface(_activePatch.impactUvCenter.x, _activePatch.impactUvCenter.y, out Vector3 targetW, out Vector3 targetNrm, out _, out _);
            Vector3 originW = LastJetWorldPos.sqrMagnitude > 1e-5f
                ? LastJetWorldPos
                : (targetW + targetNrm * 0.10f);
            Vector3 toTarget = targetW - originW;
            float dist = Mathf.Clamp(toTarget.magnitude, 0.04f, 0.35f);
            Vector3 dir = toTarget.sqrMagnitude > 1e-6f ? toTarget.normalized : (-targetNrm);

            int count = pulseIndex == 0 ? 7 : 5;
            for (int i = 0; i < count; i++)
            {
                Vector3 jitter = new Vector3(
                    (NextRand01() - 0.5f) * 0.11f,
                    (NextRand01() - 0.35f) * 0.11f,
                    (NextRand01() - 0.5f) * 0.11f);
                float flightT = Mathf.Lerp(0.16f, 0.32f, NextRand01());
                Vector3 vel = (dir * (dist / flightT)) + jitter + Vector3.up * (0.5f * 0.65f * 9.81f * flightT * 0.25f);
                float sz = Mathf.Lerp(0.0010f, 0.0022f, NextRand01()) * liquidScaleMultiplier;

                var ep = new ParticleSystem.EmitParams
                {
                    position = originW + dir * (NextRand01() * 0.025f),
                    velocity = vel,
                    startSize3D = new Vector3(sz * 0.72f, sz * 0.72f, sz * 2.1f),
                    startLifetime = flightT * 1.15f,
                    startColor = new Color32(252, 250, 248, 225),
                };
                _splashPs.Emit(ep, 1);
            }
        }

        private void StepViscousBlobsAndTrails(float dt, float globalAlpha)
        {
            int count = 0;
            int dripHeadCount = 0;
            float travelSum = 0f;
            Vector3 centerSum = Vector3.zero;

            bool hasActivePlug = _framePlugValid && enablePlugWrapStretch;
            Vector3 plugAxis = _framePlugAxis;

            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active)
                    continue;

                ref ViscousBlob b = ref _blobs[i];
                b.age += dt;

                EvaluateSurface(b.u, b.v, out Vector3 pW, out Vector3 nW, out Vector3 dPdu, out Vector3 dPdv);

                // Compute surface-tangent gravity & viscous drag
                float lenU = Mathf.Max(0.05f, dPdu.magnitude);
                float lenV = Mathf.Max(0.05f, dPdv.magnitude);
                Vector3 dirU = dPdu / lenU;
                Vector3 dirV = dPdv / lenV;

                if (dt > 1e-5f)
                {
                    float spent01 = Mathf.Clamp01(b.age / Mathf.Max(0.2f, b.dripBudgetSec));
                    float effectiveDrag = Mathf.Lerp(b.viscosityDrag, b.viscosityDrag * 3.6f, spent01 * spent01);
                    float gravDrive = b.gravityScale * (1f - 0.88f * spent01 * spent01);

                    // Project world gravity onto curved skin tangent plane
                    Vector3 gTan = Vector3.down - nW * Vector3.Dot(Vector3.down, nW);
                    // On horizontal supine surfaces (e.g. Partner belly facing +Y), add slight outward dome roll
                    if (gTan.sqrMagnitude < 0.04f && b.kind == BlobKind.DripHead)
                    {
                        float duCenter = b.u - _activePatch.impactUvCenter.x;
                        float dvCenter = b.v - _activePatch.impactUvCenter.y;
                        Vector2 radial = new Vector2(duCenter, dvCenter);
                        if (radial.sqrMagnitude < 1e-4f)
                            radial = new Vector2(Mathf.Cos(b.meanderPhase), Mathf.Sin(b.meanderPhase));
                        else
                            radial.Normalize();
                        gTan += (dirU * radial.x + dirV * radial.y) * 0.28f;
                    }

                    float accU = (Vector3.Dot(gTan, dirU) * gravDrive) / lenU;
                    float accV = (Vector3.Dot(gTan, dirV) * gravDrive) / lenV;

                    // Organic surface-tension meander for dripping streaks
                    if (b.kind == BlobKind.DripHead && spent01 < 0.92f)
                    {
                        float meander = Mathf.Sin(b.age * b.meanderFreq + b.meanderPhase) * 0.035f * (1f - spent01);
                        accU += meander;
                    }

                    // Viscous shear drag from nearby stroking plug
                    if (hasActivePlug && Mathf.Abs(_plugAxialVelocity) > 0.01f)
                    {
                        Vector3 relPlug = pW - _framePlugBase;
                        float tAlong = Mathf.Clamp(Vector3.Dot(relPlug, plugAxis), 0f, _framePlugLen);
                        Vector3 q = _framePlugBase + plugAxis * tAlong;
                        float distPlug = Vector3.Distance(pW, q);
                        float prox = 1f - SmoothStep01(_framePlugRad, _framePlugRad + 0.036f, distPlug);
                        if (prox > 0.02f)
                        {
                            Vector3 shearW = plugAxis * (_plugAxialVelocity * 0.12f * prox);
                            accU += Vector3.Dot(shearW, dirU) / lenU;
                            accV += Vector3.Dot(shearW, dirV) / lenV;
                        }
                    }

                    // Exponential viscous damping integration (unconditionally stable for any dt!)
                    float damp = Mathf.Exp(-effectiveDrag * dt);
                    b.velU = b.velU * damp + accU * dt;
                    b.velV = b.velV * damp + accV * dt;

                    // Stiction threshold: thick fluid stops completely once speed drops very low
                    float speedSq = b.velU * b.velU + b.velV * b.velV;
                    if (spent01 > 0.85f && speedSq < 1e-5f)
                    {
                        b.velU = 0f;
                        b.velV = 0f;
                    }

                    float oldU = b.u;
                    float oldV = b.v;
                    b.u = Mathf.Clamp(b.u + b.velU * dt, 0.06f, 0.94f);
                    b.v = Mathf.Clamp(b.v + b.velV * dt, 0.06f, 0.94f);

                    if (b.u <= 0.061f || b.u >= 0.939f) b.velU *= 0.2f;
                    if (b.v <= 0.061f || b.v >= 0.939f) b.velV *= 0.2f;

                    float stepMeters = Mathf.Sqrt(
                        Mathf.Pow((b.u - oldU) * lenU, 2f) +
                        Mathf.Pow((b.v - oldV) * lenV, 2f));
                    b.travelMeters += stepMeters;

                    EvaluateSurface(b.u, b.v, out pW, out nW, out dPdu, out dPdv);
                }

                b.lastWorldPos = pW;
                b.lastWorldNormal = nW;

                if (b.kind == BlobKind.DripHead)
                {
                    dripHeadCount++;
                    travelSum += b.travelMeters;
                }

                // Update smoothed local trail anchor (low-pass dampens rapid idle SoftBody wobble so trails stay silky)
                if (b.hasTrail && _dripTrailsTransform != null)
                {
                    Vector3 desiredLocal = _dripTrailsTransform.InverseTransformPoint(pW + nW * (b.skinOffset + 0.0014f));
                    if (!b.hasSmoothedLocal)
                    {
                        b.smoothedTrailLocalPos = desiredLocal;
                        b.hasSmoothedLocal = true;
                    }
                    else if (dt > 1e-5f)
                    {
                        float speedUV = Mathf.Sqrt(b.velU * b.velU + b.velV * b.velV);
                        // Only advance trail anchor while actively dripping (prevents idle bounce zigzag!)
                        float followRate = speedUV > 0.003f ? 14.0f : 1.5f;
                        float a = 1f - Mathf.Exp(-followRate * dt);
                        b.smoothedTrailLocalPos = Vector3.Lerp(b.smoothedTrailLocalPos, desiredLocal, a);
                    }
                }

                // Compute smooth bloom-in scale & teardrop velocity elongation
                float bloomT = Mathf.Clamp01(b.age / Mathf.Max(0.05f, b.bloomDur));
                float bloomEase = 1f - Mathf.Pow(1f - bloomT, 3f);
                float scaleFactor = Mathf.Lerp(0.20f, 1.0f, bloomEase);
                float alphaIn = Mathf.Clamp01(b.age / 0.14f);

                Vector3 worldPos = pW + nW * b.skinOffset;
                centerSum += worldPos;

                // Determine tangent flow direction (+Z of GPZ_ViscousDroplet mesh) with local +Y = outward skin normal!
                Vector3 flowDirW = dirU * b.velU * lenU + dirV * b.velV * lenV;
                float flowSpeed = flowDirW.magnitude;
                if (b.kind == BlobKind.DripHead && flowSpeed > 0.0008f)
                {
                    flowDirW /= flowSpeed;
                }
                else if (b.kind == BlobKind.DripHead)
                {
                    Vector3 downTan = Vector3.down - nW * Vector3.Dot(Vector3.down, nW);
                    flowDirW = downTan.sqrMagnitude > 1e-4f ? downTan.normalized : (-dirV);
                }
                else
                {
                    // Resting pools/satellites rotate organically around the skin normal
                    Quaternion spin = Quaternion.AngleAxis(b.yawOffsetDeg, nW);
                    Vector3 refTan = dirV.sqrMagnitude > 1e-4f ? dirV : Vector3.up;
                    refTan = (refTan - nW * Vector3.Dot(refTan, nW));
                    if (refTan.sqrMagnitude < 1e-4f) refTan = Vector3.Cross(nW, Vector3.right);
                    flowDirW = (spin * refTan.normalized).normalized;
                }

                // Orthonormal orientation: +Y = outward skin normal, +Z = flow direction
                flowDirW = flowDirW - nW * Vector3.Dot(flowDirW, nW);
                if (flowDirW.sqrMagnitude < 1e-6f)
                {
                    Vector3 fallback = Mathf.Abs(Vector3.Dot(nW, Vector3.up)) < 0.9f ? Vector3.up : Vector3.right;
                    flowDirW = Vector3.Cross(fallback, nW);
                }
                flowDirW.Normalize();
                Quaternion rotW = Quaternion.LookRotation(flowDirW, nW);

                float stretchZ = b.kind == BlobKind.DripHead ? (1f + Mathf.Clamp(flowSpeed * 12f, 0f, 0.55f)) : 1f;
                Vector3 size3D = new Vector3(
                    b.baseWidth * scaleFactor,
                    b.baseHeight * Mathf.Lerp(0.45f, 1.0f, bloomEase),
                    b.baseLength * scaleFactor * stretchZ);

                byte alphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(242f * b.opacityMul * alphaIn * globalAlpha), 0, 255);
                _blobParticleBuf[count++] = new ParticleSystem.Particle
                {
                    position = worldPos,
                    velocity = Vector3.zero,
                    rotation3D = rotW.eulerAngles,
                    startSize3D = size3D,
                    startColor = new Color32(250, 248, 246, alphaByte),
                    remainingLifetime = 99990f,
                    startLifetime = 100000f,
                    randomSeed = (uint)(i + 1),
                };
            }

            _activeBlobCount = count;
            _meanDripTravelMeters = dripHeadCount > 0 ? (travelSum / dripHeadCount) : 0f;
            if (count > 0)
                _activeLiquidCenterWorld = centerSum / count;

            _blobsPs.SetParticles(_blobParticleBuf, count);
            _blobsPsRenderer.enabled = count > 0 && globalAlpha > 0.004f;

            // Sync native ParticleSystem.Trails carrier particles (Chest/Hips local space)
            UpdateDripTrailsParticleSystem(dt, globalAlpha);
        }

        private void UpdateDripTrailsParticleSystem(float dt, float globalAlpha)
        {
            if (_dripTrailsPs == null || _dripTrailsPsRenderer == null)
                return;

            int n = _dripTrailsPs.GetParticles(_trailParticleBuf);
            int liveTrails = 0;
            byte trailAlphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(228f * globalAlpha), 0, 255);

            for (int i = 0; i < n; i++)
            {
                uint seed = _trailParticleBuf[i].randomSeed;
                int ownerIdx = -1;
                for (int b = 0; b < MaxBlobs; b++)
                {
                    if (_blobs[b].active && _blobs[b].hasTrail && _blobs[b].trailSeed == seed)
                    {
                        ownerIdx = b;
                        break;
                    }
                }

                if (ownerIdx < 0)
                {
                    _trailParticleBuf[i].remainingLifetime = 0f;
                    continue;
                }

                ref ViscousBlob owner = ref _blobs[ownerIdx];
                Vector3 targetLocal = owner.smoothedTrailLocalPos;
                if (dt > 1e-4f)
                {
                    Vector3 delta = targetLocal - _trailParticleBuf[i].position;
                    // Clamp max teleport jump so single-frame posture jumps never create wild air streaks
                    float dMag = delta.magnitude;
                    if (dMag > 0.045f)
                    {
                        _trailParticleBuf[i].position = targetLocal;
                        _trailParticleBuf[i].velocity = Vector3.zero;
                    }
                    else
                    {
                        _trailParticleBuf[i].velocity = delta / dt;
                    }
                }
                else
                {
                    _trailParticleBuf[i].position = targetLocal;
                    _trailParticleBuf[i].velocity = Vector3.zero;
                }

                _trailParticleBuf[i].startColor = new Color32(250, 248, 246, trailAlphaByte);
                _trailParticleBuf[i].remainingLifetime = 99990f;
                liveTrails++;
            }

            _dripTrailsPs.SetParticles(_trailParticleBuf, n);
            if (n > 0 && dt > 1e-5f)
                _dripTrailsPs.Simulate(dt, false, false, false);

            _activeDripTrailCount = liveTrails;
            _dripTrailsPsRenderer.enabled = liveTrails > 0 && globalAlpha > 0.004f;
        }

        private void StepViscousPlugStrings(float dt, float globalAlpha)
        {
            if (_stringsPs == null || _stringsPsRenderer == null)
                return;

            if (!enablePlugViscousStrings || !_framePlugValid || _activeBlobCount == 0 || globalAlpha <= 0.004f)
            {
                _activeStringCount = 0;
                _stringsPs.SetParticles(_stringParticleBuf, 0);
                _stringsPsRenderer.enabled = false;
                return;
            }

            Vector3 pBase = _framePlugBase;
            Vector3 pAxis = _framePlugAxis;
            float pLen = _framePlugLen;
            float pRad = _framePlugRad;

            // Build stable orthonormal basis around plug axis
            Vector3 plugOut = _framePlugOutBias - pAxis * Vector3.Dot(_framePlugOutBias, pAxis);
            if (plugOut.sqrMagnitude < 1e-5f)
                plugOut = Vector3.Cross(pAxis, Mathf.Abs(pAxis.y) < 0.9f ? Vector3.up : Vector3.right);
            plugOut.Normalize();
            Vector3 plugSide = Vector3.Cross(pAxis, plugOut).normalized;

            int activeCount = 0;

            // 1. Update existing active strands
            for (int s = 0; s < MaxStrings; s++)
            {
                if (!_strings[s].active)
                    continue;

                ref ViscousString st = ref _strings[s];
                st.age += dt;
                if (st.age > st.maxAge)
                {
                    st.active = false;
                    continue;
                }

                EvaluateSurface(st.u, st.v, out Vector3 skinW, out Vector3 skinNrm, out _, out _);
                Vector3 aW = skinW + skinNrm * 0.0024f;

                float tAlong = Mathf.Clamp(st.plugAxialFrac * pLen, 0.010f, Mathf.Max(0.015f, pLen - 0.006f));
                Vector3 radDir = plugOut * Mathf.Cos(st.plugAngleRad) + plugSide * Mathf.Sin(st.plugAngleRad);
                Vector3 bW = pBase + pAxis * tAlong + radDir * (pRad + 0.0012f);

                Vector3 delta = bW - aW;
                float len = delta.magnitude;
                if (len < 0.006f || len > st.maxLen)
                {
                    st.active = false;
                    continue;
                }

                // Volume-conserving viscous necking & smooth thinning fade near snap distance
                float neckFactor = Mathf.Clamp(Mathf.Sqrt(0.018f / Mathf.Max(0.008f, len)), 0.34f, 1.35f);
                float diameter = st.baseRadius * 2f * neckFactor;
                float fadeIn = Mathf.Clamp01(st.age / 0.16f);
                float stretchFade = 1f - SmoothStep01(st.maxLen * 0.65f, st.maxLen, len);
                float ageFade = 1f - SmoothStep01(st.maxAge * 0.80f, st.maxAge, st.age);
                byte alphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(224f * fadeIn * stretchFade * ageFade * globalAlpha), 0, 255);
                if (alphaByte < 4)
                    continue;

                Vector3 dir = delta / len;
                Vector3 upRef = Vector3.up;
                if (Mathf.Abs(Vector3.Dot(dir, upRef)) > 0.94f)
                    upRef = plugOut;
                Quaternion rotW = Quaternion.LookRotation(dir, upRef);

                _stringParticleBuf[activeCount++] = new ParticleSystem.Particle
                {
                    position = 0.5f * (aW + bW),
                    velocity = Vector3.zero,
                    rotation3D = rotW.eulerAngles,
                    startSize3D = new Vector3(diameter, diameter, len),
                    startColor = new Color32(252, 250, 248, alphaByte),
                    remainingLifetime = 99990f,
                    startLifetime = 100000f,
                    randomSeed = (uint)(5000 + s),
                };
            }

            // 2. Spawn new delicate sticky strands (up to 6 fine glistening threads) between nearby liquid blobs and live plug
            if (_poolPhase != CumPhase.Clear && activeCount < MaxStrings)
            {
                for (int i = 0; i < MaxBlobs && activeCount < MaxStrings; i++)
                {
                    if (!_blobs[i].active || _blobs[i].kind == BlobKind.Satellite)
                        continue;

                    Vector3 bw = _blobs[i].lastWorldPos;

                    // Keep strands gracefully fanned out across the compact cleavage cluster
                    bool tooClose = false;
                    for (int s = 0; s < MaxStrings; s++)
                    {
                        if (!_strings[s].active) continue;
                        if (_strings[s].sourceBlobIndex == i)
                        {
                            tooClose = true;
                            break;
                        }
                        float du = _strings[s].u - _blobs[i].u;
                        float dv = _strings[s].v - _blobs[i].v;
                        if (du * du + dv * dv < 0.0018f)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (tooClose)
                        continue;

                    Vector3 rel = bw - pBase;
                    float tAlong = Vector3.Dot(rel, pAxis);
                    if (tAlong < -0.015f || tAlong > pLen + 0.035f)
                        continue;

                    float clampedT = Mathf.Clamp(tAlong, 0.010f, Mathf.Max(0.016f, pLen - 0.004f));
                    Vector3 q = pBase + pAxis * clampedT;
                    Vector3 radial = bw - q;
                    float dist = radial.magnitude;
                    // Attach when blob sits beside, over, or right above the plug tip (2mm..58mm from shaft surface)
                    float surfDist = dist - pRad;
                    if (surfDist < 0.002f || surfDist > 0.058f)
                        continue;

                    int freeSlot = -1;
                    for (int s = 0; s < MaxStrings; s++)
                    {
                        if (!_strings[s].active) { freeSlot = s; break; }
                    }
                    if (freeSlot < 0)
                        break;

                    float ang = Mathf.Atan2(Vector3.Dot(radial, plugSide), Mathf.Max(0.001f, Vector3.Dot(radial, plugOut)));
                    ang = Mathf.Clamp(ang, -1.42f, 1.42f); // Anchor onto visible front & side hemisphere of plug shaft

                    float baseR = Mathf.Lerp(0.00065f, 0.00115f, NextRand01()) * liquidScaleMultiplier;
                    float maxL = Mathf.Lerp(0.062f, 0.090f, NextRand01());
                    Vector3 bW = pBase + pAxis * clampedT + (plugOut * Mathf.Cos(ang) + plugSide * Mathf.Sin(ang)) * (pRad + 0.0012f);
                    Vector3 aW = bw + _blobs[i].lastWorldNormal * 0.0022f;
                    Vector3 dNew = bW - aW;
                    float lNew = dNew.magnitude;
                    if (lNew >= 0.006f && lNew <= maxL)
                    {
                        _strings[freeSlot] = new ViscousString
                        {
                            active = true,
                            sourceBlobIndex = i,
                            u = _blobs[i].u,
                            v = _blobs[i].v,
                            plugAxialFrac = clampedT / Mathf.Max(0.02f, pLen),
                            plugAngleRad = ang,
                            baseRadius = baseR,
                            maxLen = maxL,
                            age = 0.08f,
                            maxAge = Mathf.Lerp(12.0f, 28.0f, NextRand01()),
                        };
                        Vector3 dirNew = dNew / lNew;
                        Vector3 upRef = Mathf.Abs(Vector3.Dot(dirNew, Vector3.up)) > 0.94f ? plugOut : Vector3.up;
                        float neck = Mathf.Clamp(Mathf.Sqrt(0.018f / Mathf.Max(0.008f, lNew)), 0.34f, 1.35f);
                        float diam = baseR * 2f * neck;
                        _stringParticleBuf[activeCount++] = new ParticleSystem.Particle
                        {
                            position = 0.5f * (aW + bW),
                            velocity = Vector3.zero,
                            rotation3D = Quaternion.LookRotation(dirNew, upRef).eulerAngles,
                            startSize3D = new Vector3(diam, diam, lNew),
                            startColor = new Color32(252, 250, 248, (byte)Mathf.RoundToInt(185f * globalAlpha)),
                            remainingLifetime = 99990f,
                            startLifetime = 100000f,
                            randomSeed = (uint)(5000 + freeSlot),
                        };
                    }
                }
            }

            _activeStringCount = activeCount;
            _stringsPs.SetParticles(_stringParticleBuf, activeCount);
            _stringsPsRenderer.enabled = activeCount > 0 && globalAlpha > 0.004f;
        }

        private void UpdateSkinnedSurfaceGrid()
        {
            var patch = _activePatch;
            int n = patch.gridU * patch.gridV;
            if (_skinnedGridPos.Length != n)
            {
                _skinnedGridPos = new Vector3[n];
                _skinnedGridNrm = new Vector3[n];
            }

            int bCount = _patchBones.Length;
            if (_patchBoneMatrices.Length != bCount)
                _patchBoneMatrices = new Matrix4x4[bCount];

            for (int b = 0; b < bCount; b++)
            {
                Transform bt = _patchBones[b];
                _patchBoneMatrices[b] = bt != null ? bt.localToWorldMatrix : Matrix4x4.identity;
            }

            for (int i = 0; i < n; i++)
            {
                int i0 = patch.bone0[i];
                int i1 = patch.bone1[i];
                float w0 = patch.weight0[i];
                float w1 = patch.weight1[i];
                Matrix4x4 m0 = (i0 >= 0 && i0 < bCount) ? _patchBoneMatrices[i0] : Matrix4x4.identity;
                Matrix4x4 m1 = (i1 >= 0 && i1 < bCount) ? _patchBoneMatrices[i1] : m0;

                Vector3 p = m0.MultiplyPoint3x4(patch.localPos0[i]) * w0;
                Vector3 nr = m0.MultiplyVector(patch.localNrm0[i]) * w0;
                if (w1 > 1e-4f)
                {
                    p += m1.MultiplyPoint3x4(patch.localPos1[i]) * w1;
                    nr += m1.MultiplyVector(patch.localNrm1[i]) * w1;
                }
                _skinnedGridPos[i] = p;
                _skinnedGridNrm[i] = nr.sqrMagnitude > 1e-8f ? nr.normalized : Vector3.forward;
            }
        }

        private void EvaluateSurface(float u, float v, out Vector3 posW, out Vector3 nrmW, out Vector3 dPduW, out Vector3 dPdvW)
        {
            var patch = _activePatch;
            int gu = patch.gridU;
            int gv = patch.gridV;

            float fu = Mathf.Clamp01(u) * (gu - 1);
            float fv = Mathf.Clamp01(v) * (gv - 1);
            int x0 = Mathf.Clamp((int)fu, 0, gu - 2);
            int y0 = Mathf.Clamp((int)fv, 0, gv - 2);
            int x1 = x0 + 1;
            int y1 = y0 + 1;
            float tx = fu - x0;
            float ty = fv - y0;

            int idx00 = y0 * gu + x0;
            int idx10 = y0 * gu + x1;
            int idx01 = y1 * gu + x0;
            int idx11 = y1 * gu + x1;

            Vector3 p00 = _skinnedGridPos[idx00];
            Vector3 p10 = _skinnedGridPos[idx10];
            Vector3 p01 = _skinnedGridPos[idx01];
            Vector3 p11 = _skinnedGridPos[idx11];

            Vector3 p0 = Vector3.Lerp(p00, p10, tx);
            Vector3 p1 = Vector3.Lerp(p01, p11, tx);
            posW = Vector3.Lerp(p0, p1, ty);

            Vector3 n0 = Vector3.Lerp(_skinnedGridNrm[idx00], _skinnedGridNrm[idx10], tx);
            Vector3 n1 = Vector3.Lerp(_skinnedGridNrm[idx01], _skinnedGridNrm[idx11], tx);
            Vector3 nMix = Vector3.Lerp(n0, n1, ty);
            nrmW = nMix.sqrMagnitude > 1e-8f ? nMix.normalized : Vector3.forward;

            dPduW = Vector3.Lerp(p10 - p00, p11 - p01, ty) * (gu - 1);
            dPdvW = Vector3.Lerp(p01 - p00, p11 - p10, tx) * (gv - 1);
        }

        private void ClearAllParticleState()
        {
            for (int i = 0; i < MaxBlobs; i++) _blobs[i].active = false;
            for (int i = 0; i < MaxStrings; i++) _strings[i].active = false;
            _activeBlobCount = 0;
            _activeDripTrailCount = 0;
            _activeStringCount = 0;
            _meanDripTravelMeters = 0f;

            if (_blobsPs != null) { _blobsPs.Clear(true); _blobsPs.Play(false); _blobsPs.Pause(false); }
            if (_dripTrailsPs != null) { _dripTrailsPs.Clear(true); _dripTrailsPs.Play(false); _dripTrailsPs.Pause(false); }
            if (_stringsPs != null) { _stringsPs.Clear(true); _stringsPs.Play(false); _stringsPs.Pause(false); }
            if (_splashPs != null) { _splashPs.Clear(true); _splashPs.Play(false); _splashPs.Pause(false); }
            DisableLiquidRenderers();
        }

        private void DisableLiquidRenderers()
        {
            if (_blobsPsRenderer != null) _blobsPsRenderer.enabled = false;
            if (_dripTrailsPsRenderer != null) _dripTrailsPsRenderer.enabled = false;
            if (_stringsPsRenderer != null) _stringsPsRenderer.enabled = false;
            if (_splashPsRenderer != null) _splashPsRenderer.enabled = false;
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge0, edge1, x));
        }

        private float NextRand01()
        {
            // Fast deterministic xorshift32
            uint x = _rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rngState = x != 0u ? x : 0x51A7C3D9u;
            return (_rngState & 0x00FFFFFFu) / 16777216f;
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
            _framePlugValid = false;
            _plugAxialVelocity = 0f;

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
                    pBase = _cachedPlugVisual.LastVisualBaseWorld;
                    Vector3 pTip = _cachedPlugVisual.LastVisualTipWorld;
                    Vector3 seg = pTip - pBase;
                    pLen = seg.magnitude + 0.004f;
                    pAxis = seg.normalized;
                }
                else if (hasLiveVisual)
                {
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

            Vector3 outBias;
            Vector3 refPosW;
            if (_boundToPartner)
            {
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

            float proj = Vector3.Dot((pBase + pAxis * pLen) - refPosW, pAxis);
            if (_hasPrevPlugProj && dt > 1e-4f)
            {
                float vel = (proj - _prevPlugProj) / dt;
                _plugAxialVelocity = Mathf.Clamp(vel, -1.2f, 1.2f);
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

            _framePlugValid = true;
            _framePlugBase = pBase;
            _framePlugAxis = pAxis;
            _framePlugLen = pLen;
            _framePlugRad = pRad;
            _framePlugOutBias = outBias;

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
            bool wantPartner = sceneIdx == SceneIndexAllFours && profile != null && profile.HasPartnerSurfacePatch;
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
                _activePatch != null &&
                _patchBones.Length > 0)
            {
                return;
            }

            bool variantChangedWhileActive = _activePatch != null && _activeBlobCount > 0 && _boundBodyShape != activeShape;

            EnsureRuntimeObjects();
            if (targetRoot == null || profile == null)
                return;

            GPZCumAnimationProfile.ViscousSurfacePatch patch = usePartner
                ? profile.partnerSubNavelSurfacePatch
                : profile.FindVariantSurfacePatch(activeShape);
            if (patch == null || !patch.IsValid)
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

            Transform[] resolvedBones = new Transform[patch.boneNames.Length];
            for (int i = 0; i < resolvedBones.Length; i++)
            {
                string bn = patch.boneNames[i];
                resolvedBones[i] = (!string.IsNullOrEmpty(bn) && boneMap.TryGetValue(bn, out Transform bt)) ? bt : targetRoot;
            }

            Transform primaryBone = targetRoot;
            if (!string.IsNullOrEmpty(patch.primaryBoneName) && boneMap.TryGetValue(patch.primaryBoneName, out Transform pb))
                primaryBone = pb;
            else if (resolvedBones.Length > 0 && resolvedBones[0] != null)
                primaryBone = resolvedBones[0];

            _activePatch = patch;
            _patchBones = resolvedBones;
            _patchPrimaryBone = primaryBone;
            _boundCharacterRoot = activeCharRoot;
            _boundPoolTargetRoot = targetRoot;
            _boundToPartner = usePartner;
            _boundBodyShape = activeShape;

            // If body variant changed live while droplets are attached, re-anchor drip trail particles cleanly onto resized skin
            if (variantChangedWhileActive && _dripTrailsPs != null)
            {
                UpdateSkinnedSurfaceGrid();
                if (_patchPrimaryBone != null && _dripTrailsTransform != null)
                {
                    _dripTrailsTransform.SetPositionAndRotation(_patchPrimaryBone.position, _patchPrimaryBone.rotation);
                    _dripTrailsTransform.localScale = Vector3.one;
                }
                _dripTrailsPs.Clear(true);
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (_blobs[i].active && _blobs[i].hasTrail)
                    {
                        _blobs[i].hasSmoothedLocal = false;
                        EmitDripTrailCarrier(i);
                    }
                }
            }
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

        private void EnsureRuntimeObjects()
        {
            if (_jetMpb == null) _jetMpb = new MaterialPropertyBlock();
            if (_liquidMpb == null) _liquidMpb = new MaterialPropertyBlock();
            if (_noWrapMpb == null) _noWrapMpb = new MaterialPropertyBlock();

            if (_runtimeRoot != null)
                return;

            _runtimeRoot = new GameObject("GPZ_CumEffectRuntime");
            _runtimeRoot.hideFlags = HideFlags.DontSave;
            _runtimeRoot.transform.SetParent(transform, false);
            _runtimeRoot.transform.localPosition = Vector3.zero;
            _runtimeRoot.transform.localRotation = Quaternion.identity;
            _runtimeRoot.transform.localScale = Vector3.one;

            // 1. GPZ_Jet (unchanged plug-tip pulsating jet stream)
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

            // 2. GPZ_ViscousBlobs_PS (3D flattened organic droplet/pool domes driven via SetParticles)
            var blobsGo = new GameObject("GPZ_ViscousBlobs_PS");
            blobsGo.transform.SetParent(_runtimeRoot.transform, false);
            _blobsPs = blobsGo.AddComponent<ParticleSystem>();
            ConfigureManualMeshParticleSystem(
                _blobsPs,
                MaxBlobs,
                ParticleSystemSimulationSpace.World,
                ParticleSystemRenderSpace.World,
                profile != null ? profile.viscousDropletMesh : null,
                profile != null ? profile.particleLiquidMaterial : null,
                out _blobsPsRenderer);

            // 3. GPZ_ViscousDripTrails_PS (Native ParticleSystem.Trails tubular wet streaks in rigid Chest/Hips Local space)
            var trailsGo = new GameObject("GPZ_ViscousDripTrails_PS");
            trailsGo.transform.SetParent(_runtimeRoot.transform, false);
            _dripTrailsTransform = trailsGo.transform;
            _dripTrailsPs = trailsGo.AddComponent<ParticleSystem>();
            ConfigureDripTrailsParticleSystem(_dripTrailsPs, profile != null ? profile.particleTrailMaterial : null, out _dripTrailsPsRenderer);

            // 4. GPZ_ViscousStrings_PS (Dynamic 3D pinched viscous plug-to-skin threads)
            var stringsGo = new GameObject("GPZ_ViscousStrings_PS");
            stringsGo.transform.SetParent(_runtimeRoot.transform, false);
            _stringsPs = stringsGo.AddComponent<ParticleSystem>();
            ConfigureManualMeshParticleSystem(
                _stringsPs,
                MaxStrings,
                ParticleSystemSimulationSpace.World,
                ParticleSystemRenderSpace.World,
                profile != null ? profile.viscousStrandMesh : null,
                profile != null ? profile.particleLiquidMaterial : null,
                out _stringsPsRenderer);

            // 5. GPZ_ViscousSplash_PS (Ballistic spray droplets during Exec pulses)
            var splashGo = new GameObject("GPZ_ViscousSplash_PS");
            splashGo.transform.SetParent(_runtimeRoot.transform, false);
            _splashPs = splashGo.AddComponent<ParticleSystem>();
            ConfigureSplashParticleSystem(
                _splashPs,
                profile != null ? profile.viscousDropletMesh : null,
                profile != null ? profile.particleLiquidMaterial : null,
                out _splashPsRenderer);
        }

        private static void ConfigureManualMeshParticleSystem(
            ParticleSystem ps,
            int maxParticles,
            ParticleSystemSimulationSpace simSpace,
            ParticleSystemRenderSpace alignment,
            Mesh mesh,
            Material material,
            out ParticleSystemRenderer psr)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1000f;
            main.startLifetime = 100000f;
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.startRotation3D = true;
            main.simulationSpace = simSpace;
            main.maxParticles = maxParticles;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = mesh;
            psr.alignment = alignment;
            psr.sharedMaterial = material;
            psr.enableGPUInstancing = true;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enabled = false;

            ps.Play(false);
            ps.Pause(false);
        }

        private static void ConfigureDripTrailsParticleSystem(
            ParticleSystem ps,
            Material trailMaterial,
            out ParticleSystemRenderer psr)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1000f;
            main.startLifetime = 100000f;
            main.startSpeed = 0f;
            main.startSize = 0.0020f;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = MaxDripTrails + 8;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var trails = ps.trails;
            trails.enabled = true;
            trails.mode = ParticleSystemTrailMode.PerParticle;
            trails.ratio = 1.0f;
            trails.lifetime = new ParticleSystem.MinMaxCurve(1.0f);
            trails.minVertexDistance = 0.0015f;
            trails.worldSpace = false;
            trails.dieWithParticles = true;
            trails.textureMode = ParticleSystemTrailTextureMode.Stretch;
            trails.sizeAffectsWidth = true;
            trails.sizeAffectsLifetime = false;
            trails.inheritParticleColor = true;
            var widthCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.36f),
                new Keyframe(0.25f, 0.68f),
                new Keyframe(0.75f, 0.88f),
                new Keyframe(1.0f, 1.00f));
            trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1.0f, widthCurve);

            psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.None;
            psr.trailMaterial = trailMaterial;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enabled = false;

            ps.Play(false);
            ps.Pause(false);
        }

        private static void ConfigureSplashParticleSystem(
            ParticleSystem ps,
            Mesh mesh,
            Material material,
            out ParticleSystemRenderer psr)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 10f;
            main.startLifetime = 0.35f;
            main.startSpeed = 0f;
            main.startSize3D = true;
            main.gravityModifier = 0.65f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = MaxSplashParticles;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.90f, 0.65f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.renderMode = ParticleSystemRenderMode.Mesh;
            psr.mesh = mesh;
            psr.alignment = ParticleSystemRenderSpace.Velocity;
            psr.sharedMaterial = material;
            psr.enableGPUInstancing = true;
            psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enabled = false;

            ps.Play(false);
            ps.Pause(false);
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
            _blobsPs = null;
            _blobsPsRenderer = null;
            _dripTrailsPs = null;
            _dripTrailsPsRenderer = null;
            _dripTrailsTransform = null;
            _stringsPs = null;
            _stringsPsRenderer = null;
            _splashPs = null;
            _splashPsRenderer = null;
            _boundCharacterRoot = null;
            _boundPoolTargetRoot = null;
            _boundToPartner = false;
            _activePatch = null;
            _patchBones = Array.Empty<Transform>();
            _patchPrimaryBone = null;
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
