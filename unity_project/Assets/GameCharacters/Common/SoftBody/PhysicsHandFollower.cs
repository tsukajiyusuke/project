using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Target-Follower VR Physics Hand (OpenXR platform-agnostic).
    /// Follows an invisible tracked controller/hand target via Rigidbody velocity tracking so the hand
    /// never penetrates animated character body colliders and instead gets pushed back naturally
    /// when a character's motion interferes with the hand.
    /// Never moves the XR Origin / camera (zero VR motion sickness).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(SoftBodyContactSource))]
    public class PhysicsHandFollower : MonoBehaviour
    {
        [Header("Tracking Target (Ghost Controller / XR Hand)")]
        public Transform targetTransform;

        [Header("Velocity Tracking (Non-Penetrating)")]
        [Range(1f, 60f)] public float positionGain = 26f;
        [Range(0.5f, 20f)] public float maxLinearSpeed = 6.0f;
        [Range(1f, 40f)] public float rotationGain = 18f;
        [Range(1f, 40f)] public float maxAngularSpeed = 18f;

        [Header("Lag Safety Clamps")]
        [Tooltip("Maximum distance the physics hand may lag behind the real controller while blocked.")]
        [Range(0.05f, 0.6f)] public float maxLagDistance = 0.28f;
        [Tooltip("If lag exceeds this distance (e.g., player teleports), snap cleanly to target.")]
        [Range(0.3f, 2.0f)] public float teleportSnapDistance = 0.75f;

        [Header("Visual Feedback (Optional)")]
        [Tooltip("Optional renderer for the ghost target indicator shown when hand is pushed back.")]
        public Renderer ghostIndicatorRenderer;
        [Range(0.005f, 0.1f)] public float ghostShowThreshold = 0.015f;

        private Rigidbody _rb;
        private SoftBodyContactSource _contactSource;

        public float CurrentLagDistance => targetTransform != null
            ? Vector3.Distance(targetTransform.position, transform.position)
            : 0f;

        public bool IsPushedBack => CurrentLagDistance > ghostShowThreshold;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _contactSource = GetComponent<SoftBodyContactSource>();
            ConfigureRigidbody();
            if (_contactSource != null && targetTransform != null)
            {
                _contactSource.trackingTarget = targetTransform;
            }
        }

        private void OnValidate()
        {
            if (_contactSource == null) _contactSource = GetComponent<SoftBodyContactSource>();
            if (_contactSource != null && targetTransform != null)
            {
                _contactSource.trackingTarget = targetTransform;
            }
        }

        private void ConfigureRigidbody()
        {
            _rb.isKinematic = false;
            _rb.useGravity = false;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.linearDamping = 4f;
            _rb.angularDamping = 6f;
            _rb.mass = 0.35f;
        }

        private void FixedUpdate()
        {
            StepTracking(Time.fixedDeltaTime);
        }

        /// <summary>
        /// Deterministic physics tracking step usable by both FixedUpdate and offline/batch preview recording.
        /// </summary>
        public void StepTracking(float dt)
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>();
            if (_contactSource == null) _contactSource = GetComponent<SoftBodyContactSource>();
            if (targetTransform == null || _rb == null) return;

            if (_contactSource != null && _contactSource.trackingTarget != targetTransform)
            {
                _contactSource.trackingTarget = targetTransform;
            }

            Vector3 toTarget = targetTransform.position - _rb.position;
            float dist = toTarget.magnitude;

            if (dist > teleportSnapDistance)
            {
                _rb.position = targetTransform.position;
                _rb.rotation = targetTransform.rotation;
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
                UpdateGhostVisibility(0f);
                return;
            }

            // Clamp maximum lag when trapped behind geometry
            if (dist > maxLagDistance && dist > 1e-5f)
            {
                Vector3 clampedPos = targetTransform.position - (toTarget / dist) * maxLagDistance;
                _rb.MovePosition(clampedPos);
                toTarget = targetTransform.position - clampedPos;
                dist = maxLagDistance;
            }

            // Velocity-driven tracking respects PhysX collisions: animated kinematic character colliders
            // cleanly push this Rigidbody out of the way rather than being penetrated.
            Vector3 desiredVel = toTarget * positionGain;
            if (desiredVel.magnitude > maxLinearSpeed)
            {
                desiredVel = desiredVel.normalized * maxLinearSpeed;
            }
            _rb.linearVelocity = desiredVel;

            // Smooth angular velocity tracking
            Quaternion deltaRot = targetTransform.rotation * Quaternion.Inverse(_rb.rotation);
            deltaRot.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg > 180f) angleDeg -= 360f;
            if (Mathf.Abs(angleDeg) > 0.1f && axis.sqrMagnitude > 1e-6f)
            {
                Vector3 desiredAngVel = axis.normalized * (angleDeg * Mathf.Deg2Rad * rotationGain);
                if (desiredAngVel.magnitude > maxAngularSpeed)
                {
                    desiredAngVel = desiredAngVel.normalized * maxAngularSpeed;
                }
                _rb.angularVelocity = desiredAngVel;
            }
            else
            {
                _rb.angularVelocity = Vector3.zero;
            }

            UpdateGhostVisibility(dist);
        }

        private void UpdateGhostVisibility(float lagDistance)
        {
            if (ghostIndicatorRenderer != null)
            {
                ghostIndicatorRenderer.enabled = lagDistance > ghostShowThreshold;
            }
        }
    }
}
