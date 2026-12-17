using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    [Serializable]
    public struct PartnerBonePose
    {
        public HumanBodyBones bone;
        public Quaternion localRotation;
    }

    [Serializable]
    public class SeizaVariantPartnerCalibration
    {
        public string variantName;
        public float partnerRefShiftZMeters;
        public Vector3 partnerRootLocalPos;
        public Quaternion partnerRootLocalRot = Quaternion.identity;
        public Vector3 partnerHipsLocalPos;
        public PartnerBonePose[] bonePoses = Array.Empty<PartnerBonePose>();

        public Vector3 unifiedPlugBaseLocal;
        public Vector3 unifiedPlugAxisLocal = Vector3.up;
        public float plugLengthMeters = 0.135f;
        public float plugRadiusMeters = 0.017f;
        public float legSpreadDeg;
        public float kneeFlexDeg;
        public float kneeRollDeg;
    }

    [Serializable]
    public class SeizaMotionVariantEntry
    {
        public int variantIndex;
        public int motionIndex;
        public string motionName;

        // Unified fixed-partner compensation: shifts Milltina along baseline local Z by -(shiftZ - partnerRefShiftZ)
        // so the supine partner & plug base world coordinates stay 100% stationary across 03-0..03-6!
        public float milltinaRootShiftZMeters;

        // Variant-specific spine/thoracic delta relative to the Cow100 baseline baked into PZ1_Seiza_001..007.anim
        public float deltaLumbarFlexDeg;
        public float deltaThoracicFlexDeg;

        // SoftBody forward stretch / slide / droop & cleavage gather overrides
        public float breastForwardStretch;
        public float breastForwardSlideMeters;
        public float breastDroopPitchDeg;
        public float foreAftBreastSlideMeters;

        public float breastInwardGatherMeters;
        public float breastInwardYawDeg;
        public float breastMinSepScale = 1.0f;
        public float breastLateralSqueeze;

        // Hand / Finger / Arm-hug / Lateral-squeeze parameters
        public bool conformFingersToBreast = true;
        public float fingerClearMeters = 0.0005f;
        public float fingerWristFlexDeg = -10.0f;
        public float handSocketAzimuthDeg = 58.0f;
        public float handSocketElevationDeg = -32.0f;
        public float solvedElbowPoleDeg;

        public bool isForearmCradleHug;
        public float forearmCradleMinYWorld = -1.0f;
        public float forearmCradleLiftMeters;
        public float forearmVerticalPumpMeters;
        public float forearmBreastPressMeters;

        public bool isLateralArmSqueeze;
        public float lateralSqueezeExtraPressMeters;

        // Alternating clip (03-4) pre-seeded neutral self-grab palm anchors in Chest space
        public bool isAlternatingLR;
        public Vector3 altMeanPalmChestL;
        public Vector3 altMeanPalmChestR;

        // GPZ dent & partner underside support plane
        public float dentRadiusMeters = 0.0185f;
        public float dentDepthMeters = 0.0080f;
        public float supportPlaneYMeters = -1.0f;
        public bool overrideHandSquishWithPartner;

        // Per-motion partner leg-only poses (pelvis, torso & unified PlugBase stay 100% stationary across 03-0..03-6!)
        public PartnerBonePose[] legBonePoses = Array.Empty<PartnerBonePose>();

        // 25-sample periodic normalized-time waveforms (index 0 == index 24 -> C0 periodic across loop wrap at any MotionSpeed)
        public float[] foreAftWaveCurve25 = Array.Empty<float>();
        public float[] upwardPumpCurve25 = Array.Empty<float>();
    }

    /// <summary>
    /// Runtime pre-SoftBody controller (DefaultExecutionOrder 11420: runs after Animator, BEFORE
    /// SelfHandBreastRigController [11500], SoftBodyBreastController [12000], and GPZOpenXRContactBridge [12600])
    /// driving PostureMode=1 (Scene_Lap / 膝上カテゴリ) Motions 03-0..03-6:
    ///   - Keeps the supine partner & plug root at a single unified world coordinate per body variant across 03-0..03-6
    ///   - Applies Milltina's per-motion root Z offset (-ShiftZ) and per-variant lumbar/thoracic flex delta
    ///   - Pushes approved 3-variant SoftBody/HandIK/GPZ overrides and cleans up 100% on exit so all other 14 states stay bit-identical.
    /// </summary>
    [DefaultExecutionOrder(11420)]
    public class SeizaSupinePartnerController : MonoBehaviour
    {
        public Animator animator;
        public SoftBodyBreastController softBody;
        public SelfHandBreastRigController handRig;
        public GPZOpenXRContactBridge gpz;

        [Tooltip("Supine partner prefab (Superhero_Male_HeadlessNoShorts_v02.prefab) auto-spawned in PlayMode when 03-0..03-6 is active.")]
        public GameObject partnerPrefab;
        public bool autoSpawnPartnerInPlayMode = true;

        public bool isCalibrated = false;
        public SeizaVariantPartnerCalibration[] variantPartnerCalibrations = new SeizaVariantPartnerCalibration[3];
        public SeizaMotionVariantEntry[] motionEntries = new SeizaMotionVariantEntry[21];

        public bool SeizaPartnerActive { get; private set; }
        public int ActiveMotionIndex { get; private set; } = -1;
        public float LastAppliedRootShiftZMeters { get; private set; }
        public Vector3 LastUnifiedPlugBaseWorld { get; private set; }
        public Vector3 LastUnifiedPlugAxisWorld { get; private set; } = Vector3.up;

        private readonly List<SelfHandBreastStateBehaviour> _activeStates = new List<SelfHandBreastStateBehaviour>(4);
        private bool _hasBaselineTransform;
        private Vector3 _baselineLocalPos;
        private Vector3 _baselineOriginWorld;
        private Quaternion _baselineOriginRot = Quaternion.identity;

        private bool _hasSavedRigDefaults;
        private float _savedSocketAzimuthDeg = 58.0f;
        private float _savedSocketElevationDeg = -32.0f;
        private Transform _savedExternalPlugTransform;

        private GameObject _runtimePartnerInstance;
        private Animator _runtimePartnerAnimator;
        private Transform _runtimePartnerHips;
        private readonly Dictionary<HumanBodyBones, Transform> _runtimePartnerBones = new Dictionary<HumanBodyBones, Transform>(24);
        private GameObject _runtimePlugRoot;
        private int _lastAppliedVariant = -1;
        private int _lastAppliedLegMotion = -1;
        private int _lastPreseededMotion = -1;

        private Transform _spineT;
        private Transform _chestT;
        private Transform _upperChestT;
        private Transform _headT;
        private bool _bonesCached;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnDisable()
        {
            ForceClearSeizaStates();
        }

        private void OnDestroy()
        {
            if (_runtimePartnerInstance != null)
            {
                if (Application.isPlaying) Destroy(_runtimePartnerInstance);
                else DestroyImmediate(_runtimePartnerInstance);
                _runtimePartnerInstance = null;
            }
            if (_runtimePlugRoot != null)
            {
                if (Application.isPlaying) Destroy(_runtimePlugRoot);
                else DestroyImmediate(_runtimePlugRoot);
                _runtimePlugRoot = null;
            }
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (handRig == null) handRig = GetComponent<SelfHandBreastRigController>() ?? GetComponentInChildren<SelfHandBreastRigController>(true);
            if (gpz == null) gpz = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);

            if (animator != null && animator.isHuman && !_bonesCached)
            {
                _spineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                _chestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                _upperChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                _headT = animator.GetBoneTransform(HumanBodyBones.Head);
                _bonesCached = _chestT != null;
            }
        }

        public int DetectVariantIndex()
        {
            if (softBody == null) CacheReferences();
            if (softBody == null) return 0;
            if (softBody.rigTuning.collisionRadius > 0.075f) return 2; // PlusXL (0.082m)
            if (softBody.rigTuning.breastsCowWeight < 50f) return 1;   // Cow0 (0)
            return 0;                                                  // Cow100 (100)
        }

        public SeizaMotionVariantEntry GetEntry(int variantIndex, int motionIndex)
        {
            if (motionEntries == null || variantIndex < 0 || variantIndex > 2 || motionIndex < 0 || motionIndex > 6)
                return null;
            int idx = variantIndex * 7 + motionIndex;
            return (idx >= 0 && idx < motionEntries.Length) ? motionEntries[idx] : null;
        }

        public SeizaVariantPartnerCalibration GetPartnerCalibration(int variantIndex)
        {
            if (variantPartnerCalibrations == null || variantIndex < 0 || variantIndex >= variantPartnerCalibrations.Length)
                return null;
            return variantPartnerCalibrations[variantIndex];
        }

        public bool GetUnifiedPlugWorldPose(int variantIndex, out Vector3 plugBaseWorld, out Vector3 plugTipWorld, out Vector3 plugAxisWorld)
        {
            EnsureBaselineCaptured();
            var cal = GetPartnerCalibration(variantIndex);
            if (cal == null || !isCalibrated)
            {
                plugBaseWorld = _baselineOriginWorld + new Vector3(0f, 0.20f, -0.06f);
                plugAxisWorld = Vector3.up;
                plugTipWorld = plugBaseWorld + plugAxisWorld * 0.135f;
                return false;
            }
            plugBaseWorld = _baselineOriginWorld + _baselineOriginRot * cal.unifiedPlugBaseLocal;
            Vector3 ax = (_baselineOriginRot * cal.unifiedPlugAxisLocal);
            plugAxisWorld = ax.sqrMagnitude > 1e-6f ? ax.normalized : Vector3.up;
            plugTipWorld = plugBaseWorld + plugAxisWorld * Mathf.Max(0.08f, cal.plugLengthMeters);
            return true;
        }

        private void EnsureBaselineCaptured()
        {
            if (_hasBaselineTransform) return;
            _baselineLocalPos = transform.localPosition;
            _baselineOriginWorld = transform.position;
            _baselineOriginRot = transform.rotation;
            _hasBaselineTransform = true;

            if (!_hasSavedRigDefaults && handRig != null)
            {
                _savedSocketAzimuthDeg = handRig.socketAzimuthOutDeg;
                _savedSocketElevationDeg = handRig.socketElevationDeg;
                _hasSavedRigDefaults = true;
            }
            if (gpz != null && _savedExternalPlugTransform == null && (_runtimePlugRoot == null || gpz.worldPlugTransform != _runtimePlugRoot.transform))
            {
                _savedExternalPlugTransform = gpz.worldPlugTransform;
            }
        }

        public void ResetBaselineToCurrentTransform()
        {
            _hasBaselineTransform = false;
            EnsureBaselineCaptured();
        }

        public void RegisterSeizaStateEnter(SelfHandBreastStateBehaviour state, int motionIndex)
        {
            CacheReferences();
            EnsureBaselineCaptured();
            if (state != null)
            {
                _activeStates.Remove(state);
                _activeStates.Add(state);
            }
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 6);
            SeizaPartnerActive = true;
        }

        public void SyncSeizaStateUpdate(SelfHandBreastStateBehaviour state, int motionIndex)
        {
            CacheReferences();
            EnsureBaselineCaptured();
            if (state != null)
            {
                if (_activeStates.Count == 0)
                    _activeStates.Add(state);
                else if (_activeStates[_activeStates.Count - 1] != state)
                    return; // Outgoing crossfade state: never overwrite destination state!
            }
            ActiveMotionIndex = Mathf.Clamp(motionIndex, 0, 6);
            SeizaPartnerActive = true;
        }

        public bool UnregisterSeizaStateExit(SelfHandBreastStateBehaviour state)
        {
            if (state != null) _activeStates.Remove(state);
            if (_activeStates.Count > 0) return false;
            DeactivateAndClearOverrides();
            return true;
        }

        public void ForceClearSeizaStates()
        {
            _activeStates.Clear();
            if (SeizaPartnerActive || LastAppliedRootShiftZMeters != 0f || _runtimePartnerInstance != null)
                DeactivateAndClearOverrides();
        }

        private void DeactivateAndClearOverrides()
        {
            SeizaPartnerActive = false;
            ActiveMotionIndex = -1;
            _lastPreseededMotion = -1;
            _lastAppliedVariant = -1;
            _lastAppliedLegMotion = -1;

            if (_hasBaselineTransform)
            {
                transform.localPosition = _baselineLocalPos;
                LastAppliedRootShiftZMeters = 0f;
            }

            if (softBody != null)
            {
                softBody.ClearExternalForwardStretch();
                softBody.ClearExternalSupportSurface();
                softBody.ClearPreseededSelfGrabPalmAnchors();
                softBody.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
            }
            if (handRig != null)
            {
                handRig.ClearForearmCradleSupinePartnerMode();
                handRig.SetLateralArmSqueezePress(0f);
                handRig.ClearLiveFingerBreastConform();
                handRig.ClearExternalBreastGatherOverride();
                handRig.ClearExternalUndersideSquishMirror();
                handRig.ClearJointAngleOverrides();
                if (_hasSavedRigDefaults)
                {
                    handRig.socketAzimuthOutDeg = _savedSocketAzimuthDeg;
                    handRig.socketElevationDeg = _savedSocketElevationDeg;
                }
            }
            if (gpz != null)
            {
                gpz.ClearExternalDentOverride();
                gpz.SetExternalUndersideSquishPlane(false);
                if (_runtimePlugRoot != null && gpz.worldPlugTransform == _runtimePlugRoot.transform)
                {
                    gpz.worldPlugTransform = _savedExternalPlugTransform;
                }
            }
            if (_runtimePartnerInstance != null) _runtimePartnerInstance.SetActive(false);
            if (_runtimePlugRoot != null) _runtimePlugRoot.SetActive(false);
        }

        private void LateUpdate()
        {
            if (!SeizaPartnerActive) return;
            StepPreSoftBody(Time.deltaTime);
        }

        public void StepPreSoftBody(float dt)
        {
            if (!SeizaPartnerActive || !isCalibrated) return;
            CacheReferences();
            EnsureBaselineCaptured();

            int vIdx = DetectVariantIndex();
            int mIdx = Mathf.Clamp(ActiveMotionIndex, 0, 6);
            var entry = GetEntry(vIdx, mIdx);
            var pCal = GetPartnerCalibration(vIdx);
            if (entry == null || pCal == null) return;

            // 1. Shift Milltina along baseline local Z by -(shiftZ - partnerRefShiftZ) so the supine partner & plug stay 100% fixed!
            Vector3 shiftWorld = _baselineOriginRot * new Vector3(0f, 0f, entry.milltinaRootShiftZMeters);
            if (transform.parent != null)
                transform.localPosition = _baselineLocalPos + transform.parent.InverseTransformVector(shiftWorld);
            else
                transform.localPosition = _baselineLocalPos + shiftWorld;
            LastAppliedRootShiftZMeters = entry.milltinaRootShiftZMeters;

            // 2. Apply variant-specific Spine / Thoracic flex delta (0 deg on Cow100; approved deltas on Cow0 / PlusXL)
            if (Mathf.Abs(entry.deltaLumbarFlexDeg) > 1e-3f && _spineT != null)
            {
                _spineT.rotation = Quaternion.AngleAxis(entry.deltaLumbarFlexDeg, _baselineOriginRot * Vector3.right) * _spineT.rotation;
                if (_headT != null)
                    _headT.rotation = Quaternion.AngleAxis(-entry.deltaLumbarFlexDeg * 0.72f, _baselineOriginRot * Vector3.right) * _headT.rotation;
            }
            if (Mathf.Abs(entry.deltaThoracicFlexDeg) > 1e-3f && _chestT != null)
            {
                Vector3 rightAx = _baselineOriginRot * Vector3.right;
                if (_upperChestT != null)
                {
                    _chestT.rotation = Quaternion.AngleAxis(entry.deltaThoracicFlexDeg * 0.65f, rightAx) * _chestT.rotation;
                    _upperChestT.rotation = Quaternion.AngleAxis(entry.deltaThoracicFlexDeg * 0.35f, rightAx) * _upperChestT.rotation;
                }
                else
                {
                    _chestT.rotation = Quaternion.AngleAxis(entry.deltaThoracicFlexDeg, rightAx) * _chestT.rotation;
                }
                if (_headT != null)
                    _headT.rotation = Quaternion.AngleAxis(-entry.deltaThoracicFlexDeg * 0.72f, rightAx) * _headT.rotation;
            }

            // 3. Sample normalized-time periodic curves (exact match at any MotionSpeed!)
            float normT = 0f;
            if (animator != null)
            {
                var stInfo = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
                normT = stInfo.normalizedTime - Mathf.Floor(stInfo.normalizedTime);
            }
            float strokeWave = EvalPeriodic25(entry.foreAftWaveCurve25, normT);
            float pump01 = Mathf.Clamp01(EvalPeriodic25(entry.upwardPumpCurve25, normT));

            // 4. Push SoftBody / HandRig / GPZ overrides
            if (softBody != null)
            {
                float dynSlideM = entry.breastForwardSlideMeters + strokeWave * entry.foreAftBreastSlideMeters;
                if (entry.breastForwardStretch > 1e-4f || Mathf.Abs(dynSlideM) > 1e-5f || Mathf.Abs(entry.breastDroopPitchDeg) > 1e-3f)
                    softBody.SetExternalForwardStretch(entry.breastForwardStretch, dynSlideM, entry.breastDroopPitchDeg);
                else
                    softBody.ClearExternalForwardStretch();

                if (entry.isAlternatingLR)
                {
                    if (_lastPreseededMotion != (vIdx * 16 + mIdx))
                    {
                        softBody.PreseedSelfGrabPalmAnchors(entry.altMeanPalmChestL, entry.altMeanPalmChestR);
                        _lastPreseededMotion = vIdx * 16 + mIdx;
                    }
                }
                else if (_lastPreseededMotion >= 0 && !entry.isForearmCradleHug)
                {
                    softBody.ClearPreseededSelfGrabPalmAnchors();
                    _lastPreseededMotion = -1;
                }
            }

            if (handRig != null)
            {
                handRig.socketAzimuthOutDeg = entry.handSocketAzimuthDeg;
                handRig.socketElevationDeg = entry.handSocketElevationDeg;

                if (entry.conformFingersToBreast)
                    handRig.SetLiveFingerBreastConform(true, entry.fingerClearMeters, entry.fingerWristFlexDeg);
                else
                    handRig.ClearLiveFingerBreastConform();

                if (entry.breastInwardYawDeg > 1e-3f || Mathf.Abs(entry.breastInwardGatherMeters) > 1e-5f || entry.breastMinSepScale < 0.999f || entry.breastLateralSqueeze > 1e-4f)
                    handRig.SetExternalBreastGatherOverride(true, entry.breastInwardGatherMeters, entry.breastInwardYawDeg, entry.breastMinSepScale, entry.breastLateralSqueeze);
                else
                    handRig.ClearExternalBreastGatherOverride();

                if (entry.isForearmCradleHug)
                {
                    // Re-seed forearm pump base floor ONLY when entering 03-5 or switching variant!
                    if (_lastPreseededMotion != (100 + vIdx))
                    {
                        handRig.SetForearmCradleSupinePartnerMode(
                            true,
                            entry.forearmCradleMinYWorld > 0f ? entry.forearmCradleMinYWorld : -1f,
                            entry.forearmCradleLiftMeters,
                            entry.forearmVerticalPumpMeters,
                            entry.forearmBreastPressMeters);
                        _lastPreseededMotion = 100 + vIdx;
                    }
                    handRig.SetForearmCradlePumpPhase(pump01);
                    handRig.SetLateralArmSqueezePress(0f);
                }
                else
                {
                    handRig.ClearForearmCradleSupinePartnerMode();
                    handRig.SetLateralArmSqueezePress(entry.isLateralArmSqueeze ? entry.lateralSqueezeExtraPressMeters : 0f);
                }

                if (Mathf.Abs(entry.solvedElbowPoleDeg) > 0.05f && !entry.isForearmCradleHug)
                    handRig.SetJointAngleOverrides(true, handRig.wristDorsiflexOffsetDeg, handRig.wristYawOffsetDeg, handRig.wristRollOffsetDeg, entry.solvedElbowPoleDeg);
                else if (!entry.isForearmCradleHug)
                    handRig.ClearJointAngleOverrides();
            }

            if (gpz != null)
            {
                if (entry.dentRadiusMeters > 0.001f && entry.dentDepthMeters > 0.001f)
                    gpz.SetExternalDentOverride(true, entry.dentRadiusMeters, entry.dentDepthMeters);
                else
                    gpz.ClearExternalDentOverride();
            }

            // 5. Partner support plane & optional PlayMode supine partner + fixed unified plug placement
            if (entry.supportPlaneYMeters > 0.05f)
            {
                float worldSupportY = _baselineOriginWorld.y + entry.supportPlaneYMeters;
                if (softBody != null) softBody.SetExternalSupportSurface(worldSupportY, 0.20f, 0.25f);
                const float kUnderSpreadBulge = 0.36f;
                bool ovrHands = entry.overrideHandSquishWithPartner;
                if (gpz != null) gpz.SetExternalUndersideSquishPlane(ovrHands, worldSupportY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, ovrHands);
                if (handRig != null) handRig.SetExternalUndersideSquishMirror(ovrHands, worldSupportY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, ovrHands);
            }
            else
            {
                if (softBody != null) softBody.ClearExternalSupportSurface();
                if (gpz != null) gpz.SetExternalUndersideSquishPlane(false);
                if (handRig != null) handRig.ClearExternalUndersideSquishMirror();
            }

            GetUnifiedPlugWorldPose(vIdx, out Vector3 plugBaseW, out _, out Vector3 plugAxisW);
            LastUnifiedPlugBaseWorld = plugBaseW;
            LastUnifiedPlugAxisWorld = plugAxisW;

            if (Application.isPlaying && autoSpawnPartnerInPlayMode)
            {
                EnsureAndPosePlayModePartnerAndPlug(vIdx, mIdx, pCal, entry, plugBaseW, plugAxisW);
            }
        }

        private void EnsureAndPosePlayModePartnerAndPlug(int vIdx, int mIdx, SeizaVariantPartnerCalibration pCal, SeizaMotionVariantEntry entry, Vector3 plugBaseW, Vector3 plugAxisW)
        {
            if (partnerPrefab != null && _runtimePartnerInstance == null)
            {
                _runtimePartnerInstance = Instantiate(partnerPrefab);
                _runtimePartnerInstance.name = "SeizaSupinePartner_Runtime";
                _runtimePartnerAnimator = _runtimePartnerInstance.GetComponentInChildren<Animator>(true);
                if (_runtimePartnerAnimator != null)
                {
                    _runtimePartnerAnimator.enabled = false;
                    _runtimePartnerBones.Clear();
                    if (_runtimePartnerAnimator.isHuman)
                    {
                        _runtimePartnerHips = _runtimePartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                        foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                        {
                            if (b < 0 || b >= HumanBodyBones.LastBone) continue;
                            Transform bt = _runtimePartnerAnimator.GetBoneTransform(b);
                            if (bt != null) _runtimePartnerBones[b] = bt;
                        }
                    }
                }
                _lastAppliedVariant = -1;
                _lastAppliedLegMotion = -1;
            }

            if (_runtimePartnerInstance != null)
            {
                if (!_runtimePartnerInstance.activeSelf) _runtimePartnerInstance.SetActive(true);
                if (_lastAppliedVariant != vIdx)
                {
                    _runtimePartnerInstance.transform.SetPositionAndRotation(
                        _baselineOriginWorld + _baselineOriginRot * pCal.partnerRootLocalPos,
                        _baselineOriginRot * pCal.partnerRootLocalRot);
                    if (_runtimePartnerHips != null)
                        _runtimePartnerHips.localPosition = pCal.partnerHipsLocalPos;
                    if (pCal.bonePoses != null)
                    {
                        for (int i = 0; i < pCal.bonePoses.Length; i++)
                        {
                            if (_runtimePartnerBones.TryGetValue(pCal.bonePoses[i].bone, out Transform bt) && bt != null)
                                bt.localRotation = pCal.bonePoses[i].localRotation;
                        }
                    }
                    _lastAppliedVariant = vIdx;
                    _lastAppliedLegMotion = -1;
                }
                if (_lastAppliedLegMotion != mIdx && entry != null && entry.legBonePoses != null && entry.legBonePoses.Length > 0)
                {
                    for (int i = 0; i < entry.legBonePoses.Length; i++)
                    {
                        if (_runtimePartnerBones.TryGetValue(entry.legBonePoses[i].bone, out Transform bt) && bt != null)
                            bt.localRotation = entry.legBonePoses[i].localRotation;
                    }
                    _lastAppliedLegMotion = mIdx;
                }
            }

            if (_runtimePlugRoot == null)
            {
                _runtimePlugRoot = new GameObject("SeizaUnifiedPlug_Runtime");
            }
            if (!_runtimePlugRoot.activeSelf) _runtimePlugRoot.SetActive(true);
            _runtimePlugRoot.transform.SetPositionAndRotation(plugBaseW, Quaternion.LookRotation(plugAxisW, _baselineOriginRot * Vector3.forward));
            if (gpz != null)
            {
                if (_savedExternalPlugTransform == null && gpz.worldPlugTransform != _runtimePlugRoot.transform)
                    _savedExternalPlugTransform = gpz.worldPlugTransform;
                gpz.worldPlugTransform = _runtimePlugRoot.transform;
            }
        }

        private static float EvalPeriodic25(float[] curve25, float norm01)
        {
            if (curve25 == null || curve25.Length == 0) return 0f;
            if (curve25.Length == 1) return curve25[0];
            int segments = curve25.Length - 1;
            float f = Mathf.Clamp01(norm01) * segments;
            int i0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, segments - 1);
            float t = f - i0;
            return Mathf.Lerp(curve25[i0], curve25[i0 + 1], t);
        }
    }
}
