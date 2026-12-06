using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Marks a VR hand, pointer, or external interactive object that can gently press or
    /// (when enabled) grab soft-body parts without penetrating the character mesh.
    /// </summary>
    [DisallowMultipleComponent]
    public class SoftBodyContactSource : MonoBehaviour
    {
        private static readonly HashSet<SoftBodyContactSource> s_ActiveSources = new HashSet<SoftBodyContactSource>();

        public static IReadOnlyCollection<SoftBodyContactSource> ActiveSources => s_ActiveSources;

        [Header("Contact Geometry")]
        [Min(0.005f)] public float radius = 0.045f;
        public Vector3 localOffset = Vector3.zero;
        [Range(0f, 2f)] public float pressureMultiplier = 1.0f;

        [Header("Target-Follower Link (Optional)")]
        [Tooltip("Ghost/real VR controller transform. When assigned, (Target - Contact) measures non-penetrating push pressure.")]
        public Transform trackingTarget;

        [Header("Grab State")]
        public bool isGrabbing;

        public Vector3 ContactWorldPosition => transform.TransformPoint(localOffset);

        public Vector3 TargetWorldPosition => trackingTarget != null
            ? trackingTarget.TransformPoint(localOffset)
            : ContactWorldPosition;

        /// <summary>
        /// Vector from the surface-clamped physics hand to the real tracked controller.
        /// Non-zero when the player pushes their real hand into the character surface.
        /// </summary>
        public Vector3 PushPressureVector => TargetWorldPosition - ContactWorldPosition;

        private void OnEnable()
        {
            s_ActiveSources.Add(this);
        }

        public void EnsureRegistered()
        {
            s_ActiveSources.Add(this);
        }

        public static void ClearAllRegistered()
        {
            s_ActiveSources.Clear();
        }

        private void OnDisable()
        {
            s_ActiveSources.Remove(this);
        }

        private void OnDestroy()
        {
            s_ActiveSources.Remove(this);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = isGrabbing ? new Color(1f, 0.35f, 0.2f, 0.7f) : new Color(0.2f, 0.85f, 1f, 0.6f);
            Gizmos.DrawWireSphere(ContactWorldPosition, radius);
            if (trackingTarget != null)
            {
                Gizmos.color = new Color(1f, 1f, 0.2f, 0.6f);
                Gizmos.DrawLine(ContactWorldPosition, TargetWorldPosition);
            }
        }
    }
}
