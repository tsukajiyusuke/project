using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    public enum MilltinaNoBraBodyShape
    {
        NoBra_Big100_Cow100 = 0,
        NoBra_Big100_Cow0 = 1,
        NoBra_Big100_Cow100_PlusXL = 2
    }

    public enum ContactInteractionMode
    {
        Subtle = 0,
        Full = 1
    }

    public enum MarshmallowTexturePreset
    {
        NamerakaSoft = 0,    // 001 なめらか (やわらかめ) Smooth(Soft)
        NamerakaNormal = 1,  // 002 なめらか (ふつう)     Smooth(Normal)
        NamerakaHard = 2,    // 003 なめらか (かため)     Smooth(Hard)
        PurupuruSoft = 3,    // 004 ぷるぷる (やわらかめ) Jiggly(Soft)
        PurupuruNormal = 4,  // 005 ぷるぷる (ふつう)     Jiggly(Normal)
        PurupuruHard = 5,    // 006 ぷるぷる (かため)     Jiggly(Hard)
        TayunTayunSoft = 6,  // 007 たゆんたゆん (やわらかめ) Bouncy(Soft)
        TayunTayunNormal = 7,// 008 たゆんたゆん (ふつう)     Bouncy(Normal)
        TayunTayunHard = 8   // 009 たゆんたゆん (かため)     Bouncy(Hard)
    }

    [Serializable]
    public struct SelfLimbCollider
    {
        public string name;
        public Transform startBone;
        public Transform endBone;
        [Range(0f, 0.5f)] public float startFraction;
        public Vector3 localOffset;
        public float radius;
        [Range(0f, 1.5f)] public float pushStrength;
    }

    [Serializable]
    public struct BodyShapeRigTuning
    {
        public MilltinaNoBraBodyShape shape;
        [Range(0f, 100f)] public float breastsBigWeight;
        [Range(0f, 100f)] public float breastsCowWeight;
        [Range(0f, 100f)] public float nippleOnWeight;
        public Vector3 restLocalPositionOffsetL;
        public Vector3 restLocalEulerOffsetL;
        public Vector3 restLocalScale;
        public float colliderScale;
        public float limitAngle;
        public float collisionRadius;
        public float interBreastRadius;
        public float springLength;

        public static BodyShapeRigTuning CreateDefault(MilltinaNoBraBodyShape shape)
        {
            // Option Y: Uses (Wear bra)Breasts_Big & (Wear bra)Breasts_Cow BlendShapes while hiding bra mesh
            // and running No_bra soft physics across 3 official body sizes:
            //   - NoBra_Big100_Cow0          (14.58 cm)
            //   - NoBra_Big100_Cow100        (16.06 cm)
            //   - NoBra_Big100_Cow100_PlusXL (19.75 cm, Candidate 2 + Droop B: Scale 1.40/1.20/1.40, PosX 4mm, DownY 8mm, Yaw 12.5deg, Pitch 14.5deg, zero T-pose overlap)
            switch (shape)
            {
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow100:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 100f,
                        breastsCowWeight = 100f,
                        nippleOnWeight = 100f,
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = Vector3.zero,
                        restLocalScale = Vector3.one,
                        colliderScale = 0.86f,
                        limitAngle = 35f,
                        collisionRadius = 0.068f,
                        interBreastRadius = 0.054f,
                        springLength = 0.165f
                    };
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow0:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 100f,
                        breastsCowWeight = 0f,
                        nippleOnWeight = 100f,
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = Vector3.zero,
                        restLocalScale = Vector3.one,
                        colliderScale = 0.78f,
                        limitAngle = 35f,
                        collisionRadius = 0.060f,
                        interBreastRadius = 0.048f,
                        springLength = 0.151f
                    };
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL:
                default:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 100f,
                        breastsCowWeight = 100f,
                        nippleOnWeight = 100f,
                        // Baked directly onto Breast_L/R rest transform in Prefab Variant (zero runtime double-apply):
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = Vector3.zero,
                        restLocalScale = new Vector3(1.40f, 1.20f, 1.40f),
                        colliderScale = 0.86f,
                        limitAngle = 32f,
                        collisionRadius = 0.082f,
                        interBreastRadius = 0.066f,
                        springLength = 0.198f
                    };
            }
        }
    }

    /// <summary>
    /// Reusable ScriptableObject storing the soft-body physics parameters based on
    /// marshmallow_PB "007 tayuntayun_soft" + VR interaction tuning.
    /// </summary>
    [CreateAssetMenu(menuName = "VRGame/SoftBody/Breast Physics Preset", fileName = "SoftBodyPreset_TayunTayunSoft")]
    public class SoftBodyBreastPreset : ScriptableObject
    {
        [Header("Primary VRMSpringBone (marshmallow_PB 007 tayuntayun_soft)")]
        [Range(0.05f, 4.0f)] public float springStiffness = 0.50f;
        [Range(0.02f, 0.95f)] public float springDrag = 0.12f;
        [Range(0.0f, 2.0f)] public float springGravityPower = 0.0f;

        [Header("2-Stage SoftBody Oscillator (007 tayuntayun_soft exact match)")]
        public bool enableInertiaLayer = true;
        [Tooltip("VRChat PhysBone Immobile (007 tayuntayun_soft = 0.60): fraction of root motion carried with chest so tip never freezes in air.")]
        [Range(0f, 0.95f)] public float immobile = 0.60f;
        [Tooltip("Stage 1 primary natural bounce frequency (rad/s, ~2.3 Hz).")]
        [Range(4f, 30f)] public float primaryFrequency = 14.5f;
        [Tooltip("Stage 1 damping ratio (low = long tayuntayun ring, 007 momentum=1.0).")]
        [Range(0.04f, 0.8f)] public float primaryDamping = 0.11f;
        [Tooltip("Stage 2 inertia frequency (rad/s, ~1.9 Hz, 007 inertia momentum=0.9).")]
        [Range(4f, 30f)] public float inertiaFrequency = 12.0f;
        [Tooltip("Stage 2 damping ratio.")]
        [Range(0.04f, 0.8f)] public float inertiaDamping = 0.13f;
        [Range(0f, 1.5f)] public float inertiaBlend = 0.55f;
        [Range(0.2f, 2.5f)] public float primarySwingGain = 1.0f;
        [Range(0f, 0.04f)] public float bodyAccelImpulseGain = 0.018f;
        public bool enableTipSecondaryFlex = false;
        [Range(0f, 2f)] public float tipFlexGain = 0.0f;
        [Range(0f, 25f)] public float maxTipFlexAngleDeg = 0f;
        public bool enableParallelTranslation = true;
        [Tooltip("007 tayuntayun_soft: _parallelBone_strengthX = 0.5")]
        [Range(0f, 1f)] public float parallelStrengthX = 0.50f;
        [Tooltip("007 tayuntayun_soft: _parallelBone_strengthY = 0.3")]
        [Range(0f, 1f)] public float parallelStrengthY = 0.30f;
        [Range(0f, 0.06f)] public float maxTranslationMeters = 0.028f;

        [Header("Posture-Aware Gravity (Supine Outward Flow & Flatten — MPB_L_Scale matched)")]
        [Range(0f, 35f)] public float gravityMaxPitchDeg = 22f;
        [Range(0f, 30f)] public float gravityMaxYawDeg = 24f;
        [Range(0f, 0.05f)] public float gravityMaxTranslationMeters = 0.032f;
        [Range(0f, 1f)] public float gravityFalloff = 1.0f;
        [Tooltip("Supine outward yaw rotation (deg) — pure arc rotation keeps mid-to-tip curve glass-smooth!")]
        [Range(0f, 32f)] public float supineOutwardYawDeg = 24f;
        [Tooltip("Supine backward flattening sink (-Z meters).")]
        [Range(0f, 0.05f)] public float supineBackwardSinkMeters = 0.024f;
        [Tooltip("Supine outward lateral root slide (kept gentle so root-to-mid-to-tip forms one smooth arc without shear).")]
        [Range(0f, 0.045f)] public float supineOutwardSlideMeters = 0.008f;
        [Tooltip("Supine axial flatten ratio (0.05 = 0.95x, near-isotropic to eliminate mid-to-tip curve distortion).")]
        [Range(0f, 0.35f)] public float supineAxialFlatten = 0.05f;
        [Tooltip("Supine radial widen ratio (0.05 = 1.05x, near-isotropic smooth dome).")]
        [Range(0f, 0.35f)] public float supineRadialSpread = 0.05f;

        [Header("Posture-Aware Gravity (Prone / Face-Down Inward Gather — marshmallow_PB Target_Sag matched+)")]
        [Tooltip("Face-down inward yaw rotation (deg) toward midline (original MPB default=10deg; higher gathers breasts tighter when facing down).")]
        [Range(0f, 30f)] public float proneInwardYawDeg = 16.5f;
        [Tooltip("Gentle face-down inward root slide toward midline (meters, kept conservative so CrossVerts=0 and skin strain <= 1.35x).")]
        [Range(0f, 0.020f)] public float proneInwardSlideMeters = 0.0015f;
        [Tooltip("Gentle face-down lateral narrowing matching MPB_L_Scale.anim (0.08 = 0.92x X width for lush teardrop cleavage).")]
        [Range(0f, 0.18f)] public float proneLateralNarrow = 0.08f;
        [Tooltip("Inter-breast minSeparation multiplier when fully face-down so breasts kiss cleanly (~0..2mm) without crossing midline.")]
        [Range(0.65f, 1.0f)] public float proneMinSepScale = 0.875f;

        [Header("Squish & Volume-Preserving Scale")]
        public bool enableVolumeSquish = true;
        [Range(0f, 0.4f)] public float maxStretchScale = 0.14f;
        [Range(0f, 0.45f)] public float maxSquishScale = 0.14f;
        [Range(0f, 1f)] public float volumePreserveRatio = 0.22f;

        [Header("Contact Interaction Modes (Full vs Subtle & Buffer_Limit)")]
        [Range(0f, 2f)] public float fullContactDisplacementGain = 0.65f;
        [Range(0f, 2f)] public float fullContactSquishGain = 0.85f;
        [Range(0f, 1f)] public float subtleContactDisplacementGain = 0.25f;
        [Range(0f, 1f)] public float subtleContactSquishGain = 0.25f;
        [Tooltip("marshmallow_PB Buffer_Limit: max backward (-Z) push into ribcage during hand contact to prevent upper-slope folding.")]
        [Range(0.004f, 0.04f)] public float maxContactBackwardMeters = 0.014f;
        [Tooltip("Max lateral/vertical (X/Y) slide during hand contact.")]
        [Range(0.005f, 0.05f)] public float maxContactLateralMeters = 0.022f;

        [Header("Self-Limb Anti-Penetration (marshmallow_PB 053 UpperArm/LowerArm/Hand/UpperLeg)")]
        public bool enableSelfLimbCollision = true;
        [Range(0f, 2f)] public float selfLimbPushGain = 0.88f;
        [Range(0f, 1f)] public float selfLimbRootShare = 0.32f;
        [Range(0f, 45f)] public float selfLimbMaxAngleDeg = 22f;
        [Range(0f, 1.5f)] public float selfLimbSquishGain = 0.90f;
        [Range(0f, 0.40f)] public float maxSelfLimbSquishScale = 0.16f;
        [Range(0.005f, 0.045f)] public float maxSelfLimbBackwardMeters = 0.018f;
        [Range(0.005f, 0.050f)] public float maxSelfLimbLateralMeters = 0.018f;
        [Range(4f, 40f)] public float selfLimbFollowSpeed = 20f;

        [Header("Grab Interaction (When Enabled)")]
        [Range(0.05f, 0.35f)] public float grabReachMeters = 0.14f;
        [Range(0.01f, 0.12f)] public float maxGrabPullMeters = 0.055f;
        [Range(0f, 45f)] public float maxGrabPullAngleDeg = 28f;
        [Range(1f, 30f)] public float grabFollowSpeed = 14f;

        [Header("Anti-Clipping & Stability")]
        [Range(10f, 60f)] public float defaultLimitAngleDeg = 35f;
        public bool enableFloorCollision = true;
        public float floorY = 0.0f;
        public float floorMargin = 0.02f;
        public float interBreastPushStrength = 0.65f;
        public float teleportResetDistance = 0.45f;
        public float maxDeltaTime = 1f / 30f;

        public void ResetToTayunTayunSoftDefaults()
        {
            ApplyMarshmallowPreset(MarshmallowTexturePreset.TayunTayunSoft);
        }

        /// <summary>
        /// Applies quantitative parameter mappings for all 9 marshmallow_PB texture presets
        /// extracted from custompb.unitypackage (001 nameraka_soft .. 009 tayuntayun_hard).
        /// </summary>
        public void ApplyMarshmallowPreset(MarshmallowTexturePreset kind)
        {
            // Common Milltina 052/053 structural baseline (proxy SpringBone handles limb collision cleanly with 0 rest drift)
            springStiffness = 1.20f;
            springDrag = 0.35f;
            springGravityPower = 0.0f;

            enableInertiaLayer = true;
            enableTipSecondaryFlex = false;
            tipFlexGain = 0.0f;
            maxTipFlexAngleDeg = 0f;
            enableParallelTranslation = true;
            parallelStrengthX = 0.50f;
            parallelStrengthY = 0.30f;
            maxTranslationMeters = 0.028f;

            gravityMaxPitchDeg = 22f;
            gravityMaxYawDeg = 26f;
            gravityMaxTranslationMeters = 0.026f;
            gravityFalloff = 1.0f;
            supineOutwardYawDeg = 24f;
            supineBackwardSinkMeters = 0.024f;
            supineOutwardSlideMeters = 0.008f;
            supineAxialFlatten = 0.05f;
            supineRadialSpread = 0.05f;
            proneInwardYawDeg = 16.5f;
            proneInwardSlideMeters = 0.0015f;
            proneLateralNarrow = 0.08f;
            proneMinSepScale = 0.875f;

            enableVolumeSquish = true;
            maxSquishScale = 0.14f;
            volumePreserveRatio = 0.22f;

            fullContactDisplacementGain = 0.65f;
            fullContactSquishGain = 0.85f;
            subtleContactDisplacementGain = 0.25f;
            subtleContactSquishGain = 0.25f;
            maxContactBackwardMeters = 0.014f;
            maxContactLateralMeters = 0.022f;

            enableSelfLimbCollision = true;
            selfLimbPushGain = 0.88f;
            selfLimbRootShare = 0.32f;
            selfLimbMaxAngleDeg = 22f;
            selfLimbSquishGain = 0.90f;
            maxSelfLimbSquishScale = 0.16f;
            maxSelfLimbBackwardMeters = 0.018f;
            maxSelfLimbLateralMeters = 0.018f;
            selfLimbFollowSpeed = 20f;

            grabReachMeters = 0.16f;
            maxGrabPullMeters = 0.048f;
            maxGrabPullAngleDeg = 28f;
            grabFollowSpeed = 14f;

            defaultLimitAngleDeg = 35f;
            enableFloorCollision = true;
            floorY = 0.0f;
            floorMargin = 0.02f;
            interBreastPushStrength = 0.65f;
            teleportResetDistance = 0.45f;
            maxDeltaTime = 1f / 30f;

            switch (kind)
            {
                case MarshmallowTexturePreset.NamerakaSoft:
                    // 001: Real VRCPhysBone 28cm jump -> maxAbsY=6.72cm, zeroCrossings=0 (silky exponential decay)
                    immobile = 0.50f;
                    primaryFrequency = 13.0f;
                    primaryDamping = 0.85f;
                    inertiaFrequency = 11.0f;
                    inertiaDamping = 0.88f;
                    inertiaBlend = 0.45f;
                    primarySwingGain = 0.90f;
                    bodyAccelImpulseGain = 0.0095f;
                    maxStretchScale = 0.18f;
                    break;
                case MarshmallowTexturePreset.NamerakaNormal:
                    // 002: Smooth with slight gentle rebound
                    immobile = 0.50f;
                    primaryFrequency = 15.5f;
                    primaryDamping = 0.52f;
                    inertiaFrequency = 13.0f;
                    inertiaDamping = 0.56f;
                    inertiaBlend = 0.48f;
                    primarySwingGain = 0.86f;
                    bodyAccelImpulseGain = 0.0085f;
                    maxStretchScale = 0.18f;
                    break;
                case MarshmallowTexturePreset.NamerakaHard:
                    // 003: Firm & controlled smooth settle
                    immobile = 0.50f;
                    primaryFrequency = 21.0f;
                    primaryDamping = 0.58f;
                    inertiaFrequency = 17.5f;
                    inertiaDamping = 0.62f;
                    inertiaBlend = 0.40f;
                    primarySwingGain = 0.68f;
                    bodyAccelImpulseGain = 0.0070f;
                    maxStretchScale = 0.13f;
                    break;
                case MarshmallowTexturePreset.PurupuruSoft:
                    // 004: Real VRCPhysBone 28cm jump -> maxAbsY=7.50cm, zeroCrossings=1-2 (fast snappy quiver)
                    immobile = 0.25f;
                    primaryFrequency = 23.0f;
                    primaryDamping = 0.26f;
                    inertiaFrequency = 19.5f;
                    inertiaDamping = 0.28f;
                    inertiaBlend = 0.50f;
                    primarySwingGain = 0.92f;
                    bodyAccelImpulseGain = 0.0046f;
                    maxStretchScale = 0.20f;
                    break;
                case MarshmallowTexturePreset.PurupuruNormal:
                    // 005: Medium fast quiver
                    immobile = 0.50f;
                    primaryFrequency = 23.0f;
                    primaryDamping = 0.29f;
                    inertiaFrequency = 19.5f;
                    inertiaDamping = 0.31f;
                    inertiaBlend = 0.48f;
                    primarySwingGain = 0.86f;
                    bodyAccelImpulseGain = 0.0052f;
                    maxStretchScale = 0.18f;
                    break;
                case MarshmallowTexturePreset.PurupuruHard:
                    // 006: Subtle firm fast quiver
                    immobile = 0.75f;
                    primaryFrequency = 24.0f;
                    primaryDamping = 0.32f;
                    inertiaFrequency = 20.0f;
                    inertiaDamping = 0.34f;
                    inertiaBlend = 0.45f;
                    primarySwingGain = 0.76f;
                    bodyAccelImpulseGain = 0.0062f;
                    maxStretchScale = 0.15f;
                    break;
                case MarshmallowTexturePreset.TayunTayunNormal:
                    // 008: Real VRCPhysBone 28cm jump -> ~6.93cm, 4 crossings
                    immobile = 0.75f;
                    primaryFrequency = 16.8f;
                    primaryDamping = 0.23f;
                    inertiaFrequency = 14.2f;
                    inertiaDamping = 0.25f;
                    inertiaBlend = 0.50f;
                    primarySwingGain = 0.95f;
                    bodyAccelImpulseGain = 0.0092f;
                    maxStretchScale = 0.21f;
                    break;
                case MarshmallowTexturePreset.TayunTayunHard:
                    // 009: Real VRCPhysBone 28cm jump -> maxAbsY=2.88cm, zeroCrossings=4 (~1/3 of 007)
                    immobile = 0.90f;
                    primaryFrequency = 18.0f;
                    primaryDamping = 0.24f;
                    inertiaFrequency = 15.2f;
                    inertiaDamping = 0.26f;
                    inertiaBlend = 0.48f;
                    primarySwingGain = 0.88f;
                    bodyAccelImpulseGain = 0.0096f;
                    maxStretchScale = 0.17f;
                    break;
                case MarshmallowTexturePreset.TayunTayunSoft:
                default:
                    // 007: Precision-calibrated directly against REAL VRCPhysBone marshmallow_PB 007 measurements:
                    //   28cm jump landing -> maxAbsY = 8.63cm, zeroCrossings = 4
                    //   Waveform: f10:+7.5 -> f13:-3.8 -> f16:-3.1 -> f20:+1.4 -> f30:-0.7 -> f35:0.0
                    immobile = 0.60f;
                    primaryFrequency = 16.5f;
                    primaryDamping = 0.25f;
                    inertiaFrequency = 14.2f;
                    inertiaDamping = 0.27f;
                    inertiaBlend = 0.45f;
                    primarySwingGain = 1.00f;
                    bodyAccelImpulseGain = 0.0049f;
                    maxStretchScale = 0.14f;
                    break;
            }
        }
    }
}
