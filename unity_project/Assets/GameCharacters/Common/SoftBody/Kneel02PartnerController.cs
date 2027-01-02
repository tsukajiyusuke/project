using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    [Serializable]
    public class Kneel02SampleFrame
    {
        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;

        public Vector3 hipsLocalPos;
        public Vector3 spineLocalPos;
        public Vector3 chestLocalPos;
        public Vector3 upperChestLocalPos;
        public Vector3 neckLocalPos;

        // Matches Kneel02PartnerController.BodyBoneOrder (22 bones: Hips..RightHand + Head)
        public Quaternion[] bodyBoneLocalRots = Array.Empty<Quaternion>();

        public Vector3 plugBaseLocal;
        public Vector3 plugAxisLocal = Vector3.back;

        // Live breast-grab contacts in Milltina baseline local space (feeds GPZ_Squish & GPZ_Touch)
        public bool hasLiveContacts;
        public Vector3 liveMoundLocal;
        public Vector3 liveOuterPalmLocal;
        public Vector3 liveOuterPalmNrmLocal;
        public Vector3 liveInnerPalmLocal;
        public Vector3 liveInnerPalmNrmLocal;
        public Vector3[] liveFingerPtsLocal = Array.Empty<Vector3>();
    }

    [Serializable]
    public class Kneel02MotionCalibration
    {
        public string label;
        public int variantIndex; // 0 = Cow100, 1 = Cow0, 2 = PlusXL
        public int motionIndex;  // 0 = 02-0 (RightBreastGrab, MotionIndex=6), 1 = 02-1 (LeftBreastGrab, MotionIndex=7)
        public bool isLeftBreast;

        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.018f;
        public float nippleDentReachMeters = 0.180f;

        // PlusXL GPZ_Real override so nipple entry stays crisp while lower breast never collapses during deep thrust
        public bool overrideRealDentParams;
        public float realMaxDepthMeters = 0.032f;
        public float realSoftnessMeters = 0.014f;
        public float realBreastFadeStartMeters = 0.010f;
        public float realBreastFadeEndMeters = 0.026f;

        // Constant per-entry arm length scales (eliminates elbow snap at furthest stroke)
        public Vector3 lUpperArmLocalScale = Vector3.one;
        public Vector3 lLowerArmLocalScale = Vector3.one;
        public Vector3 rUpperArmLocalScale = Vector3.one;
        public Vector3 rLowerArmLocalScale = Vector3.one;
        public Vector3 lHandLocalScale = Vector3.one;
        public Vector3 rHandLocalScale = Vector3.one;

        // Static fitted 3-joint skin-conforming finger/thumb rotations (30 bones)
        public PartnerBonePose[] staticFingerPoses = Array.Empty<PartnerBonePose>();

        // Smooth periodic trajectory samples over normalized clip time [0, 1)
        public Kneel02SampleFrame[] frames = Array.Empty<Kneel02SampleFrame>();
    }

    /// <summary>
    /// Runtime post-SoftBody controller (DefaultExecutionOrder 12450: runs AFTER Animator &amp; SoftBodyBreastController [12000],
    /// BEFORE GPZOpenXRContactBridge [12600]) driving PostureMode=0, MotionIndex=6..7 (02-0 RightBreastGrab / 02-1 LeftBreastGrab):
    ///   - Spawns &amp; poses shared upright standing partner (Scale=1.00, Lean=0deg, planted feet 0.00mm slide)
    ///   - Locks partner Neck &amp; above (VR HMD anchor) fixed at 0.00mm / 0.00deg while hips thrust full 50mm tilted stroke
    ///   - Connects arms smoothly (0.00mm wrist err, 3-joint exact-skin finger conform on all 3 variants)
    ///   - Drives unified 13.5cm plug (3cm partner embed, +-30deg yaw, PlusXL lower-breast collapse guard) &amp; GPZ live hand contacts
    ///   - Tracks live parent/character Transform dynamically and cleans up 100% on state exit / OnDisable.
    /// </summary>
    [DefaultExecutionOrder(12450)]
    public class Kneel02PartnerController : MonoBehaviour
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

        public static readonly HumanBodyBones[] FingerBoneOrder = new[]
        {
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
        public GPZOpenXRContactBridge gpz;
        private RuntimePlugVisualController _plugVisualCtrl;

        [Tooltip("Upright standing partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned in PlayMode when 02-0/02-1 is active.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;
        [Tooltip("Toggle visual partner mesh visibility in PlayMode (first-person VR can toggle while keeping GPZ plug & hand squish active).")]
        public bool showPartnerMeshInPlayMode = true;

        public bool isCalibrated = false;
        public Kneel02MotionCalibration[] calibrations = new Kneel02MotionCalibration[6];

        public bool Kneel02PartnerActive { get; private set; }
        public int ActiveMotionIndex { get; private set; } = -1;
        public GameObject ActivePartnerInstance => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.partnerInstance : null;
        public Vector3 LastPlugBaseWorld { get; private set; }
        public Vector3 LastPlugAxisWorld { get; private set; } = Vector3.back;
        public Vector3 LastNeckWorldPos { get; private set; }
        public Quaternion LastNeckWorldRot { get; private set; } = Quaternion.identity;
        public Vector3 LastHipsWorldPos { get; private set; }
        public Vector3 LastLFootWorldPos { get; private set; }
        public Vector3 LastRFootWorldPos { get; private set; }
        public Vector3 LastGazeTargetWorld { get; private set; }
        public float LastHeadGazeAngleDeg { get; private set; }
        public Vector3 LastTrackedNippleWorld { get; private set; }
        public float LastCoaxialHipShiftMeters { get; private set; }
        public bool IsWithdrawalTransitionActive => _withdrawPhase != WithdrawPhase.None;
        public float CurrentWithdrawFactor01 { get; private set; }
        public float CurrentWithdrawOffsetMeters => CurrentWithdrawFactor01 * withdrawDistanceMeters;
        public Vector3 CurrentMilltinaOffsetLocal => _currentMillOffsetPos;
        public Quaternion CurrentMilltinaRotOffsetLocal => _currentMillOffsetRot;

        [Header("Scene 1 Live Nipple-Center Coaxial Tracking")]
        [Tooltip("Continuously aligns partner pelvis & plug base onto the live anatomical nipple center line while keeping UpperChest/Neck/Hands locked at 0.00mm and feet planted.")]
        public bool enableLiveNippleCenterTracking = true;
        [Tooltip("Maximum smooth pelvic tracking offset (meters) to keep legs & lumbar spine strictly within natural range.")]
        [Range(0.01f, 0.09f)] public float maxHipTrackOffsetMeters = 0.055f;
        [Tooltip("Minimum smooth axial clearance (meters) between partner pubic base and live nipple tip at deepest thrust.")]
        [Range(0.004f, 0.030f)] public float minPubicToNippleAxialMeters = 0.010f;

        private const float PelvisSpinePitchCompDeg = -16.08f;
        private const float PelvisAnchorForwardMeters = 0.086f;
        private const float PelvisAnchorUpMeters = -0.012f;

        [Header("Head Gaze Control")]
        [Tooltip("Aim Milltina's Neck + Head smoothly toward the partner eye baseline (or live camera if followCameraWithHead is true).")]
        public bool lookAtCamera = true;
        [Tooltip("If false, keeps face/head locked to the motion's partner-eye baseline while eyeballs handle live camera gaze.")]
        public bool followCameraWithHead = true;

        [Header("Motion Switch Plug-Withdrawal Transition")]
        [Tooltip("Horizontal Milltina pull-back distance (meters) so the 13.5cm plug completely clears the breast before switching Kneel B motions while the partner stays fixed.")]
        [Range(0.14f, 0.32f)] public float withdrawDistanceMeters = 0.20f;
        [Tooltip("Duration (sec) for Milltina to pull smoothly back until plug fully withdraws (2/3 speed = 1.5x duration).")]
        [Range(0.15f, 1.50f)] public float withdrawOutDurationSec = 0.57f;
        [Tooltip("Duration (sec) to remain fully withdrawn while Milltina smoothly moves to the next motion pose (2/3 speed = 1.5x duration).")]
        [Range(0.15f, 1.50f)] public float withdrawSwitchHoldSec = 0.63f;
        [Tooltip("Duration (sec) for Milltina to advance smoothly forward back into the target motion (2/3 speed = 1.5x duration).")]
        [Range(0.15f, 1.50f)] public float withdrawInDurationSec = 0.54f;

        private enum WithdrawPhase
        {
            None = 0,
            WithdrawingOut = 1,
            SwitchingWhileWithdrawn = 2,
            AdvancingIn = 3
        }

        private sealed class SharedRuntimeRig
        {
            public GameObject partnerInstance;
            public Animator partnerAnimator;
            public Transform[] bodyBones = new Transform[BodyBoneOrder.Length];
            public readonly Dictionary<HumanBodyBones, Transform> fingerBones = new Dictionary<HumanBodyBones, Transform>(32);
            public Renderer[] partnerRenderers;
            public int lastAppliedRendererVis = -1;
            public GameObject plugRoot;
            public int lastStaticEntryKey = -1;
            public Kneel02PartnerController activeOwner;
            public readonly HashSet<Kneel02PartnerController> owners = new HashSet<Kneel02PartnerController>();
        }

        private static readonly Dictionary<int, SharedRuntimeRig> s_SharedRigs = new Dictionary<int, SharedRuntimeRig>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSharedRigsStatic()
        {
            s_SharedRigs.Clear();
        }

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);
        private readonly List<Vector3> _liveFingerBufW = new List<Vector3>(8);
        private bool _hasBaselineTransform;
        private Vector3 _baselineLocalPos;
        private Quaternion _baselineLocalRot = Quaternion.identity;

        private bool _hasSavedGpzParams;
        private Transform _savedExternalPlugTransform;
        private float _savedPlugLen;
        private float _savedDentReach;
        private float _savedRealMaxDepth;
        private float _savedRealSoft;
        private float _savedRealFadeStart;
        private float _savedRealFadeEnd;

        private int _sharedRigScopeKey;
        private SharedRuntimeRig _boundSharedRig;
        private float _currentStateNormTime;
        private bool _plusXlNippleRecalibrated;

        private bool _millBonesCached;
        private Transform _mChestT, _mNeckT, _mHeadT;
        private Quaternion _restChestRotLocal = Quaternion.identity;
        private Quaternion _restNeckRotLocal = Quaternion.identity;
        private Quaternion _restHeadRotLocal = Quaternion.identity;

        private WithdrawPhase _withdrawPhase = WithdrawPhase.None;
        private float _withdrawPhaseElapsedSec;
        private float _withdrawStartFactor;
        private float _frozenNormTimeDuringWithdraw;
        private bool _hasFrozenNormTime;
        private Action _pendingSwitchCallback;
        private int _pendingTargetMotionIndex = -1;
        private int _lastWithdrawStepFrame = -1;

        // Exact Neck-anchored Milltina offset cache per (variantIdx * 2 + motionIdx) computed once on the live rig
        private readonly bool[] _hasExactOffsetCache = new bool[6];
        private readonly Vector3[] _exactOffsetPosCache = new Vector3[6];
        private readonly Quaternion[] _exactOffsetRotCache = new Quaternion[6];

        // Milltina root offset relative to baseline so the partner stays anchored in world space across M1 <-> M2 switches
        private Vector3 _currentMillOffsetPos = Vector3.zero;
        private Quaternion _currentMillOffsetRot = Quaternion.identity;
        private Vector3 _withdrawStartMillPos = Vector3.zero;
        private Quaternion _withdrawStartMillRot = Quaternion.identity;
        private Vector3 _withdrawOutTargetMillPos = Vector3.zero;
        private Vector3 _switchStartMillPos = Vector3.zero;
        private Quaternion _switchStartMillRot = Quaternion.identity;
        private Vector3 _advanceStartMillPos = Vector3.zero;
        private Quaternion _advanceStartMillRot = Quaternion.identity;

        private Vector3 _lastAppliedPlugBaseInBase;
        private Vector3 _lastAppliedPlugAxisInBase = Vector3.back;
        private Vector3 _switchStartPlugBaseInBase;
        private Vector3 _switchStartPlugAxisInBase = Vector3.back;
        private float _switchBlendT;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearKneel02States(true);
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
            if (gpz == null) gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);
            if (animator != null && animator.isHuman && !_millBonesCached)
            {
                _mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                _mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                Quaternion invRootR = Quaternion.Inverse(transform.rotation);
                if (_mChestT != null) _restChestRotLocal = invRootR * _mChestT.rotation;
                if (_mNeckT != null) _restNeckRotLocal = invRootR * _mNeckT.rotation;
                if (_mHeadT != null) _restHeadRotLocal = invRootR * _mHeadT.rotation;
                _millBonesCached = _mHeadT != null;
            }
        }

        private void CaptureBaselineIfNeeded()
        {
            if (_hasBaselineTransform) return;
            _baselineLocalPos = transform.localPosition;
            _baselineLocalRot = transform.localRotation;
            _hasBaselineTransform = true;
        }

        private void GetBaselineFrameWorld(out Vector3 originW, out Quaternion rotW)
        {
            CaptureBaselineIfNeeded();
            if (transform.parent != null)
            {
                originW = transform.parent.TransformPoint(_baselineLocalPos);
                rotW = transform.parent.rotation * _baselineLocalRot;
            }
            else
            {
                originW = _baselineLocalPos;
                rotW = _baselineLocalRot;
            }
        }

        public int GetCurrentVariantIndex()
        {
            if (softBody == null) CacheReferences();
            if (softBody == null) return 0;
            switch (softBody.bodyShape)
            {
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow0: return 1;
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL: return 2;
                default: return 0;
            }
        }

        public Kneel02MotionCalibration GetCalibration(int variantIdx, int motionIdx)
        {
            if (calibrations == null || calibrations.Length == 0) return null;
            int idx = variantIdx * 2 + motionIdx;
            if (idx >= 0 && idx < calibrations.Length && calibrations[idx] != null &&
                calibrations[idx].variantIndex == variantIdx && calibrations[idx].motionIndex == motionIdx)
                return calibrations[idx];
            for (int i = 0; i < calibrations.Length; i++)
            {
                if (calibrations[i] != null && calibrations[i].variantIndex == variantIdx && calibrations[i].motionIndex == motionIdx)
                    return calibrations[i];
            }
            return null;
        }

        private void SaveGpzStateIfNeeded()
        {
            if (_hasSavedGpzParams || gpz == null) return;
            _savedExternalPlugTransform = gpz.worldPlugTransform;
            _savedPlugLen = gpz.nipplePlugLengthMeters;
            _savedDentReach = gpz.nippleDentReachMeters;
            _savedRealMaxDepth = gpz.realMaxDepthMeters;
            _savedRealSoft = gpz.realSoftnessMeters;
            _savedRealFadeStart = gpz.realBreastFadeStartMeters;
            _savedRealFadeEnd = gpz.realBreastFadeEndMeters;
            _hasSavedGpzParams = true;
        }

        private void RestoreGpzStateIfSaved()
        {
            if (!_hasSavedGpzParams || gpz == null) return;
            gpz.worldPlugTransform = _savedExternalPlugTransform;
            gpz.nipplePlugLengthMeters = _savedPlugLen;
            gpz.nippleDentReachMeters = _savedDentReach;
            gpz.realMaxDepthMeters = _savedRealMaxDepth;
            gpz.realSoftnessMeters = _savedRealSoft;
            gpz.realBreastFadeStartMeters = _savedRealFadeStart;
            gpz.realBreastFadeEndMeters = _savedRealFadeEnd;
            gpz.ClearExternalRealDentParamsOverride();
            gpz.ClearExternalTwoHandLiveContacts();
            _hasSavedGpzParams = false;
            _savedExternalPlugTransform = null;
        }

        public void RegisterKneel02StateEnter(SelfHandBreastStateBehaviour owner, int motionIndex, float normTime = 0f)
        {
            if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                _activeStates.Clear();
            if (owner != null && !_activeStates.Contains(owner)) _activeStates.Add(owner);
            ActivateMotion(motionIndex, normTime);
        }

        public void SyncKneel02StateUpdate(SelfHandBreastStateBehaviour owner, int motionIndex, float normTime)
        {
            if (owner != null && !_activeStates.Contains(owner)) _activeStates.Add(owner);
            ActivateMotion(motionIndex, normTime);
        }

        public bool UnregisterKneel02StateExit(SelfHandBreastStateBehaviour owner)
        {
            if (owner != null) _activeStates.Remove(owner);
            if (_activeStates.Count == 0)
            {
                DeactivatePartner(false);
                return true;
            }
            return false;
        }

        public void ForceClearKneel02States(bool resetBaseline = false)
        {
            _activeStates.Clear();
            DeactivatePartner(resetBaseline);
        }

        private void ActivateMotion(int motionIndex, float normTime)
        {
            CacheReferences();
            CaptureBaselineIfNeeded();
            if (!Kneel02PartnerActive)
            {
                SaveGpzStateIfNeeded();
                _plusXlNippleRecalibrated = false;
            }
            if (ActiveMotionIndex != motionIndex)
            {
                _plusXlNippleRecalibrated = false;
            }
            Kneel02PartnerActive = true;
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 1);
            _currentStateNormTime = normTime;
        }

        private static Vector3 ComputeCalibPartnerCenter(Kneel02MotionCalibration cal)
        {
            if (cal == null || cal.frames == null || cal.frames.Length == 0)
                return Vector3.zero;
            Vector3 minP = cal.frames[0].partnerRootLocalPos;
            Vector3 maxP = minP;
            for (int i = 1; i < cal.frames.Length; i++)
            {
                Vector3 p = cal.frames[i].partnerRootLocalPos;
                minP = Vector3.Min(minP, p);
                maxP = Vector3.Max(maxP, p);
            }
            return 0.5f * (minP + maxP);
        }

        private Vector3 MeasureCalibFrameNeckInBase(SharedRuntimeRig rig, Kneel02MotionCalibration cal)
        {
            if (rig == null || rig.partnerInstance == null || cal == null || cal.frames == null || cal.frames.Length == 0)
                return Vector3.zero;
            Kneel02SampleFrame fr = cal.frames[0];
            rig.partnerInstance.transform.SetPositionAndRotation(fr.partnerRootLocalPos, fr.partnerRootLocalRot);
            rig.partnerInstance.transform.localScale = Vector3.one;
            ApplyLocalPos(rig, 0, fr.hipsLocalPos);
            ApplyLocalPos(rig, 1, fr.spineLocalPos);
            ApplyLocalPos(rig, 2, fr.chestLocalPos);
            ApplyLocalPos(rig, 3, fr.upperChestLocalPos);
            ApplyLocalPos(rig, 4, fr.neckLocalPos);
            int rotCnt = Mathf.Min(BodyBoneOrder.Length, fr.bodyBoneLocalRots != null ? fr.bodyBoneLocalRots.Length : 0);
            for (int bi = 0; bi < rotCnt; bi++)
            {
                if (rig.bodyBones[bi] != null)
                    rig.bodyBones[bi].localRotation = fr.bodyBoneLocalRots[bi];
            }
            Transform neckT = rig.bodyBones[4];
            return neckT != null ? neckT.position : fr.partnerRootLocalPos;
        }

        private void EnsureExactPartnerAnchorOffset(SharedRuntimeRig rig, int variantIdx, int motionIdx)
        {
            int key = variantIdx * 2 + motionIdx;
            if (key < 0 || key >= _hasExactOffsetCache.Length || _hasExactOffsetCache[key]) return;
            if (rig == null || rig.partnerInstance == null) return;

            if (motionIdx == 0)
            {
                _exactOffsetPosCache[key] = Vector3.zero;
                _exactOffsetRotCache[key] = Quaternion.identity;
                _hasExactOffsetCache[key] = true;
                return;
            }

            var cal0 = GetCalibration(variantIdx, 0);
            var calM = GetCalibration(variantIdx, motionIdx);
            if (cal0 == null || calM == null || cal0.frames == null || cal0.frames.Length == 0 || calM.frames == null || calM.frames.Length == 0)
                return;

            // Measure exact Neck world position in Milltina baseline space for M0 vs Mm -> 0.00mm Neck & stance lock!
            Vector3 neck0 = MeasureCalibFrameNeckInBase(rig, cal0);
            Vector3 neckM = MeasureCalibFrameNeckInBase(rig, calM);
            Quaternion r0 = cal0.frames[0].partnerRootLocalRot;
            Quaternion rm = calM.frames[0].partnerRootLocalRot;
            Quaternion deltaRot = r0 * Quaternion.Inverse(rm);
            Vector3 deltaPos = neck0 - (deltaRot * neckM);
            deltaPos.y = 0f;

            _exactOffsetPosCache[key] = deltaPos;
            _exactOffsetRotCache[key] = deltaRot;
            _hasExactOffsetCache[key] = true;
        }

        private void ComputeSteadyMilltinaOffsetInBase(int variantIdx, int motionIdx, out Vector3 deltaPos, out Quaternion deltaRot)
        {
            deltaPos = Vector3.zero;
            deltaRot = Quaternion.identity;

            int key = variantIdx * 2 + motionIdx;
            if (key >= 0 && key < _hasExactOffsetCache.Length && _hasExactOffsetCache[key])
            {
                deltaPos = _exactOffsetPosCache[key];
                deltaRot = _exactOffsetRotCache[key];
                return;
            }

            var calAnchor = GetCalibration(variantIdx, 0);
            var calCur = GetCalibration(variantIdx, motionIdx);
            if (calAnchor == null || calCur == null ||
                calAnchor.frames == null || calAnchor.frames.Length == 0 ||
                calCur.frames == null || calCur.frames.Length == 0)
            {
                return;
            }
            if (calAnchor == calCur)
                return;

            // Fallback before partner rig is spawned: midpoint of symmetric hip-thrust cycle
            Vector3 p0 = ComputeCalibPartnerCenter(calAnchor);
            Quaternion r0 = calAnchor.frames[0].partnerRootLocalRot;
            Vector3 pm = ComputeCalibPartnerCenter(calCur);
            Quaternion rm = calCur.frames[0].partnerRootLocalRot;

            deltaRot = r0 * Quaternion.Inverse(rm);
            deltaPos = p0 - (deltaRot * pm);
            deltaPos.y = 0f; // Preserve exact floor contact for Milltina's knees
        }

        private Vector3 ComputeMilltinaWithdrawDirInBase(int variantIdx, int motionIdx, Quaternion steadyMillRot)
        {
            var cal = GetCalibration(variantIdx, motionIdx);
            Vector3 plugAxisLocal = Vector3.back;
            if (cal != null && cal.frames != null && cal.frames.Length > 0)
            {
                Vector3 ax = cal.frames[0].plugAxisLocal;
                if (ax.sqrMagnitude > 1e-6f) plugAxisLocal = ax.normalized;
            }
            // plugAxis points from partner toward Milltina -> Milltina withdraws horizontally along +plugAxis (away from partner)
            Vector3 axisInBase = steadyMillRot * plugAxisLocal;
            Vector3 horiz = new Vector3(axisInBase.x, 0f, axisInBase.z);
            return horiz.sqrMagnitude > 1e-6f ? horiz.normalized : Vector3.back;
        }

        private void ApplyMilltinaRootTransform()
        {
            if (!_hasBaselineTransform) return;
            transform.localPosition = _baselineLocalPos + _baselineLocalRot * _currentMillOffsetPos;
            transform.localRotation = _baselineLocalRot * _currentMillOffsetRot;
        }

        private void SyncSteadyMilltinaOffsetIfIdle()
        {
            if (_withdrawPhase != WithdrawPhase.None) return;
            if (!Kneel02PartnerActive || !isCalibrated || ActiveMotionIndex < 0) return;
            int vIdx = GetCurrentVariantIndex();
            ComputeSteadyMilltinaOffsetInBase(vIdx, ActiveMotionIndex, out _currentMillOffsetPos, out _currentMillOffsetRot);
            ApplyMilltinaRootTransform();
        }

        public void BeginWithdrawSwitchTransition(Action onFullyWithdrawnSwitch, int targetMotionIndex = -1)
        {
            if (onFullyWithdrawnSwitch == null) return;
            CaptureBaselineIfNeeded();
            _pendingSwitchCallback = onFullyWithdrawnSwitch;
            _pendingTargetMotionIndex = targetMotionIndex;

            int vIdx = GetCurrentVariantIndex();
            int curM = Mathf.Clamp(ActiveMotionIndex >= 0 ? ActiveMotionIndex : 0, 0, 1);

            if (_withdrawPhase == WithdrawPhase.SwitchingWhileWithdrawn)
            {
                // Already fully withdrawn: execute retarget switch right away and restart hold blend cleanly
                _switchStartMillPos = _currentMillOffsetPos;
                _switchStartMillRot = _currentMillOffsetRot;
                _switchStartPlugBaseInBase = _lastAppliedPlugBaseInBase;
                _switchStartPlugAxisInBase = _lastAppliedPlugAxisInBase;
                _withdrawPhaseElapsedSec = 0f;
                _switchBlendT = 0f;
                CurrentWithdrawFactor01 = 1f;
                Action cb = _pendingSwitchCallback;
                _pendingSwitchCallback = null;
                cb?.Invoke();
                return;
            }

            if (_withdrawPhase == WithdrawPhase.None)
            {
                ComputeSteadyMilltinaOffsetInBase(vIdx, curM, out _currentMillOffsetPos, out _currentMillOffsetRot);
            }

            ComputeSteadyMilltinaOffsetInBase(vIdx, curM, out Vector3 curSteadyPos, out Quaternion curSteadyRot);
            Vector3 withdrawDirBase = ComputeMilltinaWithdrawDirInBase(vIdx, curM, curSteadyRot);

            _withdrawStartFactor = CurrentWithdrawFactor01;
            _withdrawStartMillPos = _currentMillOffsetPos;
            _withdrawStartMillRot = _currentMillOffsetRot;
            _withdrawOutTargetMillPos = curSteadyPos + withdrawDirBase * withdrawDistanceMeters;
            _withdrawPhase = WithdrawPhase.WithdrawingOut;
            _withdrawPhaseElapsedSec = 0f;
            _switchBlendT = 0f;
            if (!_hasFrozenNormTime)
            {
                _frozenNormTimeDuringWithdraw = (animator != null && !animator.IsInTransition(0))
                    ? animator.GetCurrentAnimatorStateInfo(0).normalizedTime
                    : _currentStateNormTime;
                _hasFrozenNormTime = true;
            }
        }

        public void CancelWithdrawTransition()
        {
            _withdrawPhase = WithdrawPhase.None;
            _withdrawPhaseElapsedSec = 0f;
            _withdrawStartFactor = 0f;
            CurrentWithdrawFactor01 = 0f;
            _pendingSwitchCallback = null;
            _pendingTargetMotionIndex = -1;
            _hasFrozenNormTime = false;
            _switchBlendT = 0f;
            if (Kneel02PartnerActive && isCalibrated && ActiveMotionIndex >= 0)
            {
                SyncSteadyMilltinaOffsetIfIdle();
            }
        }

        public void StepWithdrawalTransition(float dt)
        {
            if (!enabled) return;
            if (_withdrawPhase == WithdrawPhase.None)
            {
                CurrentWithdrawFactor01 = 0f;
                SyncSteadyMilltinaOffsetIfIdle();
                return;
            }

            float safeDt = Mathf.Max(0f, dt);
            _withdrawPhaseElapsedSec += safeDt;

            int vIdx = GetCurrentVariantIndex();
            int dstM = _pendingTargetMotionIndex >= 0
                ? Mathf.Clamp(_pendingTargetMotionIndex, 0, 1)
                : Mathf.Clamp(ActiveMotionIndex >= 0 ? ActiveMotionIndex : 0, 0, 1);

            if (_withdrawPhase == WithdrawPhase.WithdrawingOut)
            {
                float dur = Mathf.Max(0.05f, withdrawOutDurationSec * Mathf.Max(0.25f, 1f - _withdrawStartFactor));
                float u = Mathf.Clamp01(_withdrawPhaseElapsedSec / dur);
                float s = u * u * (3f - 2f * u);
                CurrentWithdrawFactor01 = Mathf.Lerp(_withdrawStartFactor, 1f, s);
                _currentMillOffsetPos = Vector3.Lerp(_withdrawStartMillPos, _withdrawOutTargetMillPos, s);
                _currentMillOffsetRot = _withdrawStartMillRot;
                if (u >= 1f)
                {
                    CurrentWithdrawFactor01 = 1f;
                    _currentMillOffsetPos = _withdrawOutTargetMillPos;
                    _switchStartMillPos = _currentMillOffsetPos;
                    _switchStartMillRot = _currentMillOffsetRot;
                    _switchStartPlugBaseInBase = _lastAppliedPlugBaseInBase;
                    _switchStartPlugAxisInBase = _lastAppliedPlugAxisInBase;
                    _withdrawPhase = WithdrawPhase.SwitchingWhileWithdrawn;
                    _withdrawPhaseElapsedSec = 0f;
                    _switchBlendT = 0f;
                    _hasFrozenNormTime = false;

                    Action cb = _pendingSwitchCallback;
                    _pendingSwitchCallback = null;
                    cb?.Invoke();
                }
            }
            else if (_withdrawPhase == WithdrawPhase.SwitchingWhileWithdrawn)
            {
                CurrentWithdrawFactor01 = 1f;
                float dur = Mathf.Max(0.05f, withdrawSwitchHoldSec);
                float u = Mathf.Clamp01(_withdrawPhaseElapsedSec / dur);
                _switchBlendT = u * u * (3f - 2f * u);

                ComputeSteadyMilltinaOffsetInBase(vIdx, dstM, out Vector3 dstSteadyPos, out Quaternion dstSteadyRot);
                Vector3 dstWithdrawDir = ComputeMilltinaWithdrawDirInBase(vIdx, dstM, dstSteadyRot);
                Vector3 dstWithdrawnPos = dstSteadyPos + dstWithdrawDir * withdrawDistanceMeters;

                _currentMillOffsetPos = Vector3.Lerp(_switchStartMillPos, dstWithdrawnPos, _switchBlendT);
                _currentMillOffsetRot = Quaternion.Slerp(_switchStartMillRot, dstSteadyRot, _switchBlendT);

                if (u >= 1f)
                {
                    _currentMillOffsetPos = dstWithdrawnPos;
                    _currentMillOffsetRot = dstSteadyRot;
                    _advanceStartMillPos = _currentMillOffsetPos;
                    _advanceStartMillRot = _currentMillOffsetRot;
                    _withdrawPhase = WithdrawPhase.AdvancingIn;
                    _withdrawPhaseElapsedSec = 0f;
                    _switchBlendT = 1f;
                }
            }
            else if (_withdrawPhase == WithdrawPhase.AdvancingIn)
            {
                float dur = Mathf.Max(0.05f, withdrawInDurationSec);
                float u = Mathf.Clamp01(_withdrawPhaseElapsedSec / dur);
                float s = u * u * (3f - 2f * u);
                CurrentWithdrawFactor01 = 1f - s;

                ComputeSteadyMilltinaOffsetInBase(vIdx, dstM, out Vector3 dstSteadyPos, out Quaternion dstSteadyRot);
                _currentMillOffsetPos = Vector3.Lerp(_advanceStartMillPos, dstSteadyPos, s);
                _currentMillOffsetRot = Quaternion.Slerp(_advanceStartMillRot, dstSteadyRot, s);

                if (u >= 1f)
                {
                    CurrentWithdrawFactor01 = 0f;
                    _currentMillOffsetPos = dstSteadyPos;
                    _currentMillOffsetRot = dstSteadyRot;
                    _withdrawPhase = WithdrawPhase.None;
                    _withdrawPhaseElapsedSec = 0f;
                    _pendingTargetMotionIndex = -1;
                    _hasFrozenNormTime = false;
                    _switchBlendT = 0f;
                }
            }

            ApplyMilltinaRootTransform();
        }

        private void DeactivatePartner(bool resetBaseline)
        {
            bool wasActive = Kneel02PartnerActive;
            Kneel02PartnerActive = false;
            ActiveMotionIndex = -1;
            _plusXlNippleRecalibrated = false;
            CancelWithdrawTransition();
            _currentMillOffsetPos = Vector3.zero;
            _currentMillOffsetRot = Quaternion.identity;

            if (_hasBaselineTransform)
            {
                transform.localPosition = _baselineLocalPos;
                transform.localRotation = _baselineLocalRot;
            }

            if (wasActive || _hasSavedGpzParams)
            {
                RestoreGpzStateIfSaved();
            }

            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this)
            {
                if (_boundSharedRig.partnerInstance != null && _boundSharedRig.partnerInstance.activeSelf)
                    _boundSharedRig.partnerInstance.SetActive(false);
                _boundSharedRig.activeOwner = null;
            }

            if (resetBaseline) _hasBaselineTransform = false;
        }

        private void Update()
        {
            if (!Kneel02PartnerActive || !isCalibrated) return;
            _lastWithdrawStepFrame = Time.frameCount;
            StepWithdrawalTransition(Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (!Kneel02PartnerActive || !isCalibrated) return;
            if (_lastWithdrawStepFrame != Time.frameCount)
            {
                _lastWithdrawStepFrame = Time.frameCount;
                StepWithdrawalTransition(Time.deltaTime);
            }
            StepPostSoftBody();
        }

        /// <summary>
        /// Deterministic post-SoftBody step (also callable in batchmode verification right after SoftBodyBreastController.StepSoftBody
        /// and right before GPZOpenXRContactBridge.ApplyGPZContactsToRenderer).
        /// </summary>
        public void StepPostSoftBody()
        {
            if (!enabled || !Kneel02PartnerActive || !isCalibrated || ActiveMotionIndex < 0) return;
            CacheReferences();
            int vIdx = GetCurrentVariantIndex();
            var cal = GetCalibration(vIdx, ActiveMotionIndex);
            if (cal == null || cal.frames == null || cal.frames.Length == 0) return;

            if (vIdx == 2 && !_plusXlNippleRecalibrated && gpz != null)
            {
                gpz.CalibrateNippleSockets(true);
                _plusXlNippleRecalibrated = true;
            }

            GetBaselineFrameWorld(out Vector3 baseOrigW, out Quaternion baseRotW);

            // Sync Milltina's steady offset in idle mode (so batchmode & direct switches immediately move Milltina, not partner)
            SyncSteadyMilltinaOffsetIfIdle();

            // Compute the steady Milltina world frame (without withdrawal pull-back) so Partner & Plug stay 100% anchored
            // at the M1 world pose while Milltina withdraws, shifts to M2, and advances back in!
            ComputeSteadyMilltinaOffsetInBase(vIdx, ActiveMotionIndex, out Vector3 steadyDeltaPos, out Quaternion steadyDeltaRot);
            Vector3 steadyOrigW = baseOrigW + baseRotW * steadyDeltaPos;
            Quaternion steadyRotW = baseRotW * steadyDeltaRot;

            // Live Milltina world frame (includes withdrawal/switch offset) for Milltina-local live hand contacts & head gaze
            Vector3 liveMillOrigW = transform.position;
            Quaternion liveMillRotW = transform.rotation;

            // C1 periodic Catmull-Rom cubic interpolation over pre-baked cycle samples (eliminates low-speed piecewise-linear stutter)
            int n = cal.frames.Length;
            float liveNormTime = (_withdrawPhase == WithdrawPhase.WithdrawingOut && _hasFrozenNormTime)
                ? _frozenNormTimeDuringWithdraw
                : ((animator != null && !animator.IsInTransition(0))
                    ? animator.GetCurrentAnimatorStateInfo(0).normalizedTime
                    : _currentStateNormTime);
            float phase = Mathf.Repeat(liveNormTime, 1f);
            float fPos = phase * n;
            int idx0 = Mathf.FloorToInt(fPos) % n;
            if (idx0 < 0) idx0 += n;
            int idxM1 = (idx0 - 1 + n) % n;
            int idx1 = (idx0 + 1) % n;
            int idx2 = (idx0 + 2) % n;
            float frac = fPos - Mathf.Floor(fPos);

            Kneel02SampleFrame frM1 = cal.frames[idxM1];
            Kneel02SampleFrame fr0 = cal.frames[idx0];
            Kneel02SampleFrame fr1 = cal.frames[idx1];
            Kneel02SampleFrame fr2 = cal.frames[idx2];

            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            // Pre-ensure exact Neck-anchored offset cache once partner rig exists (0.00mm Neck lock across M1 <-> M2!)
            if (rig.partnerInstance != null)
            {
                EnsureExactPartnerAnchorOffset(rig, vIdx, 0);
                EnsureExactPartnerAnchorOffset(rig, vIdx, 1);
                // Re-sync Milltina & steady frame if cache was just populated this frame
                SyncSteadyMilltinaOffsetIfIdle();
                ComputeSteadyMilltinaOffsetInBase(vIdx, ActiveMotionIndex, out steadyDeltaPos, out steadyDeltaRot);
                steadyOrigW = baseOrigW + baseRotW * steadyDeltaPos;
                steadyRotW = baseRotW * steadyDeltaRot;
                liveMillOrigW = transform.position;
                liveMillRotW = transform.rotation;
            }

            // 1) Compute smooth baked plug pose in world space
            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("Kneel02PlugRoot_Runtime");
                if (Application.isPlaying) rig.plugRoot.hideFlags = HideFlags.DontSave;
            }
            Vector3 plugBaseLocal = EvalCatmullRomVec3(frM1.plugBaseLocal, fr0.plugBaseLocal, fr1.plugBaseLocal, fr2.plugBaseLocal, frac);
            Vector3 plugAxisLocal = EvalCatmullRomDir(frM1.plugAxisLocal, fr0.plugAxisLocal, fr1.plugAxisLocal, fr2.plugAxisLocal, frac);

            Vector3 plugBaseInBase = steadyDeltaPos + steadyDeltaRot * plugBaseLocal;
            Vector3 plugAxisInBase = (steadyDeltaRot * plugAxisLocal).normalized;

            float wFactor = Mathf.Clamp01(CurrentWithdrawFactor01);
            if (_withdrawPhase == WithdrawPhase.SwitchingWhileWithdrawn)
            {
                plugBaseInBase = Vector3.Lerp(_switchStartPlugBaseInBase, plugBaseInBase, _switchBlendT);
                plugAxisInBase = Vector3.Slerp(_switchStartPlugAxisInBase.normalized, plugAxisInBase, _switchBlendT).normalized;
            }
            _lastAppliedPlugBaseInBase = plugBaseInBase;
            _lastAppliedPlugAxisInBase = plugAxisInBase;

            Vector3 plugBaseW = baseOrigW + baseRotW * plugBaseInBase;
            Vector3 plugAxisW = (baseRotW * plugAxisInBase).normalized;
            LastCoaxialHipShiftMeters = 0f;

            // 2) Spawn & pose shared partner rig FIRST so live coaxial pelvis-to-nipple tracking aligns
            //    BOTH the partner's pubic base (visual plug root) AND gpz.worldPlugTransform together!
            bool wantPartner = partnerPrefab != null && (!Application.isPlaying || autoSpawnPartnerInPlayMode);
            if (wantPartner)
            {
                if (rig.partnerInstance == null)
                {
                    rig.partnerInstance = Instantiate(partnerPrefab);
                    rig.partnerInstance.name = "Kneel02Partner_Runtime";
                    if (Application.isPlaying) rig.partnerInstance.hideFlags = HideFlags.DontSave;
                    rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
                    rig.lastAppliedRendererVis = -1;
                    rig.partnerAnimator = rig.partnerInstance.GetComponentInChildren<Animator>(true);
                    rig.fingerBones.Clear();
                    if (rig.partnerAnimator != null)
                    {
                        rig.partnerAnimator.enabled = false;
                        for (int bi = 0; bi < BodyBoneOrder.Length; bi++)
                            rig.bodyBones[bi] = rig.partnerAnimator.GetBoneTransform(BodyBoneOrder[bi]);
                        for (int fi = 0; fi < FingerBoneOrder.Length; fi++)
                        {
                            Transform ft = rig.partnerAnimator.GetBoneTransform(FingerBoneOrder[fi]);
                            if (ft != null) rig.fingerBones[FingerBoneOrder[fi]] = ft;
                        }
                    }
                    // Enforce 4-bone skinning on spawned partner renderers
                    var smrs = rig.partnerInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    for (int i = 0; i < smrs.Length; i++)
                    {
                        if (smrs[i] != null) smrs[i].quality = SkinQuality.Bone4;
                    }
                    rig.lastStaticEntryKey = -1;
                }

                // Populate exact Neck-anchored offset cache immediately on the spawn frame so Frame 0 already matches 0.00mm!
                if (!_hasExactOffsetCache[vIdx * 2 + ActiveMotionIndex])
                {
                    EnsureExactPartnerAnchorOffset(rig, vIdx, 0);
                    EnsureExactPartnerAnchorOffset(rig, vIdx, 1);
                    SyncSteadyMilltinaOffsetIfIdle();
                    ComputeSteadyMilltinaOffsetInBase(vIdx, ActiveMotionIndex, out steadyDeltaPos, out steadyDeltaRot);
                    steadyOrigW = baseOrigW + baseRotW * steadyDeltaPos;
                    steadyRotW = baseRotW * steadyDeltaRot;
                    liveMillOrigW = transform.position;
                    liveMillRotW = transform.rotation;

                    plugBaseInBase = steadyDeltaPos + steadyDeltaRot * plugBaseLocal;
                    plugAxisInBase = (steadyDeltaRot * plugAxisLocal).normalized;
                    if (_withdrawPhase == WithdrawPhase.SwitchingWhileWithdrawn)
                    {
                        plugBaseInBase = Vector3.Lerp(_switchStartPlugBaseInBase, plugBaseInBase, _switchBlendT);
                        plugAxisInBase = Vector3.Slerp(_switchStartPlugAxisInBase.normalized, plugAxisInBase, _switchBlendT).normalized;
                    }
                    _lastAppliedPlugBaseInBase = plugBaseInBase;
                    _lastAppliedPlugAxisInBase = plugAxisInBase;
                    plugBaseW = baseOrigW + baseRotW * plugBaseInBase;
                    plugAxisW = (baseRotW * plugAxisInBase).normalized;
                }

                if (!rig.partnerInstance.activeSelf) rig.partnerInstance.SetActive(true);
                SyncPartnerRenderersVisible(rig, showPartnerMeshInPlayMode);

                // Apply static per-entry arm/hand scales & 30 fitted finger poses when variant/motion switches
                int entryKey = vIdx * 2 + ActiveMotionIndex;
                if (rig.lastStaticEntryKey != entryKey)
                {
                    ApplyBoneScale(rig, HumanBodyBones.LeftUpperArm, cal.lUpperArmLocalScale);
                    ApplyBoneScale(rig, HumanBodyBones.LeftLowerArm, cal.lLowerArmLocalScale);
                    ApplyBoneScale(rig, HumanBodyBones.RightUpperArm, cal.rUpperArmLocalScale);
                    ApplyBoneScale(rig, HumanBodyBones.RightLowerArm, cal.rLowerArmLocalScale);
                    ApplyBoneScale(rig, HumanBodyBones.LeftHand, cal.lHandLocalScale);
                    ApplyBoneScale(rig, HumanBodyBones.RightHand, cal.rHandLocalScale);
                    if (cal.staticFingerPoses != null)
                    {
                        for (int i = 0; i < cal.staticFingerPoses.Length; i++)
                        {
                            if (rig.fingerBones.TryGetValue(cal.staticFingerPoses[i].bone, out Transform ft) && ft != null)
                                ft.localRotation = cal.staticFingerPoses[i].localRotation;
                        }
                    }
                    rig.lastStaticEntryKey = entryKey;
                }

                // Apply C1 cubic-interpolated root & body/spine/leg/arm poses in steady frame so Partner stays 100% stationary!
                Vector3 rootPosLocal = EvalCatmullRomVec3(frM1.partnerRootLocalPos, fr0.partnerRootLocalPos, fr1.partnerRootLocalPos, fr2.partnerRootLocalPos, frac);
                Quaternion rootRotLocal = EvalCatmullRomQuat(frM1.partnerRootLocalRot, fr0.partnerRootLocalRot, fr1.partnerRootLocalRot, fr2.partnerRootLocalRot, frac);
                rig.partnerInstance.transform.SetPositionAndRotation(
                    steadyOrigW + steadyRotW * rootPosLocal,
                    steadyRotW * rootRotLocal);
                rig.partnerInstance.transform.localScale = Vector3.one;

                ApplyLocalPos(rig, 0, EvalCatmullRomVec3(frM1.hipsLocalPos, fr0.hipsLocalPos, fr1.hipsLocalPos, fr2.hipsLocalPos, frac));
                ApplyLocalPos(rig, 1, EvalCatmullRomVec3(frM1.spineLocalPos, fr0.spineLocalPos, fr1.spineLocalPos, fr2.spineLocalPos, frac));
                ApplyLocalPos(rig, 2, EvalCatmullRomVec3(frM1.chestLocalPos, fr0.chestLocalPos, fr1.chestLocalPos, fr2.chestLocalPos, frac));
                ApplyLocalPos(rig, 3, EvalCatmullRomVec3(frM1.upperChestLocalPos, fr0.upperChestLocalPos, fr1.upperChestLocalPos, fr2.upperChestLocalPos, frac));
                ApplyLocalPos(rig, 4, EvalCatmullRomVec3(frM1.neckLocalPos, fr0.neckLocalPos, fr1.neckLocalPos, fr2.neckLocalPos, frac));

                int rotCnt = Mathf.Min(
                    BodyBoneOrder.Length,
                    Mathf.Min(fr0.bodyBoneLocalRots != null ? fr0.bodyBoneLocalRots.Length : 0,
                              fr1.bodyBoneLocalRots != null ? fr1.bodyBoneLocalRots.Length : 0));
                bool all4Rots = frM1.bodyBoneLocalRots != null && frM1.bodyBoneLocalRots.Length >= rotCnt &&
                                fr2.bodyBoneLocalRots != null && fr2.bodyBoneLocalRots.Length >= rotCnt;
                for (int bi = 0; bi < rotCnt; bi++)
                {
                    Transform bt = rig.bodyBones[bi];
                    if (bt == null) continue;
                    bt.localRotation = all4Rots
                        ? EvalCatmullRomQuat(frM1.bodyBoneLocalRots[bi], fr0.bodyBoneLocalRots[bi], fr1.bodyBoneLocalRots[bi], fr2.bodyBoneLocalRots[bi], frac)
                        : Quaternion.Slerp(fr0.bodyBoneLocalRots[bi], fr1.bodyBoneLocalRots[bi], frac);
                }

                // 2b) Scene 1 live nipple-center coaxial alignment:
                //     Use the exact curved visual shaft geometry so the naturally-bent shaft passes dead-center
                //     through the live anatomical nipple apex while keeping UpperChest/Neck/Hands locked at 0.00mm
                //     and both feet planted flat on the floor at 0.00mm slide (zero J-hook over-bend!).
                float trackWeight = enableLiveNippleCenterTracking ? (1f - Mathf.SmoothStep(0f, 0.35f, wFactor)) : 0f;
                CleavageSocketMode nipMode = cal.isLeftBreast ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                if (_plugVisualCtrl == null) _plugVisualCtrl = GetComponent<RuntimePlugVisualController>();
                if (trackWeight > 1e-4f && gpz != null &&
                    gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 liveNipW, out _) &&
                    TryComputePartnerPubicAnchor(rig, out Vector3 pubicNowW, out Vector3 pelvisFwdW, out Vector3 pelvisUpW))
                {
                    LastTrackedNippleWorld = liveNipW;
                    float rawAx = Vector3.Dot(liveNipW - pubicNowW, plugAxisW);
                    float diffAx = rawAx - minPubicToNippleAxialMeters;
                    const float axEps = 0.006f;
                    float safeAx = minPubicToNippleAxialMeters + 0.5f * (diffAx + Mathf.Sqrt(diffAx * diffAx + axEps * axEps));

                    Vector3 shaftOffsetW;
                    if (_plugVisualCtrl != null &&
                        _plugVisualCtrl.TryComputeCurvedShaftPointOffset(pelvisFwdW, pelvisUpW, plugAxisW, cal.plugLengthMeters, safeAx, out Vector3 curvedOffW))
                    {
                        shaftOffsetW = curvedOffW;
                    }
                    else
                    {
                        shaftOffsetW = plugAxisW * safeAx;
                    }

                    Vector3 idealPubicW = liveNipW - shaftOffsetW;
                    Vector3 rawDeltaHipsW = idealPubicW - pubicNowW;
                    float rawMag = rawDeltaHipsW.magnitude;
                    if (rawMag > 1e-5f)
                    {
                        float maxOff = Mathf.Max(0.01f, maxHipTrackOffsetMeters);
                        float clampedMag = maxOff * (float)Math.Tanh(rawMag / maxOff);
                        Vector3 appliedDeltaW = rawDeltaHipsW * ((clampedMag / rawMag) * trackWeight);
                        ApplyCoaxialHipsOffsetLockedUpperAndFeet(rig, appliedDeltaW);
                        LastCoaxialHipShiftMeters = appliedDeltaW.magnitude;
                    }

                    // Keep GPZ dent/rod shader 100% coaxial with the live nipple entry along plugAxisW
                    Vector3 centeredGpzBaseW = liveNipW - plugAxisW * safeAx;
                    plugBaseW = Vector3.Lerp(plugBaseW, centeredGpzBaseW, trackWeight);
                }

                // Record live diagnostics
                Transform hipsT = rig.bodyBones[0];
                Transform neckT = rig.bodyBones[4];
                Transform lFootT = rig.bodyBones[8];
                Transform rFootT = rig.bodyBones[12];
                if (hipsT != null) LastHipsWorldPos = hipsT.position;
                if (neckT != null) { LastNeckWorldPos = neckT.position; LastNeckWorldRot = neckT.rotation; }
                if (lFootT != null) LastLFootWorldPos = lFootT.position;
                if (rFootT != null) LastRFootWorldPos = rFootT.position;
            }
            else
            {
                if (rig.partnerInstance != null && rig.partnerInstance.activeSelf)
                    rig.partnerInstance.SetActive(false);

                // Fallback when partner mesh rig is absent: keep GPZ plug line centered on live nipple
                float trackWeight = enableLiveNippleCenterTracking ? (1f - Mathf.SmoothStep(0f, 0.35f, wFactor)) : 0f;
                CleavageSocketMode nipMode = cal.isLeftBreast ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                if (trackWeight > 1e-4f && gpz != null && gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 liveNipW, out _))
                {
                    LastTrackedNippleWorld = liveNipW;
                    float ax = Mathf.Max(minPubicToNippleAxialMeters, Vector3.Dot(liveNipW - plugBaseW, plugAxisW));
                    Vector3 idealBaseW = liveNipW - plugAxisW * ax;
                    plugBaseW = Vector3.Lerp(plugBaseW, idealBaseW, trackWeight);
                }
            }

            // 3) Commit synchronized plug transform & GPZ parameters
            Vector3 safeUp = Mathf.Abs(Vector3.Dot(plugAxisW, Vector3.up)) > 0.96f ? Vector3.back : Vector3.up;
            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, Quaternion.LookRotation(plugAxisW, safeUp));
            LastPlugBaseWorld = plugBaseW;
            LastPlugAxisWorld = plugAxisW;

            if (gpz != null)
            {
                gpz.worldPlugTransform = rig.plugRoot.transform;
                gpz.nipplePlugLengthMeters = cal.plugLengthMeters;
                gpz.nippleDentReachMeters = cal.nippleDentReachMeters;
                if (wFactor > 1e-4f)
                {
                    float grabFade = 1f - Mathf.SmoothStep(0.05f, 0.45f, wFactor);
                    gpz.SetExternalTwoHandBreastGrab(grabFade > 0.01f, cal.isLeftBreast, grabFade, grabFade > 0.25f);
                }
                if (vIdx == 0)
                {
                    // Strictly scoped Scene 1 (02-0/02-1) 体型 2 (Cow100) only:
                    // Prevent GPZ_RealDent's 50mm front-tip cave-in so the visual plug cleanly pierces
                    // the breast tip just like 体型 1 (Cow0) and 体型 3 (PlusXL), while preserving GPZ_RodShadow/Squish/Touch.
                    gpz.realMaxDepthMeters = 0.004f;
                    gpz.realSoftnessMeters = 0.008f;
                    gpz.realBreastFadeStartMeters = 0.003f;
                    gpz.realBreastFadeEndMeters = 0.010f;
                    gpz.SetExternalRealDentParamsOverride(true, 0.72f, 0.000f, 0.008f);
                }
                else
                {
                    gpz.ClearExternalRealDentParamsOverride();
                    if (cal.overrideRealDentParams)
                    {
                        gpz.realMaxDepthMeters = cal.realMaxDepthMeters;
                        gpz.realSoftnessMeters = cal.realSoftnessMeters;
                        gpz.realBreastFadeStartMeters = cal.realBreastFadeStartMeters;
                        gpz.realBreastFadeEndMeters = cal.realBreastFadeEndMeters;
                    }
                    else if (_hasSavedGpzParams)
                    {
                        gpz.realMaxDepthMeters = _savedRealMaxDepth;
                        gpz.realSoftnessMeters = _savedRealSoft;
                        gpz.realBreastFadeStartMeters = _savedRealFadeStart;
                        gpz.realBreastFadeEndMeters = _savedRealFadeEnd;
                    }
                }

                if (fr0.hasLiveContacts && fr1.hasLiveContacts)
                {
                    bool all4Live = frM1.hasLiveContacts && fr2.hasLiveContacts;
                    Vector3 moundL = all4Live
                        ? EvalCatmullRomVec3(frM1.liveMoundLocal, fr0.liveMoundLocal, fr1.liveMoundLocal, fr2.liveMoundLocal, frac)
                        : Vector3.Lerp(fr0.liveMoundLocal, fr1.liveMoundLocal, frac);
                    Vector3 outerPalmL = all4Live
                        ? EvalCatmullRomVec3(frM1.liveOuterPalmLocal, fr0.liveOuterPalmLocal, fr1.liveOuterPalmLocal, fr2.liveOuterPalmLocal, frac)
                        : Vector3.Lerp(fr0.liveOuterPalmLocal, fr1.liveOuterPalmLocal, frac);
                    Vector3 outerNrmL = all4Live
                        ? EvalCatmullRomDir(frM1.liveOuterPalmNrmLocal, fr0.liveOuterPalmNrmLocal, fr1.liveOuterPalmNrmLocal, fr2.liveOuterPalmNrmLocal, frac)
                        : Vector3.Slerp(fr0.liveOuterPalmNrmLocal, fr1.liveOuterPalmNrmLocal, frac).normalized;
                    Vector3 innerPalmL = all4Live
                        ? EvalCatmullRomVec3(frM1.liveInnerPalmLocal, fr0.liveInnerPalmLocal, fr1.liveInnerPalmLocal, fr2.liveInnerPalmLocal, frac)
                        : Vector3.Lerp(fr0.liveInnerPalmLocal, fr1.liveInnerPalmLocal, frac);
                    Vector3 innerNrmL = all4Live
                        ? EvalCatmullRomDir(frM1.liveInnerPalmNrmLocal, fr0.liveInnerPalmNrmLocal, fr1.liveInnerPalmNrmLocal, fr2.liveInnerPalmNrmLocal, frac)
                        : Vector3.Slerp(fr0.liveInnerPalmNrmLocal, fr1.liveInnerPalmNrmLocal, frac).normalized;

                    Vector3 moundW = liveMillOrigW + liveMillRotW * moundL;
                    Vector3 outerPalmW = liveMillOrigW + liveMillRotW * outerPalmL;
                    Vector3 outerNrmW = (liveMillRotW * outerNrmL).normalized;
                    Vector3 innerPalmW = liveMillOrigW + liveMillRotW * innerPalmL;
                    Vector3 innerNrmW = (liveMillRotW * innerNrmL).normalized;
                    _liveFingerBufW.Clear();
                    int fCnt = Mathf.Min(
                        fr0.liveFingerPtsLocal != null ? fr0.liveFingerPtsLocal.Length : 0,
                        fr1.liveFingerPtsLocal != null ? fr1.liveFingerPtsLocal.Length : 0);
                    bool all4Fingers = all4Live &&
                        frM1.liveFingerPtsLocal != null && frM1.liveFingerPtsLocal.Length >= fCnt &&
                        fr2.liveFingerPtsLocal != null && fr2.liveFingerPtsLocal.Length >= fCnt;
                    for (int k = 0; k < fCnt && k < 8; k++)
                    {
                        Vector3 fpL = all4Fingers
                            ? EvalCatmullRomVec3(frM1.liveFingerPtsLocal[k], fr0.liveFingerPtsLocal[k], fr1.liveFingerPtsLocal[k], fr2.liveFingerPtsLocal[k], frac)
                            : Vector3.Lerp(fr0.liveFingerPtsLocal[k], fr1.liveFingerPtsLocal[k], frac);
                        _liveFingerBufW.Add(liveMillOrigW + liveMillRotW * fpL);
                    }
                    gpz.SetExternalTwoHandLiveContacts(moundW, outerPalmW, outerNrmW, innerPalmW, innerNrmW, _liveFingerBufW);
                }
            }

            // 4) Aim Milltina's Neck + Head smoothly toward the active camera (or partner eyes) using Milltina's live root frame
            ApplyKneel02HeadGaze(rig, liveMillOrigW, liveMillRotW);
        }

        private static bool TryComputePartnerPubicAnchor(
            SharedRuntimeRig rig,
            out Vector3 anchorPosW,
            out Vector3 pelvisFwdW,
            out Vector3 pelvisUpW)
        {
            anchorPosW = Vector3.zero;
            pelvisFwdW = Vector3.forward;
            pelvisUpW = Vector3.up;
            if (rig == null || rig.partnerInstance == null || rig.bodyBones == null) return false;
            Transform hipsT = rig.bodyBones[0];
            Transform spineT = rig.bodyBones[1];
            Transform lUL = rig.bodyBones[6];
            Transform rUL = rig.bodyBones[10];
            if (hipsT == null || spineT == null || lUL == null || rUL == null) return false;

            Vector3 pRight = rUL.position - lUL.position;
            if (pRight.sqrMagnitude < 1e-6f) return false;
            pRight.Normalize();
            Vector3 thighMid = 0.5f * (lUL.position + rUL.position);
            Vector3 spineProj = Vector3.ProjectOnPlane(spineT.position - thighMid, pRight);
            if (spineProj.sqrMagnitude < 1e-6f) return false;

            pelvisUpW = (Quaternion.AngleAxis(PelvisSpinePitchCompDeg, pRight) * spineProj.normalized).normalized;
            pelvisFwdW = Vector3.Cross(pRight, pelvisUpW).normalized;
            Vector3 ls = rig.partnerInstance.transform.lossyScale;
            float pScale = Mathf.Clamp((Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f, 0.7f, 1.4f);
            anchorPosW = hipsT.position + pelvisFwdW * (PelvisAnchorForwardMeters * pScale) + pelvisUpW * (PelvisAnchorUpMeters * pScale);
            return true;
        }

        /// <summary>
        /// Shifts partner Hips rigidly by deltaHipsW while keeping the rigid pelvis triangle (lUL, rUL, Spine)
        /// rotationally invariant, UpperChest/Neck/Head/Shoulders/Arms/Hands locked at 0.00mm world pose,
        /// and both feet planted flat on the floor at 0.00mm slide via exact pre-shift-pole 2-bone Leg IK.
        /// </summary>
        private static void ApplyCoaxialHipsOffsetLockedUpperAndFeet(SharedRuntimeRig rig, Vector3 deltaHipsW)
        {
            if (rig == null || rig.bodyBones == null || deltaHipsW.sqrMagnitude < 1e-10f) return;
            Transform hipsT = rig.bodyBones[0];
            Transform spineT = rig.bodyBones[1];
            Transform chestT = rig.bodyBones[2];
            Transform upperChestT = rig.bodyBones[3];
            Transform neckT = rig.bodyBones[4];
            Transform lUL = rig.bodyBones[6];
            Transform lLL = rig.bodyBones[7];
            Transform lFoot = rig.bodyBones[8];
            Transform lToes = rig.bodyBones[9];
            Transform rUL = rig.bodyBones[10];
            Transform rLL = rig.bodyBones[11];
            Transform rFoot = rig.bodyBones[12];
            Transform rToes = rig.bodyBones[13];
            Transform lShoulder = rig.bodyBones[14];
            Transform rShoulder = rig.bodyBones[18];
            if (hipsT == null || spineT == null) return;

            Transform topLockT = upperChestT != null ? upperChestT : neckT;
            Vector3 savedTopPos = topLockT != null ? topLockT.position : Vector3.zero;
            Quaternion savedTopRot = topLockT != null ? topLockT.rotation : Quaternion.identity;
            Vector3 savedNeckPos = neckT != null ? neckT.position : Vector3.zero;
            Quaternion savedNeckRot = neckT != null ? neckT.rotation : Quaternion.identity;
            Vector3 savedLShPos = lShoulder != null ? lShoulder.position : Vector3.zero;
            Quaternion savedLShRot = lShoulder != null ? lShoulder.rotation : Quaternion.identity;
            Vector3 savedRShPos = rShoulder != null ? rShoulder.position : Vector3.zero;
            Quaternion savedRShRot = rShoulder != null ? rShoulder.rotation : Quaternion.identity;

            // Capture exact pre-shift foot poses & knee bend planes (zero knee-swivel jump!)
            bool hasL = lUL != null && lLL != null && lFoot != null;
            bool hasR = rUL != null && rLL != null && rFoot != null;
            Vector3 savedLFootPos = hasL ? lFoot.position : Vector3.zero;
            Quaternion savedLFootRot = hasL ? lFoot.rotation : Quaternion.identity;
            Quaternion savedLToesRot = lToes != null ? lToes.localRotation : Quaternion.identity;
            float l1L = hasL ? Vector3.Distance(lUL.position, lLL.position) : 0f;
            float l2L = hasL ? Vector3.Distance(lLL.position, lFoot.position) : 0f;
            Vector3 poleL = Vector3.right;
            if (hasL)
            {
                Vector3 chordL = (lFoot.position - lUL.position).normalized;
                Vector3 projL = Vector3.ProjectOnPlane(lLL.position - lUL.position, chordL);
                poleL = projL.sqrMagnitude > 1e-6f ? projL.normalized : Vector3.right;
            }

            Vector3 savedRFootPos = hasR ? rFoot.position : Vector3.zero;
            Quaternion savedRFootRot = hasR ? rFoot.rotation : Quaternion.identity;
            Quaternion savedRToesRot = rToes != null ? rToes.localRotation : Quaternion.identity;
            float l1R = hasR ? Vector3.Distance(rUL.position, rLL.position) : 0f;
            float l2R = hasR ? Vector3.Distance(rLL.position, rFoot.position) : 0f;
            Vector3 poleR = Vector3.left;
            if (hasR)
            {
                Vector3 chordR = (rFoot.position - rUL.position).normalized;
                Vector3 projR = Vector3.ProjectOnPlane(rLL.position - rUL.position, chordR);
                poleR = projR.sqrMagnitude > 1e-6f ? projR.normalized : Vector3.left;
            }

            // 1) Translate Hips rigidly within both planted-leg reach spheres (0.00mm foot slide & invariant pelvis frame!)
            Vector3 safeDelta = deltaHipsW;
            float maxLegDistL = hasL ? (l1L + l2L) * 0.9985f : 0f;
            float maxLegDistR = hasR ? (l1R + l2R) * 0.9985f : 0f;
            for (int iter = 0; iter < 3; iter++)
            {
                if (hasL && maxLegDistL > 0.1f)
                {
                    Vector3 vL = (lUL.position + safeDelta) - savedLFootPos;
                    float dL = vL.magnitude;
                    if (dL > maxLegDistL && dL > 1e-5f)
                        safeDelta -= vL * ((dL - maxLegDistL) / dL);
                }
                if (hasR && maxLegDistR > 0.1f)
                {
                    Vector3 vR = (rUL.position + safeDelta) - savedRFootPos;
                    float dR = vR.magnitude;
                    if (dR > maxLegDistR && dR > 1e-5f)
                        safeDelta -= vR * ((dR - maxLegDistR) / dR);
                }
            }
            hipsT.position += safeDelta;

            // 2) Counter-hinge Spine & Chest to bring UpperChest (and Neck/Arms/Hands) back to exact 0.00mm world pose
            if (topLockT != null)
            {
                static void AimBone(Transform pivot, Transform tip, Vector3 targetPosW, float share, float maxDeg)
                {
                    if (pivot == null || tip == null) return;
                    Vector3 cur = tip.position - pivot.position;
                    Vector3 des = targetPosW - pivot.position;
                    if (cur.sqrMagnitude < 1e-6f || des.sqrMagnitude < 1e-6f) return;
                    Quaternion q = Quaternion.FromToRotation(cur.normalized, des.normalized);
                    q.ToAngleAxis(out float deg, out Vector3 ax);
                    if (deg > 180f) deg -= 360f;
                    if (float.IsNaN(ax.x) || ax.sqrMagnitude < 1e-6f || Mathf.Abs(deg) < 1e-4f) return;
                    pivot.rotation = Quaternion.AngleAxis(Mathf.Clamp(deg * share, -maxDeg, maxDeg), ax.normalized) * pivot.rotation;
                }

                if (chestT != null)
                {
                    AimBone(spineT, topLockT, savedTopPos, 0.55f, 16f);
                    AimBone(chestT, topLockT, savedTopPos, 1.00f, 16f);
                    // Absorb tiny residual ONLY on Chest & UpperChest (NEVER move spineT.position so pelvis triangle stays exact!)
                    Vector3 rem = savedTopPos - topLockT.position;
                    if (rem.sqrMagnitude > 1e-10f)
                    {
                        chestT.position += rem * 0.50f;
                        topLockT.position = savedTopPos;
                    }
                }
                else
                {
                    AimBone(spineT, topLockT, savedTopPos, 1.00f, 18f);
                    topLockT.position = savedTopPos;
                }
                topLockT.rotation = savedTopRot;

                // Ensure Neck & Shoulders remain 0.00mm locked even if rig hierarchy parents them to Chest instead of UpperChest
                if (neckT != null && neckT != topLockT && Vector3.SqrMagnitude(neckT.position - savedNeckPos) > 1e-8f)
                    neckT.SetPositionAndRotation(savedNeckPos, savedNeckRot);
                if (lShoulder != null && Vector3.SqrMagnitude(lShoulder.position - savedLShPos) > 1e-8f)
                    lShoulder.SetPositionAndRotation(savedLShPos, savedLShRot);
                if (rShoulder != null && Vector3.SqrMagnitude(rShoulder.position - savedRShPos) > 1e-8f)
                    rShoulder.SetPositionAndRotation(savedRShPos, savedRShRot);
            }

            // 3) Re-solve both legs via analytical 2-bone IK preserving exact pre-shift knee planes & 0.00mm foot plant
            static void SolveLegExact(
                Transform ul, Transform ll, Transform ft, Transform toes,
                Vector3 ftTgtPos, Quaternion ftTgtRot, Quaternion toesLocRot,
                float l1, float l2, Vector3 kneePoleW)
            {
                if (l1 < 0.05f || l2 < 0.05f) return;
                Vector3 H = ul.position;
                Vector3 toF = ftTgtPos - H;
                float rawDist = toF.magnitude;
                float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.9995f);
                Vector3 u = rawDist > 1e-5f ? (toF / rawDist) : Vector3.down;
                float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
                float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
                Vector3 v = Vector3.ProjectOnPlane(kneePoleW, u);
                if (v.sqrMagnitude < 1e-6f) v = Vector3.back;
                v.Normalize();
                Vector3 K = H + u * (l1 * cosA) + v * (l1 * sinA);

                Vector3 curThigh = (ll.position - ul.position).normalized;
                ul.rotation = Quaternion.FromToRotation(curThigh, (K - H).normalized) * ul.rotation;
                Vector3 curShin = (ft.position - ll.position).normalized;
                ll.rotation = Quaternion.FromToRotation(curShin, (H + u * d - K).normalized) * ll.rotation;
                ft.rotation = ftTgtRot;
                if (toes != null) toes.localRotation = toesLocRot;
            }

            if (hasL) SolveLegExact(lUL, lLL, lFoot, lToes, savedLFootPos, savedLFootRot, savedLToesRot, l1L, l2L, poleL);
            if (hasR) SolveLegExact(rUL, rLL, rFoot, rToes, savedRFootPos, savedRFootRot, savedRToesRot, l1R, l2R, poleR);
        }

        private void ApplyKneel02HeadGaze(SharedRuntimeRig rig, Vector3 baseOrigW, Quaternion baseRotW)
        {
            if (!lookAtCamera || _mHeadT == null) return;

            Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);
            Vector3 fallbackEyeW = baseOrigW + baseRotW * new Vector3(0f, 1.32f, 0.36f);
            if (rig != null && rig.partnerAnimator != null)
            {
                Transform pHead = rig.partnerAnimator.GetBoneTransform(HumanBodyBones.Head);
                if (pHead != null)
                    fallbackEyeW = pHead.position + pHead.up * 0.085f + pHead.forward * 0.095f;
                else if (rig.bodyBones != null && rig.bodyBones.Length > 4 && rig.bodyBones[4] != null)
                    fallbackEyeW = rig.bodyBones[4].position + rig.bodyBones[4].up * 0.145f + rig.bodyBones[4].forward * 0.085f;
            }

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

            Quaternion chestFrameW = _mChestT != null
                ? (_mChestT.rotation * Quaternion.Inverse(_restChestRotLocal))
                : baseRotW;
            Quaternion targetHeadFrameW = baseRotW * Quaternion.Euler(clampedPitch, clampedYaw, 0f);
            if (_mNeckT != null)
                _mNeckT.rotation = Quaternion.Slerp(chestFrameW, targetHeadFrameW, 0.38f) * _restNeckRotLocal;
            _mHeadT.rotation = targetHeadFrameW * _restHeadRotLocal;

            LastGazeTargetWorld = targetW;
            LastHeadGazeAngleDeg = Vector3.Angle(targetHeadFrameW * Vector3.forward, dirW.normalized);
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

        private static void ApplyLocalPos(SharedRuntimeRig rig, int boneIdx, Vector3 pos)
        {
            Transform bt = (boneIdx >= 0 && boneIdx < rig.bodyBones.Length) ? rig.bodyBones[boneIdx] : null;
            if (bt != null) bt.localPosition = pos;
        }

        private static void ApplyBoneScale(SharedRuntimeRig rig, HumanBodyBones hb, Vector3 scale)
        {
            for (int i = 0; i < BodyBoneOrder.Length; i++)
            {
                if (BodyBoneOrder[i] == hb)
                {
                    if (rig.bodyBones[i] != null) rig.bodyBones[i].localScale = scale;
                    return;
                }
            }
        }
    }
}
