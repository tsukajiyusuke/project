using System;
using System.Collections.Generic;
using uLipSync;
using UnityEngine;

namespace VRGame.Lipsync
{
    /// <summary>
    /// Scene mode separating Normal voice scenes (Voices/) from N-series voice scenes (Voices_N/).
    /// </summary>
    public enum ExpressionSceneMode
    {
        Normal = 0,
        NSeries = 1,
    }

    /// <summary>
    /// All 14 voice categories (8 normal + 6 n_ series).
    /// </summary>
    public enum VoiceCategory
    {
        // Normal 8 categories (Voices/)
        Normal = 0,
        Change = 1,
        Changed = 2,
        Continue = 3,
        Outburst = 4,
        Climax = 5,
        Finish = 6,
        Idling = 7,

        // N-series 6 categories (Voices_N/)
        N_Normal = 10,
        N_Change = 11,
        N_Outburst = 12,
        N_Climax = 13,
        N_Finish = 14,
        N_Idling = 15,
    }

    public enum BlendShapeLayer
    {
        Eye = 0,
        Brow = 1,
        Mouth = 2,
        Effect = 3,
    }

    [Serializable]
    public class BlendShapeWeightTarget
    {
        public string blendShapeName = "";
        [Range(0f, 100f)]
        public float weight = 100f;
        public BlendShapeLayer layer = BlendShapeLayer.Eye;

        public BlendShapeWeightTarget() { }

        public BlendShapeWeightTarget(string name, float weightValue, BlendShapeLayer targetLayer)
        {
            blendShapeName = name;
            weight = weightValue;
            layer = targetLayer;
        }
    }

    [Serializable]
    public class FacialExpressionPreset
    {
        public string presetId = "";
        public string description = "";
        public bool enableRandomBlink = true;
        public string blinkBlendShapeName = "eye_close";
        [Range(0f, 100f)]
        public float blinkWeight = 100f;
        [Tooltip("Upward eyeball bone pitch in degrees (0 = neutral forward, 30 = rolled upward).")]
        public float eyePitchUpDeg = 0f;
        public List<BlendShapeWeightTarget> shapes = new List<BlendShapeWeightTarget>();
    }

    [Serializable]
    public class CategoryExpressionRule
    {
        public VoiceCategory category = VoiceCategory.Normal;
        [Tooltip("Full preset override while speaking when ExcitedFlag is OFF (empty = keep base/flag expression).")]
        public string speakingPresetId = "";
        [Tooltip("Additive overlay preset applied ONLY while speaking this category (even when ExcitedFlag is ON), e.g. n_climax kasumi + eye up.")]
        public string speakingOverlayPresetId = "";
        [Tooltip("Whether this category's speaking expression rule is active.")]
        public bool enabled = true;
    }

    [Serializable]
    public class VoiceClipEntry
    {
        public string clipId = "";
        public VoiceCategory category = VoiceCategory.Normal;
        public bool isNSeries = false;
        public AudioClip audioClip;
        public BakedData bakedData;
        public float durationSec = 0f;

        // Baked Japanese 5-vowel curves (weight range 0..100), evaluated at real-time audio clock
        // independently of body Animator.speed / MotionSpeed.
        public AnimationCurve curveA = new AnimationCurve();
        public AnimationCurve curveI = new AnimationCurve();
        public AnimationCurve curveU = new AnimationCurve();
        public AnimationCurve curveE = new AnimationCurve();
        public AnimationCurve curveO = new AnimationCurve();

        public void EvaluateVowels(float timeSec, out float a, out float i, out float u, out float e, out float o)
        {
            if (timeSec < 0f || (durationSec > 0f && timeSec > durationSec))
            {
                a = i = u = e = o = 0f;
                return;
            }

            a = curveA != null && curveA.length > 0 ? Mathf.Clamp(curveA.Evaluate(timeSec), 0f, 100f) : 0f;
            i = curveI != null && curveI.length > 0 ? Mathf.Clamp(curveI.Evaluate(timeSec), 0f, 100f) : 0f;
            u = curveU != null && curveU.length > 0 ? Mathf.Clamp(curveU.Evaluate(timeSec), 0f, 100f) : 0f;
            e = curveE != null && curveE.length > 0 ? Mathf.Clamp(curveE.Evaluate(timeSec), 0f, 100f) : 0f;
            o = curveO != null && curveO.length > 0 ? Mathf.Clamp(curveO.Evaluate(timeSec), 0f, 100f) : 0f;
        }
    }

