using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Non-destructive runtime neck-length adjuster (Method 1: Head bone localPosition scaling along Neck -> Head).
    ///
    /// Design guarantees:
    ///   - Execution Order 11350: runs strictly AFTER Unity Animator and strictly BEFORE all Partner Posture
    ///     Controllers [11400..11435], SelfHandBreastRigController [11500], VrmSpringBoneLateDriver [11800],
    ///     SoftBodyBreastController [12000], IdleBreathingController [12500], MotionTransitionPoseBlender [12550],
    ///     and PartnerEyeViewpointController [12800].
    ///   - Shifts ONLY Head.localPosition (leaves Neck bone untouched at canonical rest relative to Chest) so:
    ///       * Milltina_face, all 8 hairstyles, ears, horns, HairCollider_Head & HairCollider_OdangoFace move
    ///         rigidly together with zero non-uniform scale shear or relative collider drift (0.000 mm).
    ///       * Milltina_cloth_collar & Milltina_cloth_neck_ribbon (weighted mainly to Chest + Neck) remain
    ///         undistorted with zero clavicle/chest clipping.
    ///   - Strictly idempotent: always writes canonicalHeadLocalPosition * clampedScale (never compounds).
    ///   - Prefab transform remains at pristine 1.00x FBX bind pose so Editor grafting/calibration tools stay bit-identical.
    /// </summary>
    [DefaultExecutionOrder(11350)]
    public class NeckLengthController : MonoBehaviour
    {
        public const float DefaultNeckLengthScale = 0.90f; // 10% shorter neck (~54.12mm -> ~48.71mm, -5.41mm)
        public const float MinNeckLengthScale = 0.75f;
        public const float MaxNeckLengthScale = 1.25f;

        [Tooltip("Neck-to-Head bone distance scale (1.00 = original FBX length, 0.90 = 10% shorter).")]
        [Range(MinNeckLengthScale, MaxNeckLengthScale)]
        public float neckLengthScale = DefaultNeckLengthScale;

        [Tooltip("Apply neck length every frame in LateUpdate (PlayMode).")]
        [SerializeField] private bool applyInLateUpdate = true;

        [Tooltip("Canonical bind-pose Head.localPosition relative to Neck (baked from pristine prefab/FBX).")]
        [SerializeField] private Vector3 canonicalHeadLocalPosition;

        [SerializeField] private bool hasCanonicalHeadLocalPosition;

        private Animator _animator;
        private Transform _neckT;
        private Transform _headT;
        private bool _bonesResolved;

        public Vector3 CanonicalHeadLocalPosition => canonicalHeadLocalPosition;
        public bool HasCanonicalHeadLocalPosition => hasCanonicalHeadLocalPosition;
        public float ClampedScale => Mathf.Clamp(neckLengthScale, MinNeckLengthScale, MaxNeckLengthScale);
        public float CanonicalNeckLengthMeters => hasCanonicalHeadLocalPosition ? canonicalHeadLocalPosition.magnitude : 0f;
        public float AppliedNeckLengthMeters => (_headT != null && _neckT != null)
            ? Vector3.Distance(_neckT.position, _headT.position)
            : CanonicalNeckLengthMeters * ClampedScale;
        public float AppliedRatio => CanonicalNeckLengthMeters > 1e-6f
            ? AppliedNeckLengthMeters / CanonicalNeckLengthMeters
            : 1f;
        public float AppliedDeltaMm => (AppliedNeckLengthMeters - CanonicalNeckLengthMeters) * 1000f;

        private void Awake()
        {
            EnsureInitialized();
            if (Application.isPlaying && applyInLateUpdate)
                ApplyNeckLength();
        }

        private void OnEnable()
        {
            EnsureInitialized();
            if (Application.isPlaying && applyInLateUpdate)
                ApplyNeckLength();
        }

        private void OnDisable()
        {
            if (Application.isPlaying)
                RestoreCanonicalNeckLength();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || !applyInLateUpdate)
                return;
            ApplyNeckLength();
        }

        /// <summary>
        /// Resolves Animator Neck/Head bones and captures canonicalHeadLocalPosition if not yet serialized.
        /// </summary>
        public bool EnsureInitialized(bool forceRebindBones = false)
        {
            if (forceRebindBones || !_bonesResolved || _headT == null || _neckT == null)
            {
                _animator = GetComponent<Animator>();
                if (_animator == null)
                    _animator = GetComponentInChildren<Animator>(true);

                _neckT = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Neck) : null;
                _headT = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Head) : null;
                _bonesResolved = (_neckT != null && _headT != null && _headT.parent == _neckT);
            }

            if (!_bonesResolved)
                return false;

            if (!hasCanonicalHeadLocalPosition || canonicalHeadLocalPosition.sqrMagnitude < 1e-8f)
            {
                CaptureCanonicalFromAvatarOrTransform();
            }

            return hasCanonicalHeadLocalPosition;
        }

        /// <summary>
        /// Explicitly captures canonical Head.localPosition from Avatar HumanDescription (preferred) or
        /// the current pristine Head.localPosition (intended for Editor wiring on an unshifted prefab).
        /// </summary>
        public bool CaptureCanonicalFromAvatarOrTransform()
        {
            _bonesResolved = false;
            _animator = GetComponent<Animator>();
            if (_animator == null)
                _animator = GetComponentInChildren<Animator>(true);
            _neckT = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Neck) : null;
            _headT = _animator != null ? _animator.GetBoneTransform(HumanBodyBones.Head) : null;
            _bonesResolved = (_neckT != null && _headT != null && _headT.parent == _neckT);
            if (!_bonesResolved)
                return false;

            if (TryGetAvatarSkeletonLocalPosition(_animator, _headT.name, out Vector3 skelPos) &&
                skelPos.sqrMagnitude > 1e-8f)
            {
                canonicalHeadLocalPosition = skelPos;
                hasCanonicalHeadLocalPosition = true;
                return true;
            }

            if (_headT.localPosition.sqrMagnitude > 1e-8f)
            {
                canonicalHeadLocalPosition = _headT.localPosition;
                hasCanonicalHeadLocalPosition = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Idempotently applies neckLengthScale to Head.localPosition along the canonical Neck -> Head vector.
        /// Safe to call in PlayMode LateUpdate, after Animator.Rebind(), and in EditMode batch diagnostics.
        /// </summary>
        public bool ApplyNeckLength()
        {
            if (!EnsureInitialized())
                return false;

            float scale = ClampedScale;
            _headT.localPosition = canonicalHeadLocalPosition * scale;
            return true;
        }

        /// <summary>
        /// Restores Head.localPosition to the exact canonical 1.00x rest offset.
        /// </summary>
        public bool RestoreCanonicalNeckLength()
        {
            if (!EnsureInitialized())
                return false;

            _headT.localPosition = canonicalHeadLocalPosition;
            return true;
        }

        private static bool TryGetAvatarSkeletonLocalPosition(Animator anim, string boneName, out Vector3 localPos)
        {
            localPos = Vector3.zero;
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman || string.IsNullOrEmpty(boneName))
                return false;

            var skeleton = anim.avatar.humanDescription.skeleton;
            if (skeleton == null || skeleton.Length == 0)
                return false;

            for (int i = 0; i < skeleton.Length; i++)
            {
                if (string.Equals(skeleton[i].name, boneName, StringComparison.Ordinal))
                {
                    localPos = skeleton[i].position;
                    return true;
                }
            }
            return false;
        }
    }
}
