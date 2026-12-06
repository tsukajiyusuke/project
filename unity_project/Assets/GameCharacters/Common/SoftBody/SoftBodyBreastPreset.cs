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
            // Derived from marshmallow_PB Milltina No_bra presets (052 Big / 053 Cow)
            // Limit angle = 35 deg, collision radius = 0.06, inter-breast collider radius = 0.05
            switch (shape)
            {
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow100:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 100f,
                        breastsCowWeight = 100f,
                        restLocalPositionOffsetL = new Vector3(-0.004f, -0.012f, 0.004f),
                        restLocalEulerOffsetL = new Vector3(3f, -15f, 0f),
                        colliderScale = 0.86f,
                        limitAngle = 35f,
                        collisionRadius = 0.068f,
                        interBreastRadius = 0.056f,
                        springLength = 0.165f
                    };
                case MilltinaNoBraBodyShape.NoBra_Big100_Cow0:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 100f,
                        breastsCowWeight = 0f,
                        restLocalPositionOffsetL = Vector3.zero,
                        restLocalEulerOffsetL = new Vector3(3f, -15f, 0f),
                        colliderScale = 0.75f,
                        limitAngle = 35f,
                        collisionRadius = 0.060f,
                        interBreastRadius = 0.050f,
                        springLength = 0.151f
                    };
                case MilltinaNoBraBodyShape.NoBra_Big0_Cow100:
                default:
                    return new BodyShapeRigTuning
                    {
                        shape = shape,
                        breastsBigWeight = 0f,
                        breastsCowWeight = 100f,
                        restLocalPositionOffsetL = new Vector3(-0.005f, -0.010f, 0.002f),
                        restLocalEulerOffsetL = new Vector3(3f, -15f, 0f),
                        colliderScale = 0.80f,
                        limitAngle = 35f,
                        collisionRadius = 0.064f,
                        interBreastRadius = 0.052f,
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
        [Range(0.05f, 4.0f)] public float springStiffness = 0.65f;
        [Range(0.02f, 0.95f)] public float springDrag = 0.14f;
        [Range(0.0f, 2.0f)] public float springGravityPower = 0.25f;

        [Header("2nd-Stage Inertia & Parallel Translation")]
        public bool enableInertiaLayer = true;
        [Range(1f, 30f)] public float inertiaFrequency = 8.5f;
        [Range(0.05f, 1.5f)] public float inertiaDamping = 0.28f;
        [Range(0f, 1f)] public float inertiaBlend = 0.45f;
        public bool enableParallelTranslation = true;
        [Range(0f, 1f)] public float parallelStrengthX = 0.50f;
        [Range(0f, 1f)] public float parallelStrengthY = 0.30f;
        [Range(0f, 0.05f)] public float maxTranslationMeters = 0.024f;

        [Header("Posture-Aware Gravity (Required)")]
        [Range(0f, 30f)] public float gravityMaxPitchDeg = 16f;
        [Range(0f, 25f)] public float gravityMaxYawDeg = 12f;
        [Range(0f, 0.04f)] public float gravityMaxTranslationMeters = 0.018f;
        [Range(0f, 1f)] public float gravityFalloff = 0.85f;

        [Header("Squish & Volume-Preserving Scale")]
        public bool enableVolumeSquish = true;
        [Range(0f, 0.4f)] public float maxStretchScale = 0.18f;
        [Range(0f, 0.45f)] public float maxSquishScale = 0.28f;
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
            springStiffness = 0.65f;
            springDrag = 0.14f;
            springGravityPower = 0.25f;

            enableInertiaLayer = true;
            inertiaFrequency = 8.5f;
            inertiaDamping = 0.28f;
            inertiaBlend = 0.45f;
            enableParallelTranslation = true;
            parallelStrengthX = 0.50f;
            parallelStrengthY = 0.30f;
            maxTranslationMeters = 0.024f;

            gravityMaxPitchDeg = 16f;
            gravityMaxYawDeg = 12f;
            gravityMaxTranslationMeters = 0.018f;
            gravityFalloff = 0.85f;

            enableVolumeSquish = true;
            maxStretchScale = 0.18f;
            maxSquishScale = 0.28f;
            volumePreserveRatio = 0.55f;

            fullContactDisplacementGain = 1.0f;
            fullContactSquishGain = 1.0f;
            subtleContactDisplacementGain = 0.28f;
            subtleContactSquishGain = 0.25f;

            grabReachMeters = 0.14f;
            maxGrabPullMeters = 0.055f;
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
