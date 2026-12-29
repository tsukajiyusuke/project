using System;
using System.Collections.Generic;
using UnityEngine;
using VRGame.UI;

namespace VRGame.SoftBody
{
    [Serializable]
    public class AllFoursPartnerCalibration
    {
        public int variantIndex;
        public int motionIndex;
        public string motionName;

        // Supine partner root transform relative to Milltina root
        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;
        public Vector3 partnerRootLocalScale = Vector3.one;

        // Static posed partner Humanoid bone local rotations (leg spread, relaxed arms, etc.)
        public PartnerBonePose[] bonePoses = Array.Empty<PartnerBonePose>();

        // Root-fixed vertical supine plug baseline relative to Milltina root
        public Vector3 plugBaseLocal;
        public Vector3 plugAxisLocal = Vector3.up;
        public Quaternion plugRotLocal = Quaternion.identity;
        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.017f;
        public float breastPushGain = 0.28f;
        public float breastSquishGain = 0.70f;

        // Supine partner torso underside support & GPU squish plane height relative to Milltina root Y
        public float supportSurfaceLocalY = 0.197f;
        public float undersideSquishStrength = 1.0f;
        public float undersideSquishMaxMeters = 0.062f;
        public float undersideSquishMarginMeters = 0.008f;
        public float undersideSquishSpreadBulge = 0.65f;
        public float undersideSquishShadeDepth = 0.26f;

        // Baked real-mesh 2D XZ supine partner heightfield (eliminates empty-air over-squishing!)
        public PartnerHeightMapAsset heightMapAsset;
        public float heightMapSoftnessMeters = 0.0015f;
        public float heightMapMaxSpreadMeters = 0.012f;
        public float heightMapSpreadGain = 0.28f;
        public float heightMapNormalBlend = 0.65f;
        public float heightMapShadeDepthMeters = 0.032f;

        // Per-motion cleavage-follow configuration (001_Grind = false, 002_Twist = true)
        public bool followCleavage;
        public float maxYawDeg = 42.0f;
        public float groinZOffsetMeters;
    }

    /// <summary>
    /// Runtime MonoBehaviour driver (DefaultExecutionOrder 11400: runs right after Animator,
    /// BEFORE VRMSpringBone &amp; SoftBodyBreastController [12000]) that applies 3-variant
    /// all-fours posture adaptation (Cow0 chest lower, PlusXL knee-back shift + chest adjust,
    /// Cow100 bit-identical no-op) AND drives the calibrated supine partner model, vertical plug,
    /// breast underside support surface, and GPU underside squish plane ONLY when enabled by
    /// an AllFours Animator state (PostureMode=2, MotionIndex=0..1).
    /// Also drives post-SoftBody root-fixed cleavage plug tracking (right after StepSoftBody [12000],
    /// BEFORE GPZOpenXRContactBridge [12600]).
    /// </summary>
    [DefaultExecutionOrder(11400)]
    public class AllFoursUpperBodyPostureController : MonoBehaviour
    {
        public static readonly HumanBodyBones[] PartnerBoneOrder = new[]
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

        public Animator animator;
        public SoftBodyBreastController softBody;
        public GPZOpenXRContactBridge gpz;

        [Tooltip("Activated automatically by SelfHandBreastStateBehaviour on PostureMode=2 (AllFours) states.")]
        public bool allFoursActive = false;

        [Tooltip("Variant-calibrated chest height offsets (meters).")]
        public float cow0ChestDeltaY = AllFoursUpperBodyPostureRig.DefaultCow0DeltaY;
        public float plusXlChestDeltaY = AllFoursUpperBodyPostureRig.DefaultPlusXlDeltaY;
        public float plusXlKneeBackShift = AllFoursUpperBodyPostureRig.DefaultPlusXlKneeBackShift;

