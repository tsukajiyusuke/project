using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable Animator StateMachineBehaviour: declaratively activates Two-Layer Coupled Under-Cup Lift
    /// and Closed-Loop Breast-Surface Hand Contact IK (with optional wrist/shoulder angle overrides)
    /// on any Animator state (e.g., Paizuri, breast-lifting, future VMD motions).
    /// Non-contact states automatically ramp weights smoothly back to 0 on exit.
    /// </summary>
    public class SelfHandBreastStateBehaviour : StateMachineBehaviour
    {
        [Header("Closed-Loop Surface Contact IK")]
        public bool enableBodyFit = true;
        [Range(0f, 1f)] public float bodyFitWeight = 1.0f;

        [Header("Two-Layer Under-Cup Breast Lift & Soft-Body Follow")]
        public bool enableSelfHandGrab = true;
        [Range(0f, 1f)] public float selfGrabWeight = 1.0f;
        [Tooltip("DC base upward support lift (meters) carrying the breast underside up onto the cupped palms.")]
        [Range(0f, 0.04f)] public float underLiftHeightMeters = 0.011f;
        [Range(0f, 1.5f)] public float squeezeStrength = 0.70f;
        [Range(0f, 2.5f)] public float liftFollowGain = 0.85f;
        [Tooltip("Palm adhesion / upward under-support strength (0..1.5).")]
        [Range(0f, 1.5f)] public float palmAdhesionStrength = 1.0f;
        [Range(1f, 30f)] public float blendSpeed = 10.0f;

        [Header("GPZ Cleavage Socket Mode (Motions 1&2 = Vertical, Motions 3&4 = Normal, 7&8 = NippleRight/Left)")]
        public CleavageSocketMode cleavageSocketMode = CleavageSocketMode.None;

        [Header("Optional External Single-Breast Two-Hand Grab (Hands Behind Head + Nipple Socket)")]
        public bool enableExternalBreastGrab = false;
        public bool externalGrabIsLeft = false;
        public bool externalGrabEnableFingerDimples = true;
        [Range(0f, 0.024f)] public float oppositeOutwardMeters = 0.013f;
        [Range(0f, 24f)] public float oppositeOutwardYawDeg = 19.0f;

        [Header("Optional All-Fours Supine Grind Posture Adaptation (PostureMode=2)")]
        public bool enableAllFoursPosture = false;
        [Range(0, 1)] public int allFoursMotionIndex = 0;
        [Tooltip("Relative groin Z offset (meters) for supine partner alignment (e.g., -0.035 shifts Milltina +35mm forward so plug tip stays inside breasts).")]
        public float supineGroinZOffsetMeters = 0.0f;
        [Tooltip("If true, root-fixed supine vertical plug tracks live breast cleavage laterally via SupinePlugCleavageTracker.")]
        public bool supinePlugFollowCleavage = false;
        [Range(0f, 55f)] public float supinePlugMaxYawDeg = 42.0f;

        [Header("Optional Supine Floor Guard (PostureMode=3)")]
        public bool enableSupineFloorGuard = false;

        [Header("Optional Supine Partner Two-Hand Breast Squeeze (PostureMode=3, MotionIndex=2: Hands Overhead)")]
        public bool enableSupinePartnerGrabSqueeze = false;
        [Range(0f, 0.020f)] public float supinePartnerBreastRideMeters = 0.0030f;

        [Header("Optional Lap (膝上, PostureMode=1, MotionIndex=0..6) W-Sit + Unified Supine Partner Mode")]
        public bool enableSeizaSupinePartner = false;
        [Range(0, 6)] public int seizaMotionIndex = 0;

        [Header("Optional Kneel (通常01系, PostureMode=0, MotionIndex=0..5) Upright 90deg + 3D Body-Contour Standing Partner Mode")]
        public bool enableKneelUprightPartner = false;
        [Range(0, 5)] public int kneelMotionIndex = 0;

        [Header("Optional Kneel02 (02系, PostureMode=0, MotionIndex=6..7) Neck-Locked Hip-Follow Standing Partner + Nipple Plug")]
        public bool enableKneel02Partner = false;
        [Range(0, 1)] public int kneel02MotionIndex = 0;

        [Header("Optional Seiza ForearmLegGrab (PostureMode=1, MotionIndex=7) Supine Forearm-Bridge Partner + Waist-Ride")]
        public bool enableForearmLegGrabPartner = false;

        [Header("Optional Supine Straddle (PostureMode=3, MotionIndex=0..2) Kneeling Straddle Partner + Horizontal Plug / Thrust")]
        public bool enableSupineStraddlePartner = false;
        [Range(0, 2)] public int supineMotionIndex = 0;

        [Header("Optional Per-State Hand/Arm Contact Mode Override")]
        public bool overrideContactMode = false;
        public HandContactMode stateContactMode = HandContactMode.BreastSurfaceSocketIK;

        [Header("Optional Per-State Wrist & Shoulder Angle Overrides (Future Motion Tuning)")]
        [Tooltip("If true, overrides the rig controller's wrist/shoulder fine-tuning angles while in this state.")]
        public bool overrideJointAngles = false;
        [Range(-35f, 45f)] public float wristDorsiflexOffsetDeg = 6.0f;
        [Range(-45f, 45f)] public float wristYawOffsetDeg = 0.0f;
        [Range(-45f, 45f)] public float wristRollOffsetDeg = 0.0f;
        [Range(-60f, 60f)] public float shoulderElbowPoleOffsetDeg = 0.0f;

        [Tooltip("If true, smoothly ramps weights back to 0 when leaving this state (unless next state sets new values).")]
        public bool clearOnStateExit = true;

        /// <summary>
        /// Set strictly around direct same-scene Animator.Play + Update(0f) jumps so OnStateExit(old)
        /// never flashes partnerInstance.SetActive(false) or tears down SupineSpringBoneFloorGuard for 1 frame
        /// before OnStateEnter(new) runs in the same Update(0f) tick.
        /// </summary>
        public static bool SuppressSameScenePartnerTeardown { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticFlags()
        {
            SuppressSameScenePartnerTeardown = false;
        }

        private SelfHandBreastRigController _cachedCtrl;
        private SoftBodyBreastController _cachedSoftBody;
        private GPZOpenXRContactBridge _cachedGpz;
        private AllFoursUpperBodyPostureController _cachedAllFours;
        private SeizaSupinePartnerController _cachedSeizaPartner;
        private KneelUprightPartnerController _cachedKneelPartner;
        private Kneel02PartnerController _cachedKneel02Partner;
        private ForearmLegGrabPartnerController _cachedForearmLegGrabPartner;
        private SupineStraddlePartnerController _cachedSupineStraddlePartner;

        private SelfHandBreastRigController Resolve(Animator animator)
        {
            if (_cachedCtrl == null && animator != null)
            {
                _cachedCtrl = animator.GetComponentInParent<SelfHandBreastRigController>()
                           ?? animator.GetComponentInChildren<SelfHandBreastRigController>(true);
            }
            if (_cachedSoftBody == null && animator != null)
            {
                _cachedSoftBody = animator.GetComponentInParent<SoftBodyBreastController>()
                               ?? animator.GetComponentInChildren<SoftBodyBreastController>(true);
            }
            if (_cachedGpz == null && animator != null)
            {
                _cachedGpz = animator.GetComponentInParent<GPZOpenXRContactBridge>()
                          ?? animator.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            }
            if (_cachedAllFours == null && animator != null)
            {
                _cachedAllFours = animator.GetComponentInParent<AllFoursUpperBodyPostureController>()
                               ?? animator.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
            }
            if (_cachedSeizaPartner == null && animator != null)
            {
                _cachedSeizaPartner = animator.GetComponentInParent<SeizaSupinePartnerController>()
                                   ?? animator.GetComponentInChildren<SeizaSupinePartnerController>(true);
            }
            if (_cachedKneelPartner == null && animator != null)
            {
                _cachedKneelPartner = animator.GetComponentInParent<KneelUprightPartnerController>()
                                   ?? animator.GetComponentInChildren<KneelUprightPartnerController>(true);
            }
            if (_cachedKneel02Partner == null && animator != null)
            {
                _cachedKneel02Partner = animator.GetComponentInParent<Kneel02PartnerController>()
                                     ?? animator.GetComponentInChildren<Kneel02PartnerController>(true);
            }
            if (_cachedForearmLegGrabPartner == null && animator != null)
            {
                _cachedForearmLegGrabPartner = animator.GetComponentInParent<ForearmLegGrabPartnerController>()
                                            ?? animator.GetComponentInChildren<ForearmLegGrabPartnerController>(true);
            }
            if (_cachedSupineStraddlePartner == null && animator != null)
            {
                _cachedSupineStraddlePartner = animator.GetComponentInParent<SupineStraddlePartnerController>()
                                            ?? animator.GetComponentInChildren<SupineStraddlePartnerController>(true);
            }
            return _cachedCtrl;
        }

        private void ClearActiveKneel02PartnerIfNeeded()
        {
            if (_cachedKneel02Partner != null && _cachedKneel02Partner.Kneel02PartnerActive)
            {
                _cachedKneel02Partner.ForceClearKneel02States(false);
            }
        }

        private void ClearActiveForearmLegGrabPartnerIfNeeded()
        {
            if (_cachedForearmLegGrabPartner != null && _cachedForearmLegGrabPartner.ForearmLegGrabActive)
            {
                _cachedForearmLegGrabPartner.ForceClearForearmLegGrabStates(false);
            }
        }

        private void ClearActiveSupineStraddlePartnerIfNeeded()
        {
            if (_cachedSupineStraddlePartner != null && _cachedSupineStraddlePartner.SupineStraddleActive)
            {
                _cachedSupineStraddlePartner.ForceClearSupineStraddleStates(false);
            }
        }

        private void ClearActiveKneelPartnerIfNeeded()
        {
            if (_cachedKneelPartner != null && _cachedKneelPartner.KneelPartnerActive)
            {
                _cachedKneelPartner.ForceClearKneelStates(false);
            }
        }

        private void ClearActiveSeizaPartnerIfNeeded()
        {
            if (_cachedSeizaPartner != null && _cachedSeizaPartner.SeizaPartnerActive)
            {
                _cachedSeizaPartner.ForceClearSeizaStates(immediateRootReset: true);
            }
        }

        private void ClearActiveAllFoursIfNeeded()
        {
            if (_cachedAllFours != null && (_cachedAllFours.HasActiveAllFoursStates || _cachedAllFours.allFoursActive))
            {
                _cachedAllFours.ForceClearAllFoursStates();
                if (_cachedSoftBody != null)
                {
                    _cachedSoftBody.ClearExternalPlugCapsule();
                    _cachedSoftBody.ClearExternalSupportSurface();
                }
                if (_cachedGpz != null) _cachedGpz.SetExternalUndersideSquishPlane(false);
            }
        }

        private void SyncSupineFloorGuardOwnership(SelfHandBreastRigController ctrl, Animator animator, int layerIndex)
        {
            if (enableSupineFloorGuard)
            {
                ctrl.RegisterSupineFloorGuardOwner(this);
            }
            else if (animator == null || !animator.IsInTransition(layerIndex))
            {
                ctrl.ClearAllSupineFloorGuardOwners();
            }
        }

        private void PushTargets(SelfHandBreastRigController ctrl, Animator animator, int layerIndex, float stateNormTime = 0f, bool isEnteringOrDestinationState = true)
        {
            if (isEnteringOrDestinationState)
                ctrl.NotifyStateBehaviourActive(this);

            if (enableSupinePartnerGrabSqueeze)
            {
                if (isEnteringOrDestinationState) { ClearActiveAllFoursIfNeeded(); ClearActiveSeizaPartnerIfNeeded(); ClearActiveKneelPartnerIfNeeded(); ClearActiveKneel02PartnerIfNeeded(); ClearActiveForearmLegGrabPartnerIfNeeded(); }
                ctrl.SetInteractionTargets(0f, 0f, 0f, 0f, blendSpeed, 0f, 0f, cleavageSocketMode);
                SyncSupineFloorGuardOwnership(ctrl, animator, layerIndex);
                ctrl.ClearContactModeOverride();
                ctrl.ClearJointAngleOverrides();
                if (_cachedSoftBody != null)
                {
                    float xlT = Mathf.Clamp01((_cachedSoftBody.rigTuning.collisionRadius - 0.072f) / 0.008f);
                    float gatherM = Mathf.Lerp(0.0185f, 0.0135f, xlT);
                    float yawDeg = Mathf.Lerp(20.0f, 17.0f, xlT);
                    float latSq = Mathf.Lerp(0.090f, 0.105f, xlT);
                    float minSepScale = Mathf.Lerp(0.52f, 0.62f, xlT);
                    float ph = stateNormTime - Mathf.Floor(stateNormTime);
                    float ang = ph * Mathf.PI * 2f;
                    float u = Mathf.Clamp((Mathf.Sin(ang) + 0.12f * Mathf.Sin(2f * ang)) / 1.045f, -1f, 1f);
                    var hold = new ExternalBreastHoldParams
                    {
                        weight = 1.0f,
                        liftMeters = 0.011f + u * supinePartnerBreastRideMeters,
                        pitchUpDeg = 7.0f + u * 1.0f,
                        inwardGatherMeters = gatherM,
                        inwardYawDeg = yawDeg,
                        forwardShiftMeters = u * 0.0015f,
                        lateralSqueeze = latSq,
                        verticalFullness = 0.065f,
                        inertiaDampFactor = 0.72f,
                        worldHoldCompliance = 0f,
                        gravitySupportWeight = 1.0f
                    };
                    _cachedSoftBody.SetExternalBreastHold(true, hold);
                    _cachedSoftBody.SetExternalBreastHold(false, hold);
                    _cachedSoftBody.SetExtraUnderSupportCradle(0f, 0f, gatherM * 0.65f, yawDeg * 0.50f, minSepScale, latSq * 0.35f);
                }
                if (_cachedGpz != null)
                {
                    _cachedGpz.SetExternalTwoHandBreastGrab(false);
                    _cachedGpz.activeSocketMode = cleavageSocketMode;
                }
                if (enableSupineStraddlePartner && _cachedSupineStraddlePartner != null)
                {
                    _cachedSupineStraddlePartner.SyncSupineStraddleStateUpdate(this, supineMotionIndex, stateNormTime);
                    if (!Application.isPlaying)
                    {
                        _cachedSupineStraddlePartner.StepPreSoftBody();
                    }
                }
                return;
            }

            if (enableAllFoursPosture)
            {
                if (isEnteringOrDestinationState) { ClearActiveSeizaPartnerIfNeeded(); ClearActiveKneelPartnerIfNeeded(); ClearActiveKneel02PartnerIfNeeded(); ClearActiveForearmLegGrabPartnerIfNeeded(); ClearActiveSupineStraddlePartnerIfNeeded(); }
                if (_cachedAllFours != null)
                {
                    _cachedAllFours.SyncAllFoursStateUpdate(
                        this, supineGroinZOffsetMeters, supinePlugFollowCleavage, supinePlugMaxYawDeg, allFoursMotionIndex);
                    if (!Application.isPlaying)
                    {
                        _cachedAllFours.StepAllFoursPosture();
                    }
                }
                if (_cachedSoftBody != null) _cachedSoftBody.ClearExternalBreastHolds();
                if (_cachedGpz != null)
                {
                    _cachedGpz.SetExternalTwoHandBreastGrab(false);
                    _cachedGpz.activeSocketMode = cleavageSocketMode;
                }
                ctrl.SetInteractionTargets(0f, 0f, 0f, 0f, blendSpeed, 0f, 0f, cleavageSocketMode);
                if (animator == null || !animator.IsInTransition(layerIndex))
                    ctrl.ClearAllSupineFloorGuardOwners();
                ctrl.ClearContactModeOverride();
                ctrl.ClearJointAngleOverrides();
                return;
            }

            if (isEnteringOrDestinationState)
            {
                ClearActiveAllFoursIfNeeded();
                if (!enableSeizaSupinePartner) ClearActiveSeizaPartnerIfNeeded();
                if (!enableKneelUprightPartner) ClearActiveKneelPartnerIfNeeded();
                if (!enableKneel02Partner) ClearActiveKneel02PartnerIfNeeded();
                if (!enableForearmLegGrabPartner) ClearActiveForearmLegGrabPartnerIfNeeded();
                if (!enableSupineStraddlePartner) ClearActiveSupineStraddlePartnerIfNeeded();
            }

            if (enableExternalBreastGrab)
            {
                ctrl.SetInteractionTargets(0f, 0f, 0f, 0f, blendSpeed, 0f, 0f, cleavageSocketMode);
                if (animator == null || !animator.IsInTransition(layerIndex))
                    ctrl.ClearAllSupineFloorGuardOwners();
                ctrl.ClearContactModeOverride();
                ctrl.ClearJointAngleOverrides();
                if (_cachedSoftBody != null)
                {
                    _cachedSoftBody.SetExternalBreastHold(externalGrabIsLeft, ExternalBreastHoldParams.CreateTwoHandLiftDefault(1.0f));
                    _cachedSoftBody.SetExternalBreastHold(!externalGrabIsLeft, ExternalBreastHoldParams.CreateOutwardClearanceSpread(oppositeOutwardMeters, oppositeOutwardYawDeg, 1.0f));
                }
                if (_cachedGpz != null)
                {
                    _cachedGpz.SetExternalTwoHandBreastGrab(true, externalGrabIsLeft, 1.0f, externalGrabEnableFingerDimples);
                    _cachedGpz.activeSocketMode = cleavageSocketMode;
                }
                if (enableKneel02Partner && _cachedKneel02Partner != null)
                {
                    _cachedKneel02Partner.SyncKneel02StateUpdate(this, kneel02MotionIndex, stateNormTime);
                }
                return;
            }

            if (_cachedSoftBody != null)
                _cachedSoftBody.ClearExternalBreastHolds();
            if (_cachedGpz != null)
                _cachedGpz.SetExternalTwoHandBreastGrab(false);

            ctrl.SetInteractionTargets(
                enableBodyFit ? bodyFitWeight : 0f,
                enableSelfHandGrab ? selfGrabWeight : 0f,
                squeezeStrength,
                liftFollowGain,
                blendSpeed,
                enableSelfHandGrab ? palmAdhesionStrength : 0f,
                enableSelfHandGrab ? underLiftHeightMeters : 0f,
                cleavageSocketMode);
            SyncSupineFloorGuardOwnership(ctrl, animator, layerIndex);

            if (overrideContactMode)
                ctrl.SetContactModeOverride(true, stateContactMode);
            else
                ctrl.ClearContactModeOverride();

            if (overrideJointAngles)
            {
                ctrl.SetJointAngleOverrides(
                    true,
                    wristDorsiflexOffsetDeg,
                    wristYawOffsetDeg,
                    wristRollOffsetDeg,
                    shoulderElbowPoleOffsetDeg);
            }
            else if (!enableSeizaSupinePartner)
            {
                ctrl.ClearJointAngleOverrides();
            }

            if (enableSeizaSupinePartner && _cachedSeizaPartner != null)
            {
                _cachedSeizaPartner.SyncSeizaStateUpdate(this, seizaMotionIndex);
                if (!Application.isPlaying)
                {
                    _cachedSeizaPartner.StepPreSoftBody(0f);
                }
            }
            if (enableKneelUprightPartner && _cachedKneelPartner != null)
            {
                _cachedKneelPartner.SyncKneelStateUpdate(this, kneelMotionIndex, stateNormTime);
                if (!Application.isPlaying)
                {
                    _cachedKneelPartner.StepPreSoftBody(0f);
                }
            }
            if (enableForearmLegGrabPartner && _cachedForearmLegGrabPartner != null)
            {
                _cachedForearmLegGrabPartner.SyncForearmLegGrabStateUpdate(this, stateNormTime);
                if (!Application.isPlaying)
                {
                    _cachedForearmLegGrabPartner.StepPreSoftBody();
                }
            }
            if (enableSupineStraddlePartner && _cachedSupineStraddlePartner != null)
            {
                _cachedSupineStraddlePartner.SyncSupineStraddleStateUpdate(this, supineMotionIndex, stateNormTime);
                if (!Application.isPlaying)
                {
                    _cachedSupineStraddlePartner.StepPreSoftBody();
                }
            }
        }

        public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            var ctrl = Resolve(animator);
            if (ctrl == null) return;
            // Clear stale cross-motion latches & palm anchors BEFORE registering/pushing the incoming state
            // so outgoing motions (e.g. M1..M6, Kneel) never bleed into the incoming motion (e.g. Lap M7 Hasami).
            bool stateChanged = ctrl.ActiveStateBehaviourOwner != this;
            if (stateChanged)
            {
                if (_cachedSoftBody != null)
                    _cachedSoftBody.ResetMotionTransitionState(clearPreseeded: !SuppressSameScenePartnerTeardown);
                ctrl.ResetTransitionLatches();
            }
            // Immediately clear any OTHER partner controller that does NOT belong to the incoming state
            // (crucial when SuppressSameScenePartnerTeardown skips OnStateExit, e.g. Lap M1..M7 <-> M8 ForearmLegGrab!).
            if (!enableKneel02Partner && _cachedKneel02Partner != null && _cachedKneel02Partner.Kneel02PartnerActive)
                _cachedKneel02Partner.ForceClearKneel02States(resetBaseline: false);
            if (!enableSeizaSupinePartner && _cachedSeizaPartner != null && _cachedSeizaPartner.SeizaPartnerActive)
                _cachedSeizaPartner.ForceClearSeizaStates(immediateRootReset: SuppressSameScenePartnerTeardown);
            if (!enableForearmLegGrabPartner && _cachedForearmLegGrabPartner != null && _cachedForearmLegGrabPartner.ForearmLegGrabActive)
                _cachedForearmLegGrabPartner.ForceClearForearmLegGrabStates(immediate: false);
            if (!enableKneelUprightPartner && _cachedKneelPartner != null && _cachedKneelPartner.KneelPartnerActive)
                _cachedKneelPartner.ForceClearKneelStates(immediate: false);
            if (!enableAllFoursPosture && _cachedAllFours != null && (_cachedAllFours.allFoursActive || _cachedAllFours.HasActiveAllFoursStates))
                _cachedAllFours.ForceClearAllFoursStates();
            if (!enableSupineStraddlePartner && _cachedSupineStraddlePartner != null && _cachedSupineStraddlePartner.SupineStraddleActive)
                _cachedSupineStraddlePartner.ForceClearSupineStraddleStates(immediate: false);
            if (enableAllFoursPosture && _cachedAllFours != null)
            {
                _cachedAllFours.RegisterAllFoursStateEnter(
                    this, supineGroinZOffsetMeters, supinePlugFollowCleavage, supinePlugMaxYawDeg, allFoursMotionIndex);
            }
            if (enableSeizaSupinePartner && _cachedSeizaPartner != null)
            {
                _cachedSeizaPartner.RegisterSeizaStateEnter(this, seizaMotionIndex);
            }
            if (enableKneelUprightPartner && _cachedKneelPartner != null)
            {
                _cachedKneelPartner.RegisterKneelStateEnter(this, kneelMotionIndex, stateInfo.normalizedTime);
            }
            if (enableKneel02Partner && _cachedKneel02Partner != null)
            {
                _cachedKneel02Partner.RegisterKneel02StateEnter(this, kneel02MotionIndex, stateInfo.normalizedTime);
            }
            if (enableForearmLegGrabPartner && _cachedForearmLegGrabPartner != null)
            {
                _cachedForearmLegGrabPartner.RegisterForearmLegGrabStateEnter(this, stateInfo.normalizedTime);
            }
            if (enableSupineStraddlePartner && _cachedSupineStraddlePartner != null)
            {
                _cachedSupineStraddlePartner.RegisterSupineStraddleStateEnter(this, supineMotionIndex, stateInfo.normalizedTime);
            }
            PushTargets(ctrl, animator, layerIndex, stateInfo.normalizedTime, isEnteringOrDestinationState: true);
            if (stateChanged)
                ctrl.SnapInteractionTargetsNow();
        }

        public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            // Re-assert while active so overlapping crossfade OnStateExit from previous state never cancels us!
            // During a transition, skip the outgoing state so it never overwrites the incoming destination state's targets.
            var ctrl = Resolve(animator);
            if (ctrl == null) return;
            bool isDest = true;
            if (animator != null && animator.IsInTransition(layerIndex))
            {
                var nextInfo = animator.GetNextAnimatorStateInfo(layerIndex);
                if (nextInfo.fullPathHash != 0 && nextInfo.fullPathHash != stateInfo.fullPathHash)
                    return;
                isDest = (nextInfo.fullPathHash == stateInfo.fullPathHash);
            }
            PushTargets(ctrl, animator, layerIndex, stateInfo.normalizedTime, isEnteringOrDestinationState: isDest);
        }

        public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            var ctrl = Resolve(animator);
            if (SuppressSameScenePartnerTeardown)
            {
                // Same-scene direct motion jump: OnStateEnter(new) handles any cross-controller cleanup in the same
                // tick, so skip partner SetActive(false) / FloorGuard teardown / HandRig zeroing to eliminate 1-frame flicker!
                return;
            }
            bool isLastAllFoursState = true;
            if (enableAllFoursPosture && _cachedAllFours != null)
            {
                isLastAllFoursState = _cachedAllFours.UnregisterAllFoursStateExit(this);
            }
            if (enableSeizaSupinePartner && _cachedSeizaPartner != null)
            {
                _cachedSeizaPartner.UnregisterSeizaStateExit(this);
            }
            if (enableKneelUprightPartner && _cachedKneelPartner != null)
            {
                _cachedKneelPartner.UnregisterKneelStateExit(this);
            }
            if (enableKneel02Partner && _cachedKneel02Partner != null)
            {
                _cachedKneel02Partner.UnregisterKneel02StateExit(this);
            }
            if (enableForearmLegGrabPartner && _cachedForearmLegGrabPartner != null)
            {
                _cachedForearmLegGrabPartner.UnregisterForearmLegGrabStateExit(this);
            }
            if (enableSupineStraddlePartner && _cachedSupineStraddlePartner != null)
            {
                _cachedSupineStraddlePartner.UnregisterSupineStraddleStateExit(this);
            }
            if (enableSupineFloorGuard && ctrl != null)
            {
                ctrl.UnregisterSupineFloorGuardOwner(this);
            }

            bool isCurrentOwner = ctrl == null || ctrl.ActiveStateBehaviourOwner == null || ctrl.ActiveStateBehaviourOwner == this;
            if (ctrl != null)
            {
                ctrl.NotifyStateBehaviourExit(this);
            }

            if (!clearOnStateExit) return;

            bool keepActiveAllFours = enableAllFoursPosture && !isLastAllFoursState;

            if (!keepActiveAllFours && isCurrentOwner && ctrl != null)
            {
                ctrl.SetInteractionTargets(0f, 0f, 0f, 0f, blendSpeed, 0f, 0f, CleavageSocketMode.None);
                ctrl.ClearJointAngleOverrides();
                ctrl.ClearContactModeOverride();
            }
            if ((enableExternalBreastGrab || enableSupinePartnerGrabSqueeze) && isCurrentOwner)
            {
                if (_cachedSoftBody != null)
                {
                    _cachedSoftBody.ClearExternalBreastHolds();
                    if (enableSupinePartnerGrabSqueeze)
                        _cachedSoftBody.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                }
                if (_cachedGpz != null) _cachedGpz.SetExternalTwoHandBreastGrab(false);
            }
            if (enableAllFoursPosture && isLastAllFoursState)
            {
                if (_cachedAllFours != null) _cachedAllFours.SetAllFoursActive(false);
                if (_cachedSoftBody != null)
                {
                    _cachedSoftBody.ClearExternalPlugCapsule();
                    _cachedSoftBody.ClearExternalSupportSurface();
                }
                if (_cachedGpz != null) _cachedGpz.SetExternalUndersideSquishPlane(false);
            }
        }
    }
}
