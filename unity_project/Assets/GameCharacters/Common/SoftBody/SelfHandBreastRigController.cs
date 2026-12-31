using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    public enum HandContactMode
    {
        /// <summary>
        /// Industry best-practice Retarget-then-Constrain: locks the cupped palms flush onto
        /// calibrated live breast-surface sockets (front-outer underside) AFTER SoftBody physics,
        /// with palm surface-normal alignment AND preserved wrist/shoulder angle fine-tuning knobs.
        /// </summary>
        BreastSurfaceSocketIK = 0,

        /// <summary>
        /// Open-loop Chest-space offset + wrist/shoulder angle adjustment mode (retained for
        /// non-breast motions or manual offset/angle tweaking in future workflows).
        /// </summary>
        OpenLoopOffsetAndAngles = 1,

        /// <summary>
        /// Forearm-cradle / arm-hug breast contact mode (e.g. crossed-arms paizuri): preserves the
        /// clip's natural crossed-forearm / clasped-hand silhouette while automatically adapting
        /// forearm-to-breast clearance across all 3 body variants (Cow0 / Cow100 / PlusXL) and
        /// driving forearm-contour GPZ indentation + flesh bulge ("肉盛り").
        /// </summary>
        ForearmCradleHug = 2,

        /// <summary>
        /// Lateral arm-squeeze breast contact mode (e.g. "hasami" two-arm side press): preserves
        /// the clip's natural uncrossed side-arm / hand / finger silhouette while fitting both
        /// elbows &amp; forearms flush against the live outer breast flanks across all 3 body variants
        /// and driving inward lateral GPZ_Squish flesh bulge with zero hand-on-breast contact.
        /// </summary>
        LateralArmSqueeze = 3
    }

    /// <summary>
    /// Reusable runtime controller implementing Best-Practice Two-Layer Soft-Body Lifting +
    /// Closed-Loop Breast-Surface Hand Contact IK across all body variants (Cow0 / Cow100 / PlusXL)
    /// and future characters/motions (Kneel, Seiza, VMD, etc.):
    ///
    ///   Pass 1 (Pre-SoftBody, Order 11500):
    ///     Reads the unmodified Animator clip hand stroke and feeds DC+AC under-cup lift intent
    ///     into SoftBodyBreastController (zero feedback loop!).
    ///
    ///   Pass 2 (Order 12000):
    ///     SoftBodyBreastController resolves gravity under-support, DC+AC upward lift, inertia jiggle,
    ///     squish, and strict inter-breast anti-clipping.
    ///
    ///   Pass 3 (Post-SoftBody callback):
    ///     StepPostSoftBodyContactIK() computes the exact LIVE breast front-outer underside contact
    ///     point & outward surface normal (calibrated directly from the character's SkinnedMeshRenderer),
    ///     aligns the inner palm normal flush to the breast underside, applies optional wrist & shoulder
    ///     angle overrides, and solves pole-controlled Two-Bone Arm IK with 0-frame lag!
    /// </summary>
    [DefaultExecutionOrder(11500)]
    public class SelfHandBreastRigController : MonoBehaviour
    {
        [Header("References")]
        public Animator animator;
        public SoftBodyBreastController softBody;
        [Tooltip("Optional body SkinnedMeshRenderer used to auto-calibrate exact breast skin contact sockets per body variant.")]
        public SkinnedMeshRenderer bodySkinnedMesh;

        [Header("Contact Architecture Mode")]
        public HandContactMode contactMode = HandContactMode.BreastSurfaceSocketIK;

        [Header("Front-Outer Underside Contact Socket (Normalized Breast Coordinates)")]
        [Tooltip("Outward azimuth angle (deg) from front breast apex toward outer side (+54..64 = wider front-outer underside).")]
        [Range(10f, 85f)] public float socketAzimuthOutDeg = 58.0f;
        [Tooltip("Elevation angle (deg) from breast equator (-45..-25 = underside for scooping/lifting from below!).")]
        [Range(-70f, 20f)] public float socketElevationDeg = -32.0f;
        [Tooltip("Desired skin-to-skin clearance along breast outward normal (-0.0065m nests palm softly so GPZ_Squish stops flush at 0mm with bulge!).")]
        [Range(-0.012f, 0.020f)] public float contactSkinClearanceMeters = -0.0065f;
        [Tooltip("Fractional position along Wrist->MiddleProximal used as the palm cup contact center (0.45..0.60).")]
        [Range(0.20f, 0.80f)] public float palmContactFraction = 0.50f;
        [Tooltip("Half-thickness from palm bone center to inner palm skin surface (meters, ~0.009m on Milltina).")]
        [Range(0.004f, 0.018f)] public float palmSkinThicknessMeters = 0.009f;
        [Tooltip("Desired finger direction blend in Chest space (inward, upward, forward) projected onto breast tangent plane.")]
        public Vector3 fingerTangentHintChestL = new Vector3(0.42f, 0.36f, 0.83f);

        [Header("Wrist & Shoulder Angle Adjustments (Preserved for Future Motion Tuning)")]
        [Tooltip("Wrist dorsiflexion / pitch around hand radial axis (deg). Positive tilts fingertips slightly away from convex breast dome.")]
        [Range(-35f, 45f)] public float wristDorsiflexOffsetDeg = 0.0f;
        [Tooltip("In-plane wrist yaw around palm normal (deg). Rotates fingertips toward cleavage (+) or outward (-).")]
        [Range(-45f, 45f)] public float wristYawOffsetDeg = 0.0f;
        [Tooltip("Wrist supination/pronation roll around finger axis (deg). Positive rolls palm more upward under the breast.")]
        [Range(-45f, 45f)] public float wristRollOffsetDeg = 0.0f;
        [Tooltip("Shoulder/elbow pole roll offset around Shoulder->Wrist axis (deg). Positive flares elbows outward/downward.")]
        [Range(-60f, 60f)] public float shoulderElbowPoleOffsetDeg = 0.0f;
        [Tooltip("Subtle collarbone/shoulder follow gain (0..0.4) to keep shoulders relaxed on large/forward lifts.")]
        [Range(0f, 0.4f)] public float shoulderLiftFollowGain = 0.12f;
        [Tooltip("Optional gentle finger cup curl adjustment (deg) applied across Proximal/Intermediate/Distal joints.")]
        [Range(-25f, 45f)] public float fingerCupCurlDeg = 22.0f;
        [Tooltip("Closed-loop thumb surface conformance: keeps Thumb Proximal/Intermediate/Distal resting flush along the outer-upper breast curve with zero burial!")]
        public bool enableThumbSurfaceConform = true;
        [Tooltip("Desired bone-center clearance from breast skin for thumb bones (~0.006m = thumb half-thickness -> 0mm flush skin contact!).")]
        [Range(0.002f, 0.016f)] public float thumbSkinClearanceMeters = 0.0060f;
        [Tooltip("Natural thumb opening angle (deg) away from index/finger direction along the breast surface (20..30 = relaxed natural open, not sticking up!).")]
        [Range(8f, 50f)] public float thumbNaturalSpreadDeg = 24.0f;

        [Header("Forearm Cradle Hug Mode (Folded-Arms Elbow-Grip Paizuri, 3-Variant Auto-Fit)")]
        [Tooltip("Milltina forearm skin radius (meters, ~0.024m).")]
        [Range(0.015f, 0.045f)] public float forearmRadiusMeters = 0.024f;
        [Tooltip("Desired soft indentation depth of the breast underside resting on the folded forearms (meters, 5..8mm -> strictly < SquishMax for zero crater artifacts!).")]
        [Range(0.002f, 0.010f)] public float forearmIndentDepthMeters = 0.0065f;
        [Tooltip("Outward azimuth angle (deg) on breast dome for fallback cradle calibration.")]
        [Range(15f, 75f)] public float forearmCradleAzimuthOutDeg = 42.0f;
        [Tooltip("Elevation angle (deg) on breast dome for fallback cradle calibration.")]
        [Range(-70f, 0f)] public float forearmCradleElevationDeg = -44.0f;
        [Tooltip("Optional extra finger curl adjustment (deg) when gripping opposite elbows (0 = cleanly reuses original clip's natural curled fingers!).")]
        [Range(0f, 45f)] public float elbowGripFingerCurlDeg = 0.0f;

        [Header("Open-Loop Fallback / Legacy Offset Calibration (Used only in OpenLoopOffsetAndAngles mode)")]
        public float referenceBreastRadius = 0.060f;
        public float referenceSpringLength = 0.151f;
        [Range(-0.02f, 0.04f)] public float baseLateralClearanceMeters = 0.0085f;
        [Range(0f, 3.0f)] public float lateralExpandGain = 0.72f;
        [Range(0f, 0.12f)] public float boneScaleLateralMeters = 0.052f;
        [Range(0f, 2.5f)] public float lateralShrinkGain = 0.50f;
        [Range(-0.03f, 0.03f)] public float baseForwardOffsetMeters = 0.002f;
        [Range(0f, 2.5f)] public float forwardLengthGain = 0.95f;
        [Range(0f, 1.2f)] public float droopVerticalGain = 0.25f;
        [Range(-25f, 45f)] public float baseWristDorsiflexDeg = 9.0f;
        [Range(0f, 15f)] public float wristDorsiflexPerCmRadius = 1.2f;
        [Range(0f, 10f)] public float wristDomeWrapPerCmLength = 1.0f;
        [Range(0.01f, 0.12f)] public float maxHandFitOffsetMeters = 0.095f;

        [Header("Active State Targets (Set by SelfHandBreastStateBehaviour or Inspector)")]
        [Range(0f, 1f)] public float targetBodyFitWeight = 0f;
        [Range(0f, 1f)] public float targetSelfGrabWeight = 0f;
        [Range(0f, 1.5f)] public float targetSqueezeStrength = 0.75f;
        [Range(0f, 1.8f)] public float targetLiftFollowGain = 1.05f;
        [Range(0f, 1.5f)] public float targetPalmAdhesion = 1.0f;
        [Range(0f, 0.045f)] public float targetUnderLiftMeters = 0.016f;
        [Range(1f, 30f)] public float weightBlendSpeed = 10f;

        // Runtime smoothed weights & diagnostics
        public float CurrentBodyFitWeight { get; private set; }
        public float CurrentSelfGrabWeight { get; private set; }
        public float CurrentSqueezeStrength { get; private set; }
        public float CurrentLiftFollowGain { get; private set; }
        public float CurrentPalmAdhesion { get; private set; }
        public float CurrentUnderLiftMeters { get; private set; }
        public CleavageSocketMode ActiveCleavageSocketMode { get; private set; } = CleavageSocketMode.None;
        public Vector3 LastAppliedOffsetChestL { get; private set; }
        public Vector3 LastAppliedOffsetChestR { get; private set; }
        public float LastAppliedWristDorsiflexDeg { get; private set; }
        public Vector3 LastLiveContactWorldL { get; private set; }
        public Vector3 LastLiveNormalWorldL { get; private set; }
        public Vector3 LastPalmNormalWorldL { get; private set; }
        public Vector3 LastForearmContactWorldL { get; private set; }
        public Vector3 LastForearmPressNormalWorldL { get; private set; }
        public Vector3 LastForearmContactWorldR { get; private set; }
        public Vector3 LastForearmPressNormalWorldR { get; private set; }
        public Vector3 LastBreastMoundCenterWorldL { get; private set; }
        public Vector3 LastBreastMoundCenterWorldR { get; private set; }
        public Vector3 LastBreastBottomWorldL { get; private set; }
        public Vector3 LastBreastBottomWorldR { get; private set; }
        public float LastForearmClearanceMmL { get; private set; }
        public float LastForearmClearanceMmR { get; private set; }
        public float LastRightHandToLeftElbowCm { get; private set; }
        public float LastLeftHandToRightElbowCm { get; private set; }
        public float LastForearmSeparationCm { get; private set; }
        public string LastLeftHandSolvedAnglesDiag { get; private set; } = "";
        public string LastLeftHandGuardAuditDiag { get; private set; } = "";
        public string LastRightHandFingerDiag { get; private set; } = "";
        public HandContactMode ActiveContactMode => _hasContactModeOverride ? _ovrContactMode : contactMode;
        public bool IsSocketCalibrated => _socketCalibrated;

        // Optional per-state wrist/shoulder angle & contact mode overrides (set by SelfHandBreastStateBehaviour)
        private bool _hasContactModeOverride;
        private HandContactMode _ovrContactMode = HandContactMode.BreastSurfaceSocketIK;
        private bool _hasJointAngleOverrides;
        private float _ovrWristDorsiflexDeg;
        private float _ovrWristYawDeg;
        private float _ovrWristRollDeg;
        private float _ovrShoulderPoleDeg;

        // Cached Humanoid transforms
        private Transform _chest;
        private Transform _lShoulder, _lUpperArm, _lLowerArm, _lHand, _lIdxProx, _lMidProx, _lLitProx;
        private Transform _rShoulder, _rUpperArm, _rLowerArm, _rHand, _rIdxProx, _rMidProx, _rLitProx;
        private Transform _lThumbProx, _lThumbInter, _lThumbDist;
        private Transform _rThumbProx, _rThumbInter, _rThumbDist;
        private Transform[] _lFingerJoints;
        private Transform[] _rFingerJoints;
        private bool _bonesCached;

        // Calibrated local anatomical palm & twist-free thumb frames (computed once from Humanoid hand hierarchy)
        private bool _palmFrameCached;
        private Vector3 _lFingerLocal, _lRadialLocal, _lPalmInnerLocal, _lPalmSkinLocal;
        private Vector3 _rFingerLocal, _rRadialLocal, _rPalmInnerLocal, _rPalmSkinLocal;
        private Vector3 _lThumbProxInHand, _rThumbProxInHand;
        private float _lThumbLenPI, _lThumbLenID, _rThumbLenPI, _rThumbLenID;
        private Vector3 _lThProxAxisL, _lThProxPadL, _lThInterAxisL, _lThInterPadL, _lThDistAxisL, _lThDistPadL;
        private Vector3 _rThProxAxisL, _rThProxPadL, _rThInterAxisL, _rThInterPadL, _rThDistAxisL, _rThDistPadL;
        private Quaternion _lThProxBindLocalRot = Quaternion.identity, _lThInterBindLocalRot = Quaternion.identity, _lThDistBindLocalRot = Quaternion.identity;
        private Quaternion _rThProxBindLocalRot = Quaternion.identity, _rThInterBindLocalRot = Quaternion.identity, _rThDistBindLocalRot = Quaternion.identity;
        private Vector3[] _lFingerDistalAxisL;
        private Vector3[] _rFingerDistalAxisL;
        private Quaternion[] _lFingerBindLocalRot;
        private Quaternion[] _rFingerBindLocalRot;
        private Vector3[] _lFingerFlexAxisInHand;
        private Vector3[] _rFingerFlexAxisInHand;
        private Vector3 _lIdxProxInHand, _lMidProxInHand, _lLitProxInHand;
        private Vector3 _rIdxProxInHand, _rMidProxInHand, _rLitProxInHand;

        // Calibrated breast surface contact sockets & exact mesh-projected thumb targets (in breastLeft / breastRight local space!)
        private bool _socketCalibrated;
        private Vector3 _socketPosLocalL, _socketNormalLocalL;
        private Vector3 _socketPosLocalR, _socketNormalLocalR;
        private Vector3 _cradlePosLocalL, _cradleNormalLocalL;
        private Vector3 _cradlePosLocalR, _cradleNormalLocalR;
        private Vector3 _underShelfLocalL, _underShelfLocalR;
        private Vector3 _outerWallLocalL, _outerWallLocalR;
        private Vector3 _moundCenterLocalL, _moundCenterLocalR;
        private bool _hasRestBreastChestCache;
        private Vector3 _restOuterWallChestL, _restOuterWallChestR;
        private Vector3 _restMoundCenterChestL, _restMoundCenterChestR;
        private float _moundRadiusL = 0.065f, _moundRadiusR = 0.065f;
        private bool _hasThumbTargetsL, _hasThumbTargetsR;
        private Vector3 _thInterPosLocalL, _thInterNrmLocalL, _thDistPosLocalL, _thDistNrmLocalL, _thTipPosLocalL, _thTipNrmLocalL;
        private Vector3 _thInterPosLocalR, _thInterNrmLocalR, _thDistPosLocalR, _thDistNrmLocalR, _thTipPosLocalR, _thTipNrmLocalR;
        private Vector3[] _surfPtsLocalL, _surfNrmsLocalL;
        private Vector3[] _surfPtsLocalR, _surfNrmsLocalR;
        private Vector3[] _thumbSurfPtsLocalL, _thumbSurfNrmsLocalL, _thumbSurfPtsTorsoL, _thumbSurfNrmsTorsoL;
        private float[] _thumbSurfBreastWtsL;
        private Vector3[] _thumbSurfPtsLocalR, _thumbSurfNrmsLocalR, _thumbSurfPtsTorsoR, _thumbSurfNrmsTorsoR;
        private float[] _thumbSurfBreastWtsR;
        // Cached exact 2-bone LBS arm surfaces (UpperArm + LowerArm) for millimeter-accurate non-penetrating elbow grip
        private Vector3[] _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower;
        private float[] _lArmWUpper;
        private Vector3[] _rArmPtsUpper, _rArmNrmsUpper, _rArmPtsLower, _rArmNrmsLower;
        private float[] _rArmWUpper;
        // Cached exact Left & Right Hand / Finger / Thumb local skin vertices (03-5 supine-partner elbow-hug & front-stop solver)
        private Vector3[] _lHandAllLocalPts, _lHandPalmFaceLocalPts, _rHandAllLocalPts;
        private Vector3[][] _lFingerVertsLocal;
        private Vector3[][] _lThumbVertsLocal;
        private Vector3[][] _rFingerVertsLocal;
        private Vector3[][] _rThumbVertsLocal;

        private bool _liveFingerConformEnabled;
        private float _liveFingerTargetClearM = 0.0015f;
        private float _liveFingerWristFlexDeg = -8.0f;
        private bool _liveFingerHugThumbBase;
        private float _lastStepDt = 1f / 30f;
        private bool _hasSmoothPalmFitL, _hasSmoothPalmFitR;
        private float _smoothRollL, _smoothPitchL, _smoothPushL;
        private float _smoothRollR, _smoothPitchR, _smoothPushR;

        /// <summary>
        /// Enables closed-loop live 4-finger + full-palm breast surface conformance (adapting automatically to
        /// volume-preserving forward breast stretch). Disabled by default -> bit-identical for all existing states.
        /// </summary>
        public void SetLiveFingerBreastConform(bool enabled, float targetClearanceMeters = 0.0015f, float extraWristFlexDeg = -8.0f, bool hugThumbBase = false)
        {
            _liveFingerConformEnabled = enabled;
            _liveFingerTargetClearM = Mathf.Clamp(targetClearanceMeters, -0.003f, 0.015f);
            _liveFingerWristFlexDeg = Mathf.Clamp(extraWristFlexDeg, -30f, 15f);
            _liveFingerHugThumbBase = enabled && hugThumbBase;
        }

        public void ClearLiveFingerBreastConform()
        {
            _liveFingerConformEnabled = false;
            _liveFingerTargetClearM = 0.0015f;
            _liveFingerWristFlexDeg = -8.0f;
            _liveFingerHugThumbBase = false;
            _hasSmoothPalmFitL = false;
            _hasSmoothPalmFitR = false;
        }

        // Exact CPU mirror of GPZOpenXRContactBridge external horizontal underside squish plane (custom_insert.hlsl GPZ_SquishPush)
        // so live hand palm/ulnar-edge/finger/thumb IK tracks the ACTUAL GPU-bulged breast surface with 0mm penetration!
        private bool _extUndersideSquishEnabled;
        private float _extUndersidePlaneY = 0.20f;
        private float _extUndersideStrength = 1.0f;
        private float _extUndersideSquishMaxM = 0.068f;
        private float _extUndersideFalloffM = 0.012f;
        private float _extUndersideSpreadBulge = 0.38f;
        private float _extUndersidePlateRadM = 0.24f;
        private bool _extUndersideOverrideHands;

        private bool _extHeightMapMirrorEnabled;
        private PartnerHeightMapAsset _extHeightMapAsset;
        private Matrix4x4 _extHeightMapW2L = Matrix4x4.identity;
        private Matrix4x4 _extHeightMapL2W = Matrix4x4.identity;
        private int _extHeightMapFrame0;
        private int _extHeightMapFrame1;
        private float _extHeightMapFrameFrac;
        private float _extHeightMapSoftM = 0.002f;
        private float _extHeightMapMaxSpreadM = 0.012f;
        private float _extHeightMapSpreadGain = 0.28f;
        private float _extHeightMapNormalBlend = 0.65f;

        // Exact CPU mirror of Scene 0 8-capsule GPZ_BodyContourSquish so live palm/finger/thumb conform tracks
        // the TRUE GPU-squished breast surface cleanly (default disabled -> 100% bit-identical everywhere else).
        private bool _extBodyContourMirrorEnabled;
        private int _extBodyCapCount;
        private readonly Vector4[] _extBodyCapA = new Vector4[8];
        private readonly Vector4[] _extBodyCapB = new Vector4[8];
        private float _extBodyCapSoftM = 0.006f;
        private float _extBodyCapSmoothK = 0.026f;
        private float _extBodyCapMaxSpreadM = 0.012f;
        private float _extBodyCapSpreadGain = 0.28f;

        public void SetExternalUndersideSquishMirror(
            bool enabled,
            float planeY = 0.20f,
            float strength = 1.0f,
            float squishMaxMeters = 0.068f,
            float falloffMeters = 0.012f,
            float spreadBulge = 0.38f,
            float plateRadiusMeters = 0.24f,
            bool overrideHandSquish = true)
        {
            _extUndersideSquishEnabled = enabled;
            if (enabled)
            {
                _extHeightMapMirrorEnabled = false;
                _extHeightMapAsset = null;
            }
            _extUndersidePlaneY = planeY;
            _extUndersideStrength = Mathf.Clamp01(strength);
            _extUndersideSquishMaxM = Mathf.Clamp(squishMaxMeters, 0.010f, 0.080f);
            _extUndersideFalloffM = Mathf.Clamp(falloffMeters, 0.004f, 0.035f);
            _extUndersideSpreadBulge = Mathf.Clamp01(spreadBulge);
            _extUndersidePlateRadM = Mathf.Clamp(plateRadiusMeters, 0.08f, 0.35f);
            _extUndersideOverrideHands = enabled && overrideHandSquish;
        }

        public void SetExternalHeightMapMirror(
            PartnerHeightMapAsset asset,
            Matrix4x4 worldToLocal,
            Matrix4x4 localToWorld,
            int frame0 = 0,
            int frame1 = 0,
            float frameFrac = 0f,
            float softnessMeters = 0.002f,
            float maxSpreadMeters = 0.012f,
            float spreadGain = 0.28f,
            float normalBlend = 0.65f)
        {
            bool valid = asset != null && asset.IsValid;
            _extHeightMapMirrorEnabled = valid;
            _extHeightMapAsset = valid ? asset : null;
            if (valid)
            {
                _extUndersideSquishEnabled = false;
                _extUndersideOverrideHands = false;
            }
            _extHeightMapW2L = worldToLocal;
            _extHeightMapL2W = localToWorld;
            _extHeightMapFrame0 = frame0;
            _extHeightMapFrame1 = frame1;
            _extHeightMapFrameFrac = Mathf.Clamp01(frameFrac);
            _extHeightMapSoftM = Mathf.Clamp(softnessMeters, 0.001f, 0.020f);
            _extHeightMapMaxSpreadM = Mathf.Clamp(maxSpreadMeters, 0.0f, 0.025f);
            _extHeightMapSpreadGain = Mathf.Clamp(spreadGain, 0.0f, 0.60f);
            _extHeightMapNormalBlend = Mathf.Clamp01(normalBlend);
        }

        public void ClearExternalHeightMapMirror()
        {
            _extHeightMapMirrorEnabled = false;
            _extHeightMapAsset = null;
            ClearLapScopedClippingGuards();
        }

        public void SetExternalBodyContourMirror(
            Vector4[] capA,
            Vector4[] capB,
            int count,
            float softnessMeters = 0.006f,
            float smoothK = 0.026f,
            float maxSpreadMeters = 0.012f,
            float spreadGain = 0.28f)
        {
            int n = (capA != null && capB != null) ? Mathf.Clamp(count, 0, 8) : 0;
            _extBodyCapCount = n;
            _extBodyContourMirrorEnabled = n > 0;
            for (int i = 0; i < 8; i++)
            {
                _extBodyCapA[i] = i < n ? capA[i] : Vector4.zero;
                _extBodyCapB[i] = i < n ? capB[i] : Vector4.zero;
            }
            _extBodyCapSoftM = Mathf.Clamp(softnessMeters, 0.002f, 0.025f);
            _extBodyCapSmoothK = Mathf.Clamp(smoothK, 0.005f, 0.080f);
            _extBodyCapMaxSpreadM = Mathf.Clamp(maxSpreadMeters, 0f, 0.025f);
            _extBodyCapSpreadGain = Mathf.Clamp(spreadGain, 0f, 0.60f);
        }

        public void ClearExternalBodyContourMirror()
        {
            _extBodyContourMirrorEnabled = false;
            _extBodyCapCount = 0;
        }

        // Strictly scoped stateless adjustments set ONLY by SeizaSupinePartnerController:
        //   - _lapHandSocketLiftM: PlusXL M3/M5 ONLY (static breast-local socket lift along _surfPtsLocal -> 0.000mm jitter!)
        //   - _lapM7ElbowAbdomenGuardActive: Cow100/Cow0 M7 ONLY (constant armpit opening + forearm angle; zero range/sync change)
        //   - _lapM7PlusXLArmBreastGuardActive: PlusXL M7 ONLY (constant outward flank offset matching Cow100/Cow0 press depth)
        private float _lapHandSocketLiftM;
        private float _lapHandSocketOutM;
        private float _lapHandSocketBackM;
        private bool _lapM7ElbowAbdomenGuardActive;
        private bool _lapM7PlusXLArmBreastGuardActive;

        // Cached static lifted/shifted breast-local socket (recomputed O(1) only when offset or socket calibration changes)
        private float _cachedLiftValL = float.NaN, _cachedLiftValR = float.NaN;
        private float _cachedOutValL = float.NaN, _cachedOutValR = float.NaN;
        private float _cachedBackValL = float.NaN, _cachedBackValR = float.NaN;
        private Vector3 _cachedLiftBaseL, _cachedLiftBaseR;
        private Vector3 _cachedLiftPosL, _cachedLiftNrmL, _cachedLiftPosR, _cachedLiftNrmR;

        public void SetLapScopedClippingGuards(float handSocketLiftMeters, bool m7ElbowAbdomenGuard, bool m7PlusXLArmBreastGuard, float handSocketOutwardMeters = 0f, float handSocketBackMeters = 0f)
        {
            _lapHandSocketLiftM = Mathf.Clamp(handSocketLiftMeters, -0.04f, 0.08f);
            _lapHandSocketOutM = Mathf.Clamp(handSocketOutwardMeters, -0.03f, 0.06f);
            _lapHandSocketBackM = Mathf.Clamp(handSocketBackMeters, -0.04f, 0.09f);
            _lapM7ElbowAbdomenGuardActive = m7ElbowAbdomenGuard;
            _lapM7PlusXLArmBreastGuardActive = m7PlusXLArmBreastGuard;
        }

        public void ClearLapScopedClippingGuards()
        {
            _lapHandSocketLiftM = 0f;
            _lapHandSocketOutM = 0f;
            _lapHandSocketBackM = 0f;
            _lapM7ElbowAbdomenGuardActive = false;
            _lapM7PlusXLArmBreastGuardActive = false;
        }

        public void ClearExternalUndersideSquishMirror()
        {
            _extUndersideSquishEnabled = false;
            _extUndersideOverrideHands = false;
        }

        private bool _forearmCradleSupinePartnerMode;
        private float _forearmCradleMinYWorld = -1f;
        private float _forearmCradleExtraLiftM;
        private float _forearmCradlePumpLiftM;
        private float _forearmCradlePumpPhase01;
        private float _forearmCradlePressInM;
        private float _forearmCradleBaseMinChestY = -999f;
        // PlayMode clasp pose cache for ApplyFoldedArmsUnderBreastIK (prebaked per body variant -> 0.00ms first-entry hitch!)
        [Serializable]
        public struct ForearmCradlePlaySolution
        {
            public int variantKey;
            public float bestDY, bestDZ, bestSup, bestUlnar, bestFlex;
            public Quaternion[] lFingers, rFingers, lThumb, rThumb;
        }
        [SerializeField, HideInInspector]
        private ForearmCradlePlaySolution[] prebakedForearmCradleSolutions = Array.Empty<ForearmCradlePlaySolution>();
        private readonly Dictionary<int, ForearmCradlePlaySolution> _fcPlayVariantCache = new Dictionary<int, ForearmCradlePlaySolution>(4);
        private bool _hasLastSolvedFcSolution;
        private ForearmCradlePlaySolution _lastSolvedFcSolution;
        private int _fcSettledFrames;
        [System.NonSerialized] public bool forcePlayModeCacheForTest;
        public int PrebakedForearmCradleCount => prebakedForearmCradleSolutions != null ? prebakedForearmCradleSolutions.Length : 0;

        public void LoadPrebakedForearmCradleCache()
        {
            _fcPlayVariantCache.Clear();
            if (prebakedForearmCradleSolutions == null) return;
            for (int i = 0; i < prebakedForearmCradleSolutions.Length; i++)
            {
                var e = prebakedForearmCradleSolutions[i];
                if (e.lFingers != null && e.lFingers.Length > 0 && e.rFingers != null && e.rFingers.Length > 0)
                    _fcPlayVariantCache[e.variantKey] = e;
            }
        }

        public bool TryGetLastSolvedForearmCradleSolution(out ForearmCradlePlaySolution solution)
        {
            solution = _lastSolvedFcSolution;
            return _hasLastSolvedFcSolution && solution.lFingers != null && solution.lFingers.Length > 0 && solution.rFingers != null && solution.rFingers.Length > 0;
        }

        public int ComputeForearmCradleVariantKey(float rawXlSizeT)
        {
            int cowKey = softBody != null ? Mathf.RoundToInt(softBody.rigTuning.breastsCowWeight) : 100;
            return Mathf.RoundToInt(rawXlSizeT * 100f) * 1000 + cowKey;
        }

        public void SetPrebakedForearmCradleSolutions(ForearmCradlePlaySolution[] solutions)
        {
            prebakedForearmCradleSolutions = solutions ?? Array.Empty<ForearmCradlePlaySolution>();
            LoadPrebakedForearmCradleCache();
        }
        private float _lateralSqueezeExtraPressM;
        private bool _lateralSqueezePartnerGuardEnabled;
        private float _lateralSqueezeShoulderBackM;
        private float _lateralSqueezeElbowFlexDeg;
        private float _lateralSqueezePumpSpanM;
        private float _lateralSqueezePumpPhase01 = 0.5f;
        private float _lastLatArmInwardYawDeg;
        private float _lastLatArmLatSqueeze;
        private float _smoothedPartnerFlex01L = -1f;
        private float _smoothedPartnerFlex01R = -1f;
        private bool _hasLatSqueezeTrajL, _hasLatSqueezeTrajR;
        private Vector3 _smoothLatElC_L, _smoothLatWrC_L, _prevRawLatWrC_L;
        private Vector3 _smoothLatElC_R, _smoothLatWrC_R, _prevRawLatWrC_R;
        public float LastLateralArmSkinGapMmL { get; private set; }
        public float LastLateralArmSkinGapMmR { get; private set; }

        public void SetLateralArmSqueezePress(float extraPressMeters)
        {
            _lateralSqueezeExtraPressM = Mathf.Clamp(extraPressMeters, -0.010f, 0.018f);
        }

        /// <summary>
        /// Optional shoulder retraction &amp; sharper elbow flexion for LateralArmSqueeze (e.g. 01-5 close upright partner)
        /// so forearms/hands tuck upward-and-back cleanly without penetrating the partner while preserving lateral breast squeeze.
        /// Disabled by default -> bit-identical for all existing states.
        /// </summary>
        public void SetLateralArmSqueezePartnerGuard(bool enabled, float shoulderBackMeters = 0.020f, float elbowFlexExtraDeg = 22.0f)
        {
            _lateralSqueezePartnerGuardEnabled = enabled;
            _lateralSqueezeShoulderBackM = Mathf.Clamp(shoulderBackMeters, -0.020f, 0.080f);
            _lateralSqueezeElbowFlexDeg = Mathf.Clamp(elbowFlexExtraDeg, -20.0f, 75.0f);
        }

        public void ClearLateralArmSqueezePartnerGuard()
        {
            _lateralSqueezePartnerGuardEnabled = false;
            _lateralSqueezeShoulderBackM = 0f;
            _lateralSqueezeElbowFlexDeg = 0f;
            _lateralSqueezePumpSpanM = 0f;
            _lateralSqueezePumpPhase01 = 0.5f;
            _smoothedPartnerFlex01L = -1f;
            _smoothedPartnerFlex01R = -1f;
        }

        /// <summary>
        /// Phase-synchronized vertical breast + forearm pump for LateralArmSqueeze (e.g. 01-5 upright kneeling).
        /// Disabled when verticalSpanMeters == 0 -> bit-identical for all existing states.
        /// </summary>
        public void SetLateralArmSqueezePump(float pumpPhase01, float verticalSpanMeters)
        {
            _lateralSqueezePumpPhase01 = Mathf.Clamp01(pumpPhase01);
            _lateralSqueezePumpSpanM = Mathf.Clamp(verticalSpanMeters, 0f, 0.060f);
        }

        public void SetForearmCradleSupinePartnerMode(
            bool enabled,
            float minLowerForearmYWorld = -1f,
            float extraLiftMeters = 0f,
            float pumpLiftMeters = 0f,
            float pressInMeters = 0f)
        {
            _forearmCradleSupinePartnerMode = enabled;
            _forearmCradleMinYWorld = minLowerForearmYWorld;
            _forearmCradleExtraLiftM = Mathf.Clamp(extraLiftMeters, -0.025f, 0.08f);
            _forearmCradlePumpLiftM = Mathf.Clamp(pumpLiftMeters, 0f, 0.045f);
            _forearmCradlePressInM = Mathf.Clamp(pressInMeters, 0f, 0.015f);
            _forearmCradleBaseMinChestY = -999f;
            if (!enabled) _forearmCradlePumpPhase01 = 0f;
        }

        public void SetForearmCradlePumpPhase(float phase01)
        {
            _forearmCradlePumpPhase01 = Mathf.Clamp01(phase01);
        }

        public void ClearForearmCradleSupinePartnerMode()
        {
            _forearmCradleSupinePartnerMode = false;
            _forearmCradleMinYWorld = -1f;
            _forearmCradleExtraLiftM = 0f;
            _forearmCradlePumpLiftM = 0f;
            _forearmCradlePumpPhase01 = 0f;
            _forearmCradlePressInM = 0f;
            _forearmCradleBaseMinChestY = -999f;
            _lateralSqueezeExtraPressM = 0f;
        }

        public bool HasExternalUndersideSquishMirror => _extUndersideSquishEnabled || _extHeightMapMirrorEnabled || _extBodyContourMirrorEnabled;

        public void ApplyExternalUndersideSquishToPoint(Vector3 planeOriginW, ref Vector3 pW, ref Vector3 nW, float normalBlendScale = 1f)
        {
            if (_extBodyContourMirrorEnabled && _extBodyCapCount > 0)
            {
                pW = GPZOpenXRContactBridge.EvaluateBodyContourSquishWorld(
                    pW,
                    _extBodyCapA,
                    _extBodyCapB,
                    _extBodyCapCount,
                    _extBodyCapSoftM,
                    _extBodyCapSmoothK,
                    _extBodyCapMaxSpreadM,
                    _extBodyCapSpreadGain,
                    planeOriginW.x,
                    out _);
                return;
            }
            if (_extHeightMapMirrorEnabled && _extHeightMapAsset != null && _extHeightMapAsset.IsValid)
            {
                pW = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                    pW,
                    ref nW,
                    _extHeightMapAsset,
                    _extHeightMapW2L,
                    _extHeightMapL2W,
                    _extHeightMapFrame0,
                    _extHeightMapFrame1,
                    _extHeightMapFrameFrac,
                    _extHeightMapSoftM,
                    _extHeightMapMaxSpreadM,
                    _extHeightMapSpreadGain,
                    _extHeightMapNormalBlend,
                    normalBlendScale,
                    planeOriginW.x,
                    out _);
                return;
            }
            if (!_extUndersideSquishEnabled) return;
            float fall = Mathf.Max(_extUndersideFalloffM, 0f);
            float over = _extUndersidePlaneY - pW.y;
            if (over <= -fall) return;

            Vector3 v = pW - planeOriginW;
            float d = -v.y; // D = Vector3.down -> dot(v, D) = -v.y
            Vector3 lat = new Vector3(v.x, 0f, v.z);
            float r = lat.magnitude;
            float size = Mathf.Max(_extUndersidePlateRadM, 1e-4f);
            float w = 1f - SmoothStep01(size * 0.7f, size, r);
            if (w <= 0f) return;

            float k = _extUndersideStrength * w;
            k *= 1f - SmoothStep01(0.28f, 0.28f * 1.25f, d);
            float limit = Mathf.Max(_extUndersideSquishMaxM, 1e-5f);
            k *= 1f - SmoothStep01(limit, limit * 1.5f, over);
            if (k <= 0f) return;

            float s;
            if (fall <= 1e-5f) s = Mathf.Max(over, 0f);
            else
            {
                float h = Mathf.Clamp01(0.5f + 0.5f * over / fall);
                s = over * h + fall * h * (1f - h);
            }
            float push = Mathf.Min(s * k, limit);
            if (push <= 1e-6f) return;

            pW.y += push;
            if (r > 1e-5f)
            {
                pW += (lat / r) * (push * _extUndersideSpreadBulge * Mathf.Clamp01(r / (size * 0.3f)));
            }
            if (normalBlendScale > 1e-4f)
            {
                float nBlend = Mathf.Clamp01(0.5f + 0.5f * over / Mathf.Max(fall, 1e-4f)) * k * Mathf.Clamp01(normalBlendScale);
                Vector3 nNew = Vector3.Lerp(nW, Vector3.down, nBlend);
                if (nNew.sqrMagnitude > 1e-8f) nW = nNew.normalized;
            }
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            if (Mathf.Abs(edge1 - edge0) < 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public Quaternion GetThumbBindLocalRotation(bool isLeft, int jointIndex)
        {
            if (isLeft) return jointIndex == 0 ? _lThProxBindLocalRot : (jointIndex == 1 ? _lThInterBindLocalRot : _lThDistBindLocalRot);
            return jointIndex == 0 ? _rThProxBindLocalRot : (jointIndex == 1 ? _rThInterBindLocalRot : _rThDistBindLocalRot);
        }

        public Quaternion GetFingerBindLocalRotation(bool isLeft, int flatIndex)
        {
            var arr = isLeft ? _lFingerBindLocalRot : _rFingerBindLocalRot;
            if (arr != null && flatIndex >= 0 && flatIndex < arr.Length) return arr[flatIndex];
            return Quaternion.identity;
        }

        private bool _extBreastGatherOverrideEnabled;
        private bool _extBreastGatherIgnoreBodyFit;
        private float _extBreastInwardGatherMeters;
        private float _extBreastInwardYawDeg;
        private float _extBreastMinSepScale = 1.0f;
        private float _extBreastLateralSqueeze;
        private bool _extBreastPreserveLateralVolume;

        /// <summary>
        /// Optional medial cleavage gather override for BreastSurfaceSocketIK states (e.g. Seiza W-sit with
        /// volume-preserving forward stretch), routed through SoftBodyBreastController's inter-breast anti-clipping guard.
        /// Disabled by default -> 100% bit-identical for all existing states.
        /// </summary>
        public void SetExternalBreastGatherOverride(
            bool enabled,
            float inwardGatherMeters = 0f,
            float inwardYawDeg = 0f,
            float minSepScale = 1.0f,
            float lateralSqueeze = 0f,
            bool ignoreBodyFitWeight = false,
            bool preserveLateralVolume = false)
        {
            _extBreastGatherOverrideEnabled = enabled;
            _extBreastGatherIgnoreBodyFit = enabled && ignoreBodyFitWeight;
            _extBreastInwardGatherMeters = Mathf.Clamp(inwardGatherMeters, -0.048f, 0.028f);
            _extBreastInwardYawDeg = Mathf.Clamp(inwardYawDeg, 0f, 44f);
            _extBreastMinSepScale = Mathf.Clamp(minSepScale, 0.45f, 1.0f);
            _extBreastLateralSqueeze = Mathf.Clamp(lateralSqueeze, 0f, 0.28f);
            _extBreastPreserveLateralVolume = enabled && preserveLateralVolume;
        }

        public void ClearExternalBreastGatherOverride()
        {
            _extBreastGatherOverrideEnabled = false;
            _extBreastGatherIgnoreBodyFit = false;
            _extBreastInwardGatherMeters = 0f;
            _extBreastInwardYawDeg = 0f;
            _extBreastMinSepScale = 1.0f;
            _extBreastLateralSqueeze = 0f;
            _extBreastPreserveLateralVolume = false;
        }

        // Saved unmodified clip wrist positions from Pass 1 for diagnostics
        private Vector3 _rawClipWristWorldL, _rawClipWristWorldR;
        private SupineSpringBoneFloorGuard.Handle _supineFloorGuard;
        private bool _supineFloorGuardActive;
        public bool IsSupineFloorGuardActive => _supineFloorGuardActive;
        private readonly System.Collections.Generic.HashSet<UnityEngine.Object> _supineFloorGuardOwners =
            new System.Collections.Generic.HashSet<UnityEngine.Object>();

        public UnityEngine.Object ActiveStateBehaviourOwner { get; private set; }

        public void NotifyStateBehaviourActive(UnityEngine.Object owner)
        {
            ActiveStateBehaviourOwner = owner;
        }

        public void NotifyStateBehaviourExit(UnityEngine.Object owner)
        {
            if (ActiveStateBehaviourOwner == owner)
                ActiveStateBehaviourOwner = null;
        }

        /// <summary>
        /// Clears per-motion latched state when entering a new Animator state so overrides/caches from the
        /// outgoing motion (e.g., ForearmCradleHug clasp cache, Kneel lateral partner guard, palm smoothers,
        /// or previous state's under-lift/gain targets) never bleed into the incoming motion.
        /// </summary>
        public void ResetTransitionLatches()
        {
            _hasSmoothPalmFitL = false;
            _hasSmoothPalmFitR = false;
            _hasLatSqueezeTrajL = false;
            _hasLatSqueezeTrajR = false;
            _hasSmoothHandStopL = false;
            _hasSmoothHandStopR = false;
            _smoothHandStopShiftL = 0f;
            _smoothHandStopShiftR = 0f;
            _cachedLiftValL = -1f;
            _cachedLiftValR = -1f;
            _hasRestBreastChestCache = false;
            _fcSettledFrames = 0;
            ClearLateralArmSqueezePartnerGuard();
            ClearExternalHandFrontStopZ();
            ClearLiveFingerBreastConform();
            ClearForearmCradleSupinePartnerMode();
            ClearExternalBreastGatherOverride();
            ClearExternalUndersideSquishMirror();
            ClearExternalHeightMapMirror();
            ClearExternalBodyContourMirror();
            ClearJointAngleOverrides();
        }

        public void SnapInteractionTargetsNow()
        {
            CurrentSqueezeStrength = targetSqueezeStrength;
            CurrentLiftFollowGain = targetLiftFollowGain;
            CurrentPalmAdhesion = targetPalmAdhesion;
            CurrentUnderLiftMeters = targetUnderLiftMeters;
        }

        public void SnapAllWeightsAndTargetsNow()
        {
            CurrentBodyFitWeight = targetBodyFitWeight;
            CurrentSelfGrabWeight = targetSelfGrabWeight;
            SnapInteractionTargetsNow();
        }

        public void RegisterSupineFloorGuardOwner(UnityEngine.Object owner)
        {
            if (owner != null) _supineFloorGuardOwners.Add(owner);
            SetSupineFloorGuardActive(true);
        }

        public void UnregisterSupineFloorGuardOwner(UnityEngine.Object owner)
        {
            if (owner != null) _supineFloorGuardOwners.Remove(owner);
            if (_supineFloorGuardOwners.Count == 0)
                SetSupineFloorGuardActive(false);
        }

        public void ClearAllSupineFloorGuardOwners()
        {
            _supineFloorGuardOwners.Clear();
            SetSupineFloorGuardActive(false);
        }

        private bool _extHandMaxZEnabled;
        private float _extHandMaxZWorld = 999f;
        private float _extHandStopOutwardRatio = 0.20f;
        private System.Func<Vector3, float> _extHandObstacleSignedClearFn;
        private float _extHandObstacleMarginM = 0.0025f;
        private float _smoothHandStopShiftL, _smoothHandStopShiftR;
        private bool _hasSmoothHandStopL, _hasSmoothHandStopR;
        private readonly List<Vector3> _handStopProbeBuf = new List<Vector3>(384);
        public float LastHandFrontStopClampMetersL { get; private set; }
        public float LastHandFrontStopClampMetersR { get; private set; }

        /// <summary>
        /// Optional world +Z front-stop clamp so Milltina's hands &amp; fingertips stop cleanly before penetrating
        /// an upright standing partner while her torso continues moving forward to squish her breasts.
        /// Disabled by default -> bit-identical for all existing states.
        /// </summary>
        public void SetExternalHandFrontStopZ(bool enabled, float maxZWorld = 999f, float outwardSlideRatio = 0.20f)
        {
            bool prevEnabled = _extHandMaxZEnabled;
            _extHandMaxZEnabled = enabled;
            _extHandMaxZWorld = maxZWorld;
            _extHandStopOutwardRatio = Mathf.Clamp(outwardSlideRatio, 0f, 0.8f);
            if (!enabled || !prevEnabled)
            {
                _hasSmoothHandStopL = false;
                _hasSmoothHandStopR = false;
                _smoothHandStopShiftL = 0f;
                _smoothHandStopShiftR = 0f;
            }
            if (!enabled)
            {
                _extHandObstacleSignedClearFn = null;
                LastHandFrontStopClampMetersL = 0f;
                LastHandFrontStopClampMetersR = 0f;
            }
        }

        /// <summary>
        /// Optional exact 3D obstacle-surface front-stop clamp using real cached hand/finger/thumb skin vertices
        /// against an external C-infinity smooth signed-clearance query (meters, positive outside obstacle, negative penetrating).
        /// Stops each hand smoothly right before penetrating the partner's curved 3D body surface with zero jitter or elbow snap.
        /// </summary>
        public void SetExternalHandObstacleStop(
            bool enabled,
            System.Func<Vector3, float> signedClearanceMetersFn,
            float marginMeters = 0.0025f,
            float outwardSlideRatio = 0.16f)
        {
            bool nextEnabled = enabled && signedClearanceMetersFn != null;
            bool fnChanged = nextEnabled && (
                _extHandObstacleSignedClearFn == null ||
                _extHandObstacleSignedClearFn.Target != signedClearanceMetersFn.Target ||
                _extHandObstacleSignedClearFn.Method != signedClearanceMetersFn.Method);
            bool stateChanged = (nextEnabled != _extHandMaxZEnabled) || fnChanged;

            _extHandMaxZEnabled = nextEnabled;
            _extHandObstacleSignedClearFn = nextEnabled ? signedClearanceMetersFn : null;
            _extHandObstacleMarginM = Mathf.Clamp(marginMeters, 0.0005f, 0.025f);
            _extHandStopOutwardRatio = Mathf.Clamp(outwardSlideRatio, 0f, 0.8f);
            if (!nextEnabled || stateChanged)
            {
                _hasSmoothHandStopL = false;
                _hasSmoothHandStopR = false;
                _smoothHandStopShiftL = 0f;
                _smoothHandStopShiftR = 0f;
            }
            if (!_extHandMaxZEnabled)
            {
                LastHandFrontStopClampMetersL = 0f;
                LastHandFrontStopClampMetersR = 0f;
            }
        }

        public void ClearExternalHandFrontStopZ()
        {
            _extHandMaxZEnabled = false;
            _extHandObstacleSignedClearFn = null;
            _hasSmoothHandStopL = false;
            _hasSmoothHandStopR = false;
            _smoothHandStopShiftL = 0f;
            _smoothHandStopShiftR = 0f;
            LastHandFrontStopClampMetersL = 0f;
            LastHandFrontStopClampMetersR = 0f;
        }

        public void SetSupineFloorGuardActive(bool active)
        {
            if (active == _supineFloorGuardActive) return;
            _supineFloorGuardActive = active;
            if (active)
            {
                if (!_bonesCached) CacheReferences();
                Transform headBone = animator != null ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
                Vector3 floorCenter = headBone != null ? headBone.position : transform.position;
                float baseFloorY = (animator != null ? animator.transform.position.y : transform.position.y) - 0.014f;
                _supineFloorGuard = SupineSpringBoneFloorGuard.Attach(gameObject, floorCenter, floorSurfaceY: baseFloorY);
            }
            else
            {
                SupineSpringBoneFloorGuard.Detach(_supineFloorGuard);
                _supineFloorGuard = default;
            }
        }

        private void OnDestroy()
        {
            _supineFloorGuardOwners.Clear();
            ActiveStateBehaviourOwner = null;
            if (_supineFloorGuardActive)
            {
                SupineSpringBoneFloorGuard.Detach(_supineFloorGuard);
                _supineFloorGuard = default;
                _supineFloorGuardActive = false;
            }
        }

        private void Awake()
        {
            CacheReferences();
            CalibrateSurfaceSockets();
            LoadPrebakedForearmCradleCache();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (softBody != null) softBody.linkedHandRig = this;
            if (_fcPlayVariantCache.Count == 0 && prebakedForearmCradleSolutions != null && prebakedForearmCradleSolutions.Length > 0)
                LoadPrebakedForearmCradleCache();

            if (bodySkinnedMesh == null)
            {
                SkinnedMeshRenderer best = null;
                int bestVerts = -1;
                foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null || smr.sharedMesh == null) continue;
                    if (string.Equals(smr.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                    {
                        bodySkinnedMesh = smr;
                        break;
                    }
                    if (smr.sharedMesh.vertexCount > bestVerts)
                    {
                        bestVerts = smr.sharedMesh.vertexCount;
                        best = smr;
                    }
                }
                if (bodySkinnedMesh == null) bodySkinnedMesh = best;
            }

            if (animator != null && animator.isHuman)
            {
                _chest     = animator.GetBoneTransform(HumanBodyBones.Chest);
                _lShoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
                _lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _lLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                _lHand     = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                _lIdxProx  = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                _lMidProx  = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                _lLitProx  = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                _lThumbProx  = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                _lThumbInter = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                _lThumbDist  = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);

                _rShoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
                _rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                _rLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                _rHand     = animator.GetBoneTransform(HumanBodyBones.RightHand);
                _rIdxProx  = animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                _rMidProx  = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                _rLitProx  = animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
                _rThumbProx  = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                _rThumbInter = animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
                _rThumbDist  = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);

                _lFingerJoints = CollectFingerJoints(animator, true);
                _rFingerJoints = CollectFingerJoints(animator, false);

                _bonesCached = (_lUpperArm != null && _lLowerArm != null && _lHand != null &&
                                _rUpperArm != null && _rLowerArm != null && _rHand != null);

                CacheAnatomicalPalmFrames();
            }
            if (_chest == null && softBody != null) _chest = softBody.chestBone;
        }

        private static Transform[] CollectFingerJoints(Animator anim, bool isLeft)
        {
            var list = new List<Transform>(12);
            HumanBodyBones[] bones = isLeft
                ? new[] {
                    HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
                    HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                    HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
                    HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal
                }
                : new[] {
                    HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
                    HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
                    HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
                    HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
                };
            foreach (var b in bones)
            {
                var t = anim.GetBoneTransform(b);
                if (t != null) list.Add(t);
            }
            return list.ToArray();
        }

        private void CacheAnatomicalPalmFrames()
        {
            if (!_bonesCached) return;
            ComputePalmFrame(_lHand, _lIdxProx, _lMidProx, _lLitProx, true,
                out _lFingerLocal, out _lRadialLocal, out _lPalmInnerLocal, out _lPalmSkinLocal);
            ComputePalmFrame(_rHand, _rIdxProx, _rMidProx, _rLitProx, false,
                out _rFingerLocal, out _rRadialLocal, out _rPalmInnerLocal, out _rPalmSkinLocal);
            CacheThumbLocalFrames(_lHand, _lThumbProx, _lThumbInter, _lThumbDist, _lPalmInnerLocal,
                out _lThumbProxInHand, out _lThumbLenPI, out _lThumbLenID,
                out _lThProxAxisL, out _lThProxPadL, out _lThInterAxisL, out _lThInterPadL, out _lThDistAxisL, out _lThDistPadL,
                out _lThProxBindLocalRot, out _lThInterBindLocalRot, out _lThDistBindLocalRot);
            CacheThumbLocalFrames(_rHand, _rThumbProx, _rThumbInter, _rThumbDist, _rPalmInnerLocal,
                out _rThumbProxInHand, out _rThumbLenPI, out _rThumbLenID,
                out _rThProxAxisL, out _rThProxPadL, out _rThInterAxisL, out _rThInterPadL, out _rThDistAxisL, out _rThDistPadL,
                out _rThProxBindLocalRot, out _rThInterBindLocalRot, out _rThDistBindLocalRot);
            _lFingerDistalAxisL = CacheFingerDistalLocalAxes(_lFingerJoints);
            _rFingerDistalAxisL = CacheFingerDistalLocalAxes(_rFingerJoints);
            _lFingerBindLocalRot = CacheFingerBindLocalRots(_lFingerJoints);
            _rFingerBindLocalRot = CacheFingerBindLocalRots(_rFingerJoints);
            _lFingerFlexAxisInHand = CacheFingerFlexAxesInHand(_lHand, _lFingerJoints, _lPalmInnerLocal, _lRadialLocal, true);
            _rFingerFlexAxisInHand = CacheFingerFlexAxesInHand(_rHand, _rFingerJoints, _rPalmInnerLocal, _rRadialLocal, false);
            _lIdxProxInHand = _lIdxProx != null ? _lHand.InverseTransformPoint(_lIdxProx.position) : (_lFingerLocal * 0.075f + _lRadialLocal * 0.025f);
            _lMidProxInHand = _lMidProx != null ? _lHand.InverseTransformPoint(_lMidProx.position) : (_lFingerLocal * 0.080f);
            _lLitProxInHand = _lLitProx != null ? _lHand.InverseTransformPoint(_lLitProx.position) : (_lFingerLocal * 0.070f - _lRadialLocal * 0.032f);
            _rIdxProxInHand = _rIdxProx != null ? _rHand.InverseTransformPoint(_rIdxProx.position) : (_rFingerLocal * 0.075f + _rRadialLocal * 0.025f);
            _rMidProxInHand = _rMidProx != null ? _rHand.InverseTransformPoint(_rMidProx.position) : (_rFingerLocal * 0.080f);
            _rLitProxInHand = _rLitProx != null ? _rHand.InverseTransformPoint(_rLitProx.position) : (_rFingerLocal * 0.070f - _rRadialLocal * 0.032f);
            _palmFrameCached = true;
        }

        private static Quaternion[] CacheFingerBindLocalRots(Transform[] fingerJoints)
        {
            var rots = new Quaternion[12];
            for (int i = 0; i < 12; i++)
                rots[i] = (fingerJoints != null && i < fingerJoints.Length && fingerJoints[i] != null)
                    ? fingerJoints[i].localRotation
                    : Quaternion.identity;
            return rots;
        }

        private static Vector3[] CacheFingerFlexAxesInHand(
            Transform hand, Transform[] fingerJoints, Vector3 palmInnerLocal, Vector3 radialLocal, bool isLeft)
        {
            var axes = new Vector3[4];
            Vector3 fallback = (isLeft ? radialLocal : -radialLocal).normalized;
            Vector3 palmInnerW = hand != null ? hand.TransformDirection(palmInnerLocal).normalized : Vector3.down;
            for (int f = 0; f < 4; f++)
            {
                axes[f] = fallback;
                int b = f * 3;
                if (hand == null || fingerJoints == null || b + 1 >= fingerJoints.Length) continue;
                Transform jP = fingerJoints[b];
                Transform jI = fingerJoints[b + 1];
                if (jP != null && jI != null)
                {
                    Vector3 fDirW = jI.position - jP.position;
                    if (fDirW.sqrMagnitude > 1e-8f)
                    {
                        // Unity left-handed coords: Cross(fingerDir, palmInner) points along +flexAxis for BOTH Left & Right hands!
                        Vector3 flexW = Vector3.Cross(fDirW.normalized, palmInnerW);
                        if (flexW.sqrMagnitude > 1e-6f)
                            axes[f] = hand.InverseTransformDirection(flexW.normalized).normalized;
                    }
                }
            }
            return axes;
        }

        private static Vector3[] CacheFingerDistalLocalAxes(Transform[] fingerJoints)
        {
            var axes = new Vector3[4];
            for (int f = 0; f < 4; f++)
            {
                axes[f] = Vector3.forward;
                int b = f * 3;
                if (fingerJoints == null || b + 2 >= fingerJoints.Length) continue;
                Transform jI = fingerJoints[b + 1];
                Transform jD = fingerJoints[b + 2];
                if (jI != null && jD != null)
                {
                    Vector3 dirID = jD.position - jI.position;
                    if (dirID.sqrMagnitude > 1e-8f)
                        axes[f] = jD.InverseTransformDirection(dirID.normalized).normalized;
                }
            }
            return axes;
        }

        private static void CacheThumbLocalFrames(
            Transform hand, Transform thProx, Transform thInter, Transform thDist, Vector3 palmInnerInHand,
            out Vector3 thProxInHand, out float lenPI, out float lenID,
            out Vector3 pAxisL, out Vector3 pPadL, out Vector3 iAxisL, out Vector3 iPadL, out Vector3 dAxisL, out Vector3 dPadL,
            out Quaternion pBindLocalRot, out Quaternion iBindLocalRot, out Quaternion dBindLocalRot)
        {
            thProxInHand = Vector3.zero;
            lenPI = 0.028f; lenID = 0.024f;
            pAxisL = Vector3.forward; pPadL = Vector3.up;
            iAxisL = Vector3.forward; iPadL = Vector3.up;
            dAxisL = Vector3.forward; dPadL = Vector3.up;
            pBindLocalRot = thProx != null ? thProx.localRotation : Quaternion.identity;
            iBindLocalRot = thInter != null ? thInter.localRotation : Quaternion.identity;
            dBindLocalRot = thDist != null ? thDist.localRotation : Quaternion.identity;
            if (hand == null || thProx == null || thInter == null) return;

            thProxInHand = hand.InverseTransformPoint(thProx.position);
            Vector3 palmInnerW = hand.TransformDirection(palmInnerInHand).normalized;

            Vector3 vPI = thInter.position - thProx.position;
            lenPI = Mathf.Max(0.015f, vPI.magnitude);
            Vector3 dirPI = vPI / lenPI;
            Vector3 padPI = Vector3.ProjectOnPlane(palmInnerW, dirPI);
            if (padPI.sqrMagnitude < 1e-6f) padPI = Vector3.Cross(dirPI, hand.up);
            padPI.Normalize();
            pAxisL = thProx.InverseTransformDirection(dirPI).normalized;
            pPadL  = thProx.InverseTransformDirection(padPI).normalized;

            if (thDist != null)
            {
                Vector3 vID = thDist.position - thInter.position;
                lenID = Mathf.Max(0.012f, vID.magnitude);
                Vector3 dirID = vID / lenID;
                Vector3 padID = Vector3.ProjectOnPlane(palmInnerW, dirID);
                if (padID.sqrMagnitude < 1e-6f) padID = padPI;
                padID.Normalize();
                iAxisL = thInter.InverseTransformDirection(dirID).normalized;
                iPadL  = thInter.InverseTransformDirection(padID).normalized;

                dAxisL = thDist.InverseTransformDirection(dirID).normalized;
                dPadL  = thDist.InverseTransformDirection(padID).normalized;
            }
        }

        private void ComputePalmFrame(
            Transform hand, Transform idxProx, Transform midProx, Transform litProx, bool isLeft,
            out Vector3 fingerLocal, out Vector3 radialLocal, out Vector3 palmInnerLocal, out Vector3 palmSkinLocal)
        {
            Vector3 fWorld = midProx != null
                ? (midProx.position - hand.position)
                : (idxProx != null ? (idxProx.position - hand.position) : hand.up);
            if (fWorld.sqrMagnitude < 1e-8f) fWorld = hand.up;
            fWorld.Normalize();

            Vector3 rWorld;
            if (idxProx != null && litProx != null && (idxProx.position - litProx.position).sqrMagnitude > 1e-8f)
            {
                rWorld = (idxProx.position - litProx.position).normalized;
            }
            else
            {
                rWorld = Vector3.Cross(hand.forward, fWorld).normalized;
            }

            // Unity left-handed cross product verified for T-pose:
            //   Left hand:  finger=(-X), radial=(+Z) -> Cross(radial, finger) = (-Y) = INNER PALM!
            //   Right hand: finger=(+X), radial=(+Z) -> Cross(finger, radial) = (-Y) = INNER PALM!
            Vector3 pWorld = isLeft
                ? Vector3.Cross(rWorld, fWorld)
                : Vector3.Cross(fWorld, rWorld);
            if (pWorld.sqrMagnitude < 1e-8f) pWorld = -hand.forward;
            pWorld.Normalize();

            // Re-orthogonalize radial cleanly
            rWorld = isLeft
                ? Vector3.Cross(fWorld, pWorld).normalized
                : Vector3.Cross(pWorld, fWorld).normalized;

            fingerLocal = hand.InverseTransformDirection(fWorld).normalized;
            radialLocal = hand.InverseTransformDirection(rWorld).normalized;
            palmInnerLocal = hand.InverseTransformDirection(pWorld).normalized;

            Vector3 boneCenterWorld = midProx != null
                ? Vector3.Lerp(hand.position, midProx.position, palmContactFraction)
                : hand.position + fWorld * 0.045f;
            palmSkinLocal = hand.InverseTransformPoint(boneCenterWorld) + palmInnerLocal * palmSkinThicknessMeters;
        }

        /// <summary>
        /// Calibrates the exact front-outer underside skin contact point & outward normal directly
        /// from the character's SkinnedMeshRenderer (automatically adapting to Cow0, Cow100, PlusXL,
        /// BlendShapes, and bone scale!). Stores results in breastLeft/breastRight local space so
        /// breast.TransformPoint() tracks live lifting, squish, and jiggle with 0mm drift.
        /// </summary>
        public void CalibrateSurfaceSockets(bool forceRecalibrate = false)
        {
            if (_socketCalibrated && !forceRecalibrate) return;
            if (!_bonesCached || softBody == null || _chest == null) CacheReferences();
            if (softBody == null || _chest == null || softBody.breastLeft == null || softBody.breastRight == null) return;

            // Cache anatomical palm/finger frames once from clean bind pose (hand anatomy is invariant across breast variants)
            if (_bonesCached && !_palmFrameCached) CacheAnatomicalPalmFrames();

            bool okL = false, okR = false;
            if (bodySkinnedMesh != null && bodySkinnedMesh.sharedMesh != null)
            {
                var tmpBake = new Mesh();
                bool prevOff = bodySkinnedMesh.updateWhenOffscreen;
                bool prevForce = bodySkinnedMesh.forceMatrixRecalculationPerRender;
                bodySkinnedMesh.updateWhenOffscreen = true;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = true;
                bodySkinnedMesh.BakeMesh(tmpBake, true);
                tmpBake.RecalculateNormals();
                bodySkinnedMesh.updateWhenOffscreen = prevOff;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = prevForce;

                okL = TryCalibrateBreastSocketFromMesh(tmpBake, bodySkinnedMesh, softBody.breastLeft, true, -1f,
                    _lFingerLocal, _lPalmInnerLocal, _lPalmSkinLocal, _lThumbProxInHand, _lThumbLenPI, _lThumbLenID,
                    out _socketPosLocalL, out _socketNormalLocalL,
                    out _cradlePosLocalL, out _cradleNormalLocalL,
                    out _underShelfLocalL, out _outerWallLocalL, out _moundCenterLocalL, out _moundRadiusL,
                    out _hasThumbTargetsL, out _thInterPosLocalL, out _thInterNrmLocalL, out _thDistPosLocalL, out _thDistNrmLocalL, out _thTipPosLocalL, out _thTipNrmLocalL,
                    out _surfPtsLocalL, out _surfNrmsLocalL,
                    out _thumbSurfPtsLocalL, out _thumbSurfNrmsLocalL, out _thumbSurfPtsTorsoL, out _thumbSurfNrmsTorsoL, out _thumbSurfBreastWtsL);
                okR = TryCalibrateBreastSocketFromMesh(tmpBake, bodySkinnedMesh, softBody.breastRight, false, +1f,
                    _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, _rThumbProxInHand, _rThumbLenPI, _rThumbLenID,
                    out _socketPosLocalR, out _socketNormalLocalR,
                    out _cradlePosLocalR, out _cradleNormalLocalR,
                    out _underShelfLocalR, out _outerWallLocalR, out _moundCenterLocalR, out _moundRadiusR,
                    out _hasThumbTargetsR, out _thInterPosLocalR, out _thInterNrmLocalR, out _thDistPosLocalR, out _thDistNrmLocalR, out _thTipPosLocalR, out _thTipNrmLocalR,
                    out _surfPtsLocalR, out _surfNrmsLocalR,
                    out _thumbSurfPtsLocalR, out _thumbSurfNrmsLocalR, out _thumbSurfPtsTorsoR, out _thumbSurfNrmsTorsoR, out _thumbSurfBreastWtsR);
                CacheArmSurfaceFromMesh(tmpBake, bodySkinnedMesh, _lUpperArm, _lLowerArm, _lHand,
                    out _lArmPtsUpper, out _lArmNrmsUpper, out _lArmPtsLower, out _lArmNrmsLower, out _lArmWUpper);
                CacheArmSurfaceFromMesh(tmpBake, bodySkinnedMesh, _rUpperArm, _rLowerArm, _rHand,
                    out _rArmPtsUpper, out _rArmNrmsUpper, out _rArmPtsLower, out _rArmNrmsLower, out _rArmWUpper);
                CacheLeftHandLocalMeshVerts(tmpBake, bodySkinnedMesh);
                CacheRightHandLocalMeshVerts(tmpBake, bodySkinnedMesh);
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            if (!okL)
            {
                BuildFallbackEllipsoidSocket(softBody.breastLeft, -1f, out _socketPosLocalL, out _socketNormalLocalL);
                _cradlePosLocalL = _socketPosLocalL; _cradleNormalLocalL = _socketNormalLocalL;
                _underShelfLocalL = _socketPosLocalL;
                _outerWallLocalL = _socketPosLocalL;
                _moundCenterLocalL = Vector3.zero; _moundRadiusL = Mathf.Max(0.05f, softBody.rigTuning.collisionRadius);
                _hasThumbTargetsL = false;
            }
            if (!okR)
            {
                BuildFallbackEllipsoidSocket(softBody.breastRight, +1f, out _socketPosLocalR, out _socketNormalLocalR);
                _cradlePosLocalR = _socketPosLocalR; _cradleNormalLocalR = _socketNormalLocalR;
                _underShelfLocalR = _socketPosLocalR;
                _outerWallLocalR = _socketPosLocalR;
                _moundCenterLocalR = Vector3.zero; _moundRadiusR = Mathf.Max(0.05f, softBody.rigTuning.collisionRadius);
                _hasThumbTargetsR = false;
            }
            if (_chest != null && softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
            {
                _restOuterWallChestL = _chest.InverseTransformPoint(softBody.breastLeft.TransformPoint(_outerWallLocalL));
                _restOuterWallChestR = _chest.InverseTransformPoint(softBody.breastRight.TransformPoint(_outerWallLocalR));
                _restMoundCenterChestL = _chest.InverseTransformPoint(softBody.breastLeft.TransformPoint(_moundCenterLocalL));
                _restMoundCenterChestR = _chest.InverseTransformPoint(softBody.breastRight.TransformPoint(_moundCenterLocalR));
                _hasRestBreastChestCache = true;
            }
            _socketCalibrated = true;
        }

        private static void CacheArmSurfaceFromMesh(
            Mesh bakedMesh,
            SkinnedMeshRenderer smr,
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            out Vector3[] ptsUpper,
            out Vector3[] nrmsUpper,
            out Vector3[] ptsLower,
            out Vector3[] nrmsLower,
            out float[] wUpperOut)
        {
            ptsUpper = nrmsUpper = ptsLower = nrmsLower = null;
            wUpperOut = null;
            if (bakedMesh == null || smr == null || smr.sharedMesh == null || upperArm == null || lowerArm == null) return;
            var bones = smr.bones;
            // Include upperArm/lowerArm AND any twist-bone children (excluding the hand subtree!)
            var upperSet = new HashSet<int>();
            var lowerSet = new HashSet<int>();
            var handSubtree = new HashSet<Transform>();
            if (hand != null)
            {
                foreach (var ht in hand.GetComponentsInChildren<Transform>(true)) handSubtree.Add(ht);
            }
            var upperTrans = new HashSet<Transform>();
            var lowerTrans = new HashSet<Transform>();
            void CollectArmNoHand(Transform root, Transform stopAt, HashSet<Transform> dst)
            {
                if (root == null || root == stopAt || handSubtree.Contains(root)) return;
                dst.Add(root);
                for (int c = 0; c < root.childCount; c++) CollectArmNoHand(root.GetChild(c), stopAt, dst);
            }
            CollectArmNoHand(upperArm, lowerArm, upperTrans);
            CollectArmNoHand(lowerArm, hand, lowerTrans);
            for (int bi = 0; bi < bones.Length; bi++)
            {
                if (bones[bi] == null) continue;
                if (upperTrans.Contains(bones[bi])) upperSet.Add(bi);
                else if (lowerTrans.Contains(bones[bi])) lowerSet.Add(bi);
            }
            if (upperSet.Count == 0 && lowerSet.Count == 0) return;

            var bws = smr.sharedMesh.boneWeights;
            var verts = bakedMesh.vertices;
            var norms = bakedMesh.normals;
            var l2w = smr.transform.localToWorldMatrix;

            Vector3 uPos = upperArm.position;
            Vector3 lPos = lowerArm.position;
            Vector3 hPos = hand != null ? hand.position : (lPos + (lPos - uPos));

            var candIdx = new List<int>(1024);
            var candWU = new List<float>(1024);
            for (int vi = 0; vi < bws.Length && vi < verts.Length; vi++)
            {
                var bw = bws[vi];
                float wU = (upperSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (upperSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (upperSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (upperSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                float wL = (lowerSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lowerSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (lowerSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lowerSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                float wSum = wU + wL;
                if (wSum >= 0.50f)
                {
                    candIdx.Add(vi);
                    candWU.Add(wU / wSum);
                }
            }
            if (candIdx.Count == 0) return;

            // Keep 100% dense vertices (stride=1) within 11cm of the elbow joint so finger-tip skin clearance
            // has zero sampling holes; subsample distant shoulder/wrist vertices by 3x.
            var pU = new List<Vector3>(candIdx.Count);
            var nU = new List<Vector3>(candIdx.Count);
            var pL = new List<Vector3>(candIdx.Count);
            var nL = new List<Vector3>(candIdx.Count);
            var wArr = new List<float>(candIdx.Count);
            for (int k = 0; k < candIdx.Count; k++)
            {
                int vi = candIdx[k];
                Vector3 pW = l2w.MultiplyPoint3x4(verts[vi]);
                bool nearElbow = (pW - lPos).sqrMagnitude <= 0.11f * 0.11f;
                if (!nearElbow && (k % 3 != 0)) continue;
                Vector3 q1 = ClosestPointOnSegment(uPos, lPos, pW);
                Vector3 q2 = ClosestPointOnSegment(lPos, hPos, pW);
                Vector3 qAxis = (pW - q1).sqrMagnitude <= (pW - q2).sqrMagnitude ? q1 : q2;
                Vector3 radialW = pW - qAxis;
                Vector3 nW = (vi < norms.Length) ? l2w.MultiplyVector(norms[vi]) : radialW;
                if (nW.sqrMagnitude < 1e-6f) nW = radialW.sqrMagnitude > 1e-6f ? radialW : Vector3.up;
                nW.Normalize();
                if (radialW.sqrMagnitude > 1e-6f && Vector3.Dot(nW, radialW) < 0f) nW = -nW;
                pU.Add(upperArm.InverseTransformPoint(pW));
                nU.Add(upperArm.InverseTransformDirection(nW).normalized);
                pL.Add(lowerArm.InverseTransformPoint(pW));
                nL.Add(lowerArm.InverseTransformDirection(nW).normalized);
                wArr.Add(candWU[k]);
            }
            ptsUpper = pU.ToArray();
            nrmsUpper = nU.ToArray();
            ptsLower = pL.ToArray();
            nrmsLower = nL.ToArray();
            wUpperOut = wArr.ToArray();
        }

        private void CacheLeftHandLocalMeshVerts(Mesh bakedMesh, SkinnedMeshRenderer smr)
        {
            _lHandAllLocalPts = null;
            _lHandPalmFaceLocalPts = null;
            _lFingerVertsLocal = null;
            _lThumbVertsLocal = null;
            if (bakedMesh == null || smr == null || smr.sharedMesh == null || _lHand == null) return;

            var bones = smr.bones;
            var bws = smr.sharedMesh.boneWeights;
            var verts = bakedMesh.vertices;
            var l2w = smr.transform.localToWorldMatrix;

            var boneToList = new Dictionary<Transform, List<Vector3>>();
            var handAll = new List<Vector3>(160);
            var handPalmFace = new List<Vector3>(80);
            boneToList[_lHand] = handAll;

            var fingerLists = new List<Vector3>[12];
            if (_lFingerJoints != null)
            {
                for (int i = 0; i < 12 && i < _lFingerJoints.Length; i++)
                {
                    if (_lFingerJoints[i] != null)
                    {
                        fingerLists[i] = new List<Vector3>(40);
                        boneToList[_lFingerJoints[i]] = fingerLists[i];
                    }
                }
            }
            Transform[] thBones = new[] { _lThumbProx, _lThumbInter, _lThumbDist };
            var thumbLists = new List<Vector3>[3];
            for (int i = 0; i < 3; i++)
            {
                if (thBones[i] != null)
                {
                    thumbLists[i] = new List<Vector3>(40);
                    boneToList[thBones[i]] = thumbLists[i];
                }
            }

            for (int vi = 0; vi < bws.Length && vi < verts.Length; vi++)
            {
                int bi0 = bws[vi].boneIndex0;
                if (bi0 < 0 || bi0 >= bones.Length) continue;
                Transform bt = bones[bi0];
                if (bt == null || !boneToList.TryGetValue(bt, out var dst)) continue;
                Vector3 pW = l2w.MultiplyPoint3x4(verts[vi]);
                Vector3 pL = bt.InverseTransformPoint(pW);
                dst.Add(pL);
                if (bt == _lHand)
                {
                    float alongF = Vector3.Dot(pL, _lFingerLocal);
                    float alongP = Vector3.Dot(pL, _lPalmInnerLocal);
                    if (alongF >= 0.012f && alongP >= 0.002f)
                        handPalmFace.Add(pL);
                }
            }

            Vector3[] Subsample(List<Vector3> src, int maxCount)
            {
                if (src == null || src.Count == 0) return System.Array.Empty<Vector3>();
                if (src.Count <= maxCount) return src.ToArray();
                int step = Mathf.Max(1, src.Count / maxCount);
                var res = new List<Vector3>(maxCount + 4);
                for (int i = 0; i < src.Count; i += step) res.Add(src[i]);
                return res.ToArray();
            }

            _lHandAllLocalPts = Subsample(handAll, 240);
            _lHandPalmFaceLocalPts = Subsample(handPalmFace, 96);
            _lFingerVertsLocal = new Vector3[12][];
            for (int i = 0; i < 12; i++) _lFingerVertsLocal[i] = Subsample(fingerLists[i], 64);
            _lThumbVertsLocal = new Vector3[3][];
            for (int i = 0; i < 3; i++) _lThumbVertsLocal[i] = Subsample(thumbLists[i], 64);
        }

        private void CacheRightHandLocalMeshVerts(Mesh bakedMesh, SkinnedMeshRenderer smr)
        {
            _rHandAllLocalPts = null;
            _rFingerVertsLocal = null;
            _rThumbVertsLocal = null;
            if (bakedMesh == null || smr == null || smr.sharedMesh == null || _rHand == null) return;

            var bones = smr.bones;
            var bws = smr.sharedMesh.boneWeights;
            var verts = bakedMesh.vertices;
            var l2w = smr.transform.localToWorldMatrix;

            var boneToList = new Dictionary<Transform, List<Vector3>>();
            var handAll = new List<Vector3>(160);
            boneToList[_rHand] = handAll;
            var fingerLists = new List<Vector3>[12];
            if (_rFingerJoints != null)
            {
                for (int i = 0; i < 12 && i < _rFingerJoints.Length; i++)
                {
                    if (_rFingerJoints[i] != null)
                    {
                        fingerLists[i] = new List<Vector3>(40);
                        boneToList[_rFingerJoints[i]] = fingerLists[i];
                    }
                }
            }
            Transform[] thBones = new[] { _rThumbProx, _rThumbInter, _rThumbDist };
            var thumbLists = new List<Vector3>[3];
            for (int i = 0; i < 3; i++)
            {
                if (thBones[i] != null)
                {
                    thumbLists[i] = new List<Vector3>(40);
                    boneToList[thBones[i]] = thumbLists[i];
                }
            }
            for (int vi = 0; vi < bws.Length && vi < verts.Length; vi++)
            {
                int bi0 = bws[vi].boneIndex0;
                if (bi0 < 0 || bi0 >= bones.Length) continue;
                Transform bt = bones[bi0];
                if (bt == null || !boneToList.TryGetValue(bt, out var dst)) continue;
                Vector3 pW = l2w.MultiplyPoint3x4(verts[vi]);
                dst.Add(bt.InverseTransformPoint(pW));
            }
            Vector3[] Subsample(List<Vector3> src, int maxCount)
            {
                if (src == null || src.Count == 0) return System.Array.Empty<Vector3>();
                if (src.Count <= maxCount) return src.ToArray();
                int step = Mathf.Max(1, src.Count / maxCount);
                var res = new List<Vector3>(maxCount + 4);
                for (int i = 0; i < src.Count; i += step) res.Add(src[i]);
                return res.ToArray();
            }
            _rHandAllLocalPts = Subsample(handAll, 240);
            _rFingerVertsLocal = new Vector3[12][];
            for (int i = 0; i < 12; i++) _rFingerVertsLocal[i] = Subsample(fingerLists[i], 64);
            _rThumbVertsLocal = new Vector3[3][];
            for (int i = 0; i < 3; i++) _rThumbVertsLocal[i] = Subsample(thumbLists[i], 64);
        }

        private bool TryCalibrateBreastSocketFromMesh(
            Mesh bakedMesh,
            SkinnedMeshRenderer smr,
            Transform breastBone,
            bool isLeft,
            float outSign,
            Vector3 fingerLocal,
            Vector3 palmInnerLocal,
            Vector3 palmSkinLocal,
            Vector3 thumbProxInHand,
            float thumbLenPI,
            float thumbLenID,
            out Vector3 posLocalBreast,
            out Vector3 normalLocalBreast,
            out Vector3 cradlePosLocalBreast,
            out Vector3 cradleNormalLocalBreast,
            out Vector3 underShelfLocalBreast,
            out Vector3 outerWallLocalBreast,
            out Vector3 moundCenterLocalBreast,
            out float moundRadiusMeters,
            out bool hasThumbTargets,
            out Vector3 thInterPosLocal,
            out Vector3 thInterNrmLocal,
            out Vector3 thDistPosLocal,
            out Vector3 thDistNrmLocal,
            out Vector3 thTipPosLocal,
            out Vector3 thTipNrmLocal,
            out Vector3[] surfPtsLocalBreast,
            out Vector3[] surfNrmsLocalBreast,
            out Vector3[] thumbSurfPtsLocalBreast,
            out Vector3[] thumbSurfNrmsLocalBreast,
            out Vector3[] thumbSurfPtsLocalTorso,
            out Vector3[] thumbSurfNrmsLocalTorso,
            out float[] thumbSurfBreastWts)
        {
            posLocalBreast = Vector3.zero;
            normalLocalBreast = Vector3.forward;
            cradlePosLocalBreast = Vector3.zero;
            cradleNormalLocalBreast = Vector3.forward;
            underShelfLocalBreast = Vector3.zero;
            outerWallLocalBreast = Vector3.zero;
            moundCenterLocalBreast = Vector3.zero;
            moundRadiusMeters = softBody != null ? Mathf.Max(0.05f, softBody.rigTuning.collisionRadius) : 0.065f;
            hasThumbTargets = false;
            thInterPosLocal = thDistPosLocal = thTipPosLocal = Vector3.zero;
            thInterNrmLocal = thDistNrmLocal = thTipNrmLocal = Vector3.forward;
            surfPtsLocalBreast = null;
            surfNrmsLocalBreast = null;
            thumbSurfPtsLocalBreast = null;
            thumbSurfNrmsLocalBreast = null;
            thumbSurfPtsLocalTorso = null;
            thumbSurfNrmsLocalTorso = null;
            thumbSurfBreastWts = null;

            var bones = smr.bones;
            var boneSet = new HashSet<int>();
            var tSet = new HashSet<Transform>(breastBone.GetComponentsInChildren<Transform>(true));
            for (int bi = 0; bi < bones.Length; bi++)
                if (bones[bi] != null && tSet.Contains(bones[bi])) boneSet.Add(bi);
            if (boneSet.Count == 0) return false;

            var bws = smr.sharedMesh.boneWeights;
            var verts = bakedMesh.vertices;
            var norms = bakedMesh.normals;
            var l2w = smr.transform.localToWorldMatrix;

            Vector3 rootChest = _chest.InverseTransformPoint(breastBone.position);
            var ptsChest = new List<Vector3>(256);
            var nrmsChest = new List<Vector3>(256);
            var surfAllChest = new List<Vector3>(384);
            var surfAllNrmsChest = new List<Vector3>(384);
            var surfAllWts = new List<float>(384);

            float minY = 999f, maxY = -999f, maxZ = -999f;
            float trueMinY = 999f;
            float outerExtX = rootChest.x;

            for (int vi = 0; vi < bws.Length && vi < verts.Length; vi++)
            {
                var bw = bws[vi];
                float w = (boneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                        + (boneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                        + (boneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                        + (boneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                if (w < 0.15f) continue;

                Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                Vector3 cp = _chest.InverseTransformPoint(wp);
                if (cp.z > rootChest.z - 0.010f && cp.y < trueMinY) trueMinY = cp.y;
                if (w >= 0.25f)
                {
                    Vector3 wnAll = (norms != null && vi < norms.Length) ? l2w.MultiplyVector(norms[vi]).normalized : Vector3.forward;
                    surfAllChest.Add(cp);
                    surfAllNrmsChest.Add(_chest.InverseTransformDirection(wnAll).normalized);
                    surfAllWts.Add(Mathf.Clamp01(w));
                }
                if (w < 0.45f) continue;

                Vector3 wn = (norms != null && vi < norms.Length) ? l2w.MultiplyVector(norms[vi]).normalized : Vector3.forward;
                Vector3 cn = _chest.InverseTransformDirection(wn).normalized;

                ptsChest.Add(cp);
                nrmsChest.Add(cn);

                if (cp.z > rootChest.z + 0.015f)
                {
                    if (cp.y < minY) minY = cp.y;
                    if (cp.y > maxY) maxY = cp.y;
                    if (cp.z > maxZ) maxZ = cp.z;
                    if ((cp.x - outerExtX) * outSign > 0f) outerExtX = cp.x;
                }
            }

            if (ptsChest.Count < 16 || maxZ < -900f) return false;

            // Mound center inside the breast front dome
            Vector3 moundCenter = new Vector3(
                Mathf.Lerp(rootChest.x, outerExtX, 0.25f),
                Mathf.Lerp(minY, maxY, 0.46f),
                Mathf.Lerp(rootChest.z, maxZ, 0.48f)
            );

            float el = socketElevationDeg * Mathf.Deg2Rad;
            float az = socketAzimuthOutDeg * Mathf.Deg2Rad;
            Vector3 dirChest = new Vector3(
                outSign * Mathf.Cos(el) * Mathf.Sin(az),
                Mathf.Sin(el),
                Mathf.Cos(el) * Mathf.Cos(az)
            ).normalized;

            // Score all breast skin vertices along the desired front-outer underside ray
            const int TopK = 8;
            var bestScores = new float[TopK];
            var bestIdx = new int[TopK];
            for (int k = 0; k < TopK; k++) { bestScores[k] = -999f; bestIdx[k] = -1; }

            for (int i = 0; i < ptsChest.Count; i++)
            {
                Vector3 v = ptsChest[i] - moundCenter;
                float r = v.magnitude;
                if (r < 0.015f) continue;
                float align = Vector3.Dot(v / r, dirChest);
                if (align < 0.55f) continue;
                // Favor exact angular alignment AND outermost skin surface along dirChest
                float score = align * 4.0f + r * 2.5f;
                int minSlot = 0;
                for (int k = 1; k < TopK; k++) if (bestScores[k] < bestScores[minSlot]) minSlot = k;
                if (score > bestScores[minSlot])
                {
                    bestScores[minSlot] = score;
                    bestIdx[minSlot] = i;
                }
            }

            Vector3 sumP = Vector3.zero, sumN = Vector3.zero;
            int cnt = 0;
            for (int k = 0; k < TopK; k++)
            {
                int idx = bestIdx[k];
                if (idx < 0) continue;
                sumP += ptsChest[idx];
                Vector3 n = nrmsChest[idx];
                if (Vector3.Dot(n, dirChest) < 0f) n = -n;
                sumN += n;
                cnt++;
            }
            if (cnt == 0) return false;

            Vector3 contactChest = sumP / cnt;
            Vector3 meshNormalChest = sumN.sqrMagnitude > 1e-6f ? sumN.normalized : dirChest;
            // Smoothly blend actual mesh surface normal (75%) with radial dome normal (25%) for clean cupping
            Vector3 smoothNormalChest = (meshNormalChest * 0.75f + dirChest * 0.25f).normalized;

            Vector3 contactWorld = _chest.TransformPoint(contactChest);
            Vector3 normalWorld = _chest.TransformDirection(smoothNormalChest).normalized;

            posLocalBreast = breastBone.InverseTransformPoint(contactWorld);
            normalLocalBreast = breastBone.InverseTransformDirection(normalWorld).normalized;

            // Cache uniformly sampled breast surface points & outward normals in breastBone local space
            // (w >= 0.45f, bit-identical for Palm / Ulnar Heel / 4-finger conformance!).
            {
                int stride = Mathf.Max(1, ptsChest.Count / 800);
                var spList = new List<Vector3>(ptsChest.Count / stride + 2);
                var snList = new List<Vector3>(ptsChest.Count / stride + 2);
                for (int i = 0; i < ptsChest.Count; i += stride)
                {
                    Vector3 pW = _chest.TransformPoint(ptsChest[i]);
                    Vector3 nC = nrmsChest[i];
                    Vector3 radialC = ptsChest[i] - moundCenter;
                    if (radialC.sqrMagnitude > 1e-6f && Vector3.Dot(nC, radialC) < 0f) nC = -nC;
                    Vector3 nW = _chest.TransformDirection(nC).normalized;
                    spList.Add(breastBone.InverseTransformPoint(pW));
                    snList.Add(breastBone.InverseTransformDirection(nW).normalized);
                }
                surfPtsLocalBreast = spList.ToArray();
                surfNrmsLocalBreast = snList.ToArray();
            }

            // Separately cache exact 2-bone LBS breast surface (w >= 0.25f, breastBone vs breastBone.parent/torso)
            // EXCLUSIVELY for thumb conformance, so thumb tip on the upper breast slope (w=0.25..0.90) hugs the
            // actual skinned breast mesh without affecting palm or 4-finger fit!
            {
                Transform anchorTorso = breastBone.parent != null ? breastBone.parent : _chest;
                int totalSurf = surfAllChest.Count;
                int stride = Mathf.Max(1, totalSurf / 960);
                var spList = new List<Vector3>(totalSurf / stride + 2);
                var snList = new List<Vector3>(totalSurf / stride + 2);
                var tpList = new List<Vector3>(totalSurf / stride + 2);
                var tnList = new List<Vector3>(totalSurf / stride + 2);
                var wtList = new List<float>(totalSurf / stride + 2);
                for (int i = 0; i < totalSurf; i += stride)
                {
                    Vector3 pW = _chest.TransformPoint(surfAllChest[i]);
                    Vector3 nC = surfAllNrmsChest[i];
                    Vector3 radialC = surfAllChest[i] - moundCenter;
                    if (radialC.sqrMagnitude > 1e-6f && Vector3.Dot(nC, radialC) < 0f) nC = -nC;
                    Vector3 nW = _chest.TransformDirection(nC).normalized;
                    spList.Add(breastBone.InverseTransformPoint(pW));
                    snList.Add(breastBone.InverseTransformDirection(nW).normalized);
                    tpList.Add(anchorTorso.InverseTransformPoint(pW));
                    tnList.Add(anchorTorso.InverseTransformDirection(nW).normalized);
                    wtList.Add(surfAllWts[i]);
                }
                thumbSurfPtsLocalBreast = spList.ToArray();
                thumbSurfNrmsLocalBreast = snList.ToArray();
                thumbSurfPtsLocalTorso = tpList.ToArray();
                thumbSurfNrmsLocalTorso = tnList.ToArray();
                thumbSurfBreastWts = wtList.ToArray();
            }

            // Also calibrate dedicated outer-lower-front Forearm Cradle contact point & outward normal on the same mesh
            {
                float cEl = forearmCradleElevationDeg * Mathf.Deg2Rad;
                float cAz = forearmCradleAzimuthOutDeg * Mathf.Deg2Rad;
                Vector3 cDirChest = new Vector3(
                    outSign * Mathf.Cos(cEl) * Mathf.Sin(cAz),
                    Mathf.Sin(cEl),
                    Mathf.Cos(cEl) * Mathf.Cos(cAz)
                ).normalized;

                var cScores = new float[TopK];
                var cIdx = new int[TopK];
                for (int k = 0; k < TopK; k++) { cScores[k] = -999f; cIdx[k] = -1; }
                for (int i = 0; i < ptsChest.Count; i++)
                {
                    Vector3 v = ptsChest[i] - moundCenter;
                    float r = v.magnitude;
                    if (r < 0.015f) continue;
                    float align = Vector3.Dot(v / r, cDirChest);
                    if (align < 0.50f) continue;
                    float sc = align * 4.0f + r * 2.5f;
                    int minSlot = 0;
                    for (int k = 1; k < TopK; k++) if (cScores[k] < cScores[minSlot]) minSlot = k;
                    if (sc > cScores[minSlot]) { cScores[minSlot] = sc; cIdx[minSlot] = i; }
                }
                Vector3 cSumP = Vector3.zero, cSumN = Vector3.zero;
                int cCnt = 0;
                for (int k = 0; k < TopK; k++)
                {
                    int idx = cIdx[k];
                    if (idx < 0) continue;
                    cSumP += ptsChest[idx];
                    Vector3 n = nrmsChest[idx];
                    if (Vector3.Dot(n, cDirChest) < 0f) n = -n;
                    cSumN += n;
                    cCnt++;
                }
                if (cCnt > 0)
                {
                    Vector3 cChest = cSumP / cCnt;
                    Vector3 cP = _chest.TransformPoint(cChest);
                    Vector3 cN = _chest.TransformDirection(((cSumN.sqrMagnitude > 1e-6f ? cSumN.normalized : cDirChest) * 0.72f + cDirChest * 0.28f).normalized).normalized;
                    cradlePosLocalBreast = breastBone.InverseTransformPoint(cP);
                    cradleNormalLocalBreast = breastBone.InverseTransformDirection(cN).normalized;
                    moundCenterLocalBreast = breastBone.InverseTransformPoint(_chest.TransformPoint(moundCenter));
                    // True calibrated 3D mound radius from moundCenter to the lower-outer skin surface!
                    moundRadiusMeters = Mathf.Clamp(Vector3.Distance(cChest, moundCenter), 0.045f, 0.140f);
                }
                else
                {
                    cradlePosLocalBreast = posLocalBreast;
                    cradleNormalLocalBreast = normalLocalBreast;
                    moundCenterLocalBreast = breastBone.InverseTransformPoint(_chest.TransformPoint(moundCenter));
                    moundRadiusMeters = Mathf.Clamp(Vector3.Distance(contactChest, moundCenter), 0.045f, 0.140f);
                }

                // Calibrate exact lowest breast underside skin band (where horizontal folded forearms support the breast!)
                Vector3 botSum = Vector3.zero;
                int botCnt = 0;
                float botBandY = minY + 0.012f;
                for (int i = 0; i < ptsChest.Count; i++)
                {
                    Vector3 cp = ptsChest[i];
                    if (cp.y <= botBandY && cp.z > rootChest.z + 0.010f)
                    {
                        botSum += cp;
                        botCnt++;
                    }
                }
                Vector3 underShelfChest = botCnt > 0
                    ? (botSum / botCnt)
                    : new Vector3(moundCenter.x, minY, moundCenter.z);
                if (trueMinY < 900f) underShelfChest.y = Mathf.Min(underShelfChest.y, trueMinY);
                underShelfLocalBreast = breastBone.InverseTransformPoint(_chest.TransformPoint(underShelfChest));
                Vector3 outerWallChest = new Vector3(outerExtX, moundCenter.y, moundCenter.z);
                outerWallLocalBreast = breastBone.InverseTransformPoint(_chest.TransformPoint(outerWallChest));
            }

            // Project exact natural ThumbIntermediate & ThumbDistal contact points onto the ACTUAL breast mesh!
            // Uses the exact contact palm pose at rest -> guarantees thumb opens naturally (~24 deg from index,
            // NOT sticking straight up!) and hugs the exact Cow0/Cow100/PlusXL breast contour at 0mm skin contact!
            if (_palmFrameCached && thumbProxInHand.sqrMagnitude > 1e-7f)
            {
                Vector3 targetPalmInner = -normalWorld;
                Vector3 hintChest = new Vector3(-outSign * Mathf.Abs(fingerTangentHintChestL.x), fingerTangentHintChestL.y, fingerTangentHintChestL.z);
                Vector3 targetFinger = Vector3.ProjectOnPlane(_chest.TransformDirection(hintChest), normalWorld).normalized;
                Vector3 targetRadial = isLeft
                    ? Vector3.Cross(targetFinger, targetPalmInner).normalized
                    : Vector3.Cross(targetPalmInner, targetFinger).normalized;

                Quaternion qLocal = Quaternion.LookRotation(fingerLocal, palmInnerLocal);
                Quaternion qWorld = Quaternion.LookRotation(targetFinger, targetPalmInner);
                Quaternion targetHandRot = qWorld * Quaternion.Inverse(qLocal);
                Vector3 desiredSkin = contactWorld + normalWorld * contactSkinClearanceMeters;
                Vector3 targetWristW = desiredSkin - (targetHandRot * palmSkinLocal);
                Vector3 thumbProxW = targetWristW + (targetHandRot * thumbProxInHand);
                Vector3 thumbProxChest = _chest.InverseTransformPoint(thumbProxW);

                float spreadRad = thumbNaturalSpreadDeg * Mathf.Deg2Rad;
                Vector3 naturalThumbDirW = (targetFinger * Mathf.Cos(spreadRad) + targetRadial * Mathf.Sin(spreadRad)).normalized;
                Vector3 naturalThumbDirChest = _chest.InverseTransformDirection(naturalThumbDirW).normalized;

                // Helper: snap a candidate Chest-space point onto the exact closest breast skin vertex + smooth normal
                void SnapToBreastSkin(Vector3 queryChest, out Vector3 snappedChest, out Vector3 snappedNrmChest)
                {
                    float bestD2 = float.MaxValue;
                    int bestIdx = 0;
                    for (int i = 0; i < ptsChest.Count; i++)
                    {
                        float d2 = (ptsChest[i] - queryChest).sqrMagnitude;
                        if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
                    }
                    // Smooth average over vertices within 10mm of closest point for silky normal stability
                    Vector3 sP = Vector3.zero, sN = Vector3.zero; int c = 0;
                    Vector3 anchor = ptsChest[bestIdx];
                    for (int i = 0; i < ptsChest.Count; i++)
                    {
                        if ((ptsChest[i] - anchor).sqrMagnitude <= 0.010f * 0.010f)
                        {
                            sP += ptsChest[i];
                            Vector3 nn = nrmsChest[i];
                            if (Vector3.Dot(nn, ptsChest[i] - moundCenter) < 0f) nn = -nn;
                            sN += nn;
                            c++;
                        }
                    }
                    snappedChest = c > 0 ? sP / c : anchor;
                    snappedNrmChest = sN.sqrMagnitude > 1e-6f ? sN.normalized : (snappedChest - moundCenter).normalized;
                }

                // 1. ThumbIntermediate target: thumbLenPI along naturalThumbDir, snapped flush onto breast skin (+clearance)!
                Vector3 qInterChest = thumbProxChest + naturalThumbDirChest * thumbLenPI;
                SnapToBreastSkin(qInterChest, out Vector3 surfInterChest, out Vector3 nrmInterChest);
                Vector3 interTargetChest = surfInterChest + nrmInterChest * thumbSkinClearanceMeters;

                // 2. ThumbDistal target: continue smoothly tangent along breast curve from interTargetChest by thumbLenID!
                Vector3 tangentDirChest = Vector3.ProjectOnPlane(naturalThumbDirChest, nrmInterChest);
                if (tangentDirChest.sqrMagnitude < 1e-6f) tangentDirChest = naturalThumbDirChest;
                tangentDirChest.Normalize();
                Vector3 qDistChest = interTargetChest + tangentDirChest * thumbLenID;
                SnapToBreastSkin(qDistChest, out Vector3 surfDistChest, out Vector3 nrmDistChest);
                Vector3 distTargetChest = surfDistChest + nrmDistChest * (thumbSkinClearanceMeters * 0.85f);

                // 3. ACTUAL Thumbnail Tip target (~20mm beyond ThumbDistal knuckle): bends the nail joint (ThumbDistal)
                //    inward along the curved breast surface so the thumbnail tip sits 0mm flush instead of floating tangent!
                Vector3 distTanChest = Vector3.ProjectOnPlane(tangentDirChest, nrmDistChest);
                if (distTanChest.sqrMagnitude < 1e-6f) distTanChest = tangentDirChest;
                distTanChest.Normalize();
                float tipLen = Mathf.Max(0.018f, thumbLenID * 0.88f);
                Vector3 qTipChest = distTargetChest + distTanChest * tipLen;
                SnapToBreastSkin(qTipChest, out Vector3 surfTipChest, out Vector3 nrmTipChest);
                Vector3 tipTargetChest = surfTipChest + nrmTipChest * (thumbSkinClearanceMeters * 0.55f);

                thInterPosLocal = breastBone.InverseTransformPoint(_chest.TransformPoint(interTargetChest));
                thInterNrmLocal = breastBone.InverseTransformDirection(_chest.TransformDirection(nrmInterChest)).normalized;
                thDistPosLocal  = breastBone.InverseTransformPoint(_chest.TransformPoint(distTargetChest));
                thDistNrmLocal  = breastBone.InverseTransformDirection(_chest.TransformDirection(nrmDistChest)).normalized;
                thTipPosLocal   = breastBone.InverseTransformPoint(_chest.TransformPoint(tipTargetChest));
                thTipNrmLocal   = breastBone.InverseTransformDirection(_chest.TransformDirection(nrmTipChest)).normalized;
                hasThumbTargets = true;
            }
            return true;
        }

        private void BuildFallbackEllipsoidSocket(
            Transform breastBone, float outSign,
            out Vector3 posLocalBreast, out Vector3 normalLocalBreast)
        {
            float rad = Mathf.Max(0.045f, softBody.rigTuning.collisionRadius);
            float len = Mathf.Max(0.10f, softBody.rigTuning.springLength);
            Vector3 rootChest = _chest.InverseTransformPoint(breastBone.position);
            Vector3 moundCenter = rootChest + new Vector3(outSign * rad * 0.15f, -rad * 0.15f, len * 0.48f);

            float el = socketElevationDeg * Mathf.Deg2Rad;
            float az = socketAzimuthOutDeg * Mathf.Deg2Rad;
            Vector3 dirChest = new Vector3(
                outSign * Mathf.Cos(el) * Mathf.Sin(az),
                Mathf.Sin(el),
                Mathf.Cos(el) * Mathf.Cos(az)
            ).normalized;

            Vector3 contactChest = moundCenter + dirChest * rad;
            posLocalBreast = breastBone.InverseTransformPoint(_chest.TransformPoint(contactChest));
            normalLocalBreast = breastBone.InverseTransformDirection(_chest.TransformDirection(dirChest)).normalized;
        }

        public void SetInteractionTargets(
            float bodyFitWeight,
            float selfGrabWeight,
            float squeezeStrength,
            float liftFollowGain,
            float blendSpeed = 10f,
            float palmAdhesion = 1.0f,
            float underLiftMeters = 0.016f,
            CleavageSocketMode socketMode = CleavageSocketMode.None)
        {
            targetBodyFitWeight = Mathf.Clamp01(bodyFitWeight);
            targetSelfGrabWeight = Mathf.Clamp01(selfGrabWeight);
            targetSqueezeStrength = Mathf.Clamp(squeezeStrength, 0f, 1.5f);
            targetLiftFollowGain = Mathf.Clamp(liftFollowGain, 0f, 2.5f);
            targetPalmAdhesion = Mathf.Clamp(palmAdhesion, 0f, 1.5f);
            targetUnderLiftMeters = Mathf.Clamp(underLiftMeters, 0f, 0.045f);
            weightBlendSpeed = Mathf.Clamp(blendSpeed, 1f, 30f);
            ActiveCleavageSocketMode = socketMode;
        }

        public void SetJointAngleOverrides(bool enabled, float wristDorsiflexDeg, float wristYawDeg, float wristRollDeg, float shoulderPoleDeg)
        {
            _hasJointAngleOverrides = enabled;
            _ovrWristDorsiflexDeg = wristDorsiflexDeg;
            _ovrWristYawDeg = wristYawDeg;
            _ovrWristRollDeg = wristRollDeg;
            _ovrShoulderPoleDeg = shoulderPoleDeg;
        }

        public void ClearJointAngleOverrides()
        {
            _hasJointAngleOverrides = false;
        }

        public void SetContactModeOverride(bool enabled, HandContactMode mode)
        {
            _hasContactModeOverride = enabled;
            _ovrContactMode = mode;
        }

        public void ClearContactModeOverride()
        {
            _hasContactModeOverride = false;
        }

        public void GetForearmSegmentWorld(bool isLeft, out Vector3 elbowPos, out Vector3 wristPos)
        {
            if (!_bonesCached) CacheReferences();
            Transform lo = isLeft ? _lLowerArm : _rLowerArm;
            Transform hd = isLeft ? _lHand : _rHand;
            elbowPos = lo != null ? lo.position : transform.position;
            wristPos = hd != null ? hd.position : elbowPos;
        }

        public void ResetWeightsImmediate(
            float bodyFitWeight = 0f,
            float selfGrabWeight = 0f,
            float squeezeStrength = 0.75f,
            float liftFollowGain = 1.05f,
            float palmAdhesion = 1.0f,
            float underLiftMeters = 0.016f)
        {
            targetBodyFitWeight = CurrentBodyFitWeight = Mathf.Clamp01(bodyFitWeight);
            targetSelfGrabWeight = CurrentSelfGrabWeight = Mathf.Clamp01(selfGrabWeight);
            targetSqueezeStrength = CurrentSqueezeStrength = Mathf.Clamp(squeezeStrength, 0f, 1.5f);
            targetLiftFollowGain = CurrentLiftFollowGain = Mathf.Clamp(liftFollowGain, 0f, 2.5f);
            targetPalmAdhesion = CurrentPalmAdhesion = Mathf.Clamp(palmAdhesion, 0f, 1.5f);
            targetUnderLiftMeters = CurrentUnderLiftMeters = Mathf.Clamp(underLiftMeters, 0f, 0.045f);
            _hasSmoothPalmFitL = false;
            _hasSmoothPalmFitR = false;
        }

        public Vector3 GetLeftPalmWorldPosition()
        {
            if (!_bonesCached) CacheReferences();
            if (_lHand == null) return transform.position;
            return _palmFrameCached ? _lHand.TransformPoint(_lPalmSkinLocal)
                : (_lMidProx != null ? Vector3.Lerp(_lHand.position, _lMidProx.position, palmContactFraction) : _lHand.position);
        }

        public Vector3 GetRightPalmWorldPosition()
        {
            if (!_bonesCached) CacheReferences();
            if (_rHand == null) return transform.position;
            return _palmFrameCached ? _rHand.TransformPoint(_rPalmSkinLocal)
                : (_rMidProx != null ? Vector3.Lerp(_rHand.position, _rMidProx.position, palmContactFraction) : _rHand.position);
        }

        public Vector3 GetLeftPalmInnerNormalWorld()
        {
            if (!_bonesCached || !_palmFrameCached) CacheReferences();
            return _lHand != null ? _lHand.TransformDirection(_lPalmInnerLocal).normalized : Vector3.right;
        }

        public Vector3 GetRightPalmInnerNormalWorld()
        {
            if (!_bonesCached || !_palmFrameCached) CacheReferences();
            return _rHand != null ? _rHand.TransformDirection(_rPalmInnerLocal).normalized : Vector3.left;
        }

        private void LateUpdate()
        {
            StepHandFit(Time.deltaTime);
        }

        /// <summary>
        /// Pass 1 (Pre-SoftBody, Order 11500):
        /// Reads the clean unmodified Animator clip hand motion (zero feedback loop!) and pushes
        /// DC+AC Under-Cup Support Lift intent into SoftBodyBreastController.
        /// (In OpenLoopOffsetAndAngles mode, applies manual offset & wrist/shoulder angles here.)
        /// </summary>
        public void StepHandFit(float rawDt)
        {
            if (!_bonesCached || softBody == null || _chest == null) CacheReferences();
            if (!_bonesCached || softBody == null || _chest == null) return;

            float dt = Mathf.Clamp(rawDt, 1e-4f, 0.05f);
            _lastStepDt = dt;
            float alpha = 1f - Mathf.Exp(-weightBlendSpeed * dt);
            CurrentBodyFitWeight = Mathf.Lerp(CurrentBodyFitWeight, targetBodyFitWeight, alpha);
            CurrentSelfGrabWeight = Mathf.Lerp(CurrentSelfGrabWeight, targetSelfGrabWeight, alpha);
            CurrentSqueezeStrength = Mathf.Lerp(CurrentSqueezeStrength, targetSqueezeStrength, alpha);
            CurrentLiftFollowGain = Mathf.Lerp(CurrentLiftFollowGain, targetLiftFollowGain, alpha);
            CurrentPalmAdhesion = Mathf.Lerp(CurrentPalmAdhesion, targetPalmAdhesion, alpha);
            CurrentUnderLiftMeters = Mathf.Lerp(CurrentUnderLiftMeters, targetUnderLiftMeters, alpha);

            _rawClipWristWorldL = _lHand.position;
            _rawClipWristWorldR = _rHand.position;

            // Feed clean unmodified clip cradle trajectory to SoftBodyBreastController (order 12000).
            // In ForearmCradleHug mode, give oversized PlusXL (collisionRadius > 0.080m) extra gentle under-cradle lift
            // so the folded arms visibly cradle & lift PlusXL up from underneath with zero breast or plug clipping!
            bool isArmHug = ActiveContactMode == HandContactMode.ForearmCradleHug;
            bool isLatSqueeze = ActiveContactMode == HandContactMode.LateralArmSqueeze;
            Vector3 grabPosL = (isArmHug && _lLowerArm != null && _lHand != null)
                ? Vector3.Lerp(_lLowerArm.position, _lHand.position, 0.55f)
                : (isLatSqueeze && _lLowerArm != null && _lHand != null)
                    ? Vector3.Lerp(_lLowerArm.position, _lHand.position, 0.46f)
                    : GetLeftPalmWorldPosition();
            Vector3 grabPosR = (isArmHug && _rLowerArm != null && _rHand != null)
                ? Vector3.Lerp(_rLowerArm.position, _rHand.position, 0.55f)
                : (isLatSqueeze && _rLowerArm != null && _rHand != null)
                    ? Vector3.Lerp(_rLowerArm.position, _rHand.position, 0.46f)
                    : GetRightPalmWorldPosition();

            float xlCradleLift = 0f, xlCradlePitch = 0f, armInwardGather = 0f, armInwardYaw = 0f, armMinSepScale = 1.0f, armLatSqueeze = 0f;
            if ((isArmHug || isLatSqueeze) && softBody != null)
            {
                // Big100_Cow0 = 0.060m (cow=0), Big100_Cow100 = 0.068m (cow=100), Cow100_PlusXL = 0.082m (xlT=1)
                float xlT = Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f);
                float cowT = Mathf.Clamp01(softBody.rigTuning.breastsCowWeight / 100f);
                if (isArmHug)
                {
                    // PlusXL only: allow breasts to sit lower inside the widened wrist-grip arm cradle so plug tip
                    // exposure matches Big100_Cow0 / Big100_Cow100 (Cow0/Cow100 stay 0 unless supine-partner lift/pump enabled!)
                    float nonXl = 1f - xlT;
                    float pressModeT = (_forearmCradleSupinePartnerMode && _forearmCradlePressInM > 1e-4f) ? 1f : nonXl;
                    float dynPump01 = (_forearmCradleSupinePartnerMode && pressModeT > 0.01f) ? _forearmCradlePumpPhase01 : 0f;
                    float dynPumpLiftM = _forearmCradlePumpLiftM * dynPump01 * pressModeT;
                    float dynPumpPitchDeg = (_forearmCradlePumpLiftM * 420f) * dynPump01 * pressModeT;
                    xlCradleLift  = (0.0010f * xlT + (_forearmCradleSupinePartnerMode ? (_forearmCradleExtraLiftM + dynPumpLiftM) : 0f)) * CurrentBodyFitWeight;
                    xlCradlePitch = (5.0f * xlT + dynPumpPitchDeg) * CurrentBodyFitWeight;
                    // Variant-calibrated inward cleavage adhesion (lateral squeeze flattening + strong inward yaw + unlocked minSepScale):
                    //   Flattens lateral equator width & plumps forward fullness while swinging front domes inward into a snug
                    //   ~1..2mm vertical cleavage seam across all 3 variants with ZERO visible overlap!
                    float baseGather = Mathf.Lerp(-0.0068f, 0.0005f, cowT);
                    float baseYaw    = Mathf.Lerp(18.5f, 16.0f, cowT);
                    float baseMinSep = Mathf.Lerp(0.874f, 0.928f, cowT);
                    float baseLatSq  = Mathf.Lerp(0.054f, 0.088f, cowT);
                    armInwardGather = Mathf.Lerp(baseGather, -0.0110f, xlT) * CurrentBodyFitWeight;
                    armInwardYaw    = Mathf.Lerp(baseYaw, 17.6f, xlT) * CurrentBodyFitWeight;
                    armMinSepScale  = Mathf.Lerp(1.0f, Mathf.Lerp(baseMinSep, 0.965f, xlT), CurrentBodyFitWeight);
                    armLatSqueeze   = Mathf.Lerp(baseLatSq, 0.135f, xlT) * CurrentBodyFitWeight;
                }
                else
                {
                    // LateralArmSqueeze ("hasami"): arms press breasts inward from the outer flanks (no forearm underneath).
                    // Balanced lift + snug lateral inward cleavage adhesion across Cow0 / Cow100 / PlusXL (Strain <= 1.30x, CrossVerts = 0).
                    float pumpLiftM = 0f;
                    float pumpPitchDeg = 0f;
                    if (_lateralSqueezePumpSpanM > 1e-4f)
                    {
                        float pumpSigned = Mathf.Lerp(-0.55f, 0.45f, _lateralSqueezePumpPhase01);
                        pumpLiftM = pumpSigned * _lateralSqueezePumpSpanM * 0.72f;
                        pumpPitchDeg = pumpSigned * (_lateralSqueezePumpSpanM * 360f);
                        Vector3 upShift = (_chest != null ? _chest.up : Vector3.up) * (pumpSigned * _lateralSqueezePumpSpanM * 1.15f * CurrentBodyFitWeight);
                        grabPosL += upShift;
                        grabPosR += upShift;
                    }
                    xlCradleLift  = (Mathf.Lerp(Mathf.Lerp(0.0030f, 0.0020f, cowT), 0.0015f, xlT) + pumpLiftM) * CurrentBodyFitWeight;
                    xlCradlePitch = (Mathf.Lerp(Mathf.Lerp(4.5f, 3.5f, cowT), 5.0f, xlT) + pumpPitchDeg) * CurrentBodyFitWeight;
                    float baseGather = Mathf.Lerp(-0.0072f, -0.0025f, cowT);
                    float baseYaw    = Mathf.Lerp(19.5f, 16.5f, cowT);
                    float baseMinSep = Mathf.Lerp(0.876f, 0.928f, cowT);
                    float baseLatSq  = Mathf.Lerp(0.072f, 0.088f, cowT);
                    armInwardGather = Mathf.Lerp(baseGather, -0.0095f, xlT) * CurrentBodyFitWeight;
                    armInwardYaw    = Mathf.Lerp(baseYaw, 18.0f, xlT) * CurrentBodyFitWeight;
                    armMinSepScale  = Mathf.Lerp(1.0f, Mathf.Lerp(baseMinSep, 0.962f, xlT), CurrentBodyFitWeight);
                    armLatSqueeze   = Mathf.Lerp(baseLatSq, 0.138f, xlT) * CurrentBodyFitWeight;
                }
            }
            else if (_chest != null && _chest.forward.y > 0.65f && softBody != null)
            {
                // Supine-only medial breast-to-breast cleavage adhesion (strictly gated on _chest.forward.y > 0.65 ->
                // 100% bit-identical for all 18 upright/Kneel/Seiza/AllFours states!).
                // Variant-calibrated firm medial press + front-dome inward yaw so breasts press tightly together around the cleavage across Cow0 / Cow100 / PlusXL.
                float xlT = Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f);
                float cowT = Mathf.Clamp01(softBody.rigTuning.breastsCowWeight / 100f);
                float baseGather = Mathf.Lerp(0.0105f, 0.0065f, cowT);
                float baseYaw    = Mathf.Lerp(18.5f, 15.5f, cowT);
                float baseMinSep = Mathf.Lerp(0.67f, 0.72f, cowT);
                float baseLatSq  = Mathf.Lerp(0.092f, 0.108f, cowT);
                armInwardGather = Mathf.Lerp(baseGather, 0.0125f, xlT) * CurrentBodyFitWeight;
                armInwardYaw    = Mathf.Lerp(baseYaw, 18.5f, xlT) * CurrentBodyFitWeight;
                armMinSepScale  = Mathf.Lerp(1.0f, Mathf.Lerp(baseMinSep, 0.69f, xlT), CurrentBodyFitWeight);
                armLatSqueeze   = Mathf.Lerp(baseLatSq, 0.145f, xlT) * CurrentBodyFitWeight;
            }

            if (_extBreastGatherOverrideEnabled)
            {
                float gw = _extBreastGatherIgnoreBodyFit ? 1.0f : CurrentBodyFitWeight;
                armInwardGather = _extBreastInwardGatherMeters * gw;
                armInwardYaw    = _extBreastInwardYawDeg * gw;
                armMinSepScale  = Mathf.Lerp(1.0f, _extBreastMinSepScale, gw);
                armLatSqueeze   = _extBreastLateralSqueeze * gw;
            }

            _lastLatArmInwardYawDeg = armInwardYaw;
            _lastLatArmLatSqueeze = armLatSqueeze;
            softBody.linkedHandRig = this;
            softBody.SetLateralArmSqueezeFollowBoost(isLatSqueeze);
            softBody.SetForearmCradlePhaseSync(isArmHug);
            softBody.SetExtraUnderSupportCradle(xlCradleLift, xlCradlePitch, armInwardGather, armInwardYaw, armMinSepScale, armLatSqueeze, _extBreastGatherOverrideEnabled && _extBreastPreserveLateralVolume);
            softBody.SetSelfHandGrabInput(
                CurrentSelfGrabWeight,
                grabPosL,
                grabPosR,
                CurrentSqueezeStrength,
                CurrentLiftFollowGain,
                CurrentPalmAdhesion,
                CurrentUnderLiftMeters);

            if (ActiveContactMode == HandContactMode.OpenLoopOffsetAndAngles)
            {
                ApplyOpenLoopOffsetMode();
            }
        }

        /// <summary>
        /// Pass 3 (Post-SoftBody callback, invoked automatically at the end of SoftBodyBreastController.StepSoftBody):
        /// Evaluates the LIVE deformed breast underside socket & surface normal, and either:
        ///   - BreastSurfaceSocketIK: aligns palm normal + thumbs flush onto the breast underside (0-frame lag)
        ///   - ForearmCradleHug: preserves the clip's natural crossed-forearm / clasped-hand silhouette while
        ///     auto-fitting forearm clearance across Cow0 / Cow100 / PlusXL and exposing forearm GPZ contact frames!
        /// </summary>
        public void StepPostSoftBodyContactIK()
        {
            HandContactMode activeMode = ActiveContactMode;
            if (activeMode != HandContactMode.BreastSurfaceSocketIK &&
                activeMode != HandContactMode.ForearmCradleHug &&
                activeMode != HandContactMode.LateralArmSqueeze) return;
            if (CurrentBodyFitWeight <= 1e-4f)
            {
                LastAppliedOffsetChestL = Vector3.zero;
                LastAppliedOffsetChestR = Vector3.zero;
                LastAppliedWristDorsiflexDeg = 0f;
                return;
            }
            if (!_bonesCached || !_palmFrameCached || softBody == null || _chest == null) CacheReferences();
            if (!_bonesCached || !_palmFrameCached || softBody == null || _chest == null) return;
            if (softBody.breastLeft == null || softBody.breastRight == null) return;
            if (!_socketCalibrated) CalibrateSurfaceSockets();

            float sPole = _hasJointAngleOverrides ? _ovrShoulderPoleDeg : shoulderElbowPoleOffsetDeg;

            if (activeMode == HandContactMode.ForearmCradleHug)
            {
                ApplyFoldedArmsUnderBreastIK(sPole);
            }
            else if (activeMode == HandContactMode.LateralArmSqueeze)
            {
                ApplyLateralArmSqueezeIK(sPole);
            }
            else
            {
                float wDorsi = _hasJointAngleOverrides ? _ovrWristDorsiflexDeg : wristDorsiflexOffsetDeg;
                if (_liveFingerConformEnabled) wDorsi += _liveFingerWristFlexDeg;
                float wYaw   = _hasJointAngleOverrides ? _ovrWristYawDeg : wristYawOffsetDeg;
                float wRoll  = _hasJointAngleOverrides ? _ovrWristRollDeg : wristRollOffsetDeg;
                LastAppliedWristDorsiflexDeg = wDorsi;

                ApplySideSurfaceContactIK(
                    true, -1f, softBody.breastLeft, _socketPosLocalL, _socketNormalLocalL,
                    _hasThumbTargetsL, _thInterPosLocalL, _thInterNrmLocalL, _thDistPosLocalL, _thDistNrmLocalL, _thTipPosLocalL, _thTipNrmLocalL,
                    _lShoulder, _lUpperArm, _lLowerArm, _lHand, _lFingerJoints, _lThumbProx, _lThumbInter, _lThumbDist,
                    _lFingerLocal, _lRadialLocal, _lPalmInnerLocal, _lPalmSkinLocal,
                    _lThProxAxisL, _lThProxPadL, _lThInterAxisL, _lThInterPadL, _lThDistAxisL, _lThDistPadL,
                    wDorsi, wYaw, wRoll, sPole, out Vector3 appliedOffChestL, out Vector3 livePosL, out Vector3 liveNrmL);

                ApplySideSurfaceContactIK(
                    false, +1f, softBody.breastRight, _socketPosLocalR, _socketNormalLocalR,
                    _hasThumbTargetsR, _thInterPosLocalR, _thInterNrmLocalR, _thDistPosLocalR, _thDistNrmLocalR, _thTipPosLocalR, _thTipNrmLocalR,
                    _rShoulder, _rUpperArm, _rLowerArm, _rHand, _rFingerJoints, _rThumbProx, _rThumbInter, _rThumbDist,
                    _rFingerLocal, _rRadialLocal, _rPalmInnerLocal, _rPalmSkinLocal,
                    _rThProxAxisL, _rThProxPadL, _rThInterAxisL, _rThInterPadL, _rThDistAxisL, _rThDistPadL,
                    wDorsi, wYaw, wRoll, sPole, out Vector3 appliedOffChestR, out _, out _);

                LastAppliedOffsetChestL = appliedOffChestL;
                LastAppliedOffsetChestR = appliedOffChestR;
                LastLiveContactWorldL = livePosL;
                LastLiveNormalWorldL = liveNrmL;
                LastPalmNormalWorldL = GetLeftPalmInnerNormalWorld();
            }

            // Pass 4 (GPZ/lilToon GPU Indentation & Flesh-Bulge Bridge):
            // Update GPZ_Touch (dimples + pixel normals) & GPZ_Squish (underside flattening + flesh spread)
            // immediately after final hand/arm poses are locked (0-frame lag in both PlayMode & Batchmode!).
            var gpzBridge = GetComponent<GPZOpenXRContactBridge>();
            if (gpzBridge != null && gpzBridge.isActiveAndEnabled)
            {
                if (ActiveCleavageSocketMode != CleavageSocketMode.None)
                {
                    gpzBridge.activeSocketMode = ActiveCleavageSocketMode;
                }
                gpzBridge.ApplyGPZContactsToRenderer();
            }
        }

        /// <summary>
        /// Folded-arms breast-support pose ("右手が左肘をつかみ、左手が右肘をつかむ"):
        ///   - Gently protracts/lowers collarbones so elbows comfortably clear the breast underside even on PlusXL
        ///   - Places Right Forearm horizontally right UNDERNEATH BOTH BREASTS with Right Hand wrapping cleanly
        ///     around the FRONT/OUTER surface of Left Elbow (orthogonal palm-in + finger-wrap, >= 5.5cm forearm-to-elbow clearance!)
        ///   - Stacks Left Forearm cleanly BELOW Right Forearm (~5.2cm separation -> zero forearm-to-forearm clipping!)
        ///     with Left Hand cupping cleanly UNDERNEATH/OUTSIDE Right Elbow (reusing original clip's natural fingers!)
        ///   - Sets GPZ_Squish press normal strictly along +_chest.up (Dir = -_chest.up, ZERO forward +Z toward nipples!)
        ///     so CraterVerts == 0 and TipHitVerts == 0 across ALL 3 body variants!
        /// </summary>
        private void ApplyFoldedArmsUnderBreastIK(float shoulderPoleDeg)
        {
            float w = CurrentBodyFitWeight;
            if (w <= 1e-4f) return;

            Transform bL = softBody.breastLeft;
            Transform bR = softBody.breastRight;

            Vector3 botW_L = bL.TransformPoint(_underShelfLocalL);
            Vector3 botW_R = bR.TransformPoint(_underShelfLocalR);
            Vector3 mndW_L = bL.TransformPoint(_moundCenterLocalL);
            Vector3 mndW_R = bR.TransformPoint(_moundCenterLocalR);

            Vector3 botC_L = _chest.InverseTransformPoint(botW_L);
            Vector3 botC_R = _chest.InverseTransformPoint(botW_R);
            Vector3 mndC_L = _chest.InverseTransformPoint(mndW_L);
            Vector3 mndC_R = _chest.InverseTransformPoint(mndW_R);

            // Explicitly align collarbones in Chest space (un-shrugging girl.vmd's +25 deg upward shoulder shrug!)
            // On Cow0/Cow100 supine-partner mode (nonXl=1), keep shoulders relaxed back against the chest (fwd=8 deg)
            // so folded arms press snugly into the lower-front breasts; on PlusXL (xlSizeT=1), preserve forward under-shelf cradle!
            float rawXlSizeT = softBody != null ? Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f) : 0f;
            bool supinePressAllVariants = _forearmCradleSupinePartnerMode && _forearmCradlePressInM > 1e-4f;
            float xlSizeT = supinePressAllVariants ? 0f : rawXlSizeT;
            float nonXl = 1f - xlSizeT;
            float pumpClavLiftDeg = (_forearmCradleSupinePartnerMode && nonXl > 0.01f)
                ? (_forearmCradlePumpLiftM * 450f) * _forearmCradlePumpPhase01 * nonXl
                : 0f;
            float clavDownDeg = _forearmCradleSupinePartnerMode
                ? Mathf.Lerp(Mathf.Max(2.0f, 10f - pumpClavLiftDeg), 16f, xlSizeT)
                : Mathf.Lerp(15f, 32f, xlSizeT);
            float clavFwdDeg  = _forearmCradleSupinePartnerMode
                ? (supinePressAllVariants ? Mathf.Lerp(4f, 18f, rawXlSizeT) : Mathf.Lerp(_forearmCradlePressInM > 1e-4f ? 4f : 12f, 34f, xlSizeT))
                : Mathf.Lerp(23f, 34f, xlSizeT);
            Quaternion origLShRot = _lShoulder != null ? _lShoulder.rotation : Quaternion.identity;
            Quaternion origRShRot = _rShoulder != null ? _rShoulder.rotation : Quaternion.identity;
            void AlignCollarbone(Transform shoulder, Transform upperArm, Quaternion origShRot, float outSign, float downDeg, float fwdDeg)
            {
                if (shoulder == null || upperArm == null) return;
                shoulder.rotation = origShRot;
                Vector3 curW = upperArm.position - shoulder.position;
                if (curW.sqrMagnitude < 1e-6f) return;
                float dR = downDeg * Mathf.Deg2Rad;
                float fR = fwdDeg * Mathf.Deg2Rad;
                Vector3 desC = new Vector3(
                    outSign * Mathf.Cos(dR) * Mathf.Cos(fR),
                    -Mathf.Sin(dR),
                    Mathf.Cos(dR) * Mathf.Sin(fR)
                ).normalized;
                Vector3 desW = _chest.TransformDirection(desC).normalized;
                Quaternion delta = Quaternion.FromToRotation(curW.normalized, desW);
                shoulder.rotation = Quaternion.Slerp(Quaternion.identity, delta, w) * origShRot;
            }
            AlignCollarbone(_lShoulder, _lUpperArm, origLShRot, -1f, clavDownDeg, clavFwdDeg);
            AlignCollarbone(_rShoulder, _rUpperArm, origRShRot, +1f, clavDownDeg, clavFwdDeg);

            Vector3 shC_L = _chest.InverseTransformPoint(_lUpperArm.position);
            Vector3 shC_R = _chest.InverseTransformPoint(_rUpperArm.position);

            float lenL1 = Vector3.Distance(_lUpperArm.position, _lLowerArm.position);
            float lenL2 = Vector3.Distance(_lLowerArm.position, _lHand.position);
            float lenR1 = Vector3.Distance(_rUpperArm.position, _rLowerArm.position);
            float lenR2 = Vector3.Distance(_rLowerArm.position, _rHand.position);
            float avgL2 = 0.5f * (lenL2 + lenR2);

            Vector3 origWristL = _lHand.position;
            Vector3 origWristR = _rHand.position;
            Quaternion origRotL = _lHand.rotation;
            Quaternion origRotR = _rHand.rotation;

            // Live breast underside / lower-front height:
            //   - Cow0/Cow100 supine-partner mode (nonXl=1): Right Forearm crosses snugly (+5mm) against the lower-front
            //     breast curve to PRESS breasts inward while lifting ("腕で胸を押さえつけながら持ち上げる") without slicing into the breast dome!
            //   - PlusXL (xlSizeT=1, nonXl=0): preserves the exact lower under-shelf cradle ("腕に胸を乗せて持ち上げる")!
            float breastBotY = Mathf.Min(botC_L.y, botC_R.y);
            float indentM = Mathf.Clamp(forearmIndentDepthMeters, 0.003f, 0.007f);
            float cowT_Y = softBody != null ? Mathf.Clamp01(softBody.rigTuning.breastsCowWeight / 100f) : 0f;
            float targetRightArmY = breastBotY + 0.0010f - 0.0120f * cowT_Y - 0.012f * xlSizeT
                + (_forearmCradleSupinePartnerMode ? (-0.002f * nonXl - (supinePressAllVariants ? 0.016f * rawXlSizeT : 0f)) : 0f);

            // Query live cleavage plug axis in Chest space so BOTH forearms clear the plug at midline (x = 0)
            // WITHOUT ever lifting the forearms upward into the breasts or pushing PlusXL wrists past the elbows!
            bool hasLivePlug = false;
            Vector3 pBaseC = Vector3.zero, pTipC = Vector3.up * 0.135f;
            float plugMargin = 0.012f - 0.005f * xlSizeT;
            float plugClearRad = 0.017f + 0.020f + plugMargin;
            var gpzPlugCheck = GetComponent<GPZOpenXRContactBridge>();
            if (!_forearmCradleSupinePartnerMode && gpzPlugCheck != null && gpzPlugCheck.worldPlugTransform != null && gpzPlugCheck.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Vector3 pBaseW = gpzPlugCheck.worldPlugTransform.position;
                Vector3 pTipW  = pBaseW + gpzPlugCheck.worldPlugTransform.forward * Mathf.Max(0.10f, gpzPlugCheck.plugLengthMeters);
                pBaseC = _chest.InverseTransformPoint(pBaseW);
                pTipC  = _chest.InverseTransformPoint(pTipW);
                plugClearRad = gpzPlugCheck.plugRadiusMeters + 0.020f + plugMargin;
                hasLivePlug = true;
            }

            float ComputeRequiredMidZForPlug(float armY)
            {
                if (!hasLivePlug) return Mathf.Max(botC_L.z, botC_R.z) + 0.014f;
                float tP = Mathf.Clamp01((armY - pBaseC.y) / Mathf.Max(0.02f, pTipC.y - pBaseC.y));
                Vector3 q = Vector3.Lerp(pBaseC, pTipC, tP);
                float belowM = Mathf.Max(0f, q.y - armY);
                float belowFrac = Mathf.SmoothStep(0f, 1f, belowM / (plugClearRad * 1.15f));
                float reqDz = Mathf.Lerp(plugClearRad, 0.014f, belowFrac);
                return q.z + reqDz;
            }

            // Elbow X span: matched to forearm length on Cow0/Cow100 so palms land directly on opposite elbows & fingers wrap around outer sides;
            // widened on PlusXL (wrist-side grip) so PlusXL's larger lowered breasts sit comfortably on top of the arm cradle!
            float maxBreastOuterX = Mathf.Max(Mathf.Abs(mndC_L.x), Mathf.Abs(mndC_R.x)) + 0.044f;
            float minElbowX = Mathf.Lerp(0.107f, 0.144f, xlSizeT);
            float maxElbowX = Mathf.Lerp(0.118f, 0.150f, xlSizeT);
            float targetElbowX = Mathf.Clamp(Mathf.Max(maxBreastOuterX + 0.032f * xlSizeT, avgL2 * Mathf.Lerp(0.625f, 0.85f, xlSizeT)), minElbowX, maxElbowX);
            if (_forearmCradleSupinePartnerMode && nonXl > 0.01f)
            {
                // Cow0/Cow100 (~24.4cm span): palms & fingers hug opposite elbows;
                // PlusXL (~26.4cm span): elbows widen to make space for lowered PlusXL breasts while both hands grip closer to opposite wrists!
                float gripElbowX = Mathf.Lerp(
                    Mathf.Clamp(0.5f * (avgL2 + 0.044f), 0.120f, 0.124f),
                    0.132f,
                    rawXlSizeT);
                targetElbowX = Mathf.Lerp(targetElbowX, gripElbowX, nonXl);
            }

            // 1. RIGHT ELBOW
            float rMinReachY = shC_R.y - lenR1 * (0.875f - 0.025f * xlSizeT);
            float rMaxReachY = _forearmCradleSupinePartnerMode ? (shC_R.y - lenR1 * 0.18f) : (shC_R.y - lenR1 * 0.42f);
            float rElbowY = Mathf.Clamp(targetRightArmY, rMinReachY, rMaxReachY);
            if (_forearmCradleSupinePartnerMode)
            {
                float stackOff = Mathf.Lerp(0.030f, 0.024f, xlSizeT);
                bool useDynamicPumpFloor = (nonXl > 0.01f && _forearmCradlePumpLiftM > 1e-5f) || (xlSizeT > 0.5f && _forearmCradleMinYWorld > 0f);
                if (!useDynamicPumpFloor || _forearmCradleBaseMinChestY < -900f || _forearmCradlePumpPhase01 < 0.002f)
                {
                    if (_forearmCradleMinYWorld > 0f)
                    {
                        Vector3 probeW = _chest.TransformPoint(new Vector3(0f, rElbowY - stackOff, Mathf.Max(botC_L.z, botC_R.z)));
                        if (probeW.y < _forearmCradleMinYWorld)
                        {
                            float liftC = (_forearmCradleMinYWorld - probeW.y) / Mathf.Max(0.45f, _chest.up.y);
                            rElbowY = Mathf.Clamp(rElbowY + liftC, rMinReachY, rMaxReachY);
                        }
                    }
                    if (useDynamicPumpFloor)
                        _forearmCradleBaseMinChestY = rElbowY;
                }
                if (useDynamicPumpFloor && _forearmCradleBaseMinChestY > -900f)
                {
                    float pumpArmChestY = _forearmCradlePumpLiftM * 1.05f * _forearmCradlePumpPhase01 * nonXl;
                    rElbowY = Mathf.Clamp(Mathf.Max(rElbowY, _forearmCradleBaseMinChestY + pumpArmChestY), rMinReachY, rMaxReachY);
                }
            }

            // Closed-loop collarbone retraction so both crossed forearms press snugly against the live lower-front breast dome
            // across the entire vertical pump cycle without stretching arm bones or altering L<->R hand-to-arm relative grip!
            if (_forearmCradleSupinePartnerMode && nonXl > 0.01f && _forearmCradlePressInM > 1e-4f &&
                _surfPtsLocalR != null && _surfPtsLocalR.Length > 0 && _rShoulder != null && _rUpperArm != null)
            {
                Matrix4x4 rBrToChest = _chest.worldToLocalMatrix * bR.localToWorldMatrix;
                float rBreastFrontZC = -999f;
                int brStride = Mathf.Max(1, _surfPtsLocalR.Length / 320);
                float maxSampleX = Mathf.Lerp(0.085f, 0.115f, rawXlSizeT);
                for (int bi = 0; bi < _surfPtsLocalR.Length; bi += brStride)
                {
                    Vector3 cp = rBrToChest.MultiplyPoint3x4(_surfPtsLocalR[bi]);
                    if (Mathf.Abs(cp.y - rElbowY) <= 0.024f && Mathf.Abs(cp.x) >= 0.018f && Mathf.Abs(cp.x) <= maxSampleX)
                    {
                        if (cp.z > rBreastFrontZC) rBreastFrontZC = cp.z;
                    }
                }
                if (rBreastFrontZC > -900f)
                {
                    float clavLen = Mathf.Max(0.055f, Vector3.Distance(_rShoulder.position, _rUpperArm.position));
                    int maxClavIters = rawXlSizeT > 0.5f ? 4 : 2;
                    float maxClavFwd = Mathf.Lerp(16f, 34f, rawXlSizeT);
                    for (int cIt = 0; cIt < maxClavIters; cIt++)
                    {
                        float rDyChk = rElbowY - shC_R.y;
                        float rHorizSqChk = Mathf.Max(0.0004f, lenR1 * lenR1 - rDyChk * rDyChk);
                        float rHorizRChk = Mathf.Sqrt(rHorizSqChk);
                        float rDxChk = Mathf.Clamp(targetElbowX - shC_R.x, -rHorizRChk * 0.90f, rHorizRChk * 0.90f);
                        float rElbZChk = shC_R.z + Mathf.Sqrt(Mathf.Max(0.0004f, rHorizSqChk - rDxChk * rDxChk));
                        // Right Forearm crosses Right Breast at t ~ 0.36 along ElR -> WrR (WrR.z ~ rElbZChk + 0.016m; forearm back-skin radius ~18.5mm)
                        float rForeInnerSkinZ = (rElbZChk + 0.0058f) - 0.0185f;
                        float targetSkinZ = rBreastFrontZC - _forearmCradlePressInM * nonXl;
                        float errZ = rForeInnerSkinZ - targetSkinZ;
                        if (Mathf.Abs(errZ) < 0.0004f) break;
                        clavFwdDeg = Mathf.Clamp(clavFwdDeg - (errZ / clavLen) * Mathf.Rad2Deg, -14f, maxClavFwd);
                        AlignCollarbone(_lShoulder, _lUpperArm, origLShRot, -1f, clavDownDeg, clavFwdDeg);
                        AlignCollarbone(_rShoulder, _rUpperArm, origRShRot, +1f, clavDownDeg, clavFwdDeg);
                        shC_L = _chest.InverseTransformPoint(_lUpperArm.position);
                        shC_R = _chest.InverseTransformPoint(_rUpperArm.position);
                        rMinReachY = shC_R.y - lenR1 * (0.875f - 0.025f * xlSizeT);
                        rMaxReachY = shC_R.y - lenR1 * 0.18f;
                        rElbowY = Mathf.Clamp(rElbowY, rMinReachY, rMaxReachY);
                    }
                }
            }
            float rDx = targetElbowX - shC_R.x;
            float rDy = rElbowY - shC_R.y;
            float rRemSq = lenR1 * lenR1 - rDx * rDx - rDy * rDy;
            float rMaxZ = shC_R.z + Mathf.Sqrt(Mathf.Max(0.0004f, rRemSq));
            float reqMidZR = ComputeRequiredMidZForPlug(rElbowY);
            float rElbowTargetZ = Mathf.Lerp(Mathf.Max(reqMidZR, 0.096f), 0.088f, xlSizeT);
            float rElbowZ = Mathf.Min(rMaxZ, rElbowTargetZ);
            Vector3 elC_R;
            if (_forearmCradleSupinePartnerMode)
            {
                float rHorizSq = Mathf.Max(0.0004f, lenR1 * lenR1 - rDy * rDy);
                float rHorizR = Mathf.Sqrt(rHorizSq);
                float rDxC = Mathf.Clamp(targetElbowX - shC_R.x, -rHorizR * 0.90f, rHorizR * 0.90f);
                float rDzSphere = Mathf.Sqrt(Mathf.Max(0.0004f, rHorizSq - rDxC * rDxC));
                elC_R = new Vector3(shC_R.x + rDxC, rElbowY, shC_R.z + rDzSphere);
            }
            else
            {
                elC_R = shC_R + (new Vector3(+targetElbowX, rElbowY, rElbowZ) - shC_R).normalized * lenR1;
            }

            // 2. LEFT ELBOW: Compactly stacked below Right Forearm (-3.0cm on Cow0/Cow100 supine partner mode; -2.4cm on PlusXL)
            float lMinReachY = shC_L.y - lenL1 * (0.905f - 0.035f * xlSizeT);
            float lMaxReachY = _forearmCradleSupinePartnerMode ? (shC_L.y - lenL1 * 0.24f) : (shC_L.y - lenL1 * 0.48f);
            float lStackY = _forearmCradleSupinePartnerMode ? Mathf.Lerp(0.030f, 0.024f, xlSizeT) : Mathf.Lerp(0.034f, 0.024f, xlSizeT);
            float lElbowY = Mathf.Clamp(elC_R.y - lStackY, lMinReachY, lMaxReachY);
            float lDx = -targetElbowX - shC_L.x;
            float lDy = lElbowY - shC_L.y;
            float lRemSq = lenL1 * lenL1 - lDx * lDx - lDy * lDy;
            float lMaxZ = shC_L.z + Mathf.Sqrt(Mathf.Max(0.0004f, lRemSq));
            float reqMidZL = ComputeRequiredMidZForPlug(lElbowY - 0.004f);
            float lElbowTargetZ = Mathf.Lerp(Mathf.Max(reqMidZL - 0.002f, elC_R.z - 0.010f), elC_R.z - 0.004f, xlSizeT);
            float lElbowZ = Mathf.Min(lMaxZ, lElbowTargetZ);
            Vector3 elC_L;
            if (_forearmCradleSupinePartnerMode)
            {
                float lHorizSq = Mathf.Max(0.0004f, lenL1 * lenL1 - lDy * lDy);
                float lHorizR = Mathf.Sqrt(lHorizSq);
                float lDxC = Mathf.Clamp(-targetElbowX - shC_L.x, -lHorizR * 0.90f, lHorizR * 0.90f);
                float lDzSphere = Mathf.Sqrt(Mathf.Max(0.0004f, lHorizSq - lDxC * lDxC));
                elC_L = new Vector3(shC_L.x + lDxC, lElbowY, shC_L.z + lDzSphere);
            }
            else
            {
                elC_L = shC_L + (new Vector3(-targetElbowX, lElbowY, lElbowZ) - shC_L).normalized * lenL1;
            }

            // 3. RIGHT WRIST & 4. LEFT WRIST:
            //    Cow0/Cow100 (rawXlSizeT=0): preserves exact approved elbow-hug targets (100% bit-identical!).
            //    PlusXL supine-press (rawXlSizeT=1): shifts both hands ~26% wrist-ward along opposite forearms so widened arms make room for lowered breasts!
            float xlForeGripT = supinePressAllVariants ? (0.26f * rawXlSizeT) : 0f;
            Vector3 lNonXlPrelimGoal = Vector3.Lerp(
                new Vector3(elC_R.x - 0.048f, elC_R.y - 0.037f, elC_R.z + 0.020f),
                new Vector3(elC_R.x - 0.088f, elC_R.y - 0.036f, elC_R.z + 0.022f),
                supinePressAllVariants ? rawXlSizeT : 0f);
            Vector3 wrC_L_prelimRef = elC_L + (Vector3.Lerp(lNonXlPrelimGoal, new Vector3(+0.016f, elC_R.y - 0.042f, elC_R.z + 0.034f), xlSizeT) - elC_L).normalized * (lenL2 * 0.992f);

            Vector3 qArmC_L = elC_L;
            Vector3 rWristGoalC;
            if (_forearmCradleSupinePartnerMode)
            {
                if (xlForeGripT > 0.01f)
                {
                    qArmC_L = Vector3.Lerp(elC_L, wrC_L_prelimRef, xlForeGripT);
                    Vector3 rForeGripGoal = new Vector3(
                        qArmC_L.x + 0.046f,
                        elC_R.y - 0.008f,
                        Mathf.Max(qArmC_L.z + 0.039f, elC_R.z + 0.006f));
                    Vector3 rXlGoal = new Vector3(-0.016f, elC_R.y - 0.016f, elC_L.z + 0.046f);
                    rWristGoalC = Vector3.Lerp(rForeGripGoal, rXlGoal, xlSizeT);
                }
                else
                {
                    float rWrYNonXl = elC_R.y - 0.004f;
                    float tArmL = Mathf.Clamp01((rWrYNonXl - elC_L.y) / Mathf.Max(0.02f, shC_L.y - elC_L.y));
                    qArmC_L = Vector3.Lerp(elC_L, shC_L, tArmL);
                    float rWrZNonXl = Mathf.Max(qArmC_L.z + 0.0315f, elC_R.z - 0.002f);
                    Vector3 rNonXlGoal = new Vector3(qArmC_L.x + 0.0465f, rWrYNonXl, rWrZNonXl);
                    Vector3 rXlGoal    = new Vector3(-0.016f, elC_R.y - 0.016f, elC_L.z + 0.046f);
                    rWristGoalC = Vector3.Lerp(rNonXlGoal, rXlGoal, xlSizeT);
                }
            }
            else
            {
                float rMidT = Mathf.Clamp01(Mathf.Abs(elC_R.x) / Mathf.Max(0.08f, lenR2));
                float rWristZForPlug = elC_R.z + (reqMidZR - elC_R.z) / Mathf.Max(0.45f, rMidT);
                float rWristMinZ = Mathf.Lerp(elC_L.z + 0.026f, elC_L.z + 0.038f, xlSizeT);
                float rWristZ = Mathf.Max(rWristMinZ, rWristZForPlug + 0.002f);
                float rWristGoalX = Mathf.Lerp(elC_L.x + 0.018f, -0.016f, xlSizeT);
                rWristGoalC = new Vector3(rWristGoalX, elC_R.y - 0.001f - 0.019f * xlSizeT, rWristZ);
            }
            Vector3 rForeDirC = (rWristGoalC - elC_R).normalized;
            Vector3 wrC_R = elC_R + rForeDirC * (lenR2 * 0.992f);

            Vector3 lWristGoalC;
            if (_forearmCradleSupinePartnerMode)
            {
                Vector3 lXlGoal = new Vector3(+0.016f, elC_R.y - 0.042f, elC_R.z + 0.034f);
                lWristGoalC = Vector3.Lerp(lNonXlPrelimGoal, lXlGoal, xlSizeT);
            }
            else
            {
                float lWristY = elC_R.y - Mathf.Lerp(0.040f, 0.042f, xlSizeT);
                float lMidY = 0.5f * (elC_L.y + lWristY);
                float reqMidZLActual = ComputeRequiredMidZForPlug(lMidY);
                float lMidT = Mathf.Clamp01(Mathf.Abs(elC_L.x) / Mathf.Max(0.08f, lenL2));
                float lWristZForPlug = elC_L.z + (reqMidZLActual - elC_L.z) / Mathf.Max(0.45f, lMidT);
                float lWristMinZ = Mathf.Lerp(elC_R.z + 0.004f, elC_R.z + 0.036f, xlSizeT);
                float lWristZ = Mathf.Max(lWristMinZ, lWristZForPlug + 0.004f);
                float lWristGoalX = Mathf.Lerp(elC_R.x - 0.016f, +0.016f, xlSizeT);
                lWristGoalC = new Vector3(lWristGoalX, lWristY, lWristZ);
            }
            Vector3 lForeDirC = (lWristGoalC - elC_L).normalized;
            Vector3 wrC_L = elC_L + lForeDirC * (lenL2 * 0.992f);

            // In supine-partner mode, snap WRIST & PALM flush (~1mm) right onto opposite elbow capsule
            // (pulling floating palms inward toward gripAnchorC and never shunting Left Wrist far forward +Z!).
            if (_forearmCradleSupinePartnerMode)
            {
                Vector3 ClosestOnSegC(Vector3 p, Vector3 a, Vector3 b, out float tOut)
                {
                    Vector3 ab = b - a;
                    float d2 = ab.sqrMagnitude;
                    if (d2 < 1e-8f) { tOut = 0f; return a; }
                    tOut = Mathf.Clamp01(Vector3.Dot(p - a, ab) / d2);
                    return a + ab * tOut;
                }
                void SnapPalmFlushToOppArm(ref Vector3 wrC, Vector3 elOwn, float foreLen, Vector3 oppSh, Vector3 oppEl, Vector3 oppWr, Vector3 gripAnchorC, Vector3 fallbackOut, bool isLeftHand)
                {
                    for (int it = 0; it < 6; it++)
                    {
                        Vector3 fDir = (wrC - elOwn).normalized;
                        Vector3 palmMid = wrC + fDir * 0.034f;
                        // 1. Pull palm gently inward if floating > 32mm from gripAnchorC (never pulling Right Wrist -Z behind elC_R.z - 2mm into breasts!)
                        if (nonXl > 0.5f)
                        {
                            Vector3 toPalm = palmMid - gripAnchorC;
                            float dAnchor = toPalm.magnitude;
                            if (dAnchor > 0.0320f)
                            {
                                Vector3 pull = -(toPalm / dAnchor) * ((dAnchor - 0.0310f) * 0.65f);
                                if (!isLeftHand && pull.z < 0f && wrC.z + pull.z < elC_R.z - 0.002f)
                                    pull.z = Mathf.Min(0f, (elC_R.z - 0.002f) - wrC.z);
                                if (isLeftHand)
                                {
                                    if (pull.y > 0f && wrC.y + pull.y > elC_R.y - 0.037f)
                                        pull.y = Mathf.Max(0f, (elC_R.y - 0.037f) - wrC.y);
                                    if (pull.z < 0f && wrC.z + pull.z < elC_R.z + 0.018f)
                                        pull.z = Mathf.Min(0f, (elC_R.z + 0.018f) - wrC.z);
                                }
                                wrC = elOwn + (wrC + pull - elOwn).normalized * (foreLen * 0.992f);
                                fDir = (wrC - elOwn).normalized;
                                palmMid = wrC + fDir * 0.034f;
                            }
                        }
                        // 2. Push wrist & palm center outside tapered opposite-arm skin + palm thickness
                        Vector3 totalPush = Vector3.zero;
                        Vector3[] pts = new[] { wrC, palmMid };
                        float[] palmThick = new[] { 0.0085f, 0.0078f };
                        for (int si = 0; si < 2; si++)
                        {
                            Vector3 p = pts[si];
                            Vector3 q1 = ClosestOnSegC(p, oppSh, oppEl, out float t1);
                            Vector3 q2 = ClosestOnSegC(p, oppEl, oppWr, out float t2);
                            bool use1 = (p - q1).sqrMagnitude <= (p - q2).sqrMagnitude;
                            Vector3 q = use1 ? q1 : q2;
                            float armRad = use1 ? Mathf.Lerp(0.0278f, 0.0222f, t1) : Mathf.Lerp(0.0222f, 0.0168f, t2);
                            float minR = armRad + palmThick[si];
                            Vector3 diff = p - q;
                            float dist = diff.magnitude;
                            if (dist < minR)
                            {
                                Vector3 n = dist > 1e-5f ? (diff / dist) : fallbackOut;
                                if (isLeftHand && n.y < -0.55f)
                                    n = new Vector3(n.x, -0.55f, Mathf.Max(0.35f, n.z)).normalized;
                                float pen = minR - dist;
                                if (pen > totalPush.magnitude) totalPush = n * pen;
                            }
                        }
                        if (totalPush.sqrMagnitude < 1e-8f) break;
                        wrC = elOwn + (wrC + totalPush - elOwn).normalized * (foreLen * 0.992f);
                    }
                }
                // Keep Right Wrist reference 100% identical to approved v06/v09 regardless of Left Wrist fine-tuning!
                Vector3 wrC_L_forRightRef = wrC_L_prelimRef;
                Vector3 lGripAnchorC = Vector3.Lerp(elC_R, wrC_R, xlForeGripT);
                SnapPalmFlushToOppArm(ref wrC_R, elC_R, lenR2, shC_L, elC_L, wrC_L_forRightRef, qArmC_L,      new Vector3(0f, 0.15f, 0.99f), false);
                SnapPalmFlushToOppArm(ref wrC_L, elC_L, lenL2, shC_R, elC_R, wrC_R,             lGripAnchorC, new Vector3(0f, -0.65f, 0.76f), true);
            }

            // Convert solved targets to world space
            Vector3 elW_L = _chest.TransformPoint(elC_L);
            Vector3 elW_R = _chest.TransformPoint(elC_R);
            Vector3 qArmW_L = _chest.TransformPoint(qArmC_L);
            Vector3 wrW_L = Vector3.Lerp(origWristL, _chest.TransformPoint(wrC_L), w);
            Vector3 wrW_R = Vector3.Lerp(origWristR, _chest.TransformPoint(wrC_R), w);

            // NATURAL ELBOW/WRIST-GRIPPING HAND ORIENTATION:
            //   Cow0/Cow100 (oppGripT=0): align fingers directly toward the OUTER SIDE of the opposite elbow
            //   (eliminating forward forearm-angle drift so all 4 knuckles land right across the elbow outer wall!);
            //   PlusXL (oppGripT=0.63): palms wrap flush around opposite distal forearms / wrists!
            float oppGripT = 0.63f * xlSizeT;
            Vector3 rGripAnchorW = _forearmCradleSupinePartnerMode ? qArmW_L : elW_L;
            Vector3 rGripTargetW = Vector3.Lerp(rGripAnchorW, wrW_L, oppGripT);
            Vector3 lGripAnchorW = _forearmCradleSupinePartnerMode ? Vector3.Lerp(elW_R, wrW_R, xlForeGripT) : elW_R;
            Vector3 lGripTargetW = Vector3.Lerp(lGripAnchorW, wrW_R, oppGripT);

            float leftWristSupDeg = 70f;
            float leftWristUlnarDevDeg = 24f;
            float leftWristFlexDeg = 26f;
            Vector3 rArmAxisW = (elW_R - wrW_R).sqrMagnitude > 1e-6f ? (elW_R - wrW_R).normalized : _chest.right;
            Vector3 rArmUCylW = Vector3.ProjectOnPlane(_chest.up, rArmAxisW);
            rArmUCylW = rArmUCylW.sqrMagnitude > 1e-6f ? rArmUCylW.normalized : _chest.up;
            Vector3 rArmFCylW = Vector3.Cross(rArmAxisW, rArmUCylW).normalized;

            Quaternion BuildGripHandRot(Vector3 elOwnW, Vector3 wrOwnW, Vector3 gripTargetW, Vector3 fallbackPerpW, float wrapBlend, Vector3 fingerLoc, Vector3 palmInLoc, Quaternion origRot, bool isLeftHand)
            {
                Vector3 fingW;
                Vector3 pInW;
                if (_forearmCradleSupinePartnerMode && nonXl > 0.01f)
                {
                    // Right Hand (approved in v06 — bit-identical!): horizontal -_chest.right, palm (-0.47 up, -0.88 back).
                    // Left  Hand: pure anatomical forearm-local frame with supination + TRUE ULNAR DEVIATION (尺屈, toward pinky -radial0)
                    //   + gentle wrist flexion (掌屈) so Left Palm cups the underside-outer Right Elbow and all 4 fingers wrap smoothly
                    //   around the outer-back of the elbow while Left Thumb opposes naturally along the front of Right Forearm!
                    Vector3 fDirW = (wrOwnW - elOwnW).normalized;
                    Vector3 tangFingW;
                    Vector3 tangPalmW;
                    if (isLeftHand)
                    {
                        Vector3 uPerp = Vector3.ProjectOnPlane(_chest.up, fDirW);
                        if (uPerp.sqrMagnitude < 1e-6f) uPerp = _chest.up;
                        uPerp.Normalize();
                        Vector3 fPerp = Vector3.Cross(fDirW, uPerp).normalized; // +Forward (+Z) in Unity left-handed coords
                        float supR = leftWristSupDeg * Mathf.Deg2Rad;
                        Vector3 palm0 = (uPerp * Mathf.Sin(supR) - fPerp * Mathf.Cos(supR)).normalized;
                        Vector3 radial0 = Vector3.Cross(fDirW, palm0).normalized; // Left-hand radial (+Thumb) direction
                        // Ulnar deviation (尺屈 > 0): bends hand toward pinky (-radial0), swinging cleanly back (-Z) around Right Elbow!
                        float uDevR = leftWristUlnarDevDeg * Mathf.Deg2Rad;
                        Vector3 fing1 = (fDirW * Mathf.Cos(uDevR) - radial0 * Mathf.Sin(uDevR)).normalized;
                        // Wrist flexion (掌屈 > 0): curls palm & knuckles upward/inward onto the underside-outer Right Elbow!
                        float flxR = leftWristFlexDeg * Mathf.Deg2Rad;
                        tangFingW = (fing1 * Mathf.Cos(flxR) + palm0 * Mathf.Sin(flxR)).normalized;
                        tangPalmW = (-fing1 * Mathf.Sin(flxR) + palm0 * Mathf.Cos(flxR)).normalized;
                    }
                    else
                    {
                        if (xlForeGripT > 0.01f)
                        {
                            tangFingW = Vector3.Slerp(-_chest.right, (-_chest.right * 0.97f - _chest.up * 0.24f).normalized, rawXlSizeT).normalized;
                            tangPalmW = Vector3.Slerp((-_chest.up * 0.47f - _chest.forward * 0.88f).normalized, (-_chest.up * 0.46f - _chest.forward * 0.89f).normalized, rawXlSizeT).normalized;
                        }
                        else
                        {
                            tangFingW = -_chest.right;
                            tangPalmW = (-_chest.up * 0.47f - _chest.forward * 0.88f).normalized;
                        }
                    }
                    Vector3 pPerpW = Vector3.ProjectOnPlane(gripTargetW - wrOwnW, fDirW);
                    if (pPerpW.sqrMagnitude < 1e-6f) pPerpW = fallbackPerpW;
                    pPerpW.Normalize();
                    Vector3 xlFingW = (fDirW * Mathf.Sqrt(Mathf.Max(0.1f, 1f - wrapBlend * wrapBlend)) + pPerpW * wrapBlend).normalized;
                    Vector3 xlPalmW = Vector3.ProjectOnPlane(pPerpW, xlFingW).normalized;
                    fingW = Vector3.Slerp(xlFingW, tangFingW, nonXl).normalized;
                    pInW  = Vector3.ProjectOnPlane(Vector3.Slerp(xlPalmW, tangPalmW, nonXl), fingW).normalized;
                }
                else
                {
                    Vector3 fDirW = (wrOwnW - elOwnW).normalized;
                    Vector3 pPerpW = Vector3.ProjectOnPlane(gripTargetW - wrOwnW, fDirW);
                    if (pPerpW.sqrMagnitude < 1e-6f) pPerpW = fallbackPerpW;
                    pPerpW.Normalize();
                    fingW = (fDirW * Mathf.Sqrt(Mathf.Max(0.1f, 1f - wrapBlend * wrapBlend)) + pPerpW * wrapBlend).normalized;
                    pInW = Vector3.ProjectOnPlane(pPerpW, fingW);
                    if (pInW.sqrMagnitude < 1e-6f) pInW = pPerpW;
                    pInW.Normalize();
                }
                Quaternion qLoc = Quaternion.LookRotation(fingerLoc, palmInLoc);
                Quaternion qWld = Quaternion.LookRotation(fingW, pInW);
                return Quaternion.Slerp(origRot, qWld * Quaternion.Inverse(qLoc), w);
            }

            float rWrap = _forearmCradleSupinePartnerMode ? 0.14f : 0.28f;
            float lWrap = _forearmCradleSupinePartnerMode ? 0.14f : 0.41f;
            Quaternion targetHandRotR = BuildGripHandRot(elW_R, wrW_R, rGripTargetW, -_chest.forward, rWrap, _rFingerLocal, _rPalmInnerLocal, origRotR, false);
            Quaternion targetHandRotL = BuildGripHandRot(elW_L, wrW_L, lGripTargetW, _chest.up,       lWrap, _lFingerLocal, _lPalmInnerLocal, origRotL, true);

            // Solve exact Two-Bone Arm IK placing each elbow cleanly at elW_L / elW_R and each wrist at wrW_L / wrW_R
            float effPoleDeg = _forearmCradleSupinePartnerMode ? 0f : shoulderPoleDeg;
            SolveTwoBoneArmIKWithPoleTarget(_lUpperArm, _lLowerArm, _lHand, wrW_L, elW_L, targetHandRotL, +effPoleDeg * w);
            SolveTwoBoneArmIKWithPoleTarget(_rUpperArm, _rLowerArm, _rHand, wrW_R, elW_R, targetHandRotR, -effPoleDeg * w);

            if (_forearmCradleSupinePartnerMode)
            {
                // Build EXACT 2-bone LBS live skinned surface of each opposite arm (UpperArm + LowerArm)
                // -> eliminates hardcoded capsule radius error (bicep vs elbow vs forearm) across ALL 3 body variants!
                void BuildLiveArmSurface(
                    Transform uT, Transform lT,
                    Vector3[] ptsU, Vector3[] nrmsU, Vector3[] ptsL, Vector3[] nrmsL, float[] wUArr,
                    out Vector3[] outPts, out Vector3[] outNrms)
                {
                    if (uT == null || lT == null || ptsU == null || ptsU.Length == 0)
                    {
                        outPts = System.Array.Empty<Vector3>();
                        outNrms = System.Array.Empty<Vector3>();
                        return;
                    }
                    int n = ptsU.Length;
                    outPts = new Vector3[n];
                    outNrms = new Vector3[n];
                    Matrix4x4 mU = uT.localToWorldMatrix, mL = lT.localToWorldMatrix;
                    for (int i = 0; i < n; i++)
                    {
                        float wu = wUArr[i];
                        float wl = 1f - wu;
                        outPts[i] = mU.MultiplyPoint3x4(ptsU[i]) * wu + mL.MultiplyPoint3x4(ptsL[i]) * wl;
                        Vector3 nw = mU.MultiplyVector(nrmsU[i]) * wu + mL.MultiplyVector(nrmsL[i]) * wl;
                        outNrms[i] = nw.sqrMagnitude > 1e-8f ? nw.normalized : Vector3.up;
                    }
                }

                float EvalLiveArmSignedDist(Vector3 ptW, Vector3[] armPts, Vector3[] armNrms, out Vector3 outNrmW)
                {
                    outNrmW = Vector3.forward;
                    if (armPts == null || armPts.Length == 0) return 0.05f;
                    float bestSq = float.MaxValue;
                    int bestI = 0;
                    for (int i = 0; i < armPts.Length; i++)
                    {
                        float d2 = (ptW - armPts[i]).sqrMagnitude;
                        if (d2 < bestSq) { bestSq = d2; bestI = i; }
                    }
                    // Exact nearest-surface evaluation (NO 15mm ball averaging that shrinks a 20mm-radius arm inward!)
                    Vector3 anchor = armPts[bestI];
                    outNrmW = armNrms[bestI];
                    float d = Mathf.Sqrt(bestSq);
                    float sDot = Vector3.Dot(ptW - anchor, outNrmW);
                    float cosAng = d > 1e-5f ? (sDot / d) : 0f;
                    // Strictly inside closed arm surface (matches EvaluateSignedClearanceAgainstPartner -> ZERO tangential false-penetration triggers at bent elbow!)
                    return (cosAng < -0.25f && sDot < -0.0005f && d < 0.040f) ? sDot : d;
                }

                // Build live Left Breast surface early so Right Hand palm/wrist/fingers/thumb strictly avoid Left Breast penetration!
                Vector3[] liveLBreastPts = System.Array.Empty<Vector3>();
                Vector3[] liveLBreastNrms = System.Array.Empty<Vector3>();
                if (nonXl > 0.01f && softBody != null && softBody.breastLeft != null && _surfPtsLocalL != null && _surfPtsLocalL.Length > 0)
                {
                    int bn = _surfPtsLocalL.Length;
                    int strideB = Mathf.Max(1, bn / 280);
                    var bPts = new List<Vector3>(300);
                    var bNrms = new List<Vector3>(300);
                    Matrix4x4 bL2W = softBody.breastLeft.localToWorldMatrix;
                    Matrix4x4 bInvT = bL2W.inverse.transpose;
                    for (int i = 0; i < bn; i += strideB)
                    {
                        bPts.Add(bL2W.MultiplyPoint3x4(_surfPtsLocalL[i]));
                        Vector3 nw = bInvT.MultiplyVector(_surfNrmsLocalL[i]);
                        bNrms.Add(nw.sqrMagnitude > 1e-8f ? nw.normalized : Vector3.forward);
                    }
                    liveLBreastPts = bPts.ToArray();
                    liveLBreastNrms = bNrms.ToArray();
                }

                // Stage 1 (Palm-only gentle clearance guard on live arm skin — never runs away from v05's proven forearm line!):
                // Only nudges wrist outward by <= 8mm if palm center or wrist bone actually penetrates live arm skin.
                void GuardPalmOnlyOnLiveArm(
                    Transform upperOwn, Transform lowerOwn, Transform handOwn,
                    ref Vector3 wrOwnW, Vector3 elOwnW, Vector3 gripTargetW, Vector3 fallbackPerpW, float wrapB,
                    Vector3 fingLoc, Vector3 palmInLoc, Vector3 palmSkinLoc, Quaternion origRot, float poleSign, bool isLeftHand,
                    Transform oppUpper, Transform oppLower,
                    Vector3[] oppPtsU, Vector3[] oppNrmsU, Vector3[] oppPtsL, Vector3[] oppNrmsL, float[] oppWU)
                {
                    BuildLiveArmSurface(oppUpper, oppLower, oppPtsU, oppNrmsU, oppPtsL, oppNrmsL, oppWU, out Vector3[] livePts, out Vector3[] liveNrms);
                    if (livePts.Length == 0) return;

                    Vector3 initWrW = wrOwnW;
                    Vector3 radialOutW = isLeftHand
                        ? (-_chest.up * 0.32f + _chest.forward * 0.947f).normalized
                        : (rawXlSizeT > 0.5f
                            ? (-_chest.up * 0.10f + _chest.forward * 0.995f).normalized
                            : (_chest.up * 0.42f + _chest.forward * 0.91f).normalized);
                    float shiftOut = 0f;
                    int maxPasses = (!isLeftHand && rawXlSizeT > 0.5f) ? 8 : 5;
                    for (int pass = 0; pass < maxPasses; pass++)
                    {
                        Vector3 pSkinW = handOwn.TransformPoint(palmSkinLoc);
                        Vector3 pMidW  = isLeftHand ? GetLeftPalmWorldPosition() : GetRightPalmWorldPosition();
                        if (isLeftHand)
                        {
                            // Stage 1 (Proximal-only guard): clears wrist, heel & ThumbProx by nudging WrL <=12mm forward/down
                            Vector3 fingDirW = handOwn.TransformDirection(fingLoc).normalized;
                            float cWr   = EvalLiveArmSignedDist(handOwn.position, livePts, liveNrms, out _) - 0.0155f;
                            float cHeel = EvalLiveArmSignedDist(handOwn.position + fingDirW * 0.015f, livePts, liveNrms, out _) - 0.0168f;
                            float cThP  = _lThumbProx != null ? (EvalLiveArmSignedDist(_lThumbProx.position, livePts, liveNrms, out _) - 0.0158f) : 0.05f;
                            float worstPen = Mathf.Max(0f, Mathf.Max(Mathf.Max(-cWr, -cHeel), -cThP));
                            if (worstPen <= 0.0002f) break;
                            shiftOut = Mathf.Min(0.0125f, shiftOut + worstPen + 0.0006f);
                        }
                        else
                        {
                            // Right Hand (approved in v06 — bit-identical on Cow0/Cow100; on PlusXL also guards against wider Left Breast!)
                            float armPalmPad = rawXlSizeT > 0.5f ? 0.0054f : 0.0026f;
                            float cPalm = EvalLiveArmSignedDist(pSkinW, livePts, liveNrms, out _) - armPalmPad;
                            float cPMid = EvalLiveArmSignedDist(pMidW,  livePts, liveNrms, out _) - (rawXlSizeT > 0.5f ? 0.0135f : 0.0110f);
                            float cWr   = EvalLiveArmSignedDist(handOwn.position, livePts, liveNrms, out _) - (rawXlSizeT > 0.5f ? 0.0155f : 0.0135f);
                            Vector3 radDirW = handOwn.TransformDirection(_rRadialLocal).normalized;
                            Vector3 fingDirW = handOwn.TransformDirection(fingLoc).normalized;
                            Vector3 ulnPtW  = handOwn.position + fingDirW * 0.028f - radDirW * 0.030f;
                            Vector3 ulnHPtW = handOwn.position + fingDirW * 0.012f - radDirW * 0.024f;
                            Vector3 radPtW  = handOwn.position + fingDirW * 0.032f + radDirW * 0.024f;
                            float cUln  = EvalLiveArmSignedDist(ulnPtW,  livePts, liveNrms, out _) - (rawXlSizeT > 0.5f ? 0.0145f : 0.0125f);
                            float cUlnH = EvalLiveArmSignedDist(ulnHPtW, livePts, liveNrms, out _) - (rawXlSizeT > 0.5f ? 0.0155f : 0.0135f);
                            float cRad  = EvalLiveArmSignedDist(radPtW,  livePts, liveNrms, out _) - (rawXlSizeT > 0.5f ? 0.0135f : 0.0110f);
                            if (rawXlSizeT > 0.5f && liveLBreastPts.Length > 0)
                            {
                                cPalm = Mathf.Min(cPalm, EvalLiveArmSignedDist(pSkinW, liveLBreastPts, liveLBreastNrms, out _) - 0.0055f);
                                cPMid = Mathf.Min(cPMid, EvalLiveArmSignedDist(pMidW,  liveLBreastPts, liveLBreastNrms, out _) - 0.0140f);
                                cWr   = Mathf.Min(cWr,   EvalLiveArmSignedDist(handOwn.position, liveLBreastPts, liveLBreastNrms, out _) - 0.0160f);
                                cUln  = Mathf.Min(cUln,  EvalLiveArmSignedDist(ulnPtW,  liveLBreastPts, liveLBreastNrms, out _) - 0.0150f);
                                cUlnH = Mathf.Min(cUlnH, EvalLiveArmSignedDist(ulnHPtW, liveLBreastPts, liveLBreastNrms, out _) - 0.0160f);
                                cRad  = Mathf.Min(cRad,  EvalLiveArmSignedDist(radPtW,  liveLBreastPts, liveLBreastNrms, out _) - 0.0140f);
                            }
                            float worstPen = Mathf.Max(0f, Mathf.Max(Mathf.Max(-cPalm, -cPMid), Mathf.Max(-cWr, Mathf.Max(Mathf.Max(-cUln, -cUlnH), -cRad))));
                            if (worstPen <= 0.0003f) break;
                            float maxRShift = rawXlSizeT > 0.5f ? 0.024f : 0.018f;
                            shiftOut = Mathf.Min(maxRShift, shiftOut + worstPen + 0.0012f);
                        }
                        float ownForeLen = Vector3.Distance(lowerOwn.position, handOwn.position);
                        wrOwnW = elOwnW + (initWrW + radialOutW * shiftOut - elOwnW).normalized * (ownForeLen * 0.992f);
                        Quaternion rotUpd = BuildGripHandRot(elOwnW, wrOwnW, gripTargetW, fallbackPerpW, wrapB, fingLoc, palmInLoc, origRot, isLeftHand);
                        SolveTwoBoneArmIKWithPoleTarget(upperOwn, lowerOwn, handOwn, wrOwnW, elOwnW, rotUpd, poleSign * effPoleDeg * w);
                    }
                }

                GuardPalmOnlyOnLiveArm(_rUpperArm, _rLowerArm, _rHand, ref wrW_R, elW_R, rGripTargetW, -_chest.forward, rWrap, _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, origRotR, -1f, false, _lUpperArm, _lLowerArm, _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower, _lArmWUpper);
                if (nonXl <= 0.01f)
                {
                    GuardPalmOnlyOnLiveArm(_lUpperArm, _lLowerArm, _lHand, ref wrW_L, elW_L, lGripTargetW, _chest.up, lWrap, _lFingerLocal, _lPalmInnerLocal, _lPalmSkinLocal, origRotL, +1f, true, _rUpperArm, _rLowerArm, _rArmPtsUpper, _rArmNrmsUpper, _rArmPtsLower, _rArmNrmsLower, _rArmWUpper);
                    GuardPalmOnlyOnLiveArm(_rUpperArm, _rLowerArm, _rHand, ref wrW_R, elW_R, rGripTargetW, -_chest.forward, rWrap, _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, origRotR, -1f, false, _lUpperArm, _lLowerArm, _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower, _lArmWUpper);
                }

                // Build Right Arm live surface first (Right Arm is already locked!) for exact-mesh Left Hand elbow-hug solving
                BuildLiveArmSurface(_rUpperArm, _rLowerArm, _rArmPtsUpper, _rArmNrmsUpper, _rArmPtsLower, _rArmNrmsLower, _rArmWUpper, out Vector3[] liveRArmPts, out Vector3[] liveRArmNrms);

                // Filter Right Arm surface to a compact neighborhood around Right Elbow/Forearm/Lower-UpperArm
                Vector3[] nearRArmPts = liveRArmPts;
                Vector3[] nearRArmNrms = liveRArmNrms;
                if (nonXl > 0.01f && liveRArmPts.Length > 0)
                {
                    Vector3 roiCenter = 0.5f * (wrW_L + lGripAnchorW);
                    var nPts = new List<Vector3>(480);
                    var nNrms = new List<Vector3>(480);
                    float maxR2 = 0.22f * 0.22f;
                    for (int i = 0; i < liveRArmPts.Length; i++)
                    {
                        if ((liveRArmPts[i] - roiCenter).sqrMagnitude <= maxR2)
                        {
                            nPts.Add(liveRArmPts[i]);
                            nNrms.Add(liveRArmNrms[i]);
                        }
                    }
                    if (nPts.Count >= 32)
                    {
                        nearRArmPts = nPts.ToArray();
                        nearRArmNrms = nNrms.ToArray();
                    }
                }

                // Stage 1.5 (Anatomical Ulnar-Deviation 尺屈 + Supination + Flexion Exact-Mesh Left Elbow-Cup Solver):
                // Keeps Left Wrist inside the safe envelope (R->LArm >= +1.8mm Pen=0 & ArmClear >= +5mm Pen=0),
                // applies natural forearm supination + TRUE wrist ulnar deviation (尺屈 +10..+38 deg) + wrist flexion (掌屈 +10..+42 deg)
                // so the Left Palm cups the underside-outer of Right Elbow flush, Thumb rests naturally on the front of Right Forearm,
                // and all 4 fingers wrap harmoniously around the outer-back of the Right Elbow!
                if (nonXl > 0.01f && _lHand != null && nearRArmPts.Length > 0)
                {
                    float ownForeLenL = Vector3.Distance(_lLowerArm.position, _lHand.position);
                    bool hasHandMesh = _lHandAllLocalPts != null && _lHandAllLocalPts.Length > 0;
                    Vector3 v09WrLW = _chest.TransformPoint(wrC_L_prelimRef);
                    // v09's exact post-guard safe wrist (0.034, 0.263, +0.021 -> R->LArm=+1.9mm Pen=0) serves as the R->LArm clearance baseline
                    Vector3 v09SafeWrLW = elW_L + (v09WrLW + _chest.forward * 0.0065f - elW_L).normalized * (ownForeLenL * 0.992f);
                    // Search center bends Left Elbow slightly UP (+6mm) & INWARD (-3mm) onto Right Elbow, leaving plenty of -dY headroom for guard!
                    Vector3 baseSafeWrLW = elW_L + (v09WrLW + _chest.up * 0.0060f - _chest.forward * 0.0020f - elW_L).normalized * (ownForeLenL * 0.992f);
                    Vector3 rPalmW_Guard = _rHand != null ? _rHand.TransformPoint(_rPalmSkinLocal) : wrW_R;
                    Vector3 rWrW_Guard = _rHand != null ? _rHand.position : wrW_R;
                    Vector3 rUlnW_Guard = _rHand != null
                        ? (_rHand.position + _rHand.TransformDirection(_rFingerLocal).normalized * 0.022f - _rHand.TransformDirection(_rRadialLocal).normalized * 0.026f)
                        : wrW_R;
                    Vector3 rUlnHeelW_Guard = _rHand != null
                        ? (_rHand.position + _rHand.TransformDirection(_rFingerLocal).normalized * 0.010f - _rHand.TransformDirection(_rRadialLocal).normalized * 0.024f)
                        : wrW_R;
                    float EvalRHandToLForearmDist(Vector3 candWrL)
                    {
                        float d1 = Vector3.Distance(rPalmW_Guard,    ClosestPointOnSegment(elW_L, candWrL, rPalmW_Guard));
                        float d2 = Vector3.Distance(rWrW_Guard,      ClosestPointOnSegment(elW_L, candWrL, rWrW_Guard));
                        float d3 = Vector3.Distance(rUlnW_Guard,     ClosestPointOnSegment(elW_L, candWrL, rUlnW_Guard));
                        float d4 = Vector3.Distance(rUlnHeelW_Guard, ClosestPointOnSegment(elW_L, candWrL, rUlnHeelW_Guard));
                        return Mathf.Min(Mathf.Min(d1, d2), Mathf.Min(d3, d4));
                    }
                    float minSafeRToLDist = EvalRHandToLForearmDist(v09SafeWrLW) - 0.0002f;

                    void ApplyLeftUlnarPose(float wrDY, float wrDZ, float supD, float ulnarDevD, float flexD)
                    {
                        Vector3 desWr = baseSafeWrLW + _chest.up * wrDY + _chest.forward * wrDZ;
                        // Keep WrL.y >= elW_L.y - 7.5mm (~0.2625m) so ArmClear stays >= +3.8mm (Pen=0) and R->LArm >= +2.0mm (Pen=0)!
                        float minWrLY = elW_L.y - 0.0075f;
                        if (desWr.y < minWrLY) desWr.y = minWrLY;
                        wrW_L = elW_L + (desWr - elW_L).normalized * (ownForeLenL * 0.992f);
                        leftWristSupDeg = supD;
                        leftWristUlnarDevDeg = ulnarDevD;
                        leftWristFlexDeg = flexD;
                        Quaternion rotL = BuildGripHandRot(elW_L, wrW_L, lGripTargetW, _chest.up, lWrap, _lFingerLocal, _lPalmInnerLocal, origRotL, true);
                        SolveTwoBoneArmIKWithPoleTarget(_lUpperArm, _lLowerArm, _lHand, wrW_L, elW_L, rotL, +effPoleDeg * w);
                    }

                    float EvalExactLeftHandMinClr(out float palmFaceMean, out float palmFaceMax, out float palmSkinClr, out float knuckleMean, out float knuckleMax, int vertStride = 1)
                    {
                        Matrix4x4 mH = _lHand.localToWorldMatrix;
                        float minAll = float.MaxValue;
                        if (hasHandMesh)
                        {
                            for (int i = 0; i < _lHandAllLocalPts.Length; i += vertStride)
                            {
                                float d = EvalLiveArmSignedDist(mH.MultiplyPoint3x4(_lHandAllLocalPts[i]), nearRArmPts, nearRArmNrms, out _);
                                if (d < minAll) minAll = d;
                            }
                        }
                        else
                        {
                            minAll = EvalLiveArmSignedDist(_lHand.position, nearRArmPts, nearRArmNrms, out _) - 0.014f;
                        }

                        palmFaceMean = 0f;
                        palmFaceMax = 0f;
                        if (_lHandPalmFaceLocalPts != null && _lHandPalmFaceLocalPts.Length > 0)
                        {
                            float sum = 0f;
                            int cnt = 0;
                            for (int i = 0; i < _lHandPalmFaceLocalPts.Length; i += vertStride)
                            {
                                float d = EvalLiveArmSignedDist(mH.MultiplyPoint3x4(_lHandPalmFaceLocalPts[i]), nearRArmPts, nearRArmNrms, out _);
                                sum += Mathf.Max(0f, d);
                                if (d > palmFaceMax) palmFaceMax = d;
                                cnt++;
                            }
                            if (cnt > 0) palmFaceMean = sum / cnt;
                        }

                        Vector3 pSkinW = _lHand.TransformPoint(_lPalmSkinLocal);
                        palmSkinClr = EvalLiveArmSignedDist(pSkinW, nearRArmPts, nearRArmNrms, out _);

                        knuckleMean = 0f;
                        knuckleMax = 0f;
                        int kCnt = 0;
                        if (_lFingerJoints != null)
                        {
                            for (int f = 0; f < 4; f++)
                            {
                                int kb = f * 3;
                                if (kb < _lFingerJoints.Length && _lFingerJoints[kb] != null)
                                {
                                    float ck = EvalLiveArmSignedDist(_lFingerJoints[kb].position, nearRArmPts, nearRArmNrms, out _) - 0.0080f;
                                    float posCk = Mathf.Max(0f, ck);
                                    knuckleMean += posCk;
                                    if (posCk > knuckleMax) knuckleMax = posCk;
                                    kCnt++;
                                }
                            }
                        }
                        if (kCnt > 0) knuckleMean /= kCnt;
                        return minAll;
                    }

                    float EvalLeftPalmObjective(float wrDY, float wrDZ, float supD, float ulnarDevD, float flexD, out float outMinAll, int vertStride = 1)
                    {
                        ApplyLeftUlnarPose(wrDY, wrDZ, supD, ulnarDevD, flexD);
                        outMinAll = EvalExactLeftHandMinClr(out float faceMean, out float faceMax, out float pSkin, out float knMean, out float knMax, vertStride);
                        const float kSafeMin = 0.0009f;
                        float penCost = outMinAll < kSafeMin ? ((kSafeMin - outMinAll) * 1800f) : 0f;
                        // Pull HEEL/WRIST + MID-PALM + ALL 4 MCP KNUCKLES + THUMB BASE flush together along Right Forearm (flat wrap, no tilted ramp!)
                        float wrGap = Mathf.Max(0f, EvalLiveArmSignedDist(_lHand.position, nearRArmPts, nearRArmNrms, out _) - 0.0115f);
                        float thProxGap = _lThumbProx != null ? Mathf.Max(0f, EvalLiveArmSignedDist(_lThumbProx.position, nearRArmPts, nearRArmNrms, out _) - 0.0080f) : 0f;
                        float gapCost = Mathf.Max(0f, knMean    - 0.0002f) * 280f
                                      + Mathf.Max(0f, knMax     - 0.0006f) * 220f
                                      + Mathf.Max(0f, faceMean  - 0.0004f) * 260f
                                      + Mathf.Max(0f, faceMax   - 0.0014f) * 110f
                                      + Mathf.Max(0f, pSkin     - 0.0004f) * 200f
                                      + wrGap * 220f
                                      + thProxGap * 160f
                                      + Mathf.Max(0f, outMinAll - 0.0014f) * 35f;
                        // Anchor palm & MCP knuckles directly onto Right Forearm / Right Elbow (elW_R)!
                        Vector3 midKnW = (_lFingerJoints != null && _lFingerJoints.Length > 3 && _lFingerJoints[3] != null)
                            ? _lFingerJoints[3].position : _lHand.TransformPoint(_lPalmSkinLocal);
                        float knToElb = Vector3.Distance(midKnW, lGripAnchorW);
                        float elbCost = Mathf.Max(0f, knToElb - 0.024f) * 24.0f;
                        // Gentle natural preference: front-underside supination ~42 deg, ulnar deviation ~22 deg, neutral-to-mild wrist flexion ~12 deg
                        float reg = 0.0000012f * (supD - 42f) * (supD - 42f)
                                  + 0.0000012f * (ulnarDevD - 22f) * (ulnarDevD - 22f)
                                  + 0.0000008f * (flexD - 12f) * (flexD - 12f);
                        return penCost + gapCost + elbCost + reg;
                    }

                    // PlayMode fast path: reuse per-variant cached 5-DOF arm-clasp parameters (zero 890ms hitch on M6 entry!).
                    // CRITICAL: Never solve/cache while w < 0.995 or during Animator transition (would freeze straight/unsettled pose!).
                    bool usePlayFcCache = Application.isPlaying || forcePlayModeCacheForTest;
                    bool isFcSettled = (w >= 0.995f) && (animator == null || !animator.IsInTransition(0));
                    if (isFcSettled) _fcSettledFrames = Mathf.Min(10, _fcSettledFrames + 1);
                    else _fcSettledFrames = 0;
                    bool canSolveAndCacheFc = !usePlayFcCache || _fcSettledFrames >= 2;

                    int fcVariantKey = ComputeForearmCradleVariantKey(rawXlSizeT);
                    ForearmCradlePlaySolution fcCached = default;
                    bool hasFcCache = usePlayFcCache && _fcPlayVariantCache.TryGetValue(fcVariantKey, out fcCached);
                    if (hasFcCache)
                    {
                        ApplyLeftUlnarPose(fcCached.bestDY, fcCached.bestDZ, fcCached.bestSup, fcCached.bestUlnar, fcCached.bestFlex);
                        GuardPalmOnlyOnLiveArm(_rUpperArm, _rLowerArm, _rHand, ref wrW_R, elW_R, rGripTargetW, -_chest.forward, rWrap, _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, origRotR, -1f, false, _lUpperArm, _lLowerArm, _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower, _lArmWUpper);
                    }
                    else if (!canSolveAndCacheFc)
                    {
                        float midDY = rawXlSizeT > 0.5f ? -0.003f : 0.000f;
                        float midDZ = rawXlSizeT > 0.5f ? 0.018f : 0.012f;
                        ApplyLeftUlnarPose(midDY, midDZ, 48f, 22f, 16f);
                        GuardPalmOnlyOnLiveArm(_rUpperArm, _rLowerArm, _rHand, ref wrW_R, elW_R, rGripTargetW, -_chest.forward, rWrap, _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, origRotR, -1f, false, _lUpperArm, _lLowerArm, _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower, _lArmWUpper);
                    }
                    else
                    {
                    // 5-DOF coarse grid (EditMode batch calibration only; PlayMode starts directly at calibrated midpoint -> 25x faster first entry!)
                    float bestDY = rawXlSizeT > 0.5f ? -0.003f : 0.000f;
                    float bestDZ = rawXlSizeT > 0.5f ? 0.018f : 0.012f;
                    float bestSup = 48f, bestUlnar = 22f, bestFlex = 16f;
                    float bestObj = float.MaxValue;
                    float minLeftDY = rawXlSizeT > 0.5f ? -0.016f : -0.009f;
                    float maxLeftDZ = rawXlSizeT > 0.5f ? 0.038f : 0.020f;
                    float guardStepDZ = rawXlSizeT > 0.5f ? 0.0008f : 0.0004f;
                    if (!usePlayFcCache)
                    {
                        float[] dyGrid    = rawXlSizeT > 0.5f ? new[] { -0.010f, -0.003f, 0.004f } : new[] { -0.006f, 0.000f, 0.006f };
                        float[] dzGrid    = rawXlSizeT > 0.5f ? new[] { 0.010f, 0.018f, 0.026f } : new[] { 0.006f, 0.012f, 0.018f };
                        float[] supGrid   = new[] { 34f, 48f, 62f };
                        float[] ulnarGrid = new[] { 12f, 22f, 32f };
                        float[] flexGrid  = new[] { 6f, 16f, 26f };
                        for (int dyi = 0; dyi < dyGrid.Length; dyi++)
                        for (int dzi = 0; dzi < dzGrid.Length; dzi++)
                        for (int si = 0; si < supGrid.Length; si++)
                        for (int ui = 0; ui < ulnarGrid.Length; ui++)
                        for (int fi = 0; fi < flexGrid.Length; fi++)
                        {
                            float obj = EvalLeftPalmObjective(dyGrid[dyi], dzGrid[dzi], supGrid[si], ulnarGrid[ui], flexGrid[fi], out _, 3);
                            if (obj < bestObj)
                            {
                                bestObj = obj;
                                bestDY = dyGrid[dyi];
                                bestDZ = dzGrid[dzi];
                                bestSup = supGrid[si];
                                bestUlnar = ulnarGrid[ui];
                                bestFlex = flexGrid[fi];
                            }
                        }
                    }

                    int optBaseStride = Application.isPlaying ? 3 : 1;
                    bestObj = EvalLeftPalmObjective(bestDY, bestDZ, bestSup, bestUlnar, bestFlex, out _, optBaseStride);
                    float[] dPos = new[] { 0.0025f, 0.0007f };
                    float[] dAng = new[] { 6.0f, 2.0f };
                    int optRounds = Application.isPlaying ? 1 : 2;
                    for (int round = 0; round < optRounds; round++)
                    {
                        int stride = Application.isPlaying ? 3 : (round == 0 ? 2 : 1);
                        for (int k = -2; k <= 2; k++)
                        {
                            float cand = Mathf.Clamp(bestDY + k * dPos[round], minLeftDY, 0.008f);
                            float obj = EvalLeftPalmObjective(cand, bestDZ, bestSup, bestUlnar, bestFlex, out _, stride);
                            if (obj < bestObj) { bestObj = obj; bestDY = cand; }
                        }
                        for (int k = -2; k <= 2; k++)
                        {
                            float cand = Mathf.Clamp(bestDZ + k * dPos[round], 0.002f, maxLeftDZ);
                            float obj = EvalLeftPalmObjective(bestDY, cand, bestSup, bestUlnar, bestFlex, out _, stride);
                            if (obj < bestObj) { bestObj = obj; bestDZ = cand; }
                        }
                        for (int k = -2; k <= 2; k++)
                        {
                            float cand = Mathf.Clamp(bestSup + k * dAng[round], 28f, 66f);
                            float obj = EvalLeftPalmObjective(bestDY, bestDZ, cand, bestUlnar, bestFlex, out _, stride);
                            if (obj < bestObj) { bestObj = obj; bestSup = cand; }
                        }
                        for (int k = -2; k <= 2; k++)
                        {
                            float cand = Mathf.Clamp(bestUlnar + k * dAng[round], 8f, 38f);
                            float obj = EvalLeftPalmObjective(bestDY, bestDZ, bestSup, cand, bestFlex, out _, stride);
                            if (obj < bestObj) { bestObj = obj; bestUlnar = cand; }
                        }
                        for (int k = -2; k <= 2; k++)
                        {
                            float cand = Mathf.Clamp(bestFlex + k * dAng[round], 0f, 38f);
                            float obj = EvalLeftPalmObjective(bestDY, bestDZ, bestSup, bestUlnar, cand, out _, stride);
                            if (obj < bestObj) { bestObj = obj; bestFlex = cand; }
                        }
                        // Coupled (Flx, dY, dZ) palm-pivot step: flexing wrist further shifts wrist along -palm0 so heel/thenar stay clear while MCP knuckles drop flush!
                        float supRad = bestSup * Mathf.Deg2Rad;
                        for (int k = -2; k <= 2; k++)
                        {
                            if (k == 0) continue;
                            float dFlx = k * dAng[round];
                            float candFlx = Mathf.Clamp(bestFlex + dFlx, 0f, 38f);
                            float shift = 0.036f * Mathf.Sin((candFlx - bestFlex) * Mathf.Deg2Rad);
                            float candDY = Mathf.Clamp(bestDY - shift * Mathf.Sin(supRad), minLeftDY, 0.008f);
                            float candDZ = Mathf.Clamp(bestDZ + shift * Mathf.Cos(supRad), 0.002f, maxLeftDZ);
                            float obj = EvalLeftPalmObjective(candDY, candDZ, bestSup, bestUlnar, candFlx, out _, stride);
                            if (obj < bestObj) { bestObj = obj; bestDY = candDY; bestDZ = candDZ; bestFlex = candFlx; }
                        }
                    }

                    // Strict zero-penetration guard on exact Hand_L mesh (targets baked Mesh(Palm) = +0.8..+1.5mm Pen=0)
                    ApplyLeftUlnarPose(bestDY, bestDZ, bestSup, bestUlnar, bestFlex);
                    for (int g = 0; g < 44; g++)
                    {
                        float minC = EvalExactLeftHandMinClr(out _, out _, out _, out _, out _, 1);
                        if (minC >= 0.0011f) break;
                        bestDY = Mathf.Max(minLeftDY, bestDY - 0.0003f);
                        bestDZ = Mathf.Min(maxLeftDZ, bestDZ + guardStepDZ);
                        if (g >= 24) bestFlex = Mathf.Max(18f, bestFlex - 0.8f);
                        ApplyLeftUlnarPose(bestDY, bestDZ, bestSup, bestUlnar, bestFlex);
                    }

                    // Re-guard Right Hand against the updated Left Forearm so R->LArm stays strictly Pen=0, then refresh nearRArmPts & re-close Hand_L flush!
                    GuardPalmOnlyOnLiveArm(_rUpperArm, _rLowerArm, _rHand, ref wrW_R, elW_R, rGripTargetW, -_chest.forward, rWrap, _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, origRotR, -1f, false, _lUpperArm, _lLowerArm, _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower, _lArmWUpper);
                    BuildLiveArmSurface(_rUpperArm, _rLowerArm, _rArmPtsUpper, _rArmNrmsUpper, _rArmPtsLower, _rArmNrmsLower, _rArmWUpper, out liveRArmPts, out liveRArmNrms);
                    if (liveRArmPts.Length > 0)
                    {
                        Vector3 roiCenter2 = 0.5f * (wrW_L + elW_R);
                        var nPts2 = new List<Vector3>(480);
                        var nNrms2 = new List<Vector3>(480);
                        float maxR2 = 0.22f * 0.22f;
                        for (int i = 0; i < liveRArmPts.Length; i++)
                        {
                            if ((liveRArmPts[i] - roiCenter2).sqrMagnitude <= maxR2)
                            {
                                nPts2.Add(liveRArmPts[i]);
                                nNrms2.Add(liveRArmNrms[i]);
                            }
                        }
                        if (nPts2.Count >= 32) { nearRArmPts = nPts2.ToArray(); nearRArmNrms = nNrms2.ToArray(); }
                    }
                    // Fine re-close onto refreshed Right Forearm (keeps Flx >= 18 deg so all 4 MCP finger bases stay glued!)
                    bestObj = EvalLeftPalmObjective(bestDY, bestDZ, bestSup, bestUlnar, bestFlex, out _, 1);
                    for (int k = -2; k <= 2; k++)
                    {
                        float cand = Mathf.Clamp(bestDY + k * 0.0005f, minLeftDY, 0.008f);
                        float obj = EvalLeftPalmObjective(cand, bestDZ, bestSup, bestUlnar, bestFlex, out _, 1);
                        if (obj < bestObj) { bestObj = obj; bestDY = cand; }
                    }
                    for (int k = -2; k <= 2; k++)
                    {
                        float cand = Mathf.Clamp(bestDZ + k * 0.0005f, 0.002f, maxLeftDZ);
                        float obj = EvalLeftPalmObjective(bestDY, cand, bestSup, bestUlnar, bestFlex, out _, 1);
                        if (obj < bestObj) { bestObj = obj; bestDZ = cand; }
                    }
                    for (int k = -2; k <= 2; k++)
                    {
                        float cand = Mathf.Clamp(bestFlex + k * 1.5f, 18f, 38f);
                        float obj = EvalLeftPalmObjective(bestDY, bestDZ, bestSup, bestUlnar, cand, out _, 1);
                        if (obj < bestObj) { bestObj = obj; bestFlex = cand; }
                    }
                    ApplyLeftUlnarPose(bestDY, bestDZ, bestSup, bestUlnar, bestFlex);
                    for (int g = 0; g < 28; g++)
                    {
                        float minC = EvalExactLeftHandMinClr(out _, out _, out _, out _, out _, 1);
                        if (minC >= 0.0011f) break;
                        bestDY = Mathf.Max(minLeftDY, bestDY - 0.0003f);
                        bestDZ = Mathf.Min(maxLeftDZ, bestDZ + guardStepDZ);
                        ApplyLeftUlnarPose(bestDY, bestDZ, bestSup, bestUlnar, bestFlex);
                    }
                    LastLeftHandSolvedAnglesDiag = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Wr(dY={0:+0.0;-0.0} dZ={1:+0.0;-0.0}mm Sup={2:F1} Uln={3:F1} Flx={4:F1}deg)",
                        bestDY * 1000f, bestDZ * 1000f, bestSup, bestUlnar, bestFlex);
                    _lastSolvedFcSolution = new ForearmCradlePlaySolution
                    {
                        variantKey = fcVariantKey,
                        bestDY = bestDY,
                        bestDZ = bestDZ,
                        bestSup = bestSup,
                        bestUlnar = bestUlnar,
                        bestFlex = bestFlex
                    };
                    _hasLastSolvedFcSolution = false; // Completed after fingers are captured below
                    if (usePlayFcCache && isFcSettled)
                    {
                        _fcPlayVariantCache[fcVariantKey] = _lastSolvedFcSolution;
                    }
                    // Guard audit (EditMode diagnostic only — skip O(N*M) string audit in PlayMode)
                    if (!usePlayFcCache)
                    {
                        float rigHandMin = EvalExactLeftHandMinClr(out float rigFaceMean, out float rigFaceMax, out float rigPSkin, out float rigKnMean, out float rigKnMax, 1);
                        // Also find exact worst vertex in _lHandAllLocalPts and its nearest nearRArmPts point
                        Matrix4x4 mH = _lHand.localToWorldMatrix;
                        float worstD = float.MaxValue;
                        Vector3 worstHandW = Vector3.zero, worstArmW = Vector3.zero, worstArmN = Vector3.up, worstHandL = Vector3.zero;
                        if (_lHandAllLocalPts != null)
                        {
                            for (int i = 0; i < _lHandAllLocalPts.Length; i++)
                            {
                                Vector3 pw = mH.MultiplyPoint3x4(_lHandAllLocalPts[i]);
                                float d = EvalLiveArmSignedDist(pw, nearRArmPts, nearRArmNrms, out Vector3 nOut);
                                if (d < worstD)
                                {
                                    worstD = d; worstHandW = pw; worstHandL = _lHandAllLocalPts[i]; worstArmN = nOut;
                                    float bsq = float.MaxValue;
                                    for (int j = 0; j < nearRArmPts.Length; j++)
                                    {
                                        float sq = (pw - nearRArmPts[j]).sqrMagnitude;
                                        if (sq < bsq) { bsq = sq; worstArmW = nearRArmPts[j]; }
                                    }
                                }
                            }
                        }
                        LastLeftHandGuardAuditDiag = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "RigGuard(minAll={0:+0.0;-0.0} faceMean={1:+0.0;-0.0} faceMax={2:+0.0;-0.0} pSkin={3:+0.0;-0.0} knMean={4:+0.0;-0.0} knMax={5:+0.0;-0.0}mm nNearArm={6} nHandAll={7} worstH=({8:F3},{9:F3},{10:F3}) worstA=({11:F3},{12:F3},{13:F3}) armN=({14:F2},{15:F2},{16:F2}))",
                            rigHandMin * 1000f, rigFaceMean * 1000f, rigFaceMax * 1000f, rigPSkin * 1000f, rigKnMean * 1000f, rigKnMax * 1000f,
                            nearRArmPts.Length, _lHandAllLocalPts != null ? _lHandAllLocalPts.Length : 0,
                            worstHandW.x, worstHandW.y, worstHandW.z, worstArmW.x, worstArmW.y, worstArmW.z,
                            worstArmN.x, worstArmN.y, worstArmN.z);
                    }
                    }
                }

                // Build FINAL Left Arm live surface AFTER Left Wrist is settled so Right Hand fingers/thumb see exact Left Arm!
                BuildLiveArmSurface(_lUpperArm, _lLowerArm, _lArmPtsUpper, _lArmNrmsUpper, _lArmPtsLower, _lArmNrmsLower, _lArmWUpper, out Vector3[] liveLArmPts, out Vector3[] liveLArmNrms);

                // Stage 2: Exact Live-Skin Sequential 3-Joint (MCP -> PIP -> DIP) Finger & Opposing-Thumb Elbow Grip!
                void FitFingersToLiveArmSurface(
                    Transform handOwn, Transform[] fJoints, Quaternion[] bindRots, Vector3[] flexAxesInHand, Vector3[] distalAxesL,
                    Transform thProx, Transform thInter, Transform thDist,
                    Quaternion thPBind, Quaternion thIBind, Quaternion thDBind,
                    Vector3 thPAxisL, Vector3 thPPadL, Vector3 thIAxisL, Vector3 thIPadL, Vector3 thDAxisL, Vector3 thDPadL,
                    Vector3[] oppPts, Vector3[] oppNrms)
                {
                    if (handOwn == null || fJoints == null || bindRots == null || flexAxesInHand == null || oppPts.Length == 0) return;

                    // In PlayMode, stride dense arm mesh surface to ~140 evenly-spaced points for instant 1st-frame M6 entry (< 20ms vs 890ms!)
                    if (Application.isPlaying && oppPts.Length > 160)
                    {
                        int st = Mathf.Max(1, oppPts.Length / 140);
                        int cnt = (oppPts.Length + st - 1) / st;
                        var subP = new Vector3[cnt];
                        var subN = new Vector3[cnt];
                        int di = 0;
                        for (int si = 0; si < oppPts.Length; si += st) { subP[di] = oppPts[si]; subN[di] = oppNrms[si]; di++; }
                        oppPts = subP;
                        oppNrms = subN;
                    }

                    void FitJointToLiveSkin(
                        Transform joint, Vector3 flexAxisW, System.Func<Vector3> getProbeW, System.Func<Vector3> getMidProbeW,
                        float probeRad, float targetClear, float minDeg, float maxDeg, float prefDeg, bool stopOnFirstContact = false,
                        System.Func<Vector3> getBaseProbeW = null, float minGuardClear = 0.0015f)
                    {
                        if (joint == null) return;
                        Quaternion baseRot = joint.rotation;
                        float bestDeg = prefDeg;
                        float bestCost = float.MaxValue;
                        float EvalClear(float deg)
                        {
                            joint.rotation = Quaternion.AngleAxis(deg, flexAxisW) * baseRot;
                            float cMin = EvalLiveArmSignedDist(getProbeW(), oppPts, oppNrms, out _) - probeRad;
                            if (getMidProbeW != null)
                            {
                                float cMid = EvalLiveArmSignedDist(getMidProbeW(), oppPts, oppNrms, out _) - (probeRad + 0.0003f);
                                cMin = Mathf.Min(cMin, cMid);
                            }
                            if (getBaseProbeW != null)
                            {
                                float cBase = EvalLiveArmSignedDist(getBaseProbeW(), oppPts, oppNrms, out _) - (probeRad + 0.0003f);
                                cMin = Mathf.Min(cMin, cBase);
                            }
                            return cMin;
                        }
                        float EvalCost(float deg)
                        {
                            float clr = EvalClear(deg);
                            float err = clr - targetClear;
                            float distCost = err < 0f ? (-err * 20.0f) : (err * 3.5f);
                            float reg = 0.0000010f * (deg - prefDeg) * (deg - prefDeg);
                            return distCost + reg;
                        }
                        int steps = Mathf.Max(12, Mathf.CeilToInt((maxDeg - minDeg) / 2.5f));
                        bool seenOutside = false;
                        float effMaxDeg = maxDeg;
                        float prevClr = -999f;
                        for (int s = 0; s <= steps; s++)
                        {
                            float deg = Mathf.Lerp(minDeg, maxDeg, s / (float)steps);
                            float clr = EvalClear(deg);
                            if (stopOnFirstContact)
                            {
                                if (clr >= minGuardClear) seenOutside = true;
                                else if (seenOutside) { effMaxDeg = deg; break; }
                                else if (s > 0 && clr < prevClr - 0.0002f) { effMaxDeg = deg; break; }
                            }
                            prevClr = clr;
                            float err = clr - targetClear;
                            float c = (err < 0f ? (-err * 20.0f) : (err * 3.5f)) + 0.0000010f * (deg - prefDeg) * (deg - prefDeg);
                            if (c < bestCost) { bestCost = c; bestDeg = deg; }
                        }
                        float lo = Mathf.Max(minDeg, bestDeg - 3.5f);
                        float hi = Mathf.Min(effMaxDeg, bestDeg + 3.5f);
                        for (int it = 0; it < 5; it++)
                        {
                            float m1 = lo + (hi - lo) * 0.382f;
                            float m2 = lo + (hi - lo) * 0.618f;
                            if (EvalCost(m1) <= EvalCost(m2)) hi = m2;
                            else lo = m1;
                        }
                        float finalDeg = 0.5f * (lo + hi);
                        // Strict zero-penetration guard: back off 1.2 deg steps until exact live skin clearance >= minGuardClear
                        for (int guard = 0; guard < 75 && finalDeg > minDeg; guard++)
                        {
                            if (EvalClear(finalDeg) >= minGuardClear) break;
                            finalDeg = Mathf.Max(minDeg, finalDeg - 1.2f);
                        }
                        joint.rotation = Quaternion.AngleAxis(finalDeg, flexAxisW) * baseRot;
                    }

                    float gripScale = Mathf.Lerp(1.0f, 0.55f, xlSizeT);
                    bool isLeftFit = (handOwn == _lHand);
                    for (int f = 0; f < 4; f++)
                    {
                        int b = f * 3;
                        if (b + 2 >= fJoints.Length) continue;
                        Transform jP = fJoints[b], jI = fJoints[b + 1], jD = fJoints[b + 2];
                        if (jP == null || jI == null || jD == null) continue;

                        Quaternion origLP = jP.localRotation, origLI = jI.localRotation, origLD = jD.localRotation;
                        jP.localRotation = bindRots[b];
                        jI.localRotation = bindRots[b + 1];
                        jD.localRotation = bindRots[b + 2];

                        Vector3 flexAxisW = handOwn.TransformDirection(flexAxesInHand[f]).normalized;
                        Vector3 dAxisL = (distalAxesL != null && f < distalAxesL.Length) ? distalAxesL[f] : Vector3.forward;
                        float tipLen = Mathf.Max(0.012f, Vector3.Distance(jI.position, jD.position) * 0.85f);

                        if (isLeftFit || (nonXl > 0.01f && _rFingerVertsLocal != null))
                        {
                            bool guardLBreast = !isLeftFit && liveLBreastPts.Length > 0;
                            float lBreastMarginM = rawXlSizeT > 0.5f ? 0.0032f : 0.0012f;
                            float EvalArmAndOptionalBreast(Vector3 ptW)
                            {
                                float dA = EvalLiveArmSignedDist(ptW, oppPts, oppNrms, out _);
                                if (guardLBreast)
                                {
                                    float dB = EvalLiveArmSignedDist(ptW, liveLBreastPts, liveLBreastNrms, out _) - lBreastMarginM;
                                    if (dB < dA) dA = dB;
                                }
                                return dA;
                            }
                            // Exact-mesh Finger fitting with sequential distal-shaft collision guard (0mm flush, zero breast/arm penetration!)
                            float EvalSubtreeMin(Transform[] jList, Vector3[][] vList)
                            {
                                float mn = float.MaxValue;
                                for (int ji = 0; ji < jList.Length; ji++)
                                {
                                    Transform jt = jList[ji];
                                    Vector3[] vl = vList[ji];
                                    if (jt == null || vl == null || vl.Length == 0) continue;
                                    Matrix4x4 mj = jt.localToWorldMatrix;
                                    for (int vi = 0; vi < vl.Length; vi++)
                                    {
                                        float d = EvalArmAndOptionalBreast(mj.MultiplyPoint3x4(vl[vi]));
                                        if (d < mn) mn = d;
                                    }
                                }
                                return mn;
                            }

                            float FitLeftPhalanxMesh(
                                Transform joint, Vector3[] ownVerts, Transform[] guardJoints, Vector3[][] guardVerts,
                                System.Func<Vector3> getDistalTipW, float tipRadM,
                                float minD, float maxD, float prefD, float fallbackRad,
                                System.Func<Vector3> fallbackP, System.Func<Vector3> fallbackM, System.Func<Vector3> fallbackB)
                            {
                                if (nonXl > 0.01f && ownVerts != null && ownVerts.Length > 0)
                                {
                                    Quaternion bRot = joint.rotation;
                                    float EvalBoth(float deg, out float distalClr, out float meanClr)
                                    {
                                        joint.rotation = Quaternion.AngleAxis(deg, flexAxisW) * bRot;
                                        Matrix4x4 mOwn = joint.localToWorldMatrix;
                                        float ownMin = float.MaxValue;
                                        float sumOwn = 0f;
                                        for (int vi = 0; vi < ownVerts.Length; vi++)
                                        {
                                            Vector3 pw = mOwn.MultiplyPoint3x4(ownVerts[vi]);
                                            float dArm = EvalLiveArmSignedDist(pw, oppPts, oppNrms, out _);
                                            float dGuard = dArm;
                                            if (guardLBreast)
                                            {
                                                float dB = EvalLiveArmSignedDist(pw, liveLBreastPts, liveLBreastNrms, out _) - lBreastMarginM;
                                                if (dB < dGuard) dGuard = dB;
                                            }
                                            if (dGuard < ownMin) ownMin = dGuard;
                                            sumOwn += Mathf.Max(0f, dArm);
                                        }
                                        meanClr = sumOwn / ownVerts.Length;
                                        Vector3 tipPosW = getDistalTipW != null ? getDistalTipW() : Vector3.zero;
                                        distalClr = getDistalTipW != null
                                            ? (EvalLiveArmSignedDist(tipPosW, oppPts, oppNrms, out _) - tipRadM)
                                            : ownMin;
                                        float subMin = ownMin;
                                        if (guardJoints != null && guardVerts != null)
                                        {
                                            float gMin = EvalSubtreeMin(guardJoints, guardVerts);
                                            if (gMin < subMin) subMin = gMin;
                                        }
                                        // Guard distal joint center itself so jP never pushes jI (and jI never pushes jD) inside the arm/breast!
                                        float distGuard = getDistalTipW != null ? (EvalArmAndOptionalBreast(tipPosW) - tipRadM) : distalClr;
                                        if (distGuard < subMin) subMin = distGuard;
                                        return subMin;
                                    }
                                    bool isLeftIdxMid = isLeftFit && f <= 1;
                                    float targetC = isLeftIdxMid ? -0.0008f : (isLeftFit ? 0.0005f : 0.0011f);
                                    float guardC  = isLeftIdxMid ? -0.0024f : (isLeftFit ? 0.0002f : 0.0011f);
                                    int steps = Application.isPlaying
                                        ? Mathf.Max(10, Mathf.CeilToInt((maxD - minD) / 6.0f))
                                        : Mathf.Max(20, Mathf.CeilToInt((maxD - minD) / 2.5f));
                                    float bestDeg = minD, bestCost = float.MaxValue, effMax = maxD;
                                    bool seenOut = false;
                                    float prevSub = -999f;
                                    for (int s = 0; s <= steps; s++)
                                    {
                                        float deg = Mathf.Lerp(minD, maxD, s / (float)steps);
                                        float subClr = EvalBoth(deg, out float dClr, out float mClr);
                                        if (subClr >= guardC) seenOut = true;
                                        else if (seenOut) { effMax = deg; break; }
                                        else if (s > 0 && subClr < prevSub - 0.0002f) { effMax = deg; break; }
                                        prevSub = subClr;
                                        // Curl until the DISTAL END / FINGERTIP kisses the elbow while guarding ALL skin verts >= guardC!
                                        float penC = subClr < guardC ? ((guardC - subClr) * 80f) : 0f;
                                        float hugErr = Mathf.Max(0f, dClr - targetC) * 18.0f + Mathf.Max(0f, mClr - 0.0020f) * 6.0f;
                                        float c = penC + hugErr + 0.0000004f * (deg - prefD) * (deg - prefD);
                                        if (c < bestCost) { bestCost = c; bestDeg = deg; }
                                    }
                                    float lo = Mathf.Max(minD, bestDeg - 3.0f), hi = Mathf.Min(effMax, bestDeg + 3.0f);
                                    for (int it = 0; it < 5; it++)
                                    {
                                        float m1 = lo + (hi - lo) * 0.382f, m2 = lo + (hi - lo) * 0.618f;
                                        float s1 = EvalBoth(m1, out float d1, out float mu1), s2 = EvalBoth(m2, out float d2, out float mu2);
                                        float c1 = (s1 < guardC ? (guardC - s1) * 80f : 0f) + Mathf.Max(0f, d1 - targetC) * 18.0f + Mathf.Max(0f, mu1 - 0.0020f) * 6.0f + 0.0000004f * (m1 - prefD) * (m1 - prefD);
                                        float c2 = (s2 < guardC ? (guardC - s2) * 80f : 0f) + Mathf.Max(0f, d2 - targetC) * 18.0f + Mathf.Max(0f, mu2 - 0.0020f) * 6.0f + 0.0000004f * (m2 - prefD) * (m2 - prefD);
                                        if (c1 <= c2) hi = m2; else lo = m1;
                                    }
                                    float fDeg = 0.5f * (lo + hi);
                                    for (int g = 0; g < 95 && fDeg > minD; g++)
                                    {
                                        if (EvalBoth(fDeg, out _, out _) >= guardC) break;
                                        fDeg = Mathf.Max(minD, fDeg - 1.2f);
                                    }
                                    joint.rotation = Quaternion.AngleAxis(fDeg, flexAxisW) * bRot;
                                    return fDeg;
                                }
                                else
                                {
                                    FitJointToLiveSkin(joint, flexAxisW, fallbackP, fallbackM, fallbackRad, 0.0006f, minD, maxD, prefD, true, fallbackB, 0.0005f);
                                    return prefD;
                                }
                            }

                            float fRadP = (f == 0) ? 0.0078f : ((f == 1) ? 0.0073f : ((f == 2) ? 0.0088f : 0.0096f));
                            float fRadI = (f == 0) ? 0.0076f : ((f == 1) ? 0.0071f : ((f == 2) ? 0.0086f : 0.0094f));
                            float fRadD = (f == 0) ? 0.0076f : ((f == 1) ? 0.0071f : ((f == 2) ? 0.0086f : 0.0094f));
                            // Filter out proximal 30% joint-crease ring (50/50 LBS-blended with parent bone!) so rigid per-bone guard
                            // NEVER self-locks jI or jD while the fingertip floats in mid-air!
                            Vector3[] FilterDistalPhalanxVerts(Vector3[] src, Transform jnt, Vector3 localAxisDir, float minDistM)
                            {
                                if (src == null || src.Length == 0 || localAxisDir.sqrMagnitude < 1e-6f) return src;
                                Vector3 ax = localAxisDir.normalized;
                                var dst = new List<Vector3>(src.Length);
                                for (int vi = 0; vi < src.Length; vi++)
                                {
                                    if (Vector3.Dot(src[vi], ax) >= minDistM) dst.Add(src[vi]);
                                }
                                return dst.Count >= 4 ? dst.ToArray() : src;
                            }
                            Vector3[][] handFingerVerts = isLeftFit ? _lFingerVertsLocal : _rFingerVertsLocal;
                            Vector3[] vP = (handFingerVerts != null && b < handFingerVerts.Length) ? handFingerVerts[b] : null;
                            Vector3[] vI = (handFingerVerts != null && b + 1 < handFingerVerts.Length) ? handFingerVerts[b + 1] : null;
                            Vector3[] vD = (handFingerVerts != null && b + 2 < handFingerVerts.Length) ? handFingerVerts[b + 2] : null;
                            Vector3 pAxisL = jP.InverseTransformDirection(jI.position - jP.position);
                            Vector3 iAxisL = jI.InverseTransformDirection(jD.position - jI.position);
                            float lenP = Vector3.Distance(jP.position, jI.position);
                            float lenI = Vector3.Distance(jI.position, jD.position);
                            bool isLeftIdxMid = isLeftFit && f <= 1;
                            Vector3[] vPShaft = FilterDistalPhalanxVerts(vP, jP, pAxisL, lenP * (isLeftIdxMid ? 0.52f : 0.30f));
                            Vector3[] vIShaft = FilterDistalPhalanxVerts(vI, jI, iAxisL, lenI * (isLeftIdxMid ? 0.52f : 0.30f));
                            Vector3[] vDShaft = FilterDistalPhalanxVerts(vD, jD, dAxisL, tipLen * (isLeftIdxMid ? 0.35f : 0.25f));
                            float maxPL = (f <= 1) ? 78f : ((f == 2) ? 76f : 74f);
                            float prefPL = (f <= 1) ? 46f : ((f == 2) ? 44f : 42f);
                            Transform[] rGuardP = isLeftFit ? null : new[] { jI, jD };
                            Vector3[][] rGuardVP = isLeftFit ? null : new[] { vIShaft, vDShaft };
                            Transform[] rGuardI = isLeftFit ? null : new[] { jD };
                            Vector3[][] rGuardVI = isLeftFit ? null : new[] { vDShaft };
                            if (!isLeftFit)
                            {
                                // Right Hand restored to user-approved pre-curve wrap!
                                jI.rotation = Quaternion.AngleAxis(26f * gripScale, flexAxisW) * jI.rotation;
                                jD.rotation = Quaternion.AngleAxis(18f * gripScale, flexAxisW) * jD.rotation;
                            }
                            float minPL = isLeftIdxMid ? 12f : 4f;
                            float minIL = isLeftIdxMid ? 16f : 4f;
                            float degP = FitLeftPhalanxMesh(jP, vPShaft, rGuardP, rGuardVP, () => jI.position, isLeftIdxMid ? 0.0040f : 0.0056f, minPL, maxPL * gripScale, prefPL * gripScale, fRadP,
                                () => jI.position, () => Vector3.Lerp(jP.position, jI.position, 0.67f), () => Vector3.Lerp(jP.position, jI.position, 0.34f));
                            jI.localRotation = bindRots[b + 1];
                            jD.localRotation = bindRots[b + 2];
                            if (!isLeftFit)
                            {
                                jD.rotation = Quaternion.AngleAxis(18f * gripScale, flexAxisW) * jD.rotation;
                            }
                            float degI = FitLeftPhalanxMesh(jI, vIShaft, rGuardI, rGuardVI, () => jD.position, isLeftIdxMid ? 0.0036f : 0.0050f, minIL, 88f * gripScale, 48f * gripScale, fRadI,
                                () => jD.position, () => Vector3.Lerp(jI.position, jD.position, 0.67f), () => Vector3.Lerp(jI.position, jD.position, 0.34f));
                            jD.localRotation = bindRots[b + 2];
                            float maxDL = isLeftIdxMid ? 76f : (isLeftFit ? 58f : 68f);
                            float degD = FitLeftPhalanxMesh(jD, vDShaft, null, null, () => jD.position + jD.TransformDirection(dAxisL) * (tipLen * 1.15f), isLeftIdxMid ? 0.0030f : 0.0042f, isLeftIdxMid ? 10f : 4f, maxDL * gripScale, isLeftIdxMid ? 44f * gripScale : 36f * gripScale, fRadD,
                                () => jD.position + jD.TransformDirection(dAxisL) * (tipLen * 1.35f),
                                () => jD.position + jD.TransformDirection(dAxisL) * (tipLen * 0.80f),
                                () => jD.position + jD.TransformDirection(dAxisL) * (tipLen * 0.30f));
                            // Consistent distal-first micro-guard: Right Hand stays at +1.2mm; Left Index/Middle allow -2.4mm soft arm flesh compliance so tips kiss the arm!
                            float microSafeM = isLeftIdxMid ? -0.0024f : (isLeftFit ? 0.0005f : 0.0012f);
                            int maxBackP = isLeftFit ? 28 : 40;
                            for (int fg = 0; fg < 16 && degD > 0f; fg++)
                            {
                                float mD = EvalSubtreeMin(new[] { jD }, new[] { vDShaft });
                                if (mD >= microSafeM) break;
                                float step = Mathf.Min(1.5f, degD);
                                degD -= step;
                                jD.rotation = Quaternion.AngleAxis(-step, flexAxisW) * jD.rotation;
                            }
                            for (int fg = 0; fg < 16 && degI > 0f; fg++)
                            {
                                float mI = EvalSubtreeMin(new[] { jI, jD }, new[] { vIShaft, vDShaft });
                                if (mI >= microSafeM) break;
                                float step = Mathf.Min(1.5f, degI);
                                degI -= step;
                                jI.rotation = Quaternion.AngleAxis(-step, flexAxisW) * jI.rotation;
                            }
                            for (int fg = 0; fg < maxBackP && degP > 0f; fg++)
                            {
                                float mP = EvalSubtreeMin(new[] { jP, jI, jD }, new[] { vPShaft, vIShaft, vDShaft });
                                if (mP >= microSafeM) break;
                                float step = Mathf.Min(1.5f, degP);
                                degP -= step;
                                jP.rotation = Quaternion.AngleAxis(-step, flexAxisW) * jP.rotation;
                            }
                            if (isLeftIdxMid)
                            {
                                // Fingertip-kiss polish strictly for Left Index (F0) & Middle (F1):
                                // Curl distal tip jD until the fingertip pad itself sits flush on Right Upper Arm (<= 0.0mm gap!)
                                Vector3 tipWNow = jD.position + jD.TransformDirection(dAxisL) * (tipLen * 1.15f);
                                float tipClrM = EvalLiveArmSignedDist(tipWNow, oppPts, oppNrms, out _) - 0.0038f;
                                float addedTipDeg = 0f;
                                for (int tk = 0; tk < 32 && tipClrM > -0.0004f && addedTipDeg < 38f; tk++)
                                {
                                    float stepDeg = Mathf.Clamp(tipClrM * 1800f, 1.0f, 2.5f);
                                    Quaternion prevR = jD.rotation;
                                    jD.rotation = Quaternion.AngleAxis(stepDeg, flexAxisW) * prevR;
                                    Vector3 nextTipW = jD.position + jD.TransformDirection(dAxisL) * (tipLen * 1.15f);
                                    float nextClrM = EvalLiveArmSignedDist(nextTipW, oppPts, oppNrms, out _) - 0.0038f;
                                    if (nextClrM < -0.0015f)
                                    {
                                        jD.rotation = prevR;
                                        break;
                                    }
                                    addedTipDeg += stepDeg;
                                    tipClrM = nextClrM;
                                }
                            }
                            if (isLeftFit)
                            {
                                Vector3 lTipW = jD.position + jD.TransformDirection(dAxisL) * (tipLen * 1.15f);
                                float lTipClrMm = (EvalLiveArmSignedDist(lTipW, oppPts, oppNrms, out _) - 0.0038f) * 1000f;
                                LastLeftHandGuardAuditDiag += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    " F{0}Ang=({1:F0},{2:F0},{3:F0}|tip={4:+0.0;-0.0}mm)",
                                    f,
                                    Quaternion.Angle(bindRots[b], jP.localRotation),
                                    Quaternion.Angle(bindRots[b + 1], jI.localRotation),
                                    Quaternion.Angle(bindRots[b + 2], jD.localRotation),
                                    lTipClrMm);
                            }
                            else
                            {
                                if (f == 0) LastRightHandFingerDiag = "";
                                float chkP = EvalSubtreeMin(new[] { jP }, new[] { vPShaft }) * 1000f;
                                float chkI = EvalSubtreeMin(new[] { jI }, new[] { vIShaft }) * 1000f;
                                float chkD = EvalSubtreeMin(new[] { jD }, new[] { vDShaft }) * 1000f;
                                LastRightHandFingerDiag += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    " RF{0}[ang=({1:F0},{2:F0},{3:F0}) rigMin=({4:+0.0;-0.0},{5:+0.0;-0.0},{6:+0.0;-0.0}) nV=({7},{8},{9})]",
                                    f,
                                    Quaternion.Angle(bindRots[b], jP.localRotation),
                                    Quaternion.Angle(bindRots[b + 1], jI.localRotation),
                                    Quaternion.Angle(bindRots[b + 2], jD.localRotation),
                                    chkP, chkI, chkD,
                                    vPShaft != null ? vPShaft.Length : 0,
                                    vIShaft != null ? vIShaft.Length : 0,
                                    vDShaft != null ? vDShaft.Length : 0);
                            }
                        }
                        else
                        {
                            // Right Hand (approved in v06 — 100% bit-identical!)
                            FitJointToLiveSkin(jP, flexAxisW, () => jI.position, () => 0.5f * (jP.position + jI.position), 0.0105f, 0.0022f, -12f, 52f * gripScale, 38f * gripScale, false);
                            FitJointToLiveSkin(jI, flexAxisW, () => jD.position, () => 0.5f * (jI.position + jD.position), 0.0105f, 0.0022f,  -8f, 60f * gripScale, 48f * gripScale, false);
                            FitJointToLiveSkin(jD, flexAxisW, () => jD.position + jD.TransformDirection(dAxisL) * (tipLen * 1.45f), () => jD.position + jD.TransformDirection(dAxisL) * (tipLen * 0.80f), 0.0110f, 0.0026f,  -8f, 38f * gripScale, 32f * gripScale, false);
                        }

                        if (w < 0.999f)
                        {
                            jP.localRotation = Quaternion.Slerp(origLP, jP.localRotation, w);
                            jI.localRotation = Quaternion.Slerp(origLI, jI.localRotation, w);
                            jD.localRotation = Quaternion.Slerp(origLD, jD.localRotation, w);
                        }
                    }

                    // Opposing thumb (reset from clean bind pose -> ZERO girl.vmd wide abduction, ZERO twist, strict zero-penetration against twist-bone forearm!)
                    if (thProx != null && thInter != null && thDist != null)
                    {
                        Quaternion oTP = thProx.localRotation, oTI = thInter.localRotation, oTD = thDist.localRotation;
                        thProx.localRotation = thPBind;
                        thInter.localRotation = thIBind;
                        thDist.localRotation = thDBind;

                        // Left Hand (Cow0/Cow100): mild web opening (-10 deg) so Left Thumb climbs FLUSH (~1mm) up the upper-front/top of Right Forearm!
                        if (isLeftFit && nonXl > 0.01f)
                        {
                            Vector3 palmInW = handOwn.TransformDirection(_lPalmInnerLocal).normalized;
                            thProx.rotation = Quaternion.AngleAxis(-10f * nonXl, palmInW) * thProx.rotation;
                        }

                        float thTipLen = Mathf.Max(0.012f, Vector3.Distance(thInter.position, thDist.position) * 0.95f);
                        if (isLeftFit)
                        {
                            void FitLeftThumbPhalanxMesh(
                                Transform joint, Vector3 axisW, Vector3[] localVerts, Transform[] guardJoints, Vector3[][] guardVerts,
                                System.Func<Vector3> getDistalTipW, float tipRadM,
                                float minD, float maxD, float prefD, float fallbackRad,
                                System.Func<Vector3> fallbackP, System.Func<Vector3> fallbackM, System.Func<Vector3> fallbackB)
                            {
                                if (nonXl > 0.01f && localVerts != null && localVerts.Length > 0)
                                {
                                    Quaternion bRot = joint.rotation;
                                    float EvalMeshStats(float deg, out float distalClr, out float meanClr)
                                    {
                                        joint.rotation = Quaternion.AngleAxis(deg, axisW) * bRot;
                                        Matrix4x4 mj = joint.localToWorldMatrix;
                                        float mn = float.MaxValue;
                                        float sum = 0f;
                                        for (int vi = 0; vi < localVerts.Length; vi++)
                                        {
                                            float d = EvalLiveArmSignedDist(mj.MultiplyPoint3x4(localVerts[vi]), oppPts, oppNrms, out _);
                                            if (d < mn) mn = d;
                                            sum += Mathf.Max(0f, d);
                                        }
                                        meanClr = sum / localVerts.Length;
                                        distalClr = getDistalTipW != null
                                            ? (EvalLiveArmSignedDist(getDistalTipW(), oppPts, oppNrms, out _) - tipRadM)
                                            : mn;
                                        if (guardJoints != null && guardVerts != null)
                                        {
                                            for (int gi = 0; gi < guardJoints.Length; gi++)
                                            {
                                                Transform gt = guardJoints[gi];
                                                Vector3[] gv = guardVerts[gi];
                                                if (gt == null || gv == null) continue;
                                                Matrix4x4 mg = gt.localToWorldMatrix;
                                                for (int vi = 0; vi < gv.Length; vi++)
                                                {
                                                    float d = EvalLiveArmSignedDist(mg.MultiplyPoint3x4(gv[vi]), oppPts, oppNrms, out _);
                                                    if (d < mn) mn = d;
                                                }
                                            }
                                        }
                                        return mn;
                                    }
                                    float targetC = rawXlSizeT > 0.5f ? 0.0018f : 0.0010f;
                                    float guardC  = targetC;
                                    int steps = Mathf.Max(18, Mathf.CeilToInt((maxD - minD) / 2.5f));
                                    float bestDeg = prefD, bestCost = float.MaxValue, effMax = maxD;
                                    bool seenOut = false;
                                    float prevC = -999f;
                                    for (int s = 0; s <= steps; s++)
                                    {
                                        float deg = Mathf.Lerp(minD, maxD, s / (float)steps);
                                        float clr = EvalMeshStats(deg, out float dClr, out float mClr);
                                        if (clr >= guardC) seenOut = true;
                                        else if (seenOut) { effMax = deg; break; }
                                        else if (s > 0 && clr < prevC - 0.0002f) { effMax = deg; break; }
                                        prevC = clr;
                                        float penC = clr < guardC ? ((guardC - clr) * 90f) : 0f;
                                        float hugErr = Mathf.Max(0f, dClr - targetC) * 14f + Mathf.Max(0f, mClr - 0.0020f) * 6f;
                                        float c = penC + hugErr + 0.0000004f * (deg - prefD) * (deg - prefD);
                                        if (c < bestCost) { bestCost = c; bestDeg = deg; }
                                    }
                                    float lo = Mathf.Max(minD, bestDeg - 3.0f), hi = Mathf.Min(effMax, bestDeg + 3.0f);
                                    for (int it = 0; it < 5; it++)
                                    {
                                        float m1 = lo + (hi - lo) * 0.382f, m2 = lo + (hi - lo) * 0.618f;
                                        float s1 = EvalMeshStats(m1, out float d1, out float mu1), s2 = EvalMeshStats(m2, out float d2, out float mu2);
                                        float c1 = (s1 < guardC ? (guardC - s1) * 90f : 0f) + Mathf.Max(0f, d1 - targetC) * 14f + Mathf.Max(0f, mu1 - 0.0020f) * 6f + 0.0000004f * (m1 - prefD) * (m1 - prefD);
                                        float c2 = (s2 < guardC ? (guardC - s2) * 90f : 0f) + Mathf.Max(0f, d2 - targetC) * 14f + Mathf.Max(0f, mu2 - 0.0020f) * 6f + 0.0000004f * (m2 - prefD) * (m2 - prefD);
                                        if (c1 <= c2) hi = m2; else lo = m1;
                                    }
                                    float fDeg = 0.5f * (lo + hi);
                                    for (int g = 0; g < 95 && fDeg > minD; g++)
                                    {
                                        if (EvalMeshStats(fDeg, out _, out _) >= guardC) break;
                                        fDeg = Mathf.Max(minD, fDeg - 1.2f);
                                    }
                                    joint.rotation = Quaternion.AngleAxis(fDeg, axisW) * bRot;
                                }
                                else
                                {
                                    FitJointToLiveSkin(joint, axisW, fallbackP, fallbackM, fallbackRad, 0.0006f, minD, maxD, prefD, true, fallbackB, 0.0005f);
                                }
                            }

                            Vector3[] thVP = (_lThumbVertsLocal != null && _lThumbVertsLocal.Length > 0) ? _lThumbVertsLocal[0] : null;
                            Vector3[] thVI = (_lThumbVertsLocal != null && _lThumbVertsLocal.Length > 1) ? _lThumbVertsLocal[1] : null;
                            Vector3[] thVD = (_lThumbVertsLocal != null && _lThumbVertsLocal.Length > 2) ? _lThumbVertsLocal[2] : null;

                            // ANATOMICAL CMC OPPOSITION (ZERO-TWIST SWING + BOUNDED PAD ALIGN <= 22 deg) + RELAXED 1-AXIS MCP/IP THUMB FITTER:
                            // 1) Swings thProx straight onto the front of Right Forearm around pure perpendicular axis (Dot(axis, thDir) == 0).
                            // 2) Applies a gentle bounded CMC pad alignment (<= 22 deg, half of human grasp pronation -> ZERO twist!) so the soft
                            //    thumb pad faces the Right Forearm skin instead of sideways across the palm.
                            // 3) Bends thInter (0..22 deg) & thDist (0..20 deg) along their pure 1-axis hinges straight onto the forearm skin!
                            thProx.localRotation = thPBind;
                            thInter.localRotation = thIBind;
                            thDist.localRotation = thDBind;

                            float padAlignAppliedDeg = 0f;
                            Vector3 thDir0W = (thInter.position - thProx.position);
                            Vector3 thFlexP = Vector3.Cross(thProx.TransformDirection(thPAxisL).normalized, thProx.TransformDirection(thPPadL).normalized);
                            if (thDir0W.sqrMagnitude > 1e-6f && oppPts != null && oppPts.Length > 0)
                            {
                                thDir0W.Normalize();
                                int bestAi = 0;
                                float bestAsq = float.MaxValue;
                                Vector3 thMidRef = Vector3.Lerp(thInter.position, thDist.position, 0.50f);
                                for (int ai = 0; ai < oppPts.Length; ai++)
                                {
                                    float d2 = (thMidRef - oppPts[ai]).sqrMagnitude;
                                    if (d2 < bestAsq) { bestAsq = d2; bestAi = ai; }
                                }
                                Vector3 armNrmRef = (oppNrms != null && bestAi < oppNrms.Length && oppNrms[bestAi].sqrMagnitude > 1e-6f)
                                    ? oppNrms[bestAi].normalized
                                    : (thMidRef - oppPts[bestAi]).normalized;
                                Vector3 toArmW = Vector3.ProjectOnPlane(oppPts[bestAi] - thInter.position, thDir0W);
                                Vector3 swingAxisW = toArmW.sqrMagnitude > 1e-6f ? Vector3.Cross(thDir0W, toArmW.normalized) : thFlexP;
                                if (swingAxisW.sqrMagnitude > 1e-6f)
                                {
                                    // Distal shaft verts (>=10mm from CMC) avoid false stoppage on the 50/50 thenar crease while guarding thInter/thDist!
                                    Vector3[] thVPShaft = thVP;
                                    if (thVP != null && thVP.Length > 0)
                                    {
                                        var shaftList = new List<Vector3>(thVP.Length);
                                        for (int vi = 0; vi < thVP.Length; vi++)
                                        {
                                            if (Vector3.Dot(thVP[vi], thPAxisL) >= 0.010f) shaftList.Add(thVP[vi]);
                                        }
                                        if (shaftList.Count >= 4) thVPShaft = shaftList.ToArray();
                                    }
                                    FitLeftThumbPhalanxMesh(thProx, swingAxisW.normalized, thVPShaft, new[] { thInter, thDist }, new[] { thVI, thVD }, () => thInter.position, 0.0062f, -4f, 32f * gripScale, 16f * gripScale, 0.0076f,
                                        () => thInter.position, () => Vector3.Lerp(thProx.position, thInter.position, 0.67f), () => Vector3.Lerp(thProx.position, thInter.position, 0.38f));
                                }

                                // Bounded anatomical CMC opposition roll (<= +-24 deg, natural human grasp pronation -> ZERO twist!)
                                Vector3 thAxisNowW = (thInter.position - thProx.position).normalized;
                                Vector3 curPadW = Vector3.ProjectOnPlane(thProx.TransformDirection(thPPadL), thAxisNowW);
                                Vector3 desPadW = Vector3.ProjectOnPlane(-armNrmRef, thAxisNowW);
                                if (curPadW.sqrMagnitude > 1e-6f && desPadW.sqrMagnitude > 1e-6f)
                                {
                                    float rawRoll = Vector3.SignedAngle(curPadW.normalized, desPadW.normalized, thAxisNowW);
                                    padAlignAppliedDeg = Mathf.Clamp(rawRoll, -24f, 24f);
                                    Quaternion preRoll = thProx.rotation;
                                    thProx.rotation = Quaternion.AngleAxis(padAlignAppliedDeg, thAxisNowW) * preRoll;
                                    // Ensure bounded roll never causes thVP/thVI/thVD penetration
                                    for (int rg = 0; rg < 12; rg++)
                                    {
                                        float mnR = float.MaxValue;
                                        if (thVP != null)
                                        {
                                            Matrix4x4 mp = thProx.localToWorldMatrix;
                                            for (int vi = 0; vi < thVP.Length; vi++)
                                            {
                                                if (Vector3.Dot(thVP[vi], thPAxisL) < 0.010f) continue;
                                                float d = EvalLiveArmSignedDist(mp.MultiplyPoint3x4(thVP[vi]), oppPts, oppNrms, out _);
                                                if (d < mnR) mnR = d;
                                            }
                                        }
                                        if (thVI != null)
                                        {
                                            Matrix4x4 mi = thInter.localToWorldMatrix;
                                            for (int vi = 0; vi < thVI.Length; vi++)
                                            {
                                                float d = EvalLiveArmSignedDist(mi.MultiplyPoint3x4(thVI[vi]), oppPts, oppNrms, out _);
                                                if (d < mnR) mnR = d;
                                            }
                                        }
                                        if (thVD != null)
                                        {
                                            Matrix4x4 md = thDist.localToWorldMatrix;
                                            for (int vi = 0; vi < thVD.Length; vi++)
                                            {
                                                float d = EvalLiveArmSignedDist(md.MultiplyPoint3x4(thVD[vi]), oppPts, oppNrms, out _);
                                                if (d < mnR) mnR = d;
                                            }
                                        }
                                        if (mnR >= 0.0010f) break;
                                        padAlignAppliedDeg *= 0.75f;
                                        thProx.rotation = Quaternion.AngleAxis(padAlignAppliedDeg, thAxisNowW) * preRoll;
                                    }
                                }
                            }
                            else if (thFlexP.sqrMagnitude > 1e-6f)
                            {
                                FitLeftThumbPhalanxMesh(thProx, thFlexP.normalized, thVP, new[] { thInter, thDist }, new[] { thVI, thVD }, () => thInter.position, 0.0070f, -6f, 26f * gripScale, 12f * gripScale, 0.0076f,
                                    () => thInter.position, () => Vector3.Lerp(thProx.position, thInter.position, 0.67f), () => Vector3.Lerp(thProx.position, thInter.position, 0.38f));
                            }

                            Vector3[] FilterThumbShaft(Vector3[] src, Vector3 localAxisDir, float minDistM)
                            {
                                if (src == null || src.Length == 0 || localAxisDir.sqrMagnitude < 1e-6f) return src;
                                Vector3 ax = localAxisDir.normalized;
                                var dst = new List<Vector3>(src.Length);
                                for (int vi = 0; vi < src.Length; vi++)
                                {
                                    if (Vector3.Dot(src[vi], ax) >= minDistM) dst.Add(src[vi]);
                                }
                                return dst.Count >= 4 ? dst.ToArray() : src;
                            }
                            Vector3[] thVIShaft = FilterThumbShaft(thVI, thIAxisL, 0.004f);
                            Vector3[] thVDShaft = FilterThumbShaft(thVD, thDAxisL, 0.003f);
                            Vector3 thFlexI = Vector3.Cross(thInter.TransformDirection(thIAxisL).normalized, thInter.TransformDirection(thIPadL).normalized);
                            if (thFlexI.sqrMagnitude > 1e-6f)
                                FitLeftThumbPhalanxMesh(thInter, thFlexI.normalized, thVI, new[] { thDist }, new[] { thVD }, () => thDist.position, 0.0058f, 0f, 24f * gripScale, 10f * gripScale, 0.0070f,
                                    () => thDist.position, () => Vector3.Lerp(thInter.position, thDist.position, 0.67f), () => Vector3.Lerp(thInter.position, thDist.position, 0.34f));

                            Vector3 thFlexD = Vector3.Cross(thDist.TransformDirection(thDAxisL).normalized, thDist.TransformDirection(thDPadL).normalized);
                            if (thFlexD.sqrMagnitude > 1e-6f)
                                FitLeftThumbPhalanxMesh(thDist, thFlexD.normalized, thVD, null, null, () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 1.15f), 0.0048f, 0f, 22f * gripScale, 8f * gripScale, 0.0066f,
                                    () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 1.30f),
                                    () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 0.70f),
                                    () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 0.25f));
                            LastLeftHandSolvedAnglesDiag += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                " ThDeg=({0:F0},{1:F0},{2:F0},Roll={3:+0;-0;0})",
                                Quaternion.Angle(thPBind, thProx.localRotation),
                                Quaternion.Angle(thIBind, thInter.localRotation),
                                Quaternion.Angle(thDBind, thDist.localRotation),
                                padAlignAppliedDeg);
                        }
                        else if (nonXl > 0.01f && _rThumbVertsLocal != null && oppPts != null && oppPts.Length > 0)
                        {
                            // RIGHT THUMB (Cow0/Cow100): Swing OUT of Left Breast (-Z) onto the upper-front ridge of Left Forearm!
                            // Strictly guards BOTH Left Arm skin (>= +0.8mm) AND Left Breast skin (>= +2.0mm) -> ZERO breast burial, natural visible rest!
                            thProx.localRotation = thPBind;
                            thInter.localRotation = thIBind;
                            thDist.localRotation = thDBind;

                            Vector3[] rThVP = _rThumbVertsLocal.Length > 0 ? _rThumbVertsLocal[0] : null;
                            Vector3[] rThVI = _rThumbVertsLocal.Length > 1 ? _rThumbVertsLocal[1] : null;
                            Vector3[] rThVD = _rThumbVertsLocal.Length > 2 ? _rThumbVertsLocal[2] : null;

                            float EvalRightThumbSafeMin(Transform[] jts, Vector3[][] vts, out float minArmOut, out float minBrOut)
                            {
                                minArmOut = float.MaxValue;
                                minBrOut = float.MaxValue;
                                for (int ji = 0; ji < jts.Length; ji++)
                                {
                                    Transform jt = jts[ji];
                                    Vector3[] vl = vts[ji];
                                    if (jt == null || vl == null) continue;
                                    Matrix4x4 mj = jt.localToWorldMatrix;
                                    for (int vi = 0; vi < vl.Length; vi++)
                                    {
                                        Vector3 pw = mj.MultiplyPoint3x4(vl[vi]);
                                        float da = EvalLiveArmSignedDist(pw, oppPts, oppNrms, out _);
                                        if (da < minArmOut) minArmOut = da;
                                        if (liveLBreastPts.Length > 0)
                                        {
                                            float db = EvalLiveArmSignedDist(pw, liveLBreastPts, liveLBreastNrms, out _);
                                            if (db < minBrOut) minBrOut = db;
                                        }
                                    }
                                }
                                return Mathf.Min(minArmOut - 0.0008f, minBrOut - (rawXlSizeT > 0.5f ? 0.0042f : 0.0020f));
                            }

                            // Extend Right Thumb cleanly UPWARD/OUTWARD above the back of Right Hand (never hidden behind dorsum!),
                            // hugging the front-inner skin of lower Left Upper Arm / Left Elbow while staying clear of Left Breast!
                            Vector3 lUpRef = xlForeGripT > 0.01f
                                ? ClosestPointOnSegment(_lLowerArm.position, _lHand.position, thProx.position + _chest.up * 0.008f)
                                : ClosestPointOnSegment(_lUpperArm.position, _lLowerArm.position, thProx.position + _chest.up * 0.019f);
                            Vector3 safeGoalW = lUpRef + _chest.forward * 0.018f + _chest.right * 0.010f + _chest.up * 0.006f;
                            const float kRThArmSafe = 0.0014f;
                            Vector3 thDir0W = (thInter.position - thProx.position);
                            if (thDir0W.sqrMagnitude > 1e-6f)
                            {
                                thDir0W.Normalize();
                                Vector3 toGoalW = Vector3.ProjectOnPlane(safeGoalW - thInter.position, thDir0W);
                                if (toGoalW.sqrMagnitude > 1e-6f)
                                {
                                    Vector3 swingAxW = Vector3.Cross(thDir0W, toGoalW.normalized).normalized;
                                    Quaternion bRotP = thProx.rotation;
                                    float bestDegP = 0f, bestCostP = float.MaxValue;
                                    for (int s = 0; s <= 32; s++)
                                    {
                                        float deg = Mathf.Lerp(-8f, 52f, s / 32f);
                                        thProx.rotation = Quaternion.AngleAxis(deg, swingAxW) * bRotP;
                                        EvalRightThumbSafeMin(new[] { thProx, thInter, thDist }, new[] { rThVP, rThVI, rThVD }, out float mA, out float mB);
                                        float penC = (mA < kRThArmSafe ? (kRThArmSafe - mA) * 240f : 0f) + (mB < 0.0022f ? (0.0022f - mB) * 160f : 0f);
                                        // Keep thInter cleanly visible ABOVE back of Right Hand (y >= thProx.y + 7mm) while guiding flush onto Left Upper Arm!
                                        float visPen = Mathf.Max(0f, (thProx.position.y + 0.007f) - thInter.position.y) * 45f;
                                        float goalErr = Vector3.Distance(thInter.position, safeGoalW) * 10f
                                                      + Mathf.Max(0f, EvalLiveArmSignedDist(thInter.position, oppPts, oppNrms, out _) - 0.0075f) * 10f;
                                        float c = penC + visPen + goalErr + 0.000001f * deg * deg;
                                        if (c < bestCostP) { bestCostP = c; bestDegP = deg; }
                                    }
                                    thProx.rotation = Quaternion.AngleAxis(bestDegP, swingAxW) * bRotP;
                                }
                                // Gentle bounded CMC pad alignment (<= +-24 deg) so Right Thumb pad faces Left Upper Arm skin cleanly
                                int bestAi = 0; float bestSq = float.MaxValue;
                                Vector3 midRef = 0.5f * (thInter.position + thDist.position);
                                for (int ai = 0; ai < oppPts.Length; ai++)
                                {
                                    float d2 = (midRef - oppPts[ai]).sqrMagnitude;
                                    if (d2 < bestSq) { bestSq = d2; bestAi = ai; }
                                }
                                Vector3 armNrmRef = (oppNrms != null && bestAi < oppNrms.Length && oppNrms[bestAi].sqrMagnitude > 1e-6f)
                                    ? oppNrms[bestAi].normalized : (midRef - oppPts[bestAi]).normalized;
                                Vector3 thAxW = (thInter.position - thProx.position).normalized;
                                Vector3 curPad = Vector3.ProjectOnPlane(thProx.TransformDirection(thPPadL), thAxW);
                                Vector3 desPad = Vector3.ProjectOnPlane(-armNrmRef, thAxW);
                                if (curPad.sqrMagnitude > 1e-6f && desPad.sqrMagnitude > 1e-6f)
                                {
                                    float rDeg = Mathf.Clamp(Vector3.SignedAngle(curPad.normalized, desPad.normalized, thAxW), -24f, 24f);
                                    Quaternion preR = thProx.rotation;
                                    thProx.rotation = Quaternion.AngleAxis(rDeg, thAxW) * preR;
                                    EvalRightThumbSafeMin(new[] { thProx, thInter, thDist }, new[] { rThVP, rThVI, rThVD }, out float mA, out float mB);
                                    if (mA < kRThArmSafe || mB < 0.0020f) thProx.rotation = preR;
                                }
                            }

                            void FitRightThumbHinge(Transform jt, Vector3 axW, Vector3[] ownV, Transform[] guardJ, Vector3[][] guardV, System.Func<Vector3> getTipW, float tipRad, float minD, float maxD, float prefD)
                            {
                                if (axW.sqrMagnitude < 1e-6f) return;
                                axW.Normalize();
                                Quaternion bRot = jt.rotation;
                                float bestDeg = minD, bestC = float.MaxValue;
                                for (int s = 0; s <= 24; s++)
                                {
                                    float deg = Mathf.Lerp(minD, maxD, s / 24f);
                                    jt.rotation = Quaternion.AngleAxis(deg, axW) * bRot;
                                    EvalRightThumbSafeMin(guardJ, guardV, out float mA, out float mB);
                                    float tipA = EvalLiveArmSignedDist(getTipW(), oppPts, oppNrms, out _) - tipRad;
                                    float penC = (mA < kRThArmSafe ? (kRThArmSafe - mA) * 280f : 0f) + (mB < 0.0022f ? (0.0022f - mB) * 160f : 0f);
                                    float hugC = Mathf.Max(0f, tipA - 0.0012f) * 16f;
                                    float c = penC + hugC + 0.000001f * (deg - prefD) * (deg - prefD);
                                    if (c < bestC) { bestC = c; bestDeg = deg; }
                                }
                                jt.rotation = Quaternion.AngleAxis(bestDeg, axW) * bRot;
                            }
                            Vector3 rThFlexI = Vector3.Cross(thInter.TransformDirection(thIAxisL).normalized, thInter.TransformDirection(thIPadL).normalized);
                            FitRightThumbHinge(thInter, rThFlexI, rThVI, new[] { thInter, thDist }, new[] { rThVI, rThVD }, () => thDist.position, 0.0058f, 0f, 36f * gripScale, 18f * gripScale);
                            Vector3 rThFlexD = Vector3.Cross(thDist.TransformDirection(thDAxisL).normalized, thDist.TransformDirection(thDPadL).normalized);
                            FitRightThumbHinge(thDist, rThFlexD, rThVD, new[] { thDist }, new[] { rThVD }, () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 1.15f), 0.0048f, 0f, 28f * gripScale, 14f * gripScale);
                            LastRightHandFingerDiag += string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                " RThAng=({0:F0},{1:F0},{2:F0}) ThI=({3:F3},{4:F3},{5:F3})",
                                Quaternion.Angle(thPBind, thProx.localRotation),
                                Quaternion.Angle(thIBind, thInter.localRotation),
                                Quaternion.Angle(thDBind, thDist.localRotation),
                                thInter.position.x, thInter.position.y, thInter.position.z);
                        }
                        else
                        {
                            Vector3 thFlexP = Vector3.Cross(thProx.TransformDirection(thPAxisL).normalized, thProx.TransformDirection(thPPadL).normalized);
                            if (thFlexP.sqrMagnitude > 1e-6f)
                                FitJointToLiveSkin(thProx, thFlexP.normalized, () => thInter.position, () => 0.5f * (thProx.position + thInter.position), 0.0120f, 0.0022f, -26f, 44f * gripScale, 16f * gripScale, false);

                            Vector3 thFlexI = Vector3.Cross(thInter.TransformDirection(thIAxisL).normalized, thInter.TransformDirection(thIPadL).normalized);
                            if (thFlexI.sqrMagnitude > 1e-6f)
                                FitJointToLiveSkin(thInter, thFlexI.normalized, () => thDist.position, () => 0.5f * (thInter.position + thDist.position), 0.0115f, 0.0022f, -22f, 46f * gripScale, 18f * gripScale, false);

                            Vector3 thFlexD = Vector3.Cross(thDist.TransformDirection(thDAxisL).normalized, thDist.TransformDirection(thDPadL).normalized);
                            if (thFlexD.sqrMagnitude > 1e-6f)
                                FitJointToLiveSkin(thDist, thFlexD.normalized, () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 1.35f), () => thDist.position + thDist.TransformDirection(thDAxisL).normalized * (thTipLen * 0.65f), 0.0110f, 0.0024f, -20f, 44f * gripScale, 18f * gripScale, false);
                        }

                        if (w < 0.999f)
                        {
                            thProx.localRotation  = Quaternion.Slerp(oTP, thProx.localRotation, w);
                            thInter.localRotation = Quaternion.Slerp(oTI, thInter.localRotation, w);
                            thDist.localRotation  = Quaternion.Slerp(oTD, thDist.localRotation, w);
                        }
                    }
                }

                bool usePlayFingerCache = Application.isPlaying || forcePlayModeCacheForTest;
                bool isFingerSettled = (w >= 0.995f) && (animator == null || !animator.IsInTransition(0)) && _fcSettledFrames >= 2;
                int fcFingerVariantKey = ComputeForearmCradleVariantKey(rawXlSizeT);
                if (usePlayFingerCache && _fcPlayVariantCache.TryGetValue(fcFingerVariantKey, out ForearmCradlePlaySolution fcSol) &&
                    fcSol.lFingers != null && fcSol.rFingers != null)
                {
                    ApplyCachedRotArray(_lFingerJoints, fcSol.lFingers, w);
                    ApplyCachedRotArray(_rFingerJoints, fcSol.rFingers, w);
                    ApplyCachedThumb(_lThumbProx, _lThumbInter, _lThumbDist, fcSol.lThumb, w);
                    ApplyCachedThumb(_rThumbProx, _rThumbInter, _rThumbDist, fcSol.rThumb, w);
                }
                else if (usePlayFingerCache && !isFingerSettled)
                {
                    // During the ~0.25s entry transition ramp (before w reaches 1.0), smoothly curl fingers without hitching or poisoning cache!
                    float rampCurl = 32f * w;
                    if (rampCurl > 0.25f)
                    {
                        ApplyFingerGripCurl(_lHand, _lFingerJoints, _lRadialLocal, _lThumbProx, _lThumbInter, _lThumbDist, rampCurl, true);
                        ApplyFingerGripCurl(_rHand, _rFingerJoints, _rRadialLocal, _rThumbProx, _rThumbInter, _rThumbDist, rampCurl, false);
                    }
                }
                else
                {
                    FitFingersToLiveArmSurface(_rHand, _rFingerJoints, _rFingerBindLocalRot, _rFingerFlexAxisInHand, _rFingerDistalAxisL,
                        _rThumbProx, _rThumbInter, _rThumbDist, _rThProxBindLocalRot, _rThInterBindLocalRot, _rThDistBindLocalRot,
                        _rThProxAxisL, _rThProxPadL, _rThInterAxisL, _rThInterPadL, _rThDistAxisL, _rThDistPadL, liveLArmPts, liveLArmNrms);
                    FitFingersToLiveArmSurface(_lHand, _lFingerJoints, _lFingerBindLocalRot, _lFingerFlexAxisInHand, _lFingerDistalAxisL,
                        _lThumbProx, _lThumbInter, _lThumbDist, _lThProxBindLocalRot, _lThInterBindLocalRot, _lThDistBindLocalRot,
                        _lThProxAxisL, _lThProxPadL, _lThInterAxisL, _lThInterPadL, _lThDistAxisL, _lThDistPadL, nearRArmPts, nearRArmNrms);
                    var capL = CaptureRotArray(_lFingerJoints);
                    var capR = CaptureRotArray(_rFingerJoints);
                    var capThL = CaptureThumb(_lThumbProx, _lThumbInter, _lThumbDist);
                    var capThR = CaptureThumb(_rThumbProx, _rThumbInter, _rThumbDist);
                    if (_lastSolvedFcSolution.variantKey == fcFingerVariantKey)
                    {
                        _lastSolvedFcSolution.lFingers = capL;
                        _lastSolvedFcSolution.rFingers = capR;
                        _lastSolvedFcSolution.lThumb = capThL;
                        _lastSolvedFcSolution.rThumb = capThR;
                        _hasLastSolvedFcSolution = true;
                    }
                    if (usePlayFingerCache && isFingerSettled && _fcPlayVariantCache.TryGetValue(fcFingerVariantKey, out ForearmCradlePlaySolution solToStore))
                    {
                        solToStore.lFingers = capL;
                        solToStore.rFingers = capR;
                        solToStore.lThumb = capThL;
                        solToStore.rThumb = capThR;
                        _fcPlayVariantCache[fcFingerVariantKey] = solToStore;
                    }
                }
            }
            else
            {
                // Non-partner scenes: reuse girl.vmd's natural curled finger pose cleanly
                float baseCurl = (elbowGripFingerCurlDeg < 35f ? Mathf.Min(elbowGripFingerCurlDeg, 12f) : 0f) * w;
                if (baseCurl > 1e-2f)
                {
                    ApplyFingerGripCurl(_lHand, _lFingerJoints, _lRadialLocal, _lThumbProx, _lThumbInter, _lThumbDist, baseCurl, true);
                    ApplyFingerGripCurl(_rHand, _rFingerJoints, _rRadialLocal, _rThumbProx, _rThumbInter, _rThumbDist, baseCurl, false);
                }
            }

            // GPZ BREAST CONTACT FRAMES:
            //   - Cow0/Cow100 supine-partner mode (nonXl=1): tilts squish normal backward (-_chest.forward) + upward (+_chest.up)
            //     and locks GPZ_Squish stop-planes directly to the live pressing forearms across the lower-front breast slope
            //     ("腕で胸を押さえつけながら持ち上げる", zero air gap + soft upward flesh bulge, >3.5cm clear of nipples -> CraterVerts == 0!).
            //   - PlusXL (xlSizeT=1 -> nonXl=0) & non-partner scenes: pure +_chest.up under-shelf support ("腕に胸を乗せて持ち上げる", 100% preserved!).
            if (_forearmCradleSupinePartnerMode && nonXl > 0.01f && _forearmCradlePressInM > 1e-4f)
            {
                float pressBackDeg = 44f * nonXl;
                float pressBackRad = pressBackDeg * Mathf.Deg2Rad;
                Vector3 pressUp = (_chest.up * Mathf.Cos(pressBackRad) - _chest.forward * Mathf.Sin(pressBackRad)).normalized;
                Vector3 rayDirW = -pressUp;

                Vector3 sqOffC = Vector3.Lerp(new Vector3(0f, 0.030f, -0.030f), new Vector3(0f, 0.012f, -0.005f), rawXlSizeT);
                Vector3 sqCenterC_L = mndC_L + sqOffC;
                Vector3 sqCenterC_R = mndC_R + sqOffC;
                Vector3 centerW_L = _chest.TransformPoint(sqCenterC_L);
                Vector3 centerW_R = _chest.TransformPoint(sqCenterC_R);

                Vector3 probeR_R = _chest.TransformPoint(new Vector3(mndC_R.x, mndC_R.y - 0.010f, mndC_R.z + 0.042f));
                Vector3 probeL_R = _chest.TransformPoint(new Vector3(mndC_R.x * 0.65f, mndC_R.y - 0.032f, mndC_R.z + 0.042f));
                Vector3 skinR_onR = ClosestPointOnSegment(_rLowerArm.position, _rHand.position, probeR_R) + pressUp * 0.0185f;
                Vector3 skinL_onR = ClosestPointOnSegment(_lLowerArm.position, _lHand.position, probeL_R) + pressUp * 0.0175f;
                Vector3 bestContactR = Vector3.Dot(skinR_onR - centerW_R, rayDirW) <= Vector3.Dot(skinL_onR - centerW_R, rayDirW)
                    ? skinR_onR : skinL_onR;

                Vector3 probeL_L = _chest.TransformPoint(new Vector3(mndC_L.x, mndC_L.y - 0.024f, mndC_L.z + 0.042f));
                Vector3 probeR_L = _chest.TransformPoint(new Vector3(mndC_L.x * 0.75f, mndC_L.y - 0.008f, mndC_L.z + 0.042f));
                Vector3 skinL_onL = ClosestPointOnSegment(_lLowerArm.position, _lHand.position, probeL_L) + pressUp * 0.0185f;
                Vector3 skinR_onL = ClosestPointOnSegment(_rLowerArm.position, _rHand.position, probeR_L) + pressUp * 0.0170f;
                Vector3 bestContactL = Vector3.Dot(skinL_onL - centerW_L, rayDirW) <= Vector3.Dot(skinR_onL - centerW_L, rayDirW)
                    ? skinL_onL : skinR_onL;

                LastBreastMoundCenterWorldL = centerW_L;
                LastBreastMoundCenterWorldR = centerW_R;
                LastBreastBottomWorldL = botW_L;
                LastBreastBottomWorldR = botW_R;
                LastForearmContactWorldL = bestContactL;
                LastForearmPressNormalWorldL = pressUp;
                LastForearmContactWorldR = bestContactR;
                LastForearmPressNormalWorldR = pressUp;
                LastForearmClearanceMmL = -_forearmCradlePressInM * 1000f;
                LastForearmClearanceMmR = -_forearmCradlePressInM * 1000f;
                LastLiveContactWorldL = LastForearmContactWorldL;
                LastLiveNormalWorldL = -pressUp;
                LastPalmNormalWorldL = pressUp;
            }
            else
            {
                float pressBackDeg = _forearmCradleSupinePartnerMode ? (20f * nonXl) : 0f;
                float pressBackRad = pressBackDeg * Mathf.Deg2Rad;
                Vector3 pressUp = (_chest.up * Mathf.Cos(pressBackRad) - _chest.forward * Mathf.Sin(pressBackRad)).normalized;
                float safePen = (_forearmCradleSupinePartnerMode && nonXl > 0.01f)
                    ? Mathf.Lerp(Mathf.Clamp(indentM, 0.004f, 0.007f), 0.0068f, nonXl)
                    : Mathf.Clamp(indentM, 0.004f, 0.007f);
                Vector3 contactFwdOff = (_forearmCradleSupinePartnerMode && nonXl > 0.01f)
                    ? (_chest.forward * (0.010f * nonXl))
                    : Vector3.zero;

                Vector3 sqCenterC_L = new Vector3(botC_L.x, Mathf.Max(mndC_L.y, botC_L.y + 0.055f), Mathf.Max(botC_L.z, mndC_L.z));
                Vector3 sqCenterC_R = new Vector3(botC_R.x, Mathf.Max(mndC_R.y, botC_R.y + 0.055f), Mathf.Max(botC_R.z, mndC_R.z));
                if (_forearmCradleSupinePartnerMode && xlSizeT > 0.5f)
                {
                    // Anchor PlusXL underside squish center to the actual breast mound front-bottom so back chest-wall
                    // vertices never cross the squish cutoff when breasts are pitched upward onto the forearm cradle.
                    sqCenterC_L = new Vector3(mndC_L.x, mndC_L.y + 0.025f, mndC_L.z + 0.015f);
                    sqCenterC_R = new Vector3(mndC_R.x, mndC_R.y + 0.025f, mndC_R.z + 0.015f);
                }

                LastBreastMoundCenterWorldL = _chest.TransformPoint(sqCenterC_L);
                LastBreastMoundCenterWorldR = _chest.TransformPoint(sqCenterC_R);
                LastBreastBottomWorldL = botW_L;
                LastBreastBottomWorldR = botW_R;
                if (_forearmCradleSupinePartnerMode && xlSizeT > 0.5f)
                {
                    Vector3 foreTopL = ClosestPointOnSegment(_rLowerArm.position, _rHand.position, botW_L) + pressUp * 0.017f;
                    Vector3 foreTopR = ClosestPointOnSegment(_rLowerArm.position, _rHand.position, botW_R) + pressUp * 0.017f;
                    float xlSafePen = Mathf.Max(0.001f, safePen - 0.0045f);
                    float capUpL = Vector3.Dot(botW_L + pressUp * xlSafePen - LastBreastMoundCenterWorldL, -pressUp);
                    float foreUpL = Vector3.Dot(foreTopL - LastBreastMoundCenterWorldL, -pressUp);
                    LastForearmContactWorldL = (foreUpL >= capUpL) ? foreTopL : (botW_L + pressUp * xlSafePen);
                    float capUpR = Vector3.Dot(botW_R + pressUp * xlSafePen - LastBreastMoundCenterWorldR, -pressUp);
                    float foreUpR = Vector3.Dot(foreTopR - LastBreastMoundCenterWorldR, -pressUp);
                    LastForearmContactWorldR = (foreUpR >= capUpR) ? foreTopR : (botW_R + pressUp * xlSafePen);
                }
                else
                {
                    LastForearmContactWorldL = botW_L + contactFwdOff + pressUp * safePen;
                    LastForearmContactWorldR = botW_R + contactFwdOff + pressUp * safePen;
                }
                LastForearmPressNormalWorldL = pressUp;
                LastForearmPressNormalWorldR = pressUp;
                LastForearmClearanceMmL = -safePen * 1000f;
                LastForearmClearanceMmR = -safePen * 1000f;
                LastLiveContactWorldL = LastForearmContactWorldL;
                LastLiveNormalWorldL = -pressUp;
                LastPalmNormalWorldL = pressUp;
            }
            LastAppliedOffsetChestL = _chest.InverseTransformDirection(_lHand.position - origWristL);
            LastAppliedOffsetChestR = _chest.InverseTransformDirection(_rHand.position - origWristR);
            LastAppliedWristDorsiflexDeg = 0f;

            // Diagnostic metrics for elbow grip & forearm clearance
            LastRightHandToLeftElbowCm = Vector3.Distance(GetRightPalmWorldPosition(), _lLowerArm.position) * 100f;
            LastLeftHandToRightElbowCm = Vector3.Distance(GetLeftPalmWorldPosition(), _rLowerArm.position) * 100f;
            LastForearmSeparationCm = SegmentSegmentDistance(_lLowerArm.position, _lHand.position, _rLowerArm.position, _rHand.position) * 100f;
        }

        /// <summary>
        /// Lateral arm-squeeze pose ("両腕で胸を外側から挟み込む"):
        ///   - Preserves the clip's natural uncrossed arm-flank silhouette, wrist orientation, and finger pose
        ///     (ZERO palm-on-breast grab or crossed-arm override).
        ///   - Dynamically fits Left &amp; Right elbows/forearms flush against the live deformed outer breast wall
        ///     across Cow0 / Cow100 / PlusXL so forearms press cleanly inward (~4mm soft indentation) without clipping.
        ///   - Emits strictly lateral inward GPZ_Squish press frames (+_chest.right for L, -_chest.right for R)
        ///     for soft side compression &amp; upward/cleavage flesh bulge with zero nipple/crater artifacts.
        /// </summary>
        private void ApplyLateralArmSqueezeIK(float shoulderPoleDeg)
        {
            float w = CurrentBodyFitWeight;
            if (w <= 1e-4f) return;

            Transform bL = softBody.breastLeft;
            Transform bR = softBody.breastRight;

            Vector3 outW_L = bL.TransformPoint(_outerWallLocalL);
            Vector3 outW_R = bR.TransformPoint(_outerWallLocalR);
            Vector3 mndW_L = bL.TransformPoint(_moundCenterLocalL);
            Vector3 mndW_R = bR.TransformPoint(_moundCenterLocalR);
            Vector3 botW_L = bL.TransformPoint(_underShelfLocalL);
            Vector3 botW_R = bR.TransformPoint(_underShelfLocalR);

            Vector3 outC_L = _chest.InverseTransformPoint(outW_L);
            Vector3 outC_R = _chest.InverseTransformPoint(outW_R);
            Vector3 liveMndC_L = _chest.InverseTransformPoint(mndW_L);
            Vector3 liveMndC_R = _chest.InverseTransformPoint(mndW_R);

            // Use REST-pose chest-local breast anchors for arm IK so SoftBody's secondary spring bounce / pitch / yaw
            // NEVER feeds back into the arm trajectory (zero trajectory wobble!).
            Vector3 restOutC_L = _hasRestBreastChestCache ? _restOuterWallChestL : outC_L;
            Vector3 restOutC_R = _hasRestBreastChestCache ? _restOuterWallChestR : outC_R;
            Vector3 restMndC_L = _hasRestBreastChestCache ? _restMoundCenterChestL : liveMndC_L;
            Vector3 restMndC_R = _hasRestBreastChestCache ? _restMoundCenterChestR : liveMndC_R;

            Vector3 origWrW_L = _lHand.position;
            Vector3 origWrW_R = _rHand.position;
            Quaternion origRotL = _lHand.rotation;
            Quaternion origRotR = _rHand.rotation;

            float xlT = softBody != null ? Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f) : 0f;
            float cowT = softBody != null ? Mathf.Clamp01(softBody.rigTuning.breastsCowWeight / 100f) : 1f;
            float nonXl = 1f - xlT;

            void FitSideArm(
                Transform shoulder, Transform upperArm, Transform lowerArm, Transform hand,
                float outSign, Vector3 restOutC, Vector3 restMndC, Quaternion origHandRot,
                ref float smoothedFlex01, ref bool hasTraj, ref Vector3 smoothElC, ref Vector3 smoothWrC, ref Vector3 prevRawWrC)
            {
                if (upperArm == null || lowerArm == null || hand == null) return;
                // Lap M7 ONLY: constant chest-local shoulder brace (zero dynamic lag) applied BEFORE reading uaC
                // so EnforceMinElbowBendReach & 2-bone IK keep the exact original arm bend triangle & natural ~10 deg front angle!
                if ((_lapM7ElbowAbdomenGuardActive || _lapM7PlusXLArmBreastGuardActive) &&
                    !_lateralSqueezePartnerGuardEnabled && shoulder != null && w > 1e-4f)
                {
                    float braceUpM = _lapM7ElbowAbdomenGuardActive ? 0.029f : 0.024f;
                    Vector3 curClav = upperArm.position - shoulder.position;
                    float clavLen = curClav.magnitude;
                    if (clavLen > 1e-4f)
                    {
                        Vector3 desClav = (curClav + _chest.up * (braceUpM * w)).normalized;
                        shoulder.rotation = Quaternion.FromToRotation(curClav / clavLen, desClav) * shoulder.rotation;
                    }
                }
                Vector3 uaC = _chest.InverseTransformPoint(upperArm.position);
                Vector3 elC = _chest.InverseTransformPoint(lowerArm.position);
                Vector3 wrC = _chest.InverseTransformPoint(hand.position);
                Vector3 origForeDirW = (hand.position - lowerArm.position).normalized;

                float len1C = Mathf.Max(0.12f, Vector3.Distance(uaC, elC));
                float len2C = Mathf.Max(0.12f, Vector3.Distance(elC, wrC));
                // Law of Cosines minimum shoulder-to-wrist distance:
                //   - Kneel M6 (partnerGuard): 24 deg singularity guard (~85mm)
                //   - Lap M7 Cow100/Cow0 (_lapM7ElbowAbdomenGuardActive ONLY): 33 deg floor (safely >= 30 deg gate; prevents
                //     EnforceMinElbowBendReach from clamping wrists downward during peak upstroke -> corrY(br,arm) = +0.98!)
                //   - All other motions: 42 deg floor (100% bit-identical!)
                float cosMinBend = _lateralSqueezePartnerGuardEnabled
                    ? 0.9135455f
                    : (_lapM7ElbowAbdomenGuardActive ? 0.8386706f : 0.7431448f);
                float minBendReachSq = Mathf.Max(0.0068f, len1C * len1C + len2C * len2C - 2f * len1C * len2C * cosMinBend);
                void EnforceMinElbowBendReach(ref Vector3 tElC, ref Vector3 tWrC, float headroomY = 0f)
                {
                    float dxW = tWrC.x - uaC.x;
                    float dzW = tWrC.z - uaC.z;
                    float horizSq = dxW * dxW + dzW * dzW;
                    if (horizSq < minBendReachSq)
                    {
                        float reqDropY = Mathf.Sqrt(minBendReachSq - horizSq);
                        float maxWrY = uaC.y - reqDropY - headroomY;
                        const float band = 0.010f;
                        float d = tWrC.y - maxWrY;
                        float clampedWrY = maxWrY + 0.5f * (d - Mathf.Sqrt(d * d + band * band));
                        float dropDelta = clampedWrY - tWrC.y;
                        tWrC.y = clampedWrY;
                        tElC.y += dropDelta * 0.45f;
                    }
                }

                // Stateless analytical posture-squeezed outer breast skin X:
                // Accounts for active posture lateral squeeze, inward yaw, and smooth pump-phase gather without live spring bounce!
                float halfW = Mathf.Max(0.025f, Mathf.Abs(restOutC.x - restMndC.x));
                float yawRad = Mathf.Abs(_lastLatArmInwardYawDeg) * Mathf.Deg2Rad;
                float posturePhaseTuck = _lateralSqueezePartnerGuardEnabled
                    ? Mathf.Lerp(-0.004f, 0.008f, _lateralSqueezePumpPhase01)
                    : 0.0075f;
                float flankInwardShift =
                    halfW * _lastLatArmLatSqueeze +
                    Mathf.Sin(yawRad) * halfW * 0.56f +
                    0.011f * CurrentSqueezeStrength +
                    posturePhaseTuck;
                float minEffFloor = Mathf.Abs(restMndC.x) + (_lateralSqueezePartnerGuardEnabled
                    ? Mathf.Lerp(0.0335f, 0.0242f, _lateralSqueezePumpPhase01)
                    : 0.0175f);
                float effOutAbsX = Mathf.Max(minEffFloor, Mathf.Abs(restOutC.x) - flankInwardShift);
                // Lap M7 ONLY: constant chest-local outward/inward flank offset
                if (!_lateralSqueezePartnerGuardEnabled)
                {
                    if (_lapM7PlusXLArmBreastGuardActive) effOutAbsX += 0.011f;
                    else if (_lapM7ElbowAbdomenGuardActive) effOutAbsX -= 0.009f;
                }
                Vector3 effOutC = new Vector3(outSign * effOutAbsX, restOutC.y, restOutC.z);

                float armSkinRad = 0.0205f;
                float pressIndent = Mathf.Lerp(0.0055f, Mathf.Lerp(0.0135f, 0.0095f, cowT), nonXl) + _lateralSqueezeExtraPressM;
                float desiredContactX = effOutC.x + outSign * (armSkinRad - pressIndent);

                float origArmBandX = Mathf.Lerp(elC.x, wrC.x, 0.36f);
                float dx = desiredContactX - origArmBandX;

                Vector3 tgtElC = elC;
                Vector3 tgtWrC = wrC;
                tgtElC.x = elC.x + dx - outSign * 0.010f;
                tgtWrC.x = wrC.x + dx * 0.94f;

                // Rail-steady lateral squeeze plane: damps ~85-90% of raw VMD lateral (elC.x - wrC.x) wobble across all variants!
                float wrHeightTuck = Mathf.Clamp((wrC.y - restMndC.y - 0.088f) * 0.12f, -0.004f, 0.005f) * nonXl;
                float elPull = Mathf.Lerp(0.75f, 0.88f, nonXl);
                float wrPull = Mathf.Lerp(0.72f, 0.84f, nonXl);
                float elGoalX = desiredContactX - outSign * (0.005f + wrHeightTuck * 0.5f);
                float wrGoalX = outSign * (effOutAbsX * Mathf.Lerp(0.84f, Mathf.Lerp(0.80f, 0.86f, cowT), nonXl) + 0.006f - wrHeightTuck);
                tgtElC.x = Mathf.Lerp(tgtElC.x, elGoalX, elPull);
                tgtWrC.x = Mathf.Lerp(tgtWrC.x, wrGoalX, wrPull) - outSign * wrHeightTuck;

                if (nonXl > 1e-4f)
                {
                    tgtWrC.z -= Mathf.Lerp(0.010f, 0.004f, cowT) * nonXl;
                    tgtElC.z += Mathf.Lerp(0.004f, 0.002f, cowT) * nonXl;
                }

                // C-infinity smooth anti-clipping inner core guards anchored to posture-squeezed effOutAbsX
                float SoftMinAbs(float absVal, float minFloor, float blendBand)
                {
                    float d = absVal - minFloor;
                    return minFloor + 0.5f * (d + Mathf.Sqrt(d * d + blendBand * blendBand));
                }
                float guardBand = Mathf.Lerp(0.008f, 0.004f, nonXl);
                float wrGuardAdj = nonXl > 1e-4f ? Mathf.Clamp((wrC.y - restMndC.y - 0.088f) * 0.12f, -0.004f, 0.005f) * nonXl : 0f;
                float extraTuckM = _lateralSqueezeExtraPressM * 0.85f;
                float minElbOutX = Mathf.Max(
                    Mathf.Abs(restMndC.x) - 0.004f,
                    effOutAbsX - 0.009f - extraTuckM);
                tgtElC.x = outSign * SoftMinAbs(Mathf.Abs(tgtElC.x), minElbOutX, guardBand);

                float minWrOutX = Mathf.Max(
                    Mathf.Abs(restMndC.x) * 0.62f + 0.008f,
                    effOutAbsX * 0.74f + 0.005f - wrGuardAdj - extraTuckM);
                tgtWrC.x = outSign * SoftMinAbs(Mathf.Abs(tgtWrC.x), minWrOutX, guardBand);

                // Smooth jiggle-free forearm Y alignment using restMndC.y (zero SoftBody bounce feedback!)
                // On Kneel M6 (partnerGuard), never pull the clip's natural arm height downward.
                float rawDyBand = (restMndC.y - Mathf.Lerp(elC.y, wrC.y, 0.35f)) * 0.22f;
                float dyBand = _lateralSqueezePartnerGuardEnabled ? Mathf.Max(0f, rawDyBand) : rawDyBand;
                tgtElC.y += dyBand;
                tgtWrC.y += dyBand * 0.75f;

                // Keep Kneel M6 arms at original motion height (zero downward headroom drop!), while preserving Lap M7 bit-identically!
                float pumpHeadroomY = 0f;
                if (_lateralSqueezePartnerGuardEnabled)
                {
                    tgtElC.z -= _lateralSqueezeShoulderBackM * 0.45f;
                    tgtWrC.z -= _lateralSqueezeShoulderBackM * 0.65f;
                }
                EnforceMinElbowBendReach(ref tgtElC, ref tgtWrC, pumpHeadroomY);

                float pumpArmDy = (_lateralSqueezePumpSpanM > 1e-4f)
                    ? (Mathf.Lerp(-0.55f, 0.45f, _lateralSqueezePumpPhase01) * _lateralSqueezePumpSpanM * 1.35f)
                    : 0f;
                tgtElC.y += pumpArmDy * 0.90f;
                tgtWrC.y += pumpArmDy;

                // Lap PlusXL M7 ONLY: align frontal forearm angle cleanly to ~10 deg outward from ground vertical
                if (!_lateralSqueezePartnerGuardEnabled && _lapM7PlusXLArmBreastGuardActive)
                {
                    tgtElC.x -= outSign * 0.006f;
                    tgtWrC.x += outSign * 0.008f;
                }

                // Lightweight Chest-local C1 trajectory filter (tau=24ms; snaps on state entry or phase jump >30mm -> zero bleed!)
                float dt = Mathf.Clamp(_lastStepDt, 1e-4f, 0.05f);
                if (!hasTraj || w < 0.05f || (wrC - prevRawWrC).sqrMagnitude > 0.0009f)
                {
                    smoothElC = tgtElC;
                    smoothWrC = tgtWrC;
                    hasTraj = true;
                }
                else
                {
                    float aTraj = 1f - Mathf.Exp(-dt / 0.024f);
                    smoothElC = Vector3.Lerp(smoothElC, tgtElC, aTraj);
                    smoothWrC = Vector3.Lerp(smoothWrC, tgtWrC, aTraj);
                }
                prevRawWrC = wrC;

                Vector3 elW = _chest.TransformPoint(Vector3.Lerp(elC, smoothElC, w));
                Vector3 wrW = _chest.TransformPoint(Vector3.Lerp(wrC, smoothWrC, w));

                Vector3 newForeDirW = (wrW - elW).sqrMagnitude > 1e-6f ? (wrW - elW).normalized : origForeDirW;
                Quaternion foreDelta = Quaternion.FromToRotation(origForeDirW, newForeDirW);
                Quaternion tgtHandRot = Quaternion.Slerp(origHandRot, foreDelta * origHandRot, w * 0.65f);

                SolveTwoBoneArmIKWithPoleTarget(upperArm, lowerArm, hand, wrW, elW, tgtHandRot, outSign * -shoulderPoleDeg * w);

                // Continuous 12-step binary-searched + C1-smoothed partner obstacle guard for 01-5 (Kneel M6):
                // Uses parallel -Z retraction + EnforceMinElbowBendReach (NEVER folds wrist up into the shoulder singularity!)
                if (_lateralSqueezePartnerGuardEnabled && _extHandMaxZEnabled && _extHandObstacleSignedClearFn != null && w > 1e-4f)
                {
                    bool isLeftSide = outSign < 0f;
                    Vector3[] hVertsL = isLeftSide ? _lHandAllLocalPts : _rHandAllLocalPts;
                    Vector3[][] fVertsL = isLeftSide ? _lFingerVertsLocal : _rFingerVertsLocal;
                    Transform[] fJoints = isLeftSide ? _lFingerJoints : _rFingerJoints;
                    Vector3 charFwdXZ = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                    charFwdXZ = charFwdXZ.sqrMagnitude > 1e-6f ? charFwdXZ.normalized : Vector3.forward;
                    float EvalArmMinClear()
                    {
                        float minC = 999f;
                        for (int si = 1; si <= 6; si++)
                        {
                            Vector3 p = Vector3.Lerp(lowerArm.position, hand.position, si / 6f);
                            float c = _extHandObstacleSignedClearFn(p + charFwdXZ * 0.022f) - 0.004f;
                            if (c < minC) minC = c;
                        }
                        if (hVertsL != null)
                        {
                            for (int vi = 0; vi < hVertsL.Length; vi += 3)
                            {
                                float c = _extHandObstacleSignedClearFn(hand.TransformPoint(hVertsL[vi]));
                                if (c < minC) minC = c;
                            }
                        }
                        if (fJoints != null && fVertsL != null)
                        {
                            for (int fi = 0; fi < fJoints.Length && fi < fVertsL.Length; fi++)
                            {
                                Transform fj = fJoints[fi];
                                var arr = fVertsL[fi];
                                if (fj == null || arr == null) continue;
                                for (int vi = 0; vi < arr.Length; vi += 3)
                                {
                                    float c = _extHandObstacleSignedClearFn(fj.TransformPoint(arr[vi]));
                                    if (c < minC) minC = c;
                                }
                            }
                        }
                        return minC;
                    }

                    Vector3 baseElC = _chest.InverseTransformPoint(elW) - new Vector3(0f, pumpArmDy * 0.90f * w, 0f);
                    Vector3 baseWrC = _chest.InverseTransformPoint(wrW) - new Vector3(0f, pumpArmDy * w, 0f);
                    Vector3 baseFVec = baseWrC - baseElC;
                    float poleRoll = outSign * -shoulderPoleDeg * w;
                    void ApplyFlex01(float flex01)
                    {
                        float extraBackM = 0.028f * flex01;
                        float extraDeg = 6.0f * flex01;
                        float r = extraDeg * Mathf.Deg2Rad;
                        float cR = Mathf.Cos(r), sR = Mathf.Sin(r);
                        Vector3 gElC = baseElC + new Vector3(0f, 0f, -extraBackM * 0.65f);
                        Vector3 gWrC = baseElC + new Vector3(
                            baseFVec.x,
                            baseFVec.y * cR + baseFVec.z * sR,
                            (baseFVec.z * cR - baseFVec.y * sR) - extraBackM);
                        EnforceMinElbowBendReach(ref gElC, ref gWrC, 0f);
                        gElC.y += pumpArmDy * 0.90f * w;
                        gWrC.y += pumpArmDy * w;
                        Vector3 gElW = _chest.TransformPoint(gElC);
                        Vector3 gWrW = _chest.TransformPoint(gWrC);
                        Vector3 gDirW = (gWrW - gElW).sqrMagnitude > 1e-6f ? (gWrW - gElW).normalized : newForeDirW;
                        Quaternion handBaseRot = Quaternion.Slerp(origHandRot, Quaternion.FromToRotation(origForeDirW, gDirW) * origHandRot, w * 0.65f);
                        // Gently tilt fingertips upward/back away from standing partner without dropping arm height!
                        Quaternion handPitchBack = Quaternion.AngleAxis(-24f * flex01 * w, _chest.right);
                        SolveTwoBoneArmIKWithPoleTarget(upperArm, lowerArm, hand, gWrW, gElW, handPitchBack * handBaseRot, poleRoll);
                    }

                    float reqMargin = _extHandObstacleMarginM + 0.005f;
                    float reqFlex01 = 0f;
                    if (EvalArmMinClear() < reqMargin)
                    {
                        float lo = 0f, hi = 1f;
                        for (int bi = 0; bi < 12; bi++)
                        {
                            float mid = 0.5f * (lo + hi);
                            ApplyFlex01(mid);
                            if (EvalArmMinClear() < reqMargin) lo = mid;
                            else hi = mid;
                        }
                        reqFlex01 = hi;
                    }

                    if (smoothedFlex01 < 0f)
                    {
                        smoothedFlex01 = reqFlex01;
                    }
                    else
                    {
                        float tau = reqFlex01 > smoothedFlex01 ? 0.018f : 0.042f;
                        smoothedFlex01 = Mathf.Lerp(smoothedFlex01, reqFlex01, 1f - Mathf.Exp(-dt / tau));
                    }

                    if (smoothedFlex01 > 1e-4f)
                        ApplyFlex01(smoothedFlex01);
                    else
                        SolveTwoBoneArmIKWithPoleTarget(upperArm, lowerArm, hand, wrW, elW, tgtHandRot, poleRoll);
                }
            }

            FitSideArm(_lShoulder, _lUpperArm, _lLowerArm, _lHand, -1f, restOutC_L, restMndC_L, origRotL,
                ref _smoothedPartnerFlex01L, ref _hasLatSqueezeTrajL, ref _smoothLatElC_L, ref _smoothLatWrC_L, ref _prevRawLatWrC_L);
            FitSideArm(_rShoulder, _lUpperArm != null ? _rUpperArm : null, _rLowerArm, _rHand, +1f, restOutC_R, restMndC_R, origRotR,
                ref _smoothedPartnerFlex01R, ref _hasLatSqueezeTrajR, ref _smoothLatElC_R, ref _smoothLatWrC_R, ref _prevRawLatWrC_R);

            // Read-only exact 3D capsule-to-live-breast-mesh skin distance evaluation (modifies ZERO arm bones -> 0.00mm wobble!):
            Vector3 MeasureReadOnlyFlankContact3D(
                Transform upperArm, Transform lowerArm, Transform hand, Transform breastBone,
                Vector3[] surfPtsLocal, float outSign, Vector3 liveMndC, out float skinGap3DMm)
            {
                skinGap3DMm = 0f;
                if (upperArm == null || lowerArm == null || hand == null || breastBone == null ||
                    surfPtsLocal == null || surfPtsLocal.Length == 0)
                {
                    return liveMndC;
                }

                Matrix4x4 bToChest = _chest.worldToLocalMatrix * breastBone.localToWorldMatrix;
                Vector3 uaC = _chest.InverseTransformPoint(upperArm.position);
                Vector3 elC = _chest.InverseTransformPoint(lowerArm.position);
                Vector3 wrC = _chest.InverseTransformPoint(hand.position);
                Vector3 uaMidC = Vector3.Lerp(uaC, elC, 0.45f);
                const float rUaMid = 0.026f, rElbow = 0.023f, rWrist = 0.017f;

                float SegGap3D(Vector3 p, Vector3 a, Vector3 b, float rA, float rB)
                {
                    Vector3 ab = b - a;
                    float lenSq = ab.sqrMagnitude;
                    float t = lenSq > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq) : 0f;
                    Vector3 q = a + ab * t;
                    float rad = Mathf.Lerp(rA, rB, t);
                    float distYZ = Mathf.Sqrt((p.y - q.y) * (p.y - q.y) + (p.z - q.z) * (p.z - q.z));
                    if (distYZ < rad && Mathf.Abs(q.x) < Mathf.Abs(p.x))
                    {
                        float chordX = Mathf.Sqrt(Mathf.Max(0f, rad * rad - distYZ * distYZ));
                        return (Mathf.Abs(q.x) - chordX) - Mathf.Abs(p.x);
                    }
                    return Vector3.Distance(p, q) - rad;
                }

                int srcN = surfPtsLocal.Length;
                int stride = Mathf.Max(1, srcN / 160);
                float minG = 999f;
                Vector3 bestPt = liveMndC;
                var gaps = new List<float>(96);
                var pts = new List<Vector3>(96);
                for (int i = 0; i < srcN; i += stride)
                {
                    Vector3 pC = bToChest.MultiplyPoint3x4(surfPtsLocal[i]);
                    if ((pC.x - liveMndC.x) * outSign < 0.004f) continue;
                    float g = Mathf.Min(
                        SegGap3D(pC, elC, wrC, rElbow, rWrist),
                        SegGap3D(pC, uaMidC, elC, rUaMid, rElbow));
                    gaps.Add(g);
                    pts.Add(pC);
                    if (g < minG) { minG = g; bestPt = pC; }
                }

                if (gaps.Count == 0) return liveMndC;
                const float invTau = 1f / 0.0035f;
                double wSum = 0.0, gSum = 0.0;
                Vector3 ptAcc = Vector3.zero;
                for (int i = 0; i < gaps.Count; i++)
                {
                    float dg = gaps[i] - minG;
                    if (dg > 0.025f) continue;
                    float wt = Mathf.Exp(-dg * invTau);
                    wSum += wt;
                    gSum += gaps[i] * wt;
                    ptAcc += pts[i] * wt;
                }
                float softMinM = wSum > 1e-6 ? (float)(gSum / wSum) : minG;
                skinGap3DMm = softMinM * 1000f;
                return wSum > 1e-6 ? (ptAcc / (float)wSum) : bestPt;
            }

            Vector3 liveContactC_L = MeasureReadOnlyFlankContact3D(
                _lUpperArm, _lLowerArm, _lHand, bL, _surfPtsLocalL, -1f, liveMndC_L, out float gapMmL);
            Vector3 liveContactC_R = MeasureReadOnlyFlankContact3D(
                _rUpperArm, _rLowerArm, _rHand, bR, _surfPtsLocalR, +1f, liveMndC_R, out float gapMmR);
            LastLateralArmSkinGapMmL = gapMmL;
            LastLateralArmSkinGapMmR = gapMmR;

            // Emit strictly lateral inward GPZ_Squish contact frames anchored at the true live flank contact patch
            Vector3 pressInL = _chest.right;
            Vector3 pressInR = -_chest.right;
            float sqIndent = Mathf.Clamp(0.0058f + _lateralSqueezeExtraPressM, 0.0010f, 0.0180f);

            Vector3 sqCenterC_L = new Vector3(Mathf.Max(liveMndC_L.x, liveContactC_L.x + 0.048f), liveContactC_L.y, liveContactC_L.z);
            Vector3 sqCenterC_R = new Vector3(Mathf.Min(liveMndC_R.x, liveContactC_R.x - 0.048f), liveContactC_R.y, liveContactC_R.z);
            Vector3 liveFlankW_L = _chest.TransformPoint(liveContactC_L);
            Vector3 liveFlankW_R = _chest.TransformPoint(liveContactC_R);

            LastBreastMoundCenterWorldL = _chest.TransformPoint(sqCenterC_L);
            LastBreastMoundCenterWorldR = _chest.TransformPoint(sqCenterC_R);
            LastBreastBottomWorldL = botW_L;
            LastBreastBottomWorldR = botW_R;
            LastForearmContactWorldL = liveFlankW_L + pressInL * sqIndent;
            LastForearmPressNormalWorldL = pressInL;
            LastForearmContactWorldR = liveFlankW_R + pressInR * sqIndent;
            LastForearmPressNormalWorldR = pressInR;
            LastForearmClearanceMmL = -sqIndent * 1000f;
            LastForearmClearanceMmR = -sqIndent * 1000f;
            LastLiveContactWorldL = LastForearmContactWorldL;
            LastLiveNormalWorldL = -pressInL;
            LastPalmNormalWorldL = pressInL;
            LastAppliedOffsetChestL = _chest.InverseTransformDirection(_lHand.position - origWrW_L);
            LastAppliedOffsetChestR = _chest.InverseTransformDirection(_rHand.position - origWrW_R);
            LastAppliedWristDorsiflexDeg = 0f;
            LastForearmSeparationCm = SegmentSegmentDistance(_lLowerArm.position, _lHand.position, _rLowerArm.position, _rHand.position) * 100f;
        }

        private static void ApplyFingerGripCurl(
            Transform hand, Transform[] fingerJoints, Vector3 radialLocal,
            Transform thProx, Transform thInter, Transform thDist,
            float curlDeg, bool isLeft)
        {
            if (hand == null || fingerJoints == null) return;
            Vector3 curlAxisW = hand.TransformDirection(radialLocal).normalized;
            float perJoint = (isLeft ? curlDeg : -curlDeg) / 2.2f;
            for (int fi = 0; fi < fingerJoints.Length; fi++)
            {
                Transform fj = fingerJoints[fi];
                if (fj == null) continue;
                fj.rotation = Quaternion.AngleAxis(perJoint, curlAxisW) * fj.rotation;
            }
            if (thInter != null) thInter.rotation = Quaternion.AngleAxis(perJoint * 0.5f, curlAxisW) * thInter.rotation;
            if (thDist != null) thDist.rotation = Quaternion.AngleAxis(perJoint * 0.6f, curlAxisW) * thDist.rotation;
        }

        private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float sq = ab.sqrMagnitude;
            if (sq < 1e-8f) return a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / sq);
            return a + ab * t;
        }

        private static float SegmentSegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            float best = float.MaxValue;
            for (int i = 0; i <= 8; i++)
            {
                Vector3 a = Vector3.Lerp(p1, q1, i / 8f);
                Vector3 b = ClosestPointOnSegment(p2, q2, a);
                float d = Vector3.Distance(a, b);
                if (d < best) best = d;
            }
            return best;
        }

        private static void SolveTwoBoneArmIKWithPoleTarget(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 targetWristWorld,
            Vector3 poleElbowWorld,
            Quaternion targetHandWorldRot,
            float poleRollOffsetDeg = 0f)
        {
            if (upperArm == null || lowerArm == null || hand == null) return;

            Vector3 a = upperArm.position;
            Vector3 b = lowerArm.position;
            Vector3 c = hand.position;
            float len1 = Vector3.Distance(a, b);
            float len2 = Vector3.Distance(b, c);
            if (len1 < 1e-4f || len2 < 1e-4f) return;

            Vector3 toTarget = targetWristWorld - a;
            float dist = toTarget.magnitude;
            if (dist < 1e-4f) return;

            float minReach = Mathf.Abs(len1 - len2) + 0.005f;
            float maxReach = (len1 + len2) * 0.994f;
            float clampedDist = Mathf.Clamp(dist, minReach, maxReach);
            Vector3 axis = toTarget / dist;

            Vector3 pole = poleElbowWorld - a;
            pole -= Vector3.Dot(pole, axis) * axis;
            if (pole.sqrMagnitude < 1e-6f)
            {
                pole = (b - a) - Vector3.Dot(b - a, axis) * axis;
                if (pole.sqrMagnitude < 1e-6f) pole = Vector3.Cross(axis, Vector3.up);
            }
            pole.Normalize();
            if (Mathf.Abs(poleRollOffsetDeg) > 1e-3f)
                pole = (Quaternion.AngleAxis(poleRollOffsetDeg, axis) * pole).normalized;

            float cosA = Mathf.Clamp((len1 * len1 + clampedDist * clampedDist - len2 * len2) / (2f * len1 * clampedDist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 desiredElbow = a + axis * (len1 * cosA) + pole * (len1 * sinA);
            Vector3 desiredWrist = a + axis * clampedDist;

            Vector3 curU = (lowerArm.position - a).normalized;
            Vector3 desU = (desiredElbow - a).normalized;
            upperArm.rotation = Quaternion.FromToRotation(curU, desU) * upperArm.rotation;

            Vector3 curL = (hand.position - lowerArm.position).normalized;
            Vector3 desL = (desiredWrist - lowerArm.position).normalized;
            lowerArm.rotation = Quaternion.FromToRotation(curL, desL) * lowerArm.rotation;

            hand.rotation = targetHandWorldRot;
        }

        private void ApplySideSurfaceContactIK(
            bool isLeft,
            float outSign,
            Transform breastBone,
            Vector3 socketPosLocal,
            Vector3 socketNormalLocal,
            bool hasThumbTargets,
            Vector3 thInterPosLocal,
            Vector3 thInterNrmLocal,
            Vector3 thDistPosLocal,
            Vector3 thDistNrmLocal,
            Vector3 thTipPosLocal,
            Vector3 thTipNrmLocal,
            Transform shoulder,
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Transform[] fingerJoints,
            Transform thumbProx,
            Transform thumbInter,
            Transform thumbDist,
            Vector3 fingerLocal,
            Vector3 radialLocal,
            Vector3 palmInnerLocal,
            Vector3 palmSkinLocal,
            Vector3 thProxAxisL, Vector3 thProxPadL,
            Vector3 thInterAxisL, Vector3 thInterPadL,
            Vector3 thDistAxisL, Vector3 thDistPadL,
            float wristDorsiflexDeg,
            float wristYawDeg,
            float wristRollDeg,
            float shoulderPoleDeg,
            out Vector3 appliedOffsetChest,
            out Vector3 liveSkinWorld,
            out Vector3 liveNormalWorld)
        {
            // Strictly scoped static breast-local socket elevation/outward shift (PlusXL M3 & M5 ONLY):
            // Re-anchors the constant socket position along the static breast-bone-local mesh surface
            // (_surfPtsLocalL/R), guaranteeing 0.000mm per-frame jitter and 100% skin flushness!
            if (Mathf.Abs(_lapHandSocketLiftM) > 1e-4f || Mathf.Abs(_lapHandSocketOutM) > 1e-4f || Mathf.Abs(_lapHandSocketBackM) > 1e-4f)
            {
                Vector3[] staticPts = isLeft ? _surfPtsLocalL : _surfPtsLocalR;
                Vector3[] staticNrms = isLeft ? _surfNrmsLocalL : _surfNrmsLocalR;
                if (staticPts != null && staticNrms != null && staticPts.Length > 0 && staticPts.Length == staticNrms.Length)
                {
                    ref float cVal = ref (isLeft ? ref _cachedLiftValL : ref _cachedLiftValR);
                    ref float cOut = ref (isLeft ? ref _cachedOutValL : ref _cachedOutValR);
                    ref float cBack = ref (isLeft ? ref _cachedBackValL : ref _cachedBackValR);
                    ref Vector3 cBase = ref (isLeft ? ref _cachedLiftBaseL : ref _cachedLiftBaseR);
                    ref Vector3 cPos = ref (isLeft ? ref _cachedLiftPosL : ref _cachedLiftPosR);
                    ref Vector3 cNrm = ref (isLeft ? ref _cachedLiftNrmL : ref _cachedLiftNrmR);
                    if (Mathf.Abs(cVal - _lapHandSocketLiftM) > 1e-5f ||
                        Mathf.Abs(cOut - _lapHandSocketOutM) > 1e-5f ||
                        Mathf.Abs(cBack - _lapHandSocketBackM) > 1e-5f ||
                        (cBase - socketPosLocal).sqrMagnitude > 1e-8f)
                    {
                        Vector3 upB = breastBone.InverseTransformDirection(_chest != null ? _chest.up : Vector3.up).normalized;
                        Vector3 mndL = isLeft ? _moundCenterLocalL : _moundCenterLocalR;
                        Vector3 outAxisB = breastBone.InverseTransformDirection(_chest != null ? (_chest.right * outSign) : (Vector3.right * outSign)).normalized;
                        Vector3 backAxisB = breastBone.InverseTransformDirection(_chest != null ? (-_chest.forward) : Vector3.back).normalized;
                        Vector3 qL = socketPosLocal + upB * _lapHandSocketLiftM + outAxisB * _lapHandSocketOutM + backAxisB * _lapHandSocketBackM;
                        const float inv2S2 = 1f / (2f * 0.018f * 0.018f);
                        Vector3 accP = Vector3.zero, accN = Vector3.zero;
                        float wSum = 0f;
                        int bestIdx = -1;
                        float bestD2 = float.MaxValue;
                        for (int i = 0; i < staticPts.Length; i++)
                        {
                            Vector3 sp = staticPts[i];
                            if (Vector3.Dot(sp - mndL, outAxisB) < -0.010f) continue;
                            float d2 = (sp - qL).sqrMagnitude;
                            if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
                            if (d2 <= 0.045f * 0.045f)
                            {
                                float gw = Mathf.Exp(-d2 * inv2S2);
                                accP += sp * gw;
                                accN += staticNrms[i] * gw;
                                wSum += gw;
                            }
                        }
                        if (wSum > 1e-5f)
                        {
                            cPos = accP / wSum;
                            cNrm = accN.sqrMagnitude > 1e-6f ? accN.normalized : socketNormalLocal;
                        }
                        else if (bestIdx >= 0)
                        {
                            cPos = staticPts[bestIdx];
                            cNrm = staticNrms[bestIdx];
                        }
                        else
                        {
                            cPos = socketPosLocal;
                            cNrm = socketNormalLocal;
                        }
                        cVal = _lapHandSocketLiftM;
                        cOut = _lapHandSocketOutM;
                        cBack = _lapHandSocketBackM;
                        cBase = socketPosLocal;
                    }
                    socketPosLocal = cPos;
                    socketNormalLocal = cNrm;
                }
            }

            Matrix4x4 breastL2W = breastBone.localToWorldMatrix;
            Matrix4x4 breastInvT = breastBone.worldToLocalMatrix.transpose;
            liveSkinWorld = breastL2W.MultiplyPoint3x4(socketPosLocal);
            Vector3 liveNrmRaw = breastInvT.MultiplyVector(socketNormalLocal);
            liveNormalWorld = liveNrmRaw.sqrMagnitude > 1e-8f
                ? liveNrmRaw.normalized
                : breastBone.TransformDirection(socketNormalLocal).normalized;

            // Pre-build GPU-squish-aware live breast surface points & normals ONCE when live conformance is active
            // (reused across multi-point palm/ulnar fit and 4-finger conformance; thumb uses its own LBS surface!).
            Vector3[] sideSurfLocalPts = isLeft ? _surfPtsLocalL : _surfPtsLocalR;
            Vector3[] sideSurfLocalNrms = isLeft ? _surfNrmsLocalL : _surfNrmsLocalR;
            Vector3[] liveSurfPts = null;
            Vector3[] liveSurfNrms = null;
            Vector3 squishPlaneOriginW = (softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
                ? 0.5f * (softBody.breastLeft.position + softBody.breastRight.position)
                : breastBone.position;
            if (_liveFingerConformEnabled && sideSurfLocalPts != null && sideSurfLocalPts.Length > 0)
            {
                int srcN = sideSurfLocalPts.Length;
                int strideS = Mathf.Max(1, srcN / 180);
                int nPts = (srcN + strideS - 1) / strideS;
                liveSurfPts = new Vector3[nPts];
                liveSurfNrms = new Vector3[nPts];
                bool hmFastActive = _extHeightMapMirrorEnabled && _extHeightMapAsset != null && _extHeightMapAsset.IsValid;
                float hmFastMaxY = hmFastActive ? (_extHeightMapL2W.m13 + _extHeightMapAsset.CpuMaxTopY + _extHeightMapSoftM + 0.005f) : -999f;
                int dst = 0;
                for (int i = 0; i < srcN; i += strideS)
                {
                    Vector3 pW = breastL2W.MultiplyPoint3x4(sideSurfLocalPts[i]);
                    Vector3 nw = breastInvT.MultiplyVector(sideSurfLocalNrms[i]);
                    Vector3 nW = nw.sqrMagnitude > 1e-8f ? nw.normalized : liveNormalWorld;
                    if (_extBodyContourMirrorEnabled || _extUndersideSquishEnabled || (hmFastActive && pW.y <= hmFastMaxY))
                        ApplyExternalUndersideSquishToPoint(squishPlaneOriginW, ref pW, ref nW, 0.15f);
                    liveSurfPts[dst] = pW;
                    liveSurfNrms[dst] = nW;
                    dst++;
                }
                if (_extBodyContourMirrorEnabled || _extUndersideSquishEnabled || (hmFastActive && liveSkinWorld.y <= hmFastMaxY))
                    ApplyExternalUndersideSquishToPoint(squishPlaneOriginW, ref liveSkinWorld, ref liveNormalWorld, 0.0f);
            }

            // 1. Target inner palm normal = -liveNormalWorld (flush against front-outer underside, facing UP+INWARD!)
            Vector3 targetPalmInner = -liveNormalWorld;

            // 2. Target finger tangent direction along the curved underside (forward + inward + slightly upward)
            Vector3 hintChest = new Vector3(
                -outSign * Mathf.Abs(fingerTangentHintChestL.x),
                fingerTangentHintChestL.y,
                fingerTangentHintChestL.z
            );
            Vector3 hintWorld = _chest.TransformDirection(hintChest);
            Vector3 targetFinger = Vector3.ProjectOnPlane(hintWorld, liveNormalWorld);
            if (targetFinger.sqrMagnitude < 1e-6f)
            {
                targetFinger = Vector3.ProjectOnPlane(_chest.forward, liveNormalWorld);
            }
            targetFinger.Normalize();

            Vector3 targetRadial = isLeft
                ? Vector3.Cross(targetFinger, targetPalmInner).normalized
                : Vector3.Cross(targetPalmInner, targetFinger).normalized;

            // 3. Apply preserved Wrist Angle Overrides cleanly in the palm contact frame:
            //    - Yaw around palm normal (in-plane finger aim)
            if (Mathf.Abs(wristYawDeg) > 1e-3f)
            {
                float signedYaw = isLeft ? wristYawDeg : -wristYawDeg;
                Quaternion qYaw = Quaternion.AngleAxis(signedYaw, targetPalmInner);
                targetFinger = (qYaw * targetFinger).normalized;
                targetRadial = (qYaw * targetRadial).normalized;
            }
            //    - Roll around finger axis (more under-scoop vs side-cup)
            if (Mathf.Abs(wristRollDeg) > 1e-3f)
            {
                float signedRoll = isLeft ? wristRollDeg : -wristRollDeg;
                Quaternion qRoll = Quaternion.AngleAxis(signedRoll, targetFinger);
                targetPalmInner = (qRoll * targetPalmInner).normalized;
                targetRadial = (qRoll * targetRadial).normalized;
            }
            //    - Dorsiflexion around radial axis (positive opens fingertips gently OUTWARD away from convex breast dome!)
            if (Mathf.Abs(wristDorsiflexDeg) > 1e-3f)
            {
                float signedDorsi = isLeft ? -wristDorsiflexDeg : wristDorsiflexDeg;
                Quaternion qDorsi = Quaternion.AngleAxis(signedDorsi, targetRadial);
                targetFinger = (qDorsi * targetFinger).normalized;
                targetPalmInner = (qDorsi * targetPalmInner).normalized;
            }

            // Build exact world rotation mapping (fingerLocal, palmInnerLocal) -> (targetFinger, targetPalmInner)
            Quaternion qLocal = Quaternion.LookRotation(fingerLocal, palmInnerLocal);
            Quaternion qWorld = Quaternion.LookRotation(targetFinger, targetPalmInner);
            Quaternion targetHandRot = qWorld * Quaternion.Inverse(qLocal);

            // When external underside squish plane or real-mesh heightmap squish mirrors the live breast surface,
            // kiss skin flush at 0.0mm (zero air gap AND zero ulnar/palm burial!)
            float effPalmClearM = (_liveFingerConformEnabled && ((_extUndersideSquishEnabled && _extUndersideOverrideHands) || _extHeightMapMirrorEnabled || _extBodyContourMirrorEnabled))
                ? Mathf.Max(contactSkinClearanceMeters, 0.0000f)
                : contactSkinClearanceMeters;

            // Compute exact wrist position so inner palm skin sits at liveSkinWorld + clearance
            Vector3 desiredSkinPoint = liveSkinWorld + liveNormalWorld * effPalmClearM;
            Vector3 targetWristWorld = desiredSkinPoint - (targetHandRot * palmSkinLocal);

            // 3b. Continuous, temporally-smoothed multi-point palm & ulnar-edge flush fit against the GPU-squished
            //     live breast surface: keeps full palm + all knuckles + ulnar edge flush with ZERO stutter!
            if (_liveFingerConformEnabled && liveSurfPts != null && liveSurfPts.Length > 0)
            {
                // Spatial ROI pre-filter ONCE around palm contact point (~80 local verts instead of ~2,500 -> ~15x faster, 0.000mm diff!)
                int fullNPts = liveSurfPts.Length;
                const float palmRoiSq = 0.115f * 0.115f;
                var palmNearPts = new List<Vector3>(160);
                var palmNearNrms = new List<Vector3>(160);
                for (int i = 0; i < fullNPts; i++)
                {
                    if ((liveSurfPts[i] - desiredSkinPoint).sqrMagnitude <= palmRoiSq)
                    {
                        palmNearPts.Add(liveSurfPts[i]);
                        palmNearNrms.Add(liveSurfNrms[i]);
                    }
                }
                Vector3[] pPts = palmNearPts.Count >= 16 ? palmNearPts.ToArray() : liveSurfPts;
                Vector3[] pNrms = palmNearPts.Count >= 16 ? palmNearNrms.ToArray() : liveSurfNrms;
                int nPts = pPts.Length;
                float EvalLiveGap(Vector3 ptW, float skinRadM)
                {
                    // C-infinity continuous Gaussian MLS patch centered at query ptW (never discrete anchorP -> ZERO Voronoi step jitter!)
                    const float r2Max = 0.035f * 0.035f;
                    const float inv2Sig2 = 1f / (2f * 0.015f * 0.015f);
                    float bestSq = float.MaxValue;
                    int bestI = 0;
                    Vector3 wP = Vector3.zero, wN = Vector3.zero;
                    float wSum = 0f;
                    for (int i = 0; i < nPts; i++)
                    {
                        float d2 = (pPts[i] - ptW).sqrMagnitude;
                        if (d2 < bestSq) { bestSq = d2; bestI = i; }
                        if (d2 <= r2Max)
                        {
                            // C2 compact-support Wendland-like taper * Gaussian -> zero cutoff kink at r2Max!
                            float tR = 1f - d2 / r2Max;
                            float gw = tR * tR * Mathf.Exp(-d2 * inv2Sig2);
                            wP += pPts[i] * gw;
                            wN += pNrms[i] * gw;
                            wSum += gw;
                        }
                    }
                    Vector3 pAvg = wSum > 1e-6f ? (wP / wSum) : pPts[bestI];
                    Vector3 nAvg = wN.sqrMagnitude > 1e-6f ? wN.normalized : pNrms[bestI];
                    float sDot = Vector3.Dot(ptW - pAvg, nAvg);
                    float signedM = (bestSq <= 0.032f * 0.032f) ? sDot : (sDot < 0f ? sDot : Mathf.Sqrt(bestSq));
                    return signedM - skinRadM;
                }

                Vector3 idxInH = isLeft ? _lIdxProxInHand : _rIdxProxInHand;
                Vector3 midInH = isLeft ? _lMidProxInHand : _rMidProxInHand;
                Vector3 litInH = isLeft ? _lLitProxInHand : _rLitProxInHand;
                Vector3 palmBoneInH = palmSkinLocal - palmInnerLocal * palmSkinThicknessMeters;
                Vector3 ulnarHeelInH = Vector3.Lerp(Vector3.zero, litInH, 0.50f) - radialLocal * 0.009f;
                bool useThumbBaseHug = _liveFingerHugThumbBase && thumbProx != null;
                Vector3 thBaseInH = useThumbBaseHug ? hand.InverseTransformPoint(thumbProx.position) : Vector3.zero;

                // (i) Continuous roll optimization around targetFinger (coarse scan + golden-section refinement -> 0.08 deg!)
                Quaternion baseHandRot = targetHandRot;
                float EvalRollCost(float rDeg)
                {
                    Quaternion qR = Quaternion.AngleAxis(rDeg, targetFinger);
                    Quaternion candRot = qR * baseHandRot;
                    Vector3 candW = desiredSkinPoint - (candRot * palmSkinLocal);
                    float gIdx = EvalLiveGap(candW + candRot * idxInH, 0.0085f);
                    float gMid = EvalLiveGap(candW + candRot * midInH, 0.0085f);
                    float gLit = EvalLiveGap(candW + candRot * litInH, 0.0095f);
                    float gHeel = EvalLiveGap(candW + candRot * ulnarHeelInH, 0.0105f);
                    float ulnarMin = Mathf.Min(gLit, gHeel);
                    float c = (gIdx < 0f ? -gIdx * 6.5f : gIdx * 2.6f)
                            + (gMid < 0f ? -gMid * 6.0f : gMid * 2.2f)
                            + (gLit < 0f ? -gLit * 8.5f : gLit * 2.6f)
                            + (gHeel < 0f ? -gHeel * 9.0f : gHeel * 1.6f)
                            + Mathf.Abs(ulnarMin - gIdx) * 1.0f
                            + 0.000018f * rDeg * rDeg;
                    if (useThumbBaseHug)
                    {
                        // Match healthy Cow100 M2 thumb-base bone center (-1.5mm -> fleshy thenar pad sits 0mm flush even under GPZ_Touch!)
                        float gTh = EvalLiveGap(candW + candRot * thBaseInH, -0.0015f);
                        c += (gTh < 0f ? -gTh * 4.5f : gTh * 9.0f);
                    }
                    return c;
                }
                float bestRollDeg = 0f;
                float bestRollCost = float.MaxValue;
                for (int ri = -8; ri <= 8; ri++)
                {
                    float rDeg = ri * 2.5f; // [-20..+20] deg
                    float tc = EvalRollCost(rDeg);
                    if (tc < bestRollCost) { bestRollCost = tc; bestRollDeg = rDeg; }
                }
                {
                    float lo = Mathf.Max(-20f, bestRollDeg - 2.5f);
                    float hi = Mathf.Min(+20f, bestRollDeg + 2.5f);
                    for (int it = 0; it < 6; it++)
                    {
                        float m1 = lo + (hi - lo) * 0.382f;
                        float m2 = lo + (hi - lo) * 0.618f;
                        if (EvalRollCost(m1) <= EvalRollCost(m2)) hi = m2;
                        else lo = m1;
                    }
                    bestRollDeg = 0.5f * (lo + hi);
                }

                // Temporally smooth roll angle to eliminate any frame-to-frame micro-stutter
                // (use faster 26 Hz tracking when hugThumbBase is active on fast M2 stroke to eliminate downward-trough lag!)
                float smoothRate = useThumbBaseHug ? 26f : 10f;
                float smoothAlpha = 1f - Mathf.Exp(-smoothRate * Mathf.Clamp(_lastStepDt, 1e-4f, 0.05f));
                bool hasSmooth = isLeft ? _hasSmoothPalmFitL : _hasSmoothPalmFitR;
                float useRollDeg = hasSmooth ? Mathf.Lerp(isLeft ? _smoothRollL : _smoothRollR, bestRollDeg, smoothAlpha) : bestRollDeg;
                if (isLeft) _smoothRollL = useRollDeg; else _smoothRollR = useRollDeg;

                if (Mathf.Abs(useRollDeg) > 0.05f)
                {
                    Quaternion qR = Quaternion.AngleAxis(useRollDeg, targetFinger);
                    targetHandRot = qR * baseHandRot;
                    targetPalmInner = (qR * targetPalmInner).normalized;
                    targetRadial = (qR * targetRadial).normalized;
                    targetWristWorld = desiredSkinPoint - (targetHandRot * palmSkinLocal);
                }

                // (ii) Continuous pitch optimization around palm center (coarse + golden-section -> 0.06 deg!)
                //      Actively hugs floating knuckles DOWN onto the breast while keeping ulnar heel penetration-free!
                Vector3 outFlexAxis = isLeft ? -targetRadial : targetRadial;
                Quaternion rotPrePitch = targetHandRot;
                float EvalPitchCost(float pDeg)
                {
                    Quaternion qP = Quaternion.AngleAxis(pDeg, outFlexAxis);
                    Quaternion candRot = qP * rotPrePitch;
                    Vector3 candW = desiredSkinPoint - (candRot * palmSkinLocal);
                    float gI = EvalLiveGap(candW + candRot * idxInH, 0.0085f);
                    float gM = EvalLiveGap(candW + candRot * midInH, 0.0085f);
                    float gL = EvalLiveGap(candW + candRot * litInH, 0.0095f);
                    float gH = EvalLiveGap(candW + candRot * ulnarHeelInH, 0.0105f);
                    float cP = (gI < 0f ? -gI * 6.5f : gI * 3.8f)
                             + (gM < 0f ? -gM * 6.5f : gM * 3.8f)
                             + (gL < 0f ? -gL * 8.0f : gL * 3.8f)
                             + (gH < 0f ? -gH * 8.5f : gH * 1.4f)
                             + 0.000018f * pDeg * pDeg;
                    if (useThumbBaseHug)
                    {
                        float gThP = EvalLiveGap(candW + candRot * thBaseInH, -0.0015f);
                        cP += (gThP < 0f ? -gThP * 4.5f : gThP * 8.5f);
                    }
                    return cP;
                }
                float bestPitchDeg = 0f;
                float bestPitchCost = float.MaxValue;
                for (int pi = -8; pi <= 7; pi++)
                {
                    float pDeg = pi * 2.0f; // [-16..+14] deg
                    float tc = EvalPitchCost(pDeg);
                    if (tc < bestPitchCost) { bestPitchCost = tc; bestPitchDeg = pDeg; }
                }
                {
                    float lo = Mathf.Max(-16f, bestPitchDeg - 2.0f);
                    float hi = Mathf.Min(+14f, bestPitchDeg + 2.0f);
                    for (int it = 0; it < 6; it++)
                    {
                        float m1 = lo + (hi - lo) * 0.382f;
                        float m2 = lo + (hi - lo) * 0.618f;
                        if (EvalPitchCost(m1) <= EvalPitchCost(m2)) hi = m2;
                        else lo = m1;
                    }
                    bestPitchDeg = 0.5f * (lo + hi);
                }

                float usePitchDeg = hasSmooth ? Mathf.Lerp(isLeft ? _smoothPitchL : _smoothPitchR, bestPitchDeg, smoothAlpha) : bestPitchDeg;
                if (isLeft) _smoothPitchL = usePitchDeg; else _smoothPitchR = usePitchDeg;

                if (Mathf.Abs(usePitchDeg) > 0.05f)
                {
                    Quaternion qP = Quaternion.AngleAxis(usePitchDeg, outFlexAxis);
                    targetHandRot = qP * rotPrePitch;
                    targetFinger = (qP * targetFinger).normalized;
                    targetPalmInner = (qP * targetPalmInner).normalized;
                    targetWristWorld = desiredSkinPoint - (targetHandRot * palmSkinLocal);
                }

                // (iii) Final 5-point palm/knuckle/ulnar push-out guard (0mm flush kiss; fast attack / gentle release -> ZERO ulnar pen & ZERO stutter!)
                float fPalm = EvalLiveGap(targetWristWorld + targetHandRot * palmBoneInH, palmSkinThicknessMeters);
                float fIdx  = EvalLiveGap(targetWristWorld + targetHandRot * idxInH, 0.0085f);
                float fMid  = EvalLiveGap(targetWristWorld + targetHandRot * midInH, 0.0085f);
                float fLit  = EvalLiveGap(targetWristWorld + targetHandRot * litInH, 0.0100f);
                float fHeel = EvalLiveGap(targetWristWorld + targetHandRot * ulnarHeelInH, 0.0135f);
                float worstPalmGap = Mathf.Min(fPalm, Mathf.Min(Mathf.Min(fIdx, fMid), Mathf.Min(fLit, fHeel)));
                float maxPushOutM = useThumbBaseHug ? 0.011f : 0.018f;
                float rawPushOut = worstPalmGap < 0.0005f ? Mathf.Min(maxPushOutM, 0.0005f - worstPalmGap) : 0f;
                float prevPush = isLeft ? _smoothPushL : _smoothPushR;
                float pushAlpha = rawPushOut > prevPush
                    ? (1f - Mathf.Exp(-22f * Mathf.Clamp(_lastStepDt, 1e-4f, 0.05f)))
                    : smoothAlpha;
                float usePushOut = hasSmooth ? Mathf.Lerp(prevPush, rawPushOut, pushAlpha) : rawPushOut;
                if (isLeft) { _smoothPushL = usePushOut; _hasSmoothPalmFitL = true; }
                else        { _smoothPushR = usePushOut; _hasSmoothPalmFitR = true; }
                if (usePushOut > 1e-5f)
                {
                    targetWristWorld += liveNormalWorld * usePushOut;
                }

                // (iv) Scoped thumb-base closure (Scene 0 PlusXL M2 ONLY): if ulnar push-out lifted the radial/thumb-base
                //      edge off the breast at the bottom of M2's wide stroke, pivot cleanly inward around the ulnar heel along
                //      targetFinger so ulnar clearance stays untouched while ThumbProximal kisses breast skin flush (<= 0mm gap)!
                if (useThumbBaseHug)
                {
                    Vector3 thNowW = targetWristWorld + targetHandRot * thBaseInH;
                    float postThGap = EvalLiveGap(thNowW, -0.0020f);
                    if (postThGap > 0.0002f)
                    {
                        Vector3 pivotW = targetWristWorld + targetHandRot * ulnarHeelInH;
                        // Determine exact inward roll sign around targetFinger via 1-deg probe (orientation-independent!)
                        Quaternion qTest = Quaternion.AngleAxis(1f, targetFinger);
                        Vector3 thTestW = pivotW + qTest * (thNowW - pivotW);
                        float testGap = EvalLiveGap(thTestW, -0.0020f);
                        float signIn = (testGap < postThGap) ? 1f : -1f;
                        // Analytical monotone bisection [0..18 deg] closing ThumbProximal right onto -2mm bone center
                        float loA = 0f, hiA = 18f;
                        for (int bi = 0; bi < 8; bi++)
                        {
                            float midA = 0.5f * (loA + hiA);
                            Quaternion qM = Quaternion.AngleAxis(signIn * midA, targetFinger);
                            float gM = EvalLiveGap(pivotW + qM * (thNowW - pivotW), -0.0020f);
                            if (gM <= 0f) hiA = midA;
                            else loA = midA;
                        }
                        float closeDeg = signIn * (0.5f * (loA + hiA));
                        Quaternion qClose = Quaternion.AngleAxis(closeDeg, targetFinger);
                        targetWristWorld = pivotW + qClose * (targetWristWorld - pivotW);
                        targetHandRot = qClose * targetHandRot;
                        targetPalmInner = (qClose * targetPalmInner).normalized;
                        targetRadial = (qClose * targetRadial).normalized;
                    }
                }
            }

            Vector3 origWristPos = hand.position;
            Quaternion origHandRot = hand.rotation;
            float w = CurrentBodyFitWeight;

            Vector3 finalWristWorld = Vector3.Lerp(origWristPos, targetWristWorld, w);
            Quaternion finalHandRot = Quaternion.Slerp(origHandRot, targetHandRot, w);

            // 4. Optional subtle collarbone/shoulder follow for relaxed reach on large variants (PlusXL)
            if (shoulder != null && shoulderLiftFollowGain > 1e-4f)
            {
                Vector3 toTarget = finalWristWorld - shoulder.position;
                Vector3 toOrig = origWristPos - shoulder.position;
                if (toTarget.sqrMagnitude > 1e-6f && toOrig.sqrMagnitude > 1e-6f)
                {
                    Quaternion deltaShoulder = Quaternion.FromToRotation(toOrig.normalized, toTarget.normalized);
                    shoulder.rotation = Quaternion.Slerp(Quaternion.identity, deltaShoulder, shoulderLiftFollowGain * w) * shoulder.rotation;
                }
            }

            // 5. Solve pole-controlled analytical Two-Bone Arm IK (with preserved shoulderElbowPoleOffsetDeg!)
            float signedPole = isLeft ? shoulderPoleDeg : -shoulderPoleDeg;
            SolveTwoBoneArmIK(upperArm, lowerArm, hand, finalWristWorld, finalHandRot, signedPole * w);

            // 5b. Supine-only analytical elbow floor-clearance swivel + forearm-aligned natural wrist orientation:
            //     Strictly gated on supine torso orientation (_chest.forward.y > 0.65 -> 100% bit-identical for all upright/Seiza/Kneel/AllFours states!).
            //     1) Prevents elbows from clipping below y = 0 around Shoulder->Wrist axis.
            //     2) Rotates the palm IN THE BREAST TANGENT PLANE so finger axis aligns naturally with the actual forearm
            //        (eliminating unnatural 75-90 deg sideways wrist deviation while keeping palm & fingers 100% flush to breast!).
            bool isSupine = _chest != null && _chest.forward.y > 0.65f;
            if (isSupine && upperArm != null && lowerArm != null && hand != null)
            {
                void ApplySupineElbowFloorSwivel(Vector3 wristAnchorW, Quaternion lockedHandRot)
                {
                    const float minElbowBoneY = 0.048f;
                    if (lowerArm.position.y >= minElbowBoneY) return;
                    Vector3 a = upperArm.position;
                    Vector3 b = lowerArm.position;
                    Vector3 axis = wristAnchorW - a;
                    if (axis.sqrMagnitude <= 1e-6f) return;
                    Vector3 u = axis.normalized;
                    Vector3 c = a + u * Vector3.Dot(b - a, u);
                    Vector3 rVec = b - c;
                    float R = rVec.magnitude;
                    if (R <= 1e-4f) return;
                    Vector3 e1 = rVec / R;
                    Vector3 e2 = Vector3.Cross(u, e1).normalized;
                    float amp = Mathf.Sqrt(e1.y * e1.y + e2.y * e2.y);
                    if (amp <= 1e-4f) return;
                    float phiMax = Mathf.Atan2(e2.y, e1.y);
                    float reqCos = Mathf.Clamp((minElbowBoneY - c.y) / (R * amp), -1f, 1f);
                    float deltaFromMax = Mathf.Acos(reqCos);
                    float cand1 = Mathf.DeltaAngle(0f, (phiMax - deltaFromMax) * Mathf.Rad2Deg);
                    float cand2 = Mathf.DeltaAngle(0f, (phiMax + deltaFromMax) * Mathf.Rad2Deg);
                    float swivelDeg = Mathf.Abs(cand1) <= Mathf.Abs(cand2) ? cand1 : cand2;
                    upperArm.rotation = Quaternion.AngleAxis(swivelDeg * w, u) * upperArm.rotation;
                    hand.rotation = lockedHandRot;
                }

                ApplySupineElbowFloorSwivel(finalWristWorld, finalHandRot);

                // Fixed-point forearm-tangent palm alignment (2 iterations):
                // Keeps targetPalmInner = -liveNormalWorld (flush against breast!) while rotating targetFinger in-plane
                // to follow ProjectOnPlane(forearmDir, liveNormalWorld) so wrist bend drops from ~85 deg to natural ~15-25 deg!
                for (int wIter = 0; wIter < 2; wIter++)
                {
                    Vector3 fVec = hand.position - lowerArm.position;
                    if (fVec.sqrMagnitude < 1e-6f) break;
                    Vector3 forearmDir = fVec.normalized;
                    Vector3 tangentForearm = Vector3.ProjectOnPlane(forearmDir, liveNormalWorld);
                    if (tangentForearm.sqrMagnitude < 1e-5f) break;
                    tangentForearm.Normalize();

                    targetFinger = tangentForearm;
                    targetPalmInner = -liveNormalWorld;
                    targetRadial = isLeft
                        ? Vector3.Cross(targetFinger, targetPalmInner).normalized
                        : Vector3.Cross(targetPalmInner, targetFinger).normalized;

                    // Re-apply any explicit wrist overrides cleanly on top
                    if (Mathf.Abs(wristYawDeg) > 1e-3f)
                    {
                        float signedYaw = isLeft ? wristYawDeg : -wristYawDeg;
                        Quaternion qYaw = Quaternion.AngleAxis(signedYaw, targetPalmInner);
                        targetFinger = (qYaw * targetFinger).normalized;
                        targetRadial = (qYaw * targetRadial).normalized;
                    }
                    if (Mathf.Abs(wristRollDeg) > 1e-3f)
                    {
                        float signedRoll = isLeft ? wristRollDeg : -wristRollDeg;
                        Quaternion qRoll = Quaternion.AngleAxis(signedRoll, targetFinger);
                        targetPalmInner = (qRoll * targetPalmInner).normalized;
                        targetRadial = (qRoll * targetRadial).normalized;
                    }
                    if (Mathf.Abs(wristDorsiflexDeg) > 1e-3f)
                    {
                        float signedDorsi = isLeft ? -wristDorsiflexDeg : wristDorsiflexDeg;
                        Quaternion qDorsi = Quaternion.AngleAxis(signedDorsi, targetRadial);
                        targetFinger = (qDorsi * targetFinger).normalized;
                        targetPalmInner = (qDorsi * targetPalmInner).normalized;
                    }

                    qWorld = Quaternion.LookRotation(targetFinger, targetPalmInner);
                    targetHandRot = qWorld * Quaternion.Inverse(qLocal);
                    targetWristWorld = desiredSkinPoint - (targetHandRot * palmSkinLocal);
                    finalWristWorld = Vector3.Lerp(origWristPos, targetWristWorld, w);
                    finalHandRot = Quaternion.Slerp(origHandRot, targetHandRot, w);

                    SolveTwoBoneArmIK(upperArm, lowerArm, hand, finalWristWorld, finalHandRot, signedPole * w);
                    ApplySupineElbowFloorSwivel(finalWristWorld, finalHandRot);
                }
            }

            // 6. Finger cupping: either closed-loop live GPU-squished breast-surface conformance (resetting from
            //    clean bind pose + per-finger anatomical hinge axis -> ZERO clenched-fist Little-finger distortion!)
            //    or legacy uniform gentle finger cup curl around the convex underside.
            if (_liveFingerConformEnabled && fingerJoints != null && fingerJoints.Length >= 12 &&
                liveSurfPts != null && liveSurfPts.Length > 0 && w > 1e-4f)
            {
                ConformFingersToLiveBreastSurface(
                    isLeft, hand, fingerJoints, fingerLocal, radialLocal,
                    isLeft ? _lFingerDistalAxisL : _rFingerDistalAxisL,
                    isLeft ? _lFingerBindLocalRot : _rFingerBindLocalRot,
                    isLeft ? _lFingerFlexAxisInHand : _rFingerFlexAxisInHand,
                    liveSurfPts, liveSurfNrms, _liveFingerTargetClearM, w);
            }
            else
            {
                float effFingerCupCurl = fingerCupCurlDeg;
                if (isSupine && softBody != null)
                {
                    // PlusXL has a larger, flatter dome radius -> less finger curl hugs the outer contour cleanly without digging in!
                    float xlT = Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f);
                    effFingerCupCurl += Mathf.Lerp(0.0f, -12.0f, xlT);
                }
                if (Mathf.Abs(effFingerCupCurl) > 1e-3f && fingerJoints != null && fingerJoints.Length > 0)
                {
                    Vector3 curlAxisWorld = hand.TransformDirection(radialLocal).normalized;
                    // Opposite sign to dorsiflexion: curls fingertips INWARD toward inner palm so they hug the convex breast dome!
                    float perJointDeg = (isLeft ? effFingerCupCurl : -effFingerCupCurl) * 0.42f * w;
                    Quaternion qCurl = Quaternion.AngleAxis(perJointDeg, curlAxisWorld);
                    for (int i = 0; i < fingerJoints.Length; i++)
                    {
                        if (fingerJoints[i] != null)
                        {
                            fingerJoints[i].rotation = qCurl * fingerJoints[i].rotation;
                        }
                    }
                }
            }

            // 7. Twist-Free Exact Mesh-Surface Thumb Conformance:
            //    Aims ThumbProximal -> liveInterTarget and ThumbIntermediate -> liveDistTarget with the
            //    soft thumb pad aligned strictly to -breastSurfaceNormal (ZERO twist, ZERO thumbs-up, ZERO burial!).
            if (enableThumbSurfaceConform && thumbProx != null && thumbInter != null && w > 1e-4f)
            {
                if (isSupine)
                {
                    // Project natural rotated thumb arc onto live breast dome (moundCenter + moundRadius) so thumb
                    // follows the forearm-aligned palm smoothly and hugs the breast contour without backward twist or burial!
                    Vector3 moundCenterW = breastBone.TransformPoint(isLeft ? _moundCenterLocalL : _moundCenterLocalR);
                    float moundR = (isLeft ? _moundRadiusL : _moundRadiusR) + thumbSkinClearanceMeters + 0.0035f;
                    float lenPI = Mathf.Max(0.015f, isLeft ? _lThumbLenPI : _rThumbLenPI);
                    float lenID = Mathf.Max(0.012f, isLeft ? _lThumbLenID : _rThumbLenID);
                    float spreadRad = thumbNaturalSpreadDeg * Mathf.Deg2Rad;
                    Vector3 thumbBaseW = thumbProx.position;
                    Vector3 thumbDirW = (targetFinger * Mathf.Cos(spreadRad) + targetRadial * Mathf.Sin(spreadRad)).normalized;
                    Vector3 fallbackNrmW = liveNormalWorld;

                    void ProjectOntoDome(Vector3 cand, out Vector3 surfPos, out Vector3 surfNrm)
                    {
                        Vector3 d = cand - moundCenterW;
                        float mag = d.magnitude;
                        surfNrm = mag > 1e-5f ? (d / mag) : fallbackNrmW;
                        surfPos = moundCenterW + surfNrm * moundR;
                    }

                    ProjectOntoDome(thumbBaseW + thumbDirW * lenPI, out Vector3 liveInterPosW, out Vector3 liveInterNrmW);
                    Vector3 seg2Dir = Vector3.ProjectOnPlane(thumbDirW, liveInterNrmW);
                    seg2Dir = seg2Dir.sqrMagnitude > 1e-5f ? seg2Dir.normalized : thumbDirW;
                    ProjectOntoDome(liveInterPosW + seg2Dir * lenID, out Vector3 liveDistPosW, out Vector3 liveDistNrmW);
                    Vector3 seg3Dir = Vector3.ProjectOnPlane(seg2Dir, liveDistNrmW);
                    seg3Dir = seg3Dir.sqrMagnitude > 1e-5f ? seg3Dir.normalized : seg2Dir;
                    ProjectOntoDome(liveDistPosW + seg3Dir * (lenID * 0.85f), out Vector3 liveTipPosW, out Vector3 liveTipNrmW);

                    AimThumbJointTwistFree(thumbProx, liveInterPosW, -liveInterNrmW, thProxAxisL, thProxPadL, w);
                    if (thumbDist != null)
                    {
                        AimThumbJointTwistFree(thumbInter, liveDistPosW, -liveDistNrmW, thInterAxisL, thInterPadL, w);
                        AimThumbJointTwistFree(thumbDist, liveTipPosW, -liveTipNrmW, thDistAxisL, thDistPadL, w);
                    }
                }
                else if (_liveFingerConformEnabled && liveSurfPts != null && liveSurfPts.Length > 0)
                {
                    // Zero-twist sequential closed-loop live breast-surface thumb conformance:
                    //   1) Resets thumb Prox/Inter/Dist cleanly to T-pose bind local rotations (eliminates 03-4 fist
                    //      Thumb.1=-1.935 residue and T-pose pad-roll mismatch!).
                    //   2) Uses a dedicated exact 2-bone LBS (breastBone vs parent torso) GPU-squished breast surface
                    //      so thumb tips on the upper breast slope (w=0.25..0.90) match the real skinned mesh without
                    //      altering palm or 4-finger fit!
                    //   3) Applies Gaussian-weighted patches (sigma=10mm) + bone-length-exact iterative sphere
                    //      projection sequentially from EACH joint's ACTUAL post-parent world position, with
                    //      bounded Prox roll (<= +-12 deg) and strictly 0.0 deg axial-twist on Inter & Dist!
                    Vector3[] thSurfPts = liveSurfPts;
                    Vector3[] thSurfNrms = liveSurfNrms;
                    Vector3[] thLocalPts = isLeft ? _thumbSurfPtsLocalL : _thumbSurfPtsLocalR;
                    Vector3[] thLocalNrms = isLeft ? _thumbSurfNrmsLocalL : _thumbSurfNrmsLocalR;
                    Vector3[] thTorsoPts = isLeft ? _thumbSurfPtsTorsoL : _thumbSurfPtsTorsoR;
                    Vector3[] thTorsoNrms = isLeft ? _thumbSurfNrmsTorsoL : _thumbSurfNrmsTorsoR;
                    float[] thWts = isLeft ? _thumbSurfBreastWtsL : _thumbSurfBreastWtsR;
                    Transform thAnchorTorso = breastBone.parent != null ? breastBone.parent : _chest;
                    if (thLocalPts != null && thLocalNrms != null && thTorsoPts != null && thTorsoNrms != null &&
                        thWts != null && thAnchorTorso != null && thLocalPts.Length > 0 && thLocalPts.Length == thWts.Length)
                    {
                        int srcTn = thLocalPts.Length;
                        int thStride = Mathf.Max(1, srcTn / 180);
                        int tn = (srcTn + thStride - 1) / thStride;
                        thSurfPts = new Vector3[tn];
                        thSurfNrms = new Vector3[tn];
                        int dstT = 0;
                        for (int i = 0; i < srcTn; i += thStride)
                        {
                            Vector3 pW = breastL2W.MultiplyPoint3x4(thLocalPts[i]);
                            Vector3 nw = breastInvT.MultiplyVector(thLocalNrms[i]);
                            Vector3 nW = nw.sqrMagnitude > 1e-8f ? nw.normalized : liveNormalWorld;
                            float bw = thWts[i];
                            if (bw < 0.995f)
                            {
                                Vector3 pT = thAnchorTorso.TransformPoint(thTorsoPts[i]);
                                Vector3 nT = thAnchorTorso.TransformDirection(thTorsoNrms[i]).normalized;
                                pW = Vector3.Lerp(pT, pW, bw);
                                Vector3 nBlend = Vector3.Lerp(nT, nW, bw);
                                if (nBlend.sqrMagnitude > 1e-8f) nW = nBlend.normalized;
                            }
                            bool thHmFast = _extHeightMapMirrorEnabled && _extHeightMapAsset != null && _extHeightMapAsset.IsValid;
                            if (_extBodyContourMirrorEnabled || _extUndersideSquishEnabled || (thHmFast && pW.y <= _extHeightMapL2W.m13 + _extHeightMapAsset.CpuMaxTopY + _extHeightMapSoftM + 0.005f))
                                ApplyExternalUndersideSquishToPoint(squishPlaneOriginW, ref pW, ref nW, 0.15f);
                            thSurfPts[dstT] = pW;
                            thSurfNrms[dstT] = nW;
                            dstT++;
                        }
                    }
                    // Spatial ROI pre-filter ONCE around ThumbProx (exact identity since r2Max=20mm & thumb < 65mm; ~20x faster!)
                    int fullN = thSurfPts.Length;
                    Vector3 thOriginW = thumbProx.position;
                    const float thRoiSq = 0.095f * 0.095f;
                    var thNearPts = new List<Vector3>(128);
                    var thNearNrms = new List<Vector3>(128);
                    for (int i = 0; i < fullN; i++)
                    {
                        if ((thSurfPts[i] - thOriginW).sqrMagnitude <= thRoiSq)
                        {
                            thNearPts.Add(thSurfPts[i]);
                            thNearNrms.Add(thSurfNrms[i]);
                        }
                    }
                    Vector3[] qPts = thNearPts.Count >= 16 ? thNearPts.ToArray() : thSurfPts;
                    Vector3[] qNrms = thNearPts.Count >= 16 ? thNearNrms.ToArray() : thSurfNrms;
                    int nPts = qPts.Length;

                    void QueryGaussianSurf(Vector3 cand, out Vector3 pAvg, out Vector3 surfNrm, out float signedDist, out float nearDist)
                    {
                        // Continuous C2 compact-support Gaussian MLS centered at query cand (zero Voronoi hop at 0 BPM!)
                        const float r2Max = 0.032f * 0.032f;
                        const float inv2Sig2 = 1f / (2f * 0.014f * 0.014f);
                        float bestSq = float.MaxValue;
                        int bestI = 0;
                        Vector3 sP = Vector3.zero, sN = Vector3.zero;
                        float wSum = 0f;
                        for (int i = 0; i < nPts; i++)
                        {
                            float d2 = (qPts[i] - cand).sqrMagnitude;
                            if (d2 < bestSq) { bestSq = d2; bestI = i; }
                            if (d2 <= r2Max)
                            {
                                float tR = 1f - d2 / r2Max;
                                float gw = tR * tR * Mathf.Exp(-d2 * inv2Sig2);
                                sP += qPts[i] * gw;
                                sN += qNrms[i] * gw;
                                wSum += gw;
                            }
                        }
                        nearDist = Mathf.Sqrt(bestSq);
                        pAvg = wSum > 1e-6f ? (sP / wSum) : qPts[bestI];
                        surfNrm = sN.sqrMagnitude > 1e-6f ? sN.normalized : qNrms[bestI];
                        signedDist = Vector3.Dot(cand - pAvg, surfNrm);
                    }

                    // 1) Clean bind-pose reset (prevents clip fist thumb hyper-flex/twist residue)
                    Quaternion origProxRot = thumbProx.rotation;
                    Quaternion origInterRot = thumbInter.rotation;
                    Quaternion origDistRot = thumbDist != null ? thumbDist.rotation : Quaternion.identity;

                    thumbProx.localRotation = isLeft ? _lThProxBindLocalRot : _rThProxBindLocalRot;
                    thumbInter.localRotation = isLeft ? _lThInterBindLocalRot : _rThInterBindLocalRot;
                    if (thumbDist != null) thumbDist.localRotation = isLeft ? _lThDistBindLocalRot : _rThDistBindLocalRot;

                    // 2) Anatomical flush clearances (tapered Prox->Inter->Dist->Tip so thumb pad & tip hug breast skin 0mm flush)
                    float lenID = Mathf.Max(0.013f, isLeft ? _lThumbLenID : _rThumbLenID);

                    float clrInter = Mathf.Max(thumbSkinClearanceMeters - (_liveFingerHugThumbBase ? 0.0024f : 0.0004f), 0.0036f);
                    float clrDist  = Mathf.Max(thumbSkinClearanceMeters - (_liveFingerHugThumbBase ? 0.0014f : 0.0006f), 0.0046f);
                    float clrTip   = Mathf.Max(thumbSkinClearanceMeters - 0.0014f, 0.0046f);

                    // 3 & 4) STRICT 1-AXIS ANATOMICAL HINGE FITTER on ALL 3 thumb joints (Prox/Inter/Dist):
                    //    Eliminates 3D FromToRotation diagonal holonomy & axial roll completely at the thumb base
                    //    (0.0 deg Prox/Inter/Dist twist, zero thenar-web skin pinch, zero sideways kink!), while
                    //    fitting Inter/Dist/Tip flush onto the 2-bone LBS GPU-squished breast surface!
                    {
                        float bwThumb = Mathf.Clamp01(w);

                        float EvalThumbSurfDist(Vector3 probeW)
                        {
                            QueryGaussianSurf(probeW, out _, out _, out float sd, out float nearD);
                            return (nearD <= 0.022f) ? sd : (sd < 0f ? sd : nearD);
                        }

                        void FitThumbHingeJoint(
                            Transform joint,
                            Quaternion origRot,
                            Vector3 flexAxisW,
                            System.Func<Vector3> getProbeWorld,
                            float targetCenterDist,
                            float minDeg,
                            float maxDeg,
                            float extPenaltyScale = 0.0008f)
                        {
                            Quaternion baseRot = joint.rotation;
                            float bestDeg = 0f;
                            float bestCost = float.MaxValue;

                            float EvalCost(float deg)
                            {
                                joint.rotation = Quaternion.AngleAxis(deg, flexAxisW) * baseRot;
                                float sd = EvalThumbSurfDist(getProbeWorld());
                                float err = sd - targetCenterDist;
                                // Pull flush onto breast skin (2.6x air-gap penalty, 6.0x burial penalty)
                                float distCost = err < 0f ? (-err * 6.0f) : (err * 2.6f);
                                float reg = 0.0000004f * deg * deg + (deg < -2f ? extPenaltyScale * (-2f - deg) : 0f);
                                return distCost + reg;
                            }

                            int steps = Mathf.Max(8, Mathf.CeilToInt((maxDeg - minDeg) / 4.0f));
                            for (int s = 0; s <= steps; s++)
                            {
                                float deg = Mathf.Lerp(minDeg, maxDeg, s / (float)steps);
                                float c = EvalCost(deg);
                                if (c < bestCost) { bestCost = c; bestDeg = deg; }
                            }
                            float lo = Mathf.Max(minDeg, bestDeg - 4.0f);
                            float hi = Mathf.Min(maxDeg, bestDeg + 4.0f);
                            for (int it = 0; it < 5; it++)
                            {
                                float m1 = lo + (hi - lo) * 0.382f;
                                float m2 = lo + (hi - lo) * 0.618f;
                                if (EvalCost(m1) <= EvalCost(m2)) hi = m2;
                                else lo = m1;
                            }
                            float finalDeg = 0.5f * (lo + hi);
                            Quaternion targetRot = Quaternion.AngleAxis(finalDeg, flexAxisW) * baseRot;
                            joint.rotation = Quaternion.Slerp(origRot, targetRot, bwThumb);
                        }

                        // 1) ThumbProx (CMC): pure 1-axis hinge from T-pose bind (0.0 deg twist, capped backward extension
                        //    so the thumb base / thenar web NEVER twists or hyper-extends behind the palm!)
                        Vector3 proxAxisW = thumbProx.TransformDirection(thProxAxisL).normalized;
                        Vector3 proxPadW  = thumbProx.TransformDirection(thProxPadL).normalized;
                        Vector3 proxFlexAxisW = Vector3.Cross(proxAxisW, proxPadW);
                        if (proxFlexAxisW.sqrMagnitude > 1e-6f)
                        {
                            proxFlexAxisW.Normalize();
                            FitThumbHingeJoint(thumbProx, origProxRot, proxFlexAxisW, () => thumbInter.position, clrInter, -22f, 44f, 0.0003f);
                        }

                        if (thumbDist != null)
                        {
                            // 2) ThumbInter (MCP): pure 1-axis anatomical flexion toward thumb pad
                            Vector3 interAxisW = thumbInter.TransformDirection(thInterAxisL).normalized;
                            Vector3 interPadW  = thumbInter.TransformDirection(thInterPadL).normalized;
                            Vector3 interFlexAxisW = Vector3.Cross(interAxisW, interPadW);
                            if (interFlexAxisW.sqrMagnitude > 1e-6f)
                            {
                                interFlexAxisW.Normalize();
                                FitThumbHingeJoint(thumbInter, origInterRot, interFlexAxisW, () => thumbDist.position, clrDist, -10f, 60f);
                            }

                            // 3) ThumbDist (IP): pure 1-axis anatomical flexion placing thumb tip flush on breast skin
                            float tipLen = lenID * 0.85f;
                            Vector3 distAxisW = thumbDist.TransformDirection(thDistAxisL).normalized;
                            Vector3 distPadW  = thumbDist.TransformDirection(thDistPadL).normalized;
                            Vector3 distFlexAxisW = Vector3.Cross(distAxisW, distPadW);
                            if (distFlexAxisW.sqrMagnitude > 1e-6f)
                            {
                                distFlexAxisW.Normalize();
                                FitThumbHingeJoint(thumbDist, origDistRot, distFlexAxisW,
                                    () => thumbDist.position + thumbDist.TransformDirection(thDistAxisL).normalized * tipLen,
                                    clrTip, -8f, 65f);
                            }
                        }
                    }
                }
                else if (hasThumbTargets)
                {
                    Vector3 liveInterPosW = breastBone.TransformPoint(thInterPosLocal);
                    Vector3 liveInterNrmW = breastBone.TransformDirection(thInterNrmLocal).normalized;
                    Vector3 liveDistPosW  = breastBone.TransformPoint(thDistPosLocal);
                    Vector3 liveDistNrmW  = breastBone.TransformDirection(thDistNrmLocal).normalized;
                    Vector3 liveTipPosW   = breastBone.TransformPoint(thTipPosLocal);
                    Vector3 liveTipNrmW   = breastBone.TransformDirection(thTipNrmLocal).normalized;

                    AimThumbJointTwistFree(thumbProx, liveInterPosW, -liveInterNrmW, thProxAxisL, thProxPadL, w);
                    if (thumbDist != null)
                    {
                        AimThumbJointTwistFree(thumbInter, liveDistPosW, -liveDistNrmW, thInterAxisL, thInterPadL, w);
                        // Bend nail phalanx (ThumbDistal) directly onto the curved breast-skin thumbnail target (zero tip float!)
                        AimThumbJointTwistFree(thumbDist, liveTipPosW, -liveTipNrmW, thDistAxisL, thDistPadL, w);
                    }
                }
            }

            // 7. Optional external front-wall hand stop (for upright standing partner contact on PlusXL):
            //    Stops hands & fingertips smoothly right before penetrating partner's front skin while torso advances & squishes breasts!
            //    CRITICAL: Pass poleRollOffsetDeg = 0f (pole roll was already applied in step 4!) and solve shift analytically
            //    with soft-knee + temporal smoothing so wrist/elbow NEVER snap or jitter between frames!
            float appliedStopClampM = 0f;
            if (_extHandMaxZEnabled && hand != null && upperArm != null && lowerArm != null && w > 1e-4f)
            {
                Vector3 charFwdXZ = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                charFwdXZ = charFwdXZ.sqrMagnitude > 1e-6f ? charFwdXZ.normalized : Vector3.forward;
                Vector3 charRightXZ = Vector3.ProjectOnPlane(transform.right, Vector3.up);
                charRightXZ = charRightXZ.sqrMagnitude > 1e-6f ? charRightXZ.normalized : Vector3.right;
                Vector3 chestRefPos = _chest != null ? _chest.position : transform.position;
                float outXSign = (Vector3.Dot(hand.position - chestRefPos, charRightXZ) >= 0f) ? 1f : -1f;
                Vector3 shiftDir = charRightXZ * (outXSign * _extHandStopOutwardRatio) - charFwdXZ;
                float rawDesiredShift = 0f;
                float hardFloorShift = 0f;

                if (_extHandObstacleSignedClearFn != null)
                {
                    _handStopProbeBuf.Clear();
                    Vector3[] handVertsL = isLeft ? _lHandAllLocalPts : _rHandAllLocalPts;
                    Vector3[][] fVertsL = isLeft ? _lFingerVertsLocal : _rFingerVertsLocal;
                    Vector3[][] thVertsL = isLeft ? _lThumbVertsLocal : _rThumbVertsLocal;
                    Transform[] thBones = new[] { thumbProx, thumbInter, thumbDist };
                    if (handVertsL != null && handVertsL.Length > 0)
                    {
                        int hStride = Mathf.Max(1, handVertsL.Length / 16);
                        for (int vi = 0; vi < handVertsL.Length; vi += hStride)
                            _handStopProbeBuf.Add(hand.TransformPoint(handVertsL[vi]));
                    }
                    else
                    {
                        _handStopProbeBuf.Add(hand.position);
                    }
                    if (fingerJoints != null && fVertsL != null)
                    {
                        for (int fi = 0; fi < fingerJoints.Length && fi < fVertsL.Length; fi++)
                        {
                            Transform fj = fingerJoints[fi];
                            var arr = fVertsL[fi];
                            if (fj == null || arr == null || arr.Length == 0) continue;
                            int fStride = Mathf.Max(1, arr.Length / 3);
                            for (int vi = 0; vi < arr.Length; vi += fStride)
                                _handStopProbeBuf.Add(fj.TransformPoint(arr[vi]));
                        }
                    }
                    if (thVertsL != null)
                    {
                        for (int ti = 0; ti < thBones.Length && ti < thVertsL.Length; ti++)
                        {
                            Transform tj = thBones[ti];
                            var arr = thVertsL[ti];
                            if (tj == null || arr == null || arr.Length == 0) continue;
                            int tStride = Mathf.Max(1, arr.Length / 3);
                            for (int vi = 0; vi < arr.Length; vi += tStride)
                                _handStopProbeBuf.Add(tj.TransformPoint(arr[vi]));
                        }
                    }

                    float EvalShiftedMinClear(float shiftM)
                    {
                        Vector3 dW = shiftDir * shiftM;
                        float minC = 999f;
                        for (int i = 0; i < _handStopProbeBuf.Count; i++)
                        {
                            float c = _extHandObstacleSignedClearFn(_handStopProbeBuf[i] + dW);
                            if (c < minC) minC = c;
                        }
                        return minC;
                    }

                    // Solve exact scalar shift for soft-cushion target (margin + 4.5mm) and hard zero-pen floor (margin)
                    // via monotone bisection over rigid translated probe points (zero overshoot, zero IK distortion!)
                    const float softKneeM = 0.0055f;
                    float targetSoftMargin = _extHandObstacleMarginM + 0.0035f;
                    float c0 = EvalShiftedMinClear(0f);
                    if (c0 < targetSoftMargin + softKneeM)
                    {
                        float SolveShiftForTarget(float targetC)
                        {
                            if (c0 >= targetC) return 0f;
                            float lo = 0f, hi = 0.085f;
                            for (int bi = 0; bi < 12; bi++)
                            {
                                float mid = 0.5f * (lo + hi);
                                if (EvalShiftedMinClear(mid) >= targetC) hi = mid;
                                else lo = mid;
                            }
                            return hi;
                        }

                        float rawSoft = SolveShiftForTarget(targetSoftMargin);
                        // C1 smooth soft-knee entry so entering/exiting stop has zero velocity kink
                        float x = rawSoft;
                        rawDesiredShift = 0.5f * (x + Mathf.Sqrt(x * x + softKneeM * softKneeM)) - 0.5f * softKneeM;
                        hardFloorShift = SolveShiftForTarget(_extHandObstacleMarginM);
                    }
                }
                else
                {
                    Vector3[] distAxes = isLeft ? _lFingerDistalAxisL : _rFingerDistalAxisL;
                    float maxHandZ = hand.position.z + 0.014f;
                    if (fingerJoints != null)
                    {
                        for (int fi = 0; fi < fingerJoints.Length; fi++)
                        {
                            Transform fj = fingerJoints[fi];
                            if (fj == null) continue;
                            float jz = fj.position.z + 0.008f;
                            if (jz > maxHandZ) maxHandZ = jz;
                            if ((fi % 3) == 2 && distAxes != null && (fi / 3) < distAxes.Length)
                            {
                                Vector3 tipW = fj.position + fj.TransformDirection(distAxes[fi / 3]).normalized * 0.020f;
                                if (tipW.z + 0.006f > maxHandZ) maxHandZ = tipW.z + 0.006f;
                            }
                        }
                    }
                    if (thumbProx != null) maxHandZ = Mathf.Max(maxHandZ, thumbProx.position.z + 0.009f);
                    if (thumbInter != null) maxHandZ = Mathf.Max(maxHandZ, thumbInter.position.z + 0.008f);
                    if (thumbDist != null)
                    {
                        maxHandZ = Mathf.Max(maxHandZ, thumbDist.position.z + 0.007f);
                        Vector3 thTipW = thumbDist.position + thumbDist.TransformDirection(thDistAxisL).normalized * 0.018f;
                        maxHandZ = Mathf.Max(maxHandZ, thTipW.z + 0.006f);
                    }
                    float overZ = maxHandZ - _extHandMaxZWorld;
                    const float softKneeM = 0.0055f;
                    rawDesiredShift = 0.5f * (overZ + Mathf.Sqrt(overZ * overZ + softKneeM * softKneeM));
                    hardFloorShift = Mathf.Max(0f, overZ);
                }

                // Critically-smooth temporal filter across frames + hard zero-penetration floor
                float dtSmooth = Mathf.Clamp(_lastStepDt, 1f / 120f, 0.05f);
                float alphaSmooth = 1f - Mathf.Exp(-dtSmooth / 0.045f);
                float prevSmooth = isLeft ? _smoothHandStopShiftL : _smoothHandStopShiftR;
                bool hasPrev = isLeft ? _hasSmoothHandStopL : _hasSmoothHandStopR;
                float filtered = hasPrev ? Mathf.Lerp(prevSmooth, rawDesiredShift, alphaSmooth) : rawDesiredShift;
                float finalShift = Mathf.Max(filtered, hardFloorShift);
                if (isLeft) { _smoothHandStopShiftL = finalShift; _hasSmoothHandStopL = true; }
                else { _smoothHandStopShiftR = finalShift; _hasSmoothHandStopR = true; }

                appliedStopClampM = finalShift;
                if (finalShift > 1e-5f)
                {
                    Vector3 clampedWristW = hand.position + shiftDir * finalShift;
                    Quaternion lockedHandRot = hand.rotation;
                    // CRITICAL: poleRollOffsetDeg = 0f (pole roll was already applied in step 4 -> ZERO elbow snap!)
                    SolveTwoBoneArmIK(upperArm, lowerArm, hand, clampedWristW, lockedHandRot, 0f);
                }
            }
            if (isLeft) LastHandFrontStopClampMetersL = appliedStopClampM;
            else LastHandFrontStopClampMetersR = appliedStopClampM;

            Vector3 rawClip = isLeft ? _rawClipWristWorldL : _rawClipWristWorldR;
            appliedOffsetChest = _chest.InverseTransformDirection(hand.position - rawClip);
        }

        private static void AimThumbJointTwistFree(
            Transform joint,
            Vector3 targetPosWorld,
            Vector3 desiredPadInwardWorld,
            Vector3 localAxis,
            Vector3 localPadInward,
            float weight)
        {
            if (joint == null) return;
            Vector3 aimDir = targetPosWorld - joint.position;
            if (aimDir.sqrMagnitude < 1e-8f) return;
            aimDir.Normalize();

            Vector3 pad = Vector3.ProjectOnPlane(desiredPadInwardWorld, aimDir);
            if (pad.sqrMagnitude < 1e-6f) return;
            pad.Normalize();

            Quaternion qLocal = Quaternion.LookRotation(localAxis, localPadInward);
            Quaternion qWorld = Quaternion.LookRotation(aimDir, pad);
            Quaternion targetRot = qWorld * Quaternion.Inverse(qLocal);
            joint.rotation = Quaternion.Slerp(joint.rotation, targetRot, Mathf.Clamp01(weight));
        }

        private void ApplyOpenLoopOffsetMode()
        {
            if (CurrentBodyFitWeight <= 1e-4f)
            {
                LastAppliedOffsetChestL = Vector3.zero;
                LastAppliedOffsetChestR = Vector3.zero;
                LastAppliedWristDorsiflexDeg = 0f;
                return;
            }

            float dRadius = softBody.rigTuning.collisionRadius - referenceBreastRadius;
            float dLength = softBody.rigTuning.springLength - referenceSpringLength;
            float extraDroop = Mathf.Max(0f, dLength) * droopVerticalGain;
            float leftOutSign = -1f;
            if (softBody.breastLeft != null)
            {
                float lx = _chest.InverseTransformPoint(softBody.breastLeft.position).x;
                if (Mathf.Abs(lx) > 1e-4f) leftOutSign = Mathf.Sign(lx);
            }

            float latGain = dRadius >= 0f ? lateralExpandGain : lateralShrinkGain;
            float extraScaleX = Mathf.Max(0f, softBody.rigTuning.restLocalScale.x - 1.0f);
            float latMeters = baseLateralClearanceMeters + dRadius * latGain + extraScaleX * boneScaleLateralMeters;
            float fwdMeters = baseForwardOffsetMeters + dLength * forwardLengthGain;

            Vector3 offsetChestL = Vector3.ClampMagnitude(new Vector3(leftOutSign * latMeters, -extraDroop, fwdMeters) * CurrentBodyFitWeight, maxHandFitOffsetMeters);
            Vector3 offsetChestR = Vector3.ClampMagnitude(new Vector3(-leftOutSign * latMeters, -extraDroop, fwdMeters) * CurrentBodyFitWeight, maxHandFitOffsetMeters);
            LastAppliedOffsetChestL = offsetChestL;
            LastAppliedOffsetChestR = offsetChestR;

            float sPole = _hasJointAngleOverrides ? _ovrShoulderPoleDeg : shoulderElbowPoleOffsetDeg;
            float wristDeg = ((_hasJointAngleOverrides ? _ovrWristDorsiflexDeg : baseWristDorsiflexDeg)
                            + Mathf.Max(0f, dRadius * 100f) * wristDorsiflexPerCmRadius
                            - Mathf.Max(0f, dLength * 100f) * wristDomeWrapPerCmLength) * CurrentBodyFitWeight;
            LastAppliedWristDorsiflexDeg = wristDeg;

            Quaternion targetRotL = Quaternion.AngleAxis(leftOutSign * wristDeg, _chest.up) * _lHand.rotation;
            Quaternion targetRotR = Quaternion.AngleAxis(-leftOutSign * wristDeg, _chest.up) * _rHand.rotation;
            SolveTwoBoneArmIK(_lUpperArm, _lLowerArm, _lHand, _lHand.position + _chest.TransformDirection(offsetChestL), targetRotL, sPole * CurrentBodyFitWeight);
            SolveTwoBoneArmIK(_rUpperArm, _rLowerArm, _rHand, _rHand.position + _chest.TransformDirection(offsetChestR), targetRotR, -sPole * CurrentBodyFitWeight);
        }

        /// <summary>
        /// Exact pole-preserving analytical Two-Bone Arm IK with optional elbow-pole roll offset:
        /// places `hand` at `targetWorldPos` with exact `targetHandWorldRot`, smoothly rotating
        /// shoulder (`upperArm`) and elbow (`lowerArm`) without popping or wrist twist.
        /// </summary>
        private static void SolveTwoBoneArmIK(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 targetWorldPos,
            Quaternion targetHandWorldRot,
            float poleRollOffsetDeg = 0f)
        {
            if (upperArm == null || lowerArm == null || hand == null) return;

            Vector3 a = upperArm.position;
            Vector3 b = lowerArm.position;
            Vector3 c = hand.position;

            Vector3 ab = b - a;
            Vector3 bc = c - b;
            Vector3 ac = c - a;
            Vector3 at = targetWorldPos - a;

            float lenAB = ab.magnitude;
            float lenBC = bc.magnitude;
            if (lenAB < 1e-4f || lenBC < 1e-4f) return;

            float minReach = Mathf.Abs(lenAB - lenBC) + 0.005f;
            float maxReach = (lenAB + lenBC) - 0.003f;
            float lenAT = Mathf.Clamp(at.magnitude, minReach, maxReach);
            float lenAC = Mathf.Clamp(ac.magnitude, minReach, maxReach);

            float cosOldElbow = Mathf.Clamp((lenAB * lenAB + lenBC * lenBC - lenAC * lenAC) / (2f * lenAB * lenBC), -1f, 1f);
            float cosNewElbow = Mathf.Clamp((lenAB * lenAB + lenBC * lenBC - lenAT * lenAT) / (2f * lenAB * lenBC), -1f, 1f);
            float oldElbowAngle = Mathf.Acos(cosOldElbow);
            float newElbowAngle = Mathf.Acos(cosNewElbow);

            Vector3 bendAxis = Vector3.Cross(ab, bc);
            if (bendAxis.sqrMagnitude < 1e-8f)
            {
                bendAxis = Vector3.Cross(ac, Vector3.up);
                if (bendAxis.sqrMagnitude < 1e-8f) bendAxis = Vector3.forward;
            }
            bendAxis.Normalize();

            // 1. Adjust elbow bend angle in-plane
            float deltaElbowDeg = (oldElbowAngle - newElbowAngle) * Mathf.Rad2Deg;
            if (Mathf.Abs(deltaElbowDeg) > 1e-4f)
            {
                lowerArm.rotation = Quaternion.AngleAxis(deltaElbowDeg, bendAxis) * lowerArm.rotation;
            }

            // 2. Swing upperArm so (hand - upperArm) aligns directly with (target - upperArm)
            Vector3 newAC = hand.position - upperArm.position;
            if (newAC.sqrMagnitude > 1e-8f && at.sqrMagnitude > 1e-8f)
            {
                Quaternion swing = Quaternion.FromToRotation(newAC.normalized, at.normalized);
                upperArm.rotation = swing * upperArm.rotation;
            }

            // 3. Optional shoulder/elbow pole roll around the Shoulder->Wrist axis
            if (Mathf.Abs(poleRollOffsetDeg) > 1e-3f && at.sqrMagnitude > 1e-8f)
            {
                Quaternion poleRoll = Quaternion.AngleAxis(poleRollOffsetDeg, at.normalized);
                upperArm.rotation = poleRoll * upperArm.rotation;
            }

            // 4. Set exact desired world hand/wrist rotation (aligned to breast surface normal + wrist overrides)
            hand.rotation = targetHandWorldRot;
        }

        private static Quaternion[] CaptureRotArray(Transform[] joints)
        {
            if (joints == null) return null;
            var arr = new Quaternion[joints.Length];
            for (int i = 0; i < joints.Length; i++)
                arr[i] = joints[i] != null ? joints[i].localRotation : Quaternion.identity;
            return arr;
        }

        private static void ApplyCachedRotArray(Transform[] joints, Quaternion[] cached, float blendW = 1f)
        {
            if (joints == null || cached == null) return;
            int n = Mathf.Min(joints.Length, cached.Length);
            bool partial = blendW < 0.999f;
            for (int i = 0; i < n; i++)
            {
                if (joints[i] == null) continue;
                joints[i].localRotation = partial
                    ? Quaternion.Slerp(joints[i].localRotation, cached[i], blendW)
                    : cached[i];
            }
        }

        private static Quaternion[] CaptureThumb(Transform p, Transform i, Transform d)
        {
            return new[]
            {
                p != null ? p.localRotation : Quaternion.identity,
                i != null ? i.localRotation : Quaternion.identity,
                d != null ? d.localRotation : Quaternion.identity
            };
        }

        private static void ApplyCachedThumb(Transform p, Transform i, Transform d, Quaternion[] cached, float blendW = 1f)
        {
            if (cached == null || cached.Length < 3) return;
            bool partial = blendW < 0.999f;
            if (p != null) p.localRotation = partial ? Quaternion.Slerp(p.localRotation, cached[0], blendW) : cached[0];
            if (i != null) i.localRotation = partial ? Quaternion.Slerp(i.localRotation, cached[1], blendW) : cached[1];
            if (d != null) d.localRotation = partial ? Quaternion.Slerp(d.localRotation, cached[2], blendW) : cached[2];
        }

        private static void ConformFingersToLiveBreastSurface(
            bool isLeft,
            Transform hand,
            Transform[] fingerJoints,
            Vector3 fingerLocal,
            Vector3 radialLocal,
            Vector3[] distalAxesLocal,
            Quaternion[] bindLocalRots,
            Vector3[] flexAxesInHand,
            Vector3[] livePts,
            Vector3[] liveNrms,
            float targetClearM,
            float blendWeight)
        {
            int fullNPts = livePts.Length;
            Vector3 fallbackFlexAxisW = hand.TransformDirection(radialLocal).normalized * (isLeft ? 1f : -1f);
            float bw = Mathf.Clamp01(blendWeight);

            // Spatial ROI pre-filter ONCE per finger (~50 local verts instead of ~2,500) + analytical rotation
            // (zero Transform.rotation dirty-thrashing inside the 25-step sweep) -> ~50x faster with 0.000mm diff!
            var localPtsBuf = new List<Vector3>(128);
            var localNrmsBuf = new List<Vector3>(128);

            float EvalSignedDist(Vector3 probeW, List<Vector3> pts, List<Vector3> nrms)
            {
                // Continuous C2 compact-support Gaussian MLS centered at probeW (eliminates 0-BPM discrete finger twitch!)
                int nPts = pts.Count;
                const float r2Max = 0.032f * 0.032f;
                const float inv2Sig2 = 1f / (2f * 0.014f * 0.014f);
                float bestSq = float.MaxValue;
                int bestI = 0;
                Vector3 wP = Vector3.zero, wN = Vector3.zero;
                float wSum = 0f;
                for (int i = 0; i < nPts; i++)
                {
                    float d2 = (pts[i] - probeW).sqrMagnitude;
                    if (d2 < bestSq) { bestSq = d2; bestI = i; }
                    if (d2 <= r2Max)
                    {
                        float tR = 1f - d2 / r2Max;
                        float gw = tR * tR * Mathf.Exp(-d2 * inv2Sig2);
                        wP += pts[i] * gw;
                        wN += nrms[i] * gw;
                        wSum += gw;
                    }
                }
                Vector3 pAvg = wSum > 1e-6f ? (wP / wSum) : pts[bestI];
                Vector3 nAvg = wN.sqrMagnitude > 1e-6f ? wN.normalized : nrms[bestI];
                float sDot = Vector3.Dot(probeW - pAvg, nAvg);
                return (bestSq <= 0.030f * 0.030f) ? sDot : (sDot < 0f ? sDot : Mathf.Sqrt(bestSq));
            }

            void FitSingleJoint(
                Transform joint,
                Vector3 flexAxisW,
                Vector3 baseProbeWorld,
                float targetCenterDist,
                float minAnatDeg,
                float maxAnatDeg,
                List<Vector3> pts,
                List<Vector3> nrms)
            {
                if (joint == null || pts.Count == 0) return;
                Quaternion baseRot = joint.rotation;
                Vector3 jointPos = joint.position;
                Vector3 baseOffset = baseProbeWorld - jointPos;
                float bestDeg = 0f;
                float bestCost = float.MaxValue;

                float EvalCost(float deg)
                {
                    Vector3 probeW = jointPos + Quaternion.AngleAxis(deg, flexAxisW) * baseOffset;
                    float sd = EvalSignedDist(probeW, pts, nrms);
                    float err = sd - targetCenterDist;
                    // Firmly pull fingers flush against breast skin (2.2x air-gap penalty, 6.0x burial penalty)
                    float distCost = err < 0f ? (-err * 6.0f) : (err * 2.2f);
                    float reg = 0.0000005f * deg * deg + (deg < -3f ? 0.0008f * (-3f - deg) : 0f);
                    return distCost + reg;
                }

                int steps = Mathf.Max(8, Mathf.CeilToInt((maxAnatDeg - minAnatDeg) / 4.0f));
                for (int s = 0; s <= steps; s++)
                {
                    float deg = Mathf.Lerp(minAnatDeg, maxAnatDeg, s / (float)steps);
                    float c = EvalCost(deg);
                    if (c < bestCost) { bestCost = c; bestDeg = deg; }
                }
                float lo = Mathf.Max(minAnatDeg, bestDeg - 4.0f);
                float hi = Mathf.Min(maxAnatDeg, bestDeg + 4.0f);
                for (int it = 0; it < 5; it++)
                {
                    float m1 = lo + (hi - lo) * 0.382f;
                    float m2 = lo + (hi - lo) * 0.618f;
                    if (EvalCost(m1) <= EvalCost(m2)) hi = m2;
                    else lo = m1;
                }
                float finalDeg = 0.5f * (lo + hi);
                joint.rotation = Quaternion.AngleAxis(finalDeg * bw, flexAxisW) * baseRot;
            }

            // 4 fingers x 3 joints: [IdxP, IdxI, IdxD, MidP, MidI, MidD, RingP, RingI, RingD, LitP, LitI, LitD]
            for (int f = 0; f < 4; f++)
            {
                int b = f * 3;
                if (b + 2 >= fingerJoints.Length) break;
                Transform jP = fingerJoints[b];
                Transform jI = fingerJoints[b + 1];
                Transform jD = fingerJoints[b + 2];
                if (jP == null || jI == null || jD == null) continue;

                // Clean bind-pose reset (blended by bw) so clip clenched-fist spread/twist never distorts Little finger
                if (bindLocalRots != null && b + 2 < bindLocalRots.Length)
                {
                    jP.localRotation = Quaternion.Slerp(jP.localRotation, bindLocalRots[b], bw);
                    jI.localRotation = Quaternion.Slerp(jI.localRotation, bindLocalRots[b + 1], bw);
                    jD.localRotation = Quaternion.Slerp(jD.localRotation, bindLocalRots[b + 2], bw);
                }

                // Pre-filter breast surface vertices within 9.5cm of finger knuckle (strictly covers full finger reach + 2cm Gaussian radius)
                localPtsBuf.Clear();
                localNrmsBuf.Clear();
                Vector3 fingerOrigin = jP.position;
                const float fRoiSq = 0.095f * 0.095f;
                for (int i = 0; i < fullNPts; i++)
                {
                    if ((livePts[i] - fingerOrigin).sqrMagnitude <= fRoiSq)
                    {
                        localPtsBuf.Add(livePts[i]);
                        localNrmsBuf.Add(liveNrms[i]);
                    }
                }
                if (localPtsBuf.Count < 8)
                {
                    for (int i = 0; i < fullNPts; i++)
                    {
                        localPtsBuf.Add(livePts[i]);
                        localNrmsBuf.Add(liveNrms[i]);
                    }
                }

                Vector3 flexAxisW = (flexAxesInHand != null && f < flexAxesInHand.Length && flexAxesInHand[f].sqrMagnitude > 1e-4f)
                    ? hand.TransformDirection(flexAxesInHand[f]).normalized
                    : fallbackFlexAxisW;

                float lenID = Mathf.Max(0.012f, Vector3.Distance(jI.position, jD.position));
                float tipLen = lenID * 0.82f;
                Vector3 distAxisL = (distalAxesLocal != null && f < distalAxesLocal.Length && distalAxesLocal[f].sqrMagnitude > 1e-4f)
                    ? distalAxesLocal[f]
                    : jD.InverseTransformDirection((jD.position - jI.position).normalized);

                // 1) Proximal -> hug Intermediate joint flush to GPU-squished breast surface (up to 56 deg natural cup)
                FitSingleJoint(jP, flexAxisW, jI.position, 0.0070f + targetClearM, -10f, 56f, localPtsBuf, localNrmsBuf);

                // 2) Intermediate -> hug Distal joint flush (PIP joint [-4..+74] deg)
                FitSingleJoint(jI, flexAxisW, jD.position, 0.0060f + targetClearM, -4f, 74f, localPtsBuf, localNrmsBuf);

                // 3) Distal -> hug true distal fingertip pad flush (DIP joint [-4..+68] deg)
                FitSingleJoint(jD, flexAxisW, jD.position + jD.TransformDirection(distAxisL) * tipLen, 0.0050f + targetClearM, -4f, 68f, localPtsBuf, localNrmsBuf);
            }
        }
    }
}
