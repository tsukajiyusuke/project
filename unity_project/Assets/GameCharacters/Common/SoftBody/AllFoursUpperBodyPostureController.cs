using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Runtime MonoBehaviour driver (DefaultExecutionOrder 11400: runs right after Animator,
    /// BEFORE VRMSpringBone & SoftBodyBreastController [12000]) that applies 3-variant
    /// all-fours posture adaptation (Cow0 chest lower, PlusXL knee-back shift + chest adjust,
    /// Cow100 bit-identical no-op) ONLY when enabled by an AllFours Animator state.
    /// Also tracks active AllFours StateMachineBehaviours across crossfades and drives
    /// post-SoftBody root-fixed cleavage plug tracking (right after StepSoftBody [12000],
    /// BEFORE GPZOpenXRContactBridge [12600]).
    /// </summary>
    [DefaultExecutionOrder(11400)]
    public class AllFoursUpperBodyPostureController : MonoBehaviour
    {
        public Animator animator;
        public SoftBodyBreastController softBody;
        public GPZOpenXRContactBridge gpz;

        [Tooltip("Activated automatically by SelfHandBreastStateBehaviour on PostureMode=2 (AllFours) states.")]
        public bool allFoursActive = false;

        [Tooltip("Variant-calibrated chest height offsets (meters).")]
        public float cow0ChestDeltaY = AllFoursUpperBodyPostureRig.DefaultCow0DeltaY;
        public float plusXlChestDeltaY = AllFoursUpperBodyPostureRig.DefaultPlusXlDeltaY;
        public float plusXlKneeBackShift = AllFoursUpperBodyPostureRig.DefaultPlusXlKneeBackShift;

        public float LastAchievedChestDeltaY { get; private set; }
        public float LastMaxArmReachRatio { get; private set; }

        public float ActiveSupineGroinZOffsetMeters { get; private set; }
        public bool SupinePlugFollowCleavage { get; private set; }
        public float SupinePlugMaxYawDeg { get; private set; } = 42.0f;
        public float LastLivePlugYawDeg { get; private set; }
        public bool HasActiveAllFoursStates => _activeStates.Count > 0;
        public bool HasRegisteredSupinePlug => _hasExplicitBaselinePlug;

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);

        private bool _hasExplicitBaselinePlug;
        private Vector3 _baselinePlugBaseW;
        private Vector3 _baselinePlugAxisW = Vector3.up;
        private Quaternion _baselinePlugRotW = Quaternion.identity;
        private float _baselinePlugLenM = 0.135f;
        private float _baselinePlugRadM = 0.017f;
        private float _baselinePushGain = 0.55f;
        private float _baselineSquishGain = 0.70f;

        private Transform _autoCapturedPlugTransform;
        private Vector3 _autoCapturedBaseW;
        private Vector3 _autoCapturedAxisW = Vector3.up;
        private Quaternion _autoCapturedRotW = Quaternion.identity;
        private bool _wasFollowingCleavage;
        private float _postureBlendWeight;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            _activeStates.Clear();
            _autoCapturedPlugTransform = null;
            _wasFollowingCleavage = false;
            _postureBlendWeight = 0f;
            LastLivePlugYawDeg = 0f;
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (gpz == null) gpz = GetComponentInChildren<GPZOpenXRContactBridge>(true);
        }

        public void SetAllFoursActive(bool active)
        {
            allFoursActive = active;
            if (!active)
            {
                LastAchievedChestDeltaY = 0f;
                LastMaxArmReachRatio = 0f;
                LastLivePlugYawDeg = 0f;
                _autoCapturedPlugTransform = null;
                _wasFollowingCleavage = false;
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
            float plugMaxYawDeg)
        {
            if (state != null)
            {
                _activeStates.Remove(state);
                _activeStates.Add(state);
            }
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
            float plugMaxYawDeg)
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
            float breastPushGain = 0.55f,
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
                if (softBody != null)
                {
                    Vector3 baseTipW = _baselinePlugBaseW + _baselinePlugAxisW * _baselinePlugLenM;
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

        private void LateUpdate()
        {
            StepAllFoursPosture();
        }

        public void StepAllFoursPosture()
        {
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

            float deltaY = AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(softBody, cow0ChestDeltaY, plusXlChestDeltaY) * _postureBlendWeight;
            float kneeBack = AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(softBody, plusXlKneeBackShift) * _postureBlendWeight;
            if (Mathf.Abs(deltaY) < 1e-5f && Mathf.Abs(kneeBack) < 1e-5f) return;

            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(
                animator, deltaY, out float achieved, out float reach, kneeBackShiftMeters: kneeBack);
            LastAchievedChestDeltaY = achieved;
            LastMaxArmReachRatio = reach;
        }

        /// <summary>
        /// Post-SoftBody hook invoked right after SoftBodyBreastController.StepSoftBody (Order 12000)
        /// and BEFORE GPZOpenXRContactBridge.LateUpdate (Order 12600).
        /// Updates the root-fixed supine vertical plug rotation and external plug capsule to track live breast cleavage.
        /// Safely no-ops when no baseline plug or runtime worldPlugTransform is present.
        /// </summary>
        public void StepPostSoftBodyPlugTracking()
        {
            if (!allFoursActive) return;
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
                pushGain = 0.55f;
                squishGain = 0.70f;
            }
            else
            {
                // No registered baseline plug (and no active PlayMode worldPlugTransform): safe no-op.
                return;
            }

            SupinePlugCleavageTracker.SolveRootFixedFollowPose(
                basePosW, baseAxisW, baseRotW, plugLenM, softBody, SupinePlugMaxYawDeg,
                out _, out Vector3 liveTipW, out Quaternion liveRotW, out float liveYawDeg);

            if (plugTf != null)
            {
                plugTf.rotation = liveRotW;
            }
            softBody.SetExternalPlugCapsule(basePosW, liveTipW, plugRadM, pushGain, squishGain);
            LastLivePlugYawDeg = liveYawDeg;
            _wasFollowingCleavage = true;
        }
    }
}
