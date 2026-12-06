using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    public enum MilltinaNoBraBodyShape
    {
        NoBra_Big100_Cow100 = 0,
        NoBra_Big100_Cow0 = 1,
        NoBra_Big0_Cow100 = 2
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
    public struct BodyShapeRigTuning
    {
        public MilltinaNoBraBodyShape shape;
        [Range(0f, 100f)] public float breastsBigWeight;
        [Range(0f, 100f)] public float breastsCowWeight;
        public Vector3 restLocalPositionOffsetL;
        public Vector3 restLocalEulerOffsetL;
        public float colliderScale;
        public float limitAngle;
        public float collisionRadius;
        public float interBreastRadius;
        public float springLength;

        public static BodyShapeRigTuning CreateDefault(MilltinaNoBraBodyShape shape)
        {
            // Option Y: Uses (Wear bra)Breasts_Big & (Wear bra)Breasts_Cow BlendShapes for 3 distinct sizes
            // (16.06cm / 14.58cm / 15.42cm) while keeping bra hidden and using No_bra soft physics.
            switch (shape)
            {
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow100:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 100f,
                        breastsCowWeight = 100f,
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = Vector3.zero,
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
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = Vector3.zero,
                        colliderScale = 0.78f,
                        limitAngle = 35f,
                        collisionRadius = 0.060f,
                        interBreastRadius = 0.048f,
                        springLength = 0.151f
                    };
                case MilltinaNoBraBodyShape.NoBra_Big0_Cow100:
                default:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 0f,
                        breastsCowWeight = 100f,
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = Vector3.zero,
                        colliderScale = 0.82f,
                        limitAngle = 35f,
                        collisionRadius = 0.064f,
                        interBreastRadius = 0.051f,
                        springLength = 0.158f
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

        [Header("Posture-Aware Gravity (Required)")]
        [Range(0f, 35f)] public float gravityMaxPitchDeg = 22f;
        [Range(0f, 30f)] public float gravityMaxYawDeg = 16f;
        [Range(0f, 0.05f)] public float gravityMaxTranslationMeters = 0.024f;
        [Range(0f, 1f)] public float gravityFalloff = 0.90f;

        [Header("Squish & Volume-Preserving Scale")]
        public bool enableVolumeSquish = true;
        [Range(0f, 0.4f)] public float maxStretchScale = 0.22f;
        [Range(0f, 0.45f)] public float maxSquishScale = 0.30f;
        [Range(0f, 1f)] public float volumePreserveRatio = 0.55f;

        [Header("Contact Interaction Modes (Full vs Subtle)")]
        [Range(0f, 2f)] public float fullContactDisplacementGain = 1.0f;
        [Range(0f, 2f)] public float fullContactSquishGain = 1.0f;
        [Range(0f, 1f)] public float subtleContactDisplacementGain = 0.28f;
        [Range(0f, 1f)] public float subtleContactSquishGain = 0.25f;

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
            // Common Milltina 052/053 structural baseline
            springStiffness = 0.50f;
            springDrag = 0.12f;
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
            gravityMaxYawDeg = 18f;
            gravityMaxTranslationMeters = 0.022f;
            gravityFalloff = 1.0f;

            enableVolumeSquish = true;
            maxSquishScale = 0.35f;
            volumePreserveRatio = 0.55f;

            fullContactDisplacementGain = 1.0f;
            fullContactSquishGain = 1.0f;
            subtleContactDisplacementGain = 0.28f;
            subtleContactSquishGain = 0.25f;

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
                    // 001: Pull=0.08, Mom=0.10, Stiff=0.15, Imm=0.50, Stretch=0.50 | Inertia(0.05, 0.10, 0.15)
                    immobile = 0.50f;
                    primaryFrequency = 13.5f;
                    primaryDamping = 0.55f;
                    inertiaFrequency = 11.0f;
                    inertiaDamping = 0.60f;
                    inertiaBlend = 0.45f;
                    primarySwingGain = 0.85f;
                    bodyAccelImpulseGain = 0.015f;
                    maxStretchScale = 0.18f;
                    break;
                case MarshmallowTexturePreset.NamerakaNormal:
                    // 002: Pull=0.08, Mom=0.50, Stiff=0.25, Imm=0.50, Stretch=0.50 | Inertia(0.05, 0.50, 0.25)
                    immobile = 0.50f;
                    primaryFrequency = 16.0f;
                    primaryDamping = 0.34f;
                    inertiaFrequency = 13.0f;
                    inertiaDamping = 0.38f;
                    inertiaBlend = 0.48f;
                    primarySwingGain = 0.82f;
                    bodyAccelImpulseGain = 0.014f;
                    maxStretchScale = 0.18f;
                    break;
                case MarshmallowTexturePreset.NamerakaHard:
                    // 003: Pull=0.15, Mom=0.50, Stiff=0.50, Imm=0.50, Stretch=0.50 | Inertia(0.05, 0.50, 0.50)
                    immobile = 0.50f;
                    primaryFrequency = 22.0f;
                    primaryDamping = 0.42f;
                    inertiaFrequency = 18.0f;
                    inertiaDamping = 0.46f;
                    inertiaBlend = 0.40f;
                    primarySwingGain = 0.60f;
                    bodyAccelImpulseGain = 0.011f;
                    maxStretchScale = 0.13f;
                    break;
                case MarshmallowTexturePreset.PurupuruSoft:
                    // 004: Pull=0.10, Mom=0.95, Stiff=0.05, Imm=0.25, Stretch=0.50 | Inertia(0.05, 0.95, 0.05)
                    immobile = 0.25f;
                    primaryFrequency = 23.0f;
                    primaryDamping = 0.09f;
                    inertiaFrequency = 19.0f;
                    inertiaDamping = 0.11f;
                    inertiaBlend = 0.55f;
                    primarySwingGain = 1.00f;
                    bodyAccelImpulseGain = 0.013f;
                    maxStretchScale = 0.20f;
                    break;
                case MarshmallowTexturePreset.PurupuruNormal:
                    // 005: Pull=0.10, Mom=0.95, Stiff=0.10, Imm=0.50, Stretch=0.50 | Inertia(0.05, 0.95, 0.10)
                    immobile = 0.50f;
                    primaryFrequency = 23.0f;
                    primaryDamping = 0.12f;
                    inertiaFrequency = 19.0f;
                    inertiaDamping = 0.14f;
                    inertiaBlend = 0.52f;
                    primarySwingGain = 0.92f;
                    bodyAccelImpulseGain = 0.014f;
                    maxStretchScale = 0.18f;
                    break;
                case MarshmallowTexturePreset.PurupuruHard:
                    // 006: Pull=0.10, Mom=0.95, Stiff=0.15, Imm=0.75, Stretch=0.50 | Inertia(0.05, 0.95, 0.15)
                    immobile = 0.75f;
                    primaryFrequency = 24.0f;
                    primaryDamping = 0.15f;
                    inertiaFrequency = 20.0f;
                    inertiaDamping = 0.17f;
                    inertiaBlend = 0.48f;
                    primarySwingGain = 0.78f;
                    bodyAccelImpulseGain = 0.014f;
                    maxStretchScale = 0.15f;
                    break;
                case MarshmallowTexturePreset.TayunTayunNormal:
                    // 008: Pull=0.05, Mom=1.00, Stiff=0.05, Imm=0.75, Stretch=0.60 | Inertia(0.05, 0.90, 0.05)
                    immobile = 0.75f;
                    primaryFrequency = 16.0f;
                    primaryDamping = 0.12f;
                    inertiaFrequency = 13.5f;
                    inertiaDamping = 0.14f;
                    inertiaBlend = 0.55f;
                    primarySwingGain = 0.94f;
                    bodyAccelImpulseGain = 0.018f;
                    maxStretchScale = 0.21f;
                    break;
                case MarshmallowTexturePreset.TayunTayunHard:
                    // 009: Pull=0.06, Mom=1.00, Stiff=0.05, Imm=0.90, Stretch=0.45 | Inertia(0.06, 0.90, 0.05)
                    immobile = 0.90f;
                    primaryFrequency = 17.5f;
                    primaryDamping = 0.14f;
                    inertiaFrequency = 14.8f;
                    inertiaDamping = 0.16f;
                    inertiaBlend = 0.50f;
                    primarySwingGain = 0.84f;
                    bodyAccelImpulseGain = 0.018f;
                    maxStretchScale = 0.17f;
                    break;
                case MarshmallowTexturePreset.TayunTayunSoft:
                default:
                    // 007: Pull=0.04, Mom=1.00, Stiff=0.05, Imm=0.60, Stretch=0.75 | Inertia(0.04, 0.90, 0.05)
                    immobile = 0.60f;
                    primaryFrequency = 14.5f;
                    primaryDamping = 0.11f;
                    inertiaFrequency = 12.0f;
                    inertiaDamping = 0.13f;
                    inertiaBlend = 0.55f;
                    primarySwingGain = 1.00f;
                    bodyAccelImpulseGain = 0.018f;
                    maxStretchScale = 0.25f;
                    break;
            }
        }
    }
}
