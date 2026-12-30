using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Attaches and aligns the commercial-clean plug visual Prefab (GST_HBC_Plug_v01.prefab)
    /// onto the live GPZ plug axis across ALL 5 scenes / 6 partner controllers without duplicating
    /// spawning logic or altering SoftBody / GPZ physics.
    ///
    /// Runs at DefaultExecutionOrder(12650) immediately after all partner controllers,
    /// SoftBodyBreastController (12000), SupinePlugCleavageTracker (12300), and
    /// GPZOpenXRContactBridge (12600) so worldPlugTransform is final for the current frame.
    ///
    /// Alignment invariants:
    ///   - Prefab shaft centerline (GST_HBC.001..005) is rotated onto worldPlugTransform +Z.
    ///   - Dorsal (+Y) roll is computed from the active partner's live Hips->Chest torso vector
    ///     projected perpendicular to the plug axis, guaranteeing anatomically right-side-up
    ///     orientation in standing, supine-partner, all-fours, and supine-straddle scenes.
    ///   - Tip lands exactly on plugBase + plugAxis * activePlugLength (matching GPZ_RealDent
    ///     and SoftBodyBreastController's capsule to &lt; 1mm), while the base collar embeds
    ///     cleanly into the partner pelvis by baseEmbedMeters with zero floating gap.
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

        [Header("Prefab & Visibility")]
        [SerializeField] private GameObject plugVisualPrefab;
        [SerializeField] private bool showPlugVisual = true;
        [SerializeField] private bool useForeskinVariant = false;

        [Header("Alignment Calibration")]
        [Tooltip("Extra axial embed (meters) behind worldPlugTransform base so the root collar sits flush against the partner pelvis while the glans tip stays locked on plugTipW.")]
        [Range(0f, 0.06f)] [SerializeField] private float baseEmbedMeters = 0.015f;
        [Tooltip("Additional uniform scale multiplier on top of length-matched scale.")]
        [Range(0.75f, 1.35f)] [SerializeField] private float extraScaleMultiplier = 1.0f;
        [Tooltip("Optional radial thickness multiplier (X/Y perpendicular to shaft) for fine cleavage-fit tuning.")]
        [Range(0.75f, 1.35f)] [SerializeField] private float radialScaleMultiplier = 1.0f;

        [Header("Per-Mode Optional Base Embed Overrides (Negative = Use Global)")]
        [SerializeField] private float kneelBaseEmbedOverride = -1f;
        [SerializeField] private float kneel02BaseEmbedOverride = -1f;
        [SerializeField] private float lapBaseEmbedOverride = -1f;
        [SerializeField] private float forearmBaseEmbedOverride = -1f;
        [SerializeField] private float allFoursBaseEmbedOverride = -1f;
        [SerializeField] private float supineBaseEmbedOverride = -1f;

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
        private SkinnedMeshRenderer[] _plugSmrs = Array.Empty<SkinnedMeshRenderer>();
        private bool _lastAppliedForeskin;

        // Cached calibrated prefab-local frame (computed from live bones once at spawn)
        private Quaternion _localAlignRot = Quaternion.identity;
        private Vector3 _alignedBaseLocal;
        private float _rawMeshLength = DefaultLocalMaxT - DefaultLocalMinT;

        // Cached partner torso bone refs (zero GetComponent allocation per frame)
        private GameObject _cachedPartnerGo;
        private Transform _cachedPartnerHips;
        private Transform _cachedPartnerChest;

        public GameObject PlugVisualPrefab => plugVisualPrefab;
        public GameObject ActivePlugInstance => _plugRootGo;
        public bool IsPlugVisible => _plugRootGo != null && _plugRootGo.activeSelf;
        public Vector3 LastVisualBaseWorld { get; private set; }
        public Vector3 LastVisualTipWorld { get; private set; }
        public Vector3 LastTargetTipWorld { get; private set; }
        public float LastTipErrorMeters { get; private set; }
        public Vector3 LastDorsalUpWorld { get; private set; } = Vector3.up;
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

        /// <summary>
        /// Synchronizes the visual plug instance to the active GPZ plug transform and partner anatomy.
        /// Public so deterministic EditMode diagnostics and batch preview rendering match PlayMode 1:1.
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

            GameObject activePartner = ResolveActivePartnerAndMode(out string ctrlName, out float modeEmbedOverride);
            LastActiveControllerName = ctrlName;

            Vector3 dorsalUpW = ComputeAnatomicalDorsalUp(activePartner, plugTf, plugAxisW);
            LastDorsalUpWorld = dorsalUpW;

            Quaternion targetFrameRot = Quaternion.LookRotation(plugAxisW, dorsalUpW);
            _plugRootGo.transform.SetPositionAndRotation(plugBaseW, targetFrameRot);
            _plugRootGo.transform.localScale = Vector3.one;

            float activeEmbed = modeEmbedOverride >= 0f ? modeEmbedOverride : baseEmbedMeters;
            float totalVisualLen = (targetLen + activeEmbed) * extraScaleMultiplier;
            float axialScale = totalVisualLen / Mathf.Max(0.05f, _rawMeshLength);
            float radScale = axialScale * radialScaleMultiplier;

            // Place the calibrated child model so its base sits at local (0, 0, -activeEmbed)
            // and its glans tip sits at exact local (0, 0, targetLen) along +Z!
            Vector3 scaledBase = new Vector3(
                _alignedBaseLocal.x * radScale,
                _alignedBaseLocal.y * radScale,
                _alignedBaseLocal.z * axialScale);

            _plugModelGo.transform.localRotation = _localAlignRot;
            _plugModelGo.transform.localScale = new Vector3(radScale, radScale, axialScale);
            // Note: localAlignRot rotates prefab shaft onto +Z, so scaling on a parent pivot ensures
            // non-uniform radial vs axial scale acts cleanly in canonical (+X right, +Y dorsal, +Z shaft) frame.
            // To keep shear-free scaling when radialScaleMultiplier != 1, apply non-uniform scale on _plugRootGo
            // and uniform 1.0 on _plugModelGo!
            _plugRootGo.transform.localScale = new Vector3(radScale, radScale, axialScale);
            _plugModelGo.transform.localScale = Vector3.one;
            _plugModelGo.transform.localPosition = new Vector3(
                -_alignedBaseLocal.x,
                -_alignedBaseLocal.y,
                -_alignedBaseLocal.z - (activeEmbed / Mathf.Max(1e-4f, axialScale)));

            LastVisualBaseWorld = _plugRootGo.transform.TransformPoint(new Vector3(0f, 0f, -activeEmbed / Mathf.Max(1e-4f, axialScale)));
            LastVisualTipWorld = _plugRootGo.transform.TransformPoint(new Vector3(0f, 0f, (_rawMeshLength - activeEmbed / Mathf.Max(1e-4f, axialScale))));
            LastTargetTipWorld = plugBaseW + plugAxisW * targetLen;
            LastTipErrorMeters = Vector3.Distance(LastVisualTipWorld, LastTargetTipWorld);

            if (_lastAppliedForeskin != useForeskinVariant)
                ApplyMeshVariantSelection();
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

            // Strip any stray Animator or Colliders so the visual plug never interferes with physics/UI raycasts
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
            }

            ComputePrefabCalibration(_plugModelGo.transform);
            ApplyMeshVariantSelection();
        }

        private void ComputePrefabCalibration(Transform modelRoot)
        {
            Transform b1 = FindChildByName(modelRoot, "GST_HBC.001");
            Transform b5 = FindChildByName(modelRoot, "GST_HBC.005");
            Transform bL = FindChildByName(modelRoot, "GST_HBC_L.002");
            Transform bR = FindChildByName(modelRoot, "GST_HBC_R.002");

            Vector3 p0 = DefaultLocalShaftOrigin;
            Vector3 shaftDir = DefaultLocalShaftDir.normalized;
            Vector3 dorsalDir = DefaultLocalDorsalDir.normalized;

            if (b1 != null && b5 != null)
            {
                p0 = modelRoot.InverseTransformPoint(b1.position);
                Vector3 p5 = modelRoot.InverseTransformPoint(b5.position);
                Vector3 d = p5 - p0;
                if (d.sqrMagnitude > 1e-6f)
                    shaftDir = d.normalized;

                if (bL != null && bR != null)
                {
                    Vector3 scrotMid = 0.5f * (modelRoot.InverseTransformPoint(bL.position) + modelRoot.InverseTransformPoint(bR.position));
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
            if (_stdMeshGo != null && _foreskinMeshGo != null)
            {
                _stdMeshGo.SetActive(!useForeskinVariant);
                _foreskinMeshGo.SetActive(useForeskinVariant);
            }
        }

        private GameObject ResolveActivePartnerAndMode(out string ctrlName, out float embedOverride)
        {
            if (_seizaCtrl != null && _seizaCtrl.SeizaPartnerActive)
            {
                ctrlName = "SeizaSupine";
                embedOverride = lapBaseEmbedOverride;
                return _seizaCtrl.ActivePartnerInstance;
            }
            if (_forearmCtrl != null && _forearmCtrl.ForearmLegGrabActive)
            {
                ctrlName = "ForearmLegGrab";
                embedOverride = forearmBaseEmbedOverride;
                return _forearmCtrl.ActivePartnerInstance;
            }
            if (_kneel02Ctrl != null && _kneel02Ctrl.Kneel02PartnerActive)
            {
                ctrlName = "Kneel02";
                embedOverride = kneel02BaseEmbedOverride;
                return _kneel02Ctrl.ActivePartnerInstance;
            }
            if (_kneelCtrl != null && _kneelCtrl.KneelPartnerActive)
            {
                ctrlName = "KneelUpright";
                embedOverride = kneelBaseEmbedOverride;
                return _kneelCtrl.ActivePartnerInstance;
            }
            if (_allFoursCtrl != null && (_allFoursCtrl.allFoursActive || _allFoursCtrl.HasActiveAllFoursStates))
            {
                ctrlName = "AllFours";
                embedOverride = allFoursBaseEmbedOverride;
                return _allFoursCtrl.ActivePartnerInstance;
            }
            if (_supineCtrl != null && _supineCtrl.SupineStraddleActive)
            {
                ctrlName = "SupineStraddle";
                embedOverride = supineBaseEmbedOverride;
                return _supineCtrl.ActivePartnerInstance;
            }

            ctrlName = "ExternalPlug";
            embedOverride = -1f;
            return null;
        }

        private Vector3 ComputeAnatomicalDorsalUp(GameObject partnerGo, Transform plugTf, Vector3 plugAxisW)
        {
            Vector3 desiredUp = Vector3.zero;
            if (partnerGo != null)
            {
                if (_cachedPartnerGo != partnerGo)
                {
                    _cachedPartnerGo = partnerGo;
                    _cachedPartnerHips = null;
                    _cachedPartnerChest = null;
                    Animator pAnim = partnerGo.GetComponentInChildren<Animator>(true);
                    if (pAnim != null && pAnim.isHuman)
                    {
                        _cachedPartnerHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                        _cachedPartnerChest = pAnim.GetBoneTransform(HumanBodyBones.Chest)
                                           ?? pAnim.GetBoneTransform(HumanBodyBones.Spine)
                                           ?? pAnim.GetBoneTransform(HumanBodyBones.Head);
                    }
                }

                if (_cachedPartnerHips != null && _cachedPartnerChest != null)
                {
                    Vector3 torsoVec = _cachedPartnerChest.position - _cachedPartnerHips.position;
                    desiredUp = Vector3.ProjectOnPlane(torsoVec, plugAxisW);
                }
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
            baseEmbedMeters = embedMeters;
            showPlugVisual = true;
        }
#endif
    }
}
