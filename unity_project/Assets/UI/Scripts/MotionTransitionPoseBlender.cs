using System;
using System.Collections.Generic;
using UnityEngine;
using VRGame.SoftBody;

namespace VRGame.UI
{
    /// <summary>
    /// Smoothly blends the character's FINAL post-IK / post-SoftBody pose across same-scene motion switches
    /// (e.g., Lap M1 -> M6 ArmHug -> M7 Hasami -> M8 ForearmLegGrab) using a C1 smoothstep S-curve,
    /// without polluting the incoming motion's SoftBody/HandIK state (zero cross-motion bleed once blend completes).
    ///
    /// Execution Order 12550: runs strictly AFTER all Partner controllers [11400..12450], SelfHand [11500],
    /// SoftBody [12000], and Kneel02 [12450], and strictly BEFORE GPZOpenXRContactBridge [12600] so GPU
    /// breast contacts track the smoothly blended pose with zero artifacts.
    /// </summary>
    [DefaultExecutionOrder(12550)]
    public class MotionTransitionPoseBlender : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Animator targetAnimator;
        [SerializeField] private SoftBodyBreastController targetSoftBody;
        [SerializeField] private GPZOpenXRContactBridge targetGpz;

        [Header("Transition Timing")]
        [Range(0.10f, 1.50f)]
        [SerializeField] private float defaultBlendDurationSec = 0.45f;

        private Transform[] _trackedBones = Array.Empty<Transform>();
        private Vector3[] _snapLocalPos = Array.Empty<Vector3>();
        private Quaternion[] _snapLocalRot = Array.Empty<Quaternion>();
        private Vector3 _snapRootLocalPos;
        private Quaternion _snapRootLocalRot = Quaternion.identity;

        private bool _isBlending;
        private float _blendElapsedSec;
        private float _blendDurationSec = 0.45f;

        public bool IsBlending => _isBlending;
        public float BlendProgress01 => _isBlending && _blendDurationSec > 1e-4f
            ? Mathf.Clamp01(_blendElapsedSec / _blendDurationSec)
            : 1f;
        public int TrackedBoneCount => _trackedBones != null ? _trackedBones.Length : 0;

        private void Awake()
        {
            CacheBones();
        }

        /// <summary>
        /// Snapshots the character's current final post-IK bone transforms right before switching to a new
        /// motion within the same scene, then smoothly S-curve blends into the live incoming motion.
        /// </summary>
        public void BeginSmoothBlend(float durationSec = -1f)
        {
            if (targetAnimator == null) return;
            if (_trackedBones == null || _trackedBones.Length == 0)
                CacheBones();
            if (_trackedBones.Length == 0) return;

            Transform rootT = targetAnimator.transform;
            _snapRootLocalPos = rootT.localPosition;
            _snapRootLocalRot = rootT.localRotation;

            for (int i = 0; i < _trackedBones.Length; i++)
            {
                Transform bt = _trackedBones[i];
                if (bt == null) continue;
                _snapLocalPos[i] = bt.localPosition;
                _snapLocalRot[i] = bt.localRotation;
            }

            _blendDurationSec = durationSec > 0.02f ? durationSec : defaultBlendDurationSec;
            _blendElapsedSec = 0f;
            _isBlending = true;
        }

        public void CancelBlend()
        {
            _isBlending = false;
            _blendElapsedSec = 0f;
        }

        private void LateUpdate()
        {
            if (!_isBlending) return;
            StepBlend(Time.deltaTime);
        }

        public void StepBlend(float dt)
        {
            if (!_isBlending || targetAnimator == null) return;

            _blendElapsedSec += Mathf.Max(0f, dt);
            float u = Mathf.Clamp01(_blendElapsedSec / Mathf.Max(0.02f, _blendDurationSec));
            // Cubic Hermite S-curve: zero velocity at start and end for silky-smooth motion handoff
            float smooth = u * u * (3f - 2f * u);

            if (u >= 1f)
            {
                _isBlending = false;
                return;
            }

            Transform rootT = targetAnimator.transform;
            rootT.localPosition = Vector3.Lerp(_snapRootLocalPos, rootT.localPosition, smooth);
            rootT.localRotation = Quaternion.Slerp(_snapRootLocalRot, rootT.localRotation, smooth);

            for (int i = 0; i < _trackedBones.Length; i++)
            {
                Transform bt = _trackedBones[i];
                if (bt == null) continue;
                bt.localPosition = Vector3.Lerp(_snapLocalPos[i], bt.localPosition, smooth);
                bt.localRotation = Quaternion.Slerp(_snapLocalRot[i], bt.localRotation, smooth);
            }

            // Re-sync GPZ breast contacts onto the blended pose (zero 1-frame shader lag)
            if (targetGpz != null && targetGpz.isActiveAndEnabled)
                targetGpz.ApplyGPZContactsToRenderer();
        }

        private void CacheBones()
        {
            if (targetAnimator == null)
                targetAnimator = GetComponent<Animator>();
            if (targetAnimator == null) return;

            if (targetSoftBody == null)
                targetSoftBody = targetAnimator.GetComponent<SoftBodyBreastController>();
            if (targetGpz == null)
                targetGpz = targetAnimator.GetComponent<GPZOpenXRContactBridge>();

            var seen = new HashSet<Transform>();
            var list = new List<Transform>(64);

            if (targetAnimator.isHuman)
            {
                foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (b < 0 || b >= HumanBodyBones.LastBone) continue;
                    // Skip eyes/jaw so facial expression & random blink controller [12700] stays independent
                    if (b == HumanBodyBones.LeftEye || b == HumanBodyBones.RightEye || b == HumanBodyBones.Jaw)
                        continue;
                    Transform bt = targetAnimator.GetBoneTransform(b);
                    if (bt != null && seen.Add(bt))
                        list.Add(bt);
                }
            }

            if (targetSoftBody != null)
            {
                AddBoneAndChildren(targetSoftBody.breastLeft, seen, list);
                AddBoneAndChildren(targetSoftBody.breastRight, seen, list);
            }

            _trackedBones = list.ToArray();
            _snapLocalPos = new Vector3[_trackedBones.Length];
            _snapLocalRot = new Quaternion[_trackedBones.Length];
        }

        private static void AddBoneAndChildren(Transform root, HashSet<Transform> seen, List<Transform> list)
        {
            if (root == null) return;
            if (seen.Add(root)) list.Add(root);
            for (int i = 0; i < root.childCount; i++)
                AddBoneAndChildren(root.GetChild(i), seen, list);
        }

#if UNITY_EDITOR
        public void EditorBindReferences(Animator anim, SoftBodyBreastController softBody, GPZOpenXRContactBridge gpz)
        {
            targetAnimator = anim;
            targetSoftBody = softBody;
            targetGpz = gpz;
            CacheBones();
        }
#endif
    }
}
