#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Region-edition (Domestic mosaic ON vs Overseas uncensored OFF) &amp; dedicated separate-GameObject
    /// duplicated-mesh plug mosaic setup/diagnostics for GST_HBC_Plug_v01.prefab.
    ///
    /// Domestic edition:
    ///   - Adds a standalone child GameObject "GST_HBC_PlugMosaic" inside GST_HBC_Plug_v01.prefab
    ///     containing bone-shared duplicated SkinnedMeshRenderers ("GST_HBC_STD_Mosaic",
    ///     "GST_HBC_Foreskin_Mosaic") using VRGame/URP/PlugMosaicOverlay.
    ///   - Enables URP Opaque Texture (m_RequireOpaqueTexture = 1) on Quality &amp; Performance URP configs.
    /// Overseas edition:
    ///   - Removes "GST_HBC_PlugMosaic" cleanly from GST_HBC_Plug_v01.prefab.
    ///   - Disables URP Opaque Texture (m_RequireOpaqueTexture = 0) on Quality &amp; Performance URP configs.
    /// </summary>
    public static partial class PlugModelImportTool
    {
        public const string DefaultMosaicShaderName = "VRGame/URP/PlugMosaicOverlay";
        public const string DefaultMosaicMaterialPath = DefaultRootDir + "/Materials/GST_HBC_Plug_Mosaic.mat";
        public const string MosaicRootName = "GST_HBC_PlugMosaic";
        public const string MosaicStdName = "GST_HBC_STD_Mosaic";
        public const string MosaicForeskinName = "GST_HBC_Foreskin_Mosaic";

        private static readonly string[] UrpConfigAssetPaths =
        {
            "Assets/Settings/Project Configuration/Quality Low URP Config.asset",
            "Assets/Settings/Project Configuration/Quality Medium URP Config.asset",
            "Assets/Settings/Project Configuration/Quality High URP Config.asset",
            "Assets/Settings/Project Configuration/Quality URP Config.asset",
            "Assets/Settings/Project Configuration/Performance URP Config.asset",
        };

        private static bool IsMosaicOverlayObject(GameObject go)
        {
            if (go == null) return false;
            Transform tr = go.transform;
            while (tr != null)
            {
                if (string.Equals(tr.name, MosaicRootName, StringComparison.OrdinalIgnoreCase) ||
                    tr.name.EndsWith("_Mosaic", StringComparison.OrdinalIgnoreCase))
                    return true;
                tr = tr.parent;
            }
            return false;
        }

        [MenuItem("Tools/VR Pipeline/Region Edition/Switch To Domestic (All Mosaics ON)")]
        public static void SwitchToDomesticInteractive()
        {
            ApplyRegionEdition("domestic", diagnoseOnly: false, verifyRoundTrip: false);
        }

        [MenuItem("Tools/VR Pipeline/Region Edition/Switch To Overseas (All Mosaics OFF)")]
        public static void SwitchToOverseasInteractive()
        {
            ApplyRegionEdition("overseas", diagnoseOnly: false, verifyRoundTrip: false);
        }

        [MenuItem("Tools/VR Pipeline/Region Edition/Diagnose All Mosaics & Region Edition")]
        public static void DiagnosePlugMosaicInteractive()
        {
            ApplyRegionEdition("auto", diagnoseOnly: true, verifyRoundTrip: false);
        }

        /// <summary>
        /// Batch entrypoint for setting up / switching / diagnosing the separate-GameObject plug mosaic
        /// and Domestic/Overseas region edition.
        /// Args:
        ///   -edition domestic|overseas|auto (default: domestic when mutating, auto when -diagnoseOnly true)
        ///   -diagnoseOnly true|false
        ///   -verifySwitchRoundTrip true|false (tests overseas -> domestic switching and leaves target edition active)
        ///   -cellMeters &lt;float&gt; (optional override for _CellWorldMeters)
        ///   -expandMeters &lt;float&gt; (optional override for _OutlineExpandMeters)
        /// </summary>
        public static void SetupPlugMosaicBatch()
        {
            bool diagnoseOnly = HasFlag("-diagnoseOnly");
            bool verifyRoundTrip = HasFlag("-verifySwitchRoundTrip");
            string edition = GetArg("-edition", diagnoseOnly ? "auto" : "domestic");
            ApplyRegionEdition(edition, diagnoseOnly, verifyRoundTrip);
        }

        /// <summary>
        /// Alias batch entrypoint for switching Domestic (mosaic ON) vs Overseas (mosaic OFF) builds.
        /// </summary>
        public static void SetRegionEditionBatch()
        {
            bool diagnoseOnly = HasFlag("-diagnoseOnly");
            bool verifyRoundTrip = HasFlag("-verifySwitchRoundTrip");
            string edition = GetArg("-edition", "domestic");
            ApplyRegionEdition(edition, diagnoseOnly, verifyRoundTrip);
        }

        private static void ApplyRegionEdition(string requestedEdition, bool diagnoseOnly, bool verifyRoundTrip)
        {
            string editionNorm = (requestedEdition ?? "domestic").Trim().ToLowerInvariant();
            if (editionNorm != "domestic" && editionNorm != "overseas" && editionNorm != "auto")
            {
                Debug.LogError($"PLUG_MOSAIC_ERROR: Unsupported -edition '{requestedEdition}' (expected domestic, overseas, or auto)");
                Debug.Log("RESULT_JSON: {\"ok\":false,\"errors\":1}");
                return;
            }

            if (diagnoseOnly && editionNorm == "auto")
            {
                editionNorm = DetectCurrentEdition();
            }
            else if (editionNorm == "auto")
            {
                editionNorm = "domestic";
            }

            bool targetDomestic = (editionNorm == "domestic");
            var errors = new List<string>();
            bool roundTripOk = true;

            if (!diagnoseOnly)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Material mosaicMat = EnsureMosaicMaterial(errors);
                if (errors.Count == 0)
                {
                    if (verifyRoundTrip)
                    {
                        bool altDomestic = !targetDomestic;
                        ApplyPrefabMosaicState(DefaultPrefabPath, mosaicMat, altDomestic, errors);
                        ApplyMilltinaCrotchMosaicState(altDomestic, errors);
                        ApplyUrpOpaqueTextureState(altDomestic, errors);
                        AssetDatabase.SaveAssets();

                        var rtErrors = new List<string>();
                        AuditPlugMosaicState(DefaultPrefabPath, DefaultMosaicMaterialPath, altDomestic, rtErrors, out _, out _, out _);
                        AuditMilltinaCrotchMosaicState(altDomestic, rtErrors, out _, out _, out _, out _);
                        if (rtErrors.Count > 0)
                        {
                            roundTripOk = false;
                            foreach (string e in rtErrors)
                                errors.Add("[RoundTrip:" + (altDomestic ? "domestic" : "overseas") + "] " + e);
                        }
                        Debug.Log($"PLUG_MOSAIC_ROUNDTRIP: intermediateEdition={(altDomestic ? "domestic" : "overseas")} ok={rtErrors.Count == 0}");
                    }

                    ApplyPrefabMosaicState(DefaultPrefabPath, mosaicMat, targetDomestic, errors);
                    ApplyMilltinaCrotchMosaicState(targetDomestic, errors);
                    ApplyUrpOpaqueTextureState(targetDomestic, errors);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
            }

            AuditPlugMosaicState(
                DefaultPrefabPath,
                DefaultMosaicMaterialPath,
                targetDomestic,
                errors,
                out bool hasMosaicRoot,
                out int mosaicSmrCount,
                out int urpOpaqueEnabledCount);

            AuditMilltinaCrotchMosaicState(
                targetDomestic,
                errors,
                out bool hasCrotchMosaicObj,
                out int crotchVerts,
                out int crotchTris,
                out int crotchUnderwearBindings);

            bool ok = errors.Count == 0 && roundTripOk;
            foreach (string e in errors)
                Debug.LogError("PLUG_MOSAIC_ERROR: " + e);

            string shaderName = "null";
            var matCheck = AssetDatabase.LoadAssetAtPath<Material>(DefaultMosaicMaterialPath);
            if (matCheck != null && matCheck.shader != null) shaderName = matCheck.shader.name;

            Debug.Log(
                $"PLUG_MOSAIC_DIAG: ok={ok} edition={editionNorm} diagnoseOnly={diagnoseOnly} " +
                $"hasMosaicRoot={hasMosaicRoot} mosaicSmrs={mosaicSmrCount} " +
                $"hasCrotchMosaic={hasCrotchMosaicObj} crotchVerts={crotchVerts} crotchTris={crotchTris} crotchUnderwear={crotchUnderwearBindings} " +
                $"urpOpaqueEnabled={urpOpaqueEnabledCount}/{UrpConfigAssetPaths.Length} " +
                $"shader='{shaderName}' roundTripOk={roundTripOk} errors={errors.Count}");

            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"edition\":\"{editionNorm}\"," +
                $"\"hasMosaicRoot\":{(hasMosaicRoot ? "true" : "false")},\"mosaicSmrs\":{mosaicSmrCount}," +
                $"\"hasCrotchMosaic\":{(hasCrotchMosaicObj ? "true" : "false")},\"crotchVerts\":{crotchVerts},\"crotchTris\":{crotchTris}," +
                $"\"urpOpaqueEnabled\":{urpOpaqueEnabledCount},\"urpConfigsTotal\":{UrpConfigAssetPaths.Length}," +
                $"\"roundTripOk\":{(roundTripOk ? "true" : "false")},\"errors\":{errors.Count}}}");
        }

        private static string DetectCurrentEdition()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
            if (prefab != null && FindChildTransformRecursive(prefab.transform, MosaicRootName) != null)
                return "domestic";
            return "overseas";
        }

        private static Material EnsureMosaicMaterial(List<string> errors)
        {
            EnsureAssetFolder(DefaultRootDir + "/Materials");

            Shader sh = Shader.Find(DefaultMosaicShaderName);
            if (sh == null)
            {
                errors.Add($"Could not find mosaic shader '{DefaultMosaicShaderName}'.");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(DefaultMosaicMaterialPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = Path.GetFileNameWithoutExtension(DefaultMosaicMaterialPath) };
                AssetDatabase.CreateAsset(mat, DefaultMosaicMaterialPath);
            }
            else if (mat.shader != sh)
            {
                mat.shader = sh;
            }

            float cellMeters = ParseFloatArg("-cellMeters", 0.011f);
            float minPixels = ParseFloatArg("-minPixels", 8.0f);
            float maxPixels = ParseFloatArg("-maxPixels", 64.0f);
            float expandMeters = ParseFloatArg("-expandMeters", 0.0022f);
            float viewBiasMeters = ParseFloatArg("-viewBiasMeters", 0.0008f);
            float opacity = ParseFloatArg("-mosaicOpacity", 1.0f);

            if (mat.HasProperty("_CellWorldMeters")) mat.SetFloat("_CellWorldMeters", cellMeters);
            if (mat.HasProperty("_MinCellPixels")) mat.SetFloat("_MinCellPixels", minPixels);
            if (mat.HasProperty("_MaxCellPixels")) mat.SetFloat("_MaxCellPixels", maxPixels);
            if (mat.HasProperty("_OutlineExpandMeters")) mat.SetFloat("_OutlineExpandMeters", expandMeters);
            if (mat.HasProperty("_ViewDepthBiasMeters")) mat.SetFloat("_ViewDepthBiasMeters", viewBiasMeters);
            if (mat.HasProperty("_MosaicOpacity")) mat.SetFloat("_MosaicOpacity", opacity);
            if (mat.HasProperty("_AnchorToObject")) mat.SetFloat("_AnchorToObject", 1.0f);

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ApplyPrefabMosaicState(
            string prefabPath,
            Material mosaicMat,
            bool enableDomesticMosaic,
            List<string> errors)
        {
            if (!File.Exists(ToAbsolutePath(prefabPath)))
            {
                errors.Add($"Plug prefab not found at '{prefabPath}'.");
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null)
            {
                errors.Add($"Failed to load prefab contents for '{prefabPath}'.");
                return;
            }

            try
            {
                // Remove any existing mosaic overlay GameObject(s) for idempotent rebuild / clean overseas strip
                var toDestroy = new List<GameObject>();
                foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (tr == root.transform) continue;
                    if (string.Equals(tr.name, MosaicRootName, StringComparison.OrdinalIgnoreCase))
                        toDestroy.Add(tr.gameObject);
                }
                foreach (GameObject go in toDestroy)
                    UnityEngine.Object.DestroyImmediate(go);

                if (enableDomesticMosaic)
                {
                    if (mosaicMat == null)
                    {
                        errors.Add("Mosaic material is null; cannot build GST_HBC_PlugMosaic.");
                        return;
                    }

                    var mosaicRoot = new GameObject(MosaicRootName);
                    mosaicRoot.transform.SetParent(root.transform, false);
                    mosaicRoot.transform.localPosition = Vector3.zero;
                    mosaicRoot.transform.localRotation = Quaternion.identity;
                    mosaicRoot.transform.localScale = Vector3.one;
                    mosaicRoot.layer = root.layer;

                    var baseSmrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    int duplicated = 0;
                    foreach (var srcSmr in baseSmrs)
                    {
                        if (srcSmr == null || IsMosaicOverlayObject(srcSmr.gameObject))
                            continue;

                        string dstName = string.Equals(srcSmr.gameObject.name, "GST_HBC_STD", StringComparison.OrdinalIgnoreCase)
                            ? MosaicStdName
                            : string.Equals(srcSmr.gameObject.name, "GST_HBC_Foreskin", StringComparison.OrdinalIgnoreCase)
                                ? MosaicForeskinName
                                : srcSmr.gameObject.name + "_Mosaic";

                        var dupGo = new GameObject(dstName);
                        dupGo.transform.SetParent(mosaicRoot.transform, false);
                        dupGo.transform.localPosition = srcSmr.transform.localPosition;
                        dupGo.transform.localRotation = srcSmr.transform.localRotation;
                        dupGo.transform.localScale = srcSmr.transform.localScale;
                        dupGo.layer = srcSmr.gameObject.layer;

                        var dstSmr = dupGo.AddComponent<SkinnedMeshRenderer>();
                        dstSmr.sharedMesh = srcSmr.sharedMesh;
                        dstSmr.bones = srcSmr.bones;
                        dstSmr.rootBone = srcSmr.rootBone;
                        dstSmr.localBounds = srcSmr.localBounds;
                        dstSmr.quality = SkinQuality.Bone4;
                        dstSmr.updateWhenOffscreen = true;
                        dstSmr.shadowCastingMode = ShadowCastingMode.Off;
                        dstSmr.receiveShadows = false;
                        dstSmr.lightProbeUsage = LightProbeUsage.Off;
                        dstSmr.reflectionProbeUsage = ReflectionProbeUsage.Off;

                        int matCount = Mathf.Max(1, srcSmr.sharedMaterials != null ? srcSmr.sharedMaterials.Length : 1);
                        var mats = new Material[matCount];
                        for (int i = 0; i < matCount; i++) mats[i] = mosaicMat;
                        dstSmr.sharedMaterials = mats;

                        dupGo.SetActive(srcSmr.gameObject.activeSelf);
                        duplicated++;
                    }

                    if (duplicated == 0)
                        errors.Add("No base SkinnedMeshRenderers found in plug prefab to duplicate for mosaic.");
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool saved);
                if (!saved)
                    errors.Add($"PrefabUtility.SaveAsPrefabAsset failed for '{prefabPath}'.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ApplyUrpOpaqueTextureState(bool enableOpaqueTexture, List<string> errors)
        {
            foreach (string assetPath in UrpConfigAssetPaths)
            {
                var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
                if (urp == null)
                {
                    errors.Add($"Missing URP config asset at '{assetPath}'.");
                    continue;
                }

                var so = new SerializedObject(urp);
                var prop = so.FindProperty("m_RequireOpaqueTexture");
                if (prop == null)
                {
                    errors.Add($"Property 'm_RequireOpaqueTexture' not found on '{assetPath}'.");
                    continue;
                }

                int desired = enableOpaqueTexture ? 1 : 0;
                if (prop.intValue != desired)
                {
                    prop.intValue = desired;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(urp);
                }
            }
        }

        private static void AuditPlugMosaicState(
            string prefabPath,
            string mosaicMaterialPath,
            bool expectDomestic,
            List<string> errors,
            out bool hasMosaicRoot,
            out int mosaicSmrCount,
            out int urpOpaqueEnabledCount)
        {
            hasMosaicRoot = false;
            mosaicSmrCount = 0;
            urpOpaqueEnabledCount = 0;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                errors.Add($"Prefab '{prefabPath}' failed to load.");
                return;
            }

            Transform mosaicRoot = FindChildTransformRecursive(prefab.transform, MosaicRootName);
            hasMosaicRoot = mosaicRoot != null;

            Material mosaicMat = AssetDatabase.LoadAssetAtPath<Material>(mosaicMaterialPath);

            if (expectDomestic)
            {
                if (!hasMosaicRoot)
                {
                    errors.Add($"Domestic edition requires separate GameObject '{MosaicRootName}' in '{prefabPath}'.");
                }
                else
                {
                    if (!mosaicRoot.gameObject.activeSelf)
                        errors.Add($"'{MosaicRootName}' is inactive in domestic edition.");

                    var mSmrs = mosaicRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    mosaicSmrCount = mSmrs.Length;
                    if (mosaicSmrCount < 1)
                        errors.Add($"'{MosaicRootName}' contains no SkinnedMeshRenderer.");

                    int activeMosaicCount = 0;
                    foreach (var smr in mSmrs)
                    {
                        if (smr.gameObject.activeSelf) activeMosaicCount++;
                        if (smr.quality != SkinQuality.Bone4)
                            errors.Add($"Mosaic SMR '{smr.name}' quality is {smr.quality}, expected Bone4.");
                        if (smr.sharedMesh == null)
                            errors.Add($"Mosaic SMR '{smr.name}' has null sharedMesh.");
                        if (smr.bones == null || smr.bones.Length == 0)
                            errors.Add($"Mosaic SMR '{smr.name}' has no bones bound.");
                        if (smr.shadowCastingMode != ShadowCastingMode.Off)
                            errors.Add($"Mosaic SMR '{smr.name}' must have shadowCastingMode=Off.");
                        if (mosaicMat == null || smr.sharedMaterial != mosaicMat)
                            errors.Add($"Mosaic SMR '{smr.name}' does not reference '{mosaicMaterialPath}'.");
                    }
                    if (activeMosaicCount != 1)
                        errors.Add($"Expected exactly 1 active mosaic SMR matching default variant, got {activeMosaicCount}.");
                }

                if (mosaicMat == null || mosaicMat.shader == null ||
                    !string.Equals(mosaicMat.shader.name, DefaultMosaicShaderName, StringComparison.Ordinal))
                {
                    errors.Add($"Mosaic material '{mosaicMaterialPath}' missing or wrong shader (expected '{DefaultMosaicShaderName}').");
                }
            }
            else
            {
                if (hasMosaicRoot)
                    errors.Add($"Overseas edition must not contain '{MosaicRootName}' in '{prefabPath}'.");
            }

            foreach (string assetPath in UrpConfigAssetPaths)
            {
                var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
                if (urp == null)
                {
                    errors.Add($"Missing URP config asset at '{assetPath}'.");
                    continue;
                }
                var so = new SerializedObject(urp);
                var prop = so.FindProperty("m_RequireOpaqueTexture");
                bool enabled = prop != null && prop.intValue != 0;
                if (enabled) urpOpaqueEnabledCount++;

                if (expectDomestic && !enabled)
                    errors.Add($"URP config '{assetPath}' has m_RequireOpaqueTexture=0 (must be 1 for domestic plug mosaic).");
                if (!expectDomestic && enabled)
                    errors.Add($"URP config '{assetPath}' has m_RequireOpaqueTexture=1 (must be 0 for overseas edition).");
            }
        }

        /// <summary>
        /// GPU quantitative verification + optional preview capture (must be run with -Graphics).
        /// Renders identical close-up frames with plug mosaic OFF vs ON in MilltinaPlayableScene.unity
        /// and quantitatively verifies:
        ///   1. Plug pixels are visibly modified by the mosaic overlay (changedPixels &gt; 200).
        ///   2. Mean RGB inside the changed plug area closely matches the unpixelated plug (no black/pink/UV flip).
        ///   3. Pixel blockiness (adjacent near-identical pixel ratio inside mosaic region) increases sharply.
        ///   4. Far foreground/background pixels outside the plug remain bit-identical (occlusion preserved).
        /// Optionally saves a labeled Domestic-vs-Overseas comparison PNG and 6-scene domestic mosaic grid.
        /// </summary>
        public static void VerifyPlugMosaicGpuBatch()
        {
            string outDir = GetArg("-outDir", string.Empty);
            string absOutDir = string.Empty;
            if (!string.IsNullOrEmpty(outDir))
            {
                absOutDir = Path.IsPathRooted(outDir)
                    ? outDir
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outDir));
                Directory.CreateDirectory(absOutDir);
            }

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("PLUG_MOSAIC_GPU_ERROR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
            if (milltina == null)
            {
                Debug.LogError("PLUG_MOSAIC_GPU_ERROR: Milltina root not found");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var anim = milltina.GetComponent<Animator>();
            var gpz = milltina.GetComponent<GPZOpenXRContactBridge>();
            var softBody = milltina.GetComponent<SoftBodyBreastController>();
            var handRig = milltina.GetComponent<SelfHandBreastRigController>();
            var seizaCtrl = milltina.GetComponent<SeizaSupinePartnerController>();
            var forearmCtrl = milltina.GetComponent<ForearmLegGrabPartnerController>();
            var kneelCtrl = milltina.GetComponent<KneelUprightPartnerController>();
            var kneel02Ctrl = milltina.GetComponent<Kneel02PartnerController>();
            var allFoursCtrl = milltina.GetComponent<AllFoursUpperBodyPostureController>();
            var supineCtrl = milltina.GetComponent<SupineStraddlePartnerController>();
            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();

            if (plugCtrl == null || plugCtrl.PlugVisualPrefab == null)
            {
                Debug.LogError("PLUG_MOSAIC_GPU_ERROR: RuntimePlugVisualController missing or unassigned");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            if (seizaCtrl != null) seizaCtrl.forceSpawnPartnerInEditMode = true;

            // Hide Milltina chest/top clothing in memory only for clean plug/breast contact inspection (never saved)
            var hiddenClothGos = new List<GameObject>();
            foreach (var r in milltina.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.gameObject.activeSelf) continue;
                string rn = r.gameObject.name;
                if (rn.IndexOf("cloth_top", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_bra", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_skirt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_dress", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_inner", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_jacket", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_shirts", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_onepiece", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_bikini", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rn.IndexOf("cloth_apron", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    r.gameObject.SetActive(false);
                    hiddenClothGos.Add(r.gameObject);
                }
            }

            var hiddenCanvases = new List<Canvas>();
            foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (c != null && c.enabled)
                {
                    hiddenCanvases.Add(c);
                    c.enabled = false;
                }
            }

            var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float savedRenderScale = rp != null ? rp.renderScale : 1f;
            if (rp != null) rp.renderScale = 1.0f;

            // RTX 50-series transparent TDR guard (in-memory only, restored in finally)
            var swappedTransparentMats = new List<(Material mat, Shader origShader)>();
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            if (lilCutout != null)
            {
                var visitedMats = new HashSet<Material>();
                foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (r == null || r.sharedMaterials == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null || !visitedMats.Add(m)) continue;
                        if (m.shader.name.IndexOf("lilToonTransparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            swappedTransparentMats.Add((m, m.shader));
                            m.shader = lilCutout;
                        }
                    }
                }
            }

            var smrOrigStates = new Dictionary<SkinnedMeshRenderer, (bool forceRecalc, bool offscreen)>();
            void GuardAllSmrs()
            {
                foreach (var s in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (s == null) continue;
                    if (!smrOrigStates.ContainsKey(s))
                        smrOrigStates[s] = (s.forceMatrixRecalculationPerRender, s.updateWhenOffscreen);
                    s.forceMatrixRecalculationPerRender = true;
                    s.updateWhenOffscreen = true;
                }
            }

            GameObject capCamGo = null;
            RenderTexture rt = null;
            Texture2D texOff = null;
            Texture2D texOn = null;

            var errors = new List<string>();
            int checkedCases = 0;
            int passedCases = 0;
            int totalChangedPixels = 0;
            float worstColorDelta = 0f;
            float minBlockFlatnessOn = 1f;
            float maxOutsideLeak = 0f;

            var cases = new (string id, int postureMode, int motionIdx, Vector3 camDirLocal, float camDist, float lookUpOffset)[]
            {
                ("01_Scene0_Kneel_M0",       0, 0, new Vector3( 0.92f, 0.28f,  0.18f), 0.46f, 0.01f),
                ("02_Scene1_KneelN_M6",      0, 6, new Vector3( 0.62f, 0.58f, -0.52f), 0.48f, 0.01f),
                ("03_Scene2_Lap_M0",         1, 0, new Vector3( 0.52f, 0.58f,  0.63f), 0.48f, 0.02f),
                ("04_Scene2_Lap_M7_Forearm", 1, 7, new Vector3( 0.60f, 0.52f,  0.60f), 0.50f, 0.02f),
                ("05_Scene3_AllFours_M0",    2, 0, new Vector3( 0.95f, 0.08f,  0.28f), 0.48f, 0.00f),
                ("06_Scene4_Supine_M0",      3, 0, new Vector3( 0.80f, 0.48f,  0.36f), 0.50f, 0.01f),
            };

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;

            try
            {
                capCamGo = new GameObject("PlugMosaicVerifyCam");
                var capCam = capCamGo.AddComponent<Camera>();
                capCam.fieldOfView = 36f;
                capCam.nearClipPlane = 0.03f;
                capCam.farClipPlane = 30f;
                capCam.allowMSAA = false;
                capCam.stereoTargetEye = StereoTargetEyeMask.None;
                capCam.cullingMask = ~(1 << 5);
                var urpData = capCamGo.AddComponent<UniversalAdditionalCameraData>();
                urpData.renderPostProcessing = true;
                urpData.requiresColorOption = CameraOverrideOption.UsePipelineSettings;

                const int W = 960;
                const int H = 720;
                rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                texOff = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                texOn = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                capCam.targetTexture = rt;

                var gridTilesOn = new List<Color32[]>();
                Color32[] compareScene0On = null;
                Color32[] compareScene0Off = null;
                Color32[] compareScene2On = null;
                Color32[] compareScene2Off = null;

                if (anim != null) anim.Rebind();

                foreach (var tc in cases)
                {
                    if (anim != null)
                    {
                        anim.SetInteger("PostureMode", tc.postureMode);
                        anim.SetInteger("MotionIndex", tc.motionIdx);
                        anim.SetFloat("MotionSpeed", 1.0f);
                    }

                    for (int step = 0; step < 30; step++)
                    {
                        float dt = 1f / 30f;
                        if (anim != null) anim.Update(dt);
                        if (allFoursCtrl != null && allFoursCtrl.enabled) { allFoursCtrl.StepAllFoursPosture(); allFoursCtrl.StepAllFoursPartnerAndPlug(); }
                        if (seizaCtrl != null && seizaCtrl.enabled) seizaCtrl.StepPreSoftBody(dt);
                        if (kneelCtrl != null && kneelCtrl.enabled) kneelCtrl.StepPreSoftBody(dt);
                        if (forearmCtrl != null && forearmCtrl.enabled) forearmCtrl.StepPreSoftBody();
                        if (supineCtrl != null && supineCtrl.enabled) supineCtrl.StepPreSoftBody();
                        if (handRig != null && handRig.enabled) handRig.StepHandFit(dt);
                        if (softBody != null) softBody.StepSoftBody(dt);
                        if (kneel02Ctrl != null && kneel02Ctrl.enabled) kneel02Ctrl.StepPostSoftBody();
                        if (allFoursCtrl != null && allFoursCtrl.enabled) allFoursCtrl.StepPostSoftBodyPlugTracking();
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                        plugCtrl.StepPlugVisualSync();
                    }

                    checkedCases++;
                    if (!plugCtrl.IsPlugVisible || !plugCtrl.HasPlugMosaicObject)
                    {
                        errors.Add($"{tc.id}: plugVisible={plugCtrl.IsPlugVisible} hasMosaicObject={plugCtrl.HasPlugMosaicObject}");
                        continue;
                    }

                    GuardAllSmrs();

                    Vector3 plugMid = 0.5f * (plugCtrl.LastVisualBaseWorld + plugCtrl.LastVisualTipWorld);
                    Vector3 millFwd = milltina.transform.forward;
                    Vector3 millRight = milltina.transform.right;
                    Vector3 viewDir = (millRight * tc.camDirLocal.x + Vector3.up * tc.camDirLocal.y + millFwd * tc.camDirLocal.z).normalized;
                    capCamGo.transform.position = plugMid + viewDir * tc.camDist;
                    capCamGo.transform.LookAt(plugMid + Vector3.up * tc.lookUpOffset, Vector3.up);

                    // 1. Render mosaic OFF (Overseas reference)
                    plugCtrl.SetEnablePlugMosaic(false);
                    capCam.Render();
                    GL.Flush();
                    capCam.Render();
                    RenderTexture prevRt = RenderTexture.active;
                    RenderTexture.active = rt;
                    texOff.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    texOff.Apply(false, false);

                    // 1b. Measure unobstructed plug pixel mask (hide plug for 1 frame)
                    int visPlugPx = 0;
                    var plugMask = new bool[W * H];
                    int plugMinX = W, plugMaxX = 0, plugMinY = H, plugMaxY = 0;
                    if (plugCtrl.ActivePlugInstance != null)
                    {
                        plugCtrl.ActivePlugInstance.SetActive(false);
                        capCam.Render();
                        texOn.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        texOn.Apply(false, false);
                        plugCtrl.ActivePlugInstance.SetActive(true);
                        Color32[] pNoPlug = texOn.GetPixels32();
                        Color32[] pOffTmp = texOff.GetPixels32();
                        for (int y = 0; y < H; y++)
                        {
                            int row = y * W;
                            for (int x = 0; x < W; x++)
                            {
                                int k = row + x;
                                if (Mathf.Abs(pOffTmp[k].r - pNoPlug[k].r) + Mathf.Abs(pOffTmp[k].g - pNoPlug[k].g) + Mathf.Abs(pOffTmp[k].b - pNoPlug[k].b) > 18)
                                {
                                    visPlugPx++;
                                    plugMask[k] = true;
                                    if (x < plugMinX) plugMinX = x;
                                    if (x > plugMaxX) plugMaxX = x;
                                    if (y < plugMinY) plugMinY = y;
                                    if (y > plugMaxY) plugMaxY = y;
                                }
                            }
                        }
                    }

                    // 2. Render mosaic ON (Domestic target)
                    plugCtrl.SetEnablePlugMosaic(true);
                    GuardAllSmrs();
                    capCam.Render();
                    GL.Flush();
                    capCam.Render();
                    texOn.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                    texOn.Apply(false, false);
                    RenderTexture.active = prevRt;

                    Color32[] pOff = texOff.GetPixels32();
                    Color32[] pOn = texOn.GetPixels32();

                    int changed = 0;
                    int farLeakPx = 0;
                    int minX = W, maxX = 0, minY = H, maxY = 0;
                    double sumROff = 0, sumGOff = 0, sumBOff = 0;
                    double sumROn = 0, sumGOn = 0, sumBOn = 0;
                    int flatPairsOff = 0, flatPairsOn = 0, totalPairs = 0;

                    const int expandMarginPx = 32;
                    for (int y = 0; y < H; y++)
                    {
                        int row = y * W;
                        for (int x = 0; x < W; x++)
                        {
                            int idx = row + x;
                            if (plugMask[idx])
                            {
                                sumROff += pOff[idx].r / 255.0;
                                sumGOff += pOff[idx].g / 255.0;
                                sumBOff += pOff[idx].b / 255.0;
                                sumROn += pOn[idx].r / 255.0;
                                sumGOn += pOn[idx].g / 255.0;
                                sumBOn += pOn[idx].b / 255.0;
                            }

                            int dr = Mathf.Abs(pOn[idx].r - pOff[idx].r);
                            int dg = Mathf.Abs(pOn[idx].g - pOff[idx].g);
                            int db = Mathf.Abs(pOn[idx].b - pOff[idx].b);
                            if (dr + dg + db > 12)
                            {
                                changed++;
                                if (x < minX) minX = x;
                                if (x > maxX) maxX = x;
                                if (y < minY) minY = y;
                                if (y > maxY) maxY = y;

                                // Verify changed pixel stays tightly within the plug silhouette + outline expand margin
                                if (x < plugMinX - expandMarginPx || x > plugMaxX + expandMarginPx ||
                                    y < plugMinY - expandMarginPx || y > plugMaxY + expandMarginPx)
                                {
                                    farLeakPx++;
                                }
                            }
                        }
                    }

                    // Compute block-flatness ratio over the true visible plug region
                    if (visPlugPx > 0)
                    {
                        for (int y = plugMinY; y <= plugMaxY; y++)
                        {
                            int row = y * W;
                            for (int x = plugMinX; x < plugMaxX; x++)
                            {
                                int idx = row + x;
                                if (!plugMask[idx] || !plugMask[idx + 1]) continue;
                                totalPairs++;
                                int dOff = Mathf.Abs(pOff[idx].r - pOff[idx + 1].r) + Mathf.Abs(pOff[idx].g - pOff[idx + 1].g) + Mathf.Abs(pOff[idx].b - pOff[idx + 1].b);
                                int dOn = Mathf.Abs(pOn[idx].r - pOn[idx + 1].r) + Mathf.Abs(pOn[idx].g - pOn[idx + 1].g) + Mathf.Abs(pOn[idx].b - pOn[idx + 1].b);
                                if (dOff <= 3) flatPairsOff++;
                                if (dOn <= 3) flatPairsOn++;
                            }
                        }
                    }

                    float borderLeakRatio = (W * H) > 0 ? (float)farLeakPx / (W * H) : 0f;

                    float colorDelta = 1f;
                    if (visPlugPx > 0)
                    {
                        float dR = (float)Math.Abs(sumROn / visPlugPx - sumROff / visPlugPx);
                        float dG = (float)Math.Abs(sumGOn / visPlugPx - sumGOff / visPlugPx);
                        float dB = (float)Math.Abs(sumBOn / visPlugPx - sumBOff / visPlugPx);
                        colorDelta = (dR + dG + dB) / 3f;
                    }

                    float flatOff = totalPairs > 0 ? (float)flatPairsOff / totalPairs : 0f;
                    float flatOn = totalPairs > 0 ? (float)flatPairsOn / totalPairs : 0f;

                    bool caseOk = visPlugPx >= 250 && changed >= 250 && colorDelta < 0.22f && flatOn > flatOff + 0.04f && flatOn >= 0.85f && borderLeakRatio < 0.001f;
                    if (caseOk) passedCases++;
                    else errors.Add($"{tc.id}: visPlugPx={visPlugPx} changed={changed} colorDelta={colorDelta.ToString("F4", CultureInfo.InvariantCulture)} flatOff={flatOff.ToString("F3", CultureInfo.InvariantCulture)} flatOn={flatOn.ToString("F3", CultureInfo.InvariantCulture)} farLeakPx={farLeakPx}");

                    totalChangedPixels += changed;
                    worstColorDelta = Mathf.Max(worstColorDelta, colorDelta);
                    minBlockFlatnessOn = Mathf.Min(minBlockFlatnessOn, flatOn);
                    maxOutsideLeak = Mathf.Max(maxOutsideLeak, borderLeakRatio);

                    string offRgbStr = visPlugPx > 0
                        ? $"({(sumROff / visPlugPx).ToString("F2", CultureInfo.InvariantCulture)},{(sumGOff / visPlugPx).ToString("F2", CultureInfo.InvariantCulture)},{(sumBOff / visPlugPx).ToString("F2", CultureInfo.InvariantCulture)})"
                        : "(0,0,0)";
                    string onRgbStr = visPlugPx > 0
                        ? $"({(sumROn / visPlugPx).ToString("F2", CultureInfo.InvariantCulture)},{(sumGOn / visPlugPx).ToString("F2", CultureInfo.InvariantCulture)},{(sumBOn / visPlugPx).ToString("F2", CultureInfo.InvariantCulture)})"
                        : "(0,0,0)";

                    Debug.Log(
                        $"PLUG_MOSAIC_GPU: case={tc.id} ok={caseOk} visPlugPx={visPlugPx} changedPx={changed} " +
                        $"bbox=({minX},{minY})-({maxX},{maxY}) offRGB={offRgbStr} onRGB={onRgbStr} " +
                        $"colorDelta={colorDelta.ToString("F4", CultureInfo.InvariantCulture)} " +
                        $"flatOff={flatOff.ToString("F3", CultureInfo.InvariantCulture)} flatOn={flatOn.ToString("F3", CultureInfo.InvariantCulture)} " +
                        $"farLeakPx={farLeakPx}");

                    if (!string.IsNullOrEmpty(absOutDir))
                    {
                        gridTilesOn.Add(pOn);
                        if (tc.id == "01_Scene0_Kneel_M0")
                        {
                            compareScene0On = pOn;
                            compareScene0Off = pOff;
                        }
                        else if (tc.id == "03_Scene2_Lap_M0")
                        {
                            compareScene2On = pOn;
                            compareScene2Off = pOff;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(absOutDir) && gridTilesOn.Count == 6)
                {
                    // Compose 3x2 domestic mosaic grid (downscaled 2x -> 1440x720)
                    const int tw = 480;
                    const int th = 360;
                    var grid = new Texture2D(tw * 3, th * 2, TextureFormat.RGBA32, false, false);
                    for (int t = 0; t < 6; t++)
                    {
                        int col = t % 3;
                        int rowTop = t / 3; // 0 = top row, 1 = bottom row
                        int dstY0 = (1 - rowTop) * th;
                        int dstX0 = col * tw;
                        Color32[] src = gridTilesOn[t];
                        var sub = new Color32[tw * th];
                        for (int y = 0; y < th; y++)
                        {
                            int sy = y * 2;
                            for (int x = 0; x < tw; x++)
                                sub[y * tw + x] = src[sy * W + (x * 2)];
                        }
                        grid.SetPixels32(dstX0, dstY0, tw, th, sub);
                    }
                    grid.Apply(false, false);
                    File.WriteAllBytes(Path.Combine(absOutDir, "plug_mosaic_6scenes_grid.png"), grid.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(grid);

                    if (compareScene0On != null && compareScene0Off != null && compareScene2On != null && compareScene2Off != null)
                    {
                        // 2x2 Domestic (Left) vs Overseas (Right) comparison for Scene 0 (top) & Scene 2 (bottom)
                        var cmp = new Texture2D(tw * 2, th * 2, TextureFormat.RGBA32, false, false);
                        Color32[] Down2(Color32[] src)
                        {
                            var dst = new Color32[tw * th];
                            for (int y = 0; y < th; y++)
                            {
                                int sy = y * 2;
                                for (int x = 0; x < tw; x++)
                                    dst[y * tw + x] = src[sy * W + (x * 2)];
                            }
                            return dst;
                        }
                        cmp.SetPixels32(0, th, tw, th, Down2(compareScene0On));
                        cmp.SetPixels32(tw, th, tw, th, Down2(compareScene0Off));
                        cmp.SetPixels32(0, 0, tw, th, Down2(compareScene2On));
                        cmp.SetPixels32(tw, 0, tw, th, Down2(compareScene2Off));
                        cmp.Apply(false, false);
                        File.WriteAllBytes(Path.Combine(absOutDir, "plug_mosaic_domestic_vs_overseas.png"), cmp.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(cmp);
                    }
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedRenderScale;
                foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
                if (plugCtrl != null)
                {
                    plugCtrl.SetEnablePlugMosaic(true);
                    plugCtrl.DestroyRuntimePlug();
                }

                foreach (var kv in smrOrigStates)
                {
                    if (kv.Key == null) continue;
                    kv.Key.forceMatrixRecalculationPerRender = kv.Value.forceRecalc;
                    kv.Key.updateWhenOffscreen = kv.Value.offscreen;
                }
                foreach (var entry in swappedTransparentMats)
                {
                    if (entry.mat != null && entry.origShader != null)
                        entry.mat.shader = entry.origShader;
                }
                foreach (var go in hiddenClothGos)
                {
                    if (go != null) go.SetActive(true);
                }
                if (capCamGo != null) UnityEngine.Object.DestroyImmediate(capCamGo);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (texOff != null) UnityEngine.Object.DestroyImmediate(texOff);
                if (texOn != null) UnityEngine.Object.DestroyImmediate(texOn);
            }

            bool allOk = errors.Count == 0 && passedCases == checkedCases && checkedCases > 0;
            foreach (string e in errors)
                Debug.LogError("PLUG_MOSAIC_GPU_ERROR: " + e);

            string sDelta = worstColorDelta.ToString("F4", CultureInfo.InvariantCulture);
            string sFlat = minBlockFlatnessOn.ToString("F3", CultureInfo.InvariantCulture);
            string sLeak = maxOutsideLeak.ToString("F5", CultureInfo.InvariantCulture);
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"passedCases\":{passedCases},\"checkedCases\":{checkedCases}," +
                $"\"totalChangedPixels\":{totalChangedPixels},\"worstColorDelta\":{sDelta},\"minBlockFlatnessOn\":{sFlat}," +
                $"\"maxOutsideLeak\":{sLeak},\"errors\":{errors.Count}}}");
        }

        private static Transform FindChildTransformRecursive(Transform root, string targetName)
        {
            if (root == null) return null;
            if (string.Equals(root.name, targetName, StringComparison.OrdinalIgnoreCase))
                return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform hit = FindChildTransformRecursive(root.GetChild(i), targetName);
                if (hit != null) return hit;
            }
            return null;
        }

        private static float ParseFloatArg(string name, float fallback)
        {
            string raw = GetArg(name, string.Empty);
            if (!string.IsNullOrEmpty(raw) &&
                float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                return v;
            return fallback;
        }
    }
}
#endif
