using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    [Serializable]
    public class KneelVariantGroupCalibration
    {
        public string label;
        public int variantIndex;
        public int groupIndex; // 0 = 01-0..1 (Vertical), 1 = 01-2..5 (Normal 30deg)

        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;
        public Vector3 partnerHipsLocalPos;
        public PartnerBonePose[] bonePoses = Array.Empty<PartnerBonePose>();

        public Vector3 unifiedPlugBaseLocal;
        public Vector3 unifiedPlugAxisLocal = Vector3.back;
        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.017f;
        public float legSpreadDeg;
        public CleavageSocketMode socketMode = CleavageSocketMode.Vertical;

        // 8-capsule smooth-min 3D partner body contour SDF in Milltina baseline local space
        // (transformed to live world space every frame -> works at any VR PlayMode origin/rotation!)
        public int bodyCapCount;
        public Vector4[] bodyCapALocal = new Vector4[8];
        public Vector4[] bodyCapBLocal = new Vector4[8]; // xyz = segment end, w = radius (m)
        public float bodyCapSoftnessMeters = 0.006f;
        public float bodyCapSmoothK = 0.026f;
        public float bodyCapMaxSpreadMeters = 0.012f;
        public float bodyCapSpreadGain = 0.28f;
        public float bodyCapNormalBlend = 0.65f;
        public float bodyCapShadeDepthMeters = 0.032f;
    }

    [Serializable]
    public class KneelMotionEntry
    {
        public int variantIndex;
        public int motionIndex;
        public int groupIndex; // 0 = 01-0..1, 1 = 01-2..5
        public string motionName;

        // Milltina upright-kneel Z alignment (01-0 aligned to 01-1; 01-2,4,5 aligned to 01-3)
        public float hipsZShiftMeters;
        public float hipsZAmpScale = 1.0f;
        public float clipMaxHipsZLocal;

        // 01-1 peak breast height fore-aft-only lock (exact upper-body local pose + solved underLift)
        public bool lockPeakBreastForeAftOnly;
        public float peakSolvedUnderLiftMeters = 0.011f;
        public float peakHipsXLocal;
        public PartnerBonePose[] peakUpperBonePoses = Array.Empty<PartnerBonePose>();

        // 01-5 LateralArmSqueeze shoulder/elbow flexion guard + 25-sample periodic vertical pump
        public bool enableLateralPartnerGuard;
        public float lateralShoulderRetractMeters;
        public float lateralElbowFlexDeg;
        public float lateralPumpSpanMeters;
        public float[] lateralPumpWave25 = Array.Empty<float>();

        // 3D body-contour GPU squish & 3D obstacle hand-stop activation
        public bool enableBodyContourSquish;
        public float handStopMarginMeters = 0.0045f;
    }

    /// <summary>
    /// Runtime pre-SoftBody controller (DefaultExecutionOrder 11425: runs after Animator &amp; SeizaSupinePartnerController,
    /// BEFORE SelfHandBreastRigController [11500], SoftBodyBreastController [12000], and GPZOpenXRContactBridge [12600])
    /// driving PostureMode=0 (Scene_Kneel / 通常01系) Motions 01-0..01-5:
    ///   - Enforces Milltina 90deg upright kneeling posture with rigid-thigh planted knees (zero knee sliding)
    ///   - Places shared standing partner (Scale=1.00, AutoLegSpreadToGround) &amp; unified plug (Group 0: 01-0..1 Vertical,
    ///     Group 1: 01-2..5 Normal 30deg) aligned per body variant
    ///   - Feeds real-time 8-capsule 3D partner body-contour GPU squish (GPZ_BodyContourSquish) &amp; 3D SDF hand-stop
    ///   - Drives 01-1 peak-height fore-aft lock and 01-5 clip-synced vertical breast/forearm pump
    ///   - Cleans up 100% on state exit so all other PostureModes remain bit-identical.
    /// </summary>
    [DefaultExecutionOrder(11425)]
    public class KneelUprightPartnerController : MonoBehaviour
    {
        public Animator animator;
        public SoftBodyBreastController softBody;
        public SelfHandBreastRigController handRig;
        public GPZOpenXRContactBridge gpz;

        [Tooltip("Upright standing partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned in PlayMode when 01-0..01-5 is active.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;
        [Tooltip("Toggle visual partner mesh visibility in PlayMode (first-person VR mode can set false while keeping 3D body-contour squish & GPZ plug dent active).")]
        public bool showPartnerMeshInPlayMode = true;

        public bool isCalibrated = false;
        public KneelVariantGroupCalibration[] groupCalibrations = new KneelVariantGroupCalibration[6];
        public KneelMotionEntry[] motionEntries = new KneelMotionEntry[18];

        public bool KneelPartnerActive { get; private set; }
        public int ActiveMotionIndex { get; private set; } = -1;
        public GameObject ActivePartnerInstance => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.partnerInstance : null;
        public int ActiveBodyCapCount { get; private set; }
        public Vector3 LastUnifiedPlugBaseWorld { get; private set; }
        public Vector3 LastUnifiedPlugAxisWorld { get; private set; } = Vector3.back;
        public Vector3 LastGazeTargetWorld { get; private set; }
        public float LastHeadGazeAngleDeg { get; private set; }
        public float LastHeadRollDeg { get; private set; }

        [Header("Head Gaze & Swing Control")]
        [Tooltip("Eliminate animation head nodding/swinging during upright kneeling motions.")]
        public bool abolishHeadSwing = true;
        [Tooltip("Aim Milltina's Neck + Head smoothly toward the partner eye baseline (or live camera if followCameraWithHead is true).")]
        public bool lookAtCamera = true;
        [Tooltip("If false, keeps face/head locked to the motion's partner-eye baseline while eyeballs handle live camera gaze.")]
        public bool followCameraWithHead = true;

        private sealed class SharedRuntimeRig
        {
            public GameObject partnerInstance;
            public Animator partnerAnimator;
            public Transform partnerHips;
            public readonly Dictionary<HumanBodyBones, Transform> partnerBones = new Dictionary<HumanBodyBones, Transform>(24);
            public Renderer[] partnerRenderers;
            public int lastAppliedRendererVis = -1;
            public GameObject plugRoot;
            public int lastAppliedGroupKey = -1;
            public KneelUprightPartnerController activeOwner;
            public readonly HashSet<KneelUprightPartnerController> owners = new HashSet<KneelUprightPartnerController>();
        }

        private static readonly Dictionary<int, SharedRuntimeRig> s_SharedRigs = new Dictionary<int, SharedRuntimeRig>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSharedRigsStatic()
        {
            s_SharedRigs.Clear();
        }

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);
        private bool _hasBaselineTransform;
        private Vector3 _baselineLocalPos;
        private Quaternion _baselineLocalRot = Quaternion.identity;
        private Transform _savedExternalPlugTransform;

        private int _sharedRigScopeKey;
        private SharedRuntimeRig _boundSharedRig;

        // Cached Milltina humanoid bones & rest-pose calibration for 90-deg upright kneeling
        private bool _bonesCached;
        private Transform _mHipsT, _mSpineT, _mChestT, _mUpperChestT, _mNeckT, _mHeadT;
        private Transform _mLULT, _mRULT, _mLLLT, _mRLLT, _mLFootT, _mRFootT, _mLToesT, _mRToesT;
        private readonly Dictionary<HumanBodyBones, Transform> _millBoneMap = new Dictionary<HumanBodyBones, Transform>(24);
        private Quaternion _invRestUL_L = Quaternion.identity, _invRestUL_R = Quaternion.identity;
        private Quaternion _invRestLL_L = Quaternion.identity, _invRestLL_R = Quaternion.identity;
        private Quaternion _invRestFoot_L = Quaternion.identity, _invRestFoot_R = Quaternion.identity;
        private Quaternion _restLocalToes_L = Quaternion.identity, _restLocalToes_R = Quaternion.identity;
        private Quaternion _restHipsRotLocal = Quaternion.identity, _restSpineRotLocal = Quaternion.identity;
        private Quaternion _restChestRotLocal = Quaternion.identity, _restUpperChestRotLocal = Quaternion.identity;
        private Quaternion _restNeckRotLocal = Quaternion.identity, _restHeadRotLocal = Quaternion.identity;
        private Func<Vector3, float> _evalLiveBodyCapClearanceFn;
        private float _mThighLenAvg = 0.34f;
        private float _millLegSurfaceOffsetY = 0.045f;

        // Per-motion planted-knee cache
        private int _plantedMotionKey = -1;
        private bool _hasPlantedKneel;
        private float _cachedUprightHipsYLocal;
        private Vector3 _plantedKneeLLocal, _plantedKneeRLocal;
        private Quaternion _plantedLLRotLLocal, _plantedLLRotRLocal;
        private Quaternion _plantedFootRotLLocal, _plantedFootRotRLocal;
        private Quaternion _plantedToesRotLLocal, _plantedToesRotRLocal;
        private float _hipsToHipMidOffsetY;

        // Live world-space 8-capsule SDF buffers (allocation-free)
        private readonly Vector4[] _liveCapAW = new Vector4[8];
        private readonly Vector4[] _liveCapBW = new Vector4[8];
        private int _liveCapCount;
        private float _liveCapSmoothK = 0.026f;

        private float _currentStateNormTime;
        private bool _appliedScopedHandPoseOverride;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearKneelStates(true);
        }

        private void OnDestroy()
        {
            ReleaseSharedRigOwnership();
        }

        private int ComputeScopeKey()
        {
            if (transform.parent != null) return transform.parent.GetInstanceID();
            return gameObject.scene.IsValid() ? gameObject.scene.handle : GetInstanceID();
        }

        private SharedRuntimeRig AcquireSharedRig()
        {
            int key = ComputeScopeKey();
            if (_boundSharedRig != null && _sharedRigScopeKey == key)
            {
                _boundSharedRig.owners.Add(this);
                return _boundSharedRig;
            }
            if (_boundSharedRig != null) ReleaseSharedRigOwnership();

            if (!s_SharedRigs.TryGetValue(key, out SharedRuntimeRig rig) || rig == null)
            {
                rig = new SharedRuntimeRig();
                s_SharedRigs[key] = rig;
            }
            rig.owners.Add(this);
            _boundSharedRig = rig;
            _sharedRigScopeKey = key;
            return rig;
        }

        private void ReleaseSharedRigOwnership()
        {
            if (_boundSharedRig == null) return;
            SharedRuntimeRig rig = _boundSharedRig;
            int key = _sharedRigScopeKey;
            _boundSharedRig = null;
            _sharedRigScopeKey = 0;

            rig.owners.Remove(this);
            if (rig.activeOwner == this)
            {
                rig.activeOwner = null;
                if (rig.partnerInstance != null) rig.partnerInstance.SetActive(false);
            }
            if (rig.owners.Count == 0)
            {
                if (rig.partnerInstance != null)
                {
                    if (Application.isPlaying) Destroy(rig.partnerInstance);
                    else DestroyImmediate(rig.partnerInstance);
                    rig.partnerInstance = null;
                }
                if (rig.plugRoot != null)
                {
                    if (Application.isPlaying) Destroy(rig.plugRoot);
                    else DestroyImmediate(rig.plugRoot);
                    rig.plugRoot = null;
                }
                s_SharedRigs.Remove(key);
            }
        }

        private static void SyncPartnerRenderersVisible(SharedRuntimeRig rig, bool visible)
        {
            if (rig == null || rig.partnerInstance == null) return;
            int want = visible ? 1 : 0;
            if (rig.partnerRenderers == null || rig.partnerRenderers.Length == 0)
                rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
            if (rig.lastAppliedRendererVis == want) return;
            if (rig.partnerRenderers != null)
            {
                for (int i = 0; i < rig.partnerRenderers.Length; i++)
                {
                    if (rig.partnerRenderers[i] != null)
                        rig.partnerRenderers[i].enabled = visible;
                }
            }
            rig.lastAppliedRendererVis = want;
        }

        public void SetShowPartnerMeshInPlayMode(bool show)
        {
            showPartnerMeshInPlayMode = show;
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this && _boundSharedRig.partnerInstance != null)
            {
                _boundSharedRig.lastAppliedRendererVis = -1;
                SyncPartnerRenderersVisible(_boundSharedRig, show);
            }
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (handRig == null) handRig = GetComponent<SelfHandBreastRigController>() ?? GetComponentInChildren<SelfHandBreastRigController>(true);
            if (gpz == null) gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);
            if (_evalLiveBodyCapClearanceFn == null) _evalLiveBodyCapClearanceFn = EvalLiveBodyCapClearanceM;

            if (animator != null && animator.isHuman && !_bonesCached)
            {
                _mHipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                _mSpineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                _mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _mUpperChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                _mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                _mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                _mLULT = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                _mRULT = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                _mLLLT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                _mRLLT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                _mLFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                _mRFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                _mLToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                _mRToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);

                _millBoneMap.Clear();
                foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (hb == HumanBodyBones.LastBone) continue;
                    Transform bt = animator.GetBoneTransform(hb);
                    if (bt != null) _millBoneMap[hb] = bt;
                }

                // Capture rest-pose spine/hips/neck/head rotations in Milltina root space for exact upright & gaze control
                Quaternion invRootR = Quaternion.Inverse(transform.rotation);
                if (_mHipsT != null) _restHipsRotLocal = invRootR * _mHipsT.rotation;
                if (_mSpineT != null) _restSpineRotLocal = invRootR * _mSpineT.rotation;
                if (_mChestT != null) _restChestRotLocal = invRootR * _mChestT.rotation;
                if (_mUpperChestT != null) _restUpperChestRotLocal = invRootR * _mUpperChestT.rotation;
                if (_mNeckT != null) _restNeckRotLocal = invRootR * _mNeckT.rotation;
                if (_mHeadT != null) _restHeadRotLocal = invRootR * _mHeadT.rotation;

                // Compute T-pose / rest bone axis inverses cleanly from current rest bind pose
                if (_mLULT != null && _mLLLT != null && _mLFootT != null)
                {
                    Vector3 ulDownL = (_mLLLT.position - _mLULT.position).normalized;
                    Vector3 llDownL = (_mLFootT.position - _mLLLT.position).normalized;
                    Vector3 footFwdL = _mLToesT != null ? (_mLToesT.position - _mLFootT.position).normalized : transform.forward;
                    _invRestUL_L = ComputeAxisInverse(_mLULT.rotation, Vector3.Cross(ulDownL, transform.right), -ulDownL);
                    _invRestLL_L = ComputeAxisInverse(_mLLLT.rotation, Vector3.Cross(llDownL, transform.right), -llDownL);
                    _invRestFoot_L = ComputeAxisInverse(_mLFootT.rotation, footFwdL, Vector3.Cross(footFwdL, transform.right));
                    if (_mLToesT != null) _restLocalToes_L = Quaternion.Inverse(_mLFootT.rotation) * _mLToesT.rotation;
                    _mThighLenAvg = Vector3.Distance(_mLULT.position, _mLLLT.position);
                }
                if (_mRULT != null && _mRLLT != null && _mRFootT != null)
                {
                    Vector3 ulDownR = (_mRLLT.position - _mRULT.position).normalized;
                    Vector3 llDownR = (_mRFootT.position - _mRLLT.position).normalized;
                    Vector3 footFwdR = _mRToesT != null ? (_mRToesT.position - _mRFootT.position).normalized : transform.forward;
                    _invRestUL_R = ComputeAxisInverse(_mRULT.rotation, Vector3.Cross(ulDownR, transform.right), -ulDownR);
                    _invRestLL_R = ComputeAxisInverse(_mRLLT.rotation, Vector3.Cross(llDownR, transform.right), -llDownR);
                    _invRestFoot_R = ComputeAxisInverse(_mRFootT.rotation, footFwdR, Vector3.Cross(footFwdR, transform.right));
                    if (_mRToesT != null) _restLocalToes_R = Quaternion.Inverse(_mRFootT.rotation) * _mRToesT.rotation;
                    _mThighLenAvg = 0.5f * (_mThighLenAvg + Vector3.Distance(_mRULT.position, _mRLLT.position));
                }
                if (_mLLLT != null && _mRLLT != null)
                {
                    float restShinMinY = Mathf.Min(_mLLLT.position.y, _mRLLT.position.y);
                    // Approximate knee flesh radius below knee joint when lower leg is horizontal along floor (~4.5cm)
                    _millLegSurfaceOffsetY = Mathf.Clamp(restShinMinY * 0.11f, 0.038f, 0.056f);
                }
                _bonesCached = _mHipsT != null && _mChestT != null;
            }
        }

        private static Quaternion ComputeAxisInverse(Quaternion boneRotW, Vector3 fwd, Vector3 up)
        {
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
            Quaternion refRot = Quaternion.LookRotation(fwd.normalized, up.normalized);
            return Quaternion.Inverse(refRot) * boneRotW;
        }

        public int DetectVariantIndex()
        {
            if (softBody == null) CacheReferences();
            if (softBody == null) return 0;
            if (softBody.rigTuning.collisionRadius > 0.075f) return 2; // PlusXL
            if (softBody.rigTuning.breastsCowWeight < 50f) return 1;   // Cow0
            return 0;                                                  // Cow100
        }

        public KneelVariantGroupCalibration GetGroupCalibration(int variantIndex, int groupIndex)
        {
            if (groupCalibrations == null || variantIndex < 0 || variantIndex > 2 || groupIndex < 0 || groupIndex > 1)
                return null;
            int idx = variantIndex * 2 + groupIndex;
            return (idx >= 0 && idx < groupCalibrations.Length) ? groupCalibrations[idx] : null;
        }

        public KneelMotionEntry GetMotionEntry(int variantIndex, int motionIndex)
        {
            if (motionEntries == null || variantIndex < 0 || variantIndex > 2 || motionIndex < 0 || motionIndex > 5)
                return null;
            int idx = variantIndex * 6 + motionIndex;
            return (idx >= 0 && idx < motionEntries.Length) ? motionEntries[idx] : null;
        }

        private void EnsureBaselineCaptured()
        {
            if (_hasBaselineTransform) return;
            _baselineLocalPos = transform.localPosition;
            _baselineLocalRot = transform.localRotation;
            _hasBaselineTransform = true;

            if (gpz != null && _savedExternalPlugTransform == null)
            {
                Transform sharedPlugT = (_boundSharedRig != null && _boundSharedRig.plugRoot != null) ? _boundSharedRig.plugRoot.transform : null;
                if (gpz.worldPlugTransform != sharedPlugT)
                    _savedExternalPlugTransform = gpz.worldPlugTransform;
            }
        }

        private void GetBaselineWorldPose(out Vector3 originWorld, out Quaternion rotWorld)
        {
            EnsureBaselineCaptured();
            if (transform.parent != null)
            {
                originWorld = transform.parent.TransformPoint(_baselineLocalPos);
                rotWorld = transform.parent.rotation * _baselineLocalRot;
            }
            else
            {
                originWorld = _baselineLocalPos;
                rotWorld = _baselineLocalRot;
            }
        }

        public void RegisterKneelStateEnter(SelfHandBreastStateBehaviour owner, int motionIndex, float normTime = 0f)
        {
            if (owner == null) return;
            CacheReferences();
            EnsureBaselineCaptured();
            if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                _activeStates.Clear();
            if (!_activeStates.Contains(owner)) _activeStates.Add(owner);
            int clamped = Mathf.Clamp(motionIndex, 0, 5);
            if (ActiveMotionIndex != clamped)
            {
                ActiveMotionIndex = clamped;
                _hasPlantedKneel = false;
                _plantedMotionKey = -1;
            }
            _currentStateNormTime = normTime;
            KneelPartnerActive = true;
        }

        public void SyncKneelStateUpdate(SelfHandBreastStateBehaviour owner, int motionIndex, float normTime)
        {
            if (owner == null) return;
            if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                _activeStates.Clear();
            if (!_activeStates.Contains(owner)) _activeStates.Add(owner);
            int clamped = Mathf.Clamp(motionIndex, 0, 5);
            if (ActiveMotionIndex != clamped)
            {
                ActiveMotionIndex = clamped;
                _hasPlantedKneel = false;
                _plantedMotionKey = -1;
            }
            _currentStateNormTime = normTime;
            KneelPartnerActive = true;
        }

        public bool UnregisterKneelStateExit(SelfHandBreastStateBehaviour owner)
        {
            if (owner != null) _activeStates.Remove(owner);
            if (_activeStates.Count == 0)
            {
                ForceClearKneelStates(false);
                return true;
            }
            return false;
        }

        public void ForceClearKneelStates(bool immediate)
        {
            _activeStates.Clear();
            bool wasActive = KneelPartnerActive;
            KneelPartnerActive = false;
            ActiveMotionIndex = -1;
            ActiveBodyCapCount = 0;
            _liveCapCount = 0;
            _hasPlantedKneel = false;
            _plantedMotionKey = -1;

            if (!wasActive && !immediate) return;

            if (gpz != null)
            {
                gpz.ClearExternalBodyContourCapsules();
                gpz.ClearExternalFrontWallSquishPlane();
                gpz.ClearExternalRealDentParamsOverride();
                if (_boundSharedRig != null && _boundSharedRig.plugRoot != null && gpz.worldPlugTransform == _boundSharedRig.plugRoot.transform)
                    gpz.worldPlugTransform = _savedExternalPlugTransform;
            }
            if (softBody != null)
            {
                softBody.ClearExternalForwardStretch();
                softBody.ClearExternalSelfGrabUpwardExpand();
            }
            if (handRig != null)
            {
                handRig.ClearExternalHandFrontStopZ();
                handRig.ClearLateralArmSqueezePartnerGuard();
                handRig.ClearExternalBreastGatherOverride();
                if (_appliedScopedHandPoseOverride)
                {
                    handRig.ClearLiveFingerBreastConform();
                    handRig.ClearLapScopedClippingGuards();
                    handRig.ClearJointAngleOverrides();
                    handRig.ClearExternalBodyContourMirror();
                    _appliedScopedHandPoseOverride = false;
                }
            }
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this)
            {
                _boundSharedRig.activeOwner = null;
                if (_boundSharedRig.partnerInstance != null)
                    _boundSharedRig.partnerInstance.SetActive(false);
            }
        }

        private float EvalLiveBodyCapClearanceM(Vector3 worldPt)
        {
            if (_liveCapCount <= 0) return 999f;
            return GPZOpenXRContactBridge.EvaluateBodyCapSDF(worldPt, _liveCapAW, _liveCapBW, _liveCapCount, _liveCapSmoothK);
        }

        private static float SamplePeriodicWave25(float[] wave, float normTime)
        {
            if (wave == null || wave.Length < 2) return 0.5f;
            int count = wave.Length;
            int period = count - 1;
            float ph = normTime - Mathf.Floor(normTime);
            float fIdx = ph * period;
            int i1 = Mathf.FloorToInt(fIdx) % period;
            if (i1 < 0) i1 += period;
            int i0 = (i1 - 1 + period) % period;
            int i2 = (i1 + 1) % period;
            int i3 = (i1 + 2) % period;
            float t = fIdx - Mathf.Floor(fIdx);
            float t2 = t * t;
            float t3 = t2 * t;
            float p0 = wave[i0], p1 = wave[i1], p2 = wave[i2], p3 = wave[i3];
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        private void LateUpdate()
        {
            if (!KneelPartnerActive || !isCalibrated) return;
            StepPreSoftBody(Time.deltaTime);
        }

        public void StepPreSoftBody(float dt)
        {
            if (!enabled || !KneelPartnerActive || !isCalibrated) return;
            CacheReferences();
            if (!_bonesCached || _mHipsT == null) return;

            int vIdx = DetectVariantIndex();
            int mIdx = Mathf.Clamp(ActiveMotionIndex, 0, 5);
            var entry = GetMotionEntry(vIdx, mIdx);
            if (entry == null) return;
            var grp = GetGroupCalibration(vIdx, entry.groupIndex);
            if (grp == null) return;
            // Unify Scene 0 standing partner leg spread & head height on M0/M1 (Group 0) to match M2..M5 (Group 1)
            // across all 3 body variants so legs/head/VR viewpoint stay 100% consistent across every Scene 0 motion.
            var partnerGrp = (entry.groupIndex == 0) ? (GetGroupCalibration(vIdx, 1) ?? grp) : grp;

            GetBaselineWorldPose(out Vector3 baseOrigW, out Quaternion baseRotW);
            Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

            // 1. Update live world-space 8-capsule 3D partner body contour SDF (matched to active partnerGrp mesh)
            int capN = Mathf.Clamp(partnerGrp.bodyCapCount, 0, 8);
            _liveCapCount = capN;
            _liveCapSmoothK = partnerGrp.bodyCapSmoothK;
            for (int i = 0; i < capN; i++)
            {
                Vector3 aL = new Vector3(partnerGrp.bodyCapALocal[i].x, partnerGrp.bodyCapALocal[i].y, partnerGrp.bodyCapALocal[i].z);
                Vector3 bL = new Vector3(partnerGrp.bodyCapBLocal[i].x, partnerGrp.bodyCapBLocal[i].y, partnerGrp.bodyCapBLocal[i].z);
                Vector3 aW = baseOrigW + baseRotW * aL;
                Vector3 bW = baseOrigW + baseRotW * bL;
                _liveCapAW[i] = new Vector4(aW.x, aW.y, aW.z, 0f);
                _liveCapBW[i] = new Vector4(bW.x, bW.y, bW.z, partnerGrp.bodyCapBLocal[i].w);
            }

            // 2. Apply Milltina 90deg upright kneeling posture + per-motion Z alignment / 01-1 peak lock
            Vector3 hipsLocal = invBaseRotW * (_mHipsT.position - baseOrigW);
            float rawHipsZ = hipsLocal.z;
            if (entry.lockPeakBreastForeAftOnly && entry.peakUpperBonePoses != null && entry.peakUpperBonePoses.Length > 0)
            {
                for (int bi = 0; bi < entry.peakUpperBonePoses.Length; bi++)
                {
                    if (_millBoneMap.TryGetValue(entry.peakUpperBonePoses[bi].bone, out Transform bt) && bt != null)
                        bt.localRotation = entry.peakUpperBonePoses[bi].localRotation;
                }
                hipsLocal.x = entry.peakHipsXLocal;
            }

            float mappedZ = (Mathf.Abs(entry.hipsZAmpScale - 1.0f) > 1e-4f)
                ? (entry.clipMaxHipsZLocal + (rawHipsZ - entry.clipMaxHipsZLocal) * entry.hipsZAmpScale)
                : rawHipsZ;
            hipsLocal.z = mappedZ + entry.hipsZShiftMeters;
            _mHipsT.position = baseOrigW + baseRotW * hipsLocal;

            ApplyUprightKneelPosture(vIdx, mIdx, entry, baseOrigW, baseRotW, invBaseRotW);

            // 3. Apply shared upright standing partner (unified Group 1 leg spread & head height) & plug root
            ApplySharedPartnerAndPlug(vIdx, grp, partnerGrp, baseOrigW, baseRotW);

            // 3b. Abolish clip head swing & aim Milltina toward the active camera (or standing partner eyes)
            ApplyKneelHeadGaze(baseOrigW, baseRotW, invBaseRotW);

            // 4. Push 3D body-contour GPU squish, 3D SDF hand-stop, 01-1 underLift, and 01-5 vertical pump + arm flexion guard
            if (gpz != null)
            {
                gpz.activeSocketMode = grp.socketMode;
                if (entry.enableBodyContourSquish && capN > 0)
                {
                    gpz.SetExternalBodyContourCapsules(
                        _liveCapAW, _liveCapBW, capN,
                        partnerGrp.bodyCapSoftnessMeters, partnerGrp.bodyCapSmoothK,
                        partnerGrp.bodyCapMaxSpreadMeters, partnerGrp.bodyCapSpreadGain,
                        partnerGrp.bodyCapNormalBlend, partnerGrp.bodyCapShadeDepthMeters);
                    ActiveBodyCapCount = capN;
                }
                else
                {
                    gpz.ClearExternalBodyContourCapsules();
                    ActiveBodyCapCount = 0;
                }

                // Scoped strictly to Scene 0 Group 1 (M2..M5) across all 3 body variants:
                // Tight GPU contact channel (effRad=0.80, margin=0.5mm, soft=12mm) + constant-volume lateral squeeze
                // ("包まれてる感" matched to real plug diameter), leaving M0..M1 and all other scenes 100% bit-identical.
                bool tightPlugCleavage = (mIdx >= 2 && mIdx <= 5);
                if (tightPlugCleavage)
                    gpz.SetExternalRealDentParamsOverride(true, 0.80f, 0.0005f, 0.012f);
                else
                    gpz.ClearExternalRealDentParamsOverride();
            }

            if (softBody != null)
            {
                bool fwdWrapVariants = (mIdx >= 2 && mIdx <= 5) && (vIdx == 0 || vIdx == 1);
                if (fwdWrapVariants)
                {
                    // Shift Cow0/Cow100 breasts gently forward (+6..7mm, 0 axial stretch -> preserves exact 1.000x volume & low skin strain)
                    // so the front half of the visual plug sits enveloped inside the cleavage (PlusXL already wraps +42..52mm -> 0 slide).
                    float fwdSlide = (vIdx == 1) ? 0.006f : 0.007f; // Cow0: +6mm, Cow100: +7mm
                    softBody.SetExternalForwardStretch(0f, fwdSlide, 0f);
                }
                else
                {
                    softBody.ClearExternalForwardStretch();
                }

                // Scoped strictly to Scene 0 M2 (通常パイズリ) & M3 (小刻みズリ) across all 3 body variants:
                // - M2: Cow0 +20%, PlusXL +16% (~+20% tip/palm with lateral fullness), Cow100 (体型2) +44% (further +20% upward!).
                // - M3: Same upward peaks (Cow100 further +20% upward) + trim bottom 50% across all 3 body variants!
                if (mIdx == 2)
                {
                    if (vIdx == 0)      softBody.SetExternalSelfGrabUpwardExpand(0.44f, -0.0020f, 14.0f, 0f, 0f);
                    else if (vIdx == 2) softBody.SetExternalSelfGrabUpwardExpand(0.16f, -0.0005f, 8.0f, 0f, 0f);
                    else                softBody.SetExternalSelfGrabUpwardExpand(0.20f, -0.0020f, 8.0f, 0f, 0f);
                }
                else if (mIdx == 3)
                {
                    if (vIdx == 0)      softBody.SetExternalSelfGrabUpwardExpand(0.44f, 0.0055f, 14.0f, 0.50f, 0.0014f);
                    else if (vIdx == 2) softBody.SetExternalSelfGrabUpwardExpand(0.16f, 0.0070f, 8.0f, 0.50f, 0.0012f);
                    else                softBody.SetExternalSelfGrabUpwardExpand(0.20f, 0.0055f, 8.0f, 0.50f, 0.0012f);
                }
                else
                {
                    softBody.ClearExternalSelfGrabUpwardExpand();
                }
            }

            if (handRig != null)
            {
                if (entry.lockPeakBreastForeAftOnly)
                    handRig.targetUnderLiftMeters = entry.peakSolvedUnderLiftMeters;

                bool tightPlugCleavage = (mIdx >= 2 && mIdx <= 5);
                if (tightPlugCleavage)
                {
                    // Volume-preserving lateral compression (1/sqrt(1-s) radial fullness, det == 1.000!) + inward yaw
                    // brings the front domes forward & inward around the plug for plush enveloping contact with low strain.
                    bool isLatArm = (mIdx == 5);
                    if (vIdx == 1) // 体型 1 (Cow0)
                    {
                        handRig.SetExternalBreastGatherOverride(
                            true,
                            isLatArm ? -0.0025f : 0.0005f,
                            isLatArm ? 21.5f : 22.0f,
                            isLatArm ? 0.865f : 0.845f,
                            isLatArm ? 0.085f : 0.095f,
                            ignoreBodyFitWeight: false,
                            preserveLateralVolume: true);
                    }
                    else if (vIdx == 0) // 体型 2 (Cow100)
                    {
                        handRig.SetExternalBreastGatherOverride(
                            true,
                            isLatArm ? -0.0005f : 0.0012f,
                            isLatArm ? 20.5f : 21.0f,
                            isLatArm ? 0.860f : 0.835f,
                            isLatArm ? 0.095f : 0.105f,
                            ignoreBodyFitWeight: false,
                            preserveLateralVolume: true);
                    }
                    else // 体型 3 (PlusXL)
                    {
                        handRig.SetExternalBreastGatherOverride(
                            true,
                            isLatArm ? -0.0095f : -0.0030f,
                            isLatArm ? 17.0f : 9.0f,
                            isLatArm ? 0.960f : 0.935f,
                            isLatArm ? 0.110f : 0.080f,
                            ignoreBodyFitWeight: false,
                            preserveLateralVolume: true);
                    }
                }
                else
                {
                    handRig.ClearExternalBreastGatherOverride();
                }

                // Scoped strictly to Scene 0 PlusXL (vIdx==2) M0..M4 & Cow100 (vIdx==0) M4:
                // Mirror the live 8-capsule GPZ_BodyContourSquish into SelfHandBreastRigController so palm,
                // all 4 fingers, and thumb conform directly to the TRUE GPU-squished breast surface on the
                // rear-outer flank (hands start behind partner wall -> move 1:1 with breasts on M0/M1 without
                // reversing, zero breast burial, zero floating palm/fingers!).
                bool scopedHandFingerFix = (vIdx == 2 && mIdx >= 0 && mIdx <= 4) || (vIdx == 0 && mIdx == 4);
                if (scopedHandFingerFix)
                {
                    bool isPlusXL = (vIdx == 2);
                    bool isPlusXlM0 = isPlusXL && (mIdx == 0);
                    bool isPlusXlM1 = isPlusXL && (mIdx == 1);
                    float sockLiftM = isPlusXlM0 ? -0.012f : (isPlusXlM1 ? -0.004f : (isPlusXL ? -0.006f : -0.016f));
                    float sockOutM  = isPlusXlM0 ?  0.048f : (isPlusXlM1 ?  0.044f : (isPlusXL ?  0.046f :  0.034f));
                    float sockBackM = isPlusXlM0 ?  0.076f : (isPlusXL   ?  0.068f :  0.038f);
                    float yawDelta  = isPlusXlM0 ? -32.0f  : (isPlusXlM1 ? -40.0f  : (isPlusXL ? -42.0f  : -36.0f));
                    float poleDelta = isPlusXlM0 ?  24.0f  : (isPlusXlM1 ?  24.0f  : (isPlusXL ?  26.0f  :  18.0f));
                    float wristFlex = isPlusXlM0 ?  -2.5f  : (isPlusXlM1 ?  -4.0f  : (isPlusXL   ?  -2.0f  :  -2.5f));
                    float fingerClr = isPlusXlM1 ? -0.0032f : 0.0005f;
                    if (entry.enableBodyContourSquish && capN > 0)
                    {
                        handRig.SetExternalBodyContourMirror(
                            _liveCapAW, _liveCapBW, capN,
                            partnerGrp.bodyCapSoftnessMeters, partnerGrp.bodyCapSmoothK,
                            partnerGrp.bodyCapMaxSpreadMeters, partnerGrp.bodyCapSpreadGain);
                    }
                    else
                    {
                        handRig.ClearExternalBodyContourMirror();
                    }
                    handRig.SetLapScopedClippingGuards(
                        handSocketLiftMeters: sockLiftM,
                        m7ElbowAbdomenGuard: false,
                        m7PlusXLArmBreastGuard: false,
                        handSocketOutwardMeters: sockOutM,
                        handSocketBackMeters: sockBackM);
                    handRig.SetJointAngleOverrides(
                        true,
                        handRig.wristDorsiflexOffsetDeg,
                        handRig.wristYawOffsetDeg + yawDelta,
                        handRig.wristRollOffsetDeg,
                        handRig.shoulderElbowPoleOffsetDeg + poleDelta);
                    handRig.SetLiveFingerBreastConform(true, targetClearanceMeters: fingerClr, extraWristFlexDeg: wristFlex);
                    handRig.ClearExternalHandFrontStopZ();
                    _appliedScopedHandPoseOverride = true;
                }
                else
                {
                    if (_appliedScopedHandPoseOverride)
                    {
                        handRig.ClearLiveFingerBreastConform();
                        handRig.ClearLapScopedClippingGuards();
                        handRig.ClearJointAngleOverrides();
                        handRig.ClearExternalBodyContourMirror();
                        _appliedScopedHandPoseOverride = false;
                    }
                    if ((entry.enableBodyContourSquish || entry.enableLateralPartnerGuard) && capN > 0)
                        handRig.SetExternalHandObstacleStop(true, _evalLiveBodyCapClearanceFn, entry.handStopMarginMeters, 0.16f);
                    else
                        handRig.ClearExternalHandFrontStopZ();
                }

                if (entry.enableLateralPartnerGuard)
                {
                    handRig.SetLateralArmSqueezePartnerGuard(true, entry.lateralShoulderRetractMeters, entry.lateralElbowFlexDeg);
                    if (entry.lateralPumpSpanMeters > 1e-5f)
                    {
                        float liveNormTime = (animator != null && !animator.IsInTransition(0))
                            ? animator.GetCurrentAnimatorStateInfo(0).normalizedTime
                            : _currentStateNormTime;
                        float pump01 = SamplePeriodicWave25(entry.lateralPumpWave25, liveNormTime);
                        handRig.SetLateralArmSqueezePump(pump01, entry.lateralPumpSpanMeters);
                    }
                }
                else
                {
                    handRig.ClearLateralArmSqueezePartnerGuard();
                }
            }
        }

        private Vector3 ResolvePartnerEyeFallbackWorld(Vector3 baseOrigW, Quaternion baseRotW)
        {
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this && _boundSharedRig.partnerInstance != null)
            {
                if (_boundSharedRig.partnerBones.TryGetValue(HumanBodyBones.Head, out Transform pHead) && pHead != null)
                    return pHead.position + pHead.up * 0.085f + pHead.forward * 0.095f;
                if (_boundSharedRig.partnerBones.TryGetValue(HumanBodyBones.Neck, out Transform pNeck) && pNeck != null)
                    return pNeck.position + pNeck.up * 0.145f + pNeck.forward * 0.085f;
            }
            return baseOrigW + baseRotW * new Vector3(0f, 1.32f, 0.36f);
        }

        private void ApplyKneelHeadGaze(Vector3 baseOrigW, Quaternion baseRotW, Quaternion invBaseRotW)
        {
            if ((!abolishHeadSwing && !lookAtCamera) || _mHeadT == null) return;

            Quaternion chestFrameW = _mChestT != null
                ? (_mChestT.rotation * Quaternion.Inverse(_restChestRotLocal))
                : baseRotW;

            if (!lookAtCamera)
            {
                // Abolish all head nodding/swinging: hold Neck/Head steady upright facing straight forward
                if (_mNeckT != null)
                    _mNeckT.rotation = Quaternion.Slerp(chestFrameW, baseRotW, 0.40f) * _restNeckRotLocal;
                _mHeadT.rotation = baseRotW * _restHeadRotLocal;
                LastGazeTargetWorld = _mHeadT.position + (baseRotW * Vector3.forward);
                LastHeadGazeAngleDeg = 0f;
                LastHeadRollDeg = 0f;
                return;
            }

            Vector3 fallbackEyeW = ResolvePartnerEyeFallbackWorld(baseOrigW, baseRotW);
            Vector3 targetW = fallbackEyeW;

            Camera cam = followCameraWithHead ? Camera.main : null;
            if (cam != null && cam.isActiveAndEnabled)
            {
                Vector3 camPosW = cam.transform.position;
                Vector3 toCamW = camPosW - _mHeadT.position;
                float dist = toCamW.magnitude;
                if (dist >= 0.12f && dist <= 8.0f)
                {
                    Vector3 toCamL = invBaseRotW * (toCamW / dist);
                    // Only track camera when it is in front of Milltina (prevents neck flip when orbiting behind her)
                    if (toCamL.z >= -0.15f)
                        targetW = camPosW;
                }
            }

            Vector3 dirW = targetW - _mHeadT.position;
            if (dirW.sqrMagnitude < 1e-6f) dirW = baseRotW * Vector3.forward;
            Vector3 dirL = (invBaseRotW * dirW).normalized;

            float rawYawDeg = Mathf.Atan2(dirL.x, dirL.z) * Mathf.Rad2Deg;
            float horizLen = Mathf.Sqrt(dirL.x * dirL.x + dirL.z * dirL.z);
            float rawPitchDeg = -Mathf.Atan2(dirL.y, horizLen) * Mathf.Rad2Deg;

            float clampedYaw = Mathf.Clamp(rawYawDeg, -55f, 55f);
            float clampedPitch = Mathf.Clamp(rawPitchDeg, -58f, 35f);

            // 0 deg roll strictly abolishes all clip head-tilt/nod/turn swing while aiming directly at the camera
            Quaternion targetHeadFrameW = baseRotW * Quaternion.Euler(clampedPitch, clampedYaw, 0f);
            if (_mNeckT != null)
                _mNeckT.rotation = Quaternion.Slerp(chestFrameW, targetHeadFrameW, 0.38f) * _restNeckRotLocal;
            _mHeadT.rotation = targetHeadFrameW * _restHeadRotLocal;

            Vector3 headFwdW = targetHeadFrameW * Vector3.forward;
            LastGazeTargetWorld = targetW;
            LastHeadGazeAngleDeg = Vector3.Angle(headFwdW, dirW.normalized);
            LastHeadRollDeg = 0f;
        }

        private void ApplyUprightKneelPosture(
            int vIdx,
            int mIdx,
            KneelMotionEntry entry,
            Vector3 baseOrigW,
            Quaternion baseRotW,
            Quaternion invBaseRotW)
        {
            Vector3 upW = baseRotW * Vector3.up;
            Vector3 fwdW = baseRotW * Vector3.forward;
            Vector3 rightW = baseRotW * Vector3.right;

            // Remove all forward torso/pelvis lean (pitch=0 on Hips/Spine/Chest/UpperChest) while preserving natural yaw/roll sway
            Quaternion ZeroPitchBase(Quaternion animW, Quaternion restLocal, float yawScale, float rollScale)
            {
                Quaternion restW = baseRotW * restLocal;
                Quaternion dLocal = invBaseRotW * (animW * Quaternion.Inverse(restW)) * baseRotW;
                Vector3 e = dLocal.eulerAngles;
                float yaw = (e.y > 180f ? e.y - 360f : e.y) * yawScale;
                float roll = (e.z > 180f ? e.z - 360f : e.z) * rollScale;
                return baseRotW * Quaternion.Euler(0f, yaw, roll) * restLocal;
            }
            Quaternion animHipsW = _mHipsT.rotation;
            Quaternion animSpineW = _mSpineT != null ? _mSpineT.rotation : (baseRotW * _restSpineRotLocal);
            Quaternion animChestW = _mChestT != null ? _mChestT.rotation : (baseRotW * _restChestRotLocal);
            Quaternion animUChestW = _mUpperChestT != null ? _mUpperChestT.rotation : (baseRotW * _restUpperChestRotLocal);
            _mHipsT.rotation = ZeroPitchBase(animHipsW, _restHipsRotLocal, 0.70f, 0.70f);
            if (_mSpineT != null) _mSpineT.rotation = ZeroPitchBase(animSpineW, _restSpineRotLocal, 0.80f, 0.80f);
            if (_mChestT != null) _mChestT.rotation = ZeroPitchBase(animChestW, _restChestRotLocal, 0.85f, 0.85f);
            if (_mUpperChestT != null) _mUpperChestT.rotation = ZeroPitchBase(animUChestW, _restUpperChestRotLocal, 0.85f, 0.85f);

            int motionKey = vIdx * 10 + mIdx;
            if (!_hasPlantedKneel || _plantedMotionKey != motionKey)
            {
                // Initial 90deg knee calibration (vertical thighs, horizontal shins on floor)
                if (_mLULT != null) _mLULT.rotation = Quaternion.LookRotation(fwdW, upW) * _invRestUL_L;
                if (_mRULT != null) _mRULT.rotation = Quaternion.LookRotation(fwdW, upW) * _invRestUL_R;
                if (_mLLLT != null) _mLLLT.rotation = Quaternion.LookRotation(-upW, fwdW) * _invRestLL_L;
                if (_mRLLT != null) _mRLLT.rotation = Quaternion.LookRotation(-upW, fwdW) * _invRestLL_R;

                Vector3 fFwd = (baseRotW * new Vector3(0f, -0.08f, -0.9968f)).normalized;
                Vector3 fUp = Vector3.Cross(fFwd, rightW).normalized;
                if (_mLFootT != null) _mLFootT.rotation = Quaternion.LookRotation(fFwd, fUp) * _invRestFoot_L;
                if (_mRFootT != null) _mRFootT.rotation = Quaternion.LookRotation(fFwd, fUp) * _invRestFoot_R;
                if (_mLToesT != null && _mLFootT != null) _mLToesT.rotation = _mLFootT.rotation * _restLocalToes_L;
                if (_mRToesT != null && _mRFootT != null) _mRToesT.rotation = _mRFootT.rotation * _restLocalToes_R;

                if (_mLLLT != null && _mRLLT != null)
                {
                    float kneeMinYLocal = Mathf.Min(
                        (invBaseRotW * (_mLLLT.position - baseOrigW)).y,
                        (invBaseRotW * (_mRLLT.position - baseOrigW)).y);
                    float shiftY = _millLegSurfaceOffsetY - kneeMinYLocal;
                    _mHipsT.position += upW * shiftY;
                }

                _cachedUprightHipsYLocal = (invBaseRotW * (_mHipsT.position - baseOrigW)).y;
                if (_mLULT != null && _mRULT != null && _mLLLT != null && _mRLLT != null && _mLFootT != null && _mRFootT != null)
                {
                    _plantedKneeLLocal = invBaseRotW * (_mLLLT.position - baseOrigW);
                    _plantedKneeRLocal = invBaseRotW * (_mRLLT.position - baseOrigW);
                    _plantedLLRotLLocal = invBaseRotW * _mLLLT.rotation;
                    _plantedLLRotRLocal = invBaseRotW * _mRLLT.rotation;
                    _plantedFootRotLLocal = invBaseRotW * _mLFootT.rotation;
                    _plantedFootRotRLocal = invBaseRotW * _mRFootT.rotation;
                    if (_mLToesT != null) _plantedToesRotLLocal = invBaseRotW * _mLToesT.rotation;
                    if (_mRToesT != null) _plantedToesRotRLocal = invBaseRotW * _mRToesT.rotation;
                    float hipMidYLocal = 0.5f * ((invBaseRotW * (_mLULT.position - baseOrigW)).y + (invBaseRotW * (_mRULT.position - baseOrigW)).y);
                    _hipsToHipMidOffsetY = _cachedUprightHipsYLocal - hipMidYLocal;
                    _hasPlantedKneel = true;
                    _plantedMotionKey = motionKey;
                }
            }
            else if (_mLULT != null && _mRULT != null && _mLLLT != null && _mRLLT != null)
            {
                // Rigid-thigh circular arc around planted knees -> 0mm knee/foot sliding
                Vector3 hpL = invBaseRotW * (_mHipsT.position - baseOrigW);
                if (entry.lockPeakBreastForeAftOnly)
                {
                    hpL.y = _cachedUprightHipsYLocal;
                }
                else
                {
                    float kneeMidY = 0.5f * (_plantedKneeLLocal.y + _plantedKneeRLocal.y);
                    float kneeMidZ = 0.5f * (_plantedKneeLLocal.z + _plantedKneeRLocal.z);
                    float dz = Mathf.Clamp(hpL.z - kneeMidZ, -_mThighLenAvg * 0.55f, _mThighLenAvg * 0.55f);
                    float hipJointY = kneeMidY + Mathf.Sqrt(Mathf.Max(0.01f, _mThighLenAvg * _mThighLenAvg - dz * dz));
                    hpL.y = hipJointY + _hipsToHipMidOffsetY;
                }
                _mHipsT.position = baseOrigW + baseRotW * hpL;

                AimThighToPlantedKnee(_mLULT, _mLLLT, _mLFootT, _mLToesT, _invRestUL_L,
                    baseOrigW + baseRotW * _plantedKneeLLocal, baseRotW * _plantedLLRotLLocal,
                    baseRotW * _plantedFootRotLLocal, baseRotW * _plantedToesRotLLocal, rightW, fwdW);
                AimThighToPlantedKnee(_mRULT, _mRLLT, _mRFootT, _mRToesT, _invRestUL_R,
                    baseOrigW + baseRotW * _plantedKneeRLocal, baseRotW * _plantedLLRotRLocal,
                    baseRotW * _plantedFootRotRLocal, baseRotW * _plantedToesRotRLocal, rightW, fwdW);
            }
        }

        private static void AimThighToPlantedKnee(
            Transform ul, Transform ll, Transform ft, Transform ts, Quaternion invRestUL,
            Vector3 targetKneeW, Quaternion pLLRotW, Quaternion pFtRotW, Quaternion pTsRotW,
            Vector3 rightW, Vector3 fallbackFwdW)
        {
            Vector3 uDown = (targetKneeW - ul.position).normalized;
            Vector3 uFwd = Vector3.Cross(uDown, rightW);
            if (uFwd.sqrMagnitude < 1e-5f) uFwd = fallbackFwdW;
            uFwd.Normalize();
            ul.rotation = Quaternion.LookRotation(uFwd, -uDown) * invRestUL;
            ll.rotation = pLLRotW;
            if (ft != null) ft.rotation = pFtRotW;
            if (ts != null) ts.rotation = pTsRotW;
        }

        private void ApplySharedPartnerAndPlug(int vIdx, KneelVariantGroupCalibration plugGrp, KneelVariantGroupCalibration partnerGrp, Vector3 baseOrigW, Quaternion baseRotW)
        {
            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            // Update unified plug transform: when Group 0 uses Group 1's lowered wider-legged partner pose,
            // anchor the plug base onto Group 1's partner pelvis and aim smoothly into Group 0's cleavage tip!
            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("KneelUnifiedPlugRoot_Runtime");
                if (Application.isPlaying) rig.plugRoot.hideFlags = HideFlags.DontSave;
            }
            Vector3 plugBaseLocal = partnerGrp.unifiedPlugBaseLocal;
            Vector3 plugAxisLocal = plugGrp.unifiedPlugAxisLocal;
            if (plugGrp.groupIndex == 0 && partnerGrp != plugGrp)
            {
                Vector3 g0TipLocal = plugGrp.unifiedPlugBaseLocal + plugGrp.unifiedPlugAxisLocal.normalized * Mathf.Max(0.06f, plugGrp.plugLengthMeters);
                Vector3 aimLocal = g0TipLocal - plugBaseLocal;
                if (aimLocal.sqrMagnitude > 1e-6f)
                    plugAxisLocal = aimLocal.normalized;
            }
            Vector3 plugBaseW = baseOrigW + baseRotW * plugBaseLocal;
            Vector3 plugAxisW = (baseRotW * plugAxisLocal).normalized;
            Vector3 safeUp = Mathf.Abs(Vector3.Dot(plugAxisW, Vector3.up)) > 0.96f ? Vector3.back : Vector3.up;
            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, Quaternion.LookRotation(plugAxisW, safeUp));
            LastUnifiedPlugBaseWorld = plugBaseW;
            LastUnifiedPlugAxisWorld = plugAxisW;
            if (gpz != null) gpz.worldPlugTransform = rig.plugRoot.transform;

            // Spawn & pose shared standing partner rig (keep GameObject active for eye POV/bone tracking; toggle renderers via showPartnerMeshInPlayMode)
            bool wantPartner = partnerPrefab != null && (!Application.isPlaying || autoSpawnPartnerInPlayMode);
            if (!wantPartner)
            {
                if (rig.partnerInstance != null && rig.partnerInstance.activeSelf)
                    rig.partnerInstance.SetActive(false);
                return;
            }

            if (rig.partnerInstance == null)
            {
                rig.partnerInstance = Instantiate(partnerPrefab);
                rig.partnerInstance.name = "KneelUprightPartner_Runtime";
                if (Application.isPlaying) rig.partnerInstance.hideFlags = HideFlags.DontSave;
                rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
                rig.lastAppliedRendererVis = -1;
                rig.partnerAnimator = rig.partnerInstance.GetComponentInChildren<Animator>(true);
                rig.partnerBones.Clear();
                if (rig.partnerAnimator != null)
                {
                    rig.partnerAnimator.enabled = false;
                    rig.partnerHips = rig.partnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                    {
                        if (hb == HumanBodyBones.LastBone) continue;
                        Transform bt = rig.partnerAnimator.GetBoneTransform(hb);
                        if (bt != null) rig.partnerBones[hb] = bt;
                    }
                }
                rig.lastAppliedGroupKey = -1;
            }

            if (!rig.partnerInstance.activeSelf) rig.partnerInstance.SetActive(true);
            SyncPartnerRenderersVisible(rig, showPartnerMeshInPlayMode);

            rig.partnerInstance.transform.SetPositionAndRotation(
                baseOrigW + baseRotW * partnerGrp.partnerRootLocalPos,
                baseRotW * partnerGrp.partnerRootLocalRot);
            rig.partnerInstance.transform.localScale = Vector3.one;

            int groupKey = vIdx * 2 + partnerGrp.groupIndex;
            if (rig.lastAppliedGroupKey != groupKey)
            {
                if (rig.partnerHips != null) rig.partnerHips.localPosition = partnerGrp.partnerHipsLocalPos;
                if (partnerGrp.bonePoses != null)
                {
                    for (int i = 0; i < partnerGrp.bonePoses.Length; i++)
                    {
                        if (rig.partnerBones.TryGetValue(partnerGrp.bonePoses[i].bone, out Transform bt) && bt != null)
                            bt.localRotation = partnerGrp.bonePoses[i].localRotation;
                    }
                }
                rig.lastAppliedGroupKey = groupKey;
            }
        }
    }
}
