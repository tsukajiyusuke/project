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
        private const string SolidWhiteTexPath = MilltinaMatDir + "/Mask/Milltina_SolidWhite4x4.png";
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
        private const string ShaderSsrtTrans = "Hidden/lilSSRT/Transparent";
        private const string ShaderSsrtTransOutline = "Hidden/lilSSRT/TransparentOutline";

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

        public static void DiagnoseRenderedSkinAndQualityBatch()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var milltina = FindMilltinaRootInScene();
            var anim = milltina != null ? milltina.GetComponentInChildren<Animator>() : null;
            Transform head = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
            Transform neck = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Neck) : null;
            Transform chest = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest) : null;

            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            EnsureTmpSdfMipmapsInPlace("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset");
            EnsureTmpSdfMipmapsInPlace("Assets/UI/Fonts/NotoSansJP-Bold SDF.asset");
            var medFont = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>("Assets/UI/Fonts/NotoSansJP-Medium SDF.asset");
            int fontMips = (medFont != null && medFont.atlasTexture != null) ? medFont.atlasTexture.mipmapCount : -1;

            Debug.Log($"RENDER_QUALITY_DIAG: qualityLevel={QualitySettings.GetQualityLevel()}({QualitySettings.names[QualitySettings.GetQualityLevel()]}) " +
                      $"qsAA={QualitySettings.antiAliasing} urp={(rp != null ? rp.name : "null")} urpMSAA={(rp != null ? rp.msaaSampleCount : -1)} " +
                      $"urpScale={(rp != null ? rp.renderScale : -1f):F2} tmpAtlasMips={fontMips} tmpAtlasSize={(medFont != null && medFont.atlasTexture != null ? medFont.atlasTexture.width : -1)}");

            // RTX 50-series batchmode cam.Render() TDR guard + hide outfit/choker renderers temporarily so neck/chest samples bare skin!
            float savedScale = rp != null ? rp.renderScale : 1f;
            var swappedMats = new List<(Material mat, Shader orig)>();
            var hiddenRenderers = new List<Renderer>();
            var forcedSmrs = new List<(SkinnedMeshRenderer smr, bool prevForce, bool prevOffscreen)>();
            Shader cutoutFallback = Shader.Find("Hidden/lilToonCutout") ?? Shader.Find("Universal Render Pipeline/Lit");
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (r == null) continue;
                bool isMilltinaChild = milltina != null && r.transform.IsChildOf(milltina.transform);
                bool isSkinMesh = isMilltinaChild &&
                                  (string.Equals(r.gameObject.name, "Body", StringComparison.OrdinalIgnoreCase) ||
                                   r.gameObject.name.StartsWith("Milltina_body", StringComparison.OrdinalIgnoreCase));
                if (!isSkinMesh && r.enabled)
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

            // Render close-up front shot of Face + Neck + Upper Chest at 512x512
            var camGo = new GameObject("__DiagSkinCam");
            var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(512, 512, TextureFormat.RGBA32, false, false);
            try
            {
                if (rp != null) rp.renderScale = 1.0f;
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.fieldOfView = 22f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 10f;
                cam.cullingMask = ~(1 << 5); // exclude UI
                cam.allowMSAA = false;

                Vector3 headPos = head != null ? head.position : new Vector3(0f, 1.35f, 0f);
                Vector3 neckPos = neck != null ? neck.position : headPos + new Vector3(0f, -0.07f, 0f);
                Vector3 chestPos = chest != null ? chest.position : headPos + new Vector3(0f, -0.18f, 0f);
                Vector3 lookMid = (headPos + chestPos) * 0.5f;
                camGo.transform.position = lookMid + new Vector3(0f, 0.02f, 0.85f);
                camGo.transform.LookAt(lookMid);

                cam.targetTexture = rt;
                cam.Render();
                GL.Flush();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                SamplePatch(cam, tex, "Face_Forehead", headPos + new Vector3(0f, 0.085f, 0.09f));
                SamplePatch(cam, tex, "Face_CheekL",   headPos + new Vector3(0.038f, 0.020f, 0.085f));
                SamplePatch(cam, tex, "Face_Chin",     headPos + new Vector3(0f, -0.012f, 0.09f));
                SamplePatch(cam, tex, "Body_NeckMid",  Vector3.Lerp(headPos, neckPos, 0.65f) + new Vector3(0f, 0f, 0.05f));
                SamplePatch(cam, tex, "Body_NeckLow",  neckPos + new Vector3(0f, -0.015f, 0.06f));
                SamplePatch(cam, tex, "Body_UpperChest", Vector3.Lerp(neckPos, chestPos, 0.55f) + new Vector3(0f, 0f, 0.09f));

                cam.targetTexture = null;
            }
            finally
            {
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
                    // Unity 6 Alpha8 does not build mipchains in Reinitialize unless RGBA32 or explicit format;
                    // RGBA32 puts SDF distance in .a (which TextMeshPro/Distance Field samples via tex2D(_MainTex).a) AND generates full 12-level mipchain!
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
            int n = 0;
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    Color c = tex.GetPixel(cx + dx, cy + dy);
                    sum += new Vector3(c.r, c.g, c.b);
                    n++;
                }
            }
            sum /= Mathf.Max(1, n);
            float lum = 0.2126f * sum.x + 0.7152f * sum.y + 0.0722f * sum.z;
            Debug.Log($"SKIN_PIXEL_DIAG: {label,-16} px=({cx},{cy}) sRGB=({sum.x:F3},{sum.y:F3},{sum.z:F3}) lum={lum:F3}");
        }

        private static bool ApplyAndVerify(bool diagnoseOnly)
        {
            var errors = new List<string>();
            var notes = new List<string>();

            if (!diagnoseOnly)
            {
                EnsureSolidWhiteTextureAsset();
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
            var solidWhiteTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SolidWhiteTexPath);
            var libreMatCap1 = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreMatCap1Path);
            var libreMatCap2 = AssetDatabase.LoadAssetAtPath<Texture2D>(LibreMatCap2Path);

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosXPath);
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegXPath);
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtPosZPath);
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegZPath);
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>(RtNegYPath);

            if (bodyTex == null) errors.Add("Missing " + OriginalBodyTexPath);
            if (faceMatcapMask == null) errors.Add("Missing " + FaceMatcapMaskPath);
            if (solidWhiteTex == null) errors.Add("Missing " + SolidWhiteTexPath);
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
                // Disable GPZ duplicate screen-space AO/CS, disable _ShadowPostAO (prevents ミルティナAO.png from forcing dark 2nd shadow
                // across sunlit neck/clavicle), soften _ShadowStrength/_Shadow2ndColor, and disable 1px micro-glitter shimmer.
                matBody.shader = shGpzSsrt;
                CopyLibreSkinProperties(libreBodyMat, matBody, isFace: false);
                matBody.SetTexture("_MainTex", bodyTex);
                if (matBody.HasProperty("_BaseMap")) matBody.SetTexture("_BaseMap", bodyTex);
                if (matBody.HasProperty("_BaseColorMap")) matBody.SetTexture("_BaseColorMap", bodyTex);
                SetFloatIfPresent(matBody, "_GPZ_AOEnable", 0f);
                SetFloatIfPresent(matBody, "_GPZ_CSEnable", 0f);
                SetFloatIfPresent(matBody, "_ShadowPostAO", 0f);
                SetFloatIfPresent(matBody, "_ShadowStrength", 0.72f);
                SetColorIfPresent(matBody, "_ShadowColor", new Color(0.935f, 0.875f, 0.895f, 1f));
                SetColorIfPresent(matBody, "_Shadow2ndColor", new Color(0.78f, 0.71f, 0.74f, 0.45f));
                SetFloatIfPresent(matBody, "_UseGlitter", 0f);
                ApplySsrtSettings(matBody, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.58f, 0.38f, 0.35f, 1f),
                    aoStrength: 0.75f, aoRadius: 0.008f, bounceStrength: 0.45f,
                    aoMask: null, bounceMask: null);
                SyncSsrtStandardKeywords(matBody);
                EditorUtility.SetDirty(matBody);

                // 2. Milltina_Face: lilSSRT/RTAO/lilToon (no outline) + libre_skinmaterial face
                // Match Body's rosy skin tone strictly on skin pixels using Milltina_Face_Matcap_Mask on _Main2ndBlendMask (Multiply)
                // and _MatCapBlendMask/_MatCap2ndBlendMask so eyes, sclera, iris, brows, and mouth stay 100% pure & crisp!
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

                // Keep _Color pure white so sclera & eye highlights stay 100% white; apply rosy neck-matching tint ONLY to masked face skin via Main2nd Multiply
                // Use persistent SolidWhite4x4 asset (NEVER runtime Texture2D.whiteTexture, which serializes null/black in -nographics batchmode!)
                SetColorIfPresent(matFace, "_Color", Color.white);
                SetFloatIfPresent(matFace, "_UseMain2ndTex", 1f);
                if (matFace.HasProperty("_Main2ndTex")) matFace.SetTexture("_Main2ndTex", solidWhiteTex);
                if (matFace.HasProperty("_Main2ndBlendMask")) matFace.SetTexture("_Main2ndBlendMask", faceMatcapMask);
                SetFloatIfPresent(matFace, "_Main2ndTexBlendMode", 3f); // Multiply
                SetFloatIfPresent(matFace, "_Main2ndEnableLighting", 1f);
                SetColorIfPresent(matFace, "_Color2nd", new Color(1.00f, 0.895f, 0.925f, 0.84f));

                // Match Shadow, RimShade, and MatCap1/2 directly with Body
                SetFloatIfPresent(matFace, "_ShadowPostAO", 0f);
                SetFloatIfPresent(matFace, "_ShadowStrength", 0.72f);
                SetColorIfPresent(matFace, "_ShadowColor", new Color(0.935f, 0.875f, 0.895f, 1f));
                SetColorIfPresent(matFace, "_Shadow2ndColor", new Color(0.78f, 0.71f, 0.74f, 0.45f));
                SetFloatIfPresent(matFace, "_RimShadeBorder", 0.56f);
                SetFloatIfPresent(matFace, "_RimShadeFresnelPower", 1.45f);
                SetFloatIfPresent(matFace, "_RimShadeNormalStrength", 1.0f);

                SetFloatIfPresent(matFace, "_UseMatCap", 1f);
                if (matFace.HasProperty("_MatCapTex")) matFace.SetTexture("_MatCapTex", libreMatCap1);
                if (matFace.HasProperty("_MatCapBlendMask")) matFace.SetTexture("_MatCapBlendMask", faceMatcapMask);
                SetColorIfPresent(matFace, "_MatCapColor", new Color(1f, 1f, 1f, 0.332f));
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
                SetColorIfPresent(matFace, "_MatCap2ndColor", new Color(1f, 1f, 1f, 0.48f));
                SetFloatIfPresent(matFace, "_MatCap2ndBlend", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndBlendMode", 2f); // Screen
                SetFloatIfPresent(matFace, "_MatCap2ndMainStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndPerspective", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndZRotCancel", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndVRParallaxStrength", 1f);
                SetFloatIfPresent(matFace, "_MatCap2ndApplyTransparency", 1f);

                ApplySsrtSettings(matFace, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.58f, 0.38f, 0.35f, 1f),
                    aoStrength: 0.75f, aoRadius: 0.008f, bounceStrength: 0.45f,
                    aoMask: null, bounceMask: null);
                SyncSsrtStandardKeywords(matFace);
                EditorUtility.SetDirty(matFace);

                // 3. Milltina_Face_Alpha: lilSSRT/Transparent (Fake Bounce only; disable RTAO raymarch on transparent overlays for RTX 50-series safety)
                matFaceAlpha.shader = shSsrtT;
                ApplySsrtSettings(matFaceAlpha, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    aoTint: new Color(0.55f, 0.34f, 0.30f, 1f),
                    aoStrength: 0.0f, aoRadius: 0.007f, bounceStrength: 0.35f,
                    aoMask: null, bounceMask: null, enableAo: false);
                SyncSsrtStandardKeywords(matFaceAlpha);
                EditorUtility.SetDirty(matFaceAlpha);

                // 4. Hair & Costumes: lilSSRT/RTAO on opaque, Fake Bounce only on transparent hair tips
                ApplyStandardSsrtMaterial(matHair, shSsrtO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.32f, 0.25f, 0.28f, 1f), 0.85f, 0.008f, 0.40f, enableAo: true);
                ApplyStandardSsrtMaterial(matHairAlpha, shSsrtTO, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    new Color(0.32f, 0.25f, 0.28f, 1f), 0.0f, 0.008f, 0.35f, enableAo: false);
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
            // Upgrade Quality URP Config (PC / Editor Ultra) to 4x MSAA + 1.4x Supersampling (~2x pixel density, RTX 50-series TDR-safe!)
            var qualityUrp = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(
                "Assets/Settings/Project Configuration/Quality URP Config.asset");
            if (qualityUrp != null)
            {
                qualityUrp.msaaSampleCount = 4;
                qualityUrp.renderScale = 1.4f;
                EditorUtility.SetDirty(qualityUrp);
                UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline = qualityUrp;
            }

            var perfUrp = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(
                "Assets/Settings/Project Configuration/Performance URP Config.asset");
            if (perfUrp != null)
            {
                perfUrp.msaaSampleCount = 4;
                EditorUtility.SetDirty(perfUrp);
            }

            // Keep Editor/Standalone active quality level on Ultra (index 5 = Quality URP Config)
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
                bool isTransparentOverlay = (m == matFaceAlpha || m == matHairAlpha);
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
