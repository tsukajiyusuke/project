#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, commercial-clean importer &amp; Prefab builder for plug models placed under
    /// Assets/GameCharacters/Common/Plug/ (zero VRChat SDK / DPS / VRCPhysBone dependency).
    /// Configures TextureImporters (sRGB Base + NormalMap), ModelImporter (Generic rig,
    /// BlendShapes enabled, Read/Write enabled, external lilToon URP material remap),
    /// builds a 4-bone SkinnedMeshRenderer Prefab, and runs a strict diagnostic audit.
    /// </summary>
    public static class PlugModelImportTool
    {
        public const string DefaultRootDir = "Assets/GameCharacters/Common/Plug";
        public const string DefaultFbxPath = DefaultRootDir + "/Models/GST_HBC_Plug_v01.fbx";
        public const string DefaultBaseTexPath = DefaultRootDir + "/Textures/GST_HBC_Base.png";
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

            Shader sh = Shader.Find("lilToon")
                     ?? Shader.Find("lilSSRT/RTAO/lilToon")
                     ?? Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null)
            {
                errors.Add("Could not resolve commercial URP shader ('lilToon' or 'Universal Render Pipeline/Lit').");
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

            // Bind base albedo & normal map (supporting both lilToon and URP Lit property names)
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", baseTex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);

            if (mat.HasProperty("_UseBumpMap")) mat.SetFloat("_UseBumpMap", normalTex != null ? 1f : 0f);
            if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", normalTex);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1.0f);
            if (normalTex != null) mat.EnableKeyword("_NORMALMAP");

            // Author-matched soft skin shadow tones & subtle realistic specularity (no VRC/DPS keywords)
            if (mat.HasProperty("_UseShadow")) mat.SetFloat("_UseShadow", 1f);
            if (mat.HasProperty("_ShadowColor")) mat.SetColor("_ShadowColor", new Color(0.82f, 0.76f, 0.85f, 1f));
            if (mat.HasProperty("_Shadow2ndColor")) mat.SetColor("_Shadow2ndColor", new Color(0.68f, 0.66f, 0.79f, 1f));
            if (mat.HasProperty("_ShadowBorder")) mat.SetFloat("_ShadowBorder", 0.50f);
            if (mat.HasProperty("_ShadowBlur")) mat.SetFloat("_ShadowBlur", 0.25f);
            if (mat.HasProperty("_UseReflection")) mat.SetFloat("_UseReflection", 1f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.35f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            if (mat.HasProperty("_LightMinLimit")) mat.SetFloat("_LightMinLimit", 0.05f);
            if (mat.HasProperty("_LightMaxLimit")) mat.SetFloat("_LightMaxLimit", 1.0f);
            if (mat.HasProperty("_AsUnlit")) mat.SetFloat("_AsUnlit", 0.0f);
            if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0.0f);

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
            if (mat != null && mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != baseTex)
                errors.Add("External material _MainTex does not match GST_HBC_Base");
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
                smrCount = smrs.Length;
                foreach (var smr in smrs)
                {
                    if (smr.gameObject.activeSelf) activeSmrCount++;
                    if (smr.quality != SkinQuality.Bone4)
                        errors.Add($"SMR '{smr.name}' skin quality is {smr.quality}, expected Bone4");
                    if (smr.sharedMaterial != mat)
                        errors.Add($"SMR '{smr.name}' does not reference external material '{materialPath}'");
                    if (smr.sharedMesh != null)
                    {
                        totalVerts += smr.sharedMesh.vertexCount;
                        blendShapeCount = Mathf.Max(blendShapeCount, smr.sharedMesh.blendShapeCount);
                        if (smr.gameObject.activeSelf)
                            boundsSize = smr.sharedMesh.bounds.size;
                    }
                    if (smr.bones != null)
                        boneCount = Mathf.Max(boneCount, smr.bones.Length);
                }
                if (smrCount < 1 || activeSmrCount != 1)
                    errors.Add($"Expected >=1 SMR and exactly 1 active default variant ('{defaultVariant}'), got total={smrCount} active={activeSmrCount}");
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
    }
}
#endif