        [Header("Supine Partner & Vertical Plug Runtime (PostureMode=2, MotionIndex=0..1)")]
        [Tooltip("Supine partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned in PlayMode when AllFours is active.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;
        [Tooltip("Toggle visual partner mesh visibility in PlayMode (first-person VR can toggle while keeping GPZ plug & underside squish active).")]
        public bool showPartnerMeshInPlayMode = true;
        public bool isCalibrated = false;
        public AllFoursPartnerCalibration[] calibrations = new AllFoursPartnerCalibration[6];

        public float LastAchievedChestDeltaY { get; private set; }
        public float LastMaxArmReachRatio { get; private set; }

        public int ActiveMotionIndex { get; private set; } = -1;
        public float ActiveSupineGroinZOffsetMeters { get; private set; }
        public bool SupinePlugFollowCleavage { get; private set; }
        public float SupinePlugMaxYawDeg { get; private set; } = 42.0f;
        public float LastLivePlugYawDeg { get; private set; }
        public bool HasActiveAllFoursStates => _activeStates.Count > 0;
        public bool HasRegisteredSupinePlug => _hasExplicitBaselinePlug;

        public Vector3 LastPartnerWorldPos { get; private set; }
        public Quaternion LastPartnerWorldRot { get; private set; } = Quaternion.identity;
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
            public readonly Dictionary<HumanBodyBones, Transform> partnerBones = new Dictionary<HumanBodyBones, Transform>(24);
            public Renderer[] partnerRenderers;
            public int lastAppliedRendererVis = -1;
            public GameObject plugRoot;
            public int lastAppliedEntryKey = -1;
            public AllFoursUpperBodyPostureController activeOwner;
            public readonly HashSet<AllFoursUpperBodyPostureController> owners = new HashSet<AllFoursUpperBodyPostureController>();
        }

        private static readonly Dictionary<int, SharedRuntimeRig> s_SharedRigs = new Dictionary<int, SharedRuntimeRig>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSharedRigsStatic()
        {
            s_SharedRigs.Clear();
        }

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);

        private bool _hasExplicitBaselinePlug;
        private Vector3 _baselinePlugBaseW;
        private Vector3 _baselinePlugAxisW = Vector3.up;
        private Quaternion _baselinePlugRotW = Quaternion.identity;
        private float _baselinePlugLenM = 0.135f;
        private float _baselinePlugRadM = 0.017f;
        private float _baselinePushGain = 0.28f;
        private float _baselineSquishGain = 0.70f;

        private Transform _autoCapturedPlugTransform;
        private Vector3 _autoCapturedBaseW;
        private Vector3 _autoCapturedAxisW = Vector3.up;
        private Quaternion _autoCapturedRotW = Quaternion.identity;
        private bool _wasFollowingCleavage;
        private float _postureBlendWeight;

        private bool _hasSavedGpzParams;
        private Transform _savedExternalPlugTransform;
        private bool _savedEnableSoftPlugTilt;
        private int _sharedRigScopeKey;
        private SharedRuntimeRig _boundSharedRig;

        private bool _hasBaselineRoot;
        private Vector3 _baselineRootLocalPos;
        private Quaternion _baselineRootLocalRot = Quaternion.identity;
        private bool _hasPersistedBlendBaseline;
        private Vector3 _persistedBlendBaselinePos;
        private Quaternion _persistedBlendBaselineRot = Quaternion.identity;
        private Vector3 _appliedAllFoursRootShiftLocal = Vector3.zero;
        private Vector3 _lastWrittenRootLocalPos;
        private Quaternion _lastWrittenRootLocalRot = Quaternion.identity;
        private bool _wasPoseBlendingLastFrame;
        private MotionTransitionPoseBlender _poseBlender;

        private bool _millHeadCached;
        private Transform _mChestT;
        private Transform _mNeckT;
        private Transform _mHeadT;
        private Quaternion _restChestRotLocal = Quaternion.identity;
        private Quaternion _restNeckRotLocal = Quaternion.identity;
        private Quaternion _restHeadRotLocal = Quaternion.identity;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearAllFoursStates();
            _postureBlendWeight = 0f;
        }

