using System;
using UnityEngine;
using VRGame.Lipsync;

namespace VRGame.UI
{
    /// <summary>
    /// Data-driven catalog for the Workflow D World Space Settings UI (Tab 1: シーン・モーション).
    /// Defines the fixed 5-scene partition, allowed MotionIndex entries per scene (21 states total),
    /// ExpressionSceneMode linkage, and BPM -> Animator MotionSpeed mapping.
    /// </summary>
    [CreateAssetMenu(
        fileName = "SettingsUiSceneCatalog",
        menuName = "VRGame/UI/Settings UI Scene Catalog",
        order = 10)]
    public class SettingsUiSceneCatalog : ScriptableObject
    {
        [Serializable]
        public struct MotionEntry
        {
            [Tooltip("Animator integer parameter MotionIndex value for this slot.")]
            public int motionIndex;

            [Tooltip("Display label shown on the motion button (e.g., モーション 1).")]
            public string displayName;

            [Tooltip("Optional clip-specific reference BPM for MotionSpeed = 1.0. If <= 0, uses catalog referenceBpmForSpeed1x.")]
            public float baseBpmOverride;

            [Tooltip("Auto-populated Animator state name for direct zero-flicker Play() jumps.")]
            public string animatorStateName;

            [Tooltip("Auto-populated unscaled AnimationClip duration (seconds) for exact cycle-phase calculation.")]
            public float clipDurationSec;
        }

        [Serializable]
        public class SceneEntry
        {
            [Tooltip("Stable internal identifier (e.g., Scene_Kneel, Scene_Lap).")]
            public string sceneId;

            [Tooltip("Display label shown on the scene selector button.")]
            public string displayName;

            [Tooltip("Animator integer parameter PostureMode (0=Kneel, 1=Lap/Seiza, 2=AllFours, 3=Supine).")]
            public int postureMode;

            [Tooltip("Facial expression / uLipSync voice mode linked to this scene.")]
            public ExpressionSceneMode expressionSceneMode = ExpressionSceneMode.Normal;

            [Tooltip("Allowed motions in this scene, rendered dynamically in the 2-column motion grid.")]
            public MotionEntry[] motions = Array.Empty<MotionEntry>();
        }

        [Header("BPM Speed Gauge Settings")]
        [Min(0f)] public float minBpm = 0f;
        [Min(1f)] public float maxBpm = 140f;
        [Min(0f)] public float defaultBpm = 70f;
        [Tooltip("Fallback BPM value that maps to Animator MotionSpeed = 1.0 when a motion has no baseBpmOverride.")]
        [Min(1f)] public float referenceBpmForSpeed1x = 120f;
        [Min(0.5f)] public float snapStepBpm = 1f;
        [Min(1f)] public float scrollStepBpm = 5f;

        [Header("5-Scene Partition (21 Total States)")]
        public SceneEntry[] scenes = Array.Empty<SceneEntry>();

        /// <summary>
        /// Computes Animator MotionSpeed multiplier from the user-selected BPM on the gauge.
        /// </summary>
        public float ComputeMotionSpeed(float bpm, int sceneIndex, int motionSlotIndex)
        {
            float clampedBpm = Mathf.Clamp(bpm, minBpm, maxBpm);
            float refBpm = Mathf.Max(1f, referenceBpmForSpeed1x);

            if (scenes != null && sceneIndex >= 0 && sceneIndex < scenes.Length)
            {
                SceneEntry scene = scenes[sceneIndex];
                if (scene != null && scene.motions != null &&
                    motionSlotIndex >= 0 && motionSlotIndex < scene.motions.Length)
                {
                    float clipRef = scene.motions[motionSlotIndex].baseBpmOverride;
                    if (clipRef > 0.01f)
                        refBpm = clipRef;
                }
            }

            return Mathf.Max(0f, clampedBpm / refBpm);
        }

        /// <summary>
        /// Counts the total number of configured motion states across all scenes.
        /// </summary>
        public int GetTotalMotionCount()
        {
            if (scenes == null) return 0;
            int total = 0;
            for (int i = 0; i < scenes.Length; i++)
            {
                if (scenes[i] != null && scenes[i].motions != null)
                    total += scenes[i].motions.Length;
            }
            return total;
        }

        /// <summary>
        /// Populates the canonical 5-scene / 21-state configuration matching CharacterMotionController.controller.
        /// Each motion stores its exact measured native stroke cadence (baseBpmOverride = cyclesInClip * 60 / clipDurationSec)
        /// so the user's selected BPM on the gauge equals exact real strokes per minute across all 21 motions!
        /// </summary>
        public void PopulateDefaultFiveScenes()
        {
            minBpm = 0f;
            maxBpm = 140f;
            defaultBpm = 70f;
            referenceBpmForSpeed1x = 120f;
            snapStepBpm = 1f;
            scrollStepBpm = 5f;

            scenes = new[]
            {
                new SceneEntry
                {
                    sceneId = "Scene_Kneel",
                    displayName = "膝立ち",
                    postureMode = 0,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    // Exact measured cycles/duration: 001(2/4.00s=30), 002(2/2.00s=60), 003(2/1.00s=120), 004(4/1.00s=240), 005(2/1.30s=92.3), 006(2/1.333s=90)
                    motions = BuildMotionList(0, new[] { 30.0f, 60.0f, 120.0f, 240.0f, 92.31f, 90.0f })
                },
                new SceneEntry
                {
                    sceneId = "Scene_Kneel_NSeries",
                    displayName = "膝立ち B",
                    postureMode = 0,
                    expressionSceneMode = ExpressionSceneMode.NSeries,
                    // Exact measured cycles/duration: 007(2/1.667s=72), 008(2/1.667s=72)
                    motions = BuildMotionList(6, new[] { 72.0f, 72.0f })
                },
                new SceneEntry
                {
                    sceneId = "Scene_Lap",
                    displayName = "膝上",
                    postureMode = 1,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    // Exact measured cycles/duration: 001(30), 002(60), 003(120), 004(240), 005(2/1.533s=78.26), 006(4/1.333s=180), 007(2/1.333s=90), 008(3/3.967s=45.38)
                    motions = BuildMotionList(0, new[] { 30.0f, 60.0f, 120.0f, 240.0f, 78.26f, 180.0f, 90.0f, 45.38f })
                },
                new SceneEntry
                {
                    sceneId = "Scene_AllFours",
                    displayName = "四つん這い",
                    postureMode = 2,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    // Exact measured cycles/duration: 001(3/7.967s=22.59), 002(3/7.967s=22.59)
                    motions = BuildMotionList(0, new[] { 22.59f, 22.59f })
                },
                new SceneEntry
                {
                    sceneId = "Scene_Supine",
                    displayName = "仰向け",
                    postureMode = 3,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    // Exact measured cycles/duration: 001(2/1.533s=78.26), 002(2/1.00s=120), 003(1/1.00s=60)
                    motions = BuildMotionList(0, new[] { 78.26f, 120.0f, 60.0f })
                }
            };
        }

        private static MotionEntry[] BuildMotionList(int startMotionIndex, float[] baseBpms)
        {
            var entries = new MotionEntry[baseBpms.Length];
            for (int i = 0; i < baseBpms.Length; i++)
            {
                entries[i] = new MotionEntry
                {
                    motionIndex = startMotionIndex + i,
                    displayName = $"モーション {i + 1}",
                    baseBpmOverride = baseBpms[i]
                };
            }
            return entries;
        }
    }
}
