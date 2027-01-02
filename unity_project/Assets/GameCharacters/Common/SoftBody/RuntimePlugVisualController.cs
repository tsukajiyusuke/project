using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Attaches and aligns the commercial-clean plug visual Prefab (GST_HBC_Plug_v01.prefab)
    /// across ALL 5 scenes / 6 partner controllers without altering SoftBody / GPZ physics.
    ///
    /// Runs at DefaultExecutionOrder(12650) immediately after all partner controllers,
    /// SoftBodyBreastController (12000), SupinePlugCleavageTracker (12300), and
    /// GPZOpenXRContactBridge (12600) so both the partner pelvis and worldPlugTransform are final.
    ///
    /// Default Rig Mode (lockBaseAndBulgesToPartnerPelvis = true):
    ///   - Locks GST_HBC_root and the L/R base bulges (GST_HBC_L/R.001..002) rigidly to the
    ///     active partner's pelvis pubic anchor (calibrated to the user-approved T-pose offset:
    ///     hips + 8.6cm forward, -1.2cm vertical) using the pelvis rigid bone triangle
    ///     (LeftUpperLeg, RightUpperLeg, Spine) so the base never tilts or floats off the pelvis.
    ///   - Smoothly bends ONLY the shaft bone chain (GST_HBC.001 -> .002 -> .003 with 35/40/25%
    ///     shortest-arc swing distribution) so the upper shaft &amp; tip align cleanly with the
    ///     live GPZ plug axis (+Z) with zero root-vertex pinching.
    ///   - Automatically falls back to direct worldPlugTransform alignment if no partner rig is active.
    /// </summary>
    [DefaultExecutionOrder(12650)]
    public class RuntimePlugVisualController : MonoBehaviour
    {
        // Measured local geometry of GST_HBC_Plug_v01.prefab (GST_HBC_STD) in Unity meters
        private static readonly Vector3 DefaultLocalShaftOrigin = new Vector3(0f, 0.00028f, 0.00624f);
        private static readonly Vector3 DefaultLocalShaftDir = new Vector3(0f, 0.2253f, 0.9743f);
        private static readonly Vector3 DefaultLocalDorsalDir = new Vector3(0f, 0.9743f, -0.2253f);
        private const float DefaultLocalMinT = -0.0112f;
        private const float DefaultLocalMaxT = 0.1198f; // total length = 0.1310m

        // Rigid angle in SuperheroMale T-pose between (thighMid -> spine_01) and true vertical up (+16.08 deg forward)
        private const float PelvisSpinePitchCompDeg = -16.08f;

        [Header("Prefab & Visibility")]
        [SerializeField] private GameObject plugVisualPrefab;
        [SerializeField] private bool showPlugVisual = true;
        [SerializeField] private bool useForeskinVariant = false;
        [SerializeField] private bool enablePlugMosaic = true;

        [Header("Fixed-Base Pelvis Anchor & Shaft Bend (Default)")]
        [Tooltip("Locks base & L/R bulges rigidly onto the active partner pelvis while bending ONLY the shaft chain (GST_HBC.001..003) along the GPZ plug direction.")]
        [SerializeField] private bool lockBaseAndBulgesToPartnerPelvis = true;
        [Tooltip("Forward distance from partner Hips bone along pelvis anatomical forward (user-approved T-pose: 0.086m = pubicFront 0.098m - 0.012m embed).")]
        [Range(0.03f, 0.16f)] [SerializeField] private float pelvisAnchorForwardMeters = 0.086f;
        [Tooltip("Vertical offset from partner Hips bone along pelvis anatomical up (user-approved T-pose: -0.012m).")]
        [Range(-0.08f, 0.06f)] [SerializeField] private float pelvisAnchorUpMeters = -0.012f;
        [Tooltip("Uniform scale of the fixed-base plug model relative to partner scale (1.04 matches 0.135m calibrated plug length).")]
        [Range(0.75f, 1.35f)] [SerializeField] private float fixedBaseScale = 1.04f;
        [Tooltip("Fraction of total shaft bend applied to GST_HBC.001 (root junction, 63 shared vertices).")]
        [Range(0f, 1f)] [SerializeField] private float bendWeightBone1 = 0.35f;
        [Tooltip("Fraction of total shaft bend applied to GST_HBC.002 (lower shaft).")]
        [Range(0f, 1f)] [SerializeField] private float bendWeightBone2 = 0.40f;
        [Tooltip("Fraction of total shaft bend applied to GST_HBC.003 (mid shaft).")]
        [Range(0f, 1f)] [SerializeField] private float bendWeightBone3 = 0.25f;
        [Tooltip("Optional radial thickness multiplier (1.0 = natural uniform proportions).")]
        [Range(0.75f, 1.35f)] [SerializeField] private float radialScaleMultiplier = 1.0f;

        [Header("Fallback Rigid Alignment (When No Partner Rig Is Active)")]
        [Range(0f, 0.06f)] [SerializeField] private float fallbackBaseEmbedMeters = 0.015f;
        [Range(0.75f, 1.35f)] [SerializeField] private float extraScaleMultiplier = 1.0f;

        private GPZOpenXRContactBridge _gpz;
        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private KneelUprightPartnerController _kneelCtrl;
        private Kneel02PartnerController _kneel02Ctrl;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SupineStraddlePartnerController _supineCtrl;

        private GameObject _plugRootGo;
        private GameObject _plugModelGo;
        private GameObject _stdMeshGo;
        private GameObject _foreskinMeshGo;
        private GameObject _mosaicRootGo;
        private GameObject _stdMosaicMeshGo;
        private GameObject _foreskinMosaicMeshGo;
        private SkinnedMeshRenderer[] _plugSmrs = Array.Empty<SkinnedMeshRenderer>();
        private bool _lastAppliedForeskin;
        private bool _lastAppliedMosaic = true;

        // Cached plug rig bones & bind-pose local rotations
        private Transform _shaftBone1;
        private Transform _shaftBone2;
        private Transform _shaftBone3;
        private Transform _shaftBone5;
        private Transform _bulgeBoneL2;
        private Transform _bulgeBoneR2;
        private Quaternion _restLocalRot1 = Quaternion.identity;
        private Quaternion _restLocalRot2 = Quaternion.identity;
        private Quaternion _restLocalRot3 = Quaternion.identity;
        private float _tipForwardBeyondBone5 = 0.044f;
        private bool _hasBindShaftGeom;
        private Vector3 _bindP1Local;
        private Vector3 _bindS12Local;
        private Vector3 _bindS23Local;
        private Vector3 _bindS35Local;
        private Vector3 _bindShaftDirLocal = DefaultLocalShaftDir;

        // Cached fallback rigid alignment frame
        private Quaternion _localAlignRot = Quaternion.identity;
        private Vector3 _alignedBaseLocal;
        private float _rawMeshLength = DefaultLocalMaxT - DefaultLocalMinT;

        // Cached partner pelvis bone refs (zero GetComponent allocation per frame)
        private GameObject _cachedPartnerGo;
        private Transform _cachedPartnerHips;
        private Transform _cachedPartnerSpine;
        private Transform _cachedPartnerChest;
        private Transform _cachedPartnerThighL;
        private Transform _cachedPartnerThighR;

        public GameObject PlugVisualPrefab => plugVisualPrefab;
        public GameObject ActivePlugInstance => _plugRootGo;
        public bool IsPlugVisible => _plugRootGo != null && _plugRootGo.activeSelf;
        public bool HasPlugMosaicObject => _mosaicRootGo != null;
        public bool IsPlugMosaicActive => _mosaicRootGo != null && _mosaicRootGo.activeInHierarchy;
        public bool EnablePlugMosaic => enablePlugMosaic;
        public bool IsUsingPelvisLockedBase { get; private set; }
        public Vector3 LastVisualBaseWorld { get; private set; }
        public Vector3 LastVisualTipWorld { get; private set; }
        public Vector3 LastVisualTipDirectionWorld { get; private set; } = Vector3.forward;
        public Vector3 LastTargetTipWorld { get; private set; }
        public GameObject LastActivePartnerInstance { get; private set; }
        public SkinnedMeshRenderer ActivePlugPrimarySmr
        {
            get
            {
                GameObject activeMeshGo = useForeskinVariant && _foreskinMeshGo != null ? _foreskinMeshGo : _stdMeshGo;
                if (activeMeshGo != null && activeMeshGo.activeInHierarchy)
                    return activeMeshGo.GetComponent<SkinnedMeshRenderer>();
                return null;
            }
        }
        public float LastTipErrorMeters { get; private set; }
        public float LastShaftAngleErrorDeg { get; private set; }
        public float LastShaftBendAngleDeg { get; private set; }
        public Vector3 LastDorsalUpWorld { get; private set; } = Vector3.up;
        public Vector3 LastPelvisForwardWorld { get; private set; } = Vector3.forward;
        public string LastActiveControllerName { get; private set; } = string.Empty;

        private void Awake()
        {
            CacheControllers();
        }

        private void OnEnable()
        {
            CacheControllers();
        }

        private void OnDisable()
        {
            if (_plugRootGo != null && _plugRootGo.activeSelf)
                _plugRootGo.SetActive(false);
        }

        private void OnDestroy()
        {
            DestroyRuntimePlug();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;
            StepPlugVisualSync();
        }

        public void SetShowPlugVisual(bool show)
        {
            showPlugVisual = show;
            if (!show && _plugRootGo != null && _plugRootGo.activeSelf)
                _plugRootGo.SetActive(false);
        }

        public void SetUseForeskinVariant(bool useForeskin)
        {
            useForeskinVariant = useForeskin;
            ApplyMeshVariantSelection();
        }

        public void SetEnablePlugMosaic(bool enable)
        {
            enablePlugMosaic = enable;
            ApplyMeshVariantSelection();
        }

        /// <summary>
        /// Synchronizes the visual plug instance to the active partner pelvis (fixed base + L/R bulges)
        /// and bends ONLY the shaft chain along the live GPZ plug direction.
        /// Public so deterministic EditMode diagnostics match PlayMode 1:1.
        /// </summary>
        public void StepPlugVisualSync()
        {
            CacheControllers();

            if (!showPlugVisual || plugVisualPrefab == null || _gpz == null ||
                _gpz.worldPlugTransform == null ||
                !_gpz.worldPlugTransform.gameObject.activeInHierarchy ||
                _gpz.activeSocketMode == CleavageSocketMode.None)
            {
                if (_plugRootGo != null && _plugRootGo.activeSelf)
                    _plugRootGo.SetActive(false);
                LastActiveControllerName = string.Empty;
                LastActivePartnerInstance = null;
                IsUsingPelvisLockedBase = false;
                return;
            }

            EnsureRuntimePlugInstance();
            if (_plugRootGo == null || _plugModelGo == null)
                return;

            if (!_plugRootGo.activeSelf)
                _plugRootGo.SetActive(true);

            Transform plugTf = _gpz.worldPlugTransform;
            Vector3 plugBaseW = plugTf.position;
            Vector3 plugAxisW = plugTf.forward;
            if (plugAxisW.sqrMagnitude < 1e-6f)
                plugAxisW = Vector3.forward;
            else
                plugAxisW.Normalize();

            bool isNipple = _gpz.activeSocketMode == CleavageSocketMode.NippleRight ||
                            _gpz.activeSocketMode == CleavageSocketMode.NippleLeft;
            float targetLen = Mathf.Max(0.06f, isNipple ? _gpz.nipplePlugLengthMeters : _gpz.plugLengthMeters);
            LastTargetTipWorld = plugBaseW + plugAxisW * targetLen;

            GameObject activePartner = ResolveActivePartnerAndMode(out string ctrlName);
            LastActiveControllerName = ctrlName;
            LastActivePartnerInstance = activePartner;

            if (lockBaseAndBulgesToPartnerPelvis &&
                _shaftBone1 != null && _shaftBone2 != null && _shaftBone3 != null && _shaftBone5 != null &&
                TryGetPartnerPelvisFrame(activePartner, out Vector3 pelvisPosW, out Vector3 pelvisFwdW, out Vector3 pelvisUpW, out float partnerScale))
            {
                // Strictly gated to Scene 1 (Kneel02 NippleRight / NippleLeft): pass live anatomical nipple apex
                // so the curved 3-bone shaft passes dead-center through the breast tip with zero curvature bow drift.
                bool useNippleCenterAim = false;
                Vector3 liveNippleAimW = Vector3.zero;
                float nippleAimWeight = 0f;
                if (isNipple && _kneel02Ctrl != null && _kneel02Ctrl.Kneel02PartnerActive && _kneel02Ctrl.enableLiveNippleCenterTracking)
                {
                    float wf = Mathf.Clamp01(_kneel02Ctrl.CurrentWithdrawFactor01);
                    nippleAimWeight = 1f - Mathf.SmoothStep(0f, 0.35f, wf);
                    if (nippleAimWeight > 1e-4f && _gpz.GetLiveCleavageSocketWorld(_gpz.activeSocketMode, out liveNippleAimW, out _))
                        useNippleCenterAim = true;
                }

                ApplyPelvisLockedFixedBaseAndBentShaft(
                    pelvisPosW, pelvisFwdW, pelvisUpW, partnerScale, plugAxisW, targetLen,
                    useNippleCenterAim, liveNippleAimW, nippleAimWeight);
            }
            else
            {
                ApplyFallbackRigidPlugAlignment(activePartner, plugTf, plugBaseW, plugAxisW, targetLen);
            }

            if (_lastAppliedForeskin != useForeskinVariant || _lastAppliedMosaic != enablePlugMosaic)
                ApplyMeshVariantSelection();
        }

        /// <summary>
        /// Pure-math query (no scene mutation) returning the exact world-space vector from the pelvis pubic anchor
        /// (anchorPosW) to the curved 3-bone shaft centerline point at axial projection targetAxialDistMeters
        /// along targetPlugAxisW. Used by Kneel02PartnerController (Scene 1 only) so the naturally-bent shaft
        /// enters dead-center through the live anatomical nipple apex without over-bending into a J-hook.
        /// </summary>
        public bool TryComputeCurvedShaftPointOffset(
            Vector3 pelvisFwdW,
            Vector3 pelvisUpW,
            Vector3 targetPlugAxisW,
            float targetLen,
            float targetAxialDistMeters,
            out Vector3 shaftPointOffsetFromAnchorW)
        {
            shaftPointOffsetFromAnchorW = Vector3.zero;
            if (!lockBaseAndBulgesToPartnerPelvis || plugVisualPrefab == null)
                return false;
            EnsureRuntimePlugInstance();
            if (!_hasBindShaftGeom)
                return false;

            Vector3 pFwd = pelvisFwdW.sqrMagnitude > 1e-6f ? pelvisFwdW.normalized : Vector3.forward;
            Vector3 pUp = pelvisUpW.sqrMagnitude > 1e-6f ? pelvisUpW.normalized : Vector3.up;
            Vector3 tAxis = targetPlugAxisW.sqrMagnitude > 1e-6f ? targetPlugAxisW.normalized : pFwd;

            Quaternion anchorRotW = Quaternion.LookRotation(pFwd, pUp);
            float lenScaleRatio = Mathf.Clamp(targetLen / 0.135f, 0.80f, 1.30f);
            float uScale = fixedBaseScale * extraScaleMultiplier * lenScaleRatio;
            Vector3 radScaleVec = new Vector3(radialScaleMultiplier, radialScaleMultiplier, 1f);

            Vector3 ScaleLocal(Vector3 v) => new Vector3(v.x * radScaleVec.x, v.y * radScaleVec.y, v.z * radScaleVec.z) * uScale;

            Vector3 p0 = anchorRotW * ScaleLocal(_bindP1Local);
            Vector3 s12W = anchorRotW * ScaleLocal(_bindS12Local);
            Vector3 s23W = anchorRotW * ScaleLocal(_bindS23Local);
            Vector3 s35W = anchorRotW * ScaleLocal(_bindS35Local);
            Vector3 restDirW = (s12W + s23W + s35W);
            restDirW = restDirW.sqrMagnitude > 1e-8f ? restDirW.normalized : (anchorRotW * _bindShaftDirLocal.normalized);

            float wSum = bendWeightBone1 + bendWeightBone2 + bendWeightBone3;
            float w1 = wSum > 1e-4f ? bendWeightBone1 / wSum : 0.35f;
            float w2 = wSum > 1e-4f ? bendWeightBone2 / wSum : 0.40f;
            float w3 = wSum > 1e-4f ? bendWeightBone3 / wSum : 0.25f;

            Quaternion totalDelta = Quaternion.FromToRotation(restDirW, tAxis);
            Quaternion q1 = Quaternion.Slerp(Quaternion.identity, totalDelta, w1);
            Quaternion q2 = Quaternion.Slerp(Quaternion.identity, totalDelta, w2) * q1;
            Quaternion q3 = Quaternion.Slerp(Quaternion.identity, totalDelta, w3) * q2;

            Vector3 p1 = p0 + q1 * s12W;
            Vector3 p2 = p1 + q2 * s23W;
            Vector3 p3 = p2 + q3 * s35W;
            Vector3 tipDirW = (p3 - p2).sqrMagnitude > 1e-8f ? (p3 - p2).normalized : tAxis;
            Vector3 p4 = p3 + tipDirW * (_tipForwardBeyondBone5 * uScale);

            shaftPointOffsetFromAnchorW = EvalShaftPolylineAtAxialProjection(p0, p1, p2, p3, p4, tAxis, targetAxialDistMeters);
            return true;
        }

        private static Vector3 EvalShaftPolylineAtAxialProjection(
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 p4,
            Vector3 axisW, float targetAxialDist)
        {
            float a0 = Vector3.Dot(p0, axisW);
            float a1 = Vector3.Dot(p1, axisW);
            float a2 = Vector3.Dot(p2, axisW);
            float a3 = Vector3.Dot(p3, axisW);
            float a4 = Vector3.Dot(p4, axisW);

            if (targetAxialDist <= a0)
            {
                float d01 = a1 - a0;
                if (Mathf.Abs(d01) > 1e-5f)
                    return p0 + (p1 - p0) * ((targetAxialDist - a0) / d01);
                return p0;
            }
            if (targetAxialDist <= a1 && a1 > a0 + 1e-5f)
                return Vector3.Lerp(p0, p1, (targetAxialDist - a0) / (a1 - a0));
            if (targetAxialDist <= a2 && a2 > a1 + 1e-5f)
                return Vector3.Lerp(p1, p2, (targetAxialDist - a1) / (a2 - a1));
            if (targetAxialDist <= a3 && a3 > a2 + 1e-5f)
                return Vector3.Lerp(p2, p3, (targetAxialDist - a2) / (a3 - a2));
            if (a4 > a3 + 1e-5f)
                return Vector3.Lerp(p3, p4, Mathf.Clamp01((targetAxialDist - a3) / (a4 - a3)));
            return p4;
        }

        private void ApplyPelvisLockedFixedBaseAndBentShaft(
            Vector3 pelvisPosW,
            Vector3 pelvisFwdW,
            Vector3 pelvisUpW,
            float partnerScale,
            Vector3 targetPlugAxisW,
            float targetLen,
            bool useNippleCenterAim = false,
            Vector3 liveNippleWorld = default,
            float nippleAimWeight = 0f)
        {
            IsUsingPelvisLockedBase = true;
            LastPelvisForwardWorld = pelvisFwdW;
            LastDorsalUpWorld = Vector3.ProjectOnPlane(pelvisUpW, targetPlugAxisW).sqrMagnitude > 1e-5f
                ? Vector3.ProjectOnPlane(pelvisUpW, targetPlugAxisW).normalized
                : pelvisUpW;

            // 1. Place root (base + L/R bulges) rigidly on the partner's front pubic wall at user-approved offset
            float pScale = Mathf.Clamp(partnerScale, 0.7f, 1.4f);
            Vector3 anchorPosW = pelvisPosW
                + pelvisFwdW * (pelvisAnchorForwardMeters * pScale)
                + pelvisUpW * (pelvisAnchorUpMeters * pScale);
            Quaternion anchorRotW = Quaternion.LookRotation(pelvisFwdW, pelvisUpW);

            float lenScaleRatio = Mathf.Clamp(targetLen / 0.135f, 0.80f, 1.30f);
            float uScale = fixedBaseScale * extraScaleMultiplier * lenScaleRatio;

            _plugRootGo.transform.SetPositionAndRotation(anchorPosW, anchorRotW);
            _plugRootGo.transform.localScale = Vector3.one * uScale;
            _plugModelGo.transform.localPosition = Vector3.zero;
            _plugModelGo.transform.localRotation = Quaternion.identity;
            _plugModelGo.transform.localScale = new Vector3(radialScaleMultiplier, radialScaleMultiplier, 1f);

            // 2. Reset shaft bones to exact bind pose before computing smooth distributed bend
            _shaftBone1.localRotation = _restLocalRot1;
            _shaftBone2.localRotation = _restLocalRot2;
            _shaftBone3.localRotation = _restLocalRot3;

            Vector3 restShaftDirW = (_shaftBone5.position - _shaftBone1.position);
            if (restShaftDirW.sqrMagnitude < 1e-8f)
                restShaftDirW = anchorRotW * DefaultLocalShaftDir.normalized;
            else
                restShaftDirW.Normalize();

            // 3. Distribute shortest-arc swing across GST_HBC.001 / .002 / .003 so ONLY the shaft & tip
            //    reorient cleanly while GST_HBC_root and GST_HBC_L/R remain 100% locked on pelvis!
            float wSum = bendWeightBone1 + bendWeightBone2 + bendWeightBone3;
            float w1 = wSum > 1e-4f ? bendWeightBone1 / wSum : 0.35f;
            float w2 = wSum > 1e-4f ? bendWeightBone2 / wSum : 0.40f;
            float w3 = wSum > 1e-4f ? bendWeightBone3 / wSum : 0.25f;

            Vector3 solveDirW = targetPlugAxisW;
            if (useNippleCenterAim && nippleAimWeight > 1e-4f)
            {
                // Strictly Scene 1 (Kneel02) gentle residual polish:
                // Kneel02PartnerController already aligned the curved shaft point onto liveNippleWorld via
                // TryComputeCurvedShaftPointOffset; this small <=10 deg polish removes any tiny residual
                // (e.g. when leg-sphere reach guard gently limits Hips shift by 1-2mm) without ever over-bending.
                Vector3 shaftRootW = _shaftBone1.position;
                float rawDNip = Vector3.Dot(liveNippleWorld - shaftRootW, targetPlugAxisW);
                if (rawDNip > 0.015f)
                {
                    Vector3 iterDir = targetPlugAxisW;
                    for (int it = 0; it < 4; it++)
                    {
                        _shaftBone1.localRotation = _restLocalRot1;
                        _shaftBone2.localRotation = _restLocalRot2;
                        _shaftBone3.localRotation = _restLocalRot3;
                        Quaternion qIter = Quaternion.FromToRotation(restShaftDirW, iterDir);
                        _shaftBone1.rotation = Quaternion.Slerp(Quaternion.identity, qIter, w1) * _shaftBone1.rotation;
                        _shaftBone2.rotation = Quaternion.Slerp(Quaternion.identity, qIter, w2) * _shaftBone2.rotation;
                        _shaftBone3.rotation = Quaternion.Slerp(Quaternion.identity, qIter, w3) * _shaftBone3.rotation;

                        Vector3 p0 = _shaftBone1.position;
                        Vector3 p1 = _shaftBone2.position;
                        Vector3 p2 = _shaftBone3.position;
                        Vector3 p3 = _shaftBone5.position;
                        Vector3 tipDir = (p3 - p2).sqrMagnitude > 1e-8f ? (p3 - p2).normalized : iterDir;
                        Vector3 p4 = p3 + tipDir * (_tipForwardBeyondBone5 * uScale);
                        Vector3 pAtNip = EvalShaftPolylineAtAxialProjection(p0, p1, p2, p3, p4, targetPlugAxisW, Vector3.Dot(liveNippleWorld, targetPlugAxisW));
                        Vector3 curVec = pAtNip - p0;
                        Vector3 desVec = liveNippleWorld - p0;
                        if (curVec.sqrMagnitude < 1e-6f || desVec.sqrMagnitude < 1e-6f) break;
                        Quaternion qErr = Quaternion.FromToRotation(curVec.normalized, desVec.normalized);
                        Vector3 nextDir = (qErr * iterDir).normalized;
                        // Cap polish to <= 10 deg from natural targetPlugAxisW so the shaft never forms a J-hook
                        float polishAng = Vector3.Angle(targetPlugAxisW, nextDir);
                        if (polishAng > 10f)
                            nextDir = Vector3.Slerp(targetPlugAxisW, nextDir, 10f / polishAng).normalized;
                        iterDir = nextDir;
                    }
                    solveDirW = Vector3.Slerp(targetPlugAxisW, iterDir, nippleAimWeight).normalized;
                    _shaftBone1.localRotation = _restLocalRot1;
                    _shaftBone2.localRotation = _restLocalRot2;
                    _shaftBone3.localRotation = _restLocalRot3;
                }
            }

            Quaternion totalDelta = Quaternion.FromToRotation(restShaftDirW, solveDirW);
            LastShaftBendAngleDeg = Vector3.Angle(restShaftDirW, solveDirW);

            _shaftBone1.rotation = Quaternion.Slerp(Quaternion.identity, totalDelta, w1) * _shaftBone1.rotation;
            _shaftBone2.rotation = Quaternion.Slerp(Quaternion.identity, totalDelta, w2) * _shaftBone2.rotation;
            _shaftBone3.rotation = Quaternion.Slerp(Quaternion.identity, totalDelta, w3) * _shaftBone3.rotation;

            Vector3 liveTipDirW = (_shaftBone5.position - _shaftBone3.position).normalized;
            LastShaftAngleErrorDeg = Vector3.Angle(liveTipDirW, targetPlugAxisW);
            LastVisualBaseWorld = anchorPosW;
            LastVisualTipDirectionWorld = liveTipDirW;
            LastVisualTipWorld = _shaftBone5.position + liveTipDirW * (_tipForwardBeyondBone5 * uScale);
            LastTipErrorMeters = Vector3.Distance(LastVisualTipWorld, LastTargetTipWorld);
        }

        private void ApplyFallbackRigidPlugAlignment(
            GameObject activePartner,
            Transform plugTf,
            Vector3 plugBaseW,
            Vector3 plugAxisW,
            float targetLen)
        {
            IsUsingPelvisLockedBase = false;
            if (_shaftBone1 != null) _shaftBone1.localRotation = _restLocalRot1;
            if (_shaftBone2 != null) _shaftBone2.localRotation = _restLocalRot2;
            if (_shaftBone3 != null) _shaftBone3.localRotation = _restLocalRot3;

            Vector3 dorsalUpW = ComputeFallbackDorsalUp(activePartner, plugTf, plugAxisW);
            LastDorsalUpWorld = dorsalUpW;
            LastPelvisForwardWorld = plugAxisW;

            Quaternion targetFrameRot = Quaternion.LookRotation(plugAxisW, dorsalUpW);
            float totalVisualLen = (targetLen + fallbackBaseEmbedMeters) * extraScaleMultiplier;
            float axialScale = totalVisualLen / Mathf.Max(0.05f, _rawMeshLength);
            float radScale = axialScale * radialScaleMultiplier;

            _plugRootGo.transform.SetPositionAndRotation(plugBaseW, targetFrameRot);
            _plugRootGo.transform.localScale = new Vector3(radScale, radScale, axialScale);
            _plugModelGo.transform.localRotation = _localAlignRot;
            _plugModelGo.transform.localScale = Vector3.one;
            _plugModelGo.transform.localPosition = new Vector3(
                -_alignedBaseLocal.x,
                -_alignedBaseLocal.y,
                -_alignedBaseLocal.z - (fallbackBaseEmbedMeters / Mathf.Max(1e-4f, axialScale)));

            LastVisualBaseWorld = _plugRootGo.transform.TransformPoint(new Vector3(0f, 0f, -fallbackBaseEmbedMeters / Mathf.Max(1e-4f, axialScale)));
            LastVisualTipDirectionWorld = plugAxisW;
            LastVisualTipWorld = _plugRootGo.transform.TransformPoint(new Vector3(0f, 0f, _rawMeshLength - fallbackBaseEmbedMeters / Mathf.Max(1e-4f, axialScale)));
            LastTipErrorMeters = Vector3.Distance(LastVisualTipWorld, LastTargetTipWorld);
            LastShaftAngleErrorDeg = 0f;
            LastShaftBendAngleDeg = 0f;
        }

        private bool TryGetPartnerPelvisFrame(
            GameObject partnerGo,
            out Vector3 pelvisPosW,
            out Vector3 pelvisFwdW,
            out Vector3 pelvisUpW,
            out float partnerScale)
        {
            pelvisPosW = Vector3.zero;
            pelvisFwdW = Vector3.forward;
            pelvisUpW = Vector3.up;
            partnerScale = 1f;

            if (partnerGo == null || !partnerGo.activeInHierarchy)
                return false;

            CachePartnerBonesIfNeeded(partnerGo);
            if (_cachedPartnerHips == null)
                return false;

            pelvisPosW = _cachedPartnerHips.position;
            Vector3 ls = partnerGo.transform.lossyScale;
            partnerScale = (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f;
            if (partnerScale < 0.1f) partnerScale = 1f;

            // Compute exact T-pose-consistent anatomical pelvis frame from the rigid pelvis bone triangle
            // (LeftUpperLeg, RightUpperLeg, Spine) so the frame is 100% invariant to leg/spine rotations!
            if (_cachedPartnerThighL != null && _cachedPartnerThighR != null && _cachedPartnerSpine != null)
            {
                Vector3 thighL = _cachedPartnerThighL.position;
                Vector3 thighR = _cachedPartnerThighR.position;
                Vector3 pRight = thighR - thighL;
                if (pRight.sqrMagnitude > 1e-6f)
                {
                    pRight.Normalize();
                    Vector3 thighMid = 0.5f * (thighL + thighR);
                    Vector3 spineProj = Vector3.ProjectOnPlane(_cachedPartnerSpine.position - thighMid, pRight);
                    if (spineProj.sqrMagnitude > 1e-6f)
                    {
                        // Compensate the rigid +16.08deg forward pitch of (thighMid -> spine_01) in bind T-pose
                        pelvisUpW = (Quaternion.AngleAxis(PelvisSpinePitchCompDeg, pRight) * spineProj.normalized).normalized;
                        // Unity left-handed: Cross(Right, Up) == Forward
                        pelvisFwdW = Vector3.Cross(pRight, pelvisUpW).normalized;
                        return true;
                    }
                }
            }

            return false;
        }

        private void CachePartnerBonesIfNeeded(GameObject partnerGo)
        {
            if (_cachedPartnerGo == partnerGo)
                return;

            _cachedPartnerGo = partnerGo;
            _cachedPartnerHips = null;
            _cachedPartnerSpine = null;
            _cachedPartnerChest = null;
            _cachedPartnerThighL = null;
            _cachedPartnerThighR = null;

            if (partnerGo == null)
                return;

            Animator pAnim = partnerGo.GetComponentInChildren<Animator>(true);
            if (pAnim != null && pAnim.isHuman)
            {
                _cachedPartnerHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                _cachedPartnerSpine = pAnim.GetBoneTransform(HumanBodyBones.Spine);
                _cachedPartnerChest = pAnim.GetBoneTransform(HumanBodyBones.Chest)
                                   ?? _cachedPartnerSpine
                                   ?? pAnim.GetBoneTransform(HumanBodyBones.Head);
                _cachedPartnerThighL = pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                _cachedPartnerThighR = pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            }

            if (_cachedPartnerHips == null) _cachedPartnerHips = FindChildByName(partnerGo.transform, "pelvis");
            if (_cachedPartnerSpine == null) _cachedPartnerSpine = FindChildByName(partnerGo.transform, "spine_01");
            if (_cachedPartnerChest == null) _cachedPartnerChest = FindChildByName(partnerGo.transform, "spine_02") ?? _cachedPartnerSpine;
            if (_cachedPartnerThighL == null) _cachedPartnerThighL = FindChildByName(partnerGo.transform, "thigh_l");
            if (_cachedPartnerThighR == null) _cachedPartnerThighR = FindChildByName(partnerGo.transform, "thigh_r");
        }

        public void DestroyRuntimePlug()
        {
            if (_plugRootGo != null)
            {
                if (Application.isPlaying) Destroy(_plugRootGo);
                else DestroyImmediate(_plugRootGo);
                _plugRootGo = null;
                _plugModelGo = null;
                _stdMeshGo = null;
                _foreskinMeshGo = null;
                _mosaicRootGo = null;
                _stdMosaicMeshGo = null;
                _foreskinMosaicMeshGo = null;
                _shaftBone1 = null;
                _shaftBone2 = null;
                _shaftBone3 = null;
                _shaftBone5 = null;
                _bulgeBoneL2 = null;
                _bulgeBoneR2 = null;
                _plugSmrs = Array.Empty<SkinnedMeshRenderer>();
            }
        }

        private void EnsureRuntimePlugInstance()
        {
            if (_plugRootGo != null && _plugModelGo != null)
                return;

            DestroyRuntimePlug();
            if (plugVisualPrefab == null)
                return;

            _plugRootGo = new GameObject("GST_HBC_PlugVisual_Runtime");
            if (Application.isPlaying)
                _plugRootGo.hideFlags = HideFlags.DontSave;

            _plugModelGo = Instantiate(plugVisualPrefab, _plugRootGo.transform, false);
            _plugModelGo.name = "PlugModel";
            if (Application.isPlaying)
                _plugModelGo.hideFlags = HideFlags.DontSave;

            _plugModelGo.transform.localPosition = Vector3.zero;
            _plugModelGo.transform.localRotation = Quaternion.identity;
            _plugModelGo.transform.localScale = Vector3.one;

            foreach (var col in _plugModelGo.GetComponentsInChildren<Collider>(true))
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            var anim = _plugModelGo.GetComponent<Animator>();
            if (anim != null)
            {
                if (Application.isPlaying) Destroy(anim);
                else DestroyImmediate(anim);
            }

            Transform mosaicRootTf = FindChildByName(_plugModelGo.transform, "GST_HBC_PlugMosaic");
            _mosaicRootGo = mosaicRootTf != null ? mosaicRootTf.gameObject : null;

            _plugSmrs = _plugModelGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < _plugSmrs.Length; i++)
            {
                var smr = _plugSmrs[i];
                if (smr == null) continue;
                smr.quality = SkinQuality.Bone4;
                smr.updateWhenOffscreen = true;
                if (string.Equals(smr.gameObject.name, "GST_HBC_STD", StringComparison.OrdinalIgnoreCase))
                    _stdMeshGo = smr.gameObject;
                else if (string.Equals(smr.gameObject.name, "GST_HBC_Foreskin", StringComparison.OrdinalIgnoreCase))
                    _foreskinMeshGo = smr.gameObject;
                else if (string.Equals(smr.gameObject.name, "GST_HBC_STD_Mosaic", StringComparison.OrdinalIgnoreCase))
                    _stdMosaicMeshGo = smr.gameObject;
                else if (string.Equals(smr.gameObject.name, "GST_HBC_Foreskin_Mosaic", StringComparison.OrdinalIgnoreCase))
                    _foreskinMosaicMeshGo = smr.gameObject;
            }

            CachePlugRigBonesAndCalibration(_plugModelGo.transform);
            ApplyMeshVariantSelection();
        }

        private void CachePlugRigBonesAndCalibration(Transform modelRoot)
        {
            _shaftBone1 = FindChildByName(modelRoot, "GST_HBC.001");
            _shaftBone2 = FindChildByName(modelRoot, "GST_HBC.002");
            _shaftBone3 = FindChildByName(modelRoot, "GST_HBC.003");
            _shaftBone5 = FindChildByName(modelRoot, "GST_HBC.005");
            _bulgeBoneL2 = FindChildByName(modelRoot, "GST_HBC_L.002");
            _bulgeBoneR2 = FindChildByName(modelRoot, "GST_HBC_R.002");

            if (_shaftBone1 != null) _restLocalRot1 = _shaftBone1.localRotation;
            if (_shaftBone2 != null) _restLocalRot2 = _shaftBone2.localRotation;
            if (_shaftBone3 != null) _restLocalRot3 = _shaftBone3.localRotation;

            _hasBindShaftGeom = _shaftBone1 != null && _shaftBone2 != null && _shaftBone3 != null && _shaftBone5 != null;
            if (_hasBindShaftGeom)
            {
                Vector3 bp1 = modelRoot.InverseTransformPoint(_shaftBone1.position);
                Vector3 bp2 = modelRoot.InverseTransformPoint(_shaftBone2.position);
                Vector3 bp3 = modelRoot.InverseTransformPoint(_shaftBone3.position);
                Vector3 bp5 = modelRoot.InverseTransformPoint(_shaftBone5.position);
                _bindP1Local = bp1;
                _bindS12Local = bp2 - bp1;
                _bindS23Local = bp3 - bp2;
                _bindS35Local = bp5 - bp3;
                Vector3 bd = bp5 - bp1;
                _bindShaftDirLocal = bd.sqrMagnitude > 1e-8f ? bd.normalized : DefaultLocalShaftDir.normalized;
            }

            Vector3 p0 = DefaultLocalShaftOrigin;
            Vector3 shaftDir = DefaultLocalShaftDir.normalized;
            Vector3 dorsalDir = DefaultLocalDorsalDir.normalized;

            if (_shaftBone1 != null && _shaftBone5 != null)
            {
                p0 = modelRoot.InverseTransformPoint(_shaftBone1.position);
                Vector3 p5 = modelRoot.InverseTransformPoint(_shaftBone5.position);
                Vector3 d = p5 - p0;
                if (d.sqrMagnitude > 1e-6f)
                {
                    shaftDir = d.normalized;
                    float bone1To5Len = d.magnitude;
                    _tipForwardBeyondBone5 = Mathf.Max(0.02f, DefaultLocalMaxT - bone1To5Len);
                }

                if (_bulgeBoneL2 != null && _bulgeBoneR2 != null)
                {
                    Vector3 scrotMid = 0.5f * (modelRoot.InverseTransformPoint(_bulgeBoneL2.position) + modelRoot.InverseTransformPoint(_bulgeBoneR2.position));
                    Vector3 ventral = Vector3.ProjectOnPlane(scrotMid - p0, shaftDir);
                    if (ventral.sqrMagnitude > 1e-6f)
                        dorsalDir = (-ventral).normalized;
                }
            }

            Quaternion prefabAxisRot = Quaternion.LookRotation(shaftDir, dorsalDir);
            _localAlignRot = Quaternion.Inverse(prefabAxisRot);

            Vector3 localBasePt = p0 + shaftDir * DefaultLocalMinT;
            _alignedBaseLocal = _localAlignRot * localBasePt;
            _rawMeshLength = DefaultLocalMaxT - DefaultLocalMinT;
        }

        private void ApplyMeshVariantSelection()
        {
            _lastAppliedForeskin = useForeskinVariant;
            _lastAppliedMosaic = enablePlugMosaic;
            if (_stdMeshGo != null && _foreskinMeshGo != null)
            {
                _stdMeshGo.SetActive(!useForeskinVariant);
                _foreskinMeshGo.SetActive(useForeskinVariant);
            }
            if (_mosaicRootGo != null)
            {
                if (_mosaicRootGo.activeSelf != enablePlugMosaic)
                    _mosaicRootGo.SetActive(enablePlugMosaic);
            }
            if (_stdMosaicMeshGo != null)
                _stdMosaicMeshGo.SetActive(!useForeskinVariant);
            if (_foreskinMosaicMeshGo != null)
                _foreskinMosaicMeshGo.SetActive(useForeskinVariant);
        }

        private GameObject ResolveActivePartnerAndMode(out string ctrlName)
        {
            if (_seizaCtrl != null && _seizaCtrl.SeizaPartnerActive)
            {
                ctrlName = "SeizaSupine";
                return _seizaCtrl.ActivePartnerInstance;
            }
            if (_forearmCtrl != null && _forearmCtrl.ForearmLegGrabActive)
            {
                ctrlName = "ForearmLegGrab";
                return _forearmCtrl.ActivePartnerInstance;
            }
            if (_kneel02Ctrl != null && _kneel02Ctrl.Kneel02PartnerActive)
            {
                ctrlName = "Kneel02";
                return _kneel02Ctrl.ActivePartnerInstance;
            }
            if (_kneelCtrl != null && _kneelCtrl.KneelPartnerActive)
            {
                ctrlName = "KneelUpright";
                return _kneelCtrl.ActivePartnerInstance;
            }
            if (_allFoursCtrl != null && (_allFoursCtrl.allFoursActive || _allFoursCtrl.HasActiveAllFoursStates))
            {
                ctrlName = "AllFours";
                return _allFoursCtrl.ActivePartnerInstance;
            }
            if (_supineCtrl != null && _supineCtrl.SupineStraddleActive)
            {
                ctrlName = "SupineStraddle";
                return _supineCtrl.ActivePartnerInstance;
            }

            ctrlName = "ExternalPlug";
            return null;
        }

        private Vector3 ComputeFallbackDorsalUp(GameObject partnerGo, Transform plugTf, Vector3 plugAxisW)
        {
            Vector3 desiredUp = Vector3.zero;
            if (partnerGo != null)
            {
                CachePartnerBonesIfNeeded(partnerGo);
                if (_cachedPartnerHips != null && _cachedPartnerChest != null)
                    desiredUp = Vector3.ProjectOnPlane(_cachedPartnerChest.position - _cachedPartnerHips.position, plugAxisW);
                if (desiredUp.sqrMagnitude < 1e-6f)
                    desiredUp = Vector3.ProjectOnPlane(partnerGo.transform.up, plugAxisW);
            }

            if (desiredUp.sqrMagnitude < 1e-6f && plugTf != null)
                desiredUp = Vector3.ProjectOnPlane(plugTf.up, plugAxisW);
            if (desiredUp.sqrMagnitude < 1e-6f)
                desiredUp = Vector3.ProjectOnPlane(Vector3.up, plugAxisW);
            if (desiredUp.sqrMagnitude < 1e-6f)
                desiredUp = Vector3.ProjectOnPlane(Vector3.forward, plugAxisW);

            return desiredUp.normalized;
        }

        private void CacheControllers()
        {
            if (_gpz == null) _gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);
            if (_seizaCtrl == null) _seizaCtrl = GetComponent<SeizaSupinePartnerController>();
            if (_forearmCtrl == null) _forearmCtrl = GetComponent<ForearmLegGrabPartnerController>();
            if (_kneelCtrl == null) _kneelCtrl = GetComponent<KneelUprightPartnerController>();
            if (_kneel02Ctrl == null) _kneel02Ctrl = GetComponent<Kneel02PartnerController>();
            if (_allFoursCtrl == null) _allFoursCtrl = GetComponent<AllFoursUpperBodyPostureController>();
            if (_supineCtrl == null) _supineCtrl = GetComponent<SupineStraddlePartnerController>();
        }

        private static Transform FindChildByName(Transform root, string name)
        {
            if (root == null) return null;
            if (string.Equals(root.name, name, StringComparison.Ordinal)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform f = FindChildByName(root.GetChild(i), name);
                if (f != null) return f;
            }
            return null;
        }

#if UNITY_EDITOR
        public void EditorBindPrefab(GameObject prefabAsset, float embedMeters = 0.015f)
        {
            plugVisualPrefab = prefabAsset;
            fallbackBaseEmbedMeters = embedMeters;
            lockBaseAndBulgesToPartnerPelvis = true;
            pelvisAnchorForwardMeters = 0.086f;
            pelvisAnchorUpMeters = -0.012f;
            fixedBaseScale = 1.04f;
            bendWeightBone1 = 0.35f;
            bendWeightBone2 = 0.40f;
            bendWeightBone3 = 0.25f;
            showPlugVisual = true;
        }
#endif
    }
}