        private void OnDestroy()
        {
            ForceClearAllFoursStates();
            ReleaseSharedRigOwnership();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (gpz == null) gpz = GetComponentInChildren<GPZOpenXRContactBridge>(true);
            if (_poseBlender == null) _poseBlender = GetComponent<MotionTransitionPoseBlender>() ?? GetComponentInChildren<MotionTransitionPoseBlender>(true);
            if (animator != null && animator.isHuman && !_millHeadCached)
            {
                _mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                _mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                Quaternion invRootR = Quaternion.Inverse(transform.rotation);
                if (_mChestT != null) _restChestRotLocal = invRootR * _mChestT.rotation;
                if (_mNeckT != null) _restNeckRotLocal = invRootR * _mNeckT.rotation;
                if (_mHeadT != null) _restHeadRotLocal = invRootR * _mHeadT.rotation;
                _millHeadCached = _mHeadT != null;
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

        public void SetAllFoursActive(bool active)
        {
            allFoursActive = active;
            if (!active)
            {
                ActiveMotionIndex = -1;
                LastAchievedChestDeltaY = 0f;
                LastMaxArmReachRatio = 0f;
                LastLivePlugYawDeg = 0f;
                _autoCapturedPlugTransform = null;
                _wasFollowingCleavage = false;
                DeactivatePartnerAndRestoreGpz();
            }
        }

        /// <summary>
        /// Registers an entering AllFours state as the newest active owner so an outgoing AllFours state's
        /// crossfade OnStateUpdate / OnStateExit never clears active AllFours plug/support/squish settings.
        /// </summary>
        public void RegisterAllFoursStateEnter(
            SelfHandBreastStateBehaviour state,
            float groinZOffsetMeters,
            bool plugFollowCleavage,
            float plugMaxYawDeg,
            int motionIndex = -1)
        {
            if (state != null)
            {
                if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                    _activeStates.Clear();
                else
                    _activeStates.Remove(state);
                _activeStates.Add(state);
            }
            int resolvedMotion = motionIndex >= 0 ? Mathf.Clamp(motionIndex, 0, 1) : (plugFollowCleavage ? 1 : 0);
            ActiveMotionIndex = resolvedMotion;
            ApplyActiveStateParameters(groinZOffsetMeters, plugFollowCleavage, plugMaxYawDeg);
            SetAllFoursActive(true);
        }

        /// <summary>
        /// Synchronizes per-state AllFours parameters from the active (most recently entered) AllFours state.
        /// </summary>
        public void SyncAllFoursStateUpdate(
            SelfHandBreastStateBehaviour state,
            float groinZOffsetMeters,
            bool plugFollowCleavage,
            float plugMaxYawDeg,
            int motionIndex = -1)
        {
            if (state != null)
            {
                if (_activeStates.Count == 0)
                {
                    _activeStates.Add(state);
                }
                else if (_activeStates[_activeStates.Count - 1] != state)
                {
                    // Outgoing state during crossfade: do not overwrite the incoming state's parameters.
                    return;
                }
            }
            int resolvedMotion = motionIndex >= 0 ? Mathf.Clamp(motionIndex, 0, 1) : (plugFollowCleavage ? 1 : 0);
            ActiveMotionIndex = resolvedMotion;
            ApplyActiveStateParameters(groinZOffsetMeters, plugFollowCleavage, plugMaxYawDeg);
            SetAllFoursActive(true);
        }

        /// <summary>
        /// Unregisters an exiting AllFours state. Returns true ONLY when this was the last active AllFours
        /// state (meaning the Animator has genuinely transitioned out of AllFours into Kneel/Seiza/etc.).
        /// </summary>
        public bool UnregisterAllFoursStateExit(SelfHandBreastStateBehaviour state)
        {
            if (state != null)
            {
                _activeStates.Remove(state);
            }
            if (_activeStates.Count > 0)
            {
                return false;
            }

            ActiveSupineGroinZOffsetMeters = 0f;
            SupinePlugFollowCleavage = false;
            SetAllFoursActive(false);
            return true;
        }

        /// <summary>
        /// Clears any stale state registrations (e.g. after Animator.Rebind() jumping directly to a non-AllFours state).
        /// </summary>
        public void ForceClearAllFoursStates()
        {
            _activeStates.Clear();
            ActiveSupineGroinZOffsetMeters = 0f;
            SupinePlugFollowCleavage = false;
            SetAllFoursActive(false);
        }

        /// <summary>
        /// Registers an explicit supine vertical plug baseline pose for runtime cleavage-follow tracking.
        /// </summary>
        public void RegisterSupinePlugBaseline(
            Vector3 plugBaseWorld,
            Vector3 baseAxisWorld,
            Quaternion baseRotationWorld,
            float plugLengthMeters = 0.135f,
            float plugRadiusMeters = 0.017f,
            float breastPushGain = 0.28f,
            float breastSquishGain = 0.70f)
        {
            _hasExplicitBaselinePlug = true;
            _baselinePlugBaseW = plugBaseWorld;
            _baselinePlugAxisW = baseAxisWorld.sqrMagnitude > 1e-8f ? baseAxisWorld.normalized : Vector3.up;
            _baselinePlugRotW = baseRotationWorld;
            _baselinePlugLenM = Mathf.Max(0.06f, plugLengthMeters);
            _baselinePlugRadM = Mathf.Clamp(plugRadiusMeters, 0.005f, 0.050f);
            _baselinePushGain = Mathf.Clamp(breastPushGain, 0f, 1.5f);
            _baselineSquishGain = Mathf.Clamp(breastSquishGain, 0f, 1.5f);
        }

        public void ClearRegisteredSupinePlug()
        {
            _hasExplicitBaselinePlug = false;
            _autoCapturedPlugTransform = null;
            _wasFollowingCleavage = false;
            LastLivePlugYawDeg = 0f;
        }

        private void DeactivatePartnerAndRestoreGpz()
        {
            if (softBody == null || gpz == null) CacheReferences();

            if (softBody != null)
            {
                softBody.ClearExternalPlugCapsule();
                softBody.ClearExternalSupportSurface();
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
                    {
                        gpz.worldPlugTransform = _savedExternalPlugTransform;
                    }
                    gpz.enableSoftPlugTilt = _savedEnableSoftPlugTilt;
                    _hasSavedGpzParams = false;
                }
            }

            ClearRegisteredSupinePlug();
            ActiveHeightMapSquish = false;

            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this)
            {
                _boundSharedRig.activeOwner = null;
                if (_boundSharedRig.partnerInstance != null) _boundSharedRig.partnerInstance.SetActive(false);
                if (_boundSharedRig.plugRoot != null) _boundSharedRig.plugRoot.SetActive(false);
            }

            if (_hasBaselineRoot)
            {
                // Preserve clean baseline across same-frame Animator.Play() OnStateExit -> OnStateEnter during pose blend,
                // and ALWAYS restore Milltina's root back to _baselineRootLocalPos so mid-blend offsets never accumulate!
                if (_poseBlender != null && _poseBlender.IsBlending)
                {
                    _persistedBlendBaselinePos = _baselineRootLocalPos;
                    _persistedBlendBaselineRot = _baselineRootLocalRot;
                    _hasPersistedBlendBaseline = true;
                }
                else
                {
                    _hasPersistedBlendBaseline = false;
                }

                transform.localPosition = _baselineRootLocalPos;
                _appliedAllFoursRootShiftLocal = Vector3.zero;
            }
            _hasBaselineRoot = false;
            _wasPoseBlendingLastFrame = false;
        }

