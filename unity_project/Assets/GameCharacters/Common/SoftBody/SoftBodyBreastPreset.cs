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
        [Header("Primary VRMSpringBone (tayuntayun_soft base)")]
        [Range(0.05f, 4.0f)] public float springStiffness = 0.36f;
        [Range(0.02f, 0.95f)] public float springDrag = 0.055f;
        [Range(0.0f, 2.0f)] public float springGravityPower = 0.08f;

        [Header("2nd-Stage Inertia, Tip Flex & Parallel Translation")]
        public bool enableInertiaLayer = true;
        [Range(0.5f, 2.5f)] public float primarySwingGain = 1.05f;
        [Range(1f, 30f)] public float inertiaFrequency = 11.0f;
        [Range(0.05f, 1.5f)] public float inertiaDamping = 0.15f;
        [Range(0f, 1.5f)] public float inertiaBlend = 0.55f;
        [Range(0f, 0.04f)] public float bodyAccelImpulseGain = 0.006f;
        public bool enableTipSecondaryFlex = true;
        [Range(0f, 2f)] public float tipFlexGain = 0.48f;
        [Range(0f, 25f)] public float maxTipFlexAngleDeg = 14f;
        public bool enableParallelTranslation = true;
        [Range(0f, 1f)] public float parallelStrengthX = 0.55f;
        [Range(0f, 1f)] public float parallelStrengthY = 0.50f;
        [Range(0f, 0.06f)] public float maxTranslationMeters = 0.030f;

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
            springStiffness = 0.36f;
            springDrag = 0.055f;
            springGravityPower = 0.08f;

            enableInertiaLayer = true;
            primarySwingGain = 1.05f;
            inertiaFrequency = 11.0f;
            inertiaDamping = 0.15f;
            inertiaBlend = 0.55f;
            bodyAccelImpulseGain = 0.006f;
            enableTipSecondaryFlex = true;
            tipFlexGain = 0.48f;
            maxTipFlexAngleDeg = 14f;
            enableParallelTranslation = true;
            parallelStrengthX = 0.55f;
            parallelStrengthY = 0.50f;
            maxTranslationMeters = 0.030f;

            gravityMaxPitchDeg = 22f;
            gravityMaxYawDeg = 16f;
            gravityMaxTranslationMeters = 0.024f;
            gravityFalloff = 0.90f;

            enableVolumeSquish = true;
            maxStretchScale = 0.22f;
            maxSquishScale = 0.30f;
            volumePreserveRatio = 0.56f;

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
