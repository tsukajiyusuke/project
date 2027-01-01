using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// OpenXR-native 100% Particle-System viscous liquid ejaculation jet + strict cleavage &amp; plug attachment controller.
    ///
    /// Execution Order 12680: runs after GPZOpenXRContactBridge (12600), RuntimePlugVisualController (12650),
    /// and PlayableVoiceAndCountdownController (12650) so all Milltina breast bones and live bent plug shaft bones
    /// are finalized for the frame.
    ///
    /// Unified Pure-Liquid Particle System Architecture (ZERO static jet/pool FBX meshes!):
    ///   1. GPZ_ViscousJet_PS (ParticleSystem, 3D 360-deg teardrop slugs) + GPZ_ViscousJetTrail_PS (ParticleSystem.Trails):
    ///        Fires 3 pulsating parabolic liquid spurts (2.42s) directly from the live plug tip nozzle.
    ///        Each flying liquid slug pulls a smooth 3D-tubular liquid stream tail behind it along a real gravity arc
    ///        and converts IMMEDIATELY on impact (tau >= 1.0) into attached viscous droplets at that exact skin/plug point!
    ///   2. GPZ_ViscousBlobs_PS (ParticleSystem, 3D flattened 1/5-scale organic domes, high density):
    ///        Every attached droplet is strictly born from an impacting jet packet and bound to exact 4-bone-skinned surfaces:
    ///          - SurfaceSlot.LeftCleavageOrPartner: Milltina Left Breast inner cleavage wall (exact 4-bone Breast_L skin)
    ///            — or Partner front sub-navel abdomen in Scene 3 (AllFours).
    ///          - SurfaceSlot.RightCleavage: Milltina Right Breast inner cleavage wall (exact 4-bone Breast_R skin).
    ///          - SurfaceSlot.LivePlug: Live plug upper shaft &amp; glans mesh (exact 4-bone GST_HBC.001..005 skin,
    ///            or fallback live capsule; completely suppressed if the plug is hidden).
    ///   3. Three Bone-Locked ParticleSystem.Trails renderers (LeftBreast / RightBreast / LivePlug):
    ///        Each drip trail system runs in a rigid unit-scale local frame synced 1-to-1 to Breast_L, Breast_R,
    ///        or GST_HBC.003 so wet drip streaks NEVER detach into empty air during breast bounce or plug strokes.
    ///
    /// Scene Rules:
    ///   - Scene 0 (Kneel), Scene 2 (Lap), Scene 4 (Supine): Liquid jet from plug tip -> lands strictly on Milltina L/R cleavage + Live Plug.
    ///   - Scene 1 (Nipple): BOTH liquid jet and attached liquid completely suppressed.
    ///   - Scene 3 (AllFours): Liquid jet -> lands strictly on Partner upward-facing front sub-navel skin + Live Plug.
    ///   - Scene Switch: Immediately clears all flying &amp; attached Particle Systems to None.
    ///   - Re-trigger while liquid is attached: Fires fresh 3-pulse liquid jet that additively deposits more liquid without erasing existing liquid.
    ///   - Clear (VR Right Stick Click / PC R key): Stops jet immediately and smoothly fades all attached droplets &amp; trails over 0.8s -> None.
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
            MicroDrop = 2
        }

        private enum SurfaceSlot : byte
        {
            LeftCleavageOrPartner = 0,
            RightCleavage = 1,
            LivePlug = 2
        }

        private struct JetPacket
        {
            public bool active;
            public bool landed;
            public float elapsed;
            public float flightDur;
            public float pourTailElapsed;
            public Vector3 startPosW;
            public Vector3 arcOutDirW;
            public float arcUpMeters;
            public float arcOutMeters;
            public SurfaceSlot targetSlot;
            public float targetU;
            public float targetV;
            public float slugRadius;
            public float slugLength;
            public bool spawnDripOnLand;
            public int extraPoolDropsOnLand;
            public uint trailSeed;
            public Vector3 curPosW;
            public Vector3 curVelW;
        }

        private struct ViscousBlob
        {
            public bool active;
            public BlobKind kind;
            public SurfaceSlot slot;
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

        private sealed class SkinnedPatchRuntime
        {
            public GPZCumAnimationProfile.ViscousSurfacePatch patch;
            public Transform[] bones = Array.Empty<Transform>();
            public Matrix4x4[] boneMatrices = Array.Empty<Matrix4x4>();
            public Transform primaryBone;
            public Vector3[] gridPos = Array.Empty<Vector3>();
            public Vector3[] gridNrm = Array.Empty<Vector3>();
            public bool isBound;

            public void Clear()
            {
                patch = null;
                bones = Array.Empty<Transform>();
                primaryBone = null;
                isBound = false;
            }

            public void Bind(GPZCumAnimationProfile.ViscousSurfacePatch srcPatch, Dictionary<string, Transform> boneMap, Transform fallbackRoot)
            {
                if (srcPatch == null || !srcPatch.IsValid || fallbackRoot == null)
                {
                    Clear();
                    return;
                }

                patch = srcPatch;
                int bCount = srcPatch.boneNames.Length;
                if (bones.Length != bCount)
                    bones = new Transform[bCount];
                if (boneMatrices.Length != bCount)
                    boneMatrices = new Matrix4x4[bCount];

                for (int i = 0; i < bCount; i++)
                {
                    string bn = srcPatch.boneNames[i];
                    bones[i] = (!string.IsNullOrEmpty(bn) && boneMap.TryGetValue(bn, out Transform bt)) ? bt : fallbackRoot;
                }

                if (!string.IsNullOrEmpty(srcPatch.primaryBoneName) && boneMap.TryGetValue(srcPatch.primaryBoneName, out Transform pb))
                    primaryBone = pb;
                else
                    primaryBone = bCount > 0 && bones[0] != null ? bones[0] : fallbackRoot;

                int total = srcPatch.gridU * srcPatch.gridV;
                if (gridPos.Length != total)
                {
                    gridPos = new Vector3[total];
                    gridNrm = new Vector3[total];
                }

                isBound = true;
            }

            public void UpdateGrid()
            {
                if (!isBound || patch == null)
                    return;

                int bCount = bones.Length;
                for (int b = 0; b < bCount; b++)
                {
                    Transform bt = bones[b];
                    boneMatrices[b] = bt != null ? bt.localToWorldMatrix : Matrix4x4.identity;
                }

                int n = patch.gridU * patch.gridV;
                int[] b0Arr = patch.bone0;
                int[] b1Arr = patch.bone1;
                int[] b2Arr = patch.bone2;
                int[] b3Arr = patch.bone3;
                float[] w0Arr = patch.weight0;
                float[] w1Arr = patch.weight1;
                float[] w2Arr = patch.weight2;
                float[] w3Arr = patch.weight3;
                Vector3[] lp0 = patch.localPos0;
                Vector3[] lp1 = patch.localPos1;
                Vector3[] lp2 = patch.localPos2;
                Vector3[] lp3 = patch.localPos3;
                Vector3[] ln0 = patch.localNrm0;
                Vector3[] ln1 = patch.localNrm1;
                Vector3[] ln2 = patch.localNrm2;
                Vector3[] ln3 = patch.localNrm3;

                for (int i = 0; i < n; i++)
                {
                    int i0 = b0Arr[i];
                    float w0 = w0Arr[i];
                    Matrix4x4 m0 = (i0 >= 0 && i0 < bCount) ? boneMatrices[i0] : Matrix4x4.identity;
                    Vector3 p = m0.MultiplyPoint3x4(lp0[i]) * w0;
                    Vector3 nr = m0.MultiplyVector(ln0[i]) * w0;

                    float w1 = w1Arr[i];
                    if (w1 > 1e-4f)
                    {
                        int i1 = b1Arr[i];
                        Matrix4x4 m1 = (i1 >= 0 && i1 < bCount) ? boneMatrices[i1] : m0;
                        p += m1.MultiplyPoint3x4(lp1[i]) * w1;
                        nr += m1.MultiplyVector(ln1[i]) * w1;
                    }

                    float w2 = w2Arr[i];
                    if (w2 > 1e-4f)
                    {
                        int i2 = b2Arr[i];
                        Matrix4x4 m2 = (i2 >= 0 && i2 < bCount) ? boneMatrices[i2] : m0;
                        p += m2.MultiplyPoint3x4(lp2[i]) * w2;
                        nr += m2.MultiplyVector(ln2[i]) * w2;
                    }

                    float w3 = w3Arr[i];
                    if (w3 > 1e-4f)
                    {
                        int i3 = b3Arr[i];
                        Matrix4x4 m3 = (i3 >= 0 && i3 < bCount) ? boneMatrices[i3] : m0;
                        p += m3.MultiplyPoint3x4(lp3[i]) * w3;
                        nr += m3.MultiplyVector(ln3[i]) * w3;
                    }

                    gridPos[i] = p;
                    gridNrm[i] = nr.sqrMagnitude > 1e-8f ? nr.normalized : Vector3.forward;
                }
            }

            public void Evaluate(float u, float v, out Vector3 posW, out Vector3 nrmW, out Vector3 dPduW, out Vector3 dPdvW)
            {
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

                Vector3 p00 = gridPos[idx00];
                Vector3 p10 = gridPos[idx10];
                Vector3 p01 = gridPos[idx01];
                Vector3 p11 = gridPos[idx11];

                posW = Vector3.Lerp(Vector3.Lerp(p00, p10, tx), Vector3.Lerp(p01, p11, tx), ty);
                Vector3 nMix = Vector3.Lerp(
                    Vector3.Lerp(gridNrm[idx00], gridNrm[idx10], tx),
                    Vector3.Lerp(gridNrm[idx01], gridNrm[idx11], tx), ty);
                nrmW = nMix.sqrMagnitude > 1e-8f ? nMix.normalized : Vector3.forward;
                dPduW = Vector3.Lerp(p10 - p00, p11 - p01, ty) * (gu - 1);
                dPdvW = Vector3.Lerp(p01 - p00, p11 - p10, tx) * (gv - 1);
            }
        }

        public const int SceneIndexKneel = 0;
        public const int SceneIndexNipple = 1;
        public const int SceneIndexLap = 2;
        public const int SceneIndexAllFours = 3;
        public const int SceneIndexSupine = 4;

        private const int MaxJetPackets = 96;
        private const int MaxBlobs = 360;
        private const int MaxTrailsPerSlot = 12;

        private static readonly int PropCumPlugPushId = Shader.PropertyToID("_CumPlugPush");

        // 3 pulsating spurt emission windows inside 2.42s Exec (finishing emission at 1.90s so all flying drops land by ~2.30s!)
        private static readonly float[] PulseStartSec = { 0.02f, 0.72f, 1.44f };
        private static readonly float[] PulseEndSec = { 0.44f, 1.16f, 1.90f };

        [Header("Profile & Scene References")]
        [SerializeField] private GPZCumAnimationProfile profile;
        [SerializeField] private PlayableVoiceAndCountdownController voiceController;
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private CharacterAppearanceController appearanceController;

        [Header("Liquid Jet Tuning")]
        [Range(0.25f, 3.0f)] [SerializeField] private float jetScaleMultiplier = 1.0f;
        [Tooltip("Optional forward offset (meters) along plug axis from plug tip for liquid jet nozzle origin.")]
        [SerializeField] private float jetTipForwardOffsetMeters = 0.004f;
        [Range(0.3f, 2.5f)] [SerializeField] private float jetArcHeightMultiplier = 1.0f;

        [Header("Attached Viscous Liquid Tuning")]
        [Range(0.5f, 2.0f)] [SerializeField] private float liquidScaleMultiplier = 1.0f;
        [Range(0.2f, 2.5f)] [SerializeField] private float dripSpeedMultiplier = 1.0f;
        [Tooltip("Minimum visual plug radius (meters) when falling back to capsule surface attachment.")]
        [Range(0.014f, 0.035f)] [SerializeField] private float minVisualPlugRadiusMeters = 0.0185f;

        private InputAction _clearAction;
        private bool _eventsBound;

        // Decoupled Liquid Jet & Attached Pool runtime state
        private bool _jetActive;
        private bool _jetIsAdditive;
        private float _jetTimeSec;
        private float _jetEmitAccumSec;
        private int _jetPacketsEmittedThisWave;
        private CumPhase _poolPhase = CumPhase.None;
        private float _poolTimeSec;
        private float _clearFade01 = 1f;

        // Deterministic PRNG for organic jet spread & micro-droplet clustering
        private uint _rngState = 0x51A7C3D9u;
        private uint _nextTrailSeed = 1000u;
        private uint _nextJetTrailSeed = 50000u;

        // Runtime objects (never mutates Milltina_Base.prefab)
        private GameObject _runtimeRoot;

        // Flying Liquid Jet Particle Systems (3D rounded teardrop slugs + continuous 3D-tubular stream trails)
        private ParticleSystem _jetSlugsPs;
        private ParticleSystemRenderer _jetSlugsPsRenderer;
        private ParticleSystem _jetTrailsPs;
        private ParticleSystemRenderer _jetTrailsPsRenderer;

        // Attached Viscous Liquid Particle Systems (1/5-scale flattened domes + 3 bone-locked Trail renderers)
        private ParticleSystem _blobsPs;
        private ParticleSystemRenderer _blobsPsRenderer;
        private readonly ParticleSystem[] _trailPs = new ParticleSystem[3];
        private readonly ParticleSystemRenderer[] _trailPsRenderers = new ParticleSystemRenderer[3];
        private readonly Transform[] _trailTransforms = new Transform[3];

        // Preallocated zero-GC simulation buffers
        private readonly JetPacket[] _jetPackets = new JetPacket[MaxJetPackets];
        private readonly ParticleSystem.Particle[] _jetSlugBuf = new ParticleSystem.Particle[MaxJetPackets];
        private readonly ParticleSystem.Particle[] _jetTrailBuf = new ParticleSystem.Particle[MaxJetPackets + 16];
        private readonly ViscousBlob[] _blobs = new ViscousBlob[MaxBlobs];
        private readonly ParticleSystem.Particle[] _blobParticleBuf = new ParticleSystem.Particle[MaxBlobs];
        private readonly ParticleSystem.Particle[] _trailParticleBuf = new ParticleSystem.Particle[MaxTrailsPerSlot + 8];

        private int _activeJetSlugCount;
        private int _jetLandedCount;
        private int _activeBlobCount;
        private int _activeCleavageBlobCount;
        private int _activePlugBlobCount;
        private int _activeDripTrailCount;
        private float _meanDripTravelMeters;
        private Vector3 _activeLiquidCenterWorld;
        private Vector3 _activeCleavageCenterWorld;
        private Vector3 _activePlugLiquidCenterWorld;

        // Bound character / partner / live plug state
        private Transform _boundCharacterRoot;
        private Transform _boundPoolTargetRoot;
        private MilltinaNoBraBodyShape _boundBodyShape = (MilltinaNoBraBodyShape)(-1);
        private bool _boundToPartner;
        private int _lastObservedSceneIndex = -1;
        private GPZOpenXRContactBridge _cachedGpzBridge;
        private SoftBodyBreastController _cachedSoftBody;
        private RuntimePlugVisualController _cachedPlugVisual;
        private GameObject _boundPlugModelInstance;

        private readonly SkinnedPatchRuntime _leftOrPartnerPatch = new SkinnedPatchRuntime();
        private readonly SkinnedPatchRuntime _rightPatch = new SkinnedPatchRuntime();
        private readonly SkinnedPatchRuntime _plugPatch = new SkinnedPatchRuntime();

        private MaterialPropertyBlock _liquidMpb;

        // Live plug pose cache for current frame
        private bool _framePlugCapsuleValid;
        private bool _framePlugSurfaceAvailable;
        private bool _framePlugUsingRealMesh;
        private Vector3 _framePlugBase;
        private Vector3 _framePlugAxis = Vector3.forward;
        private float _framePlugLen = 0.135f;
        private float _framePlugRad = 0.0185f;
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
        public bool JetVisible => (_jetSlugsPsRenderer != null && _jetSlugsPsRenderer.enabled && _activeJetSlugCount > 0)
            || (_jetTrailsPsRenderer != null && _jetTrailsPsRenderer.enabled && _jetTrailsPs != null && _jetTrailsPs.particleCount > 0);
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
        public int ActiveJetSlugCount => _activeJetSlugCount;
        public int JetLandedCount => _jetLandedCount;
        public int ActiveBlobCount => _activeBlobCount;
        public int ActiveCleavageBlobCount => _activeCleavageBlobCount;
        public int ActivePlugBlobCount => _activePlugBlobCount;
        public int ActiveDripTrailCount => _activeDripTrailCount;
        public float MeanDripTravelMeters => _meanDripTravelMeters;
        public Vector3 ActiveLiquidCenterWorld => _activeLiquidCenterWorld;
        public Vector3 ActiveCleavageCenterWorld => _activeCleavageCenterWorld;
        public Vector3 ActivePlugLiquidCenterWorld => _activePlugLiquidCenterWorld;
        public bool LastPlugSurfaceActive => _framePlugSurfaceAvailable;
        public bool LastPlugUsingRealMesh => _framePlugUsingRealMesh;
        public Vector3 LastPlugBaseWorld => _framePlugBase;
        public Vector3 LastPlugAxisWorld => _framePlugAxis;
        public float LastPlugRadius => _framePlugRad;
        public float LastPlugLength => _framePlugLen;
        public ParticleSystemRenderer JetSlugsParticleRenderer => _jetSlugsPsRenderer;
        public ParticleSystemRenderer JetTrailsParticleRenderer => _jetTrailsPsRenderer;
        public ParticleSystem BlobsParticleSystem => _blobsPs;
        public ParticleSystemRenderer BlobsParticleRenderer => _blobsPsRenderer;
        public ParticleSystemRenderer LeftTrailParticleRenderer => _trailPsRenderers[0];
        public ParticleSystemRenderer RightTrailParticleRenderer => _trailPsRenderers[1];
        public ParticleSystemRenderer PlugTrailParticleRenderer => _trailPsRenderers[2];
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

        public void SetJetRenderersEnabledForCapture(bool enabled)
        {
            if (_jetSlugsPsRenderer != null) _jetSlugsPsRenderer.enabled = enabled && _activeJetSlugCount > 0;
            if (_jetTrailsPsRenderer != null) _jetTrailsPsRenderer.enabled = enabled && _jetTrailsPs != null && _jetTrailsPs.particleCount > 0;
        }

        public void SetLiquidRenderersEnabledForCapture(bool enabled)
        {
            if (_blobsPsRenderer != null) _blobsPsRenderer.enabled = enabled && _activeBlobCount > 0;
            for (int s = 0; s < 3; s++)
            {
                if (_trailPsRenderers[s] != null)
                    _trailPsRenderers[s].enabled = enabled && _trailPs[s] != null && _trailPs[s].particleCount > 0;
            }
        }

        /// <summary>
        /// Diagnostic helper: measures exact max distance (meters) from every active plug-attached droplet
        /// to the live plug surface (proves zero empty-air floating on the plug).
        /// </summary>
        public float ComputeMaxPlugBlobSurfaceErrorMeters()
        {
            if (!_framePlugCapsuleValid || _activePlugBlobCount == 0)
                return 0f;

            float maxErr = 0f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active || _blobs[i].slot != SurfaceSlot.LivePlug)
                    continue;
                Vector3 p = _blobs[i].lastWorldPos;
                Vector3 rel = p - _framePlugBase;
                float t = Mathf.Clamp(Vector3.Dot(rel, _framePlugAxis), 0f, _framePlugLen);
                Vector3 q = _framePlugBase + _framePlugAxis * t;
                float radial = Vector3.Distance(p, q);
                float err = Mathf.Abs(radial - _framePlugRad);
                if (t > _framePlugLen - _framePlugRad * 1.15f)
                {
                    Vector3 tipSphereC = _framePlugBase + _framePlugAxis * Mathf.Max(0f, _framePlugLen - _framePlugRad);
                    err = Mathf.Min(err, Mathf.Abs(Vector3.Distance(p, tipSphereC) - _framePlugRad));
                }
                if (err > maxErr) maxErr = err;
            }
            return maxErr;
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
        /// Fires the 2.42s pulsating Particle-System liquid jet stream from the live plug tip.
        /// Every flying liquid slug converts directly into attached viscous droplets &amp; trails
        /// on Milltina's cleavage and the live plug the moment it lands!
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

            if (!alreadyAttached)
            {
                ClearAllParticleState();
                _poolPhase = CumPhase.Exec;
                _poolTimeSec = 0f;
                _clearFade01 = 1f;
                _jetIsAdditive = false;
            }
            else
            {
                _clearFade01 = 1f;
                _jetIsAdditive = true;
            }

            _jetActive = true;
            _jetTimeSec = 0f;
            _jetEmitAccumSec = 0f;
            _jetPacketsEmittedThisWave = 0;

            TriggerCount++;
            // Emit initial burst packet immediately so JetVisible is true right from trigger frame!
            ApplyCurrentPhaseVisuals(0f);
        }

        /// <summary>
        /// Immediately stops flying jet packets and smoothly fades all attached liquid over 0.8s -> None.
        /// </summary>
        public bool TriggerClear()
        {
            if (!_jetActive && _poolPhase != CumPhase.Exec && _poolPhase != CumPhase.Stay)
                return false;

            _jetActive = false;
            _jetTimeSec = 0f;
            ClearJetParticleState();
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
        /// Immediately clears all flying jet and attached viscous liquid Particle Systems to None.
        /// </summary>
        public void ResetImmediate()
        {
            _jetActive = false;
            _jetIsAdditive = false;
            _jetTimeSec = 0f;
            _jetEmitAccumSec = 0f;
            _jetPacketsEmittedThisWave = 0;
            _poolPhase = CumPhase.None;
            _poolTimeSec = 0f;
            _clearFade01 = 1f;
            LastJetAlpha = 0f;
            LastPoolAlpha = 0f;
            _framePlugSurfaceAvailable = false;
            _framePlugCapsuleValid = false;
            _framePlugUsingRealMesh = false;

            ClearAllParticleState();
        }

        public void ResetTelemetryForTest()
        {
            TriggerCount = 0;
            ClearCount = 0;
            _jetLandedCount = 0;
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
                DisableAllRenderers();
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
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
                    // Guarantee any last in-flight packet lands cleanly at end of Exec
                    ForceLandRemainingJetPackets();
                    ClearJetParticleState();
                }
            }

            // 2. Advance Attached Pool lifecycle (Exec 2.42s -> Stay indefinite -> Clear 0.8s -> None)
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
            if (_blobsPs == null || _jetSlugsPs == null || _jetTrailsPs == null)
                return;

            if (_poolPhase == CumPhase.None || !_leftOrPartnerPatch.isBound)
            {
                DisableAllRenderers();
                LastJetAlpha = 0f;
                LastPoolAlpha = 0f;
                return;
            }

            // 1. Update live plug surface state & skin all active 4-bone surface patches FIRST
            //    so both flying jet target impact points and attached droplets see the exact current frame pose!
            UpdateLivePlugSurfaceState();
            _leftOrPartnerPatch.UpdateGrid();
            if (!_boundToPartner && _rightPatch.isBound)
                _rightPatch.UpdateGrid();
            if (_framePlugUsingRealMesh && _plugPatch.isBound)
                _plugPatch.UpdateGrid();

            // Sync rigid unit-scale local frames for the 3 bone-locked ParticleSystem.Trails renderers
            SyncTrailFrame(0, _leftOrPartnerPatch.primaryBone);
            SyncTrailFrame(1, (!_boundToPartner && _rightPatch.isBound) ? _rightPatch.primaryBone : _leftOrPartnerPatch.primaryBone);
            SyncPlugTrailFrame();

            // 2. Step Particle-System Liquid Jet (emits 3 pulsating arcs -> lands & converts directly into attached droplets!)
            if (_jetActive && _poolPhase != CumPhase.Clear)
            {
                ComputeLiveJetNozzlePose(out Vector3 nozzlePosW, out Vector3 nozzleAxisW);
                LastJetWorldPos = nozzlePosW;
                LastJetWorldForward = nozzleAxisW;

                EmitJetPacketsForCurrentPulse(dt, nozzlePosW, nozzleAxisW);
                StepFlyingJetPackets(dt);
                LastJetAlpha = (_activeJetSlugCount > 0 || (_jetTrailsPs != null && _jetTrailsPs.particleCount > 0)) ? 0.94f : 0f;
            }
            else
            {
                if (_activeJetSlugCount > 0 || (_jetTrailsPs != null && _jetTrailsPs.particleCount > 0))
                    ClearJetParticleState();
                LastJetAlpha = 0f;
            }

            // 3. Step Attached Viscous Blobs & Bone-Locked Trails (strictly on Cleavage + visible Plug!)
            float globalAlpha = (_poolPhase == CumPhase.Clear) ? _clearFade01 : 1f;
            StepViscousBlobsAndTrails(dt, globalAlpha);

            // ZERO shader skirt-tent levitation: every droplet rides its exact surface flush!
            _liquidMpb.SetVector(PropCumPlugPushId, Vector4.zero);
            _jetSlugsPsRenderer.SetPropertyBlock(_liquidMpb);
            _jetTrailsPsRenderer.SetPropertyBlock(_liquidMpb);
            _blobsPsRenderer.SetPropertyBlock(_liquidMpb);
            for (int s = 0; s < 3; s++)
            {
                if (_trailPsRenderers[s] != null)
                    _trailPsRenderers[s].SetPropertyBlock(_liquidMpb);
            }

            LastPoolAlpha = _activeBlobCount > 0 ? Mathf.Clamp01(0.94f * globalAlpha) : 0f;
        }

        private void EmitJetPacketsForCurrentPulse(float dt, Vector3 nozzlePosW, Vector3 nozzleAxisW)
        {
            // Immediate first-frame burst packet when TriggerCum() fires (dt == 0) so stream starts crisply right away
            if (_jetPacketsEmittedThisWave == 0)
            {
                EmitSingleJetPacket(0, 0f, nozzlePosW, nozzleAxisW);
                _jetPacketsEmittedThisWave++;
            }

            if (dt <= 1e-5f)
                return;

            // Check if current time sits inside one of the 3 pulsating ejaculation spurts
            int activePulse = -1;
            float pulseFrac = 0f;
            for (int p = 0; p < 3; p++)
            {
                if (_jetTimeSec >= PulseStartSec[p] && _jetTimeSec <= PulseEndSec[p])
                {
                    activePulse = p;
                    pulseFrac = Mathf.InverseLerp(PulseStartSec[p], PulseEndSec[p], _jetTimeSec);
                    break;
                }
            }

            if (activePulse < 0)
                return;

            // Emission rate: dense cohesive liquid stream during first trigger (~100 packets across 3 pulses -> ~200+ landed drops)
            // and slightly lighter additive stream on re-trigger (~36 packets -> ~60+ added drops)
            float intervalSec = _jetIsAdditive
                ? (activePulse == 0 ? 0.032f : (activePulse == 1 ? 0.036f : 0.042f))
                : (activePulse == 0 ? 0.0115f : (activePulse == 1 ? 0.0130f : 0.0155f));

            _jetEmitAccumSec += dt;
            int safety = 0;
            while (_jetEmitAccumSec >= intervalSec && safety < 6)
            {
                _jetEmitAccumSec -= intervalSec;
                EmitSingleJetPacket(activePulse, pulseFrac, nozzlePosW, nozzleAxisW);
                _jetPacketsEmittedThisWave++;
                safety++;
            }
        }

        private void EmitSingleJetPacket(int pulseIndex, float pulseFrac, Vector3 nozzlePosW, Vector3 nozzleAxisW)
        {
            int slotIdx = -1;
            for (int i = 0; i < MaxJetPackets; i++)
            {
                if (!_jetPackets[i].active)
                {
                    slotIdx = i;
                    break;
                }
            }
            if (slotIdx < 0)
                return;

            // Choose exact landing surface strictly on Milltina L/R cleavage (or Partner belly) + visible Live Plug!
            SurfaceSlot targetSlot;
            float targetU, targetV;
            ChooseLandingSurfaceTarget(pulseIndex, out targetSlot, out targetU, out targetV);

            // Compute graceful parabolic gravity arc tailored to pulse strength & target surface
            float pulseStrength = pulseIndex == 0 ? 1.0f : (pulseIndex == 1 ? 0.72f : 0.48f);
            // Bell-shaped pressure envelope within each pulse (peaks at 30% of pulse, gently eases off at tail)
            float env = Mathf.Sin(Mathf.Clamp01(pulseFrac) * Mathf.PI * 0.85f + 0.15f);
            float pressure = pulseStrength * Mathf.Lerp(0.65f, 1.0f, env);

            Vector3 outDirW;
            if (_boundToPartner)
            {
                outDirW = Vector3.up;
            }
            else if (_cachedSoftBody != null && _cachedSoftBody.chestBone != null && _cachedSoftBody.chestBone.forward.sqrMagnitude > 1e-6f)
            {
                outDirW = _cachedSoftBody.chestBone.forward.normalized;
            }
            else
            {
                outDirW = Vector3.forward;
            }

            float flightDur;
            float arcUp;
            float arcOut;
            if (targetSlot == SurfaceSlot.LivePlug)
            {
                // Thick viscous spurt arching out of the tip & falling right back over the glans/upper shaft
                flightDur = Mathf.Lerp(0.11f, 0.23f, NextRand01());
                arcUp = Mathf.Lerp(0.012f, 0.042f, NextRand01()) * pressure * jetArcHeightMultiplier;
                arcOut = Mathf.Lerp(0.008f, 0.024f, NextRand01()) * pressure;
            }
            else
            {
                // Pressurized liquid stream arcing cleanly out of the plug tip and splattering directly onto Milltina's cleavage (or Partner belly)
                flightDur = Mathf.Lerp(0.16f, 0.31f, NextRand01());
                arcUp = Mathf.Lerp(0.032f, 0.088f, NextRand01()) * pressure * jetArcHeightMultiplier;
                arcOut = Mathf.Lerp(0.016f, 0.042f, NextRand01()) * pressure;
            }

            // Ensure every packet finishes landing strictly before Exec ends (2.42s)
            float remainingExec = Mathf.Max(0.08f, ExecDurationSec - _jetTimeSec - 0.06f);
            flightDur = Mathf.Min(flightDur, remainingExec);

            // Slight natural nozzle exit jitter (±1.5mm)
            Vector3 perpA = Vector3.Cross(nozzleAxisW, Mathf.Abs(nozzleAxisW.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 perpB = Vector3.Cross(nozzleAxisW, perpA).normalized;
            Vector3 startPos = nozzlePosW + (perpA * (NextRand01() - 0.5f) + perpB * (NextRand01() - 0.5f)) * 0.003f;

            float slugRad = Mathf.Lerp(0.0018f, 0.0034f, NextRand01()) * Mathf.Lerp(0.75f, 1.15f, pressure) * jetScaleMultiplier;
            float slugLen = Mathf.Lerp(0.010f, 0.024f, NextRand01()) * Mathf.Lerp(0.70f, 1.15f, pressure) * jetScaleMultiplier;

            // Every ~6th landing packet spawns a bone-locked viscous DripHead; others deposit 1-2 cohesive 1/5-scale Pool/Micro blobs
            bool wantDrip = (_jetPacketsEmittedThisWave % (_jetIsAdditive ? 7 : 6)) == 2;
            int extraDrops = _jetIsAdditive ? 1 : (NextRand01() < 0.65f ? 2 : 1);

            uint trailSeed = _nextJetTrailSeed++;
            _jetPackets[slotIdx] = new JetPacket
            {
                active = true,
                landed = false,
                elapsed = 0f,
                flightDur = flightDur,
                pourTailElapsed = 0f,
                startPosW = startPos,
                arcOutDirW = outDirW,
                arcUpMeters = arcUp,
                arcOutMeters = arcOut,
                targetSlot = targetSlot,
                targetU = targetU,
                targetV = targetV,
                slugRadius = slugRad,
                slugLength = slugLen,
                spawnDripOnLand = wantDrip,
                extraPoolDropsOnLand = extraDrops,
                trailSeed = trailSeed,
                curPosW = startPos,
                curVelW = nozzleAxisW,
            };

            // Emit paired world-space 3D-tubular stream trail particle so consecutive packets connect into a glossy liquid arc!
            if (_jetTrailsPs != null)
            {
                var ep = new ParticleSystem.EmitParams
                {
                    position = startPos,
                    velocity = nozzleAxisW * 0.5f,
                    startSize = Mathf.Clamp(slugRad * 1.45f, 0.0020f, 0.0046f),
                    startLifetime = flightDur + 0.09f,
                    startColor = new Color32(252, 250, 248, 232),
                    randomSeed = trailSeed,
                };
                _jetTrailsPs.Emit(ep, 1);
            }
        }

        private void ChooseLandingSurfaceTarget(int pulseIndex, out SurfaceSlot slot, out float u, out float v)
        {
            // Distribute landing hits strictly across Milltina L/R cleavage walls + live visible Plug (or Partner belly + Plug in Scene 3)
            float plugShare = _framePlugSurfaceAvailable ? (pulseIndex == 2 ? 0.38f : 0.30f) : 0f;
            float roll = NextRand01();

            if (roll < plugShare)
            {
                slot = SurfaceSlot.LivePlug;
                float lobeV = pulseIndex == 0 ? 0.78f : (pulseIndex == 1 ? 0.64f : 0.52f);
                float r = Mathf.Pow(NextRand01(), 0.72f);
                float ang = NextRand01() * Mathf.PI * 2f;
                u = Mathf.Clamp(0.50f + Mathf.Cos(ang) * r * 0.36f, 0.10f, 0.90f);
                v = Mathf.Clamp(lobeV + Mathf.Sin(ang) * r * 0.24f, 0.18f, 0.95f);
                return;
            }

            if (_boundToPartner)
            {
                slot = SurfaceSlot.LeftCleavageOrPartner;
                Vector2 center = _leftOrPartnerPatch.patch != null ? _leftOrPartnerPatch.patch.impactUvCenter : new Vector2(0.5f, 0.5f);
                Vector2 spread = _leftOrPartnerPatch.patch != null ? _leftOrPartnerPatch.patch.impactUvSpread : new Vector2(0.30f, 0.24f);
                float r = Mathf.Pow(NextRand01(), 0.72f);
                float ang = NextRand01() * Mathf.PI * 2f;
                u = Mathf.Clamp(center.x + Mathf.Cos(ang) * r * spread.x * 0.72f, 0.12f, 0.88f);
                v = Mathf.Clamp(center.y + Mathf.Sin(ang) * r * spread.y * 0.72f, 0.12f, 0.88f);
                return;
            }

            // Alternate symmetrically across Left & Right inner breast cleavage walls
            bool useRight = _rightPatch.isBound && (NextRand01() >= 0.5f);
            slot = useRight ? SurfaceSlot.RightCleavage : SurfaceSlot.LeftCleavageOrPartner;
            var patchRt = useRight ? _rightPatch : _leftOrPartnerPatch;
            Vector2 c = patchRt.patch != null ? patchRt.patch.impactUvCenter : new Vector2(0.38f, 0.72f);

            float lobeVClv = pulseIndex == 0 ? 0.03f : (pulseIndex == 1 ? -0.05f : -0.10f);
            float lobeUClv = pulseIndex == 0 ? -0.06f : (pulseIndex == 1 ? 0.02f : 0.06f);
            float rClv = Mathf.Pow(NextRand01(), 0.72f);
            float angClv = NextRand01() * Mathf.PI * 2f;
            u = Mathf.Clamp(c.x + lobeUClv + Mathf.Cos(angClv) * rClv * 0.34f, 0.06f, 0.84f);
            v = Mathf.Clamp(c.y + lobeVClv + Mathf.Sin(angClv) * rClv * 0.28f, 0.22f, 0.92f);
        }

        private void StepFlyingJetPackets(float dt)
        {
            int activeSlugs = 0;

            for (int i = 0; i < MaxJetPackets; i++)
            {
                if (!_jetPackets[i].active)
                    continue;

                ref JetPacket jp = ref _jetPackets[i];
                if (!EvaluateSlotSurface(jp.targetSlot, jp.targetU, jp.targetV, out Vector3 targetW, out Vector3 targetNrmW, out Vector3 dPdu, out Vector3 dPdv))
                {
                    jp.active = false;
                    continue;
                }

                if (jp.landed)
                {
                    // Hold trail tip pinned briefly at the exact skin impact point so the trailing ribbon pours cleanly into the skin!
                    jp.curPosW = targetW + targetNrmW * 0.0008f;
                    jp.curVelW = Vector3.zero;
                    jp.pourTailElapsed += dt;
                    if (jp.pourTailElapsed >= 0.075f)
                        jp.active = false;
                    continue;
                }

                jp.elapsed += dt;
                float dur = Mathf.Max(0.05f, jp.flightDur);
                float tau = jp.elapsed / dur;

                if (tau >= 1.0f)
                {
                    // EXACT IMPACT! Convert this flying liquid packet directly into attached viscous droplets right at (targetSlot, targetU, targetV)!
                    Vector3 impactVelW = ((targetW - jp.startPosW) - Vector3.up * (4f * jp.arcUpMeters) - jp.arcOutDirW * (4f * jp.arcOutMeters)) / dur;
                    ConvertImpactPacketToAttachedLiquid(in jp, impactVelW, targetNrmW, dPdu, dPdv);
                    jp.landed = true;
                    jp.pourTailElapsed = 0f;
                    jp.curPosW = targetW + targetNrmW * 0.0008f;
                    jp.curVelW = Vector3.zero;
                    _jetLandedCount++;
                    continue;
                }

                // Smooth exact parabolic gravity + outward arch trajectory from nozzle -> live moving surface vertex
                float arcBell = 4f * tau * (1f - tau);
                float dArcBell = 4f * (1f - 2f * tau);
                Vector3 posW = Vector3.Lerp(jp.startPosW, targetW, tau)
                    + Vector3.up * (jp.arcUpMeters * arcBell)
                    + jp.arcOutDirW * (jp.arcOutMeters * arcBell);
                Vector3 velW = ((targetW - jp.startPosW)
                    + Vector3.up * (jp.arcUpMeters * dArcBell)
                    + jp.arcOutDirW * (jp.arcOutMeters * dArcBell)) / dur;

                jp.curPosW = posW;
                jp.curVelW = velW;

                Vector3 velDir = velW.sqrMagnitude > 1e-6f ? velW.normalized : Vector3.forward;
                Vector3 upRef = Mathf.Abs(Vector3.Dot(velDir, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
                Quaternion rotW = Quaternion.LookRotation(velDir, upRef);

                // Smooth stretch proportional to instantaneous flight speed + gentle entry/exit taper
                float entryScale = Mathf.SmoothStep(0.35f, 1.0f, Mathf.Clamp01(tau / 0.14f));
                float speedStretch = Mathf.Clamp(velW.magnitude * 0.75f, 0.75f, 1.55f);
                float diam = jp.slugRadius * 2f * entryScale;
                float len = jp.slugLength * entryScale * speedStretch;

                _jetSlugBuf[activeSlugs++] = new ParticleSystem.Particle
                {
                    position = posW,
                    velocity = Vector3.zero,
                    rotation3D = rotW.eulerAngles,
                    startSize3D = new Vector3(diam, diam, len),
                    startColor = new Color32(252, 250, 248, 240),
                    remainingLifetime = 99990f,
                    startLifetime = 100000f,
                    randomSeed = (uint)(70000 + i),
                };
            }

            _activeJetSlugCount = activeSlugs;
            _jetSlugsPs.SetParticles(_jetSlugBuf, activeSlugs);
            _jetSlugsPsRenderer.enabled = activeSlugs > 0;

            // Sync world-space continuous 3D-tubular jet stream trails to flying packets
            UpdateJetTrailsParticleSystem(dt);
        }

        private void UpdateJetTrailsParticleSystem(float dt)
        {
            if (_jetTrailsPs == null || _jetTrailsPsRenderer == null)
                return;

            int n = _jetTrailsPs.GetParticles(_jetTrailBuf);
            int liveCount = 0;

            for (int i = 0; i < n; i++)
            {
                uint seed = _jetTrailBuf[i].randomSeed;
                int ownerIdx = -1;
                for (int j = 0; j < MaxJetPackets; j++)
                {
                    if (_jetPackets[j].active && _jetPackets[j].trailSeed == seed)
                    {
                        ownerIdx = j;
                        break;
                    }
                }

                if (ownerIdx < 0)
                {
                    _jetTrailBuf[i].remainingLifetime = 0f;
                    continue;
                }

                ref JetPacket jp = ref _jetPackets[ownerIdx];
                if (dt > 1e-4f)
                {
                    Vector3 delta = jp.curPosW - _jetTrailBuf[i].position;
                    if (delta.magnitude > 0.12f)
                    {
                        _jetTrailBuf[i].position = jp.curPosW;
                        _jetTrailBuf[i].velocity = Vector3.zero;
                    }
                    else
                    {
                        _jetTrailBuf[i].velocity = delta / dt;
                    }
                }
                else
                {
                    _jetTrailBuf[i].position = jp.curPosW;
                    _jetTrailBuf[i].velocity = Vector3.zero;
                }

                byte alpha = jp.landed
                    ? (byte)Mathf.Clamp(Mathf.RoundToInt(232f * (1f - jp.pourTailElapsed / 0.075f)), 0, 232)
                    : (byte)232;
                _jetTrailBuf[i].startColor = new Color32(252, 250, 248, alpha);
                liveCount++;
            }

            _jetTrailsPs.SetParticles(_jetTrailBuf, n);
            if (n > 0 && dt > 1e-5f)
                _jetTrailsPs.Simulate(dt, false, false, false);

            _jetTrailsPsRenderer.enabled = liveCount > 0;
        }

        private void ConvertImpactPacketToAttachedLiquid(
            in JetPacket jp,
            Vector3 impactVelW,
            Vector3 targetNrmW,
            Vector3 dPdu,
            Vector3 dPdv)
        {
            // Project arriving jet velocity onto the surface tangent so attached droplets inherit natural impact slide momentum!
            Vector3 vTan = impactVelW - targetNrmW * Vector3.Dot(impactVelW, targetNrmW);
            float lenU = Mathf.Max(0.03f, dPdu.magnitude);
            float lenV = Mathf.Max(0.03f, dPdv.magnitude);
            float initVelU = Mathf.Clamp((Vector3.Dot(vTan, dPdu / lenU) * 0.04f) / lenU, -0.04f, 0.04f);
            float initVelV = Mathf.Clamp((Vector3.Dot(vTan, dPdv / lenV) * 0.04f) / lenV, -0.05f, 0.02f);

            bool isPlug = jp.targetSlot == SurfaceSlot.LivePlug;

            // 1. Primary impact droplet (either a dripping DripHead with bone-locked Trail OR a cohesive 1/5-scale Pool dome!)
            if (jp.spawnDripOnLand)
            {
                float w = (isPlug ? Mathf.Lerp(0.0016f, 0.0027f, NextRand01()) : Mathf.Lerp(0.0019f, 0.0031f, NextRand01())) * liquidScaleMultiplier;
                float h = (isPlug ? Mathf.Lerp(0.0008f, 0.0014f, NextRand01()) : Mathf.Lerp(0.0009f, 0.0016f, NextRand01())) * liquidScaleMultiplier;
                uint seed = _nextTrailSeed++;

                int bIdx = AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.DripHead,
                    slot = jp.targetSlot,
                    u = jp.targetU,
                    v = jp.targetV,
                    velU = initVelU * 0.5f + (NextRand01() - 0.5f) * 0.010f,
                    velV = Mathf.Min(initVelV, -Mathf.Lerp(0.012f, 0.026f, NextRand01())),
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.14f, 0.24f, NextRand01()),
                    baseWidth = w,
                    baseLength = w * 1.55f,
                    baseHeight = h,
                    skinOffset = isPlug ? 0.00075f : 0.00085f,
                    yawOffsetDeg = 0f,
                    viscosityDrag = isPlug ? Mathf.Lerp(5.4f, 7.6f, NextRand01()) : Mathf.Lerp(5.0f, 7.2f, NextRand01()),
                    gravityScale = (isPlug ? Mathf.Lerp(0.09f, 0.16f, NextRand01()) : Mathf.Lerp(0.11f, 0.19f, NextRand01())) * dripSpeedMultiplier,
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = Mathf.Lerp(1.2f, 2.2f, NextRand01()),
                    dripBudgetSec = isPlug ? Mathf.Lerp(2.4f, 4.6f, NextRand01()) : Mathf.Lerp(2.8f, 5.0f, NextRand01()),
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.93f, 1.0f, NextRand01()),
                    trailSeed = seed,
                    hasTrail = true,
                });
                if (bIdx >= 0)
                    EmitDripTrailCarrier(bIdx);
            }
            else
            {
                float w = (isPlug ? Mathf.Lerp(0.0024f, 0.0050f, NextRand01()) : Mathf.Lerp(0.0028f, 0.0056f, NextRand01())) * liquidScaleMultiplier;
                float l = w * Mathf.Lerp(0.95f, 1.38f, NextRand01());
                float h = (isPlug ? Mathf.Lerp(0.0008f, 0.0017f, NextRand01()) : Mathf.Lerp(0.0009f, 0.0019f, NextRand01())) * liquidScaleMultiplier;

                AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = BlobKind.Pool,
                    slot = jp.targetSlot,
                    u = jp.targetU,
                    v = jp.targetV,
                    velU = initVelU * 0.35f,
                    velV = initVelV * 0.35f,
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.18f, 0.32f, NextRand01()),
                    baseWidth = w,
                    baseLength = l,
                    baseHeight = h,
                    skinOffset = (isPlug ? 0.0006f : 0.0007f) + NextRand01() * 0.0003f,
                    yawOffsetDeg = NextRand01() * 360f,
                    viscosityDrag = Mathf.Lerp(14.0f, 20.0f, NextRand01()),
                    gravityScale = Mathf.Lerp(0.014f, 0.036f, NextRand01()),
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = Mathf.Lerp(0.8f, 1.6f, NextRand01()),
                    dripBudgetSec = Mathf.Lerp(1.2f, 2.2f, NextRand01()),
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.90f, 1.0f, NextRand01()),
                    hasTrail = false,
                });
            }

            // 2. Tight impact splash micro-droplets right around the landing spot (strictly ON the exact same skin/plug surface!)
            for (int k = 0; k < jp.extraPoolDropsOnLand; k++)
            {
                float ang = NextRand01() * Mathf.PI * 2f;
                float radUv = Mathf.Lerp(0.02f, 0.09f, NextRand01());
                float su = Mathf.Clamp(jp.targetU + Mathf.Cos(ang) * radUv, 0.06f, 0.90f);
                float sv = Mathf.Clamp(jp.targetV + Mathf.Sin(ang) * radUv, 0.16f, 0.95f);

                bool isMicro = k > 0 && NextRand01() < 0.55f;
                float w = isMicro
                    ? Mathf.Lerp(0.0012f, 0.0023f, NextRand01()) * liquidScaleMultiplier
                    : (isPlug ? Mathf.Lerp(0.0024f, 0.0046f, NextRand01()) : Mathf.Lerp(0.0027f, 0.0052f, NextRand01())) * liquidScaleMultiplier;
                float h = w * Mathf.Lerp(0.32f, 0.45f, NextRand01());

                AllocateBlob(new ViscousBlob
                {
                    active = true,
                    kind = isMicro ? BlobKind.MicroDrop : BlobKind.Pool,
                    slot = jp.targetSlot,
                    u = su,
                    v = sv,
                    velU = Mathf.Cos(ang) * 0.008f,
                    velV = Mathf.Sin(ang) * 0.006f,
                    age = 0f,
                    bloomDur = Mathf.Lerp(0.12f, 0.24f, NextRand01()),
                    baseWidth = w,
                    baseLength = w * Mathf.Lerp(1.0f, 1.35f, NextRand01()),
                    baseHeight = h,
                    skinOffset = (isPlug ? 0.00055f : 0.00065f) + NextRand01() * 0.00025f,
                    yawOffsetDeg = NextRand01() * 360f,
                    viscosityDrag = isMicro ? 24.0f : 16.0f,
                    gravityScale = isMicro ? 0.008f : 0.022f,
                    meanderPhase = NextRand01() * 6.2831f,
                    meanderFreq = 1.0f,
                    dripBudgetSec = isMicro ? 0.5f : 1.6f,
                    travelMeters = 0f,
                    opacityMul = Mathf.Lerp(0.86f, 0.99f, NextRand01()),
                    hasTrail = false,
                });
            }
        }

        private void ForceLandRemainingJetPackets()
        {
            for (int i = 0; i < MaxJetPackets; i++)
            {
                if (!_jetPackets[i].active)
                    continue;
                if (!_jetPackets[i].landed &&
                    EvaluateSlotSurface(_jetPackets[i].targetSlot, _jetPackets[i].targetU, _jetPackets[i].targetV, out _, out Vector3 nW, out Vector3 dU, out Vector3 dV))
                {
                    ConvertImpactPacketToAttachedLiquid(in _jetPackets[i], _jetPackets[i].curVelW, nW, dU, dV);
                    _jetLandedCount++;
                }
                _jetPackets[i].active = false;
            }
        }

        private void ComputeLiveJetNozzlePose(out Vector3 nozzlePosW, out Vector3 nozzleAxisW)
        {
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
            bool hasLiveVisualTip = _cachedPlugVisual != null
                && _cachedPlugVisual.IsPlugVisible
                && Vector3.Distance(_cachedPlugVisual.LastVisualBaseWorld, _cachedPlugVisual.LastVisualTipWorld) > 0.04f;

            if (hasLiveVisualTip)
            {
                tipW = _cachedPlugVisual.LastVisualTipWorld;
                axisW = (_cachedPlugVisual.LastVisualTipWorld - _cachedPlugVisual.LastVisualBaseWorld).normalized;
            }
            else if (_cachedGpzBridge != null && _cachedGpzBridge.HasLivePlugPose)
            {
                tipW = _cachedGpzBridge.LastPlugTipWorld;
                axisW = _cachedGpzBridge.LastPlugAxisWorld;
            }
            else if (_cachedGpzBridge != null && _cachedGpzBridge.worldPlugTransform != null && _cachedGpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Transform pt = _cachedGpzBridge.worldPlugTransform;
                axisW = pt.forward.sqrMagnitude > 1e-6f ? pt.forward.normalized : Vector3.forward;
                float pLen = _cachedGpzBridge.plugLengthMeters > 0.01f ? _cachedGpzBridge.plugLengthMeters : 0.135f;
                tipW = pt.position + axisW * pLen;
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

            if (axisW.sqrMagnitude < 1e-6f) axisW = Vector3.forward;
            else axisW.Normalize();

            nozzlePosW = tipW + axisW * jetTipForwardOffsetMeters;
            nozzleAxisW = axisW;
        }

        private void SyncTrailFrame(int slotIdx, Transform bone)
        {
            Transform tf = _trailTransforms[slotIdx];
            if (tf == null || bone == null)
                return;
            tf.SetPositionAndRotation(bone.position, bone.rotation);
            tf.localScale = Vector3.one;
        }

        private void SyncPlugTrailFrame()
        {
            Transform tf = _trailTransforms[2];
            if (tf == null)
                return;

            if (_framePlugUsingRealMesh && _plugPatch.primaryBone != null)
            {
                tf.SetPositionAndRotation(_plugPatch.primaryBone.position, _plugPatch.primaryBone.rotation);
                tf.localScale = Vector3.one;
            }
            else if (_framePlugCapsuleValid)
            {
                Vector3 upRef = _framePlugOutBias - _framePlugAxis * Vector3.Dot(_framePlugOutBias, _framePlugAxis);
                if (upRef.sqrMagnitude < 1e-5f)
                    upRef = Mathf.Abs(_framePlugAxis.y) < 0.9f ? Vector3.up : Vector3.right;
                tf.SetPositionAndRotation(
                    _framePlugBase + _framePlugAxis * (_framePlugLen * 0.65f),
                    Quaternion.LookRotation(_framePlugAxis, upRef.normalized));
                tf.localScale = Vector3.one;
            }
        }

        private int AllocateBlob(ViscousBlob blob)
        {
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active)
                {
                    _blobs[i] = blob;
                    return i;
                }
            }

            int bestIdx = -1;
            float bestAge = -1f;
            for (int i = 0; i < MaxBlobs; i++)
            {
                if (_blobs[i].slot == blob.slot && _blobs[i].kind == BlobKind.MicroDrop && _blobs[i].age > bestAge)
                {
                    bestAge = _blobs[i].age;
                    bestIdx = i;
                }
            }
            if (bestIdx < 0)
            {
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (_blobs[i].slot == blob.slot && _blobs[i].kind == blob.kind && _blobs[i].age > bestAge)
                    {
                        bestAge = _blobs[i].age;
                        bestIdx = i;
                    }
                }
            }
            if (bestIdx < 0) bestIdx = 0;

            _blobs[bestIdx] = blob;
            return bestIdx;
        }

        private void EmitDripTrailCarrier(int blobIndex)
        {
            ref ViscousBlob b = ref _blobs[blobIndex];
            int slotIdx = (int)b.slot;
            ParticleSystem ps = _trailPs[slotIdx];
            Transform tf = _trailTransforms[slotIdx];
            if (ps == null || tf == null)
                return;

            if (ps.particleCount >= MaxTrailsPerSlot)
            {
                int oldestSlot = -1;
                float oldestAge = -1f;
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (i != blobIndex && _blobs[i].active && _blobs[i].slot == b.slot && _blobs[i].hasTrail && _blobs[i].age > oldestAge)
                    {
                        oldestAge = _blobs[i].age;
                        oldestSlot = i;
                    }
                }
                if (oldestSlot >= 0)
                    _blobs[oldestSlot].hasTrail = false;
            }

            if (!EvaluateSlotSurface(b.slot, b.u, b.v, out Vector3 pW, out Vector3 nW, out _, out _))
                return;

            Vector3 trailWorld = pW + nW * (b.skinOffset + 0.0005f);
            Vector3 localPos = tf.InverseTransformPoint(trailWorld);
            b.smoothedTrailLocalPos = localPos;
            b.hasSmoothedLocal = true;
            b.lastWorldPos = pW;
            b.lastWorldNormal = nW;

            var ep = new ParticleSystem.EmitParams
            {
                position = localPos,
                velocity = Vector3.zero,
                startSize = Mathf.Clamp(b.baseWidth * 0.72f, 0.0011f, 0.0023f),
                startLifetime = 100000f,
                startColor = new Color32(250, 248, 246, 236),
                randomSeed = b.trailSeed,
            };
            ps.Emit(ep, 1);
        }

        private bool EvaluateSlotSurface(SurfaceSlot slot, float u, float v, out Vector3 posW, out Vector3 nrmW, out Vector3 dPduW, out Vector3 dPdvW)
        {
            if (slot == SurfaceSlot.LeftCleavageOrPartner)
            {
                if (!_leftOrPartnerPatch.isBound)
                {
                    posW = Vector3.zero; nrmW = Vector3.forward; dPduW = Vector3.right; dPdvW = Vector3.up;
                    return false;
                }
                _leftOrPartnerPatch.Evaluate(u, v, out posW, out nrmW, out dPduW, out dPdvW);
                return true;
            }

            if (slot == SurfaceSlot.RightCleavage)
            {
                if (!_rightPatch.isBound)
                {
                    posW = Vector3.zero; nrmW = Vector3.forward; dPduW = Vector3.right; dPdvW = Vector3.up;
                    return false;
                }
                _rightPatch.Evaluate(u, v, out posW, out nrmW, out dPduW, out dPdvW);
                return true;
            }

            if (!_framePlugSurfaceAvailable)
            {
                posW = Vector3.zero; nrmW = Vector3.forward; dPduW = Vector3.right; dPdvW = Vector3.up;
                return false;
            }

            if (_framePlugUsingRealMesh && _plugPatch.isBound)
            {
                _plugPatch.Evaluate(u, v, out posW, out nrmW, out dPduW, out dPdvW);
                return true;
            }

            Vector3 pAxis = _framePlugAxis;
            Vector3 pOut = _framePlugOutBias - pAxis * Vector3.Dot(_framePlugOutBias, pAxis);
            if (pOut.sqrMagnitude < 1e-5f)
                pOut = Vector3.Cross(pAxis, Mathf.Abs(pAxis.y) < 0.9f ? Vector3.up : Vector3.right);
            pOut.Normalize();
            Vector3 pSide = Vector3.Cross(pAxis, pOut).normalized;

            float phi = Mathf.Lerp(-2.15f, 2.15f, Mathf.Clamp01(u));
            float tMin = _framePlugLen * 0.36f;
            float tMax = Mathf.Max(tMin + 0.02f, _framePlugLen - 0.002f);
            float tAlong = Mathf.Lerp(tMin, tMax, Mathf.Clamp01(v));

            float tipStart = Mathf.Max(tMin, _framePlugLen - _framePlugRad);
            float capFrac = Mathf.Clamp01((tAlong - tipStart) / Mathf.Max(0.005f, _framePlugRad));
            float sinCap = Mathf.Sqrt(Mathf.Max(0.08f, 1f - capFrac * capFrac));
            float localRad = _framePlugRad * sinCap;

            float cPhi = Mathf.Cos(phi);
            float sPhi = Mathf.Sin(phi);
            Vector3 radDir = pOut * cPhi + pSide * sPhi;
            Vector3 tanPhi = -pOut * sPhi + pSide * cPhi;

            posW = _framePlugBase + pAxis * tAlong + radDir * localRad;
            nrmW = (radDir * sinCap + pAxis * capFrac).normalized;
            dPduW = tanPhi * (localRad * 4.30f);
            dPdvW = pAxis * (tMax - tMin);
            return true;
        }

        private void StepViscousBlobsAndTrails(float dt, float globalAlpha)
        {
            int count = 0;
            int cleavageCount = 0;
            int plugCount = 0;
            int dripHeadCount = 0;
            float travelSum = 0f;
            Vector3 centerSum = Vector3.zero;
            Vector3 cleavageSum = Vector3.zero;
            Vector3 plugSum = Vector3.zero;

            for (int i = 0; i < MaxBlobs; i++)
            {
                if (!_blobs[i].active)
                    continue;

                ref ViscousBlob b = ref _blobs[i];

                if (b.slot == SurfaceSlot.LivePlug && !_framePlugSurfaceAvailable)
                    continue;

                if (!EvaluateSlotSurface(b.slot, b.u, b.v, out Vector3 pW, out Vector3 nW, out Vector3 dPdu, out Vector3 dPdv))
                    continue;

                b.age += dt;

                float lenU = Mathf.Max(0.03f, dPdu.magnitude);
                float lenV = Mathf.Max(0.03f, dPdv.magnitude);
                Vector3 dirU = dPdu / lenU;
                Vector3 dirV = dPdv / lenV;

                if (dt > 1e-5f)
                {
                    float spent01 = Mathf.Clamp01(b.age / Mathf.Max(0.2f, b.dripBudgetSec));
                    float effectiveDrag = Mathf.Lerp(b.viscosityDrag, b.viscosityDrag * 3.8f, spent01 * spent01);
                    float gravDrive = b.gravityScale * (1f - 0.88f * spent01 * spent01);

                    Vector3 gTan = Vector3.down - nW * Vector3.Dot(Vector3.down, nW);
                    if (gTan.sqrMagnitude < 0.04f && b.kind == BlobKind.DripHead)
                    {
                        float duC = b.u - 0.5f;
                        float dvC = b.v - 0.5f;
                        Vector2 rad = new Vector2(duC, dvC);
                        if (rad.sqrMagnitude < 1e-4f)
                            rad = new Vector2(Mathf.Cos(b.meanderPhase), Mathf.Sin(b.meanderPhase));
                        else
                            rad.Normalize();
                        gTan += (dirU * rad.x + dirV * rad.y) * 0.25f;
                    }

                    float accU = (Vector3.Dot(gTan, dirU) * gravDrive) / lenU;
                    float accV = (Vector3.Dot(gTan, dirV) * gravDrive) / lenV;

                    if (b.kind == BlobKind.DripHead && spent01 < 0.92f)
                    {
                        float meander = Mathf.Sin(b.age * b.meanderFreq + b.meanderPhase) * 0.025f * (1f - spent01);
                        accU += meander;
                    }

                    float damp = Mathf.Exp(-effectiveDrag * dt);
                    b.velU = b.velU * damp + accU * dt;
                    b.velV = b.velV * damp + accV * dt;

                    float speedSq = b.velU * b.velU + b.velV * b.velV;
                    if (spent01 > 0.85f && speedSq < 1e-5f)
                    {
                        b.velU = 0f;
                        b.velV = 0f;
                    }

                    float oldU = b.u;
                    float oldV = b.v;
                    b.u = Mathf.Clamp(b.u + b.velU * dt, 0.05f, 0.95f);
                    b.v = Mathf.Clamp(b.v + b.velV * dt, 0.05f, 0.95f);

                    if (b.u <= 0.051f || b.u >= 0.949f) b.velU *= 0.2f;
                    if (b.v <= 0.051f || b.v >= 0.949f) b.velV *= 0.2f;

                    float stepMeters = Mathf.Sqrt(
                        Mathf.Pow((b.u - oldU) * lenU, 2f) +
                        Mathf.Pow((b.v - oldV) * lenV, 2f));
                    b.travelMeters += stepMeters;

                    EvaluateSlotSurface(b.slot, b.u, b.v, out pW, out nW, out dPdu, out dPdv);
                }

                b.lastWorldPos = pW;
                b.lastWorldNormal = nW;

                if (b.kind == BlobKind.DripHead)
                {
                    dripHeadCount++;
                    travelSum += b.travelMeters;
                }

                int slotIdx = (int)b.slot;
                Transform trailTf = _trailTransforms[slotIdx];
                if (b.hasTrail && trailTf != null)
                {
                    Vector3 desiredLocal = trailTf.InverseTransformPoint(pW + nW * (b.skinOffset + 0.0005f));
                    if (!b.hasSmoothedLocal)
                    {
                        b.smoothedTrailLocalPos = desiredLocal;
                        b.hasSmoothedLocal = true;
                    }
                    else if (dt > 1e-5f)
                    {
                        float speedUV = Mathf.Sqrt(b.velU * b.velU + b.velV * b.velV);
                        float followRate = speedUV > 0.003f ? 16.0f : 2.0f;
                        float a = 1f - Mathf.Exp(-followRate * dt);
                        b.smoothedTrailLocalPos = Vector3.Lerp(b.smoothedTrailLocalPos, desiredLocal, a);
                    }
                }

                float bloomT = Mathf.Clamp01(b.age / Mathf.Max(0.05f, b.bloomDur));
                float bloomEase = 1f - Mathf.Pow(1f - bloomT, 3f);
                float scaleFactor = Mathf.Lerp(0.30f, 1.0f, bloomEase);
                float alphaIn = Mathf.Clamp01(b.age / 0.08f);

                Vector3 worldPos = pW + nW * b.skinOffset;
                centerSum += worldPos;
                if (b.slot == SurfaceSlot.LivePlug)
                {
                    plugCount++;
                    plugSum += worldPos;
                }
                else
                {
                    cleavageCount++;
                    cleavageSum += worldPos;
                }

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
                    Quaternion spin = Quaternion.AngleAxis(b.yawOffsetDeg, nW);
                    Vector3 refTan = dirV.sqrMagnitude > 1e-4f ? dirV : Vector3.up;
                    refTan = refTan - nW * Vector3.Dot(refTan, nW);
                    if (refTan.sqrMagnitude < 1e-4f) refTan = Vector3.Cross(nW, Vector3.right);
                    flowDirW = (spin * refTan.normalized).normalized;
                }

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

                byte alphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(246f * b.opacityMul * alphaIn * globalAlpha), 0, 255);
                _blobParticleBuf[count++] = new ParticleSystem.Particle
                {
                    position = worldPos,
                    velocity = Vector3.zero,
                    rotation3D = rotW.eulerAngles,
                    startSize3D = size3D,
                    startColor = new Color32(251, 249, 247, alphaByte),
                    remainingLifetime = 99990f,
                    startLifetime = 100000f,
                    randomSeed = (uint)(i + 1),
                };
            }

            _activeBlobCount = count;
            _activeCleavageBlobCount = cleavageCount;
            _activePlugBlobCount = plugCount;
            _meanDripTravelMeters = dripHeadCount > 0 ? (travelSum / dripHeadCount) : 0f;
            if (count > 0) _activeLiquidCenterWorld = centerSum / count;
            if (cleavageCount > 0) _activeCleavageCenterWorld = cleavageSum / cleavageCount;
            if (plugCount > 0) _activePlugLiquidCenterWorld = plugSum / plugCount;

            _blobsPs.SetParticles(_blobParticleBuf, count);
            _blobsPsRenderer.enabled = count > 0 && globalAlpha > 0.004f;

            int totalLiveTrails = 0;
            for (int s = 0; s < 3; s++)
            {
                bool slotAllowed = s != 2 || _framePlugSurfaceAvailable;
                totalLiveTrails += UpdateSlotTrails((SurfaceSlot)s, dt, globalAlpha, slotAllowed);
            }
            _activeDripTrailCount = totalLiveTrails;
        }

        private int UpdateSlotTrails(SurfaceSlot slot, float dt, float globalAlpha, bool slotAllowed)
        {
            int idx = (int)slot;
            ParticleSystem ps = _trailPs[idx];
            ParticleSystemRenderer psr = _trailPsRenderers[idx];
            if (ps == null || psr == null)
                return 0;

            if (!slotAllowed || globalAlpha <= 0.004f)
            {
                psr.enabled = false;
                return 0;
            }

            int n = ps.GetParticles(_trailParticleBuf);
            int liveTrails = 0;
            byte trailAlphaByte = (byte)Mathf.Clamp(Mathf.RoundToInt(232f * globalAlpha), 0, 255);

            for (int i = 0; i < n; i++)
            {
                uint seed = _trailParticleBuf[i].randomSeed;
                int ownerIdx = -1;
                for (int b = 0; b < MaxBlobs; b++)
                {
                    if (_blobs[b].active && _blobs[b].slot == slot && _blobs[b].hasTrail && _blobs[b].trailSeed == seed)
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
                    if (delta.magnitude > 0.035f)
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

                _trailParticleBuf[i].startColor = new Color32(251, 249, 247, trailAlphaByte);
                _trailParticleBuf[i].remainingLifetime = 99990f;
                liveTrails++;
            }

            ps.SetParticles(_trailParticleBuf, n);
            if (n > 0 && dt > 1e-5f)
                ps.Simulate(dt, false, false, false);

            psr.enabled = liveTrails > 0 && globalAlpha > 0.004f;
            return liveTrails;
        }

        private void UpdateLivePlugSurfaceState()
        {
            _framePlugCapsuleValid = false;
            _framePlugSurfaceAvailable = false;
            _framePlugUsingRealMesh = false;

            bool hasVisualCtrl = _cachedPlugVisual != null;
            bool visualVisible = hasVisualCtrl && _cachedPlugVisual.IsPlugVisible;
            GameObject activePlugGo = visualVisible ? _cachedPlugVisual.ActivePlugInstance : null;

            if (activePlugGo != null && profile != null && profile.HasPlugSurfacePatch)
            {
                if (_boundPlugModelInstance != activePlugGo || !_plugPatch.isBound)
                {
                    var plugBoneMap = new Dictionary<string, Transform>(32, StringComparer.Ordinal);
                    foreach (Transform t in activePlugGo.GetComponentsInChildren<Transform>(true))
                    {
                        if (t != null && !plugBoneMap.ContainsKey(t.name))
                            plugBoneMap[t.name] = t;
                    }
                    if (plugBoneMap.ContainsKey("GST_HBC.003") || plugBoneMap.ContainsKey("GST_HBC.005"))
                    {
                        _plugPatch.Bind(profile.plugSurfacePatch, plugBoneMap, activePlugGo.transform);
                        _boundPlugModelInstance = activePlugGo;
                    }
                }
                if (_plugPatch.isBound)
                    _framePlugUsingRealMesh = true;
            }
            else if (!visualVisible && hasVisualCtrl)
            {
                _boundPlugModelInstance = null;
            }

            Vector3 pBase = Vector3.zero, pAxis = Vector3.forward;
            float pLen = 0.135f, pRad = minVisualPlugRadiusMeters;
            bool hasLiveVisualPose = visualVisible
                && Vector3.Distance(_cachedPlugVisual.LastVisualBaseWorld, _cachedPlugVisual.LastVisualTipWorld) > 0.04f;

            if (_cachedGpzBridge != null && _cachedGpzBridge.HasLivePlugPose)
            {
                bool isNip = _cachedGpzBridge.activeSocketMode == CleavageSocketMode.NippleLeft ||
                             _cachedGpzBridge.activeSocketMode == CleavageSocketMode.NippleRight;
                pRad = Mathf.Max(minVisualPlugRadiusMeters, isNip ? _cachedGpzBridge.nipplePlugRadiusMeters : _cachedGpzBridge.plugRadiusMeters);

                if (hasLiveVisualPose)
                {
                    pBase = _cachedPlugVisual.LastVisualBaseWorld;
                    Vector3 seg = _cachedPlugVisual.LastVisualTipWorld - pBase;
                    pLen = seg.magnitude;
                    pAxis = seg.normalized;
                }
                else
                {
                    pBase = _cachedGpzBridge.LastPlugBaseWorld;
                    pAxis = _cachedGpzBridge.LastPlugAxisWorld;
                    pLen = Vector3.Distance(pBase, _cachedGpzBridge.LastPlugTipWorld);
                }
                _framePlugCapsuleValid = pLen > 0.03f;
            }
            else if (hasLiveVisualPose)
            {
                pBase = _cachedPlugVisual.LastVisualBaseWorld;
                Vector3 seg = _cachedPlugVisual.LastVisualTipWorld - pBase;
                pLen = seg.magnitude;
                pAxis = seg.normalized;
                pRad = minVisualPlugRadiusMeters;
                _framePlugCapsuleValid = pLen > 0.03f;
            }
            else if (_cachedGpzBridge != null && _cachedGpzBridge.worldPlugTransform != null && _cachedGpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Transform pt = _cachedGpzBridge.worldPlugTransform;
                pBase = pt.position;
                pAxis = pt.forward.sqrMagnitude > 1e-6f ? pt.forward.normalized : Vector3.forward;
                pLen = Mathf.Max(0.04f, _cachedGpzBridge.plugLengthMeters);
                pRad = Mathf.Max(minVisualPlugRadiusMeters, _cachedGpzBridge.plugRadiusMeters);
                _framePlugCapsuleValid = true;
            }

            if (_framePlugCapsuleValid)
            {
                if (pAxis.sqrMagnitude < 1e-6f) pAxis = Vector3.forward;
                else pAxis.Normalize();

                Vector3 outBias;
                if (visualVisible && _cachedPlugVisual.LastDorsalUpWorld.sqrMagnitude > 1e-4f)
                    outBias = _cachedPlugVisual.LastDorsalUpWorld.normalized;
                else if (_boundToPartner)
                    outBias = Vector3.up;
                else if (_cachedSoftBody != null && _cachedSoftBody.chestBone != null && _cachedSoftBody.chestBone.forward.sqrMagnitude > 1e-6f)
                    outBias = _cachedSoftBody.chestBone.forward.normalized;
                else
                    outBias = Vector3.forward;

                _framePlugBase = pBase;
                _framePlugAxis = pAxis;
                _framePlugLen = Mathf.Max(0.04f, pLen);
                _framePlugRad = pRad;
                _framePlugOutBias = outBias;
            }

            bool explicitlyHiddenByVisualCtrl = hasVisualCtrl && !visualVisible && (_cachedGpzBridge == null || _cachedGpzBridge.worldPlugTransform == null);
            _framePlugSurfaceAvailable = _framePlugUsingRealMesh || (!explicitlyHiddenByVisualCtrl && _framePlugCapsuleValid);
        }

        private void ClearJetParticleState()
        {
            for (int i = 0; i < MaxJetPackets; i++) _jetPackets[i].active = false;
            _activeJetSlugCount = 0;
            if (_jetSlugsPs != null) { _jetSlugsPs.Clear(true); _jetSlugsPs.Play(false); _jetSlugsPs.Pause(false); }
            if (_jetTrailsPs != null) { _jetTrailsPs.Clear(true); _jetTrailsPs.Play(false); _jetTrailsPs.Pause(false); }
            if (_jetSlugsPsRenderer != null) _jetSlugsPsRenderer.enabled = false;
            if (_jetTrailsPsRenderer != null) _jetTrailsPsRenderer.enabled = false;
        }

        private void ClearAllParticleState()
        {
            ClearJetParticleState();
            for (int i = 0; i < MaxBlobs; i++) _blobs[i].active = false;
            _activeBlobCount = 0;
            _activeCleavageBlobCount = 0;
            _activePlugBlobCount = 0;
            _activeDripTrailCount = 0;
            _meanDripTravelMeters = 0f;

            if (_blobsPs != null) { _blobsPs.Clear(true); _blobsPs.Play(false); _blobsPs.Pause(false); }
            for (int s = 0; s < 3; s++)
            {
                if (_trailPs[s] != null) { _trailPs[s].Clear(true); _trailPs[s].Play(false); _trailPs[s].Pause(false); }
            }
            DisableAllRenderers();
        }

        private void DisableAllRenderers()
        {
            if (_jetSlugsPsRenderer != null) _jetSlugsPsRenderer.enabled = false;
            if (_jetTrailsPsRenderer != null) _jetTrailsPsRenderer.enabled = false;
            if (_blobsPsRenderer != null) _blobsPsRenderer.enabled = false;
            for (int s = 0; s < 3; s++)
            {
                if (_trailPsRenderers[s] != null) _trailPsRenderers[s].enabled = false;
            }
        }

        private float NextRand01()
        {
            uint x = _rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rngState = x != 0u ? x : 0x51A7C3D9u;
            return (_rngState & 0x00FFFFFFu) / 16777216f;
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
                _leftOrPartnerPatch.isBound)
            {
                return;
            }

            bool variantChangedWhileActive = _leftOrPartnerPatch.isBound && _activeBlobCount > 0 && _boundBodyShape != activeShape;

            EnsureRuntimeObjects();
            if (targetRoot == null || profile == null)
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

            if (usePartner)
            {
                _leftOrPartnerPatch.Bind(profile.partnerSubNavelSurfacePatch, boneMap, targetRoot);
                _rightPatch.Clear();
            }
            else
            {
                var pair = profile.FindVariantCleavagePatches(activeShape);
                if (pair == null || !pair.IsValid)
                    return;
                _leftOrPartnerPatch.Bind(pair.leftBreastCleavage, boneMap, targetRoot);
                _rightPatch.Bind(pair.rightBreastCleavage, boneMap, targetRoot);
            }

            _boundCharacterRoot = activeCharRoot;
            _boundPoolTargetRoot = targetRoot;
            _boundToPartner = usePartner;
            _boundBodyShape = activeShape;

            if (variantChangedWhileActive)
            {
                _leftOrPartnerPatch.UpdateGrid();
                if (!_boundToPartner && _rightPatch.isBound) _rightPatch.UpdateGrid();
                SyncTrailFrame(0, _leftOrPartnerPatch.primaryBone);
                SyncTrailFrame(1, _rightPatch.primaryBone);
                for (int s = 0; s < 2; s++)
                {
                    if (_trailPs[s] != null) { _trailPs[s].Clear(true); _trailPs[s].Play(false); _trailPs[s].Pause(false); }
                }
                for (int i = 0; i < MaxBlobs; i++)
                {
                    if (_blobs[i].active && _blobs[i].hasTrail && _blobs[i].slot != SurfaceSlot.LivePlug)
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
            if (_liquidMpb == null) _liquidMpb = new MaterialPropertyBlock();

            if (_runtimeRoot != null)
                return;

            _runtimeRoot = new GameObject("GPZ_CumEffectRuntime");
            _runtimeRoot.hideFlags = HideFlags.DontSave;
            _runtimeRoot.transform.SetParent(transform, false);
            _runtimeRoot.transform.localPosition = Vector3.zero;
            _runtimeRoot.transform.localRotation = Quaternion.identity;
            _runtimeRoot.transform.localScale = Vector3.one;

            // 1. GPZ_ViscousJet_PS (3D 360-deg rounded teardrop liquid slugs flying from plug tip -> landing on cleavage & plug)
            var jetSlugsGo = new GameObject("GPZ_ViscousJet_PS");
            jetSlugsGo.transform.SetParent(_runtimeRoot.transform, false);
            _jetSlugsPs = jetSlugsGo.AddComponent<ParticleSystem>();
            ConfigureManualMeshParticleSystem(
                _jetSlugsPs,
                MaxJetPackets,
                ParticleSystemSimulationSpace.World,
                ParticleSystemRenderSpace.World,
                profile != null ? (profile.viscousJetSlugMesh != null ? profile.viscousJetSlugMesh : profile.viscousDropletMesh) : null,
                profile != null ? profile.particleLiquidMaterial : null,
                out _jetSlugsPsRenderer);

            // 2. GPZ_ViscousJetTrail_PS (Continuous 3D-tubular liquid stream ribbons connecting flying jet slugs in World space)
            var jetTrailsGo = new GameObject("GPZ_ViscousJetTrail_PS");
            jetTrailsGo.transform.SetParent(_runtimeRoot.transform, false);
            _jetTrailsPs = jetTrailsGo.AddComponent<ParticleSystem>();
            ConfigureJetTrailsParticleSystem(
                _jetTrailsPs,
                profile != null ? profile.particleTrailMaterial : null,
                out _jetTrailsPsRenderer);

            // 3. GPZ_ViscousBlobs_PS (Dense 1/5-scale 3D flattened droplets born directly from impacting jet packets!)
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

            // 4. Three Bone-Locked ParticleSystem.Trails renderers (LeftBreast/Partner, RightBreast, LivePlug)
            string[] trailNames = { "GPZ_ViscousTrails_Left_PS", "GPZ_ViscousTrails_Right_PS", "GPZ_ViscousTrails_Plug_PS" };
            for (int s = 0; s < 3; s++)
            {
                var tGo = new GameObject(trailNames[s]);
                tGo.transform.SetParent(_runtimeRoot.transform, false);
                _trailTransforms[s] = tGo.transform;
                _trailPs[s] = tGo.AddComponent<ParticleSystem>();
                ConfigureDripTrailsParticleSystem(
                    _trailPs[s],
                    profile != null ? profile.particleTrailMaterial : null,
                    out _trailPsRenderers[s]);
            }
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

        private static void ConfigureJetTrailsParticleSystem(
            ParticleSystem ps,
            Material trailMaterial,
            out ParticleSystemRenderer psr)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1000f;
            main.startLifetime = 0.40f;
            main.startSpeed = 0f;
            main.startSize = 0.0032f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = MaxJetPackets + 16;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var trails = ps.trails;
            trails.enabled = true;
            trails.mode = ParticleSystemTrailMode.PerParticle;
            trails.ratio = 1.0f;
            trails.lifetime = new ParticleSystem.MinMaxCurve(0.38f);
            trails.minVertexDistance = 0.0022f;
            trails.worldSpace = true;
            trails.dieWithParticles = true;
            trails.textureMode = ParticleSystemTrailTextureMode.Stretch;
            trails.sizeAffectsWidth = true;
            trails.sizeAffectsLifetime = false;
            trails.inheritParticleColor = true;
            var widthCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.12f),
                new Keyframe(0.35f, 0.72f),
                new Keyframe(0.85f, 0.96f),
                new Keyframe(1.0f, 0.85f));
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
            main.startSize = 0.0018f;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.maxParticles = MaxTrailsPerSlot + 8;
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
            trails.minVertexDistance = 0.0014f;
            trails.worldSpace = false;
            trails.dieWithParticles = true;
            trails.textureMode = ParticleSystemTrailTextureMode.Stretch;
            trails.sizeAffectsWidth = true;
            trails.sizeAffectsLifetime = false;
            trails.inheritParticleColor = true;
            var widthCurve = new AnimationCurve(
                new Keyframe(0.0f, 0.34f),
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

        private void DestroyRuntimeObjects()
        {
            if (_runtimeRoot != null)
            {
                if (Application.isPlaying) Destroy(_runtimeRoot);
                else DestroyImmediate(_runtimeRoot);
                _runtimeRoot = null;
            }
            _jetSlugsPs = null;
            _jetSlugsPsRenderer = null;
            _jetTrailsPs = null;
            _jetTrailsPsRenderer = null;
            _blobsPs = null;
            _blobsPsRenderer = null;
            for (int s = 0; s < 3; s++)
            {
                _trailPs[s] = null;
                _trailPsRenderers[s] = null;
                _trailTransforms[s] = null;
            }
            _boundCharacterRoot = null;
            _boundPoolTargetRoot = null;
            _boundPlugModelInstance = null;
            _boundToPartner = false;
            _leftOrPartnerPatch.Clear();
            _rightPatch.Clear();
            _plugPatch.Clear();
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
