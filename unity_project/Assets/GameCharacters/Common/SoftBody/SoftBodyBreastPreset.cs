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
            // Matched quantitatively to marshmallow_PB_ver2 + 007 tayuntayun_soft.asset + Milltina 052/053 presets:
            // Pull=0.04, Momentum=1.0, Stiffness=0.05, Immobile=0.60, Gravity=0.25, GravityFalloff=1.0,
            // Inertia(Pull=0.04, Momentum=0.9, Immobile=0.5), ParallelX=0.5, ParallelY=0.3, Limit=35 deg, Radius=0.03
            springStiffness = 0.50f;
            springDrag = 0.12f;
            springGravityPower = 0.0f;

            enableInertiaLayer = true;
            immobile = 0.60f;
            primaryFrequency = 14.5f;
            primaryDamping = 0.11f;
            inertiaFrequency = 12.0f;
            inertiaDamping = 0.13f;
            inertiaBlend = 0.55f;
            primarySwingGain = 1.0f;
            bodyAccelImpulseGain = 0.018f;
            enableTipSecondaryFlex = false; // Breast_L.001 weights upper-chest collarbone (max_w=0.237); marshmallow_PB drives Breast_L/R only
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
            maxStretchScale = 0.25f;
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
        }
    }
}
