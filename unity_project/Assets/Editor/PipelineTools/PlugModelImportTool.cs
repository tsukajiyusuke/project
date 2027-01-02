#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, commercial-clean importer &amp; Prefab builder for plug models placed under
    /// Assets/GameCharacters/Common/Plug/ (zero VRChat SDK / DPS / VRCPhysBone dependency).
    /// Configures TextureImporters (sRGB Base + NormalMap), ModelImporter (Generic rig,
    /// BlendShapes enabled, Read/Write enabled, external lilToon URP material remap),
    /// builds a 4-bone SkinnedMeshRenderer Prefab, and runs a strict diagnostic audit.
    /// </summary>
    public static partial class PlugModelImportTool
    {
        public const string DefaultRootDir = "Assets/GameCharacters/Common/Plug";
        public const string DefaultFbxPath = DefaultRootDir + "/Models/GST_HBC_Plug_v01.fbx";
        public const string DefaultBaseTexPath = DefaultRootDir + "/Textures/GST_HBC_Base_PartnerMatched.png";
        public const string DefaultRawBaseTexPath = DefaultRootDir + "/Textures/GST_HBC_Base.png";
        public const string DefaultNormalTexPath = DefaultRootDir + "/Textures/GST_HBC_Normal.png";
        public const string DefaultMaterialPath = DefaultRootDir + "/Materials/GST_HBC_Plug.mat";
        public const string DefaultPrefabPath = DefaultRootDir + "/GST_HBC_Plug_v01.prefab";

        [MenuItem("Tools/VR Pipeline/Import Plug Model & Build Clean Prefab")]
        public static void ImportAndBuildInteractive()
        {
            ImportAndBuildBatch();
        }

        public static void ImportAndBuildBatch()
        {
            bool diagnoseOnly = HasFlag("-diagnoseOnly");
            string fbxPath = GetArg("-fbxPath", DefaultFbxPath);
            string baseTexPath = GetArg("-baseTexPath", DefaultBaseTexPath);
            string normalTexPath = GetArg("-normalTexPath", DefaultNormalTexPath);
            string materialPath = GetArg("-materialPath", DefaultMaterialPath);
            string prefabPath = GetArg("-prefabPath", DefaultPrefabPath);
            string defaultVariant = GetArg("-defaultVariant", "GST_HBC_STD");

            var errors = new List<string>();

            if (!File.Exists(ToAbsolutePath(fbxPath)))
                errors.Add($"Missing FBX at '{fbxPath}'");
            if (!File.Exists(ToAbsolutePath(baseTexPath)))
                errors.Add($"Missing Base texture at '{baseTexPath}'");
            if (!File.Exists(ToAbsolutePath(normalTexPath)))
                errors.Add($"Missing Normal texture at '{normalTexPath}'");

            if (errors.Count > 0)
            {
                LogResult(false, fbxPath, materialPath, prefabPath, 0, 0, 0, 0, Vector3.zero, errors);
                return;
            }

            if (!diagnoseOnly)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                ConfigureBaseTexture(baseTexPath);
                ConfigureNormalTexture(normalTexPath);

                Texture2D baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(baseTexPath);
                Texture2D normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalTexPath);
                Material mat = EnsureExternalMaterial(materialPath, baseTex, normalTex, errors);

                ConfigureFbxImporter(fbxPath, mat);
                BuildCleanPrefab(fbxPath, mat, prefabPath, defaultVariant, errors);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }

            AuditImportedPlug(fbxPath, baseTexPath, normalTexPath, materialPath, prefabPath, defaultVariant, errors);
        }

        private static void ConfigureBaseTexture(string texPath)
        {
            var ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti == null) return;

            bool dirty = false;
            if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
            if (!ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            if (ti.maxTextureSize < 2048) { ti.maxTextureSize = 2048; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.CompressedHQ) { ti.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }

        private static void ConfigureNormalTexture(string texPath)
        {
            var ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti == null) return;

            bool dirty = false;
            if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
            if (ti.sRGBTexture) { ti.sRGBTexture = false; dirty = true; }
            if (!ti.mipmapEnabled) { ti.mipmapEnabled = true; dirty = true; }
            if (ti.maxTextureSize < 512) { ti.maxTextureSize = 512; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.CompressedHQ) { ti.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }

        private static Material EnsureExternalMaterial(string materialPath, Texture2D baseTex, Texture2D normalTex, List<string> errors)
        {
            EnsureAssetFolder(Path.GetDirectoryName(materialPath)?.Replace("\\", "/") ?? DefaultRootDir + "/Materials");

            // Match SuperheroMale's MI_Superhero_Male.mat shader ("Universal Render Pipeline/Lit") so BOTH
            // lit highlights and ambient/directional shadows blend seamlessly across the pelvis-to-plug seam
            // under all 4 room brightness levels (no toon-vs-PBR seam).
            Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                     ?? Shader.Find("lilToon");
            if (sh == null)
            {
                errors.Add("Could not resolve commercial URP shader ('Universal Render Pipeline/Lit' or 'lilToon').");
                return null;
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(sh) { name = Path.GetFileNameWithoutExtension(materialPath) };
                AssetDatabase.CreateAsset(mat, materialPath);
            }
            else if (mat.shader != sh)
            {
                mat.shader = sh;
            }

            // Bind partner-matched base albedo & normal map (matched to MI_Superhero_Male.mat PBR settings)
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", baseTex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

            if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", normalTex);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1.0f);
            if (normalTex != null) mat.EnableKeyword("_NORMALMAP");

            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.26f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            if (mat.HasProperty("_OcclusionStrength")) mat.SetFloat("_OcclusionStrength", 1.0f);
            if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 1.0f);
            if (mat.HasProperty("_EnvironmentReflections")) mat.SetFloat("_EnvironmentReflections", 1.0f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0.0f); // Opaque
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0.0f);

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void ConfigureFbxImporter(string fbxPath, Material externalMat)
        {
            var mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi == null) return;

            mi.animationType = ModelImporterAnimationType.Generic;
            mi.importAnimation = false;
            mi.importBlendShapes = true;
            mi.isReadable = true;
            mi.importCameras = false;
            mi.importLights = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;

            if (externalMat != null)
            {
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "Erection"), externalMat);
            }
            mi.SaveAndReimport();
        }

        private static void BuildCleanPrefab(
            string fbxPath,
            Material externalMat,
            string prefabPath,
            string defaultVariant,
            List<string> errors)
        {
            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null)
            {
                errors.Add($"Failed to load imported FBX GameObject at '{fbxPath}'.");
                return;
            }

            GameObject instance = PrefabUtility.InstantiatePrefab(fbxAsset) as GameObject;
            if (instance == null)
            {
                errors.Add($"Failed to instantiate FBX '{fbxPath}'.");
                return;
            }

            try
            {
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                instance.name = Path.GetFileNameWithoutExtension(prefabPath);
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;

                var smrs = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                bool anyMatchedDefault = false;
                foreach (var smr in smrs)
                {
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    if (externalMat != null)
                    {
                        var mats = new Material[Mathf.Max(1, smr.sharedMaterials.Length)];
                        for (int i = 0; i < mats.Length; i++) mats[i] = externalMat;
                        smr.sharedMaterials = mats;
                    }
                    bool isDefault = string.Equals(smr.gameObject.name, defaultVariant, StringComparison.OrdinalIgnoreCase);
                    if (isDefault) anyMatchedDefault = true;
                    smr.gameObject.SetActive(isDefault);
                }
                if (!anyMatchedDefault && smrs.Length > 0)
                    smrs[0].gameObject.SetActive(true);

                // Strip any Animator added by Generic FBX import since this is a clean reusable rig Prefab
                var anim = instance.GetComponent<Animator>();
                if (anim != null) UnityEngine.Object.DestroyImmediate(anim);

                PrefabUtility.SaveAsPrefabAsset(instance, prefabPath, out bool saved);
                if (!saved)
                    errors.Add($"PrefabUtility.SaveAsPrefabAsset failed for '{prefabPath}'.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void AuditImportedPlug(
            string fbxPath,
            string baseTexPath,
            string normalTexPath,
            string materialPath,
            string prefabPath,
            string defaultVariant,
            List<string> errors)
        {
            var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(baseTexPath);
            var normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalTexPath);
            var normalTi = AssetImporter.GetAtPath(normalTexPath) as TextureImporter;
            var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

            if (baseTex == null) errors.Add("Base texture asset failed to load");
            if (normalTex == null) errors.Add("Normal texture asset failed to load");
            if (normalTi == null || normalTi.textureType != TextureImporterType.NormalMap)
                errors.Add($"Normal texture '{normalTexPath}' is not configured as NormalMap");
            if (mat == null || mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                errors.Add($"External material '{materialPath}' has missing or error shader");
            if (mat != null && mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != baseTex)
                errors.Add($"External material _BaseMap does not match '{baseTexPath}'");
            if (mat != null && mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != baseTex)
                errors.Add($"External material _MainTex does not match '{baseTexPath}'");
            if (mat != null && mat.HasProperty("_BumpMap") && mat.GetTexture("_BumpMap") != normalTex)
                errors.Add("External material _BumpMap does not match GST_HBC_Normal");

            int smrCount = 0;
            int activeSmrCount = 0;
            int boneCount = 0;
            int blendShapeCount = 0;
            int totalVerts = 0;
            Vector3 boundsSize = Vector3.zero;

            if (prefab == null)
            {
                errors.Add($"Prefab '{prefabPath}' not found");
            }
            else
            {
                int missingScripts = 0;
                foreach (var tr in prefab.GetComponentsInChildren<Transform>(true))
                {
                    missingScripts += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(tr.gameObject);
                    foreach (var comp in tr.GetComponents<Component>())
                    {
                        if (comp == null) continue;
                        string ns = comp.GetType().Namespace ?? string.Empty;
                        if (ns.StartsWith("VRC", StringComparison.OrdinalIgnoreCase) ||
                            comp.GetType().Name.StartsWith("VRC", StringComparison.OrdinalIgnoreCase))
                        {
                            errors.Add($"Forbidden VRC component found on '{tr.name}': {comp.GetType().FullName}");
                        }
                    }
                }
                if (missingScripts > 0)
                    errors.Add($"Prefab contains {missingScripts} missing script component(s)");

                var smrs = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                int baseSmrCount = 0;
                foreach (var smr in smrs)
                {
                    if (smr.quality != SkinQuality.Bone4)
                        errors.Add($"SMR '{smr.name}' skin quality is {smr.quality}, expected Bone4");
                    if (smr.bones != null)
                        boneCount = Mathf.Max(boneCount, smr.bones.Length);

                    bool isMosaicSmr = IsMosaicOverlayObject(smr.gameObject);
                    if (isMosaicSmr)
                    {
                        if (smr.sharedMaterial == null || smr.sharedMaterial.shader == null ||
                            smr.sharedMaterial.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                            errors.Add($"Mosaic SMR '{smr.name}' has missing or error material/shader");
                        continue;
                    }

                    baseSmrCount++;
                    if (smr.gameObject.activeSelf) activeSmrCount++;
                    if (smr.sharedMaterial != mat)
                        errors.Add($"SMR '{smr.name}' does not reference external material '{materialPath}'");
                    if (smr.sharedMesh != null)
                    {
                        totalVerts += smr.sharedMesh.vertexCount;
                        blendShapeCount = Mathf.Max(blendShapeCount, smr.sharedMesh.blendShapeCount);
                        if (smr.gameObject.activeSelf)
                            boundsSize = smr.sharedMesh.bounds.size;
                    }
                }
                smrCount = baseSmrCount;
                if (smrCount < 1 || activeSmrCount != 1)
                    errors.Add($"Expected >=1 base SMR and exactly 1 active default variant ('{defaultVariant}'), got total={smrCount} active={activeSmrCount}");
            }

            bool ok = errors.Count == 0;
            LogResult(ok, fbxPath, materialPath, prefabPath, smrCount, boneCount, totalVerts, blendShapeCount, boundsSize, errors);
        }

        private static void LogResult(
            bool ok,
            string fbxPath,
            string materialPath,
            string prefabPath,
            int smrCount,
            int boneCount,
            int totalVerts,
            int blendShapeCount,
            Vector3 boundsSize,
            List<string> errors)
        {
            foreach (var e in errors)
                Debug.LogError("PLUG_IMPORT_ERROR: " + e);

            var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            string shaderName = mat != null && mat.shader != null ? mat.shader.name : "null";
            Debug.Log(
                $"PLUG_IMPORT_DIAG: ok={ok} prefab='{prefabPath}' shader='{shaderName}' " +
                $"smrs={smrCount} bones={boneCount} totalVerts={totalVerts} blendShapes={blendShapeCount} " +
                $"boundsSize=({boundsSize.x:F4},{boundsSize.y:F4},{boundsSize.z:F4}) errors={errors.Count}");
            Debug.Log(
                $"RESULT_JSON: {{\"ok\":{(ok ? "true" : "false")},\"smrs\":{smrCount},\"bones\":{boneCount},\"totalVerts\":{totalVerts},\"blendShapes\":{blendShapeCount},\"shader\":\"{shaderName}\",\"errors\":{errors.Count}}}");
        }

        private static void EnsureAssetFolder(string assetFolderPath)
        {
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string ToAbsolutePath(string assetRelPath)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.GetFullPath(Path.Combine(projectRoot, assetRelPath));
        }

        private static bool HasFlag(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                        return string.Equals(args[i + 1], "true", StringComparison.OrdinalIgnoreCase);
                    return true;
                }
            }
            return false;
        }

        private static string GetArg(string name, string fallback)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }

        public static void DiagnosePlugGeometryAndScenesBatch()
        {
            // 1. Measure exact Unity-space bones & vertex geometry of GST_HBC_Plug_v01.prefab
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
            if (prefab == null)
            {
                Debug.LogError("PLUG_SCENE_DIAG: Missing prefab " + DefaultPrefabPath);
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            GameObject inst = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            try
            {
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.transform.localScale = Vector3.one;

                foreach (var tr in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (tr.name.StartsWith("GST_HBC", StringComparison.Ordinal))
                    {
                        Vector3 p = inst.transform.InverseTransformPoint(tr.position);
                        Debug.Log($"PLUG_GEOM_BONE: {tr.name} pos=({p.x:F5},{p.y:F5},{p.z:F5})");
                    }
                }

                var stdSmr = inst.transform.Find("GST_HBC_STD")?.GetComponent<SkinnedMeshRenderer>();
                if (stdSmr != null)
                {
                    var baked = new Mesh();
                    stdSmr.BakeMesh(baked);
                    Vector3[] verts = baked.vertices;
                    Matrix4x4 m2r = inst.transform.worldToLocalMatrix * stdSmr.transform.localToWorldMatrix;
                    Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    Vector3 tipV = Vector3.zero;
                    float maxDistAlongNegZ = float.MinValue, maxDistAlongPosZ = float.MinValue;
                    float maxDistAlongPosY = float.MinValue, maxDistAlongNegY = float.MinValue;
                    Vector3 tipPosZ = Vector3.zero, tipNegZ = Vector3.zero, tipPosY = Vector3.zero, tipNegY = Vector3.zero;

                    var rootVerts = new Vector3[verts.Length];
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = m2r.MultiplyPoint3x4(verts[i]);
                        rootVerts[i] = v;
                        bMin = Vector3.Min(bMin, v);
                        bMax = Vector3.Max(bMax, v);
                        if (v.z > maxDistAlongPosZ) { maxDistAlongPosZ = v.z; tipPosZ = v; }
                        if (-v.z > maxDistAlongNegZ) { maxDistAlongNegZ = -v.z; tipNegZ = v; }
                        if (v.y > maxDistAlongPosY) { maxDistAlongPosY = v.y; tipPosY = v; }
                        if (-v.y > maxDistAlongNegY) { maxDistAlongNegY = -v.y; tipNegY = v; }
                    }
                    tipV = tipPosZ;

                    // Compute shaft axis from GST_HBC.001 to GST_HBC.005
                    Transform b0 = FindChildRecursive(inst.transform, "GST_HBC.001");
                    Transform b5 = FindChildRecursive(inst.transform, "GST_HBC.005");
                    Transform bL = FindChildRecursive(inst.transform, "GST_HBC_L.002");
                    Transform bR = FindChildRecursive(inst.transform, "GST_HBC_R.002");
                    Vector3 p0 = b0 != null ? inst.transform.InverseTransformPoint(b0.position) : Vector3.zero;
                    Vector3 p5 = b5 != null ? inst.transform.InverseTransformPoint(b5.position) : Vector3.forward;
                    Vector3 shaftDir = (p5 - p0).normalized;
                    Vector3 scrotMid = (bL != null && bR != null)
                        ? 0.5f * (inst.transform.InverseTransformPoint(bL.position) + inst.transform.InverseTransformPoint(bR.position))
                        : Vector3.down;
                    Vector3 ventralDir = Vector3.ProjectOnPlane(scrotMid - p0, shaftDir).normalized;
                    Vector3 dorsalDir = -ventralDir;

                    // Project all vertices onto shaftDir starting from p0 to measure exact shaft length & mid-shaft radius
                    float minT = float.MaxValue, maxT = float.MinValue;
                    float midRadSum = 0f; int midRadCnt = 0; float midRadMax = 0f;
                    foreach (var v in rootVerts)
                    {
                        float t = Vector3.Dot(v - p0, shaftDir);
                        if (t < minT) minT = t;
                        if (t > maxT) maxT = t;
                    }
                    float totalLen = maxT - minT;
                    foreach (var v in rootVerts)
                    {
                        float t = Vector3.Dot(v - p0, shaftDir);
                        if (t >= minT + totalLen * 0.40f && t <= minT + totalLen * 0.75f)
                        {
                            Vector3 perp = (v - p0) - shaftDir * t;
                            float r = perp.magnitude;
                            midRadSum += r;
                            midRadCnt++;
                            if (r > midRadMax) midRadMax = r;
                        }
                    }
                    Debug.Log(
                        $"PLUG_GEOM_STD: bMin=({bMin.x:F4},{bMin.y:F4},{bMin.z:F4}) bMax=({bMax.x:F4},{bMax.y:F4},{bMax.z:F4}) " +
                        $"tipPosZ=({tipPosZ.x:F4},{tipPosZ.y:F4},{tipPosZ.z:F4}) tipNegZ=({tipNegZ.x:F4},{tipNegZ.y:F4},{tipNegZ.z:F4}) " +
                        $"tipPosY=({tipPosY.x:F4},{tipPosY.y:F4},{tipPosY.z:F4}) tipNegY=({tipNegY.x:F4},{tipNegY.y:F4},{tipNegY.z:F4})");
                    Debug.Log(
                        $"PLUG_GEOM_AXIS: p0=({p0.x:F4},{p0.y:F4},{p0.z:F4}) shaftDir=({shaftDir.x:F4},{shaftDir.y:F4},{shaftDir.z:F4}) " +
                        $"dorsalDir=({dorsalDir.x:F4},{dorsalDir.y:F4},{dorsalDir.z:F4}) " +
                        $"tRange=[{minT:F4},{maxT:F4}] len={totalLen:F4}m midRadAvg={(midRadCnt > 0 ? midRadSum / midRadCnt : 0f):F4}m midRadMax={midRadMax:F4}m");
                    UnityEngine.Object.DestroyImmediate(baked);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }

            // 2. Open PlayableScene and inspect plugBase/plugAxis/partner orientation across all 6 partner controllers!
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("PLUG_SCENE_DIAG: Failed to open MilltinaPlayableScene");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
            var anim = milltina != null ? milltina.GetComponent<Animator>() : null;
            var gpz = milltina != null ? milltina.GetComponent<GPZOpenXRContactBridge>() : null;
            var softBody = milltina != null ? milltina.GetComponent<SoftBodyBreastController>() : null;
            var seizaCtrl = milltina != null ? milltina.GetComponent<SeizaSupinePartnerController>() : null;
            var forearmCtrl = milltina != null ? milltina.GetComponent<ForearmLegGrabPartnerController>() : null;
            var kneelCtrl = milltina != null ? milltina.GetComponent<KneelUprightPartnerController>() : null;
            var kneel02Ctrl = milltina != null ? milltina.GetComponent<Kneel02PartnerController>() : null;
            var allFoursCtrl = milltina != null ? milltina.GetComponent<AllFoursUpperBodyPostureController>() : null;
            var supineCtrl = milltina != null ? milltina.GetComponent<SupineStraddlePartnerController>() : null;

            if (seizaCtrl != null) seizaCtrl.forceSpawnPartnerInEditMode = true;

            var cases = new (string label, int postureMode, int motionIdx, string stateName)[]
            {
                ("S0_Kneel_M0", 0, 0, "Kneel_01"),
                ("S1_KneelN_M6", 0, 6, "Kneel_07_N02_0"),
                ("S2_Lap_M0", 1, 0, "Lap_01"),
                ("S2_Lap_M7_Forearm", 1, 7, "Lap_08_Forearm"),
                ("S3_AllFours_M0", 2, 0, "AllFours_01"),
                ("S4_Supine_M0", 3, 0, "Supine_01"),
            };

            // Wire RuntimePlugVisualController transiently (read-only diag) to verify exact 6-scene alignment before committing!
            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>() ?? milltina.AddComponent<RuntimePlugVisualController>();
            plugCtrl.EditorBindPrefab(prefab, 0.015f);

            var handRig = milltina.GetComponent<SelfHandBreastRigController>();
            var springBones = milltina.GetComponentsInChildren<VRM.VRMSpringBone>(true);

            // Prime animator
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

                Transform plugTf = gpz != null ? gpz.worldPlugTransform : null;
                GameObject partnerGo =
                    (seizaCtrl != null && seizaCtrl.SeizaPartnerActive && seizaCtrl.ActivePartnerInstance != null) ? seizaCtrl.ActivePartnerInstance :
                    (forearmCtrl != null && forearmCtrl.ForearmLegGrabActive && forearmCtrl.ActivePartnerInstance != null) ? forearmCtrl.ActivePartnerInstance :
                    (kneel02Ctrl != null && kneel02Ctrl.Kneel02PartnerActive && kneel02Ctrl.ActivePartnerInstance != null) ? kneel02Ctrl.ActivePartnerInstance :
                    (kneelCtrl != null && kneelCtrl.KneelPartnerActive && kneelCtrl.ActivePartnerInstance != null) ? kneelCtrl.ActivePartnerInstance :
                    (allFoursCtrl != null && (allFoursCtrl.allFoursActive || allFoursCtrl.HasActiveAllFoursStates) && allFoursCtrl.ActivePartnerInstance != null) ? allFoursCtrl.ActivePartnerInstance :
                    (supineCtrl != null && supineCtrl.SupineStraddleActive && supineCtrl.ActivePartnerInstance != null) ? supineCtrl.ActivePartnerInstance : null;

                string pInfo = "partner=null";
                if (partnerGo != null)
                {
                    var pAnim = partnerGo.GetComponentInChildren<Animator>(true);
                    Transform pHips = pAnim != null && pAnim.isHuman ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Transform pChest = pAnim != null && pAnim.isHuman ? (pAnim.GetBoneTransform(HumanBodyBones.Chest) ?? pAnim.GetBoneTransform(HumanBodyBones.Spine)) : null;
                    Vector3 torsoUp = (pHips != null && pChest != null) ? (pChest.position - pHips.position).normalized : partnerGo.transform.up;
                    float dotPlugUp = plugTf != null ? Vector3.Dot(plugTf.up, Vector3.ProjectOnPlane(torsoUp, plugTf.forward).normalized) : 0f;
                    float dotVisUp = plugTf != null ? Vector3.Dot(plugCtrl.LastDorsalUpWorld, Vector3.ProjectOnPlane(torsoUp, plugTf.forward).normalized) : 0f;
                    float hipsDist = (plugTf != null && pHips != null) ? Vector3.Distance(plugTf.position, pHips.position) : -1f;
                    Vector3 hipsToBaseLocal = (plugTf != null && pHips != null)
                        ? new Vector3(
                            Vector3.Dot(plugTf.position - pHips.position, plugTf.right),
                            Vector3.Dot(plugTf.position - pHips.position, Vector3.ProjectOnPlane(torsoUp, plugTf.forward).normalized),
                            Vector3.Dot(plugTf.position - pHips.position, plugTf.forward))
                        : Vector3.zero;
                    pInfo = $"partner={partnerGo.name} dotRawPlugUp={dotPlugUp:F2} dotVisUp={dotVisUp:F2} hipsToBase=({hipsToBaseLocal.x:F3},{hipsToBaseLocal.y:F3},{hipsToBaseLocal.z:F3}) dHips={hipsDist:F3}";
                }

                float len = gpz != null
                    ? ((gpz.activeSocketMode == CleavageSocketMode.NippleLeft || gpz.activeSocketMode == CleavageSocketMode.NippleRight)
                        ? gpz.nipplePlugLengthMeters : gpz.plugLengthMeters)
                    : 0f;
                Debug.Log(
                    $"PLUG_SCENE_CASE[{tc.label}]: ctrl={plugCtrl.LastActiveControllerName} vis={plugCtrl.IsPlugVisible} " +
                    $"mode={(gpz != null ? gpz.activeSocketMode.ToString() : "null")} " +
                    $"plug={(plugTf != null ? plugTf.name : "null")} base={(plugTf != null ? plugTf.position.ToString("F3") : "null")} " +
                    $"fwd={(plugTf != null ? plugTf.forward.ToString("F2") : "null")} visUp={plugCtrl.LastDorsalUpWorld.ToString("F2")} " +
                    $"len={len:F3} tipErrMm={plugCtrl.LastTipErrorMeters * 1000f:F2} {pInfo}");
            }

            plugCtrl.DestroyRuntimePlug();
            Debug.Log("RESULT_JSON: {\"ok\":true}");
        }

        [MenuItem("Tools/VR Pipeline/Wire Plug Visual In Playable Scene")]
        public static void WirePlugVisualInPlayableSceneInteractive()
        {
            WirePlugVisualInPlayableSceneBatch();
        }

        /// <summary>
        /// Wires RuntimePlugVisualController (GST_HBC_Plug_v01.prefab) onto Milltina inside
        /// MilltinaPlayableScene.unity (non-destructively leaving Milltina_Base.prefab untouched),
        /// verifies alignment/orientation across all 5 scenes / 6 partner controllers, and saves.
        /// Supports -diagnoseOnly true for read-only verification.
        /// </summary>
        public static void WirePlugVisualInPlayableSceneBatch()
        {
            bool diagnoseOnly = HasFlag("-diagnoseOnly");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
            if (prefab == null)
            {
                Debug.LogError("PLUG_WIRE_ERROR: Missing plug prefab at " + DefaultPrefabPath);
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("PLUG_WIRE_ERROR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
            if (milltina == null)
            {
                Debug.LogError("PLUG_WIRE_ERROR: Milltina root not found in scene");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();
            if (!diagnoseOnly)
            {
                if (plugCtrl == null)
                    plugCtrl = milltina.AddComponent<RuntimePlugVisualController>();
                plugCtrl.EditorBindPrefab(prefab, embedMeters: 0.015f);
                EditorUtility.SetDirty(plugCtrl);
                EditorSceneManager.MarkSceneDirty(scene);
                bool saved = EditorSceneManager.SaveScene(scene);
                Debug.Log($"PLUG_WIRE_SAVE: saved={saved} prefab='{DefaultPrefabPath}' on='{milltina.name}'");
            }

            VerifyAndOptionallyCaptureAllScenes(milltina, captureDir: null);
        }

        /// <summary>
        /// Refreshes GST_HBC_Base_PartnerMatched.png &amp; URP Lit GST_HBC_Plug.mat, verifies the asset,
        /// and captures updated 6-scene GPU preview PNGs in one pass (must be run with -Graphics).
        /// </summary>
        public static void ApplyPartnerSkinMatchAndCapturePreviewBatch()
        {
            ImportAndBuildBatch();
            CaptureAllScenesPlugPreviewBatch();
        }

        /// <summary>
        /// Renders crisp close-up GPU preview PNGs for all 5 scenes / 6 partner controllers
        /// (must be run with -Graphics) and verifies framing, non-black luma, and 0mm tip error.
        /// </summary>
        public static void CaptureAllScenesPlugPreviewBatch()
        {
            string outDir = GetArg("-outDir", "work_unity/previews/plug_integration");
            string absOutDir = Path.IsPathRooted(outDir)
                ? outDir
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outDir));
            Directory.CreateDirectory(absOutDir);

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("PLUG_PREVIEW_ERROR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina");
            if (milltina == null)
            {
                Debug.LogError("PLUG_PREVIEW_ERROR: Milltina root not found");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            VerifyAndOptionallyCaptureAllScenes(milltina, captureDir: absOutDir);
        }

        private static void VerifyAndOptionallyCaptureAllScenes(GameObject milltina, string captureDir)
        {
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

            var errors = new List<string>();
            if (plugCtrl == null || plugCtrl.PlugVisualPrefab == null)
            {
                errors.Add("RuntimePlugVisualController missing or plugVisualPrefab unassigned on Milltina");
                Debug.LogError("PLUG_VERIFY_ERROR: " + errors[0]);
                Debug.Log("RESULT_JSON: {\"ok\":false,\"errors\":1}");
                return;
            }

            if (seizaCtrl != null) seizaCtrl.forceSpawnPartnerInEditMode = true;

            var cases = new (string id, string title, int postureMode, int motionIdx, Vector3 camDirLocal, float camDist, float lookUpOffset)[]
            {
                // Local dir relative to Milltina (X=right, Y=up, Z=forward):
                // Kneel / KneelN: partner is at +Z facing -Z; look from front-high 3/4 (-Z side / slightly above) past Milltina's shoulder into partner pelvis & cleavage!
                ("01_Scene0_Kneel_M0",      "Scene 1: Kneel (M1)",              0, 0, new Vector3( 0.68f, 0.56f, -0.47f), 0.50f,  0.01f),
                ("02_Scene1_KneelN_M6",     "Scene 2: Kneel B / N-Series (M1)", 0, 6, new Vector3( 0.62f, 0.58f, -0.52f), 0.48f,  0.01f),
                // Lap (M1 & M8): Milltina sits on supine partner; look from front-above 3/4 (+Z, +Y, +X) right into cleavage + plug tip + partner thighs!
                ("03_Scene2_Lap_M0",        "Scene 3: On Lap (M1)",             1, 0, new Vector3( 0.52f, 0.58f,  0.63f), 0.48f,  0.02f),
                ("04_Scene2_Lap_M7_Forearm","Scene 3: On Lap Forearm (M8)",     1, 7, new Vector3( 0.60f, 0.52f,  0.60f), 0.50f,  0.02f),
                // AllFours: Milltina on hands/knees over supine partner; look from low-side-front (+X, slight +Z, low +Y) under torso directly at plug & breasts!
                ("05_Scene3_AllFours_M0",   "Scene 4: All Fours (M1)",          2, 0, new Vector3( 0.90f, 0.14f,  0.41f), 0.52f,  0.00f),
                // Supine: Milltina supine, partner straddling; look from side-high 3/4 (+X, +Y, +Z) down at cleavage + horizontal plug + partner pelvis!
                ("06_Scene4_Supine_M0",     "Scene 5: Supine Straddle (M1)",    3, 0, new Vector3( 0.80f, 0.48f,  0.36f), 0.50f,  0.01f),
            };

            // Hide Milltina chest/top clothing in memory ONLY during preview capture so breast-to-plug
            // contact and partner groin junction are unobstructed (never saved to scene).
            var hiddenClothGos = new List<GameObject>();
            if (!string.IsNullOrEmpty(captureDir))
            {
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
                        hiddenClothGos.Add(r.gameObject);
                        r.gameObject.SetActive(false);
                    }
                }
            }

            bool doRender = !string.IsNullOrEmpty(captureDir);
            var matBackups = new List<(Material mat, Shader origSh, int origQ)>();
            var smrBackups = new List<(SkinnedMeshRenderer smr, bool prevForce, bool prevOffscreen)>();
            var hiddenCanvases = new List<Canvas>();
            Camera capCam = null;
            GameObject capCamGo = null;
            RenderTexture rt = null;
            Texture2D readTex = null;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            float savedRenderScale = rp != null ? rp.renderScale : 1f;

            void GuardAllSmrs()
            {
                var allSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < allSmrs.Length; i++)
                {
                    var smr = allSmrs[i];
                    if (smr == null) continue;
                    bool already = false;
                    for (int k = 0; k < smrBackups.Count; k++)
                        if (smrBackups[k].smr == smr) { already = true; break; }
                    if (!already)
                        smrBackups.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }
                if (doRender)
                    matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs));
            }

            try
            {
                if (doRender)
                {
                    ShaderUtil.allowAsyncCompilation = false;
                    if (rp != null) rp.renderScale = 1.0f;

                    foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (c != null && c.enabled)
                        {
                            hiddenCanvases.Add(c);
                            c.enabled = false;
                        }
                    }

                    capCamGo = new GameObject("__PlugPreviewCam");
                    capCam = capCamGo.AddComponent<Camera>();
                    capCam.fieldOfView = 36f;
                    capCam.nearClipPlane = 0.03f;
                    capCam.farClipPlane = 30f;
                    capCam.allowMSAA = false;
                    capCam.stereoTargetEye = StereoTargetEyeMask.None;
                    capCam.cullingMask = ~(1 << 5); // exclude UI layer
                    var urpData = capCamGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    urpData.renderPostProcessing = true;

                    rt = new RenderTexture(960, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    readTex = new Texture2D(960, 720, TextureFormat.RGBA32, false, false);
                    capCam.targetTexture = rt;
                }

                if (anim != null) anim.Rebind();
                int passedScenes = 0;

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

                    Transform plugTf = gpz != null ? gpz.worldPlugTransform : null;
                    bool visOk = plugCtrl.IsPlugVisible && plugTf != null;
                    bool pelvisLockedOk = plugCtrl.IsUsingPelvisLockedBase;
                    bool angleOk = plugCtrl.LastShaftAngleErrorDeg < 1.0f;

                    // Verify anatomical dorsal up against active partner torso
                    GameObject partnerGo =
                        (seizaCtrl != null && seizaCtrl.SeizaPartnerActive && seizaCtrl.ActivePartnerInstance != null) ? seizaCtrl.ActivePartnerInstance :
                        (forearmCtrl != null && forearmCtrl.ForearmLegGrabActive && forearmCtrl.ActivePartnerInstance != null) ? forearmCtrl.ActivePartnerInstance :
                        (kneel02Ctrl != null && kneel02Ctrl.Kneel02PartnerActive && kneel02Ctrl.ActivePartnerInstance != null) ? kneel02Ctrl.ActivePartnerInstance :
                        (kneelCtrl != null && kneelCtrl.KneelPartnerActive && kneelCtrl.ActivePartnerInstance != null) ? kneelCtrl.ActivePartnerInstance :
                        (allFoursCtrl != null && (allFoursCtrl.allFoursActive || allFoursCtrl.HasActiveAllFoursStates) && allFoursCtrl.ActivePartnerInstance != null) ? allFoursCtrl.ActivePartnerInstance :
                        (supineCtrl != null && supineCtrl.SupineStraddleActive && supineCtrl.ActivePartnerInstance != null) ? supineCtrl.ActivePartnerInstance : null;

                    float dotVisUp = 1f;
                    if (partnerGo != null && plugTf != null)
                    {
                        var pAnim = partnerGo.GetComponentInChildren<Animator>(true);
                        Transform pHips = pAnim != null && pAnim.isHuman ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                        Transform pChest = pAnim != null && pAnim.isHuman ? (pAnim.GetBoneTransform(HumanBodyBones.Chest) ?? pAnim.GetBoneTransform(HumanBodyBones.Spine)) : null;
                        Vector3 torsoUp = (pHips != null && pChest != null) ? (pChest.position - pHips.position).normalized : partnerGo.transform.up;
                        Vector3 projTorso = Vector3.ProjectOnPlane(torsoUp, plugTf.forward);
                        if (projTorso.sqrMagnitude > 1e-6f)
                            dotVisUp = Vector3.Dot(plugCtrl.LastDorsalUpWorld, projTorso.normalized);
                    }
                    bool rollOk = dotVisUp > 0.90f;

                    string renderInfo = string.Empty;
                    bool renderOk = true;
                    if (doRender && visOk)
                    {
                        GuardAllSmrs();

                        // Frame a crisp unobstructed 3/4 close-up centered on plug midpoint so BOTH
                        // partner groin junction AND Milltina cleavage entry + plug tip are visible!
                        Vector3 plugMid = 0.5f * (plugCtrl.LastVisualBaseWorld + plugCtrl.LastVisualTipWorld);
                        Vector3 millFwd = milltina.transform.forward;
                        Vector3 millRight = milltina.transform.right;
                        Vector3 viewDir = (millRight * tc.camDirLocal.x + Vector3.up * tc.camDirLocal.y + millFwd * tc.camDirLocal.z).normalized;
                        capCamGo.transform.position = plugMid + viewDir * tc.camDist;
                        capCamGo.transform.LookAt(plugMid + Vector3.up * tc.lookUpOffset, Vector3.up);

                        // Warm-up + final render with plug visible
                        capCam.Render();
                        GL.Flush();
                        capCam.Render();

                        RenderTexture prevRt = RenderTexture.active;
                        RenderTexture.active = rt;
                        readTex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                        readTex.Apply();
                        RenderTexture.active = prevRt;

                        string pngPath = Path.Combine(captureDir, tc.id + ".png");
                        File.WriteAllBytes(pngPath, readTex.EncodeToPNG());

                        Color32[] pxWithPlug = readTex.GetPixels32();

                        // Instant visibility diff render (hide plug for 1 frame to measure exact unobstructed plug pixel count & plug RGB!)
                        int visiblePlugPx = 0;
                        Vector3 plugRgbSum = Vector3.zero;
                        if (plugCtrl.ActivePlugInstance != null)
                        {
                            plugCtrl.ActivePlugInstance.SetActive(false);
                            capCam.Render();
                            prevRt = RenderTexture.active;
                            RenderTexture.active = rt;
                            readTex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                            readTex.Apply();
                            RenderTexture.active = prevRt;
                            Color32[] pxNoPlug = readTex.GetPixels32();
                            plugCtrl.ActivePlugInstance.SetActive(true);
                            for (int p = 0; p < pxWithPlug.Length; p++)
                            {
                                int d = Mathf.Abs(pxWithPlug[p].r - pxNoPlug[p].r)
                                      + Mathf.Abs(pxWithPlug[p].g - pxNoPlug[p].g)
                                      + Mathf.Abs(pxWithPlug[p].b - pxNoPlug[p].b);
                                if (d > 18)
                                {
                                    visiblePlugPx++;
                                    plugRgbSum += new Vector3(pxWithPlug[p].r, pxWithPlug[p].g, pxWithPlug[p].b);
                                }
                            }
                        }
                        Vector3 plugAvgRgb = visiblePlugPx > 0 ? plugRgbSum / (visiblePlugPx * 255f) : Vector3.zero;

                        // Numeric non-black & viewport-framing audit (never loads image into LLM context!)
                        double lumSum = 0; int nonBlack = 0;
                        for (int p = 0; p < pxWithPlug.Length; p++)
                        {
                            float l = (0.2126f * pxWithPlug[p].r + 0.7152f * pxWithPlug[p].g + 0.0722f * pxWithPlug[p].b) / 255f;
                            lumSum += l;
                            if (l > 0.03f) nonBlack++;
                        }
                        float avgLum = (float)(lumSum / pxWithPlug.Length);
                        float nonBlackPct = (float)nonBlack / pxWithPlug.Length;
                        Vector3 vpBase = capCam.WorldToViewportPoint(plugCtrl.LastVisualBaseWorld);
                        Vector3 vpTip = capCam.WorldToViewportPoint(plugCtrl.LastVisualTipWorld);
                        bool inFrame = vpBase.z > 0.05f && vpTip.z > 0.05f &&
                                       vpBase.x > 0.08f && vpBase.x < 0.92f && vpBase.y > 0.08f && vpBase.y < 0.92f &&
                                       vpTip.x > 0.08f && vpTip.x < 0.92f && vpTip.y > 0.08f && vpTip.y < 0.92f;
                        renderOk = avgLum > 0.06f && nonBlackPct > 0.70f && inFrame && visiblePlugPx >= 500;
                        renderInfo = $" png='{tc.id}.png' avgLum={avgLum:F3} nonBlack={nonBlackPct:P1} visPlugPx={visiblePlugPx} plugRGB=({plugAvgRgb.x:F2},{plugAvgRgb.y:F2},{plugAvgRgb.z:F2}) vpBase=({vpBase.x:F2},{vpBase.y:F2}) vpTip=({vpTip.x:F2},{vpTip.y:F2}) inFrame={inFrame}";
                    }

                    bool caseOk = visOk && pelvisLockedOk && angleOk && rollOk && renderOk;
                    if (caseOk) passedScenes++;
                    else errors.Add($"{tc.id}: visOk={visOk} pelvisLock={pelvisLockedOk} angleOk={angleOk}(angErr={plugCtrl.LastShaftAngleErrorDeg:F2}deg) rollOk={rollOk}(dot={dotVisUp:F2}) renderOk={renderOk}");

                    float baseDistMm = plugTf != null ? Vector3.Distance(plugCtrl.LastVisualBaseWorld, plugTf.position) * 1000f : -1f;
                    Debug.Log(
                        $"PLUG_VERIFY_SCENE[{tc.id}]: ok={caseOk} ctrl={plugCtrl.LastActiveControllerName} pelvisLock={pelvisLockedOk} " +
                        $"mode={(gpz != null ? gpz.activeSocketMode.ToString() : "null")} bendDeg={plugCtrl.LastShaftBendAngleDeg:F1} " +
                        $"angErrDeg={plugCtrl.LastShaftAngleErrorDeg:F2} baseDeltaMm={baseDistMm:F1} tipDeltaMm={plugCtrl.LastTipErrorMeters * 1000f:F1} " +
                        $"dotVisUp={dotVisUp:F2} partner={(partnerGo != null ? partnerGo.name : "null")}{renderInfo}");
                }

                bool allOk = errors.Count == 0 && passedScenes == cases.Length;
                foreach (var e in errors) Debug.LogError("PLUG_VERIFY_ERROR: " + e);
                Debug.Log($"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"passedScenes\":{passedScenes},\"totalScenes\":{cases.Length},\"errors\":{errors.Count}}}");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedRenderScale;
                for (int i = matBackups.Count - 1; i >= 0; i--)
                    if (matBackups[i].mat != null && matBackups[i].origSh != null)
                    {
                        matBackups[i].mat.shader = matBackups[i].origSh;
                        matBackups[i].mat.renderQueue = matBackups[i].origQ;
                    }
                for (int i = 0; i < smrBackups.Count; i++)
                {
                    if (smrBackups[i].smr != null)
                    {
                        smrBackups[i].smr.forceMatrixRecalculationPerRender = smrBackups[i].prevForce;
                        smrBackups[i].smr.updateWhenOffscreen = smrBackups[i].prevOffscreen;
                    }
                }
                foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
                foreach (var g in hiddenClothGos) if (g != null) g.SetActive(true);
                if (capCam != null) capCam.targetTexture = null;
                if (capCamGo != null) UnityEngine.Object.DestroyImmediate(capCamGo);
                if (readTex != null) UnityEngine.Object.DestroyImmediate(readTex);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                plugCtrl.DestroyRuntimePlug();
            }
        }

        private static Transform FindChildRecursive(Transform root, string name)
        {
            if (root == null) return null;
            if (string.Equals(root.name, name, StringComparison.Ordinal)) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindChildRecursive(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>
        /// Non-destructive T-pose preview of SuperheroMale with GST_HBC_Plug_v01's base &amp; L/R bulges
        /// locked rigidly to the pelvis while ONLY the shaft chain (GST_HBC.001..003) bends to aim
        /// along multiple target plug directions (Neutral 0deg, Up +55deg, Down -25deg, Side +35deg/-20deg).
        /// Does not modify any scene or prefab assets. Must be run with -Graphics.
        /// </summary>
        public static void CaptureTPoseFixedBasePlugPreviewBatch()
        {
            string outDir = GetArg("-outDir", "work_unity/previews/plug_tpose_fixed_base");
            string absOutDir = Path.IsPathRooted(outDir)
                ? outDir
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outDir));
            Directory.CreateDirectory(absOutDir);

            var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
            var plugPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
            if (partnerPrefab == null || plugPrefab == null)
            {
                Debug.LogError($"TPOSE_PLUG_ERR: partner={partnerPrefab != null} plug={plugPrefab != null}");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            // Open PlayableScene solely to reuse realistic bedroom lighting & reflection environment,
            // hiding existing characters/UI temporarily in memory (never saved).
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("TPOSE_PLUG_ERR: Failed to open MilltinaPlayableScene.unity");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var hiddenGos = new List<GameObject>();
            var hiddenCanvases = new List<Canvas>();
            GameObject partnerGo = null;
            GameObject plugGo = null;
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D readTex = null;
            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            float savedScale = rp != null ? rp.renderScale : 1f;

            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                if (rp != null) rp.renderScale = 1.0f;

                foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (c != null && c.enabled) { hiddenCanvases.Add(c); c.enabled = false; }
                }
                var milltina = GameObject.Find("Milltina_Playable") ?? GameObject.Find("Milltina");
                if (milltina != null && milltina.activeSelf) { hiddenGos.Add(milltina); milltina.SetActive(false); }

                // Spawn SuperheroMale in pure bind T-pose at room center (facing world +Z)
                partnerGo = PrefabUtility.InstantiatePrefab(partnerPrefab) as GameObject;
                partnerGo.name = "__TPosePartnerPreview";
                partnerGo.transform.position = new Vector3(0f, 0.05f, 0f);
                partnerGo.transform.rotation = Quaternion.identity;
                partnerGo.transform.localScale = Vector3.one;
                var pAnim = partnerGo.GetComponentInChildren<Animator>(true);
                if (pAnim != null) pAnim.enabled = false;

                // Determine exact partner forward/up/pelvis surface in world space from actual T-pose bones & baked mesh
                Transform pHips = pAnim != null && pAnim.isHuman ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : FindChildRecursive(partnerGo.transform, "pelvis");
                Transform pSpine = pAnim != null && pAnim.isHuman ? (pAnim.GetBoneTransform(HumanBodyBones.Chest) ?? pAnim.GetBoneTransform(HumanBodyBones.Spine)) : FindChildRecursive(partnerGo.transform, "spine_02");
                Transform pFootL = pAnim != null && pAnim.isHuman ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : FindChildRecursive(partnerGo.transform, "foot_l");
                Transform pToesL = pAnim != null && pAnim.isHuman ? pAnim.GetBoneTransform(HumanBodyBones.LeftToes) : FindChildRecursive(partnerGo.transform, "ball_l");

                Vector3 pUp = Vector3.up;
                Vector3 pFwd = Vector3.forward;
                if (pFootL != null && pToesL != null)
                {
                    Vector3 f = Vector3.ProjectOnPlane(pToesL.position - pFootL.position, pUp);
                    if (f.sqrMagnitude > 1e-6f) pFwd = f.normalized;
                }
                Vector3 pRight = Vector3.Cross(pUp, pFwd).normalized;
                Vector3 hipsPos = pHips != null ? pHips.position : new Vector3(0f, 0.77f, 0f);

                // Measure exact front pubic surface at the refined anchor height band (hips.y - 1.2cm)
                float anchorHeightRelHips = -0.012f; // 1.0cm up from -0.022f (net 2.0cm below initial +0.008f)
                float pubicFrontOffset = 0.098f;
                var pSmr = partnerGo.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (pSmr != null)
                {
                    pSmr.forceMatrixRecalculationPerRender = true;
                    pSmr.updateWhenOffscreen = true;
                    var baked = new Mesh();
                    pSmr.BakeMesh(baked, useScale: true);
                    Matrix4x4 l2wNoScale = Matrix4x4.TRS(pSmr.transform.position, pSmr.transform.rotation, Vector3.one);
                    float maxFwd = -99f;
                    foreach (var lv in baked.vertices)
                    {
                        Vector3 wv = l2wNoScale.MultiplyPoint3x4(lv);
                        Vector3 rel = wv - hipsPos;
                        float rx = Vector3.Dot(rel, pRight);
                        float ry = Vector3.Dot(rel, pUp);
                        float rz = Vector3.Dot(rel, pFwd);
                        if (Mathf.Abs(rx) < 0.018f && ry > anchorHeightRelHips - 0.018f && ry < anchorHeightRelHips + 0.018f && rz > maxFwd)
                            maxFwd = rz;
                    }
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (maxFwd > 0.03f && maxFwd < 0.22f)
                        pubicFrontOffset = maxFwd;
                }

                // Anchor plug base rigidly onto partner's front pubic wall (3cm lower than +0.008f -> -0.022f)
                Vector3 anchorPosW = hipsPos + pFwd * (pubicFrontOffset - 0.012f) + pUp * anchorHeightRelHips;
                Quaternion anchorRotW = Quaternion.LookRotation(pFwd, pUp);

                plugGo = PrefabUtility.InstantiatePrefab(plugPrefab) as GameObject;
                plugGo.name = "__TPosePlugFixedBase";
                plugGo.transform.SetPositionAndRotation(anchorPosW, anchorRotW);
                plugGo.transform.localScale = Vector3.one * 1.04f;
                foreach (var smr in plugGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                    smr.quality = SkinQuality.Bone4;
                }

                Transform b1 = FindChildRecursive(plugGo.transform, "GST_HBC.001");
                Transform b2 = FindChildRecursive(plugGo.transform, "GST_HBC.002");
                Transform b3 = FindChildRecursive(plugGo.transform, "GST_HBC.003");
                Transform b5 = FindChildRecursive(plugGo.transform, "GST_HBC.005");
                Transform bL2 = FindChildRecursive(plugGo.transform, "GST_HBC_L.002");
                Transform bR2 = FindChildRecursive(plugGo.transform, "GST_HBC_R.002");

                Quaternion restL1 = b1.localRotation;
                Quaternion restL2 = b2.localRotation;
                Quaternion restL3 = b3.localRotation;
                Vector3 restShaftDirW = (b5.position - b1.position).normalized;
                Vector3 restBulgeLPos = bL2 != null ? bL2.position : Vector3.zero;
                Vector3 restBulgeRPos = bR2 != null ? bR2.position : Vector3.zero;

                Debug.Log($"TPOSE_PLUG_ANCHOR: hips={hipsPos:F3} pFwd={pFwd:F2} pUp={pUp:F2} pubicFront={pubicFrontOffset:F4}m anchor={anchorPosW:F3} restShaftW={restShaftDirW:F3}");

                // Set up clean preview camera + soft key fill light (in case partner faces away from window)
                camGo = new GameObject("__TPosePlugCam");
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = 32f;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.allowMSAA = false;
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                var urpData = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                urpData.renderPostProcessing = true;

                // Soft camera-attached fill light so pelvis/bulges/shaft contour are crisply readable
                var fillGo = new GameObject("__TPoseFillLight");
                fillGo.transform.SetParent(camGo.transform, false);
                fillGo.transform.localRotation = Quaternion.Euler(12f, -15f, 0f);
                var fillLight = fillGo.AddComponent<Light>();
                fillLight.type = LightType.Directional;
                fillLight.intensity = 0.85f;
                fillLight.color = new Color(1.0f, 0.96f, 0.92f, 1f);
                fillLight.shadows = LightShadows.None;

                rt = new RenderTexture(960, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                readTex = new Texture2D(960, 720, TextureFormat.RGBA32, false, false);
                cam.targetTexture = rt;

                // 6 test panels: top row = 3 angles of Neutral (0deg), bottom row = 3 bent-shaft poses proving L/R bulges stay 100% fixed!
                var panels = new (string id, float pitchUpDeg, float yawRightDeg, Vector3 camDirInPartner, float camDist, float lookYOff)[]
                {
                    ("01_Neutral_3Q",      0f,  0f, new Vector3( 0.62f, 0.14f, 0.77f), 0.56f,  0.00f),
                    ("02_Neutral_Side",    0f,  0f, new Vector3( 0.99f, 0.04f, 0.12f), 0.52f,  0.00f),
                    ("03_Neutral_Front",   0f,  0f, new Vector3( 0.04f, 0.08f, 0.99f), 0.58f,  0.00f),
                    ("04_BendUp55_Side",  55f,  0f, new Vector3( 0.96f, 0.10f, 0.24f), 0.54f,  0.03f),
                    ("05_BendDown25_Side",-25f, 0f, new Vector3( 0.96f, 0.08f, 0.24f), 0.54f, -0.02f),
                    ("06_BendSide35_3Q", -18f, 35f, new Vector3( 0.45f, 0.22f, 0.86f), 0.56f, -0.01f),
                };

                bool allOk = true;
                foreach (var pn in panels)
                {
                    // Reset shaft bones to exact bind pose before computing distributed bend
                    b1.localRotation = restL1;
                    b2.localRotation = restL2;
                    b3.localRotation = restL3;

                    // Target plug direction in world space relative to partner pelvis frame
                    Quaternion targetDirOffset = Quaternion.AngleAxis(pn.yawRightDeg, pUp) * Quaternion.AngleAxis(-pn.pitchUpDeg, pRight);
                    Vector3 targetDirW = (targetDirOffset * pFwd).normalized;

                    // Distribute shortest-arc bend across GST_HBC.001 (35%), .002 (40%), .003 (25%)
                    // while GST_HBC_root & GST_HBC_L/R remain 100% untouched!
                    Quaternion totalDelta = Quaternion.FromToRotation(restShaftDirW, targetDirW);
                    b1.rotation = Quaternion.Slerp(Quaternion.identity, totalDelta, 0.35f) * b1.rotation;
                    b2.rotation = Quaternion.Slerp(Quaternion.identity, totalDelta, 0.40f) * b2.rotation;
                    b3.rotation = Quaternion.Slerp(Quaternion.identity, totalDelta, 0.25f) * b3.rotation;

                    Vector3 liveTipDirW = (b5.position - b3.position).normalized;
                    float tipAngleErrDeg = Vector3.Angle(liveTipDirW, targetDirW);
                    float bulgeDriftMm = Mathf.Max(
                        bL2 != null ? Vector3.Distance(bL2.position, restBulgeLPos) * 1000f : 0f,
                        bR2 != null ? Vector3.Distance(bR2.position, restBulgeRPos) * 1000f : 0f);

                    Vector3 focus = anchorPosW + pFwd * 0.055f + pUp * pn.lookYOff;
                    Vector3 camDirW = (pRight * pn.camDirInPartner.x + pUp * pn.camDirInPartner.y + pFwd * pn.camDirInPartner.z).normalized;
                    camGo.transform.position = focus + camDirW * pn.camDist;
                    camGo.transform.LookAt(focus, pUp);

                    cam.Render();
                    GL.Flush();
                    cam.Render();

                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    readTex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    readTex.Apply();
                    RenderTexture.active = prev;

                    string pngPath = Path.Combine(absOutDir, pn.id + ".png");
                    File.WriteAllBytes(pngPath, readTex.EncodeToPNG());

                    bool panelOk = bulgeDriftMm < 0.01f && tipAngleErrDeg < 1.0f;
                    if (!panelOk) allOk = false;
                    Debug.Log($"TPOSE_PLUG_PANEL[{pn.id}]: ok={panelOk} pitch={pn.pitchUpDeg:+0;-0;0}deg yaw={pn.yawRightDeg:+0;-0;0}deg tipAngleErr={tipAngleErrDeg:F2}deg bulgeDriftMm={bulgeDriftMm:F3} png='{pn.id}.png'");
                }

                Debug.Log($"RESULT_JSON: {{\"ok\":{(allOk ? "true" : "false")},\"panels\":{panels.Length}}}");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                if (rp != null) rp.renderScale = savedScale;
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (plugGo != null) UnityEngine.Object.DestroyImmediate(plugGo);
                if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
                if (readTex != null) UnityEngine.Object.DestroyImmediate(readTex);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                foreach (var c in hiddenCanvases) if (c != null) c.enabled = true;
                foreach (var g in hiddenGos) if (g != null) g.SetActive(true);
            }
        }

        /// <summary>
        /// Fast (-nographics) 3-variant diagnostic measuring:
        ///   (A) Scene 1 (Nipple, MotionIndex=6..7): visual plug tip vs nipple socket &amp; actual baked breast skin apex
        ///   (B) Scene 0 (Kneel, MotionIndex=2..5): inner left/right breast skin clearance vs visual plug shaft surface
        /// </summary>
        public static void DiagnoseKneelPlugAndCleavageBatch()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                Debug.LogError("KNEEL_PLUG_DIAG: Failed to open MilltinaPlayableScene");
                Debug.Log("RESULT_JSON: {\"ok\":false}");
                return;
            }

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            var appCtrl = UnityEngine.Object.FindFirstObjectByType<CharacterAppearanceController>(FindObjectsInactive.Include);
            var milltina = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : GameObject.Find("Milltina_Playable");
            var anim = milltina.GetComponent<Animator>();
            var softBody = milltina.GetComponent<SoftBodyBreastController>();
            var gpz = milltina.GetComponent<GPZOpenXRContactBridge>();
            var handRig = milltina.GetComponent<SelfHandBreastRigController>();
            var kneelCtrl = milltina.GetComponent<KneelUprightPartnerController>();
            var kneel02Ctrl = milltina.GetComponent<Kneel02PartnerController>();
            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();
            var bodySmr = gpz != null ? gpz.bodySkinnedMesh : null;
            Transform chestT = anim != null && anim.isHuman ? (anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest)) : null;

            var variants = new (string label, int uiIdx, MilltinaNoBraBodyShape shape)[]
            {
                ("V1_Cow0",   0, MilltinaNoBraBodyShape.NoBra_Big100_Cow0),
                ("V2_Cow100", 1, MilltinaNoBraBodyShape.NoBra_Big100_Cow100),
                ("V3_PlusXL", 2, MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL),
            };

            void StepAll(int frames)
            {
                float dt = 1f / 30f;
                for (int f = 0; f < frames; f++)
                {
                    if (anim != null) anim.Update(dt);
                    if (kneelCtrl != null && kneelCtrl.enabled) kneelCtrl.StepPreSoftBody(dt);
                    if (handRig != null && handRig.enabled) handRig.StepHandFit(dt);
                    if (softBody != null) softBody.StepSoftBody(dt);
                    if (kneel02Ctrl != null && kneel02Ctrl.enabled) kneel02Ctrl.StepPostSoftBody();
                    if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    if (plugCtrl != null) plugCtrl.StepPlugVisualSync();
                }
            }

            void SetVariant(MilltinaNoBraBodyShape shape)
            {
                if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(immediate: true);
                if (kneel02Ctrl != null) kneel02Ctrl.ForceClearKneel02States(resetBaseline: true);
                if (anim != null)
                {
                    anim.Rebind();
                    anim.Update(0f);
                }
                if (softBody != null)
                {
                    softBody.deactivateBraMeshForNoBra = true;
                    softBody.SetBodyShape(shape, reinitializeRest: true);
                }
                if (handRig != null)
                {
                    handRig.ResetTransitionLatches();
                    handRig.CalibrateSurfaceSockets(forceRecalibrate: true);
                }
                if (gpz != null)
                {
                    gpz.CalibrateCleavageSockets(force: true);
                    gpz.CalibrateNippleSockets(force: true);
                }
                if (softBody != null)
                {
                    if (softBody.springProxyLeft != null) softBody.springProxyLeft.localRotation = Quaternion.identity;
                    if (softBody.springProxyRight != null) softBody.springProxyRight.localRotation = Quaternion.identity;
                    softBody.ResetSimulationState();
                }
            }

            // Sample _GPZ_Mask from Milltina_Body material (via temporary readable blit if non-readable)
            Texture2D gpzMaskReadable = null;
            if (bodySmr != null && bodySmr.sharedMaterials != null)
            {
                foreach (var m in bodySmr.sharedMaterials)
                {
                    if (m != null && m.HasProperty("_GPZ_Mask"))
                    {
                        var t = m.GetTexture("_GPZ_Mask") as Texture2D;
                        if (t != null)
                        {
                            string texAssetPath = AssetDatabase.GetAssetPath(t);
                            string absTexPath = !string.IsNullOrEmpty(texAssetPath) ? Path.GetFullPath(texAssetPath) : null;
                            if (!string.IsNullOrEmpty(absTexPath) && File.Exists(absTexPath))
                            {
                                gpzMaskReadable = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                                gpzMaskReadable.LoadImage(File.ReadAllBytes(absTexPath));
                                break;
                            }
                        }
                    }
                }
            }

            float SampleGpzMaskB(Vector2 uv)
            {
                if (gpzMaskReadable == null) return 1f;
                float u = Mathf.Repeat(uv.x, 1f);
                float v = Mathf.Repeat(uv.y, 1f);
                return gpzMaskReadable.GetPixelBilinear(u, v).b;
            }

            // Exact CPU mirror of GPZ_RealAmount / GPZ_RealDentOne (custom_insert.hlsl L312-380) WITH _GPZ_Mask.b!
            Vector3 EvalGpzRealDentWorld(Vector3 pW, Vector3 nW, Vector2 uv0, Vector3 rodA, Vector3 rodB, float rodR, float margin, float soft, float maxD, float fadeStart, float fadeEnd)
            {
                Vector3 ab = rodB - rodA;
                float ab2 = Vector3.Dot(ab, ab);
                if (ab2 < 1e-8f) return pW;
                float invAB2 = 1f / ab2;
                float tSeg = Mathf.Clamp01(Vector3.Dot(pW - rodA, ab) * invAB2);
                Vector3 d = pW - (rodA + ab * tSeg);
                float Re = rodR + margin + soft;
                float fe = Mathf.Max(fadeStart, fadeEnd) + 1e-3f;
                if (d.sqrMagnitude > Re * Re + fe * fe) return pW;
                float mask = SampleGpzMaskB(uv0);
                if (mask <= 0.001f) return pW;
                float h = Vector3.Dot(nW, d);
                float l = Mathf.Sqrt(Mathf.Max(d.sqrMagnitude - h * h, 0f));
                float Rm = rodR + margin;
                float x = Mathf.Clamp01(l / Mathf.Max(Re, 1e-5f));
                float g = 1f - x * x;
                g *= g;
                float D = Mathf.Max(maxD, 1e-5f);
                float SoftMin(float a, float b, float k)
                {
                    float hh = Mathf.Clamp01(0.5f + 0.5f * (b - a) / Mathf.Max(k, 1e-6f));
                    return Mathf.Lerp(b, a, hh) - k * hh * (1f - hh);
                }
                float push = h > 0f
                    ? SoftMin(h + Rm, D, D * 0.25f) * g
                    : SoftMin(Mathf.Max(h + Rm * g, 0f), D, D * 0.25f);
                push = Mathf.Max(push, 0f);
                float fs = fadeStart;
                float fe2 = Mathf.Max(fadeEnd, fs + 1e-3f);
                float smFade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((h - fs) / (fe2 - fs)));
                push *= (1f - smFade);
                Vector3 ax = ab * Mathf.Sqrt(invAB2);
                float far = Vector3.Dot(d, ax) * Vector3.Dot(ax, nW) / Mathf.Max(d.magnitude, 1e-6f);
                float smFar = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((far - 0.35f) / 0.35f));
                float smRm = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(h / Mathf.Max(Rm, 1e-5f)));
                push *= (1f - smFar * smRm);
                return pW - nW * (push * mask);
            }

            bool scene1Only = false;
            string recordScene1Mp4 = null;
            var cliArgs = Environment.GetCommandLineArgs();
            for (int ai = 0; ai < cliArgs.Length; ai++)
            {
                if (string.Equals(cliArgs[ai], "-scene1Only", StringComparison.OrdinalIgnoreCase))
                {
                    if (ai + 1 < cliArgs.Length && bool.TryParse(cliArgs[ai + 1], out bool parsedS1))
                        scene1Only = parsedS1;
                    else
                        scene1Only = true;
                }
                else if (string.Equals(cliArgs[ai], "-recordScene1Mp4", StringComparison.OrdinalIgnoreCase) && ai + 1 < cliArgs.Length)
                {
                    recordScene1Mp4 = cliArgs[ai + 1];
                }
            }

            // Pre-identify pure Left-breast and Right-breast vertex indices via SkinnedMeshRenderer BoneWeights
            var leftBreastVerts = new List<int>();
            var rightBreastVerts = new List<int>();
            var leftNippleVerts = new List<int>();
            var rightNippleVerts = new List<int>();
            string nippleBlendShapeUsed = "none";
            Vector2[] bodyUvs = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.uv : null;
            if (bodySmr != null && bodySmr.sharedMesh != null && bodySmr.bones != null)
            {
                var lBoneSet = new HashSet<int>();
                var rBoneSet = new HashSet<int>();
                for (int bi = 0; bi < bodySmr.bones.Length; bi++)
                {
                    var bn = bodySmr.bones[bi] != null ? bodySmr.bones[bi].name : string.Empty;
                    if (bn.IndexOf("Breast_L", StringComparison.OrdinalIgnoreCase) >= 0) lBoneSet.Add(bi);
                    else if (bn.IndexOf("Breast_R", StringComparison.OrdinalIgnoreCase) >= 0) rBoneSet.Add(bi);
                }
                var bws = bodySmr.sharedMesh.boneWeights;
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    float lw = 0f, rw = 0f;
                    var bw = bws[vi];
                    if (lBoneSet.Contains(bw.boneIndex0)) lw += bw.weight0;
                    if (lBoneSet.Contains(bw.boneIndex1)) lw += bw.weight1;
                    if (lBoneSet.Contains(bw.boneIndex2)) lw += bw.weight2;
                    if (lBoneSet.Contains(bw.boneIndex3)) lw += bw.weight3;
                    if (rBoneSet.Contains(bw.boneIndex0)) rw += bw.weight0;
                    if (rBoneSet.Contains(bw.boneIndex1)) rw += bw.weight1;
                    if (rBoneSet.Contains(bw.boneIndex2)) rw += bw.weight2;
                    if (rBoneSet.Contains(bw.boneIndex3)) rw += bw.weight3;
                    if (lw > 0.35f && rw < 0.05f) leftBreastVerts.Add(vi);
                    else if (rw > 0.35f && lw < 0.05f) rightBreastVerts.Add(vi);
                }

                // Identify exact anatomical nipple mesh vertices from (No bra)Nipple_ON blendshape deltas
                var bodyMesh = bodySmr.sharedMesh;
                int nipBsIdx = -1;
                for (int bsi = 0; bsi < bodyMesh.blendShapeCount; bsi++)
                {
                    string bsName = bodyMesh.GetBlendShapeName(bsi);
                    if (string.Equals(bsName, "(No bra)Nipple_ON", StringComparison.OrdinalIgnoreCase))
                    {
                        nipBsIdx = bsi;
                        nippleBlendShapeUsed = bsName;
                        break;
                    }
                    if (nipBsIdx < 0 && bsName.IndexOf("Nipple_ON", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        nipBsIdx = bsi;
                        nippleBlendShapeUsed = bsName;
                    }
                }
                if (nipBsIdx >= 0)
                {
                    var dv = new Vector3[bodyMesh.vertexCount];
                    bodyMesh.GetBlendShapeFrameVertices(nipBsIdx, 0, dv, null, null);
                    var lSetV = new HashSet<int>(leftBreastVerts);
                    var rSetV = new HashSet<int>(rightBreastVerts);
                    int lTipIdx = -1, rTipIdx = -1, lRootIdx = -1, rRootIdx = -1;
                    for (int bi = 0; bi < bodySmr.bones.Length; bi++)
                    {
                        var bn = bodySmr.bones[bi] != null ? bodySmr.bones[bi].name : string.Empty;
                        if (bn == "Breast_L") lRootIdx = bi;
                        else if (bn == "Breast_L.001") lTipIdx = bi;
                        else if (bn == "Breast_R") rRootIdx = bi;
                        else if (bn == "Breast_R.001") rTipIdx = bi;
                    }
                    float sumLRootW = 0f, sumLTipW = 0f, sumRRootW = 0f, sumRTipW = 0f;
                    for (int vi = 0; vi < dv.Length; vi++)
                    {
                        if (dv[vi].sqrMagnitude > 1e-8f)
                        {
                            var bw = bws[vi];
                            if (lSetV.Contains(vi))
                            {
                                leftNippleVerts.Add(vi);
                                if (bw.boneIndex0 == lRootIdx) sumLRootW += bw.weight0; if (bw.boneIndex1 == lRootIdx) sumLRootW += bw.weight1; if (bw.boneIndex2 == lRootIdx) sumLRootW += bw.weight2; if (bw.boneIndex3 == lRootIdx) sumLRootW += bw.weight3;
                                if (bw.boneIndex0 == lTipIdx) sumLTipW += bw.weight0; if (bw.boneIndex1 == lTipIdx) sumLTipW += bw.weight1; if (bw.boneIndex2 == lTipIdx) sumLTipW += bw.weight2; if (bw.boneIndex3 == lTipIdx) sumLTipW += bw.weight3;
                            }
                            else if (rSetV.Contains(vi))
                            {
                                rightNippleVerts.Add(vi);
                                if (bw.boneIndex0 == rRootIdx) sumRRootW += bw.weight0; if (bw.boneIndex1 == rRootIdx) sumRRootW += bw.weight1; if (bw.boneIndex2 == rRootIdx) sumRRootW += bw.weight2; if (bw.boneIndex3 == rRootIdx) sumRRootW += bw.weight3;
                                if (bw.boneIndex0 == rTipIdx) sumRTipW += bw.weight0; if (bw.boneIndex1 == rTipIdx) sumRTipW += bw.weight1; if (bw.boneIndex2 == rTipIdx) sumRTipW += bw.weight2; if (bw.boneIndex3 == rTipIdx) sumRTipW += bw.weight3;
                            }
                        }
                    }
                    int lc = Mathf.Max(1, leftNippleVerts.Count);
                    int rc = Mathf.Max(1, rightNippleVerts.Count);
                    Debug.Log($"KNEEL_S1_NIP_WEIGHTS: L(root={sumLRootW/lc:F2},tip={sumLTipW/lc:F2}) R(root={sumRRootW/rc:F2},tip={sumRTipW/rc:F2})");
                }
            }
            bool hasGpzRealKw = false;
            if (bodySmr != null && bodySmr.sharedMaterials != null)
                foreach (var m in bodySmr.sharedMaterials)
                    if (m != null && m.IsKeywordEnabled("GPZ_REAL") && !m.IsKeywordEnabled("GPZ_NO_REAL")) hasGpzRealKw = true;
            Debug.Log($"KNEEL_BREAST_VERTS: left={leftBreastVerts.Count} right={rightBreastVerts.Count} nipVertsL={leftNippleVerts.Count} nipVertsR={rightNippleVerts.Count} nipBS={nippleBlendShapeUsed} scene1Only={scene1Only} gpzRealMode={gpz.useRealDentMode} matGpzRealKw={hasGpzRealKw} hasMaskTex={gpzMaskReadable != null} realRadScale={gpz.realRadiusScale:F2} realMargin={gpz.realMarginMeters*1000f:F1}mm realSoft={gpz.realSoftnessMeters*1000f:F1}mm");

            // Precompute rest-pose edge lengths for Breast_L/R mesh max edge strain check!
            var breastEdges = new List<(int a, int b, float restLen)>();
            if (bodySmr != null && bodySmr.sharedMesh != null)
            {
                var rv = bodySmr.sharedMesh.vertices;
                var tris = bodySmr.sharedMesh.triangles;
                var bSet = new HashSet<int>(leftBreastVerts);
                foreach (int vi in rightBreastVerts) bSet.Add(vi);
                var seen = new HashSet<long>();
                void AddEdge(int i0, int i1)
                {
                    if (!bSet.Contains(i0) || !bSet.Contains(i1)) return;
                    int lo = i0 < i1 ? i0 : i1;
                    int hi = i0 < i1 ? i1 : i0;
                    long key = ((long)lo << 20) | (uint)hi;
                    if (!seen.Add(key)) return;
                    float len = Vector3.Distance(rv[lo], rv[hi]);
                    if (len > 0.002f) breastEdges.Add((lo, hi, len));
                }
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    AddEdge(tris[ti], tris[ti + 1]);
                    AddEdge(tris[ti + 1], tris[ti + 2]);
                    AddEdge(tris[ti + 2], tris[ti]);
                }
            }

            var baked = new Mesh();
            var plugBaked = new Mesh();
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D s1Sheet = null;
            Texture2D s0Sheet = null;
            var hiddenCanvases = new List<Canvas>();
            var hiddenClothGos = new List<GameObject>();
            var matBackups = new List<(Material mat, Shader origSh, int origQ)>();
            var smrBackups = new List<(SkinnedMeshRenderer smr, bool prevForce, bool prevOffscreen)>();
            bool prevAsyncComp = ShaderUtil.allowAsyncCompilation;
            string recordedMp4AbsPath = null;
            try
            {
                // PART A: Verify Scene 0 (M0..M5) across all 3 true body variants (gap, frontWrapDepth, volRatio, strain, cross!)
                if (!scene1Only)
                foreach (var v in variants)
                {
                    SetVariant(v.shape);
                    Vector3 restScaleL = softBody.breastLeft != null ? softBody.breastLeft.localScale : Vector3.one;
                    float restVolL = Mathf.Max(1e-5f, restScaleL.x * restScaleL.y * restScaleL.z);
                    bodySmr.BakeMesh(baked, useScale: true);
                    var restV = baked.vertices;
                    var varRestLens = new float[breastEdges.Count];
                    for (int ei = 0; ei < breastEdges.Count; ei++)
                        varRestLens[ei] = Mathf.Max(0.002f, Vector3.Distance(restV[breastEdges[ei].a], restV[breastEdges[ei].b]));

                    for (int mIdx = 0; mIdx <= 5; mIdx++)
                    {
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.SetFloat("MotionSpeed", 1f);
                        StepAll(35);

                        if (kneelCtrl != null && kneelCtrl.ActivePartnerInstance != null && (mIdx == 0 || mIdx == 1 || mIdx == 2))
                        {
                            var pAnim = kneelCtrl.ActivePartnerInstance.GetComponentInChildren<Animator>(true);
                            Transform pHead = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Head) : null;
                            Transform pFootL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                            Transform pFootR = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightFoot) : null;
                            Transform pUL_L = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg) : null;
                            Transform pLL_L = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg) : null;
                            Transform pUL_R = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg) : null;
                            Transform pLL_R = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg) : null;
                            float headYMm = pHead != null ? pHead.position.y * 1000f : -1f;
                            float footSpanMm = (pFootL != null && pFootR != null) ? Vector3.Distance(pFootL.position, pFootR.position) * 1000f : -1f;
                            float spreadDeg = (pUL_L != null && pLL_L != null && pUL_R != null && pLL_R != null)
                                ? 0.5f * Vector3.Angle((pLL_L.position - pUL_L.position).normalized, (pLL_R.position - pUL_R.position).normalized)
                                : -1f;
                            Vector3 pAxis = gpz.worldPlugTransform != null ? gpz.worldPlugTransform.forward.normalized : Vector3.back;
                            float pitchUpDeg = Mathf.Asin(Mathf.Clamp(pAxis.y, -1f, 1f)) * Mathf.Rad2Deg;
                            float baseDeltaMm = gpz.worldPlugTransform != null ? Vector3.Distance(plugCtrl.LastVisualBaseWorld, gpz.worldPlugTransform.position) * 1000f : -1f;
                            Debug.Log(
                                $"KNEEL_PARTNER_POSE[{v.label},M{mIdx}]: headY={headYMm:F1}mm footSpan={footSpanMm:F1}mm halfLegSpread={spreadDeg:F1}deg " +
                                $"plugPitchUp={pitchUpDeg:F1}deg bendDeg={plugCtrl.LastShaftBendAngleDeg:F1} angErr={plugCtrl.LastShaftAngleErrorDeg:F2}deg " +
                                $"baseDelta={baseDeltaMm:F1}mm tipDelta={plugCtrl.LastTipErrorMeters*1000f:F1}mm");
                        }

                        float avgUndentGapL = 0f, avgUndentGapR = 0f;
                        float avgGpuGapL = 0f, avgGpuGapR = 0f;
                        float avgPlugCenterSpan = 0f, avgGpuSpan = 0f;
                        float avgPlugActRadMm = 0f, avgFrontWrapMm = 0f, avgVolRatio = 0f;
                        float maxStrain = 1.0f;
                        int maxTrueCrossVerts = 0, sampleCount = 0;

                        float minBreastY = float.MaxValue, maxBreastY = float.MinValue;
                        float minPalmY = float.MaxValue, maxPalmY = float.MinValue;
                        float minChestY = float.MaxValue, maxChestY = float.MinValue;
                        float minBreastTipY = float.MaxValue, maxBreastTipY = float.MinValue;

                        // Sample full stroke cycle (25 frames at 30fps = 1 full cycle!) for exact min/max Y stroke range
                        if (mIdx == 2 || mIdx == 3)
                        {
                            for (int sf = 0; sf < 30; sf++)
                            {
                                StepAll(1);
                                if (softBody.breastLeft != null && softBody.breastRight != null)
                                {
                                    float by = 0.5f * (softBody.breastLeft.position.y + softBody.breastRight.position.y);
                                    minBreastY = Mathf.Min(minBreastY, by);
                                    maxBreastY = Mathf.Max(maxBreastY, by);
                                    Vector3 tipL = softBody.breastTipLeft != null ? softBody.breastTipLeft.position : softBody.breastLeft.position + softBody.breastLeft.forward * 0.08f;
                                    Vector3 tipR = softBody.breastTipRight != null ? softBody.breastTipRight.position : softBody.breastRight.position + softBody.breastRight.forward * 0.08f;
                                    float ty = 0.5f * (tipL.y + tipR.y);
                                    minBreastTipY = Mathf.Min(minBreastTipY, ty);
                                    maxBreastTipY = Mathf.Max(maxBreastTipY, ty);
                                }
                                if (handRig != null)
                                {
                                    float py = 0.5f * (handRig.GetLeftPalmWorldPosition().y + handRig.GetRightPalmWorldPosition().y);
                                    minPalmY = Mathf.Min(minPalmY, py);
                                    maxPalmY = Mathf.Max(maxPalmY, py);
                                }
                                if (chestT != null)
                                {
                                    minChestY = Mathf.Min(minChestY, chestT.position.y);
                                    maxChestY = Mathf.Max(maxChestY, chestT.position.y);
                                }
                            }
                            Debug.Log(
                                $"KNEEL_S0_STROKE[{v.label},M{mIdx}]: " +
                                $"breastRootY=[{minBreastY*1000f:F1}..{maxBreastY*1000f:F1}]mm(span={(maxBreastY-minBreastY)*1000f:F1}mm) " +
                                $"breastTipY=[{minBreastTipY*1000f:F1}..{maxBreastTipY*1000f:F1}]mm(span={(maxBreastTipY-minBreastTipY)*1000f:F1}mm) " +
                                $"palmY=[{minPalmY*1000f:F1}..{maxPalmY*1000f:F1}]mm(span={(maxPalmY-minPalmY)*1000f:F1}mm) " +
                                $"chestSpan={(maxChestY-minChestY)*1000f:F1}mm");
                        }

                        for (int sample = 0; sample < 6; sample++)
                        {
                            StepAll(5);
                            if (bodySmr == null || chestT == null || gpz.worldPlugTransform == null) continue;
                            bodySmr.BakeMesh(baked, useScale: true);
                            Matrix4x4 m2w = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                            var verts = baked.vertices;
                            var nrms = baked.normals;

                            Vector3 curScaleL = softBody.breastLeft != null ? softBody.breastLeft.localScale : Vector3.one;
                            avgVolRatio += (curScaleL.x * curScaleL.y * curScaleL.z) / restVolL;

                            for (int ei = 0; ei < breastEdges.Count; ei++)
                            {
                                var e = breastEdges[ei];
                                float curL = Vector3.Distance(verts[e.a], verts[e.b]);
                                float st = curL / varRestLens[ei];
                                if (st > maxStrain) maxStrain = st;
                            }

                            Transform pTf = gpz.worldPlugTransform;
                            Vector3 rodA = pTf.position;
                            Vector3 rodAxis = pTf.forward.normalized;
                            Vector3 rodB = rodA + rodAxis * gpz.plugLengthMeters;
                            float rodR = gpz.plugRadiusMeters * gpz.EffectiveRealRadiusScale;
                            float effMargin = gpz.EffectiveRealMarginMeters;
                            float effSoft = gpz.EffectiveRealSoftnessMeters;

                            float plugRadMm = 15.7f;
                            SkinnedMeshRenderer plugSmr = null;
                            if (plugCtrl.ActivePlugInstance != null)
                            {
                                foreach (var s in plugCtrl.ActivePlugInstance.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                                    if (s != null && s.gameObject.activeInHierarchy) { plugSmr = s; break; }
                            }
                            Vector3 plugBase = plugCtrl.LastVisualBaseWorld;
                            Vector3 plugTip = plugCtrl.LastVisualTipWorld;
                            Vector3 plugDir = (plugTip - plugBase).normalized;
                            float plugLen = Vector3.Distance(plugBase, plugTip);
                            if (plugSmr != null)
                            {
                                plugSmr.BakeMesh(plugBaked, useScale: true);
                                Matrix4x4 pm2w = Matrix4x4.TRS(plugSmr.transform.position, plugSmr.transform.rotation, Vector3.one);
                                var pv = plugBaked.vertices;
                                Vector3 sumMid = Vector3.zero; int cntMid = 0;
                                for (int pi = 0; pi < pv.Length; pi++)
                                {
                                    Vector3 pw = pm2w.MultiplyPoint3x4(pv[pi]);
                                    float pt = Vector3.Dot(pw - plugBase, plugDir);
                                    if (pt > plugLen * 0.40f && pt < plugLen * 0.75f) { sumMid += pw; cntMid++; }
                                }
                                if (cntMid > 0)
                                {
                                    Vector3 mc = sumMid / cntMid;
                                    float maxR = 0f;
                                    for (int pi = 0; pi < pv.Length; pi++)
                                    {
                                        Vector3 pw = pm2w.MultiplyPoint3x4(pv[pi]);
                                        float pt = Vector3.Dot(pw - plugBase, plugDir);
                                        if (pt > plugLen * 0.40f && pt < plugLen * 0.75f)
                                        {
                                            float rr = Mathf.Abs(Vector3.Dot(pw - mc, chestT.right));
                                            if (rr > maxR) maxR = rr;
                                        }
                                    }
                                    if (maxR > 0.005f) plugRadMm = maxR * 1000f;
                                }
                            }
                            avgPlugActRadMm += plugRadMm;

                            Vector3 cRight = chestT.right;
                            float leftBoneSign = softBody.breastLeft != null
                                ? Mathf.Sign(Vector3.Dot(softBody.breastLeft.position - chestT.position, cRight))
                                : -1f;
                            if (Mathf.Abs(leftBoneSign) < 0.5f) leftBoneSign = -1f;
                            Vector3 plugNormal = Vector3.Cross(cRight, plugDir).normalized;
                            // Orient plugNormal toward Milltina Chest +Z (forward, toward Partner/front of plug!)
                            if (Vector3.Dot(plugNormal, chestT.forward) < 0f) plugNormal = -plugNormal;

                            float minUndL = 999f, minUndR = 999f;
                            float minGpuL = 999f, minGpuR = 999f;
                            float maxFrontWrapL = -999f, maxFrontWrapR = -999f;
                            int cross = 0;

                            for (int i = 0; i < leftBreastVerts.Count; i++)
                            {
                                int vi = leftBreastVerts[i];
                                Vector3 wv = m2w.MultiplyPoint3x4(verts[vi]);
                                Vector3 wn = (bodySmr.transform.rotation * nrms[vi]).normalized;
                                Vector2 uv = (bodyUvs != null && vi < bodyUvs.Length) ? bodyUvs[vi] : Vector2.zero;
                                float chestX = Vector3.Dot(wv - chestT.position, cRight) * leftBoneSign;
                                if (chestX < -0.002f) cross++;

                                Vector3 relP = wv - plugBase;
                                float t = Vector3.Dot(relP, plugDir);
                                if (t >= plugLen * 0.30f && t <= plugLen * 0.85f)
                                {
                                    Vector3 perp = wv - (plugBase + plugDir * t);
                                    if (Mathf.Abs(Vector3.Dot(perp, plugNormal)) <= 0.015f)
                                    {
                                        float signedLat = Vector3.Dot(perp, cRight) * leftBoneSign;
                                        if (signedLat < minUndL) minUndL = signedLat;
                                    }
                                }
                                Vector3 dw = gpz.LastRealDentActive
                                    ? EvalGpzRealDentWorld(wv, wn, uv, rodA, rodB, rodR, effMargin, effSoft, gpz.realMaxDepthMeters, gpz.realBreastFadeStartMeters, gpz.realBreastFadeEndMeters)
                                    : wv;
                                Vector3 relDP = dw - plugBase;
                                float td = Vector3.Dot(relDP, plugDir);
                                if (td >= plugLen * 0.30f && td <= plugLen * 0.85f)
                                {
                                    Vector3 perpD = dw - (plugBase + plugDir * td);
                                    float fwdOfPlug = Vector3.Dot(perpD, plugNormal);
                                    float signedLatD = Vector3.Dot(perpD, cRight) * leftBoneSign;
                                    if (Mathf.Abs(fwdOfPlug) <= 0.015f && signedLatD < minGpuL) minGpuL = signedLatD;
                                    // Measure front wrapping depth: inner breast skin within 32mm laterally of plug center
                                    if (signedLatD <= 0.032f && fwdOfPlug > maxFrontWrapL) maxFrontWrapL = fwdOfPlug;
                                }
                            }
                            for (int i = 0; i < rightBreastVerts.Count; i++)
                            {
                                int vi = rightBreastVerts[i];
                                Vector3 wv = m2w.MultiplyPoint3x4(verts[vi]);
                                Vector3 wn = (bodySmr.transform.rotation * nrms[vi]).normalized;
                                Vector2 uv = (bodyUvs != null && vi < bodyUvs.Length) ? bodyUvs[vi] : Vector2.zero;
                                float chestX = Vector3.Dot(wv - chestT.position, cRight) * (-leftBoneSign);
                                if (chestX < -0.002f) cross++;

                                Vector3 relP = wv - plugBase;
                                float t = Vector3.Dot(relP, plugDir);
                                if (t >= plugLen * 0.30f && t <= plugLen * 0.85f)
                                {
                                    Vector3 perp = wv - (plugBase + plugDir * t);
                                    if (Mathf.Abs(Vector3.Dot(perp, plugNormal)) <= 0.015f)
                                    {
                                        float signedLat = Vector3.Dot(perp, cRight) * (-leftBoneSign);
                                        if (signedLat < minUndR) minUndR = signedLat;
                                    }
                                }
                                Vector3 dw = gpz.LastRealDentActive
                                    ? EvalGpzRealDentWorld(wv, wn, uv, rodA, rodB, rodR, effMargin, effSoft, gpz.realMaxDepthMeters, gpz.realBreastFadeStartMeters, gpz.realBreastFadeEndMeters)
                                    : wv;
                                Vector3 relDP = dw - plugBase;
                                float td = Vector3.Dot(relDP, plugDir);
                                if (td >= plugLen * 0.30f && td <= plugLen * 0.85f)
                                {
                                    Vector3 perpD = dw - (plugBase + plugDir * td);
                                    float fwdOfPlug = Vector3.Dot(perpD, plugNormal);
                                    float signedLatD = Vector3.Dot(perpD, cRight) * (-leftBoneSign);
                                    if (Mathf.Abs(fwdOfPlug) <= 0.015f && signedLatD < minGpuR) minGpuR = signedLatD;
                                    if (signedLatD <= 0.032f && fwdOfPlug > maxFrontWrapR) maxFrontWrapR = fwdOfPlug;
                                }
                            }

                            if (minUndL < 1f && minUndR < 1f)
                            {
                                avgUndentGapL += (minUndL * 1000f - plugRadMm);
                                avgUndentGapR += (minUndR * 1000f - plugRadMm);
                                avgPlugCenterSpan += (minUndL + minUndR) * 1000f;
                                if (minGpuL < 1f && minGpuR < 1f)
                                {
                                    avgGpuGapL += (minGpuL * 1000f - plugRadMm);
                                    avgGpuGapR += (minGpuR * 1000f - plugRadMm);
                                    avgGpuSpan += (minGpuL + minGpuR) * 1000f;
                                }
                                if (maxFrontWrapL > -1f && maxFrontWrapR > -1f)
                                    avgFrontWrapMm += 0.5f * (maxFrontWrapL + maxFrontWrapR) * 1000f;
                                maxTrueCrossVerts = Mathf.Max(maxTrueCrossVerts, cross);
                                sampleCount++;
                            }
                        }

                        if (sampleCount > 0)
                        {
                            avgUndentGapL /= sampleCount;
                            avgUndentGapR /= sampleCount;
                            avgPlugCenterSpan /= sampleCount;
                            avgGpuGapL /= sampleCount;
                            avgGpuGapR /= sampleCount;
                            avgGpuSpan /= sampleCount;
                            avgPlugActRadMm /= sampleCount;
                            avgFrontWrapMm /= sampleCount;
                            avgVolRatio /= sampleCount;
                        }
                        Debug.Log(
                            $"KNEEL_S0_AFTER[{v.label},M{mIdx}]: plugDia={avgPlugActRadMm*2f:F1}mm " +
                            $"gpuSpan={avgGpuSpan:F1}mm(gapL={avgGpuGapL:+0.0;-0.0},gapR={avgGpuGapR:+0.0;-0.0}) " +
                            $"frontWrap={avgFrontWrapMm:+0.0;-0.0}mm vol={avgVolRatio:F3}x effRad={gpz.EffectiveRealRadiusScale:F2} strain={maxStrain:F2}x cross={maxTrueCrossVerts}");
                    }
                }

                // PART A2: Verify Scene 1 (Nipple, M0 & M1) across all 3 variants:
                //   (1) Exact live baked anatomical nipple center vs visual plug mesh shaft & GPZ plug line across full cycle
                //   (2) Front-tip GPU dent depth, plug pierce, partner Neck lock, and shaft bend metrics
                foreach (var v in variants)
                {
                    SetVariant(v.shape);
                    for (int mIdx = 6; mIdx <= 7; mIdx++)
                    {
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.SetFloat("MotionSpeed", 1f);
                        StepAll(35);

                        float maxFrontTipDentMm = 0f;
                        float avgFrontTipDentMm = 0f;
                        float minPiercePastFrontMm = float.MaxValue, maxPiercePastFrontMm = float.MinValue;
                        float sumVisRadMm = 0f, maxVisRadMm = 0f, sumGpzRadMm = 0f, maxGpzRadMm = 0f;
                        float sumSockErrMm = 0f, maxSockErrMm = 0f, sumBaseDiffMm = 0f;
                        float minVisLatMm = float.MaxValue, maxVisLatMm = float.MinValue;
                        float minVisVertMm = float.MaxValue, maxVisVertMm = float.MinValue;
                        float sumVisLatMm = 0f, sumVisVertMm = 0f;
                        float minGpzLatMm = float.MaxValue, maxGpzLatMm = float.MinValue;
                        float minGpzVertMm = float.MaxValue, maxGpzVertMm = float.MinValue;
                        float sumBoneRadMm = 0f, maxBoneRadMm = 0f;
                        float sumBoneLatMm = 0f, sumBoneVertMm = 0f;
                        float minBoneLatMm = float.MaxValue, maxBoneLatMm = float.MinValue;
                        float minBoneVertMm = float.MaxValue, maxBoneVertMm = float.MinValue;
                        float sumSilRadMm = 0f, maxSilRadMm = 0f;
                        int boneN = 0, silN = 0;
                        float maxBendDeg = 0f, maxNeckDriftMm = 0f, maxHipShiftMm = 0f, maxFootSlideMm = 0f;
                        Vector3 refLFootPos = kneel02Ctrl != null ? kneel02Ctrl.LastLFootWorldPos : Vector3.zero;
                        Vector3 refRFootPos = kneel02Ctrl != null ? kneel02Ctrl.LastRFootWorldPos : Vector3.zero;
                        float minBaseAxMm = float.MaxValue, maxBaseAxMm = float.MinValue;
                        float minBaseLatMm = float.MaxValue, maxBaseLatMm = float.MinValue;
                        float minBaseVertMm = float.MaxValue, maxBaseVertMm = float.MinValue;
                        float minGpzAxMm = float.MaxValue, maxGpzAxMm = float.MinValue;
                        float minNipX = float.MaxValue, maxNipX = float.MinValue;
                        float minNipY = float.MaxValue, maxNipY = float.MinValue;
                        float minNipZ = float.MaxValue, maxNipZ = float.MinValue;
                        float sumVisLenMm = 0f;
                        Vector3 refNeckPos = kneel02Ctrl != null ? kneel02Ctrl.LastNeckWorldPos : Vector3.zero;
                        int sampN = 0;

                        const int cycleSamples = 24;
                        for (int sample = 0; sample < cycleSamples; sample++)
                        {
                            StepAll(2);
                            Transform pTf = gpz.worldPlugTransform;
                            if (pTf == null || bodySmr == null || chestT == null) continue;
                            if (kneel02Ctrl != null)
                            {
                                maxNeckDriftMm = Mathf.Max(maxNeckDriftMm, Vector3.Distance(kneel02Ctrl.LastNeckWorldPos, refNeckPos) * 1000f);
                                maxHipShiftMm = Mathf.Max(maxHipShiftMm, kneel02Ctrl.LastCoaxialHipShiftMeters * 1000f);
                                maxFootSlideMm = Mathf.Max(maxFootSlideMm, Mathf.Max(
                                    Vector3.Distance(kneel02Ctrl.LastLFootWorldPos, refLFootPos),
                                    Vector3.Distance(kneel02Ctrl.LastRFootWorldPos, refRFootPos)) * 1000f);
                            }

                            Vector3 rodA = pTf.position;
                            Vector3 pAxis = pTf.forward.normalized;
                            Vector3 rodB = rodA + pAxis * gpz.nipplePlugLengthMeters;
                            float rodR = gpz.nipplePlugRadiusMeters * gpz.EffectiveRealRadiusScale;
                            float effM = gpz.EffectiveRealMarginMeters;
                            float effS = gpz.EffectiveRealSoftnessMeters;
                            Vector3 visBase = plugCtrl.LastVisualBaseWorld;
                            Vector3 visTip = plugCtrl.LastVisualTipWorld;
                            Vector3 visDir = (visTip - visBase).normalized;
                            float visLen = Vector3.Distance(visBase, visTip);
                            maxBendDeg = Mathf.Max(maxBendDeg, plugCtrl.LastShaftBendAngleDeg);
                            sumBaseDiffMm += Vector3.Distance(visBase, rodA) * 1000f;

                            bodySmr.BakeMesh(baked, useScale: true);
                            Matrix4x4 m2w = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                            var verts = baked.vertices;
                            var nrms = baked.normals;
                            bool isLeft = gpz.activeSocketMode == CleavageSocketMode.NippleLeft;
                            var tVerts = isLeft ? leftBreastVerts : rightBreastVerts;
                            var nipVerts = isLeft ? leftNippleVerts : rightNippleVerts;

                            // Ground-truth anatomical nipple center on live baked Milltina_body
                            Vector3 trueNipW = Vector3.zero;
                            if (nipVerts.Count > 0)
                            {
                                Vector3 sumP = Vector3.zero;
                                float maxCz = float.MinValue;
                                for (int i = 0; i < nipVerts.Count; i++)
                                {
                                    Vector3 wp = m2w.MultiplyPoint3x4(verts[nipVerts[i]]);
                                    sumP += wp;
                                    float cz = chestT.InverseTransformPoint(wp).z;
                                    if (cz > maxCz) maxCz = cz;
                                }
                                Vector3 tipSum = Vector3.zero;
                                int tipCnt = 0;
                                for (int i = 0; i < nipVerts.Count; i++)
                                {
                                    Vector3 wp = m2w.MultiplyPoint3x4(verts[nipVerts[i]]);
                                    float cz = chestT.InverseTransformPoint(wp).z;
                                    if (cz >= maxCz - 0.004f) { tipSum += wp; tipCnt++; }
                                }
                                trueNipW = tipCnt > 0 ? (tipSum / tipCnt) : (sumP / nipVerts.Count);
                            }
                            else
                            {
                                float bestCz = float.MinValue;
                                for (int i = 0; i < tVerts.Count; i++)
                                {
                                    Vector3 wp = m2w.MultiplyPoint3x4(verts[tVerts[i]]);
                                    float cz = chestT.InverseTransformPoint(wp).z;
                                    if (cz > bestCz) { bestCz = cz; trueNipW = wp; }
                                }
                            }

                            gpz.GetLiveCleavageSocketWorld(gpz.activeSocketMode, out Vector3 gpzSockW, out Vector3 gpzInsW);
                            float sockErrMm = Vector3.Distance(gpzSockW, trueNipW) * 1000f;
                            sumSockErrMm += sockErrMm;
                            maxSockErrMm = Mathf.Max(maxSockErrMm, sockErrMm);

                            // Local horizontal (right from partner POV) & vertical axes perpendicular to insertion axis
                            Vector3 refFwd = pAxis;
                            Vector3 rightAx = Vector3.Cross(Vector3.up, refFwd);
                            rightAx = rightAx.sqrMagnitude > 1e-6f ? rightAx.normalized : Vector3.right;
                            Vector3 upAx = Vector3.Cross(refFwd, rightAx).normalized;

                            // Exact geometry of visual plug base (pelvis anchor) & GPZ base relative to trueNipW
                            Vector3 baseToNip = trueNipW - visBase;
                            float baseAxMm = Vector3.Dot(baseToNip, refFwd) * 1000f;
                            float baseLatMm = -Vector3.Dot(baseToNip, rightAx) * 1000f; // visBase - trueNipW along rightAx
                            float baseVertMm = -Vector3.Dot(baseToNip, upAx) * 1000f;   // visBase - trueNipW along upAx
                            minBaseAxMm = Mathf.Min(minBaseAxMm, baseAxMm); maxBaseAxMm = Mathf.Max(maxBaseAxMm, baseAxMm);
                            minBaseLatMm = Mathf.Min(minBaseLatMm, baseLatMm); maxBaseLatMm = Mathf.Max(maxBaseLatMm, baseLatMm);
                            minBaseVertMm = Mathf.Min(minBaseVertMm, baseVertMm); maxBaseVertMm = Mathf.Max(maxBaseVertMm, baseVertMm);
                            float gpzAxMm = Vector3.Dot(trueNipW - rodA, pAxis) * 1000f;
                            minGpzAxMm = Mathf.Min(minGpzAxMm, gpzAxMm); maxGpzAxMm = Mathf.Max(maxGpzAxMm, gpzAxMm);
                            sumVisLenMm += visLen * 1000f;
                            minNipX = Mathf.Min(minNipX, trueNipW.x * 1000f); maxNipX = Mathf.Max(maxNipX, trueNipW.x * 1000f);
                            minNipY = Mathf.Min(minNipY, trueNipW.y * 1000f); maxNipY = Mathf.Max(maxNipY, trueNipW.y * 1000f);
                            minNipZ = Mathf.Min(minNipZ, trueNipW.z * 1000f); maxNipZ = Mathf.Max(maxNipZ, trueNipW.z * 1000f);

                            // 1) GPZ rod centerline intersection with nipple plane perpendicular to pAxis
                            float tGpz = Vector3.Dot(trueNipW - rodA, pAxis);
                            Vector3 gpzAtNip = rodA + pAxis * tGpz;
                            Vector3 gpzDelta = gpzAtNip - trueNipW;
                            float gpzLat = Vector3.Dot(gpzDelta, rightAx) * 1000f;
                            float gpzVert = Vector3.Dot(gpzDelta, upAx) * 1000f;
                            float gpzRad = Mathf.Sqrt(gpzLat * gpzLat + gpzVert * gpzVert);
                            sumGpzRadMm += gpzRad; maxGpzRadMm = Mathf.Max(maxGpzRadMm, gpzRad);
                            minGpzLatMm = Mathf.Min(minGpzLatMm, gpzLat); maxGpzLatMm = Mathf.Max(maxGpzLatMm, gpzLat);
                            minGpzVertMm = Mathf.Min(minGpzVertMm, gpzVert); maxGpzVertMm = Mathf.Max(maxGpzVertMm, gpzVert);

                            // 2) Visual plug chord (visBase -> visTip) intersection at nipple plane
                            float tVis = Vector3.Dot(trueNipW - visBase, visDir);
                            Vector3 visAtNip = visBase + visDir * tVis;
                            Vector3 visDelta = visAtNip - trueNipW;
                            float visLat = Vector3.Dot(visDelta, rightAx) * 1000f;
                            float visVert = Vector3.Dot(visDelta, upAx) * 1000f;
                            float visRad = Mathf.Sqrt(visLat * visLat + visVert * visVert);
                            sumVisRadMm += visRad; maxVisRadMm = Mathf.Max(maxVisRadMm, visRad);
                            sumVisLatMm += visLat; sumVisVertMm += visVert;
                            minVisLatMm = Mathf.Min(minVisLatMm, visLat); maxVisLatMm = Mathf.Max(maxVisLatMm, visLat);
                            minVisVertMm = Mathf.Min(minVisVertMm, visVert); maxVisVertMm = Mathf.Max(maxVisVertMm, visVert);

                            // 3) Actual curved visual plug bone polyline (GST_HBC.001..005 -> tip) & pure shaft silhouette
                            //    midpoint (sw >= 0.85 on GST_HBC.001..005, excluding L/R hanging base bulges) at nipple plane
                            if (plugCtrl != null && plugCtrl.ActivePlugInstance != null)
                            {
                                Transform b1 = plugCtrl.ActivePlugInstance.transform.Find("PlugModel/Armature/GST_HBC_root/GST_HBC.001");
                                Transform b2 = b1 != null ? b1.Find("GST_HBC.002") : null;
                                Transform b3 = b2 != null ? b2.Find("GST_HBC.003") : null;
                                Transform b5 = b3 != null ? b3.Find("GST_HBC.004/GST_HBC.005") : null;
                                if (b1 != null && b2 != null && b3 != null && b5 != null)
                                {
                                    float targetA = Vector3.Dot(trueNipW, refFwd);
                                    Vector3[] pts = new[] { b1.position, b2.position, b3.position, b5.position, visTip };
                                    Vector3 boneAtNip = pts[0];
                                    for (int k = 0; k < pts.Length - 1; k++)
                                    {
                                        float ak = Vector3.Dot(pts[k], refFwd);
                                        float ak1 = Vector3.Dot(pts[k + 1], refFwd);
                                        if (k == 0 && targetA <= ak) { boneAtNip = pts[0] + (pts[1] - pts[0]) * ((targetA - ak) / Mathf.Max(1e-5f, ak1 - ak)); break; }
                                        if (targetA >= ak && targetA <= ak1) { boneAtNip = Vector3.Lerp(pts[k], pts[k + 1], (targetA - ak) / Mathf.Max(1e-5f, ak1 - ak)); break; }
                                        boneAtNip = pts[k + 1];
                                    }
                                    Vector3 bDelta = boneAtNip - trueNipW;
                                    float bLat = Vector3.Dot(bDelta, rightAx) * 1000f;
                                    float bVert = Vector3.Dot(bDelta, upAx) * 1000f;
                                    float bRad = Mathf.Sqrt(bLat * bLat + bVert * bVert);
                                    sumBoneRadMm += bRad; maxBoneRadMm = Mathf.Max(maxBoneRadMm, bRad);
                                    sumBoneLatMm += bLat; sumBoneVertMm += bVert;
                                    minBoneLatMm = Mathf.Min(minBoneLatMm, bLat); maxBoneLatMm = Mathf.Max(maxBoneLatMm, bLat);
                                    minBoneVertMm = Mathf.Min(minBoneVertMm, bVert); maxBoneVertMm = Mathf.Max(maxBoneVertMm, bVert);
                                    boneN++;
                                }
                            }
                            var plugSmr = plugCtrl != null ? plugCtrl.ActivePlugPrimarySmr : null;
                            if (plugSmr != null && plugSmr.sharedMesh != null && baseAxMm >= 18f)
                            {
                                var pBones = plugSmr.bones;
                                var pBws = plugSmr.sharedMesh.boneWeights;
                                var shaftBoneSet = new HashSet<int>();
                                if (pBones != null)
                                {
                                    for (int bi = 0; bi < pBones.Length; bi++)
                                    {
                                        string bn = pBones[bi] != null ? pBones[bi].name : string.Empty;
                                        if (bn.IndexOf("GST_HBC.", StringComparison.OrdinalIgnoreCase) >= 0)
                                            shaftBoneSet.Add(bi);
                                    }
                                }
                                plugSmr.BakeMesh(plugBaked, useScale: true);
                                var pVerts = plugBaked.vertices;
                                Matrix4x4 pm2w = Matrix4x4.TRS(plugSmr.transform.position, plugSmr.transform.rotation, Vector3.one);
                                float sMinL = float.MaxValue, sMaxL = float.MinValue, sMinV = float.MaxValue, sMaxV = float.MinValue;
                                for (int pi = 0; pi < pVerts.Length; pi++)
                                {
                                    if (shaftBoneSet.Count > 0 && pBws != null && pi < pBws.Length)
                                    {
                                        var bw = pBws[pi];
                                        float sw = (shaftBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                                 + (shaftBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                                 + (shaftBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                                 + (shaftBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                        if (sw < 0.85f) continue;
                                    }
                                    Vector3 pw = pm2w.MultiplyPoint3x4(pVerts[pi]);
                                    if (Mathf.Abs(Vector3.Dot(pw - trueNipW, refFwd)) < 0.010f)
                                    {
                                        Vector3 dv = pw - trueNipW;
                                        float dl = Vector3.Dot(dv, rightAx) * 1000f;
                                        float du = Vector3.Dot(dv, upAx) * 1000f;
                                        if (dl < sMinL) sMinL = dl; if (dl > sMaxL) sMaxL = dl;
                                        if (du < sMinV) sMinV = du; if (du > sMaxV) sMaxV = du;
                                    }
                                }
                                if (sMinL < 1e5f && sMinV < 1e5f)
                                {
                                    float midL = 0.5f * (sMinL + sMaxL);
                                    float midV = 0.5f * (sMinV + sMaxV);
                                    float sRad = Mathf.Sqrt(midL * midL + midV * midV);
                                    sumSilRadMm += sRad; maxSilRadMm = Mathf.Max(maxSilRadMm, sRad);
                                    silN++;
                                }
                            }

                            float frameMaxDent = 0f;
                            float frontUndentT = float.MaxValue, frontDentT = float.MaxValue;
                            for (int i = 0; i < tVerts.Count; i++)
                            {
                                int vi = tVerts[i];
                                Vector3 wv = m2w.MultiplyPoint3x4(verts[vi]);
                                Vector3 wn = (bodySmr.transform.rotation * nrms[vi]).normalized;
                                Vector2 uv = (bodyUvs != null && vi < bodyUvs.Length) ? bodyUvs[vi] : Vector2.zero;
                                Vector3 dw = gpz.LastRealDentActive
                                    ? EvalGpzRealDentWorld(wv, wn, uv, rodA, rodB, rodR, effM, effS, gpz.realMaxDepthMeters, gpz.realBreastFadeStartMeters, gpz.realBreastFadeEndMeters)
                                    : wv;
                                Vector3 relU = wv - visBase;
                                float tu = Vector3.Dot(relU, visDir);
                                float ru = (relU - visDir * tu).magnitude;
                                if (ru < 0.025f && tu > 0.005f)
                                {
                                    float dentMm = Vector3.Distance(wv, dw) * 1000f;
                                    if (dentMm > frameMaxDent) frameMaxDent = dentMm;
                                    if (ru < 0.016f && tu < frontUndentT) frontUndentT = tu;
                                }
                                Vector3 relD = dw - visBase;
                                float td = Vector3.Dot(relD, visDir);
                                float rd = (relD - visDir * td).magnitude;
                                if (rd < 0.016f && td > 0.005f && td < frontDentT) frontDentT = td;
                            }
                            maxFrontTipDentMm = Mathf.Max(maxFrontTipDentMm, frameMaxDent);
                            avgFrontTipDentMm += frameMaxDent;
                            if (frontDentT < 10f)
                            {
                                float pierceMm = (visLen - frontDentT) * 1000f;
                                minPiercePastFrontMm = Mathf.Min(minPiercePastFrontMm, pierceMm);
                                maxPiercePastFrontMm = Mathf.Max(maxPiercePastFrontMm, pierceMm);
                            }
                            sampN++;
                        }
                        if (sampN > 0)
                        {
                            avgFrontTipDentMm /= sampN;
                            sumVisRadMm /= sampN;
                            sumGpzRadMm /= sampN;
                            sumSockErrMm /= sampN;
                            sumBaseDiffMm /= sampN;
                            sumVisLatMm /= sampN;
                            sumVisVertMm /= sampN;
                        }
                        if (boneN > 0)
                        {
                            sumBoneRadMm /= boneN;
                            sumBoneLatMm /= boneN;
                            sumBoneVertMm /= boneN;
                        }
                        if (silN > 0)
                            sumSilRadMm /= silN;
                        Debug.Log(
                            $"KNEEL_S1_CENTER[{v.label},M{mIdx - 6}]: shaftBoneRadAvg={sumBoneRadMm:F1}mm(max={maxBoneRadMm:F1}mm) " +
                            $"boneLat={sumBoneLatMm:+0.0;-0.0}mm[{minBoneLatMm:+0.0;-0.0}..{maxBoneLatMm:+0.0;-0.0}] " +
                            $"boneVert={sumBoneVertMm:+0.0;-0.0}mm[{minBoneVertMm:+0.0;-0.0}..{maxBoneVertMm:+0.0;-0.0}] " +
                            $"silMidRad={sumSilRadMm:F1}mm(max={maxSilRadMm:F1}mm) gpzRad={sumGpzRadMm:F1}mm(max={maxGpzRadMm:F1}mm " +
                            $"lat=[{minGpzLatMm:+0.0;-0.0}..{maxGpzLatMm:+0.0;-0.0}] vert=[{minGpzVertMm:+0.0;-0.0}..{maxGpzVertMm:+0.0;-0.0}]) " +
                            $"sockVsNip={sumSockErrMm:F1}mm(max={maxSockErrMm:F1}mm) bendMax={maxBendDeg:F1}deg hipShiftMax={maxHipShiftMm:F1}mm neckDrift={maxNeckDriftMm:F2}mm footSlide={maxFootSlideMm:F2}mm");
                        Debug.Log(
                            $"KNEEL_S1_GEOM[{v.label},M{mIdx - 6}]: visLen={sumVisLenMm / Mathf.Max(1, sampN):F1}mm " +
                            $"visBaseToNipAx=[{minBaseAxMm:+0.0;-0.0}..{maxBaseAxMm:+0.0;-0.0}]mm gpzBaseToNipAx=[{minGpzAxMm:+0.0;-0.0}..{maxGpzAxMm:+0.0;-0.0}]mm " +
                            $"visBaseOffLat=[{minBaseLatMm:+0.0;-0.0}..{maxBaseLatMm:+0.0;-0.0}]mm visBaseOffVert=[{minBaseVertMm:+0.0;-0.0}..{maxBaseVertMm:+0.0;-0.0}]mm " +
                            $"nipSpanMm=(dX={maxNipX - minNipX:F1},dY={maxNipY - minNipY:F1},dZ={maxNipZ - minNipZ:F1})");
                        Debug.Log(
                            $"KNEEL_S1_VERIFY[{v.label},M{mIdx - 6}]: realMaxD={gpz.realMaxDepthMeters*1000f:F1}mm effRad={gpz.EffectiveRealRadiusScale:F2} " +
                            $"frontTipDentMax={maxFrontTipDentMm:F1}mm(avg={avgFrontTipDentMm:F1}mm) piercePastDentSkin=[{minPiercePastFrontMm:+0.0;-0.0}..{maxPiercePastFrontMm:+0.0;-0.0}]mm");
                    }
                }

                // PART B: Capture 3-variant comparison sheets or Scene 1 motion MP4 (ONLY when running with -Graphics)
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                {
                    foreach (var cv in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    {
                        if (cv != null && cv.enabled) { cv.enabled = false; hiddenCanvases.Add(cv); }
                    }

                    if (!string.IsNullOrEmpty(recordScene1Mp4))
                    {
                        // RTX 50-series TDR & frozen-skinning guards (in-memory only, restored in finally)
                        ShaderUtil.allowAsyncCompilation = false;
                        Shader cutoutSh = Shader.Find("Hidden/lilToonCutout");
                        Shader cutoutOutlineSh = Shader.Find("Hidden/lilToonCutoutOutline");
                        if (cutoutSh != null)
                        {
                            var seenMats = new HashSet<Material>();
                            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                            {
                                if (r == null || r.sharedMaterials == null) continue;
                                foreach (var m in r.sharedMaterials)
                                {
                                    if (m == null || m.shader == null || !seenMats.Add(m)) continue;
                                    string sn = m.shader.name;
                                    if (sn.IndexOf("lilToonTransparent", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        matBackups.Add((m, m.shader, m.renderQueue));
                                        m.shader = (sn.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0 && cutoutOutlineSh != null) ? cutoutOutlineSh : cutoutSh;
                                        m.renderQueue = 2450;
                                    }
                                }
                            }
                        }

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
                                hiddenClothGos.Add(r.gameObject);
                                r.gameObject.SetActive(false);
                            }
                        }

                        void GuardSmrs()
                        {
                            foreach (var smr in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                            {
                                if (smr == null) continue;
                                bool exists = false;
                                for (int k = 0; k < smrBackups.Count; k++)
                                    if (smrBackups[k].smr == smr) { exists = true; break; }
                                if (!exists) smrBackups.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                                smr.forceMatrixRecalculationPerRender = true;
                                smr.updateWhenOffscreen = true;
                            }
                        }

                        const int tw = 384, th = 384;
                        const int outW = tw * 3, outH = th * 2; // 1152x768 (3 cols = V1/V2/V3, 2 rows = Partner POV top / Nipple Close-Up bottom)
                        const int framesPerMotion = 50; // 1 full 1.67s cycle @ 30fps per motion
                        const int totalFrames = framesPerMotion * 2; // 100 frames = 3.33s (M0 Right -> M1 Left)
                        camGo = new GameObject("__KneelS1Mp4Cam");
                        var cam = camGo.AddComponent<Camera>();
                        cam.fieldOfView = 30f;
                        cam.nearClipPlane = 0.02f;
                        cam.farClipPlane = 20f;
                        cam.allowMSAA = false;
                        cam.stereoTargetEye = StereoTargetEyeMask.None;
                        var urpData = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                        urpData.renderPostProcessing = true;
                        rt = new RenderTexture(tw, th, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                        panelTex = new Texture2D(tw, th, TextureFormat.RGBA32, false, false);
                        cam.targetTexture = rt;

                        byte[][] frameBuffers = new byte[totalFrames][];
                        for (int fi = 0; fi < totalFrames; fi++)
                            frameBuffers[fi] = new byte[outW * outH * 3];

                        void RenderTileIntoFrame(int fi, int col, int rowFromTop, Vector3 camPos, Vector3 lookAt)
                        {
                            camGo.transform.position = camPos;
                            camGo.transform.LookAt(lookAt, Vector3.up);
                            cam.Render();
                            var prev = RenderTexture.active;
                            RenderTexture.active = rt;
                            panelTex.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                            panelTex.Apply(false, false);
                            RenderTexture.active = prev;
                            Color32[] px = panelTex.GetPixels32();
                            byte[] dst = frameBuffers[fi];
                            int xOff = col * tw;
                            int yOff = rowFromTop * th;
                            for (int y = 0; y < th; y++)
                            {
                                // Flip Unity bottom-up ReadPixels into top-down RGB24 row
                                int srcRow = (th - 1 - y) * tw;
                                int dstRow = ((yOff + y) * outW + xOff) * 3;
                                for (int x = 0; x < tw; x++)
                                {
                                    Color32 c = px[srcRow + x];
                                    int di = dstRow + x * 3;
                                    dst[di] = c.r;
                                    dst[di + 1] = c.g;
                                    dst[di + 2] = c.b;
                                }
                            }
                        }

                        for (int vi = 0; vi < variants.Length; vi++)
                        {
                            var v = variants[vi];
                            for (int seg = 0; seg < 2; seg++)
                            {
                                int mIdx = 6 + seg; // 6 = M0 Right, 7 = M1 Left
                                SetVariant(v.shape);
                                anim.SetInteger("PostureMode", 0);
                                anim.SetInteger("MotionIndex", mIdx);
                                anim.SetFloat("MotionSpeed", 1f);
                                StepAll(35);
                                GuardSmrs();
                                // Warm GPU shaders once per variant/motion
                                cam.Render(); GL.Flush();

                                for (int f = 0; f < framesPerMotion; f++)
                                {
                                    StepAll(1);
                                    int fi = seg * framesPerMotion + f;
                                    if (gpz.worldPlugTransform != null)
                                    {
                                        gpz.GetLiveCleavageSocketWorld(gpz.activeSocketMode, out Vector3 nipW, out _);
                                        Vector3 pAx = gpz.worldPlugTransform.forward.normalized;
                                        // Outer side vector: Right breast (M0) -> viewer's left (-Cross(up,pAx)), Left breast (M1) -> mirror (+Cross(up,pAx))
                                        Vector3 sideW = (seg == 0 ? -1f : 1f) * Vector3.Cross(Vector3.up, pAx).normalized;
                                        Vector3 povPos = kneel02Ctrl != null
                                            ? (kneel02Ctrl.LastNeckWorldPos + Vector3.up * 0.14f)
                                            : (nipW - pAx * 0.32f + Vector3.up * 0.24f);
                                        Vector3 closePos = nipW + sideW * 0.24f - pAx * 0.10f + Vector3.up * 0.03f;
                                        RenderTileIntoFrame(fi, vi, 0, povPos, nipW);    // top row: Partner POV
                                        RenderTileIntoFrame(fi, vi, 1, closePos, nipW);  // bottom row: Outer 3/4 Nipple Close-Up
                                    }
                                }
                            }
                        }

                        string projRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
                        recordedMp4AbsPath = Path.IsPathRooted(recordScene1Mp4)
                            ? recordScene1Mp4
                            : Path.GetFullPath(Path.Combine(projRoot, recordScene1Mp4));
                        Directory.CreateDirectory(Path.GetDirectoryName(recordedMp4AbsPath));

                        const string ffmpegExe = @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe";
                        if (!File.Exists(ffmpegExe))
                            throw new FileNotFoundException("ffmpeg not found: " + ffmpegExe);

                        var psi = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = ffmpegExe,
                            Arguments = $"-y -f rawvideo -pix_fmt rgb24 -s {outW}x{outH} -r 30 -i pipe:0 -c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p -movflags +faststart \"{recordedMp4AbsPath}\"",
                            UseShellExecute = false,
                            RedirectStandardInput = true,
                            RedirectStandardError = true,
                            CreateNoWindow = true
                        };
                        using (var proc = System.Diagnostics.Process.Start(psi))
                        {
                            var stdin = proc.StandardInput.BaseStream;
                            for (int fi = 0; fi < totalFrames; fi++)
                                stdin.Write(frameBuffers[fi], 0, frameBuffers[fi].Length);
                            stdin.Flush();
                            stdin.Close();
                            string err = proc.StandardError.ReadToEnd();
                            proc.WaitForExit();
                            if (proc.ExitCode != 0)
                                throw new InvalidOperationException($"ffmpeg failed ({proc.ExitCode}): {err}");
                        }
                        long mp4Bytes = new FileInfo(recordedMp4AbsPath).Length;
                        Debug.Log($"KNEEL_S1_MP4_SAVED: path={recordedMp4AbsPath} bytes={mp4Bytes} frames={totalFrames} fps=30 res={outW}x{outH}");
                    }
                    else
                    {
                        const int pw = 512, ph = 512;
                        camGo = new GameObject("__KneelCheckCam");
                        var cam = camGo.AddComponent<Camera>();
                        cam.fieldOfView = 30f;
                        cam.nearClipPlane = 0.02f;
                        cam.farClipPlane = 20f;
                        cam.allowMSAA = false;
                        cam.stereoTargetEye = StereoTargetEyeMask.None;
                        var urpData = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                        urpData.renderPostProcessing = true;
                        rt = new RenderTexture(pw, ph, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                        panelTex = new Texture2D(pw, ph, TextureFormat.RGBA32, false, false);
                        cam.targetTexture = rt;
                        s1Sheet = new Texture2D(pw * 3, ph * 2, TextureFormat.RGBA32, false, false);
                        s0Sheet = new Texture2D(pw * 3, ph * 2, TextureFormat.RGBA32, false, false);

                        void BlitPanel(Texture2D sheet, int col, int rowFromBottom, Vector3 camPos, Vector3 lookAt)
                        {
                            camGo.transform.position = camPos;
                            camGo.transform.LookAt(lookAt, Vector3.up);
                            cam.Render(); GL.Flush(); cam.Render();
                            var prev = RenderTexture.active;
                            RenderTexture.active = rt;
                            panelTex.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
                            panelTex.Apply();
                            RenderTexture.active = prev;
                            sheet.SetPixels32(col * pw, rowFromBottom * ph, pw, ph, panelTex.GetPixels32());
                        }

                        for (int vi = 0; vi < variants.Length; vi++)
                        {
                            var v = variants[vi];
                            // Scene 1 M0 (deep thrust frame)
                            SetVariant(v.shape);
                            anim.SetInteger("PostureMode", 0);
                            anim.SetInteger("MotionIndex", 6);
                            anim.SetFloat("MotionSpeed", 1f);
                            StepAll(42);
                            if (gpz.worldPlugTransform != null)
                            {
                                gpz.GetLiveCleavageSocketWorld(gpz.activeSocketMode, out Vector3 nipW, out _);
                                Vector3 pAx = gpz.worldPlugTransform.forward.normalized;
                                Vector3 sideW = -Vector3.Cross(Vector3.up, pAx).normalized;
                                Vector3 povPos = kneel02Ctrl != null ? (kneel02Ctrl.LastNeckWorldPos + Vector3.up * 0.14f) : (nipW - pAx * 0.32f + Vector3.up * 0.24f);
                                BlitPanel(s1Sheet, vi, 1, povPos, nipW); // top row: Partner POV
                                BlitPanel(s1Sheet, vi, 0, nipW + sideW * 0.26f - pAx * 0.10f + Vector3.up * 0.04f, nipW); // bottom row: Outer 3/4 close-up
                            }

                            if (!scene1Only)
                            {
                                // Scene 0 M2 (after fix)
                                SetVariant(v.shape);
                                anim.SetInteger("PostureMode", 0);
                                anim.SetInteger("MotionIndex", 2);
                                anim.SetFloat("MotionSpeed", 1f);
                                StepAll(40);
                                if (gpz.worldPlugTransform != null && chestT != null)
                                {
                                    Vector3 focus = 0.5f * (plugCtrl.LastVisualBaseWorld + plugCtrl.LastVisualTipWorld);
                                    Vector3 pFwd = -chestT.forward;
                                    Vector3 povPos = focus - pFwd * 0.30f + Vector3.up * 0.26f;
                                    Vector3 front3Q = focus - pFwd * 0.28f + chestT.right * 0.16f + Vector3.up * 0.08f;
                                    BlitPanel(s0Sheet, vi, 1, povPos, focus);
                                    BlitPanel(s0Sheet, vi, 0, front3Q, focus);
                                }
                            }
                        }

                        s1Sheet.Apply();
                        string workDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../work_unity"));
                        Directory.CreateDirectory(workDir);
                        File.WriteAllBytes(Path.Combine(workDir, "s1_3variant_check.png"), s1Sheet.EncodeToPNG());
                        if (!scene1Only)
                        {
                            s0Sheet.Apply();
                            File.WriteAllBytes(Path.Combine(workDir, "s0_m2_3variant_check.png"), s0Sheet.EncodeToPNG());
                        }
                        Debug.Log("KNEEL_PREVIEW_SAVED: s1_3variant_check.png" + (scene1Only ? "" : " & s0_m2_3variant_check.png"));
                    }
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsyncComp;
                for (int i = matBackups.Count - 1; i >= 0; i--)
                    if (matBackups[i].mat != null && matBackups[i].origSh != null)
                    {
                        matBackups[i].mat.shader = matBackups[i].origSh;
                        matBackups[i].mat.renderQueue = matBackups[i].origQ;
                    }
                for (int i = 0; i < smrBackups.Count; i++)
                    if (smrBackups[i].smr != null)
                    {
                        smrBackups[i].smr.forceMatrixRecalculationPerRender = smrBackups[i].prevForce;
                        smrBackups[i].smr.updateWhenOffscreen = smrBackups[i].prevOffscreen;
                    }
                foreach (var g in hiddenClothGos) if (g != null) g.SetActive(true);
                UnityEngine.Object.DestroyImmediate(baked);
                UnityEngine.Object.DestroyImmediate(plugBaked);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (s1Sheet != null) UnityEngine.Object.DestroyImmediate(s1Sheet);
                if (s0Sheet != null) UnityEngine.Object.DestroyImmediate(s0Sheet);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                foreach (var cv in hiddenCanvases) if (cv != null) cv.enabled = true;
                if (gpzMaskReadable != null) UnityEngine.Object.DestroyImmediate(gpzMaskReadable);
                if (plugCtrl != null) plugCtrl.DestroyRuntimePlug();
            }

            if (!string.IsNullOrEmpty(recordedMp4AbsPath))
                Debug.Log($"RESULT_JSON: {{\"ok\":true,\"mp4\":\"{recordedMp4AbsPath.Replace("\\", "/")}\"}}");
            else
                Debug.Log("RESULT_JSON: {\"ok\":true}");
        }

        /// <summary>
        /// Fast Verify-First (-nographics) quantitative audit of Scene 0 (M2..M4) finger/thumb/palm vs breast skin
        /// penetration, fingertip flush contact gap, hand-obstacle-stop shift, partner body clearance, and wrist/elbow smoothness.
        /// </summary>
        public static void DiagnoseKneelHandFingerContactBatch()
        {
            const string scenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var milltina = GameObject.Find("Milltina_Playable");
            if (milltina == null) { Debug.LogError("KNEEL_HAND_ERR: Milltina_Playable not found"); EditorApplication.Exit(1); return; }

            var anim = milltina.GetComponent<Animator>();
            var softBody = milltina.GetComponent<SoftBodyBreastController>();
            var handRig = milltina.GetComponent<SelfHandBreastRigController>();
            var gpz = milltina.GetComponent<GPZOpenXRContactBridge>();
            var kneelCtrl = milltina.GetComponent<KneelUprightPartnerController>();
            var plugCtrl = milltina.GetComponent<RuntimePlugVisualController>();
            var bodySmr = gpz != null ? gpz.bodySkinnedMesh : null;
            if (anim == null || softBody == null || handRig == null || gpz == null || kneelCtrl == null || bodySmr == null)
            {
                Debug.LogError("KNEEL_HAND_ERR: Missing core components");
                EditorApplication.Exit(1);
                return;
            }

            // Build vertex index buckets on Milltina_body: Left/Right breast, Left/Right 4-fingers, thumbs, palms
            var leftBreast = new List<int>(1024);
            var rightBreast = new List<int>(1024);
            var leftFingers = new List<int>(1024);
            var rightFingers = new List<int>(1024);
            var leftThumb = new List<int>(256);
            var rightThumb = new List<int>(256);
            var leftPalm = new List<int>(512);
            var rightPalm = new List<int>(512);
            var fingerDistBonesL = new Transform[4];
            var fingerDistBonesR = new Transform[4];

            {
                Transform bL = softBody.breastLeft, bR = softBody.breastRight;
                Transform hL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform hR = anim.GetBoneTransform(HumanBodyBones.RightHand);
                var fSetL = new HashSet<int>(); var fSetR = new HashSet<int>();
                var tSetL = new HashSet<int>(); var tSetR = new HashSet<int>();
                var pSetL = new HashSet<int>(); var pSetR = new HashSet<int>();
                var brSetL = new HashSet<int>(); var brSetR = new HashSet<int>();

                HumanBodyBones[] lF = {
                    HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
                    HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
                    HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
                    HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal
                };
                HumanBodyBones[] rF = {
                    HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
                    HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
                    HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
                    HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
                };
                HumanBodyBones[] lT = { HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal };
                HumanBodyBones[] rT = { HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal };
                fingerDistBonesL[0] = anim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                fingerDistBonesL[1] = anim.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                fingerDistBonesL[2] = anim.GetBoneTransform(HumanBodyBones.LeftRingDistal);
                fingerDistBonesL[3] = anim.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                fingerDistBonesR[0] = anim.GetBoneTransform(HumanBodyBones.RightIndexDistal);
                fingerDistBonesR[1] = anim.GetBoneTransform(HumanBodyBones.RightMiddleDistal);
                fingerDistBonesR[2] = anim.GetBoneTransform(HumanBodyBones.RightRingDistal);
                fingerDistBonesR[3] = anim.GetBoneTransform(HumanBodyBones.RightLittleDistal);

                var lFTrans = new HashSet<Transform>(); foreach (var b in lF) { var t = anim.GetBoneTransform(b); if (t != null) lFTrans.Add(t); }
                var rFTrans = new HashSet<Transform>(); foreach (var b in rF) { var t = anim.GetBoneTransform(b); if (t != null) rFTrans.Add(t); }
                var lTTrans = new HashSet<Transform>(); foreach (var b in lT) { var t = anim.GetBoneTransform(b); if (t != null) lTTrans.Add(t); }
                var rTTrans = new HashSet<Transform>(); foreach (var b in rT) { var t = anim.GetBoneTransform(b); if (t != null) rTTrans.Add(t); }

                var bones = bodySmr.bones;
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    Transform bt = bones[bi];
                    if (bt == null) continue;
                    if (bL != null && (bt == bL || bt.IsChildOf(bL))) brSetL.Add(bi);
                    if (bR != null && (bt == bR || bt.IsChildOf(bR))) brSetR.Add(bi);
                    if (lFTrans.Contains(bt)) fSetL.Add(bi);
                    if (rFTrans.Contains(bt)) fSetR.Add(bi);
                    if (lTTrans.Contains(bt)) tSetL.Add(bi);
                    if (rTTrans.Contains(bt)) tSetR.Add(bi);
                    if (bt == hL) pSetL.Add(bi);
                    if (bt == hR) pSetR.Add(bi);
                }

                var bw = bodySmr.sharedMesh.boneWeights;
                float SumW(BoneWeight w, HashSet<int> set) =>
                    (set.Contains(w.boneIndex0) ? w.weight0 : 0f) + (set.Contains(w.boneIndex1) ? w.weight1 : 0f) +
                    (set.Contains(w.boneIndex2) ? w.weight2 : 0f) + (set.Contains(w.boneIndex3) ? w.weight3 : 0f);
                for (int vi = 0; vi < bw.Length; vi++)
                {
                    if (SumW(bw[vi], brSetL) >= 0.40f) leftBreast.Add(vi);
                    if (SumW(bw[vi], brSetR) >= 0.40f) rightBreast.Add(vi);
                    if (SumW(bw[vi], fSetL) >= 0.45f) leftFingers.Add(vi);
                    if (SumW(bw[vi], fSetR) >= 0.45f) rightFingers.Add(vi);
                    if (SumW(bw[vi], tSetL) >= 0.45f) leftThumb.Add(vi);
                    if (SumW(bw[vi], tSetR) >= 0.45f) rightThumb.Add(vi);
                    if (SumW(bw[vi], pSetL) >= 0.50f && SumW(bw[vi], fSetL) < 0.25f && SumW(bw[vi], tSetL) < 0.25f) leftPalm.Add(vi);
                    if (SumW(bw[vi], pSetR) >= 0.50f && SumW(bw[vi], fSetR) < 0.25f && SumW(bw[vi], tSetR) < 0.25f) rightPalm.Add(vi);
                }
            }

            Debug.Log($"KNEEL_HAND_BUCKETS: brL={leftBreast.Count} brR={rightBreast.Count} fL={leftFingers.Count} fR={rightFingers.Count} tL={leftThumb.Count} tR={rightThumb.Count} pL={leftPalm.Count} pR={rightPalm.Count}");

            Transform lHandT = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHandT = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lElbT = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rElbT = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform lThProxT = anim.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
            Transform rThProxT = anim.GetBoneTransform(HumanBodyBones.RightThumbProximal);
            Transform lThInterT = anim.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
            Transform rThInterT = anim.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);

            var variants = new (string label, MilltinaNoBraBodyShape shape)[]
            {
                ("V1_Cow0",   MilltinaNoBraBodyShape.NoBra_Big100_Cow0),
                ("V2_Cow100", MilltinaNoBraBodyShape.NoBra_Big100_Cow100),
                ("V3_PlusXL", MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL),
            };

            void StepAll(int n)
            {
                const float dt = 1f / 30f;
                for (int i = 0; i < n; i++)
                {
                    anim.Update(dt);
                    kneelCtrl.StepPreSoftBody(dt);
                    handRig.StepHandFit(dt);
                    softBody.StepSoftBody(dt);
                    gpz.ApplyGPZContactsToRenderer();
                    if (plugCtrl != null) plugCtrl.StepPlugVisualSync();
                }
            }

            // Smooth Gaussian signed distance from query world point to breast surface verts/normals
            float EvalSignedDistToBreast(Vector3 qW, Vector3[] brPos, Vector3[] brNrm)
            {
                const float r2Max = 0.030f * 0.030f;
                const float inv2Sig2 = 1f / (2f * 0.012f * 0.012f);
                float bestSq = float.MaxValue;
                int bestI = 0;
                Vector3 wP = Vector3.zero, wN = Vector3.zero;
                float wSum = 0f;
                for (int i = 0; i < brPos.Length; i++)
                {
                    float d2 = (brPos[i] - qW).sqrMagnitude;
                    if (d2 < bestSq) { bestSq = d2; bestI = i; }
                    if (d2 <= r2Max)
                    {
                        float tR = 1f - d2 / r2Max;
                        float gw = tR * tR * Mathf.Exp(-d2 * inv2Sig2);
                        wP += brPos[i] * gw;
                        wN += brNrm[i] * gw;
                        wSum += gw;
                    }
                }
                Vector3 pAvg = wSum > 1e-6f ? (wP / wSum) : brPos[bestI];
                Vector3 nAvg = wN.sqrMagnitude > 1e-6f ? wN.normalized : brNrm[bestI];
                float sd = Vector3.Dot(qW - pAvg, nAvg);
                return (bestSq <= 0.028f * 0.028f) ? sd : (sd < 0f ? sd : Mathf.Sqrt(bestSq));
            }

            Mesh baked = new Mesh();
            try
            {
                foreach (var v in variants)
                {
                    kneelCtrl.ForceClearKneelStates(immediate: true);
                    anim.Rebind();
                    anim.Update(0f);
                    softBody.deactivateBraMeshForNoBra = true;
                    softBody.SetBodyShape(v.shape, reinitializeRest: true);
                    handRig.ResetTransitionLatches();
                    handRig.CalibrateSurfaceSockets(forceRecalibrate: true);
                    gpz.CalibrateCleavageSockets(force: true);
                    gpz.CalibrateNippleSockets(force: true);
                    if (softBody.springProxyLeft != null) softBody.springProxyLeft.localRotation = Quaternion.identity;
                    if (softBody.springProxyRight != null) softBody.springProxyRight.localRotation = Quaternion.identity;
                    softBody.ResetSimulationState();

                    for (int mIdx = 0; mIdx <= 4; mIdx++)
                    {
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", mIdx);
                        anim.SetFloat("MotionSpeed", 1f);
                        StepAll(35);

                        float worstFingPenMmL = 0f, worstFingPenMmR = 0f;
                        float worstThumbPenMmL = 0f, worstThumbPenMmR = 0f;
                        float worstPalmPenMmL = 0f, worstPalmPenMmR = 0f;
                        float maxMinFingGapMmL = -999f, maxMinFingGapMmR = -999f;
                        float maxTipFloatMmL = -999f, maxTipFloatMmR = -999f;
                        float maxThBaseDistMmL = -999f, maxThBaseDistMmR = -999f;
                        float minThBaseDistMmL = 999f, minThBaseDistMmR = 999f;
                        float maxThInterDistMmL = -999f, maxThInterDistMmR = -999f;
                        float maxStopShiftMmL = 0f, maxStopShiftMmR = 0f;
                        float minPartnerPalmMm = 999f, minPartnerFingMm = 999f, minPartnerThumbMm = 999f;
                        float maxWristStepMm = 0f, maxElbowStepMm = 0f;
                        int penVertsMaxL = 0, penVertsMaxR = 0;
                        // Track breast-Z vs hand-Z correlation (detects opposite-direction hand motion when breast moves forward!)
                        var brZHist = new float[24];
                        var hdZHist = new float[24];

                        Vector3 prevWL = Vector3.zero, prevWR = Vector3.zero, prevEL = Vector3.zero, prevER = Vector3.zero;
                        bool hasPrev = false;

                        var brPosL = new Vector3[leftBreast.Count];
                        var brNrmL = new Vector3[leftBreast.Count];
                        var brPosR = new Vector3[rightBreast.Count];
                        var brNrmR = new Vector3[rightBreast.Count];

                        // Grab active body-contour capsules from GPZ if enabled
                        bool hasCaps = gpz.TryGetExternalBodyContourCapsules(
                            out Vector4[] capA, out Vector4[] capB, out int capN,
                            out float capSoftM, out float capSmoothK, out float capMaxSpreadM, out float capSpreadGain);
                        if (!hasCaps) capN = 0;

                        for (int sf = 0; sf < 24; sf++)
                        {
                            StepAll(1);
                            Vector3 wL = lHandT.position, wR = rHandT.position, eL = lElbT.position, eR = rElbT.position;
                            brZHist[sf] = 0.5f * (softBody.breastLeft.position.z + softBody.breastRight.position.z);
                            hdZHist[sf] = 0.5f * (wL.z + wR.z);
                            if (hasPrev)
                            {
                                maxWristStepMm = Mathf.Max(maxWristStepMm, Mathf.Max(Vector3.Distance(wL, prevWL), Vector3.Distance(wR, prevWR)) * 1000f);
                                maxElbowStepMm = Mathf.Max(maxElbowStepMm, Mathf.Max(Vector3.Distance(eL, prevEL), Vector3.Distance(eR, prevER)) * 1000f);
                            }
                            prevWL = wL; prevWR = wR; prevEL = eL; prevER = eR; hasPrev = true;

                            maxStopShiftMmL = Mathf.Max(maxStopShiftMmL, handRig.LastHandFrontStopClampMetersL * 1000f);
                            maxStopShiftMmR = Mathf.Max(maxStopShiftMmR, handRig.LastHandFrontStopClampMetersR * 1000f);

                            if ((sf % 3) != 0) continue; // full baked mesh audit every 3rd frame (8 frames across cycle)

                            bodySmr.BakeMesh(baked, useScale: true);
                            Matrix4x4 m2w = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                            Quaternion rotW = bodySmr.transform.rotation;
                            var verts = baked.vertices;
                            var nrms = baked.normals;

                            float brMidX = (softBody.breastLeft != null && softBody.breastRight != null)
                                ? 0.5f * (softBody.breastLeft.position.x + softBody.breastRight.position.x)
                                : milltina.transform.position.x;
                            for (int i = 0; i < leftBreast.Count; i++)
                            {
                                int vi = leftBreast[i];
                                Vector3 wp = m2w.MultiplyPoint3x4(verts[vi]);
                                if (capN > 0)
                                    wp = GPZOpenXRContactBridge.EvaluateBodyContourSquishWorld(wp, capA, capB, capN, capSoftM, capSmoothK, capMaxSpreadM, capSpreadGain, brMidX, out _);
                                brPosL[i] = wp;
                                brNrmL[i] = (rotW * nrms[vi]).normalized;
                            }
                            for (int i = 0; i < rightBreast.Count; i++)
                            {
                                int vi = rightBreast[i];
                                Vector3 wp = m2w.MultiplyPoint3x4(verts[vi]);
                                if (capN > 0)
                                    wp = GPZOpenXRContactBridge.EvaluateBodyContourSquishWorld(wp, capA, capB, capN, capSoftM, capSmoothK, capMaxSpreadM, capSpreadGain, brMidX, out _);
                                brPosR[i] = wp;
                                brNrmR[i] = (rotW * nrms[vi]).normalized;
                            }

                            void AuditBucket(List<int> bucket, Vector3[] brPos, Vector3[] brNrm, ref float worstPenMm, ref float maxMinGapMm, ref int maxPenCount, ref float minPartMm)
                            {
                                float minSd = 999f;
                                int penCnt = 0;
                                for (int i = 0; i < bucket.Count; i++)
                                {
                                    Vector3 hw = m2w.MultiplyPoint3x4(verts[bucket[i]]);
                                    float sd = EvalSignedDistToBreast(hw, brPos, brNrm);
                                    if (sd < minSd) minSd = sd;
                                    if (sd < -0.002f) penCnt++;
                                    if (capN > 0)
                                    {
                                        float pc = GPZOpenXRContactBridge.EvaluateBodyCapSDF(hw, capA, capB, capN, capSmoothK);
                                        if (pc * 1000f < minPartMm) minPartMm = pc * 1000f;
                                    }
                                }
                                if (minSd < 0f) worstPenMm = Mathf.Max(worstPenMm, -minSd * 1000f);
                                maxMinGapMm = Mathf.Max(maxMinGapMm, minSd * 1000f);
                                if (penCnt > maxPenCount) maxPenCount = penCnt;
                            }

                            AuditBucket(leftFingers, brPosL, brNrmL, ref worstFingPenMmL, ref maxMinFingGapMmL, ref penVertsMaxL, ref minPartnerFingMm);
                            AuditBucket(rightFingers, brPosR, brNrmR, ref worstFingPenMmR, ref maxMinFingGapMmR, ref penVertsMaxR, ref minPartnerFingMm);
                            int dummy = 0; float dummyGap = -999f;
                            AuditBucket(leftThumb, brPosL, brNrmL, ref worstThumbPenMmL, ref dummyGap, ref dummy, ref minPartnerThumbMm);
                            AuditBucket(rightThumb, brPosR, brNrmR, ref worstThumbPenMmR, ref dummyGap, ref dummy, ref minPartnerThumbMm);
                            AuditBucket(leftPalm, brPosL, brNrmL, ref worstPalmPenMmL, ref dummyGap, ref dummy, ref minPartnerPalmMm);
                            AuditBucket(rightPalm, brPosR, brNrmR, ref worstPalmPenMmR, ref dummyGap, ref dummy, ref minPartnerPalmMm);

                            // Check each fingertip distal joint closest distance to breast (detect floating fingertips!)
                            float worstTipL = -999f, worstTipR = -999f;
                            for (int fi = 0; fi < 4; fi++)
                            {
                                if (fingerDistBonesL[fi] != null)
                                    worstTipL = Mathf.Max(worstTipL, EvalSignedDistToBreast(fingerDistBonesL[fi].position, brPosL, brNrmL) * 1000f);
                                if (fingerDistBonesR[fi] != null)
                                    worstTipR = Mathf.Max(worstTipR, EvalSignedDistToBreast(fingerDistBonesR[fi].position, brPosR, brNrmR) * 1000f);
                            }
                            maxTipFloatMmL = Mathf.Max(maxTipFloatMmL, worstTipL);
                            maxTipFloatMmR = Mathf.Max(maxTipFloatMmR, worstTipR);
                            if (lThProxT != null)
                            {
                                float d = EvalSignedDistToBreast(lThProxT.position, brPosL, brNrmL) * 1000f;
                                maxThBaseDistMmL = Mathf.Max(maxThBaseDistMmL, d);
                                minThBaseDistMmL = Mathf.Min(minThBaseDistMmL, d);
                            }
                            if (rThProxT != null)
                            {
                                float d = EvalSignedDistToBreast(rThProxT.position, brPosR, brNrmR) * 1000f;
                                maxThBaseDistMmR = Mathf.Max(maxThBaseDistMmR, d);
                                minThBaseDistMmR = Mathf.Min(minThBaseDistMmR, d);
                            }
                            if (lThInterT != null)
                                maxThInterDistMmL = Mathf.Max(maxThInterDistMmL, EvalSignedDistToBreast(lThInterT.position, brPosL, brNrmL) * 1000f);
                            if (rThInterT != null)
                                maxThInterDistMmR = Mathf.Max(maxThInterDistMmR, EvalSignedDistToBreast(rThInterT.position, brPosR, brNrmR) * 1000f);
                        }

                        float meanBz = 0f, meanHz = 0f, minBz = float.MaxValue, maxBz = float.MinValue, minHz = float.MaxValue, maxHz = float.MinValue;
                        for (int k = 0; k < 24; k++)
                        {
                            meanBz += brZHist[k]; meanHz += hdZHist[k];
                            if (brZHist[k] < minBz) minBz = brZHist[k]; if (brZHist[k] > maxBz) maxBz = brZHist[k];
                            if (hdZHist[k] < minHz) minHz = hdZHist[k]; if (hdZHist[k] > maxHz) maxHz = hdZHist[k];
                        }
                        meanBz /= 24f; meanHz /= 24f;
                        float cov = 0f, varB = 0f, varH = 0f;
                        for (int k = 0; k < 24; k++)
                        {
                            float db = brZHist[k] - meanBz, dh = hdZHist[k] - meanHz;
                            cov += db * dh; varB += db * db; varH += dh * dh;
                        }
                        float zCorr = (varB > 1e-8f && varH > 1e-8f) ? (cov / Mathf.Sqrt(varB * varH)) : 1f;
                        string zMotionStr = mIdx <= 1 ? $" zCorr={zCorr:+0.00;-0.00}(brZ={(maxBz-minBz)*1000f:F1},hdZ={(maxHz-minHz)*1000f:F1}mm)" : "";

                        string partnerStr = capN > 0 ? $"P={minPartnerPalmMm:F1}/F={minPartnerFingMm:F1}/T={minPartnerThumbMm:F1}mm" : "n/a";
                        Debug.Log(
                            $"KNEEL_HAND_DIAG[{v.label},M{mIdx}]: " +
                            $"gpuFingPen(L={worstFingPenMmL:F1}[{penVertsMaxL}v],R={worstFingPenMmR:F1}[{penVertsMaxR}v])mm " +
                            $"tipDist(L={maxTipFloatMmL:F1},R={maxTipFloatMmR:F1})mm " +
                            $"thBase(L={minThBaseDistMmL:F1}..{maxThBaseDistMmL:F1},R={minThBaseDistMmR:F1}..{maxThBaseDistMmR:F1})mm " +
                            $"thInter(L={maxThInterDistMmL:F1},R={maxThInterDistMmR:F1})mm " +
                            $"thumbPen(L={worstThumbPenMmL:F1},R={worstThumbPenMmR:F1})mm " +
                            $"palmPen(L={worstPalmPenMmL:F1},R={worstPalmPenMmR:F1})mm " +
                            $"stopShift(L={maxStopShiftMmL:F1},R={maxStopShiftMmR:F1})mm " +
                            $"partnerMin({partnerStr}) step(W={maxWristStepMm:F1},E={maxElbowStepMm:F1})mm{zMotionStr}");
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baked);
                if (plugCtrl != null) plugCtrl.DestroyRuntimePlug();
            }

            Debug.Log("RESULT_JSON: {\"ok\":true}");
        }
    }
}
#endif
