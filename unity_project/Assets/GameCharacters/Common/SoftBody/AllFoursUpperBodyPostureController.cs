using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Runtime MonoBehaviour driver (DefaultExecutionOrder 11400: runs right after Animator,
    /// BEFORE VRMSpringBone & SoftBodyBreastController [12000]) that applies 3-variant
    /// all-fours posture adaptation (Cow0 chest lower, PlusXL knee-back shift + chest adjust,
    /// Cow100 bit-identical no-op) ONLY when enabled by an AllFours Animator state.
    /// </summary>
    [DefaultExecutionOrder(11400)]
    public class AllFoursUpperBodyPostureController : MonoBehaviour
    {
        public Animator animator;
        public SoftBodyBreastController softBody;

        [Tooltip("Activated automatically by SelfHandBreastStateBehaviour on PostureMode=2 (AllFours) states.")]
        public bool allFoursActive = false;

        [Tooltip("Variant-calibrated chest height offsets (meters).")]
        public float cow0ChestDeltaY = AllFoursUpperBodyPostureRig.DefaultCow0DeltaY;
        public float plusXlChestDeltaY = AllFoursUpperBodyPostureRig.DefaultPlusXlDeltaY;
        public float plusXlKneeBackShift = AllFoursUpperBodyPostureRig.DefaultPlusXlKneeBackShift;

        public float LastAchievedChestDeltaY { get; private set; }
        public float LastMaxArmReachRatio { get; private set; }

        private void Awake()
        {
            CacheReferences();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
        }

        public void SetAllFoursActive(bool active)
        {
            allFoursActive = active;
            if (!active)
            {
                LastAchievedChestDeltaY = 0f;
                LastMaxArmReachRatio = 0f;
            }
        }

        private void LateUpdate()
        {
            StepAllFoursPosture();
        }

        public void StepAllFoursPosture()
        {
            if (!allFoursActive) return;
            if (animator == null || softBody == null) CacheReferences();
            if (animator == null || !animator.isHuman || softBody == null) return;

            float deltaY = AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(softBody, cow0ChestDeltaY, plusXlChestDeltaY);
            float kneeBack = AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(softBody, plusXlKneeBackShift);
            if (Mathf.Abs(deltaY) < 1e-5f && Mathf.Abs(kneeBack) < 1e-5f) return;

            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(
                animator, deltaY, out float achieved, out float reach, kneeBackShiftMeters: kneeBack);
            LastAchievedChestDeltaY = achieved;
            LastMaxArmReachRatio = reach;
        }
    }
}
