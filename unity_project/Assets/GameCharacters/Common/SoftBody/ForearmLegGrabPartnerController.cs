using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    [Serializable]
    public class ForearmLegGrabSampleFrame
    {
        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;
        public Vector3 hipsLocalPos;
        public Quaternion[] bodyBoneLocalRots = Array.Empty<Quaternion>();

        // Pelvis-anchored vertical plug pose relative to Milltina root
        public Vector3 plugBaseLocal;
        public Vector3 plugAxisLocal = Vector3.up;
        public Quaternion plugRotLocal = Quaternion.identity;

        // Variant-specific breast underside support surface height relative to Milltina root Y
        public float supportSurfaceLocalY;

        // Variant-specific Milltina upper-limb + 30 finger bone local rotations (38 bones)
        // Applied directly after thoracic flexion; shoulders & 30 fingers use these while arms/hands
        // lock rigidly onto the partner's live thighs via analytical 2-bone IK below.
        public Quaternion[] milltinaArmBoneLocalRots = Array.Empty<Quaternion>();

        // Exact live thigh-locked targets in partner's corresponding UpperLeg local space
        // (Left arm -> partner RightUpperLeg [-X], Right arm -> partner LeftUpperLeg [+X])
        // Guarantees 0.000mm hand-to-thigh detachment across all cycles & torso breathing sway.
        public bool hasThighLockedArmTargets;
        public Vector3 leftWristInPartnerThighLocal;
        public Vector3 leftElbowInPartnerThighLocal;
        public Quaternion leftHandRotInPartnerThighLocal = Quaternion.identity;
        public Vector3 rightWristInPartnerThighLocal;
        public Vector3 rightElbowInPartnerThighLocal;
        public Quaternion rightHandRotInPartnerThighLocal = Quaternion.identity;
    }

    [Serializable]
    public class ForearmLegGrabVariantCalibration
    {
        public int variantIndex;
        public string variantName;
        public Vector3 partnerRootLocalScale = Vector3.one;

        // Variant-specific Milltina lumbar / thoracic flexion (deg, positive = lean chest forward toward plug)
        public float deltaLumbarFlexDeg;
        public float deltaThoracicFlexDeg;

        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.017f;
        public float plugBreastPushGain = 0.22f;
        public float plugBreastSquishGain = 0.0f;

        public float supportLiftShare = 0.85f;
        public float supportSquishGain = 0.0f;

        public float undersideSquishStrength = 0.80f;
        public float undersideSquishMaxMeters = 0.026f;
        public float undersideSquishMarginMeters = 0.022f;
        public float undersideSquishSpreadBulge = 0.42f;
        public float undersideSquishShadeDepth = 0.24f;

        // Baked exact 2D XZ heightfield atlas (25 periodic keyframes) replacing the legacy flat horizontal plane
        public PartnerHeightMapAsset heightMapAsset;
        public float heightMapSoftnessMeters = 0.002f;
        public float heightMapMaxSpreadMeters = 0.012f;
        public float heightMapSpreadGain = 0.28f;
        public float heightMapNormalBlend = 0.65f;
        public float heightMapShadeDepthMeters = 0.032f;

        // Variant-specific gathered forward-drooping breast shaping (volume-preserving forward stretch + inward gather)
        public float breastForwardStretch = 0.0f;
        public float breastForwardSlideMeters = 0.0f;
        public float breastDroopPitchDeg = 0.0f;
        public float breastInwardGatherMeters = 0.0f;
        public float breastInwardYawDeg = 0.0f;
        public float breastMinSepScale = 1.0f;
        public float breastLateralSqueeze = 0.0f;

        public float strokeCycles = 3.0f;

        // 25 periodic keyframes over 1 stroke cycle u in [0, 1] (index 0 == index 24 -> C0 continuous)
        public ForearmLegGrabSampleFrame[] frames = Array.Empty<ForearmLegGrabSampleFrame>();
    }

    /// <summary>
    /// Production runtime partner controller (DefaultExecutionOrder 11430: runs AFTER Animator,
    /// BEFORE SelfHandBreastRigController [11500], SoftBodyBreastController [12000], and GPZOpenXRContactBridge [12600])
    /// driving PostureMode=1, MotionIndex=7 (PZ1_Seiza_008_ForearmLegGrab):
    ///   - Applies variant-calibrated Milltina thoracic flexion (with head counter-pitch) so Cow0/Cow100 align
    ///     breast-tip / sternum midpoint cleanly onto the plug
    ///   - Applies 25-keyframe C0 periodic Milltina under-thigh arm-wrapping &amp; 30-finger poses directly (zero muscle clamp)
    ///   - Spawns &amp; poses shared supine forearm-bridge partner (Scale=1.0, feet &amp; upper-back floor grounded)
    ///   - Drives pelvis-attached vertical plug, gentle cleavage parting, dynamic waist-ride / PlusXL torso-resting support,
    ///     and variant-tuned GPU underside squish plane
    ///   - Dynamically tracks live Milltina root Transform and cleanly restores all GPZ/SoftBody state on exit.
    /// </summary>
    [DefaultExecutionOrder(11430)]
    public class ForearmLegGrabPartnerController : MonoBehaviour
    {
        public static readonly HumanBodyBones[] BodyBoneOrder = new[]
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.UpperChest,
            HumanBodyBones.Neck,
            HumanBodyBones.Head,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot,
            HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot,
            HumanBodyBones.RightToes,
            HumanBodyBones.LeftShoulder,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand
        };

        public static readonly HumanBodyBones[] MilltinaArmBoneOrder = new[]
        {
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
        };

        public Animator animator;
        public SoftBodyBreastController softBody;
        public SelfHandBreastRigController handRig;
        public GPZOpenXRContactBridge gpz;

        [Tooltip("Supine partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned when Seiza_008 is active.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;
        [Tooltip("Toggle visual partner mesh visibility in PlayMode while keeping GPZ plug & waist-ride support active.")]
        public bool showPartnerMeshInPlayMode = true;

        public bool isCalibrated = false;
        public ForearmLegGrabVariantCalibration[] calibrations = new ForearmLegGrabVariantCalibration[3];

        public bool ForearmLegGrabActive { get; private set; }
        public Vector3 LastPartnerWorldPos { get; private set; }
        public Quaternion LastPartnerWorldRot { get; private set; } = Quaternion.identity;
        public Vector3 LastHipsWorldPos { get; private set; }
        public Vector3 LastLFootWorldPos { get; private set; }
        public Vector3 LastRFootWorldPos { get; private set; }
        public Vector3 LastPlugBaseWorld { get; private set; }
        public Vector3 LastPlugAxisWorld { get; private set; } = Vector3.up;
        public Vector3 LastPlugTipWorld { get; private set; }
        public float LastSupportSurfaceWorldY { get; private set; }
        public bool ActiveHeightMapSquish { get; private set; }
        public GameObject ActivePartnerInstance => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.partnerInstance : null;
        public GameObject ActivePlugRoot => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.plugRoot : null;
        public Vector3 LastGazeTargetWorld { get; private set; }
        public float LastHeadGazeAngleDeg { get; private set; }

        [Header("Head Gaze Control")]
        [Tooltip("Aim Milltina's Neck + Head smoothly toward the supine partner eye baseline (or live camera if followCameraWithHead is true).")]
        public bool lookAtCamera = true;
        [Tooltip("If false, keeps face/head locked to the motion's partner-eye baseline while eyeballs handle live camera gaze.")]
        public bool followCameraWithHead = true;

        private sealed class SharedRuntimeRig
        {
            public GameObject partnerInstance;
            public Animator partnerAnimator;
            public Transform[] bodyBones = new Transform[BodyBoneOrder.Length];
            public Renderer[] partnerRenderers;
            public int lastAppliedRendererVis = -1;
            public GameObject plugRoot;
            public ForearmLegGrabPartnerController activeOwner;
            public readonly HashSet<ForearmLegGrabPartnerController> owners = new HashSet<ForearmLegGrabPartnerController>();
        }

        private static readonly Dictionary<int, SharedRuntimeRig> s_SharedRigs = new Dictionary<int, SharedRuntimeRig>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSharedRigsStatic()
        {
            s_SharedRigs.Clear();
        }

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);
        private float _latestStateNormTime;

        private bool _hasSavedGpzParams;
        private Transform _savedExternalPlugTransform;
        private bool _savedEnableSoftPlugTilt;
        private CleavageSocketMode _savedSocketMode;

        private int _sharedRigScopeKey;
        private SharedRuntimeRig _boundSharedRig;

        private Transform _spineT;
        private Transform _chestT;
        private Transform _upperChestT;
        private Transform _neckT;
        private Transform _headT;
        private Quaternion _restChestRotLocal = Quaternion.identity;
        private Quaternion _restNeckRotLocal = Quaternion.identity;
        private Quaternion _restHeadRotLocal = Quaternion.identity;
        private readonly Transform[] _millArmBones = new Transform[MilltinaArmBoneOrder.Length];
        private bool _millBonesCached;
        private VRGame.UI.MotionTransitionPoseBlender _poseBlender;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearForearmLegGrabStates(true);
        }

        private void OnDestroy()
        {
            ForceClearForearmLegGrabStates(true);
            ReleaseSharedRigOwnership();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (handRig == null) handRig = GetComponent<SelfHandBreastRigController>() ?? GetComponentInChildren<SelfHandBreastRigController>(true);
            if (gpz == null) gpz = GetComponentInChildren<GPZOpenXRContactBridge>(true);
            if (_poseBlender == null) _poseBlender = GetComponent<VRGame.UI.MotionTransitionPoseBlender>() ?? GetComponentInChildren<VRGame.UI.MotionTransitionPoseBlender>(true);
            if (animator != null && animator.isHuman && !_millBonesCached)
            {
                _spineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                _chestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _upperChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                _neckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                _headT = animator.GetBoneTransform(HumanBodyBones.Head);
                Quaternion invRootR = Quaternion.Inverse(transform.rotation);
                if (_chestT != null) _restChestRotLocal = invRootR * _chestT.rotation;
                if (_neckT != null) _restNeckRotLocal = invRootR * _neckT.rotation;
                if (_headT != null) _restHeadRotLocal = invRootR * _headT.rotation;
                for (int i = 0; i < MilltinaArmBoneOrder.Length; i++)
                    _millArmBones[i] = animator.GetBoneTransform(MilltinaArmBoneOrder[i]);
                _millBonesCached = true;
            }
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

            if (_boundSharedRig != null)
            {
                ReleaseSharedRigOwnership();
            }

            if (!s_SharedRigs.TryGetValue(key, out SharedRuntimeRig rig) || rig == null)
            {
                rig = new SharedRuntimeRig();
                s_SharedRigs[key] = rig;
            }
            rig.owners.Add(this);
            _sharedRigScopeKey = key;
            _boundSharedRig = rig;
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
            rig.owners.RemoveWhere(o => o == null);
            if (rig.activeOwner == this)
            {
                rig.activeOwner = null;
                if (rig.partnerInstance != null) rig.partnerInstance.SetActive(false);
                if (rig.plugRoot != null) rig.plugRoot.SetActive(false);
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

        public void RegisterForearmLegGrabStateEnter(SelfHandBreastStateBehaviour state, float normalizedTime)
        {
            if (state != null)
            {
                if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                    _activeStates.Clear();
                else
                    _activeStates.Remove(state);
                _activeStates.Add(state);
            }
            _latestStateNormTime = normalizedTime;
            ForearmLegGrabActive = true;
        }

        public void SyncForearmLegGrabStateUpdate(SelfHandBreastStateBehaviour state, float normalizedTime)
        {
            if (state != null)
            {
                if (_activeStates.Count == 0)
                    _activeStates.Add(state);
                else if (_activeStates[_activeStates.Count - 1] != state)
                    return;
            }
            _latestStateNormTime = normalizedTime;
            ForearmLegGrabActive = true;
        }

        public bool UnregisterForearmLegGrabStateExit(SelfHandBreastStateBehaviour state)
        {
            if (state != null) _activeStates.Remove(state);
            if (_activeStates.Count > 0) return false;
            ForceClearForearmLegGrabStates(false);
            return true;
        }

        public void ForceClearForearmLegGrabStates(bool immediate = true)
        {
            _activeStates.Clear();
            ForearmLegGrabActive = false;

            if (softBody == null || handRig == null || gpz == null) CacheReferences();
            if (handRig != null)
                handRig.ClearExternalBreastGatherOverride();
            if (softBody != null)
            {
                softBody.ClearExternalPlugCapsule();
                softBody.ClearExternalSupportSurface();
                softBody.ClearExternalForwardStretch();
                softBody.SetExtraUnderSupportCradle(0f, 0f);
            }

            if (gpz != null)
            {
                gpz.SetExternalUndersideSquishPlane(false);
                gpz.ClearExternalHeightMapSquish();
                if (_hasSavedGpzParams)
                {
                    Transform sharedPlugT = (_boundSharedRig != null && _boundSharedRig.plugRoot != null)
                        ? _boundSharedRig.plugRoot.transform
                        : null;
                    if (sharedPlugT != null && gpz.worldPlugTransform == sharedPlugT)
                        gpz.worldPlugTransform = _savedExternalPlugTransform;
                    gpz.enableSoftPlugTilt = _savedEnableSoftPlugTilt;
                    gpz.activeSocketMode = _savedSocketMode;
                    _hasSavedGpzParams = false;
                }
            }
            ActiveHeightMapSquish = false;

            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this)
            {
                _boundSharedRig.activeOwner = null;
                if (_boundSharedRig.partnerInstance != null) _boundSharedRig.partnerInstance.SetActive(false);
                if (_boundSharedRig.plugRoot != null) _boundSharedRig.plugRoot.SetActive(false);
            }
        }

        public static void ApplyMilltinaSpineThoracicFlex(
            Animator anim, Quaternion rootRotW, float lumbarDeg, float thoracicDeg)
        {
            if (anim == null || !anim.isHuman) return;
            Vector3 rightAx = rootRotW * Vector3.right;
            Transform spineT = anim.GetBoneTransform(HumanBodyBones.Spine);
            Transform chestT = anim.GetBoneTransform(HumanBodyBones.Chest);
            Transform upperChestT = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            Transform headT = anim.GetBoneTransform(HumanBodyBones.Head);

            if (Mathf.Abs(lumbarDeg) > 1e-3f && spineT != null)
            {
                spineT.rotation = Quaternion.AngleAxis(lumbarDeg, rightAx) * spineT.rotation;
                if (headT != null)
                    headT.rotation = Quaternion.AngleAxis(-lumbarDeg * 0.72f, rightAx) * headT.rotation;
            }
            if (Mathf.Abs(thoracicDeg) > 1e-3f && chestT != null)
            {
                if (upperChestT != null)
                {
                    chestT.rotation = Quaternion.AngleAxis(thoracicDeg * 0.65f, rightAx) * chestT.rotation;
                    upperChestT.rotation = Quaternion.AngleAxis(thoracicDeg * 0.35f, rightAx) * upperChestT.rotation;
                }
                else
                {
                    chestT.rotation = Quaternion.AngleAxis(thoracicDeg, rightAx) * chestT.rotation;
                }
                if (headT != null)
                    headT.rotation = Quaternion.AngleAxis(-thoracicDeg * 0.72f, rightAx) * headT.rotation;
            }
        }

        private int ResolveVariantIndex()
        {
            if (softBody == null) CacheReferences();
            if (softBody != null)
            {
                switch (softBody.bodyShape)
                {
                    case MilltinaNoBraBodyShape.NoBra_Big100_Cow0:
                        return 1;
                    case MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL:
                        return 2;
                    default:
                        return 0;
                }
            }
            return 0;
        }

        private ForearmLegGrabVariantCalibration FindCalibration(int variantIndex)
        {
            if (calibrations == null || calibrations.Length == 0) return null;
            for (int i = 0; i < calibrations.Length; i++)
            {
                var c = calibrations[i];
                if (c != null && c.variantIndex == variantIndex) return c;
            }
            return null;
        }

        private void LateUpdate()
        {
            StepPreSoftBody();
        }

        public void StepPreSoftBody()
        {
            if (!enabled || !ForearmLegGrabActive || !isCalibrated) return;
            if (softBody == null || handRig == null || gpz == null || !_millBonesCached) CacheReferences();

            int vIdx = ResolveVariantIndex();
            var cal = FindCalibration(vIdx);
            if (cal == null || cal.frames == null || cal.frames.Length < 2) return;

            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            float normTime = _latestStateNormTime;
            if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null)
            {
                var stInfo = animator.GetCurrentAnimatorStateInfo(0);
                if (animator.IsInTransition(0))
                {
                    var nextInfo = animator.GetNextAnimatorStateInfo(0);
                    if (nextInfo.fullPathHash != 0) stInfo = nextInfo;
                }
                normTime = stInfo.normalizedTime;
            }

            float cycles = Mathf.Max(0.5f, cal.strokeCycles);
            float cycleU = Mathf.Repeat(normTime * cycles, 1.0f);
            int segCount = cal.frames.Length - 1;
            if (segCount < 1) return;
            float fScaled = cycleU * segCount;
            int idx0 = Mathf.FloorToInt(fScaled) % segCount;
            if (idx0 < 0) idx0 += segCount;
            int idxM1 = (idx0 - 1 + segCount) % segCount;
            int idx1 = (idx0 + 1) % segCount;
            int idx2 = (idx0 + 2) % segCount;
            float frac = fScaled - Mathf.Floor(fScaled);

            var frM1 = cal.frames[idxM1];
            var fr0 = cal.frames[idx0];
            var fr1 = cal.frames[idx1];
            var fr2 = cal.frames[idx2];

            Vector3 baseOrigW = transform.position;
            Quaternion baseRotW = transform.rotation;
            if (_poseBlender != null && _poseBlender.TryGetCleanDestinationMillRootWorld(out Vector3 cleanPosW, out Quaternion cleanRotW))
            {
                baseOrigW = cleanPosW;
                baseRotW = cleanRotW;
            }

            // 0) Apply variant-specific Milltina lumbar/thoracic flexion + exact wrapped arm/finger keyframes
            if (Mathf.Abs(cal.deltaLumbarFlexDeg) > 1e-3f || Mathf.Abs(cal.deltaThoracicFlexDeg) > 1e-3f)
            {
                Vector3 rightAx = baseRotW * Vector3.right;
                if (Mathf.Abs(cal.deltaLumbarFlexDeg) > 1e-3f && _spineT != null)
                {
                    _spineT.rotation = Quaternion.AngleAxis(cal.deltaLumbarFlexDeg, rightAx) * _spineT.rotation;
                    if (_headT != null)
                        _headT.rotation = Quaternion.AngleAxis(-cal.deltaLumbarFlexDeg * 0.72f, rightAx) * _headT.rotation;
                }
                if (Mathf.Abs(cal.deltaThoracicFlexDeg) > 1e-3f && _chestT != null)
                {
                    if (_upperChestT != null)
                    {
                        _chestT.rotation = Quaternion.AngleAxis(cal.deltaThoracicFlexDeg * 0.65f, rightAx) * _chestT.rotation;
                        _upperChestT.rotation = Quaternion.AngleAxis(cal.deltaThoracicFlexDeg * 0.35f, rightAx) * _upperChestT.rotation;
                    }
                    else
                    {
                        _chestT.rotation = Quaternion.AngleAxis(cal.deltaThoracicFlexDeg, rightAx) * _chestT.rotation;
                    }
                    if (_headT != null)
                        _headT.rotation = Quaternion.AngleAxis(-cal.deltaThoracicFlexDeg * 0.72f, rightAx) * _headT.rotation;
                }
            }

            int armCnt = Mathf.Min(
                _millArmBones.Length,
                Mathf.Min(
                    Mathf.Min(frM1.milltinaArmBoneLocalRots != null ? frM1.milltinaArmBoneLocalRots.Length : 0,
                              fr0.milltinaArmBoneLocalRots != null ? fr0.milltinaArmBoneLocalRots.Length : 0),
                    Mathf.Min(fr1.milltinaArmBoneLocalRots != null ? fr1.milltinaArmBoneLocalRots.Length : 0,
                              fr2.milltinaArmBoneLocalRots != null ? fr2.milltinaArmBoneLocalRots.Length : 0)));
            for (int ai = 0; ai < armCnt; ai++)
            {
                Transform at = _millArmBones[ai];
                if (at != null)
                    at.localRotation = EvalCatmullRomQuat(
                        frM1.milltinaArmBoneLocalRots[ai],
                        fr0.milltinaArmBoneLocalRots[ai],
                        fr1.milltinaArmBoneLocalRots[ai],
                        fr2.milltinaArmBoneLocalRots[ai],
                        frac);
            }

            // 1) Update pelvis-anchored vertical plug & breast waist-ride / torso-resting support
            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("ForearmLegGrabPlugRoot_Runtime");
                if (Application.isPlaying) rig.plugRoot.hideFlags = HideFlags.DontSave;
            }
            if (!rig.plugRoot.activeSelf) rig.plugRoot.SetActive(true);

            Vector3 plugBaseLocal = EvalCatmullRomVec3(frM1.plugBaseLocal, fr0.plugBaseLocal, fr1.plugBaseLocal, fr2.plugBaseLocal, frac);
            Quaternion plugRotLocal = EvalCatmullRomQuat(frM1.plugRotLocal, fr0.plugRotLocal, fr1.plugRotLocal, fr2.plugRotLocal, frac);
            Vector3 plugAxisLocal = EvalCatmullRomDir(frM1.plugAxisLocal, fr0.plugAxisLocal, fr1.plugAxisLocal, fr2.plugAxisLocal, frac);

            Vector3 plugBaseW = baseOrigW + baseRotW * plugBaseLocal;
            Quaternion plugRotW = baseRotW * plugRotLocal;
            Vector3 plugAxisW = (baseRotW * plugAxisLocal).normalized;
            Vector3 plugTipW = plugBaseW + plugAxisW * cal.plugLengthMeters;
            float supportSurfaceW = baseOrigW.y + EvalCatmullRomFloat(frM1.supportSurfaceLocalY, fr0.supportSurfaceLocalY, fr1.supportSurfaceLocalY, fr2.supportSurfaceLocalY, frac);

            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, plugRotW);
            LastPlugBaseWorld = plugBaseW;
            LastPlugAxisWorld = plugAxisW;
            LastPlugTipWorld = plugTipW;
            LastSupportSurfaceWorldY = supportSurfaceW;

            bool hasHMap = cal.heightMapAsset != null && cal.heightMapAsset.IsValid;
            ActiveHeightMapSquish = hasHMap;
            Matrix4x4 baseL2W = hasHMap ? Matrix4x4.TRS(baseOrigW, baseRotW, Vector3.one) : Matrix4x4.identity;
            Matrix4x4 baseW2L = hasHMap ? baseL2W.inverse : Matrix4x4.identity;
            int hmFrame0 = hasHMap ? (idx0 % cal.heightMapAsset.frameCount) : 0;
            int hmFrame1 = hasHMap ? (idx1 % cal.heightMapAsset.frameCount) : 0;

            if (softBody != null)
            {
                softBody.SetExternalPlugCapsule(
                    plugBaseW, plugTipW, cal.plugRadiusMeters, cal.plugBreastPushGain, cal.plugBreastSquishGain);
                softBody.SetExternalSupportSurface(
                    supportSurfaceW, cal.supportLiftShare, cal.supportSquishGain);

                if (cal.breastForwardStretch > 1e-4f || Mathf.Abs(cal.breastForwardSlideMeters) > 1e-5f || Mathf.Abs(cal.breastDroopPitchDeg) > 1e-3f)
                    softBody.SetExternalForwardStretch(cal.breastForwardStretch, cal.breastForwardSlideMeters, cal.breastDroopPitchDeg);
                else
                    softBody.ClearExternalForwardStretch();

                bool hasGather = cal.breastInwardYawDeg > 1e-3f || Mathf.Abs(cal.breastInwardGatherMeters) > 1e-5f || cal.breastMinSepScale < 0.999f || cal.breastLateralSqueeze > 1e-4f;
                if (handRig != null)
                {
                    if (hasGather)
                        handRig.SetExternalBreastGatherOverride(true, cal.breastInwardGatherMeters, cal.breastInwardYawDeg, cal.breastMinSepScale, cal.breastLateralSqueeze, ignoreBodyFitWeight: true);
                    else
                        handRig.ClearExternalBreastGatherOverride();
                }
                if (hasGather)
                    softBody.SetExtraUnderSupportCradle(0f, 0f, cal.breastInwardGatherMeters, cal.breastInwardYawDeg, cal.breastMinSepScale, cal.breastLateralSqueeze);
                else
                    softBody.SetExtraUnderSupportCradle(0f, 0f);
            }

            if (gpz != null)
            {
                if (!_hasSavedGpzParams)
                {
                    if (gpz.worldPlugTransform != rig.plugRoot.transform)
                        _savedExternalPlugTransform = gpz.worldPlugTransform;
                    _savedEnableSoftPlugTilt = gpz.enableSoftPlugTilt;
                    _savedSocketMode = gpz.activeSocketMode;
                    _hasSavedGpzParams = true;
                }
                gpz.activeSocketMode = CleavageSocketMode.Vertical;
                gpz.worldPlugTransform = rig.plugRoot.transform;
                gpz.enableSoftPlugTilt = false;
                gpz.enableCleavageDent = true;
                gpz.enableRodShadow = true;
                if (hasHMap)
                {
                    gpz.SetExternalUndersideSquishPlane(false);
                    gpz.ClearExternalBodyContourCapsules();
                    gpz.SetExternalHeightMapSquish(
                        cal.heightMapAsset, baseW2L, baseL2W, hmFrame0, hmFrame1, frac,
                        cal.heightMapSoftnessMeters, cal.heightMapMaxSpreadMeters,
                        cal.heightMapSpreadGain, cal.heightMapNormalBlend, cal.heightMapShadeDepthMeters);
                }
                else
                {
                    gpz.ClearExternalHeightMapSquish();
                    gpz.SetExternalUndersideSquishPlane(
                        true,
                        supportSurfaceW,
                        cal.undersideSquishStrength,
                        cal.undersideSquishMaxMeters,
                        cal.undersideSquishMarginMeters,
                        cal.undersideSquishSpreadBulge,
                        cal.undersideSquishShadeDepth);
                }
            }

            // 2) Spawn & pose shared supine forearm-bridge partner skeleton (keep GameObject active for eye POV & thigh-locked arm IK;
            //    toggle visual mesh visibility via Renderer.enabled only)
            bool wantPartner = partnerPrefab != null && (!Application.isPlaying || autoSpawnPartnerInPlayMode);
            bool needActivePartner = wantPartner || fr0.hasThighLockedArmTargets;
            if (partnerPrefab != null && rig.partnerInstance == null && needActivePartner)
            {
                rig.partnerInstance = Instantiate(partnerPrefab);
                rig.partnerInstance.name = "ForearmLegGrabPartner_Runtime";
                if (Application.isPlaying) rig.partnerInstance.hideFlags = HideFlags.DontSave;
                rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
                rig.lastAppliedRendererVis = -1;
                rig.partnerAnimator = rig.partnerInstance.GetComponentInChildren<Animator>(true);
                if (rig.partnerAnimator != null)
                {
                    rig.partnerAnimator.enabled = false;
                    for (int bi = 0; bi < BodyBoneOrder.Length; bi++)
                        rig.bodyBones[bi] = rig.partnerAnimator.GetBoneTransform(BodyBoneOrder[bi]);
                }
                var smrs = rig.partnerInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null) smrs[i].quality = SkinQuality.Bone4;
                }
            }

            if (rig.partnerInstance != null)
            {
                if (rig.partnerInstance.activeSelf != needActivePartner)
                    rig.partnerInstance.SetActive(needActivePartner);
                if (needActivePartner)
                    SyncPartnerRenderersVisible(rig, showPartnerMeshInPlayMode);

                Vector3 rootPosLocal = EvalCatmullRomVec3(frM1.partnerRootLocalPos, fr0.partnerRootLocalPos, fr1.partnerRootLocalPos, fr2.partnerRootLocalPos, frac);
                Quaternion rootRotLocal = EvalCatmullRomQuat(frM1.partnerRootLocalRot, fr0.partnerRootLocalRot, fr1.partnerRootLocalRot, fr2.partnerRootLocalRot, frac);
                Vector3 partnerPosW = baseOrigW + baseRotW * rootPosLocal;
                Quaternion partnerRotW = baseRotW * rootRotLocal;
                rig.partnerInstance.transform.SetPositionAndRotation(partnerPosW, partnerRotW);
                rig.partnerInstance.transform.localScale = cal.partnerRootLocalScale;
                LastPartnerWorldPos = partnerPosW;
                LastPartnerWorldRot = partnerRotW;

                if (rig.bodyBones[0] != null)
                    rig.bodyBones[0].localPosition = EvalCatmullRomVec3(frM1.hipsLocalPos, fr0.hipsLocalPos, fr1.hipsLocalPos, fr2.hipsLocalPos, frac);

                int rotCnt = Mathf.Min(
                    BodyBoneOrder.Length,
                    Mathf.Min(
                        Mathf.Min(frM1.bodyBoneLocalRots != null ? frM1.bodyBoneLocalRots.Length : 0,
                                  fr0.bodyBoneLocalRots != null ? fr0.bodyBoneLocalRots.Length : 0),
                        Mathf.Min(fr1.bodyBoneLocalRots != null ? fr1.bodyBoneLocalRots.Length : 0,
                                  fr2.bodyBoneLocalRots != null ? fr2.bodyBoneLocalRots.Length : 0)));
                for (int bi = 0; bi < rotCnt; bi++)
                {
                    Transform bt = rig.bodyBones[bi];
                    if (bt != null) bt.localRotation = EvalCatmullRomQuat(
                        frM1.bodyBoneLocalRots[bi], fr0.bodyBoneLocalRots[bi], fr1.bodyBoneLocalRots[bi], fr2.bodyBoneLocalRots[bi], frac);
                }

                if (rig.bodyBones[0] != null) LastHipsWorldPos = rig.bodyBones[0].position;
                if (rig.bodyBones[8] != null) LastLFootWorldPos = rig.bodyBones[8].position;
                if (rig.bodyBones[12] != null) LastRFootWorldPos = rig.bodyBones[12].position;

                // 3) Live 2-bone analytical arm lock onto partner's posed thighs (C1 periodic Catmull-Rom):
                //    Welds Milltina's wrists/palms/fingers rigidly (0.000mm / 0.000deg jitter) to the partner's lifting thighs!
                //    BodyBoneOrder[6] = LeftUpperLeg (+X, Milltina Right arm), BodyBoneOrder[10] = RightUpperLeg (-X, Milltina Left arm)
                if (frM1.hasThighLockedArmTargets && fr0.hasThighLockedArmTargets && fr1.hasThighLockedArmTargets && fr2.hasThighLockedArmTargets)
                {
                    Transform pRightThigh = rig.bodyBones[10]; // -X -> Milltina Left arm
                    Transform pLeftThigh = rig.bodyBones[6];   // +X -> Milltina Right arm
                    if (pRightThigh != null)
                    {
                        Vector3 lW = pRightThigh.TransformPoint(EvalCatmullRomVec3(
                            frM1.leftWristInPartnerThighLocal, fr0.leftWristInPartnerThighLocal, fr1.leftWristInPartnerThighLocal, fr2.leftWristInPartnerThighLocal, frac));
                        Vector3 lE = pRightThigh.TransformPoint(EvalCatmullRomVec3(
                            frM1.leftElbowInPartnerThighLocal, fr0.leftElbowInPartnerThighLocal, fr1.leftElbowInPartnerThighLocal, fr2.leftElbowInPartnerThighLocal, frac));
                        Quaternion lHR = pRightThigh.rotation * EvalCatmullRomQuat(
                            frM1.leftHandRotInPartnerThighLocal, fr0.leftHandRotInPartnerThighLocal, fr1.leftHandRotInPartnerThighLocal, fr2.leftHandRotInPartnerThighLocal, frac);
                        SolveLiveThighLockedArm(_millArmBones[1], _millArmBones[2], _millArmBones[3], lW, lE, lHR);
                    }
                    if (pLeftThigh != null)
                    {
                        Vector3 rW = pLeftThigh.TransformPoint(EvalCatmullRomVec3(
                            frM1.rightWristInPartnerThighLocal, fr0.rightWristInPartnerThighLocal, fr1.rightWristInPartnerThighLocal, fr2.rightWristInPartnerThighLocal, frac));
                        Vector3 rE = pLeftThigh.TransformPoint(EvalCatmullRomVec3(
                            frM1.rightElbowInPartnerThighLocal, fr0.rightElbowInPartnerThighLocal, fr1.rightElbowInPartnerThighLocal, fr2.rightElbowInPartnerThighLocal, frac));
                        Quaternion rHR = pLeftThigh.rotation * EvalCatmullRomQuat(
                            frM1.rightHandRotInPartnerThighLocal, fr0.rightHandRotInPartnerThighLocal, fr1.rightHandRotInPartnerThighLocal, fr2.rightHandRotInPartnerThighLocal, frac);
                        SolveLiveThighLockedArm(_millArmBones[5], _millArmBones[6], _millArmBones[7], rW, rE, rHR);
                    }
                }
            }

            // 4) Aim Milltina's Neck + Head smoothly toward the active camera (or supine partner eyes)
            ApplyForearmLapHeadGaze(rig, baseOrigW, baseRotW);
        }

        private void ApplyForearmLapHeadGaze(SharedRuntimeRig rig, Vector3 baseOrigW, Quaternion baseRotW)
        {
            if (!lookAtCamera || _headT == null) return;

            Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);
            Vector3 fallbackEyeW = baseOrigW + baseRotW * new Vector3(0f, 0.24f, 0.62f);
            if (rig != null && rig.bodyBones != null)
            {
                Transform pHead = rig.bodyBones.Length > 5 ? rig.bodyBones[5] : null;
                Transform pNeck = rig.bodyBones.Length > 4 ? rig.bodyBones[4] : null;
                if (pHead != null)
                    fallbackEyeW = pHead.position + pHead.up * 0.085f + pHead.forward * 0.095f;
                else if (pNeck != null)
                    fallbackEyeW = pNeck.position + pNeck.up * 0.145f + pNeck.forward * 0.085f;
            }

            Vector3 targetW = fallbackEyeW;
            Camera cam = followCameraWithHead ? Camera.main : null;
            if (cam != null && cam.isActiveAndEnabled)
            {
                Vector3 camPosW = cam.transform.position;
                Vector3 toCamW = camPosW - _headT.position;
                float dist = toCamW.magnitude;
                if (dist >= 0.12f && dist <= 8.0f)
                {
                    Vector3 toCamL = invBaseRotW * (toCamW / dist);
                    if (toCamL.z >= -0.15f)
                        targetW = camPosW;
                }
            }

            Vector3 dirW = targetW - _headT.position;
            if (dirW.sqrMagnitude < 1e-6f) dirW = baseRotW * Vector3.forward;
            Vector3 dirL = (invBaseRotW * dirW).normalized;

            float rawYawDeg = Mathf.Atan2(dirL.x, dirL.z) * Mathf.Rad2Deg;
            float horizLen = Mathf.Sqrt(dirL.x * dirL.x + dirL.z * dirL.z);
            float rawPitchDeg = -Mathf.Atan2(dirL.y, horizLen) * Mathf.Rad2Deg;

            float clampedYaw = Mathf.Clamp(rawYawDeg, -55f, 55f);
            float clampedPitch = Mathf.Clamp(rawPitchDeg, -58f, 55f);

            Quaternion chestFrameW = _chestT != null
                ? (_chestT.rotation * Quaternion.Inverse(_restChestRotLocal))
                : baseRotW;
            Quaternion targetHeadFrameW = baseRotW * Quaternion.Euler(clampedPitch, clampedYaw, 0f);
            if (_neckT != null)
                _neckT.rotation = Quaternion.Slerp(chestFrameW, targetHeadFrameW, 0.38f) * _restNeckRotLocal;
            _headT.rotation = targetHeadFrameW * _restHeadRotLocal;

            LastGazeTargetWorld = targetW;
            LastHeadGazeAngleDeg = Vector3.Angle(targetHeadFrameW * Vector3.forward, dirW.normalized);
        }

        private static float EvalCatmullRomFloat(float a0, float a1, float a2, float a3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * a1) +
                (-a0 + a2) * t +
                (2f * a0 - 5f * a1 + 4f * a2 - a3) * t2 +
                (-a0 + 3f * a1 - 3f * a2 + a3) * t3);
        }

        private static Vector3 EvalCatmullRomVec3(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        private static Vector3 EvalCatmullRomDir(Vector3 d0, Vector3 d1, Vector3 d2, Vector3 d3, float t)
        {
            Vector3 v = EvalCatmullRomVec3(d0.normalized, d1.normalized, d2.normalized, d3.normalized, t);
            return v.sqrMagnitude > 1e-8f ? v.normalized : d1.normalized;
        }

        private static Quaternion EvalCatmullRomQuat(Quaternion q0, Quaternion q1, Quaternion q2, Quaternion q3, float t)
        {
            if (Quaternion.Dot(q0, q1) < 0f) q0 = new Quaternion(-q0.x, -q0.y, -q0.z, -q0.w);
            if (Quaternion.Dot(q2, q1) < 0f) q2 = new Quaternion(-q2.x, -q2.y, -q2.z, -q2.w);
            if (Quaternion.Dot(q3, q2) < 0f) q3 = new Quaternion(-q3.x, -q3.y, -q3.z, -q3.w);

            float t2 = t * t;
            float t3 = t2 * t;
            float w0 = 0.5f * (-t + 2f * t2 - t3);
            float w1 = 0.5f * (2f - 5f * t2 + 3f * t3);
            float w2 = 0.5f * (t + 4f * t2 - 3f * t3);
            float w3 = 0.5f * (-t2 + t3);

            float rx = w0 * q0.x + w1 * q1.x + w2 * q2.x + w3 * q3.x;
            float ry = w0 * q0.y + w1 * q1.y + w2 * q2.y + w3 * q3.y;
            float rz = w0 * q0.z + w1 * q1.z + w2 * q2.z + w3 * q3.z;
            float rw = w0 * q0.w + w1 * q1.w + w2 * q2.w + w3 * q3.w;
            float invLen = 1f / Mathf.Sqrt(Mathf.Max(1e-12f, rx * rx + ry * ry + rz * rz + rw * rw));
            return new Quaternion(rx * invLen, ry * invLen, rz * invLen, rw * invLen);
        }

        public static void SolveLiveThighLockedArm(
            Transform upperArm, Transform lowerArm, Transform hand,
            Vector3 targetWristW, Vector3 poleElbowW, Quaternion targetHandRotW)
        {
            if (upperArm == null || lowerArm == null || hand == null) return;
            Vector3 S = upperArm.position;
            float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
            float l2 = Vector3.Distance(lowerArm.position, hand.position);
            if (l1 < 1e-4f || l2 < 1e-4f) return;

            Vector3 toTarget = targetWristW - S;
            float rawDist = toTarget.magnitude;
            if (rawDist < 1e-5f) return;
            float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.015f, (l1 + l2) * 0.992f);
            Vector3 u = toTarget / rawDist;
            float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

            Vector3 poleDir = Vector3.ProjectOnPlane(poleElbowW - S, u);
            if (poleDir.sqrMagnitude < 1e-6f) poleDir = Vector3.ProjectOnPlane(Vector3.down, u);
            poleDir.Normalize();

            Vector3 E = S + u * (l1 * cosA) + poleDir * (l1 * sinA);
            Vector3 W = S + u * d;

            Vector3 curUpperDir = (lowerArm.position - upperArm.position).normalized;
            upperArm.rotation = Quaternion.FromToRotation(curUpperDir, (E - S).normalized) * upperArm.rotation;

            Vector3 curLowerDir = (hand.position - lowerArm.position).normalized;
            Vector3 newForearmDir = (W - E).normalized;
            lowerArm.rotation = Quaternion.FromToRotation(curLowerDir, newForearmDir) * lowerArm.rotation;
            hand.rotation = targetHandRotW;

            // Distribute 70% of forearm-axis roll twist from wrist into lowerArm so wrist never twists
            Quaternion relLocal = Quaternion.Inverse(lowerArm.rotation) * targetHandRotW;
            Vector3 localForearmAxis = Quaternion.Inverse(lowerArm.rotation) * newForearmDir;
            if (localForearmAxis.sqrMagnitude > 1e-6f)
            {
                localForearmAxis.Normalize();
                Vector3 qv = new Vector3(relLocal.x, relLocal.y, relLocal.z);
                Vector3 proj = Vector3.Project(qv, localForearmAxis);
                Quaternion twistQ = new Quaternion(proj.x, proj.y, proj.z, relLocal.w);
                float mag = Mathf.Sqrt(twistQ.x * twistQ.x + twistQ.y * twistQ.y + twistQ.z * twistQ.z + twistQ.w * twistQ.w);
                if (mag > 1e-5f)
                {
                    twistQ.x /= mag; twistQ.y /= mag; twistQ.z /= mag; twistQ.w /= mag;
                    if (twistQ.w < 0f) { twistQ.x = -twistQ.x; twistQ.y = -twistQ.y; twistQ.z = -twistQ.z; twistQ.w = -twistQ.w; }
                    twistQ.ToAngleAxis(out float twistAngleDeg, out Vector3 twistAxisLocal);
                    if (twistAngleDeg > 180f) twistAngleDeg -= 360f;
                    float sign = Vector3.Dot(twistAxisLocal, localForearmAxis) >= 0f ? 1f : -1f;
                    float shareDeg = Mathf.Clamp(sign * twistAngleDeg * 0.70f, -65f, 65f);
                    lowerArm.rotation = Quaternion.AngleAxis(shareDeg, newForearmDir) * lowerArm.rotation;
                    hand.rotation = targetHandRotW;
                }
            }
        }
    }
}
