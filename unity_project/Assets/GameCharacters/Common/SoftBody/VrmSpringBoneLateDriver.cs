using UnityEngine;
using VRM;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Runs all UniVRM VRMSpringBone components on this character deterministically at
    /// DefaultExecutionOrder(11800) — AFTER all partner posture controllers [11400..11435]
    /// and SelfHandBreastRigController [11500], and right BEFORE SoftBodyBreastController [12000].
    /// Eliminates PlayMode 1-frame raw-Animator vs post-controller jump jitter on hair, ears,
    /// twintails, and breast spring proxies across all scenes and speeds (including 0 BPM).
    /// </summary>
    [DefaultExecutionOrder(11800)]
    public class VrmSpringBoneLateDriver : MonoBehaviour
    {
        [Tooltip("Maximum per-frame deltaTime passed to VRMSpringBone.ManualUpdate (seconds).")]
        [SerializeField] private float maxDeltaTime = 1f / 30f;

        private VRMSpringBone[] _springBones;
        private VRMSpringBone.SpringBoneUpdateType[] _originalTypes;
        private bool _captured;

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            CaptureAndSwitchToManual();
        }

        private void OnDisable()
        {
            if (!Application.isPlaying) return;
            RestoreOriginalUpdateTypes();
        }

        private void OnDestroy()
        {
            if (!Application.isPlaying) return;
            RestoreOriginalUpdateTypes();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            if (!_captured) CaptureAndSwitchToManual();
            if (_springBones == null) return;

            float dt = Mathf.Clamp(Time.deltaTime, 1e-4f, Mathf.Max(1f / 120f, maxDeltaTime));
            for (int i = 0; i < _springBones.Length; i++)
            {
                VRMSpringBone sp = _springBones[i];
                if (sp != null && sp.isActiveAndEnabled)
                    sp.ManualUpdate(dt);
            }
        }

        private void CaptureAndSwitchToManual()
        {
            _springBones = GetComponentsInChildren<VRMSpringBone>(true);
            _originalTypes = new VRMSpringBone.SpringBoneUpdateType[_springBones.Length];
            for (int i = 0; i < _springBones.Length; i++)
            {
                VRMSpringBone sp = _springBones[i];
                if (sp == null) continue;
                _originalTypes[i] = sp.m_updateType;
                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
            }
            _captured = true;
        }

        private void RestoreOriginalUpdateTypes()
        {
            if (!_captured || _springBones == null || _originalTypes == null) return;
            for (int i = 0; i < _springBones.Length && i < _originalTypes.Length; i++)
            {
                if (_springBones[i] != null)
                    _springBones[i].m_updateType = _originalTypes[i];
            }
            _captured = false;
        }
    }
}
