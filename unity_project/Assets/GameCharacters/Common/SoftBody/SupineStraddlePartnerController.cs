using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    [Serializable]
    public class SupineStraddleSampleFrame
    {
        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;
        public Vector3 hipsLocalPos;
        // 52 partner bone local rotations (22 body + 30 fingers) in FullBoneOrder
        public Quaternion[] boneLocalRots = Array.Empty<Quaternion>();

        // Pelvis-anchored horizontal plug pose relative to Milltina root
        public Vector3 plugBaseLocal;
        public Vector3 plugAxisLocal = Vector3.back;
        public Quaternion plugRotLocal = Quaternion.identity;
    }

    [Serializable]
    public class SupineStraddleMotionCalibration
    {
        public int variantIndex;
        public int motionIndex;
        public string variantName;
        public string motionName;
        public Vector3 partnerRootLocalScale = Vector3.one;
        public bool isDynamicThrust;

        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.017f;

        // Optional PartnerGrabThrust (mIdx==2) / Cow0-Cow100 breast gather routed via SelfHandBreastRigController
        public bool useBreastGatherOverride;
        public float breastInwardGatherMeters;
        public float breastInwardYawDeg;
        public float breastMinSepScale = 1.0f;
        public float breastLateralSqueeze;

        // Optional volume-preserving ceiling stretch (Chest +Z == World +Y when supine) so Cow0/Cow100 wrap the plug!
        public bool useBreastForwardStretch;
        public float breastForwardStretch;
        public float breastForwardSlideMeters;

        // 1 static frame for mIdx=0..1, or 25 C0 periodic frames (index 0 == index 24) for mIdx=2
        public SupineStraddleSampleFrame[] frames = Array.Empty<SupineStraddleSampleFrame>();
    }

    /// <summary>
    /// Production runtime partner controller (DefaultExecutionOrder 11435: runs AFTER Animator,
    /// BEFORE SelfHandBreastRigController [11500], SoftBodyBreastController [12000], and GPZOpenXRContactBridge [12600])
    /// driving PostureMode=3 (Supine):
    ///   - MotionIndex=0 (PZ1_Supine_001_Alt01) &amp; MotionIndex=1 (PZ1_Supine_002_Motion03):
    ///       Unified floor-grounded kneeling straddle partner + horizontal pelvis-anchored plug (CleavageSocketMode.Normal)
    ///   - MotionIndex=2 (PZ1_Supine_003_PartnerGrabThrust):
    ///       25-keyframe C0 periodic kneeling hip-thrust (0.0mm knee/toe slide) + breast-locked partner hands &amp; 30 fingers
    ///       + pelvis-riding horizontal plug + variant-calibrated cleavage gather routed cleanly through HandRig
    ///   - Dynamically tracks live Milltina root Transform, supports instant showPartnerMeshInPlayMode toggle,
    ///     and cleanly restores all GPZ/HandRig/SoftBody state on exit.
    /// </summary>
    [DefaultExecutionOrder(11435)]
    public class SupineStraddlePartnerController : MonoBehaviour
    {
        public static readonly HumanBodyBones[] FullBoneOrder = new[]
        {
            // 0..21: 22 body bones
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
            HumanBodyBones.RightHand,
            // 22..36: Left 15 finger bones
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            // 37..51: Right 15 finger bones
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

        [Tooltip("Kneeling straddle partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned in Supine states.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;
        [Tooltip("Toggle visual partner mesh visibility in PlayMode while keeping partner bone tracking & GPZ horizontal plug active.")]
        public bool showPartnerMeshInPlayMode = true;

        [Header("Head Gaze Control")]
        [Tooltip("Aim Milltina's Neck + Head smoothly toward the kneeling straddle partner eye baseline (or live camera if followCameraWithHead is true).")]
        public bool lookAtCamera = true;
        [Tooltip("If false, keeps face/head locked to the motion's partner-eye baseline while eyeballs handle live camera gaze.")]
        public bool followCameraWithHead = true;
        private const float MaxHeadGazeYawDeg = 55f;
        private const float MaxHeadGazePitchUpDeg = 58f;
        private const float MaxHeadGazePitchDownDeg = 70f;
        private const float HeadGazeNeckShare = 0.38f;

        public bool isCalibrated = false;
        // 3 variants x 3 motions = 9 entries
        public SupineStraddleMotionCalibration[] calibrations = Array.Empty<SupineStraddleMotionCalibration>();

        public bool SupineStraddleActive { get; private set; }
        public int ActiveMotionIndex { get; private set; } = -1;
        public Vector3 LastPartnerWorldPos { get; private set; }
        public Quaternion LastPartnerWorldRot { get; private set; } = Quaternion.identity;
        public Vector3 LastHipsWorldPos { get; private set; }
        public Vector3 LastHeadWorldPos { get; private set; }
        public Quaternion LastHeadWorldRot { get; private set; } = Quaternion.identity;
        public Vector3 LastLKneeWorldPos { get; private set; }
        public Vector3 LastRKneeWorldPos { get; private set; }
        public Vector3 LastLToesWorldPos { get; private set; }
        public Vector3 LastRToesWorldPos { get; private set; }
        public Vector3 LastLHandWorldPos { get; private set; }
        public Vector3 LastRHandWorldPos { get; private set; }
        public Vector3 LastPlugBaseWorld { get; private set; }
        public Vector3 LastPlugAxisWorld { get; private set; } = Vector3.back;
        public Vector3 LastPlugTipWorld { get; private set; }
        public Vector3 LastGazeTargetWorld { get; private set; }
        public float LastHeadGazeAngleDeg { get; private set; }
        public GameObject ActivePartnerInstance => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.partnerInstance : null;
        public GameObject ActivePlugRoot => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.plugRoot : null;

        private sealed class SharedRuntimeRig
        {
            public GameObject partnerInstance;
            public Animator partnerAnimator;
            public Transform[] bones = new Transform[FullBoneOrder.Length];
            public Renderer[] partnerRenderers;
            public int lastAppliedRendererVis = -1;
            public GameObject plugRoot;
            public SupineStraddlePartnerController activeOwner;
            public readonly HashSet<SupineStraddlePartnerController> owners = new HashSet<SupineStraddlePartnerController>();
        }

        private static readonly Dictionary<int, SharedRuntimeRig> s_SharedRigs = new Dictionary<int, SharedRuntimeRig>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSharedRigsStatic()
        {
            s_SharedRigs.Clear();
        }

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);
        private float _latestStateNormTime;
        private SharedRuntimeRig _boundSharedRig;
        private int _sharedRigScopeKey;
        private bool _hasSavedGpzParams;
        private Transform _savedExternalPlugTransform;
        private bool _savedEnableSoftPlugTilt;
        private CleavageSocketMode _savedSocketMode;
        private bool _appliedBreastGatherOverride;
        private bool _appliedBreastForwardStretch;

        private Transform _mChestT;
        private Transform _mNeckT;
        private Transform _mHeadT;
        private Quaternion _restChestRotLocal = Quaternion.identity;
        private Quaternion _restNeckRotLocal = Quaternion.identity;
        private Quaternion _restHeadRotLocal = Quaternion.identity;
        private bool _millBonesCached;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearSupineStraddleStates(true);
        }

        private void OnDestroy()
        {
            ForceClearSupineStraddleStates(true);
            ReleaseSharedRigOwnership();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (handRig == null) handRig = GetComponent<SelfHandBreastRigController>() ?? GetComponentInChildren<SelfHandBreastRigController>(true);
            if (gpz == null) gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);

            if (animator != null && animator.isHuman && !_millBonesCached)
            {
                _mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                _mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                Quaternion invRootR = Quaternion.Inverse(transform.rotation);
                bool looksUprightTpose = _mChestT != null && Vector3.Dot(invRootR * (_mChestT.rotation * Vector3.up), Vector3.up) > 0.7f;
                _restChestRotLocal = (looksUprightTpose && _mChestT != null) ? (invRootR * _mChestT.rotation) : Quaternion.identity;
                _restNeckRotLocal = (looksUprightTpose && _mNeckT != null) ? (invRootR * _mNeckT.rotation) : Quaternion.identity;
                _restHeadRotLocal = (looksUprightTpose && _mHeadT != null) ? (invRootR * _mHeadT.rotation) : Quaternion.identity;
                _millBonesCached = (_mHeadT != null);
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
                return _boundSharedRig;

            ReleaseSharedRigOwnership();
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

        public void RegisterSupineStraddleStateEnter(SelfHandBreastStateBehaviour state, int motionIndex, float normalizedTime)
        {
            if (state != null)
            {
                if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                    _activeStates.Clear();
                else
                    _activeStates.Remove(state);
                _activeStates.Add(state);
            }
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 2);
            _latestStateNormTime = normalizedTime;
            SupineStraddleActive = true;
        }

        public void SyncSupineStraddleStateUpdate(SelfHandBreastStateBehaviour state, int motionIndex, float normalizedTime)
        {
            if (state != null)
            {
                if (_activeStates.Count == 0)
                    _activeStates.Add(state);
                else if (_activeStates[_activeStates.Count - 1] != state)
                    return;
            }
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 2);
            _latestStateNormTime = normalizedTime;
            SupineStraddleActive = true;
        }

        public bool UnregisterSupineStraddleStateExit(SelfHandBreastStateBehaviour state)
        {
            if (state != null) _activeStates.Remove(state);
            if (_activeStates.Count > 0) return false;
            ForceClearSupineStraddleStates(false);
            return true;
        }

        public void ForceClearSupineStraddleStates(bool immediate = true)
        {
            _activeStates.Clear();
            SupineStraddleActive = false;
            ActiveMotionIndex = -1;

            if (softBody == null || handRig == null || gpz == null) CacheReferences();
            if (_appliedBreastGatherOverride)
            {
                if (handRig != null) handRig.ClearExternalBreastGatherOverride();
                if (softBody != null) softBody.SetExtraUnderSupportCradle(0f, 0f);
                _appliedBreastGatherOverride = false;
            }
            if (_appliedBreastForwardStretch)
            {
                if (softBody != null) softBody.ClearExternalForwardStretch();
                _appliedBreastForwardStretch = false;
            }

            if (gpz != null && _hasSavedGpzParams)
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

            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this)
            {
                _boundSharedRig.activeOwner = null;
                if (_boundSharedRig.partnerInstance != null) _boundSharedRig.partnerInstance.SetActive(false);
                if (_boundSharedRig.plugRoot != null) _boundSharedRig.plugRoot.SetActive(false);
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

        private SupineStraddleMotionCalibration FindCalibration(int variantIndex, int motionIndex)
        {
            if (calibrations == null || calibrations.Length == 0) return null;
            for (int i = 0; i < calibrations.Length; i++)
            {
                var c = calibrations[i];
                if (c != null && c.variantIndex == variantIndex && c.motionIndex == motionIndex)
                    return c;
            }
            return null;
        }

        /// <summary>
        /// Computes Variant 1 (v0, Cow100)'s exact canonical partner Head bone world position in Supine
        /// via direct FK along the 6-bone spine chain (Hips..Head) so Variant 2 &amp; Variant 3 initial camera
        /// orientation matches Variant 1 identically (0.00 deg pitch/yaw discrepancy!).
        /// </summary>
        public bool TryGetVariant0HeadWorldPos(out Vector3 headWorldPos)
        {
            headWorldPos = Vector3.zero;
            if (!SupineStraddleActive || _boundSharedRig == null || _boundSharedRig.partnerInstance == null)
                return false;

            if (ResolveVariantIndex() == 0 && _boundSharedRig.bones[5] != null)
            {
                headWorldPos = _boundSharedRig.bones[5].position;
                return true;
            }

            var cal0 = FindCalibration(0, 0);
            if (cal0 == null || cal0.frames == null || cal0.frames.Length == 0 || _boundSharedRig.bones[0] == null || _boundSharedRig.bones[5] == null)
                return false;

            var fr0 = cal0.frames[0];
            if (fr0.boneLocalRots == null || fr0.boneLocalRots.Length < 6)
                return false;

            Transform partnerRoot = _boundSharedRig.partnerInstance.transform;
            Vector3 v0RootPosW = transform.position + transform.rotation * fr0.partnerRootLocalPos;
            Quaternion v0RootRotW = transform.rotation * fr0.partnerRootLocalRot;
            Matrix4x4 m = Matrix4x4.TRS(v0RootPosW, v0RootRotW, cal0.partnerRootLocalScale);

            // Walk any intermediate transforms between partnerRoot and Hips (e.g. Armature)
            var preChain = new List<Transform>(4);
            Transform p = _boundSharedRig.bones[0].parent;
            while (p != null && p != partnerRoot)
            {
                preChain.Add(p);
                p = p.parent;
            }
            for (int i = preChain.Count - 1; i >= 0; i--)
                m *= Matrix4x4.TRS(preChain[i].localPosition, preChain[i].localRotation, preChain[i].localScale);

            // Walk Hips(0) -> Spine(1) -> Chest(2) -> UpperChest(3) -> Neck(4) -> Head(5)
            // (handling any optional missing UpperChest by traversing exact Transform parents)
            var rotByTf = new Dictionary<Transform, Quaternion>(6);
            for (int bi = 0; bi <= 5; bi++)
            {
                if (_boundSharedRig.bones[bi] != null)
                    rotByTf[_boundSharedRig.bones[bi]] = fr0.boneLocalRots[bi];
            }

            var headChain = new List<Transform>(8);
            Transform cur = _boundSharedRig.bones[5];
            while (cur != null && cur != _boundSharedRig.bones[0])
            {
                headChain.Add(cur);
                cur = cur.parent;
            }
            Transform hipsT = _boundSharedRig.bones[0];
            m *= Matrix4x4.TRS(fr0.hipsLocalPos, fr0.boneLocalRots[0], hipsT.localScale);
            for (int i = headChain.Count - 1; i >= 0; i--)
            {
                Transform bt = headChain[i];
                Quaternion r = rotByTf.TryGetValue(bt, out Quaternion ov) ? ov : bt.localRotation;
                m *= Matrix4x4.TRS(bt.localPosition, r, bt.localScale);
            }

            headWorldPos = m.MultiplyPoint3x4(Vector3.zero);
            return true;
        }

        private void LateUpdate()
        {
            StepPreSoftBody();
        }

        public void StepPreSoftBody()
        {
            if (!enabled || !SupineStraddleActive || !isCalibrated) return;
            if (softBody == null || handRig == null || gpz == null) CacheReferences();

            int vIdx = ResolveVariantIndex();
            int mIdx = Mathf.Clamp(ActiveMotionIndex, 0, 2);
            var cal = FindCalibration(vIdx, mIdx);
            if (cal == null || cal.frames == null || cal.frames.Length == 0) return;

            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            SupineStraddleSampleFrame fr0;
            SupineStraddleSampleFrame fr1;
            float frac = 0f;

            if (cal.isDynamicThrust && cal.frames.Length >= 2)
            {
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
                float ph = normTime - Mathf.Floor(normTime);
                int segCount = cal.frames.Length - 1;
                float fScaled = ph * segCount;
                int idx0 = Mathf.Clamp(Mathf.FloorToInt(fScaled), 0, segCount - 1);
                int idx1 = idx0 + 1;
                frac = Mathf.Clamp01(fScaled - idx0);
                fr0 = cal.frames[idx0];
                fr1 = cal.frames[idx1];
            }
            else
            {
                fr0 = cal.frames[0];
                fr1 = cal.frames[0];
                frac = 0f;
            }

            Vector3 baseOrigW = transform.position;
            Quaternion baseRotW = transform.rotation;

            // 1) Update pelvis-anchored horizontal plug & GPZ Normal cleavage socket
            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("SupineStraddlePlugRoot_Runtime");
                if (Application.isPlaying) rig.plugRoot.hideFlags = HideFlags.DontSave;
            }
            if (!rig.plugRoot.activeSelf) rig.plugRoot.SetActive(true);

            Vector3 plugBaseLocal = Vector3.Lerp(fr0.plugBaseLocal, fr1.plugBaseLocal, frac);
            Quaternion plugRotLocal = Quaternion.Slerp(fr0.plugRotLocal, fr1.plugRotLocal, frac);
            Vector3 plugAxisLocal = Vector3.Slerp(fr0.plugAxisLocal.normalized, fr1.plugAxisLocal.normalized, frac).normalized;

            Vector3 plugBaseW = baseOrigW + baseRotW * plugBaseLocal;
            Quaternion plugRotW = baseRotW * plugRotLocal;
            Vector3 plugAxisW = (baseRotW * plugAxisLocal).normalized;
            Vector3 plugTipW = plugBaseW + plugAxisW * cal.plugLengthMeters;

            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, plugRotW);
            LastPlugBaseWorld = plugBaseW;
            LastPlugAxisWorld = plugAxisW;
            LastPlugTipWorld = plugTipW;

            // 2) For MotionIndex=2 (PartnerGrabThrust), route variant-calibrated cleavage gather through HandRig
            //    so SelfHandBreastRigController (Order 11500) preserves it cleanly without overwriting to 0!
            if (cal.useBreastGatherOverride)
            {
                if (handRig != null)
                {
                    handRig.SetExternalBreastGatherOverride(
                        true,
                        cal.breastInwardGatherMeters,
                        cal.breastInwardYawDeg,
                        cal.breastMinSepScale,
                        cal.breastLateralSqueeze,
                        ignoreBodyFitWeight: true);
                }
                if (softBody != null)
                {
                    softBody.SetExtraUnderSupportCradle(
                        0f, 0f,
                        cal.breastInwardGatherMeters,
                        cal.breastInwardYawDeg,
                        cal.breastMinSepScale,
                        cal.breastLateralSqueeze);
                }
                _appliedBreastGatherOverride = true;
            }
            else if (_appliedBreastGatherOverride)
            {
                if (handRig != null) handRig.ClearExternalBreastGatherOverride();
                if (softBody != null) softBody.SetExtraUnderSupportCradle(0f, 0f);
                _appliedBreastGatherOverride = false;
            }

            if (cal.useBreastForwardStretch && softBody != null)
            {
                softBody.SetExternalForwardStretch(cal.breastForwardStretch, cal.breastForwardSlideMeters, 0f);
                _appliedBreastForwardStretch = true;
            }
            else if (_appliedBreastForwardStretch)
            {
                if (softBody != null) softBody.ClearExternalForwardStretch();
                _appliedBreastForwardStretch = false;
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
                gpz.activeSocketMode = CleavageSocketMode.Normal;
                gpz.worldPlugTransform = rig.plugRoot.transform;
                gpz.enableSoftPlugTilt = false;
                gpz.enableCleavageDent = true;
                gpz.enableRodShadow = true;
            }

            // 3) Spawn & pose shared kneeling straddle partner rig (52 bones: 22 body + 30 fingers;
            //    keep GameObject active for eye POV/bone tracking; toggle visual renderers via showPartnerMeshInPlayMode)
            bool wantPartner = partnerPrefab != null && (!Application.isPlaying || autoSpawnPartnerInPlayMode);
            if (!wantPartner)
            {
                if (rig.partnerInstance != null && rig.partnerInstance.activeSelf)
                    rig.partnerInstance.SetActive(false);
                ApplySupineHeadGaze(rig, baseOrigW, baseRotW);
                return;
            }

            if (rig.partnerInstance == null)
            {
                rig.partnerInstance = Instantiate(partnerPrefab);
                rig.partnerInstance.name = "SupineStraddlePartner_Runtime";
                if (Application.isPlaying) rig.partnerInstance.hideFlags = HideFlags.DontSave;
                rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
                rig.lastAppliedRendererVis = -1;
                rig.partnerAnimator = rig.partnerInstance.GetComponentInChildren<Animator>(true);
                if (rig.partnerAnimator != null)
                {
                    rig.partnerAnimator.enabled = false;
                    for (int bi = 0; bi < FullBoneOrder.Length; bi++)
                        rig.bones[bi] = rig.partnerAnimator.GetBoneTransform(FullBoneOrder[bi]);
                }
                var smrs = rig.partnerInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null) smrs[i].quality = SkinQuality.Bone4;
                }
            }

            if (!rig.partnerInstance.activeSelf) rig.partnerInstance.SetActive(true);
            SyncPartnerRenderersVisible(rig, showPartnerMeshInPlayMode);

            Vector3 rootPosLocal = Vector3.Lerp(fr0.partnerRootLocalPos, fr1.partnerRootLocalPos, frac);
            Quaternion rootRotLocal = Quaternion.Slerp(fr0.partnerRootLocalRot, fr1.partnerRootLocalRot, frac);
            Vector3 partnerPosW = baseOrigW + baseRotW * rootPosLocal;
            Quaternion partnerRotW = baseRotW * rootRotLocal;
            rig.partnerInstance.transform.SetPositionAndRotation(partnerPosW, partnerRotW);
            rig.partnerInstance.transform.localScale = cal.partnerRootLocalScale;
            LastPartnerWorldPos = partnerPosW;
            LastPartnerWorldRot = partnerRotW;

            if (rig.bones[0] != null)
                rig.bones[0].localPosition = Vector3.Lerp(fr0.hipsLocalPos, fr1.hipsLocalPos, frac);

            int rotCnt = Mathf.Min(
                FullBoneOrder.Length,
                Mathf.Min(fr0.boneLocalRots != null ? fr0.boneLocalRots.Length : 0,
                          fr1.boneLocalRots != null ? fr1.boneLocalRots.Length : 0));
            for (int bi = 0; bi < rotCnt; bi++)
            {
                Transform bt = rig.bones[bi];
                if (bt != null) bt.localRotation = Quaternion.Slerp(fr0.boneLocalRots[bi], fr1.boneLocalRots[bi], frac);
            }

            if (rig.bones[0] != null) LastHipsWorldPos = rig.bones[0].position;
            if (rig.bones[5] != null) { LastHeadWorldPos = rig.bones[5].position; LastHeadWorldRot = rig.bones[5].rotation; }
            if (rig.bones[7] != null) LastLKneeWorldPos = rig.bones[7].position;
            if (rig.bones[11] != null) LastRKneeWorldPos = rig.bones[11].position;
            if (rig.bones[9] != null) LastLToesWorldPos = rig.bones[9].position;
            if (rig.bones[13] != null) LastRToesWorldPos = rig.bones[13].position;
            if (rig.bones[17] != null) LastLHandWorldPos = rig.bones[17].position;
            if (rig.bones[21] != null) LastRHandWorldPos = rig.bones[21].position;

            ApplySupineHeadGaze(rig, baseOrigW, baseRotW);
        }

        private void ApplySupineHeadGaze(SharedRuntimeRig rig, Vector3 baseOrigW, Quaternion baseRotW)
        {
            if (!lookAtCamera) return;
            if (!_millBonesCached) CacheReferences();
            if (_mHeadT == null) return;

            Quaternion chestFrameW = _mChestT != null
                ? (_mChestT.rotation * Quaternion.Inverse(_restChestRotLocal))
                : baseRotW;
            Quaternion invChestFrameW = Quaternion.Inverse(chestFrameW);

            Vector3 fallbackEyeW = baseOrigW + baseRotW * new Vector3(0f, 0.78f, 0.10f);
            if (rig != null && rig.partnerInstance != null)
            {
                if (rig.bones[5] != null)
                    fallbackEyeW = rig.bones[5].position + rig.bones[5].up * 0.085f + rig.bones[5].forward * 0.095f;
                else if (rig.bones[4] != null)
                    fallbackEyeW = rig.bones[4].position + rig.bones[4].up * 0.145f + rig.bones[4].forward * 0.085f;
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
                    Vector3 toCamC = invChestFrameW * (toCamW / dist);
                    if (toCamC.z >= -0.15f)
                        targetW = camPosW;
                }
            }

            Vector3 dirW = targetW - _mHeadT.position;
            if (dirW.sqrMagnitude < 1e-6f) dirW = chestFrameW * Vector3.forward;
            Vector3 dirC = (invChestFrameW * dirW).normalized;

            float rawYawDeg = Mathf.Atan2(dirC.x, dirC.z) * Mathf.Rad2Deg;
            float horizLen = Mathf.Sqrt(dirC.x * dirC.x + dirC.z * dirC.z);
            float rawPitchDeg = -Mathf.Atan2(dirC.y, horizLen) * Mathf.Rad2Deg;

            float clampedYaw = Mathf.Clamp(rawYawDeg, -MaxHeadGazeYawDeg, MaxHeadGazeYawDeg);
            float clampedPitch = Mathf.Clamp(rawPitchDeg, -MaxHeadGazePitchUpDeg, MaxHeadGazePitchDownDeg);

            Quaternion targetHeadFrameW = chestFrameW * Quaternion.Euler(clampedPitch, clampedYaw, 0f);
            if (_mNeckT != null)
                _mNeckT.rotation = Quaternion.Slerp(chestFrameW, targetHeadFrameW, HeadGazeNeckShare) * _restNeckRotLocal;
            _mHeadT.rotation = targetHeadFrameW * _restHeadRotLocal;

            LastGazeTargetWorld = targetW;
            LastHeadGazeAngleDeg = Vector3.Angle(targetHeadFrameW * Vector3.forward, dirW.normalized);
        }
    }
}
