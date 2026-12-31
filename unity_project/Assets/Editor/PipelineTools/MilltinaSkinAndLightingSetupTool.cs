#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class MilltinaSkinAndLightingSetupTool
    {
        private const string ScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
        private const string MilltinaMatDir = "Assets/GameCharacters/Milltina/Materials";
        private const string LibreSkinDir = MilltinaMatDir + "/LibreSkin";
        private const string LibreBodyMatPath = LibreSkinDir + "/milltina_material/milltina_body.mat";
        private const string LibreFaceMatPath = LibreSkinDir + "/milltina_material/milltina_face.mat";

        private const string OriginalBodyTexPath = MilltinaMatDir + "/Texture/Milltina_Body.png";
        private const string CompositedBodyTexPath = MilltinaMatDir + "/Texture/Milltina_Body_LibreComposited.png";
        private const string BodyPinkTexPath = MilltinaMatDir + "/Texture/Milltina_Pink.png";
        private const string EyeColorMaskPath = MilltinaMatDir + "/Mask/Milltina_Eye_ColorMask.png";
        private const string FaceMatcapMaskPath = MilltinaMatDir + "/Mask/Milltina_Face_Matcap_Mask.png";
        private const string FaceAoMaskPath = MilltinaMatDir + "/Mask/Milltina_FaceAOMask.png";
        private const string FaceLightingMaskPath = MilltinaMatDir + "/Mask/Milltina_FaceLightingMask.png";
        private const string SolidWhiteTexPath = MilltinaMatDir + "/Mask/Milltina_SolidWhite4x4.png";
        private const string LibreNormalPath = LibreSkinDir + "/normal.png";
        private const string LibreMatCap1Path = LibreSkinDir + "/matcap1.png";
        private const string LibreMatCap2Path = LibreSkinDir + "/matcap2.png";

        private const string RtPosXPath = "Assets/MeltzzZ/lilSSRT/Tex/+X.renderTexture";
        private const string RtNegXPath = "Assets/MeltzzZ/lilSSRT/Tex/-X.renderTexture";
        private const string RtPosZPath = "Assets/MeltzzZ/lilSSRT/Tex/+Z.renderTexture";
        private const string RtNegZPath = "Assets/MeltzzZ/lilSSRT/Tex/-Z.renderTexture";
        private const string RtNegYPath = "Assets/MeltzzZ/lilSSRT/Tex/-Y.renderTexture";

        // Milltina_Body uses merged GPZ_lilSSRT/lilToon (GPZ + lilSSRT RTAO + Fake Bounce);
        // Face, Hair, and Costumes use lilSSRT (opaque RTAO + Fake Bounce; transparent overlays Fake Bounce only for RTX 50 safety)
        private const string ShaderGpzSsrt = "GPZ_lilSSRT/lilToon";
        private const string ShaderSsrtOpaque = "lilSSRT/RTAO/lilToon";
        private const string ShaderSsrtOpaqueOutline = "Hidden/lilSSRT/RTAO/OpaqueOutline";
        private const string ShaderSsrtTrans = "Hidden/lilSSRT/Transparent";
        private const string ShaderSsrtTransOutline = "Hidden/lilSSRT/TransparentOutline";
        private const string ShaderBakedRoomShadow = "VRGame/URP/BakedRoomShadowReceiver";

        private const string RealisticVolumeProfilePath = "Assets/Settings/MilltinaRealisticVolumeProfile.asset";
        private const string BedroomReflectionExrPath = "Assets/GameMaps/ModernBedroom/ModernBedroom_ReflectionCubemap.exr";
        private const string ModernBedroomMaterialsDir = "Assets/GameMaps/ModernBedroom/Materials";

        // Skin micro-normal strengths (-30% from realistic-lighting baseline: Body 0.65 -> 0.455, Face 0.24 -> 0.168)
        private const float TargetBodyBumpScale = 0.455f;
        private const float TargetFaceBump2ndScale = 0.168f;

        [MenuItem("Tools/VR Pipeline/Apply Milltina LibreSkin + GPZ_lilSSRT")]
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

        [MenuItem("Tools/VR Pipeline/Apply Milltina Body Main2nd Pink")]
        public static void ApplyBodyMain2ndPinkInteractive()
        {
            ApplyBodyMain2ndPinkInternal();
        }

        public static void ApplyBodyMain2ndPinkBatch()
        {
            bool ok = ApplyBodyMain2ndPinkInternal();
            if (!ok) EditorApplication.Exit(1);
        }

        private static bool ApplyBodyMain2ndPinkInternal()
        {
            AssetDatabase.ImportAsset(BodyPinkTexPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(BodyPinkTexPath) as TextureImporter;
            if (importer != null)
            {
                bool dirty = false;
                if (importer.textureType != TextureImporterType.Default) { importer.textureType = TextureImporterType.Default; dirty = true; }
                if (!importer.sRGBTexture) { importer.sRGBTexture = true; dirty = true; }
                if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; dirty = true; }
                if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; dirty = true; }
                if (importer.anisoLevel < 8) { importer.anisoLevel = 8; dirty = true; }
                if (importer.maxTextureSize < 4096) { importer.maxTextureSize = 4096; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }

            var bodyPinkTex = AssetDatabase.LoadAssetAtPath<Texture2D>(BodyPinkTexPath);
            var matBody = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Body.mat");
            if (bodyPinkTex == null || matBody == null)
            {
                Debug.LogError($"SKIN_BODY_MAIN2ND_ERR: Missing asset bodyPinkTex={bodyPinkTex != null} matBody={matBody != null}");
                return false;
            }

            ApplyBodyMain2ndPinkProperties(matBody, bodyPinkTex);
            EditorUtility.SetDirty(matBody);
            AssetDatabase.SaveAssets();

            bool ok = matBody.GetFloat("_UseMain2ndTex") > 0.5f &&
                      matBody.GetTexture("_Main2ndTex") == bodyPinkTex &&
                      matBody.GetTexture("_Main2ndBlendMask") == null &&
                      Mathf.RoundToInt(matBody.GetFloat("_Main2ndTexBlendMode")) == 3 &&
                      Mathf.Abs(matBody.GetColor("_Color2nd").a - 1.0f) < 0.01f &&
                      matBody.GetFloat("_UseMain3rdTex") < 0.5f;

            Debug.Log(
                $"SKIN_BODY_MAIN2ND_DIAG: ok={ok} tex={bodyPinkTex.name}({bodyPinkTex.width}x{bodyPinkTex.height}) " +
                $"use2nd={matBody.GetFloat("_UseMain2ndTex"):F0} blendMode={matBody.GetFloat("_Main2ndTexBlendMode"):F0} " +
                $"color2nd={matBody.GetColor("_Color2nd")} use3rd={matBody.GetFloat("_UseMain3rdTex"):F0}");
            Debug.Log($"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"main2ndTex\":\"{bodyPinkTex.name}\",\"blendMode\":3,\"alpha\":1.0}}");
            return ok;
        }

        private static void ApplyBodyMain2ndPinkProperties(Material matBody, Texture2D bodyPinkTex)
        {
            if (matBody == null || bodyPinkTex == null) return;
            SetFloatIfPresent(matBody, "_UseMain2ndTex", 1f);
            if (matBody.HasProperty("_Main2ndTex"))
            {
                matBody.SetTexture("_Main2ndTex", bodyPinkTex);
                matBody.SetTextureScale("_Main2ndTex", Vector2.one);
                matBody.SetTextureOffset("_Main2ndTex", Vector2.zero);
            }
            if (matBody.HasProperty("_Main2ndBlendMask"))
                matBody.SetTexture("_Main2ndBlendMask", null);
            SetFloatIfPresent(matBody, "_Main2ndTexBlendMode", 3f); // Multiply
            SetFloatIfPresent(matBody, "_Main2ndEnableLighting", 1f);
            SetColorIfPresent(matBody, "_Color2nd", Color.white);   // RGBA (1, 1, 1, 1)
            SetFloatIfPresent(matBody, "_UseMain3rdTex", 0f);
            if (matBody.HasProperty("_Main3rdTex"))
                matBody.SetTexture("_Main3rdTex", null);
        }

        [MenuItem("Tools/VR Pipeline/Apply Milltina Skin Normal Strength")]
        public static void ApplySkinNormalStrengthInteractive()
        {
            ApplySkinNormalStrengthInternal();
        }

        public static void ApplySkinNormalStrengthBatch()
        {
            bool ok = ApplySkinNormalStrengthInternal();
            if (!ok) EditorApplication.Exit(1);
        }

        private static bool ApplySkinNormalStrengthInternal()
        {
            var matBody = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Body.mat");
            var matFace = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face.mat");
            if (matBody == null || matFace == null)
            {
                Debug.LogError($"SKIN_NORMAL_STRENGTH_ERR: Missing material matBody={matBody != null} matFace={matFace != null}");
                return false;
            }

            float prevBodyBump = matBody.HasProperty("_BumpScale") ? matBody.GetFloat("_BumpScale") : -1f;
            float prevFaceBump2nd = matFace.HasProperty("_Bump2ndScale") ? matFace.GetFloat("_Bump2ndScale") : -1f;

            SetFloatIfPresent(matBody, "_BumpScale", TargetBodyBumpScale);
            SetFloatIfPresent(matFace, "_Bump2ndScale", TargetFaceBump2ndScale);
            SyncSsrtStandardKeywords(matBody);
            SyncSsrtStandardKeywords(matFace);
            EditorUtility.SetDirty(matBody);
            EditorUtility.SetDirty(matFace);
            AssetDatabase.SaveAssets();

            float newBodyBump = matBody.GetFloat("_BumpScale");
            float newFaceBump2nd = matFace.GetFloat("_Bump2ndScale");
            bool ok = Mathf.Abs(newBodyBump - TargetBodyBumpScale) < 0.001f &&
                      Mathf.Abs(newFaceBump2nd - TargetFaceBump2ndScale) < 0.001f &&
                      matBody.GetFloat("_UseBumpMap") > 0.5f &&
                      matFace.GetFloat("_UseBump2ndMap") > 0.5f;

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            Debug.Log(string.Format(inv,
                "SKIN_NORMAL_STRENGTH_DIAG: ok={0} bodyBump={1:F3}->{2:F3} faceBump2nd={3:F3}->{4:F3}",
                ok, prevBodyBump, newBodyBump, prevFaceBump2nd, newFaceBump2nd));
            Debug.Log(string.Format(inv,
                "RESULT_JSON: {{\"ok\":{0},\"bodyBumpScale\":{1},\"faceBump2ndScale\":{2}}}",
                ok ? "true" : "false",
                newBodyBump.ToString("F3", inv),
                newFaceBump2nd.ToString("F3", inv)));
            return ok;
        }

        public static void DiagnoseRenderedSkinAndQualityBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var milltina = FindMilltinaRootInScene();
            var anim = milltina != null ? milltina.GetComponentInChildren<Animator>() : null;
            Transform head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            Transform neck = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Neck) : null;
            Transform chest = anim != null && anim.isHuman ? (anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest)) : null;

            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            EnsureTmpSdfMipmapsInPlace("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset");
            EnsureTmpSdfMipmapsInPlace("Assets/UI/Fonts/NotoSansJP-Bold SDF.asset");
            var medFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset");
            int fontMips = (medFont != null && medFont.atlasTexture != null) ? medFont.atlasTexture.mipmapCount : -1;

            Debug.Log($"RENDER_QUALITY_DIAG: qualityLevel={QualitySettings.GetQualityLevel()}({QualitySettings.names[QualitySettings.GetQualityLevel()]}) " +
                      $"qsAA={QualitySettings.antiAliasing} urp={(rp != null ? rp.name : "null")} urpMSAA={(rp != null ? rp.msaaSampleCount : -1)} " +
                      $"urpScale={(rp != null ? rp.renderScale : -1f):F2} tmpAtlasMips={fontMips} tmpAtlasSize={(medFont != null && medFont.atlasTexture != null ? medFont.atlasTexture.width : -1)}");

            // RTX 50-series batchmode cam.Render() TDR guard + hide non-skin renderers temporarily so neck/chest samples bare skin!
            float savedScale = rp != null ? rp.renderScale : 1f;
            var swappedMats = new List<(Material mat, Shader orig)>();
            var hiddenRenderers = new List<Renderer>();
            var forcedSmrs = new List<(SkinnedMeshRenderer smr, bool prevForce, bool prevOffscreen)>();
            Shader cutoutFallback = Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("Universal Render Pipeline/Lit");
            var keptSkinNames = new List<string>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null) continue;
                bool isMilltinaChild = milltina != null && r.transform.IsChildOf(milltina.transform);
                bool hasSkinMat = isMilltinaChild && r.sharedMaterials != null && r.sharedMaterials.Any(m =>
                    m != null && (string.Equals(m.name, "Milltina_Body", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(m.name, "Milltina_Face", StringComparison.OrdinalIgnoreCase)));
                if (!hasSkinMat && r.enabled)
                {
                    hiddenRenderers.Add(r);
                    r.enabled = false;
                    continue;
                }
                if (hasSkinMat) keptSkinNames.Add(r.gameObject.name);
                if (r is SkinnedMeshRenderer smr)
                {
                    forcedSmrs.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }
                if (cutoutFallback != null)
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m != null && m.shader != null && m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!swappedMats.Any(x => x.mat == m))
                            {
                                swappedMats.Add((m, m.shader));
                                m.shader = cutoutFallback;
                            }
                        }
                    }
                }
            }

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var camGo = new GameObject("__DiagSkinCam");
            var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(512, 512, TextureFormat.RGBA32, false, false);
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                if (rp != null) rp.renderScale = 1.0f;
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.fieldOfView = 22f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 10f;
                cam.cullingMask = ~(1 << 5);
                cam.allowMSAA = false;

                Vector3 headPos = head != null ? head.position : new Vector3(0f, 1.02f, 0f);
                Vector3 neckPos = neck != null ? neck.position : headPos + new Vector3(0f, -0.06f, 0f);
                Vector3 chestPos = chest != null ? chest.position : neckPos + new Vector3(0f, -0.15f, 0f);
                Vector3 headFwd = head != null ? head.forward : Vector3.forward;
                headFwd.y = 0f;
                if (headFwd.sqrMagnitude < 1e-4f) headFwd = Vector3.forward;
                headFwd.Normalize();

                Vector3 lookMid = Vector3.Lerp(headPos, neckPos, 0.5f);
                camGo.transform.position = lookMid + headFwd * 0.75f + new Vector3(0f, 0.02f, 0f);
                camGo.transform.LookAt(lookMid);

                cam.targetTexture = rt;
                cam.Render();
                GL.Flush();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                Debug.Log($"SKIN_POSE_DIAG: headPos={headPos:F3} neckPos={neckPos:F3} chestPos={chestPos:F3} headFwd={headFwd:F3} keptSkins=[{string.Join(",", keptSkinNames)}]");
                SamplePatch(cam, tex, "Face_Forehead",   headPos + new Vector3(0f, 0.085f, 0f) + headFwd * 0.08f);
                SamplePatch(cam, tex, "Face_CheekL",     headPos + Vector3.Cross(Vector3.up, headFwd) * 0.038f + new Vector3(0f, 0.020f, 0f) + headFwd * 0.075f);
                SamplePatch(cam, tex, "Face_Chin",       headPos + new Vector3(0f, -0.010f, 0f) + headFwd * 0.085f);
                SamplePatch(cam, tex, "Body_NeckMid",    Vector3.Lerp(headPos, neckPos, 0.65f) + headFwd * 0.045f);
                SamplePatch(cam, tex, "Body_NeckLow",    neckPos + new Vector3(0f, -0.015f, 0f) + headFwd * 0.055f);
                SamplePatch(cam, tex, "Body_UpperChest", Vector3.Lerp(neckPos, chestPos, 0.55f) + headFwd * 0.085f);

                cam.targetTexture = null;
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                foreach (var (smr, pf, po) in forcedSmrs)
                {
                    if (smr != null) { smr.forceMatrixRecalculationPerRender = pf; smr.updateWhenOffscreen = po; }
                }
                foreach (var r in hiddenRenderers)
                    if (r != null) r.enabled = true;
                foreach (var (m, orig) in swappedMats)
                    if (m != null && orig != null) m.shader = orig;
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        public static void CaptureBodyTextureCompareBatch()
        {
            string mode = GetCliArg("-mode", "bodyTex");
            bool applyFirst = string.Equals(GetCliArg("-applyFirst", "false"), "true", StringComparison.OrdinalIgnoreCase);
            if (applyFirst)
            {
                bool appliedOk = ApplyAndVerify(diagnoseOnly: false);
                if (!appliedOk) { EditorApplication.Exit(1); return; }
            }
            bool isNormalCloseup = string.Equals(mode, "normalCloseup", StringComparison.OrdinalIgnoreCase);
            bool isSsrtCompare = string.Equals(mode, "ssrtCompare", StringComparison.OrdinalIgnoreCase);
            float testAoStrength = float.TryParse(GetCliArg("-aoStrength", "2.0"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsedAo) ? parsedAo : 2.0f;
            float testBounceStrength = float.TryParse(GetCliArg("-bounceStrength", "1.5"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsedFb) ? parsedFb : 1.5f;

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var milltina = FindMilltinaRootInScene();
            var anim = milltina != null ? milltina.GetComponentInChildren<Animator>() : null;
            Transform head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            Transform chest = anim != null && anim.isHuman ? (anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest)) : null;
            Transform hips = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;

            var matBody = AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Body.mat");
            var origTex = AssetDatabase.LoadAssetAtPath<Texture2D>(OriginalBodyTexPath);
            var compTex = AssetDatabase.LoadAssetAtPath<Texture2D>(CompositedBodyTexPath);
            if (matBody == null || origTex == null || compTex == null)
            {
                Debug.LogError("MODEL_COMPARE_DIAG: missing Milltina_Body.mat or textures");
                EditorApplication.Exit(1);
                return;
            }

            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            float savedScale = rp != null ? rp.renderScale : 1f;
            Texture savedMain = matBody.GetTexture("_MainTex");
            float savedBump = matBody.HasProperty("_BumpScale") ? matBody.GetFloat("_BumpScale") : 0.40f;
            var allMilltinaMats = new[]
            {
                matBody,
                AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Face_Alpha.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Hair.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Hair_Alpha.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Costume_Black.mat"),
                AssetDatabase.LoadAssetAtPath<Material>(MilltinaMatDir + "/Milltina_Costume_white.mat"),
            };
            var savedSsrt = new List<(Material mat, float ao, float bounce)>();
            foreach (var m in allMilltinaMats)
            {
                if (m == null) continue;
                savedSsrt.Add((m,
                    m.HasProperty("_LilSSRTAOStrength") ? m.GetFloat("_LilSSRTAOStrength") : 0f,
                    m.HasProperty("_FakeBounceStrength") ? m.GetFloat("_FakeBounceStrength") : 0f));
            }
            var swappedMats = new List<(Material mat, Shader orig)>();
            var hiddenRenderers = new List<Renderer>();
            var forcedSmrs = new List<(SkinnedMeshRenderer smr, bool prevForce, bool prevOffscreen)>();
            Shader cutoutFallback = Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("Universal Render Pipeline/Lit");

            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null) continue;
                bool isMilltinaChild = milltina != null && r.transform.IsChildOf(milltina.transform);
                string n = r.gameObject.name;
                bool keepMesh;
                if (isSsrtCompare)
                {
                    // Keep Milltina (full outfit + hair + skin) AND Modern Bedroom room; hide only non-Milltina SkinnedMeshRenderers (partner) so camera is unobstructed
                    bool isOtherCharacter = !isMilltinaChild && (r is SkinnedMeshRenderer);
                    keepMesh = !isOtherCharacter;
                }
                else
                {
                    keepMesh = isMilltinaChild && (
                        string.Equals(n, "Body", StringComparison.OrdinalIgnoreCase) ||
                        n.StartsWith("Milltina_body", StringComparison.OrdinalIgnoreCase) ||
                        n.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        n.IndexOf("Bangs", StringComparison.OrdinalIgnoreCase) >= 0);
                }
                if (!keepMesh && r.enabled)
                {
                    hiddenRenderers.Add(r);
                    r.enabled = false;
                    continue;
                }
                if (r is SkinnedMeshRenderer smr)
                {
                    forcedSmrs.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }
                if (cutoutFallback != null)
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m != null && m.shader != null && m.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!swappedMats.Any(x => x.mat == m))
                            {
                                swappedMats.Add((m, m.shader));
                                m.shader = cutoutFallback;
                            }
                        }
                    }
                }
            }

            int w = (isNormalCloseup || isSsrtCompare) ? 960 : 768;
            int h = 960;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var camGo = new GameObject("__CompareBodyCam");
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var texBefore = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            var texAfter = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                if (rp != null) rp.renderScale = 1.0f;

                // Warm up 5-direction Fake Bounce RenderTextures with the live bedroom environment!
                var bounceRig = UnityEngine.Object.FindFirstObjectByType<LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
                if (isSsrtCompare && bounceRig != null && bounceRig.DirectionCameras != null)
                {
                    if (bounceRig.anchorTransform != null)
                        bounceRig.transform.position = bounceRig.anchorTransform.position;
                    foreach (var bc in bounceRig.DirectionCameras)
                    {
                        if (bc != null && bc.targetTexture != null)
                            bc.Render();
                    }
                    GL.Flush();
                }

                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = isSsrtCompare ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.15f, 0.17f, 1f);
                cam.fieldOfView = isNormalCloseup ? 24f : (isSsrtCompare ? 28f : 30f);
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                cam.cullingMask = ~(1 << 5);
                cam.allowMSAA = false;

                Vector3 headPos = head != null ? head.position : new Vector3(0f, 1.02f, 0f);
                Vector3 chestPos = chest != null ? chest.position : headPos + new Vector3(0f, -0.21f, 0f);
                Vector3 hipsPos = hips != null ? hips.position : chestPos + new Vector3(0f, -0.26f, 0f);
                Vector3 headFwd = head != null ? head.forward : Vector3.forward;
                headFwd.y = 0f;
                if (headFwd.sqrMagnitude < 1e-4f) headFwd = Vector3.forward;
                headFwd.Normalize();

                Vector3 lookMid = isNormalCloseup
                    ? Vector3.Lerp(headPos, chestPos, 0.85f) + new Vector3(0f, -0.02f, 0f)
                    : (isSsrtCompare
                        ? Vector3.Lerp(headPos, chestPos, 0.55f)
                        : Vector3.Lerp(headPos, hipsPos, 0.48f));
                camGo.transform.position = isNormalCloseup
                    ? lookMid + headFwd * 0.62f + new Vector3(0f, 0.03f, 0f)
                    : (isSsrtCompare
                        ? lookMid + headFwd * 1.05f + new Vector3(0f, 0.04f, 0f)
                        : lookMid + headFwd * 1.18f + new Vector3(0f, 0.04f, 0f));
                camGo.transform.LookAt(lookMid);
                cam.targetTexture = rt;

                void RenderTo(Texture2D dst, Texture2D bodyTex, float bumpScale)
                {
                    matBody.SetTexture("_MainTex", bodyTex);
                    if (matBody.HasProperty("_BaseMap")) matBody.SetTexture("_BaseMap", bodyTex);
                    if (matBody.HasProperty("_BaseColorMap")) matBody.SetTexture("_BaseColorMap", bodyTex);
                    SetFloatIfPresent(matBody, "_BumpScale", bumpScale);
                    cam.Render();
                    GL.Flush();
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    dst.Apply();
                    RenderTexture.active = prev;
                }

                // Warm-up render to ensure synchronous shader compilation completes
                if (isSsrtCompare)
                {
                    RenderTo(texBefore, compTex, savedBump);
                    RenderTo(texBefore, compTex, savedBump);
                    foreach (var (m, ao, fb) in savedSsrt)
                    {
                        if (m == null) continue;
                        bool aoEnabled = m.HasProperty("_LilSSRTAO") && m.GetFloat("_LilSSRTAO") > 0.5f;
                        if (aoEnabled) SetFloatIfPresent(m, "_LilSSRTAOStrength", testAoStrength);
                        SetFloatIfPresent(m, "_FakeBounceStrength", testBounceStrength);
                    }
                    RenderTo(texAfter, compTex, savedBump);
                }
                else if (isNormalCloseup)
                {
                    RenderTo(texBefore, compTex, 0.28f);
                    RenderTo(texBefore, compTex, 0.28f);
                    RenderTo(texAfter, compTex, 0.40f);
                }
                else
                {
                    RenderTo(texBefore, origTex, savedBump);
                    RenderTo(texBefore, origTex, savedBump);
                    RenderTo(texAfter, compTex, savedBump);
                }

                string outDir = System.IO.Path.GetFullPath("../work_unity");
                System.IO.Directory.CreateDirectory(outDir);
                string beforeOut = System.IO.Path.Combine(outDir, isSsrtCompare ? "model_ssrt_current.png" : (isNormalCloseup ? "model_normal_028_closeup.png" : "model_body_before.png"));
                string afterOut = System.IO.Path.Combine(outDir, isSsrtCompare ? "model_ssrt_test.png" : (isNormalCloseup ? "model_normal_040_closeup.png" : "model_body_after.png"));
                System.IO.File.WriteAllBytes(beforeOut, texBefore.EncodeToPNG());
                System.IO.File.WriteAllBytes(afterOut, texAfter.EncodeToPNG());

                Color32[] pb = texBefore.GetPixels32();
                Color32[] pa = texAfter.GetPixels32();
                int changed = 0;
                double diffSum = 0.0;
                int maxD = 0;
                for (int i = 0; i < pb.Length; i++)
                {
                    int d = Mathf.Max(Mathf.Abs(pb[i].r - pa[i].r), Mathf.Max(Mathf.Abs(pb[i].g - pa[i].g), Mathf.Abs(pb[i].b - pa[i].b)));
                    if (d > 1)
                    {
                        changed++;
                        diffSum += d;
                        if (d > maxD) maxD = d;
                    }
                }
                double meanD = changed > 0 ? diffSum / changed : 0.0;
                Debug.Log($"MODEL_COMPARE_DIAG: ok=True changedPx={changed} meanDiff={meanD:F2} maxDiff={maxD} before={beforeOut} after={afterOut}");
                Debug.Log($"RESULT_JSON: {{\"ok\":true,\"changedPx\":{changed},\"meanDiff\":{meanD:F2},\"maxDiff\":{maxD}}}");
                cam.targetTexture = null;
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                if (savedMain != null)
                {
                    matBody.SetTexture("_MainTex", savedMain);
                    if (matBody.HasProperty("_BaseMap")) matBody.SetTexture("_BaseMap", savedMain);
                    if (matBody.HasProperty("_BaseColorMap")) matBody.SetTexture("_BaseColorMap", savedMain);
                }
                SetFloatIfPresent(matBody, "_BumpScale", savedBump);
                foreach (var (m, ao, fb) in savedSsrt)
                {
                    if (m == null) continue;
                    SetFloatIfPresent(m, "_LilSSRTAOStrength", ao);
                    SetFloatIfPresent(m, "_FakeBounceStrength", fb);
                }
                foreach (var (smr, pf, po) in forcedSmrs)
                    if (smr != null) { smr.forceMatrixRecalculationPerRender = pf; smr.updateWhenOffscreen = po; }
                foreach (var r in hiddenRenderers)
                    if (r != null) r.enabled = true;
                foreach (var (m, orig) in swappedMats)
                    if (m != null && orig != null) m.shader = orig;
                UnityEngine.Object.DestroyImmediate(texBefore);
                UnityEngine.Object.DestroyImmediate(texAfter);
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static string GetCliArg(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }

        private static void EnsureTmpSdfMipmapsInPlace(string fontAssetPath)
        {
            var font = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(fontAssetPath);
            if (font == null || font.atlasTextures == null || font.atlasTextures.Length == 0) return;
            bool changed = false;
            for (int i = 0; i < font.atlasTextures.Length; i++)
            {
                Texture2D tex = font.atlasTextures[i];
                if (tex == null || tex.width < 64) continue;
                if (tex.mipmapCount <= 1)
                {
                    Color32[] pixels = tex.GetPixels32();
                    tex.Reinitialize(tex.width, tex.height, TextureFormat.RGBA32, hasMipMap: true);
                    tex.SetPixels32(pixels);
                    tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                    tex.filterMode = FilterMode.Trilinear;
                    tex.anisoLevel = 8;
                    tex.mipMapBias = -0.35f;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    EditorUtility.SetDirty(tex);
                    changed = true;
                }
            }
            if (changed)
            {
                EditorUtility.SetDirty(font);
                AssetDatabase.SaveAssets();
            }
        }

        private static void SamplePatch(Camera cam, Texture2D tex, string label, Vector3 worldPt)
        {
            Vector3 vp = cam.WorldToViewportPoint(worldPt);
            int cx = Mathf.Clamp(Mathf.RoundToInt(vp.x * tex.width), 4, tex.width - 5);
            int cy = Mathf.Clamp(Mathf.RoundToInt(vp.y * tex.height), 4, tex.height - 5);
            Vector3 sum = Vector3.zero;
            float maxLum = 0f;
            int n = 0;
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    Color c = tex.GetPixel(cx + dx, cy + dy);
                    sum += new Vector3(c.r, c.g, c.b);
                    float pl = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                    if (pl > maxLum) maxLum = pl;
                    n++;
                }
            }
            sum /= Mathf.Max(1, n);
            float lum = 0.2126f * sum.x + 0.7152f * sum.y + 0.0722f * sum.z;
            Debug.Log($"SKIN_PIXEL_DIAG: {label,-16} px=({cx},{cy}) sRGB=({sum.x:F3},{sum.y:F3},{sum.z:F3}) lum={lum:F3} maxLum={maxLum:F3}");
        }

        private static bool ApplyAndVerify(bool diagnoseOnly)
        {
            var errors = new List<string>();
            var notes = new List<string>();

            if (!diagnoseOnly)
            {
                AssetDatabase.ImportAsset("Assets/Shaders/VRGame_BakedRoomShadowReceiver.shader", ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset("Assets/Shaders/GPZ_lilSSRT/Shaders/ltspass_opaque.lilcontainer", ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset("Assets/Shaders/GPZ_lilSSRT/Shaders/lts.lilcontainer", ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                EnsureSolidWhiteTextureAsset();
                ConfigureTextureImporters();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            var shGpzSsrt = Shader.Find(ShaderGpzSsrt);
            var shSsrtOpaque = Shader.Find(ShaderSsrtOpaque);
            var shSsrtO = Shader.Find(ShaderSsrtOpaqueOutline);
            var shSsrtT = Shader.Find(ShaderSsrtTrans);
            var shSsrtTO = Shader.Find(ShaderSsrtTransOutline);
            var shBakedRoom = Shader.Find(ShaderBakedRoomShadow);

            CheckShader(shGpzSsrt, ShaderGpzSsrt, errors);
            CheckShader(shSsrtOpaque, ShaderSsrtOpaque, errors);
            CheckShader(shSsrtO, ShaderSsrtOpaqueOutline, errors);
            CheckShader(shSsrtT, ShaderSsrtTrans, errors);
            CheckShader(shSsrtTO, ShaderSsrtTransOutline, errors);
            CheckShader(shBakedRoom, ShaderBakedRoomShadow, errors);

            var bodyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(CompositedBodyTexPath);
            var bodyPinkTex = AssetDatabase.LoadAssetAtPath<Texture2D>(BodyPinkTexPath);
            var eyeColorMask = AssetDatabase.LoadAssetAtPath<Texture2D>(EyeColorMaskPath);
            var faceMatcapMask = AssetDatabase.LoadAssetAtPath<Texture2D>(FaceMatcapMaskPath);
            var faceAoMask = AssetDatabase.LoadAssetAtPath<Texture2D>(FaceAoMaskPath);
            var faceLightingMask = AssetDatabase.LoadAssetAtPath<Texture2D>(FaceLightingMaskPath);
            var solidWhiteTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SolidWhiteTexPath);
            var libreNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreNormalPath);
            var libreMatCap1 = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreMatCap1Path);
            var libreMatCap2 = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreMatCap2Path);

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosXPath);
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegXPath);
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosZPath);
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegZPath);
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegYPath);

            if (bodyTex == null) errors.Add("Missing " + CompositedBodyTexPath);
            if (bodyPinkTex == null) errors.Add("Missing " + BodyPinkTexPath);
            if (faceMatcapMask == null) errors.Add("Missing " + FaceMatcapMaskPath);
            if (faceAoMask == null) errors.Add("Missing " + FaceAoMaskPath);
            if (faceLightingMask == null) errors.Add("Missing " + FaceLightingMaskPath);
            if (solidWhiteTex == null) errors.Add("Missing " + SolidWhiteTexPath);
            if (libreNormal == null) errors.Add("Missing " + LibreNormalPath);
            if (libreMatCap1 == null) errors.Add("Missing " + LibreMatCap1Path);
            if (libreMatCap2 == null) errors.Add("Missing " + LibreMatCap2Path);
            if (rtPosX == null || rtNegX == null || rtPosZ == null || rtNegZ == null || rtNegY == null)
                errors.Add("Missing one or more lilSSRT FakeBounce RenderTextures under Assets/MeltzzZ/lilSSRT/Tex/");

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
                // 1. Milltina_Body: Merged GPZ_lilSSRT/lilToon + realistic skin micro-normal (22x22 @ 0.455, Kaiser/2048px)
                //    + PBR GGX specular (noiz smoothness 0.50 -> eff ~0.38, GSAA 0.28) + indoor Reflection Probe bounce + warm SSS terminator.
                matBody.shader = shGpzSsrt;
                CopyLibreSkinProperties(libreBodyMat, matBody, isFace: false);
                matBody.SetTexture("_MainTex", bodyTex);
                if (matBody.HasProperty("_BaseMap")) matBody.SetTexture("_BaseMap", bodyTex);
                if (matBody.HasProperty("_BaseColorMap")) matBody.SetTexture("_BaseColorMap", bodyTex);
                ApplyBodyMain2ndPinkProperties(matBody, bodyPinkTex);
                SetFloatIfPresent(matBody, "_GPZ_AOEnable", 0f);
                SetFloatIfPresent(matBody, "_GPZ_CSEnable", 0f);
                SetFloatIfPresent(matBody, "_UseBumpMap", 1f);
                if (matBody.HasProperty("_BumpMap"))
                {
                    matBody.SetTexture("_BumpMap", libreNormal);
                    matBody.SetTextureScale("_BumpMap", new Vector2(22f, 22f));
                    matBody.SetTextureOffset("_BumpMap", Vector2.zero);
                }
                SetFloatIfPresent(matBody, "_BumpScale", TargetBodyBumpScale);
                SetFloatIfPresent(matBody, "_UseGlitter", 0f);
                SetFloatIfPresent(matBody, "_LightMaxLimit", 1.0f);
                if (matBody.HasProperty("_MainTexHSVG"))
                    matBody.SetVector("_MainTexHSVG", new Vector4(0.008f, 0.56f, 1.01f, 1.00f));
                SetColorIfPresent(matBody, "_Color", new Color(0.965f, 0.992f, 1.000f, 1f));

                // Realistic micro-normal specular + indoor Reflection Probe response + VR anti-shimmer (GSAA)
                SetFloatIfPresent(matBody, "_UseReflection", 1f);
                SetFloatIfPresent(matBody, "_ApplySpecular", 1f);
                SetFloatIfPresent(matBody, "_ApplySpecularFA", 1f);
                SetFloatIfPresent(matBody, "_ApplyReflection", 1f);
                SetFloatIfPresent(matBody, "_SpecularToon", 0f);
                SetFloatIfPresent(matBody, "_Smoothness", 0.50f);
                SetFloatIfPresent(matBody, "_GSAAStrength", 0.28f);
                SetFloatIfPresent(matBody, "_Reflectance", 0.22f);
                SetFloatIfPresent(matBody, "_SpecularBlur", 0.44f);
                SetFloatIfPresent(matBody, "_SpecularBorder", 0.72f);
                SetFloatIfPresent(matBody, "_SpecularNormalStrength", 1.0f);
                SetFloatIfPresent(matBody, "_ReflectionNormalStrength", 1.0f);
                SetColorIfPresent(matBody, "_ReflectionColor", new Color(0.88f, 0.85f, 0.84f, 1f));
                SetColorIfPresent(matBody, "_ReflectionCubeColor", new Color(0.48f, 0.45f, 0.44f, 1f));
                SetFloatIfPresent(matBody, "_ReflectionCubeOverride", 0f);
                SetFloatIfPresent(matBody, "_ReflectionCubeEnableLighting", 1f);

                // Realistic soft shading + subtle warm hemoglobin SSS band at the shadow terminator
                SetFloatIfPresent(matBody, "_ShadowPostAO", 0f);
                SetFloatIfPresent(matBody, "_ShadowStrength", 0.72f);
                SetFloatIfPresent(matBody, "_ShadowBorder", 0.30f);
                SetFloatIfPresent(matBody, "_ShadowBlur", 0.68f);
                SetFloatIfPresent(matBody, "_ShadowBorderRange", 0.08f);
                SetColorIfPresent(matBody, "_ShadowBorderColor", new Color(0.98f, 0.76f, 0.72f, 1f));
                SetFloatIfPresent(matBody, "_ShadowNormalStrength", 1.0f);
                SetColorIfPresent(matBody, "_ShadowColor", new Color(0.905f, 0.875f, 0.880f, 1f));
                SetColorIfPresent(matBody, "_Shadow2ndColor", new Color(0.76f, 0.725f, 0.735f, 0.42f));
                SetColorIfPresent(matBody, "_RimShadeColor", new Color(0.74f, 0.71f, 0.72f, 1f));
                SetColorIfPresent(matBody, "_RimColor", new Color(0.88f, 0.86f, 0.87f, 1f));
                // Restrain Screen MatCap2nd so real PBR Specular + Reflection Probe carry the micro-normal highlights cleanly
                SetColorIfPresent(matBody, "_MatCapColor", new Color(0.95f, 0.99f, 1.00f, 0.18f));
                SetColorIfPresent(matBody, "_MatCap2ndColor", new Color(1.00f, 1.00f, 1.00f, 0.24f));
                SetFloatIfPresent(matBody, "_MatCap2ndEnableLighting", 1.0f);
                SetFloatIfPresent(matBody, "_MatCap2ndShadowMask", 0.60f);
                ApplySsrtSettings(matBody, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.54f, 0.48f, 0.49f, 1f),
                    aoStrength: 0.80f, aoRadius: 0.009f, bounceStrength: 0.42f,
                    aoMask: null, bounceMask: null, enableAo: true);
                SyncSsrtStandardKeywords(matBody);
                EditorUtility.SetDirty(matBody);

                // 2. Milltina_Face: lilSSRT/RTAO/lilToon + skin-masked subtle micro-normal (_Bump2ndMap 7x7 @ 0.168 masked by Milltina_Face_Matcap_Mask)
                //    so cheeks/forehead/neck match Body's skin grain smoothly while eyes/sclera/brows/lips remain 100% smooth and crisp.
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

                SetColorIfPresent(matFace, "_Color", Color.white);
                SetFloatIfPresent(matFace, "_UseMain2ndTex", 1f);
                if (matFace.HasProperty("_Main2ndTex")) matFace.SetTexture("_Main2ndTex", solidWhiteTex);
                if (matFace.HasProperty("_Main2ndBlendMask")) matFace.SetTexture("_Main2ndBlendMask", faceMatcapMask);
                // Normal alpha-blend toward cool-porcelain white strictly on skin pixels (Milltina_Face_Matcap_Mask excludes eyes/brows/sclera/lips)
                // to desaturate rosy face skin & match Body's fair ivory-white skin tone (G≈B, zero green/yellow cast).
                SetFloatIfPresent(matFace, "_Main2ndTexBlendMode", 0f); // Normal
                SetFloatIfPresent(matFace, "_Main2ndEnableLighting", 1f);
                SetColorIfPresent(matFace, "_Color2nd", new Color(0.962f, 0.958f, 1.000f, 0.46f));

                // Skin-masked Face micro-normal via _Bump2ndMap (Face UV covers ~1/3 body span -> 7x7 matches Body's 22x22 grain scale!)
                SetFloatIfPresent(matFace, "_UseBumpMap", 0f);
                SetFloatIfPresent(matFace, "_UseBump2ndMap", 1f);
                if (matFace.HasProperty("_Bump2ndMap"))
                {
                    matFace.SetTexture("_Bump2ndMap", libreNormal);
                    matFace.SetTextureScale("_Bump2ndMap", new Vector2(7f, 7f));
                    matFace.SetTextureOffset("_Bump2ndMap", Vector2.zero);
                }
                SetFloatIfPresent(matFace, "_Bump2ndScale", TargetFaceBump2ndScale);
                if (matFace.HasProperty("_Bump2ndScaleMask"))
                    matFace.SetTexture("_Bump2ndScaleMask", faceMatcapMask);

                // Balanced porcelain satin specular + gentle Reflection Probe bounce (matches Body without looking oily)
                SetFloatIfPresent(matFace, "_UseReflection", 1f);
                SetFloatIfPresent(matFace, "_ApplySpecular", 1f);
                SetFloatIfPresent(matFace, "_ApplySpecularFA", 1f);
                SetFloatIfPresent(matFace, "_ApplyReflection", 1f);
                SetFloatIfPresent(matFace, "_SpecularToon", 0f);
                SetFloatIfPresent(matFace, "_Smoothness", 0.28f);
                SetFloatIfPresent(matFace, "_GSAAStrength", 0.32f);
                SetFloatIfPresent(matFace, "_Reflectance", 0.14f);
                SetFloatIfPresent(matFace, "_SpecularBlur", 0.58f);
                SetFloatIfPresent(matFace, "_SpecularBorder", 0.75f);
                SetFloatIfPresent(matFace, "_SpecularNormalStrength", 1.0f);
                SetFloatIfPresent(matFace, "_ReflectionNormalStrength", 1.0f);
                SetColorIfPresent(matFace, "_ReflectionColor", new Color(0.70f, 0.68f, 0.68f, 1f));
                SetColorIfPresent(matFace, "_ReflectionCubeColor", new Color(0.30f, 0.29f, 0.29f, 1f));
                SetFloatIfPresent(matFace, "_ReflectionCubeOverride", 0f);
                SetFloatIfPresent(matFace, "_ReflectionCubeEnableLighting", 1f);

                SetFloatIfPresent(matFace, "_ShadowPostAO", 0f);
                SetFloatIfPresent(matFace, "_ShadowStrength", 0.72f);
                SetFloatIfPresent(matFace, "_ShadowBorder", 0.30f);
                SetFloatIfPresent(matFace, "_ShadowBlur", 0.68f);
                SetFloatIfPresent(matFace, "_ShadowBorderRange", 0.06f);
                SetColorIfPresent(matFace, "_ShadowBorderColor", new Color(0.98f, 0.78f, 0.74f, 1f));
                SetFloatIfPresent(matFace, "_ShadowNormalStrength", 1.0f);
                SetColorIfPresent(matFace, "_ShadowColor", new Color(0.905f, 0.875f, 0.880f, 1f));
                SetColorIfPresent(matFace, "_Shadow2ndColor", new Color(0.76f, 0.725f, 0.735f, 0.42f));
                SetColorIfPresent(matFace, "_RimShadeColor", new Color(0.74f, 0.71f, 0.72f, 1f));
                SetFloatIfPresent(matFace, "_RimShadeBorder", 0.56f);
                SetFloatIfPresent(matFace, "_RimShadeFresnelPower", 1.45f);
                SetFloatIfPresent(matFace, "_RimShadeNormalStrength", 1.0f);

                SetFloatIfPresent(matFace, "_UseMatCap", 1f);
                if (matFace.HasProperty("_MatCapTex")) matFace.SetTexture("_MatCapTex", libreMatCap1);
                if (matFace.HasProperty("_MatCapBlendMask")) matFace.SetTexture("_MatCapBlendMask", faceMatcapMask);
                SetColorIfPresent(matFace, "_MatCapColor", new Color(0.95f, 0.99f, 1.00f, 0.18f));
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
                SetColorIfPresent(matFace, "_MatCap2ndColor", new Color(1.00f, 1.00f, 1.00f, 0.06f));
                SetFloatIfPresent(matFace, "_MatCap2ndBlend", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndBlendMode", 2f); // Screen
                SetFloatIfPresent(matFace, "_MatCap2ndLod", 7.8f);
                SetFloatIfPresent(matFace, "_MatCap2ndEnableLighting", 0.50f);
                SetFloatIfPresent(matFace, "_MatCap2ndShadowMask", 0.65f);
                SetFloatIfPresent(matFace, "_MatCap2ndMainStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndPerspective", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndZRotCancel", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndVRParallaxStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndApplyTransparency", 1f);

                ApplySsrtSettings(matFace, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.54f, 0.48f, 0.49f, 1f),
                    aoStrength: 0.80f, aoRadius: 0.008f, bounceStrength: 0.42f,
                    aoMask: faceAoMask, bounceMask: faceLightingMask, enableAo: true);
                SyncSsrtStandardKeywords(matFace);
                EditorUtility.SetDirty(matFace);

                // 3. Face_Alpha, Hair, Hair_Alpha, Costumes -> lilSSRT (opaque RTAO=0.80 + Fake Bounce=0.42; transparent Fake Bounce=0.42 only for RTX 50 safety)
                ApplyStandardSsrtMaterial(matFaceAlpha, shSsrtT, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.56f, 0.50f, 0.51f, 1f), 0.0f, 0.007f, 0.42f, enableAo: false);
                ApplyStandardSsrtMaterial(matHair, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.32f, 0.25f, 0.28f, 1f), 0.80f, 0.008f, 0.42f, enableAo: true);
                ApplyStandardSsrtMaterial(matHairAlpha, shSsrtTO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.32f, 0.25f, 0.28f, 1f), 0.0f, 0.008f, 0.42f, enableAo: false);
                ApplyStandardSsrtMaterial(matCostumeBlack, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.18f, 0.18f, 0.20f, 1f), 0.80f, 0.009f, 0.42f, enableAo: true);
                ApplyStandardSsrtMaterial(matCostumeWhite, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.45f, 0.45f, 0.50f, 1f), 0.80f, 0.009f, 0.42f, enableAo: true);

                AssetDatabase.SaveAssets();

                // 4. Wire VRC-free 5-direction bounce camera rig in MilltinaPlayableScene
                WireBounceRigInScene(rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY, errors, notes);
            }

            int rigCamCount = VerifySceneAndMaterials(matBody, matFace, matFaceAlpha, matHair, matHairAlpha, matCostumeBlack, matCostumeWhite, errors);

            bool ok = errors.Count == 0;
            string diag = $"SKIN_LIGHTING_DIAG: ok={ok} diagnoseOnly={diagnoseOnly} " +
                          $"bodyShader={(matBody?.shader != null ? matBody.shader.name : "null")} " +
                          $"bodyMainTex={(matBody != null && matBody.GetTexture("_MainTex") != null ? matBody.GetTexture("_MainTex").name : "null")} " +
                          $"bodyMain2ndTex={(matBody != null && matBody.GetTexture("_Main2ndTex") != null ? matBody.GetTexture("_Main2ndTex").name : "null")} " +
                          $"bodyBumpScale={(matBody != null && matBody.HasProperty("_BumpScale") ? matBody.GetFloat("_BumpScale") : -1f):F3} " +
                          $"faceBump2ndScale={(matFace != null && matFace.HasProperty("_Bump2ndScale") ? matFace.GetFloat("_Bump2ndScale") : -1f):F3} " +
                          $"bodyGpzMask={(matBody != null && matBody.HasProperty("_GPZ_Mask") && matBody.GetTexture("_GPZ_Mask") != null)} " +
                          $"faceShader={(matFace?.shader != null ? matFace.shader.name : "null")} " +
                          $"faceEyeMask={(matFace != null && matFace.HasProperty("_MainColorAdjustMask") && matFace.GetTexture("_MainColorAdjustMask") != null)} " +
                          $"faceAoMask={(matFace != null && matFace.HasProperty("_LilSSRTAOMask") && matFace.GetTexture("_LilSSRTAOMask") != null)} " +
                          $"faceBounceMask={(matFace != null && matFace.HasProperty("_FakeBounceMask") && matFace.GetTexture("_FakeBounceMask") != null)} " +
                          $"bounceRigCams={rigCamCount} errors={errors.Count}";
            Debug.Log(diag);
            foreach (var e in errors) Debug.LogError("SKIN_LIGHTING_ERR: " + e);
            Debug.Log("RESULT_JSON: {\"ok\":" + (ok ? "true" : "false") + ",\"bounceRigCams\":" + rigCamCount + ",\"errors\":" + errors.Count + "}");
            return ok;
        }

        private static void ApplyStandardSsrtMaterial(
            Material mat, Shader shader,
            RenderTexture rtPosX, RenderTexture rtNegX, RenderTexture rtPosZ, RenderTexture rtNegZ, RenderTexture rtNegY,
            Color aoTint, float aoStrength, float aoRadius, float bounceStrength, bool enableAo = true)
        {
            mat.shader = shader;
            ApplySsrtSettings(mat, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY, aoTint, aoStrength, aoRadius, bounceStrength, null, null, enableAo);
            SyncSsrtStandardKeywords(mat);
            EditorUtility.SetDirty(mat);
        }

        private static void ApplySsrtSettings(
            Material mat,
            RenderTexture rtPosX, RenderTexture rtNegX, RenderTexture rtPosZ, RenderTexture rtNegZ, RenderTexture rtNegY,
            Color aoTint, float aoStrength, float aoRadius, float bounceStrength,
            Texture2D aoMask, Texture2D bounceMask, bool enableAo = true)
        {
            SetFloatIfPresent(mat, "_LilSSRTAO", enableAo ? 1f : 0f);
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
            var mapStage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                var xrRig = GameObject.Find("XR_Origin_HybridRig");
                if (xrRig != null) mainCam = xrRig.GetComponentInChildren<Camera>(true);
            }
            EnsureRealisticSceneEnvironmentInActiveScene(
                mapStage != null ? mapStage.MapTransform : null,
                mainCam,
                captureCubemapIfMissing: true);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            notes.Add("Wired LilSSRTBounceRig + Realistic Lighting/ReflectionProbe/Volume for " + milltina.name);
        }

        private static void EnsureSolidWhiteTextureAsset()
        {
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(SolidWhiteTexPath) != null)
                return;
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var cols = new Color32[16];
            for (int i = 0; i < 16; i++) cols[i] = new Color32(255, 255, 255, 255);
            t.SetPixels32(cols);
            t.Apply();
            byte[] png = t.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(t);
            System.IO.File.WriteAllBytes(System.IO.Path.GetFullPath(SolidWhiteTexPath), png);
            AssetDatabase.ImportAsset(SolidWhiteTexPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private static void ConfigureTextureImporters()
        {
            ConfigureSkinMicroNormalImporter(LibreNormalPath);
            ConfigureImporter(CompositedBodyTexPath, TextureImporterType.Default, srgb: true, maxSize: 4096);
            ConfigureImporter(FaceAoMaskPath, TextureImporterType.Default, srgb: false, maxSize: 4096);
            ConfigureImporter(FaceLightingMaskPath, TextureImporterType.Default, srgb: false, maxSize: 4096);
            ConfigureHighQualityMilltinaTextures();
            EnsureHighQualityRenderingSettings();
        }

        private static void ConfigureSkinMicroNormalImporter(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) return;
            bool dirty = false;
            if (importer.textureType != TextureImporterType.NormalMap) { importer.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (importer.npotScale != TextureImporterNPOTScale.ToLarger) { importer.npotScale = TextureImporterNPOTScale.ToLarger; dirty = true; }
            if (importer.maxTextureSize < 4096) { importer.maxTextureSize = 4096; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.CompressedHQ) { importer.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (importer.crunchedCompression) { importer.crunchedCompression = false; dirty = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; dirty = true; }
            if (importer.mipmapFilter != TextureImporterMipFilter.KaiserFilter) { importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter; dirty = true; }
            if (Mathf.Abs(importer.mipMapBias - (-0.35f)) > 1e-3f) { importer.mipMapBias = -0.35f; dirty = true; }
            if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; dirty = true; }
            if (importer.anisoLevel < 16) { importer.anisoLevel = 16; dirty = true; }
            if (dirty) importer.SaveAndReimport();
        }

        private static void ConfigureHighQualityMilltinaTextures()
        {
            string[] textureDirs = { MilltinaMatDir + "/Texture", LibreSkinDir };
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
                                         path.EndsWith("/Milltina_Body.png", StringComparison.OrdinalIgnoreCase) ||
                                         path.EndsWith("/Milltina_Body_LibreComposited.png", StringComparison.OrdinalIgnoreCase) ||
                                         path.EndsWith("/Milltina_Pink.png", StringComparison.OrdinalIgnoreCase);
                    if (path.EndsWith("/Milltina_Pink.png", StringComparison.OrdinalIgnoreCase) && !importer.alphaIsTransparency)
                    {
                        importer.alphaIsTransparency = true;
                        dirty = true;
                    }
                    if (isSkinPrimary && importer.maxTextureSize < 4096) { importer.maxTextureSize = 4096; dirty = true; }
                    if (dirty) importer.SaveAndReimport();
                }
            }
        }

        private static void EnsureHighQualityRenderingSettings()
        {
            var qualityUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                "Assets/Settings/Project Configuration/Quality URP Config.asset");
            if (qualityUrp != null)
            {
                ConfigureUrpAssetForRealisticLighting(qualityUrp, msaa: 8);
                GraphicsSettings.defaultRenderPipeline = qualityUrp;
            }

            var perfUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
                "Assets/Settings/Project Configuration/Performance URP Config.asset");
            if (perfUrp != null)
            {
                ConfigureUrpAssetForRealisticLighting(perfUrp, msaa: 4);
            }

            string[] names = QualitySettings.names;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], "Ultra", StringComparison.OrdinalIgnoreCase))
                {
                    QualitySettings.SetQualityLevel(i, applyExpensiveChanges: true);
                    break;
                }
            }
        }

        private static void ConfigureUrpAssetForRealisticLighting(UniversalRenderPipelineAsset urp, int msaa)
        {
            urp.msaaSampleCount = msaa;
            urp.renderScale = 1.0f;
            urp.supportsHDR = true;
            urp.colorGradingMode = ColorGradingMode.HighDynamicRange;
            var so = new SerializedObject(urp);
            var blendProp = so.FindProperty("m_ReflectionProbeBlending");
            if (blendProp != null) blendProp.boolValue = true;
            var boxProp = so.FindProperty("m_ReflectionProbeBoxProjection");
            if (boxProp != null) boxProp.boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(urp);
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

        private static int VerifySceneAndMaterials(
            Material matBody, Material matFace, Material matFaceAlpha,
            Material matHair, Material matHairAlpha, Material matCostumeBlack, Material matCostumeWhite,
            List<string> errors)
        {
            var allMats = new List<Material> { matBody, matFace, matFaceAlpha, matHair, matHairAlpha, matCostumeBlack, matCostumeWhite };
            var extraAlphaMats = new HashSet<Material>();
            string[] kirihaMatPaths =
            {
                "Assets/GameCharacters/Milltina/Hairs/Kiriha25_SilkyLong/Materials/Kiriha25_Hair.mat",
                "Assets/GameCharacters/Milltina/Hairs/Kiriha25_SilkyLong/Materials/Kiriha25_Hair_Alpha.mat"
            };
            for (int i = 0; i < kirihaMatPaths.Length; i++)
            {
                var km = AssetDatabase.LoadAssetAtPath<Material>(kirihaMatPaths[i]);
                if (km != null)
                {
                    allMats.Add(km);
                    if (kirihaMatPaths[i].EndsWith("_Alpha.mat", StringComparison.OrdinalIgnoreCase))
                        extraAlphaMats.Add(km);
                }
            }

            foreach (var m in allMats)
            {
                if (m == null) continue;
                if (m.shader == null) { errors.Add(m.name + ": shader is null"); continue; }
                if (!m.shader.isSupported || ShaderUtil.ShaderHasError(m.shader))
                    errors.Add(m.name + ": shader error or unsupported (" + m.shader.name + ")");
                bool isTransparentOverlay = (m == matFaceAlpha || m == matHairAlpha || extraAlphaMats.Contains(m));
                if (!isTransparentOverlay && m.GetFloat("_LilSSRTAO") < 0.5f)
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
                if (matBody.GetTexture("_MainTex") == null || matBody.GetTexture("_MainTex").name != "Milltina_Body_LibreComposited")
                    errors.Add("Milltina_Body _MainTex is not Milltina_Body_LibreComposited");
                if (matBody.GetFloat("_UseMain2ndTex") < 0.5f || matBody.GetTexture("_Main2ndTex") == null || matBody.GetTexture("_Main2ndTex").name != "Milltina_Pink")
                    errors.Add("Milltina_Body _Main2ndTex is not Milltina_Pink");
                if (Mathf.RoundToInt(matBody.GetFloat("_Main2ndTexBlendMode")) != 3 || Mathf.Abs(matBody.GetColor("_Color2nd").a - 1.0f) > 0.01f)
                    errors.Add($"Milltina_Body Main2nd blend/alpha mismatch: mode={matBody.GetFloat("_Main2ndTexBlendMode"):F0} alpha={matBody.GetColor("_Color2nd").a:F3}");
                if (!matBody.HasProperty("_GPZ_Mask") || matBody.GetTexture("_GPZ_Mask") == null)
                    errors.Add("Milltina_Body lost _GPZ_Mask");
                if (matBody.GetTexture("_BumpMap") == null || matBody.GetTexture("_MatCapTex") == null || matBody.GetTexture("_ShadowBorderMask") == null)
                    errors.Add("Milltina_Body missing LibreSkin texture (_BumpMap/_MatCapTex/_ShadowBorderMask)");
                Vector2 bodyBumpScaleVec = matBody.GetTextureScale("_BumpMap");
                if (Mathf.Abs(bodyBumpScaleVec.x - 22f) > 0.5f || Mathf.Abs(bodyBumpScaleVec.y - 22f) > 0.5f)
                    errors.Add($"Milltina_Body _BumpMap tiling expected (22,22), got ({bodyBumpScaleVec.x:F1},{bodyBumpScaleVec.y:F1})");
                if (Mathf.Abs(matBody.GetFloat("_BumpScale") - TargetBodyBumpScale) > 0.01f)
                    errors.Add($"Milltina_Body _BumpScale mismatch: expected {TargetBodyBumpScale:F3}, got {matBody.GetFloat("_BumpScale"):F3}");
                if (matBody.GetFloat("_ApplyReflection") < 0.5f)
                    errors.Add("Milltina_Body _ApplyReflection is not enabled");
                if (matBody.GetFloat("_Smoothness") < 0.40f)
                    errors.Add($"Milltina_Body _Smoothness too low: {matBody.GetFloat("_Smoothness"):F2}");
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
                if (!matFace.HasProperty("_MainColorAdjustMask") || matFace.GetTexture("_MainColorAdjustMask") == null)
                    errors.Add("Milltina_Face lost Tab 2 Eye Color Mask (_MainColorAdjustMask)");
                if (!matFace.HasProperty("_LilSSRTAOMask") || matFace.GetTexture("_LilSSRTAOMask") == null || !matFace.IsKeywordEnabled("LILSSRT_AO_MASK"))
                    errors.Add("Milltina_Face missing _LilSSRTAOMask (Milltina_FaceAOMask) or LILSSRT_AO_MASK keyword");
                if (!matFace.HasProperty("_FakeBounceMask") || matFace.GetTexture("_FakeBounceMask") == null)
                    errors.Add("Milltina_Face missing _FakeBounceMask (Milltina_FaceLightingMask)");
                if (matFace.GetFloat("_UseBump2ndMap") < 0.5f || matFace.GetTexture("_Bump2ndMap") == null || matFace.GetTexture("_Bump2ndScaleMask") == null)
                    errors.Add("Milltina_Face missing skin-masked _Bump2ndMap micro-normal");
                if (Mathf.Abs(matFace.GetFloat("_Bump2ndScale") - TargetFaceBump2ndScale) > 0.01f)
                    errors.Add($"Milltina_Face _Bump2ndScale mismatch: expected {TargetFaceBump2ndScale:F3}, got {matFace.GetFloat("_Bump2ndScale"):F3}");
                if (matFace.GetFloat("_ApplyReflection") < 0.5f)
                    errors.Add("Milltina_Face _ApplyReflection is not enabled");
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
                VerifyRealisticEnvironmentInActiveScene(errors);
            }
            return camCount;
        }

        [InitializeOnLoadMethod]
        private static void ResumeVerifyLapFaceMsaa8FixIfArmed()
        {
            if (!SessionState.GetBool("VERIFY_LAP_FACE_MSAA8_ARMED", false)) return;
            EditorApplication.update -= TickVerifyLapFaceMsaa8Fix;
            EditorApplication.update += TickVerifyLapFaceMsaa8Fix;
        }

        private static int _verifyM8Frames;
        private static bool _verifyM8Done;

        /// <summary>
        /// Real PlayMode MSAA 8x regression verifier for Milltina's runtime inner-mouth SubMesh split:
        /// checks 20x Lap M0 MSAA 8x frames, Eye Color tint/reset, open-mouth lipsync, and all 3 Body Variants.
        /// Run via Unity.exe -batchmode (without -quit/-nographics) -executeMethod ...VerifyLapFaceMsaa8FixBatch.
        /// </summary>
        public static void VerifyLapFaceMsaa8FixBatch()
        {
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                SessionState.SetBool("VERIFY_LAP_FACE_MSAA8_ARMED", true);
                SessionState.SetInt("VERIFY_LAP_FACE_MSAA8_STEP", 0);
                _verifyM8Frames = 0;
                _verifyM8Done = false;
                EditorApplication.update -= TickVerifyLapFaceMsaa8Fix;
                EditorApplication.update += TickVerifyLapFaceMsaa8Fix;
                EditorApplication.isPlaying = true;
            }
            catch (Exception ex)
            {
                SessionState.SetBool("VERIFY_LAP_FACE_MSAA8_ARMED", false);
                Debug.LogError("MSAA8_VERIFY_ERROR: " + ex);
                Debug.Log("RESULT_JSON:{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}");
                EditorApplication.Exit(1);
            }
        }

        private static void TickVerifyLapFaceMsaa8Fix()
        {
            if (_verifyM8Done) return;
            if (!EditorApplication.isPlaying)
            {
                if (SessionState.GetInt("VERIFY_LAP_FACE_MSAA8_STEP", 0) == 2)
                {
                    _verifyM8Done = true;
                    SessionState.SetBool("VERIFY_LAP_FACE_MSAA8_ARMED", false);
                    EditorApplication.update -= TickVerifyLapFaceMsaa8Fix;
                    EditorApplication.Exit(SessionState.GetInt("VERIFY_LAP_FACE_MSAA8_EXIT", 0));
                }
                return;
            }
            if (EditorApplication.isPaused) return;
            if (++_verifyM8Frames < 35) return;

            SessionState.SetInt("VERIFY_LAP_FACE_MSAA8_STEP", 2);
            try
            {
                bool ok = RunVerifyLapFaceMsaa8Fix();
                SessionState.SetInt("VERIFY_LAP_FACE_MSAA8_EXIT", ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                SessionState.SetInt("VERIFY_LAP_FACE_MSAA8_EXIT", 1);
                Debug.LogError("MSAA8_VERIFY_ERROR: " + ex);
                Debug.Log("RESULT_JSON:{\"ok\":false,\"error\":\"" + ex.Message.Replace("\"", "'") + "\"}");
            }
            EditorApplication.isPlaying = false;
        }

        private static bool RunVerifyLapFaceMsaa8Fix()
        {
            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<VRGame.UI.SettingsMenuController>(FindObjectsInactive.Include);
            var appCtrl = UnityEngine.Object.FindFirstObjectByType<VRGame.UI.CharacterAppearanceController>(FindObjectsInactive.Include);
            var anim = menuCtrl != null ? menuCtrl.TargetAnimator : null;
            var charGo = anim != null ? anim.gameObject : null;
            var faceCtrl = charGo != null ? charGo.GetComponentInChildren<VRGame.Lipsync.CharacterFaceExpressionController>(true) : null;
            var faceSmr = charGo != null ? CharacterSoftBodySetupTool.FindMilltinaFaceSmr(charGo) : null;
            Camera cam = Camera.main;
            if (cam == null || faceSmr == null || faceCtrl == null || anim == null)
                throw new InvalidOperationException("Missing scene references in PlayMode.");

            var headT = anim.GetBoneTransform(HumanBodyBones.Head);
            bool splitActive = faceCtrl.IsRuntimeFaceMsaaSubmeshSplitActive;
            int subMeshes = faceSmr.sharedMesh != null ? faceSmr.sharedMesh.subMeshCount : 0;
            int matSlots = faceSmr.sharedMaterials != null ? faceSmr.sharedMaterials.Length : 0;
            int bsCount = faceSmr.sharedMesh != null ? faceSmr.sharedMesh.blendShapeCount : 0;
            var nzBs = new List<string>();
            for (int i = 0; i < bsCount; i++)
            {
                float w = faceSmr.GetBlendShapeWeight(i);
                if (w > 0.01f) nzBs.Add($"{faceSmr.sharedMesh.GetBlendShapeName(i)}={w:F1}");
            }
            Debug.Log($"MSAA8_VERIFY_STATE: splitActive={splitActive} subMeshes={subMeshes} matSlots={matSlots} bsTotal={bsCount} activeBs={nzBs.Count} [{string.Join(", ", nzBs)}]");

            bool origForce = faceSmr.forceMatrixRecalculationPerRender;
            bool origOff = faceSmr.updateWhenOffscreen;
            faceSmr.forceMatrixRecalculationPerRender = true;
            faceSmr.updateWhenOffscreen = true;
            var prevRt = cam.targetTexture;

            (int hits, int totPx, float peak, int mouthDark) MeasureMsaa8(string tag, int repeats, int mouthTopExcl = -1, int mouthBotExcl = -3)
            {
                faceSmr.enabled = false; faceSmr.enabled = true;
                var tmpM = new Mesh();
                faceSmr.BakeMesh(tmpM, true);
                var bverts = tmpM.vertices;
                var fl2w = faceSmr.transform.localToWorldMatrix;
                Vector3 noseW = headT.position + headT.up * 0.035f + headT.forward * 0.075f;
                float bestFront = -999f;
                for (int vi = 0; vi < bverts.Length; vi++)
                {
                    Vector3 wp = fl2w.MultiplyPoint3x4(bverts[vi]);
                    Vector3 hl = headT.InverseTransformPoint(wp);
                    if (Mathf.Abs(hl.x) < 0.005f && hl.y > 0.015f && hl.y < 0.065f && hl.z > bestFront) { bestFront = hl.z; noseW = wp; }
                }
                UnityEngine.Object.DestroyImmediate(tmpM);
                Vector3 spNose = cam.WorldToViewportPoint(noseW);
                Vector3 spMouth = cam.WorldToViewportPoint(noseW - headT.up * 0.014f);

                int rw = 960, rh = 540;
                int cx = Mathf.Clamp(Mathf.RoundToInt(spNose.x * rw), 40, rw - 41);
                int cy = Mathf.Clamp(Mathf.RoundToInt(spMouth.y * rh), 40, rh - 41);
                int yn = Mathf.Clamp(Mathf.RoundToInt(spNose.y * rh), 40, rh - 41);
                int hits = 0, totPx = 0, mouthDark = 0; float peak = 0f;
                for (int r = 0; r < repeats; r++)
                {
                    var rt = new RenderTexture(rw, rh, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
                    rt.Create();
                    var tex = new Texture2D(rw, rh, TextureFormat.RGB24, false);
                    try
                    {
                        cam.targetTexture = rt;
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, rw, rh), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;
                        cam.targetTexture = prevRt;

                        var skinL = new List<float>();
                        for (int y = cy + 2; y <= yn - 2; y++)
                            for (int x = cx + 4; x <= cx + 14; x++)
                            { Color c = tex.GetPixel(x, y); skinL.Add(0.299f * c.r + 0.587f * c.g + 0.114f * c.b); }
                        skinL.Sort();
                        float med = skinL.Count > 0 ? skinL[skinL.Count / 2] : 0.95f;

                        int n = 0;
                        for (int y = cy - 4; y <= yn + 1; y++)
                            for (int x = cx - 18; x <= cx + 10; x++)
                            {
                                int rx = x - cx, ry = y - cy;
                                Color c = tex.GetPixel(x, y);
                                float d = med - (0.299f * c.r + 0.587f * c.g + 0.114f * c.b);
                                if (ry >= mouthBotExcl && ry <= mouthTopExcl && rx >= -10 && rx <= 10)
                                {
                                    if (r == 0 && d >= 0.12f) mouthDark++;
                                    continue;
                                }
                                if (y >= yn - 2 && y <= yn + 1 && rx >= -2 && rx <= 2) continue;
                                if (d >= 0.03f) n++;
                                if (d > peak) peak = d;
                            }
                        if (n > 0) hits++;
                        totPx += n;
                    }
                    finally
                    {
                        cam.targetTexture = prevRt;
                        UnityEngine.Object.DestroyImmediate(rt);
                        UnityEngine.Object.DestroyImmediate(tex);
                    }
                }
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "MSAA8_VERIFY_CASE[{0,-20}]: hits={1:D2}/{2:D2} totPx={3:D3} peak={4:F3} mouthDark={5:D2} mats={6}",
                    tag, hits, repeats, totPx, peak, mouthDark, faceSmr.sharedMaterials.Length));
                return (hits, totPx, peak, mouthDark);
            }

            void SettleVariantPose()
            {
                var seizaCtrl = charGo.GetComponent<VRGame.SoftBody.SeizaSupinePartnerController>();
                var handRig = charGo.GetComponent<VRGame.SoftBody.SelfHandBreastRigController>();
                var springDrv = charGo.GetComponent<VRGame.SoftBody.VrmSpringBoneLateDriver>();
                var eyeCtrl = UnityEngine.Object.FindFirstObjectByType<VRGame.UI.PartnerEyeViewpointController>(FindObjectsInactive.Include);
                for (int s = 0; s < 15; s++)
                {
                    anim.Update(1f / 60f);
                    if (seizaCtrl != null && seizaCtrl.SeizaPartnerActive) seizaCtrl.StepPreSoftBody(1f / 60f);
                    if (handRig != null) handRig.StepHandFit(1f / 60f);
                    if (springDrv != null) springDrv.StepDriver(1f / 60f);
                }
                if (eyeCtrl != null) eyeCtrl.SnapImmediatelyNow();
            }

            try
            {
                var rBase = MeasureMsaa8("LAP_V0_M8_20X", 20);

                // Check Eye Color tint + reset preserves 3 material slots & 0 hits!
                int eyeTintedMats = matSlots, eyeResetMats = matSlots;
                (int hits, int totPx, float peak, int mouthDark) rEyeTint = (0, 0, 0f, 0);
                if (appCtrl != null)
                {
                    appCtrl.SetEyeColorHsv(0.55f, 0.85f, 0.85f, isDefault: false);
                    eyeTintedMats = faceSmr.sharedMaterials.Length;
                    rEyeTint = MeasureMsaa8("EYE_TINT_M8_10X", 10);
                    appCtrl.ResetEyeColor();
                    eyeResetMats = faceSmr.sharedMaterials.Length;
                }

                // Check open mouth (mouth_a_1 = 100): SubMesh 2 renders dark mouth interior (>= 15px) AND cheek/philtrum has 0 hits!
                int mouthAIdx = faceSmr.sharedMesh.GetBlendShapeIndex("mouth_a_1");
                float origMouthA = mouthAIdx >= 0 ? faceSmr.GetBlendShapeWeight(mouthAIdx) : 0f;
                if (mouthAIdx >= 0) faceSmr.SetBlendShapeWeight(mouthAIdx, 100f);
                var rOpenMouth = MeasureMsaa8("OPEN_MOUTH_M8_10X", 10, mouthTopExcl: 5, mouthBotExcl: -8);
                if (mouthAIdx >= 0) faceSmr.SetBlendShapeWeight(mouthAIdx, origMouthA);

                // Check Body Variants 1 & 2 (settle pose after Animator rebind)
                (int hits, int totPx, float peak, int mouthDark) rV1 = (0, 0, 0f, 0), rV2 = (0, 0, 0f, 0);
                int v1Mats = matSlots, v2Mats = matSlots;
                if (appCtrl != null)
                {
                    appCtrl.SelectBodyVariant(0, allowBlackout: false);
                    SettleVariantPose();
                    v1Mats = faceSmr.sharedMaterials.Length;
                    rV1 = MeasureMsaa8("LAP_V1_M8_10X", 10);
                    appCtrl.SelectBodyVariant(2, allowBlackout: false);
                    SettleVariantPose();
                    v2Mats = faceSmr.sharedMaterials.Length;
                    rV2 = MeasureMsaa8("LAP_V2_M8_10X", 10);
                    appCtrl.SelectBodyVariant(1, allowBlackout: false);
                    SettleVariantPose();
                }

                bool ok = splitActive && subMeshes == 3 && matSlots == 3 && bsCount >= 700 && nzBs.Count >= 12
                    && eyeTintedMats == 3 && eyeResetMats == 3 && v1Mats == 3 && v2Mats == 3
                    && rBase.hits == 0 && rEyeTint.hits == 0 && rOpenMouth.hits == 0 && rOpenMouth.mouthDark >= 15
                    && rV1.hits == 0 && rV2.hits == 0;
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"ok\":{0},\"splitActive\":{1},\"subMeshes\":{2},\"matSlots\":{3},\"eyeTintedMats\":{4},\"eyeResetMats\":{5},\"v0Hits\":{6},\"eyeHits\":{7},\"openMouthHits\":{8},\"openMouthInteriorPx\":{9},\"v1Hits\":{10},\"v2Hits\":{11}}}",
                    ok ? "true" : "false", splitActive ? "true" : "false", subMeshes, matSlots, eyeTintedMats, eyeResetMats,
                    rBase.hits, rEyeTint.hits, rOpenMouth.hits, rOpenMouth.mouthDark, rV1.hits, rV2.hits));
                return ok;
            }
            finally
            {
                faceSmr.forceMatrixRecalculationPerRender = origForce;
                faceSmr.updateWhenOffscreen = origOff;
            }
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
