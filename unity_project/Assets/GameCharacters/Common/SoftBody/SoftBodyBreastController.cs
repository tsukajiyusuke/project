using System;
using UnityEngine;
using VRM;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable soft-body breast controller built on top of UniVRM 0.x VRMSpringBone.
    /// Executes deterministically right after Animator and VRMSpringBone (DefaultExecutionOrder 12000)
    /// to provide:
    ///   - Posture-aware gravity sag/spread (required)
    ///   - Shared body/arm/leg/floor anti-clipping and strict cone angle clamp (required)
    ///   - 2nd-stage inertia + parallel translation + volume-preserving squish (tayuntayun_soft feel)
    ///   - VR hand interaction: Grab ON/OFF toggle and Contact Full/Subtle mode switch
    ///   - Non-penetrating kinematic surface colliders so PhysicsHandFollower is pushed back by motions
    /// </summary>
    [Serializable]
    public struct ExternalBreastHoldParams
    {
        [Range(0f, 1f)] public float weight;
        [Range(-0.020f, 0.035f)] public float liftMeters;
        [Range(-15f, 30f)] public float pitchUpDeg;
        [Range(-0.020f, 0.020f)] public float inwardGatherMeters;
        [Range(-15f, 20f)] public float inwardYawDeg;
        [Range(-0.015f, 0.020f)] public float forwardShiftMeters;
        [Range(0f, 0.22f)] public float lateralSqueeze;
        [Range(0f, 0.14f)] public float verticalFullness;
        [Range(0f, 1f)] public float inertiaDampFactor;
        [Range(0f, 1f)] public float worldHoldCompliance;
        [Range(0f, 1f)] public float gravitySupportWeight;

        public static ExternalBreastHoldParams Disabled => default;

        public static ExternalBreastHoldParams CreateTwoHandLiftDefault(float weight = 1.0f)
        {
            return new ExternalBreastHoldParams
            {
                weight = Mathf.Clamp01(weight),
                liftMeters = 0.005f,
                pitchUpDeg = 8.0f,
                inwardGatherMeters = -0.012f,
                inwardYawDeg = -3.5f,
                forwardShiftMeters = 0.002f,
                lateralSqueeze = 0.07f,
                verticalFullness = 0.025f,
                inertiaDampFactor = 0.78f,
                worldHoldCompliance = 0.30f,
                gravitySupportWeight = 1.0f
            };
        }

        /// <summary>
        /// Gentle outward spread for the opposite (ungrabbed) breast so an external hand cupping the cleavage
        /// side of the grabbed breast never penetrates the opposite breast, while preserving 100% natural gravity &amp; jiggle.
        /// </summary>
        public static ExternalBreastHoldParams CreateOutwardClearanceSpread(float outwardMeters = 0.010f, float outwardYawDeg = 10.0f, float weight = 1.0f)
        {
            return new ExternalBreastHoldParams
            {
                weight = Mathf.Clamp01(weight),
                liftMeters = 0f,
                pitchUpDeg = 0f,
                inwardGatherMeters = -Mathf.Abs(outwardMeters),
                inwardYawDeg = -Mathf.Abs(outwardYawDeg),
                forwardShiftMeters = 0f,
                lateralSqueeze = 0f,
                verticalFullness = 0f,
                inertiaDampFactor = 0f,
                worldHoldCompliance = 0f,
                gravitySupportWeight = 0f
            };
        }
    }

    [DefaultExecutionOrder(12000)]
    public class SoftBodyBreastController : MonoBehaviour
    {
        [Header("Configuration")]
        public SoftBodyBreastPreset preset;
        public MilltinaNoBraBodyShape bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
        public BodyShapeRigTuning rigTuning = BodyShapeRigTuning.CreateDefault(MilltinaNoBraBodyShape.NoBra_Big100_Cow100);
        public bool deactivateBraMeshForNoBra = true;

        [Header("VR Interaction Controls")]
        [Tooltip("Subtle: gentle motion-friendly response. Full: expressive marshmallow_PB style response.")]
        public ContactInteractionMode contactMode = ContactInteractionMode.Subtle;
        [Tooltip("Toggle VR grab/pull interaction ON/OFF so motions are never disturbed unless desired.")]
        public bool enableGrab = false;

        [Header("Bone & SpringBone References")]
        public Transform characterRoot;
        public Transform chestBone;
        public Transform breastLeft;
        public Transform breastRight;
        public Transform breastTipLeft;
        public Transform breastTipRight;
        public Transform springProxyLeft;
        public Transform springProxyRight;
        public VRMSpringBone breastSpringBone;
        public VRMSpringBone[] additionalSpringBones;

        [Header("Kinematic Surface Colliders (Push Back VR Physics Hands)")]
        public SphereCollider surfaceColliderLeft;
        public SphereCollider surfaceColliderRight;

        [Header("Self-Limb Colliders (Model's Own Arms, Forearms, Hands & Thighs)")]
        public SelfLimbCollider[] selfLimbColliders;

        [Header("Linked Post-SoftBody Closed-Loop Hand Contact IK (Optional)")]
        [Tooltip("If assigned or present on the same character, invoked right after StepSoftBody completes so cupped hands lock onto the live deformed breast underside with 0-frame lag.")]
        public SelfHandBreastRigController linkedHandRig;
        [Tooltip("If assigned or present on the same character, invoked right after StepSoftBody completes so supine cleavage-follow plug tracking sees the live deformed breast cleavage before GPZ shader upload.")]
        public AllFoursUpperBodyPostureController linkedAllFours;
        private VrmSpringBoneLateDriver _linkedSpringDriver;

        private struct BreastRuntimeState
        {
            public bool initialized;
            public Vector3 restLocalPos;
            public Quaternion restLocalRot;
            public Vector3 restLocalScale;
            public Quaternion restTipLocalRot;
            public Quaternion restProxyLocalRot;
            public Vector3 localForwardAxis; // direction from breast root toward tip in breast local space
            public Vector3 restForwardChest; // breast forward direction in Chest local space at rest
            public Vector3 restChestLocalGrav; // world-down in Chest local space at upright rest
            public float outwardSignX; // -1 for Left (-X in Unity), +1 for Right (+X in Unity)
            public Vector3 stage1Offset; // Stage 1 PhysBone displacement in Chest space
            public Vector3 stage1Velocity;
            public Vector3 inertiaOffset; // Stage 2 Inertia displacement in Chest space
            public Vector3 inertiaVelocity;
            public Vector3 smoothedGravTarget; // Smoothed posture gravity target to prevent parallel-translation spikes on rapid flips
            public Vector3 tipLagOffset;
            public Vector3 tipLagVelocity;
            public Vector3 grabOffsetLocal;
            public Vector3 prevGrabOffsetLocal;
            public Vector3 smoothedSelfLimbPush;
            public Vector3 prevSelfLimbPush;
            public Vector3 smoothedSelfGrabOffset;
            public Vector3 prevSelfGrabOffset;
            public Vector3 selfGrabPalmAnchorChest;
            public bool hasSelfGrabPalmAnchor;
            public float currentSelfLimbSquish;
            public float currentSquish;
            public SoftBodyContactSource activeGrabber;
            public Vector3 externalHoldWorldAnchor;
            public bool hasExternalHoldWorldAnchor;
            public float prevExtSupportLiftY;
            public float smoothedExtSupportLiftY;
            public float smoothedExtSupportFwdSlide;
            public float extSupportBasePen;
            public bool hasExtSupportBasePen;
        }

        private BreastRuntimeState _stateL;
        private BreastRuntimeState _stateR;
        private float _selfGrabWeight;
        private float _selfGrabSqueezeStrength;
        private float _selfGrabLiftGain;
        private float _selfGrabPalmAdhesion;
        private float _selfGrabUnderLiftMeters;
        private Vector3 _selfGrabLeftPalmWorld;
        private Vector3 _selfGrabRightPalmWorld;
        private float _extSelfGrabBottomTrimFrac;
        private float _extSelfGrabTopBoostMeters;
        private float _extSelfGrabUpwardExpandFrac;
        private float _extSelfGrabUpwardBotRefMeters;
        private float _extSelfGrabExtraMaxPitchUpDeg;
        private float _extSelfGrabUpwardBottomTrimFrac;
        private float _extSelfGrabUpwardTopCompMeters;
        private Vector3 _prevRootPos;
        private bool _hasPrevRootPos;
        private Vector3 _prevChestPos;
        private Vector3 _prevChestVel;
        private Quaternion _prevChestRot;
        private Vector3 _prevChestAngVel;
        private bool _hasPrevChestKinematics;
        private float _restTipSeparation = 0.118f;

        public float LastLeftSquish => Mathf.Max(_stateL.currentSquish, _stateL.currentSelfLimbSquish);
        public float LastRightSquish => Mathf.Max(_stateR.currentSquish, _stateR.currentSelfLimbSquish);
        public Vector3 LastLeftSelfGrabOffsetChest => _stateL.smoothedSelfGrabOffset;
        public Vector3 LastRightSelfGrabOffsetChest => _stateR.smoothedSelfGrabOffset;
        public bool IsAnyBreastGrabbed => _stateL.activeGrabber != null || _stateR.activeGrabber != null || _selfGrabWeight > 0.05f;

        /// <summary>
        /// Fed each frame by SelfHandBreastRigController (DefaultExecutionOrder 11500) before StepSoftBody (12000).
        /// Drives Two-Layer Under-Cup Support Lift (DC base upward support against gravity sag + AC rhythmic stroke
        /// lift, gentle inward cupping, and soft volume-preserving fullness) without affecting non-contact animations.
        /// </summary>
        public void SetSelfHandGrabInput(
            float weight,
            Vector3 leftPalmWorld,
            Vector3 rightPalmWorld,
            float squeezeStrength,
            float liftFollowGain,
            float palmAdhesion = 1.0f,
            float underLiftMeters = 0.016f)
        {
            _selfGrabWeight = Mathf.Clamp01(weight);
            _selfGrabLeftPalmWorld = leftPalmWorld;
            _selfGrabRightPalmWorld = rightPalmWorld;
            _selfGrabSqueezeStrength = Mathf.Clamp(squeezeStrength, 0f, 1.5f);
            _selfGrabLiftGain = Mathf.Clamp(liftFollowGain, 0f, 2.5f);
            _selfGrabPalmAdhesion = Mathf.Clamp(palmAdhesion, 0f, 1.5f);
            _selfGrabUnderLiftMeters = Mathf.Clamp(underLiftMeters, 0f, 0.045f);
        }

        private bool _lateralArmSqueezeFollowBoost;
        public void SetLateralArmSqueezeFollowBoost(bool active)
        {
            _lateralArmSqueezeFollowBoost = active;
        }

        private bool _forearmCradlePhaseSync;
        public void SetForearmCradlePhaseSync(bool active)
        {
            _forearmCradlePhaseSync = active;
        }

        private float _extraCradleLiftMeters;
        private float _extraCradlePitchDeg;
        private float _extraInwardGatherMeters;
        private float _extraInwardYawDeg;
        private float _extraMinSepScale = 1.0f;
        private float _extraLateralSqueeze;
        private bool _extraLateralPreserveVolume;
        private ExternalBreastHoldParams _externalHoldL;
        private ExternalBreastHoldParams _externalHoldR;
        private bool _extPlugCapsuleEnabled;
        private Vector3 _extPlugBaseWorld;
        private Vector3 _extPlugTipWorld;
        private float _extPlugRadiusMeters = 0.017f;
        private float _extPlugPushGain = 0.55f;
        private float _extPlugSquishGain = 0.70f;
        private bool _extSupportSurfaceEnabled;
        private float _extSupportSurfaceY;
        private float _extSupportLiftShare = 0.45f;
        private float _extSupportSquishGain = 0.85f;
        private float _extForwardStretch;
        private float _extForwardSlideMeters;
        private float _extForwardDroopPitchDeg;

        public float LastPlugContactPenL { get; private set; }
        public float LastPlugContactPenR { get; private set; }
        public float LastSupportPenL { get; private set; }
        public float LastSupportPenR { get; private set; }

        /// <summary>
        /// Optional external horizontal support surface (e.g., supine partner's torso/groin top Y)
        /// that cushions hanging breasts softly upward with volume-preserving squish so GPU GPZ_Squish
        /// flattens them cleanly flush with 0mm penetration and low skin strain.
        /// Defaults to disabled -> 100% bit-identical for all existing MotionIndex states.
        /// </summary>
        public void SetExternalSupportSurface(float surfaceY, float liftShare = 0.45f, float squishGain = 0.85f)
        {
            _extSupportSurfaceEnabled = true;
            _extSupportSurfaceY = surfaceY;
            _extSupportLiftShare = Mathf.Clamp(liftShare, 0f, 1.0f);
            _extSupportSquishGain = Mathf.Clamp(squishGain, 0f, 1.5f);
        }

        public void ClearExternalSupportSurface()
        {
            _extSupportSurfaceEnabled = false;
            LastSupportPenL = 0f;
            LastSupportPenR = 0f;
        }

        /// <summary>
        /// Optional volume-preserving forward droop/stretch (same mass-preserving axial stretch + radial shrink
        /// + forward slide formula used in 03-7 ForearmLegGrab). Defaults to 0 -> 100% bit-identical for all existing states.
        /// </summary>
        public void SetExternalForwardStretch(float axialStretch = 0f, float forwardSlideMeters = 0f, float droopPitchDeg = 0f)
        {
            _extForwardStretch = Mathf.Clamp(axialStretch, 0f, 0.45f);
            _extForwardSlideMeters = Mathf.Clamp(forwardSlideMeters, -0.025f, 0.045f);
            _extForwardDroopPitchDeg = Mathf.Clamp(droopPitchDeg, -15f, 25f);
        }

        public void ClearExternalForwardStretch()
        {
            _extForwardStretch = 0f;
            _extForwardSlideMeters = 0f;
            _extForwardDroopPitchDeg = 0f;
        }

        /// <summary>
        /// Strictly scoped visual vertical-stroke bottom trim (e.g., Lap M4 / PZ1_Seiza_004: trims the bottom 30%
        /// of the visual vertical stroke while preserving the exact upper peak and turnaround phase timing so
        /// external MFP/Intiface Funscript sync &amp; range remain 100% untouched). Defaults to 0 -> bit-identical everywhere else.
        /// </summary>
        public void SetExternalSelfGrabBottomTrim(float bottomTrimFraction, float topBoostMeters = 0f)
        {
            _extSelfGrabBottomTrimFrac = Mathf.Clamp(bottomTrimFraction, 0f, 0.75f);
            _extSelfGrabTopBoostMeters = Mathf.Clamp(topBoostMeters, -0.010f, 0.015f);
        }

        public void ClearExternalSelfGrabBottomTrim()
        {
            _extSelfGrabBottomTrimFrac = 0f;
            _extSelfGrabTopBoostMeters = 0f;
        }

        /// <summary>
        /// Strictly scoped upward-only visual vertical-stroke expansion (e.g., Scene 0 Kneel M2/M3: expands
        /// the vertical stroke range upward by ~+20% while keeping the bottom turnaround anchored and preserving
        /// exact cycle phase timing / external MFP Funscript sync). Defaults to 0 -> 100% bit-identical everywhere else.
        /// </summary>
        public void SetExternalSelfGrabUpwardExpand(
            float upwardExpandFrac,
            float bottomRefMeters = -0.002f,
            float extraMaxPitchUpDeg = 8.0f,
            float bottomTrimFrac = 0f,
            float topCompMeters = 0f)
        {
            _extSelfGrabUpwardExpandFrac = Mathf.Clamp(upwardExpandFrac, 0f, 0.85f);
            _extSelfGrabUpwardBotRefMeters = Mathf.Clamp(bottomRefMeters, -0.015f, 0.018f);
            _extSelfGrabExtraMaxPitchUpDeg = Mathf.Clamp(extraMaxPitchUpDeg, 0f, 22f);
            _extSelfGrabUpwardBottomTrimFrac = Mathf.Clamp(bottomTrimFrac, 0f, 0.85f);
            _extSelfGrabUpwardTopCompMeters = Mathf.Clamp(topCompMeters, -0.006f, 0.010f);
        }

        public void ClearExternalSelfGrabUpwardExpand()
        {
            _extSelfGrabUpwardExpandFrac = 0f;
            _extSelfGrabUpwardBotRefMeters = 0f;
            _extSelfGrabExtraMaxPitchUpDeg = 0f;
            _extSelfGrabUpwardBottomTrimFrac = 0f;
            _extSelfGrabUpwardTopCompMeters = 0f;
        }

        /// <summary>
        /// Optional external world-space capsule collider (e.g., supine partner GPZ Vertical plug)
        /// that physically parts, cushions, and squishes the breasts without triggering GPZ_Touch double-denting.
        /// Defaults to disabled -> 100% bit-identical for all existing MotionIndex states.
        /// </summary>
        public void SetExternalPlugCapsule(
            Vector3 baseWorld,
            Vector3 tipWorld,
            float radiusMeters = 0.017f,
            float pushGain = 0.55f,
            float squishGain = 0.70f)
        {
            _extPlugCapsuleEnabled = true;
            _extPlugBaseWorld = baseWorld;
            _extPlugTipWorld = tipWorld;
            _extPlugRadiusMeters = Mathf.Clamp(radiusMeters, 0.005f, 0.050f);
            _extPlugPushGain = Mathf.Clamp(pushGain, 0f, 1.5f);
            _extPlugSquishGain = Mathf.Clamp(squishGain, 0f, 1.5f);
        }

        public void ClearExternalPlugCapsule()
        {
            _extPlugCapsuleEnabled = false;
            LastPlugContactPenL = 0f;
            LastPlugContactPenR = 0f;
        }

        /// <summary>
        /// Per-side external breast grab/hold override (e.g., another person's two hands grabbing and slightly
        /// lifting a single breast while the opposite breast remains free). Defaults to weight=0 -> bit-identical
        /// for all existing MotionIndex=0..6 states.
        /// </summary>
        public void SetExternalBreastHold(bool isLeft, ExternalBreastHoldParams hold)
        {
            hold.weight = Mathf.Clamp01(hold.weight);
            hold.liftMeters = Mathf.Clamp(hold.liftMeters, -0.020f, 0.035f);
            hold.pitchUpDeg = Mathf.Clamp(hold.pitchUpDeg, -15f, 30f);
            hold.inwardGatherMeters = Mathf.Clamp(hold.inwardGatherMeters, -0.028f, 0.020f);
            hold.inwardYawDeg = Mathf.Clamp(hold.inwardYawDeg, -24f, 20f);
            hold.forwardShiftMeters = Mathf.Clamp(hold.forwardShiftMeters, -0.015f, 0.020f);
            hold.lateralSqueeze = Mathf.Clamp(hold.lateralSqueeze, 0f, 0.22f);
            hold.verticalFullness = Mathf.Clamp(hold.verticalFullness, 0f, 0.14f);
            hold.inertiaDampFactor = Mathf.Clamp01(hold.inertiaDampFactor);
            hold.worldHoldCompliance = Mathf.Clamp01(hold.worldHoldCompliance);
            hold.gravitySupportWeight = Mathf.Clamp01(hold.gravitySupportWeight);
            if (isLeft) _externalHoldL = hold;
            else _externalHoldR = hold;
        }

        public void ClearExternalBreastHolds()
        {
            _externalHoldL = ExternalBreastHoldParams.Disabled;
            _externalHoldR = ExternalBreastHoldParams.Disabled;
        }

        public ExternalBreastHoldParams GetExternalBreastHold(bool isLeft)
        {
            return isLeft ? _externalHoldL : _externalHoldR;
        }

        /// <summary>
        /// Optional gentle DC upward under-support lift/pitch & inward cleavage gather used strictly by
        /// ForearmCradleHug so folded arms visibly cradle the breasts from underneath and gather them snugly
        /// together up to the built-in inter-breast anti-clipping guard (minSeparation).
        /// Defaults to (0, 0, 0, 0, 1, 0) -> bit-identical for all existing MotionIndex=0..4 states!
        /// </summary>
        public void SetExtraUnderSupportCradle(
            float liftMeters,
            float pitchUpDeg,
            float inwardGatherMeters = 0f,
            float inwardYawDeg = 0f,
            float minSepScale = 1.0f,
            float lateralSqueeze = 0f,
            bool preserveLateralVolume = false)
        {
            _extraCradleLiftMeters = Mathf.Clamp(liftMeters, -0.025f, 0.048f);
            _extraCradlePitchDeg = Mathf.Clamp(pitchUpDeg, -12f, 26f);
            _extraInwardGatherMeters = Mathf.Clamp(inwardGatherMeters, -0.048f, 0.028f);
            _extraInwardYawDeg = Mathf.Clamp(inwardYawDeg, 0f, 44f);
            _extraMinSepScale = Mathf.Clamp(minSepScale, 0.45f, 1.0f);
            _extraLateralSqueeze = Mathf.Clamp(lateralSqueeze, 0f, 0.28f);
            _extraLateralPreserveVolume = preserveLateralVolume;
        }

        private bool _hasCanonicalBaseBreastPose;
        private Vector3 _canonicalBasePosL, _canonicalBasePosR;
        private Quaternion _canonicalBaseRotL = Quaternion.identity, _canonicalBaseRotR = Quaternion.identity;
        private Vector3 _canonicalBaseScaleL = Vector3.one, _canonicalBaseScaleR = Vector3.one;

        private void Awake()
        {
            if (characterRoot == null) characterRoot = transform;
            EnsurePreset();
            EnsureCanonicalBaseBreastPose();
            InitializeState();
            ApplyBodyShape();
        }

        private void OnEnable()
        {
            if (characterRoot == null) characterRoot = transform;
            _prevRootPos = characterRoot.position;
            _hasPrevRootPos = true;
            SyncSpringBoneFromPreset();
        }

        public void EnsurePreset()
        {
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SoftBodyBreastPreset>();
                preset.ResetToTayunTayunSoftDefaults();
            }
            else if (preset.proneMinSepScale <= 0.01f)
            {
                // Auto-migrate legacy ScriptableObject assets serialized before prone gather fields existed
                preset.proneInwardYawDeg = 16.5f;
                preset.proneInwardSlideMeters = 0.0015f;
                preset.proneLateralNarrow = 0.08f;
                preset.proneMinSepScale = 0.875f;
            }
        }

        private Quaternion _canonicalBaseTipRotL = Quaternion.identity;
        private Quaternion _canonicalBaseTipRotR = Quaternion.identity;
        private bool _hasCanonicalBaseTipRot;

        private void EnsureCanonicalBaseBreastPose()
        {
            if (_hasCanonicalBaseBreastPose || breastLeft == null || breastRight == null)
                return;

            Vector3 curPosL = _stateL.initialized ? _stateL.restLocalPos : breastLeft.localPosition;
            Vector3 curPosR = _stateR.initialized ? _stateR.restLocalPos : breastRight.localPosition;
            Quaternion curRotL = _stateL.initialized ? _stateL.restLocalRot : breastLeft.localRotation;
            Quaternion curRotR = _stateR.initialized ? _stateR.restLocalRot : breastRight.localRotation;
            Vector3 curScaleL = _stateL.initialized ? _stateL.restLocalScale : breastLeft.localScale;
            Vector3 curScaleR = _stateR.initialized ? _stateR.restLocalScale : breastRight.localScale;
            if (breastTipLeft != null && breastTipRight != null)
            {
                _canonicalBaseTipRotL = _stateL.initialized ? _stateL.restTipLocalRot : breastTipLeft.localRotation;
                _canonicalBaseTipRotR = _stateR.initialized ? _stateR.restTipLocalRot : breastTipRight.localRotation;
                _hasCanonicalBaseTipRot = true;
            }

            // Detect if PlusXL (1.40, 1.20, 1.40) transform was already baked onto the prefab bones
            if (curScaleL.x > 1.25f)
            {
                _canonicalBasePosL = curPosL - new Vector3(-0.004f, -0.008f, 0f);
                _canonicalBasePosR = curPosR - new Vector3(+0.004f, -0.008f, 0f);
                _canonicalBaseRotL = Quaternion.Inverse(Quaternion.Euler(14.5f, -12.5f, 0f)) * curRotL;
                _canonicalBaseRotR = Quaternion.Inverse(Quaternion.Euler(14.5f, +12.5f, 0f)) * curRotR;
                _canonicalBaseScaleL = new Vector3(curScaleL.x / 1.40f, curScaleL.y / 1.20f, curScaleL.z / 1.40f);
                _canonicalBaseScaleR = new Vector3(curScaleR.x / 1.40f, curScaleR.y / 1.20f, curScaleR.z / 1.40f);
            }
            else
            {
                _canonicalBasePosL = curPosL;
                _canonicalBasePosR = curPosR;
                _canonicalBaseRotL = curRotL;
                _canonicalBaseRotR = curRotR;
                _canonicalBaseScaleL = curScaleL;
                _canonicalBaseScaleR = curScaleR;
            }

            _hasCanonicalBaseBreastPose = true;
        }

        public void SetBodyShape(MilltinaNoBraBodyShape newShape, bool reinitializeRest = false)
        {
            EnsureCanonicalBaseBreastPose();

            if (_hasCanonicalBaseBreastPose && breastLeft != null && breastRight != null)
            {
                if (newShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL)
                {
                    breastLeft.localPosition = _canonicalBasePosL + new Vector3(-0.004f, -0.008f, 0f);
                    breastRight.localPosition = _canonicalBasePosR + new Vector3(+0.004f, -0.008f, 0f);
                    breastLeft.localRotation = Quaternion.Euler(14.5f, -12.5f, 0f) * _canonicalBaseRotL;
                    breastRight.localRotation = Quaternion.Euler(14.5f, +12.5f, 0f) * _canonicalBaseRotR;
                    breastLeft.localScale = Vector3.Scale(_canonicalBaseScaleL, new Vector3(1.40f, 1.20f, 1.40f));
                    breastRight.localScale = Vector3.Scale(_canonicalBaseScaleR, new Vector3(1.40f, 1.20f, 1.40f));
                    if (springProxyLeft != null && springProxyLeft.childCount > 0)
                        springProxyLeft.GetChild(0).localPosition = new Vector3(0f, 0f, 0.180f);
                    if (springProxyRight != null && springProxyRight.childCount > 0)
                        springProxyRight.GetChild(0).localPosition = new Vector3(0f, 0f, 0.180f);
                }
                else
                {
                    breastLeft.localPosition = _canonicalBasePosL;
                    breastRight.localPosition = _canonicalBasePosR;
                    breastLeft.localRotation = _canonicalBaseRotL;
                    breastRight.localRotation = _canonicalBaseRotR;
                    breastLeft.localScale = _canonicalBaseScaleL;
                    breastRight.localScale = _canonicalBaseScaleR;
                    if (springProxyLeft != null && springProxyLeft.childCount > 0)
                        springProxyLeft.GetChild(0).localPosition = new Vector3(0f, 0f, 0.151f);
                    if (springProxyRight != null && springProxyRight.childCount > 0)
                        springProxyRight.GetChild(0).localPosition = new Vector3(0f, 0f, 0.151f);
                }
                if (_hasCanonicalBaseTipRot && breastTipLeft != null && breastTipRight != null)
                {
                    breastTipLeft.localRotation = _canonicalBaseTipRotL;
                    breastTipRight.localRotation = _canonicalBaseTipRotR;
                }
                if (springProxyLeft != null) springProxyLeft.localRotation = Quaternion.identity;
                if (springProxyRight != null) springProxyRight.localRotation = Quaternion.identity;
            }

            bodyShape = newShape;
            rigTuning = BodyShapeRigTuning.CreateDefault(newShape);
            InitializeState();
            ApplyBodyShape();
            SyncSpringBoneFromPreset();
            SyncSurfaceColliders();
            if (reinitializeRest)
            {
                ResetSimulationState();
                ResetMotionTransitionState(clearPreseeded: true);
            }
        }

        public void ApplyBodyShape()
        {
            var renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in renderers)
            {
                if (smr == null || smr.sharedMesh == null) continue;

                if (deactivateBraMeshForNoBra &&
                    smr.gameObject.name.IndexOf("cloth_bra", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    smr.gameObject.SetActive(false);
                }

                Mesh mesh = smr.sharedMesh;
                // Skip grafted outfit meshes driven by baked 3-variant Fit_* BlendShapes (Lunabelle / Nuts Bunny)
                // so Awake/SetBodyShape never double-applies (Wear bra)Breasts_Big/Cow on top of Fit_Cow0/100/PlusXL.
                if (mesh.GetBlendShapeIndex("Fit_Cow0") >= 0) continue;
                int count = mesh.blendShapeCount;
                for (int i = 0; i < count; i++)
                {
                    string bsName = mesh.GetBlendShapeName(i);
                    // Option Y: Drive (Wear bra)Breasts_Big & (Wear bra)Breasts_Cow for 3 distinct sizes on bare body
                    // (16.06cm / 14.58cm / 15.42cm), while hiding bra mesh and running No_bra physics.
                    if (string.Equals(bsName, "(Wear bra)Breasts_Big", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(bsName, "Breasts_Big", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, rigTuning.breastsBigWeight);
                    }
                    else if (string.Equals(bsName, "(Wear bra)Breasts_Cow", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "Breasts_Cow", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, rigTuning.breastsCowWeight);
                    }
                    else if (string.Equals(bsName, "(Wear bra)Nipple_ON", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, rigTuning.nippleOnWeight);
                    }
                    else if (string.Equals(bsName, "(Wear bra)Breasts_Normal", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Breasts_Cow", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Breasts_Small", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Nipple_ON", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "Breasts_Small", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "Breasts_Flat", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, 0f);
                    }
                }
            }

            SyncSurfaceColliders();
        }

        public void SyncSpringBoneFromPreset()
        {
            if (breastSpringBone == null || preset == null) return;
            breastSpringBone.m_stiffnessForce = preset.springStiffness;
            breastSpringBone.m_dragForce = preset.springDrag;
            breastSpringBone.m_gravityPower = preset.springGravityPower;
            // Match marshmallow_PB PhysBone_L/R radius = 0.03m so limb collisions work without scraping ribcage at rest
            breastSpringBone.m_hitRadius = 0.030f;
        }

        public void SyncSurfaceColliders()
        {
            float targetWorldR = Mathf.Max(0.03f, rigTuning.collisionRadius * rigTuning.colliderScale);
            if (surfaceColliderLeft != null)
            {
                Vector3 ls = surfaceColliderLeft.transform.lossyScale;
                float maxScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z))));
                surfaceColliderLeft.radius = targetWorldR / maxScale;
            }
            if (surfaceColliderRight != null)
            {
                Vector3 ls = surfaceColliderRight.transform.lossyScale;
                float maxScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z))));
                surfaceColliderRight.radius = targetWorldR / maxScale;
            }
        }

        private bool _hasPreseededPalmAnchor;
        private Vector3 _preseededPalmAnchorL, _preseededPalmAnchorR;
        private Animator _cachedTransitionAnimator;

        /// <summary>
        /// Pre-seeds the Left/Right self-grab palm anchors to the exact clip cycle-mean in Chest local space
        /// so alternating L/R motions (e.g. 03-4 Alt01) do not bias toward the frame-0 side peak.
        /// </summary>
        public void PreseedSelfGrabPalmAnchors(Vector3 leftPalmChest, Vector3 rightPalmChest)
        {
            _hasPreseededPalmAnchor = true;
            _preseededPalmAnchorL = leftPalmChest;
            _preseededPalmAnchorR = rightPalmChest;
            _stateL.selfGrabPalmAnchorChest = leftPalmChest;
            _stateL.hasSelfGrabPalmAnchor = true;
            _stateR.selfGrabPalmAnchorChest = rightPalmChest;
            _stateR.hasSelfGrabPalmAnchor = true;
        }

        public void ClearPreseededSelfGrabPalmAnchors()
        {
            _hasPreseededPalmAnchor = false;
            _stateL.hasSelfGrabPalmAnchor = false;
            _stateR.hasSelfGrabPalmAnchor = false;
        }

        /// <summary>
        /// Clears latched palm anchors and residual spring velocities on motion/state switch so the outgoing
        /// motion's palm height/velocity never bleeds into the incoming motion (e.g. M1..M6 -> M7 Hasami).
        /// </summary>
        public void ResetMotionTransitionState(bool clearPreseeded = true)
        {
            if (clearPreseeded)
                _hasPreseededPalmAnchor = false;
            _stateL.hasSelfGrabPalmAnchor = false;
            _stateR.hasSelfGrabPalmAnchor = false;
            _stateL.stage1Velocity = Vector3.zero;
            _stateR.stage1Velocity = Vector3.zero;
            _stateL.inertiaVelocity = Vector3.zero;
            _stateR.inertiaVelocity = Vector3.zero;
            _stateL.tipLagVelocity = Vector3.zero;
            _stateR.tipLagVelocity = Vector3.zero;
            _stateL.smoothedSelfLimbPush = Vector3.zero;
            _stateR.smoothedSelfLimbPush = Vector3.zero;
            _lateralArmSqueezeFollowBoost = false;
            _forearmCradlePhaseSync = false;
        }

        public void ResetSimulationState()
        {
            _stateL.stage1Offset = Vector3.zero;
            _stateL.stage1Velocity = Vector3.zero;
            _stateL.inertiaOffset = Vector3.zero;
            _stateL.inertiaVelocity = Vector3.zero;
            _stateL.smoothedGravTarget = Vector3.zero;
            _stateL.tipLagOffset = Vector3.zero;
            _stateL.tipLagVelocity = Vector3.zero;
            _stateL.grabOffsetLocal = Vector3.zero;
            _stateL.prevGrabOffsetLocal = Vector3.zero;
            _stateL.smoothedSelfLimbPush = Vector3.zero;
            _stateL.prevSelfLimbPush = Vector3.zero;
            _stateL.smoothedSelfGrabOffset = Vector3.zero;
            _stateL.prevSelfGrabOffset = Vector3.zero;
            _stateL.selfGrabPalmAnchorChest = Vector3.zero;
            _stateL.hasSelfGrabPalmAnchor = false;
            _stateL.currentSelfLimbSquish = 0f;
            _stateL.currentSquish = 0f;
            _stateL.activeGrabber = null;
            _stateL.externalHoldWorldAnchor = Vector3.zero;
            _stateL.hasExternalHoldWorldAnchor = false;
            _stateL.prevExtSupportLiftY = 0f;
            _stateL.smoothedExtSupportLiftY = 0f;
            _stateL.smoothedExtSupportFwdSlide = 0f;
            _stateL.extSupportBasePen = 0f;
            _stateL.hasExtSupportBasePen = false;

            _stateR.stage1Offset = Vector3.zero;
            _stateR.stage1Velocity = Vector3.zero;
            _stateR.inertiaOffset = Vector3.zero;
            _stateR.inertiaVelocity = Vector3.zero;
            _stateR.smoothedGravTarget = Vector3.zero;
            _stateR.tipLagOffset = Vector3.zero;
            _stateR.tipLagVelocity = Vector3.zero;
            _stateR.grabOffsetLocal = Vector3.zero;
            _stateR.prevGrabOffsetLocal = Vector3.zero;
            _stateR.smoothedSelfLimbPush = Vector3.zero;
            _stateR.prevSelfLimbPush = Vector3.zero;
            _stateR.smoothedSelfGrabOffset = Vector3.zero;
            _stateR.prevSelfGrabOffset = Vector3.zero;
            _stateR.selfGrabPalmAnchorChest = Vector3.zero;
            _stateR.hasSelfGrabPalmAnchor = false;
            _stateR.currentSelfLimbSquish = 0f;
            _stateR.currentSquish = 0f;
            _stateR.activeGrabber = null;
            _stateR.externalHoldWorldAnchor = Vector3.zero;
            _stateR.hasExternalHoldWorldAnchor = false;
            _stateR.prevExtSupportLiftY = 0f;
            _stateR.smoothedExtSupportLiftY = 0f;
            _stateR.smoothedExtSupportFwdSlide = 0f;
            _stateR.extSupportBasePen = 0f;
            _stateR.hasExtSupportBasePen = false;

            if (breastSpringBone != null)
            {
                breastSpringBone.Setup(force: false);
                breastSpringBone.ExternalForce = Vector3.zero;
                breastSpringBone.ReinitializeRotation();
            }
            if (additionalSpringBones != null)
            {
                foreach (var sb in additionalSpringBones)
                {
                    if (sb == null) continue;
                    sb.Setup(force: false);
                    sb.ExternalForce = Vector3.zero;
                    sb.ReinitializeRotation();
                }
            }
            if (characterRoot != null)
            {
                _prevRootPos = characterRoot.position;
                _hasPrevRootPos = true;
            }
            if (chestBone != null)
            {
                _prevChestPos = chestBone.position;
                _prevChestVel = Vector3.zero;
                _prevChestRot = chestBone.rotation;
                _prevChestAngVel = Vector3.zero;
                _hasPrevChestKinematics = true;
            }
        }

        private void InitializeState()
        {
            if (breastTipLeft == null && breastLeft != null && breastLeft.childCount > 0)
            {
                breastTipLeft = breastLeft.Find("Breast_L.001") ?? breastLeft.GetChild(0);
            }
            if (breastTipRight == null && breastRight != null && breastRight.childCount > 0)
            {
                breastTipRight = breastRight.Find("Breast_R.001") ?? breastRight.GetChild(0);
            }
            InitSide(breastLeft, breastTipLeft, springProxyLeft, true, ref _stateL);
            InitSide(breastRight, breastTipRight, springProxyRight, false, ref _stateR);

            if (breastLeft != null && breastRight != null && chestBone != null)
            {
                float len = Mathf.Max(0.05f, rigTuning.springLength);
                Vector3 tipL = breastLeft.position + chestBone.TransformDirection(_stateL.restForwardChest) * (len * 0.65f);
                Vector3 tipR = breastRight.position + chestBone.TransformDirection(_stateR.restForwardChest) * (len * 0.65f);
                _restTipSeparation = Mathf.Max(0.06f, Vector3.Distance(tipL, tipR));
            }
        }

        private void InitSide(Transform breast, Transform tip, Transform proxy, bool isLeft, ref BreastRuntimeState st)
        {
            if (breast == null) return;
            st.restLocalPos = breast.localPosition;
            st.restLocalRot = breast.localRotation;
            st.restLocalScale = breast.localScale;
            st.restTipLocalRot = tip != null ? tip.localRotation : Quaternion.identity;
            st.restProxyLocalRot = proxy != null ? proxy.localRotation : Quaternion.identity;

            // Rig-agnostic outward X sign in Chest local space (in Unity, Milltina Left breast is -X, Right is +X!)
            Vector3 breastPosInChest = chestBone != null
                ? chestBone.InverseTransformPoint(breast.position)
                : breast.localPosition;
            st.outwardSignX = Mathf.Abs(breastPosInChest.x) > 1e-4f
                ? Mathf.Sign(breastPosInChest.x)
                : (isLeft ? -1f : 1f);

            // Compute breast forward direction in breast-local space using child bone or chest forward fallback
            if (breast.childCount > 0 && breast.GetChild(0).localPosition.sqrMagnitude > 1e-6f)
            {
                st.localForwardAxis = breast.GetChild(0).localPosition.normalized;
            }
            else if (chestBone != null)
            {
                st.localForwardAxis = breast.InverseTransformDirection(chestBone.forward).normalized;
            }
            else
            {
                st.localForwardAxis = Vector3.forward;
            }

            if (chestBone != null)
            {
                st.restForwardChest = chestBone.InverseTransformDirection(breast.TransformDirection(st.localForwardAxis)).normalized;
                // Record upright world-down in Chest space (handles Milltina's -12.08 deg Chest pitch with 0 rest drift!)
                st.restChestLocalGrav = chestBone.InverseTransformDirection(Vector3.down).normalized;
            }
            else
            {
                st.restForwardChest = Vector3.forward;
                st.restChestLocalGrav = Vector3.down;
            }

            st.initialized = true;
        }

        private void LateUpdate()
        {
            StepSoftBody(Time.deltaTime);
        }

        /// <summary>
        /// Deterministic simulation step usable by both LateUpdate and batch preview recording.
        /// </summary>
        public void StepSoftBody(float rawDeltaTime)
        {
            if (chestBone == null || breastLeft == null || breastRight == null) return;
            if (characterRoot == null) characterRoot = transform;
            EnsurePreset();

            if (!_stateL.initialized || !_stateR.initialized)
            {
                InitializeState();
            }

            // Detect teleport or sudden root jump -> reset velocity cleanly to prevent explosions
            if (characterRoot != null)
            {
                if (_hasPrevRootPos &&
                    Vector3.Distance(characterRoot.position, _prevRootPos) > preset.teleportResetDistance)
                {
                    ResetSimulationState();
                }
                _prevRootPos = characterRoot.position;
                _hasPrevRootPos = true;
            }

            float dt = Mathf.Clamp(rawDeltaTime, 1e-4f, preset.maxDeltaTime);

            // Compute chest linear & angular acceleration in Chest local space (matches PhysBone immobile=0.60 inertia!)
            Vector3 chestLocalAccel = Vector3.zero;
            Vector3 chestLocalAngAccel = Vector3.zero;
            if (_hasPrevChestKinematics)
            {
                Vector3 chestVel = (chestBone.position - _prevChestPos) / dt;
                Vector3 worldAccel = (chestVel - _prevChestVel) / dt;
                worldAccel = Vector3.ClampMagnitude(worldAccel, 24f);
                chestLocalAccel = chestBone.InverseTransformDirection(worldAccel);

                Quaternion dq = chestBone.rotation * Quaternion.Inverse(_prevChestRot);
                dq.ToAngleAxis(out float angDeg, out Vector3 angAxis);
                if (angDeg > 180f) angDeg -= 360f;
                Vector3 chestAngVel = (angAxis.sqrMagnitude > 1e-6f && Mathf.Abs(angDeg) > 1e-3f)
                    ? angAxis.normalized * (angDeg * Mathf.Deg2Rad / dt)
                    : Vector3.zero;
                Vector3 worldAngAccel = Vector3.ClampMagnitude((chestAngVel - _prevChestAngVel) / dt, 40f);
                chestLocalAngAccel = chestBone.InverseTransformDirection(worldAngAccel);

                _prevChestVel = chestVel;
                _prevChestPos = chestBone.position;
                _prevChestAngVel = chestAngVel;
                _prevChestRot = chestBone.rotation;
            }
            else
            {
                _prevChestPos = chestBone.position;
                _prevChestVel = Vector3.zero;
                _prevChestRot = chestBone.rotation;
                _prevChestAngVel = Vector3.zero;
                _hasPrevChestKinematics = true;
            }

            // Compute posture-relative gravity vector in Chest local space
            Vector3 worldGravDir = Physics.gravity.sqrMagnitude > 1e-4f
                ? Physics.gravity.normalized
                : Vector3.down;
            Vector3 chestLocalGrav = chestBone.InverseTransformDirection(worldGravDir);

            // Evaluate Left and Right independently
            EvaluateBreastSide(breastLeft, springProxyLeft, true, chestLocalGrav, chestLocalAccel, chestLocalAngAccel, dt,
                ref _stateL, out Vector3 posOffsetL, out Quaternion rotDeltaL, out Quaternion tipFlexChestL, out Vector3 scaleL, out Vector3 tipWorldL);
            EvaluateBreastSide(breastRight, springProxyRight, false, chestLocalGrav, chestLocalAccel, chestLocalAngAccel, dt,
                ref _stateR, out Vector3 posOffsetR, out Quaternion rotDeltaR, out Quaternion tipFlexChestR, out Vector3 scaleR, out Vector3 tipWorldR);

            // Mutual inter-breast anti-clipping:
            //   - Idle/normal: keeps clean wide rest separation (104% rest / 1.94 * radius)
            //   - Active self-hand cupping (_selfGrabWeight > 0): allows breasts to gather snugly into
            //     a tight, touching cleavage (InterOverlap ~ -1..-3mm) while strictly preventing midline overlap!
            //   - Face-down / prone (marshmallow_PB Target_Sag): smoothly relaxes minSeparation down to
            //     preset.proneMinSepScale so gravity-gathered breasts hug together cleanly along pure +-X!
            Vector3 avgRestFwd = (0.5f * (_stateL.restForwardChest + _stateR.restForwardChest)).normalized;
            float avgFwdDot = Mathf.Clamp01(Vector3.Dot(chestLocalGrav, avgRestFwd));
            float avgProneF = Mathf.Clamp01((avgFwdDot - 0.30f) / 0.55f);
            float avgProneSmooth = avgProneF * avgProneF * (3f - 2f * avgProneF);
            float xlT = Mathf.Clamp01((rigTuning.collisionRadius - 0.072f) / 0.008f);
            float cowCleavageExtra = (rigTuning.breastsCowWeight / 100f) * 0.0110f * Mathf.Max(1f, rigTuning.restLocalScale.x);
            float baseMinSep = Mathf.Max(_restTipSeparation * 0.90f, rigTuning.collisionRadius * 1.98f + cowCleavageExtra);
            float effectiveProneMinSep = Mathf.Lerp(Mathf.Clamp(preset.proneMinSepScale, 0.65f, 1.0f), 0.928f, xlT);
            float proneSepScale = Mathf.Lerp(1.0f, effectiveProneMinSep, avgProneSmooth);
            float activeMinSepScale = _extraMinSepScale < 0.999f ? Mathf.Min(_extraMinSepScale, proneSepScale) : proneSepScale;
            float minSeparation = baseMinSep * activeMinSepScale;
            Vector3 between = tipWorldL - tipWorldR;
            float sep = between.magnitude;
            // For tight-cleavage / prone modes (activeMinSepScale < 1), also guard Chest-local horizontal X separation
            // and per-breast midline wall so alternating left-up/right-down or lateral chest sway (e.g. 03-4 Alt01)
            // cannot cross the sternum midline x = 0 just because vertical |yL - yR| inflates 3D tip distance!
            if (activeMinSepScale < 0.999f && chestBone != null)
            {
                Vector3 tipChestL = chestBone.InverseTransformPoint(tipWorldL);
                Vector3 tipChestR = chestBone.InverseTransformPoint(tipWorldR);
                float outSignL = _stateL.outwardSignX; // -1 for Left (-X), +1 for Right (+X)
                float outSignR = _stateR.outwardSignX;
                float halfMinSep = minSeparation * 0.5f;
                float lenSafe = Mathf.Max(0.06f, rigTuning.springLength * 0.62f);

                // 1) Per-breast midline wall (prevents single-side lateral sway / alternating lift from crossing x = 0)
                float defL = halfMinSep - (tipChestL.x * outSignL);
                if (defL > 0f)
                {
                    posOffsetL += new Vector3(outSignL * (defL * 0.40f), 0f, 0f);
                    float yawL = Mathf.Clamp((defL * 0.60f / lenSafe) * Mathf.Rad2Deg, 0f, 26f);
                    rotDeltaL = Quaternion.Euler(0f, outSignL * yawL, 0f) * rotDeltaL;
                    scaleL = ApplyVolumeSquish(scaleL, Mathf.Clamp01(defL / minSeparation) * 0.18f);
                }
                float defR = halfMinSep - (tipChestR.x * outSignR);
                if (defR > 0f)
                {
                    posOffsetR += new Vector3(outSignR * (defR * 0.40f), 0f, 0f);
                    float yawR = Mathf.Clamp((defR * 0.60f / lenSafe) * Mathf.Rad2Deg, 0f, 26f);
                    rotDeltaR = Quaternion.Euler(0f, outSignR * yawR, 0f) * rotDeltaR;
                    scaleR = ApplyVolumeSquish(scaleR, Mathf.Clamp01(defR / minSeparation) * 0.18f);
                }

                // 2) Residual pairwise horizontal X separation (handles symmetric cases identically to 3D check)
                float xSepAfter = ((tipChestL.x + (defL > 0f ? outSignL * defL : 0f)) - (tipChestR.x + (defR > 0f ? outSignR * defR : 0f))) * outSignL;
                float effSep = Mathf.Min(sep + Mathf.Max(0f, defL) + Mathf.Max(0f, defR), xSepAfter);
                if (effSep < minSeparation)
                {
                    float deficit = minSeparation - effSep;
                    Vector3 pushDirChest = new Vector3(outSignL, 0f, 0f);
                    float posSep = deficit * 0.20f;
                    posOffsetL += pushDirChest * posSep;
                    posOffsetR -= pushDirChest * posSep;
                    float yawFixDeg = Mathf.Clamp((deficit * 0.30f / lenSafe) * Mathf.Rad2Deg, 0f, 22f);
                    rotDeltaL = Quaternion.Euler(0f, outSignL * yawFixDeg, 0f) * rotDeltaL;
                    rotDeltaR = Quaternion.Euler(0f, -outSignL * yawFixDeg, 0f) * rotDeltaR;
                    float interSquish = Mathf.Clamp01(deficit / minSeparation) * 0.20f;
                    scaleL = ApplyVolumeSquish(scaleL, interSquish);
                    scaleR = ApplyVolumeSquish(scaleR, interSquish);
                }
            }
            else if (sep < minSeparation && sep > 1e-5f)
            {
                float deficit = minSeparation - sep;
                Vector3 pushDirChest = chestBone.InverseTransformDirection(between / sep);
                // Guard against midline inversion: always separate Left toward _stateL.outwardSignX (-X) and Right toward +X!
                if (pushDirChest.x * _stateL.outwardSignX < 0.25f)
                {
                    pushDirChest = new Vector3(_stateL.outwardSignX, 0f, 0f);
                }
                // Exact 1.0x total separation split (40% root slide + 60% tip yaw = 100%, ZERO 2.4x overshoot bounce!)
                float posSep = deficit * 0.20f;
                posOffsetL += pushDirChest * posSep;
                posOffsetR -= pushDirChest * posSep;

                float lenSafe = Mathf.Max(0.06f, rigTuning.springLength * 0.62f);
                float yawFixDeg = Mathf.Clamp((deficit * 0.30f / lenSafe) * Mathf.Rad2Deg, 0f, 22f);
                float outSignL = _stateL.outwardSignX; // -1 for Left (-X), +1 for Right (+X)
                rotDeltaL = Quaternion.Euler(0f, outSignL * yawFixDeg, 0f) * rotDeltaL;
                rotDeltaR = Quaternion.Euler(0f, -outSignL * yawFixDeg, 0f) * rotDeltaR;

                float interSquish = Mathf.Clamp01(deficit / minSeparation) * 0.20f;
                scaleL = ApplyVolumeSquish(scaleL, interSquish);
                scaleR = ApplyVolumeSquish(scaleR, interSquish);
            }

            // Apply final clamped transforms onto real Breast_L / Breast_R
            ApplyFinalTransform(breastLeft, breastTipLeft, ref _stateL, true, posOffsetL, rotDeltaL, tipFlexChestL, scaleL);
            ApplyFinalTransform(breastRight, breastTipRight, ref _stateR, false, posOffsetR, rotDeltaR, tipFlexChestR, scaleR);

            // Enforce floor plane anti-clipping in world space (required for crawling/lying poses)
            if (preset.enableFloorCollision)
            {
                EnforceFloorPlane(breastLeft, rigTuning.collisionRadius);
                EnforceFloorPlane(breastRight, rigTuning.collisionRadius);
            }

            // Pass 3 (Post-SoftBody Closed-Loop Hand Contact IK):
            // Lock cupped hands onto the live deformed breast underside contact sockets AFTER lift, squish,
            // jiggle, and inter-breast anti-clipping have finalized (0-frame lag, mathematically zero floating!).
            if (linkedHandRig == null)
            {
                linkedHandRig = GetComponent<SelfHandBreastRigController>()
                             ?? GetComponentInParent<SelfHandBreastRigController>();
            }
            if (linkedHandRig != null && linkedHandRig.isActiveAndEnabled)
            {
                linkedHandRig.StepPostSoftBodyContactIK();
            }

            // Pass 3b (Post-IK Cloth Anti-Clipping Guard for Scene_Lap Lilia Mare cape/robe/frills):
            // Runs strictly AFTER StepPostSoftBodyContactIK finalizes UpperArm/LowerArm poses so arm-parented
            // cloth chains (LiliaMare_Shawl, LiliaMare_Robe frills/ribbons) project against the exact final arm pose.
            if (_linkedSpringDriver == null)
            {
                _linkedSpringDriver = GetComponent<VrmSpringBoneLateDriver>()
                                   ?? GetComponentInParent<VrmSpringBoneLateDriver>();
            }
            if (_linkedSpringDriver != null && _linkedSpringDriver.isActiveAndEnabled && !_linkedSpringDriver.DeferHairStepToPostBlend)
            {
                _linkedSpringDriver.ApplyPostIkLapClothGuards();
            }

            if (linkedAllFours == null)
            {
                linkedAllFours = GetComponent<AllFoursUpperBodyPostureController>()
                              ?? GetComponentInParent<AllFoursUpperBodyPostureController>();
            }
            if (linkedAllFours != null && linkedAllFours.isActiveAndEnabled && linkedAllFours.allFoursActive)
            {
                linkedAllFours.StepPostSoftBodyPlugTracking();
            }
        }

        private void EvaluateBreastSide(
            Transform breast,
            Transform proxy,
            bool isLeft,
            Vector3 chestLocalGrav,
            Vector3 chestLocalAccel,
            Vector3 chestLocalAngAccel,
            float dt,
            ref BreastRuntimeState st,
            out Vector3 totalPosOffsetChest,
            out Quaternion totalRotDeltaLocal,
            out Quaternion tipFlexDeltaChest,
            out Vector3 finalScale,
            out Vector3 predictedTipWorld)
        {
            float outSign = st.outwardSignX; // -1 for Left (-X), +1 for Right (+X)
            float len = Mathf.Max(0.05f, rigTuning.springLength);
            Vector3 restFwd = st.restForwardChest;
            ExternalBreastHoldParams extHold = isLeft ? _externalHoldL : _externalHoldR;
            float extW = Mathf.Clamp01(extHold.weight);

            // 1. Posture-aware gravity target in Chest space (faithful to marshmallow_PB gravity=0.25, gravityFalloff=1.0)
            //    - Upright rest pose: uprightDot = 1.0 -> falloffWeight = 0.0 (ZERO rest drift!)
            //    - Forward lean 65 deg: chestLocalGrav = (0, -0.42, +0.91) -> hangs FORWARD (+Z) & DOWNWARD (-Y)
            //    - Supine 82 deg: chestLocalGrav = (0, -0.14, -0.99) -> flattens BACKWARD (-Z) & spreads OUTWARD (outSign!)
            //    - Side-lying 75 deg: chestLocalGrav.x = +-0.96 -> sags smoothly toward floor side!
            float uprightDot = Mathf.Clamp(Vector3.Dot(chestLocalGrav, st.restChestLocalGrav), -1f, 1f);
            float postureTilt01 = Mathf.Clamp01(1f - Mathf.Max(0f, uprightDot));
            float gravWeight = Mathf.Lerp(1f, postureTilt01, preset.gravityFalloff);

            // Supine factor: 0 when upright/forward-leaning, rises smoothly to 1 when chest faces ceiling
            float backDot = -Vector3.Dot(chestLocalGrav, restFwd);
            float supineFactor = Mathf.Clamp01((backDot - 0.22f) / 0.65f);
            float supineSmooth = supineFactor * supineFactor * (3f - 2f * supineFactor);

            // Forward-hang / prone gather factor (marshmallow_PB Gravity_Rotation Target_L/R_Sag + MPB_L_Scale):
            // Strictly 0 when upright/slight-lean (fwdDot <= 0.30 -> 100% bit-identical for existing states),
            // rises smoothly to 1 when chest faces floor (forward lean / all-fours) to gather breasts inward!
            float fwdDot = Mathf.Clamp01(Vector3.Dot(chestLocalGrav, restFwd));
            float proneFactor = Mathf.Clamp01((fwdDot - 0.30f) / 0.55f);
            float proneSmooth = proneFactor * proneFactor * (3f - 2f * proneFactor);

            // Gravity tip offset target in Chest space:
            //   - Lateral (X): pulls toward gravity.x, flows OUTWARD when supine (+outSign), and gathers INWARD when prone (-outSign!)
            //   - Vertical (Y): pulls strictly DOWNWARD with gravity.y — when cupped from underneath (_selfGrabWeight > 0),
            //     the supporting palms physically carry the breast weight so gravity cannot drag it down through the palms!
            //   - Axial (Z): stretches forward on forward lean (+Z) and sinks/flattens backward on supine (-Z)
            float xlT = Mathf.Clamp01((rigTuning.collisionRadius - 0.072f) / 0.008f);
            float supineOutwardArcMeters = Mathf.Sin(preset.supineOutwardYawDeg * Mathf.Deg2Rad) * len;
            float effectiveProneYawDeg = Mathf.Lerp(preset.proneInwardYawDeg, Mathf.Min(preset.proneInwardYawDeg, 14.5f), xlT);
            float proneInwardArcMeters = Mathf.Sin(effectiveProneYawDeg * Mathf.Deg2Rad) * len;
            float rawGravY = (chestLocalGrav.y * 0.056f - supineSmooth * 0.008f) * gravWeight;
            float underSupportBlock = Mathf.Clamp01(Mathf.Max(_selfGrabWeight * _selfGrabPalmAdhesion, extW * extHold.gravitySupportWeight));
            float supportedGravY = rawGravY < 0f ? Mathf.Lerp(rawGravY, rawGravY * 0.15f, underSupportBlock) : rawGravY;
            Vector3 gravTipTargetChest = new Vector3(
                (chestLocalGrav.x * 0.048f + outSign * supineSmooth * supineOutwardArcMeters - outSign * proneSmooth * proneInwardArcMeters) * gravWeight,
                supportedGravY,
                (fwdDot * 0.024f - supineSmooth * preset.supineBackwardSinkMeters) * gravWeight
            );

            // 2. VRMSpringBone limb-collider deflection (for arm/leg anti-clipping via shared VRMSpringBoneColliderGroups)
            Vector3 limbCollisionPushChest = Vector3.zero;
            if (proxy != null)
            {
                Vector3 proxyRestDir = st.restProxyLocalRot * Vector3.forward;
                Vector3 proxyCurDir = proxy.localRotation * Vector3.forward;
                Vector3 proxyDelta = (proxyCurDir - proxyRestDir) * len;
                // Only take gentle lateral/collider influence (attenuated during self-hand grab so hand colliders don't blast breasts away from palms!)
                float proxyScale = Mathf.Lerp(0.25f, 0.05f, _selfGrabWeight);
                limbCollisionPushChest = Vector3.ClampMagnitude(proxyDelta, len * 0.30f) * proxyScale;
            }

            // 3. Coupled 2-stage marshmallow_PB oscillator (Stage 1: PhysBone + Stage 2: Inertia, Immobile = 0.60)
            //    Because (1 - immobile) = 0.40, the breast moves WITH the chest on hops (NEVER pinned in mid-air!)
            //    and then rings freely for 3-5 soft tayuntayun oscillations when the chest decelerates/stops!
            float mobileFactor = Mathf.Clamp01(1f - preset.immobile);
            Vector3 tipOffsetFromChest = breast.localPosition + restFwd * (len * 0.65f);
            Vector3 tangentialAccel = Vector3.Cross(chestLocalAngAccel, tipOffsetFromChest);
            Vector3 totalInertialAccel = chestLocalAccel + tangentialAccel;

            // External acceleration force in Chest space (opposite to chest acceleration, scaled by 1-immobile).
            // In ForearmCradleHug (Lap M6), crossed forearms firmly clamp & cradle the breasts against the chest:
            // suppress opposite-phase inertial recoil and critically damp Stage 1/2 so breasts move IN PHASE WITH the body!
            float extInertiaScale = 1f - extHold.inertiaDampFactor * extW;
            if (_forearmCradlePhaseSync) extInertiaScale *= 0.06f;
            Vector3 inertialForce = -totalInertialAccel * (mobileFactor * extInertiaScale * preset.bodyAccelImpulseGain * preset.primaryFrequency * preset.primaryFrequency);

            // Stage 1 spring (PhysBone_L/R: pull=0.04, momentum=1.0 -> soft, bouncy, low damping)
            float w1 = _forearmCradlePhaseSync ? (preset.primaryFrequency * 1.55f) : preset.primaryFrequency;
            float z1 = extW > 1e-4f
                ? Mathf.Lerp(preset.primaryDamping, Mathf.Max(preset.primaryDamping, 0.60f), extHold.inertiaDampFactor * extW)
                : preset.primaryDamping;
            if (_forearmCradlePhaseSync) z1 = Mathf.Max(z1, 0.95f);
            Vector3 stage1Target = gravTipTargetChest + limbCollisionPushChest;
            Vector3 a1 = (stage1Target - st.stage1Offset) * (w1 * w1) - st.stage1Velocity * (2f * z1 * w1) + inertialForce;
            st.stage1Velocity += a1 * dt;
            st.stage1Offset += st.stage1Velocity * dt;
            st.stage1Offset = Vector3.ClampMagnitude(st.stage1Offset, len * 0.68f);

            // Stage 2 spring (Inertia_L/R: pull=0.04, momentum=0.90 -> gelatinous phase-lagged secondary wave)
            Vector3 combinedTipDelta = st.stage1Offset * preset.primarySwingGain;
            if (preset.enableInertiaLayer)
            {
                float w2 = _forearmCradlePhaseSync ? (preset.inertiaFrequency * 1.55f) : preset.inertiaFrequency;
                float z2 = _forearmCradlePhaseSync ? Mathf.Max(preset.inertiaDamping, 0.95f) : preset.inertiaDamping;
                Vector3 a2 = (st.stage1Offset - st.inertiaOffset) * (w2 * w2) - st.inertiaVelocity * (2f * z2 * w2);
                st.inertiaVelocity += a2 * dt;
                st.inertiaOffset += st.inertiaVelocity * dt;
                st.inertiaOffset = Vector3.ClampMagnitude(st.inertiaOffset, len * 0.72f);

                // Blend Stage 1 + Stage 2 cleanly (marshmallow_PB Rotation_X/Y/Z blend): both move in-phase with soft overshoot!
                combinedTipDelta = Vector3.Lerp(st.stage1Offset, st.inertiaOffset, Mathf.Clamp01(preset.inertiaBlend)) * preset.primarySwingGain;
            }

            // Convert combined tip displacement into clean Breast_L/R rotation in Chest space
            // (Perpendicular component rotates the breast naturally so TIP moves ~2.5-3.0x more than BASE!)
            Vector3 rotTargetDir = restFwd * len + combinedTipDelta;
            Quaternion primaryPlusInertiaChest = rotTargetDir.sqrMagnitude > 1e-6f
                ? Quaternion.FromToRotation(restFwd, rotTargetDir.normalized)
                : Quaternion.identity;

            Quaternion gravityRotChest = Quaternion.identity; // Already smoothly integrated inside Stage 1/2 gravity target!
            // Smooth posture gravity target so rapid posture flips (e.g. Lean -> Supine) never trigger
            // an inverse-direction parallel translation step spike on the breast root!
            st.smoothedGravTarget = Vector3.Lerp(st.smoothedGravTarget, gravTipTargetChest, 1f - Mathf.Exp(-9f * dt));

            // Keep lateral root translation gentle during supine & prone (rotation drives the smooth circular arc
            // so Chest-weighted mid-slope and Breast-weighted tip NEVER shear apart!)
            float nonSupineX = chestLocalGrav.x * 0.048f * gravWeight;
            float effectiveProneSlide = Mathf.Lerp(preset.proneInwardSlideMeters, 0f, xlT);
            Vector3 gravityDeltaChest = new Vector3(
                nonSupineX * preset.parallelStrengthX
                + outSign * supineSmooth * gravWeight * preset.supineOutwardSlideMeters
                - outSign * proneSmooth * gravWeight * effectiveProneSlide,
                gravTipTargetChest.y * preset.parallelStrengthY,
                (fwdDot * 0.014f - supineSmooth * preset.supineBackwardSinkMeters) * gravWeight
            );
            Vector3 blendedTipDelta = combinedTipDelta;

            // 4. Parallel bone translation (exact marshmallow_PB 007 values: strengthX = 0.50, strengthY = 0.30)
            Vector3 parallelOffsetChest = Vector3.zero;
            if (preset.enableParallelTranslation)
            {
                // Subtract smoothed gravity component so dynamic parallel slide tracks pure bounce inertia
                Vector3 dynamicTipDelta = blendedTipDelta - st.smoothedGravTarget;
                parallelOffsetChest = new Vector3(
                    dynamicTipDelta.x * preset.parallelStrengthX,
                    dynamicTipDelta.y * preset.parallelStrengthY,
                    dynamicTipDelta.z * 0.20f
                );
                parallelOffsetChest = Vector3.ClampMagnitude(parallelOffsetChest, Mathf.Min(preset.maxTranslationMeters, 0.022f));
            }

            // 5. VR Contact & Grab interaction (Full vs Subtle, Grab ON/OFF)
            Vector3 breastCenterWorld = breast.parent.TransformPoint(st.restLocalPos) +
                                        breast.parent.TransformDirection(st.restLocalRot * st.localForwardAxis) * (len * 0.5f);
            float contactDispGain = contactMode == ContactInteractionMode.Full
                ? preset.fullContactDisplacementGain
                : preset.subtleContactDisplacementGain;
            float contactSquishGain = contactMode == ContactInteractionMode.Full
                ? preset.fullContactSquishGain
                : preset.subtleContactSquishGain;

            Vector3 contactPushChest = Vector3.zero;
            float contactSquish = 0f;
            Vector3 targetGrabChest = Vector3.zero;
            bool grabActiveThisFrame = false;

            if (!enableGrab)
            {
                st.activeGrabber = null;
            }

            foreach (var src in SoftBodyContactSource.ActiveSources)
            {
                if (src == null || !src.isActiveAndEnabled) continue;

                Vector3 srcPos = src.ContactWorldPosition;
                Vector3 toBreast = breastCenterWorld - srcPos;
                float dist = toBreast.magnitude;
                float combinedRadius = rigTuning.collisionRadius + src.radius;

                // Grab handling (only when enableGrab == true)
                if (enableGrab && src.isGrabbing)
                {
                    if (st.activeGrabber == null && dist <= preset.grabReachMeters)
                    {
                        st.activeGrabber = src;
                    }
                    if (st.activeGrabber == src)
                    {
                        grabActiveThisFrame = true;
                        Vector3 pullWorld = src.TargetWorldPosition - breastCenterWorld;
                        Vector3 pullChest = chestBone.InverseTransformDirection(pullWorld);
                        targetGrabChest = Vector3.ClampMagnitude(pullChest, preset.maxGrabPullMeters);
                        continue;
                    }
                }
                else if (st.activeGrabber == src)
                {
                    st.activeGrabber = null;
                }

                // Non-penetrating push pressure from PhysicsHandFollower (Target - SurfaceHand)
                Vector3 pressureWorld = src.PushPressureVector;
                float pressureMag = pressureWorld.magnitude;
                bool withinContactRange = dist < (combinedRadius + 0.03f);

                if (withinContactRange)
                {
                    float overlap = Mathf.Max(0f, combinedRadius - dist);
                    Vector3 pushDirWorld = dist > 1e-5f ? (toBreast / dist) : -chestBone.forward;

                    // Combine direct overlap with Target-Follower pressure projected toward breast
                    float projectedPressure = Mathf.Max(0f, Vector3.Dot(pressureWorld, pushDirWorld));
                    float totalPushMeters = (overlap + projectedPressure * 0.45f) * src.pressureMultiplier;

                    if (totalPushMeters > 1e-4f)
                    {
                        Vector3 pushChest = chestBone.InverseTransformDirection(pushDirWorld * totalPushMeters);
                        contactPushChest += pushChest * contactDispGain;
                        float normalizedSquish = Mathf.Clamp01(totalPushMeters / Mathf.Max(0.03f, rigTuning.collisionRadius * 1.35f));
                        contactSquish = Mathf.Max(contactSquish, normalizedSquish * contactSquishGain);
                    }
                }
            }

            // 5a-2. Optional external plug capsule physical contact (world-fixed vertical/tilted GPZ plug)
            if (_extPlugCapsuleEnabled)
            {
                float plugProbeRad = Mathf.Max(0.032f, rigTuning.collisionRadius * 0.92f);
                EvaluateLimbProbe(breastCenterWorld, plugProbeRad, _extPlugBaseWorld, _extPlugTipWorld, true, _extPlugRadiusMeters, out float plugPen, out Vector3 plugPushDirW);
                if (isLeft) LastPlugContactPenL = plugPen;
                else LastPlugContactPenR = plugPen;
                if (plugPen > 1e-4f)
                {
                    Vector3 plugPushChest = chestBone.InverseTransformDirection(plugPushDirW * (plugPen * _extPlugPushGain));
                    contactPushChest += plugPushChest;
                    float plugNormSq = Mathf.Clamp01(plugPen / Mathf.Max(0.025f, rigTuning.collisionRadius * 0.85f));
                    contactSquish = Mathf.Max(contactSquish, plugNormSq * _extPlugSquishGain);
                }
            }
            else
            {
                if (isLeft) LastPlugContactPenL = 0f;
                else LastPlugContactPenR = 0f;
            }

            // 5a-3. Optional external horizontal support surface cushion & volume-preserving squish (e.g., supine partner torso/waist)
            bool dynamicRideSurface = _extSupportSurfaceEnabled && _extSupportLiftShare > 0.30f;
            float extSupportUpLiftY = 0f;
            float extSupportFwdSlide = 0f;
            float extSupportRawPen = 0f;
            float xlRideT = Mathf.Clamp01((rigTuning.collisionRadius - 0.072f) / 0.008f);
            float cow0RideT = (1f - Mathf.Clamp01(rigTuning.breastsCowWeight / 100f)) * (1f - xlRideT);
            if (_extSupportSurfaceEnabled)
            {
                Vector3 liveHangCenterW = breast.parent.TransformPoint(st.restLocalPos) +
                                          chestBone.TransformDirection(st.smoothedGravTarget + restFwd * (len * 0.62f));
                float breastBotApproxY = liveHangCenterW.y - rigTuning.collisionRadius * 0.95f;
                float surfPen = Mathf.Max(0f, _extSupportSurfaceY - breastBotApproxY);
                extSupportRawPen = surfPen;
                if (isLeft) LastSupportPenL = surfPen;
                else LastSupportPenR = surfPen;
                if (surfPen > 1e-4f)
                {
                    if (dynamicRideSurface)
                    {
                        // Track lowest-phase resting penetration so the dynamic waist stroke above rest translates
                        // with generous, lively amplitude (~16..20mm) without pre-saturating at the bottom pose!
                        if (!st.hasExtSupportBasePen)
                        {
                            st.extSupportBasePen = surfPen;
                            st.hasExtSupportBasePen = true;
                        }
                        else if (surfPen < st.extSupportBasePen)
                        {
                            st.extSupportBasePen = Mathf.Lerp(st.extSupportBasePen, surfPen, 1f - Mathf.Exp(-4f * dt));
                        }
                        else
                        {
                            // Very slow upward drift so periodic troughs anchor the baseline cleanly
                            st.extSupportBasePen = Mathf.Lerp(st.extSupportBasePen, surfPen, 1f - Mathf.Exp(-0.15f * dt));
                        }
                        float cow100RideT = (1f - xlRideT) * (1f - cow0RideT);
                        float baseLiftCap = Mathf.Lerp(0.011f, 0.042f, xlRideT);
                        float baseLiftGain = Mathf.Lerp(0.25f, 0.56f, xlRideT);
                        float baseLift = SoftClamp(st.extSupportBasePen * baseLiftGain, 0f, baseLiftCap);
                        float deltaPen = Mathf.Max(0f, surfPen - st.extSupportBasePen);
                        float maxRideUp = Mathf.Lerp(Mathf.Lerp(0.038f, 0.027f, cow0RideT), 0.070f, xlRideT);
                        float targetLiftY = SoftClamp(baseLift + deltaPen * _extSupportLiftShare * 1.18f, 0f, maxRideUp);
                        float targetFwdSlide = 0f;
                        if (xlRideT > 1e-3f)
                            targetFwdSlide = SoftClamp(surfPen * 0.36f * xlRideT, 0f, 0.032f * xlRideT);
                        else if (cow100RideT > 1e-3f)
                            targetFwdSlide = SoftClamp(surfPen * 0.16f * cow100RideT, 0f, 0.011f * cow100RideT);

                        // Smooth exponential filter eliminates any single-frame micro-step jitter while staying responsive
                        float rideFollow = 1f - Mathf.Exp(-14f * dt);
                        if (st.smoothedExtSupportLiftY <= 1e-6f && st.prevExtSupportLiftY <= 1e-6f)
                        {
                            st.smoothedExtSupportLiftY = targetLiftY;
                            st.smoothedExtSupportFwdSlide = targetFwdSlide;
                        }
                        else
                        {
                            st.smoothedExtSupportLiftY = Mathf.Lerp(st.smoothedExtSupportLiftY, targetLiftY, rideFollow);
                            st.smoothedExtSupportFwdSlide = Mathf.Lerp(st.smoothedExtSupportFwdSlide, targetFwdSlide, rideFollow);
                        }
                        extSupportUpLiftY = st.smoothedExtSupportLiftY;
                        extSupportFwdSlide = st.smoothedExtSupportFwdSlide;

                        Vector3 liftChest = chestBone.InverseTransformDirection(Vector3.up * extSupportUpLiftY);
                        contactPushChest += liftChest;
                        if (extSupportFwdSlide > 1e-5f)
                            contactPushChest += restFwd * extSupportFwdSlide;

                        float liftVelDelta = extSupportUpLiftY - st.prevExtSupportLiftY;
                        if (Mathf.Abs(liftVelDelta) > 1e-6f)
                            st.stage1Velocity += chestBone.InverseTransformDirection(Vector3.up * (liftVelDelta * 1.2f));
                    }
                    else
                    {
                        extSupportUpLiftY = surfPen * _extSupportLiftShare;
                        Vector3 liftChest = chestBone.InverseTransformDirection(Vector3.up * extSupportUpLiftY);
                        contactPushChest += liftChest;
                    }
                    float surfNormSq = Mathf.Clamp01(surfPen / Mathf.Max(0.024f, rigTuning.collisionRadius * 0.50f));
                    contactSquish = Mathf.Max(contactSquish, surfNormSq * _extSupportSquishGain);
                }
                else if (dynamicRideSurface)
                {
                    if (st.smoothedExtSupportLiftY > 1e-6f || st.smoothedExtSupportFwdSlide > 1e-6f)
                    {
                        float rideFollow = 1f - Mathf.Exp(-14f * dt);
                        st.smoothedExtSupportLiftY = Mathf.Lerp(st.smoothedExtSupportLiftY, 0f, rideFollow);
                        st.smoothedExtSupportFwdSlide = Mathf.Lerp(st.smoothedExtSupportFwdSlide, 0f, rideFollow);
                        if (st.smoothedExtSupportLiftY <= 1e-6f) st.smoothedExtSupportLiftY = 0f;
                        if (st.smoothedExtSupportFwdSlide <= 1e-6f) st.smoothedExtSupportFwdSlide = 0f;

                        if (st.smoothedExtSupportLiftY <= 1e-6f)
                        {
                            st.extSupportBasePen = 0f;
                            st.hasExtSupportBasePen = false;
                        }
                        else if (st.hasExtSupportBasePen)
                        {
                            st.extSupportBasePen = Mathf.Lerp(st.extSupportBasePen, 0f, 1f - Mathf.Exp(-4f * dt));
                        }

                        extSupportUpLiftY = st.smoothedExtSupportLiftY;
                        extSupportFwdSlide = st.smoothedExtSupportFwdSlide;

                        if (extSupportUpLiftY > 1e-6f)
                            contactPushChest += chestBone.InverseTransformDirection(Vector3.up * extSupportUpLiftY);
                        if (extSupportFwdSlide > 1e-5f)
                            contactPushChest += restFwd * extSupportFwdSlide;

                        float liftVelDelta = extSupportUpLiftY - st.prevExtSupportLiftY;
                        if (Mathf.Abs(liftVelDelta) > 1e-6f)
                            st.stage1Velocity += chestBone.InverseTransformDirection(Vector3.up * (liftVelDelta * 1.2f));
                    }
                    else
                    {
                        st.smoothedExtSupportLiftY = 0f;
                        st.smoothedExtSupportFwdSlide = 0f;
                        st.extSupportBasePen = 0f;
                        st.hasExtSupportBasePen = false;
                    }
                }
                st.prevExtSupportLiftY = extSupportUpLiftY;
            }
            else
            {
                st.prevExtSupportLiftY = 0f;
                st.smoothedExtSupportLiftY = 0f;
                st.smoothedExtSupportFwdSlide = 0f;
                st.extSupportBasePen = 0f;
                st.hasExtSupportBasePen = false;
                if (isLeft) LastSupportPenL = 0f;
                else LastSupportPenR = 0f;
            }

            // Enforce marshmallow_PB Buffer_Limit: strictly cap backward (-Z) ribcage sink and lateral (X/Y) push
            // so Breast_L/R never folds underneath the upper-chest slope (Breast_L.001 / Chest weight boundary)!
            float maxBack = Mathf.Max(0.004f, preset.maxContactBackwardMeters);
            float maxLat = Mathf.Max(0.005f, preset.maxContactLateralMeters);
            float cow100UpT = (1f - xlRideT) * (1f - cow0RideT);
            float maxUpY = dynamicRideSurface ? Mathf.Max(maxLat, Mathf.Lerp(Mathf.Lerp(0.040f, 0.029f, cow0RideT), 0.072f, xlRideT)) : maxLat;
            float maxFwdZ = maxLat * 0.6f;
            if (dynamicRideSurface && xlRideT > 1e-3f) maxFwdZ = Mathf.Max(maxFwdZ, 0.036f * xlRideT);
            else if (dynamicRideSurface && cow100UpT > 1e-3f) maxFwdZ = Mathf.Max(maxFwdZ, 0.014f * cow100UpT);
            contactPushChest.x = Mathf.Clamp(contactPushChest.x, -maxLat, maxLat);
            contactPushChest.y = Mathf.Clamp(contactPushChest.y, -maxLat, maxUpY);
            contactPushChest.z = Mathf.Clamp(contactPushChest.z, -maxBack, maxFwdZ);

            bool wasGrabbed = st.activeGrabber != null;
            if (!grabActiveThisFrame)
            {
                if (wasGrabbed && st.prevGrabOffsetLocal.sqrMagnitude > 1e-6f)
                {
                    // Snap-release rebound kick into Stage 1 & 2 velocity for lively tayuntayun release!
                    st.stage1Velocity -= st.prevGrabOffsetLocal * 16f;
                    st.inertiaVelocity -= st.prevGrabOffsetLocal * 10f;
                }
                st.activeGrabber = null;
                targetGrabChest = Vector3.zero;
            }

            st.grabOffsetLocal = Vector3.Lerp(st.grabOffsetLocal, targetGrabChest, 1f - Mathf.Exp(-preset.grabFollowSpeed * dt));
            st.prevGrabOffsetLocal = st.grabOffsetLocal;

            // Feed gentle impulse back into Stage 1 velocity when pushed for smooth, artifact-free rebound
            if (contactPushChest.sqrMagnitude > 1e-7f)
            {
                st.stage1Velocity += contactPushChest * 2.4f;
            }

            // Build grab rotation delta (clamped safely)
            Quaternion grabRotLocal = Quaternion.identity;
            if (st.grabOffsetLocal.sqrMagnitude > 1e-7f)
            {
                float yaw = Mathf.Clamp((st.grabOffsetLocal.x / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * preset.maxGrabPullAngleDeg,
                    -preset.maxGrabPullAngleDeg, preset.maxGrabPullAngleDeg);
                float pitch = Mathf.Clamp((-st.grabOffsetLocal.y / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * preset.maxGrabPullAngleDeg,
                    -preset.maxGrabPullAngleDeg, preset.maxGrabPullAngleDeg);
                grabRotLocal = Quaternion.Euler(pitch, yaw, 0f);
            }

            // 5b. Self-Limb Anti-Penetration (Model's own UpperArm, LowerArm, Hand, UpperLeg — calibrated to marshmallow_PB 053 + 007!)
            //     During active Self-Hand Breast Grab (_selfGrabWeight > 0), suppress hand-collider inward repulsion
            //     so the breasts stay flush against the cupping palms instead of getting pushed inward across the midline!
            float selfLimbGrabAtten = Mathf.Lerp(1.0f, 0.04f, _selfGrabWeight);
            Vector3 selfLimbPushRawChest = Vector3.zero;
            float targetSelfLimbSquish = 0f;
            if (preset.enableSelfLimbCollision && selfLimbColliders != null && selfLimbColliders.Length > 0)
            {
                Vector3 restRootWorld = breast.parent.TransformPoint(st.restLocalPos);
                Vector3 restFwdWorld = breast.parent.TransformDirection(st.restLocalRot * st.localForwardAxis).normalized;
                // Match marshmallow_PB 053 PhysBone collision sphere center (~0.096m forward of root, radius ~0.058m)
                Vector3 probeCenterWorld = restRootWorld + restFwdWorld * (len * 0.58f);
                float probeRadius = Mathf.Max(0.035f, rigTuning.collisionRadius * 0.86f);
                float maxSinglePen = 0f;

                for (int li = 0; li < selfLimbColliders.Length; li++)
                {
                    var limb = selfLimbColliders[li];
                    if (limb.startBone == null || limb.radius <= 1e-4f || limb.pushStrength <= 1e-4f) continue;

                    Vector3 segA, segB;
                    bool isCapsule = limb.endBone != null;
                    if (isCapsule)
                    {
                        Vector3 p0 = limb.startBone.position;
                        Vector3 p1 = limb.endBone.position;
                        segA = Vector3.Lerp(p0, p1, Mathf.Clamp(limb.startFraction, 0f, 0.5f));
                        segB = p1;
                    }
                    else
                    {
                        segA = limb.startBone.TransformPoint(limb.localOffset);
                        segB = segA;
                    }

                    EvaluateLimbProbe(probeCenterWorld, probeRadius, segA, segB, isCapsule, limb.radius, out float pen, out Vector3 dirWorld);
                    if (pen > 1e-4f)
                    {
                        float scaledPen = pen * limb.pushStrength * preset.selfLimbPushGain * selfLimbGrabAtten;
                        if (scaledPen > maxSinglePen) maxSinglePen = scaledPen;
                        Vector3 dirChest = chestBone.InverseTransformDirection(dirWorld);

                        // Envelope resolution: only add the incremental separation not already satisfied along dirChest
                        // (prevents 3x push stacking when collinear UpperArm + LowerArm + Hand touch simultaneously!)
                        float alreadyAlongDir = Vector3.Dot(selfLimbPushRawChest, dirChest);
                        if (scaledPen > alreadyAlongDir)
                        {
                            selfLimbPushRawChest += dirChest * (scaledPen - alreadyAlongDir);
                        }

                        // Compute squish from penetration depth (higher when pressing inward against the ribcage)
                        float inwardDot = Mathf.Clamp01(-Vector3.Dot(dirChest, restFwd));
                        float normPen = Mathf.Clamp01(scaledPen / Mathf.Max(0.035f, rigTuning.collisionRadius * 1.15f));
                        float sq = normPen * (0.55f + 0.55f * inwardDot) * preset.selfLimbSquishGain;
                        if (sq > targetSelfLimbSquish) targetSelfLimbSquish = sq;
                    }
                }

                if (maxSinglePen > 1e-4f)
                {
                    selfLimbPushRawChest = Vector3.ClampMagnitude(selfLimbPushRawChest, maxSinglePen * 1.18f);
                }
            }

            // 5c. Two-Layer Under-Cup Support Lift & Rhythmic Stroke Follow (Best-Practice Control Layer)
            //     Uses the unmodified clip's hand stroke motion (fed Pre-SoftBody -> zero feedback loop!) to:
            //       1. Apply DC upward under-support lift (_selfGrabUnderLiftMeters) carrying the breast cleanly up
            //       2. Track the clip's AC vertical & forward lifting stroke rhythm with inertia jiggle on top
            //       3. Add gentle upward-inward cupping fullness (strictly protected by inter-breast minSeparation)
            //     Post-SoftBody Contact IK then locks the cupped palms flush onto the live breast underside socket!
            Vector3 targetSelfGrabChest = Vector3.zero;
            float selfGrabSquish = 0f;
            if (_selfGrabWeight > 1e-4f && chestBone != null)
            {
                Vector3 palmWorld = isLeft ? _selfGrabLeftPalmWorld : _selfGrabRightPalmWorld;
                Vector3 palmChest = chestBone.InverseTransformPoint(palmWorld);

                if (_cachedTransitionAnimator == null)
                    _cachedTransitionAnimator = GetComponent<Animator>() ?? GetComponentInParent<Animator>();
                bool animatorInTransition = _cachedTransitionAnimator != null && _cachedTransitionAnimator.IsInTransition(0);

                if (_hasPreseededPalmAnchor)
                {
                    st.selfGrabPalmAnchorChest = isLeft ? _preseededPalmAnchorL : _preseededPalmAnchorR;
                    st.hasSelfGrabPalmAnchor = true;
                }
                else if (animatorInTransition)
                {
                    // Never latch the outgoing motion's blended pose during an Animator crossfade!
                    st.selfGrabPalmAnchorChest = palmChest;
                    st.hasSelfGrabPalmAnchor = false;
                }
                else if (!st.hasSelfGrabPalmAnchor)
                {
                    st.selfGrabPalmAnchorChest = palmChest;
                    st.hasSelfGrabPalmAnchor = true;
                }
                else
                {
                    // Slow centering (tau ~ 1.2s) isolates rhythmic stroke motion across clip changes cleanly
                    st.selfGrabPalmAnchorChest = Vector3.Lerp(st.selfGrabPalmAnchorChest, palmChest, 1f - Mathf.Exp(-0.85f * dt));
                }

                float w = _selfGrabWeight;
                float sizeScale = Mathf.Clamp(rigTuning.collisionRadius / 0.068f, 0.85f, 1.32f);
                Vector3 strokeDelta = palmChest - st.selfGrabPalmAnchorChest;

                // 1. DC base upward support lift + AC vertical pumping lift (bounded to keep lower-breast edge strain <= 1.35x!)
                //    When a state explicitly requests higher liftFollowGain (> 0.85, e.g., Seiza_003 shoulder/elbow pump),
                //    keep strokeDelta.y strictly inside the LINEAR zone of wide SoftClamp (|u| <= 0.7 -> pure sine wave,
                //    ZERO square-wave flat-top / turnaround snap!), while keeping all 0.85 states bit-for-bit identical!
                float liftEnvScale = Mathf.Clamp(_selfGrabLiftGain / 0.85f, 1.0f, 2.4f);
                float dcLiftY = _selfGrabUnderLiftMeters * sizeScale * Mathf.Clamp01(_selfGrabPalmAdhesion);
                float acLiftY, totalLiftY;
                float forwardZ, gentleCupInX, strokeLatX;
                if (_lateralArmSqueezeFollowBoost)
                {
                    // High-response 3D arm-to-breast coupling for LateralArmSqueeze (Kneel M6 / Lap M7):
                    // Breasts tightly track forearm vertical pumping, fore-aft rubbing, and inward lateral squeezing!
                    float linAcY = strokeDelta.y * 1.42f;
                    acLiftY = SoftClamp(linAcY, -0.062f * sizeScale, 0.070f * sizeScale);
                    totalLiftY = SoftClamp(dcLiftY + acLiftY, -0.056f * sizeScale, 0.078f * sizeScale) * w;

                    forwardZ = SoftClamp(strokeDelta.z * 0.98f + Mathf.Max(0f, totalLiftY) * 0.18f, -0.020f * sizeScale, 0.026f * sizeScale) * w;

                    float liftNorm01 = Mathf.Clamp01(totalLiftY / Mathf.Max(0.010f, 0.022f * sizeScale));
                    float inwardPressBonus = Mathf.Max(0f, -outSign * strokeDelta.x) * 0.35f;
                    float baseGatherIn = (0.016f + 0.006f * liftNorm01) * sizeScale * _selfGrabSqueezeStrength + inwardPressBonus;
                    gentleCupInX = -outSign * baseGatherIn * w;
                    strokeLatX = SoftClamp(strokeDelta.x * 0.90f, -0.016f * sizeScale, 0.014f * sizeScale) * w;
                    selfGrabSquish = Mathf.Clamp01((0.20f + liftNorm01 * 0.22f + inwardPressBonus * 4.0f) * _selfGrabSqueezeStrength * w);
                }
                else if (liftEnvScale > 1.01f)
                {
                    // Existing Seiza_003 uses liftFollowGain == 1.60 -> extraUp == 0 (bit-for-bit identical!).
                    // Higher liftFollowGain (> 1.60) expands upward (+Y) breast pitch & lift inside wide linear
                    // SoftClamp while keeping rootY translation conservative so skin strain stays <= 1.35x.
                    float extraUp = Mathf.Clamp01((_selfGrabLiftGain - 1.60f) / 0.70f);
                    float gainFactor = 0.70f * Mathf.Clamp(_selfGrabLiftGain / 1.60f, 0.65f, 1.50f);
                    float rawDeltaY = strokeDelta.y;
                    float linAcY = rawDeltaY >= 0f
                        ? rawDeltaY * gainFactor * (1f + 0.35f * extraUp)
                        : rawDeltaY * gainFactor * (1f - 0.10f * extraUp);
                    float acMaxUp = (0.050f + 0.024f * extraUp) * sizeScale;
                    float totMaxUp = (0.058f + 0.028f * extraUp) * sizeScale;
                    acLiftY = SoftClamp(linAcY, -0.050f * sizeScale, acMaxUp);
                    totalLiftY = SoftClamp(dcLiftY + acLiftY, -0.044f * sizeScale, totMaxUp) * w;

                    forwardZ = Mathf.Clamp(strokeDelta.z * 0.35f + Mathf.Max(0f, totalLiftY) * 0.12f, -0.004f, 0.008f) * w;
                    float liftNorm01 = Mathf.Clamp01(totalLiftY / Mathf.Max(0.010f, 0.022f * sizeScale));
                    float extraUpGather = Mathf.Clamp01((_selfGrabLiftGain - 1.60f) / 0.70f);
                    float baseGatherIn = (0.015f + (0.003f + 0.004f * extraUpGather) * liftNorm01) * sizeScale * _selfGrabSqueezeStrength;
                    gentleCupInX = -outSign * baseGatherIn * w;
                    strokeLatX = Mathf.Clamp(strokeDelta.x * 0.20f, -0.003f, 0.003f) * w;
                    selfGrabSquish = Mathf.Clamp01((0.18f + liftNorm01 * 0.18f) * _selfGrabSqueezeStrength * w);
                }
                else
                {
                    acLiftY = Mathf.Clamp(strokeDelta.y * _selfGrabLiftGain, -0.013f * sizeScale, 0.016f * sizeScale);
                    float rawTotalY = Mathf.Clamp(dcLiftY + acLiftY, -0.010f * sizeScale, 0.023f * sizeScale);
                    if (_extSelfGrabBottomTrimFrac > 1e-4f)
                    {
                        float topRef = (0.023f + _extSelfGrabTopBoostMeters) * sizeScale;
                        totalLiftY = (topRef - (1f - _extSelfGrabBottomTrimFrac) * (topRef - rawTotalY)) * w;
                    }
                    else if (_extSelfGrabUpwardExpandFrac > 1e-4f || _extSelfGrabUpwardBottomTrimFrac > 1e-4f)
                    {
                        float botRef = _extSelfGrabUpwardBotRefMeters * sizeScale;
                        float topRef = 0.023f * sizeScale;
                        float yExpanded = botRef + (1f + _extSelfGrabUpwardExpandFrac) * (rawTotalY - botRef);
                        if (_extSelfGrabUpwardBottomTrimFrac > 1e-4f)
                        {
                            float yTop = botRef + (1f + _extSelfGrabUpwardExpandFrac) * (topRef - botRef) + _extSelfGrabUpwardTopCompMeters * sizeScale;
                            yExpanded = yTop - (1f - _extSelfGrabUpwardBottomTrimFrac) * (yTop - yExpanded);
                        }
                        totalLiftY = yExpanded * w;
                    }
                    else
                    {
                        totalLiftY = rawTotalY * w;
                    }

                    forwardZ = Mathf.Clamp(strokeDelta.z * 0.35f + Mathf.Max(0f, totalLiftY) * 0.12f, -0.004f, 0.008f) * w;
                    float liftNorm01 = Mathf.Clamp01(totalLiftY / Mathf.Max(0.010f, 0.022f * sizeScale));
                    float baseGatherIn = (0.015f + 0.003f * liftNorm01) * sizeScale * _selfGrabSqueezeStrength;
                    gentleCupInX = -outSign * baseGatherIn * w;
                    strokeLatX = Mathf.Clamp(strokeDelta.x * 0.20f, -0.003f, 0.003f) * w;
                    selfGrabSquish = Mathf.Clamp01((0.18f + liftNorm01 * 0.18f) * _selfGrabSqueezeStrength * w);
                }

                targetSelfGrabChest = new Vector3(gentleCupInX + strokeLatX, totalLiftY, forwardZ);
            }
            else
            {
                st.hasSelfGrabPalmAnchor = false;
            }

            float selfGrabTrackRate = _lateralArmSqueezeFollowBoost ? 28f : 18f;
            st.smoothedSelfGrabOffset = Vector3.Lerp(st.smoothedSelfGrabOffset, targetSelfGrabChest, 1f - Mathf.Exp(-selfGrabTrackRate * dt));
            Vector3 selfGrabVelDelta = st.smoothedSelfGrabOffset - st.prevSelfGrabOffset;
            float liftEnvOut = Mathf.Clamp(_selfGrabLiftGain / 0.85f, 1.0f, 2.4f);
            if (_selfGrabWeight > 1e-4f && selfGrabVelDelta.sqrMagnitude > 1e-9f)
            {
                // Feed smooth lifting stroke velocity into primary spring so soft tayuntayun jiggle rides naturally on top!
                float extraUpVel = Mathf.Clamp01((_selfGrabLiftGain - 1.60f) / 0.70f);
                float velGain = _lateralArmSqueezeFollowBoost
                    ? 5.4f
                    : (liftEnvOut > 1.01f ? Mathf.Lerp(4.2f, 2.8f, extraUpVel) : 6.5f);
                st.stage1Velocity += selfGrabVelDelta * velGain;
            }
            st.prevSelfGrabOffset = st.smoothedSelfGrabOffset;
            if (selfGrabSquish > targetSelfLimbSquish) targetSelfLimbSquish = selfGrabSquish;

            // Split under-cup lift & cleavage gather cleanly: on expanded-gain states (Seiza_003), use a smaller
            // linear root-Y share (0.28 vs 0.48) + wide SoftClamp so there is ZERO flat-top saturation AND low skin strain!
            // (In Unity left-handed Chest coords: negative X pitch lifts +Z UP; positive Y yaw rotates Left -X inward toward +X!)
            float sizeScaleOut = Mathf.Clamp(rigTuning.collisionRadius / 0.068f, 0.85f, 1.32f);
            Vector3 selfGrabRootChest = st.smoothedSelfGrabOffset * (_lateralArmSqueezeFollowBoost ? 0.56f : 0.48f);
            float highUpKnee = 0.028f * sizeScaleOut;
            float highUpExcessY = (_extSelfGrabUpwardExpandFrac > 0.25f && !_lateralArmSqueezeFollowBoost && liftEnvOut <= 1.01f && st.smoothedSelfGrabOffset.y > highUpKnee)
                ? (st.smoothedSelfGrabOffset.y - highUpKnee)
                : 0f;
            if (_lateralArmSqueezeFollowBoost)
            {
                selfGrabRootChest.y = SoftClamp(st.smoothedSelfGrabOffset.y * 0.46f, -0.0220f * sizeScaleOut, 0.0260f * sizeScaleOut);
            }
            else if (liftEnvOut > 1.01f)
            {
                float extraUpOut = Mathf.Clamp01((_selfGrabLiftGain - 1.60f) / 0.70f);
                float rootMaxUp = (0.0160f + 0.0018f * extraUpOut) * sizeScaleOut;
                selfGrabRootChest.y = SoftClamp(st.smoothedSelfGrabOffset.y * 0.26f, -0.0130f * sizeScaleOut, rootMaxUp);
            }
            else if (highUpExcessY > 1e-6f)
            {
                // Above +28mm*sizeScale, route more of the extra upward lift into smooth upward pitch instead of
                // root-Y translation so lower-breast attachment skin strain stays clean with exact C1 slope continuity.
                selfGrabRootChest.y = highUpKnee * 0.48f + highUpExcessY * 0.22f;
            }
            Quaternion selfGrabRotChest = Quaternion.identity;
            if (st.smoothedSelfGrabOffset.sqrMagnitude > 1e-8f)
            {
                float pitchDeg, yawDeg;
                if (_lateralArmSqueezeFollowBoost)
                {
                    float rawPitchDeg = (-st.smoothedSelfGrabOffset.y / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 1.68f;
                    pitchDeg = SoftClamp(rawPitchDeg, -38f, 28f);
                    float rawYawDeg = (st.smoothedSelfGrabOffset.x / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 1.85f;
                    yawDeg = SoftClamp(rawYawDeg, -22f, 22f);
                }
                else if (liftEnvOut > 1.01f)
                {
                    float extraUpOut = Mathf.Clamp01((_selfGrabLiftGain - 1.60f) / 0.70f);
                    float rawPitchDeg = (-st.smoothedSelfGrabOffset.y / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * (1.15f + 0.20f * extraUpOut);
                    float maxPitchUp = -(28f + 7.5f * extraUpOut);
                    pitchDeg = SoftClamp(rawPitchDeg, maxPitchUp, 24f);
                    yawDeg = Mathf.Clamp(( st.smoothedSelfGrabOffset.x / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 1.25f, -12f, 12f);
                }
                else
                {
                    float maxPitchUp = (_extSelfGrabUpwardExpandFrac > 1e-4f || _extSelfGrabUpwardBottomTrimFrac > 1e-4f) ? -(13f + _extSelfGrabExtraMaxPitchUpDeg) : -13f;
                    float effPitchY = st.smoothedSelfGrabOffset.y + highUpExcessY * (0.26f / 0.95f);
                    pitchDeg = Mathf.Clamp((-effPitchY / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 0.95f, maxPitchUp, 10f);
                    yawDeg = Mathf.Clamp(( st.smoothedSelfGrabOffset.x / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 1.25f, -12f, 12f);
                }
                selfGrabRotChest = Quaternion.Euler(pitchDeg, yawDeg, 0f);
            }

            // Smooth self-limb push (fast attack to prevent clipping, smooth release for natural rebound)
            float selfFollowRate = selfLimbPushRawChest.sqrMagnitude >= st.smoothedSelfLimbPush.sqrMagnitude
                ? preset.selfLimbFollowSpeed
                : preset.selfLimbFollowSpeed * 0.65f;
            st.smoothedSelfLimbPush = Vector3.Lerp(st.smoothedSelfLimbPush, selfLimbPushRawChest, 1f - Mathf.Exp(-selfFollowRate * dt));
            st.currentSelfLimbSquish = Mathf.Lerp(st.currentSelfLimbSquish, Mathf.Clamp01(targetSelfLimbSquish), 1f - Mathf.Exp(-16f * dt));

            // Inject subtle rebound velocity into Stage 1 when a pressing self-limb pulls away cleanly
            Vector3 selfLimbDelta = st.smoothedSelfLimbPush - st.prevSelfLimbPush;
            if (st.prevSelfLimbPush.sqrMagnitude > 1e-5f && selfLimbPushRawChest.sqrMagnitude < st.prevSelfLimbPush.sqrMagnitude * 0.5f)
            {
                st.stage1Velocity += selfLimbDelta * 10f;
            }
            st.prevSelfLimbPush = st.smoothedSelfLimbPush;

            // Split self-limb displacement cleanly without double-counting:
            //   rootShare goes to Buffer_Limit-clamped root slide, (1 - rootShare) goes to arc rotation!
            float rootShare = Mathf.Clamp01(preset.selfLimbRootShare);
            Vector3 selfLimbRootPushChest = st.smoothedSelfLimbPush * rootShare;
            float maxSelfBack = Mathf.Max(0.006f, preset.maxSelfLimbBackwardMeters);
            float maxSelfLat = Mathf.Max(0.006f, preset.maxSelfLimbLateralMeters);
            selfLimbRootPushChest.x = Mathf.Clamp(selfLimbRootPushChest.x, -maxSelfLat, maxSelfLat);
            selfLimbRootPushChest.y = Mathf.Clamp(selfLimbRootPushChest.y, -maxSelfLat, maxSelfLat);
            selfLimbRootPushChest.z = Mathf.Clamp(selfLimbRootPushChest.z, -maxSelfBack, maxSelfLat * 0.7f);

            Quaternion selfLimbRotChest = Quaternion.identity;
            if (st.smoothedSelfLimbPush.sqrMagnitude > 1e-7f)
            {
                Vector3 transversePush = st.smoothedSelfLimbPush - restFwd * Vector3.Dot(st.smoothedSelfLimbPush, restFwd);
                Vector3 rotTipTarget = restFwd * len + transversePush * (1f - rootShare);
                if (rotTipTarget.sqrMagnitude > 1e-6f)
                {
                    selfLimbRotChest = Quaternion.FromToRotation(restFwd, rotTipTarget.normalized);
                    float selfAng = Quaternion.Angle(Quaternion.identity, selfLimbRotChest);
                    if (selfAng > preset.selfLimbMaxAngleDeg)
                    {
                        selfLimbRotChest = Quaternion.RotateTowards(Quaternion.identity, selfLimbRotChest, preset.selfLimbMaxAngleDeg);
                    }
                }
            }

            // Combine rotations and translations
            Vector3 restPosOffset = rigTuning.restLocalPositionOffsetL;
            if (!isLeft) restPosOffset.x = -restPosOffset.x;

            Vector3 extraCradlePosChest = (Mathf.Abs(_extraCradleLiftMeters) > 1e-5f || Mathf.Abs(_extraInwardGatherMeters) > 1e-5f)
                ? new Vector3(-outSign * _extraInwardGatherMeters, _extraCradleLiftMeters, 0f)
                : Vector3.zero;

            // Optional per-side external two-hand hold (lift + gather + subtle world-anchored hold resistance)
            Vector3 extHoldPosChest = Vector3.zero;
            Quaternion extHoldRotChest = Quaternion.identity;
            if (extW > 1e-4f)
            {
                Vector3 extBasePosChest = new Vector3(
                    -outSign * extHold.inwardGatherMeters,
                    extHold.liftMeters,
                    extHold.forwardShiftMeters) * (sizeScaleOut * extW);
                Vector3 extLagRootChest = Vector3.zero;
                float extLagPitchDeg = 0f;
                float extLagYawDeg = 0f;
                if (extHold.worldHoldCompliance > 1e-4f && chestBone != null)
                {
                    Vector3 liveHoldTargetWorld = breast.parent.TransformPoint(st.restLocalPos)
                        + chestBone.TransformDirection(extBasePosChest + restFwd * (len * 0.50f));
                    if (!st.hasExternalHoldWorldAnchor)
                    {
                        st.externalHoldWorldAnchor = liveHoldTargetWorld;
                        st.hasExternalHoldWorldAnchor = true;
                    }
                    else
                    {
                        st.externalHoldWorldAnchor = Vector3.Lerp(st.externalHoldWorldAnchor, liveHoldTargetWorld, 1f - Mathf.Exp(-1.15f * dt));
                    }
                    Vector3 holdLagChest = chestBone.InverseTransformDirection(st.externalHoldWorldAnchor - liveHoldTargetWorld) * (extHold.worldHoldCompliance * extW);
                    extLagRootChest = new Vector3(
                        SoftClamp(holdLagChest.x * 0.45f, -0.005f, 0.005f),
                        SoftClamp(holdLagChest.y * 0.50f, -0.006f, 0.008f),
                        SoftClamp(holdLagChest.z * 0.35f, -0.004f, 0.005f));
                    extLagPitchDeg = SoftClamp((holdLagChest.y / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 0.65f, -6f, 8f);
                    extLagYawDeg = SoftClamp((holdLagChest.x / Mathf.Max(0.05f, len)) * Mathf.Rad2Deg * 0.55f, -6f, 6f);
                }
                else
                {
                    st.hasExternalHoldWorldAnchor = false;
                }
                extHoldPosChest = extBasePosChest + extLagRootChest;
                extHoldRotChest = Quaternion.Euler(
                    -(extHold.pitchUpDeg * extW + extLagPitchDeg),
                    -outSign * (extHold.inwardYawDeg * extW) + extLagYawDeg,
                    0f);
            }
            else
            {
                st.hasExternalHoldWorldAnchor = false;
            }

            Vector3 extFwdSlidePosChest = Mathf.Abs(_extForwardSlideMeters) > 1e-5f ? (Vector3.forward * _extForwardSlideMeters) : Vector3.zero;
            totalPosOffsetChest = restPosOffset + parallelOffsetChest + gravityDeltaChest + contactPushChest + selfLimbRootPushChest + st.grabOffsetLocal + selfGrabRootChest + extraCradlePosChest + extHoldPosChest + extFwdSlidePosChest;
            float supinePosAllowance = supineSmooth * gravWeight * (preset.supineBackwardSinkMeters + preset.supineOutwardSlideMeters);
            float pronePosAllowance = proneSmooth * gravWeight * preset.proneInwardSlideMeters;
            float selfLimbPosAllowance = st.smoothedSelfLimbPush.sqrMagnitude > 1e-7f ? Mathf.Max(maxSelfBack, maxSelfLat) : 0f;
            float latBoostAllow = _lateralArmSqueezeFollowBoost ? 0.014f : 0f;
            float upwardExpandAllow = _extSelfGrabUpwardExpandFrac > 1e-4f ? (0.012f * _extSelfGrabUpwardExpandFrac / 0.25f) : 0f;
            float selfGrabPosAllowance = st.smoothedSelfGrabOffset.sqrMagnitude > 1e-7f ? (0.018f + latBoostAllow + 0.005f * Mathf.Clamp01((_selfGrabLiftGain - 1.60f) / 0.70f) + upwardExpandAllow) : 0f;
            float extRidePosAllowance = (dynamicRideSurface ? (extSupportUpLiftY + extSupportFwdSlide) : 0f) + Mathf.Abs(_extForwardSlideMeters);
            float maxTotalPos = preset.maxTranslationMeters + supinePosAllowance + pronePosAllowance + selfLimbPosAllowance + selfGrabPosAllowance + extRidePosAllowance + Mathf.Abs(_extraCradleLiftMeters) + Mathf.Abs(_extraInwardGatherMeters) + extHoldPosChest.magnitude + (enableGrab ? preset.maxGrabPullMeters : maxLat * 0.5f);
            totalPosOffsetChest = Vector3.ClampMagnitude(totalPosOffsetChest, maxTotalPos);
            // Hard Buffer_Limit guard on backward (-Z) sink during hand/self-limb contact, while allowing smooth supine gravity flattening!
            float maxBackwardZ = Mathf.Max(maxBack * 1.25f, st.smoothedSelfLimbPush.sqrMagnitude > 1e-7f ? maxSelfBack : 0f) + latBoostAllow + supineSmooth * gravWeight * preset.supineBackwardSinkMeters + Mathf.Max(0f, -_extForwardSlideMeters);
            if (totalPosOffsetChest.z < -maxBackwardZ)
            {
                totalPosOffsetChest.z = -maxBackwardZ;
            }

            // Convert contact push into smooth deflection tilt in Chest space (avoids sharp upper-slope crease)
            float contactPitchDeg;
            if (dynamicRideSurface && (extSupportRawPen > 1e-4f || extSupportUpLiftY > 1e-4f))
            {
                // Keep breasts draped softly downward by gravity (+0..+5 deg gentle droop) instead of tilting upward
                // into the chest, so they look heavy, round, and resting naturally on top of the moving waist!
                contactPitchDeg = Mathf.Clamp(extSupportUpLiftY * 180f, 0f, 5.5f);
            }
            else
            {
                contactPitchDeg = Mathf.Clamp(-contactPushChest.y * 210f, -12f, 12f);
            }
            Quaternion contactRotChest = Quaternion.Euler(
                contactPitchDeg,
                Mathf.Clamp(contactPushChest.x * 210f, -12f, 12f),
                0f
            );

            // All delta rotations are consistently expressed in CHEST local space!
            // (In Unity left-handed Chest coords: -X pitch lifts +Z UP; -outSign Y yaw rotates Left(-X) & Right(+X) INWARD toward midline!)
            Quaternion extraCradleRotChest = (Mathf.Abs(_extraCradlePitchDeg) > 1e-3f || _extraInwardYawDeg > 1e-3f)
                ? Quaternion.Euler(-_extraCradlePitchDeg, -outSign * _extraInwardYawDeg, 0f)
                : Quaternion.identity;
            Quaternion extFwdDroopRotChest = Mathf.Abs(_extForwardDroopPitchDeg) > 1e-3f
                ? Quaternion.Euler(_extForwardDroopPitchDeg, 0f, 0f)
                : Quaternion.identity;
            totalRotDeltaLocal = extFwdDroopRotChest * primaryPlusInertiaChest * gravityRotChest * contactRotChest * selfLimbRotChest * selfGrabRotChest * extraCradleRotChest * extHoldRotChest * grabRotLocal;

            // 6. Optional secondary tip flex (disabled for Milltina because Breast_L.001 weights collarbone skin, not tip)
            tipFlexDeltaChest = Quaternion.identity;

            // Smoothly damp contact squish & stretch separately from supine gravity flattening (MPB_L_Scale.anim matched!)
            float supineBlend = supineSmooth * gravWeight;
            float leanStretch = fwdDot * gravWeight * 0.25f;
            float velStretch = Mathf.Clamp01(st.stage1Velocity.magnitude * 0.40f) * 0.22f;
            float motionStretch = Mathf.Clamp01(blendedTipDelta.magnitude / Mathf.Max(0.02f, preset.maxTranslationMeters)) * 0.25f + velStretch + leanStretch;
            float grabStretch = Mathf.Clamp01(st.grabOffsetLocal.magnitude / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * 0.5f;
            float targetContactSquish = Mathf.Clamp01(contactSquish);
            st.currentSquish = Mathf.Lerp(st.currentSquish, targetContactSquish, 1f - Mathf.Exp(-14f * dt));

            finalScale = st.restLocalScale;
            if (preset.enableVolumeSquish)
            {
                // 1. Gentle hand contact squish (strictly capped at maxSquishScale=0.14 for zero upper-slope distortion)
                finalScale = ApplyVolumeSquish(finalScale, st.currentSquish, st.localForwardAxis);

                // 1b. Self-limb compression squish (arm squeeze / forearm cross / self-hand press)
                if (st.currentSelfLimbSquish > 1e-4f)
                {
                    float selfSq = Mathf.Clamp(st.currentSelfLimbSquish * preset.maxSelfLimbSquishScale, 0f, preset.maxSelfLimbSquishScale);
                    float compress = Mathf.Max(0.68f, 1f - selfSq);
                    float expand = 1f + selfSq * preset.volumePreserveRatio;
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, compress, expand);
                }

                // 1c. Optional lateral cleavage-adhesion flattening (ForearmCradleHug only; _extraLateralSqueeze == 0 on all other states):
                //     Gently flattens chest-right lateral width without extra axial stretch so inner cleavage walls adhere flat
                //     along the midline with zero equator/upper-cleavage overlap AND low skin edge strain (<= 1.33x)!
                if (_extraLateralSqueeze > 1e-4f)
                {
                    Vector3 latLocal = Quaternion.Inverse(st.restLocalRot) * (breast.parent == chestBone
                        ? Vector3.right
                        : breast.parent.InverseTransformDirection(chestBone.right));
                    float latScale = Mathf.Max(0.72f, 1f - _extraLateralSqueeze);
                    // When preserveLateralVolume is enabled, expand forward/vertical by 1/sqrt(latScale)
                    // so breast volume stays strictly 1.000x (det == 1.0) while wrapping forward around the plug!
                    float radComp = _extraLateralPreserveVolume
                        ? (1f / Mathf.Sqrt(latScale))
                        : (_extraLateralSqueeze > 0.14f ? (1f + (_extraLateralSqueeze - 0.14f) * 0.55f) : 1.0f);
                    finalScale = ApplyAxisScale(finalScale, latLocal, latScale, radComp);
                }

                // 1d. Optional per-side external two-hand cupping squeeze + volume-preserving fullness (extW == 0 on all existing states)
                if (extW > 1e-4f && (extHold.lateralSqueeze > 1e-4f || extHold.verticalFullness > 1e-4f))
                {
                    Vector3 latLocal = Quaternion.Inverse(st.restLocalRot) * (breast.parent == chestBone
                        ? Vector3.right
                        : breast.parent.InverseTransformDirection(chestBone.right));
                    float latScale = Mathf.Max(0.78f, 1f - extHold.lateralSqueeze * extW);
                    float radScale = 1f + extHold.verticalFullness * extW;
                    finalScale = ApplyAxisScale(finalScale, latLocal, latScale, radScale);
                }

                // 2. Supine gravity flattening + outward radial spread (matched to MPB_L_Scale.anim: axial ~0.76x, radial ~1.20x!)
                if (supineBlend > 1e-4f)
                {
                    float axialFlat = Mathf.Max(0.70f, 1f - supineBlend * preset.supineAxialFlatten);
                    float radialWide = 1f + supineBlend * preset.supineRadialSpread;
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, axialFlat, radialWide);
                }

                // 2b. Prone / face-down gentle lateral narrowing (matched to MPB_L_Scale.anim t=0..0.67: narrower X for clean cleavage gather)
                float proneBlend = proneSmooth * gravWeight;
                if (proneBlend > 1e-4f && preset.proneLateralNarrow > 1e-4f)
                {
                    Vector3 latLocal = Quaternion.Inverse(st.restLocalRot) * (breast.parent == chestBone
                        ? Vector3.right
                        : breast.parent.InverseTransformDirection(chestBone.right));
                    float proneLatScale = Mathf.Max(0.82f, 1f - proneBlend * preset.proneLateralNarrow);
                    finalScale = ApplyAxisScale(finalScale, latLocal, proneLatScale, 1.0f);
                }

                // 3. Motion / forward-lean / grab stretch (+ PlusXL forward waist-drape elongation, suppressed when squished or lying supine)
                float stretchFade = 1f - Mathf.Clamp01(Mathf.Max(Mathf.Max(st.currentSquish, st.currentSelfLimbSquish) * 1.5f, supineBlend));
                float cow100StretchT = (1f - xlRideT) * (1f - cow0RideT);
                float extRideFwdStretch = 0f;
                if (dynamicRideSurface && extSupportRawPen > 1e-4f)
                {
                    if (xlRideT > 1e-3f)
                        extRideFwdStretch = Mathf.Clamp01(extSupportRawPen / 0.11f) * 0.145f * xlRideT;
                    else if (cow100StretchT > 1e-3f)
                        extRideFwdStretch = Mathf.Clamp01(extSupportRawPen / 0.080f) * 0.068f * cow100StretchT;
                }
                float autoStretch = Mathf.Clamp((motionStretch * stretchFade + grabStretch) * preset.maxStretchScale + extRideFwdStretch, 0f, preset.maxStretchScale + extRideFwdStretch);
                if (autoStretch > 1e-4f)
                {
                    float radialShrink = 1f / Mathf.Sqrt(1f + autoStretch * preset.volumePreserveRatio);
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, 1f + autoStretch, radialShrink);
                }
                // Strict mass/volume-preserving forward droop stretch (V = (1 + s) * (1 / sqrt(1 + s))^2 == 1.000)
                float extManualFwdStretch = Mathf.Max(0f, _extForwardStretch);
                if (extManualFwdStretch > 1e-4f)
                {
                    float strictRadialShrink = 1f / Mathf.Sqrt(1f + extManualFwdStretch);
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, 1f + extManualFwdStretch, strictRadialShrink);
                }
            }

            // Compute TRUE rotated breast tip world position (including totalRotDeltaLocal!) so inter-breast anti-clipping
            // accurately prevents Left & Right breasts from crossing the midline and intersecting each other!
            Vector3 rotatedFwdChest = totalRotDeltaLocal * restFwd;
            predictedTipWorld = breast.parent.TransformPoint(st.restLocalPos)
                              + chestBone.TransformDirection(totalPosOffsetChest + rotatedFwdChest * (len * 0.62f));
        }

        private static void EvaluateLimbProbe(
            Vector3 probeWorld,
            float probeRadius,
            Vector3 segA,
            Vector3 segB,
            bool isCapsule,
            float limbRadius,
            out float penetration,
            out Vector3 pushDirWorld)
        {
            Vector3 closest = segA;
            if (isCapsule)
            {
                Vector3 ab = segB - segA;
                float lenSq = ab.sqrMagnitude;
                if (lenSq > 1e-8f)
                {
                    float t = Mathf.Clamp01(Vector3.Dot(probeWorld - segA, ab) / lenSq);
                    closest = segA + ab * t;
                }
            }
            Vector3 diff = probeWorld - closest;
            float dist = diff.magnitude;
            float combined = probeRadius + limbRadius;
            if (dist < combined && dist > 1e-5f)
            {
                penetration = combined - dist;
                pushDirWorld = diff / dist;
            }
            else
            {
                penetration = 0f;
                pushDirWorld = Vector3.zero;
            }
        }

        private Vector3 ApplyVolumeSquish(Vector3 baseScale, float squish01, Vector3 forwardAxisLocal)
        {
            float s = Mathf.Clamp(squish01 * preset.maxSquishScale, 0f, preset.maxSquishScale);
            if (s <= 1e-4f) return baseScale;
            float compress = Mathf.Max(0.6f, 1f - s);
            float expand = 1f + s * preset.volumePreserveRatio;
            return ApplyAxisScale(baseScale, forwardAxisLocal, compress, expand);
        }

        private Vector3 ApplyVolumeSquish(Vector3 baseScale, float squish01)
        {
            return ApplyVolumeSquish(baseScale, squish01, _stateL.initialized ? _stateL.localForwardAxis : Vector3.up);
        }

        private static Vector3 ApplyAxisScale(Vector3 baseScale, Vector3 forwardAxisLocal, float axialScale, float radialScale)
        {
            float ax = Mathf.Abs(forwardAxisLocal.x);
            float ay = Mathf.Abs(forwardAxisLocal.y);
            float az = Mathf.Abs(forwardAxisLocal.z);
            if (ax >= ay && ax >= az)
            {
                return new Vector3(baseScale.x * axialScale, baseScale.y * radialScale, baseScale.z * radialScale);
            }
            if (ay >= ax && ay >= az)
            {
                return new Vector3(baseScale.x * radialScale, baseScale.y * axialScale, baseScale.z * radialScale);
            }
            return new Vector3(baseScale.x * radialScale, baseScale.y * radialScale, baseScale.z * axialScale);
        }

        private void ApplyFinalTransform(
            Transform breast,
            Transform breastTip,
            ref BreastRuntimeState st,
            bool isLeft,
            Vector3 posOffsetChest,
            Quaternion rotDeltaChest,
            Quaternion tipFlexDeltaChest,
            Vector3 scale)
        {
            // Apply strict cone angle clamp (default 35 deg) in Chest space so bone can NEVER invert or clip ribcage.
            // When tight cleavage gather (inward yaw + minSepScale < 1) is active, lift cone ceiling to 54 deg so
            // vertical lifting strokes (+-30 deg pitch) do not shave off inward yaw and pry front cleavage apart!
            float baseLimit = rigTuning.limitAngle > 0f ? rigTuning.limitAngle : preset.defaultLimitAngleDeg;
            bool allowWideCone = _extraMinSepScale < 0.999f || _extraInwardYawDeg > 10f || (isLeft ? _externalHoldL.weight : _externalHoldR.weight) > 0.01f;
            float wideFloor = (_extraMinSepScale < 0.999f && _extraInwardYawDeg > 10f) ? 58f : 40f;
            float maxAngle = Mathf.Clamp(allowWideCone ? Mathf.Max(baseLimit, wideFloor) : baseLimit, 5f, 62f);
            float angle = Quaternion.Angle(Quaternion.identity, rotDeltaChest);
            if (angle > maxAngle)
            {
                rotDeltaChest = Quaternion.RotateTowards(Quaternion.identity, rotDeltaChest, maxAngle);
            }

            // Convert Chest-space offset into breast parent space
            Vector3 offsetInParent = breast.parent == chestBone
                ? posOffsetChest
                : breast.parent.InverseTransformDirection(chestBone.TransformDirection(posOffsetChest));

            breast.localPosition = st.restLocalPos + offsetInParent;

            // Left-multiply Chest-space delta rotation onto st.restLocalRot so rotation occurs cleanly
            // around Chest's axes regardless of Blender/Maya bone roll orientation!
            if (breast.parent == chestBone)
            {
                breast.localRotation = rotDeltaChest * st.restLocalRot;
            }
            else
            {
                Quaternion parentToChest = Quaternion.Inverse(chestBone.rotation) * breast.parent.rotation;
                Quaternion rotDeltaParent = Quaternion.Inverse(parentToChest) * rotDeltaChest * parentToChest;
                breast.localRotation = rotDeltaParent * st.restLocalRot;
            }

            // Clamp dynamic squish/stretch RELATIVE to st.restLocalScale so bone-scaled body variants
            // (e.g., PlusXL 1.40/1.20/1.40) keep their exact rest proportions during physics!
            float maxScaleMul = 1.16f + Mathf.Max(0f, _extForwardStretch);
            float minScaleMul = _extForwardStretch > 1e-4f ? 0.72f : 0.80f;
            breast.localScale = new Vector3(
                Mathf.Clamp(scale.x, st.restLocalScale.x * minScaleMul, st.restLocalScale.x * maxScaleMul),
                Mathf.Clamp(scale.y, st.restLocalScale.y * minScaleMul, st.restLocalScale.y * maxScaleMul),
                Mathf.Clamp(scale.z, st.restLocalScale.z * minScaleMul, st.restLocalScale.z * maxScaleMul)
            );

            // Keep child bone scale strictly uniform (1,1,1) so Breast_L and Breast_L.001 share one continuous
            // curve across the mid-to-tip weight boundary without introducing rotated-axis shear!
            if (breastTip != null && breastTip.parent == breast)
            {
                breastTip.localScale = Vector3.one;
            }

            // Apply secondary delayed tip flex onto child tip bone (Breast_L.001 / Breast_R.001)
            if (breastTip != null && preset.enableTipSecondaryFlex)
            {
                Quaternion breastToChest = Quaternion.Inverse(chestBone.rotation) * breast.rotation;
                Quaternion tipDeltaInBreast = Quaternion.Inverse(breastToChest) * tipFlexDeltaChest * breastToChest;
                breastTip.localRotation = tipDeltaInBreast * st.restTipLocalRot;
            }
        }

        private static float SoftClamp(float x, float minVal, float maxVal)
        {
            float mid = 0.5f * (minVal + maxVal);
            float half = Mathf.Max(1e-5f, 0.5f * (maxVal - minVal));
            float u = (x - mid) / half;
            float e2 = Mathf.Exp(Mathf.Clamp(2f * u, -20f, 20f));
            float th = (e2 - 1f) / (e2 + 1f);
            return mid + half * th;
        }

        private void EnforceFloorPlane(Transform breast, float radius)
        {
            float minWorldY = preset.floorY + preset.floorMargin + radius * 0.5f;
            Vector3 worldPos = breast.position;
            if (worldPos.y < minWorldY)
            {
                worldPos.y = minWorldY;
                breast.position = worldPos;
            }
        }
    }
}
