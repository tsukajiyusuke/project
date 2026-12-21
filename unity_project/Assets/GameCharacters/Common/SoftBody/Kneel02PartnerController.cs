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

        private sealed class SharedRuntimeRig
        {
            public GameObject partnerInstance;
            public Animator partnerAnimator;
            public Transform[] bodyBones = new Transform[BodyBoneOrder.Length];
            public readonly Dictionary<HumanBodyBones, Transform> fingerBones = new Dictionary<HumanBodyBones, Transform>(32);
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

        public void SetShowPartnerMeshInPlayMode(bool show)
        {
            showPartnerMeshInPlayMode = show;
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this && _boundSharedRig.partnerInstance != null)
            {
                if (!show)
                    _boundSharedRig.partnerInstance.SetActive(false);
                else if (Kneel02PartnerActive)
                    _boundSharedRig.partnerInstance.SetActive(true);
            }
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (gpz == null) gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);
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
            gpz.ClearExternalTwoHandLiveContacts();
            _hasSavedGpzParams = false;
            _savedExternalPlugTransform = null;
        }

        public void RegisterKneel02StateEnter(SelfHandBreastStateBehaviour owner, int motionIndex, float normTime = 0f)
        {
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

        private void DeactivatePartner(bool resetBaseline)
        {
            bool wasActive = Kneel02PartnerActive;
            Kneel02PartnerActive = false;
            ActiveMotionIndex = -1;
            _plusXlNippleRecalibrated = false;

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

        private void LateUpdate()
        {
            if (!Kneel02PartnerActive || !isCalibrated) return;
            StepPostSoftBody();
        }

        /// <summary>
        /// Deterministic post-SoftBody step (also callable in batchmode verification right after SoftBodyBreastController.StepSoftBody
        /// and right before GPZOpenXRContactBridge.ApplyGPZContactsToRenderer).
        /// </summary>
        public void StepPostSoftBody()
        {
            if (!Kneel02PartnerActive || !isCalibrated || ActiveMotionIndex < 0) return;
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

            // Smooth periodic interpolation over pre-baked cycle samples
            int n = cal.frames.Length;
            float phase = Mathf.Repeat(_currentStateNormTime, 1f);
            float fPos = phase * n;
            int idx0 = Mathf.FloorToInt(fPos) % n;
            if (idx0 < 0) idx0 += n;
            int idx1 = (idx0 + 1) % n;
            float frac = fPos - Mathf.Floor(fPos);

            Kneel02SampleFrame fr0 = cal.frames[idx0];
            Kneel02SampleFrame fr1 = cal.frames[idx1];

            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            // 1) Update runtime plug transform & GPZ parameters
            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("Kneel02PlugRoot_Runtime");
                if (Application.isPlaying) rig.plugRoot.hideFlags = HideFlags.DontSave;
            }
            Vector3 plugBaseLocal = Vector3.Lerp(fr0.plugBaseLocal, fr1.plugBaseLocal, frac);
            Vector3 plugAxisLocal = Vector3.Slerp(fr0.plugAxisLocal.normalized, fr1.plugAxisLocal.normalized, frac).normalized;
            Vector3 plugBaseW = baseOrigW + baseRotW * plugBaseLocal;
            Vector3 plugAxisW = (baseRotW * plugAxisLocal).normalized;
            Vector3 safeUp = Mathf.Abs(Vector3.Dot(plugAxisW, Vector3.up)) > 0.96f ? Vector3.back : Vector3.up;
            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, Quaternion.LookRotation(plugAxisW, safeUp));
            LastPlugBaseWorld = plugBaseW;
            LastPlugAxisWorld = plugAxisW;

            if (gpz != null)
            {
                gpz.worldPlugTransform = rig.plugRoot.transform;
                gpz.nipplePlugLengthMeters = cal.plugLengthMeters;
                gpz.nippleDentReachMeters = cal.nippleDentReachMeters;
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

                if (fr0.hasLiveContacts && fr1.hasLiveContacts)
                {
                    Vector3 moundW = baseOrigW + baseRotW * Vector3.Lerp(fr0.liveMoundLocal, fr1.liveMoundLocal, frac);
                    Vector3 outerPalmW = baseOrigW + baseRotW * Vector3.Lerp(fr0.liveOuterPalmLocal, fr1.liveOuterPalmLocal, frac);
                    Vector3 outerNrmW = (baseRotW * Vector3.Slerp(fr0.liveOuterPalmNrmLocal, fr1.liveOuterPalmNrmLocal, frac)).normalized;
                    Vector3 innerPalmW = baseOrigW + baseRotW * Vector3.Lerp(fr0.liveInnerPalmLocal, fr1.liveInnerPalmLocal, frac);
                    Vector3 innerNrmW = (baseRotW * Vector3.Slerp(fr0.liveInnerPalmNrmLocal, fr1.liveInnerPalmNrmLocal, frac)).normalized;
                    _liveFingerBufW.Clear();
                    int fCnt = Mathf.Min(
                        fr0.liveFingerPtsLocal != null ? fr0.liveFingerPtsLocal.Length : 0,
                        fr1.liveFingerPtsLocal != null ? fr1.liveFingerPtsLocal.Length : 0);
                    for (int k = 0; k < fCnt && k < 8; k++)
                    {
                        _liveFingerBufW.Add(baseOrigW + baseRotW * Vector3.Lerp(fr0.liveFingerPtsLocal[k], fr1.liveFingerPtsLocal[k], frac));
                    }
                    gpz.SetExternalTwoHandLiveContacts(moundW, outerPalmW, outerNrmW, innerPalmW, innerNrmW, _liveFingerBufW);
                }
            }

            // 2) Spawn & pose shared partner mesh if enabled
            bool wantPartner = partnerPrefab != null && (!Application.isPlaying || (autoSpawnPartnerInPlayMode && showPartnerMeshInPlayMode));
            if (!wantPartner)
            {
                if (rig.partnerInstance != null && rig.partnerInstance.activeSelf)
                    rig.partnerInstance.SetActive(false);
                return;
            }

            if (rig.partnerInstance == null)
            {
                rig.partnerInstance = Instantiate(partnerPrefab);
                rig.partnerInstance.name = "Kneel02Partner_Runtime";
                if (Application.isPlaying) rig.partnerInstance.hideFlags = HideFlags.DontSave;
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

            if (!rig.partnerInstance.activeSelf) rig.partnerInstance.SetActive(true);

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

            // Apply interpolated root & body/spine/leg/arm poses
            Vector3 rootPosLocal = Vector3.Lerp(fr0.partnerRootLocalPos, fr1.partnerRootLocalPos, frac);
            Quaternion rootRotLocal = Quaternion.Slerp(fr0.partnerRootLocalRot, fr1.partnerRootLocalRot, frac);
            rig.partnerInstance.transform.SetPositionAndRotation(
                baseOrigW + baseRotW * rootPosLocal,
                baseRotW * rootRotLocal);
            rig.partnerInstance.transform.localScale = Vector3.one;

            ApplyLocalPos(rig, 0, Vector3.Lerp(fr0.hipsLocalPos, fr1.hipsLocalPos, frac));
            ApplyLocalPos(rig, 1, Vector3.Lerp(fr0.spineLocalPos, fr1.spineLocalPos, frac));
            ApplyLocalPos(rig, 2, Vector3.Lerp(fr0.chestLocalPos, fr1.chestLocalPos, frac));
            ApplyLocalPos(rig, 3, Vector3.Lerp(fr0.upperChestLocalPos, fr1.upperChestLocalPos, frac));
            ApplyLocalPos(rig, 4, Vector3.Lerp(fr0.neckLocalPos, fr1.neckLocalPos, frac));

            int rotCnt = Mathf.Min(
                BodyBoneOrder.Length,
                Mathf.Min(fr0.bodyBoneLocalRots != null ? fr0.bodyBoneLocalRots.Length : 0,
                          fr1.bodyBoneLocalRots != null ? fr1.bodyBoneLocalRots.Length : 0));
            for (int bi = 0; bi < rotCnt; bi++)
            {
                Transform bt = rig.bodyBones[bi];
                if (bt != null) bt.localRotation = Quaternion.Slerp(fr0.bodyBoneLocalRots[bi], fr1.bodyBoneLocalRots[bi], frac);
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