        private void ApplyActiveStateParameters(float groinZOffsetMeters, bool plugFollowCleavage, float plugMaxYawDeg)
        {
            ActiveSupineGroinZOffsetMeters = groinZOffsetMeters;
            bool prevFollow = SupinePlugFollowCleavage;
            SupinePlugFollowCleavage = plugFollowCleavage;
            SupinePlugMaxYawDeg = Mathf.Clamp(plugMaxYawDeg, 0f, 55f);

            if (prevFollow && !plugFollowCleavage)
            {
                RestoreBaselinePlugPoseIfNeeded();
            }
        }

        private void RestoreBaselinePlugPoseIfNeeded()
        {
            if (!_wasFollowingCleavage) return;
            _wasFollowingCleavage = false;
            LastLivePlugYawDeg = 0f;

            if (softBody == null || gpz == null) CacheReferences();
            Transform plugTf = (gpz != null && gpz.worldPlugTransform != null && gpz.worldPlugTransform.gameObject.activeInHierarchy)
                ? gpz.worldPlugTransform
                : null;

            if (_hasExplicitBaselinePlug)
            {
                if (plugTf != null) plugTf.rotation = _baselinePlugRotW;
                Vector3 baseTipW = _baselinePlugBaseW + _baselinePlugAxisW * _baselinePlugLenM;
                LastPlugBaseWorld = _baselinePlugBaseW;
                LastPlugAxisWorld = _baselinePlugAxisW;
                LastPlugTipWorld = baseTipW;
                if (softBody != null)
                {
                    softBody.SetExternalPlugCapsule(_baselinePlugBaseW, baseTipW, _baselinePlugRadM, _baselinePushGain, _baselineSquishGain);
                }
            }
            else if (_autoCapturedPlugTransform != null && plugTf == _autoCapturedPlugTransform)
            {
                plugTf.rotation = _autoCapturedRotW;
                if (softBody != null && gpz != null)
                {
                    float len = Mathf.Max(0.06f, gpz.plugLengthMeters);
                    float rad = Mathf.Clamp(gpz.plugRadiusMeters, 0.005f, 0.050f);
                    softBody.SetExternalPlugCapsule(_autoCapturedBaseW, _autoCapturedBaseW + _autoCapturedAxisW * len, rad, 0.28f, 0.70f);
                }
            }
            _autoCapturedPlugTransform = null;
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

        private AllFoursPartnerCalibration FindCalibration(int variantIndex, int motionIndex)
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

        private void LateUpdate()
        {
            StepAllFoursPosture();
        }

        public void StepAllFoursPosture()
        {
            if (!enabled) return;
            float targetW = allFoursActive ? 1f : 0f;
            if (!Application.isPlaying)
                _postureBlendWeight = targetW;
            else
                _postureBlendWeight = Mathf.MoveTowards(_postureBlendWeight, targetW, Time.deltaTime * 5.0f);

            if (_postureBlendWeight <= 1e-5f)
            {
                if (!allFoursActive)
                {
                    LastAchievedChestDeltaY = 0f;
                    LastMaxArmReachRatio = 0f;
                }
                return;
            }
            if (animator == null || softBody == null) CacheReferences();
            if (animator == null || !animator.isHuman || softBody == null) return;

            if (allFoursActive && isCalibrated)
            {
                StepAllFoursPartnerAndPlug();
            }

            float deltaY = AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(softBody, cow0ChestDeltaY, plusXlChestDeltaY) * _postureBlendWeight;
            float kneeBack = AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(softBody, plusXlKneeBackShift) * _postureBlendWeight;
            if (Mathf.Abs(deltaY) >= 1e-5f || Mathf.Abs(kneeBack) >= 1e-5f)
            {
                AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(
                    animator, deltaY, out float achieved, out float reach, kneeBackShiftMeters: kneeBack);
                LastAchievedChestDeltaY = achieved;
                LastMaxArmReachRatio = reach;
            }

            if (allFoursActive)
            {
                ApplyAllFoursHeadGaze();
            }
        }

        private void ApplyAllFoursHeadGaze()
        {
            if (!lookAtCamera || _mHeadT == null) return;

            Vector3 baseOrigW = transform.position;
            Quaternion baseRotW = transform.rotation;
            Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

            Vector3 fallbackEyeW = baseOrigW + baseRotW * new Vector3(0f, 0.22f, 0.62f);
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this && _boundSharedRig.partnerInstance != null)
            {
                if (_boundSharedRig.partnerBones.TryGetValue(HumanBodyBones.Head, out Transform pHead) && pHead != null)
                    fallbackEyeW = pHead.position + pHead.up * 0.085f + pHead.forward * 0.095f;
                else if (_boundSharedRig.partnerBones.TryGetValue(HumanBodyBones.Neck, out Transform pNeck) && pNeck != null)
                    fallbackEyeW = pNeck.position + pNeck.up * 0.145f + pNeck.forward * 0.085f;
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
            float clampedPitch = Mathf.Clamp(rawPitchDeg, -58f, 55f);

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

        /// <summary>
        /// Spawns/updates the shared supine partner rig, root-fixed vertical plug baseline,
        /// breast underside support surface, and GPZ underside squish plane relative to Milltina's live root transform.
        /// </summary>
        public void StepAllFoursPartnerAndPlug()
        {
            if (!enabled || !allFoursActive || !isCalibrated) return;
            if (softBody == null || gpz == null) CacheReferences();

            int vIdx = ResolveVariantIndex();
            int mIdx = ActiveMotionIndex >= 0 ? Mathf.Clamp(ActiveMotionIndex, 0, 1) : (SupinePlugFollowCleavage ? 1 : 0);
            var cal = FindCalibration(vIdx, mIdx);
            if (cal == null) return;

            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            // Keep the AllFours supine partner 100% stationary at Motion 0's calibrated position across
            // AllFours M1 <-> M2 transitions: shift ONLY Milltina's root by -(cal - refCal) every frame
            // so MotionTransitionPoseBlender (Order 12550) smoothly blends Milltina while the partner
            // stays mathematically immovable (0.000mm drift). Still tracks intentional external root moves
            // (e.g. bed/scene placement) whenever pose blending is NOT active.
            AllFoursPartnerCalibration refCal = FindCalibration(vIdx, 0) ?? cal;
            Vector3 partnerDeltaLocal = cal.partnerRootLocalPos - refCal.partnerRootLocalPos;

            if (_poseBlender == null)
                _poseBlender = GetComponent<MotionTransitionPoseBlender>() ?? GetComponentInChildren<MotionTransitionPoseBlender>(true);
            bool isPoseBlending = _poseBlender != null && _poseBlender.IsBlending;

            Transform parentT = transform.parent;
            bool externalRootMoved = _hasBaselineRoot && !isPoseBlending && !_wasPoseBlendingLastFrame &&
                ((transform.localPosition - _lastWrittenRootLocalPos).sqrMagnitude > 1e-8f ||
                 Quaternion.Angle(transform.localRotation, _lastWrittenRootLocalRot) > 1e-3f);

            if (!_hasBaselineRoot)
            {
                if ((isPoseBlending || _wasPoseBlendingLastFrame) && _hasPersistedBlendBaseline)
                {
                    _baselineRootLocalPos = _persistedBlendBaselinePos;
                    _baselineRootLocalRot = _persistedBlendBaselineRot;
                }
                else
                {
                    Vector3 currentBaseOrigW = transform.position + transform.rotation * partnerDeltaLocal;
                    _baselineRootLocalPos = parentT != null ? parentT.InverseTransformPoint(currentBaseOrigW) : currentBaseOrigW;
                    _baselineRootLocalRot = transform.localRotation;
                }
                _hasBaselineRoot = true;
            }
            else if (externalRootMoved)
            {
                Vector3 currentBaseOrigW = transform.position + transform.rotation * partnerDeltaLocal;
                _baselineRootLocalPos = parentT != null ? parentT.InverseTransformPoint(currentBaseOrigW) : currentBaseOrigW;
                _baselineRootLocalRot = transform.localRotation;
            }
            if (!isPoseBlending)
                _hasPersistedBlendBaseline = false;
            _wasPoseBlendingLastFrame = isPoseBlending;

            Vector3 baselineOrigW = parentT != null ? parentT.TransformPoint(_baselineRootLocalPos) : _baselineRootLocalPos;
            Quaternion baselineRotW = parentT != null ? parentT.rotation * _baselineRootLocalRot : _baselineRootLocalRot;

            Vector3 targetOrigW = baselineOrigW - baselineRotW * partnerDeltaLocal;
            Vector3 targetRootLocalPos = parentT != null ? parentT.InverseTransformPoint(targetOrigW) : targetOrigW;

            transform.localPosition = targetRootLocalPos;
            _appliedAllFoursRootShiftLocal = targetRootLocalPos - _baselineRootLocalPos;
            _lastWrittenRootLocalPos = targetRootLocalPos;
            _lastWrittenRootLocalRot = transform.localRotation;

            Vector3 baseOrigW = targetOrigW;
            Quaternion baseRotW = baselineRotW;

            // 1) Update runtime vertical plug root & baseline
            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("AllFoursSupinePlugRoot_Runtime");
                if (Application.isPlaying) rig.plugRoot.hideFlags = HideFlags.DontSave;
            }
            if (!rig.plugRoot.activeSelf) rig.plugRoot.SetActive(true);

            Vector3 plugBaseW = baseOrigW + baseRotW * cal.plugBaseLocal;
            Vector3 plugAxisW = (baseRotW * cal.plugAxisLocal).normalized;
            Quaternion plugRotW = baseRotW * cal.plugRotLocal;
            Vector3 plugTipW = plugBaseW + plugAxisW * cal.plugLengthMeters;
            float supportSurfaceW = baseOrigW.y + cal.supportSurfaceLocalY;

            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, plugRotW);
            LastPlugBaseWorld = plugBaseW;
            LastPlugAxisWorld = plugAxisW;
            LastPlugTipWorld = plugTipW;
            LastSupportSurfaceWorldY = supportSurfaceW;

            RegisterSupinePlugBaseline(
                plugBaseW, plugAxisW, plugRotW,
                cal.plugLengthMeters, cal.plugRadiusMeters,
                cal.breastPushGain, cal.breastSquishGain);

            if (softBody != null)
            {
                softBody.SetExternalPlugCapsule(
                    plugBaseW, plugTipW, cal.plugRadiusMeters, cal.breastPushGain, cal.breastSquishGain);
                softBody.SetExternalSupportSurface(supportSurfaceW, 0.14f, 0.35f);
            }

            if (gpz != null)
            {
                if (!_hasSavedGpzParams)
                {
                    if (gpz.worldPlugTransform != rig.plugRoot.transform)
                        _savedExternalPlugTransform = gpz.worldPlugTransform;
                    _savedEnableSoftPlugTilt = gpz.enableSoftPlugTilt;
                    _hasSavedGpzParams = true;
                }
                gpz.activeSocketMode = CleavageSocketMode.Vertical;
                gpz.worldPlugTransform = rig.plugRoot.transform;
                gpz.enableSoftPlugTilt = false;
                gpz.enableCleavageDent = true;
                gpz.enableRodShadow = true;

                AllFoursPartnerCalibration hmCal = (refCal.heightMapAsset != null && refCal.heightMapAsset.IsValid)
                    ? refCal
                    : ((cal.heightMapAsset != null && cal.heightMapAsset.IsValid) ? cal : null);
                if (hmCal != null)
                {
                    Matrix4x4 baseL2W = Matrix4x4.TRS(baselineOrigW, baselineRotW, Vector3.one);
                    Matrix4x4 baseW2L = baseL2W.inverse;
                    gpz.SetExternalUndersideSquishPlane(false);
                    gpz.SetExternalHeightMapSquish(
                        hmCal.heightMapAsset,
                        baseW2L,
                        baseL2W,
                        0,
                        0,
                        0f,
                        hmCal.heightMapSoftnessMeters,
                        hmCal.heightMapMaxSpreadMeters,
                        hmCal.heightMapSpreadGain,
                        hmCal.heightMapNormalBlend,
                        hmCal.heightMapShadeDepthMeters,
                        overrideHandSquish: false);
                    ActiveHeightMapSquish = true;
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
                    ActiveHeightMapSquish = false;
                }
            }

            // 2) Spawn & pose shared supine partner rig (keep GameObject active for eye POV/bone tracking; toggle renderers via showPartnerMeshInPlayMode)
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
                rig.partnerInstance.name = "AllFoursSupinePartner_Runtime";
                if (Application.isPlaying) rig.partnerInstance.hideFlags = HideFlags.DontSave;
                rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
                rig.lastAppliedRendererVis = -1;
                rig.partnerAnimator = rig.partnerInstance.GetComponentInChildren<Animator>(true);
                rig.partnerBones.Clear();
                if (rig.partnerAnimator != null)
                {
                    rig.partnerAnimator.enabled = false;
                    for (int i = 0; i < PartnerBoneOrder.Length; i++)
                    {
                        Transform bt = rig.partnerAnimator.GetBoneTransform(PartnerBoneOrder[i]);
                        if (bt != null) rig.partnerBones[PartnerBoneOrder[i]] = bt;
                    }
                }
                var smrs = rig.partnerInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null) smrs[i].quality = SkinQuality.Bone4;
                }
                rig.lastAppliedEntryKey = -1;
            }

            if (!rig.partnerInstance.activeSelf) rig.partnerInstance.SetActive(true);
            SyncPartnerRenderersVisible(rig, showPartnerMeshInPlayMode);

            // Always anchor the supine partner to the fixed Motion 0 baseline (refCal) so the partner
            // never translates, rotates, scales, or shifts limbs during AllFours M1 <-> M2 transitions.
            Vector3 partnerPosW = baselineOrigW + baselineRotW * refCal.partnerRootLocalPos;
            Quaternion partnerRotW = baselineRotW * refCal.partnerRootLocalRot;
            rig.partnerInstance.transform.SetPositionAndRotation(partnerPosW, partnerRotW);
            rig.partnerInstance.transform.localScale = refCal.partnerRootLocalScale;
            LastPartnerWorldPos = partnerPosW;
            LastPartnerWorldRot = partnerRotW;

            int entryKey = vIdx * 2;
            if (rig.lastAppliedEntryKey != entryKey && refCal.bonePoses != null)
            {
                for (int i = 0; i < refCal.bonePoses.Length; i++)
                {
                    if (rig.partnerBones.TryGetValue(refCal.bonePoses[i].bone, out Transform bt) && bt != null)
                    {
                        bt.localRotation = refCal.bonePoses[i].localRotation;
                    }
                }
                rig.lastAppliedEntryKey = entryKey;
            }
        }

        /// <summary>
        /// Post-SoftBody hook invoked right after SoftBodyBreastController.StepSoftBody (Order 12000)
        /// and BEFORE GPZOpenXRContactBridge.LateUpdate (Order 12600).
        /// Updates the root-fixed supine vertical plug rotation and external plug capsule to track live breast cleavage.
        /// Safely no-ops when no baseline plug or runtime worldPlugTransform is present.
        /// </summary>
        public void StepPostSoftBodyPlugTracking()
        {
            if (!enabled || !allFoursActive) return;
            if (softBody == null || gpz == null) CacheReferences();
            if (softBody == null) return;

            if (!SupinePlugFollowCleavage)
            {
                RestoreBaselinePlugPoseIfNeeded();
                return;
            }

            Transform plugTf = (gpz != null && gpz.worldPlugTransform != null && gpz.worldPlugTransform.gameObject.activeInHierarchy)
                ? gpz.worldPlugTransform
                : null;

            Vector3 basePosW;
            Vector3 baseAxisW;
            Quaternion baseRotW;
            float plugLenM;
            float plugRadM;
            float pushGain;
            float squishGain;

            if (_hasExplicitBaselinePlug)
            {
                basePosW = _baselinePlugBaseW;
                baseAxisW = _baselinePlugAxisW;
                baseRotW = _baselinePlugRotW;
                plugLenM = _baselinePlugLenM;
                plugRadM = _baselinePlugRadM;
                pushGain = _baselinePushGain;
                squishGain = _baselineSquishGain;
            }
            else if (Application.isPlaying && plugTf != null)
            {
                if (_autoCapturedPlugTransform != plugTf)
                {
                    _autoCapturedPlugTransform = plugTf;
                    _autoCapturedBaseW = plugTf.position;
                    _autoCapturedAxisW = plugTf.forward.sqrMagnitude > 1e-8f ? plugTf.forward.normalized : Vector3.up;
                    _autoCapturedRotW = plugTf.rotation;
                }
                basePosW = _autoCapturedBaseW;
                baseAxisW = _autoCapturedAxisW;
                baseRotW = _autoCapturedRotW;
                plugLenM = gpz != null ? Mathf.Max(0.06f, gpz.plugLengthMeters) : 0.135f;
                plugRadM = gpz != null ? Mathf.Clamp(gpz.plugRadiusMeters, 0.005f, 0.050f) : 0.017f;
                pushGain = 0.28f;
                squishGain = 0.70f;
            }
            else
            {
                // No registered baseline plug (and no active PlayMode worldPlugTransform): safe no-op.
                return;
            }

            SupinePlugCleavageTracker.SolveRootFixedFollowPose(
                basePosW, baseAxisW, baseRotW, plugLenM, softBody, SupinePlugMaxYawDeg,
                out Vector3 liveAxisW, out Vector3 liveTipW, out Quaternion liveRotW, out float liveYawDeg);

            if (plugTf != null)
            {
                plugTf.rotation = liveRotW;
            }
            softBody.SetExternalPlugCapsule(basePosW, liveTipW, plugRadM, pushGain, squishGain);
            LastPlugBaseWorld = basePosW;
            LastPlugAxisWorld = liveAxisW;
            LastPlugTipWorld = liveTipW;
            LastLivePlugYawDeg = liveYawDeg;
            _wasFollowingCleavage = true;
        }
    }
}
