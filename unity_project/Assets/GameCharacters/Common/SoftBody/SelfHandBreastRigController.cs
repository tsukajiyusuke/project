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
        OpenLoopOffsetAndAngles = 1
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
        public bool IsSocketCalibrated => _socketCalibrated;

        // Optional per-state wrist/shoulder angle overrides (set by SelfHandBreastStateBehaviour)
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

        // Calibrated breast surface contact sockets & exact mesh-projected thumb targets (in breastLeft / breastRight local space!)
        private bool _socketCalibrated;
        private Vector3 _socketPosLocalL, _socketNormalLocalL;
        private Vector3 _socketPosLocalR, _socketNormalLocalR;
        private bool _hasThumbTargetsL, _hasThumbTargetsR;
        private Vector3 _thInterPosLocalL, _thInterNrmLocalL, _thDistPosLocalL, _thDistNrmLocalL, _thTipPosLocalL, _thTipNrmLocalL;
        private Vector3 _thInterPosLocalR, _thInterNrmLocalR, _thDistPosLocalR, _thDistNrmLocalR, _thTipPosLocalR, _thTipNrmLocalR;

        // Saved unmodified clip wrist positions from Pass 1 for diagnostics
        private Vector3 _rawClipWristWorldL, _rawClipWristWorldR;

        private void Awake()
        {
            CacheReferences();
            CalibrateSurfaceSockets();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (softBody != null) softBody.linkedHandRig = this;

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
                out _lThProxAxisL, out _lThProxPadL, out _lThInterAxisL, out _lThInterPadL, out _lThDistAxisL, out _lThDistPadL);
            CacheThumbLocalFrames(_rHand, _rThumbProx, _rThumbInter, _rThumbDist, _rPalmInnerLocal,
                out _rThumbProxInHand, out _rThumbLenPI, out _rThumbLenID,
                out _rThProxAxisL, out _rThProxPadL, out _rThInterAxisL, out _rThInterPadL, out _rThDistAxisL, out _rThDistPadL);
            _palmFrameCached = true;
        }

        private static void CacheThumbLocalFrames(
            Transform hand, Transform thProx, Transform thInter, Transform thDist, Vector3 palmInnerInHand,
            out Vector3 thProxInHand, out float lenPI, out float lenID,
            out Vector3 pAxisL, out Vector3 pPadL, out Vector3 iAxisL, out Vector3 iPadL, out Vector3 dAxisL, out Vector3 dPadL)
        {
            thProxInHand = Vector3.zero;
            lenPI = 0.028f; lenID = 0.024f;
            pAxisL = Vector3.forward; pPadL = Vector3.up;
            iAxisL = Vector3.forward; iPadL = Vector3.up;
            dAxisL = Vector3.forward; dPadL = Vector3.up;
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

            // Update palm thickness offset in case Inspector value changed
            if (_bonesCached) CacheAnatomicalPalmFrames();

            bool okL = false, okR = false;
            if (bodySkinnedMesh != null && bodySkinnedMesh.sharedMesh != null)
            {
                var tmpBake = new Mesh();
                bool prevOff = bodySkinnedMesh.updateWhenOffscreen;
                bool prevForce = bodySkinnedMesh.forceMatrixRecalculationPerRender;
                bodySkinnedMesh.updateWhenOffscreen = true;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = true;
                bodySkinnedMesh.BakeMesh(tmpBake);
                bodySkinnedMesh.updateWhenOffscreen = prevOff;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = prevForce;

                okL = TryCalibrateBreastSocketFromMesh(tmpBake, bodySkinnedMesh, softBody.breastLeft, true, -1f,
                    _lFingerLocal, _lPalmInnerLocal, _lPalmSkinLocal, _lThumbProxInHand, _lThumbLenPI, _lThumbLenID,
                    out _socketPosLocalL, out _socketNormalLocalL,
                    out _hasThumbTargetsL, out _thInterPosLocalL, out _thInterNrmLocalL, out _thDistPosLocalL, out _thDistNrmLocalL, out _thTipPosLocalL, out _thTipNrmLocalL);
                okR = TryCalibrateBreastSocketFromMesh(tmpBake, bodySkinnedMesh, softBody.breastRight, false, +1f,
                    _rFingerLocal, _rPalmInnerLocal, _rPalmSkinLocal, _rThumbProxInHand, _rThumbLenPI, _rThumbLenID,
                    out _socketPosLocalR, out _socketNormalLocalR,
                    out _hasThumbTargetsR, out _thInterPosLocalR, out _thInterNrmLocalR, out _thDistPosLocalR, out _thDistNrmLocalR, out _thTipPosLocalR, out _thTipNrmLocalR);
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            if (!okL) { BuildFallbackEllipsoidSocket(softBody.breastLeft, -1f, out _socketPosLocalL, out _socketNormalLocalL); _hasThumbTargetsL = false; }
            if (!okR) { BuildFallbackEllipsoidSocket(softBody.breastRight, +1f, out _socketPosLocalR, out _socketNormalLocalR); _hasThumbTargetsR = false; }
            _socketCalibrated = true;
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
            out bool hasThumbTargets,
            out Vector3 thInterPosLocal,
            out Vector3 thInterNrmLocal,
            out Vector3 thDistPosLocal,
            out Vector3 thDistNrmLocal,
            out Vector3 thTipPosLocal,
            out Vector3 thTipNrmLocal)
        {
            posLocalBreast = Vector3.zero;
            normalLocalBreast = Vector3.forward;
            hasThumbTargets = false;
            thInterPosLocal = thDistPosLocal = thTipPosLocal = Vector3.zero;
            thInterNrmLocal = thDistNrmLocal = thTipNrmLocal = Vector3.forward;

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

            float minY = 999f, maxY = -999f, maxZ = -999f;
            float outerExtX = rootChest.x;

            for (int vi = 0; vi < bws.Length && vi < verts.Length; vi++)
            {
                var bw = bws[vi];
                float w = (boneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                        + (boneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                        + (boneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                        + (boneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                if (w < 0.45f) continue;

                Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                Vector3 cp = _chest.InverseTransformPoint(wp);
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
            float alpha = 1f - Mathf.Exp(-weightBlendSpeed * dt);
            CurrentBodyFitWeight = Mathf.Lerp(CurrentBodyFitWeight, targetBodyFitWeight, alpha);
            CurrentSelfGrabWeight = Mathf.Lerp(CurrentSelfGrabWeight, targetSelfGrabWeight, alpha);
            CurrentSqueezeStrength = Mathf.Lerp(CurrentSqueezeStrength, targetSqueezeStrength, alpha);
            CurrentLiftFollowGain = Mathf.Lerp(CurrentLiftFollowGain, targetLiftFollowGain, alpha);
            CurrentPalmAdhesion = Mathf.Lerp(CurrentPalmAdhesion, targetPalmAdhesion, alpha);
            CurrentUnderLiftMeters = Mathf.Lerp(CurrentUnderLiftMeters, targetUnderLiftMeters, alpha);

            _rawClipWristWorldL = _lHand.position;
            _rawClipWristWorldR = _rHand.position;

            // Feed clean unmodified clip palm trajectory to SoftBodyBreastController (order 12000)
            softBody.linkedHandRig = this;
            softBody.SetSelfHandGrabInput(
                CurrentSelfGrabWeight,
                GetLeftPalmWorldPosition(),
                GetRightPalmWorldPosition(),
                CurrentSqueezeStrength,
                CurrentLiftFollowGain,
                CurrentPalmAdhesion,
                CurrentUnderLiftMeters);

            if (contactMode == HandContactMode.OpenLoopOffsetAndAngles)
            {
                ApplyOpenLoopOffsetMode();
            }
        }

        /// <summary>
        /// Pass 3 (Post-SoftBody callback, invoked automatically at the end of SoftBodyBreastController.StepSoftBody):
        /// Evaluates the LIVE deformed breast front-outer underside socket & surface normal, aligns palm normal
        /// + optional wrist/shoulder angles, and locks both hands via pole-controlled Two-Bone Arm IK (0-frame lag!).
        /// </summary>
        public void StepPostSoftBodyContactIK()
        {
            if (contactMode != HandContactMode.BreastSurfaceSocketIK) return;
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

            float wDorsi = _hasJointAngleOverrides ? _ovrWristDorsiflexDeg : wristDorsiflexOffsetDeg;
            float wYaw   = _hasJointAngleOverrides ? _ovrWristYawDeg : wristYawOffsetDeg;
            float wRoll  = _hasJointAngleOverrides ? _ovrWristRollDeg : wristRollOffsetDeg;
            float sPole  = _hasJointAngleOverrides ? _ovrShoulderPoleDeg : shoulderElbowPoleOffsetDeg;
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

            // Pass 4 (GPZ/lilToon GPU Indentation & Flesh-Bulge Bridge):
            // Update GPZ_Touch (dimples + pixel normals) & GPZ_Squish (underside flattening + flesh spread)
            // immediately after final hand poses are locked (0-frame lag in both PlayMode & Batchmode!).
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
            liveSkinWorld = breastBone.TransformPoint(socketPosLocal);
            liveNormalWorld = breastBone.TransformDirection(socketNormalLocal).normalized;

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

            // Compute exact wrist position so inner palm skin sits at liveSkinWorld + clearance
            Vector3 desiredSkinPoint = liveSkinWorld + liveNormalWorld * contactSkinClearanceMeters;
            Vector3 targetWristWorld = desiredSkinPoint - (targetHandRot * palmSkinLocal);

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

            // 6. Optional gentle finger cup curl around the convex underside (flexes fingers INWARD toward inner palm!)
            if (Mathf.Abs(fingerCupCurlDeg) > 1e-3f && fingerJoints != null && fingerJoints.Length > 0)
            {
                Vector3 curlAxisWorld = hand.TransformDirection(radialLocal).normalized;
                // Opposite sign to dorsiflexion: curls fingertips INWARD toward inner palm so they hug the convex breast dome!
                float perJointDeg = (isLeft ? fingerCupCurlDeg : -fingerCupCurlDeg) * 0.42f * w;
                Quaternion qCurl = Quaternion.AngleAxis(perJointDeg, curlAxisWorld);
                for (int i = 0; i < fingerJoints.Length; i++)
                {
                    if (fingerJoints[i] != null)
                    {
                        fingerJoints[i].rotation = qCurl * fingerJoints[i].rotation;
                    }
                }
            }

            // 7. Twist-Free Exact Mesh-Surface Thumb Conformance:
            //    Aims ThumbProximal -> liveInterTarget and ThumbIntermediate -> liveDistTarget with the
            //    soft thumb pad aligned strictly to -breastSurfaceNormal (ZERO twist, ZERO thumbs-up, ZERO burial!).
            if (enableThumbSurfaceConform && hasThumbTargets && thumbProx != null && thumbInter != null && w > 1e-4f)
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
    }
}
