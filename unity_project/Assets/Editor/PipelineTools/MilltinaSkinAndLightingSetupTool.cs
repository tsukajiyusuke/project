#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static class MilltinaSkinAndLightingSetupTool
    {
        private const string ScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        private const string MilltinaMatDir = "Assets/GameCharacters/Milltina/Materials";
        private const string LibreSkinDir = MilltinaMatDir + "/LibreSkin";
        private const string LibreBodyMatPath = LibreSkinDir + "/milltina_material/milltina_body.mat";
        private const string LibreFaceMatPath = LibreSkinDir + "/milltina_material/milltina_face.mat";

        private const string OriginalBodyTexPath = MilltinaMatDir + "/Texture/Milltina_Body.png";
        private const string EyeColorMaskPath = MilltinaMatDir + "/Mask/Milltina_Eye_ColorMask.png";
        private const string FaceMatcapMaskPath = MilltinaMatDir + "/Mask/Milltina_Face_Matcap_Mask.png";
        private const string LibreNormalPath = LibreSkinDir + "/normal.png";
        private const string LibreMatCap1Path = LibreSkinDir + "/matcap1.png";
        private const string LibreMatCap2Path = LibreSkinDir + "/matcap2.png";

        private const string SsrtTexDir = "Assets/MeltzzZ/lilSSRT/Tex";
        private const string RtPosXPath = SsrtTexDir + "/+X.renderTexture";
        private const string RtNegXPath = SsrtTexDir + "/-X.renderTexture";
        private const string RtPosZPath = SsrtTexDir + "/+Z.renderTexture";
        private const string RtNegZPath = SsrtTexDir + "/-Z.renderTexture";
        private const string RtNegYPath = SsrtTexDir + "/-Y.renderTexture";

        private const string ShaderGpzSsrt = "GPZ_lilSSRT/lilToon";
        private const string ShaderSsrtOpaque = "lilSSRT/RTAO/lilToon";
        private const string ShaderSsrtOpaqueOutline = "Hidden/lilSSRT/RTAO/OpaqueOutline";
        private const string ShaderSsrtTrans = "Hidden/lilSSRT/RTAO/Transparent";
        private const string ShaderSsrtTransOutline = "Hidden/lilSSRT/RTAO/TransparentOutline";

        [MenuItem("Tools/VR Pipeline/Apply Milltina LibreSkin + lilSSRT")]
        public static void ApplyInteractive()
        {
            ApplyAndVerify(diagnoseOnly: false);
        }

        public static void ApplyBatch()
        {
            bool ok = ApplyAndVerify(diagnoseOnly: false);
            if (!ok) EditorApplication.Exit(1);
        }

        public static void DiagnoseBatch()
        {
            bool ok = ApplyAndVerify(diagnoseOnly: true);
            if (!ok) EditorApplication.Exit(1);
        }

        private static bool ApplyAndVerify(bool diagnoseOnly)
        {
            var errors = new List<string>();
            var notes = new List<string>();

            if (!diagnoseOnly)
            {
                ConfigureTextureImporters();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            // Verify shaders exist and compile cleanly
            var shGpzSsrt = Shader.Find(ShaderGpzSsrt);
            var shSsrtOpaque = Shader.Find(ShaderSsrtOpaque);
            var shSsrtO = Shader.Find(ShaderSsrtOpaqueOutline);
            var shSsrtT = Shader.Find(ShaderSsrtTrans);
            var shSsrtTO = Shader.Find(ShaderSsrtTransOutline);

            CheckShader(shGpzSsrt, ShaderGpzSsrt, errors);
            CheckShader(shSsrtOpaque, ShaderSsrtOpaque, errors);
            CheckShader(shSsrtO, ShaderSsrtOpaqueOutline, errors);
            CheckShader(shSsrtT, ShaderSsrtTrans, errors);
            CheckShader(shSsrtTO, ShaderSsrtTransOutline, errors);

            // Load original body texture, eye color mask, face matcap mask, LibreSkin matcaps, and bounce RTs
            var bodyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(OriginalBodyTexPath);
            var eyeColorMask = AssetDatabase.LoadAssetAtPath<Texture2D>(EyeColorMaskPath);
            var faceMatcapMask = AssetDatabase.LoadAssetAtPath<Texture2D>(FaceMatcapMaskPath);
            var libreMatCap1 = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreMatCap1Path);
            var libreMatCap2 = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreMatCap2Path);

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosXPath);
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegXPath);
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosZPath);
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegZPath);
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegYPath);

            if (bodyTex == null) errors.Add("Missing " + OriginalBodyTexPath);
            if (faceMatcapMask == null) errors.Add("Missing " + FaceMatcapMaskPath);
            if (libreMatCap1 == null) errors.Add("Missing " + LibreMatCap1Path);
            if (libreMatCap2 == null) errors.Add("Missing " + LibreMatCap2Path);
            if (rtPosX == null || rtNegX == null || rtPosZ == null || rtNegZ == null || rtNegY == null)
                errors.Add("Missing one or more lilSSRT bounce RenderTextures under " + SsrtTexDir);

            var libreBodyMat = AssetDatabase.LoadAssetAtPath<Material>(LibreBodyMatPath);
            var libreFaceMat = AssetDatabase.LoadAssetAtPath<Material>(LibreFaceMatPath);
            if (libreBodyMat == null) errors.Add("Missing " + LibreBodyMatPath);
            if (libreFaceMat == null) errors.Add("Missing " + LibreFaceMatPath);

            var matBody = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Body.mat");
            var matFace = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face.mat");
            var matFaceAlpha = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face_Alpha.mat");
            var matHair = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Hair.mat");
            var matHairAlpha = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Hair_Alpha.mat");
            var matCostumeBlack = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Costume_Black.mat");
            var matCostumeWhite = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Costume_white.mat");

            if (matBody == null || matFace == null || matFaceAlpha == null || matHair == null ||
                matHairAlpha == null || matCostumeBlack == null || matCostumeWhite == null)
            {
                errors.Add("Missing one or more target Milltina materials under " + MilltinaMatDir);
            }

            if (errors.Count == 0 && !diagnoseOnly)
            {
                // 1. Milltina_Body: GPZ + lilSSRT merged shader + libre_skinmaterial body + original Milltina_Body.png
                // Disable GPZ's own screen-space AO/CS so AO is unified on lilSSRT without double-darkening the body
                // (GPZ breast dent/touch/squish/occ/rod remain enabled).
                matBody.shader = shGpzSsrt;
                CopyLibreSkinProperties(libreBodyMat, matBody, isFace: false);
                matBody.SetTexture("_MainTex", bodyTex);
                if (matBody.HasProperty("_BaseMap")) matBody.SetTexture("_BaseMap", bodyTex);
                if (matBody.HasProperty("_BaseColorMap")) matBody.SetTexture("_BaseColorMap", bodyTex);
                SetFloatIfPresent(matBody, "_GPZ_AOEnable", 0f);
                SetFloatIfPresent(matBody, "_GPZ_CSEnable", 0f);
                ApplySsrtSettings(matBody, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.55f, 0.34f, 0.30f, 1f),
                    aoStrength: 0.9f, aoRadius: 0.008f, bounceStrength: 0.45f,
                    aoMask: null, bounceMask: null);
                SyncSsrtStandardKeywords(matBody);
                EditorUtility.SetDirty(matBody);

                // 2. Milltina_Face: lilSSRT/RTAO/lilToon (no outline) + libre_skinmaterial face
                // Gently apply skin-masked LibreSkin matcap1/matcap2 (using Milltina_Face_Matcap_Mask so eyes/brows/mouth stay crisp)
                // and align RimShade & subtle neck-match tint so Face and Body blend seamlessly.
                Texture prevFaceTex = matFace.GetTexture("_MainTex");
                Texture prevEyeMask = matFace.HasProperty("_MainColorAdjustMask") ? matFace.GetTexture("_MainColorAdjustMask") : null;
                if (prevEyeMask == null) prevEyeMask = eyeColorMask;

                matFace.shader = shSsrtOpaque;
                CopyLibreSkinProperties(libreFaceMat, matFace, isFace: true);
                if (prevFaceTex != null)
                {
                    matFace.SetTexture("_MainTex", prevFaceTex);
                    if (matFace.HasProperty("_BaseMap")) matFace.SetTexture("_BaseMap", prevFaceTex);
                    if (matFace.HasProperty("_BaseColorMap")) matFace.SetTexture("_BaseColorMap", prevFaceTex);
                }
                if (prevEyeMask != null && matFace.HasProperty("_MainColorAdjustMask"))
                    matFace.SetTexture("_MainColorAdjustMask", prevEyeMask);

                // Skin-only MatCap1 (soft multiply matching Body) & MatCap2 (soft sheen) masked to face skin only
                SetColorIfPresent(matFace, "_Color", new Color(1.00f, 0.975f, 0.970f, 1f));
                SetFloatIfPresent(matFace, "_RimShadeBorder", 0.62f);
                SetFloatIfPresent(matFace, "_RimShadeFresnelPower", 1.20f);
                SetFloatIfPresent(matFace, "_RimShadeNormalStrength", 1.0f);

                SetFloatIfPresent(matFace, "_UseMatCap", 1f);
                if (matFace.HasProperty("_MatCapTex")) matFace.SetTexture("_MatCapTex", libreMatCap1);
                if (matFace.HasProperty("_MatCapBlendMask")) matFace.SetTexture("_MatCapBlendMask", faceMatcapMask);
                SetColorIfPresent(matFace, "_MatCapColor", new Color(1f, 1f, 1f, 0.24f));
                SetFloatIfPresent(matFace, "_MatCapBlend", 1f);
                SetFloatIfPresent(matFace, "_MatCapBlendMode", 3f); // Multiply
                SetFloatIfPresent(matFace, "_MatCapLod", 8.43f);
                SetFloatIfPresent(matFace, "_MatCapShadowMask", 1f);
                SetFloatIfPresent(matFace, "_MatCapPerspective", 1f);
                SetFloatIfPresent(matFace, "_MatCapZRotCancel", 1f);
                SetFloatIfPresent(matFace, "_MatCapVRParallaxStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCapApplyTransparency", 1f);

                SetFloatIfPresent(matFace, "_UseMatCap2nd", 1f);
                if (matFace.HasProperty("_MatCap2ndTex")) matFace.SetTexture("_MatCap2ndTex", libreMatCap2);
                if (matFace.HasProperty("_MatCap2ndBlendMask")) matFace.SetTexture("_MatCap2ndBlendMask", faceMatcapMask);
                SetColorIfPresent(matFace, "_MatCap2ndColor", new Color(1f, 1f, 1f, 0.30f));
                SetFloatIfPresent(matFace, "_MatCap2ndBlend", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndBlendMode", 2f); // Screen
                SetFloatIfPresent(matFace, "_MatCap2ndMainStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndPerspective", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndZRotCancel", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndVRParallaxStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndApplyTransparency", 1f);

                ApplySsrtSettings(matFace, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.55f, 0.34f, 0.30f, 1f),
                    aoStrength: 0.9f, aoRadius: 0.008f, bounceStrength: 0.45f,
                    aoMask: null, bounceMask: null);
                SyncSsrtStandardKeywords(matFace);
                EditorUtility.SetDirty(matFace);

                // 3. Milltina_Face_Alpha: lilSSRT/RTAO/Transparent (no Face AO/Lighting masks)
                matFaceAlpha.shader = shSsrtT;
                ApplySsrtSettings(matFaceAlpha, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.55f, 0.34f, 0.30f, 1f),
                    aoStrength: 0.7f, aoRadius: 0.007f, bounceStrength: 0.35f,
                    aoMask: null, bounceMask: null);
                SyncSsrtStandardKeywords(matFaceAlpha);
                EditorUtility.SetDirty(matFaceAlpha);

                // 4. Hair & Costumes: lilSSRT/RTAO matching render modes
                ApplyStandardSsrtMaterial(matHair, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.32f, 0.25f, 0.28f, 1f), 0.85f, 0.008f, 0.40f);
                ApplyStandardSsrtMaterial(matHairAlpha, shSsrtTO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.32f, 0.25f, 0.28f, 1f), 0.70f, 0.008f, 0.35f);
                ApplyStandardSsrtMaterial(matCostumeBlack, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.18f, 0.18f, 0.20f, 1f), 0.85f, 0.009f, 0.35f);
                ApplyStandardSsrtMaterial(matCostumeWhite, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.45f, 0.45f, 0.50f, 1f), 0.85f, 0.009f, 0.40f);

                AssetDatabase.SaveAssets();

                // 5. Wire VRC-free 5-direction bounce camera rig in MilltinaPlayableScene
                WireBounceRigInScene(rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY, errors, notes);
            }

            // Verification pass (both apply and diagnoseOnly)
            int rigCamCount = VerifySceneAndMaterials(matBody, matFace, matFaceAlpha, matHair, matHairAlpha, matCostumeBlack, matCostumeWhite, errors);

            bool ok = errors.Count == 0;
            string diag = $"SKIN_LIGHTING_DIAG: ok={ok} diagnoseOnly={diagnoseOnly} " +
                          $"bodyShader={(matBody?.shader != null ? matBody.shader.name : "null")} " +
                          $"bodyMainTex={(matBody != null && matBody.GetTexture("_MainTex") != null ? matBody.GetTexture("_MainTex").name : "null")} " +
                          $"bodyGpzMask={(matBody != null && matBody.HasProperty("_GPZ_Mask") && matBody.GetTexture("_GPZ_Mask") != null)} " +
                          $"faceShader={(matFace?.shader != null ? matFace.shader.name : "null")} " +
                          $"faceAoMask={(matFace != null && matFace.HasProperty("_LilSSRTAOMask") && matFace.GetTexture("_LilSSRTAOMask") != null)} " +
                          $"faceBounceMask={(matFace != null && matFace.HasProperty("_FakeBounceMask") && matFace.GetTexture("_FakeBounceMask") != null)} " +
                          $"faceEyeMask={(matFace != null && matFace.HasProperty("_MainColorAdjustMask") && matFace.GetTexture("_MainColorAdjustMask") != null)} " +
                          $"bounceRigCams={rigCamCount} errors={errors.Count}";
            Debug.Log(diag);
            foreach (var e in errors) Debug.LogError("SKIN_LIGHTING_ERR: " + e);
            Debug.Log("RESULT_JSON: {\"ok\":" + (ok ? "true" : "false") + ",\"bounceRigCams\":" + rigCamCount + ",\"errors\":" + errors.Count + "}");
            return ok;
        }

        private static void ConfigureTextureImporters()
        {
            ConfigureImporter(LibreNormalPath, TextureImporterType.NormalMap, srgb: false, maxSize: 4096);
            ConfigureHighQualityMilltinaTextures();
            EnsureHighQualityRenderingSettings();
        }

        private static void ConfigureHighQualityMilltinaTextures()
        {
            string[] textureDirs =
            {
                MilltinaMatDir + "/Texture",
                LibreSkinDir
            };
            foreach (var dir in textureDirs)
            {
                if (!AssetDatabase.IsValidFolder(dir)) continue;
                string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { dir });
                foreach (var g in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(g);
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer == null) continue;
                    bool dirty = false;
                    if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; dirty = true; }
                    if (importer.anisoLevel < 8) { importer.anisoLevel = 8; dirty = true; }
                    bool isSkinPrimary = path.EndsWith("/Milltina_Face.png", StringComparison.OrdinalIgnoreCase) ||
                                         path.EndsWith("/Milltina_Body.png", StringComparison.OrdinalIgnoreCase);
                    if (isSkinPrimary && importer.maxTextureSize < 4096) { importer.maxTextureSize = 4096; dirty = true; }
                    if (dirty) importer.SaveAndReimport();
                }
            }
        }

        private static void EnsureHighQualityRenderingSettings()
        {
            // Keep Editor/Standalone active quality level on Ultra (index 5 = Quality URP Config, 4x MSAA, 10m shadows)
            string[] names = QualitySettings.names;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], "Ultra", StringComparison.OrdinalIgnoreCase))
                {
                    if (QualitySettings.GetQualityLevel() != i)
                        QualitySettings.SetQualityLevel(i, applyExpensiveChanges: true);
                    break;
                }
            }
        }

        private static void ConfigureImporter(string path, TextureImporterType type, bool srgb, int maxSize)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            bool dirty = false;
            if (importer.textureType != type) { importer.textureType = type; dirty = true; }
            if (type != TextureImporterType.NormalMap && importer.sRGBTexture != srgb) { importer.sRGBTexture = srgb; dirty = true; }
            if (importer.maxTextureSize < maxSize) { importer.maxTextureSize = maxSize; dirty = true; }
            if (dirty) importer.SaveAndReimport();
        }

        private static void CheckShader(Shader sh, string expectedName, List<string> errors)
        {
            if (sh == null)
            {
                errors.Add("Shader.Find returned null for: " + expectedName);
                return;
            }
            if (!sh.isSupported)
                errors.Add("Shader not supported on current pipeline: " + expectedName);
            if (ShaderUtil.ShaderHasError(sh))
                errors.Add("Shader has compile error: " + expectedName);
        }

        private static void CopyLibreSkinProperties(Material src, Material dst, bool isFace)
        {
            if (src == null || dst == null) return;

            var skipExact = new HashSet<string>(StringComparer.Ordinal)
            {
                "_MainTex", "_BaseMap", "_BaseColorMap", "_Color", "_MainTexHSVG", "_MainColorAdjustMask",
                "_AlphaMask", "_Cutoff", "_Cull", "_ZWrite", "_ZTest", "_SrcBlend", "_DstBlend",
                "_RenderQueue", "_lilToonVersion"
            };

            bool srcUseBump = src.HasProperty("_UseBumpMap") && src.GetFloat("_UseBumpMap") > 0.5f;
            bool srcUseMatCap = src.HasProperty("_UseMatCap") && src.GetFloat("_UseMatCap") > 0.5f;
            bool srcUseMatCap2 = src.HasProperty("_UseMatCap2nd") && src.GetFloat("_UseMatCap2nd") > 0.5f;
            bool srcUseMain2nd = src.HasProperty("_UseMain2ndTex") && src.GetFloat("_UseMain2ndTex") > 0.5f;

            var so = new SerializedObject(src);
            var savedProps = so.FindProperty("m_SavedProperties");
            if (savedProps == null) return;

            // Floats
            var floats = savedProps.FindPropertyRelative("m_Floats");
            if (floats != null)
            {
                for (int i = 0; i < floats.arraySize; i++)
                {
                    var elem = floats.GetArrayElementAtIndex(i);
                    string name = elem.FindPropertyRelative("first").stringValue;
                    if (ShouldSkipProperty(name, skipExact, isFace)) continue;
                    if (dst.HasProperty(name))
                        dst.SetFloat(name, elem.FindPropertyRelative("second").floatValue);
                }
            }

            // Colors
            var colors = savedProps.FindPropertyRelative("m_Colors");
            if (colors != null)
            {
                for (int i = 0; i < colors.arraySize; i++)
                {
                    var elem = colors.GetArrayElementAtIndex(i);
                    string name = elem.FindPropertyRelative("first").stringValue;
                    if (ShouldSkipProperty(name, skipExact, isFace)) continue;
                    if (dst.HasProperty(name))
                        dst.SetColor(name, elem.FindPropertyRelative("second").colorValue);
                }
            }

            // Clear legacy skin/shading texture slots first so old Milltina textures do not linger when libre_skinmaterial leaves them null
            string[] clearableTexSlots =
            {
                "_BumpMap", "_Bump2ndMap", "_Bump2ndScaleMask",
                "_Main2ndTex", "_Main2ndBlendMask", "_Main3rdTex", "_Main3rdBlendMask",
                "_ShadowColorTex", "_Shadow2ndColorTex", "_Shadow3rdColorTex",
                "_ShadowBorderMask", "_ShadowBlurMask", "_ShadowStrengthMask",
                "_MatCapTex", "_MatCapBlendMask", "_MatCapBumpMap",
                "_MatCap2ndTex", "_MatCap2ndBlendMask", "_MatCap2ndBumpMap",
                "_RimColorTex", "_RimShadeMask",
                "_ReflectionColorTex", "_SmoothnessTex", "_MetallicGlossMap",
                "_GlitterColorTex"
            };
            foreach (var slot in clearableTexSlots)
            {
                if (dst.HasProperty(slot)) dst.SetTexture(slot, null);
            }

            // Textures (explicitly clear stale legacy textures when source leaves them null or disabled)
            var texEnvs = savedProps.FindPropertyRelative("m_TexEnvs");
            if (texEnvs != null)
            {
                for (int i = 0; i < texEnvs.arraySize; i++)
                {
                    var elem = texEnvs.GetArrayElementAtIndex(i);
                    string name = elem.FindPropertyRelative("first").stringValue;
                    if (ShouldSkipProperty(name, skipExact, isFace)) continue;
                    if (!dst.HasProperty(name)) continue;

                    bool featureDisabled =
                        (name == "_BumpMap" && !srcUseBump) ||
                        (name == "_MatCapTex" && !srcUseMatCap) ||
                        (name == "_MatCap2ndTex" && !srcUseMatCap2) ||
                        (name == "_Main2ndTex" && !srcUseMain2nd);

                    var valProp = elem.FindPropertyRelative("second");
                    var texObj = featureDisabled ? null : valProp.FindPropertyRelative("m_Texture").objectReferenceValue as Texture;

                    dst.SetTexture(name, texObj);
                    if (texObj != null)
                    {
                        dst.SetTextureScale(name, valProp.FindPropertyRelative("m_Scale").vector2Value);
                        dst.SetTextureOffset(name, valProp.FindPropertyRelative("m_Offset").vector2Value);
                    }
                }
            }
        }

        private static bool ShouldSkipProperty(string name, HashSet<string> skipExact, bool isFace)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (skipExact.Contains(name)) return true;
            if (name.StartsWith("_GPZ_", StringComparison.Ordinal)) return true;
            if (name.StartsWith("_Uzumore", StringComparison.Ordinal)) return true;
            if (name.StartsWith("_LilSSRT", StringComparison.Ordinal)) return true;
            if (name.StartsWith("_FakeBounce", StringComparison.Ordinal)) return true;
            if (isFace && name.StartsWith("_Outline", StringComparison.Ordinal)) return true;
            return false;
        }

        private static void ApplyStandardSsrtMaterial(
            Material mat, Shader shader,
            RenderTexture rtPosX, RenderTexture rtNegX, RenderTexture rtPosZ, RenderTexture rtNegZ, RenderTexture rtNegY,
            Color aoTint, float aoStrength, float aoRadius, float bounceStrength)
        {
            mat.shader = shader;
            ApplySsrtSettings(mat, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY, aoTint, aoStrength, aoRadius, bounceStrength, null, null);
            SyncSsrtStandardKeywords(mat);
            EditorUtility.SetDirty(mat);
        }

        private static void ApplySsrtSettings(
            Material mat,
            RenderTexture rtPosX, RenderTexture rtNegX, RenderTexture rtPosZ, RenderTexture rtNegZ, RenderTexture rtNegY,
            Color aoTint, float aoStrength, float aoRadius, float bounceStrength,
            Texture2D aoMask, Texture2D bounceMask)
        {
            SetFloatIfPresent(mat, "_LilSSRTAO", 1f);
            SetFloatIfPresent(mat, "_LilSSRTAOAlgorithm", 0f); // RTAO
            SetFloatIfPresent(mat, "_LilSSRTAOQuality", 2f);   // High
            SetFloatIfPresent(mat, "_LilSSRTAOVertexTwoPhase", 0f);
            SetFloatIfPresent(mat, "_LilSSRTAOVertexTessellation", 0f);
            SetFloatIfPresent(mat, "_LilSSRTAOStrength", aoStrength);
            SetFloatIfPresent(mat, "_LilSSRTAOContrast", 1.0f);
            SetFloatIfPresent(mat, "_LilSSRTAORadius", aoRadius);
            SetFloatIfPresent(mat, "_LilSSRTAODenoise", 1.0f);
            SetFloatIfPresent(mat, "_LilSSRTAOSampleJitter", 0.12f);
            SetFloatIfPresent(mat, "_LilSSRTAOUseBandColors", 0f);
            SetColorIfPresent(mat, "_LilSSRTAOSingleColor", aoTint);
            SetColorIfPresent(mat, "_LilSSRTAOColor", aoTint);
            SetFloatIfPresent(mat, "_LilSSRTAOInvertMask", 0f);
            SetFloatIfPresent(mat, "_LilSSRTAOMaskStrength", 1.0f);
            if (mat.HasProperty("_LilSSRTAOMask"))
                mat.SetTexture("_LilSSRTAOMask", aoMask);

            SetFloatIfPresent(mat, "_FakeBounceLight", 1f);
            SetFloatIfPresent(mat, "_FakeBouncePreventBlowout", 1f);
            SetFloatIfPresent(mat, "_FakeBounceStrength", bounceStrength);
            SetFloatIfPresent(mat, "_FakeBounceBlur", 2.0f);
            SetFloatIfPresent(mat, "_FakeBounceBlendMode", 0f); // Add
            SetFloatIfPresent(mat, "_FakeBouncePower", 1.5f);
            SetFloatIfPresent(mat, "_FakeBounceNormalBlend", 0.5f);
            SetColorIfPresent(mat, "_FakeBounceColor", Color.white);
            SetFloatIfPresent(mat, "_FakeBounceInvertMask", 0f);
            SetFloatIfPresent(mat, "_FakeBounceMaskStrength", 1.0f);
            if (mat.HasProperty("_FakeBounceMask"))
                mat.SetTexture("_FakeBounceMask", bounceMask);

            if (mat.HasProperty("_FakeBounceTexRight")) mat.SetTexture("_FakeBounceTexRight", rtPosX);
            if (mat.HasProperty("_FakeBounceTexLeft")) mat.SetTexture("_FakeBounceTexLeft", rtNegX);
            if (mat.HasProperty("_FakeBounceTexFront")) mat.SetTexture("_FakeBounceTexFront", rtPosZ);
            if (mat.HasProperty("_FakeBounceTexBack")) mat.SetTexture("_FakeBounceTexBack", rtNegZ);
            if (mat.HasProperty("_FakeBounceTexDown")) mat.SetTexture("_FakeBounceTexDown", rtNegY);
        }

        private static void SyncSsrtStandardKeywords(Material mat)
        {
            if (mat == null) return;
            bool aoOn = mat.HasProperty("_LilSSRTAO") && Mathf.RoundToInt(mat.GetFloat("_LilSSRTAO")) != 0;
            bool hasAoMask = mat.HasProperty("_LilSSRTAOMask") && mat.GetTexture("_LilSSRTAOMask") != null;
            bool bounceOn = mat.HasProperty("_FakeBounceLight") && Mathf.RoundToInt(mat.GetFloat("_FakeBounceLight")) != 0;
            bool debugOn = mat.HasProperty("_LilSSRTAODebugMode") && Mathf.RoundToInt(mat.GetFloat("_LilSSRTAODebugMode")) != 0;
            int alg = mat.HasProperty("_LilSSRTAOAlgorithm") ? Mathf.RoundToInt(mat.GetFloat("_LilSSRTAOAlgorithm")) : 0;

            SetKw(mat, "LILSSRT_EVAL_VERTEX", false);
            SetKw(mat, "LILSSRT_DYN_VERTEX_ONLY", false);
            SetKw(mat, "LILSSRT_DYN_ADAPTIVE_ONLY", false);
            SetKw(mat, "LILSSRT_DYN_RTAO_ONLY", aoOn && alg == 0);
            SetKw(mat, "LILSSRT_DYN_GTAO_ONLY", aoOn && alg == 1);
            SetKw(mat, "LILSSRT_DYN_PATCH_ONLY", aoOn && alg == 5);
            SetKw(mat, "LILSSRT_AO_MASK", aoOn && hasAoMask);
            SetKw(mat, "LILSSRT_FAKE_BOUNCE", bounceOn);
            SetKw(mat, "LILSSRT_AO_DEBUG", debugOn);
        }

        private static void SetKw(Material mat, string kw, bool enabled)
        {
            if (enabled) mat.EnableKeyword(kw);
            else mat.DisableKeyword(kw);
        }

        public static LilSSRTBounceCameraRig EnsureBounceRigInActiveScene(GameObject milltinaRoot)
        {
            if (milltinaRoot == null) return null;
            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosXPath);
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegXPath);
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosZPath);
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegZPath);
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegYPath);
            if (rtPosX == null || rtNegX == null || rtPosZ == null || rtNegZ == null || rtNegY == null)
                return null;

            var existingRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
            GameObject rigGo = existingRig != null ? existingRig.gameObject : new GameObject("LilSSRTBounceRig");
            rigGo.name = "LilSSRTBounceRig";
            var rig = rigGo.GetComponent<LilSSRTBounceCameraRig>();
            if (rig == null) rig = rigGo.AddComponent<LilSSRTBounceCameraRig>();

            var anim = milltinaRoot.GetComponentInChildren<Animator>();
            Transform chest = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Chest) : null;
            if (chest == null && anim != null && anim.isHuman)
                chest = anim.GetBoneTransform(HumanBodyBones.Spine);
            if (chest == null)
                chest = milltinaRoot.transform;

            rig.anchorTransform = chest;
            rig.texPosX = rtPosX;
            rig.texNegX = rtNegX;
            rig.texPosZ = rtPosZ;
            rig.texNegZ = rtNegZ;
            rig.texNegY = rtNegY;
            rig.EnsureCameras();
            return rig;
        }

        private static GameObject FindMilltinaRootInScene()
        {
            var go = GameObject.Find("Milltina_Playable") ?? GameObject.Find("Milltina_Base") ?? GameObject.Find("Milltina");
            if (go != null) return go;
            var anims = UnityEngine.Object.FindObjectsByType<Animator>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var a in anims)
            {
                if (a != null && a.isHuman && a.gameObject.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0)
                    return a.gameObject;
            }
            return anims.FirstOrDefault(a => a != null && a.isHuman)?.gameObject;
        }

        private static void WireBounceRigInScene(
            RenderTexture rtPosX, RenderTexture rtNegX, RenderTexture rtPosZ, RenderTexture rtNegZ, RenderTexture rtNegY,
            List<string> errors, List<string> notes)
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                errors.Add("Could not open scene: " + ScenePath);
                return;
            }

            var milltina = FindMilltinaRootInScene();
            if (milltina == null)
            {
                errors.Add("Could not find Milltina GameObject in " + ScenePath);
                return;
            }

            var rig = EnsureBounceRigInActiveScene(milltina);
            if (rig == null)
            {
                errors.Add("Failed to wire LilSSRTBounceRig in " + ScenePath);
                return;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            notes.Add("Wired LilSSRTBounceRig for " + milltina.name + " anchored to " + (rig.anchorTransform != null ? rig.anchorTransform.name : "null"));
        }

        private static int VerifySceneAndMaterials(
            Material matBody, Material matFace, Material matFaceAlpha,
            Material matHair, Material matHairAlpha, Material matCostumeBlack, Material matCostumeWhite,
            List<string> errors)
        {
            var allMats = new[] { matBody, matFace, matFaceAlpha, matHair, matHairAlpha, matCostumeBlack, matCostumeWhite };
            foreach (var m in allMats)
            {
                if (m == null) continue;
                if (m.shader == null) { errors.Add(m.name + ": shader is null"); continue; }
                if (!m.shader.isSupported || ShaderUtil.ShaderHasError(m.shader))
                    errors.Add(m.name + ": shader error or unsupported (" + m.shader.name + ")");
                if (m.GetFloat("_LilSSRTAO") < 0.5f)
                    errors.Add(m.name + ": _LilSSRTAO not enabled");
                if (m.GetFloat("_FakeBounceLight") < 0.5f || !m.IsKeywordEnabled("LILSSRT_FAKE_BOUNCE"))
                    errors.Add(m.name + ": FakeBounce not enabled or keyword missing");
                if (m.GetTexture("_FakeBounceTexRight") == null || m.GetTexture("_FakeBounceTexDown") == null)
                    errors.Add(m.name + ": FakeBounce RenderTextures missing");
            }

            if (matBody != null)
            {
                if (matBody.shader == null || matBody.shader.name != ShaderGpzSsrt)
                    errors.Add("Milltina_Body shader mismatch: " + (matBody.shader != null ? matBody.shader.name : "null"));
                if (matBody.GetTexture("_MainTex") == null || matBody.GetTexture("_MainTex").name != "Milltina_Body")
                    errors.Add("Milltina_Body _MainTex is not original Milltina_Body");
                if (!matBody.HasProperty("_GPZ_Mask") || matBody.GetTexture("_GPZ_Mask") == null)
                    errors.Add("Milltina_Body lost _GPZ_Mask");
                if (matBody.GetTexture("_BumpMap") == null || matBody.GetTexture("_MatCapTex") == null || matBody.GetTexture("_ShadowBorderMask") == null)
                    errors.Add("Milltina_Body missing LibreSkin texture (_BumpMap/_MatCapTex/_ShadowBorderMask)");
                if (matBody.HasProperty("_GPZ_AOEnable") && matBody.GetFloat("_GPZ_AOEnable") > 0.5f)
                    errors.Add("Milltina_Body still has duplicate _GPZ_AOEnable=1");
                if (matBody.HasProperty("_GPZ_CSEnable") && matBody.GetFloat("_GPZ_CSEnable") > 0.5f)
                    errors.Add("Milltina_Body still has duplicate _GPZ_CSEnable=1");
            }

            if (matFace != null)
            {
                if (matFace.shader == null || matFace.shader.name != ShaderSsrtOpaque)
                    errors.Add("Milltina_Face shader mismatch: " + (matFace.shader != null ? matFace.shader.name : "null"));
                if (matFace.GetTexture("_SmoothnessTex") == null || matFace.GetTexture("_SmoothnessTex").name != "noiz")
                    errors.Add("Milltina_Face missing LibreSkin _SmoothnessTex (noiz)");
                if (matFace.GetFloat("_UseMatCap") < 0.5f || matFace.GetTexture("_MatCapTex") == null || matFace.GetTexture("_MatCapBlendMask") == null)
                    errors.Add("Milltina_Face missing skin-masked MatCap1");
                if (matFace.GetFloat("_UseMatCap2nd") < 0.5f || matFace.GetTexture("_MatCap2ndTex") == null || matFace.GetTexture("_MatCap2ndBlendMask") == null)
                    errors.Add("Milltina_Face missing skin-masked MatCap2");
                if (matFace.GetTexture("_LilSSRTAOMask") != null || matFace.IsKeywordEnabled("LILSSRT_AO_MASK"))
                    errors.Add("Milltina_Face still has _LilSSRTAOMask or LILSSRT_AO_MASK enabled");
                if (matFace.GetTexture("_FakeBounceMask") != null)
                    errors.Add("Milltina_Face still has _FakeBounceMask assigned");
                if (!matFace.HasProperty("_MainColorAdjustMask") || matFace.GetTexture("_MainColorAdjustMask") == null)
                    errors.Add("Milltina_Face lost Tab 2 Eye Color Mask (_MainColorAdjustMask)");
            }

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            int camCount = 0;
            if (scene.IsValid())
            {
                var rigs = UnityEngine.Object.FindObjectsByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                if (rigs.Length != 1)
                {
                    errors.Add("Expected 1 LilSSRTBounceCameraRig in scene, found " + rigs.Length);
                }
                else
                {
                    var rig = rigs[0];
                    camCount = rig.DirectionCameras != null ? rig.DirectionCameras.Count(c => c != null && c.targetTexture != null) : 0;
                    if (camCount != 5) errors.Add("LilSSRTBounceCameraRig valid camera count != 5: " + camCount);
                    if (rig.anchorTransform == null) errors.Add("LilSSRTBounceCameraRig anchorTransform is null");
                }
            }
            return camCount;
        }

        private static void SetFloatIfPresent(Material mat, string name, float val)
        {
            if (mat.HasProperty(name)) mat.SetFloat(name, val);
        }

        private static void SetColorIfPresent(Material mat, string name, Color val)
        {
            if (mat.HasProperty(name)) mat.SetColor(name, val);
        }
    }
}
#endif