    /// <summary>
    /// Reusable runtime voice + facial expression preset library.
    /// Stores all 35 baked voice clips (23 Normal + 12 N-series), per-scene vowel BlendShape
    /// mappings, and scene-specific facial expression / blink / eye-pitch presets.
    /// </summary>
    [CreateAssetMenu(fileName = "Milltina_VoiceExpressionLibrary", menuName = "VRGame/Character Voice Expression Library")]
    public class CharacterVoiceExpressionLibrary : ScriptableObject
    {
        // Normal scene presets
        public const string PresetDefaultIdle = "DefaultIdle";
        public const string PresetSpeakingNormal = "SpeakingNormal";
        public const string PresetExcitedFlag = "ExcitedFlag";

        // N-series scene presets
        public const string PresetNBase = "N_Base";
        public const string PresetNExcitedFlag = "N_ExcitedFlag";
        public const string PresetNClimaxOverlay = "N_ClimaxOverlay";

        [Header("Per-Scene 5-Vowel Lipsync BlendShapes (A, I, U, E, O)")]
        public string[] vowelBlendShapeNames = { "あ", "い", "う", "え", "お" };
        public string[] nSeriesVowelBlendShapeNames = { "mouth_a_1", "mouth_unwilling_1", "mouth_u_3", "mouth_e_1", "mouth_o_2" };

        [Header("Normal Scene Preset IDs")]
        public string defaultIdlePresetId = PresetDefaultIdle;
        public string excitedFlagPresetId = PresetExcitedFlag;

        [Header("N-Series Scene Preset IDs")]
        public string nBasePresetId = PresetNBase;
        public string nExcitedFlagPresetId = PresetNExcitedFlag;

        public List<FacialExpressionPreset> presets = new List<FacialExpressionPreset>();
        public List<CategoryExpressionRule> categoryRules = new List<CategoryExpressionRule>();
        public List<VoiceClipEntry> clips = new List<VoiceClipEntry>();

        public string[] GetVowelNamesForScene(ExpressionSceneMode mode)
        {
            if (mode == ExpressionSceneMode.NSeries && nSeriesVowelBlendShapeNames != null && nSeriesVowelBlendShapeNames.Length >= 5)
                return nSeriesVowelBlendShapeNames;
            return vowelBlendShapeNames;
        }

        public FacialExpressionPreset FindPreset(string presetId)
        {
            if (string.IsNullOrEmpty(presetId) || presets == null) return null;
            for (int i = 0; i < presets.Count; i++)
            {
                if (presets[i] != null && string.Equals(presets[i].presetId, presetId, StringComparison.OrdinalIgnoreCase))
                    return presets[i];
            }
            return null;
        }

        public CategoryExpressionRule FindCategoryRule(VoiceCategory category)
        {
            if (categoryRules == null) return null;
            for (int i = 0; i < categoryRules.Count; i++)
            {
                if (categoryRules[i] != null && categoryRules[i].category == category)
                    return categoryRules[i];
            }
            return null;
        }

