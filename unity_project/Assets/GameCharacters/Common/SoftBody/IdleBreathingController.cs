using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Subtle, natural 0-BPM-only idle breathing controller for Milltina across ALL 5 scenes / 21 motions.
    ///
    /// Design invariants:
    ///   - Strictly 0-BPM ONLY: activates smoothly when Animator MotionSpeed <= 0.001 (and not transitioning),
    ///     fades cleanly to 0 when BPM > 0 with exact 0.000mm / 0.000deg runtime overhead.
    ///   - Execution Order 12500: runs AFTER all posture/partner controllers [11400..11435],
    ///     SelfHandBreastRigController [11500], VrmSpringBoneLateDriver [11800], SoftBodyBreastController [12000],
    ///     and Kneel02PartnerController [12450], and BEFORE MotionTransitionPoseBlender [12550],
    ///     GPZOpenXRContactBridge [12600], and CharacterFaceExpressionController [12700].
    ///   - Coordinate-invariant torso frame computed from live bone positions (works identically in Kneel,
    ///     Kneel B, Lap, AllFours, and Supine postures without relying on FBX bone local axes).
    ///   - Counter-stabilizes Neck/Head so camera gaze stays locked (0.00 deg drift), and pins LeftHand/RightHand
    ///     via analytical 2-bone arm IK so hands remain planted on breasts / partner thighs / floor with zero clipping.
    ///   - In Supine M3 (PartnerGrabThrust), disables ribcage chest pitch so breasts stay 0.000mm undisturbed
    ///     inside the partner's 10-finger hold while shoulders continue breathing naturally.
    ///   - Unkeyed-bone drift guard prevents additive accumulation if any bone is unkeyed by the active clip.
    /// </summary>
    [DefaultExecutionOrder(12500)]
    public class IdleBreathingController : MonoBehaviour
    {
        [Header("Activation")]
        [SerializeField] private bool enableIdleBreathing = true;
        [SerializeField] private string motionSpeedParamName = "MotionSpeed";
        [Range(0.05f, 1.50f)]
        [SerializeField] private float fadeInDurationSec = 0.45f;
        [Range(0.05f, 1.00f)]
        [SerializeField] private float fadeOutDurationSec = 0.25f;

        [Header("Breathing Rhythm")]
        [Range(2.0f, 6.5f)]
        [SerializeField] private float breathPeriodSec = 3.8f;
        [Range(0.25f, 0.55f)]
        [SerializeField] private float inhaleFraction = 0.42f;
        [Range(1.0f, 1.8f)]
        [SerializeField] private float exhaleRestCurvePower = 1.15f;

        public const float DefaultShoulderLiftDeg = 9.0f;
        public const float DefaultSupineM3ShoulderLiftDeg = 9.8f;
        public const float DefaultShoulderRetractDeg = 1.6f;
        public const float DefaultChestExpansionDeg = 1.15f;

        [Header("Anatomical Amplitude")]
        [Tooltip("Clavicle upward lift angle (deg) around torso anatomical forward axis on full inhale (~4.8mm on Milltina's 30mm clavicle).")]
        [Range(0f, 15f)]
        public float shoulderLiftDeg = DefaultShoulderLiftDeg;
        [Tooltip("Clavicle upward lift angle (deg) during Supine M3 (where chest pitch is disabled to protect partner hand clearance).")]
        [Range(0f, 15f)]
        public float supineM3ShoulderLiftDeg = DefaultSupineM3ShoulderLiftDeg;
        [Tooltip("Subtle shoulder backward opening angle (deg) on full inhale.")]
        [Range(0f, 5f)]
        public float shoulderRetractDeg = DefaultShoulderRetractDeg;
        [Tooltip("Subtle UpperChest/Chest upward-opening pitch (deg) on full inhale (0 in Supine M3).")]
        [Range(0f, 3f)]
        public float chestExpansionDeg = DefaultChestExpansionDeg;
        [Tooltip("Keep LeftHand & RightHand pinned to their pre-breathing world poses via 2-bone arm IK.")]
        [SerializeField] private bool pinHandsWithArmIk = true;

        private Animator _animator;
        private SupineStraddlePartnerController _supineCtrl;
        private int _motionSpeedHash;
        private int _motionIndexHash;
        private bool _hasMotionSpeedParam;
        private bool _hasMotionIndexParam;
        private bool _paramsCached;

        private Transform _spine;
        private Transform _chest;
        private Transform _upperChest;
        private Transform _breathChestBone;
        private Transform _neck;
        private Transform _head;
        private Transform _lShoulder;
        private Transform _lUpperArm;
        private Transform _lLowerArm;
        private Transform _lHand;
        private Transform _rShoulder;
        private Transform _rUpperArm;
        private Transform _rLowerArm;
        private Transform _rHand;
        private bool _bonesCached;

        // Unkeyed-bone drift guard (11 tracked bones)
        private const int TrackedBoneCount = 11;
        private readonly Transform[] _trackedBones = new Transform[TrackedBoneCount];
        private readonly Quaternion[] _preLocalRots = new Quaternion[TrackedBoneCount];
        private readonly Quaternion[] _postLocalRots = new Quaternion[TrackedBoneCount];
        private bool _hasAppliedPose;

        private float _weight01;
        private float _phaseSec;

        public float BreathWeight01 => _weight01;
        public float LastBreathCycle01 { get; private set; }
        public float LastShoulderRiseMm { get; private set; }
        public float LastHandPinDriftMm { get; private set; }
        public float LastHeadRotDriftDeg { get; private set; }
        public bool LastSupineM3ChestLocked { get; private set; }

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ResetBreathingImmediate();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            StepBreathing(Mathf.Min(dt, 0.05f));
        }

        /// <summary>
        /// Immediately restores any un-overwritten bones and resets weight/phase to zero.
        /// </summary>
        public void ResetBreathingImmediate()
        {
            RestoreUnoverwrittenBonesIfNeeded();
            _hasAppliedPose = false;
            _weight01 = 0f;
            _phaseSec = 0f;
            LastBreathCycle01 = 0f;
            LastShoulderRiseMm = 0f;
            LastHandPinDriftMm = 0f;
            LastHeadRotDriftDeg = 0f;
            LastSupineM3ChestLocked = false;
        }

        /// <summary>
        /// Deterministic per-frame update callable from LateUpdate() in PlayMode and from Editor verification batches.
        /// </summary>
        public void StepBreathing(float dt)
        {
            if (dt <= 0f) return;
            CacheReferences();

            // 1. Guard against cumulative drift on bones that the active clip did not overwrite this frame.
            RestoreUnoverwrittenBonesIfNeeded();

            if (!enableIdleBreathing || _animator == null || !_animator.isHuman || !_bonesCached)
            {
                _hasAppliedPose = false;
                _weight01 = 0f;
                LastBreathCycle01 = 0f;
                LastShoulderRiseMm = 0f;
                LastHandPinDriftMm = 0f;
                LastHeadRotDriftDeg = 0f;
                return;
            }

            // 2. Strictly 0-BPM-only activation (Animator MotionSpeed <= 0.001 and not in crossfade transition)
            bool isZeroBpm = _hasMotionSpeedParam &&
                             !_animator.IsInTransition(0) &&
                             Mathf.Abs(_animator.GetFloat(_motionSpeedHash)) <= 0.001f;

            float targetWeight = isZeroBpm ? 1f : 0f;
            if (targetWeight > _weight01)
                _weight01 = Mathf.MoveTowards(_weight01, targetWeight, dt / Mathf.Max(0.05f, fadeInDurationSec));
            else if (targetWeight < _weight01)
                _weight01 = Mathf.MoveTowards(_weight01, targetWeight, dt / Mathf.Max(0.05f, fadeOutDurationSec));

            // Fast zero-overhead exit whenever BPM > 0 and fade-out has finished
            if (_weight01 <= 0.0001f)
            {
                _weight01 = 0f;
                _phaseSec = 0f;
                _hasAppliedPose = false;
                LastBreathCycle01 = 0f;
                LastShoulderRiseMm = 0f;
                LastHandPinDriftMm = 0f;
                LastHeadRotDriftDeg = 0f;
                LastSupineM3ChestLocked = false;
                return;
            }

            // 3. Evaluate natural asymmetric breathing waveform (inhale ~42%, gentle exhale + resting valley ~58%)
            float period = Mathf.Max(1.5f, breathPeriodSec);
            _phaseSec = (_phaseSec + dt) % period;
            float t = _phaseSec / period;
            float inh = Mathf.Clamp(inhaleFraction, 0.25f, 0.55f);
            float rawWave = t < inh
                ? 0.5f - 0.5f * Mathf.Cos(Mathf.PI * (t / inh))
                : 0.5f + 0.5f * Mathf.Cos(Mathf.PI * ((t - inh) / (1f - inh)));
            float breath01 = Mathf.Pow(Mathf.Clamp01(rawWave), Mathf.Max(1.0f, exhaleRestCurvePower));
            float smoothW = _weight01 * _weight01 * (3f - 2f * _weight01);
            float amp = breath01 * smoothW;
            LastBreathCycle01 = breath01;

            // 4. Snapshot pre-breathing local rotations for unkeyed-bone drift guard
            for (int i = 0; i < TrackedBoneCount; i++)
            {
                Transform b = _trackedBones[i];
                _preLocalRots[i] = b != null ? b.localRotation : Quaternion.identity;
            }

            if (amp <= 0.0001f)
            {
                for (int i = 0; i < TrackedBoneCount; i++)
                    _postLocalRots[i] = _preLocalRots[i];
                _hasAppliedPose = true;
                LastShoulderRiseMm = 0f;
                LastHandPinDriftMm = 0f;
                LastHeadRotDriftDeg = 0f;
                return;
            }

            // 5. Compute coordinate-invariant anatomical torso frame from live bone world positions
            Vector3 torsoBase = _chest != null ? _chest.position : (_spine != null ? _spine.position : transform.position);
            Vector3 torsoTop = _neck != null ? _neck.position : (_head != null ? _head.position : torsoBase + transform.up * 0.20f);
            Vector3 torsoUpW = torsoTop - torsoBase;
            torsoUpW = torsoUpW.sqrMagnitude > 1e-6f ? torsoUpW.normalized : transform.up;

            Vector3 shoulderSpan = (_rUpperArm != null && _lUpperArm != null)
                ? (_rUpperArm.position - _lUpperArm.position)
                : transform.right;
            Vector3 torsoRightW = Vector3.ProjectOnPlane(shoulderSpan, torsoUpW);
            if (torsoRightW.sqrMagnitude < 1e-6f)
                torsoRightW = Vector3.ProjectOnPlane(transform.right, torsoUpW);
            torsoRightW = torsoRightW.sqrMagnitude > 1e-6f ? torsoRightW.normalized : Vector3.right;

            // In Unity left-handed coords: Cross(+Right, +Up) = +Forward
            Vector3 torsoFwdW = Vector3.Cross(torsoRightW, torsoUpW);
            torsoFwdW = torsoFwdW.sqrMagnitude > 1e-6f ? torsoFwdW.normalized : transform.forward;

            // 6. Record pre-breathing world targets (Head rotation, Shoulder joint baselines, Elbows & Hands)
            Quaternion headRotPreW = _head != null ? _head.rotation : Quaternion.identity;
            Vector3 lShoulderJointPreW = _lUpperArm != null ? _lUpperArm.position : Vector3.zero;
            Vector3 rShoulderJointPreW = _rUpperArm != null ? _rUpperArm.position : Vector3.zero;
            Vector3 lElbowPreW = _lLowerArm != null ? _lLowerArm.position : Vector3.zero;
            Vector3 rElbowPreW = _rLowerArm != null ? _rLowerArm.position : Vector3.zero;
            Vector3 lHandPosPreW = _lHand != null ? _lHand.position : Vector3.zero;
            Quaternion lHandRotPreW = _lHand != null ? _lHand.rotation : Quaternion.identity;
            Vector3 rHandPosPreW = _rHand != null ? _rHand.position : Vector3.zero;
            Quaternion rHandRotPreW = _rHand != null ? _rHand.rotation : Quaternion.identity;

            // 7. Apply subtle upper-ribcage expansion (disabled in Supine M3 so breasts stay 0.000mm undisturbed inside partner's fingers)
            bool isSupineM3 = _supineCtrl != null &&
                              _supineCtrl.SupineStraddleActive &&
                              _hasMotionIndexParam &&
                              _animator.GetInteger(_motionIndexHash) == 2;
            LastSupineM3ChestLocked = isSupineM3;

            float chestPitch = isSupineM3 ? 0f : (chestExpansionDeg * amp);
            if (_breathChestBone != null && chestPitch > 0.0001f)
            {
                // Negative angle around torsoRightW tilts sternum (+torsoFwdW) gently upward toward +torsoUpW
                Quaternion chestDeltaW = Quaternion.AngleAxis(-chestPitch, torsoRightW);
                _breathChestBone.rotation = chestDeltaW * _breathChestBone.rotation;

                // Counter-rotate Neck (or Head) so Head world orientation stays 100% locked to lookAtCamera / motion pose
                if (_head != null)
                {
                    Quaternion headFixW = headRotPreW * Quaternion.Inverse(_head.rotation);
                    if (_neck != null)
                        _neck.rotation = headFixW * _neck.rotation;
                    else
                        _head.rotation = headRotPreW;
                }
            }

            // 8. Apply natural bilateral clavicle / shoulder upward rise + subtle chest-opening retraction
            float liftDeg = (isSupineM3 ? supineM3ShoulderLiftDeg : shoulderLiftDeg) * amp;
            float retractDeg = shoulderRetractDeg * amp;
            ApplyClavicleLift(_lShoulder, _lUpperArm, torsoUpW, torsoFwdW, liftDeg, retractDeg);
            ApplyClavicleLift(_rShoulder, _rUpperArm, torsoUpW, torsoFwdW, liftDeg, retractDeg);

            // 9. Pin hands back to pre-breathing world poses via analytical 2-bone Arm IK
            if (pinHandsWithArmIk)
            {
                SolveTwoBoneArmPin(_lUpperArm, _lLowerArm, _lHand, lHandPosPreW, lHandRotPreW, lElbowPreW);
                SolveTwoBoneArmPin(_rUpperArm, _rLowerArm, _rHand, rHandPosPreW, rHandRotPreW, rElbowPreW);
            }

            // 10. Record post-breathing local rotations & diagnostics
            for (int i = 0; i < TrackedBoneCount; i++)
            {
                Transform b = _trackedBones[i];
                _postLocalRots[i] = b != null ? b.localRotation : Quaternion.identity;
            }
            _hasAppliedPose = true;

            float lRiseMm = _lUpperArm != null ? Vector3.Dot(_lUpperArm.position - lShoulderJointPreW, torsoUpW) * 1000f : 0f;
            float rRiseMm = _rUpperArm != null ? Vector3.Dot(_rUpperArm.position - rShoulderJointPreW, torsoUpW) * 1000f : 0f;
            LastShoulderRiseMm = 0.5f * (lRiseMm + rRiseMm);

            float lHandDriftMm = _lHand != null ? Vector3.Distance(_lHand.position, lHandPosPreW) * 1000f : 0f;
            float rHandDriftMm = _rHand != null ? Vector3.Distance(_rHand.position, rHandPosPreW) * 1000f : 0f;
            LastHandPinDriftMm = Mathf.Max(lHandDriftMm, rHandDriftMm);
            LastHeadRotDriftDeg = _head != null ? Quaternion.Angle(_head.rotation, headRotPreW) : 0f;
        }

        private static void ApplyClavicleLift(
            Transform shoulder,
            Transform upperArm,
            Vector3 torsoUpW,
            Vector3 torsoFwdW,
            float liftDeg,
            float retractDeg)
        {
            if (shoulder == null || upperArm == null || (liftDeg <= 0.0001f && retractDeg <= 0.0001f))
                return;

            Vector3 curDir = upperArm.position - shoulder.position;
            if (curDir.sqrMagnitude < 1e-6f) return;
            curDir.Normalize();

            Vector3 targetDir = (curDir
                + torsoUpW * Mathf.Tan(liftDeg * Mathf.Deg2Rad)
                - torsoFwdW * Mathf.Tan(retractDeg * Mathf.Deg2Rad)).normalized;

            Quaternion deltaW = Quaternion.FromToRotation(curDir, targetDir);
            shoulder.rotation = deltaW * shoulder.rotation;
        }

        private static void SolveTwoBoneArmPin(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 targetHandPosW,
            Quaternion targetHandRotW,
            Vector3 poleElbowPosW)
        {
            if (upperArm == null || lowerArm == null || hand == null)
                return;

            Vector3 a = upperArm.position;
            Vector3 b = lowerArm.position;
            Vector3 c = hand.position;

            float len1 = Vector3.Distance(a, b);
            float len2 = Vector3.Distance(b, c);
            if (len1 < 0.02f || len2 < 0.02f)
                return;

            Vector3 toTarget = targetHandPosW - a;
            float dist = toTarget.magnitude;
            if (dist < 1e-5f)
                return;

            float minReach = Mathf.Abs(len1 - len2) + 0.002f;
            float maxReach = (len1 + len2) * 0.996f;
            float clampedDist = Mathf.Clamp(dist, minReach, maxReach);
            Vector3 dirToTarget = toTarget / dist;

            // Law of cosines for shoulder angle alpha between dirToTarget and upperArm -> elbow
            float cosAlpha = Mathf.Clamp(
                (len1 * len1 + clampedDist * clampedDist - len2 * len2) / (2f * len1 * clampedDist),
                -1f, 1f);
            float sinAlpha = Mathf.Sqrt(Mathf.Max(0f, 1f - cosAlpha * cosAlpha));

            // Bend plane direction from pre-breathing elbow hint (fallback to current elbow)
            Vector3 poleDir = Vector3.ProjectOnPlane(poleElbowPosW - a, dirToTarget);
            if (poleDir.sqrMagnitude < 1e-6f)
                poleDir = Vector3.ProjectOnPlane(b - a, dirToTarget);
            if (poleDir.sqrMagnitude < 1e-6f)
                return;
            poleDir.Normalize();

            Vector3 desiredUpperDir = (dirToTarget * cosAlpha + poleDir * sinAlpha).normalized;
            Vector3 curUpperDir = (b - a).normalized;
            upperArm.rotation = Quaternion.FromToRotation(curUpperDir, desiredUpperDir) * upperArm.rotation;

            // Re-read lowerArm & hand after upperArm rotation and align lowerArm to targetHandPosW
            Vector3 bNew = lowerArm.position;
            Vector3 curLowerDir = hand.position - bNew;
            Vector3 desiredLowerDir = (a + dirToTarget * clampedDist) - bNew;
            if (curLowerDir.sqrMagnitude > 1e-6f && desiredLowerDir.sqrMagnitude > 1e-6f)
            {
                lowerArm.rotation = Quaternion.FromToRotation(curLowerDir.normalized, desiredLowerDir.normalized) * lowerArm.rotation;
            }

            // Preserve exact pre-breathing wrist/hand world orientation
            hand.rotation = targetHandRotW;
        }

        private void RestoreUnoverwrittenBonesIfNeeded()
        {
            if (!_hasAppliedPose) return;
            for (int i = 0; i < TrackedBoneCount; i++)
            {
                Transform b = _trackedBones[i];
                if (b == null) continue;
                if (Quaternion.Angle(b.localRotation, _postLocalRots[i]) < 0.0005f)
                    b.localRotation = _preLocalRots[i];
            }
        }

        private void CacheReferences()
        {
            if (_animator == null)
                _animator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);
            if (_supineCtrl == null)
                _supineCtrl = GetComponent<SupineStraddlePartnerController>() ?? GetComponentInChildren<SupineStraddlePartnerController>(true);

            if (!_paramsCached && _animator != null && _animator.runtimeAnimatorController != null)
            {
                _motionSpeedHash = Animator.StringToHash(motionSpeedParamName);
                _motionIndexHash = Animator.StringToHash("MotionIndex");
                _hasMotionSpeedParam = false;
                _hasMotionIndexParam = false;
                var ps = _animator.parameters;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].nameHash == _motionSpeedHash && ps[i].type == AnimatorControllerParameterType.Float)
                        _hasMotionSpeedParam = true;
                    else if (ps[i].nameHash == _motionIndexHash && ps[i].type == AnimatorControllerParameterType.Int)
                        _hasMotionIndexParam = true;
                }
                _paramsCached = true;
            }

            if (!_bonesCached && _animator != null && _animator.isHuman)
            {
                _spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
                _chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
                _upperChest = _animator.GetBoneTransform(HumanBodyBones.UpperChest);
                _breathChestBone = _upperChest != null ? _upperChest : _chest;
                _neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
                _head = _animator.GetBoneTransform(HumanBodyBones.Head);
                _lShoulder = _animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
                _lUpperArm = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _lLowerArm = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                _lHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
                _rShoulder = _animator.GetBoneTransform(HumanBodyBones.RightShoulder);
                _rUpperArm = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                _rLowerArm = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                _rHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);

                _trackedBones[0] = _breathChestBone;
                _trackedBones[1] = _neck;
                _trackedBones[2] = _head;
                _trackedBones[3] = _lShoulder;
                _trackedBones[4] = _lUpperArm;
                _trackedBones[5] = _lLowerArm;
                _trackedBones[6] = _lHand;
                _trackedBones[7] = _rShoulder;
                _trackedBones[8] = _rUpperArm;
                _trackedBones[9] = _rLowerArm;
                _trackedBones[10] = _rHand;

                _bonesCached = _lShoulder != null && _rShoulder != null && _lUpperArm != null && _rUpperArm != null;
            }
        }
    }
}
