using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    [Serializable]
    public struct PartnerBonePose
    {
        public HumanBodyBones bone;
        public Quaternion localRotation;
    }

    [Serializable]
    public class SeizaVariantPartnerCalibration
    {
        public string variantName;
        public float partnerRefShiftZMeters;
        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;
        public Vector3 partnerHipsLocalPos;
        public PartnerBonePose[] bonePoses = Array.Empty<PartnerBonePose>();

        public Vector3 unifiedPlugBaseLocal;
        public Vector3 unifiedPlugAxisLocal = Vector3.up;
        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.017f;
        public float legSpreadDeg;
        public float kneeFlexDeg;
        public float kneeRollDeg;

        // Baked exact 2D XZ heightfield of the posed supine partner's real skinned mesh surface
        // (abdomen / pelvis / chest / thighs) in Milltina baseline local space.
        // Replaces the legacy flat horizontal plane so breasts conform strictly to actual partner
        // anatomy (<0.5mm accuracy) and NEVER flatten over empty air space.
        public PartnerHeightMapAsset heightMapAsset;
        public float heightMapSoftnessMeters = 0.002f;
        public float heightMapMaxSpreadMeters = 0.012f;
        public float heightMapSpreadGain = 0.28f;
        public float heightMapNormalBlend = 0.65f;
        public float heightMapShadeDepthMeters = 0.032f;
    }

    [Serializable]
    public class SeizaMotionVariantEntry
    {
        public int variantIndex;
        public int motionIndex;
        public string motionName;

        // Unified fixed-partner compensation: shifts Milltina along baseline local Z by -(shiftZ - partnerRefShiftZ)
        // so the supine partner & plug base world coordinates stay 100% stationary across 03-0..03-6!
        public float milltinaRootShiftZMeters;

        // Variant-specific spine/thoracic delta relative to the Cow100 baseline baked into PZ1_Seiza_001..007.anim
        public float deltaLumbarFlexDeg;
        public float deltaThoracicFlexDeg;

        // SoftBody forward stretch / slide / droop & cleavage gather overrides
        public float breastForwardStretch;
        public float breastForwardSlideMeters;
        public float breastDroopPitchDeg;
        public float foreAftBreastSlideMeters;

        public float breastInwardGatherMeters;
        public float breastInwardYawDeg;
        public float breastMinSepScale = 1.0f;
        public float breastLateralSqueeze;

        // Hand / Finger / Arm-hug / Lateral-squeeze parameters
        public bool conformFingersToBreast = true;
        public float fingerClearMeters = 0.0005f;
        public float fingerWristFlexDeg = -10.0f;
        public float handSocketAzimuthDeg = 58.0f;
        public float handSocketElevationDeg = -32.0f;
        public float solvedElbowPoleDeg;

        public bool isForearmCradleHug;
        public float forearmCradleMinYWorld = -1.0f;
        public float forearmCradleLiftMeters;
        public float forearmVerticalPumpMeters;
        public float forearmBreastPressMeters;

        public bool isLateralArmSqueeze;
        public float lateralSqueezeExtraPressMeters;

        // Alternating clip (03-4) pre-seeded neutral self-grab palm anchors in Chest space
        public bool isAlternatingLR;
        public Vector3 altMeanPalmChestL;
        public Vector3 altMeanPalmChestR;

        // GPZ dent & partner underside support plane
        public float dentRadiusMeters = 0.0185f;
        public float dentDepthMeters = 0.0080f;
        public float supportPlaneYMeters = -1.0f;
        public bool overrideHandSquishWithPartner;

        // Per-motion partner leg-only poses (pelvis, torso & unified PlugBase stay 100% stationary across 03-0..03-6!)
        public PartnerBonePose[] legBonePoses = Array.Empty<PartnerBonePose>();

        // 25-sample periodic normalized-time waveforms (index 0 == index 24 -> C0 periodic across loop wrap at any MotionSpeed)
        public float[] foreAftWaveCurve25 = Array.Empty<float>();
        public float[] upwardPumpCurve25 = Array.Empty<float>();
    }

    public struct LapPartnerCapsule
    {
        public Vector3 a;
        public Vector3 b;
        public float radiusA;
        public float radiusB;
    }

    /// <summary>
    /// Runtime pre-SoftBody controller (DefaultExecutionOrder 11420: runs after Animator, BEFORE
    /// SelfHandBreastRigController [11500], SoftBodyBreastController [12000], and GPZOpenXRContactBridge [12600])
    /// driving PostureMode=1 (Scene_Lap / 膝上カテゴリ) Motions 03-0..03-6:
    ///   - Keeps the supine partner & plug root at a single unified world coordinate per body variant across 03-0..03-6
    ///   - Applies Milltina's per-motion root Z offset (-ShiftZ) and per-variant lumbar/thoracic flex delta
    ///   - Pushes approved 3-variant SoftBody/HandIK/GPZ overrides and cleans up 100% on exit so all other 14 states stay bit-identical.
    /// </summary>
    [DefaultExecutionOrder(11420)]
    public class SeizaSupinePartnerController : MonoBehaviour
    {
        public Animator animator;
        public SoftBodyBreastController softBody;
        public SelfHandBreastRigController handRig;
        public GPZOpenXRContactBridge gpz;

        [Tooltip("Supine partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned in PlayMode when 03-0..03-6 is active.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;
        [Tooltip("In PlayMode, toggle visual partner mesh visibility (first-person VR mode can set false while keeping unified GPZ plug dent active).")]
        public bool showPartnerMeshInPlayMode = true;
        [Tooltip("When true, locks the supine partner's leg poses across Lap motions 1..7 (mIdx 0..6) to Motion 1 (mIdx 0) while Motion 8 uses ForearmLegGrab.")]
        public bool lockPartnerLegsToMotion1 = true;
        [Tooltip("PlayMode root Z shift blend duration in seconds (matches Animator 0.25s crossfade; EditMode/batch stays immediate).")]
        public float rootShiftBlendDuration = 0.25f;

        public bool isCalibrated = false;
        public SeizaVariantPartnerCalibration[] variantPartnerCalibrations = new SeizaVariantPartnerCalibration[3];
        public SeizaMotionVariantEntry[] motionEntries = new SeizaMotionVariantEntry[21];

        public bool SeizaPartnerActive { get; private set; }
        [NonSerialized] public bool forceSpawnPartnerInEditMode;
        public int ActiveMotionIndex { get; private set; } = -1;
        public GameObject ActivePartnerInstance => (_boundSharedRig != null && _boundSharedRig.activeOwner == this) ? _boundSharedRig.partnerInstance : null;
        public float LastAppliedRootShiftZMeters { get; private set; }
        public Vector3 LastUnifiedPlugBaseWorld { get; private set; }
        public Vector3 LastUnifiedPlugAxisWorld { get; private set; } = Vector3.up;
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
            public Transform partnerHips;
            public readonly Dictionary<HumanBodyBones, Transform> partnerBones = new Dictionary<HumanBodyBones, Transform>(24);
            public Renderer[] partnerRenderers;
            public int lastAppliedRendererVis = -1;
            public GameObject plugRoot;
            public int lastAppliedVariant = -1;
            public int lastAppliedLegMotion = -1;
            public SeizaSupinePartnerController activeOwner;
            public readonly HashSet<SeizaSupinePartnerController> owners = new HashSet<SeizaSupinePartnerController>();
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

        private float _currentAppliedRootShiftZMeters;
        private float _rootShiftBlendStartZ;
        private float _rootShiftBlendTargetZ;
        private float _rootShiftBlendElapsed;
        private bool _isRootShiftBlending;

        private bool _hasSavedRigDefaults;
        private float _savedSocketAzimuthDeg = 58.0f;
        private float _savedSocketElevationDeg = -32.0f;
        private Transform _savedExternalPlugTransform;

        private int _sharedRigScopeKey;
        private SharedRuntimeRig _boundSharedRig;
        private Dictionary<HumanBodyBones, Transform> _externalPartnerBonesForBatch;
        private readonly LapPartnerCapsule[] _cachedLapPartnerCapsules = new LapPartnerCapsule[8];
        public bool ActiveHeightMapSquish { get; private set; }
        private int _lastPreseededAltKey = -1;
        private int _lastForearmCradleSeedVariant = -1;
        private float _lastForearmCradleSeedBaselineY = float.NaN;

        private Transform _spineT;
        private Transform _chestT;
        private Transform _upperChestT;
        private Transform _neckT;
        private Transform _headT;
        private Transform _lLowerLegT;
        private Transform _rLowerLegT;
        private Transform _lFootT;
        private Transform _rFootT;
        private Transform _lToesT;
        private Transform _rToesT;
        private Quaternion _restChestRotLocal = Quaternion.identity;
        private Quaternion _restNeckRotLocal = Quaternion.identity;
        private Quaternion _restHeadRotLocal = Quaternion.identity;
        private Vector3 _shinFrontLocalL = Vector3.forward;
        private Vector3 _shinFrontLocalR = Vector3.forward;
        private Quaternion _invRestFootL = Quaternion.identity;
        private Quaternion _invRestFootR = Quaternion.identity;
        private Quaternion _restLocalToesL = Quaternion.identity;
        private Quaternion _restLocalToesR = Quaternion.identity;
        private bool _footRestCached;
        private bool _bonesCached;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearSeizaStates(true);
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

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (handRig == null) handRig = GetComponent<SelfHandBreastRigController>() ?? GetComponentInChildren<SelfHandBreastRigController>(true);
            if (gpz == null) gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);

            if (animator != null && animator.isHuman && !_bonesCached)
            {
                _spineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                _chestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _upperChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                _neckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                _headT = animator.GetBoneTransform(HumanBodyBones.Head);
                _lLowerLegT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                _rLowerLegT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                _lFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                _rFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                _lToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                _rToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);
                Quaternion invRootR = Quaternion.Inverse(transform.rotation);
                if (_chestT != null) _restChestRotLocal = invRootR * _chestT.rotation;
                if (_neckT != null) _restNeckRotLocal = invRootR * _neckT.rotation;
                if (_headT != null) _restHeadRotLocal = invRootR * _headT.rotation;
                CacheFootRestPoseIfUpright();
                _bonesCached = _chestT != null;
            }
            else if (animator != null && animator.isHuman && !_footRestCached)
            {
                CacheFootRestPoseIfUpright();
            }
        }

        private void CacheFootRestPoseIfUpright()
        {
            if (_lLowerLegT == null || _lFootT == null || _rLowerLegT == null || _rFootT == null)
                return;

            Vector3 llDownL = (_lFootT.position - _lLowerLegT.position).normalized;
            Vector3 llDownR = (_rFootT.position - _rLowerLegT.position).normalized;
            Vector3 footFwdL = _lToesT != null ? (_lToesT.position - _lFootT.position).normalized : transform.forward;
            Vector3 footFwdR = _rToesT != null ? (_rToesT.position - _rFootT.position).normalized : transform.forward;

            // Only capture rest axis inverses when character is in upright bind/T-pose (never from an already-twisted clip!)
            if (Vector3.Dot(llDownL, -transform.up) < 0.7f || Vector3.Dot(footFwdL, transform.forward) < 0.2f)
                return;

            Vector3 shinFwdW_L = Vector3.Cross(llDownL, transform.right);
            Vector3 shinFwdW_R = Vector3.Cross(llDownR, transform.right);
            if (shinFwdW_L.sqrMagnitude < 1e-6f) shinFwdW_L = transform.forward;
            if (shinFwdW_R.sqrMagnitude < 1e-6f) shinFwdW_R = transform.forward;

            _shinFrontLocalL = _lLowerLegT.InverseTransformDirection(shinFwdW_L.normalized).normalized;
            _shinFrontLocalR = _rLowerLegT.InverseTransformDirection(shinFwdW_R.normalized).normalized;
            _invRestFootL = ComputeAxisInverse(_lFootT.rotation, footFwdL, Vector3.Cross(footFwdL, transform.right));
            _invRestFootR = ComputeAxisInverse(_rFootT.rotation, footFwdR, Vector3.Cross(footFwdR, transform.right));
            if (_lToesT != null) _restLocalToesL = Quaternion.Inverse(_lFootT.rotation) * _lToesT.rotation;
            if (_rToesT != null) _restLocalToesR = Quaternion.Inverse(_rFootT.rotation) * _rToesT.rotation;
            _footRestCached = true;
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
            if (softBody.rigTuning.collisionRadius > 0.075f) return 2; // PlusXL (0.082m)
            if (softBody.rigTuning.breastsCowWeight < 50f) return 1;   // Cow0 (0)
            return 0;                                                  // Cow100 (100)
        }

        public SeizaMotionVariantEntry GetEntry(int variantIndex, int motionIndex)
        {
            if (motionEntries == null || variantIndex < 0 || variantIndex > 2 || motionIndex < 0 || motionIndex > 6)
                return null;
            int idx = variantIndex * 7 + motionIndex;
            return (idx >= 0 && idx < motionEntries.Length) ? motionEntries[idx] : null;
        }

        public SeizaVariantPartnerCalibration GetPartnerCalibration(int variantIndex)
        {
            if (variantPartnerCalibrations == null || variantIndex < 0 || variantIndex >= variantPartnerCalibrations.Length)
                return null;
            return variantPartnerCalibrations[variantIndex];
        }

        public bool GetUnifiedPlugWorldPose(int variantIndex, out Vector3 plugBaseWorld, out Vector3 plugTipWorld, out Vector3 plugAxisWorld)
        {
            GetBaselineWorldPose(out Vector3 baselineOriginW, out Quaternion baselineRotW);
            var cal = GetPartnerCalibration(variantIndex);
            if (cal == null || !isCalibrated)
            {
                plugBaseWorld = baselineOriginW + baselineRotW * new Vector3(0f, 0.20f, -0.06f);
                plugAxisWorld = baselineRotW * Vector3.up;
                plugTipWorld = plugBaseWorld + plugAxisWorld * 0.135f;
                return false;
            }
            plugBaseWorld = baselineOriginW + baselineRotW * cal.unifiedPlugBaseLocal;
            Vector3 ax = (baselineRotW * cal.unifiedPlugAxisLocal);
            plugAxisWorld = ax.sqrMagnitude > 1e-6f ? ax.normalized : Vector3.up;
            plugTipWorld = plugBaseWorld + plugAxisWorld * Mathf.Max(0.08f, cal.plugLengthMeters);
            return true;
        }

        private void EnsureBaselineCaptured()
        {
            if (_hasBaselineTransform) return;
            _baselineLocalPos = transform.localPosition;
            _baselineLocalRot = transform.localRotation;
            _hasBaselineTransform = true;

            if (!_hasSavedRigDefaults && handRig != null)
            {
                _savedSocketAzimuthDeg = handRig.socketAzimuthOutDeg;
                _savedSocketElevationDeg = handRig.socketElevationDeg;
                _hasSavedRigDefaults = true;
            }
            if (gpz != null && _savedExternalPlugTransform == null)
            {
                Transform sharedPlugT = (_boundSharedRig != null && _boundSharedRig.plugRoot != null) ? _boundSharedRig.plugRoot.transform : null;
                if (gpz.worldPlugTransform != sharedPlugT)
                {
                    _savedExternalPlugTransform = gpz.worldPlugTransform;
                }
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

        private void ApplyRootShiftZ(float targetZ, float dt, bool immediate)
        {
            EnsureBaselineCaptured();
            if (!Application.isPlaying || immediate || rootShiftBlendDuration <= 1e-4f)
            {
                _currentAppliedRootShiftZMeters = targetZ;
                _rootShiftBlendStartZ = targetZ;
                _rootShiftBlendTargetZ = targetZ;
                _rootShiftBlendElapsed = 0f;
                _isRootShiftBlending = false;
            }
            else
            {
                if (Mathf.Abs(targetZ - _rootShiftBlendTargetZ) > 1e-5f)
                {
                    _rootShiftBlendStartZ = _currentAppliedRootShiftZMeters;
                    _rootShiftBlendTargetZ = targetZ;
                    _rootShiftBlendElapsed = 0f;
                    _isRootShiftBlending = Mathf.Abs(targetZ - _currentAppliedRootShiftZMeters) > 1e-5f;
                }

                if (_isRootShiftBlending)
                {
                    _rootShiftBlendElapsed += Mathf.Max(0f, dt);
                    float u = Mathf.Clamp01(_rootShiftBlendElapsed / rootShiftBlendDuration);
                    float smooth = u * u * (3f - 2f * u);
                    _currentAppliedRootShiftZMeters = Mathf.Lerp(_rootShiftBlendStartZ, _rootShiftBlendTargetZ, smooth);
                    if (u >= 1f)
                    {
                        _currentAppliedRootShiftZMeters = _rootShiftBlendTargetZ;
                        _isRootShiftBlending = false;
                    }
                }
            }

            GetBaselineWorldPose(out _, out Quaternion baselineRotW);
            Vector3 shiftWorld = baselineRotW * new Vector3(0f, 0f, _currentAppliedRootShiftZMeters);
            if (transform.parent != null)
                transform.localPosition = _baselineLocalPos + transform.parent.InverseTransformVector(shiftWorld);
            else
                transform.localPosition = _baselineLocalPos + shiftWorld;
            LastAppliedRootShiftZMeters = _currentAppliedRootShiftZMeters;
        }

        public void ResetBaselineToCurrentTransform()
        {
            _hasBaselineTransform = false;
            _currentAppliedRootShiftZMeters = 0f;
            _rootShiftBlendStartZ = 0f;
            _rootShiftBlendTargetZ = 0f;
            _rootShiftBlendElapsed = 0f;
            _isRootShiftBlending = false;
            LastAppliedRootShiftZMeters = 0f;
            EnsureBaselineCaptured();
        }

        public void RegisterSeizaStateEnter(SelfHandBreastStateBehaviour state, int motionIndex)
        {
            CacheReferences();
            EnsureBaselineCaptured();
            if (state != null)
            {
                if (SelfHandBreastStateBehaviour.SuppressSameScenePartnerTeardown)
                    _activeStates.Clear();
                else
                    _activeStates.Remove(state);
                _activeStates.Add(state);
            }
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 6);
            SeizaPartnerActive = true;
        }

        public void SyncSeizaStateUpdate(SelfHandBreastStateBehaviour state, int motionIndex)
        {
            CacheReferences();
            EnsureBaselineCaptured();
            if (state != null)
            {
                if (_activeStates.Count == 0)
                    _activeStates.Add(state);
                else if (_activeStates[_activeStates.Count - 1] != state)
                    return; // Outgoing crossfade state: never overwrite destination state!
            }
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 6);
            SeizaPartnerActive = true;
        }

        public bool UnregisterSeizaStateExit(SelfHandBreastStateBehaviour state)
        {
            if (state != null) _activeStates.Remove(state);
            if (_activeStates.Count > 0) return false;
            DeactivateAndClearOverrides(false);
            return true;
        }

        public void ForceClearSeizaStates(bool immediateRootReset = false)
        {
            _activeStates.Clear();
            bool hasSharedActive = _boundSharedRig != null && _boundSharedRig.activeOwner == this;
            if (SeizaPartnerActive || LastAppliedRootShiftZMeters != 0f || _isRootShiftBlending || hasSharedActive)
                DeactivateAndClearOverrides(immediateRootReset);
        }

        private void DeactivateAndClearOverrides(bool immediateRootReset)
        {
            SeizaPartnerActive = false;
            ActiveMotionIndex = -1;
            _lastPreseededAltKey = -1;
            _lastForearmCradleSeedVariant = -1;
            _lastForearmCradleSeedBaselineY = float.NaN;

            if (_hasBaselineTransform)
            {
                if (!Application.isPlaying || immediateRootReset || rootShiftBlendDuration <= 1e-4f)
                {
                    ApplyRootShiftZ(0f, 0f, true);
                }
                else
                {
                    // Start smooth PlayMode return to baseline Z=0 (stepped in LateUpdate while inactive).
                    ApplyRootShiftZ(0f, 0f, false);
                }
            }

            if (softBody != null)
            {
                softBody.ClearExternalForwardStretch();
                softBody.ClearExternalSupportSurface();
                softBody.ClearExternalSelfGrabBottomTrim();
                softBody.ClearPreseededSelfGrabPalmAnchors();
                softBody.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
            }
            if (handRig != null)
            {
                handRig.ClearForearmCradleSupinePartnerMode();
                handRig.SetLateralArmSqueezePress(0f);
                handRig.ClearLiveFingerBreastConform();
                handRig.ClearExternalBreastGatherOverride();
                handRig.ClearExternalUndersideSquishMirror();
                handRig.ClearExternalHeightMapMirror();
                handRig.ClearLapScopedClippingGuards();
                handRig.ClearJointAngleOverrides();
                if (_hasSavedRigDefaults)
                {
                    handRig.socketAzimuthOutDeg = _savedSocketAzimuthDeg;
                    handRig.socketElevationDeg = _savedSocketElevationDeg;
                }
            }
            if (gpz != null)
            {
                gpz.ClearExternalDentOverride();
                gpz.SetExternalUndersideSquishPlane(false);
                gpz.ClearExternalHeightMapSquish();
                Transform sharedPlugT = (_boundSharedRig != null && _boundSharedRig.plugRoot != null) ? _boundSharedRig.plugRoot.transform : null;
                if (sharedPlugT != null && gpz.worldPlugTransform == sharedPlugT)
                {
                    gpz.worldPlugTransform = _savedExternalPlugTransform;
                }
            }
            ActiveHeightMapSquish = false;
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this)
            {
                _boundSharedRig.activeOwner = null;
                _boundSharedRig.lastAppliedVariant = -1;
                _boundSharedRig.lastAppliedLegMotion = -1;
                if (_boundSharedRig.partnerInstance != null) _boundSharedRig.partnerInstance.SetActive(false);
                if (_boundSharedRig.plugRoot != null) _boundSharedRig.plugRoot.SetActive(false);
            }
        }

        private void LateUpdate()
        {
            if (SeizaPartnerActive)
            {
                StepPreSoftBody(Time.deltaTime);
            }
            else if (_hasBaselineTransform && (_isRootShiftBlending || Mathf.Abs(_currentAppliedRootShiftZMeters) > 1e-5f))
            {
                ApplyRootShiftZ(0f, Time.deltaTime, false);
            }
        }

        public void StepPreSoftBody(float dt)
        {
            if (!enabled || !SeizaPartnerActive || !isCalibrated) return;
            CacheReferences();
            GetBaselineWorldPose(out Vector3 baselineOriginW, out Quaternion baselineRotW);

            int vIdx = DetectVariantIndex();
            int mIdx = Mathf.Clamp(ActiveMotionIndex, 0, 6);
            var entry = GetEntry(vIdx, mIdx);
            var pCal = GetPartnerCalibration(vIdx);
            if (entry == null || pCal == null) return;

            // 1. Shift Milltina along baseline local Z by -(shiftZ - partnerRefShiftZ) so the supine partner & plug stay 100% fixed!
            //    PlayMode smoothly blends across Animator's ~0.25s crossfade; EditMode/batch stays immediate & deterministic.
            ApplyRootShiftZ(entry.milltinaRootShiftZMeters, dt, false);

            // 2. Apply variant-specific Spine / Thoracic flex delta (0 deg on Cow100; approved deltas on Cow0 / PlusXL)
            if (Mathf.Abs(entry.deltaLumbarFlexDeg) > 1e-3f && _spineT != null)
            {
                Vector3 rightAx = baselineRotW * Vector3.right;
                _spineT.rotation = Quaternion.AngleAxis(entry.deltaLumbarFlexDeg, rightAx) * _spineT.rotation;
                if (_headT != null)
                    _headT.rotation = Quaternion.AngleAxis(-entry.deltaLumbarFlexDeg * 0.72f, rightAx) * _headT.rotation;
            }
            if (Mathf.Abs(entry.deltaThoracicFlexDeg) > 1e-3f && _chestT != null)
            {
                Vector3 rightAx = baselineRotW * Vector3.right;
                if (_upperChestT != null)
                {
                    _chestT.rotation = Quaternion.AngleAxis(entry.deltaThoracicFlexDeg * 0.65f, rightAx) * _chestT.rotation;
                    _upperChestT.rotation = Quaternion.AngleAxis(entry.deltaThoracicFlexDeg * 0.35f, rightAx) * _upperChestT.rotation;
                }
                else
                {
                    _chestT.rotation = Quaternion.AngleAxis(entry.deltaThoracicFlexDeg, rightAx) * _chestT.rotation;
                }
                if (_headT != null)
                    _headT.rotation = Quaternion.AngleAxis(-entry.deltaThoracicFlexDeg * 0.72f, rightAx) * _headT.rotation;
            }

            // 3. Sample normalized-time periodic curves (exact match at any MotionSpeed!)
            float normT = 0f;
            if (animator != null)
            {
                var stInfo = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
                normT = stInfo.normalizedTime - Mathf.Floor(stInfo.normalizedTime);
            }
            float strokeWave = EvalPeriodic25(entry.foreAftWaveCurve25, normT);
            float pump01 = Mathf.Clamp01(EvalPeriodic25(entry.upwardPumpCurve25, normT));

            // 4. Push SoftBody / HandRig / GPZ overrides
            if (softBody != null)
            {
                float dynSlideM = entry.breastForwardSlideMeters + strokeWave * entry.foreAftBreastSlideMeters;
                if (entry.breastForwardStretch > 1e-4f || Mathf.Abs(dynSlideM) > 1e-5f || Mathf.Abs(entry.breastDroopPitchDeg) > 1e-3f)
                    softBody.SetExternalForwardStretch(entry.breastForwardStretch, dynSlideM, entry.breastDroopPitchDeg);
                else
                    softBody.ClearExternalForwardStretch();

                // Strictly scoped Lap M4 (mIdx==3, PZ1_Seiza_004) across all 3 body variants:
                // trim bottom 30% of visual vertical stroke so lower turnaround rises cleanly while keeping
                // upper peak & phase timing identical (zero effect on external MFP/Intiface Funscript range!).
                if (mIdx == 3)
                    softBody.SetExternalSelfGrabBottomTrim(0.30f, 0.0012f);
                else
                    softBody.ClearExternalSelfGrabBottomTrim();

                if (entry.isAlternatingLR)
                {
                    int altKey = vIdx * 16 + mIdx;
                    if (_lastPreseededAltKey != altKey)
                    {
                        softBody.PreseedSelfGrabPalmAnchors(entry.altMeanPalmChestL, entry.altMeanPalmChestR);
                        _lastPreseededAltKey = altKey;
                    }
                }
                else if (_lastPreseededAltKey >= 0)
                {
                    softBody.ClearPreseededSelfGrabPalmAnchors();
                    _lastPreseededAltKey = -1;
                }
            }

            if (handRig != null)
            {
                // Strictly scoped (PlusXL Lap M3: vIdx==2 && mIdx==2): match Milltina's hand socket & elbow pole
                // to PlusXL Lap M4 (mIdx==3) while preserving M3's own breast motion & cadence.
                var handEntry = (vIdx == 2 && mIdx == 2) ? (GetEntry(2, 3) ?? entry) : entry;
                handRig.socketAzimuthOutDeg = handEntry.handSocketAzimuthDeg;
                handRig.socketElevationDeg = handEntry.handSocketElevationDeg;

                if (handEntry.conformFingersToBreast)
                    handRig.SetLiveFingerBreastConform(true, handEntry.fingerClearMeters, handEntry.fingerWristFlexDeg);
                else
                    handRig.ClearLiveFingerBreastConform();

                if (entry.breastInwardYawDeg > 1e-3f || Mathf.Abs(entry.breastInwardGatherMeters) > 1e-5f || entry.breastMinSepScale < 0.999f || entry.breastLateralSqueeze > 1e-4f)
                    handRig.SetExternalBreastGatherOverride(true, entry.breastInwardGatherMeters, entry.breastInwardYawDeg, entry.breastMinSepScale, entry.breastLateralSqueeze);
                else
                    handRig.ClearExternalBreastGatherOverride();

                if (entry.isForearmCradleHug)
                {
                    // Re-seed forearm pump base floor ONLY when entering 03-5, switching variant, or parent baseline Y moves!
                    bool baseYChanged = float.IsNaN(_lastForearmCradleSeedBaselineY) || Mathf.Abs(_lastForearmCradleSeedBaselineY - baselineOriginW.y) > 1e-4f;
                    if (_lastForearmCradleSeedVariant != vIdx || baseYChanged)
                    {
                        float minYWorld = entry.forearmCradleMinYWorld > 0f ? (baselineOriginW.y + entry.forearmCradleMinYWorld) : -1f;
                        handRig.SetForearmCradleSupinePartnerMode(
                            true,
                            minYWorld,
                            entry.forearmCradleLiftMeters,
                            entry.forearmVerticalPumpMeters,
                            entry.forearmBreastPressMeters);
                        _lastForearmCradleSeedVariant = vIdx;
                        _lastForearmCradleSeedBaselineY = baselineOriginW.y;
                    }
                    handRig.SetForearmCradlePumpPhase(pump01);
                    handRig.SetLateralArmSqueezePress(0f);
                }
                else
                {
                    if (_lastForearmCradleSeedVariant >= 0)
                    {
                        _lastForearmCradleSeedVariant = -1;
                        _lastForearmCradleSeedBaselineY = float.NaN;
                    }
                    handRig.ClearForearmCradleSupinePartnerMode();
                    handRig.SetLateralArmSqueezePress(entry.isLateralArmSqueeze ? entry.lateralSqueezeExtraPressMeters : 0f);
                }

                // LateralArmSqueeze (03-6 / UI Motion 7) solves its own breast-hugging elbow & wrist targets inside
                // ApplyLateralArmSqueezeIK; passing solvedElbowPoleDeg (-25 deg) would swivel elbows off the breasts!
                // PlusXL M5 (vIdx==2 && mIdx==4): positive pole delta (+11 deg, -35 -> -24 deg) gently closes armpits
                // (~28mm narrower elbow span) while keeping forearm/partner thigh clearance clean (~0mm clipping).
                float effSolvedPoleDeg = handEntry.solvedElbowPoleDeg + ((vIdx == 2 && mIdx == 4) ? 11.0f : 0f);
                if (Mathf.Abs(effSolvedPoleDeg) > 0.05f && !entry.isForearmCradleHug && !entry.isLateralArmSqueeze)
                    handRig.SetJointAngleOverrides(true, handRig.wristDorsiflexOffsetDeg, handRig.wristYawOffsetDeg, handRig.wristRollOffsetDeg, effSolvedPoleDeg);
                else if (!entry.isForearmCradleHug)
                    handRig.ClearJointAngleOverrides();
            }

            if (gpz != null)
            {
                if (entry.dentRadiusMeters > 0.001f && entry.dentDepthMeters > 0.001f)
                    gpz.SetExternalDentOverride(true, entry.dentRadiusMeters, entry.dentDepthMeters);
                else
                    gpz.ClearExternalDentOverride();
            }

            // 5. Partner support surface (CPU SoftBody bit-identical to baseline) & GPU underside squish:
            //    Replace ONLY the legacy flat horizontal underside squish plane (when overrideHandSquishWithPartner == true)
            //    with the real-mesh 2D heightfield so breasts NEVER flatten over empty air while CPU range of motion
            //    and non-overridden motions (M6/M7) remain 100% unchanged!
            if (entry.supportPlaneYMeters > 0.05f)
            {
                float worldSupportY = baselineOriginW.y + entry.supportPlaneYMeters;
                if (softBody != null) softBody.SetExternalSupportSurface(worldSupportY, 0.20f, 0.25f);
                const float kUnderSpreadBulge = 0.36f;
                bool ovrHands = entry.overrideHandSquishWithPartner;
                if (ovrHands && pCal.heightMapAsset != null && pCal.heightMapAsset.IsValid)
                {
                    Matrix4x4 baseL2W = Matrix4x4.TRS(baselineOriginW, baselineRotW, Vector3.one);
                    Matrix4x4 baseW2L = baseL2W.inverse;
                    ActiveHeightMapSquish = true;
                    if (gpz != null)
                    {
                        gpz.SetExternalUndersideSquishPlane(false);
                        gpz.ClearExternalBodyContourCapsules();
                        gpz.SetExternalHeightMapSquish(
                            pCal.heightMapAsset, baseW2L, baseL2W, 0, 0, 0f,
                            pCal.heightMapSoftnessMeters, pCal.heightMapMaxSpreadMeters,
                            pCal.heightMapSpreadGain, pCal.heightMapNormalBlend, pCal.heightMapShadeDepthMeters,
                            overrideHandSquish: true);
                    }
                    if (handRig != null)
                    {
                        handRig.ClearExternalUndersideSquishMirror();
                        handRig.SetExternalHeightMapMirror(
                            pCal.heightMapAsset, baseW2L, baseL2W, 0, 0, 0f,
                            pCal.heightMapSoftnessMeters, pCal.heightMapMaxSpreadMeters,
                            pCal.heightMapSpreadGain, pCal.heightMapNormalBlend);
                        // Strictly scoped stateless adjustments (0% execution on M1, M2, M4, M6, M8, Cow100/Cow0 M3/M5):
                        //   - PlusXL M3 (mIdx==2): matches PlusXL M4 hand socket (lift=0m, out=0m, M4 pole)
                        //   - PlusXL M5 (mIdx==4): slide hands lower onto outer-lower breast flanks to cradle/squeeze from the sides
                        //   - Cow100/Cow0 M7 (vIdx!=2 && mIdx==6): constant armpit opening & forearm angle
                        //   - PlusXL M7 (vIdx==2 && mIdx==6): constant outward flank offset matching Cow100/Cow0 press depth
                        float plusXlHandLiftM = (vIdx == 2 && mIdx == 4) ? 0.003f : 0f;
                        float plusXlHandOutM = (vIdx == 2 && mIdx == 4) ? 0.027f : 0f;
                        handRig.SetLapScopedClippingGuards(
                            handSocketLiftMeters: plusXlHandLiftM,
                            m7ElbowAbdomenGuard: (vIdx != 2) && (mIdx == 6),
                            m7PlusXLArmBreastGuard: (vIdx == 2) && (mIdx == 6),
                            handSocketOutwardMeters: plusXlHandOutM);
                    }
                }
                else
                {
                    ActiveHeightMapSquish = false;
                    if (gpz != null)
                    {
                        gpz.ClearExternalHeightMapSquish();
                        gpz.SetExternalUndersideSquishPlane(ovrHands, worldSupportY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, ovrHands);
                    }
                    if (handRig != null)
                    {
                        handRig.ClearExternalHeightMapMirror();
                        handRig.SetExternalUndersideSquishMirror(ovrHands, worldSupportY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, ovrHands);
                        // Cow0 M7 has ovrHands==false (GPZ & heightmap mirror stay untouched), while still enabling
                        // the stateless chest-local armpit-opening adjustment strictly for Cow0 M7.
                        handRig.SetLapScopedClippingGuards(
                            handSocketLiftMeters: 0f,
                            m7ElbowAbdomenGuard: (vIdx != 2) && (mIdx == 6),
                            m7PlusXLArmBreastGuard: false);
                    }
                }
            }
            else
            {
                ActiveHeightMapSquish = false;
                if (softBody != null) softBody.ClearExternalSupportSurface();
                if (gpz != null)
                {
                    gpz.SetExternalUndersideSquishPlane(false);
                    gpz.ClearExternalHeightMapSquish();
                }
                if (handRig != null)
                {
                    handRig.ClearExternalUndersideSquishMirror();
                    handRig.ClearExternalHeightMapMirror();
                    handRig.ClearLapScopedClippingGuards();
                }
            }

            GetUnifiedPlugWorldPose(vIdx, out Vector3 plugBaseW, out _, out Vector3 plugAxisW);
            LastUnifiedPlugBaseWorld = plugBaseW;
            LastUnifiedPlugAxisWorld = plugAxisW;

            if ((Application.isPlaying || forceSpawnPartnerInEditMode) && autoSpawnPartnerInPlayMode)
            {
                EnsureAndPosePlayModePartnerAndPlug(vIdx, mIdx, pCal, entry, baselineOriginW, baselineRotW, plugBaseW, plugAxisW);
            }

            // 6. Aim Milltina's Neck + Head smoothly toward the active camera (or supine partner eyes)
            ApplyLapHeadGaze(baselineOriginW, baselineRotW);

            // 7. Untwist W-sit ankles (M1..M7): align feet naturally plantarflexed along the live shins
            //    with instep facing the floor and soles facing up/back (eliminates -86deg baked ankle twist & sole-to-camera flip).
            ApplyLapAnkleUntwist(baselineRotW);
        }

        private void ApplyLapAnkleUntwist(Quaternion baselineRotW)
        {
            if (!_footRestCached) return;
            Vector3 upW = baselineRotW * Vector3.up;
            ApplySingleSideLaidFoot(_lLowerLegT, _lFootT, _lToesT, _shinFrontLocalL, _invRestFootL, _restLocalToesL, upW, isLeft: true);
            ApplySingleSideLaidFoot(_rLowerLegT, _rFootT, _rToesT, _shinFrontLocalR, _invRestFootR, _restLocalToesR, upW, isLeft: false);
        }

        private static void ApplySingleSideLaidFoot(
            Transform lowerLegT,
            Transform footT,
            Transform toesT,
            Vector3 shinFrontLocal,
            Quaternion invRestFoot,
            Quaternion restLocalToes,
            Vector3 upW,
            bool isLeft)
        {
            if (lowerLegT == null || footT == null) return;

            Vector3 shinDir = footT.position - lowerLegT.position;
            if (shinDir.sqrMagnitude < 1e-6f) return;
            shinDir.Normalize();

            // Trail toes naturally along shinDir (clamped near floor plane so toes never poke downward through floor)
            Vector3 fFwd = shinDir;
            float fFwdY = Vector3.Dot(fFwd, upW);
            if (fFwdY < -0.05f)
                fFwd = (fFwd + upW * (-0.05f - fFwdY)).normalized;

            // Instep direction when laying the foot sideways with the BIG-TOE (medial) side resting DOWN on the floor:
            //   - Left foot  (+X_foot = big toe):   want +X_foot = -upW -> instep = Cross(fFwd, -upW) = Cross(upW, fFwd) (outward-left & forward)
            //   - Right foot (-X_foot = big toe):   want +X_foot = +upW -> instep = Cross(fFwd, +upW) = -Cross(upW, fFwd) (outward-right & forward)
            //   - Soles (-instep) face strictly inward & backward (away from camera +Z).
            Vector3 sideLaidInstep = isLeft ? Vector3.Cross(upW, fFwd) : Vector3.Cross(fFwd, upW);
            if (sideLaidInstep.sqrMagnitude < 1e-6f) sideLaidInstep = -upW;
            else sideLaidInstep.Normalize();

            Vector3 floorDownPerp = Vector3.ProjectOnPlane(-upW, fFwd);
            if (floorDownPerp.sqrMagnitude < 1e-6f) floorDownPerp = sideLaidInstep;
            else floorDownPerp.Normalize();

            // 80 deg roll from instep-down toward big-toe-side-down (big toe rests flat on floor, little toe up, sole faces inward-back)
            const float footRollRad = 80.0f * Mathf.Deg2Rad;
            Vector3 fUp = (Mathf.Cos(footRollRad) * floorDownPerp + Mathf.Sin(footRollRad) * sideLaidInstep).normalized;

            // Share ~38 deg of the roll smoothly onto LowerLeg strictly around shinDir (0.000mm Foot position shift!)
            // so ankle local twist stays gentle (~42 deg) with zero mesh pinching at the ankle joint.
            Vector3 curShinFwd = Vector3.ProjectOnPlane(lowerLegT.TransformDirection(shinFrontLocal), shinDir);
            Vector3 targetShinFwd = Vector3.ProjectOnPlane(
                Mathf.Cos(38.0f * Mathf.Deg2Rad) * floorDownPerp + Mathf.Sin(38.0f * Mathf.Deg2Rad) * sideLaidInstep,
                shinDir);
            if (curShinFwd.sqrMagnitude > 1e-6f && targetShinFwd.sqrMagnitude > 1e-6f)
            {
                float shinRollDeg = Vector3.SignedAngle(curShinFwd.normalized, targetShinFwd.normalized, shinDir);
                lowerLegT.rotation = Quaternion.AngleAxis(shinRollDeg, shinDir) * lowerLegT.rotation;
            }

            footT.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot;
            if (toesT != null)
                toesT.rotation = footT.rotation * restLocalToes;
        }

        private void ApplyLapHeadGaze(Vector3 baselineOriginW, Quaternion baselineRotW)
        {
            if (!lookAtCamera || _headT == null) return;

            Quaternion invBaseRotW = Quaternion.Inverse(baselineRotW);
            Vector3 fallbackEyeW = baselineOriginW + baselineRotW * new Vector3(0f, 0.24f, 0.62f);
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
            if (dirW.sqrMagnitude < 1e-6f) dirW = baselineRotW * Vector3.forward;
            Vector3 dirL = (invBaseRotW * dirW).normalized;

            float rawYawDeg = Mathf.Atan2(dirL.x, dirL.z) * Mathf.Rad2Deg;
            float horizLen = Mathf.Sqrt(dirL.x * dirL.x + dirL.z * dirL.z);
            float rawPitchDeg = -Mathf.Atan2(dirL.y, horizLen) * Mathf.Rad2Deg;

            float clampedYaw = Mathf.Clamp(rawYawDeg, -55f, 55f);
            float clampedPitch = Mathf.Clamp(rawPitchDeg, -58f, 55f);

            Quaternion chestFrameW = _chestT != null
                ? (_chestT.rotation * Quaternion.Inverse(_restChestRotLocal))
                : baselineRotW;
            Quaternion targetHeadFrameW = baselineRotW * Quaternion.Euler(clampedPitch, clampedYaw, 0f);
            if (_neckT != null)
                _neckT.rotation = Quaternion.Slerp(chestFrameW, targetHeadFrameW, 0.38f) * _restNeckRotLocal;
            _headT.rotation = targetHeadFrameW * _restHeadRotLocal;

            LastGazeTargetWorld = targetW;
            LastHeadGazeAngleDeg = Vector3.Angle(targetHeadFrameW * Vector3.forward, dirW.normalized);
        }

        private void EnsureAndPosePlayModePartnerAndPlug(
            int vIdx,
            int mIdx,
            SeizaVariantPartnerCalibration pCal,
            SeizaMotionVariantEntry entry,
            Vector3 baselineOriginW,
            Quaternion baselineRotW,
            Vector3 plugBaseW,
            Vector3 plugAxisW)
        {
            SharedRuntimeRig rig = AcquireSharedRig();
            rig.activeOwner = this;

            bool wantPartner = partnerPrefab != null && (!Application.isPlaying || autoSpawnPartnerInPlayMode);
            if (wantPartner)
            {
                if (rig.partnerInstance == null)
                {
                    rig.partnerInstance = transform.parent != null
                        ? Instantiate(partnerPrefab, transform.parent)
                        : Instantiate(partnerPrefab);
                    rig.partnerInstance.name = "SeizaSupinePartner_Runtime";
                    rig.partnerRenderers = rig.partnerInstance.GetComponentsInChildren<Renderer>(true);
                    rig.lastAppliedRendererVis = -1;
                    rig.partnerAnimator = rig.partnerInstance.GetComponentInChildren<Animator>(true);
                    if (rig.partnerAnimator != null)
                    {
                        rig.partnerAnimator.enabled = false;
                        rig.partnerBones.Clear();
                        if (rig.partnerAnimator.isHuman)
                        {
                            rig.partnerHips = rig.partnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                            {
                                if (b < 0 || b >= HumanBodyBones.LastBone) continue;
                                Transform bt = rig.partnerAnimator.GetBoneTransform(b);
                                if (bt != null) rig.partnerBones[b] = bt;
                            }
                        }
                    }
                    rig.lastAppliedVariant = -1;
                    rig.lastAppliedLegMotion = -1;
                }

                if (rig.partnerInstance != null)
                {
                    if (!rig.partnerInstance.activeSelf) rig.partnerInstance.SetActive(true);
                    SyncPartnerRenderersVisible(rig, showPartnerMeshInPlayMode);
                    rig.partnerInstance.transform.SetPositionAndRotation(
                        baselineOriginW + baselineRotW * pCal.partnerRootLocalPos,
                        baselineRotW * pCal.partnerRootLocalRot);

                    // Always write calibrated supine partner & M1-locked leg poses (22 bone writes ~0.004ms)
                    // so post-IK transition blending (e.g., M8 ForearmLegGrab -> M1..M7) always sees a 100% clean target!
                    if (rig.partnerHips != null)
                        rig.partnerHips.localPosition = pCal.partnerHipsLocalPos;
                    if (pCal.bonePoses != null)
                    {
                        for (int i = 0; i < pCal.bonePoses.Length; i++)
                        {
                            if (rig.partnerBones.TryGetValue(pCal.bonePoses[i].bone, out Transform bt) && bt != null)
                                bt.localRotation = pCal.bonePoses[i].localRotation;
                        }
                    }
                    rig.lastAppliedVariant = vIdx;

                    int targetLegMotion = lockPartnerLegsToMotion1 ? 0 : mIdx;
                    var legEntry = lockPartnerLegsToMotion1 ? GetEntry(vIdx, 0) : entry;
                    if (legEntry != null && legEntry.legBonePoses != null && legEntry.legBonePoses.Length > 0)
                    {
                        for (int i = 0; i < legEntry.legBonePoses.Length; i++)
                        {
                            if (rig.partnerBones.TryGetValue(legEntry.legBonePoses[i].bone, out Transform bt) && bt != null)
                                bt.localRotation = legEntry.legBonePoses[i].localRotation;
                        }
                    }
                    rig.lastAppliedLegMotion = targetLegMotion;
                }
            }
            else if (rig.partnerInstance != null && rig.partnerInstance.activeSelf)
            {
                rig.partnerInstance.SetActive(false);
            }

            if (rig.plugRoot == null)
            {
                rig.plugRoot = new GameObject("SeizaUnifiedPlug_Runtime");
                if (transform.parent != null) rig.plugRoot.transform.SetParent(transform.parent, true);
            }
            if (!rig.plugRoot.activeSelf) rig.plugRoot.SetActive(true);
            rig.plugRoot.transform.SetPositionAndRotation(plugBaseW, Quaternion.LookRotation(plugAxisW, baselineRotW * Vector3.forward));
            if (gpz != null)
            {
                if (_savedExternalPlugTransform == null && gpz.worldPlugTransform != rig.plugRoot.transform)
                    _savedExternalPlugTransform = gpz.worldPlugTransform;
                gpz.worldPlugTransform = rig.plugRoot.transform;
            }
        }

        public void SetExternalPartnerBonesForBatch(Dictionary<HumanBodyBones, Transform> partnerBones)
        {
            _externalPartnerBonesForBatch = partnerBones;
        }

        /// <summary>
        /// Builds exact world-space anatomical capsules for the active Scene_Lap supine partner
        /// (thighs, calves, pelvis/abdomen/chest) plus bed floor height, using live PlayMode partner bones
        /// (or batch-injected partner bones / calibrated baseline-space fallback in EditMode).
        /// Used strictly by Lilia Mare Lap cloth anti-clipping guards; zero allocation per frame.
        /// </summary>
        public bool TryGetLapPartnerCapsules(
            out LapPartnerCapsule[] capsules,
            out int count,
            out float bedFloorY,
            out Vector3 baselineOriginW,
            out Quaternion baselineRotW)
        {
            capsules = _cachedLapPartnerCapsules;
            count = 0;
            bedFloorY = 0f;
            baselineOriginW = Vector3.zero;
            baselineRotW = Quaternion.identity;

            if (!enabled || !SeizaPartnerActive || !isCalibrated)
                return false;

            GetBaselineWorldPose(out baselineOriginW, out baselineRotW);
            bedFloorY = baselineOriginW.y;

            Dictionary<HumanBodyBones, Transform> bones = null;
            if (_boundSharedRig != null && _boundSharedRig.activeOwner == this &&
                _boundSharedRig.partnerInstance != null && _boundSharedRig.partnerInstance.activeInHierarchy &&
                _boundSharedRig.partnerBones.Count > 0)
            {
                bones = _boundSharedRig.partnerBones;
            }
            else if (_externalPartnerBonesForBatch != null && _externalPartnerBonesForBatch.Count > 0)
            {
                bones = _externalPartnerBonesForBatch;
            }

            if (bones != null &&
                bones.TryGetValue(HumanBodyBones.Hips, out Transform hips) && hips != null &&
                bones.TryGetValue(HumanBodyBones.LeftUpperLeg, out Transform lThigh) && lThigh != null &&
                bones.TryGetValue(HumanBodyBones.LeftLowerLeg, out Transform lKnee) && lKnee != null &&
                bones.TryGetValue(HumanBodyBones.RightUpperLeg, out Transform rThigh) && rThigh != null &&
                bones.TryGetValue(HumanBodyBones.RightLowerLeg, out Transform rKnee) && rKnee != null)
            {
                Vector3 upW = baselineRotW * Vector3.up;
                Vector3 rightW = baselineRotW * Vector3.right;
                Vector3 fwdW = baselineRotW * Vector3.forward;

                // 0-1: Left & Right Thighs (real supine male thigh taper ~100mm hip -> ~76mm knee)
                _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                {
                    a = lThigh.position,
                    b = lKnee.position,
                    radiusA = 0.102f,
                    radiusB = 0.078f
                };
                _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                {
                    a = rThigh.position,
                    b = rKnee.position,
                    radiusA = 0.102f,
                    radiusB = 0.078f
                };

                // 2-3: Left & Right Calves (knee -> ankle)
                if (bones.TryGetValue(HumanBodyBones.LeftFoot, out Transform lFoot) && lFoot != null)
                {
                    _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                    {
                        a = lKnee.position,
                        b = lFoot.position,
                        radiusA = 0.072f,
                        radiusB = 0.052f
                    };
                }
                if (bones.TryGetValue(HumanBodyBones.RightFoot, out Transform rFoot) && rFoot != null)
                {
                    _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                    {
                        a = rKnee.position,
                        b = rFoot.position,
                        radiusA = 0.072f,
                        radiusB = 0.052f
                    };
                }

                // 4-6: Center & Twin Lateral Torso (Hips -> Spine -> UpperChest, fitting elliptical abdomen/ribcage cleanly)
                Vector3 spineP = (bones.TryGetValue(HumanBodyBones.Spine, out Transform sp) && sp != null)
                    ? sp.position : (hips.position + fwdW * 0.09f + upW * 0.03f);
                Vector3 upperP = (bones.TryGetValue(HumanBodyBones.UpperChest, out Transform uc) && uc != null)
                    ? uc.position
                    : ((bones.TryGetValue(HumanBodyBones.Chest, out Transform ch) && ch != null)
                        ? ch.position + fwdW * 0.09f
                        : spineP + fwdW * 0.17f);

                _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                {
                    a = hips.position - fwdW * 0.02f,
                    b = upperP,
                    radiusA = 0.108f,
                    radiusB = 0.112f
                };
                _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                {
                    a = hips.position + rightW * 0.055f,
                    b = upperP + rightW * 0.068f,
                    radiusA = 0.096f,
                    radiusB = 0.098f
                };
                _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule
                {
                    a = hips.position - rightW * 0.055f,
                    b = upperP - rightW * 0.068f,
                    radiusA = 0.096f,
                    radiusB = 0.098f
                };
                return true;
            }

            // Analytical calibrated fallback in Milltina baseline space (exact match to Seiza supine partner layout)
            Vector3 fbOrig = baselineOriginW;
            Quaternion fbRot = baselineRotW;
            Vector3 ToW(Vector3 localPos) => fbOrig + fbRot * localPos;
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3( 0.076f, 0.137f, -0.024f)), b = ToW(new Vector3( 0.348f, 0.133f, -0.196f)), radiusA = 0.102f, radiusB = 0.078f };
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3(-0.095f, 0.137f, -0.024f)), b = ToW(new Vector3(-0.367f, 0.133f, -0.196f)), radiusA = 0.102f, radiusB = 0.078f };
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3( 0.348f, 0.133f, -0.196f)), b = ToW(new Vector3( 0.613f, 0.049f, -0.386f)), radiusA = 0.072f, radiusB = 0.052f };
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3(-0.367f, 0.133f, -0.196f)), b = ToW(new Vector3(-0.632f, 0.049f, -0.386f)), radiusA = 0.072f, radiusB = 0.052f };
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3(-0.010f, 0.131f, -0.060f)), b = ToW(new Vector3(-0.010f, 0.125f,  0.223f)), radiusA = 0.108f, radiusB = 0.112f };
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3( 0.045f, 0.131f, -0.040f)), b = ToW(new Vector3( 0.058f, 0.125f,  0.223f)), radiusA = 0.096f, radiusB = 0.098f };
            _cachedLapPartnerCapsules[count++] = new LapPartnerCapsule { a = ToW(new Vector3(-0.065f, 0.131f, -0.040f)), b = ToW(new Vector3(-0.078f, 0.125f,  0.223f)), radiusA = 0.096f, radiusB = 0.098f };
            return true;
        }

        private static float EvalPeriodic25(float[] curve25, float norm01)
        {
            if (curve25 == null || curve25.Length == 0) return 0f;
            if (curve25.Length == 1) return curve25[0];
            int segments = curve25.Length - 1;
            float f = Mathf.Clamp01(norm01) * segments;
            int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, segments - 1);
            float t = f - i0;
            return Mathf.Lerp(curve25[i0], curve25[i0 + 1], t);
        }
    }
}