        public VoiceClipEntry FindClip(string clipId)
        {
            if (string.IsNullOrEmpty(clipId) || clips == null) return null;
            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i] != null && string.Equals(clips[i].clipId, clipId, StringComparison.OrdinalIgnoreCase))
                    return clips[i];
            }
            return null;
        }

        public List<VoiceClipEntry> GetClipsByCategory(VoiceCategory category)
        {
            var result = new List<VoiceClipEntry>();
            if (clips == null) return result;
            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i] != null && clips[i].category == category)
                    result.Add(clips[i]);
            }
            result.Sort((a, b) => CompareClipIdsNumericOrder(a?.clipId, b?.clipId));
            return result;
        }

        /// <summary>
        /// Compares clip IDs by parsed trailing numeric suffix first (so _1, _2, ..., _10 sort naturally),
        /// falling back to ordinal string comparison.
        /// </summary>
        public static int CompareClipIdsNumericOrder(string a, string b)
        {
            a = a ?? string.Empty;
            b = b ?? string.Empty;
            bool hasNumA = TryExtractTrailingNumber(a, out string prefixA, out int numA);
            bool hasNumB = TryExtractTrailingNumber(b, out string prefixB, out int numB);
            if (hasNumA && hasNumB && string.Equals(prefixA, prefixB, StringComparison.OrdinalIgnoreCase))
            {
                int cmp = numA.CompareTo(numB);
                if (cmp != 0) return cmp;
            }
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryExtractTrailingNumber(string id, out string prefix, out int number)
        {
            prefix = id;
            number = 0;
            if (string.IsNullOrEmpty(id)) return false;

            int end = id.Length - 1;
            int start = end;
            while (start >= 0 && char.IsDigit(id[start]))
                start--;
            start++;
            if (start > end) return false;

            if (!int.TryParse(id.Substring(start), out number))
                return false;

            prefix = id.Substring(0, start);
            return true;
        }

        public static bool TryParseCategoryFromClipId(string clipId, out VoiceCategory category, out bool isNSeries)
        {
            category = VoiceCategory.Normal;
            isNSeries = false;
            if (string.IsNullOrEmpty(clipId)) return false;

            string lower = clipId.ToLowerInvariant();
            if (lower.StartsWith("n_normal_", StringComparison.Ordinal) || lower == "n_normal")
            {
                category = VoiceCategory.N_Normal;
                isNSeries = true;
                return true;
            }
            if (lower.StartsWith("n_change_", StringComparison.Ordinal) || lower == "n_change")
            {
                category = VoiceCategory.N_Change;
                isNSeries = true;
                return true;
            }
            if (lower.StartsWith("n_outburst_", StringComparison.Ordinal) || lower == "n_outburst")
            {
                category = VoiceCategory.N_Outburst;
                isNSeries = true;
                return true;
            }
            if (lower.StartsWith("n_climax_", StringComparison.Ordinal) || lower == "n_climax")
            {
                category = VoiceCategory.N_Climax;
                isNSeries = true;
                return true;
            }
            if (lower.StartsWith("n_finish_", StringComparison.Ordinal) || lower == "n_finish")
            {
                category = VoiceCategory.N_Finish;
                isNSeries = true;
                return true;
            }
            if (lower.StartsWith("n_idling_", StringComparison.Ordinal) || lower == "n_idling")
            {
                category = VoiceCategory.N_Idling;
                isNSeries = true;
                return true;
            }

            if (lower.StartsWith("changed_", StringComparison.Ordinal) || lower == "changed")
            {
                category = VoiceCategory.Changed;
                return true;
            }
            if (lower.StartsWith("change_", StringComparison.Ordinal) || lower == "change")
            {
                category = VoiceCategory.Change;
                return true;
            }
            if (lower.StartsWith("normal_", StringComparison.Ordinal) || lower == "normal")
            {
                category = VoiceCategory.Normal;
                return true;
            }
            if (lower.StartsWith("continue_", StringComparison.Ordinal) || lower == "continue")
            {
                category = VoiceCategory.Continue;
                return true;
            }
            if (lower.StartsWith("outburst_", StringComparison.Ordinal) || lower == "outburst")
            {
                category = VoiceCategory.Outburst;
                return true;
            }
            if (lower.StartsWith("climax_", StringComparison.Ordinal) || lower == "climax")
            {
                category = VoiceCategory.Climax;
                return true;
            }
            if (lower.StartsWith("finish_", StringComparison.Ordinal) || lower == "finish")
            {
                category = VoiceCategory.Finish;
                return true;
            }
            if (lower.StartsWith("idling_", StringComparison.Ordinal) || lower == "idling")
            {
                category = VoiceCategory.Idling;
                return true;
            }

            return false;
        }
    }
}
