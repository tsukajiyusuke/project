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
    /// Crucial anti-bleed design for static partner controllers (Seiza, Kneel, AllFours, Supine M1/M2):
    ///   Static partner controllers only write their target bone poses once when entering a state/variant.
    ///   Therefore this blender captures the clean destination pose BEFORE modifying it on blend frame 0,
    ///   detects whether each bone was rewritten by an animated partner controller on subsequent frames,
    ///   and restores the exact clean target pose when the blend finishes -> 0.000 deg residue (e.g. M8 -> M1..M7)!
    ///
    /// Execution Order 12550: runs strictly AFTER all Partner controllers [11400..12450], SelfHand [11500],
    /// SoftBody [12000], and Kneel02 [12450], and strictly BEFORE GPZOpenXRContactBridge [12600].
    /// </summary>
    [DefaultExecutionOrder(12550)]
    public class MotionTransitionPoseBlender : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Animator targetAnimator;
        [SerializeField] private SoftBodyBreastController targetSoftBody;
        [SerializeField] private GPZOpenXRContactBridge targetGpz;

        [Header("Transition Timing")]
        [Range(0.10f, 5.00f)]
        [SerializeField] private float defaultBlendDurationSec = 1.0f;
        [SerializeField] private bool blendPartnerModel = true;

        // Character bone snapshot
        private Transform[] _trackedBones = Array.Empty<Transform>();
        private Vector3[] _snapLocalPos = Array.Empty<Vector3>();
        private Quaternion[] _snapLocalRot = Array.Empty<Quaternion>();
        private Vector3[] _snapLocalScale = Array.Empty<Vector3>();
        private Vector3 _snapRootLocalPos;
        private Quaternion _snapRootLocalRot = Quaternion.identity;

        // GPZ worldPlugTransform snapshot + anti-bleed clean-target tracking (eliminates Frame-0 plug/dent teleport flicker!)
        private bool _hasPlugSnap;
        private Vector3 _snapPlugPosW;
        private Quaternion _snapPlugRotW = Quaternion.identity;
        private bool _hasDstCleanPlug;
        private Transform _dstCleanPlugT;
        private Vector3 _dstCleanPlugPosW;
        private Quaternion _dstCleanPlugRotW = Quaternion.identity;
        private bool _hasLastWrittenPlug;
        private Vector3 _lastWrittenPlugPosW;
        private Quaternion _lastWrittenPlugRotW = Quaternion.identity;

        // Active partner controller references for cross-controller partner pose handoff
        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private KneelUprightPartnerController _kneelCtrl;
        private Kneel02PartnerController _kneel02Ctrl;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SupineStraddlePartnerController _supineCtrl;
        private VrmSpringBoneLateDriver _springDriver;

        // Outgoing partner snapshot keyed by HumanBodyBones
        private bool _hasPartnerSnap;
        private GameObject _snapSourcePartnerGo;
        private Vector3 _snapPartnerRootPosW;
        private Quaternion _snapPartnerRootRotW = Quaternion.identity;
        private Vector3 _snapPartnerRootScale = Vector3.one;
        private bool _hasSnapPartnerHipsPos;
        private Vector3 _snapPartnerHipsLocalPos;
        private readonly Dictionary<HumanBodyBones, Quaternion> _snapPartnerBoneRots = new Dictionary<HumanBodyBones, Quaternion>(56);

        // Destination partner clean target & last-written tracker (prevents feedback bleed on static partner rigs!)
        private GameObject _cachedDstPartnerGo;
        private Transform _cachedDstPartnerHips;
        private readonly Dictionary<HumanBodyBones, Transform> _cachedDstPartnerBones = new Dictionary<HumanBodyBones, Transform>(56);

        private bool _hasDstCleanTarget;
        private GameObject _dstCleanTargetGo;
        private Vector3 _dstCleanRootPosW;
        private Quaternion _dstCleanRootRotW = Quaternion.identity;
        private Vector3 _dstCleanRootScale = Vector3.one;
        private Vector3 _dstCleanHipsLocalPos;
        private readonly Dictionary<HumanBodyBones, Quaternion> _dstCleanBoneRots = new Dictionary<HumanBodyBones, Quaternion>(56);

        private bool _hasLastWrittenPartner;
        private Vector3 _lastWrittenRootPosW;
        private Quaternion _lastWrittenRootRotW = Quaternion.identity;
        private Vector3 _lastWrittenRootScale = Vector3.one;
        private Vector3 _lastWrittenHipsLocalPos;
        private readonly Dictionary<HumanBodyBones, Quaternion> _lastWrittenBoneRots = new Dictionary<HumanBodyBones, Quaternion>(56);

        // Destination Milltina root clean-target tracker (prevents static-root feedback bleed when switching
        // from a root-shifting controller like Seiza to a baseline-root controller like ForearmLegGrab!)
        private bool _hasDstCleanMillRoot;
        private Vector3 _dstCleanMillRootPos;
        private Quaternion _dstCleanMillRootRot = Quaternion.identity;
        private bool _hasLastWrittenMillRoot;
        private Vector3 _lastWrittenMillRootPos;
        private Quaternion _lastWrittenMillRootRot = Quaternion.identity;

        // Outgoing GPZ HeightMap snapshot for smooth cross-HeightMap transitions (e.g., Lap Seiza M1..M7 <-> M8)
        private bool _hasSnapHeightMap;
        private PartnerHeightMapAsset _snapHmAsset;
        private Matrix4x4 _snapHmW2L = Matrix4x4.identity;
        private Matrix4x4 _snapHmL2W = Matrix4x4.identity;
        private int _snapHmF0;
        private int _snapHmF1;
        private float _snapHmFrac;
        private float _snapHmSoftM = 0.002f;
        private float _snapHmMaxSpreadM = 0.012f;
        private float _snapHmSpreadGain = 0.28f;
        private float _snapHmNormalBlend = 0.65f;
        private float _snapHmShadeDepthM = 0.032f;

        private bool _isBlending;
        private float _blendElapsedSec;
        private float _blendDurationSec = 1.0f;

        public bool IsBlending => _isBlending;
        public bool HasPartnerSnapshot => _hasPartnerSnap;
        public bool TryGetCleanDestinationMillRootWorld(out Vector3 posW, out Quaternion rotW)
        {
            if (_isBlending && _hasDstCleanMillRoot && targetAnimator != null)
            {
                Transform rootT = targetAnimator.transform;
                if (rootT.parent != null)
                {
                    posW = rootT.parent.TransformPoint(_dstCleanMillRootPos);
                    rotW = rootT.parent.rotation * _dstCleanMillRootRot;
                }
                else
                {
                    posW = _dstCleanMillRootPos;
                    rotW = _dstCleanMillRootRot;
                }
                return true;
            }
            posW = Vector3.zero;
            rotW = Quaternion.identity;
            return false;
        }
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
            if (_isBlending && _hasDstCleanMillRoot)
                RestoreStaticMillRootIfUnchanged(rootT);
            _hasDstCleanMillRoot = false;
            _hasLastWrittenMillRoot = false;

            CaptureActiveHeightMapSnapshot();
            if (targetGpz != null)
                targetGpz.ClearHeightMapTransitionOverride();

            for (int i = 0; i < _trackedBones.Length; i++)
            {
                Transform bt = _trackedBones[i];
                if (bt == null) continue;
                _snapLocalPos[i] = bt.localPosition;
                _snapLocalRot[i] = bt.localRotation;
                _snapLocalScale[i] = bt.localScale;
            }

            CaptureActivePlugSnapshot();
            if (_isBlending && _hasDstCleanPlug)
                RestoreStaticPlugCleanTargetIfUnchanged();
            ResetDestinationPlugTargetTracking();

            CaptureActivePartnerSnapshot();
            // If interrupting an in-progress blend on a static partner rig, restore its clean target right after
            // snapshotting the current visual pose so the new blend always converges to 100% pure target pose!
            if (_isBlending && blendPartnerModel && _hasDstCleanTarget)
                RestoreStaticPartnerCleanTargetIfUnchanged();
            ResetDestinationPartnerTargetTracking();

            _blendDurationSec = durationSec > 0.02f ? durationSec : defaultBlendDurationSec;
            _blendElapsedSec = 0f;
            _isBlending = true;
            if (_springDriver != null) _springDriver.DeferHairStepToPostBlend = true;
        }

        public void CancelBlend()
        {
            if (_isBlending && targetAnimator != null && _hasDstCleanMillRoot)
                RestoreStaticMillRootIfUnchanged(targetAnimator.transform);
            if (_isBlending && blendPartnerModel && _hasDstCleanTarget)
                RestoreStaticPartnerCleanTargetIfUnchanged();
            if (_isBlending && _hasDstCleanPlug)
                RestoreStaticPlugCleanTargetIfUnchanged();
            if (targetGpz != null)
                targetGpz.ClearHeightMapTransitionOverride();

            _isBlending = false;
            _hasPartnerSnap = false;
            _hasPlugSnap = false;
            _hasSnapHeightMap = false;
            _snapHmAsset = null;
            _hasDstCleanMillRoot = false;
            _hasLastWrittenMillRoot = false;
            _blendElapsedSec = 0f;
            ResetDestinationPartnerTargetTracking();
            ResetDestinationPlugTargetTracking();
            if (_springDriver != null) _springDriver.DeferHairStepToPostBlend = false;
        }

        private void OnDisable()
        {
            if (targetGpz != null)
                targetGpz.ClearHeightMapTransitionOverride();
        }

        private void LateUpdate()
        {
            if (!_isBlending) return;
            StepBlend(Time.deltaTime);
        }

        public void StepBlend(float dt)
        {
            if (!_isBlending || targetAnimator == null) return;

            float safeDt = Mathf.Clamp(dt, 0f, 0.05f);
            _blendElapsedSec += safeDt;
            float u = Mathf.Clamp01(_blendElapsedSec / Mathf.Max(0.02f, _blendDurationSec));
            // Cubic Hermite S-curve: zero velocity at start and end for silky-smooth motion handoff
            float smooth = u * u * (3f - 2f * u);

            if (u >= 1f)
            {
                // Restore exact clean target pose onto Milltina root, static partner bones & GPZ plug before finishing!
                if (_hasDstCleanMillRoot)
                    RestoreStaticMillRootIfUnchanged(targetAnimator.transform);
                if (blendPartnerModel && _hasDstCleanTarget)
                    RestoreStaticPartnerCleanTargetIfUnchanged();
                if (_hasDstCleanPlug)
                    RestoreStaticPlugCleanTargetIfUnchanged();
                if (targetGpz != null)
                    targetGpz.ClearHeightMapTransitionOverride();

                _isBlending = false;
                _hasPartnerSnap = false;
                _hasPlugSnap = false;
                _hasSnapHeightMap = false;
                _snapHmAsset = null;
                _hasDstCleanMillRoot = false;
                _hasLastWrittenMillRoot = false;
                ResetDestinationPartnerTargetTracking();
                ResetDestinationPlugTargetTracking();
                if (_springDriver != null)
                {
                    _springDriver.DeferHairStepToPostBlend = false;
                    if (_springDriver.isActiveAndEnabled)
                        _springDriver.StepHairPostBlend(safeDt);
                }
                if (targetGpz != null && targetGpz.isActiveAndEnabled)
                    targetGpz.ApplyGPZContactsToRenderer();
                return;
            }

            // 1. Blend Milltina root & tracked body + finger + breast bones (position, rotation, AND scale!)
            //    (During Kneel B withdrawal transitions, Kneel02PartnerController directly drives Milltina's root S-curve
            //    while keeping the partner stationary, so avoid double-blending rootT!)
            Transform rootT = targetAnimator.transform;
            bool kneel02DrivesRoot = _kneel02Ctrl != null && _kneel02Ctrl.Kneel02PartnerActive && _kneel02Ctrl.IsWithdrawalTransitionActive;
            if (!kneel02DrivesRoot)
            {
                if (!_hasDstCleanMillRoot)
                {
                    _dstCleanMillRootPos = rootT.localPosition;
                    _dstCleanMillRootRot = rootT.localRotation;
                    _hasDstCleanMillRoot = true;
                    _hasLastWrittenMillRoot = false;
                }
                else if (_hasLastWrittenMillRoot)
                {
                    if ((rootT.localPosition - _lastWrittenMillRootPos).sqrMagnitude > 1e-10f)
                        _dstCleanMillRootPos = rootT.localPosition;
                    if (Quaternion.Angle(rootT.localRotation, _lastWrittenMillRootRot) > 1e-3f)
                        _dstCleanMillRootRot = rootT.localRotation;
                }

                Vector3 blendedRootPos = Vector3.Lerp(_snapRootLocalPos, _dstCleanMillRootPos, smooth);
                Quaternion blendedRootRot = Quaternion.Slerp(_snapRootLocalRot, _dstCleanMillRootRot, smooth);
                rootT.localPosition = blendedRootPos;
                rootT.localRotation = blendedRootRot;
                _lastWrittenMillRootPos = blendedRootPos;
                _lastWrittenMillRootRot = blendedRootRot;
                _hasLastWrittenMillRoot = true;
            }

            for (int i = 0; i < _trackedBones.Length; i++)
            {
                Transform bt = _trackedBones[i];
                if (bt == null) continue;
                bt.localPosition = Vector3.Lerp(_snapLocalPos[i], bt.localPosition, smooth);
                bt.localRotation = Quaternion.Slerp(_snapLocalRot[i], bt.localRotation, smooth);
                bt.localScale = Vector3.Lerp(_snapLocalScale[i], bt.localScale, smooth);
            }

            // 2. Blend active partner model root, Hips, and all Humanoid bones smoothly without static-rig feedback bleed.
            //    In Scene_AllFours, the partner stays 100% stationary while only Milltina shifts, so skip partner blending!
            bool isAllFoursStationaryPartner = _allFoursCtrl != null && (_allFoursCtrl.allFoursActive || _allFoursCtrl.HasActiveAllFoursStates);
            if (blendPartnerModel && _hasPartnerSnap && !isAllFoursStationaryPartner)
                ApplyPartnerBlend(smooth);

            // 2b. Blend GPZ worldPlugTransform smoothly so breast dent/squish never teleports on Frame 0!
            if (_hasPlugSnap)
                ApplyPlugBlend(smooth);

            // 3. Step deferred hair SpringBones strictly ON the smoothly blended Head/Chest/Arm pose
            //    so hair never sees a 1-frame unblended Head/Chest teleport jump!
            if (_springDriver != null && _springDriver.isActiveAndEnabled)
                _springDriver.StepHairPostBlend(safeDt);

            // 3b. Cross-HeightMap transition sync (e.g., Lap Seiza M1..M7 <-> ForearmLegGrab M8):
            //     Prevent an unblended destination HeightMap (such as M8's raised partner thighs) from
            //     crushing Milltina's lower breasts while she is still transitioning out of M1..M7!
            ApplyCrossHeightMapTransitionBlend(smooth);

            // 4. Re-sync GPZ breast contacts onto the blended pose (zero 1-frame shader lag)
            if (targetGpz != null && targetGpz.isActiveAndEnabled)
                targetGpz.ApplyGPZContactsToRenderer();
        }

        private void RestoreStaticMillRootIfUnchanged(Transform rootT)
        {
            if (!_hasDstCleanMillRoot || rootT == null) return;
            if (!_hasLastWrittenMillRoot || (rootT.localPosition - _lastWrittenMillRootPos).sqrMagnitude <= 1e-10f)
                rootT.localPosition = _dstCleanMillRootPos;
            if (!_hasLastWrittenMillRoot || Quaternion.Angle(rootT.localRotation, _lastWrittenMillRootRot) <= 1e-3f)
                rootT.localRotation = _dstCleanMillRootRot;
        }

        private void CaptureActiveHeightMapSnapshot()
        {
            _hasSnapHeightMap = false;
            _snapHmAsset = null;
            if (targetGpz == null) return;
            if (targetGpz.TryGetExternalHeightMapSquish(
                out PartnerHeightMapAsset asset,
                out Matrix4x4 w2l,
                out Matrix4x4 l2w,
                out int f0,
                out int f1,
                out float frac,
                out float softM,
                out float maxSp,
                out float spGain,
                out float nrmB))
            {
                _hasSnapHeightMap = true;
                _snapHmAsset = asset;
                _snapHmW2L = w2l;
                _snapHmL2W = l2w;
                _snapHmF0 = f0;
                _snapHmF1 = f1;
                _snapHmFrac = frac;
                _snapHmSoftM = softM;
                _snapHmMaxSpreadM = maxSp;
                _snapHmSpreadGain = spGain;
                _snapHmNormalBlend = nrmB;
                _snapHmShadeDepthM = targetGpz.ExternalHeightMapShadeDepthMeters;
            }
        }

        private void ApplyCrossHeightMapTransitionBlend(float smooth)
        {
            if (targetGpz == null) return;
            // Clear any previous-frame override first so we inspect the live destination HeightMap cleanly
            targetGpz.ClearHeightMapTransitionOverride();

            bool dstHasHm = targetGpz.TryGetExternalHeightMapSquish(
                out PartnerHeightMapAsset dstAsset, out _, out _, out _, out _, out _, out _, out _, out _, out _);

            // Same HeightMap asset (e.g., Lap M1..M7 <-> M1..M7, AllFours M1 <-> M2) or neither uses HeightMap:
            // stay 100% bit-identical with zero override!
            bool isCrossHeightMap = (_hasSnapHeightMap || dstHasHm) && (_snapHmAsset != dstAsset);
            if (!isCrossHeightMap)
                return;

            // Smooth C1 vertical sink handoff across distinct HeightMap surfaces (e.g. Seiza flat belly <-> M8 lifted thighs):
            //   - [0.00..0.42]: outgoing HeightMap sinks smoothly down 20cm as outgoing posture lifts off
            //   - [0.42..0.66]: mid-air clearance (20cm sink -> 0mm underside crush while breasts arc between poses)
            //   - [0.66..1.00]: destination HeightMap rises smoothly from -20cm -> 0cm into exact calibrated contact
            const float maxSinkMeters = 0.20f;
            if (smooth < 0.45f)
            {
                if (_hasSnapHeightMap && _snapHmAsset != null)
                {
                    float tOut = Mathf.Clamp01(smooth / 0.40f);
                    float sOut = tOut * tOut * (3f - 2f * tOut);
                    targetGpz.SetHeightMapTransitionSnapshotOverride(
                        _snapHmAsset, _snapHmW2L, _snapHmL2W, _snapHmF0, _snapHmF1, _snapHmFrac,
                        _snapHmSoftM, _snapHmMaxSpreadM, _snapHmSpreadGain, _snapHmNormalBlend, _snapHmShadeDepthM,
                        maxSinkMeters * sOut);
                }
                else
                {
                    targetGpz.SetHeightMapTransitionSink(maxSinkMeters);
                }
            }
            else if (smooth < 0.66f)
            {
                targetGpz.SetHeightMapTransitionSink(maxSinkMeters);
            }
            else
            {
                float tIn = Mathf.Clamp01((smooth - 0.66f) / 0.34f);
                float sIn = tIn * tIn * (3f - 2f * tIn);
                targetGpz.SetHeightMapTransitionSink(maxSinkMeters * (1f - sIn));
            }
        }

        private void CaptureActivePlugSnapshot()
        {
            _hasPlugSnap = false;
            if (targetGpz == null || targetGpz.worldPlugTransform == null)
                return;
            _snapPlugPosW = targetGpz.worldPlugTransform.position;
            _snapPlugRotW = targetGpz.worldPlugTransform.rotation;
            _hasPlugSnap = true;
        }

        private void ApplyPlugBlend(float smooth)
        {
            if (targetGpz == null || targetGpz.worldPlugTransform == null)
                return;
            Transform plugT = targetGpz.worldPlugTransform;
            if (!_hasDstCleanPlug || _dstCleanPlugT != plugT)
            {
                _dstCleanPlugT = plugT;
                _dstCleanPlugPosW = plugT.position;
                _dstCleanPlugRotW = plugT.rotation;
                _hasDstCleanPlug = true;
                _hasLastWrittenPlug = false;
            }
            else if (_hasLastWrittenPlug)
            {
                if ((plugT.position - _lastWrittenPlugPosW).sqrMagnitude > 1e-10f)
                    _dstCleanPlugPosW = plugT.position;
                if (Quaternion.Angle(plugT.rotation, _lastWrittenPlugRotW) > 1e-3f)
                    _dstCleanPlugRotW = plugT.rotation;
            }

            Vector3 blendedPos = Vector3.Lerp(_snapPlugPosW, _dstCleanPlugPosW, smooth);
            Quaternion blendedRot = Quaternion.Slerp(_snapPlugRotW, _dstCleanPlugRotW, smooth);
            plugT.SetPositionAndRotation(blendedPos, blendedRot);
            _lastWrittenPlugPosW = blendedPos;
            _lastWrittenPlugRotW = blendedRot;
            _hasLastWrittenPlug = true;
        }

        private void RestoreStaticPlugCleanTargetIfUnchanged()
        {
            if (!_hasDstCleanPlug || _dstCleanPlugT == null)
                return;
            if (!_hasLastWrittenPlug || (_dstCleanPlugT.position - _lastWrittenPlugPosW).sqrMagnitude <= 1e-10f)
                _dstCleanPlugT.position = _dstCleanPlugPosW;
            if (!_hasLastWrittenPlug || Quaternion.Angle(_dstCleanPlugT.rotation, _lastWrittenPlugRotW) <= 1e-3f)
                _dstCleanPlugT.rotation = _dstCleanPlugRotW;
        }

        private void ResetDestinationPlugTargetTracking()
        {
            _hasDstCleanPlug = false;
            _dstCleanPlugT = null;
            _hasLastWrittenPlug = false;
        }

        private void CaptureActivePartnerSnapshot()
        {
            _hasPartnerSnap = false;
            _snapSourcePartnerGo = null;
            _hasSnapPartnerHipsPos = false;
            _snapPartnerBoneRots.Clear();

            if (!blendPartnerModel) return;

            GameObject partnerGo = ResolveActivePartnerInstance();
            if (partnerGo == null || !partnerGo.activeInHierarchy)
                return;

            _snapSourcePartnerGo = partnerGo;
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

            EnsureDestinationPartnerBoneCache(dstPartner);

            // If destination partner just appeared/switched, capture its clean freshly-posed target BEFORE blending it!
            if (!_hasDstCleanTarget || _dstCleanTargetGo != dstPartner)
            {
                CaptureDestinationPartnerCleanTarget(dstPartner);
            }
            else if (_hasLastWrittenPartner)
            {
                // Update clean target ONLY for transforms that the incoming animated controller freshly rewrote this frame;
                // static bones (still matching what we wrote last frame) retain their exact Frame-0 clean target!
                if ((dstPartner.transform.position - _lastWrittenRootPosW).sqrMagnitude > 1e-10f)
                    _dstCleanRootPosW = dstPartner.transform.position;
                if (Quaternion.Angle(dstPartner.transform.rotation, _lastWrittenRootRotW) > 1e-3f)
                    _dstCleanRootRotW = dstPartner.transform.rotation;
                if ((dstPartner.transform.localScale - _lastWrittenRootScale).sqrMagnitude > 1e-10f)
                    _dstCleanRootScale = dstPartner.transform.localScale;

                if (_cachedDstPartnerHips != null &&
                    (_cachedDstPartnerHips.localPosition - _lastWrittenHipsLocalPos).sqrMagnitude > 1e-10f)
                {
                    _dstCleanHipsLocalPos = _cachedDstPartnerHips.localPosition;
                }

                foreach (var kv in _cachedDstPartnerBones)
                {
                    Transform bt = kv.Value;
                    if (bt == null) continue;
                    if (!_lastWrittenBoneRots.TryGetValue(kv.Key, out Quaternion lastW) ||
                        Quaternion.Angle(bt.localRotation, lastW) > 1e-3f)
                    {
                        _dstCleanBoneRots[kv.Key] = bt.localRotation;
                    }
                }
            }

            // Apply S-curve blend from outgoing snapshot -> clean destination target, and record written values
            Vector3 blendedRootPos = Vector3.Lerp(_snapPartnerRootPosW, _dstCleanRootPosW, smooth);
            Quaternion blendedRootRot = Quaternion.Slerp(_snapPartnerRootRotW, _dstCleanRootRotW, smooth);
            Vector3 blendedRootScale = Vector3.Lerp(_snapPartnerRootScale, _dstCleanRootScale, smooth);

            dstPartner.transform.SetPositionAndRotation(blendedRootPos, blendedRootRot);
            dstPartner.transform.localScale = blendedRootScale;

            _lastWrittenRootPosW = blendedRootPos;
            _lastWrittenRootRotW = blendedRootRot;
            _lastWrittenRootScale = blendedRootScale;

            if (_hasSnapPartnerHipsPos && _cachedDstPartnerHips != null)
            {
                Vector3 blendedHips = Vector3.Lerp(_snapPartnerHipsLocalPos, _dstCleanHipsLocalPos, smooth);
                _cachedDstPartnerHips.localPosition = blendedHips;
                _lastWrittenHipsLocalPos = blendedHips;
            }

            _lastWrittenBoneRots.Clear();
            foreach (var kv in _snapPartnerBoneRots)
            {
                if (_cachedDstPartnerBones.TryGetValue(kv.Key, out Transform dstBone) && dstBone != null &&
                    _dstCleanBoneRots.TryGetValue(kv.Key, out Quaternion cleanTargetRot))
                {
                    Quaternion blendedRot = Quaternion.Slerp(kv.Value, cleanTargetRot, smooth);
                    dstBone.localRotation = blendedRot;
                    _lastWrittenBoneRots[kv.Key] = blendedRot;
                }
            }

            _hasLastWrittenPartner = true;
        }

        private void CaptureDestinationPartnerCleanTarget(GameObject dstPartner)
        {
            _dstCleanTargetGo = dstPartner;
            _dstCleanRootPosW = dstPartner.transform.position;
            _dstCleanRootRotW = dstPartner.transform.rotation;
            _dstCleanRootScale = dstPartner.transform.localScale;
            _dstCleanHipsLocalPos = _cachedDstPartnerHips != null ? _cachedDstPartnerHips.localPosition : Vector3.zero;
            _dstCleanBoneRots.Clear();

            foreach (var kv in _cachedDstPartnerBones)
            {
                if (kv.Value != null)
                    _dstCleanBoneRots[kv.Key] = kv.Value.localRotation;
            }

            _hasDstCleanTarget = true;
            _hasLastWrittenPartner = false;
            _lastWrittenBoneRots.Clear();
        }

        private void RestoreStaticPartnerCleanTargetIfUnchanged()
        {
            if (!_hasDstCleanTarget || _dstCleanTargetGo == null || !_dstCleanTargetGo.activeInHierarchy)
                return;

            EnsureDestinationPartnerBoneCache(_dstCleanTargetGo);

            if (!_hasLastWrittenPartner || (_dstCleanTargetGo.transform.position - _lastWrittenRootPosW).sqrMagnitude <= 1e-10f)
                _dstCleanTargetGo.transform.position = _dstCleanRootPosW;
            if (!_hasLastWrittenPartner || Quaternion.Angle(_dstCleanTargetGo.transform.rotation, _lastWrittenRootRotW) <= 1e-3f)
                _dstCleanTargetGo.transform.rotation = _dstCleanRootRotW;
            if (!_hasLastWrittenPartner || (_dstCleanTargetGo.transform.localScale - _lastWrittenRootScale).sqrMagnitude <= 1e-10f)
                _dstCleanTargetGo.transform.localScale = _dstCleanRootScale;

            if (_cachedDstPartnerHips != null &&
                (!_hasLastWrittenPartner || (_cachedDstPartnerHips.localPosition - _lastWrittenHipsLocalPos).sqrMagnitude <= 1e-10f))
            {
                _cachedDstPartnerHips.localPosition = _dstCleanHipsLocalPos;
            }

            foreach (var kv in _dstCleanBoneRots)
            {
                if (_cachedDstPartnerBones.TryGetValue(kv.Key, out Transform dstBone) && dstBone != null)
                {
                    if (!_hasLastWrittenPartner ||
                        !_lastWrittenBoneRots.TryGetValue(kv.Key, out Quaternion lastW) ||
                        Quaternion.Angle(dstBone.localRotation, lastW) <= 1e-3f)
                    {
                        dstBone.localRotation = kv.Value;
                    }
                }
            }
        }

        private void ResetDestinationPartnerTargetTracking()
        {
            _hasDstCleanTarget = false;
            _dstCleanTargetGo = null;
            _dstCleanBoneRots.Clear();
            _hasLastWrittenPartner = false;
            _lastWrittenBoneRots.Clear();
        }

        private void EnsureDestinationPartnerBoneCache(GameObject dstPartner)
        {
            if (dstPartner == _cachedDstPartnerGo) return;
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
            _springDriver = go.GetComponent<VrmSpringBoneLateDriver>();

            var seen = new HashSet<Transform>();
            var list = new List<Transform>(64);

            if (targetAnimator.isHuman)
            {
                Transform hipsT = targetAnimator.GetBoneTransform(HumanBodyBones.Hips);
                if (hipsT != null && hipsT.parent != null && hipsT.parent != targetAnimator.transform && seen.Add(hipsT.parent))
                    list.Add(hipsT.parent);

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
            _snapLocalScale = new Vector3[_trackedBones.Length];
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
