#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    public class lilSSRTInspector : lilToonInspector
    {
        private const string assetRoot = "Assets/MeltzzZ/lilSSRT";

        private static bool isShowAO;
        private static bool isShowAOMultiScale;
        private static bool isShowAOQuality;
        private static bool isShowAOMask;
        private static bool isShowAOTuning;
        private static bool isShowAODebug;
        private static bool isShowFakeBounce;
        private static bool isShowFakeBounceMask;
        private static bool isShowFakeBounceDirection;
        private static bool isShowFakeBounceTextures;
        private static readonly MaterialPropertyClipboard aoClipboard = new MaterialPropertyClipboard();
        private static readonly MaterialPropertyClipboard fakeBounceClipboard = new MaterialPropertyClipboard();

        private MaterialProperty ao;
        private MaterialProperty aoDenoise;
        private MaterialProperty aoSampleJitter;
        private MaterialProperty aoUseBandColors;
        private MaterialProperty aoSingleColor;
        private MaterialProperty aoStrength;
        private MaterialProperty aoContrast;
        private MaterialProperty aoRadius;
        private MaterialProperty aoNearRadius;
        private MaterialProperty aoNearStrength;
        private MaterialProperty aoSecondaryRadius;
        private MaterialProperty aoSecondaryStrength;
        private MaterialProperty aoSecondaryColor;
        private MaterialProperty aoTertiaryRadius;
        private MaterialProperty aoTertiaryStrength;
        private MaterialProperty aoTertiaryColor;
        private MaterialProperty aoColor;
        private MaterialProperty aoMask;
        private MaterialProperty aoInvertMask;
        private MaterialProperty aoMaskStrength;
        private MaterialProperty aoDebugMode;
        private MaterialProperty aoAlgorithm;
        private MaterialProperty aoQuality;
        private MaterialProperty aoVertexTwoPhase;
        private MaterialProperty aoVertexTessellation;
        // Compatibility properties: no longer read by the version 4 evaluators and not drawn,
        // but kept in the copy / paste / reset set so the full property block round-trips.
        private MaterialProperty aoDepthBias;
        private MaterialProperty aoSpread;
        private MaterialProperty aoJitter;
        private MaterialProperty aoFov;
        private MaterialProperty aoFovAdjust;
        private MaterialProperty aoDistanceFadeMin;
        private MaterialProperty aoDistanceFadeMax;
        private MaterialProperty ssrtaoRays;
        private MaterialProperty xegtaoSlices;
        private MaterialProperty ssrtaoSteps;
        private MaterialProperty ssrtaoThickness;
        private MaterialProperty aoMinOccluderHeight;
        private MaterialProperty ssrtaoIntensity;
        private MaterialProperty ssrtaoTransparentReduce;
        private MaterialProperty ssrtaoHitMode;
        private MaterialProperty aoDepthReject;
        private MaterialProperty aoNoiseStability;
        private MaterialProperty aoHitSpread;

        private MaterialProperty fakeBounceLight;
        private MaterialProperty fakeBouncePreventBlowout;
        private MaterialProperty fakeBounceMask;
        private MaterialProperty fakeBounceInvertMask;
        private MaterialProperty fakeBounceMaskStrength;
        private MaterialProperty fakeBounceBlendMode;
        private MaterialProperty fakeBounceTexDown;
        private MaterialProperty fakeBounceTexRight;
        private MaterialProperty fakeBounceTexLeft;
        private MaterialProperty fakeBounceTexFront;
        private MaterialProperty fakeBounceTexBack;
        private MaterialProperty fakeBounceStrength;
        private MaterialProperty fakeBounceBlur;
        private MaterialProperty fakeBounceColor;
        private MaterialProperty fakeBouncePower;
        private MaterialProperty fakeBounceNormalBlend;

        private int currentShaderFamilyAlgorithm;

        public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] props)
        {
            EditorGUI.BeginChangeCheck();
            base.OnGUI(materialEditor, props);
            bool changed = EditorGUI.EndChangeCheck();
            if(changed)
            {
                SSRTShaderFamily.ApplyToTargets(materialEditor.targets, true);
                SSRTMaterialVariants.ApplyToTargets(materialEditor.targets, true);
            }
        }

        protected override void LoadCustomProperties(MaterialProperty[] props, Material material)
        {
            isCustomShader = true;
            SSRTLegacyMaterialMigration.MigrateAllOnce();
            SSRTMaterialVariants.SyncAllOnce();
            currentShaderFamilyAlgorithm = SSRTShaderFamily.GetMaterialAlgorithm(material);
            ReplaceToCustomShaders();
            isShowRenderMode = material != null && material.shader != null && !material.shader.name.Contains("Optional");

            ao = FindProperty("_LilSSRTAO", props);
            aoSampleJitter = FindProperty("_LilSSRTAOSampleJitter", props);
            aoDenoise = FindProperty("_LilSSRTAODenoise", props);
            aoUseBandColors = FindProperty("_LilSSRTAOUseBandColors", props);
            aoSingleColor = FindProperty("_LilSSRTAOSingleColor", props);
            aoStrength = FindProperty("_LilSSRTAOStrength", props);
            aoContrast = FindProperty("_LilSSRTAOContrast", props);
            aoRadius = FindProperty("_LilSSRTAORadius", props);
            aoNearRadius = FindProperty("_LilSSRTAONearRadius", props);
            aoNearStrength = FindProperty("_LilSSRTAONearStrength", props);
            aoSecondaryRadius = FindProperty("_LilSSRTAOSecondaryRadius", props);
            aoSecondaryStrength = FindProperty("_LilSSRTAOSecondaryStrength", props);
            aoSecondaryColor = FindProperty("_LilSSRTAOSecondaryColor", props);
            aoTertiaryRadius = FindProperty("_LilSSRTAOTertiaryRadius", props);
            aoTertiaryStrength = FindProperty("_LilSSRTAOTertiaryStrength", props);
            aoTertiaryColor = FindProperty("_LilSSRTAOTertiaryColor", props);
            MigrateLegacyAORadius(material);
            aoColor = FindProperty("_LilSSRTAOColor", props);
            aoMask = FindProperty("_LilSSRTAOMask", props);
            aoInvertMask = FindProperty("_LilSSRTAOInvertMask", props);
            aoMaskStrength = FindProperty("_LilSSRTAOMaskStrength", props);
            aoDebugMode = FindProperty("_LilSSRTAODebugMode", props);
            aoAlgorithm = FindProperty("_LilSSRTAOAlgorithm", props);
            aoQuality = FindProperty("_LilSSRTAOQuality", props);
            aoVertexTwoPhase = FindProperty("_LilSSRTAOVertexTwoPhase", props);
            aoVertexTessellation = FindProperty("_LilSSRTAOVertexTessellation", props);
            ClampRemovedAdaptiveAOAlgorithm(material);
            aoDepthBias = FindProperty("_LilSSRTAODepthBias", props);
            aoSpread = FindProperty("_LilSSRTAOSpread", props);
            aoJitter = FindProperty("_LilSSRTAOJitter", props);
            aoFov = FindProperty("_LilSSRTAOFOV", props);
            aoFovAdjust = FindProperty("_LilSSRTAOFOVAdjust", props);
            aoDistanceFadeMin = FindProperty("_LilSSRTAODistanceFadeMin", props);
            aoDistanceFadeMax = FindProperty("_LilSSRTAODistanceFadeMax", props);
            MigrateDefaultAOFade(material);
            ssrtaoRays = FindProperty("_LilSSRTSSRTAORays", props);
            xegtaoSlices = FindProperty("_LilSSRTXeGTAOSlices", props);
            ssrtaoSteps = FindProperty("_LilSSRTSSRTAOSteps", props);
            ssrtaoThickness = FindProperty("_LilSSRTSSRTAOThickness", props);
            aoMinOccluderHeight = FindProperty("_LilSSRTAOMinOccluderHeight", props);
            ssrtaoIntensity = FindProperty("_LilSSRTSSRTAOIntensity", props);
            ssrtaoTransparentReduce = FindProperty("_LilSSRTSSRTAOTransparentReduce", props);
            ssrtaoHitMode = FindProperty("_LilSSRTSSRTAOHitMode", props);
            aoDepthReject = FindProperty("_LilSSRTAODepthReject", props);
            aoNoiseStability = FindProperty("_LilSSRTAONoiseStability", props);
            aoHitSpread = FindProperty("_LilSSRTAOHitSpread", props);

            fakeBounceLight = FindProperty("_FakeBounceLight", props);
            fakeBouncePreventBlowout = FindProperty("_FakeBouncePreventBlowout", props);
            fakeBounceMask = FindProperty("_FakeBounceMask", props);
            fakeBounceInvertMask = FindProperty("_FakeBounceInvertMask", props);
            fakeBounceMaskStrength = FindProperty("_FakeBounceMaskStrength", props);
            fakeBounceBlendMode = FindProperty("_FakeBounceBlendMode", props);
            fakeBounceTexDown = FindProperty("_FakeBounceTexDown", props);
            fakeBounceTexRight = FindProperty("_FakeBounceTexRight", props);
            fakeBounceTexLeft = FindProperty("_FakeBounceTexLeft", props);
            fakeBounceTexFront = FindProperty("_FakeBounceTexFront", props);
            fakeBounceTexBack = FindProperty("_FakeBounceTexBack", props);
            fakeBounceStrength = FindProperty("_FakeBounceStrength", props);
            fakeBounceBlur = FindProperty("_FakeBounceBlur", props);
            fakeBounceColor = FindProperty("_FakeBounceColor", props);
            fakeBouncePower = FindProperty("_FakeBouncePower", props);
            fakeBounceNormalBlend = FindProperty("_FakeBounceNormalBlend", props);

            bool assignedDefaultTexture = false;
            assignedDefaultTexture |= AssignDefaultTexture(fakeBounceTexDown, assetRoot + "/Tex/-Y.renderTexture");
            assignedDefaultTexture |= AssignDefaultTexture(fakeBounceTexRight, assetRoot + "/Tex/+X.renderTexture");
            assignedDefaultTexture |= AssignDefaultTexture(fakeBounceTexLeft, assetRoot + "/Tex/-X.renderTexture");
            assignedDefaultTexture |= AssignDefaultTexture(fakeBounceTexFront, assetRoot + "/Tex/+Z.renderTexture");
            assignedDefaultTexture |= AssignDefaultTexture(fakeBounceTexBack, assetRoot + "/Tex/-Z.renderTexture");
            if(assignedDefaultTexture) m_MaterialEditor.PropertiesChanged();

            SSRTShaderFamily.ApplyToMaterial(material, true);
            SSRTMaterialVariants.Sync(material, true, true);
        }

        private void MigrateLegacyAORadius(Material material)
        {
            if(material == null || aoRadius == null || aoRadius.floatValue <= 0.04f) return;

            float migratedRadius = Mathf.Clamp(aoRadius.floatValue * 0.01f, 0.0001f, 0.04f);
            aoRadius.floatValue = migratedRadius;
            material.SetFloat("_LilSSRTAORadius", migratedRadius);
            EditorUtility.SetDirty(material);
        }

        private void ClampRemovedAdaptiveAOAlgorithm(Material material)
        {
            if(material == null || aoAlgorithm == null || aoAlgorithm.hasMixedValue) return;

            float oldAlgorithm = Mathf.Round(aoAlgorithm.floatValue);
            if(oldAlgorithm == SSRTMaterialVariants.AlgorithmPatch) return;
            float clampedAlgorithm = Mathf.Clamp(oldAlgorithm == 4.0f ? 0.0f : oldAlgorithm >= 2.0f ? oldAlgorithm - 2.0f : oldAlgorithm, 0.0f, 1.0f);
            if(Mathf.Approximately(aoAlgorithm.floatValue, clampedAlgorithm)) return;

            aoAlgorithm.floatValue = clampedAlgorithm;
            material.SetFloat("_LilSSRTAOAlgorithm", clampedAlgorithm);
            EditorUtility.SetDirty(material);
        }

        private void MigrateDefaultAOFade(Material material)
        {
            if(material == null || aoDistanceFadeMin == null || aoDistanceFadeMax == null) return;

            if(Mathf.Approximately(aoDistanceFadeMin.floatValue, 3.0f) && Mathf.Approximately(aoDistanceFadeMax.floatValue, 5.0f))
            {
                aoDistanceFadeMin.floatValue = 7.0f;
                aoDistanceFadeMax.floatValue = 10.0f;
                material.SetFloat("_LilSSRTAODistanceFadeMin", 7.0f);
                material.SetFloat("_LilSSRTAODistanceFadeMax", 10.0f);
                EditorUtility.SetDirty(material);
            }
        }

        protected override void DrawCustomProperties(Material material)
        {
            SSRTLocalization.LoadLanguage();
            DrawAOProperties();
            DrawFakeBounceProperties();
        }

        private void DrawAOProperties()
        {
            isShowAO = Foldout(L("ao.title"), isShowAO);
            DrawAOMenuButton();
            if(!isShowAO) return;

            using(new EditorGUILayout.VerticalScope(boxOuter))
            {
                using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                {
                    DrawProperty(ao, L("enable"));
                    using(new EditorGUI.DisabledScope(IsDisabled(ao)))
                    {
                        DrawProperty(aoStrength, L("overallStrength"));
                        DrawProperty(aoRadius, L("overallRadius"));
                        DrawProperty(aoContrast, L("contrast"));
                        DrawProperty(aoUseBandColors, L("dualRadius"));
                        if(IsDisabled(aoUseBandColors)) DrawProperty(aoSingleColor, L("color"));
                    }
                }

                using(new EditorGUI.DisabledScope(IsDisabled(ao)))
                {
                    if(!aoUseBandColors.hasMixedValue && SSRTToggleUtility.IsEnabled(aoUseBandColors)
                        && DrawSettingsFoldout(ref isShowAOMultiScale, "ao.bands"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawProperty(aoNearRadius, L("nearRadius"));
                            DrawProperty(aoNearStrength, L("nearStrength"));
                            DrawProperty(aoColor, L("nearColor"));
                            EditorGUILayout.Space(3);
                            DrawProperty(aoSecondaryRadius, L("secondaryRadius"));
                            DrawProperty(aoSecondaryStrength, L("secondaryStrength"));
                            DrawProperty(aoSecondaryColor, L("secondaryColor"));
                            EditorGUILayout.Space(3);
                            DrawProperty(aoTertiaryRadius, L("tertiaryRadius"));
                            DrawProperty(aoTertiaryStrength, L("tertiaryStrength"));
                            DrawProperty(aoTertiaryColor, L("tertiaryColor"));
                        }
                    }

                    if(DrawSettingsFoldout(ref isShowAOQuality, "ao.performance"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawProperty(aoAlgorithm, L("ao.algorithm"));
                            DrawAOQualityControl();
                            DrawDenoiseAmount();
                            DrawProperty(aoSampleJitter, L("ao.sampleJitter"));
                            // The evaluation mode follows the quality (Auto); it is not a setting.
                            int evaluation = ResolveInspectorEvaluationMode(GetInspectorQuality());
                            bool vertex = evaluation != SSRTMaterialVariants.EvaluationPixel;
                            if(vertex || (aoQuality != null && aoQuality.hasMixedValue))
                            {
                                DrawPopup(aoVertexTwoPhase, L("vertexPhases"), SSRTMaterialVariants.VertexPhaseNames);
                                if(evaluation == SSRTMaterialVariants.EvaluationVertex || (aoQuality != null && aoQuality.hasMixedValue))
                                    DrawPopup(aoVertexTessellation, L("vertexTessellation"), SSRTMaterialVariants.TessellationNames);
                            }
                            DrawAOQualitySummary();
                        }
                    }

                    if(DrawSettingsFoldout(ref isShowAOMask, "ao.mask"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawTextureProperty(aoMask, L("ao.mask"));
                            DrawProperty(aoInvertMask, L("invertMask"));
                            DrawProperty(aoMaskStrength, L("maskStrength"));
                        }
                    }

                    if(DrawSettingsFoldout(ref isShowAOTuning, "ao.advanced"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawProperty(ssrtaoThickness, L("thickness"));
                            DrawProperty(aoMinOccluderHeight, L("minOccluderHeight"));
                            EditorGUILayout.Space(3);
                            DrawProperty(aoDistanceFadeMin, L("fadeMin"));
                            DrawProperty(aoDistanceFadeMax, L("fadeMax"));
                        }
                    }

                    if(DrawSettingsFoldout(ref isShowAODebug, "debug"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                            DrawPopup(aoDebugMode, L("ao.debugMode"), SSRTMaterialVariants.DebugModeNames);
                    }
                }
            }
        }

        private void DrawFakeBounceProperties()
        {
            isShowFakeBounce = Foldout(L("lighting.foldout"), isShowFakeBounce);
            DrawFakeBounceMenuButton();
            if(!isShowFakeBounce) return;

            using(new EditorGUILayout.VerticalScope(boxOuter))
            {
                using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                {
                    DrawProperty(fakeBounceLight, L("enable"));
                    using(new EditorGUI.DisabledScope(IsDisabled(fakeBounceLight)))
                    {
                        DrawProperty(fakeBounceStrength, L("strength"));
                        DrawProperty(fakeBounceColor, L("color"));
                        DrawProperty(fakeBounceBlendMode, L("blendMode"));
                        DrawProperty(fakeBounceBlur, L("blur"));
                    }
                }

                using(new EditorGUI.DisabledScope(IsDisabled(fakeBounceLight)))
                {
                    if(DrawSettingsFoldout(ref isShowFakeBounceMask, "ao.mask"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawTextureProperty(fakeBounceMask, L("ao.mask"));
                            DrawProperty(fakeBounceInvertMask, L("invertMask"));
                            DrawProperty(fakeBounceMaskStrength, L("maskStrength"));
                        }
                    }

                    if(DrawSettingsFoldout(ref isShowFakeBounceDirection, "lighting.adjustments"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawProperty(fakeBouncePower, L("power"));
                            DrawProperty(fakeBounceNormalBlend, L("normalBlend"));
                            DrawProperty(fakeBouncePreventBlowout, L("preventBlowout"));
                        }
                    }

                    if(DrawSettingsFoldout(ref isShowFakeBounceTextures, "lighting.textures"))
                    {
                        using(new EditorGUILayout.VerticalScope(boxInnerHalf))
                        {
                            DrawTextureProperty(fakeBounceTexDown, L("down"));
                            DrawTextureProperty(fakeBounceTexRight, L("right"));
                            DrawTextureProperty(fakeBounceTexLeft, L("left"));
                            DrawTextureProperty(fakeBounceTexFront, L("front"));
                            DrawTextureProperty(fakeBounceTexBack, L("back"));
                        }
                    }
                }
            }
        }

        private static string L(string key)
        {
            return SSRTLocalization.L(key);
        }

        private static bool DrawSettingsFoldout(ref bool expanded, string key)
        {
            bool materialChanged = GUI.changed;
            using(new EditorGUI.IndentLevelScope())
                expanded = EditorGUILayout.Foldout(expanded, L(key), true);
            GUI.changed = materialChanged;
            return expanded;
        }

        private static bool IsDisabled(MaterialProperty toggle)
        {
            return toggle != null && !toggle.hasMixedValue && !SSRTToggleUtility.IsEnabled(toggle);
        }

        private void DrawProperty(MaterialProperty property, string label)
        {
            if(property == null) return;
            m_MaterialEditor.ShaderProperty(property, label);
        }

        private void DrawIntSlider(MaterialProperty property, string label, int min, int max)
        {
            if(property == null) return;

            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = property.hasMixedValue;
            int value = Mathf.RoundToInt(property.floatValue);
            value = EditorGUILayout.IntSlider(label, value, min, max);
            EditorGUI.showMixedValue = false;
            if(EditorGUI.EndChangeCheck())
            {
                property.floatValue = value;
                m_MaterialEditor.PropertiesChanged();
            }
        }

        private void DrawPopup(MaterialProperty property, string label, string[] options)
        {
            if(property == null || options == null || options.Length == 0) return;

            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = property.hasMixedValue;
            int value = Mathf.Clamp(Mathf.RoundToInt(property.floatValue), 0, options.Length - 1);
            value = EditorGUILayout.Popup(label, value, options);
            EditorGUI.showMixedValue = false;
            if(EditorGUI.EndChangeCheck())
            {
                property.floatValue = value;
                m_MaterialEditor.PropertiesChanged();
            }
        }

        private void DrawAOQualityControl()
        {
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = aoQuality != null && aoQuality.hasMixedValue;
            int quality = aoQuality == null
                ? SSRTMaterialVariants.High
                : Mathf.Clamp(Mathf.RoundToInt(aoQuality.floatValue), SSRTMaterialVariants.Low, SSRTMaterialVariants.ScreenShot);
            quality = EditorGUILayout.Popup(L("quality"), quality, SSRTMaterialVariants.QualityNames);
            EditorGUI.showMixedValue = false;
            if(EditorGUI.EndChangeCheck())
            {
                SetFloatProperty(aoQuality, quality);
                ApplyQualityCompatibilityValues(quality);
                m_MaterialEditor.PropertiesChanged();
            }
        }

        private int GetInspectorQuality()
        {
            return aoQuality == null
                ? SSRTMaterialVariants.High
                : Mathf.Clamp(Mathf.RoundToInt(aoQuality.floatValue), SSRTMaterialVariants.Low, SSRTMaterialVariants.ScreenShot);
        }

        private int ResolveInspectorEvaluationMode(int quality)
        {
            return SSRTMaterialVariants.ResolveEvaluationMode(m_MaterialEditor.target as Material,
                quality);
        }

        private void DrawAOQualitySummary()
        {
            if((aoQuality != null && aoQuality.hasMixedValue)
                || (aoAlgorithm != null && aoAlgorithm.hasMixedValue))
                return;

            int quality = GetInspectorQuality();
            int resolvedMode = ResolveInspectorEvaluationMode(quality);
            int shaderQuality = SSRTMaterialVariants.GetShaderQuality(quality, resolvedMode);
            bool vertex = resolvedMode != SSRTMaterialVariants.EvaluationPixel;
            bool adaptive = resolvedMode == SSRTMaterialVariants.EvaluationAdaptive;
            bool gtao = !IsSSRTAOAlgorithm();
            bool quadShare = SSRTMaterialVariants.UsesQuadShare(true, vertex, shaderQuality);
            int primary = SSRTMaterialVariants.GetPrimaryCount(gtao, shaderQuality, quadShare);
            int steps = SSRTMaterialVariants.GetStepCount(gtao, shaderQuality, quadShare);
            int tessellationFactor = SSRTMaterialVariants.GetEffectiveTessellationFactor(
                m_MaterialEditor.target as Material, SSRTToggleUtility.IsEnabled(ao), shaderQuality, resolvedMode);

            string mode = L(adaptive ? "ao.adaptive" : vertex ? "ao.vertex" : "ao.pixel");
            string detail = FormatSampleBudget(gtao, primary, steps);
            if(quadShare) mode += $"  ·  {L("ao.quadShare")}";
            if(tessellationFactor >= 2) mode += $"  ·  {L("vertexTessellation")} ×{tessellationFactor}";
            if(adaptive)
            {
                int pixelSteps = SSRTMaterialVariants.GetAdaptivePixelSteps(shaderQuality);
                string pixelBudget = FormatSampleBudget(gtao, gtao ? 2 : 4, pixelSteps);
                detail = $"{L("ao.vertex")}: {detail}\n{L("ao.adaptiveEdges")}: {pixelBudget}  ·  {L("ao.quadShare")}";
            }

            if(aoAlgorithm.floatValue == SSRTMaterialVariants.AlgorithmPatch)
                detail = L("ao.patch");
            EditorGUILayout.HelpBox($"{mode}\n{detail}", quality == SSRTMaterialVariants.ScreenShot ? MessageType.Warning : MessageType.None);
        }

        private string FormatSampleBudget(bool gtao, int primary, int steps)
        {
            return gtao
                ? $"{primary} {L("slices")} × 2 {L("directions")} × {steps} {L("steps")}"
                : $"{primary} {L("rays")} × {steps} {L("steps")}";
        }

        private void DrawDenoiseAmount()
        {
            bool allCapture = true;
            bool allInline = true;
            foreach(Material mat in m_MaterialEditor.targets)
            {
                string suffix = SSRTShaderFamily.GetShaderSuffix(mat.shader.name);
                if(string.IsNullOrEmpty(suffix) || suffix == "[Optional] FakeShadow" || suffix.StartsWith("[Optional] OutlineOnly/")) return;
                bool capture = SSRTShaderFamily.UsesDenoiseCapture(suffix);
                allCapture &= capture;
                allInline &= !capture;
            }

            string label = L("ao.denoiseAmount");
            if(allInline) label += " (2×2)";
            else if(allCapture && !aoQuality.hasMixedValue)
                label += GetInspectorQuality() <= SSRTMaterialVariants.Medium ? " (5×5)" : " (" + L("ao.wideBlur") + ")";
            DrawProperty(aoDenoise, label);
        }

        private void ApplyQualityCompatibilityValues(int quality)
        {
            quality = Mathf.Clamp(quality, SSRTMaterialVariants.Low, SSRTMaterialVariants.ScreenShot);
            int resolvedMode = ResolveInspectorEvaluationMode(quality);
            int shaderQuality = SSRTMaterialVariants.GetShaderQuality(quality, resolvedMode);
            bool quadShare = SSRTMaterialVariants.UsesQuadShare(true, resolvedMode != SSRTMaterialVariants.EvaluationPixel, shaderQuality);
            SetFloatProperty(ssrtaoRays, SSRTMaterialVariants.GetPrimaryCount(false, shaderQuality, quadShare));
            SetFloatProperty(xegtaoSlices, SSRTMaterialVariants.GetPrimaryCount(true, shaderQuality, quadShare));
            SetFloatProperty(ssrtaoSteps, SSRTMaterialVariants.GetStepCount(!IsSSRTAOAlgorithm(), shaderQuality, quadShare));
        }

        private bool IsSSRTAOAlgorithm()
        {
            if(aoAlgorithm == null) return true;

            float algorithm = Mathf.Round(aoAlgorithm.floatValue);
            return algorithm != SSRTMaterialVariants.AlgorithmGTAO;
        }

        private static void SetFloatProperty(MaterialProperty property, float value)
        {
            if(property == null) return;
            property.floatValue = value;
        }

        private void DrawTextureProperty(MaterialProperty property, string label)
        {
            if(property == null) return;
            m_MaterialEditor.TexturePropertySingleLine(new GUIContent(label), property);
        }

        private static bool AssignDefaultTexture(MaterialProperty property, string path)
        {
            if(property == null || property.textureValue != null) return false;
            property.textureValue = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            return property.textureValue != null;
        }

        private void DrawAOMenuButton()
        {
            DrawPropertyMenuButton(CopyAOProperties, PasteAOProperties, ResetAOProperties);
        }

        private void DrawFakeBounceMenuButton()
        {
            DrawPropertyMenuButton(CopyFakeBounceProperties, PasteFakeBounceProperties, ResetFakeBounceProperties);
        }

        private void DrawPropertyMenuButton(GenericMenu.MenuFunction copy, GenericMenu.MenuFunction2 paste, GenericMenu.MenuFunction reset)
        {
            Rect position = GUILayoutUtility.GetLastRect();
            position.x += position.width - 24;
            position.width = 24;

            if(!GUI.Button(position, EditorGUIUtility.IconContent("_Popup"), middleButton))
            {
                return;
            }

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(L("menu.copy")), false, copy);
            menu.AddItem(new GUIContent(L("menu.paste")), false, paste, false);
            menu.AddItem(new GUIContent(L("menu.pasteWithTexture")), false, paste, true);
            menu.AddItem(new GUIContent(L("menu.reset")), false, reset);
            menu.ShowAsContext();
        }

        private MaterialProperty[] GetAOProperties()
        {
            return new[]
            {
                ao,
                aoStrength,
                aoContrast,
                aoRadius,
                aoNearRadius,
                aoNearStrength,
                aoSecondaryRadius,
                aoSecondaryStrength,
                aoSecondaryColor,
                aoTertiaryRadius,
                aoTertiaryStrength,
                aoTertiaryColor,
                aoColor,
                aoUseBandColors,
                aoSingleColor,
                aoMask,
                aoInvertMask,
                aoMaskStrength,
                aoDebugMode,
                aoAlgorithm,
                aoQuality,
                aoDenoise,
                aoSampleJitter,
                aoVertexTwoPhase,
                aoVertexTessellation,
                aoDepthBias,
                aoSpread,
                aoJitter,
                aoFov,
                aoFovAdjust,
                aoDistanceFadeMin,
                aoDistanceFadeMax,
                ssrtaoRays,
                xegtaoSlices,
                ssrtaoSteps,
                ssrtaoThickness,
                aoMinOccluderHeight,
                ssrtaoIntensity,
                ssrtaoTransparentReduce,
                ssrtaoHitMode,
                aoDepthReject,
                aoNoiseStability,
                aoHitSpread
            };
        }

        private MaterialProperty[] GetFakeBounceProperties()
        {
            return new[]
            {
                fakeBounceLight,
                fakeBouncePreventBlowout,
                fakeBounceStrength,
                fakeBounceBlur,
                fakeBounceBlendMode,
                fakeBounceMask,
                fakeBounceInvertMask,
                fakeBounceMaskStrength,
                fakeBounceColor,
                fakeBouncePower,
                fakeBounceNormalBlend,
                fakeBounceTexDown,
                fakeBounceTexRight,
                fakeBounceTexLeft,
                fakeBounceTexFront,
                fakeBounceTexBack
            };
        }

        private void CopyAOProperties()
        {
            aoClipboard.CopyFrom(GetAOProperties());
        }

        private void PasteAOProperties(object shouldCopyTextureObject)
        {
            aoClipboard.PasteTo(GetAOProperties(), (bool)shouldCopyTextureObject);
            m_MaterialEditor.PropertiesChanged();
        }

        private void ResetAOProperties()
        {
            ResetProperties(GetAOProperties());
        }

        private void CopyFakeBounceProperties()
        {
            fakeBounceClipboard.CopyFrom(GetFakeBounceProperties());
        }

        private void PasteFakeBounceProperties(object shouldCopyTextureObject)
        {
            fakeBounceClipboard.PasteTo(GetFakeBounceProperties(), (bool)shouldCopyTextureObject);
            m_MaterialEditor.PropertiesChanged();
        }

        private void ResetFakeBounceProperties()
        {
            ResetProperties(GetFakeBounceProperties());
            AssignDefaultTexture(fakeBounceTexDown, assetRoot + "/Tex/-Y.renderTexture");
            AssignDefaultTexture(fakeBounceTexRight, assetRoot + "/Tex/+X.renderTexture");
            AssignDefaultTexture(fakeBounceTexLeft, assetRoot + "/Tex/-X.renderTexture");
            AssignDefaultTexture(fakeBounceTexFront, assetRoot + "/Tex/+Z.renderTexture");
            AssignDefaultTexture(fakeBounceTexBack, assetRoot + "/Tex/-Z.renderTexture");
        }

        private void ResetProperties(MaterialProperty[] properties)
        {
            if(m_MaterialEditor.targets == null || m_MaterialEditor.targets.Length == 0) return;
            if(!(m_MaterialEditor.targets[0] is Material material) || material.shader == null) return;

            foreach(var property in properties)
            {
                if(property == null) continue;
                int index = material.shader.FindPropertyIndex(property.name);
                if(index < 0) continue;

                switch(property.type)
                {
                    case MaterialProperty.PropType.Color:
                    case MaterialProperty.PropType.Vector:
                        property.vectorValue = material.shader.GetPropertyDefaultVectorValue(index);
                        break;
                    case MaterialProperty.PropType.Float:
                    case MaterialProperty.PropType.Range:
#if UNITY_2021_1_OR_NEWER
                    case MaterialProperty.PropType.Int:
#endif
                        property.floatValue = material.shader.GetPropertyDefaultFloatValue(index);
                        break;
                    case MaterialProperty.PropType.Texture:
                        property.textureValue = null;
                        break;
                    }
            }
            m_MaterialEditor.PropertiesChanged();
        }

        protected override void ReplaceToCustomShaders()
        {
            int algorithm = currentShaderFamilyAlgorithm;
            lts         = SSRTShaderFamily.FindShader(algorithm, "lilToon");
            ltsc        = SSRTShaderFamily.FindShader(algorithm, "Cutout");
            ltst        = SSRTShaderFamily.FindShader(algorithm, "Transparent");
            ltsot       = SSRTShaderFamily.FindShader(algorithm, "OnePassTransparent");
            ltstt       = SSRTShaderFamily.FindShader(algorithm, "TwoPassTransparent");

            ltso        = SSRTShaderFamily.FindShader(algorithm, "OpaqueOutline");
            ltsco       = SSRTShaderFamily.FindShader(algorithm, "CutoutOutline");
            ltsto       = SSRTShaderFamily.FindShader(algorithm, "TransparentOutline");
            ltsoto      = SSRTShaderFamily.FindShader(algorithm, "OnePassTransparentOutline");
            ltstto      = SSRTShaderFamily.FindShader(algorithm, "TwoPassTransparentOutline");

            ltsoo       = SSRTShaderFamily.FindShader(algorithm, "[Optional] OutlineOnly/Opaque");
            ltscoo      = SSRTShaderFamily.FindShader(algorithm, "[Optional] OutlineOnly/Cutout");
            ltstoo      = SSRTShaderFamily.FindShader(algorithm, "[Optional] OutlineOnly/Transparent");

            ltstess     = SSRTShaderFamily.FindShader(algorithm, "Tessellation/Opaque");
            ltstessc    = SSRTShaderFamily.FindShader(algorithm, "Tessellation/Cutout");
            ltstesst    = SSRTShaderFamily.FindShader(algorithm, "Tessellation/Transparent");
            ltstessot   = SSRTShaderFamily.FindShader(algorithm, "Tessellation/OnePassTransparent");
            ltstesstt   = SSRTShaderFamily.FindShader(algorithm, "Tessellation/TwoPassTransparent");

            ltstesso    = SSRTShaderFamily.FindShader(algorithm, "Tessellation/OpaqueOutline");
            ltstessco   = SSRTShaderFamily.FindShader(algorithm, "Tessellation/CutoutOutline");
            ltstessto   = SSRTShaderFamily.FindShader(algorithm, "Tessellation/TransparentOutline");
            ltstessoto  = SSRTShaderFamily.FindShader(algorithm, "Tessellation/OnePassTransparentOutline");
            ltstesstto  = SSRTShaderFamily.FindShader(algorithm, "Tessellation/TwoPassTransparentOutline");

            ltsl        = SSRTShaderFamily.FindShader(algorithm, "lilToonLite");
            ltslc       = SSRTShaderFamily.FindShader(algorithm, "Lite/Cutout");
            ltslt       = SSRTShaderFamily.FindShader(algorithm, "Lite/Transparent");
            ltslot      = SSRTShaderFamily.FindShader(algorithm, "Lite/OnePassTransparent");
            ltsltt      = SSRTShaderFamily.FindShader(algorithm, "Lite/TwoPassTransparent");

            ltslo       = SSRTShaderFamily.FindShader(algorithm, "Lite/OpaqueOutline");
            ltslco      = SSRTShaderFamily.FindShader(algorithm, "Lite/CutoutOutline");
            ltslto      = SSRTShaderFamily.FindShader(algorithm, "Lite/TransparentOutline");
            ltsloto     = SSRTShaderFamily.FindShader(algorithm, "Lite/OnePassTransparentOutline");
            ltsltto     = SSRTShaderFamily.FindShader(algorithm, "Lite/TwoPassTransparentOutline");

            ltsref      = SSRTShaderFamily.FindShader(algorithm, "Refraction");
            ltsrefb     = SSRTShaderFamily.FindShader(algorithm, "RefractionBlur");
            ltsfur      = SSRTShaderFamily.FindShader(algorithm, "Fur");
            ltsfurc     = SSRTShaderFamily.FindShader(algorithm, "FurCutout");
            ltsfurtwo   = SSRTShaderFamily.FindShader(algorithm, "FurTwoPass");
            ltsfuro     = SSRTShaderFamily.FindShader(algorithm, "[Optional] FurOnly/Transparent");
            ltsfuroc    = SSRTShaderFamily.FindShader(algorithm, "[Optional] FurOnly/Cutout");
            ltsfurotwo  = SSRTShaderFamily.FindShader(algorithm, "[Optional] FurOnly/TwoPass");
            ltsgem      = SSRTShaderFamily.FindShader(algorithm, "Gem");
            ltsfs       = SSRTShaderFamily.FindShader(algorithm, "[Optional] FakeShadow");

            ltsover     = SSRTShaderFamily.FindShader(algorithm, "[Optional] Overlay");
            ltsoover    = SSRTShaderFamily.FindShader(algorithm, "[Optional] OverlayOnePass");
            ltslover    = SSRTShaderFamily.FindShader(algorithm, "[Optional] LiteOverlay");
            ltsloover   = SSRTShaderFamily.FindShader(algorithm, "[Optional] LiteOverlayOnePass");

            ltsm        = SSRTShaderFamily.FindShader(algorithm, "lilToonMulti");
            ltsmo       = SSRTShaderFamily.FindShader(algorithm, "MultiOutline");
            ltsmref     = SSRTShaderFamily.FindShader(algorithm, "MultiRefraction");
            ltsmfur     = SSRTShaderFamily.FindShader(algorithm, "MultiFur");
            ltsmgem     = SSRTShaderFamily.FindShader(algorithm, "MultiGem");
        }

        internal static bool PrepareAvatarAO(Material copy, out bool changed)
        {
            changed = !SSRTShaderFamily.IsLilSSRTMaterial(copy);
            int queue = lilMaterialUtils.GetTrueRenderQueue(copy);
            if(changed)
                new lilSSRTInspector { currentShaderFamilyAlgorithm = -1 }.ConvertMaterialToCustomShader(copy);
            if(!SSRTShaderFamily.IsLilSSRTMaterial(copy)) return false;

            string suffix = SSRTShaderFamily.GetShaderSuffix(copy.shader.name);
            bool multi = suffix == "lilToonMulti" || suffix == "MultiOutline";
            bool supported = SSRTShaderFamily.SupportsAOTessellation(copy) || suffix == "lilToonLite"
                || (suffix != null && (suffix.StartsWith("Lite/") || suffix.StartsWith("Tessellation/")))
                || (multi && copy.GetFloat("_TransparentMode") <= 2);
            if(!supported) return false;
            changed |= SSRTLegacyMaterialMigration.Migrate(copy);
            if(!SSRTToggleUtility.IsEnabled(copy, "_LilSSRTAO"))
            {
                copy.SetFloat("_LilSSRTAO", 1);
                changed = true;
            }
            changed |= SSRTMaterialVariants.Sync(copy, true, false);
            copy.renderQueue = queue;
            return true;
        }

        [MenuItem("Assets/lilSSRT/Convert material to lilSSRT", false, 1100)]
        private static void ConvertMaterialToCustomShaderMenu()
        {
            if(Selection.objects.Length == 0) return;
            var inspector = new lilSSRTInspector();
            for(int i = 0; i < Selection.objects.Length; i++)
            {
                if(Selection.objects[i] is Material material)
                {
                    SSRTLegacyMaterialMigration.Migrate(material);
                    inspector.currentShaderFamilyAlgorithm = SSRTShaderFamily.GetMaterialAlgorithm(material);
                    inspector.ConvertMaterialToCustomShader(material);
                    SSRTShaderFamily.ApplyToMaterial(material, true);
                    SSRTMaterialVariants.Sync(material, true, true);
                }
            }
        }
    }
}
#endif
