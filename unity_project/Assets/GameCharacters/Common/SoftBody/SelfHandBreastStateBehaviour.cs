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

        [Header("GPZ Cleavage Socket Mode (Motions 1&2 = Vertical, Motions 3&4 = Normal)")]
        public CleavageSocketMode cleavageSocketMode = CleavageSocketMode.None;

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

        private SelfHandBreastRigController _cachedCtrl;

        private SelfHandBreastRigController Resolve(Animator animator)
        {
            if (_cachedCtrl == null && animator != null)
            {
                _cachedCtrl = animator.GetComponentInParent<SelfHandBreastRigController>()
                           ?? animator.GetComponentInChildren<SelfHandBreastRigController>(true);
            }
            return _cachedCtrl;
        }

        private void PushTargets(SelfHandBreastRigController ctrl)
        {
            ctrl.SetInteractionTargets(
                enableBodyFit ? bodyFitWeight : 0f,
                enableSelfHandGrab ? selfGrabWeight : 0f,
                squeezeStrength,
                liftFollowGain,
                blendSpeed,
                enableSelfHandGrab ? palmAdhesionStrength : 0f,
                enableSelfHandGrab ? underLiftHeightMeters : 0f,
                cleavageSocketMode);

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
            else
            {
                ctrl.ClearJointAngleOverrides();
            }
        }

        public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            var ctrl = Resolve(animator);
            if (ctrl == null) return;
            PushTargets(ctrl);
        }

        public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            // Re-assert while active so overlapping crossfade OnStateExit from previous state never cancels us!
            var ctrl = Resolve(animator);
            if (ctrl == null) return;
            PushTargets(ctrl);
        }

        public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            if (!clearOnStateExit) return;
            var ctrl = Resolve(animator);
            if (ctrl == null) return;
            ctrl.SetInteractionTargets(0f, 0f, 0f, 0f, blendSpeed, 0f, 0f, CleavageSocketMode.None);
            ctrl.ClearJointAngleOverrides();
            ctrl.ClearContactModeOverride();
        }
    }
}
