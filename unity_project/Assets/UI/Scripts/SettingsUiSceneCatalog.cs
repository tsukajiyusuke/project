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
        [Min(1f)] public float maxBpm = 240f;
        [Min(0f)] public float defaultBpm = 120f;
        [Tooltip("BPM value that maps to Animator MotionSpeed = 1.0 (default 120 BPM -> 1.0x, 240 BPM -> 2.0x, 0 BPM -> 0.0x).")]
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
        /// </summary>
        public void PopulateDefaultFiveScenes()
        {
            minBpm = 0f;
            maxBpm = 240f;
            defaultBpm = 120f;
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
                    motions = BuildMotionRange(0, 6)
                },
                new SceneEntry
                {
                    sceneId = "Scene_Kneel_NSeries",
                    displayName = "膝立ち B",
                    postureMode = 0,
                    expressionSceneMode = ExpressionSceneMode.NSeries,
                    motions = BuildMotionRange(6, 2)
                },
                new SceneEntry
                {
                    sceneId = "Scene_Lap",
                    displayName = "膝上",
                    postureMode = 1,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    motions = BuildMotionRange(0, 8)
                },
                new SceneEntry
                {
                    sceneId = "Scene_AllFours",
                    displayName = "四つん這い",
                    postureMode = 2,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    motions = BuildMotionRange(0, 2)
                },
                new SceneEntry
                {
                    sceneId = "Scene_Supine",
                    displayName = "仰向け",
                    postureMode = 3,
                    expressionSceneMode = ExpressionSceneMode.Normal,
                    motions = BuildMotionRange(0, 3)
                }
            };
        }

        private static MotionEntry[] BuildMotionRange(int startMotionIndex, int count)
        {
            var entries = new MotionEntry[count];
            for (int i = 0; i < count; i++)
            {
                entries[i] = new MotionEntry
                {
                    motionIndex = startMotionIndex + i,
                    displayName = $"モーション {i + 1}",
                    baseBpmOverride = 0f
                };
            }
            return entries;
        }
    }
}
