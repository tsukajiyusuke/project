using System;
using System.Collections.Generic;
using UnityEngine;
using VRGame.SoftBody;

namespace VRGame.UI
{
    /// <summary>
    /// Smoothly blends BOTH the character's AND the active partner model's FINAL post-IK / post-SoftBody poses
    /// across same-scene motion switches (including cross-controller transitions such as Lap M1..M7 <-> M8 ForearmLegGrab,
    /// Supine M1/M2 <-> M3 PartnerGrabThrust, Kneel M1..M6, etc.) using a C1 smoothstep S-curve,
    /// with zero steady-state cross-motion bleed once blending completes.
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
        [SerializeField] private bool blendPartnerModel = true;

        // Character bone snapshot
        private Transform[] _trackedBones = Array.Empty<Transform>();
        private Vector3[] _snapLocalPos = Array.Empty<Vector3>();
        private Quaternion[] _snapLocalRot = Array.Empty<Quaternion>();
        private Vector3 _snapRootLocalPos;
        private Quaternion _snapRootLocalRot = Quaternion.identity;

        // Active partner controller references for cross-controller partner pose handoff
        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private KneelUprightPartnerController _kneelCtrl;
        private Kneel02PartnerController _kneel02Ctrl;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SupineStraddlePartnerController _supineCtrl;

        // Partner snapshot keyed by HumanBodyBones (works seamlessly even when switching between two different shared partner rigs!)
        private bool _hasPartnerSnap;
        private Vector3 _snapPartnerRootPosW;
        private Quaternion _snapPartnerRootRotW = Quaternion.identity;
        private Vector3 _snapPartnerRootScale = Vector3.one;
        private bool _hasSnapPartnerHipsPos;
        private Vector3 _snapPartnerHipsLocalPos;
        private readonly Dictionary<HumanBodyBones, Quaternion> _snapPartnerBoneRots = new Dictionary<HumanBodyBones, Quaternion>(56);

        // Cached bone lookup for the destination partner instance (zero per-frame GetBoneTransform spam)
        private GameObject _cachedDstPartnerGo;
        private Transform _cachedDstPartnerHips;
        private readonly Dictionary<HumanBodyBones, Transform> _cachedDstPartnerBones = new Dictionary<HumanBodyBones, Transform>(56);

        private bool _isBlending;
        private float _blendElapsedSec;
        private float _blendDurationSec = 0.45f;

        public bool IsBlending => _isBlending;
        public bool HasPartnerSnapshot => _hasPartnerSnap;
        public float BlendProgress01 => _isBlending && _blendDurationSec > 1e-4f
            ? Mathf.Clamp01(_blendElapsedSec / _blendDurationSec)
            : 1f;
        public int TrackedBoneCount => _trackedBones != null ? _trackedBones.Length : 0;

        private void Awake()
        {
            CacheBones();
        }

        /// <summary>
        /// Snapshots both the character's and active partner's current final post-IK transforms right before
        /// switching to a new motion within the same scene, then smoothly S-curve blends into the incoming motion.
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

            CaptureActivePartnerSnapshot();

