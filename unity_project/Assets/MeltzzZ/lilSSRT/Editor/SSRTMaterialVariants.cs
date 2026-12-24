#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace lilToon
{
    internal static class SSRTMaterialVariants
    {
        public const int Low = 0;
        public const int Medium = 1;
        public const int High = 2;
        public const int VeryHigh = 3;
        public const int ScreenShot = 4;

        public const int EvaluationVertex = 1;
        public const int EvaluationPixel = 2;
        public const int EvaluationAdaptive = 3;

        public const int TessellationAuto = 0;
        public const int TessellationOff = 1;
        public const int TessellationX2 = 2;
        public const int TessellationX3 = 3;

        public const int AlgorithmRTAO = 0;
        public const int AlgorithmGTAO = 1;
        public const int AlgorithmPatch = 5; // Values 2 through 4 belonged to retired modes.

        // Version 3 introduced the quality presets. Version 4 replaced both AO
        // evaluators (horizon-based GTAO, ray-marched RTAO); the look of existing
        // materials is preserved by shader-side constants, so 3 -> 4 changes no
        // property values.
        private const float QualityPresetVersion = 3.0f;
        private const float CurrentVersion = 4.0f;
        private const string QualityProperty = "_LilSSRTAOQuality";
        private const string VertexTwoPhaseProperty = "_LilSSRTAOVertexTwoPhase";
        private const string TessellationProperty = "_LilSSRTAOVertexTessellation";
        private const string AlgorithmProperty = "_LilSSRTAOAlgorithm";
        private const string VersionProperty = "_LilSSRTAOVariantVersion";
        private const string DynamicSupportProperty = "_LilSSRTAODynSupport";

        // Marks the AO menu's build copies, whose keywords cover the menu's presets rather than their own values.
        private const string MenuTag = "LilSSRTAOMenu";

        // Keywords of the retired fixed variants (one variant per quality and evaluation mode), and the one that
        // used to switch to the shared variant, which is now the only one.
        private static readonly string[] RetiredFixedKeywords =
        {
            "LILSSRT_QUALITY_LOW", "LILSSRT_QUALITY_MEDIUM", "LILSSRT_QUALITY_VERY_HIGH", "LILSSRT_QUALITY_SCREENSHOT",
            "LILSSRT_AO_ADAPTIVE", "LILSSRT_PATCH_AO", "LILSSRT_QUAD_SHARE", "LILSSRT_VERTEX_TWO_PHASE", "LILSSRT_DYNAMIC"
        };

        // Tables of the pre-version-3 heuristic evaluators. Only used to map old
        // materials onto the nearest quality preset.
        private static readonly int[] LegacyPrimaryCounts = { 3, 4, 4, 4, 8 };
        private static readonly int[] LegacyBaseStepCounts = { 4, 4, 6, 6, 12 };
        private static readonly int[] LegacyMSAOStepCounts = { 6, 6, 9, 9, 18 };

        // Sample budgets per quality preset (Low, Medium, High, Very High, ScreenShot).
        // "Pixel" tables are per pixel with 2x2 quad sharing (the effective count is
        // 4x). "Vertex" tables are per vertex, and also used by pixel paths that
        // cannot share (fur, gem, refraction). One GTAO slice samples 2 directions.
        // Depth fetches per pixel: GTAO = slices * 2 * steps, RTAO = rays * steps.
        public static readonly int[] GTAOPixelSliceCounts = { 1, 1, 2, 2, 4 };
        public static readonly int[] GTAOVertexSliceCounts = { 2, 2, 3, 4, 4 };
        public static readonly int[] GTAOPixelStepCounts = { 4, 6, 4, 8, 12 };
        public static readonly int[] GTAOVertexStepCounts = { 3, 4, 4, 4, 12 };
        public static readonly int[] RTAOPixelRayCounts = { 2, 2, 4, 4, 8 };
        public static readonly int[] RTAOVertexRayCounts = { 4, 4, 6, 8, 8 };
        public static readonly int[] RTAOPixelStepCounts = { 4, 6, 4, 8, 12 };
        public static readonly int[] RTAOVertexStepCounts = { 3, 4, 4, 4, 12 };

        public static readonly string[] QualityNames = { "Low", "Medium", "High", "Very High", "Screenshot" };
        public static readonly string[] VertexPhaseNames = { "1 Phase", "2 Phases" };
        public static readonly string[] DebugModeNames = { "Off", "AO Only", "Depth", "Screen UV", "Vertex Eye Index", "Vertex Screen UV", "Vertex AO Raw", "Quad Weight", "Bent Normal", "Adaptive Pixel Weight" };
        public static readonly string[] TessellationNames = { "Auto", "Off", "x2", "x3" };

        private static bool didSyncAll;

        public static int GetQuality(Material material)
        {
            if(material == null || !material.HasProperty(QualityProperty)) return High;
            return Mathf.Clamp(Mathf.RoundToInt(material.GetFloat(QualityProperty)), Low, ScreenShot);
        }

        public static int GetTessellationMode(Material material)
        {
            if(material == null || !material.HasProperty(TessellationProperty)) return TessellationAuto;
            return Mathf.Clamp(Mathf.RoundToInt(material.GetFloat(TessellationProperty)), TessellationAuto, TessellationX3);
        }

        public static int GetAlgorithm(Material material)
        {
            if(material == null || !material.HasProperty(AlgorithmProperty)) return AlgorithmRTAO;
            int value = Mathf.RoundToInt(material.GetFloat(AlgorithmProperty));
            if(value == AlgorithmPatch) return value;
            if(value == 4) return AlgorithmRTAO;
            return Mathf.Clamp(value >= 2 ? value - 2 : value, AlgorithmRTAO, AlgorithmGTAO);
        }

        public static int GetEffectiveTessellationFactor(Material material, bool aoEnabled, int quality, int resolvedMode)
        {
            if(!aoEnabled || resolvedMode != EvaluationVertex || material == null || !SSRTShaderFamily.SupportsAOTessellation(material)) return 0;

            int mode = GetTessellationMode(material);
            if(mode == TessellationOff) return 0;
            if(mode == TessellationX2) return 2;
            if(mode == TessellationX3) return 3;
            return quality <= Medium ? 2 : 3;
        }

        // The evaluation mode follows the quality; it is not a setting.
        public static int ResolveEvaluationMode(Material material, int quality)
        {
            return GetAlgorithm(material) == AlgorithmPatch ? EvaluationPixel : ResolveReferenceMode(material, quality);
        }

        private static int ResolveReferenceMode(Material material, int quality)
        {
            string suffix = material == null ? null : SSRTShaderFamily.GetShaderSuffix(material.shader.name);
            if(suffix != null && (suffix.StartsWith("Tessellation/") || suffix.Contains("Fur")
                || suffix.Contains("Gem") || suffix.Contains("Refraction")))
                return EvaluationPixel;

            if(quality == ScreenShot) return EvaluationPixel;
            if(quality == Low) return EvaluationVertex;
            if(SupportsAdaptiveAO(material) && !suffix.Contains("Transparent")) return EvaluationAdaptive;
            return quality <= High ? EvaluationVertex : EvaluationPixel;
        }

        public static int GetShaderQuality(int quality, int resolvedMode)
        {
            if(resolvedMode == EvaluationAdaptive && quality == High) return Medium;
            if(resolvedMode == EvaluationVertex && quality < High)
                return quality == Low ? Medium : High;
            return quality;
        }

        public static int GetAdaptivePixelSteps(int shaderQuality)
        {
            if(shaderQuality == VeryHigh) return 8;
            if(shaderQuality == ScreenShot) return 4;
            return 3;
        }

        public static bool SupportsAdaptiveAO(Material material)
        {
            return SSRTShaderFamily.SupportsAOTessellation(material);
        }

        // Quad sharing is on for pixel evaluation up to Very High (measured overhead ~1% for 4x the
        // directions), off for ScreenShot so every pixel evaluates its full direction set, and never
        // used for vertex evaluation.
        public static bool UsesQuadShare(bool aoEnabled, bool vertex, int quality)
        {
            return aoEnabled && !vertex && quality != ScreenShot;
        }

        // Slices (GTAO) or rays (RTAO) per pixel / per vertex.
        public static int GetPrimaryCount(bool gtao, int quality, bool quadShare)
        {
            quality = Mathf.Clamp(quality, Low, ScreenShot);
            if(gtao) return quadShare ? GTAOPixelSliceCounts[quality] : GTAOVertexSliceCounts[quality];
            return quadShare ? RTAOPixelRayCounts[quality] : RTAOVertexRayCounts[quality];
        }

        public static int GetStepCount(bool gtao, int quality, bool quadShare)
        {
            quality = Mathf.Clamp(quality, Low, ScreenShot);
            if(gtao) return quadShare ? GTAOPixelStepCounts[quality] : GTAOVertexStepCounts[quality];
            return quadShare ? RTAOPixelStepCounts[quality] : RTAOVertexStepCounts[quality];
        }

        public static void ApplyToTargets(Object[] targets, bool markDirty)
        {
            if(targets == null) return;
            foreach(Object target in targets)
            {
                if(target is Material material) Sync(material, true, markDirty);
            }
        }

        public static bool IsMenuMaterial(Material material)
        {
            return material != null && material.GetTag(MenuTag, false) == "1";
        }

        // Turns a build copy of an AO material into the one material the AO menu animates. Its own settings
        // stay: they are what the menu's "Default" shows, and they keep choosing its shader and tessellation.
        // Until RestrictDynamic narrows it, it compiles every algorithm and evaluation mode its shader supports.
        public static void ConfigureDynamic(Material material)
        {
            if(!SSRTShaderFamily.IsLilSSRTMaterial(material)) return;

            material.SetOverrideTag(MenuTag, "");
            // Shader family, tessellation, capture pass and the mask / bounce keywords of its own settings.
            Sync(material, false, false);
            foreach(string keyword in DynamicAlgorithmKeywords) material.DisableKeyword(keyword);
            foreach(string keyword in DynamicModeKeywords) material.DisableKeyword(keyword);
            if(GetDynamicSupport(material) >= 0) material.EnableKeyword("LILSSRT_EVAL_VERTEX");
            material.SetOverrideTag(MenuTag, "1");
        }

        // The shader-type part of ResolveReferenceMode, which the shader cannot work out by itself.
        private static float GetDynamicSupport(Material material)
        {
            string suffix = SSRTShaderFamily.GetShaderSuffix(material.shader.name);
            if(suffix != null && (suffix.StartsWith("Tessellation/") || suffix.Contains("Fur")
                || suffix.Contains("Gem") || suffix.Contains("Refraction")))
                return -1;
            if(!SupportsAdaptiveAO(material)) return 0;
            return suffix.Contains("Transparent") ? 1 : 2;
        }

        public static bool Sync(Material material, bool migrate, bool markDirty)
        {
            if(!SSRTShaderFamily.IsLilSSRTMaterial(material)) return false;
            // A menu build product; its keywords do not follow from one preset.
            if(IsMenuMaterial(material)) return false;

            bool changed = SSRTShaderFamily.ApplyToMaterial(material, false);
            if(migrate)
            {
                changed |= Migrate(material);
                if(material.HasProperty(AlgorithmProperty) && Mathf.RoundToInt(material.GetFloat(AlgorithmProperty)) == 4)
                    changed |= SetFloat(material, AlgorithmProperty, AlgorithmRTAO);
                var keywords = material.shaderKeywords;
                if(System.Array.Exists(keywords, IsRetiredKeyword))
                {
                    material.shaderKeywords = System.Array.FindAll(keywords, keyword => !IsRetiredKeyword(keyword));
                    changed = true;
                }
            }

            int quality = GetQuality(material);
            bool aoEnabled = SSRTToggleUtility.IsEnabled(material, "_LilSSRTAO");
            int algorithm = GetAlgorithm(material);
            bool gtao = algorithm == AlgorithmGTAO;
            int referenceMode = ResolveReferenceMode(material, quality);
            bool usePatch = algorithm == AlgorithmPatch;
            if(usePatch) changed |= SetFloat(material, "_LilSSRTPatchReferenceMode", referenceMode);
            int resolvedMode = usePatch ? EvaluationPixel : referenceMode;
            int shaderQuality = GetShaderQuality(quality, resolvedMode);
            bool vertex = aoEnabled && resolvedMode != EvaluationPixel;
            bool adaptive = aoEnabled && resolvedMode == EvaluationAdaptive;
            bool quadShare = UsesQuadShare(aoEnabled, vertex, shaderQuality);
            int tessellationFactor = GetEffectiveTessellationFactor(material, aoEnabled, shaderQuality, resolvedMode);

            changed |= SSRTShaderFamily.ApplyAOTessellation(material, tessellationFactor > 0, false);

            // Gate the AO capture and its GrabPass together by LightMode.
            // The FORWARD pass of capture shaders reads AO only from the capture, so it runs whenever AO is on.
            bool usesCapture = SSRTShaderFamily.UsesDenoiseCapture(SSRTShaderFamily.GetShaderSuffix(material.shader.name));
            bool enableAlwaysPass = !usesCapture || aoEnabled;
            if(material.GetShaderPassEnabled("Always") != enableAlwaysPass)
            {
                material.SetShaderPassEnabled("Always", enableAlwaysPass);
                changed = true;
            }
            changed |= SetFloat(material, QualityProperty, quality);
            changed |= SetFloat(material, "_LilSSRTSSRTAORays", GetPrimaryCount(false, shaderQuality, quadShare));
            changed |= SetFloat(material, "_LilSSRTXeGTAOSlices", GetPrimaryCount(true, shaderQuality, quadShare));
            changed |= SetFloat(material, "_LilSSRTSSRTAOSteps", GetStepCount(gtao, shaderQuality, quadShare));

            // The shared variant reads algorithm, quality and evaluation mode at run time (the Dyn*() functions in
            // custom_insert.hlsl repeat the rules above). The *_ONLY keywords narrow it to the algorithm and
            // evaluation mode these settings reach, so a material compiles only its own paths. The AO menu widens
            // its build copies (ConfigureDynamic) to what its presets reach.
            foreach(string keyword in RetiredFixedKeywords) changed |= SetKeyword(material, keyword, false);
            changed |= SetKeyword(material, "LILSSRT_EVAL_VERTEX", vertex);
            int algorithmIndex = !aoEnabled ? -1 : gtao ? 1 : usePatch ? 2 : 0;
            for(int i = 0; i < DynamicAlgorithmKeywords.Length; i++)
                changed |= SetKeyword(material, DynamicAlgorithmKeywords[i], i == algorithmIndex);
            // Tessellated materials only evaluate per vertex and need no mode keyword.
            int modeIndex = !vertex || SSRTShaderFamily.IsAOTessellationMaterial(material) ? -1 : adaptive ? 1 : 0;
            for(int i = 0; i < DynamicModeKeywords.Length; i++)
                changed |= SetKeyword(material, DynamicModeKeywords[i], i == modeIndex);
            if(aoEnabled) changed |= SetFloat(material, DynamicSupportProperty, GetDynamicSupport(material));
            changed |= SetKeyword(material, "LILSSRT_AO_MASK", aoEnabled && UsesAOMask(material));
            changed |= SetKeyword(material, "LILSSRT_FAKE_BOUNCE", SSRTToggleUtility.IsEnabled(material, "_FakeBounceLight"));
            int debugMode = material.HasProperty("_LilSSRTAODebugMode") ? Mathf.RoundToInt(material.GetFloat("_LilSSRTAODebugMode")) : 0;
            changed |= SetDebugKeyword(material, aoEnabled && debugMode > 1);

            if(changed && markDirty) EditorUtility.SetDirty(material);
            return changed;
        }

        public const string DebugKeyword = "LILSSRT_AO_DEBUG";

        // Diagnostic views other than AO Only need the AO evaluator in the FORWARD pass of capture shaders.
        // Other shaders evaluate AO there anyway and need no keyword.
        public static bool SetDebugKeyword(Material material, bool enabled)
        {
            enabled &= SSRTShaderFamily.UsesDenoiseCapture(SSRTShaderFamily.GetShaderSuffix(material.shader.name));
            return SetKeyword(material, DebugKeyword, enabled);
        }

        public static readonly string[] DynamicAlgorithmKeywords = { "LILSSRT_DYN_RTAO_ONLY", "LILSSRT_DYN_GTAO_ONLY", "LILSSRT_DYN_PATCH_ONLY" };
        public static readonly string[] DynamicModeKeywords = { "LILSSRT_DYN_VERTEX_ONLY", "LILSSRT_DYN_ADAPTIVE_ONLY" };

        // Narrows the AO menu's material to the algorithms and evaluation modes its own settings and the
        // menu's presets use. modes: the resolved modes (EvaluationVertex / Pixel / Adaptive) they run.
        public static void RestrictDynamic(Material material, ICollection<int> algorithms, ICollection<int> modes)
        {
            if(!IsMenuMaterial(material)) return;
            foreach(string keyword in DynamicAlgorithmKeywords) material.DisableKeyword(keyword);
            foreach(string keyword in DynamicModeKeywords) material.DisableKeyword(keyword);
            if(algorithms.Count == 1)
            {
                int algorithm = algorithms.First();
                material.EnableKeyword(DynamicAlgorithmKeywords[algorithm == AlgorithmGTAO ? 1 : algorithm == AlgorithmPatch ? 2 : 0]);
            }
            // Shaders that never receive vertex AO already compile the pixel path alone.
            if(modes.Count != 1 || GetDynamicSupport(material) < 0) return;
            int mode = modes.First();
            if(mode == EvaluationPixel) material.DisableKeyword("LILSSRT_EVAL_VERTEX");
            else if(!SSRTShaderFamily.IsAOTessellationMaterial(material))
                material.EnableKeyword(DynamicModeKeywords[mode == EvaluationAdaptive ? 1 : 0]);
        }

        public static void SyncAllOnce()
        {
            if(didSyncAll) return;
            didSyncAll = true;
            SyncAll();
        }

        public static void SyncAll()
        {
            foreach(string guid in AssetDatabase.FindAssets("t:Material"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if(!SSRTShaderFamily.MayUseLilSSRTShader(path)) continue;

                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                Sync(material, true, true);
            }
        }

        private static bool Migrate(Material material)
        {
            if(!material.HasProperty(VersionProperty)) return false;
            float version = material.GetFloat(VersionProperty);
            if(version >= CurrentVersion) return false;

            bool changed = false;
            if(version < QualityPresetVersion)
            {
                int migratedQuality = SSRTToggleUtility.IsEnabled(material, "_LilSSRTAO")
                    ? FindNearestLegacyQuality(material)
                    : High;
                changed |= SetFloat(material, QualityProperty, migratedQuality);
                changed |= SetFloat(material, TessellationProperty, TessellationAuto);
            }

            // 3 -> 4: nothing to rewrite. Radius / Strength keep their meaning through
            // the evaluator calibration in custom_insert.hlsl.
            changed |= SetFloat(material, VersionProperty, CurrentVersion);
            return changed;
        }

        private static int FindNearestLegacyQuality(Material material)
        {
            bool gtao = GetAlgorithm(material) == AlgorithmGTAO;
            string primaryProperty = gtao ? "_LilSSRTXeGTAOSlices" : "_LilSSRTSSRTAORays";
            float primary = material.HasProperty(primaryProperty) ? material.GetFloat(primaryProperty) : LegacyPrimaryCounts[High];
            float steps = material.HasProperty("_LilSSRTSSRTAOSteps") ? material.GetFloat("_LilSSRTSSRTAOSteps") : LegacyBaseStepCounts[High];
            bool msao = SSRTToggleUtility.IsEnabled(material, "_LilSSRTAODualRadius");

            int bestQuality = High;
            float bestScore = float.PositiveInfinity;
            for(int quality = Low; quality <= ScreenShot; quality++)
            {
                float targetSteps = msao ? LegacyMSAOStepCounts[quality] : LegacyBaseStepCounts[quality];
                float primaryDelta = primary - LegacyPrimaryCounts[quality];
                float stepDelta = steps - targetSteps;
                float score = primaryDelta * primaryDelta + stepDelta * stepDelta;
                if(score <= bestScore)
                {
                    bestScore = score;
                    bestQuality = quality;
                }
            }
            return bestQuality;
        }

        private static bool UsesAOMask(Material material)
        {
            if(!material.HasProperty("_LilSSRTAOMaskStrength")
                || material.GetFloat("_LilSSRTAOMaskStrength") <= 0.0001f) return false;
            if(SSRTToggleUtility.IsEnabled(material, "_LilSSRTAOInvertMask")) return true;
            if(!material.HasProperty("_LilSSRTAOMask")) return false;
            Texture texture = material.GetTexture("_LilSSRTAOMask");
            return texture != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(texture));
        }

        private static bool SetFloat(Material material, string propertyName, float value)
        {
            if(!material.HasProperty(propertyName) || Mathf.Approximately(material.GetFloat(propertyName), value)) return false;
            material.SetFloat(propertyName, value);
            return true;
        }

        private static bool IsRetiredKeyword(string keyword)
        {
            if(keyword == "LILSSRT_VGHAO") return true;
            return keyword == "LILSSRT_MSAO" || keyword == "LILSSRT_FACE_AO" || keyword == "LILSSRT_VERTEX_CONTACT";
        }

        // A keyword the shader no longer declares stays in the material's keyword list, where IsKeywordEnabled
        // does not see it; remove it from the list itself.
        private static bool SetKeyword(Material material, string keyword, bool enabled)
        {
            bool listed = System.Array.IndexOf(material.shaderKeywords, keyword) >= 0;
            bool current = listed || material.IsKeywordEnabled(keyword);
            if(current == enabled) return false;
            if(enabled)
            {
                material.EnableKeyword(keyword);
                return true;
            }
            material.DisableKeyword(keyword);
            if(System.Array.IndexOf(material.shaderKeywords, keyword) >= 0)
                material.shaderKeywords = System.Array.FindAll(material.shaderKeywords, k => k != keyword);
            return true;
        }
    }

    // Materials set up by older versions carry the retired fixed-variant keywords. Bring them up to date once
    // per editor session, also when no lilSSRT inspector is ever opened.
    [InitializeOnLoad]
    internal static class SSRTMaterialUpgrade
    {
        private const string Done = "lilSSRT.MaterialsSynced";

        static SSRTMaterialUpgrade()
        {
            if(SessionState.GetBool(Done, false)) return;
            SessionState.SetBool(Done, true);
            EditorApplication.delayCall += SSRTMaterialVariants.SyncAllOnce;
        }
    }

    internal sealed class SSRTVariantBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            SSRTMaterialVariants.SyncAll();
        }
    }
}
#endif