            _blendDurationSec = durationSec > 0.02f ? durationSec : defaultBlendDurationSec;
            _blendElapsedSec = 0f;
            _isBlending = true;
        }

        public void CancelBlend()
        {
            _isBlending = false;
            _hasPartnerSnap = false;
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
                _hasPartnerSnap = false;
                return;
            }

            // 1. Blend Milltina root & tracked body + finger + breast bones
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

            // 2. Blend active partner model root, Hips, and all Humanoid bones smoothly
            if (blendPartnerModel && _hasPartnerSnap)
                ApplyPartnerBlend(smooth);

            // 3. Re-sync GPZ breast contacts onto the blended pose (zero 1-frame shader lag)
            if (targetGpz != null && targetGpz.isActiveAndEnabled)
                targetGpz.ApplyGPZContactsToRenderer();
        }

        private void CaptureActivePartnerSnapshot()
        {
            _hasPartnerSnap = false;
            _hasSnapPartnerHipsPos = false;
            _snapPartnerBoneRots.Clear();

            if (!blendPartnerModel) return;

            GameObject partnerGo = ResolveActivePartnerInstance();
            if (partnerGo == null || !partnerGo.activeInHierarchy)
                return;

            _snapPartnerRootPosW = partnerGo.transform.position;
            _snapPartnerRootRotW = partnerGo.transform.rotation;
            _snapPartnerRootScale = partnerGo.transform.localScale;

            Animator pAnim = partnerGo.GetComponentInChildren<Animator>(true);
            if (pAnim != null && pAnim.isHuman)
            {
                Transform hips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                if (hips != null)
                {
                    _snapPartnerHipsLocalPos = hips.localPosition;
                    _hasSnapPartnerHipsPos = true;
                }

                foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (b < 0 || b >= HumanBodyBones.LastBone) continue;
                    Transform bt = pAnim.GetBoneTransform(b);
                    if (bt != null)
                        _snapPartnerBoneRots[b] = bt.localRotation;
                }
            }

            _hasPartnerSnap = _snapPartnerBoneRots.Count > 0;
        }

        private void ApplyPartnerBlend(float smooth)
        {
            GameObject dstPartner = ResolveActivePartnerInstance();
            if (dstPartner == null || !dstPartner.activeInHierarchy)
                return;

            if (dstPartner != _cachedDstPartnerGo)
            {
                _cachedDstPartnerGo = dstPartner;
                _cachedDstPartnerHips = null;
                _cachedDstPartnerBones.Clear();

                Animator pAnim = dstPartner.GetComponentInChildren<Animator>(true);
                if (pAnim != null && pAnim.isHuman)
                {
                    _cachedDstPartnerHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                    foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                    {
                        if (b < 0 || b >= HumanBodyBones.LastBone) continue;
                        Transform bt = pAnim.GetBoneTransform(b);
                        if (bt != null)
                            _cachedDstPartnerBones[b] = bt;
                    }
                }
            }

            dstPartner.transform.SetPositionAndRotation(
                Vector3.Lerp(_snapPartnerRootPosW, dstPartner.transform.position, smooth),
                Quaternion.Slerp(_snapPartnerRootRotW, dstPartner.transform.rotation, smooth));
            dstPartner.transform.localScale = Vector3.Lerp(_snapPartnerRootScale, dstPartner.transform.localScale, smooth);

            if (_hasSnapPartnerHipsPos && _cachedDstPartnerHips != null)
                _cachedDstPartnerHips.localPosition = Vector3.Lerp(_snapPartnerHipsLocalPos, _cachedDstPartnerHips.localPosition, smooth);

            foreach (var kv in _snapPartnerBoneRots)
            {
                if (_cachedDstPartnerBones.TryGetValue(kv.Key, out Transform dstBone) && dstBone != null)
                    dstBone.localRotation = Quaternion.Slerp(kv.Value, dstBone.localRotation, smooth);
            }
        }

        private GameObject ResolveActivePartnerInstance()
        {
            if (_seizaCtrl != null && _seizaCtrl.SeizaPartnerActive && _seizaCtrl.ActivePartnerInstance != null)
                return _seizaCtrl.ActivePartnerInstance;
            if (_forearmCtrl != null && _forearmCtrl.ForearmLegGrabActive && _forearmCtrl.ActivePartnerInstance != null)
                return _forearmCtrl.ActivePartnerInstance;
            if (_kneelCtrl != null && _kneelCtrl.KneelPartnerActive && _kneelCtrl.ActivePartnerInstance != null)
                return _kneelCtrl.ActivePartnerInstance;
            if (_kneel02Ctrl != null && _kneel02Ctrl.Kneel02PartnerActive && _kneel02Ctrl.ActivePartnerInstance != null)
                return _kneel02Ctrl.ActivePartnerInstance;
            if (_allFoursCtrl != null && (_allFoursCtrl.allFoursActive || _allFoursCtrl.HasActiveAllFoursStates) && _allFoursCtrl.ActivePartnerInstance != null)
                return _allFoursCtrl.ActivePartnerInstance;
            if (_supineCtrl != null && _supineCtrl.SupineStraddleActive && _supineCtrl.ActivePartnerInstance != null)
                return _supineCtrl.ActivePartnerInstance;
            return null;
        }

        private void CacheBones()
        {
            if (targetAnimator == null)
                targetAnimator = GetComponent<Animator>();
            if (targetAnimator == null) return;

            GameObject go = targetAnimator.gameObject;
            if (targetSoftBody == null) targetSoftBody = go.GetComponent<SoftBodyBreastController>();
            if (targetGpz == null) targetGpz = go.GetComponent<GPZOpenXRContactBridge>();

            _seizaCtrl = go.GetComponent<SeizaSupinePartnerController>();
            _forearmCtrl = go.GetComponent<ForearmLegGrabPartnerController>();
            _kneelCtrl = go.GetComponent<KneelUprightPartnerController>();
            _kneel02Ctrl = go.GetComponent<Kneel02PartnerController>();
            _allFoursCtrl = go.GetComponent<AllFoursUpperBodyPostureController>();
            _supineCtrl = go.GetComponent<SupineStraddlePartnerController>();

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
